using Conbase.Application.Abstractions;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

// ---- Cost control by WBS × CBS (V064 / V065) -----------------------------------------------------------------------------------------------------
// One row per (WBS item, cost code) that has a budget, a cost (allocated as in V063), a payment or a forecast. The by-code cost report is the sum of these
// rows, so both screens always agree. Estimate at completion (EAC) of a row: incurred + the latest forecast of that row when there is one; otherwise the
// project's EAC method (COMMITTED – the behaviour before V065 – BUDGET_REMAINING or CPI).
//
// Open commitment (H-02): a commitment and the actual cost that consumes it often sit in different cells (a contract committed without WBS, its
// acceptances on a WBS item; an order allocated to one item, its material issued to another), so "max(committed, incurred) per cell" counted both.
// The commitment is relieved per commitment pool instead: a contract with its variations / settlement adjustments and acceptances (C:{contract}); the
// purchase orders of the project and its material issues / returns, per material (M:{material}); an order adjustment line (P:{order}) is never
// relieved. Open commitment of a pool = max(committed − incurred, 0) (a negative-only pool – a discount – stays negative); it is spread over the
// cells of the pool in proportion to their committed amount. Project EAC (COMMITTED) = incurred + Σ open commitment; cell EAC = cell incurred + the
// cell's share of open commitment, so the rows still add up to the project figure. Without pool data a cell is its own pool (= max(C, I)).

public static class EacMethods
{
    public const string Committed = "COMMITTED";
    public const string BudgetRemaining = "BUDGET_REMAINING";
    public const string Cpi = "CPI";
    public const string Forecast = "FORECAST";
    public static readonly string[] All = [Committed, BudgetRemaining, Cpi];
}

public static class BudgetOverrunRules
{
    public const string None = "NONE";
    public const string Warn = "WARN";
    public const string Block = "BLOCK";
    public static readonly string[] All = [None, Warn, Block];
}

public static class ForecastMethods
{
    public const string Manual = "MANUAL";
    public const string RemainingQuantity = "REMAINING_QTY";
    public static readonly string[] All = [Manual, RemainingQuantity];
}

public sealed record CostControlRawRow(long? WbsItemId, string? WbsCode, string? WbsName, decimal? ProgressPercent, long? CostCodeId, string? CostCode,
    string? CostName, decimal Budget, decimal Committed, decimal Incurred, decimal Settled, decimal? ForecastEtc, DateOnly? ForecastDate, string? ForecastMethod);
public sealed record CostControlMonthRaw(DateOnly Month, decimal Planned, decimal Incurred);
/// <summary>Committed / incurred cost of one cell (after allocation) that belongs to one commitment pool (see the header: C:, M:, P:, S: keys).</summary>
public sealed record CostControlCommitRaw(long? WbsItemId, long? CostCodeId, string PoolKey, decimal Committed, decimal Incurred);
/// <summary><c>Commitments</c> null = no pool data: every cell is its own pool (EAC = max(committed, incurred), as before H-02).</summary>
public sealed record CostControlData(string CurrencyCode, int Decimals, long? BudgetId, string? BudgetNo, string EacMethod, string BudgetOverrunRule,
    decimal RevenueCommitted, decimal RevenueIncurred, decimal RevenueSettled, IReadOnlyList<CostControlRawRow> Rows, IReadOnlyList<CostControlMonthRaw> Months,
    IReadOnlyList<CostControlCommitRaw>? Commitments = null);

/// <summary>
/// <c>EarnedValue</c> = budget × WBS progress (rows on a WBS item with progress); <c>Cpi</c> = earned value ÷ incurred cost. <c>EacBasis</c>: FORECAST,
/// COMMITTED, BUDGET_REMAINING or CPI – how the EAC was worked out. <c>OverBudget</c>: the project watches the budget (rule WARN / BLOCK), has a current
/// budget, and the row's EAC or commitment is above its budget.
/// </summary>
public sealed record CostControlRow(long? WbsItemId, string? WbsCode, string? WbsName, decimal? ProgressPercent, long? CostCodeId, string? CostCode,
    string? CostName, decimal Budget, decimal Committed, decimal Incurred, decimal Settled, decimal EstimateToComplete, decimal EstimateAtCompletion,
    decimal Variance, decimal? EarnedValue, decimal? Cpi, string EacBasis, DateOnly? ForecastDate, string? ForecastMethod, bool OverBudget);
/// <summary>One month: the budget phased into it and the cost incurred in it, and both cumulated (planned vs actual curve).</summary>
public sealed record CostControlMonth(string Month, decimal Planned, decimal Incurred, decimal CumulativePlanned, decimal CumulativeIncurred);
public sealed record CostControl(long ProjectId, string CurrencyCode, long? BudgetId, string? BudgetNo, string EacMethod, string BudgetOverrunRule,
    decimal Budget, decimal Committed, decimal Incurred, decimal Settled, decimal EstimateToComplete, decimal EstimateAtCompletion, decimal Variance,
    decimal UnphasedBudget, int OverBudgetRows, IReadOnlyList<CostControlRow> Rows, IReadOnlyList<CostControlMonth> Months);

/// <summary>A cost entry behind a cost control cell (after allocation): the document, its share and how the share was decided.</summary>
public sealed record CostControlEntry(long EntryId, DateOnly EntryDate, string Stage, string SourceType, long SourceId, string? SourceNo, string? PartnerName,
    string Basis, decimal Amount, string? Description);

public sealed class CostControlQuery
{
    /// <summary>The WBS item of the cell; 0 = cost not on a WBS item.</summary>
    public long WbsItemId { get; set; }
    /// <summary>The cost code of the cell; 0 = cost without a cost code.</summary>
    public long CostCodeId { get; set; }
}

public interface ICostControlRepository
{
    Task<CostControlData?> DataAsync(long tenantId, long projectId);
    Task<IReadOnlyList<CostControlEntry>> EntriesAsync(long tenantId, long projectId, long? wbsItemId, long? costCodeId, int max);
    /// <summary>V067: time-related cost codes (est.CostCode.IsTimeRelated) of the project with budget, incurred and incurred in the 3 months before <paramref name="monthStart"/>.</summary>
    Task<DelayScenarioData> DelayDataAsync(long tenantId, long projectId, DateOnly monthStart);
}

public sealed record DelayCostRaw(long CostCodeId, string CostCode, string CostName, decimal Budget, decimal Incurred, decimal IncurredRecent);
public sealed record DelayScenarioData(DateOnly? StartDate, DateOnly? PlannedEndDate, IReadOnlyList<DelayCostRaw> Codes);
/// <summary>One time-related cost code in a delay scenario: its monthly cost and how it was worked out (RECENT_3M or BUDGET_SPREAD).</summary>
public sealed record DelayScenarioLine(long CostCodeId, string CostCode, string CostName, decimal MonthlyCost, string Basis, decimal ExtraCost);
/// <summary>
/// What-if "the works finish <c>Months</c> later": time-related cost keeps running at its monthly rate. An ESTIMATE – nothing is saved. Profit figures use the
/// revenue under contract (ledger REVENUE·COMMITTED); null when there is none.
/// </summary>
public sealed record DelayScenario(long ProjectId, string CurrencyCode, int Months, DateOnly? PlannedEndDate, DateOnly? NewEndDate, decimal Budget,
    decimal EstimateAtCompletion, decimal ExtraCost, decimal NewEstimateAtCompletion, decimal Variance, decimal NewVariance, decimal RevenueCommitted,
    decimal? Profit, decimal? NewProfit, IReadOnlyList<DelayScenarioLine> Lines, IReadOnlyList<string> Notes);

public static class CostControlRepositoryExtensions
{
    /// <summary>The by-code cost report of a project (empty report when the project is not found).</summary>
    public static async Task<CostReport> ReportAsync(this ICostControlRepository repo, long tenantId, long projectId) =>
        await repo.DataAsync(tenantId, projectId) is { } d
            ? CostControlCalc.Report(projectId, d)
            : new CostReport(projectId, "", null, null, 0, 0, 0, 0, 0, 0, 0, 0, 0, []);
}

public static class CostControlCalc
{
    /// <summary>The delay scenario: per time-related code, the monthly cost of the last 3 months, else its budget spread over the planned duration.</summary>
    public static DelayScenario Delay(long projectId, CostControl cc, CostControlData d, DelayScenarioData x, int months, int decimals)
    {
        var notes = new List<string> { "Ước tính (what-if), không lưu: chi phí theo thời gian (quản lý công trường, an toàn, điện nước…) tiếp tục phát sinh theo mức tháng." };
        int? duration = x.StartDate is { } s && x.PlannedEndDate is { } e && e > s ? Math.Max(1, (e.Year - s.Year) * 12 + e.Month - s.Month + 1) : null;
        var lines = new List<DelayScenarioLine>();
        foreach (var c in x.Codes)
        {
            decimal monthly; string basis;
            if (c.IncurredRecent > 0) { monthly = Math.Round(c.IncurredRecent / 3m, decimals); basis = "RECENT_3M"; }
            else if (c.Budget > 0 && duration is { } n) { monthly = Math.Round(c.Budget / n, decimals); basis = "BUDGET_SPREAD"; }
            else continue;
            lines.Add(new DelayScenarioLine(c.CostCodeId, c.CostCode, c.CostName, monthly, basis, monthly * months));
        }
        if (x.Codes.Count == 0) notes.Add("Dự án chưa có mã chi phí nào được đánh dấu \"theo thời gian\" (Danh mục mã chi phí) – chi phí phát sinh thêm bằng 0.");
        else if (lines.Count < x.Codes.Count) notes.Add("Một số mã chi phí theo thời gian chưa có chi phí 3 tháng gần nhất hay ngân sách + thời gian kế hoạch – không tính được.");
        if (lines.Any(l => l.Basis == "BUDGET_SPREAD")) notes.Add("Mã chưa phát sinh 3 tháng gần nhất được tính theo ngân sách chia đều cho thời gian kế hoạch của dự án.");
        var extra = lines.Sum(l => l.ExtraCost);
        var newEac = cc.EstimateAtCompletion + extra;
        decimal? profit = d.RevenueCommitted > 0 ? d.RevenueCommitted - cc.EstimateAtCompletion : null;
        if (profit is null) notes.Add("Chưa có doanh thu hợp đồng trong sổ – không tính lợi nhuận.");
        return new DelayScenario(projectId, d.CurrencyCode, months, x.PlannedEndDate, x.PlannedEndDate?.AddMonths(months), cc.Budget, cc.EstimateAtCompletion,
            extra, newEac, cc.Budget - cc.EstimateAtCompletion, cc.Budget - newEac, d.RevenueCommitted, profit, profit is null ? null : d.RevenueCommitted - newEac,
            lines.OrderByDescending(l => l.ExtraCost).ToList(), notes);
    }

    /// <summary>
    /// <paramref name="openCommitted"/>: the commitment of the row not yet consumed by actual cost (see the header); null = the row is its own pool,
    /// max(committed − incurred, 0).
    /// </summary>
    public static CostControlRow Row(CostControlRawRow r, string eacMethod, string overrunRule, bool hasBudget, int decimals, decimal? openCommitted = null)
    {
        // the cost the row is bound to reach: what is spent plus what is committed and not consumed yet
        var bound = r.Incurred + (openCommitted ?? Math.Max(r.Committed - r.Incurred, 0));
        decimal? ev = r.WbsItemId is not null && r.ProgressPercent is > 0 && r.Budget > 0 ? Math.Round(r.Budget * r.ProgressPercent.Value / 100m, decimals) : null;
        decimal? cpi = ev is > 0 && r.Incurred > 0 ? Math.Round(ev.Value / r.Incurred, 4) : null;
        decimal eac;
        string basis;
        if (r.ForecastEtc is { } etc) { eac = r.Incurred + etc; basis = EacMethods.Forecast; }
        else if (eacMethod == EacMethods.Cpi && ev is > 0 && r.Incurred > 0)
        {
            // BAC ÷ CPI = budget × incurred ÷ earned value; never below what is already committed or spent
            eac = Math.Max(Math.Round(r.Budget * r.Incurred / ev.Value, decimals), bound);
            basis = EacMethods.Cpi;
        }
        else if (eacMethod is EacMethods.BudgetRemaining or EacMethods.Cpi)
        { eac = Math.Max(r.Budget, bound); basis = EacMethods.BudgetRemaining; }
        else { eac = bound; basis = EacMethods.Committed; }
        var variance = r.Budget - eac;
        var over = overrunRule != BudgetOverrunRules.None && hasBudget && (variance < 0 || r.Committed > r.Budget);
        return new CostControlRow(r.WbsItemId, r.WbsCode, r.WbsName, r.ProgressPercent, r.CostCodeId, r.CostCode, r.CostName, r.Budget, r.Committed, r.Incurred,
            r.Settled, eac - r.Incurred, eac, variance, ev, cpi, basis, r.ForecastDate, r.ForecastMethod, over);
    }

    public static CostControl Build(long projectId, CostControlData d)
    {
        var open = d.Commitments is { } pools ? OpenCommitments(pools, d.Decimals) : null;
        var rows = d.Rows.Select(r => Row(r, d.EacMethod, d.BudgetOverrunRule, d.BudgetId is not null, d.Decimals,
                open is null ? null : open.GetValueOrDefault((r.WbsItemId, r.CostCodeId))))
            .OrderBy(r => r.WbsItemId is null ? 1 : 0).ThenBy(r => r.WbsCode, StringComparer.Ordinal)
            .ThenBy(r => r.CostCodeId is null ? 1 : 0).ThenBy(r => r.CostCode, StringComparer.Ordinal).ToList();
        decimal cumPlan = 0, cumInc = 0;
        var months = new List<CostControlMonth>();
        foreach (var m in d.Months.OrderBy(m => m.Month))
        {
            cumPlan += m.Planned;
            cumInc += m.Incurred;
            months.Add(new CostControlMonth(m.Month.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture), m.Planned, m.Incurred, cumPlan, cumInc));
        }
        var budget = rows.Sum(r => r.Budget);
        return new CostControl(projectId, d.CurrencyCode, d.BudgetId, d.BudgetNo, d.EacMethod, d.BudgetOverrunRule, budget, rows.Sum(r => r.Committed),
            rows.Sum(r => r.Incurred), rows.Sum(r => r.Settled), rows.Sum(r => r.EstimateToComplete), rows.Sum(r => r.EstimateAtCompletion),
            rows.Sum(r => r.Variance), budget - d.Months.Sum(m => m.Planned), rows.Count(r => r.OverBudget), rows, months);
    }

    /// <summary>
    /// H-02: the open commitment of every cell. Per pool: open = max(committed − incurred, 0) when the pool commits a positive amount, else
    /// min(committed − incurred, 0) (a reduction not yet matched by the same reduction of the incurred cost, e.g. an order settlement's variance); spread over the cells holding the pool's commitment in proportion to it, rounded to the currency and the rounding
    /// difference put on the largest share so the cells add up to the pool exactly.
    /// </summary>
    public static IReadOnlyDictionary<(long? WbsItemId, long? CostCodeId), decimal> OpenCommitments(IReadOnlyList<CostControlCommitRaw> pools, int decimals)
    {
        var result = new Dictionary<(long?, long?), decimal>();
        foreach (var pool in pools.GroupBy(p => p.PoolKey, StringComparer.Ordinal))
        {
            var cells = pool.GroupBy(p => (p.WbsItemId, p.CostCodeId)).Select(g => (Key: g.Key, Committed: g.Sum(x => x.Committed)))
                .Where(c => c.Committed != 0).ToList();
            var committed = cells.Sum(c => c.Committed);
            if (committed == 0) continue;
            var incurred = pool.Sum(p => p.Incurred);
            var open = committed > 0 ? Math.Max(committed - incurred, 0) : Math.Min(committed - incurred, 0);
            if (open == 0) continue;
            var shares = cells.Select(c => (c.Key, Share: Math.Round(open * c.Committed / committed, decimals, MidpointRounding.AwayFromZero))).ToList();
            var diff = open - shares.Sum(s => s.Share);
            if (diff != 0)
            {
                var i = shares.FindIndex(s => Math.Abs(s.Share) == shares.Max(x => Math.Abs(x.Share)));
                shares[i] = (shares[i].Key, shares[i].Share + diff);
            }
            foreach (var (key, share) in shares) result[key] = result.GetValueOrDefault(key) + share;
        }
        return result;
    }

    /// <summary>The by-code budget-vs-actual report: the cost control rows added up per cost code.</summary>
    public static CostReport Report(long projectId, CostControlData d)
    {
        var cc = Build(projectId, d);
        var lines = cc.Rows.GroupBy(r => r.CostCodeId).Select(g =>
        {
            var first = g.First();
            var forecasts = g.Where(r => r.EacBasis == EacMethods.Forecast).ToList();
            var eac = g.Sum(r => r.EstimateAtCompletion);
            var budget = g.Sum(r => r.Budget);
            return new CostReportLine(g.Key, first.CostCode ?? "—", first.CostName ?? "Chưa phân mã chi phí", budget, g.Sum(r => r.Committed), g.Sum(r => r.Incurred),
                g.Sum(r => r.Settled), forecasts.Count > 0 ? forecasts.Sum(r => r.EstimateToComplete) : null, forecasts.Max(r => r.ForecastDate), eac, budget - eac);
        }).OrderBy(l => l.CostCodeId is null ? 1 : 0).ThenBy(l => l.CostCode, StringComparer.Ordinal).ToList();
        return new CostReport(projectId, d.CurrencyCode, d.BudgetId, d.BudgetNo, lines.Sum(l => l.Budget), lines.Sum(l => l.Committed), lines.Sum(l => l.Incurred),
            lines.Sum(l => l.Settled), lines.Sum(l => l.EstimateAtCompletion), lines.Sum(l => l.Variance), d.RevenueCommitted, d.RevenueIncurred, d.RevenueSettled,
            lines);
    }
}

/// <summary>Cost control screen of a project (fin.report.view) and its drill-down to the documents (fin.ledger.view).</summary>
public sealed class CostControlService(ICostControlRepository repo, ICurrentUser me, IAuthorizationService authz, IClock clock)
{
    public const int MaxDelayMonths = 36;

    public async Task<DelayScenario> DelayScenarioAsync(long projectId, int months)
    {
        await authz.EnsurePermissionAsync(Permissions.Finance.ReportView);
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Finance.ReportView);
        if (months is < 1 or > MaxDelayMonths) throw ValidationException.For("months", $"Số tháng chậm từ 1 đến {MaxDelayMonths}.");
        var d = await repo.DataAsync(me.TenantId, projectId) ?? throw new NotFoundException("Dự án", projectId);
        var today = clock.Today;
        var x = await repo.DelayDataAsync(me.TenantId, projectId, new DateOnly(today.Year, today.Month, 1));
        return CostControlCalc.Delay(projectId, CostControlCalc.Build(projectId, d), d, x, months, d.Decimals);
    }

    public async Task<CostControl> GetAsync(long projectId)
    {
        await authz.EnsurePermissionAsync(Permissions.Finance.ReportView);
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Finance.ReportView);
        var d = await repo.DataAsync(me.TenantId, projectId) ?? throw new NotFoundException("Dự án", projectId);
        return CostControlCalc.Build(projectId, d);
    }

    public const int MaxEntries = 500;

    public async Task<IReadOnlyList<CostControlEntry>> EntriesAsync(long projectId, CostControlQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Finance.LedgerView);
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Finance.LedgerView);
        if (q.WbsItemId < 0) throw ValidationException.For("wbsItemId", "Hạng mục WBS không hợp lệ.");
        if (q.CostCodeId < 0) throw ValidationException.For("costCodeId", "Mã chi phí không hợp lệ.");
        return await repo.EntriesAsync(me.TenantId, projectId, q.WbsItemId == 0 ? null : q.WbsItemId, q.CostCodeId == 0 ? null : q.CostCodeId, MaxEntries);
    }
}
