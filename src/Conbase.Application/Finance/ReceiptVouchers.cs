using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Contracts;
using Conbase.Application.Purchasing;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

public static class ReceiptVoucherStatus
{
    public const string Posted = "POSTED";
    public const string Cancelled = "CANCELLED";
    public static readonly string[] All = [Posted, Cancelled];
}

public sealed class ReceiptVoucherQuery : ListQuery
{
    public long? PartnerId { get; set; }
    public long? ProjectId { get; set; }
    public long? BankAccountId { get; set; }
    public long? ReceivableId { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    /// <summary>Only posted vouchers with money not yet allocated nor paid back.</summary>
    public bool? Unallocated { get; set; }
}

public sealed record ReceiptVoucherListItem(long Id, string VoucherNo, DateOnly ReceiptDate, long? PartnerId, string? PartnerName, long BankAccountId,
    string BankAccountCode, string BankReference, decimal Amount, int Allocations, string? Projects, string? Description, string Status,
    decimal Unallocated, string AccountType);

public sealed record ReceiptAllocationDto(long Id, long ReceivableId, string ReceivableNo, string SourceType, string? SourceNo, long ProjectId,
    string ProjectCode, long? ContractId, string? ContractNo, string Description, decimal ReceivableAmount, decimal ReceivableReceived,
    DateOnly DueDate, string ReceivableStatus, decimal Amount, DateTime? AllocatedAt, string? AllocatedByName);

/// <summary>Money paid back out of the voucher's unallocated part (its own OUT bank transaction).</summary>
public sealed record ReceiptRefundDto(long Id, DateOnly RefundDate, decimal Amount, string? Reference, string? Description, long BankTransactionId,
    DateTime CreatedAt, string? CreatedByName);

public sealed record ReceiptVoucherDetail(long Id, string VoucherNo, DateOnly ReceiptDate, long? PartnerId, string? PartnerName, string? PartnerTaxCode,
    long BankAccountId, string BankAccountCode, string BankName, string BankAccountNo, string AccountType, string BankReference, decimal Amount,
    string? Description, string Status, string? CancelReason, DateTime? CancelledAt, string? CancelledByName, long? BankTransactionId, DateTime CreatedAt,
    string? CreatedByName, string? PartnerAddress, string CompanyName, string? CompanyTaxCode, string? CompanyAddress,
    IReadOnlyList<ReceiptAllocationDto> Allocations, IReadOnlyList<ReceiptRefundDto> Refunds)
{
    public decimal Allocated => Allocations.Sum(a => a.Amount);
    public decimal Refunded => Refunds.Sum(r => r.Amount);
    /// <summary>Money received but neither allocated to a receivable nor paid back (0 for a cancelled voucher).</summary>
    public decimal Unallocated => Status == ReceiptVoucherStatus.Posted ? Amount - Allocated - Refunded : 0;
    public bool CanManage { get; init; }
}

/// <summary>Posted vouchers of the period (count and money) and what customers still owe (open receivables, overdue part).</summary>
public sealed record ReceiptVoucherSummary(int Posted, decimal PostedAmount, int Cancelled, decimal OpenReceivables, decimal OverdueReceivables,
    int UnallocatedCount, decimal UnallocatedAmount);

public sealed record ReceiptAllocationInput(long ReceivableId, decimal Amount);
/// <summary>
/// A receipt. <c>Amount</c> = money received; empty = the sum of the lines. Above the lines, the rest stays unallocated. Without lines the partner may be
/// left empty (payer not identified yet).
/// </summary>
public sealed record ReceiptVoucherInput(long? PartnerId, long BankAccountId, DateOnly? ReceiptDate, string? BankReference, string? Description,
    IReadOnlyList<ReceiptAllocationInput>? Allocations, decimal? Amount = null)
{
    /// <summary>The bank statement line the money comes from (V041): date, amount and account must equal the line's, which is matched to the voucher.</summary>
    public long? StatementLineId { get; init; }
}
/// <summary>Allocates unallocated money of a posted voucher; <c>PartnerId</c> identifies the payer when the voucher has none yet.</summary>
public sealed record ReceiptAllocateInput(long? PartnerId, IReadOnlyList<ReceiptAllocationInput>? Allocations);
public sealed record ReceiptRefundInput(decimal Amount, DateOnly? RefundDate, string? Reference, string? Description);

// persistence rows
public sealed record ReceiptVoucherRow(long Id, long CompanyId, string VoucherNo, long? PartnerId, long BankAccountId, DateOnly ReceiptDate, decimal Amount,
    string BankReference, string Status, decimal Allocated, decimal Refunded)
{
    public decimal Unallocated => Amount - Allocated - Refunded;
}
public sealed record ReceiptAllocationRow(long Id, long ReceivableId, long ProjectId, long? ContractId, string SourceType, decimal Amount);
public sealed record ReceiptVoucherNew(long? PartnerId, long BankAccountId, DateOnly ReceiptDate, decimal Amount, string BankReference, string? Description);

public interface IReceiptVoucherRepository
{
    Task<PagedResult<ReceiptVoucherListItem>> ListAsync(long tenantId, long companyId, ReceiptVoucherQuery q, ProjectScope scope, long userId);
    Task<ReceiptVoucherSummary> SummaryAsync(long tenantId, long companyId, ReceiptVoucherQuery q, ProjectScope scope, long userId, DateOnly today);
    Task<ReceiptVoucherRow?> RowAsync(long tenantId, long id, bool forUpdate = false);
    Task<IReadOnlyList<ReceiptAllocationRow>> AllocationsAsync(long voucherId);
    Task<ReceiptVoucherDetail?> GetAsync(long tenantId, long id);
    Task<long> InsertAsync(long tenantId, long companyId, string no, ReceiptVoucherNew v, long userId);
    /// <param name="allocatedBy">The user allocating after the voucher was posted; null when the line is part of the new voucher.</param>
    Task<long> InsertAllocationAsync(long voucherId, long receivableId, decimal amount, long? allocatedBy = null);
    Task<long?> TransactionIdAsync(long voucherId);
    Task<bool> SetCancelledAsync(long id, string reason, long userId);
    Task<bool> SetPartnerAsync(long id, long partnerId, long userId);
    Task<long> InsertRefundAsync(long voucherId, DateOnly date, decimal amount, long bankTransactionId, string? reference, string? description, long userId);
    /// <summary>The posted OUT transactions of the voucher's refunds.</summary>
    Task<IReadOnlyList<(long TxnId, decimal Amount)>> RefundTransactionsAsync(long voucherId);
}

/// <summary>
/// Receipt vouchers (phiếu thu). A voucher records one amount of money paid into one of our bank accounts or cash funds, as shown on the statement, and
/// how it settles receivables: it is posted when created – one bank transaction IN, the receivables' received amounts and one SETTLED revenue posting per
/// allocation. Money not yet matched to a receivable (payer not identified, paid in advance, paid too much) stays unallocated on the voucher: it is
/// allocated later (posted at the allocation date) or paid back (its own OUT transaction). Lines never exceed what is open. A wrong voucher is cancelled
/// with a reason: its transactions are voided, the amounts go back to the receivables and the postings are reversed. Bank references are unique per
/// account and voucher numbers are never reused. Every change of a voucher locks its row first, so allocations, refunds and cancellation of one voucher
/// never run concurrently.
/// </summary>
public sealed class ReceiptVoucherService(IReceiptVoucherRepository repo, IFinanceRepository finance, IContractRepository contracts, ICurrentUser me,
    IAuthorizationService authz, IDbSession db, IAuditService audit, INumberingService numbering, LedgerPoster ledger, IAdminRepository admin, IClock clock,
    StatementLineLink statementLines)
{
    public const int MaxAllocations = 100;

    public async Task<PagedResult<ReceiptVoucherListItem>> ListAsync(ReceiptVoucherQuery q)
    {
        var scope = await ViewScopeAsync(q);
        return await repo.ListAsync(me.TenantId, me.CompanyId, q, scope, me.UserId);
    }

    public async Task<ReceiptVoucherSummary> SummaryAsync(ReceiptVoucherQuery q)
    {
        var scope = await ViewScopeAsync(q);
        return await repo.SummaryAsync(me.TenantId, me.CompanyId, q, scope, me.UserId, clock.Today);
    }

    public async Task<ReceiptVoucherDetail> GetAsync(long id)
    {
        await LoadAsync(id, Permissions.Finance.ReceivableView);
        return await DetailAsync(id);
    }

    /// <summary>Records and posts a receipt voucher. Returns its detail.</summary>
    public async Task<ReceiptVoucherDetail> CreateAsync(ReceiptVoucherInput input)
    {
        var id = await CreateCoreAsync(input);
        return await DetailAsync(id);
    }

    /// <summary>
    /// The receipt button of a receivable: a voucher settling that receivable only. Kept so that the receivable screen and its API work as before;
    /// the money is recorded exactly like any other voucher.
    /// </summary>
    public async Task<long> CreateForReceivableAsync(long receivableId, ReceiptInput input)
    {
        var r = await finance.ReceivableAsync(me.TenantId, receivableId);
        if (r is null || r.CompanyId != me.CompanyId) throw new NotFoundException("Công nợ phải thu", receivableId);
        await authz.EnsurePermissionAsync(Permissions.Finance.ReceivableManage);
        await authz.EnsureProjectAccessAsync(r.ProjectId, Permissions.Finance.ReceivableManage);
        if (input.Amount <= 0) throw ValidationException.For("amount", "Số tiền thu phải > 0.");
        return await CreateCoreAsync(new ReceiptVoucherInput(r.PartnerId, input.BankAccountId, input.TxnDate, input.Reference, input.Description,
            [new ReceiptAllocationInput(receivableId, input.Amount)]), amountField: "amount", dateField: "txnDate", referenceField: "reference");
    }

    private async Task<long> CreateCoreAsync(ReceiptVoucherInput input, string amountField = "allocations", string dateField = "receiptDate",
        string referenceField = "bankReference")
    {
        await authz.EnsurePermissionAsync(Permissions.Finance.ReceivableManage);
        var date = input.ReceiptDate ?? clock.Today;
        if (date > clock.Today) throw ValidationException.For(dateField, "Ngày thu không được ở tương lai.");
        var reference = AdminService.Optional(input.BankReference, referenceField, 100);
        var description = AdminService.Optional(input.Description, "description", 1000);
        var lines = input.Allocations ?? [];
        if (lines.Count == 0 && input.Amount is null) throw ValidationException.For("allocations", "Chọn ít nhất một khoản công nợ được thu hoặc nhập số tiền về.");
        await ValidateLinesAsync(lines, amountField);
        var allocated = lines.Sum(l => l.Amount);
        var total = input.Amount ?? allocated;
        if (input.Amount is { } a && (a <= 0 || a != decimal.Round(a, 0)))
            throw ValidationException.For("amount", "Số tiền về phải > 0 và là số nguyên đồng.");
        if (total < allocated) throw ValidationException.For("amount", $"Số tiền về nhỏ hơn tổng phân bổ ({allocated:N0}).");
        if (lines.Count > 0 && input.PartnerId is null) throw ValidationException.For("partnerId", "Chọn khách hàng đã trả tiền.");
        var partner = input.PartnerId is { } pid
            ? await contracts.PartnerAsync(me.TenantId, pid) ?? throw ValidationException.For("partnerId", "Đối tác không tồn tại.")
            : null;

        return await db.InTransactionAsync(async () =>
        {
            var account = await OpenAccountAsync(input.BankAccountId, date, dateField);
            var line = input.StatementLineId is { } lineId ? await statementLines.LockAsync(lineId, account.Id, "IN", total, date) : null;
            if (line is not null) reference ??= line.Reference ?? $"SK-{line.Id}";
            if (reference is null && account.AccountType != BankAccountType.Cash)
                throw ValidationException.For(referenceField, "Nhập số tham chiếu giao dịch trên sao kê ngân hàng.");
            if (reference is not null && await finance.ExternalRefExistsAsync(account.Id, reference))
                throw new ConflictException($"Số tham chiếu ngân hàng '{reference}' đã được ghi nhận trên tài khoản này.", "DUPLICATE_BANK_REFERENCE");
            var locked = await LockReceivablesAsync(lines, input.PartnerId, partner?.PartnerName);

            var no = await numbering.NextAsync("RECEIPT_VOUCHER", "PT");
            var bankRef = reference ?? no;   // cash: the voucher number is the reference
            var voucherId = await repo.InsertAsync(me.TenantId, me.CompanyId, no,
                new ReceiptVoucherNew(input.PartnerId, account.Id, date, total, bankRef, description), me.UserId);
            var txnDescription = description ?? (lines.Count == 1 && total == allocated ? $"Thu tiền {locked[lines[0].ReceivableId].ReceivableNo}" : $"Thu tiền theo phiếu {no}");
            var txnId = await finance.InsertTransactionAsync(me.TenantId, me.CompanyId, new BankTxnNew(account.Id, date, "IN", total,
                $"{no} – {txnDescription}", partner?.PartnerName, bankRef, bankRef, "MANUAL", null, null) { ReceiptVoucherId = voucherId }, me.UserId);
            await SettleAsync(voucherId, no, bankRef, lines, locked, date, allocatedBy: null);
            if (line is not null) await statementLines.LinkAsync(line, txnId);
            await audit.WriteAsync("CREATE", "pay.ReceiptVoucher", voucherId, null,
                new { no, input.PartnerId, account.AccountCode, date, total, unallocated = total - allocated, reference = bankRef, txnId, allocations = lines,
                      statementLineId = line?.Id });
            return voucherId;
        });
    }

    /// <summary>
    /// Allocates money of a posted voucher that is still unallocated (the customer paid before the receivable existed, or the payer was identified
    /// later). The revenue postings are dated today (the allocation date); the cash date stays the receipt date.
    /// </summary>
    public async Task<ReceiptVoucherDetail> AllocateAsync(long id, ReceiptAllocateInput input)
    {
        var row = await LoadAsync(id, Permissions.Finance.ReceivableManage);
        if (row.Status != ReceiptVoucherStatus.Posted) throw new BusinessRuleException("INVALID_STATUS", "Phiếu thu đã hủy.");
        var lines = input.Allocations ?? [];
        if (lines.Count == 0) throw ValidationException.For("allocations", "Chọn ít nhất một khoản công nợ được thu.");
        await ValidateLinesAsync(lines, "allocations");
        if (row.PartnerId is { } current && input.PartnerId is { } asked && asked != current)
            throw ValidationException.For("partnerId", "Phiếu thu đã gắn khách hàng khác.");
        var partnerId = row.PartnerId ?? input.PartnerId ?? throw ValidationException.For("partnerId", "Chọn khách hàng đã trả tiền.");
        var partner = await contracts.PartnerAsync(me.TenantId, partnerId) ?? throw ValidationException.For("partnerId", "Đối tác không tồn tại.");
        var today = clock.Today;

        await db.InTransactionAsync(async () =>
        {
            var v = (await repo.RowAsync(me.TenantId, id, forUpdate: true))!;
            if (v.Status != ReceiptVoucherStatus.Posted) throw new ConflictException("Phiếu thu vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            if (v.PartnerId is not null && v.PartnerId != partnerId) throw new ConflictException("Phiếu thu vừa được gắn khách hàng khác. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            var already = (await repo.AllocationsAsync(id)).Select(a => a.ReceivableId).ToHashSet();
            if (lines.FirstOrDefault(l => already.Contains(l.ReceivableId)) is { } dup)
                throw ValidationException.For("allocations", $"Công nợ #{dup.ReceivableId} đã được phân bổ trong phiếu này.");
            var sum = lines.Sum(l => l.Amount);
            if (sum > v.Unallocated)
                throw new BusinessRuleException("ALLOCATION_EXCEEDS_UNALLOCATED", $"Tổng phân bổ vượt số tiền chưa phân bổ của phiếu ({v.Unallocated:N0}).");
            if (await admin.IsDateInClosedPeriodAsync(me.TenantId, me.CompanyId, today))
                throw new BusinessRuleException("PERIOD_CLOSED", $"Ngày {today:dd/MM/yyyy} thuộc kỳ kế toán đã khóa sổ.");
            var locked = await LockReceivablesAsync(lines, partnerId, partner.PartnerName);
            if (v.PartnerId is null && !await repo.SetPartnerAsync(id, partnerId, me.UserId))
                throw new ConflictException("Phiếu thu vừa được gắn khách hàng. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await SettleAsync(id, v.VoucherNo, v.BankReference, lines, locked, today, allocatedBy: me.UserId);
            await audit.WriteAsync("ALLOCATE", "pay.ReceiptVoucher", id, new { v.PartnerId, unallocated = v.Unallocated },
                new { PartnerId = partnerId, unallocated = v.Unallocated - sum, allocations = lines });
        });
        return await DetailAsync(id);
    }

    /// <summary>Pays back part of the unallocated money (customer paid too much or by mistake): an OUT transaction on the same account.</summary>
    public async Task<ReceiptVoucherDetail> RefundAsync(long id, ReceiptRefundInput input)
    {
        var row = await LoadAsync(id, Permissions.Finance.ReceivableManage);
        if (row.Status != ReceiptVoucherStatus.Posted) throw new BusinessRuleException("INVALID_STATUS", "Phiếu thu đã hủy.");
        if (input.Amount <= 0 || input.Amount != decimal.Round(input.Amount, 0))
            throw ValidationException.For("amount", "Số tiền hoàn trả phải > 0 và là số nguyên đồng.");
        var date = input.RefundDate ?? clock.Today;
        if (date > clock.Today) throw ValidationException.For("refundDate", "Ngày hoàn trả không được ở tương lai.");
        if (date < row.ReceiptDate) throw ValidationException.For("refundDate", "Ngày hoàn trả trước ngày thu.");
        var reference = AdminService.Optional(input.Reference, "reference", 100);
        var description = AdminService.Optional(input.Description, "description", 1000);

        await db.InTransactionAsync(async () =>
        {
            var v = (await repo.RowAsync(me.TenantId, id, forUpdate: true))!;
            if (v.Status != ReceiptVoucherStatus.Posted) throw new ConflictException("Phiếu thu vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            if (input.Amount > v.Unallocated)
                throw new BusinessRuleException("REFUND_EXCEEDS_UNALLOCATED", $"Số tiền hoàn trả vượt số tiền chưa phân bổ của phiếu ({v.Unallocated:N0}).");
            var account = await OpenAccountAsync(v.BankAccountId, date, "refundDate");
            if (account.Balance - input.Amount < 0)
                throw new BusinessRuleException("INSUFFICIENT_BALANCE", $"Số dư tài khoản ({account.Balance:N0}) không đủ để hoàn trả.");
            if (reference is not null && await finance.ExternalRefExistsAsync(account.Id, reference))
                throw new ConflictException($"Số tham chiếu '{reference}' đã được ghi nhận trên tài khoản này.", "DUPLICATE_BANK_REFERENCE");
            var partnerName = v.PartnerId is { } pid ? (await contracts.PartnerAsync(me.TenantId, pid))?.PartnerName : null;
            var txnId = await finance.InsertTransactionAsync(me.TenantId, me.CompanyId, new BankTxnNew(account.Id, date, "OUT", input.Amount,
                $"Hoàn trả tiền thừa phiếu thu {v.VoucherNo}{(description is null ? "" : $" – {description}")}", partnerName, reference, reference,
                "MANUAL", null, null), me.UserId);
            var refundId = await repo.InsertRefundAsync(id, date, input.Amount, txnId, reference, description, me.UserId);
            await audit.WriteAsync("REFUND", "pay.ReceiptVoucher", id, new { unallocated = v.Unallocated },
                new { refundId, txnId, date, input.Amount, reference, unallocated = v.Unallocated - input.Amount });
        });
        return await DetailAsync(id);
    }

    /// <summary>
    /// Cancels a voucher recorded by mistake: voids its bank transaction and its refunds, gives the amounts back to the receivables and reverses its
    /// revenue postings. Refused when the receipt date is in a closed period, when the account balance would become negative, and for a contract
    /// advance whose received amount would fall below what payment claims already recovered.
    /// </summary>
    public async Task<ReceiptVoucherDetail> CancelAsync(long id, string? reason)
    {
        var row = await LoadAsync(id, Permissions.Finance.ReceivableManage);
        var why = AdminService.Required(reason, "reason", 1000);
        if (row.Status == ReceiptVoucherStatus.Cancelled) throw new BusinessRuleException("INVALID_STATUS", "Phiếu thu đã hủy.");
        await db.InTransactionAsync(async () =>
        {
            var v = (await repo.RowAsync(me.TenantId, id, forUpdate: true))!;
            if (v.Status != ReceiptVoucherStatus.Posted) throw new ConflictException("Phiếu thu vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            if (await admin.IsDateInClosedPeriodAsync(me.TenantId, me.CompanyId, v.ReceiptDate))
                throw new BusinessRuleException("PERIOD_CLOSED", $"Ngày thu {v.ReceiptDate:dd/MM/yyyy} thuộc kỳ kế toán đã khóa sổ – không thể hủy phiếu thu.");
            var refunds = await repo.RefundTransactionsAsync(id);
            var account = (await finance.BankAccountAsync(me.TenantId, v.BankAccountId, forUpdate: true))!;
            if (account.Balance - v.Amount + refunds.Sum(r => r.Amount) < 0)
                throw new BusinessRuleException("INSUFFICIENT_BALANCE", $"Hủy phiếu thu sẽ làm số dư tài khoản {account.AccountCode} âm.");
            var allocations = await repo.AllocationsAsync(id);
            foreach (var a in allocations.OrderBy(a => a.ReceivableId))
            {
                var r = (await finance.ReceivableAsync(me.TenantId, a.ReceivableId, forUpdate: true))!;
                if (r.SourceType == "ADVANCE" && r.ContractId is { } cid)
                {
                    var (received, recovered) = await finance.AdvancePositionAsync(cid, "REVENUE", null);
                    if (received - a.Amount < recovered)
                        throw new BusinessRuleException("ADVANCE_ALREADY_RECOVERED",
                            $"Tiền tạm ứng {r.ReceivableNo} đã được thu hồi qua hồ sơ thanh toán ({recovered:N0}) – không thể hủy phiếu thu.");
                }
                if (!await finance.AdjustReceivedAsync(a.ReceivableId, -a.Amount, me.UserId))
                    throw new ConflictException("Công nợ vừa thay đổi. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
                await audit.WriteAsync("RECEIPT_CANCEL", "fin.Receivable", a.ReceivableId, new { r.ReceivedAmount },
                    new { ReceivedAmount = r.ReceivedAmount - a.Amount, voucherId = id, v.VoucherNo, reason = why });
            }
            foreach (var (refundTxn, _) in refunds) await finance.VoidTransactionAsync(refundTxn, me.UserId);
            if (await repo.TransactionIdAsync(id) is { } txnId) await finance.VoidTransactionAsync(txnId, me.UserId);
            if (allocations.Count > 0) await ledger.ReverseAsync(me.CompanyId, Ledger.SourceReceiptVoucher, id, $"Hủy phiếu thu {v.VoucherNo}: {why}");
            if (!await repo.SetCancelledAsync(id, why, me.UserId)) throw new ConflictException("Phiếu thu vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("CANCEL", "pay.ReceiptVoucher", id, new { v.Status }, new { Status = ReceiptVoucherStatus.Cancelled, reason = why, refundsVoided = refunds.Count });
        });
        return await DetailAsync(id);
    }

    // ------------------------------------------------------------ helpers
    /// <summary>Line shape (count, distinct, whole dong) and scope: every receivable must be one the user may manage (outside the scope reads as not found).</summary>
    private async Task ValidateLinesAsync(IReadOnlyList<ReceiptAllocationInput> lines, string amountField)
    {
        if (lines.Count > MaxAllocations) throw ValidationException.For("allocations", $"Một phiếu thu tối đa {MaxAllocations} khoản công nợ.");
        if (lines.Select(l => l.ReceivableId).Distinct().Count() != lines.Count)
            throw ValidationException.For("allocations", "Mỗi khoản công nợ chỉ chọn một lần.");
        foreach (var l in lines)
            if (l.Amount <= 0 || l.Amount != decimal.Round(l.Amount, 0))
                throw ValidationException.For(amountField, "Số tiền thu phải > 0 và là số nguyên đồng.");
        foreach (var l in lines)
        {
            var r = await finance.ReceivableAsync(me.TenantId, l.ReceivableId);
            if (r is null || r.CompanyId != me.CompanyId) throw ValidationException.For("allocations", $"Công nợ phải thu #{l.ReceivableId} không tồn tại.");
            await authz.EnsureProjectAccessAsync(r.ProjectId, Permissions.Finance.ReceivableManage);
        }
    }

    /// <summary>Locks the receivables in a fixed order (two vouchers touching the same receivables never deadlock) and checks each line against them.</summary>
    private async Task<Dictionary<long, ReceivableRow>> LockReceivablesAsync(IReadOnlyList<ReceiptAllocationInput> lines, long? partnerId, string? partnerName)
    {
        var locked = new Dictionary<long, ReceivableRow>();
        foreach (var rid in lines.Select(l => l.ReceivableId).Order())
            locked[rid] = (await finance.ReceivableAsync(me.TenantId, rid, forUpdate: true))!;
        foreach (var l in lines)
        {
            var r = locked[l.ReceivableId];
            if (r.PartnerId != partnerId)
                throw new BusinessRuleException("RECEIVABLE_OTHER_PARTNER", $"Công nợ {r.ReceivableNo} không phải của {partnerName}.");
            if (r.Status is ReceivableStatus.Cancelled or ReceivableStatus.Received)
                throw new BusinessRuleException("RECEIVABLE_CLOSED", $"Công nợ {r.ReceivableNo} đã thu đủ hoặc đã hủy.");
            if (l.Amount > r.Amount - r.ReceivedAmount)
                throw new BusinessRuleException("RECEIPT_EXCEEDS_OPEN",
                    $"Số tiền thu cho {r.ReceivableNo} vượt số còn phải thu ({r.Amount - r.ReceivedAmount:N0}).");
        }
        return locked;
    }

    /// <summary>Allocation rows, received amounts and SETTLED revenue postings (dated <paramref name="postingDate"/>) for the lines.</summary>
    private async Task SettleAsync(long voucherId, string no, string reference, IReadOnlyList<ReceiptAllocationInput> lines,
        Dictionary<long, ReceivableRow> locked, DateOnly postingDate, long? allocatedBy)
    {
        if (lines.Count == 0) return;
        var postings = new List<LedgerPosting>();
        foreach (var l in lines)
        {
            var r = locked[l.ReceivableId];
            var allocationId = await repo.InsertAllocationAsync(voucherId, r.Id, l.Amount, allocatedBy);
            if (!await finance.AdjustReceivedAsync(r.Id, l.Amount, me.UserId))
                throw new ConflictException("Công nợ vừa thay đổi. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            postings.Add(new LedgerPosting(r.ProjectId, Ledger.Revenue, Ledger.Settled, null, r.PartnerId, l.Amount, Ledger.SourceReceiptVoucher,
                voucherId, allocationId, $"Thu tiền {r.ReceivableNo} – phiếu thu {no} ({reference})"));
            await audit.WriteAsync("RECEIPT", "fin.Receivable", r.Id, new { r.ReceivedAmount },
                new { ReceivedAmount = r.ReceivedAmount + l.Amount, voucherId, no, reference, postingDate });
        }
        await ledger.PostAtAsync(me.TenantId, me.CompanyId, postingDate, postings);
    }

    private async Task<ProjectScope> ViewScopeAsync(ReceiptVoucherQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Finance.ReceivableView);
        if (q.Status is not null && !ReceiptVoucherStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        if (q.From is { } f && q.To is { } t && t < f) throw ValidationException.For("to", "Đến ngày phải sau từ ngày.");
        return await authz.GetProjectScopeAsync(Permissions.Finance.ReceivableView);
    }

    /// <summary>
    /// A voucher is visible only to users whose scope covers every project it settles (otherwise it reads as not found). A voucher that settles
    /// nothing yet is company money waiting to be allocated: visible to everyone with the permission.
    /// </summary>
    private async Task<ReceiptVoucherRow> LoadAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var row = await repo.RowAsync(me.TenantId, id);
        if (row is null || row.CompanyId != me.CompanyId) throw new NotFoundException("Phiếu thu", id);
        foreach (var pid in (await repo.AllocationsAsync(id)).Select(a => a.ProjectId).Distinct())
            await authz.EnsureProjectAccessAsync(pid, permission);
        return row;
    }

    private async Task<ReceiptVoucherDetail> DetailAsync(long id)
    {
        var d = (await repo.GetAsync(me.TenantId, id))!;
        var canManage = await authz.HasPermissionAsync(Permissions.Finance.ReceivableManage);
        if (canManage)
        {
            try
            {
                foreach (var pid in d.Allocations.Select(a => a.ProjectId).Distinct())
                    await authz.EnsureProjectAccessAsync(pid, Permissions.Finance.ReceivableManage);
            }
            catch (Exception e) when (e is ForbiddenException or NotFoundException) { canManage = false; }
        }
        return d with { CanManage = canManage };
    }

    private async Task<BankAccountRow> OpenAccountAsync(long accountId, DateOnly date, string dateField)
    {
        var a = await finance.BankAccountAsync(me.TenantId, accountId, forUpdate: true);
        if (a is null || a.CompanyId != me.CompanyId) throw ValidationException.For("bankAccountId", "Tài khoản ngân hàng không tồn tại.");
        if (a.Status != "ACTIVE") throw new BusinessRuleException("BANK_ACCOUNT_CLOSED", "Tài khoản ngân hàng đã đóng.");
        if (date < a.OpeningDate) throw ValidationException.For(dateField, "Ngày trước ngày mở số dư của tài khoản.");
        if (await admin.IsDateInClosedPeriodAsync(me.TenantId, me.CompanyId, date))
            throw new BusinessRuleException("PERIOD_CLOSED", $"Ngày {date:dd/MM/yyyy} thuộc kỳ kế toán đã khóa sổ.");
        return a;
    }
}
