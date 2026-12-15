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
}

public sealed record ReceiptVoucherListItem(long Id, string VoucherNo, DateOnly ReceiptDate, long PartnerId, string PartnerName, long BankAccountId,
    string BankAccountCode, string BankReference, decimal Amount, int Allocations, string? Projects, string? Description, string Status);

public sealed record ReceiptAllocationDto(long Id, long ReceivableId, string ReceivableNo, string SourceType, string? SourceNo, long ProjectId,
    string ProjectCode, long? ContractId, string? ContractNo, string Description, decimal ReceivableAmount, decimal ReceivableReceived,
    DateOnly DueDate, string ReceivableStatus, decimal Amount);

public sealed record ReceiptVoucherDetail(long Id, string VoucherNo, DateOnly ReceiptDate, long PartnerId, string PartnerName, string? PartnerTaxCode,
    long BankAccountId, string BankAccountCode, string BankName, string BankAccountNo, string BankReference, decimal Amount, string? Description,
    string Status, string? CancelReason, DateTime? CancelledAt, string? CancelledByName, long? BankTransactionId, DateTime CreatedAt,
    string? CreatedByName, IReadOnlyList<ReceiptAllocationDto> Allocations)
{
    public bool CanManage { get; init; }
}

/// <summary>Posted vouchers of the period (count and money) and what customers still owe (open receivables, overdue part).</summary>
public sealed record ReceiptVoucherSummary(int Posted, decimal PostedAmount, int Cancelled, decimal OpenReceivables, decimal OverdueReceivables);

public sealed record ReceiptAllocationInput(long ReceivableId, decimal Amount);
public sealed record ReceiptVoucherInput(long PartnerId, long BankAccountId, DateOnly? ReceiptDate, string? BankReference, string? Description,
    IReadOnlyList<ReceiptAllocationInput>? Allocations);

// persistence rows
public sealed record ReceiptVoucherRow(long Id, long CompanyId, string VoucherNo, long PartnerId, long BankAccountId, DateOnly ReceiptDate, decimal Amount,
    string BankReference, string Status);
public sealed record ReceiptAllocationRow(long Id, long ReceivableId, long ProjectId, long? ContractId, string SourceType, decimal Amount);
public sealed record ReceiptVoucherNew(long PartnerId, long BankAccountId, DateOnly ReceiptDate, decimal Amount, string BankReference, string? Description);

public interface IReceiptVoucherRepository
{
    Task<PagedResult<ReceiptVoucherListItem>> ListAsync(long tenantId, long companyId, ReceiptVoucherQuery q, ProjectScope scope, long userId);
    Task<ReceiptVoucherSummary> SummaryAsync(long tenantId, long companyId, ReceiptVoucherQuery q, ProjectScope scope, long userId, DateOnly today);
    Task<ReceiptVoucherRow?> RowAsync(long tenantId, long id, bool forUpdate = false);
    Task<IReadOnlyList<ReceiptAllocationRow>> AllocationsAsync(long voucherId);
    Task<ReceiptVoucherDetail?> GetAsync(long tenantId, long id);
    Task<long> InsertAsync(long tenantId, long companyId, string no, ReceiptVoucherNew v, long userId);
    Task<long> InsertAllocationAsync(long voucherId, long receivableId, decimal amount);
    Task<long?> TransactionIdAsync(long voucherId);
    Task<bool> SetCancelledAsync(long id, string reason, long userId);
}

/// <summary>
/// Receipt vouchers (phiếu thu). A voucher records one amount the partner paid into one of our bank accounts, as shown on the bank statement, and how it
/// settles that partner's receivables: it is posted when created – one bank transaction IN, the receivables' received amounts and one SETTLED revenue
/// posting per allocation. The lines must add up to the amount (no unallocated money) and may not exceed what is still open. A wrong voucher is
/// cancelled with a reason: the bank transaction is voided, the amounts go back to the receivables and the postings are reversed. Bank references are
/// unique per account and voucher numbers are never reused.
/// </summary>
public sealed class ReceiptVoucherService(IReceiptVoucherRepository repo, IFinanceRepository finance, IContractRepository contracts, ICurrentUser me,
    IAuthorizationService authz, IDbSession db, IAuditService audit, INumberingService numbering, LedgerPoster ledger, IAdminRepository admin, IClock clock)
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
        var reference = AdminService.Required(input.BankReference, referenceField, 100);
        var description = AdminService.Optional(input.Description, "description", 1000);
        var lines = input.Allocations ?? [];
        if (lines.Count == 0) throw ValidationException.For("allocations", "Chọn ít nhất một khoản công nợ được thu.");
        if (lines.Count > MaxAllocations) throw ValidationException.For("allocations", $"Một phiếu thu tối đa {MaxAllocations} khoản công nợ.");
        if (lines.Select(l => l.ReceivableId).Distinct().Count() != lines.Count)
            throw ValidationException.For("allocations", "Mỗi khoản công nợ chỉ chọn một lần.");
        foreach (var l in lines)
            if (l.Amount <= 0 || l.Amount != decimal.Round(l.Amount, 0))
                throw ValidationException.For(amountField, "Số tiền thu phải > 0 và là số nguyên đồng.");
        var total = lines.Sum(l => l.Amount);
        var partner = await contracts.PartnerAsync(me.TenantId, input.PartnerId);
        if (partner is null) throw ValidationException.For("partnerId", "Đối tác không tồn tại.");

        // scope: every receivable must be one the user may manage (outside the scope reads as not found)
        foreach (var l in lines)
        {
            var r = await finance.ReceivableAsync(me.TenantId, l.ReceivableId);
            if (r is null || r.CompanyId != me.CompanyId) throw ValidationException.For("allocations", $"Công nợ phải thu #{l.ReceivableId} không tồn tại.");
            await authz.EnsureProjectAccessAsync(r.ProjectId, Permissions.Finance.ReceivableManage);
        }

        return await db.InTransactionAsync(async () =>
        {
            var account = await OpenAccountAsync(input.BankAccountId, date, dateField);
            if (await finance.ExternalRefExistsAsync(account.Id, reference))
                throw new ConflictException($"Số tham chiếu ngân hàng '{reference}' đã được ghi nhận trên tài khoản này.", "DUPLICATE_BANK_REFERENCE");
            // lock in a fixed order so two vouchers touching the same receivables never deadlock
            var locked = new Dictionary<long, ReceivableRow>();
            foreach (var rid in lines.Select(l => l.ReceivableId).Order())
                locked[rid] = (await finance.ReceivableAsync(me.TenantId, rid, forUpdate: true))!;
            foreach (var l in lines)
            {
                var r = locked[l.ReceivableId];
                if (r.PartnerId != input.PartnerId)
                    throw new BusinessRuleException("RECEIVABLE_OTHER_PARTNER", $"Công nợ {r.ReceivableNo} không phải của {partner.PartnerName}.");
                if (r.Status is ReceivableStatus.Cancelled or ReceivableStatus.Received)
                    throw new BusinessRuleException("RECEIVABLE_CLOSED", $"Công nợ {r.ReceivableNo} đã thu đủ hoặc đã hủy.");
                if (l.Amount > r.Amount - r.ReceivedAmount)
                    throw new BusinessRuleException("RECEIPT_EXCEEDS_OPEN",
                        $"Số tiền thu cho {r.ReceivableNo} vượt số còn phải thu ({r.Amount - r.ReceivedAmount:N0}).");
            }

            var no = await numbering.NextAsync("RECEIPT_VOUCHER", "PT");
            var voucherId = await repo.InsertAsync(me.TenantId, me.CompanyId, no,
                new ReceiptVoucherNew(input.PartnerId, account.Id, date, total, reference, description), me.UserId);
            var txnDescription = description ?? (lines.Count == 1 ? $"Thu tiền {locked[lines[0].ReceivableId].ReceivableNo}" : $"Thu tiền theo phiếu {no}");
            var txnId = await finance.InsertTransactionAsync(me.TenantId, me.CompanyId, new BankTxnNew(account.Id, date, "IN", total,
                $"{no} – {txnDescription}", partner.PartnerName, reference, reference, "MANUAL", null, null) { ReceiptVoucherId = voucherId }, me.UserId);
            var postings = new List<LedgerPosting>();
            foreach (var l in lines)
            {
                var r = locked[l.ReceivableId];
                var allocationId = await repo.InsertAllocationAsync(voucherId, r.Id, l.Amount);
                if (!await finance.AdjustReceivedAsync(r.Id, l.Amount, me.UserId))
                    throw new ConflictException("Công nợ vừa thay đổi. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
                postings.Add(new LedgerPosting(r.ProjectId, Ledger.Revenue, Ledger.Settled, null, r.PartnerId, l.Amount, Ledger.SourceReceiptVoucher,
                    voucherId, allocationId, $"Thu tiền {r.ReceivableNo} – phiếu thu {no} ({reference})"));
                await audit.WriteAsync("RECEIPT", "fin.Receivable", r.Id, new { r.ReceivedAmount },
                    new { ReceivedAmount = r.ReceivedAmount + l.Amount, voucherId, no, txnId, account.AccountCode, reference, date });
            }
            await ledger.PostAtAsync(me.TenantId, me.CompanyId, date, postings);
            await audit.WriteAsync("CREATE", "pay.ReceiptVoucher", voucherId, null,
                new { no, input.PartnerId, account.AccountCode, date, total, reference, txnId, allocations = lines });
            return voucherId;
        });
    }

    /// <summary>
    /// Cancels a voucher recorded by mistake: voids its bank transaction, gives the amounts back to the receivables and reverses its revenue postings.
    /// Refused when the receipt date is in a closed period, when the account balance would become negative, and for a contract advance whose received
    /// amount would fall below what payment claims already recovered.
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
            var account = (await finance.BankAccountAsync(me.TenantId, v.BankAccountId, forUpdate: true))!;
            if (account.Balance - v.Amount < 0)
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
            if (await repo.TransactionIdAsync(id) is { } txnId) await finance.VoidTransactionAsync(txnId, me.UserId);
            await ledger.ReverseAsync(me.CompanyId, Ledger.SourceReceiptVoucher, id, $"Hủy phiếu thu {v.VoucherNo}: {why}");
            if (!await repo.SetCancelledAsync(id, why, me.UserId)) throw new ConflictException("Phiếu thu vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("CANCEL", "pay.ReceiptVoucher", id, new { v.Status }, new { Status = ReceiptVoucherStatus.Cancelled, reason = why });
        });
        return await DetailAsync(id);
    }

    // ------------------------------------------------------------ helpers
    private async Task<ProjectScope> ViewScopeAsync(ReceiptVoucherQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Finance.ReceivableView);
        if (q.Status is not null && !ReceiptVoucherStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        if (q.From is { } f && q.To is { } t && t < f) throw ValidationException.For("to", "Đến ngày phải sau từ ngày.");
        return await authz.GetProjectScopeAsync(Permissions.Finance.ReceivableView);
    }

    /// <summary>A voucher is visible only to users whose scope covers every project it settles (otherwise it reads as not found).</summary>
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
        if (date < a.OpeningDate) throw ValidationException.For(dateField, "Ngày thu trước ngày mở số dư của tài khoản.");
        if (await admin.IsDateInClosedPeriodAsync(me.TenantId, me.CompanyId, date))
            throw new BusinessRuleException("PERIOD_CLOSED", $"Ngày {date:dd/MM/yyyy} thuộc kỳ kế toán đã khóa sổ.");
        return a;
    }
}
