using Conbase.Application.Finance;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>H-03: the direct cost of an estimate split by element onto cost codes.</summary>
public class BudgetFromEstimateTests
{
    [Fact]
    public void Analysed_parts_take_the_code_of_their_element_and_other_lines_keep_theirs()
    {
        var cost = new EstimateCostRow[]
        {
            new(7, 1, 140, "MATERIAL", true, "MATERIAL"),   // item code is a material code: kept for the material part
            new(7, 1, 40, "LABOR", true, "MATERIAL"),
            new(7, 1, 20, "EQUIPMENT", true, "MATERIAL"),
            new(9, 2, 24, "OTHER", false, "OTHER"),          // priced by hand: its own code
            new(null, 2, 6, "OTHER", false, null),           // no code: the default
        };
        var none = BudgetService.PlanFromEstimate(cost, new BudgetElementCostCodes(), null);
        Assert.Equal([("LABOR", 40m), ("EQUIPMENT", 20m)], none.MissingElements.Select(m => (m.Key, m.Value)).ToArray());
        Assert.Equal(6m, none.MissingDefault);

        var plan = BudgetService.PlanFromEstimate(cost, new BudgetElementCostCodes(Labor: 11, Equipment: 12), 99);
        Assert.Empty(plan.MissingElements);
        Assert.Equal([(7L, (long?)1, 140m), (11, 1, 40m), (12, 1, 20m), (9, 2, 24m), (99, 2, 6m)], plan.Parts.ToArray());
    }

    [Fact]
    public void Estimates_without_an_element_split_behave_as_before()
    {
        var cost = new EstimateCostRow[] { new(7, 1, 200), new(null, 2, 24) };
        var plan = BudgetService.PlanFromEstimate(cost, new BudgetElementCostCodes(), 8);
        Assert.Equal([(7L, (long?)1, 200m), (8, 2, 24m)], plan.Parts.ToArray());
        Assert.Equal((0, 0m), (plan.MissingElements.Count, plan.MissingDefault));
    }
}
