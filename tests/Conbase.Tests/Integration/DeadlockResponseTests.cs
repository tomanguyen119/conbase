using System.Text.Json;
using Conbase.Api.Infrastructure;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.AspNetCore.Http;
using Conbase.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// A request chosen as deadlock victim (SQL error 1205; SQL Server has rolled its transaction back) answers 503 DB_DEADLOCK with Retry-After,
/// so a client can send it again – not a generic 500. The deadlock is a real one on the test SQL Server.
/// </summary>
public class DeadlockResponseTests
{
    [Fact]
    public async Task Deadlock_victim_gets_503_with_retry_after()
    {
        var (ctx, body, row2) = await RunDeadlockAsync(commitFirst: false);
        Assert.Equal(503, ctx.Response.StatusCode);
        Assert.Equal("1", ctx.Response.Headers.RetryAfter.ToString());
        Assert.Equal("DB_DEADLOCK", body.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal(1, row2);   // the victim's change was rolled back: row 2 holds A's value only
    }

    /// <summary>The work was committed before a later statement became the victim (e.g. reading the saved document back):
    /// the response says it was saved and does not invite the client to send it again.</summary>
    [Fact]
    public async Task Deadlock_after_commit_says_saved_without_retry_after()
    {
        var (ctx, body, _) = await RunDeadlockAsync(commitFirst: true);
        Assert.Equal(503, ctx.Response.StatusCode);
        Assert.False(ctx.Response.Headers.ContainsKey("Retry-After"));
        Assert.Equal("DB_DEADLOCK_AFTER_SAVE", body.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    private static async Task<(HttpContext ctx, JsonDocument body, int row2)> RunDeadlockAsync(bool commitFirst)
    {
        var table = "##conbase_deadlock_" + Guid.NewGuid().ToString("N")[..8];
        var cs = new SqlConnectionStringBuilder(ConbaseFactory.ServerConnection) { InitialCatalog = "tempdb" }.ConnectionString;
        await using var setup = new SqlConnection(cs);
        await setup.OpenAsync();
        await setup.ExecuteAsync($"CREATE TABLE {table} (Id int PRIMARY KEY, V int); INSERT {table} VALUES (1, 0), (2, 0), (3, 0);");
        try
        {
            await using var a = new SqlConnection(cs);
            await a.OpenAsync();
            await using var txA = (SqlTransaction)await a.BeginTransactionAsync();
            await a.ExecuteAsync($"UPDATE {table} SET V = 1 WHERE Id = 1", transaction: txA);

            var services = new ServiceCollection();
            services.AddScoped(_ => new DbSession(new DatabaseOptions { ConnectionString = cs }));
            await using var sp = services.BuildServiceProvider();
            await using var scope = sp.CreateAsyncScope();

            var victimHoldsRow2 = new TaskCompletionSource();
            var middleware = new ErrorHandlingMiddleware(async http =>
            {
                var db = http.RequestServices.GetRequiredService<DbSession>();
                if (commitFirst)   // the request's own work, saved before the deadlock
                    await db.InTransactionAsync(async () => { await db.Connection.ExecuteAsync($"UPDATE {table} SET V = 9 WHERE Id = 3", transaction: db.Transaction); });
                await using var b = new SqlConnection(cs);
                await b.OpenAsync();
                await b.ExecuteAsync("SET DEADLOCK_PRIORITY LOW");
                await using var txB = (SqlTransaction)await b.BeginTransactionAsync();
                await b.ExecuteAsync($"UPDATE {table} SET V = 2 WHERE Id = 2", transaction: txB);
                victimHoldsRow2.SetResult();
                await b.ExecuteAsync($"UPDATE {table} SET V = 2 WHERE Id = 1", transaction: txB);   // waits for A → deadlock, B is the victim
                await txB.CommitAsync();
            }, NullLogger<ErrorHandlingMiddleware>.Instance);

            var ctx = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            ctx.Response.Body = new MemoryStream();
            var request = middleware.InvokeAsync(ctx);
            await victimHoldsRow2.Task.WaitAsync(TimeSpan.FromSeconds(30));
            await Task.Delay(300);                                                                   // let B block on row 1
            await a.ExecuteAsync($"UPDATE {table} SET V = 1 WHERE Id = 2", transaction: txA);       // closes the cycle
            await request.WaitAsync(TimeSpan.FromSeconds(30));
            await txA.CommitAsync();

            ctx.Response.Body.Position = 0;
            var body = await JsonDocument.ParseAsync(ctx.Response.Body);
            var row2 = await setup.ExecuteScalarAsync<int>($"SELECT V FROM {table} WHERE Id = 2");
            if (commitFirst) Assert.Equal(9, await setup.ExecuteScalarAsync<int>($"SELECT V FROM {table} WHERE Id = 3"));
            return (ctx, body, row2);
        }
        finally { await setup.ExecuteAsync($"DROP TABLE {table}"); }
    }
}
