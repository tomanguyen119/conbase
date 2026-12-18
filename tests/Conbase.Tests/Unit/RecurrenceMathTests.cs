using Conbase.Application.Work;
using Conbase.Infrastructure.Services;
using Conbase.Shared;
using Xunit;
using R = Conbase.Application.Work.RecurrenceMath;

namespace Conbase.Tests.Unit;

/// <summary>Work Management phase 4 (V087): recurrence date maths and template tree checks – no database.</summary>
public class RecurrenceMathTests
{
    private static DateOnly D(string s) => DateOnly.Parse(s);
    private static string[] Dates(IEnumerable<DateOnly> ds) => ds.Select(d => d.ToString("yyyy-MM-dd")).ToArray();

    [Fact]
    public void Daily_every_n_days_counts_from_the_start_not_from_the_window()
    {
        var r = new R.Rule(TemplateValues.Daily, 3, null, null, D("2027-01-01"), null);
        Assert.Equal(["2027-01-01", "2027-01-04", "2027-01-07"], Dates(R.Between(r, D("2026-12-20"), D("2027-01-09"))));
        // a window starting between two occurrences lands on the next one of the same series
        Assert.Equal(["2027-01-07", "2027-01-10"], Dates(R.Between(r, D("2027-01-05"), D("2027-01-10"))));
        Assert.Equal(["2027-01-01", "2027-01-02"], Dates(R.Between(r with { Interval = 1 }, D("2027-01-01"), D("2027-01-02"))));
    }

    [Fact]
    public void Weekly_on_chosen_days_every_n_weeks_from_the_week_of_the_start()
    {
        // start on a Wednesday; Monday + Wednesday + Friday every second week (Monday of the start week is 2027-01-04)
        var r = new R.Rule(TemplateValues.Weekly, 2, null, null, D("2027-01-06"), null) { WeekDays = R.Monday | R.Wednesday | R.Friday };
        Assert.Equal(["2027-01-06", "2027-01-08", "2027-01-18", "2027-01-20", "2027-01-22", "2027-02-01"],
            Dates(R.Between(r, D("2027-01-01"), D("2027-02-01"))));
        // a window that starts in an "off" week skips to the next on week
        Assert.Equal(["2027-01-18"], Dates(R.Between(r, D("2027-01-11"), D("2027-01-18"))));
        // Sunday is the last day of the ISO week (bit 64)
        var sun = new R.Rule(TemplateValues.Weekly, 1, R.Sunday, null, D("2027-01-04"), null);
        Assert.Equal(["2027-01-10", "2027-01-17"], Dates(R.Between(sun, D("2027-01-04"), D("2027-01-17"))));
        Assert.Equal(64, R.Bit(DayOfWeek.Sunday));
        Assert.Equal(1, R.Bit(DayOfWeek.Monday));
    }

    [Fact]
    public void Monthly_day_31_uses_the_last_day_of_short_months_including_leap_february()
    {
        var r = new R.Rule(TemplateValues.Monthly, 1, null, 31, D("2027-01-15"), null);
        Assert.Equal(["2027-01-31", "2027-02-28", "2027-03-31", "2027-04-30"], Dates(R.Between(r, D("2027-01-01"), D("2027-04-30"))));
        var leap = r with { Start = D("2028-01-01") };
        Assert.Equal(["2028-01-31", "2028-02-29"], Dates(R.Between(leap, D("2028-01-01"), D("2028-02-29"))));
        // day 30 in February → 28; the next month is back to the 30th (no drift)
        var d30 = new R.Rule(TemplateValues.Monthly, 1, null, 30, D("2027-02-01"), null);
        Assert.Equal(["2027-02-28", "2027-03-30"], Dates(R.Between(d30, D("2027-02-01"), D("2027-03-31"))));
        // a start after the day of its own month: the first occurrence is next month
        var late = new R.Rule(TemplateValues.Monthly, 1, null, 5, D("2027-01-20"), null);
        Assert.Equal(["2027-02-05"], Dates(R.Between(late, D("2027-01-01"), D("2027-02-28"))));
    }

    [Fact]
    public void Monthly_every_n_months_and_end_date_bound_the_series()
    {
        var r = new R.Rule(TemplateValues.Monthly, 3, null, 10, D("2027-01-10"), D("2027-10-09"));
        Assert.Equal(["2027-01-10", "2027-04-10", "2027-07-10"], Dates(R.Between(r, D("2027-01-01"), D("2028-12-31"))));
        // a window that starts after an off month still follows the start's quarter rhythm
        Assert.Equal(["2027-07-10"], Dates(R.Between(r, D("2027-05-01"), D("2027-12-31"))));
        Assert.Empty(R.Between(r, D("2027-10-10"), D("2028-12-31")));
    }

    [Fact]
    public void Due_dates_respect_the_horizon_the_remaining_count_and_never_go_back_in_time()
    {
        var r = new R.Rule(TemplateValues.Daily, 1, null, null, D("2027-01-01"), null);
        // today 2027-01-10, lead 2 days → 10, 11, 12 (the 1st…9th were missed and are not created afterwards)
        Assert.Equal(["2027-01-10", "2027-01-11", "2027-01-12"], Dates(R.DueDates(r, D("2027-01-10"), 2, null)));
        Assert.Equal(["2027-01-10"], Dates(R.DueDates(r, D("2027-01-10"), 0, null)));
        Assert.Equal(["2027-01-10", "2027-01-11"], Dates(R.DueDates(r, D("2027-01-10"), 7, 2)));
        Assert.Empty(R.DueDates(r, D("2027-01-10"), 7, 0));
        // a rule starting in the future creates nothing before its start
        Assert.Equal(["2027-01-12"], Dates(R.DueDates(r with { Start = D("2027-01-12") }, D("2027-01-10"), 2, null)));
        // the horizon is capped at 60 days, and one run never creates more than MaxPerRun occurrences
        Assert.Equal(61, R.DueDates(r, D("2027-01-10"), 500, null).Count);
        Assert.True(R.DueDates(r, D("2027-01-10"), 60, null).Count <= TemplateValues.MaxPerRun);
        Assert.Equal(["2027-02-01", "2027-03-01"], Dates(R.Upcoming(new R.Rule(TemplateValues.Monthly, 1, null, 1, D("2027-01-15"), null), D("2027-01-15"), 2)));
    }

    [Fact]
    public void The_business_date_is_Viet_Nam_time_so_a_monthly_rule_is_due_on_the_1st_from_17_00_UTC()
    {
        // 31/12/2026 17:30 UTC = 01/01/2027 00:30 in Ho Chi Minh City
        var today = SystemClock.BusinessDate(new DateTime(2026, 12, 31, 17, 30, 0, DateTimeKind.Utc));
        Assert.Equal(D("2027-01-01"), today);
        Assert.Equal(D("2026-12-31"), SystemClock.BusinessDate(new DateTime(2026, 12, 31, 16, 59, 0, DateTimeKind.Utc)));
        var r = new R.Rule(TemplateValues.Monthly, 1, null, 1, D("2026-12-01"), null);
        Assert.Equal(["2027-01-01"], Dates(R.DueDates(r, today, 0, null)));
        Assert.Empty(R.DueDates(r, SystemClock.BusinessDate(new DateTime(2026, 12, 31, 16, 59, 0, DateTimeKind.Utc)), 0, null));
    }

    private static TaskTemplateItemInput I(string key, string? parent, string title = "Việc", int? s = 0, int? d = 1, string priority = "MEDIUM") =>
        new(key, parent, title, null, priority, null, s, d, false, null);

    [Fact]
    public void Template_tree_parent_first_depth_limit_offsets_and_priorities_are_checked()
    {
        var ok = TaskTemplateService.CleanItems([I("a", null), I("b", "a"), I("c", "b"), I("d", null)]);
        Assert.Equal([null, 0, 1, null], ok.Select(x => x.ParentIndex).ToArray());
        Assert.Throws<ValidationException>(() => TaskTemplateService.CleanItems([I("b", "a"), I("a", null)]));
        Assert.Throws<ValidationException>(() => TaskTemplateService.CleanItems([I("a", null), I("a", null)]));
        Assert.Throws<ValidationException>(() => TaskTemplateService.CleanItems([I("a", null, s: 5, d: 2)]));
        Assert.Throws<ValidationException>(() => TaskTemplateService.CleanItems([I("a", null, s: -1)]));
        Assert.Throws<ValidationException>(() => TaskTemplateService.CleanItems([I("a", null, priority: "NOW")]));
        Assert.Throws<ValidationException>(() => TaskTemplateService.CleanItems([]));
        // five levels are allowed, a sixth is not (same limit as tasks)
        var chain = Enumerable.Range(0, 5).Select(n => I($"k{n}", n == 0 ? null : $"k{n - 1}")).ToList();
        Assert.Equal(5, TaskTemplateService.CleanItems(chain).Count);
        chain.Add(I("k5", "k4"));
        Assert.Throws<ValidationException>(() => TaskTemplateService.CleanItems(chain));

        // stored rows come back in tree order with their depth
        var rows = new List<TaskTemplateItemRow>
        {
            new(3, 1, "con 2", null, "LOW", null, null, null, false, 30), new(1, null, "gốc", null, "LOW", null, null, null, false, 10),
            new(2, 1, "con 1", null, "LOW", null, null, null, false, 20), new(4, null, "gốc 2", null, "LOW", null, null, null, false, 40),
        };
        Assert.Equal([(1L, 0), (2L, 1), (3L, 1), (4L, 0)], TaskTemplateService.Ordered(rows).Select(x => (x.Row.Id, x.Depth)).ToArray());
    }
}
