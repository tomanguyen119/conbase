using System.Text.Json;
using Conbase.Application.Abstractions;
using Conbase.Application.Estimates;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Estimate sheet data access. Id lists travel as JSON (OPENJSON) so batches of thousands of lines stay one statement each.</summary>
public sealed class BoqSheetRepository(IDbSession db) : RepositoryBase(db), IBoqSheetRepository
{
    private const string RowSelect = """
        SELECT i.Id, i.ParentItemId, i.ItemNo, i.ItemType, i.WorkCode, i.Description, i.Specification, i.UomId, u.UomCode, i.Quantity, i.UnitPrice, i.Amount,
               i.QuantitySource, i.MaterialId, m.MaterialCode, i.CostCodeId, cc.CostCode, i.WbsItemId, w.WbsCode, i.SortOrder, i.Note,
               (SELECT COUNT(*) FROM est.TakeoffLine tl WHERE tl.BoqItemId = i.Id) AS TakeoffLines, i.PriceSource,
               (SELECT COUNT(*) FROM est.BoqItemResource br WHERE br.BoqItemId = i.Id) AS AnalysisComponents
        FROM est.BoqItem i LEFT JOIN mat.Uom u ON u.Id = i.UomId LEFT JOIN mat.Material m ON m.Id = i.MaterialId LEFT JOIN est.CostCode cc ON cc.Id = i.CostCodeId
        LEFT JOIN prj.WbsItem w ON w.Id = i.WbsItemId
        """;

    private static SqlCompat.ListParameter Json(IEnumerable<long> ids) => SqlCompat.ToJson(ids.Distinct().ToArray());

    public Task<BoqSheetHead?> HeadAsync(long boqId) =>
        FirstAsync<BoqSheetHead?>("""
            SELECT b.Id, b.BoqNo, b.BoqName, b.BoqType, b.VersionNo, b.Status, b.IsLocked, b.ContentRevision, CAST(b.QuantityDecimals AS int) AS QuantityDecimals,
                   b.TotalAmount, cu.CurrencyCode, b.EstimateFileId, b.VariantCode
            FROM est.Boq b JOIN core.Currency cu ON cu.Id = b.CurrencyId WHERE b.Id = @boqId
            """, new { boqId });

    public async Task<(int Total, IReadOnlyList<BoqSheetRow> Rows)> RowsAsync(long boqId, int offset, int limit)
    {
        var total = await ScalarAsync<int>("SELECT COUNT(*) FROM est.BoqItem WHERE BoqId = @boqId", new { boqId });
        // D4-02: the page's ids are cut on the narrow index (BoqId, SortOrder, ItemNo, Id – V121) into a table variable first, then only those lines are read
        // with their lookups and counts (one query over the whole BOQ sorted every line again for every page: ~1 s per page at 100 000 lines; a CTE join
        // let the optimizer re-run the page cut per line and time out)
        var rows = await QueryAsync<BoqSheetRow>($"""
            DECLARE @page TABLE (Seq int IDENTITY(1,1) PRIMARY KEY, Id bigint NOT NULL);
            INSERT @page (Id)
            SELECT p.Id FROM est.BoqItem p WITH (INDEX (IX_est_BoqItem_Sheet)) WHERE p.BoqId = @boqId
            ORDER BY p.SortOrder, p.ItemNo, p.Id OFFSET @offset ROWS FETCH NEXT @limit ROWS ONLY;
            {RowSelect} JOIN @page pg ON pg.Id = i.Id WHERE i.BoqId = @boqId ORDER BY pg.Seq;
            """, new { boqId, offset, limit });
        return (total, rows.ToList());
    }

    public async Task<IReadOnlyList<BoqSheetRow>> RowsByIdsAsync(long boqId, IReadOnlyCollection<long> ids)
    {
        if (ids.Count == 0) return [];
        return (await QueryAsync<BoqSheetRow>($"""
            {RowSelect} JOIN {SqlCompat.OpenJson("@ids")} j ON CAST(j.value AS bigint) = i.Id WHERE i.BoqId = @boqId ORDER BY i.SortOrder, i.ItemNo, i.Id
            """, new { boqId, ids = Json(ids) })).ToList();
    }

    public Task<int?> LockDraftAsync(long boqId) =>
        FirstAsync<int?>("""
            SELECT ContentRevision FROM est.Boq WITH (UPDLOCK, ROWLOCK)
            WHERE Id = @boqId AND Status = N'DRAFT' AND IsLocked = 0 AND IsDeleted = 0
            """, new { boqId });

    /// <summary>
    /// Every table with a foreign key to est.BoqItem (from sys.foreign_keys, so later tables are covered) except the line's own takeoff, which is deleted with it,
    /// and the parent link (children are checked by the caller); copies in another BOQ (SourceItemId) count as a use.
    /// </summary>
    public async Task<IReadOnlyList<long>> ItemsInUseAsync(IReadOnlyCollection<long> ids)
    {
        if (ids.Count == 0) return [];
        var list = SqlCompat.OpenJson("@ids").Replace("'", "''");
        var sql = $"""
            DECLARE @q nvarchar(max);
            SELECT @q = STUFF((SELECT N' UNION ' + CAST(N'SELECT ' + QUOTENAME(c.name) + N' AS Id FROM ' + QUOTENAME(s.name) + N'.' + QUOTENAME(t.name)
                    + N' WHERE ' + QUOTENAME(c.name) + N' IN (SELECT CAST(j.value AS bigint) FROM {list} j)' AS nvarchar(max))
            FROM sys.foreign_key_columns fkc
            JOIN sys.tables t ON t.object_id = fkc.parent_object_id
            JOIN sys.schemas s ON s.schema_id = t.schema_id
            JOIN sys.columns c ON c.object_id = fkc.parent_object_id AND c.column_id = fkc.parent_column_id
            WHERE fkc.referenced_object_id = OBJECT_ID(N'est.BoqItem')
              AND NOT (t.object_id IN (OBJECT_ID(N'est.TakeoffLine'), OBJECT_ID(N'est.BoqItemResource')))
              AND NOT (t.object_id = OBJECT_ID(N'est.BoqItem') AND c.name = N'ParentItemId')
            FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 7, N'');
            IF @q IS NULL SELECT CAST(0 AS bigint) AS Id WHERE 1 = 0;
            ELSE EXEC sp_executesql @q, N'@ids {SqlCompat.ListParameterType}', @ids = @ids;
            """;
        return (await QueryAsync<long>(sql, new { ids = Json(ids) })).Distinct().ToList();
    }

    public Task DeleteItemsAsync(long boqId, IReadOnlyCollection<long> ids) =>
        ExecAsync($"""
            DECLARE @set TABLE (Id bigint PRIMARY KEY);
            INSERT @set SELECT DISTINCT CAST(j.value AS bigint) FROM {SqlCompat.OpenJson("@ids")} j;
            DELETE t FROM est.TakeoffLine t JOIN @set s ON s.Id = t.BoqItemId;
            DELETE r FROM est.BoqItemResource r JOIN @set s ON s.Id = r.BoqItemId;
            UPDATE i SET ParentItemId = NULL FROM est.BoqItem i JOIN @set s ON s.Id = i.Id WHERE i.BoqId = @boqId;
            DELETE i FROM est.BoqItem i JOIN @set s ON s.Id = i.Id WHERE i.BoqId = @boqId;
            """, new { boqId, ids = Json(ids) });

    public Task TemporaryItemNosAsync(long boqId, IReadOnlyCollection<long> ids) =>
        ExecAsync($"""
            UPDATE i SET ItemNo = CONCAT(N'~tmp~', i.Id) FROM est.BoqItem i JOIN {SqlCompat.OpenJson("@ids")} j ON CAST(j.value AS bigint) = i.Id WHERE i.BoqId = @boqId
            """, new { boqId, ids = Json(ids) });

    public Task<long> InsertItemAsync(long tenantId, long boqId, BoqItemInput i, string? workCode, string? note, long userId) =>
        ScalarAsync<long>("""
            INSERT est.BoqItem(TenantId, BoqId, ParentItemId, ItemNo, ItemType, Description, Specification, UomId, Quantity, UnitPrice, MaterialId, CostCodeId, SortOrder,
                WbsItemId, WorkCode, Note, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @boqId, @ParentItemId, @ItemNo, @ItemType, @Description, @Specification, @UomId, @Quantity, @UnitPrice, @MaterialId, @CostCodeId, @SortOrder,
                @WbsItemId, @workCode, @note, @userId)
            """, new { tenantId, boqId, i.ParentItemId, i.ItemNo, i.ItemType, i.Description, i.Specification, i.UomId, i.Quantity, i.UnitPrice, i.MaterialId, i.CostCodeId,
                i.SortOrder, i.WbsItemId, workCode, note, userId });

    public Task UpdateItemAsync(long boqId, long itemId, BoqItemInput i, string? workCode, string? note, long userId) =>
        ExecAsync("""
            UPDATE est.BoqItem SET ParentItemId = @ParentItemId, ItemNo = @ItemNo, ItemType = @ItemType, Description = @Description, Specification = @Specification,
                UomId = @UomId, Quantity = @Quantity, UnitPrice = @UnitPrice, MaterialId = @MaterialId, CostCodeId = @CostCodeId, SortOrder = @SortOrder,
                WbsItemId = @WbsItemId, WorkCode = @workCode, Note = @note, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @itemId AND BoqId = @boqId
            """, new { boqId, itemId, i.ParentItemId, i.ItemNo, i.ItemType, i.Description, i.Specification, i.UomId, i.Quantity, i.UnitPrice, i.MaterialId, i.CostCodeId,
                i.SortOrder, i.WbsItemId, workCode, note, userId });

    internal const string ItemPayloadColumns =
        "K int '$.K', Id bigint '$.Id', ParentItemId bigint '$.ParentItemId', ItemNo nvarchar(50) '$.ItemNo', ItemType nvarchar(30) '$.ItemType', "
        + "Description nvarchar(1000) '$.Description', Specification nvarchar(2000) '$.Specification', UomId bigint '$.UomId', Quantity decimal(19,6) '$.Quantity', "
        + "UnitPrice decimal(19,4) '$.UnitPrice', MaterialId bigint '$.MaterialId', CostCodeId bigint '$.CostCodeId', SortOrder int '$.SortOrder', "
        + "WbsItemId bigint '$.WbsItemId', WorkCode nvarchar(50) '$.WorkCode', Note nvarchar(1000) '$.Note'";

    /// <summary>Inserts the lines of the payload (<see cref="BoqItemWrite"/> as JSON) in the order of K and outputs (Id, ItemNo).</summary>
    internal static string InsertItemsSql => $"""
        INSERT est.BoqItem(TenantId, BoqId, ParentItemId, ItemNo, ItemType, Description, Specification, UomId, Quantity, UnitPrice, MaterialId, CostCodeId, SortOrder,
            WbsItemId, WorkCode, Note, CreatedBy)
        OUTPUT inserted.Id, inserted.ItemNo
        SELECT @tenantId, @boqId, j.ParentItemId, j.ItemNo, j.ItemType, j.Description, j.Specification, j.UomId, j.Quantity, j.UnitPrice, j.MaterialId, j.CostCodeId,
            j.SortOrder, j.WbsItemId, j.WorkCode, j.Note, @userId
        FROM {SqlCompat.OpenJson("@payload", ItemPayloadColumns)} j
        ORDER BY j.K
        """;

    /// <summary>D4-02: the new lines of a batch in one statement (a 5 000-line batch was 5 000 round trips); ids are given in the order of K.</summary>
    public async Task<IReadOnlyDictionary<string, long>> InsertItemsAsync(long tenantId, long boqId, IReadOnlyList<BoqItemWrite> rows, long userId)
    {
        if (rows.Count == 0) return new Dictionary<string, long>();
        var inserted = await QueryAsync<(long Id, string ItemNo)>(InsertItemsSql, new { tenantId, boqId, userId, payload = SqlCompat.ToJson(rows) });
        return inserted.ToDictionary(x => x.ItemNo, x => x.Id, StringComparer.Ordinal);
    }

    /// <summary>D4-02: the changed lines of a batch in one statement.</summary>
    public Task UpdateItemsAsync(long boqId, IReadOnlyList<BoqItemWrite> rows, long userId) =>
        rows.Count == 0 ? Task.CompletedTask : ExecAsync($"""
            UPDATE i SET ParentItemId = j.ParentItemId, ItemNo = j.ItemNo, ItemType = j.ItemType, Description = j.Description, Specification = j.Specification,
                UomId = j.UomId, Quantity = j.Quantity, UnitPrice = j.UnitPrice, MaterialId = j.MaterialId, CostCodeId = j.CostCodeId, SortOrder = j.SortOrder,
                WbsItemId = j.WbsItemId, WorkCode = j.WorkCode, Note = j.Note, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            FROM est.BoqItem i JOIN {SqlCompat.OpenJson("@payload", ItemPayloadColumns)} j ON j.Id = i.Id
            WHERE i.BoqId = @boqId
            """, new { boqId, userId, payload = SqlCompat.ToJson(rows) });

    private const string TakeoffSelect = """
        SELECT Id, SortOrder, Description, Formula, D1, D2, D3, [Count], Result, IsDeduction, Floor, Zone, SubZone, ComponentType, DrawingRef, Note
        FROM est.TakeoffLine
        """;

    public async Task<IReadOnlyList<TakeoffLineDto>> TakeoffAsync(long itemId) =>
        (await QueryAsync<TakeoffLineDto>($"{TakeoffSelect} WHERE BoqItemId = @itemId ORDER BY SortOrder, Id", new { itemId })).ToList();

    private sealed record TakeoffWithItem(long BoqItemId, long Id, int SortOrder, string? Description, string? Formula, decimal? D1, decimal? D2, decimal? D3,
        decimal? Count, decimal Result, bool IsDeduction, string? Floor, string? Zone, string? SubZone, string? ComponentType, string? DrawingRef, string? Note);

    public async Task<IReadOnlyList<(long BoqItemId, TakeoffLineDto Line)>> AllTakeoffAsync(long boqId) =>
        (await QueryAsync<TakeoffWithItem>("""
            SELECT t.BoqItemId, t.Id, t.SortOrder, t.Description, t.Formula, t.D1, t.D2, t.D3, t.[Count], t.Result, t.IsDeduction, t.Floor, t.Zone, t.SubZone,
                   t.ComponentType, t.DrawingRef, t.Note
            FROM est.TakeoffLine t JOIN est.BoqItem i ON i.Id = t.BoqItemId WHERE i.BoqId = @boqId ORDER BY t.BoqItemId, t.SortOrder, t.Id
            """, new { boqId }))
        .Select(t => (t.BoqItemId, new TakeoffLineDto(t.Id, t.SortOrder, t.Description, t.Formula, t.D1, t.D2, t.D3, t.Count, t.Result, t.IsDeduction, t.Floor,
            t.Zone, t.SubZone, t.ComponentType, t.DrawingRef, t.Note))).ToList();

    private const string TakeoffPayloadColumns = """
                sort int '$.sort', Description nvarchar(500) '$.Description', Formula nvarchar(500) '$.Formula', D1 decimal(19,6) '$.D1', D2 decimal(19,6) '$.D2',
                D3 decimal(19,6) '$.D3', [Count] decimal(19,6) '$.Count', Result decimal(19,6) '$.Result', IsDeduction bit '$.IsDeduction',
                Floor nvarchar(100) '$.Floor', Zone nvarchar(100) '$.Zone', SubZone nvarchar(100) '$.SubZone', ComponentType nvarchar(100) '$.ComponentType',
                DrawingRef nvarchar(255) '$.DrawingRef', Note nvarchar(1000) '$.Note'
                """;

    public async Task ReplaceTakeoffAsync(long tenantId, long itemId, IReadOnlyList<(TakeoffLineInput Line, decimal Result)> lines, long userId)
    {
        await ExecAsync("DELETE FROM est.TakeoffLine WHERE BoqItemId = @itemId", new { itemId });
        if (lines.Count == 0) return;
        var payload = SqlCompat.ToJson(lines.Select((x, i) => new
        {
            sort = (i + 1) * 10, x.Line.Description, x.Line.Formula, x.Line.D1, x.Line.D2, x.Line.D3, x.Line.Count, x.Result, x.Line.IsDeduction, x.Line.Floor,
            x.Line.Zone, x.Line.SubZone, x.Line.ComponentType, x.Line.DrawingRef, x.Line.Note,
        }));
        await ExecAsync($"""
            INSERT est.TakeoffLine(TenantId, BoqItemId, SortOrder, Description, Formula, D1, D2, D3, [Count], Result, IsDeduction, Floor, Zone, SubZone, ComponentType,
                DrawingRef, Note, CreatedBy)
            SELECT @tenantId, @itemId, j.sort, j.Description, j.Formula, j.D1, j.D2, j.D3, j.[Count], j.Result, j.IsDeduction, j.Floor, j.Zone, j.SubZone, j.ComponentType,
                j.DrawingRef, j.Note, @userId
            FROM {SqlCompat.OpenJson("@payload", TakeoffPayloadColumns)} j
            """, new { tenantId, itemId, userId, payload });
    }

    public Task SetQuantityAsync(long itemId, decimal quantity, string source, long userId) =>
        ExecAsync("""
            UPDATE est.BoqItem SET Quantity = @quantity, QuantitySource = @source, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @itemId
            """, new { itemId, quantity, source, userId });

    public async Task<IReadOnlyList<BoqCompareItem>> CompareItemsAsync(long boqId) =>
        (await QueryAsync<BoqCompareItem>("""
            SELECT i.Id, i.SourceItemId, i.ItemNo, i.ItemType, i.WorkCode, i.Description, u.UomCode, i.Quantity, i.UnitPrice, i.Amount, i.SortOrder,
                   i.ParentItemId, i.PriceSource, n.NormCode, i.MaterialCost, i.LaborCost, i.EquipmentCost,
                   COALESCE(tk.Cnt, 0) AS TakeoffCount, tk.Sig AS TakeoffSig
            FROM est.BoqItem i LEFT JOIN mat.Uom u ON u.Id = i.UomId LEFT JOIN est.Norm n ON n.Id = i.NormId
            -- takeoff signature: one grouped pass (count, checksum of the lines, total) – enough to tell that the takeoff of a matched line changed
            LEFT JOIN (SELECT t.BoqItemId, COUNT(*) AS Cnt,
                              CONCAT(CHECKSUM_AGG(BINARY_CHECKSUM(t.Description, t.Formula, t.D1, t.D2, t.D3, t.[Count], t.Result, t.IsDeduction, t.Floor, t.Zone)),
                                     N':', SUM(CASE WHEN t.IsDeduction = 1 THEN -t.Result ELSE t.Result END)) AS Sig
                       FROM est.TakeoffLine t JOIN est.BoqItem ti ON ti.Id = t.BoqItemId WHERE ti.BoqId = @boqId GROUP BY t.BoqItemId) tk ON tk.BoqItemId = i.Id
            WHERE i.BoqId = @boqId
            """, new { boqId })).ToList();

    public async Task<IReadOnlyList<BoqCompareResource>> CompareResourcesAsync(long boqId) =>
        (await QueryAsync<BoqCompareResource>("""
            SELECT r.BoqItemId, r.ResourceId, r.ComponentType, r.ResourceCode, r.ResourceName, r.UomText, r.Consumption, r.UnitPrice
            FROM est.BoqItemResource r JOIN est.BoqItem i ON i.Id = r.BoqItemId
            WHERE i.BoqId = @boqId ORDER BY r.BoqItemId, r.SortOrder, r.Id
            """, new { boqId })).ToList();
}
