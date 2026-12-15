using Conbase.Application.Sales;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>V046: tender results history – win rate, price gap to the winner, investor and competitor statistics.</summary>
public class TenderResultsTests
{
    private static TenderResultRow Row(long id, string status, decimal? bid, long investor = 1, string investorName = "CĐT A") =>
        new(id, $"GT-{id}", $"Gói {id}", investor, investorName, 0m, bid, new DateOnly(2026, 12, 1), status, null, null, null);

    [Fact]
    public void Win_rate_counts_won_and_lost_only_and_the_gap_is_against_the_winner()
    {
        var rows = new[] { Row(1, "WON", 100m), Row(2, "LOST", 110m), Row(3, "LOST", 90m, 2, "CĐT B"), Row(4, "CANCELLED", null) };
        var comps = new[]
        {
            new TenderCompetitorRow(1, 7, "Nhà thầu X", 105m, false),
            new TenderCompetitorRow(2, 7, "Nhà thầu X", 100m, true),
            new TenderCompetitorRow(3, null, "Nhà thầu Y ", 80m, true),
            new TenderCompetitorRow(3, 7, "Nhà thầu X", null, false),
        };
        var r = TenderResultService.Build(null, null, rows, comps, false);

        Assert.Equal(new TenderResultSummary(4, 1, 2, 1, 33.3m, 100m, 200m, 11.25m), r.Summary); // gaps: +10 %, +12.5 %
        var p2 = r.Packages.Single(p => p.Id == 2);
        Assert.Equal(("Nhà thầu X", 100m, 10m, 1), (p2.WinnerName, p2.WinnerPrice, p2.GapPct, p2.CompetitorCount));
        Assert.Null(r.Packages.Single(p => p.Id == 1).WinnerName); // we won: no other winner, no gap

        var a = r.Investors.Single(i => i.InvestorName == "CĐT A");
        Assert.Equal((1, 1, 1, 50m, 100m), (a.Won, a.Lost, a.Cancelled, a.WinRate, a.WonValue));
        Assert.Equal(0m, r.Investors.Single(i => i.InvestorName == "CĐT B").WinRate);

        var x = r.Competitors.First();
        Assert.Equal(("Nhà thầu X", 3, 1, 1), (x.CompetitorName, x.Met, x.Wins, x.WinsAgainstUs));
        Assert.Equal(Math.Round((5m + -9.0909090909m) / 2, 2), x.AvgPriceVsOursPct); // +5 % on package 1, −9.09 % on package 2; no price on 3
        Assert.Equal(("Nhà thầu Y", 1), (r.Competitors[1].CompetitorName, r.Competitors[1].Wins));
    }

    [Fact]
    public void Nothing_finished_gives_no_rate()
    {
        var r = TenderResultService.Build(null, null, [Row(1, "CANCELLED", 5m)], [], false);
        Assert.Null(r.Summary.WinRate);
        Assert.Null(r.Summary.AvgGapLostPct);
        Assert.Empty(r.Competitors);
    }
}
