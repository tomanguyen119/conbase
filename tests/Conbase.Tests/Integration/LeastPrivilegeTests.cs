using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Security Phase 3 – CFG-2. The whole test suite already runs the application as a least-privilege login (TestHost); these tests
/// prove what that login can NOT do, directly against SQL Server as a compromised application would try.
/// </summary>
[Collection("api")]
public class LeastPrivilegeTests(ConbaseFactory f)
{
    private SqlConnection Runtime()
    {
        _ = f.Server; // migrations + runtime user mapping have run
        // no pooling: a refused EXECUTE AS must not leave an impersonated session in the pool
        var c = new SqlConnection(new SqlConnectionStringBuilder(f.RuntimeConnectionString) { Pooling = false }.ConnectionString);
        c.Open();
        return c;
    }

    // 229/230 object permission denied · 262 CREATE denied · 1088/4902 cannot find object or no permission · 3701 cannot drop (no permission)
    // 4613 grantor lacks permission · 15151 cannot alter/find principal (no permission) · 15247 no permission to perform the action
    private static readonly int[] PermissionDenied = [229, 230, 262, 1088, 3701, 4613, 4902, 15151, 15247];

    private static async Task<int> Refused(SqlConnection c, string sql)
    {
        var e = await Assert.ThrowsAsync<SqlException>(() => c.ExecuteAsync(sql));
        Assert.Contains(e.Number, PermissionDenied);
        return e.Number;
    }

    [Fact]
    public async Task The_runtime_login_is_neither_sysadmin_nor_db_owner_and_is_in_conbase_runtime()
    {
        await using var c = Runtime();
        var (sysadmin, owner, runtime) = await c.QuerySingleAsync<(int, int, int)>(
            "SELECT ISNULL(IS_SRVROLEMEMBER('sysadmin'),0), ISNULL(IS_ROLEMEMBER('db_owner'),0), ISNULL(IS_ROLEMEMBER('conbase_runtime'),0)");
        Assert.Equal((0, 0, 1), (sysadmin, owner, runtime));
    }

    [Fact]
    public async Task The_runtime_login_cannot_change_the_schema_or_permissions()
    {
        await using var c = Runtime();
        await Refused(c, "CREATE TABLE dbo.Pwned (Id int)");
        await Refused(c, "ALTER TABLE core.AppUser ADD Pwned int NULL");
        await Refused(c, "DROP TABLE core.AuditLog");
        await Refused(c, "CREATE PROCEDURE dbo.Pwned AS SELECT 1");
        await Refused(c, "GRANT CONTROL ON SCHEMA::core TO public");
        await Refused(c, "ALTER ROLE db_owner ADD MEMBER conbase_test_app");
        await Refused(c, "CREATE USER pwned WITHOUT LOGIN");
    }

    [Fact]
    public async Task The_runtime_login_cannot_rewrite_the_audit_trail_or_the_migration_history()
    {
        await using var c = Runtime();
        Assert.True(await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.LoginLog") >= 0); // it can read and append…
        Assert.Equal(229, await Refused(c, "UPDATE core.AuditLog SET Action = Action"));
        Assert.Equal(229, await Refused(c, "DELETE FROM core.AuditLog"));
        Assert.Equal(229, await Refused(c, "DELETE FROM core.LoginLog"));
        Assert.Equal(229, await Refused(c, "UPDATE sec.SecurityEvent SET Detail = NULL"));
        Assert.Equal(229, await Refused(c, "DELETE FROM sec.SecurityEvent"));
        Assert.Equal(229, await Refused(c, "DELETE FROM dbo.SchemaVersion WHERE Version = 27"));
        Assert.Equal(229, await Refused(c, "INSERT dbo.SchemaVersion(Version, ScriptName, Checksum) VALUES (9999, 'x', REPLICATE('0', 64))"));
    }

    [Fact]
    public async Task Report_impersonation_works_and_the_report_reader_cannot_read_base_tables()
    {
        await using var c = Runtime();
        var e = await Assert.ThrowsAsync<SqlException>(() => c.ExecuteAsync(
            "EXECUTE AS USER = N'conbase_report_reader'; SELECT TOP 1 PasswordHash FROM core.AppUser;"));
        Assert.Equal(229, e.Number);
        // impersonating anybody else (e.g. dbo) is refused
        var other = await Assert.ThrowsAsync<SqlException>(() => c.ExecuteAsync("EXECUTE AS USER = N'dbo'; SELECT 1;"));
        Assert.Equal(15517, other.Number);
    }
}
