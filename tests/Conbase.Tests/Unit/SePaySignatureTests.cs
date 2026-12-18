using System.Text;
using Conbase.Application.Finance;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>SePay HMAC-SHA256 webhook signature (developer.sepay.vn "Xác thực webhook"): sha256=hex(HMAC(secret, "{timestamp}.{raw body}")), ±5 minutes.</summary>
public class SePaySignatureTests
{
    private const string Secret = "cbsh_test-secret";
    private const string Body = "{\"id\":92704,\"transferAmount\":5000000}";
    // computed independently (Python hmac/hashlib) for timestamp 1766000000
    private const string Expected = "sha256=ba32bfa8ff9a1ff1966faf2ebf7e60c4b4511dd2fc2fd7b0874a49d55995f141";
    private static readonly DateTime SignedAt = DateTimeOffset.FromUnixTimeSeconds(1766000000).UtcDateTime;

    [Fact]
    public void A_known_vector_verifies_and_upper_case_hex_is_accepted()
    {
        Assert.Null(SePay.VerifySignature(Secret, Expected, "1766000000", Encoding.UTF8.GetBytes(Body), SignedAt));
        Assert.Null(SePay.VerifySignature(Secret, "SHA256=" + Expected[7..].ToUpperInvariant(), " 1766000000 ", Encoding.UTF8.GetBytes(Body), SignedAt.AddSeconds(299)));
    }

    [Theory]
    [InlineData(null, "1766000000", "Thiếu")]
    [InlineData(Expected, null, "Thiếu")]
    [InlineData(Expected, "-5", "không hợp lệ")]
    [InlineData(Expected, "1766000001", "không khớp")] // the timestamp is part of the signed text
    [InlineData("sha256=zz", "1766000000", "dạng")]
    [InlineData("md5=ba32bfa8ff9a1ff1966faf2ebf7e60c4b4511dd2fc2fd7b0874a49d55995f141", "1766000000", "dạng")]
    public void Missing_malformed_or_mismatching_headers_are_refused(string? signature, string? timestamp, string reason) =>
        Assert.Contains(reason, SePay.VerifySignature(Secret, signature, timestamp, Encoding.UTF8.GetBytes(Body), SignedAt));

    [Fact]
    public void A_changed_body_a_wrong_secret_or_an_old_signature_is_refused()
    {
        Assert.Contains("không khớp", SePay.VerifySignature(Secret, Expected, "1766000000", Encoding.UTF8.GetBytes(Body.Replace("5000000", "9000000")), SignedAt));
        Assert.Contains("không khớp", SePay.VerifySignature(Secret + "x", Expected, "1766000000", Encoding.UTF8.GetBytes(Body), SignedAt));
        Assert.Contains("hết hạn", SePay.VerifySignature(Secret, Expected, "1766000000", Encoding.UTF8.GetBytes(Body), SignedAt.AddSeconds(301)));
        Assert.Contains("hết hạn", SePay.VerifySignature(Secret, Expected, "1766000000", Encoding.UTF8.GetBytes(Body), SignedAt.AddSeconds(-301)));
    }

    [Fact]
    public void Hook_ids_are_random_22_character_url_ids_and_only_those_are_accepted()
    {
        var (hookId, hash, secret, hint) = SePay.NewHmacHook();
        Assert.Equal(hookId, SePay.HookIdFromPath(hookId));
        Assert.Equal(SePay.Hash(hookId), hash);
        Assert.StartsWith(SePay.HmacSecretPrefix, secret);
        Assert.Equal(secret[^4..], hint);
        Assert.NotEqual(hookId, SePay.NewHmacHook().HookId);
        Assert.Null(SePay.HookIdFromPath("short"));
        Assert.Null(SePay.HookIdFromPath("AAAAAAAAAAAAAAAAAAAA/."));
        Assert.Null(SePay.HookIdFromPath(null));
    }
}
