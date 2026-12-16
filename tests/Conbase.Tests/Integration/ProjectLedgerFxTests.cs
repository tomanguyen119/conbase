using Conbase.Application.Accounting;
using Conbase.Application.Admin;
using Conbase.Application.Purchasing;
using Conbase.Application.Workflow;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// V059: a USD purchase order commits its cost to the project in VND at the rate of the approval date (approval refused without a rate), keeping
/// the USD amount; the reconciliation with the order compares in USD; cancelling reverses the same VND and USD amounts.
/// </summary>
[Collection("api")]
public class ProjectLedgerFxTests(ConbaseFactory f)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    [Fact]
    public async Task Usd_order_commits_its_vnd_value_and_reconciles_in_usd()
    {
        var admin = await f.LoginAsync();
        var c = await admin.OkAsync(admin.PostAsync<CompanyDto>("/api/admin/companies", new { companyCode = TestData.Unique("FXP"), companyName = "Công ty dự án ngoại tệ", baseCurrencyCode = "VND" }));
        admin.UseCompany(c.Id);
        var dirUser = await TestData.CreateUserAsync(f, admin, "dirfxp", [("DIRECTOR", "TENANT", null)], c.Id);
        var director = await f.LoginAsync(dirUser.UserName, TestData.Password);
        director.UseCompany(c.Id);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var crane = await Commercial.ActiveMaterialAsync(admin, "Cẩu nhập khẩu", "KG");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC Singapore");

        var po = await admin.OkAsync(admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = project.Id, supplierPartnerId = s.PartnerId, currencyCode = "USD",
            lines = new[] { new { materialId = crane.Id, quantity = 2m, unitPrice = 500m, vatRate = 10m } },
        }));
        po = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/submit", null));

        // ---- no USD rate: the approval is refused and nothing is committed
        var tasks = await director.OkAsync(director.GetAsync<PagedResult<TaskListItem>>("/api/workflow/tasks?pageSize=200"));
        var task = Assert.Single(tasks.Items, t => t.InstanceId == po.WorkflowInstanceId);
        var refused = await director.PostAsync<InstanceDetail>($"/api/workflow/tasks/{task.TaskId}/act", new { action = "APPROVE", comment = "Đồng ý" });
        Assert.Equal("FX_RATE_MISSING", refused.Error!.Code);
        Assert.Contains("USD", refused.Error.Message);
        Assert.Equal(0m, (await admin.OkAsync(admin.GetAsync<ProjectCostSummary>($"/api/projects/{project.Id}/cost-summary"))).CommittedCost);

        // ---- with today's rate: 1 000 USD committed as 25 000 000 VND
        await admin.OkAsync(admin.PutAsync<GlRateDto>("/api/gl/fx/rates", new { currencyCode = "USD", rateDate = D(Today), rate = 25_000m }));
        await Commercial.ApproveAsync(director, po.WorkflowInstanceId!.Value);
        po = await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po.Id}"));
        Assert.Equal((1_000m, 1_000m), (po.SubtotalAmount, po.LedgerCommitted));

        var ledger = await admin.OkAsync(admin.GetAsync<PagedResult<LedgerEntryDto>>($"/api/projects/{project.Id}/ledger?sourceType=PO"));
        var e = Assert.Single(ledger.Items);
        Assert.Equal((25_000_000m, "USD", 1_000m, 25_000m), (e.Amount, e.FxCurrencyCode, e.FxAmount!.Value, e.FxRate!.Value));
        var sum = await admin.OkAsync(admin.GetAsync<ProjectCostSummary>($"/api/projects/{project.Id}/cost-summary"));
        Assert.Equal((25_000_000m, 1_000m, 1_000m, true), (sum.CommittedCost, sum.PoCommittedLedger, sum.PoCommittedDocuments, sum.PoReconciled));

        // ---- a later rate does not change what was committed; cancelling reverses the same amounts
        await admin.OkAsync(admin.PutAsync<GlRateDto>("/api/gl/fx/rates", new { currencyCode = "USD", rateDate = D(Today), rate = 26_000m }));
        await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/cancel", new { reason = "Nhà cung cấp không giao được" }));
        ledger = await admin.OkAsync(admin.GetAsync<PagedResult<LedgerEntryDto>>($"/api/projects/{project.Id}/ledger?sourceType=PO"));
        var rev = Assert.Single(ledger.Items, x => x.ReversalOfId == e.Id);
        Assert.Equal((-25_000_000m, -1_000m, 25_000m), (rev.Amount, rev.FxAmount!.Value, rev.FxRate!.Value));
        sum = await admin.OkAsync(admin.GetAsync<ProjectCostSummary>($"/api/projects/{project.Id}/cost-summary"));
        Assert.Equal((0m, true), (sum.CommittedCost, sum.PoReconciled));
    }
}
