using Conbase.Application.Abstractions;
using Conbase.Application.Purchasing;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class PoMatchRepository(IDbSession db) : RepositoryBase(db), IPoMatchRepository
{
    /// <summary>Orders that can have receipts or invoices: approved and later, not cancelled.</summary>
    private const string Matchable = "N'APPROVED', N'SENT', N'PARTIALLY_RECEIVED', N'RECEIVED', N'CLOSED'";

    private static readonly string From = $"""
        FROM pur.PurchaseOrder po JOIN prj.Project p ON p.Id = po.ProjectId JOIN core.Partner pt ON pt.Id = po.SupplierPartnerId
        JOIN core.Currency cu ON cu.Id = po.CurrencyId
        CROSS APPLY (SELECT {PoMoneySql.ReceivedSubtotal} AS ReceivedSubtotal, {PoMoneySql.DiscountValue} AS DiscountValue,
                            {PoMoneySql.InvoicedSubtotal} AS InvoicedSubtotal, {PoMoneySql.DirectConfirmedSubtotal} AS DirectSubtotal) v
        CROSS APPLY (SELECT CAST(v.ReceivedSubtotal + v.DirectSubtotal - v.DiscountValue AS decimal(19,4)) AS SettledSubtotal,
                            CAST(v.InvoicedSubtotal - (v.ReceivedSubtotal + v.DirectSubtotal - v.DiscountValue) AS decimal(19,4)) AS Difference) s
        CROSS APPLY (SELECT CASE WHEN s.Difference > 1 THEN N'{PoMatchStatus.OverInvoiced}' WHEN s.Difference < -1 THEN N'{PoMatchStatus.Uninvoiced}'
                                 WHEN po.Status IN (N'APPROVED', N'SENT', N'PARTIALLY_RECEIVED') THEN N'{PoMatchStatus.WaitingGoods}'
                                 ELSE N'{PoMatchStatus.Matched}' END AS MatchStatus) m
        """;

    private static readonly string Columns = $"""
        po.Id AS PoId, po.PoNo, po.Status AS PoStatus, po.OrderDate, po.ProjectId, p.ProjectCode, p.ProjectName, po.SupplierPartnerId AS PartnerId, pt.PartnerName,
        cu.CurrencyCode, po.SubtotalAmount AS OrderedSubtotal, v.ReceivedSubtotal, v.DiscountValue, v.InvoicedSubtotal, s.SettledSubtotal, s.Difference, m.MatchStatus,
        (SELECT MAX(d.DocDate) FROM inv.StockDocument d WHERE d.PoId = po.Id AND d.IsDeleted = 0 AND d.Status = N'POSTED' AND d.DocType = N'RECEIPT') AS LastReceiptDate,
        (SELECT MAX(i.InvoiceDate) FROM fin.ApInvoice i WHERE i.PoId = po.Id AND i.IsDeleted = 0 AND i.Status = N'POSTED') AS LastInvoiceDate,
        {PoMoneySql.OpenDiscrepancies} AS OpenDiscrepancies, CAST(v.DirectSubtotal AS decimal(19,4)) AS DirectSubtotal
        """;

    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["poNo"] = "po.PoNo", ["orderDate"] = "po.OrderDate", ["partnerName"] = "pt.PartnerName", ["difference"] = "ABS(s.Difference)",
    };

    /// <summary>Problems first (over-invoiced, then goods not invoiced), the biggest gaps on top.</summary>
    private const string DefaultOrder = $"""
        CASE m.MatchStatus WHEN N'{PoMatchStatus.OverInvoiced}' THEN 0 WHEN N'{PoMatchStatus.Uninvoiced}' THEN 1 WHEN N'{PoMatchStatus.WaitingGoods}' THEN 2 ELSE 3 END,
        ABS(s.Difference) DESC, po.OrderDate DESC
        """;

    public async Task<PoMatchPage> ListAsync(long tenantId, long companyId, PoMatchQuery q, ProjectScope scope, long userId)
    {
        var where = $"""
            po.TenantId = @tenantId AND po.CompanyId = @companyId AND po.IsDeleted = 0 AND p.IsDeleted = 0 AND po.Status IN ({Matchable})
            AND (@projectId IS NULL OR po.ProjectId = @projectId) AND (@partnerId IS NULL OR po.SupplierPartnerId = @partnerId)
            AND (@search IS NULL OR po.PoNo LIKE @search OR pt.PartnerName LIKE @search OR p.ProjectName LIKE @search)
            AND {ScopeSql.ProjectPredicate}
            """;
        const string byStatus = "(@status IS NULL OR m.MatchStatus = @status)";
        var p = ScopeSql.Params(scope, userId, new { tenantId, companyId, projectId = q.ProjectId, partnerId = q.PartnerId, status = q.Status, search = Like(q.Search),
            q.Offset, q.PageSize });
        var summary = (await FirstAsync<PoMatchSummary>($"""
            SELECT COUNT(*) AS Total,
                   ISNULL(SUM(CASE WHEN m.MatchStatus = N'{PoMatchStatus.OverInvoiced}' THEN 1 ELSE 0 END), 0) AS OverInvoiced,
                   ISNULL(SUM(CASE WHEN m.MatchStatus = N'{PoMatchStatus.OverInvoiced}' THEN s.Difference ELSE 0 END), 0) AS OverInvoicedValue,
                   ISNULL(SUM(CASE WHEN m.MatchStatus = N'{PoMatchStatus.Uninvoiced}' THEN 1 ELSE 0 END), 0) AS Uninvoiced,
                   ISNULL(SUM(CASE WHEN m.MatchStatus = N'{PoMatchStatus.Uninvoiced}' THEN -s.Difference ELSE 0 END), 0) AS UninvoicedValue,
                   ISNULL(SUM(CASE WHEN m.MatchStatus = N'{PoMatchStatus.WaitingGoods}' THEN 1 ELSE 0 END), 0) AS WaitingGoods,
                   ISNULL(SUM(CASE WHEN m.MatchStatus = N'{PoMatchStatus.Matched}' THEN 1 ELSE 0 END), 0) AS Matched
            {From} WHERE {where}
            """, p))!;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {From} WHERE {where} AND {byStatus}", p);
        var order = q.Sort is not null && Sorts.ContainsKey(q.Sort) ? $"{q.ResolveSort(Sorts, "po.PoNo")}, po.Id DESC" : $"{DefaultOrder}, po.Id DESC";
        var items = await QueryAsync<PoMatchListItem>($"""
            SELECT {Columns} {From} WHERE {where} AND {byStatus}
            ORDER BY {order} OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PoMatchPage(summary, new PagedResult<PoMatchListItem>(items.ToList(), q.Page, q.PageSize, total));
    }

    public async Task<PoMatchDetail?> GetAsync(long tenantId, long companyId, long poId)
    {
        using var g = await MultiAsync($"""
            SELECT {Columns} {From}
            WHERE po.TenantId = @tenantId AND po.CompanyId = @companyId AND po.Id = @poId AND po.IsDeleted = 0 AND po.Status IN ({Matchable});

            SELECT l.Id, l.[LineNo], mt.MaterialCode, mt.MaterialName, uo.UomCode, l.Quantity, l.ReceivedQuantity, l.ReturnedQuantity, l.UnitPrice,
                   l.Amount AS OrderedAmount, CAST(ISNULL(x.Qty, 0) AS decimal(19,6)) AS InvoicedQuantity, CAST(ISNULL(x.Amt, 0) AS decimal(19,4)) AS InvoicedAmount,
                   CAST({PoMoneySql.DirectQty("l")} AS decimal(19,6)) AS DirectQuantity
            FROM pur.PurchaseOrderLine l JOIN mat.Material mt ON mt.Id = l.MaterialId JOIN mat.Uom uo ON uo.Id = l.UomId
            OUTER APPLY (SELECT SUM(m.Quantity) AS Qty, SUM(m.Amount) AS Amt
                         FROM fin.ApInvoiceLineMatch m JOIN fin.ApInvoiceLine il ON il.Id = m.InvoiceLineId JOIN fin.ApInvoice i ON i.Id = il.ApInvoiceId
                         WHERE m.PoLineId = l.Id AND i.IsDeleted = 0 AND i.Status = N'POSTED') x
            WHERE l.PoId = @poId ORDER BY l.[LineNo];

            SELECT d.Id, d.DocNo, d.DocType, d.DocDate, d.Status,
                   CAST(ISNULL((SELECT SUM(ISNULL(x.EntryQuantity, x.Quantity) * pl.UnitPrice) FROM inv.StockDocumentLine x JOIN pur.PurchaseOrderLine pl ON pl.Id = x.PoLineId
                                WHERE x.DocumentId = d.Id), 0) * CASE WHEN d.DocType = N'RETURN_TO_SUPPLIER' THEN -1 ELSE 1 END AS decimal(19,4)) AS Value
            FROM inv.StockDocument d
            WHERE d.TenantId = @tenantId AND d.PoId = @poId AND d.IsDeleted = 0 AND d.DocType IN (N'RECEIPT', N'RETURN_TO_SUPPLIER') AND d.Status <> N'CANCELLED'
            ORDER BY d.DocDate, d.Id;

            SELECT i.Id, CASE WHEN i.InvoiceSeries IS NULL THEN i.InvoiceNo ELSE i.InvoiceSeries + N'/' + i.InvoiceNo END AS InvoiceLabel, i.InvoiceDate, i.Status,
                   i.SubtotalAmount, i.VatAmount, i.TotalAmount,
                   ISNULL((SELECT SUM(x.PaidAmount) FROM fin.Payable x WHERE x.ApInvoiceId = i.Id AND x.IsDeleted = 0 AND x.Status <> N'CANCELLED'), 0) AS PaidAmount,
                   (SELECT COUNT(*) FROM fin.ApInvoiceLine il WHERE il.ApInvoiceId = i.Id) AS LineCount,
                   CAST(ISNULL((SELECT SUM(m.Amount) FROM fin.ApInvoiceLineMatch m JOIN fin.ApInvoiceLine il ON il.Id = m.InvoiceLineId
                                WHERE il.ApInvoiceId = i.Id), 0) AS decimal(19,4)) AS MatchedAmount
            FROM fin.ApInvoice i WHERE i.TenantId = @tenantId AND i.PoId = @poId AND i.IsDeleted = 0 AND i.Status <> N'CANCELLED'
            ORDER BY i.InvoiceDate, i.Id;

            SELECT d.Id, d.DiscrepancyNo, d.RecordDate, d.Status,
                   CAST(ISNULL((SELECT SUM(dl.DiscountAmount) FROM inv.ReceiptDiscrepancyLine dl WHERE dl.DiscrepancyId = d.Id), 0) AS decimal(19,4)) AS DiscountAmount
            FROM inv.ReceiptDiscrepancy d WHERE d.TenantId = @tenantId AND d.PoId = @poId AND d.IsDeleted = 0 AND d.Status <> N'CANCELLED'
            ORDER BY d.RecordDate, d.Id;
            """, new { tenantId, companyId, poId });
        var head = await g.ReadFirstOrDefaultAsync<PoMatchListItem>();
        if (head is null) return null;
        return new PoMatchDetail(head)
        {
            Lines = (await g.ReadAsync<PoMatchLine>()).ToList(),
            StockDocuments = (await g.ReadAsync<PoMatchStockDoc>()).ToList(),
            Invoices = (await g.ReadAsync<PoMatchInvoice>()).ToList(),
            Discrepancies = (await g.ReadAsync<PoMatchDiscrepancy>()).ToList(),
        };
    }
}
