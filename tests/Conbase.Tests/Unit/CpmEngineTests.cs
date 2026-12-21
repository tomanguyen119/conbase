using Conbase.Application.Bim;
using Conbase.Application.Scheduling;
using Conbase.Application.Work;
using Conbase.Shared;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>
/// D6-05 (06_PROJECT_RESOURCES.md §3.5): one CPM library for the Gantt of tasks (prj.TaskDependency) and the WBS 4D view (prj.WbsDependency), counted on
/// the working calendar (V092). With every day a working day it must give exactly the former results (compared with verbatim copies on random plans);
/// with weekends / holidays, durations, lags and float are working days.
/// </summary>
public class CpmEngineTests
{
    private static readonly string[] Types = ["FS", "SS", "FF", "SF"];
    private static readonly DateOnly Mon = new(2026, 1, 5); // a Monday

    /// <summary>Three ways to say "every day is a working day": the shortcut, a real axis, and the V092 calendar with a 7-day working week.</summary>
    private static IEnumerable<WorkingDayAxis> SevenDayAxes(DateOnly anchor)
    {
        yield return WorkingDayAxis.AllDays;
        yield return WorkingDayAxis.Of(_ => true, anchor);
        var calendar = WorkCalendar.Standard(new CapacityRule(8m, [1, 2, 3, 4, 5, 6, 7]));
        yield return WorkingDayAxis.Of(calendar.IsWorkingDay, anchor);
    }

    private static (List<(long Id, int S, int Dur, bool Milestone)> Tasks, List<(long P, long S, string T, int Lag)> Links) RandomPlan(Random rnd, bool allowCycle)
    {
        var n = rnd.Next(1, 26);
        var tasks = Enumerable.Range(1, n).Select(i =>
        {
            var milestone = rnd.Next(8) == 0;
            return ((long)i, rnd.Next(0, 60), milestone ? 0 : rnd.Next(1, 16), milestone);
        }).ToList();
        var links = new List<(long, long, string, int)>();
        var seen = new HashSet<(long, long)>();
        for (var k = rnd.Next(0, n * 2); k > 0; k--)
        {
            var a = rnd.Next(1, n + 1); var b = rnd.Next(1, n + 1);
            if (a == b || (!allowCycle && a > b)) continue;
            if (!seen.Add((a, b))) continue;
            links.Add((a, b, Types[rnd.Next(4)], rnd.Next(-5, 11)));
        }
        return (tasks, links);
    }

    [Fact]
    public void Gantt_critical_path_on_a_seven_day_calendar_equals_the_former_calendar_day_result()
    {
        var rnd = new Random(20261221);
        for (var round = 0; round < 400; round++)
        {
            var (tasks, links) = RandomPlan(rnd, allowCycle: round % 10 == 0);
            var nodes = tasks.ToDictionary(t => t.Id, t =>
            {
                var s = Mon.AddDays(t.S).DayNumber;
                return new GanttEngine.Node(t.Id, s, t.Milestone ? s : s + t.Dur, false);
            });
            if (rnd.Next(5) == 0) nodes[1] = new GanttEngine.Node(1, null, null, false); // an undated task takes no part
            var edges = links.Select(l => new GanttEngine.Edge(l.P, l.S, l.T, l.Lag)).ToList();
            Dictionary<long, GanttEngine.Cpm>? legacy = null;
            string? legacyError = null;
            try { legacy = LegacyCpm.GanttCriticalPath(nodes, edges); }
            catch (BusinessRuleException e) { legacyError = e.Code; }
            foreach (var axis in SevenDayAxes(Mon))
            {
                if (legacyError is not null)
                {
                    Assert.Equal(legacyError, Assert.Throws<BusinessRuleException>(() => GanttEngine.CriticalPath(nodes, edges, axis)).Code);
                    continue;
                }
                var now = GanttEngine.CriticalPath(nodes, edges, axis);
                Assert.Equal(legacy!.Count, now.Count);
                foreach (var (id, c) in legacy) Assert.Equal(c, now[id]);
            }
        }
    }

    [Fact]
    public void Wbs_4d_critical_path_on_a_seven_day_calendar_equals_the_former_calendar_day_result()
    {
        var rnd = new Random(1221);
        for (var round = 0; round < 400; round++)
        {
            var (tasks, links) = RandomPlan(rnd, allowCycle: round % 10 == 0);
            var items = tasks.Select(t => new WbsScheduleRow(t.Id, null, $"W{t.Id:00}", "Hạng mục", Mon.AddDays(t.S), Mon.AddDays(t.S + Math.Max(t.Dur, 1) - 1),
                null, null, 0)).ToList();
            if (rnd.Next(5) == 0) items[0] = items[0] with { PlannedStart = null };
            var deps = links.Select((l, i) => new DependencyRow(i + 1, l.P, l.S, l.T, l.Lag)).ToList();
            if (rnd.Next(7) == 0) deps.Add(new DependencyRow(999, 1, 1, "FS", 0)); // a self link is ignored (counted as skipped)
            var legacy = LegacyCpm.FourDCriticalPath(items, deps);
            foreach (var axis in SevenDayAxes(Mon.AddDays(-3)))
            {
                var now = FourDEngine.CriticalPath(items, deps, axis);
                Assert.Equal(legacy.Message, now.Message);
                Assert.Equal(legacy.Start, now.Start);
                Assert.Equal(legacy.Finish, now.Finish);
                Assert.Equal(legacy.CriticalPath, now.CriticalPath);
                Assert.Equal(legacy.Tasks.Count, now.Tasks.Count);
                foreach (var (id, t) in legacy.Tasks) Assert.Equal(t, now.Tasks[id]);
            }
        }
    }

    [Fact]
    public void Working_day_axis_skips_weekends_and_holidays_and_snaps_days_off_forward()
    {
        var holiday = new DateOnly(2026, 1, 7); // Wednesday
        var calendar = new WorkCalendar(CapacityRule.Default, [new WorkCalendarEntry(holiday, WorkCalendarValues.Holiday, "Nghỉ", null, false)]);
        var axis = WorkingDayAxis.Of(calendar.IsWorkingDay, Mon);
        var o = Mon.DayNumber;
        Assert.Equal(o, axis.Index(Mon));
        Assert.Equal(o + 1, axis.Index(Mon.AddDays(1)));
        Assert.Equal(o + 2, axis.Index(holiday));                 // the holiday takes the index of Thursday
        Assert.Equal(o + 2, axis.Index(Mon.AddDays(3)));
        Assert.Equal(o + 4, axis.Index(Mon.AddDays(5)));          // Saturday → next Monday
        Assert.Equal(o + 4, axis.Index(Mon.AddDays(7)));
        Assert.Equal(new DateOnly(2026, 1, 12), axis.DateAt(o + 4));
        Assert.Equal(new DateOnly(2026, 1, 8), axis.DateAt(o + 2));
        // before the anchor: Friday 2 Jan is one working day back, the weekend snaps to Monday
        Assert.Equal(o - 1, axis.Index(new DateOnly(2026, 1, 2)));
        Assert.Equal(o, axis.Index(new DateOnly(2026, 1, 3)));
        Assert.Equal(new DateOnly(2026, 1, 2), axis.DateAt(o - 1));
        Assert.Equal(new DateOnly(2025, 12, 26), axis.DateAt(o - 6));
        // round trip on every working day of a quarter, both sides of the anchor
        for (var d = Mon.AddDays(-60); d <= Mon.AddDays(60); d = d.AddDays(1))
            if (calendar.IsWorkingDay(d)) Assert.Equal(d, axis.DateAt(axis.Index(d)));
        // a calendar without any working day falls back to calendar days
        Assert.True(WorkingDayAxis.Of(_ => false, Mon).IsAllDays);
    }

    [Fact]
    public void Float_and_lags_are_counted_in_working_days_on_a_calendar_with_days_off()
    {
        // Mon–Fri week, Wednesday 7 Jan off. A 05–09 (4 working days) → B 12–14 (3); C 05–06 (2) → D 08–09 (2)
        var calendar = new WorkCalendar(CapacityRule.Default, [new WorkCalendarEntry(new DateOnly(2026, 1, 7), WorkCalendarValues.Holiday, "Nghỉ", null, false)]);
        var axis = WorkingDayAxis.Of(calendar.IsWorkingDay, Mon);
        GanttEngine.Node T(long id, string start, string due) => new(id, DateOnly.Parse(start).DayNumber, DateOnly.Parse(due).DayNumber + 1, false);
        var nodes = new[] { T(1, "2026-01-05", "2026-01-09"), T(2, "2026-01-12", "2026-01-14"), T(3, "2026-01-05", "2026-01-06"), T(4, "2026-01-08", "2026-01-09") }
            .ToDictionary(n => n.Id);
        var links = new List<GanttEngine.Edge> { new(1, 2, "FS", 0), new(3, 4, "FS", 0) };

        var calendarDays = GanttEngine.CriticalPath(nodes, links);
        Assert.Equal(5, calendarDays[4].Float); // before: calendar days (Sat, Sun count)
        var working = GanttEngine.CriticalPath(nodes, links, axis);
        Assert.Equal(0, working[1].Float);
        Assert.Equal(0, working[2].Float);
        Assert.Equal(3, working[4].Float);       // D may finish on Wed 14: Mon 12, Tue 13, Wed 14
        Assert.Equal(3, working[3].Float);
        Assert.Equal(4, working[1].Ef - working[1].Es); // A: the holiday is not a working day

        // lags are WORKING days: A → B FS +1 puts B on Tue 13; C → D FS +2 from the end of Tue 6 skips the holiday and the weekend (Mon 12),
        // where calendar days gave Fri 9
        var lagged = GanttEngine.CriticalPath(nodes, [new(1, 2, "FS", 1), new(3, 4, "FS", 2)], axis);
        Assert.Equal(new DateOnly(2026, 1, 13), axis.DateAt(lagged[2].Es));
        Assert.Equal(new DateOnly(2026, 1, 12), axis.DateAt(lagged[4].Es));
        Assert.Equal(new DateOnly(2026, 1, 9), DateOnly.FromDayNumber(GanttEngine.CriticalPath(nodes, [new(1, 2, "FS", 1), new(3, 4, "FS", 2)])[4].Es));

        // the WBS 4D adapter on the same plan: finish date is a working day, offsets count working days from the first planned start
        var items = new[]
        {
            new WbsScheduleRow(1, null, "A", "A", new DateOnly(2026, 1, 5), new DateOnly(2026, 1, 9), null, null, 0),
            new WbsScheduleRow(2, null, "B", "B", new DateOnly(2026, 1, 12), new DateOnly(2026, 1, 14), null, null, 0),
            new WbsScheduleRow(3, null, "C", "C", new DateOnly(2026, 1, 5), new DateOnly(2026, 1, 6), null, null, 0),
            new WbsScheduleRow(4, null, "D", "D", new DateOnly(2026, 1, 8), new DateOnly(2026, 1, 9), null, null, 0),
        };
        var deps = new[] { new DependencyRow(1, 1, 2, "FS", 0), new DependencyRow(2, 3, 4, "FS", 0) };
        var r = FourDEngine.CriticalPath(items, deps, axis);
        Assert.Equal([1L, 2L], r.CriticalPath);
        Assert.Equal(3, r.Tasks[4].TotalFloat);
        Assert.Equal((4, 7), (r.Tasks[2].EarlyStart, r.Tasks[2].EarlyFinish));
        Assert.Equal(new DateOnly(2026, 1, 14), r.Finish);
        Assert.Equal(5, FourDEngine.CriticalPath(items, deps).Tasks[4].TotalFloat); // calendar days, as before
    }

    [Fact]
    public void A_task_lying_only_on_days_off_has_no_working_duration_and_loops_are_reported()
    {
        var axis = WorkingDayAxis.Of(WorkCalendar.Standard(CapacityRule.Default).IsWorkingDay, Mon);
        var weekend = CpmEngine.NodeOf(axis, 1, new DateOnly(2026, 1, 10), new DateOnly(2026, 1, 11), milestone: false);
        Assert.Equal(0, weekend.Duration);
        Assert.Equal(axis.Index(new DateOnly(2026, 1, 12)), weekend.Start);
        var loop = CpmEngine.Compute([new(1, 0, 2), new(2, 2, 4)], [new(1, 2, "FS", 0), new(2, 1, "FS", 0)]);
        Assert.Empty(loop.Times);
        Assert.Equal([1L, 2L], loop.Cycle.Order());
        Assert.Equal("DEPENDENCY_CYCLE", Assert.Throws<BusinessRuleException>(() => GanttEngine.TopoOrder([1, 2], [new(1, 2, "FS", 0), new(2, 1, "SS", 0)])).Code);
    }
}
