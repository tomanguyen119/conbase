using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

public static class CashCountStatus
{
    public const string Recorded = "RECORDED";
    public const string Cancelled = "CANCELLED";
    public static readonly string[] All = [Recorded, Cancelled];
}

public sealed class CashCountQuery : ListQuery
{
    public long? BankAccountId { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
}

public sealed record CashCountListItem(long Id, string CountNo, long BankAccountId, string AccountCode, string AccountName, DateOnly CountDate,
    decimal BookBalance, decimal ActualAmount, decimal Difference, long? SettlementVoucherId, string? SettlementVoucherNo, string Status,
    string CurrencyCode, decimal? ExchangeRate);

public sealed record CashCountLineDto(decimal Denomination, int Quantity)
{
    public decimal Amount => Denomination * Quantity;
}

public sealed record CashCountDetail(long Id, string CountNo, long BankAccountId, string AccountCode, string AccountName, string CurrencyCode,
    DateOnly CountDate, decimal BookBalance, decimal ActualAmount, decimal Difference, string? Members, string? CashierName, string? Reason,
    string? Conclusion, long? SettlementVoucherId, string? SettlementVoucherNo, string Status, string? CancelReason, DateTime? CancelledAt,
    string? CancelledByName, DateTime CreatedAt, string? CreatedByName, string CompanyName, string? CompanyTaxCode, string? CompanyAddress,
    decimal? ExchangeRate)
{
    /// <summary>08a-TT for a VND fund, 08b-TT (ngoại tệ) for a foreign-currency fund (V050).</summary>
    public string FormCode => CashCountForm.For(CurrencyCode);
    /// <summary>VND equivalents at the count's exchange rate (foreign funds only), rounded to whole đồng.</summary>
    public decimal? BookBalanceVnd => CashCountForm.Vnd(BookBalance, ExchangeRate);
    public decimal? ActualAmountVnd => CashCountForm.Vnd(ActualAmount, ExchangeRate);
    public decimal? DifferenceVnd => ExchangeRate is null ? null : ActualAmountVnd - BookBalanceVnd;
    public IReadOnlyList<CashCountLineDto> Lines { get; init; } = [];
    public bool CanManage { get; init; }
}

public sealed record CashCountLineInput(decimal Denomination, int Quantity);

public static class CashCountForm
{
    public const string VndCode = "VND";
    public const decimal MaxExchangeRate = 1_000_000m;
    public static string For(string currencyCode) => currencyCode == VndCode ? "08a-TT" : "08b-TT";
    public static decimal? Vnd(decimal amount, decimal? rate) => rate is { } r ? decimal.Round(amount * r, 0, MidpointRounding.AwayFromZero) : null;
}

/// <summary>
/// A cash count of a cash fund. With <c>Lines</c> (notes / coins × quantity) the counted amount is their total and <c>ActualAmount</c>, if given,
/// must equal it; without lines <c>ActualAmount</c> is required. <c>Members</c>: the count team, one per line ("Ông Nguyễn Văn A – Kế toán trưởng").
/// </summary>
public sealed record CashCountInput(long BankAccountId, DateOnly? CountDate, decimal? ActualAmount, IReadOnlyList<CashCountLineInput>? Lines,
    string? Members, string? CashierName, string? Reason, string? Conclusion)
{
    /// <summary>VND per unit of the fund's currency at the count date (V050) – required for a foreign-currency fund (08b-TT), not allowed for VND.</summary>
    public decimal? ExchangeRate { get; init; }
}

// persistence
public sealed record CashCountRow(long Id, long CompanyId, string CountNo, long BankAccountId, DateOnly CountDate, decimal Difference,
    long? SettlementVoucherId, string Status);
public sealed record CashCountNew(long BankAccountId, DateOnly CountDate, decimal BookBalance, decimal ActualAmount, string? Members, string? CashierName,
    string? Reason, string? Conclusion, string CurrencyCode, decimal? ExchangeRate);

public interface ICashCountRepository
{
    Task<PagedResult<CashCountListItem>> ListAsync(long tenantId, long companyId, CashCountQuery q);
    Task<CashCountRow?> RowAsync(long tenantId, long id, bool forUpdate = false);
    Task<CashCountDetail?> GetAsync(long tenantId, long id);
    Task<long> InsertAsync(long tenantId, long companyId, string no, CashCountNew c, IReadOnlyList<CashCountLineInput> lines, long userId);
    Task<bool> SetCancelledAsync(long id, string reason, long userId);
    Task SetSettlementAsync(long id, long voucherId, long userId);
    /// <summary>Frees the count settled by a cancelled voucher; returns its id (null when the voucher settled none).</summary>
    Task<long?> ClearSettlementAsync(long voucherId, long userId);
    Task<CashCountRow?> BySettlementAsync(long voucherId);
}

/// <summary>
/// Cash counts (biên bản kiểm kê quỹ, mẫu 08a-TT; 08b-TT for a foreign-currency fund with the VND equivalent at the count's exchange rate): the team counts the cash of a fund, the book balance at the end of the count date is taken from
/// the posted transactions, the difference is explained (reason, conclusion) and settled by an other receipt (surplus) or payment (shortage) voucher.
/// The count itself moves no money. A count recorded by mistake is cancelled with a reason – after its settlement voucher, if any, is cancelled.
/// </summary>
public sealed class CashCountService(ICashCountRepository repo, IFinanceRepository finance, IBankBookRepository book, ICurrentUser me,
    IAuthorizationService authz, IDbSession db, IAuditService audit, INumberingService numbering, IClock clock)
{
    public const int MaxLines = 30;

    public async Task<PagedResult<CashCountListItem>> ListAsync(CashCountQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankView);
        if (q.Status is not null && !CashCountStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        if (q.From is { } f && q.To is { } t && t < f) throw ValidationException.For("to", "Đến ngày phải sau từ ngày.");
        return await repo.ListAsync(me.TenantId, me.CompanyId, q);
    }

    public async Task<CashCountDetail> GetAsync(long id)
    {
        await LoadAsync(id, Permissions.Payment.BankView);
        return await DetailAsync(id);
    }

    public async Task<CashCountDetail> CreateAsync(CashCountInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankManage);
        var date = input.CountDate ?? clock.Today;
        if (date > clock.Today) throw ValidationException.For("countDate", "Ngày kiểm kê không được ở tương lai.");
        var lines = input.Lines ?? [];
        if (lines.Count > MaxLines) throw ValidationException.For("lines", $"Tối đa {MaxLines} mệnh giá.");
        var denominations = new HashSet<decimal>();
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            if (l.Denomination <= 0 || l.Denomination != decimal.Round(l.Denomination, 0) || l.Denomination > 1_000_000_000m)
                throw ValidationException.For($"lines[{i}].denomination", "Mệnh giá không hợp lệ.");
            if (!denominations.Add(l.Denomination)) throw ValidationException.For($"lines[{i}].denomination", "Mệnh giá bị lặp.");
            if (l.Quantity is < 0 or > 10_000_000) throw ValidationException.For($"lines[{i}].quantity", "Số tờ / miếng không hợp lệ.");
        }
        decimal actual;
        if (lines.Count > 0)
        {
            actual = lines.Sum(l => l.Denomination * l.Quantity);
            if (input.ActualAmount is { } a && a != actual)
                throw ValidationException.For("actualAmount", $"Số tiền thực tế ({a:N0}) khác tổng theo mệnh giá ({actual:N0}).");
        }
        else
        {
            actual = input.ActualAmount ?? throw ValidationException.For("actualAmount", "Nhập số tiền đếm được hoặc bảng mệnh giá.");
            if (actual < 0 || actual != decimal.Round(actual, 0)) throw ValidationException.For("actualAmount", "Số tiền thực tế phải ≥ 0 và là số nguyên đồng.");
        }
        if (input.ExchangeRate is { } rate && (rate <= 0 || rate > CashCountForm.MaxExchangeRate || rate != decimal.Round(rate, 6)))
            throw ValidationException.For("exchangeRate", "Tỷ giá phải > 0 và tối đa 6 chữ số thập phân.");
        var members = AdminService.Optional(input.Members, "members", 1000);
        var cashier = AdminService.Optional(input.CashierName, "cashierName", 255);
        var reason = AdminService.Optional(input.Reason, "reason", 1000);
        var conclusion = AdminService.Optional(input.Conclusion, "conclusion", 1000);
        var kept = lines.Where(l => l.Quantity > 0).OrderByDescending(l => l.Denomination).ToList();

        var id = await db.InTransactionAsync(async () =>
        {
            var account = await finance.BankAccountAsync(me.TenantId, input.BankAccountId, forUpdate: true);
            if (account is null || account.CompanyId != me.CompanyId) throw ValidationException.For("bankAccountId", "Quỹ không tồn tại.");
            if (account.AccountType != "CASH") throw new BusinessRuleException("NOT_CASH_FUND", "Chỉ kiểm kê quỹ tiền mặt – tài khoản ngân hàng đối chiếu bằng sao kê.");
            if (account.Status != "ACTIVE") throw new BusinessRuleException("BANK_ACCOUNT_CLOSED", $"Quỹ {account.AccountCode} đã đóng.");
            if (date < account.OpeningDate) throw ValidationException.For("countDate", "Ngày kiểm kê trước ngày mở số dư của quỹ.");
            var foreign = account.CurrencyCode != CashCountForm.VndCode;
            if (foreign && input.ExchangeRate is null)
                throw ValidationException.For("exchangeRate", $"Quỹ ngoại tệ ({account.CurrencyCode}) – nhập tỷ giá quy đổi VND tại ngày kiểm kê.");
            if (!foreign && input.ExchangeRate is not null) throw ValidationException.For("exchangeRate", "Quỹ tiền Việt không nhập tỷ giá.");
            var bookBalance = await book.BalanceBeforeAsync(account.Id, date.AddDays(1));
            if (actual != bookBalance && reason is null) throw ValidationException.For("reason", "Có chênh lệch – nhập lý do thừa / thiếu.");
            var no = await numbering.NextAsync("CASH_COUNT", "KKQ");
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, no,
                new CashCountNew(account.Id, date, bookBalance, actual, members, cashier, reason, conclusion, account.CurrencyCode, input.ExchangeRate),
                kept, me.UserId);
            await audit.WriteAsync("CREATE", "pay.CashCount", newId, null,
                new { no, account = account.AccountCode, date, currency = account.CurrencyCode, exchangeRate = input.ExchangeRate, bookBalance, actual,
                      difference = actual - bookBalance, lines = kept.Count });
            return newId;
        });
        return await DetailAsync(id);
    }

    public async Task<CashCountDetail> CancelAsync(long id, string? reason)
    {
        var row = await LoadAsync(id, Permissions.Payment.BankManage);
        var why = AdminService.Required(reason, "reason", 1000);
        if (row.Status != CashCountStatus.Recorded) throw new BusinessRuleException("INVALID_STATUS", "Biên bản đã hủy.");
        await db.InTransactionAsync(async () =>
        {
            var c = (await repo.RowAsync(me.TenantId, id, forUpdate: true))!;
            if (c.Status != CashCountStatus.Recorded) throw new ConflictException("Biên bản vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            if (c.SettlementVoucherId is not null)
                throw new BusinessRuleException("CASH_COUNT_SETTLED", "Chênh lệch đã được xử lý bằng phiếu thu / chi – hủy phiếu đó trước.");
            if (!await repo.SetCancelledAsync(id, why, me.UserId))
                throw new ConflictException("Biên bản vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("CANCEL", "pay.CashCount", id, new { c.Status }, new { Status = CashCountStatus.Cancelled, reason = why });
        });
        return await DetailAsync(id);
    }

    private async Task<CashCountRow> LoadAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var row = await repo.RowAsync(me.TenantId, id);
        if (row is null || row.CompanyId != me.CompanyId) throw new NotFoundException("Biên bản kiểm kê quỹ", id);
        return row;
    }

    private async Task<CashCountDetail> DetailAsync(long id)
    {
        var d = (await repo.GetAsync(me.TenantId, id))!;
        return d with { CanManage = await authz.HasPermissionAsync(Permissions.Payment.BankManage) };
    }
}
