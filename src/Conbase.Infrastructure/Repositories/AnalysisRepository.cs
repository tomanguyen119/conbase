using System.Text.Json;
using Conbase.Application.Abstractions;
using Conbase.Application.Estimates;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Unit price analysis data access (V077). Lists travel as JSON (OPENJSON): one statement whatever the number of components.</summary>
public sealed class AnalysisRepository(IDbSession db) : RepositoryBase(db), IAnalysisRepository
{
    private const string ItemSelect = """
        SELECT i.Id, i.BoqId, i.ItemNo, i.ItemType, i.Description, u.UomCode, i.Quantity, i.UnitPrice, i.Amount, i.PriceSource, i.NormId, n.NormCode,
               ns.SetCode AS NormSetCode, i.CoefMaterial, i.CoefLabor, i.CoefEquipment, i.MaterialCost, i.LaborCost, i.EquipmentCost
        FROM est.BoqItem i LEFT JOIN mat.Uom u ON u.Id = i.UomId
        LEFT JOIN est.Norm n ON n.Id = i.NormId LEFT JOIN est.NormSet ns ON ns.Id = n.NormSetId AND ns.IsDeleted = 0
        """;

    public Task<AnalysisItemRow?> ItemAsync(long boqId, long itemId) =>
        FirstAsync<AnalysisItemRow?>($"{ItemSelect} WHERE i.BoqId = @boqId AND i.Id = @itemId", new { boqId, itemId });

    public async Task<IReadOnlyList<AnalysisComponentDto>> ComponentsAsync(long itemId) =>
        (await QueryAsync<AnalysisComponentDto>("""
            SELECT Id, ResourceId, ComponentType, ResourceCode, ResourceName, UomText, NormConsumption, Consumption, UnitPrice,
                   CAST(ROUND(CASE WHEN WastagePct IS NULL THEN Consumption * UnitPrice
                                   ELSE Consumption * (1 + WastagePct / 100) * UnitPrice END, 4) AS decimal(19,4)) AS Amount,
                   PriceMode, PriceSetId, PriceSetCode, ManualReason, AdjustReason, SortOrder, WastagePct
            FROM est.BoqItemResource WHERE BoqItemId = @itemId
            ORDER BY CASE ComponentType WHEN N'MATERIAL' THEN 1 WHEN N'LABOR' THEN 2 ELSE 3 END, SortOrder, Id
            """, new { itemId })).ToList();

    public async Task<IReadOnlyList<ResourceRef>> ResourcesAsync(long tenantId, IReadOnlyCollection<long> ids) =>
        ids.Count == 0 ? [] : (await QueryAsync<ResourceRef>($"""
            SELECT r.Id, r.ResourceCode, r.ResourceName, r.ResourceType, r.UomText FROM est.Resource r
            WHERE r.TenantId = @tenantId AND r.Id IN (SELECT CAST(j.value AS bigint) FROM {SqlCompat.OpenJson("@ids")} j)
            """, new { tenantId, ids = SqlCompat.ToJson(ids.Distinct()) })).ToList();

    public async Task<IReadOnlyList<BoqPriceSourceDto>> PriceSourcesAsync(long boqId) =>
        (await QueryAsync<BoqPriceSourceDto>("""
            SELECT s.Id AS PriceSetId, s.SetCode, s.SetName, s.SourceType, s.Status, bs.Priority, s.PeriodFrom, s.PeriodTo, cu.CurrencyCode,
                   (SELECT COUNT(*) FROM est.ResourcePrice rp WHERE rp.PriceSetId = s.Id) AS Prices, s.ProjectId
            FROM est.BoqPriceSource bs JOIN est.PriceSet s ON s.Id = bs.PriceSetId JOIN core.Currency cu ON cu.Id = s.CurrencyId
            WHERE bs.BoqId = @boqId ORDER BY bs.Priority
            """, new { boqId })).ToList();

    public async Task ReplacePriceSourcesAsync(long tenantId, long boqId, IReadOnlyList<long> priceSetIds, long userId)
    {
        await ExecAsync("DELETE FROM est.BoqPriceSource WHERE BoqId = @boqId", new { boqId });
        if (priceSetIds.Count == 0) return;
        await ExecAsync($"""
            INSERT est.BoqPriceSource (TenantId, BoqId, PriceSetId, Priority, CreatedBy)
            SELECT @tenantId, @boqId, CAST(j.value AS bigint), CAST(j.[key] AS int) + 1, @userId FROM {SqlCompat.OpenJson("@ids")} j
            OPTION (LOOP JOIN) -- khóa ngoại kiểm tra bằng seek, không quét est.Boq của BOQ khác đang bị khóa (V100)
            """, new { tenantId, boqId, userId, ids = SqlCompat.ToJson(priceSetIds) });
    }

    public async Task<IReadOnlyList<ResolvedPrice>> ResolvePricesAsync(IReadOnlyCollection<long> resourceIds, IReadOnlyList<long> priceSetIds, DateOnly priceDate)
    {
        if (resourceIds.Count == 0 || priceSetIds.Count == 0) return [];
        // only published books in effect on the price date (an archived or draft book, or one out of its period, is skipped – discovery C, B8)
        return (await QueryAsync<ResolvedPrice>($"""
            WITH sets AS (SELECT CAST(j.value AS bigint) AS PriceSetId, CAST(j.[key] AS int) AS Priority FROM {SqlCompat.OpenJson("@sets")} j),
            hits AS (
                SELECT rp.ResourceId, rp.PriceSetId, s.SetCode, rp.UnitPrice, ROW_NUMBER() OVER (PARTITION BY rp.ResourceId ORDER BY st.Priority) AS rn
                FROM est.ResourcePrice rp JOIN sets st ON st.PriceSetId = rp.PriceSetId JOIN est.PriceSet s ON s.Id = rp.PriceSetId
                WHERE rp.ResourceId IN (SELECT CAST(r.value AS bigint) FROM {SqlCompat.OpenJson("@resources")} r)
                  AND s.Status = N'PUBLISHED' AND s.IsDeleted = 0
                  AND (s.PeriodFrom IS NULL OR s.PeriodFrom <= @priceDate) AND (s.PeriodTo IS NULL OR s.PeriodTo >= @priceDate))
            SELECT ResourceId, PriceSetId, SetCode, UnitPrice FROM hits WHERE rn = 1
            """, new { sets = SqlCompat.ToJson(priceSetIds), resources = SqlCompat.ToJson(resourceIds.Distinct()), priceDate })).ToList();
    }

    public async Task<DateOnly?> PriceDateAsync(long boqId) =>
        await FirstAsync<DateTime?>("""
            SELECT CAST(f.PreparedDate AS datetime2(0)) FROM est.Boq b JOIN est.EstimateFile f ON f.Id = b.EstimateFileId WHERE b.Id = @boqId
            """, new { boqId }) is { } d ? DateOnly.FromDateTime(d) : null;

    private const string ComponentPayloadColumns =
        "ResourceId bigint '$.ResourceId', ComponentType nvarchar(20) '$.ComponentType', ResourceCode nvarchar(50) '$.ResourceCode', ResourceName nvarchar(500) '$.ResourceName', UomText nvarchar(50) '$.UomText', NormConsumption decimal(19,6) '$.NormConsumption', Consumption decimal(19,6) '$.Consumption', UnitPrice decimal(19,4) '$.UnitPrice', PriceMode nvarchar(10) '$.PriceMode', PriceSetId bigint '$.PriceSetId', PriceSetCode nvarchar(50) '$.PriceSetCode', ManualReason nvarchar(500) '$.ManualReason', AdjustReason nvarchar(500) '$.AdjustReason', SortOrder int '$.SortOrder', WastagePct decimal(9,4) '$.WastagePct'";

    public async Task ReplaceComponentsAsync(long tenantId, long itemId, IReadOnlyList<AnalysisComponentWrite> components, long userId)
    {
        await ExecAsync("DELETE FROM est.BoqItemResource WHERE BoqItemId = @itemId", new { itemId });
        if (components.Count == 0) return;
        await ExecAsync($"""
            INSERT est.BoqItemResource (TenantId, BoqItemId, ResourceId, ComponentType, ResourceCode, ResourceName, UomText, NormConsumption, Consumption, UnitPrice,
                PriceMode, PriceSetId, PriceSetCode, ManualReason, AdjustReason, SortOrder, WastagePct, CreatedBy)
            SELECT @tenantId, @itemId, j.ResourceId, j.ComponentType, j.ResourceCode, j.ResourceName, j.UomText, j.NormConsumption, j.Consumption, j.UnitPrice,
                j.PriceMode, j.PriceSetId, j.PriceSetCode, j.ManualReason, j.AdjustReason, j.SortOrder, j.WastagePct, @userId
            FROM {SqlCompat.OpenJson("@payload", ComponentPayloadColumns)} j
            """, new { tenantId, itemId, userId, payload = SqlCompat.ToJson(components) });
    }

    public Task SetItemAnalysisAsync(long itemId, string priceSource, long? normId, UnitCost? cost, decimal coefMaterial, decimal coefLabor,
        decimal coefEquipment, decimal unitPrice, long userId) =>
        ExecAsync("""
            UPDATE est.BoqItem SET PriceSource = @priceSource, NormId = @normId, MaterialCost = @material, LaborCost = @labor, EquipmentCost = @equipment,
                CoefMaterial = @coefMaterial, CoefLabor = @coefLabor, CoefEquipment = @coefEquipment, UnitPrice = @unitPrice, UpdatedAt = sysutcdatetime(),
                UpdatedBy = @userId
            WHERE Id = @itemId
            """, new { itemId, priceSource, normId, material = cost?.Material, labor = cost?.Labor, equipment = cost?.Equipment, coefMaterial, coefLabor,
                coefEquipment, unitPrice, userId });

    public async Task<IReadOnlyList<AnalysisItemRow>> AnalysedItemsAsync(long boqId) =>
        (await QueryAsync<AnalysisItemRow>($"""
            {ItemSelect} WHERE i.BoqId = @boqId AND i.PriceSource = N'ANALYSIS' ORDER BY i.SortOrder, i.ItemNo, i.Id
            """, new { boqId })).ToList();

    public async Task<IReadOnlyList<AnalysedComponentRow>> AnalysedComponentsAsync(long boqId) =>
        (await QueryAsync<AnalysedComponentRow>("""
            SELECT r.Id, r.BoqItemId, r.ResourceId, r.ComponentType, r.Consumption, r.UnitPrice, r.PriceMode, r.PriceSetId, r.WastagePct
            FROM est.BoqItemResource r JOIN est.BoqItem i ON i.Id = r.BoqItemId
            WHERE i.BoqId = @boqId AND i.PriceSource = N'ANALYSIS' ORDER BY r.BoqItemId, r.SortOrder, r.Id
            """, new { boqId })).ToList();

    private const string PricePayloadColumns =
        "Id bigint '$.Id', UnitPrice decimal(19,4) '$.UnitPrice', PriceSetId bigint '$.PriceSetId', PriceSetCode nvarchar(50) '$.PriceSetCode'";

    /// <summary>D4-02: chunks of <see cref="WriteChunk"/> rows – 300 000 components of a 100 000-line estimate stay well inside one statement's time and memory.</summary>
    public async Task UpdateComponentPricesAsync(IReadOnlyList<ComponentPriceWrite> rows, long userId)
    {
        foreach (var chunk in rows.Chunk(WriteChunk))
            await ExecAsync($"""
                UPDATE r SET UnitPrice = j.UnitPrice, PriceSetId = j.PriceSetId, PriceSetCode = j.PriceSetCode, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
                FROM est.BoqItemResource r
                JOIN {SqlCompat.OpenJson("@payload", PricePayloadColumns)} j ON j.Id = r.Id
                WHERE r.PriceMode = N'PRICESET'
                """, new { userId, payload = SqlCompat.ToJson(chunk) });
    }

    private const int WriteChunk = 10_000;

    private const string CostPayloadColumns =
        "Id bigint '$.Id', MaterialCost decimal(19,4) '$.MaterialCost', LaborCost decimal(19,4) '$.LaborCost', EquipmentCost decimal(19,4) '$.EquipmentCost', "
        + "UnitPrice decimal(19,4) '$.UnitPrice'";

    public async Task UpdateItemCostsAsync(IReadOnlyList<ItemCostWrite> rows, long userId)
    {
        foreach (var chunk in rows.Chunk(WriteChunk))
            await ExecAsync($"""
                UPDATE i SET PriceSource = N'ANALYSIS', MaterialCost = j.MaterialCost, LaborCost = j.LaborCost, EquipmentCost = j.EquipmentCost, UnitPrice = j.UnitPrice,
                    UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
                FROM est.BoqItem i JOIN {SqlCompat.OpenJson("@payload", CostPayloadColumns)} j ON j.Id = i.Id
                """, new { userId, payload = SqlCompat.ToJson(chunk) });
    }
}
