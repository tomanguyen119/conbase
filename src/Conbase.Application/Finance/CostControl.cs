using Conbase.Application.Abstractions;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

// ---- Cost control by WBS × CBS (V064 / V065) -----------------------------------------------------------------------------------------------------
// One row per (WBS item, cost code) that has a budget, a cost (allocated as in V063), a payment or a forecast. The by-code cost report is the sum of these
// rows, so both screens always agree. Estimate at completion (EAC) of a row: incurred + the latest forecast of that row when there is one; otherwise the
// project's EAC method (COMMITTED – the behaviour before V065 – BUDGET_REMAINING or CPI).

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
public sealed record CostControlData(string CurrencyCode, int Decimals, long? BudgetId, string? BudgetNo, string EacMethod, string BudgetOverrunRule,
    decimal RevenueCommitted, decimal RevenueIncurred, decimal RevenueSettled, IReadOnlyList<CostControlRawRow> Rows, IReadOnlyList<CostControlMonthRaw> Months);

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
}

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
    public static CostControlRow Row(CostControlRawRow r, string eacMethod, string overrunRule, bool hasBudget, int decimals)
    {
        decimal? ev = r.WbsItemId is not null && r.ProgressPercent is > 0 && r.Budget > 0 ? Math.Round(r.Budget * r.ProgressPercent.Value / 100m, decimals) : null;
        decimal? cpi = ev is > 0 && r.Incurred > 0 ? Math.Round(ev.Value / r.Incurred, 4) : null;
        decimal eac;
        string basis;
        if (r.ForecastEtc is { } etc) { eac = r.Incurred + etc; basis = EacMethods.Forecast; }
        else if (eacMethod == EacMethods.Cpi && ev is > 0 && r.Incurred > 0)
        {
            // BAC ÷ CPI = budget × incurred ÷ earned value; never below what is already committed or spent
            eac = Math.Max(Math.Round(r.Budget * r.Incurred / ev.Value, decimals), Math.Max(r.Committed, r.Incurred));
            basis = EacMethods.Cpi;
        }
        else if (eacMethod is EacMethods.BudgetRemaining or EacMethods.Cpi)
        { eac = Math.Max(r.Budget, Math.Max(r.Committed, r.Incurred)); basis = EacMethods.BudgetRemaining; }
        else { eac = Math.Max(r.Committed, r.Incurred); basis = EacMethods.Committed; }
        var variance = r.Budget - eac;
        var over = overrunRule != BudgetOverrunRules.None && hasBudget && (variance < 0 || r.Committed > r.Budget);
        return new CostControlRow(r.WbsItemId, r.WbsCode, r.WbsName, r.ProgressPercent, r.CostCodeId, r.CostCode, r.CostName, r.Budget, r.Committed, r.Incurred,
            r.Settled, eac - r.Incurred, eac, variance, ev, cpi, basis, r.ForecastDate, r.ForecastMethod, over);
    }

    public static CostControl Build(long projectId, CostControlData d)
    {
        var rows = d.Rows.Select(r => Row(r, d.EacMethod, d.BudgetOverrunRule, d.BudgetId is not null, d.Decimals))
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
public sealed class CostControlService(ICostControlRepository repo, ICurrentUser me, IAuthorizationService authz)
{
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
