using System.Globalization;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Purchasing;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

public sealed record PlanListItem(long Id, string PlanNo, int WeekYear, int WeekNo, DateOnly WeekStart, DateOnly WeekEnd, decimal TotalProposed,
    decimal TotalApproved, decimal PaidAmount, int LineCount, string Status, DateTime CreatedAt, string? CreatedByName);
public sealed record PlanLineDto(long Id, int LineNo, long PayableId, string PayableNo, long PartnerId, string PartnerName, long? ProjectId, string? ProjectCode,
    string? ContractNo, string Description, decimal OpenAmountSnapshot, decimal ProposedAmount, decimal? ApprovedAmount, DateOnly DueDate, string Priority,
    long? SourceBankAccountId, string? SourceBankCode, string Status, long? OrderId, string? OrderNo, string? OrderStatus, decimal PaidAmount);
public sealed record PlanDetail(long Id, string PlanNo, int WeekYear, int WeekNo, DateOnly WeekStart, DateOnly WeekEnd, decimal TotalProposed,
    decimal TotalApproved, string? Note, long? WorkflowInstanceId, DateTime? ApprovedAt, string Status, string RowVersion, DateTime CreatedAt, long? CreatedBy,
    string? CreatedByName, string CurrencyCode, decimal AvailableCash, decimal CommittedElsewhere, IReadOnlyList<PlanLineDto> Lines);
public sealed record PlanInput(DateOnly WeekDate, string? Note);
public sealed record PlanLineInput(long PayableId, decimal Amount, string? Priority, long? SourceBankAccountId, string? Description);
public sealed record PlanLineUpdate(decimal Amount, string? Priority, long? SourceBankAccountId);
public sealed record LineApprovalInput(decimal ApprovedAmount);

public sealed class PaymentOrderQuery : ListQuery
{
    public long? PlanId { get; set; }
    public long? BankAccountId { get; set; }
}
public sealed record PaymentOrderDto(long Id, string OrderNo, long PlanId, string PlanNo, long PlanLineId, long PayableId, string PayableNo, long PartnerId,
    string PartnerName, string? PartnerBankAccount, long BankAccountId, string BankAccountCode, string BankName, decimal Amount, string? BankReference,
    DateTime? SentAt, DateTime? ConfirmedAt, string? ConfirmedByName, string? FailureReason, string? VoucherNo, DateOnly? VoucherDate, string? ProjectCode,
    string Description, string Status, DateTime CreatedAt, long? CreatedBy, string? CreatedByName);
public sealed record CreateOrderInput(long? BankAccountId);
public sealed record ConfirmOrderInput(string BankReference, DateOnly? PaidDate);

public sealed record PlanRow(long Id, long CompanyId, string PlanNo, int WeekYear, int WeekNo, DateOnly WeekStart, DateOnly WeekEnd, decimal TotalProposed,
    decimal TotalApproved, string Status, long? CreatedBy);
public sealed record PlanLineRow(long Id, long PlanId, int LineNo, long PayableId, long PartnerId, long? ProjectId, decimal ProposedAmount, decimal? ApprovedAmount,
    string Priority, long? SourceBankAccountId, string Status);
public sealed record OrderRow(long Id, long CompanyId, string OrderNo, long PlanLineId, long PayableId, long PartnerId, long BankAccountId, decimal Amount,
    string Status, long? CreatedBy);

public interface IPaymentRepository
{
    Task<PagedResult<PlanListItem>> ListPlansAsync(long tenantId, long companyId, ListQuery q);
    Task<PlanRow?> PlanAsync(long tenantId, long id, bool forUpdate = false);
    Task<PlanDetail?> GetPlanAsync(long tenantId, long id, decimal availableCash, decimal committedElsewhere, string currencyCode);
    Task<bool> WeekTakenAsync(long companyId, int year, int week);
    Task<long> InsertPlanAsync(long tenantId, long companyId, string no, int year, int week, DateOnly start, DateOnly end, string? note, long userId);
    Task UpdatePlanNoteAsync(long id, string? note, long userId);
    Task<IReadOnlyList<PlanLineRow>> PlanLinesAsync(long planId, bool forUpdate = false);
    Task<PlanLineRow?> PlanLineAsync(long lineId, bool forUpdate = false);
    Task<long> InsertPlanLineAsync(long tenantId, long planId, PayableRow p, decimal amount, string priority, long? bankAccountId, string description, long userId);
    Task UpdatePlanLineAsync(long lineId, decimal amount, string priority, long? bankAccountId, long userId);
    Task DeletePlanLineAsync(long lineId);
    Task SetLineApprovedAmountAsync(long lineId, decimal? amount, long userId);
    Task SetLineStatusAsync(long lineId, string status, long userId);
    Task RecalcPlanAsync(long planId, long userId);
    Task SetPlanStatusAsync(long id, string status, long userId);
    Task SetPlanWorkflowAsync(long id, long instanceId, long userId);
    /// <summary>Approved plan lines (other plans) that have no payment order in progress or confirmed yet: cash already promised.</summary>
    Task<decimal> ApprovedUnorderedAsync(long companyId, long? excludePlanId);
    Task<string> BaseCurrencyAsync(long companyId);

    Task<PagedResult<PaymentOrderDto>> ListOrdersAsync(long tenantId, long companyId, PaymentOrderQuery q);
    Task<OrderRow?> OrderAsync(long tenantId, long id, bool forUpdate = false);
    Task<PaymentOrderDto?> GetOrderAsync(long tenantId, long id);
    Task<OrderRow?> LiveOrderOfLineAsync(long lineId);
    Task<long?> PartnerDefaultBankAccountAsync(long partnerId);
    Task<long> InsertOrderAsync(long tenantId, long companyId, string no, PlanLineRow line, long? partnerBankAccountId, long bankAccountId, decimal amount, long userId);
    Task SetOrderSentAsync(long id, long userId);
    Task SetOrderConfirmedAsync(long id, string bankReference, long userId);
    Task SetOrderEndedAsync(long id, string status, string? reason, long userId);
    Task<long> InsertVoucherAsync(long tenantId, long companyId, string no, long orderId, DateOnly date, decimal amount, string description, long userId);
}

/// <summary>
/// Weekly payment plan (kế hoạch thanh toán tuần). Lines come from open payables; adding a line reserves the amount on the payable
/// (Paid + Scheduled ≤ Amount, enforced by a CHECK constraint and an atomic guarded update), so the same debt can never be planned twice.
/// Approvers may lower line amounts while the plan is pending; approval (workflow PAYMENT_PLAN) is refused if the approved total exceeds the cash available
/// on the bank accounts (balance − minimum balance − orders not yet confirmed − other approved, not yet ordered lines).
/// </summary>
public sealed class PaymentPlanService(IPaymentRepository repo, IFinanceRepository finance, ICurrentUser me, IAuthorizationService authz, IDbSession db,
    IAuditService audit, INumberingService numbering, WorkflowService workflow, IClock clock, SupplierAdvanceGuard advances)
{
    public static readonly string[] Priorities = ["CRITICAL", "HIGH", "NORMAL", "LOW"];

    public async Task<PagedResult<PlanListItem>> ListAsync(ListQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.PlanView);
        if (q.Status is not null && !PaymentPlanStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        return await repo.ListPlansAsync(me.TenantId, me.CompanyId, q);
    }

    public async Task<PlanDetail> GetAsync(long id)
    {
        await PlanAsync(id, Permissions.Payment.PlanView);
        return await DetailAsync(id);
    }

    public async Task<PlanDetail> CreateAsync(PlanInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.PlanManage);
        var year = ISOWeek.GetYear(input.WeekDate.ToDateTime(TimeOnly.MinValue));
        var week = ISOWeek.GetWeekOfYear(input.WeekDate.ToDateTime(TimeOnly.MinValue));
        var start = DateOnly.FromDateTime(ISOWeek.ToDateTime(year, week, DayOfWeek.Monday));
        if (start.AddDays(6) < clock.Today) throw ValidationException.For("weekDate", "Không lập kế hoạch cho tuần đã qua.");
        var note = AdminService.Optional(input.Note, "note", 2000);
        var id = await db.InTransactionAsync(async () =>
        {
            if (await repo.WeekTakenAsync(me.CompanyId, year, week))
                throw new ConflictException($"Đã có kế hoạch thanh toán tuần {week}/{year}.", "PLAN_WEEK_EXISTS");
            var no = await numbering.NextAsync("PAYMENT_PLAN", "KHTT");
            var newId = await repo.InsertPlanAsync(me.TenantId, me.CompanyId, no, year, week, start, start.AddDays(6), note, me.UserId);
            await audit.WriteAsync("CREATE", "pay.PaymentPlan", newId, null, new { year, week, start });
            return newId;
        });
        return await DetailAsync(id);
    }

    public async Task<PlanDetail> UpdateNoteAsync(long id, string? note)
    {
        await EditableAsync(id);
        await db.InTransactionAsync(async () =>
        {
            await repo.UpdatePlanNoteAsync(id, AdminService.Optional(note, "note", 2000), me.UserId);
            await audit.WriteAsync("UPDATE", "pay.PaymentPlan", id, null, new { note });
        });
        return await DetailAsync(id);
    }

    public async Task<PlanDetail> AddLineAsync(long id, PlanLineInput input)
    {
        await EditableAsync(id);
        var priority = input.Priority ?? "NORMAL";
        if (!Priorities.Contains(priority)) throw ValidationException.For("priority", "Mức ưu tiên không hợp lệ.");
        if (input.Amount <= 0) throw ValidationException.For("amount", "Số tiền đề xuất phải > 0.");
        await db.InTransactionAsync(async () =>
        {
            await repo.PlanAsync(me.TenantId, id, forUpdate: true);
            var order = await advances.LockOrderAsync(input.PayableId);
            var p = await finance.PayableAsync(me.TenantId, input.PayableId, forUpdate: true);
            if (p is null || p.CompanyId != me.CompanyId) throw ValidationException.For("payableId", "Công nợ không tồn tại.");
            if (p.ProjectId is { } pid) await authz.EnsureProjectAccessAsync(pid, Permissions.Payment.PlanManage);
            if (p.Status is PayableStatus.Paid or PayableStatus.Cancelled) throw new BusinessRuleException("PAYABLE_CLOSED", "Công nợ đã thanh toán đủ hoặc đã hủy.");
            if ((await repo.PlanLinesAsync(id)).Any(l => l.PayableId == p.Id))
                throw new ConflictException("Công nợ đã có trong kế hoạch này.", "PAYABLE_ALREADY_PLANNED");
            if (input.Amount > p.Unscheduled)
                throw new BusinessRuleException("PAYABLE_OVER_SCHEDULED",
                    $"Số tiền vượt phần chưa lên kế hoạch của công nợ {p.PayableNo} (còn {p.Unscheduled:N0}) – không thể chi trùng.");
            await advances.EnsureAsync(order, p, input.Amount);
            if (input.SourceBankAccountId is { } bank) await EnsureBankAsync(bank);
            if (!await finance.AdjustPayableAsync(p.Id, input.Amount, 0, me.UserId))
                throw new ConflictException("Công nợ vừa được lên kế hoạch ở nơi khác. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            var description = AdminService.Optional(input.Description, "description", 1000) ?? p.Description;
            var lineId = await repo.InsertPlanLineAsync(me.TenantId, id, p, input.Amount, priority, input.SourceBankAccountId, description, me.UserId);
            await repo.RecalcPlanAsync(id, me.UserId);
            await audit.WriteAsync("ADD_LINE", "pay.PaymentPlan", id, null, new { lineId, p.PayableNo, input.Amount, priority });
        });
        return await DetailAsync(id);
    }

    public async Task<PlanDetail> UpdateLineAsync(long id, long lineId, PlanLineUpdate input)
    {
        await EditableAsync(id);
        var priority = input.Priority ?? "NORMAL";
        if (!Priorities.Contains(priority)) throw ValidationException.For("priority", "Mức ưu tiên không hợp lệ.");
        if (input.Amount <= 0) throw ValidationException.For("amount", "Số tiền đề xuất phải > 0.");
        await db.InTransactionAsync(async () =>
        {
            await repo.PlanAsync(me.TenantId, id, forUpdate: true);
            var line = await repo.PlanLineAsync(lineId, forUpdate: true);
            if (line is null || line.PlanId != id) throw new NotFoundException("Dòng kế hoạch", lineId);
            if (input.SourceBankAccountId is { } bank) await EnsureBankAsync(bank);
            var delta = input.Amount - line.ProposedAmount;
            if (delta > 0 && await advances.LockOrderAsync(line.PayableId) is { } order)
                await advances.EnsureAsync(order, (await finance.PayableAsync(me.TenantId, line.PayableId))!, delta);
            if (delta != 0 && !await finance.AdjustPayableAsync(line.PayableId, delta, 0, me.UserId))
                throw new BusinessRuleException("PAYABLE_OVER_SCHEDULED", "Số tiền vượt phần chưa lên kế hoạch của công nợ – không thể chi trùng.");
            await repo.UpdatePlanLineAsync(lineId, input.Amount, priority, input.SourceBankAccountId, me.UserId);
            await repo.RecalcPlanAsync(id, me.UserId);
            await audit.WriteAsync("UPDATE_LINE", "pay.PaymentPlan", id, new { line.ProposedAmount, line.Priority }, new { lineId, input.Amount, priority });
        });
        return await DetailAsync(id);
    }

    /// <summary>Removes a draft line (never paid, never approved) and releases its reservation on the payable.</summary>
    public async Task<PlanDetail> RemoveLineAsync(long id, long lineId)
    {
        await EditableAsync(id);
        await db.InTransactionAsync(async () =>
        {
            await repo.PlanAsync(me.TenantId, id, forUpdate: true);
            var line = await repo.PlanLineAsync(lineId, forUpdate: true);
            if (line is null || line.PlanId != id) throw new NotFoundException("Dòng kế hoạch", lineId);
            if (!await finance.AdjustPayableAsync(line.PayableId, -line.ProposedAmount, 0, me.UserId))
                throw new ConflictException("Công nợ vừa thay đổi. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.DeletePlanLineAsync(lineId);
            await repo.RecalcPlanAsync(id, me.UserId);
            await audit.WriteAsync("REMOVE_LINE", "pay.PaymentPlan", id, null, new { lineId, line.PayableId, line.ProposedAmount });
        });
        return await DetailAsync(id);
    }

    public async Task<PlanDetail> SubmitAsync(long id)
    {
        var plan = await EditableAsync(id);
        await db.InTransactionAsync(async () =>
        {
            var lines = await repo.PlanLinesAsync(id, forUpdate: true);
            if (lines.Count == 0) throw new BusinessRuleException("PLAN_EMPTY", "Kế hoạch chưa có khoản chi.");
            foreach (var l in lines) await repo.SetLineApprovedAmountAsync(l.Id, l.ProposedAmount, me.UserId);
            await repo.RecalcPlanAsync(id, me.UserId);
            var total = lines.Sum(l => l.ProposedAmount);
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.PaymentPlan, id, plan.PlanNo,
                $"Kế hoạch thanh toán tuần {plan.WeekNo}/{plan.WeekYear} ({plan.PlanNo})", total, null, null));
            await repo.SetPlanWorkflowAsync(id, instanceId, me.UserId);
            await audit.WriteAsync("SUBMIT", "pay.PaymentPlan", id, new { plan.Status }, new { Status = PaymentPlanStatus.PendingApproval, instanceId, total });
        });
        return await DetailAsync(id);
    }

    /// <summary>Approver lowers (or defers with 0) a line while the plan waits for approval. The plan's author cannot do this (four-eyes).</summary>
    public async Task<PlanDetail> SetApprovedAmountAsync(long id, long lineId, LineApprovalInput input)
    {
        var plan = await PlanAsync(id, Permissions.Payment.PlanApprove);
        if (plan.Status != PaymentPlanStatus.PendingApproval) throw new BusinessRuleException("INVALID_STATUS", "Kế hoạch không ở trạng thái chờ duyệt.");
        if (plan.CreatedBy == me.UserId) throw new ForbiddenException("Người lập kế hoạch không tự điều chỉnh số tiền duyệt.");
        await db.InTransactionAsync(async () =>
        {
            await repo.PlanAsync(me.TenantId, id, forUpdate: true);
            var line = await repo.PlanLineAsync(lineId, forUpdate: true);
            if (line is null || line.PlanId != id) throw new NotFoundException("Dòng kế hoạch", lineId);
            if (input.ApprovedAmount < 0 || input.ApprovedAmount > line.ProposedAmount)
                throw ValidationException.For("approvedAmount", $"Số tiền duyệt từ 0 đến số đề xuất ({line.ProposedAmount:N0}).");
            await repo.SetLineApprovedAmountAsync(lineId, input.ApprovedAmount, me.UserId);
            await repo.RecalcPlanAsync(id, me.UserId);
            await audit.WriteAsync("ADJUST_APPROVAL", "pay.PaymentPlan", id, new { lineId, line.ApprovedAmount }, new { lineId, input.ApprovedAmount });
        });
        return await DetailAsync(id);
    }

    public async Task<PlanDetail> CancelAsync(long id)
    {
        var plan = await EditableAsync(id);
        await db.InTransactionAsync(async () =>
        {
            foreach (var l in await repo.PlanLinesAsync(id, forUpdate: true))
            {
                if (!await finance.AdjustPayableAsync(l.PayableId, -l.ProposedAmount, 0, me.UserId))
                    throw new ConflictException("Công nợ vừa thay đổi. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
                await repo.SetLineStatusAsync(l.Id, "CANCELLED", me.UserId);
            }
            await repo.SetPlanStatusAsync(id, PaymentPlanStatus.Cancelled, me.UserId);
            await audit.WriteAsync("CANCEL", "pay.PaymentPlan", id, new { plan.Status }, new { Status = PaymentPlanStatus.Cancelled });
        });
        return await DetailAsync(id);
    }

    /// <summary>Closes an approved / executing plan: approved lines without a confirmed payment are cancelled and their reservation released.</summary>
    public async Task<PlanDetail> CloseAsync(long id)
    {
        var plan = await PlanAsync(id, Permissions.Payment.PlanManage);
        if (plan.Status is not (PaymentPlanStatus.Approved or PaymentPlanStatus.Executing))
            throw new BusinessRuleException("INVALID_STATUS", "Chỉ đóng kế hoạch đã duyệt / đang thực hiện.");
        await db.InTransactionAsync(async () =>
        {
            await repo.PlanAsync(me.TenantId, id, forUpdate: true);
            var released = 0m;
            foreach (var l in (await repo.PlanLinesAsync(id, forUpdate: true)).Where(l => l.Status == "APPROVED"))
            {
                if (await repo.LiveOrderOfLineAsync(l.Id) is { } order)
                    throw new BusinessRuleException("ORDER_PENDING", $"Lệnh chi {order.OrderNo} chưa được xác nhận / hủy – không thể đóng kế hoạch.");
                var amount = l.ApprovedAmount ?? 0;
                if (amount > 0 && !await finance.AdjustPayableAsync(l.PayableId, -amount, 0, me.UserId))
                    throw new ConflictException("Công nợ vừa thay đổi. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
                await repo.SetLineStatusAsync(l.Id, "CANCELLED", me.UserId);
                released += amount;
            }
            await repo.SetPlanStatusAsync(id, PaymentPlanStatus.Closed, me.UserId);
            await audit.WriteAsync("CLOSE", "pay.PaymentPlan", id, new { plan.Status }, new { Status = PaymentPlanStatus.Closed, released });
        });
        return await DetailAsync(id);
    }

    internal static async Task<(decimal Available, decimal Elsewhere, string Currency)> CashAsync(IPaymentRepository repo, IFinanceRepository finance,
        long tenantId, long companyId, long? planId)
    {
        var currency = await repo.BaseCurrencyAsync(companyId);
        return (await finance.AvailableCashAsync(tenantId, companyId, currency), await repo.ApprovedUnorderedAsync(companyId, planId), currency);
    }

    private async Task<PlanDetail> DetailAsync(long id)
    {
        var (available, elsewhere, currency) = await CashAsync(repo, finance, me.TenantId, me.CompanyId, id);
        return (await repo.GetPlanAsync(me.TenantId, id, available, elsewhere, currency))!;
    }

    private async Task EnsureBankAsync(long bankAccountId)
    {
        var b = await finance.BankAccountAsync(me.TenantId, bankAccountId);
        if (b is null || b.CompanyId != me.CompanyId || b.Status != "ACTIVE") throw ValidationException.For("sourceBankAccountId", "Tài khoản chi không hợp lệ.");
    }

    private async Task<PlanRow> PlanAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var row = await repo.PlanAsync(me.TenantId, id);
        if (row is null || row.CompanyId != me.CompanyId) throw new NotFoundException("Kế hoạch thanh toán", id);
        return row;
    }

    private async Task<PlanRow> EditableAsync(long id)
    {
        var row = await PlanAsync(id, Permissions.Payment.PlanManage);
        if (row.Status != PaymentPlanStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa kế hoạch ở trạng thái Nháp.");
        return row;
    }
}

/// <summary>
/// PAYMENT_PLAN approval: approved amounts are fixed (0 = deferred), the reservation of each payable is reduced to the approved amount and the plan is
/// refused when the approved total exceeds the cash available.
/// </summary>
public sealed class PaymentPlanHandler(IPaymentRepository repo, IFinanceRepository finance, IAuditService audit, ICurrentUser me,
    INotificationService notifications) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.PaymentPlan;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        var p = await repo.PlanAsync(me.TenantId, documentId);
        return p is not null && p.CompanyId == me.CompanyId;
    }

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        var plan = await repo.PlanAsync(me.TenantId, instance.DocumentId, forUpdate: true) ?? throw new NotFoundException("Kế hoạch thanh toán", instance.DocumentId);
        if (plan.Status != PaymentPlanStatus.PendingApproval) throw new BusinessRuleException("INVALID_STATUS", "Kế hoạch không ở trạng thái chờ duyệt.");
        var lines = await repo.PlanLinesAsync(plan.Id, forUpdate: true);
        var total = lines.Sum(l => l.ApprovedAmount ?? l.ProposedAmount);
        var (available, elsewhere, currency) = await PaymentPlanService.CashAsync(repo, finance, me.TenantId, plan.CompanyId, plan.Id);
        if (total > available - elsewhere)
            throw new BusinessRuleException("INSUFFICIENT_FUNDS",
                $"Tổng chi duyệt {total:N0} {currency} vượt số dư khả dụng {available - elsewhere:N0} {currency} (đã trừ số dư tối thiểu, lệnh chi chưa xác nhận " +
                "và các khoản đã duyệt ở kế hoạch khác). Giảm số tiền duyệt hoặc hoãn bớt khoản chi.");
        foreach (var l in lines)
        {
            var approved = l.ApprovedAmount ?? l.ProposedAmount;
            var release = l.ProposedAmount - approved;
            if (release > 0 && !await finance.AdjustPayableAsync(l.PayableId, -release, 0, me.UserId))
                throw new ConflictException("Công nợ vừa thay đổi. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.SetLineApprovedAmountAsync(l.Id, approved, me.UserId);
            await repo.SetLineStatusAsync(l.Id, approved > 0 ? "APPROVED" : "DEFERRED", me.UserId);
        }
        await repo.RecalcPlanAsync(plan.Id, me.UserId);
        await repo.SetPlanStatusAsync(plan.Id, PaymentPlanStatus.Approved, me.UserId);
        await audit.WriteAsync("APPROVE", "pay.PaymentPlan", plan.Id, new { plan.Status }, new { Status = PaymentPlanStatus.Approved, total, available, elsewhere, WorkflowInstanceId = instance.Id });
        if (plan.CreatedBy is { } creator)
            await notifications.NotifyAsync(me.TenantId, [creator], "PAYMENT_PLAN", $"Kế hoạch thanh toán {plan.PlanNo} đã được duyệt", null, "pay.PaymentPlan", plan.Id);
    }

    public async Task OnRejectedAsync(InstanceRow instance)
    {
        var plan = await repo.PlanAsync(me.TenantId, instance.DocumentId, forUpdate: true) ?? throw new NotFoundException("Kế hoạch thanh toán", instance.DocumentId);
        foreach (var l in await repo.PlanLinesAsync(plan.Id, forUpdate: true))
        {
            if (!await finance.AdjustPayableAsync(l.PayableId, -l.ProposedAmount, 0, me.UserId))
                throw new ConflictException("Công nợ vừa thay đổi. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.SetLineStatusAsync(l.Id, "REJECTED", me.UserId);
        }
        await repo.SetPlanStatusAsync(plan.Id, PaymentPlanStatus.Rejected, me.UserId);
        await audit.WriteAsync("WORKFLOW_REJECTED", "pay.PaymentPlan", plan.Id, new { plan.Status }, new { Status = PaymentPlanStatus.Rejected, WorkflowInstanceId = instance.Id });
    }

    public Task OnReturnedAsync(InstanceRow instance) => BackToDraftAsync(instance, "RETURNED");
    public Task OnCancelledAsync(InstanceRow instance) => BackToDraftAsync(instance, "CANCELLED");

    private async Task BackToDraftAsync(InstanceRow instance, string outcome)
    {
        var plan = await repo.PlanAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Kế hoạch thanh toán", instance.DocumentId);
        foreach (var l in await repo.PlanLinesAsync(plan.Id)) await repo.SetLineApprovedAmountAsync(l.Id, null, me.UserId);
        await repo.RecalcPlanAsync(plan.Id, me.UserId);
        await repo.SetPlanStatusAsync(plan.Id, PaymentPlanStatus.Draft, me.UserId);
        await audit.WriteAsync("WORKFLOW_" + outcome, "pay.PaymentPlan", plan.Id, new { plan.Status }, new { Status = PaymentPlanStatus.Draft, WorkflowInstanceId = instance.Id });
    }
}

/// <summary>
/// Payment orders (lệnh chi). The system prepares the order; the transfer itself happens in the bank (internet banking or an authorised integration).
/// An order becomes CONFIRMED only when a user holding pay.order.confirm — not the one who created the order — records the bank's reference:
/// then a payment voucher, a bank transaction OUT, the payable's paid amount and a SETTLED cost posting are written in one transaction.
/// A plan line can have one live order at a time and an order is confirmed once (row lock + status check + unique indexes on order, voucher and bank reference).
/// </summary>
public sealed class PaymentOrderService(IPaymentRepository repo, IFinanceRepository finance, ICurrentUser me, IAuthorizationService authz, IDbSession db,
    IAuditService audit, INumberingService numbering, LedgerPoster ledger, IAdminRepository admin, IClock clock, SupplierAdvanceGuard advances,
    IdempotencyGuard idempotency)
{
    public async Task<PagedResult<PaymentOrderDto>> ListAsync(PaymentOrderQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.PlanView);
        if (q.Status is not null && !PaymentOrderStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        return await repo.ListOrdersAsync(me.TenantId, me.CompanyId, q);
    }

    public async Task<PaymentOrderDto> GetAsync(long id)
    {
        await OrderAsync(id, Permissions.Payment.PlanView);
        return (await repo.GetOrderAsync(me.TenantId, id))!;
    }

    /// <param name="idempotencyKey">Optional <c>Idempotency-Key</c> (M-18): a retried request returns the order created the first time.</param>
    public async Task<PaymentOrderDto> CreateAsync(long planId, long lineId, CreateOrderInput input, string? idempotencyKey = null)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.PlanManage);
        var request = new { planId, lineId, input };
        if (await idempotency.ReplayAsync(IdempotencyScopes.PaymentOrder, idempotencyKey, request) is { } replayed)
            return (await repo.GetOrderAsync(me.TenantId, replayed))!;
        var plan = await repo.PlanAsync(me.TenantId, planId);
        if (plan is null || plan.CompanyId != me.CompanyId) throw new NotFoundException("Kế hoạch thanh toán", planId);
        if (plan.Status is not (PaymentPlanStatus.Approved or PaymentPlanStatus.Executing))
            throw new BusinessRuleException("PLAN_NOT_APPROVED", "Chỉ lập lệnh chi từ kế hoạch đã được duyệt.");
        var id = await db.InTransactionAsync(async () =>
        {
            if (await idempotency.ClaimAsync(IdempotencyScopes.PaymentOrder, idempotencyKey, request) is { } existing) return existing;
            await repo.PlanAsync(me.TenantId, planId, forUpdate: true);
            var line = await repo.PlanLineAsync(lineId, forUpdate: true);
            if (line is null || line.PlanId != planId) throw new NotFoundException("Dòng kế hoạch", lineId);
            if (line.Status != "APPROVED") throw new BusinessRuleException("LINE_NOT_APPROVED", "Khoản chi không ở trạng thái đã duyệt (đã chi, hoãn hoặc hủy).");
            if (await repo.LiveOrderOfLineAsync(lineId) is { } live)
                throw new ConflictException($"Khoản chi đã có lệnh chi {live.OrderNo} đang xử lý – không thể chi trùng.", "ORDER_EXISTS");
            // BUG-KT-02: a supplier advance may have been paid after the plan was approved – the reservation must still leave room to recover it
            // (purchase order locked before the bank account)
            if (await advances.LockOrderAsync(line.PayableId) is { } po)
                await advances.EnsureAsync(po, (await finance.PayableAsync(me.TenantId, line.PayableId))!, 0);
            var bankId = input.BankAccountId ?? line.SourceBankAccountId ?? throw ValidationException.For("bankAccountId", "Chọn tài khoản chi.");
            var bank = await finance.BankAccountAsync(me.TenantId, bankId, forUpdate: true);
            if (bank is null || bank.CompanyId != me.CompanyId || bank.Status != "ACTIVE") throw ValidationException.For("bankAccountId", "Tài khoản chi không hợp lệ.");
            var amount = line.ApprovedAmount ?? 0;
            if (amount <= 0) throw new BusinessRuleException("LINE_NOT_APPROVED", "Khoản chi chưa có số tiền duyệt.");
            if (bank.Available < amount)
                throw new BusinessRuleException("INSUFFICIENT_FUNDS", $"Số dư khả dụng của {bank.AccountCode} ({bank.Available:N0}) không đủ cho lệnh chi {amount:N0}.");
            var no = await numbering.NextAsync("PAYMENT_ORDER", "LC");
            var orderId = await repo.InsertOrderAsync(me.TenantId, me.CompanyId, no, line, await repo.PartnerDefaultBankAccountAsync(line.PartnerId), bankId, amount, me.UserId);
            if (plan.Status == PaymentPlanStatus.Approved) await repo.SetPlanStatusAsync(planId, PaymentPlanStatus.Executing, me.UserId);
            await audit.WriteAsync("CREATE", "pay.PaymentOrder", orderId, null, new { planId, lineId, amount, bank.AccountCode, no });
            await idempotency.CompleteAsync(IdempotencyScopes.PaymentOrder, idempotencyKey, orderId);
            return orderId;
        });
        return (await repo.GetOrderAsync(me.TenantId, id))!;
    }

    /// <summary>Records that the order was handed to the bank (uploaded to internet banking). Money is NOT considered paid.</summary>
    public async Task<PaymentOrderDto> MarkSentAsync(long id)
    {
        var o = await OrderAsync(id, Permissions.Payment.PlanManage);
        if (o.Status != PaymentOrderStatus.Created) throw new BusinessRuleException("INVALID_STATUS", "Chỉ chuyển ngân hàng lệnh chi mới lập.");
        await db.InTransactionAsync(async () =>
        {
            var locked = (await repo.OrderAsync(me.TenantId, id, forUpdate: true))!;
            if (locked.Status != PaymentOrderStatus.Created) throw new ConflictException("Lệnh chi vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.SetOrderSentAsync(id, me.UserId);
            await audit.WriteAsync("SENT_TO_BANK", "pay.PaymentOrder", id, new { o.Status }, new { Status = PaymentOrderStatus.SentToBank });
        });
        return (await repo.GetOrderAsync(me.TenantId, id))!;
    }

    public async Task<PaymentOrderDto> ConfirmAsync(long id, ConfirmOrderInput input)
    {
        var o = await OrderAsync(id, Permissions.Payment.OrderConfirm);
        var reference = AdminService.Required(input.BankReference, "bankReference", 100);
        var date = input.PaidDate ?? clock.Today;
        if (date > clock.Today) throw ValidationException.For("paidDate", "Ngày chi không được ở tương lai.");
        if (o.CreatedBy == me.UserId) throw new ForbiddenException("Người lập lệnh chi không được tự xác nhận đã chi (nguyên tắc bốn mắt).");
        await db.InTransactionAsync(async () =>
        {
            var locked = (await repo.OrderAsync(me.TenantId, id, forUpdate: true))!;
            if (locked.Status == PaymentOrderStatus.Confirmed) throw new ConflictException("Lệnh chi đã được xác nhận trước đó – không ghi nhận lần hai.", "ALREADY_CONFIRMED");
            if (!PaymentOrderStatus.Pending.Contains(locked.Status)) throw new BusinessRuleException("INVALID_STATUS", "Lệnh chi đã thất bại hoặc bị hủy.");
            var line = (await repo.PlanLineAsync(locked.PlanLineId, forUpdate: true))!;
            if (line.Status != "APPROVED") throw new BusinessRuleException("LINE_NOT_APPROVED", "Khoản chi của lệnh không còn ở trạng thái đã duyệt.");
            var payable = (await finance.PayableAsync(me.TenantId, locked.PayableId, forUpdate: true))!;
            var bank = (await finance.BankAccountAsync(me.TenantId, locked.BankAccountId, forUpdate: true))!;
            if (bank.Status != "ACTIVE") throw new BusinessRuleException("BANK_ACCOUNT_CLOSED", "Tài khoản chi đã đóng.");
            if (date < bank.OpeningDate) throw ValidationException.For("paidDate", "Ngày chi trước ngày số dư đầu kỳ của tài khoản.");
            if (await admin.IsDateInClosedPeriodAsync(me.TenantId, me.CompanyId, date))
                throw new BusinessRuleException("PERIOD_CLOSED", $"Ngày {date:dd/MM/yyyy} thuộc kỳ kế toán đã khóa sổ.");
            if (bank.Balance < locked.Amount)
                throw new BusinessRuleException("INSUFFICIENT_BALANCE", $"Số dư sổ sách của {bank.AccountCode} ({bank.Balance:N0}) nhỏ hơn số tiền chi – ghi nhận các khoản thu còn thiếu trước.");
            if (await finance.ExternalRefExistsAsync(bank.Id, reference))
                throw new ConflictException($"Số tham chiếu ngân hàng '{reference}' đã được ghi nhận – không thể xác nhận trùng.", "DUPLICATE_BANK_REFERENCE");
            var voucherNo = await numbering.NextAsync("PAYMENT_VOUCHER", "PC");
            var voucherId = await repo.InsertVoucherAsync(me.TenantId, me.CompanyId, voucherNo, id, date, locked.Amount, $"Chi {payable.PayableNo}: {payable.Description}", me.UserId);
            await finance.InsertTransactionAsync(me.TenantId, me.CompanyId, new BankTxnNew(bank.Id, date, "OUT", locked.Amount,
                $"{locked.OrderNo} – {payable.Description}", null, reference, reference, "MANUAL", voucherId, null), me.UserId);
            if (!await finance.AdjustPayableAsync(payable.Id, -locked.Amount, locked.Amount, me.UserId))
                throw new BusinessRuleException("PAYABLE_OVERPAID", "Số tiền chi vượt công nợ còn lại – không thể thanh toán trùng.");
            await repo.SetLineStatusAsync(line.Id, "PAID", me.UserId);
            await repo.SetOrderConfirmedAsync(id, reference, me.UserId);
            if (payable.ProjectId is { } projectId)
                await ledger.PostAtAsync(me.TenantId, me.CompanyId, date, [new LedgerPosting(projectId, Ledger.Cost, Ledger.Settled, null, payable.PartnerId,
                    locked.Amount, Ledger.SourcePayment, id, 0, $"Chi {payable.PayableNo} – {locked.OrderNo} ({reference})")]);
            var planLines = await repo.PlanLinesAsync(line.PlanId);
            if (planLines.All(l => l.Status is not "APPROVED")) await repo.SetPlanStatusAsync(line.PlanId, PaymentPlanStatus.Closed, me.UserId);
            await audit.WriteAsync("CONFIRM", "pay.PaymentOrder", id, new { locked.Status },
                new { Status = PaymentOrderStatus.Confirmed, reference, date, voucherNo, locked.Amount, payable.PayableNo });
        });
        return (await repo.GetOrderAsync(me.TenantId, id))!;
    }

    /// <summary>The bank refused / returned the transfer: nothing is paid, the plan line stays approved so a new order can be made.</summary>
    public async Task<PaymentOrderDto> FailAsync(long id, string? reason)
    {
        var o = await OrderAsync(id, Permissions.Payment.OrderConfirm);
        var why = AdminService.Required(reason, "reason", 1000);
        return await EndAsync(o, PaymentOrderStatus.Failed, why, PaymentOrderStatus.Pending);
    }

    public async Task<PaymentOrderDto> CancelAsync(long id, string? reason)
    {
        var o = await OrderAsync(id, Permissions.Payment.PlanManage);
        var why = AdminService.Required(reason, "reason", 1000);
        return await EndAsync(o, PaymentOrderStatus.Cancelled, why, [PaymentOrderStatus.Created]);
    }

    private async Task<PaymentOrderDto> EndAsync(OrderRow o, string status, string reason, string[] from)
    {
        if (!from.Contains(o.Status)) throw new BusinessRuleException("INVALID_STATUS",
            status == PaymentOrderStatus.Cancelled ? "Chỉ hủy lệnh chi chưa chuyển ngân hàng (lệnh đã chuyển: ghi nhận thất bại)." : "Lệnh chi không còn chờ xác nhận.");
        await db.InTransactionAsync(async () =>
        {
            var locked = (await repo.OrderAsync(me.TenantId, o.Id, forUpdate: true))!;
            if (!from.Contains(locked.Status)) throw new ConflictException("Lệnh chi vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.SetOrderEndedAsync(o.Id, status, reason, me.UserId);
            await audit.WriteAsync(status, "pay.PaymentOrder", o.Id, new { locked.Status }, new { Status = status, reason });
        });
        return (await repo.GetOrderAsync(me.TenantId, o.Id))!;
    }

    private async Task<OrderRow> OrderAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var row = await repo.OrderAsync(me.TenantId, id);
        if (row is null || row.CompanyId != me.CompanyId) throw new NotFoundException("Lệnh chi", id);
        return row;
    }
}
