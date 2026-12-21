using System.Net;
using Conbase.Application.Construction;
using Conbase.Application.Contracts;
using Conbase.Application.Estimates;
using Conbase.Application.Finance;
using Conbase.Application.Inventory;
using Conbase.Application.Purchasing;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Acceptance scenarios of docs/18 §6 not covered by the step tests: two projects with different WBS trees; material bought, received, invoiced, issued
/// to a WBS and paid counted once (committed at the order, incurred at the issue date on the WBS of the issue); labour posted unallocated then split;
/// several contracts on one WBS item; audit trail of allocation / budget / settlement.
/// </summary>
[Collection("api")]
public class CostAcceptanceTests(ConbaseFactory f)
{
    private static string Url(long projectId) => $"/api/projects/{projectId}/cost-allocation";
    private static object Line(long? wbs, decimal basis) => new { wbsItemId = wbs, costCodeId = (long?)null, basisValue = basis, note = (string?)null };
    private static object Save(string type, long id, object[] lines) =>
        new { sourceType = type, sourceId = id, method = "RATIO", lines, reason = (string?)null, expectedVersionNo = (int?)null };

    private static async Task<long> WbsAsync(ApiClient api, long projectId, string code, string name, long? parentId = null) =>
        (await api.OkAsync(api.PostAsync<ProjectProgress>($"/api/projects/{projectId}/wbs", new { parentId, wbsCode = code, wbsName = name, weight = 1m })))
        .Items.Single(i => i.WbsCode == code).Id;

    private static Task<CostControl> ControlAsync(ApiClient api, long projectId) => api.OkAsync(api.GetAsync<CostControl>($"/api/projects/{projectId}/cost-control"));
    private static decimal At(CostControl c, long? wbs, Func<CostControlRow, decimal> pick) => c.Rows.Where(r => r.WbsItemId == wbs).Sum(pick);

    [Fact]
    public async Task Material_is_committed_at_the_order_and_incurred_once_at_the_issue_on_its_wbs_in_its_own_project()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var p = await Fin.ActiveProjectAsync(f, admin, director);
        var q = await Fin.ActiveProjectAsync(f, admin, director);
        // two different trees; the same code may exist in both projects
        var pA = await WbsAsync(admin, p.Id, "01", "Móng");
        var pB = await WbsAsync(admin, p.Id, "02", "Thân");
        var qRoot = await WbsAsync(admin, q.Id, "A", "Hạ tầng");
        var q1 = await WbsAsync(admin, q.Id, "01", "Đường nội bộ", qRoot);
        var steel = await Commercial.ActiveMaterialAsync(admin, "Thép " + TestData.Unique("T"));
        var (supplier, _) = await Commercial.SupplierAsync(f, admin, "NCC thép " + TestData.Unique("S"));
        var site = await Ops.WarehouseAsync(admin, "SITE", p.Id, "Kho công trường");

        // ---- order 100 × 50 000 allocated to 01 → committed 5 000 000 on 01, nothing incurred
        var po = await admin.OkAsync(admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = p.Id, supplierPartnerId = supplier.PartnerId, currencyCode = "VND",
            lines = new[] { new { materialId = steel.Id, quantity = 100m, unitPrice = 50_000m, vatRate = 10m } },
        }));
        await admin.OkAsync(admin.PostAsync<CostSourceDetail>(Url(p.Id), Save("PO", po.Id, [Line(pA, 100)])));
        po = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/submit", null));
        await Commercial.ApproveAsync(director, po.WorkflowInstanceId!.Value);
        po = await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po.Id}"));
        var c = await ControlAsync(admin, p.Id);
        Assert.Equal((5_000_000m, 0m), (At(c, pA, r => r.Committed), c.Incurred));

        // ---- receipt into the site warehouse is stock, not cost; the invoice of the order only reconciles
        var receipt = await admin.OkAsync(admin.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new { warehouseId = site.Id }));
        receipt = await admin.OkAsync(admin.PutAsync<StockDocDetail>($"/api/stock-documents/{receipt.Id}", new
        {
            docType = "RECEIPT", warehouseId = site.Id, poId = po.Id, rowVersion = receipt.RowVersion,
            lines = new[] { new { materialId = steel.Id, quantity = 100m, poLineId = po.Lines.Single().Id } },
        }));
        await Ops.PostAsync(admin, receipt);
        var inv = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices", new
        {
            partnerId = supplier.PartnerId, projectId = p.Id, poId = po.Id, invoiceNo = TestData.Unique("HD"), invoiceDate = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd"),
            subtotalAmount = 5_000_000m, vatAmount = 500_000m,
        }));
        await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/post", null));
        c = await ControlAsync(admin, p.Id);
        Assert.Equal((5_000_000m, 0m), (c.Committed, c.Incurred));

        // ---- issue 40 to work 02: incurred 2 000 000 on 02 dated at the issue; a return of 10 takes 500 000 back
        var issue = await Ops.DocAsync(admin, new
        {
            docType = "ISSUE", warehouseId = site.Id, projectId = p.Id, wbsItemId = pB, lines = new[] { new { materialId = steel.Id, quantity = 40m } },
        });
        Assert.Equal(pB, issue.WbsItemId);
        c = await ControlAsync(admin, p.Id);
        Assert.Equal((2_000_000m, 0m), (At(c, pB, r => r.Incurred), At(c, pA, r => r.Incurred)));
        Assert.Equal(5_000_000m, c.Committed);                                   // the issue does not commit again
        await using (var cn = new SqlConnection(f.ConnectionString))
        {
            var (date, wbs) = await cn.QuerySingleAsync<(DateTime, long?)>(
                "SELECT EntryDate, WbsItemId FROM fin.ProjectLedger WHERE SourceType = N'STOCK' AND SourceId = @id AND Stage = N'INCURRED'", new { id = issue.Id });
            Assert.Equal((issue.DocDate.ToDateTime(TimeOnly.MinValue), (long?)pB), (date.Date, wbs));
            // one INCURRED line for the material (the issue) – none from the receipt or the order invoice
            Assert.Equal(1, await cn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM fin.ProjectLedger WHERE ProjectId = @p AND Category = N'COST' AND Stage = N'INCURRED'", new { p = p.Id }));
        }
        var ret = await Ops.DocAsync(admin, new
        {
            docType = "RETURN_FROM_SITE", warehouseId = site.Id, projectId = p.Id, wbsItemId = pB, lines = new[] { new { materialId = steel.Id, quantity = 10m } },
        });
        Assert.Equal("POSTED", ret.Status);
        c = await ControlAsync(admin, p.Id);
        Assert.Equal(1_500_000m, At(c, pB, r => r.Incurred));
        // H-02: the order (01) is consumed by the material issued to 02 – EAC 5 000 000, not 5 000 000 + 1 500 000
        Assert.Equal((5_000_000m, 3_500_000m, 1_500_000m), (c.EstimateAtCompletion, At(c, pA, r => r.EstimateAtCompletion), At(c, pB, r => r.EstimateAtCompletion)));

        // ---- the other project's tree and figures are untouched; WBS of P cannot be used on Q's documents
        var cq = await ControlAsync(admin, q.Id);
        Assert.Equal((0m, 0m), (cq.Committed, cq.Incurred));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "ISSUE", warehouseId = site.Id, projectId = p.Id, wbsItemId = q1, lines = new[] { new { materialId = steel.Id, quantity = 1m } },
        })).Status);
    }

    [Fact]
    public async Task Labour_is_split_after_import_and_several_contracts_add_up_on_one_wbs_with_an_audit_trail()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var p = await Fin.ActiveProjectAsync(f, admin, director);
        var a = await WbsAsync(admin, p.Id, "01", "Móng");
        var b = await WbsAsync(admin, p.Id, "02", "Thân");

        // ---- labour batch from HrOnline: incurred, not allocated until split 70 / 30
        var year = 1950 + Random.Shared.Next(0, 49);
        var period = await admin.OkAsync(admin.PostAsync<Conbase.Application.Admin.FiscalPeriodDto>("/api/admin/fiscal-periods", new
        {
            periodCode = $"{year}-07", startDate = $"{year}-07-01", endDate = $"{year}-07-31",
        }));
        var labor = (await admin.OkAsync(admin.PostAsync<List<LaborImportDto>>($"/api/projects/{p.Id}/labor-costs", new
        {
            fiscalPeriodId = period.Id, hrOnlineBatchRef = TestData.Unique("HRO"), employeeCount = 20, amount = 100_000_000m,
        }))).Single();
        var c = await ControlAsync(admin, p.Id);
        Assert.Equal(100_000_000m, At(c, null, r => r.Incurred));
        await admin.OkAsync(admin.PostAsync<CostSourceDetail>(Url(p.Id), Save("LABOR", labor.Id, [Line(a, 70), Line(b, 30)])));
        c = await ControlAsync(admin, p.Id);
        Assert.Equal((70_000_000m, 30_000_000m, 0m), (At(c, a, r => r.Incurred), At(c, b, r => r.Incurred), At(c, null, r => r.Incurred)));
        Assert.Equal(100_000_000m, c.Incurred);                                  // the split never changes the total

        // ---- two subcontracts with different subcontractors, both on work 01: committed adds up on 01
        var boq = await Procurement.ApprovedBoqAsync(admin, director, p.Id);
        var item = boq.Items.Single(i => i.ItemNo == "A.1");
        async Task<ContractDetail> ContractAsync(string name, decimal qty)
        {
            var (sub, _) = await Commercial.SupplierAsync(f, admin, name + " " + TestData.Unique("S"), "SUBCONTRACTOR");
            var ct = await admin.OkAsync(admin.PostAsync<ContractDetail>("/api/contracts", new
            {
                contractType = "SUBCONTRACT", projectId = p.Id, partnerId = sub.PartnerId, contractName = "Hợp đồng " + TestData.Unique("C"), signedDate = "2026-01-10",
                currencyCode = "VND", originalValue = 0m, vatRate = 8m, advancePercent = 0m, retentionPercent = 0m, warrantyMonths = 12, pricingType = "UNIT_PRICE",
                lines = new[] { new { boqItemId = item.Id, quantity = qty, unitPrice = 1_000_000m } },
                paymentTerms = new object[] { new { description = "Theo nghiệm thu", termType = "PROGRESS", percent = 100m, dueDays = 15 } },
            }));
            await admin.OkAsync(admin.PostAsync<CostSourceDetail>(Url(p.Id), Save("CONTRACT", ct.Id, [Line(a, 100)])));
            ct = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/{ct.Id}/submit", null));
            await Commercial.ApproveAsync(director, ct.WorkflowInstanceId!.Value);
            return ct;
        }
        var c1 = await ContractAsync("Thầu phụ cọc", 30m);
        var c2 = await ContractAsync("Thầu phụ đào đất", 20m);
        c = await ControlAsync(admin, p.Id);
        Assert.Equal(50_000_000m, At(c, a, r => r.Committed));
        Assert.Equal(0m, At(c, b, r => r.Committed));
        // two acceptances of the first contract (stages) inherit its split: incurred on 01 grows stage by stage
        await Fin.ApprovedAcceptanceAsync(admin, director, "SUBCONTRACTOR", p.Id, c1.Id, item.Id, 10m);
        await Fin.ApprovedAcceptanceAsync(admin, director, "SUBCONTRACTOR", p.Id, c1.Id, item.Id, 5m);
        c = await ControlAsync(admin, p.Id);
        Assert.Equal(70_000_000m + 15_000_000m, At(c, a, r => r.Incurred));
        Assert.Equal(50_000_000m, c.Committed);                                  // acceptances do not commit again

        // ---- audit trail: each allocation and the labour import are logged
        await using var cn = new SqlConnection(f.ConnectionString);
        Assert.Equal(3, await cn.ExecuteScalarAsync<int>("""
            SELECT COUNT(*) FROM core.AuditLog l JOIN fin.CostAllocation x ON x.Id = l.EntityId
            WHERE l.EntityName = N'fin.CostAllocation' AND x.ProjectId = @p
            """, new { p = p.Id }));
        Assert.Equal(1, await cn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'fin.LaborCostImport' AND EntityId = @id", new { id = labor.Id }));
    }
}
