using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Conbase.Application.Abstractions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Conbase.Infrastructure.Security;

/// <summary>PBKDF2-SHA256, 210k iterations (OWASP 2023), per-password salt, constant-time compare. Format: PBKDF2$SHA256$iter$salt$hash</summary>
public sealed class Pbkdf2PasswordHasher : IPasswordHasher
{
    private const int Iterations = 210_000;

    public string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"PBKDF2$SHA256${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public bool Verify(string password, string stored)
    {
        var parts = stored.Split('$');
        if (parts.Length != 5 || parts[0] != "PBKDF2" || parts[1] != "SHA256" || !int.TryParse(parts[2], out var iter)) return false;
        try
        {
            var salt = Convert.FromBase64String(parts[3]);
            var expected = Convert.FromBase64String(parts[4]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iter, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

public sealed class JwtOptions
{
    public string Issuer { get; set; } = "conbase";
    public string Audience { get; set; } = "conbase-clients";
    /// <summary>HMAC-SHA256 signing key – at least 32 bytes. Must come from a secret store in production.</summary>
    public string SigningKey { get; set; } = "";
    /// <summary>
    /// Key rotation: earlier signing keys, accepted for VALIDATION only (tokens are always signed with <see cref="SigningKey"/>).
    /// Keep an old key for at least AccessTokenMinutes after the switch, then remove it.
    /// </summary>
    public string[] PreviousSigningKeys { get; set; } = [];
    public int AccessTokenMinutes { get; set; } = 15;

    public SymmetricSecurityKey GetKey()
    {
        var bytes = Encoding.UTF8.GetBytes(SigningKey);
        if (bytes.Length < 32) throw new InvalidOperationException("Jwt:SigningKey must be at least 32 bytes.");
        return new SymmetricSecurityKey(bytes);
    }

    /// <summary>Current key first, then previous keys still accepted for validation.</summary>
    public IReadOnlyList<SymmetricSecurityKey> GetValidationKeys() =>
        [GetKey(), .. PreviousSigningKeys.Where(k => !string.IsNullOrEmpty(k)).Select(k =>
        {
            var b = Encoding.UTF8.GetBytes(k);
            if (b.Length < 32) throw new InvalidOperationException("Jwt:PreviousSigningKeys entries must be at least 32 bytes.");
            return new SymmetricSecurityKey(b);
        })];
}

public static class ConbaseClaims
{
    public const string UserId = "uid";
    public const string TenantId = "tid";
    public const string TenantAdmin = "tad";
    public const string SecurityStamp = "sst";
    /// <summary>Session id (= refresh-token family, sec.UserSession.SessionId).</summary>
    public const string SessionId = "sid";
}

public sealed class TokenService(JwtOptions options, IClock clock) : ITokenService
{
    private readonly JsonWebTokenHandler _handler = new();

    public AccessToken CreateAccessToken(long userId, long tenantId, string userName, bool isTenantAdmin, Guid securityStamp, Guid? sessionId = null)
    {
        var expires = clock.UtcNow.AddMinutes(options.AccessTokenMinutes);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new(ConbaseClaims.UserId, userId.ToString()),
            new(ConbaseClaims.TenantId, tenantId.ToString()),
            new(ConbaseClaims.TenantAdmin, isTenantAdmin ? "1" : "0"),
            new(ConbaseClaims.SecurityStamp, securityStamp.ToString("N")),
            new(JwtRegisteredClaimNames.UniqueName, userName),
        };
        if (sessionId is not null) claims.Add(new Claim(ConbaseClaims.SessionId, sessionId.Value.ToString("N")));
        var token = _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = options.Issuer,
            Audience = options.Audience,
            Expires = expires,
            NotBefore = clock.UtcNow.AddSeconds(-5),
            IssuedAt = clock.UtcNow,
            SigningCredentials = new SigningCredentials(options.GetKey(), SecurityAlgorithms.HmacSha256),
            Subject = new ClaimsIdentity(claims),
        });
        return new AccessToken(token, expires);
    }

    public (string Plain, string Hash) CreateRefreshToken()
    {
        var plain = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(48));
        return (plain, HashRefreshToken(plain));
    }

    public string HashRefreshToken(string plain) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(plain)));
}
