using System.Text.Json;
using Conbase.Application.Abstractions;
using Conbase.Application.Estimates;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

/// <summary>The snapshot of an estimate (V078): direct cost lines, resources, its hash, and the exports log.</summary>
public sealed class EstimateSnapshotRepository(IDbSession db) : RepositoryBase(db), IEstimateSnapshotRepository
{
    public async Task<IReadOnlyList<SnapshotItem>> ItemsAsync(long boqId) =>
        (await QueryAsync<SnapshotItem>("""
            SELECT bi.Id, bi.ParentItemId, bi.ItemType, bi.ItemNo, bi.Description, bi.UomId, u.UomCode, bi.Quantity, bi.UnitPrice, bi.Amount, bi.PriceSource,
                   bi.MaterialCost, bi.LaborCost, bi.EquipmentCost, bi.CoefMaterial, bi.CoefLabor, bi.CoefEquipment, bi.CostCodeId, cc.CostElement AS CostCodeElement,
                   bi.MaterialId, bi.SortOrder
            FROM est.BoqItem bi LEFT JOIN mat.Uom u ON u.Id = bi.UomId LEFT JOIN est.CostCode cc ON cc.Id = bi.CostCodeId
            WHERE bi.BoqId = @boqId
            """, new { boqId })).ToList();

    public async Task<IReadOnlyList<SnapshotComponent>> ComponentsAsync(long boqId) =>
        (await QueryAsync<SnapshotComponent>("""
            SELECT c.BoqItemId, c.ResourceId, c.ComponentType, r.ResourceType, c.ResourceCode, c.ResourceName, c.UomText, r.UomId, r.MaterialId, c.Consumption,
                   c.UnitPrice, c.PriceMode, c.PriceSetCode, r.FuelResourceId, f.ResourceCode AS FuelCode, f.ResourceName AS FuelName, f.UomText AS FuelUomText,
                   r.FuelPerShift, c.SortOrder, c.WastagePct
            FROM est.BoqItemResource c
            JOIN est.BoqItem bi ON bi.Id = c.BoqItemId
            JOIN est.Resource r ON r.Id = c.ResourceId
            LEFT JOIN est.Resource f ON f.Id = r.FuelResourceId
            WHERE bi.BoqId = @boqId AND bi.ItemType <> N'SECTION' AND bi.PriceSource = N'ANALYSIS'
            """, new { boqId })).ToList();

    private const string LineColumns = "BoqItemId bigint, CostElement nvarchar(30), MaterialId bigint, CostCodeId bigint, Description nvarchar(1000), UomId bigint, NormQuantity decimal(19,6), Quantity decimal(19,6), UnitCost decimal(19,4), ItemNo nvarchar(50), UomText nvarchar(50), SortOrder int, SectionItemId bigint, SectionNo nvarchar(50), SectionName nvarchar(1000), PriceSource nvarchar(10)";

    private const string ResourceColumns = "BoqItemId bigint, ItemNo nvarchar(50), ItemDescription nvarchar(1000), SectionItemId bigint, SectionNo nvarchar(50), SectionName nvarchar(1000), ResourceId bigint, ComponentType nvarchar(20), ResourceType nvarchar(20), ResourceCode nvarchar(50), ResourceName nvarchar(500), UomText nvarchar(50), UomId bigint, MaterialId bigint, ItemQuantity decimal(19,6), Consumption decimal(19,6), Quantity decimal(28,6), UnitPrice decimal(19,4), Amount decimal(19,4), Coefficient decimal(9,4), PriceMode nvarchar(10), PriceSetCode nvarchar(50), FuelResourceId bigint, FuelCode nvarchar(50), FuelName nvarchar(500), FuelUomText nvarchar(50), FuelPerShift decimal(19,6), SortOrder int, WastagePct decimal(9,4), WastageQuantity decimal(28,6)";

    public async Task InsertAsync(long tenantId, long estimateId, IReadOnlyList<SnapshotLine> lines, IReadOnlyList<SnapshotResource> resources, long userId)
    {
        // D4-02: staged with SqlBulkCopy into temp tables of the same column types, then one INSERT … SELECT each (was 2 000-row JSON / XML chunks:
        // ~70 s for 100 000 lines × 3 resources on SQL Server 2014); values are converted as SQL Server converted the JSON / XML text (BulkStage)
        await BulkStage.CopyAsync(Db, "#snapLine", LineColumns, lines);
        await ExecAsync("""
            INSERT est.EstimateLine (TenantId, EstimateId, BoqItemId, CostElement, MaterialId, CostCodeId, Description, UomId, NormQuantity, Quantity, UnitCost,
                ItemNo, UomText, SortOrder, SectionItemId, SectionNo, SectionName, PriceSource, CreatedBy)
            SELECT @tenantId, @estimateId, j.BoqItemId, j.CostElement, j.MaterialId, j.CostCodeId, j.Description, j.UomId, j.NormQuantity, j.Quantity, j.UnitCost,
                j.ItemNo, j.UomText, j.SortOrder, j.SectionItemId, j.SectionNo, j.SectionName, j.PriceSource, @userId
            FROM #snapLine j;
            DROP TABLE #snapLine;
            """, new { tenantId, estimateId, userId });
        await BulkStage.CopyAsync(Db, "#snapRes", ResourceColumns, resources);
        await ExecAsync("""
            INSERT est.EstimateResource (TenantId, EstimateId, BoqItemId, ItemNo, ItemDescription, SectionItemId, SectionNo, SectionName, ResourceId, ComponentType,
                ResourceType, ResourceCode, ResourceName, UomText, UomId, MaterialId, ItemQuantity, Consumption, Quantity, UnitPrice, Amount, Coefficient,
                PriceMode, PriceSetCode, FuelResourceId, FuelCode, FuelName, FuelUomText, FuelPerShift, SortOrder, WastagePct, WastageQuantity)
            SELECT @tenantId, @estimateId, j.BoqItemId, j.ItemNo, j.ItemDescription, j.SectionItemId, j.SectionNo, j.SectionName, j.ResourceId, j.ComponentType,
                j.ResourceType, j.ResourceCode, j.ResourceName, j.UomText, j.UomId, j.MaterialId, j.ItemQuantity, j.Consumption, j.Quantity, j.UnitPrice,
                j.Amount, j.Coefficient, j.PriceMode, j.PriceSetCode, j.FuelResourceId, j.FuelCode, j.FuelName, j.FuelUomText, j.FuelPerShift, j.SortOrder,
                j.WastagePct, j.WastageQuantity
            FROM #snapRes j;
            DROP TABLE #snapRes;
            """, new { tenantId, estimateId });
    }

    /// <summary>One definition of the snapshot fingerprint, used when the estimate is made and before every export.</summary>
    public async Task<string> ComputeHashAsync(long estimateId) =>
        SqlCompat.Legacy ? Convert.ToHexString(await RowsSha256Async(new { estimateId }, await HasWastageAsync(estimateId)
            ? [.. LegacyHashQueries, LegacyWastageQuery] : LegacyHashQueries)).ToLowerInvariant() :
        (await ScalarAsync<string>("""
            SELECT LOWER(CONVERT(char(64), HASHBYTES('SHA2_256', CONCAT(
                (SELECT e.EstimateNo, e.VersionNo, e.BoqId, e.DirectCost, e.TotalAmount, e.CalcTemplateId, e.InputHash FROM est.Estimate e WHERE e.Id = @estimateId
                 FOR JSON PATH, WITHOUT_ARRAY_WRAPPER),
                (SELECT l.BoqItemId, l.CostElement, l.ItemNo, l.Description, l.UomText, l.NormQuantity, l.Quantity, l.UnitCost, l.Amount, l.CostCodeId,
                        l.MaterialId, l.SectionItemId, l.SortOrder, l.PriceSource
                 FROM est.EstimateLine l WHERE l.EstimateId = @estimateId ORDER BY l.Id FOR JSON PATH),
                (SELECT r.BoqItemId, r.ResourceId, r.ResourceType, r.ResourceCode, r.ResourceName, r.UomText, r.ItemQuantity, r.Consumption, r.Quantity,
                        r.UnitPrice, r.Amount, r.Coefficient, r.FuelCode, r.FuelPerShift
                 FROM est.EstimateResource r WHERE r.EstimateId = @estimateId ORDER BY r.Id FOR JSON PATH),
                (SELECT c.SortOrder, c.LineCode, c.LineName, c.Formula, c.RatePct, c.Amount, c.IsVisible
                 FROM est.EstimateCostLine c WHERE c.EstimateId = @estimateId ORDER BY c.SortOrder, c.Id FOR JSON PATH),
                (SELECT r.Id, r.WastagePct, r.WastageQuantity FROM est.EstimateResource r
                 WHERE r.EstimateId = @estimateId AND r.WastagePct IS NOT NULL ORDER BY r.Id FOR JSON PATH))), 2))
            """, new { estimateId }))!;

    /// <summary>SQL Server 2014 (no FOR JSON, HASHBYTES capped at 8000 bytes): the same four row sets, hashed in C#.</summary>
    private static readonly string[] LegacyHashQueries =
    [
        "SELECT e.EstimateNo, e.VersionNo, e.BoqId, e.DirectCost, e.TotalAmount, e.CalcTemplateId, e.InputHash FROM est.Estimate e WHERE e.Id = @estimateId",
        """
        SELECT l.BoqItemId, l.CostElement, l.ItemNo, l.Description, l.UomText, l.NormQuantity, l.Quantity, l.UnitCost, l.Amount, l.CostCodeId,
               l.MaterialId, l.SectionItemId, l.SortOrder, l.PriceSource
        FROM est.EstimateLine l WHERE l.EstimateId = @estimateId ORDER BY l.Id
        """,
        """
        SELECT r.BoqItemId, r.ResourceId, r.ResourceType, r.ResourceCode, r.ResourceName, r.UomText, r.ItemQuantity, r.Consumption, r.Quantity,
               r.UnitPrice, r.Amount, r.Coefficient, r.FuelCode, r.FuelPerShift
        FROM est.EstimateResource r WHERE r.EstimateId = @estimateId ORDER BY r.Id
        """,
        "SELECT c.SortOrder, c.LineCode, c.LineName, c.Formula, c.RatePct, c.Amount, c.IsVisible FROM est.EstimateCostLine c WHERE c.EstimateId = @estimateId ORDER BY c.SortOrder, c.Id",
    ];

    /// <summary>D4-01: the wastage of the resources is hashed only when there is some – the hash of an estimate without wastage does not change.</summary>
    private const string LegacyWastageQuery =
        "SELECT r.Id, r.WastagePct, r.WastageQuantity FROM est.EstimateResource r WHERE r.EstimateId = @estimateId AND r.WastagePct IS NOT NULL ORDER BY r.Id";

    private async Task<bool> HasWastageAsync(long estimateId) =>
        await ScalarAsync<int>("SELECT CASE WHEN EXISTS (SELECT 1 FROM est.EstimateResource WHERE EstimateId = @estimateId AND WastagePct IS NOT NULL) THEN 1 ELSE 0 END",
            new { estimateId }) == 1;

    public Task SetHashAsync(long estimateId, string hash) =>
        ExecAsync("UPDATE est.Estimate SET SnapshotHash = @hash WHERE Id = @estimateId", new { estimateId, hash });

    public Task<EstimateReportHead?> HeadAsync(long tenantId, long companyId, long estimateId) =>
        FirstAsync<EstimateReportHead?>("""
            SELECT e.Id, e.EstimateNo, e.EstimateType, e.VersionNo, e.Status, e.BoqId, b.BoqNo, b.BoqName, e.ProjectId, p.ProjectCode, p.ProjectName,
                   t.PackageCode, cu.CurrencyCode, e.DirectCost, e.TotalAmount, e.CreatedAt, u.FullName AS CreatedByName, e.ApprovedAt, e.SnapshotHash,
                   ct.TemplateName, ct.VersionNo AS TemplateVersion,
                   CAST(CASE WHEN e.BoqContentRevision IS NULL THEN CASE WHEN e.DirectCost <> b.TotalAmount THEN 1 ELSE 0 END
                             WHEN e.BoqContentRevision <> b.ContentRevision THEN 1 ELSE 0 END AS bit) AS IsStale
            FROM est.Estimate e
            JOIN est.Boq b ON b.Id = e.BoqId
            JOIN core.Currency cu ON cu.Id = b.CurrencyId
            LEFT JOIN prj.Project p ON p.Id = e.ProjectId
            LEFT JOIN tnd.TenderPackage t ON t.Id = b.TenderPackageId
            LEFT JOIN core.AppUser u ON u.Id = e.CreatedBy
            LEFT JOIN est.CalcTemplate ct ON ct.Id = e.CalcTemplateId
            WHERE e.TenantId = @tenantId AND e.CompanyId = @companyId AND e.Id = @estimateId AND e.IsDeleted = 0
            """, new { tenantId, companyId, estimateId });

    public async Task<IReadOnlyList<SnapshotLineRow>> LinesAsync(long estimateId) =>
        (await QueryAsync<SnapshotLineRow>("""
            SELECT BoqItemId, CostElement, Description, ItemNo, UomText, NormQuantity, Quantity, UnitCost, Amount, SortOrder, SectionItemId, SectionNo, SectionName,
                   PriceSource
            FROM est.EstimateLine WHERE EstimateId = @estimateId ORDER BY SortOrder, Id
            """, new { estimateId })).ToList();

    public async Task<IReadOnlyList<SnapshotResourceRow>> ResourcesAsync(long estimateId) =>
        (await QueryAsync<SnapshotResourceRow>("""
            SELECT r.BoqItemId, r.ItemNo, r.SectionItemId, r.SectionNo, r.SectionName, r.ComponentType, r.ResourceType, r.ResourceCode, r.ResourceName, r.UomText,
                   r.UomId, r.MaterialId, m.MaterialCode, m.BaseUomId, bu.UomCode AS BaseUomCode, r.Quantity, r.UnitPrice, r.Amount, r.Coefficient,
                   r.FuelResourceId, r.FuelCode, r.FuelName, r.FuelUomText, r.FuelPerShift, r.WastageQuantity
            FROM est.EstimateResource r
            LEFT JOIN mat.Material m ON m.Id = r.MaterialId
            LEFT JOIN mat.Uom bu ON bu.Id = m.BaseUomId
            WHERE r.EstimateId = @estimateId ORDER BY r.SortOrder, r.Id
            """, new { estimateId })).ToList();

    public Task InsertExportAsync(long tenantId, long estimateId, string format, string reportCode, string fileName, string fileSha256, string snapshotHash,
        int size, string status, long userId) =>
        ExecAsync("""
            INSERT est.EstimateExport (TenantId, EstimateId, Format, ReportCode, FileName, FileSha256, SnapshotHash, ByteSize, EstimateStatus, CreatedBy)
            VALUES (@tenantId, @estimateId, @format, @reportCode, @fileName, @fileSha256, @snapshotHash, @size, @status, @userId)
            """, new { tenantId, estimateId, format, reportCode, fileName, fileSha256, snapshotHash, size, status, userId });

    public async Task<IReadOnlyList<EstimateExportDto>> ExportsAsync(long estimateId) =>
        (await QueryAsync<EstimateExportDto>("""
            SELECT TOP 50 x.Id, x.Format, x.ReportCode, x.FileName, x.FileSha256, x.SnapshotHash, x.ByteSize, x.EstimateStatus, x.CreatedAt, u.FullName AS CreatedByName
            FROM est.EstimateExport x LEFT JOIN core.AppUser u ON u.Id = x.CreatedBy
            WHERE x.EstimateId = @estimateId ORDER BY x.Id DESC
            """, new { estimateId })).ToList();

    public Task<string?> UserNameAsync(long userId) =>
        FirstAsync<string?>("SELECT FullName FROM core.AppUser WHERE Id = @userId", new { userId });
}
