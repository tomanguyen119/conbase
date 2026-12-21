using Conbase.Application.Abstractions;
using Conbase.Application.Equipment;
using Conbase.Infrastructure.Data;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class EquipmentRepository(IDbSession db) : RepositoryBase(db), IEquipmentRepository
{
    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["equipmentCode"] = "e.EquipmentCode", ["equipmentName"] = "e.EquipmentName", ["equipmentType"] = "e.EquipmentType", ["condition"] = "e.Condition",
    };

    private const string Reversed = "CAST(CASE WHEN EXISTS (SELECT 1 FROM fin.ProjectLedger r WHERE r.SourceType = N'EQUIPMENT' AND r.SourceId = c.Id AND r.ReversalOfId IS NOT NULL) THEN 1 ELSE 0 END AS bit)";

    public async Task<PagedResult<EquipmentListItem>> ListAsync(long tenantId, long companyId, EquipmentQuery q)
    {
        const string where = """
            e.TenantId = @tenantId AND e.CompanyId = @companyId AND e.IsDeleted = 0
            AND (@type IS NULL OR e.EquipmentType = @type) AND (@condition IS NULL OR e.Condition = @condition) AND (@status IS NULL OR e.Status = @status)
            AND (@projectId IS NULL OR e.CurrentProjectId = @projectId) AND (@warehouseId IS NULL OR e.CurrentWarehouseId = @warehouseId)
            AND (@contractId IS NULL OR e.ContractId = @contractId)
            AND (@search IS NULL OR e.EquipmentCode LIKE @search OR e.EquipmentName LIKE @search OR e.PlateNo LIKE @search OR e.SerialNo LIKE @search)
            """;
        const string from = """
            FROM eqp.Equipment e LEFT JOIN core.Partner pa ON pa.Id = e.OwnerPartnerId LEFT JOIN prj.Project p ON p.Id = e.CurrentProjectId
                 LEFT JOIN inv.Warehouse w ON w.Id = e.CurrentWarehouseId LEFT JOIN ctr.Contract ct ON ct.Id = e.ContractId
            """;
        var p = new { tenantId, companyId, type = q.EquipmentType, condition = q.Condition, status = q.Status, projectId = q.ProjectId, warehouseId = q.WarehouseId,
            contractId = q.ContractId, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort) ? "e.Status, e.EquipmentCode" : q.ResolveSort(Sorts, "e.Id");
        var items = await QueryAsync<EquipmentListItem>($"""
            SELECT e.Id, e.EquipmentCode, e.EquipmentName, e.EquipmentType, e.Model, e.PlateNo, e.OwnershipType, pa.PartnerName AS OwnerName, e.CurrentProjectId,
                   p.ProjectCode AS CurrentProjectCode, p.ProjectName AS CurrentProjectName, e.Condition, e.Status, e.CurrentWarehouseId,
                   w.WarehouseName AS CurrentWarehouseName, ct.ContractNo
            {from} WHERE {where} ORDER BY {order}, e.Id OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<EquipmentListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<EquipmentRow?> RowAsync(long tenantId, long companyId, long id, bool forUpdate = false) =>
        FirstAsync<EquipmentRow?>($"""
            SELECT Id, EquipmentCode, Condition, Status, CurrentProjectId, OwnershipType, CurrentWarehouseId, PurchaseDate, PurchaseCost, UsefulLifeMonths,
                   ResidualValue, OwnerPartnerId, DepreciationMethod, TotalUnits,
                   ISNULL((SELECT SUM(u.Hours) FROM eqp.UsageLog u WHERE u.EquipmentId = eqp.Equipment.Id), 0) AS UsedUnits
            FROM eqp.Equipment {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")}
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND IsDeleted = 0
            """, new { tenantId, companyId, id });

    private sealed record Head(long Id, string EquipmentCode, string EquipmentName, string EquipmentType, string? Model, string? SerialNo, string? PlateNo,
        string OwnershipType, long? OwnerPartnerId, string? OwnerName, DateOnly? PurchaseDate, decimal PurchaseCost, int? UsefulLifeMonths, decimal ResidualValue,
        long? CurrentProjectId, string? CurrentProjectCode, string? CurrentProjectName, string Condition, string Status, string RowVersion, decimal TotalHours,
        decimal TotalOperatingCost, long? CurrentWarehouseId, string? CurrentWarehouseCode, string? CurrentWarehouseName, long? ContractId, string? ContractNo,
        string? ContractName, string? ContractType, string DepreciationMethod, decimal? TotalUnits);

    public async Task<EquipmentDetail?> GetAsync(long tenantId, long id)
    {
        using var g = await MultiAsync($"""
            SELECT e.Id, e.EquipmentCode, e.EquipmentName, e.EquipmentType, e.Model, e.SerialNo, e.PlateNo, e.OwnershipType, e.OwnerPartnerId,
                   pa.PartnerName AS OwnerName, e.PurchaseDate, e.PurchaseCost, e.UsefulLifeMonths, e.ResidualValue, e.CurrentProjectId,
                   p.ProjectCode AS CurrentProjectCode, p.ProjectName AS CurrentProjectName, e.Condition, e.Status, {RowVersionB64("e.RowVersion")} AS RowVersion,
                   ISNULL((SELECT SUM(u.Hours) FROM eqp.UsageLog u WHERE u.EquipmentId = e.Id), 0) AS TotalHours,
                   ISNULL((SELECT SUM(c.Amount) FROM eqp.OperatingCost c WHERE c.EquipmentId = e.Id AND {Reversed} = 0), 0) AS TotalOperatingCost,
                   e.CurrentWarehouseId, w.WarehouseCode AS CurrentWarehouseCode, w.WarehouseName AS CurrentWarehouseName, e.ContractId, ct.ContractNo,
                   ct.ContractName, ct.ContractType, e.DepreciationMethod, e.TotalUnits
            FROM eqp.Equipment e LEFT JOIN core.Partner pa ON pa.Id = e.OwnerPartnerId LEFT JOIN prj.Project p ON p.Id = e.CurrentProjectId
                 LEFT JOIN inv.Warehouse w ON w.Id = e.CurrentWarehouseId LEFT JOIN ctr.Contract ct ON ct.Id = e.ContractId
            WHERE e.TenantId = @tenantId AND e.Id = @id AND e.IsDeleted = 0;

            SELECT a.Id, a.ProjectId, p.ProjectCode, p.ProjectName, a.FromDate, a.ToDate, a.DailyRate, a.ResponsibleUserId, u.FullName AS ResponsibleName, a.Status,
                   a.WbsItemId, aw.WbsCode
            FROM eqp.Assignment a JOIN prj.Project p ON p.Id = a.ProjectId LEFT JOIN core.AppUser u ON u.Id = a.ResponsibleUserId
                 LEFT JOIN prj.WbsItem aw ON aw.Id = a.WbsItemId
            WHERE a.EquipmentId = @id ORDER BY a.FromDate DESC, a.Id DESC;

            SELECT m.Id, m.MaintenanceType, m.PlannedDate, m.PerformedDate, m.VendorPartnerId, pa.PartnerName AS VendorName, m.ProjectId, p.ProjectCode, m.Cost,
                   m.MeterReading, m.Description, m.Status
            FROM eqp.Maintenance m LEFT JOIN core.Partner pa ON pa.Id = m.VendorPartnerId LEFT JOIN prj.Project p ON p.Id = m.ProjectId
            WHERE m.EquipmentId = @id ORDER BY ISNULL(m.PerformedDate, m.PlannedDate) DESC, m.Id DESC;

            SELECT TOP 60 u.Id, u.ProjectId, p.ProjectCode, u.UsageDate, u.Hours, u.FuelLiters, u.OperatorName, u.Note
            FROM eqp.UsageLog u JOIN prj.Project p ON p.Id = u.ProjectId WHERE u.EquipmentId = @id ORDER BY u.UsageDate DESC, u.Id DESC;

            SELECT c.Id, c.ProjectId, p.ProjectCode, c.CostDate, c.CostType, c.Amount, c.Description, {Reversed} AS Reversed, c.CreatedAt, cu.FullName AS CreatedByName,
                   c.MaintenanceId, le.WbsItemId, wi.WbsCode, cc.CostCode
            FROM eqp.OperatingCost c JOIN prj.Project p ON p.Id = c.ProjectId LEFT JOIN core.AppUser cu ON cu.Id = c.CreatedBy
                 LEFT JOIN fin.ProjectLedger le ON le.Id = (SELECT TOP 1 x.Id FROM fin.ProjectLedger x
                                                          WHERE x.SourceType = N'EQUIPMENT' AND x.SourceId = c.Id AND x.ReversalOfId IS NULL ORDER BY x.Id)
                 LEFT JOIN prj.WbsItem wi ON wi.Id = le.WbsItemId LEFT JOIN est.CostCode cc ON cc.Id = le.CostCodeId
            WHERE c.EquipmentId = @id ORDER BY c.CostDate DESC, c.Id DESC;

            {TransferSelect} WHERE t.EquipmentId = @id ORDER BY t.TransferDate DESC, t.Id DESC;

            {DisposalSelect} WHERE d.EquipmentId = @id;
            """, new { tenantId, id });
        var h = await g.ReadFirstOrDefaultAsync<Head>();
        if (h is null) return null;
        var assignments = (await g.ReadAsync<AssignmentDto>()).ToList();
        var maintenance = (await g.ReadAsync<MaintenanceDto>()).ToList();
        var usage = (await g.ReadAsync<UsageDto>()).ToList();
        var costs = (await g.ReadAsync<OperatingCostDto>()).ToList();
        var transfers = (await g.ReadAsync<TransferDto>()).ToList();
        var disposal = await g.ReadFirstOrDefaultAsync<DisposalDto>();
        return new EquipmentDetail(h.Id, h.EquipmentCode, h.EquipmentName, h.EquipmentType, h.Model, h.SerialNo, h.PlateNo, h.OwnershipType, h.OwnerPartnerId,
            h.OwnerName, h.PurchaseDate, h.PurchaseCost, h.UsefulLifeMonths, h.ResidualValue, h.CurrentProjectId, h.CurrentProjectCode, h.CurrentProjectName,
            h.Condition, h.Status, h.RowVersion, h.TotalHours, h.TotalOperatingCost, assignments, maintenance, usage, costs, h.CurrentWarehouseId,
            h.CurrentWarehouseCode, h.CurrentWarehouseName, h.ContractId, h.ContractNo, h.ContractName, h.ContractType, transfers, disposal)
            { DepreciationMethod = h.DepreciationMethod, TotalUnits = h.TotalUnits };
    }

    private const string TransferSelect = """
        SELECT t.Id, t.TransferType, t.FromWarehouseId, fw.WarehouseName AS FromWarehouseName, t.ToWarehouseId, tw.WarehouseName AS ToWarehouseName,
               t.FromProjectId, fp.ProjectCode AS FromProjectCode, t.TransferDate, t.Note, t.CreatedAt, u.FullName AS CreatedByName
        FROM eqp.Transfer t JOIN inv.Warehouse tw ON tw.Id = t.ToWarehouseId LEFT JOIN inv.Warehouse fw ON fw.Id = t.FromWarehouseId
             LEFT JOIN prj.Project fp ON fp.Id = t.FromProjectId LEFT JOIN core.AppUser u ON u.Id = t.CreatedBy
        """;

    private const string DisposalSelect = """
        SELECT d.Id, d.DisposalNo, d.DisposalDate, d.Method, d.BuyerPartnerId, bp.PartnerName AS BuyerName, d.Proceeds, d.DisposalCost, d.OriginalCost,
               d.AccumulatedDepreciation, d.BookValue, d.GainLoss, d.Reason, d.Members, d.CreatedAt, u.FullName AS CreatedByName,
               ISNULL((SELECT SUM(v.Amount) FROM pay.CashVoucher v WHERE v.EquipmentDisposalId = d.Id AND v.Status = N'POSTED' AND v.Direction = N'IN'), 0) AS Collected,
               ISNULL((SELECT SUM(v.Amount) FROM pay.CashVoucher v WHERE v.EquipmentDisposalId = d.Id AND v.Status = N'POSTED' AND v.Direction = N'OUT'), 0) AS Paid
        FROM eqp.Disposal d LEFT JOIN core.Partner bp ON bp.Id = d.BuyerPartnerId LEFT JOIN core.AppUser u ON u.Id = d.CreatedBy
        """;

    public Task<ContractRef?> ContractAsync(long tenantId, long companyId, long id) =>
        FirstAsync<ContractRef?>("""
            SELECT Id, ContractType, PartnerId, ProjectId, Status FROM ctr.Contract
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND IsDeleted = 0
            """, new { tenantId, companyId, id });

    public Task<WarehouseRef?> WarehouseAsync(long tenantId, long companyId, long id) =>
        FirstAsync<WarehouseRef?>("SELECT Id, Status, ProjectId FROM inv.Warehouse WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND IsDeleted = 0",
            new { tenantId, companyId, id });

    public Task SetWarehouseAsync(long id, long? warehouseId, long userId) =>
        ExecAsync("UPDATE eqp.Equipment SET CurrentWarehouseId = @warehouseId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = NULLIF(@userId, 0) WHERE Id = @id",
            new { id, warehouseId, userId });

    public Task SetContractAsync(long id, long? contractId, long userId) =>
        ExecAsync("""
            UPDATE eqp.Equipment SET ContractId = @contractId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND (ContractId IS NULL AND @contractId IS NOT NULL OR ContractId IS NOT NULL AND @contractId IS NULL OR ContractId <> @contractId)
            """, new { id, contractId, userId });

    public Task InsertTransferAsync(long tenantId, long equipmentId, string type, long? fromWarehouseId, long toWarehouseId, long? fromProjectId, DateOnly date,
        string? note, long userId) =>
        ExecAsync("""
            INSERT eqp.Transfer(TenantId, EquipmentId, TransferType, FromWarehouseId, ToWarehouseId, FromProjectId, TransferDate, Note, CreatedBy)
            VALUES (@tenantId, @equipmentId, @type, @fromWarehouseId, @toWarehouseId, @fromProjectId, @date, @note, @userId)
            """, new { tenantId, equipmentId, type, fromWarehouseId, toWarehouseId, fromProjectId, date, note, userId });

    public Task<DateOnly?> LastMoveDateAsync(long equipmentId) =>
        FirstAsync<DateOnly?>("""
            SELECT MAX(d) FROM (SELECT MAX(TransferDate) d FROM eqp.Transfer WHERE EquipmentId = @equipmentId
                                UNION ALL SELECT MAX(ISNULL(ToDate, FromDate)) FROM eqp.Assignment WHERE EquipmentId = @equipmentId AND Status <> N'PLANNED') x
            """, new { equipmentId });

    public Task<long> InsertDisposalAsync(long tenantId, long companyId, long equipmentId, string no, DateOnly date, string method, long? buyerId, decimal proceeds,
        decimal cost, decimal originalCost, decimal accumulated, decimal bookValue, string reason, string? members, long userId) =>
        ScalarAsync<long>("""
            INSERT eqp.Disposal(TenantId, CompanyId, EquipmentId, DisposalNo, DisposalDate, Method, BuyerPartnerId, Proceeds, DisposalCost, OriginalCost,
                AccumulatedDepreciation, BookValue, Reason, Members, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @equipmentId, @no, @date, @method, @buyerId, @proceeds, @cost, @originalCost, @accumulated, @bookValue, @reason, @members, @userId)
            """, new { tenantId, companyId, equipmentId, no, date, method, buyerId, proceeds, cost, originalCost, accumulated, bookValue, reason, members, userId });

    private sealed record PrintHead(string CompanyName, string? CompanyAddress, string? CompanyTaxCode, string EquipmentCode, string EquipmentName,
        string EquipmentType, string? Model, string? SerialNo, string? PlateNo, DateOnly? PurchaseDate, int? UsefulLifeMonths, string? ContractNo);

    public async Task<DisposalPrintDto?> DisposalPrintAsync(long tenantId, long companyId, long equipmentId)
    {
        using var g = await MultiAsync($"""
            SELECT co.CompanyName, co.Address AS CompanyAddress, co.TaxCode AS CompanyTaxCode, e.EquipmentCode, e.EquipmentName, e.EquipmentType, e.Model,
                   e.SerialNo, e.PlateNo, e.PurchaseDate, e.UsefulLifeMonths, ct.ContractNo
            FROM eqp.Equipment e JOIN core.Company co ON co.Id = e.CompanyId LEFT JOIN ctr.Contract ct ON ct.Id = e.ContractId
            WHERE e.TenantId = @tenantId AND e.CompanyId = @companyId AND e.Id = @equipmentId AND e.IsDeleted = 0;

            {DisposalSelect} WHERE d.EquipmentId = @equipmentId AND d.TenantId = @tenantId;
            """, new { tenantId, companyId, equipmentId });
        var h = await g.ReadFirstOrDefaultAsync<PrintHead>();
        var d = await g.ReadFirstOrDefaultAsync<DisposalDto>();
        return h is null || d is null ? null : new DisposalPrintDto(h.CompanyName, h.CompanyAddress, h.CompanyTaxCode, h.EquipmentCode, h.EquipmentName,
            h.EquipmentType, h.Model, h.SerialNo, h.PlateNo, h.PurchaseDate, h.UsefulLifeMonths, h.ContractNo, d);
    }

    public Task<DisposalMoneyRow?> DisposalMoneyAsync(long tenantId, long disposalId, bool forUpdate = false) =>
        FirstAsync<DisposalMoneyRow?>($"""
            SELECT d.Id, d.CompanyId, d.EquipmentId, d.DisposalNo, e.EquipmentCode, d.Method, d.DisposalDate, d.Proceeds, d.DisposalCost,
                   ISNULL((SELECT SUM(v.Amount) FROM pay.CashVoucher v WHERE v.EquipmentDisposalId = d.Id AND v.Status = N'POSTED' AND v.Direction = N'IN'), 0) AS Collected,
                   ISNULL((SELECT SUM(v.Amount) FROM pay.CashVoucher v WHERE v.EquipmentDisposalId = d.Id AND v.Status = N'POSTED' AND v.Direction = N'OUT'), 0) AS Paid
            FROM eqp.Disposal d {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} JOIN eqp.Equipment e ON e.Id = d.EquipmentId
            WHERE d.TenantId = @tenantId AND d.Id = @disposalId
            """, new { tenantId, disposalId });

    public async Task<IReadOnlyList<EquipmentDepreciationDto>> DepreciationsAsync(long equipmentId) =>
        (await QueryAsync<EquipmentDepreciationDto>("""
            SELECT r.Id AS RunId, fp.PeriodCode, fp.StartDate, fp.EndDate, d.Amount, d.AccumulatedAmount,
                   ISNULL((SELECT SUM(a.Amount) FROM eqp.DepreciationAllocation a WHERE a.DepreciationId = d.Id), 0) AS ProjectAmount
            FROM eqp.Depreciation d JOIN eqp.DepreciationRun r ON r.Id = d.RunId JOIN core.FiscalPeriod fp ON fp.Id = r.FiscalPeriodId
            WHERE d.EquipmentId = @equipmentId AND r.Status = N'POSTED' ORDER BY fp.StartDate DESC
            """, new { equipmentId })).ToList();

    public Task<DateOnly?> LastDepreciatedEndAsync(long equipmentId) =>
        FirstAsync<DateOnly?>("""
            SELECT TOP 1 fp.EndDate FROM eqp.Depreciation d JOIN eqp.DepreciationRun r ON r.Id = d.RunId JOIN core.FiscalPeriod fp ON fp.Id = r.FiscalPeriodId
            WHERE d.EquipmentId = @equipmentId AND r.Status = N'POSTED' ORDER BY fp.EndDate DESC
            """, new { equipmentId });

    public async Task<bool> CodeExistsAsync(long companyId, string code, long? excludeId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM eqp.Equipment WHERE CompanyId = @companyId AND EquipmentCode = @code AND (@excludeId IS NULL OR Id <> @excludeId)",
            new { companyId, code, excludeId }) > 0;

    public async Task<string> NextCodeAsync(long companyId)
    {
        var n = await ScalarAsync<int>("SELECT COUNT(*) FROM eqp.Equipment WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @companyId", new { companyId });
        for (var i = n + 1; ; i++)
        {
            var code = $"TB-{i:0000}";
            if (!await CodeExistsAsync(companyId, code, null)) return code;
        }
    }

    public Task<long> InsertAsync(long tenantId, long companyId, string code, EquipmentInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT eqp.Equipment(TenantId, CompanyId, EquipmentCode, EquipmentName, EquipmentType, Model, SerialNo, PlateNo, OwnershipType, OwnerPartnerId,
                PurchaseDate, PurchaseCost, UsefulLifeMonths, ResidualValue, Condition, Status, CreatedBy, DepreciationMethod, TotalUnits)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @code, @EquipmentName, @EquipmentType, @Model, @SerialNo, @PlateNo, @OwnershipType, @OwnerPartnerId, @PurchaseDate,
                ISNULL(@PurchaseCost, 0), @UsefulLifeMonths, ISNULL(@ResidualValue, 0), N'AVAILABLE', N'ACTIVE', @userId,
                ISNULL(@DepreciationMethod, N'STRAIGHT_LINE'), @TotalUnits)
            """, new { tenantId, companyId, code, i.EquipmentName, i.EquipmentType, i.Model, i.SerialNo, i.PlateNo, i.OwnershipType, i.OwnerPartnerId,
            i.PurchaseDate, i.PurchaseCost, i.UsefulLifeMonths, i.ResidualValue, userId, i.DepreciationMethod, i.TotalUnits });

    public async Task<bool> UpdateAsync(long id, EquipmentInput i, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE eqp.Equipment SET EquipmentCode = @EquipmentCode, EquipmentName = @EquipmentName, EquipmentType = @EquipmentType, Model = @Model,
                   SerialNo = @SerialNo, PlateNo = @PlateNo, OwnershipType = @OwnershipType, OwnerPartnerId = @OwnerPartnerId, PurchaseDate = @PurchaseDate,
                   PurchaseCost = ISNULL(@PurchaseCost, 0), UsefulLifeMonths = @UsefulLifeMonths, ResidualValue = ISNULL(@ResidualValue, 0),
                   DepreciationMethod = ISNULL(@DepreciationMethod, DepreciationMethod), TotalUnits = CASE WHEN @DepreciationMethod IS NULL THEN TotalUnits ELSE @TotalUnits END,
                   UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion
            """, new { id, i.EquipmentCode, i.EquipmentName, i.EquipmentType, i.Model, i.SerialNo, i.PlateNo, i.OwnershipType, i.OwnerPartnerId,
            i.PurchaseDate, i.PurchaseCost, i.UsefulLifeMonths, i.ResidualValue, rowVersion, userId, i.DepreciationMethod, i.TotalUnits }) == 1;

    public Task SetStateAsync(long id, string condition, string status, long? currentProjectId, long userId) =>
        ExecAsync("""
            UPDATE eqp.Equipment SET Condition = @condition, Status = @status, CurrentProjectId = @currentProjectId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = NULLIF(@userId, 0)
            WHERE Id = @id
            """, new { id, condition, status, currentProjectId, userId });

    public Task<string?> ProjectStatusAsync(long tenantId, long companyId, long projectId) =>
        FirstAsync<string?>("SELECT Status FROM prj.Project WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @projectId AND IsDeleted = 0",
            new { tenantId, companyId, projectId });

    public async Task<bool> PartnerExistsAsync(long tenantId, long partnerId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.Partner WHERE TenantId = @tenantId AND Id = @partnerId AND IsDeleted = 0", new { tenantId, partnerId }) > 0;

    public async Task<bool> InternalUserAsync(long tenantId, long userId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM core.AppUser WHERE TenantId = @tenantId AND Id = @userId AND IsDeleted = 0 AND UserType = N'INTERNAL' AND Status = N'ACTIVE'
            """, new { tenantId, userId }) > 0;

    public Task<ActiveAssignment?> ActiveAssignmentAsync(long equipmentId) =>
        FirstAsync<ActiveAssignment?>("SELECT TOP 1 Id, ProjectId, FromDate FROM eqp.Assignment WHERE EquipmentId = @equipmentId AND Status = N'ACTIVE' ORDER BY Id DESC",
            new { equipmentId });

    public Task<DateOnly?> LastReturnDateAsync(long equipmentId) =>
        FirstAsync<DateOnly?>("SELECT TOP 1 ToDate FROM eqp.Assignment WHERE EquipmentId = @equipmentId AND Status = N'RETURNED' ORDER BY ToDate DESC", new { equipmentId });

    public async Task<bool> AssignedOnAsync(long equipmentId, long projectId, DateOnly date) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM eqp.Assignment WHERE EquipmentId = @equipmentId AND ProjectId = @projectId AND Status IN (N'ACTIVE', N'RETURNED')
              AND FromDate <= @date AND (ToDate IS NULL OR ToDate >= @date)
            """, new { equipmentId, projectId, date }) > 0;

    public Task<long> InsertAssignmentAsync(long tenantId, long equipmentId, AssignInput i, DateOnly from, long userId, string status = "ACTIVE") =>
        ScalarAsync<long>("""
            INSERT eqp.Assignment(TenantId, EquipmentId, ProjectId, FromDate, DailyRate, ResponsibleUserId, Status, CreatedBy, WbsItemId)
            OUTPUT inserted.Id VALUES (@tenantId, @equipmentId, @ProjectId, @from, ISNULL(@DailyRate, 0), @ResponsibleUserId, @status, @userId, @WbsItemId)
            """, new { tenantId, equipmentId, i.ProjectId, from, i.DailyRate, i.ResponsibleUserId, userId, status, i.WbsItemId });

    public Task<ActiveAssignment?> PlannedAssignmentAsync(long equipmentId) =>
        FirstAsync<ActiveAssignment?>("SELECT TOP 1 Id, ProjectId, FromDate FROM eqp.Assignment WHERE EquipmentId = @equipmentId AND Status = N'PLANNED' ORDER BY Id",
            new { equipmentId });

    public async Task<bool> StartAssignmentAsync(long id, DateOnly from, long userId) =>
        await ExecAsync("""
            UPDATE eqp.Assignment SET Status = N'ACTIVE', FromDate = @from, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = NULLIF(@userId, 0) WHERE Id = @id AND Status = N'PLANNED'
            """, new { id, from, userId }) == 1;

    public async Task<bool> DeletePlannedAssignmentAsync(long id) =>
        await ExecAsync("DELETE eqp.Assignment WHERE Id = @id AND Status = N'PLANNED'", new { id }) == 1;

    public Task<ChargeableAssignment?> ChargeableAsync(long assignmentId) =>
        FirstAsync<ChargeableAssignment?>("""
            SELECT a.Id, a.EquipmentId, a.ProjectId, a.FromDate, a.DailyRate, a.ChargeDailyRate,
                   (SELECT MAX(c.PeriodTo) FROM eqp.OperatingCost c WHERE c.AssignmentId = a.Id) AS ChargedThrough
            FROM eqp.Assignment a WITH (UPDLOCK, ROWLOCK) WHERE a.Id = @assignmentId
            """, new { assignmentId });

    public Task<long> InsertRateChargeAsync(long tenantId, long equipmentId, long projectId, long assignmentId, DateOnly from, DateOnly to, decimal amount,
        string description, long userId) =>
        ScalarAsync<long>("""
            INSERT eqp.OperatingCost(TenantId, EquipmentId, ProjectId, CostDate, CostType, Amount, Description, AssignmentId, PeriodFrom, PeriodTo, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @equipmentId, @projectId, @to, N'RENTAL', @amount, @description, @assignmentId, @from, @to, NULLIF(@userId, 0))
            """, new { tenantId, equipmentId, projectId, assignmentId, from, to, amount, description, userId });

    public Task ReturnAssignmentAsync(long id, DateOnly to, long userId) =>
        ExecAsync("UPDATE eqp.Assignment SET ToDate = @to, Status = N'RETURNED', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id AND Status = N'ACTIVE'",
            new { id, to, userId });

    public async Task<bool> UsageExistsAsync(long equipmentId, long projectId, DateOnly date) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM eqp.UsageLog WITH (UPDLOCK, HOLDLOCK) WHERE EquipmentId = @equipmentId AND ProjectId = @projectId AND UsageDate = @date",
            new { equipmentId, projectId, date }) > 0;

    public Task InsertUsageAsync(long tenantId, long equipmentId, long projectId, DateOnly date, UsageInput i, long userId) =>
        ExecAsync("""
            INSERT eqp.UsageLog(TenantId, EquipmentId, ProjectId, UsageDate, Hours, FuelLiters, OperatorName, Note, CreatedBy)
            VALUES (@tenantId, @equipmentId, @projectId, @date, @Hours, ISNULL(@FuelLiters, 0), @OperatorName, @Note, @userId)
            """, new { tenantId, equipmentId, projectId, date, i.Hours, i.FuelLiters, i.OperatorName, i.Note, userId });

    public Task<long> InsertMaintenanceAsync(long tenantId, long equipmentId, long? projectId, MaintenanceInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT eqp.Maintenance(TenantId, EquipmentId, MaintenanceType, PlannedDate, VendorPartnerId, ProjectId, Cost, Description, Status, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @equipmentId, @MaintenanceType, @PlannedDate, @VendorPartnerId, @projectId, ISNULL(@Cost, 0), @Description, N'PLANNED', @userId)
            """, new { tenantId, equipmentId, projectId, i.MaintenanceType, i.PlannedDate, i.VendorPartnerId, i.Cost, i.Description, userId });

    private sealed record MaintRow(long EquipmentId, string Status);

    public async Task<(long EquipmentId, string Status)?> MaintenanceAsync(long tenantId, long id)
    {
        var r = await FirstAsync<MaintRow?>("SELECT EquipmentId, Status FROM eqp.Maintenance WHERE TenantId = @tenantId AND Id = @id", new { tenantId, id });
        return r is null ? null : (r.EquipmentId, r.Status);
    }

    public async Task<bool> SetMaintenanceAsync(long id, string to, DateOnly? performed, decimal? cost, decimal? meter, string? description, long userId) =>
        await ExecAsync("""
            UPDATE eqp.Maintenance SET Status = @to, PerformedDate = ISNULL(@performed, PerformedDate), Cost = ISNULL(@cost, Cost),
                   MeterReading = ISNULL(@meter, MeterReading), Description = ISNULL(@description, Description), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'PLANNED'
            """, new { id, to, performed, cost, meter, description, userId }) == 1;

    public Task<long> InsertCostAsync(long tenantId, long equipmentId, long projectId, DateOnly date, OperatingCostInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT eqp.OperatingCost(TenantId, EquipmentId, ProjectId, CostDate, CostType, Amount, Description, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @equipmentId, @projectId, @date, @CostType, @Amount, @Description, @userId)
            """, new { tenantId, equipmentId, projectId, date, i.CostType, i.Amount, i.Description, userId });

    public Task<CostRow?> CostAsync(long tenantId, long id) =>
        FirstAsync<CostRow?>($"SELECT c.Id, c.EquipmentId, c.ProjectId, c.Amount, {Reversed} AS Reversed FROM eqp.OperatingCost c WHERE c.TenantId = @tenantId AND c.Id = @id",
            new { tenantId, id });
    // ------------------------------------------------------------------ W2-01: cost chain
    private const string NotReversed = "NOT EXISTS (SELECT 1 FROM fin.ProjectLedger r WHERE r.SourceType = N'EQUIPMENT' AND r.SourceId = c.Id AND r.ReversalOfId IS NOT NULL)";

    public Task<long?> AssignedProjectOnAsync(long equipmentId, DateOnly date) =>
        FirstAsync<long?>("""
            SELECT TOP 1 ProjectId FROM eqp.Assignment WHERE EquipmentId = @equipmentId AND Status IN (N'ACTIVE', N'RETURNED')
              AND FromDate <= @date AND (ToDate IS NULL OR ToDate >= @date) ORDER BY FromDate DESC, Id DESC
            """, new { equipmentId, date });

    public Task<MaintenanceCost?> MaintenanceCostAsync(long id) =>
        FirstAsync<MaintenanceCost?>("SELECT Cost, MaintenanceType, Description FROM eqp.Maintenance WHERE Id = @id", new { id });

    public Task<long> InsertMaintenanceCostAsync(long tenantId, long equipmentId, long projectId, long maintenanceId, DateOnly date, decimal amount,
        string description, long userId) =>
        ScalarAsync<long>("""
            INSERT eqp.OperatingCost(TenantId, EquipmentId, ProjectId, CostDate, CostType, Amount, Description, MaintenanceId, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @equipmentId, @projectId, @date, N'REPAIR', @amount, @description, @maintenanceId, NULLIF(@userId, 0))
            """, new { tenantId, equipmentId, projectId, maintenanceId, date, amount, description, userId });

    public Task<RateCoverage?> RateCoverageAsync(long equipmentId, long projectId, DateOnly date) =>
        FirstAsync<RateCoverage?>($"""
            SELECT TOP 1 a.Id AS AssignmentId, a.FromDate, a.ToDate, a.DailyRate FROM eqp.Assignment a
            WHERE a.EquipmentId = @equipmentId AND a.ProjectId = @projectId AND a.Status IN (N'ACTIVE', N'RETURNED') AND a.ChargeDailyRate = 1 AND a.DailyRate > 0
              AND a.FromDate <= @date AND (a.ToDate IS NULL OR a.ToDate >= @date)
              AND NOT EXISTS (SELECT 1 FROM eqp.OperatingCost c WHERE c.AssignmentId = a.Id AND @date BETWEEN c.PeriodFrom AND c.PeriodTo
                                AND NOT ({NotReversed}))
            """, new { equipmentId, projectId, date });

    public async Task<IReadOnlyList<DateOnly>> ManualRentalDatesAsync(long equipmentId, long projectId, DateOnly from, DateOnly to) =>
        (await QueryAsync<DateOnly>($"""
            SELECT c.CostDate FROM eqp.OperatingCost c
            WHERE c.EquipmentId = @equipmentId AND c.ProjectId = @projectId AND c.CostType = N'RENTAL' AND c.AssignmentId IS NULL AND c.MaintenanceId IS NULL
              AND c.CostDate BETWEEN @from AND @to AND {NotReversed}
            ORDER BY c.CostDate
            """, new { equipmentId, projectId, from, to })).ToList();

    public async Task<IReadOnlyList<decimal>> SameDayCostsAsync(long equipmentId, long projectId, DateOnly date, string costType) =>
        (await QueryAsync<decimal>($"""
            SELECT c.Amount FROM eqp.OperatingCost c
            WHERE c.EquipmentId = @equipmentId AND c.ProjectId = @projectId AND c.CostDate = @date AND c.CostType = @costType
              AND c.AssignmentId IS NULL AND c.MaintenanceId IS NULL AND {NotReversed}
            """, new { equipmentId, projectId, date, costType })).ToList();

    public Task<int> FuelExpenseCountAsync(long tenantId, long projectId, DateOnly date) =>
        ScalarAsync<int>("""
            SELECT COUNT(*) FROM fin.ExpenseRequest
            WHERE TenantId = @tenantId AND ProjectId = @projectId AND Category = N'FUEL' AND IsDeleted = 0 AND Status NOT IN (N'CANCELLED', N'REJECTED')
              AND (ExpenseDate = @date OR PeriodFrom IS NOT NULL AND PeriodTo IS NOT NULL AND @date BETWEEN PeriodFrom AND PeriodTo)
            """, new { tenantId, projectId, date });

    public Task<string?> RentalContractNoAsync(long equipmentId) =>
        FirstAsync<string?>("""
            SELECT ct.ContractNo FROM eqp.Equipment e JOIN ctr.Contract ct ON ct.Id = e.ContractId
            WHERE e.Id = @equipmentId AND ct.ContractType = N'EQUIPMENT_RENTAL' AND ct.Status <> N'CANCELLED' AND ct.IsDeleted = 0
            """, new { equipmentId });

    public async Task<bool> WbsActiveInProjectAsync(long projectId, long wbsItemId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM prj.WbsItem WHERE Id = @wbsItemId AND ProjectId = @projectId AND Status = N'ACTIVE'", new { projectId, wbsItemId }) > 0;

    // ------------------------------------------------------------------ BAD-020 (V116): WBS of an assignment
    public Task<WbsTarget?> WbsTargetAsync(long projectId, long wbsItemId) =>
        FirstAsync<WbsTarget?>("SELECT Status, IsCostBearing, WbsCode FROM prj.WbsItem WHERE Id = @wbsItemId AND ProjectId = @projectId", new { projectId, wbsItemId });

    /// <summary>The WBS of the assignment picked by <paramref name="pick"/> (columns WbsItemId, ProjectId) if it can still take cost: of the project, ACTIVE,
    /// cost-bearing, and neither it nor a parent covered by an approved (or reopen-pending) WBS settlement. Recursive CTE – SQL Server 2014.</summary>
    private static string CostWbsSql(string pick) => $"""
        WITH x AS ({pick}),
        anc AS (
            SELECT w.Id, w.ParentId FROM prj.WbsItem w JOIN x ON w.Id = x.WbsItemId
            UNION ALL
            SELECT p.Id, p.ParentId FROM prj.WbsItem p JOIN anc ON p.Id = anc.ParentId)
        SELECT w.Id FROM x JOIN prj.WbsItem w ON w.Id = x.WbsItemId AND w.ProjectId = x.ProjectId
        WHERE w.Status = N'ACTIVE' AND w.IsCostBearing = 1
          AND NOT EXISTS (SELECT 1 FROM fin.CostSettlement cs WHERE cs.ProjectId = x.ProjectId AND cs.Status IN (N'APPROVED', N'REOPEN_PENDING')
                            AND cs.WbsItemId IN (SELECT Id FROM anc))
        OPTION (MAXRECURSION 100);
        """;

    public Task<long?> AssignmentCostWbsAsync(long assignmentId) =>
        FirstAsync<long?>(CostWbsSql("SELECT a.WbsItemId, a.ProjectId FROM eqp.Assignment a WHERE a.Id = @assignmentId AND a.WbsItemId IS NOT NULL"),
            new { assignmentId });

    public Task<long?> AssignmentCostWbsOnAsync(long equipmentId, long projectId, DateOnly date) =>
        FirstAsync<long?>(CostWbsSql("""
            SELECT TOP 1 a.WbsItemId, a.ProjectId FROM eqp.Assignment a
            WHERE a.EquipmentId = @equipmentId AND a.ProjectId = @projectId AND a.Status IN (N'ACTIVE', N'RETURNED') AND a.FromDate <= @date
              AND (a.ToDate IS NULL OR a.ToDate >= @date)
            ORDER BY a.FromDate DESC, a.Id DESC
            """), new { equipmentId, projectId, date });

    public async Task<bool> CostCodeUsableAsync(long tenantId, long costCodeId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM est.CostCode WHERE TenantId = @tenantId AND Id = @costCodeId AND IsDeleted = 0 AND IsActive = 1",
            new { tenantId, costCodeId }) > 0;

    public async Task<IReadOnlyList<(long TenantId, long CompanyId)>> ScheduledCompaniesAsync(DateOnly today, DateOnly chargeTo) =>
        (await QueryAsync<(long, long)>("""
            SELECT DISTINCT e.TenantId, e.CompanyId FROM eqp.Assignment a JOIN eqp.Equipment e ON e.Id = a.EquipmentId
            WHERE e.IsDeleted = 0 AND e.Status = N'ACTIVE'
              AND (a.Status = N'PLANNED' AND a.FromDate <= @today
                   OR a.Status = N'ACTIVE' AND a.ChargeDailyRate = 1 AND a.DailyRate > 0 AND a.FromDate <= @chargeTo
                      AND ISNULL((SELECT MAX(c.PeriodTo) FROM eqp.OperatingCost c WHERE c.AssignmentId = a.Id), DATEADD(day, -1, a.FromDate)) < @chargeTo)
            """, new { today, chargeTo })).ToList();

    public async Task<IReadOnlyList<ScheduledAssignment>> DuePlannedAsync(long tenantId, long companyId, DateOnly today) =>
        (await QueryAsync<ScheduledAssignment>("""
            SELECT a.Id AS AssignmentId, a.EquipmentId, e.EquipmentCode FROM eqp.Assignment a JOIN eqp.Equipment e ON e.Id = a.EquipmentId
            WHERE e.TenantId = @tenantId AND e.CompanyId = @companyId AND e.IsDeleted = 0 AND e.Status = N'ACTIVE' AND a.Status = N'PLANNED' AND a.FromDate <= @today
            ORDER BY a.FromDate, a.Id
            """, new { tenantId, companyId, today })).ToList();

    public async Task<IReadOnlyList<ScheduledAssignment>> ChargeDueAsync(long tenantId, long companyId, DateOnly to) =>
        (await QueryAsync<ScheduledAssignment>("""
            SELECT a.Id AS AssignmentId, a.EquipmentId, e.EquipmentCode FROM eqp.Assignment a JOIN eqp.Equipment e ON e.Id = a.EquipmentId
            WHERE e.TenantId = @tenantId AND e.CompanyId = @companyId AND e.IsDeleted = 0 AND a.Status = N'ACTIVE' AND a.ChargeDailyRate = 1 AND a.DailyRate > 0
              AND a.FromDate <= @to
              AND ISNULL((SELECT MAX(c.PeriodTo) FROM eqp.OperatingCost c WHERE c.AssignmentId = a.Id), DATEADD(day, -1, a.FromDate)) < @to
            ORDER BY a.Id
            """, new { tenantId, companyId, to })).ToList();

    public async Task<bool> TryJobLockAsync(long tenantId, long companyId) =>
        await ScalarAsync<int>("""
            DECLARE @r int;
            EXEC @r = sp_getapplock @Resource = @res, @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 0;
            SELECT @r;
            """, new { res = $"eqp-cost-job:{tenantId}:{companyId}" }) >= 0;

    public Task ReleaseJobLockAsync(long tenantId, long companyId) =>
        ExecAsync("EXEC sp_releaseapplock @Resource = @res, @LockOwner = 'Session';", new { res = $"eqp-cost-job:{tenantId}:{companyId}" });
}
