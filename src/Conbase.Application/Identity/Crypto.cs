using System.Security.Cryptography;
using System.Text;

namespace Conbase.Application.Identity;

/// <summary>Random secrets and their storage hashes. Every secret handed to a client is stored only as a SHA-256 hash.</summary>
public static class Secrets
{
    public static string NewToken(int bytes = 32) => Base64Url.Encode(RandomNumberGenerator.GetBytes(bytes));

    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    /// <summary>Hash of a short code bound to something the database does not hold (the plain challenge token), so a stolen table cannot be
    /// brute-forced offline.</summary>
    public static string BoundHash(string boundTo, string code) => Hash(boundTo + "\n" + code);

    public static bool FixedEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    /// <summary>Six-digit numeric code, uniformly distributed.</summary>
    public static string NumericCode(int digits = 6) => RandomNumberGenerator.GetInt32(0, (int)Math.Pow(10, digits)).ToString().PadLeft(digits, '0');
}

public static class Base64Url
{
    public static string Encode(ReadOnlySpan<byte> data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] Decode(string value)
    {
        var s = value.Replace('-', '+').Replace('_', '/');
        s += (s.Length % 4) switch { 2 => "==", 3 => "=", 0 => "", _ => throw new FormatException("Invalid base64url.") };
        return Convert.FromBase64String(s);
    }

    public static bool TryDecode(string? value, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrEmpty(value) || value.Length > 100_000) return false;
        try { bytes = Decode(value); return true; }
        catch (FormatException) { return false; }
    }
}

/// <summary>RFC 4648 base32 without padding (authenticator apps expect it for the TOTP seed).</summary>
public static class Base32
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string Encode(ReadOnlySpan<byte> data)
    {
        var sb = new StringBuilder((data.Length * 8 + 4) / 5);
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    public static byte[] Decode(string value)
    {
        var s = value.Trim().TrimEnd('=').Replace(" ", "").ToUpperInvariant();
        var bytes = new List<byte>(s.Length * 5 / 8);
        int buffer = 0, bits = 0;
        foreach (var c in s)
        {
            var v = Alphabet.IndexOf(c);
            if (v < 0) throw new FormatException("Invalid base32.");
            buffer = (buffer << 5) | v;
            bits += 5;
            if (bits >= 8)
            {
                bytes.Add((byte)((buffer >> (bits - 8)) & 0xFF));
                bits -= 8;
            }
        }
        return [.. bytes];
    }
}

/// <summary>RFC 6238 TOTP (HMAC-SHA1, 6 digits, 30 s) – the parameters every authenticator app supports.</summary>
public static class Totp
{
    public const int Digits = 6;
    public const int PeriodSeconds = 30;

    public static long StepAt(DateTime utc) => (long)Math.Floor((utc - DateTime.UnixEpoch).TotalSeconds / PeriodSeconds);

    public static string Code(byte[] key, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        for (var i = 7; i >= 0; i--) { counter[i] = (byte)(step & 0xFF); step >>= 8; }
        Span<byte> hash = stackalloc byte[20];
        // RFC 6238 / RFC 4226: authenticator apps compute HMAC-SHA1. HMAC security does not rest on SHA-1 collision resistance,
        // so this is not the weakness CA5350 targets; the secret is 160 bits, encrypted at rest, and codes are single-use.
#pragma warning disable CA5350
        HMACSHA1.HashData(key, counter, hash);
#pragma warning restore CA5350
        var offset = hash[^1] & 0x0F;
        var binary = ((hash[offset] & 0x7F) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (binary % 1_000_000).ToString().PadLeft(Digits, '0');
    }

    /// <summary>Returns the matching time step (±<paramref name="window"/> steps for clock drift) or null. The caller rejects steps at or
    /// before the last accepted one, so a code can never be used twice.</summary>
    public static long? Verify(byte[] key, string? code, DateTime utc, int window = 1)
    {
        code = code?.Replace(" ", "").Trim();
        if (code is null || code.Length != Digits || !code.All(char.IsAsciiDigit)) return null;
        var now = StepAt(utc);
        long? match = null;
        for (var s = now - window; s <= now + window; s++)
            if (Secrets.FixedEquals(Code(key, s), code)) match ??= s;
        return match;
    }

    public static string Uri(string issuer, string account, string base32Secret) =>
        $"otpauth://totp/{System.Uri.EscapeDataString(issuer)}:{System.Uri.EscapeDataString(account)}?secret={base32Secret}" +
        $"&issuer={System.Uri.EscapeDataString(issuer)}&algorithm=SHA1&digits={Digits}&period={PeriodSeconds}";
}

/// <summary>Recovery codes: 10 groups of base32 characters (50 bits each), shown once, stored hashed, each usable once.</summary>
public static class RecoveryCodes
{
    public const int Count = 10;

    public static string New()
    {
        var raw = Base32.Encode(RandomNumberGenerator.GetBytes(7))[..10];
        return $"{raw[..5]}-{raw[5..]}";
    }

    public static string Normalize(string? code) => (code ?? "").Replace("-", "").Replace(" ", "").Trim().ToUpperInvariant();

    public static string Hash(long userId, string code) => Secrets.Hash($"rc:{userId}:{Normalize(code)}");
}
