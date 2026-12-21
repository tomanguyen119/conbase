using Conbase.Application.Abstractions;
using Conbase.Application.Estimates;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class EstimateRepository(IDbSession db) : RepositoryBase(db), IEstimateRepository
{
    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["boqNo"] = "b.BoqNo", ["boqName"] = "b.BoqName", ["totalAmount"] = "b.TotalAmount", ["status"] = "b.Status", ["boqType"] = "b.BoqType",
        ["createdAt"] = "b.CreatedAt",
    };

    public async Task<PagedResult<BoqListItem>> ListAsync(long tenantId, long companyId, BoqQuery q, ProjectScope scope, bool includeTender, long userId)
    {
        var where = $"""
            b.TenantId = @tenantId AND b.CompanyId = @companyId AND b.IsDeleted = 0
            AND (@projectId IS NULL OR b.ProjectId = @projectId) AND (@tenderId IS NULL OR b.TenderPackageId = @tenderId)
            AND (@status IS NULL OR b.Status = @status) AND (@boqType IS NULL OR b.BoqType = @boqType)
            AND (@owner IS NULL OR (@owner = 'PROJECT' AND b.ProjectId IS NOT NULL) OR (@owner = 'TENDER' AND b.TenderPackageId IS NOT NULL))
            AND (@search IS NULL OR b.BoqNo LIKE @search OR b.BoqName LIKE @search OR p.ProjectCode LIKE @search OR p.ProjectName LIKE @search
                 OR t.PackageCode LIKE @search OR t.PackageName LIKE @search)
            AND ((b.ProjectId IS NOT NULL AND {ScopeSql.ProjectPredicate}) OR (b.TenderPackageId IS NOT NULL AND @includeTender = 1))
            """;
        const string from = """
            FROM est.Boq b JOIN core.Currency cu ON cu.Id = b.CurrencyId
            LEFT JOIN prj.Project p ON p.Id = b.ProjectId LEFT JOIN tnd.TenderPackage t ON t.Id = b.TenderPackageId
            """;
        var p = ScopeSql.Params(scope, userId, new
        {
            tenantId, companyId, projectId = q.ProjectId, tenderId = q.TenderPackageId, status = q.Status, boqType = q.BoqType, owner = q.Owner, search = Like(q.Search), includeTender, q.Offset, q.PageSize,
        });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort) ? "b.CreatedAt DESC" : q.ResolveSort(Sorts, "b.Id");
        var items = await QueryAsync<BoqListItem>($"""
            SELECT b.Id, b.BoqNo, b.BoqName, b.BoqType, b.ProjectId, p.ProjectCode, b.TenderPackageId, t.PackageCode, b.VersionNo, b.TotalAmount, cu.CurrencyCode,
                   b.IsLocked, b.Status, (SELECT COUNT(*) FROM est.BoqItem i WHERE i.BoqId = b.Id AND i.ItemType <> N'SECTION') AS Items,
                   p.ProjectName, t.PackageName, b.CreatedAt
            {from} WHERE {where} ORDER BY {order}, b.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<BoqListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<BoqHead?> GetHeadAsync(long tenantId, long companyId, long id) =>
        FirstAsync<BoqHead?>("""
            SELECT Id, BoqNo, BoqType, ProjectId, TenderPackageId, VersionNo, CurrencyId, IsLocked, Status, CreatedBy, TotalAmount, ContentRevision,
                   EstimateFileId, VariantCode, VariantName, CAST(QuantityDecimals AS int) AS QuantityDecimals
            FROM est.Boq WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND IsDeleted = 0
            """, new { tenantId, companyId, id });

    private sealed record Row(long Id, string BoqNo, string BoqName, string BoqType, long? ProjectId, string? ProjectCode, string? ProjectName,
        long? TenderPackageId, string? PackageCode, string? PackageName, long? SourceBoqId, int VersionNo, string CurrencyCode, decimal TotalAmount, bool IsLocked,
        string Status, string RowVersion, long? CreatedBy, DateTime CreatedAt, long? EstimateFileId, string? FileNo, string? FileName, string? FileType,
        string? VariantCode, string? VariantName, string? RevisionNote, int QuantityDecimals, int ContentRevision);

    // An estimate on a configured template (IsCompat = 0) has no overhead / profit / VAT % of its own (all 0): its amounts and rates are read from the
    // cost summary lines it was calculated with, by the line codes of the system's skeleton (C, TL, GTGT) – discovery C, B11. A template that names
    // these lines differently shows 0 here; its cost summary (cost-lines) stays the reference.
    private const string EstimateSelect = $"""
        SELECT e.Id, e.EstimateNo, e.EstimateType, e.ProjectId, e.TenderPackageId, e.BoqId, b.BoqNo, e.VersionNo, e.DirectCost,
               CAST(CASE WHEN ct.IsCompat = 0 THEN ISNULL(cl.OverheadPct, 0) ELSE e.OverheadPct END AS decimal(9,4)) AS OverheadPct,
               CAST(CASE WHEN ct.IsCompat = 0 THEN ISNULL(cl.ProfitPct, 0) ELSE e.ProfitPct END AS decimal(9,4)) AS ProfitPct,
               CAST(CASE WHEN ct.IsCompat = 0 THEN ISNULL(cl.VatPct, 0) ELSE e.VatPct END AS decimal(9,4)) AS VatPct,
               CAST(CASE WHEN ct.IsCompat = 0 THEN ISNULL(cl.OverheadAmount, 0) ELSE e.DirectCost * e.OverheadPct / 100 END AS decimal(19,4)) AS OverheadAmount,
               CAST(CASE WHEN ct.IsCompat = 0 THEN ISNULL(cl.ProfitAmount, 0)
                         ELSE (e.DirectCost + e.DirectCost * e.OverheadPct / 100) * e.ProfitPct / 100 END AS decimal(19,4)) AS ProfitAmount,
               CAST(CASE WHEN ct.IsCompat = 0 THEN ISNULL(cl.VatAmount, 0)
                         ELSE e.TotalAmount - (e.DirectCost + e.DirectCost * e.OverheadPct / 100) * (1 + e.ProfitPct / 100) END AS decimal(19,4)) AS VatAmount,
               e.TotalAmount, e.ApprovedAt, e.Status, e.CreatedBy, u.FullName AS CreatedByName, e.CreatedAt, b.Status AS BoqStatus, e.BoqContentRevision,
               CAST(CASE WHEN e.BoqContentRevision IS NULL THEN CASE WHEN e.DirectCost <> b.TotalAmount THEN 1 ELSE 0 END
                         WHEN e.BoqContentRevision <> b.ContentRevision THEN 1 ELSE 0 END AS bit) AS IsStale,
               e.CalcTemplateId, ct.TemplateName AS CalcTemplateName, CAST(COALESCE(ct.IsCompat, 1) AS bit) AS CalcTemplateIsCompat,
               e.WorkflowInstanceId
        FROM est.Estimate e JOIN est.Boq b ON b.Id = e.BoqId LEFT JOIN core.AppUser u ON u.Id = e.CreatedBy
        LEFT JOIN est.CalcTemplate ct ON ct.Id = e.CalcTemplateId
        OUTER APPLY (
            SELECT SUM(CASE WHEN l.LineCode = N'{EstimateCalculator.CompatOverhead}' THEN l.Amount END) AS OverheadAmount,
                   MAX(CASE WHEN l.LineCode = N'{EstimateCalculator.CompatOverhead}' THEN l.RatePct END) AS OverheadPct,
                   SUM(CASE WHEN l.LineCode = N'{EstimateCalculator.CompatProfit}' THEN l.Amount END) AS ProfitAmount,
                   MAX(CASE WHEN l.LineCode = N'{EstimateCalculator.CompatProfit}' THEN l.RatePct END) AS ProfitPct,
                   SUM(CASE WHEN l.LineCode = N'{EstimateCalculator.CompatVat}' THEN l.Amount END) AS VatAmount,
                   MAX(CASE WHEN l.LineCode = N'{EstimateCalculator.CompatVat}' THEN l.RatePct END) AS VatPct
            FROM est.EstimateCostLine l WHERE l.EstimateId = e.Id AND ct.IsCompat = 0) cl
        """;

    public async Task<BoqDetail?> GetAsync(long tenantId, long companyId, long id)
    {
        using var g = await MultiAsync($"""
            SELECT b.Id, b.BoqNo, b.BoqName, b.BoqType, b.ProjectId, p.ProjectCode, p.ProjectName, b.TenderPackageId, t.PackageCode, t.PackageName, b.SourceBoqId,
                   b.VersionNo, cu.CurrencyCode, b.TotalAmount, b.IsLocked, b.Status, {RowVersionB64("b.RowVersion")} AS RowVersion, b.CreatedBy, b.CreatedAt,
                   b.EstimateFileId, f.FileNo, f.FileName, f.FileType, b.VariantCode, b.VariantName, b.RevisionNote, CAST(b.QuantityDecimals AS int) AS QuantityDecimals,
                   b.ContentRevision
            FROM est.Boq b JOIN core.Currency cu ON cu.Id = b.CurrencyId
            LEFT JOIN prj.Project p ON p.Id = b.ProjectId LEFT JOIN tnd.TenderPackage t ON t.Id = b.TenderPackageId
            LEFT JOIN est.EstimateFile f ON f.Id = b.EstimateFileId
            WHERE b.TenantId = @tenantId AND b.CompanyId = @companyId AND b.Id = @id AND b.IsDeleted = 0;

            SELECT i.Id, i.ParentItemId, i.ItemNo, i.ItemType, i.Description, i.Specification, i.UomId, u.UomCode, i.Quantity, i.UnitPrice, i.Amount, i.MaterialId,
                   m.MaterialCode, i.CostCodeId, cc.CostCode, i.SortOrder, i.WbsItemId, w.WbsCode, w.WbsName, i.WorkCode, i.QuantitySource, i.Note,
                   (SELECT COUNT(*) FROM est.TakeoffLine tl WHERE tl.BoqItemId = i.Id) AS TakeoffLines
            FROM est.BoqItem i LEFT JOIN mat.Uom u ON u.Id = i.UomId LEFT JOIN mat.Material m ON m.Id = i.MaterialId LEFT JOIN est.CostCode cc ON cc.Id = i.CostCodeId
            LEFT JOIN prj.WbsItem w ON w.Id = i.WbsItemId
            WHERE i.BoqId = @id ORDER BY i.SortOrder, i.ItemNo, i.Id;

            {EstimateSelect} WHERE e.BoqId = @id AND e.IsDeleted = 0 ORDER BY e.Id DESC;
            """, new { tenantId, companyId, id });
        var r = await g.ReadFirstOrDefaultAsync<Row>();
        if (r is null) return null;
        var items = (await g.ReadAsync<BoqItemDto>()).ToList();
        var estimates = (await g.ReadAsync<EstimateDto>()).ToList();
        return new BoqDetail(r.Id, r.BoqNo, r.BoqName, r.BoqType, r.ProjectId, r.ProjectCode, r.ProjectName, r.TenderPackageId, r.PackageCode, r.PackageName,
            r.SourceBoqId, r.VersionNo, r.CurrencyCode, r.TotalAmount, r.IsLocked, r.Status, r.RowVersion, r.CreatedBy, r.CreatedAt, items, estimates,
            r.EstimateFileId, r.FileNo, r.FileName, r.FileType, r.VariantCode, r.VariantName, r.RevisionNote, r.QuantityDecimals, r.ContentRevision);
    }

    public async Task<bool> TenderInCompanyAsync(long tenantId, long companyId, long tenderId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM tnd.TenderPackage WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @tenderId AND IsDeleted = 0",
            new { tenantId, companyId, tenderId }) > 0;

    public Task<long?> FindCurrencyIdAsync(string code) => FirstAsync<long?>("SELECT Id FROM core.Currency WHERE CurrencyCode = @code", new { code });

    public Task<long> InsertAsync(long tenantId, long companyId, string boqNo, int version, long? sourceBoqId, BoqInput i, long currencyId, long userId,
        BoqLink? link = null) =>
        ScalarAsync<long>("""
            INSERT est.Boq(TenantId, CompanyId, BoqNo, BoqName, BoqType, ProjectId, TenderPackageId, SourceBoqId, VersionNo, CurrencyId, CreatedBy,
                EstimateFileId, VariantCode, VariantName, RevisionNote, QuantityDecimals)
            OUTPUT inserted.Id VALUES (@tenantId, @companyId, @boqNo, @BoqName, @BoqType, @ProjectId, @TenderPackageId, @sourceBoqId, @version, @currencyId, @userId,
                @fileId, @variantCode, @variantName, @revisionNote, @decimals)
            """, new { tenantId, companyId, boqNo, i.BoqName, i.BoqType, i.ProjectId, i.TenderPackageId, sourceBoqId, version, currencyId, userId,
                fileId = link?.EstimateFileId, variantCode = link?.VariantCode, variantName = link?.VariantName, revisionNote = link?.RevisionNote,
                decimals = (byte)(link?.QuantityDecimals ?? 3) });

    public Task SetStatusAsync(long id, string status, bool? locked, long userId) =>
        ExecAsync("UPDATE est.Boq SET Status = @status, IsLocked = COALESCE(@locked, IsLocked), UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id",
            new { id, status, locked, userId });

    public async Task<long> CopyItemsAsync(long tenantId, long fromBoqId, long toBoqId, long userId, bool keepSource = true)
    {
        var n = await ExecAsync("""
            INSERT est.BoqItem(TenantId, BoqId, ParentItemId, ItemNo, ItemType, Description, Specification, UomId, Quantity, UnitPrice, MaterialId, WbsItemId,
                CostCodeId, SourceItemId, SortOrder, CreatedBy, WorkCode, QuantitySource, Note, PriceSource, NormId, MaterialCost, LaborCost, EquipmentCost,
                CoefMaterial, CoefLabor, CoefEquipment, ContractItemId)
            SELECT @tenantId, @toBoqId, NULL, ItemNo, ItemType, Description, Specification, UomId, Quantity, UnitPrice, MaterialId, WbsItemId, CostCodeId, Id, SortOrder, @userId,
                WorkCode, QuantitySource, Note, PriceSource, NormId, MaterialCost, LaborCost, EquipmentCost, CoefMaterial, CoefLabor, CoefEquipment, ContractItemId
            FROM est.BoqItem WHERE BoqId = @fromBoqId
            OPTION (LOOP JOIN); -- khóa ngoại kiểm tra bằng seek, không quét est.Boq của BOQ khác đang bị khóa (V100)
            -- V079: an internal estimate keeps its contract version and target cost in its next versions / copied variants
            UPDATE t SET ContractBoqId = COALESCE(t.ContractBoqId, f.ContractBoqId), TargetCost = COALESCE(t.TargetCost, f.TargetCost)
            FROM est.Boq t JOIN est.Boq f ON f.Id = @fromBoqId WHERE t.Id = @toBoqId;
            """, new { tenantId, fromBoqId, toBoqId, userId });
        await ExecAsync("""
            INSERT est.TakeoffLine(TenantId, BoqItemId, SortOrder, Description, Formula, D1, D2, D3, [Count], Result, IsDeduction, Floor, Zone, SubZone, ComponentType,
                DrawingRef, Note, CreatedBy)
            SELECT @tenantId, n.Id, t.SortOrder, t.Description, t.Formula, t.D1, t.D2, t.D3, t.[Count], t.Result, t.IsDeduction, t.Floor, t.Zone, t.SubZone, t.ComponentType,
                t.DrawingRef, t.Note, @userId
            FROM est.TakeoffLine t JOIN est.BoqItem n ON n.SourceItemId = t.BoqItemId AND n.BoqId = @toBoqId
            OPTION (LOOP JOIN)
            """, new { tenantId, toBoqId, userId });
        // V077: the unit price analysis of each line and the price books applied to the BOQ
        await ExecAsync("""
            INSERT est.BoqItemResource(TenantId, BoqItemId, ResourceId, ComponentType, ResourceCode, ResourceName, UomText, NormConsumption, Consumption, UnitPrice,
                PriceMode, PriceSetId, PriceSetCode, ManualReason, AdjustReason, SortOrder, WastagePct, CreatedBy)
            SELECT @tenantId, n.Id, r.ResourceId, r.ComponentType, r.ResourceCode, r.ResourceName, r.UomText, r.NormConsumption, r.Consumption, r.UnitPrice,
                r.PriceMode, r.PriceSetId, r.PriceSetCode, r.ManualReason, r.AdjustReason, r.SortOrder, r.WastagePct, @userId
            FROM est.BoqItemResource r JOIN est.BoqItem n ON n.SourceItemId = r.BoqItemId AND n.BoqId = @toBoqId
            OPTION (LOOP JOIN);
            INSERT est.BoqPriceSource(TenantId, BoqId, PriceSetId, Priority, CreatedBy)
            SELECT @tenantId, @toBoqId, s.PriceSetId, s.Priority, @userId FROM est.BoqPriceSource s
            WHERE s.BoqId = @fromBoqId AND NOT EXISTS (SELECT 1 FROM est.BoqPriceSource x WHERE x.BoqId = @toBoqId)
            OPTION (LOOP JOIN);
            """, new { tenantId, fromBoqId, toBoqId, userId });
        await ExecAsync("""
            UPDATE n SET ParentItemId = np.Id
            FROM est.BoqItem n
            JOIN est.BoqItem o ON o.Id = n.SourceItemId
            JOIN est.BoqItem np ON np.BoqId = @toBoqId AND np.SourceItemId = o.ParentItemId
            WHERE n.BoqId = @toBoqId AND o.ParentItemId IS NOT NULL
            """, new { toBoqId });
        if (!keepSource) await ExecAsync("UPDATE est.BoqItem SET SourceItemId = NULL WHERE BoqId = @toBoqId", new { toBoqId });
        return n;
    }

    public Task RecalculateAsync(long boqId) =>
        ExecAsync("""
            UPDATE est.Boq SET TotalAmount = (SELECT ISNULL(SUM(Amount), 0) FROM est.BoqItem WHERE BoqId = @boqId AND ItemType <> N'SECTION'),
                ContentRevision = ContentRevision + 1, UpdatedAt = sysutcdatetime()
            WHERE Id = @boqId
            """, new { boqId });

    public Task<BoqItemRow?> GetItemAsync(long boqId, long itemId) =>
        FirstAsync<BoqItemRow?>("""
            SELECT Id, BoqId, ParentItemId, ItemType, QuantitySource, Quantity, PriceSource, UnitPrice FROM est.BoqItem WHERE BoqId = @boqId AND Id = @itemId
            """, new { boqId, itemId });

    public async Task<bool> ItemNoExistsAsync(long boqId, string itemNo, long? excludeId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM est.BoqItem WHERE BoqId = @boqId AND ItemNo = @itemNo AND (@excludeId IS NULL OR Id <> @excludeId)",
            new { boqId, itemNo, excludeId }) > 0;

    public Task<long> InsertItemAsync(long tenantId, long boqId, BoqItemInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT est.BoqItem(TenantId, BoqId, ParentItemId, ItemNo, ItemType, Description, Specification, UomId, Quantity, UnitPrice, MaterialId, CostCodeId, SortOrder,
                WbsItemId, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @boqId, @ParentItemId, @ItemNo, @ItemType, @Description, @Specification, @UomId, @Quantity, @UnitPrice, @MaterialId, @CostCodeId, @SortOrder,
                @WbsItemId, @userId)
            """, new { tenantId, boqId, i.ParentItemId, i.ItemNo, i.ItemType, i.Description, i.Specification, i.UomId, i.Quantity, i.UnitPrice, i.MaterialId, i.CostCodeId,
                i.SortOrder, i.WbsItemId, userId });

    public async Task<IReadOnlyDictionary<string, long>> InsertItemsAsync(long tenantId, long boqId, IReadOnlyList<BoqItemWrite> rows, long userId)
    {
        var result = new Dictionary<string, long>(StringComparer.Ordinal);
        // chunks keep the identity order (each chunk in the order of K, chunks one after the other)
        foreach (var chunk in rows.Chunk(5000))
            foreach (var (id, itemNo) in await QueryAsync<(long Id, string ItemNo)>(BoqSheetRepository.InsertItemsSql,
                         new { tenantId, boqId, userId, payload = SqlCompat.ToJson(chunk) }))
                result[itemNo] = id;
        return result;
    }

    public async Task SetParentsAsync(long boqId, IReadOnlyList<(long ItemId, long ParentItemId)> links)
    {
        foreach (var chunk in links.Chunk(10_000))
            await ExecAsync($"""
                UPDATE i SET ParentItemId = j.P FROM est.BoqItem i JOIN {SqlCompat.OpenJson("@payload", "I bigint '$.I', P bigint '$.P'")} j ON j.I = i.Id
                WHERE i.BoqId = @boqId
                """, new { boqId, payload = SqlCompat.ToJson(chunk.Select(l => new { I = l.ItemId, P = l.ParentItemId })) });
    }

    public Task UpdateItemAsync(long itemId, BoqItemInput i, long userId) =>
        ExecAsync("""
            UPDATE est.BoqItem SET ParentItemId = @ParentItemId, ItemNo = @ItemNo, ItemType = @ItemType, Description = @Description, Specification = @Specification,
                UomId = @UomId, Quantity = @Quantity, UnitPrice = @UnitPrice, MaterialId = @MaterialId, CostCodeId = @CostCodeId, SortOrder = @SortOrder,
                WbsItemId = @WbsItemId, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @itemId
            """, new { itemId, i.ParentItemId, i.ItemNo, i.ItemType, i.Description, i.Specification, i.UomId, i.Quantity, i.UnitPrice, i.MaterialId, i.CostCodeId, i.SortOrder,
                i.WbsItemId, userId });

    public async Task<bool> ItemHasChildrenOrUsageAsync(long itemId) =>
        await ScalarAsync<int>("""
            SELECT CASE WHEN EXISTS (SELECT 1 FROM est.BoqItem WHERE ParentItemId = @itemId) OR EXISTS (SELECT 1 FROM est.BoqItem WHERE SourceItemId = @itemId)
                OR EXISTS (SELECT 1 FROM sub.WorkPackageItem WHERE BoqItemId = @itemId)
                OR EXISTS (SELECT 1 FROM pur.PurchasePlanLine WHERE BoqItemId = @itemId) OR EXISTS (SELECT 1 FROM pur.PurchaseRequestLine WHERE BoqItemId = @itemId)
                OR EXISTS (SELECT 1 FROM pur.RfqLine WHERE BoqItemId = @itemId) OR EXISTS (SELECT 1 FROM pur.PurchaseOrderLine WHERE BoqItemId = @itemId)
                OR EXISTS (SELECT 1 FROM est.BoqMappingLine WHERE CommercialBoqItemId = @itemId OR ConstructionBoqItemId = @itemId)
            THEN 1 ELSE 0 END
            """, new { itemId }) == 1;

    public Task DeleteItemAsync(long itemId) =>
        ExecAsync("""
            DELETE FROM est.TakeoffLine WHERE BoqItemId = @itemId; DELETE FROM est.BoqItemResource WHERE BoqItemId = @itemId;
            DELETE FROM est.BoqItem WHERE Id = @itemId;
            """, new { itemId });

    public async Task<BoqItemLookups> LookupsAsync(long tenantId, long boqId, long? projectId, IEnumerable<long> materialIds, IEnumerable<long> wbsIds)
    {
        // id lists go as JSON (OPENJSON): no 2,100-parameter limit for large imports
        var materials = SqlCompat.ToJson(materialIds.Distinct().ToArray());
        var wbs = SqlCompat.ToJson(wbsIds.Distinct().ToArray());
        using var g = await MultiAsync($"""
            SELECT Id, ItemNo, ItemType, ParentItemId FROM est.BoqItem WHERE BoqId = @boqId;
            SELECT Id FROM mat.Uom WHERE TenantId IS NULL OR TenantId = @tenantId;
            SELECT m.Id, m.BaseUomId, m.Status FROM mat.Material m JOIN {SqlCompat.OpenJson("@materials")} j ON CAST(j.value AS bigint) = m.Id
            WHERE m.TenantId = @tenantId AND m.IsDeleted = 0;
            SELECT Id FROM est.CostCode WHERE TenantId = @tenantId AND IsDeleted = 0 AND IsActive = 1;
            SELECT w.Id, w.Status FROM prj.WbsItem w JOIN {SqlCompat.OpenJson("@wbs")} j ON CAST(j.value AS bigint) = w.Id
            WHERE w.TenantId = @tenantId AND w.ProjectId = @projectId;
            """, new { tenantId, boqId, projectId, materials, wbs });
        var items = (await g.ReadAsync<(long Id, string ItemNo, string ItemType, long? ParentItemId)>()).ToList();
        var lk = new BoqItemLookups
        {
            Uoms = (await g.ReadAsync<long>()).ToHashSet(),
        };
        foreach (var it in items)
        {
            lk.ItemNos[it.ItemNo] = it.Id;
            lk.ItemTypes[it.Id] = it.ItemType;
            lk.Parents[it.Id] = it.ParentItemId;
        }
        foreach (var m in await g.ReadAsync<(long Id, long BaseUomId, string Status)>()) lk.Materials[m.Id] = new MaterialUom(m.BaseUomId, m.Status);
        foreach (var c in await g.ReadAsync<long>()) lk.ActiveCostCodes.Add(c);
        foreach (var w in await g.ReadAsync<(long Id, string Status)>()) lk.Wbs[w.Id] = w.Status;
        return lk;
    }

    public Task<MaterialUom?> MaterialAsync(long tenantId, long materialId) =>
        FirstAsync<MaterialUom?>("SELECT BaseUomId, Status FROM mat.Material WHERE TenantId = @tenantId AND Id = @materialId AND IsDeleted = 0", new { tenantId, materialId });

    public Task<string?> WbsStatusAsync(long tenantId, long projectId, long wbsItemId) =>
        FirstAsync<string?>("SELECT Status FROM prj.WbsItem WHERE TenantId = @tenantId AND ProjectId = @projectId AND Id = @wbsItemId",
            new { tenantId, projectId, wbsItemId });

    public async Task<bool> UomUsableAsync(long tenantId, long uomId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM mat.Uom WHERE Id = @uomId AND (TenantId IS NULL OR TenantId = @tenantId)", new { tenantId, uomId }) > 0;

    private static readonly string CostCodeColumns = """
        SELECT c.Id, c.CostCode, c.CostName, c.ParentId, c.CostElement, c.IsActive, c.Description, c.CostBehavior, c.Variability, c.DefaultUomId,
               u.UomCode AS DefaultUomCode, c.AllocationRule, c.IsTimeRelated, c.SortOrder, RowVersion = 
        """ + RowVersionB64("c.RowVersion") + """

        FROM est.CostCode c LEFT JOIN mat.Uom u ON u.Id = c.DefaultUomId
        WHERE c.TenantId = @tenantId AND c.IsDeleted = 0
        """;

    public async Task<IReadOnlyList<CostCodeDto>> CostCodesAsync(long tenantId) =>
        (await QueryAsync<CostCodeDto>(CostCodeColumns + " ORDER BY c.SortOrder, c.CostCode", new { tenantId })).ToList();

    public Task<CostCodeDto?> CostCodeAsync(long tenantId, long id) => FirstAsync<CostCodeDto?>(CostCodeColumns + " AND c.Id = @id", new { tenantId, id });

    public async Task<bool> CostCodeExistsAsync(long tenantId, long id) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM est.CostCode WHERE TenantId = @tenantId AND Id = @id AND IsDeleted = 0 AND IsActive = 1", new { tenantId, id }) > 0;

    public Task LockCostCodeDefaultsAsync(long tenantId) =>
        ExecAsync("""
            DECLARE @r int;
            EXEC @r = sp_getapplock @Resource = @res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 30000;
            IF @r < 0 THROW 50001, N'Đang nạp danh mục CBS mặc định, vui lòng thử lại.', 1;
            """, new { res = $"est:cbs-defaults:{tenantId}" });

    public async Task<bool> CostCodeTakenAsync(long tenantId, string code) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM est.CostCode WHERE TenantId = @tenantId AND CostCode = @code AND IsDeleted = 0", new { tenantId, code }) > 0;

    public Task<long> InsertCostCodeAsync(long tenantId, CostCodeInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT est.CostCode(TenantId, CostCode, CostName, ParentId, CostElement, Description, CostBehavior, Variability, DefaultUomId, AllocationRule,
                IsTimeRelated, SortOrder, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @CostCode, @CostName, @ParentId, @CostElement, @Description, @behavior, @variability, @DefaultUomId, @rule, @IsTimeRelated,
                @SortOrder, @userId)
            """, new { tenantId, i.CostCode, i.CostName, i.ParentId, i.CostElement, i.Description, behavior = i.CostBehavior ?? "DIRECT",
                variability = i.Variability ?? "VARIABLE", i.DefaultUomId, rule = i.AllocationRule ?? "NONE", i.IsTimeRelated, i.SortOrder, userId });

    public async Task<bool> UpdateCostCodeAsync(long tenantId, long id, CostCodeInput i, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE est.CostCode SET CostCode = @CostCode, CostName = @CostName, ParentId = @ParentId, CostElement = @CostElement, Description = @Description,
                CostBehavior = @behavior, Variability = @variability, DefaultUomId = @DefaultUomId, AllocationRule = @rule, IsTimeRelated = @IsTimeRelated,
                SortOrder = @SortOrder, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE TenantId = @tenantId AND Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion
            """, new { tenantId, id, i.CostCode, i.CostName, i.ParentId, i.CostElement, i.Description, behavior = i.CostBehavior ?? "DIRECT",
                variability = i.Variability ?? "VARIABLE", i.DefaultUomId, rule = i.AllocationRule ?? "NONE", i.IsTimeRelated, i.SortOrder, rowVersion, userId }) == 1;

    public async Task<IReadOnlyList<long>> CostCodeSubtreeAsync(long tenantId, long id) =>
        (await QueryAsync<long>("""
            WITH t AS (
                SELECT Id FROM est.CostCode WHERE TenantId = @tenantId AND Id = @id AND IsDeleted = 0
                UNION ALL
                SELECT c.Id FROM est.CostCode c JOIN t ON c.ParentId = t.Id WHERE c.TenantId = @tenantId AND c.IsDeleted = 0)
            SELECT Id FROM t OPTION (MAXRECURSION 100)
            """, new { tenantId, id })).ToList();

    public Task SetCostCodesActiveAsync(long tenantId, IReadOnlyCollection<long> ids, bool active, long userId) =>
        ExecAsync("""
            UPDATE est.CostCode SET IsActive = @active, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE TenantId = @tenantId AND Id IN @ids AND IsDeleted = 0
            """, new { tenantId, ids, active, userId });

    public Task<IReadOnlyList<ReferenceCount>> CostCodeReferencesAsync(long id) => ReferencesAsync("est.CostCode", id);

    public Task SoftDeleteCostCodeAsync(long tenantId, long id, long userId) =>
        ExecAsync("""
            UPDATE est.CostCode SET IsDeleted = 1, IsActive = 0, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE TenantId = @tenantId AND Id = @id AND IsDeleted = 0
            """, new { tenantId, id, userId });

    /// <summary>M-14: serializes the estimates of one scope (company, BOQ number – every version of the BOQ –, estimate type) for the transaction.</summary>
    private Task LockEstimateScopeAsync(long companyId, string boqNo, string estimateType) =>
        ExecAsync("""
            DECLARE @r int;
            EXEC @r = sp_getapplock @Resource = @res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 30000;
            IF @r < 0 THROW 50001, N'Đang cập nhật phiên bản dự toán, vui lòng thử lại.', 1;
            """, new { res = $"est:estimate-scope:{companyId}:{boqNo}:{estimateType}" });

    /// <summary>The scope of an estimate: estimates of the same company, BOQ number (all versions of the BOQ) and estimate type.</summary>
    private const string SameScope = """
        FROM est.Estimate o JOIN est.Boq ob ON ob.Id = o.BoqId
        WHERE o.TenantId = @tenantId AND o.CompanyId = @companyId AND o.EstimateType = @estimateType AND ob.CompanyId = @companyId AND ob.BoqNo = @boqNo
        """;

    public async Task<long> InsertEstimateAsync(long tenantId, long companyId, string estimateNo, BoqHead boq, EstimateInput i, decimal total, long userId)
    {
        // M-14: the version is the next number of the scope (deleted estimates keep their number: a number is never reused)
        await LockEstimateScopeAsync(companyId, boq.BoqNo, i.EstimateType);
        return await ScalarAsync<long>($"""
            DECLARE @version int = 1 + ISNULL((SELECT MAX(o.VersionNo) {SameScope}), 0);
            INSERT est.Estimate(TenantId, CompanyId, EstimateNo, EstimateType, ProjectId, TenderPackageId, BoqId, VersionNo, DirectCost, OverheadPct, ProfitPct, VatPct,
                TotalAmount, CreatedBy, BoqContentRevision)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @estimateNo, @estimateType, @ProjectId, @TenderPackageId, @BoqId, @version, @direct, @OverheadPct, @ProfitPct, @VatPct, @total, @userId,
                @revision)
            """, new { tenantId, companyId, estimateNo, estimateType = i.EstimateType, boqNo = boq.BoqNo, boq.ProjectId, boq.TenderPackageId, i.BoqId,
                direct = boq.TotalAmount, i.OverheadPct, i.ProfitPct, i.VatPct, total, userId, revision = boq.ContentRevision });
    }

    public async Task<int?> NewestApprovedVersionAsync(long tenantId, long estimateId)
    {
        var e = await FirstAsync<(long CompanyId, string BoqNo, string EstimateType)?>("""
            SELECT e.CompanyId, b.BoqNo, e.EstimateType FROM est.Estimate e JOIN est.Boq b ON b.Id = e.BoqId WHERE e.TenantId = @tenantId AND e.Id = @estimateId
            """, new { tenantId, estimateId });
        if (e is not { } s) return null;
        return await ScalarAsync<int?>($"""
            SELECT MAX(o.VersionNo) {SameScope} AND o.Id <> @estimateId AND o.Status = N'APPROVED' AND o.IsDeleted = 0
            """, new { tenantId, companyId = s.CompanyId, boqNo = s.BoqNo, estimateType = s.EstimateType, estimateId });
    }

    public async Task<IReadOnlyList<long>> SupersedePreviousAsync(long tenantId, long estimateId, long userId)
    {
        var e = await FirstAsync<(long CompanyId, string BoqNo, string EstimateType)?>("""
            SELECT e.CompanyId, b.BoqNo, e.EstimateType FROM est.Estimate e JOIN est.Boq b ON b.Id = e.BoqId WHERE e.TenantId = @tenantId AND e.Id = @estimateId
            """, new { tenantId, estimateId });
        if (e is not { } s) return [];
        await LockEstimateScopeAsync(s.CompanyId, s.BoqNo, s.EstimateType);
        return (await QueryAsync<long>($"""
            UPDATE o SET o.Status = N'SUPERSEDED', o.UpdatedAt = sysutcdatetime(), o.UpdatedBy = @userId
            OUTPUT inserted.Id
            {SameScope} AND o.Id <> @estimateId AND o.Status = N'APPROVED' AND o.IsDeleted = 0
            """, new { tenantId, companyId = s.CompanyId, boqNo = s.BoqNo, estimateType = s.EstimateType, estimateId, userId })).ToList();
    }

    public Task<EstimateRow?> GetEstimateAsync(long tenantId, long companyId, long id) =>
        FirstAsync<EstimateRow?>("SELECT Id, BoqId, Status, CreatedBy, EstimateNo, TotalAmount, ProjectId, WorkflowInstanceId FROM est.Estimate WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND IsDeleted = 0",
            new { tenantId, companyId, id });

    public Task<EstimateDto?> GetEstimateDtoAsync(long tenantId, long id) =>
        FirstAsync<EstimateDto?>($"{EstimateSelect} WHERE e.TenantId = @tenantId AND e.Id = @id AND e.IsDeleted = 0", new { tenantId, id });

    public async Task<bool> SubmitEstimateAsync(long id, long instanceId, long userId) =>
        await ExecAsync("""
            UPDATE est.Estimate SET Status = N'PENDING_APPROVAL', WorkflowInstanceId = @instanceId, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'DRAFT'
            """, new { id, instanceId, userId }) == 1;

    public async Task<bool> DecideEstimateAsync(long id, long instanceId, string status, long userId) =>
        await ExecAsync("""
            UPDATE est.Estimate SET Status = @status, ApprovedAt = CASE WHEN @status = N'APPROVED' THEN sysutcdatetime() END, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'PENDING_APPROVAL' AND WorkflowInstanceId = @instanceId
            """, new { id, instanceId, status, userId }) == 1;
}
