using System.Text;
using System.Text.Json;
using Conbase.Application.Abstractions;
using Conbase.Application.Estimates;
using Conbase.Application.Tenders;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;
using Dapper;

namespace Conbase.Infrastructure.Repositories;

/// <summary>The estimating library (V076). Tenant-level; project books are filtered by the project scope. Large sets travel as JSON (OPENJSON).</summary>
public sealed class LibraryRepository(IDbSession db) : RepositoryBase(db), ILibraryRepository
{
    private const int ChunkNorms = 1000, ChunkRows = 2000;

    // ============================================================== legal documents

    public async Task<IReadOnlyList<LegalDocRow>> LegalDocsAsync(long tenantId) =>
        (await QueryAsync<LegalDocRow>($"""
            SELECT l.Id, l.DocNo, l.Title, l.DocKind, l.Issuer, l.Province, l.IssuedDate, l.EffectiveFrom, l.EffectiveTo, l.ReplacedById, l.AmendsId,
                   l.DocumentId, d.Title AS DocumentName, l.Note, l.VerifiedBy, vu.FullName AS VerifiedByName, l.VerifiedAt, l.VerificationNote,
                   {RowVersionB64("l.RowVersion")} AS RowVersion,
                   (SELECT COUNT(*) FROM est.NormSet s WHERE s.LegalDocumentId = l.Id AND s.IsDeleted = 0)
                   + (SELECT COUNT(*) FROM est.PriceSet s WHERE s.LegalDocumentId = l.Id AND s.IsDeleted = 0) AS UsedBy
            FROM est.LegalDocument l
            LEFT JOIN doc.Document d ON d.Id = l.DocumentId
            LEFT JOIN core.AppUser vu ON vu.Id = l.VerifiedBy
            WHERE l.TenantId = @tenantId AND l.IsDeleted = 0
            """, new { tenantId })).ToList();

    public async Task<bool> LegalDocNoTakenAsync(long tenantId, string docNo, long? exceptId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM est.LegalDocument WHERE TenantId = @tenantId AND DocNo = @docNo AND IsDeleted = 0 AND (@exceptId IS NULL OR Id <> @exceptId)
            """, new { tenantId, docNo, exceptId }) > 0;

    public async Task<bool> DocumentExistsAsync(long tenantId, long documentId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM doc.Document WHERE Id = @documentId AND TenantId = @tenantId AND IsDeleted = 0",
            new { tenantId, documentId }) > 0;

    public Task<long> InsertLegalAsync(long tenantId, LegalDocInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT est.LegalDocument (TenantId, DocNo, Title, DocKind, Issuer, Province, IssuedDate, EffectiveFrom, EffectiveTo, ReplacedById, AmendsId,
                DocumentId, Note, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @DocNo, @Title, @DocKind, @Issuer, @Province, @IssuedDate, @EffectiveFrom, @EffectiveTo, @ReplacedById, @AmendsId,
                @DocumentId, @Note, @userId);
            """, new { tenantId, i.DocNo, i.Title, i.DocKind, i.Issuer, i.Province, i.IssuedDate, i.EffectiveFrom, i.EffectiveTo, i.ReplacedById, i.AmendsId,
            i.DocumentId, i.Note, userId });

    public async Task<bool> UpdateLegalAsync(long id, LegalDocInput i, byte[] rowVersion, bool clearVerification, long userId) =>
        await ExecAsync("""
            UPDATE est.LegalDocument SET DocNo = @DocNo, Title = @Title, DocKind = @DocKind, Issuer = @Issuer, Province = @Province, IssuedDate = @IssuedDate,
                EffectiveFrom = @EffectiveFrom, EffectiveTo = @EffectiveTo, ReplacedById = @ReplacedById, AmendsId = @AmendsId, DocumentId = @DocumentId,
                Note = @Note, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId,
                VerifiedBy = CASE WHEN @clear = 1 THEN NULL ELSE VerifiedBy END, VerifiedAt = CASE WHEN @clear = 1 THEN NULL ELSE VerifiedAt END,
                VerificationNote = CASE WHEN @clear = 1 THEN NULL ELSE VerificationNote END
            WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion
            """, new { id, i.DocNo, i.Title, i.DocKind, i.Issuer, i.Province, i.IssuedDate, i.EffectiveFrom, i.EffectiveTo, i.ReplacedById, i.AmendsId,
            i.DocumentId, i.Note, userId, rowVersion, clear = clearVerification }) == 1;

    public async Task<bool> VerifyLegalAsync(long id, byte[] rowVersion, string? note, long userId) =>
        await ExecAsync("""
            UPDATE est.LegalDocument SET VerifiedBy = @userId, VerifiedAt = sysutcdatetime(), VerificationNote = @note, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion
            """, new { id, rowVersion, note, userId }) == 1;

    public async Task<bool> LegalReferencedAsync(long id) =>
        await ScalarAsync<int>("""
            SELECT CASE WHEN EXISTS (SELECT 1 FROM est.LegalDocument WHERE (ReplacedById = @id OR AmendsId = @id) AND IsDeleted = 0)
                          OR EXISTS (SELECT 1 FROM est.NormSet WHERE LegalDocumentId = @id AND IsDeleted = 0)
                          OR EXISTS (SELECT 1 FROM est.PriceSet WHERE LegalDocumentId = @id AND IsDeleted = 0) THEN 1 ELSE 0 END
            """, new { id }) == 1;

    /// <summary>Soft delete; links from deleted documents to it are cleared so the chain stays consistent.</summary>
    public Task DeleteLegalAsync(long id, long userId) =>
        ExecAsync("""
            UPDATE est.LegalDocument SET ReplacedById = NULL WHERE ReplacedById = @id AND IsDeleted = 1;
            UPDATE est.LegalDocument SET AmendsId = NULL WHERE AmendsId = @id AND IsDeleted = 1;
            UPDATE est.LegalDocument SET IsDeleted = 1, ReplacedById = NULL, AmendsId = NULL, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id;
            """, new { id, userId });

    // ============================================================== resources

    private static readonly Dictionary<string, string> ResourceSorts = new()
    {
        ["resourceCode"] = "r.ResourceCode", ["resourceName"] = "r.ResourceName", ["resourceType"] = "r.ResourceType", ["uomText"] = "r.UomText",
    };

    private static string ResourceSelect => $"""
        SELECT r.Id, r.ResourceCode, r.ResourceName, r.ResourceType, r.UomText, r.UomId, u.UomCode, r.MaterialId, m.MaterialCode, m.MaterialName, r.Grade,
               r.Specification, r.FuelResourceId, f.ResourceCode AS FuelResourceCode, r.FuelPerShift, r.IsActive, {RowVersionB64("r.RowVersion")} AS RowVersion,
               (SELECT COUNT(*) FROM est.NormComponent c WHERE c.ResourceId = r.Id) AS UsedInNorms,
               (SELECT COUNT(*) FROM est.ResourcePrice rp WHERE rp.ResourceId = r.Id) AS UsedInPrices
        FROM est.Resource r
        LEFT JOIN mat.Uom u ON u.Id = r.UomId
        LEFT JOIN mat.Material m ON m.Id = r.MaterialId
        LEFT JOIN est.Resource f ON f.Id = r.FuelResourceId
        """;

    /// <summary>"Every word" predicate on a SearchKey column (words already folded), with parameters w0…w7.</summary>
    private static string WordsPredicate(string column, IReadOnlyList<string> words, DynamicParameters p)
    {
        if (words.Count == 0) return "1 = 1";
        var sb = new StringBuilder();
        for (var k = 0; k < words.Count; k++)
        {
            if (k > 0) sb.Append(" AND ");
            sb.Append($"{column} LIKE @w{k}");
            p.Add($"w{k}", Like(words[k]));
        }
        return sb.ToString();
    }

    public async Task<PagedResult<ResourceDto>> ResourcesAsync(long tenantId, ResourceQuery q)
    {
        var p = new DynamicParameters(new { tenantId, type = q.ResourceType, active = q.Active, q.Offset, q.PageSize, code = Like(q.Search) });
        var words = WordsPredicate("r.SearchKey", LibrarySearch.Words(q.Search), p);
        var where = $"r.TenantId = @tenantId AND (@type IS NULL OR r.ResourceType = @type) AND (@active IS NULL OR r.IsActive = @active) " +
                    $"AND (@code IS NULL OR r.ResourceCode LIKE @code OR ({words}))";
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM est.Resource r WHERE {where}", p);
        var order = q.ResolveSort(ResourceSorts, "r.ResourceCode");
        var items = await QueryAsync<ResourceDto>($"{ResourceSelect} WHERE {where} ORDER BY {order}, r.Id OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY", p);
        return new PagedResult<ResourceDto>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<ResourceDto?> ResourceAsync(long tenantId, long id) =>
        FirstAsync<ResourceDto?>($"{ResourceSelect} WHERE r.TenantId = @tenantId AND r.Id = @id", new { tenantId, id });

    public async Task<bool> ResourceCodeTakenAsync(long tenantId, string code, long? exceptId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM est.Resource WHERE TenantId = @tenantId AND ResourceCode = @code AND (@exceptId IS NULL OR Id <> @exceptId)",
            new { tenantId, code, exceptId }) > 0;

    public Task<long> InsertResourceAsync(long tenantId, ResourceInput i, long? uomId, string searchKey, long userId) =>
        ScalarAsync<long>("""
            INSERT est.Resource (TenantId, ResourceCode, ResourceName, ResourceType, UomText, UomId, MaterialId, Grade, Specification, FuelResourceId,
                FuelPerShift, SearchKey, IsActive, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @ResourceCode, @ResourceName, @ResourceType, @UomText, @uomId, @MaterialId, @Grade, @Specification, @FuelResourceId,
                @FuelPerShift, @searchKey, @IsActive, @userId);
            """, new { tenantId, i.ResourceCode, i.ResourceName, i.ResourceType, i.UomText, uomId, i.MaterialId, i.Grade, i.Specification, i.FuelResourceId,
            i.FuelPerShift, searchKey = Cut(searchKey, 700), i.IsActive, userId });

    public async Task<bool> UpdateResourceAsync(long id, ResourceInput i, long? uomId, string searchKey, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE est.Resource SET ResourceCode = @ResourceCode, ResourceName = @ResourceName, ResourceType = @ResourceType, UomText = @UomText, UomId = @uomId,
                MaterialId = @MaterialId, Grade = @Grade, Specification = @Specification, FuelResourceId = @FuelResourceId, FuelPerShift = @FuelPerShift,
                SearchKey = @searchKey, IsActive = @IsActive, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion
            """, new { id, i.ResourceCode, i.ResourceName, i.ResourceType, i.UomText, uomId, i.MaterialId, i.Grade, i.Specification, i.FuelResourceId,
            i.FuelPerShift, searchKey = Cut(searchKey, 700), i.IsActive, userId, rowVersion }) == 1;

    public async Task<bool> DeleteResourceAsync(long id) =>
        await ExecAsync("""
            DELETE FROM est.Resource WHERE Id = @id AND NOT EXISTS (SELECT 1 FROM est.Resource f WHERE f.FuelResourceId = @id)
              AND NOT EXISTS (SELECT 1 FROM est.BoqItemResource b WHERE b.ResourceId = @id)
            """, new { id }) == 1;

    public async Task<bool> MaterialExistsAsync(long tenantId, long materialId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM mat.Material WHERE Id = @materialId AND TenantId = @tenantId AND IsDeleted = 0", new { tenantId, materialId }) > 0;

    public async Task<IReadOnlyList<UomRef>> UomsAsync(long tenantId) =>
        (await QueryAsync<UomRef>("SELECT Id, UomCode AS Code, UomName AS Name FROM mat.Uom WHERE TenantId IS NULL OR TenantId = @tenantId ORDER BY UomCode",
            new { tenantId })).ToList();

    public async Task<IReadOnlyList<ResourceKey>> ResourceKeysAsync(long tenantId) =>
        (await QueryAsync<ResourceKey>("SELECT Id, ResourceCode, ResourceName, ResourceType, UomText FROM est.Resource WHERE TenantId = @tenantId",
            new { tenantId })).ToList();

    public async Task<int> CountResourcesAsync(long tenantId, IReadOnlyCollection<long> ids) =>
        ids.Count == 0 ? 0 : await ScalarAsync<int>($"""
            SELECT COUNT(*) FROM est.Resource r JOIN (SELECT DISTINCT CAST(x.value AS bigint) AS Id FROM {SqlCompat.OpenJson("@ids")} x) j ON j.Id = r.Id WHERE r.TenantId = @tenantId
            """, new { tenantId, ids = SqlCompat.ToJson(ids) });

    public async Task<int> MaxCodeNumberAsync(long tenantId, string prefix) =>
        await ScalarAsync<int?>("""
            SELECT MAX(TRY_CAST(SUBSTRING(ResourceCode, LEN(@prefix) + 1, 50) AS int)) FROM est.Resource
            WHERE TenantId = @tenantId AND ResourceCode LIKE @pattern
            """, new { tenantId, prefix, pattern = prefix + "[0-9]%" }) ?? 0;

    public async Task<IReadOnlyDictionary<string, long>> InsertResourcesAsync(long tenantId, IReadOnlyList<NewResourceRow> rows, long userId)
    {
        var result = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var chunk in rows.Chunk(ChunkRows))
        {
            var json = SqlCompat.ToJson(chunk.Select(r => new
            {
                c = r.ResourceCode, n = r.ResourceName, t = r.ResourceType, u = r.UomText, uid = r.UomId, k = Cut(r.SearchKey, 700),
            }));
            var ids = await QueryAsync<(string Code, long Id)>($"""
                INSERT est.Resource (TenantId, ResourceCode, ResourceName, ResourceType, UomText, UomId, SearchKey, CreatedBy)
                OUTPUT inserted.ResourceCode, inserted.Id
                SELECT @tenantId, j.c, j.n, j.t, j.u, j.uid, j.k, @userId
                FROM {SqlCompat.OpenJson("@json", "c nvarchar(50), n nvarchar(500), t nvarchar(20), u nvarchar(30), uid bigint, k nvarchar(700)")} j
                """, new { tenantId, json, userId });
            foreach (var (code, id) in ids) result[code] = id;
        }
        return result;
    }

    // ============================================================== norm books

    private static readonly Dictionary<string, string> SetSorts = new()
    {
        ["setCode"] = "s.SetCode", ["setName"] = "s.SetName", ["sourceType"] = "s.SourceType", ["status"] = "s.Status", ["effectiveFrom"] = "s.EffectiveFrom",
        ["createdAt"] = "s.CreatedAt",
    };

    private static string NormSetSelect => $"""
        SELECT s.Id, s.SetCode, s.SetName, s.SourceType, s.LegalDocumentId, l.DocNo AS LegalDocNo, s.VersionLabel, s.Province, s.EffectiveFrom, s.EffectiveTo,
               s.ParentSetId, ps.SetCode AS ParentSetCode, s.ProjectId, p.ProjectCode, s.Description, s.Status, s.LegalOverrideReason, s.PublishedAt,
               pu.FullName AS PublishedByName,
               (SELECT COUNT(*) FROM est.Norm n WHERE n.NormSetId = s.Id) AS Norms,
               (SELECT COUNT(*) FROM est.Norm n JOIN est.NormComponent c ON c.NormId = n.Id WHERE n.NormSetId = s.Id) AS Components,
               {RowVersionB64("s.RowVersion")} AS RowVersion, s.CreatedAt
        FROM est.NormSet s
        LEFT JOIN est.LegalDocument l ON l.Id = s.LegalDocumentId
        LEFT JOIN est.NormSet ps ON ps.Id = s.ParentSetId
        LEFT JOIN prj.Project p ON p.Id = s.ProjectId
        LEFT JOIN core.AppUser pu ON pu.Id = s.PublishedBy
        """;

    public async Task<PagedResult<NormSetRow>> NormSetsAsync(long tenantId, NormSetQuery q, ProjectScope scope, long userId)
    {
        var where = $"""
            s.TenantId = @tenantId AND s.IsDeleted = 0 AND (@source IS NULL OR s.SourceType = @source) AND (@status IS NULL OR s.Status = @status)
            AND (@projectId IS NULL OR s.ProjectId = @projectId)
            AND (@search IS NULL OR s.SetCode LIKE @search OR s.SetName LIKE @search OR s.Province LIKE @search OR s.VersionLabel LIKE @search)
            AND (s.ProjectId IS NULL OR {ScopeSql.ProjectPredicate})
            """;
        var p = ScopeSql.Params(scope, userId, new { tenantId, source = q.SourceType, status = q.Status, projectId = q.ProjectId, search = Like(q.Search), q.Offset, q.PageSize });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM est.NormSet s LEFT JOIN prj.Project p ON p.Id = s.ProjectId WHERE {where}", p);
        var order = q.Sort is null || !SetSorts.ContainsKey(q.Sort) ? "s.SourceType, s.SetCode" : q.ResolveSort(SetSorts, "s.SetCode");
        var items = await QueryAsync<NormSetRow>($"{NormSetSelect} WHERE {where} ORDER BY {order}, s.Id OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY", p);
        return new PagedResult<NormSetRow>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<NormSetRow?> NormSetAsync(long tenantId, long id) =>
        FirstAsync<NormSetRow?>($"{NormSetSelect} WHERE s.TenantId = @tenantId AND s.Id = @id AND s.IsDeleted = 0", new { tenantId, id });

    public async Task<bool> NormSetCodeTakenAsync(long tenantId, string code, long? exceptId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM est.NormSet WHERE TenantId = @tenantId AND SetCode = @code AND IsDeleted = 0 AND (@exceptId IS NULL OR Id <> @exceptId)
            """, new { tenantId, code, exceptId }) > 0;

    public Task<long> InsertNormSetAsync(long tenantId, NormSetInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT est.NormSet (TenantId, SetCode, SetName, SourceType, LegalDocumentId, VersionLabel, Province, EffectiveFrom, EffectiveTo, ParentSetId,
                ProjectId, Description, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @SetCode, @SetName, @SourceType, @LegalDocumentId, @VersionLabel, @Province, @EffectiveFrom, @EffectiveTo, @CopyFromSetId,
                @ProjectId, @Description, @userId);
            """, new { tenantId, i.SetCode, i.SetName, i.SourceType, i.LegalDocumentId, i.VersionLabel, i.Province, i.EffectiveFrom, i.EffectiveTo,
            i.CopyFromSetId, i.ProjectId, i.Description, userId });

    public async Task<bool> UpdateNormSetAsync(long id, NormSetInput i, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE est.NormSet SET SetCode = @SetCode, SetName = @SetName, LegalDocumentId = @LegalDocumentId, VersionLabel = @VersionLabel, Province = @Province,
                EffectiveFrom = @EffectiveFrom, EffectiveTo = @EffectiveTo, Description = @Description, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion
            """, new { id, i.SetCode, i.SetName, i.LegalDocumentId, i.VersionLabel, i.Province, i.EffectiveFrom, i.EffectiveTo, i.Description, userId,
            rowVersion }) == 1;

    public async Task<bool> SetNormSetStatusAsync(long id, string status, byte[] rowVersion, string? overrideReason, long userId) =>
        await ExecAsync("""
            UPDATE est.NormSet SET Status = @status, LegalOverrideReason = @overrideReason,
                PublishedAt = CASE WHEN @status = N'PUBLISHED' THEN sysutcdatetime() ELSE PublishedAt END,
                PublishedBy = CASE WHEN @status = N'PUBLISHED' THEN @userId ELSE PublishedBy END,
                UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion
            """, new { id, status, rowVersion, overrideReason, userId }) == 1;

    /// <summary>Copies every norm (and its components) of a book into another one; each copy keeps SourceNormId.</summary>
    public async Task<int> CopyNormsAsync(long fromSetId, long toSetId, long userId)
    {
        var n = await ExecAsync("""
            INSERT est.Norm (NormSetId, NormCode, WorkName, UomText, UomId, Chapter, WorkContent, TechNote, SourceNormId, SearchKey, UpdatedBy)
            SELECT @toSetId, NormCode, WorkName, UomText, UomId, Chapter, WorkContent, TechNote, Id, SearchKey, @userId FROM est.Norm WHERE NormSetId = @fromSetId
            """, new { fromSetId, toSetId, userId });
        await ExecAsync("""
            INSERT est.NormComponent (NormId, ResourceId, ComponentType, Consumption, SortOrder, Note, WastagePct)
            SELECT n.Id, c.ResourceId, c.ComponentType, c.Consumption, c.SortOrder, c.Note, c.WastagePct
            FROM est.Norm n JOIN est.NormComponent c ON c.NormId = n.SourceNormId
            WHERE n.NormSetId = @toSetId
            """, new { toSetId });
        return n;
    }

    public async Task<bool> HasChildSetsAsync(long id) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM est.NormSet WHERE ParentSetId = @id AND IsDeleted = 0", new { id }) > 0;

    public async Task<bool> NormsReferencedOutsideAsync(long setId) =>
        await ScalarAsync<int>("""
            SELECT CASE WHEN EXISTS (SELECT 1 FROM est.Norm c JOIN est.Norm s ON s.Id = c.SourceNormId WHERE s.NormSetId = @setId AND c.NormSetId <> @setId)
                   THEN 1 ELSE 0 END
            """, new { setId }) == 1;

    /// <summary>Removes the norms of a (draft) book and soft-deletes the book.</summary>
    public Task DeleteNormSetAsync(long id, long userId) =>
        ExecAsync("""
            DELETE c FROM est.NormComponent c JOIN est.Norm n ON n.Id = c.NormId WHERE n.NormSetId = @id;
            UPDATE est.Norm SET SourceNormId = NULL WHERE NormSetId = @id AND SourceNormId IN (SELECT Id FROM est.Norm WHERE NormSetId = @id);
            DELETE FROM est.Norm WHERE NormSetId = @id;
            UPDATE est.NormSet SET IsDeleted = 1, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id;
            """, new { id, userId });

    // ------------------------------------------------------------------ norms

    private static readonly Dictionary<string, string> NormSorts = new()
    {
        ["normCode"] = "n.NormCode", ["workName"] = "n.WorkName", ["chapter"] = "n.Chapter",
    };

    public async Task<PagedResult<NormListItem>> NormsAsync(long setId, NormQuery q)
    {
        var p = new DynamicParameters(new { setId, chapter = q.Chapter, q.Offset, q.PageSize, code = string.IsNullOrWhiteSpace(q.Search) ? null : q.Search.Trim() + "%" });
        var words = WordsPredicate("n.SearchKey", LibrarySearch.Words(q.Search), p);
        var where = $"n.NormSetId = @setId AND (@chapter IS NULL OR n.Chapter = @chapter) AND (@code IS NULL OR n.NormCode LIKE @code OR ({words}))";
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM est.Norm n WHERE {where}", p);
        var order = q.ResolveSort(NormSorts, "n.NormCode");
        // Changed: an inherited norm whose name, unit or components differ from the norm it was copied from
        var items = await QueryAsync<NormListItem>($"""
            SELECT n.Id, n.NormCode, n.WorkName, n.UomText, n.Chapter, (SELECT COUNT(*) FROM est.NormComponent c WHERE c.NormId = n.Id) AS Components,
                   n.SourceNormId,
                   CAST(CASE WHEN n.SourceNormId IS NULL THEN 0
                        WHEN src.WorkName <> n.WorkName OR src.UomText <> n.UomText THEN 1
                        WHEN EXISTS (SELECT c.ResourceId, c.Consumption, c.WastagePct FROM est.NormComponent c WHERE c.NormId = n.Id
                                     EXCEPT SELECT c.ResourceId, c.Consumption, c.WastagePct FROM est.NormComponent c WHERE c.NormId = n.SourceNormId) THEN 1
                        WHEN EXISTS (SELECT c.ResourceId, c.Consumption, c.WastagePct FROM est.NormComponent c WHERE c.NormId = n.SourceNormId
                                     EXCEPT SELECT c.ResourceId, c.Consumption, c.WastagePct FROM est.NormComponent c WHERE c.NormId = n.Id) THEN 1
                        ELSE 0 END AS bit) AS Changed
            FROM est.Norm n LEFT JOIN est.Norm src ON src.Id = n.SourceNormId
            WHERE {where} ORDER BY {order}, n.Id OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<NormListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public async Task<IReadOnlyList<string>> ChaptersAsync(long setId) =>
        (await QueryAsync<string>("SELECT DISTINCT Chapter FROM est.Norm WHERE NormSetId = @setId AND Chapter IS NOT NULL ORDER BY Chapter", new { setId })).ToList();

    private sealed record NormHead(long Id, long NormSetId, string SetCode, string SourceType, string SetStatus, string NormCode, string WorkName,
        string UomText, long? UomId, string? Chapter, string? WorkContent, string? TechNote, long? SourceNormId, string? SourceSetCode);

    private const string ComponentSelect = """
        SELECT c.Id, c.ResourceId, r.ResourceCode, r.ResourceName, r.ResourceType, r.UomText, c.ComponentType, c.Consumption, c.SortOrder, c.Note,
               sc.Consumption AS SourceConsumption, c.WastagePct
        FROM est.NormComponent c JOIN est.Resource r ON r.Id = c.ResourceId JOIN est.Norm n ON n.Id = c.NormId
        LEFT JOIN est.NormComponent sc ON sc.NormId = n.SourceNormId AND sc.ResourceId = c.ResourceId
        """;

    public async Task<NormDto?> NormAsync(long normId)
    {
        var h = await FirstAsync<NormHead?>("""
            SELECT n.Id, n.NormSetId, s.SetCode, s.SourceType, s.Status AS SetStatus, n.NormCode, n.WorkName, n.UomText, n.UomId, n.Chapter, n.WorkContent,
                   n.TechNote, n.SourceNormId, ss.SetCode AS SourceSetCode
            FROM est.Norm n JOIN est.NormSet s ON s.Id = n.NormSetId AND s.IsDeleted = 0
            LEFT JOIN est.Norm sn ON sn.Id = n.SourceNormId LEFT JOIN est.NormSet ss ON ss.Id = sn.NormSetId
            WHERE n.Id = @normId
            """, new { normId });
        if (h is null) return null;
        var comps = (await QueryAsync<NormComponentDto>($"{ComponentSelect} WHERE c.NormId = @normId ORDER BY c.SortOrder, c.Id", new { normId })).ToList();
        return new NormDto(h.Id, h.NormSetId, h.SetCode, h.SourceType, h.SetStatus, h.NormCode, h.WorkName, h.UomText, h.UomId, h.Chapter, h.WorkContent,
            h.TechNote, h.SourceNormId, h.SourceSetCode, false, comps);
    }

    public Task<long?> NormIdByCodeAsync(long setId, string code) =>
        FirstAsync<long?>("SELECT Id FROM est.Norm WHERE NormSetId = @setId AND NormCode = @code", new { setId, code });

    public Task<long> InsertNormAsync(long setId, NormInput i, long? uomId, string searchKey, long userId) =>
        ScalarAsync<long>("""
            DECLARE @o TABLE (Id bigint);   -- est.Norm has a trigger: OUTPUT needs INTO
            INSERT est.Norm (NormSetId, NormCode, WorkName, UomText, UomId, Chapter, WorkContent, TechNote, SearchKey, UpdatedBy)
            OUTPUT inserted.Id INTO @o
            VALUES (@setId, @NormCode, @WorkName, @UomText, @uomId, @Chapter, @WorkContent, @TechNote, @searchKey, @userId);
            SELECT Id FROM @o;
            """, new { setId, i.NormCode, i.WorkName, i.UomText, uomId, i.Chapter, i.WorkContent, i.TechNote, searchKey = Cut(searchKey, 1300), userId });

    public Task UpdateNormAsync(long normId, NormInput i, long? uomId, string searchKey, long userId) =>
        ExecAsync("""
            UPDATE est.Norm SET NormCode = @NormCode, WorkName = @WorkName, UomText = @UomText, UomId = @uomId, Chapter = @Chapter, WorkContent = @WorkContent,
                TechNote = @TechNote, SearchKey = @searchKey, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @normId
            """, new { normId, i.NormCode, i.WorkName, i.UomText, uomId, i.Chapter, i.WorkContent, i.TechNote, searchKey = Cut(searchKey, 1300), userId });

    public Task ReplaceComponentsAsync(long normId, IReadOnlyList<NormComponentInput> components) =>
        ExecAsync($"""
            DELETE FROM est.NormComponent WHERE NormId = @normId;
            INSERT est.NormComponent (NormId, ResourceId, ComponentType, Consumption, SortOrder, Note, WastagePct)
            SELECT @normId, j.r, j.t, j.q, j.o, j.n, j.w
            FROM {SqlCompat.OpenJson("@json", "r bigint, t nvarchar(20), q decimal(19,6), o int, n nvarchar(255), w decimal(9,4)")} j
            """, new
        {
            normId,
            json = SqlCompat.ToJson(components.Select((c, k) => new { r = c.ResourceId, t = c.ComponentType, q = c.Consumption, o = (k + 1) * 10, n = c.Note, w = c.WastagePct })),
        });

    public async Task<bool> NormReferencedAsync(long normId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM est.Norm WHERE SourceNormId = @normId", new { normId }) > 0;

    public Task DeleteNormAsync(long normId) =>
        ExecAsync("DELETE FROM est.NormComponent WHERE NormId = @normId; DELETE FROM est.Norm WHERE Id = @normId;", new { normId });

    public async Task<IReadOnlyDictionary<string, long>> NormCodesAsync(long setId) =>
        (await QueryAsync<(string Code, long Id)>("SELECT NormCode, Id FROM est.Norm WHERE NormSetId = @setId", new { setId }))
        .ToDictionary(x => x.Code, x => x.Id, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Writes an import in chunks of 1 000 norms: MERGE the norms by code (update or add), then replace the components of those norms. Runs inside the
    /// caller's transaction, so a failure leaves the book unchanged.
    /// </summary>
    public async Task ImportNormsAsync(long setId, IReadOnlyList<NormImportRow> rows, long userId)
    {
        foreach (var chunk in rows.Chunk(ChunkNorms))
        {
            var normsJson = SqlCompat.ToJson(chunk.Select(n => new
            {
                c = n.NormCode, w = n.WorkName, u = n.UomText, uid = n.UomId, ch = n.Chapter, wc = n.WorkContent, k = Cut(n.SearchKey, 1300),
            }));
            await ExecAsync($"""
                MERGE est.Norm AS t
                USING (SELECT * FROM {SqlCompat.OpenJson("@json", "c nvarchar(50), w nvarchar(1000), u nvarchar(30), uid bigint, ch nvarchar(255), wc nvarchar(4000), k nvarchar(1300)")} AS jx) AS s ON t.NormSetId = @setId AND t.NormCode = s.c
                WHEN MATCHED THEN UPDATE SET WorkName = s.w, UomText = s.u, UomId = s.uid, Chapter = s.ch, WorkContent = s.wc, SearchKey = s.k,
                    UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
                WHEN NOT MATCHED THEN INSERT (NormSetId, NormCode, WorkName, UomText, UomId, Chapter, WorkContent, SearchKey, UpdatedBy)
                    VALUES (@setId, s.c, s.w, s.u, s.uid, s.ch, s.wc, s.k, @userId);
                """, new { json = normsJson, setId, userId });
            var codesJson = SqlCompat.ToJson(chunk.Select(n => n.NormCode));
            var compsJson = SqlCompat.ToJson(chunk.SelectMany(n => n.Components.Select(c => new
            {
                c = n.NormCode, r = c.ResourceId, t = c.ComponentType, q = c.Consumption, o = c.SortOrder,
            })));
            await ExecAsync($"""
                DELETE c FROM est.NormComponent c JOIN est.Norm n ON n.Id = c.NormId
                JOIN {SqlCompat.OpenJson("@codes")} j ON j.value = n.NormCode WHERE n.NormSetId = @setId;
                INSERT est.NormComponent (NormId, ResourceId, ComponentType, Consumption, SortOrder)
                SELECT n.Id, j.r, j.t, j.q, j.o
                FROM {SqlCompat.OpenJson("@comps", "c nvarchar(50), r bigint, t nvarchar(20), q decimal(19,6), o int")} j
                JOIN est.Norm n ON n.NormSetId = @setId AND n.NormCode = j.c;
                """, new { codes = codesJson, comps = compsJson, setId });
        }
    }

    // ------------------------------------------------------------------ search

    private const string SearchSelect = """
        n.Id AS NormId, n.NormSetId, s.SetCode, s.SetName, s.SourceType, s.Status AS SetStatus, n.NormCode, n.WorkName, n.UomText, n.Chapter
        FROM est.Norm n JOIN est.NormSet s ON s.Id = n.NormSetId
        """;

    private static string SetFilter(IReadOnlyList<long>? setIds, bool includeDraft, DynamicParameters p)
    {
        p.Add("allSets", setIds is null || setIds.Count == 0);
        p.Add("setIds", SqlCompat.ToJson(setIds ?? []));
        p.Add("includeDraft", includeDraft);
        return $"""
            s.TenantId = @tenantId AND s.IsDeleted = 0 AND (s.Status = N'PUBLISHED' OR @includeDraft = 1)
            AND (@allSets = 1 OR s.Id IN (SELECT CAST(sj.value AS bigint) FROM {SqlCompat.OpenJson("@setIds")} sj))
            """;
    }

    public async Task<IReadOnlyList<NormSearchRow>> SearchNormsAsync(long tenantId, string? codePrefix, IReadOnlyList<string> words,
        IReadOnlyList<long>? setIds, bool includeDraft, int limit)
    {
        var p = new DynamicParameters(new { tenantId, limit, code = codePrefix is null ? null : codePrefix.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + "%" });
        var sets = SetFilter(setIds, includeDraft, p);
        var match = codePrefix is not null ? "n.NormCode LIKE @code" : WordsPredicate("n.SearchKey", words, p);
        if (codePrefix is null && words.Count == 0) return [];
        return (await QueryAsync<NormSearchRow>($"SELECT TOP (@limit) {SearchSelect} WHERE {sets} AND {match} ORDER BY n.NormCode, s.SetCode", p)).ToList();
    }

    /// <summary>Candidates for approximate search: norms whose search key holds the most of the given 3-letter fragments.</summary>
    public async Task<IReadOnlyList<NormSearchRow>> FuzzyCandidatesAsync(long tenantId, IReadOnlyList<string> fragments, IReadOnlyList<long>? setIds,
        bool includeDraft, int limit)
    {
        if (fragments.Count == 0) return [];
        var p = new DynamicParameters(new { tenantId, limit });
        var sets = SetFilter(setIds, includeDraft, p);
        var score = new StringBuilder();
        var any = new StringBuilder();
        for (var k = 0; k < fragments.Count; k++)
        {
            p.Add($"f{k}", Like(fragments[k]));
            score.Append(k > 0 ? " + " : "").Append($"CASE WHEN n.SearchKey LIKE @f{k} THEN 1 ELSE 0 END");
            any.Append(k > 0 ? " OR " : "").Append($"n.SearchKey LIKE @f{k}");
        }
        return (await QueryAsync<NormSearchRow>($"""
            SELECT TOP (@limit) {SearchSelect} WHERE {sets} AND ({any}) ORDER BY {score} DESC, n.NormCode
            """, p)).ToList();
    }

    private sealed record SideHead(long NormId, long NormSetId, string SetCode, string SourceType, string SetStatus, string WorkName, string UomText);

    public async Task<IReadOnlyList<NormCompareSide>> NormsByCodeAsync(long tenantId, string code)
    {
        var heads = (await QueryAsync<SideHead>("""
            SELECT TOP (50) n.Id AS NormId, n.NormSetId, s.SetCode, s.SourceType, s.Status AS SetStatus, n.WorkName, n.UomText
            FROM est.Norm n JOIN est.NormSet s ON s.Id = n.NormSetId
            WHERE s.TenantId = @tenantId AND s.IsDeleted = 0 AND n.NormCode = @code
            ORDER BY CASE s.SourceType WHEN N'GOVERNMENT' THEN 1 WHEN N'LOCAL' THEN 2 WHEN N'ENTERPRISE' THEN 3 ELSE 4 END, s.SetCode
            """, new { tenantId, code })).ToList();
        if (heads.Count == 0) return [];
        var comps = (await QueryAsync<SideComponent>($"""
            SELECT c.NormId, c.Id, c.ResourceId, r.ResourceCode, r.ResourceName, r.ResourceType, r.UomText, c.ComponentType, c.Consumption, c.SortOrder, c.Note,
                   sc.Consumption AS SourceConsumption, c.WastagePct
            FROM est.NormComponent c JOIN est.Resource r ON r.Id = c.ResourceId JOIN est.Norm n ON n.Id = c.NormId
            LEFT JOIN est.NormComponent sc ON sc.NormId = n.SourceNormId AND sc.ResourceId = c.ResourceId
            WHERE c.NormId IN (SELECT CAST(j.value AS bigint) FROM {SqlCompat.OpenJson("@ids")} j) ORDER BY c.SortOrder, c.Id
            """, new { ids = SqlCompat.ToJson(heads.Select(h => h.NormId)) })).ToList();
        return heads.Select(h => new NormCompareSide(h.NormId, h.NormSetId, h.SetCode, h.SourceType, h.SetStatus, h.WorkName, h.UomText,
            comps.Where(c => c.NormId == h.NormId).Select(c => new NormComponentDto(c.Id, c.ResourceId, c.ResourceCode, c.ResourceName, c.ResourceType,
                c.UomText, c.ComponentType, c.Consumption, c.SortOrder, c.Note, c.SourceConsumption, c.WastagePct)).ToList())).ToList();
    }

    private sealed record SideComponent(long NormId, long Id, long ResourceId, string ResourceCode, string ResourceName, string ResourceType, string UomText,
        string ComponentType, decimal Consumption, int SortOrder, string? Note, decimal? SourceConsumption, decimal? WastagePct);

    // ============================================================== price books

    private static readonly Dictionary<string, string> PriceSetSorts = new()
    {
        ["setCode"] = "s.SetCode", ["setName"] = "s.SetName", ["sourceType"] = "s.SourceType", ["status"] = "s.Status", ["periodFrom"] = "s.PeriodFrom",
        ["province"] = "s.Province", ["createdAt"] = "s.CreatedAt",
    };

    private static string PriceSetSelect => $"""
        SELECT s.Id, s.SetCode, s.SetName, s.SourceType, s.Province, s.Area, s.PeriodFrom, s.PeriodTo, s.PublishedDate, s.LegalDocumentId,
               l.DocNo AS LegalDocNo, s.ProjectId, p.ProjectCode, s.PartnerId, pa.PartnerName, s.CurrencyId, cu.CurrencyCode, s.Description, s.Status,
               s.LegalOverrideReason, s.PublishedAt, pu.FullName AS PublishedByName,
               (SELECT COUNT(*) FROM est.ResourcePrice rp WHERE rp.PriceSetId = s.Id) AS Prices,
               {RowVersionB64("s.RowVersion")} AS RowVersion, s.CreatedAt
        FROM est.PriceSet s
        JOIN core.Currency cu ON cu.Id = s.CurrencyId
        LEFT JOIN est.LegalDocument l ON l.Id = s.LegalDocumentId
        LEFT JOIN prj.Project p ON p.Id = s.ProjectId
        LEFT JOIN core.Partner pa ON pa.Id = s.PartnerId
        LEFT JOIN core.AppUser pu ON pu.Id = s.PublishedBy
        """;

    public async Task<PagedResult<PriceSetRow>> PriceSetsAsync(long tenantId, PriceSetQuery q, ProjectScope scope, long userId)
    {
        var where = $"""
            s.TenantId = @tenantId AND s.IsDeleted = 0 AND (@source IS NULL OR s.SourceType = @source) AND (@status IS NULL OR s.Status = @status)
            AND (@projectId IS NULL OR s.ProjectId = @projectId) AND (@province IS NULL OR s.Province = @province)
            AND (@search IS NULL OR s.SetCode LIKE @search OR s.SetName LIKE @search OR s.Province LIKE @search OR s.Area LIKE @search)
            AND (s.ProjectId IS NULL OR {ScopeSql.ProjectPredicate})
            """;
        var p = ScopeSql.Params(scope, userId, new
        {
            tenantId, source = q.SourceType, status = q.Status, projectId = q.ProjectId, province = string.IsNullOrWhiteSpace(q.Province) ? null : q.Province.Trim(),
            search = Like(q.Search), q.Offset, q.PageSize,
        });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM est.PriceSet s LEFT JOIN prj.Project p ON p.Id = s.ProjectId WHERE {where}", p);
        var order = q.Sort is null || !PriceSetSorts.ContainsKey(q.Sort) ? "s.PeriodFrom DESC, s.SetCode" : q.ResolveSort(PriceSetSorts, "s.SetCode");
        var items = await QueryAsync<PriceSetRow>($"{PriceSetSelect} WHERE {where} ORDER BY {order}, s.Id OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY", p);
        return new PagedResult<PriceSetRow>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<PriceSetRow?> PriceSetAsync(long tenantId, long id) =>
        FirstAsync<PriceSetRow?>($"{PriceSetSelect} WHERE s.TenantId = @tenantId AND s.Id = @id AND s.IsDeleted = 0", new { tenantId, id });

    public async Task<bool> PriceSetCodeTakenAsync(long tenantId, string code, long? exceptId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM est.PriceSet WHERE TenantId = @tenantId AND SetCode = @code AND IsDeleted = 0 AND (@exceptId IS NULL OR Id <> @exceptId)
            """, new { tenantId, code, exceptId }) > 0;

    public Task<long> InsertPriceSetAsync(long tenantId, PriceSetInput i, long currencyId, long userId) =>
        ScalarAsync<long>("""
            INSERT est.PriceSet (TenantId, SetCode, SetName, SourceType, Province, Area, PeriodFrom, PeriodTo, PublishedDate, LegalDocumentId, ProjectId,
                PartnerId, CurrencyId, Description, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @SetCode, @SetName, @SourceType, @Province, @Area, @PeriodFrom, @PeriodTo, @PublishedDate, @LegalDocumentId, @ProjectId,
                @PartnerId, @currencyId, @Description, @userId);
            """, new { tenantId, i.SetCode, i.SetName, i.SourceType, i.Province, i.Area, i.PeriodFrom, i.PeriodTo, i.PublishedDate, i.LegalDocumentId,
            i.ProjectId, i.PartnerId, currencyId, i.Description, userId });

    public async Task<bool> UpdatePriceSetAsync(long id, PriceSetInput i, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE est.PriceSet SET SetCode = @SetCode, SetName = @SetName, Province = @Province, Area = @Area, PeriodFrom = @PeriodFrom, PeriodTo = @PeriodTo,
                PublishedDate = @PublishedDate, LegalDocumentId = @LegalDocumentId, PartnerId = @PartnerId, Description = @Description,
                UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion
            """, new { id, i.SetCode, i.SetName, i.Province, i.Area, i.PeriodFrom, i.PeriodTo, i.PublishedDate, i.LegalDocumentId, i.PartnerId, i.Description,
            userId, rowVersion }) == 1;

    public async Task<bool> SetPriceSetStatusAsync(long id, string status, byte[] rowVersion, string? overrideReason, long userId) =>
        await ExecAsync("""
            UPDATE est.PriceSet SET Status = @status, LegalOverrideReason = @overrideReason,
                PublishedAt = CASE WHEN @status = N'PUBLISHED' THEN sysutcdatetime() ELSE PublishedAt END,
                PublishedBy = CASE WHEN @status = N'PUBLISHED' THEN @userId ELSE PublishedBy END,
                UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion
            """, new { id, status, rowVersion, overrideReason, userId }) == 1;

    public async Task<int> CopyPricesAsync(long fromSetId, long toSetId, long userId)
    {
        var n = await ExecAsync("""
            INSERT est.ResourcePrice (PriceSetId, ResourceId, UnitPrice, VatPct, Note, UpdatedBy)
            SELECT @toSetId, ResourceId, UnitPrice, VatPct, Note, @userId FROM est.ResourcePrice WHERE PriceSetId = @fromSetId
            """, new { fromSetId, toSetId, userId });
        // D4-01: the machine / labour price build-ups go with their prices, so the copy can be recomputed with new inputs
        await ExecAsync("""
            INSERT est.ResourcePriceBuildUp (TenantId, PriceSetId, ResourceId, Kind, OriginalPrice, SalvageValue, DepreciationPct, RepairPct, OtherPct, ShiftsPerYear,
                FuelAuxCoef, BaseWage, GradeCoef, AllowancePct, AllowanceAmount, WorkingDays, DepreciationCost, RepairCost, FuelCost, OperatorCost, OtherCost,
                UnitPrice, LegalDocumentId, Note, ComputedAt, CreatedBy)
            SELECT TenantId, @toSetId, ResourceId, Kind, OriginalPrice, SalvageValue, DepreciationPct, RepairPct, OtherPct, ShiftsPerYear,
                FuelAuxCoef, BaseWage, GradeCoef, AllowancePct, AllowanceAmount, WorkingDays, DepreciationCost, RepairCost, FuelCost, OperatorCost, OtherCost,
                UnitPrice, LegalDocumentId, Note, ComputedAt, @userId
            FROM est.ResourcePriceBuildUp WHERE PriceSetId = @fromSetId;
            INSERT est.ResourcePriceBuildUpCrew (BuildUpId, LaborResourceId, Quantity, SortOrder)
            SELECT nb.Id, c.LaborResourceId, c.Quantity, c.SortOrder
            FROM est.ResourcePriceBuildUpCrew c JOIN est.ResourcePriceBuildUp ob ON ob.Id = c.BuildUpId
            JOIN est.ResourcePriceBuildUp nb ON nb.PriceSetId = @toSetId AND nb.ResourceId = ob.ResourceId
            WHERE ob.PriceSetId = @fromSetId;
            """, new { fromSetId, toSetId, userId });
        return n;
    }

    public Task DeletePriceSetAsync(long id, long userId) =>
        ExecAsync("""
            DELETE c FROM est.ResourcePriceBuildUpCrew c JOIN est.ResourcePriceBuildUp b ON b.Id = c.BuildUpId WHERE b.PriceSetId = @id;
            DELETE FROM est.ResourcePriceBuildUp WHERE PriceSetId = @id;
            DELETE FROM est.ResourcePrice WHERE PriceSetId = @id;
            UPDATE est.PriceSet SET IsDeleted = 1, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id;
            """, new { id, userId });

    private static readonly Dictionary<string, string> PriceSorts = new()
    {
        ["resourceCode"] = "r.ResourceCode", ["resourceName"] = "r.ResourceName", ["resourceType"] = "r.ResourceType", ["unitPrice"] = "rp.UnitPrice",
    };

    public async Task<PagedResult<ResourcePriceDto>> PricesAsync(long setId, PriceQuery q)
    {
        var p = new DynamicParameters(new { setId, type = q.ResourceType, q.Offset, q.PageSize, code = Like(q.Search) });
        var words = WordsPredicate("r.SearchKey", LibrarySearch.Words(q.Search), p);
        var where = $"rp.PriceSetId = @setId AND (@type IS NULL OR r.ResourceType = @type) AND (@code IS NULL OR r.ResourceCode LIKE @code OR ({words}))";
        const string from = "FROM est.ResourcePrice rp JOIN est.Resource r ON r.Id = rp.ResourceId";
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var items = await QueryAsync<ResourcePriceDto>($"""
            SELECT rp.Id, rp.ResourceId, r.ResourceCode, r.ResourceName, r.ResourceType, r.UomText, rp.UnitPrice, rp.VatPct, rp.Note, rp.UpdatedAt
            {from} WHERE {where} ORDER BY {q.ResolveSort(PriceSorts, "r.ResourceCode")}, rp.Id OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<ResourcePriceDto>(items.ToList(), q.Page, q.PageSize, total);
    }

    public async Task<int> UpsertPricesAsync(long setId, IReadOnlyList<PriceUpsert> rows, long userId)
    {
        var n = 0;
        foreach (var chunk in rows.Chunk(5000))
            n += await ExecAsync($"""
                MERGE est.ResourcePrice AS t
                USING (SELECT * FROM {SqlCompat.OpenJson("@json", "r bigint, p decimal(19,4), v decimal(9,4), n nvarchar(255)")} AS jx) AS s
                    ON t.PriceSetId = @setId AND t.ResourceId = s.r
                WHEN MATCHED THEN UPDATE SET UnitPrice = s.p, VatPct = s.v, Note = s.n, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
                WHEN NOT MATCHED THEN INSERT (PriceSetId, ResourceId, UnitPrice, VatPct, Note, UpdatedBy) VALUES (@setId, s.r, s.p, s.v, s.n, @userId);
                """, new
            {
                setId, userId, json = SqlCompat.ToJson(chunk.Select(x => new { r = x.ResourceId, p = x.UnitPrice, v = x.VatPct, n = x.Note })),
            });
        return n;
    }

    /// <summary>Removes the prices of the given resources from the book.</summary>
    public Task<int> DeletePricesAsync(long setId, IReadOnlyCollection<long> ids) =>
        ExecAsync($"""
            DELETE FROM est.ResourcePrice WHERE PriceSetId = @setId AND ResourceId IN (SELECT CAST(j.value AS bigint) FROM {SqlCompat.OpenJson("@ids")} j)
            """, new { setId, ids = SqlCompat.ToJson(ids) });

    public Task<int> PriceCountAsync(long setId) =>
        ScalarAsync<int>("SELECT COUNT(*) FROM est.ResourcePrice WHERE PriceSetId = @setId", new { setId });

    /// <summary>
    /// Latest purchase price (mat.PriceHistory) of the material linked to each resource, in the resource's unit and the book's currency, within the dates
    /// (and supplier) given; quotations only unless asked otherwise.
    /// </summary>
    public Task<int> PricesFromHistoryAsync(long tenantId, long setId, long currencyId, PriceHistoryInput i, long userId) =>
        ExecAsync("""
            WITH latest AS (
                SELECT r.Id AS ResourceId, h.UnitPrice, h.PriceDate, h.SourceType,
                       ROW_NUMBER() OVER (PARTITION BY r.Id ORDER BY h.PriceDate DESC, h.Id DESC) AS rn
                FROM est.Resource r
                JOIN mat.PriceHistory h ON h.TenantId = r.TenantId AND h.MaterialId = r.MaterialId AND h.UomId = r.UomId AND h.CurrencyId = @currencyId
                WHERE r.TenantId = @tenantId AND r.MaterialId IS NOT NULL AND r.IsActive = 1
                  AND (@from IS NULL OR h.PriceDate >= @from) AND (@to IS NULL OR h.PriceDate <= @to)
                  AND (@partnerId IS NULL OR h.PartnerId = @partnerId) AND (@onlyQuotations = 0 OR h.SourceType = N'QUOTATION'))
            MERGE est.ResourcePrice AS t
            USING (SELECT ResourceId, UnitPrice, PriceDate, SourceType FROM latest WHERE rn = 1) AS s ON t.PriceSetId = @setId AND t.ResourceId = s.ResourceId
            WHEN MATCHED THEN UPDATE SET UnitPrice = s.UnitPrice,
                Note = CONCAT(N'Lịch sử giá ', s.SourceType, N' ', CONVERT(nvarchar(10), s.PriceDate, 103)), UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHEN NOT MATCHED THEN INSERT (PriceSetId, ResourceId, UnitPrice, Note, UpdatedBy)
                VALUES (@setId, s.ResourceId, s.UnitPrice, CONCAT(N'Lịch sử giá ', s.SourceType, N' ', CONVERT(nvarchar(10), s.PriceDate, 103)), @userId);
            """, new { tenantId, setId, currencyId, from = i.From, to = i.To, partnerId = i.PartnerId, onlyQuotations = i.OnlyQuotations, userId });

    public async Task<IReadOnlyList<PriceCompareRow>> ComparePricesAsync(long setA, long setB) =>
        (await QueryAsync<PriceCompareRow>("""
            SELECT r.Id AS ResourceId, r.ResourceCode, r.ResourceName, r.ResourceType, r.UomText, a.UnitPrice AS PriceA, b.UnitPrice AS PriceB,
                   b.UnitPrice - a.UnitPrice AS Diff,
                   CASE WHEN a.UnitPrice > 0 AND b.UnitPrice IS NOT NULL THEN CAST(ROUND((b.UnitPrice - a.UnitPrice) * 100.0 / a.UnitPrice, 2) AS decimal(19,2)) END AS DiffPct
            FROM (SELECT ResourceId, UnitPrice FROM est.ResourcePrice WHERE PriceSetId = @setA) a
            FULL OUTER JOIN (SELECT ResourceId, UnitPrice FROM est.ResourcePrice WHERE PriceSetId = @setB) b ON b.ResourceId = a.ResourceId
            JOIN est.Resource r ON r.Id = COALESCE(a.ResourceId, b.ResourceId)
            ORDER BY r.ResourceType, r.ResourceCode
            """, new { setA, setB })).ToList();

    public async Task<bool> PartnerExistsAsync(long tenantId, long partnerId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.Partner WHERE Id = @partnerId AND TenantId = @tenantId AND IsDeleted = 0", new { tenantId, partnerId }) > 0;

    public Task<long?> CurrencyIdAsync(string code) =>
        FirstAsync<long?>("SELECT Id FROM core.Currency WHERE CurrencyCode = @code", new { code });

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];
}
