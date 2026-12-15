using Conbase.Application.Abstractions;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

/// <summary>
/// One posted movement of the cash / bank book. <c>DocKind</c> says which document recorded it (CASH = phiếu thu/chi khác, RECEIPT = phiếu thu,
/// REFUND = hoàn trả của phiếu thu, PAYMENT = phiếu chi / lệnh chi, RECEIVABLE = thu công nợ ghi trực tiếp, null = giao dịch ghi tay trước V042).
/// </summary>
public sealed record BankBookLine(long TxnId, DateOnly TxnDate, string? DocKind, long? DocId, string? DocNo, string? Description, string? CounterpartyName,
    string? Reference, decimal InAmount, decimal OutAmount)
{
    /// <summary>Balance after this line (opening of the period + every line up to and including this one, in date then entry order).</summary>
    public decimal Balance { get; init; }
}

/// <summary>Sổ quỹ tiền mặt (S07-DN) / sổ tiền gửi ngân hàng (S08-DN) of one account for a period. Void transactions are not part of the book.</summary>
public sealed record BankBook(long AccountId, string AccountCode, string AccountName, string? BankName, string? BankBranch, string? AccountNo,
    string AccountType, string CurrencyCode, string CompanyName, string? CompanyTaxCode, string? CompanyAddress, DateOnly From, DateOnly To,
    decimal OpeningBalance, decimal TotalIn, decimal TotalOut, decimal ClosingBalance, int InCount, int OutCount, IReadOnlyList<BankBookLine> Lines);

public sealed record BankBookHeader(long AccountId, long CompanyId, string AccountCode, string AccountName, string? BankName, string? BankBranch,
    string? AccountNo, string AccountType, string CurrencyCode, DateOnly OpeningDate, string CompanyName, string? CompanyTaxCode, string? CompanyAddress);

public interface IBankBookRepository
{
    Task<BankBookHeader?> HeaderAsync(long tenantId, long accountId);
    /// <summary>Account opening balance + posted movements dated before <paramref name="before"/>.</summary>
    Task<decimal> BalanceBeforeAsync(long accountId, DateOnly before);
    Task<int> CountAsync(long accountId, DateOnly from, DateOnly to);
    /// <summary>Posted movements of the period ordered by date then entry (Id).</summary>
    Task<IReadOnlyList<BankBookLine>> LinesAsync(long accountId, DateOnly from, DateOnly to);
}

public sealed class BankBookService(IBankBookRepository repo, ICurrentUser me, IAuthorizationService authz)
{
    public const int MaxLines = 5000;
    public const int MaxDays = 366;

    public async Task<BankBook> GetAsync(long accountId, DateOnly? from, DateOnly? to)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankView);
        var h = await repo.HeaderAsync(me.TenantId, accountId);
        if (h is null || h.CompanyId != me.CompanyId) throw new NotFoundException("Tài khoản ngân hàng", accountId);
        if (from is null || to is null) throw ValidationException.For("from", "Chọn kỳ (từ ngày – đến ngày).");
        if (from > to) throw ValidationException.For("to", "Đến ngày phải sau hoặc bằng từ ngày.");
        if (to.Value.DayNumber - from.Value.DayNumber + 1 > MaxDays) throw ValidationException.For("to", "Kỳ sổ tối đa 1 năm.");
        var count = await repo.CountAsync(accountId, from.Value, to.Value);
        if (count > MaxLines) throw ValidationException.For("to", $"Kỳ có {count:N0} giao dịch (tối đa {MaxLines:N0}) – chọn kỳ ngắn hơn.");

        var opening = await repo.BalanceBeforeAsync(accountId, from.Value);
        var raw = await repo.LinesAsync(accountId, from.Value, to.Value);
        var balance = opening;
        var lines = new List<BankBookLine>(raw.Count);
        foreach (var l in raw)
        {
            balance += l.InAmount - l.OutAmount;
            lines.Add(l with { Balance = balance });
        }
        var totalIn = raw.Sum(l => l.InAmount);
        var totalOut = raw.Sum(l => l.OutAmount);
        return new BankBook(h.AccountId, h.AccountCode, h.AccountName, h.BankName, h.BankBranch, h.AccountNo, h.AccountType, h.CurrencyCode, h.CompanyName,
            h.CompanyTaxCode, h.CompanyAddress, from.Value, to.Value, opening, totalIn, totalOut, opening + totalIn - totalOut,
            raw.Count(l => l.InAmount > 0), raw.Count(l => l.OutAmount > 0), lines);
    }
}
