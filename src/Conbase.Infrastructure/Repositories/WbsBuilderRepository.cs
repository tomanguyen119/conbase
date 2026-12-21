using Conbase.Application.Abstractions;
using Conbase.Application.Construction;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

public sealed class WbsBuilderRepository(IDbSession db) : RepositoryBase(db), IWbsBuilderRepository
{
    private const string NodeColumns = """
        Id, ParentId, WbsCode, WbsName, NodeType, Description, CAST(Level AS int) AS Level, SortOrder, PlannedStart, PlannedEnd, Weight, ProgressPercent, Status,
        IsMilestone
        """;

    public async Task<IReadOnlyList<WbsNode>> NodesAsync(long projectId) =>
        (await QueryAsync<WbsNode>($"SELECT {NodeColumns} FROM prj.WbsItem WHERE ProjectId = @projectId ORDER BY Level, SortOrder, WbsCode", new { projectId })).ToList();

    public Task SetCostBearingAsync(long projectId, long id, bool isCostBearing, long userId) =>
        ExecAsync("""
            UPDATE prj.WbsItem SET IsCostBearing = @isCostBearing, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE ProjectId = @projectId AND Id = @id
            """, new { projectId, id, isCostBearing, userId });

    public Task<bool?> CostBearingAsync(long projectId, long id) =>
        ScalarAsync<bool?>("SELECT IsCostBearing FROM prj.WbsItem WHERE ProjectId = @projectId AND Id = @id", new { projectId, id });

    public async Task<(string ProjectCode, string? CodePattern)> ProjectPatternAsync(long projectId) =>
        await FirstAsync<(string, string?)>("""
            SELECT p.ProjectCode, s.CodePattern FROM prj.Project p
            LEFT JOIN prj.WbsSetting s ON s.CompanyId = p.CompanyId AND s.TenantId = p.TenantId
            WHERE p.Id = @projectId
            """, new { projectId });

    public async Task<WbsSettingDto> SettingAsync(long tenantId, long companyId) =>
        await FirstAsync<WbsSettingDto?>($"""
            SELECT s.CodePattern, s.UpdatedAt, u.FullName AS UpdatedByName, {RowVersionB64("s.RowVersion")} AS RowVersion
            FROM prj.WbsSetting s LEFT JOIN core.AppUser u ON u.Id = s.UpdatedBy WHERE s.TenantId = @tenantId AND s.CompanyId = @companyId
            """, new { tenantId, companyId })
        ?? new WbsSettingDto(null, null, null, null);

    public async Task<bool> SaveSettingAsync(long tenantId, long companyId, string? pattern, byte[]? rowVersion, long userId)
    {
        if (rowVersion is null)
            return await ExecAsync("""
                INSERT prj.WbsSetting(CompanyId, TenantId, CodePattern, UpdatedBy)
                SELECT @companyId, @tenantId, @pattern, @userId
                WHERE NOT EXISTS (SELECT 1 FROM prj.WbsSetting WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @companyId)
                """, new { tenantId, companyId, pattern, userId }) == 1;
        return await ExecAsync("""
            UPDATE prj.WbsSetting SET CodePattern = @pattern, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE CompanyId = @companyId AND TenantId = @tenantId AND RowVersion = @rowVersion
            """, new { tenantId, companyId, pattern, userId, rowVersion }) == 1;
    }

    public Task SetStatusAsync(long projectId, IReadOnlyCollection<long> ids, string status, long userId) =>
        ExecAsync("""
            UPDATE prj.WbsItem SET Status = @status, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE ProjectId = @projectId AND Id IN @ids AND Status <> @status
            """, new { projectId, ids, status, userId });

    public Task MoveAsync(long id, long? parentId, int sortOrder, long userId) =>
        ExecAsync("UPDATE prj.WbsItem SET ParentId = @parentId, SortOrder = @sortOrder, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id",
            new { id, parentId, sortOrder, userId });

    public Task UpdateAttributesAsync(long id, WbsNode n, long userId) =>
        ExecAsync("""
            UPDATE prj.WbsItem SET WbsName = @WbsName, NodeType = @NodeType, Description = @Description, SortOrder = @SortOrder, PlannedStart = @PlannedStart,
                   PlannedEnd = @PlannedEnd, Weight = @Weight, IsMilestone = @IsMilestone, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id
            """, new { id, n.WbsName, n.NodeType, n.Description, n.SortOrder, n.PlannedStart, n.PlannedEnd, n.Weight, n.IsMilestone, userId });

    public async Task<(long ProjectId, long CompanyId, string Status)?> BoqAsync(long tenantId, long boqId)
    {
        var r = await FirstAsync<BoqRef?>("SELECT ProjectId, CompanyId, Status FROM est.Boq WHERE TenantId = @tenantId AND Id = @boqId AND IsDeleted = 0 AND ProjectId IS NOT NULL",
            new { tenantId, boqId });
        return r is null ? null : (r.ProjectId, r.CompanyId, r.Status);
    }

    private sealed record BoqRef(long ProjectId, long CompanyId, string Status);

    public async Task<IReadOnlyList<BoqLineForWbs>> BoqLinesAsync(long boqId) =>
        (await QueryAsync<BoqLineForWbs>("""
            SELECT Id, ParentItemId, ItemNo, ItemType, Description, SortOrder FROM est.BoqItem WHERE BoqId = @boqId ORDER BY SortOrder, ItemNo
            """, new { boqId })).ToList();

    // ---- templates
    private const string TemplateSelect = """
        SELECT t.Id, t.TemplateCode, t.TemplateName, t.Description, t.ItemCount, t.CreatedAt, u.FullName AS CreatedByName
        FROM prj.WbsTemplate t LEFT JOIN core.AppUser u ON u.Id = t.CreatedBy
        WHERE t.TenantId = @tenantId AND t.CompanyId = @companyId AND t.IsDeleted = 0
        """;

    public async Task<IReadOnlyList<WbsTemplateDto>> TemplatesAsync(long tenantId, long companyId) =>
        (await QueryAsync<WbsTemplateDto>(TemplateSelect + " ORDER BY t.TemplateCode", new { tenantId, companyId })).ToList();

    public Task<WbsTemplateDto?> TemplateAsync(long tenantId, long companyId, long id) =>
        FirstAsync<WbsTemplateDto?>(TemplateSelect + " AND t.Id = @id", new { tenantId, companyId, id });

    public async Task<IReadOnlyList<WbsTemplateItemDto>> TemplateItemsAsync(long templateId) =>
        (await QueryAsync<WbsTemplateItemDto>("""
            SELECT Id, ParentItemId, WbsCode, WbsName, NodeType, Description, CAST(Level AS int) AS Level, SortOrder, Weight, IsMilestone
            FROM prj.WbsTemplateItem WHERE TemplateId = @templateId ORDER BY Level, SortOrder, WbsCode
            """, new { templateId })).ToList();

    public async Task<bool> TemplateCodeTakenAsync(long companyId, string code) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM prj.WbsTemplate WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @companyId AND TemplateCode = @code AND IsDeleted = 0",
            new { companyId, code }) > 0;

    public Task<long> InsertTemplateAsync(long tenantId, long companyId, WbsTemplateInput i, int itemCount, long userId) =>
        ScalarAsync<long>("""
            INSERT prj.WbsTemplate(TenantId, CompanyId, TemplateCode, TemplateName, Description, ItemCount, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @companyId, @TemplateCode, @TemplateName, @Description, @itemCount, @userId)
            """, new { tenantId, companyId, i.TemplateCode, i.TemplateName, i.Description, itemCount, userId });

    public Task<long> InsertTemplateItemAsync(long templateId, long? parentItemId, WbsNode n) =>
        ScalarAsync<long>("""
            INSERT prj.WbsTemplateItem(TemplateId, ParentItemId, WbsCode, WbsName, NodeType, Description, Level, SortOrder, Weight, IsMilestone)
            OUTPUT inserted.Id VALUES (@templateId, @parentItemId, @WbsCode, @WbsName, @NodeType, @Description, @Level, @SortOrder, @Weight, @IsMilestone)
            """, new { templateId, parentItemId, n.WbsCode, n.WbsName, n.NodeType, n.Description, n.Level, n.SortOrder, n.Weight, n.IsMilestone });

    public Task DeleteTemplateAsync(long id, long userId) =>
        ExecAsync("UPDATE prj.WbsTemplate SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id AND IsDeleted = 0", new { id, userId });

    // ---- baselines
    /// <summary>D6-03: also read by ProjectLifecycleRepository (current baseline).</summary>
    internal const string BaselineSelect = """
        SELECT b.Id, b.BaselineNo, b.BaselineName, b.Note, b.ItemCount, b.ProgressPercent, b.CreatedAt, u.FullName AS CreatedByName,
               b.Status, b.IsCurrent, b.WorkflowInstanceId, b.SubmittedAt, b.ApprovedAt
        FROM prj.WbsBaseline b LEFT JOIN core.AppUser u ON u.Id = b.CreatedBy
        WHERE b.ProjectId = @projectId
        """;

    public async Task<IReadOnlyList<WbsBaselineDto>> BaselinesAsync(long projectId) =>
        (await QueryAsync<WbsBaselineDto>(BaselineSelect + " ORDER BY b.BaselineNo DESC", new { projectId })).ToList();

    public Task<WbsBaselineDto?> BaselineAsync(long projectId, long id) =>
        FirstAsync<WbsBaselineDto?>(BaselineSelect + " AND b.Id = @id", new { projectId, id });

    public async Task<IReadOnlyList<WbsNode>> BaselineNodesAsync(long baselineId) =>
        (await QueryAsync<WbsNode>("""
            SELECT WbsItemId AS Id, ParentWbsItemId AS ParentId, WbsCode, WbsName, NodeType, CAST(NULL AS nvarchar(1000)) AS Description, CAST(Level AS int) AS Level,
                   SortOrder, PlannedStart, PlannedEnd, Weight, ProgressPercent, Status, IsMilestone
            FROM prj.WbsBaselineItem WHERE BaselineId = @baselineId
            """, new { baselineId })).ToList();

    public Task<long> InsertBaselineAsync(long tenantId, long projectId, WbsBaselineInput i, decimal progress, long userId) =>
        ScalarAsync<long>("""
            DECLARE @no int = (SELECT ISNULL(MAX(BaselineNo), 0) + 1 FROM prj.WbsBaseline WITH (UPDLOCK, HOLDLOCK) WHERE ProjectId = @projectId);
            DECLARE @id TABLE (Id bigint);
            INSERT prj.WbsBaseline(TenantId, ProjectId, BaselineNo, BaselineName, Note, ItemCount, ProgressPercent, CreatedBy)
            OUTPUT inserted.Id INTO @id
            VALUES (@tenantId, @projectId, @no, @BaselineName, @Note, (SELECT COUNT(*) FROM prj.WbsItem WITH (FORCESEEK) WHERE ProjectId = @projectId), @progress, @userId);
            INSERT prj.WbsBaselineItem(BaselineId, WbsItemId, ParentWbsItemId, WbsCode, WbsName, NodeType, Level, SortOrder, PlannedStart, PlannedEnd, Weight,
                ProgressPercent, Status, IsMilestone)
            SELECT (SELECT Id FROM @id), w.Id, w.ParentId, w.WbsCode, w.WbsName, w.NodeType, w.Level, w.SortOrder, w.PlannedStart, w.PlannedEnd, w.Weight,
                   w.ProgressPercent, w.Status, w.IsMilestone
            FROM prj.WbsItem w WITH (FORCESEEK) WHERE w.ProjectId = @projectId; -- seek theo dự án: không chạm dòng WBS dự án khác đang bị khóa (chống deadlock, V099)
            -- V085: the same version freezes the project's tasks (Gantt baseline) – one version, WBS and tasks together
            INSERT prj.TaskBaselineItem(BaselineId, TaskId, TaskNo, Title, ParentTaskId, StartDate, DueDate, IsMilestone, ProgressPercent, StatusCode)
            SELECT (SELECT Id FROM @id), t.Id, t.TaskNo, t.Title, t.ParentTaskId, t.StartDate, t.DueDate, t.IsMilestone, t.ProgressPercent, t.StatusCode
            FROM prj.ProjectTask t WHERE t.ProjectId = @projectId AND t.IsDeleted = 0;
            SELECT Id FROM @id;
            """, new { tenantId, projectId, i.BaselineName, i.Note, progress, userId });
}
