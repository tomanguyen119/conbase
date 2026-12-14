using System.Text.Json;
using Conbase.Application.Abstractions;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Analytics;

public static class WidgetTypes
{
    // the other catalogue types (PIVOT, GAUGE, FUNNEL, TIMELINE) are refused until the web renders them – no placeholder widgets
    public static readonly string[] Supported = ["KPI", "BAR", "LINE", "AREA", "PIE", "DONUT", "TABLE", "PROGRESS"];
}

/// <summary>How a report is drawn: TABLE or a chart over the result (label = first non-aggregated column, values = aggregated columns).</summary>
public sealed record ReportVisual(string Type, int? LabelColumn = null, IReadOnlyList<int>? ValueColumns = null, decimal? Target = null);

public sealed record ShareDto(long Id, long? UserId, string? UserName, long? RoleId, string? RoleName, bool CanEdit);
public sealed record ShareInput(long? UserId, long? RoleId, bool CanEdit);

public sealed record ReportListItem(long Id, string ReportName, string? Description, string SourceCode, string SourceName, long OwnerUserId, string OwnerName,
    bool IsShared, bool IsOwner, bool CanEdit, DateTime UpdatedAt);
public sealed record ReportDetail(long Id, string ReportName, string? Description, string SourceCode, string SourceName, QuerySpec Query, ReportVisual? Visual,
    long OwnerUserId, string OwnerName, bool IsShared, bool IsOwner, bool CanEdit, bool Accessible, IReadOnlyList<ShareDto> Shares, string RowVersion, DateTime UpdatedAt);
public sealed record ReportInput(string ReportName, string? Description, string SourceCode, QuerySpec Query, ReportVisual? Visual, bool IsShared, string? RowVersion = null);

public sealed record DashboardListItem(long Id, string DashboardName, string? Description, long OwnerUserId, string OwnerName, bool IsShared, bool IsOwner,
    bool CanEdit, int WidgetCount, DateTime UpdatedAt);
public sealed record WidgetDto(long Id, string Title, string WidgetType, string SourceCode, string SourceName, QuerySpec Query, ReportVisual? Visual,
    int PosX, int PosY, int Width, int Height, bool Accessible);
public sealed record BoardDetail(long Id, string DashboardName, string? Description, long OwnerUserId, string OwnerName, bool IsShared, bool IsOwner,
    bool CanEdit, IReadOnlyList<WidgetDto> Widgets, IReadOnlyList<ShareDto> Shares, string RowVersion);
public sealed record DashboardInput(string DashboardName, string? Description, bool IsShared, string? RowVersion = null);
public sealed record WidgetInput(string Title, string WidgetType, string SourceCode, QuerySpec Query, ReportVisual? Visual, int Width = 4, int Height = 3,
    int? PosX = null, int? PosY = null);
public sealed record WidgetPosition(long WidgetId, int PosX, int PosY, int Width, int Height);
/// <summary>A widget the viewer may not see (missing source permission) is returned as Denied instead of failing the whole dashboard.</summary>
public sealed record WidgetData(bool Denied, string? Message, QueryResult? Result);

// rows read by the repository (QueryJson kept as text and parsed here)
public sealed record ReportRow(long Id, string ReportName, string? Description, long DataSourceId, string SourceCode, string SourceName, string QueryJson,
    string? VisualJson, long OwnerUserId, string OwnerName, bool IsShared, bool CanEdit, string RowVersion, DateTime UpdatedAt);
public sealed record BoardRow(long Id, string DashboardName, string? Description, long OwnerUserId, string OwnerName, bool IsShared, bool CanEdit, string RowVersion);
public sealed record WidgetRow(long Id, long DashboardId, string Title, string WidgetType, long DataSourceId, string SourceCode, string SourceName, string QueryJson,
    string? VisualJson, int PosX, int PosY, int Width, int Height);

public interface IReportRepository
{
    Task<PagedResult<ReportListItem>> ListReportsAsync(long tenantId, long userId, ListQuery q);
    Task<ReportRow?> GetReportAsync(long tenantId, long userId, long id);
    Task<long> InsertReportAsync(long tenantId, long userId, ReportInput i, long sourceId, string queryJson, string? visualJson);
    Task<bool> UpdateReportAsync(long id, long userId, ReportInput i, long sourceId, string queryJson, string? visualJson);
    Task DeleteReportAsync(long id, long userId);

    Task<PagedResult<DashboardListItem>> ListBoardsAsync(long tenantId, long userId, ListQuery q);
    Task<BoardRow?> GetBoardAsync(long tenantId, long userId, long id);
    Task<IReadOnlyList<WidgetRow>> WidgetsAsync(long dashboardId);
    Task<long> InsertBoardAsync(long tenantId, long userId, DashboardInput i);
    Task<bool> UpdateBoardAsync(long id, long userId, DashboardInput i);
    Task DeleteBoardAsync(long id, long userId);
    Task<long> InsertWidgetAsync(long tenantId, long dashboardId, long userId, WidgetInput i, long sourceId, string queryJson, string? visualJson, int posX, int posY);
    Task UpdateWidgetAsync(long widgetId, long userId, WidgetInput i, long sourceId, string queryJson, string? visualJson);
    Task DeleteWidgetAsync(long widgetId);
    Task SetLayoutAsync(long dashboardId, long userId, IReadOnlyList<WidgetPosition> positions);
    Task TouchBoardAsync(long dashboardId, long userId);

    Task<IReadOnlyList<ShareDto>> SharesAsync(long? reportId, long? dashboardId);
    Task ReplaceSharesAsync(long tenantId, long userId, long? reportId, long? dashboardId, IReadOnlyList<ShareInput> shares);
    Task<bool> UsersAndRolesExistAsync(long tenantId, IReadOnlyCollection<long> userIds, IReadOnlyCollection<long> roleIds);
    Task<ShareTargets> ShareTargetsAsync(long tenantId, string? search);
}

public sealed record ShareTarget(long Id, string Name, string? Sub);
public sealed record ShareTargets(IReadOnlyList<ShareTarget> Users, IReadOnlyList<ShareTarget> Roles);

/// <summary>Catalogue + ad-hoc queries for the report designer. Execution always goes through the whitelist validator and the scoped engine.</summary>
public sealed class AnalyticsService(IReportEngine engine, IAuthorizationService authz, ICurrentUser me, IReportRepository repo,
    Semantic.ISemanticModelRepository model)
{
    /// <summary>Internal users and roles a report / dashboard can be shared with (names only).</summary>
    public async Task<ShareTargets> ShareTargetsAsync(string? search)
    {
        var perms = await authz.GetPermissionsAsync();
        if (!perms.Contains(Permissions.Report.Manage) && !perms.Contains(Permissions.Report.DashboardManage)) throw new ForbiddenException();
        return await repo.ShareTargetsAsync(me.TenantId, search);
    }

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<DataSourceDto>> SourcesAsync()
    {
        var perms = await authz.GetPermissionsAsync();
        if (!perms.Contains(Permissions.Report.View) && !perms.Contains(Permissions.Report.Manage) && !perms.Contains(Permissions.Report.DashboardManage)
            && !perms.Contains(Permissions.Report.DataSourceManage))
            throw new ForbiddenException();
        var technical = perms.Contains(Permissions.Report.DataSourceManage);
        var sensitive = await SensitiveAsync();
        return (await engine.SourcesAsync())
            .Select(s => new DataSourceDto(s.Source.SourceCode, s.Source.DisplayName, s.Source.ModuleCode, perms.Contains(s.Source.RequiredPermission),
                s.Fields.OrderBy(f => f.SortOrder).Select(f => new FieldDto(f.FieldCode, f.DisplayName, f.DataType, f.IsFilterable, f.IsGroupable, f.Aggregates,
                    sensitive.Contains(f.Id))).ToList(),
                technical ? s.Source.ViewName : null, technical ? s.Source.RequiredPermission : null, s.Source.MaxRows))
            .ToList();
    }

    /// <summary>Ad-hoc run from the designer (report or widget being built).</summary>
    public async Task<QueryResult> QueryAsync(string sourceCode, QuerySpec spec)
    {
        var perms = await authz.GetPermissionsAsync();
        if (!perms.Contains(Permissions.Report.Manage) && !perms.Contains(Permissions.Report.DashboardManage)) throw new ForbiddenException();
        var source = await SourceAsync(sourceCode);
        return await RunAsync(source, spec, null);
    }

    /// <summary>Sensitive fields (unit prices, bid prices…) need rpt.sensitive.view – as columns and as filters alike.</summary>
    internal async Task EnsureFieldsAllowedAsync(ValidatedQuery query)
    {
        var used = query.Columns.Where(c => c.Field is not null).Select(c => c.Field!).Concat(query.Filters.Select(f => f.Field)).ToList();
        if (used.Count == 0) return;
        var sensitive = await SensitiveAsync();
        var hit = used.FirstOrDefault(f => sensitive.Contains(f.Id));
        if (hit is not null && !await authz.HasPermissionAsync(Permissions.Report.SensitiveView))
            throw new ForbiddenException($"Trường “{hit.DisplayName}” là dữ liệu nhạy cảm – bạn chưa được cấp quyền xem.");
    }

    private IReadOnlySet<long>? _sensitive;
    private async Task<IReadOnlySet<long>> SensitiveAsync() => _sensitive ??= await model.SensitiveFieldIdsAsync(me.TenantId);

    internal async Task<DataSource> SourceAsync(string code) =>
        (await engine.SourcesAsync()).FirstOrDefault(s => s.Source.SourceCode == code)
        ?? throw ValidationException.For("sourceCode", $"Nguồn dữ liệu '{code}' không có trong danh mục.");

    internal async Task<DataSource> SourceAsync(long id) =>
        (await engine.SourcesAsync()).FirstOrDefault(s => s.Source.Id == id) ?? throw new NotFoundException("Nguồn dữ liệu", id);

    /// <summary>Validates, checks the source permission and runs with the caller's data scope for that permission.</summary>
    internal async Task<QueryResult> RunAsync(DataSource source, QuerySpec spec, int? limitCap)
    {
        var query = QueryValidator.Validate(source, spec, limitCap);
        if (!await authz.HasPermissionAsync(source.Source.RequiredPermission))
            throw new ForbiddenException($"Bạn không có quyền xem dữ liệu “{source.Source.DisplayName}”.");
        // field-level protection, checked on every execution (a saved report or widget does not keep the rights of its author)
        await EnsureFieldsAllowedAsync(query);
        var scope = await authz.GetProjectScopeAsync(source.Source.RequiredPermission);
        return await engine.ExecuteAsync(query, new ReportScope(me.TenantId, me.CompanyId, me.UserId, scope));
    }

    /// <summary>Public entry for other modules (AI tools): same whitelist, permission and scope as the designer.</summary>
    public async Task<QueryResult> RunForCallerAsync(string sourceCode, QuerySpec spec, int limitCap) => await RunAsync(await SourceAsync(sourceCode), spec, limitCap);

    internal static QuerySpec ParseSpec(string json) => JsonSerializer.Deserialize<QuerySpec>(json, Json) ?? new QuerySpec([]);
    internal static ReportVisual? ParseVisual(string? json) => string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<ReportVisual>(json, Json);
    internal static string? VisualJson(ReportVisual? v, int columnCount)
    {
        if (v is null) return null;
        var type = (v.Type ?? "").ToUpperInvariant();
        if (!WidgetTypes.Supported.Contains(type)) throw ValidationException.For("visual.type", $"Kiểu hiển thị '{v.Type}' không được hỗ trợ.");
        if (v.LabelColumn is { } l && (l < 0 || l >= columnCount)) throw ValidationException.For("visual.labelColumn", "Cột nhãn không hợp lệ.");
        if (v.ValueColumns is { } vs && vs.Any(x => x < 0 || x >= columnCount)) throw ValidationException.For("visual.valueColumns", "Cột giá trị không hợp lệ.");
        return JsonSerializer.Serialize(v with { Type = type }, Json);
    }
}

public sealed class ReportService(IReportRepository repo, AnalyticsService analytics, IAuthorizationService authz, ICurrentUser me, IAuditService audit, IDbSession db)
{
    private async Task EnsureViewAsync()
    {
        var perms = await authz.GetPermissionsAsync();
        if (!perms.Contains(Permissions.Report.View) && !perms.Contains(Permissions.Report.Manage)) throw new ForbiddenException();
    }

    public async Task<PagedResult<ReportListItem>> ListAsync(ListQuery q)
    {
        await EnsureViewAsync();
        return await repo.ListReportsAsync(me.TenantId, me.UserId, q);
    }

    private async Task<ReportRow> RowAsync(long id) => await repo.GetReportAsync(me.TenantId, me.UserId, id) ?? throw new NotFoundException("Báo cáo", id);

    public async Task<ReportDetail> GetAsync(long id)
    {
        await EnsureViewAsync();
        var r = await RowAsync(id);
        var source = await analytics.SourceAsync(r.DataSourceId);
        var isOwner = r.OwnerUserId == me.UserId;
        var shares = isOwner ? await repo.SharesAsync(r.Id, null) : [];
        return new ReportDetail(r.Id, r.ReportName, r.Description, r.SourceCode, r.SourceName, AnalyticsService.ParseSpec(r.QueryJson), AnalyticsService.ParseVisual(r.VisualJson),
            r.OwnerUserId, r.OwnerName, r.IsShared, isOwner, r.CanEdit && await authz.HasPermissionAsync(Permissions.Report.Manage),
            await authz.HasPermissionAsync(source.Source.RequiredPermission), shares, r.RowVersion, r.UpdatedAt);
    }

    public async Task<QueryResult> RunAsync(long id)
    {
        await EnsureViewAsync();
        var r = await RowAsync(id);
        return await analytics.RunAsync(await analytics.SourceAsync(r.DataSourceId), AnalyticsService.ParseSpec(r.QueryJson), null);
    }

    /// <summary>Export is a data extraction: it is audited (who, which report, how many rows).</summary>
    public async Task<(ReportDetail Report, QueryResult Result)> ExportAsync(long id)
    {
        var detail = await GetAsync(id);
        var result = await RunAsync(id);
        await audit.WriteAsync("EXPORT", "rpt.Report", id, null, new { detail.ReportName, Rows = result.Rows.Count });
        return (detail, result);
    }

    private async Task<(DataSource Source, string Query, string? Visual)> PrepareAsync(ReportInput i)
    {
        if (string.IsNullOrWhiteSpace(i.ReportName) || i.ReportName.Trim().Length > 255) throw ValidationException.For("reportName", "Nhập tên báo cáo (tối đa 255 ký tự).");
        if (i.Description?.Length > 1000) throw ValidationException.For("description", "Mô tả tối đa 1000 ký tự.");
        var source = await analytics.SourceAsync(i.SourceCode);
        var validated = QueryValidator.Validate(source, i.Query);
        if (!await authz.HasPermissionAsync(source.Source.RequiredPermission))
            throw new ForbiddenException($"Bạn không có quyền xem dữ liệu “{source.Source.DisplayName}”.");
        await analytics.EnsureFieldsAllowedAsync(validated);
        return (source, JsonSerializer.Serialize(i.Query, AnalyticsService.Json), AnalyticsService.VisualJson(i.Visual, validated.Columns.Count));
    }

    public async Task<ReportDetail> CreateAsync(ReportInput i)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.Manage);
        var (source, q, v) = await PrepareAsync(i);
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertReportAsync(me.TenantId, me.UserId, i with { ReportName = i.ReportName.Trim() }, source.Source.Id, q, v);
            await audit.WriteAsync("CREATE", "rpt.Report", newId, null, new { i.ReportName, i.SourceCode, i.IsShared });
            return newId;
        });
        return await GetAsync(id);
    }

    public async Task<ReportDetail> UpdateAsync(long id, ReportInput i)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.Manage);
        var r = await RowAsync(id);
        if (!r.CanEdit) throw new ForbiddenException("Bạn chỉ xem được báo cáo này.");
        if (r.OwnerUserId != me.UserId && i.IsShared != r.IsShared) throw new ForbiddenException("Chỉ người tạo được đổi phạm vi chia sẻ.");
        var (source, q, v) = await PrepareAsync(i);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateReportAsync(id, me.UserId, i with { ReportName = i.ReportName.Trim() }, source.Source.Id, q, v))
                throw new ConflictException("Báo cáo đã được người khác sửa – tải lại để xem bản mới nhất.");
            await audit.WriteAsync("UPDATE", "rpt.Report", id, new { r.ReportName, r.SourceCode }, new { i.ReportName, i.SourceCode });
        });
        return await GetAsync(id);
    }

    public async Task DeleteAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.Manage);
        var r = await RowAsync(id);
        if (r.OwnerUserId != me.UserId) throw new ForbiddenException("Chỉ người tạo được xóa báo cáo.");
        await db.InTransactionAsync(async () =>
        {
            await repo.DeleteReportAsync(id, me.UserId);
            await audit.WriteAsync("DELETE", "rpt.Report", id, new { r.ReportName }, null);
        });
    }

    public async Task<ReportDetail> ShareAsync(long id, IReadOnlyList<ShareInput> shares)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.Manage);
        var r = await RowAsync(id);
        if (r.OwnerUserId != me.UserId) throw new ForbiddenException("Chỉ người tạo được chia sẻ báo cáo.");
        await Sharing.ValidateAsync(repo, me.TenantId, me.UserId, shares);
        await db.InTransactionAsync(async () =>
        {
            await repo.ReplaceSharesAsync(me.TenantId, me.UserId, id, null, shares);
            await audit.WriteAsync("SHARE", "rpt.Report", id, null, shares);
        });
        return await GetAsync(id);
    }
}

internal static class Sharing
{
    public static async Task ValidateAsync(IReportRepository repo, long tenantId, long ownerId, IReadOnlyList<ShareInput>? shares)
    {
        shares ??= [];
        if (shares.Count > 100) throw ValidationException.For("shares", "Tối đa 100 người / vai trò.");
        if (shares.Any(s => (s.UserId is null) == (s.RoleId is null))) throw ValidationException.For("shares", "Mỗi dòng chia sẻ chọn đúng một người dùng hoặc một vai trò.");
        if (shares.Any(s => s.UserId == ownerId)) throw ValidationException.For("shares", "Không cần chia sẻ cho chính người tạo.");
        var users = shares.Where(s => s.UserId is not null).Select(s => s.UserId!.Value).Distinct().ToList();
        var roles = shares.Where(s => s.RoleId is not null).Select(s => s.RoleId!.Value).Distinct().ToList();
        if (users.Count + roles.Count != shares.Count) throw ValidationException.For("shares", "Người dùng / vai trò bị trùng.");
        if (!await repo.UsersAndRolesExistAsync(tenantId, users, roles)) throw ValidationException.For("shares", "Người dùng hoặc vai trò không tồn tại.");
    }
}

public sealed class BoardService(IReportRepository repo, AnalyticsService analytics, IAuthorizationService authz, ICurrentUser me, IAuditService audit, IDbSession db)
{
    public const int MaxWidgets = 24, WidgetRowCap = 500;

    private async Task EnsureViewAsync()
    {
        var perms = await authz.GetPermissionsAsync();
        if (!perms.Contains(Permissions.Report.View) && !perms.Contains(Permissions.Report.DashboardManage)) throw new ForbiddenException();
    }

    private async Task<BoardRow> RowAsync(long id) => await repo.GetBoardAsync(me.TenantId, me.UserId, id) ?? throw new NotFoundException("Dashboard", id);

    private async Task<BoardRow> EditableAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.DashboardManage);
        var b = await RowAsync(id);
        if (!b.CanEdit) throw new ForbiddenException("Bạn chỉ xem được dashboard này.");
        return b;
    }

    public async Task<PagedResult<DashboardListItem>> ListAsync(ListQuery q)
    {
        await EnsureViewAsync();
        return await repo.ListBoardsAsync(me.TenantId, me.UserId, q);
    }

    public async Task<BoardDetail> GetAsync(long id)
    {
        await EnsureViewAsync();
        var b = await RowAsync(id);
        var perms = await authz.GetPermissionsAsync();
        var sources = (await analytics.SourcesAsync()).ToDictionary(s => s.SourceCode);
        var widgets = (await repo.WidgetsAsync(id)).Select(w => new WidgetDto(w.Id, w.Title, w.WidgetType, w.SourceCode, w.SourceName,
            AnalyticsService.ParseSpec(w.QueryJson), AnalyticsService.ParseVisual(w.VisualJson), w.PosX, w.PosY, w.Width, w.Height,
            sources.TryGetValue(w.SourceCode, out var s) && s.Accessible)).ToList();
        var isOwner = b.OwnerUserId == me.UserId;
        return new BoardDetail(b.Id, b.DashboardName, b.Description, b.OwnerUserId, b.OwnerName, b.IsShared, isOwner,
            b.CanEdit && perms.Contains(Permissions.Report.DashboardManage), widgets, isOwner ? await repo.SharesAsync(null, id) : [], b.RowVersion);
    }

    public async Task<WidgetData> DataAsync(long id, long widgetId)
    {
        await EnsureViewAsync();
        await RowAsync(id);
        var w = (await repo.WidgetsAsync(id)).FirstOrDefault(x => x.Id == widgetId) ?? throw new NotFoundException("Widget", widgetId);
        var source = await analytics.SourceAsync(w.DataSourceId);
        if (!await authz.HasPermissionAsync(source.Source.RequiredPermission))
            return new WidgetData(true, $"Bạn không có quyền xem dữ liệu “{source.Source.DisplayName}”.", null);
        return new WidgetData(false, null, await analytics.RunAsync(source, AnalyticsService.ParseSpec(w.QueryJson), WidgetRowCap));
    }

    private static void ValidateBoard(DashboardInput i)
    {
        if (string.IsNullOrWhiteSpace(i.DashboardName) || i.DashboardName.Trim().Length > 255) throw ValidationException.For("dashboardName", "Nhập tên dashboard (tối đa 255 ký tự).");
        if (i.Description?.Length > 1000) throw ValidationException.For("description", "Mô tả tối đa 1000 ký tự.");
    }

    public async Task<BoardDetail> CreateAsync(DashboardInput i)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.DashboardManage);
        ValidateBoard(i);
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertBoardAsync(me.TenantId, me.UserId, i with { DashboardName = i.DashboardName.Trim() });
            await audit.WriteAsync("CREATE", "rpt.Dashboard", newId, null, new { i.DashboardName, i.IsShared });
            return newId;
        });
        return await GetAsync(id);
    }

    public async Task<BoardDetail> UpdateAsync(long id, DashboardInput i)
    {
        var b = await EditableAsync(id);
        ValidateBoard(i);
        if (b.OwnerUserId != me.UserId && i.IsShared != b.IsShared) throw new ForbiddenException("Chỉ người tạo được đổi phạm vi chia sẻ.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateBoardAsync(id, me.UserId, i with { DashboardName = i.DashboardName.Trim() }))
                throw new ConflictException("Dashboard đã được người khác sửa – tải lại để xem bản mới nhất.");
            await audit.WriteAsync("UPDATE", "rpt.Dashboard", id, new { b.DashboardName }, new { i.DashboardName, i.IsShared });
        });
        return await GetAsync(id);
    }

    public async Task DeleteAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.DashboardManage);
        var b = await RowAsync(id);
        if (b.OwnerUserId != me.UserId) throw new ForbiddenException("Chỉ người tạo được xóa dashboard.");
        await db.InTransactionAsync(async () =>
        {
            await repo.DeleteBoardAsync(id, me.UserId);
            await audit.WriteAsync("DELETE", "rpt.Dashboard", id, new { b.DashboardName }, null);
        });
    }

    private async Task<(DataSource Source, string Query, string? Visual)> PrepareWidgetAsync(WidgetInput i)
    {
        if (string.IsNullOrWhiteSpace(i.Title) || i.Title.Trim().Length > 255) throw ValidationException.For("title", "Nhập tiêu đề (tối đa 255 ký tự).");
        var type = (i.WidgetType ?? "").ToUpperInvariant();
        if (!WidgetTypes.Supported.Contains(type)) throw ValidationException.For("widgetType", $"Loại widget '{i.WidgetType}' chưa được hỗ trợ.");
        if (i.Width is < 1 or > 12 || i.Height is < 1 or > 12) throw ValidationException.For("width", "Kích thước widget từ 1 đến 12 ô.");
        var source = await analytics.SourceAsync(i.SourceCode);
        var q = QueryValidator.Validate(source, i.Query, WidgetRowCap);
        if (type is "KPI" or "PROGRESS" && (q.Columns.Count != 1 || q.Columns[0].Aggregate is null))
            throw ValidationException.For("query", "Widget KPI / tiến độ cần đúng một cột tổng hợp.");
        if (type is "BAR" or "LINE" or "AREA" or "PIE" or "DONUT" && (!q.Grouped || q.Columns.All(c => c.Aggregate is not null)))
            throw ValidationException.For("query", "Biểu đồ cần một cột nhóm và ít nhất một cột tổng hợp.");
        if (!await authz.HasPermissionAsync(source.Source.RequiredPermission))
            throw new ForbiddenException($"Bạn không có quyền xem dữ liệu “{source.Source.DisplayName}”.");
        await analytics.EnsureFieldsAllowedAsync(q);
        var visual = AnalyticsService.VisualJson((i.Visual ?? new ReportVisual(type)) with { Type = type }, q.Columns.Count);
        return (source, JsonSerializer.Serialize(i.Query, AnalyticsService.Json), visual);
    }

    public async Task<BoardDetail> AddWidgetAsync(long id, WidgetInput i)
    {
        await EditableAsync(id);
        var existing = await repo.WidgetsAsync(id);
        if (existing.Count >= MaxWidgets) throw new BusinessRuleException("TOO_MANY_WIDGETS", $"Mỗi dashboard tối đa {MaxWidgets} widget.");
        var (source, q, v) = await PrepareWidgetAsync(i);
        var posY = i.PosY ?? (existing.Count == 0 ? 0 : existing.Max(w => w.PosY + w.Height));
        await db.InTransactionAsync(async () =>
        {
            var wid = await repo.InsertWidgetAsync(me.TenantId, id, me.UserId, i with { WidgetType = i.WidgetType.ToUpperInvariant(), Title = i.Title.Trim() },
                source.Source.Id, q, v, i.PosX ?? 0, posY);
            await repo.TouchBoardAsync(id, me.UserId);
            await audit.WriteAsync("CREATE", "rpt.Widget", wid, null, new { DashboardId = id, i.Title, i.WidgetType, i.SourceCode });
        });
        return await GetAsync(id);
    }

    public async Task<BoardDetail> UpdateWidgetAsync(long id, long widgetId, WidgetInput i)
    {
        await EditableAsync(id);
        if ((await repo.WidgetsAsync(id)).All(w => w.Id != widgetId)) throw new NotFoundException("Widget", widgetId);
        var (source, q, v) = await PrepareWidgetAsync(i);
        await db.InTransactionAsync(async () =>
        {
            await repo.UpdateWidgetAsync(widgetId, me.UserId, i with { WidgetType = i.WidgetType.ToUpperInvariant(), Title = i.Title.Trim() }, source.Source.Id, q, v);
            await repo.TouchBoardAsync(id, me.UserId);
            await audit.WriteAsync("UPDATE", "rpt.Widget", widgetId, null, new { i.Title, i.WidgetType, i.SourceCode });
        });
        return await GetAsync(id);
    }

    public async Task<BoardDetail> RemoveWidgetAsync(long id, long widgetId)
    {
        await EditableAsync(id);
        if ((await repo.WidgetsAsync(id)).All(w => w.Id != widgetId)) throw new NotFoundException("Widget", widgetId);
        await db.InTransactionAsync(async () =>
        {
            await repo.DeleteWidgetAsync(widgetId);
            await repo.TouchBoardAsync(id, me.UserId);
            await audit.WriteAsync("DELETE", "rpt.Widget", widgetId, null, null);
        });
        return await GetAsync(id);
    }

    public async Task<BoardDetail> LayoutAsync(long id, IReadOnlyList<WidgetPosition> positions)
    {
        await EditableAsync(id);
        var ids = (await repo.WidgetsAsync(id)).Select(w => w.Id).ToHashSet();
        if (positions.Any(p => !ids.Contains(p.WidgetId))) throw ValidationException.For("positions", "Widget không thuộc dashboard này.");
        if (positions.Any(p => p.Width is < 1 or > 12 || p.Height is < 1 or > 12 || p.PosX is < 0 or > 11 || p.PosY is < 0 or > 1000))
            throw ValidationException.For("positions", "Vị trí / kích thước không hợp lệ.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetLayoutAsync(id, me.UserId, positions);
            await repo.TouchBoardAsync(id, me.UserId);
        });
        return await GetAsync(id);
    }

    public async Task<BoardDetail> ShareAsync(long id, IReadOnlyList<ShareInput> shares)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.DashboardManage);
        var b = await RowAsync(id);
        if (b.OwnerUserId != me.UserId) throw new ForbiddenException("Chỉ người tạo được chia sẻ dashboard.");
        await Sharing.ValidateAsync(repo, me.TenantId, me.UserId, shares);
        await db.InTransactionAsync(async () =>
        {
            await repo.ReplaceSharesAsync(me.TenantId, me.UserId, null, id, shares);
            await audit.WriteAsync("SHARE", "rpt.Dashboard", id, null, shares);
        });
        return await GetAsync(id);
    }
}
