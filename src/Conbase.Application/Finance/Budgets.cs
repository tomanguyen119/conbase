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
    IReadOnlyList<BudgetLineDto> Lines, long? EstimateId = null, string? EstimateNo = null);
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
public sealed record BudgetFromEstimateInput(long EstimateId, long? DefaultCostCodeId, string? RowVersion);
public sealed record BudgetEstimateOption(long Id, string EstimateNo, string EstimateType, int VersionNo, decimal DirectCost, DateTime? ApprovedAt);
public sealed record EstimateCostRow(long? CostCodeId, long? WbsItemId, decimal Amount);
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
}
public sealed record LaborImportDto(long Id, long FiscalPeriodId, string PeriodCode, string HrOnlineBatchRef, int EmployeeCount, decimal Amount,
    DateTime ImportedAt, string? ImportedByName);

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
    Task<IReadOnlyList<CodeRef>> CostCodeRefsAsync(long tenantId);
    Task<IReadOnlyList<CodeRef>> WbsRefsAsync(long projectId);
    Task<IReadOnlyList<ForecastDto>> ForecastsAsync(long projectId);
    Task UpsertForecastAsync(long tenantId, long projectId, DateOnly date, ForecastInput i, string method, long userId);
    Task<IReadOnlyList<LaborImportDto>> LaborImportsAsync(long projectId);
    Task<(long Id, string PeriodCode, DateOnly StartDate, DateOnly EndDate, bool IsClosed)?> PeriodAsync(long tenantId, long companyId, long periodId);
    Task<bool> LaborBatchExistsAsync(long projectId, long periodId, string batchRef);
    Task<long> InsertLaborImportAsync(long tenantId, long projectId, LaborImportInput i, DateTime importedAt, long userId);
}

/// <summary>
/// Project budget by cost code (versions: ORIGINAL then REVISED). Approval (workflow BUDGET) makes a version current and sets the project's budget amount,
/// so the budget figure has a single source. Also: cost forecast (estimate to complete), budget-vs-actual report and labour cost imported from HrOnline.
/// </summary>
public sealed class BudgetService(IBudgetRepository repo, IAcceptanceRepository projects, ICurrentUser me, IAuthorizationService authz, IDbSession db,
    IAuditService audit, INumberingService numbering, WorkflowService workflow, LedgerPoster ledger, IClock clock, Conbase.Application.Admin.IAdminRepository admin,
    Conbase.Application.Estimates.IEstimateRepository estimates, ICostControlRepository costControl, Documents.ISpreadsheetReader sheets,
    LaborCostGuard laborGuard)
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
    /// with the amount concerned. Replaces the draft's lines (and their phasing); overhead, profit and VAT of the estimate are not cost budget.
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
        var dec = await repo.ProjectDecimalsAsync(me.TenantId, row.ProjectId);
        var cost = await repo.EstimateCostAsync(est.Id);
        var missing = cost.Where(c => c.CostCodeId is null).Sum(c => c.Amount);
        if (missing > 0 && input.DefaultCostCodeId is null)
            throw new BusinessRuleException("ESTIMATE_COST_CODE_MISSING",
                $"Dự toán {est.EstimateNo} có {missing:N0} chi phí chưa gắn mã chi phí – chọn mã chi phí mặc định hoặc gắn mã trên dự toán / BOQ.");
        var lines = cost.Select(c => c with { CostCodeId = c.CostCodeId ?? input.DefaultCostCodeId })
            .GroupBy(c => (c.CostCodeId!.Value, c.WbsItemId))
            .Select(g => new BudgetLineInput(g.Key.Value, g.Key.WbsItemId, $"Từ dự toán {est.EstimateNo}", Math.Round(g.Sum(c => c.Amount), dec)))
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
                new { estimateId = est.Id, est.EstimateNo, input.DefaultCostCodeId, lines = lines.Count, total = lines.Sum(l => l.Amount) });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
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
        var batch = AdminService.Required(input.HrOnlineBatchRef, "hrOnlineBatchRef", 100);
        if (input.EmployeeCount <= 0) throw ValidationException.For("employeeCount", "Số lao động phải > 0.");
        if (input.Amount <= 0) throw ValidationException.For("amount", "Chi phí nhân công phải > 0.");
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
            await ledger.PostAtAsync(me.TenantId, me.CompanyId, postDate, [new LedgerPosting(projectId, Ledger.Cost, Ledger.Incurred, null, null, input.Amount,
                Ledger.SourceLabor, id, 0, $"Chi phí nhân công kỳ {period.PeriodCode} (HrOnline {batch}, {input.EmployeeCount} người)")]);
            await audit.WriteAsync("IMPORT", "fin.LaborCostImport", id, null, new { projectId, period.PeriodCode, batch, input.EmployeeCount, input.Amount,
                salaryOverlapConfirmed = salaryOverlaps.Count > 0 ? salaryOverlaps : null });
        });
        return await repo.LaborImportsAsync(projectId);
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
