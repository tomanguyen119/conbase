using Conbase.Application.Sales;
using Conbase.Tests.Infrastructure;
using Dapper;

namespace Conbase.Tests.Integration;

/// <summary>
/// M-19 (E BUG-03): trạng thái cơ hội và gói thầu không được lệch nhau.
/// Quy tắc: (1) không đặt tay WON/LOST cho cơ hội đang có gói thầu liên kết chưa kết thúc (PREPARING/PRICE_APPROVAL/SUBMITTED/OPENED) –
/// kết quả do gói thầu quyết định; (2) ghi kết quả gói thầu cập nhật cơ hội; (3) nếu cơ hội đã đóng với kết quả KHÁC thì không bỏ qua im lặng:
/// cơ hội giữ nguyên, ghi nhật ký TENDER_RESULT_CONFLICT và báo cho người phụ trách cơ hội.
/// </summary>
[Collection("api")]
public class CrmTenderSyncTests(ConbaseFactory f)
{
    private static async Task<(OpportunityDetail Opp, TenderDetail Tender)> LinkedAsync(ApiClient admin)
    {
        var customer = await TestData.CreateInvestorAsync(admin);
        var opp = await admin.OkAsync(admin.PostAsync<OpportunityDetail>("/api/crm/opportunities", new
        {
            opportunityName = "Cơ hội " + TestData.Unique("O"), customerPartnerId = customer.Id, estimatedValue = 10_000_000_000m, winProbability = 30m,
        }));
        var tender = await admin.OkAsync(admin.PostAsync<TenderDetail>("/api/tenders", new
        {
            packageName = "Gói thầu " + TestData.Unique("G"), opportunityId = opp.Id, investorPartnerId = customer.Id, estimatedValue = 10_000_000_000m,
            plannedBudget = 0m, bidSecurityAmount = 0m, submissionDeadline = DateTime.UtcNow.AddDays(10), contractType = "LUMP_SUM",
        }));
        return (opp, tender);
    }

    private async Task SqlAsync(string sql, object p)
    {
        await using var db = f.OpenDb();
        await db.ExecuteAsync(sql, p);
    }

    [Fact]
    public async Task Won_or_lost_cannot_be_set_by_hand_while_the_linked_tender_is_running()
    {
        var admin = await f.LoginAsync();
        var (opp, tender) = await LinkedAsync(admin);
        var won = await admin.PostAsync<OpportunityDetail>($"/api/crm/opportunities/{opp.Id}/stage", new { stage = "WON" });
        Assert.Equal("OPPORTUNITY_TENDER_ACTIVE", won.Error?.Code);
        await SqlAsync("UPDATE tnd.TenderPackage SET Status = N'SUBMITTED' WHERE Id = @Id", new { tender.Id });
        var lost = await admin.PostAsync<OpportunityDetail>($"/api/crm/opportunities/{opp.Id}/stage", new { stage = "LOST", lostReason = "Giá cao" });
        Assert.Equal("OPPORTUNITY_TENDER_ACTIVE", lost.Error?.Code);
        // other stages stay free
        Assert.Equal("NEGOTIATION", (await admin.OkAsync(admin.PostAsync<OpportunityDetail>($"/api/crm/opportunities/{opp.Id}/stage", new { stage = "NEGOTIATION" }))).Stage);

        // the tender result closes the opportunity
        await admin.OkAsync(admin.PostAsync<TenderDetail>($"/api/tenders/{tender.Id}/result", new { result = "LOST", resultDate = "2026-12-01", resultNote = "Giá cao hơn đối thủ" }));
        Assert.Equal("LOST", (await admin.OkAsync(admin.GetAsync<OpportunityDetail>($"/api/crm/opportunities/{opp.Id}"))).Stage);
    }

    [Fact]
    public async Task Without_a_running_tender_the_stage_can_still_be_closed_by_hand()
    {
        var admin = await f.LoginAsync();
        var (opp, tender) = await LinkedAsync(admin);
        await admin.OkAsync(admin.PostAsync<TenderDetail>($"/api/tenders/{tender.Id}/cancel", new { reason = "CĐT dừng mời thầu" }));
        Assert.Equal("LOST", (await admin.OkAsync(admin.PostAsync<OpportunityDetail>($"/api/crm/opportunities/{opp.Id}/stage",
            new { stage = "LOST", lostReason = "CĐT dừng dự án" }))).Stage);
    }

    [Fact]
    public async Task A_tender_result_that_contradicts_a_closed_opportunity_is_recorded_as_a_conflict_not_skipped()
    {
        var admin = await f.LoginAsync();
        var (opp, tender) = await LinkedAsync(admin);
        // diverged data (closed by hand before this rule existed)
        await SqlAsync("UPDATE crm.Opportunity SET Stage = N'LOST', LostReason = N'Đóng tay' WHERE Id = @Id", new { opp.Id });
        await SqlAsync("UPDATE tnd.TenderPackage SET Status = N'SUBMITTED' WHERE Id = @Id", new { tender.Id });

        var won = await admin.OkAsync(admin.PostAsync<TenderDetail>($"/api/tenders/{tender.Id}/result", new { result = "WON", resultDate = "2026-12-01" }));
        Assert.Equal("WON", won.Status);
        Assert.Equal("LOST", (await admin.OkAsync(admin.GetAsync<OpportunityDetail>($"/api/crm/opportunities/{opp.Id}"))).Stage);

        await using var db = f.OpenDb();
        var conflict = await db.QuerySingleOrDefaultAsync<string>(
            "SELECT AfterJson FROM core.AuditLog WHERE EntityName = N'crm.Opportunity' AND EntityId = @Id AND Action = N'TENDER_RESULT_CONFLICT'", new { opp.Id });
        Assert.NotNull(conflict);
        Assert.Contains("WON", conflict);
        Assert.Equal(1, await db.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.Notification WHERE EntityName = N'crm.Opportunity' AND EntityId = @Id AND UserId = @OwnerUserId", new { opp.Id, opp.OwnerUserId }));
    }

    [Fact]
    public async Task A_tender_result_equal_to_the_closed_opportunity_is_not_a_conflict()
    {
        var admin = await f.LoginAsync();
        var (opp, tender) = await LinkedAsync(admin);
        await SqlAsync("UPDATE crm.Opportunity SET Stage = N'WON' WHERE Id = @Id", new { opp.Id });
        await SqlAsync("UPDATE tnd.TenderPackage SET Status = N'OPENED' WHERE Id = @Id", new { tender.Id });
        await admin.OkAsync(admin.PostAsync<TenderDetail>($"/api/tenders/{tender.Id}/result", new { result = "WON", resultDate = "2026-12-01" }));
        await using var db = f.OpenDb();
        Assert.Equal(0, await db.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'crm.Opportunity' AND EntityId = @Id AND Action = N'TENDER_RESULT_CONFLICT'", new { opp.Id }));
    }
}
