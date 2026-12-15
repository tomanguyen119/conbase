using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Contracts;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

public static class CashVoucherStatus
{
    public const string Posted = "POSTED";
    public const string Cancelled = "CANCELLED";
    public static readonly string[] All = [Posted, Cancelled];
}

/// <summary>What an other receipt / payment voucher is for. Fixed list: reports group by it, so codes never change meaning.</summary>
public static class CashVoucherCategory
{
    public const string Transfer = "TRANSFER";
    public static readonly string[] In = ["INTEREST", "LOAN_IN", "CAPITAL", "DEPOSIT_RETURN", "TAX_REFUND", "ASSET_SALE", "OTHER_IN"];
    public static readonly string[] Out = ["BANK_FEE", "LOAN_REPAY", "TAX", "SALARY", "DEPOSIT", "OTHER_OUT", Transfer];
    public static bool Valid(string direction, string category) => (direction == "IN" ? In : Out).Contains(category);
}

public sealed class CashVoucherQuery : ListQuery
{
    public string? Direction { get; set; }
    public string? Category { get; set; }
    /// <summary>Vouchers moving money on this account (as source or, for a transfer, as target).</summary>
    public long? BankAccountId { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
}

public sealed record CashVoucherListItem(long Id, string VoucherNo, DateOnly VoucherDate, string Direction, string Category, long BankAccountId,
    string BankAccountCode, long? TargetAccountId, string? TargetAccountCode, decimal Amount, long? PartnerId, string? PartnerName, string? PersonName,
    string? Reference, string Description, string Status);

/// <summary>Posted vouchers of the filter (cancelled ones excluded from the amounts). A transfer counts as money out of its source account only.</summary>
public sealed record CashVoucherSummary(int InCount, decimal InAmount, int OutCount, decimal OutAmount, int TransferCount, decimal TransferAmount,
    int Cancelled);

public sealed record CashVoucherTxnDto(long Id, long BankAccountId, string BankAccountCode, DateOnly TxnDate, string Direction, decimal Amount, string Status,
    bool IsReconciled);

public sealed record CashVoucherDetail(long Id, string VoucherNo, DateOnly VoucherDate, string Direction, string Category, long BankAccountId,
    string BankAccountCode, string BankName, string BankAccountNo, string AccountType, long? TargetAccountId, string? TargetAccountCode,
    string? TargetBankName, string? TargetAccountType, decimal Amount, long? PartnerId, string? PartnerName, string? PartnerTaxCode, string? PartnerAddress,
    string? PersonName, string? Reference, string Description, string? OriginalDocs, string Status, string? CancelReason, DateTime? CancelledAt,
    string? CancelledByName, DateTime CreatedAt, string? CreatedByName, string CompanyName, string? CompanyTaxCode, string? CompanyAddress,
    string CurrencyCode)
{
    public IReadOnlyList<CashVoucherTxnDto> Transactions { get; init; } = [];
    public bool CanManage { get; init; }
}

/// <summary>
/// An other receipt / payment. <c>TargetAccountId</c> only for category TRANSFER (OUT): the money goes into that own account. <c>StatementLineId</c>:
/// the bank statement line the money comes from – date, amount and account must equal the line's.
/// </summary>
public sealed record CashVoucherInput(string Direction, string Category, long BankAccountId, long? TargetAccountId, DateOnly? VoucherDate, decimal Amount,
    long? PartnerId, string? PersonName, string? Reference, string? Description, string? OriginalDocs, long? StatementLineId = null);

// persistence
public sealed record CashVoucherRow(long Id, long CompanyId, string VoucherNo, string Direction, string Category, long BankAccountId, long? TargetAccountId,
    DateOnly VoucherDate, decimal Amount, string Status);
public sealed record CashVoucherNew(string Direction, string Category, long BankAccountId, long? TargetAccountId, DateOnly VoucherDate, decimal Amount,
    long? PartnerId, string? PersonName, string? Reference, string Description, string? OriginalDocs);
public sealed record CashVoucherTxnRow(long Id, long BankAccountId, string Direction, decimal Amount, string Status);

public interface ICashVoucherRepository
{
    Task<PagedResult<CashVoucherListItem>> ListAsync(long tenantId, long companyId, CashVoucherQuery q);
    Task<CashVoucherSummary> SummaryAsync(long tenantId, long companyId, CashVoucherQuery q);
    Task<CashVoucherRow?> RowAsync(long tenantId, long id, bool forUpdate = false);
    Task<CashVoucherDetail?> GetAsync(long tenantId, long id);
    Task<long> InsertAsync(long tenantId, long companyId, string no, CashVoucherNew v, long userId);
    Task<IReadOnlyList<CashVoucherTxnRow>> TransactionsAsync(long voucherId);
    Task<bool> SetCancelledAsync(long id, string reason, long userId);
}

/// <summary>
/// Other receipt / payment vouchers (phiếu thu / chi khác): money in or out of a company bank account or cash fund that settles no receivable and no
/// payable – bank fees, interest, loans, capital, taxes, deposits – and transfers between the company's own accounts (one voucher, an OUT transaction
/// on the source account and an IN transaction on the target). A voucher has its own number (PTK / PCK), is posted when created and is corrected by
/// cancelling it with a reason: its transactions are voided (bank statement lines matched to them become unmatched). Project costs do not go through
/// these vouchers – they are expense requests / payables, so the project ledger is untouched. Every change locks the accounts in Id order.
/// </summary>
public sealed class CashVoucherService(ICashVoucherRepository repo, IFinanceRepository finance, IContractRepository contracts, ICurrentUser me,
    IAuthorizationService authz, IDbSession db, IAuditService audit, INumberingService numbering, IAdminRepository admin, IClock clock,
    StatementLineLink statementLines)
{
    public async Task<PagedResult<CashVoucherListItem>> ListAsync(CashVoucherQuery q)
    {
        await ValidateQueryAsync(q);
        return await repo.ListAsync(me.TenantId, me.CompanyId, q);
    }

    public async Task<CashVoucherSummary> SummaryAsync(CashVoucherQuery q)
    {
        await ValidateQueryAsync(q);
        return await repo.SummaryAsync(me.TenantId, me.CompanyId, q);
    }

    public async Task<CashVoucherDetail> GetAsync(long id)
    {
        await LoadAsync(id, Permissions.Payment.BankView);
        return await DetailAsync(id);
    }

    public async Task<CashVoucherDetail> CreateAsync(CashVoucherInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankManage);
        var direction = (input.Direction ?? "").Trim().ToUpperInvariant();
        if (direction is not ("IN" or "OUT")) throw ValidationException.For("direction", "Chiều tiền không hợp lệ.");
        var category = (input.Category ?? "").Trim().ToUpperInvariant();
        if (!CashVoucherCategory.Valid(direction, category)) throw ValidationException.For("category", "Chọn nội dung thu / chi.");
        var transfer = category == CashVoucherCategory.Transfer;
        if (transfer && input.TargetAccountId is null) throw ValidationException.For("targetAccountId", "Chọn tài khoản / quỹ nhận tiền.");
        if (!transfer && input.TargetAccountId is not null) throw ValidationException.For("targetAccountId", "Chỉ chuyển tiền nội bộ mới có tài khoản nhận.");
        if (transfer && input.TargetAccountId == input.BankAccountId) throw ValidationException.For("targetAccountId", "Tài khoản nhận phải khác tài khoản chuyển.");
        if (input.Amount <= 0 || input.Amount != decimal.Round(input.Amount, 0)) throw ValidationException.For("amount", "Số tiền phải > 0 và là số nguyên đồng.");
        var date = input.VoucherDate ?? clock.Today;
        if (date > clock.Today) throw ValidationException.For("voucherDate", "Ngày chứng từ không được ở tương lai.");
        var description = AdminService.Required(input.Description, "description", 1000);
        var reference = AdminService.Optional(input.Reference, "reference", 100);
        var person = AdminService.Optional(input.PersonName, "personName", 255);
        var docs = AdminService.Optional(input.OriginalDocs, "originalDocs", 255);
        if (transfer && input.PartnerId is not null) throw ValidationException.For("partnerId", "Chuyển tiền nội bộ không có đối tác.");
        var partner = input.PartnerId is { } pid
            ? await contracts.PartnerAsync(me.TenantId, pid) ?? throw ValidationException.For("partnerId", "Đối tác không tồn tại.")
            : null;

        var id = await db.InTransactionAsync(async () =>
        {
            // accounts locked in Id order: two transfers between the same accounts never deadlock
            var ids = new[] { input.BankAccountId, input.TargetAccountId ?? input.BankAccountId }.Distinct().Order().ToList();
            var accounts = new Dictionary<long, BankAccountRow>();
            foreach (var aid in ids)
            {
                var a = await finance.BankAccountAsync(me.TenantId, aid, forUpdate: true);
                if (a is null || a.CompanyId != me.CompanyId)
                    throw ValidationException.For(aid == input.BankAccountId ? "bankAccountId" : "targetAccountId", "Tài khoản không tồn tại.");
                accounts[aid] = a;
            }
            var source = accounts[input.BankAccountId];
            var target = input.TargetAccountId is { } tid ? accounts[tid] : null;
            foreach (var a in accounts.Values)
            {
                if (a.Status != "ACTIVE") throw new BusinessRuleException("BANK_ACCOUNT_CLOSED", $"Tài khoản {a.AccountCode} đã đóng.");
                if (date < a.OpeningDate) throw ValidationException.For("voucherDate", $"Ngày trước ngày mở số dư của tài khoản {a.AccountCode}.");
            }
            if (target is not null && target.CurrencyCode != source.CurrencyCode)
                throw ValidationException.For("targetAccountId", "Chỉ chuyển giữa hai tài khoản cùng loại tiền.");
            if (await admin.IsDateInClosedPeriodAsync(me.TenantId, me.CompanyId, date))
                throw new BusinessRuleException("PERIOD_CLOSED", $"Ngày {date:dd/MM/yyyy} thuộc kỳ kế toán đã khóa sổ.");
            if (direction == "OUT" && source.Balance - input.Amount < 0)
                throw new BusinessRuleException("INSUFFICIENT_BALANCE", $"Số dư tài khoản {source.AccountCode} ({source.Balance:N0}) không đủ để chi.");

            var sides = new List<(long, string)> { (source.Id, direction) };
            if (target is not null) sides.Add((target.Id, "IN"));
            var line = input.StatementLineId is { } lineId ? await statementLines.LockAsync(lineId, sides, input.Amount, date, "voucherDate") : null;
            if (line is not null) reference ??= line.Reference;
            if (reference is not null)
                foreach (var a in accounts.Values)
                    if (await finance.ExternalRefExistsAsync(a.Id, reference))
                        throw new ConflictException($"Số tham chiếu '{reference}' đã được ghi nhận trên tài khoản {a.AccountCode}.", "DUPLICATE_BANK_REFERENCE");

            var no = direction == "IN" ? await numbering.NextAsync("OTHER_RECEIPT", "PTK") : await numbering.NextAsync("OTHER_PAYMENT", "PCK");
            var voucherId = await repo.InsertAsync(me.TenantId, me.CompanyId, no, new CashVoucherNew(direction, category, source.Id, target?.Id, date,
                input.Amount, partner is null ? null : input.PartnerId, person, reference, description, docs), me.UserId);
            var counterparty = person ?? partner?.PartnerName;
            var txnId = await finance.InsertTransactionAsync(me.TenantId, me.CompanyId, new BankTxnNew(source.Id, date, direction, input.Amount,
                $"{no} – {description}", target is null ? counterparty : $"Chuyển sang {target.AccountCode}", reference ?? no, reference,
                line is not null && line.BankAccountId == source.Id ? "STATEMENT_IMPORT" : "MANUAL", null, null) { CashVoucherId = voucherId }, me.UserId);
            long? targetTxnId = null;
            if (target is not null)
                targetTxnId = await finance.InsertTransactionAsync(me.TenantId, me.CompanyId, new BankTxnNew(target.Id, date, "IN", input.Amount,
                    $"{no} – {description}", $"Chuyển từ {source.AccountCode}", reference ?? no, reference,
                    line is not null && line.BankAccountId == target.Id ? "STATEMENT_IMPORT" : "MANUAL", null, null) { CashVoucherId = voucherId }, me.UserId);
            if (line is not null) await statementLines.LinkAsync(line, line.BankAccountId == source.Id ? txnId : targetTxnId!.Value);
            await audit.WriteAsync("CREATE", "pay.CashVoucher", voucherId, null,
                new { no, direction, category, account = source.AccountCode, target = target?.AccountCode, date, input.Amount, input.PartnerId, reference,
                      txnId, targetTxnId, statementLineId = line?.Id });
            return voucherId;
        });
        return await DetailAsync(id);
    }

    /// <summary>
    /// Cancels a voucher recorded by mistake: voids its transactions. Refused in a closed period and when an account would go negative (money that came
    /// in has already been spent).
    /// </summary>
    public async Task<CashVoucherDetail> CancelAsync(long id, string? reason)
    {
        var row = await LoadAsync(id, Permissions.Payment.BankManage);
        var why = AdminService.Required(reason, "reason", 1000);
        if (row.Status != CashVoucherStatus.Posted) throw new BusinessRuleException("INVALID_STATUS", "Chứng từ đã hủy.");
        await db.InTransactionAsync(async () =>
        {
            var v = (await repo.RowAsync(me.TenantId, id, forUpdate: true))!;
            if (v.Status != CashVoucherStatus.Posted) throw new ConflictException("Chứng từ vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            if (await admin.IsDateInClosedPeriodAsync(me.TenantId, me.CompanyId, v.VoucherDate))
                throw new BusinessRuleException("PERIOD_CLOSED", $"Ngày {v.VoucherDate:dd/MM/yyyy} thuộc kỳ kế toán đã khóa sổ – không thể hủy chứng từ.");
            var txns = (await repo.TransactionsAsync(id)).Where(t => t.Status == "POSTED").ToList();
            foreach (var aid in txns.Select(t => t.BankAccountId).Distinct().Order())
            {
                var a = (await finance.BankAccountAsync(me.TenantId, aid, forUpdate: true))!;
                var delta = txns.Where(t => t.BankAccountId == aid).Sum(t => t.Direction == "IN" ? -t.Amount : t.Amount);
                if (a.Balance + delta < 0)
                    throw new BusinessRuleException("INSUFFICIENT_BALANCE", $"Hủy chứng từ sẽ làm số dư tài khoản {a.AccountCode} âm.");
            }
            foreach (var t in txns) await finance.VoidTransactionAsync(t.Id, me.UserId);
            if (!await repo.SetCancelledAsync(id, why, me.UserId))
                throw new ConflictException("Chứng từ vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("CANCEL", "pay.CashVoucher", id, new { v.Status },
                new { Status = CashVoucherStatus.Cancelled, reason = why, voided = txns.Select(t => t.Id).ToList() });
        });
        return await DetailAsync(id);
    }

    private async Task ValidateQueryAsync(CashVoucherQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankView);
        if (q.Direction is not null and not ("IN" or "OUT")) throw ValidationException.For("direction", "Chiều tiền không hợp lệ.");
        if (q.Category is not null && !CashVoucherCategory.In.Contains(q.Category) && !CashVoucherCategory.Out.Contains(q.Category))
            throw ValidationException.For("category", "Nội dung không hợp lệ.");
        if (q.Status is not null && !CashVoucherStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        if (q.From is { } f && q.To is { } t && t < f) throw ValidationException.For("to", "Đến ngày phải sau từ ngày.");
    }

    private async Task<CashVoucherRow> LoadAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var row = await repo.RowAsync(me.TenantId, id);
        if (row is null || row.CompanyId != me.CompanyId) throw new NotFoundException("Phiếu thu / chi khác", id);
        return row;
    }

    private async Task<CashVoucherDetail> DetailAsync(long id)
    {
        var d = (await repo.GetAsync(me.TenantId, id))!;
        return d with { CanManage = await authz.HasPermissionAsync(Permissions.Payment.BankManage) };
    }
}
