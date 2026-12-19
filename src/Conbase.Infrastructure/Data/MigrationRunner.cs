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
        await using var conn = new SqlConnection(options.EffectiveMigrationConnectionString);
        await conn.OpenAsync(ct);
        await conn.ExecuteAsync("""
            IF OBJECT_ID(N'dbo.SchemaVersion', N'U') IS NULL
            CREATE TABLE dbo.SchemaVersion (
                Version int NOT NULL PRIMARY KEY, ScriptName nvarchar(255) NOT NULL, Checksum char(64) NOT NULL,
                AppliedAt datetime2(3) NOT NULL DEFAULT sysutcdatetime());
            """);
        // SQL Server 2014: the original scripts are rewritten batch by batch (LegacyMigrationRewriter); the checksum stays the one of the original file
        var legacy = await SqlCompat.DetectAsync(options.EffectiveMigrationConnectionString, options.SqlCompatibility, ct);
        if (legacy)
        {
            logger.LogInformation("SQL Server 2014 compatibility: migrations are rewritten for this server");
            foreach (var p in LegacyMigrationRewriter.Prelude) await conn.ExecuteAsync(new CommandDefinition(p, cancellationToken: ct));
        }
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
                foreach (var part in legacy ? LegacyMigrationRewriter.Rewrite(batch) : [batch])
                    await conn.ExecuteAsync(new CommandDefinition(part, transaction: tx, commandTimeout: 600, cancellationToken: ct));
            await conn.ExecuteAsync("INSERT dbo.SchemaVersion(Version, ScriptName, Checksum) VALUES (@v, @n, @c)",
                new { v = s.Version, n = s.File, c = checksum }, tx);
            await tx.CommitAsync(ct);
            count++;
        }
        await GrantRuntimeUserAsync(conn, ct);
        return count;
    }

    [GeneratedRegex(@"^[A-Za-z0-9_.@\\-]{1,128}$")] private static partial Regex PrincipalRegex();

    /// <summary>Maps the runtime login (created by the DBA) into the database and puts it in conbase_runtime – data access, no DDL.</summary>
    private async Task GrantRuntimeUserAsync(SqlConnection conn, CancellationToken ct)
    {
        var user = options.RuntimeUser?.Trim();
        if (string.IsNullOrEmpty(user)) return;
        if (!PrincipalRegex().IsMatch(user)) throw new InvalidOperationException("Database:RuntimeUser is not a valid principal name.");
        await conn.ExecuteAsync(new CommandDefinition("""
            DECLARE @q nvarchar(300) = QUOTENAME(@user), @sql nvarchar(max);
            IF DATABASE_PRINCIPAL_ID(@user) IS NULL
            BEGIN
                IF SUSER_ID(@user) IS NULL THROW 50001, 'Database:RuntimeUser has no SQL login - create it first (database/security/create-runtime-login.sql).', 1;
                SET @sql = N'CREATE USER ' + @q + N' FOR LOGIN ' + @q; EXEC sys.sp_executesql @sql;
            END
            IF IS_ROLEMEMBER(N'conbase_runtime', @user) = 0 BEGIN SET @sql = N'ALTER ROLE conbase_runtime ADD MEMBER ' + @q; EXEC sys.sp_executesql @sql; END
            """, new { user }, cancellationToken: ct));
        logger.LogInformation("Runtime database user {User} is a member of conbase_runtime", user);
    }

    /// <summary>Warns (never stops the application) when the runtime account is more powerful than it needs to be.</summary>
    public async Task<(bool Sysadmin, bool DbOwner)> CheckRuntimePrivilegesAsync(CancellationToken ct = default)
    {
        await using var conn = new SqlConnection(options.ConnectionString);
        await conn.OpenAsync(ct);
        var (sysadmin, owner) = await conn.QuerySingleAsync<(int, int)>(
            "SELECT ISNULL(IS_SRVROLEMEMBER('sysadmin'), 0), ISNULL(IS_ROLEMEMBER('db_owner'), 0)");
        if (sysadmin == 1 || owner == 1)
            logger.LogWarning("SECURITY: the runtime database account is {Role}. Use a conbase_runtime account in production (docs/12-security.md §7.1).",
                sysadmin == 1 ? "sysadmin" : "db_owner");
        return (sysadmin == 1, owner == 1);
    }

    private async Task EnsureDatabaseAsync(CancellationToken ct)
    {
        var builder = new SqlConnectionStringBuilder(options.EffectiveMigrationConnectionString);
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
