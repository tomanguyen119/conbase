using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Purchasing;
using Conbase.Application.Rfqs;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Inventory;

// ---- Queries & DTOs -------------------------------------------------------------------------------------------------------

public sealed class WarehouseQuery : ListQuery
{
    public long? ProjectId { get; set; }
    public string? WarehouseType { get; set; }
}

public sealed class StockDocQuery : ListQuery
{
    public long? WarehouseId { get; set; }
    public long? ProjectId { get; set; }
    public string? DocType { get; set; }
    public long? PoId { get; set; }
}

/// <summary>Approved purchase orders still to be received. Mine = orders delivered to a warehouse the caller keeps.</summary>
public sealed class PendingReceiptQuery : ListQuery
{
    public long? WarehouseId { get; set; }
    public long? ProjectId { get; set; }
    public bool Mine { get; set; }
}

public sealed record PendingReceiptItem(long PoId, string PoNo, long ProjectId, string ProjectCode, string ProjectName, long SupplierPartnerId, string SupplierName,
    DateOnly OrderDate, DateOnly? ExpectedDeliveryDate, long? DeliveryWarehouseId, string? DeliveryWarehouseName, string? KeeperName, string Status,
    int OpenLines, decimal OpenValue, string CurrencyCode, bool IsOverdue, string? DraftReceiptNo, long? DraftReceiptId, long? NextDeliveryId = null,
    string? NextDeliveryNo = null, DateOnly? NextDeliveryDate = null, string? NextDeliveryStatus = null);

public sealed class StockCountQuery : ListQuery
{
    public long? WarehouseId { get; set; }
}

public sealed class BalanceQuery : ListQuery
{
    public long? WarehouseId { get; set; }
    public long? MaterialId { get; set; }
    public long? ProjectId { get; set; }
    public bool BelowMin { get; set; }
}

public sealed record WarehouseListItem(long Id, string WarehouseCode, string WarehouseName, string WarehouseType, long? ProjectId, string? ProjectCode,
    string? ProjectName, string? Address, long? KeeperUserId, string? KeeperName, int Materials, decimal StockValue, bool IsCounting, string Status);
public sealed record MinLevelDto(long Id, long MaterialId, string MaterialCode, string MaterialName, string UomCode, decimal MinQuantity, decimal ReorderQuantity,
    decimal OnHand);
public sealed record WarehouseDetail(long Id, string WarehouseCode, string WarehouseName, string WarehouseType, long? ProjectId, string? ProjectCode,
    string? ProjectName, string? Address, long? KeeperUserId, string? KeeperName, int Materials, decimal StockValue, bool IsCounting, string Status,
    string RowVersion, IReadOnlyList<MinLevelDto> MinLevels);
public sealed record WarehouseInput(string? WarehouseCode, string WarehouseName, string WarehouseType, long? ProjectId, string? Address, long? KeeperUserId,
    string? RowVersion = null);
public sealed record MinLevelInput(long MaterialId, decimal MinQuantity, decimal ReorderQuantity);

public sealed record StockDocListItem(long Id, string DocNo, string DocType, DateOnly DocDate, long WarehouseId, string WarehouseName,
    string? CounterWarehouseName, long? ProjectId, string? ProjectCode, string? PoNo, string? PartnerName, int Lines, decimal TotalAmount, string Status);
public sealed record StockLineDto(long Id, int LineNo, long MaterialId, string MaterialCode, string MaterialName, string UomCode, decimal Quantity,
    decimal UnitCost, decimal Amount, long? LotId, string? LotNo, DateOnly? LotExpiryDate, long? PoLineId, long? BoqItemId, string? BoqItemNo,
    long? CostCodeId, string? CostCode, string QcStatus, string? Note);
public sealed record StockDocDetail(long Id, string DocNo, string DocType, DateOnly DocDate, long WarehouseId, string WarehouseCode, string WarehouseName,
    long? WarehouseProjectId, long? CounterWarehouseId, string? CounterWarehouseName, long? TransferPairId, string? TransferPairNo, long? ProjectId,
    string? ProjectCode, string? ProjectName, long? PoId, string? PoNo, long? PartnerId, string? PartnerName, long? WbsItemId, string? WbsCode,
    long? StockCountId, string? CountNo, string? Reason, DateTime? PostedAt, string? PostedByName, string Status, string RowVersion, DateTime CreatedAt,
    string? CreatedByName, decimal TotalAmount, IReadOnlyList<StockLineDto> Lines);
public sealed record StockLineInput(long MaterialId, decimal Quantity, decimal? UnitCost, long? LotId, string? LotNo, DateOnly? LotExpiryDate,
    long? PoLineId, long? BoqItemId, long? CostCodeId, string? Note);
public sealed record StockDocInput(string DocType, long WarehouseId, long? CounterWarehouseId, long? ProjectId, long? PoId, long? WbsItemId,
    DateOnly? DocDate, string? Reason, IReadOnlyList<StockLineInput> Lines, string? RowVersion = null);
/// <summary>DeliveryId: receive one scheduled delivery of the order (its planned quantities); without it, everything still open.</summary>
public sealed record ReceiptFromPoInput(long WarehouseId, DateOnly? DocDate, long? DeliveryId = null);

public sealed record StockCountListItem(long Id, string CountNo, long WarehouseId, string WarehouseName, DateOnly CountDate, int Lines, int DiffLines,
    long? AdjustmentId, string? AdjustmentNo, string Status);
public sealed record StockCountLineDto(long Id, long MaterialId, string MaterialCode, string MaterialName, string UomCode, long? LotId, string? LotNo,
    decimal SystemQuantity, decimal? CountedQuantity, decimal DiffQuantity, decimal AvgUnitCost);
public sealed record StockCountDetail(long Id, string CountNo, long WarehouseId, string WarehouseCode, string WarehouseName, long? WarehouseProjectId,
    DateOnly CountDate, string? Note, long? AdjustmentId, string? AdjustmentNo, string Status, DateTime CreatedAt, IReadOnlyList<StockCountLineDto> Lines);
public sealed record StockCountInput(long WarehouseId, DateOnly? CountDate, string? Note);
public sealed record CountedLineInput(long? LineId, long? MaterialId, long? LotId, decimal? CountedQuantity);
public sealed record CountedInput(IReadOnlyList<CountedLineInput> Lines);

public sealed record BalanceItem(long WarehouseId, string WarehouseCode, string WarehouseName, long MaterialId, string MaterialCode, string MaterialName,
    string UomCode, long? LotId, string? LotNo, DateOnly? LotExpiryDate, decimal Quantity, decimal AvgUnitCost, decimal TotalValue, decimal? MinQuantity,
    bool BelowMin, DateTime? LastMovementAt);
public sealed record StockCardRow(DateOnly MovementDate, long DocumentId, string DocNo, string DocType, string? LotNo, decimal QtyIn, decimal QtyOut,
    decimal UnitCost, decimal ValueIn, decimal ValueOut, decimal BalanceQty, decimal BalanceValue);
public sealed record StockCard(long WarehouseId, string WarehouseName, long MaterialId, string MaterialCode, string MaterialName, string UomCode,
    DateOnly From, DateOnly To, decimal OpeningQty, decimal OpeningValue, decimal InQty, decimal OutQty, decimal ClosingQty, decimal ClosingValue,
    IReadOnlyList<StockCardRow> Rows);
public sealed record MovementSummaryRow(long MaterialId, string MaterialCode, string MaterialName, string UomCode, decimal OpeningQty, decimal OpeningValue,
    decimal InQty, decimal InValue, decimal OutQty, decimal OutValue, decimal ClosingQty, decimal ClosingValue);
public sealed record ReconciliationMismatch(long WarehouseId, string WarehouseCode, long MaterialId, string MaterialCode, long? LotId, decimal BalanceQty,
    decimal LedgerQty, decimal BalanceValue, decimal LedgerValue);
/// <summary>Phase-4 integrity condition: every stock balance equals the sum of its immutable stock-ledger movements (quantity and value).</summary>
public sealed record StockReconciliation(int Checked, bool Reconciled, IReadOnlyList<ReconciliationMismatch> Mismatches);

// ---- Rows used by the service --------------------------------------------------------------------------------------------

public sealed record WarehouseRow(long Id, long CompanyId, string WarehouseCode, string WarehouseName, string WarehouseType, long? ProjectId, string Status,
    bool IsCounting);
public sealed record MaterialRef(long Id, string MaterialCode, string MaterialName, long BaseUomId, string Status);
public sealed record StockDocHead(long Id, long TenantId, long CompanyId, string DocNo, string DocType, long WarehouseId, long? CounterWarehouseId,
    long? ProjectId, long? PoId, long? PartnerId, long? WbsItemId, long? StockCountId, DateOnly DocDate, string? Reason, string Status);
public sealed record StockLineRow(long Id, int LineNo, long MaterialId, long? LotId, long UomId, decimal Quantity, decimal UnitCost, long? PoLineId,
    long? BoqItemId, long? CostCodeId, string? Note);
public sealed record CleanStockLine(long MaterialId, long UomId, decimal Quantity, decimal UnitCost, long? LotId, long? PoLineId, long? BoqItemId,
    long? CostCodeId, string QcStatus, string? Note);
/// <summary>FxCurrencyId / FxCurrencyCode: the order's currency when it is not the company's base currency (its prices are converted to VND on receipt).</summary>
public sealed record PoRef(long Id, string PoNo, long ProjectId, long SupplierPartnerId, string Status, long? FxCurrencyId = null, string? FxCurrencyCode = null);
public sealed record PoLineRef(long Id, int LineNo, long MaterialId, long UomId, decimal Quantity, decimal UnitPrice, decimal ReceivedQuantity,
    decimal ReturnedQuantity, long? BoqItemId, long? CostCodeId, string? Description);
public sealed record BalanceRow(long Id, decimal Quantity, decimal AvgUnitCost, decimal TotalValue);
public sealed record StockMovement(long TenantId, long CompanyId, long WarehouseId, long MaterialId, long? LotId, long DocumentLineId, long? ProjectId,
    DateOnly MovementDate, decimal QtyIn, decimal QtyOut, decimal UnitCost, decimal ValueIn, decimal ValueOut, decimal BalanceQty);
public sealed record CountHead(long Id, string CountNo, long WarehouseId, DateOnly CountDate, string Status);
public sealed record CountLineRow(long Id, long MaterialId, long? LotId, decimal SystemQuantity, decimal? CountedQuantity);

public interface IInventoryRepository
{
    // warehouses
    Task<PagedResult<WarehouseListItem>> ListWarehousesAsync(long tenantId, long companyId, WarehouseQuery q, ProjectScope scope, long userId);
    Task<WarehouseRow?> WarehouseAsync(long tenantId, long companyId, long id, bool forUpdate = false);
    Task<WarehouseDetail?> WarehouseDetailAsync(long tenantId, long id);
    Task<bool> WarehouseCodeExistsAsync(long companyId, string code, long? excludeId);
    Task<string> NextWarehouseCodeAsync(long companyId);
    Task<long> InsertWarehouseAsync(long tenantId, long companyId, string code, WarehouseInput i, long userId);
    Task<bool> UpdateWarehouseAsync(long id, WarehouseInput i, byte[] rowVersion, long userId);
    Task<bool> SetWarehouseStatusAsync(long id, string from, string to, long userId);
    Task<(decimal Quantity, int Drafts)> WarehouseOpenItemsAsync(long warehouseId);
    Task UpsertMinLevelAsync(long tenantId, long warehouseId, MinLevelInput i, long userId);
    Task<bool> DeleteMinLevelAsync(long warehouseId, long materialId);
    // reference data
    Task<string?> ProjectStatusAsync(long tenantId, long companyId, long projectId);
    Task<MaterialRef?> MaterialAsync(long tenantId, long materialId);
    Task<bool> InternalUserAsync(long tenantId, long userId);
    Task<PagedResult<PendingReceiptItem>> PendingReceiptsAsync(long tenantId, long companyId, PendingReceiptQuery q, ProjectScope scope, long userId, DateOnly today);
    Task<bool> BoqItemOfProjectAsync(long tenantId, long projectId, long boqItemId);
    Task<bool> CostCodeExistsAsync(long tenantId, long costCodeId);
    Task<bool> WbsItemOfProjectAsync(long projectId, long wbsItemId);
    Task<long?> LotMaterialAsync(long tenantId, long lotId);
    Task<long> EnsureLotAsync(long tenantId, long materialId, string lotNo, DateOnly? expiry, long userId);
    // documents
    Task<PagedResult<StockDocListItem>> ListDocsAsync(long tenantId, long companyId, StockDocQuery q, ProjectScope scope, long userId);
    Task<StockDocHead?> DocHeadAsync(long tenantId, long companyId, long id, bool forUpdate = false);
    Task<StockDocDetail?> DocAsync(long tenantId, long id);
    Task<long> InsertDocAsync(long tenantId, long companyId, string docNo, string docType, long warehouseId, long? counterWarehouseId, long? projectId,
        long? poId, long? partnerId, long? wbsItemId, long? stockCountId, DateOnly docDate, string? reason, long userId);
    Task<bool> UpdateDocAsync(long id, long? counterWarehouseId, long? projectId, long? wbsItemId, DateOnly docDate, string? reason, byte[] rowVersion, long userId);
    Task ReplaceLinesAsync(long tenantId, long docId, IReadOnlyList<CleanStockLine> lines, long userId);
    Task<IReadOnlyList<StockLineRow>> DocLinesAsync(long docId);
    Task SetLineCostAsync(long lineId, decimal unitCost);
    Task<bool> SetDocStatusAsync(long id, string from, string to, long userId, bool posted = false);
    Task SetTransferPairAsync(long outId, long inId);
    // purchase orders
    Task<PoRef?> PoAsync(long tenantId, long companyId, long poId, bool forUpdate = false);
    Task<IReadOnlyList<PoLineRef>> PoLinesAsync(long poId, bool forUpdate = false);
    Task<bool> AddPoReceivedAsync(long poLineId, decimal quantity, long userId);
    Task<bool> AddPoReturnedAsync(long poLineId, decimal quantity, long userId);
    Task SetPoStatusAsync(long poId, string status, long userId);
    // stock
    Task<BalanceRow?> LockBalanceAsync(long warehouseId, long materialId, long? lotId);
    Task<decimal> AvailableAsync(long warehouseId, long materialId, long? lotId);
    Task SaveBalanceAsync(long tenantId, long? balanceId, long warehouseId, long materialId, long? lotId, decimal quantity, decimal avgUnitCost,
        decimal totalValue, long userId);
    Task InsertMovementAsync(StockMovement m);
    // counts
    Task<PagedResult<StockCountListItem>> ListCountsAsync(long tenantId, long companyId, StockCountQuery q, ProjectScope scope, long userId);
    Task<CountHead?> CountHeadAsync(long tenantId, long companyId, long id, bool forUpdate = false);
    Task<StockCountDetail?> CountAsync(long tenantId, long id);
    Task<long> InsertCountAsync(long tenantId, long companyId, string countNo, long warehouseId, DateOnly countDate, string? note, long userId);
    Task SnapshotCountAsync(long tenantId, long countId, long warehouseId, long userId);
    Task<IReadOnlyList<CountLineRow>> CountLinesAsync(long countId);
    Task SetCountedAsync(long countId, long lineId, decimal? counted, long userId);
    Task InsertCountLineAsync(long tenantId, long countId, long materialId, long? lotId, decimal systemQuantity, decimal? counted, long userId);
    Task<bool> SetCountStatusAsync(long id, string from, string to, long userId);
    // reports
    Task<PagedResult<BalanceItem>> BalancesAsync(long tenantId, long companyId, BalanceQuery q, ProjectScope scope, long userId);
    Task<StockCard> StockCardAsync(long tenantId, long warehouseId, long materialId, DateOnly from, DateOnly to);
    Task<IReadOnlyList<MovementSummaryRow>> MovementSummaryAsync(long tenantId, long warehouseId, DateOnly from, DateOnly to);
    Task<StockReconciliation> ReconcileAsync(long tenantId, long companyId);
}

/// <summary>
/// Inventory: warehouses, stock documents and stock counts. Posting is the only way stock changes: each posted line writes one immutable
/// <c>inv.StockLedger</c> movement and updates <c>inv.StockBalance</c> in the same transaction (moving average cost per warehouse/material/lot).
/// Materials leaving stock for a project (issue, loss in a site warehouse, count adjustment) are posted to the project cost ledger as INCURRED;
/// returns from site credit it. Posted documents are never edited or deleted – corrections are opposite documents.
/// </summary>
public sealed class InventoryService(IInventoryRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit,
    INumberingService numbering, LedgerPoster ledger, IAdminRepository admin, IClock clock, Purchasing.IDeliveryRepository deliveries,
    Accounting.IExchangeRates rates)
{
    // ---- warehouses ----------------------------------------------------------------------------------------------------

    public async Task<PagedResult<WarehouseListItem>> ListWarehousesAsync(WarehouseQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Inventory.StockView);
        if (q.WarehouseType is not null && !WarehouseType.All.Contains(q.WarehouseType)) throw ValidationException.For("warehouseType", "Loại kho không hợp lệ.");
        var scope = await authz.GetProjectScopeAsync(Permissions.Inventory.StockView);
        return await repo.ListWarehousesAsync(me.TenantId, me.CompanyId, q, scope, me.UserId);
    }

    public async Task<WarehouseDetail> GetWarehouseAsync(long id)
    {
        await WarehouseAccessAsync(id, Permissions.Inventory.StockView);
        return (await repo.WarehouseDetailAsync(me.TenantId, id))!;
    }

    public async Task<WarehouseDetail> CreateWarehouseAsync(WarehouseInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Inventory.WarehouseManage);
        var clean = await ValidateWarehouseAsync(input, null);
        var id = await db.InTransactionAsync(async () =>
        {
            var code = clean.WarehouseCode ?? await repo.NextWarehouseCodeAsync(me.CompanyId);
            if (await repo.WarehouseCodeExistsAsync(me.CompanyId, code, null)) throw new ConflictException($"Mã kho {code} đã tồn tại.", "DUPLICATE_CODE");
            var newId = await repo.InsertWarehouseAsync(me.TenantId, me.CompanyId, code, clean, me.UserId);
            await audit.WriteAsync("CREATE", "inv.Warehouse", newId, null, clean with { WarehouseCode = code });
            return newId;
        });
        return (await repo.WarehouseDetailAsync(me.TenantId, id))!;
    }

    public async Task<WarehouseDetail> UpdateWarehouseAsync(long id, WarehouseInput input)
    {
        var w = await WarehouseAccessAsync(id, Permissions.Inventory.WarehouseManage);
        if (w.Status != "ACTIVE") throw new BusinessRuleException("WAREHOUSE_CLOSED", "Kho đã đóng.");
        var clean = await ValidateWarehouseAsync(input, w);
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            var code = clean.WarehouseCode ?? w.WarehouseCode;
            if (await repo.WarehouseCodeExistsAsync(me.CompanyId, code, id)) throw new ConflictException($"Mã kho {code} đã tồn tại.", "DUPLICATE_CODE");
            if (!await repo.UpdateWarehouseAsync(id, clean with { WarehouseCode = code }, rv, me.UserId))
                throw new ConflictException("Kho đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE", "inv.Warehouse", id, w, clean);
        });
        return (await repo.WarehouseDetailAsync(me.TenantId, id))!;
    }

    /// <summary>Closing is allowed only for an empty warehouse without draft documents; history stays.</summary>
    public async Task<WarehouseDetail> CloseWarehouseAsync(long id)
    {
        var w = await WarehouseAccessAsync(id, Permissions.Inventory.WarehouseManage);
        if (w.Status != "ACTIVE") throw new BusinessRuleException("WAREHOUSE_CLOSED", "Kho đã đóng.");
        await db.InTransactionAsync(async () =>
        {
            await repo.WarehouseAsync(me.TenantId, me.CompanyId, id, forUpdate: true);
            var (qty, drafts) = await repo.WarehouseOpenItemsAsync(id);
            if (qty > 0) throw new BusinessRuleException("WAREHOUSE_NOT_EMPTY", "Kho còn tồn – chuyển hoặc xuất hết trước khi đóng.");
            if (drafts > 0) throw new BusinessRuleException("WAREHOUSE_HAS_DRAFTS", "Kho còn chứng từ nháp – ghi sổ hoặc hủy trước khi đóng.");
            if (w.IsCounting) throw new BusinessRuleException("WAREHOUSE_COUNTING", "Kho đang kiểm kê.");
            await repo.SetWarehouseStatusAsync(id, "ACTIVE", "CLOSED", me.UserId);
            await audit.WriteAsync("CLOSE", "inv.Warehouse", id, new { w.Status }, new { Status = "CLOSED" });
        });
        return (await repo.WarehouseDetailAsync(me.TenantId, id))!;
    }

    public async Task<WarehouseDetail> SetMinLevelAsync(long id, MinLevelInput input)
    {
        await WarehouseAccessAsync(id, Permissions.Inventory.WarehouseManage);
        if (input.MinQuantity < 0) throw ValidationException.For("minQuantity", "Tồn tối thiểu không được âm.");
        if (input.ReorderQuantity < 0) throw ValidationException.For("reorderQuantity", "Lượng đặt lại không được âm.");
        _ = await repo.MaterialAsync(me.TenantId, input.MaterialId) ?? throw ValidationException.For("materialId", "Vật tư không tồn tại.");
        await db.InTransactionAsync(async () =>
        {
            await repo.UpsertMinLevelAsync(me.TenantId, id, input, me.UserId);
            await audit.WriteAsync("SET_MIN_LEVEL", "inv.Warehouse", id, null, input);
        });
        return (await repo.WarehouseDetailAsync(me.TenantId, id))!;
    }

    public async Task<WarehouseDetail> RemoveMinLevelAsync(long id, long materialId)
    {
        await WarehouseAccessAsync(id, Permissions.Inventory.WarehouseManage);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.DeleteMinLevelAsync(id, materialId)) throw new NotFoundException("Định mức tồn", materialId);
            await audit.WriteAsync("REMOVE_MIN_LEVEL", "inv.Warehouse", id, new { materialId }, null);
        });
        return (await repo.WarehouseDetailAsync(me.TenantId, id))!;
    }

    private async Task<WarehouseInput> ValidateWarehouseAsync(WarehouseInput i, WarehouseRow? current)
    {
        if (!WarehouseType.All.Contains(i.WarehouseType)) throw ValidationException.For("warehouseType", "Loại kho không hợp lệ.");
        var code = AdminService.Optional(i.WarehouseCode, "warehouseCode", 50)?.ToUpperInvariant();
        if (code is not null && !System.Text.RegularExpressions.Regex.IsMatch(code, "^[A-Z0-9][A-Z0-9._-]*$"))
            throw ValidationException.For("warehouseCode", "Mã kho chỉ gồm chữ, số, dấu chấm, gạch.");
        if (i.WarehouseType == WarehouseType.Site && i.ProjectId is null) throw ValidationException.For("projectId", "Kho công trình phải gắn dự án.");
        if (current is not null && current.ProjectId != i.ProjectId && (await repo.WarehouseOpenItemsAsync(current.Id)).Quantity > 0)
            throw ValidationException.For("projectId", "Không đổi dự án của kho đang có tồn.");
        if (i.ProjectId is { } pid)
        {
            var st = await repo.ProjectStatusAsync(me.TenantId, me.CompanyId, pid) ?? throw new NotFoundException("Dự án", pid);
            await authz.EnsureProjectAccessAsync(pid, Permissions.Inventory.WarehouseManage);
            if (current?.ProjectId != pid && st is not (ProjectStatus.Planning or ProjectStatus.Active))
                throw new BusinessRuleException("PROJECT_NOT_OPEN", "Dự án không ở trạng thái cho phép lập kho.");
        }
        if (i.KeeperUserId is { } k && !await repo.InternalUserAsync(me.TenantId, k)) throw ValidationException.For("keeperUserId", "Thủ kho phải là người dùng nội bộ đang hoạt động.");
        return i with
        {
            WarehouseCode = code, WarehouseName = AdminService.Required(i.WarehouseName, "warehouseName"),
            Address = AdminService.Optional(i.Address, "address", 500),
        };
    }

    private async Task<WarehouseRow> WarehouseAccessAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var w = await repo.WarehouseAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Kho", id);
        if (w.ProjectId is { } pid) await authz.EnsureProjectAccessAsync(pid, permission);
        return w;
    }

    // ---- stock documents ----------------------------------------------------------------------------------------------

    public async Task<PagedResult<StockDocListItem>> ListDocsAsync(StockDocQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Inventory.StockView);
        if (q.DocType is not null && !StockDocType.All.Contains(q.DocType)) throw ValidationException.For("docType", "Loại chứng từ không hợp lệ.");
        var scope = await authz.GetProjectScopeAsync(Permissions.Inventory.StockView);
        return await repo.ListDocsAsync(me.TenantId, me.CompanyId, q, scope, me.UserId);
    }

    /// <summary>Approved / sent / partially received purchase orders with quantity still to receive – the storekeeper's inbox.</summary>
    public async Task<PagedResult<PendingReceiptItem>> PendingReceiptsAsync(PendingReceiptQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Inventory.StockView);
        var scope = await authz.GetProjectScopeAsync(Permissions.Inventory.StockView);
        return await repo.PendingReceiptsAsync(me.TenantId, me.CompanyId, q, scope, me.UserId, clock.Today);
    }

    public async Task<StockDocDetail> GetDocAsync(long id)
    {
        await DocAccessAsync(id, Permissions.Inventory.StockView);
        return (await repo.DocAsync(me.TenantId, id))!;
    }

    public async Task<StockDocDetail> CreateDocAsync(StockDocInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Inventory.StockPost);
        if (!StockDocType.UserCreatable.Contains(input.DocType)) throw ValidationException.For("docType", "Loại chứng từ không lập trực tiếp được.");
        var id = await db.InTransactionAsync(async () =>
        {
            var v = await ValidateDocAsync(input, null);
            var no = await numbering.NextAsync("STOCK_" + (input.DocType == StockDocType.TransferOut ? "TRANSFER" : input.DocType), StockDocType.Prefix(input.DocType));
            var newId = await repo.InsertDocAsync(me.TenantId, me.CompanyId, no, input.DocType, input.WarehouseId, v.CounterWarehouseId, v.ProjectId, v.PoId,
                v.PartnerId, input.WbsItemId, null, v.DocDate, v.Reason, me.UserId);
            await repo.ReplaceLinesAsync(me.TenantId, newId, v.Lines, me.UserId);
            await audit.WriteAsync("CREATE", "inv.StockDocument", newId, null, new { no, input.DocType, v });
            return newId;
        });
        return (await repo.DocAsync(me.TenantId, id))!;
    }

    /// <summary>Draft goods receipt with the remaining (ordered − net received) quantity of every line of an approved purchase order.</summary>
    public async Task<StockDocDetail> CreateReceiptFromPoAsync(long poId, ReceiptFromPoInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Inventory.StockPost);
        var po = await repo.PoAsync(me.TenantId, me.CompanyId, poId) ?? throw new NotFoundException("Đơn mua hàng", poId);
        await authz.EnsureProjectAccessAsync(po.ProjectId, Permissions.Inventory.StockPost);
        var poLines = await repo.PoLinesAsync(poId);
        string reason = $"Nhập kho theo đơn {po.PoNo}";
        Dictionary<long, decimal>? planned = null;
        if (input.DeliveryId is { } deliveryId)
        {
            var d = await deliveries.HeadAsync(me.TenantId, me.CompanyId, deliveryId);
            if (d is null || d.PoId != poId) throw ValidationException.For("deliveryId", "Đợt giao không thuộc đơn mua hàng.");
            if (!Purchasing.DeliveryStatus.Open.Contains(d.Status)) throw new BusinessRuleException("DELIVERY_CLOSED", $"Đợt giao {d.DeliveryNo} đã nhận hoặc đã hủy.");
            if ((await deliveries.GetAsync(me.TenantId, deliveryId, clock.Today))?.DraftReceiptNo is { } draftNo)
                throw new BusinessRuleException("DELIVERY_HAS_RECEIPT", $"Đợt giao {d.DeliveryNo} đã có phiếu nhập nháp {draftNo}.");
            planned = (await deliveries.LinesAsync(deliveryId)).ToDictionary(l => l.PoLineId, l => l.PlannedQuantity);
            reason = $"Nhập kho theo đơn {po.PoNo} – đợt giao {d.DeliveryNo}";
        }
        // planned quantity of the delivery, never more than what is still open on the order line
        var lines = poLines.Select(l => (Line: l, Open: l.Quantity - (l.ReceivedQuantity - l.ReturnedQuantity)))
            .Select(x => (x.Line, Qty: planned is null ? x.Open : Math.Min(x.Open, planned.GetValueOrDefault(x.Line.Id))))
            .Where(x => x.Qty > 0)
            .Select(x => new StockLineInput(x.Line.MaterialId, x.Qty, null, null, null, null, x.Line.Id, x.Line.BoqItemId, x.Line.CostCodeId, null)).ToList();
        if (lines.Count == 0)
            throw new BusinessRuleException("PO_FULLY_RECEIVED", planned is null ? "Đơn mua hàng đã nhận đủ." : "Các dòng của đợt giao đã nhận đủ.");
        return await db.InTransactionAsync(async () =>
        {
            var doc = await CreateDocAsync(new StockDocInput(StockDocType.Receipt, input.WarehouseId, null, po.ProjectId, poId, null, input.DocDate, reason, lines));
            if (input.DeliveryId is not { } did) return doc;
            await deliveries.LinkReceiptAsync(doc.Id, did);
            return (await repo.DocAsync(me.TenantId, doc.Id))!;
        });
    }

    public async Task<StockDocDetail> UpdateDocAsync(long id, StockDocInput input)
    {
        var head = await DocAccessAsync(id, Permissions.Inventory.StockPost);
        if (head.Status != StockDocStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa chứng từ kho ở trạng thái Nháp.");
        if (input.DocType != head.DocType || input.WarehouseId != head.WarehouseId || input.PoId != head.PoId)
            throw ValidationException.For("docType", "Không đổi loại chứng từ, kho hoặc đơn mua hàng của chứng từ.");
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            var v = await ValidateDocAsync(input, head);
            if (!await repo.UpdateDocAsync(id, v.CounterWarehouseId, v.ProjectId, input.WbsItemId, v.DocDate, v.Reason, rv, me.UserId))
                throw new ConflictException("Chứng từ đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.ReplaceLinesAsync(me.TenantId, id, v.Lines, me.UserId);
            await audit.WriteAsync("UPDATE", "inv.StockDocument", id, null, v);
        });
        return (await repo.DocAsync(me.TenantId, id))!;
    }

    public async Task<StockDocDetail> CancelDocAsync(long id, ReasonInput input)
    {
        var head = await DocAccessAsync(id, Permissions.Inventory.StockPost);
        var reason = AdminService.Required(input.Reason, "reason", 1000);
        if (head.Status != StockDocStatus.Draft)
            throw new BusinessRuleException("INVALID_STATUS", "Chỉ hủy chứng từ nháp. Chứng từ đã ghi sổ được điều chỉnh bằng chứng từ ngược chiều.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetDocStatusAsync(id, StockDocStatus.Draft, StockDocStatus.Cancelled, me.UserId))
                throw new ConflictException("Chứng từ vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("CANCEL", "inv.StockDocument", id, new { head.Status }, new { Status = StockDocStatus.Cancelled, reason });
        });
        return (await repo.DocAsync(me.TenantId, id))!;
    }

    /// <summary>Posts a draft: stock movements, balances, purchase-order quantities and the project cost ledger – all or nothing.</summary>
    public async Task<StockDocDetail> PostDocAsync(long id)
    {
        var head = await DocAccessAsync(id, Permissions.Inventory.StockPost);
        if (head.Status != StockDocStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chứng từ không ở trạng thái Nháp.");
        await db.InTransactionAsync(async () =>
        {
            var locked = (await repo.DocHeadAsync(me.TenantId, me.CompanyId, id, forUpdate: true))!;
            if (locked.Status != StockDocStatus.Draft) throw new ConflictException("Chứng từ đã được ghi sổ hoặc hủy.", "CONCURRENCY_CONFLICT");
            if (locked.DocDate > clock.Today) throw ValidationException.For("docDate", "Không ghi sổ chứng từ có ngày trong tương lai.");
            if (await admin.IsDateInClosedPeriodAsync(me.TenantId, me.CompanyId, locked.DocDate))
                throw new BusinessRuleException("PERIOD_CLOSED", $"Ngày {locked.DocDate:dd/MM/yyyy} thuộc kỳ kế toán đã khóa sổ.");
            // re-validate against the current state (warehouse open, project open, PO quantities)
            var dbLines = await repo.DocLinesAsync(id);
            var valid = await ValidateDocAsync(ToInput(locked, dbLines), locked, posting: true);
            // A receipt on a foreign-currency order takes the rate known now (the draft may have been saved before the rate was entered).
            if (locked.DocType == StockDocType.Receipt && locked.PoId is not null)
                for (var n = 0; n < dbLines.Count && n < valid.Lines.Count; n++)
                    if (dbLines[n].UnitCost != valid.Lines[n].UnitCost) await repo.SetLineCostAsync(dbLines[n].Id, valid.Lines[n].UnitCost);
            await PostLinesAsync(locked);
            if (locked.DocType == StockDocType.TransferOut) await PostTransferInAsync(locked);
            if (locked.DocType == StockDocType.Receipt && await deliveries.CompleteByReceiptAsync(id, locked.DocDate, me.UserId) is { } deliveryId)
                await audit.WriteAsync("DELIVERED", "pur.Delivery", deliveryId, null, new { Status = Purchasing.DeliveryStatus.Delivered, ActualDate = locked.DocDate, StockDocumentId = id });
            if (locked.DocType == StockDocType.Receipt && locked.PoId is { } receivedPo) await deliveries.CloseFulfilledAsync(receivedPo, me.UserId);
            await audit.WriteAsync("POST", "inv.StockDocument", id, new { locked.Status }, new { Status = StockDocStatus.Posted });
        });
        return (await repo.DocAsync(me.TenantId, id))!;
    }

    private async Task PostLinesAsync(StockDocHead d)
    {
        var w = (await repo.WarehouseAsync(me.TenantId, me.CompanyId, d.WarehouseId, forUpdate: true))!;
        if (w.IsCounting) throw new BusinessRuleException("WAREHOUSE_COUNTING", $"Kho {w.WarehouseCode} đang kiểm kê – tạm dừng nhập xuất.");
        if (w.Status != "ACTIVE") throw new BusinessRuleException("WAREHOUSE_CLOSED", $"Kho {w.WarehouseCode} đã đóng.");
        var lines = await repo.DocLinesAsync(d.Id);
        var postings = new List<LedgerPosting>();
        if (d.PoId is { } poId) await repo.PoLinesAsync(poId, forUpdate: true); // serialise concurrent receipts of one order
        foreach (var l in lines)
        {
            var inbound = StockDocType.Inbound.Contains(d.DocType) || d.DocType == StockDocType.Adjustment && l.Quantity > 0;
            var qty = Math.Abs(l.Quantity);
            var bal = await repo.LockBalanceAsync(d.WarehouseId, l.MaterialId, l.LotId);
            decimal onHand = bal?.Quantity ?? 0, total = bal?.TotalValue ?? 0, avg = bal?.AvgUnitCost ?? 0;
            decimal valueIn = 0, valueOut = 0, unitCost;
            if (inbound)
            {
                unitCost = d.DocType switch
                {
                    StockDocType.Receipt or StockDocType.TransferIn => l.UnitCost,
                    StockDocType.ReturnFromSite => l.UnitCost > 0 ? l.UnitCost : avg,
                    _ => avg, // positive count adjustment at the current average
                };
                valueIn = Math.Round(qty * unitCost, 4);
                onHand += qty; total += valueIn;
                avg = onHand == 0 ? 0 : Math.Round(total / onHand, 4);
            }
            else
            {
                if (qty > onHand)
                    throw new BusinessRuleException("INSUFFICIENT_STOCK", $"Dòng {l.LineNo}: tồn kho {onHand:0.###} không đủ để xuất {qty:0.###}.");
                unitCost = avg;
                valueOut = qty == onHand ? total : Math.Round(qty * avg, 4); // last unit takes the remaining value – no residue
                onHand -= qty; total -= valueOut;
                if (onHand == 0) { total = 0; }
            }
            await repo.SaveBalanceAsync(me.TenantId, bal?.Id, d.WarehouseId, l.MaterialId, l.LotId, onHand, onHand == 0 ? avg : Math.Round(total / onHand, 4), total, me.UserId);
            await repo.InsertMovementAsync(new StockMovement(me.TenantId, me.CompanyId, d.WarehouseId, l.MaterialId, l.LotId, l.Id, d.ProjectId, d.DocDate,
                inbound ? qty : 0, inbound ? 0 : qty, unitCost, valueIn, valueOut, onHand));
            if (unitCost != l.UnitCost) await repo.SetLineCostAsync(l.Id, unitCost);

            if (l.PoLineId is { } plId)
            {
                if (d.DocType == StockDocType.Receipt && !await repo.AddPoReceivedAsync(plId, qty, me.UserId))
                    throw new BusinessRuleException("QTY_EXCEEDS_PO", $"Dòng {l.LineNo}: số lượng nhập vượt số lượng còn lại của đơn mua hàng.");
                if (d.DocType == StockDocType.ReturnToSupplier && !await repo.AddPoReturnedAsync(plId, qty, me.UserId))
                    throw new BusinessRuleException("QTY_EXCEEDS_RECEIVED", $"Dòng {l.LineNo}: số lượng trả vượt số lượng đã nhận của đơn mua hàng.");
            }

            if (d.ProjectId is { } pid && StockDocType.ProjectCharging.Contains(d.DocType))
            {
                var amount = valueOut - valueIn;
                if (amount != 0)
                    postings.Add(new LedgerPosting(pid, Ledger.Cost, Ledger.Incurred, l.CostCodeId, null, amount, Ledger.SourceStock, d.Id, l.Id,
                        $"{d.DocNo}: vật tư {(amount > 0 ? "sử dụng" : "hoàn trả")} dòng {l.LineNo}", WbsItemId: d.WbsItemId));
            }
        }
        if (d.PoId is { } po) await RefreshPoStatusAsync(po);
        if (!await repo.SetDocStatusAsync(d.Id, StockDocStatus.Draft, StockDocStatus.Posted, me.UserId, posted: true))
            throw new ConflictException("Chứng từ vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
        await ledger.PostAtAsync(me.TenantId, me.CompanyId, d.DocDate, postings);
    }

    /// <summary>A posted transfer-out creates and posts its transfer-in at the destination with the same lines at the cost that left the source.</summary>
    private async Task PostTransferInAsync(StockDocHead outDoc)
    {
        var dest = outDoc.CounterWarehouseId!.Value;
        var lines = await repo.DocLinesAsync(outDoc.Id);
        var destWh = (await repo.WarehouseAsync(me.TenantId, me.CompanyId, dest))!;
        var no = await numbering.NextAsync("STOCK_TRANSFER", StockDocType.Prefix(StockDocType.TransferIn));
        var inId = await repo.InsertDocAsync(me.TenantId, me.CompanyId, no, StockDocType.TransferIn, dest, outDoc.WarehouseId, destWh.ProjectId, null, null, null,
            null, outDoc.DocDate, $"Nhận chuyển kho từ {outDoc.DocNo}", me.UserId);
        await repo.ReplaceLinesAsync(me.TenantId, inId, lines.Select(l => new CleanStockLine(l.MaterialId, l.UomId, l.Quantity, l.UnitCost, l.LotId, null,
            l.BoqItemId, l.CostCodeId, "NA", l.Note)).ToList(), me.UserId);
        await repo.SetTransferPairAsync(outDoc.Id, inId);
        var inHead = (await repo.DocHeadAsync(me.TenantId, me.CompanyId, inId, forUpdate: true))!;
        await PostLinesAsync(inHead);
        await audit.WriteAsync("POST", "inv.StockDocument", inId, null, new { Status = StockDocStatus.Posted, pairOf = outDoc.Id });
    }

    private async Task RefreshPoStatusAsync(long poId)
    {
        var po = (await repo.PoAsync(me.TenantId, me.CompanyId, poId))!;
        var lines = await repo.PoLinesAsync(poId);
        var full = lines.All(l => l.ReceivedQuantity - l.ReturnedQuantity >= l.Quantity);
        var any = lines.Any(l => l.ReceivedQuantity > 0);
        var status = full ? PoStatus.Received : any ? PoStatus.PartiallyReceived : po.Status;
        if (status != po.Status) await repo.SetPoStatusAsync(poId, status, me.UserId);
    }

    private sealed record ValidDoc(long? CounterWarehouseId, long? ProjectId, long? PoId, long? PartnerId, DateOnly DocDate, string? Reason,
        IReadOnlyList<CleanStockLine> Lines);

    private static StockDocInput ToInput(StockDocHead h, IReadOnlyList<StockLineRow> lines) =>
        new(h.DocType, h.WarehouseId, h.CounterWarehouseId, h.ProjectId, h.PoId, h.WbsItemId, h.DocDate, h.Reason,
            lines.Select(l => new StockLineInput(l.MaterialId, l.Quantity, l.UnitCost, l.LotId, null, null, l.PoLineId, l.BoqItemId, l.CostCodeId, l.Note)).ToList());

    private async Task<ValidDoc> ValidateDocAsync(StockDocInput i, StockDocHead? current, bool posting = false)
    {
        var generated = current?.DocType is StockDocType.TransferIn or StockDocType.Adjustment;
        var w = await repo.WarehouseAsync(me.TenantId, me.CompanyId, i.WarehouseId) ?? throw ValidationException.For("warehouseId", "Kho không tồn tại.");
        if (w.ProjectId is { } wp) await authz.EnsureProjectAccessAsync(wp, Permissions.Inventory.StockPost);
        if (w.Status != "ACTIVE") throw new BusinessRuleException("WAREHOUSE_CLOSED", $"Kho {w.WarehouseCode} đã đóng.");
        var date = i.DocDate ?? current?.DocDate ?? clock.Today;
        if (date > clock.Today) throw ValidationException.For("docDate", "Ngày chứng từ không được ở tương lai.");
        var reason = AdminService.Optional(i.Reason, "reason", 1000);

        long? counter = null, projectId = i.ProjectId, poId = null, partnerId = null;
        Dictionary<long, PoLineRef> poLines = [];
        // Foreign-currency order: stock is valued in VND at the order price × the company's rate of the document date (0 on a draft until a rate exists).
        decimal? fxRate = null;
        var foreignPo = false;
        switch (i.DocType)
        {
            case StockDocType.TransferOut:
                counter = i.CounterWarehouseId ?? throw ValidationException.For("counterWarehouseId", "Chọn kho nhận.");
                if (counter == i.WarehouseId) throw ValidationException.For("counterWarehouseId", "Kho nhận phải khác kho xuất.");
                var cw = await repo.WarehouseAsync(me.TenantId, me.CompanyId, counter.Value) ?? throw ValidationException.For("counterWarehouseId", "Kho nhận không tồn tại.");
                if (cw.Status != "ACTIVE") throw new BusinessRuleException("WAREHOUSE_CLOSED", $"Kho {cw.WarehouseCode} đã đóng.");
                if (cw.ProjectId is { } cp) await authz.EnsureProjectAccessAsync(cp, Permissions.Inventory.StockPost);
                projectId = null;
                break;
            case StockDocType.TransferIn:
                counter = i.CounterWarehouseId;
                projectId = w.ProjectId;
                break;
            case StockDocType.Receipt:
            case StockDocType.ReturnToSupplier:
                if (i.PoId is { } rp)
                {
                    var po = await repo.PoAsync(me.TenantId, me.CompanyId, rp) ?? throw ValidationException.For("poId", "Đơn mua hàng không tồn tại.");
                    await authz.EnsureProjectAccessAsync(po.ProjectId, Permissions.Inventory.StockPost);
                    if (i.DocType == StockDocType.Receipt && po.Status is not (PoStatus.Approved or PoStatus.Sent or PoStatus.PartiallyReceived))
                        throw new BusinessRuleException("PO_NOT_RECEIVABLE", $"Đơn {po.PoNo} không ở trạng thái nhận hàng (cần đã duyệt/đã gửi).");
                    if (i.DocType == StockDocType.ReturnToSupplier && po.Status is not (PoStatus.PartiallyReceived or PoStatus.Received))
                        throw new BusinessRuleException("PO_NOT_RECEIVED", $"Đơn {po.PoNo} chưa nhận hàng.");
                    poId = po.Id; partnerId = po.SupplierPartnerId; projectId = po.ProjectId;
                    poLines = (await repo.PoLinesAsync(po.Id)).ToDictionary(x => x.Id);
                    if (po.FxCurrencyId is { } fxc)
                    {
                        foreignPo = true;
                        fxRate = (await rates.FindAsync(me.TenantId, me.CompanyId, fxc, date))?.Rate;
                        if (fxRate is null && posting && i.DocType == StockDocType.Receipt)
                            throw new BusinessRuleException("FX_RATE_MISSING", $"Đơn {po.PoNo} bằng {po.FxCurrencyCode}: chưa có tỷ giá {po.FxCurrencyCode} trong "
                                + $"{Accounting.GlFxRates.MaxAgeDays} ngày đến {date:dd/MM/yyyy} để tính giá nhập kho bằng VND – nhập ở Sổ sách kế toán → Tỷ giá & ngoại tệ.");
                    }
                }
                else if (i.DocType == StockDocType.ReturnToSupplier) throw ValidationException.For("poId", "Trả hàng nhà cung cấp phải theo đơn mua hàng.");
                else projectId = w.ProjectId; // manual receipt (e.g. opening stock) belongs to the warehouse's project, if any
                break;
            case StockDocType.Issue:
            case StockDocType.ReturnFromSite:
                projectId ??= w.ProjectId;
                if (projectId is null) throw ValidationException.For("projectId", i.DocType == StockDocType.Issue ? "Chọn dự án nhận vật tư." : "Chọn dự án trả vật tư.");
                break;
            case StockDocType.Damage:
            case StockDocType.Adjustment:
                projectId = w.ProjectId; // losses in a site warehouse are a cost of its project
                break;
        }
        if (projectId is { } pid)
        {
            var st = await repo.ProjectStatusAsync(me.TenantId, me.CompanyId, pid) ?? throw ValidationException.For("projectId", "Dự án không tồn tại.");
            await authz.EnsureProjectAccessAsync(pid, Permissions.Inventory.StockPost);
            if (i.DocType == StockDocType.Issue && st is not (ProjectStatus.Planning or ProjectStatus.Active))
                throw new BusinessRuleException("PROJECT_NOT_OPEN", "Dự án không ở trạng thái nhận vật tư.");
            if (w.ProjectId is { } own && own != pid && i.DocType is StockDocType.Issue or StockDocType.ReturnFromSite)
                throw ValidationException.For("projectId", "Kho công trình chỉ xuất/nhận trả cho dự án của kho – dùng chuyển kho cho dự án khác.");
        }
        if (i.WbsItemId is { } wbs && (projectId is null || !await repo.WbsItemOfProjectAsync(projectId.Value, wbs)))
            throw ValidationException.For("wbsItemId", "Hạng mục WBS phải thuộc dự án của chứng từ.");

        if (i.Lines is null || i.Lines.Count == 0) throw ValidationException.For("lines", "Chứng từ phải có ít nhất một dòng.");
        if (i.Lines.Count > 300) throw ValidationException.For("lines", "Tối đa 300 dòng.");
        var lines = new List<CleanStockLine>();
        var outNeeds = new Dictionary<(long, long?), decimal>();
        for (var n = 0; n < i.Lines.Count; n++)
        {
            var x = i.Lines[n];
            var f = $"lines[{n}]";
            var m = await repo.MaterialAsync(me.TenantId, x.MaterialId) ?? throw ValidationException.For($"{f}.materialId", "Vật tư không tồn tại.");
            if (x.Quantity <= 0 && !(generated && i.DocType == StockDocType.Adjustment && x.Quantity != 0))
                throw ValidationException.For($"{f}.quantity", "Số lượng phải > 0.");
            decimal cost = 0;
            long? poLineId = null, boq = x.BoqItemId, costCode = x.CostCodeId;
            if (poId is not null)
            {
                if (x.PoLineId is not { } pl || !poLines.TryGetValue(pl, out var pol)) throw ValidationException.For($"{f}.poLineId", "Dòng phải thuộc đơn mua hàng.");
                if (pol.MaterialId != m.Id) throw ValidationException.For($"{f}.materialId", "Vật tư khác với dòng đơn mua hàng.");
                if (pol.UomId != m.BaseUomId) throw new BusinessRuleException("UOM_NOT_BASE", $"Dòng đơn {pol.LineNo} không dùng đơn vị tính cơ sở của vật tư – chưa hỗ trợ quy đổi.");
                var net = pol.ReceivedQuantity - pol.ReturnedQuantity;
                if (i.DocType == StockDocType.Receipt && x.Quantity > pol.Quantity - net)
                    throw new BusinessRuleException("QTY_EXCEEDS_PO", $"Dòng {n + 1}: nhập {x.Quantity:0.###} vượt số lượng còn lại {pol.Quantity - net:0.###} của đơn.");
                if (i.DocType == StockDocType.ReturnToSupplier && x.Quantity > net)
                    throw new BusinessRuleException("QTY_EXCEEDS_RECEIVED", $"Dòng {n + 1}: trả {x.Quantity:0.###} vượt số lượng đã nhận {net:0.###}.");
                poLineId = pol.Id; cost = !foreignPo ? pol.UnitPrice : fxRate is { } fr ? Math.Round(pol.UnitPrice * fr, 4, MidpointRounding.AwayFromZero) : 0; boq ??= pol.BoqItemId; costCode ??= pol.CostCodeId;
            }
            else if (x.PoLineId is not null) throw ValidationException.For($"{f}.poLineId", "Chứng từ không theo đơn mua hàng.");
            else if (i.DocType == StockDocType.Receipt)
            {
                if (m.Status != "ACTIVE") throw ValidationException.For($"{f}.materialId", $"Vật tư {m.MaterialCode} chưa ở trạng thái Hoạt động.");
                if (x.UnitCost is not { } uc || uc < 0) throw ValidationException.For($"{f}.unitCost", "Nhập đơn giá (≥ 0) cho phiếu nhập không theo đơn mua.");
                cost = uc;
            }
            else if (i.DocType is StockDocType.ReturnFromSite or StockDocType.TransferIn && x.UnitCost is { } rc)
            {
                if (rc < 0) throw ValidationException.For($"{f}.unitCost", "Đơn giá không được âm.");
                cost = rc;
            }

            long? lotId = x.LotId;
            if (lotId is { } lid)
            {
                if (await repo.LotMaterialAsync(me.TenantId, lid) != m.Id) throw ValidationException.For($"{f}.lotId", "Lô không thuộc vật tư.");
            }
            else if (AdminService.Optional(x.LotNo, $"{f}.lotNo", 100) is { } lotNo)
            {
                if (!StockDocType.Inbound.Contains(i.DocType)) throw ValidationException.For($"{f}.lotNo", "Chỉ khai báo lô mới khi nhập kho; khi xuất hãy chọn lô đang tồn.");
                lotId = await repo.EnsureLotAsync(me.TenantId, m.Id, lotNo, x.LotExpiryDate, me.UserId);
            }
            if (boq is { } b && (projectId is null || !await repo.BoqItemOfProjectAsync(me.TenantId, projectId.Value, b)))
                throw ValidationException.For($"{f}.boqItemId", "Hạng mục BOQ phải thuộc BOQ đã duyệt của dự án.");
            if (costCode is { } cc && !await repo.CostCodeExistsAsync(me.TenantId, cc)) throw ValidationException.For($"{f}.costCodeId", "Mã chi phí không tồn tại.");

            var outbound = !StockDocType.Inbound.Contains(i.DocType) && !(i.DocType == StockDocType.Adjustment && x.Quantity > 0);
            if (outbound)
            {
                var key = (m.Id, lotId);
                outNeeds[key] = outNeeds.GetValueOrDefault(key) + Math.Abs(x.Quantity);
            }
            lines.Add(new CleanStockLine(m.Id, m.BaseUomId, x.Quantity, cost, lotId, poLineId, boq, costCode,
                i.DocType == StockDocType.Receipt ? "PENDING" : "NA", AdminService.Optional(x.Note, $"{f}.note", 500)));
        }
        // early feedback for drafts; the authoritative check runs under lock while posting
        if (!posting)
            foreach (var ((mat, lot), need) in outNeeds)
            {
                var have = await repo.AvailableAsync(i.WarehouseId, mat, lot);
                if (need > have)
                {
                    var m = (await repo.MaterialAsync(me.TenantId, mat))!;
                    throw new BusinessRuleException("INSUFFICIENT_STOCK", $"{m.MaterialCode}: tồn {have:0.###} không đủ cho {need:0.###}.");
                }
            }
        return new ValidDoc(counter, projectId, poId, partnerId, date, reason, lines);
    }

    private async Task<StockDocHead> DocAccessAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var head = await repo.DocHeadAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Chứng từ kho", id);
        var w = (await repo.WarehouseAsync(me.TenantId, me.CompanyId, head.WarehouseId))!;
        if (w.ProjectId is { } wp) await authz.EnsureProjectAccessAsync(wp, permission);
        else if (head.ProjectId is { } pid && permission != Permissions.Inventory.StockView) await authz.EnsureProjectAccessAsync(pid, permission);
        return head;
    }

    // ---- stock counts ---------------------------------------------------------------------------------------------------

    public async Task<PagedResult<StockCountListItem>> ListCountsAsync(StockCountQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Inventory.StockView);
        var scope = await authz.GetProjectScopeAsync(Permissions.Inventory.StockView);
        return await repo.ListCountsAsync(me.TenantId, me.CompanyId, q, scope, me.UserId);
    }

    public async Task<StockCountDetail> GetCountAsync(long id)
    {
        var c = await CountAccessAsync(id, Permissions.Inventory.StockView);
        return (await repo.CountAsync(me.TenantId, c.Id))!;
    }

    /// <summary>Starts a count: snapshots every non-zero balance of the warehouse and freezes postings there until it is completed.</summary>
    public async Task<StockCountDetail> StartCountAsync(StockCountInput input)
    {
        await WarehouseAccessAsync(input.WarehouseId, Permissions.Inventory.CountManage);
        var note = AdminService.Optional(input.Note, "note", 1000);
        var date = input.CountDate ?? clock.Today;
        if (date > clock.Today) throw ValidationException.For("countDate", "Ngày kiểm kê không được ở tương lai.");
        var id = await db.InTransactionAsync(async () =>
        {
            var w = (await repo.WarehouseAsync(me.TenantId, me.CompanyId, input.WarehouseId, forUpdate: true))!;
            if (w.Status != "ACTIVE") throw new BusinessRuleException("WAREHOUSE_CLOSED", "Kho đã đóng.");
            if (w.IsCounting) throw new ConflictException("Kho đang có phiên kiểm kê chưa hoàn tất.", "WAREHOUSE_COUNTING");
            var no = await numbering.NextAsync("STOCK_COUNT", "KK");
            var newId = await repo.InsertCountAsync(me.TenantId, me.CompanyId, no, w.Id, date, note, me.UserId);
            await repo.SnapshotCountAsync(me.TenantId, newId, w.Id, me.UserId);
            await audit.WriteAsync("START", "inv.StockCount", newId, null, new { no, w.Id, date });
            return newId;
        });
        return (await repo.CountAsync(me.TenantId, id))!;
    }

    public async Task<StockCountDetail> SaveCountedAsync(long id, CountedInput input)
    {
        var c = await CountAccessAsync(id, Permissions.Inventory.CountManage);
        if (c.Status != StockCountStatus.Counting) throw new BusinessRuleException("INVALID_STATUS", "Phiên kiểm kê đã kết thúc.");
        if (input.Lines is null || input.Lines.Count == 0) throw ValidationException.For("lines", "Không có dòng nào.");
        await db.InTransactionAsync(async () =>
        {
            var existing = (await repo.CountLinesAsync(id)).ToDictionary(x => x.Id);
            for (var n = 0; n < input.Lines.Count; n++)
            {
                var x = input.Lines[n];
                if (x.CountedQuantity is < 0) throw ValidationException.For($"lines[{n}].countedQuantity", "Số lượng thực tế không được âm.");
                if (x.LineId is { } lid)
                {
                    if (!existing.ContainsKey(lid)) throw ValidationException.For($"lines[{n}].lineId", "Dòng không thuộc phiên kiểm kê.");
                    await repo.SetCountedAsync(id, lid, x.CountedQuantity, me.UserId);
                }
                else
                {
                    // a material found in the warehouse but without a balance row (system quantity 0)
                    var m = x.MaterialId is { } mid ? await repo.MaterialAsync(me.TenantId, mid) : null;
                    if (m is null) throw ValidationException.For($"lines[{n}].materialId", "Chọn vật tư.");
                    if (x.LotId is { } lot && await repo.LotMaterialAsync(me.TenantId, lot) != m.Id) throw ValidationException.For($"lines[{n}].lotId", "Lô không thuộc vật tư.");
                    if (existing.Values.Any(e => e.MaterialId == m.Id && e.LotId == x.LotId)) throw ValidationException.For($"lines[{n}].materialId", "Vật tư đã có trong phiên kiểm kê.");
                    await repo.InsertCountLineAsync(me.TenantId, id, m.Id, x.LotId, await repo.AvailableAsync(c.WarehouseId, m.Id, x.LotId), x.CountedQuantity, me.UserId);
                }
            }
            await audit.WriteAsync("COUNT", "inv.StockCount", id, null, input);
        });
        return (await repo.CountAsync(me.TenantId, id))!;
    }

    /// <summary>Completes the count; differences (counted − system) are posted as one ADJUSTMENT document at the average cost.</summary>
    public async Task<StockCountDetail> CompleteCountAsync(long id)
    {
        var c = await CountAccessAsync(id, Permissions.Inventory.CountManage);
        if (c.Status != StockCountStatus.Counting) throw new BusinessRuleException("INVALID_STATUS", "Phiên kiểm kê đã kết thúc.");
        await db.InTransactionAsync(async () =>
        {
            var w = (await repo.WarehouseAsync(me.TenantId, me.CompanyId, c.WarehouseId, forUpdate: true))!;
            if (!await repo.SetCountStatusAsync(id, StockCountStatus.Counting, StockCountStatus.Completed, me.UserId))
                throw new ConflictException("Phiên kiểm kê vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
            var diffs = (await repo.CountLinesAsync(id)).Where(l => l.CountedQuantity is { } q && q != l.SystemQuantity).ToList();
            if (diffs.Count > 0)
            {
                if (await admin.IsDateInClosedPeriodAsync(me.TenantId, me.CompanyId, c.CountDate))
                    throw new BusinessRuleException("PERIOD_CLOSED", $"Ngày {c.CountDate:dd/MM/yyyy} thuộc kỳ kế toán đã khóa sổ.");
                var no = await numbering.NextAsync("STOCK_ADJUSTMENT", StockDocType.Prefix(StockDocType.Adjustment));
                var docId = await repo.InsertDocAsync(me.TenantId, me.CompanyId, no, StockDocType.Adjustment, w.Id, null, w.ProjectId, null, null, null, id,
                    c.CountDate, $"Điều chỉnh theo kiểm kê {c.CountNo}", me.UserId);
                var lines = new List<CleanStockLine>();
                foreach (var l in diffs)
                {
                    var m = (await repo.MaterialAsync(me.TenantId, l.MaterialId))!;
                    lines.Add(new CleanStockLine(m.Id, m.BaseUomId, l.CountedQuantity!.Value - l.SystemQuantity, 0, l.LotId, null, null, null, "NA", null));
                }
                await repo.ReplaceLinesAsync(me.TenantId, docId, lines, me.UserId);
                await PostLinesAsync((await repo.DocHeadAsync(me.TenantId, me.CompanyId, docId, forUpdate: true))!);
                await repo.SetCountStatusAsync(id, StockCountStatus.Completed, StockCountStatus.Adjusted, me.UserId);
            }
            await audit.WriteAsync("COMPLETE", "inv.StockCount", id, new { c.Status }, new { diffs = diffs.Count });
        });
        return (await repo.CountAsync(me.TenantId, id))!;
    }

    private async Task<CountHead> CountAccessAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var c = await repo.CountHeadAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Phiên kiểm kê", id);
        var w = (await repo.WarehouseAsync(me.TenantId, me.CompanyId, c.WarehouseId))!;
        if (w.ProjectId is { } wp) await authz.EnsureProjectAccessAsync(wp, permission);
        return c;
    }

    // ---- reports ----------------------------------------------------------------------------------------------------------

    public async Task<PagedResult<BalanceItem>> BalancesAsync(BalanceQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Inventory.StockView);
        var scope = await authz.GetProjectScopeAsync(Permissions.Inventory.StockView);
        return await repo.BalancesAsync(me.TenantId, me.CompanyId, q, scope, me.UserId);
    }

    public async Task<StockCard> StockCardAsync(long warehouseId, long materialId, DateOnly? from, DateOnly? to)
    {
        await WarehouseAccessAsync(warehouseId, Permissions.Inventory.StockView);
        var (f, t) = Range(from, to);
        _ = await repo.MaterialAsync(me.TenantId, materialId) ?? throw new NotFoundException("Vật tư", materialId);
        return await repo.StockCardAsync(me.TenantId, warehouseId, materialId, f, t);
    }

    public async Task<IReadOnlyList<MovementSummaryRow>> MovementSummaryAsync(long warehouseId, DateOnly? from, DateOnly? to)
    {
        await WarehouseAccessAsync(warehouseId, Permissions.Inventory.StockView);
        var (f, t) = Range(from, to);
        return await repo.MovementSummaryAsync(me.TenantId, warehouseId, f, t);
    }

    public async Task<StockReconciliation> ReconcileAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Inventory.StockView);
        return await repo.ReconcileAsync(me.TenantId, me.CompanyId);
    }

    private (DateOnly, DateOnly) Range(DateOnly? from, DateOnly? to)
    {
        var t = to ?? clock.Today;
        var f = from ?? new DateOnly(t.Year, t.Month, 1);
        if (f > t) throw ValidationException.For("from", "Từ ngày phải trước đến ngày.");
        if (t.DayNumber - f.DayNumber > 3660) throw ValidationException.For("from", "Khoảng thời gian tối đa 10 năm.");
        return (f, t);
    }
}

