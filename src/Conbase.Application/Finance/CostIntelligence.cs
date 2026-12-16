using System.Globalization;
using System.Text.Json;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

// ---- read model ----------------------------------------------------------------------------------------------------------------

public sealed record CiProject(long Id, long CompanyId, string ProjectCode, string ProjectName, string Status, decimal? ContractValue, decimal ProgressPercent,
    string CurrencyCode);
public sealed record RevenueContractDto(long Id, string ContractNo, string ContractName, string Status, decimal OriginalValue, decimal ApprovedVariationValue,
    decimal CurrentValue);
public sealed record BudgetVersions(decimal? OriginalAmount, int? OriginalVersion, decimal? CurrentAmount, int? CurrentVersion);
public sealed record WbsBudgetRow(long? WbsItemId, decimal Amount, decimal? ProgressPercent, DateOnly? PlannedStart, DateOnly? PlannedEnd);

/// <summary>Earned value is only reported when the data supports it; otherwise <see cref="Missing"/> says what is lacking.</summary>
public sealed record EarnedValueResult(bool Available, IReadOnlyList<string> Missing, decimal? BudgetAtCompletion, decimal? WbsCoveragePct,
    decimal? EarnedValue, decimal? PlannedValue, decimal? ActualCost, decimal? Cv, decimal? Sv, decimal? Cpi, decimal? Spi, decimal? EacByCpi);

public sealed record CostLine(long? CostCodeId, string CostCode, string CostName, decimal Budget, decimal Committed, decimal Incurred, decimal Settled,
    decimal? EstimateToComplete, DateOnly? ForecastDate, decimal EstimateAtCompletion, decimal Variance, string EacMethod);

public sealed record ProfitSnapshotDto(long Id, DateOnly SnapshotDate, string Source, decimal? RevenueAtCompletion, string RevenueSource, decimal Budget,
    decimal Committed, decimal Incurred, decimal Settled, decimal EstimateAtCompletion, decimal? ProjectedProfit, decimal? MarginPct, decimal ProgressPercent,
    decimal? EarnedValue, decimal? PlannedValue, decimal? Cpi, decimal? Spi, DateTime CreatedAt);

/// <summary>
/// Profit picture of one project. Figures are labelled by kind: ACTUAL (ledger postings: committed / incurred / settled), PLAN (budget, contract)
/// and FORECAST (EAC, projected profit, margin, earned-value projections). Nothing here is AI-inferred.
/// </summary>
public sealed record CostIntelligenceDto(long ProjectId, string ProjectCode, string ProjectName, string CurrencyCode, DateTime AsOf,
    decimal? RevenueAtCompletion, string RevenueSource, IReadOnlyList<RevenueContractDto> RevenueContracts, decimal RevenueIncurred, decimal RevenueSettled,
    decimal? OriginalBudget, int? OriginalBudgetVersion, decimal CurrentBudget, int? CurrentBudgetVersion,
    decimal Committed, decimal Incurred, decimal Settled, decimal UnallocatedCost,
    decimal EstimateAtCompletion, decimal EstimateToComplete, IReadOnlyList<string> EacWarnings,
    decimal? ProjectedProfit, decimal? MarginPct, decimal? BudgetedMarginPct, decimal ProgressPercent,
    EarnedValueResult EarnedValue, IReadOnlyList<CostLine> Lines, IReadOnlyList<ProfitSnapshotDto> Trend, int OpenAnomalies, int HighAnomalies);

// ---- anomalies -------------------------------------------------------------------------------------------------------------------

public sealed record CostAnomalyDto(long Id, long ProjectId, string RuleCode, string Severity, decimal Confidence, string Title, string Explanation,
    string Suggestion, decimal? ActualValue, decimal? ExpectedValue, decimal? DeviationPct, decimal? AmountAtRisk, string SourceType, long? SourceId,
    string? SourceRef, JsonElement Evidence, string Status, DateTime FirstDetectedAt, DateTime LastDetectedAt, string? ResolutionNote,
    string? ResolvedByName, DateTime? ResolvedAt, string RowVersion);

/// <summary>A finding produced by a rule (deterministic, reproducible from the source rows listed in the evidence).</summary>
public sealed record AnomalyFinding(string RuleCode, string Severity, decimal Confidence, string Title, string Explanation, string Suggestion,
    decimal? ActualValue, decimal? ExpectedValue, decimal? DeviationPct, decimal? AmountAtRisk, string SourceType, long? SourceId, string? SourceRef,
    object Evidence, string Fingerprint);

public sealed record AnomalyScanResult(long ProjectId, DateTime ScannedAt, int Found, int New, int Reopened, int Cleared, IReadOnlyList<string> RulesRun);
public sealed record AnomalyDecisionInput(string Status, string? Note, string? RowVersion);
public sealed class AnomalyQuery : ListQuery
{
    public string? Rule { get; set; }
}
public sealed record AnomalyHead(long Id, long ProjectId, string Status, string Severity, string Title);

// rule inputs (rows read from the existing modules)
public sealed record PoPriceRow(long PoLineId, long PoId, string PoNo, DateOnly OrderDate, long MaterialId, string MaterialCode, string MaterialName,
    long UomId, long CurrencyId, decimal Quantity, decimal UnitPrice, string? SupplierName);
public sealed record PriceRefRow(long MaterialId, long UomId, long CurrencyId, decimal UnitPrice, DateOnly PriceDate, long? PoLineId);
public sealed record InvoiceRow(long Id, string InvoiceNo, string? InvoiceSeries, DateOnly InvoiceDate, long PartnerId, string PartnerName, decimal TotalAmount);
public sealed record LedgerEntryRow(long Id, string Stage, string SourceType, long? SourceId, DateOnly EntryDate, decimal Amount, string? Description);
public sealed record MaterialUsageRow(long MaterialId, string MaterialCode, string MaterialName, string? UomCode, decimal PlannedQuantity, decimal IssuedQuantity);
public sealed record ContractPayableRow(long ContractId, string ContractNo, string? PartnerName, decimal CurrentValue, decimal VatRate, decimal Payables, int PayableCount);
public sealed record ProjectRef(long TenantId, long CompanyId, long ProjectId);

public interface ICostIntelligenceRepository
{
    Task<CiProject?> ProjectAsync(long tenantId, long companyId, long projectId);
    Task<IReadOnlyList<RevenueContractDto>> RevenueContractsAsync(long projectId);
    Task<BudgetVersions> BudgetVersionsAsync(long projectId);
    Task<IReadOnlyList<WbsBudgetRow>> WbsBudgetAsync(long projectId);
    Task<int> VerifiedProgressCountAsync(long projectId);
    Task<IReadOnlyList<ProfitSnapshotDto>> SnapshotsAsync(long projectId, int take);
    Task UpsertSnapshotAsync(long tenantId, long companyId, long projectId, DateOnly date, string source, CostIntelligenceDto d, long? userId);
    Task<(int Open, int High)> AnomalyCountsAsync(long projectId);
    // rules
    Task<IReadOnlyList<PoPriceRow>> RecentPoLinesAsync(long projectId, DateOnly since);
    Task<IReadOnlyList<PriceRefRow>> PriceReferencesAsync(long tenantId, IReadOnlyCollection<long> materialIds, DateOnly since);
    Task<IReadOnlyList<InvoiceRow>> PostedInvoicesAsync(long projectId);
    Task<IReadOnlyList<LedgerEntryRow>> UnallocatedEntriesAsync(long tenantId, long projectId);
    Task<IReadOnlyList<MaterialUsageRow>> MaterialUsageAsync(long projectId);
    Task<IReadOnlyList<ContractPayableRow>> CostContractPayablesAsync(long projectId);
    // persistence
    Task<(long Id, bool Created, bool Reopened)> UpsertAnomalyAsync(long tenantId, long companyId, long projectId, AnomalyFinding f, string evidenceJson, DateTime now);
    Task<int> ClearMissingAsync(long projectId, IReadOnlyCollection<string> fingerprints, DateTime now);
    Task<PagedResult<CostAnomalyDto>> ListAnomaliesAsync(long projectId, AnomalyQuery q);
    Task<CostAnomalyDto?> AnomalyAsync(long tenantId, long id);
    Task<AnomalyHead?> AnomalyHeadAsync(long tenantId, long companyId, long id);
    Task<bool> DecideAnomalyAsync(long id, string from, string to, string? note, long userId, byte[]? rowVersion);
    Task<IReadOnlyList<ProjectRef>> ActiveProjectsAsync();
}

/// <summary>
/// Cost Intelligence – the profit protection engine. Reads the single sources that already exist (project ledger, budget versions, cost forecasts,
/// revenue contracts, verified progress) and never posts cost itself, so nothing can be counted twice. Anomalies come from explicit rules with
/// evidence and a confidence; AI agents only explain them and propose actions.
/// </summary>
public sealed class CostIntelligenceService(ICostIntelligenceRepository repo, ICostControlRepository budgets, ICurrentUser me, IAuthorizationService authz,
    IDbSession db, IAuditService audit, IClock clock, IBusinessEvents events, SystemActor system)
{
    public const decimal PriceThreshold = 0.15m, NormThreshold = 0.10m, AheadThresholdPts = 15m, MinWbsCoverage = 0.90m;
    public const int MinPriceSamples = 3;

    private async Task<CiProject> ProjectAsync(long projectId, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var p = await repo.ProjectAsync(me.TenantId, me.CompanyId, projectId) ?? throw new NotFoundException("Dự án", projectId);
        await authz.EnsureProjectAccessAsync(projectId, permission);
        return p;
    }

    public async Task<CostIntelligenceDto> GetAsync(long projectId)
    {
        var p = await ProjectAsync(projectId, Permissions.Finance.ProfitView);
        return await BuildAsync(p, withTrend: true);
    }

    public async Task<IReadOnlyList<ProfitSnapshotDto>> SnapshotsAsync(long projectId)
    {
        await ProjectAsync(projectId, Permissions.Finance.ProfitView);
        return await repo.SnapshotsAsync(projectId, 104);
    }

    // ---- computation -------------------------------------------------------------------------------------------------------------

    /// <summary>Builds the profit picture without permission checks – callers authorise first (or run as the scheduled system job).</summary>
    internal async Task<CostIntelligenceDto> BuildAsync(CiProject p, bool withTrend)
    {
        var report = await budgets.ReportAsync(me.TenantId, p.Id);
        var contracts = await repo.RevenueContractsAsync(p.Id);
        var versions = await repo.BudgetVersionsAsync(p.Id);
        var wbs = await repo.WbsBudgetAsync(p.Id);
        var verified = await repo.VerifiedProgressCountAsync(p.Id);
        var counts = await repo.AnomalyCountsAsync(p.Id);

        var lines = report.Lines.Select(l => new CostLine(l.CostCodeId, l.CostCode, l.CostName, l.Budget, l.Committed, l.Incurred, l.Settled,
            l.EstimateToComplete, l.ForecastDate, l.EstimateAtCompletion, l.Variance,
            l.EstimateToComplete is null ? "MAX_COMMITTED_INCURRED" : "INCURRED_PLUS_ETC")).ToList();
        var warnings = new List<string>();
        var noForecast = lines.Where(l => l.EacMethod == "MAX_COMMITTED_INCURRED" && l.Budget > Math.Max(l.Committed, l.Incurred) && p.ProgressPercent < 100).ToList();
        if (noForecast.Count > 0)
            warnings.Add($"{noForecast.Count} mã chi phí chưa có dự báo chi phí còn lại (ETC) trong khi cam kết còn thấp hơn ngân sách – EAC của các mã này " +
                         $"đang lấy max(cam kết, phát sinh) nên có thể thấp hơn thực tế: {string.Join(", ", noForecast.Take(5).Select(l => l.CostCode))}.");
        var unallocated = lines.Where(l => l.CostCodeId is null).Sum(l => Math.Max(l.Committed, l.Incurred));
        if (unallocated > 0) warnings.Add($"{Money(unallocated)} chi phí chưa gắn mã chi phí – không so được với ngân sách.");

        decimal? revenue; string source;
        if (contracts.Count > 0) { revenue = contracts.Sum(c => c.CurrentValue); source = "CONTRACT"; }
        else if (p.ContractValue is > 0) { revenue = p.ContractValue; source = "PROJECT"; warnings.Add("Chưa có hợp đồng doanh thu hiệu lực – doanh thu lấy theo giá trị hợp đồng khai báo trên dự án."); }
        else { revenue = null; source = "NONE"; warnings.Add("Chưa có doanh thu (hợp đồng chủ đầu tư) – không tính được lợi nhuận dự kiến."); }

        var eac = report.EstimateAtCompletion;
        decimal? profit = revenue is { } r ? r - eac : null;
        decimal? margin = revenue is > 0 && profit is { } pr ? Math.Round(pr / revenue.Value * 100m, 2) : null;
        decimal? budgetedMargin = revenue is > 0 && report.Budget > 0 ? Math.Round((revenue.Value - report.Budget) / revenue.Value * 100m, 2) : null;

        var ev = EarnedValue(report.Budget, report.Incurred, wbs, verified, clock.Today);
        var trend = withTrend ? await repo.SnapshotsAsync(p.Id, 26) : [];
        return new CostIntelligenceDto(p.Id, p.ProjectCode, p.ProjectName, p.CurrencyCode, clock.UtcNow, revenue, source, contracts,
            report.RevenueIncurred, report.RevenueSettled, versions.OriginalAmount, versions.OriginalVersion, report.Budget, versions.CurrentVersion,
            report.Committed, report.Incurred, report.Settled, unallocated, eac, Math.Max(eac - report.Incurred, 0), warnings,
            profit, margin, budgetedMargin, p.ProgressPercent, ev, lines, trend, counts.Open, counts.High);
    }

    /// <summary>
    /// EV = Σ(budget of a WBS item × its verified % complete); PV = Σ(budget × planned % at today, linear between planned start and finish); AC = incurred
    /// cost. Reported only with an approved budget whose lines are ≥ 90 % mapped to WBS items with planned dates, and at least one verified progress entry.
    /// </summary>
    public static EarnedValueResult EarnedValue(decimal bac, decimal actualCost, IReadOnlyList<WbsBudgetRow> wbs, int verifiedEntries, DateOnly today)
    {
        var missing = new List<string>();
        if (bac <= 0) missing.Add("Chưa có ngân sách được duyệt (BAC).");
        var mapped = wbs.Where(w => w.WbsItemId is not null).ToList();
        var mappedAmount = mapped.Sum(w => w.Amount);
        decimal? coverage = bac > 0 ? Math.Round(mappedAmount / bac * 100m, 1) : null;
        if (bac > 0 && mappedAmount < bac * MinWbsCoverage)
            missing.Add($"Chỉ {coverage:0.#}% ngân sách gắn hạng mục WBS (cần ≥ {MinWbsCoverage * 100:0}%).");
        var undated = mapped.Where(w => w.PlannedStart is null || w.PlannedEnd is null).Sum(w => w.Amount);
        if (mappedAmount > 0 && undated > mappedAmount * 0.10m) missing.Add("Hạng mục WBS có ngân sách nhưng thiếu ngày bắt đầu/kết thúc kế hoạch.");
        if (verifiedEntries == 0) missing.Add("Chưa có khối lượng/tiến độ nào được xác nhận.");
        if (missing.Count > 0) return new EarnedValueResult(false, missing, bac > 0 ? bac : null, coverage, null, null, actualCost, null, null, null, null, null);

        decimal evv = 0, pv = 0;
        foreach (var w in mapped)
        {
            evv += w.Amount * (w.ProgressPercent ?? 0) / 100m;
            if (w.PlannedStart is { } s && w.PlannedEnd is { } e)
            {
                var planned = today <= s ? 0m : today >= e ? 1m : (decimal)(today.DayNumber - s.DayNumber) / Math.Max(e.DayNumber - s.DayNumber, 1);
                pv += w.Amount * planned;
            }
        }
        evv = Math.Round(evv, 0); pv = Math.Round(pv, 0);
        decimal? cpi = actualCost > 0 ? Math.Round(evv / actualCost, 3) : null;
        decimal? spi = pv > 0 ? Math.Round(evv / pv, 3) : null;
        var notes = new List<string>();
        if (cpi is null) notes.Add("Chưa có chi phí thực tế – chưa tính CPI.");
        if (spi is null) notes.Add("Chưa đến thời điểm kế hoạch của hạng mục nào – chưa tính SPI.");
        return new EarnedValueResult(true, notes, bac, coverage, evv, pv, actualCost, evv - actualCost, evv - pv, cpi, spi,
            cpi is > 0 ? Math.Round(bac / cpi.Value, 0) : null);
    }

    private static string Money(decimal v) => v.ToString("N0", CultureInfo.GetCultureInfo("vi-VN"));

    // ---- snapshots ---------------------------------------------------------------------------------------------------------------

    public async Task<ProfitSnapshotDto> SnapshotAsync(long projectId)
    {
        var p = await ProjectAsync(projectId, Permissions.Finance.AnomalyManage);
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Finance.ProfitView);
        return await TakeSnapshotAsync(p, "MANUAL", me.UserId);
    }

    private async Task<ProfitSnapshotDto> TakeSnapshotAsync(CiProject p, string source, long? userId)
    {
        var d = await BuildAsync(p, withTrend: false);
        await db.InTransactionAsync(async () =>
        {
            await repo.UpsertSnapshotAsync(me.TenantId, p.CompanyId, p.Id, clock.Today, source, d, userId);
            await audit.WriteAsync("SNAPSHOT", "fin.ProfitSnapshot", p.Id, null, new { source, d.RevenueAtCompletion, d.EstimateAtCompletion, d.ProjectedProfit, d.MarginPct });
        });
        return (await repo.SnapshotsAsync(p.Id, 1))[0];
    }

    // ---- anomalies ---------------------------------------------------------------------------------------------------------------

    public async Task<PagedResult<CostAnomalyDto>> AnomaliesAsync(long projectId, AnomalyQuery q)
    {
        await ProjectAsync(projectId, Permissions.Finance.ProfitView);
        return await repo.ListAnomaliesAsync(projectId, q);
    }

    public async Task<AnomalyScanResult> ScanAsync(long projectId)
    {
        var p = await ProjectAsync(projectId, Permissions.Finance.AnomalyManage);
        return await RunScanAsync(p);
    }

    public async Task<CostAnomalyDto> DecideAsync(long id, AnomalyDecisionInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Finance.AnomalyManage);
        var h = await repo.AnomalyHeadAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Cảnh báo chi phí", id);
        await authz.EnsureProjectAccessAsync(h.ProjectId, Permissions.Finance.AnomalyManage);
        if (input.Status is not ("ACKNOWLEDGED" or "RESOLVED" or "DISMISSED")) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        var allowed = (h.Status, input.Status) is ("OPEN", _) or ("ACKNOWLEDGED", "RESOLVED") or ("ACKNOWLEDGED", "DISMISSED");
        if (!allowed) throw new BusinessRuleException("INVALID_TRANSITION", "Không chuyển được cảnh báo sang trạng thái này.");
        var note = input.Status == "ACKNOWLEDGED" ? AdminService.Optional(input.Note, "note", 1000) : AdminService.Required(input.Note, "note", 1000);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.DecideAnomalyAsync(id, h.Status, input.Status, note, me.UserId,
                    string.IsNullOrWhiteSpace(input.RowVersion) ? null : Convert.FromBase64String(input.RowVersion)))
                throw new ConflictException("Cảnh báo vừa được cập nhật. Tải lại rồi thử lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("DECIDE", "fin.CostAnomaly", id, new { h.Status }, new { input.Status, note });
        });
        return (await repo.AnomalyAsync(me.TenantId, id))!;
    }

    /// <summary>Scheduled run for one project (system actor): profit snapshot once a day and an anomaly scan.</summary>
    public async Task RunScheduledAsync(ProjectRef r)
    {
        // only the anonymous system actor of a background scope may run without a user's permissions – never an API caller or an agent identity
        if (!system.Active || system.UserId != 0 || system.TenantId != r.TenantId) throw new ForbiddenException("Chỉ tác vụ nền của hệ thống được chạy quét định kỳ.");
        var p = await repo.ProjectAsync(r.TenantId, r.CompanyId, r.ProjectId);
        if (p is null) return;
        if ((await repo.SnapshotsAsync(p.Id, 1)) is not [{ } last] || last.SnapshotDate < clock.Today) await TakeSnapshotAsync(p, "SCHEDULED", null);
        await RunScanAsync(p);
    }

    public Task<IReadOnlyList<ProjectRef>> ActiveProjectsAsync() =>
        system.Active && system.UserId == 0 ? repo.ActiveProjectsAsync() : throw new ForbiddenException("Chỉ tác vụ nền của hệ thống được liệt kê dự án toàn hệ thống.");

    private async Task<AnomalyScanResult> RunScanAsync(CiProject p)
    {
        var now = clock.UtcNow;
        var findings = new List<AnomalyFinding>();
        var report = await budgets.ReportAsync(me.TenantId, p.Id);
        findings.AddRange(await PriceRuleAsync(p));
        findings.AddRange(DuplicateInvoiceRule(await repo.PostedInvoicesAsync(p.Id)));
        findings.AddRange(OverBudgetRule(p, report));
        findings.AddRange(UnallocatedRule(p, await repo.UnallocatedEntriesAsync(me.TenantId, p.Id)));
        findings.AddRange(NormRule(p, await repo.MaterialUsageAsync(p.Id)));
        findings.AddRange(AheadOfProgressRule(p, report, await repo.VerifiedProgressCountAsync(p.Id)));
        findings.AddRange(PayableRule(await repo.CostContractPayablesAsync(p.Id)));

        int created = 0, reopened = 0, cleared = 0;
        var newOnes = new List<(long Id, AnomalyFinding F)>();
        await db.InTransactionAsync(async () =>
        {
            foreach (var f in findings)
            {
                var (id, isNew, isReopened) = await repo.UpsertAnomalyAsync(me.TenantId, p.CompanyId, p.Id, f, JsonSerializer.Serialize(f.Evidence, AiOs.ToolJson.Options), now);
                if (isNew) { created++; newOnes.Add((id, f)); }
                if (isReopened) { reopened++; newOnes.Add((id, f)); }
            }
            cleared = await repo.ClearMissingAsync(p.Id, findings.Select(f => f.Fingerprint).ToList(), now);
            foreach (var (id, f) in newOnes)
                await events.PublishAsync(AiOs.BusinessEventTypes.CostAnomalyDetected, "fin.CostAnomaly", id,
                    new { anomalyId = id, projectId = p.Id, projectCode = p.ProjectCode, f.RuleCode, f.Severity, f.Title, f.AmountAtRisk, f.DeviationPct },
                    p.Id, $"Cost.AnomalyDetected:{id}:{now:yyyyMMddHHmm}");
            await audit.WriteAsync("SCAN", "fin.CostAnomaly", p.Id, null, new { found = findings.Count, created, reopened, cleared });
        });
        return new AnomalyScanResult(p.Id, now, findings.Count, created, reopened, cleared,
            ["PRICE_ABOVE_HISTORY", "DUPLICATE_INVOICE", "OVER_BUDGET", "UNALLOCATED_COST", "MATERIAL_OVER_NORM", "COST_AHEAD_OF_PROGRESS", "PAYABLE_EXCEEDS_CONTRACT"]);
    }

    // ---- rules (pure functions over rows read from the source modules) ----------------------------------------------------------------

    private async Task<IReadOnlyList<AnomalyFinding>> PriceRuleAsync(CiProject p)
    {
        var lines = await repo.RecentPoLinesAsync(p.Id, clock.Today.AddDays(-180));
        if (lines.Count == 0) return [];
        var refs = await repo.PriceReferencesAsync(me.TenantId, lines.Select(l => l.MaterialId).Distinct().ToList(), clock.Today.AddDays(-545));
        return PriceRule(lines, refs);
    }

    /// <summary>A PO price more than 15 % above the median of at least 3 earlier prices of the same material, unit and currency (last 12 months).</summary>
    public static IReadOnlyList<AnomalyFinding> PriceRule(IReadOnlyList<PoPriceRow> lines, IReadOnlyList<PriceRefRow> refs)
    {
        var result = new List<AnomalyFinding>();
        foreach (var l in lines)
        {
            var sample = refs.Where(r => r.MaterialId == l.MaterialId && r.UomId == l.UomId && r.CurrencyId == l.CurrencyId && r.PoLineId != l.PoLineId
                                         && r.PriceDate <= l.OrderDate && r.PriceDate >= l.OrderDate.AddDays(-365) && r.UnitPrice > 0)
                .Select(r => r.UnitPrice).OrderBy(x => x).ToList();
            if (sample.Count < MinPriceSamples) continue;
            var median = sample.Count % 2 == 1 ? sample[sample.Count / 2] : (sample[sample.Count / 2 - 1] + sample[sample.Count / 2]) / 2m;
            if (median <= 0 || l.UnitPrice <= median * (1 + PriceThreshold)) continue;
            var dev = Math.Round((l.UnitPrice - median) / median * 100m, 1);
            var atRisk = Math.Round((l.UnitPrice - median) * l.Quantity, 0);
            var confidence = sample.Count >= 10 ? 0.9m : sample.Count >= 5 ? 0.75m : 0.6m;
            result.Add(new AnomalyFinding("PRICE_ABOVE_HISTORY", dev >= 30 ? "HIGH" : "MEDIUM", confidence,
                $"Giá {l.MaterialCode} trên {l.PoNo} cao hơn lịch sử {dev:0.#}%",
                $"Đơn giá {Money(l.UnitPrice)} so với trung vị {Money(median)} của {sample.Count} giá cùng vật tư, đơn vị, tiền tệ trong 12 tháng trước ngày đặt hàng " +
                $"({l.OrderDate:dd/MM/yyyy}). Chênh lệch × số lượng {l.Quantity:0.###} ≈ {Money(atRisk)}.",
                "Đối chiếu báo giá đã chọn và điều kiện giao hàng; nếu không có lý do (khối lượng nhỏ, giao gấp, quy cách khác) thì đàm phán lại hoặc mời thêm nhà cung cấp.",
                l.UnitPrice, median, dev, atRisk, "pur.PurchaseOrderLine", l.PoLineId, l.PoNo,
                new { l.PoId, l.PoNo, l.MaterialId, l.MaterialCode, l.MaterialName, l.Quantity, l.UnitPrice, median, samples = sample.Count, supplier = l.SupplierName },
                $"PRICE:{l.PoLineId}"));
        }
        return result;
    }

    /// <summary>Two posted supplier invoices of the same partner with the same total within 7 days.</summary>
    public static IReadOnlyList<AnomalyFinding> DuplicateInvoiceRule(IReadOnlyList<InvoiceRow> invoices)
    {
        var result = new List<AnomalyFinding>();
        var ordered = invoices.OrderBy(i => i.Id).ToList();
        for (var a = 0; a < ordered.Count; a++)
            for (var b = a + 1; b < ordered.Count; b++)
            {
                var x = ordered[a]; var y = ordered[b];
                if (x.PartnerId != y.PartnerId || x.TotalAmount != y.TotalAmount || x.TotalAmount <= 0) continue;
                if (Math.Abs(x.InvoiceDate.DayNumber - y.InvoiceDate.DayNumber) > 7) continue;
                result.Add(new AnomalyFinding("DUPLICATE_INVOICE", "HIGH", 0.7m,
                    $"Có thể trùng hóa đơn {y.PartnerName}: {x.InvoiceNo} và {y.InvoiceNo}",
                    $"Hai hóa đơn đã ghi sổ của cùng nhà cung cấp, cùng tổng tiền {Money(x.TotalAmount)}, ngày {x.InvoiceDate:dd/MM/yyyy} và {y.InvoiceDate:dd/MM/yyyy}.",
                    "Đối chiếu số hóa đơn, ký hiệu, nội dung và phiếu nhập; nếu là một nghiệp vụ ghi hai lần thì hủy hóa đơn ghi sau trước khi lập kế hoạch chi.",
                    y.TotalAmount, null, null, y.TotalAmount, "fin.ApInvoice", y.Id, y.InvoiceNo,
                    new { first = new { x.Id, x.InvoiceNo, x.InvoiceSeries, x.InvoiceDate }, second = new { y.Id, y.InvoiceNo, y.InvoiceSeries, y.InvoiceDate }, x.TotalAmount },
                    $"DUP:{x.Id}:{y.Id}"));
            }
        return result;
    }

    /// <summary>Committed or incurred cost of a cost code above its current budget (or cost on a code that has no budget line).</summary>
    public static IReadOnlyList<AnomalyFinding> OverBudgetRule(CiProject p, CostReport report)
    {
        if (report.BudgetId is null) return [];
        var result = new List<AnomalyFinding>();
        foreach (var l in report.Lines.Where(l => l.CostCodeId is not null))
        {
            var spent = Math.Max(l.Committed, l.Incurred);
            if (spent <= l.Budget || spent <= 0) continue;
            var over = spent - l.Budget;
            decimal? dev = l.Budget > 0 ? Math.Round(over / l.Budget * 100m, 1) : null;
            result.Add(new AnomalyFinding("OVER_BUDGET", dev is null or >= 10 ? "HIGH" : "MEDIUM", 1m,
                l.Budget > 0 ? $"{l.CostCode} vượt ngân sách {dev:0.#}%" : $"{l.CostCode} phát sinh chi phí ngoài ngân sách",
                $"{(l.Committed >= l.Incurred ? "Cam kết" : "Phát sinh")} {Money(spent)} so với ngân sách {Money(l.Budget)} của mã {l.CostCode} – {l.CostName} " +
                $"(ngân sách hiện hành {report.BudgetNo}).",
                "Kiểm tra khối lượng và đơn giá các chứng từ của mã chi phí; nếu là phát sinh hợp lệ thì lập phiên bản ngân sách điều chỉnh hoặc xem xét claim với chủ đầu tư.",
                spent, l.Budget, dev, over, "fin.Budget", report.BudgetId, $"{p.ProjectCode}/{l.CostCode}",
                new { l.CostCodeId, l.CostCode, l.Budget, l.Committed, l.Incurred, report.BudgetNo }, $"OVER:{p.Id}:{l.CostCodeId}"));
        }
        return result;
    }

    public static IReadOnlyList<AnomalyFinding> UnallocatedRule(CiProject p, IReadOnlyList<LedgerEntryRow> entries)
    {
        var incurred = entries.Where(e => e.Stage == "INCURRED").Sum(e => e.Amount);
        var committed = entries.Where(e => e.Stage == "COMMITTED").Sum(e => e.Amount);
        var amount = Math.Max(incurred, committed);
        if (amount <= 0) return [];
        return
        [
            new AnomalyFinding("UNALLOCATED_COST", amount >= 100_000_000 ? "HIGH" : "MEDIUM", 1m, $"{Money(amount)} chi phí chưa gắn mã chi phí",
                $"{entries.Count} bút toán sổ chi phí dự án không có mã chi phí (cam kết {Money(committed)}, phát sinh {Money(incurred)}) nên không so được với ngân sách.",
                "Bổ sung mã chi phí trên dòng PO/phiếu xuất/hóa đơn gốc để các báo cáo ngân sách và lợi nhuận phản ánh đúng.",
                amount, 0, null, amount, "fin.ProjectLedger", null, p.ProjectCode,
                new { entries = entries.OrderByDescending(e => e.Amount).Take(20).Select(e => new { e.Id, e.Stage, e.SourceType, e.SourceId, e.EntryDate, e.Amount }) },
                $"UNALLOC:{p.Id}"),
        ];
    }

    /// <summary>Material issued to the project above the quantity of the approved estimate (+10 %).</summary>
    public static IReadOnlyList<AnomalyFinding> NormRule(CiProject p, IReadOnlyList<MaterialUsageRow> usage)
    {
        var result = new List<AnomalyFinding>();
        foreach (var u in usage.Where(u => u.PlannedQuantity > 0))
        {
            if (u.IssuedQuantity <= u.PlannedQuantity * (1 + NormThreshold)) continue;
            var dev = Math.Round((u.IssuedQuantity - u.PlannedQuantity) / u.PlannedQuantity * 100m, 1);
            result.Add(new AnomalyFinding("MATERIAL_OVER_NORM", dev >= 25 ? "HIGH" : "MEDIUM", 0.8m, $"{u.MaterialCode} xuất dùng vượt định mức dự toán {dev:0.#}%",
                $"Đã xuất cho dự án {u.IssuedQuantity:0.###} {u.UomCode} {u.MaterialName}, dự toán được duyệt là {u.PlannedQuantity:0.###} {u.UomCode} cho toàn bộ công trình.",
                "Kiểm tra hao hụt, xuất nhầm công trình, khối lượng phát sinh chưa được duyệt; đối chiếu phiếu trả lại kho.",
                u.IssuedQuantity, u.PlannedQuantity, dev, null, "mat.Material", u.MaterialId, u.MaterialCode,
                new { u.MaterialId, u.MaterialCode, u.PlannedQuantity, u.IssuedQuantity, u.UomCode }, $"NORM:{p.Id}:{u.MaterialId}"));
        }
        return result;
    }

    /// <summary>Incurred cost as a share of budget running more than 15 points ahead of verified physical progress.</summary>
    public static IReadOnlyList<AnomalyFinding> AheadOfProgressRule(CiProject p, CostReport report, int verifiedEntries)
    {
        if (report.Budget <= 0 || verifiedEntries == 0) return [];
        var spentPct = Math.Round(report.Incurred / report.Budget * 100m, 1);
        var gap = spentPct - p.ProgressPercent;
        if (gap <= AheadThresholdPts) return [];
        return
        [
            new AnomalyFinding("COST_AHEAD_OF_PROGRESS", gap >= 25 ? "HIGH" : "MEDIUM", 0.6m, $"Chi phí phát sinh đi trước tiến độ {gap:0.#} điểm %",
                $"Chi phí phát sinh bằng {spentPct:0.#}% ngân sách trong khi tiến độ đã xác nhận là {p.ProgressPercent:0.##}%. " +
                "Độ tin cậy trung bình vì ngân sách chưa phân bổ theo trọng số tiến độ.",
                "Rà soát các khoản chi lớn gần đây, vật tư tồn tại công trường và khối lượng đã làm nhưng chưa xác nhận tiến độ.",
                spentPct, p.ProgressPercent, gap, null, "prj.Project", p.Id, p.ProjectCode,
                new { report.Incurred, report.Budget, spentPct, progress = p.ProgressPercent }, $"AHEAD:{p.Id}"),
        ];
    }

    /// <summary>Payables recorded against a cost contract above its current value including VAT (0.5 % tolerance for rounding).</summary>
    public static IReadOnlyList<AnomalyFinding> PayableRule(IReadOnlyList<ContractPayableRow> rows)
    {
        var result = new List<AnomalyFinding>();
        foreach (var c in rows)
        {
            var ceiling = Math.Round(c.CurrentValue * (1 + c.VatRate / 100m), 0);
            if (ceiling <= 0 || c.Payables <= ceiling * 1.005m) continue;
            var over = c.Payables - ceiling;
            result.Add(new AnomalyFinding("PAYABLE_EXCEEDS_CONTRACT", "HIGH", 0.8m, $"Công nợ của {c.ContractNo} vượt giá trị hợp đồng",
                $"{c.PayableCount} khoản phải trả tổng {Money(c.Payables)} so với giá trị hợp đồng hiện hành gồm VAT {Money(ceiling)} ({c.PartnerName}).",
                "Kiểm tra phụ lục/phát sinh chưa cập nhật vào hợp đồng, hồ sơ thanh toán ghi trùng hoặc tạm ứng chưa thu hồi trước khi chi tiếp.",
                c.Payables, ceiling, Math.Round(over / ceiling * 100m, 1), over, "ctr.Contract", c.ContractId, c.ContractNo,
                new { c.ContractId, c.ContractNo, c.CurrentValue, c.VatRate, c.Payables, c.PayableCount }, $"PAYOVER:{c.ContractId}"));
        }
        return result;
    }
}
