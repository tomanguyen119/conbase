using System.Net;
using Conbase.Application.Accounting;
using Conbase.Application.Admin;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Period-end closing and financial statements (V054) in a fresh company: statements balance before closing, the preview writes nothing, closings go
/// in date order, cost of sales / income tax reach B02 while the transfers to 911 / 421 do not, B03 ends at the ledger cash with the opening balance
/// as line 60, and only the latest closing is cancelled (by reversal), after which the books are as before.
/// </summary>
[Collection("api")]
public class GlClosingTests(ConbaseFactory f)
{
    private const string Q1 = "2026-03-31", H1 = "2026-06-30", Jan1 = "2026-01-01";
    private const decimal M = 1_000_000m;

    private static async Task<(ApiClient Api, Dictionary<string, long> Role, long ProjectId)> SetupAsync(ConbaseFactory f)
    {
        var api = await f.LoginAsync();
        var c = await api.OkAsync(api.PostAsync<CompanyDto>("/api/admin/companies", new { companyCode = TestData.Unique("KC"), companyName = "Công ty kết chuyển", baseCurrencyCode = "VND" }));
        api.UseCompany(c.Id);
        await api.OkAsync(api.PostAsync<int>("/api/gl/accounts/seed", new { }));
        await api.OkAsync(api.PostAsync<GlRunDto>("/api/gl/enable", new { startDate = "2026-01-02", confirm = true }));
        var roles = (await api.OkAsync(api.GetAsync<IReadOnlyList<GlRoleDto>>("/api/gl/roles"))).ToDictionary(r => r.RoleCode, r => r.AccountId!.Value);
        var investor = await TestData.CreateInvestorAsync(api);
        var project = await TestData.CreateProjectAsync(api, investor.Id);
        return (api, roles, project.Id);
    }

    private static Task<GlEntryDetail> EntryAsync(ApiClient api, string? date, string kind, params object[] lines) =>
        api.OkAsync(api.PostAsync<GlEntryDetail>("/api/gl/entries", new { entryDate = date, kind, description = "Bút toán thử " + kind, lines }));

    private static object L(long account, decimal debit, decimal credit, long? project = null) => new { accountId = account, debit, credit, projectId = project };

    private static Dictionary<string, GlStatementLine> Lines(GlStatement s) => s.Lines.ToDictionary(l => l.Code);

    private static Task<GlStatement> B01(ApiClient api, string asOf) => api.OkAsync(api.GetAsync<GlStatement>($"/api/gl/statements/b01?asOf={asOf}"));
    private static Task<GlStatement> B02(ApiClient api) => api.OkAsync(api.GetAsync<GlStatement>($"/api/gl/statements/b02?from={Jan1}&to={H1}"));
    private static Task<GlStatement> B03(ApiClient api) => api.OkAsync(api.GetAsync<GlStatement>($"/api/gl/statements/b03?from={Jan1}&to={H1}"));

    [Fact]
    public async Task Closings_post_in_order_feed_the_statements_and_the_latest_is_cancelled_by_reversal()
    {
        var (api, role, project) = await SetupAsync(f);

        // ---- opening 100 m in the bank; Q1: project cost 70 m + VAT 5 m paid, admin expense 10 m; H1: progress billing 100 m + VAT 10 m received
        await EntryAsync(api, null, "OPENING", L(role["BANK"], 100 * M, 0), L(role["OPENING_OFFSET"], 0, 100 * M));
        await EntryAsync(api, Q1, "MANUAL", L(role["WIP_MATERIAL"], 70 * M, 0, project), L(role["VAT_IN"], 5 * M, 0), L(role["BANK"], 0, 75 * M));
        await EntryAsync(api, Q1, "MANUAL", L(role["ADMIN_EXPENSE"], 10 * M, 0), L(role["BANK"], 0, 10 * M));
        await EntryAsync(api, H1, "MANUAL", L(role["BANK"], 110 * M, 0), L(role["REVENUE"], 0, 100 * M, project), L(role["VAT_OUT"], 0, 10 * M));

        // ---- before closing: B01 balances (results parked in 421b with a warning), opening balance is the start-of-year column
        var b01 = await B01(api, H1);
        Assert.All(b01.Checks, c => Assert.True(c.Ok, c.Label + " " + c.Detail));
        Assert.Contains(b01.Warnings, w => w.Contains("chưa kết chuyển"));
        var l01 = Lines(b01);
        Assert.Equal((125 * M, 100 * M, 70 * M), (l01["111"].Current, l01["111"].Previous, l01["141"].Current));
        Assert.Equal((90 * M, 100 * M), (l01["421b"].Current, l01["421a"].Previous));
        Assert.Equal("Công ty kết chuyển", b01.CompanyName);

        // ---- B03: the opening entry is line 60, not a receipt; 70 = ledger cash
        var b03 = Lines(await B03(api));
        Assert.Equal((100 * M, 110 * M, -85 * M, 125 * M), (b03["60"].Current, b03["01"].Current, b03["02"].Current, b03["70"].Current));
        Assert.Equal(0m, b03["06"].Current);

        // ---- preview of the Q1 closing: nothing written, loss → no tax suggested, closing roles came with the chart seed
        var pq1 = await api.OkAsync(api.PostAsync<GlClosingPreview>("/api/gl/closings/preview", new { to = Q1 }));
        Assert.Equal((new DateOnly(2026, 1, 1), -10 * M, 0m), (pq1.From, pq1.ProfitBeforeTax, pq1.SuggestedCit));
        Assert.Empty(pq1.Blockers);
        Assert.Equal(["PL", "RESULT"], pq1.Entries.Select(e => e.Step)); // no revenue yet → no cost of sales suggested; no output VAT → nothing to offset
        Assert.Empty(await api.OkAsync(api.GetAsync<IReadOnlyList<GlClosingDto>>("/api/gl/closings")));
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsync<GlClosingDto>("/api/gl/closings", new { to = Q1 })).Status); // confirm missing
        var future = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7)).AddDays(1).ToString("yyyy-MM-dd");
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsync<GlClosingPreview>("/api/gl/closings/preview", new { to = future })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsync<GlClosingPreview>("/api/gl/closings/preview", new { to = Q1, carryForward = true })).Status);

        var cq1 = await api.OkAsync(api.PostAsync<GlClosingDto>("/api/gl/closings", new { to = Q1, vatOffset = false, confirm = true }));
        Assert.Equal(("POSTED", 2, 0m, -10 * M), (cq1.Status, cq1.EntryCount, cq1.CitAmount, cq1.NetProfit));

        // ---- H1: from follows the last closing; suggestion = the project's whole WIP; the accountant books 60 m and 6 m tax
        var ph1 = await api.OkAsync(api.PostAsync<GlClosingPreview>("/api/gl/closings/preview", new { to = H1 }));
        Assert.Equal((new DateOnly(2026, 4, 1), new DateOnly(2026, 3, 31)), (ph1.From, ph1.LastClosingTo!.Value));
        var pj = Assert.Single(ph1.Projects);
        Assert.Equal((project, 70 * M, 100 * M, 70 * M), (pj.ProjectId, pj.WipBalance, pj.RevenueInPeriod, pj.Suggested));
        Assert.Equal((5 * M, 10 * M, 5 * M), (ph1.VatIn, ph1.VatOut, ph1.VatOffset));
        Assert.Equal((30 * M, 6 * M), (ph1.ProfitBeforeTax, ph1.SuggestedCit)); // 100 − 70 (suggested COGS); the Q1 loss is already in 4212
        Assert.Equal(HttpStatusCode.BadRequest,
            (await api.PostAsync<GlClosingPreview>("/api/gl/closings/preview", new { to = H1, cogs = new[] { new { projectId = project, amount = 71 * M } } })).Status);
        var ch1 = await api.OkAsync(api.PostAsync<GlClosingDto>("/api/gl/closings", new
            { to = H1, cogs = new[] { new { projectId = project, amount = 60 * M } }, citAmount = 6 * M, confirm = true, note = "Kết chuyển 6 tháng" }));
        Assert.Equal((60 * M, 5 * M, 6 * M, 40 * M, 34 * M, 5), (ch1.CogsAmount, ch1.VatOffsetAmount, ch1.CitAmount, ch1.ProfitBeforeTax, ch1.NetProfit, ch1.EntryCount));

        // ---- after closing: no result balances; 421b = −10 + 34; WIP left 10 m; tax payable 6 m + VAT payable 5 m
        var after = await B01(api, H1);
        Assert.All(after.Checks, c => Assert.True(c.Ok, c.Label + " " + c.Detail));
        Assert.DoesNotContain(after.Warnings, w => w.Contains("chưa kết chuyển"));
        var la = Lines(after);
        Assert.Equal((24 * M, 10 * M, 11 * M), (la["421b"].Current, la["141"].Current, la["313"].Current));

        // ---- B02: cost of sales and tax from the closing are in, the transfers to 911 are not
        var b02 = Lines(await B02(api));
        Assert.Equal((100 * M, 60 * M, 10 * M, 6 * M, 24 * M), (b02["01"].Current, b02["11"].Current, b02["26"].Current, b02["51"].Current, b02["60"].Current));

        // ---- order: an earlier closing cannot be redone or cancelled while a later one stands; closing entries are not reversed one by one
        var redo = await api.OkAsync(api.PostAsync<GlClosingPreview>("/api/gl/closings/preview", new { to = Q1, cogs = Array.Empty<object>(), citAmount = 0 }));
        Assert.Contains(redo.Blockers, b => b.Contains("kỳ sau"));
        Assert.Equal("LATER_CLOSING_EXISTS", (await api.PostAsync<GlClosingDto>($"/api/gl/closings/{cq1.Id}/cancel", new { reason = "Sai" })).Error!.Code);
        var list = await api.OkAsync(api.GetAsync<IReadOnlyList<GlClosingDto>>("/api/gl/closings"));
        Assert.Equal([(ch1.Id, true), (cq1.Id, false)], list.Select(c => (c.Id, c.CanCancel)));
        var closingEntries = await api.OkAsync(api.GetAsync<Conbase.Shared.PagedResult<GlEntryListItem>>($"/api/gl/entries?sourceType={GlSource.Closing}&pageSize=50"));
        Assert.Equal(7, closingEntries.Items.Count);
        Assert.Equal("ENTRY_CLOSING", (await api.PostAsync<GlEntryDetail>($"/api/gl/entries/{closingEntries.Items[0].Id}/reverse", new { reason = "x" })).Error!.Code);

        // ---- closing the same date again only closes what is new: nothing here
        var again = await api.OkAsync(api.PostAsync<GlClosingPreview>("/api/gl/closings/preview", new { to = H1, cogs = Array.Empty<object>(), citAmount = 0 }));
        Assert.Contains(again.Blockers, b => b.Contains("Không có số dư"));
        Assert.Contains(again.Warnings, w => w.Contains("Đã có lần kết chuyển"));
        Assert.Equal("CLOSING_BLOCKED", (await api.PostAsync<GlClosingDto>("/api/gl/closings", new { to = H1, cogs = Array.Empty<object>(), citAmount = 0, confirm = true })).Error!.Code);

        // ---- cancelling the latest: reason required, reversals dated as the originals, statements as before the H1 closing
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsync<GlClosingDto>($"/api/gl/closings/{ch1.Id}/cancel", new { reason = " " })).Status);
        var cancelled = await api.OkAsync(api.PostAsync<GlClosingDto>($"/api/gl/closings/{ch1.Id}/cancel", new { reason = "Giá vốn chưa đúng" }));
        Assert.Equal(("CANCELLED", "Giá vốn chưa đúng"), (cancelled.Status, cancelled.CancelReason));
        Assert.Equal("CLOSING_CANCELLED", (await api.PostAsync<GlClosingDto>($"/api/gl/closings/{ch1.Id}/cancel", new { reason = "Lại" })).Error!.Code);
        var b02c = Lines(await B02(api));
        Assert.Equal((0m, 0m, 90 * M), (b02c["11"].Current, b02c["51"].Current, b02c["60"].Current));
        var lc = Lines(await B01(api, H1));
        Assert.Equal((70 * M, 90 * M), (lc["141"].Current, lc["421b"].Current));
        Assert.True((await api.OkAsync(api.GetAsync<IReadOnlyList<GlClosingDto>>("/api/gl/closings"))).Single(c => c.Id == cq1.Id).CanCancel);
    }

    [Fact]
    public async Task Production_costs_move_to_154_interest_fills_line_23_and_long_term_parts_are_reclassified()
    {
        var (api, role, project) = await SetupAsync(f);
        var accounts = (await api.OkAsync(api.GetAsync<IReadOnlyList<GlAccountDto>>("/api/gl/accounts"))).ToDictionary(a => a.Code);
        Assert.False(accounts["635"].IsPostable); // 6351 lãi vay / 6358 khác come with the chart
        Assert.Equal(accounts["6351"].Id, role["INTEREST_EXPENSE"]);

        // ---- loan 100 m; direct material booked on 621 for the project 30 m; interest 2 m; progress billing 50 m
        await EntryAsync(api, Q1, "MANUAL", L(role["BANK"], 100 * M, 0), L(role["LOAN"], 0, 100 * M));
        await EntryAsync(api, Q1, "MANUAL", L(accounts["621"].Id, 30 * M, 0, project), L(role["BANK"], 0, 30 * M));
        await EntryAsync(api, H1, "MANUAL", L(role["INTEREST_EXPENSE"], 2 * M, 0), L(role["BANK"], 0, 2 * M));
        await EntryAsync(api, H1, "MANUAL", L(role["BANK"], 50 * M, 0), L(role["REVENUE"], 0, 50 * M, project));

        // ---- the closing moves 621 to 154 first, so the project's cost is there for the cost of sales
        var p = await api.OkAsync(api.PostAsync<GlClosingPreview>("/api/gl/closings/preview", new { to = H1, citAmount = 0 }));
        Assert.Empty(p.Blockers);
        Assert.Equal("PROD", p.Entries[0].Step);
        Assert.Equal((30 * M, 30 * M), (Assert.Single(p.Projects).WipBalance, p.Projects[0].Suggested));
        await api.OkAsync(api.PostAsync<GlClosingDto>("/api/gl/closings", new { to = H1, citAmount = 0, confirm = true }));
        var b02 = Lines(await B02(api));
        Assert.Equal((30 * M, 2 * M, 2 * M, 18 * M), (b02["11"].Current, b02["22"].Current, b02["23"].Current, b02["60"].Current));
        Assert.Contains("6351", b02["23"].Source);

        // ---- long-term reclassification: 60 m of the loan is due after 12 months
        var view = await api.OkAsync(api.GetAsync<GlReclassView>($"/api/gl/statements/b01/reclass?asOf={H1}"));
        Assert.Equal((100 * M, "338", 0m, true), (view.Lines.Single(l => l.LineCode == "320").ShortTermBalance, view.Lines.Single(l => l.LineCode == "320").LongTermCode,
            view.Lines.Single(l => l.LineCode == "320").Amount, view.CanManage));
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PutAsync<GlReclassView>("/api/gl/statements/b01/reclass",
            new { asOf = H1, lines = new[] { new { lineCode = "320", amount = 101 * M } } })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PutAsync<GlReclassView>("/api/gl/statements/b01/reclass",
            new { asOf = H1, lines = new[] { new { lineCode = "411", amount = 1 * M } } })).Status);
        view = await api.OkAsync(api.PutAsync<GlReclassView>("/api/gl/statements/b01/reclass",
            new { asOf = H1, lines = new[] { new { lineCode = "320", amount = 60 * M, note = "HĐ vay 36 tháng" } } }));
        Assert.Equal(60 * M, view.Lines.Single(l => l.LineCode == "320").Amount);
        var b01 = await B01(api, H1);
        Assert.All(b01.Checks, c => Assert.True(c.Ok, c.Label + " " + c.Detail));
        var l = Lines(b01);
        Assert.Equal((40 * M, 60 * M, 60 * M, 100 * M), (l["320"].Current, l["338"].Current, l["330"].Current, l["300"].Current));
        Assert.Equal(0m, Lines(await B01(api, Q1))["338"].Current); // another date: not reclassified
        // ---- cleared by saving nothing
        await api.OkAsync(api.PutAsync<GlReclassView>("/api/gl/statements/b01/reclass", new { asOf = H1, lines = Array.Empty<object>() }));
        Assert.Equal(0m, Lines(await B01(api, H1))["338"].Current);
    }

    [Fact]
    public async Task Closing_needs_manage_rights_and_statements_need_view_rights()
    {
        var admin = await f.LoginAsync();
        var viewer = await f.LoginAsync((await TestData.CreateUserAsync(f, admin, "kcv", [("VIEWER", "COMPANY", null)])).UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync<IReadOnlyList<GlClosingDto>>("/api/gl/closings")).Status);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync<GlStatement>($"/api/gl/statements/b01?asOf={H1}")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<GlClosingPreview>("/api/gl/closings/preview", new { to = H1 })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<GlClosingDto>("/api/gl/closings", new { to = H1, confirm = true })).Status);
        Assert.False((await viewer.OkAsync(viewer.GetAsync<GlReclassView>($"/api/gl/statements/b01/reclass?asOf={H1}"))).CanManage);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsync<GlReclassView>("/api/gl/statements/b01/reclass", new { asOf = H1, lines = Array.Empty<object>() })).Status);
        var engineer = await f.LoginAsync((await TestData.CreateUserAsync(f, admin, "kce", [("SITE_ENGINEER", "COMPANY", null)])).UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.GetAsync<GlStatement>($"/api/gl/statements/b02?from={Jan1}&to={H1}")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync<GlStatement>($"/api/gl/statements/b03?from=2025-01-01&to={H1}")).Status);
    }
}
