using System.Security.Cryptography;
using Conbase.Infrastructure.Ai;
using Conbase.Infrastructure.Security;
using Xunit;

namespace Conbase.Tests.Unit;

public class SecretProtectorTests
{
    private static AesGcmSecretProtector Make(string jwt = "jwt-signing-key-for-tests-0123456789", string secret = "") =>
        new(new SecretOptions { SecretKey = secret }, new JwtOptions { SigningKey = jwt });

    [Fact]
    public void Round_trips_and_is_randomised()
    {
        var p = Make();
        var a = p.Protect("sk-live-abc");
        var b = p.Protect("sk-live-abc");
        Assert.NotEqual(a, b);
        Assert.StartsWith("v1:", a);
        Assert.DoesNotContain("sk-live", a);
        Assert.Equal("sk-live-abc", p.Unprotect(a));
    }

    [Fact]
    public void Tampering_or_another_key_is_detected()
    {
        var p = Make();
        var c = p.Protect("sk-live-abc");
        var bytes = Convert.FromBase64String(c[3..]);
        bytes[^1] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => p.Unprotect("v1:" + Convert.ToBase64String(bytes)));
        Assert.ThrowsAny<CryptographicException>(() => Make(jwt: "another-signing-key-0123456789-xyz").Unprotect(c));
        var explicitKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        Assert.ThrowsAny<CryptographicException>(() => Make(secret: explicitKey).Unprotect(c));
        Assert.Throws<InvalidOperationException>(() => Make(secret: Convert.ToBase64String(new byte[16])));
    }
}
