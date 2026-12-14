using System.Security.Cryptography;
using Conbase.Application.Ai;
using Conbase.Infrastructure.Ai;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Security;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using static Conbase.Tests.Integration.IdentityKit;

namespace Conbase.Tests.Integration;

/// <summary>Phase 3 §8: stored secrets are re-encrypted with the current key (`--rotate-secrets`), and rotating back works too.</summary>
[Collection("api")]
public class KeyRotationTests(ConbaseFactory f)
{
    private const string Jwt = "test-signing-key-0123456789-abcdefghijklmnop"; // the factory's Jwt:SigningKey (no separate Security:SecretKey)

    private SecretRotation Rotation(AesGcmSecretProtector p) =>
        new(new DatabaseOptions { ConnectionString = f.ConnectionString }, p, NullLogger<SecretRotation>.Instance);

    [Fact]
    public async Task Rotate_secrets_re_encrypts_stored_values_without_losing_them()
    {
        var (adminB, _, tenantId) = await NewTenantAsync(f);
        await adminB.OkAsync(adminB.PostAsync<ProviderDto>("/api/ai/admin/providers", new
        {
            providerCode = "COMPATIBLE", displayName = "LLM xoay khóa", baseUrl = "https://llm.test/v1", apiKey = "sk-rotation-test-123", defaultModel = "m",
            isActive = true, inputCostPerMTok = 1m, outputCostPerMTok = 1m,
        }));
        string Stored() { using var db = f.OpenDb(); return db.ExecuteScalar<string>("SELECT ApiKeyEncrypted FROM ai.Provider WHERE TenantId = @tenantId", new { tenantId })!; }
        var before = Stored();

        var newKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var forward = new AesGcmSecretProtector(new SecretOptions { SecretKey = newKey }, new JwtOptions { SigningKey = Jwt });
        try
        {
            var r = await Rotation(forward).RunAsync();
            Assert.True(r.Rotated >= 1);
            Assert.Equal(0, r.Unreadable);
            var after = Stored();
            Assert.NotEqual(before, after);
            Assert.DoesNotContain("sk-rotation", after);
            // readable with the new key alone (no JWT-derived fallback): the value really moved to the new key
            var newOnly = new AesGcmSecretProtector(new SecretOptions { SecretKey = newKey }, new JwtOptions { SigningKey = "unrelated-signing-key-0123456789-abcdef" });
            Assert.Equal("sk-rotation-test-123", newOnly.Unprotect(after));
            // idempotent
            Assert.Equal(0, (await Rotation(forward).RunAsync()).Rotated);
        }
        finally
        {
            // rotate back to the factory's key so the running API keeps reading every stored secret
            var back = new AesGcmSecretProtector(new SecretOptions { PreviousSecretKeys = [newKey] }, new JwtOptions { SigningKey = Jwt });
            await Rotation(back).RunAsync();
        }
        var restored = new AesGcmSecretProtector(new SecretOptions(), new JwtOptions { SigningKey = Jwt });
        Assert.Equal(("sk-rotation-test-123", true), restored.Open(Stored()));
    }
}
