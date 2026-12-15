using Conbase.Application.Finance;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>V050: whole-đồng proportional split, VND equivalents of a foreign cash count, and the periodic count calendar.</summary>
public class CashRatioScheduleUnitTests
{
    [Fact]
    public void Split_adds_up_exactly_in_whole_dong_by_largest_remainder()
    {
        var parts = AllocationSplit.Split(100m, [1m, 1m, 1m]);
        Assert.Equal([34m, 33m, 33m], parts.Select(p => p.Amount));                    // the tie goes to the earlier part
        Assert.Equal([0.333333m, 0.333333m, 0.333333m], parts.Select(p => p.Ratio));

        parts = AllocationSplit.Split(12_000_000m, [60m, 25m, 15m]);
        Assert.Equal([7_200_000m, 3_000_000m, 1_800_000m], parts.Select(p => p.Amount));
        Assert.Equal([0.6m, 0.25m, 0.15m], parts.Select(p => p.Ratio));

        parts = AllocationSplit.Split(1_000_001m, [2.5m, 7.5m]);                        // 250000.25 / 750000.75 → the .75 gets the spare đồng
        Assert.Equal([250_000m, 750_001m], parts.Select(p => p.Amount));

        parts = AllocationSplit.Split(10m, [1m, 1_000_000m]);                          // a tiny share: 0 đồng, ratio never 0
        Assert.Equal([0m, 10m], parts.Select(p => p.Amount));
        Assert.Equal(0.000001m, parts[0].Ratio);

        var random = new Random(50);
        for (var i = 0; i < 500; i++)
        {
            var weights = Enumerable.Range(0, random.Next(1, 20)).Select(_ => (decimal)random.Next(1, 1_000_000) / random.Next(1, 100)).ToList();
            var amount = (decimal)random.Next(0, int.MaxValue);
            var split = AllocationSplit.Split(amount, weights);
            Assert.Equal(amount, split.Sum(p => p.Amount));
            Assert.All(split, p => Assert.Equal(decimal.Truncate(p.Amount), p.Amount));
            Assert.All(split, p => Assert.InRange(p.Ratio, 0.000001m, 1m));
        }

        Assert.Empty(AllocationSplit.Split(100m, []));
        Assert.Throws<ArgumentException>(() => AllocationSplit.Split(100.5m, [1m]));
        Assert.Throws<ArgumentException>(() => AllocationSplit.Split(100m, [1m, 0m]));
    }

    [Fact]
    public void Foreign_cash_count_shows_vnd_equivalents_and_form_08b()
    {
        Assert.Equal("08a-TT", CashCountForm.For("VND"));
        Assert.Equal("08b-TT", CashCountForm.For("USD"));
        Assert.Equal(25_450_500m, CashCountForm.Vnd(1_000m, 25_450.5m));
        Assert.Equal(3m, CashCountForm.Vnd(1m, 2.5m));                                  // half rounds away from zero
        Assert.Null(CashCountForm.Vnd(1_000m, null));
    }

    [Theory]
    [InlineData("MONTHLY", "2026-12-15", "2026-11-30")]
    [InlineData("MONTHLY", "2026-12-29", "2026-12-31")]                                // two days before the month end: due now
    [InlineData("MONTHLY", "2026-12-28", "2026-11-30")]
    [InlineData("MONTHLY", "2027-02-26", "2027-02-28")]
    [InlineData("QUARTERLY", "2026-12-15", "2026-09-30")]
    [InlineData("QUARTERLY", "2026-03-29", "2026-03-31")]
    [InlineData("QUARTERLY", "2026-02-01", "2025-12-31")]
    [InlineData("YEARLY", "2026-12-15", "2025-12-31")]
    [InlineData("YEARLY", "2026-12-30", "2026-12-31")]
    public void Target_is_the_latest_period_end_that_has_come_due(string frequency, string today, string expected) =>
        Assert.Equal(DateOnly.Parse(expected), CashCountCalendar.Target(frequency, DateOnly.Parse(today)));

    [Fact]
    public void Evaluate_due_done_overdue_and_upcoming()
    {
        var start = new DateOnly(2026, 1, 1);
        // due from two days before the month end up to five days after
        Assert.Equal(("DUE", new DateOnly(2026, 11, 30)), CashCountCalendar.Evaluate("MONTHLY", start, null, new DateOnly(2026, 12, 5)));
        Assert.Equal(("OVERDUE", new DateOnly(2026, 11, 30)), CashCountCalendar.Evaluate("MONTHLY", start, null, new DateOnly(2026, 12, 6)));
        Assert.Equal(("OVERDUE", new DateOnly(2026, 11, 30)), CashCountCalendar.Evaluate("MONTHLY", start, new DateOnly(2026, 11, 25), new DateOnly(2026, 12, 10)));
        // a count from four days before the period end settles it (a late count too); the next period end is shown
        Assert.Equal(("DONE", new DateOnly(2026, 12, 31)), CashCountCalendar.Evaluate("MONTHLY", start, new DateOnly(2026, 11, 26), new DateOnly(2026, 12, 10)));
        Assert.Equal(("DONE", new DateOnly(2026, 12, 31)), CashCountCalendar.Evaluate("MONTHLY", start, new DateOnly(2026, 12, 9), new DateOnly(2026, 12, 10)));
        // the next period end coming due replaces an overdue one
        Assert.Equal(("DUE", new DateOnly(2026, 12, 31)), CashCountCalendar.Evaluate("MONTHLY", start, null, new DateOnly(2026, 12, 29)));
        // nothing before the schedule starts
        Assert.Equal(("UPCOMING", new DateOnly(2026, 12, 31)), CashCountCalendar.Evaluate("QUARTERLY", new DateOnly(2026, 12, 1), null, new DateOnly(2026, 12, 15)));
        Assert.Equal(("UPCOMING", new DateOnly(2026, 12, 31)), CashCountCalendar.Evaluate("YEARLY", new DateOnly(2026, 1, 1), null, new DateOnly(2026, 6, 1)));
    }
}
