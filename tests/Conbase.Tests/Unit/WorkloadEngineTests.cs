using Conbase.Application.Work;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>Work Management phase 3 (V086): week boundaries in Vietnam, capacity, spreading estimated hours, timesheet hour rules.</summary>
public class WorkloadEngineTests
{
    private static readonly CapacityRule MonFri = new(8m, [1, 2, 3, 4, 5]);
    private static DateOnly D(int m, int d) => new(2026, m, d);

    [Fact]
    public void Weeks_start_on_monday_in_vietnam_time()
    {
        // 2026-01-04 is a Sunday, 2026-01-05 a Monday
        Assert.Equal(D(1, 5), WorkWeek.Monday(D(1, 5)));
        Assert.Equal(D(1, 5), WorkWeek.Monday(D(1, 11)));
        Assert.Equal(D(1, 12), WorkWeek.Monday(D(1, 12)));
        Assert.Equal(D(12, 28), WorkWeek.Monday(new DateOnly(2027, 1, 3))); // across the new year
        Assert.Equal((7, 1), (WorkWeek.IsoDay(D(1, 11)), WorkWeek.IsoDay(D(1, 12))));
        // Sunday 17:30 UTC is already Monday 00:30 in Ho Chi Minh City: the entry belongs to the new week
        var utc = new DateTime(2026, 1, 11, 17, 30, 0, DateTimeKind.Utc);
        Assert.Equal(D(1, 12), WorkWeek.LocalDate(utc));
        Assert.Equal(D(1, 12), WorkWeek.Monday(WorkWeek.LocalDate(utc)));
        // 16:59 UTC on Sunday is still Sunday 23:59 locally
        Assert.Equal(D(1, 5), WorkWeek.Monday(WorkWeek.LocalDate(new DateTime(2026, 1, 11, 16, 59, 0, DateTimeKind.Utc))));
    }

    [Fact]
    public void Estimated_hours_are_spread_evenly_over_the_working_days_of_the_span()
    {
        // Thu 8 → Tue 13: working days Thu, Fri, Mon, Tue (weekend skipped) → 32 h = 8 h a day
        var s = WorkloadEngine.Spread(new(1, D(1, 8), D(1, 13), 32m), MonFri, D(1, 1), D(1, 31));
        Assert.Equal([D(1, 8), D(1, 9), D(1, 12), D(1, 13)], s.Keys.Order().ToArray());
        Assert.All(s.Values, v => Assert.Equal(8m, v));
        // the window only clips, it does not move hours
        var clipped = WorkloadEngine.Spread(new(1, D(1, 8), D(1, 13), 32m), MonFri, D(1, 12), D(1, 31));
        Assert.Equal(16m, clipped.Values.Sum());
        // no start date: everything on the due date
        Assert.Equal(5m, Assert.Single(WorkloadEngine.Spread(new(2, null, D(1, 7), 5m), MonFri, D(1, 1), D(1, 31))).Value);
        // a span on a weekend only: spread over its calendar days instead of disappearing
        var weekend = WorkloadEngine.Spread(new(3, D(1, 10), D(1, 11), 6m), MonFri, D(1, 1), D(1, 31));
        Assert.Equal(2, weekend.Count);
        Assert.Equal(6m, weekend.Values.Sum());
        // uneven split keeps the total
        Assert.Equal(10m, Math.Round(WorkloadEngine.Spread(new(4, D(1, 5), D(1, 7), 10m), MonFri, D(1, 1), D(1, 31)).Values.Sum(), 10));
    }

    [Fact]
    public void Capacity_counts_working_days_and_stops_after_the_hr_termination_date()
    {
        Assert.Equal(8m, WorkloadEngine.Capacity(D(1, 9), MonFri, null));
        Assert.Equal(0m, WorkloadEngine.Capacity(D(1, 10), MonFri, null));
        Assert.Equal(8m, WorkloadEngine.Capacity(D(1, 7), MonFri, D(1, 7)));
        Assert.Equal(0m, WorkloadEngine.Capacity(D(1, 8), MonFri, D(1, 7)));
        var sixDays = new CapacityRule(7.5m, [1, 2, 3, 4, 5, 6]);
        Assert.Equal(7.5m, WorkloadEngine.Capacity(D(1, 10), sixDays, null));
        Assert.True(WorkloadEngine.Overloaded(8.01m, 8m));
        Assert.False(WorkloadEngine.Overloaded(8m, 8m));
        Assert.True(WorkloadEngine.Overloaded(1m, 0m));
    }

    [Fact]
    public void Periods_are_days_or_monday_weeks_clipped_to_the_window()
    {
        var days = WorkloadEngine.Periods(D(1, 30), D(2, 2), "day");
        Assert.Equal(4, days.Count);
        var weeks = WorkloadEngine.Periods(D(1, 1), D(1, 31), "week");
        Assert.Equal((D(1, 1), D(1, 4)), weeks[0]); // Thursday → Sunday
        Assert.Equal((D(1, 5), D(1, 11)), weeks[1]);
        Assert.Equal((D(1, 26), D(1, 31)), weeks[^1]);
        Assert.Equal(5, weeks.Count);
    }

    [Fact]
    public void Capacity_setting_falls_back_to_the_default_when_missing_or_invalid()
    {
        Assert.Equal(CapacityRule.Default.HoursPerDay, WorkPlanService.Parse(null).HoursPerDay);
        Assert.Equal(CapacityRule.Default.WorkingDays, WorkPlanService.Parse("{bad json").WorkingDays);
        Assert.Equal(CapacityRule.Default.WorkingDays, WorkPlanService.Parse("""{"hoursPerDay":8,"workingDays":[0,9]}""").WorkingDays);
        var r = WorkPlanService.Parse("""{"hoursPerDay":7.5,"workingDays":[6,1,2,2]}""");
        Assert.Equal(7.5m, r.HoursPerDay);
        Assert.Equal([1, 2, 6], r.WorkingDays.ToArray());
    }

    [Theory]
    [InlineData(0.25, true)]
    [InlineData(24, true)]
    [InlineData(7.75, true)]
    [InlineData(0, false)]
    [InlineData(0.1, false)]
    [InlineData(1.3, false)]
    [InlineData(24.25, false)]
    [InlineData(-1, false)]
    public void Timesheet_hours_are_quarter_hours_from_a_quarter_to_a_full_day(decimal hours, bool ok) =>
        Assert.Equal(ok, TimesheetValues.ValidHours(hours));
}
