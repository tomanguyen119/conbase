using Conbase.Application.Abstractions;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Purchasing;

/// <summary>
/// Result of matching an order with its goods receipts and supplier invoices (values before VAT, 1 đồng tolerance – the same rule as supplier settlement).
/// What the supplier may invoice = goods received net of returns + goods delivered straight to site confirmed by the site (V119, AQ-04-01)
/// − discounts agreed in resolved receipt discrepancies.
/// </summary>
public static class PoMatchStatus
{
    /// <summary>Invoiced more than received (or invoiced before delivery).</summary>
    public const string OverInvoiced = "OVER_INVOICED";
    /// <summary>Goods received but not (fully) invoiced yet – the accrual accountants chase.</summary>
    public const string Uninvoiced = "UNINVOICED";
    /// <summary>Invoices match what came in, the order is still being delivered.</summary>
    public const string WaitingGoods = "WAITING_GOODS";
    /// <summary>Fully received (or closed) and invoiced exactly.</summary>
    public const string Matched = "MATCHED";
    public static readonly string[] All = [OverInvoiced, Uninvoiced, WaitingGoods, Matched];
}

public sealed class PoMatchQuery : ListQuery
{
    public long? ProjectId { get; set; }
    public long? PartnerId { get; set; }
}

public sealed record PoMatchListItem(long PoId, string PoNo, string PoStatus, DateOnly OrderDate, long ProjectId, string ProjectCode, string ProjectName,
    long PartnerId, string PartnerName, string CurrencyCode, decimal OrderedSubtotal, decimal ReceivedSubtotal, decimal DiscountValue, decimal InvoicedSubtotal,
    decimal SettledSubtotal, decimal Difference, string MatchStatus, DateOnly? LastReceiptDate, DateOnly? LastInvoiceDate, int OpenDiscrepancies,
    decimal DirectSubtotal = 0);

/// <summary>Counts and values of the whole filtered set (not just the page). Values are absolute differences before VAT.</summary>
public sealed record PoMatchSummary(int Total, int OverInvoiced, decimal OverInvoicedValue, int Uninvoiced, decimal UninvoicedValue, int WaitingGoods, int Matched);

public sealed record PoMatchPage(PoMatchSummary Summary, PagedResult<PoMatchListItem> Page);

/// <summary>
/// InvoicedQuantity / InvoicedAmount: what posted invoices matched to this line (invoice lines matched by the user, quantity in the order's unit).
/// DirectQuantity (V119, AQ-04-01): delivered straight to site and confirmed by the site – delivered like a receipt.
/// </summary>
public sealed record PoMatchLine(long Id, int LineNo, string MaterialCode, string MaterialName, string UomCode, decimal Quantity, decimal ReceivedQuantity,
    decimal ReturnedQuantity, decimal UnitPrice, decimal OrderedAmount, decimal InvoicedQuantity, decimal InvoicedAmount, decimal DirectQuantity = 0)
{
    public decimal NetQuantity => ReceivedQuantity - ReturnedQuantity;
    /// <summary>Delivered: received net of returns + confirmed drop-ship.</summary>
    public decimal DeliveredQuantity => NetQuantity + DirectQuantity;
    public decimal ReceivedAmount => Math.Round(DeliveredQuantity * UnitPrice, 4);
    public decimal RemainingQuantity => Math.Max(0, Quantity - DeliveredQuantity);
    /// <summary>Billed (by matched invoice lines) beyond what was delivered (received net of returns + confirmed drop-ship).</summary>
    public decimal OverInvoicedQuantity => Math.Max(0, InvoicedQuantity - DeliveredQuantity);
}

/// <summary>Goods receipt or return to supplier of the order; Value is signed (returns negative) at order prices.</summary>
public sealed record PoMatchStockDoc(long Id, string DocNo, string DocType, DateOnly DocDate, string Status, decimal Value);

/// <summary>LineCount: lines entered from the invoice; MatchedAmount: part of the goods amount matched to order lines.</summary>
public sealed record PoMatchInvoice(long Id, string InvoiceLabel, DateOnly InvoiceDate, string Status, decimal SubtotalAmount, decimal VatAmount, decimal TotalAmount,
    decimal PaidAmount, int LineCount, decimal MatchedAmount)
{
    public decimal UnmatchedAmount => SubtotalAmount - MatchedAmount;
}

public sealed record PoMatchDiscrepancy(long Id, string DiscrepancyNo, DateOnly RecordDate, string Status, decimal DiscountAmount);

public sealed record PoMatchDetail(PoMatchListItem Head)
{
    public IReadOnlyList<PoMatchLine> Lines { get; init; } = [];
    public IReadOnlyList<PoMatchStockDoc> StockDocuments { get; init; } = [];
    public IReadOnlyList<PoMatchInvoice> Invoices { get; init; } = [];
    public IReadOnlyList<PoMatchDiscrepancy> Discrepancies { get; init; } = [];
    /// <summary>Goods amount of posted invoices not matched to any order line (header-only invoices, unmatched or discount lines).</summary>
    public decimal UnmatchedInvoicedAmount => Invoices.Where(i => i.Status == "POSTED").Sum(i => i.UnmatchedAmount);
}

public interface IPoMatchRepository
{
    Task<PoMatchPage> ListAsync(long tenantId, long companyId, PoMatchQuery q, ProjectScope scope, long userId);
    Task<PoMatchDetail?> GetAsync(long tenantId, long companyId, long poId);
}

/// <summary>
/// Three-way match of purchase orders: ordered – received (net of returns and agreed discounts) – invoiced. Read-only: fixing a mismatch is done where it
/// belongs (supplier invoice, receipt, return, discrepancy). Buyers (order view) and payables accountants (payable view) both use it, within their project scope.
/// </summary>
public sealed class PoMatchService(IPoMatchRepository repo, ICurrentUser me, IAuthorizationService authz)
{
    private async Task<string> ViewPermissionAsync()
    {
        if (await authz.HasPermissionAsync(Permissions.Purchase.OrderView)) return Permissions.Purchase.OrderView;
        await authz.EnsurePermissionAsync(Permissions.Finance.PayableView);
        return Permissions.Finance.PayableView;
    }

    public async Task<PoMatchPage> ListAsync(PoMatchQuery q)
    {
        var permission = await ViewPermissionAsync();
        if (q.Status is not null && !PoMatchStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái đối chiếu không hợp lệ.");
        var scope = await authz.GetProjectScopeAsync(permission);
        return await repo.ListAsync(me.TenantId, me.CompanyId, q, scope, me.UserId);
    }

    public async Task<PoMatchDetail> GetAsync(long poId)
    {
        var permission = await ViewPermissionAsync();
        var d = await repo.GetAsync(me.TenantId, me.CompanyId, poId) ?? throw new NotFoundException("Đơn mua hàng", poId);
        await authz.EnsureProjectAccessAsync(d.Head.ProjectId, permission);
        return d;
    }
}
