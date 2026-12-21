using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Rfqs;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

public static class SupplierRequestType
{
    /// <summary>Advance before / during delivery: on approval one ADVANCE payable is created.</summary>
    public const string Advance = "ADVANCE";
    /// <summary>Payment of posted supplier invoices of the order, with optional recovery of the advance.</summary>
    public const string Payment = "PAYMENT";
    /// <summary>Final settlement of the order: recovers the rest of the advance and closes the order.</summary>
    public const string Settlement = "SETTLEMENT";
    public static readonly string[] All = [Advance, Payment, Settlement];
}

public static class SupplierRequestStatus
{
    public const string Draft = "DRAFT";
    public const string PendingApproval = "PENDING_APPROVAL";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Cancelled = "CANCELLED";
    public static readonly string[] All = [Draft, PendingApproval, Approved, Rejected, Cancelled];
    /// <summary>Not decided yet: reserves its advance recovery and its invoices.</summary>
    public static readonly string[] Live = [Draft, PendingApproval];
}

public sealed class SupplierRequestQuery : ListQuery
{
    public long? ProjectId { get; set; }
    public long? PoId { get; set; }
    public string? RequestType { get; set; }
}

public sealed record SupplierRequestListItem(long Id, string RequestNo, string RequestType, long PoId, string PoNo, long ProjectId, string ProjectCode, string ProjectName,
    long PartnerId, string PartnerName, DateOnly RequestDate, decimal GrossAmount, decimal AdvanceRecovery, decimal NetAmount, string Status, DateTime CreatedAt,
    string? CreatedByName);

public sealed record SupplierRequestItemDto(long Id, long PayableId, string PayableNo, string? InvoiceNo, DateOnly DueDate, decimal PayableAmount, decimal PayablePaid,
    decimal Amount, decimal Recovery);

public sealed record SupplierRequestDetail(long Id, string RequestNo, string RequestType, long PoId, string PoNo, string PoStatus, long ProjectId, string ProjectCode,
    string ProjectName, long PartnerId, string PartnerName, long? ContractId, string? ContractNo, DateOnly RequestDate, DateOnly? DueDate, string? Description,
    decimal GrossAmount, decimal AdvanceRecovery, decimal NetAmount, decimal? OrderedValue, decimal? ReceivedValue, decimal? DiscountValue, decimal? InvoicedValue,
    decimal? AdvancePaid, decimal? PaidValue, string Status, long? WorkflowInstanceId, long? PayableId, string? PayableNo, DateTime? ApprovedAt, string? CancelReason,
    string RowVersion, DateTime CreatedAt, long? CreatedBy, string? CreatedByName)
{
    public IReadOnlyList<SupplierRequestItemDto> Items { get; init; } = [];
    /// <summary>W2-03: warnings of a settlement not decided yet (see <see cref="PoPaymentPosition.SettlementWarnings"/>).</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

/// <summary>Posted supplier-invoice payable of the order that still has an amount not yet planned or paid.</summary>
public sealed record OpenInvoicePayable(long PayableId, string PayableNo, string? InvoiceNo, DateOnly DueDate, decimal Amount, decimal PaidAmount,
    decimal ScheduledAmount, decimal Unscheduled, string? InRequestNo);

/// <summary>
/// Money position of one purchase order. Goods values are before VAT (ordered, received, discount, invoiced); cash values include VAT (advance, paid, open).
/// AdvanceOutstanding = advance actually paid − recovery approved − recovery reserved by live requests.
/// </summary>
public sealed record PoPaymentPosition(long PoId, string PoNo, string PoStatus, long CompanyId, long ProjectId, long PartnerId, string PartnerName, long? ContractId,
    string? ContractNo, decimal OrderedSubtotal, decimal OrderedTotal, decimal ReceivedSubtotal, decimal DiscountValue, decimal InvoicedSubtotal, decimal InvoicedTotal,
    decimal AdvanceRequested, decimal AdvancePaid, decimal AdvanceUnpaid, decimal AdvanceRecovered, decimal AdvanceRecoveryPending, decimal InvoicePaid,
    decimal InvoiceOpen, bool Settled, int OpenDiscrepancies, int LiveRequests, decimal AcceptedSubtotal = 0, decimal InvoiceScheduled = 0,
    decimal DirectSubtotal = 0, decimal DirectConfirmedSubtotal = 0)
{
    public decimal AdvanceOutstanding => AdvancePaid - AdvanceRecovered - AdvanceRecoveryPending;
    /// <summary>
    /// M-03 (V104): the most cash (VAT included) that may go to the order's invoice payables (paid, offset by advance recovery or planned): the goods
    /// accepted – received net of returns, plus quantities delivered straight to site that posted invoices matched beyond the receipts, with the
    /// order's adjustment lines pro rata, less resolved discounts (<see cref="AcceptedSubtotal"/>) – at the invoices' average VAT rate. Invoices may be
    /// recorded ahead of the goods (flagged by the three-way match); the money waits for the goods.
    /// </summary>
    public decimal ReceivedCashCap => InvoicedSubtotal <= 0 ? 0
        : AcceptedSubtotal >= InvoicedSubtotal ? InvoicedTotal
        : Math.Round(Math.Max(AcceptedSubtotal, 0) * InvoicedTotal / InvoicedSubtotal, 2, MidpointRounding.AwayFromZero);
    /// <summary>Cash already paid (or offset) and planned on the order's invoice payables.</summary>
    public decimal InvoiceCashUsed => InvoicePaid + InvoiceScheduled;
    /// <summary>
    /// Received goods, plus goods delivered straight to site – confirmed by the site (V119, BAD-021: <c>DirectConfirmedSubtotal</c>, already costed) and,
    /// for orders without a confirmation, quantities posted invoices matched beyond the receipts (W2-03: <c>DirectSubtotal</c>, costed at settlement) –
    /// less resolved discounts: what the supplier may invoice in the end.
    /// </summary>
    public decimal SettledSubtotal => GoodsSubtotal - DiscountValue;
    /// <summary>Goods delivered at the order price: received net of returns + drop-ship (confirmed or matched by invoices).</summary>
    public decimal GoodsSubtotal => ReceivedSubtotal + DirectSubtotal + DirectConfirmedSubtotal;
    public IReadOnlyList<OpenInvoicePayable> OpenPayables { get; init; } = [];
    /// <summary>Why the order cannot be settled now (empty = settlement allowed).</summary>
    public IReadOnlyList<string> SettlementBlockers { get; init; } = [];
    /// <summary>W2-03: what the settlement will post that the user should know before approving (does not stop it).</summary>
    public IReadOnlyList<string> SettlementWarnings { get; init; } = [];
}

public sealed record SupplierRequestInput(string? RequestType, long PoId, DateOnly? RequestDate, DateOnly? DueDate, string? Description, decimal? Amount,
    IReadOnlyList<long>? PayableIds, decimal? AdvanceRecovery, string? RowVersion = null);

// persistence rows
public sealed record SupplierRequestHeadRow(long Id, long CompanyId, string RequestNo, string RequestType, long PoId, string PoNo, long ProjectId, long PartnerId,
    long? ContractId, DateOnly? DueDate, decimal GrossAmount, decimal AdvanceRecovery, string Status, long? CreatedBy);
public sealed record SupplierRequestItemRow(long Id, long PayableId, decimal Amount, decimal Recovery);
public sealed record CleanRequestItem(long PayableId, decimal Amount, decimal Recovery);
/// <summary>
/// V104: a line of the order at settlement – order line (SourceLineId = line id) or adjustment line (−adjustment id): what it committed and the goods
/// received net of returns at the order price (0 for an adjustment). W2-03 <c>DirectValue</c>: goods delivered straight to site WITHOUT a site
/// confirmation (quantity matched by posted invoices beyond the receipts and the confirmed drop-ship) at the order price – costed at settlement.
/// V119 <c>DirectConfirmedValue</c>: drop-ship confirmed by the site (already INCURRED, source PO_DELIVERY). <c>NetQuantity</c>: received net of returns;
/// <c>StockQuantity</c>: the part of it estimated still in stock (on hand of the material in the warehouses that received the line, capped), both in
/// the order's unit (BAD-022).
/// </summary>
public sealed record PoSettlementLine(long SourceLineId, int LineNo, long? CostCodeId, string? Description, decimal Committed, decimal ReceivedValue,
    decimal DirectValue = 0, decimal DirectConfirmedValue = 0, decimal NetQuantity = 0, decimal StockQuantity = 0, long? MaterialId = null)
{
    /// <summary>Goods of the line at the order price (variance is spread by it).</summary>
    public decimal GoodsValue => ReceivedValue + DirectValue + DirectConfirmedValue;
    /// <summary>
    /// BAD-022: share of the line's goods still in stock = stock quantity / (net received + drop-ship quantity); drop-ship never is in stock.
    /// All quantities are valued at the same order price, so the ratio of values is the ratio of quantities.
    /// </summary>
    public decimal StockRatio => GoodsValue <= 0 || NetQuantity <= 0 || ReceivedValue <= 0 ? 0
        : Math.Min(1m, StockQuantity / NetQuantity * ReceivedValue / GoodsValue);
}
public sealed record SettlementSnapshot(decimal OrderedValue, decimal ReceivedValue, decimal DiscountValue, decimal InvoicedValue, decimal AdvancePaid, decimal PaidValue);
public sealed record CleanSupplierRequest(string RequestType, long PoId, long ProjectId, long PartnerId, long? ContractId, DateOnly RequestDate, DateOnly? DueDate,
    string? Description, decimal Gross, decimal Recovery, SettlementSnapshot? Snapshot, IReadOnlyList<CleanRequestItem> Items);

public interface ISupplierPaymentRepository
{
    Task<PagedResult<SupplierRequestListItem>> ListAsync(long tenantId, long companyId, SupplierRequestQuery q, ProjectScope scope, long userId);
    Task<SupplierRequestHeadRow?> HeadAsync(long tenantId, long id, bool forUpdate = false);
    Task<SupplierRequestDetail?> GetAsync(long tenantId, long id);
    Task<IReadOnlyList<SupplierRequestItemRow>> ItemsAsync(long requestId);
    /// <summary>Locks the order row (UPDLOCK) when <paramref name="forUpdate"/>: every money decision on one order is serialised.</summary>
    Task<PoPaymentPosition?> PositionAsync(long tenantId, long poId, long? excludeRequestId, bool forUpdate = false);
    Task<IReadOnlyList<OpenInvoicePayable>> OpenPayablesAsync(long poId, long? excludeRequestId);
    /// <summary>Purchase order of a supplier-invoice payable (null for any other payable or an invoice without order).</summary>
    Task<long?> PoOfPayableAsync(long payableId);
    /// <summary>Order lines received short of the ordered quantity where the shortfall is not written off by a resolved RETURN discrepancy line.</summary>
    Task<IReadOnlyList<string>> UncoveredShortfallsAsync(long poId);
    Task<long> InsertAsync(long tenantId, long companyId, string no, CleanSupplierRequest r, long userId);
    Task<bool> UpdateAsync(long id, CleanSupplierRequest r, byte[] rowVersion, long userId);
    /// <summary>Refreshes gross / recovery (and the settlement snapshot) computed at submission or approval.</summary>
    Task UpdateAmountsAsync(long id, CleanSupplierRequest r, long userId);
    Task ReplaceItemsAsync(long tenantId, long id, IReadOnlyList<CleanRequestItem> items, long userId);
    Task<bool> SetStatusAsync(long id, string from, string to, long userId, string? reason = null);
    Task SetWorkflowAsync(long id, long instanceId, long userId);
    Task SetApprovedAsync(long id, long? payableId, long userId);
    Task LinkAdvancePayableAsync(long payableId, long requestId);
    Task<bool> ClosePoAsync(long poId, long userId);
    /// <summary>V104: order and adjustment lines of the order for the settlement adjustment of its commitment and price variance.</summary>
    Task<IReadOnlyList<PoSettlementLine>> SettlementLinesAsync(long poId);
    /// <summary>V104: records the settled value (Σ posted invoices before VAT) of a closed order.</summary>
    Task SetPoSettledSubtotalAsync(long poId, decimal settledSubtotal, long userId);
    /// <summary>
    /// W2-03: estimate of the order's goods still in stock at the order price – per order line the smaller of the quantity received net of returns and
    /// the quantity of the material now on hand in the warehouses that received it.
    /// </summary>
    Task<decimal> StockOnHandValueAsync(long poId);
}

/// <summary>
/// Supplier advance / payment / settlement requests ("đề nghị tạm ứng / thanh toán / quyết toán nhà cung cấp") per purchase order, approved through
/// workflow SUPPLIER_PAYMENT. They never move cash: approved payables are paid through the weekly payment plan and payment orders as before.
/// <list type="bullet">
/// <item>ADVANCE: total advances of the order ≤ order total; approval creates the ADVANCE payable.</item>
/// <item>PAYMENT: chooses posted invoice payables of the order (amount not yet planned/paid); the advance recovery (≤ advance paid and not yet
/// recovered) is spread over them and, on approval, offset against them as a non-cash payment.</item>
/// <item>SETTLEMENT: needs every receipt discrepancy resolved, every shortfall written off, the order fully and not over-invoiced, no advance
/// approved but unpaid; it recovers the whole remaining advance and closes the order (no more invoices, advances or receipts).</item>
/// </list>
/// Contract advances of ordinary contracts stay in Công nợ phải trả (one per contract) and contract payments in Hồ sơ thanh toán: these requests
/// are for purchase orders only (with or without a framework contract).
/// </summary>
public sealed class SupplierPaymentService(ISupplierPaymentRepository repo, SupplierRequestRules rules, ICurrentUser me, IAuthorizationService authz,
    IDbSession db, IAuditService audit, INumberingService numbering, WorkflowService workflow)
{
    internal const string Entity = "fin.SupplierPaymentRequest";

    private async Task<string> ViewPermissionAsync()
    {
        if (await authz.HasPermissionAsync(Permissions.Purchase.OrderView)) return Permissions.Purchase.OrderView;
        await authz.EnsurePermissionAsync(Permissions.Finance.PayableView);
        return Permissions.Finance.PayableView;
    }

    /// <summary>Buyers (order manage) and payables accountants (payable manage) both prepare requests.</summary>
    private async Task<string> ManagePermissionAsync()
    {
        if (await authz.HasPermissionAsync(Permissions.Purchase.OrderManage)) return Permissions.Purchase.OrderManage;
        await authz.EnsurePermissionAsync(Permissions.Finance.PayableManage);
        return Permissions.Finance.PayableManage;
    }

    public async Task<PagedResult<SupplierRequestListItem>> ListAsync(SupplierRequestQuery q)
    {
        var permission = await ViewPermissionAsync();
        if (q.Status is not null && !SupplierRequestStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        if (q.RequestType is not null && !SupplierRequestType.All.Contains(q.RequestType)) throw ValidationException.For("requestType", "Loại đề nghị không hợp lệ.");
        var scope = await authz.GetProjectScopeAsync(permission);
        return await repo.ListAsync(me.TenantId, me.CompanyId, q, scope, me.UserId);
    }

    public async Task<SupplierRequestDetail> GetAsync(long id)
    {
        var head = await HeadAsync(id, await ViewPermissionAsync());
        return await DetailAsync(head.Id);
    }

    /// <summary>W2-03: a settlement not decided yet carries the warnings of the order position (what approving it will post).</summary>
    private async Task<SupplierRequestDetail> DetailAsync(long id)
    {
        var d = (await repo.GetAsync(me.TenantId, id))!;
        if (d.RequestType != SupplierRequestType.Settlement || !SupplierRequestStatus.Live.Contains(d.Status)) return d;
        var pos = await repo.PositionAsync(me.TenantId, d.PoId, d.Id);
        return pos is null ? d : d with { Warnings = await rules.SettlementWarningsAsync(pos) };
    }

    /// <summary>Advance, invoices, payments and settlement readiness of an order (for the request form and the order screen).</summary>
    public async Task<PoPaymentPosition> PositionAsync(long poId, long? excludeRequestId)
    {
        var permission = await ViewPermissionAsync();
        var pos = await repo.PositionAsync(me.TenantId, poId, excludeRequestId);
        if (pos is null || pos.CompanyId != me.CompanyId) throw new NotFoundException("Đơn mua hàng", poId);
        await authz.EnsureProjectAccessAsync(pos.ProjectId, permission);
        return await rules.CompleteAsync(pos, excludeRequestId);
    }

    public async Task<SupplierRequestDetail> CreateAsync(SupplierRequestInput input)
    {
        var permission = await ManagePermissionAsync();
        var pos = await repo.PositionAsync(me.TenantId, input.PoId, null);
        if (pos is null || pos.CompanyId != me.CompanyId) throw ValidationException.For("poId", "Đơn mua hàng không tồn tại.");
        await authz.EnsureProjectAccessAsync(pos.ProjectId, permission);
        var id = await db.InTransactionAsync(async () =>
        {
            var clean = await rules.PrepareAsync(input, null);
            // one sequence per type: a sequence keeps the prefix it was created with
            var (seq, prefix) = clean.RequestType switch
            {
                SupplierRequestType.Advance => ("SUPPLIER_ADVANCE", "DNTU"), SupplierRequestType.Payment => ("SUPPLIER_PAYMENT", "DNTT"), _ => ("SUPPLIER_SETTLEMENT", "DNQT"),
            };
            var no = await numbering.NextAsync(seq, prefix);
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, no, clean, me.UserId);
            await repo.ReplaceItemsAsync(me.TenantId, newId, clean.Items, me.UserId);
            await audit.WriteAsync("CREATE", Entity, newId, null, new { no, clean.RequestType, pos.PoNo, clean.Gross, clean.Recovery, clean.Items });
            return newId;
        });
        return await DetailAsync(id);
    }

    public async Task<SupplierRequestDetail> UpdateAsync(long id, SupplierRequestInput input)
    {
        var head = await HeadAsync(id, await ManagePermissionAsync());
        if (head.Status != SupplierRequestStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa đề nghị ở trạng thái Nháp.");
        if (input.PoId != head.PoId || input.RequestType != head.RequestType) throw ValidationException.For("requestType", "Không đổi loại đề nghị hoặc đơn hàng.");
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            var clean = await rules.PrepareAsync(input, id);
            if (!await repo.UpdateAsync(id, clean, rv, me.UserId))
                throw new ConflictException("Đề nghị đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.ReplaceItemsAsync(me.TenantId, id, clean.Items, me.UserId);
            await audit.WriteAsync("UPDATE", Entity, id, null, new { clean.Gross, clean.Recovery, clean.Items });
        });
        return await DetailAsync(id);
    }

    /// <summary>Re-checks the request against the current order position (figures of a settlement are refreshed) and sends it for approval.</summary>
    public async Task<SupplierRequestDetail> SubmitAsync(long id)
    {
        var head = await HeadAsync(id, await ManagePermissionAsync());
        if (head.Status != SupplierRequestStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ trình duyệt đề nghị ở trạng thái Nháp.");
        await db.InTransactionAsync(async () =>
        {
            var locked = (await repo.HeadAsync(me.TenantId, id, forUpdate: true))!;
            if (locked.Status != SupplierRequestStatus.Draft) throw new ConflictException("Đề nghị vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            var items = await repo.ItemsAsync(id);
            var clean = await rules.PrepareAsync(new SupplierRequestInput(head.RequestType, head.PoId, null, head.DueDate, null, head.GrossAmount,
                items.Select(i => i.PayableId).ToList(), head.AdvanceRecovery), id, keepHeader: true);
            await repo.ReplaceItemsAsync(me.TenantId, id, clean.Items, me.UserId);
            await repo.UpdateAmountsAsync(id, clean, me.UserId);
            var title = head.RequestType switch
            {
                SupplierRequestType.Advance => "Đề nghị tạm ứng", SupplierRequestType.Payment => "Đề nghị thanh toán", _ => "Đề nghị quyết toán",
            };
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.SupplierPayment, id, head.RequestNo,
                $"{title} nhà cung cấp – đơn {head.PoNo} ({head.RequestNo})", clean.Gross - clean.Recovery, head.ProjectId, null));
            await repo.SetWorkflowAsync(id, instanceId, me.UserId);
            await audit.WriteAsync("SUBMIT", Entity, id, new { head.Status }, new { Status = SupplierRequestStatus.PendingApproval, instanceId, clean.Gross, clean.Recovery });
        });
        return await DetailAsync(id);
    }

    public async Task<SupplierRequestDetail> CancelAsync(long id, ReasonInput input)
    {
        var head = await HeadAsync(id, await ManagePermissionAsync());
        var reason = AdminService.Required(input.Reason, "reason", 1000);
        if (head.Status != SupplierRequestStatus.Draft)
            throw new BusinessRuleException("INVALID_STATUS", "Chỉ hủy đề nghị Nháp. Đề nghị đang chờ duyệt được rút lại trong quy trình phê duyệt.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetStatusAsync(id, SupplierRequestStatus.Draft, SupplierRequestStatus.Cancelled, me.UserId, reason))
                throw new ConflictException("Đề nghị vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("CANCEL", Entity, id, new { head.Status }, new { Status = SupplierRequestStatus.Cancelled, reason });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    private async Task<SupplierRequestHeadRow> HeadAsync(long id, string permission)
    {
        var head = await repo.HeadAsync(me.TenantId, id);
        if (head is null || head.CompanyId != me.CompanyId) throw new NotFoundException("Đề nghị thanh toán nhà cung cấp", id);
        await authz.EnsureProjectAccessAsync(head.ProjectId, permission);
        return head;
    }
}

/// <summary>Checks and amounts of supplier requests against the order position; shared by the service (create / submit) and the approval handler.</summary>
public sealed class SupplierRequestRules(ISupplierPaymentRepository repo, ICurrentUser me, IClock clock)
{
    public async Task<PoPaymentPosition> CompleteAsync(PoPaymentPosition pos, long? excludeRequestId)
    {
        var open = await repo.OpenPayablesAsync(pos.PoId, excludeRequestId);
        return pos with { OpenPayables = open, SettlementBlockers = await SettlementBlockersAsync(pos, open), SettlementWarnings = await SettlementWarningsAsync(pos) };
    }

    /// <summary>
    /// BAD-022 (V119, replaces the W2-03 "posted whole" warning): the price variance of a settlement (invoices − goods delivered at the order price) is
    /// split per order line: the share of its goods still in stock adjusts the stock value (REVALUATION document), the rest is project cost (INCURRED).
    /// The user is told the split before approving (estimate as of now; the approval recomputes it).
    /// </summary>
    public async Task<IReadOnlyList<string>> SettlementWarningsAsync(PoPaymentPosition p)
    {
        if (p.Settled) return [];
        var variance = p.InvoicedSubtotal - p.GoodsSubtotal;
        if (variance == 0) return [];
        var split = SupplierSettlementMath.Split(await repo.SettlementLinesAsync(p.PoId), variance);
        var stock = split.Values.Sum(x => x.Stock);
        if (stock == 0) return [];
        return [$"Chênh lệch giá {variance:N0} (hóa đơn so với giá đơn hàng): phần của hàng còn tồn kho {stock:N0} sẽ điều chỉnh giá trị tồn kho "
                + $"(phiếu điều chỉnh giá trị tồn), phần của hàng đã xuất / giao thẳng {variance - stock:N0} ghi vào chi phí dự án khi quyết toán. "
                + "Số liệu ước tính theo tồn hiện tại của vật tư ở các kho đã nhận hàng của đơn."];
    }

    private async Task<IReadOnlyList<string>> SettlementBlockersAsync(PoPaymentPosition p, IReadOnlyList<OpenInvoicePayable> open)
    {
        var b = new List<string>();
        if (p.Settled) { b.Add("Đơn hàng đã quyết toán."); return b; }
        // W2-03: an order delivered entirely straight to site (invoices matched, never received into a warehouse) is settled from its approved state
        if (p.PoStatus is not (PoStatus.Received or PoStatus.PartiallyReceived)
            && !(p.PoStatus is (PoStatus.Approved or PoStatus.Sent) && p.DirectSubtotal + p.DirectConfirmedSubtotal > 0)) b.Add("Đơn hàng chưa nhận hàng.");
        if (p.OpenDiscrepancies > 0) b.Add($"Còn {p.OpenDiscrepancies} biên bản sai lệch giao nhận chưa xử lý xong.");
        if (p.LiveRequests > 0) b.Add($"Còn {p.LiveRequests} đề nghị tạm ứng/thanh toán đang nháp hoặc chờ duyệt.");
        var shortfalls = await repo.UncoveredShortfallsAsync(p.PoId);
        if (shortfalls.Count > 0)
            b.Add($"Còn {shortfalls.Count} dòng chưa nhận đủ mà chưa chốt bằng biên bản sai lệch (xử lý 'Trả lại / không giao bù'): {string.Join(", ", shortfalls.Take(3))}{(shortfalls.Count > 3 ? "…" : "")}.");
        if (p.InvoicedSubtotal > p.SettledSubtotal + 1)
            b.Add($"Hóa đơn ({p.InvoicedSubtotal:N0}) vượt giá trị thực nhận (gồm hàng giao thẳng đã ghép hóa đơn) sau giảm giá ({p.SettledSubtotal:N0}) – điều chỉnh hóa đơn trước khi quyết toán.");
        else if (p.InvoicedSubtotal < p.SettledSubtotal - 1)
            b.Add($"Nhà cung cấp chưa xuất đủ hóa đơn: còn {p.SettledSubtotal - p.InvoicedSubtotal:N0} (chưa VAT).");
        if (p.AdvanceUnpaid > 0) b.Add($"Có tạm ứng đã duyệt nhưng chưa chi ({p.AdvanceUnpaid:N0}) – chi hoặc hủy công nợ tạm ứng trước khi quyết toán.");
        var room = open.Where(o => o.InRequestNo is null).Sum(o => o.Unscheduled);
        if (p.AdvanceOutstanding > room)
            b.Add($"Tạm ứng còn lại ({p.AdvanceOutstanding:N0}) lớn hơn số còn phải trả chưa lên kế hoạch ({room:N0}) – nhà cung cấp phải hoàn lại phần tạm ứng thừa.");
        return b;
    }

    /// <summary>Validates against the order position (order row locked) and computes amounts and items. Must run inside the write transaction.</summary>
    public async Task<CleanSupplierRequest> PrepareAsync(SupplierRequestInput i, long? requestId, bool keepHeader = false)
    {
        if (i.RequestType is null || !SupplierRequestType.All.Contains(i.RequestType)) throw ValidationException.For("requestType", "Chọn loại đề nghị.");
        var pos = (await repo.PositionAsync(me.TenantId, i.PoId, requestId, forUpdate: true))!;
        if (pos.Settled) throw new BusinessRuleException("PO_SETTLED", $"Đơn {pos.PoNo} đã quyết toán.");
        var date = i.RequestDate ?? clock.Today;
        if (!keepHeader && date > clock.Today) throw ValidationException.For("requestDate", "Ngày đề nghị không được ở tương lai.");
        if (i.DueDate is { } due && !keepHeader && due < date) throw ValidationException.For("dueDate", "Hạn thanh toán phải từ ngày đề nghị.");
        var description = AdminService.Optional(i.Description, "description", 1000);
        CleanSupplierRequest Clean(decimal gross, decimal recovery, IReadOnlyList<CleanRequestItem> items, SettlementSnapshot? snap = null) =>
            new(i.RequestType, pos.PoId, pos.ProjectId, pos.PartnerId, pos.ContractId, date, i.DueDate, description, gross, recovery, snap, items);

        switch (i.RequestType)
        {
            case SupplierRequestType.Advance:
            {
                if (pos.PoStatus is not (PoStatus.Approved or PoStatus.Sent or PoStatus.PartiallyReceived or PoStatus.Received))
                    throw new BusinessRuleException("PO_NOT_APPROVED", $"Đơn {pos.PoNo} chưa được duyệt hoặc đã đóng/hủy.");
                var amount = Math.Round(i.Amount ?? 0, 0);
                // a live request is already in AdvanceRequested unless it is the one being edited (excluded by the position query)
                var room = pos.OrderedTotal - pos.AdvanceRequested;
                if (amount <= 0 || amount > room)
                    throw ValidationException.For("amount", $"Số tiền tạm ứng phải > 0 và không vượt {Math.Max(room, 0):N0} (giá trị đơn hàng trừ các khoản tạm ứng khác).");
                return Clean(amount, 0, []);
            }
            case SupplierRequestType.Payment:
            {
                var ids = (i.PayableIds ?? []).Distinct().ToList();
                if (ids.Count == 0) throw ValidationException.For("payableIds", "Chọn ít nhất một hóa đơn cần thanh toán.");
                var open = (await repo.OpenPayablesAsync(pos.PoId, requestId)).ToDictionary(o => o.PayableId);
                var chosen = new List<OpenInvoicePayable>();
                foreach (var pid in ids)
                {
                    if (!open.TryGetValue(pid, out var o)) throw ValidationException.For("payableIds", "Có hóa đơn không thuộc đơn hàng hoặc đã thanh toán / hủy.");
                    if (o.InRequestNo is not null) throw new ConflictException($"Hóa đơn {o.InvoiceNo} đã nằm trong đề nghị {o.InRequestNo}.", "PAYABLE_IN_REQUEST");
                    if (o.Unscheduled <= 0) throw ValidationException.For("payableIds", $"Hóa đơn {o.InvoiceNo} đã lên kế hoạch chi hết.");
                    chosen.Add(o);
                }
                var gross = chosen.Sum(c => c.Unscheduled);
                var recovery = Math.Round(i.AdvanceRecovery ?? 0, 0);
                var max = Math.Min(Math.Max(pos.AdvanceOutstanding, 0), gross);
                if (recovery < 0 || recovery > max)
                    throw ValidationException.For("advanceRecovery", $"Khấu trừ tạm ứng từ 0 đến {max:N0} (tạm ứng đã chi chưa thu hồi, không vượt số đề nghị).");
                // M-03: the recovery settles the invoices – never for more than the goods received
                if (recovery > 0 && pos.InvoiceCashUsed + recovery > pos.ReceivedCashCap)
                    throw new BusinessRuleException(SupplierAdvanceGuard.ReceivedErrorCode,
                        $"Khấu trừ tạm ứng {recovery:N0} làm số đã thanh toán cho hóa đơn của đơn {pos.PoNo} vượt giá trị hàng đã nhận " +
                        $"({pos.ReceivedCashCap:N0} gồm VAT; đã chi / đã lên kế hoạch {pos.InvoiceCashUsed:N0}).");
                return Clean(gross, recovery, Spread(chosen, recovery));
            }
            default:
            {
                var full = await CompleteAsync(pos, requestId);
                if (full.SettlementBlockers.Count > 0)
                    throw new BusinessRuleException("SETTLEMENT_BLOCKED", "Chưa thể quyết toán đơn hàng: " + string.Join(" ", full.SettlementBlockers));
                var free = full.OpenPayables.Where(o => o.InRequestNo is null && o.Unscheduled > 0).ToList();
                var recovery = Math.Max(full.AdvanceOutstanding, 0);
                // W2-03: "received" of the settlement includes the goods delivered straight to site
                var snap = new SettlementSnapshot(pos.OrderedSubtotal, pos.GoodsSubtotal, pos.DiscountValue, pos.InvoicedSubtotal,
                    pos.AdvancePaid, pos.InvoicePaid);
                return Clean(free.Sum(o => o.Unscheduled), recovery, Spread(free, recovery), snap);
            }
        }
    }

    /// <summary>Spreads the recovery over the payables in due-date order; each payable takes at most its unplanned amount.</summary>
    private static List<CleanRequestItem> Spread(IReadOnlyList<OpenInvoicePayable> payables, decimal recovery)
    {
        var left = recovery;
        var items = new List<CleanRequestItem>();
        foreach (var o in payables.OrderBy(o => o.DueDate).ThenBy(o => o.PayableId))
        {
            var take = Math.Min(left, o.Unscheduled);
            left -= take;
            items.Add(new CleanRequestItem(o.PayableId, o.Unscheduled, take));
        }
        return items;
    }

    /// <summary>Used by the approval handler: the same checks as at submission, against the position at approval time.</summary>
    public Task<CleanSupplierRequest> RecheckAsync(SupplierRequestHeadRow head, IReadOnlyList<SupplierRequestItemRow> items) =>
        PrepareAsync(new SupplierRequestInput(head.RequestType, head.PoId, null, head.DueDate, null, head.GrossAmount, items.Select(x => x.PayableId).ToList(),
            head.AdvanceRecovery), head.Id, keepHeader: true);
}

/// <summary>
/// Approval of a supplier request. ADVANCE: creates the advance payable. PAYMENT / SETTLEMENT: the recovery of each item is offset against its
/// invoice payable (paid amount, no cash); a SETTLEMENT then closes the order. Anything that changed since submission is re-checked first.
/// </summary>
public sealed class SupplierPaymentHandler(ISupplierPaymentRepository repo, IFinanceRepository finance, SupplierRequestRules rules, IAuditService audit,
    ICurrentUser me, INumberingService numbering, IAuthorizationService authz, INotificationService notifications, IClock clock,
    Purchasing.LedgerPoster ledger, Inventory.StockRevaluation revaluation) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.SupplierPayment;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        var r = await repo.HeadAsync(me.TenantId, documentId);
        if (r is null || r.CompanyId != me.CompanyId) return false;
        foreach (var p in new[] { Permissions.Purchase.OrderView, Permissions.Finance.PayableView })
        {
            try { await authz.EnsureProjectAccessAsync(r.ProjectId, p); return true; }
            catch (AppException) { }
        }
        return false;
    }

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        var head = await repo.HeadAsync(me.TenantId, instance.DocumentId, forUpdate: true) ?? throw new NotFoundException("Đề nghị thanh toán nhà cung cấp", instance.DocumentId);
        if (head.Status != SupplierRequestStatus.PendingApproval) throw new BusinessRuleException("INVALID_STATUS", "Đề nghị không ở trạng thái chờ duyệt.");
        var clean = await rules.RecheckAsync(head, await repo.ItemsAsync(head.Id));
        long? payableId = null;
        if (head.RequestType == SupplierRequestType.Advance)
        {
            var no = await numbering.NextAsync("PAYABLE", "CNPT");
            payableId = await finance.InsertPayableAsync(me.TenantId, head.CompanyId, no, new PayableNew(head.PartnerId, head.ProjectId, null, "ADVANCE", null, null,
                null, $"Tạm ứng đơn hàng {head.PoNo} ({head.RequestNo})", clean.Gross, head.DueDate ?? clock.Today), me.UserId);
            await repo.LinkAdvancePayableAsync(payableId.Value, head.Id);
        }
        else
        {
            await repo.ReplaceItemsAsync(me.TenantId, head.Id, clean.Items, me.UserId);
            await repo.UpdateAmountsAsync(head.Id, clean, me.UserId);
            foreach (var it in clean.Items.Where(x => x.Recovery > 0))
                if (!await finance.AdjustPayableAsync(it.PayableId, 0, it.Recovery, me.UserId))
                    throw new ConflictException("Công nợ hóa đơn vừa thay đổi (đã lên kế hoạch chi). Trả lại đề nghị để lập lại.", "CONCURRENCY_CONFLICT");
            if (head.RequestType == SupplierRequestType.Settlement)
            {
                if (!await repo.ClosePoAsync(head.PoId, me.UserId)) throw new ConflictException("Đơn hàng vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
                await SettleLedgerAsync(head, clean.Snapshot!.InvoicedValue);
            }
        }
        await repo.SetApprovedAsync(head.Id, payableId, me.UserId);
        await audit.WriteAsync("APPROVE", SupplierPaymentService.Entity, head.Id, new { head.Status },
            new { Status = SupplierRequestStatus.Approved, clean.Gross, clean.Recovery, payableId, WorkflowInstanceId = instance.Id });
        if (head.CreatedBy is { } creator)
            await notifications.NotifyAsync(me.TenantId, [creator], "PURCHASE", $"Đề nghị {head.RequestNo} (đơn {head.PoNo}) đã được duyệt",
                head.RequestType == SupplierRequestType.Settlement ? "Đơn hàng đã quyết toán và đóng." : "Kế toán đưa khoản chi vào kế hoạch thanh toán.",
                SupplierPaymentService.Entity, head.Id);
    }

    /// <summary>
    /// M-02 / M-06 (V104): a settled order costs exactly its posted invoices (before VAT). Per order line, in the order's currency:
    /// <list type="bullet">
    /// <item>V119 (BAD-021) drop-ship confirmed by the site: already INCURRED when confirmed (source PO_DELIVERY) – never posted again here.</item>
    /// <item>W2-03 drop-ship WITHOUT a confirmation (orders from before V119: quantity matched by posted invoices beyond the receipts and the confirmed
    /// drop-ship), at the order price: posted INCURRED here, once (the order is closed: no receipt can follow).</item>
    /// <item>price variance V = (invoiced − goods at order prices) spread over the lines by their goods value (discounts, invoice price differences, the
    /// order's adjustment lines). BAD-022: the line's share is split by quantity – stock share = V_line × stock qty / (net received + drop-ship qty),
    /// where stock qty = min(net received, on hand of the material in the warehouses that received the line); it adjusts the stock value
    /// (<see cref="Inventory.StockRevaluation"/>); the rest (goods issued or delivered straight to site) is INCURRED on the line's CBS.</item>
    /// <item>commitment adjustment = goods value + V − committed: brings COMMITTED down (short delivery, returns, discounts) to the invoiced value;
    /// adjustment lines are folded into the variance, so their own commitment is released.</item>
    /// </list>
    /// Source PO_SETTLEMENT / order / line: posted once (unique index of the ledger; a closed order cannot be settled again). The rows follow the order's
    /// WBS split when read (V110, fin.fn_ProjectCostAllocated).
    /// </summary>
    private async Task SettleLedgerAsync(SupplierRequestHeadRow head, decimal invoiced)
    {
        var lines = await repo.SettlementLinesAsync(head.PoId);
        var variance = invoiced - lines.Sum(l => l.GoodsValue);
        var split = SupplierSettlementMath.Split(lines, variance);
        // BAD-022: the stock share goes to the stock value; what the stock cannot absorb stays project cost
        var applied = await revaluation.ApplyAsync(head.CompanyId, head.PoId, lines.Where(l => split.TryGetValue(l.SourceLineId, out var x) && x.Stock != 0)
            .Select(l => new Inventory.StockRevaluation.Item(l.SourceLineId, split[l.SourceLineId].Stock,
                $"{head.PoNo} dòng {l.LineNo}: chênh lệch giá của hàng còn tồn ({head.RequestNo})")).ToList());
        var postings = new List<Purchasing.LedgerPosting>();
        foreach (var l in lines)
        {
            var (share, _) = split.GetValueOrDefault(l.SourceLineId);
            var toStock = applied.GetValueOrDefault(l.SourceLineId);
            var relief = l.GoodsValue + share - l.Committed;
            if (relief != 0)
                postings.Add(new Purchasing.LedgerPosting(head.ProjectId, Ledger.Cost, Ledger.Committed, l.CostCodeId, head.PartnerId, relief, Ledger.SourcePoSettlement,
                    head.PoId, l.SourceLineId, $"{head.PoNo}: quyết toán – điều chỉnh cam kết dòng {l.LineNo} theo giá trị hóa đơn ({head.RequestNo})"));
            var cost = share - toStock;
            var incurred = l.DirectValue + cost;
            if (incurred != 0)
                postings.Add(new Purchasing.LedgerPosting(head.ProjectId, Ledger.Cost, Ledger.Incurred, l.CostCodeId, head.PartnerId, incurred, Ledger.SourcePoSettlement,
                    head.PoId, l.SourceLineId, (l.DirectValue == 0
                        ? $"{head.PoNo}: quyết toán – chênh lệch giá hóa đơn dòng {l.LineNo} của hàng đã xuất / giao thẳng {cost:N0}"
                        : $"{head.PoNo}: quyết toán – hàng giao thẳng công trình chưa xác nhận dòng {l.LineNo} {l.DirectValue:N0}"
                          + (cost != 0 ? $", chênh lệch giá {cost:N0}" : ""))
                        + (toStock != 0 ? $" (phần của hàng còn tồn {toStock:N0} điều chỉnh giá trị tồn kho)" : "") + $" ({head.RequestNo})"));
        }
        if (variance != 0 && lines.All(l => l.GoodsValue <= 0))
        {
            // nothing left in stock from the order (everything returned) but invoices remain: the whole amount is the order's cost
            postings.Add(new Purchasing.LedgerPosting(head.ProjectId, Ledger.Cost, Ledger.Committed, null, head.PartnerId, variance, Ledger.SourcePoSettlement,
                head.PoId, 0, $"{head.PoNo}: quyết toán – cam kết theo hóa đơn ({head.RequestNo})"));
            postings.Add(new Purchasing.LedgerPosting(head.ProjectId, Ledger.Cost, Ledger.Incurred, null, head.PartnerId, variance, Ledger.SourcePoSettlement,
                head.PoId, 0, $"{head.PoNo}: quyết toán – chi phí theo hóa đơn không còn hàng nhập kho ({head.RequestNo})"));
        }
        await ledger.PostAsync(me.TenantId, head.CompanyId, postings);
        await repo.SetPoSettledSubtotalAsync(head.PoId, invoiced, me.UserId);
    }

    public async Task OnRejectedAsync(InstanceRow instance)
    {
        var head = await repo.HeadAsync(me.TenantId, instance.DocumentId, forUpdate: true) ?? throw new NotFoundException("Đề nghị thanh toán nhà cung cấp", instance.DocumentId);
        await repo.SetStatusAsync(head.Id, SupplierRequestStatus.PendingApproval, SupplierRequestStatus.Rejected, me.UserId);
        await audit.WriteAsync("WORKFLOW_REJECTED", SupplierPaymentService.Entity, head.Id, new { head.Status },
            new { Status = SupplierRequestStatus.Rejected, WorkflowInstanceId = instance.Id });
        if (head.CreatedBy is { } creator)
            await notifications.NotifyAsync(me.TenantId, [creator], "PURCHASE", $"Đề nghị {head.RequestNo} (đơn {head.PoNo}) bị từ chối", null,
                SupplierPaymentService.Entity, head.Id);
    }

    public Task OnReturnedAsync(InstanceRow instance) => BackToDraftAsync(instance, "RETURNED");
    public Task OnCancelledAsync(InstanceRow instance) => BackToDraftAsync(instance, "CANCELLED");

    private async Task BackToDraftAsync(InstanceRow instance, string outcome)
    {
        var head = await repo.HeadAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Đề nghị thanh toán nhà cung cấp", instance.DocumentId);
        await repo.SetStatusAsync(head.Id, SupplierRequestStatus.PendingApproval, SupplierRequestStatus.Draft, me.UserId);
        await audit.WriteAsync("WORKFLOW_" + outcome, SupplierPaymentService.Entity, head.Id, new { head.Status },
            new { Status = SupplierRequestStatus.Draft, WorkflowInstanceId = instance.Id });
    }
}

/// <summary>
/// Cash guard for invoice payables of a purchase order that still carries a paid, not yet recovered supplier advance (BUG-KT-02).
/// The advance is recovered only by offsetting it against the order's invoice payables (PAYMENT / SETTLEMENT request), so the payment plan and the
/// payment orders must leave, over all open invoice payables of the order, an unplanned amount at least equal to that advance:
/// Σ (Amount − Paid − Scheduled) of the order's invoice payables − new reservation ≥ advance paid − advance recovery approved.
/// Recovery reserved by a live request is not deducted twice: on approval it is taken from the unplanned amount of that request's invoices.
/// </summary>
public sealed class SupplierAdvanceGuard(ISupplierPaymentRepository repo, ICurrentUser me)
{
    public const string ErrorCode = "ADVANCE_NOT_RECOVERED";
    /// <summary>M-03 (V104): cash for the order's invoices beyond the goods received.</summary>
    public const string ReceivedErrorCode = "PAYMENT_EXCEEDS_RECEIVED";

    /// <summary>Locks the order (UPDLOCK, before the payable – the lock order of supplier request approval) of an invoice payable; null otherwise.</summary>
    public async Task<PoPaymentPosition?> LockOrderAsync(long payableId)
    {
        if (await repo.PoOfPayableAsync(payableId) is not { } poId) return null;
        return await repo.PositionAsync(me.TenantId, poId, null, forUpdate: true);
    }

    private static decimal Unrecovered(PoPaymentPosition pos) => Math.Max(pos.AdvancePaid - pos.AdvanceRecovered, 0);

    /// <summary>
    /// Refuses <paramref name="extra"/> more cash reserved on invoice payable <paramref name="p"/> (0 = re-check of an amount already reserved, at
    /// payment-order time) when it would leave less unplanned invoice amount of the order than its unrecovered advance.
    /// </summary>
    public async Task EnsureAsync(PoPaymentPosition? pos, PayableRow p, decimal extra)
    {
        if (pos is null) return;
        // M-03: invoices may be recorded ahead of the goods, but cash for them (paid, offset, planned) never exceeds the goods received
        if (pos.InvoiceCashUsed + extra > pos.ReceivedCashCap)
            throw new BusinessRuleException(ReceivedErrorCode, extra > 0
                ? $"Đơn mua {pos.PoNo}: hàng đã nhận (trừ hàng trả lại, giảm giá) tương ứng {pos.ReceivedCashCap:N0} gồm VAT, đã chi / đã lên kế hoạch " +
                  $"{pos.InvoiceCashUsed:N0} – công nợ {p.PayableNo} chỉ được lên kế hoạch thêm tối đa {Math.Max(pos.ReceivedCashCap - pos.InvoiceCashUsed, 0):N0}. " +
                  "Chờ nhập kho phần hàng còn lại rồi mới chi."
                : $"Đơn mua {pos.PoNo}: số đã chi và đã lên kế hoạch cho hóa đơn ({pos.InvoiceCashUsed:N0}) vượt giá trị hàng đã nhận ({pos.ReceivedCashCap:N0} " +
                  $"gồm VAT) – có hàng trả lại hoặc giảm giá sau khi lập kế hoạch. Giảm số tiền của khoản chi {p.PayableNo} trước khi lập lệnh chi.");
        var unrecovered = Unrecovered(pos);
        if (unrecovered <= 0) return;
        var unplanned = (await repo.OpenPayablesAsync(pos.PoId, null)).Sum(o => Math.Max(o.Unscheduled, 0));
        var room = unplanned - unrecovered;
        if (extra <= room) return;
        var how = $"Lập đề nghị thanh toán nhà cung cấp loại Thanh toán (PAYMENT) cho hóa đơn của đơn {pos.PoNo} có khấu trừ tạm ứng, " +
                  "duyệt đề nghị rồi mới đưa phần còn lại vào kế hoạch chi.";
        if (extra > 0)
            throw new BusinessRuleException(ErrorCode,
                $"Đơn mua {pos.PoNo} còn tạm ứng đã chi chưa thu hồi {unrecovered:N0}. Công nợ {p.PayableNo} chỉ được lên kế hoạch chi tối đa " +
                $"{Math.Max(room, 0):N0} (phần còn phải trả của đơn trừ tạm ứng chưa thu hồi) – không chi vượt giá trị hàng nhận. {how}");
        throw new BusinessRuleException(ErrorCode,
            $"Đơn mua {pos.PoNo} còn tạm ứng đã chi chưa thu hồi {unrecovered:N0} nhưng phần còn phải trả chưa lên kế hoạch chỉ còn {unplanned:N0}: " +
            $"lệnh chi cho {p.PayableNo} sẽ làm tổng tiền chi vượt giá trị hàng nhận. Đóng kế hoạch để giải phóng khoản chi, sau đó {how}");
    }
}

/// <summary>
/// Settlement arithmetic shared by the approval (postings) and the warning shown before it. The variance is spread over the lines with goods by their goods
/// value (2 decimals, the last line takes the remainder – as since V104); BAD-022: each line's share is split, by quantity, into the part of its goods
/// still in stock (<see cref="PoSettlementLine.StockRatio"/>) and the rest.
/// </summary>
public static class SupplierSettlementMath
{
    public static Dictionary<long, (decimal Share, decimal Stock)> Split(IReadOnlyList<PoSettlementLine> lines, decimal variance)
    {
        var result = new Dictionary<long, (decimal, decimal)>();
        var goods = lines.Where(l => l.GoodsValue > 0).ToList();
        if (variance == 0 || goods.Count == 0) return result;
        var goodsValue = goods.Sum(l => l.GoodsValue);
        var left = variance;
        for (var n = 0; n < goods.Count; n++)
        {
            var share = n == goods.Count - 1 ? left : Math.Round(variance * goods[n].GoodsValue / goodsValue, 2, MidpointRounding.AwayFromZero);
            left -= share;
            result[goods[n].SourceLineId] = (share, Math.Round(share * goods[n].StockRatio, 2, MidpointRounding.AwayFromZero));
        }
        return result;
    }
}
