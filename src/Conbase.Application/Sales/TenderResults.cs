using Conbase.Application.Abstractions;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Sales;

// ------------------------------------------------------------------ tender status history + results history (V046)

public sealed record TenderHistoryDto(long Id, string? FromStatus, string ToStatus, DateOnly? ResultDate, decimal? BidPrice, string? Note, bool IsBackfill,
    DateTime CreatedAt, string? CreatedByName);

public sealed class TenderResultQuery
{
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public long? InvestorPartnerId { get; set; }
}

public sealed record TenderResultRow(long Id, string PackageCode, string PackageName, long InvestorPartnerId, string InvestorName, decimal EstimatedValue,
    decimal? BidPrice, DateOnly? ResultDate, string Status, string? ResultNote, long? ProjectId, string? ProjectCode)
{
    public string? WinnerName { get; init; }
    public decimal? WinnerPrice { get; init; }
    public int CompetitorCount { get; init; }
    /// <summary>Lost: (our price − winner's price) / winner's price, %. Positive = we were more expensive.</summary>
    public decimal? GapPct => Status == TenderStatus.Lost && BidPrice is { } b && WinnerPrice is { } w && w > 0 ? Math.Round((b - w) * 100 / w, 2) : null;
}

public sealed record TenderCompetitorRow(long TenderPackageId, long? PartnerId, string CompetitorName, decimal? BidPrice, bool IsWinner);

public sealed record TenderResultSummary(int Finished, int Won, int Lost, int Cancelled, decimal? WinRate, decimal WonValue, decimal LostValue, decimal? AvgGapLostPct);
public sealed record TenderInvestorStat(long InvestorPartnerId, string InvestorName, int Won, int Lost, int Cancelled, decimal? WinRate, decimal WonValue);
public sealed record TenderCompetitorStat(long? PartnerId, string CompetitorName, int Met, int Wins, int WinsAgainstUs, decimal? AvgPriceVsOursPct);

public sealed record TenderResultsReport(DateOnly? From, DateOnly? To, TenderResultSummary Summary, IReadOnlyList<TenderResultRow> Packages,
    IReadOnlyList<TenderInvestorStat> Investors, IReadOnlyList<TenderCompetitorStat> Competitors, bool Truncated);

public interface ITenderResultRepository
{
    Task<IReadOnlyList<TenderHistoryDto>> HistoryAsync(long packageId);
    /// <summary>Finished packages (won / lost / cancelled) of the company, result date in [from, to]; at most <paramref name="max"/> rows, newest first.</summary>
    Task<IReadOnlyList<TenderResultRow>> FinishedAsync(long tenantId, long companyId, DateOnly? from, DateOnly? to, long? investorId, int max);
    Task<IReadOnlyList<TenderCompetitorRow>> CompetitorsAsync(IReadOnlyCollection<long> packageIds);
}

public sealed class TenderResultService(ITenderResultRepository repo, ITenderRepository tenders, ICurrentUser me, IAuthorizationService authz)
{
    public const int MaxPackages = 2000;

    public async Task<IReadOnlyList<TenderHistoryDto>> HistoryAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Tender.View);
        _ = await tenders.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Gói thầu", id);
        return await repo.HistoryAsync(id);
    }

    public async Task<TenderResultsReport> ReportAsync(TenderResultQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Tender.View);
        if (q.From is { } f && q.To is { } t && f > t) throw ValidationException.For("from", "Từ ngày phải trước hoặc bằng đến ngày.");
        var rows = await repo.FinishedAsync(me.TenantId, me.CompanyId, q.From, q.To, q.InvestorPartnerId, MaxPackages + 1);
        var truncated = rows.Count > MaxPackages;
        if (truncated) rows = rows.Take(MaxPackages).ToList();
        var comps = rows.Count == 0 ? [] : await repo.CompetitorsAsync(rows.Select(r => r.Id).ToList());
        return Build(q.From, q.To, rows, comps, truncated);
    }

    /// <summary>Pure computation of the report (tested on its own).</summary>
    public static TenderResultsReport Build(DateOnly? from, DateOnly? to, IReadOnlyList<TenderResultRow> rows, IReadOnlyList<TenderCompetitorRow> comps, bool truncated)
    {
        var byPackage = comps.GroupBy(c => c.TenderPackageId).ToDictionary(g => g.Key, g => g.ToList());
        var packages = rows.Select(r =>
        {
            var list = byPackage.GetValueOrDefault(r.Id) ?? [];
            var winner = r.Status == TenderStatus.Lost ? list.FirstOrDefault(c => c.IsWinner) : null;
            return r with { WinnerName = winner?.CompetitorName, WinnerPrice = winner?.BidPrice, CompetitorCount = list.Count };
        }).ToList();
        int won = packages.Count(p => p.Status == TenderStatus.Won), lost = packages.Count(p => p.Status == TenderStatus.Lost);
        var gaps = packages.Where(p => p.GapPct is not null).Select(p => p.GapPct!.Value).ToList();
        var summary = new TenderResultSummary(packages.Count, won, lost, packages.Count(p => p.Status == TenderStatus.Cancelled), Rate(won, lost),
            packages.Where(p => p.Status == TenderStatus.Won).Sum(p => p.BidPrice ?? 0), packages.Where(p => p.Status == TenderStatus.Lost).Sum(p => p.BidPrice ?? 0),
            gaps.Count > 0 ? Math.Round(gaps.Average(), 2) : null);
        var investors = packages.GroupBy(p => (p.InvestorPartnerId, p.InvestorName)).Select(g =>
        {
            int w = g.Count(p => p.Status == TenderStatus.Won), l = g.Count(p => p.Status == TenderStatus.Lost);
            return new TenderInvestorStat(g.Key.InvestorPartnerId, g.Key.InvestorName, w, l, g.Count(p => p.Status == TenderStatus.Cancelled), Rate(w, l),
                g.Where(p => p.Status == TenderStatus.Won).Sum(p => p.BidPrice ?? 0));
        }).OrderByDescending(i => i.Won + i.Lost).ThenBy(i => i.InvestorName).ToList();
        var ours = packages.ToDictionary(p => p.Id);
        var competitors = comps.Where(c => ours.ContainsKey(c.TenderPackageId))
            .GroupBy(c => c.PartnerId is { } pid ? $"p{pid}" : "n" + c.CompetitorName.Trim().ToUpperInvariant())
            .Select(g =>
            {
                var diffs = g.Where(c => c.BidPrice is not null && ours[c.TenderPackageId].BidPrice is > 0)
                    .Select(c => (c.BidPrice!.Value - ours[c.TenderPackageId].BidPrice!.Value) * 100 / ours[c.TenderPackageId].BidPrice!.Value).ToList();
                return new TenderCompetitorStat(g.First().PartnerId, g.First().CompetitorName.Trim(), g.Select(c => c.TenderPackageId).Distinct().Count(),
                    g.Count(c => c.IsWinner), g.Count(c => c.IsWinner && ours[c.TenderPackageId].Status == TenderStatus.Lost),
                    diffs.Count > 0 ? Math.Round(diffs.Average(), 2) : null);
            }).OrderByDescending(c => c.Met).ThenByDescending(c => c.Wins).ThenBy(c => c.CompetitorName).ToList();
        return new TenderResultsReport(from, to, summary, packages, investors, competitors, truncated);
    }

    private static decimal? Rate(int won, int lost) => won + lost == 0 ? null : Math.Round(won * 100m / (won + lost), 1);
}
