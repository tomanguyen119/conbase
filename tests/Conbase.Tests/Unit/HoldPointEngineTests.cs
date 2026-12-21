using Conbase.Application.Quality;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>D6-05 (06_PROJECT_RESOURCES.md §3.4): which ITP steps apply to a WBS item, their state from the linked inspections, and the hold-point check.</summary>
public class HoldPointEngineTests
{
    private static readonly DateTime Activated = new(2026, 3, 1, 8, 0, 0, DateTimeKind.Utc);

    // project 10: 1 (root) → 2 (Móng, FOUNDATION) → 4, 5 (leaves, FOUNDATION) ; 1 → 3 (leaf, ROOF) ; 6 inactive leaf under 2
    private static readonly ItpWbsRow[] Wbs =
    [
        new(1, null, "1", "Công trình", "GROUP", "ACTIVE"),
        new(2, 1, "1.1", "Móng", "FOUNDATION", "ACTIVE"),
        new(3, 1, "1.2", "Mái", "ROOF", "ACTIVE"),
        new(4, 2, "1.1.1", "Móng M1", "foundation ", "ACTIVE"),
        new(5, 2, "1.1.2", "Móng M2", "FOUNDATION", "ACTIVE"),
        new(6, 2, "1.1.3", "Móng bỏ", "FOUNDATION", "INACTIVE"),
    ];

    private static ItpPlanRow Plan(long id, long? projectId, long? wbsItemId, string? workType) =>
        new(id, 1, projectId, projectId is null ? null : "P", wbsItemId, null, null, workType, $"ITP-{id}", $"Kế hoạch {id}", null,
            ItpValues.Active, Activated, Activated, "AA==");

    private static ItpItemRow Step(long id, long planId, int seq, string type, decimal gate = 100m) =>
        new(id, planId, seq, $"Bước {seq}", null, type, "TVGS, nhà thầu", gate);

    private static ItpEvidenceRow Inspection(long id, long step, long wbs, string date, string status, string result) =>
        new(id, step, wbs, $"QI-{id}", DateOnly.Parse(date), status, result);

    [Fact]
    public void A_plan_applies_by_work_type_company_wide_or_by_wbs_branch_within_a_project()
    {
        var tree = new HoldPointEngine.Tree(Wbs);
        var companyWide = Plan(1, null, null, "FOUNDATION");
        Assert.True(HoldPointEngine.Applies(companyWide, Wbs[3], tree));    // type compared case-insensitively, trimmed
        Assert.False(HoldPointEngine.Applies(companyWide, Wbs[2], tree));

        var branch = Plan(2, 10, 2, null);
        Assert.True(HoldPointEngine.Applies(branch, Wbs[1], tree));         // the item itself
        Assert.True(HoldPointEngine.Applies(branch, Wbs[4], tree));         // a leaf under it
        Assert.False(HoldPointEngine.Applies(branch, Wbs[2], tree));        // another branch
        Assert.False(HoldPointEngine.Applies(branch, Wbs[0], tree));        // the parent above it

        var branchAndType = Plan(3, 10, 1, "ROOF");
        Assert.True(HoldPointEngine.Applies(branchAndType, Wbs[2], tree));
        Assert.False(HoldPointEngine.Applies(branchAndType, Wbs[3], tree));

        Assert.Equal([4L, 5L], tree.Leaves(2).Order());                     // the inactive leaf is left out
        Assert.Equal([6L], tree.Leaves(6));                                  // unless asked for itself
        Assert.Equal([5L, 2L, 1L], tree.SelfAndAncestors(5));
    }

    [Fact]
    public void Step_state_comes_from_the_latest_done_inspection_on_the_item_or_a_parent()
    {
        var tree = new HoldPointEngine.Tree(Wbs);
        var plans = new[] { Plan(1, 10, 2, null) };
        var steps = new[] { Step(11, 1, 1, ItpValues.Hold), Step(12, 1, 2, ItpValues.Witness), Step(13, 1, 3, ItpValues.Review) };
        var evidence = new[]
        {
            Inspection(100, 11, 4, "2026-03-02", "DONE", "FAIL"),
            Inspection(101, 11, 4, "2026-03-05", "DONE", "PASS"),        // re-inspected and passed
            Inspection(102, 11, 5, "2026-03-05", "DRAFT", "PENDING"),    // only a draft on M2
            Inspection(103, 12, 2, "2026-03-06", "DONE", "CONDITIONAL"), // on the parent: counts for both leaves
            Inspection(104, 13, 3, "2026-03-06", "DONE", "PASS"),        // another branch: does not count
            Inspection(105, 13, 5, "2026-03-07", "DONE", "FAIL"),
        };
        var s = HoldPointEngine.Statuses(plans, steps, tree, evidence, [4, 5, 3]);
        string State(long wbs, long step) => s.Single(x => x.WbsItemId == wbs && x.ItpItemId == step).State;

        Assert.Equal(6, s.Count);                                            // item 3 is outside the plan's branch
        Assert.Equal(ItpValues.Passed, State(4, 11));
        Assert.Equal(101, s.Single(x => x.WbsItemId == 4 && x.ItpItemId == 11).InspectionId);
        Assert.Equal(ItpValues.Pending, State(5, 11));
        Assert.Equal(ItpValues.Passed, State(4, 12));
        Assert.Equal(ItpValues.Passed, State(5, 12));
        Assert.Equal(ItpValues.NotInspected, State(4, 13));
        Assert.Equal(ItpValues.Failed, State(5, 13));
        Assert.Equal("FAIL", s.Single(x => x.WbsItemId == 5 && x.ItpItemId == 13).Result);
    }

    [Fact]
    public void Check_warns_or_blocks_only_for_documents_after_activation_and_past_the_progress_gate()
    {
        var tree = new HoldPointEngine.Tree(Wbs);
        var plans = new[] { Plan(1, 10, 2, null) };
        var steps = new[] { Step(11, 1, 1, ItpValues.Hold, 30m), Step(12, 1, 2, ItpValues.Witness, 60m), Step(13, 1, 3, ItpValues.Hold) };
        var statuses = HoldPointEngine.Statuses(plans, steps, tree, [], [4]);
        var after = Activated.AddDays(1);

        var p20 = HoldPointEngine.Check(ItpValues.Block, plans, statuses, 20m, after);
        Assert.Empty(p20.Open);
        Assert.False(p20.Blocked);

        var p30 = HoldPointEngine.Check(ItpValues.Block, plans, statuses, 30m, after);
        Assert.Equal([11L], p30.Open.Select(o => o.ItpItemId));
        Assert.True(p30.Blocked);

        var witnessOnly = HoldPointEngine.Statuses(plans, [steps[1]], tree, [], [4]);
        var w = HoldPointEngine.Check(ItpValues.Block, plans, witnessOnly, 80m, after);
        Assert.Single(w.Open);
        Assert.False(w.Blocked);                                             // a witness / review point never blocks

        var warn = HoldPointEngine.Check(ItpValues.Warn, plans, statuses, 100m, after);
        Assert.Equal(3, warn.Open.Count);
        Assert.False(warn.Blocked);

        var acceptance = HoldPointEngine.Check(ItpValues.Block, plans, statuses, null, after); // acceptance: every step, no gate
        Assert.Equal(3, acceptance.Open.Count);
        Assert.True(acceptance.Blocked);

        Assert.Empty(HoldPointEngine.Check(ItpValues.Block, plans, statuses, 100m, Activated.AddMinutes(-1)).Open); // made before the plan was active
        Assert.Same(HoldPointCheck.Empty, HoldPointEngine.Check(ItpValues.None, plans, statuses, 100m, after));

        var passed = HoldPointEngine.Statuses(plans, steps, tree,
            [Inspection(1, 11, 4, "2026-03-02", "DONE", "PASS"), Inspection(2, 13, 2, "2026-03-03", "DONE", "PASS")], [4]);
        var ok = HoldPointEngine.Check(ItpValues.Block, plans, passed, 100m, after);
        Assert.Equal([12L], ok.Open.Select(o => o.ItpItemId));
        Assert.False(ok.Blocked);
        Assert.Contains("chưa kiểm tra", HoldPointEngine.Describe(ok.Open[0]));
    }

    [Theory]
    [InlineData("block", "BLOCK")]
    [InlineData(" Warn ", "WARN")]
    [InlineData("NONE", "NONE")]
    [InlineData("", null)]
    [InlineData("STOP", null)]
    [InlineData(null, null)]
    public void Enforcement_setting_is_parsed_leniently(string? raw, string? expected) =>
        Assert.Equal(expected, ItpValues.ParseEnforcement(raw));
}
