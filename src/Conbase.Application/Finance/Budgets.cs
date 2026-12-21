using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Purchasing;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

public sealed record BudgetListItem(long Id, string BudgetNo, int VersionNo, string BudgetType, decimal TotalAmount, bool IsCurrent, string Status,
    DateTime? ApprovedAt, DateTime CreatedAt, string? CreatedByName);
/// <summary><c>Periods</c> (V064): the line's planned amount per month ("yyyy-MM"); the months add up to at most the line amount (the rest is not phased).</summary>
public sealed record BudgetLineDto(long Id, long CostCodeId, string CostCode, string CostName, long? WbsItemId, string? WbsName, string? Description, decimal Amount)
{
    public string? WbsCode { get; init; }
    public IReadOnlyList<BudgetPeriodInput> Periods { get; init; } = [];
}
public sealed record BudgetPeriodInput(string Month, decimal Amount);
public sealed record BudgetDetail(long Id, long ProjectId, string ProjectCode, string ProjectName, string BudgetNo, int VersionNo, string BudgetType,
    decimal TotalAmount, bool IsCurrent, long? WorkflowInstanceId, DateTime? ApprovedAt, string Status, string RowVersion, DateTime CreatedAt, long? CreatedBy,
    IReadOnlyList<BudgetLineDto> Lines, long? EstimateId = null, string? EstimateNo = null)
{
    /// <summary>W2 (read only): version / status of the source estimate; <c>EstimateSuperseded</c> – a newer version of its scope is approved
    /// (<c>EstimateNewestVersionNo</c>). The budget keeps its link and amounts; the page warns.</summary>
    public int? EstimateVersionNo { get; init; }
    public string? EstimateStatus { get; init; }
    public bool EstimateSuperseded { get; init; }
    public int? EstimateNewestVersionNo { get; init; }
}
public sealed record BudgetLineInput(long CostCodeId, long? WbsItemId, string? Description, decimal Amount, IReadOnlyList<BudgetPeriodInput>? Periods = null);
public sealed record BudgetInput(IReadOnlyList<BudgetLineInput> Lines, string? RowVersion = null);
public sealed record BudgetRow(long Id, long TenantId, long CompanyId, long ProjectId, string BudgetNo, int VersionNo, decimal TotalAmount, bool IsCurrent,
    string Status, long? CreatedBy);

public sealed record CostReportLine(long? CostCodeId, string CostCode, string CostName, decimal Budget, decimal Committed, decimal Incurred, decimal Settled,
    decimal? EstimateToComplete, DateOnly? ForecastDate, decimal EstimateAtCompletion, decimal Variance);
public sealed record CostReport(long ProjectId, string CurrencyCode, long? BudgetId, string? BudgetNo, decimal Budget, decimal Committed, decimal Incurred,
    decimal Settled, decimal EstimateAtCompletion, decimal Variance, decimal RevenueCommitted, decimal RevenueIncurred, decimal RevenueSettled,
    IReadOnlyList<CostReportLine> Lines);
/// <summary>
/// V065: <c>WbsItemId</c> null = the cost code as a whole (as before). <c>Method</c> MANUAL (default): the estimate to complete is typed; REMAINING_QTY:
/// remaining quantity × unit cost (the typed estimate is ignored).
/// </summary>
public sealed record ForecastInput(long CostCodeId, decimal EstimateToComplete, string? Note, long? WbsItemId = null, string? Method = null,
    decimal? RemainingQuantity = null, decimal? UnitCost = null);
public sealed record ForecastDto(long Id, long CostCodeId, string CostCode, string CostName, DateOnly ForecastDate, decimal EstimateToComplete, string? Note,
    DateTime CreatedAt, string? CreatedByName, long? WbsItemId = null, string? WbsCode = null, string? WbsName = null, string Method = "MANUAL",
    decimal? RemainingQuantity = null, decimal? UnitCost = null);
/// <summary>
/// H-03: <c>ElementCostCodes</c> – the cost code of each cost element of the items priced by unit price analysis (required for the elements the estimate
/// has, unless the item's own cost code is of that element); <c>IndirectLines</c> – cost summary lines of the estimate (e.g. "C" chi phí chung) taken
/// in as budget lines without WBS on the given cost code.
/// </summary>
public sealed record BudgetFromEstimateInput(long EstimateId, long? DefaultCostCodeId, string? RowVersion, BudgetElementCostCodes? ElementCostCodes = null,
    IReadOnlyList<BudgetIndirectLineInput>? IndirectLines = null);
/// <summary>Cost code per cost element (vật liệu / nhân công / máy thi công / khác) of analysed estimate items.</summary>
public sealed record BudgetElementCostCodes(long? Material = null, long? Labor = null, long? Equipment = null, long? Other = null);
/// <summary>
/// D4-01: an overhead line of the estimate summary taken into the budget. <c>WbsItemId</c> – put on that WBS item of the budget's project;
/// <c>Allocation</c> "DIRECT_COST" – spread over the WBS items of the estimate in proportion to their direct cost. Neither (default) – the project
/// as a whole, as before. Both together are refused.
/// </summary>
public sealed record BudgetIndirectLineInput(string LineCode, long CostCodeId, long? WbsItemId = null, string? Allocation = null);
/// <summary>A cost summary line of an estimate (est.EstimateCostLine).</summary>
public sealed record EstimateSummaryLine(string LineCode, string LineName, decimal Amount);
public sealed record BudgetEstimateOption(long Id, string EstimateNo, string EstimateType, int VersionNo, decimal DirectCost, DateTime? ApprovedAt);
/// <summary>
/// Direct cost of an estimate by (cost code, WBS item, cost element). <c>Analysed</c>: the element split comes from unit price analysis (the item's cost
/// code was not chosen per element); <c>CostCodeElement</c>: the element of <c>CostCodeId</c>. Estimates without cost lines: element null, not analysed.
/// </summary>
public sealed record EstimateCostRow(long? CostCodeId, long? WbsItemId, decimal Amount, string? CostElement = null, bool Analysed = false,
    string? CostCodeElement = null);
public sealed record EstimateRef(long Id, string EstimateNo, long? ProjectId, string Status);
public sealed record CodeRef(long Id, string Code, string Name, bool IsActive);
public sealed record BudgetImportError(int Row, string Message);
/// <summary>Excel check / import of a draft budget: <c>Applied</c> false = checked only (or refused for errors) – nothing written.</summary>
public sealed record BudgetImportResult(bool Applied, int Lines, decimal Total, int PhasedLines, IReadOnlyList<BudgetImportError> Errors, BudgetDetail? Budget);
public sealed record LaborImportInput(long FiscalPeriodId, string HrOnlineBatchRef, int EmployeeCount, decimal Amount)
{
    /// <summary>
    /// M-04: the user confirms that this labour cost is not the salary already charged to the project by salary payment vouchers of the same period
    /// (<see cref="LaborCostGuard"/>); without it an overlapping import is refused (LABOR_COST_OVERLAP). HrOnline pulls never confirm.
    /// </summary>
    public bool ConfirmSalaryOverlap { get; init; }

    /// <summary>
    /// W2-02: optional split of the batch by WBS item / cost code of the project (lines add up to <c>Amount</c>). Without lines the batch posts as one
    /// entry with neither, shown as "not allocated" (as before); HrOnline pulls never send lines.
    /// </summary>
    public IReadOnlyList<LaborImportLineInput>? Lines { get; init; }
}
public sealed record LaborImportLineInput(long? WbsItemId, long? CostCodeId, decimal Amount);
public sealed record LaborImportDto(long Id, long FiscalPeriodId, string PeriodCode, string HrOnlineBatchRef, int EmployeeCount, decimal Amount,
    DateTime ImportedAt, string? ImportedByName)
{
    /// <summary>W2-02: the ledger entries of the batch (one per line) with their WBS item / cost code (null = not allocated).</summary>
    public IReadOnlyList<LaborImportLineDto> Lines { get; init; } = [];
}
public sealed record LaborImportLineDto(long LaborImportId, long SourceLineId, long? WbsItemId, string? WbsCode, string? WbsName, long? CostCodeId,
    string? CostCode, string? CostName, decimal Amount);

/// <summary>
/// W2-02 (D7): labour reconciliation of a fiscal period – person-days of the site diaries (sum of the manpower lines, confirmed diaries apart from the
/// others) against the labour batches posted for the period. Read only: no unit rate is derived.
/// </summary>
public sealed record LaborReconciliationRow(long FiscalPeriodId, string PeriodCode, DateOnly StartDate, DateOnly EndDate, int ConfirmedDiaryDays,
    int ConfirmedPersonDays, int UnconfirmedDiaryDays, int UnconfirmedPersonDays, int LaborBatches, int LaborEmployeeCount, decimal LaborAmount)
{
    /// <summary>BOTH, DIARY_ONLY (person-days without labour cost), LABOR_ONLY (labour cost without any diary person-days) or NONE.</summary>
    public string Coverage => (ConfirmedPersonDays + UnconfirmedPersonDays > 0, LaborBatches > 0) switch
    {
        (true, true) => "BOTH", (true, false) => "DIARY_ONLY", (false, true) => "LABOR_ONLY", _ => "NONE",
    };
}

public interface IBudgetRepository
{
    Task<IReadOnlyList<BudgetListItem>> ListAsync(long tenantId, long projectId);
    Task<BudgetRow?> RowAsync(long tenantId, long id, bool forUpdate = false);
    Task<BudgetDetail?> GetAsync(long tenantId, long id);
    Task<BudgetRow?> CurrentAsync(long projectId);
    Task<bool> HasOpenDraftAsync(long projectId);
    Task<int> NextVersionAsync(long projectId);
    Task<long> InsertAsync(long tenantId, long companyId, long projectId, string no, int version, string type, long userId);
    Task<bool> TouchAsync(long id, byte[] rowVersion, long userId);
    Task ReplaceLinesAsync(long tenantId, long budgetId, IReadOnlyList<BudgetLineInput> lines, long userId);
    Task<IReadOnlyList<BudgetLineInput>> LinesAsync(long budgetId);
    Task<bool> CostCodeUsableAsync(long tenantId, long companyId, long costCodeId);
    Task<bool> WbsItemExistsAsync(long projectId, long wbsItemId);
    Task SetStatusAsync(long id, string status, long userId);
    Task SetWorkflowAsync(long id, long instanceId, long userId);
    /// <summary>Makes the budget the project's current one: the previous current budget is SUPERSEDED and prj.Project.BudgetAmount follows.</summary>
    Task MakeCurrentAsync(long projectId, long budgetId, decimal total, long userId);

    Task SetEstimateAsync(long budgetId, long? estimateId, long userId);
    Task<int> ProjectDecimalsAsync(long tenantId, long projectId);
    Task<IReadOnlyList<BudgetEstimateOption>> ApprovedEstimatesAsync(long tenantId, long projectId);
    Task<EstimateRef?> EstimateAsync(long tenantId, long estimateId);
    /// <summary>
    /// Direct cost of an estimate by (cost code, WBS item): its cost lines (code of the line, else of its BOQ item) when it has any, otherwise the items of its
    /// BOQ (sections excluded) – the same base as the estimate's direct cost.
    /// </summary>
    Task<IReadOnlyList<EstimateCostRow>> EstimateCostAsync(long estimateId);
    /// <summary>H-03: the cost summary lines of an estimate (est.EstimateCostLine).</summary>
    Task<IReadOnlyList<EstimateSummaryLine>> EstimateSummaryLinesAsync(long estimateId);
    /// <summary>H-03: the cost element of an active cost code of the tenant; null when the code is not usable.</summary>
    Task<string?> CostCodeElementAsync(long tenantId, long costCodeId);
    Task<IReadOnlyList<CodeRef>> CostCodeRefsAsync(long tenantId);
    Task<IReadOnlyList<CodeRef>> WbsRefsAsync(long projectId);
    Task<IReadOnlyList<ForecastDto>> ForecastsAsync(long projectId);
    Task UpsertForecastAsync(long tenantId, long projectId, DateOnly date, ForecastInput i, string method, long userId);
    Task<IReadOnlyList<LaborImportDto>> LaborImportsAsync(long projectId);
    Task<(long Id, string PeriodCode, DateOnly StartDate, DateOnly EndDate, bool IsClosed)?> PeriodAsync(long tenantId, long companyId, long periodId);
    Task<bool> LaborBatchExistsAsync(long projectId, long periodId, string batchRef);
    Task<long> InsertLaborImportAsync(long tenantId, long projectId, LaborImportInput i, DateTime importedAt, long userId);
    /// <summary>W2-02 (D7): site-diary person-days vs labour batches per fiscal period (one, or every period with either).</summary>
    Task<IReadOnlyList<LaborReconciliationRow>> LaborReconciliationAsync(long tenantId, long companyId, long projectId, long? fiscalPeriodId);
}

/// <summary>
/// Project budget by cost code (versions: ORIGINAL then REVISED). Approval (workflow BUDGET) makes a version current and sets the project's budget amount,
/// so the budget figure has a single source. Also: cost forecast (estimate to complete), budget-vs-actual report and labour cost imported from HrOnline.
/// </summary>
public sealed class BudgetService(IBudgetRepository repo, IAcceptanceRepository projects, ICurrentUser me, IAuthorizationService authz, IDbSession db,
    IAuditService audit, INumberingService numbering, WorkflowService workflow, LedgerPoster ledger, IClock clock, Conbase.Application.Admin.IAdminRepository admin,
    Conbase.Application.Estimates.IEstimateRepository estimates, ICostControlRepository costControl, Documents.ISpreadsheetReader sheets,
    LaborCostGuard laborGuard, ICostAllocationRepository allocations)
{
    public const int MaxPeriodsPerLine = 120, MaxImportRows = 3000;

    /// <summary>Read-only lookups for finance users (who do not hold core.period.manage / est.boq.view): fiscal periods and cost codes.</summary>
    public async Task<IReadOnlyList<Conbase.Application.Admin.FiscalPeriodDto>> PeriodsAsync()
    {
        var mine = await authz.GetPermissionsAsync();
        if (!new[] { Permissions.Finance.CostImport, Permissions.Finance.BudgetView, Permissions.Core.PeriodManage }.Any(mine.Contains))
            throw new ForbiddenException("Bạn không có quyền xem kỳ kế toán.");
        return await admin.ListPeriodsAsync(me.TenantId, me.CompanyId);
    }

    public async Task<IReadOnlyList<Conbase.Application.Estimates.CostCodeDto>> CostCodesAsync()
    {
        var mine = await authz.GetPermissionsAsync();
        if (!new[] { Permissions.Finance.BudgetView, Permissions.Finance.ReportView, Permissions.Estimate.BoqView }.Any(mine.Contains))
            throw new ForbiddenException("Bạn không có quyền xem mã chi phí.");
        return await estimates.CostCodesAsync(me.TenantId);
    }

    public async Task<IReadOnlyList<BudgetListItem>> ListAsync(long projectId)
    {
        await ProjectAsync(projectId, Permissions.Finance.BudgetView);
        return await repo.ListAsync(me.TenantId, projectId);
    }

    public async Task<BudgetDetail> GetAsync(long id)
    {
        await RowAsync(id, Permissions.Finance.BudgetView);
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    /// <summary>New version: ORIGINAL for the first, otherwise REVISED starting from the current budget's lines.</summary>
    public async Task<BudgetDetail> CreateAsync(long projectId)
    {
        await ProjectAsync(projectId, Permissions.Finance.BudgetManage);
        var status = await projects.ProjectStatusAsync(me.TenantId, me.CompanyId, projectId);
        if (status is not (ProjectStatus.Planning or ProjectStatus.Active or ProjectStatus.OnHold))
            throw new BusinessRuleException("PROJECT_NOT_OPEN", "Dự án đã kết thúc – không lập ngân sách mới.");
        var id = await db.InTransactionAsync(async () =>
        {
            if (await repo.HasOpenDraftAsync(projectId)) throw new ConflictException("Dự án đang có phiên bản ngân sách nháp / chờ duyệt.", "BUDGET_DRAFT_EXISTS");
            var current = await repo.CurrentAsync(projectId);
            var version = await repo.NextVersionAsync(projectId);
            var no = await numbering.NextAsync("BUDGET", "NS");
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, projectId, no, version, current is null ? "ORIGINAL" : "REVISED", me.UserId);
            if (current is not null) await repo.ReplaceLinesAsync(me.TenantId, newId, await repo.LinesAsync(current.Id), me.UserId);
            await audit.WriteAsync("CREATE", "fin.Budget", newId, null, new { projectId, version, copiedFrom = current?.Id });
            return newId;
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<BudgetDetail> UpdateAsync(long id, BudgetInput input)
    {
        var row = await RowAsync(id, Permissions.Finance.BudgetManage);
        if (row.Status != BudgetStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa ngân sách ở trạng thái Nháp.");
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        var lines = new List<BudgetLineInput>();
        foreach (var (l, n) in (input.Lines ?? []).Select((l, n) => (l, n)))
        {
            if (l.Amount < 0) throw ValidationException.For($"lines[{n}].amount", "Số tiền không được âm.");
            if (Math.Round(l.Amount, 4) != l.Amount) throw ValidationException.For($"lines[{n}].amount", "Số tiền tối đa 4 chữ số thập phân.");
            if (!await repo.CostCodeUsableAsync(me.TenantId, me.CompanyId, l.CostCodeId)) throw ValidationException.For($"lines[{n}].costCodeId", "Mã chi phí không hợp lệ.");
            if (l.WbsItemId is { } w && !await repo.WbsItemExistsAsync(row.ProjectId, w)) throw ValidationException.For($"lines[{n}].wbsItemId", "Hạng mục WBS không thuộc dự án.");
            var periods = CheckPeriods(l.Periods, l.Amount, $"lines[{n}].periods", $"Dòng {n + 1}");
            lines.Add(l with { Description = AdminService.Optional(l.Description, $"lines[{n}].description", 500), Periods = periods });
        }
        if (lines.Select(l => (l.CostCodeId, l.WbsItemId)).Distinct().Count() != lines.Count)
            throw ValidationException.For("lines", "Mỗi mã chi phí (theo hạng mục WBS) chỉ xuất hiện một lần.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.TouchAsync(id, rv, me.UserId)) throw new ConflictException("Ngân sách đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.ReplaceLinesAsync(me.TenantId, id, lines, me.UserId);
            await audit.WriteAsync("UPDATE", "fin.Budget", id, null, new { lines, total = lines.Sum(l => l.Amount) });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    /// <summary>
    /// Monthly phasing of a line: months "yyyy-MM" (2000–2100), each once, amounts ≥ 0 (zero months are dropped), at most 120 months, adding up to at most
    /// the line amount.
    /// </summary>
    public static IReadOnlyList<BudgetPeriodInput> CheckPeriods(IReadOnlyList<BudgetPeriodInput>? periods, decimal lineAmount, string field, string label)
    {
        var (result, error) = TryPeriods(periods, lineAmount, label);
        return error is null ? result : throw ValidationException.For(field, error);
    }

    public static (IReadOnlyList<BudgetPeriodInput> Periods, string? Error) TryPeriods(IReadOnlyList<BudgetPeriodInput>? periods, decimal lineAmount, string label)
    {
        if (periods is null || periods.Count == 0) return ([], null);
        if (periods.Count > MaxPeriodsPerLine) return ([], $"{label}: tối đa {MaxPeriodsPerLine} tháng.");
        var result = new List<BudgetPeriodInput>();
        foreach (var p in periods)
        {
            if (ParseMonth(p.Month) is not { } m) return ([], $"{label}: tháng \"{p.Month}\" phải dạng yyyy-MM (2000–2100).");
            if (p.Amount < 0) return ([], $"{label}: số tiền tháng {p.Month} không được âm.");
            if (Math.Round(p.Amount, 4) != p.Amount) return ([], $"{label}: tối đa 4 chữ số thập phân.");
            if (p.Amount > 0) result.Add(new BudgetPeriodInput(m.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture), p.Amount));
        }
        if (result.GroupBy(p => p.Month).Any(g => g.Count() > 1)) return ([], $"{label}: một tháng xuất hiện hai lần.");
        var sum = result.Sum(p => p.Amount);
        if (sum > lineAmount) return ([], $"{label}: tổng phân kỳ ({sum:N0}) vượt số tiền dòng ({lineAmount:N0}).");
        return (result.OrderBy(p => p.Month, StringComparer.Ordinal).ToList(), null);
    }

    public static DateOnly? ParseMonth(string? text)
    {
        if (text is null) return null;
        text = text.Trim();
        if (!DateOnly.TryParseExact(text + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d))
            return null;
        return d.Year is >= 2000 and <= 2100 ? d : null;
    }

    /// <summary>Approved estimates of the project – the sources a draft budget can be filled from.</summary>
    public async Task<IReadOnlyList<BudgetEstimateOption>> EstimateOptionsAsync(long projectId)
    {
        await ProjectAsync(projectId, Permissions.Finance.BudgetManage);
        return await repo.ApprovedEstimatesAsync(me.TenantId, projectId);
    }

    /// <summary>
    /// Fills a draft budget from an approved estimate of the same project: the estimate's direct cost by (cost code, WBS item of the BOQ item) – its cost
    /// lines when it has any, else the items of its BOQ – rounded to the project currency. Lines without a cost code take <c>DefaultCostCodeId</c> – without one the fill is refused
    /// with the amount concerned. H-03: the material / labour / equipment / other parts of items priced by unit price analysis go to the cost code mapped
    /// for their element (<c>ElementCostCodes</c>) – the item's own code is kept for the part of its own element; a part without a code is refused
    /// (ESTIMATE_ELEMENT_COST_CODE_MISSING). Estimates without such a split behave as before. Replaces the draft's lines (and their phasing); profit and
    /// VAT of the estimate are not cost budget; overhead lines enter only when chosen (<c>IndirectLines</c>).
    /// </summary>
    public async Task<BudgetDetail> FromEstimateAsync(long id, BudgetFromEstimateInput input)
    {
        var row = await RowAsync(id, Permissions.Finance.BudgetManage);
        if (row.Status != BudgetStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ lấy dự toán vào ngân sách ở trạng thái Nháp.");
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        var est = await repo.EstimateAsync(me.TenantId, input.EstimateId);
        if (est is null || est.ProjectId != row.ProjectId) throw ValidationException.For("estimateId", "Dự toán không thuộc dự án.");
        if (est.Status != "APPROVED") throw new BusinessRuleException("ESTIMATE_NOT_APPROVED", $"Dự toán {est.EstimateNo} chưa được duyệt.");
        if (input.DefaultCostCodeId is { } dc && !await repo.CostCodeUsableAsync(me.TenantId, me.CompanyId, dc))
            throw ValidationException.For("defaultCostCodeId", "Mã chi phí mặc định không hợp lệ.");
        var map = input.ElementCostCodes ?? new BudgetElementCostCodes();
        foreach (var (element, code, field) in new[]
                 {
                     ("MATERIAL", map.Material, "elementCostCodes.material"), ("LABOR", map.Labor, "elementCostCodes.labor"),
                     ("EQUIPMENT", map.Equipment, "elementCostCodes.equipment"), ("OTHER", map.Other, "elementCostCodes.other"),
                 })
        {
            if (code is not { } c) continue;
            var codeElement = await repo.CostCodeElementAsync(me.TenantId, c) ?? throw ValidationException.For(field, "Mã chi phí không hợp lệ hoặc đang ngừng dùng.");
            if (element != "OTHER" && codeElement != element)
                throw ValidationException.For(field, $"Mã chi phí cho {ElementName(element)} phải thuộc yếu tố {ElementName(element)}.");
        }
        var dec = await repo.ProjectDecimalsAsync(me.TenantId, row.ProjectId);
        var cost = await repo.EstimateCostAsync(est.Id);
        var plan = PlanFromEstimate(cost, map, input.DefaultCostCodeId);
        if (plan.MissingElements.Count > 0)
            throw new BusinessRuleException("ESTIMATE_ELEMENT_COST_CODE_MISSING",
                $"Dự toán {est.EstimateNo} có đơn giá phân tích theo yếu tố – chọn mã chi phí cho: "
                + string.Join("; ", plan.MissingElements.Select(m => $"{ElementName(m.Key)} {m.Value:N0}")) + ".");
        if (plan.MissingDefault > 0)
            throw new BusinessRuleException("ESTIMATE_COST_CODE_MISSING",
                $"Dự toán {est.EstimateNo} có {plan.MissingDefault:N0} chi phí chưa gắn mã chi phí – chọn mã chi phí mặc định hoặc gắn mã trên dự toán / BOQ.");
        var parts = plan.Parts.Select(p => (p.CostCodeId, p.WbsItemId, p.Amount, Description: $"Từ dự toán {est.EstimateNo}")).ToList();
        var indirect = input.IndirectLines ?? [];
        if (indirect.Count > 0)
        {
            if (indirect.Count > 20) throw ValidationException.For("indirectLines", "Tối đa 20 dòng chi phí gián tiếp.");
            if (indirect.GroupBy(l => l.LineCode?.Trim() ?? "", StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
                throw ValidationException.For("indirectLines", "Một dòng chi phí của dự toán được chọn hai lần.");
            var summary = await repo.EstimateSummaryLinesAsync(est.Id);
            var direct = cost.Sum(c => c.Amount);
            foreach (var l in indirect)
            {
                var line = summary.FirstOrDefault(x => string.Equals(x.LineCode, l.LineCode?.Trim(), StringComparison.OrdinalIgnoreCase))
                    ?? throw ValidationException.For("indirectLines", $"Dự toán {est.EstimateNo} không có dòng chi phí \"{l.LineCode}\".");
                // the direct cost total, the pre-tax value or the total are not an indirect cost of the contractor
                if (line.Amount >= direct)
                    throw ValidationException.For("indirectLines", $"Dòng \"{line.LineCode} – {line.LineName}\" không phải chi phí gián tiếp (giá trị không nhỏ hơn chi phí trực tiếp).");
                if (!await repo.CostCodeUsableAsync(me.TenantId, me.CompanyId, l.CostCodeId))
                    throw ValidationException.For("indirectLines", $"Mã chi phí của dòng {line.LineCode} không hợp lệ hoặc đang ngừng dùng.");
                var allocation = string.IsNullOrWhiteSpace(l.Allocation) ? null : l.Allocation.Trim().ToUpperInvariant();
                if (allocation is not null && allocation != "DIRECT_COST")
                    throw ValidationException.For("indirectLines", $"Cách phân bổ \"{l.Allocation}\" của dòng {line.LineCode} không hợp lệ.");
                if (allocation is not null && l.WbsItemId is not null)
                    throw ValidationException.For("indirectLines", $"Dòng {line.LineCode}: chọn một hạng mục WBS hoặc phân bổ theo chi phí trực tiếp, không chọn cả hai.");
                if (l.WbsItemId is { } w && !await repo.WbsItemExistsAsync(row.ProjectId, w))
                    throw ValidationException.For("indirectLines", $"Hạng mục WBS của dòng {line.LineCode} không thuộc dự án.");
                if (line.Amount <= 0) continue;
                var description = $"{line.LineName} – dự toán {est.EstimateNo}";
                if (allocation is null) { parts.Add((l.CostCodeId, l.WbsItemId, line.Amount, description)); continue; }
                var byWbs = cost.GroupBy(c => c.WbsItemId).Select(g => (WbsItemId: g.Key, Direct: g.Sum(c => c.Amount))).ToList();
                foreach (var share in AllocateByDirectCost(line.Amount, byWbs, dec))
                    if (share.Amount != 0) parts.Add((l.CostCodeId, share.WbsItemId, share.Amount, description));
            }
        }
        var lines = parts.GroupBy(p => (p.CostCodeId, p.WbsItemId))
            .Select(g => new BudgetLineInput(g.Key.CostCodeId, g.Key.WbsItemId, g.Count() == 1 ? g.First().Description : $"Từ dự toán {est.EstimateNo}",
                Math.Round(g.Sum(c => c.Amount), dec)))
            .Where(l => l.Amount > 0).ToList();
        if (lines.Count == 0) throw new BusinessRuleException("ESTIMATE_EMPTY", $"Dự toán {est.EstimateNo} chưa có chi phí trực tiếp.");
        foreach (var code in lines.Select(l => l.CostCodeId).Distinct())
            if (!await repo.CostCodeUsableAsync(me.TenantId, me.CompanyId, code))
                throw new BusinessRuleException("COST_CODE_INACTIVE", $"Dự toán dùng mã chi phí {code} đang ngừng dùng – đổi mã trên dự toán hoặc mở lại mã.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.TouchAsync(id, rv, me.UserId)) throw new ConflictException("Ngân sách đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.ReplaceLinesAsync(me.TenantId, id, lines, me.UserId);
            await repo.SetEstimateAsync(id, est.Id, me.UserId);
            await audit.WriteAsync("FROM_ESTIMATE", "fin.Budget", id, null,
                new { estimateId = est.Id, est.EstimateNo, input.DefaultCostCodeId, input.ElementCostCodes, input.IndirectLines, lines = lines.Count, total = lines.Sum(l => l.Amount) });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    private static string ElementName(string element) => element switch
    {
        "MATERIAL" => "vật liệu", "LABOR" => "nhân công", "EQUIPMENT" => "máy thi công", _ => "chi phí khác",
    };

    /// <summary>
    /// D4-01: spreads <paramref name="amount"/> over the parts in proportion to their direct cost, rounded to <paramref name="decimals"/> by largest
    /// remainder so the shares add up to the amount exactly. Parts with no positive direct cost get nothing; when no part has one, the whole amount
    /// stays without WBS item.
    /// </summary>
    public static IReadOnlyList<(long? WbsItemId, decimal Amount)> AllocateByDirectCost(decimal amount,
        IReadOnlyList<(long? WbsItemId, decimal Direct)> parts, int decimals)
    {
        var positive = parts.Where(p => p.Direct > 0).ToList();
        var total = positive.Sum(p => p.Direct);
        if (total <= 0) return [(null, amount)];
        var unit = 1m;
        for (var i = 0; i < decimals; i++) unit /= 10m;
        var exact = positive.Select(p => amount * p.Direct / total).ToList();
        var shares = exact.Select(e => Math.Floor(e / unit) * unit).ToList();
        var left = amount - shares.Sum();
        var order = Enumerable.Range(0, positive.Count).OrderByDescending(i => exact[i] - shares[i]).ThenBy(i => i).ToList();
        for (var k = 0; left >= unit && k < order.Count; k++, left -= unit) shares[order[k]] += unit;
        if (left != 0) shares[order[0]] += left; // only when the amount itself has more decimals than the budget
        return positive.Select((p, i) => (p.WbsItemId, shares[i])).ToList();
    }

    /// <summary>H-03: the direct cost of an estimate as (cost code, WBS item, amount) parts, and what has no cost code (by element / without default).</summary>
    public sealed record EstimateBudgetPlan(IReadOnlyList<(long CostCodeId, long? WbsItemId, decimal Amount)> Parts,
        IReadOnlyDictionary<string, decimal> MissingElements, decimal MissingDefault);

    /// <summary>
    /// H-03: an analysed part keeps the item's code when that code is of the part's element, else takes the code mapped for the element (missing → listed
    /// by element); any other line keeps its code, else the default code (missing → <c>MissingDefault</c>).
    /// </summary>
    public static EstimateBudgetPlan PlanFromEstimate(IReadOnlyList<EstimateCostRow> cost, BudgetElementCostCodes map, long? defaultCostCodeId)
    {
        var parts = new List<(long, long?, decimal)>();
        var missingElements = new Dictionary<string, decimal>();
        decimal missingDefault = 0;
        foreach (var c in cost)
        {
            if (c.Analysed && c.CostElement is { } element && !(c.CostCodeId is not null && c.CostCodeElement == element))
            {
                var mapped = element switch
                {
                    "MATERIAL" => map.Material, "LABOR" => map.Labor, "EQUIPMENT" => map.Equipment, _ => map.Other,
                };
                if (mapped is { } m) parts.Add((m, c.WbsItemId, c.Amount));
                else if (c.Amount != 0) missingElements[element] = missingElements.GetValueOrDefault(element) + c.Amount;
                continue;
            }
            if ((c.CostCodeId ?? defaultCostCodeId) is { } code) parts.Add((code, c.WbsItemId, c.Amount));
            else missingDefault += c.Amount;
        }
        return new EstimateBudgetPlan(parts, missingElements, missingDefault);
    }

    // ------------------------------------------------------------------ Excel
    public static readonly string[] ExcelHeaders = ["Mã chi phí", "Tên chi phí", "Mã WBS", "Tên hạng mục WBS", "Diễn giải", "Số tiền"];

    /// <summary>Lines of a budget as Excel rows (text cells, invariant numbers), with one "yyyy-MM" column per phased month.</summary>
    public async Task<(string[] Headers, IReadOnlyList<object?[]> Rows, string BudgetNo)> ExportAsync(long id)
    {
        await RowAsync(id, Permissions.Finance.BudgetView);
        var b = (await repo.GetAsync(me.TenantId, id))!;
        var months = b.Lines.SelectMany(l => l.Periods).Select(p => p.Month).Distinct().OrderBy(m => m, StringComparer.Ordinal).ToList();
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var rows = b.Lines.Select(l =>
        {
            var cells = new List<object?> { l.CostCode, l.CostName, l.WbsCode, l.WbsName, l.Description, l.Amount.ToString("0.####", inv) };
            var byMonth = l.Periods.ToDictionary(p => p.Month, p => p.Amount);
            cells.AddRange(months.Select(m => byMonth.TryGetValue(m, out var a) ? a.ToString("0.####", inv) : null));
            return cells.ToArray();
        }).ToList();
        return ([.. ExcelHeaders, .. months], rows, b.BudgetNo);
    }

    /// <summary>
    /// Checks (apply false) or loads (apply true) an Excel / CSV file into a draft budget – the file replaces all its lines. Columns as in the export:
    /// "Mã chi phí" and "Số tiền" required, "Mã WBS" and "Diễn giải" optional, and any "yyyy-MM" column is the phasing of that month. Every row is checked
    /// first; with an error nothing is written.
    /// </summary>
    public async Task<BudgetImportResult> ImportAsync(long id, Stream content, string fileName, string? rowVersion, bool apply)
    {
        var row = await RowAsync(id, Permissions.Finance.BudgetManage);
        if (row.Status != BudgetStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ nhập Excel vào ngân sách ở trạng thái Nháp.");
        var rv = apply ? Partners.PartnerService.ParseRowVersion(rowVersion) : null;
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext is not (".xlsx" or ".xls" or ".csv")) throw ValidationException.For("file", "Chỉ nhận tệp .xlsx, .xls hoặc .csv.");
        IReadOnlyList<Documents.SheetTable> tables;
        try { tables = sheets.Read(content, fileName); }
        catch (Exception e) when (e is InvalidDataException or FormatException or IOException or System.Xml.XmlException or InvalidOperationException)
        { throw ValidationException.For("file", "Không đọc được tệp – kiểm tra định dạng."); }
        var table = tables.FirstOrDefault(t => t.Rows.Count > 0) ?? throw ValidationException.For("file", "Tệp không có dữ liệu.");
        var header = table.Rows[0].Select(h => h.Trim()).ToList();
        int Col(string name) => header.FindIndex(h => string.Equals(h, name, StringComparison.OrdinalIgnoreCase));
        int cCode = Col("Mã chi phí"), cWbs = Col("Mã WBS"), cDesc = Col("Diễn giải"), cAmount = Col("Số tiền");
        if (cCode < 0 || cAmount < 0) throw ValidationException.For("file", "Dòng đầu phải có cột \"Mã chi phí\" và \"Số tiền\" (dùng tệp xuất làm mẫu).");
        var monthCols = header.Select((h, i) => (Month: ParseMonth(h), Index: i)).Where(x => x.Month is not null && x.Index != cAmount).ToList();
        if (table.Rows.Count - 1 > MaxImportRows) throw ValidationException.For("file", $"Tối đa {MaxImportRows:N0} dòng mỗi lần.");

        var codes = (await repo.CostCodeRefsAsync(me.TenantId)).GroupBy(c => c.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var wbs = (await repo.WbsRefsAsync(row.ProjectId)).GroupBy(w => w.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var errors = new List<BudgetImportError>();
        var lines = new List<BudgetLineInput>();
        var seen = new HashSet<(long, long?)>();
        string Cell(IReadOnlyList<string> r, int c) => c >= 0 && c < r.Count ? r[c].Trim() : "";
        static bool TryAmount(string text, out decimal value) =>
            decimal.TryParse(text.Replace(" ", ""), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out value);
        for (var i = 1; i < table.Rows.Count; i++)
        {
            var r = table.Rows[i];
            var rowNo = i + 1;
            if (r.All(string.IsNullOrWhiteSpace)) continue;
            var code = Cell(r, cCode);
            if (!codes.TryGetValue(code, out var cc)) { errors.Add(new(rowNo, code.Length == 0 ? "Thiếu mã chi phí." : $"Mã chi phí {code} không tồn tại.")); continue; }
            if (!cc.IsActive) { errors.Add(new(rowNo, $"Mã chi phí {code} đang ngừng dùng.")); continue; }
            long? wbsId = null;
            var wbsCode = Cell(r, cWbs);
            if (wbsCode.Length > 0)
            {
                if (!wbs.TryGetValue(wbsCode, out var w)) { errors.Add(new(rowNo, $"Mã WBS {wbsCode} không có trong dự án.")); continue; }
                wbsId = w.Id;
            }
            if (!TryAmount(Cell(r, cAmount), out var amount) || amount < 0 || amount > 9_999_999_999_999m || Math.Round(amount, 4) != amount)
            { errors.Add(new(rowNo, "Số tiền phải là số ≥ 0 (dấu chấm thập phân, tối đa 4 chữ số lẻ).")); continue; }
            var desc = Cell(r, cDesc);
            if (desc.Length > 500) { errors.Add(new(rowNo, "Diễn giải tối đa 500 ký tự.")); continue; }
            if (!seen.Add((cc.Id, wbsId))) { errors.Add(new(rowNo, $"Mã chi phí {code}{(wbsCode.Length > 0 ? " / WBS " + wbsCode : "")} lặp lại trong tệp.")); continue; }
            var periods = new List<BudgetPeriodInput>();
            var bad = false;
            foreach (var (month, index) in monthCols)
            {
                var text = Cell(r, index);
                if (text.Length == 0) continue;
                if (!TryAmount(text, out var pa) || pa < 0 || Math.Round(pa, 4) != pa) { errors.Add(new(rowNo, $"Tháng {header[index]}: số tiền không hợp lệ.")); bad = true; break; }
                periods.Add(new BudgetPeriodInput(month!.Value.ToString("yyyy-MM", inv), pa));
            }
            if (bad) continue;
            var (checkedPeriods, periodError) = TryPeriods(periods, amount, "Phân kỳ");
            if (periodError is not null) { errors.Add(new(rowNo, periodError)); continue; }
            lines.Add(new BudgetLineInput(cc.Id, wbsId, desc.Length == 0 ? null : desc, amount, checkedPeriods));
        }
        errors = errors.OrderBy(e => e.Row).ToList();
        var total = lines.Sum(l => l.Amount);
        var phased = lines.Count(l => l.Periods is { Count: > 0 });
        if (!apply || errors.Count > 0) return new BudgetImportResult(false, lines.Count, total, phased, errors.Take(200).ToList(), null);
        if (lines.Count == 0) throw ValidationException.For("file", "Tệp không có dòng ngân sách nào.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.TouchAsync(id, rv!, me.UserId)) throw new ConflictException("Ngân sách đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.ReplaceLinesAsync(me.TenantId, id, lines, me.UserId);
            await audit.WriteAsync("IMPORT", "fin.Budget", id, null, new { fileName = Path.GetFileName(fileName), lines = lines.Count, total, phased });
        });
        return new BudgetImportResult(true, lines.Count, total, phased, [], await repo.GetAsync(me.TenantId, id));
    }

    public async Task<BudgetDetail> SubmitAsync(long id)
    {
        var row = await RowAsync(id, Permissions.Finance.BudgetManage);
        if (row.Status != BudgetStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ trình ngân sách ở trạng thái Nháp.");
        if (row.TotalAmount <= 0) throw new BusinessRuleException("BUDGET_EMPTY", "Ngân sách chưa có giá trị.");
        await BudgetSourceEstimateGuard.EnsureNotSupersededAsync(repo, me.TenantId, id);
        await db.InTransactionAsync(async () =>
        {
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.Budget, id, row.BudgetNo,
                $"Ngân sách {row.BudgetNo} (phiên bản {row.VersionNo})", row.TotalAmount, row.ProjectId, null));
            await repo.SetWorkflowAsync(id, instanceId, me.UserId);
            await audit.WriteAsync("SUBMIT", "fin.Budget", id, new { row.Status }, new { Status = BudgetStatus.PendingApproval, instanceId });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<BudgetDetail> CancelAsync(long id)
    {
        var row = await RowAsync(id, Permissions.Finance.BudgetManage);
        if (row.Status != BudgetStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ hủy ngân sách ở trạng thái Nháp.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetStatusAsync(id, BudgetStatus.Rejected, me.UserId);
            await audit.WriteAsync("CANCEL", "fin.Budget", id, new { row.Status }, new { Status = BudgetStatus.Rejected });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<CostReport> ReportAsync(long projectId)
    {
        await ProjectAsync(projectId, Permissions.Finance.ReportView);
        var d = await costControl.DataAsync(me.TenantId, projectId) ?? throw new NotFoundException("Dự án", projectId);
        return CostControlCalc.Report(projectId, d);
    }

    public async Task<IReadOnlyList<ForecastDto>> ForecastsAsync(long projectId)
    {
        await ProjectAsync(projectId, Permissions.Finance.ReportView);
        return await repo.ForecastsAsync(projectId);
    }

    /// <summary>
    /// Estimate to complete per cost code, or per cost code and WBS item (V065) – one figure per day and key; a new one replaces today's. REMAINING_QTY:
    /// remaining quantity × unit cost, rounded to the project currency.
    /// </summary>
    public async Task<IReadOnlyList<ForecastDto>> AddForecastAsync(long projectId, ForecastInput input)
    {
        await ProjectAsync(projectId, Permissions.Finance.BudgetManage);
        var method = input.Method ?? ForecastMethods.Manual;
        if (!ForecastMethods.All.Contains(method)) throw ValidationException.For("method", "Phương pháp dự báo không hợp lệ.");
        if (!await repo.CostCodeUsableAsync(me.TenantId, me.CompanyId, input.CostCodeId)) throw ValidationException.For("costCodeId", "Mã chi phí không hợp lệ.");
        if (input.WbsItemId is { } w && !await repo.WbsItemExistsAsync(projectId, w)) throw ValidationException.For("wbsItemId", "Hạng mục WBS không thuộc dự án.");
        var clean = input with { Note = AdminService.Optional(input.Note, "note", 1000), Method = method };
        if (method == ForecastMethods.RemainingQuantity)
        {
            if (input.RemainingQuantity is not { } qty || qty < 0 || qty > 999_999_999_999m || Math.Round(qty, 6) != qty)
                throw ValidationException.For("remainingQuantity", "Khối lượng còn lại phải ≥ 0 (tối đa 6 chữ số lẻ).");
            if (input.UnitCost is not { } unit || unit < 0 || unit > 999_999_999_999m || Math.Round(unit, 4) != unit)
                throw ValidationException.For("unitCost", "Đơn giá phải ≥ 0 (tối đa 4 chữ số lẻ).");
            var etc = Math.Round(qty * unit, await repo.ProjectDecimalsAsync(me.TenantId, projectId));
            if (etc > 9_999_999_999_999m) throw ValidationException.For("remainingQuantity", "Chi phí còn lại quá lớn.");
            clean = clean with { EstimateToComplete = etc };
        }
        else
        {
            if (input.EstimateToComplete < 0) throw ValidationException.For("estimateToComplete", "Chi phí còn lại không được âm.");
            if (Math.Round(input.EstimateToComplete, 4) != input.EstimateToComplete) throw ValidationException.For("estimateToComplete", "Tối đa 4 chữ số lẻ.");
            clean = clean with { RemainingQuantity = null, UnitCost = null };
        }
        await db.InTransactionAsync(async () =>
        {
            await repo.UpsertForecastAsync(me.TenantId, projectId, clock.Today, clean, method, me.UserId);
            await audit.WriteAsync("FORECAST", "fin.CostForecast", projectId, null, clean);
        });
        return await repo.ForecastsAsync(projectId);
    }

    public async Task<IReadOnlyList<LaborImportDto>> LaborImportsAsync(long projectId)
    {
        await ProjectAsync(projectId, Permissions.Finance.ReportView);
        return await repo.LaborImportsAsync(projectId);
    }

    /// <summary>
    /// Labour cost of a fiscal period exported from HrOnline (payroll stays in HrOnline – no rebuild). Each HrOnline batch reference is imported once per
    /// project and period (unique index); the amount is posted INCURRED in the project ledger at the period's end (or today if earlier).
    /// </summary>
    public async Task<IReadOnlyList<LaborImportDto>> ImportLaborAsync(long projectId, LaborImportInput input)
    {
        await ProjectAsync(projectId, Permissions.Finance.CostImport);
        // W2-02 (D2-3): a closed / cancelled project receives no new cost – as stock documents, expenses and cash vouchers (late cost of a COMPLETED
        // project is still recorded; its settlement is guarded by WBS_SETTLED in the cost gate)
        var status = await projects.ProjectStatusAsync(me.TenantId, me.CompanyId, projectId);
        if (status is not (ProjectStatus.Active or ProjectStatus.Planning or ProjectStatus.OnHold or ProjectStatus.Completed))
            throw new BusinessRuleException("PROJECT_NOT_OPEN", "Dự án đã đóng – không ghi nhận chi phí nhân công mới.");
        var batch = AdminService.Required(input.HrOnlineBatchRef, "hrOnlineBatchRef", 100);
        if (input.EmployeeCount <= 0) throw ValidationException.For("employeeCount", "Số lao động phải > 0.");
        if (input.Amount <= 0) throw ValidationException.For("amount", "Chi phí nhân công phải > 0.");
        var lines = await LaborLinesAsync(projectId, input);
        var period = await repo.PeriodAsync(me.TenantId, me.CompanyId, input.FiscalPeriodId) ?? throw ValidationException.For("fiscalPeriodId", "Kỳ kế toán không tồn tại.");
        if (period.IsClosed) throw new BusinessRuleException("PERIOD_CLOSED", $"Kỳ {period.PeriodCode} đã khóa sổ.");
        if (period.StartDate > clock.Today) throw ValidationException.For("fiscalPeriodId", "Không nhập chi phí nhân công cho kỳ chưa bắt đầu.");
        var postDate = period.EndDate < clock.Today ? period.EndDate : clock.Today;
        await db.InTransactionAsync(async () =>
        {
            if (await repo.LaborBatchExistsAsync(projectId, period.Id, batch))
                throw new ConflictException($"Lô HrOnline '{batch}' của kỳ {period.PeriodCode} đã được nhập – không ghi nhận trùng.", "LABOR_BATCH_EXISTS");
            // M-04: the same labour may already be in the project cost through salary payment vouchers of this period
            var salaryOverlaps = await laborGuard.CheckLaborImportAsync(projectId, period.StartDate, period.EndDate, input.ConfirmSalaryOverlap);
            var id = await repo.InsertLaborImportAsync(me.TenantId, projectId, input with { HrOnlineBatchRef = batch }, clock.UtcNow, me.UserId);
            var description = $"Chi phí nhân công kỳ {period.PeriodCode} (HrOnline {batch}, {input.EmployeeCount} người)";
            // no lines: one entry (line 0) without WBS / cost code, as before; lines: one entry per line (1..n)
            IReadOnlyList<LedgerPosting> postings = lines.Count == 0
                ? [new LedgerPosting(projectId, Ledger.Cost, Ledger.Incurred, null, null, input.Amount, Ledger.SourceLabor, id, 0, description)]
                : lines.Select((l, n) => new LedgerPosting(projectId, Ledger.Cost, Ledger.Incurred, l.CostCodeId, null, l.Amount, Ledger.SourceLabor, id, n + 1,
                    description, WbsItemId: l.WbsItemId)).ToList();
            await ledger.PostAtAsync(me.TenantId, me.CompanyId, postDate, postings);
            await audit.WriteAsync("IMPORT", "fin.LaborCostImport", id, null, new { projectId, period.PeriodCode, batch, input.EmployeeCount, input.Amount,
                lines = lines.Count > 0 ? lines : null, salaryOverlapConfirmed = salaryOverlaps.Count > 0 ? salaryOverlaps : null });
        });
        return await repo.LaborImportsAsync(projectId);
    }

    public const int MaxLaborLines = 200;

    /// <summary>
    /// W2-02: the optional WBS / cost code split of a labour batch. Each line needs a WBS item or a cost code; the WBS item must belong to the project, be
    /// active and receive cost; the cost code must be in use; the same pair once; the lines add up to the batch amount.
    /// </summary>
    private async Task<IReadOnlyList<LaborImportLineInput>> LaborLinesAsync(long projectId, LaborImportInput input)
    {
        var lines = input.Lines ?? [];
        if (lines.Count == 0) return [];
        if (lines.Count > MaxLaborLines) throw ValidationException.For("lines", $"Tối đa {MaxLaborLines} dòng.");
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i] ?? throw ValidationException.For($"lines[{i}]", $"Dòng {i + 1} trống.");
            if (l.WbsItemId is null && l.CostCodeId is null) throw ValidationException.For($"lines[{i}]", $"Dòng {i + 1}: chọn hạng mục WBS hoặc mã chi phí.");
            if (l.Amount <= 0) throw ValidationException.For($"lines[{i}].amount", $"Dòng {i + 1}: số tiền phải > 0.");
            if (Math.Round(l.Amount, 4) != l.Amount) throw ValidationException.For($"lines[{i}].amount", $"Dòng {i + 1}: tối đa 4 chữ số thập phân.");
        }
        if (lines.GroupBy(l => (l.WbsItemId, l.CostCodeId)).Any(g => g.Count() > 1))
            throw ValidationException.For("lines", "Một hạng mục WBS / mã chi phí xuất hiện hai lần – gộp lại thành một dòng.");
        var wbsIds = lines.Where(l => l.WbsItemId is not null).Select(l => l.WbsItemId!.Value).Distinct().ToList();
        var okWbs = (await allocations.ActiveWbsOfProjectAsync(projectId, wbsIds)).ToHashSet();
        if (wbsIds.Where(id => !okWbs.Contains(id)).Select(id => (long?)id).FirstOrDefault() is { } badWbs)
            throw ValidationException.For("lines", $"Hạng mục WBS {badWbs} không thuộc dự án, đang ngừng sử dụng hoặc được đặt không nhận chi phí.");
        var codeIds = lines.Where(l => l.CostCodeId is not null).Select(l => l.CostCodeId!.Value).Distinct().ToList();
        var okCodes = (await allocations.ActiveCostCodesAsync(me.TenantId, codeIds)).ToHashSet();
        if (codeIds.Where(id => !okCodes.Contains(id)).Select(id => (long?)id).FirstOrDefault() is { } badCode)
            throw ValidationException.For("lines", $"Mã chi phí {badCode} không tồn tại hoặc đang ngừng dùng.");
        var total = lines.Sum(l => l.Amount);
        if (total != input.Amount)
            throw ValidationException.For("lines", $"Tổng các dòng ({total:N0}) phải bằng chi phí nhân công của lô ({input.Amount:N0}).");
        return lines;
    }

    /// <summary>
    /// W2-02 (D7): person-days of the site diaries against the labour batches, per fiscal period of the company (one period, or every period with either).
    /// Read only – finance report view on the project, in the user's data scope.
    /// </summary>
    public async Task<IReadOnlyList<LaborReconciliationRow>> LaborReconciliationAsync(long projectId, long? fiscalPeriodId)
    {
        await ProjectAsync(projectId, Permissions.Finance.ReportView);
        if (fiscalPeriodId is { } pid && await repo.PeriodAsync(me.TenantId, me.CompanyId, pid) is null)
            throw ValidationException.For("fiscalPeriodId", "Kỳ kế toán không tồn tại.");
        return await repo.LaborReconciliationAsync(me.TenantId, me.CompanyId, projectId, fiscalPeriodId);
    }

    private async Task ProjectAsync(long projectId, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        if (await projects.ProjectStatusAsync(me.TenantId, me.CompanyId, projectId) is null) throw new NotFoundException("Dự án", projectId);
        await authz.EnsureProjectAccessAsync(projectId, permission);
    }

    private async Task<BudgetRow> RowAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var row = await repo.RowAsync(me.TenantId, id);
        if (row is null || row.CompanyId != me.CompanyId) throw new NotFoundException("Ngân sách", id);
        await authz.EnsureProjectAccessAsync(row.ProjectId, permission);
        return row;
    }
}

public sealed class BudgetHandler(IBudgetRepository repo, IAuditService audit, ICurrentUser me, IAuthorizationService authz) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.Budget;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        var b = await repo.RowAsync(me.TenantId, documentId);
        if (b is null) return false;
        try { await authz.EnsureProjectAccessAsync(b.ProjectId, Permissions.Finance.BudgetView); return true; }
        catch (AppException) { return false; }
    }

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        var b = await repo.RowAsync(me.TenantId, instance.DocumentId, forUpdate: true) ?? throw new NotFoundException("Ngân sách", instance.DocumentId);
        if (b.Status != BudgetStatus.PendingApproval) throw new BusinessRuleException("INVALID_STATUS", "Ngân sách không ở trạng thái chờ duyệt.");
        await BudgetSourceEstimateGuard.EnsureNotSupersededAsync(repo, me.TenantId, b.Id);
        await repo.MakeCurrentAsync(b.ProjectId, b.Id, b.TotalAmount, me.UserId);
        await audit.WriteAsync("APPROVE", "fin.Budget", b.Id, new { b.Status }, new { Status = BudgetStatus.Approved, b.TotalAmount, WorkflowInstanceId = instance.Id });
    }

    public Task OnRejectedAsync(InstanceRow instance) => SetAsync(instance, BudgetStatus.Rejected);
    public Task OnReturnedAsync(InstanceRow instance) => SetAsync(instance, BudgetStatus.Draft);
    public Task OnCancelledAsync(InstanceRow instance) => SetAsync(instance, BudgetStatus.Draft);

    private async Task SetAsync(InstanceRow instance, string status)
    {
        var b = await repo.RowAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Ngân sách", instance.DocumentId);
        await repo.SetStatusAsync(b.Id, status, me.UserId);
        await audit.WriteAsync("WORKFLOW_" + status, "fin.Budget", b.Id, new { b.Status }, new { Status = status, WorkflowInstanceId = instance.Id });
    }
}

/// <summary>
/// Đợt 2: a budget not yet approved that was filled from an estimate since superseded by a newer approved version (V106) is not submitted nor approved
/// (BUDGET_SOURCE_ESTIMATE_SUPERSEDED) – the user fills it again from the current estimate. An approved budget is never touched.
/// </summary>
internal static class BudgetSourceEstimateGuard
{
    public static async Task EnsureNotSupersededAsync(IBudgetRepository repo, long tenantId, long budgetId)
    {
        if ((await repo.GetAsync(tenantId, budgetId))?.EstimateId is not { } estimateId) return;
        var est = await repo.EstimateAsync(tenantId, estimateId);
        if (est is { Status: "SUPERSEDED" })
            throw new BusinessRuleException("BUDGET_SOURCE_ESTIMATE_SUPERSEDED",
                $"Ngân sách được lập từ dự toán {est.EstimateNo} – dự toán này đã có phiên bản mới hơn được duyệt. Lấy lại số liệu từ dự toán hiện hành trước khi trình / duyệt.");
    }
}
