using Conbase.Application.Ai;
using Conbase.Infrastructure.Ai;
using Conbase.Infrastructure.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace Conbase.Infrastructure.Security;

/// <summary>
/// Re-encrypts every stored secret (AI provider keys, integration secrets, TOTP seeds) with the CURRENT Security:SecretKey.
/// Deployment step after a key change: <c>dotnet Conbase.Api.dll --rotate-secrets</c>, then remove the old key from
/// Security:PreviousSecretKeys. Plain values are never logged; only counts are reported. Idempotent: values already under
/// the current key are left untouched, and each row is updated only if it has not changed meanwhile.
/// </summary>
public sealed class SecretRotation(DatabaseOptions db, ISecretProtector protector, ILogger<SecretRotation> log)
{
    private static readonly (string Table, string Key, string Column)[] Columns =
    [
        ("ai.Provider", "Id", "ApiKeyEncrypted"),
        ("core.IntegrationEndpoint", "Id", "SecretEncrypted"),
        ("sec.UserMfa", "UserId", "TotpSecretEnc"),
        ("sec.UserMfa", "UserId", "TotpPendingEnc"),
    ];

    public sealed record Result(int Rotated, int Current, int Unreadable);

    public async Task<Result> RunAsync(CancellationToken ct = default)
    {
        if (protector is not AesGcmSecretProtector ring) throw new InvalidOperationException("Key rotation needs the AES-GCM secret protector.");
        int rotated = 0, current = 0, unreadable = 0;
        await using var conn = new SqlConnection(db.EffectiveMigrationConnectionString);
        await conn.OpenAsync(ct);
        foreach (var (table, key, column) in Columns)
        {
            var rows = await conn.QueryAsync<(long Id, string Value)>($"SELECT {key}, {column} FROM {table} WHERE {column} IS NOT NULL");
            foreach (var (id, value) in rows)
            {
                (string Plain, bool Current) opened;
                try { opened = ring.Open(value); }
                catch (System.Security.Cryptography.CryptographicException) { unreadable++; continue; }
                catch (FormatException) { unreadable++; continue; }
                if (opened.Current) { current++; continue; }
                rotated += await conn.ExecuteAsync($"UPDATE {table} SET {column} = @next WHERE {key} = @id AND {column} = @value",
                    new { next = ring.Protect(opened.Plain), id, value });
            }
        }
        log.LogInformation("Secret rotation: {Rotated} re-encrypted, {Current} already current, {Unreadable} unreadable with the configured keys", rotated, current, unreadable);
        if (unreadable > 0)
            log.LogWarning("{Unreadable} stored secrets cannot be decrypted with the configured keys; they must be re-entered by an administrator.", unreadable);
        return new Result(rotated, current, unreadable);
    }
}
