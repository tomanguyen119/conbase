using Conbase.Application.Abstractions;
using Conbase.Infrastructure.Services;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace Conbase.Tests.Integration;

/// <summary>
/// A B-04: số chứng từ lấy năm theo ngày chứng từ khi biết ngày đó. Ngày 02/01/2027 lập chứng từ ngày 30/12/2026 → số của dãy năm 2026,
/// không phải "…-2027-…". Gọi không có ngày chứng từ giữ nguyên cách cũ (năm của ngày nghiệp vụ hôm nay).
/// </summary>
[Collection("api")]
public class NumberingDateTests(ConbaseFactory f)
{
    private sealed class FakeClock(DateOnly today) : IClock
    {
        public DateTime UtcNow => today.ToDateTime(new TimeOnly(3, 0), DateTimeKind.Utc);
        public DateOnly Today => today;
    }

    private sealed class FakeMe(long tenantId, long companyId) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public long UserId => 0;
        public long TenantId => tenantId;
        public long CompanyId => companyId;
        public bool IsTenantAdmin => false;
        public string? IpAddress => null;
        public string? CorrelationId => "test-numbering";
    }

    private async Task<(long TenantId, long CompanyId)> T1Async()
    {
        await using var db = f.OpenDb();
        return await db.QuerySingleAsync<(long, long)>(
            "SELECT TOP 1 c.TenantId, c.Id FROM core.Company c JOIN core.Tenant t ON t.Id = c.TenantId WHERE t.TenantCode = N'T1' ORDER BY c.Id");
    }

    [Fact]
    public async Task A_document_dated_last_year_gets_a_number_of_last_year_and_its_own_counter()
    {
        var (tenantId, companyId) = await T1Async();
        var code = "TST" + TestData.Unique("N");
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IDbSession>();
        var numbering = ActivatorUtilities.CreateInstance<NumberingService>(scope.ServiceProvider, new FakeMe(tenantId, companyId), new FakeClock(new DateOnly(2027, 1, 2)));

        var (dated, dated2, today) = await db.InTransactionAsync(async () => (
            await numbering.NextAsync(code, "NK", new DateOnly(2026, 12, 30)),
            await numbering.NextAsync(code, "NK", new DateOnly(2026, 12, 31)),
            await numbering.NextAsync(code, "NK")));

        Assert.Equal("NK-2026-00001", dated);
        Assert.Equal("NK-2026-00002", dated2);
        Assert.Equal("NK-2027-00001", today); // the 2027 counter is separate and untouched by the 2026 documents
    }
}
