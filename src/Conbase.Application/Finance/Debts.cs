using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Contracts;
using Conbase.Application.Purchasing;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

// ------------------------------------------------------------------ payables / receivables
public sealed class DebtQuery : ListQuery
{
    public long? ProjectId { get; set; }
    public long? PartnerId { get; set; }
    public long? ContractId { get; set; }
    public string? SourceType { get; set; }
    /// <summary>Only documents with an amount still to pay / receive.</summary>
    public bool OpenOnly { get; set; }
    /// <summary>Only payables with money not yet scheduled in a payment plan (candidates for a plan).</summary>
    public bool Schedulable { get; set; }
    public DateOnly? DueTo { get; set; }
}

public sealed record PayableListItem(long Id, string PayableNo, long PartnerId, string PartnerName, long? ProjectId, string? ProjectCode, long? ContractId,
    string? ContractNo, string SourceType, string? SourceNo, string Description, decimal Amount, decimal ScheduledAmount, decimal PaidAmount, decimal OpenAmount,
    decimal Unscheduled, DateOnly DueDate, int OverdueDays, string Status);
public sealed record PayablePaymentDto(long OrderId, string OrderNo, string? VoucherNo, DateOnly? PaidDate, decimal Amount, string? BankReference,
    string BankAccountCode, string Status, string? PlanNo);
public sealed record PayableDetail(long Id, string PayableNo, long PartnerId, string PartnerName, long? ProjectId, string? ProjectCode, string? ProjectName,
    long? ContractId, string? ContractNo, string SourceType, long? ApInvoiceId, string? InvoiceNo, long? PaymentClaimId, string? ClaimNo, string Description,
    decimal Amount, decimal ScheduledAmount, decimal PaidAmount, decimal OpenAmount, DateOnly DueDate, string Status, DateTime CreatedAt,
    IReadOnlyList<PayablePaymentDto> Payments);

public sealed record ReceivableListItem(long Id, string ReceivableNo, long PartnerId, string PartnerName, long ProjectId, string ProjectCode, long? ContractId,
    string? ContractNo, string SourceType, string? SourceNo, string Description, decimal Amount, decimal ReceivedAmount, decimal OpenAmount, DateOnly DueDate,
    int OverdueDays, string Status);
/// <summary>Money received on the receivable: Amount is the part of the receipt voucher allocated to it (the whole bank transaction for receipts
/// recorded before receipt vouchers existed, which have no voucher).</summary>
public sealed record ReceiptDto(long Id, DateOnly TxnDate, decimal Amount, string BankAccountCode, string? Reference, string? Description, string Status,
    long? VoucherId, string? VoucherNo);
public sealed record ReceivableDetail(long Id, string ReceivableNo, long PartnerId, string PartnerName, long ProjectId, string ProjectCode, string ProjectName,
    long? ContractId, string? ContractNo, string SourceType, long? PaymentClaimId, string? ClaimNo, string Description, decimal Amount, decimal ReceivedAmount,
    decimal OpenAmount, DateOnly DueDate, string Status, DateTime CreatedAt, IReadOnlyList<ReceiptDto> Receipts)
{
    /// <summary>The sales invoice that created the receivable (other sale).</summary>
    public long? ArInvoiceId { get; init; }
    public string? InvoiceNo { get; init; }
}

public sealed record PayableNew(long PartnerId, long? ProjectId, long? ContractId, string SourceType, long? ApInvoiceId, long? PaymentClaimId, long? PaymentTermId,
    string Description, decimal Amount, DateOnly DueDate);
public sealed record ReceivableNew(long PartnerId, long ProjectId, long? ContractId, string SourceType, long? PaymentClaimId, string Description, decimal Amount,
    DateOnly DueDate, long? ArInvoiceId = null);
public sealed record PayableRow(long Id, long CompanyId, string PayableNo, long PartnerId, long? ProjectId, long? ContractId, string SourceType, long? ApInvoiceId,
    long? PaymentClaimId, decimal Amount, decimal ScheduledAmount, decimal PaidAmount, DateOnly DueDate, string Status, string Description)
{
    public decimal Unscheduled => Amount - PaidAmount - ScheduledAmount;
}
public sealed record ReceivableRow(long Id, long CompanyId, string ReceivableNo, long PartnerId, long ProjectId, long? ContractId, string SourceType,
    decimal Amount, decimal ReceivedAmount, string Status);

public sealed record AdvanceInput(decimal? Amount, DateOnly? DueDate, string? Description);
public sealed record ReceiptInput(long BankAccountId, DateOnly? TxnDate, decimal Amount, string? Reference, string? Description);

// ------------------------------------------------------------------ supplier invoices
public sealed class ApInvoiceQuery : ListQuery
{
    public long? ProjectId { get; set; }
    public long? PartnerId { get; set; }
    public long? PoId { get; set; }
}
public sealed record ApInvoiceListItem(long Id, string? InvoiceSeries, string InvoiceNo, DateOnly InvoiceDate, long PartnerId, string PartnerName, long ProjectId,
    string ProjectCode, long? PoId, string? PoNo, decimal SubtotalAmount, decimal VatAmount, decimal TotalAmount, DateOnly? DueDate, string Status,
    long? PayableId, string? PayableNo, long? PaymentClaimId = null, string? ClaimNo = null);
public sealed record ApInvoiceDetail(long Id, string? InvoiceSeries, string InvoiceNo, DateOnly InvoiceDate, long PartnerId, string PartnerName, long ProjectId,
    string ProjectCode, string ProjectName, long? PoId, string? PoNo, decimal? PoSubtotal, decimal SubtotalAmount, decimal VatAmount, decimal TotalAmount,
    DateOnly? DueDate, string? Description, string Status, string RowVersion, DateTime CreatedAt, long? PayableId, string? PayableNo, decimal? PayablePaid,
    string? PayableStatus, long? PaymentClaimId = null, string? ClaimNo = null, long? ContractId = null, string? ContractNo = null, bool OutsideContract = false,
    long? StockDocumentId = null, string? StockDocNo = null, bool DirectCost = false)
{
    /// <summary>Lines as printed on the invoice (empty when the invoice was recorded with totals only).</summary>
    public IReadOnlyList<ApInvoiceLineDto> Lines { get; init; } = [];
}
/// <summary>
/// Lines: optional; when given they replace the invoice's lines and must add up to the header. Null or empty = an invoice recorded with totals only.
/// PaymentClaimId (V060): the certified subcontractor payment claim this invoice bills – the invoice is then only the claim's tax document (no payable,
/// no cost of its own). OutsideContract: confirms that an invoice without order or claim, from a partner holding a cost contract on the project, is
/// for goods / services outside that contract. ContractId is set by the server (from the claim) – any value sent is ignored.
/// StockDocumentId (V104, H-06): an invoice without order or claim for goods received into stock by a manual (non-order) receipt – the invoice then posts
/// no cost of its own except the price difference with the receipt (the goods are a project cost when issued). DirectCost (V104): confirms that an
/// invoice without order, claim or receipt is a direct cost (services, goods used on site without entering stock) – required while the project still
/// has manual receipts not billed by any invoice.
/// </summary>
public sealed record ApInvoiceInput(long PartnerId, long ProjectId, long? PoId, string? InvoiceSeries, string InvoiceNo, DateOnly InvoiceDate,
    decimal SubtotalAmount, decimal VatAmount, DateOnly? DueDate, string? Description, string? RowVersion = null, IReadOnlyList<ApInvoiceLineInput>? Lines = null,
    long? PaymentClaimId = null, bool OutsideContract = false, long? ContractId = null, long? StockDocumentId = null, bool DirectCost = false);
public sealed record ApInvoiceRow(long Id, long CompanyId, string? InvoiceSeries, string InvoiceNo, DateOnly InvoiceDate, long PartnerId, long ProjectId,
    long? PoId, decimal SubtotalAmount, decimal VatAmount, decimal TotalAmount, DateOnly? DueDate, string Status, long? PaymentClaimId, long? ContractId,
    bool OutsideContract, long? StockDocumentId = null, bool DirectCost = false);
/// <summary>
/// V104 (H-06): a stock document as seen by a supplier invoice that bills it. Value = Σ line values at the receipt's unit cost. LinkedInvoiceNo: another
/// invoice (not cancelled) that already bills the document.
/// </summary>
public sealed record StockReceiptForInvoice(long Id, long CompanyId, string DocNo, string DocType, long? PoId, string Status, long? WarehouseProjectId,
    long? ProjectId, decimal Value, string? LinkedInvoiceNo);
/// <summary>A payment claim as seen by the supplier invoices attached to it. Invoiced*: other invoices of the claim that are not cancelled.</summary>
public sealed record ClaimInvoiceRef(long Id, long CompanyId, string ClaimNo, long ContractId, string ContractNo, long ProjectId, long PartnerId,
    string Direction, string Status, decimal ValueBeforeVat, decimal VatAmount, decimal InvoicedSubtotal, decimal InvoicedVat);
/// <summary>Order as seen by its supplier invoices. DiscountAmount: resolved receipt-discrepancy discounts, which lower what may be invoiced.</summary>
public sealed record PoInvoiceRef(long Id, long CompanyId, string PoNo, long ProjectId, long PartnerId, string Status, decimal SubtotalAmount, decimal InvoicedSubtotal,
    decimal DiscountAmount)
{
    public decimal InvoiceableSubtotal => SubtotalAmount - DiscountAmount;
}

// ------------------------------------------------------------------ bank
/// <summary>Kind of money account: a bank account, or a cash fund (quỹ tiền mặt) – same balance and transaction rules, no bank reference needed.</summary>
public static class BankAccountType
{
    public const string Bank = "BANK";
    public const string Cash = "CASH";
}
public sealed record BankAccountDto(long Id, string AccountCode, string BankName, string? BankBranch, string AccountNo, string AccountName, string CurrencyCode,
    decimal OpeningBalance, DateOnly OpeningDate, decimal MinimumBalance, decimal Balance, decimal PendingOut, decimal Available, string Status,
    string RowVersion, int Transactions, string AccountType);
/// <param name="AccountType">BANK (default) or CASH; for a cash fund the bank name and account number may be left empty.</param>
public sealed record BankAccountInput(string AccountCode, string? BankName, string? BankBranch, string? AccountNo, string AccountName, string CurrencyCode,
    decimal OpeningBalance, DateOnly OpeningDate, decimal MinimumBalance, string? RowVersion = null, string? AccountType = null);
public sealed record BankAccountRow(long Id, long CompanyId, string AccountCode, string CurrencyCode, DateOnly OpeningDate, decimal MinimumBalance, string Status,
    decimal Balance, decimal PendingOut, int Transactions, string AccountType, string AccountNo)
{
    public decimal Available => Balance - MinimumBalance - PendingOut;
}
public sealed class BankTxnQuery : ListQuery
{
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public string? Direction { get; set; }
}
public sealed record BankTxnDto(long Id, DateOnly TxnDate, string Direction, decimal Amount, string? Description, string? CounterpartyName, string? Reference,
    string Source, long? PaymentVoucherId, string? VoucherNo, long? ReceivableId, string? ReceivableNo, string Status, DateTime CreatedAt, string? CreatedByName,
    long? ReceiptVoucherId, string? ReceiptVoucherNo, long? RefundVoucherId, string? RefundVoucherNo, long? CashVoucherId = null, string? CashVoucherNo = null);
public sealed record BankTxnInput(DateOnly? TxnDate, string Direction, decimal Amount, string? Description, string? CounterpartyName, string? Reference)
{
    /// <summary>The bank statement line recorded by this transaction (V041): date, direction and amount must equal the line's.</summary>
    public long? StatementLineId { get; init; }
}
public sealed record BankTxnNew(long BankAccountId, DateOnly TxnDate, string Direction, decimal Amount, string? Description, string? CounterpartyName,
    string? Reference, string? ExternalRef, string Source, long? PaymentVoucherId, long? ReceivableId)
{
    /// <summary>The receipt voucher the transaction belongs to (receipts recorded from V039 on).</summary>
    public long? ReceiptVoucherId { get; init; }
    /// <summary>The other receipt / payment voucher the transaction belongs to (V042).</summary>
    public long? CashVoucherId { get; init; }
}
public sealed record BankTxnRow(long Id, long CompanyId, long BankAccountId, DateOnly TxnDate, string Direction, decimal Amount, string Source,
    long? PaymentVoucherId, long? ReceivableId, string Status, long? ReceiptVoucherId, bool IsRefund, long? CashVoucherId = null);

public interface IFinanceRepository
{
    Task<PagedResult<PayableListItem>> ListPayablesAsync(long tenantId, long companyId, DebtQuery q, ProjectScope scope, long userId, DateOnly today);
    Task<PayableRow?> PayableAsync(long tenantId, long id, bool forUpdate = false);
    Task<PayableDetail?> GetPayableAsync(long tenantId, long id);
    Task<long> InsertPayableAsync(long tenantId, long companyId, string no, PayableNew p, long userId);
    /// <summary>Moves scheduled / paid amounts atomically; returns false when the result would break Paid + Scheduled ≤ Amount or the payable is cancelled.</summary>
    Task<bool> AdjustPayableAsync(long id, decimal scheduledDelta, decimal paidDelta, long userId);
    Task<bool> CancelPayableAsync(long id, long userId);
    Task<PayableRow?> ContractPayableAsync(long contractId, string sourceType);

    Task<PagedResult<ReceivableListItem>> ListReceivablesAsync(long tenantId, long companyId, DebtQuery q, ProjectScope scope, long userId, DateOnly today);
    Task<ReceivableRow?> ReceivableAsync(long tenantId, long id, bool forUpdate = false);
    Task<ReceivableDetail?> GetReceivableAsync(long tenantId, long id);
    Task<long> InsertReceivableAsync(long tenantId, long companyId, string no, ReceivableNew r, long userId);
    Task<bool> AdjustReceivedAsync(long id, decimal delta, long userId);
    Task<bool> CancelReceivableAsync(long id, long userId);
    /// <summary>Changes the amount owed by delta (an invoice adjustment); false when the result would be ≤ 0 or below what was received, or the receivable is cancelled.</summary>
    Task<bool> ChangeReceivableAmountAsync(long id, decimal delta, long userId);
    Task<ReceivableRow?> ContractReceivableAsync(long contractId, string sourceType);
    Task<(long Id, int? DueDays)?> ContractTermAsync(long contractId, string termType);
    /// <summary>Advance actually paid (cost) / received (revenue) on the contract, and the part already recovered by claims that are not cancelled/rejected.</summary>
    Task<(decimal Paid, decimal Recovered)> AdvancePositionAsync(long contractId, string direction, long? excludeClaimId);

    Task<PagedResult<ApInvoiceListItem>> ListApInvoicesAsync(long tenantId, long companyId, ApInvoiceQuery q, ProjectScope scope, long userId);
    Task<ApInvoiceRow?> ApInvoiceAsync(long tenantId, long id, bool forUpdate = false);
    Task<ApInvoiceDetail?> GetApInvoiceAsync(long tenantId, long id);
    Task<bool> ApInvoiceNoExistsAsync(long partnerId, string? series, string no, long? excludeId);
    Task<long> InsertApInvoiceAsync(long tenantId, long companyId, ApInvoiceInput i, long userId);
    Task<bool> UpdateApInvoiceAsync(long id, ApInvoiceInput i, byte[] rowVersion, long userId);
    Task SetApInvoiceStatusAsync(long id, string status, long userId);
    Task<ClaimInvoiceRef?> ClaimForInvoiceAsync(long tenantId, long claimId, long? excludeInvoiceId, bool forUpdate = false);
    /// <summary>Numbers of the signed cost contracts (not price-list framework contracts) of a partner on a project.</summary>
    Task<IReadOnlyList<string>> CostContractsOfPartnerAsync(long tenantId, long companyId, long projectId, long partnerId);
    Task<PoInvoiceRef?> PoForInvoiceAsync(long tenantId, long poId, long? excludeInvoiceId, bool forUpdate = false);
    Task<long?> PayableIdOfInvoiceAsync(long invoiceId);
    /// <summary>V104: a stock document of the tenant as seen by a supplier invoice (UPDLOCK when forUpdate: serializes linking one receipt).</summary>
    Task<StockReceiptForInvoice?> StockReceiptForInvoiceAsync(long tenantId, long stockDocumentId, long? excludeInvoiceId, bool forUpdate = false);
    /// <summary>V104: posted manual receipts (no order) into the project's warehouses that no live supplier invoice bills (document numbers).</summary>
    Task<IReadOnlyList<string>> UnbilledManualReceiptsAsync(long tenantId, long companyId, long projectId);

    Task<IReadOnlyList<BankAccountDto>> ListBankAccountsAsync(long tenantId, long companyId, bool activeOnly);
    Task<BankAccountRow?> BankAccountAsync(long tenantId, long id, bool forUpdate = false);
    Task<BankAccountDto?> GetBankAccountAsync(long tenantId, long id);
    Task<bool> BankAccountCodeExistsAsync(long companyId, string code, long? excludeId);
    Task<bool> BankAccountNoExistsAsync(long companyId, string bankName, string accountNo, long? excludeId);
    Task<long> InsertBankAccountAsync(long tenantId, long companyId, BankAccountInput i, long currencyId, long userId);
    Task<bool> UpdateBankAccountAsync(long id, BankAccountInput i, long currencyId, bool balanceLocked, byte[] rowVersion, long userId);
    Task SetBankAccountStatusAsync(long id, string status, long userId);
    Task<PagedResult<BankTxnDto>> ListTransactionsAsync(long tenantId, long accountId, BankTxnQuery q);
    Task<BankTxnRow?> TransactionAsync(long tenantId, long id, bool forUpdate = false);
    Task<bool> ExternalRefExistsAsync(long accountId, string externalRef);
    Task<long> InsertTransactionAsync(long tenantId, long companyId, BankTxnNew t, long userId);
    Task VoidTransactionAsync(long id, long userId);
    /// <summary>Sum of available balances (balance − minimum − pending orders) of active accounts in a currency.</summary>
    Task<decimal> AvailableCashAsync(long tenantId, long companyId, string currencyCode);
}

/// <summary>Data-scope helper for finance records that may have no project (company-level payables): those need company-wide scope.</summary>
public sealed class FinanceAccess(IAuthorizationService authz, ICurrentUser me)
{
    public async Task EnsureAsync(long? projectId, string permission, string entity, long id)
    {
        await authz.EnsurePermissionAsync(permission);
        if (projectId is { } pid)
        {
            await authz.EnsureProjectAccessAsync(pid, permission);
            return;
        }
        var scope = await authz.GetProjectScopeAsync(permission);
        if (!scope.All && !scope.CompanyIds.Contains(me.CompanyId)) throw new NotFoundException(entity, id);
    }
}

/// <summary>
/// Payables (công nợ phải trả), receivables (phải thu), supplier invoices, contract advances and receipts. Amounts move only through documents:
/// a certified claim, a posted invoice, an advance request, a confirmed payment order or a receipt voucher (ReceiptVoucherService). Nothing is ever deleted.
/// </summary>
public sealed class DebtService(IFinanceRepository repo, IAcceptanceRepository contracts, IContractRepository contractRepo, ICurrentUser me,
    IAuthorizationService authz, FinanceAccess access, IDbSession db, IAuditService audit, INumberingService numbering, LedgerPoster ledger,
    IAdminRepository admin, IClock clock, ApInvoiceLineRules lineRules, IApInvoiceLineRepository invoiceLines)
{
    public static readonly string[] PayableSources = ["AP_INVOICE", "PAYMENT_CLAIM", "ADVANCE", "RETENTION_RELEASE", "EXPENSE", "OTHER"];
    public static readonly string[] ReceivableSources = ["AR_INVOICE", "PAYMENT_CLAIM", "ADVANCE", "RETENTION_RELEASE", "OTHER"];

    public async Task<PagedResult<PayableListItem>> ListPayablesAsync(DebtQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Finance.PayableView);
        if (q.Status is not null && !PayableStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        if (q.SourceType is not null && !PayableSources.Contains(q.SourceType)) throw ValidationException.For("sourceType", "Nguồn công nợ không hợp lệ.");
        var scope = await authz.GetProjectScopeAsync(Permissions.Finance.PayableView);
        return await repo.ListPayablesAsync(me.TenantId, me.CompanyId, q, scope, me.UserId, clock.Today);
    }

    public async Task<PayableDetail> GetPayableAsync(long id)
    {
        var p = await repo.PayableAsync(me.TenantId, id);
        if (p is null || p.CompanyId != me.CompanyId) throw new NotFoundException("Công nợ phải trả", id);
        await access.EnsureAsync(p.ProjectId, Permissions.Finance.PayableView, "Công nợ phải trả", id);
        return (await repo.GetPayableAsync(me.TenantId, id))!;
    }

    public async Task<PagedResult<ReceivableListItem>> ListReceivablesAsync(DebtQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Finance.ReceivableView);
        if (q.Status is not null && !ReceivableStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        if (q.SourceType is not null && !ReceivableSources.Contains(q.SourceType)) throw ValidationException.For("sourceType", "Nguồn công nợ không hợp lệ.");
        var scope = await authz.GetProjectScopeAsync(Permissions.Finance.ReceivableView);
        return await repo.ListReceivablesAsync(me.TenantId, me.CompanyId, q, scope, me.UserId, clock.Today);
    }

    public async Task<ReceivableDetail> GetReceivableAsync(long id)
    {
        var r = await repo.ReceivableAsync(me.TenantId, id);
        if (r is null || r.CompanyId != me.CompanyId) throw new NotFoundException("Công nợ phải thu", id);
        await access.EnsureAsync(r.ProjectId, Permissions.Finance.ReceivableView, "Công nợ phải thu", id);
        return (await repo.GetReceivableAsync(me.TenantId, id))!;
    }

    /// <summary>
    /// Advance request on a contract (tạm ứng): a payable to the subcontractor / supplier for cost contracts or a receivable from the investor for revenue
    /// contracts, at most the contract's advance percentage of its current value. One advance per contract (database-enforced).
    /// </summary>
    public async Task<object> CreateAdvanceAsync(long contractId, AdvanceInput input)
    {
        var c = await contracts.ContractAsync(me.TenantId, contractId);
        if (c is null || c.CompanyId != me.CompanyId) throw new NotFoundException("Hợp đồng", contractId);
        var isCost = c.Direction == "COST";
        var permission = isCost ? Permissions.Finance.PayableManage : Permissions.Finance.ReceivableManage;
        await authz.EnsurePermissionAsync(permission);
        await authz.EnsureProjectAccessAsync(c.ProjectId, permission);
        if (c.Status != ContractStatus.Active) throw new BusinessRuleException("CONTRACT_NOT_ACTIVE", "Chỉ tạm ứng cho hợp đồng đang hiệu lực.");
        if (c.AdvancePercent <= 0) throw new BusinessRuleException("NO_ADVANCE_TERM", "Hợp đồng không có điều khoản tạm ứng.");
        var max = Math.Round(c.CurrentValue * c.AdvancePercent / 100m, 0);
        var amount = input.Amount ?? max;
        if (amount <= 0 || amount > max) throw ValidationException.For("amount", $"Số tiền tạm ứng phải > 0 và không vượt {max:N0} ({c.AdvancePercent:0.##}% giá trị hợp đồng).");
        var due = input.DueDate ?? clock.Today;
        var description = AdminService.Optional(input.Description, "description", 1000) ?? $"Tạm ứng hợp đồng {c.ContractNo}";
        return await db.InTransactionAsync<object>(async () =>
        {
            await contracts.ContractAsync(me.TenantId, contractId, forUpdate: true);
            var term = await repo.ContractTermAsync(contractId, "ADVANCE");
            if (isCost)
            {
                if (await repo.ContractPayableAsync(contractId, "ADVANCE") is not null)
                    throw new ConflictException("Hợp đồng đã có đề nghị tạm ứng.", "ADVANCE_EXISTS");
                var no = await numbering.NextAsync("PAYABLE", "CNPT");
                var id = await repo.InsertPayableAsync(me.TenantId, me.CompanyId, no,
                    new PayableNew(c.PartnerId, c.ProjectId, c.Id, "ADVANCE", null, null, term?.Id, description, amount, due), me.UserId);
                await audit.WriteAsync("CREATE_ADVANCE", "fin.Payable", id, null, new { contractId, amount, due });
                return (await repo.GetPayableAsync(me.TenantId, id))!;
            }
            if (await repo.ContractReceivableAsync(contractId, "ADVANCE") is not null)
                throw new ConflictException("Hợp đồng đã có đề nghị tạm ứng.", "ADVANCE_EXISTS");
            var rno = await numbering.NextAsync("RECEIVABLE", "CNPTH");
            var rid = await repo.InsertReceivableAsync(me.TenantId, me.CompanyId, rno,
                new ReceivableNew(c.PartnerId, c.ProjectId, c.Id, "ADVANCE", null, description, amount, due), me.UserId);
            await audit.WriteAsync("CREATE_ADVANCE", "fin.Receivable", rid, null, new { contractId, amount, due });
            return (await repo.GetReceivableAsync(me.TenantId, rid))!;
        });
    }

    /// <summary>Cancels a payable that has never been scheduled nor paid (e.g. an advance requested by mistake). Claim payables follow their claim.</summary>
    public async Task<PayableDetail> CancelPayableAsync(long id, string? reason)
    {
        var p = await repo.PayableAsync(me.TenantId, id);
        if (p is null || p.CompanyId != me.CompanyId) throw new NotFoundException("Công nợ phải trả", id);
        await access.EnsureAsync(p.ProjectId, Permissions.Finance.PayableManage, "Công nợ phải trả", id);
        var why = AdminService.Required(reason, "reason", 1000);
        if (p.SourceType is "PAYMENT_CLAIM" or "AP_INVOICE")
            throw new BusinessRuleException("PAYABLE_FROM_DOCUMENT", "Công nợ từ hồ sơ thanh toán / hóa đơn chỉ hủy theo chứng từ gốc.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.CancelPayableAsync(id, me.UserId))
                throw new BusinessRuleException("PAYABLE_IN_USE", "Công nợ đã được lên kế hoạch chi hoặc đã thanh toán – không thể hủy.");
            await audit.WriteAsync("CANCEL", "fin.Payable", id, new { p.Status }, new { Status = PayableStatus.Cancelled, reason = why });
        });
        return (await repo.GetPayableAsync(me.TenantId, id))!;
    }

    public async Task<ReceivableDetail> CancelReceivableAsync(long id, string? reason)
    {
        var r = await repo.ReceivableAsync(me.TenantId, id);
        if (r is null || r.CompanyId != me.CompanyId) throw new NotFoundException("Công nợ phải thu", id);
        await access.EnsureAsync(r.ProjectId, Permissions.Finance.ReceivableManage, "Công nợ phải thu", id);
        var why = AdminService.Required(reason, "reason", 1000);
        if (r.SourceType == "PAYMENT_CLAIM") throw new BusinessRuleException("RECEIVABLE_FROM_CLAIM", "Công nợ từ hồ sơ thanh toán không hủy trực tiếp.");
        if (r.SourceType == "AR_INVOICE") throw new BusinessRuleException("RECEIVABLE_FROM_INVOICE", "Công nợ từ hóa đơn bán ra chỉ hủy bằng cách hủy hóa đơn.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.CancelReceivableAsync(id, me.UserId))
                throw new BusinessRuleException("RECEIVABLE_IN_USE", "Công nợ đã có tiền thu – không thể hủy.");
            await audit.WriteAsync("CANCEL", "fin.Receivable", id, new { r.Status }, new { Status = ReceivableStatus.Cancelled, reason = why });
        });
        return (await repo.GetReceivableAsync(me.TenantId, id))!;
    }

    // ------------------------------------------------------------ supplier invoices
    public async Task<PagedResult<ApInvoiceListItem>> ListApInvoicesAsync(ApInvoiceQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Finance.PayableView);
        var scope = await authz.GetProjectScopeAsync(Permissions.Finance.PayableView);
        return await repo.ListApInvoicesAsync(me.TenantId, me.CompanyId, q, scope, me.UserId);
    }

    public async Task<ApInvoiceDetail> GetApInvoiceAsync(long id)
    {
        await InvoiceAsync(id, Permissions.Finance.PayableView);
        return await InvoiceDetailAsync(id);
    }

    public async Task<ApInvoiceDetail> CreateApInvoiceAsync(ApInvoiceInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Finance.PayableManage);
        await authz.EnsureProjectAccessAsync(input.ProjectId, Permissions.Finance.PayableManage);
        var id = await db.InTransactionAsync(async () =>
        {
            var clean = await ValidateInvoiceAsync(input, null);
            if (clean.PoId is { } lockPo && input.Lines?.Any(l => l.Matches?.Count > 0) == true)
                await repo.PoForInvoiceAsync(me.TenantId, lockPo, null, forUpdate: true); // serializes the ordered-quantity cap
            var lines = await lineRules.CleanAsync(me.TenantId, input.Lines, clean.PoId, clean.SubtotalAmount, clean.VatAmount, null);
            var newId = await repo.InsertApInvoiceAsync(me.TenantId, me.CompanyId, clean, me.UserId);
            if (lines is not null) await invoiceLines.ReplaceLinesAsync(me.TenantId, newId, lines, me.UserId);
            await audit.WriteAsync("CREATE", "fin.ApInvoice", newId, null, clean);
            return newId;
        });
        return await InvoiceDetailAsync(id);
    }

    public async Task<ApInvoiceDetail> UpdateApInvoiceAsync(long id, ApInvoiceInput input)
    {
        var row = await InvoiceAsync(id, Permissions.Finance.PayableManage);
        if (row.Status != "DRAFT") throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa hóa đơn ở trạng thái Nháp.");
        if (input.ProjectId != row.ProjectId) throw ValidationException.For("projectId", "Không đổi dự án của hóa đơn.");
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            var clean = await ValidateInvoiceAsync(input, id);
            if (clean.PoId is { } lockPo && input.Lines?.Any(l => l.Matches?.Count > 0) == true)
                await repo.PoForInvoiceAsync(me.TenantId, lockPo, id, forUpdate: true); // serializes the ordered-quantity cap
            var lines = await lineRules.CleanAsync(me.TenantId, input.Lines, clean.PoId, clean.SubtotalAmount, clean.VatAmount, id);
            if (!await repo.UpdateApInvoiceAsync(id, clean, rv, me.UserId))
                throw new ConflictException("Hóa đơn đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await invoiceLines.ReplaceLinesAsync(me.TenantId, id, lines ?? [], me.UserId);
            await audit.WriteAsync("UPDATE", "fin.ApInvoice", id, null, clean);
        });
        return await InvoiceDetailAsync(id);
    }

    /// <summary>
    /// Posts a supplier invoice: creates its payable (total incl. VAT). An invoice for a purchase order can never exceed what was ordered (sum of posted
    /// invoices ≤ PO value); its cost already reaches the ledger through stock. An invoice without a PO is a direct project expense and is posted INCURRED –
    /// unless it bills a manual stock receipt (V104, H-06): then only the difference with the receipt's value is INCURRED, the goods being costed when issued.
    /// An invoice attached to a subcontractor payment claim (V060) creates neither payable nor cost: the acceptance carries the cost and the certified
    /// claim the payable and input VAT – the invoice is the claim's tax document.
    /// </summary>
    public async Task<ApInvoiceDetail> PostApInvoiceAsync(long id)
    {
        var row = await InvoiceAsync(id, Permissions.Finance.PayableManage);
        if (row.Status != "DRAFT") throw new BusinessRuleException("INVALID_STATUS", "Chỉ ghi sổ hóa đơn ở trạng thái Nháp.");
        await db.InTransactionAsync(async () =>
        {
            var inv = (await repo.ApInvoiceAsync(me.TenantId, id, forUpdate: true))!;
            if (inv.Status != "DRAFT") throw new ConflictException("Hóa đơn vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            if (await admin.IsDateInClosedPeriodAsync(me.TenantId, me.CompanyId, inv.InvoiceDate))
                throw new BusinessRuleException("PERIOD_CLOSED", $"Ngày hóa đơn {inv.InvoiceDate:dd/MM/yyyy} thuộc kỳ đã khóa sổ.");
            if (inv.PoId is { } poId)
            {
                var po = (await repo.PoForInvoiceAsync(me.TenantId, poId, id, forUpdate: true))!;
                if (po.Status == "CLOSED") throw new BusinessRuleException("PO_SETTLED", $"Đơn hàng {po.PoNo} đã quyết toán – không ghi nhận thêm hóa đơn.");
                if (po.InvoicedSubtotal + inv.SubtotalAmount > po.InvoiceableSubtotal)
                    throw new BusinessRuleException("INVOICE_EXCEEDS_PO",
                        $"Tổng hóa đơn ({po.InvoicedSubtotal + inv.SubtotalAmount:N0}) vượt giá trị đơn hàng {po.PoNo} ({po.InvoiceableSubtotal:N0}" +
                        (po.DiscountAmount > 0 ? $", đã trừ giảm giá {po.DiscountAmount:N0} theo biên bản sai lệch" : "") + ") – không thể thanh toán trùng.");
            }
            if (inv.PaymentClaimId is { } claimId)
            {
                var claim = (await repo.ClaimForInvoiceAsync(me.TenantId, claimId, id, forUpdate: true))!;
                CheckClaimInvoice(claim, inv.SubtotalAmount, inv.VatAmount);
                await repo.SetApInvoiceStatusAsync(id, "POSTED", me.UserId);
                await audit.WriteAsync("POST", "fin.ApInvoice", id, new { inv.Status }, new { Status = "POSTED", claimId, claim.ClaimNo });
                return;
            }
            await CheckOutsideContractAsync(inv.ProjectId, inv.PartnerId, inv.PoId, inv.OutsideContract);
            await CheckStockLinkAsync(inv);
            // H-06: goods received by a manual receipt reach the project when issued (at the receipt's cost); the invoice adds only the price difference
            var receipt = inv.StockDocumentId is { } docId ? await StockReceiptAsync(docId, inv.ProjectId, inv.Id, forUpdate: true) : null;
            var no = await numbering.NextAsync("PAYABLE", "CNPT");
            var invoiceLabel = string.IsNullOrEmpty(inv.InvoiceSeries) ? inv.InvoiceNo : $"{inv.InvoiceSeries}/{inv.InvoiceNo}";
            var payableId = await repo.InsertPayableAsync(me.TenantId, me.CompanyId, no, new PayableNew(inv.PartnerId, inv.ProjectId, null, "AP_INVOICE", inv.Id, null,
                null, $"Hóa đơn {invoiceLabel}", inv.TotalAmount, inv.DueDate ?? inv.InvoiceDate.AddDays(30)), me.UserId);
            if (inv.PoId is null && receipt is null)
                await ledger.PostAtAsync(me.TenantId, me.CompanyId, inv.InvoiceDate, [new LedgerPosting(inv.ProjectId, Ledger.Cost, Ledger.Incurred, null, inv.PartnerId,
                    inv.SubtotalAmount, Ledger.SourceInvoice, inv.Id, 0, $"Chi phí theo hóa đơn {invoiceLabel}")]);
            else if (receipt is not null && inv.SubtotalAmount - receipt.Value is var variance and not 0)
                await ledger.PostAtAsync(me.TenantId, me.CompanyId, inv.InvoiceDate, [new LedgerPosting(inv.ProjectId, Ledger.Cost, Ledger.Incurred, null, inv.PartnerId,
                    variance, Ledger.SourceInvoice, inv.Id, 0, $"Chênh lệch giá hóa đơn {invoiceLabel} so với phiếu nhập {receipt.DocNo}")]);
            await repo.SetApInvoiceStatusAsync(id, "POSTED", me.UserId);
            await audit.WriteAsync("POST", "fin.ApInvoice", id, new { inv.Status }, new { Status = "POSTED", payableId, no });
        });
        return await InvoiceDetailAsync(id);
    }

    /// <summary>Cancels a draft, or a posted invoice whose payable was never scheduled or paid (payable cancelled, expense posting reversed).</summary>
    public async Task<ApInvoiceDetail> CancelApInvoiceAsync(long id, string? reason)
    {
        var row = await InvoiceAsync(id, Permissions.Finance.PayableManage);
        var why = AdminService.Required(reason, "reason", 1000);
        if (row.Status == "CANCELLED") throw new BusinessRuleException("INVALID_STATUS", "Hóa đơn đã hủy.");
        await db.InTransactionAsync(async () =>
        {
            var inv = (await repo.ApInvoiceAsync(me.TenantId, id, forUpdate: true))!;
            if (inv.Status == "POSTED")
            {
                var payableId = await repo.PayableIdOfInvoiceAsync(id);
                if (payableId is { } pid && !await repo.CancelPayableAsync(pid, me.UserId))
                    throw new BusinessRuleException("PAYABLE_IN_USE", "Công nợ của hóa đơn đã được lên kế hoạch chi hoặc thanh toán – không thể hủy hóa đơn.");
                if (inv.PoId is null && inv.PaymentClaimId is null) await ledger.ReverseAsync(me.CompanyId, Ledger.SourceInvoice, id, $"Hủy hóa đơn {inv.InvoiceNo}: {why}");
            }
            await repo.SetApInvoiceStatusAsync(id, "CANCELLED", me.UserId);
            await audit.WriteAsync("CANCEL", "fin.ApInvoice", id, new { inv.Status }, new { Status = "CANCELLED", reason = why });
        });
        return await InvoiceDetailAsync(id);
    }

    /// <summary>
    /// Matches lines of a recorded invoice (draft or posted) to lines of its purchase order. Changes no money: it only says which goods the invoice
    /// bills, for the three-way match. Lines not listed keep their matches; an empty list clears a line's matches.
    /// </summary>
    public async Task<ApInvoiceDetail> UpdateInvoiceMatchesAsync(long id, ApInvoiceMatchesInput input)
    {
        var row = await InvoiceAsync(id, Permissions.Finance.PayableManage);
        if (row.Status == "CANCELLED") throw new BusinessRuleException("INVALID_STATUS", "Hóa đơn đã hủy – không ghép dòng.");
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            // the order row lock serializes matching across invoices of the same order (ordered-quantity cap)
            if (row.PoId is { } poId) await repo.PoForInvoiceAsync(me.TenantId, poId, id, forUpdate: true);
            var matches = await lineRules.CleanMatchesAsync(me.TenantId, id, row.PoId, input.Lines);
            if (!await invoiceLines.ReplaceMatchesAsync(me.TenantId, id, rv, matches, me.UserId))
                throw new ConflictException("Hóa đơn đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("MATCH", "fin.ApInvoice", id, null, new { input.Lines });
        });
        return await InvoiceDetailAsync(id);
    }

    /// <summary>Order lines offered for matching an invoice: ordered, received net of returns, already matched by other invoices.</summary>
    public async Task<IReadOnlyList<PoLineForInvoice>> PoLinesForInvoiceAsync(long poId, long? invoiceId)
    {
        await authz.EnsurePermissionAsync(Permissions.Finance.PayableView);
        var po = await repo.PoForInvoiceAsync(me.TenantId, poId, invoiceId);
        if (po is null || po.CompanyId != me.CompanyId) throw new NotFoundException("Đơn mua hàng", poId);
        await authz.EnsureProjectAccessAsync(po.ProjectId, Permissions.Finance.PayableView);
        return await invoiceLines.PoLinesAsync(me.TenantId, poId, invoiceId);
    }

    private async Task<ApInvoiceDetail> InvoiceDetailAsync(long id) =>
        (await repo.GetApInvoiceAsync(me.TenantId, id))! with { Lines = await invoiceLines.LinesAsync(id) };

    private async Task<ApInvoiceRow> InvoiceAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var row = await repo.ApInvoiceAsync(me.TenantId, id);
        if (row is null || row.CompanyId != me.CompanyId) throw new NotFoundException("Hóa đơn nhà cung cấp", id);
        await authz.EnsureProjectAccessAsync(row.ProjectId, permission);
        return row;
    }

    private async Task<ApInvoiceInput> ValidateInvoiceAsync(ApInvoiceInput i, long? id)
    {
        var projectStatus = await contracts.ProjectStatusAsync(me.TenantId, me.CompanyId, i.ProjectId) ?? throw new NotFoundException("Dự án", i.ProjectId);
        if (projectStatus is not (ProjectStatus.Active or ProjectStatus.Planning or ProjectStatus.OnHold or ProjectStatus.Completed))
            throw new BusinessRuleException("PROJECT_NOT_OPEN", "Dự án đã đóng – không ghi nhận hóa đơn mới.");
        var partner = await contractRepo.PartnerAsync(me.TenantId, i.PartnerId) ?? throw ValidationException.For("partnerId", "Nhà cung cấp không tồn tại.");
        if (!(partner.IsSupplier || partner.IsSubcontractor)) throw ValidationException.For("partnerId", "Đối tác không phải nhà cung cấp / thầu phụ.");
        var no = AdminService.Required(i.InvoiceNo, "invoiceNo", 50);
        var series = AdminService.Optional(i.InvoiceSeries, "invoiceSeries", 20);
        if (i.SubtotalAmount <= 0) throw ValidationException.For("subtotalAmount", "Tiền hàng phải > 0.");
        if (i.VatAmount < 0 || i.VatAmount > i.SubtotalAmount) throw ValidationException.For("vatAmount", "Tiền thuế không hợp lệ.");
        if (i.InvoiceDate > clock.Today) throw ValidationException.For("invoiceDate", "Ngày hóa đơn không được ở tương lai.");
        if (i.DueDate is { } due && due < i.InvoiceDate) throw ValidationException.For("dueDate", "Hạn thanh toán phải sau ngày hóa đơn.");
        if (await repo.ApInvoiceNoExistsAsync(i.PartnerId, series, no, id))
            throw new ConflictException($"Hóa đơn {series}/{no} của nhà cung cấp này đã được ghi nhận (hóa đơn mua vào hoặc phiếu yêu cầu thanh toán chi phí).", "DUPLICATE_INVOICE");
        if (i.PoId is { } poId)
        {
            var po = await repo.PoForInvoiceAsync(me.TenantId, poId, id);
            if (po is null || po.CompanyId != me.CompanyId) throw ValidationException.For("poId", "Đơn mua hàng không tồn tại.");
            if (po.ProjectId != i.ProjectId || po.PartnerId != i.PartnerId) throw ValidationException.For("poId", "Hóa đơn phải cùng dự án và nhà cung cấp với đơn hàng.");
            if (po.Status == "CLOSED") throw new BusinessRuleException("PO_SETTLED", $"Đơn hàng {po.PoNo} đã quyết toán – không ghi nhận thêm hóa đơn.");
            if (po.Status is not ("APPROVED" or "SENT" or "PARTIALLY_RECEIVED" or "RECEIVED"))
                throw new BusinessRuleException("PO_NOT_APPROVED", "Đơn mua hàng chưa được duyệt hoặc đã hủy.");
            if (po.InvoicedSubtotal + i.SubtotalAmount > po.InvoiceableSubtotal)
                throw new BusinessRuleException("INVOICE_EXCEEDS_PO", $"Tổng hóa đơn vượt giá trị đơn hàng {po.PoNo} ({po.InvoiceableSubtotal:N0}" +
                    (po.DiscountAmount > 0 ? $", đã trừ giảm giá {po.DiscountAmount:N0} theo biên bản sai lệch" : "") + ").");
        }
        long? contractId = null;
        if (i.PaymentClaimId is { } claimId)
        {
            if (i.PoId is not null) throw ValidationException.For("paymentClaimId", "Hóa đơn chỉ gắn với đơn hàng hoặc hồ sơ thanh toán, không cả hai.");
            var claim = await repo.ClaimForInvoiceAsync(me.TenantId, claimId, id);
            if (claim is null || claim.CompanyId != me.CompanyId) throw ValidationException.For("paymentClaimId", "Hồ sơ thanh toán không tồn tại.");
            if (claim.Direction != "PAYABLE") throw ValidationException.For("paymentClaimId", "Chỉ gắn hóa đơn mua vào với hồ sơ thanh toán cho thầu phụ / nhà cung cấp.");
            if (claim.ProjectId != i.ProjectId || claim.PartnerId != i.PartnerId)
                throw ValidationException.For("paymentClaimId", $"Hóa đơn phải cùng dự án và cùng đối tác với hồ sơ {claim.ClaimNo} (hợp đồng {claim.ContractNo}).");
            CheckClaimInvoice(claim, i.SubtotalAmount, i.VatAmount);
            contractId = claim.ContractId;
        }
        else if (i.PoId is null)
            await CheckOutsideContractAsync(i.ProjectId, i.PartnerId, null, i.OutsideContract);
        if (i.StockDocumentId is { } docId)
        {
            if (i.PoId is not null || i.PaymentClaimId is not null)
                throw ValidationException.For("stockDocumentId", "Hóa đơn theo đơn hàng hoặc hồ sơ thanh toán không gắn phiếu nhập thủ công – chi phí đã đi theo đơn hàng / nghiệm thu.");
            if (i.DirectCost)
                throw ValidationException.For("directCost", "Hóa đơn gắn phiếu nhập kho không phải chi phí trực tiếp – chi phí vào dự án khi xuất kho.");
            await StockReceiptAsync(docId, i.ProjectId, id);
        }
        return i with
        {
            InvoiceNo = no, InvoiceSeries = series, Description = AdminService.Optional(i.Description, "description", 1000), ContractId = contractId,
            OutsideContract = i.PoId is null && i.PaymentClaimId is null && i.OutsideContract,
            DirectCost = i.PoId is null && i.PaymentClaimId is null && i.StockDocumentId is null && i.DirectCost,
        };
    }

    /// <summary>
    /// H-06: the manual receipt billed by an invoice without order. Only a posted RECEIPT without order, into a warehouse of the invoice's project (or a
    /// company warehouse), billed by no other live invoice. Called again under lock when posting.
    /// </summary>
    private async Task<StockReceiptForInvoice> StockReceiptAsync(long docId, long projectId, long? invoiceId, bool forUpdate = false)
    {
        var doc = await repo.StockReceiptForInvoiceAsync(me.TenantId, docId, invoiceId, forUpdate);
        if (doc is null || doc.CompanyId != me.CompanyId) throw ValidationException.For("stockDocumentId", "Phiếu nhập kho không tồn tại.");
        if (doc.DocType != "RECEIPT" || doc.PoId is not null)
            throw ValidationException.For("stockDocumentId", $"{doc.DocNo} không phải phiếu nhập kho thủ công (không theo đơn mua hàng).");
        if (doc.Status != "POSTED") throw ValidationException.For("stockDocumentId", $"Phiếu nhập {doc.DocNo} chưa ghi sổ – chỉ gắn hóa đơn với hàng đã nhập kho.");
        if (doc.WarehouseProjectId is { } wp && wp != projectId)
            throw ValidationException.For("stockDocumentId", $"Phiếu nhập {doc.DocNo} thuộc kho của dự án khác.");
        if (doc.LinkedInvoiceNo is { } other)
            throw new ConflictException($"Phiếu nhập {doc.DocNo} đã gắn với hóa đơn {other} – một phiếu nhập chỉ được tính tiền một lần.", "STOCK_RECEIPT_INVOICED");
        return doc;
    }

    /// <summary>
    /// H-06: an invoice without order, claim or receipt is posted as a direct cost. While the project still has manual receipts that no invoice bills, the
    /// goods of this invoice may be in one of them (and would be costed again when issued): the user links the receipt or confirms a direct cost.
    /// </summary>
    private async Task CheckStockLinkAsync(ApInvoiceRow inv)
    {
        if (inv.PoId is not null || inv.PaymentClaimId is not null || inv.StockDocumentId is not null || inv.DirectCost) return;
        var open = await repo.UnbilledManualReceiptsAsync(me.TenantId, me.CompanyId, inv.ProjectId);
        if (open.Count > 0)
            throw new BusinessRuleException("INVOICE_STOCK_LINK_REQUIRED",
                $"Dự án còn phiếu nhập kho thủ công chưa có hóa đơn ({string.Join(", ", open.Take(5))}{(open.Count > 5 ? "…" : "")}). Nếu hàng của hóa đơn đã nhập kho, " +
                "gắn hóa đơn với phiếu nhập (chi phí tính khi xuất kho); nếu là dịch vụ / vật tư dùng thẳng không nhập kho, đánh dấu \"Chi phí trực tiếp\" " +
                "để không tính chi phí hai lần.");
    }

    /// <summary>
    /// An invoice of a certified claim bills (part of) that claim: the claim is approved, and the invoices of the claim never exceed its value before VAT
    /// (gross − deductions) nor its VAT – the claim already carries the payable and the input VAT.
    /// </summary>
    private static void CheckClaimInvoice(ClaimInvoiceRef claim, decimal subtotal, decimal vat)
    {
        if (claim.Status != "CERTIFIED")
            throw new BusinessRuleException("CLAIM_NOT_CERTIFIED", $"Hồ sơ thanh toán {claim.ClaimNo} chưa được duyệt – chỉ gắn hóa đơn với hồ sơ đã duyệt.");
        if (claim.InvoicedSubtotal + subtotal > claim.ValueBeforeVat)
            throw new BusinessRuleException("INVOICE_EXCEEDS_CLAIM",
                $"Tổng tiền hàng của các hóa đơn ({claim.InvoicedSubtotal + subtotal:N0}) vượt giá trị hồ sơ {claim.ClaimNo} trước thuế ({claim.ValueBeforeVat:N0}).");
        if (claim.InvoicedVat + vat > claim.VatAmount)
            throw new BusinessRuleException("INVOICE_EXCEEDS_CLAIM",
                $"Tổng tiền thuế của các hóa đơn ({claim.InvoicedVat + vat:N0}) vượt tiền thuế của hồ sơ {claim.ClaimNo} ({claim.VatAmount:N0}).");
    }

    /// <summary>
    /// An invoice without order or claim is a direct project cost. When its partner holds a cost contract on the project, the work of that contract is
    /// already a cost through its acceptances: the invoice must either be attached to the contract's payment claim, or be confirmed as outside the contract.
    /// </summary>
    private async Task CheckOutsideContractAsync(long projectId, long partnerId, long? poId, bool outsideContract)
    {
        if (poId is not null || outsideContract) return;
        var contractNos = await repo.CostContractsOfPartnerAsync(me.TenantId, me.CompanyId, projectId, partnerId);
        if (contractNos.Count > 0)
            throw new BusinessRuleException("INVOICE_UNDER_CONTRACT",
                $"Đối tác có hợp đồng {string.Join(", ", contractNos)} trên dự án này. Hóa đơn của hợp đồng phải gắn với hồ sơ thanh toán để không tính chi phí hai lần; " +
                "nếu hóa đơn là hàng hóa / dịch vụ ngoài hợp đồng, đánh dấu \"Ngoài hợp đồng\".");
    }
}

/// <summary>
/// Company bank accounts and their transactions. Balance = opening balance + IN − OUT of posted transactions; "available" also deducts the minimum balance
/// and payment orders not yet confirmed. Transactions linked to a payment voucher or a receipt are corrected only through their document.
/// </summary>
public sealed class BankService(IFinanceRepository repo, IContractRepository contractRepo, ICurrentUser me, IAuthorizationService authz, IDbSession db,
    IAuditService audit, IAdminRepository admin, IClock clock, StatementLineLink statementLines)
{
    public async Task<IReadOnlyList<BankAccountDto>> ListAsync(bool activeOnly)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankView);
        return await repo.ListBankAccountsAsync(me.TenantId, me.CompanyId, activeOnly);
    }

    public async Task<BankAccountDto> GetAsync(long id)
    {
        await AccountAsync(id, Permissions.Payment.BankView);
        return (await repo.GetBankAccountAsync(me.TenantId, id))!;
    }

    public async Task<BankAccountDto> CreateAsync(BankAccountInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankManage);
        var id = await db.InTransactionAsync(async () =>
        {
            var (clean, currencyId) = await ValidateAsync(input, null);
            var newId = await repo.InsertBankAccountAsync(me.TenantId, me.CompanyId, clean, currencyId, me.UserId);
            await audit.WriteAsync("CREATE", "pay.BankAccount", newId, null, clean);
            return newId;
        });
        return (await repo.GetBankAccountAsync(me.TenantId, id))!;
    }

    public async Task<BankAccountDto> UpdateAsync(long id, BankAccountInput input)
    {
        var row = await AccountAsync(id, Permissions.Payment.BankManage);
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            var (clean, currencyId) = await ValidateAsync(input, id);
            var locked = row.Transactions > 0 || row.PendingOut > 0;
            var opening = locked ? (await repo.GetBankAccountAsync(me.TenantId, id))!.OpeningBalance : clean.OpeningBalance;
            if (locked && (clean.CurrencyCode != row.CurrencyCode || clean.OpeningDate != row.OpeningDate || clean.OpeningBalance != opening
                           || clean.AccountType != row.AccountType))
                throw new BusinessRuleException("BANK_ACCOUNT_IN_USE", "Tài khoản đã phát sinh giao dịch – không đổi loại tài khoản, tiền tệ, ngày và số dư đầu kỳ.");
            if (!await repo.UpdateBankAccountAsync(id, clean, currencyId, locked, rv, me.UserId))
                throw new ConflictException("Tài khoản đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE", "pay.BankAccount", id, null, new { clean, openingBalanceLocked = locked });
        });
        return (await repo.GetBankAccountAsync(me.TenantId, id))!;
    }

    public async Task<BankAccountDto> SetStatusAsync(long id, string status)
    {
        var row = await AccountAsync(id, Permissions.Payment.BankManage);
        if (status is not ("ACTIVE" or "CLOSED")) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        if (status == "CLOSED" && row.PendingOut > 0) throw new BusinessRuleException("BANK_ACCOUNT_IN_USE", "Còn lệnh chi chưa xác nhận trên tài khoản.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetBankAccountStatusAsync(id, status, me.UserId);
            await audit.WriteAsync("STATUS", "pay.BankAccount", id, new { row.Status }, new { Status = status });
        });
        return (await repo.GetBankAccountAsync(me.TenantId, id))!;
    }

    public async Task<PagedResult<BankTxnDto>> TransactionsAsync(long id, BankTxnQuery q)
    {
        await AccountAsync(id, Permissions.Payment.BankView);
        if (q.Direction is not null and not ("IN" or "OUT")) throw ValidationException.For("direction", "Chiều giao dịch không hợp lệ.");
        return await repo.ListTransactionsAsync(me.TenantId, id, q);
    }

    /// <summary>Manual transaction from the bank statement that belongs to no payable / receivable (bank fees, interest, internal transfers).</summary>
    public async Task<BankTxnDto> AddTransactionAsync(long id, BankTxnInput input)
    {
        await AccountAsync(id, Permissions.Payment.BankManage);
        if (input.Direction is not ("IN" or "OUT")) throw ValidationException.For("direction", "Chiều giao dịch không hợp lệ.");
        if (input.Amount <= 0) throw ValidationException.For("amount", "Số tiền phải > 0.");
        var date = input.TxnDate ?? clock.Today;
        if (date > clock.Today) throw ValidationException.For("txnDate", "Ngày giao dịch không được ở tương lai.");
        var description = AdminService.Required(input.Description, "description", 1000);
        var reference = AdminService.Optional(input.Reference, "reference", 100);
        var txnId = await db.InTransactionAsync(async () =>
        {
            var a = (await repo.BankAccountAsync(me.TenantId, id, forUpdate: true))!;
            var line = input.StatementLineId is { } lineId ? await statementLines.LockAsync(lineId, id, input.Direction, input.Amount, date, "txnDate") : null;
            if (line is not null) reference ??= line.Reference;
            if (a.Status != "ACTIVE") throw new BusinessRuleException("BANK_ACCOUNT_CLOSED", "Tài khoản ngân hàng đã đóng.");
            if (date < a.OpeningDate) throw ValidationException.For("txnDate", "Ngày giao dịch trước ngày mở số dư của tài khoản.");
            if (await admin.IsDateInClosedPeriodAsync(me.TenantId, me.CompanyId, date))
                throw new BusinessRuleException("PERIOD_CLOSED", $"Ngày {date:dd/MM/yyyy} thuộc kỳ kế toán đã khóa sổ.");
            if (input.Direction == "OUT" && a.Balance - input.Amount < 0)
                throw new BusinessRuleException("INSUFFICIENT_BALANCE", $"Số dư tài khoản ({a.Balance:N0}) không đủ cho giao dịch chi.");
            if (reference is not null && await repo.ExternalRefExistsAsync(id, reference))
                throw new ConflictException($"Số tham chiếu '{reference}' đã được ghi nhận trên tài khoản này.", "DUPLICATE_BANK_REFERENCE");
            var newId = await repo.InsertTransactionAsync(me.TenantId, me.CompanyId, new BankTxnNew(id, date, input.Direction, input.Amount, description,
                AdminService.Optional(input.CounterpartyName, "counterpartyName", 255), reference, reference, line is null ? "MANUAL" : "STATEMENT_IMPORT",
                null, null), me.UserId);
            if (line is not null) await statementLines.LinkAsync(line, newId);
            await audit.WriteAsync("CREATE", "pay.BankTransaction", newId, null, new { id, date, input.Direction, input.Amount, reference, statementLineId = line?.Id });
            return newId;
        });
        return (await repo.ListTransactionsAsync(me.TenantId, id, new BankTxnQuery { PageSize = 200 })).Items.First(t => t.Id == txnId);
    }

    public async Task VoidTransactionAsync(long id, long txnId, string? reason)
    {
        await AccountAsync(id, Permissions.Payment.BankManage);
        var why = AdminService.Required(reason, "reason", 1000);
        await db.InTransactionAsync(async () =>
        {
            var t = await repo.TransactionAsync(me.TenantId, txnId, forUpdate: true);
            if (t is null || t.BankAccountId != id) throw new NotFoundException("Giao dịch ngân hàng", txnId);
            if (t.Status != "POSTED") throw new BusinessRuleException("INVALID_STATUS", "Giao dịch đã hủy.");
            if (t.PaymentVoucherId is not null || t.ReceivableId is not null || t.ReceiptVoucherId is not null || t.IsRefund || t.CashVoucherId is not null)
                throw new BusinessRuleException("TXN_LINKED", "Giao dịch gắn với phiếu chi / khoản thu – điều chỉnh qua chứng từ gốc.");
            if (await admin.IsDateInClosedPeriodAsync(me.TenantId, me.CompanyId, t.TxnDate))
                throw new BusinessRuleException("PERIOD_CLOSED", "Giao dịch thuộc kỳ kế toán đã khóa sổ.");
            if (t.Direction == "IN")
            {
                var a = (await repo.BankAccountAsync(me.TenantId, id, forUpdate: true))!;
                if (a.Balance - t.Amount < 0) throw new BusinessRuleException("INSUFFICIENT_BALANCE", "Hủy giao dịch thu sẽ làm số dư âm.");
            }
            await repo.VoidTransactionAsync(txnId, me.UserId);
            await audit.WriteAsync("VOID", "pay.BankTransaction", txnId, new { t.Status }, new { Status = "VOID", reason = why });
        });
    }

    private async Task<BankAccountRow> AccountAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var row = await repo.BankAccountAsync(me.TenantId, id);
        if (row is null || row.CompanyId != me.CompanyId) throw new NotFoundException("Tài khoản ngân hàng", id);
        return row;
    }

    private async Task<(BankAccountInput, long)> ValidateAsync(BankAccountInput i, long? id)
    {
        var code = AdminService.Required(i.AccountCode, "accountCode", 50).ToUpperInvariant();
        var type = (i.AccountType ?? BankAccountType.Bank).Trim().ToUpperInvariant();
        if (type is not (BankAccountType.Bank or BankAccountType.Cash)) throw ValidationException.For("accountType", "Loại tài khoản không hợp lệ.");
        var cash = type == BankAccountType.Cash;
        var bank = cash ? AdminService.Optional(i.BankName, "bankName", 150) ?? "Tiền mặt" : AdminService.Required(i.BankName, "bankName", 150);
        var accountNo = cash ? AdminService.Optional(i.AccountNo, "accountNo", 50) ?? code : AdminService.Required(i.AccountNo, "accountNo", 50);
        var currency = (i.CurrencyCode ?? "").Trim().ToUpperInvariant();
        var currencyId = await contractRepo.FindCurrencyIdAsync(currency) ?? throw ValidationException.For("currencyCode", "Tiền tệ không hợp lệ.");
        if (i.OpeningBalance < 0) throw ValidationException.For("openingBalance", "Số dư đầu kỳ không được âm.");
        if (i.MinimumBalance < 0) throw ValidationException.For("minimumBalance", "Số dư tối thiểu không được âm.");
        if (i.OpeningDate > clock.Today) throw ValidationException.For("openingDate", "Ngày số dư đầu kỳ không được ở tương lai.");
        if (await repo.BankAccountCodeExistsAsync(me.CompanyId, code, id)) throw new ConflictException($"Mã tài khoản '{code}' đã tồn tại.", "DUPLICATE_CODE");
        if (await repo.BankAccountNoExistsAsync(me.CompanyId, bank, accountNo, id))
            throw new ConflictException("Số tài khoản tại ngân hàng này đã được khai báo.", "DUPLICATE_ACCOUNT_NO");
        return (i with
        {
            AccountCode = code, BankName = bank, AccountNo = accountNo, CurrencyCode = currency, AccountType = type,
            AccountName = AdminService.Required(i.AccountName, "accountName", 150), BankBranch = AdminService.Optional(i.BankBranch, "bankBranch", 150),
        }, currencyId);
    }
}
