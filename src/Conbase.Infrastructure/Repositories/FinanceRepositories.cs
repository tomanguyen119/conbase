using Conbase.Application.Abstractions;
using Conbase.Application.Finance;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class FinanceRepository(IDbSession db) : RepositoryBase(db), IFinanceRepository
{
    /// <summary>Records without a project (company-level payables) are visible only with company-wide scope.</summary>
    private const string OptionalProjectScope = $"""
        ((x.ProjectId IS NULL AND (@ScopeAll = 1 OR x.CompanyId IN @ScopeCompanyIds)) OR (x.ProjectId IS NOT NULL AND {ScopeSql.ProjectPredicate}))
        """;

    // ------------------------------------------------------------ payables
    private static readonly Dictionary<string, string> PayableSorts = new()
    {
        ["payableNo"] = "x.PayableNo", ["dueDate"] = "x.DueDate", ["amount"] = "x.Amount", ["openAmount"] = "x.OpenAmount", ["partnerName"] = "pt.PartnerName",
        ["status"] = "x.Status",
    };

    private const string PayableSourceNo = """
        CASE x.SourceType WHEN N'PAYMENT_CLAIM' THEN (SELECT pc.ClaimNo FROM acp.PaymentClaim pc WHERE pc.Id = x.PaymentClaimId)
                          WHEN N'AP_INVOICE' THEN (SELECT ISNULL(i.InvoiceSeries + N'/', N'') + i.InvoiceNo FROM fin.ApInvoice i WHERE i.Id = x.ApInvoiceId)
                          WHEN N'EXPENSE' THEN (SELECT er.RequestNo FROM fin.ExpenseRequest er WHERE er.Id = x.ExpenseRequestId)
                          ELSE NULL END
        """;

    public async Task<PagedResult<PayableListItem>> ListPayablesAsync(long tenantId, long companyId, DebtQuery q, ProjectScope scope, long userId, DateOnly today)
    {
        var where = $"""
            x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0
            AND (@projectId IS NULL OR x.ProjectId = @projectId) AND (@partnerId IS NULL OR x.PartnerId = @partnerId)
            AND (@contractId IS NULL OR x.ContractId = @contractId) AND (@status IS NULL OR x.Status = @status)
            AND (@sourceType IS NULL OR x.SourceType = @sourceType) AND (@dueTo IS NULL OR x.DueDate <= @dueTo)
            AND (@openOnly = 0 OR x.Status IN (N'OPEN', N'PARTIALLY_PAID'))
            AND (@schedulable = 0 OR (x.Status IN (N'OPEN', N'PARTIALLY_PAID') AND x.Amount - x.PaidAmount - x.ScheduledAmount > 0))
            AND (@search IS NULL OR x.PayableNo LIKE @search OR x.Description LIKE @search OR pt.PartnerName LIKE @search OR c.ContractNo LIKE @search)
            AND {OptionalProjectScope}
            """;
        const string from = """
            FROM fin.Payable x JOIN core.Partner pt ON pt.Id = x.PartnerId LEFT JOIN prj.Project p ON p.Id = x.ProjectId LEFT JOIN ctr.Contract c ON c.Id = x.ContractId
            """;
        var p = ScopeSql.Params(scope, userId, new
        {
            tenantId, companyId, projectId = q.ProjectId, partnerId = q.PartnerId, contractId = q.ContractId, status = q.Status, sourceType = q.SourceType,
            dueTo = q.DueTo, openOnly = q.OpenOnly, schedulable = q.Schedulable, search = Like(q.Search), today, q.Offset, q.PageSize,
        });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var order = q.Sort is null || !PayableSorts.ContainsKey(q.Sort) ? "x.DueDate ASC" : q.ResolveSort(PayableSorts, "x.Id");
        var items = await QueryAsync<PayableListItem>($"""
            SELECT x.Id, x.PayableNo, x.PartnerId, pt.PartnerName, x.ProjectId, p.ProjectCode, x.ContractId, c.ContractNo, x.SourceType, {PayableSourceNo} AS SourceNo,
                   x.Description, x.Amount, x.ScheduledAmount, x.PaidAmount, x.OpenAmount, x.Amount - x.PaidAmount - x.ScheduledAmount AS Unscheduled, x.DueDate,
                   CASE WHEN x.DueDate < @today AND x.Status IN (N'OPEN', N'PARTIALLY_PAID') THEN DATEDIFF(day, x.DueDate, @today) ELSE 0 END AS OverdueDays, x.Status
            {from} WHERE {where} ORDER BY {order}, x.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<PayableListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private const string PayableRowSelect = """
        SELECT x.Id, x.CompanyId, x.PayableNo, x.PartnerId, x.ProjectId, x.ContractId, x.SourceType, x.ApInvoiceId, x.PaymentClaimId, x.Amount, x.ScheduledAmount,
               x.PaidAmount, x.DueDate, x.Status, x.Description
        """;

    public Task<PayableRow?> PayableAsync(long tenantId, long id, bool forUpdate = false) =>
        FirstAsync<PayableRow?>($"""
            {PayableRowSelect} FROM fin.Payable x {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE x.TenantId = @tenantId AND x.Id = @id AND x.IsDeleted = 0
            """, new { tenantId, id });

    public Task<PayableRow?> ContractPayableAsync(long contractId, string sourceType) =>
        FirstAsync<PayableRow?>($"""
            {PayableRowSelect} FROM fin.Payable x WHERE x.ContractId = @contractId AND x.SourceType = @sourceType AND x.IsDeleted = 0 AND x.Status <> N'CANCELLED'
            """, new { contractId, sourceType });

    private sealed record PayableHead(long Id, string PayableNo, long PartnerId, string PartnerName, long? ProjectId, string? ProjectCode, string? ProjectName,
        long? ContractId, string? ContractNo, string SourceType, long? ApInvoiceId, string? InvoiceNo, long? PaymentClaimId, string? ClaimNo, string Description,
        decimal Amount, decimal ScheduledAmount, decimal PaidAmount, decimal OpenAmount, DateOnly DueDate, string Status, DateTime CreatedAt);

    public async Task<PayableDetail?> GetPayableAsync(long tenantId, long id)
    {
        using var g = await MultiAsync("""
            SELECT x.Id, x.PayableNo, x.PartnerId, pt.PartnerName, x.ProjectId, p.ProjectCode, p.ProjectName, x.ContractId, c.ContractNo, x.SourceType,
                   x.ApInvoiceId, ISNULL(i.InvoiceSeries + N'/', N'') + i.InvoiceNo AS InvoiceNo, x.PaymentClaimId, pc.ClaimNo, x.Description, x.Amount,
                   x.ScheduledAmount, x.PaidAmount, x.OpenAmount, x.DueDate, x.Status, x.CreatedAt
            FROM fin.Payable x JOIN core.Partner pt ON pt.Id = x.PartnerId LEFT JOIN prj.Project p ON p.Id = x.ProjectId LEFT JOIN ctr.Contract c ON c.Id = x.ContractId
            LEFT JOIN fin.ApInvoice i ON i.Id = x.ApInvoiceId LEFT JOIN acp.PaymentClaim pc ON pc.Id = x.PaymentClaimId
            WHERE x.TenantId = @tenantId AND x.Id = @id AND x.IsDeleted = 0;

            SELECT o.Id AS OrderId, o.OrderNo, v.VoucherNo, v.VoucherDate AS PaidDate, o.Amount, o.BankReference, b.AccountCode AS BankAccountCode, o.Status, pl.PlanNo
            FROM pay.PaymentOrder o JOIN pay.BankAccount b ON b.Id = o.BankAccountId
            JOIN pay.PaymentPlanLine l ON l.Id = o.PlanLineId JOIN pay.PaymentPlan pl ON pl.Id = l.PlanId
            LEFT JOIN pay.PaymentVoucher v ON v.PaymentOrderId = o.Id AND v.IsDeleted = 0 AND v.Status <> N'CANCELLED'
            WHERE o.PayableId = @id AND o.IsDeleted = 0 ORDER BY o.CreatedAt DESC, o.Id DESC;
            """, new { tenantId, id });
        var h = await g.ReadFirstOrDefaultAsync<PayableHead>();
        if (h is null) return null;
        var pays = (await g.ReadAsync<PayablePaymentDto>()).ToList();
        return new PayableDetail(h.Id, h.PayableNo, h.PartnerId, h.PartnerName, h.ProjectId, h.ProjectCode, h.ProjectName, h.ContractId, h.ContractNo, h.SourceType,
            h.ApInvoiceId, h.InvoiceNo, h.PaymentClaimId, h.ClaimNo, h.Description, h.Amount, h.ScheduledAmount, h.PaidAmount, h.OpenAmount, h.DueDate, h.Status,
            h.CreatedAt, pays);
    }

    public Task<long> InsertPayableAsync(long tenantId, long companyId, string no, PayableNew x, long userId) =>
        ScalarAsync<long>("""
            INSERT fin.Payable(TenantId, CompanyId, PayableNo, PartnerId, ProjectId, ContractId, SourceType, ApInvoiceId, PaymentClaimId, PaymentTermId,
                               Description, Amount, DueDate, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @no, @PartnerId, @ProjectId, @ContractId, @SourceType, @ApInvoiceId, @PaymentClaimId, @PaymentTermId, @Description,
                    @Amount, @DueDate, N'OPEN', @userId)
            """, new { tenantId, companyId, no, x.PartnerId, x.ProjectId, x.ContractId, x.SourceType, x.ApInvoiceId, x.PaymentClaimId, x.PaymentTermId,
                x.Description, x.Amount, x.DueDate, userId });

    public async Task<bool> AdjustPayableAsync(long id, decimal scheduledDelta, decimal paidDelta, long userId) =>
        await ExecAsync("""
            UPDATE fin.Payable SET ScheduledAmount = ScheduledAmount + @scheduledDelta, PaidAmount = PaidAmount + @paidDelta,
                   Status = CASE WHEN PaidAmount + @paidDelta >= Amount THEN N'PAID' WHEN PaidAmount + @paidDelta > 0 THEN N'PARTIALLY_PAID' ELSE N'OPEN' END,
                   UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND IsDeleted = 0 AND Status <> N'CANCELLED' AND ScheduledAmount + @scheduledDelta >= 0 AND PaidAmount + @paidDelta >= 0
              AND PaidAmount + @paidDelta + ScheduledAmount + @scheduledDelta <= Amount
            """, new { id, scheduledDelta, paidDelta, userId }) == 1;

    public async Task<bool> CancelPayableAsync(long id, long userId) =>
        await ExecAsync("""
            UPDATE fin.Payable SET Status = N'CANCELLED', UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'OPEN' AND PaidAmount = 0 AND ScheduledAmount = 0
            """, new { id, userId }) == 1;

    // ------------------------------------------------------------ receivables
    private static readonly Dictionary<string, string> ReceivableSorts = new()
    {
        ["receivableNo"] = "x.ReceivableNo", ["dueDate"] = "x.DueDate", ["amount"] = "x.Amount", ["openAmount"] = "x.OpenAmount", ["partnerName"] = "pt.PartnerName",
        ["status"] = "x.Status",
    };

    public async Task<PagedResult<ReceivableListItem>> ListReceivablesAsync(long tenantId, long companyId, DebtQuery q, ProjectScope scope, long userId, DateOnly today)
    {
        var where = $"""
            x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0
            AND (@projectId IS NULL OR x.ProjectId = @projectId) AND (@partnerId IS NULL OR x.PartnerId = @partnerId)
            AND (@contractId IS NULL OR x.ContractId = @contractId) AND (@status IS NULL OR x.Status = @status)
            AND (@sourceType IS NULL OR x.SourceType = @sourceType) AND (@dueTo IS NULL OR x.DueDate <= @dueTo)
            AND (@openOnly = 0 OR x.Status IN (N'OPEN', N'PARTIALLY_RECEIVED'))
            AND (@search IS NULL OR x.ReceivableNo LIKE @search OR x.Description LIKE @search OR pt.PartnerName LIKE @search OR c.ContractNo LIKE @search)
            AND {ScopeSql.ProjectPredicate}
            """;
        const string from = """
            FROM fin.Receivable x JOIN core.Partner pt ON pt.Id = x.PartnerId JOIN prj.Project p ON p.Id = x.ProjectId LEFT JOIN ctr.Contract c ON c.Id = x.ContractId
            """;
        var p = ScopeSql.Params(scope, userId, new
        {
            tenantId, companyId, projectId = q.ProjectId, partnerId = q.PartnerId, contractId = q.ContractId, status = q.Status, sourceType = q.SourceType,
            dueTo = q.DueTo, openOnly = q.OpenOnly, search = Like(q.Search), today, q.Offset, q.PageSize,
        });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var order = q.Sort is null || !ReceivableSorts.ContainsKey(q.Sort) ? "x.DueDate ASC" : q.ResolveSort(ReceivableSorts, "x.Id");
        var items = await QueryAsync<ReceivableListItem>($"""
            SELECT x.Id, x.ReceivableNo, x.PartnerId, pt.PartnerName, x.ProjectId, p.ProjectCode, x.ContractId, c.ContractNo, x.SourceType,
                   CASE x.SourceType WHEN N'AR_INVOICE' THEN (SELECT ISNULL(ai.InvoiceSeries + N'/', N'') + ai.InvoiceNo FROM fin.ArInvoice ai WHERE ai.Id = x.ArInvoiceId)
                        ELSE (SELECT pc.ClaimNo FROM acp.PaymentClaim pc WHERE pc.Id = x.PaymentClaimId) END AS SourceNo, x.Description, x.Amount, x.ReceivedAmount,
                   x.OpenAmount, x.DueDate,
                   CASE WHEN x.DueDate < @today AND x.Status IN (N'OPEN', N'PARTIALLY_RECEIVED') THEN DATEDIFF(day, x.DueDate, @today) ELSE 0 END AS OverdueDays, x.Status
            {from} WHERE {where} ORDER BY {order}, x.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<ReceivableListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private const string ReceivableRowSelect = """
        SELECT x.Id, x.CompanyId, x.ReceivableNo, x.PartnerId, x.ProjectId, x.ContractId, x.SourceType, x.Amount, x.ReceivedAmount, x.Status
        """;

    public Task<ReceivableRow?> ReceivableAsync(long tenantId, long id, bool forUpdate = false) =>
        FirstAsync<ReceivableRow?>($"""
            {ReceivableRowSelect} FROM fin.Receivable x {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE x.TenantId = @tenantId AND x.Id = @id AND x.IsDeleted = 0
            """, new { tenantId, id });

    public Task<ReceivableRow?> ContractReceivableAsync(long contractId, string sourceType) =>
        FirstAsync<ReceivableRow?>($"""
            {ReceivableRowSelect} FROM fin.Receivable x WHERE x.ContractId = @contractId AND x.SourceType = @sourceType AND x.IsDeleted = 0 AND x.Status <> N'CANCELLED'
            """, new { contractId, sourceType });

    private sealed record ReceivableHead(long Id, string ReceivableNo, long PartnerId, string PartnerName, long ProjectId, string ProjectCode, string ProjectName,
        long? ContractId, string? ContractNo, string SourceType, long? PaymentClaimId, string? ClaimNo, string Description, decimal Amount, decimal ReceivedAmount,
        decimal OpenAmount, DateOnly DueDate, string Status, DateTime CreatedAt, long? ArInvoiceId, string? InvoiceNo);

    public async Task<ReceivableDetail?> GetReceivableAsync(long tenantId, long id)
    {
        using var g = await MultiAsync("""
            SELECT x.Id, x.ReceivableNo, x.PartnerId, pt.PartnerName, x.ProjectId, p.ProjectCode, p.ProjectName, x.ContractId, c.ContractNo, x.SourceType,
                   x.PaymentClaimId, pc.ClaimNo, x.Description, x.Amount, x.ReceivedAmount, x.OpenAmount, x.DueDate, x.Status, x.CreatedAt,
                   x.ArInvoiceId, ISNULL(ai.InvoiceSeries + N'/', N'') + ai.InvoiceNo AS InvoiceNo
            FROM fin.Receivable x JOIN core.Partner pt ON pt.Id = x.PartnerId JOIN prj.Project p ON p.Id = x.ProjectId LEFT JOIN ctr.Contract c ON c.Id = x.ContractId
            LEFT JOIN acp.PaymentClaim pc ON pc.Id = x.PaymentClaimId LEFT JOIN fin.ArInvoice ai ON ai.Id = x.ArInvoiceId
            WHERE x.TenantId = @tenantId AND x.Id = @id AND x.IsDeleted = 0;

            SELECT x.Id, x.TxnDate, x.Amount, x.BankAccountCode, x.Reference, x.Description, x.Status, x.VoucherId, x.VoucherNo
            FROM (SELECT t.Id, t.TxnDate, t.Amount, b.AccountCode AS BankAccountCode, t.Reference, t.Description, t.Status,
                         CAST(NULL AS bigint) AS VoucherId, CAST(NULL AS nvarchar(50)) AS VoucherNo
                  FROM pay.BankTransaction t JOIN pay.BankAccount b ON b.Id = t.BankAccountId WHERE t.ReceivableId = @id AND t.IsDeleted = 0
                  UNION ALL
                  SELECT t.Id, v.ReceiptDate, a.Amount, b.AccountCode, v.BankReference, v.Description, t.Status, v.Id, v.VoucherNo
                  FROM pay.ReceiptAllocation a JOIN pay.ReceiptVoucher v ON v.Id = a.VoucherId JOIN pay.BankAccount b ON b.Id = v.BankAccountId
                  JOIN pay.BankTransaction t ON t.ReceiptVoucherId = v.Id
                  WHERE a.ReceivableId = @id AND v.IsDeleted = 0) x
            ORDER BY x.TxnDate, x.Id;
            """, new { tenantId, id });
        var h = await g.ReadFirstOrDefaultAsync<ReceivableHead>();
        if (h is null) return null;
        var receipts = (await g.ReadAsync<ReceiptDto>()).ToList();
        return new ReceivableDetail(h.Id, h.ReceivableNo, h.PartnerId, h.PartnerName, h.ProjectId, h.ProjectCode, h.ProjectName, h.ContractId, h.ContractNo,
            h.SourceType, h.PaymentClaimId, h.ClaimNo, h.Description, h.Amount, h.ReceivedAmount, h.OpenAmount, h.DueDate, h.Status, h.CreatedAt, receipts)
        { ArInvoiceId = h.ArInvoiceId, InvoiceNo = h.InvoiceNo };
    }

    public Task<long> InsertReceivableAsync(long tenantId, long companyId, string no, ReceivableNew x, long userId) =>
        ScalarAsync<long>("""
            INSERT fin.Receivable(TenantId, CompanyId, ReceivableNo, PartnerId, ProjectId, ContractId, SourceType, PaymentClaimId, ArInvoiceId, Description, Amount,
                                  DueDate, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @no, @PartnerId, @ProjectId, @ContractId, @SourceType, @PaymentClaimId, @ArInvoiceId, @Description, @Amount, @DueDate,
                    N'OPEN', @userId)
            """, new { tenantId, companyId, no, x.PartnerId, x.ProjectId, x.ContractId, x.SourceType, x.PaymentClaimId, x.ArInvoiceId, x.Description, x.Amount,
                x.DueDate, userId });

    public async Task<bool> AdjustReceivedAsync(long id, decimal delta, long userId) =>
        await ExecAsync("""
            UPDATE fin.Receivable SET ReceivedAmount = ReceivedAmount + @delta,
                   Status = CASE WHEN ReceivedAmount + @delta >= Amount THEN N'RECEIVED' WHEN ReceivedAmount + @delta > 0 THEN N'PARTIALLY_RECEIVED' ELSE N'OPEN' END,
                   UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND IsDeleted = 0 AND Status <> N'CANCELLED' AND ReceivedAmount + @delta BETWEEN 0 AND Amount
            """, new { id, delta, userId }) == 1;

    public async Task<bool> ChangeReceivableAmountAsync(long id, decimal delta, long userId) =>
        await ExecAsync("""
            UPDATE fin.Receivable SET Amount = Amount + @delta,
                   Status = CASE WHEN ReceivedAmount >= Amount + @delta THEN N'RECEIVED' WHEN ReceivedAmount > 0 THEN N'PARTIALLY_RECEIVED' ELSE N'OPEN' END,
                   UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND IsDeleted = 0 AND Status <> N'CANCELLED' AND Amount + @delta > 0 AND Amount + @delta >= ReceivedAmount
            """, new { id, delta, userId }) == 1;

    public async Task<bool> CancelReceivableAsync(long id, long userId) =>
        await ExecAsync("""
            UPDATE fin.Receivable SET Status = N'CANCELLED', UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id AND Status = N'OPEN' AND ReceivedAmount = 0
            """, new { id, userId }) == 1;

    public async Task<(long Id, int? DueDays)?> ContractTermAsync(long contractId, string termType)
    {
        var r = await FirstAsync<TermRow?>("""
            SELECT TOP 1 Id, DueDays FROM ctr.PaymentTerm WHERE ContractId = @contractId AND TermType = @termType ORDER BY TermNo
            """, new { contractId, termType });
        return r is null ? null : (r.Id, r.DueDays);
    }

    private sealed record TermRow(long Id, int? DueDays);

    public async Task<(decimal Paid, decimal Recovered)> AdvancePositionAsync(long contractId, string direction, long? excludeClaimId)
    {
        var paid = direction == "REVENUE"
            ? "ISNULL((SELECT SUM(ReceivedAmount) FROM fin.Receivable WHERE ContractId = @contractId AND SourceType = N'ADVANCE' AND IsDeleted = 0 AND Status <> N'CANCELLED'), 0)"
            : "ISNULL((SELECT SUM(PaidAmount) FROM fin.Payable WHERE ContractId = @contractId AND SourceType = N'ADVANCE' AND IsDeleted = 0 AND Status <> N'CANCELLED'), 0)";
        var r = await FirstAsync<AdvanceRow>($"""
            SELECT {paid} AS Paid,
                   ISNULL((SELECT SUM(AdvanceRecovery) FROM acp.PaymentClaim WHERE ContractId = @contractId AND IsDeleted = 0
                           AND Status NOT IN (N'CANCELLED', N'REJECTED') AND (@excludeClaimId IS NULL OR Id <> @excludeClaimId)), 0) AS Recovered
            """, new { contractId, excludeClaimId });
        return (r!.Paid, r.Recovered);
    }

    private sealed record AdvanceRow(decimal Paid, decimal Recovered);

    // ------------------------------------------------------------ supplier invoices
    private static readonly Dictionary<string, string> InvoiceSorts = new()
    {
        ["invoiceNo"] = "i.InvoiceNo", ["invoiceDate"] = "i.InvoiceDate", ["totalAmount"] = "i.TotalAmount", ["partnerName"] = "pt.PartnerName", ["status"] = "i.Status",
    };

    public async Task<PagedResult<ApInvoiceListItem>> ListApInvoicesAsync(long tenantId, long companyId, ApInvoiceQuery q, ProjectScope scope, long userId)
    {
        var where = $"""
            i.TenantId = @tenantId AND i.CompanyId = @companyId AND i.IsDeleted = 0
            AND (@projectId IS NULL OR i.ProjectId = @projectId) AND (@partnerId IS NULL OR i.PartnerId = @partnerId) AND (@poId IS NULL OR i.PoId = @poId)
            AND (@status IS NULL OR i.Status = @status)
            AND (@search IS NULL OR i.InvoiceNo LIKE @search OR pt.PartnerName LIKE @search OR po.PoNo LIKE @search)
            AND {ScopeSql.ProjectPredicate}
            """;
        const string from = """
            FROM fin.ApInvoice i JOIN core.Partner pt ON pt.Id = i.PartnerId JOIN prj.Project p ON p.Id = i.ProjectId LEFT JOIN pur.PurchaseOrder po ON po.Id = i.PoId
            LEFT JOIN fin.Payable py ON py.ApInvoiceId = i.Id AND py.IsDeleted = 0 LEFT JOIN acp.PaymentClaim pc ON pc.Id = i.PaymentClaimId
            """;
        var p = ScopeSql.Params(scope, userId, new
        {
            tenantId, companyId, projectId = q.ProjectId, partnerId = q.PartnerId, poId = q.PoId, status = q.Status, search = Like(q.Search), q.Offset, q.PageSize,
        });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var order = q.Sort is null || !InvoiceSorts.ContainsKey(q.Sort) ? "i.InvoiceDate DESC" : q.ResolveSort(InvoiceSorts, "i.Id");
        var items = await QueryAsync<ApInvoiceListItem>($"""
            SELECT i.Id, i.InvoiceSeries, i.InvoiceNo, i.InvoiceDate, i.PartnerId, pt.PartnerName, i.ProjectId, p.ProjectCode, i.PoId, po.PoNo, i.SubtotalAmount,
                   i.VatAmount, i.TotalAmount, i.DueDate, i.Status, py.Id AS PayableId, py.PayableNo, i.PaymentClaimId, pc.ClaimNo
            {from} WHERE {where} ORDER BY {order}, i.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<ApInvoiceListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<ApInvoiceRow?> ApInvoiceAsync(long tenantId, long id, bool forUpdate = false) =>
        FirstAsync<ApInvoiceRow?>($"""
            SELECT i.Id, i.CompanyId, i.InvoiceSeries, i.InvoiceNo, i.InvoiceDate, i.PartnerId, i.ProjectId, i.PoId, i.SubtotalAmount, i.VatAmount, i.TotalAmount,
                   i.DueDate, i.Status, i.PaymentClaimId, i.ContractId, i.OutsideContract, i.StockDocumentId, i.DirectCost
            FROM fin.ApInvoice i {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE i.TenantId = @tenantId AND i.Id = @id AND i.IsDeleted = 0
            """, new { tenantId, id });

    public Task<ApInvoiceDetail?> GetApInvoiceAsync(long tenantId, long id) =>
        FirstAsync<ApInvoiceDetail?>($"""
            SELECT i.Id, i.InvoiceSeries, i.InvoiceNo, i.InvoiceDate, i.PartnerId, pt.PartnerName, i.ProjectId, p.ProjectCode, p.ProjectName, i.PoId, po.PoNo,
                   po.SubtotalAmount AS PoSubtotal, i.SubtotalAmount, i.VatAmount, i.TotalAmount, i.DueDate, i.Description, i.Status,
                   {RowVersionB64("i.RowVersion")} AS RowVersion, i.CreatedAt, py.Id AS PayableId, py.PayableNo, py.PaidAmount AS PayablePaid, py.Status AS PayableStatus,
                   i.PaymentClaimId, pc.ClaimNo, i.ContractId, c.ContractNo, i.OutsideContract, i.StockDocumentId, sd.DocNo AS StockDocNo, i.DirectCost
            FROM fin.ApInvoice i JOIN core.Partner pt ON pt.Id = i.PartnerId JOIN prj.Project p ON p.Id = i.ProjectId LEFT JOIN pur.PurchaseOrder po ON po.Id = i.PoId
            LEFT JOIN fin.Payable py ON py.ApInvoiceId = i.Id AND py.IsDeleted = 0
            LEFT JOIN acp.PaymentClaim pc ON pc.Id = i.PaymentClaimId LEFT JOIN ctr.Contract c ON c.Id = i.ContractId
            LEFT JOIN inv.StockDocument sd ON sd.Id = i.StockDocumentId
            WHERE i.TenantId = @tenantId AND i.Id = @id AND i.IsDeleted = 0
            """, new { tenantId, id });

    public async Task<bool> ApInvoiceNoExistsAsync(long partnerId, string? series, string no, long? excludeId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM fin.ApInvoice WHERE PartnerId = @partnerId AND InvoiceNo = @no AND ISNULL(InvoiceSeries, N'') = ISNULL(@series, N'')
              AND IsDeleted = 0 AND Status <> N'CANCELLED' AND (@excludeId IS NULL OR Id <> @excludeId)
            """, new { partnerId, series, no, excludeId }) > 0
        // the same bill paid through an expense request (not cancelled / rejected) is not recorded again as a supplier invoice
        || await ScalarAsync<int>("""
            SELECT COUNT(*) FROM fin.ExpenseRequest WITH (UPDLOCK, HOLDLOCK) WHERE PartnerId = @partnerId AND InvoiceNo = @no
              AND ISNULL(InvoiceSeries, N'') = ISNULL(@series, N'') AND IsDeleted = 0 AND Status NOT IN (N'CANCELLED', N'REJECTED')
            """, new { partnerId, series, no }) > 0;

    public Task<long> InsertApInvoiceAsync(long tenantId, long companyId, ApInvoiceInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT fin.ApInvoice(TenantId, CompanyId, InvoiceNo, InvoiceSeries, InvoiceDate, PartnerId, ProjectId, PoId, SubtotalAmount, VatAmount, DueDate,
                                 Description, Status, CreatedBy, PaymentClaimId, ContractId, OutsideContract, StockDocumentId, DirectCost)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @InvoiceNo, @InvoiceSeries, @InvoiceDate, @PartnerId, @ProjectId, @PoId, @SubtotalAmount, @VatAmount, @DueDate,
                    @Description, N'DRAFT', @userId, @PaymentClaimId, @ContractId, @OutsideContract, @StockDocumentId, @DirectCost)
            """, new { tenantId, companyId, i.InvoiceNo, i.InvoiceSeries, i.InvoiceDate, i.PartnerId, i.ProjectId, i.PoId, i.SubtotalAmount, i.VatAmount, i.DueDate,
                i.Description, userId, i.PaymentClaimId, i.ContractId, i.OutsideContract, i.StockDocumentId, i.DirectCost });

    public async Task<bool> UpdateApInvoiceAsync(long id, ApInvoiceInput i, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE fin.ApInvoice SET InvoiceNo = @InvoiceNo, InvoiceSeries = @InvoiceSeries, InvoiceDate = @InvoiceDate, PartnerId = @PartnerId, PoId = @PoId,
                   SubtotalAmount = @SubtotalAmount, VatAmount = @VatAmount, DueDate = @DueDate, Description = @Description,
                   PaymentClaimId = @PaymentClaimId, ContractId = @ContractId, OutsideContract = @OutsideContract,
                   StockDocumentId = @StockDocumentId, DirectCost = @DirectCost,
                   UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion AND Status = N'DRAFT'
            """, new { id, i.InvoiceNo, i.InvoiceSeries, i.InvoiceDate, i.PartnerId, i.PoId, i.SubtotalAmount, i.VatAmount, i.DueDate, i.Description, rowVersion,
                userId, i.PaymentClaimId, i.ContractId, i.OutsideContract, i.StockDocumentId, i.DirectCost }) == 1;

    public Task<ClaimInvoiceRef?> ClaimForInvoiceAsync(long tenantId, long claimId, long? excludeInvoiceId, bool forUpdate = false) =>
        FirstAsync<ClaimInvoiceRef?>($"""
            SELECT pc.Id, pc.CompanyId, pc.ClaimNo, pc.ContractId, c.ContractNo, pc.ProjectId, c.PartnerId, pc.Direction, pc.Status,
                   pc.GrossAmount - pc.Deductions AS ValueBeforeVat, pc.VatAmount,
                   ISNULL(x.Subtotal, 0) AS InvoicedSubtotal, ISNULL(x.Vat, 0) AS InvoicedVat
            FROM acp.PaymentClaim pc {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} JOIN ctr.Contract c ON c.Id = pc.ContractId
            OUTER APPLY (SELECT SUM(i.SubtotalAmount) AS Subtotal, SUM(i.VatAmount) AS Vat FROM fin.ApInvoice i
                         WHERE i.PaymentClaimId = pc.Id AND i.IsDeleted = 0 AND i.Status <> N'CANCELLED'
                           AND (@excludeInvoiceId IS NULL OR i.Id <> @excludeInvoiceId)) x
            WHERE pc.TenantId = @tenantId AND pc.Id = @claimId AND pc.IsDeleted = 0
            """, new { tenantId, claimId, excludeInvoiceId });

    public async Task<IReadOnlyList<string>> CostContractsOfPartnerAsync(long tenantId, long companyId, long projectId, long partnerId) =>
        (await QueryAsync<string>("""
            SELECT ContractNo FROM ctr.Contract
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND ProjectId = @projectId AND PartnerId = @partnerId AND Direction = N'COST'
              AND IsFramework = 0 AND IsDeleted = 0 AND Status NOT IN (N'DRAFT', N'PENDING_APPROVAL', N'CANCELLED')
            ORDER BY ContractNo
            """, new { tenantId, companyId, projectId, partnerId })).ToList();

    public Task SetApInvoiceStatusAsync(long id, string status, long userId) =>
        ExecAsync("UPDATE fin.ApInvoice SET Status = @status, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id", new { id, status, userId });

    public Task<PoInvoiceRef?> PoForInvoiceAsync(long tenantId, long poId, long? excludeInvoiceId, bool forUpdate = false) =>
        FirstAsync<PoInvoiceRef?>($"""
            SELECT po.Id, po.CompanyId, po.PoNo, po.ProjectId, po.SupplierPartnerId AS PartnerId, po.Status, po.SubtotalAmount,
                   ISNULL((SELECT SUM(i.SubtotalAmount) FROM fin.ApInvoice i WHERE i.PoId = po.Id AND i.IsDeleted = 0 AND i.Status = N'POSTED'
                           AND (@excludeInvoiceId IS NULL OR i.Id <> @excludeInvoiceId)), 0) AS InvoicedSubtotal,
                   ISNULL((SELECT SUM(dl.DiscountAmount) FROM inv.ReceiptDiscrepancyLine dl JOIN inv.ReceiptDiscrepancy d ON d.Id = dl.DiscrepancyId
                           WHERE d.PoId = po.Id AND d.IsDeleted = 0 AND d.Status = N'RESOLVED'), 0) AS DiscountAmount
            FROM pur.PurchaseOrder po {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE po.TenantId = @tenantId AND po.Id = @poId AND po.IsDeleted = 0
            """, new { tenantId, poId, excludeInvoiceId });

    public Task<long?> PayableIdOfInvoiceAsync(long invoiceId) =>
        FirstAsync<long?>("SELECT Id FROM fin.Payable WHERE ApInvoiceId = @invoiceId AND IsDeleted = 0", new { invoiceId });

    public Task<StockReceiptForInvoice?> StockReceiptForInvoiceAsync(long tenantId, long stockDocumentId, long? excludeInvoiceId, bool forUpdate = false) =>
        FirstAsync<StockReceiptForInvoice?>($"""
            SELECT d.Id, d.CompanyId, d.DocNo, d.DocType, d.PoId, d.Status, w.ProjectId AS WarehouseProjectId, d.ProjectId,
                   ISNULL((SELECT SUM(sl.ValueIn) FROM inv.StockLedger sl JOIN inv.StockDocumentLine l ON l.Id = sl.DocumentLineId WHERE l.DocumentId = d.Id), 0) AS Value,
                   (SELECT TOP 1 ISNULL(i.InvoiceSeries + N'/', N'') + i.InvoiceNo FROM fin.ApInvoice i
                    WHERE i.StockDocumentId = d.Id AND i.IsDeleted = 0 AND i.Status <> N'CANCELLED' AND (@excludeInvoiceId IS NULL OR i.Id <> @excludeInvoiceId)
                    ORDER BY i.Id) AS LinkedInvoiceNo
            FROM inv.StockDocument d {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} JOIN inv.Warehouse w ON w.Id = d.WarehouseId
            WHERE d.TenantId = @tenantId AND d.Id = @stockDocumentId AND d.IsDeleted = 0
            """, new { tenantId, stockDocumentId, excludeInvoiceId });

    public async Task<IReadOnlyList<string>> UnbilledManualReceiptsAsync(long tenantId, long companyId, long projectId) =>
        (await QueryAsync<string>("""
            SELECT d.DocNo FROM inv.StockDocument d JOIN inv.Warehouse w ON w.Id = d.WarehouseId
            WHERE d.TenantId = @tenantId AND d.CompanyId = @companyId AND w.ProjectId = @projectId AND d.DocType = N'RECEIPT' AND d.PoId IS NULL
              AND d.Status = N'POSTED' AND d.IsDeleted = 0
              AND NOT EXISTS (SELECT 1 FROM fin.ApInvoice i WHERE i.StockDocumentId = d.Id AND i.IsDeleted = 0 AND i.Status <> N'CANCELLED')
            ORDER BY d.DocDate, d.Id
            """, new { tenantId, companyId, projectId })).ToList();

    // ------------------------------------------------------------ bank
    /// <summary>Balance of bank / cash account <c>b</c> (opening + posted transactions). Đợt 7: the group summary reads cash with the same expression.</summary>
    internal const string Balance = """
        (b.OpeningBalance + ISNULL((SELECT SUM(CASE t.Direction WHEN N'IN' THEN t.Amount ELSE -t.Amount END) FROM pay.BankTransaction t
                                    WHERE t.BankAccountId = b.Id AND t.Status = N'POSTED' AND t.IsDeleted = 0), 0))
        """;
    private const string PendingOut = """
        ISNULL((SELECT SUM(o.Amount) FROM pay.PaymentOrder o WHERE o.BankAccountId = b.Id AND o.IsDeleted = 0 AND o.Status IN (N'CREATED', N'SENT_TO_BANK')), 0)
        """;

    private static string AccountSelect => $"""
        SELECT b.Id, b.AccountCode, b.BankName, b.BankBranch, b.AccountNo, b.AccountName, cu.CurrencyCode, b.OpeningBalance, b.OpeningDate, b.MinimumBalance,
               {Balance} AS Balance, {PendingOut} AS PendingOut, {Balance} - b.MinimumBalance - {PendingOut} AS Available, b.Status,
               {RowVersionB64("b.RowVersion")} AS RowVersion,
               (SELECT COUNT(*) FROM pay.BankTransaction t WHERE t.BankAccountId = b.Id AND t.IsDeleted = 0) AS Transactions, b.AccountType
        FROM pay.BankAccount b JOIN core.Currency cu ON cu.Id = b.CurrencyId
        """;

    public async Task<IReadOnlyList<BankAccountDto>> ListBankAccountsAsync(long tenantId, long companyId, bool activeOnly) =>
        (await QueryAsync<BankAccountDto>($"""
            {AccountSelect} WHERE b.TenantId = @tenantId AND b.CompanyId = @companyId AND b.IsDeleted = 0 AND (@activeOnly = 0 OR b.Status = N'ACTIVE')
            ORDER BY b.Status, b.AccountCode
            """, new { tenantId, companyId, activeOnly })).ToList();

    public Task<BankAccountDto?> GetBankAccountAsync(long tenantId, long id) =>
        FirstAsync<BankAccountDto?>($"{AccountSelect} WHERE b.TenantId = @tenantId AND b.Id = @id AND b.IsDeleted = 0", new { tenantId, id });

    public Task<BankAccountRow?> BankAccountAsync(long tenantId, long id, bool forUpdate = false) =>
        FirstAsync<BankAccountRow?>($"""
            SELECT b.Id, b.CompanyId, b.AccountCode, cu.CurrencyCode, b.OpeningDate, b.MinimumBalance, b.Status, {Balance} AS Balance, {PendingOut} AS PendingOut,
                   (SELECT COUNT(*) FROM pay.BankTransaction t WHERE t.BankAccountId = b.Id AND t.IsDeleted = 0) AS Transactions, b.AccountType, b.AccountNo
            FROM pay.BankAccount b {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} JOIN core.Currency cu ON cu.Id = b.CurrencyId
            WHERE b.TenantId = @tenantId AND b.Id = @id AND b.IsDeleted = 0
            """, new { tenantId, id });

    public async Task<bool> BankAccountCodeExistsAsync(long companyId, string code, long? excludeId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM pay.BankAccount WHERE CompanyId = @companyId AND AccountCode = @code AND IsDeleted = 0 AND (@excludeId IS NULL OR Id <> @excludeId)",
            new { companyId, code, excludeId }) > 0;

    public async Task<bool> BankAccountNoExistsAsync(long companyId, string bankName, string accountNo, long? excludeId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM pay.BankAccount WHERE CompanyId = @companyId AND BankName = @bankName AND AccountNo = @accountNo AND IsDeleted = 0
              AND (@excludeId IS NULL OR Id <> @excludeId)
            """, new { companyId, bankName, accountNo, excludeId }) > 0;

    public Task<long> InsertBankAccountAsync(long tenantId, long companyId, BankAccountInput i, long currencyId, long userId) =>
        ScalarAsync<long>("""
            INSERT pay.BankAccount(TenantId, CompanyId, AccountCode, BankName, BankBranch, AccountNo, AccountName, CurrencyId, OpeningBalance, OpeningDate,
                                   MinimumBalance, Status, CreatedBy, AccountType)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @AccountCode, @BankName, @BankBranch, @AccountNo, @AccountName, @currencyId, @OpeningBalance, @OpeningDate,
                    @MinimumBalance, N'ACTIVE', @userId, @AccountType)
            """, new { tenantId, companyId, i.AccountCode, i.BankName, i.BankBranch, i.AccountNo, i.AccountName, currencyId, i.OpeningBalance, i.OpeningDate,
                i.MinimumBalance, userId, AccountType = i.AccountType ?? "BANK" });

    public async Task<bool> UpdateBankAccountAsync(long id, BankAccountInput i, long currencyId, bool balanceLocked, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE pay.BankAccount SET AccountCode = @AccountCode, BankName = @BankName, BankBranch = @BankBranch, AccountNo = @AccountNo, AccountName = @AccountName,
                   MinimumBalance = @MinimumBalance,
                   CurrencyId = CASE WHEN @balanceLocked = 1 THEN CurrencyId ELSE @currencyId END,
                   OpeningBalance = CASE WHEN @balanceLocked = 1 THEN OpeningBalance ELSE @OpeningBalance END,
                   OpeningDate = CASE WHEN @balanceLocked = 1 THEN OpeningDate ELSE @OpeningDate END,
                   AccountType = CASE WHEN @balanceLocked = 1 THEN AccountType ELSE @AccountType END,
                   UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion AND IsDeleted = 0
            """, new { id, i.AccountCode, i.BankName, i.BankBranch, i.AccountNo, i.AccountName, i.MinimumBalance, currencyId, balanceLocked, i.OpeningBalance,
                i.OpeningDate, rowVersion, userId, AccountType = i.AccountType ?? "BANK" }) == 1;

    public Task SetBankAccountStatusAsync(long id, string status, long userId) =>
        ExecAsync("UPDATE pay.BankAccount SET Status = @status, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id", new { id, status, userId });

    public async Task<PagedResult<BankTxnDto>> ListTransactionsAsync(long tenantId, long accountId, BankTxnQuery q)
    {
        const string where = """
            t.TenantId = @tenantId AND t.BankAccountId = @accountId AND t.IsDeleted = 0
            AND (@from IS NULL OR t.TxnDate >= @from) AND (@to IS NULL OR t.TxnDate <= @to) AND (@direction IS NULL OR t.Direction = @direction)
            AND (@status IS NULL OR t.Status = @status)
            AND (@search IS NULL OR t.Description LIKE @search OR t.Reference LIKE @search OR t.CounterpartyName LIKE @search)
            """;
        var p = new { tenantId, accountId, from = q.From, to = q.To, direction = q.Direction, status = q.Status, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM pay.BankTransaction t WHERE {where}", p);
        var items = await QueryAsync<BankTxnDto>($"""
            SELECT t.Id, t.TxnDate, t.Direction, t.Amount, t.Description, t.CounterpartyName, t.Reference, t.Source, t.PaymentVoucherId, v.VoucherNo,
                   t.ReceivableId, r.ReceivableNo, t.Status, t.CreatedAt, u.FullName AS CreatedByName, t.ReceiptVoucherId, rv.VoucherNo AS ReceiptVoucherNo,
                   rf.VoucherId AS RefundVoucherId, frv.VoucherNo AS RefundVoucherNo, t.CashVoucherId, cv.VoucherNo AS CashVoucherNo
            FROM pay.BankTransaction t LEFT JOIN pay.CashVoucher cv ON cv.Id = t.CashVoucherId LEFT JOIN pay.PaymentVoucher v ON v.Id = t.PaymentVoucherId LEFT JOIN fin.Receivable r ON r.Id = t.ReceivableId
            LEFT JOIN pay.ReceiptVoucher rv ON rv.Id = t.ReceiptVoucherId
            LEFT JOIN pay.ReceiptRefund rf ON rf.BankTransactionId = t.Id LEFT JOIN pay.ReceiptVoucher frv ON frv.Id = rf.VoucherId
            LEFT JOIN core.AppUser u ON u.Id = t.CreatedBy
            WHERE {where} ORDER BY t.TxnDate DESC, t.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<BankTxnDto>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<BankTxnRow?> TransactionAsync(long tenantId, long id, bool forUpdate = false) =>
        FirstAsync<BankTxnRow?>($"""
            SELECT t.Id, t.CompanyId, t.BankAccountId, t.TxnDate, t.Direction, t.Amount, t.Source, t.PaymentVoucherId, t.ReceivableId, t.Status,
                   t.ReceiptVoucherId,
                   CAST(CASE WHEN EXISTS (SELECT 1 FROM pay.ReceiptRefund rf WHERE rf.BankTransactionId = t.Id) THEN 1 ELSE 0 END AS bit) AS IsRefund,
                   t.CashVoucherId
            FROM pay.BankTransaction t {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE t.TenantId = @tenantId AND t.Id = @id AND t.IsDeleted = 0
            """, new { tenantId, id });

    public async Task<bool> ExternalRefExistsAsync(long accountId, string externalRef) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM pay.BankTransaction WHERE BankAccountId = @accountId AND ExternalRef = @externalRef AND IsDeleted = 0",
            new { accountId, externalRef }) > 0;

    public Task<long> InsertTransactionAsync(long tenantId, long companyId, BankTxnNew t, long userId) =>
        ScalarAsync<long>("""
            INSERT pay.BankTransaction(TenantId, CompanyId, BankAccountId, TxnDate, Direction, Amount, Description, CounterpartyName, Reference, ExternalRef,
                                       Source, PaymentVoucherId, ReceivableId, ReceiptVoucherId, CashVoucherId, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @BankAccountId, @TxnDate, @Direction, @Amount, @Description, @CounterpartyName, @Reference, @ExternalRef, @Source,
                    @PaymentVoucherId, @ReceivableId, @ReceiptVoucherId, @CashVoucherId, N'POSTED', @userId)
            """, new { tenantId, companyId, t.BankAccountId, t.TxnDate, t.Direction, t.Amount, t.Description, t.CounterpartyName, t.Reference, t.ExternalRef,
                t.Source, t.PaymentVoucherId, t.ReceivableId, t.ReceiptVoucherId, t.CashVoucherId, userId });

    /// <summary>Voids the transaction; a bank statement line matched to it becomes unmatched again (the money on the statement still needs a document).</summary>
    public Task VoidTransactionAsync(long id, long userId) =>
        ExecAsync("""
            UPDATE pay.BankTransaction SET Status = N'VOID', IsReconciled = 0, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id;
            UPDATE pay.BankStatementLine SET Status = N'UNMATCHED', BankTransactionId = NULL, MatchMethod = NULL, ResolvedAt = NULL, ResolvedBy = NULL
            WHERE BankTransactionId = @id;
            """, new { id, userId });

    public Task<decimal> AvailableCashAsync(long tenantId, long companyId, string currencyCode) =>
        ScalarAsync<decimal>($"""
            SELECT ISNULL(SUM(x.Available), 0)
            FROM (SELECT {Balance} - b.MinimumBalance - {PendingOut} AS Available
                  FROM pay.BankAccount b JOIN core.Currency cu ON cu.Id = b.CurrencyId
                  WHERE b.TenantId = @tenantId AND b.CompanyId = @companyId AND b.IsDeleted = 0 AND b.Status = N'ACTIVE' AND cu.CurrencyCode = @currencyCode) x
            """, new { tenantId, companyId, currencyCode });
}

public sealed class PaymentRepository(IDbSession db) : RepositoryBase(db), IPaymentRepository
{
    private const string PaidOfPlan = """
        ISNULL((SELECT SUM(o.Amount) FROM pay.PaymentOrder o JOIN pay.PaymentPlanLine l ON l.Id = o.PlanLineId WHERE l.PlanId = pl.Id AND o.Status = N'CONFIRMED'
                AND o.IsDeleted = 0), 0)
        """;

    public async Task<PagedResult<PlanListItem>> ListPlansAsync(long tenantId, long companyId, ListQuery q)
    {
        const string where = """
            pl.TenantId = @tenantId AND pl.CompanyId = @companyId AND pl.IsDeleted = 0 AND (@status IS NULL OR pl.Status = @status)
            AND (@search IS NULL OR pl.PlanNo LIKE @search OR pl.Note LIKE @search)
            """;
        var p = new { tenantId, companyId, status = q.Status, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM pay.PaymentPlan pl WHERE {where}", p);
        var items = await QueryAsync<PlanListItem>($"""
            SELECT pl.Id, pl.PlanNo, CAST(pl.WeekYear AS int) AS WeekYear, CAST(pl.WeekNo AS int) AS WeekNo, pl.WeekStart, pl.WeekEnd, pl.TotalProposed,
                   pl.TotalApproved, {PaidOfPlan} AS PaidAmount,
                   (SELECT COUNT(*) FROM pay.PaymentPlanLine l WHERE l.PlanId = pl.Id) AS LineCount, pl.Status, pl.CreatedAt, u.FullName AS CreatedByName
            FROM pay.PaymentPlan pl LEFT JOIN core.AppUser u ON u.Id = pl.CreatedBy
            WHERE {where} ORDER BY pl.WeekStart DESC, pl.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<PlanListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<PlanRow?> PlanAsync(long tenantId, long id, bool forUpdate = false) =>
        FirstAsync<PlanRow?>($"""
            SELECT pl.Id, pl.CompanyId, pl.PlanNo, CAST(pl.WeekYear AS int) AS WeekYear, CAST(pl.WeekNo AS int) AS WeekNo, pl.WeekStart, pl.WeekEnd,
                   pl.TotalProposed, pl.TotalApproved, pl.Status, pl.CreatedBy
            FROM pay.PaymentPlan pl {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE pl.TenantId = @tenantId AND pl.Id = @id AND pl.IsDeleted = 0
            """, new { tenantId, id });

    private sealed record PlanHead(long Id, string PlanNo, int WeekYear, int WeekNo, DateOnly WeekStart, DateOnly WeekEnd, decimal TotalProposed,
        decimal TotalApproved, string? Note, long? WorkflowInstanceId, DateTime? ApprovedAt, string Status, string RowVersion, DateTime CreatedAt, long? CreatedBy,
        string? CreatedByName);

    public async Task<PlanDetail?> GetPlanAsync(long tenantId, long id, decimal availableCash, decimal committedElsewhere, string currencyCode)
    {
        using var g = await MultiAsync($"""
            SELECT pl.Id, pl.PlanNo, CAST(pl.WeekYear AS int) AS WeekYear, CAST(pl.WeekNo AS int) AS WeekNo, pl.WeekStart, pl.WeekEnd, pl.TotalProposed,
                   pl.TotalApproved, pl.Note, pl.WorkflowInstanceId, pl.ApprovedAt, pl.Status, {RowVersionB64("pl.RowVersion")} AS RowVersion, pl.CreatedAt,
                   pl.CreatedBy, u.FullName AS CreatedByName
            FROM pay.PaymentPlan pl LEFT JOIN core.AppUser u ON u.Id = pl.CreatedBy WHERE pl.TenantId = @tenantId AND pl.Id = @id AND pl.IsDeleted = 0;

            SELECT l.Id, l.[LineNo], l.PayableId, py.PayableNo, l.PartnerId, pt.PartnerName, l.ProjectId, p.ProjectCode, c.ContractNo, l.Description,
                   l.OpenAmountSnapshot, l.ProposedAmount, l.ApprovedAmount, l.DueDate, l.Priority, l.SourceBankAccountId, b.AccountCode AS SourceBankCode, l.Status,
                   o.Id AS OrderId, o.OrderNo, o.Status AS OrderStatus,
                   ISNULL((SELECT SUM(x.Amount) FROM pay.PaymentOrder x WHERE x.PlanLineId = l.Id AND x.Status = N'CONFIRMED' AND x.IsDeleted = 0), 0) AS PaidAmount
            FROM pay.PaymentPlanLine l JOIN fin.Payable py ON py.Id = l.PayableId JOIN core.Partner pt ON pt.Id = l.PartnerId
            LEFT JOIN prj.Project p ON p.Id = l.ProjectId LEFT JOIN ctr.Contract c ON c.Id = l.ContractId LEFT JOIN pay.BankAccount b ON b.Id = l.SourceBankAccountId
            OUTER APPLY (SELECT TOP 1 x.Id, x.OrderNo, x.Status FROM pay.PaymentOrder x WHERE x.PlanLineId = l.Id AND x.IsDeleted = 0 ORDER BY x.Id DESC) o
            WHERE l.PlanId = @id
            ORDER BY CASE l.Priority WHEN N'CRITICAL' THEN 0 WHEN N'HIGH' THEN 1 WHEN N'NORMAL' THEN 2 ELSE 3 END, l.DueDate, l.[LineNo];
            """, new { tenantId, id });
        var h = await g.ReadFirstOrDefaultAsync<PlanHead>();
        if (h is null) return null;
        var lines = (await g.ReadAsync<PlanLineDto>()).ToList();
        return new PlanDetail(h.Id, h.PlanNo, h.WeekYear, h.WeekNo, h.WeekStart, h.WeekEnd, h.TotalProposed, h.TotalApproved, h.Note, h.WorkflowInstanceId,
            h.ApprovedAt, h.Status, h.RowVersion, h.CreatedAt, h.CreatedBy, h.CreatedByName, currencyCode, availableCash, committedElsewhere, lines);
    }

    public async Task<bool> WeekTakenAsync(long companyId, int year, int week) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM pay.PaymentPlan WITH (UPDLOCK, HOLDLOCK)
            WHERE CompanyId = @companyId AND WeekYear = @year AND WeekNo = @week AND IsDeleted = 0 AND Status <> N'CANCELLED'
            """, new { companyId, year, week }) > 0;

    public Task<long> InsertPlanAsync(long tenantId, long companyId, string no, int year, int week, DateOnly start, DateOnly end, string? note, long userId) =>
        ScalarAsync<long>("""
            INSERT pay.PaymentPlan(TenantId, CompanyId, PlanNo, WeekYear, WeekNo, WeekStart, WeekEnd, Note, Status, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @companyId, @no, @year, @week, @start, @end, @note, N'DRAFT', @userId)
            """, new { tenantId, companyId, no, year, week, start, end, note, userId });

    public Task UpdatePlanNoteAsync(long id, string? note, long userId) =>
        ExecAsync("UPDATE pay.PaymentPlan SET Note = @note, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id", new { id, note, userId });

    private const string LineSelect = """
        SELECT l.Id, l.PlanId, l.[LineNo], l.PayableId, l.PartnerId, l.ProjectId, l.ProposedAmount, l.ApprovedAmount, l.Priority, l.SourceBankAccountId, l.Status
        """;

    public async Task<IReadOnlyList<PlanLineRow>> PlanLinesAsync(long planId, bool forUpdate = false) =>
        (await QueryAsync<PlanLineRow>($"""
            {LineSelect} FROM pay.PaymentPlanLine l {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE l.PlanId = @planId ORDER BY l.[LineNo]
            """, new { planId })).ToList();

    public Task<PlanLineRow?> PlanLineAsync(long lineId, bool forUpdate = false) =>
        FirstAsync<PlanLineRow?>($"{LineSelect} FROM pay.PaymentPlanLine l {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE l.Id = @lineId", new { lineId });

    public Task<long> InsertPlanLineAsync(long tenantId, long planId, PayableRow p, decimal amount, string priority, long? bankAccountId, string description, long userId) =>
        ScalarAsync<long>("""
            INSERT pay.PaymentPlanLine(TenantId, PlanId, [LineNo], PayableId, PartnerId, ProjectId, ContractId, Description, OpenAmountSnapshot, ProposedAmount,
                                       DueDate, Priority, SourceBankAccountId, ProposedBy, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @planId, (SELECT ISNULL(MAX([LineNo]), 0) + 1 FROM pay.PaymentPlanLine WHERE PlanId = @planId), @Id, @PartnerId, @ProjectId,
                    @ContractId, @description, @open, @amount, @DueDate, @priority, @bankAccountId, @userId, N'PROPOSED', @userId)
            """, new { tenantId, planId, p.Id, p.PartnerId, p.ProjectId, p.ContractId, description, open = p.Amount - p.PaidAmount, amount, p.DueDate, priority,
                bankAccountId, userId });

    public Task UpdatePlanLineAsync(long lineId, decimal amount, string priority, long? bankAccountId, long userId) =>
        ExecAsync("""
            UPDATE pay.PaymentPlanLine SET ProposedAmount = @amount, Priority = @priority, SourceBankAccountId = @bankAccountId, UpdatedAt = sysutcdatetime(),
                   UpdatedBy = @userId WHERE Id = @lineId
            """, new { lineId, amount, priority, bankAccountId, userId });

    public Task DeletePlanLineAsync(long lineId) => ExecAsync("DELETE pay.PaymentPlanLine WHERE Id = @lineId AND Status = N'PROPOSED'", new { lineId });

    public Task SetLineApprovedAmountAsync(long lineId, decimal? amount, long userId) =>
        ExecAsync("UPDATE pay.PaymentPlanLine SET ApprovedAmount = @amount, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @lineId",
            new { lineId, amount, userId });

    public Task SetLineStatusAsync(long lineId, string status, long userId) =>
        ExecAsync("UPDATE pay.PaymentPlanLine SET Status = @status, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @lineId",
            new { lineId, status, userId });

    public Task RecalcPlanAsync(long planId, long userId) =>
        ExecAsync("""
            UPDATE pay.PaymentPlan SET
                TotalProposed = ISNULL((SELECT SUM(ProposedAmount) FROM pay.PaymentPlanLine WHERE PlanId = @planId AND Status NOT IN (N'CANCELLED')), 0),
                TotalApproved = ISNULL((SELECT SUM(ISNULL(ApprovedAmount, 0)) FROM pay.PaymentPlanLine WHERE PlanId = @planId AND Status NOT IN (N'CANCELLED', N'REJECTED')), 0),
                UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @planId
            """, new { planId, userId });

    public Task SetPlanStatusAsync(long id, string status, long userId) =>
        ExecAsync("""
            UPDATE pay.PaymentPlan SET Status = @status, ApprovedAt = CASE WHEN @status = N'APPROVED' THEN sysutcdatetime() ELSE ApprovedAt END,
                   UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id
            """, new { id, status, userId });

    public Task SetPlanWorkflowAsync(long id, long instanceId, long userId) =>
        ExecAsync("""
            UPDATE pay.PaymentPlan SET WorkflowInstanceId = @instanceId, Status = N'PENDING_APPROVAL', UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id
            """, new { id, instanceId, userId });

    public Task<decimal> ApprovedUnorderedAsync(long companyId, long? excludePlanId) =>
        ScalarAsync<decimal>("""
            SELECT ISNULL(SUM(l.ApprovedAmount), 0) FROM pay.PaymentPlanLine l JOIN pay.PaymentPlan pl ON pl.Id = l.PlanId
            WHERE pl.CompanyId = @companyId AND pl.IsDeleted = 0 AND pl.Status IN (N'APPROVED', N'EXECUTING') AND l.Status = N'APPROVED'
              AND (@excludePlanId IS NULL OR pl.Id <> @excludePlanId)
              AND NOT EXISTS (SELECT 1 FROM pay.PaymentOrder o WHERE o.PlanLineId = l.Id AND o.IsDeleted = 0 AND o.Status IN (N'CREATED', N'SENT_TO_BANK', N'CONFIRMED'))
            """, new { companyId, excludePlanId });

    public Task<string> BaseCurrencyAsync(long companyId) =>
        ScalarAsync<string>("SELECT cu.CurrencyCode FROM core.Company c JOIN core.Currency cu ON cu.Id = c.BaseCurrencyId WHERE c.Id = @companyId", new { companyId });

    // ------------------------------------------------------------ orders
    private const string OrderFrom = """
        FROM pay.PaymentOrder o JOIN pay.PaymentPlanLine l ON l.Id = o.PlanLineId JOIN pay.PaymentPlan pl ON pl.Id = l.PlanId
        JOIN fin.Payable py ON py.Id = o.PayableId JOIN core.Partner pt ON pt.Id = o.PartnerId JOIN pay.BankAccount b ON b.Id = o.BankAccountId
        LEFT JOIN core.PartnerBankAccount pb ON pb.Id = o.PartnerBankAccountId LEFT JOIN prj.Project p ON p.Id = py.ProjectId
        LEFT JOIN core.AppUser cu ON cu.Id = o.ConfirmedBy LEFT JOIN core.AppUser cr ON cr.Id = o.CreatedBy
        LEFT JOIN pay.PaymentVoucher v ON v.PaymentOrderId = o.Id AND v.IsDeleted = 0 AND v.Status <> N'CANCELLED'
        """;

    private const string OrderSelect = """
        SELECT o.Id, o.OrderNo, pl.Id AS PlanId, pl.PlanNo, o.PlanLineId, o.PayableId, py.PayableNo, o.PartnerId, pt.PartnerName,
               CASE WHEN pb.Id IS NULL THEN NULL ELSE pb.BankName + N' – ' + pb.AccountNo + N' – ' + pb.AccountName END AS PartnerBankAccount,
               o.BankAccountId, b.AccountCode AS BankAccountCode, b.BankName, o.Amount, o.BankReference, o.SentAt, o.ConfirmedAt, cu.FullName AS ConfirmedByName,
               o.FailureReason, v.VoucherNo, v.VoucherDate, p.ProjectCode, l.Description, o.Status, o.CreatedAt, o.CreatedBy, cr.FullName AS CreatedByName
        """;

    public async Task<PagedResult<PaymentOrderDto>> ListOrdersAsync(long tenantId, long companyId, PaymentOrderQuery q)
    {
        const string where = """
            o.TenantId = @tenantId AND o.CompanyId = @companyId AND o.IsDeleted = 0 AND (@status IS NULL OR o.Status = @status)
            AND (@planId IS NULL OR pl.Id = @planId) AND (@bankAccountId IS NULL OR o.BankAccountId = @bankAccountId)
            AND (@search IS NULL OR o.OrderNo LIKE @search OR pt.PartnerName LIKE @search OR py.PayableNo LIKE @search OR o.BankReference LIKE @search)
            """;
        var p = new { tenantId, companyId, status = q.Status, planId = q.PlanId, bankAccountId = q.BankAccountId, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {OrderFrom} WHERE {where}", p);
        var items = await QueryAsync<PaymentOrderDto>($"""
            {OrderSelect} {OrderFrom} WHERE {where} ORDER BY o.CreatedAt DESC, o.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<PaymentOrderDto>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<PaymentOrderDto?> GetOrderAsync(long tenantId, long id) =>
        FirstAsync<PaymentOrderDto?>($"{OrderSelect} {OrderFrom} WHERE o.TenantId = @tenantId AND o.Id = @id AND o.IsDeleted = 0", new { tenantId, id });

    private const string OrderRowSelect = """
        SELECT o.Id, o.CompanyId, o.OrderNo, o.PlanLineId, o.PayableId, o.PartnerId, o.BankAccountId, o.Amount, o.Status, o.CreatedBy
        """;

    public Task<OrderRow?> OrderAsync(long tenantId, long id, bool forUpdate = false) =>
        FirstAsync<OrderRow?>($"""
            {OrderRowSelect} FROM pay.PaymentOrder o {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE o.TenantId = @tenantId AND o.Id = @id AND o.IsDeleted = 0
            """, new { tenantId, id });

    public Task<OrderRow?> LiveOrderOfLineAsync(long lineId) =>
        FirstAsync<OrderRow?>($"""
            {OrderRowSelect} FROM pay.PaymentOrder o WITH (UPDLOCK, HOLDLOCK)
            WHERE o.PlanLineId = @lineId AND o.IsDeleted = 0 AND o.Status IN (N'CREATED', N'SENT_TO_BANK', N'CONFIRMED')
            """, new { lineId });

    public Task<long?> PartnerDefaultBankAccountAsync(long partnerId) =>
        FirstAsync<long?>("""
            SELECT TOP 1 Id FROM core.PartnerBankAccount WHERE PartnerId = @partnerId AND IsActive = 1 ORDER BY IsDefault DESC, Id
            """, new { partnerId });

    public Task<long> InsertOrderAsync(long tenantId, long companyId, string no, PlanLineRow line, long? partnerBankAccountId, long bankAccountId, decimal amount,
        long userId) =>
        ScalarAsync<long>("""
            INSERT pay.PaymentOrder(TenantId, CompanyId, OrderNo, PlanLineId, PayableId, PartnerId, PartnerBankAccountId, BankAccountId, Amount, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @no, @Id, @PayableId, @PartnerId, @partnerBankAccountId, @bankAccountId, @amount, N'CREATED', @userId)
            """, new { tenantId, companyId, no, line.Id, line.PayableId, line.PartnerId, partnerBankAccountId, bankAccountId, amount, userId });

    public Task SetOrderSentAsync(long id, long userId) =>
        ExecAsync("""
            UPDATE pay.PaymentOrder SET Status = N'SENT_TO_BANK', SentAt = sysutcdatetime(), UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id
            """, new { id, userId });

    public Task SetOrderConfirmedAsync(long id, string bankReference, long userId) =>
        ExecAsync("""
            UPDATE pay.PaymentOrder SET Status = N'CONFIRMED', BankReference = @bankReference, ConfirmedAt = sysutcdatetime(), ConfirmedBy = @userId,
                   UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id
            """, new { id, bankReference, userId });

    public Task SetOrderEndedAsync(long id, string status, string? reason, long userId) =>
        ExecAsync("""
            UPDATE pay.PaymentOrder SET Status = @status, FailureReason = @reason, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id
            """, new { id, status, reason, userId });

    public Task<long> InsertVoucherAsync(long tenantId, long companyId, string no, long orderId, DateOnly date, decimal amount, string description, long userId) =>
        ScalarAsync<long>("""
            INSERT pay.PaymentVoucher(TenantId, CompanyId, VoucherNo, PaymentOrderId, VoucherDate, Amount, FiscalPeriodId, Description, PostedAt, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @no, @orderId, @date, @amount,
                    (SELECT TOP 1 fp.Id FROM core.FiscalPeriod fp WHERE fp.CompanyId = @companyId AND fp.IsDeleted = 0 AND @date BETWEEN fp.StartDate AND fp.EndDate),
                    @description, sysutcdatetime(), N'POSTED', @userId)
            """, new { tenantId, companyId, no, orderId, date, amount, description, userId });
}

public sealed class BudgetRepository(IDbSession db) : RepositoryBase(db), IBudgetRepository
{
    public async Task<IReadOnlyList<BudgetListItem>> ListAsync(long tenantId, long projectId) =>
        (await QueryAsync<BudgetListItem>("""
            SELECT b.Id, b.BudgetNo, b.VersionNo, b.BudgetType, b.TotalAmount, b.IsCurrent, b.Status, b.ApprovedAt, b.CreatedAt, u.FullName AS CreatedByName
            FROM fin.Budget b LEFT JOIN core.AppUser u ON u.Id = b.CreatedBy
            WHERE b.TenantId = @tenantId AND b.ProjectId = @projectId AND b.IsDeleted = 0 ORDER BY b.VersionNo DESC
            """, new { tenantId, projectId })).ToList();

    public Task<BudgetRow?> RowAsync(long tenantId, long id, bool forUpdate = false) =>
        FirstAsync<BudgetRow?>($"""
            SELECT b.Id, b.TenantId, b.CompanyId, b.ProjectId, b.BudgetNo, b.VersionNo, b.TotalAmount, b.IsCurrent, b.Status, b.CreatedBy
            FROM fin.Budget b {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE b.TenantId = @tenantId AND b.Id = @id AND b.IsDeleted = 0
            """, new { tenantId, id });

    private sealed record Head(long Id, long ProjectId, string ProjectCode, string ProjectName, string BudgetNo, int VersionNo, string BudgetType,
        decimal TotalAmount, bool IsCurrent, long? WorkflowInstanceId, DateTime? ApprovedAt, string Status, string RowVersion, DateTime CreatedAt, long? CreatedBy,
        long? EstimateId, string? EstimateNo, int? EstimateVersionNo, string? EstimateStatus, int? EstimateNewestVersionNo);
    private sealed record LineRow(long Id, long CostCodeId, string CostCode, string CostName, long? WbsItemId, string? WbsCode, string? WbsName,
        string? Description, decimal Amount);
    private sealed record PeriodRow2(long BudgetLineId, DateOnly PeriodMonth, decimal Amount);

    public async Task<BudgetDetail?> GetAsync(long tenantId, long id)
    {
        using var g = await MultiAsync($"""
            SELECT b.Id, b.ProjectId, p.ProjectCode, p.ProjectName, b.BudgetNo, b.VersionNo, b.BudgetType, b.TotalAmount, b.IsCurrent, b.WorkflowInstanceId,
                   b.ApprovedAt, b.Status, {RowVersionB64("b.RowVersion")} AS RowVersion, b.CreatedAt, b.CreatedBy, b.EstimateId, e.EstimateNo,
                   e.VersionNo AS EstimateVersionNo, e.Status AS EstimateStatus,
                   -- W2: newest approved version of the source estimate's scope (company, BOQ number, estimate type – as M-14 / EstimateRepository)
                   (SELECT MAX(o.VersionNo) FROM est.Estimate o JOIN est.Boq ob ON ob.Id = o.BoqId JOIN est.Boq eb ON eb.Id = e.BoqId
                    WHERE o.TenantId = e.TenantId AND o.CompanyId = e.CompanyId AND o.EstimateType = e.EstimateType AND ob.CompanyId = e.CompanyId
                      AND ob.BoqNo = eb.BoqNo AND o.Id <> e.Id AND o.Status = N'APPROVED' AND o.IsDeleted = 0) AS EstimateNewestVersionNo
            FROM fin.Budget b JOIN prj.Project p ON p.Id = b.ProjectId LEFT JOIN est.Estimate e ON e.Id = b.EstimateId
            WHERE b.TenantId = @tenantId AND b.Id = @id AND b.IsDeleted = 0;

            SELECT l.Id, l.CostCodeId, cc.CostCode, cc.CostName, l.WbsItemId, w.WbsCode, w.WbsName, l.Description, l.Amount
            FROM fin.BudgetLine l JOIN est.CostCode cc ON cc.Id = l.CostCodeId LEFT JOIN prj.WbsItem w ON w.Id = l.WbsItemId
            WHERE l.BudgetId = @id ORDER BY cc.CostCode, w.WbsCode;

            SELECT bp.BudgetLineId, bp.PeriodMonth, bp.Amount FROM fin.BudgetLinePeriod bp JOIN fin.BudgetLine l ON l.Id = bp.BudgetLineId
            WHERE l.BudgetId = @id ORDER BY bp.PeriodMonth;
            """, new { tenantId, id });
        var h = await g.ReadFirstOrDefaultAsync<Head>();
        if (h is null) return null;
        var rows = (await g.ReadAsync<LineRow>()).ToList();
        var periods = (await g.ReadAsync<PeriodRow2>()).ToLookup(p => p.BudgetLineId);
        var lines = rows.Select(r => new BudgetLineDto(r.Id, r.CostCodeId, r.CostCode, r.CostName, r.WbsItemId, r.WbsName, r.Description, r.Amount)
        {
            WbsCode = r.WbsCode,
            Periods = periods[r.Id].Select(p => new BudgetPeriodInput(p.PeriodMonth.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture), p.Amount)).ToList(),
        }).ToList();
        return new BudgetDetail(h.Id, h.ProjectId, h.ProjectCode, h.ProjectName, h.BudgetNo, h.VersionNo, h.BudgetType, h.TotalAmount, h.IsCurrent,
            h.WorkflowInstanceId, h.ApprovedAt, h.Status, h.RowVersion, h.CreatedAt, h.CreatedBy, lines, h.EstimateId, h.EstimateNo)
        {
            EstimateVersionNo = h.EstimateVersionNo,
            EstimateStatus = h.EstimateStatus,
            EstimateSuperseded = h.EstimateStatus == "SUPERSEDED" || h.EstimateNewestVersionNo > h.EstimateVersionNo,
            EstimateNewestVersionNo = h.EstimateNewestVersionNo > h.EstimateVersionNo ? h.EstimateNewestVersionNo : null,
        };
    }

    public Task<BudgetRow?> CurrentAsync(long projectId) =>
        FirstAsync<BudgetRow?>("""
            SELECT b.Id, b.TenantId, b.CompanyId, b.ProjectId, b.BudgetNo, b.VersionNo, b.TotalAmount, b.IsCurrent, b.Status, b.CreatedBy
            FROM fin.Budget b WHERE b.ProjectId = @projectId AND b.IsCurrent = 1 AND b.IsDeleted = 0
            """, new { projectId });

    public async Task<bool> HasOpenDraftAsync(long projectId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM fin.Budget WITH (UPDLOCK, HOLDLOCK) WHERE ProjectId = @projectId AND IsDeleted = 0 AND Status IN (N'DRAFT', N'PENDING_APPROVAL')
            """, new { projectId }) > 0;

    public Task<int> NextVersionAsync(long projectId) =>
        ScalarAsync<int>("SELECT ISNULL(MAX(VersionNo), 0) + 1 FROM fin.Budget WHERE ProjectId = @projectId AND IsDeleted = 0", new { projectId });

    public Task<long> InsertAsync(long tenantId, long companyId, long projectId, string no, int version, string type, long userId) =>
        ScalarAsync<long>("""
            INSERT fin.Budget(TenantId, CompanyId, ProjectId, BudgetNo, VersionNo, BudgetType, Status, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @companyId, @projectId, @no, @version, @type, N'DRAFT', @userId)
            """, new { tenantId, companyId, projectId, no, version, type, userId });

    public async Task<bool> TouchAsync(long id, byte[] rowVersion, long userId) =>
        await ExecAsync("UPDATE fin.Budget SET UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id AND RowVersion = @rowVersion AND Status = N'DRAFT'",
            new { id, rowVersion, userId }) == 1;

    public async Task ReplaceLinesAsync(long tenantId, long budgetId, IReadOnlyList<BudgetLineInput> lines, long userId)
    {
        await ExecAsync("""
            DELETE bp FROM fin.BudgetLinePeriod bp JOIN fin.BudgetLine l ON l.Id = bp.BudgetLineId WHERE l.BudgetId = @budgetId;
            DELETE fin.BudgetLine WHERE BudgetId = @budgetId;
            """, new { budgetId });
        foreach (var l in lines)
        {
            var lineId = await ScalarAsync<long>("""
                INSERT fin.BudgetLine(TenantId, BudgetId, CostCodeId, WbsItemId, Description, Amount, CreatedBy)
                OUTPUT inserted.Id VALUES (@tenantId, @budgetId, @CostCodeId, @WbsItemId, @Description, @Amount, @userId)
                """, new { tenantId, budgetId, l.CostCodeId, l.WbsItemId, l.Description, l.Amount, userId });
            foreach (var p in l.Periods ?? [])
                await ExecAsync("""
                    INSERT fin.BudgetLinePeriod(TenantId, BudgetLineId, PeriodMonth, Amount, CreatedBy) VALUES (@tenantId, @lineId, @month, @Amount, @userId)
                    """, new { tenantId, lineId, month = Conbase.Application.Finance.BudgetService.ParseMonth(p.Month)!.Value, p.Amount, userId });
        }
        await ExecAsync("UPDATE fin.Budget SET TotalAmount = ISNULL((SELECT SUM(Amount) FROM fin.BudgetLine WHERE BudgetId = @budgetId), 0) WHERE Id = @budgetId",
            new { budgetId });
    }

    private sealed record CopyLine(long Id, long CostCodeId, long? WbsItemId, string? Description, decimal Amount);

    public async Task<IReadOnlyList<BudgetLineInput>> LinesAsync(long budgetId)
    {
        using var g = await MultiAsync("""
            SELECT Id, CostCodeId, WbsItemId, Description, Amount FROM fin.BudgetLine WHERE BudgetId = @budgetId ORDER BY Id;
            SELECT bp.BudgetLineId, bp.PeriodMonth, bp.Amount FROM fin.BudgetLinePeriod bp JOIN fin.BudgetLine l ON l.Id = bp.BudgetLineId WHERE l.BudgetId = @budgetId;
            """, new { budgetId });
        var lines = (await g.ReadAsync<CopyLine>()).ToList();
        var periods = (await g.ReadAsync<PeriodRow2>()).ToLookup(p => p.BudgetLineId);
        return lines.Select(l => new BudgetLineInput(l.CostCodeId, l.WbsItemId, l.Description, l.Amount,
            periods[l.Id].OrderBy(p => p.PeriodMonth)
                .Select(p => new BudgetPeriodInput(p.PeriodMonth.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture), p.Amount)).ToList())).ToList();
    }

    public Task SetEstimateAsync(long budgetId, long? estimateId, long userId) =>
        ExecAsync("UPDATE fin.Budget SET EstimateId = @estimateId, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @budgetId",
            new { budgetId, estimateId, userId });

    public Task<int> ProjectDecimalsAsync(long tenantId, long projectId) =>
        ScalarAsync<int>("""
            SELECT ISNULL((SELECT CAST(cu.DecimalPlaces AS int) FROM prj.Project p JOIN core.Currency cu ON cu.Id = p.CurrencyId
                           WHERE p.TenantId = @tenantId AND p.Id = @projectId), 0)
            """, new { tenantId, projectId });

    public async Task<IReadOnlyList<BudgetEstimateOption>> ApprovedEstimatesAsync(long tenantId, long projectId) =>
        (await QueryAsync<BudgetEstimateOption>("""
            SELECT e.Id, e.EstimateNo, e.EstimateType, e.VersionNo, e.DirectCost, e.ApprovedAt FROM est.Estimate e
            WHERE e.TenantId = @tenantId AND e.ProjectId = @projectId AND e.Status = N'APPROVED' AND e.IsDeleted = 0
            ORDER BY e.ApprovedAt DESC, e.Id DESC
            """, new { tenantId, projectId })).ToList();

    public Task<EstimateRef?> EstimateAsync(long tenantId, long estimateId) =>
        FirstAsync<EstimateRef?>("""
            SELECT e.Id, e.EstimateNo, e.ProjectId, e.Status FROM est.Estimate e WHERE e.TenantId = @tenantId AND e.Id = @estimateId AND e.IsDeleted = 0
            """, new { tenantId, estimateId });

    public async Task<IReadOnlyList<EstimateCostRow>> EstimateCostAsync(long estimateId) =>
        (await QueryAsync<EstimateCostRow>("""
            -- the estimate's own cost lines when it has any; otherwise its direct cost is its BOQ (as est.Estimate.DirectCost): the BOQ items but sections
            -- H-03: by cost element too; Analysed = the line is an element part of an item priced by unit price analysis (V078 snapshot PriceSource)
            IF EXISTS (SELECT 1 FROM est.EstimateLine WHERE EstimateId = @estimateId)
                SELECT x.CostCodeId, x.WbsItemId, SUM(x.Amount) AS Amount, x.CostElement, x.Analysed, cc.CostElement AS CostCodeElement
                FROM (SELECT COALESCE(el.CostCodeId, bi.CostCodeId) AS CostCodeId, bi.WbsItemId, el.Amount, el.CostElement,
                             CAST(CASE WHEN el.PriceSource = N'ANALYSIS' THEN 1 ELSE 0 END AS bit) AS Analysed
                      FROM est.EstimateLine el LEFT JOIN est.BoqItem bi ON bi.Id = el.BoqItemId
                      WHERE el.EstimateId = @estimateId) x
                LEFT JOIN est.CostCode cc ON cc.Id = x.CostCodeId
                GROUP BY x.CostCodeId, x.WbsItemId, x.CostElement, x.Analysed, cc.CostElement;
            ELSE
                SELECT bi.CostCodeId, bi.WbsItemId, SUM(bi.Amount) AS Amount, CAST(NULL AS nvarchar(30)) AS CostElement, CAST(0 AS bit) AS Analysed,
                       CAST(NULL AS nvarchar(30)) AS CostCodeElement
                FROM est.Estimate e JOIN est.BoqItem bi ON bi.BoqId = e.BoqId
                WHERE e.Id = @estimateId AND bi.ItemType <> N'SECTION' GROUP BY bi.CostCodeId, bi.WbsItemId;
            """, new { estimateId })).ToList();

    public async Task<IReadOnlyList<EstimateSummaryLine>> EstimateSummaryLinesAsync(long estimateId) =>
        (await QueryAsync<EstimateSummaryLine>(
            "SELECT LineCode, LineName, Amount FROM est.EstimateCostLine WHERE EstimateId = @estimateId ORDER BY SortOrder, Id", new { estimateId })).ToList();

    public Task<string?> CostCodeElementAsync(long tenantId, long costCodeId) =>
        ScalarAsync<string?>("SELECT CostElement FROM est.CostCode WHERE TenantId = @tenantId AND Id = @costCodeId AND IsActive = 1 AND IsDeleted = 0",
            new { tenantId, costCodeId });

    public async Task<IReadOnlyList<CodeRef>> CostCodeRefsAsync(long tenantId) =>
        (await QueryAsync<CodeRef>("SELECT Id, CostCode AS Code, CostName AS Name, IsActive FROM est.CostCode WHERE TenantId = @tenantId AND IsDeleted = 0",
            new { tenantId })).ToList();

    public async Task<IReadOnlyList<CodeRef>> WbsRefsAsync(long projectId) =>
        (await QueryAsync<CodeRef>("""
            SELECT Id, WbsCode AS Code, WbsName AS Name, CAST(CASE WHEN Status = N'ACTIVE' THEN 1 ELSE 0 END AS bit) AS IsActive
            FROM prj.WbsItem WHERE ProjectId = @projectId
            """, new { projectId })).ToList();

    public async Task<bool> CostCodeUsableAsync(long tenantId, long companyId, long costCodeId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM est.CostCode WHERE TenantId = @tenantId AND Id = @costCodeId AND IsActive = 1 AND IsDeleted = 0",
            new { tenantId, costCodeId }) > 0;

    public async Task<bool> WbsItemExistsAsync(long projectId, long wbsItemId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM prj.WbsItem WHERE Id = @wbsItemId AND ProjectId = @projectId", new { projectId, wbsItemId }) > 0;

    public Task SetStatusAsync(long id, string status, long userId) =>
        ExecAsync("UPDATE fin.Budget SET Status = @status, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id", new { id, status, userId });

    public Task SetWorkflowAsync(long id, long instanceId, long userId) =>
        ExecAsync("""
            UPDATE fin.Budget SET WorkflowInstanceId = @instanceId, Status = N'PENDING_APPROVAL', UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id
            """, new { id, instanceId, userId });

    public async Task MakeCurrentAsync(long projectId, long budgetId, decimal total, long userId)
    {
        await ExecAsync("""
            UPDATE fin.Budget SET IsCurrent = 0, Status = N'SUPERSEDED', UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE ProjectId = @projectId AND IsCurrent = 1 AND IsDeleted = 0 AND Id <> @budgetId
            """, new { projectId, budgetId, userId });
        await ExecAsync("""
            UPDATE fin.Budget SET IsCurrent = 1, Status = N'APPROVED', ApprovedAt = sysutcdatetime(), UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @budgetId
            """, new { budgetId, userId });
        await ExecAsync("UPDATE prj.Project SET BudgetAmount = @total, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @projectId",
            new { projectId, total, userId });
    }

    public async Task<IReadOnlyList<ForecastDto>> ForecastsAsync(long projectId) =>
        (await QueryAsync<ForecastDto>("""
            SELECT TOP 200 f.Id, f.CostCodeId, cc.CostCode, cc.CostName, f.ForecastDate, f.EstimateToComplete, f.Note, f.CreatedAt, u.FullName AS CreatedByName,
                   f.WbsItemId, w.WbsCode, w.WbsName, f.Method, f.RemainingQuantity, f.UnitCost
            FROM fin.CostForecast f JOIN est.CostCode cc ON cc.Id = f.CostCodeId LEFT JOIN core.AppUser u ON u.Id = f.CreatedBy
            LEFT JOIN prj.WbsItem w ON w.Id = f.WbsItemId
            WHERE f.ProjectId = @projectId ORDER BY f.ForecastDate DESC, cc.CostCode, w.WbsCode
            """, new { projectId })).ToList();

    public Task UpsertForecastAsync(long tenantId, long projectId, DateOnly date, ForecastInput i, string method, long userId) =>
        ExecAsync("""
            IF EXISTS (SELECT 1 FROM fin.CostForecast WITH (UPDLOCK, HOLDLOCK) WHERE ProjectId = @projectId AND CostCodeId = @CostCodeId AND ForecastDate = @date
                       AND EXISTS (SELECT WbsItemId INTERSECT SELECT @WbsItemId))
                UPDATE fin.CostForecast SET EstimateToComplete = @EstimateToComplete, Note = @Note, Method = @method, RemainingQuantity = @RemainingQuantity,
                       UnitCost = @UnitCost, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
                WHERE ProjectId = @projectId AND CostCodeId = @CostCodeId AND ForecastDate = @date AND EXISTS (SELECT WbsItemId INTERSECT SELECT @WbsItemId)
            ELSE
                INSERT fin.CostForecast(TenantId, ProjectId, CostCodeId, WbsItemId, ForecastDate, EstimateToComplete, Note, Method, RemainingQuantity, UnitCost, CreatedBy)
                VALUES (@tenantId, @projectId, @CostCodeId, @WbsItemId, @date, @EstimateToComplete, @Note, @method, @RemainingQuantity, @UnitCost, @userId)
            """, new { tenantId, projectId, date, i.CostCodeId, i.WbsItemId, i.EstimateToComplete, i.Note, method, i.RemainingQuantity, i.UnitCost, userId });

    public async Task<IReadOnlyList<LaborImportDto>> LaborImportsAsync(long projectId)
    {
        var imports = (await QueryAsync<LaborImportDto>("""
            SELECT l.Id, l.FiscalPeriodId, fp.PeriodCode, l.HrOnlineBatchRef, l.EmployeeCount, l.Amount, l.ImportedAt, u.FullName AS ImportedByName
            FROM fin.LaborCostImport l JOIN core.FiscalPeriod fp ON fp.Id = l.FiscalPeriodId LEFT JOIN core.AppUser u ON u.Id = l.CreatedBy
            WHERE l.ProjectId = @projectId ORDER BY fp.StartDate DESC, l.Id DESC
            """, new { projectId })).ToList();
        if (imports.Count == 0) return imports;
        // W2-02: the batch's own ledger entries (one per line) with their WBS item / cost code
        var lines = (await QueryAsync<LaborImportLineDto>("""
            SELECT e.SourceId AS LaborImportId, e.SourceLineId, e.WbsItemId, w.WbsCode, w.WbsName, e.CostCodeId, c.CostCode, c.CostName, e.Amount
            FROM fin.ProjectLedger e LEFT JOIN prj.WbsItem w ON w.Id = e.WbsItemId LEFT JOIN est.CostCode c ON c.Id = e.CostCodeId
            WHERE e.ProjectId = @projectId AND e.SourceType = N'LABOR' AND e.Category = N'COST' AND e.Stage = N'INCURRED' AND e.ReversalOfId IS NULL
            ORDER BY e.SourceId, e.SourceLineId
            """, new { projectId })).ToLookup(l => l.LaborImportId);
        return imports.Select(i => i with { Lines = lines[i.Id].ToList() }).ToList();
    }

    public async Task<IReadOnlyList<LaborReconciliationRow>> LaborReconciliationAsync(long tenantId, long companyId, long projectId, long? fiscalPeriodId) =>
        (await QueryAsync<LaborReconciliationRow>("""
            SELECT fp.Id AS FiscalPeriodId, fp.PeriodCode, fp.StartDate, fp.EndDate,
                   CAST(ISNULL(d.ConfirmedDays, 0) AS int) AS ConfirmedDiaryDays, CAST(ISNULL(d.ConfirmedPersonDays, 0) AS int) AS ConfirmedPersonDays,
                   CAST(ISNULL(d.OtherDays, 0) AS int) AS UnconfirmedDiaryDays, CAST(ISNULL(d.OtherPersonDays, 0) AS int) AS UnconfirmedPersonDays,
                   CAST(ISNULL(l.Batches, 0) AS int) AS LaborBatches, CAST(ISNULL(l.Employees, 0) AS int) AS LaborEmployeeCount,
                   CAST(ISNULL(l.Amount, 0) AS decimal(19,4)) AS LaborAmount
            FROM core.FiscalPeriod fp
            OUTER APPLY (
                SELECT SUM(CASE WHEN sd.Status = N'CONFIRMED' THEN 1 ELSE 0 END) AS ConfirmedDays,
                       SUM(CASE WHEN sd.Status = N'CONFIRMED' THEN ISNULL(m.HeadCount, 0) ELSE 0 END) AS ConfirmedPersonDays,
                       SUM(CASE WHEN sd.Status = N'CONFIRMED' THEN 0 ELSE 1 END) AS OtherDays,
                       SUM(CASE WHEN sd.Status = N'CONFIRMED' THEN 0 ELSE ISNULL(m.HeadCount, 0) END) AS OtherPersonDays
                FROM ops.SiteDiary sd
                OUTER APPLY (SELECT SUM(CAST(x.HeadCount AS bigint)) AS HeadCount FROM ops.SiteDiaryManpower x WHERE x.DiaryId = sd.Id) m
                WHERE sd.ProjectId = @projectId AND sd.IsDeleted = 0 AND sd.DiaryDate >= fp.StartDate AND sd.DiaryDate <= fp.EndDate) d
            OUTER APPLY (
                SELECT COUNT(*) AS Batches, SUM(CAST(i.EmployeeCount AS bigint)) AS Employees, SUM(i.Amount) AS Amount
                FROM fin.LaborCostImport i WHERE i.ProjectId = @projectId AND i.FiscalPeriodId = fp.Id) l
            WHERE fp.TenantId = @tenantId AND fp.CompanyId = @companyId AND fp.IsDeleted = 0
              AND (@fiscalPeriodId IS NULL AND (ISNULL(d.ConfirmedDays, 0) + ISNULL(d.OtherDays, 0) > 0 OR l.Batches > 0) OR fp.Id = @fiscalPeriodId)
            ORDER BY fp.StartDate DESC
            """, new { tenantId, companyId, projectId, fiscalPeriodId })).ToList();

    private sealed record PeriodRow(long Id, string PeriodCode, DateOnly StartDate, DateOnly EndDate, bool IsClosed);

    public async Task<(long Id, string PeriodCode, DateOnly StartDate, DateOnly EndDate, bool IsClosed)?> PeriodAsync(long tenantId, long companyId, long periodId)
    {
        var r = await FirstAsync<PeriodRow?>("""
            SELECT Id, PeriodCode, StartDate, EndDate, IsClosed FROM core.FiscalPeriod
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @periodId AND IsDeleted = 0
            """, new { tenantId, companyId, periodId });
        return r is null ? null : (r.Id, r.PeriodCode, r.StartDate, r.EndDate, r.IsClosed);
    }

    public async Task<bool> LaborBatchExistsAsync(long projectId, long periodId, string batchRef) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM fin.LaborCostImport WITH (UPDLOCK, HOLDLOCK) WHERE ProjectId = @projectId AND FiscalPeriodId = @periodId AND HrOnlineBatchRef = @batchRef
            """, new { projectId, periodId, batchRef }) > 0;

    public Task<long> InsertLaborImportAsync(long tenantId, long projectId, LaborImportInput i, DateTime importedAt, long userId) =>
        ScalarAsync<long>("""
            INSERT fin.LaborCostImport(TenantId, ProjectId, FiscalPeriodId, HrOnlineBatchRef, EmployeeCount, Amount, ImportedAt, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @projectId, @FiscalPeriodId, @HrOnlineBatchRef, @EmployeeCount, @Amount, @importedAt, @userId)
            """, new { tenantId, projectId, i.FiscalPeriodId, i.HrOnlineBatchRef, i.EmployeeCount, i.Amount, importedAt, userId });
}
