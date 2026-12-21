using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Contracts;
using Conbase.Application.Purchasing;
using Conbase.Application.Rfqs;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

public static class ExpenseCategory
{
    public static readonly string[] All = ["ELECTRICITY", "WATER", "TELECOM", "RENT", "FUEL", "TRANSPORT", "OFFICE", "REPAIR", "FEE", "OTHER"];
}

public static class ExpenseStatus
{
    public const string Draft = "DRAFT";
    public const string PendingApproval = "PENDING_APPROVAL";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Cancelled = "CANCELLED";
    public static readonly string[] All = [Draft, PendingApproval, Approved, Rejected, Cancelled];
}

public sealed class ExpenseRequestQuery : ListQuery
{
    public long? ProjectId { get; set; }
    public long? PartnerId { get; set; }
    public string? Category { get; set; }
    /// <summary>true: company-level requests only (no project).</summary>
    public bool CompanyOnly { get; set; }
}

public sealed record ExpenseRequestListItem(long Id, string RequestNo, string Category, long? ProjectId, string? ProjectCode, string? ProjectName, long PartnerId,
    string PartnerName, DateOnly RequestDate, DateOnly ExpenseDate, string? InvoiceNo, string Description, decimal SubtotalAmount, decimal VatAmount,
    decimal TotalAmount, string Status, DateTime CreatedAt, string? CreatedByName);

public sealed record ExpenseRequestDetail(long Id, string RequestNo, string Category, long? ProjectId, string? ProjectCode, string? ProjectName, long PartnerId,
    string PartnerName, string? PartnerTaxCode, long? CostCodeId, string? CostCode, string? CostName, DateOnly RequestDate, DateOnly ExpenseDate,
    DateOnly? PeriodFrom, DateOnly? PeriodTo, DateOnly? DueDate, string? InvoiceSeries, string? InvoiceNo, DateOnly? InvoiceDate, string Description,
    decimal SubtotalAmount, decimal VatAmount, decimal TotalAmount, string Status, long? WorkflowInstanceId, long? PayableId, string? PayableNo,
    string? PayableStatus, decimal? PayableScheduled, decimal? PayablePaid, DateTime? ApprovedAt, string? CancelReason, string RowVersion, DateTime CreatedAt,
    long? CreatedBy, string? CreatedByName);

public sealed record ExpenseRequestInput(long? ProjectId, long PartnerId, string? Category, long? CostCodeId, DateOnly? RequestDate, DateOnly? ExpenseDate,
    DateOnly? PeriodFrom, DateOnly? PeriodTo, DateOnly? DueDate, string? InvoiceSeries, string? InvoiceNo, DateOnly? InvoiceDate, string? Description,
    decimal SubtotalAmount, decimal VatAmount, string? RowVersion = null);

// persistence rows
public sealed record ExpenseHeadRow(long Id, long CompanyId, string RequestNo, string Category, long? ProjectId, long PartnerId, long? CostCodeId,
    DateOnly ExpenseDate, DateOnly? DueDate, string? InvoiceSeries, string? InvoiceNo, string Description, decimal SubtotalAmount, decimal VatAmount,
    decimal TotalAmount, string Status, long? PayableId, long? CreatedBy);
public sealed record CleanExpenseRequest(long? ProjectId, long PartnerId, string Category, long? CostCodeId, DateOnly RequestDate, DateOnly ExpenseDate,
    DateOnly? PeriodFrom, DateOnly? PeriodTo, DateOnly? DueDate, string? InvoiceSeries, string? InvoiceNo, DateOnly? InvoiceDate, string Description,
    decimal SubtotalAmount, decimal VatAmount);

public interface IExpenseRequestRepository
{
    Task<PagedResult<ExpenseRequestListItem>> ListAsync(long tenantId, long companyId, ExpenseRequestQuery q, ProjectScope scope, long userId);
    Task<ExpenseHeadRow?> HeadAsync(long tenantId, long id, bool forUpdate = false);
    Task<ExpenseRequestDetail?> GetAsync(long tenantId, long id);
    /// <summary>
    /// Where else the payee's invoice (series + number) is already used: a supplier invoice not cancelled, or another expense request not cancelled /
    /// rejected. Takes range locks (UPDLOCK, HOLDLOCK) so two requests for the same bill cannot pass the check together. Null = free.
    /// </summary>
    Task<string?> InvoiceInUseAsync(long tenantId, long partnerId, string? series, string no, long? excludeRequestId);
    Task<long> InsertAsync(long tenantId, long companyId, string no, CleanExpenseRequest r, long userId);
    Task<bool> UpdateAsync(long id, CleanExpenseRequest r, byte[] rowVersion, long userId);
    Task<bool> SetStatusAsync(long id, string from, string to, long userId, string? reason = null);
    Task SetWorkflowAsync(long id, long instanceId, long userId);
    Task SetApprovedAsync(long id, long payableId, long userId);
    Task LinkPayableAsync(long payableId, long requestId);
    Task<bool> CostCodeUsableAsync(long tenantId, long costCodeId);
}

/// <summary>
/// Expense payment requests ("phiếu yêu cầu thanh toán chi phí"): electricity, water, telecom, rent, fuel, transport, office, small repairs, fees.
/// One payee and one bill each, for a project or for the company (no project = overhead, needs company-wide scope). Approval (workflow
/// EXPENSE_REQUEST) creates an EXPENSE payable and, for a project, posts the amount before VAT INCURRED at the expense date. Cash still goes out
/// through the payment plan. The payee's invoice number cannot also be a supplier invoice or another live request (no double payment).
/// Anything bought with a purchase order or a contract does not belong here: those are paid through their own documents.
/// </summary>
public sealed class ExpenseRequestService(IExpenseRequestRepository repo, ExpenseRules rules, IFinanceRepository finance, ICurrentUser me,
    IAuthorizationService authz, IDbSession db, IAuditService audit, INumberingService numbering, WorkflowService workflow, LedgerPoster ledger,
    IdempotencyGuard idempotency)
{
    internal const string Entity = "fin.ExpenseRequest";

    public async Task<PagedResult<ExpenseRequestListItem>> ListAsync(ExpenseRequestQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Finance.ExpenseView);
        if (q.Status is not null && !ExpenseStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        if (q.Category is not null && !ExpenseCategory.All.Contains(q.Category)) throw ValidationException.For("category", "Loại chi phí không hợp lệ.");
        var scope = await authz.GetProjectScopeAsync(Permissions.Finance.ExpenseView);
        return await repo.ListAsync(me.TenantId, me.CompanyId, q, scope, me.UserId);
    }

    public async Task<ExpenseRequestDetail> GetAsync(long id)
    {
        var head = await HeadAsync(id, Permissions.Finance.ExpenseView);
        return (await repo.GetAsync(me.TenantId, head.Id))!;
    }

    /// <param name="idempotencyKey">Optional <c>Idempotency-Key</c> (M-18): a retried request returns the request created the first time.</param>
    public async Task<ExpenseRequestDetail> CreateAsync(ExpenseRequestInput input, string? idempotencyKey = null)
    {
        await rules.EnsureAccessAsync(input.ProjectId, Permissions.Finance.ExpenseCreate);
        if (await idempotency.ReplayAsync(IdempotencyScopes.ExpenseRequest, idempotencyKey, input) is { } replayed)
            return (await repo.GetAsync(me.TenantId, replayed))!;
        var id = await db.InTransactionAsync(async () =>
        {
            if (await idempotency.ClaimAsync(IdempotencyScopes.ExpenseRequest, idempotencyKey, input) is { } existing) return existing;
            var clean = await rules.PrepareAsync(input, null);
            var no = await numbering.NextAsync("EXPENSE_REQUEST", "DNCP");
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, no, clean, me.UserId);
            await audit.WriteAsync("CREATE", Entity, newId, null, new { no, clean });
            await idempotency.CompleteAsync(IdempotencyScopes.ExpenseRequest, idempotencyKey, newId);
            return newId;
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<ExpenseRequestDetail> UpdateAsync(long id, ExpenseRequestInput input)
    {
        var head = await EditableAsync(id);
        if (input.ProjectId != head.ProjectId) throw ValidationException.For("projectId", "Không đổi dự án của phiếu – hủy và lập phiếu mới.");
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            var clean = await rules.PrepareAsync(input, id);
            if (!await repo.UpdateAsync(id, clean, rv, me.UserId))
                throw new ConflictException("Phiếu đã được người khác cập nhật hoặc không còn ở trạng thái Nháp. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE", Entity, id, null, clean);
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    /// <summary>Re-checks the request (invoice still free, period still open) and sends it for approval.</summary>
    public async Task<ExpenseRequestDetail> SubmitAsync(long id)
    {
        var head = await EditableAsync(id);
        await db.InTransactionAsync(async () =>
        {
            var locked = (await repo.HeadAsync(me.TenantId, id, forUpdate: true))!;
            if (locked.Status != ExpenseStatus.Draft) throw new ConflictException("Phiếu vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await rules.RecheckAsync(locked);
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.ExpenseRequest, id, head.RequestNo,
                $"Thanh toán chi phí {head.RequestNo}: {Truncate(head.Description, 120)}", head.TotalAmount, head.ProjectId, null));
            await repo.SetWorkflowAsync(id, instanceId, me.UserId);
            await audit.WriteAsync("SUBMIT", Entity, id, new { head.Status }, new { Status = ExpenseStatus.PendingApproval, instanceId, head.TotalAmount });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    /// <summary>
    /// Draft: cancelled by its writer. Approved: cancelled by payables (fin.payable.manage) while its payable is neither planned nor paid – the
    /// payable is cancelled and the project cost posting reversed. A request waiting for approval is withdrawn in the approval workflow instead.
    /// </summary>
    public async Task<ExpenseRequestDetail> CancelAsync(long id, ReasonInput input)
    {
        var head = await HeadAsync(id, Permissions.Finance.ExpenseView);
        var reason = AdminService.Required(input.Reason, "reason", 1000);
        if (head.Status == ExpenseStatus.Draft)
        {
            await EditableAsync(id);
            await db.InTransactionAsync(async () =>
            {
                if (!await repo.SetStatusAsync(id, ExpenseStatus.Draft, ExpenseStatus.Cancelled, me.UserId, reason))
                    throw new ConflictException("Phiếu vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
                await audit.WriteAsync("CANCEL", Entity, id, new { head.Status }, new { Status = ExpenseStatus.Cancelled, reason });
            });
        }
        else if (head.Status == ExpenseStatus.Approved)
        {
            await rules.EnsureAccessAsync(head.ProjectId, Permissions.Finance.PayableManage);
            await db.InTransactionAsync(async () =>
            {
                var locked = (await repo.HeadAsync(me.TenantId, id, forUpdate: true))!;
                if (locked.Status != ExpenseStatus.Approved) throw new ConflictException("Phiếu vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
                if (!await finance.CancelPayableAsync(locked.PayableId!.Value, me.UserId))
                    throw new BusinessRuleException("PAYABLE_IN_USE", "Công nợ của phiếu đã được lên kế hoạch chi hoặc thanh toán – không thể hủy phiếu.");
                if (locked.ProjectId is not null) await ledger.ReverseAsync(locked.CompanyId, Ledger.SourceExpense, id, $"Hủy phiếu chi phí {locked.RequestNo}: {reason}");
                if (!await repo.SetStatusAsync(id, ExpenseStatus.Approved, ExpenseStatus.Cancelled, me.UserId, reason))
                    throw new ConflictException("Phiếu vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
                await audit.WriteAsync("CANCEL", Entity, id, new { head.Status }, new { Status = ExpenseStatus.Cancelled, reason, locked.PayableId });
            });
        }
        else
            throw new BusinessRuleException("INVALID_STATUS", head.Status == ExpenseStatus.PendingApproval
                ? "Phiếu đang chờ duyệt – rút lại trong quy trình phê duyệt."
                : "Phiếu đã kết thúc – không thể hủy.");
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    /// <summary>A draft (new, or returned / withdrawn in the workflow) may be changed by its writer or by payables. Rejected is final.</summary>
    private async Task<ExpenseHeadRow> EditableAsync(long id)
    {
        var head = await HeadAsync(id, Permissions.Finance.ExpenseCreate);
        if (head.Status != ExpenseStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa, trình duyệt hoặc hủy phiếu ở trạng thái Nháp.");
        if (head.CreatedBy != me.UserId && !me.IsTenantAdmin && !await authz.HasPermissionAsync(Permissions.Finance.PayableManage))
            throw new ForbiddenException("Chỉ người lập phiếu hoặc kế toán công nợ được sửa phiếu này.");
        return head;
    }

    private async Task<ExpenseHeadRow> HeadAsync(long id, string permission)
    {
        var head = await repo.HeadAsync(me.TenantId, id);
        if (head is null || head.CompanyId != me.CompanyId) throw new NotFoundException("Phiếu yêu cầu thanh toán chi phí", id);
        await rules.EnsureAccessAsync(head.ProjectId, permission, id);
        return head;
    }

    private static string Truncate(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";
}

/// <summary>Checks shared by the service and the approval handler.</summary>
public sealed class ExpenseRules(IExpenseRequestRepository repo, IAcceptanceRepository projects, IContractRepository partners, IAdminRepository admin,
    FinanceAccess access, IAuthorizationService authz, ICurrentUser me, IClock clock)
{
    /// <summary>Project requests follow the project scope; company-level ones need company-wide scope (403 when creating, 404 for an existing one).</summary>
    public async Task EnsureAccessAsync(long? projectId, string permission, long id = 0)
    {
        if (projectId is null && id == 0)
        {
            await authz.EnsurePermissionAsync(permission);
            var scope = await authz.GetProjectScopeAsync(permission);
            if (!scope.All && !scope.CompanyIds.Contains(me.CompanyId))
                throw new ForbiddenException("Chi phí chung của công ty (không thuộc dự án) cần quyền phạm vi toàn công ty.");
            return;
        }
        await access.EnsureAsync(projectId, permission, "Phiếu yêu cầu thanh toán chi phí", id);
    }

    /// <summary>Validates and normalises an input. Must run inside the write transaction (the invoice check takes locks).</summary>
    public async Task<CleanExpenseRequest> PrepareAsync(ExpenseRequestInput i, long? requestId)
    {
        if (i.ProjectId is { } pid)
        {
            var status = await projects.ProjectStatusAsync(me.TenantId, me.CompanyId, pid) ?? throw ValidationException.For("projectId", "Dự án không tồn tại.");
            if (status is not (ProjectStatus.Active or ProjectStatus.Planning or ProjectStatus.OnHold or ProjectStatus.Completed))
                throw new BusinessRuleException("PROJECT_NOT_OPEN", "Dự án đã đóng – không ghi nhận chi phí mới.");
        }
        var partner = await partners.PartnerAsync(me.TenantId, i.PartnerId) ?? throw ValidationException.For("partnerId", "Đơn vị nhận tiền không tồn tại.");
        if (partner.Status != "ACTIVE") throw ValidationException.For("partnerId", $"'{partner.PartnerName}' không hoạt động.");
        if (i.Category is null || !ExpenseCategory.All.Contains(i.Category)) throw ValidationException.For("category", "Chọn loại chi phí.");
        if (i.CostCodeId is { } cc && !await repo.CostCodeUsableAsync(me.TenantId, cc)) throw ValidationException.For("costCodeId", "Mã chi phí không hợp lệ.");
        var today = clock.Today;
        var requestDate = i.RequestDate ?? today;
        if (requestDate > today) throw ValidationException.For("requestDate", "Ngày đề nghị không được ở tương lai.");
        var expenseDate = i.ExpenseDate ?? i.InvoiceDate ?? requestDate;
        if (expenseDate > today) throw ValidationException.For("expenseDate", "Ngày phát sinh chi phí không được ở tương lai.");
        if (i.ProjectId is not null && await admin.IsDateInClosedPeriodAsync(me.TenantId, me.CompanyId, expenseDate))
            throw new BusinessRuleException("PERIOD_CLOSED", $"Ngày phát sinh {expenseDate:dd/MM/yyyy} thuộc kỳ kế toán đã khóa sổ.");
        if (i.PeriodFrom is { } pf && i.PeriodTo is { } pt && pf > pt) throw ValidationException.For("periodTo", "Kỳ sử dụng: ngày kết thúc phải sau ngày bắt đầu.");
        if (i.DueDate is { } due && due < requestDate) throw ValidationException.For("dueDate", "Hạn thanh toán phải từ ngày đề nghị.");
        var no = AdminService.Optional(i.InvoiceNo, "invoiceNo", 50);
        var series = no is null ? null : AdminService.Optional(i.InvoiceSeries, "invoiceSeries", 20);
        var invoiceDate = no is null ? null : i.InvoiceDate;
        if (no is null && (!string.IsNullOrWhiteSpace(i.InvoiceSeries) || i.InvoiceDate is not null))
            throw ValidationException.For("invoiceNo", "Nhập số hóa đơn khi có ký hiệu hoặc ngày hóa đơn.");
        if (invoiceDate is { } d && d > today) throw ValidationException.For("invoiceDate", "Ngày hóa đơn không được ở tương lai.");
        var description = AdminService.Required(i.Description, "description", 1000);
        if (i.SubtotalAmount <= 0) throw ValidationException.For("subtotalAmount", "Số tiền trước thuế phải > 0.");
        if (i.VatAmount < 0 || i.VatAmount > i.SubtotalAmount) throw ValidationException.For("vatAmount", "Tiền thuế GTGT không hợp lệ.");
        if (Math.Round(i.SubtotalAmount, 0) != i.SubtotalAmount || Math.Round(i.VatAmount, 0) != i.VatAmount)
            throw ValidationException.For("subtotalAmount", "Số tiền tính bằng đồng (không có phần lẻ).");
        if (no is not null) await EnsureInvoiceFreeAsync(i.PartnerId, series, no, requestId);
        return new CleanExpenseRequest(i.ProjectId, i.PartnerId, i.Category, i.CostCodeId, requestDate, expenseDate, i.PeriodFrom, i.PeriodTo, i.DueDate, series, no,
            invoiceDate, description, i.SubtotalAmount, i.VatAmount);
    }

    /// <summary>At submission and approval: the bill is still not used elsewhere and the expense date is still in an open period.</summary>
    public async Task RecheckAsync(ExpenseHeadRow head)
    {
        if (head.InvoiceNo is { } no) await EnsureInvoiceFreeAsync(head.PartnerId, head.InvoiceSeries, no, head.Id);
        if (head.ProjectId is not null && await admin.IsDateInClosedPeriodAsync(me.TenantId, head.CompanyId, head.ExpenseDate))
            throw new BusinessRuleException("PERIOD_CLOSED", $"Ngày phát sinh {head.ExpenseDate:dd/MM/yyyy} thuộc kỳ kế toán đã khóa sổ – trả lại phiếu để sửa ngày.");
    }

    private async Task EnsureInvoiceFreeAsync(long partnerId, string? series, string no, long? requestId)
    {
        if (await repo.InvoiceInUseAsync(me.TenantId, partnerId, series, no, requestId) is { } where)
            throw new ConflictException($"Hóa đơn {(series is null ? "" : series + "/")}{no} của đơn vị này đã có trong {where} – không thanh toán trùng.",
                "DUPLICATE_INVOICE");
    }
}

/// <summary>Approval of an expense request: EXPENSE payable + (project) INCURRED cost posting at the expense date. Re-checked first.</summary>
public sealed class ExpenseRequestHandler(IExpenseRequestRepository repo, IFinanceRepository finance, ExpenseRules rules, IAuditService audit, ICurrentUser me,
    INumberingService numbering, IAuthorizationService authz, INotificationService notifications, LedgerPoster ledger, IClock clock) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.ExpenseRequest;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        var r = await repo.HeadAsync(me.TenantId, documentId);
        if (r is null || r.CompanyId != me.CompanyId) return false;
        if (!await authz.HasPermissionAsync(Permissions.Finance.ExpenseView)) return false;
        try { await rules.EnsureAccessAsync(r.ProjectId, Permissions.Finance.ExpenseView, r.Id); return true; }
        catch (AppException) { return false; }
    }

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        var head = await repo.HeadAsync(me.TenantId, instance.DocumentId, forUpdate: true)
                   ?? throw new NotFoundException("Phiếu yêu cầu thanh toán chi phí", instance.DocumentId);
        if (head.Status != ExpenseStatus.PendingApproval) throw new BusinessRuleException("INVALID_STATUS", "Phiếu không ở trạng thái chờ duyệt.");
        await rules.RecheckAsync(head);
        var no = await numbering.NextAsync("PAYABLE", "CNPT");
        var invoice = head.InvoiceNo is null ? "" : $", HĐ {(head.InvoiceSeries is null ? "" : head.InvoiceSeries + "/")}{head.InvoiceNo}";
        var text = $"Chi phí {head.RequestNo}{invoice}: {head.Description}";
        var payableId = await finance.InsertPayableAsync(me.TenantId, head.CompanyId, no, new PayableNew(head.PartnerId, head.ProjectId, null, "EXPENSE", null, null,
            null, text.Length <= 1000 ? text : text[..1000], head.TotalAmount, head.DueDate ?? clock.Today), me.UserId);
        await repo.LinkPayableAsync(payableId, head.Id);
        if (head.ProjectId is { } projectId)
            await ledger.PostAtAsync(me.TenantId, head.CompanyId, head.ExpenseDate, [new LedgerPosting(projectId, Ledger.Cost, Ledger.Incurred, head.CostCodeId,
                head.PartnerId, head.SubtotalAmount, Ledger.SourceExpense, head.Id, 0, $"Chi phí {head.RequestNo}{invoice}")]);
        await repo.SetApprovedAsync(head.Id, payableId, me.UserId);
        await audit.WriteAsync("APPROVE", ExpenseRequestService.Entity, head.Id, new { head.Status },
            new { Status = ExpenseStatus.Approved, head.TotalAmount, payableId, no, WorkflowInstanceId = instance.Id });
        if (head.CreatedBy is { } creator)
            await notifications.NotifyAsync(me.TenantId, [creator], "FINANCE", $"Phiếu chi phí {head.RequestNo} đã được duyệt",
                "Kế toán đưa khoản chi vào kế hoạch thanh toán.", ExpenseRequestService.Entity, head.Id);
    }

    public async Task OnRejectedAsync(InstanceRow instance)
    {
        var head = await repo.HeadAsync(me.TenantId, instance.DocumentId, forUpdate: true)
                   ?? throw new NotFoundException("Phiếu yêu cầu thanh toán chi phí", instance.DocumentId);
        await repo.SetStatusAsync(head.Id, ExpenseStatus.PendingApproval, ExpenseStatus.Rejected, me.UserId);
        await audit.WriteAsync("WORKFLOW_REJECTED", ExpenseRequestService.Entity, head.Id, new { head.Status },
            new { Status = ExpenseStatus.Rejected, WorkflowInstanceId = instance.Id });
        if (head.CreatedBy is { } creator)
            await notifications.NotifyAsync(me.TenantId, [creator], "FINANCE", $"Phiếu chi phí {head.RequestNo} bị từ chối", null, ExpenseRequestService.Entity, head.Id);
    }

    public Task OnReturnedAsync(InstanceRow instance) => BackToDraftAsync(instance, "RETURNED");
    public Task OnCancelledAsync(InstanceRow instance) => BackToDraftAsync(instance, "CANCELLED");

    private async Task BackToDraftAsync(InstanceRow instance, string outcome)
    {
        var head = await repo.HeadAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Phiếu yêu cầu thanh toán chi phí", instance.DocumentId);
        await repo.SetStatusAsync(head.Id, ExpenseStatus.PendingApproval, ExpenseStatus.Draft, me.UserId);
        await audit.WriteAsync("WORKFLOW_" + outcome, ExpenseRequestService.Entity, head.Id, new { head.Status },
            new { Status = ExpenseStatus.Draft, WorkflowInstanceId = instance.Id });
    }
}
