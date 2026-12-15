using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Rfqs;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Inventory;

public static class DiscrepancyStatus
{
    public const string Draft = "DRAFT";
    /// <summary>Signed with the supplier's representative; purchasing has been notified and must decide how each line is settled.</summary>
    public const string Confirmed = "CONFIRMED";
    public const string Resolved = "RESOLVED";
    public const string Cancelled = "CANCELLED";
    public static readonly string[] All = [Draft, Confirmed, Resolved, Cancelled];
    /// <summary>Not settled yet: blocks the settlement of the purchase order.</summary>
    public static readonly string[] Open = [Draft, Confirmed];
}

public static class DiscrepancyIssue
{
    /// <summary>Less than the delivery note: issue = delivered − actually counted.</summary>
    public const string Short = "SHORT";
    /// <summary>More than ordered / than may be received: issue = counted − accepted.</summary>
    public const string Over = "OVER";
    /// <summary>Damaged or failing quality: issue = counted − accepted.</summary>
    public const string Defect = "DEFECT";
    /// <summary>Wrong material / specification: issue = counted − accepted.</summary>
    public const string WrongItem = "WRONG_ITEM";
    public static readonly string[] All = [Short, Over, Defect, WrongItem];
}

public static class DiscrepancyResolution
{
    /// <summary>Goods go back to the supplier, or (shortage) the missing quantity is written off the order: it will not be delivered.</summary>
    public const string Return = "RETURN";
    /// <summary>The supplier delivers again (the order line stays open).</summary>
    public const string Redeliver = "REDELIVER";
    /// <summary>The goods are kept at a lower price: the order can be invoiced for that much less.</summary>
    public const string Discount = "DISCOUNT";
    /// <summary>Accepted as is (no money, no quantity effect).</summary>
    public const string Accept = "ACCEPT";
    public static readonly string[] All = [Return, Redeliver, Discount, Accept];

    public static string[] AllowedFor(string issue) => issue switch
    {
        DiscrepancyIssue.Short => [Return, Redeliver],
        DiscrepancyIssue.Over => [Return, Accept],
        _ => All,
    };
}

public sealed class DiscrepancyQuery : ListQuery
{
    public long? ProjectId { get; set; }
    public long? PoId { get; set; }
}

public sealed record DiscrepancyListItem(long Id, string DiscrepancyNo, long PoId, string PoNo, long ProjectId, string ProjectCode, string ProjectName, long PartnerId,
    string PartnerName, string? WarehouseName, DateOnly RecordDate, int Lines, decimal DiscountAmount, string Status, DateTime CreatedAt, string? CreatedByName);

public sealed record DiscrepancyLineDto(long Id, int LineNo, long PoLineId, long MaterialId, string MaterialCode, string MaterialName, string UomCode, string IssueType,
    decimal OrderedQuantity, decimal DeliveredQuantity, decimal ActualQuantity, decimal AcceptedQuantity, decimal IssueQuantity, decimal UnitPrice, string? Resolution,
    decimal DiscountAmount, string? Note);

public sealed record DiscrepancyDetail(long Id, string DiscrepancyNo, long PoId, string PoNo, long? StockDocumentId, string? StockDocNo, long ProjectId, string ProjectCode,
    string ProjectName, long PartnerId, string PartnerName, long? WarehouseId, string? WarehouseName, DateOnly RecordDate, string? DeliveryNoteNo, string? SupplierRepName,
    string? Note, string Status, DateTime? ConfirmedAt, string? ConfirmedByName, DateTime? ResolvedAt, string? ResolvedByName, string? ResolutionNote, string? CancelReason,
    string RowVersion, DateTime CreatedAt, long? CreatedBy, string? CreatedByName)
{
    public IReadOnlyList<DiscrepancyLineDto> Lines { get; init; } = [];
}

/// <summary>An order line as the storekeeper needs it to fill the record (no prices of other documents).</summary>
public sealed record DiscrepancyPoLine(long PoLineId, int LineNo, long MaterialId, string MaterialCode, string MaterialName, string UomCode, decimal Quantity,
    decimal ReceivedQuantity, decimal ReturnedQuantity, decimal UnitPrice);

public sealed record DiscrepancyPoInfo(long PoId, string PoNo, long ProjectId, string ProjectName, long PartnerId, string PartnerName, string Status,
    long? DeliveryWarehouseId)
{
    public IReadOnlyList<DiscrepancyPoLine> Lines { get; init; } = [];
}

public sealed record DiscrepancyLineInput(long PoLineId, string? IssueType, decimal DeliveredQuantity, decimal ActualQuantity, decimal AcceptedQuantity, string? Note);
public sealed record DiscrepancyInput(long PoId, long? StockDocumentId, long? WarehouseId, DateOnly? RecordDate, string? DeliveryNoteNo, string? SupplierRepName,
    string? Note, IReadOnlyList<DiscrepancyLineInput> Lines, string? RowVersion = null);
public sealed record DiscrepancyResolveLine(long LineId, string? Resolution, decimal? DiscountAmount);
public sealed record DiscrepancyResolveInput(IReadOnlyList<DiscrepancyResolveLine> Lines, string? Note);

// persistence rows
public sealed record DiscrepancyHeadRow(long Id, long CompanyId, string DiscrepancyNo, long PoId, string PoNo, long ProjectId, string Status, long? CreatedBy,
    long? PoCreatedBy);
public sealed record PoForDiscrepancy(long Id, long CompanyId, string PoNo, long ProjectId, long PartnerId, string Status);
public sealed record PoLineForDiscrepancy(long Id, long MaterialId, decimal Quantity, decimal UnitPrice);
public sealed record StockDocForDiscrepancy(long Id, long CompanyId, long? PoId, string DocType, long WarehouseId, string Status);
public sealed record DiscrepancyLineRow(long Id, int LineNo, string IssueType, decimal IssueQuantity, decimal UnitPrice, string MaterialName);
public sealed record CleanDiscrepancyLine(long PoLineId, long MaterialId, string IssueType, decimal Ordered, decimal Delivered, decimal Actual, decimal Accepted,
    decimal Issue, decimal UnitPrice, string? Note);

public interface IReceiptDiscrepancyRepository
{
    Task<PagedResult<DiscrepancyListItem>> ListAsync(long tenantId, long companyId, DiscrepancyQuery q, ProjectScope scope, long userId);
    Task<DiscrepancyHeadRow?> HeadAsync(long tenantId, long companyId, long id, bool forUpdate = false);
    Task<DiscrepancyDetail?> GetAsync(long tenantId, long id);
    Task<IReadOnlyList<DiscrepancyLineRow>> LinesAsync(long id);
    Task<PoForDiscrepancy?> PoAsync(long tenantId, long companyId, long poId);
    Task<DiscrepancyPoInfo?> PoInfoAsync(long tenantId, long companyId, long poId);
    Task<IReadOnlyList<PoLineForDiscrepancy>> PoLinesAsync(long poId);
    Task<StockDocForDiscrepancy?> StockDocAsync(long tenantId, long docId);
    Task<bool> WarehouseUsableAsync(long tenantId, long companyId, long warehouseId);
    Task<long> InsertAsync(long tenantId, long companyId, string no, DiscrepancyInput i, PoForDiscrepancy po, DateOnly date, long userId);
    Task<bool> UpdateAsync(long id, DiscrepancyInput i, DateOnly date, byte[] rowVersion, long userId);
    Task ReplaceLinesAsync(long tenantId, long id, IReadOnlyList<CleanDiscrepancyLine> lines, long userId);
    Task<bool> SetStatusAsync(long id, string from, string to, long userId, string? note = null);
    Task SetResolutionAsync(long lineId, string resolution, decimal discount, long userId);
    /// <summary>Users to tell about a confirmed record: who created the order and the buyers the order's request lines were assigned to.</summary>
    Task<IReadOnlyList<long>> PurchasingContactsAsync(long poId);
}

/// <summary>
/// Goods-receipt discrepancy record ("biên bản sai lệch giao nhận"). The storekeeper writes down, per order line, what the delivery note said, what
/// was counted and what was accepted into stock; the shortfall / excess / defect follows from those quantities (never typed in). Confirming the record
/// notifies purchasing, who decide per line: RETURN, REDELIVER, DISCOUNT (with an amount) or ACCEPT. The record moves no stock and no quantity of the
/// order: physical returns use the "trả hàng nhà cung cấp" stock document. A resolved DISCOUNT lowers the amount that may be invoiced on the order,
/// and a RETURN of a shortage lets the order be settled without that quantity.
/// </summary>
public sealed class ReceiptDiscrepancyService(IReceiptDiscrepancyRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db,
    IAuditService audit, INumberingService numbering, INotificationService notifications, IClock clock)
{
    private const string Entity = "inv.ReceiptDiscrepancy";

    /// <summary>Storekeepers (stock view) and purchasing (order view) both read discrepancy records.</summary>
    private async Task<string> ViewPermissionAsync()
    {
        if (await authz.HasPermissionAsync(Permissions.Inventory.StockView)) return Permissions.Inventory.StockView;
        await authz.EnsurePermissionAsync(Permissions.Purchase.OrderView);
        return Permissions.Purchase.OrderView;
    }

    public async Task<PagedResult<DiscrepancyListItem>> ListAsync(DiscrepancyQuery q)
    {
        var permission = await ViewPermissionAsync();
        if (q.Status is not null && !DiscrepancyStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        var scope = await authz.GetProjectScopeAsync(permission);
        return await repo.ListAsync(me.TenantId, me.CompanyId, q, scope, me.UserId);
    }

    public async Task<DiscrepancyDetail> GetAsync(long id)
    {
        var head = await HeadAsync(id, await ViewPermissionAsync());
        return (await repo.GetAsync(me.TenantId, head.Id))!;
    }

    /// <summary>The order and its lines to fill a new record (storekeeper may not hold the purchase-order permission).</summary>
    public async Task<DiscrepancyPoInfo> PoInfoAsync(long poId)
    {
        await authz.EnsurePermissionAsync(Permissions.Inventory.StockPost);
        var info = await repo.PoInfoAsync(me.TenantId, me.CompanyId, poId) ?? throw new NotFoundException("Đơn mua hàng", poId);
        await authz.EnsureProjectAccessAsync(info.ProjectId, Permissions.Inventory.StockPost);
        return info;
    }

    public async Task<DiscrepancyDetail> CreateAsync(DiscrepancyInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Inventory.StockPost);
        var po = await repo.PoAsync(me.TenantId, me.CompanyId, input.PoId) ?? throw ValidationException.For("poId", "Đơn mua hàng không tồn tại.");
        await authz.EnsureProjectAccessAsync(po.ProjectId, Permissions.Inventory.StockPost);
        var id = await db.InTransactionAsync(async () =>
        {
            var (clean, date, lines) = await ValidateAsync(input, po);
            var no = await numbering.NextAsync("RECEIPT_DISCREPANCY", "BBSL");
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, no, clean, po, date, me.UserId);
            await repo.ReplaceLinesAsync(me.TenantId, newId, lines, me.UserId);
            await audit.WriteAsync("CREATE", Entity, newId, null, new { no, po.PoNo, date, lines });
            return newId;
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<DiscrepancyDetail> UpdateAsync(long id, DiscrepancyInput input)
    {
        var head = await HeadAsync(id, Permissions.Inventory.StockPost);
        if (head.Status != DiscrepancyStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa biên bản ở trạng thái Nháp.");
        if (input.PoId != head.PoId) throw ValidationException.For("poId", "Không đổi đơn mua hàng của biên bản.");
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        var po = (await repo.PoAsync(me.TenantId, me.CompanyId, head.PoId))!;
        await db.InTransactionAsync(async () =>
        {
            var (clean, date, lines) = await ValidateAsync(input, po);
            if (!await repo.UpdateAsync(id, clean, date, rv, me.UserId))
                throw new ConflictException("Biên bản đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.ReplaceLinesAsync(me.TenantId, id, lines, me.UserId);
            await audit.WriteAsync("UPDATE", Entity, id, null, new { date, lines });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    /// <summary>DRAFT → CONFIRMED (signed with the supplier): the order's creator and its buyers are notified to decide how to settle it.</summary>
    public async Task<DiscrepancyDetail> ConfirmAsync(long id)
    {
        var head = await HeadAsync(id, Permissions.Inventory.StockPost);
        if (head.Status != DiscrepancyStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ xác nhận biên bản ở trạng thái Nháp.");
        await db.InTransactionAsync(async () =>
        {
            var lines = await repo.LinesAsync(id);
            if (lines.Count == 0) throw new BusinessRuleException("NO_LINES", "Biên bản chưa có dòng sai lệch.");
            if (!await repo.SetStatusAsync(id, DiscrepancyStatus.Draft, DiscrepancyStatus.Confirmed, me.UserId))
                throw new ConflictException("Biên bản vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("CONFIRM", Entity, id, new { head.Status }, new { Status = DiscrepancyStatus.Confirmed });
            var to = (await repo.PurchasingContactsAsync(head.PoId)).Where(u => u != me.UserId).ToList();
            if (to.Count > 0)
                await notifications.NotifyAsync(me.TenantId, to, "PURCHASE", $"Biên bản sai lệch {head.DiscrepancyNo} – đơn {head.PoNo}",
                    $"{lines.Count} dòng sai lệch khi nhận hàng ({string.Join(", ", lines.Take(3).Select(l => l.MaterialName))}{(lines.Count > 3 ? "…" : "")}). " +
                    "Cần chọn hướng xử lý: trả lại, giao bù, giảm giá hoặc chấp nhận.", Entity, id);
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    /// <summary>CONFIRMED → RESOLVED by purchasing: every line gets a resolution allowed for its issue type; DISCOUNT needs an amount ≤ issue value.</summary>
    public async Task<DiscrepancyDetail> ResolveAsync(long id, DiscrepancyResolveInput input)
    {
        var head = await HeadAsync(id, Permissions.Purchase.OrderManage);
        if (head.Status != DiscrepancyStatus.Confirmed) throw new BusinessRuleException("INVALID_STATUS", "Chỉ xử lý biên bản đã xác nhận.");
        var note = AdminService.Optional(input.Note, "note", 1000);
        await db.InTransactionAsync(async () =>
        {
            var locked = (await repo.HeadAsync(me.TenantId, me.CompanyId, id, forUpdate: true))!;
            if (locked.Status != DiscrepancyStatus.Confirmed) throw new ConflictException("Biên bản vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            var lines = await repo.LinesAsync(id);
            var given = (input.Lines ?? []).ToList();
            if (given.Select(g => g.LineId).Distinct().Count() != given.Count) throw ValidationException.For("lines", "Mỗi dòng chỉ xử lý một lần.");
            var applied = new List<object>();
            for (var n = 0; n < lines.Count; n++)
            {
                var l = lines[n];
                var g = given.FirstOrDefault(x => x.LineId == l.Id)
                    ?? throw ValidationException.For($"lines[{n}].resolution", $"Dòng {l.LineNo} ({l.MaterialName}) chưa chọn hướng xử lý.");
                var allowed = DiscrepancyResolution.AllowedFor(l.IssueType);
                if (g.Resolution is null || !allowed.Contains(g.Resolution))
                    throw ValidationException.For($"lines[{n}].resolution", $"Dòng {l.LineNo}: hướng xử lý không hợp lệ cho loại sai lệch này.");
                var discount = 0m;
                if (g.Resolution == DiscrepancyResolution.Discount)
                {
                    discount = Math.Round(g.DiscountAmount ?? 0, 0);
                    var cap = Math.Round(l.IssueQuantity * l.UnitPrice, 0);
                    if (discount <= 0 || discount > cap)
                        throw ValidationException.For($"lines[{n}].discountAmount", $"Dòng {l.LineNo}: số tiền giảm giá phải > 0 và không vượt {cap:N0} (số lượng sai lệch × đơn giá).");
                }
                else if (g.DiscountAmount is > 0)
                    throw ValidationException.For($"lines[{n}].discountAmount", $"Dòng {l.LineNo}: chỉ hướng 'Giảm giá' mới có số tiền.");
                await repo.SetResolutionAsync(l.Id, g.Resolution, discount, me.UserId);
                applied.Add(new { l.Id, g.Resolution, discount });
            }
            if (given.Any(g => lines.All(l => l.Id != g.LineId))) throw ValidationException.For("lines", "Có dòng không thuộc biên bản.");
            if (!await repo.SetStatusAsync(id, DiscrepancyStatus.Confirmed, DiscrepancyStatus.Resolved, me.UserId, note))
                throw new ConflictException("Biên bản vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("RESOLVE", Entity, id, new { head.Status }, new { Status = DiscrepancyStatus.Resolved, applied, note });
            if (head.CreatedBy is { } creator && creator != me.UserId)
                await notifications.NotifyAsync(me.TenantId, [creator], "INVENTORY", $"Biên bản sai lệch {head.DiscrepancyNo} đã có hướng xử lý", note, Entity, id);
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<DiscrepancyDetail> CancelAsync(long id, ReasonInput input)
    {
        var head = await HeadAsync(id, Permissions.Inventory.StockPost);
        var reason = AdminService.Required(input.Reason, "reason", 1000);
        if (!DiscrepancyStatus.Open.Contains(head.Status)) throw new BusinessRuleException("INVALID_STATUS", "Biên bản đã xử lý hoặc đã hủy.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetStatusAsync(id, head.Status, DiscrepancyStatus.Cancelled, me.UserId, reason))
                throw new ConflictException("Biên bản vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("CANCEL", Entity, id, new { head.Status }, new { Status = DiscrepancyStatus.Cancelled, reason });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    // ------------------------------------------------------------ helpers
    private async Task<DiscrepancyHeadRow> HeadAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var head = await repo.HeadAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Biên bản sai lệch", id);
        await authz.EnsureProjectAccessAsync(head.ProjectId, permission);
        return head;
    }

    private async Task<(DiscrepancyInput, DateOnly, IReadOnlyList<CleanDiscrepancyLine>)> ValidateAsync(DiscrepancyInput i, PoForDiscrepancy po)
    {
        if (po.Status is not (PoStatus.Approved or PoStatus.Sent or PoStatus.PartiallyReceived or PoStatus.Received))
            throw new BusinessRuleException("PO_NOT_RECEIVABLE", $"Đơn {po.PoNo} không ở trạng thái giao nhận hàng.");
        var date = i.RecordDate ?? clock.Today;
        if (date > clock.Today) throw ValidationException.For("recordDate", "Ngày lập biên bản không được ở tương lai.");
        if (i.StockDocumentId is { } docId)
        {
            var doc = await repo.StockDocAsync(me.TenantId, docId);
            if (doc is null || doc.CompanyId != me.CompanyId) throw ValidationException.For("stockDocumentId", "Phiếu nhập kho không tồn tại.");
            if (doc.PoId != po.Id || doc.DocType != StockDocType.Receipt || doc.Status == StockDocStatus.Cancelled)
                throw ValidationException.For("stockDocumentId", "Phiếu nhập kho phải là phiếu nhập theo chính đơn hàng này.");
            if (i.WarehouseId is { } w && w != doc.WarehouseId) throw ValidationException.For("warehouseId", "Kho phải trùng kho của phiếu nhập.");
            i = i with { WarehouseId = doc.WarehouseId };
        }
        if (i.WarehouseId is { } wh && !await repo.WarehouseUsableAsync(me.TenantId, me.CompanyId, wh))
            throw ValidationException.For("warehouseId", "Kho không tồn tại hoặc đã đóng.");
        if (i.Lines is null || i.Lines.Count == 0) throw ValidationException.For("lines", "Nhập ít nhất một dòng sai lệch.");
        if (i.Lines.Count > 200) throw ValidationException.For("lines", "Tối đa 200 dòng.");
        if (i.Lines.Select(l => l.PoLineId).Distinct().Count() != i.Lines.Count) throw ValidationException.For("lines", "Mỗi dòng đơn hàng chỉ ghi một lần.");
        var poLines = (await repo.PoLinesAsync(po.Id)).ToDictionary(l => l.Id);
        var lines = new List<CleanDiscrepancyLine>();
        for (var n = 0; n < i.Lines.Count; n++)
        {
            var l = i.Lines[n];
            var f = (string name) => $"lines[{n}].{name}";
            if (!poLines.TryGetValue(l.PoLineId, out var pl)) throw ValidationException.For(f("poLineId"), "Dòng không thuộc đơn hàng.");
            if (l.IssueType is null || !DiscrepancyIssue.All.Contains(l.IssueType)) throw ValidationException.For(f("issueType"), "Chọn loại sai lệch.");
            if (l.DeliveredQuantity < 0) throw ValidationException.For(f("deliveredQuantity"), "Số lượng không được âm.");
            if (l.ActualQuantity < 0) throw ValidationException.For(f("actualQuantity"), "Số lượng không được âm.");
            if (l.AcceptedQuantity < 0 || l.AcceptedQuantity > l.ActualQuantity)
                throw ValidationException.For(f("acceptedQuantity"), "Số lượng đạt phải từ 0 đến số thực nhận.");
            var issue = l.IssueType == DiscrepancyIssue.Short ? l.DeliveredQuantity - l.ActualQuantity : l.ActualQuantity - l.AcceptedQuantity;
            if (issue <= 0)
                throw ValidationException.For(f(l.IssueType == DiscrepancyIssue.Short ? "actualQuantity" : "acceptedQuantity"),
                    l.IssueType == DiscrepancyIssue.Short ? "Hàng thiếu: số thực nhận phải nhỏ hơn số trên phiếu giao." : "Số lượng đạt phải nhỏ hơn số thực nhận (phần còn lại là sai lệch).");
            lines.Add(new CleanDiscrepancyLine(pl.Id, pl.MaterialId, l.IssueType, pl.Quantity, l.DeliveredQuantity, l.ActualQuantity, l.AcceptedQuantity, issue,
                pl.UnitPrice, AdminService.Optional(l.Note, f("note"), 500)));
        }
        var clean = i with
        {
            DeliveryNoteNo = AdminService.Optional(i.DeliveryNoteNo, "deliveryNoteNo", 50),
            SupplierRepName = AdminService.Optional(i.SupplierRepName, "supplierRepName", 150),
            Note = AdminService.Optional(i.Note, "note", 1000),
        };
        return (clean, date, lines);
    }
}
