using System.Net;
using Conbase.Application.Admin;
using Conbase.Application.Construction;
using Conbase.Application.Finance;
using Conbase.Application.Inventory;
using Conbase.Application.Purchasing;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// V069 – split of one document line (overrides the document split for that line), WBS items that do not receive cost (groups), spreading unallocated
/// overheads over the WBS by budget / direct cost, and the company WBS code pattern.
/// </summary>
[Collection("api")]
public class CostLineSpreadTests(ConbaseFactory f)
{
    private static readonly string Today = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");
    private static string Url(long projectId) => $"/api/projects/{projectId}/cost-allocation";
    private static object Line(long? wbs, decimal basis) => new { wbsItemId = wbs, costCodeId = (long?)null, basisValue = basis, note = (string?)null };

    private static object Save(string type, long id, string method, object[] lines, int? expected, long? sourceLineId = null, string? reason = null) =>
        new { sourceType = type, sourceId = id, sourceLineId, method, lines, reason, expectedVersionNo = expected };

    private static async Task<long> WbsAsync(ApiClient api, long projectId, string code, string name, long? parentId = null) =>
        (await api.OkAsync(api.PostAsync<ProjectProgress>($"/api/projects/{projectId}/wbs", new { parentId, wbsCode = code, wbsName = name, weight = 1m })))
        .Items.Single(i => i.WbsCode == code).Id;

    private static async Task<CostBreakdown> BreakdownAsync(ApiClient api, long projectId) => await api.OkAsync(api.GetAsync<CostBreakdown>($"{Url(projectId)}/breakdown"));
    private static decimal At(CostBreakdown b, long? wbs, Func<CostBreakdownRow, decimal> pick) => b.Rows.Where(r => r.WbsItemId == wbs).Sum(pick);

    [Fact]
    public async Task A_line_split_overrides_the_document_split_for_that_line_only_and_groups_receive_no_cost()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var p = await Fin.ActiveProjectAsync(f, admin, director);
        var group = await WbsAsync(admin, p.Id, "01", "Phần ngầm");
        var a = await WbsAsync(admin, p.Id, "01.01", "Móng", group);
        var b = await WbsAsync(admin, p.Id, "01.02", "Tầng hầm", group);
        var steel = await Commercial.ActiveMaterialAsync(admin, "Thép " + TestData.Unique("T"));
        var cement = await Commercial.ActiveMaterialAsync(admin, "Xi măng " + TestData.Unique("X"));
        var (supplier, _) = await Commercial.SupplierAsync(f, admin, "NCC " + TestData.Unique("S"));
        var url = Url(p.Id);

        // ---- "01" is a group: it does not receive cost (allocation refused, item flagged in the tree)
        var tree = await admin.OkAsync(admin.PostAsync<ProjectProgress>($"/api/projects/{p.Id}/wbs/{group}/cost-bearing", new { isCostBearing = false }));
        Assert.False(tree.Items.Single(i => i.Id == group).IsCostBearing);
        Assert.True(tree.Items.Single(i => i.Id == a).IsCostBearing);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync<ProjectProgress>($"/api/projects/{p.Id}/wbs/{long.MaxValue}/cost-bearing", new { isCostBearing = false })).Status);

        // ---- order with two lines: 100 × 50 000 steel + 200 × 10 000 cement
        var po = await admin.OkAsync(admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = p.Id, supplierPartnerId = supplier.PartnerId, currencyCode = "VND",
            lines = new[]
            {
                new { materialId = steel.Id, quantity = 100m, unitPrice = 50_000m, vatRate = 10m },
                new { materialId = cement.Id, quantity = 200m, unitPrice = 10_000m, vatRate = 10m },
            },
        }));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CostSourceDetail>(url, Save("PO", po.Id, "RATIO", [Line(group, 100)], null))).Status);
        await admin.OkAsync(admin.PostAsync<CostSourceDetail>(url, Save("PO", po.Id, "RATIO", [Line(a, 100)], null)));
        var steelLine = po.Lines.Single(l => l.MaterialId == steel.Id).Id;
        var cementLine = po.Lines.Single(l => l.MaterialId == cement.Id).Id;
        // a line can only be split once it is posted (the order is still a draft)
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CostSourceDetail>(url, Save("PO", po.Id, "RATIO", [Line(b, 100)], null, cementLine))).Status);
        po = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/submit", null));
        await Commercial.ApproveAsync(director, po.WorkflowInstanceId!.Value);

        var detail = await admin.OkAsync(admin.GetAsync<CostSourceDetail>($"{url}/sources/PO/{po.Id}"));
        Assert.Equal(2, detail.Lines.Count);
        Assert.Equal(2_000_000m, detail.Lines.Single(l => l.SourceLineId == cementLine).Committed);
        Assert.All(detail.Lines, l => Assert.Null(l.ActiveVersionNo));

        // validation: unknown line, VALUE not equal to the line amount, a group, a line split of a contract
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CostSourceDetail>(url, Save("PO", po.Id, "RATIO", [Line(b, 100)], null, long.MaxValue))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CostSourceDetail>(url, Save("PO", po.Id, "VALUE", [Line(b, 5_000_000)], null, cementLine))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CostSourceDetail>(url, Save("PO", po.Id, "RATIO", [Line(group, 100)], null, cementLine))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CostSourceDetail>(url, Save("CONTRACT", po.Id, "RATIO", [Line(b, 100)], null, cementLine))).Status);

        // ---- cement goes half / half to A and B; steel keeps the document split (all on A)
        detail = await admin.OkAsync(admin.PostAsync<CostSourceDetail>(url, Save("PO", po.Id, "VALUE", [Line(a, 1_000_000), Line(b, 1_000_000)], null, cementLine)));
        Assert.Equal(1, detail.Lines.Single(l => l.SourceLineId == cementLine).ActiveVersionNo);
        Assert.Null(detail.Lines.Single(l => l.SourceLineId == steelLine).ActiveVersionNo);
        Assert.Equal(1, detail.Source.ActiveVersionNo);                           // the document split is still version 1
        Assert.Contains(detail.Versions, v => v.SourceLineId == cementLine && v.Status == "ACTIVE");
        var bd = await BreakdownAsync(admin, p.Id);
        Assert.Equal((6_000_000m, 1_000_000m, 0m), (At(bd, a, r => r.Committed), At(bd, b, r => r.Committed), bd.UnallocatedCommitted));
        // a second "first" line split is a concurrent change; a new version needs a reason
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync<CostSourceDetail>(url, Save("PO", po.Id, "RATIO", [Line(b, 100)], null, cementLine, "x"))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CostSourceDetail>(url, Save("PO", po.Id, "RATIO", [Line(b, 100)], 1, cementLine))).Status);
        await admin.OkAsync(admin.PostAsync<CostSourceDetail>(url, Save("PO", po.Id, "RATIO", [Line(b, 100)], 1, cementLine, "Xi măng cho tầng hầm")));
        bd = await BreakdownAsync(admin, p.Id);
        Assert.Equal((5_000_000m, 2_000_000m), (At(bd, a, r => r.Committed), At(bd, b, r => r.Committed)));
        // a new document split does not touch the line split
        await admin.OkAsync(admin.PostAsync<CostSourceDetail>(url, Save("PO", po.Id, "RATIO", [Line(b, 100)], 1, reason: "Toàn bộ cho tầng hầm")));
        bd = await BreakdownAsync(admin, p.Id);
        Assert.Equal((0m, 7_000_000m), (At(bd, a, r => r.Committed), At(bd, b, r => r.Committed)));
        await admin.OkAsync(admin.PostAsync<CostSourceDetail>(url, Save("PO", po.Id, "RATIO", [Line(a, 100)], 2, reason: "Trả lại móng")));
        // withdrawing the line split: the line follows the document split again
        detail = await admin.OkAsync(admin.PostAsync<CostSourceDetail>($"{url}/cancel",
            new { sourceType = "PO", sourceId = po.Id, sourceLineId = cementLine, expectedVersionNo = 2, reason = "Theo phân bổ chung" }));
        Assert.Null(detail.Lines.Single(l => l.SourceLineId == cementLine).ActiveVersionNo);
        bd = await BreakdownAsync(admin, p.Id);
        Assert.Equal((7_000_000m, 0m), (At(bd, a, r => r.Committed), At(bd, b, r => r.Committed)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsync<CostSourceDetail>($"{url}/cancel",
            new { sourceType = "PO", sourceId = po.Id, sourceLineId = cementLine, expectedVersionNo = 2, reason = "lần nữa" })).Status);

        // ---- a stock issue naming the group is refused when it posts; on a leaf item it posts
        var site = await Ops.WarehouseAsync(admin, "SITE", p.Id, "Kho công trường");
        var receipt = await admin.OkAsync(admin.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new { warehouseId = site.Id }));
        await Ops.PostAsync(admin, receipt);
        var issue = await admin.OkAsync(admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "ISSUE", warehouseId = site.Id, projectId = p.Id, wbsItemId = group, lines = new[] { new { materialId = steel.Id, quantity = 10m } },
        }));
        var refused = await admin.PostAsync<StockDocDetail>($"/api/stock-documents/{issue.Id}/post", null);
        Assert.Equal("WBS_NOT_COST_BEARING", refused.Error!.Code);
        // turning the flag back on lets it post
        await admin.OkAsync(admin.PostAsync<ProjectProgress>($"/api/projects/{p.Id}/wbs/{group}/cost-bearing", new { isCostBearing = true }));
        Assert.Equal("POSTED", (await Ops.PostAsync(admin, issue)).Status);
    }

    [Fact]
    public async Task Unallocated_overheads_are_spread_by_direct_cost_or_budget_with_a_preview_and_history()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var p = await Fin.ActiveProjectAsync(f, admin, director);
        var a = await WbsAsync(admin, p.Id, "01", "Móng");
        var b = await WbsAsync(admin, p.Id, "02", "Thân");
        var c = await WbsAsync(admin, p.Id, "03", "Hoàn thiện");               // no direct cost yet
        var (supplier, _) = await Commercial.SupplierAsync(f, admin, "NCC dịch vụ " + TestData.Unique("S"));
        var url = Url(p.Id);
        var engUser = await TestData.CreateUserAsync(f, admin, "ks", [("SITE_ENGINEER", "PROJECT", p.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);

        async Task<ApInvoiceDetail> InvoiceAsync(decimal amount, string text)
        {
            var inv = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices", new
            {
                partnerId = supplier.PartnerId, projectId = p.Id, poId = (long?)null, invoiceNo = TestData.Unique("HD"), invoiceDate = Today,
                subtotalAmount = amount, vatAmount = 0m, description = text,
            }));
            return await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/post", null));
        }

        var direct1 = await InvoiceAsync(6_000_000m, "Thi công móng");
        var direct2 = await InvoiceAsync(2_000_000m, "Thi công thân");
        await admin.OkAsync(admin.PostAsync<CostSourceDetail>(url, Save("AP_INVOICE", direct1.Id, "RATIO", [Line(a, 100)], null)));
        await admin.OkAsync(admin.PostAsync<CostSourceDetail>(url, Save("AP_INVOICE", direct2.Id, "RATIO", [Line(b, 100)], null)));
        var overhead1 = await InvoiceAsync(1_000_000m, "Điện nước lán trại");
        var overhead2 = await InvoiceAsync(400_000m, "Bảo vệ công trường");

        // ---- validation and permission
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<CostSpreadResult>($"{url}/spread", new { basis = "DIRECT_COST" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CostSpreadResult>($"{url}/spread", new { basis = "AREA" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CostSpreadResult>($"{url}/spread", new { basis = "DIRECT_COST", apply = true })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CostSpreadResult>($"{url}/spread",
            new { basis = "DIRECT_COST", fromDate = "2026-05-01", toDate = "2026-04-01" })).Status);
        // no budget yet → nothing to weigh by
        Assert.Equal("NO_SPREAD_TARGET", (await admin.PostAsync<CostSpreadResult>($"{url}/spread", new { basis = "BUDGET" })).Error!.Code);

        // ---- preview by direct cost: A 6 / B 2 → 75 % / 25 %; C has no direct cost; nothing changes
        var preview = await admin.OkAsync(admin.PostAsync<CostSpreadResult>($"{url}/spread", new { basis = "DIRECT_COST" }));
        Assert.False(preview.Applied);
        Assert.Equal([(a, 75m), (b, 25m)], preview.Targets.Select(t => (t.WbsItemId, t.Percent)).ToList());
        Assert.Equal([overhead1.Id, overhead2.Id], preview.Sources.Select(s => s.SourceId).Order().ToList());
        Assert.All(preview.Sources, s => Assert.Equal("PREVIEW", s.Result));
        Assert.Equal(1_400_000m, (await BreakdownAsync(admin, p.Id)).UnallocatedIncurred);
        // choosing C only: it has no direct cost → no target
        Assert.Equal("NO_SPREAD_TARGET", (await admin.PostAsync<CostSpreadResult>($"{url}/spread", new { basis = "DIRECT_COST", wbsItemIds = new[] { c } })).Error!.Code);

        // ---- apply: each overhead gets a FACTOR split with the reason; the ledger is not rewritten
        var applied = await admin.OkAsync(admin.PostAsync<CostSpreadResult>($"{url}/spread", new { basis = "DIRECT_COST", reason = "Chi phí chung tháng", apply = true }));
        Assert.Equal((true, 2, 0), (applied.Applied, applied.Allocated, applied.Skipped));
        var bd = await BreakdownAsync(admin, p.Id);
        Assert.Equal((7_050_000m, 2_350_000m, 0m), (At(bd, a, r => r.Incurred), At(bd, b, r => r.Incurred), bd.UnallocatedIncurred));
        var detail = await admin.OkAsync(admin.GetAsync<CostSourceDetail>($"{url}/sources/AP_INVOICE/{overhead1.Id}"));
        var v = detail.Versions.Single();
        Assert.Equal(("FACTOR", "ACTIVE"), (v.Method, v.Status));
        Assert.Contains("Chi phí chung tháng", v.Reason);
        // a second run finds nothing left
        Assert.Empty((await admin.OkAsync(admin.PostAsync<CostSpreadResult>($"{url}/spread", new { basis = "DIRECT_COST" }))).Sources);
    }

    [Fact]
    public async Task Company_wbs_code_pattern_drives_the_next_code_of_its_projects()
    {
        var admin = await f.LoginAsync();
        // a company of its own: the pattern applies to every project of the company and must not leak into the other tests
        var other = await admin.OkAsync(admin.PostAsync<CompanyDto>("/api/admin/companies",
            new { companyCode = TestData.Unique("WB"), companyName = "Công ty mẫu mã WBS", baseCurrencyCode = "VND" }));
        admin.UseCompany(other.Id);
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var url = $"/api/projects/{project.Id}/wbs";

        var setting = await admin.OkAsync(admin.GetAsync<WbsSettingDto>("/api/wbs-templates/settings"));
        Assert.Equal(((string?)null, (string?)null), (setting.CodePattern, setting.RowVersion));
        Assert.Equal("01", (await admin.OkAsync(admin.GetAsync<WbsNextCode>($"{url}/next-code"))).Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<WbsSettingDto>("/api/wbs-templates/settings", new { codePattern = "{L1}{L2}" })).Status);
        setting = await admin.OkAsync(admin.PutAsync<WbsSettingDto>("/api/wbs-templates/settings", new { codePattern = "{PROJECT}-GD{L1}-{L2:000}" }));
        Assert.Equal("{PROJECT}-GD{L1}-{L2:000}", setting.CodePattern);
        // a stale copy is refused
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsync<WbsSettingDto>("/api/wbs-templates/settings", new { codePattern = "{L1}" })).Status);

        var first = (await admin.OkAsync(admin.GetAsync<WbsNextCode>($"{url}/next-code"))).Code;
        Assert.Equal(project.ProjectCode + "-GD01", first);
        var tree = await admin.OkAsync(admin.PostAsync<ProjectProgress>(url, new { parentId = (long?)null, wbsCode = first, wbsName = "Giai đoạn 1", weight = 1m }));
        var parent = tree.Items.Single(i => i.WbsCode == first).Id;
        Assert.Equal(first + "-001", (await admin.OkAsync(admin.GetAsync<WbsNextCode>($"{url}/next-code?parentId={parent}"))).Code);
        // level 3 is beyond the pattern → the default "parent.NN"
        tree = await admin.OkAsync(admin.PostAsync<ProjectProgress>(url, new { parentId = (long?)parent, wbsCode = first + "-001", wbsName = "Móng", weight = 1m }));
        var child = tree.Items.Single(i => i.WbsCode == first + "-001").Id;
        Assert.Equal(first + "-001.01", (await admin.OkAsync(admin.GetAsync<WbsNextCode>($"{url}/next-code?parentId={child}"))).Code);

        // clearing the pattern goes back to the default
        await admin.OkAsync(admin.PutAsync<WbsSettingDto>("/api/wbs-templates/settings", new { codePattern = (string?)null, rowVersion = setting.RowVersion }));
        Assert.Equal("02", (await admin.OkAsync(admin.GetAsync<WbsNextCode>($"{url}/next-code"))).Code);

        // a site engineer cannot change the company pattern
        var engUser = await TestData.CreateUserAsync(f, admin, "ks", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PutAsync<WbsSettingDto>("/api/wbs-templates/settings", new { codePattern = "{L1}" })).Status);
    }
}
