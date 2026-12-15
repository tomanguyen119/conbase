using Conbase.Application.Abstractions;
using Conbase.Application.Finance;
using Conbase.Infrastructure.Data;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class CashVoucherRepository(IDbSession db) : RepositoryBase(db), ICashVoucherRepository
{
    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["voucherNo"] = "v.VoucherNo", ["voucherDate"] = "v.VoucherDate", ["amount"] = "v.Amount", ["category"] = "v.Category", ["status"] = "v.Status",
    };

    private const string From = """
        FROM pay.CashVoucher v JOIN pay.BankAccount b ON b.Id = v.BankAccountId LEFT JOIN pay.BankAccount tb ON tb.Id = v.TargetAccountId
        LEFT JOIN core.Partner pt ON pt.Id = v.PartnerId
        """;

    private static string Where(bool withStatus) => $"""
        v.TenantId = @tenantId AND v.CompanyId = @companyId AND v.IsDeleted = 0
        AND (@direction IS NULL OR v.Direction = @direction) AND (@category IS NULL OR v.Category = @category)
        AND (@bankAccountId IS NULL OR v.BankAccountId = @bankAccountId OR v.TargetAccountId = @bankAccountId)
        AND (@from IS NULL OR v.VoucherDate >= @from) AND (@to IS NULL OR v.VoucherDate <= @to)
        {(withStatus ? "AND (@status IS NULL OR v.Status = @status)" : "")}
        AND (@search IS NULL OR v.VoucherNo LIKE @search OR v.Reference LIKE @search OR v.Description LIKE @search OR v.PersonName LIKE @search
             OR pt.PartnerName LIKE @search)
        """;

    private static object Params(long tenantId, long companyId, CashVoucherQuery q) => new
    {
        tenantId, companyId, direction = q.Direction, category = q.Category, bankAccountId = q.BankAccountId, from = q.From, to = q.To, status = q.Status,
        search = Like(q.Search), q.Offset, q.PageSize,
    };

    public async Task<PagedResult<CashVoucherListItem>> ListAsync(long tenantId, long companyId, CashVoucherQuery q)
    {
        var p = Params(tenantId, companyId, q);
        var where = Where(true);
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {From} WHERE {where}", p);
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort) ? "v.VoucherDate DESC" : q.ResolveSort(Sorts, "v.Id");
        var items = await QueryAsync<CashVoucherListItem>($"""
            SELECT v.Id, v.VoucherNo, v.VoucherDate, v.Direction, v.Category, v.BankAccountId, b.AccountCode AS BankAccountCode, v.TargetAccountId,
                   tb.AccountCode AS TargetAccountCode, v.Amount, v.PartnerId, pt.PartnerName, v.PersonName, v.Reference, v.Description, v.Status
            {From} WHERE {where} ORDER BY {order}, v.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<CashVoucherListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public async Task<CashVoucherSummary> SummaryAsync(long tenantId, long companyId, CashVoucherQuery q) =>
        (await FirstAsync<CashVoucherSummary>($"""
            SELECT ISNULL(SUM(CASE WHEN v.Status = N'POSTED' AND v.Direction = N'IN' THEN 1 ELSE 0 END), 0) AS InCount,
                   ISNULL(SUM(CASE WHEN v.Status = N'POSTED' AND v.Direction = N'IN' THEN v.Amount ELSE 0 END), 0) AS InAmount,
                   ISNULL(SUM(CASE WHEN v.Status = N'POSTED' AND v.Direction = N'OUT' AND v.Category <> N'TRANSFER' THEN 1 ELSE 0 END), 0) AS OutCount,
                   ISNULL(SUM(CASE WHEN v.Status = N'POSTED' AND v.Direction = N'OUT' AND v.Category <> N'TRANSFER' THEN v.Amount ELSE 0 END), 0) AS OutAmount,
                   ISNULL(SUM(CASE WHEN v.Status = N'POSTED' AND v.Category = N'TRANSFER' THEN 1 ELSE 0 END), 0) AS TransferCount,
                   ISNULL(SUM(CASE WHEN v.Status = N'POSTED' AND v.Category = N'TRANSFER' THEN v.Amount ELSE 0 END), 0) AS TransferAmount,
                   ISNULL(SUM(CASE WHEN v.Status = N'CANCELLED' THEN 1 ELSE 0 END), 0) AS Cancelled
            {From} WHERE {Where(false)}
            """, Params(tenantId, companyId, q)))!;

    public Task<CashVoucherRow?> RowAsync(long tenantId, long id, bool forUpdate = false) =>
        FirstAsync<CashVoucherRow?>($"""
            SELECT v.Id, v.CompanyId, v.VoucherNo, v.Direction, v.Category, v.BankAccountId, v.TargetAccountId, v.VoucherDate, v.Amount, v.Status
            FROM pay.CashVoucher v {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE v.TenantId = @tenantId AND v.Id = @id AND v.IsDeleted = 0
            """, new { tenantId, id });

    public async Task<CashVoucherDetail?> GetAsync(long tenantId, long id)
    {
        using var g = await MultiAsync("""
            SELECT v.Id, v.VoucherNo, v.VoucherDate, v.Direction, v.Category, v.BankAccountId, b.AccountCode AS BankAccountCode, b.BankName,
                   b.AccountNo AS BankAccountNo, b.AccountType, v.TargetAccountId, tb.AccountCode AS TargetAccountCode, tb.BankName AS TargetBankName,
                   tb.AccountType AS TargetAccountType, v.Amount, v.PartnerId, pt.PartnerName, pt.TaxCode AS PartnerTaxCode, pt.Address AS PartnerAddress,
                   v.PersonName, v.Reference, v.Description, v.OriginalDocs, v.Status, v.CancelReason, v.CancelledAt, cu.FullName AS CancelledByName,
                   v.CreatedAt, u.FullName AS CreatedByName, co.CompanyName, co.TaxCode AS CompanyTaxCode, co.Address AS CompanyAddress,
                   cur.CurrencyCode
            FROM pay.CashVoucher v JOIN pay.BankAccount b ON b.Id = v.BankAccountId LEFT JOIN pay.BankAccount tb ON tb.Id = v.TargetAccountId
            JOIN core.Currency cur ON cur.Id = b.CurrencyId
            LEFT JOIN core.Partner pt ON pt.Id = v.PartnerId JOIN core.Company co ON co.Id = v.CompanyId
            LEFT JOIN core.AppUser u ON u.Id = v.CreatedBy LEFT JOIN core.AppUser cu ON cu.Id = v.CancelledBy
            WHERE v.TenantId = @tenantId AND v.Id = @id AND v.IsDeleted = 0;

            SELECT t.Id, t.BankAccountId, b.AccountCode AS BankAccountCode, t.TxnDate, t.Direction, t.Amount, t.Status, t.IsReconciled
            FROM pay.BankTransaction t JOIN pay.BankAccount b ON b.Id = t.BankAccountId
            WHERE t.CashVoucherId = @id AND t.IsDeleted = 0 ORDER BY t.Id;
            """, new { tenantId, id });
        var d = await g.ReadFirstOrDefaultAsync<CashVoucherDetail>();
        if (d is null) return null;
        return d with { Transactions = (await g.ReadAsync<CashVoucherTxnDto>()).ToList() };
    }

    public Task<long> InsertAsync(long tenantId, long companyId, string no, CashVoucherNew v, long userId) =>
        ScalarAsync<long>("""
            INSERT pay.CashVoucher(TenantId, CompanyId, VoucherNo, Direction, Category, BankAccountId, TargetAccountId, VoucherDate, Amount, PartnerId,
                                   PersonName, Reference, Description, OriginalDocs, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @no, @Direction, @Category, @BankAccountId, @TargetAccountId, @VoucherDate, @Amount, @PartnerId, @PersonName,
                    @Reference, @Description, @OriginalDocs, N'POSTED', @userId)
            """, new { tenantId, companyId, no, v.Direction, v.Category, v.BankAccountId, v.TargetAccountId, v.VoucherDate, v.Amount, v.PartnerId,
                v.PersonName, v.Reference, v.Description, v.OriginalDocs, userId });

    public async Task<IReadOnlyList<CashVoucherTxnRow>> TransactionsAsync(long voucherId) =>
        (await QueryAsync<CashVoucherTxnRow>("""
            SELECT t.Id, t.BankAccountId, t.Direction, t.Amount, t.Status FROM pay.BankTransaction t WHERE t.CashVoucherId = @voucherId AND t.IsDeleted = 0
            ORDER BY t.Id
            """, new { voucherId })).ToList();

    public async Task<bool> SetCancelledAsync(long id, string reason, long userId) =>
        await ExecAsync("""
            UPDATE pay.CashVoucher SET Status = N'CANCELLED', CancelReason = @reason, CancelledAt = sysutcdatetime(), CancelledBy = @userId,
                   UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'POSTED' AND IsDeleted = 0
            """, new { id, reason, userId }) == 1;

    public async Task<IReadOnlyList<CashVoucherAllocationDto>> AllocationsAsync(long voucherId) =>
        (await QueryAsync<CashVoucherAllocationDto>("""
            SELECT a.Id, a.ProjectId, p.ProjectCode, p.ProjectName, a.CostCodeId, c.CostCode, c.CostName, a.Amount, a.Note
            FROM pay.CashVoucherAllocation a JOIN prj.Project p ON p.Id = a.ProjectId LEFT JOIN est.CostCode c ON c.Id = a.CostCodeId
            WHERE a.VoucherId = @voucherId ORDER BY a.Id
            """, new { voucherId })).ToList();

    public async Task<IReadOnlyList<long>> ReplaceAllocationsAsync(long voucherId, IReadOnlyList<CashVoucherAllocationLine> lines, long userId)
    {
        await ExecAsync("DELETE FROM pay.CashVoucherAllocation WHERE VoucherId = @voucherId", new { voucherId });
        var ids = new List<long>(lines.Count);
        foreach (var l in lines)
            ids.Add(await ScalarAsync<long>("""
                INSERT pay.CashVoucherAllocation(VoucherId, ProjectId, CostCodeId, Amount, Note, CreatedBy) OUTPUT inserted.Id
                VALUES (@voucherId, @ProjectId, @CostCodeId, @Amount, @Note, @userId)
                """, new { voucherId, l.ProjectId, l.CostCodeId, l.Amount, l.Note, userId }));
        return ids;
    }
}
