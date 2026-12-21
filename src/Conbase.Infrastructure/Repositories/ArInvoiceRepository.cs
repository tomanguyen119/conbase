using Conbase.Application.Abstractions;
using Conbase.Application.Finance;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class ArInvoiceRepository(IDbSession db) : RepositoryBase(db), IArInvoiceRepository
{
    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["invoiceNo"] = "i.InvoiceNo", ["invoiceDate"] = "i.InvoiceDate", ["totalAmount"] = "i.TotalAmount", ["partnerName"] = "pt.PartnerName",
        ["status"] = "i.Status", ["dueDate"] = "i.DueDate",
    };

    internal const string From = """
        FROM fin.ArInvoice i JOIN core.Partner pt ON pt.Id = i.PartnerId JOIN prj.Project p ON p.Id = i.ProjectId
        LEFT JOIN ctr.Contract c ON c.Id = i.ContractId LEFT JOIN acp.PaymentClaim pc ON pc.Id = i.PaymentClaimId
        LEFT JOIN fin.Receivable rc ON rc.ArInvoiceId = i.Id AND rc.IsDeleted = 0
        """;

    internal static string Where(bool withStatus) => $"""
        i.TenantId = @tenantId AND i.CompanyId = @companyId AND i.IsDeleted = 0
        AND (@projectId IS NULL OR i.ProjectId = @projectId) AND (@partnerId IS NULL OR i.PartnerId = @partnerId)
        AND (@contractId IS NULL OR i.ContractId = @contractId) AND (@claimId IS NULL OR i.PaymentClaimId = @claimId)
        AND (@kind IS NULL OR (@kind = N'CONTRACT' AND i.ContractId IS NOT NULL) OR (@kind = N'OTHER' AND i.ContractId IS NULL))
        AND (@from IS NULL OR i.InvoiceDate >= @from) AND (@to IS NULL OR i.InvoiceDate <= @to)
        {(withStatus ? "AND (@status IS NULL OR i.Status = @status)" : "")}
        AND (@search IS NULL OR i.InvoiceNo LIKE @search OR pt.PartnerName LIKE @search OR c.ContractNo LIKE @search OR pc.ClaimNo LIKE @search
             OR i.Description LIKE @search)
        AND {ScopeSql.ProjectPredicate}
        """;

    internal static object Params(long tenantId, long companyId, ArInvoiceQuery q, ProjectScope scope, long userId) => ScopeSql.Params(scope, userId, new
    {
        tenantId, companyId, projectId = q.ProjectId, partnerId = q.PartnerId, contractId = q.ContractId, claimId = q.PaymentClaimId, kind = q.Kind,
        from = q.From, to = q.To, status = q.Status, search = Like(q.Search), q.Offset, q.PageSize,
    });

    public async Task<PagedResult<ArInvoiceListItem>> ListAsync(long tenantId, long companyId, ArInvoiceQuery q, ProjectScope scope, long userId)
    {
        var p = Params(tenantId, companyId, q, scope, userId);
        var where = Where(true);
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {From} WHERE {where}", p);
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort) ? "i.InvoiceDate DESC" : q.ResolveSort(Sorts, "i.Id");
        var items = await QueryAsync<ArInvoiceListItem>($"""
            SELECT i.Id, i.InvoiceSeries, i.InvoiceNo, i.InvoiceDate, i.PartnerId, pt.PartnerName, i.ProjectId, p.ProjectCode, i.ContractId, c.ContractNo,
                   i.PaymentClaimId, pc.ClaimNo, i.SubtotalAmount, i.VatAmount, i.TotalAmount, i.DueDate, i.Status, rc.Id AS ReceivableId, rc.ReceivableNo,
                   i.InvoiceKind, i.OriginalInvoiceId
            {From} WHERE {where} ORDER BY {order}, i.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<ArInvoiceListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private sealed record SummaryRow(int Drafts, int Posted, decimal PostedSubtotal, decimal PostedVat);
    private sealed record UninvoicedRow(int Claims, decimal Amount);

    public async Task<ArInvoiceSummary> SummaryAsync(long tenantId, long companyId, ArInvoiceQuery q, ProjectScope scope, long userId)
    {
        var p = Params(tenantId, companyId, q, scope, userId);
        var s = (await FirstAsync<SummaryRow>($"""
            SELECT ISNULL(SUM(CASE WHEN i.Status = N'DRAFT' THEN 1 ELSE 0 END), 0) AS Drafts,
                   ISNULL(SUM(CASE WHEN i.Status = N'POSTED' THEN 1 ELSE 0 END), 0) AS Posted,
                   ISNULL(SUM(CASE WHEN i.Status = N'POSTED' THEN i.SubtotalAmount ELSE 0 END), 0) AS PostedSubtotal,
                   ISNULL(SUM(CASE WHEN i.Status = N'POSTED' THEN i.VatAmount ELSE 0 END), 0) AS PostedVat
            {From} WHERE {Where(false)}
            """, p))!;
        var u = (await FirstAsync<UninvoicedRow>($"""
            SELECT COUNT(*) AS Claims, ISNULL(SUM(x.Remaining), 0) AS Amount FROM ({UninvoicedSql}) x
            """, ScopeSql.Params(scope, userId, new { tenantId, companyId, projectId = q.ProjectId })))!;
        return new ArInvoiceSummary(s.Drafts, s.Posted, s.PostedSubtotal, s.PostedVat, u.Claims, u.Amount);
    }

    /// <summary>Certified investor claims whose value of work (before VAT) is not fully covered by posted invoices naming them.</summary>
    private const string UninvoicedSql = $"""
        SELECT pc.Id AS ClaimId, pc.ClaimNo, pc.PeriodNo, pc.CertifiedDate, c.Id AS ContractId, c.ContractNo, c.VatRate, p.Id AS ProjectId, p.ProjectCode,
               pt.Id AS PartnerId, pt.PartnerName, pc.GrossAmount, ISNULL(inv.Invoiced, 0) AS InvoicedSubtotal, pc.GrossAmount - ISNULL(inv.Invoiced, 0) AS Remaining
        FROM acp.PaymentClaim pc JOIN ctr.Contract c ON c.Id = pc.ContractId JOIN prj.Project p ON p.Id = pc.ProjectId JOIN core.Partner pt ON pt.Id = c.PartnerId
        OUTER APPLY (SELECT SUM(ai.SubtotalAmount) AS Invoiced FROM fin.ArInvoice ai
                     WHERE ai.PaymentClaimId = pc.Id AND ai.Status = N'POSTED' AND ai.IsDeleted = 0) inv
        WHERE pc.TenantId = @tenantId AND pc.CompanyId = @companyId AND pc.IsDeleted = 0 AND pc.Direction = N'RECEIVABLE' AND pc.Status = N'CERTIFIED'
          AND pc.GrossAmount - ISNULL(inv.Invoiced, 0) > 0 AND (@projectId IS NULL OR pc.ProjectId = @projectId) AND {ScopeSql.ProjectPredicate}
        """;

    public async Task<IReadOnlyList<UninvoicedClaim>> UninvoicedClaimsAsync(long tenantId, long companyId, long? projectId, ProjectScope scope, long userId) =>
        (await QueryAsync<UninvoicedClaim>($"""
            SELECT TOP 200 x.* FROM ({UninvoicedSql}) x ORDER BY x.CertifiedDate, x.ClaimId
            """, ScopeSql.Params(scope, userId, new { tenantId, companyId, projectId }))).ToList();

    public Task<ArInvoiceRow?> RowAsync(long tenantId, long id, bool forUpdate = false) =>
        FirstAsync<ArInvoiceRow?>($"""
            SELECT i.Id, i.CompanyId, i.InvoiceSeries, i.InvoiceNo, i.InvoiceDate, i.PartnerId, i.ProjectId, i.ContractId, i.PaymentClaimId, i.SubtotalAmount,
                   i.VatAmount, i.TotalAmount, i.DueDate, i.Status, i.Description, i.CreatedBy, i.InvoiceKind, i.OriginalInvoiceId
            FROM fin.ArInvoice i {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE i.TenantId = @tenantId AND i.Id = @id AND i.IsDeleted = 0
            """, new { tenantId, id });

    public Task<ArInvoiceDetail?> GetAsync(long tenantId, long id) =>
        FirstAsync<ArInvoiceDetail?>($"""
            SELECT i.Id, i.InvoiceSeries, i.InvoiceNo, i.InvoiceDate, i.PartnerId, pt.PartnerName, pt.TaxCode AS PartnerTaxCode, i.ProjectId, p.ProjectCode,
                   p.ProjectName, i.ContractId, c.ContractNo, c.CurrentValue AS ContractValue, c.VatRate AS ContractVatRate,
                   CASE WHEN i.ContractId IS NULL THEN NULL ELSE ISNULL((SELECT SUM(o.SubtotalAmount) FROM fin.ArInvoice o
                        WHERE o.ContractId = i.ContractId AND o.Id <> i.Id AND o.Status = N'POSTED' AND o.IsDeleted = 0), 0) END AS ContractInvoiced,
                   i.PaymentClaimId, pc.ClaimNo, pc.PeriodNo AS ClaimPeriodNo, pc.GrossAmount AS ClaimGross,
                   CASE WHEN i.PaymentClaimId IS NULL THEN NULL ELSE ISNULL((SELECT SUM(o.SubtotalAmount) FROM fin.ArInvoice o
                        WHERE o.PaymentClaimId = i.PaymentClaimId AND o.Id <> i.Id AND o.Status = N'POSTED' AND o.IsDeleted = 0), 0) END AS ClaimInvoiced,
                   i.SubtotalAmount, i.VatAmount, i.TotalAmount, i.DueDate, i.Description, i.Status, i.CancelReason, i.PostedAt, pb.FullName AS PostedByName,
                   rc.Id AS ReceivableId, rc.ReceivableNo, rc.Status AS ReceivableStatus, rc.ReceivedAmount AS ReceivableReceived,
                   {RowVersionB64("i.RowVersion")} AS RowVersion, i.CreatedAt, cb.FullName AS CreatedByName,
                   i.InvoiceKind, i.OriginalInvoiceId, oi.InvoiceSeries AS OriginalSeries, oi.InvoiceNo AS OriginalNo, oi.InvoiceDate AS OriginalDate,
                   i.AdjustmentReason, i.AgreementRef
            {From} LEFT JOIN core.AppUser cb ON cb.Id = i.CreatedBy LEFT JOIN core.AppUser pb ON pb.Id = i.PostedBy
            LEFT JOIN fin.ArInvoice oi ON oi.Id = i.OriginalInvoiceId
            WHERE i.TenantId = @tenantId AND i.Id = @id AND i.IsDeleted = 0
            """, new { tenantId, id });

    public async Task<bool> NumberExistsAsync(long companyId, string? series, string no, long? excludeId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM fin.ArInvoice WITH (UPDLOCK, HOLDLOCK)
            WHERE CompanyId = @companyId AND InvoiceNo = @no AND ISNULL(InvoiceSeries, N'') = ISNULL(@series, N'') AND IsDeleted = 0
              AND (@excludeId IS NULL OR Id <> @excludeId)
            """, new { companyId, series, no, excludeId }) > 0;

    public Task<ArContractRef?> ContractAsync(long tenantId, long contractId, long? excludeInvoiceId, bool forUpdate = false) =>
        FirstAsync<ArContractRef?>($"""
            SELECT c.Id, c.CompanyId, c.ContractNo, c.Direction, c.Status, c.ProjectId, c.PartnerId, c.CurrentValue, c.VatRate,
                   ISNULL((SELECT SUM(o.SubtotalAmount) FROM fin.ArInvoice o WHERE o.ContractId = c.Id AND o.Status = N'POSTED' AND o.IsDeleted = 0
                           AND (@excludeInvoiceId IS NULL OR o.Id <> @excludeInvoiceId)), 0) AS InvoicedSubtotal
            FROM ctr.Contract c {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE c.TenantId = @tenantId AND c.Id = @contractId AND c.IsDeleted = 0
            """, new { tenantId, contractId, excludeInvoiceId });

    public Task<ArClaimRef?> ClaimAsync(long tenantId, long claimId, long? excludeInvoiceId) =>
        FirstAsync<ArClaimRef?>("""
            SELECT pc.Id, pc.CompanyId, pc.ClaimNo, pc.ContractId, pc.Direction, pc.Status, pc.PeriodNo, pc.GrossAmount,
                   ISNULL((SELECT SUM(o.SubtotalAmount) FROM fin.ArInvoice o WHERE o.PaymentClaimId = pc.Id AND o.Status = N'POSTED' AND o.IsDeleted = 0
                           AND (@excludeInvoiceId IS NULL OR o.Id <> @excludeInvoiceId)), 0) AS InvoicedSubtotal
            FROM acp.PaymentClaim pc WHERE pc.TenantId = @tenantId AND pc.Id = @claimId AND pc.IsDeleted = 0
            """, new { tenantId, claimId, excludeInvoiceId });

    public Task<long> InsertAsync(long tenantId, long companyId, CleanArInvoice i, long userId) =>
        ScalarAsync<long>("""
            INSERT fin.ArInvoice(TenantId, CompanyId, InvoiceNo, InvoiceSeries, InvoiceDate, PartnerId, ProjectId, ContractId, PaymentClaimId, SubtotalAmount,
                                 VatAmount, DueDate, Description, Status, CreatedBy, InvoiceKind, OriginalInvoiceId, AdjustmentReason, AgreementRef)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @InvoiceNo, @InvoiceSeries, @InvoiceDate, @PartnerId, @ProjectId, @ContractId, @PaymentClaimId, @SubtotalAmount,
                    @VatAmount, @DueDate, @Description, N'DRAFT', @userId, @InvoiceKind, @OriginalInvoiceId, @AdjustmentReason, @AgreementRef)
            """, new { tenantId, companyId, i.InvoiceNo, i.InvoiceSeries, i.InvoiceDate, i.PartnerId, i.ProjectId, i.ContractId, i.PaymentClaimId,
                i.SubtotalAmount, i.VatAmount, i.DueDate, i.Description, userId, i.InvoiceKind, i.OriginalInvoiceId, i.AdjustmentReason, i.AgreementRef });

    public async Task<bool> UpdateAsync(long id, CleanArInvoice i, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE fin.ArInvoice SET InvoiceNo = @InvoiceNo, InvoiceSeries = @InvoiceSeries, InvoiceDate = @InvoiceDate, PartnerId = @PartnerId,
                   ProjectId = @ProjectId, ContractId = @ContractId, PaymentClaimId = @PaymentClaimId, SubtotalAmount = @SubtotalAmount, VatAmount = @VatAmount,
                   DueDate = @DueDate, Description = @Description, AdjustmentReason = @AdjustmentReason, AgreementRef = @AgreementRef,
                   UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion AND Status = N'DRAFT' AND IsDeleted = 0
            """, new { id, i.InvoiceNo, i.InvoiceSeries, i.InvoiceDate, i.PartnerId, i.ProjectId, i.ContractId, i.PaymentClaimId, i.SubtotalAmount, i.VatAmount,
                i.DueDate, i.Description, i.AdjustmentReason, i.AgreementRef, rowVersion, userId }) == 1;

    public async Task<bool> SetPostedAsync(long id, long userId) =>
        await ExecAsync("""
            UPDATE fin.ArInvoice SET Status = N'POSTED', PostedAt = sysutcdatetime(), PostedBy = @userId, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'DRAFT' AND IsDeleted = 0
            """, new { id, userId }) == 1;

    public async Task<bool> SetCancelledAsync(long id, string reason, long userId) =>
        await ExecAsync("""
            UPDATE fin.ArInvoice SET Status = N'CANCELLED', CancelReason = @reason, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND Status <> N'CANCELLED' AND IsDeleted = 0
            """, new { id, reason, userId }) == 1;

    public Task<long?> ReceivableIdAsync(long invoiceId) =>
        FirstAsync<long?>("""
            SELECT Id FROM fin.Receivable WITH (UPDLOCK, ROWLOCK) WHERE ArInvoiceId = @invoiceId AND IsDeleted = 0 AND Status <> N'CANCELLED'
            """, new { invoiceId });

    public async Task<IReadOnlyList<ArInvoiceLineDto>> LinesAsync(long invoiceId) =>
        (await QueryAsync<ArInvoiceLineDto>("""
            SELECT Id, LineNumber AS [LineNo], Description, UomName, Quantity, UnitPrice, Amount, VatRateCode, VatAmount FROM fin.ArInvoiceLine
            WHERE InvoiceId = @invoiceId ORDER BY LineNumber
            """, new { invoiceId })).ToList();

    public async Task<IReadOnlyList<ArInvoiceRelated>> RelatedAsync(long invoiceId) =>
        (await QueryAsync<ArInvoiceRelated>("""
            SELECT Id, InvoiceKind, InvoiceSeries, InvoiceNo, InvoiceDate, SubtotalAmount, VatAmount, TotalAmount, Status, AdjustmentReason
            FROM fin.ArInvoice WHERE OriginalInvoiceId = @invoiceId AND IsDeleted = 0 ORDER BY InvoiceDate, Id
            """, new { invoiceId })).ToList();

    public async Task ReplaceLinesAsync(long tenantId, long invoiceId, IReadOnlyList<CleanArLine> lines)
    {
        await ExecAsync("DELETE FROM fin.ArInvoiceLine WHERE InvoiceId = @invoiceId", new { invoiceId });
        foreach (var l in lines)
            await ExecAsync("""
                INSERT fin.ArInvoiceLine(TenantId, InvoiceId, LineNumber, Description, UomName, Quantity, UnitPrice, Amount, VatRateCode, VatAmount)
                VALUES (@tenantId, @invoiceId, @LineNo, @Description, @UomName, @Quantity, @UnitPrice, @Amount, @VatRateCode, @VatAmount)
                """, new { tenantId, invoiceId, l.LineNo, l.Description, l.UomName, l.Quantity, l.UnitPrice, l.Amount, l.VatRateCode, l.VatAmount });
    }

    private sealed record AdjRow(decimal Subtotal, decimal Vat, int Count);

    public async Task<(decimal Subtotal, decimal Vat, int Count)> PostedAdjustmentsAsync(long originalId, long? excludeId)
    {
        var r = (await FirstAsync<AdjRow>("""
            SELECT ISNULL(SUM(SubtotalAmount), 0) AS Subtotal, ISNULL(SUM(VatAmount), 0) AS Vat, COUNT(*) AS Count FROM fin.ArInvoice
            WHERE OriginalInvoiceId = @originalId AND InvoiceKind = N'ADJUSTMENT' AND Status = N'POSTED' AND IsDeleted = 0
              AND (@excludeId IS NULL OR Id <> @excludeId)
            """, new { originalId, excludeId }))!;
        return (r.Subtotal, r.Vat, r.Count);
    }

    public Task<long?> OpenReplacementAsync(long originalId, long? excludeId) =>
        FirstAsync<long?>("""
            SELECT TOP 1 Id FROM fin.ArInvoice
            WHERE OriginalInvoiceId = @originalId AND InvoiceKind = N'REPLACEMENT' AND Status <> N'CANCELLED' AND IsDeleted = 0
              AND (@excludeId IS NULL OR Id <> @excludeId)
            """, new { originalId, excludeId });

    public async Task<bool> SetReplacedAsync(long id, long userId) =>
        await ExecAsync("""
            UPDATE fin.ArInvoice SET Status = N'REPLACED', UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id AND Status = N'POSTED' AND IsDeleted = 0
            """, new { id, userId }) == 1;

    public async Task<ArCompanyRef> CompanyAsync(long companyId) =>
        (await FirstAsync<ArCompanyRef>("SELECT CompanyName, TaxCode, Address FROM core.Company WHERE Id = @companyId", new { companyId }))!;

    public async Task<IReadOnlyList<ArVatRegisterRow>> VatRegisterAsync(long tenantId, long companyId, DateOnly from, DateOnly to, long? projectId,
        ProjectScope scope, long userId) =>
        (await QueryAsync<ArVatRegisterRow>($"""
            SELECT l.VatRateCode, i.Id AS InvoiceId, i.InvoiceSeries, i.InvoiceNo, i.InvoiceDate, i.InvoiceKind, oi.InvoiceSeries AS OriginalSeries,
                   oi.InvoiceNo AS OriginalNo, pt.PartnerName, pt.TaxCode AS PartnerTaxCode, p.ProjectCode, SUM(l.Amount) AS Amount, SUM(l.VatAmount) AS VatAmount
            FROM fin.ArInvoice i JOIN fin.ArInvoiceLine l ON l.InvoiceId = i.Id JOIN core.Partner pt ON pt.Id = i.PartnerId JOIN prj.Project p ON p.Id = i.ProjectId
            LEFT JOIN fin.ArInvoice oi ON oi.Id = i.OriginalInvoiceId
            WHERE i.TenantId = @tenantId AND i.CompanyId = @companyId AND i.IsDeleted = 0 AND i.Status = N'POSTED'
              AND i.InvoiceDate BETWEEN @from AND @to AND (@projectId IS NULL OR i.ProjectId = @projectId) AND {ScopeSql.ProjectPredicate}
            GROUP BY l.VatRateCode, i.Id, i.InvoiceSeries, i.InvoiceNo, i.InvoiceDate, i.InvoiceKind, oi.InvoiceSeries, oi.InvoiceNo, pt.PartnerName, pt.TaxCode,
                     p.ProjectCode
            ORDER BY i.InvoiceDate, i.InvoiceSeries, i.InvoiceNo, i.Id
            """, ScopeSql.Params(scope, userId, new { tenantId, companyId, from, to, projectId }))).ToList();
}
