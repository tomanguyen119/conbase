using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Purchasing;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

public sealed record BudgetListItem(long Id, string BudgetNo, int VersionNo, string BudgetType, decimal TotalAmount, bool IsCurrent, string Status,
    DateTime? ApprovedAt, DateTime CreatedAt, string? CreatedByName);
public sealed record BudgetLineDto(long Id, long CostCodeId, string CostCode, string CostName, long? WbsItemId, string? WbsName, string? Description, decimal Amount);
public sealed record BudgetDetail(long Id, long ProjectId, string ProjectCode, string ProjectName, string BudgetNo, int VersionNo, string BudgetType,
    decimal TotalAmount, bool IsCurrent, long? WorkflowInstanceId, DateTime? ApprovedAt, string Status, string RowVersion, DateTime CreatedAt, long? CreatedBy,
    IReadOnlyList<BudgetLineDto> Lines);
public sealed record BudgetLineInput(long CostCodeId, long? WbsItemId, string? Description, decimal Amount);
public sealed record BudgetInput(IReadOnlyList<BudgetLineInput> Lines, string? RowVersion = null);
public sealed record BudgetRow(long Id, long TenantId, long CompanyId, long ProjectId, string BudgetNo, int VersionNo, decimal TotalAmount, bool IsCurrent,
    string Status, long? CreatedBy);

public sealed record CostReportLine(long? CostCodeId, string CostCode, string CostName, decimal Budget, decimal Committed, decimal Incurred, decimal Settled,
    decimal? EstimateToComplete, DateOnly? ForecastDate, decimal EstimateAtCompletion, decimal Variance);
public sealed record CostReport(long ProjectId, string CurrencyCode, long? BudgetId, string? BudgetNo, decimal Budget, decimal Committed, decimal Incurred,
    decimal Settled, decimal EstimateAtCompletion, decimal Variance, decimal RevenueCommitted, decimal RevenueIncurred, decimal RevenueSettled,
    IReadOnlyList<CostReportLine> Lines);
public sealed record ForecastInput(long CostCodeId, decimal EstimateToComplete, string? Note);
public sealed record ForecastDto(long Id, long CostCodeId, string CostCode, string CostName, DateOnly ForecastDate, decimal EstimateToComplete, string? Note,
    DateTime CreatedAt, string? CreatedByName);
public sealed record LaborImportInput(long FiscalPeriodId, string HrOnlineBatchRef, int EmployeeCount, decimal Amount);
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

    Task<CostReport> ReportAsync(long tenantId, long projectId);
    Task<IReadOnlyList<ForecastDto>> ForecastsAsync(long projectId);
    Task UpsertForecastAsync(long tenantId, long projectId, DateOnly date, ForecastInput i, long userId);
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
    Conbase.Application.Estimates.IEstimateRepository estimates)
{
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
            if (!await repo.CostCodeUsableAsync(me.TenantId, me.CompanyId, l.CostCodeId)) throw ValidationException.For($"lines[{n}].costCodeId", "Mã chi phí không hợp lệ.");
            if (l.WbsItemId is { } w && !await repo.WbsItemExistsAsync(row.ProjectId, w)) throw ValidationException.For($"lines[{n}].wbsItemId", "Hạng mục WBS không thuộc dự án.");
            lines.Add(l with { Description = AdminService.Optional(l.Description, $"lines[{n}].description", 500) });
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
        return await repo.ReportAsync(me.TenantId, projectId);
    }

    public async Task<IReadOnlyList<ForecastDto>> ForecastsAsync(long projectId)
    {
        await ProjectAsync(projectId, Permissions.Finance.ReportView);
        return await repo.ForecastsAsync(projectId);
    }

    /// <summary>Estimate to complete per cost code (one figure per day; a new one replaces today's).</summary>
    public async Task<IReadOnlyList<ForecastDto>> AddForecastAsync(long projectId, ForecastInput input)
    {
        await ProjectAsync(projectId, Permissions.Finance.BudgetManage);
        if (input.EstimateToComplete < 0) throw ValidationException.For("estimateToComplete", "Chi phí còn lại không được âm.");
        if (!await repo.CostCodeUsableAsync(me.TenantId, me.CompanyId, input.CostCodeId)) throw ValidationException.For("costCodeId", "Mã chi phí không hợp lệ.");
        var clean = input with { Note = AdminService.Optional(input.Note, "note", 1000) };
        await db.InTransactionAsync(async () =>
        {
            await repo.UpsertForecastAsync(me.TenantId, projectId, clock.Today, clean, me.UserId);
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
            var id = await repo.InsertLaborImportAsync(me.TenantId, projectId, input with { HrOnlineBatchRef = batch }, clock.UtcNow, me.UserId);
            await ledger.PostAtAsync(me.TenantId, me.CompanyId, postDate, [new LedgerPosting(projectId, Ledger.Cost, Ledger.Incurred, null, null, input.Amount,
                Ledger.SourceLabor, id, 0, $"Chi phí nhân công kỳ {period.PeriodCode} (HrOnline {batch}, {input.EmployeeCount} người)")]);
            await audit.WriteAsync("IMPORT", "fin.LaborCostImport", id, null, new { projectId, period.PeriodCode, batch, input.EmployeeCount, input.Amount });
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
