namespace Conbase.Infrastructure.Repositories;

/// <summary>
/// Money of a purchase order (alias <c>po</c>), before VAT. Shared by the supplier payment position and the three-way match so both read the same numbers.
/// </summary>
internal static class PoMoneySql
{
    /// <summary>Goods received net of returns to the supplier, at order prices.</summary>
    public const string ReceivedSubtotal =
        "ISNULL((SELECT SUM((l.ReceivedQuantity - l.ReturnedQuantity) * l.UnitPrice) FROM pur.PurchaseOrderLine l WHERE l.PoId = po.Id), 0)";

    /// <summary>Price reductions agreed in resolved receipt discrepancies.</summary>
    public const string DiscountValue = """
        ISNULL((SELECT SUM(dl.DiscountAmount) FROM inv.ReceiptDiscrepancyLine dl JOIN inv.ReceiptDiscrepancy d ON d.Id = dl.DiscrepancyId
                WHERE d.PoId = po.Id AND d.IsDeleted = 0 AND d.Status = N'RESOLVED'), 0)
        """;

    /// <summary>Posted supplier invoices of the order.</summary>
    public const string InvoicedSubtotal =
        "ISNULL((SELECT SUM(i.SubtotalAmount) FROM fin.ApInvoice i WHERE i.PoId = po.Id AND i.IsDeleted = 0 AND i.Status = N'POSTED'), 0)";

    /// <summary>
    /// V104 (M-03): goods accepted, before VAT – per order line the larger of the quantity received net of returns and the quantity that posted invoices
    /// matched to it (delivered straight to site), at the order price; scaled by the order's adjustment lines (SubtotalAmount / Σ line amounts);
    /// less resolved discounts.
    /// </summary>
    public const string AcceptedSubtotal = """
        (ISNULL((SELECT SUM(CASE WHEN l.ReceivedQuantity - l.ReturnedQuantity >= ISNULL(mq.Qty, 0) THEN l.ReceivedQuantity - l.ReturnedQuantity ELSE mq.Qty END
                            * l.UnitPrice)
                 FROM pur.PurchaseOrderLine l
                 OUTER APPLY (SELECT SUM(m.Quantity) AS Qty FROM fin.ApInvoiceLineMatch m JOIN fin.ApInvoiceLine il ON il.Id = m.InvoiceLineId
                              JOIN fin.ApInvoice i ON i.Id = il.ApInvoiceId
                              WHERE m.PoLineId = l.Id AND i.IsDeleted = 0 AND i.Status = N'POSTED') mq
                 WHERE l.PoId = po.Id)
                * po.SubtotalAmount / NULLIF((SELECT SUM(l2.Amount) FROM pur.PurchaseOrderLine l2 WHERE l2.PoId = po.Id), 0), 0)
         - ISNULL((SELECT SUM(dl.DiscountAmount) FROM inv.ReceiptDiscrepancyLine dl JOIN inv.ReceiptDiscrepancy d ON d.Id = dl.DiscrepancyId
                   WHERE d.PoId = po.Id AND d.IsDeleted = 0 AND d.Status = N'RESOLVED'), 0))
        """;

    /// <summary>
    /// W2-03: goods delivered straight to site, before VAT – per order line the quantity posted invoices matched beyond the quantity received net of
    /// returns, at the order price (the part of <see cref="AcceptedSubtotal"/> that never went through a warehouse).
    /// </summary>
    public const string DirectSubtotal = """
        ISNULL((SELECT SUM(CASE WHEN mq.Qty > l.ReceivedQuantity - l.ReturnedQuantity THEN mq.Qty - (l.ReceivedQuantity - l.ReturnedQuantity) ELSE 0 END
                           * l.UnitPrice)
                FROM pur.PurchaseOrderLine l
                CROSS APPLY (SELECT ISNULL(SUM(m.Quantity), 0) AS Qty FROM fin.ApInvoiceLineMatch m JOIN fin.ApInvoiceLine il ON il.Id = m.InvoiceLineId
                             JOIN fin.ApInvoice i ON i.Id = il.ApInvoiceId
                             WHERE m.PoLineId = l.Id AND i.IsDeleted = 0 AND i.Status = N'POSTED') mq
                WHERE l.PoId = po.Id), 0)
        """;

    /// <summary>Receipt discrepancies not resolved yet (draft or confirmed).</summary>
    public const string OpenDiscrepancies =
        "(SELECT COUNT(*) FROM inv.ReceiptDiscrepancy d WHERE d.PoId = po.Id AND d.IsDeleted = 0 AND d.Status IN (N'DRAFT', N'CONFIRMED'))";
}
