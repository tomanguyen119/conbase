using System.Data;
using System.Text.Json;
using Conbase.Application.Abstractions;
using Conbase.Application.Bim;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Conbase.Infrastructure.Repositories;

/// <summary>S5 – Digital Twin. Every query is parameterised and filtered by tenant (and company where the table has one) or by a parent already checked.</summary>
public sealed class BimRepository(IDbSession db) : RepositoryBase(db), IBimRepository
{
    private static DateOnly? D(DateTime? d) => d is { } x ? DateOnly.FromDateTime(x) : null;
    private static SqlCompat.ListParameter Json(IEnumerable<string> values) => SqlCompat.ToJson(values);
    private static SqlCompat.ListParameter JsonIds(IEnumerable<long> values) => SqlCompat.ToJson(values);
    private static string GuidList => $"(SELECT CAST(j.value AS varchar(22)) COLLATE Latin1_General_100_BIN2 FROM {SqlCompat.OpenJson("@guids")} j)";

    // ================================================================ models & versions
    private static readonly string ModelSelect = $"""
        SELECT m.Id, m.ProjectId, p.ProjectCode, p.ProjectName, m.ModelCode, m.ModelName, m.Discipline, m.Description, m.Status, m.CurrentVersionId,
               cv.VersionNo AS CurrentVersionNo, ISNULL(cv.ElementCount, 0) AS ElementCount,
               (SELECT COUNT(*) FROM bim.ModelVersion x WHERE x.ModelId = m.Id) AS VersionCount,
               (SELECT TOP 1 x.Status FROM bim.ModelVersion x WHERE x.ModelId = m.Id ORDER BY x.VersionNo DESC) AS LatestVersionStatus,
               m.CreatedAt, {RowVersionB64("m.RowVersion")} AS RowVersion
        FROM bim.Model m JOIN prj.Project p ON p.Id = m.ProjectId LEFT JOIN bim.ModelVersion cv ON cv.Id = m.CurrentVersionId
        """;

    private static readonly Dictionary<string, string> ModelSort = new()
    {
        ["code"] = "m.ModelCode", ["name"] = "m.ModelName", ["project"] = "p.ProjectCode", ["createdAt"] = "m.CreatedAt",
    };

    public async Task<PagedResult<BimModelDto>> ListModelsAsync(long tenantId, long companyId, long? projectId, BimModelQuery q, ProjectScope scope, long userId)
    {
        var where = $"""
            WHERE m.TenantId = @tenantId AND m.CompanyId = @companyId AND (@projectId IS NULL OR m.ProjectId = @projectId) AND p.IsDeleted = 0
              AND (@status IS NULL OR m.Status = @status) AND (@search IS NULL OR m.ModelCode LIKE @search OR m.ModelName LIKE @search OR p.ProjectName LIKE @search)
              AND {ScopeSql.ProjectPredicate}
            """;
        var dp = ScopeSql.Params(scope, userId, new { tenantId, companyId, projectId, status = q.Status, search = Like(q.Search), q.Offset, q.PageSize });
        using var grid = await MultiAsync($"""
            {ModelSelect} {where} ORDER BY {q.ResolveSort(ModelSort, "m.CreatedAt")}, m.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            SELECT COUNT(*) FROM bim.Model m JOIN prj.Project p ON p.Id = m.ProjectId {where};
            """, dp);
        var items = (await grid.ReadAsync<BimModelDto>()).ToList();
        return new PagedResult<BimModelDto>(items, q.Page, q.PageSize, await grid.ReadSingleAsync<long>());
    }

    public Task<BimModelRow?> ModelAsync(long tenantId, long companyId, long modelId) => FirstAsync<BimModelRow?>("""
        SELECT Id, TenantId, CompanyId, ProjectId, ModelCode, ModelName, Discipline, Status, CurrentVersionId FROM bim.Model
        WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @modelId
        """, new { tenantId, companyId, modelId });

    public Task<BimModelDto?> ModelDtoAsync(long tenantId, long modelId) =>
        FirstAsync<BimModelDto?>(ModelSelect + " WHERE m.TenantId = @tenantId AND m.Id = @modelId", new { tenantId, modelId });

    public async Task<bool> ModelCodeExistsAsync(long projectId, string code, long? excludeId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM bim.Model WHERE ProjectId = @projectId AND ModelCode = @code AND (@excludeId IS NULL OR Id <> @excludeId)",
            new { projectId, code, excludeId }) > 0;

    public Task<long> InsertModelAsync(long tenantId, long companyId, long projectId, BimModelInput i, long userId) => ScalarAsync<long>("""
        INSERT bim.Model(TenantId, CompanyId, ProjectId, ModelCode, ModelName, Discipline, Description, CreatedBy)
        OUTPUT INSERTED.Id VALUES (@tenantId, @companyId, @projectId, @ModelCode, @ModelName, @Discipline, @Description, @userId)
        """, new { tenantId, companyId, projectId, i.ModelCode, i.ModelName, i.Discipline, i.Description, userId });

    public async Task<bool> UpdateModelAsync(long modelId, BimModelInput i, string? status, long userId) => await ExecAsync("""
        UPDATE bim.Model SET ModelCode = @ModelCode, ModelName = @ModelName, Discipline = @Discipline, Description = @Description,
            Status = ISNULL(@status, Status), UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
        WHERE Id = @modelId
        """, new { modelId, i.ModelCode, i.ModelName, i.Discipline, i.Description, status, userId }) == 1;

    private sealed record VersionRowRaw(long Id, long ModelId, int VersionNo, long DocumentId, string FileName, long FileSize, string? IfcSchema,
        string? LengthUnit, string Status, long EntityCount, int ElementCount, int StoreyCount, long PropertyCount, string? Warnings, string? Error,
        string? ChangeNote, DateTime? ProcessedAt, DateTime CreatedAt, string? CreatedByName, string? JobStatus, int? JobAttempts, string? JobStage);

    public async Task<IReadOnlyList<ModelVersionDto>> VersionsAsync(long tenantId, long modelId, long? currentVersionId) =>
        (await QueryAsync<VersionRowRaw>("""
            SELECT v.Id, v.ModelId, v.VersionNo, v.DocumentId, v.FileName, v.FileSize, v.IfcSchema, v.LengthUnit, v.Status, v.EntityCount, v.ElementCount,
                   v.StoreyCount, v.PropertyCount, v.Warnings, v.Error, v.ChangeNote, v.ProcessedAt, v.CreatedAt, u.FullName AS CreatedByName,
                   j.Status AS JobStatus, j.Attempts AS JobAttempts, j.Stage AS JobStage
            FROM bim.ModelVersion v LEFT JOIN core.AppUser u ON u.Id = v.CreatedBy
            OUTER APPLY (SELECT TOP 1 Status, Attempts, Stage FROM bim.ProcessingJob x WHERE x.VersionId = v.Id ORDER BY x.Id DESC) j
            WHERE v.TenantId = @tenantId AND v.ModelId = @modelId ORDER BY v.VersionNo DESC
            """, new { tenantId, modelId })).Select(r => new ModelVersionDto(r.Id, r.ModelId, r.VersionNo, r.DocumentId, r.FileName, r.FileSize, r.IfcSchema,
            r.LengthUnit, r.Status, r.EntityCount, r.ElementCount, r.StoreyCount, r.PropertyCount,
            r.Warnings is null ? [] : JsonSerializer.Deserialize<List<string>>(r.Warnings) ?? [], r.Error, r.ChangeNote, r.ProcessedAt, r.CreatedAt,
            r.CreatedByName, r.JobStatus, r.JobAttempts ?? 0, r.JobStage, r.Id == currentVersionId)).ToList();

    public Task<VersionRow?> VersionAsync(long tenantId, long versionId) => FirstAsync<VersionRow?>("""
        SELECT Id, ModelId, VersionNo, DocumentId, FileName, FileSize, Status, IfcSchema, ElementCount, CreatedBy FROM bim.ModelVersion
        WHERE TenantId = @tenantId AND Id = @versionId
        """, new { tenantId, versionId });

    public Task<int> NextVersionNoAsync(long modelId) =>
        ScalarAsync<int>("SELECT ISNULL(MAX(VersionNo), 0) + 1 FROM bim.ModelVersion WITH (UPDLOCK, HOLDLOCK) WHERE ModelId = @modelId", new { modelId });

    public Task<long> InsertVersionAsync(long tenantId, long modelId, int versionNo, long documentId, string fileName, long fileSize, string? note, long userId) =>
        ScalarAsync<long>("""
            INSERT bim.ModelVersion(TenantId, ModelId, VersionNo, DocumentId, FileName, FileSize, ChangeNote, CreatedBy)
            OUTPUT INSERTED.Id VALUES (@tenantId, @modelId, @versionNo, @documentId, @fileName, @fileSize, @note, @userId)
            """, new { tenantId, modelId, versionNo, documentId, fileName, fileSize, note, userId });

    public Task<long> InsertJobAsync(long tenantId, long companyId, long versionId, long userId) => ScalarAsync<long>("""
        INSERT bim.ProcessingJob(TenantId, CompanyId, VersionId, CreatedBy) OUTPUT INSERTED.Id VALUES (@tenantId, @companyId, @versionId, @userId)
        """, new { tenantId, companyId, versionId, userId });

    public async Task<bool> RequeueAsync(long tenantId, long versionId) => await ExecAsync("""
        UPDATE bim.ModelVersion SET Status = N'PENDING', Error = NULL WHERE TenantId = @tenantId AND Id = @versionId AND Status = N'FAILED';
        IF @@ROWCOUNT = 1
            UPDATE bim.ProcessingJob SET Status = N'QUEUED', Attempts = 0, NextAttemptAt = NULL, LockedUntil = NULL, Error = NULL, Stage = NULL, FinishedAt = NULL
            WHERE VersionId = @versionId AND Status = N'FAILED';
        """, new { tenantId, versionId }) > 0;

    public async Task<IReadOnlyList<StoreyDto>> StoreysAsync(long versionId) => (await QueryAsync<StoreyDto>("""
        SELECT s.Id, s.ExpressId, s.GlobalId, s.Name, s.Elevation, s.SortOrder, (SELECT COUNT(*) FROM bim.Element e WHERE e.StoreyId = s.Id) AS ElementCount
        FROM bim.Storey s WHERE s.VersionId = @versionId ORDER BY s.SortOrder
        """, new { versionId })).ToList();

    public async Task<IReadOnlyList<TypeCountDto>> TypeCountsAsync(long versionId) => (await QueryAsync<TypeCountDto>("""
        SELECT IfcType, COUNT(*) AS Count FROM bim.Element WHERE VersionId = @versionId GROUP BY IfcType ORDER BY COUNT(*) DESC, IfcType
        """, new { versionId })).ToList();

    public async Task<IReadOnlyList<MappingStatDto>> MappingStatsAsync(long modelId) => (await QueryAsync<MappingStatDto>("""
        SELECT TargetType, Status, COUNT(*) AS Count FROM bim.ElementMapping WHERE ModelId = @modelId AND Status <> N'REMOVED'
        GROUP BY TargetType, Status ORDER BY TargetType, Status
        """, new { modelId })).ToList();

    public Task<int> MappedElementsAsync(long modelId, long versionId) => ScalarAsync<int>("""
        SELECT COUNT(DISTINCT mp.GlobalId) FROM bim.ElementMapping mp
        WHERE mp.ModelId = @modelId AND mp.Status = N'ACTIVE' AND EXISTS (SELECT 1 FROM bim.Element e WHERE e.VersionId = @versionId AND e.GlobalId = mp.GlobalId)
        """, new { modelId, versionId });

    // ================================================================ processing queue (system only)
    public Task<JobClaim?> ClaimNextJobAsync(int lockMinutes, int maxAttempts) => FirstAsync<JobClaim?>("""
        DECLARE @now datetime2(3) = sysutcdatetime();
        DECLARE @dead TABLE (VersionId bigint);
        -- a job that crashed (lock expired) as often as allowed fails for good
        UPDATE bim.ProcessingJob SET Status = N'FAILED', FinishedAt = @now, LockedUntil = NULL,
            Error = N'Job xử lý bị gián đoạn quá số lần cho phép (có thể tệp quá lớn so với bộ nhớ máy chủ).'
        OUTPUT inserted.VersionId INTO @dead
        WHERE Status = N'RUNNING' AND LockedUntil < @now AND Attempts >= @maxAttempts;
        UPDATE v SET Status = N'FAILED', Error = N'Job xử lý bị gián đoạn quá số lần cho phép (có thể tệp quá lớn so với bộ nhớ máy chủ).'
        FROM bim.ModelVersion v JOIN @dead d ON d.VersionId = v.Id;

        WITH next AS (
            SELECT TOP (1) * FROM bim.ProcessingJob WITH (UPDLOCK, READPAST, ROWLOCK)
            WHERE (Status = N'QUEUED' AND (NextAttemptAt IS NULL OR NextAttemptAt <= @now)) OR (Status = N'RUNNING' AND LockedUntil < @now)
            ORDER BY Id)
        UPDATE next SET Status = N'RUNNING', Attempts = Attempts + 1, LockedUntil = DATEADD(MINUTE, @lockMinutes, @now), StartedAt = @now, Stage = N'CLAIMED'
        OUTPUT inserted.Id AS JobId, inserted.TenantId, inserted.CompanyId, inserted.VersionId, inserted.Attempts;
        """, new { lockMinutes, maxAttempts });

    public Task<JobContext?> JobContextAsync(long tenantId, long jobId) => FirstAsync<JobContext?>("""
        SELECT j.Id AS JobId, v.Id AS VersionId, m.Id AS ModelId, m.ProjectId, v.VersionNo, dv.StorageKey, v.FileName, v.CreatedBy,
               m.CurrentVersionId, cv.VersionNo AS CurrentVersionNo, m.ModelCode, m.ModelName
        FROM bim.ProcessingJob j JOIN bim.ModelVersion v ON v.Id = j.VersionId JOIN bim.Model m ON m.Id = v.ModelId
        JOIN doc.Document d ON d.Id = v.DocumentId JOIN doc.DocumentVersion dv ON dv.DocumentId = d.Id AND dv.VersionNo = d.CurrentVersionNo
        LEFT JOIN bim.ModelVersion cv ON cv.Id = m.CurrentVersionId
        WHERE j.TenantId = @tenantId AND j.Id = @jobId
        """, new { tenantId, jobId });

    public Task SetStageAsync(long jobId, string stage) => ExecAsync("UPDATE bim.ProcessingJob SET Stage = @stage WHERE Id = @jobId", new { jobId, stage });

    public Task MarkProcessingAsync(long versionId) =>
        ExecAsync("UPDATE bim.ModelVersion SET Status = N'PROCESSING', Error = NULL WHERE Id = @versionId AND Status IN (N'PENDING', N'PROCESSING')", new { versionId });

    public async Task<IReadOnlyDictionary<int, long>> InsertStoreysAsync(long tenantId, long versionId, IReadOnlyList<IfcStoreyRow> storeys)
    {
        var map = new Dictionary<int, long>();
        foreach (var s in storeys)
            map[s.ExpressId] = await ScalarAsync<long>("""
                INSERT bim.Storey(TenantId, VersionId, ExpressId, GlobalId, Name, Elevation, SortOrder) OUTPUT INSERTED.Id
                VALUES (@tenantId, @versionId, @ExpressId, @GlobalId, @Name, @Elevation, @SortOrder)
                """, new { tenantId, versionId, s.ExpressId, GlobalId = new DbString { Value = s.GlobalId, IsAnsi = true, Length = 22 }, Name = Cut(s.Name, 255), s.Elevation, s.SortOrder });
        return map;
    }

    private static string? Cut(string? s, int n) => s is null || s.Length <= n ? s : s[..n];

    public Task MarkReadyAsync(long jobId, long versionId, IfcReadResult r, long propertyRows, string? warningsJson) => ExecAsync("""
        UPDATE bim.ModelVersion SET Status = N'READY', IfcSchema = @Schema, LengthUnit = @LengthUnit, EntityCount = @EntityCount, ElementCount = @elements,
            StoreyCount = @storeys, PropertyCount = @propertyRows, Warnings = @warningsJson, Error = NULL, ProcessedAt = sysutcdatetime()
        WHERE Id = @versionId;
        UPDATE bim.ProcessingJob SET Status = N'SUCCEEDED', FinishedAt = sysutcdatetime(), LockedUntil = NULL, Stage = N'DONE', Error = NULL WHERE Id = @jobId;
        """, new { jobId, versionId, r.Schema, r.LengthUnit, r.EntityCount, elements = r.Elements.Count, storeys = r.Storeys.Count, propertyRows, warningsJson });

    public Task MarkFailedAsync(long jobId, long versionId, string error, bool final) => ExecAsync("""
        IF @final = 1
        BEGIN
            UPDATE bim.ModelVersion SET Status = N'FAILED', Error = @error, ProcessedAt = sysutcdatetime() WHERE Id = @versionId;
            UPDATE bim.ProcessingJob SET Status = N'FAILED', FinishedAt = sysutcdatetime(), LockedUntil = NULL, Error = @error WHERE Id = @jobId;
        END
        ELSE
        BEGIN
            UPDATE bim.ModelVersion SET Status = N'PENDING' WHERE Id = @versionId;
            UPDATE bim.ProcessingJob SET Status = N'QUEUED', LockedUntil = NULL, Error = @error,
                NextAttemptAt = DATEADD(MINUTE, POWER(2, CASE WHEN Attempts > 6 THEN 6 ELSE Attempts END), sysutcdatetime())
            WHERE Id = @jobId;
        END
        """, new { jobId, versionId, error, final });

    public Task SetCurrentVersionAsync(long modelId, long versionId) =>
        ExecAsync("UPDATE bim.Model SET CurrentVersionId = @versionId, UpdatedAt = sysutcdatetime() WHERE Id = @modelId", new { modelId, versionId });

    public Task<CarryOverResult> CarryOverMappingsAsync(long tenantId, long modelId, long versionId) => Db.Connection.QuerySingleAsync<CarryOverResult>("""
        DECLARE @changes TABLE (MappingId bigint, Action nvarchar(20), GlobalId varchar(22) COLLATE Latin1_General_100_BIN2);
        DECLARE @carried int;
        -- an element that came back (same GlobalId) restores its orphaned links
        UPDATE m SET Status = N'ACTIVE', LastSeenVersionId = @versionId, UpdatedAt = sysutcdatetime()
        OUTPUT inserted.Id, N'RESTORED', inserted.GlobalId INTO @changes
        FROM bim.ElementMapping m
        WHERE m.ModelId = @modelId AND m.Status = N'ORPHANED'
          AND EXISTS (SELECT 1 FROM bim.Element e WHERE e.VersionId = @versionId AND e.GlobalId = m.GlobalId);
        -- links whose element is gone become ORPHANED (never deleted: a person remaps or removes them)
        UPDATE m SET Status = N'ORPHANED', UpdatedAt = sysutcdatetime()
        OUTPUT inserted.Id, N'ORPHANED', inserted.GlobalId INTO @changes
        FROM bim.ElementMapping m
        WHERE m.ModelId = @modelId AND m.Status = N'ACTIVE'
          AND NOT EXISTS (SELECT 1 FROM bim.Element e WHERE e.VersionId = @versionId AND e.GlobalId = m.GlobalId);
        -- the others are carried over to the new version
        UPDATE m SET LastSeenVersionId = @versionId
        FROM bim.ElementMapping m
        WHERE m.ModelId = @modelId AND m.Status = N'ACTIVE' AND m.LastSeenVersionId <> @versionId;
        SET @carried = @@ROWCOUNT;
        INSERT bim.MappingChange(TenantId, MappingId, VersionId, Action, OldGlobalId, NewGlobalId, Note)
        SELECT @tenantId, MappingId, @versionId, Action, GlobalId, CASE WHEN Action = N'RESTORED' THEN GlobalId END,
               CASE WHEN Action = N'ORPHANED' THEN N'Cấu kiện không còn trong phiên bản mới của mô hình' ELSE N'Cấu kiện xuất hiện lại trong phiên bản mới' END
        FROM @changes;
        SELECT @carried AS Carried, (SELECT COUNT(*) FROM @changes WHERE Action = N'ORPHANED') AS Orphaned,
               (SELECT COUNT(*) FROM @changes WHERE Action = N'RESTORED') AS Restored;
        """, new { tenantId, modelId, versionId }, Db.Transaction);

    // ================================================================ elements
    private const string ElementSelect = """
        SELECT e.Id, e.ExpressId, e.GlobalId, e.IfcType, e.Name, e.ObjectType, e.Tag, e.StoreyId, s.Name AS StoreyName, e.TypeName, e.Material,
               e.Length, e.Area, e.Volume, e.Weight, e.Quantity,
               (SELECT COUNT(*) FROM bim.ElementMapping mp WHERE mp.ModelId = @modelId AND mp.GlobalId = e.GlobalId AND mp.Status = N'ACTIVE') AS MappingCount
        FROM bim.Element e LEFT JOIN bim.Storey s ON s.Id = e.StoreyId
        """;

    public async Task<PagedResult<ElementDto>> ElementsAsync(long modelId, long versionId, ElementQuery q)
    {
        const string where = """
            WHERE e.VersionId = @versionId AND (@type IS NULL OR e.IfcType = @type) AND (@storeyId IS NULL OR e.StoreyId = @storeyId)
              AND (@search IS NULL OR e.Name LIKE @search OR e.Tag LIKE @search OR e.ObjectType LIKE @search OR e.Material LIKE @search
                   OR e.TypeName LIKE @search OR e.GlobalId = @exact)
              AND (@mapped IS NULL
                   OR (@mapped = 1 AND EXISTS (SELECT 1 FROM bim.ElementMapping mp WHERE mp.ModelId = @modelId AND mp.GlobalId = e.GlobalId AND mp.Status = N'ACTIVE'))
                   OR (@mapped = 0 AND NOT EXISTS (SELECT 1 FROM bim.ElementMapping mp WHERE mp.ModelId = @modelId AND mp.GlobalId = e.GlobalId AND mp.Status = N'ACTIVE')))
            """;
        var exact = q.Search?.Trim() is { Length: 22 } g ? g : null;
        var p = new
        {
            modelId, versionId, type = q.IfcType, storeyId = q.StoreyId, search = Like(q.Search), exact = new DbString { Value = exact, IsAnsi = true, Length = 22 },
            mapped = q.Mapped, q.Offset, q.PageSize,
        };
        using var grid = await MultiAsync($"""
            {ElementSelect} {where} ORDER BY e.ExpressId OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            SELECT COUNT(*) FROM bim.Element e {where};
            """, p);
        var items = (await grid.ReadAsync<ElementDto>()).ToList();
        return new PagedResult<ElementDto>(items, q.Page, q.PageSize, await grid.ReadSingleAsync<long>());
    }

    public Task<ElementDto?> ElementAsync(long modelId, long versionId, string globalId) =>
        FirstAsync<ElementDto?>(ElementSelect + " WHERE e.VersionId = @versionId AND e.GlobalId = @g",
            new { modelId, versionId, g = new DbString { Value = globalId, IsAnsi = true, Length = 22 } });

    public async Task<IReadOnlyList<ElementPropertyDto>> PropertiesAsync(long versionId, int expressId) => (await QueryAsync<ElementPropertyDto>("""
        SELECT TOP 2000 SetName, Name, Value, NumericValue, CAST(Kind AS nvarchar(1)) AS Kind FROM bim.ElementProperty
        WHERE VersionId = @versionId AND ExpressId = @expressId ORDER BY CASE Kind WHEN 'P' THEN 0 WHEN 'Q' THEN 1 ELSE 2 END, SetName, Name, Id
        """, new { versionId, expressId })).ToList();

    public async Task<IReadOnlyList<string>> ExistingGlobalIdsAsync(long versionId, IReadOnlyCollection<string> globalIds) =>
        (await QueryAsync<string>($"SELECT e.GlobalId FROM bim.Element e WHERE e.VersionId = @versionId AND e.GlobalId IN {GuidList}",
            new { versionId, guids = Json(globalIds) })).ToList();

    public async Task<IReadOnlyList<ElementFact>> ElementFactsAsync(long versionId) => (await QueryAsync<ElementFact>("""
        SELECT e.GlobalId, e.IfcType, e.Name, e.StoreyId, s.Name AS StoreyName, e.Length, e.Area, e.Volume, e.Weight
        FROM bim.Element e LEFT JOIN bim.Storey s ON s.Id = e.StoreyId WHERE e.VersionId = @versionId
        """, new { versionId })).ToList();

    public async Task<IReadOnlyList<ElementDto>> SuggestionsAsync(long modelId, long versionId, ElementDto old, int max) =>
        (await QueryAsync<ElementDto>($"""
            {ElementSelect.Replace("SELECT e.Id", "SELECT TOP (@max) e.Id")}
            WHERE e.VersionId = @versionId AND e.IfcType = @IfcType AND e.GlobalId <> @g
            ORDER BY (CASE WHEN e.Name = @Name THEN 0 ELSE 1 END) + (CASE WHEN e.Tag = @Tag THEN 0 ELSE 1 END)
                   + (CASE WHEN s.Name = @StoreyName THEN 0 ELSE 1 END) + (CASE WHEN e.ObjectType = @ObjectType THEN 0 ELSE 1 END), e.ExpressId
            """, new { modelId, versionId, max, old.IfcType, old.Name, old.Tag, old.StoreyName, old.ObjectType,
            g = new DbString { Value = old.GlobalId, IsAnsi = true, Length = 22 } })).ToList();

    public async Task<(int Added, int Removed, int Changed, int Unchanged, int MappingsOnRemoved)> CompareCountsAsync(long modelId, long fromVersionId, long toVersionId)
    {
        var r = await Db.Connection.QuerySingleAsync<(int, int, int, int, int)>("""
            SELECT
              (SELECT COUNT(*) FROM bim.Element t WHERE t.VersionId = @to AND NOT EXISTS (SELECT 1 FROM bim.Element f WHERE f.VersionId = @from AND f.GlobalId = t.GlobalId)),
              (SELECT COUNT(*) FROM bim.Element f WHERE f.VersionId = @from AND NOT EXISTS (SELECT 1 FROM bim.Element t WHERE t.VersionId = @to AND t.GlobalId = f.GlobalId)),
              (SELECT COUNT(*) FROM bim.Element f JOIN bim.Element t ON t.VersionId = @to AND t.GlobalId = f.GlobalId WHERE f.VersionId = @from AND f.Signature <> t.Signature),
              (SELECT COUNT(*) FROM bim.Element f JOIN bim.Element t ON t.VersionId = @to AND t.GlobalId = f.GlobalId WHERE f.VersionId = @from AND f.Signature = t.Signature),
              (SELECT COUNT(*) FROM bim.ElementMapping mp WHERE mp.ModelId = @modelId AND mp.Status <> N'REMOVED'
                  AND EXISTS (SELECT 1 FROM bim.Element f WHERE f.VersionId = @from AND f.GlobalId = mp.GlobalId)
                  AND NOT EXISTS (SELECT 1 FROM bim.Element t WHERE t.VersionId = @to AND t.GlobalId = mp.GlobalId))
            """, new { modelId, from = fromVersionId, to = toVersionId }, Db.Transaction);
        return r;
    }

    public async Task<IReadOnlyList<CompareItemDto>> CompareItemsAsync(long modelId, long fromVersionId, long toVersionId, string? change, int max) =>
        (await QueryAsync<CompareItemDto>("""
            SELECT TOP (@max) x.GlobalId, x.Change, x.IfcType, x.Name, x.Tag, s.Name AS StoreyName,
                   (SELECT COUNT(*) FROM bim.ElementMapping mp WHERE mp.ModelId = @modelId AND mp.GlobalId = x.GlobalId AND mp.Status <> N'REMOVED') AS ActiveMappings
            FROM (
                SELECT t.GlobalId, N'ADDED' AS Change, t.IfcType, t.Name, t.Tag, t.StoreyId FROM bim.Element t
                WHERE t.VersionId = @to AND NOT EXISTS (SELECT 1 FROM bim.Element f WHERE f.VersionId = @from AND f.GlobalId = t.GlobalId)
                  AND (@change IS NULL OR @change = N'ADDED')
                UNION ALL
                SELECT f.GlobalId, N'REMOVED', f.IfcType, f.Name, f.Tag, f.StoreyId FROM bim.Element f
                WHERE f.VersionId = @from AND NOT EXISTS (SELECT 1 FROM bim.Element t WHERE t.VersionId = @to AND t.GlobalId = f.GlobalId)
                  AND (@change IS NULL OR @change = N'REMOVED')
                UNION ALL
                SELECT t.GlobalId, N'CHANGED', t.IfcType, t.Name, t.Tag, t.StoreyId FROM bim.Element f
                JOIN bim.Element t ON t.VersionId = @to AND t.GlobalId = f.GlobalId
                WHERE f.VersionId = @from AND f.Signature <> t.Signature AND (@change IS NULL OR @change = N'CHANGED')
            ) x LEFT JOIN bim.Storey s ON s.Id = x.StoreyId
            ORDER BY CASE x.Change WHEN N'REMOVED' THEN 0 WHEN N'CHANGED' THEN 1 ELSE 2 END, x.IfcType, x.Name, x.GlobalId
            """, new { modelId, from = fromVersionId, to = toVersionId, change, max })).ToList();

    // ================================================================ mapping targets
    /// <summary>Label of each ERP record a link can point to. Whitelisted per type – no table name ever comes from input.</summary>
    private const string TargetApply = """
        OUTER APPLY (
            SELECT w.WbsCode AS Code, w.WbsName AS Name, CAST(NULL AS nvarchar(30)) AS Status, w.ProjectId AS ProjectId, CAST(NULL AS nvarchar(30)) AS Confidentiality
              FROM prj.WbsItem w WHERE mp.TargetType = N'WBS' AND w.Id = mp.TargetId AND w.TenantId = mp.TenantId
            UNION ALL
            SELECT b.BoqNo + N' / ' + i.ItemNo, i.Description, b.Status, ISNULL(b.ProjectId, -1), NULL
              FROM est.BoqItem i JOIN est.Boq b ON b.Id = i.BoqId
              WHERE mp.TargetType = N'BOQ_ITEM' AND i.Id = mp.TargetId AND b.TenantId = mp.TenantId AND b.CompanyId = mp.CompanyId AND b.IsDeleted = 0
            UNION ALL
            SELECT c.CostCode, c.CostName, CASE WHEN c.IsActive = 1 THEN N'ACTIVE' ELSE N'INACTIVE' END, NULL, NULL
              FROM est.CostCode c WHERE mp.TargetType = N'COST_CODE' AND c.Id = mp.TargetId AND c.TenantId = mp.TenantId AND c.IsDeleted = 0
            UNION ALL
            SELECT x.MaterialCode, x.MaterialName, x.Status, NULL, NULL
              FROM mat.Material x WHERE mp.TargetType = N'MATERIAL' AND x.Id = mp.TargetId AND x.TenantId = mp.TenantId AND x.IsDeleted = 0
            UNION ALL
            SELECT x.PoNo, pt.PartnerName, x.Status, x.ProjectId, NULL
              FROM pur.PurchaseOrder x JOIN core.Partner pt ON pt.Id = x.SupplierPartnerId
              WHERE mp.TargetType = N'PO' AND x.Id = mp.TargetId AND x.TenantId = mp.TenantId AND x.CompanyId = mp.CompanyId AND x.IsDeleted = 0
            UNION ALL
            SELECT x.ContractNo, x.ContractName, x.Status, x.ProjectId, NULL
              FROM ctr.Contract x WHERE mp.TargetType = N'CONTRACT' AND x.Id = mp.TargetId AND x.TenantId = mp.TenantId AND x.CompanyId = mp.CompanyId AND x.IsDeleted = 0
            UNION ALL
            SELECT x.DocumentNo, CASE WHEN x.Confidentiality IN (N'CONFIDENTIAL', N'RESTRICTED') THEN N'(tài liệu bảo mật)' ELSE x.Title END, x.Status,
                   ISNULL(x.ProjectId, -1), x.Confidentiality
              FROM doc.Document x WHERE mp.TargetType = N'DOCUMENT' AND x.Id = mp.TargetId AND x.TenantId = mp.TenantId AND x.CompanyId = mp.CompanyId AND x.IsDeleted = 0
            UNION ALL
            SELECT x.IssueNo, x.Title, x.Status, x.ProjectId, NULL
              FROM ops.FieldIssue x WHERE mp.TargetType = N'ISSUE' AND x.Id = mp.TargetId AND x.TenantId = mp.TenantId AND x.CompanyId = mp.CompanyId AND x.IsDeleted = 0
            UNION ALL
            SELECT x.InspectionNo, x.InspectionType + N' – ' + x.Result, x.Status, x.ProjectId, NULL
              FROM ops.QualityInspection x WHERE mp.TargetType = N'QUALITY' AND x.Id = mp.TargetId AND x.TenantId = mp.TenantId AND x.CompanyId = mp.CompanyId AND x.IsDeleted = 0
            UNION ALL
            SELECT x.AcceptanceNo, x.AcceptanceType, x.Status, x.ProjectId, NULL
              FROM acp.Acceptance x WHERE mp.TargetType = N'ACCEPTANCE' AND x.Id = mp.TargetId AND x.TenantId = mp.TenantId AND x.CompanyId = mp.CompanyId AND x.IsDeleted = 0
            UNION ALL
            SELECT x.VariationNo, x.Title, x.Status, x.ProjectId, NULL
              FROM ctr.Variation x WHERE mp.TargetType = N'VARIATION' AND x.Id = mp.TargetId AND x.TenantId = mp.TenantId AND x.CompanyId = mp.CompanyId AND x.IsDeleted = 0
        ) t
        """;

    public Task<TargetRef?> TargetAsync(long tenantId, long companyId, string targetType, long targetId) => FirstAsync<TargetRef?>($"""
        SELECT t.Code, t.Name, t.Status, t.ProjectId, t.Confidentiality
        FROM (SELECT @tenantId AS TenantId, @companyId AS CompanyId, @targetType AS TargetType, @targetId AS TargetId) mp
        {TargetApply}
        WHERE t.Code IS NOT NULL
        """, new { tenantId, companyId, targetType, targetId });

    /// <summary>Records of the project (or tenant master data) a person can pick as a link target. One whitelisted query per type.</summary>
    private static readonly Dictionary<string, string> OptionSql = new()
    {
        ["WBS"] = "SELECT TOP (@n) Id, WbsCode AS Code, WbsName AS Name, CAST(NULL AS nvarchar(50)) AS Extra FROM prj.WbsItem WHERE TenantId = @tenantId AND ProjectId = @projectId AND (@search IS NULL OR WbsCode LIKE @search OR WbsName LIKE @search) ORDER BY WbsCode",
        ["BOQ_ITEM"] = "SELECT TOP (@n) i.Id, b.BoqNo + N' / ' + i.ItemNo AS Code, i.Description AS Name, b.Status AS Extra FROM est.BoqItem i JOIN est.Boq b ON b.Id = i.BoqId WHERE b.TenantId = @tenantId AND b.CompanyId = @companyId AND b.ProjectId = @projectId AND b.IsDeleted = 0 AND i.ItemType <> N'SECTION' AND (@search IS NULL OR i.ItemNo LIKE @search OR i.Description LIKE @search OR b.BoqNo LIKE @search) ORDER BY b.Id DESC, i.SortOrder, i.Id",
        ["COST_CODE"] = "SELECT TOP (@n) Id, CostCode AS Code, CostName AS Name, CostElement AS Extra FROM est.CostCode WHERE TenantId = @tenantId AND IsDeleted = 0 AND IsActive = 1 AND (@search IS NULL OR CostCode LIKE @search OR CostName LIKE @search) ORDER BY CostCode",
        ["MATERIAL"] = "SELECT TOP (@n) Id, MaterialCode AS Code, MaterialName AS Name, Specification AS Extra FROM mat.Material WHERE TenantId = @tenantId AND IsDeleted = 0 AND (@search IS NULL OR MaterialCode LIKE @search OR MaterialName LIKE @search) ORDER BY MaterialCode",
        ["PO"] = "SELECT TOP (@n) x.Id, x.PoNo AS Code, pt.PartnerName AS Name, x.Status AS Extra FROM pur.PurchaseOrder x JOIN core.Partner pt ON pt.Id = x.SupplierPartnerId WHERE x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.ProjectId = @projectId AND x.IsDeleted = 0 AND (@search IS NULL OR x.PoNo LIKE @search OR pt.PartnerName LIKE @search) ORDER BY x.Id DESC",
        ["CONTRACT"] = "SELECT TOP (@n) Id, ContractNo AS Code, ContractName AS Name, ContractType AS Extra FROM ctr.Contract WHERE TenantId = @tenantId AND CompanyId = @companyId AND ProjectId = @projectId AND IsDeleted = 0 AND (@search IS NULL OR ContractNo LIKE @search OR ContractName LIKE @search) ORDER BY Id DESC",
        ["DOCUMENT"] = "SELECT TOP (@n) Id, DocumentNo AS Code, CASE WHEN Confidentiality IN (N'CONFIDENTIAL', N'RESTRICTED') THEN N'(tài liệu bảo mật)' ELSE Title END AS Name, Category AS Extra FROM doc.Document WHERE TenantId = @tenantId AND CompanyId = @companyId AND ProjectId = @projectId AND IsDeleted = 0 AND (@search IS NULL OR DocumentNo LIKE @search OR (Title LIKE @search AND Confidentiality NOT IN (N'CONFIDENTIAL', N'RESTRICTED'))) ORDER BY Id DESC",
        ["ISSUE"] = "SELECT TOP (@n) Id, IssueNo AS Code, Title AS Name, Status AS Extra FROM ops.FieldIssue WHERE TenantId = @tenantId AND CompanyId = @companyId AND ProjectId = @projectId AND IsDeleted = 0 AND (@search IS NULL OR IssueNo LIKE @search OR Title LIKE @search) ORDER BY Id DESC",
        ["QUALITY"] = "SELECT TOP (@n) Id, InspectionNo AS Code, InspectionType + N' – ' + Result AS Name, Status AS Extra FROM ops.QualityInspection WHERE TenantId = @tenantId AND CompanyId = @companyId AND ProjectId = @projectId AND IsDeleted = 0 AND (@search IS NULL OR InspectionNo LIKE @search) ORDER BY Id DESC",
        ["ACCEPTANCE"] = "SELECT TOP (@n) Id, AcceptanceNo AS Code, AcceptanceType AS Name, Status AS Extra FROM acp.Acceptance WHERE TenantId = @tenantId AND CompanyId = @companyId AND ProjectId = @projectId AND IsDeleted = 0 AND (@search IS NULL OR AcceptanceNo LIKE @search) ORDER BY Id DESC",
        ["VARIATION"] = "SELECT TOP (@n) Id, VariationNo AS Code, Title AS Name, Status AS Extra FROM ctr.Variation WHERE TenantId = @tenantId AND CompanyId = @companyId AND ProjectId = @projectId AND IsDeleted = 0 AND (@search IS NULL OR VariationNo LIKE @search OR Title LIKE @search) ORDER BY Id DESC",
    };

    public async Task<PagedResult<TargetOptionDto>> TargetOptionsAsync(long tenantId, long companyId, long projectId, string targetType, string? search, int pageSize)
    {
        if (!OptionSql.TryGetValue(targetType, out var sql)) return new PagedResult<TargetOptionDto>([], 1, pageSize, 0);
        var items = (await QueryAsync<TargetOptionDto>(sql, new { tenantId, companyId, projectId, search = Like(search), n = pageSize })).ToList();
        return new PagedResult<TargetOptionDto>(items, 1, pageSize, items.Count);
    }

    // ================================================================ mappings
    private static readonly string MappingSelect = $"""
        SELECT mp.Id, mp.ModelId, mp.GlobalId, mp.TargetType, mp.TargetId, t.Code AS TargetCode, t.Name AS TargetName, t.Status AS TargetStatus,
               CAST(CASE WHEN t.Code IS NULL THEN 1 ELSE 0 END AS bit) AS Hidden, mp.Status, mp.Note, vf.VersionNo AS ValidFromVersionNo,
               vl.VersionNo AS LastSeenVersionNo, mp.CreatedAt, u.FullName AS CreatedByName, e.Name AS ElementName, e.IfcType
        FROM bim.ElementMapping mp
        {TargetApply}
        JOIN bim.ModelVersion vf ON vf.Id = mp.ValidFromVersionId
        JOIN bim.ModelVersion vl ON vl.Id = mp.LastSeenVersionId
        LEFT JOIN core.AppUser u ON u.Id = mp.CreatedBy
        LEFT JOIN bim.Element e ON e.VersionId = CASE WHEN mp.Status = N'ACTIVE' AND @cv > 0 THEN @cv ELSE mp.LastSeenVersionId END AND e.GlobalId = mp.GlobalId
        """;

    public async Task<IReadOnlyList<MappingDto>> MappingsForElementAsync(long modelId, string globalId, long versionId) =>
        (await QueryAsync<MappingDto>(MappingSelect + """
             WHERE mp.ModelId = @modelId AND mp.GlobalId = @g AND mp.Status <> N'REMOVED' ORDER BY mp.TargetType, mp.Id
            """, new { modelId, cv = versionId, g = new DbString { Value = globalId, IsAnsi = true, Length = 22 } })).ToList();

    public async Task<PagedResult<MappingDto>> MappingsAsync(long tenantId, long projectId, MappingQuery q, long currentVersionId)
    {
        const string where = """
             WHERE mp.TenantId = @tenantId AND mp.ProjectId = @projectId AND (@modelId IS NULL OR mp.ModelId = @modelId)
               AND ((@status IS NULL AND mp.Status <> N'REMOVED') OR mp.Status = @status)
               AND (@targetType IS NULL OR mp.TargetType = @targetType) AND (@targetId IS NULL OR mp.TargetId = @targetId)
            """;
        var p = new { tenantId, projectId, q.ModelId, status = q.Status, q.TargetType, q.TargetId, cv = currentVersionId, q.Offset, q.PageSize };
        using var grid = await MultiAsync($"""
            {MappingSelect} {where} ORDER BY mp.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            SELECT COUNT(*) FROM bim.ElementMapping mp {where};
            """, p);
        var items = (await grid.ReadAsync<MappingDto>()).ToList();
        return new PagedResult<MappingDto>(items, q.Page, q.PageSize, await grid.ReadSingleAsync<long>());
    }

    public Task<MappingDto?> MappingAsync(long tenantId, long companyId, long mappingId) =>
        FirstAsync<MappingDto?>(MappingSelect.Replace("@cv > 0 THEN @cv", "m2.CurrentVersionId IS NOT NULL THEN m2.CurrentVersionId")
                .Replace("FROM bim.ElementMapping mp", "FROM bim.ElementMapping mp JOIN bim.Model m2 ON m2.Id = mp.ModelId")
            + " WHERE mp.TenantId = @tenantId AND mp.CompanyId = @companyId AND mp.Id = @mappingId", new { tenantId, companyId, mappingId });

    public async Task<(long ModelId, long ProjectId, string GlobalId, string Status, long LastSeenVersionId)?> MappingHeadAsync(long tenantId, long companyId, long mappingId)
    {
        var r = await FirstAsync<(long, long, string, string, long)?>("""
            SELECT ModelId, ProjectId, GlobalId, Status, LastSeenVersionId FROM bim.ElementMapping WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @mappingId
            """, new { tenantId, companyId, mappingId });
        return r;
    }

    public async Task<IReadOnlyList<(string GlobalId, long MappingId)>> LiveMappingsAsync(long modelId, string targetType, long targetId,
        IReadOnlyCollection<string> globalIds) =>
        (await QueryAsync<(string, long)>($"""
            SELECT mp.GlobalId, mp.Id FROM bim.ElementMapping mp WITH (UPDLOCK, HOLDLOCK)
            WHERE mp.ModelId = @modelId AND mp.TargetType = @targetType AND mp.TargetId = @targetId AND mp.Status <> N'REMOVED' AND mp.GlobalId IN {GuidList}
            """, new { modelId, targetType, targetId, guids = Json(globalIds) })).ToList();

    public Task<long> InsertMappingAsync(long tenantId, long companyId, long projectId, long modelId, string globalId, string targetType, long targetId, string? note,
        long versionId, long userId) => ScalarAsync<long>("""
        INSERT bim.ElementMapping(TenantId, CompanyId, ProjectId, ModelId, GlobalId, TargetType, TargetId, Note, ValidFromVersionId, LastSeenVersionId, CreatedBy)
        OUTPUT INSERTED.Id VALUES (@tenantId, @companyId, @projectId, @modelId, @g, @targetType, @targetId, @note, @versionId, @versionId, @userId)
        """, new { tenantId, companyId, projectId, modelId, g = new DbString { Value = globalId, IsAnsi = true, Length = 22 }, targetType, targetId, note, versionId, userId });

    public Task InsertChangeAsync(long tenantId, long mappingId, long? versionId, string action, string? oldGlobalId, string? newGlobalId, string? note, long? userId) =>
        ExecAsync("""
            INSERT bim.MappingChange(TenantId, MappingId, VersionId, Action, OldGlobalId, NewGlobalId, Note, CreatedBy)
            VALUES (@tenantId, @mappingId, @versionId, @action, @oldG, @newG, @note, @userId)
            """, new { tenantId, mappingId, versionId, action, oldG = new DbString { Value = oldGlobalId, IsAnsi = true, Length = 22 },
            newG = new DbString { Value = newGlobalId, IsAnsi = true, Length = 22 }, note, userId = userId is > 0 ? userId : null });

    public async Task<bool> RemapAsync(long mappingId, string newGlobalId, long versionId, long userId) => await ExecAsync("""
        UPDATE bim.ElementMapping SET GlobalId = @g, Status = N'ACTIVE', LastSeenVersionId = @versionId, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
        WHERE Id = @mappingId AND Status <> N'REMOVED'
        """, new { mappingId, g = new DbString { Value = newGlobalId, IsAnsi = true, Length = 22 }, versionId, userId }) == 1;

    public async Task<bool> RemoveMappingAsync(long mappingId, long userId) => await ExecAsync("""
        UPDATE bim.ElementMapping SET Status = N'REMOVED', UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @mappingId AND Status <> N'REMOVED'
        """, new { mappingId, userId }) == 1;

    private const string ChangeSelect = """
        SELECT c.Id, c.MappingId, v.VersionNo, c.Action, c.OldGlobalId, c.NewGlobalId, c.Note, c.CreatedAt, u.FullName AS CreatedByName
        FROM bim.MappingChange c LEFT JOIN bim.ModelVersion v ON v.Id = c.VersionId LEFT JOIN core.AppUser u ON u.Id = c.CreatedBy
        """;

    public async Task<IReadOnlyList<MappingChangeDto>> HistoryForElementAsync(long modelId, string globalId) => (await QueryAsync<MappingChangeDto>(
        ChangeSelect.Replace("SELECT c.Id", "SELECT TOP 200 c.Id") + """
         JOIN bim.ElementMapping mp ON mp.Id = c.MappingId
        WHERE mp.ModelId = @modelId AND (mp.GlobalId = @g OR c.OldGlobalId = @g OR c.NewGlobalId = @g) ORDER BY c.CreatedAt DESC, c.Id DESC
        """, new { modelId, g = new DbString { Value = globalId, IsAnsi = true, Length = 22 } })).ToList();

    public async Task<IReadOnlyList<MappingChangeDto>> HistoryAsync(long mappingId) =>
        (await QueryAsync<MappingChangeDto>(ChangeSelect + " WHERE c.MappingId = @mappingId ORDER BY c.CreatedAt DESC, c.Id DESC", new { mappingId })).ToList();

    public async Task<IReadOnlyList<MappingLink>> ActiveLinksAsync(long modelId) => (await QueryAsync<MappingLink>(
        "SELECT GlobalId, TargetType, TargetId FROM bim.ElementMapping WHERE ModelId = @modelId AND Status = N'ACTIVE'", new { modelId })).ToList();

    // ================================================================ viewpoints
    private const string ViewpointSelect = """
        SELECT vp.Id, vp.ModelId, vp.VersionId, v.VersionNo, vp.Name, vp.Camera, vp.State, vp.CreatedAt, vp.CreatedBy, u.FullName AS CreatedByName
        FROM bim.Viewpoint vp JOIN bim.ModelVersion v ON v.Id = vp.VersionId LEFT JOIN core.AppUser u ON u.Id = vp.CreatedBy
        """;

    public async Task<IReadOnlyList<ViewpointDto>> ViewpointsAsync(long modelId) =>
        (await QueryAsync<ViewpointDto>(ViewpointSelect + " WHERE vp.ModelId = @modelId AND vp.IsDeleted = 0 ORDER BY vp.Id DESC", new { modelId })).ToList();

    public Task<long> InsertViewpointAsync(long tenantId, long modelId, ViewpointInput i, long userId) => ScalarAsync<long>("""
        INSERT bim.Viewpoint(TenantId, ModelId, VersionId, Name, Camera, State, CreatedBy) OUTPUT INSERTED.Id
        VALUES (@tenantId, @modelId, @VersionId, @Name, @Camera, @State, @userId)
        """, new { tenantId, modelId, i.VersionId, i.Name, i.Camera, i.State, userId });

    public Task<ViewpointDto?> ViewpointAsync(long tenantId, long id) =>
        FirstAsync<ViewpointDto?>(ViewpointSelect + " WHERE vp.TenantId = @tenantId AND vp.Id = @id AND vp.IsDeleted = 0", new { tenantId, id });

    public async Task<bool> DeleteViewpointAsync(long id) => await ExecAsync("UPDATE bim.Viewpoint SET IsDeleted = 1 WHERE Id = @id AND IsDeleted = 0", new { id }) == 1;

    // ================================================================ schedule (4D)
    private sealed record WbsRaw(long Id, long? ParentId, string WbsCode, string WbsName, DateTime? PlannedStart, DateTime? PlannedEnd, DateTime? ActualStart,
        DateTime? ActualEnd, decimal ProgressPercent, decimal Weight);

    public async Task<IReadOnlyList<WbsScheduleRow>> WbsAsync(long projectId) => (await QueryAsync<WbsRaw>("""
        SELECT Id, ParentId, WbsCode, WbsName, PlannedStart, PlannedEnd, ActualStart, ActualEnd, ProgressPercent, Weight FROM prj.WbsItem
        WHERE ProjectId = @projectId ORDER BY WbsCode
        """, new { projectId })).Select(r => new WbsScheduleRow(r.Id, r.ParentId, r.WbsCode, r.WbsName, D(r.PlannedStart), D(r.PlannedEnd), D(r.ActualStart),
        D(r.ActualEnd), r.ProgressPercent, r.Weight)).ToList();

    private sealed record ProgressRaw(long WbsItemId, DateTime EntryDate, decimal ProgressPercent);

    public async Task<IReadOnlyList<VerifiedProgressRow>> VerifiedProgressAsync(long projectId) => (await QueryAsync<ProgressRaw>("""
        SELECT WbsItemId, EntryDate, ISNULL(ProgressPercent, 0) AS ProgressPercent FROM ops.ProgressEntry
        WHERE ProjectId = @projectId AND WbsItemId IS NOT NULL AND IsDeleted = 0 AND Status = N'VERIFIED' ORDER BY EntryDate, Id
        """, new { projectId })).Select(r => new VerifiedProgressRow(r.WbsItemId, DateOnly.FromDateTime(r.EntryDate), r.ProgressPercent)).ToList();

    public async Task<IReadOnlyList<DependencyRow>> DependenciesAsync(long projectId) => (await QueryAsync<DependencyRow>("""
        SELECT d.Id, d.PredecessorId, d.SuccessorId, d.DependencyType, d.LagDays FROM prj.WbsDependency d
        JOIN prj.WbsItem p ON p.Id = d.PredecessorId JOIN prj.WbsItem s ON s.Id = d.SuccessorId
        WHERE p.ProjectId = @projectId AND s.ProjectId = @projectId
        """, new { projectId })).ToList();

    public async Task<IReadOnlyList<WbsDependencyDto>> DependencyDtosAsync(long projectId) => (await QueryAsync<WbsDependencyDto>("""
        SELECT d.Id, d.PredecessorId, p.WbsCode AS PredecessorCode, d.SuccessorId, s.WbsCode AS SuccessorCode, d.DependencyType, d.LagDays
        FROM prj.WbsDependency d JOIN prj.WbsItem p ON p.Id = d.PredecessorId JOIN prj.WbsItem s ON s.Id = d.SuccessorId
        WHERE p.ProjectId = @projectId AND s.ProjectId = @projectId ORDER BY p.WbsCode, s.WbsCode
        """, new { projectId })).ToList();

    public Task<long> InsertDependencyAsync(long tenantId, WbsDependencyInput i, long userId) => ScalarAsync<long>("""
        INSERT prj.WbsDependency(TenantId, PredecessorId, SuccessorId, DependencyType, LagDays, CreatedBy) OUTPUT INSERTED.Id
        VALUES (@tenantId, @PredecessorId, @SuccessorId, @DependencyType, @LagDays, @userId)
        """, new { tenantId, i.PredecessorId, i.SuccessorId, i.DependencyType, i.LagDays, userId });

    public async Task<(long ProjectId, long Id)?> DependencyAsync(long tenantId, long id) => await FirstAsync<(long, long)?>("""
        SELECT p.ProjectId, d.Id FROM prj.WbsDependency d JOIN prj.WbsItem p ON p.Id = d.PredecessorId WHERE d.TenantId = @tenantId AND d.Id = @id
        """, new { tenantId, id });

    public async Task<bool> DeleteDependencyAsync(long id) => await ExecAsync("DELETE FROM prj.WbsDependency WHERE Id = @id", new { id }) == 1;

    public async Task<bool> DependencyExistsAsync(long predecessorId, long successorId) => await ScalarAsync<int>(
        "SELECT COUNT(*) FROM prj.WbsDependency WHERE PredecessorId = @predecessorId AND SuccessorId = @successorId", new { predecessorId, successorId }) > 0;

    // ================================================================ cost (5D)
    public async Task<IReadOnlyList<BoqLineRow>> BoqLinesAsync(long tenantId, long companyId, long projectId, IReadOnlyCollection<long>? onlyIds = null) =>
        (await QueryAsync<BoqLineRow>($"""
            SELECT i.Id, i.BoqId, b.BoqNo, i.ItemNo, i.Description, u.UomCode, i.Quantity, i.Amount, i.WbsItemId, i.CostCodeId
            FROM est.BoqItem i JOIN est.Boq b ON b.Id = i.BoqId LEFT JOIN mat.Uom u ON u.Id = i.UomId
            WHERE b.TenantId = @tenantId AND b.CompanyId = @companyId AND b.ProjectId = @projectId AND b.IsDeleted = 0 AND i.ItemType <> N'SECTION'
              AND ((@ids IS NULL AND b.Status IN (N'APPROVED', N'LOCKED'))
                   OR (@ids IS NOT NULL AND i.Id IN (SELECT CAST(j.value AS bigint) FROM {SqlCompat.OpenJson("@ids")} j)))
            ORDER BY b.Id, i.SortOrder, i.Id
            """, new { tenantId, companyId, projectId, ids = onlyIds is null ? SqlCompat.NullList : JsonIds(onlyIds) })).ToList();

    public async Task<IReadOnlyList<BudgetLineRow>> BudgetLinesAsync(long tenantId, long projectId) => (await QueryAsync<BudgetLineRow>("""
        SELECT l.Id, l.CostCodeId, l.WbsItemId, l.Amount FROM fin.BudgetLine l JOIN fin.Budget b ON b.Id = l.BudgetId
        WHERE b.TenantId = @tenantId AND b.ProjectId = @projectId AND b.IsCurrent = 1 AND b.IsDeleted = 0 AND b.Status = N'APPROVED'
        """, new { tenantId, projectId })).ToList();

    public async Task<IReadOnlyList<LedgerSumRow>> LedgerSumsAsync(long tenantId, long projectId) => (await QueryAsync<LedgerSumRow>($"""
        {CostAllocationRepository.Decimals}
        -- V063: cost split over WBS items / cost codes by the allocations in force (totals equal the ledger's)
        SELECT WbsItemId, CostCodeId, Stage, SUM(Amount) AS Amount FROM fin.fn_ProjectCostAllocated(@tenantId, @projectId, @dec)
        GROUP BY WbsItemId, CostCodeId, Stage
        """, new { tenantId, projectId })).ToList();

    public async Task<IReadOnlyList<(long Id, string Code, string Name)>> CostCodesAsync(long tenantId, IReadOnlyCollection<long> ids) =>
        ids.Count == 0 ? [] : (await QueryAsync<(long, string, string)>(
            $"SELECT Id, CostCode, CostName FROM est.CostCode WHERE TenantId = @tenantId AND Id IN (SELECT CAST(j.value AS bigint) FROM {SqlCompat.OpenJson("@ids")} j)",
            new { tenantId, ids = JsonIds(ids) })).ToList();
}

/// <summary>SqlBulkCopy writer for the element and property rows of a version (own connection, batches; constraints checked).</summary>
public sealed class BimBulkWriter(DatabaseOptions options) : IBimBulkWriter
{
    private const int Batch = 20_000;
    private const decimal MaxDecimal = 9_999_999_999_999m; // decimal(19,6)

    /// <summary>Column widths of the bim tables: longer text is cut, not rejected (IFC has no length limit).</summary>
    private static object Text(string? s, int max) => s is null ? DBNull.Value : s.Length <= max ? s : s[..max];
    /// <summary>A value that does not fit decimal(19,6) is stored as NULL (it is then reported as missing, never as a wrong number).</summary>
    private static object Num(decimal? d) => d is { } x && Math.Abs(x) <= MaxDecimal ? Math.Round(x, 6) : DBNull.Value;
    private static object Num(double? d) => d is { } x && !double.IsNaN(x) && !double.IsInfinity(x) && Math.Abs(x) <= (double)MaxDecimal
        ? Math.Round((decimal)x, 6) : DBNull.Value;

    public async Task PurgeVersionAsync(long versionId, CancellationToken ct)
    {
        await using var conn = new SqlConnection(options.ConnectionString);
        await conn.OpenAsync(ct);
        foreach (var table in new[] { "bim.ElementProperty", "bim.Element", "bim.Storey" })
            while (await conn.ExecuteAsync(new CommandDefinition($"DELETE TOP (50000) FROM {table} WHERE VersionId = @versionId", new { versionId },
                       commandTimeout: 600, cancellationToken: ct)) > 0) { }
    }

    private async Task CopyAsync(SqlConnection conn, string table, DataTable data, CancellationToken ct)
    {
        using var copy = new SqlBulkCopy(conn, SqlBulkCopyOptions.CheckConstraints, null)
        {
            DestinationTableName = table, BulkCopyTimeout = 0, BatchSize = Batch,
        };
        foreach (DataColumn c in data.Columns) copy.ColumnMappings.Add(c.ColumnName, c.ColumnName);
        await copy.WriteToServerAsync(data, ct);
        data.Clear();
    }

    public async Task WriteElementsAsync(long tenantId, long versionId, IEnumerable<IfcElementRow> rows, IReadOnlyDictionary<int, long> storeyIds, CancellationToken ct)
    {
        await using var conn = new SqlConnection(options.ConnectionString);
        await conn.OpenAsync(ct);
        var t = new DataTable();
        t.Columns.Add("TenantId", typeof(long)); t.Columns.Add("VersionId", typeof(long)); t.Columns.Add("ExpressId", typeof(int));
        t.Columns.Add("GlobalId", typeof(string)); t.Columns.Add("IfcType", typeof(string)); t.Columns.Add("Name", typeof(string));
        t.Columns.Add("ObjectType", typeof(string)); t.Columns.Add("Tag", typeof(string)); t.Columns.Add("StoreyId", typeof(long));
        t.Columns.Add("TypeName", typeof(string)); t.Columns.Add("Material", typeof(string)); t.Columns.Add("Length", typeof(decimal));
        t.Columns.Add("Area", typeof(decimal)); t.Columns.Add("Volume", typeof(decimal)); t.Columns.Add("Weight", typeof(decimal));
        t.Columns.Add("Quantity", typeof(decimal)); t.Columns.Add("Signature", typeof(byte[]));
        foreach (var e in rows)
        {
            object storey = e.StoreyExpressId is { } s && storeyIds.TryGetValue(s, out var sid) ? sid : DBNull.Value;
            t.Rows.Add(tenantId, versionId, e.ExpressId, e.GlobalId, Text(e.IfcType, 64), Text(e.Name, 255), Text(e.ObjectType, 255), Text(e.Tag, 100),
                storey, Text(e.TypeName, 255), Text(e.Material, 255), Num(e.Length), Num(e.Area), Num(e.Volume), Num(e.Weight), Num(e.Count), e.Signature);
            if (t.Rows.Count >= Batch) await CopyAsync(conn, "bim.Element", t, ct);
        }
        if (t.Rows.Count > 0) await CopyAsync(conn, "bim.Element", t, ct);
    }

    public async Task<long> WritePropertiesAsync(long tenantId, long versionId, IEnumerable<IfcPropertyRow> rows, CancellationToken ct)
    {
        await using var conn = new SqlConnection(options.ConnectionString);
        await conn.OpenAsync(ct);
        var t = new DataTable();
        t.Columns.Add("TenantId", typeof(long)); t.Columns.Add("VersionId", typeof(long)); t.Columns.Add("ExpressId", typeof(int));
        t.Columns.Add("SetName", typeof(string)); t.Columns.Add("Name", typeof(string)); t.Columns.Add("Value", typeof(string));
        t.Columns.Add("NumericValue", typeof(decimal)); t.Columns.Add("Kind", typeof(string));
        long n = 0;
        foreach (var p in rows)
        {
            t.Rows.Add(tenantId, versionId, p.ElementExpressId, Text(p.SetName, 255), Text(p.Name, 255), Text(p.Value, 1000), Num(p.Number), p.Kind.ToString());
            n++;
            if (t.Rows.Count >= Batch) await CopyAsync(conn, "bim.ElementProperty", t, ct);
        }
        if (t.Rows.Count > 0) await CopyAsync(conn, "bim.ElementProperty", t, ct);
        return n;
    }
}
