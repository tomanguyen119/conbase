using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Purchasing;
using Conbase.Application.Rfqs;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Equipment;

public sealed class EquipmentQuery : ListQuery
{
    public string? EquipmentType { get; set; }
    public string? Condition { get; set; }
    public long? ProjectId { get; set; }
    public long? WarehouseId { get; set; }
    public long? ContractId { get; set; }
}

public sealed record EquipmentListItem(long Id, string EquipmentCode, string EquipmentName, string EquipmentType, string? Model, string? PlateNo,
    string OwnershipType, string? OwnerName, long? CurrentProjectId, string? CurrentProjectCode, string? CurrentProjectName, string Condition, string Status,
    long? CurrentWarehouseId, string? CurrentWarehouseName, string? ContractNo);
/// <summary>BAD-020 (V117): <c>WbsItemId</c> / <c>WbsCode</c> – the WBS item the assignment's own costs are posted on (null = not allocated).</summary>
public sealed record AssignmentDto(long Id, long ProjectId, string ProjectCode, string ProjectName, DateOnly FromDate, DateOnly? ToDate, decimal DailyRate,
    long? ResponsibleUserId, string? ResponsibleName, string Status, long? WbsItemId, string? WbsCode);
public sealed record MaintenanceDto(long Id, string MaintenanceType, DateOnly? PlannedDate, DateOnly? PerformedDate, long? VendorPartnerId, string? VendorName,
    long? ProjectId, string? ProjectCode, decimal Cost, decimal? MeterReading, string? Description, string Status);
public sealed record UsageDto(long Id, long ProjectId, string ProjectCode, DateOnly UsageDate, decimal Hours, decimal FuelLiters, string? OperatorName, string? Note);
/// <summary>W2-01: <c>MaintenanceId</c> – the cost posted by a completed maintenance (D2-2); <c>WbsItemId</c> / <c>WbsCode</c> / <c>CostCode</c> – the
/// WBS item and cost code the cost was posted with (read from its project ledger entry; null = not allocated).</summary>
public sealed record OperatingCostDto(long Id, long ProjectId, string ProjectCode, DateOnly CostDate, string CostType, decimal Amount, string? Description,
    bool Reversed, DateTime CreatedAt, string? CreatedByName, long? MaintenanceId, long? WbsItemId, string? WbsCode, string? CostCode);
public sealed record EquipmentDetail(long Id, string EquipmentCode, string EquipmentName, string EquipmentType, string? Model, string? SerialNo, string? PlateNo,
    string OwnershipType, long? OwnerPartnerId, string? OwnerName, DateOnly? PurchaseDate, decimal PurchaseCost, int? UsefulLifeMonths, decimal ResidualValue,
    long? CurrentProjectId, string? CurrentProjectCode, string? CurrentProjectName, string Condition, string Status, string RowVersion, decimal TotalHours,
    decimal TotalOperatingCost, IReadOnlyList<AssignmentDto> Assignments, IReadOnlyList<MaintenanceDto> Maintenance, IReadOnlyList<UsageDto> Usage,
    IReadOnlyList<OperatingCostDto> Costs, long? CurrentWarehouseId, string? CurrentWarehouseCode, string? CurrentWarehouseName, long? ContractId,
    string? ContractNo, string? ContractName, string? ContractType, IReadOnlyList<TransferDto> Transfers, DisposalDto? Disposal)
{
    /// <summary>Straight-line depreciation to today (V047; set by the service): (cost − residual) × months used / useful life, 0 when not owned
    /// or without a purchase date / useful life.</summary>
    public decimal AccumulatedDepreciation { get; init; }
    /// <summary>E19: STRAIGHT_LINE, DECLINING (số dư giảm dần có điều chỉnh) or UNITS (theo sản lượng – machine hours against <see cref="TotalUnits"/>).</summary>
    public string DepreciationMethod { get; init; } = "STRAIGHT_LINE";
    public decimal? TotalUnits { get; init; }
    public decimal BookValue { get; init; }
    /// <summary>Depreciation posted by period (V051, posted runs only), newest first.</summary>
    public IReadOnlyList<EquipmentDepreciationDto> Depreciations { get; init; } = [];
    /// <summary>W2-01 (D2-5): possible duplicates found while recording an operating cost – recorded anyway, shown to the user.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}
public sealed record EquipmentDepreciationDto(long RunId, string PeriodCode, DateOnly StartDate, DateOnly EndDate, decimal Amount, decimal AccumulatedAmount,
    decimal ProjectAmount);
public sealed record TransferDto(long Id, string TransferType, long? FromWarehouseId, string? FromWarehouseName, long ToWarehouseId, string ToWarehouseName,
    long? FromProjectId, string? FromProjectCode, DateOnly TransferDate, string? Note, DateTime CreatedAt, string? CreatedByName);
/// <summary>
/// Disposal (V047). <c>Collected</c> / <c>Paid</c> (V051): other receipts (ASSET_SALE) / other payments (OTHER_OUT) linked to the disposal and not
/// cancelled. <see cref="Entries"/>: the suggested accounting entries – the accountant books them in the accounting software.
/// </summary>
public sealed record DisposalDto(long Id, string DisposalNo, DateOnly DisposalDate, string Method, long? BuyerPartnerId, string? BuyerName, decimal Proceeds,
    decimal DisposalCost, decimal OriginalCost, decimal AccumulatedDepreciation, decimal BookValue, decimal GainLoss, string Reason, string? Members,
    DateTime CreatedAt, string? CreatedByName, decimal Collected, decimal Paid)
{
    public IReadOnlyList<DisposalEntry> Entries => DisposalJournal.Entries(Method, OriginalCost, AccumulatedDepreciation, BookValue, Proceeds, DisposalCost);
    public decimal ProceedsOutstanding => Math.Max(Proceeds - Collected, 0);
    public decimal CostOutstanding => Math.Max(DisposalCost - Paid, 0);
}
/// <summary>One suggested accounting entry line (Nợ / Có) of a disposal.</summary>
public sealed record DisposalEntry(string Step, string Debit, string Credit, decimal Amount);

/// <summary>
/// Suggested entries of a fixed asset disposal (định khoản gợi ý, Vietnamese chart of accounts): write-off – Dr 214 accumulated depreciation, Dr 811
/// (or 1381 for an asset lost and awaiting a decision) the book value / Cr 211 the cost; proceeds – Dr 111/112/131 / Cr 711; disposal cost – Dr 811 /
/// Cr 111/112/331. VAT on a sale is not included (it is on the sales invoice). A rented / leased asset returned to its owner has no entry.
/// </summary>
public static class DisposalJournal
{
    public static IReadOnlyList<DisposalEntry> Entries(string method, decimal original, decimal accumulated, decimal bookValue, decimal proceeds, decimal cost)
    {
        if (method == "RETURN_OWNER") return [];
        var list = new List<DisposalEntry>();
        if (accumulated > 0) list.Add(new("Ghi giảm tài sản – hao mòn lũy kế", "214", "211", accumulated));
        if (bookValue > 0) list.Add(new(method == "LOSS" ? "Ghi giảm tài sản – giá trị còn lại chờ xử lý" : "Ghi giảm tài sản – giá trị còn lại",
            method == "LOSS" ? "1381" : "811", "211", bookValue));
        if (proceeds > 0) list.Add(new("Thu từ thanh lý (chưa gồm thuế GTGT)", "111 / 112 / 131", "711", proceeds));
        if (cost > 0) list.Add(new("Chi phí thanh lý", "811", "111 / 112 / 331", cost));
        return list;
    }
}
/// <summary>Disposal print data (biên bản thanh lý TSCĐ, mẫu 02-TSCĐ).</summary>
public sealed record DisposalPrintDto(string CompanyName, string? CompanyAddress, string? CompanyTaxCode, string EquipmentCode, string EquipmentName,
    string EquipmentType, string? Model, string? SerialNo, string? PlateNo, DateOnly? PurchaseDate, int? UsefulLifeMonths, string? ContractNo, DisposalDto Disposal);
public sealed record EquipmentInput(string? EquipmentCode, string EquipmentName, string EquipmentType, string? Model, string? SerialNo, string? PlateNo,
    string OwnershipType, long? OwnerPartnerId, DateOnly? PurchaseDate, decimal? PurchaseCost, int? UsefulLifeMonths, decimal? ResidualValue,
    string? RowVersion = null, long? ContractId = null, long? WarehouseId = null, string? DepreciationMethod = null, decimal? TotalUnits = null);
/// <summary>BAD-020: optional WBS item of the project (active, taking cost) – the daily rate, maintenance costs and manual costs without a WBS of the
/// assignment are posted on it.</summary>
public sealed record AssignInput(long ProjectId, DateOnly? FromDate, decimal? DailyRate, long? ResponsibleUserId, long? WbsItemId = null);
public sealed record ReturnInput(DateOnly? ToDate, string? Condition, long? WarehouseId = null);
/// <summary>M-20: charge the daily rate of the active assignment up to <c>ToDate</c> (default today; e.g. month end).</summary>
public sealed record ChargeRateInput(DateOnly? ToDate);
public sealed record TransferInput(long WarehouseId, DateOnly? TransferDate, string? Note);
/// <summary>Disposal (V047). Only <c>reason</c> is required: the method defaults to SCRAP for an owned asset and RETURN_OWNER for a rented one.</summary>
public sealed record DisposeInput(string? Reason, DateOnly? DisposalDate = null, string? Method = null, long? BuyerPartnerId = null, decimal? Proceeds = null,
    decimal? DisposalCost = null, string? Members = null);
public sealed record ConditionInput(string Condition);
public sealed record UsageInput(DateOnly? UsageDate, decimal Hours, decimal? FuelLiters, string? OperatorName, string? Note);
public sealed record MaintenanceInput(string MaintenanceType, DateOnly? PlannedDate, long? VendorPartnerId, decimal? Cost, string? Description);
public sealed record CompleteMaintenanceInput(DateOnly? PerformedDate, decimal? Cost, decimal? MeterReading, string? Description);
/// <summary>W2-01: optional WBS item (active, of the project) and cost code – the cost is then not "not allocated" in the project cost.</summary>
public sealed record OperatingCostInput(long? ProjectId, DateOnly? CostDate, string CostType, decimal Amount, string? Description, long? WbsItemId = null,
    long? CostCodeId = null);

public sealed record EquipmentRow(long Id, string EquipmentCode, string Condition, string Status, long? CurrentProjectId, string OwnershipType,
    long? CurrentWarehouseId, DateOnly? PurchaseDate, decimal PurchaseCost, int? UsefulLifeMonths, decimal ResidualValue, long? OwnerPartnerId,
    string DepreciationMethod = "STRAIGHT_LINE", decimal? TotalUnits = null, decimal UsedUnits = 0);
public sealed record ContractRef(long Id, string ContractType, long PartnerId, long ProjectId, string Status);
public sealed record WarehouseRef(long Id, string Status, long? ProjectId);
public sealed record ActiveAssignment(long Id, long ProjectId, DateOnly FromDate);
/// <summary>M-20: an assignment with its daily rate and the last day already charged (null = nothing charged yet).</summary>
public sealed record ChargeableAssignment(long Id, long EquipmentId, long ProjectId, DateOnly FromDate, decimal DailyRate, bool ChargeDailyRate,
    DateOnly? ChargedThrough);
public sealed record CostRow(long Id, long EquipmentId, long ProjectId, decimal Amount, bool Reversed);
/// <summary>W2-01 (D2-5): an assignment of the project whose daily rate is (or will be) charged on a day, the day not covered by a reversed charge.</summary>
public sealed record RateCoverage(long AssignmentId, DateOnly FromDate, DateOnly? ToDate, decimal DailyRate);
/// <summary>W2-01: an assignment the background job works on (planned and due, or active with days to charge).</summary>
public sealed record ScheduledAssignment(long AssignmentId, long EquipmentId, string EquipmentCode);
/// <summary>W2-01: what one run of the equipment cost job did for a company; <c>Skipped</c> lists the assignments left for a person, with the reason.</summary>
public sealed record MaintenanceCost(decimal Cost, string MaintenanceType, string? Description);
/// <summary>BAD-020: a WBS item of the project as a cost target – status, whether it takes cost (not a summary item) and its code.</summary>
public sealed record WbsTarget(string Status, bool IsCostBearing, string WbsCode);
public sealed record EquipmentJobResult(int Started, int Charged, IReadOnlyList<string> Skipped, bool Locked = false);

public static class EquipmentValues
{
    public static readonly string[] Types = ["MACHINE", "VEHICLE", "TOOL", "OTHER"];
    public static readonly string[] Ownership = ["OWNED", "RENTED", "LEASED"];
    /// <summary>Conditions a user sets directly; IN_USE follows an assignment and DISPOSED the disposal.</summary>
    public static readonly string[] ManualConditions = ["AVAILABLE", "MAINTENANCE", "BROKEN"];
    public static readonly string[] MaintenanceTypes = ["PREVENTIVE", "REPAIR", "INSPECTION"];
    public static readonly string[] CostTypes = ["FUEL", "RENTAL", "REPAIR", "OPERATOR", "TRANSPORT", "OTHER"];
    /// <summary>Disposal methods of an owned asset (sale, scrap, transfer out, loss); a rented / leased one can only go back to its owner.</summary>
    public static readonly string[] OwnedDisposal = ["SALE", "SCRAP", "TRANSFER", "LOSS"];

    /// <summary>
    /// Straight-line accumulated depreciation at <paramref name="asOf"/>: (cost − residual) × full months since the purchase date / useful life,
    /// capped at cost − residual. 0 without a purchase date or useful life, before the purchase date, or when cost ≤ residual.
    /// </summary>
    public static readonly string[] DepreciationMethods = ["STRAIGHT_LINE", "DECLINING", "UNITS"];

    /// <summary>
    /// Accumulated depreciation at <paramref name="asOf"/> by the asset's method (E19, TT45/2013 Phụ lục 2 – to be confirmed by the chief accountant):
    /// STRAIGHT_LINE as <see cref="Depreciation(decimal, decimal, int?, DateOnly?, DateOnly)"/>; DECLINING – số dư giảm dần có điều chỉnh: each 12-month
    /// year from the purchase date depreciates the net book value at its start × (1 / years of life × coefficient 1.5 up to 4 years, 2 up to 6, 2.5
    /// beyond), switching to net book value / remaining years once that is larger, spread evenly over the months of the year; UNITS – theo sản lượng:
    /// (cost − residual) × units used (machine hours of the usage log up to the date) / total units. Always capped at cost − residual, whole đồng.
    /// </summary>
    public static decimal Depreciation(string? method, decimal cost, decimal residual, int? lifeMonths, DateOnly? purchaseDate, DateOnly asOf,
        decimal? totalUnits, decimal usedUnits)
    {
        switch (method)
        {
            case "UNITS":
                if (purchaseDate is not { } p || asOf <= p || totalUnits is not > 0 || cost <= residual || usedUnits <= 0) return 0;
                return usedUnits >= totalUnits ? cost - residual : Math.Round((cost - residual) * usedUnits / totalUnits.Value, 0, MidpointRounding.AwayFromZero);
            case "DECLINING":
                return Declining(cost, residual, lifeMonths, purchaseDate, asOf);
            default:
                return Depreciation(cost, residual, lifeMonths, purchaseDate, asOf);
        }
    }

    /// <summary>Coefficient of the declining-balance method by useful life (TT45/2013): ≤ 4 years 1.5; ≤ 6 years 2.0; longer 2.5.</summary>
    public static decimal DecliningCoefficient(int lifeMonths) => lifeMonths <= 48 ? 1.5m : lifeMonths <= 72 ? 2.0m : 2.5m;

    private static decimal Declining(decimal cost, decimal residual, int? lifeMonths, DateOnly? purchaseDate, DateOnly asOf)
    {
        if (purchaseDate is not { } from || lifeMonths is not > 0 || cost <= residual || asOf <= from) return 0;
        var months = (asOf.Year - from.Year) * 12 + asOf.Month - from.Month - (asOf.Day < from.Day ? 1 : 0);
        if (months <= 0) return 0;
        var life = lifeMonths.Value;
        if (months >= life) return cost - residual;
        var rate = DecliningCoefficient(life) * 12m / life;
        var acc = 0m;
        for (var start = 0; start < months; start += 12)
        {
            var nbv = cost - acc;
            var remainingYears = (life - start) / 12m;
            var annual = Math.Max(nbv * rate, nbv / remainingYears);
            var take = Math.Min(12, months - start);
            acc += annual / 12m * take;
        }
        return Math.Min(cost - residual, Math.Round(acc, 0, MidpointRounding.AwayFromZero));
    }

    public static decimal Depreciation(decimal cost, decimal residual, int? lifeMonths, DateOnly? purchaseDate, DateOnly asOf)
    {
        if (purchaseDate is not { } from || lifeMonths is not > 0 || cost <= residual || asOf <= from) return 0;
        var months = (asOf.Year - from.Year) * 12 + asOf.Month - from.Month - (asOf.Day < from.Day ? 1 : 0);
        if (months <= 0) return 0;
        return months >= lifeMonths ? cost - residual : Math.Round((cost - residual) * months / lifeMonths.Value, 0, MidpointRounding.AwayFromZero);
    }
}

public interface IEquipmentRepository
{
    Task<PagedResult<EquipmentListItem>> ListAsync(long tenantId, long companyId, EquipmentQuery q);
    Task<EquipmentRow?> RowAsync(long tenantId, long companyId, long id, bool forUpdate = false);
    Task<EquipmentDetail?> GetAsync(long tenantId, long id);
    Task<bool> CodeExistsAsync(long companyId, string code, long? excludeId);
    Task<string> NextCodeAsync(long companyId);
    Task<long> InsertAsync(long tenantId, long companyId, string code, EquipmentInput i, long userId);
    Task<bool> UpdateAsync(long id, EquipmentInput i, byte[] rowVersion, long userId);
    Task SetStateAsync(long id, string condition, string status, long? currentProjectId, long userId);
    Task<string?> ProjectStatusAsync(long tenantId, long companyId, long projectId);
    Task<bool> PartnerExistsAsync(long tenantId, long partnerId);
    Task<bool> InternalUserAsync(long tenantId, long userId);
    Task<ActiveAssignment?> ActiveAssignmentAsync(long equipmentId);
    Task<DateOnly?> LastReturnDateAsync(long equipmentId);
    Task<bool> AssignedOnAsync(long equipmentId, long projectId, DateOnly date);
    Task<long> InsertAssignmentAsync(long tenantId, long equipmentId, AssignInput i, DateOnly from, long userId, string status = "ACTIVE");
    /// <summary>BUG-07(E): the assignment planned for a later date (Status PLANNED), if any.</summary>
    Task<ActiveAssignment?> PlannedAssignmentAsync(long equipmentId);
    /// <summary>PLANNED → ACTIVE from <paramref name="from"/>; false when it is no longer planned.</summary>
    Task<bool> StartAssignmentAsync(long id, DateOnly from, long userId);
    Task<bool> DeletePlannedAssignmentAsync(long id);
    /// <summary>M-20: the assignment locked for update, with the last day charged.</summary>
    Task<ChargeableAssignment?> ChargeableAsync(long assignmentId);
    Task<long> InsertRateChargeAsync(long tenantId, long equipmentId, long projectId, long assignmentId, DateOnly from, DateOnly to, decimal amount,
        string description, long userId);
    Task ReturnAssignmentAsync(long id, DateOnly to, long userId);
    Task<bool> UsageExistsAsync(long equipmentId, long projectId, DateOnly date);
    Task InsertUsageAsync(long tenantId, long equipmentId, long projectId, DateOnly date, UsageInput i, long userId);
    Task<long> InsertMaintenanceAsync(long tenantId, long equipmentId, long? projectId, MaintenanceInput i, long userId);
    Task<(long EquipmentId, string Status)?> MaintenanceAsync(long tenantId, long id);
    Task<bool> SetMaintenanceAsync(long id, string to, DateOnly? performed, decimal? cost, decimal? meter, string? description, long userId);
    Task<long> InsertCostAsync(long tenantId, long equipmentId, long projectId, DateOnly date, OperatingCostInput i, long userId);
    Task<CostRow?> CostAsync(long tenantId, long id);
    Task<ContractRef?> ContractAsync(long tenantId, long companyId, long id);
    Task<WarehouseRef?> WarehouseAsync(long tenantId, long companyId, long id);
    Task SetWarehouseAsync(long id, long? warehouseId, long userId);
    Task SetContractAsync(long id, long? contractId, long userId);
    Task InsertTransferAsync(long tenantId, long equipmentId, string type, long? fromWarehouseId, long toWarehouseId, long? fromProjectId, DateOnly date, string? note, long userId);
    Task<DateOnly?> LastMoveDateAsync(long equipmentId);
    Task<long> InsertDisposalAsync(long tenantId, long companyId, long equipmentId, string no, DateOnly date, string method, long? buyerId, decimal proceeds,
        decimal cost, decimal originalCost, decimal accumulated, decimal bookValue, string reason, string? members, long userId);
    Task<DisposalPrintDto?> DisposalPrintAsync(long tenantId, long companyId, long equipmentId);
    // W2-01: cost chain (maintenance cost, duplicate checks, WBS / cost code, background job)
    /// <summary>The project the equipment was assigned to (ACTIVE / RETURNED) on <paramref name="date"/>.</summary>
    Task<long?> AssignedProjectOnAsync(long equipmentId, DateOnly date);
    Task<MaintenanceCost?> MaintenanceCostAsync(long id);
    Task<long> InsertMaintenanceCostAsync(long tenantId, long equipmentId, long projectId, long maintenanceId, DateOnly date, decimal amount,
        string description, long userId);
    Task<RateCoverage?> RateCoverageAsync(long equipmentId, long projectId, DateOnly date);
    /// <summary>Days of manual (not daily-rate, not maintenance) RENTAL costs not reversed, of the equipment on the project, in [from, to].</summary>
    Task<IReadOnlyList<DateOnly>> ManualRentalDatesAsync(long equipmentId, long projectId, DateOnly from, DateOnly to);
    /// <summary>Amounts of the manual costs of a type, not reversed, of the equipment on the project on a day.</summary>
    Task<IReadOnlyList<decimal>> SameDayCostsAsync(long equipmentId, long projectId, DateOnly date, string costType);
    Task<int> FuelExpenseCountAsync(long tenantId, long projectId, DateOnly date);
    Task<string?> RentalContractNoAsync(long equipmentId);
    Task<bool> WbsActiveInProjectAsync(long projectId, long wbsItemId);
    Task<bool> CostCodeUsableAsync(long tenantId, long costCodeId);
    Task<IReadOnlyList<(long TenantId, long CompanyId)>> ScheduledCompaniesAsync(DateOnly today, DateOnly chargeTo);
    // BAD-020 (V117): WBS of an assignment
    /// <summary>The WBS item of the project (any status), null when it is not one of the project's.</summary>
    Task<WbsTarget?> WbsTargetAsync(long projectId, long wbsItemId);
    /// <summary>The assignment's WBS item if it can still take cost: of its project, ACTIVE, cost-bearing, not under an approved WBS settlement; else null.</summary>
    Task<long?> AssignmentCostWbsAsync(long assignmentId);
    /// <summary>As <see cref="AssignmentCostWbsAsync"/> for the assignment (ACTIVE / RETURNED) of the equipment on the project covering <paramref name="date"/>.</summary>
    Task<long?> AssignmentCostWbsOnAsync(long equipmentId, long projectId, DateOnly date);
    Task<IReadOnlyList<ScheduledAssignment>> DuePlannedAsync(long tenantId, long companyId, DateOnly today);
    Task<IReadOnlyList<ScheduledAssignment>> ChargeDueAsync(long tenantId, long companyId, DateOnly to);
    /// <summary>Session application lock of the equipment cost job for a company (no wait); false when another run holds it.</summary>
    Task<bool> TryJobLockAsync(long tenantId, long companyId);
    Task ReleaseJobLockAsync(long tenantId, long companyId);
    /// <summary>The disposal with the money already collected / paid through other vouchers (V051); <c>forUpdate</c> locks the disposal row.</summary>
    Task<DisposalMoneyRow?> DisposalMoneyAsync(long tenantId, long disposalId, bool forUpdate = false);
    Task<IReadOnlyList<EquipmentDepreciationDto>> DepreciationsAsync(long equipmentId);
    /// <summary>End date of the last period whose posted depreciation run includes the asset (V051).</summary>
    Task<DateOnly?> LastDepreciatedEndAsync(long equipmentId);
}

public sealed record DisposalMoneyRow(long Id, long CompanyId, long EquipmentId, string DisposalNo, string EquipmentCode, string Method, DateOnly DisposalDate,
    decimal Proceeds, decimal DisposalCost, decimal Collected, decimal Paid);

/// <summary>
/// Equipment: register, assignment to projects, usage logs, maintenance and operating costs. Operating costs are the equipment's
/// project cost (INCURRED, source EQUIPMENT) and are immutable – a wrong entry is reversed in the ledger, never edited or deleted.
/// </summary>
public sealed class EquipmentService(IEquipmentRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit,
    LedgerPoster ledger, IClock clock, INumberingService numbering, SystemActor system)
{
    /// <summary>Detail with the straight-line depreciation to today (0 for a disposed asset: its book value is frozen on the disposal).</summary>
    private async Task<EquipmentDetail> LoadAsync(long id)
    {
        var d = (await repo.GetAsync(me.TenantId, id))!;
        if (d.OwnershipType == "OWNED") d = d with { Depreciations = await repo.DepreciationsAsync(id) };
        if (d.OwnershipType != "OWNED" || d.Status != "ACTIVE") return d;
        var acc = EquipmentValues.Depreciation(d.DepreciationMethod, d.PurchaseCost, d.ResidualValue, d.UsefulLifeMonths, d.PurchaseDate, clock.Today,
            d.TotalUnits, d.TotalHours);
        return d with { AccumulatedDepreciation = acc, BookValue = d.PurchaseCost - acc };
    }

    public async Task<PagedResult<EquipmentListItem>> ListAsync(EquipmentQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Equipment.View);
        return await repo.ListAsync(me.TenantId, me.CompanyId, q);
    }

    public async Task<EquipmentDetail> GetAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Equipment.View);
        _ = await repo.RowAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Thiết bị", id);
        return await LoadAsync(id);
    }

    public async Task<DisposalPrintDto> DisposalPrintAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Equipment.View);
        return await repo.DisposalPrintAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Biên bản thanh lý tài sản", id);
    }

    public async Task<EquipmentDetail> CreateAsync(EquipmentInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Equipment.Manage);
        var clean = await ValidateAsync(input);
        if (clean.WarehouseId is { } w) await WarehouseCheckAsync(w);
        var id = await db.InTransactionAsync(async () =>
        {
            var code = clean.EquipmentCode ?? await repo.NextCodeAsync(me.CompanyId);
            if (await repo.CodeExistsAsync(me.CompanyId, code, null)) throw new ConflictException($"Mã thiết bị {code} đã tồn tại.", "DUPLICATE_CODE");
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, code, clean, me.UserId);
            if (clean.ContractId is { } c) await repo.SetContractAsync(newId, c, me.UserId);
            if (clean.WarehouseId is { } wh)
            {
                await repo.SetWarehouseAsync(newId, wh, me.UserId);
                await repo.InsertTransferAsync(me.TenantId, newId, "RECEIVE", null, wh, null, clean.PurchaseDate ?? clock.Today, "Nhập tài sản vào kho", me.UserId);
            }
            await audit.WriteAsync("CREATE", "eqp.Equipment", newId, null, clean with { EquipmentCode = code });
            return newId;
        });
        return await LoadAsync(id);
    }

    public async Task<EquipmentDetail> UpdateAsync(long id, EquipmentInput input)
    {
        var row = await ManageAsync(id);
        var clean = await ValidateAsync(input);
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        // E19: the method (and the units it is based on) cannot change once depreciation has been posted – the earlier periods would no longer match.
        if (clean.DepreciationMethod is { } method && (method != row.DepreciationMethod || (method == "UNITS" && clean.TotalUnits != row.TotalUnits))
            && (await repo.DepreciationsAsync(id)).Count > 0)
            throw new BusinessRuleException("DEPRECIATION_METHOD_LOCKED",
                "Thiết bị đã trích khấu hao theo kỳ – không đổi phương pháp / tổng sản lượng. Hủy các lần trích trước hoặc giữ phương pháp hiện tại.");
        await db.InTransactionAsync(async () =>
        {
            var code = clean.EquipmentCode ?? row.EquipmentCode;
            if (await repo.CodeExistsAsync(me.CompanyId, code, id)) throw new ConflictException($"Mã thiết bị {code} đã tồn tại.", "DUPLICATE_CODE");
            if (!await repo.UpdateAsync(id, clean with { EquipmentCode = code }, rv, me.UserId))
                throw new ConflictException("Thiết bị đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.SetContractAsync(id, clean.ContractId, me.UserId);
            await audit.WriteAsync("UPDATE", "eqp.Equipment", id, row, clean);
        });
        return await LoadAsync(id);
    }

    public async Task<EquipmentDetail> SetConditionAsync(long id, ConditionInput input)
    {
        var row = await ManageAsync(id);
        if (!EquipmentValues.ManualConditions.Contains(input.Condition)) throw ValidationException.For("condition", "Tình trạng không hợp lệ.");
        if (row.Condition == "IN_USE") throw new BusinessRuleException("EQUIPMENT_IN_USE", "Thiết bị đang điều động – thu hồi trước khi đổi tình trạng.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetStateAsync(id, input.Condition, row.Status, null, me.UserId);
            await audit.WriteAsync("CONDITION", "eqp.Equipment", id, new { row.Condition }, new { input.Condition });
        });
        return await LoadAsync(id);
    }

    /// <summary>
    /// Disposal (biên bản thanh lý, V047) keeps the record and its history; only an unassigned item can be disposed. Records the method, buyer,
    /// proceeds (giá trị thu hồi) and disposal cost with a snapshot of cost, straight-line accumulated depreciation and book value at the disposal
    /// date; gain / loss = proceeds − disposal cost − book value. No accounting entry is posted: the disposal shows the suggested entries and the
    /// money is collected / paid with other vouchers linked to it (V051). The date must be after the last period whose depreciation was posted.
    /// </summary>
    public async Task<EquipmentDetail> DisposeAsync(long id, DisposeInput input)
    {
        var row = await ManageAsync(id);
        var reason = AdminService.Required(input.Reason, "reason", 1000);
        if (row.Condition == "IN_USE") throw new BusinessRuleException("EQUIPMENT_IN_USE", "Thiết bị đang điều động – thu hồi trước khi thanh lý.");
        var owned = row.OwnershipType == "OWNED";
        var method = input.Method ?? (owned ? "SCRAP" : "RETURN_OWNER");
        if (owned ? !EquipmentValues.OwnedDisposal.Contains(method) : method != "RETURN_OWNER")
            throw ValidationException.For("method", owned ? "Hình thức thanh lý không hợp lệ." : "Thiết bị thuê chỉ trả lại bên cho thuê.");
        var date = input.DisposalDate ?? clock.Today;
        if (date > clock.Today) throw ValidationException.For("disposalDate", "Ngày thanh lý không được ở tương lai.");
        if (row.PurchaseDate is { } pd && date < pd) throw ValidationException.For("disposalDate", "Ngày thanh lý trước ngày mua / nhận.");
        if (await repo.LastDepreciatedEndAsync(id) is { } depEnd && date <= depEnd)
            throw ValidationException.For("disposalDate", $"Đã trích khấu hao tài sản đến {depEnd:dd/MM/yyyy} – ngày thanh lý phải sau ngày đó (hoặc hủy lần trích khấu hao kỳ đó trước).");
        var proceeds = input.Proceeds ?? 0;
        var cost = input.DisposalCost ?? 0;
        if (proceeds < 0) throw ValidationException.For("proceeds", "Giá trị thu hồi không được âm.");
        if (cost < 0) throw ValidationException.For("disposalCost", "Chi phí thanh lý không được âm.");
        if (!owned && proceeds > 0) throw ValidationException.For("proceeds", "Thiết bị thuê không có giá trị thu hồi.");
        if (method == "SALE" && input.BuyerPartnerId is null) throw ValidationException.For("buyerPartnerId", "Bán thanh lý phải có bên mua.");
        if (input.BuyerPartnerId is { } b && !await repo.PartnerExistsAsync(me.TenantId, b)) throw ValidationException.For("buyerPartnerId", "Bên mua không tồn tại.");
        var members = AdminService.Optional(input.Members, "members", 1000);
        var original = owned ? row.PurchaseCost : 0;
        var acc = owned ? EquipmentValues.Depreciation(row.DepreciationMethod, row.PurchaseCost, row.ResidualValue, row.UsefulLifeMonths, row.PurchaseDate, date,
            row.TotalUnits, row.UsedUnits) : 0;
        await db.InTransactionAsync(async () =>
        {
            var locked = (await repo.RowAsync(me.TenantId, me.CompanyId, id, forUpdate: true))!;
            if (locked.Status != "ACTIVE") throw new BusinessRuleException("EQUIPMENT_DISPOSED", "Thiết bị đã thanh lý.");
            if (locked.Condition == "IN_USE") throw new BusinessRuleException("EQUIPMENT_IN_USE", "Thiết bị đang điều động – thu hồi trước khi thanh lý.");
            var no = await numbering.NextAsync("EQUIPMENT_DISPOSAL", "TLTS");
            var did = await repo.InsertDisposalAsync(me.TenantId, me.CompanyId, id, no, date, method, input.BuyerPartnerId, proceeds, cost, original, acc,
                original - acc, reason, members, me.UserId);
            await repo.SetStateAsync(id, "DISPOSED", "DISPOSED", null, me.UserId);
            await repo.SetWarehouseAsync(id, null, me.UserId);
            await audit.WriteAsync("DISPOSE", "eqp.Equipment", id, new { row.Status, row.CurrentWarehouseId },
                new { Status = "DISPOSED", disposalId = did, no, method, date, proceeds, cost, bookValue = original - acc, reason });
        });
        return await LoadAsync(id);
    }

    /// <summary>Moves an asset that is not on a project into a warehouse (or from one warehouse to another).</summary>
    public async Task<EquipmentDetail> TransferAsync(long id, TransferInput input)
    {
        var row = await ManageAsync(id);
        if (row.Condition == "IN_USE") throw new BusinessRuleException("EQUIPMENT_IN_USE", "Thiết bị đang điều động – thu hồi về kho thay vì chuyển kho.");
        await WarehouseCheckAsync(input.WarehouseId);
        if (row.CurrentWarehouseId == input.WarehouseId) throw ValidationException.For("warehouseId", "Thiết bị đang ở kho này.");
        var date = input.TransferDate ?? clock.Today;
        if (date > clock.Today) throw ValidationException.For("transferDate", "Ngày chuyển không được ở tương lai.");
        var note = AdminService.Optional(input.Note, "note", 500);
        await db.InTransactionAsync(async () =>
        {
            var locked = (await repo.RowAsync(me.TenantId, me.CompanyId, id, forUpdate: true))!;
            if (locked.Condition == "IN_USE") throw new BusinessRuleException("EQUIPMENT_IN_USE", "Thiết bị đang điều động.");
            if (await repo.LastMoveDateAsync(id) is { } last && date < last)
                throw ValidationException.For("transferDate", $"Ngày chuyển phải từ {last:dd/MM/yyyy} (lần di chuyển gần nhất).");
            await repo.InsertTransferAsync(me.TenantId, id, locked.CurrentWarehouseId is null ? "RECEIVE" : "TRANSFER", locked.CurrentWarehouseId, input.WarehouseId,
                null, date, note, me.UserId);
            await repo.SetWarehouseAsync(id, input.WarehouseId, me.UserId);
            await audit.WriteAsync("TRANSFER", "eqp.Equipment", id, new { locked.CurrentWarehouseId }, new { input.WarehouseId, date, note });
        });
        return await LoadAsync(id);
    }

    public async Task<EquipmentDetail> AssignAsync(long id, AssignInput input)
    {
        var row = await ManageAsync(id);
        await ProjectAsync(input.ProjectId, requireOpen: true);
        if (input.DailyRate is < 0) throw ValidationException.For("dailyRate", "Đơn giá ngày không được âm.");
        // BAD-020: optional WBS – same rules as the WBS of a cost: of the project, in use, taking cost (a summary item takes none)
        if (input.WbsItemId is { } wbs)
        {
            var t = await repo.WbsTargetAsync(input.ProjectId, wbs);
            if (t is null || t.Status != "ACTIVE") throw ValidationException.For("wbsItemId", "Hạng mục WBS không thuộc dự án hoặc đang ngừng sử dụng.");
            if (!t.IsCostBearing)
                throw ValidationException.For("wbsItemId", $"Hạng mục WBS {t.WbsCode} là hạng mục tổng hợp (không nhận chi phí) – chọn hạng mục con.");
        }
        if (input.ResponsibleUserId is { } u && !await repo.InternalUserAsync(me.TenantId, u)) throw ValidationException.For("responsibleUserId", "Người phụ trách không hợp lệ.");
        var from = input.FromDate ?? clock.Today;
        if (from > clock.Today.AddDays(366)) throw ValidationException.For("fromDate", "Ngày điều động quá xa.");
        if (from > clock.Today)
        {
            // BUG-07(E): an assignment starting later is only planned – the equipment stays where it is until the assignment is started
            await db.InTransactionAsync(async () =>
            {
                var locked = (await repo.RowAsync(me.TenantId, me.CompanyId, id, forUpdate: true))!;
                if (await repo.PlannedAssignmentAsync(id) is { } p)
                    throw new BusinessRuleException("EQUIPMENT_ALREADY_PLANNED", $"Thiết bị đã có kế hoạch điều động từ {p.FromDate:dd/MM/yyyy} – bắt đầu hoặc hủy kế hoạch đó trước.");
                if (await repo.LastReturnDateAsync(id) is { } last && from < last)
                    throw ValidationException.For("fromDate", $"Ngày điều động phải từ {last:dd/MM/yyyy} (lần thu hồi gần nhất).");
                var aid = await repo.InsertAssignmentAsync(me.TenantId, id, input, from, me.UserId, "PLANNED");
                await audit.WriteAsync("PLAN_ASSIGN", "eqp.Equipment", id, new { locked.Condition }, new { assignmentId = aid, input.ProjectId, from, input.WbsItemId });
            });
            return await LoadAsync(id);
        }
        await db.InTransactionAsync(async () =>
        {
            var locked = (await repo.RowAsync(me.TenantId, me.CompanyId, id, forUpdate: true))!;
            if (locked.Condition != "AVAILABLE") throw new BusinessRuleException("EQUIPMENT_NOT_AVAILABLE", "Thiết bị không ở tình trạng sẵn sàng.");
            if (await repo.LastReturnDateAsync(id) is { } last && from < last)
                throw ValidationException.For("fromDate", $"Ngày điều động phải từ {last:dd/MM/yyyy} (lần thu hồi gần nhất).");
            var aid = await repo.InsertAssignmentAsync(me.TenantId, id, input, from, me.UserId);
            await repo.SetStateAsync(id, "IN_USE", locked.Status, input.ProjectId, me.UserId);
            await repo.SetWarehouseAsync(id, null, me.UserId);
            await audit.WriteAsync("ASSIGN", "eqp.Equipment", id, new { locked.Condition }, new { assignmentId = aid, input.ProjectId, from, input.WbsItemId });
        });
        return await LoadAsync(id);
    }

    public async Task<EquipmentDetail> ReturnAsync(long id, ReturnInput input)
    {
        var row = await ManageAsync(id);
        var a = await repo.ActiveAssignmentAsync(id) ?? throw new BusinessRuleException("EQUIPMENT_NOT_ASSIGNED", "Thiết bị không đang điều động.");
        await authz.EnsureProjectAccessAsync(a.ProjectId, Permissions.Equipment.Manage);
        var to = input.ToDate ?? clock.Today;
        if (to < a.FromDate) throw ValidationException.For("toDate", "Ngày thu hồi phải sau ngày điều động.");
        if (to > clock.Today) throw ValidationException.For("toDate", "Ngày thu hồi không được ở tương lai.");
        var condition = input.Condition ?? "AVAILABLE";
        if (!EquipmentValues.ManualConditions.Contains(condition)) throw ValidationException.For("condition", "Tình trạng không hợp lệ.");
        if (input.WarehouseId is { } w) await WarehouseCheckAsync(w);
        await db.InTransactionAsync(async () =>
        {
            await repo.RowAsync(me.TenantId, me.CompanyId, id, forUpdate: true);
            await ChargeThroughAsync(row.EquipmentCode, a.Id, to); // M-20: the days not yet charged, up to the return date
            await repo.ReturnAssignmentAsync(a.Id, to, me.UserId);
            await repo.SetStateAsync(id, condition, row.Status, null, me.UserId);
            if (input.WarehouseId is { } wh)
            {
                await repo.SetWarehouseAsync(id, wh, me.UserId);
                await repo.InsertTransferAsync(me.TenantId, id, "RETURN", null, wh, a.ProjectId, to, null, me.UserId);
            }
            await audit.WriteAsync("RETURN", "eqp.Equipment", id, new { row.Condition, a.ProjectId }, new { condition, to });
        });
        return await LoadAsync(id);
    }

    /// <summary>BUG-07(E): starts the planned assignment once its date has come and the equipment is available (from the later of the planned date
    /// and the last return).</summary>
    public async Task<EquipmentDetail> StartPlannedAsync(long id)
    {
        await ManageAsync(id);
        var p = await repo.PlannedAssignmentAsync(id) ?? throw new BusinessRuleException("EQUIPMENT_NOT_PLANNED", "Thiết bị không có kế hoạch điều động.");
        await ProjectAsync(p.ProjectId, requireOpen: true);
        if (p.FromDate > clock.Today)
            throw new BusinessRuleException("ASSIGNMENT_NOT_DUE", $"Kế hoạch điều động bắt đầu từ {p.FromDate:dd/MM/yyyy} – chưa đến ngày.");
        await db.InTransactionAsync(() => StartCoreAsync(id, p));
        return await LoadAsync(id);
    }

    private async Task StartCoreAsync(long id, ActiveAssignment p)
    {
        var locked = (await repo.RowAsync(me.TenantId, me.CompanyId, id, forUpdate: true))!;
        if (locked.Condition != "AVAILABLE") throw new BusinessRuleException("EQUIPMENT_NOT_AVAILABLE", "Thiết bị không ở tình trạng sẵn sàng.");
        var from = await repo.LastReturnDateAsync(id) is { } last && last > p.FromDate ? last : p.FromDate;
        if (!await repo.StartAssignmentAsync(p.Id, from, me.UserId)) throw new ConflictException("Kế hoạch điều động vừa thay đổi.", "CONCURRENCY_CONFLICT");
        await repo.SetStateAsync(id, "IN_USE", locked.Status, p.ProjectId, me.UserId);
        await repo.SetWarehouseAsync(id, null, me.UserId);
        await audit.WriteAsync("ASSIGN", "eqp.Equipment", id, new { locked.Condition }, new { assignmentId = p.Id, p.ProjectId, from, planned = p.FromDate });
    }

    public async Task<EquipmentDetail> CancelPlannedAsync(long id)
    {
        await ManageAsync(id);
        var p = await repo.PlannedAssignmentAsync(id) ?? throw new BusinessRuleException("EQUIPMENT_NOT_PLANNED", "Thiết bị không có kế hoạch điều động.");
        await authz.EnsureProjectAccessAsync(p.ProjectId, Permissions.Equipment.Manage);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.DeletePlannedAssignmentAsync(p.Id)) throw new ConflictException("Kế hoạch điều động vừa thay đổi.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("CANCEL_PLAN_ASSIGN", "eqp.Equipment", id, new { assignmentId = p.Id, p.ProjectId, p.FromDate }, null);
        });
        return await LoadAsync(id);
    }

    /// <summary>
    /// M-20: charges the daily rate of the active assignment for the days not yet charged up to <see cref="ChargeRateInput.ToDate"/> (period close,
    /// e.g. month end). The return charges the rest. Each day is charged once; an assignment without a rate (or made before V103) charges nothing.
    /// </summary>
    public async Task<EquipmentDetail> ChargeRateAsync(long id, ChargeRateInput input)
    {
        var row = await ManageAsync(id);
        var a = await repo.ActiveAssignmentAsync(id) ?? throw new BusinessRuleException("EQUIPMENT_NOT_ASSIGNED", "Thiết bị không đang điều động.");
        await authz.EnsureProjectAccessAsync(a.ProjectId, Permissions.Equipment.Manage);
        var to = input.ToDate ?? clock.Today;
        if (to > clock.Today) throw ValidationException.For("toDate", "Ngày chốt không được ở tương lai.");
        if (to < a.FromDate) throw ValidationException.For("toDate", "Ngày chốt phải từ ngày điều động.");
        await db.InTransactionAsync(async () =>
        {
            await repo.RowAsync(me.TenantId, me.CompanyId, id, forUpdate: true);
            await ChargeThroughAsync(row.EquipmentCode, a.Id, to);
        });
        return await LoadAsync(id);
    }

    /// <summary>Days from the day after the last charge (or the assignment start) to <paramref name="to"/> × daily rate → one RENTAL operating cost,
    /// posted INCURRED on the project (source EQUIPMENT, through the cost gates) on <paramref name="to"/>. Nothing when already charged.</summary>
    /// <remarks>W2-01 (D2-5): refused (EQUIPMENT_RENTAL_DUPLICATE) while a manual RENTAL cost of the equipment on the project, not reversed, falls in
    /// the days to charge – the same rent would be counted twice; the manual entry is reversed first (or the charge stops the day before).</remarks>
    private async Task<bool> ChargeThroughAsync(string equipmentCode, long assignmentId, DateOnly to)
    {
        var a = await repo.ChargeableAsync(assignmentId);
        if (a is null || !a.ChargeDailyRate || a.DailyRate <= 0) return false;
        var start = a.ChargedThrough is { } c ? c.AddDays(1) : a.FromDate;
        if (to < start) return false;
        if ((await repo.ManualRentalDatesAsync(a.EquipmentId, a.ProjectId, start, to)).FirstOrDefault() is { DayNumber: > 0 } manual)
            throw new BusinessRuleException("EQUIPMENT_RENTAL_DUPLICATE",
                $"{equipmentCode}: đã có chi phí thuê (RENTAL) nhập tay ngày {manual:dd/MM/yyyy} trong khoảng {start:dd/MM/yyyy} – {to:dd/MM/yyyy} – tính thêm đơn giá ngày "
                + "sẽ trùng chi phí thuê. Đảo khoản nhập tay trước, hoặc chốt đơn giá ngày đến trước ngày đó.");
        var days = to.DayNumber - start.DayNumber + 1;
        var amount = a.DailyRate * days;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var description = $"Đơn giá ngày {a.DailyRate.ToString("#,0.##", inv)} × {days} ngày ({start:dd/MM/yyyy} – {to:dd/MM/yyyy})";
        // BAD-020: on the assignment's WBS while it can take cost; otherwise "not allocated" as before (a return must never be stuck on its WBS)
        var wbs = await repo.AssignmentCostWbsAsync(a.Id);
        var cid = await repo.InsertRateChargeAsync(me.TenantId, a.EquipmentId, a.ProjectId, a.Id, start, to, amount, description, me.UserId);
        await ledger.PostAtAsync(me.TenantId, me.CompanyId, to, [new LedgerPosting(a.ProjectId, Ledger.Cost, Ledger.Incurred, null, null, amount,
            Ledger.SourceEquipment, cid, cid, $"{equipmentCode}: RENTAL – {description}", WbsItemId: wbs)]);
        await audit.WriteAsync("CHARGE_RATE", "eqp.OperatingCost", cid, null, new { assignmentId, start, to, days, a.DailyRate, amount, wbsItemId = wbs });
        return true;
    }

    // ------------------------------------------------------------------ W2-01: background job (system actor)

    /// <summary>Last day of the month before <paramref name="today"/> – the period the job closes the daily rate to.</summary>
    public static DateOnly PreviousMonthEnd(DateOnly today) => new DateOnly(today.Year, today.Month, 1).AddDays(-1);

    private void EnsureSystem(bool company)
    {
        if (!system.Active || system.UserId != 0 || (company && system.TenantId == 0))
            throw new ForbiddenException("Chỉ tác vụ nền của hệ thống được chạy tác vụ chi phí thiết bị định kỳ.");
    }

    /// <summary>Companies with a planned assignment due, or an active daily-rate assignment not charged to the previous month end.</summary>
    public Task<IReadOnlyList<(long TenantId, long CompanyId)>> ScheduledCompaniesAsync()
    {
        EnsureSystem(company: false);
        return repo.ScheduledCompaniesAsync(clock.Today, PreviousMonthEnd(clock.Today));
    }

    /// <summary>
    /// W2-01: for the system actor's company – starts the planned assignments whose date has come (same rules as "Bắt đầu": equipment available,
    /// project open), then charges the daily rate of active assignments up to the end of the previous month (same as "Ghi chi phí đến nay" with that
    /// date: idempotent, through the period / settlement gates). Each assignment is its own transaction: one refused (equipment busy, period closed,
    /// settled, manual rental on those days…) is listed in <see cref="EquipmentJobResult.Skipped"/> and left for a person. A session application lock
    /// per company keeps two runs (several app instances) from working at the same time.
    /// </summary>
    public async Task<EquipmentJobResult> RunScheduledAsync()
    {
        EnsureSystem(company: true);
        if (!await repo.TryJobLockAsync(me.TenantId, me.CompanyId)) return new EquipmentJobResult(0, 0, [], Locked: true);
        try
        {
            var today = clock.Today;
            var to = PreviousMonthEnd(today);
            int started = 0, charged = 0;
            var skipped = new List<string>();
            foreach (var s in await repo.DuePlannedAsync(me.TenantId, me.CompanyId, today))
            {
                try
                {
                    if (await repo.PlannedAssignmentAsync(s.EquipmentId) is not { } p || p.Id != s.AssignmentId || p.FromDate > today) continue;
                    if (await repo.ProjectStatusAsync(me.TenantId, me.CompanyId, p.ProjectId) is not (ProjectStatus.Planning or ProjectStatus.Active))
                        throw new BusinessRuleException("PROJECT_NOT_OPEN", "Dự án không ở trạng thái nhận thiết bị.");
                    await db.InTransactionAsync(() => StartCoreAsync(s.EquipmentId, p));
                    started++;
                }
                catch (AppException ex) { skipped.Add($"{s.EquipmentCode} – bắt đầu điều động: {ex.Message}"); }
            }
            foreach (var s in await repo.ChargeDueAsync(me.TenantId, me.CompanyId, to))
            {
                try
                {
                    var done = await db.InTransactionAsync(async () =>
                    {
                        await repo.RowAsync(me.TenantId, me.CompanyId, s.EquipmentId, forUpdate: true);
                        return await ChargeThroughAsync(s.EquipmentCode, s.AssignmentId, to);
                    });
                    if (done) charged++;
                }
                catch (AppException ex) { skipped.Add($"{s.EquipmentCode} – chốt đơn giá ngày đến {to:dd/MM/yyyy}: {ex.Message}"); }
            }
            return new EquipmentJobResult(started, charged, skipped);
        }
        finally { await repo.ReleaseJobLockAsync(me.TenantId, me.CompanyId); }
    }

    public async Task<EquipmentDetail> LogUsageAsync(long id, UsageInput input)
    {
        await ManageAsync(id);
        var a = await repo.ActiveAssignmentAsync(id) ?? throw new BusinessRuleException("EQUIPMENT_NOT_ASSIGNED", "Chỉ ghi nhật ký máy khi thiết bị đang điều động.");
        await authz.EnsureProjectAccessAsync(a.ProjectId, Permissions.Equipment.Manage);
        var date = input.UsageDate ?? clock.Today;
        if (date > clock.Today || date < a.FromDate) throw ValidationException.For("usageDate", "Ngày phải trong thời gian điều động và không ở tương lai.");
        if (input.Hours is < 0 or > 24) throw ValidationException.For("hours", "Số giờ máy phải từ 0 đến 24.");
        if (input.FuelLiters is < 0 or > 100000) throw ValidationException.For("fuelLiters", "Nhiên liệu không hợp lệ.");
        var clean = input with { OperatorName = AdminService.Optional(input.OperatorName, "operatorName", 150), Note = AdminService.Optional(input.Note, "note", 500) };
        await db.InTransactionAsync(async () =>
        {
            if (await repo.UsageExistsAsync(id, a.ProjectId, date)) throw new ConflictException($"Đã có nhật ký máy ngày {date:dd/MM/yyyy}.", "DUPLICATE_USAGE");
            await repo.InsertUsageAsync(me.TenantId, id, a.ProjectId, date, clean, me.UserId);
            await audit.WriteAsync("USAGE", "eqp.Equipment", id, null, clean with { UsageDate = date });
        });
        return await LoadAsync(id);
    }

    public async Task<EquipmentDetail> PlanMaintenanceAsync(long id, MaintenanceInput input)
    {
        var row = await ManageAsync(id);
        if (row.Status != "ACTIVE") throw new BusinessRuleException("EQUIPMENT_DISPOSED", "Thiết bị đã thanh lý.");
        if (!EquipmentValues.MaintenanceTypes.Contains(input.MaintenanceType)) throw ValidationException.For("maintenanceType", "Loại bảo dưỡng không hợp lệ.");
        if (input.Cost is < 0) throw ValidationException.For("cost", "Chi phí không được âm.");
        if (input.VendorPartnerId is { } v && !await repo.PartnerExistsAsync(me.TenantId, v)) throw ValidationException.For("vendorPartnerId", "Đơn vị bảo dưỡng không tồn tại.");
        var clean = input with { Description = AdminService.Optional(input.Description, "description", 2000) };
        await db.InTransactionAsync(async () =>
        {
            var mid = await repo.InsertMaintenanceAsync(me.TenantId, id, row.CurrentProjectId, clean, me.UserId);
            await audit.WriteAsync("PLAN_MAINTENANCE", "eqp.Maintenance", mid, null, clean);
        });
        return await LoadAsync(id);
    }

    public async Task<EquipmentDetail> CompleteMaintenanceAsync(long maintenanceId, CompleteMaintenanceInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Equipment.Manage);
        var m = await repo.MaintenanceAsync(me.TenantId, maintenanceId) ?? throw new NotFoundException("Bảo dưỡng", maintenanceId);
        await ManageAsync(m.EquipmentId);
        if (m.Status != "PLANNED") throw new BusinessRuleException("INVALID_STATUS", "Lịch bảo dưỡng đã kết thúc.");
        var performed = input.PerformedDate ?? clock.Today;
        if (performed > clock.Today) throw ValidationException.For("performedDate", "Ngày thực hiện không được ở tương lai.");
        if (input.Cost is < 0) throw ValidationException.For("cost", "Chi phí không được âm.");
        if (input.MeterReading is < 0) throw ValidationException.For("meterReading", "Chỉ số đồng hồ không được âm.");
        var row = (await repo.RowAsync(me.TenantId, me.CompanyId, m.EquipmentId))!;
        // D2-2: the cost goes to the project the equipment works on that day; none → general cost kept on the maintenance only
        var projectId = await repo.AssignedProjectOnAsync(m.EquipmentId, performed);
        if (projectId is { } pid && (input.Cost ?? (await repo.MaintenanceCostAsync(maintenanceId))?.Cost) > 0)
            await authz.EnsureProjectAccessAsync(pid, Permissions.Equipment.Manage);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetMaintenanceAsync(maintenanceId, "DONE", performed, input.Cost, input.MeterReading, AdminService.Optional(input.Description, "description", 2000), me.UserId))
                throw new ConflictException("Lịch bảo dưỡng vừa thay đổi.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("COMPLETE", "eqp.Maintenance", maintenanceId, new { m.Status }, input);
            if (projectId is { } p && await repo.MaintenanceCostAsync(maintenanceId) is { Cost: > 0 } mc)
                await PostMaintenanceCostAsync(row.EquipmentCode, m.EquipmentId, p, maintenanceId, performed, mc);
        });
        return await LoadAsync(m.EquipmentId);
    }

    private static readonly Dictionary<string, string> MaintenanceLabels = new()
    {
        ["PREVENTIVE"] = "bảo dưỡng định kỳ", ["REPAIR"] = "sửa chữa", ["INSPECTION"] = "kiểm định",
    };

    /// <summary>
    /// W2-01 (D9, decision D2-2): the cost of a completed maintenance becomes one REPAIR operating cost of the project (INCURRED, source EQUIPMENT) dated
    /// the completion day – once per maintenance (unique MaintenanceId, V109), through the closed-period and settlement gates like any equipment cost.
    /// Corrected by reversing that cost ("Đảo chi phí"); a completed maintenance cannot be cancelled.
    /// </summary>
    private async Task PostMaintenanceCostAsync(string equipmentCode, long equipmentId, long projectId, long maintenanceId, DateOnly date, MaintenanceCost mc)
    {
        var text = $"Phiếu bảo dưỡng #{maintenanceId} ({MaintenanceLabels.GetValueOrDefault(mc.MaintenanceType, mc.MaintenanceType)})"
                   + (string.IsNullOrWhiteSpace(mc.Description) ? "" : ": " + mc.Description);
        if (text.Length > 500) text = text[..500];
        var wbs = await repo.AssignmentCostWbsOnAsync(equipmentId, projectId, date); // BAD-020: the WBS of the assignment covering the day
        var cid = await repo.InsertMaintenanceCostAsync(me.TenantId, equipmentId, projectId, maintenanceId, date, mc.Cost, text, me.UserId);
        await ledger.PostAtAsync(me.TenantId, me.CompanyId, date, [new LedgerPosting(projectId, Ledger.Cost, Ledger.Incurred, null, null, mc.Cost,
            Ledger.SourceEquipment, cid, cid, $"{equipmentCode}: REPAIR – {text}", WbsItemId: wbs)]);
        await audit.WriteAsync("MAINTENANCE_COST", "eqp.OperatingCost", cid, null, new { maintenanceId, projectId, date, mc.Cost, wbsItemId = wbs });
    }

    public async Task<EquipmentDetail> CancelMaintenanceAsync(long maintenanceId)
    {
        await authz.EnsurePermissionAsync(Permissions.Equipment.Manage);
        var m = await repo.MaintenanceAsync(me.TenantId, maintenanceId) ?? throw new NotFoundException("Bảo dưỡng", maintenanceId);
        await ManageAsync(m.EquipmentId);
        if (m.Status != "PLANNED") throw new BusinessRuleException("INVALID_STATUS", "Lịch bảo dưỡng đã kết thúc.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetMaintenanceAsync(maintenanceId, "CANCELLED", null, null, null, null, me.UserId))
                throw new ConflictException("Lịch bảo dưỡng vừa thay đổi.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("CANCEL", "eqp.Maintenance", maintenanceId, new { m.Status }, new { Status = "CANCELLED" });
        });
        return await LoadAsync(m.EquipmentId);
    }

    /// <summary>Operating cost of a project the equipment worked on (assigned on that date); posted to the project ledger as INCURRED.</summary>
    public async Task<EquipmentDetail> AddCostAsync(long id, OperatingCostInput input)
    {
        var row = await ManageAsync(id);
        var projectId = input.ProjectId ?? row.CurrentProjectId ?? throw ValidationException.For("projectId", "Chọn dự án chịu chi phí.");
        await ProjectAsync(projectId, requireOpen: false);
        // Đợt 2 (D2-3): a closed or cancelled project takes no new cost (as labour costs); completed / on-hold projects still take late costs
        if (await repo.ProjectStatusAsync(me.TenantId, me.CompanyId, projectId) is ProjectStatus.Closed or ProjectStatus.Cancelled)
            throw new BusinessRuleException("PROJECT_NOT_OPEN", "Dự án đã đóng hoặc đã hủy – không ghi thêm chi phí thiết bị.");
        if (!EquipmentValues.CostTypes.Contains(input.CostType)) throw ValidationException.For("costType", "Loại chi phí không hợp lệ.");
        if (input.Amount <= 0) throw ValidationException.For("amount", "Số tiền phải > 0.");
        var date = input.CostDate ?? clock.Today;
        if (date > clock.Today) throw ValidationException.For("costDate", "Ngày chi phí không được ở tương lai.");
        if (!await repo.AssignedOnAsync(id, projectId, date))
            throw ValidationException.For("costDate", "Thiết bị không điều động cho dự án này vào ngày chi phí.");
        // W2-01: optional WBS item / cost code; BAD-020: none given → the WBS of the assignment covering the day (if it can still take cost)
        if (input.WbsItemId is { } wbs && !await repo.WbsActiveInProjectAsync(projectId, wbs))
            throw ValidationException.For("wbsItemId", "Hạng mục WBS không thuộc dự án hoặc đang ngừng sử dụng.");
        if (input.CostCodeId is { } code && !await repo.CostCodeUsableAsync(me.TenantId, code))
            throw ValidationException.For("costCodeId", "Mã chi phí không hợp lệ.");
        var clean = input with
        {
            ProjectId = projectId, CostDate = date, Description = AdminService.Optional(input.Description, "description", 500),
            WbsItemId = input.WbsItemId ?? await repo.AssignmentCostWbsOnAsync(id, projectId, date),
        };
        var warnings = new List<string>();
        await db.InTransactionAsync(async () =>
        {
            // the equipment row lock serialises costs and daily-rate charges of the machine (duplicate checks below)
            await repo.RowAsync(me.TenantId, me.CompanyId, id, forUpdate: true);
            warnings.AddRange(await DuplicateCheckAsync(id, projectId, date, clean));
            var cid = await repo.InsertCostAsync(me.TenantId, id, projectId, date, clean, me.UserId);
            await ledger.PostAtAsync(me.TenantId, me.CompanyId, date, [new LedgerPosting(projectId, Ledger.Cost, Ledger.Incurred, clean.CostCodeId, null, input.Amount,
                Ledger.SourceEquipment, cid, cid, $"{row.EquipmentCode}: {input.CostType}{(clean.Description is null ? "" : " – " + clean.Description)}",
                WbsItemId: clean.WbsItemId)]);
            await audit.WriteAsync("ADD_COST", "eqp.OperatingCost", cid, null, clean);
        });
        return await LoadAsync(id) with { Warnings = warnings };
    }

    /// <summary>
    /// W2-01 (D2 / D3, decision D2-5): duplicates certain on the same equipment, project and day are refused – RENTAL on a day the daily rate of an
    /// assignment of the project charges (or will charge at the period close / return; a day whose charge was reversed is free again); FUEL of the same
    /// amount already recorded that day. Possible duplicates are returned as warnings: another FUEL amount that day, a fuel expense request of the
    /// project for that day (it names no equipment), a RENTAL of equipment linked to a rental contract (its acceptances also post the rent). Litres in the
    /// usage log are not valued, so they are not compared.
    /// </summary>
    private async Task<List<string>> DuplicateCheckAsync(long equipmentId, long projectId, DateOnly date, OperatingCostInput i)
    {
        var warnings = new List<string>();
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (i.CostType == "RENTAL")
        {
            if (await repo.RateCoverageAsync(equipmentId, projectId, date) is { } rc)
                throw new BusinessRuleException("EQUIPMENT_RENTAL_DUPLICATE",
                    $"Ngày {date:dd/MM/yyyy} thuộc lệnh điều động từ {rc.FromDate:dd/MM/yyyy} có đơn giá ngày {rc.DailyRate.ToString("#,0.##", inv)} – chi phí thuê "
                    + "ngày này do hệ thống tính theo đơn giá ngày (chốt kỳ / thu hồi), không nhập tay. Muốn nhập tay thì đảo khoản đơn giá ngày của khoảng đó trước.");
            if (await repo.RentalContractNoAsync(equipmentId) is { } contractNo)
                warnings.Add($"Thiết bị gắn hợp đồng thuê {contractNo}: chi phí thuê nghiệm thu theo hợp đồng cũng ghi vào chi phí dự án – kiểm tra để không ghi hai lần.");
        }
        else if (i.CostType == "FUEL")
        {
            var same = await repo.SameDayCostsAsync(equipmentId, projectId, date, "FUEL");
            if (same.Contains(i.Amount))
                throw new BusinessRuleException("DUPLICATE_EQUIPMENT_COST",
                    $"Đã có khoản nhiên liệu {i.Amount.ToString("#,0.##", inv)} ngày {date:dd/MM/yyyy} của thiết bị này ở dự án – không ghi trùng. "
                    + "Nếu là lần cấp thứ hai cùng số tiền, đảo khoản cũ rồi ghi một khoản tổng.");
            if (same.Count > 0)
                warnings.Add($"Ngày {date:dd/MM/yyyy} đã có {same.Count} khoản nhiên liệu khác của thiết bị này ở dự án (tổng {same.Sum().ToString("#,0.##", inv)}) – kiểm tra trùng.");
            if (await repo.FuelExpenseCountAsync(me.TenantId, projectId, date) is > 0 and var n)
                warnings.Add($"Dự án có {n} đề nghị thanh toán chi phí nhiên liệu ngày {date:dd/MM/yyyy} – nếu là cùng một khoản thì chỉ ghi một nơi (đề nghị thanh toán cũng ghi chi phí dự án).");
        }
        return warnings;
    }

    public async Task<EquipmentDetail> ReverseCostAsync(long costId, ReasonInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Equipment.Manage);
        var reason = AdminService.Required(input.Reason, "reason", 500);
        var c = await repo.CostAsync(me.TenantId, costId) ?? throw new NotFoundException("Chi phí thiết bị", costId);
        await ManageAsync(c.EquipmentId);
        await authz.EnsureProjectAccessAsync(c.ProjectId, Permissions.Equipment.Manage);
        if (c.Reversed) throw new BusinessRuleException("ALREADY_REVERSED", "Chi phí đã được đảo.");
        await db.InTransactionAsync(async () =>
        {
            if (await ledger.ReverseAsync(me.CompanyId, Ledger.SourceEquipment, costId, $"Đảo chi phí thiết bị: {reason}") == 0)
                throw new ConflictException("Chi phí đã được đảo.", "ALREADY_REVERSED");
            await audit.WriteAsync("REVERSE", "eqp.OperatingCost", costId, null, new { reason });
        });
        return await LoadAsync(c.EquipmentId);
    }

    private async Task<EquipmentRow> ManageAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Equipment.Manage);
        var row = await repo.RowAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Thiết bị", id);
        if (row.Status != "ACTIVE") throw new BusinessRuleException("EQUIPMENT_DISPOSED", "Thiết bị đã thanh lý.");
        if (row.CurrentProjectId is { } p) await authz.EnsureProjectAccessAsync(p, Permissions.Equipment.Manage);
        return row;
    }

    private async Task ProjectAsync(long projectId, bool requireOpen)
    {
        var st = await repo.ProjectStatusAsync(me.TenantId, me.CompanyId, projectId) ?? throw new NotFoundException("Dự án", projectId);
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Equipment.Manage);
        if (requireOpen && st is not (ProjectStatus.Planning or ProjectStatus.Active))
            throw new BusinessRuleException("PROJECT_NOT_OPEN", "Dự án không ở trạng thái nhận thiết bị.");
    }

    private async Task WarehouseCheckAsync(long warehouseId)
    {
        var w = await repo.WarehouseAsync(me.TenantId, me.CompanyId, warehouseId) ?? throw ValidationException.For("warehouseId", "Kho không tồn tại.");
        if (w.Status != "ACTIVE") throw ValidationException.For("warehouseId", "Kho đã đóng.");
        if (w.ProjectId is { } p) await authz.EnsureProjectAccessAsync(p, Permissions.Equipment.Manage);
    }

    private async Task<EquipmentInput> ValidateAsync(EquipmentInput i)
    {
        if (!EquipmentValues.Types.Contains(i.EquipmentType)) throw ValidationException.For("equipmentType", "Loại thiết bị không hợp lệ.");
        if (!EquipmentValues.Ownership.Contains(i.OwnershipType)) throw ValidationException.For("ownershipType", "Hình thức sở hữu không hợp lệ.");
        if (i.OwnershipType != "OWNED" && i.OwnerPartnerId is null) throw ValidationException.For("ownerPartnerId", "Thiết bị thuê phải có đơn vị cho thuê.");
        if (i.OwnerPartnerId is { } p && !await repo.PartnerExistsAsync(me.TenantId, p)) throw ValidationException.For("ownerPartnerId", "Đối tác không tồn tại.");
        if (i.PurchaseCost is < 0) throw ValidationException.For("purchaseCost", "Nguyên giá không được âm.");
        if (i.ResidualValue is < 0) throw ValidationException.For("residualValue", "Giá trị còn lại không được âm.");
        if (i.ResidualValue > (i.PurchaseCost ?? 0) && i.PurchaseCost is not null) throw ValidationException.For("residualValue", "Giá trị thu hồi không vượt nguyên giá.");
        if (i.UsefulLifeMonths is <= 0 or > 1200) throw ValidationException.For("usefulLifeMonths", "Thời gian sử dụng không hợp lệ.");
        if (i.PurchaseDate is { } d && d > clock.Today) throw ValidationException.For("purchaseDate", "Ngày mua không được ở tương lai.");
        if (i.DepreciationMethod is { } dm)
        {
            if (!EquipmentValues.DepreciationMethods.Contains(dm)) throw ValidationException.For("depreciationMethod", "Phương pháp khấu hao không hợp lệ.");
            if (dm == "UNITS" && i.TotalUnits is not > 0)
                throw ValidationException.For("totalUnits", "Khấu hao theo sản lượng cần tổng sản lượng (giờ máy) theo thiết kế lớn hơn 0.");
            if (i.TotalUnits is { } tu && (tu <= 0 || tu > 10_000_000m || decimal.Round(tu, 2) != tu))
                throw ValidationException.For("totalUnits", "Tổng sản lượng không hợp lệ.");
            if (dm != "UNITS" && i.TotalUnits is not null) i = i with { TotalUnits = null };
        }
        else if (i.TotalUnits is not null) throw ValidationException.For("depreciationMethod", "Chọn phương pháp khấu hao theo sản lượng khi nhập tổng sản lượng.");
        if (i.ContractId is { } cid)
        {
            await authz.EnsurePermissionAsync(Permissions.Contract.View);
            var c = await repo.ContractAsync(me.TenantId, me.CompanyId, cid) ?? throw ValidationException.For("contractId", "Hợp đồng không tồn tại.");
            await authz.EnsureProjectAccessAsync(c.ProjectId, Permissions.Contract.View);
            if (c.Status == ContractStatus.Cancelled) throw ValidationException.For("contractId", "Hợp đồng đã hủy.");
            if (i.OwnershipType == "OWNED" && c.ContractType != "SUPPLY")
                throw ValidationException.For("contractId", "Tài sản tự có gắn với hợp đồng cung cấp (mua thiết bị).");
            if (i.OwnershipType != "OWNED" && (c.ContractType != "EQUIPMENT_RENTAL" || c.PartnerId != i.OwnerPartnerId))
                throw ValidationException.For("contractId", "Thiết bị thuê gắn với hợp đồng thuê thiết bị của chính bên cho thuê.");
        }
        var code = AdminService.Optional(i.EquipmentCode, "equipmentCode", 50)?.ToUpperInvariant();
        if (code is not null && !System.Text.RegularExpressions.Regex.IsMatch(code, "^[A-Z0-9][A-Z0-9._-]*$"))
            throw ValidationException.For("equipmentCode", "Mã thiết bị chỉ gồm chữ, số, dấu chấm, gạch.");
        return i with
        {
            EquipmentCode = code, EquipmentName = AdminService.Required(i.EquipmentName, "equipmentName"), Model = AdminService.Optional(i.Model, "model", 100),
            SerialNo = AdminService.Optional(i.SerialNo, "serialNo", 100), PlateNo = AdminService.Optional(i.PlateNo, "plateNo", 30),
            OwnerPartnerId = i.OwnershipType == "OWNED" ? null : i.OwnerPartnerId,
        };
    }
}
