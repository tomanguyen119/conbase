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
    /// V119 (BAD-021): quantity of an order line (alias <paramref name="line"/>) the site confirmed as delivered straight to site (direct deliveries
    /// pur.Delivery DirectToSite = 1), in the order's unit. Already INCURRED (source PO_DELIVERY) and never received into a warehouse.
    /// </summary>
    public static string DirectQty(string line) => $"""
        ISNULL((SELECT SUM(dl.DirectQuantity) FROM pur.DeliveryLine dl JOIN pur.Delivery dd ON dd.Id = dl.DeliveryId
                WHERE dl.PoLineId = {line}.Id AND dd.DirectToSite = 1 AND dd.Status = N'DELIVERED'), 0)
        """;

    /// <summary>Quantity of an order line (alias <c>l</c>) matched by posted supplier invoices.</summary>
    private const string MatchedQty = """
        SELECT ISNULL(SUM(m.Quantity), 0) AS Qty FROM fin.ApInvoiceLineMatch m JOIN fin.ApInvoiceLine il ON il.Id = m.InvoiceLineId
        JOIN fin.ApInvoice i ON i.Id = il.ApInvoiceId WHERE m.PoLineId = l.Id AND i.IsDeleted = 0 AND i.Status = N'POSTED'
        """;

    /// <summary>
    /// V104 (M-03): goods accepted, before VAT – per order line the larger of the quantity delivered (received net of returns + confirmed drop-ship, V119)
    /// and the quantity that posted invoices matched to it, at the order price; scaled by the order's adjustment lines (SubtotalAmount / Σ line amounts);
    /// less resolved discounts.
    /// </summary>
    public static readonly string AcceptedSubtotal = $"""
        (ISNULL((SELECT SUM(CASE WHEN d.Qty >= mq.Qty THEN d.Qty ELSE mq.Qty END * l.UnitPrice)
                 FROM pur.PurchaseOrderLine l
                 CROSS APPLY ({MatchedQty}) mq
                 CROSS APPLY (SELECT l.ReceivedQuantity - l.ReturnedQuantity + {DirectQty("l")} AS Qty) d
                 WHERE l.PoId = po.Id)
                * po.SubtotalAmount / NULLIF((SELECT SUM(l2.Amount) FROM pur.PurchaseOrderLine l2 WHERE l2.PoId = po.Id), 0), 0)
         - ISNULL((SELECT SUM(dl.DiscountAmount) FROM inv.ReceiptDiscrepancyLine dl JOIN inv.ReceiptDiscrepancy d ON d.Id = dl.DiscrepancyId
                   WHERE d.PoId = po.Id AND d.IsDeleted = 0 AND d.Status = N'RESOLVED'), 0))
        """;

    /// <summary>
    /// W2-03: goods delivered straight to site WITHOUT a site confirmation, before VAT – per order line the quantity posted invoices matched beyond the
    /// quantity received net of returns and the confirmed drop-ship (V119), at the order price. Costed at settlement (orders from before V119).
    /// </summary>
    public static readonly string DirectSubtotal = $"""
        ISNULL((SELECT SUM(CASE WHEN mq.Qty > d.Qty THEN mq.Qty - d.Qty ELSE 0 END * l.UnitPrice)
                FROM pur.PurchaseOrderLine l
                CROSS APPLY ({MatchedQty}) mq
                CROSS APPLY (SELECT l.ReceivedQuantity - l.ReturnedQuantity + {DirectQty("l")} AS Qty) d
                WHERE l.PoId = po.Id), 0)
        """;

    /// <summary>V119 (BAD-021): drop-ship confirmed by the site, at the order price, before VAT (already INCURRED when confirmed).</summary>
    public static readonly string DirectConfirmedSubtotal = $"""
        ISNULL((SELECT SUM(d.Qty * l.UnitPrice) FROM pur.PurchaseOrderLine l CROSS APPLY (SELECT {DirectQty("l")} AS Qty) d WHERE l.PoId = po.Id), 0)
        """;

    /// <summary>Receipt discrepancies not resolved yet (draft or confirmed).</summary>
    public const string OpenDiscrepancies =
        "(SELECT COUNT(*) FROM inv.ReceiptDiscrepancy d WHERE d.PoId = po.Id AND d.IsDeleted = 0 AND d.Status IN (N'DRAFT', N'CONFIRMED'))";
}
