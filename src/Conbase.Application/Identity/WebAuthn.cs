using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Conbase.Shared;

namespace Conbase.Application.Identity;

/// <summary>Relying party settings (Security:WebAuthn). The RP ID is the registrable domain the passkeys are bound to; origins are the exact
/// web origins allowed to use them (scheme + host + port).</summary>
public sealed class WebAuthnOptions
{
    public string RpId { get; set; } = "localhost";
    public string RpName { get; set; } = "CONBASE";
    /// <summary>No default: an origin is only trusted when configured (development values live in appsettings.Development.json).</summary>
    public string[] Origins { get; set; } = [];
    public int TimeoutSeconds { get; set; } = 120;
    public bool Configured => !string.IsNullOrWhiteSpace(RpId) && Origins.Length > 0;

    public void EnsureConfigured()
    {
        if (!Configured) throw new BusinessRuleException("PASSKEY_NOT_CONFIGURED", "Máy chủ chưa cấu hình passkey (Security:WebAuthn).");
    }
}

/// <summary>
/// Minimal, strict CBOR reader for WebAuthn (RFC 8949 subset): unsigned/negative integers, byte and text strings, arrays, maps, simple
/// true/false/null. Indefinite lengths, tags and floats are refused; depth and lengths are bounded by the input. Written in-house so the
/// passkey path has no third-party parser (the framework package carries an open advisory).
/// </summary>
public sealed class Cbor
{
    private readonly byte[] _data;
    private int _pos;
    private const int MaxDepth = 8;

    private Cbor(byte[] data, int start) { _data = data; _pos = start; }

    public static object? Decode(byte[] data) { var r = new Cbor(data, 0); var v = r.Read(0); return v; }

    /// <summary>Decodes one item starting at <paramref name="start"/> and returns it with the number of bytes it used.</summary>
    public static (object? Value, int Length) DecodeAt(byte[] data, int start)
    {
        var r = new Cbor(data, start);
        var v = r.Read(0);
        return (v, r._pos - start);
    }

    private byte Next() => _pos < _data.Length ? _data[_pos++] : throw new FormatException("CBOR: unexpected end.");

    private ulong Argument(int info)
    {
        if (info < 24) return (ulong)info;
        var n = info switch { 24 => 1, 25 => 2, 26 => 4, 27 => 8, _ => throw new FormatException("CBOR: unsupported length.") };
        ulong v = 0;
        for (var i = 0; i < n; i++) v = (v << 8) | Next();
        return v;
    }

    private int Length(int info)
    {
        var len = Argument(info);
        if (len > (ulong)(_data.Length - _pos)) throw new FormatException("CBOR: length beyond input.");
        return (int)len;
    }

    private object? Read(int depth)
    {
        if (depth > MaxDepth) throw new FormatException("CBOR: too deep.");
        var head = Next();
        var major = head >> 5;
        var info = head & 0x1F;
        switch (major)
        {
            case 0: { var v = Argument(info); return v > long.MaxValue ? throw new FormatException("CBOR: integer overflow.") : (long)v; }
            case 1: { var v = Argument(info); return v > long.MaxValue ? throw new FormatException("CBOR: integer overflow.") : -1 - (long)v; }
            case 2: { var n = Length(info); var b = _data[_pos..(_pos + n)]; _pos += n; return b; }
            case 3: { var n = Length(info); var s = Encoding.UTF8.GetString(_data, _pos, n); _pos += n; return s; }
            case 4:
            {
                var n = Length(info);
                var list = new List<object?>(n);
                for (var i = 0; i < n; i++) list.Add(Read(depth + 1));
                return list;
            }
            case 5:
            {
                var n = Length(info);
                var map = new Dictionary<object, object?>(n);
                for (var i = 0; i < n; i++)
                {
                    var key = Read(depth + 1) ?? throw new FormatException("CBOR: null map key.");
                    if (key is not (long or string)) throw new FormatException("CBOR: unsupported map key.");
                    if (!map.TryAdd(key, Read(depth + 1))) throw new FormatException("CBOR: duplicate map key.");
                }
                return map;
            }
            case 7 when info == 20: return false;
            case 7 when info == 21: return true;
            case 7 when info == 22: return null;
            default: throw new FormatException("CBOR: unsupported item.");
        }
    }
}

public sealed record AuthenticatorData(byte[] RpIdHash, byte Flags, uint SignCount, Guid? Aaguid, byte[]? CredentialId, byte[]? CoseKey)
{
    public bool UserPresent => (Flags & 0x01) != 0;
    public bool UserVerified => (Flags & 0x04) != 0;
    public bool HasCredential => (Flags & 0x40) != 0;
}

public sealed record RegisteredCredential(byte[] CredentialId, byte[] CoseKey, int Algorithm, uint SignCount, Guid? Aaguid, bool UserVerified);

public static class WebAuthn
{
    public const int Es256 = -7, Rs256 = -257;

    public static AuthenticatorData ParseAuthenticatorData(byte[] a)
    {
        if (a.Length < 37) throw Invalid("authenticatorData quá ngắn.");
        var flags = a[32];
        var count = (uint)(a[33] << 24 | a[34] << 16 | a[35] << 8 | a[36]);
        if ((flags & 0x40) == 0) return new AuthenticatorData(a[..32], flags, count, null, null, null);
        if (a.Length < 55) throw Invalid("authenticatorData thiếu dữ liệu khóa.");
        var aaguidBytes = a[37..53];
        var idLen = a[53] << 8 | a[54];
        if (idLen is 0 or > 1023 || a.Length < 55 + idLen) throw Invalid("Mã định danh passkey không hợp lệ.");
        var credId = a[55..(55 + idLen)];
        var (_, keyLen) = Cbor.DecodeAt(a, 55 + idLen);
        var key = a[(55 + idLen)..(55 + idLen + keyLen)];
        var g = new byte[16];
        aaguidBytes.CopyTo(g, 0);
        // AAGUID is big-endian; Guid(byte[]) expects little-endian for the first three fields
        Array.Reverse(g, 0, 4); Array.Reverse(g, 4, 2); Array.Reverse(g, 6, 2);
        return new AuthenticatorData(a[..32], flags, count, new Guid(g), credId, key);
    }

    /// <summary>Checks clientDataJSON: ceremony type, the exact challenge we issued, and an allowed origin. Cross-origin iframes are refused.</summary>
    public static void VerifyClientData(byte[] clientDataJson, string expectedType, byte[] challenge, WebAuthnOptions o)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(clientDataJson); }
        catch (JsonException) { throw Invalid("clientDataJSON không hợp lệ."); }
        using (doc)
        {
            var root = doc.RootElement;
            string? Str(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            if (Str("type") != expectedType) throw Invalid("Sai loại thao tác WebAuthn.");
            if (!Base64Url.TryDecode(Str("challenge"), out var got) || !CryptographicOperations.FixedTimeEquals(got, challenge))
                throw Invalid("Thử thách WebAuthn không khớp hoặc đã hết hạn.");
            var origin = Str("origin");
            if (origin is null || !o.Origins.Contains(origin, StringComparer.Ordinal)) throw Invalid("Nguồn (origin) không được phép.");
            if (root.TryGetProperty("crossOrigin", out var co) && co.ValueKind == JsonValueKind.True) throw Invalid("Không chấp nhận passkey trong khung nhúng.");
        }
    }

    public static RegisteredCredential VerifyRegistration(byte[] clientDataJson, byte[] attestationObject, byte[] challenge, WebAuthnOptions o)
    {
        VerifyClientData(clientDataJson, "webauthn.create", challenge, o);
        if (Cbor.Decode(attestationObject) is not Dictionary<object, object?> att || att.GetValueOrDefault("authData") is not byte[] authData)
            throw Invalid("attestationObject không hợp lệ.");
        // Attestation statements are not used to trust the authenticator model (we request attestation "none"); the key is trusted
        // because the signed-in user registered it during a fresh, re-authenticated session.
        var ad = ParseAuthenticatorData(authData);
        if (!CryptographicOperations.FixedTimeEquals(ad.RpIdHash, SHA256.HashData(Encoding.UTF8.GetBytes(o.RpId)))) throw Invalid("RP ID không khớp.");
        if (!ad.UserPresent) throw Invalid("Thiếu xác nhận hiện diện người dùng.");
        if (!ad.HasCredential || ad.CredentialId is null || ad.CoseKey is null) throw Invalid("Thiếu khóa công khai.");
        var alg = KeyAlgorithm(ad.CoseKey);
        using (ImportKey(ad.CoseKey)) { } // rejects malformed or unsupported keys now, not at sign-in
        return new RegisteredCredential(ad.CredentialId, ad.CoseKey, alg, ad.SignCount, ad.Aaguid, ad.UserVerified);
    }

    /// <summary>Verifies an assertion and returns the new signature counter. A counter that does not increase (when the authenticator keeps
    /// one) means a cloned authenticator and is refused.</summary>
    public static uint VerifyAssertion(byte[] clientDataJson, byte[] authenticatorData, byte[] signature, byte[] challenge, WebAuthnOptions o,
        byte[] coseKey, long storedSignCount, bool requireUserVerification)
    {
        VerifyClientData(clientDataJson, "webauthn.get", challenge, o);
        var ad = ParseAuthenticatorData(authenticatorData);
        if (!CryptographicOperations.FixedTimeEquals(ad.RpIdHash, SHA256.HashData(Encoding.UTF8.GetBytes(o.RpId)))) throw Invalid("RP ID không khớp.");
        if (!ad.UserPresent) throw Invalid("Thiếu xác nhận hiện diện người dùng.");
        if (requireUserVerification && !ad.UserVerified) throw Invalid("Thiết bị chưa xác minh người dùng (PIN/vân tay).");
        var signed = new byte[authenticatorData.Length + 32];
        authenticatorData.CopyTo(signed, 0);
        SHA256.HashData(clientDataJson).CopyTo(signed, authenticatorData.Length);
        using var key = ImportKey(coseKey);
        var ok = key switch
        {
            ECDsa ec => ec.VerifyData(signed, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence),
            RSA rsa => rsa.VerifyData(signed, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1),
            _ => false,
        };
        if (!ok) throw Invalid("Chữ ký passkey không hợp lệ.");
        if ((ad.SignCount != 0 || storedSignCount != 0) && ad.SignCount <= storedSignCount)
            throw new BusinessRuleException("PASSKEY_CLONED", "Bộ đếm chữ ký của passkey không tăng – có thể thiết bị đã bị sao chép. Passkey bị từ chối.");
        return ad.SignCount;
    }

    public static int KeyAlgorithm(byte[] coseKey) =>
        Cbor.Decode(coseKey) is Dictionary<object, object?> m && m.GetValueOrDefault(3L) is long alg && alg is Es256 or Rs256
            ? (int)alg : throw Invalid("Thuật toán khóa không được hỗ trợ (chỉ ES256, RS256).");

    private static AsymmetricAlgorithm ImportKey(byte[] coseKey)
    {
        if (Cbor.Decode(coseKey) is not Dictionary<object, object?> m) throw Invalid("Khóa COSE không hợp lệ.");
        var kty = m.GetValueOrDefault(1L) as long?;
        var alg = m.GetValueOrDefault(3L) as long?;
        if (kty == 2 && alg == Es256)
        {
            if (m.GetValueOrDefault(-1L) as long? != 1 || m.GetValueOrDefault(-2L) is not byte[] { Length: 32 } x || m.GetValueOrDefault(-3L) is not byte[] { Length: 32 } y)
                throw Invalid("Khóa EC không hợp lệ (cần P-256).");
            try { return ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = x, Y = y } }); }
            // not a point on P-256: CryptographicException on Linux, PlatformNotSupportedException (wrapping it) on Windows CNG
            catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException) { throw Invalid("Khóa EC không hợp lệ (cần P-256)."); }
        }
        if (kty == 3 && alg == Rs256)
        {
            if (m.GetValueOrDefault(-1L) is not byte[] n || n.Length < 256 || m.GetValueOrDefault(-2L) is not byte[] e) throw Invalid("Khóa RSA không hợp lệ (tối thiểu 2048 bit).");
            var rsa = RSA.Create();
            try { rsa.ImportParameters(new RSAParameters { Modulus = n, Exponent = e }); }
            catch (CryptographicException) { rsa.Dispose(); throw Invalid("Khóa RSA không hợp lệ (tối thiểu 2048 bit)."); }
            return rsa;
        }
        throw Invalid("Loại khóa không được hỗ trợ.");
    }

    private static ValidationException Invalid(string message) => ValidationException.For("credential", message);
}
