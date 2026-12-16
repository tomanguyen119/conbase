using System.Net;
using Conbase.Application.Accounting;
using Conbase.Application.Admin;
using Conbase.Application.Finance;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Tax returns (V055) in a fresh company: 01/GTGT takes sales by rate from the output VAT register and input VAT from the ledger, checks one
/// against the other, keeps one return per period (monthly or quarterly, never both), freezes the figures when finalized and points out later
/// changes, which a supplementary return picks up; the CIT sheets take the profit from B02 and the quarters already finalized.
/// </summary>
[Collection("api")]
public class TaxReturnTests(ConbaseFactory f)
{
    private const decimal M = 1_000_000m;
    private const string Url = "/api/gl/tax-returns";

    private static Dictionary<string, TaxLine> Lines(TaxReturnDetail d) => d.Lines.ToDictionary(l => l.Code);

    private static async Task<ArInvoiceDetail> SaleAsync(ApiClient api, long project, long partner, string date, params object[] lines)
    {
        var inv = await api.OkAsync(api.PostAsync<ArInvoiceDetail>("/api/ar-invoices", new
        {
            projectId = project, partnerId = partner, invoiceSeries = "C26TBB", invoiceNo = TestData.Unique("HD"), invoiceDate = date,
            subtotalAmount = 0m, vatAmount = 0m, description = "Bán hàng", lines,
        }));
        return await api.OkAsync(api.PostAsync<ArInvoiceDetail>($"/api/ar-invoices/{inv.Id}/post", null));
    }

    private static object Line(decimal amount, string rate) => new { description = "Hàng " + rate, amount, vatRateCode = rate };

    [Fact]
    public async Task Vat_and_cit_returns_are_computed_from_the_data_frozen_when_finalized_and_corrected_by_a_supplement()
    {
        var api = await f.LoginAsync();
        var c = await api.OkAsync(api.PostAsync<CompanyDto>("/api/admin/companies", new { companyCode = TestData.Unique("TK"), companyName = "Công ty tờ khai", baseCurrencyCode = "VND" }));
        api.UseCompany(c.Id);
        await api.OkAsync(api.PostAsync<int>("/api/gl/accounts/seed", new { }));
        await api.OkAsync(api.PostAsync<GlRunDto>("/api/gl/enable", new { startDate = "2026-01-02", confirm = true }));
        var role = (await api.OkAsync(api.GetAsync<IReadOnlyList<GlRoleDto>>("/api/gl/roles"))).ToDictionary(r => r.RoleCode, r => r.AccountId!.Value);
        var investor = await TestData.CreateInvestorAsync(api);
        var project = (await TestData.CreateProjectAsync(api, investor.Id)).Id;

        // ---- Q3/2026: purchase with 10 m input VAT (manual entry, no document), admin expense 60 m, sales 200 m @10 %, 40 m @8 %, 20 m @5 %
        await api.OkAsync(api.PostAsync<GlEntryDetail>("/api/gl/entries", new
        {
            entryDate = "2026-08-10", kind = "MANUAL", description = "Mua vật tư",
            lines = new object[] { new { accountId = role["WIP_MATERIAL"], debit = 100 * M, credit = 0m, projectId = project }, new { accountId = role["VAT_IN"], debit = 10 * M, credit = 0m },
                new { accountId = role["BANK"], debit = 0m, credit = 110 * M } },
        }));
        await api.OkAsync(api.PostAsync<GlEntryDetail>("/api/gl/entries", new
        {
            entryDate = "2026-08-11", kind = "MANUAL", description = "Chi phí quản lý",
            lines = new object[] { new { accountId = role["ADMIN_EXPENSE"], debit = 60 * M, credit = 0m }, new { accountId = role["BANK"], debit = 0m, credit = 60 * M } },
        }));
        await SaleAsync(api, project, investor.Id, "2026-08-20", Line(200 * M, "10"), Line(40 * M, "8"), Line(20 * M, "5"));

        // ---- draft 01/GTGT Q3: sales by rate, input VAT from the ledger, the ledger agrees with the register
        var vat = await api.OkAsync(api.PostAsync<TaxReturnDetail>(Url, new { formCode = "01/GTGT", periodKind = "Q", year = 2026, periodNo = 3, values = new Dictionary<string, decimal?> { ["23"] = 100 * M } }));
        Assert.Equal(("DRAFT", 0, "Quý 3/2026", true), (vat.Return.Status, vat.Return.SupplementNo, vat.PeriodLabel, vat.CanFinalize));
        var v = Lines(vat);
        Assert.Equal((20 * M, 1 * M, 240 * M, 232 * M / 10, 260 * M, 242 * M / 10), (v["30"].Amount, v["31"].Amount, v["32"].Amount, v["33"].Amount, v["27"].Amount, v["28"].Amount));
        Assert.Equal((100 * M, true, 10 * M, 10 * M, 142 * M / 10, 0m, 142 * M / 10), (v["23"].Amount, v["23"].IsManual, v["24"].Amount, v["25"].Amount, v["36"].Amount, v["22"].Amount, v["40"].Amount));
        Assert.Equal((40 * M, 800_000m), (v["PL8"].Amount, v["PL8G"].Amount));
        var relief = Assert.Single(vat.Relief); // Phụ lục giảm thuế GTGT: the 8 % line
        Assert.Equal((40 * M, 32 * M / 10, 800_000m, "Hàng 8"), (relief.Amount, relief.VatAmount, relief.Reduced, relief.Description));
        Assert.Null(vat.Amendment);
        Assert.All(vat.Checks, ch => Assert.True(ch.Ok, ch.Label + " " + ch.Detail));
        Assert.Contains(vat.Warnings, w => w.Contains("8%"));
        Assert.Contains(vat.Warnings, w => w.Contains("[22]"));
        Assert.Contains(vat.Warnings, w => w.Contains("không gắn chứng từ mua"));
        var inputRow = Assert.Single(vat.Inputs);
        Assert.Equal((10 * M, (decimal?)null), (inputRow.Vat, inputRow.Value));
        Assert.Equal(3, vat.Outputs.Count);

        // ---- one return per period, monthly and quarterly never both, only typed indicators, amounts checked
        Assert.Equal("TAX_RETURN_EXISTS", (await api.PostAsync<TaxReturnDetail>(Url, new { formCode = "01/GTGT", periodKind = "Q", year = 2026, periodNo = 3 })).Error!.Code);
        Assert.Equal("TAX_PERIOD_OVERLAP", (await api.PostAsync<TaxReturnDetail>(Url, new { formCode = "01/GTGT", periodKind = "M", year = 2026, periodNo = 8 })).Error!.Code);
        Assert.Equal("TAX_SUPPLEMENT_NEEDS_FINAL", (await api.PostAsync<TaxReturnDetail>(Url, new { formCode = "01/GTGT", periodKind = "Q", year = 2026, periodNo = 3, supplement = true })).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PutAsync<TaxReturnDetail>($"{Url}/{vat.Return.Id}", new { values = new Dictionary<string, decimal?> { ["24"] = 1m } })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PutAsync<TaxReturnDetail>($"{Url}/{vat.Return.Id}", new { values = new Dictionary<string, decimal?> { ["37"] = -1m } })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PutAsync<TaxReturnDetail>($"{Url}/{vat.Return.Id}", new { values = new Dictionary<string, decimal?> { ["42"] = 1m } })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsync<TaxReturnDetail>(Url, new { formCode = "01/GTGT", periodKind = "Y", year = 2026 })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PutAsync<TaxReturnDetail>($"{Url}/{vat.Return.Id}", new { rowVersion = "%%%" })).Status);

        // ---- VAT paid where the site is ([39a]); stale row version refused; finalize freezes
        vat = await api.OkAsync(api.PutAsync<TaxReturnDetail>($"{Url}/{vat.Return.Id}", new
            { values = new Dictionary<string, decimal?> { ["23"] = 100 * M, ["39a"] = 42 * M / 10 }, note = "Có công trình ngoại tỉnh", rowVersion = vat.Return.RowVersion }));
        Assert.Equal((10 * M, 10 * M), (Lines(vat)["40"].Amount, vat.Return.PayableAmount));
        Assert.Equal(HttpStatusCode.Conflict, (await api.PutAsync<TaxReturnDetail>($"{Url}/{vat.Return.Id}", new { rowVersion = Convert.ToBase64String(new byte[8]) })).Status);
        vat = await api.OkAsync(api.PostAsync<TaxReturnDetail>($"{Url}/{vat.Return.Id}/finalize", null));
        Assert.Equal(("FINAL", false, true, true), (vat.Return.Status, vat.CanManage, vat.CanSupplement, vat.CanCancel));
        Assert.Equal("TAX_RETURN_NOT_DRAFT", (await api.PutAsync<TaxReturnDetail>($"{Url}/{vat.Return.Id}", new { note = "x" })).Error!.Code);

        // ---- a sale found later: the finalized return keeps its figures and says the data changed; a supplement takes it with the typed figures
        await SaleAsync(api, project, investor.Id, "2026-09-10", Line(10 * M, "10"));
        var frozen = await api.OkAsync(api.GetAsync<TaxReturnDetail>($"{Url}/{vat.Return.Id}"));
        Assert.Equal((10 * M, false), (Lines(frozen)["40"].Amount, frozen.Live));
        Assert.Contains(frozen.Warnings, w => w.Contains("thay đổi sau khi chốt"));
        var sup = await api.OkAsync(api.PostAsync<TaxReturnDetail>(Url, new { formCode = "01/GTGT", periodKind = "Q", year = 2026, periodNo = 3, supplement = true }));
        Assert.Equal((1, 11 * M, 42 * M / 10, true), (sup.Return.SupplementNo, Lines(sup)["40"].Amount, Lines(sup)["39a"].Amount, Lines(sup)["39a"].IsManual));
        // 01/KHBS: the indicators that changed, the tax increase and the late-payment interest estimate from the deadline (31/10 Saturday → 02/11)
        var am = sup.Amendment!;
        Assert.Equal((vat.Return.Id, 0, 1 * M, 0m, new DateOnly(2026, 11, 2)), (am.PreviousId, am.PreviousSupplementNo, am.PayableIncrease, am.PayableDecrease, am.Deadline));
        Assert.Equal((10 * M, 1 * M), (am.Lines.Single(l => l.Code == "32").Difference, am.Lines.Single(l => l.Code == "40").Difference));
        Assert.DoesNotContain(am.Lines, l => l.Code == "39a");
        Assert.Equal(decimal.Round(1 * M * 0.0003m * am.LateDays, 0, MidpointRounding.AwayFromZero), am.LateInterestEstimate);
        Assert.Equal("TAX_SUPPLEMENT_EXISTS", (await api.PostAsync<TaxReturnDetail>($"{Url}/{vat.Return.Id}/cancel", new { reason = "Sai" })).Error!.Code);
        Assert.False((await api.OkAsync(api.GetAsync<TaxReturnDetail>($"{Url}/{vat.Return.Id}"))).CanCancel);

        // ---- the current period cannot be finalized
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        var open = await api.OkAsync(api.PostAsync<TaxReturnDetail>(Url, new { formCode = "01/GTGT", periodKind = "M", year = today.Year, periodNo = today.Month }));
        Assert.False(open.CanFinalize);
        Assert.Equal("TAX_PERIOD_OPEN", (await api.PostAsync<TaxReturnDetail>($"{Url}/{open.Return.Id}/finalize", null)).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsync<TaxReturnDetail>(Url, new { formCode = "01/GTGT", periodKind = "M", year = today.Year + 1, periodNo = 1 })).Status);

        // ---- provisional CIT Q3: profit to date from B02 (270 − 60), adjustments, default rate 20 %
        var q3 = await api.OkAsync(api.PostAsync<TaxReturnDetail>(Url, new { formCode = "TNDN_Q", year = 2026, periodNo = 3, values = new Dictionary<string, decimal?> { ["T2"] = 10 * M } }));
        var q = Lines(q3);
        Assert.Equal((210 * M, 220 * M, 20m, 44 * M, 0m, 44 * M), (q["T1"].Amount, q["T6"].Amount, q["T7"].Amount, q["T8"].Amount, q["T9"].Amount, q["T10"].Amount));
        Assert.Contains(q3.Warnings, w => w.Contains("quý trước"));
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PutAsync<TaxReturnDetail>($"{Url}/{q3.Return.Id}", new { taxRate = 60m })).Status);
        q3 = await api.OkAsync(api.PostAsync<TaxReturnDetail>($"{Url}/{q3.Return.Id}/finalize", null));
        Assert.Equal((44 * M, "FINAL"), (q3.Return.PayableAmount, q3.Return.Status));

        // ---- 03/TNDN 2026: A1 from B02, non-deductible expense, the quarter already paid; the year is not over → draft only
        var y = await api.OkAsync(api.PostAsync<TaxReturnDetail>(Url, new { formCode = "03/TNDN", year = 2026, taxRate = 20m, values = new Dictionary<string, decimal?> { ["B4"] = 15 * M } }));
        var yl = Lines(y);
        Assert.Equal((210 * M, 15 * M, 225 * M, 225 * M, 45 * M, 44 * M, 1 * M, 0m), (yl["A1"].Amount, yl["B1"].Amount, yl["B12"].Amount, yl["C4"].Amount, yl["X4"].Amount, yl["X5"].Amount, yl["X6"].Amount, yl["X8"].Amount));
        Assert.Contains(y.Checks, ch => !ch.Ok && ch.Label.Contains("B02 mã 51"));
        Assert.Equal("TAX_PERIOD_OPEN", (await api.PostAsync<TaxReturnDetail>($"{Url}/{y.Return.Id}/finalize", null)).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsync<TaxReturnDetail>($"{Url}/{y.Return.Id}/cancel", new { reason = " " })).Status);
        y = await api.OkAsync(api.PostAsync<TaxReturnDetail>($"{Url}/{y.Return.Id}/cancel", new { reason = "Lập lại" }));
        Assert.Equal(("CANCELLED", "Lập lại"), (y.Return.Status, y.Return.CancelReason));
        await api.OkAsync(api.PostAsync<TaxReturnDetail>(Url, new { formCode = "03/TNDN", year = 2026 })); // a cancelled return frees the period

        var list = await api.OkAsync(api.GetAsync<IReadOnlyList<TaxReturnDto>>($"{Url}?year=2026"));
        Assert.Equal(5, list.Count(r => r.PeriodKind != "M")); // VAT Q3 + supplement, CIT Q3, 03/TNDN cancelled + new
    }

    [Fact]
    public async Task Tax_returns_need_manage_rights_to_change_and_view_rights_to_read()
    {
        var admin = await f.LoginAsync();
        var viewer = await f.LoginAsync((await TestData.CreateUserAsync(f, admin, "tkv", [("VIEWER", "COMPANY", null)])).UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync<IReadOnlyList<TaxReturnDto>>(Url)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<TaxReturnDetail>(Url, new { formCode = "01/GTGT", periodKind = "M", year = 2026, periodNo = 1 })).Status);
        var engineer = await f.LoginAsync((await TestData.CreateUserAsync(f, admin, "tke", [("SITE_ENGINEER", "COMPANY", null)])).UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.GetAsync<IReadOnlyList<TaxReturnDto>>(Url)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<TaxReturnDetail>($"{Url}/999999999")).Status);
    }
}
