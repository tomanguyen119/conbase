using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Rfqs;
using Conbase.Application.Vendors;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Purchasing;

public sealed class PoQuery : ListQuery
{
    public long? ProjectId { get; set; }
    public long? SupplierPartnerId { get; set; }
}

public sealed record PoListItem(long Id, string PoNo, long ProjectId, string ProjectCode, string ProjectName, long SupplierPartnerId, string SupplierName,
    DateOnly OrderDate, DateOnly? ExpectedDeliveryDate, decimal SubtotalAmount, decimal TotalAmount, string CurrencyCode, string Status, string? RfqNo);

public sealed record PoLineDto(long Id, int LineNo, long MaterialId, string MaterialCode, string MaterialName, string? Description, long UomId, string UomCode,
    decimal Quantity, decimal UnitPrice, decimal VatRate, decimal Amount, long? PrLineId, string? PrNo, long? AwardLineId, long? BoqItemId, string? BoqItemNo,
    long? CostCodeId, string? CostCode, decimal ReceivedQuantity, decimal? BaseFactor = null, string? BaseUomCode = null);

public sealed record PoDetail(long Id, string PoNo, long ProjectId, string ProjectCode, string ProjectName, long SupplierPartnerId, string SupplierName,
    string? SupplierTaxCode, long? RfqAwardId, long? RfqId, string? RfqNo, DateOnly OrderDate, DateOnly? ExpectedDeliveryDate, string CurrencyCode,
    string? PaymentTerms, decimal SubtotalAmount, decimal VatAmount, decimal TotalAmount, long? WorkflowInstanceId, string Status, string RowVersion,
    DateTime CreatedAt, long? CreatedBy, string? CreatedByName, decimal LedgerCommitted, IReadOnlyList<PoLineDto> Lines, long? ContractId = null,
    string? ContractNo = null, long? DeliveryWarehouseId = null, string? DeliveryWarehouseName = null)
{
    /// <summary>V098: adjustment lines from the award's quotation (discount / shipping / other) – SubtotalAmount and VatAmount include them.</summary>
    public IReadOnlyList<AdjustmentLineDto> Adjustments { get; init; } = [];
}

/// <summary>UomId: the unit ordered (default the material's base unit; another unit only on a free line with a declared conversion). BaseFactor is
/// computed by the server.</summary>
public sealed record PoLineInput(long MaterialId, string? Description, decimal Quantity, decimal UnitPrice, decimal VatRate, long? PrLineId, long? AwardLineId,
    long? BoqItemId, long? CostCodeId, long? UomId = null, decimal? BaseFactor = null);
public sealed record PoInput(long ProjectId, long SupplierPartnerId, long? RfqAwardId, DateOnly? OrderDate, DateOnly? ExpectedDeliveryDate, string CurrencyCode,
    string? PaymentTerms, IReadOnlyList<PoLineInput> Lines, string? RowVersion = null, long? ContractId = null, long? DeliveryWarehouseId = null);
public sealed record PoFromAwardInput(DateOnly? OrderDate, DateOnly? ExpectedDeliveryDate, string? PaymentTerms, long? DeliveryWarehouseId = null);
/// <summary>
/// VatRate applies to every generated line (editable per line while the order is a draft). With ContractId (a framework contract of the supplier)
/// only the request lines whose material is in the contract's price list are ordered, at the contract's prices and VAT.
/// </summary>
public sealed record PoFromPrInput(long SupplierPartnerId, DateOnly? OrderDate, DateOnly? ExpectedDeliveryDate, string CurrencyCode, string? PaymentTerms, decimal VatRate,
    long? ContractId = null, long? DeliveryWarehouseId = null);

// framework contracts (price lists) usable by purchase orders
public sealed record FrameworkRef(long Id, string ContractNo, long CompanyId, long PartnerId, long CurrencyId, string CurrencyCode, string Status, bool IsFramework,
    DateOnly? EffectiveDate, DateOnly? ExpiryDate, decimal? FrameworkCeiling, decimal Ordered);
public sealed record FrameworkItem(long MaterialId, decimal UnitPrice, decimal VatRate, decimal? MaxQuantity, decimal Ordered);
public sealed record FrameworkPriceOption(long MaterialId, string MaterialCode, string MaterialName, string UomCode, decimal UnitPrice, decimal VatRate,
    decimal? MaxQuantity, decimal OrderedQuantity);
public sealed record FrameworkContractOption(long Id, string ContractNo, string ContractName, long PartnerId, string PartnerName, string ProjectCode,
    DateOnly? EffectiveDate, DateOnly? ExpiryDate, string CurrencyCode, decimal? FrameworkCeiling, decimal Ordered)
{
    public IReadOnlyList<FrameworkPriceOption> Items { get; init; } = [];
}
public sealed record DeliveryWarehouseRef(long Id, string WarehouseCode, string WarehouseName, string WarehouseType, long? ProjectId, string Status, long? KeeperUserId);

public sealed record PoHeadRow(long Id, long TenantId, long CompanyId, string PoNo, long ProjectId, long SupplierPartnerId, long? RfqAwardId,
    decimal TotalAmount, string Status, long? CreatedBy, long? ContractId = null, long? DeliveryWarehouseId = null, DateOnly? ExpectedDeliveryDate = null);
public sealed record PoLineRow(long Id, long MaterialId, decimal Quantity, decimal Amount, long? PrLineId, long? CostCodeId, decimal ReceivedQuantity, string Description);
public sealed record AwardLineRemaining(long Id, long AwardId, long RfqLineId, long? MaterialId, string Description, long UomId, decimal Quantity, decimal UnitPrice,
    decimal VatRate, decimal Reserved, long? PrLineId, long? BoqItemId);
public sealed record AwardSource(long Id, long RfqId, string RfqNo, string RfqType, long ProjectId, long PartnerId, long CurrencyId, string CurrencyCode,
    string Status, string? PaymentTerms, long? WorkPackageId);
public sealed record SupplierRef(long Id, string PartnerName, bool IsSupplier, string Status, string? ApprovalStatus);

// portal
public sealed record PortalPoListItem(long Id, string PoNo, string CompanyName, string ProjectName, DateOnly OrderDate, DateOnly? ExpectedDeliveryDate,
    decimal TotalAmount, string CurrencyCode, string Status);
public sealed record PortalPoLine(int LineNo, string MaterialName, string? Description, string UomCode, decimal Quantity, decimal UnitPrice, decimal VatRate, decimal Amount);
public sealed record PortalPoDetail(long Id, string PoNo, string CompanyName, string ProjectName, string? ProjectAddress, DateOnly OrderDate, DateOnly? ExpectedDeliveryDate,
    string CurrencyCode, string? PaymentTerms, decimal SubtotalAmount, decimal VatAmount, decimal TotalAmount, string Status, IReadOnlyList<PortalPoLine> Lines)
{
    public IReadOnlyList<AdjustmentLineDto> Adjustments { get; init; } = [];
}
/// <summary>Value (excl. VAT) of the award lines already on other live orders of the award, and the quoted adjustments those orders carry (gross).</summary>
public sealed record AwardAdjustmentUsage(decimal OrderedBase, IReadOnlyDictionary<string, decimal> Carried);

public interface IPurchaseOrderRepository
{
    Task<PagedResult<PoListItem>> ListAsync(long tenantId, long companyId, PoQuery q, ProjectScope scope, long userId);
    Task<PoHeadRow?> GetHeadAsync(long tenantId, long companyId, long id, bool forUpdate = false);
    Task<PoHeadRow?> GetHeadByIdAsync(long tenantId, long id);
    Task<PoDetail?> GetAsync(long tenantId, long id);
    Task<IReadOnlyList<PoLineRow>> LinesAsync(long poId);
    Task<SupplierRef?> SupplierAsync(long tenantId, long partnerId);
    Task<AwardSource?> AwardAsync(long tenantId, long companyId, long awardId, bool forUpdate = false);
    Task<IReadOnlyList<AwardLineRemaining>> AwardRemainingAsync(long awardId, long? excludePoId);
    Task<bool> AwardHasContractAsync(long awardId);
    Task<QuoteAdjustments?> AwardQuoteAdjustmentsAsync(long awardId);
    Task<AwardAdjustmentUsage> AwardAdjustmentUsageAsync(long awardId, long? excludePoId);
    Task ReplaceAdjustmentsAsync(long tenantId, long poId, IReadOnlyList<AdjustmentLine> items, long userId);
    Task<IReadOnlyList<AdjustmentLineDto>> AdjustmentsAsync(long poId);
    Task<long?> FindCurrencyIdAsync(string code);
    Task<long> InsertAsync(long tenantId, long companyId, string poNo, PoInput input, DateOnly orderDate, long currencyId, long userId);
    Task<bool> UpdateAsync(long id, PoInput input, DateOnly orderDate, long currencyId, byte[] rowVersion, long userId);
    Task ReplaceLinesAsync(long tenantId, long poId, IReadOnlyList<CleanPoLine> lines, long userId);
    Task SetStatusAsync(long id, string status, long userId);
    Task SetWorkflowAsync(long id, long instanceId, long userId);
    Task<IReadOnlyList<long>> PortalUserIdsAsync(long tenantId, long partnerId);
    Task<string?> SupplierEmailAsync(long tenantId, long partnerId);
    Task QueueEmailAsync(long tenantId, string recipient, string subject, string body);
    Task<PagedResult<PortalPoListItem>> PortalListAsync(long tenantId, long partnerId, ListQuery q);
    Task<PortalPoDetail?> PortalGetAsync(long tenantId, long partnerId, long id);
    // framework contracts & delivery warehouse
    Task<FrameworkRef?> FrameworkAsync(long tenantId, long contractId, long? excludePoId, bool forUpdate = false);
    Task<IReadOnlyList<FrameworkItem>> FrameworkItemsAsync(long contractId, long? excludePoId, DateOnly onDate);
    Task<IReadOnlyList<FrameworkContractOption>> FrameworkContractsAsync(long tenantId, long companyId, long? supplierPartnerId, DateOnly onDate);
    Task<DeliveryWarehouseRef?> WarehouseAsync(long tenantId, long companyId, long warehouseId);
    /// <summary>The project's only active site warehouse (null when there is none or more than one).</summary>
    Task<long?> SoleSiteWarehouseAsync(long tenantId, long companyId, long projectId);
}

public sealed record CleanPoLine(long MaterialId, string Description, long UomId, decimal Quantity, decimal UnitPrice, decimal VatRate, long? PrLineId,
    long? AwardLineId, long? BoqItemId, long? CostCodeId, decimal? BaseFactor = null);

/// <summary>
/// Purchase orders. A PO commits cost only once approved (workflow PURCHASE_ORDER): approval posts one COMMITTED ledger entry per line (excl. VAT).
/// Quantities can never exceed what was approved upstream: per award line (price fixed by the award) and per purchase-request line.
/// </summary>
public sealed class PurchaseOrderService(
    IPurchaseOrderRepository repo, IPurchaseRequestRepository prs, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit,
    INumberingService numbering, WorkflowService workflow, LedgerPoster ledger, INotificationService notifications, IClock clock,
    Materials.UomConverter converter)
{
    public async Task<PagedResult<PoListItem>> ListAsync(PoQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Purchase.OrderView);
        if (q.Status is not null && !PoStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        var scope = await authz.GetProjectScopeAsync(Permissions.Purchase.OrderView);
        return await repo.ListAsync(me.TenantId, me.CompanyId, q, scope, me.UserId);
    }

    public async Task<PoDetail> GetAsync(long id)
    {
        var head = await HeadAsync(id, Permissions.Purchase.OrderView);
        return (await repo.GetAsync(me.TenantId, head.Id))!;
    }

    public async Task<PoDetail> CreateAsync(PoInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Purchase.OrderManage);
        await authz.EnsureProjectAccessAsync(input.ProjectId, Permissions.Purchase.OrderManage);
        var id = await db.InTransactionAsync(async () =>
        {
            var (clean, orderDate, currencyId) = await ValidateAsync(input, null);
            var no = await numbering.NextAsync("PURCHASE_ORDER", "DMH");
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, no, clean, orderDate, currencyId, me.UserId);
            var adjustments = await AdjustmentsForAsync(clean, null);
            await repo.ReplaceAdjustmentsAsync(me.TenantId, newId, adjustments, me.UserId);
            await repo.ReplaceLinesAsync(me.TenantId, newId, Lines(clean), me.UserId);
            await audit.WriteAsync("CREATE", "pur.PurchaseOrder", newId, null, new { clean, adjustments });
            return newId;
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    /// <summary>Draft PO for the not-yet-ordered quantities of an approved award, at the awarded prices.</summary>
    public async Task<PoDetail> CreateFromAwardAsync(long awardId, PoFromAwardInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Purchase.OrderManage);
        var award = await repo.AwardAsync(me.TenantId, me.CompanyId, awardId) ?? throw new NotFoundException("Kết quả chọn thầu", awardId);
        await authz.EnsureProjectAccessAsync(award.ProjectId, Permissions.Purchase.OrderManage);
        if (award.Status != "APPROVED") throw new BusinessRuleException("AWARD_NOT_APPROVED", "Kết quả chọn nhà cung cấp chưa được phê duyệt.");
        if (award.RfqType == "SUBCONTRACT") throw new BusinessRuleException("AWARD_IS_SUBCONTRACT", "Gói thầu phụ lập hợp đồng thầu phụ, không lập đơn mua hàng.");
        var remaining = (await repo.AwardRemainingAsync(awardId, null)).Where(l => l.Quantity - l.Reserved > 0).ToList();
        if (remaining.Count == 0) throw new BusinessRuleException("AWARD_FULLY_ORDERED", "Toàn bộ khối lượng trúng thầu đã được đặt hàng.");
        if (remaining.Any(l => l.MaterialId is null))
            throw new BusinessRuleException("AWARD_LINE_NO_MATERIAL", "Có dòng dịch vụ không gắn vật tư – đơn mua hàng chỉ gồm vật tư trong danh mục.");
        return await CreateAsync(new PoInput(award.ProjectId, award.PartnerId, award.Id, input.OrderDate, input.ExpectedDeliveryDate, award.CurrencyCode,
            input.PaymentTerms ?? award.PaymentTerms,
            remaining.Select(l => new PoLineInput(l.MaterialId!.Value, l.Description, l.Quantity - l.Reserved, l.UnitPrice, l.VatRate, l.PrLineId, l.Id, l.BoqItemId, null)).ToList(),
            DeliveryWarehouseId: input.DeliveryWarehouseId));
    }

    /// <summary>Direct purchase (no RFQ) for the remaining quantities of an approved request, priced at the request's estimate (editable while draft).</summary>
    public async Task<PoDetail> CreateFromPrAsync(long prId, PoFromPrInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Purchase.OrderManage);
        var pr = await prs.GetHeadAsync(me.TenantId, me.CompanyId, prId) ?? throw new NotFoundException("Đề nghị mua", prId);
        await authz.EnsureProjectAccessAsync(pr.ProjectId, Permissions.Purchase.OrderManage);
        if (!PrStatus.Orderable.Contains(pr.Status)) throw new BusinessRuleException("PR_NOT_APPROVED", "Đề nghị mua chưa được duyệt hoặc đã đóng.");
        if (pr.IsStockIssue) throw new BusinessRuleException("PR_STOCK_ISSUE", "Đề nghị cấp vật tư từ kho không lập đơn mua – kho xuất theo đề nghị."); // W2-04
        var detail = (await prs.GetAsync(me.TenantId, prId))!;
        var lines = detail.Lines.Where(l => l.RemainingQuantity > 0).ToList();
        if (lines.Count == 0) throw new BusinessRuleException("PR_NOTHING_TO_SOURCE", "Không còn khối lượng nào cần mua.");
        var currency = input.CurrencyCode;
        if (input.ContractId is { } cid)
        {
            var fw = await repo.FrameworkAsync(me.TenantId, cid, null);
            if (fw is null || fw.CompanyId != me.CompanyId || !fw.IsFramework) throw ValidationException.For("contractId", "Hợp đồng nguyên tắc không tồn tại.");
            var listed = (await repo.FrameworkItemsAsync(cid, null, input.OrderDate ?? clock.Today)).Select(x => x.MaterialId).ToHashSet();
            lines = lines.Where(l => listed.Contains(l.MaterialId)).ToList();
            if (lines.Count == 0)
                throw new BusinessRuleException("FRAMEWORK_NO_MATCH", "Không vật tư nào của đề nghị có trong bảng giá của hợp đồng nguyên tắc này.");
            currency = fw.CurrencyCode;
        }
        // prices of framework lines are replaced by the contract's prices during validation
        return await CreateAsync(new PoInput(pr.ProjectId, input.SupplierPartnerId, null, input.OrderDate, input.ExpectedDeliveryDate, currency, input.PaymentTerms,
            lines.Select(l => new PoLineInput(l.MaterialId, l.Description, l.RemainingQuantity, l.EstimatedUnitPrice, input.VatRate, l.Id, null, l.BoqItemId, l.CostCodeId)).ToList(),
            ContractId: input.ContractId, DeliveryWarehouseId: input.DeliveryWarehouseId));
    }

    /// <summary>Active framework contracts (price lists) valid on the date, optionally of one supplier, with the ordered quantities so far.</summary>
    public async Task<IReadOnlyList<FrameworkContractOption>> FrameworkContractsAsync(long? supplierPartnerId, DateOnly? onDate)
    {
        await authz.EnsurePermissionAsync(Permissions.Purchase.OrderManage);
        return await repo.FrameworkContractsAsync(me.TenantId, me.CompanyId, supplierPartnerId, onDate ?? clock.Today);
    }

    public async Task<PoDetail> UpdateAsync(long id, PoInput input)
    {
        var head = await HeadAsync(id, Permissions.Purchase.OrderManage);
        if (head.Status != PoStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa đơn hàng ở trạng thái Nháp.");
        if (input.ProjectId != head.ProjectId || input.SupplierPartnerId != head.SupplierPartnerId || input.RfqAwardId != head.RfqAwardId
            || input.ContractId != head.ContractId)
            throw ValidationException.For("projectId", "Không được đổi dự án, nhà cung cấp, kết quả chọn thầu hoặc hợp đồng nguyên tắc của đơn hàng.");
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            var (clean, orderDate, currencyId) = await ValidateAsync(input, id);
            if (!await repo.UpdateAsync(id, clean, orderDate, currencyId, rv, me.UserId))
                throw new ConflictException("Đơn hàng đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            var adjustments = await AdjustmentsForAsync(clean, id);
            await repo.ReplaceAdjustmentsAsync(me.TenantId, id, adjustments, me.UserId);
            await repo.ReplaceLinesAsync(me.TenantId, id, Lines(clean), me.UserId);
            await audit.WriteAsync("UPDATE", "pur.PurchaseOrder", id, null, new { clean, adjustments });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<PoDetail> SubmitAsync(long id)
    {
        var head = await HeadAsync(id, Permissions.Purchase.OrderManage);
        if (head.Status != PoStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ trình đơn hàng ở trạng thái Nháp.");
        await db.InTransactionAsync(async () =>
        {
            var detail = (await repo.GetAsync(me.TenantId, id))!;
            if (detail.Lines.Count == 0) throw new BusinessRuleException("PO_NO_LINES", "Đơn hàng chưa có dòng hàng.");
            // re-check upstream limits at submission: other drafts may have consumed the quantities meanwhile
            await ValidateAsync(ToInput(detail), id);
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.PurchaseOrder, id, head.PoNo,
                $"Đơn mua hàng {head.PoNo} – {detail.SupplierName}", detail.TotalAmount, head.ProjectId, null));
            await repo.SetWorkflowAsync(id, instanceId, me.UserId);
            await audit.WriteAsync("SUBMIT", "pur.PurchaseOrder", id, new { head.Status }, new { Status = PoStatus.PendingApproval, instanceId });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    /// <summary>Sends an approved PO to the supplier (portal notification + e-mail). Nothing is assumed about delivery.</summary>
    public async Task<PoDetail> SendAsync(long id)
    {
        var head = await HeadAsync(id, Permissions.Purchase.OrderManage);
        if (head.Status != PoStatus.Approved) throw new BusinessRuleException("INVALID_STATUS", "Chỉ gửi đơn hàng đã được duyệt.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetStatusAsync(id, PoStatus.Sent, me.UserId);
            await audit.WriteAsync("SEND", "pur.PurchaseOrder", id, new { head.Status }, new { Status = PoStatus.Sent });
            await notifications.NotifyAsync(me.TenantId, await repo.PortalUserIdsAsync(me.TenantId, head.SupplierPartnerId), "PURCHASE",
                $"Đơn đặt hàng {head.PoNo}", "Quý đối tác nhận được đơn đặt hàng mới. Đăng nhập cổng nhà cung cấp để xem chi tiết.", "pur.PurchaseOrder", id);
            if (await repo.SupplierEmailAsync(me.TenantId, head.SupplierPartnerId) is { } email)
                await repo.QueueEmailAsync(me.TenantId, email, $"[CONBASE] Đơn đặt hàng {head.PoNo}",
                    $"Kính gửi Quý đối tác,\n\nQuý đối tác nhận được đơn đặt hàng số {head.PoNo}.\nVui lòng đăng nhập cổng nhà cung cấp để xem chi tiết.\n\nTrân trọng.");
            await PurchaseOrderHandler.NotifyKeeperAsync(repo, notifications, me.TenantId, me.CompanyId, head,
                $"Đơn {head.PoNo} đã gửi nhà cung cấp", head.ExpectedDeliveryDate is { } d ? $"Ngày giao dự kiến {d:dd/MM/yyyy}." : "Chuẩn bị nhận hàng tại kho.");
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    /// <summary>
    /// Draft → cancelled. Approved/sent with nothing received → cancelled with a reason: the commitment is reversed in the ledger (never deleted)
    /// and the request quantities are released.
    /// </summary>
    public async Task<PoDetail> CancelAsync(long id, ReasonInput input)
    {
        var head = await HeadAsync(id, Permissions.Purchase.OrderManage);
        var reason = AdminService.Required(input.Reason, "reason", 1000);
        if (head.Status == PoStatus.PendingApproval) throw new BusinessRuleException("WORKFLOW_PENDING", "Đơn hàng đang chờ duyệt – hủy quy trình phê duyệt trước.");
        if (head.Status is not (PoStatus.Draft or PoStatus.Approved or PoStatus.Sent))
            throw new BusinessRuleException("INVALID_STATUS", "Đơn hàng đã nhận hàng hoặc đã kết thúc – không thể hủy.");
        await db.InTransactionAsync(async () =>
        {
            var locked = (await repo.GetHeadAsync(me.TenantId, me.CompanyId, id, forUpdate: true))!;
            if (locked.Status != head.Status) throw new ConflictException("Đơn hàng vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            var lines = await repo.LinesAsync(id);
            if (lines.Any(l => l.ReceivedQuantity > 0)) throw new BusinessRuleException("PO_RECEIVED", "Đơn hàng đã nhận hàng – không thể hủy.");
            var reversed = 0;
            if (PoStatus.Committed.Contains(head.Status))
            {
                reversed = await ledger.ReverseAsync(head.CompanyId, Ledger.SourcePo, id, $"Hủy đơn hàng {head.PoNo}: {reason}");
                await prs.ApplyOrderedAsync(lines.Where(l => l.PrLineId is not null).Select(l => (l.PrLineId!.Value, -l.Quantity)).ToList(), me.UserId);
            }
            await repo.SetStatusAsync(id, PoStatus.Cancelled, me.UserId);
            await audit.WriteAsync("CANCEL", "pur.PurchaseOrder", id, new { head.Status }, new { Status = PoStatus.Cancelled, reason, reversedEntries = reversed });
            if (head.Status == PoStatus.Sent)
                await notifications.NotifyAsync(me.TenantId, await repo.PortalUserIdsAsync(me.TenantId, head.SupplierPartnerId), "PURCHASE",
                    $"Hủy đơn đặt hàng {head.PoNo}", reason, "pur.PurchaseOrder", id);
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    // ------------------------------------------------------------ helpers
    private async Task<PoHeadRow> HeadAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var head = await repo.GetHeadAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Đơn mua hàng", id);
        await authz.EnsureProjectAccessAsync(head.ProjectId, permission);
        return head;
    }

    /// <summary>
    /// V098: the quotation's discount / shipping / other costs of an award order, as adjustment lines (the quoted unit prices stay on the lines).
    /// An award ordered in several orders spreads them by ordered value; the order that completes the award closes exactly on the quoted amounts.
    /// </summary>
    private async Task<IReadOnlyList<AdjustmentLine>> AdjustmentsForAsync(PoInput clean, long? poId)
    {
        if (clean.RfqAwardId is not { } awardId) return [];
        var quote = await repo.AwardQuoteAdjustmentsAsync(awardId);
        if (quote is null) return [];
        var quoted = AwardAdjustments.Gross(quote);
        if (quoted.Count == 0) return [];
        var decimals = AwardAdjustments.Decimals(clean.CurrencyCode?.ToUpperInvariant());
        var awardBase = (await repo.AwardRemainingAsync(awardId, poId)).Sum(l => Math.Round(l.Quantity * l.UnitPrice, 4));
        var usage = await repo.AwardAdjustmentUsageAsync(awardId, poId);
        var orderLines = clean.Lines.Where(l => l.AwardLineId is not null).ToList();
        var share = AwardAdjustments.Share(quoted, awardBase, usage.OrderedBase, orderLines.Sum(l => Math.Round(l.Quantity * l.UnitPrice, 4)), usage.Carried, decimals);
        return AwardAdjustments.Build(share, orderLines.Select(l => (Math.Round(l.Quantity * l.UnitPrice, 4), l.VatRate)).ToList(), decimals, quote.QuotationId);
    }

    private static PoInput ToInput(PoDetail d) => new(d.ProjectId, d.SupplierPartnerId, d.RfqAwardId, d.OrderDate, d.ExpectedDeliveryDate, d.CurrencyCode, d.PaymentTerms,
        d.Lines.Select(l => new PoLineInput(l.MaterialId, l.Description, l.Quantity, l.UnitPrice, l.VatRate, l.PrLineId, l.AwardLineId, l.BoqItemId, l.CostCodeId, l.UomId)).ToList(),
        d.RowVersion, d.ContractId, d.DeliveryWarehouseId);

    private static IReadOnlyList<CleanPoLine> Lines(PoInput clean) => clean.Lines.Select(l =>
        new CleanPoLine(l.MaterialId, l.Description!, l.UomId ?? 0, l.Quantity, l.UnitPrice, l.VatRate, l.PrLineId, l.AwardLineId, l.BoqItemId, l.CostCodeId,
            l.BaseFactor)).ToList();

    /// <summary>Runs inside the write transaction: locks the upstream award/request rows so two drafts cannot both consume the same quantity.</summary>
    private async Task<(PoInput, DateOnly, long)> ValidateAsync(PoInput i, long? poId)
    {
        var supplier = await repo.SupplierAsync(me.TenantId, i.SupplierPartnerId) ?? throw ValidationException.For("supplierPartnerId", "Nhà cung cấp không tồn tại.");
        if (!supplier.IsSupplier || supplier.Status != "ACTIVE") throw ValidationException.For("supplierPartnerId", $"'{supplier.PartnerName}' không phải nhà cung cấp đang hoạt động.");
        if (supplier.ApprovalStatus != "APPROVED") throw new BusinessRuleException("VENDOR_NOT_APPROVED", $"'{supplier.PartnerName}' chưa được duyệt hồ sơ nhà cung cấp.");
        var orderDate = i.OrderDate ?? clock.Today;
        if (i.ExpectedDeliveryDate is { } ed && ed < orderDate) throw ValidationException.For("expectedDeliveryDate", "Ngày giao dự kiến phải sau ngày đặt hàng.");
        var currencyId = await repo.FindCurrencyIdAsync((i.CurrencyCode ?? "").ToUpperInvariant()) ?? throw ValidationException.For("currencyCode", "Tiền tệ không hợp lệ.");
        if (i.Lines is null || i.Lines.Count == 0) throw ValidationException.For("lines", "Cần ít nhất một dòng hàng.");
        if (i.Lines.Count > 300) throw ValidationException.For("lines", "Tối đa 300 dòng.");

        IReadOnlyList<AwardLineRemaining> awardLines = [];
        if (i.RfqAwardId is { } awardId)
        {
            var award = await repo.AwardAsync(me.TenantId, me.CompanyId, awardId, forUpdate: true) ?? throw ValidationException.For("rfqAwardId", "Kết quả chọn thầu không tồn tại.");
            if (award.Status != "APPROVED") throw new BusinessRuleException("AWARD_NOT_APPROVED", "Kết quả chọn nhà cung cấp chưa được phê duyệt.");
            if (award.ProjectId != i.ProjectId || award.PartnerId != i.SupplierPartnerId)
                throw ValidationException.For("rfqAwardId", "Đơn hàng phải cùng dự án và nhà cung cấp với kết quả chọn thầu.");
            if (award.CurrencyId != currencyId) throw ValidationException.For("currencyCode", "Tiền tệ phải trùng với phiên báo giá.");
            if (await repo.AwardHasContractAsync(awardId))
                throw new BusinessRuleException("AWARD_HAS_CONTRACT", "Kết quả chọn thầu đã được ký hợp đồng – không lập thêm đơn mua hàng (tránh cam kết trùng).");
            awardLines = await repo.AwardRemainingAsync(awardId, poId);
        }

        FrameworkRef? framework = null;
        Dictionary<long, FrameworkItem> priceList = [];
        if (i.ContractId is { } contractId)
        {
            if (i.RfqAwardId is not null) throw ValidationException.For("contractId", "Đơn theo kết quả chọn thầu không đồng thời theo hợp đồng nguyên tắc.");
            // the contract row is locked so that two drafts cannot both consume the remaining quantity / ceiling
            framework = await repo.FrameworkAsync(me.TenantId, contractId, poId, forUpdate: true);
            if (framework is null || framework.CompanyId != me.CompanyId || !framework.IsFramework)
                throw ValidationException.For("contractId", "Hợp đồng nguyên tắc không tồn tại.");
            if (framework.Status != "ACTIVE") throw new BusinessRuleException("FRAMEWORK_NOT_ACTIVE", $"Hợp đồng {framework.ContractNo} chưa hiệu lực hoặc đã kết thúc.");
            if (framework.PartnerId != i.SupplierPartnerId) throw ValidationException.For("contractId", "Hợp đồng nguyên tắc phải ký với chính nhà cung cấp của đơn.");
            if (framework.CurrencyId != currencyId) throw ValidationException.For("currencyCode", "Tiền tệ phải trùng với hợp đồng nguyên tắc.");
            if (framework.EffectiveDate is { } from && orderDate < from || framework.ExpiryDate is { } to && orderDate > to)
                throw new BusinessRuleException("FRAMEWORK_EXPIRED", $"Ngày đặt hàng nằm ngoài thời hạn của hợp đồng {framework.ContractNo}.");
            priceList = (await repo.FrameworkItemsAsync(contractId, poId, orderDate)).ToDictionary(x => x.MaterialId);
        }

        var prLineCache = new Dictionary<long, IReadOnlyList<PrLineRemaining>>();
        var lines = new List<PoLineInput>();
        for (var n = 0; n < i.Lines.Count; n++)
        {
            var l = i.Lines[n];
            if (l.Quantity <= 0) throw ValidationException.For($"lines[{n}].quantity", "Số lượng phải > 0.");
            if (l.UnitPrice < 0) throw ValidationException.For($"lines[{n}].unitPrice", "Đơn giá không được âm.");
            if (l.VatRate is < 0 or > 100) throw ValidationException.For($"lines[{n}].vatRate", "Thuế suất từ 0 đến 100%.");
            var m = await prs.MaterialAsync(me.TenantId, l.MaterialId) ?? throw ValidationException.For($"lines[{n}].materialId", "Vật tư không tồn tại.");
            if (m.Status != MaterialStatus.Active) throw ValidationException.For($"lines[{n}].materialId", $"Vật tư '{m.Name}' chưa được kích hoạt.");
            var line = l with { Description = AdminService.Optional(l.Description, $"lines[{n}].description", 1000) ?? m.Name };
            long? awardUom = null;

            if (i.RfqAwardId is not null)
            {
                if (l.AwardLineId is not { } alid) throw ValidationException.For($"lines[{n}].awardLineId", "Đơn hàng theo kết quả chọn thầu chỉ gồm các dòng trúng thầu.");
                var al = awardLines.FirstOrDefault(x => x.Id == alid) ?? throw ValidationException.For($"lines[{n}].awardLineId", "Dòng không thuộc kết quả chọn thầu.");
                if (al.MaterialId != l.MaterialId) throw ValidationException.For($"lines[{n}].materialId", "Vật tư phải trùng với dòng trúng thầu.");
                var used = lines.Where(x => x.AwardLineId == alid).Sum(x => x.Quantity);
                if (l.Quantity + used > al.Quantity - al.Reserved)
                    throw new BusinessRuleException("QTY_EXCEEDS_AWARD", $"Dòng {n + 1}: vượt khối lượng trúng thầu còn lại ({al.Quantity - al.Reserved:0.###}).");
                // price and VAT are those that were approved – never edited on the order
                line = line with { UnitPrice = al.UnitPrice, VatRate = al.VatRate, PrLineId = al.PrLineId, BoqItemId = al.BoqItemId ?? l.BoqItemId };
                awardUom = al.UomId; // quoted and priced in the RFQ line's unit
            }
            else if (l.AwardLineId is not null) throw ValidationException.For($"lines[{n}].awardLineId", "Đơn hàng không gắn kết quả chọn thầu.");

            if (framework is not null)
            {
                if (!priceList.TryGetValue(l.MaterialId, out var item))
                    throw ValidationException.For($"lines[{n}].materialId", $"Vật tư '{m.Name}' không có trong bảng giá của hợp đồng {framework.ContractNo}.");
                var used = lines.Where(x => x.MaterialId == l.MaterialId).Sum(x => x.Quantity);
                if (item.MaxQuantity is { } max && item.Ordered + used + l.Quantity > max)
                    throw new BusinessRuleException("FRAMEWORK_QTY_EXCEEDED",
                        $"Dòng {n + 1}: vượt khối lượng tối đa của hợp đồng nguyên tắc (còn {Math.Max(0, max - item.Ordered - used):0.###}).");
                // prices and VAT are those signed in the contract – never typed on the order
                line = line with { UnitPrice = item.UnitPrice, VatRate = item.VatRate };
            }

            if (line.PrLineId is { } plid)
            {
                var prId = await PrIdOfLineAsync(plid, i.ProjectId, poId, prLineCache, n);
                var pl = prLineCache[prId].First(x => x.Id == plid);
                if (pl.MaterialId != l.MaterialId) throw ValidationException.For($"lines[{n}].materialId", "Vật tư phải trùng với dòng đề nghị mua.");
                var used = lines.Where(x => x.PrLineId == plid).Sum(x => x.Quantity);
                if (l.Quantity + used > pl.Quantity - pl.Reserved)
                    throw new BusinessRuleException("QTY_EXCEEDS_REQUEST", $"Dòng {n + 1}: vượt khối lượng đề nghị còn lại ({pl.Quantity - pl.Reserved:0.###}).");
                line = line with { CostCodeId = line.CostCodeId ?? pl.CostCodeId, BoqItemId = line.BoqItemId ?? pl.BoqItemId };
            }
            // the unit ordered: the base unit, or another one of a free line with a declared conversion (fixed on the line for receipts)
            line = line with { UomId = m.BaseUomId, BaseFactor = null };
            if ((awardUom ?? l.UomId) is { } uom && uom != m.BaseUomId)
            {
                if (awardUom is not null && line.PrLineId is not null)
                    throw new BusinessRuleException("UOM_NOT_BASE", $"Dòng {n + 1}: dòng trúng thầu theo đề nghị mua nhưng báo giá theo đơn vị khác đơn vị cơ sở của '{m.Name}' – lập lại phiên hỏi giá theo đơn vị cơ sở.");
                if (framework is not null || line.PrLineId is not null)
                    throw ValidationException.For($"lines[{n}].uomId", "Dòng theo đề nghị mua / hợp đồng nguyên tắc dùng đơn vị cơ sở của vật tư.");
                if (!await converter.UsableAsync(me.TenantId, uom)) throw ValidationException.For($"lines[{n}].uomId", "Đơn vị tính không hợp lệ.");
                var k = await converter.FactorAsync(me.TenantId, m.Id, uom, m.BaseUomId) ?? throw new BusinessRuleException("UOM_NO_CONVERSION",
                    $"Dòng {n + 1}: chưa khai báo quy đổi giữa đơn vị đã chọn và đơn vị cơ sở của '{m.Name}' – khai báo ở Danh mục vật tư → Quy đổi đơn vị.");
                line = line with { UomId = uom, BaseFactor = k };
            }
            if (line.BoqItemId is { } b && !await prs.BoqItemUsableAsync(me.TenantId, i.ProjectId, b))
                throw ValidationException.For($"lines[{n}].boqItemId", "Hạng mục BOQ phải thuộc BOQ đã duyệt của dự án.");
            if (line.CostCodeId is { } c && !await prs.CostCodeUsableAsync(me.TenantId, c)) throw ValidationException.For($"lines[{n}].costCodeId", "Mã chi phí không hợp lệ.");
            lines.Add(line);
        }
        if (framework?.FrameworkCeiling is { } ceiling)
        {
            var subtotal = lines.Sum(l => Math.Round(l.Quantity * l.UnitPrice, 4));
            if (framework.Ordered + subtotal > ceiling)
                throw new BusinessRuleException("FRAMEWORK_CEILING_EXCEEDED",
                    $"Vượt hạn mức giá trị của hợp đồng {framework.ContractNo} (còn {Math.Max(0, ceiling - framework.Ordered):N0}).");
        }

        var warehouseId = i.DeliveryWarehouseId;
        if (warehouseId is { } wid)
        {
            var w = await repo.WarehouseAsync(me.TenantId, me.CompanyId, wid) ?? throw ValidationException.For("deliveryWarehouseId", "Kho nhận hàng không tồn tại.");
            if (w.Status != "ACTIVE") throw ValidationException.For("deliveryWarehouseId", $"Kho {w.WarehouseCode} đã đóng.");
            if (w.WarehouseType == "SITE" && w.ProjectId != i.ProjectId) throw ValidationException.For("deliveryWarehouseId", "Kho công trình phải thuộc dự án của đơn hàng.");
        }
        else warehouseId = await repo.SoleSiteWarehouseAsync(me.TenantId, me.CompanyId, i.ProjectId);
        return (i with { PaymentTerms = AdminService.Optional(i.PaymentTerms, "paymentTerms", 1000), Lines = lines, DeliveryWarehouseId = warehouseId }, orderDate, currencyId);
    }

    /// <summary>Resolves (and locks) the purchase request of a request line; the request must be approved and of the same project.</summary>
    private async Task<long> PrIdOfLineAsync(long prLineId, long projectId, long? poId, Dictionary<long, IReadOnlyList<PrLineRemaining>> cache, int n)
    {
        foreach (var (k, v) in cache) if (v.Any(x => x.Id == prLineId)) return k;
        var prId = await prs.PrIdOfLineAsync(me.TenantId, prLineId) ?? throw ValidationException.For($"lines[{n}].prLineId", "Dòng đề nghị mua không tồn tại.");
        var pr = await prs.GetHeadAsync(me.TenantId, me.CompanyId, prId, forUpdate: true) ?? throw ValidationException.For($"lines[{n}].prLineId", "Đề nghị mua không tồn tại.");
        if (pr.ProjectId != projectId) throw ValidationException.For($"lines[{n}].prLineId", "Đề nghị mua thuộc dự án khác.");
        if (!PrStatus.Orderable.Contains(pr.Status)) throw new BusinessRuleException("PR_NOT_APPROVED", $"Đề nghị {pr.PrNo} chưa được duyệt hoặc đã đóng.");
        if (pr.IsStockIssue) throw new BusinessRuleException("PR_STOCK_ISSUE", $"{pr.PrNo} là đề nghị cấp vật tư từ kho – không đặt mua theo đề nghị này."); // W2-04
        cache[prId] = await prs.RemainingLinesAsync(prId, poId);
        return prId;
    }
}

/// <summary>
/// PURCHASE_ORDER approval: the order becomes a commitment – one COMMITTED cost posting per line (excl. VAT) in the project ledger, and the
/// approved quantities are recorded on the purchase-request lines. Rejected/returned orders go back to draft.
/// </summary>
public sealed class PurchaseOrderHandler(IPurchaseOrderRepository repo, IPurchaseRequestRepository prs, LedgerPoster ledger, IAuditService audit, ICurrentUser me,
    IAuthorizationService authz, INotificationService notifications, IBusinessEvents events) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.PurchaseOrder;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        var po = await repo.GetHeadByIdAsync(me.TenantId, documentId);
        if (po is null) return false;
        try { await authz.EnsureProjectAccessAsync(po.ProjectId, Permissions.Purchase.OrderView); return true; }
        catch (AppException) { return false; }
    }

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        var po = await repo.GetHeadByIdAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Đơn mua hàng", instance.DocumentId);
        var lines = await repo.LinesAsync(po.Id);
        var adjustments = await repo.AdjustmentsAsync(po.Id);
        // V098: adjustment lines are committed too (source line = −adjustment id, apart from the order lines) – the ledger equals SubtotalAmount
        await ledger.PostAsync(po.TenantId, po.CompanyId, lines.Select(l => new LedgerPosting(po.ProjectId, Ledger.Cost, Ledger.Committed, l.CostCodeId,
            po.SupplierPartnerId, l.Amount, Ledger.SourcePo, po.Id, l.Id, $"{po.PoNo}: {l.Description}"))
            .Concat(adjustments.Where(a => a.Amount != 0).Select(a => new LedgerPosting(po.ProjectId, Ledger.Cost, Ledger.Committed, null,
                po.SupplierPartnerId, a.Amount, Ledger.SourcePo, po.Id, -a.Id, $"{po.PoNo}: {a.Description}"))).ToList());
        await prs.ApplyOrderedAsync(lines.Where(l => l.PrLineId is not null).Select(l => (l.PrLineId!.Value, l.Quantity)).ToList(), me.UserId);
        await repo.SetStatusAsync(po.Id, PoStatus.Approved, me.UserId);
        await audit.WriteAsync("APPROVE", "pur.PurchaseOrder", po.Id, new { po.Status },
            new { Status = PoStatus.Approved, committed = lines.Sum(l => l.Amount) + adjustments.Sum(a => a.Amount), WorkflowInstanceId = instance.Id });
        await events.PublishAsync(AiOs.BusinessEventTypes.PurchaseOrderApproved, "pur.PurchaseOrder", po.Id,
            new { purchaseOrderId = po.Id, poNo = po.PoNo, projectId = po.ProjectId, supplierPartnerId = po.SupplierPartnerId,
                amount = lines.Sum(l => l.Amount) + adjustments.Sum(a => a.Amount) },
            po.ProjectId, $"po:{po.Id}:approved:{instance.Id}");
        if (po.CreatedBy is { } creator)
            await notifications.NotifyAsync(me.TenantId, [creator], "PURCHASE", $"Đơn mua hàng {po.PoNo} đã được duyệt", "Có thể gửi đơn cho nhà cung cấp.",
                "pur.PurchaseOrder", po.Id);
        await NotifyKeeperAsync(repo, notifications, po.TenantId, po.CompanyId, po, $"Đơn mua hàng {po.PoNo} đã duyệt – chờ nhận hàng",
            po.ExpectedDeliveryDate is { } d ? $"Ngày giao dự kiến {d:dd/MM/yyyy}. Kiểm tra số lượng, chất lượng khi nhận và lập phiếu nhập kho theo đơn."
                                             : "Kiểm tra số lượng, chất lượng khi nhận và lập phiếu nhập kho theo đơn.");
    }

    /// <summary>Tells the storekeeper of the order's delivery warehouse that goods are coming (no-op when the warehouse has no keeper).</summary>
    public static async Task NotifyKeeperAsync(IPurchaseOrderRepository repo, INotificationService notifications, long tenantId, long companyId, PoHeadRow po,
        string title, string body)
    {
        if (po.DeliveryWarehouseId is not { } wid) return;
        var w = await repo.WarehouseAsync(tenantId, companyId, wid);
        if (w?.KeeperUserId is { } keeper)
            await notifications.NotifyAsync(tenantId, [keeper], "INVENTORY", title, $"Kho {w.WarehouseName}: {body}", "pur.PurchaseOrder", po.Id);
    }

    public Task OnRejectedAsync(InstanceRow instance) => BackToDraftAsync(instance, "REJECTED", "Đơn mua hàng {0} bị từ chối");
    public Task OnReturnedAsync(InstanceRow instance) => BackToDraftAsync(instance, "RETURNED", "Đơn mua hàng {0} được trả lại để chỉnh sửa");
    public Task OnCancelledAsync(InstanceRow instance) => BackToDraftAsync(instance, "CANCELLED", null);

    private async Task BackToDraftAsync(InstanceRow instance, string outcome, string? message)
    {
        var po = await repo.GetHeadByIdAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Đơn mua hàng", instance.DocumentId);
        await repo.SetStatusAsync(po.Id, PoStatus.Draft, me.UserId);
        await audit.WriteAsync("WORKFLOW_" + outcome, "pur.PurchaseOrder", po.Id, new { po.Status }, new { Status = PoStatus.Draft, WorkflowInstanceId = instance.Id });
        if (message is not null && po.CreatedBy is { } creator)
            await notifications.NotifyAsync(me.TenantId, [creator], "PURCHASE", string.Format(message, po.PoNo), null, "pur.PurchaseOrder", po.Id);
    }
}

/// <summary>Supplier side: only orders addressed to the caller's own partner, and only once they have been sent.</summary>
public sealed class PortalPoService(IPurchaseOrderRepository repo, PortalContext portal)
{
    public async Task<PagedResult<PortalPoListItem>> ListAsync(ListQuery q)
    {
        var who = await portal.RequireAsync();
        return await repo.PortalListAsync(who.TenantId, who.PartnerId, q);
    }

    public async Task<PortalPoDetail> GetAsync(long id)
    {
        var who = await portal.RequireAsync();
        return await repo.PortalGetAsync(who.TenantId, who.PartnerId, id) ?? throw new NotFoundException("Đơn đặt hàng", id);
    }
}
