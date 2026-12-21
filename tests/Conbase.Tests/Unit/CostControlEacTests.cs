using Conbase.Application.Finance;
using Conbase.Application.Purchasing;
using Conbase.Domain;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>H-02: EAC with commitment relief by pool; M-22: where a commitment lands by cost code for the budget BLOCK check.</summary>
public class CostControlEacTests
{
    private static CostControlRawRow Raw(long? wbs, long? code, decimal committed, decimal incurred, decimal budget = 0) =>
        new(wbs, wbs?.ToString(), "W", null, code, code?.ToString(), "C", budget, committed, incurred, 0, null, null, null);

    private static CostControlData Data(CostControlRawRow[] rows, CostControlCommitRaw[]? pools, string method = EacMethods.Committed) =>
        new("VND", 0, 1, "NS-1", method, BudgetOverrunRules.Warn, 0, 0, 0, rows, [], pools);

    [Fact]
    public void Contract_committed_without_wbs_and_accepted_on_a_wbs_is_counted_once()
    {
        // contract 1 000 on (no WBS); acceptance 300 on W1 – one pool C:1
        var d = Data([Raw(null, null, 1000, 0), Raw(1, null, 0, 300)],
            [new(null, null, "C:1", 1000, 0), new(1, null, "C:1", 0, 300)]);
        var c = CostControlCalc.Build(1, d);
        Assert.Equal((1000m, 700m), (c.EstimateAtCompletion, c.EstimateToComplete));
        Assert.Equal((700m, 300m), (c.Rows.Single(r => r.WbsItemId is null).EstimateAtCompletion, c.Rows.Single(r => r.WbsItemId == 1).EstimateAtCompletion));
        // without pool data (as before H-02) each cell is its own pool → 1 300
        Assert.Equal(1300m, CostControlCalc.Build(1, Data(d.Rows.ToArray(), null)).EstimateAtCompletion);
    }

    [Fact]
    public void Cost_beyond_the_commitment_and_cost_of_other_sources_add_up()
    {
        // pool M:5 committed 500, issued 700 → open 0; labour 200 (no pool) on the same cell as a contract 1 000 (C:2, nothing accepted)
        var d = Data([Raw(1, 7, 500, 700), Raw(2, 8, 1000, 200)],
            [new(1, 7, "M:5", 500, 700), new(2, 8, "C:2", 1000, 0)]);
        var c = CostControlCalc.Build(1, d);
        Assert.Equal((700m, 1200m), (c.Rows.Single(r => r.WbsItemId == 1).EstimateAtCompletion, c.Rows.Single(r => r.WbsItemId == 2).EstimateAtCompletion));
        Assert.Equal(1900m, c.EstimateAtCompletion);
    }

    [Fact]
    public void Open_commitment_is_spread_on_the_cells_of_the_pool_by_their_commitment_and_adds_up_exactly()
    {
        // committed 100 split 1/3 – 2/3 over two cells, 10 incurred on a third cell → open 90 = 30 + 60; the rounding difference keeps the sum exact
        var open = CostControlCalc.OpenCommitments([new(1, 7, "C:1", 33.33m, 0), new(2, 7, "C:1", 66.67m, 0), new(3, 7, "C:1", 0, 10)], 0);
        Assert.Equal(90m, open.Values.Sum());
        Assert.Equal((30m, 60m), (open[(1, 7)], open[(2, 7)]));
        Assert.False(open.ContainsKey((3, 7)));
        var thirds = CostControlCalc.OpenCommitments([new(1, 7, "C:1", 1, 0), new(2, 7, "C:1", 1, 0), new(3, 7, "C:1", 1, 1)], 0);
        Assert.Equal(2m, thirds.Values.Sum());
        // a pool of a discount only stays negative (it lowers the cost still to come)
        Assert.Equal(-50m, CostControlCalc.OpenCommitments([new(1, 7, "P:9", -50, 0)], 0)[(1, 7)]);
        // an order settlement's variance lowers committed and incurred cost alike (−20 / −20): nothing is left to come
        Assert.Empty(CostControlCalc.OpenCommitments([new(1, 7, "P:9", -20, -20)], 0));
        // a discount of −50 of which −20 already reached the incurred cost: −30 still lowers the cost to come
        Assert.Equal(-30m, CostControlCalc.OpenCommitments([new(1, 7, "P:9", -50, -20)], 0)[(1, 7)]);
    }

    [Fact]
    public void Budget_remaining_and_cpi_never_go_below_incurred_plus_open_commitment()
    {
        var d = Data([Raw(null, null, 1000, 0, budget: 0), Raw(1, null, 0, 300, budget: 200)],
            [new(null, null, "C:1", 1000, 0), new(1, null, "C:1", 0, 300)], EacMethods.BudgetRemaining);
        var c = CostControlCalc.Build(1, d);
        Assert.Equal((700m, 300m, 1000m), (c.Rows.Single(r => r.WbsItemId is null).EstimateAtCompletion, c.Rows.Single(r => r.WbsItemId == 1).EstimateAtCompletion,
            c.EstimateAtCompletion));
    }

    private static LedgerPosting Posting(string type, long? code, decimal amount, long line = 0, long? wbs = null) =>
        new(1, Ledger.Cost, Ledger.Committed, code, null, amount, type, 10, line, null, WbsItemId: wbs);

    [Fact]
    public void Commitment_lands_on_the_cost_code_of_its_line_split_document_split_or_contract_split()
    {
        // a contract without code split 60 / 40 to X (7) and Y (8)
        var own = new CommitmentSplitRow[] { new("OWN", null, 7, 60), new("OWN", null, 8, 40) };
        Assert.Equal([((long?)7, 60m), (8, 40m)], CostPolicyGate.CostCodeShares(Posting(Ledger.SourceContract, null, 100), own).ToArray());
        // a variation without WBS follows the contract's split; with a WBS of its own it does not
        var inherited = new CommitmentSplitRow[] { new("CONTRACT", null, 7, 1) };
        Assert.Equal([((long?)7, 50m)], CostPolicyGate.CostCodeShares(Posting(Ledger.SourceVariation, null, 50), inherited).ToArray());
        Assert.Equal([((long?)null, 50m)], CostPolicyGate.CostCodeShares(Posting(Ledger.SourceVariation, null, 50, wbs: 3), inherited).ToArray());
        // an order line keeps its code when the split line has none; a line split wins over the document split
        var po = new CommitmentSplitRow[] { new("OWN", null, null, 1), new("LINE", 5, 8, 1) };
        Assert.Equal([((long?)7, 20m)], CostPolicyGate.CostCodeShares(Posting(Ledger.SourcePo, 7, 20, line: 4), po).ToArray());
        Assert.Equal([((long?)8, 20m)], CostPolicyGate.CostCodeShares(Posting(Ledger.SourcePo, 7, 20, line: 5), po).ToArray());
        // no split: the posting's own code
        Assert.Equal([((long?)7, 20m)], CostPolicyGate.CostCodeShares(Posting(Ledger.SourcePo, 7, 20), []).ToArray());
    }
}
