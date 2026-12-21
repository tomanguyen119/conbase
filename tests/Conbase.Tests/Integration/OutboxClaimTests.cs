using Conbase.Infrastructure.Jobs;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Conbase.Tests.Integration;

/// <summary>
/// A B-06: hai máy chủ cùng chạy OutboxDispatcher không được gửi trùng một e-mail. Mỗi lô được "nhận" (claim) bằng một câu UPDATE
/// (UPDLOCK + READPAST, đặt hạn thuê NextAttemptAt) – lần nhận thứ hai, kể cả song song, không lấy lại thư đã được nhận.
/// </summary>
[Collection("api")]
public class OutboxClaimTests(ConbaseFactory f)
{
    [Fact]
    public async Task Two_dispatchers_never_claim_the_same_message()
    {
        var (_, _, tenantId) = await IdentityKit.NewTenantAsync(f);
        await using (var db = f.OpenDb())
            for (var i = 0; i < 6; i++)
                await db.ExecuteAsync("INSERT core.OutboxMessage(TenantId, Channel, Recipient, Subject, Body) VALUES (@tenantId, N'EMAIL', N'x@outbox.test', N'S', N'B')", new { tenantId });

        await using var one = new SqlConnection(f.ConnectionString);
        await using var two = new SqlConnection(f.ConnectionString);
        await one.OpenAsync();
        await two.OpenAsync();
        // concurrent: the first claim holds its row locks in an open transaction; the second skips the locked rows (READPAST) instead of waiting
        await using var tx = (SqlTransaction)await one.BeginTransactionAsync();
        var first = (await OutboxDispatcher.ClaimEmailBatchAsync(one, 4, tenantId, tx)).Select(m => m.Id).ToList();
        var second = (await OutboxDispatcher.ClaimEmailBatchAsync(two, 4, tenantId)).Select(m => m.Id).ToList();
        await tx.CommitAsync();
        // sequential: once claimed (leased), a message is not handed out again until the lease expires
        var third = (await OutboxDispatcher.ClaimEmailBatchAsync(two, 4, tenantId)).Select(m => m.Id).ToList();

        Assert.Equal(4, first.Count);
        Assert.Equal(2, second.Count);
        Assert.Empty(first.Intersect(second));
        Assert.Empty(third);
    }
}
