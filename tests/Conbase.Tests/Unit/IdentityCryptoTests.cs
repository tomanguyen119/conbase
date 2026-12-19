using System.Text;
using Conbase.Application.Identity;
using Conbase.Shared;
using Xunit;

namespace Conbase.Tests.Unit;

public class IdentityCryptoTests
{
    private static readonly byte[] RfcKey = Encoding.ASCII.GetBytes("12345678901234567890");

    [Theory] // RFC 6238 appendix B (SHA-1), last 6 digits
    [InlineData(59, "287082")]
    [InlineData(1111111109, "081804")]
    [InlineData(1234567890, "005924")]
    [InlineData(2000000000, "279037")]
    public void Totp_matches_rfc6238_vectors(long unix, string expected) =>
        Assert.Equal(expected, Totp.Code(RfcKey, Totp.StepAt(DateTime.UnixEpoch.AddSeconds(unix))));

    [Fact]
    public void Totp_accepts_one_step_of_drift_only()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var step = Totp.StepAt(now);
        Assert.Equal(step - 1, Totp.Verify(RfcKey, Totp.Code(RfcKey, step - 1), now));
        Assert.Equal(step + 1, Totp.Verify(RfcKey, Totp.Code(RfcKey, step + 1), now));
        Assert.Null(Totp.Verify(RfcKey, Totp.Code(RfcKey, step + 2), now));
        Assert.Null(Totp.Verify(RfcKey, "abcdef", now));
        Assert.Null(Totp.Verify(RfcKey, null, now));
    }

    [Fact]
    public void Base32_round_trips_and_otpauth_uri_is_well_formed()
    {
        var bytes = Enumerable.Range(0, 20).Select(i => (byte)(i * 13)).ToArray();
        Assert.Equal(bytes, Base32.Decode(Base32.Encode(bytes)));
        Assert.Equal("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", Base32.Encode(RfcKey));
        var uri = Totp.Uri("CONBASE", "T1:an", "ABC");
        Assert.StartsWith("otpauth://totp/", uri);
        Assert.Contains("secret=ABC", uri);
    }

    [Fact]
    public void Recovery_codes_are_random_and_normalised_before_hashing()
    {
        var codes = Enumerable.Range(0, 200).Select(_ => RecoveryCodes.New()).ToList();
        Assert.Equal(200, codes.Distinct().Count());
        Assert.All(codes, c => Assert.Matches("^[A-Z2-7]{5}-[A-Z2-7]{5}$", c));
        Assert.Equal(RecoveryCodes.Hash(1, "abcde-fghij"), RecoveryCodes.Hash(1, "ABCDEFGHIJ"));
        Assert.NotEqual(RecoveryCodes.Hash(1, "ABCDEFGHIJ"), RecoveryCodes.Hash(2, "ABCDEFGHIJ")); // bound to the user
    }

    [Fact]
    public void Cbor_reader_refuses_indefinite_lengths_overlong_input_and_deep_nesting()
    {
        Assert.Throws<FormatException>(() => Cbor.Decode([0x5F, 0x41, 0x00, 0xFF]));            // indefinite byte string
        Assert.Throws<FormatException>(() => Cbor.Decode([0x5A, 0xFF, 0xFF, 0xFF, 0xFF, 0x00])); // length beyond input
        Assert.Throws<FormatException>(() => Cbor.Decode(Enumerable.Repeat((byte)0x81, 20).Append((byte)0x00).ToArray()));
        Assert.Throws<FormatException>(() => Cbor.Decode([0xA2, 0x01, 0x00, 0x01, 0x00]));       // duplicate key
        var map = Assert.IsType<Dictionary<object, object?>>(Cbor.Decode([0xA2, 0x01, 0x02, 0x63, 0x66, 0x6D, 0x74, 0x20]));
        Assert.Equal(2L, map[1L]);
        Assert.Equal(-1L, map["fmt"]);
    }

    [Fact]
    public void Webauthn_client_data_must_match_type_challenge_and_origin()
    {
        var o = new WebAuthnOptions { RpId = "conbase.test", Origins = ["https://conbase.test"] };
        var challenge = new byte[] { 1, 2, 3, 4 };
        byte[] Cd(string type, string ch, string origin, bool cross = false) =>
            Encoding.UTF8.GetBytes($"{{\"type\":\"{type}\",\"challenge\":\"{ch}\",\"origin\":\"{origin}\",\"crossOrigin\":{(cross ? "true" : "false")}}}");
        WebAuthn.VerifyClientData(Cd("webauthn.get", Base64Url.Encode(challenge), "https://conbase.test"), "webauthn.get", challenge, o);
        Assert.Throws<ValidationException>(() => WebAuthn.VerifyClientData(Cd("webauthn.create", Base64Url.Encode(challenge), "https://conbase.test"), "webauthn.get", challenge, o));
        Assert.Throws<ValidationException>(() => WebAuthn.VerifyClientData(Cd("webauthn.get", "AQID", "https://conbase.test"), "webauthn.get", challenge, o));
        Assert.Throws<ValidationException>(() => WebAuthn.VerifyClientData(Cd("webauthn.get", Base64Url.Encode(challenge), "https://conbase.test.evil"), "webauthn.get", challenge, o));
        Assert.Throws<ValidationException>(() => WebAuthn.VerifyClientData(Cd("webauthn.get", Base64Url.Encode(challenge), "https://conbase.test", cross: true), "webauthn.get", challenge, o));
        Assert.False(new WebAuthnOptions { RpId = "x" }.Configured); // no origin configured → passkeys off
    }

    [Theory]
    [InlineData(null, "10.1.2.3", true)]
    [InlineData("10.0.0.0/8", "10.1.2.3", true)]
    [InlineData("10.0.0.0/8", "11.1.2.3", false)]
    [InlineData("203.0.113.7", "203.0.113.7", true)]
    [InlineData("203.0.113.7", "203.0.113.8", false)]
    [InlineData("192.168.1.0/25", "192.168.1.127", true)]
    [InlineData("192.168.1.0/25", "192.168.1.128", false)]
    [InlineData("10.0.0.0/8", "::ffff:10.0.0.1", true)]
    [InlineData("2001:db8::/32", "2001:db8::1", true)]
    [InlineData("10.0.0.0/8", null, false)]
    public void Ip_allowlist_matches_cidr(string? list, string? ip, bool allowed) => Assert.Equal(allowed, IpRules.Allowed(list, ip));

    [Fact]
    public void Ip_allowlist_rejects_malformed_entries()
    {
        Assert.Throws<ValidationException>(() => IpRules.Parse("10.0.0.0/33"));
        Assert.Throws<ValidationException>(() => IpRules.Parse("example.com"));
    }

    [Fact]
    public void Device_names_are_informational_labels()
    {
        Assert.Equal("Chrome trên Windows", DeviceNames.Parse("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/126.0 Safari/537.36").Name);
        Assert.Equal("Safari trên iOS", DeviceNames.Parse("Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 Version/17.0 Mobile/15E148 Safari/604.1").Name);
        Assert.Equal("Thiết bị không xác định", DeviceNames.Parse(null).Name);
    }

    [Fact]
    public void Email_is_masked_in_hints()
    {
        Assert.Equal("a••••@x.vn", MfaService.MaskEmail("abcde@x.vn"));
        Assert.Null(MfaService.MaskEmail("bad"));
    }

    /// <summary>An ES256 passkey whose point is not on P-256 is a validation error on every OS – Windows CNG throws
    /// PlatformNotSupportedException there, Linux CryptographicException; neither may reach the client as a 500.</summary>
    [Fact]
    public void A_passkey_key_off_the_curve_is_refused_as_invalid()
    {
        var cose = new List<byte> { 0xA5, 0x01, 0x02, 0x03, 0x26, 0x20, 0x01, 0x21, 0x58, 0x20 };
        cose.AddRange(Enumerable.Repeat((byte)1, 32));
        cose.AddRange(new byte[] { 0x22, 0x58, 0x20 });
        cose.AddRange(Enumerable.Repeat((byte)2, 32));
        var import = typeof(WebAuthn).GetMethod("ImportKey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var ex = Assert.Throws<System.Reflection.TargetInvocationException>(() => import.Invoke(null, [cose.ToArray()]));
        Assert.IsType<ValidationException>(ex.InnerException);
    }
}
