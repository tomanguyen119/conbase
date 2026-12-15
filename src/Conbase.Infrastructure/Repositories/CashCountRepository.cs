using Conbase.Application.Abstractions;
using Conbase.Application.Finance;
using Conbase.Infrastructure.Data;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class CashCountRepository(IDbSession db) : RepositoryBase(db), ICashCountRepository
{
    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["countNo"] = "c.CountNo", ["countDate"] = "c.CountDate", ["difference"] = "c.Difference", ["status"] = "c.Status",
    };

    public async Task<PagedResult<CashCountListItem>> ListAsync(long tenantId, long companyId, CashCountQuery q)
    {
        const string where = """
            c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.IsDeleted = 0
            AND (@bankAccountId IS NULL OR c.BankAccountId = @bankAccountId) AND (@status IS NULL OR c.Status = @status)
            AND (@from IS NULL OR c.CountDate >= @from) AND (@to IS NULL OR c.CountDate <= @to)
            AND (@search IS NULL OR c.CountNo LIKE @search OR c.Reason LIKE @search OR b.AccountCode LIKE @search)
            """;
        var p = new { tenantId, companyId, bankAccountId = q.BankAccountId, status = q.Status, from = q.From, to = q.To, search = Like(q.Search), q.Offset, q.PageSize };
        const string from = "FROM pay.CashCount c JOIN pay.BankAccount b ON b.Id = c.BankAccountId LEFT JOIN pay.CashVoucher v ON v.Id = c.SettlementVoucherId";
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort) ? "c.CountDate DESC" : q.ResolveSort(Sorts, "c.Id");
        var items = await QueryAsync<CashCountListItem>($"""
            SELECT c.Id, c.CountNo, c.BankAccountId, b.AccountCode, b.AccountName, c.CountDate, c.BookBalance, c.ActualAmount, c.Difference,
                   c.SettlementVoucherId, v.VoucherNo AS SettlementVoucherNo, c.Status, c.CurrencyCode, c.ExchangeRate
            {from} WHERE {where} ORDER BY {order}, c.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<CashCountListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private const string RowSelect = "SELECT c.Id, c.CompanyId, c.CountNo, c.BankAccountId, c.CountDate, c.Difference, c.SettlementVoucherId, c.Status";

    public Task<CashCountRow?> RowAsync(long tenantId, long id, bool forUpdate = false) =>
        FirstAsync<CashCountRow?>($"""
            {RowSelect} FROM pay.CashCount c {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE c.TenantId = @tenantId AND c.Id = @id AND c.IsDeleted = 0
            """, new { tenantId, id });

    public Task<CashCountRow?> BySettlementAsync(long voucherId) =>
        FirstAsync<CashCountRow?>($"{RowSelect} FROM pay.CashCount c WHERE c.SettlementVoucherId = @voucherId AND c.IsDeleted = 0", new { voucherId });

    public async Task<CashCountDetail?> GetAsync(long tenantId, long id)
    {
        using var g = await MultiAsync("""
            SELECT c.Id, c.CountNo, c.BankAccountId, b.AccountCode, b.AccountName, c.CurrencyCode, c.CountDate, c.BookBalance, c.ActualAmount, c.Difference,
                   c.Members, c.CashierName, c.Reason, c.Conclusion, c.SettlementVoucherId, v.VoucherNo AS SettlementVoucherNo, c.Status, c.CancelReason,
                   c.CancelledAt, cu.FullName AS CancelledByName, c.CreatedAt, u.FullName AS CreatedByName, co.CompanyName, co.TaxCode AS CompanyTaxCode,
                   co.Address AS CompanyAddress, c.ExchangeRate
            FROM pay.CashCount c JOIN pay.BankAccount b ON b.Id = c.BankAccountId
            JOIN core.Company co ON co.Id = c.CompanyId LEFT JOIN pay.CashVoucher v ON v.Id = c.SettlementVoucherId
            LEFT JOIN core.AppUser u ON u.Id = c.CreatedBy LEFT JOIN core.AppUser cu ON cu.Id = c.CancelledBy
            WHERE c.TenantId = @tenantId AND c.Id = @id AND c.IsDeleted = 0;

            SELECT l.Denomination, l.Quantity FROM pay.CashCountLine l WHERE l.CountId = @id ORDER BY l.Denomination DESC;
            """, new { tenantId, id });
        var d = await g.ReadFirstOrDefaultAsync<CashCountDetail>();
        if (d is null) return null;
        return d with { Lines = (await g.ReadAsync<CashCountLineDto>()).ToList() };
    }

    public async Task<long> InsertAsync(long tenantId, long companyId, string no, CashCountNew c, IReadOnlyList<CashCountLineInput> lines, long userId)
    {
        var id = await ScalarAsync<long>("""
            INSERT pay.CashCount(TenantId, CompanyId, CountNo, BankAccountId, CountDate, BookBalance, ActualAmount, Members, CashierName, Reason, Conclusion,
                                 Status, CurrencyCode, ExchangeRate, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @no, @BankAccountId, @CountDate, @BookBalance, @ActualAmount, @Members, @CashierName, @Reason, @Conclusion,
                    N'RECORDED', @CurrencyCode, @ExchangeRate, @userId)
            """, new { tenantId, companyId, no, c.BankAccountId, c.CountDate, c.BookBalance, c.ActualAmount, c.Members, c.CashierName, c.Reason, c.Conclusion,
                      c.CurrencyCode, c.ExchangeRate, userId });
        foreach (var l in lines)
            await ExecAsync("INSERT pay.CashCountLine(CountId, Denomination, Quantity) VALUES (@id, @Denomination, @Quantity)", new { id, l.Denomination, l.Quantity });
        return id;
    }

    public async Task<bool> SetCancelledAsync(long id, string reason, long userId) =>
        await ExecAsync("""
            UPDATE pay.CashCount SET Status = N'CANCELLED', CancelReason = @reason, CancelledAt = sysutcdatetime(), CancelledBy = @userId,
                   UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'RECORDED' AND SettlementVoucherId IS NULL AND IsDeleted = 0
            """, new { id, reason, userId }) == 1;

    public Task SetSettlementAsync(long id, long voucherId, long userId) =>
        ExecAsync("UPDATE pay.CashCount SET SettlementVoucherId = @voucherId, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id",
            new { id, voucherId, userId });

    public Task<long?> ClearSettlementAsync(long voucherId, long userId) =>
        FirstAsync<long?>("""
            UPDATE pay.CashCount SET SettlementVoucherId = NULL, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            OUTPUT inserted.Id WHERE SettlementVoucherId = @voucherId
            """, new { voucherId, userId });
}
