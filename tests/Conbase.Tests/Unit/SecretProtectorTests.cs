using System.Security.Cryptography;
using Conbase.Infrastructure.Ai;
using Conbase.Infrastructure.Security;
using Xunit;

namespace Conbase.Tests.Unit;

public class SecretProtectorTests
{
    private static AesGcmSecretProtector Make(string jwt = "jwt-signing-key-for-tests-0123456789", string secret = "", string[]? previous = null, string[]? previousJwt = null) =>
        new(new SecretOptions { SecretKey = secret, PreviousSecretKeys = previous ?? [] }, new JwtOptions { SigningKey = jwt, PreviousSigningKeys = previousJwt ?? [] });
    private static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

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
        Assert.ThrowsAny<CryptographicException>(() => Make(jwt: "another-signing-key-0123456789-xyz", secret: NewKey()).Unprotect(c));
        Assert.Throws<InvalidOperationException>(() => Make(secret: Convert.ToBase64String(new byte[16])));
    }

    [Fact]
    public void Key_ring_decrypts_with_previous_keys_and_encrypts_only_with_the_current_one()
    {
        string k1 = NewKey(), k2 = NewKey();
        var old = Make(secret: k1);
        var c = old.Protect("totp-seed");

        var rotated = Make(secret: k2, previous: [k1]);
        Assert.Equal(("totp-seed", false), rotated.Open(c));          // readable, flagged for re-encryption
        var fresh = rotated.Protect("totp-seed");
        Assert.Equal(("totp-seed", true), rotated.Open(fresh));
        Assert.ThrowsAny<CryptographicException>(() => old.Unprotect(fresh)); // new values never use the old key

        // once the old key is removed, values that were not re-encrypted can no longer be read
        Assert.ThrowsAny<CryptographicException>(() => Make(jwt: "another-signing-key-0123456789-xyz", secret: k2).Unprotect(c));
    }

    [Fact]
    public void Values_derived_from_the_jwt_key_survive_a_jwt_rotation_and_a_dedicated_key()
    {
        const string jwtOld = "jwt-signing-key-old-0123456789-abcdef", jwtNew = "jwt-signing-key-new-0123456789-abcdef";
        var c = Make(jwt: jwtOld).Protect("api-key");
        Assert.Equal("api-key", Make(jwt: jwtNew, previousJwt: [jwtOld]).Unprotect(c));
        Assert.Equal("api-key", Make(jwt: jwtOld, secret: NewKey()).Unprotect(c));
    }

    [Fact]
    public void Jwt_validation_accepts_previous_keys_but_signs_with_the_current_key()
    {
        var o = new JwtOptions { SigningKey = "current-signing-key-0123456789-abcdefgh", PreviousSigningKeys = ["previous-signing-key-0123456789-abcdefg"] };
        var keys = o.GetValidationKeys();
        Assert.Equal(2, keys.Count);
        Assert.Equal(o.GetKey().Key, keys[0].Key);
        Assert.Throws<InvalidOperationException>(() => new JwtOptions { SigningKey = o.SigningKey, PreviousSigningKeys = ["short"] }.GetValidationKeys());
    }
}
