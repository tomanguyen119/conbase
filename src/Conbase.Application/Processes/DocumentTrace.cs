using Conbase.Application.Abstractions;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Processes;

/// <summary>A link between two document types through a foreign key that exists in the schema (SQL in DocumentTraceRepository, keyed by <see cref="Key"/>).</summary>
public sealed record TraceRuleDef(string Key, string From, string To, string Label);

/// <summary>How a document type is shown and who may see it.</summary>
/// <param name="ViewPermissions">Any one of them, with the document's project in that permission's data scope, lets the user see the document.</param>
/// <param name="Route">Web page of the document; "{id}" is replaced by its id.</param>
public sealed record TraceTypeDef(string Type, string Label, string[] ViewPermissions, string Route);

public static class TraceCatalog
{
    public const int MaxDepth = 4;
    public const int MaxNodes = 200;

    public static readonly IReadOnlyList<TraceTypeDef> Types =
    [
        new(TraceTypes.PurchaseRequest, "Đề nghị mua / cấp vật tư", [Permissions.Purchase.RequestView], "/purchase-requests/{id}"),
        new(TraceTypes.Rfq, "Yêu cầu báo giá", [Permissions.Rfq.View], "/rfqs/{id}"),
        new(TraceTypes.PurchaseOrder, "Đơn hàng", [Permissions.Purchase.OrderView], "/purchase-orders/{id}"),
        new(TraceTypes.StockDocument, "Chứng từ kho", [Permissions.Inventory.StockView], "/stock-documents/{id}"),
        new(TraceTypes.ApInvoice, "Hóa đơn mua vào", [Permissions.Finance.PayableView], "/ap-invoices/{id}"),
        new(TraceTypes.SupplierPayment, "Đề nghị thanh toán NCC", [Permissions.Purchase.OrderView, Permissions.Finance.PayableView], "/supplier-payments/{id}"),
        new(TraceTypes.PaymentOrder, "Lệnh chi", [Permissions.Payment.PlanView], "/payment-orders"),
        new(TraceTypes.Contract, "Hợp đồng", [Permissions.Contract.View], "/contracts/{id}"),
        new(TraceTypes.Acceptance, "Nghiệm thu", [Permissions.Acceptance.View], "/acceptances/{id}"),
        new(TraceTypes.PaymentClaim, "Hồ sơ thanh toán", [Permissions.Acceptance.ClaimView], "/payment-claims/{id}"),
        new(TraceTypes.ArInvoice, "Hóa đơn bán ra", [Permissions.Finance.ReceivableView], "/ar-invoices/{id}"),
        new(TraceTypes.ReceiptVoucher, "Phiếu thu", [Permissions.Finance.ReceivableView], "/receipt-vouchers/{id}"),
    ];

    public static readonly IReadOnlyList<TraceRuleDef> Rules =
    [
        new("PR_RFQ", TraceTypes.PurchaseRequest, TraceTypes.Rfq, "hỏi giá"),
        new("PR_PO", TraceTypes.PurchaseRequest, TraceTypes.PurchaseOrder, "đặt hàng"),
        new("PR_STOCK", TraceTypes.PurchaseRequest, TraceTypes.StockDocument, "xuất cấp vật tư"),
        new("RFQ_PO", TraceTypes.Rfq, TraceTypes.PurchaseOrder, "chọn NCC → đơn hàng"),
        new("CONTRACT_PO", TraceTypes.Contract, TraceTypes.PurchaseOrder, "đơn theo hợp đồng"),
        new("PO_STOCK", TraceTypes.PurchaseOrder, TraceTypes.StockDocument, "nhập / trả hàng"),
        new("PO_APINV", TraceTypes.PurchaseOrder, TraceTypes.ApInvoice, "hóa đơn"),
        new("STOCK_APINV", TraceTypes.StockDocument, TraceTypes.ApInvoice, "hóa đơn của hàng nhận"),
        new("PO_SPR", TraceTypes.PurchaseOrder, TraceTypes.SupplierPayment, "đề nghị thanh toán"),
        new("APINV_SPR", TraceTypes.ApInvoice, TraceTypes.SupplierPayment, "đề nghị thanh toán"),
        new("SPR_PAYORD", TraceTypes.SupplierPayment, TraceTypes.PaymentOrder, "lệnh chi"),
        new("APINV_PAYORD", TraceTypes.ApInvoice, TraceTypes.PaymentOrder, "lệnh chi"),
        new("CONTRACT_ACCEPT", TraceTypes.Contract, TraceTypes.Acceptance, "nghiệm thu"),
        new("CONTRACT_CLAIM", TraceTypes.Contract, TraceTypes.PaymentClaim, "hồ sơ thanh toán"),
        new("ACCEPT_CLAIM", TraceTypes.Acceptance, TraceTypes.PaymentClaim, "hồ sơ thanh toán"),
        new("CLAIM_ARINV", TraceTypes.PaymentClaim, TraceTypes.ArInvoice, "hóa đơn bán ra"),
        new("CLAIM_APINV", TraceTypes.PaymentClaim, TraceTypes.ApInvoice, "hóa đơn thầu phụ"),
        new("CLAIM_RV", TraceTypes.PaymentClaim, TraceTypes.ReceiptVoucher, "phiếu thu"),
        new("ARINV_RV", TraceTypes.ArInvoice, TraceTypes.ReceiptVoucher, "phiếu thu"),
        new("CLAIM_PAYORD", TraceTypes.PaymentClaim, TraceTypes.PaymentOrder, "lệnh chi"),
    ];

    public static TraceTypeDef? Type(string type) => Types.FirstOrDefault(t => t.Type == type);
}

public sealed record TraceLinkRow(long FromId, long ToId);

/// <param name="InScope">The document's project is in the data scope passed to the query (always true for company-level documents).</param>
public sealed record TraceNodeRow(long Id, string DocNo, string Status, decimal? Amount, string? CurrencyCode, DateOnly? DocDate, string? ProjectCode, bool InScope);

public interface IDocumentTraceRepository
{
    bool HasRule(string rule);
    bool HasType(string type);
    /// <summary>Documents linked by <paramref name="rule"/>: forward = from the rule's From type (ids) to its To type; backward = the other way.</summary>
    Task<IReadOnlyList<TraceLinkRow>> LinksAsync(string rule, bool forward, long tenantId, long companyId, IReadOnlyCollection<long> ids);
    Task<IReadOnlyList<TraceNodeRow>> NodesAsync(string type, long tenantId, long companyId, IReadOnlyCollection<long> ids, ProjectScope scope, long userId);
}

/// <param name="Key">Opaque key of the node in this answer (document type and id only for documents the user may see).</param>
/// <param name="Visible">False = "không có quyền xem": type, number, status, amount and link are withheld.</param>
/// <param name="Depth">Distance from the start document; negative = before it (upstream), positive = after it.</param>
public sealed record TraceNode(string Key, bool Visible, string? DocType, string? TypeLabel, long? Id, string Title, string? DocNo, string? Status, decimal? Amount,
    string? CurrencyCode, DateOnly? DocDate, string? ProjectCode, string? Route, int Depth, bool IsStart);

public sealed record TraceEdge(string From, string To, string? Label);

public sealed record DocumentTraceResult(string DocType, long Id, IReadOnlyList<TraceNode> Nodes, IReadOnlyList<TraceEdge> Edges, bool Truncated, int MaxDepth, int MaxNodes);

/// <summary>
/// Level 4: the real chain of documents around one document, through existing foreign keys only. Walks backwards (what it came from) and forwards (what
/// came after it) at most <see cref="TraceCatalog.MaxDepth"/> links and <see cref="TraceCatalog.MaxNodes"/> documents. Each document is shown only when the
/// user holds a view permission of its type with its project in that permission's data scope; any other document is a placeholder without number or
/// amount. The start document itself must be visible (otherwise 404, as its own page would answer).
/// </summary>
public sealed class DocumentTraceService(IDocumentTraceRepository repo, IAuthorizationService authz, ICurrentUser me)
{
    private sealed record Found(string Type, long Id, int Depth);

    public async Task<DocumentTraceResult> TraceAsync(string docType, long id)
    {
        var type = TraceCatalog.Type(docType ?? "") ?? throw ValidationException.For("docType", "Loại chứng từ không hỗ trợ truy vết.");
        if (id <= 0) throw new NotFoundException(type.Label, id);
        var visible = new Dictionary<string, Dictionary<long, TraceNodeRow>>();

        // the start document: must exist in this company and be visible to the caller
        var start = await VisibleRowsAsync(type, [id]);
        if (!start.TryGetValue(id, out var startRow) || !startRow.InScope) throw new NotFoundException(type.Label, id);

        var nodes = new Dictionary<(string, long), Found> { [(type.Type, id)] = new Found(type.Type, id, 0) };
        var edges = new HashSet<(string FromType, long FromId, string ToType, long ToId, string Label)>();
        var truncated = false;
        foreach (var forward in new[] { true, false })
        {
            var frontier = new List<Found> { nodes[(type.Type, id)] };
            for (var depth = 1; depth <= TraceCatalog.MaxDepth && frontier.Count > 0; depth++)
            {
                var next = new List<Found>();
                foreach (var group in frontier.GroupBy(f => f.Type))
                {
                    var ids = group.Select(g => g.Id).Distinct().ToList();
                    foreach (var rule in TraceCatalog.Rules.Where(r => (forward ? r.From : r.To) == group.Key))
                    {
                        var otherType = forward ? rule.To : rule.From;
                        foreach (var link in await repo.LinksAsync(rule.Key, forward, me.TenantId, me.CompanyId, ids))
                        {
                            var (fromId, toId) = (link.FromId, link.ToId);
                            var otherId = forward ? toId : fromId;
                            if (!nodes.ContainsKey((otherType, otherId)))
                            {
                                if (nodes.Count >= TraceCatalog.MaxNodes) { truncated = true; continue; }
                                var f = new Found(otherType, otherId, forward ? depth : -depth);
                                nodes[(otherType, otherId)] = f;
                                next.Add(f);
                            }
                            edges.Add((rule.From, fromId, rule.To, toId, rule.Label));
                        }
                    }
                }
                frontier = next;
            }
            if (frontier.Count > 0 && nodes.Count < TraceCatalog.MaxNodes)
            {
                // documents at the depth limit may lead further: say so when one of them has a further link
                foreach (var group in frontier.GroupBy(f => f.Type))
                    foreach (var rule in TraceCatalog.Rules.Where(r => (forward ? r.From : r.To) == group.Key))
                        if ((await repo.LinksAsync(rule.Key, forward, me.TenantId, me.CompanyId, group.Select(g => g.Id).Distinct().ToList()))
                            .Any(l => !nodes.ContainsKey((forward ? rule.To : rule.From, forward ? l.ToId : l.FromId)))) truncated = true;
            }
        }

        // per-type visibility: view permission + data scope of that permission
        foreach (var group in nodes.Values.GroupBy(n => n.Type))
            visible[group.Key] = await VisibleRowsAsync(TraceCatalog.Type(group.Key)!, group.Select(n => n.Id).ToList());

        var keys = new Dictionary<(string, long), string>();
        var hidden = 0;
        var result = new List<TraceNode>();
        foreach (var n in nodes.Values.OrderBy(n => n.Depth).ThenBy(n => n.Type).ThenBy(n => n.Id))
        {
            var def = TraceCatalog.Type(n.Type)!;
            if (visible[n.Type].TryGetValue(n.Id, out var row) && row.InScope)
            {
                var key = $"{n.Type}:{n.Id}";
                keys[(n.Type, n.Id)] = key;
                result.Add(new TraceNode(key, true, n.Type, def.Label, n.Id, $"{def.Label} {row.DocNo}", row.DocNo, row.Status, row.Amount, row.CurrencyCode,
                    row.DocDate, row.ProjectCode, def.Route.Replace("{id}", n.Id.ToString()), n.Depth, n.Depth == 0 && n.Type == type.Type && n.Id == id));
            }
            else
            {
                var key = $"hidden-{++hidden}";
                keys[(n.Type, n.Id)] = key;
                result.Add(new TraceNode(key, false, null, null, null, "Không có quyền xem", null, null, null, null, null, null, null, n.Depth, false));
            }
        }
        var edgeList = edges
            .Where(e => keys.ContainsKey((e.FromType, e.FromId)) && keys.ContainsKey((e.ToType, e.ToId)))
            .Select(e =>
            {
                var from = keys[(e.FromType, e.FromId)];
                var to = keys[(e.ToType, e.ToId)];
                // a link that touches a hidden document does not say what kind of link it is
                var label = from.StartsWith("hidden-", StringComparison.Ordinal) || to.StartsWith("hidden-", StringComparison.Ordinal) ? null : e.Label;
                return new TraceEdge(from, to, label);
            })
            .Distinct()
            .ToList();
        return new DocumentTraceResult(type.Type, id, result, edgeList, truncated, TraceCatalog.MaxDepth, TraceCatalog.MaxNodes);
    }

    /// <summary>Rows of the documents (existing in the caller's tenant and company); InScope = visible under at least one view permission the user holds.</summary>
    private async Task<Dictionary<long, TraceNodeRow>> VisibleRowsAsync(TraceTypeDef type, IReadOnlyCollection<long> ids)
    {
        var rows = new Dictionary<long, TraceNodeRow>();
        // no view permission at all: nothing is read and every document of the type stays hidden
        foreach (var permission in type.ViewPermissions)
        {
            if (!await authz.HasPermissionAsync(permission)) continue;
            var scope = await authz.GetProjectScopeAsync(permission);
            foreach (var chunk in ids.Chunk(500))
                foreach (var r in await repo.NodesAsync(type.Type, me.TenantId, me.CompanyId, chunk, scope, me.UserId))
                    if (!rows.TryGetValue(r.Id, out var prev) || (!prev.InScope && r.InScope)) rows[r.Id] = r;
        }
        return rows;
    }
}
