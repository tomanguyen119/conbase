using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using IInventoryRepository = Conbase.Application.Inventory.IInventoryRepository;
using WarehouseRow = Conbase.Application.Inventory.WarehouseRow;
using Conbase.Application.Rfqs;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Purchasing;

public sealed class PrQuery : ListQuery
{
    public long? ProjectId { get; set; }
    /// <summary>W2-04: PURCHASE (đề nghị mua) / STOCK_ISSUE (đề nghị cấp vật tư từ kho); null = cả hai.</summary>
    public string? RequestType { get; set; }
}

/// <summary>
/// W2-04 (V111): a material request either asks to BUY (PURCHASE – RFQ / purchase order / purchase plan) or to be SUPPLIED FROM A WAREHOUSE
/// (STOCK_ISSUE – kho cấp SupplyWarehouseId). A stock-issue request goes through the same PURCHASE_REQUEST approval; once approved it reserves stock at
/// its warehouse (inv.StockBalance.ReservedQuantity), issues reference its lines, it closes when everything was issued and releases what it still holds
/// when it is cancelled or closed by hand. It never turns into an order.
/// </summary>
public static class PrRequestType
{
    public const string Purchase = "PURCHASE", StockIssue = "STOCK_ISSUE";
    public static readonly string[] All = [Purchase, StockIssue];
}

/// <summary>
/// W2-04: a stock-issue line whose BOQ item has a material norm (est.BoqItemResource of the material, in its base unit) × the item's quantity, and the
/// material already issued to that BOQ item (posted issues − returns) plus still requested (open stock-issue requests, this one included) exceeds it.
/// A warning only – nothing is blocked.
/// </summary>
public sealed record PrNormWarning(int LineNo, string MaterialCode, string MaterialName, string UomCode, string BoqItemNo, decimal NormQuantity,
    decimal IssuedQuantity, decimal RequestedQuantity)
{
    public decimal TotalQuantity => IssuedQuantity + RequestedQuantity;
    public decimal ExcessQuantity => TotalQuantity - NormQuantity;
}

/// <summary>W2-04: a line of a stock-issue request as the issue posting and the reservation see it (base unit).</summary>
public sealed record PrIssueLineRow(long Id, long PrId, int LineNo, long MaterialId, decimal Quantity, decimal IssuedQuantity, decimal StockReservedQuantity,
    long? BoqItemId, long? CostCodeId)
{
    public decimal Remaining => Quantity - IssuedQuantity;
}

public sealed record PrListItem(long Id, string PrNo, long ProjectId, string ProjectCode, string ProjectName, DateOnly RequestDate, DateOnly? RequiredDate,
    string RequestedByName, decimal EstimatedAmount, int Lines, string Status, string RequestType = PrRequestType.Purchase);

/// <summary>ReservedQuantity = quantity on purchase orders that are not cancelled (drafts included), OrderedQuantity = on approved POs.</summary>
public sealed record PrLineDto(long Id, int LineNo, long MaterialId, string MaterialCode, string MaterialName, string? Description, long UomId, string UomCode,
    decimal Quantity, decimal EstimatedUnitPrice, decimal EstimatedAmount, long? BoqItemId, string? BoqItemNo, long? CostCodeId, string? CostCode,
    DateOnly? RequiredDate, decimal OrderedQuantity, decimal ReservedQuantity, decimal RemainingQuantity,
    /// <summary>W2-04 (stock-issue requests): issued from the supply warehouse, and still reserved there for the line.</summary>
    decimal IssuedQuantity = 0, decimal StockReservedQuantity = 0);

public sealed record LinkedDocument(long Id, string No, string Title, string Status, decimal? Amount);

public sealed record PrDetail(long Id, string PrNo, long ProjectId, string ProjectCode, string ProjectName, DateOnly RequestDate, DateOnly? RequiredDate,
    long RequestedBy, string RequestedByName, string? Purpose, decimal EstimatedAmount, long? WorkflowInstanceId, string Status, string RowVersion,
    DateTime CreatedAt, IReadOnlyList<PrLineDto> Lines, IReadOnlyList<LinkedDocument> Rfqs, IReadOnlyList<LinkedDocument> PurchaseOrders)
{
    /// <summary>W2-04: PURCHASE / STOCK_ISSUE, the supply warehouse of a stock-issue request and the WBS item receiving the material.</summary>
    public string RequestType { get; init; } = PrRequestType.Purchase;
    public long? SupplyWarehouseId { get; init; }
    public string? SupplyWarehouseCode { get; init; }
    public string? SupplyWarehouseName { get; init; }
    public long? WbsItemId { get; init; }
    public string? WbsCode { get; init; }
    /// <summary>W2-04: stock documents issued against the request (drafts included).</summary>
    public IReadOnlyList<LinkedDocument> StockIssues { get; init; } = [];
    /// <summary>W2-04: BOQ norm exceeded (warning, not blocking).</summary>
    public IReadOnlyList<PrNormWarning> NormWarnings { get; init; } = [];
}

public sealed record PrLineInput(long MaterialId, string? Description, decimal Quantity, decimal? EstimatedUnitPrice, long? BoqItemId, long? CostCodeId,
    DateOnly? RequiredDate);
public sealed record PrInput(long ProjectId, DateOnly? RequestDate, DateOnly? RequiredDate, string? Purpose, IReadOnlyList<PrLineInput> Lines, string? RowVersion = null,
    string? RequestType = null, long? SupplyWarehouseId = null, long? WbsItemId = null);
public sealed record PrRfqInput(string Title, DateTime DeadlineAt, string CurrencyCode, string? DeliveryLocation, string? Terms, IReadOnlyList<long>? LineIds);

/// <summary>BAD-023: a stock-issue request line short of reserved stock, and what the document just brought in of its material (base unit).</summary>
public sealed record StockIssueShortfall(long PrId, string PrNo, long RequestedBy, string MaterialCode, string MaterialName, decimal Shortfall, decimal Received);

public sealed record PrHeadRow(long Id, long TenantId, long CompanyId, string PrNo, long ProjectId, long RequestedBy, decimal EstimatedAmount, string Status,
    string RequestType = PrRequestType.Purchase, long? SupplyWarehouseId = null, long? WbsItemId = null)
{
    public bool IsStockIssue => RequestType == PrRequestType.StockIssue;
}
public sealed record PrLineRemaining(long Id, long PrId, long MaterialId, long UomId, string Description, decimal Quantity, decimal Reserved, long? BoqItemId, long? CostCodeId);
public sealed record CleanPrLine(long MaterialId, string Description, long UomId, decimal Quantity, decimal EstimatedUnitPrice, long? BoqItemId, long? CostCodeId,
    DateOnly? RequiredDate);

public interface IPurchaseRequestRepository
{
    Task<PagedResult<PrListItem>> ListAsync(long tenantId, long companyId, PrQuery q, ProjectScope scope, long userId);
    Task<PrHeadRow?> GetHeadAsync(long tenantId, long companyId, long id, bool forUpdate = false);
    Task<PrHeadRow?> GetHeadByIdAsync(long tenantId, long id);
    Task<PrDetail?> GetAsync(long tenantId, long id);
    Task<MaterialRef?> MaterialAsync(long tenantId, long materialId);
    Task<decimal?> LatestPriceAsync(long tenantId, long materialId);
    /// <summary>BOQ item of an APPROVED/LOCKED BOQ of the project (not a section).</summary>
    Task<bool> BoqItemUsableAsync(long tenantId, long projectId, long boqItemId);
    Task<bool> CostCodeUsableAsync(long tenantId, long costCodeId);
    Task<long> InsertAsync(long tenantId, long companyId, string prNo, long projectId, DateOnly requestDate, DateOnly? requiredDate, string? purpose,
        decimal amount, long userId, string requestType = PrRequestType.Purchase, long? supplyWarehouseId = null, long? wbsItemId = null);
    Task<bool> UpdateAsync(long id, DateOnly requestDate, DateOnly? requiredDate, string? purpose, decimal amount, byte[] rowVersion, long userId,
        long? supplyWarehouseId = null, long? wbsItemId = null);
    Task ReplaceLinesAsync(long tenantId, long prId, IReadOnlyList<CleanPrLine> lines, long userId);
    Task SetStatusAsync(long id, string status, long userId);
    Task SetWorkflowAsync(long id, long instanceId, long userId);
    Task<IReadOnlyList<PrLineRemaining>> RemainingLinesAsync(long prId, long? excludePoId = null);
    Task<int> ActivePoCountAsync(long prId);
    Task<long?> PrIdOfLineAsync(long tenantId, long prLineId);
    /// <summary>Adds (or removes with a negative delta) approved quantities and re-derives the PR status from them.</summary>
    Task ApplyOrderedAsync(IReadOnlyList<(long PrLineId, decimal Delta)> deltas, long userId);
    // W2-04 (V111): stock-issue requests
    Task<bool> WbsItemOfProjectAsync(long projectId, long wbsItemId);
    /// <summary>The WBS item a BOQ item belongs to (null = not linked).</summary>
    Task<long?> BoqItemWbsAsync(long boqItemId);
    Task<IReadOnlyList<PrIssueLineRow>> IssueLinesAsync(long prId, bool forUpdate = false);
    /// <summary>
    /// BAD-023 (W2b-B): lines of approved stock-issue requests supplied from <paramref name="warehouseId"/> whose material is on the posted stock document
    /// <paramref name="stockDocumentId"/> and that still have a shortfall not covered by their reservation (quantity − issued − reserved &gt; 0).
    /// </summary>
    Task<IReadOnlyList<StockIssueShortfall>> ShortfallsAsync(long tenantId, long warehouseId, long stockDocumentId);
    Task SetLineReservedAsync(long lineId, decimal reserved, long userId);
    /// <summary>Adds an issued quantity and takes <paramref name="released"/> off the line's reservation; false when it would issue more than requested.</summary>
    Task<bool> AddLineIssuedAsync(long lineId, decimal quantity, decimal released, long userId);
    Task<IReadOnlyList<PrNormWarning>> NormCheckAsync(long tenantId, long prId, bool includeSelf);
}

public sealed class PurchaseRequestService(
    IPurchaseRequestRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit, INumberingService numbering,
    WorkflowService workflow, RfqService rfqs, IClock clock, IBusinessEvents events, StockIssueReservations reservations)
{
    public async Task<PagedResult<PrListItem>> ListAsync(PrQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Purchase.RequestView);
        if (q.Status is not null && !PrStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        if (q.RequestType is not null && !PrRequestType.All.Contains(q.RequestType)) throw ValidationException.For("requestType", "Loại đề nghị không hợp lệ.");
        var scope = await authz.GetProjectScopeAsync(Permissions.Purchase.RequestView);
        return await repo.ListAsync(me.TenantId, me.CompanyId, q, scope, me.UserId);
    }

    public async Task<PrDetail> GetAsync(long id)
    {
        var head = await HeadAsync(id, Permissions.Purchase.RequestView);
        return await DetailAsync(head.Id);
    }

    /// <summary>W2-04: a stock-issue request carries its BOQ-norm warnings (informative).</summary>
    private async Task<PrDetail> DetailAsync(long id)
    {
        var d = (await repo.GetAsync(me.TenantId, id))!;
        if (d.RequestType != PrRequestType.StockIssue || d.Lines.All(l => l.BoqItemId is null)) return d;
        var open = d.Status is PrStatus.Draft or PrStatus.Rejected or PrStatus.PendingApproval or PrStatus.Approved;
        return d with { NormWarnings = await repo.NormCheckAsync(me.TenantId, id, open) };
    }

    public async Task<PrDetail> CreateAsync(PrInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Purchase.RequestCreate);
        await authz.EnsureProjectAccessAsync(input.ProjectId, Permissions.Purchase.RequestCreate);
        var type = input.RequestType ?? PrRequestType.Purchase;
        if (!PrRequestType.All.Contains(type)) throw ValidationException.For("requestType", "Loại đề nghị không hợp lệ.");
        var (requestDate, requiredDate, purpose, lines) = await ValidateAsync(input, type);
        var id = await db.InTransactionAsync(async () =>
        {
            var stockIssue = type == PrRequestType.StockIssue;
            var no = stockIssue ? await numbering.NextAsync("MATERIAL_ISSUE_REQUEST", "DNC") : await numbering.NextAsync("PURCHASE_REQUEST", "DNM");
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, no, input.ProjectId, requestDate, requiredDate, purpose, Total(lines), me.UserId,
                type, stockIssue ? input.SupplyWarehouseId : null, input.WbsItemId);
            await repo.ReplaceLinesAsync(me.TenantId, newId, lines, me.UserId);
            await audit.WriteAsync("CREATE", "pur.PurchaseRequest", newId, null,
                new { input.ProjectId, RequestType = type, input.SupplyWarehouseId, input.WbsItemId, requestDate, requiredDate, purpose, lines });
            if (stockIssue) return newId; // not a purchase: the procurement agents do not act on it
            await events.PublishAsync(AiOs.BusinessEventTypes.PurchaseRequestCreated, "pur.PurchaseRequest", newId,
                new { purchaseRequestId = newId, prNo = no, projectId = input.ProjectId, requiredDate, estimatedAmount = Total(lines), lineCount = lines.Count },
                input.ProjectId, $"pr:{newId}:created");
            return newId;
        });
        return await DetailAsync(id);
    }

    public async Task<PrDetail> UpdateAsync(long id, PrInput input)
    {
        var head = await EditableAsync(id);
        if (input.ProjectId != head.ProjectId) throw ValidationException.For("projectId", "Không được đổi dự án của đề nghị mua.");
        if (input.RequestType is { } t && t != head.RequestType) throw ValidationException.For("requestType", "Không đổi loại đề nghị (mua / cấp từ kho) – lập đề nghị mới.");
        var (requestDate, requiredDate, purpose, lines) = await ValidateAsync(input, head.RequestType);
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateAsync(id, requestDate, requiredDate, purpose, Total(lines), rv, me.UserId,
                    head.IsStockIssue ? input.SupplyWarehouseId : null, input.WbsItemId))
                throw new ConflictException("Đề nghị mua đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.ReplaceLinesAsync(me.TenantId, id, lines, me.UserId);
            await audit.WriteAsync("UPDATE", "pur.PurchaseRequest", id, null, new { input.SupplyWarehouseId, input.WbsItemId, requestDate, requiredDate, purpose, lines });
        });
        return await DetailAsync(id);
    }

    public async Task<PrDetail> SubmitAsync(long id)
    {
        var head = await EditableAsync(id);
        var detail = (await repo.GetAsync(me.TenantId, id))!;
        if (detail.Lines.Count == 0) throw new BusinessRuleException("PR_NO_LINES", "Đề nghị mua chưa có dòng vật tư.");
        await db.InTransactionAsync(async () =>
        {
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.PurchaseRequest, id, head.PrNo,
                $"{(head.IsStockIssue ? "Đề nghị cấp vật tư" : "Đề nghị mua")} {head.PrNo} – {detail.ProjectName}", head.EstimatedAmount, head.ProjectId, null));
            await repo.SetWorkflowAsync(id, instanceId, me.UserId);
            await audit.WriteAsync("SUBMIT", "pur.PurchaseRequest", id, new { head.Status }, new { Status = PrStatus.PendingApproval, instanceId });
            if (head.IsStockIssue) return;
            await events.PublishAsync(AiOs.BusinessEventTypes.PurchaseRequestSubmitted, "pur.PurchaseRequest", id,
                new { purchaseRequestId = id, prNo = head.PrNo, projectId = head.ProjectId, estimatedAmount = head.EstimatedAmount, workflowInstanceId = instanceId },
                head.ProjectId, $"pr:{id}:submitted:{instanceId}");
        });
        return await DetailAsync(id);
    }

    /// <summary>A request can be cancelled while nothing has been sourced from it (no live purchase order).</summary>
    public async Task<PrDetail> CancelAsync(long id, ReasonInput input)
    {
        var head = await HeadAsync(id, Permissions.Purchase.RequestCreate);
        var reason = AdminService.Required(input.Reason, "reason", 1000);
        if (head.Status is not (PrStatus.Draft or PrStatus.Rejected or PrStatus.Approved))
            throw new BusinessRuleException("INVALID_STATUS", "Chỉ hủy đề nghị ở trạng thái Nháp, Bị từ chối hoặc Đã duyệt (chưa đặt hàng).");
        await db.InTransactionAsync(async () =>
        {
            if (head.IsStockIssue)
            {
                // W2-04: warehouse → request (the order of issue postings); nothing issued yet, the reservation goes back to the warehouse
                var locked = await reservations.LockAsync(head);
                if (locked.Status != head.Status) throw new ConflictException("Đề nghị vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
                if ((await repo.IssueLinesAsync(id)).Any(l => l.IssuedQuantity > 0))
                    throw new BusinessRuleException("PR_PARTLY_ISSUED", "Đề nghị đã được xuất kho một phần – dùng Đóng đề nghị để nhả phần còn giữ chỗ.");
                await reservations.ReleaseAsync(locked);
            }
            if (await repo.ActivePoCountAsync(id) > 0) throw new BusinessRuleException("PR_HAS_ORDERS", "Đề nghị đã có đơn mua hàng – không thể hủy.");
            await repo.SetStatusAsync(id, PrStatus.Cancelled, me.UserId);
            await audit.WriteAsync("CANCEL", "pur.PurchaseRequest", id, new { head.Status }, new { Status = PrStatus.Cancelled, reason });
        });
        return await DetailAsync(id);
    }

    /// <summary>Stops further sourcing; quantities already ordered stay as they are.</summary>
    public async Task<PrDetail> CloseAsync(long id)
    {
        var head = await HeadAsync(id, Permissions.Purchase.RequestCreate);
        if (!PrStatus.Orderable.Contains(head.Status)) throw new BusinessRuleException("INVALID_STATUS", "Chỉ đóng đề nghị đã duyệt.");
        await db.InTransactionAsync(async () =>
        {
            if (head.IsStockIssue)
            {
                // W2-04: what is still reserved for the request goes back to the warehouse; quantities already issued stay
                var locked = await reservations.LockAsync(head);
                if (locked.Status != head.Status) throw new ConflictException("Đề nghị vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
                await reservations.ReleaseAsync(locked);
            }
            await repo.SetStatusAsync(id, PrStatus.Closed, me.UserId);
            await audit.WriteAsync("CLOSE", "pur.PurchaseRequest", id, new { head.Status }, new { Status = PrStatus.Closed });
        });
        return await DetailAsync(id);
    }

    /// <summary>Creates a draft RFQ for the not-yet-ordered quantities of an approved request (lines keep the link to the request line).</summary>
    public async Task<RfqDetail> CreateRfqAsync(long id, PrRfqInput input)
    {
        var head = await HeadAsync(id, Permissions.Purchase.RequestView);
        if (!PrStatus.Orderable.Contains(head.Status)) throw new BusinessRuleException("PR_NOT_APPROVED", "Chỉ lập yêu cầu báo giá từ đề nghị đã duyệt.");
        if (head.IsStockIssue) throw new BusinessRuleException("PR_STOCK_ISSUE", "Đề nghị cấp vật tư từ kho không lập báo giá / đơn mua – kho xuất theo đề nghị.");
        var remaining = (await repo.RemainingLinesAsync(id)).Where(l => l.Quantity - l.Reserved > 0).ToList();
        if (input.LineIds is { Count: > 0 } ids) remaining = remaining.Where(l => ids.Contains(l.Id)).ToList();
        if (remaining.Count == 0) throw new BusinessRuleException("PR_NOTHING_TO_SOURCE", "Không còn khối lượng nào cần mua.");
        return await rfqs.CreateAsync(new RfqInput(head.ProjectId, input.Title, "MATERIAL", input.DeadlineAt, input.CurrencyCode, input.DeliveryLocation, input.Terms,
            remaining.Select(l => new RfqLineInput(l.MaterialId, l.Description, null, l.UomId, l.Quantity - l.Reserved, l.Id, l.BoqItemId)).ToList(),
            null, id));
    }

    // ------------------------------------------------------------ helpers
    private static decimal Total(IReadOnlyList<CleanPrLine> lines) => lines.Sum(l => Math.Round(l.Quantity * l.EstimatedUnitPrice, 4));

    private async Task<PrHeadRow> HeadAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var head = await repo.GetHeadAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Đề nghị mua", id);
        await authz.EnsureProjectAccessAsync(head.ProjectId, permission);
        return head;
    }

    /// <summary>Drafts and rejected requests are edited by the requester only.</summary>
    private async Task<PrHeadRow> EditableAsync(long id)
    {
        var head = await HeadAsync(id, Permissions.Purchase.RequestCreate);
        if (head.Status is not (PrStatus.Draft or PrStatus.Rejected))
            throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa/trình đề nghị ở trạng thái Nháp hoặc Bị từ chối.");
        if (head.RequestedBy != me.UserId && !me.IsTenantAdmin) throw new ForbiddenException("Chỉ người lập được sửa hoặc trình đề nghị này.");
        return head;
    }

    private async Task<(DateOnly, DateOnly?, string?, IReadOnlyList<CleanPrLine>)> ValidateAsync(PrInput i, string type)
    {
        var requestDate = i.RequestDate ?? clock.Today;
        if (type == PrRequestType.StockIssue)
        {
            var w = i.SupplyWarehouseId is { } wid ? await reservations.WarehouseAsync(wid) : null;
            if (w is null) throw ValidationException.For("supplyWarehouseId", "Chọn kho cấp vật tư.");
            if (w.Status != "ACTIVE") throw ValidationException.For("supplyWarehouseId", $"Kho {w.WarehouseCode} đã đóng.");
            if (w.WarehouseType == WarehouseType.Quarantine) throw ValidationException.For("supplyWarehouseId", $"Kho {w.WarehouseCode} là kho cách ly – không cấp vật tư.");
            if (w.ProjectId is { } wp && wp != i.ProjectId)
                throw ValidationException.For("supplyWarehouseId", "Kho công trình chỉ cấp cho dự án của kho – dùng chuyển kho cho dự án khác.");
        }
        else if (i.SupplyWarehouseId is not null) throw ValidationException.For("supplyWarehouseId", "Đề nghị mua không chọn kho cấp.");
        if (i.WbsItemId is { } wbs && !await repo.WbsItemOfProjectAsync(i.ProjectId, wbs))
            throw ValidationException.For("wbsItemId", "Hạng mục WBS phải thuộc dự án của đề nghị.");
        if (i.RequiredDate is { } rd && rd < requestDate) throw ValidationException.For("requiredDate", "Ngày cần hàng phải sau ngày đề nghị.");
        var purpose = AdminService.Optional(i.Purpose, "purpose", 1000);
        if (i.Lines is null || i.Lines.Count == 0) throw ValidationException.For("lines", "Cần ít nhất một dòng vật tư.");
        if (i.Lines.Count > 300) throw ValidationException.For("lines", "Tối đa 300 dòng.");
        var lines = new List<CleanPrLine>();
        for (var n = 0; n < i.Lines.Count; n++)
        {
            var l = i.Lines[n];
            if (l.Quantity <= 0) throw ValidationException.For($"lines[{n}].quantity", "Số lượng phải > 0.");
            if (l.EstimatedUnitPrice is < 0) throw ValidationException.For($"lines[{n}].estimatedUnitPrice", "Đơn giá dự kiến không được âm.");
            var m = await repo.MaterialAsync(me.TenantId, l.MaterialId) ?? throw ValidationException.For($"lines[{n}].materialId", "Vật tư không tồn tại.");
            if (m.Status != MaterialStatus.Active) throw ValidationException.For($"lines[{n}].materialId", $"Vật tư '{m.Name}' chưa được kích hoạt.");
            if (l.BoqItemId is { } b && !await repo.BoqItemUsableAsync(me.TenantId, i.ProjectId, b))
                throw ValidationException.For($"lines[{n}].boqItemId", "Hạng mục BOQ phải thuộc BOQ đã duyệt của dự án.");
            if (l.BoqItemId is { } bw && i.WbsItemId is { } rw && await repo.BoqItemWbsAsync(bw) is { } itemWbs && itemWbs != rw)
                throw ValidationException.For($"lines[{n}].boqItemId", "Hạng mục BOQ thuộc hạng mục WBS khác với WBS của đề nghị.");
            if (l.CostCodeId is { } c && !await repo.CostCodeUsableAsync(me.TenantId, c)) throw ValidationException.For($"lines[{n}].costCodeId", "Mã chi phí không hợp lệ.");
            var price = l.EstimatedUnitPrice ?? await repo.LatestPriceAsync(me.TenantId, l.MaterialId) ?? 0m;
            lines.Add(new CleanPrLine(l.MaterialId, AdminService.Optional(l.Description, $"lines[{n}].description", 1000) ?? m.Name, m.BaseUomId, l.Quantity,
                price, l.BoqItemId, l.CostCodeId, l.RequiredDate));
        }
        if (lines.GroupBy(l => (l.MaterialId, l.BoqItemId)).Any(g => g.Count() > 1))
            throw ValidationException.For("lines", "Mỗi vật tư (theo hạng mục BOQ) chỉ xuất hiện một lần – gộp số lượng.");
        return (requestDate, i.RequiredDate, purpose, lines);
    }
}

/// <summary>PURCHASE_REQUEST approval. Rejected requests can be corrected and re-submitted by the requester.</summary>
public sealed class PurchaseRequestHandler(IPurchaseRequestRepository repo, IAuditService audit, ICurrentUser me, IAuthorizationService authz,
    INotificationService notifications, StockIssueReservations reservations) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.PurchaseRequest;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        var pr = await repo.GetHeadByIdAsync(me.TenantId, documentId);
        if (pr is null) return false;
        try { await authz.EnsureProjectAccessAsync(pr.ProjectId, Permissions.Purchase.RequestView); return true; }
        catch (AppException) { return false; }
    }

    public Task OnApprovedAsync(InstanceRow instance) => SetAsync(instance, PrStatus.Approved, "{1} {0} đã được duyệt");
    public Task OnRejectedAsync(InstanceRow instance) => SetAsync(instance, PrStatus.Rejected, "{1} {0} bị từ chối");
    public Task OnReturnedAsync(InstanceRow instance) => SetAsync(instance, PrStatus.Draft, "{1} {0} được trả lại để chỉnh sửa");
    public Task OnCancelledAsync(InstanceRow instance) => SetAsync(instance, PrStatus.Draft, null);

    private async Task SetAsync(InstanceRow instance, string status, string? message)
    {
        var pr = await repo.GetHeadByIdAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Đề nghị mua", instance.DocumentId);
        if (pr.IsStockIssue)
        {
            // W2-04: the approved request reserves its stock at the supply warehouse (warehouse locked first, as issue postings do)
            pr = await reservations.LockAsync(pr);
            await repo.SetStatusAsync(pr.Id, status, me.UserId);
            if (status == PrStatus.Approved) await reservations.ReserveAsync(pr);
            else await reservations.ReleaseAsync(pr);
        }
        else await repo.SetStatusAsync(pr.Id, status, me.UserId);
        await audit.WriteAsync("WORKFLOW_" + status, "pur.PurchaseRequest", pr.Id, new { pr.Status }, new { Status = status, WorkflowInstanceId = instance.Id });
        if (message is not null)
            await notifications.NotifyAsync(me.TenantId, [pr.RequestedBy], "PURCHASE",
                string.Format(message, pr.PrNo, pr.IsStockIssue ? "Đề nghị cấp vật tư" : "Đề nghị mua"), null, "pur.PurchaseRequest", pr.Id);
    }
}

/// <summary>
/// W2-04: stock reserved for approved stock-issue requests. The reservation of a line sits on the lot-less balance row of (supply warehouse, material)
/// (<c>inv.StockBalance.ReservedQuantity</c>) and on the line (<c>StockReservedQuantity</c>). Approval reserves what is free (on hand − QC hold − reserved
/// for others), at most what is still to issue; issues take it down; cancel / close release the rest. Every change runs under the supply warehouse's lock
/// taken first, then the request – the same order as an issue posting – so reservations and postings of a warehouse are serialised.
/// </summary>
public sealed class StockIssueReservations(IPurchaseRequestRepository requests, IInventoryRepository stock, ICurrentUser me)
{
    public Task<WarehouseRow?> WarehouseAsync(long warehouseId) => stock.WarehouseAsync(me.TenantId, me.CompanyId, warehouseId);

    /// <summary>Locks the supply warehouse, then the request; returns the request as it is under the lock.</summary>
    public async Task<PrHeadRow> LockAsync(PrHeadRow pr)
    {
        await stock.WarehouseAsync(pr.TenantId, pr.CompanyId, pr.SupplyWarehouseId!.Value, forUpdate: true);
        return (await requests.GetHeadAsync(pr.TenantId, pr.CompanyId, pr.Id, forUpdate: true))!;
    }

    public async Task ReserveAsync(PrHeadRow pr)
    {
        var wh = pr.SupplyWarehouseId!.Value;
        foreach (var l in await requests.IssueLinesAsync(pr.Id, forUpdate: true))
        {
            var want = l.Remaining - l.StockReservedQuantity;
            if (want <= 0) continue;
            var s = await stock.MaterialStockAsync(wh, l.MaterialId);
            var take = Math.Min(want, Math.Max(0, s.Free));
            if (take <= 0) continue;
            await stock.AddReservedAsync(pr.TenantId, wh, l.MaterialId, take, me.UserId);
            await requests.SetLineReservedAsync(l.Id, l.StockReservedQuantity + take, me.UserId);
        }
    }

    public async Task ReleaseAsync(PrHeadRow pr)
    {
        foreach (var l in await requests.IssueLinesAsync(pr.Id, forUpdate: true))
        {
            if (l.StockReservedQuantity <= 0) continue;
            await stock.AddReservedAsync(pr.TenantId, pr.SupplyWarehouseId!.Value, l.MaterialId, -l.StockReservedQuantity, me.UserId);
            await requests.SetLineReservedAsync(l.Id, 0, me.UserId);
        }
    }
}
