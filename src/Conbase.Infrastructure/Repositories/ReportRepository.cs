using Conbase.Application.Analytics;
using Conbase.Application.Analytics.Semantic;
using Conbase.Application.Abstractions;
using Conbase.Infrastructure.Data;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Reports and dashboards are visible to their owner, to everyone in the tenant when IsShared, or to the users / roles they are shared with.</summary>
public sealed class ReportRepository(IDbSession db) : RepositoryBase(db), IReportRepository, IStudioReportRepository, IStudioDashboardRepository,
    Conbase.Application.Analytics.Semantic.IStudioAiRepository, Conbase.Application.Analytics.Semantic.IStudioTemplateRepository, Conbase.Application.Analytics.Semantic.IStudioInsightRepository
{
    private const string MyRoles = """
        (SELECT a.RoleId FROM core.RoleAssignment a WHERE a.TenantId = @tenantId AND a.IsDeleted = 0
           AND (a.UserId = @userId OR a.GroupId IN (SELECT gm.GroupId FROM core.UserGroupMember gm WHERE gm.UserId = @userId))
           AND (a.ValidFrom IS NULL OR a.ValidFrom <= CAST(SYSDATETIME() AS date)) AND (a.ValidTo IS NULL OR a.ValidTo >= CAST(SYSDATETIME() AS date)))
        """;

    private static string Visible(string alias, string column) => $"""
        ({alias}.OwnerUserId = @userId OR {alias}.IsShared = 1 OR EXISTS (SELECT 1 FROM rpt.Share s WHERE s.{column} = {alias}.Id
            AND (s.UserId = @userId OR s.RoleId IN {MyRoles})))
        """;

    private static string CanEdit(string alias, string column) => $"""
        CAST(CASE WHEN {alias}.OwnerUserId = @userId OR EXISTS (SELECT 1 FROM rpt.Share s WHERE s.{column} = {alias}.Id AND s.CanEdit = 1
            AND (s.UserId = @userId OR s.RoleId IN {MyRoles})) THEN 1 ELSE 0 END AS bit)
        """;

    private static byte[]? Rv(string? b64)
    {
        if (string.IsNullOrEmpty(b64)) return null;
        try { return Convert.FromBase64String(b64); }
        catch (FormatException) { throw ValidationException.For("rowVersion", "Phiên bản dữ liệu không hợp lệ."); }
    }

    // ------------------------------------------------------------ reports
    public async Task<PagedResult<ReportListItem>> ListReportsAsync(long tenantId, long userId, ListQuery q)
    {
        var where = $"r.TenantId = @tenantId AND r.IsDeleted = 0 AND r.ReportKind = N'SOURCE' AND {Visible("r", "ReportId")} AND (@search IS NULL OR r.ReportName LIKE @search OR r.Description LIKE @search)";
        var p = new { tenantId, userId, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM rpt.Report r WHERE {where}", p);
        var items = await QueryAsync<ReportListItem>($"""
            SELECT r.Id, r.ReportName, r.Description, d.SourceCode, d.DisplayName AS SourceName, r.OwnerUserId, u.FullName AS OwnerName, r.IsShared,
                   CAST(CASE WHEN r.OwnerUserId = @userId THEN 1 ELSE 0 END AS bit) AS IsOwner, {CanEdit("r", "ReportId")} AS CanEdit,
                   COALESCE(r.UpdatedAt, r.CreatedAt) AS UpdatedAt
            FROM rpt.Report r JOIN rpt.DataSource d ON d.Id = r.DataSourceId JOIN core.AppUser u ON u.Id = r.OwnerUserId
            WHERE {where} ORDER BY COALESCE(r.UpdatedAt, r.CreatedAt) DESC, r.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<ReportListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<ReportRow?> GetReportAsync(long tenantId, long userId, long id) => FirstAsync<ReportRow>($"""
        SELECT r.Id, r.ReportName, r.Description, r.DataSourceId, d.SourceCode, d.DisplayName AS SourceName, r.QueryJson, r.VisualJson, r.OwnerUserId,
               u.FullName AS OwnerName, r.IsShared, {CanEdit("r", "ReportId")} AS CanEdit, {RowVersionB64("r.RowVersion")} AS RowVersion,
               COALESCE(r.UpdatedAt, r.CreatedAt) AS UpdatedAt
        FROM rpt.Report r JOIN rpt.DataSource d ON d.Id = r.DataSourceId JOIN core.AppUser u ON u.Id = r.OwnerUserId
        WHERE r.Id = @id AND r.TenantId = @tenantId AND r.IsDeleted = 0 AND r.ReportKind = N'SOURCE' AND {Visible("r", "ReportId")}
        """, new { tenantId, userId, id });

    public Task<long> InsertReportAsync(long tenantId, long userId, ReportInput i, long sourceId, string queryJson, string? visualJson) => ScalarAsync<long>("""
        INSERT rpt.Report(TenantId, ReportName, Description, DataSourceId, QueryJson, VisualJson, OwnerUserId, IsShared, CreatedBy)
        OUTPUT inserted.Id VALUES (@tenantId, @ReportName, @Description, @sourceId, @queryJson, @visualJson, @userId, @IsShared, @userId)
        """, new { tenantId, userId, i.ReportName, i.Description, sourceId, queryJson, visualJson, i.IsShared });

    public async Task<bool> UpdateReportAsync(long id, long userId, ReportInput i, long sourceId, string queryJson, string? visualJson) =>
        await ExecAsync("""
            UPDATE rpt.Report SET ReportName = @ReportName, Description = @Description, DataSourceId = @sourceId, QueryJson = @queryJson, VisualJson = @visualJson,
                   IsShared = @IsShared, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND IsDeleted = 0 AND ReportKind = N'SOURCE' AND (@rv IS NULL OR RowVersion = @rv)
            """, new { id, userId, i.ReportName, i.Description, sourceId, queryJson, visualJson, i.IsShared, rv = Rv(i.RowVersion) }) == 1;

    public Task DeleteReportAsync(long id, long userId) => ExecAsync("""
        DELETE rpt.Share WHERE ReportId = @id;
        UPDATE rpt.Report SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id;
        """, new { id, userId });

    // ------------------------------------------------------------ studio reports (ReportKind = STUDIO; same visibility and sharing)
    public async Task<PagedResult<StudioReportListItem>> ListStudioReportsAsync(long tenantId, long userId, ListQuery q)
    {
        var where = $"r.TenantId = @tenantId AND r.IsDeleted = 0 AND r.ReportKind = N'STUDIO' AND {Visible("r", "ReportId")} AND (@search IS NULL OR r.ReportName LIKE @search OR r.Description LIKE @search)";
        var p = new { tenantId, userId, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM rpt.Report r WHERE {where}", p);
        var items = await QueryAsync<StudioReportListItem>($"""
            SELECT r.Id, r.ReportName, r.Description, r.CurrentVersion, r.OwnerUserId, u.FullName AS OwnerName, r.IsShared,
                   CAST(CASE WHEN r.OwnerUserId = @userId THEN 1 ELSE 0 END AS bit) AS IsOwner, {CanEdit("r", "ReportId")} AS CanEdit,
                   COALESCE(r.UpdatedAt, r.CreatedAt) AS UpdatedAt
            FROM rpt.Report r JOIN core.AppUser u ON u.Id = r.OwnerUserId
            WHERE {where} ORDER BY COALESCE(r.UpdatedAt, r.CreatedAt) DESC, r.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<StudioReportListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<StudioReportRow?> GetStudioReportAsync(long tenantId, long userId, long id) => FirstAsync<StudioReportRow>($"""
        SELECT r.Id, r.ReportName, r.Description, r.DefinitionJson, r.CurrentVersion, r.OwnerUserId, u.FullName AS OwnerName, r.IsShared,
               {CanEdit("r", "ReportId")} AS CanEdit, {RowVersionB64("r.RowVersion")} AS RowVersion, COALESCE(r.UpdatedAt, r.CreatedAt) AS UpdatedAt
        FROM rpt.Report r JOIN core.AppUser u ON u.Id = r.OwnerUserId
        WHERE r.Id = @id AND r.TenantId = @tenantId AND r.IsDeleted = 0 AND r.ReportKind = N'STUDIO' AND {Visible("r", "ReportId")}
        """, new { tenantId, userId, id });

    public Task<long> InsertStudioReportAsync(long tenantId, long userId, string name, string? description, string definitionJson, bool isShared) =>
        ScalarAsync<long>("""
            INSERT rpt.Report(TenantId, ReportName, Description, ReportKind, DefinitionJson, CurrentVersion, OwnerUserId, IsShared, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @name, @description, N'STUDIO', @definitionJson, 1, @userId, @isShared, @userId)
            """, new { tenantId, userId, name, description, definitionJson, isShared });

    public Task<int?> UpdateStudioReportAsync(long id, long userId, string name, string? description, string definitionJson, bool isShared, string rowVersion) =>
        FirstAsync<int?>("""
            UPDATE rpt.Report SET ReportName = @name, Description = @description, DefinitionJson = @definitionJson, IsShared = @isShared,
                   CurrentVersion = CurrentVersion + 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            OUTPUT inserted.CurrentVersion
            WHERE Id = @id AND IsDeleted = 0 AND ReportKind = N'STUDIO' AND RowVersion = @rv
            """, new { id, userId, name, description, definitionJson, isShared, rv = Rv(rowVersion) });

    public Task InsertReportVersionAsync(long tenantId, long reportId, int version, string name, string definitionJson, string? note, long userId) => ExecAsync("""
        INSERT rpt.ReportVersion(TenantId, ReportId, Version, ReportName, DefinitionJson, ChangeNote, CreatedBy)
        VALUES (@tenantId, @reportId, @version, @name, @definitionJson, @note, @userId)
        """, new { tenantId, reportId, version, name, definitionJson, note, userId });

    public async Task<IReadOnlyList<ReportVersionRow>> ReportVersionsAsync(long reportId) => (await QueryAsync<ReportVersionRow>("""
        SELECT v.Version, v.ReportName, v.ChangeNote, v.CreatedAt, u.FullName AS CreatedByName
        FROM rpt.ReportVersion v LEFT JOIN core.AppUser u ON u.Id = v.CreatedBy
        WHERE v.ReportId = @reportId ORDER BY v.Version DESC
        """, new { reportId })).ToList();

    public async Task<(string ReportName, string DefinitionJson)?> ReportVersionAsync(long reportId, int version)
    {
        var row = await FirstAsync<VersionSnapshot>("SELECT ReportName, DefinitionJson FROM rpt.ReportVersion WHERE ReportId = @reportId AND Version = @version",
            new { reportId, version });
        return row is null ? null : (row.ReportName, row.DefinitionJson);
    }

    private sealed record VersionSnapshot(string ReportName, string DefinitionJson);

    // ------------------------------------------------------------ studio dashboards
    private const string ForMyRoles = $"""
        CAST(CASE WHEN EXISTS (SELECT 1 FROM rpt.DashboardRole dr WHERE dr.DashboardId = b.Id AND dr.RoleId IN {MyRoles}) THEN 1 ELSE 0 END AS bit)
        """;

    public async Task<PagedResult<StudioDashboardListItem>> ListStudioDashboardsAsync(long tenantId, long userId, ListQuery q, bool forMyRolesOnly)
    {
        var where = $"b.TenantId = @tenantId AND b.IsDeleted = 0 AND b.DashboardKind = N'STUDIO' AND {Visible("b", "DashboardId")} " +
                    "AND (@search IS NULL OR b.DashboardName LIKE @search OR b.Description LIKE @search)" +
                    (forMyRolesOnly ? $" AND EXISTS (SELECT 1 FROM rpt.DashboardRole dr WHERE dr.DashboardId = b.Id AND dr.RoleId IN {MyRoles})" : "");
        var p = new { tenantId, userId, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM rpt.Dashboard b WHERE {where}", p);
        var items = await QueryAsync<StudioDashboardListItem>($"""
            SELECT b.Id, b.DashboardName, b.Description, b.CurrentVersion, b.OwnerUserId, u.FullName AS OwnerName, b.IsShared,
                   CAST(CASE WHEN b.OwnerUserId = @userId THEN 1 ELSE 0 END AS bit) AS IsOwner, {CanEdit("b", "DashboardId")} AS CanEdit,
                   {ForMyRoles} AS ForMyRoles, COALESCE(b.UpdatedAt, b.CreatedAt) AS UpdatedAt
            FROM rpt.Dashboard b JOIN core.AppUser u ON u.Id = b.OwnerUserId
            WHERE {where} ORDER BY COALESCE(b.UpdatedAt, b.CreatedAt) DESC, b.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<StudioDashboardListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<StudioDashboardRow?> GetStudioDashboardAsync(long tenantId, long userId, long id) => FirstAsync<StudioDashboardRow>($"""
        SELECT b.Id, b.DashboardName, b.Description, b.DefinitionJson, b.CurrentVersion, b.OwnerUserId, u.FullName AS OwnerName, b.IsShared,
               {CanEdit("b", "DashboardId")} AS CanEdit, {RowVersionB64("b.RowVersion")} AS RowVersion, COALESCE(b.UpdatedAt, b.CreatedAt) AS UpdatedAt
        FROM rpt.Dashboard b JOIN core.AppUser u ON u.Id = b.OwnerUserId
        WHERE b.Id = @id AND b.TenantId = @tenantId AND b.IsDeleted = 0 AND b.DashboardKind = N'STUDIO' AND {Visible("b", "DashboardId")}
        """, new { tenantId, userId, id });

    public Task<long> InsertStudioDashboardAsync(long tenantId, long userId, string name, string? description, string definitionJson, bool isShared) =>
        ScalarAsync<long>("""
            INSERT rpt.Dashboard(TenantId, DashboardName, Description, DashboardKind, DefinitionJson, CurrentVersion, OwnerUserId, IsShared, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @name, @description, N'STUDIO', @definitionJson, 1, @userId, @isShared, @userId)
            """, new { tenantId, userId, name, description, definitionJson, isShared });

    public Task<int?> UpdateStudioDashboardAsync(long id, long userId, string name, string? description, string definitionJson, bool isShared, string rowVersion) =>
        FirstAsync<int?>("""
            UPDATE rpt.Dashboard SET DashboardName = @name, Description = @description, DefinitionJson = @definitionJson, IsShared = @isShared,
                   CurrentVersion = CurrentVersion + 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            OUTPUT inserted.CurrentVersion
            WHERE Id = @id AND IsDeleted = 0 AND DashboardKind = N'STUDIO' AND RowVersion = @rv
            """, new { id, userId, name, description, definitionJson, isShared, rv = Rv(rowVersion) });

    public Task InsertDashboardVersionAsync(long tenantId, long dashboardId, int version, string name, string definitionJson, string? note, long userId) =>
        ExecAsync("""
            INSERT rpt.DashboardVersion(TenantId, DashboardId, Version, DashboardName, DefinitionJson, ChangeNote, CreatedBy)
            VALUES (@tenantId, @dashboardId, @version, @name, @definitionJson, @note, @userId)
            """, new { tenantId, dashboardId, version, name, definitionJson, note, userId });

    public async Task<IReadOnlyList<DashboardVersionRow>> DashboardVersionsAsync(long dashboardId) => (await QueryAsync<DashboardVersionRow>("""
        SELECT v.Version, v.DashboardName, v.ChangeNote, v.CreatedAt, u.FullName AS CreatedByName
        FROM rpt.DashboardVersion v LEFT JOIN core.AppUser u ON u.Id = v.CreatedBy
        WHERE v.DashboardId = @dashboardId ORDER BY v.Version DESC
        """, new { dashboardId })).ToList();

    public async Task<(string DashboardName, string DefinitionJson)?> DashboardVersionAsync(long dashboardId, int version)
    {
        var row = await FirstAsync<BoardSnapshot>("SELECT DashboardName, DefinitionJson FROM rpt.DashboardVersion WHERE DashboardId = @dashboardId AND Version = @version",
            new { dashboardId, version });
        return row is null ? null : (row.DashboardName, row.DefinitionJson);
    }

    private sealed record BoardSnapshot(string DashboardName, string DefinitionJson);

    public Task DeleteStudioDashboardAsync(long id, long userId) => ExecAsync("""
        DELETE rpt.Share WHERE DashboardId = @id;
        DELETE rpt.DashboardRole WHERE DashboardId = @id;
        UPDATE rpt.Dashboard SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id AND DashboardKind = N'STUDIO';
        """, new { id, userId });

    public async Task<IReadOnlyList<DashboardRoleDto>> DashboardRolesAsync(long dashboardId) => (await QueryAsync<DashboardRoleDto>("""
        SELECT dr.RoleId, r.RoleName FROM rpt.DashboardRole dr JOIN core.Role r ON r.Id = dr.RoleId WHERE dr.DashboardId = @dashboardId ORDER BY r.RoleName
        """, new { dashboardId })).ToList();

    public async Task ReplaceDashboardRolesAsync(long tenantId, long userId, long dashboardId, IReadOnlyList<long> roleIds)
    {
        await ExecAsync("DELETE rpt.DashboardRole WHERE DashboardId = @dashboardId", new { dashboardId });
        foreach (var roleId in roleIds)
            await ExecAsync("INSERT rpt.DashboardRole(TenantId, DashboardId, RoleId, CreatedBy) VALUES (@tenantId, @dashboardId, @roleId, @userId)",
                new { tenantId, dashboardId, roleId, userId });
    }

    public async Task<bool> RoleHasAnyPermissionAsync(long tenantId, long roleId, IReadOnlyList<string> permissionCodes) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM core.RolePermission rp JOIN core.Permission p ON p.Id = rp.PermissionId
            WHERE rp.TenantId = @tenantId AND rp.RoleId = @roleId AND p.PermissionCode IN @permissionCodes
            """, new { tenantId, roleId, permissionCodes }) > 0;

    // ------------------------------------------------------------ dashboards
    public async Task<PagedResult<DashboardListItem>> ListBoardsAsync(long tenantId, long userId, ListQuery q)
    {
        var where = $"b.TenantId = @tenantId AND b.IsDeleted = 0 AND b.DashboardKind = N'SOURCE' AND {Visible("b", "DashboardId")} AND (@search IS NULL OR b.DashboardName LIKE @search OR b.Description LIKE @search)";
        var p = new { tenantId, userId, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM rpt.Dashboard b WHERE {where}", p);
        var items = await QueryAsync<DashboardListItem>($"""
            SELECT b.Id, b.DashboardName, b.Description, b.OwnerUserId, u.FullName AS OwnerName, b.IsShared,
                   CAST(CASE WHEN b.OwnerUserId = @userId THEN 1 ELSE 0 END AS bit) AS IsOwner, {CanEdit("b", "DashboardId")} AS CanEdit,
                   (SELECT COUNT(*) FROM rpt.Widget w WHERE w.DashboardId = b.Id) AS WidgetCount, COALESCE(b.UpdatedAt, b.CreatedAt) AS UpdatedAt
            FROM rpt.Dashboard b JOIN core.AppUser u ON u.Id = b.OwnerUserId
            WHERE {where} ORDER BY COALESCE(b.UpdatedAt, b.CreatedAt) DESC, b.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<DashboardListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<BoardRow?> GetBoardAsync(long tenantId, long userId, long id) => FirstAsync<BoardRow>($"""
        SELECT b.Id, b.DashboardName, b.Description, b.OwnerUserId, u.FullName AS OwnerName, b.IsShared, {CanEdit("b", "DashboardId")} AS CanEdit,
               {RowVersionB64("b.RowVersion")} AS RowVersion
        FROM rpt.Dashboard b JOIN core.AppUser u ON u.Id = b.OwnerUserId
        WHERE b.Id = @id AND b.TenantId = @tenantId AND b.IsDeleted = 0 AND b.DashboardKind = N'SOURCE' AND {Visible("b", "DashboardId")}
        """, new { tenantId, userId, id });

    public async Task<IReadOnlyList<WidgetRow>> WidgetsAsync(long dashboardId) => (await QueryAsync<WidgetRow>("""
        SELECT w.Id, w.DashboardId, w.Title, w.WidgetType, w.DataSourceId, d.SourceCode, d.DisplayName AS SourceName, w.QueryJson, w.VisualJson,
               w.PosX, w.PosY, w.Width, w.Height
        FROM rpt.Widget w JOIN rpt.DataSource d ON d.Id = w.DataSourceId
        WHERE w.DashboardId = @dashboardId ORDER BY w.PosY, w.PosX, w.Id
        """, new { dashboardId })).ToList();

    public Task<long> InsertBoardAsync(long tenantId, long userId, DashboardInput i) => ScalarAsync<long>("""
        INSERT rpt.Dashboard(TenantId, DashboardName, Description, OwnerUserId, IsShared, CreatedBy)
        OUTPUT inserted.Id VALUES (@tenantId, @DashboardName, @Description, @userId, @IsShared, @userId)
        """, new { tenantId, userId, i.DashboardName, i.Description, i.IsShared });

    public async Task<bool> UpdateBoardAsync(long id, long userId, DashboardInput i) => await ExecAsync("""
        UPDATE rpt.Dashboard SET DashboardName = @DashboardName, Description = @Description, IsShared = @IsShared, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND IsDeleted = 0 AND (@rv IS NULL OR RowVersion = @rv)
        """, new { id, userId, i.DashboardName, i.Description, i.IsShared, rv = Rv(i.RowVersion) }) == 1;

    public Task DeleteBoardAsync(long id, long userId) => ExecAsync("""
        DELETE rpt.Share WHERE DashboardId = @id;
        DELETE rpt.Widget WHERE DashboardId = @id;
        UPDATE rpt.Dashboard SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id;
        """, new { id, userId });

    public Task<long> InsertWidgetAsync(long tenantId, long dashboardId, long userId, WidgetInput i, long sourceId, string queryJson, string? visualJson, int posX, int posY) =>
        ScalarAsync<long>("""
            INSERT rpt.Widget(TenantId, DashboardId, Title, WidgetType, DataSourceId, QueryJson, VisualJson, PosX, PosY, Width, Height, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @dashboardId, @Title, @WidgetType, @sourceId, @queryJson, @visualJson, @posX, @posY, @Width, @Height, @userId)
            """, new { tenantId, dashboardId, userId, i.Title, i.WidgetType, sourceId, queryJson, visualJson, posX, posY, i.Width, i.Height });

    public Task UpdateWidgetAsync(long widgetId, long userId, WidgetInput i, long sourceId, string queryJson, string? visualJson) => ExecAsync("""
        UPDATE rpt.Widget SET Title = @Title, WidgetType = @WidgetType, DataSourceId = @sourceId, QueryJson = @queryJson, VisualJson = @visualJson,
               Width = @Width, Height = @Height, PosX = COALESCE(@PosX, PosX), PosY = COALESCE(@PosY, PosY), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @widgetId
        """, new { widgetId, userId, i.Title, i.WidgetType, sourceId, queryJson, visualJson, i.Width, i.Height, i.PosX, i.PosY });

    public Task DeleteWidgetAsync(long widgetId) => ExecAsync("DELETE rpt.Widget WHERE Id = @widgetId", new { widgetId });

    public async Task SetLayoutAsync(long dashboardId, long userId, IReadOnlyList<WidgetPosition> positions)
    {
        foreach (var p in positions)
            await ExecAsync("""
                UPDATE rpt.Widget SET PosX = @PosX, PosY = @PosY, Width = @Width, Height = @Height, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
                WHERE Id = @WidgetId AND DashboardId = @dashboardId
                """, new { p.PosX, p.PosY, p.Width, p.Height, p.WidgetId, dashboardId, userId });
    }

    public Task TouchBoardAsync(long dashboardId, long userId) =>
        ExecAsync("UPDATE rpt.Dashboard SET UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @dashboardId", new { dashboardId, userId });

    // ------------------------------------------------------------ sharing
    public async Task<IReadOnlyList<ShareDto>> SharesAsync(long? reportId, long? dashboardId) => (await QueryAsync<ShareDto>("""
        SELECT s.Id, s.UserId, u.FullName AS UserName, s.RoleId, r.RoleName, s.CanEdit
        FROM rpt.Share s LEFT JOIN core.AppUser u ON u.Id = s.UserId LEFT JOIN core.Role r ON r.Id = s.RoleId
        WHERE (@reportId IS NOT NULL AND s.ReportId = @reportId) OR (@dashboardId IS NOT NULL AND s.DashboardId = @dashboardId)
        ORDER BY s.Id
        """, new { reportId, dashboardId })).ToList();

    public async Task ReplaceSharesAsync(long tenantId, long userId, long? reportId, long? dashboardId, IReadOnlyList<ShareInput> shares)
    {
        await ExecAsync("DELETE rpt.Share WHERE (@reportId IS NOT NULL AND ReportId = @reportId) OR (@dashboardId IS NOT NULL AND DashboardId = @dashboardId)",
            new { reportId, dashboardId });
        foreach (var s in shares)
            await ExecAsync("""
                INSERT rpt.Share(TenantId, DashboardId, ReportId, UserId, RoleId, CanEdit, CreatedBy)
                VALUES (@tenantId, @dashboardId, @reportId, @shareUserId, @shareRoleId, @canEdit, @actorId)
                """, new { tenantId, dashboardId, reportId, shareUserId = s.UserId, shareRoleId = s.RoleId, canEdit = s.CanEdit, actorId = userId });
    }

    public async Task<bool> UsersAndRolesExistAsync(long tenantId, IReadOnlyCollection<long> userIds, IReadOnlyCollection<long> roleIds)
    {
        var users = userIds.Count == 0 ? 0 : await ScalarAsync<int>(
            "SELECT COUNT(*) FROM core.AppUser WHERE TenantId = @tenantId AND Id IN @userIds AND IsDeleted = 0 AND UserType = N'INTERNAL'", new { tenantId, userIds });
        var roles = roleIds.Count == 0 ? 0 : await ScalarAsync<int>(
            "SELECT COUNT(*) FROM core.Role WHERE TenantId = @tenantId AND Id IN @roleIds AND IsDeleted = 0", new { tenantId, roleIds });
        return users == userIds.Count && roles == roleIds.Count;
    }

    public async Task<ShareTargets> ShareTargetsAsync(long tenantId, string? search)
    {
        var p = new { tenantId, search = Like(search) };
        var users = await QueryAsync<ShareTarget>("""
            SELECT TOP 30 Id, FullName AS Name, UserName AS Sub FROM core.AppUser
            WHERE TenantId = @tenantId AND IsDeleted = 0 AND Status = N'ACTIVE' AND UserType = N'INTERNAL'
              AND (@search IS NULL OR FullName LIKE @search OR UserName LIKE @search) ORDER BY FullName
            """, p);
        var roles = await QueryAsync<ShareTarget>("""
            SELECT TOP 30 Id, RoleName AS Name, RoleCode AS Sub FROM core.Role
            WHERE TenantId = @tenantId AND IsDeleted = 0 AND (@search IS NULL OR RoleName LIKE @search OR RoleCode LIKE @search) ORDER BY RoleName
            """, p);
        return new ShareTargets(users.ToList(), roles.ToList());
    }

    // ------------------------------------------------------------------ AI generator history (rpt.AiGeneration)
    public Task<long> InsertAiGenerationAsync(Conbase.Application.Analytics.Semantic.AiGenerationInsert g) => ScalarAsync<long>("""
        INSERT rpt.AiGeneration (TenantId, UserId, TargetKind, Mode, Prompt, BaseDefinitionJson, ResultDefinitionJson, Status, Message, WarningsJson, Model,
            Attempts, TokensIn, TokensOut, DurationMs)
        OUTPUT inserted.Id
        VALUES (@TenantId, @UserId, @TargetKind, @Mode, @Prompt, @BaseDefinitionJson, @ResultDefinitionJson, @Status, @Message, @WarningsJson, @Model,
            @Attempts, @TokensIn, @TokensOut, @DurationMs)
        """, g);

    public async Task<IReadOnlyList<Conbase.Application.Analytics.Semantic.AiGenerationRow>> AiGenerationsAsync(long tenantId, long userId, int take) =>
        (await QueryAsync<Conbase.Application.Analytics.Semantic.AiGenerationRow>("""
        SELECT TOP (@take) Id, TargetKind, Mode, Prompt, Status, Message, Model, Attempts, TokensIn, TokensOut, DurationMs, CreatedAt
        FROM rpt.AiGeneration WHERE TenantId = @tenantId AND UserId = @userId ORDER BY CreatedAt DESC, Id DESC
        """, new { tenantId, userId, take })).ToList();

    // ------------------------------------------------------------------ insight runs (history of the user's own analyses)
    public Task<long> InsertInsightRunAsync(Conbase.Application.Analytics.Semantic.InsightRunInsert r) => ScalarAsync<long>("""
        INSERT rpt.InsightRun (TenantId, CompanyId, UserId, Kind, MeasureCode, DimensionCode, RequestJson, Status, FindingCount, AnomalyCount,
            RecommendationCount, Summary, NarrativeStatus, Narrative, Model, TokensIn, TokensOut, DurationMs)
        OUTPUT inserted.Id
        VALUES (@TenantId, @CompanyId, @UserId, @Kind, @MeasureCode, @DimensionCode, @RequestJson, @Status, @FindingCount, @AnomalyCount,
            @RecommendationCount, @Summary, @NarrativeStatus, @Narrative, @Model, @TokensIn, @TokensOut, @DurationMs)
        """, r);

    public async Task<IReadOnlyList<Conbase.Application.Analytics.Semantic.InsightRunRow>> InsightRunsAsync(long tenantId, long userId, int take) =>
        (await QueryAsync<Conbase.Application.Analytics.Semantic.InsightRunRow>("""
        SELECT TOP (@take) Id, Kind, MeasureCode, DimensionCode, RequestJson, Status, FindingCount, AnomalyCount, RecommendationCount, Summary,
            NarrativeStatus, Model, DurationMs, CreatedAt
        FROM rpt.InsightRun WHERE TenantId = @tenantId AND UserId = @userId ORDER BY CreatedAt DESC, Id DESC
        """, new { tenantId, userId, take })).ToList();

    // ------------------------------------------------------------------ report templates (private to the uploader)
    public Task<long> InsertTemplateAsync(ReportTemplateInsert t) => ScalarAsync<long>("""
        INSERT rpt.ReportTemplate (TenantId, CreatedBy, SourceKind, FileName, ContentType, StorageKey, FileSize, Sha256, LayoutJson, MappingJson, Status,
            Message, Model, TokensIn, TokensOut)
        OUTPUT inserted.Id
        VALUES (@TenantId, @UserId, @SourceKind, @FileName, @ContentType, @StorageKey, @FileSize, @Sha256, @LayoutJson, @MappingJson, @Status,
            @Message, @Model, @TokensIn, @TokensOut)
        """, t);

    public Task<ReportTemplateRow?> GetTemplateAsync(long tenantId, long userId, long id) => FirstAsync<ReportTemplateRow>("""
        SELECT Id, CreatedBy AS UserId, SourceKind, FileName, ContentType, StorageKey, FileSize, Sha256, LayoutJson, MappingJson, Status, Message, Model,
               TokensIn, TokensOut, CreatedAt
        FROM rpt.ReportTemplate WHERE Id = @id AND TenantId = @tenantId AND CreatedBy = @userId AND IsDeleted = 0
        """, new { tenantId, userId, id });

    public Task<ReportTemplateRow?> GetTemplateByIdAsync(long tenantId, long id) => FirstAsync<ReportTemplateRow>("""
        SELECT Id, CreatedBy AS UserId, SourceKind, FileName, ContentType, StorageKey, FileSize, Sha256, LayoutJson, MappingJson, Status, Message, Model,
               TokensIn, TokensOut, CreatedAt
        FROM rpt.ReportTemplate WHERE Id = @id AND TenantId = @tenantId AND IsDeleted = 0
        """, new { tenantId, id });

    public Task UpdateTemplateMappingAsync(long id, string mappingJson) => ExecAsync(
        "UPDATE rpt.ReportTemplate SET MappingJson = @mappingJson, UpdatedAt = SYSUTCDATETIME() WHERE Id = @id AND IsDeleted = 0", new { id, mappingJson });

    public async Task<IReadOnlyList<TemplateListItem>> ListTemplatesAsync(long tenantId, long userId, int take) =>
        SqlCompat.Legacy ? await ListTemplatesLegacyAsync(tenantId, userId, take) :
        (await QueryAsync<TemplateListItem>("""
        SELECT TOP (@take) Id, FileName, SourceKind, Status,
               (SELECT COUNT(*) FROM OPENJSON(LayoutJson, '$.blocks')) AS BlockCount, CreatedAt
        FROM rpt.ReportTemplate WHERE TenantId = @tenantId AND CreatedBy = @userId AND IsDeleted = 0 ORDER BY CreatedAt DESC, Id DESC
        """, new { tenantId, userId, take })).ToList();

    /// <summary>SQL Server 2014 (no OPENJSON): the number of layout blocks is counted in C#.</summary>
    private async Task<IReadOnlyList<TemplateListItem>> ListTemplatesLegacyAsync(long tenantId, long userId, int take) =>
        (await QueryAsync<(long Id, string FileName, string SourceKind, string Status, string? LayoutJson, DateTime CreatedAt)>("""
        SELECT TOP (@take) Id, FileName, SourceKind, Status, LayoutJson, CreatedAt
        FROM rpt.ReportTemplate WHERE TenantId = @tenantId AND CreatedBy = @userId AND IsDeleted = 0 ORDER BY CreatedAt DESC, Id DESC
        """, new { tenantId, userId, take }))
        .Select(r => new TemplateListItem(r.Id, r.FileName, r.SourceKind, r.Status, CountBlocks(r.LayoutJson), r.CreatedAt)).ToList();

    private static int CountBlocks(string? layoutJson)
    {
        if (string.IsNullOrWhiteSpace(layoutJson)) return 0;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(layoutJson);
            return doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object && doc.RootElement.TryGetProperty("blocks", out var b)
                ? b.ValueKind switch
                {
                    System.Text.Json.JsonValueKind.Array => b.GetArrayLength(),
                    System.Text.Json.JsonValueKind.Object => b.EnumerateObject().Count(),
                    _ => 0,
                }
                : 0;
        }
        catch (System.Text.Json.JsonException) { return 0; }
    }

    public Task DeleteTemplateAsync(long id, long userId) => ExecAsync(
        "UPDATE rpt.ReportTemplate SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME() WHERE Id = @id AND CreatedBy = @userId", new { id, userId });
}
