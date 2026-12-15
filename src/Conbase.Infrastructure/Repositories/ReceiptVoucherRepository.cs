using Conbase.Application.Abstractions;
using Conbase.Application.Finance;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

/// <summary>SQL shared by every query that needs the money received per receivable.</summary>
public static class ReceiptSql
{
    /// <summary>
    /// Money actually received, one row per receivable it settled: TenantId, CompanyId, ReceivableId, TxnDate, Amount. Posted (not voided) bank
    /// transactions only – receipts recorded before V039 carry their receivable on the transaction, later ones are split by the voucher's allocations.
    /// </summary>
    public const string Flows = """
        SELECT t.TenantId, t.CompanyId, t.ReceivableId, t.TxnDate, t.Amount
        FROM pay.BankTransaction t
        WHERE t.ReceivableId IS NOT NULL AND t.Direction = N'IN' AND t.Status = N'POSTED' AND t.IsDeleted = 0
        UNION ALL
        SELECT t.TenantId, t.CompanyId, a.ReceivableId, t.TxnDate, a.Amount
        FROM pay.BankTransaction t JOIN pay.ReceiptAllocation a ON a.VoucherId = t.ReceiptVoucherId
        WHERE t.Direction = N'IN' AND t.Status = N'POSTED' AND t.IsDeleted = 0
        """;
}

public sealed class ReceiptVoucherRepository(IDbSession db) : RepositoryBase(db), IReceiptVoucherRepository
{
    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["voucherNo"] = "v.VoucherNo", ["receiptDate"] = "v.ReceiptDate", ["amount"] = "v.Amount", ["partnerName"] = "pt.PartnerName", ["status"] = "v.Status",
    };

    private const string From = """
        FROM pay.ReceiptVoucher v JOIN core.Partner pt ON pt.Id = v.PartnerId JOIN pay.BankAccount b ON b.Id = v.BankAccountId
        """;

    /// <summary>
    /// Visible = every project the voucher settles is in the user's scope. The scope test is wrapped in CASE so that an UNKNOWN result (NULL columns)
    /// counts as "out of scope" instead of slipping through NOT.
    /// </summary>
    private static string Where(bool withStatus) => $"""
        v.TenantId = @tenantId AND v.CompanyId = @companyId AND v.IsDeleted = 0
        AND (@partnerId IS NULL OR v.PartnerId = @partnerId) AND (@bankAccountId IS NULL OR v.BankAccountId = @bankAccountId)
        AND (@from IS NULL OR v.ReceiptDate >= @from) AND (@to IS NULL OR v.ReceiptDate <= @to)
        {(withStatus ? "AND (@status IS NULL OR v.Status = @status)" : "")}
        AND (@projectId IS NULL OR EXISTS (SELECT 1 FROM pay.ReceiptAllocation a JOIN fin.Receivable r ON r.Id = a.ReceivableId
                                           WHERE a.VoucherId = v.Id AND r.ProjectId = @projectId))
        AND (@receivableId IS NULL OR EXISTS (SELECT 1 FROM pay.ReceiptAllocation a WHERE a.VoucherId = v.Id AND a.ReceivableId = @receivableId))
        AND (@search IS NULL OR v.VoucherNo LIKE @search OR v.BankReference LIKE @search OR pt.PartnerName LIKE @search OR v.Description LIKE @search
             OR EXISTS (SELECT 1 FROM pay.ReceiptAllocation a JOIN fin.Receivable r ON r.Id = a.ReceivableId
                        WHERE a.VoucherId = v.Id AND r.ReceivableNo LIKE @search))
        AND NOT EXISTS (SELECT 1 FROM pay.ReceiptAllocation a JOIN fin.Receivable r ON r.Id = a.ReceivableId JOIN prj.Project p ON p.Id = r.ProjectId
                        WHERE a.VoucherId = v.Id AND CASE WHEN {ScopeSql.ProjectPredicate} THEN 1 ELSE 0 END = 0)
        """;

    private static object Params(long tenantId, long companyId, ReceiptVoucherQuery q, ProjectScope scope, long userId, object? extra = null)
    {
        var dp = ScopeSql.Params(scope, userId, new
        {
            tenantId, companyId, partnerId = q.PartnerId, bankAccountId = q.BankAccountId, projectId = q.ProjectId, receivableId = q.ReceivableId,
            from = q.From, to = q.To, status = q.Status, search = Like(q.Search), q.Offset, q.PageSize,
        });
        if (extra is not null) dp.AddDynamicParams(extra);
        return dp;
    }

    public async Task<PagedResult<ReceiptVoucherListItem>> ListAsync(long tenantId, long companyId, ReceiptVoucherQuery q, ProjectScope scope, long userId)
    {
        var p = Params(tenantId, companyId, q, scope, userId);
        var where = Where(true);
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {From} WHERE {where}", p);
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort) ? "v.ReceiptDate DESC" : q.ResolveSort(Sorts, "v.Id");
        var items = await QueryAsync<ReceiptVoucherListItem>($"""
            SELECT v.Id, v.VoucherNo, v.ReceiptDate, v.PartnerId, pt.PartnerName, v.BankAccountId, b.AccountCode AS BankAccountCode, v.BankReference, v.Amount,
                   (SELECT COUNT(*) FROM pay.ReceiptAllocation a WHERE a.VoucherId = v.Id) AS Allocations,
                   (SELECT STRING_AGG(x.ProjectCode, N', ') WITHIN GROUP (ORDER BY x.ProjectCode)
                    FROM (SELECT DISTINCT p.ProjectCode FROM pay.ReceiptAllocation a JOIN fin.Receivable r ON r.Id = a.ReceivableId
                          JOIN prj.Project p ON p.Id = r.ProjectId WHERE a.VoucherId = v.Id) x) AS Projects,
                   v.Description, v.Status
            {From} WHERE {where} ORDER BY {order}, v.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<ReceiptVoucherListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private sealed record VoucherTotals(int Posted, decimal PostedAmount, int Cancelled);
    private sealed record OpenTotals(decimal OpenAmount, decimal Overdue);

    public async Task<ReceiptVoucherSummary> SummaryAsync(long tenantId, long companyId, ReceiptVoucherQuery q, ProjectScope scope, long userId, DateOnly today)
    {
        var v = (await FirstAsync<VoucherTotals>($"""
            SELECT ISNULL(SUM(CASE WHEN v.Status = N'POSTED' THEN 1 ELSE 0 END), 0) AS Posted,
                   ISNULL(SUM(CASE WHEN v.Status = N'POSTED' THEN v.Amount ELSE 0 END), 0) AS PostedAmount,
                   ISNULL(SUM(CASE WHEN v.Status = N'CANCELLED' THEN 1 ELSE 0 END), 0) AS Cancelled
            {From} WHERE {Where(false)}
            """, Params(tenantId, companyId, q, scope, userId)))!;
        var o = (await FirstAsync<OpenTotals>($"""
            SELECT ISNULL(SUM(r.OpenAmount), 0) AS OpenAmount, ISNULL(SUM(CASE WHEN r.DueDate < @today THEN r.OpenAmount ELSE 0 END), 0) AS Overdue
            FROM fin.Receivable r JOIN prj.Project p ON p.Id = r.ProjectId
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0 AND r.Status IN (N'OPEN', N'PARTIALLY_RECEIVED')
              AND (@partnerId IS NULL OR r.PartnerId = @partnerId) AND (@projectId IS NULL OR r.ProjectId = @projectId)
              AND {ScopeSql.ProjectPredicate}
            """, Params(tenantId, companyId, q, scope, userId, new { today })))!;
        return new ReceiptVoucherSummary(v.Posted, v.PostedAmount, v.Cancelled, o.OpenAmount, o.Overdue);
    }

    public Task<ReceiptVoucherRow?> RowAsync(long tenantId, long id, bool forUpdate = false) =>
        FirstAsync<ReceiptVoucherRow?>($"""
            SELECT v.Id, v.CompanyId, v.VoucherNo, v.PartnerId, v.BankAccountId, v.ReceiptDate, v.Amount, v.BankReference, v.Status
            FROM pay.ReceiptVoucher v {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE v.TenantId = @tenantId AND v.Id = @id AND v.IsDeleted = 0
            """, new { tenantId, id });

    public async Task<IReadOnlyList<ReceiptAllocationRow>> AllocationsAsync(long voucherId) =>
        (await QueryAsync<ReceiptAllocationRow>("""
            SELECT a.Id, a.ReceivableId, r.ProjectId, r.ContractId, r.SourceType, a.Amount
            FROM pay.ReceiptAllocation a JOIN fin.Receivable r ON r.Id = a.ReceivableId WHERE a.VoucherId = @voucherId ORDER BY a.Id
            """, new { voucherId })).ToList();

    private sealed record Head(long Id, string VoucherNo, DateOnly ReceiptDate, long PartnerId, string PartnerName, string? PartnerTaxCode, long BankAccountId,
        string BankAccountCode, string BankName, string BankAccountNo, string BankReference, decimal Amount, string? Description, string Status,
        string? CancelReason, DateTime? CancelledAt, string? CancelledByName, long? BankTransactionId, DateTime CreatedAt, string? CreatedByName);

    public async Task<ReceiptVoucherDetail?> GetAsync(long tenantId, long id)
    {
        using var g = await MultiAsync("""
            SELECT v.Id, v.VoucherNo, v.ReceiptDate, v.PartnerId, pt.PartnerName, pt.TaxCode AS PartnerTaxCode, v.BankAccountId, b.AccountCode AS BankAccountCode,
                   b.BankName, b.AccountNo AS BankAccountNo, v.BankReference, v.Amount, v.Description, v.Status, v.CancelReason, v.CancelledAt,
                   cu.FullName AS CancelledByName, t.Id AS BankTransactionId, v.CreatedAt, u.FullName AS CreatedByName
            FROM pay.ReceiptVoucher v JOIN core.Partner pt ON pt.Id = v.PartnerId JOIN pay.BankAccount b ON b.Id = v.BankAccountId
            LEFT JOIN pay.BankTransaction t ON t.ReceiptVoucherId = v.Id
            LEFT JOIN core.AppUser u ON u.Id = v.CreatedBy LEFT JOIN core.AppUser cu ON cu.Id = v.CancelledBy
            WHERE v.TenantId = @tenantId AND v.Id = @id AND v.IsDeleted = 0;

            SELECT a.Id, a.ReceivableId, r.ReceivableNo, r.SourceType,
                   CASE r.SourceType WHEN N'PAYMENT_CLAIM' THEN pc.ClaimNo WHEN N'AR_INVOICE' THEN ISNULL(ai.InvoiceSeries + N'/', N'') + ai.InvoiceNo END AS SourceNo,
                   r.ProjectId, p.ProjectCode, r.ContractId, c.ContractNo, r.Description, r.Amount AS ReceivableAmount, r.ReceivedAmount AS ReceivableReceived,
                   r.DueDate, r.Status AS ReceivableStatus, a.Amount
            FROM pay.ReceiptAllocation a JOIN fin.Receivable r ON r.Id = a.ReceivableId JOIN prj.Project p ON p.Id = r.ProjectId
            LEFT JOIN ctr.Contract c ON c.Id = r.ContractId LEFT JOIN acp.PaymentClaim pc ON pc.Id = r.PaymentClaimId
            LEFT JOIN fin.ArInvoice ai ON ai.Id = r.ArInvoiceId
            WHERE a.VoucherId = @id ORDER BY a.Id;
            """, new { tenantId, id });
        var h = await g.ReadFirstOrDefaultAsync<Head>();
        if (h is null) return null;
        var lines = (await g.ReadAsync<ReceiptAllocationDto>()).ToList();
        return new ReceiptVoucherDetail(h.Id, h.VoucherNo, h.ReceiptDate, h.PartnerId, h.PartnerName, h.PartnerTaxCode, h.BankAccountId, h.BankAccountCode,
            h.BankName, h.BankAccountNo, h.BankReference, h.Amount, h.Description, h.Status, h.CancelReason, h.CancelledAt, h.CancelledByName,
            h.BankTransactionId, h.CreatedAt, h.CreatedByName, lines);
    }

    public Task<long> InsertAsync(long tenantId, long companyId, string no, ReceiptVoucherNew v, long userId) =>
        ScalarAsync<long>("""
            INSERT pay.ReceiptVoucher(TenantId, CompanyId, VoucherNo, PartnerId, BankAccountId, ReceiptDate, Amount, BankReference, Description, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @no, @PartnerId, @BankAccountId, @ReceiptDate, @Amount, @BankReference, @Description, N'POSTED', @userId)
            """, new { tenantId, companyId, no, v.PartnerId, v.BankAccountId, v.ReceiptDate, v.Amount, v.BankReference, v.Description, userId });

    public Task<long> InsertAllocationAsync(long voucherId, long receivableId, decimal amount) =>
        ScalarAsync<long>("""
            INSERT pay.ReceiptAllocation(VoucherId, ReceivableId, Amount) OUTPUT inserted.Id VALUES (@voucherId, @receivableId, @amount)
            """, new { voucherId, receivableId, amount });

    public Task<long?> TransactionIdAsync(long voucherId) =>
        ScalarAsync<long?>("SELECT Id FROM pay.BankTransaction WHERE ReceiptVoucherId = @voucherId AND IsDeleted = 0", new { voucherId });

    public async Task<bool> SetCancelledAsync(long id, string reason, long userId) =>
        await ExecAsync("""
            UPDATE pay.ReceiptVoucher SET Status = N'CANCELLED', CancelReason = @reason, CancelledAt = sysutcdatetime(), CancelledBy = @userId,
                   UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'POSTED' AND IsDeleted = 0
            """, new { id, reason, userId }) == 1;
}
