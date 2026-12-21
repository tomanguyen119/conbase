using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Contracts;
using Conbase.Application.Purchasing;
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
    /// <summary>
    /// LOAN_REPAY = loan principal paid back; LOAN_INTEREST (Đợt 1, M-05) = interest on a loan, kept apart because only the interest may become
    /// project cost.
    /// </summary>
    public static readonly string[] Out = ["BANK_FEE", "LOAN_REPAY", "TAX", "SALARY", "DEPOSIT", "OTHER_OUT", Transfer, LoanInterest];
    public const string LoanInterest = "LOAN_INTEREST";
    public const string Salary = "SALARY";
    public static bool Valid(string direction, string category) => (direction == "IN" ? In : Out).Contains(category);
    /// <summary>
    /// Payments whose cost may be charged to projects (bank fees, loan interest, salaries, other). Never loan principal (LOAN_REPAY) nor taxes (TAX):
    /// paying back a loan or paying a tax is not a project cost (decision Q4, M-05). Allocations made before that rule can still be removed.
    /// </summary>
    public static readonly string[] Allocatable = ["BANK_FEE", LoanInterest, Salary, "OTHER_OUT"];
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
    string? Reference, string Description, string Status, decimal? TargetAmount = null);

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
    string CurrencyCode, decimal? TargetAmount = null, string? TargetCurrencyCode = null)
{
    public IReadOnlyList<CashVoucherTxnDto> Transactions { get; init; } = [];
    /// <summary>Parts of the payment charged to projects (V044); the rest is a company-level cost.</summary>
    public IReadOnlyList<CashVoucherAllocationDto> Allocations { get; init; } = [];
    /// <summary>The cash count (biên bản kiểm kê quỹ) whose difference this voucher settles.</summary>
    public long? CashCountId { get; init; }
    public string? CashCountNo { get; init; }
    /// <summary>The asset disposal whose proceeds / cost the voucher collects / pays (V051).</summary>
    public long? EquipmentDisposalId { get; init; }
    public string? EquipmentDisposalNo { get; init; }
    public long? EquipmentId { get; init; }
    public string? EquipmentCode { get; init; }
    /// <summary>How the allocation was worked out (V050, <see cref="AllocationBasis"/>); null = not allocated or allocated before V050.</summary>
    public string? AllocationBasis { get; init; }
    public DateOnly? AllocationFrom { get; init; }
    public DateOnly? AllocationTo { get; init; }
    public bool CanManage { get; init; }
    public bool CanAllocate => Status == CashVoucherStatus.Posted && Direction == "OUT" && CashVoucherCategory.Allocatable.Contains(Category);
}

public sealed record CashVoucherAllocationDto(long Id, long ProjectId, string ProjectCode, string ProjectName, long? CostCodeId, string? CostCode,
    string? CostName, decimal Amount, string? Note, decimal? Ratio);
/// <summary><c>Ratio</c> (V050): the project's share when the split was proposed by a ratio basis (0 &lt; ratio &lt;= 1, 6 decimals).</summary>
public sealed record CashVoucherAllocationLine(long ProjectId, long? CostCodeId, decimal Amount, string? Note, decimal? Ratio = null);
/// <summary>
/// The new allocation of the voucher (replaces the earlier one); empty = the whole payment stays a company-level cost. <c>Basis</c> / <c>From</c> /
/// <c>To</c> (V050): how the split was worked out – kept with the voucher; null basis = MANUAL.
/// </summary>
public sealed record CashVoucherAllocationInput(IReadOnlyList<CashVoucherAllocationLine>? Lines)
{
    public string? Basis { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    /// <summary>
    /// Salary vouchers (M-04): the user confirms that the salary charged to a project is NOT the labour cost HrOnline already brought for the same
    /// project and period (<see cref="LaborCostGuard"/>); without it such an allocation is refused (LABOR_COST_OVERLAP).
    /// </summary>
    public bool ConfirmLaborOverlap { get; init; }
}
public sealed record CashVoucherAllocationBasisRow(string? AllocationBasis, DateOnly? AllocationFrom, DateOnly? AllocationTo);

/// <summary>
/// An other receipt / payment. <c>TargetAccountId</c> only for category TRANSFER (OUT): the money goes into that own account. <c>StatementLineId</c>:
/// the bank statement line the money comes from – date, amount and account must equal the line's.
/// </summary>
public sealed record CashVoucherInput(string Direction, string Category, long BankAccountId, long? TargetAccountId, DateOnly? VoucherDate, decimal Amount,
    long? PartnerId, string? PersonName, string? Reference, string? Description, string? OriginalDocs, long? StatementLineId = null)
{
    /// <summary>The cash count whose difference the voucher settles (V044): OTHER_IN for a surplus, OTHER_OUT for a shortage, amount = the difference.</summary>
    public long? CashCountId { get; init; }
    /// <summary>
    /// The asset disposal (biên bản thanh lý, V051) the voucher is for: an other receipt ASSET_SALE collecting its proceeds, or an other payment
    /// OTHER_OUT of its cost; the amount may not exceed what is still outstanding.
    /// </summary>
    public long? EquipmentDisposalId { get; init; }
    /// <summary>
    /// A transfer to an account of another currency (V058, mua / bán ngoại tệ): the amount received on the target account, in its currency (at most
    /// the currency's decimals – core.Currency.DecimalPlaces: whole đồng for VND). Required then, refused otherwise.
    /// </summary>
    public decimal? TargetAmount { get; init; }
}

// persistence
public sealed record CashVoucherRow(long Id, long CompanyId, string VoucherNo, string Direction, string Category, long BankAccountId, long? TargetAccountId,
    DateOnly VoucherDate, decimal Amount, string Status);
public sealed record CashVoucherNew(string Direction, string Category, long BankAccountId, long? TargetAccountId, DateOnly VoucherDate, decimal Amount,
    long? PartnerId, string? PersonName, string? Reference, string Description, string? OriginalDocs, decimal? TargetAmount = null);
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
    Task<IReadOnlyList<CashVoucherAllocationDto>> AllocationsAsync(long voucherId);
    /// <summary>Deletes the voucher's allocation rows and inserts the new ones; returns the new ids in input order.</summary>
    Task<IReadOnlyList<long>> ReplaceAllocationsAsync(long voucherId, IReadOnlyList<CashVoucherAllocationLine> lines, long userId);
    Task SetAllocationBasisAsync(long voucherId, string? basis, DateOnly? from, DateOnly? to);
    Task SetEquipmentDisposalAsync(long voucherId, long disposalId);
    Task<long?> EquipmentDisposalIdAsync(long voucherId);
    Task<CashVoucherAllocationBasisRow?> AllocationBasisAsync(long voucherId);
    /// <summary>
    /// Open projects (planning / active / on hold / completed) of the company in the user's scope, with their weight for the basis: COST / REVENUE =
    /// ledger INCURRED in [from, to] (cash voucher allocations excluded, so a split never feeds on itself); CONTRACT_VALUE = the project's contract
    /// value; PERCENT = 0. <c>projectIds</c> null = all such projects.
    /// </summary>
    Task<IReadOnlyList<AllocationWeightRow>> AllocationWeightsAsync(long tenantId, long companyId, string basis, DateOnly? from, DateOnly? to,
        IReadOnlyList<long>? projectIds, ProjectScope scope, long userId);
    /// <summary>Decimals of a currency (core.Currency.DecimalPlaces); 0 when unknown.</summary>
    Task<int> CurrencyDecimalsAsync(string currencyCode);
    /// <summary>Serialises labour-cost postings of a project (salary allocation vs HrOnline import) until the transaction ends.</summary>
    Task LockProjectLaborAsync(long projectId);
    /// <summary>HrOnline labour imports of the project whose fiscal period overlaps [from, to].</summary>
    Task<IReadOnlyList<LaborOverlapRow>> LaborImportsOverlappingAsync(long tenantId, long projectId, DateOnly from, DateOnly to);
    /// <summary>
    /// Posted salary vouchers charged to the project (other than <paramref name="excludeVoucherId"/>) whose salary period overlaps the fiscal period
    /// [periodStart, periodEnd]: the allocation period when one was given, else the voucher date within [voucherFrom, voucherTo].
    /// </summary>
    Task<IReadOnlyList<LaborOverlapRow>> SalaryAllocationsOverlappingAsync(long tenantId, long projectId, DateOnly periodStart, DateOnly periodEnd,
        DateOnly voucherFrom, DateOnly voucherTo, long? excludeVoucherId = null);
}

/// <summary>
/// A labour cost already posted for a project: an HrOnline batch (Document = batch ref, Period = fiscal period code) or a salary voucher (Document =
/// voucher no, Period = voucher date or allocation period).
/// </summary>
public sealed record LaborOverlapRow(string ProjectCode, string Document, string Period, decimal Amount);

/// <summary>
/// Other receipt / payment vouchers (phiếu thu / chi khác): money in or out of a company bank account or cash fund that settles no receivable and no
/// payable – bank fees, interest, loans, capital, taxes, deposits – and transfers between the company's own accounts (one voucher, an OUT transaction
/// on the source account and an IN transaction on the target). A voucher has its own number (PTK / PCK), is posted when created and is corrected by
/// cancelling it with a reason: its transactions are voided (bank statement lines matched to them become unmatched). Project costs do not go through
/// these vouchers – they are expense requests / payables, so the project ledger is untouched. Every change locks the accounts in Id order.
/// </summary>
public sealed class CashVoucherService(ICashVoucherRepository repo, IFinanceRepository finance, IContractRepository contracts, ICurrentUser me,
    IAuthorizationService authz, IDbSession db, IAuditService audit, INumberingService numbering, IAdminRepository admin, IClock clock,
    StatementLineLink statementLines, ICashCountRepository counts, IBudgetRepository budgets, LedgerPoster ledger,
    Equipment.IEquipmentRepository equipment, IdempotencyGuard idempotency, LaborCostGuard laborGuard)
{
    public const int MaxAllocationLines = 50;
    /// <summary>The bookkeeping currency: amounts in it are whole đồng.</summary>
    public const string BaseCurrencyCode = "VND";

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

    /// <param name="idempotencyKey">
    /// Optional <c>Idempotency-Key</c> (M-18): a request sent again with the same key returns the voucher created the first time – never a second one.
    /// </param>
    public async Task<CashVoucherDetail> CreateAsync(CashVoucherInput input, string? idempotencyKey = null)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankManage);
        if (await idempotency.ReplayAsync(IdempotencyScopes.CashVoucher, idempotencyKey, input) is { } replayed) return await DetailAsync(replayed);
        var direction = (input.Direction ?? "").Trim().ToUpperInvariant();
        if (direction is not ("IN" or "OUT")) throw ValidationException.For("direction", "Chiều tiền không hợp lệ.");
        var category = (input.Category ?? "").Trim().ToUpperInvariant();
        if (!CashVoucherCategory.Valid(direction, category)) throw ValidationException.For("category", "Chọn nội dung thu / chi.");
        var transfer = category == CashVoucherCategory.Transfer;
        if (transfer && input.TargetAccountId is null) throw ValidationException.For("targetAccountId", "Chọn tài khoản / quỹ nhận tiền.");
        if (!transfer && input.TargetAccountId is not null) throw ValidationException.For("targetAccountId", "Chỉ chuyển tiền nội bộ mới có tài khoản nhận.");
        if (transfer && input.TargetAccountId == input.BankAccountId) throw ValidationException.For("targetAccountId", "Tài khoản nhận phải khác tài khoản chuyển.");
        if (input.Amount <= 0) throw ValidationException.For("amount", "Số tiền phải > 0.");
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
            // the key first: a second request with it waits here for the first one, then gets its voucher
            if (await idempotency.ClaimAsync(IdempotencyScopes.CashVoucher, idempotencyKey, input) is { } existing) return existing;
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
            // M-17: the amount is in the account's currency – at most its decimals (core.Currency.DecimalPlaces: VND 0, USD 2…)
            var sourcePlaces = await repo.CurrencyDecimalsAsync(source.CurrencyCode);
            if (input.Amount != decimal.Round(input.Amount, sourcePlaces))
                throw ValidationException.For("amount", AmountPlacesMessage("Số tiền", source.CurrencyCode, sourcePlaces));
            var cross = target is not null && target.CurrencyCode != source.CurrencyCode;
            if (cross)
            {
                if (input.TargetAmount is not { } ta || ta <= 0)
                    throw ValidationException.For("targetAmount", $"Nhập số tiền nhận được trên tài khoản {target!.AccountCode} ({target.CurrencyCode}).");
                var places = await repo.CurrencyDecimalsAsync(target!.CurrencyCode);
                if (ta != decimal.Round(ta, places))
                    throw ValidationException.For("targetAmount", AmountPlacesMessage("Số tiền nhận", target.CurrencyCode, places));
            }
            else if (input.TargetAmount is not null)
                throw ValidationException.For("targetAmount", "Chỉ chuyển giữa hai tài khoản khác loại tiền mới nhập số tiền nhận.");
            var targetAmount = cross ? input.TargetAmount!.Value : input.Amount;
            if (await admin.IsDateInClosedPeriodAsync(me.TenantId, me.CompanyId, date))
                throw new BusinessRuleException("PERIOD_CLOSED", $"Ngày {date:dd/MM/yyyy} thuộc kỳ kế toán đã khóa sổ.");
            if (direction == "OUT" && source.Balance - input.Amount < 0)
                throw new BusinessRuleException("INSUFFICIENT_BALANCE", $"Số dư tài khoản {source.AccountCode} ({source.Balance:N0}) không đủ để chi.");

            CashCountRow? count = null;
            if (input.CashCountId is { } countId)
            {
                count = await counts.RowAsync(me.TenantId, countId, forUpdate: true);
                if (count is null || count.CompanyId != me.CompanyId) throw ValidationException.For("cashCountId", "Biên bản kiểm kê không tồn tại.");
                if (count.Status != CashCountStatus.Recorded || count.SettlementVoucherId is not null)
                    throw new BusinessRuleException("CASH_COUNT_SETTLED", $"Biên bản {count.CountNo} đã hủy hoặc đã xử lý chênh lệch.");
                if (count.BankAccountId != source.Id || target is not null)
                    throw ValidationException.For("bankAccountId", "Phiếu xử lý chênh lệch phải ghi vào đúng quỹ đã kiểm kê.");
                if (count.Difference == 0) throw new BusinessRuleException("CASH_COUNT_NO_DIFFERENCE", "Biên bản không có chênh lệch.");
                var (dir, cat) = count.Difference > 0 ? ("IN", "OTHER_IN") : ("OUT", "OTHER_OUT");
                if (direction != dir || category != cat || input.Amount != Math.Abs(count.Difference))
                    throw ValidationException.For("amount", count.Difference > 0
                        ? $"Thừa quỹ: lập phiếu thu khác (thu khác) đúng {count.Difference:N0}."
                        : $"Thiếu quỹ: lập phiếu chi khác (chi khác) đúng {-count.Difference:N0}.");
            }

            Equipment.DisposalMoneyRow? disposal = null;
            if (input.EquipmentDisposalId is { } disposalId)
            {
                if (count is not null) throw ValidationException.For("equipmentDisposalId", "Phiếu xử lý kiểm kê quỹ không gắn với biên bản thanh lý.");
                disposal = await equipment.DisposalMoneyAsync(me.TenantId, disposalId, forUpdate: true);
                if (disposal is null || disposal.CompanyId != me.CompanyId) throw ValidationException.For("equipmentDisposalId", "Biên bản thanh lý không tồn tại.");
                if (target is not null) throw ValidationException.For("category", "Chuyển tiền nội bộ không gắn với biên bản thanh lý.");
                if (direction == "IN" && category != "ASSET_SALE") throw ValidationException.For("category", "Thu tiền thanh lý tài sản: chọn nội dung 'Thu thanh lý tài sản'.");
                if (direction == "OUT" && category != "OTHER_OUT") throw ValidationException.For("category", "Chi phí thanh lý tài sản: chọn nội dung 'Chi khác'.");
                if (date < disposal.DisposalDate) throw ValidationException.For("voucherDate", $"Ngày chứng từ trước ngày thanh lý ({disposal.DisposalDate:dd/MM/yyyy}).");
                var left = direction == "IN" ? disposal.Proceeds - disposal.Collected : disposal.DisposalCost - disposal.Paid;
                if (left <= 0)
                    throw new BusinessRuleException("DISPOSAL_SETTLED", direction == "IN"
                        ? $"Biên bản {disposal.DisposalNo} không còn giá trị thu hồi phải thu."
                        : $"Biên bản {disposal.DisposalNo} không còn chi phí thanh lý phải chi.");
                if (input.Amount > left)
                    throw ValidationException.For("amount", direction == "IN"
                        ? $"Vượt số còn phải thu của biên bản {disposal.DisposalNo} ({left:N0})."
                        : $"Vượt chi phí thanh lý còn phải chi của biên bản {disposal.DisposalNo} ({left:N0}).");
            }

            var sides = new List<(long, string)> { (source.Id, direction) };
            if (target is not null) sides.Add((target.Id, "IN"));
            var line = input.StatementLineId is { } lineId
                ? await statementLines.LockAsync(lineId, sides, input.Amount, date, "voucherDate", target is null ? null : new Dictionary<long, decimal> { [target.Id] = targetAmount })
                : null;
            if (line is not null) reference ??= line.Reference;
            if (reference is not null)
                foreach (var a in accounts.Values)
                    if (await finance.ExternalRefExistsAsync(a.Id, reference))
                        throw new ConflictException($"Số tham chiếu '{reference}' đã được ghi nhận trên tài khoản {a.AccountCode}.", "DUPLICATE_BANK_REFERENCE");

            var no = direction == "IN" ? await numbering.NextAsync("OTHER_RECEIPT", "PTK") : await numbering.NextAsync("OTHER_PAYMENT", "PCK");
            var voucherId = await repo.InsertAsync(me.TenantId, me.CompanyId, no, new CashVoucherNew(direction, category, source.Id, target?.Id, date,
                input.Amount, partner is null ? null : input.PartnerId, person, reference, description, docs, cross ? targetAmount : null), me.UserId);
            var counterparty = person ?? partner?.PartnerName;
            var txnId = await finance.InsertTransactionAsync(me.TenantId, me.CompanyId, new BankTxnNew(source.Id, date, direction, input.Amount,
                $"{no} – {description}", target is null ? counterparty : $"Chuyển sang {target.AccountCode}", reference ?? no, reference,
                line is not null && line.BankAccountId == source.Id ? "STATEMENT_IMPORT" : "MANUAL", null, null) { CashVoucherId = voucherId }, me.UserId);
            long? targetTxnId = null;
            if (target is not null)
                targetTxnId = await finance.InsertTransactionAsync(me.TenantId, me.CompanyId, new BankTxnNew(target.Id, date, "IN", targetAmount,
                    $"{no} – {description}", $"Chuyển từ {source.AccountCode}", reference ?? no, reference,
                    line is not null && line.BankAccountId == target.Id ? "STATEMENT_IMPORT" : "MANUAL", null, null) { CashVoucherId = voucherId }, me.UserId);
            if (line is not null) await statementLines.LinkAsync(line, line.BankAccountId == source.Id ? txnId : targetTxnId!.Value);
            if (count is not null) await counts.SetSettlementAsync(count.Id, voucherId, me.UserId);
            if (disposal is not null) await repo.SetEquipmentDisposalAsync(voucherId, disposal.Id);
            await audit.WriteAsync("CREATE", "pay.CashVoucher", voucherId, null,
                new { no, direction, category, account = source.AccountCode, target = target?.AccountCode, date, input.Amount, targetAmount = cross ? targetAmount : (decimal?)null, input.PartnerId, reference,
                      txnId, targetTxnId, statementLineId = line?.Id, cashCountId = count?.Id, equipmentDisposalId = disposal?.Id });
            await idempotency.CompleteAsync(IdempotencyScopes.CashVoucher, idempotencyKey, voucherId);
            return voucherId;
        });
        return await DetailAsync(id);
    }

    private static string AmountPlacesMessage(string what, string currency, int places) => places == 0
        ? (currency == BaseCurrencyCode ? $"{what} phải là số nguyên đồng." : $"{what} ({currency}) phải là số nguyên.")
        : $"{what} ({currency}) tối đa {places} chữ số thập phân.";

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
            var reversed = (await repo.AllocationsAsync(id)).Count > 0
                ? await ledger.ReverseAsync(v.CompanyId, Ledger.SourceCashVoucher, id, $"Hủy {v.VoucherNo}: {why}") : 0;
            var countId = await counts.ClearSettlementAsync(id, me.UserId);
            await audit.WriteAsync("CANCEL", "pay.CashVoucher", id, new { v.Status },
                new { Status = CashVoucherStatus.Cancelled, reason = why, voided = txns.Select(t => t.Id).ToList(), ledgerReversed = reversed, cashCountId = countId });
        });
        return await DetailAsync(id);
    }

    /// <summary>
    /// Charges parts of a posted payment (bank fee, loan interest, tax, salary, other) to projects: each part is posted to the project ledger as COST
    /// INCURRED and SETTLED (the money is already paid). A new allocation replaces the earlier one – its postings are reversed first, so the ledger
    /// keeps the full history. The total may be less than the voucher (the rest stays a company-level cost), never more.
    /// </summary>
    public async Task<CashVoucherDetail> AllocateAsync(long id, CashVoucherAllocationInput input)
    {
        var row = await LoadAsync(id, Permissions.Payment.BankManage);
        var lines = input.Lines ?? [];
        if (row.Status != CashVoucherStatus.Posted) throw new BusinessRuleException("INVALID_STATUS", "Chứng từ đã hủy.");
        // M-05 / Q4: loan principal and taxes are never project cost; an allocation made before that rule may still be removed (empty lines)
        if (row.Direction != "OUT" || (!CashVoucherCategory.Allocatable.Contains(row.Category) && lines.Count > 0))
            throw new BusinessRuleException("NOT_ALLOCATABLE", NotAllocatableMessage);
        if (lines.Count > MaxAllocationLines) throw ValidationException.For("lines", $"Tối đa {MaxAllocationLines} dòng phân bổ.");
        var basis = lines.Count == 0 ? null : input.Basis ?? AllocationBasis.Manual;
        if (basis is not null && !AllocationBasis.All.Contains(basis)) throw ValidationException.For("basis", "Cách phân bổ không hợp lệ.");
        DateOnly? from = null, to = null;
        if (AllocationBasis.HasPeriod(basis))
        {
            if (input.From is null || input.To is null) throw ValidationException.For("from", "Phân bổ theo chi phí / doanh thu cần kỳ từ ngày – đến ngày.");
            if (input.To < input.From) throw ValidationException.For("to", "Đến ngày phải sau từ ngày.");
            (from, to) = (input.From, input.To);
        }
        else if (lines.Count > 0 && (input.From is not null || input.To is not null))
            throw ValidationException.For("from", "Chỉ phân bổ theo chi phí / doanh thu mới có kỳ.");
        // the lines are in the voucher's currency (its account's): at most that currency's decimals – a USD voucher is allocated in cents; the
        // project ledger converts them to VND at the company's rate (LedgerPoster, V059) and keeps the USD amount
        var (currency, places) = await VoucherCurrencyAsync(row);
        var seen = new HashSet<(long, long?)>();
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            if (l.Amount <= 0 || l.Amount != decimal.Round(l.Amount, places))
                throw ValidationException.For($"lines[{i}].amount", "Số tiền phải > 0. " + AmountPlacesMessage("Số tiền phân bổ", currency, places));
            if (!seen.Add((l.ProjectId, l.CostCodeId))) throw ValidationException.For($"lines[{i}].projectId", "Dự án và mã chi phí bị lặp.");
            if (l.Note is { Length: > 500 }) throw ValidationException.For($"lines[{i}].note", "Ghi chú tối đa 500 ký tự.");
            if (l.Ratio is { } r && (r <= 0 || r > 1 || r != decimal.Round(r, AllocationSplit.RatioScale)))
                throw ValidationException.For($"lines[{i}].ratio", "Tỷ lệ phải > 0, ≤ 1 và tối đa 6 chữ số thập phân.");
            var status = await contracts.ProjectStatusAsync(me.TenantId, me.CompanyId, l.ProjectId)
                ?? throw ValidationException.For($"lines[{i}].projectId", "Dự án không tồn tại.");
            if (status is not (ProjectStatus.Active or ProjectStatus.Planning or ProjectStatus.OnHold or ProjectStatus.Completed))
                throw new BusinessRuleException("PROJECT_NOT_OPEN", "Dự án đã đóng – không ghi nhận chi phí mới.");
            await authz.EnsureProjectAccessAsync(l.ProjectId, Permissions.Payment.BankManage);
            if (l.CostCodeId is { } cc && !await budgets.CostCodeUsableAsync(me.TenantId, me.CompanyId, cc))
                throw ValidationException.For($"lines[{i}].costCodeId", "Mã chi phí không hợp lệ.");
        }
        var total = lines.Sum(l => l.Amount);
        if (total > row.Amount) throw ValidationException.For("lines", $"Tổng phân bổ ({total.ToString("N" + places)}) vượt số tiền phiếu ({row.Amount.ToString("N" + places)} {currency}).");
        if (lines.Sum(l => l.Ratio ?? 0) > 1.0001m) throw ValidationException.For("lines", "Tổng tỷ lệ vượt 100%.");
        var clean = lines.Select(l => l with { Note = string.IsNullOrWhiteSpace(l.Note) ? null : l.Note.Trim() }).ToList();

        await db.InTransactionAsync(async () =>
        {
            var v = (await repo.RowAsync(me.TenantId, id, forUpdate: true))!;
            if (v.Status != CashVoucherStatus.Posted) throw new ConflictException("Chứng từ vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            var before = await repo.AllocationsAsync(id);
            var beforeBasis = await repo.AllocationBasisAsync(id);
            if (before.Count == 0 && clean.Count == 0) return;
            // M-04: salary charged to a project must not be the labour cost HrOnline already posted for the same project and period
            var laborOverlaps = v.Category == CashVoucherCategory.Salary
                ? await laborGuard.CheckSalaryAllocationAsync(id, v.VoucherDate, from, to, clean.Select(l => l.ProjectId).Distinct().ToList(), input.ConfirmLaborOverlap)
                : [];
            var reversed = before.Count > 0 ? await ledger.ReverseAsync(v.CompanyId, Ledger.SourceCashVoucher, id, $"Phân bổ lại {v.VoucherNo}") : 0;
            var ids = await repo.ReplaceAllocationsAsync(id, clean, me.UserId);
            await repo.SetAllocationBasisAsync(id, basis, from, to);
            var postings = clean.SelectMany((l, i) => new[] { Ledger.Incurred, Ledger.Settled }.Select(stage =>
                new LedgerPosting(l.ProjectId, Ledger.Cost, stage, l.CostCodeId, null, l.Amount, Ledger.SourceCashVoucher, id, ids[i],
                    $"{v.VoucherNo}{(l.Note is null ? "" : $" – {l.Note}")}"))).ToList();
            await ledger.PostAsync(me.TenantId, v.CompanyId, postings);
            await audit.WriteAsync("ALLOCATE", "pay.CashVoucher", id,
                new { basis = beforeBasis?.AllocationBasis, from = beforeBasis?.AllocationFrom, to = beforeBasis?.AllocationTo,
                      allocations = before.Select(a => new { a.ProjectId, a.CostCodeId, a.Amount, a.Ratio }) },
                new { basis, from, to, allocations = clean, ledgerReversed = reversed, ledgerPosted = postings.Count,
                      laborOverlapConfirmed = laborOverlaps.Count > 0 ? laborOverlaps : null });
        });
        return await DetailAsync(id);
    }

    /// <summary>
    /// Proposes a split of a payment over projects by a ratio basis (V050) – nothing is saved: the user reviews the lines and saves them with
    /// <see cref="AllocateAsync"/>. Amounts are whole đồng and add up to the amount exactly (largest remainder). Only open projects in the user's
    /// scope are proposed.
    /// </summary>
    public async Task<AllocationProposal> ProposeAllocationAsync(long id, AllocationProposalInput input)
    {
        var row = await LoadAsync(id, Permissions.Payment.BankManage);
        if (row.Status != CashVoucherStatus.Posted) throw new BusinessRuleException("INVALID_STATUS", "Chứng từ đã hủy.");
        if (row.Direction != "OUT" || !CashVoucherCategory.Allocatable.Contains(row.Category))
            throw new BusinessRuleException("NOT_ALLOCATABLE", NotAllocatableMessage);
        var basis = input.Basis ?? "";
        if (!AllocationBasis.Proposable.Contains(basis)) throw ValidationException.For("basis", "Chọn cách phân bổ: tỷ lệ %, chi phí, doanh thu hoặc giá trị hợp đồng.");
        var amount = input.Amount ?? row.Amount;
        var (currency, places) = await VoucherCurrencyAsync(row);
        if (amount <= 0 || amount != decimal.Round(amount, places))
            throw ValidationException.For("amount", "Số tiền phân bổ phải > 0. " + AmountPlacesMessage("Số tiền phân bổ", currency, places));
        if (amount > row.Amount) throw ValidationException.For("amount", $"Số tiền phân bổ vượt số tiền phiếu ({row.Amount.ToString("N" + places)} {currency}).");
        DateOnly? from = null, to = null;
        if (AllocationBasis.HasPeriod(basis))
        {
            if (input.From is null) throw ValidationException.For("from", "Nhập từ ngày.");
            if (input.To is null) throw ValidationException.For("to", "Nhập đến ngày.");
            if (input.To < input.From) throw ValidationException.For("to", "Đến ngày phải sau từ ngày.");
            (from, to) = (input.From, input.To);
        }
        var projects = input.Projects ?? [];
        if (projects.Count > MaxAllocationLines) throw ValidationException.For("projects", $"Tối đa {MaxAllocationLines} dự án.");
        if (projects.Select(p => p.ProjectId).Distinct().Count() != projects.Count) throw ValidationException.For("projects", "Dự án bị lặp.");
        if (basis == AllocationBasis.Percent)
        {
            if (projects.Count == 0) throw ValidationException.For("projects", "Chọn dự án và nhập tỷ lệ %.");
            for (var i = 0; i < projects.Count; i++)
                if (projects[i].Percent is not { } pc || pc <= 0 || pc > 100 || pc != decimal.Round(pc, 4))
                    throw ValidationException.For($"projects[{i}].percent", "Tỷ lệ phải > 0, ≤ 100 và tối đa 4 chữ số thập phân.");
            if (projects.Sum(p => p.Percent!.Value) != 100m) throw ValidationException.For("projects", "Tổng tỷ lệ phải bằng 100%.");
        }
        else if (projects.Any(p => p.Percent is not null)) throw ValidationException.For("projects", "Chỉ cách phân bổ theo tỷ lệ % mới nhập %.");
        if (input.CostCodeId is { } cc && !await budgets.CostCodeUsableAsync(me.TenantId, me.CompanyId, cc))
            throw ValidationException.For("costCodeId", "Mã chi phí không hợp lệ.");

        var scope = await authz.GetProjectScopeAsync(Permissions.Payment.BankManage);
        var rows = scope.IsEmpty ? [] : await repo.AllocationWeightsAsync(me.TenantId, me.CompanyId, basis, from, to,
            projects.Count == 0 ? null : projects.Select(p => p.ProjectId).ToList(), scope, me.UserId);
        var byId = rows.ToDictionary(r => r.ProjectId);
        for (var i = 0; i < projects.Count; i++)
            if (!byId.ContainsKey(projects[i].ProjectId))
                throw ValidationException.For($"projects[{i}].projectId", "Dự án không tồn tại, đã đóng hoặc ngoài phạm vi được giao.");
        var weighted = (projects.Count == 0
                ? rows.Select(r => (Row: r, Weight: r.Weight))
                : projects.Select(p => (Row: byId[p.ProjectId], Weight: basis == AllocationBasis.Percent ? p.Percent!.Value : byId[p.ProjectId].Weight)))
            .Where(x => x.Weight > 0).ToList();
        if (weighted.Count == 0)
            throw new BusinessRuleException("NO_ALLOCATION_BASIS", basis switch
            {
                AllocationBasis.Cost => "Không dự án nào có chi phí phát sinh trong kỳ để làm căn cứ phân bổ.",
                AllocationBasis.Revenue => "Không dự án nào có doanh thu phát sinh trong kỳ để làm căn cứ phân bổ.",
                _ => "Không dự án nào có giá trị hợp đồng để làm căn cứ phân bổ.",
            });
        if (weighted.Count > MaxAllocationLines)
            throw new BusinessRuleException("TOO_MANY_PROJECTS", $"Có {weighted.Count} dự án có căn cứ phân bổ – chọn tối đa {MaxAllocationLines} dự án.");
        // split in the currency's smallest unit (đồng, cent…): the parts add up to the amount exactly
        var unit = Pow10(places);
        var parts = AllocationSplit.Split(amount * unit, weighted.Select(x => x.Weight).ToList());
        var lines = weighted.Select((x, i) => new AllocationProposalLine(x.Row.ProjectId, x.Row.ProjectCode, x.Row.ProjectName, input.CostCodeId,
            x.Weight, parts[i].Ratio, parts[i].Amount / unit)).Where(l => l.Amount > 0).ToList(); // a tiny share can round to 0 đồng: nothing to post
        return new AllocationProposal(basis, from, to, amount, weighted.Sum(x => x.Weight), lines);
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

    /// <summary>Currency of the voucher (its account's) and its decimals (core.Currency.DecimalPlaces: VND 0, USD 2).</summary>
    private async Task<(string Currency, int Places)> VoucherCurrencyAsync(CashVoucherRow row)
    {
        var account = await finance.BankAccountAsync(me.TenantId, row.BankAccountId) ?? throw new NotFoundException("Tài khoản", row.BankAccountId);
        return (account.CurrencyCode, await repo.CurrencyDecimalsAsync(account.CurrencyCode));
    }

    private static decimal Pow10(int places)
    {
        var r = 1m;
        for (var i = 0; i < places; i++) r *= 10m;
        return r;
    }

    private const string NotAllocatableMessage =
        "Chỉ phân bổ cho dự án phiếu chi phí ngân hàng, lãi vay, lương hoặc chi khác. Trả nợ gốc vay và nộp thuế không phải chi phí dự án.";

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
        var count = await counts.BySettlementAsync(id);
        var basis = await repo.AllocationBasisAsync(id);
        var disposal = await repo.EquipmentDisposalIdAsync(id) is { } did ? await equipment.DisposalMoneyAsync(me.TenantId, did) : null;
        return d with
        {
            EquipmentDisposalId = disposal?.Id,
            EquipmentDisposalNo = disposal?.DisposalNo,
            EquipmentId = disposal?.EquipmentId,
            EquipmentCode = disposal?.EquipmentCode,
            AllocationBasis = basis?.AllocationBasis,
            AllocationFrom = basis?.AllocationFrom,
            AllocationTo = basis?.AllocationTo,
            Allocations = await repo.AllocationsAsync(id),
            CashCountId = count?.Id,
            CashCountNo = count?.CountNo,
            CanManage = await authz.HasPermissionAsync(Permissions.Payment.BankManage),
        };
    }
}
