using Conbase.Application.Abstractions;
using Conbase.Application.Processes;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;

namespace Conbase.Infrastructure.Repositories;

/// <summary>
/// Document chain (level 4) through the foreign keys that exist in the schema. Every query is a fixed text chosen by a rule / type key of
/// <see cref="TraceCatalog"/>; ids are bound as parameters. Both ends of a link are restricted to the caller's tenant and company and to live documents.
/// </summary>
public sealed class DocumentTraceRepository(IDbSession db) : RepositoryBase(db), IDocumentTraceRepository
{
    // each query returns (FromId, ToId) of the rule's From type → To type
    private static readonly IReadOnlyDictionary<string, string> Links = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["PR_RFQ"] = """
            SELECT r.PurchaseRequestId AS FromId, r.Id AS ToId FROM pur.Rfq r JOIN pur.PurchaseRequest pr ON pr.Id = r.PurchaseRequestId
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0 AND pr.TenantId = @tenantId AND pr.CompanyId = @companyId AND pr.IsDeleted = 0
            """,
        ["PR_PO"] = """
            SELECT rl.PrId AS FromId, ol.PoId AS ToId FROM pur.PurchaseOrderLine ol JOIN pur.PurchaseRequestLine rl ON rl.Id = ol.PrLineId
            JOIN pur.PurchaseOrder po ON po.Id = ol.PoId JOIN pur.PurchaseRequest pr ON pr.Id = rl.PrId
            WHERE po.TenantId = @tenantId AND po.CompanyId = @companyId AND po.IsDeleted = 0 AND pr.TenantId = @tenantId AND pr.CompanyId = @companyId AND pr.IsDeleted = 0
            """,
        ["PR_STOCK"] = """
            SELECT d.PurchaseRequestId AS FromId, d.Id AS ToId FROM inv.StockDocument d JOIN pur.PurchaseRequest pr ON pr.Id = d.PurchaseRequestId
            WHERE d.TenantId = @tenantId AND d.CompanyId = @companyId AND d.IsDeleted = 0 AND pr.TenantId = @tenantId AND pr.CompanyId = @companyId AND pr.IsDeleted = 0
            """,
        ["RFQ_PO"] = """
            SELECT a.RfqId AS FromId, po.Id AS ToId FROM pur.PurchaseOrder po JOIN pur.RfqAward a ON a.Id = po.RfqAwardId JOIN pur.Rfq r ON r.Id = a.RfqId
            WHERE po.TenantId = @tenantId AND po.CompanyId = @companyId AND po.IsDeleted = 0 AND r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0
            """,
        ["CONTRACT_PO"] = """
            SELECT po.ContractId AS FromId, po.Id AS ToId FROM pur.PurchaseOrder po JOIN ctr.Contract c ON c.Id = po.ContractId
            WHERE po.TenantId = @tenantId AND po.CompanyId = @companyId AND po.IsDeleted = 0 AND c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.IsDeleted = 0
            """,
        ["PO_STOCK"] = """
            SELECT d.PoId AS FromId, d.Id AS ToId FROM inv.StockDocument d JOIN pur.PurchaseOrder po ON po.Id = d.PoId
            WHERE d.TenantId = @tenantId AND d.CompanyId = @companyId AND d.IsDeleted = 0 AND po.TenantId = @tenantId AND po.CompanyId = @companyId AND po.IsDeleted = 0
            """,
        ["PO_APINV"] = """
            SELECT i.PoId AS FromId, i.Id AS ToId FROM fin.ApInvoice i JOIN pur.PurchaseOrder po ON po.Id = i.PoId
            WHERE i.TenantId = @tenantId AND i.CompanyId = @companyId AND i.IsDeleted = 0 AND po.TenantId = @tenantId AND po.CompanyId = @companyId AND po.IsDeleted = 0
            """,
        // an invoice of a receipt: recorded on the invoice, or matched to a PO line the receipt received
        ["STOCK_APINV"] = """
            SELECT i.StockDocumentId AS FromId, i.Id AS ToId FROM fin.ApInvoice i JOIN inv.StockDocument d ON d.Id = i.StockDocumentId
            WHERE i.TenantId = @tenantId AND i.CompanyId = @companyId AND i.IsDeleted = 0 AND d.TenantId = @tenantId AND d.CompanyId = @companyId AND d.IsDeleted = 0
            UNION
            SELECT d.Id AS FromId, i.Id AS ToId FROM inv.StockDocument d JOIN inv.StockDocumentLine sl ON sl.DocumentId = d.Id
            JOIN fin.ApInvoiceLineMatch m ON m.PoLineId = sl.PoLineId JOIN fin.ApInvoiceLine il ON il.Id = m.InvoiceLineId JOIN fin.ApInvoice i ON i.Id = il.ApInvoiceId
            WHERE d.TenantId = @tenantId AND d.CompanyId = @companyId AND d.IsDeleted = 0 AND d.DocType = N'RECEIPT' AND d.Status = N'POSTED'
              AND i.TenantId = @tenantId AND i.CompanyId = @companyId AND i.IsDeleted = 0
            """,
        ["PO_SPR"] = """
            SELECT r.PoId AS FromId, r.Id AS ToId FROM fin.SupplierPaymentRequest r JOIN pur.PurchaseOrder po ON po.Id = r.PoId
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0 AND po.TenantId = @tenantId AND po.CompanyId = @companyId AND po.IsDeleted = 0
            """,
        ["APINV_SPR"] = """
            SELECT py.ApInvoiceId AS FromId, r.Id AS ToId FROM fin.SupplierPaymentRequest r JOIN fin.SupplierPaymentRequestItem it ON it.RequestId = r.Id
            JOIN fin.Payable py ON py.Id = it.PayableId JOIN fin.ApInvoice i ON i.Id = py.ApInvoiceId
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0 AND py.IsDeleted = 0
              AND i.TenantId = @tenantId AND i.CompanyId = @companyId AND i.IsDeleted = 0
            UNION
            SELECT py.ApInvoiceId AS FromId, r.Id AS ToId FROM fin.SupplierPaymentRequest r JOIN fin.Payable py ON py.Id = r.PayableId JOIN fin.ApInvoice i ON i.Id = py.ApInvoiceId
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0 AND py.IsDeleted = 0
              AND i.TenantId = @tenantId AND i.CompanyId = @companyId AND i.IsDeleted = 0
            """,
        // payment orders of the request: of its own payable (advance / settlement), of the payables it lists, or of a payable it created
        ["SPR_PAYORD"] = """
            SELECT r.Id AS FromId, o.Id AS ToId FROM fin.SupplierPaymentRequest r JOIN pay.PaymentOrder o ON o.PayableId = r.PayableId
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0 AND o.TenantId = @tenantId AND o.CompanyId = @companyId AND o.IsDeleted = 0
            UNION
            SELECT r.Id AS FromId, o.Id AS ToId FROM fin.SupplierPaymentRequest r JOIN fin.SupplierPaymentRequestItem it ON it.RequestId = r.Id
            JOIN pay.PaymentOrder o ON o.PayableId = it.PayableId
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0 AND o.TenantId = @tenantId AND o.CompanyId = @companyId AND o.IsDeleted = 0
            UNION
            SELECT r.Id AS FromId, o.Id AS ToId FROM fin.SupplierPaymentRequest r JOIN fin.Payable py ON py.SupplierPaymentRequestId = r.Id
            JOIN pay.PaymentOrder o ON o.PayableId = py.Id
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0 AND py.IsDeleted = 0
              AND o.TenantId = @tenantId AND o.CompanyId = @companyId AND o.IsDeleted = 0
            """,
        ["APINV_PAYORD"] = """
            SELECT py.ApInvoiceId AS FromId, o.Id AS ToId FROM pay.PaymentOrder o JOIN fin.Payable py ON py.Id = o.PayableId JOIN fin.ApInvoice i ON i.Id = py.ApInvoiceId
            WHERE o.TenantId = @tenantId AND o.CompanyId = @companyId AND o.IsDeleted = 0 AND py.IsDeleted = 0
              AND i.TenantId = @tenantId AND i.CompanyId = @companyId AND i.IsDeleted = 0
            """,
        ["CONTRACT_ACCEPT"] = """
            SELECT a.ContractId AS FromId, a.Id AS ToId FROM acp.Acceptance a JOIN ctr.Contract c ON c.Id = a.ContractId
            WHERE a.TenantId = @tenantId AND a.CompanyId = @companyId AND a.IsDeleted = 0 AND c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.IsDeleted = 0
            """,
        ["CONTRACT_CLAIM"] = """
            SELECT pc.ContractId AS FromId, pc.Id AS ToId FROM acp.PaymentClaim pc JOIN ctr.Contract c ON c.Id = pc.ContractId
            WHERE pc.TenantId = @tenantId AND pc.CompanyId = @companyId AND pc.IsDeleted = 0 AND c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.IsDeleted = 0
            """,
        ["ACCEPT_CLAIM"] = """
            SELECT ca.AcceptanceId AS FromId, ca.ClaimId AS ToId FROM acp.PaymentClaimAcceptance ca
            JOIN acp.PaymentClaim pc ON pc.Id = ca.ClaimId JOIN acp.Acceptance a ON a.Id = ca.AcceptanceId
            WHERE pc.TenantId = @tenantId AND pc.CompanyId = @companyId AND pc.IsDeleted = 0 AND a.TenantId = @tenantId AND a.CompanyId = @companyId AND a.IsDeleted = 0
            """,
        ["CLAIM_ARINV"] = """
            SELECT i.PaymentClaimId AS FromId, i.Id AS ToId FROM fin.ArInvoice i JOIN acp.PaymentClaim pc ON pc.Id = i.PaymentClaimId
            WHERE i.TenantId = @tenantId AND i.CompanyId = @companyId AND i.IsDeleted = 0 AND pc.TenantId = @tenantId AND pc.CompanyId = @companyId AND pc.IsDeleted = 0
            """,
        ["CLAIM_APINV"] = """
            SELECT i.PaymentClaimId AS FromId, i.Id AS ToId FROM fin.ApInvoice i JOIN acp.PaymentClaim pc ON pc.Id = i.PaymentClaimId
            WHERE i.TenantId = @tenantId AND i.CompanyId = @companyId AND i.IsDeleted = 0 AND pc.TenantId = @tenantId AND pc.CompanyId = @companyId AND pc.IsDeleted = 0
            """,
        ["CLAIM_RV"] = """
            SELECT rc.PaymentClaimId AS FromId, v.Id AS ToId FROM pay.ReceiptVoucher v JOIN pay.ReceiptAllocation al ON al.VoucherId = v.Id
            JOIN fin.Receivable rc ON rc.Id = al.ReceivableId JOIN acp.PaymentClaim pc ON pc.Id = rc.PaymentClaimId
            WHERE v.TenantId = @tenantId AND v.CompanyId = @companyId AND v.IsDeleted = 0 AND rc.IsDeleted = 0
              AND pc.TenantId = @tenantId AND pc.CompanyId = @companyId AND pc.IsDeleted = 0
            """,
        ["ARINV_RV"] = """
            SELECT rc.ArInvoiceId AS FromId, v.Id AS ToId FROM pay.ReceiptVoucher v JOIN pay.ReceiptAllocation al ON al.VoucherId = v.Id
            JOIN fin.Receivable rc ON rc.Id = al.ReceivableId JOIN fin.ArInvoice i ON i.Id = rc.ArInvoiceId
            WHERE v.TenantId = @tenantId AND v.CompanyId = @companyId AND v.IsDeleted = 0 AND rc.IsDeleted = 0
              AND i.TenantId = @tenantId AND i.CompanyId = @companyId AND i.IsDeleted = 0
            """,
        ["CLAIM_PAYORD"] = """
            SELECT py.PaymentClaimId AS FromId, o.Id AS ToId FROM pay.PaymentOrder o JOIN fin.Payable py ON py.Id = o.PayableId
            JOIN acp.PaymentClaim pc ON pc.Id = py.PaymentClaimId
            WHERE o.TenantId = @tenantId AND o.CompanyId = @companyId AND o.IsDeleted = 0 AND py.IsDeleted = 0
              AND pc.TenantId = @tenantId AND pc.CompanyId = @companyId AND pc.IsDeleted = 0
            """,
    };

    private const string Scope = ScopeSql.ProjectPredicate;
    private static string InScope(string predicate) => $"CAST(CASE WHEN {predicate} THEN 1 ELSE 0 END AS bit) AS InScope";
    /// <summary>Documents tied to one project: in scope when the project is live and in the permission's data scope (as their list endpoint).</summary>
    private static readonly string ProjectInScope = InScope($"p.IsDeleted = 0 AND {Scope}");

    // each query returns TraceNodeRow columns for the ids, of the caller's tenant and company
    private static readonly IReadOnlyDictionary<string, string> Nodes = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [TraceTypes.PurchaseRequest] = $"""
            SELECT x.Id, x.PrNo AS DocNo, x.Status, x.EstimatedAmount AS Amount, CAST(NULL AS nvarchar(10)) AS CurrencyCode, x.RequestDate AS DocDate,
                   p.ProjectCode, {ProjectInScope}
            FROM pur.PurchaseRequest x JOIN prj.Project p ON p.Id = x.ProjectId
            WHERE x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0 AND x.Id IN @ids
            """,
        [TraceTypes.Rfq] = $"""
            SELECT x.Id, x.RfqNo AS DocNo, x.Status, CAST(NULL AS decimal(19,4)) AS Amount, cu.CurrencyCode, x.IssueDate AS DocDate, p.ProjectCode, {ProjectInScope}
            FROM pur.Rfq x JOIN prj.Project p ON p.Id = x.ProjectId JOIN core.Currency cu ON cu.Id = x.CurrencyId
            WHERE x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0 AND x.Id IN @ids
            """,
        [TraceTypes.PurchaseOrder] = $"""
            SELECT x.Id, x.PoNo AS DocNo, x.Status, x.TotalAmount AS Amount, cu.CurrencyCode, x.OrderDate AS DocDate, p.ProjectCode, {ProjectInScope}
            FROM pur.PurchaseOrder x JOIN prj.Project p ON p.Id = x.ProjectId JOIN core.Currency cu ON cu.Id = x.CurrencyId
            WHERE x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0 AND x.Id IN @ids
            """,
        [TraceTypes.StockDocument] = $"""
            SELECT x.Id, x.DocNo, x.Status, ISNULL((SELECT SUM(ABS(l.Amount)) FROM inv.StockDocumentLine l WHERE l.DocumentId = x.Id), 0) AS Amount,
                   CAST(NULL AS nvarchar(10)) AS CurrencyCode, x.DocDate, dp.ProjectCode, {InScope($"(w.ProjectId IS NULL OR {Scope})")}
            FROM inv.StockDocument x JOIN inv.Warehouse w ON w.Id = x.WarehouseId LEFT JOIN prj.Project p ON p.Id = w.ProjectId
            LEFT JOIN prj.Project dp ON dp.Id = x.ProjectId
            WHERE x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0 AND x.Id IN @ids
            """,
        [TraceTypes.ApInvoice] = $"""
            SELECT x.Id, x.InvoiceNo AS DocNo, x.Status, x.TotalAmount AS Amount, CAST(NULL AS nvarchar(10)) AS CurrencyCode, x.InvoiceDate AS DocDate,
                   p.ProjectCode, {ProjectInScope}
            FROM fin.ApInvoice x JOIN prj.Project p ON p.Id = x.ProjectId
            WHERE x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0 AND x.Id IN @ids
            """,
        [TraceTypes.SupplierPayment] = $"""
            SELECT x.Id, x.RequestNo AS DocNo, x.Status, x.NetAmount AS Amount, CAST(NULL AS nvarchar(10)) AS CurrencyCode, x.RequestDate AS DocDate,
                   p.ProjectCode, {ProjectInScope}
            FROM fin.SupplierPaymentRequest x JOIN prj.Project p ON p.Id = x.ProjectId
            WHERE x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0 AND x.Id IN @ids
            """,
        // payment orders are company-level (the list needs the permission only)
        [TraceTypes.PaymentOrder] = """
            SELECT x.Id, x.OrderNo AS DocNo, x.Status, x.Amount, CAST(NULL AS nvarchar(10)) AS CurrencyCode, CAST(x.CreatedAt AS date) AS DocDate,
                   p.ProjectCode, CAST(1 AS bit) AS InScope
            FROM pay.PaymentOrder x JOIN fin.Payable py ON py.Id = x.PayableId LEFT JOIN prj.Project p ON p.Id = py.ProjectId
            WHERE x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0 AND x.Id IN @ids
            """,
        [TraceTypes.Contract] = $"""
            SELECT x.Id, x.ContractNo AS DocNo, x.Status, x.CurrentValue AS Amount, cu.CurrencyCode, x.SignedDate AS DocDate, p.ProjectCode, {ProjectInScope}
            FROM ctr.Contract x JOIN prj.Project p ON p.Id = x.ProjectId JOIN core.Currency cu ON cu.Id = x.CurrencyId
            WHERE x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0 AND x.Id IN @ids
            """,
        [TraceTypes.Acceptance] = $"""
            SELECT x.Id, x.AcceptanceNo AS DocNo, x.Status, x.TotalAmount AS Amount, CAST(NULL AS nvarchar(10)) AS CurrencyCode, x.AcceptanceDate AS DocDate,
                   p.ProjectCode, {ProjectInScope}
            FROM acp.Acceptance x JOIN prj.Project p ON p.Id = x.ProjectId
            WHERE x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0 AND x.Id IN @ids
            """,
        [TraceTypes.PaymentClaim] = $"""
            SELECT x.Id, x.ClaimNo AS DocNo, x.Status, x.NetAmount AS Amount, CAST(NULL AS nvarchar(10)) AS CurrencyCode, x.ClaimDate AS DocDate,
                   p.ProjectCode, {ProjectInScope}
            FROM acp.PaymentClaim x JOIN prj.Project p ON p.Id = x.ProjectId
            WHERE x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0 AND x.Id IN @ids
            """,
        [TraceTypes.ArInvoice] = $"""
            SELECT x.Id, x.InvoiceNo AS DocNo, x.Status, x.TotalAmount AS Amount, CAST(NULL AS nvarchar(10)) AS CurrencyCode, x.InvoiceDate AS DocDate,
                   p.ProjectCode, {ProjectInScope}
            FROM fin.ArInvoice x JOIN prj.Project p ON p.Id = x.ProjectId
            WHERE x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0 AND x.Id IN @ids
            """,
        // a receipt voucher is visible when every project it is allocated to is in scope (as ReceiptVoucherRepository)
        [TraceTypes.ReceiptVoucher] = $"""
            SELECT x.Id, x.VoucherNo AS DocNo, x.Status, x.Amount, CAST(NULL AS nvarchar(10)) AS CurrencyCode, x.ReceiptDate AS DocDate,
                   CAST(NULL AS nvarchar(50)) AS ProjectCode,
                   CAST(CASE WHEN NOT EXISTS (SELECT 1 FROM pay.ReceiptAllocation a JOIN fin.Receivable r ON r.Id = a.ReceivableId JOIN prj.Project p ON p.Id = r.ProjectId
                                              WHERE a.VoucherId = x.Id AND CASE WHEN {Scope} THEN 1 ELSE 0 END = 0) THEN 1 ELSE 0 END AS bit) AS InScope
            FROM pay.ReceiptVoucher x
            WHERE x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0 AND x.Id IN @ids
            """,
    };

    public static IReadOnlyCollection<string> AllSql => Links.Values.Concat(Nodes.Values).ToList();

    public bool HasRule(string rule) => Links.ContainsKey(rule);
    public bool HasType(string type) => Nodes.ContainsKey(type);

    public async Task<IReadOnlyList<TraceLinkRow>> LinksAsync(string rule, bool forward, long tenantId, long companyId, IReadOnlyCollection<long> ids)
    {
        if (ids.Count == 0 || !Links.TryGetValue(rule, out var sql)) return [];
        var column = forward ? "FromId" : "ToId";
        return (await QueryAsync<TraceLinkRow>($"SELECT DISTINCT q.FromId, q.ToId FROM ({sql}) q WHERE q.{column} IN @ids", new { tenantId, companyId, ids })).ToList();
    }

    public async Task<IReadOnlyList<TraceNodeRow>> NodesAsync(string type, long tenantId, long companyId, IReadOnlyCollection<long> ids, ProjectScope scope, long userId)
    {
        if (ids.Count == 0 || !Nodes.TryGetValue(type, out var sql)) return [];
        return (await QueryAsync<TraceNodeRow>(sql, ScopeSql.Params(scope, userId, new { tenantId, companyId, ids }))).ToList();
    }
}
