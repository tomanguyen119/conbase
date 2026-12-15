using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Rfqs;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Purchasing;

/// <summary>Status of a scheduled delivery (shipment) of a purchase order – pur.Delivery.</summary>
public static class DeliveryStatus
{
    public const string Scheduled = "SCHEDULED";
    public const string InTransit = "IN_TRANSIT";
    /// <summary>Received: set when the goods receipt made for the delivery is posted.</summary>
    public const string Delivered = "DELIVERED";
    /// <summary>Rescheduled to a date later than the one first promised.</summary>
    public const string Delayed = "DELAYED";
    public const string Cancelled = "CANCELLED";
    public static readonly string[] All = [Scheduled, InTransit, Delivered, Delayed, Cancelled];
    /// <summary>Still expected: counts against the open quantity of the order lines.</summary>
    public static readonly string[] Open = [Scheduled, Delayed, InTransit];

    /// <summary>Status after moving the expected date: later than first promised → DELAYED, otherwise SCHEDULED; on its way stays IN_TRANSIT.</summary>
    public static string AfterReschedule(DeliveryHeadRow head, DateOnly date) =>
        head.Status == InTransit ? InTransit : date > (head.OriginalDate ?? head.ExpectedDate ?? date) ? Delayed : Scheduled;
}

/// <summary>What the supplier sees of a delivery on the portal: no internal users, documents or quantities received.</summary>
public sealed record PortalDeliveryLine(int PoLineNo, string MaterialName, string UomCode, decimal PlannedQuantity, string? Note);
public sealed record PortalDeliveryDto(long Id, string DeliveryNo, DateOnly? ExpectedDate, DateOnly? OriginalDate, DateOnly? ActualDate, string? Carrier,
    string? VehicleNo, string? Note, string Status, string? DelayReason, string? CancelReason, DateTime? DispatchedAt, string RowVersion)
{
    public IReadOnlyList<PortalDeliveryLine> Lines { get; init; } = [];
}

public sealed record DeliveryLineDto(long Id, long PoLineId, int PoLineNo, long MaterialId, string MaterialCode, string MaterialName, string UomCode,
    decimal OrderedQuantity, decimal ReceivedQuantity, decimal PlannedQuantity, string? Note);

public sealed record DeliveryDto(long Id, long PoId, string PoNo, string DeliveryNo, DateOnly? ExpectedDate, DateOnly? OriginalDate, DateOnly? ActualDate,
    string? Carrier, string? VehicleNo, string? Note, string Status, string? DelayReason, string? CancelReason, DateTime? DispatchedAt, string? DispatchedByName,
    long? StockDocumentId, string? StockDocNo, long? DraftReceiptId, string? DraftReceiptNo, bool IsOverdue, string RowVersion, DateTime CreatedAt,
    string? CreatedByName)
{
    public IReadOnlyList<DeliveryLineDto> Lines { get; init; } = [];
}

public sealed record DeliveryLineInput(long PoLineId, decimal PlannedQuantity, string? Note);
public sealed record DeliveryInput(DateOnly? ExpectedDate, string? Carrier, string? VehicleNo, string? Note, IReadOnlyList<DeliveryLineInput>? Lines,
    string? RowVersion = null);
public sealed record DeliveryRescheduleInput(DateOnly? ExpectedDate, string? Reason, string? RowVersion);
public sealed record DeliveryDispatchInput(string? Carrier, string? VehicleNo, string? RowVersion);

public sealed record DeliveryHeadRow(long Id, long PoId, string DeliveryNo, DateOnly? ExpectedDate, DateOnly? OriginalDate, string Status, long? StockDocumentId,
    long? CreatedBy);
/// <summary>An order line with what is still free to plan: ordered − net received − planned on other open deliveries.</summary>
public sealed record DeliveryPoLine(long PoLineId, int LineNo, string MaterialCode, decimal Quantity, decimal NetReceived, decimal PlannedElsewhere);
public sealed record CleanDeliveryLine(long PoLineId, decimal PlannedQuantity, string? Note);

public interface IDeliveryRepository
{
    Task<IReadOnlyList<DeliveryDto>> ListByPoAsync(long tenantId, long poId, DateOnly today);
    Task<DeliveryDto?> GetAsync(long tenantId, long id, DateOnly today);
    Task<DeliveryHeadRow?> HeadAsync(long tenantId, long companyId, long id, bool forUpdate = false);
    Task<IReadOnlyList<DeliveryPoLine>> PoLinesAsync(long poId, long? excludeDeliveryId);
    Task<string> NextNoAsync(long poId);
    Task<long> InsertAsync(long tenantId, long poId, string no, DeliveryInput i, long userId);
    Task<bool> UpdateAsync(long id, DeliveryInput i, byte[] rowVersion, long userId);
    Task ReplaceLinesAsync(long tenantId, long deliveryId, IReadOnlyList<CleanDeliveryLine> lines, long userId);
    Task<bool> RescheduleAsync(long id, DateOnly date, string status, string reason, byte[] rowVersion, long userId);
    Task<bool> DispatchAsync(long id, string? carrier, string? vehicleNo, byte[] rowVersion, long userId);
    Task<bool> CancelAsync(long id, string reason, long userId);
    /// <summary>Planned lines of an open delivery, for a goods receipt.</summary>
    Task<IReadOnlyList<CleanDeliveryLine>> LinesAsync(long deliveryId);
    Task LinkReceiptAsync(long stockDocumentId, long deliveryId);
    /// <summary>Closes the open delivery a posted receipt was made for (DELIVERED, actual date = receipt date). Returns the delivery id, if any.</summary>
    Task<long?> CompleteByReceiptAsync(long stockDocumentId, DateOnly actualDate, long userId);
    /// <summary>Deliveries of an order addressed to the partner and already sent to it (portal).</summary>
    Task<IReadOnlyList<PortalDeliveryDto>> PortalListAsync(long tenantId, long partnerId, long poId);
    Task<DeliveryHeadRow?> PortalHeadAsync(long tenantId, long partnerId, long id);
    /// <summary>Cancels open deliveries of the order with nothing left to deliver on any of their lines (received through other receipts).</summary>
    Task<int> CloseFulfilledAsync(long poId, long userId);
}

/// <summary>
/// Delivery schedule of a purchase order: purchasing splits an approved order into shipments (what, when, which truck), the storekeeper of the
/// delivery warehouse is told when one is planned, dispatched, moved or cancelled, and makes the goods receipt for it; posting that receipt closes
/// the shipment with the actual date (on-time rate of the supplier = actual ≤ first promised date).
/// </summary>
public sealed class DeliveryService(IDeliveryRepository repo, IPurchaseOrderRepository pos, ICurrentUser me, IAuthorizationService authz, IDbSession db,
    IAuditService audit, INotificationService notifications, IClock clock)
{
    private const string Entity = "pur.Delivery";
    private static readonly string[] DeliverablePo = [PoStatus.Approved, PoStatus.Sent, PoStatus.PartiallyReceived];

    /// <summary>Buyers (order view) and storekeepers (stock view) both see the schedule.</summary>
    public async Task<IReadOnlyList<DeliveryDto>> ListByPoAsync(long poId)
    {
        await ViewPoAsync(poId);
        return await repo.ListByPoAsync(me.TenantId, poId, clock.Today);
    }

    public async Task<DeliveryDto> GetAsync(long id)
    {
        var head = await repo.HeadAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Đợt giao hàng", id);
        await ViewPoAsync(head.PoId);
        return (await repo.GetAsync(me.TenantId, id, clock.Today))!;
    }

    public async Task<DeliveryDto> CreateAsync(long poId, DeliveryInput input)
    {
        var po = await PoAsync(poId);
        var id = await db.InTransactionAsync(async () =>
        {
            var locked = await LockPoAsync(po.Id);
            var (date, lines) = await ValidateAsync(locked, input, null, requireDate: true);
            var no = await repo.NextNoAsync(po.Id);
            var newId = await repo.InsertAsync(me.TenantId, po.Id, no, input with { ExpectedDate = date }, me.UserId);
            await repo.ReplaceLinesAsync(me.TenantId, newId, lines, me.UserId);
            await audit.WriteAsync("CREATE", Entity, newId, null, new { po.PoNo, no, date, lines });
            await PurchaseOrderHandler.NotifyKeeperAsync(pos, notifications, me.TenantId, me.CompanyId, locked, $"Đợt giao {no} – đơn {po.PoNo}",
                $"Nhà cung cấp dự kiến giao ngày {date:dd/MM/yyyy} ({lines.Count} dòng vật tư).");
            return newId;
        });
        return (await repo.GetAsync(me.TenantId, id, clock.Today))!;
    }

    /// <summary>Lines, carrier and note of a delivery not yet on its way. The date is moved with <see cref="RescheduleAsync"/>.</summary>
    public async Task<DeliveryDto> UpdateAsync(long id, DeliveryInput input)
    {
        var head = await HeadAsync(id);
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            var po = await LockPoAsync(head.PoId);
            var cur = (await repo.HeadAsync(me.TenantId, me.CompanyId, id, forUpdate: true))!;
            if (cur.Status is not (DeliveryStatus.Scheduled or DeliveryStatus.Delayed))
                throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa đợt giao chưa xuất hàng.");
            var (_, lines) = await ValidateAsync(po, input, id, requireDate: false);
            if (!await repo.UpdateAsync(id, input, rv, me.UserId))
                throw new ConflictException("Đợt giao đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.ReplaceLinesAsync(me.TenantId, id, lines, me.UserId);
            await audit.WriteAsync("UPDATE", Entity, id, null, new { input.Carrier, input.VehicleNo, lines });
        });
        return (await repo.GetAsync(me.TenantId, id, clock.Today))!;
    }

    /// <summary>
    /// Moves the expected date (reason required). Later than the date first promised → DELAYED; back on or before it → SCHEDULED.
    /// A delivery already on its way stays IN_TRANSIT.
    /// </summary>
    public async Task<DeliveryDto> RescheduleAsync(long id, DeliveryRescheduleInput input)
    {
        var head = await HeadAsync(id);
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        var reason = AdminService.Required(input.Reason, "reason", 500);
        var date = input.ExpectedDate ?? throw ValidationException.For("expectedDate", "Nhập ngày giao mới.");
        if (!DeliveryStatus.Open.Contains(head.Status)) throw new BusinessRuleException("INVALID_STATUS", "Đợt giao đã nhận hoặc đã hủy.");
        if (date == head.ExpectedDate) throw ValidationException.For("expectedDate", "Ngày giao mới trùng ngày hiện tại.");
        if (date < clock.Today) throw ValidationException.For("expectedDate", "Ngày giao mới không được trước hôm nay.");
        var status = DeliveryStatus.AfterReschedule(head, date);
        await db.InTransactionAsync(async () =>
        {
            var po = await LockPoAsync(head.PoId);
            if (!await repo.RescheduleAsync(id, date, status, reason, rv, me.UserId))
                throw new ConflictException("Đợt giao đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("RESCHEDULE", Entity, id, new { head.ExpectedDate, head.Status }, new { ExpectedDate = date, Status = status, reason });
            await PurchaseOrderHandler.NotifyKeeperAsync(pos, notifications, me.TenantId, me.CompanyId, po, $"Đợt giao {head.DeliveryNo} – đơn {po.PoNo} đổi ngày",
                $"Ngày giao mới {date:dd/MM/yyyy} (trước: {head.ExpectedDate:dd/MM/yyyy}). Lý do: {reason}");
        });
        return (await repo.GetAsync(me.TenantId, id, clock.Today))!;
    }

    /// <summary>The supplier has dispatched the goods: IN_TRANSIT, with carrier / vehicle for the gate.</summary>
    public async Task<DeliveryDto> DispatchAsync(long id, DeliveryDispatchInput input)
    {
        var head = await HeadAsync(id);
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        if (head.Status is not (DeliveryStatus.Scheduled or DeliveryStatus.Delayed))
            throw new BusinessRuleException("INVALID_STATUS", "Chỉ xác nhận xuất hàng cho đợt đang chờ giao.");
        var carrier = AdminService.Optional(input.Carrier, "carrier", 150);
        var vehicle = AdminService.Optional(input.VehicleNo, "vehicleNo", 30);
        await db.InTransactionAsync(async () =>
        {
            var po = await LockPoAsync(head.PoId);
            if (!await repo.DispatchAsync(id, carrier, vehicle, rv, me.UserId))
                throw new ConflictException("Đợt giao đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("DISPATCH", Entity, id, new { head.Status }, new { Status = DeliveryStatus.InTransit, carrier, vehicle });
            await PurchaseOrderHandler.NotifyKeeperAsync(pos, notifications, me.TenantId, me.CompanyId, po, $"Đợt giao {head.DeliveryNo} – đơn {po.PoNo} đang trên đường",
                $"Dự kiến đến {head.ExpectedDate:dd/MM/yyyy}" + (vehicle is null ? "." : $", xe {vehicle}.") + (carrier is null ? "" : $" Đơn vị vận chuyển: {carrier}."));
        });
        return (await repo.GetAsync(me.TenantId, id, clock.Today))!;
    }

    public async Task<DeliveryDto> CancelAsync(long id, ReasonInput input)
    {
        var head = await HeadAsync(id);
        var reason = AdminService.Required(input.Reason, "reason", 500);
        if (!DeliveryStatus.Open.Contains(head.Status)) throw new BusinessRuleException("INVALID_STATUS", "Đợt giao đã nhận hoặc đã hủy.");
        await db.InTransactionAsync(async () =>
        {
            var po = await LockPoAsync(head.PoId);
            var cur = (await repo.HeadAsync(me.TenantId, me.CompanyId, id, forUpdate: true))!;
            if (cur.StockDocumentId is not null || await HasDraftReceiptAsync(id))
                throw new BusinessRuleException("DELIVERY_HAS_RECEIPT", "Đợt giao đã có phiếu nhập kho. Hủy phiếu nhập nháp trước.");
            if (!await repo.CancelAsync(id, reason, me.UserId))
                throw new ConflictException("Đợt giao vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("CANCEL", Entity, id, new { head.Status }, new { Status = DeliveryStatus.Cancelled, reason });
            await PurchaseOrderHandler.NotifyKeeperAsync(pos, notifications, me.TenantId, me.CompanyId, po, $"Đợt giao {head.DeliveryNo} – đơn {po.PoNo} đã hủy",
                $"Lý do: {reason}");
        });
        return (await repo.GetAsync(me.TenantId, id, clock.Today))!;
    }

    // ------------------------------------------------------------ helpers
    private async Task<bool> HasDraftReceiptAsync(long id) =>
        (await repo.GetAsync(me.TenantId, id, clock.Today))?.DraftReceiptId is not null;

    private async Task ViewPoAsync(long poId)
    {
        var permission = await authz.HasPermissionAsync(Permissions.Purchase.OrderView) ? Permissions.Purchase.OrderView : Permissions.Inventory.StockView;
        await authz.EnsurePermissionAsync(permission);
        var po = await pos.GetHeadAsync(me.TenantId, me.CompanyId, poId) ?? throw new NotFoundException("Đơn mua hàng", poId);
        await authz.EnsureProjectAccessAsync(po.ProjectId, permission);
    }

    private async Task<PoHeadRow> PoAsync(long poId)
    {
        await authz.EnsurePermissionAsync(Permissions.Purchase.OrderManage);
        var po = await pos.GetHeadAsync(me.TenantId, me.CompanyId, poId) ?? throw new NotFoundException("Đơn mua hàng", poId);
        await authz.EnsureProjectAccessAsync(po.ProjectId, Permissions.Purchase.OrderManage);
        return po;
    }

    private async Task<DeliveryHeadRow> HeadAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Purchase.OrderManage);
        var head = await repo.HeadAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Đợt giao hàng", id);
        await PoAsync(head.PoId);
        return head;
    }

    /// <summary>Locks the order (serialises planning against receipts and other deliveries) and checks it can still be delivered.</summary>
    private async Task<PoHeadRow> LockPoAsync(long poId)
    {
        var po = (await pos.GetHeadAsync(me.TenantId, me.CompanyId, poId, forUpdate: true))!;
        if (!DeliverablePo.Contains(po.Status))
            throw new BusinessRuleException("PO_NOT_DELIVERABLE", $"Đơn {po.PoNo} không ở trạng thái chờ giao hàng (đã duyệt / đã gửi / nhận một phần).");
        return po;
    }

    private async Task<(DateOnly? Date, List<CleanDeliveryLine> Lines)> ValidateAsync(PoHeadRow po, DeliveryInput i, long? deliveryId, bool requireDate)
    {
        var errors = new Dictionary<string, string[]>();
        DateOnly? date = null;
        if (requireDate)
        {
            if (i.ExpectedDate is not { } d) errors["expectedDate"] = ["Nhập ngày giao dự kiến."];
            else if (d < clock.Today) errors["expectedDate"] = ["Ngày giao dự kiến không được trước hôm nay."];
            else date = d;
        }
        if (i.Carrier?.Length > 150) errors["carrier"] = ["Tối đa 150 ký tự."];
        if (i.VehicleNo?.Length > 30) errors["vehicleNo"] = ["Tối đa 30 ký tự."];
        if (i.Note?.Length > 1000) errors["note"] = ["Tối đa 1000 ký tự."];
        var input = i.Lines ?? [];
        if (input.Count == 0) errors["lines"] = ["Chọn ít nhất một dòng vật tư cho đợt giao."];
        if (input.Count > 500) errors["lines"] = ["Tối đa 500 dòng."];
        var poLines = (await repo.PoLinesAsync(po.Id, deliveryId)).ToDictionary(l => l.PoLineId);
        var clean = new List<CleanDeliveryLine>();
        var seen = new HashSet<long>();
        for (var n = 0; n < input.Count && n < 500; n++)
        {
            var l = input[n];
            if (!poLines.TryGetValue(l.PoLineId, out var pl)) { errors[$"lines[{n}].poLineId"] = ["Dòng không thuộc đơn mua hàng."]; continue; }
            if (!seen.Add(l.PoLineId)) { errors[$"lines[{n}].poLineId"] = [$"Vật tư {pl.MaterialCode} bị lặp."]; continue; }
            if (l.PlannedQuantity <= 0) { errors[$"lines[{n}].plannedQuantity"] = ["Số lượng giao phải lớn hơn 0."]; continue; }
            var free = pl.Quantity - pl.NetReceived - pl.PlannedElsewhere;
            if (l.PlannedQuantity > free)
            {
                errors[$"lines[{n}].plannedQuantity"] = [$"{pl.MaterialCode}: còn {Math.Max(free, 0):0.####} chưa nhận / chưa xếp đợt giao khác."];
                continue;
            }
            if (l.Note?.Length > 500) { errors[$"lines[{n}].note"] = ["Tối đa 500 ký tự."]; continue; }
            clean.Add(new CleanDeliveryLine(l.PoLineId, l.PlannedQuantity, string.IsNullOrWhiteSpace(l.Note) ? null : l.Note.Trim()));
        }
        if (errors.Count > 0) throw new ValidationException("Đợt giao hàng không hợp lệ.", errors);
        return (date, clean);
    }
}

/// <summary>
/// Supplier side of the delivery schedule: on orders sent to it, the supplier confirms dispatch (vehicle, carrier) and reports a new date
/// (reason required, later than first promised = delayed). The storekeeper and the buyer who made the order are told. Planning, quantities and
/// cancelling stay with purchasing.
/// </summary>
public sealed class PortalDeliveryService(IDeliveryRepository repo, IPurchaseOrderRepository pos, Vendors.PortalContext portal, IDbSession db, IAuditService audit,
    INotificationService notifications, IClock clock)
{
    private const string Entity = "pur.Delivery";

    public async Task<IReadOnlyList<PortalDeliveryDto>> ListAsync(long poId)
    {
        var who = await portal.RequireAsync();
        return await repo.PortalListAsync(who.TenantId, who.PartnerId, poId);
    }

    public async Task<PortalDeliveryDto> DispatchAsync(long id, DeliveryDispatchInput input)
    {
        var (who, head) = await HeadAsync(id);
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        if (head.Status is not (DeliveryStatus.Scheduled or DeliveryStatus.Delayed))
            throw new BusinessRuleException("INVALID_STATUS", "Chỉ xác nhận xuất hàng cho đợt đang chờ giao.");
        var carrier = AdminService.Optional(input.Carrier, "carrier", 150);
        var vehicle = AdminService.Required(input.VehicleNo, "vehicleNo", 30);
        await db.InTransactionAsync(async () =>
        {
            var po = await LockPoAsync(who, head.PoId);
            if (!await repo.DispatchAsync(id, carrier, vehicle, rv, who.UserId))
                throw new ConflictException("Đợt giao vừa được cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("PORTAL_DISPATCH", Entity, id, new { head.Status }, new { Status = DeliveryStatus.InTransit, carrier, vehicle, partnerId = who.PartnerId });
            await NotifyAsync(po, $"NCC đã xuất hàng đợt {head.DeliveryNo} – đơn {po.PoNo}",
                $"Dự kiến đến {head.ExpectedDate:dd/MM/yyyy}, xe {vehicle}." + (carrier is null ? "" : $" Đơn vị vận chuyển: {carrier}."));
        });
        return await ReloadAsync(who, head.PoId, id);
    }

    public async Task<PortalDeliveryDto> RescheduleAsync(long id, DeliveryRescheduleInput input)
    {
        var (who, head) = await HeadAsync(id);
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        var reason = AdminService.Required(input.Reason, "reason", 480);
        var date = input.ExpectedDate ?? throw ValidationException.For("expectedDate", "Nhập ngày giao mới.");
        if (!DeliveryStatus.Open.Contains(head.Status)) throw new BusinessRuleException("INVALID_STATUS", "Đợt giao đã nhận hoặc đã hủy.");
        if (date == head.ExpectedDate) throw ValidationException.For("expectedDate", "Ngày giao mới trùng ngày hiện tại.");
        if (date < clock.Today) throw ValidationException.For("expectedDate", "Ngày giao mới không được trước hôm nay.");
        var status = DeliveryStatus.AfterReschedule(head, date);
        await db.InTransactionAsync(async () =>
        {
            var po = await LockPoAsync(who, head.PoId);
            if (!await repo.RescheduleAsync(id, date, status, $"NCC báo: {reason}", rv, who.UserId))
                throw new ConflictException("Đợt giao vừa được cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("PORTAL_RESCHEDULE", Entity, id, new { head.ExpectedDate, head.Status },
                new { ExpectedDate = date, Status = status, reason, partnerId = who.PartnerId });
            await NotifyAsync(po, $"NCC báo đổi ngày giao {head.DeliveryNo} – đơn {po.PoNo}",
                $"Ngày giao mới {date:dd/MM/yyyy} (trước: {head.ExpectedDate:dd/MM/yyyy}). Lý do: {reason}");
        });
        return await ReloadAsync(who, head.PoId, id);
    }

    private async Task<(Vendors.PortalIdentity Who, DeliveryHeadRow Head)> HeadAsync(long id)
    {
        var who = await portal.RequireAsync();
        var head = await repo.PortalHeadAsync(who.TenantId, who.PartnerId, id) ?? throw new NotFoundException("Đợt giao hàng", id);
        return (who, head);
    }

    private async Task<PoHeadRow> LockPoAsync(Vendors.PortalIdentity who, long poId)
    {
        var po = (await pos.GetHeadByIdAsync(who.TenantId, poId))!;
        po = (await pos.GetHeadAsync(who.TenantId, po.CompanyId, poId, forUpdate: true))!;
        if (po.SupplierPartnerId != who.PartnerId) throw new NotFoundException("Đợt giao hàng", poId);
        if (po.Status is not (PoStatus.Sent or PoStatus.PartiallyReceived))
            throw new BusinessRuleException("PO_NOT_DELIVERABLE", $"Đơn {po.PoNo} không còn chờ giao hàng.");
        return po;
    }

    /// <summary>Storekeeper of the delivery warehouse (receiving inbox) and the buyer who made the order.</summary>
    private async Task NotifyAsync(PoHeadRow po, string title, string body)
    {
        await PurchaseOrderHandler.NotifyKeeperAsync(pos, notifications, po.TenantId, po.CompanyId, po, title, body);
        if (po.CreatedBy is { } buyer) await notifications.NotifyAsync(po.TenantId, [buyer], "PURCHASE", title, body, "pur.PurchaseOrder", po.Id);
    }

    private async Task<PortalDeliveryDto> ReloadAsync(Vendors.PortalIdentity who, long poId, long id) =>
        (await repo.PortalListAsync(who.TenantId, who.PartnerId, poId)).Single(d => d.Id == id);
}

