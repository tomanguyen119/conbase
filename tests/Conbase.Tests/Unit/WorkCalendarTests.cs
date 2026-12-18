using Conbase.Application.Work;
using Conbase.Shared;
using Xunit;
using R = Conbase.Application.Work.RecurrenceMath;

namespace Conbase.Tests.Unit;

/// <summary>Tenant working calendar (V092): capacity with holidays / half days / extra working days, recurrence shift / skip – no database.
/// The calendar entries below are test values, not a statement of any legal holiday.</summary>
public class WorkCalendarTests
{
    private static readonly CapacityRule MonFri = new(8m, [1, 2, 3, 4, 5]);
    private static DateOnly D(string s) => DateOnly.Parse(s);
    private static WorkCalendarEntry Off(string d, string name = "Nghỉ", decimal? hours = null, bool company = false) =>
        new(D(d), WorkCalendarValues.Holiday, name, hours, company);
    private static WorkCalendarEntry Work(string d, decimal? hours = null, bool company = false) =>
        new(D(d), WorkCalendarValues.Workday, "Làm bù", hours, company);

    [Fact]
    public void Day_hours_apply_holidays_half_days_extra_working_days_and_company_overrides()
    {
        var cal = new WorkCalendar(MonFri, [
            Off("2027-01-01", "Nghỉ đầu năm"),             // Friday: day off
            Off("2027-04-29", "Nửa ngày", hours: 4m),      // Thursday: half day
            Off("2027-05-01", "Thứ Bảy nghỉ"),              // Saturday: already off – stays 0, never adds time
            Off("2027-04-30", "Cả ngày", hours: 12m),      // more than the standard day: capped at 8
            Work("2027-01-09"),                            // Saturday worked: standard hours
            Work("2027-07-31", hours: 4m),                 // Saturday worked half a day
            Off("2027-09-02", "Chung"), Work("2027-09-02", company: true), // the company row wins over the tenant row
            Off("2027-09-03", "Riêng công ty", company: true),
        ]);
        Assert.Equal(0m, cal.Hours(D("2027-01-01")));
        Assert.Equal(8m, cal.Hours(D("2027-01-04")));
        Assert.Equal(4m, cal.Hours(D("2027-04-29")));
        Assert.Equal(0m, cal.Hours(D("2027-05-01")));
        Assert.Equal(8m, cal.Hours(D("2027-04-30")));
        Assert.Equal(8m, cal.Hours(D("2027-01-09")));
        Assert.Equal(4m, cal.Hours(D("2027-07-31")));
        Assert.Equal(0m, cal.Hours(D("2027-01-10"))); // an ordinary Sunday
        Assert.Equal(8m, cal.Hours(D("2027-09-02")));
        Assert.Equal(0m, cal.Hours(D("2027-09-03")));
        Assert.Equal("Nghỉ đầu năm", cal.DayOffReason(D("2027-01-01")));
        Assert.Equal("Ngày nghỉ hằng tuần", cal.DayOffReason(D("2027-01-10")));
        Assert.Null(cal.DayOffReason(D("2027-04-29")));    // a half day is a working day
        Assert.Equal(D("2027-01-04"), cal.NextWorkingDay(D("2027-01-01")));
        Assert.Equal(D("2027-01-09"), cal.NextWorkingDay(D("2027-01-08"))); // the compensatory Saturday counts
        var listed = cal.Between(D("2027-01-01"), D("2027-01-31"));
        Assert.Equal([(D("2027-01-01"), 0m), (D("2027-01-09"), 8m)], listed.Select(x => (x.Date, x.Hours)));
    }

    [Fact]
    public void Workload_capacity_and_spread_follow_the_calendar()
    {
        // week of Mon 2026-12-28 … Sun 2027-01-03 with 01/01 off and Thursday 31/12 a half day
        var cal = new WorkCalendar(MonFri, [Off("2027-01-01"), Off("2026-12-31", hours: 4m)]);
        decimal Week(WorkCalendar c, DateOnly? termination = null)
        {
            decimal sum = 0;
            for (var d = D("2026-12-28"); d <= D("2027-01-03"); d = d.AddDays(1)) sum += WorkloadEngine.Capacity(d, c, termination);
            return sum;
        }
        Assert.Equal(40m, Week(WorkCalendar.Standard(MonFri)));
        Assert.Equal(28m, Week(cal));
        Assert.Equal(24m, Week(cal, D("2026-12-30"))); // HR termination still stops capacity
        // with the compensatory Saturday 02/01 the week has 36 h
        Assert.Equal(36m, Week(new WorkCalendar(MonFri, [Off("2027-01-01"), Off("2026-12-31", hours: 4m), Work("2027-01-02")])));

        // 28 h over Mon–Sun: hours follow capacity (8, 8, 8, 4, 0, 0, 0 → 28) – no load on the holiday
        var s = WorkloadEngine.Spread(new(1, D("2026-12-28"), D("2027-01-03"), 28m), cal, D("2026-12-01"), D("2027-01-31"));
        Assert.Equal([D("2026-12-28"), D("2026-12-29"), D("2026-12-30"), D("2026-12-31")], s.Keys.Order().ToArray());
        Assert.Equal(8m, s[D("2026-12-28")]);
        Assert.Equal(4m, s[D("2026-12-31")]);
        Assert.False(s.ContainsKey(D("2027-01-01")));
        // a task only on the holiday is still shown (spread over its calendar days) instead of disappearing
        Assert.Equal(6m, Assert.Single(WorkloadEngine.Spread(new(2, null, D("2027-01-01"), 6m), cal, D("2026-12-01"), D("2027-01-31"))).Value);
        // without calendar days the result is exactly the V086 even split
        var plain = WorkloadEngine.Spread(new(3, D("2027-01-04"), D("2027-01-06"), 10m), WorkCalendar.Standard(MonFri), D("2027-01-01"), D("2027-01-31"));
        Assert.Equal(WorkloadEngine.Spread(new(3, D("2027-01-04"), D("2027-01-06"), 10m), MonFri, D("2027-01-01"), D("2027-01-31")), plain);
        Assert.Equal(10m, Math.Round(plain.Values.Sum(), 10));
    }

    [Fact]
    public void Holiday_policy_keeps_shifts_or_skips_and_the_key_stays_the_scheduled_date()
    {
        var cal = new WorkCalendar(MonFri, [Off("2027-01-01", "Nghỉ đầu năm"), Off("2027-01-04", "Nghỉ bù")]);
        // KEEP (default, and any rule without a calendar) never moves anything – the V087 behaviour
        Assert.Equal(new RecurrencePlanDay(D("2027-01-01"), D("2027-01-01"), false, null), HolidayPolicy.Resolve(D("2027-01-01"), WorkCalendarValues.Keep, cal));
        Assert.Equal(D("2027-01-01"), HolidayPolicy.Resolve(D("2027-01-01"), WorkCalendarValues.Shift, null).TaskDate);
        // SHIFT: Friday holiday → over the weekend and the Monday off → Tuesday
        var shifted = HolidayPolicy.Resolve(D("2027-01-01"), WorkCalendarValues.Shift, cal);
        Assert.Equal((D("2027-01-01"), D("2027-01-05"), false, "Nghỉ đầu năm"), (shifted.Scheduled, shifted.TaskDate, shifted.Skipped, shifted.Reason));
        // SKIP
        var skipped = HolidayPolicy.Resolve(D("2027-01-02"), WorkCalendarValues.Skip, cal);
        Assert.Equal((true, (DateOnly?)null, "Ngày nghỉ hằng tuần"), (skipped.Skipped, skipped.TaskDate, skipped.Reason));
        // a working day is never touched
        Assert.Equal(D("2027-01-06"), HolidayPolicy.Resolve(D("2027-01-06"), WorkCalendarValues.Skip, cal).TaskDate);
    }

    [Fact]
    public void Due_plan_shifts_month_end_and_skips_without_eating_the_count()
    {
        // monthly on the 31st: January 31 2027 is a Sunday, February uses its last day (Sunday 28), March 31 is a Wednesday
        var monthly = new R.Rule(TemplateValues.Monthly, 1, null, 31, D("2027-01-01"), null);
        var cal = WorkCalendar.Standard(MonFri);
        var shift = R.Plan(monthly, D("2027-01-01"), 3, WorkCalendarValues.Shift, cal);
        Assert.Equal([(D("2027-01-31"), D("2027-02-01")), (D("2027-02-28"), D("2027-03-01")), (D("2027-03-31"), D("2027-03-31"))],
            shift.Select(p => (p.Scheduled, p.TaskDate!.Value)));
        // the shifted task date can land in the next month – the key stays the scheduled month-end date
        Assert.All(shift, p => Assert.False(p.Skipped));

        // daily, SKIP: weekend and holiday dropped before the remaining count is applied
        var daily = new R.Rule(TemplateValues.Daily, 1, null, null, D("2026-12-30"), null);
        var hol = new WorkCalendar(MonFri, [Off("2027-01-01")]);
        var due = R.DuePlan(daily, D("2026-12-30"), 7, remaining: 3, WorkCalendarValues.Skip, hol);
        Assert.Equal([D("2026-12-30"), D("2026-12-31"), D("2027-01-04")], due.Select(p => p.Scheduled));
        // KEEP through the new overload = the old DueDates
        Assert.Equal(R.DueDates(daily, D("2026-12-30"), 3, null), R.DuePlan(daily, D("2026-12-30"), 3, null, WorkCalendarValues.Keep, hol).Select(p => p.Scheduled));
        // SHIFT: Friday 01/01 → Monday 04/01; the weekend dates shift too (both onto Monday) – each keeps its own key
        var shiftDue = R.DuePlan(daily, D("2026-12-31"), 4, null, WorkCalendarValues.Shift, hol);
        Assert.Equal([(D("2026-12-31"), D("2026-12-31")), (D("2027-01-01"), D("2027-01-04")), (D("2027-01-02"), D("2027-01-04")),
            (D("2027-01-03"), D("2027-01-04")), (D("2027-01-04"), D("2027-01-04"))], shiftDue.Select(p => (p.Scheduled, p.TaskDate!.Value)));
    }

    [Fact]
    public void Business_dates_of_the_calendar_are_vietnam_dates()
    {
        // 31/12/2026 17:30 UTC is already 01/01/2027 00:30 in Ho Chi Minh City: "today" is the holiday
        var cal = new WorkCalendar(MonFri, [Off("2027-01-01")]);
        var today = SystemClockDate(new DateTime(2026, 12, 31, 17, 30, 0, DateTimeKind.Utc));
        Assert.Equal(D("2027-01-01"), today);
        Assert.False(cal.IsWorkingDay(today));
        Assert.True(cal.IsWorkingDay(SystemClockDate(new DateTime(2026, 12, 31, 16, 59, 0, DateTimeKind.Utc))));
    }

    private static DateOnly SystemClockDate(DateTime utc) => WorkWeek.LocalDate(utc);

    [Theory]
    [InlineData("HOLIDAY", 4.0, true)]
    [InlineData("HOLIDAY", 24.0, false)]
    [InlineData("HOLIDAY", 0.1, false)]
    [InlineData("WORKDAY", 24.0, true)]
    [InlineData("WORKDAY", 3.3, false)]
    [InlineData("OTHER", null, false)]
    public void Input_rules(string type, double? hours, bool ok)
    {
        var input = new WorkCalendarDayInput(D("2027-01-01"), type, " Tên ", hours is null ? null : (decimal)hours, false, null);
        if (ok) Assert.Equal("Tên", WorkCalendarService.Clean(input).DayName);
        else Assert.Throws<ValidationException>(() => WorkCalendarService.Clean(input));
    }
}
