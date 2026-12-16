using System.Net;
using Conbase.Application.Accounting;
using Conbase.Application.Admin;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Group E18/E20/E21: a company that uses the periodic inventory method (631) and a fiscal year starting in April. The closing moves work in progress
/// through 631, defaults to the start of the fiscal year, carries profit forward only at the fiscal year end, and the options cannot change mid-year.
/// </summary>
[Collection("api")]
public class GlOptionsTests(ConbaseFactory f)
{
    private const decimal M = 1_000_000m;

    [Fact]
    public async Task Periodic_method_and_april_fiscal_year_drive_the_closing()
    {
        var api = await f.LoginAsync();
        var c = await api.OkAsync(api.PostAsync<CompanyDto>("/api/admin/companies", new { companyCode = TestData.Unique("KK"), companyName = "Công ty kiểm kê", baseCurrencyCode = "VND" }));
        api.UseCompany(c.Id);
        await api.OkAsync(api.PostAsync<int>("/api/gl/accounts/seed", new { }));
        await api.OkAsync(api.PostAsync<GlRunDto>("/api/gl/enable", new { startDate = "2026-01-02", confirm = true }));
        var role = (await api.OkAsync(api.GetAsync<IReadOnlyList<GlRoleDto>>("/api/gl/roles"))).ToDictionary(r => r.RoleCode, r => r.AccountId);
        Assert.NotNull(role[GlRoles.PeriodicCost]);
        var investor = await TestData.CreateInvestorAsync(api);
        var project = (await TestData.CreateProjectAsync(api, investor.Id)).Id;

        // ---- options: validation, defaults, change
        var s0 = await api.OkAsync(api.GetAsync<GlSettingDto>("/api/gl/setting"));
        Assert.Equal((GlOptions.Perpetual, 1), (s0.InventoryMethod, s0.FiscalYearStartMonth));
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PutAsync<GlSettingDto>("/api/gl/setting/options", new { inventoryMethod = "FIFO", fiscalYearStartMonth = 4 })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PutAsync<GlSettingDto>("/api/gl/setting/options", new { inventoryMethod = "PERIODIC", fiscalYearStartMonth = 13 })).Status);
        var s1 = await api.OkAsync(api.PutAsync<GlSettingDto>("/api/gl/setting/options",
            new { inventoryMethod = "periodic", fiscalYearStartMonth = 4, rowVersion = s0.RowVersion }));
        Assert.Equal((GlOptions.Periodic, 4), (s1.InventoryMethod, s1.FiscalYearStartMonth));

        // ---- opening work in progress 20 m (before the fiscal year), production cost 80 m this year, revenue 150 m
        object L(long account, decimal debit, decimal credit, long? p = null) => new { accountId = account, debit, credit, projectId = p };
        Task<GlEntryDetail> Entry(string date, params object[] lines) =>
            api.OkAsync(api.PostAsync<GlEntryDetail>("/api/gl/entries", new { entryDate = date, kind = "MANUAL", description = "Bút toán thử", lines }));
        await Entry("2026-03-15", L(role[GlRoles.WipMaterial]!.Value, 20 * M, 0, project), L(role["BANK"]!.Value, 0, 20 * M));
        await Entry("2026-05-15", L(role[GlRoles.WipLabor]!.Value, 80 * M, 0, project), L(role["BANK"]!.Value, 0, 80 * M));
        await Entry("2026-06-20", L(role["BANK"]!.Value, 150 * M, 0), L(role["REVENUE"]!.Value, 0, 150 * M, project));

        // ---- carry-forward only at the fiscal year end (31/03), not 30/06 or 31/12
        Assert.Equal(HttpStatusCode.BadRequest,
            (await api.PostAsync<GlClosingPreview>("/api/gl/closings/preview", new { to = "2026-06-30", carryForward = true })).Status);

        // ---- default "from" is the start of the fiscal year; WIP passes through 631; cost of sales 60 m leaves 40 m as closing WIP
        var p = await api.OkAsync(api.PostAsync<GlClosingPreview>("/api/gl/closings/preview",
            new { to = "2026-06-30", cogs = new[] { new { projectId = project, amount = 60 * M } } }));
        Assert.Empty(p.Blockers);
        Assert.Equal(new DateOnly(2026, 4, 1), p.From);
        Assert.False(p.CanCarryForward);
        Assert.Equal(["PROD", "COGS", "WIPEND"], p.Entries.Select(e => e.Step).Take(3));
        Assert.Equal(100 * M, p.Entries[0].Lines.Where(l => l.AccountCode == "631").Sum(l => l.Debit));
        Assert.Equal(60 * M, p.Entries[1].Lines.Single(l => l.AccountCode == "631").Credit);
        Assert.Equal(40 * M, p.Entries[2].Lines.Single(l => l.AccountCode == "631").Credit);

        // ---- E21: cost of sales by accepted work – a project without budget / contract value falls back to the whole work in progress, with a warning
        var r = await api.OkAsync(api.PostAsync<GlClosingPreview>("/api/gl/closings/preview", new { to = "2026-06-30", cogsBasis = "RATIO" }));
        var proj = r.Projects.Single(x => x.ProjectId == project);
        if (proj.CostRatio is { } ratio) Assert.Equal(Math.Min(100 * M, decimal.Round(150 * M * ratio, 0)), proj.Suggested, 0);
        else
        {
            Assert.Equal(100 * M, proj.Suggested);
            Assert.Contains(r.Warnings, w => w.Contains("chưa có ngân sách chi phí"));
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsync<GlClosingPreview>("/api/gl/closings/preview", new { to = "2026-06-30", cogsBasis = "X" })).Status);

        // ---- after a mid-year closing the options are locked until the fiscal year end
        await api.OkAsync(api.PostAsync<GlClosingDto>("/api/gl/closings",
            new { to = "2026-06-30", cogs = new[] { new { projectId = project, amount = 60 * M } }, confirm = true }));
        var locked = await api.PutAsync<GlSettingDto>("/api/gl/setting/options", new { inventoryMethod = "PERPETUAL", fiscalYearStartMonth = 4 });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, locked.Status);
        Assert.Equal("OPTIONS_MID_YEAR", locked.Error!.Code);

        // ---- B01 comparative column is the start of the fiscal year (31/03/2026): the opening WIP 20 m is there
        var b01 = await api.OkAsync(api.GetAsync<GlStatement>("/api/gl/statements/b01?asOf=2026-06-30"));
        Assert.Equal(new DateOnly(2026, 3, 31), b01.PreviousTo);
    }
}
