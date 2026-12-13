using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace Conbase.Infrastructure.Data;

/// <summary>
/// Applies embedded SQL migrations (database/migrations/V###__*.sql) in order, once each, recording a checksum in dbo.SchemaVersion.
/// A changed checksum for an applied script aborts startup (scripts are immutable once released).
/// </summary>
public sealed partial class MigrationRunner(DatabaseOptions options, ILogger<MigrationRunner> logger)
{
    [GeneratedRegex(@"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)] private static partial Regex GoRegex();
    [GeneratedRegex(@"V(\d+)__[\w.-]+\.sql$")] private static partial Regex NameRegex();

    public async Task<int> RunAsync(CancellationToken ct = default)
    {
        await EnsureDatabaseAsync(ct);
        await using var conn = new SqlConnection(options.ConnectionString);
        await conn.OpenAsync(ct);
        await conn.ExecuteAsync("""
            IF OBJECT_ID(N'dbo.SchemaVersion', N'U') IS NULL
            CREATE TABLE dbo.SchemaVersion (
                Version int NOT NULL PRIMARY KEY, ScriptName nvarchar(255) NOT NULL, Checksum char(64) NOT NULL,
                AppliedAt datetime2(3) NOT NULL DEFAULT sysutcdatetime());
            """);
        var applied = (await conn.QueryAsync<(int Version, string Checksum)>("SELECT Version, Checksum FROM dbo.SchemaVersion"))
            .ToDictionary(x => x.Version, x => x.Checksum);

        var asm = typeof(MigrationRunner).Assembly;
        var scripts = asm.GetManifestResourceNames()
            .Select(n => (Name: n, Match: NameRegex().Match(n)))
            .Where(x => x.Match.Success)
            .Select(x => (x.Name, Version: int.Parse(x.Match.Groups[1].Value), File: x.Match.Value))
            .OrderBy(x => x.Version)
            .ToList();

        var count = 0;
        foreach (var s in scripts)
        {
            var sql = await ReadAsync(asm, s.Name);
            var checksum = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sql.Replace("\r\n", "\n"))));
            if (applied.TryGetValue(s.Version, out var existing))
            {
                if (!string.Equals(existing, checksum, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"Migration {s.File} was modified after being applied (checksum mismatch).");
                continue;
            }
            logger.LogInformation("Applying migration {Script}", s.File);
            await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);
            foreach (var batch in GoRegex().Split(sql).Where(b => !string.IsNullOrWhiteSpace(b)))
                await conn.ExecuteAsync(new CommandDefinition(batch, transaction: tx, commandTimeout: 600, cancellationToken: ct));
            await conn.ExecuteAsync("INSERT dbo.SchemaVersion(Version, ScriptName, Checksum) VALUES (@v, @n, @c)",
                new { v = s.Version, n = s.File, c = checksum }, tx);
            await tx.CommitAsync(ct);
            count++;
        }
        return count;
    }

    private async Task EnsureDatabaseAsync(CancellationToken ct)
    {
        var builder = new SqlConnectionStringBuilder(options.ConnectionString);
        var dbName = builder.InitialCatalog;
        if (string.IsNullOrEmpty(dbName)) return;
        builder.InitialCatalog = "master";
        await using var conn = new SqlConnection(builder.ConnectionString);
        await conn.OpenAsync(ct);
        var exists = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sys.databases WHERE name = @dbName", new { dbName });
        if (exists == 0)
        {
            logger.LogInformation("Creating database {Db}", dbName);
            await conn.ExecuteAsync($"CREATE DATABASE [{dbName.Replace("]", "]]")}]");
        }
    }

    private static async Task<string> ReadAsync(Assembly asm, string name)
    {
        await using var stream = asm.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return await reader.ReadToEndAsync();
    }
}
