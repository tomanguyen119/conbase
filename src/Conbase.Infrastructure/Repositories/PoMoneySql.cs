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

    /// <summary>Receipt discrepancies not resolved yet (draft or confirmed).</summary>
    public const string OpenDiscrepancies =
        "(SELECT COUNT(*) FROM inv.ReceiptDiscrepancy d WHERE d.PoId = po.Id AND d.IsDeleted = 0 AND d.Status IN (N'DRAFT', N'CONFIRMED'))";
}
