using Conbase.Application.Estimates;
using Conbase.Application.Finance;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// W2-06 (D1-07 rủi ro còn lại): a budget made from an estimate keeps its link when a newer estimate version is approved. The budget read now says
/// which version it came from, the estimate's status and whether it was superseded (newest approved version of the scope), so the web page can warn.
/// Read-only: the budget itself is not changed.
/// </summary>
[Collection("api")]
public class BudgetSourceEstimateTests(ConbaseFactory f)
{
    private static object Body(long template, long boqId) => EstimateCalcKit.Body(template, boqId, "BUDGET", 5m, 5m, 8m);

    [Fact]
    public async Task Budget_from_an_estimate_later_superseded_reports_the_newer_version()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var tpl = await EstimateCalcKit.TemplateAsync(admin);
        var other = await admin.OkAsync(admin.PostAsync<CostCodeDto>("/api/boqs/cost-codes", new { costCode = TestData.Unique("NS"), costName = "Chi phí khác", costElement = "OTHER" }));

        var e1 = await admin.OkAsync(admin.PostAsync<EstimateDto>("/api/estimates", Body(tpl, boq.Id)));
        await EstimateReview.ApproveEstimateAsync(admin, director, e1.Id);
        var budget = await admin.OkAsync(admin.PostAsync<BudgetDetail>($"/api/projects/{project.Id}/budgets", null));
        budget = await admin.OkAsync(admin.PostAsync<BudgetDetail>($"/api/budgets/{budget.Id}/from-estimate",
            new { estimateId = e1.Id, defaultCostCodeId = other.Id, rowVersion = budget.RowVersion }));
        Assert.Equal(e1.Id, budget.EstimateId);
        Assert.Equal((1, "APPROVED", false, (int?)null), (budget.EstimateVersionNo, budget.EstimateStatus, budget.EstimateSuperseded, budget.EstimateNewestVersionNo));

        var e2 = await admin.OkAsync(admin.PostAsync<EstimateDto>("/api/estimates", Body(tpl, boq.Id)));
        // a newer draft is not a newer approved version yet
        Assert.False((await admin.OkAsync(admin.GetAsync<BudgetDetail>($"/api/budgets/{budget.Id}"))).EstimateSuperseded);
        await EstimateReview.ApproveEstimateAsync(admin, director, e2.Id);

        var after = await admin.OkAsync(admin.GetAsync<BudgetDetail>($"/api/budgets/{budget.Id}"));
        Assert.Equal(e1.Id, after.EstimateId); // the link is kept, nothing is recalculated
        Assert.Equal(budget.TotalAmount, after.TotalAmount);
        Assert.Equal((1, "SUPERSEDED", true, (int?)2), (after.EstimateVersionNo, after.EstimateStatus, after.EstimateSuperseded, after.EstimateNewestVersionNo));
    }
}
