using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Purchasing;
using Conbase.Application.Rfqs;
using Conbase.Application.Workflow;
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

/// <summary>V071: units of serial-managed materials. Status IN_STOCK / ISSUED / RETURNED / DAMAGED.</summary>
public sealed class SerialQuery : ListQuery
{
    public long? SerialId { get; set; }
    public long? MaterialId { get; set; }
    public long? WarehouseId { get; set; }
}
public sealed record SerialItem(long Id, long MaterialId, string MaterialCode, string MaterialName, string SerialNo, string Status, long? WarehouseId,
    string? WarehouseCode, long? ProjectId, string? ProjectCode, long? LastDocumentId, string? LastDocNo, DateTime CreatedAt);
public sealed record SerialMove(long DocumentId, string DocNo, string DocType, DateOnly DocDate, string Status, string? WarehouseCode, string? ProjectCode);
public sealed record SerialRow(long Id, string SerialNo, string Status, long? WarehouseId, long? ProjectId);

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
    string? CounterWarehouseName, long? ProjectId, string? ProjectCode, string? PoNo, string? PartnerName, int Lines, decimal TotalAmount, string Status,
    /// <summary>V098: signed sum of the line values (an ADJUSTMENT nets its increases and decreases; TotalAmount keeps the gross Σ|value|).</summary>
    decimal NetAmount = 0);
public sealed record StockLineDto(long Id, int LineNo, long MaterialId, string MaterialCode, string MaterialName, string UomCode, decimal Quantity,
    decimal UnitCost, decimal Amount, long? LotId, string? LotNo, DateOnly? LotExpiryDate, long? PoLineId, long? BoqItemId, string? BoqItemNo,
    long? CostCodeId, string? CostCode, string QcStatus, string? Note, string? EntryUomCode = null, decimal? EntryQuantity = null,
    decimal? ConversionFactor = null, [property: System.Text.Json.Serialization.JsonIgnore] string? SerialText = null,
    /// <summary>W2: findings of the completed incoming inspection of a CONDITIONAL (the condition) or FAILED (the reason) receipt line.</summary>
    string? QcFindings = null,
    /// <summary>W2-04: the stock-issue request line this issue line delivers.</summary>
    long? PrLineId = null)
{
    /// <summary>V071: the serial numbers of the line (serial-managed materials).</summary>
    public IReadOnlyList<string>? SerialNos { get; init; } = StockSerials.Split(SerialText);
}
public sealed record StockDocDetail(long Id, string DocNo, string DocType, DateOnly DocDate, long WarehouseId, string WarehouseCode, string WarehouseName,
    long? WarehouseProjectId, long? CounterWarehouseId, string? CounterWarehouseName, long? TransferPairId, string? TransferPairNo, long? ProjectId,
    string? ProjectCode, string? ProjectName, long? PoId, string? PoNo, long? PartnerId, string? PartnerName, long? WbsItemId, string? WbsCode,
    long? StockCountId, string? CountNo, string? Reason, DateTime? PostedAt, string? PostedByName, string Status, string RowVersion, DateTime CreatedAt,
    string? CreatedByName, decimal TotalAmount, IReadOnlyList<StockLineDto> Lines)
{
    /// <summary>V098: value of the lines that increase / decrease stock (an ADJUSTMENT has both) and their signed net. TotalAmount stays Σ|value|.</summary>
    public decimal IncreaseAmount { get; init; }
    public decimal DecreaseAmount { get; init; }
    public decimal NetAmount { get; init; }
    /// <summary>W2-04: the stock-issue request the document issues against.</summary>
    public long? PurchaseRequestId { get; init; }
    public string? PrNo { get; init; }
}
public sealed record StockLineInput(long MaterialId, decimal Quantity, decimal? UnitCost, long? LotId, string? LotNo, DateOnly? LotExpiryDate,
    long? PoLineId, long? BoqItemId, long? CostCodeId, string? Note, IReadOnlyList<string>? SerialNos = null, long? PrLineId = null);
/// <summary>PurchaseRequestId (W2-04): an issue against an approved stock-issue request – every line names a request line (PrLineId).</summary>
public sealed record StockDocInput(string DocType, long WarehouseId, long? CounterWarehouseId, long? ProjectId, long? PoId, long? WbsItemId,
    DateOnly? DocDate, string? Reason, IReadOnlyList<StockLineInput> Lines, string? RowVersion = null, long? PurchaseRequestId = null);
/// <summary>W2-04: draft issue from a stock-issue request. Lines omitted = everything still to issue (base unit).</summary>
public sealed record IssueFromRequestLineInput(long PrLineId, decimal Quantity, long? LotId = null, IReadOnlyList<string>? SerialNos = null, string? Note = null);
public sealed record IssueFromRequestInput(DateOnly? DocDate, string? Reason = null, IReadOnlyList<IssueFromRequestLineInput>? Lines = null);
/// <summary>DeliveryId: receive one scheduled delivery of the order (its planned quantities); without it, everything still open.</summary>
public sealed record ReceiptFromPoInput(long WarehouseId, DateOnly? DocDate, long? DeliveryId = null);

public sealed record StockCountListItem(long Id, string CountNo, long WarehouseId, string WarehouseName, DateOnly CountDate, int Lines, int DiffLines,
    long? AdjustmentId, string? AdjustmentNo, string Status);
public sealed record StockCountLineDto(long Id, long MaterialId, string MaterialCode, string MaterialName, string UomCode, long? LotId, string? LotNo,
    decimal SystemQuantity, decimal? CountedQuantity, decimal DiffQuantity, decimal AvgUnitCost);
public sealed record StockCountDetail(long Id, string CountNo, long WarehouseId, string WarehouseCode, string WarehouseName, long? WarehouseProjectId,
    DateOnly CountDate, string? Note, long? AdjustmentId, string? AdjustmentNo, string Status, DateTime CreatedAt, IReadOnlyList<StockCountLineDto> Lines)
{
    /// <summary>V098: who started the count (the submitter of its approval cannot approve it) and the STOCK_COUNT approval request.</summary>
    public long? CreatedBy { get; init; }
    public long? WorkflowInstanceId { get; init; }
}
public sealed record StockCountInput(long WarehouseId, DateOnly? CountDate, string? Note);
public sealed record CountedLineInput(long? LineId, long? MaterialId, long? LotId, decimal? CountedQuantity);
public sealed record CountedInput(IReadOnlyList<CountedLineInput> Lines);

public sealed record BalanceItem(long WarehouseId, string WarehouseCode, string WarehouseName, long MaterialId, string MaterialCode, string MaterialName,
    string UomCode, long? LotId, string? LotNo, DateOnly? LotExpiryDate, decimal Quantity, decimal AvgUnitCost, decimal TotalValue, decimal? MinQuantity,
    bool BelowMin, DateTime? LastMovementAt,
    /// <summary>V105: part of the quantity held because its incoming inspection FAILED (Q3) – not issuable, only quarantined / returned / written off.</summary>
    decimal QcHoldQuantity = 0,
    /// <summary>W2-04: quantity of the material (all lots) reserved at the warehouse for approved stock-issue requests.</summary>
    decimal ReservedQuantity = 0);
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
public sealed record MaterialRef(long Id, string MaterialCode, string MaterialName, long BaseUomId, string Status, bool TrackSerial = false);
public sealed record StockDocHead(long Id, long TenantId, long CompanyId, string DocNo, string DocType, long WarehouseId, long? CounterWarehouseId,
    long? ProjectId, long? PoId, long? PartnerId, long? WbsItemId, long? StockCountId, DateOnly DocDate, string? Reason, string Status,
    long? PurchaseRequestId = null);
/// <summary>Quantity is in the material's base unit; EntryQuantity / EntryUomId: the order's unit the line was entered in (V070), null = base unit.</summary>
public sealed record StockLineRow(long Id, int LineNo, long MaterialId, long? LotId, long UomId, decimal Quantity, decimal UnitCost, long? PoLineId,
    long? BoqItemId, long? CostCodeId, string? Note, long? EntryUomId = null, decimal? EntryQuantity = null, decimal? ConversionFactor = null,
    string? SerialText = null, long? PrLineId = null);
public sealed record CleanStockLine(long MaterialId, long UomId, decimal Quantity, decimal UnitCost, long? LotId, long? PoLineId, long? BoqItemId,
    long? CostCodeId, string QcStatus, string? Note, long? EntryUomId = null, decimal? EntryQuantity = null, decimal? ConversionFactor = null,
    IReadOnlyList<string>? SerialNos = null, long? PrLineId = null);

/// <summary>Serial numbers travel as one text column (newline-separated) between the database and the line rows.</summary>
public static class StockSerials
{
    public const string InStock = "IN_STOCK", Issued = "ISSUED", Returned = "RETURNED", Damaged = "DAMAGED";
    public static readonly string[] All = [InStock, Issued, Returned, Damaged];
    public static IReadOnlyList<string>? Split(string? text) => string.IsNullOrEmpty(text) ? null : text.Split('\n');
}
/// <summary>FxCurrencyId / FxCurrencyCode: the order's currency when it is not the company's base currency (its prices are converted to VND on receipt).</summary>
public sealed record PoRef(long Id, string PoNo, long ProjectId, long SupplierPartnerId, string Status, long? FxCurrencyId = null, string? FxCurrencyCode = null);
/// <summary><c>DirectQuantity</c> (V119, BAD-021): quantity the site confirmed as delivered straight to site – never received into a warehouse.</summary>
public sealed record PoLineRef(long Id, int LineNo, long MaterialId, long UomId, decimal Quantity, decimal UnitPrice, decimal ReceivedQuantity,
    decimal ReturnedQuantity, long? BoqItemId, long? CostCodeId, string? Description, decimal? BaseFactor = null, decimal DirectQuantity = 0)
{
    /// <summary>Still to deliver: ordered − received net of returns − confirmed drop-ship.</summary>
    public decimal Open => Quantity - (ReceivedQuantity - ReturnedQuantity) - DirectQuantity;
}
/// <summary>V119 (BAD-022): a stock balance holding the material of an order line in a warehouse that received the line.</summary>
public sealed record RevaluationBalance(long Id, long WarehouseId, long MaterialId, long? LotId, decimal Quantity, decimal TotalValue, decimal QcHoldQuantity,
    long BaseUomId);
public sealed record BalanceRow(long Id, decimal Quantity, decimal AvgUnitCost, decimal TotalValue, decimal QcHoldQuantity = 0);
/// <summary>W2-04: a material at a warehouse, all lots: on hand, held for failed QC, reserved for stock-issue requests. Free = what anyone may take.</summary>
public sealed record MaterialStock(decimal Quantity, decimal QcHoldQuantity, decimal ReservedQuantity)
{
    public decimal Free => Quantity - QcHoldQuantity - ReservedQuantity;
}
/// <summary>Q6: net quantity and value of a material issued to a project (issues − returns from site, posted).</summary>
public sealed record IssuedCost(decimal Quantity, decimal Value);

/// <summary>
/// QC status of a stock document line. Receipts start PENDING; an incoming-material inspection sets PASSED, CONDITIONAL (issuable, the condition is
/// the inspection's findings) or FAILED. FAILED quantities are held in the receiving balance (<c>inv.StockBalance.QcHoldQuantity</c>, V105).
/// </summary>
public static class StockQc
{
    public const string NotApplicable = "NA", Pending = "PENDING", Passed = "PASSED", Conditional = "CONDITIONAL", Failed = "FAILED";
}
public sealed record StockMovement(long TenantId, long CompanyId, long WarehouseId, long MaterialId, long? LotId, long DocumentLineId, long? ProjectId,
    DateOnly MovementDate, decimal QtyIn, decimal QtyOut, decimal UnitCost, decimal ValueIn, decimal ValueOut, decimal BalanceQty);
public sealed record CountHead(long Id, string CountNo, long WarehouseId, DateOnly CountDate, string Status, long? CreatedBy = null, long? WorkflowInstanceId = null);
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
        long? poId, long? partnerId, long? wbsItemId, long? stockCountId, DateOnly docDate, string? reason, long userId, long? purchaseRequestId = null);
    Task<bool> UpdateDocAsync(long id, long? counterWarehouseId, long? projectId, long? wbsItemId, DateOnly docDate, string? reason, byte[] rowVersion, long userId);
    Task ReplaceLinesAsync(long tenantId, long docId, IReadOnlyList<CleanStockLine> lines, long userId);
    Task<IReadOnlyList<StockLineRow>> DocLinesAsync(long docId);
    // serials (V071)
    Task<IReadOnlyList<SerialRow>> SerialsAsync(long tenantId, long materialId, IReadOnlyList<string> serialNos);
    Task<int> InStockSerialCountAsync(long warehouseId, long materialId);
    /// <summary>Guarded move: only a unit in <paramref name="fromStatus"/> (and at the warehouse / project given) moves; null when none did.</summary>
    Task<long?> MoveSerialAsync(long tenantId, long materialId, string serialNo, string fromStatus, long? fromWarehouseId, long? fromProjectId,
        string toStatus, long? toWarehouseId, long? toProjectId, long docId, long userId);
    /// <summary>A new unit, or one returned to the supplier earlier, comes into the warehouse; null when the serial is elsewhere.</summary>
    Task<long?> ReceiveSerialAsync(long tenantId, long materialId, string serialNo, long warehouseId, long docId, long userId);
    Task LinkLineSerialAsync(long lineId, string serialNo, long serialId);
    Task<PagedResult<SerialItem>> ListSerialsAsync(long tenantId, long companyId, SerialQuery q, ProjectScope scope, long userId);
    Task<IReadOnlyList<SerialMove>> SerialHistoryAsync(long tenantId, long serialId);
    Task SetLineCostAsync(long lineId, decimal unitCost);
    Task<bool> SetDocStatusAsync(long id, string from, string to, long userId, bool posted = false);
    Task SetTransferPairAsync(long outId, long inId);
    // purchase orders
    Task<PoRef?> PoAsync(long tenantId, long companyId, long poId, bool forUpdate = false);
    Task<IReadOnlyList<PoLineRef>> PoLinesAsync(long poId, bool forUpdate = false);
    Task<bool> AddPoReceivedAsync(long poLineId, decimal quantity, long userId);
    /// <summary>V119 (BAD-022): balances (quantity &gt; 0) of the material of the order line in the warehouses that received it.</summary>
    Task<IReadOnlyList<RevaluationBalance>> RevaluationBalancesAsync(long poLineId);
    Task<bool> AddPoReturnedAsync(long poLineId, decimal quantity, long userId);
    Task SetPoStatusAsync(long poId, string status, long userId);
    // stock
    Task<BalanceRow?> LockBalanceAsync(long warehouseId, long materialId, long? lotId);
    Task<decimal> AvailableAsync(long warehouseId, long materialId, long? lotId);
    /// <summary>V105: quantity held because its incoming inspection FAILED.</summary>
    Task<decimal> QcHoldAsync(long warehouseId, long materialId, long? lotId);
    Task SaveBalanceAsync(long tenantId, long? balanceId, long warehouseId, long materialId, long? lotId, decimal quantity, decimal avgUnitCost,
        decimal totalValue, long userId, decimal qcHold = 0);
    /// <summary>Q6: what the project was issued of the material (net of returns), optionally for one WBS item.</summary>
    Task<IssuedCost> ProjectIssuedAsync(long tenantId, long projectId, long materialId, long? wbsItemId);
    Task InsertMovementAsync(StockMovement m);
    // W2-04: reservations for stock-issue requests (kept on the lot-less balance row of the warehouse / material)
    Task<MaterialStock> MaterialStockAsync(long warehouseId, long materialId);
    Task AddReservedAsync(long tenantId, long warehouseId, long materialId, decimal delta, long userId);
    Task<decimal> WarehouseReservedAsync(long warehouseId);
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
    Task SetCountWorkflowAsync(long id, long instanceId, long userId);
    /// <summary>M-21: a count of the warehouse is being counted (the whole warehouse is frozen).</summary>
    Task<bool> CountingAsync(long warehouseId);
    /// <summary>M-21: the material / lot has a difference in a count of the warehouse waiting for approval (frozen until it is decided).</summary>
    Task<bool> CountFrozenAsync(long warehouseId, long materialId, long? lotId);
    /// <summary>M-21: a reopened count follows the postings made while it waited: book and counted quantities move by the same delta.</summary>
    Task RefreshCountLinesAsync(long countId, long warehouseId, long userId);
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
    Accounting.IExchangeRates rates, Materials.UomConverter converter, IPurchaseRequestRepository requests, INotificationService notifications)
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
            if (await repo.WarehouseReservedAsync(id) > 0)
                throw new BusinessRuleException("WAREHOUSE_RESERVED", "Kho còn tồn giữ chỗ cho đề nghị cấp vật tư – đóng hoặc hủy các đề nghị đó trước.");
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
                v.PartnerId, v.WbsItemId, null, v.DocDate, v.Reason, me.UserId, v.PurchaseRequestId);
            await repo.ReplaceLinesAsync(me.TenantId, newId, v.Lines, me.UserId);
            await audit.WriteAsync("CREATE", "inv.StockDocument", newId, null, new { no, input.DocType, v });
            return newId;
        });
        return (await repo.DocAsync(me.TenantId, id))!;
    }

    /// <summary>
    /// W2-04: draft issue against an approved stock-issue request – from its supply warehouse, to its project and WBS item, each line naming its request
    /// line (BOQ item and cost code inherited). Without lines: everything still to issue.
    /// </summary>
    public async Task<StockDocDetail> CreateIssueFromRequestAsync(long prId, IssueFromRequestInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Inventory.StockPost);
        var pr = await requests.GetHeadAsync(me.TenantId, me.CompanyId, prId) ?? throw new NotFoundException("Đề nghị cấp vật tư", prId);
        await authz.EnsureProjectAccessAsync(pr.ProjectId, Permissions.Inventory.StockPost);
        if (!pr.IsStockIssue) throw new BusinessRuleException("PR_NOT_STOCK_ISSUE", $"{pr.PrNo} là đề nghị mua – không xuất kho theo đề nghị này.");
        if (pr.Status != PrStatus.Approved) throw new BusinessRuleException("PR_NOT_APPROVED", $"Đề nghị {pr.PrNo} chưa được duyệt hoặc đã đóng.");
        var prLines = (await requests.IssueLinesAsync(prId)).ToDictionary(l => l.Id);
        var given = input.Lines ?? [];
        for (var n = 0; n < given.Count; n++)
            if (!prLines.ContainsKey(given[n].PrLineId)) throw ValidationException.For($"lines[{n}].prLineId", $"Dòng phải thuộc đề nghị {pr.PrNo}.");
        var picked = given.Count > 0
            ? given.Select(g => new StockLineInput(prLines[g.PrLineId].MaterialId, g.Quantity, null, g.LotId, null, null, null, null, null,
                g.Note, g.SerialNos, g.PrLineId)).ToList()
            : prLines.Values.Where(l => l.Remaining > 0).OrderBy(l => l.LineNo)
                .Select(l => new StockLineInput(l.MaterialId, l.Remaining, null, null, null, null, null, null, null, null, null, l.Id)).ToList();
        if (picked.Count == 0) throw new BusinessRuleException("PR_FULLY_ISSUED", $"Đề nghị {pr.PrNo} đã được cấp đủ.");
        return await CreateDocAsync(new StockDocInput(StockDocType.Issue, pr.SupplyWarehouseId!.Value, null, pr.ProjectId, null, pr.WbsItemId, input.DocDate,
            input.Reason ?? $"Xuất kho theo đề nghị cấp vật tư {pr.PrNo}", picked, null, prId));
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
        var lines = poLines.Select(l => (Line: l, l.Open)) // V119: confirmed drop-ship is not offered again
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
        if (input.DocType != head.DocType || input.WarehouseId != head.WarehouseId || input.PoId != head.PoId || input.PurchaseRequestId != head.PurchaseRequestId)
            throw ValidationException.For("docType", "Không đổi loại chứng từ, kho, đơn mua hàng hoặc đề nghị cấp vật tư của chứng từ.");
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            var v = await ValidateDocAsync(input, head);
            if (!await repo.UpdateDocAsync(id, v.CounterWarehouseId, v.ProjectId, v.WbsItemId, v.DocDate, v.Reason, rv, me.UserId))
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
            // CX-02: the warehouse is locked before re-validating, so stock-dependent checks (serial-free units) see what the posting will change.
            // BUG-05: a transfer posts into its destination too – both warehouses are locked up front in Id order, so A→B and B→A posted together
            // queue on the same first lock instead of each holding one warehouse and waiting for the other (SQL deadlock).
            foreach (var whId in new[] { locked.WarehouseId, locked.CounterWarehouseId ?? locked.WarehouseId }.Distinct().Order())
                await repo.WarehouseAsync(me.TenantId, me.CompanyId, whId, forUpdate: true);
            // re-validate against the current state (warehouse open, project open, PO quantities)
            var dbLines = await repo.DocLinesAsync(id);
            var valid = await ValidateDocAsync(ToInput(locked, dbLines), locked, posting: true);
            // A receipt on a foreign-currency order takes the rate known now (the draft may have been saved before the rate was entered).
            if (locked.DocType == StockDocType.Receipt && locked.PoId is not null)
                for (var n = 0; n < dbLines.Count && n < valid.Lines.Count; n++)
                    if (dbLines[n].UnitCost != valid.Lines[n].UnitCost) await repo.SetLineCostAsync(dbLines[n].Id, valid.Lines[n].UnitCost);
            var moved = await PostLinesAsync(locked);
            if (locked.DocType == StockDocType.TransferOut) await PostTransferInAsync(locked, moved);
            if (locked.DocType == StockDocType.Receipt && await deliveries.CompleteByReceiptAsync(id, locked.DocDate, me.UserId) is { } deliveryId)
                await audit.WriteAsync("DELIVERED", "pur.Delivery", deliveryId, null, new { Status = Purchasing.DeliveryStatus.Delivered, ActualDate = locked.DocDate, StockDocumentId = id });
            if (locked.DocType == StockDocType.Receipt && locked.PoId is { } receivedPo) await deliveries.CloseFulfilledAsync(receivedPo, me.UserId);
            await audit.WriteAsync("POST", "inv.StockDocument", id, new { locked.Status }, new { Status = StockDocStatus.Posted });
        });
        return (await repo.DocAsync(me.TenantId, id))!;
    }

    /// <summary>Returns the value moved by each line (in line order). <paramref name="valuesIn"/>: exact values entering (transfer-in = what left the source).</summary>
    private async Task<IReadOnlyList<decimal>> PostLinesAsync(StockDocHead d, IReadOnlyList<decimal>? valuesIn = null)
    {
        var w = (await repo.WarehouseAsync(me.TenantId, me.CompanyId, d.WarehouseId, forUpdate: true))!;
        // M-21: counting freezes the whole warehouse; a count waiting for approval freezes only the materials / lots with differences (checked per line)
        if (w.IsCounting && await repo.CountingAsync(w.Id))
            throw new BusinessRuleException("WAREHOUSE_COUNTING", $"Kho {w.WarehouseCode} đang kiểm kê – tạm dừng nhập xuất.");
        if (w.Status != "ACTIVE") throw new BusinessRuleException("WAREHOUSE_CLOSED", $"Kho {w.WarehouseCode} đã đóng.");
        var lines = await repo.DocLinesAsync(d.Id);
        // Q3: what a line leaving the warehouse does with stock held for a failed inspection
        var toQuarantine = d.DocType == StockDocType.TransferOut && d.CounterWarehouseId is { } cwId
                           && (await repo.WarehouseAsync(me.TenantId, me.CompanyId, cwId))?.WarehouseType == WarehouseType.Quarantine;
        var holdBlocks = d.DocType == StockDocType.Issue || d.DocType == StockDocType.TransferOut && !toQuarantine;
        var holdLeaves = d.DocType is StockDocType.ReturnToSupplier or StockDocType.Damage || toQuarantine;
        var postings = new List<LedgerPosting>();
        if (d.PoId is { } poId) await repo.PoLinesAsync(poId, forUpdate: true); // serialise concurrent receipts of one order
        // W2-04: an issue against a stock-issue request locks the request after the warehouse (the order of approval / cancel / close) and re-reads it
        PrHeadRow? pr = null;
        Dictionary<long, PrIssueLineRow> prLines = [];
        if (d.PurchaseRequestId is { } prId)
        {
            pr = await requests.GetHeadAsync(me.TenantId, me.CompanyId, prId, forUpdate: true);
            if (pr is null || !pr.IsStockIssue || pr.Status != PrStatus.Approved)
                throw new BusinessRuleException("PR_NOT_APPROVED", $"Đề nghị cấp vật tư {pr?.PrNo} không còn ở trạng thái đã duyệt – không xuất theo đề nghị này.");
            prLines = (await requests.IssueLinesAsync(prId, forUpdate: true)).ToDictionary(l => l.Id);
        }
        // W2-04: stock reserved for approved stock-issue requests is not issued nor transferred to anyone else (a transfer to quarantine moves held units)
        var reservationBlocks = d.DocType == StockDocType.Issue || d.DocType == StockDocType.TransferOut && !toQuarantine;
        var moved = new List<decimal>(lines.Count);
        foreach (var l in lines)
        {
            var inbound = StockDocType.Inbound.Contains(d.DocType) || d.DocType == StockDocType.Adjustment && l.Quantity > 0;
            var qty = Math.Abs(l.Quantity);
            if (w.IsCounting && await repo.CountFrozenAsync(d.WarehouseId, l.MaterialId, l.LotId))
            {
                var fm = (await repo.MaterialAsync(me.TenantId, l.MaterialId))!;
                throw new BusinessRuleException("WAREHOUSE_COUNTING", $"Dòng {l.LineNo}: {fm.MaterialCode} có chênh lệch kiểm kê đang chờ duyệt ở kho {w.WarehouseCode} – tạm dừng nhập xuất vật tư này.");
            }
            var bal = await repo.LockBalanceAsync(d.WarehouseId, l.MaterialId, l.LotId);
            decimal onHand = bal?.Quantity ?? 0, total = bal?.TotalValue ?? 0, avg = bal?.AvgUnitCost ?? 0, hold = bal?.QcHoldQuantity ?? 0;
            decimal valueIn = 0, valueOut = 0, unitCost;
            if (inbound)
            {
                IssuedCost? issued = null;
                if (d.DocType == StockDocType.ReturnFromSite && d.ProjectId is { } rp)
                {
                    // Q6: the project is credited at what it was charged – the weighted net cost of its issues of the material (of the WBS item when the
                    // return names one and that item was issued the material); the typed price / current average only when nothing was issued
                    if (d.WbsItemId is { } wbs) issued = await repo.ProjectIssuedAsync(me.TenantId, rp, l.MaterialId, wbs);
                    if (issued is not { Quantity: > 0, Value: > 0 }) issued = await repo.ProjectIssuedAsync(me.TenantId, rp, l.MaterialId, null);
                    if (issued is not { Quantity: > 0, Value: > 0 }) issued = null;
                }
                unitCost = d.DocType switch
                {
                    StockDocType.Receipt or StockDocType.TransferIn => l.UnitCost,
                    StockDocType.ReturnFromSite when issued is not null => Math.Round(issued.Value / issued.Quantity, 4),
                    StockDocType.ReturnFromSite => l.UnitCost > 0 ? l.UnitCost : avg,
                    _ => avg, // positive count adjustment at the current average
                };
                // a transfer-in takes exactly the value that left the source: qty × rounded average would leave a residue (transfers post no entry);
                // a return of everything still issued takes back exactly the value charged
                valueIn = valuesIn is { } vi && moved.Count < vi.Count ? vi[moved.Count]
                    : issued is not null && qty == issued.Quantity ? issued.Value
                    : Math.Round(qty * unitCost, 4);
                onHand += qty; total += valueIn;
                avg = onHand == 0 ? 0 : Math.Round(total / onHand, 4);
            }
            else
            {
                if (qty > onHand)
                    throw new BusinessRuleException("INSUFFICIENT_STOCK", $"Dòng {l.LineNo}: tồn kho {onHand:0.###} không đủ để xuất {qty:0.###}.");
                if (holdBlocks && qty > onHand - hold)
                    throw new BusinessRuleException("QC_HOLD", $"Dòng {l.LineNo}: {hold:0.###} trong tồn {onHand:0.###} không đạt kiểm tra chất lượng – chỉ xuất được "
                        + $"{onHand - hold:0.###}. Hàng không đạt chỉ chuyển sang kho cách ly, trả nhà cung cấp hoặc lập phiếu hủy.");
                if (reservationBlocks)
                {
                    // available = on hand − QC hold − reserved for others (all lots of the material); a line of the request itself may use its own reservation
                    var own = l.PrLineId is { } opl && prLines.TryGetValue(opl, out var ownLine) ? ownLine.StockReservedQuantity : 0;
                    var ms = await repo.MaterialStockAsync(d.WarehouseId, l.MaterialId);
                    if (ms.ReservedQuantity > own && qty > ms.Free + own)
                        throw new BusinessRuleException("STOCK_RESERVED", $"Dòng {l.LineNo}: {ms.ReservedQuantity - own:0.###} trong tồn {ms.Quantity:0.###} đang giữ chỗ cho đề nghị cấp vật tư"
                            + $"{(ms.QcHoldQuantity > 0 ? $", {ms.QcHoldQuantity:0.###} không đạt QC" : "")} – chỉ xuất được {Math.Max(0, ms.Free + own):0.###}.");
                }
                unitCost = avg;
                valueOut = qty == onHand ? total : Math.Round(qty * avg, 4); // last unit takes the remaining value – no residue
                onHand -= qty; total -= valueOut;
                if (onHand == 0) { total = 0; }
                // the units leaving to quarantine / the supplier / write-off are the held ones first; any decrease never leaves more held than on hand
                if (holdLeaves) hold = Math.Max(0, hold - qty);
                hold = Math.Min(hold, onHand);
            }
            await repo.SaveBalanceAsync(me.TenantId, bal?.Id, d.WarehouseId, l.MaterialId, l.LotId, onHand, onHand == 0 ? avg : Math.Round(total / onHand, 4), total, me.UserId,
                hold);
            await repo.InsertMovementAsync(new StockMovement(me.TenantId, me.CompanyId, d.WarehouseId, l.MaterialId, l.LotId, l.Id, d.ProjectId, d.DocDate,
                inbound ? qty : 0, inbound ? 0 : qty, unitCost, valueIn, valueOut, onHand));
            moved.Add(inbound ? valueIn : valueOut);
            if (unitCost != l.UnitCost) await repo.SetLineCostAsync(l.Id, unitCost);
            if (l.PrLineId is { } issuedLine && prLines.TryGetValue(issuedLine, out var rl))
            {
                // W2-04: the request line is issued; its reservation shrinks by what left (never below zero) – guarded against issuing more than requested
                var release = Math.Min(qty, rl.StockReservedQuantity);
                if (!await requests.AddLineIssuedAsync(rl.Id, qty, release, me.UserId))
                    throw new BusinessRuleException("ISSUE_EXCEEDS_REQUEST", $"Dòng {l.LineNo}: xuất {qty:0.###} vượt số lượng còn lại {rl.Remaining:0.###} của dòng {rl.LineNo} đề nghị {pr!.PrNo}.");
                if (release > 0) await repo.AddReservedAsync(me.TenantId, d.WarehouseId, l.MaterialId, -release, me.UserId);
                prLines[rl.Id] = rl with { IssuedQuantity = rl.IssuedQuantity + qty, StockReservedQuantity = rl.StockReservedQuantity - release };
            }
            await ApplySerialsAsync(d, l);

            if (l.PoLineId is { } plId)
            {
                var poQty = Math.Abs(l.EntryQuantity ?? l.Quantity); // the order counts in its own unit
                if (d.DocType == StockDocType.Receipt && !await repo.AddPoReceivedAsync(plId, poQty, me.UserId))
                    throw new BusinessRuleException("QTY_EXCEEDS_PO", $"Dòng {l.LineNo}: số lượng nhập vượt số lượng còn lại của đơn mua hàng.");
                if (d.DocType == StockDocType.ReturnToSupplier && !await repo.AddPoReturnedAsync(plId, poQty, me.UserId))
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
        if (pr is not null && prLines.Values.All(x => x.IssuedQuantity >= x.Quantity))
        {
            // W2-04: everything requested was issued – the request closes (nothing can still be reserved for it)
            await requests.SetStatusAsync(pr.Id, PrStatus.Closed, me.UserId);
            await audit.WriteAsync("ISSUED_CLOSE", "pur.PurchaseRequest", pr.Id, new { pr.Status }, new { Status = PrStatus.Closed, StockDocumentId = d.Id });
        }
        if (!await repo.SetDocStatusAsync(d.Id, StockDocStatus.Draft, StockDocStatus.Posted, me.UserId, posted: true))
            throw new ConflictException("Chứng từ vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
        await ledger.PostAtAsync(me.TenantId, me.CompanyId, d.DocDate, postings);
        if (StockDocType.Inbound.Contains(d.DocType)) await NotifyShortfallsAsync(d, w);
        return moved;
    }

    /// <summary>
    /// BAD-023 (W2b-B): a partial reservation of an approved stock-issue request is NOT topped up when goods come in (no contest between requests for
    /// the new stock); instead the requester is told, once per document bringing the material into the supply warehouse, that the shortfall can now be
    /// issued while the stock is free.
    /// </summary>
    private async Task NotifyShortfallsAsync(StockDocHead d, WarehouseRow w)
    {
        foreach (var pr in (await requests.ShortfallsAsync(me.TenantId, d.WarehouseId, d.Id)).GroupBy(x => (x.PrId, x.PrNo, x.RequestedBy)))
        {
            var what = string.Join("; ", pr.Select(x => $"{x.MaterialCode} {x.MaterialName}: nhập {x.Received:0.###}, đề nghị còn thiếu chưa giữ chỗ {x.Shortfall:0.###}"));
            await notifications.NotifyOnceAsync(me.TenantId, [pr.Key.RequestedBy], $"PR_SHORTFALL:{pr.Key.PrId}:{d.Id}", "PURCHASE",
                $"Đề nghị cấp vật tư {pr.Key.PrNo}: có hàng nhập vào kho cấp {w.WarehouseCode}",
                $"Phiếu {d.DocNo} đã ghi sổ – {what}. Giữ chỗ không tự bổ sung: lập phiếu xuất theo đề nghị khi cần (xuất được trong phạm vi tồn tự do lúc ghi sổ).",
                "pur.PurchaseRequest", pr.Key.PrId);
        }
    }

    /// <summary>A posted transfer-out creates and posts its transfer-in at the destination with the same lines at the cost that left the source.</summary>
    private async Task PostTransferInAsync(StockDocHead outDoc, IReadOnlyList<decimal> valuesOut)
    {
        var dest = outDoc.CounterWarehouseId!.Value;
        var lines = await repo.DocLinesAsync(outDoc.Id);
        var destWh = (await repo.WarehouseAsync(me.TenantId, me.CompanyId, dest))!;
        var no = await numbering.NextAsync("STOCK_TRANSFER", StockDocType.Prefix(StockDocType.TransferIn));
        var inId = await repo.InsertDocAsync(me.TenantId, me.CompanyId, no, StockDocType.TransferIn, dest, outDoc.WarehouseId, destWh.ProjectId, null, null, null,
            null, outDoc.DocDate, $"Nhận chuyển kho từ {outDoc.DocNo}", me.UserId);
        await repo.ReplaceLinesAsync(me.TenantId, inId, lines.Select(l => new CleanStockLine(l.MaterialId, l.UomId, l.Quantity, l.UnitCost, l.LotId, null,
            l.BoqItemId, l.CostCodeId, "NA", l.Note, SerialNos: StockSerials.Split(l.SerialText))).ToList(), me.UserId);
        await repo.SetTransferPairAsync(outDoc.Id, inId);
        var inHead = (await repo.DocHeadAsync(me.TenantId, me.CompanyId, inId, forUpdate: true))!;
        await PostLinesAsync(inHead, valuesOut);
        await audit.WriteAsync("POST", "inv.StockDocument", inId, null, new { Status = StockDocStatus.Posted, pairOf = outDoc.Id });
    }

    private async Task RefreshPoStatusAsync(long poId)
    {
        var po = (await repo.PoAsync(me.TenantId, me.CompanyId, poId))!;
        var lines = await repo.PoLinesAsync(poId);
        var full = lines.All(l => l.Open <= 0); // V119: confirmed drop-ship counts as delivered
        var any = lines.Any(l => l.ReceivedQuantity > 0 || l.DirectQuantity > 0);
        var status = full ? PoStatus.Received : any ? PoStatus.PartiallyReceived : po.Status;
        if (status != po.Status) await repo.SetPoStatusAsync(poId, status, me.UserId);
    }

    private sealed record ValidDoc(long? CounterWarehouseId, long? ProjectId, long? PoId, long? PartnerId, DateOnly DocDate, string? Reason,
        IReadOnlyList<CleanStockLine> Lines, long? WbsItemId = null, long? PurchaseRequestId = null);

    private static StockDocInput ToInput(StockDocHead h, IReadOnlyList<StockLineRow> lines) =>
        new(h.DocType, h.WarehouseId, h.CounterWarehouseId, h.ProjectId, h.PoId, h.WbsItemId, h.DocDate, h.Reason,
            lines.Select(l => new StockLineInput(l.MaterialId, l.EntryQuantity ?? l.Quantity, l.UnitCost, l.LotId, null, null, l.PoLineId, l.BoqItemId, l.CostCodeId, l.Note,
                StockSerials.Split(l.SerialText), l.PrLineId)).ToList(), null, h.PurchaseRequestId);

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
                if (w.WarehouseType == WarehouseType.Quarantine && cw.WarehouseType != WarehouseType.Quarantine)
                    throw new BusinessRuleException("QC_QUARANTINE", $"Kho {w.WarehouseCode} là kho cách ly: hàng không đạt chỉ trả nhà cung cấp, lập phiếu hủy hoặc chuyển sang kho cách ly khác.");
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
                if (i.DocType == StockDocType.Issue && w.WarehouseType == WarehouseType.Quarantine)
                    throw new BusinessRuleException("QC_QUARANTINE", $"Kho {w.WarehouseCode} là kho cách ly: không xuất vật tư cho dự án.");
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
        // W2-04: an issue against a stock-issue request goes out of the request's warehouse, to its project and WBS item
        var wbsItemId = i.WbsItemId;
        PrHeadRow? request = null;
        Dictionary<long, PrIssueLineRow> requestLines = [];
        if (i.PurchaseRequestId is { } rqId)
        {
            if (i.DocType != StockDocType.Issue) throw ValidationException.For("purchaseRequestId", "Chỉ phiếu xuất kho được lập theo đề nghị cấp vật tư.");
            request = await requests.GetHeadAsync(me.TenantId, me.CompanyId, rqId) ?? throw ValidationException.For("purchaseRequestId", "Đề nghị cấp vật tư không tồn tại.");
            if (!request.IsStockIssue) throw ValidationException.For("purchaseRequestId", $"{request.PrNo} là đề nghị mua, không phải đề nghị cấp vật tư từ kho.");
            if (request.Status != PrStatus.Approved)
                throw new BusinessRuleException("PR_NOT_APPROVED", $"Đề nghị cấp vật tư {request.PrNo} chưa được duyệt hoặc đã đóng.");
            if (request.SupplyWarehouseId != i.WarehouseId) throw ValidationException.For("warehouseId", $"Đề nghị {request.PrNo} được cấp từ kho khác.");
            if (projectId != request.ProjectId) throw ValidationException.For("projectId", $"Đề nghị {request.PrNo} thuộc dự án khác.");
            if (request.WbsItemId is { } rw)
            {
                if (wbsItemId is { } given && given != rw) throw ValidationException.For("wbsItemId", $"Phiếu xuất theo đề nghị {request.PrNo} nhận hạng mục WBS của đề nghị.");
                wbsItemId = rw;
            }
            requestLines = (await requests.IssueLinesAsync(rqId)).ToDictionary(l => l.Id);
        }
        if (wbsItemId is { } wbs && (projectId is null || !await repo.WbsItemOfProjectAsync(projectId.Value, wbs)))
            throw ValidationException.For("wbsItemId", "Hạng mục WBS phải thuộc dự án của chứng từ.");

        if (i.Lines is null || i.Lines.Count == 0) throw ValidationException.For("lines", "Chứng từ phải có ít nhất một dòng.");
        if (i.Lines.Count > 300) throw ValidationException.For("lines", "Tối đa 300 dòng.");
        var lines = new List<CleanStockLine>();
        var outNeeds = new Dictionary<(long, long?), decimal>();
        var docSerials = new HashSet<(long, string)>();
        var untracked = new Dictionary<long, decimal>(); // outbound units of serial-managed materials given without serials
        for (var n = 0; n < i.Lines.Count; n++)
        {
            var x = i.Lines[n];
            var f = $"lines[{n}]";
            var m = await repo.MaterialAsync(me.TenantId, x.MaterialId) ?? throw ValidationException.For($"{f}.materialId", "Vật tư không tồn tại.");
            if (x.Quantity <= 0 && !(generated && i.DocType == StockDocType.Adjustment && x.Quantity != 0))
                throw ValidationException.For($"{f}.quantity", "Số lượng phải > 0.");
            decimal cost = 0;
            decimal? factor = null;
            long? poLineId = null, boq = x.BoqItemId, costCode = x.CostCodeId, entryUom = null, prLineId = null;
            if (request is not null)
            {
                if (x.PrLineId is not { } rl || !requestLines.TryGetValue(rl, out var reqLine)) throw ValidationException.For($"{f}.prLineId", $"Dòng phải thuộc đề nghị {request.PrNo}.");
                if (reqLine.MaterialId != m.Id) throw ValidationException.For($"{f}.materialId", "Vật tư khác với dòng đề nghị.");
                if (x.BoqItemId is { } xb && xb != reqLine.BoqItemId) throw ValidationException.For($"{f}.boqItemId", "Dòng xuất theo đề nghị nhận hạng mục BOQ của dòng đề nghị.");
                prLineId = reqLine.Id; boq = reqLine.BoqItemId; costCode ??= reqLine.CostCodeId;
            }
            else if (x.PrLineId is not null) throw ValidationException.For($"{f}.prLineId", "Chứng từ không theo đề nghị cấp vật tư.");
            if (poId is not null)
            {
                if (x.PoLineId is not { } pl || !poLines.TryGetValue(pl, out var pol)) throw ValidationException.For($"{f}.poLineId", "Dòng phải thuộc đơn mua hàng.");
                if (pol.MaterialId != m.Id) throw ValidationException.For($"{f}.materialId", "Vật tư khác với dòng đơn mua hàng.");
                if (pol.UomId != m.BaseUomId)
                {
                    // the line is entered in the order's unit (what the supplier delivers); stock is kept in the base unit
                    factor = pol.BaseFactor ?? await converter.FactorAsync(me.TenantId, m.Id, pol.UomId, m.BaseUomId) ?? throw new BusinessRuleException("UOM_NO_CONVERSION",
                        $"Dòng đơn {pol.LineNo}: chưa khai báo quy đổi từ đơn vị của đơn hàng sang đơn vị cơ sở của vật tư {m.MaterialCode} – khai báo ở Danh mục vật tư → Quy đổi đơn vị.");
                    entryUom = pol.UomId;
                }
                var net = pol.ReceivedQuantity - pol.ReturnedQuantity;
                // BAD-021 (V119): what the site confirmed as delivered straight to site is already the project's cost – a receipt of it would count it twice
                if (i.DocType == StockDocType.Receipt && x.Quantity > pol.Open && x.Quantity <= pol.Quantity - net)
                    throw new BusinessRuleException("PO_LINE_DIRECT_DELIVERED", $"Dòng {n + 1}: {pol.DirectQuantity:0.###} của dòng đơn {pol.LineNo} đã được công trường "
                        + $"xác nhận nhận giao thẳng (đã ghi chi phí dự án) – chỉ còn nhập kho được {Math.Max(pol.Open, 0):0.###}.");
                if (i.DocType == StockDocType.Receipt && x.Quantity > pol.Open)
                    throw new BusinessRuleException("QTY_EXCEEDS_PO", $"Dòng {n + 1}: nhập {x.Quantity:0.###} vượt số lượng còn lại {Math.Max(pol.Open, 0):0.###} của đơn.");
                if (i.DocType == StockDocType.ReturnToSupplier && x.Quantity > net)
                    throw new BusinessRuleException("QTY_EXCEEDS_RECEIVED", $"Dòng {n + 1}: trả {x.Quantity:0.###} vượt số lượng đã nhận {net:0.###}.");
                poLineId = pol.Id; cost = !foreignPo ? pol.UnitPrice : fxRate is { } fr ? Math.Round(pol.UnitPrice * fr, 4, MidpointRounding.AwayFromZero) : 0; boq ??= pol.BoqItemId; costCode ??= pol.CostCodeId;
                if (factor is { } k) cost = Math.Round(cost / k, 4, MidpointRounding.AwayFromZero); // price per base unit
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

            var baseQty = factor is { } kq ? Math.Round(x.Quantity * kq, 6, MidpointRounding.AwayFromZero) : x.Quantity;
            if (baseQty == 0) throw ValidationException.For($"{f}.quantity", "Số lượng sau quy đổi về đơn vị cơ sở bằng 0.");
            var outbound = !StockDocType.Inbound.Contains(i.DocType) && !(i.DocType == StockDocType.Adjustment && x.Quantity > 0);
            var serials = await ValidateSerialsAsync(i, x, m, f, baseQty, outbound, generated, lotId, projectId, docSerials, untracked);
            if (outbound)
            {
                var key = (m.Id, lotId);
                outNeeds[key] = outNeeds.GetValueOrDefault(key) + Math.Abs(baseQty);
            }
            lines.Add(new CleanStockLine(m.Id, m.BaseUomId, baseQty, cost, lotId, poLineId, boq, costCode,
                i.DocType == StockDocType.Receipt ? "PENDING" : "NA", AdminService.Optional(x.Note, $"{f}.note", 500),
                entryUom, entryUom is null ? null : x.Quantity, factor, serials, prLineId));
        }
        // W2-04: never more than what is still to issue on a request line (re-checked under lock when posting)
        foreach (var g in lines.Where(l => l.PrLineId is not null).GroupBy(l => l.PrLineId!.Value))
        {
            var rl = requestLines[g.Key];
            if (g.Sum(l => l.Quantity) > rl.Remaining)
                throw new BusinessRuleException("ISSUE_EXCEEDS_REQUEST", $"Dòng {rl.LineNo} đề nghị {request!.PrNo}: xuất {g.Sum(l => l.Quantity):0.###} vượt số lượng còn lại {rl.Remaining:0.###}.");
        }
        // units given without serials must come from stock that has none (received before serials were recorded)
        foreach (var (mat, need) in untracked)
        {
            var free = await repo.AvailableAsync(i.WarehouseId, mat, null) - await repo.InStockSerialCountAsync(i.WarehouseId, mat);
            if (need > free)
            {
                var m = (await repo.MaterialAsync(me.TenantId, mat))!;
                throw new BusinessRuleException("SERIAL_REQUIRED", $"{m.MaterialCode} quản lý theo serial: kho chỉ còn {Math.Max(0, free):0.###} đơn vị chưa có serial – nhập số serial của các đơn vị xuất.");
            }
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
                // Q3: held (failed QC) units are not issued nor moved to an ordinary warehouse
                if (i.DocType is StockDocType.Issue or StockDocType.TransferOut && await repo.QcHoldAsync(i.WarehouseId, mat, lot) is > 0 and var held
                    && (i.DocType == StockDocType.Issue || (await repo.WarehouseAsync(me.TenantId, me.CompanyId, counter!.Value))?.WarehouseType != WarehouseType.Quarantine)
                    && need > have - held)
                {
                    var m = (await repo.MaterialAsync(me.TenantId, mat))!;
                    throw new BusinessRuleException("QC_HOLD", $"{m.MaterialCode}: {held:0.###} trong tồn {have:0.###} không đạt kiểm tra chất lượng – chỉ xuất được {have - held:0.###}. "
                        + "Hàng không đạt chỉ chuyển sang kho cách ly, trả nhà cung cấp hoặc lập phiếu hủy.");
                }
            }
        // W2-04: early feedback on stock reserved for stock-issue requests (per material, all lots); the request's own lines may use their reservation
        if (!posting && (i.DocType == StockDocType.Issue
                         || i.DocType == StockDocType.TransferOut && (await repo.WarehouseAsync(me.TenantId, me.CompanyId, counter!.Value))?.WarehouseType != WarehouseType.Quarantine))
            foreach (var g in lines.GroupBy(l => l.MaterialId))
            {
                var ms = await repo.MaterialStockAsync(i.WarehouseId, g.Key);
                var own = g.Where(l => l.PrLineId is not null).Select(l => l.PrLineId!.Value).Distinct().Sum(id => requestLines[id].StockReservedQuantity);
                var need = g.Sum(l => Math.Abs(l.Quantity));
                if (ms.ReservedQuantity > own && need > ms.Free + own)
                {
                    var m = (await repo.MaterialAsync(me.TenantId, g.Key))!;
                    throw new BusinessRuleException("STOCK_RESERVED", $"{m.MaterialCode}: {ms.ReservedQuantity - own:0.###} trong tồn {ms.Quantity:0.###} đang giữ chỗ cho đề nghị cấp vật tư – chỉ xuất được {Math.Max(0, ms.Free + own):0.###}.");
                }
            }
        return new ValidDoc(counter, projectId, poId, partnerId, date, reason, lines, wbsItemId, i.PurchaseRequestId);
    }

    /// <summary>
    /// V071: serial numbers of a line. Receipts of a serial-managed material need one new serial per unit; issues, returns, damage and transfers name units
    /// that are in stock in the warehouse (or issued to the project, for a return from site). Units without serials may leave only from stock that has
    /// none (received before V071). Generated documents (transfer-in, count adjustment) carry what their source gave.
    /// </summary>
    private async Task<IReadOnlyList<string>?> ValidateSerialsAsync(StockDocInput i, StockLineInput x, MaterialRef m, string f, decimal baseQty, bool outbound,
        bool generated, long? lotId, long? projectId, HashSet<(long, string)> docSerials, Dictionary<long, decimal> untracked)
    {
        List<string>? serials = null;
        if (x.SerialNos is { Count: > 0 } given)
        {
            serials = [];
            foreach (var raw in given)
            {
                var sn = (raw ?? "").Trim();
                if (sn.Length == 0) continue;
                if (sn.Length > 100 || sn.Any(char.IsControl)) throw ValidationException.For($"{f}.serialNos", $"Số serial '{(sn.Length > 20 ? sn[..20] + "…" : sn)}' không hợp lệ (tối đa 100 ký tự).");
                if (!docSerials.Add((m.Id, sn.ToUpperInvariant()))) throw ValidationException.For($"{f}.serialNos", $"Số serial {sn} lặp lại trong chứng từ.");
                serials.Add(sn);
            }
            if (serials.Count == 0) serials = null;
        }
        if (!m.TrackSerial)
        {
            if (serials is not null) throw ValidationException.For($"{f}.serialNos", $"Vật tư {m.MaterialCode} không quản lý theo serial.");
            return null;
        }
        if (generated) return serials;
        var units = Math.Abs(baseQty);
        if (serials is null)
        {
            if (i.DocType == StockDocType.Receipt)
                throw ValidationException.For($"{f}.serialNos", $"Vật tư {m.MaterialCode} quản lý theo serial: nhập {units:0.###} số serial (mỗi đơn vị một số).");
            if (outbound) untracked[m.Id] = untracked.GetValueOrDefault(m.Id) + units;
            return null;
        }
        if (units != decimal.Truncate(units)) throw ValidationException.For($"{f}.quantity", "Vật tư quản lý theo serial: số lượng phải là số nguyên.");
        if (serials.Count != units) throw ValidationException.For($"{f}.serialNos", $"Số serial ({serials.Count}) phải bằng số lượng ({units:0}).");
        if (lotId is not null) throw ValidationException.For($"{f}.lotId", "Vật tư quản lý theo serial không chọn lô.");
        var known = (await repo.SerialsAsync(me.TenantId, m.Id, serials)).ToDictionary(r => r.SerialNo, StringComparer.OrdinalIgnoreCase);
        foreach (var sn in serials)
        {
            var row = known.GetValueOrDefault(sn);
            var problem = i.DocType switch
            {
                StockDocType.Receipt when row is not null && row.Status != StockSerials.Returned => $"đã có trong hệ thống ({SerialStatusName(row.Status)})",
                StockDocType.ReturnFromSite when row is null || row.Status != StockSerials.Issued || row.ProjectId != projectId => "chưa được xuất cho dự án này",
                _ when outbound && (row is null || row.Status != StockSerials.InStock || row.WarehouseId != i.WarehouseId) => "không đang tồn ở kho này",
                _ => null,
            };
            if (problem is not null) throw new BusinessRuleException("SERIAL_STATE", $"Serial {sn} của {m.MaterialCode} {problem}.");
        }
        return serials;
    }

    private static string SerialStatusName(string s) => s switch
    {
        StockSerials.InStock => "đang tồn kho", StockSerials.Issued => "đã xuất cho dự án", StockSerials.Returned => "đã trả nhà cung cấp", StockSerials.Damaged => "đã hỏng/hủy", _ => s,
    };

    /// <summary>Posting moves every named unit; each move is guarded so two documents cannot both take the same unit.</summary>
    private async Task ApplySerialsAsync(StockDocHead d, StockLineRow l)
    {
        if (StockSerials.Split(l.SerialText) is not { } serials) return;
        foreach (var sn in serials)
        {
            var id = d.DocType switch
            {
                StockDocType.Receipt => await repo.ReceiveSerialAsync(me.TenantId, l.MaterialId, sn, d.WarehouseId, d.Id, me.UserId),
                StockDocType.ReturnFromSite => await repo.MoveSerialAsync(me.TenantId, l.MaterialId, sn, StockSerials.Issued, null, d.ProjectId, StockSerials.InStock, d.WarehouseId, null, d.Id, me.UserId),
                StockDocType.TransferIn => await repo.MoveSerialAsync(me.TenantId, l.MaterialId, sn, StockSerials.InStock, d.CounterWarehouseId, null, StockSerials.InStock, d.WarehouseId, null, d.Id, me.UserId),
                // the transfer-in posted in the same transaction moves the unit to the destination
                StockDocType.TransferOut => await repo.MoveSerialAsync(me.TenantId, l.MaterialId, sn, StockSerials.InStock, d.WarehouseId, null, StockSerials.InStock, d.WarehouseId, null, d.Id, me.UserId),
                StockDocType.Issue => await repo.MoveSerialAsync(me.TenantId, l.MaterialId, sn, StockSerials.InStock, d.WarehouseId, null, StockSerials.Issued, null, d.ProjectId, d.Id, me.UserId),
                StockDocType.ReturnToSupplier => await repo.MoveSerialAsync(me.TenantId, l.MaterialId, sn, StockSerials.InStock, d.WarehouseId, null, StockSerials.Returned, null, null, d.Id, me.UserId),
                StockDocType.Damage => await repo.MoveSerialAsync(me.TenantId, l.MaterialId, sn, StockSerials.InStock, d.WarehouseId, null, StockSerials.Damaged, null, null, d.Id, me.UserId),
                _ => l.Quantity > 0
                    ? await repo.MoveSerialAsync(me.TenantId, l.MaterialId, sn, StockSerials.Damaged, null, null, StockSerials.InStock, d.WarehouseId, null, d.Id, me.UserId)
                    : await repo.MoveSerialAsync(me.TenantId, l.MaterialId, sn, StockSerials.InStock, d.WarehouseId, null, StockSerials.Damaged, null, null, d.Id, me.UserId),
            };
            if (id is not { } serialId)
                throw new BusinessRuleException("SERIAL_STATE", $"Dòng {l.LineNo}: serial {sn} vừa được chứng từ khác sử dụng hoặc không còn ở trạng thái phù hợp.");
            await repo.LinkLineSerialAsync(l.Id, sn, serialId);
        }
    }

    public async Task<PagedResult<SerialItem>> SerialsAsync(SerialQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Inventory.StockView);
        if (q.Status is not null && !StockSerials.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        var scope = await authz.GetProjectScopeAsync(Permissions.Inventory.StockView);
        return await repo.ListSerialsAsync(me.TenantId, me.CompanyId, q, scope, me.UserId);
    }

    public async Task<IReadOnlyList<SerialMove>> SerialHistoryAsync(long serialId)
    {
        await authz.EnsurePermissionAsync(Permissions.Inventory.StockView);
        var scope = await authz.GetProjectScopeAsync(Permissions.Inventory.StockView);
        // the unit must be visible in the list (same tenant / company, warehouse in scope) before its history is shown
        var visible = await repo.ListSerialsAsync(me.TenantId, me.CompanyId, new SerialQuery { SerialId = serialId, PageSize = 1 }, scope, me.UserId);
        if (visible.Items.Count == 0) throw new NotFoundException("Serial", serialId);
        return await repo.SerialHistoryAsync(me.TenantId, serialId);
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
        if (c.Status == StockCountStatus.PendingApproval)
            throw new BusinessRuleException("COUNT_PENDING_APPROVAL", "Kết quả kiểm kê đang chờ duyệt – chỉ sửa khi người duyệt trả lại hoặc từ chối.");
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

    /// <summary>
    /// V098: posts the differences (counted − system) of a count as one ADJUSTMENT document at the current average cost and marks the count ADJUSTED.
    /// Runs inside the approval transaction of the STOCK_COUNT workflow (never on the storekeeper's own word). Returns the number of lines posted.
    /// </summary>
    internal async Task<int> PostCountAdjustmentAsync(CountHead c)
    {
        var w = (await repo.WarehouseAsync(me.TenantId, me.CompanyId, c.WarehouseId, forUpdate: true))
                ?? throw new NotFoundException("Kho", c.WarehouseId);
        var diffs = (await repo.CountLinesAsync(c.Id)).Where(l => l.CountedQuantity is { } q && q != l.SystemQuantity).ToList();
        // the count leaves its frozen state first: postings are refused in a warehouse that is being counted
        if (!await repo.SetCountStatusAsync(c.Id, c.Status, diffs.Count > 0 ? StockCountStatus.Adjusted : StockCountStatus.Completed, me.UserId))
            throw new ConflictException("Phiên kiểm kê vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
        if (diffs.Count > 0)
        {
            if (await admin.IsDateInClosedPeriodAsync(me.TenantId, me.CompanyId, c.CountDate))
                throw new BusinessRuleException("PERIOD_CLOSED", $"Ngày {c.CountDate:dd/MM/yyyy} thuộc kỳ kế toán đã khóa sổ.");
            var no = await numbering.NextAsync("STOCK_ADJUSTMENT", StockDocType.Prefix(StockDocType.Adjustment));
            var docId = await repo.InsertDocAsync(me.TenantId, me.CompanyId, no, StockDocType.Adjustment, w.Id, null, w.ProjectId, null, null, null, c.Id,
                c.CountDate, $"Điều chỉnh theo kiểm kê {c.CountNo}", me.UserId);
            var lines = new List<CleanStockLine>();
            foreach (var l in diffs)
            {
                var m = (await repo.MaterialAsync(me.TenantId, l.MaterialId))!;
                lines.Add(new CleanStockLine(m.Id, m.BaseUomId, l.CountedQuantity!.Value - l.SystemQuantity, 0, l.LotId, null, null, null, "NA", null));
            }
            await repo.ReplaceLinesAsync(me.TenantId, docId, lines, me.UserId);
            await PostLinesAsync((await repo.DocHeadAsync(me.TenantId, me.CompanyId, docId, forUpdate: true))!);
        }
        return diffs.Count;
    }

    internal Task<CountHead> CountAccessForAsync(long id, string permission) => CountAccessAsync(id, permission);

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


/// <summary>
/// V098 – completing a stock count. Without differences the count is closed at once (as before). With differences it is submitted to the approval
/// workflow (document type STOCK_COUNT); the materials / lots with differences stay frozen (M-21: the rest of the warehouse moves again) and nothing
/// is written to the stock books until the count is approved
/// (<see cref="StockCountHandler"/>). The submitter cannot approve it (four-eyes of the workflow engine).
/// </summary>
public sealed class StockCountApprovalService(InventoryService inventory, IInventoryRepository repo, ICurrentUser me, IDbSession db, IAuditService audit,
    IAdminRepository admin, WorkflowService workflow)
{
    public async Task<StockCountDetail> CompleteAsync(long id)
    {
        var c = await inventory.CountAccessForAsync(id, Permissions.Inventory.CountManage);
        if (c.Status != StockCountStatus.Counting) throw new BusinessRuleException("INVALID_STATUS", "Phiên kiểm kê đã kết thúc hoặc đang chờ duyệt.");
        await db.InTransactionAsync(async () =>
        {
            var w = (await repo.WarehouseAsync(me.TenantId, me.CompanyId, c.WarehouseId, forUpdate: true))!;
            var locked = await repo.CountHeadAsync(me.TenantId, me.CompanyId, id, forUpdate: true);
            if (locked?.Status != StockCountStatus.Counting) throw new ConflictException("Phiên kiểm kê vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
            var detail = (await repo.CountAsync(me.TenantId, id))!;
            var diffs = detail.Lines.Where(l => l.CountedQuantity is { } q && q != l.SystemQuantity).ToList();
            if (diffs.Count == 0)
            {
                await repo.SetCountStatusAsync(id, StockCountStatus.Counting, StockCountStatus.Completed, me.UserId);
                await audit.WriteAsync("COMPLETE", "inv.StockCount", id, new { c.Status }, new { Status = StockCountStatus.Completed, diffs = 0 });
                return;
            }
            // refused now rather than at approval: the adjustment would be dated in a closed period
            if (await admin.IsDateInClosedPeriodAsync(me.TenantId, me.CompanyId, c.CountDate))
                throw new BusinessRuleException("PERIOD_CLOSED", $"Ngày {c.CountDate:dd/MM/yyyy} thuộc kỳ kế toán đã khóa sổ.");
            var value = diffs.Sum(l => Math.Abs((l.CountedQuantity!.Value - l.SystemQuantity) * l.AvgUnitCost));
            var net = diffs.Sum(l => (l.CountedQuantity!.Value - l.SystemQuantity) * l.AvgUnitCost);
            await repo.SetCountStatusAsync(id, StockCountStatus.Counting, StockCountStatus.PendingApproval, me.UserId);
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.StockCount, id, c.CountNo,
                $"Kiểm kê {c.CountNo} – {w.WarehouseName}: {diffs.Count} dòng chênh lệch (ròng {net:#,0})", Math.Round(value, 0), w.ProjectId, null));
            await repo.SetCountWorkflowAsync(id, instanceId, me.UserId);
            await audit.WriteAsync("SUBMIT", "inv.StockCount", id, new { c.Status },
                new { Status = StockCountStatus.PendingApproval, diffs = diffs.Count, value, net, instanceId });
        });
        return (await repo.CountAsync(me.TenantId, id))!;
    }
}

/// <summary>STOCK_COUNT approval: posts the count's ADJUSTMENT document (stock ledger, average cost, project cost) – rejected or returned, the count reopens.</summary>
public sealed class StockCountHandler(IInventoryRepository repo, InventoryService inventory, IAuditService audit, ICurrentUser me, IAuthorizationService authz,
    INotificationService notifications) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.StockCount;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        var c = await repo.CountHeadAsync(me.TenantId, me.CompanyId, documentId);
        if (c is null || !await authz.HasPermissionAsync(Permissions.Inventory.StockView)) return false;
        var w = await repo.WarehouseAsync(me.TenantId, me.CompanyId, c.WarehouseId);
        if (w?.ProjectId is not { } projectId) return w is not null;
        try { await authz.EnsureProjectAccessAsync(projectId, Permissions.Inventory.StockView); return true; }
        catch (AppException) { return false; }
    }

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        var c = await repo.CountHeadAsync(me.TenantId, me.CompanyId, instance.DocumentId, forUpdate: true)
                ?? throw new NotFoundException("Phiên kiểm kê", instance.DocumentId);
        if (c.Status != StockCountStatus.PendingApproval) throw new BusinessRuleException("INVALID_STATUS", "Phiên kiểm kê không ở trạng thái chờ duyệt.");
        var posted = await inventory.PostCountAdjustmentAsync(c);
        await audit.WriteAsync("APPROVE", "inv.StockCount", c.Id, new { c.Status },
            new { Status = posted > 0 ? StockCountStatus.Adjusted : StockCountStatus.Completed, diffs = posted, WorkflowInstanceId = instance.Id });
        if (c.CreatedBy is { } creator)
            await notifications.NotifyAsync(me.TenantId, [creator], "INVENTORY", $"Kiểm kê {c.CountNo} đã được duyệt",
                "Phiếu điều chỉnh kho theo kết quả kiểm kê đã được ghi sổ.", "inv.StockCount", c.Id);
    }

    public Task OnRejectedAsync(InstanceRow instance) => ReopenAsync(instance, "REJECTED", "Kiểm kê {0} bị từ chối – kiểm đếm lại và trình lại");
    public Task OnReturnedAsync(InstanceRow instance) => ReopenAsync(instance, "RETURNED", "Kiểm kê {0} được trả lại để kiểm đếm lại");
    public Task OnCancelledAsync(InstanceRow instance) => ReopenAsync(instance, "CANCELLED", null);

    /// <summary>
    /// Back to COUNTING: counted quantities can be corrected and the count completed (submitted) again; nothing was posted. Lines of materials that
    /// moved while the count waited (only those without differences could) take the movement into both the book and the counted quantity.
    /// </summary>
    private async Task ReopenAsync(InstanceRow instance, string outcome, string? message)
    {
        var c = await repo.CountHeadAsync(me.TenantId, me.CompanyId, instance.DocumentId, forUpdate: true)
                ?? throw new NotFoundException("Phiên kiểm kê", instance.DocumentId);
        // M-21: postings of the materials without differences went on while the count waited – serialise with them, then carry them into the count
        await repo.WarehouseAsync(me.TenantId, me.CompanyId, c.WarehouseId, forUpdate: true);
        if (!await repo.SetCountStatusAsync(c.Id, StockCountStatus.PendingApproval, StockCountStatus.Counting, me.UserId)) return;
        await repo.RefreshCountLinesAsync(c.Id, c.WarehouseId, me.UserId);
        await audit.WriteAsync("WORKFLOW_" + outcome, "inv.StockCount", c.Id, new { c.Status }, new { Status = StockCountStatus.Counting, WorkflowInstanceId = instance.Id });
        if (message is not null && c.CreatedBy is { } creator)
            await notifications.NotifyAsync(me.TenantId, [creator], "INVENTORY", string.Format(message, c.CountNo), null, "inv.StockCount", c.Id);
    }
}

/// <summary>
/// BAD-022 (W2b-B, V119): the price variance of a settled purchase order for its goods still in stock adjusts the stock value instead of the project
/// cost. Stock is valued at the moving weighted average per (warehouse, material, lot) (D1-06), so the goods of one order cannot be told apart from
/// other receipts: the variance share is added to the value of every balance of the material in the warehouses that received the order line,
/// spread by quantity, and the average follows (TotalValue / Quantity); quantities do not change. Each warehouse gets one posted REVALUATION document
/// (inv.StockLedger rows with QtyIn = QtyOut = 0 and the value in ValueIn / ValueOut) – the stock ledger stays the source of the stock value.
/// A balance never goes below zero value: what cannot be absorbed is returned as not applied (the caller costs it).
/// </summary>
public sealed class StockRevaluation(IInventoryRepository repo, ICurrentUser me, INumberingService numbering, IAuditService audit, IClock clock,
    Accounting.IExchangeRates rates)
{
    public sealed record Item(long PoLineId, decimal Amount, string Note);

    /// <summary>Applies each item (amount in the order's currency); returns, per order line, the amount applied (order currency).</summary>
    public async Task<IReadOnlyDictionary<long, decimal>> ApplyAsync(long companyId, long poId, IReadOnlyList<Item> items)
    {
        var applied = new Dictionary<long, decimal>();
        var todo = items.Where(i => i.Amount != 0).ToList();
        if (todo.Count == 0) return applied;
        var po = (await repo.PoAsync(me.TenantId, companyId, poId))!;
        decimal rate = 1;
        if (po.FxCurrencyId is { } fx)
            rate = (await rates.FindAsync(me.TenantId, companyId, fx, clock.Today))?.Rate
                ?? throw new BusinessRuleException("FX_RATE_MISSING", $"Chưa có tỷ giá {po.FxCurrencyCode} để quy đổi chênh lệch giá của hàng còn tồn kho đơn {po.PoNo}.");
        // what each balance receives, by warehouse (one document per warehouse)
        var plan = new List<(Item Item, RevaluationBalance Bal, decimal Delta)>();
        foreach (var it in todo)
        {
            var bals = await repo.RevaluationBalancesAsync(it.PoLineId);
            var total = bals.Sum(b => b.Quantity);
            if (total <= 0) { applied[it.PoLineId] = 0; continue; }
            var value = po.FxCurrencyId is null ? it.Amount : Math.Round(it.Amount * rate, 0, MidpointRounding.AwayFromZero);
            var left = value;
            for (var n = 0; n < bals.Count; n++)
            {
                var share = n == bals.Count - 1 ? left : Math.Round(value * bals[n].Quantity / total, 2, MidpointRounding.AwayFromZero);
                left -= share;
                plan.Add((it, bals[n], share));
            }
        }
        foreach (var wh in plan.GroupBy(x => x.Bal.WarehouseId).OrderBy(g => g.Key))
        {
            var w = (await repo.WarehouseAsync(me.TenantId, companyId, wh.Key, forUpdate: true))!;
            var no = await numbering.NextAsync("STOCK_" + StockDocType.Revaluation, StockDocType.Prefix(StockDocType.Revaluation));
            var docId = await repo.InsertDocAsync(me.TenantId, companyId, no, StockDocType.Revaluation, wh.Key, null, null, po.Id, po.SupplierPartnerId, null, null,
                clock.Today, $"Điều chỉnh giá trị tồn theo quyết toán đơn {po.PoNo} (chênh lệch giá của hàng còn tồn)", me.UserId);
            var rows = wh.ToList();
            await repo.ReplaceLinesAsync(me.TenantId, docId, rows.Select(x => new CleanStockLine(x.Bal.MaterialId, x.Bal.BaseUomId, x.Bal.Quantity, 0, x.Bal.LotId,
                null, null, null, "NA", x.Item.Note)).ToList(), me.UserId);
            var lines = await repo.DocLinesAsync(docId);
            for (var n = 0; n < rows.Count; n++)
            {
                var (it, b, delta) = rows[n];
                var bal = await repo.LockBalanceAsync(b.WarehouseId, b.MaterialId, b.LotId);
                if (bal is null || bal.Quantity <= 0) { applied[it.PoLineId] = applied.GetValueOrDefault(it.PoLineId); continue; }
                var d = Math.Max(delta, -bal.TotalValue); // never a negative stock value
                var total = bal.TotalValue + d;
                var avg = Math.Round(total / bal.Quantity, 4);
                await repo.SaveBalanceAsync(me.TenantId, bal.Id, b.WarehouseId, b.MaterialId, b.LotId, bal.Quantity, avg, total, me.UserId, bal.QcHoldQuantity);
                await repo.InsertMovementAsync(new StockMovement(me.TenantId, companyId, b.WarehouseId, b.MaterialId, b.LotId, lines[n].Id, null, clock.Today,
                    0, 0, avg, d > 0 ? d : 0, d < 0 ? -d : 0, bal.Quantity));
                applied[it.PoLineId] = applied.GetValueOrDefault(it.PoLineId) + (po.FxCurrencyId is null ? d : d / rate);
            }
            if (!await repo.SetDocStatusAsync(docId, StockDocStatus.Draft, StockDocStatus.Posted, me.UserId, posted: true))
                throw new ConflictException("Chứng từ điều chỉnh giá trị tồn vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("POST", "inv.StockDocument", docId, null, new { Status = StockDocStatus.Posted, DocType = StockDocType.Revaluation, po.PoNo,
                w.WarehouseCode, Value = rows.Sum(x => x.Delta) });
        }
        foreach (var it in todo) applied.TryAdd(it.PoLineId, 0);
        // order-currency amounts: an FX order converts back (rounding stays in the cost share)
        return applied.ToDictionary(x => x.Key, x => po.FxCurrencyId is null ? x.Value : Math.Round(x.Value, 2, MidpointRounding.AwayFromZero));
    }
}
