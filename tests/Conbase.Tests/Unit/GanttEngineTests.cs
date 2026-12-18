using Conbase.Application.Work;
using Conbase.Shared;
using Xunit;
using N = Conbase.Application.Work.GanttEngine.Node;
using E = Conbase.Application.Work.GanttEngine.Edge;

namespace Conbase.Tests.Unit;

/// <summary>V085 – Gantt scheduling rules: FS/SS/FF/SF with lag, forward cascade, cycles, critical path, forecast.</summary>
public class GanttEngineTests
{
    private static int D(string s) => DateOnly.Parse(s).DayNumber;
    private static N Task(long id, string start, string due, bool locked = false) => new(id, D(start), D(due) + 1, locked);
    private static (DateOnly, DateOnly) Dates(N n) => GanttEngine.Dates(n.S!.Value, n.E!.Value);
    private static Dictionary<long, N> Map(params N[] n) => n.ToDictionary(x => x.Id);

    [Theory]
    [InlineData("FS", 0, "2026-01-10")] // after A finishes (A = 05..09)
    [InlineData("FS", 2, "2026-01-12")]
    [InlineData("FS", -2, "2026-01-08")] // lead: the original start already holds
    [InlineData("SS", 1, "2026-01-08")] // A starts 05 → ≥ 06, already 08
    [InlineData("SS", 5, "2026-01-10")]
    [InlineData("FF", 0, "2026-01-08")] // B (3 days) must finish ≥ A's finish: start ≥ 07, already 08
    [InlineData("FF", 3, "2026-01-10")]
    [InlineData("SF", 10, "2026-01-12")] // B must finish ≥ A's start + 10 = 15 → start ≥ 12
    public void Each_link_type_pushes_the_successor_to_its_earliest_start(string type, int lag, string expectedStart)
    {
        var plan = GanttEngine.Cascade(Map(Task(1, "2026-01-05", "2026-01-09"), Task(2, "2026-01-08", "2026-01-10")), [new E(1, 2, type, lag)]);
        var (s, d) = Dates(plan[2]);
        Assert.Equal(DateOnly.Parse(expectedStart), s);
        Assert.Equal(2, d.DayNumber - s.DayNumber); // duration kept
        Assert.Equal(Dates(Task(1, "2026-01-05", "2026-01-09")), Dates(plan[1])); // the predecessor never moves
    }

    [Fact]
    public void Milestones_are_points_and_chain_through_links()
    {
        Assert.Equal((D("2026-03-01"), D("2026-03-01")), GanttEngine.Span(new DateOnly(2026, 2, 1), new DateOnly(2026, 3, 1), milestone: true));
        Assert.Null(GanttEngine.Span(new DateOnly(2026, 2, 1), null, false));
        Assert.Null(GanttEngine.Span(null, new DateOnly(2026, 2, 1), false));
        var ms = new N(2, D("2026-01-06"), D("2026-01-06"), false);
        var plan = GanttEngine.Cascade(Map(Task(1, "2026-01-05", "2026-01-09"), ms, Task(3, "2026-01-07", "2026-01-07")),
            [new E(1, 2, "FS", 0), new E(2, 3, "FS", 1)]);
        Assert.Equal((new DateOnly(2026, 1, 10), new DateOnly(2026, 1, 10)), Dates(plan[2])); // the milestone sits on the day after A
        Assert.Equal(new DateOnly(2026, 1, 11), Dates(plan[3]).Item1);
    }

    [Fact]
    public void Cascade_is_transitive_forward_only_and_never_moves_a_closed_task()
    {
        var nodes = Map(Task(1, "2026-01-05", "2026-01-14"), Task(2, "2026-01-10", "2026-01-11"), Task(3, "2026-01-12", "2026-01-12"),
            Task(4, "2026-01-01", "2026-01-02", locked: true), Task(5, "2026-02-01", "2026-02-02"));
        var plan = GanttEngine.Cascade(nodes, [new E(1, 2, "FS", 0), new E(2, 3, "FS", 0), new E(1, 4, "FS", 0), new E(1, 5, "FS", 0)]);
        Assert.Equal(new DateOnly(2026, 1, 15), Dates(plan[2]).Item1);
        Assert.Equal(new DateOnly(2026, 1, 17), Dates(plan[3]).Item1);
        Assert.Equal(nodes[4], plan[4]); // closed: stays, the link is reported as violated
        Assert.False(GanttEngine.Satisfied(new E(1, 4, "FS", 0), plan[1], plan[4]));
        Assert.Equal(nodes[5], plan[5]); // already later: never pulled earlier
        // undated tasks take no part
        var undated = GanttEngine.Cascade(Map(Task(1, "2026-01-05", "2026-01-09"), new N(2, null, null, false)), [new E(1, 2, "FS", 0)]);
        Assert.Null(undated[2].S);
    }

    [Fact]
    public void Cycles_are_detected_before_they_are_saved()
    {
        E[] edges = [new(1, 2, "FS", 0), new(2, 3, "SS", 0)];
        Assert.True(GanttEngine.CreatesCycle(edges, 3, 1));
        Assert.True(GanttEngine.CreatesCycle(edges, 2, 2));
        Assert.False(GanttEngine.CreatesCycle(edges, 1, 3));
        Assert.False(GanttEngine.CreatesCycle(edges, 4, 1));
        var ex = Assert.Throws<BusinessRuleException>(() => GanttEngine.TopoOrder([1, 2, 3], [.. edges, new E(3, 1, "FS", 0)]));
        Assert.Equal("DEPENDENCY_CYCLE", ex.Code);
    }

    [Fact]
    public void Critical_path_has_zero_float_and_parallel_slack_is_measured()
    {
        // A (10 days) → B (5 days); C (3 days) runs alongside, D (2 days) waits for C with SS +2
        var nodes = Map(Task(1, "2026-01-01", "2026-01-10"), Task(2, "2026-01-11", "2026-01-15"), Task(3, "2026-01-01", "2026-01-03"),
            Task(4, "2026-01-03", "2026-01-04"));
        var cpm = GanttEngine.CriticalPath(nodes, [new E(1, 2, "FS", 0), new E(3, 4, "SS", 2)]);
        Assert.Equal(0, cpm[1].Float);
        Assert.Equal(0, cpm[2].Float);
        Assert.Equal(D("2026-01-16"), cpm[2].Ef);
        Assert.Equal(11, cpm[4].Float); // D may finish on the 15th: 16 − 5
        Assert.Equal(11, cpm[3].Float); // C may start as late as D's late start − 2
        // a gap in the plan between linked tasks is float, not a critical link
        var gap = GanttEngine.CriticalPath(Map(Task(1, "2026-01-01", "2026-01-05"), Task(2, "2026-01-10", "2026-01-12"), Task(3, "2026-01-01", "2026-01-12")),
            [new E(1, 2, "FS", 0)]);
        Assert.Equal(4, gap[1].Float);
        Assert.Equal(0, gap[2].Float);
        Assert.Equal(0, gap[3].Float);
        Assert.Empty(GanttEngine.CriticalPath(Map(new N(1, null, null, false)), []));
    }

    private static GanttRow Row(long id, string cat, string? start, string? due, decimal pct = 0, string? actual = null, DateTime? done = null,
        bool milestone = false) =>
        new(id, $"CV-{id}", $"T{id}", null, cat, cat, cat, null, null, start is null ? null : DateOnly.Parse(start), due is null ? null : DateOnly.Parse(due),
            milestone, pct, actual is null ? null : DateOnly.Parse(actual), done, (int)id, "AAAA");

    [Fact]
    public void Forecast_uses_actuals_progress_and_today_and_never_forecasts_earlier_than_plan()
    {
        var today = new DateOnly(2026, 1, 20);
        var rows = new[]
        {
            Row(1, "IN_PROGRESS", "2026-01-05", "2026-01-14", 50, actual: "2026-01-05"), // 10 days, half done on the 20th → 5 days left
            Row(2, "TODO", "2026-01-15", "2026-01-16"),                                   // linked after 1
            Row(3, "TODO", "2026-03-01", "2026-03-05"),                                   // future, unaffected
            Row(4, "DONE", "2026-01-01", "2026-01-03", 100, actual: "2026-01-02", done: new DateTime(2026, 1, 8, 9, 0, 0)),
            Row(5, "TODO", "2026-01-10", "2026-01-12"),                                   // late start → starts today
            Row(6, "CANCELLED", "2026-01-10", "2026-01-12"),
            Row(7, "IN_PROGRESS", "2026-01-15", "2026-02-28", 90, actual: "2026-01-16"),  // ahead: stays at plan
        };
        var f = GanttEngine.Forecast(rows, [new E(1, 2, "FS", 0)], today);
        Assert.Equal((new DateOnly(2026, 1, 5), new DateOnly(2026, 1, 24)), Dates(f[1]));
        Assert.Equal((new DateOnly(2026, 1, 25), new DateOnly(2026, 1, 26)), Dates(f[2]));
        Assert.Equal((new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 5)), Dates(f[3]));
        Assert.Equal((new DateOnly(2026, 1, 2), new DateOnly(2026, 1, 8)), Dates(f[4])); // actual dates
        Assert.True(f[4].Locked);
        Assert.Equal((new DateOnly(2026, 1, 20), new DateOnly(2026, 1, 22)), Dates(f[5]));
        Assert.Null(f[6].S);
        Assert.Equal(new DateOnly(2026, 3, 1), Dates(f[7]).Item2); // started a day late, keeps its 45-day duration
    }
}
