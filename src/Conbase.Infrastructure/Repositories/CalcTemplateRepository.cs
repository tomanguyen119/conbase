using System.Text.Json;
using Conbase.Application.Abstractions;
using Conbase.Application.Estimates;
using Conbase.Infrastructure.Data;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Cost summary templates and the calculation data of estimates (V077).</summary>
public sealed class CalcTemplateRepository(IDbSession db) : RepositoryBase(db), ICalcTemplateRepository
{
    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["templateCode"] = "t.TemplateCode", ["templateName"] = "t.TemplateName", ["status"] = "t.Status", ["createdAt"] = "t.CreatedAt",
    };

    private const string UsedBy = "(SELECT COUNT(*) FROM est.Estimate e WHERE e.CalcTemplateId = t.Id AND e.IsDeleted = 0)";
    private const string Newer = """
        CAST(CASE WHEN EXISTS (SELECT 1 FROM est.CalcTemplate x WHERE x.TenantId = t.TenantId AND x.TemplateCode = t.TemplateCode AND x.IsDeleted = 0
            AND x.VersionNo > t.VersionNo) THEN 1 ELSE 0 END AS bit)
        """;

    public async Task<PagedResult<CalcTemplateListItem>> ListAsync(long tenantId, CalcTemplateQuery q)
    {
        var where = $"""
            t.TenantId = @tenantId AND t.IsDeleted = 0 AND (@status IS NULL OR t.Status = @status)
            AND (@search IS NULL OR t.TemplateCode LIKE @search OR t.TemplateName LIKE @search)
            AND (@latest = 0 OR {Newer} = 0)
            """;
        var p = new { tenantId, status = q.Status, search = Like(q.Search), latest = q.LatestOnly, q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM est.CalcTemplate t WHERE {where}", p);
        var order = q.Sort is null ? "t.IsCompat DESC, t.TemplateCode, t.VersionNo DESC" : q.ResolveSort(Sorts, "t.TemplateCode");
        var items = await QueryAsync<CalcTemplateListItem>($"""
            SELECT t.Id, t.TemplateCode, t.TemplateName, t.VersionNo, t.FileType, l.DocNo AS LegalDocNo, t.Status, t.IsCompat,
                   (SELECT COUNT(*) FROM est.CalcTemplateLine cl WHERE cl.TemplateId = t.Id) AS Lines, {UsedBy} AS UsedBy, t.CreatedAt
            FROM est.CalcTemplate t LEFT JOIN est.LegalDocument l ON l.Id = t.LegalDocumentId
            WHERE {where} ORDER BY {order}, t.Id OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<CalcTemplateListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<CalcTemplateRow?> GetAsync(long tenantId, long id) =>
        FirstAsync<CalcTemplateRow?>($"""
            SELECT t.Id, t.TemplateCode, t.TemplateName, t.VersionNo, t.PreviousVersionId, t.FileType, t.LegalDocumentId, l.DocNo AS LegalDocNo,
                   CAST(t.DefaultRoundDecimals AS int) AS DefaultRoundDecimals, t.Description, t.Status, t.IsCompat, {UsedBy} AS UsedBy, {Newer} AS HasNewerVersion,
                   {RowVersionB64("t.RowVersion")} AS RowVersion, t.CreatedAt
            FROM est.CalcTemplate t LEFT JOIN est.LegalDocument l ON l.Id = t.LegalDocumentId
            WHERE t.TenantId = @tenantId AND t.Id = @id AND t.IsDeleted = 0
            """, new { tenantId, id });

    public async Task<IReadOnlyList<CalcTemplateLineDto>> LinesAsync(long templateId) =>
        (await QueryAsync<CalcTemplateLineDto>("""
            SELECT Id, SortOrder, LineCode, LineName, Formula, RatePct, CAST(RoundDecimals AS int) AS RoundDecimals, IsVisible, Note
            FROM est.CalcTemplateLine WHERE TemplateId = @templateId ORDER BY SortOrder, Id
            """, new { templateId })).ToList();

    public async Task<bool> CodeTakenAsync(long tenantId, string code, long? exceptChainOf) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM est.CalcTemplate WHERE TenantId = @tenantId AND TemplateCode = @code AND IsDeleted = 0",
            new { tenantId, code }) > 0;

    public Task<int> MaxVersionAsync(long tenantId, string code) =>
        ScalarAsync<int>("""
            SELECT ISNULL(MAX(VersionNo), 0) FROM est.CalcTemplate WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @tenantId AND TemplateCode = @code AND IsDeleted = 0
            """, new { tenantId, code });

    public Task<long> InsertAsync(long tenantId, CalcTemplateInput h, int versionNo, long? previousId, long userId) =>
        ScalarAsync<long>("""
            INSERT est.CalcTemplate (TenantId, TemplateCode, TemplateName, VersionNo, PreviousVersionId, FileType, LegalDocumentId, DefaultRoundDecimals,
                Description, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @TemplateCode, @TemplateName, @versionNo, @previousId, @FileType, @LegalDocumentId, @round, @Description, @userId)
            """, new { tenantId, h.TemplateCode, h.TemplateName, versionNo, previousId, h.FileType, h.LegalDocumentId, round = (byte?)h.DefaultRoundDecimals,
                h.Description, userId });

    public async Task<bool> UpdateAsync(long id, CalcTemplateInput h, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE est.CalcTemplate SET TemplateName = @TemplateName, FileType = @FileType, LegalDocumentId = @LegalDocumentId, DefaultRoundDecimals = @round,
                Description = @Description, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion AND Status = N'DRAFT' AND IsDeleted = 0
            """, new { id, h.TemplateName, h.FileType, h.LegalDocumentId, round = (byte?)h.DefaultRoundDecimals, h.Description, rowVersion, userId }) == 1;

    public async Task ReplaceLinesAsync(long templateId, IReadOnlyList<CalcTemplateLineInput> lines)
    {
        await ExecAsync("DELETE FROM est.CalcTemplateLine WHERE TemplateId = @templateId", new { templateId });
        if (lines.Count == 0) return;
        // sort order computed here (not from OPENJSON [key]) so the same statement runs on SQL Server 2014 (SqlCompat)
        await ExecAsync($"""
            INSERT est.CalcTemplateLine (TemplateId, SortOrder, LineCode, LineName, Formula, RatePct, RoundDecimals, IsVisible, Note)
            SELECT @templateId, v.SortOrder, v.LineCode, v.LineName, v.Formula, v.RatePct, v.RoundDecimals, v.IsVisible, v.Note
            FROM {SqlCompat.OpenJson("@payload", "SortOrder int '$.SortOrder', LineCode nvarchar(20) '$.LineCode', LineName nvarchar(300) '$.LineName', Formula nvarchar(500) '$.Formula', RatePct decimal(9,4) '$.RatePct', RoundDecimals tinyint '$.RoundDecimals', IsVisible bit '$.IsVisible', Note nvarchar(500) '$.Note'")} v
            """, new
        {
            templateId,
            payload = SqlCompat.ToJson(lines.Select((l, i) => new { SortOrder = (i + 1) * 10, l.LineCode, l.LineName, l.Formula, l.RatePct, l.RoundDecimals, l.IsVisible, l.Note })),
        });
    }

    public async Task<IReadOnlyList<CalcVariableDto>> VariablesAsync(long templateId) =>
        (await QueryAsync<CalcVariableDto>("""
            SELECT Id, SortOrder, VariableCode, VariableName, ValueKind, IsRequired, Note
            FROM est.CalcTemplateVariable WHERE TemplateId = @templateId ORDER BY SortOrder, Id
            """, new { templateId })).ToList();

    public async Task ReplaceVariablesAsync(long templateId, IReadOnlyList<CalcVariableInput> variables)
    {
        await ExecAsync("DELETE FROM est.CalcTemplateVariable WHERE TemplateId = @templateId", new { templateId });
        if (variables.Count == 0) return;
        await ExecAsync($"""
            INSERT est.CalcTemplateVariable (TemplateId, SortOrder, VariableCode, VariableName, ValueKind, IsRequired, Note)
            SELECT @templateId, v.SortOrder, v.VariableCode, v.VariableName, v.ValueKind, v.IsRequired, v.Note
            FROM {SqlCompat.OpenJson("@payload", "SortOrder int '$.SortOrder', VariableCode nvarchar(20) '$.VariableCode', VariableName nvarchar(300) '$.VariableName', ValueKind nvarchar(10) '$.ValueKind', IsRequired bit '$.IsRequired', Note nvarchar(500) '$.Note'")} v
            """, new
        {
            templateId,
            payload = SqlCompat.ToJson(variables.Select((v, i) => new { SortOrder = (i + 1) * 10, v.VariableCode, v.VariableName, v.ValueKind, v.IsRequired, v.Note })),
        });
    }

    public async Task<bool> SetStatusAsync(long id, string status, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE est.CalcTemplate SET Status = @status, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion AND IsDeleted = 0
            """, new { id, status, rowVersion, userId }) == 1;

    public async Task<bool> SoftDeleteAsync(long id, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE est.CalcTemplate SET IsDeleted = 1, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion AND Status = N'DRAFT' AND IsDeleted = 0
            """, new { id, rowVersion, userId }) == 1;

    public async Task<bool> LegalExistsAsync(long tenantId, long legalId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM est.LegalDocument WHERE TenantId = @tenantId AND Id = @legalId AND IsDeleted = 0", new { tenantId, legalId }) > 0;

    public async Task<long> EnsureCompatAsync(long tenantId, IReadOnlyList<CalcLineDef> lines, long userId)
    {
        var id = await FirstAsync<long?>("""
            SELECT Id FROM est.CalcTemplate WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @tenantId AND IsCompat = 1 AND IsDeleted = 0
            """, new { tenantId });
        if (id is { } existing) return existing;
        var newId = await ScalarAsync<long>($"""
            INSERT est.CalcTemplate (TenantId, TemplateCode, TemplateName, VersionNo, DefaultRoundDecimals, Description, Status, IsCompat, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, N'{CalcTemplateService.CompatCode}', N'Mặc định (tương thích)', 1, NULL,
                N'Do hệ thống tạo: tái tạo đúng công thức dự toán trước đây (chi phí chung, lợi nhuận, thuế GTGT theo tỷ lệ nhập khi lập dự toán).',
                N'ACTIVE', 1, @userId)
            """, new { tenantId, userId });
        await ReplaceLinesAsync(newId, lines.Select(l => new CalcTemplateLineInput(l.LineCode, l.LineName, l.Formula, l.RatePct, l.RoundDecimals, l.IsVisible))
            .ToList());
        return newId;
    }

    // ------------------------------------------------------------------ estimates

    /// <summary>
    /// VL, NC, M of the BOQ. An analysed line gives its element costs; a line priced by hand goes to the element of its type (vật liệu / nhân công / máy
    /// line) or else of its cost code – the same rule as the estimate snapshot and the reports (EstimateSnapshot.Build), so that a template computing
    /// overhead on NC sees the hand-priced labour too. What is left (work lines, subcontract, other) is K = T − VL − NC − M (discovery C, B4).
    /// </summary>
    public Task<DirectElements> DirectElementsAsync(long boqId) =>
        FirstAsync<DirectElements>("""
            SELECT CAST(ISNULL(SUM(CASE WHEN x.Analysed = 1 THEN ROUND(i.Quantity * ISNULL(i.MaterialCost, 0), 4)
                                        WHEN x.Element = N'MATERIAL' THEN i.Amount ELSE 0 END), 0) AS decimal(19,4)) AS Material,
                   CAST(ISNULL(SUM(CASE WHEN x.Analysed = 1 THEN ROUND(i.Quantity * ISNULL(i.LaborCost, 0), 4)
                                        WHEN x.Element = N'LABOR' THEN i.Amount ELSE 0 END), 0) AS decimal(19,4)) AS Labor,
                   CAST(ISNULL(SUM(CASE WHEN x.Analysed = 1 THEN ROUND(i.Quantity * ISNULL(i.EquipmentCost, 0), 4)
                                        WHEN x.Element = N'EQUIPMENT' THEN i.Amount ELSE 0 END), 0) AS decimal(19,4)) AS Equipment
            FROM est.BoqItem i LEFT JOIN est.CostCode cc ON cc.Id = i.CostCodeId
            CROSS APPLY (SELECT CASE WHEN i.PriceSource = N'ANALYSIS'
                                      AND (i.MaterialCost IS NOT NULL OR i.LaborCost IS NOT NULL OR i.EquipmentCost IS NOT NULL) THEN 1 ELSE 0 END AS Analysed,
                                CASE WHEN i.ItemType IN (N'MATERIAL', N'LABOR', N'EQUIPMENT') THEN i.ItemType ELSE cc.CostElement END AS Element) x
            WHERE i.BoqId = @boqId AND i.ItemType <> N'SECTION'
            """, new { boqId })!;

    public Task SetEstimateCalcAsync(long estimateId, long templateId, string inputs, string hash) =>
        ExecAsync("UPDATE est.Estimate SET CalcTemplateId = @templateId, CalcInputs = @inputs, InputHash = @hash WHERE Id = @estimateId",
            new { estimateId, templateId, inputs, hash });

    public Task InsertCostLinesAsync(long tenantId, long estimateId, IReadOnlyList<CalcLineResult> lines) =>
        ExecAsync($"""
            INSERT est.EstimateCostLine (TenantId, EstimateId, SortOrder, LineCode, LineName, Formula, RatePct, Amount, IsVisible)
            SELECT @tenantId, @estimateId, j.SortOrder, j.LineCode, j.LineName, j.Formula, j.RatePct, ROUND(j.Amount, 4), j.IsVisible
            FROM {SqlCompat.OpenJson("@payload", "SortOrder int '$.SortOrder', LineCode nvarchar(20) '$.LineCode', LineName nvarchar(300) '$.LineName', Formula nvarchar(500) '$.Formula', RatePct decimal(9,4) '$.RatePct', Amount decimal(38,10) '$.Amount', IsVisible bit '$.IsVisible'")} j
            """, new { tenantId, estimateId, payload = SqlCompat.ToJson(lines) });

    public Task<EstimateCalcRow?> EstimateCalcAsync(long tenantId, long companyId, long estimateId) =>
        FirstAsync<EstimateCalcRow?>("""
            SELECT e.Id, e.EstimateNo, e.BoqId, e.DirectCost, e.OverheadPct, e.ProfitPct, e.VatPct, e.TotalAmount, e.CalcTemplateId, t.TemplateName,
                   CAST(COALESCE(t.IsCompat, 1) AS bit) AS IsCompat, e.CalcInputs
            FROM est.Estimate e LEFT JOIN est.CalcTemplate t ON t.Id = e.CalcTemplateId
            WHERE e.TenantId = @tenantId AND e.CompanyId = @companyId AND e.Id = @estimateId AND e.IsDeleted = 0
            """, new { tenantId, companyId, estimateId });

    public async Task<IReadOnlyList<CalcLineResult>> CostLinesAsync(long estimateId) =>
        (await QueryAsync<CalcLineResult>("""
            SELECT SortOrder, LineCode, LineName, Formula, RatePct, Amount, IsVisible FROM est.EstimateCostLine WHERE EstimateId = @estimateId ORDER BY SortOrder, Id
            """, new { estimateId })).ToList();

    public Task<long?> LatestEstimateIdAsync(long boqId) =>
        FirstAsync<long?>("SELECT TOP 1 Id FROM est.Estimate WHERE BoqId = @boqId AND IsDeleted = 0 ORDER BY Id DESC", new { boqId });
}
