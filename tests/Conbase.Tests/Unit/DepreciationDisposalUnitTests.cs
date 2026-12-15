using Conbase.Application.Equipment;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>V051: depreciation of a period with its project split, and the suggested entries of a disposal.</summary>
public class DepreciationDisposalUnitTests
{
    private static readonly DateOnly Start = new(2023, 2, 1);
    private static readonly DateOnly End = new(2023, 2, 28);

    private static DepreciationAsset Asset(decimal opening = 0, DateOnly? disposed = null) =>
        new(1, "TB-1", "Máy", new DateOnly(2022, 12, 1), 12_000_000m, 0m, 12, disposed, opening);

    private static AssignmentSpan Span(long project, string from, string? to) =>
        new(1, project, $"DA{project}", null, DateOnly.Parse(from), to is null ? null : DateOnly.Parse(to));

    [Fact]
    public void Period_amount_is_accumulated_to_the_period_end_less_what_was_posted()
    {
        var l = DepreciationCalc.Compute(Asset(), Start, End, [], toProjects: false)!;
        Assert.Equal((2_000_000m, 2_000_000m, 10_000_000m), (l.Amount, l.AccumulatedAmount, l.BookValue));
        l = DepreciationCalc.Compute(Asset(opening: 1_000_000m), Start, End, [], false)!;
        Assert.Equal((1_000_000m, 2_000_000m), (l.Amount, l.AccumulatedAmount));
        Assert.Null(DepreciationCalc.Compute(Asset(opening: 2_000_000m), Start, End, [], false));            // nothing left for the period
        Assert.Null(DepreciationCalc.Compute(Asset(disposed: new DateOnly(2023, 1, 20)), Start, End, [], false)); // disposed before the period
        // disposed on 10 Feb: depreciation runs to the disposal date (2 full months since 1 Dec)
        l = DepreciationCalc.Compute(Asset(opening: 0, disposed: new DateOnly(2023, 2, 10)), Start, End, [], false)!;
        Assert.Equal(2_000_000m, l.AccumulatedAmount);
    }

    [Fact]
    public void Project_share_follows_the_days_on_each_project_and_idle_days_stay_with_the_company()
    {
        var spans = new[] { Span(10, "2023-01-20", "2023-02-10"), Span(20, "2023-02-15", null), Span(30, "2023-03-01", null) };
        var l = DepreciationCalc.Compute(Asset(opening: 1_000_000m), Start, End, spans, toProjects: true)!;
        // 10 / 14 / 4 idle of 28 days, 1.000.000: 357.142,86 / 500.000 / 142.857,14 → the spare đồng to the larger remainder
        Assert.Equal([(10L, 10, 357_143m), (20L, 14, 500_000m)], l.Projects.Select(p => (p.ProjectId, p.Days, p.Amount)));
        Assert.Equal(857_143m, l.ProjectAmount);
        // the whole period on one project → all of it
        l = DepreciationCalc.Compute(Asset(opening: 1_000_000m), Start, End, [Span(10, "2022-12-01", null)], true)!;
        Assert.Equal((28, 1_000_000m), (Assert.Single(l.Projects).Days, l.Projects[0].Amount));
        // no split asked → no project share
        Assert.Empty(DepreciationCalc.Compute(Asset(opening: 1_000_000m), Start, End, spans, false)!.Projects);
    }

    [Fact]
    public void Disposal_entries_follow_the_method()
    {
        var sale = DisposalJournal.Entries("SALE", 100m, 30m, 70m, 50m, 5m);
        Assert.Equal([("214", "211", 30m), ("811", "211", 70m), ("111 / 112 / 131", "711", 50m), ("811", "111 / 112 / 331", 5m)],
            sale.Select(e => (e.Debit, e.Credit, e.Amount)));
        Assert.Equal([("214", 100m)], DisposalJournal.Entries("SCRAP", 100m, 100m, 0m, 0m, 0m).Select(e => (e.Debit, e.Amount)));
        Assert.Equal("1381", DisposalJournal.Entries("LOSS", 100m, 0m, 100m, 0m, 0m).Single().Debit);
        Assert.Empty(DisposalJournal.Entries("RETURN_OWNER", 0m, 0m, 0m, 0m, 0m));
    }
}
