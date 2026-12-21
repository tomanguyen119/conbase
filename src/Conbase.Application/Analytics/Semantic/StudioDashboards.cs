using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Conbase.Application.Abstractions;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Analytics.Semantic;

// ------------------------------------------------------------------ definition (rpt.Dashboard.DefinitionJson, DashboardKind = STUDIO)
/// <param name="Type">KPI · BAR · LINE · AREA · PIE · DONUT · TABLE</param>
/// <param name="Span">Width on a 12-column grid: 3, 4, 6, 8 or 12.</param>
/// <param name="CrossFilter">Picking a value of this widget filters the other widgets (only widgets with exactly one dimension).</param>
/// <param name="DrillPath">Levels below the widget's dimension (e.g. Năm → Quý → Tháng, Dự án → Mã chi phí). Each step filters on the picked value.</param>
/// <param name="DrillReportId">Drill-through: a studio report opened with <paramref name="DrillReportParameter"/> = the picked value.</param>
public sealed record DashboardWidget(string Id, string Type, string? Title = null, IReadOnlyList<string>? Measures = null,
    IReadOnlyList<SemanticDimensionRef>? Dimensions = null, IReadOnlyList<SemanticFilter>? Filters = null, IReadOnlyList<SemanticSort>? Sort = null,
    int? Limit = null, int Span = 6, bool CrossFilter = true, IReadOnlyList<SemanticDimensionRef>? DrillPath = null, long? DrillReportId = null,
    string? DrillReportParameter = null, InsightWidget? Insight = null);

/// <summary>
/// INSIGHT widget (Phase 7): FORECAST (one measure, monthly), ANOMALY (one measure on one dimension, optional peer group) or RECOMMENDATIONS
/// (cross-module rules on several measures by one attribute, default PROJECT). Computed at view time with the viewer's rights.
/// </summary>
public sealed record InsightWidget(string Kind, string? GroupBy = null, int? Months = null, int? Horizon = null);

/// <summary>Filters: global controls the viewer sets (dimension + operator fixed by the author). FixedFilters: always applied.</summary>
public sealed record StudioDashboardDefinition(IReadOnlyList<DashboardWidget> Widgets, IReadOnlyList<ReportParameter>? Filters = null,
    IReadOnlyList<SemanticFilter>? FixedFilters = null, IReadOnlyList<SemanticCalculation>? Calculations = null);

public sealed record StudioDashboardInput(string DashboardName, string? Description, StudioDashboardDefinition Definition, bool IsShared = false,
    string? ChangeNote = null, string? RowVersion = null);

/// <summary>A picked value. Key is the dimension key exactly as returned by the run (null = “no value”); Label is for display only.</summary>
public sealed record DashboardPick(string? Key, string? Label = null);
public sealed record DashboardSelection(string WidgetId, string? Key, string? Label = null);
public sealed record DashboardRunInput(IReadOnlyDictionary<string, ParamValue>? Filters = null, IReadOnlyList<DashboardSelection>? Selections = null,
    IReadOnlyDictionary<string, IReadOnlyList<DashboardPick>>? Drill = null);
public sealed record DashboardPreviewInput(StudioDashboardDefinition Definition, DashboardRunInput? State = null);
public sealed record DashboardRolesInput(IReadOnlyList<long> RoleIds);
/// <param name="AssignToAudienceRole">D6-05: also assign the new dashboard to the template's audience role (rpt.DashboardRole), when the tenant has it.</param>
public sealed record DashboardFromTemplateInput(string TemplateCode, string? DashboardName = null, bool AssignToAudienceRole = false);

// ------------------------------------------------------------------ rows / DTOs
public sealed record StudioDashboardRow(long Id, string DashboardName, string? Description, string DefinitionJson, int CurrentVersion, long OwnerUserId,
    string OwnerName, bool IsShared, bool CanEdit, string RowVersion, DateTime UpdatedAt);
public sealed record StudioDashboardListItem(long Id, string DashboardName, string? Description, int CurrentVersion, long OwnerUserId, string OwnerName,
    bool IsShared, bool IsOwner, bool CanEdit, bool ForMyRoles, DateTime UpdatedAt);
public sealed record DashboardVersionRow(int Version, string DashboardName, string? ChangeNote, DateTime CreatedAt, string? CreatedByName);
public sealed record DashboardRoleDto(long RoleId, string RoleName);
public sealed record StudioDashboardDetail(long Id, string DashboardName, string? Description, StudioDashboardDefinition Definition, int Version,
    long OwnerUserId, string OwnerName, bool IsShared, bool IsOwner, bool CanEdit, IReadOnlyList<ShareDto> Shares, IReadOnlyList<DashboardRoleDto> Roles,
    string RowVersion, DateTime UpdatedAt);

public sealed record AppliedSelection(string WidgetId, string Dimension, string DimensionLabel, string? Key, string? Label);
public sealed record DrillStep(string Dimension, string? Bucket, string? Key, string? Label);
public sealed record DrillThroughLink(long ReportId, string ReportName, string Parameter, string Op);
/// <param name="Dimension">The level shown now (after drilling).</param>
/// <param name="Next">The level a drill-down would open; null at the bottom of the path.</param>
/// <param name="Notes">Filters that do not apply to this widget's measures – said explicitly, never ignored silently.</param>
public sealed record WidgetRun(string Id, string Type, string? Title, int Span, SemanticDimensionRef? Dimension, SemanticDimensionRef? Next, int DrillLevel,
    IReadOnlyList<DrillStep> Trail, bool CrossFilter, DrillThroughLink? DrillThrough, SemanticResult? Result, string? Error, bool Denied,
    IReadOnlyList<string> Notes, InsightResult? Insight = null);
public sealed record StudioDashboardRun(long? DashboardId, string? DashboardName, int? Version, DateTime RunAt, IReadOnlyList<AppliedParameter> Filters,
    IReadOnlyList<AppliedSelection> Selections, IReadOnlyList<WidgetRun> Widgets);

public sealed record TemplateWidgetInfo(string Title, string Type, bool Available, string? Reason);
public sealed record DashboardTemplateDto(string Code, string Name, string Description, string AudienceRoleCode, string Audience,
    IReadOnlyList<TemplateWidgetInfo> Widgets);
/// <param name="AssignedRoleCode">The audience role the dashboard was assigned to (null when not asked or the tenant has no such role).</param>
/// <param name="RoleNotes">What the role assignment could not do (no such role; the role cannot open dashboards yet) – widgets left out are in Omitted.</param>
public sealed record DashboardFromTemplateResult(StudioDashboardDetail Dashboard, IReadOnlyList<string> Omitted, string? AssignedRoleCode = null,
    IReadOnlyList<string>? RoleNotes = null);

public interface IStudioDashboardRepository
{
    Task<PagedResult<StudioDashboardListItem>> ListStudioDashboardsAsync(long tenantId, long userId, ListQuery q, bool forMyRolesOnly);
    Task<StudioDashboardRow?> GetStudioDashboardAsync(long tenantId, long userId, long id);
    Task<long> InsertStudioDashboardAsync(long tenantId, long userId, string name, string? description, string definitionJson, bool isShared);
    /// <summary>Optimistic concurrency; bumps CurrentVersion. Null when the row changed meanwhile.</summary>
    Task<int?> UpdateStudioDashboardAsync(long id, long userId, string name, string? description, string definitionJson, bool isShared, string rowVersion);
    Task InsertDashboardVersionAsync(long tenantId, long dashboardId, int version, string name, string definitionJson, string? note, long userId);
    Task<IReadOnlyList<DashboardVersionRow>> DashboardVersionsAsync(long dashboardId);
    Task<(string DashboardName, string DefinitionJson)?> DashboardVersionAsync(long dashboardId, int version);
    Task DeleteStudioDashboardAsync(long id, long userId);
    Task<IReadOnlyList<DashboardRoleDto>> DashboardRolesAsync(long dashboardId);
    Task ReplaceDashboardRolesAsync(long tenantId, long userId, long dashboardId, IReadOnlyList<long> roleIds);
    /// <summary>D6-05: whether the role holds one of the permissions (to tell that a role dashboard cannot be opened by the role yet).</summary>
    Task<bool> RoleHasAnyPermissionAsync(long tenantId, long roleId, IReadOnlyList<string> permissionCodes);
}

// ------------------------------------------------------------------ service
/// <summary>
/// Dashboard builder on the semantic layer. Global filters, cross-filtering and drill-down only add filters on dimension keys; every widget is a
/// semantic query run as the viewer (sources, project scope, sensitive fields checked at run time). A filter that cannot apply to a widget's
/// measures is reported on that widget, never silently dropped. Sharing / visibility reuse rpt.Dashboard + rpt.Share.
/// </summary>
public sealed partial class StudioDashboardService(IStudioDashboardRepository repo, IReportRepository reports, IStudioReportRepository studioReports,
    SemanticQueryService semantic, SemanticModelService model, IAuthorizationService authz, ICurrentUser me, IAuditService audit, IDbSession db,
    StudioInsightService insights, BusinessConfig.IBusinessConfigRepository roles)
{
    public const int MaxWidgets = 16, MaxFilters = 6, MaxDrillLevels = 3, MaxKeyLength = 200, MaxSelections = 6;
    public static readonly string[] WidgetTypes = ["KPI", "BAR", "LINE", "AREA", "PIE", "DONUT", "TABLE", "INSIGHT"];
    public static readonly string[] InsightKinds = ["FORECAST", "ANOMALY", "RECOMMENDATIONS"];
    public static readonly int[] Spans = [3, 4, 6, 8, 12];
    private static readonly string[] Charts = ["BAR", "LINE", "AREA", "PIE", "DONUT"];
    private static readonly string[] BucketOrder = [DateBuckets.Year, DateBuckets.Quarter, DateBuckets.Month, DateBuckets.Day];

    [GeneratedRegex("^[a-z0-9_-]{1,40}$")] private static partial Regex WidgetIdRegex();
    [GeneratedRegex("^[A-Z][A-Z0-9_]{1,29}$")] private static partial Regex FilterCodeRegex();

    private async Task EnsureViewAsync()
    {
        var perms = await authz.GetPermissionsAsync();
        if (!perms.Contains(Permissions.Report.View) && !perms.Contains(Permissions.Report.Manage) && !perms.Contains(Permissions.Report.DashboardManage))
            throw new ForbiddenException();
    }

    private async Task<StudioDashboardRow> RowAsync(long id) =>
        await repo.GetStudioDashboardAsync(me.TenantId, me.UserId, id) ?? throw new NotFoundException("Dashboard", id);

    public static StudioDashboardDefinition Parse(string json) =>
        JsonSerializer.Deserialize<StudioDashboardDefinition>(json, AnalyticsService.Json) ?? new StudioDashboardDefinition([]);

    // ------------------------------------------------------------------ read
    public async Task<PagedResult<StudioDashboardListItem>> ListAsync(ListQuery q, bool forMyRoles = false)
    {
        await EnsureViewAsync();
        return await repo.ListStudioDashboardsAsync(me.TenantId, me.UserId, q, forMyRoles);
    }

    public async Task<StudioDashboardDetail> GetAsync(long id)
    {
        await EnsureViewAsync();
        var r = await RowAsync(id);
        var isOwner = r.OwnerUserId == me.UserId;
        return new StudioDashboardDetail(r.Id, r.DashboardName, r.Description, Parse(r.DefinitionJson), r.CurrentVersion, r.OwnerUserId, r.OwnerName,
            r.IsShared, isOwner, r.CanEdit && await authz.HasPermissionAsync(Permissions.Report.DashboardManage),
            isOwner ? await reports.SharesAsync(null, r.Id) : [], isOwner ? await repo.DashboardRolesAsync(r.Id) : [], r.RowVersion, r.UpdatedAt);
    }

    public async Task<IReadOnlyList<DashboardVersionRow>> VersionsAsync(long id)
    {
        await EnsureViewAsync();
        var r = await RowAsync(id);
        return await repo.DashboardVersionsAsync(r.Id);
    }

    public async Task<StudioDashboardDefinition> VersionAsync(long id, int version)
    {
        await EnsureViewAsync();
        var r = await RowAsync(id);
        var v = await repo.DashboardVersionAsync(r.Id, version) ?? throw new NotFoundException("Phiên bản dashboard", version);
        return Parse(v.DefinitionJson);
    }

    // ------------------------------------------------------------------ run
    public async Task<StudioDashboardRun> RunAsync(long id, DashboardRunInput? input, CancellationToken ct = default)
    {
        await EnsureViewAsync();
        var r = await RowAsync(id);
        return await ExecuteAsync(Parse(r.DefinitionJson), input, r.Id, r.DashboardName, r.CurrentVersion, ct);
    }

    /// <summary>Runs an unsaved draft (the builder's preview) with the same checks as a saved dashboard; nothing is stored.</summary>
    /// <param name="origin">Query-log origin: WIDGET for the builder, AI when the draft came from the AI generator.</param>
    public async Task<StudioDashboardRun> PreviewAsync(DashboardPreviewInput input, CancellationToken ct = default, string origin = "WIDGET")
    {
        await authz.EnsurePermissionAsync(Permissions.Report.DashboardManage);
        var def = Normalize(input.Definition);
        await ValidateStructureAsync(def);
        return await ExecuteAsync(def, input.State, null, null, null, ct, origin);
    }

    /// <summary>Normalizes and validates a draft with the caller's rights; runs and stores nothing.</summary>
    public async Task<StudioDashboardDefinition> CheckAsync(StudioDashboardDefinition? draft)
    {
        var def = Normalize(draft);
        await ValidateStructureAsync(def);
        return def;
    }

    private sealed record Level(SemanticDimensionRef Dim, int Index, int Depth, IReadOnlyList<SemanticFilter> Filters, IReadOnlyList<DrillStep> Trail);

    private async Task<StudioDashboardRun> ExecuteAsync(StudioDashboardDefinition def, DashboardRunInput? state, long? id, string? name, int? version,
        CancellationToken ct, string origin = "WIDGET")
    {
        var m = await model.LoadAsync();
        var applied = StudioReportService.ApplyParameters(def.Filters, state?.Filters, "Dashboard", "bộ lọc");
        var globals = applied.Where(a => a.Value is not null || a.Values is { Count: > 0 } || a.Op is FilterOps.ThisMonth or FilterOps.ThisYear)
            .Select(a => (a, Filter: new SemanticFilter(a.Dimension, a.Op, a.Value, a.Value2, a.Values))).ToList();

        // drill state → the level each widget shows now
        var drill = (state?.Drill ?? new Dictionary<string, IReadOnlyList<DashboardPick>>());
        foreach (var k in drill.Keys)
            if (def.Widgets.All(w => w.Id != k)) throw ValidationException.For("drill", $"Dashboard không có widget '{k}'.");
        var levels = def.Widgets.ToDictionary(w => w.Id, w => LevelOf(m, w, drill.GetValueOrDefault(w.Id) ?? []));

        // cross-filter selections → filters on the source widget's current dimension
        var picks = state?.Selections ?? [];
        if (picks.Count > MaxSelections) throw ValidationException.For("selections", $"Tối đa {MaxSelections} lựa chọn lọc chéo.");
        var selections = new List<(AppliedSelection Applied, IReadOnlyList<SemanticFilter> Filters)>();
        foreach (var p in picks)
        {
            var w = def.Widgets.FirstOrDefault(x => x.Id == p.WidgetId) ?? throw ValidationException.For("selections", $"Dashboard không có widget '{p.WidgetId}'.");
            if (!w.CrossFilter || levels[w.Id] is not { } lv) throw ValidationException.For("selections", $"Widget “{w.Title ?? w.Id}” không dùng để lọc chéo.");
            if (selections.Any(s => s.Applied.WidgetId == w.Id)) throw ValidationException.For("selections", "Mỗi widget chỉ chọn một giá trị lọc chéo.");
            var dim = m.Dimension(lv.Dim.Dimension)!;
            selections.Add((new AppliedSelection(w.Id, dim.DimensionCode, dim.DisplayName, p.Key, Clip(p.Label)), KeyFilters(dim, lv.Dim.Bucket, p.Key)));
        }

        var runs = new List<WidgetRun>();
        foreach (var w in def.Widgets)
        {
            ct.ThrowIfCancellationRequested();
            var lv = levels[w.Id];
            var notes = new List<string>();
            var filterable = await semantic.FilterableDimensionsAsync(w.Measures ?? [], def.Calculations);
            var filters = new List<SemanticFilter>(def.FixedFilters ?? []);
            foreach (var (a, f) in globals)
                if (filterable.Contains(a.Dimension)) filters.Add(f);
                else notes.Add($"Bộ lọc “{a.Label}” không áp dụng cho chỉ số của widget này.");
            foreach (var (s, fs) in selections.Where(x => x.Applied.WidgetId != w.Id))
                if (filterable.Contains(s.Dimension)) filters.AddRange(fs);
                else notes.Add($"Lọc chéo theo “{s.DimensionLabel}” không áp dụng cho chỉ số của widget này.");
            filters.AddRange(w.Filters ?? []);
            if (lv is not null) filters.AddRange(lv.Filters);

            if (w.Type == "INSIGHT")
            {
                runs.Add(await RunInsightAsync(w, filters, notes, origin, ct));
                continue;
            }
            var dims = lv is null ? (w.Type == "KPI" ? [] : w.Dimensions ?? []) : [lv.Dim];
            var next = lv is not null && lv.Index < lv.Depth ? w.DrillPath![lv.Index] : null;
            var through = lv is null ? null : await DrillThroughAsync(w, lv.Dim);
            try
            {
                var limit = w.Limit ?? (w.Type == "TABLE" ? 100 : 50);
                var q = new SemanticQuery(w.Measures ?? [], dims, filters, w.Sort, limit, w.Type is "TABLE" or "KPI", def.Calculations);
                var result = await semantic.RunAsync(q, origin, ct);
                runs.Add(new WidgetRun(w.Id, w.Type, w.Title, w.Span, lv?.Dim, next, lv?.Index ?? 0, lv?.Trail ?? [], w.CrossFilter && lv is not null, through,
                    result, null, false, notes));
            }
            catch (ForbiddenException e)
            {
                runs.Add(new WidgetRun(w.Id, w.Type, w.Title, w.Span, lv?.Dim, null, lv?.Index ?? 0, lv?.Trail ?? [], false, null, null, e.Message, true, []));
            }
            catch (ValidationException e)
            {
                runs.Add(new WidgetRun(w.Id, w.Type, w.Title, w.Span, lv?.Dim, null, lv?.Index ?? 0, lv?.Trail ?? [], false, null, null, e.Message, false, notes));
            }
        }
        return new StudioDashboardRun(id, name, version, DateTime.UtcNow, applied, selections.Select(s => s.Applied).ToList(), runs);
    }

    internal static InsightRequest InsightRequestOf(DashboardWidget w, IReadOnlyList<SemanticFilter> filters) => w.Insight!.Kind switch
    {
        "FORECAST" => new InsightRequest("FORECAST", (w.Measures ?? [])[0], Months: w.Insight.Months, Horizon: w.Insight.Horizon, Filters: filters),
        "ANOMALY" => new InsightRequest("ANOMALY", (w.Measures ?? [])[0], (w.Dimensions ?? [])[0].Dimension, w.Insight.GroupBy, w.Insight.Months, Filters: filters),
        _ => new InsightRequest("CROSS_MODULE", Dimension: (w.Dimensions ?? []).FirstOrDefault()?.Dimension ?? "PROJECT", Measures: w.Measures, Filters: filters),
    };

    /// <summary>
    /// An INSIGHT widget as the viewer. Forecast / monthly anomalies choose their own time window, so a time filter of the dashboard is set aside
    /// and said on the widget.
    /// </summary>
    private async Task<WidgetRun> RunInsightAsync(DashboardWidget w, List<SemanticFilter> filters, List<string> notes, string origin, CancellationToken ct)
    {
        var m = await model.LoadAsync();
        var time = m.Dimensions.First(d => d.DimensionType == "TIME" && d.IsActive).DimensionCode;
        var ownWindow = w.Insight!.Kind == "FORECAST" || (w.Insight.Kind == "ANOMALY" && (w.Dimensions ?? []).FirstOrDefault()?.Dimension == time);
        if (ownWindow && filters.Any(f => (f.Dimension ?? "").Trim().ToUpperInvariant() == time))
        {
            filters = filters.Where(f => (f.Dimension ?? "").Trim().ToUpperInvariant() != time).ToList();
            notes.Add("Bộ lọc thời gian không áp dụng: phân tích dùng cửa sổ thời gian riêng.");
        }
        try
        {
            var r = await insights.ComputeAsync(InsightRequestOf(w, filters), origin, ct);
            return new WidgetRun(w.Id, w.Type, w.Title, w.Span, null, null, 0, [], false, null, null, null, false, notes, r);
        }
        catch (ForbiddenException e) { return new WidgetRun(w.Id, w.Type, w.Title, w.Span, null, null, 0, [], false, null, null, e.Message, true, []); }
        catch (ValidationException e) { return new WidgetRun(w.Id, w.Type, w.Title, w.Span, null, null, 0, [], false, null, null, e.Message, false, notes); }
    }

    /// <summary>Null for widgets without exactly one dimension (KPI, multi-column tables): they neither drill nor cross-filter.</summary>
    private static Level? LevelOf(SemanticModel m, DashboardWidget w, IReadOnlyList<DashboardPick> picks)
    {
        if (w.Type is "KPI" or "INSIGHT" || w.Dimensions is not { Count: 1 })
        {
            if (picks.Count > 0) throw ValidationException.For("drill", $"Widget “{w.Title ?? w.Id}” không đi sâu được.");
            return null;
        }
        var path = new List<SemanticDimensionRef> { w.Dimensions[0] };
        path.AddRange(w.DrillPath ?? []);
        if (picks.Count >= path.Count) throw ValidationException.For("drill", $"Widget “{w.Title ?? w.Id}” chỉ đi sâu được {path.Count - 1} mức.");
        var filters = new List<SemanticFilter>();
        var trail = new List<DrillStep>();
        for (var i = 0; i < picks.Count; i++)
        {
            var dim = m.Dimension(path[i].Dimension) ?? throw ValidationException.For("drill", $"Chiều '{path[i].Dimension}' không còn trong mô hình.");
            filters.AddRange(KeyFilters(dim, path[i].Bucket, picks[i].Key));
            trail.Add(new DrillStep(dim.DimensionCode, path[i].Bucket, picks[i].Key, Clip(picks[i].Label)));
        }
        return new Level(path[picks.Count], picks.Count, path.Count - 1, filters, trail);
    }

    private static string? Clip(string? s) => s is null ? null : s.Length > MaxKeyLength ? s[..MaxKeyLength] : s;

    /// <summary>
    /// A picked key as filters on the same dimension: a time bucket becomes [start, next start); an empty key means “no value” (IS NULL);
    /// anything else is an equality on the key – a parameter value, never SQL text.
    /// </summary>
    internal static IReadOnlyList<SemanticFilter> KeyFilters(DimensionRow dim, string? bucket, string? key)
    {
        if (key is { Length: > MaxKeyLength }) throw ValidationException.For("selections", "Giá trị chọn quá dài.");
        if (key is null) return [new SemanticFilter(dim.DimensionCode, FilterOps.IsNull)];
        if (dim.DimensionType != "TIME") return [new SemanticFilter(dim.DimensionCode, FilterOps.Eq, key)];
        if (!DateTime.TryParse(key, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var d))
            throw ValidationException.For("selections", $"Giá trị thời gian '{key}' không hợp lệ.");
        d = d.Date;
        var (start, end) = (bucket ?? DateBuckets.Month) switch
        {
            DateBuckets.Year => (new DateTime(d.Year, 1, 1), new DateTime(d.Year, 1, 1).AddYears(1)),
            DateBuckets.Quarter => (new DateTime(d.Year, (d.Month - 1) / 3 * 3 + 1, 1), new DateTime(d.Year, (d.Month - 1) / 3 * 3 + 1, 1).AddMonths(3)),
            DateBuckets.Day => (d, d.AddDays(1)),
            _ => (new DateTime(d.Year, d.Month, 1), new DateTime(d.Year, d.Month, 1).AddMonths(1)),
        };
        static string Iso(DateTime x) => x.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return [new SemanticFilter(dim.DimensionCode, FilterOps.Gte, Iso(start)), new SemanticFilter(dim.DimensionCode, FilterOps.Lt, Iso(end))];
    }

    /// <summary>Offered only when the viewer can open the target report now and it takes a parameter on the dimension shown.</summary>
    private async Task<DrillThroughLink?> DrillThroughAsync(DashboardWidget w, SemanticDimensionRef shown)
    {
        if (w.DrillReportId is not { } rid || string.IsNullOrEmpty(w.DrillReportParameter)) return null;
        var r = await studioReports.GetStudioReportAsync(me.TenantId, me.UserId, rid);
        if (r is null) return null;
        var p = (StudioReportService.Parse(r.DefinitionJson).Parameters ?? []).FirstOrDefault(x => x.Code == w.DrillReportParameter);
        return p is not null && p.Dimension == shown.Dimension && p.Op is FilterOps.Eq or FilterOps.In ? new DrillThroughLink(r.Id, r.ReportName, p.Code, p.Op) : null;
    }

    // ------------------------------------------------------------------ validation
    internal static StudioDashboardDefinition Normalize(StudioDashboardDefinition? d)
    {
        if (d is null) throw ValidationException.For("definition", "Thiếu nội dung dashboard.");
        static string U(string? x) => (x ?? "").Trim().ToUpperInvariant();
        static SemanticDimensionRef Dim(SemanticDimensionRef r) => new(U(r.Dimension), string.IsNullOrWhiteSpace(r.Bucket) ? null : U(r.Bucket));
        return new StudioDashboardDefinition(
            (d.Widgets ?? []).Select(w =>
            {
                var type = U(w.Type);
                var dims = (w.Dimensions ?? []).Where(x => x is not null).Select(Dim).ToList();
                return w with
                {
                    Id = (w.Id ?? "").Trim(), Type = type, Title = string.IsNullOrWhiteSpace(w.Title) ? null : w.Title.Trim(),
                    Measures = (w.Measures ?? []).Select(U).ToList(), Dimensions = dims, Filters = w.Filters ?? [], Sort = w.Sort ?? [],
                    Span = Spans.Contains(w.Span) ? w.Span : 6,
                    CrossFilter = w.CrossFilter && type is not ("KPI" or "INSIGHT") && dims.Count == 1,
                    DrillPath = type == "INSIGHT" ? [] : (w.DrillPath ?? []).Where(x => x is not null).Select(Dim).ToList(),
                    Insight = type != "INSIGHT" || w.Insight is null ? null
                        : w.Insight with { Kind = U(w.Insight.Kind), GroupBy = string.IsNullOrWhiteSpace(w.Insight.GroupBy) ? null : U(w.Insight.GroupBy) },
                    DrillReportParameter = string.IsNullOrWhiteSpace(w.DrillReportParameter) ? null : U(w.DrillReportParameter),
                };
            }).ToList(),
            (d.Filters ?? []).Select(p => p with { Code = U(p.Code), Label = (p.Label ?? "").Trim(), Dimension = U(p.Dimension), Op = U(p.Op) is "" ? FilterOps.Eq : U(p.Op) }).ToList(),
            d.FixedFilters ?? [],
            (d.Calculations ?? []).Select(c => c with { Code = U(c.Code) }).ToList());
    }

    /// <summary>Structure, then every widget and every drill level through the semantic planner with the caller's rights.</summary>
    private async Task ValidateStructureAsync(StudioDashboardDefinition d)
    {
        if (d.Widgets.Count == 0) throw ValidationException.For("widgets", "Thêm ít nhất một widget.");
        if (d.Widgets.Count > MaxWidgets) throw ValidationException.For("widgets", $"Tối đa {MaxWidgets} widget.");
        if (d.Widgets.Select(w => w.Id).Distinct().Count() != d.Widgets.Count) throw ValidationException.For("widgets", "Mã widget bị trùng.");
        if ((d.Filters?.Count ?? 0) > MaxFilters) throw ValidationException.For("filters", $"Tối đa {MaxFilters} bộ lọc chung.");
        var m = await model.LoadAsync();

        foreach (var p in d.Filters ?? [])
        {
            if (!FilterCodeRegex().IsMatch(p.Code)) throw ValidationException.For("filters", $"Mã bộ lọc '{p.Code}' không hợp lệ (2–30 ký tự: chữ in hoa, số, _).");
            if (p.Label.Length is < 1 or > 100) throw ValidationException.For("filters", $"Bộ lọc {p.Code}: nhập tên hiển thị (tối đa 100 ký tự).");
            var dim = m.Dimension(p.Dimension) ?? throw ValidationException.For("filters", $"Bộ lọc {p.Label}: chiều '{p.Dimension}' không có trong mô hình.");
            if (!StudioReportService.ParameterOps.Contains(p.Op)) throw ValidationException.For("filters", $"Bộ lọc {p.Label}: phép lọc '{p.Op}' không dùng được.");
            if (StudioReportService.TimeOnlyOps.Contains(p.Op) && dim.DimensionType != "TIME")
                throw ValidationException.For("filters", $"Bộ lọc {p.Label}: phép lọc khoảng chỉ dùng cho chiều thời gian.");
            if (p.DefaultValues is { Count: > QueryValidator.MaxInValues }) throw ValidationException.For("filters", $"Bộ lọc {p.Label}: quá nhiều giá trị mặc định.");
        }
        if (d.Filters!.Select(p => p.Code).Distinct().Count() != d.Filters!.Count) throw ValidationException.For("filters", "Mã bộ lọc bị trùng.");

        var filterableAll = new HashSet<string>();
        foreach (var w in d.Widgets)
        {
            await ValidateWidgetAsync(m, d, w);
            filterableAll.UnionWith(await semantic.FilterableDimensionsAsync(w.Measures ?? [], d.Calculations));
        }
        foreach (var p in d.Filters ?? [])
            if (!filterableAll.Contains(p.Dimension))
                throw ValidationException.For("filters", $"Bộ lọc “{p.Label}” không áp dụng cho chỉ số của widget nào.");
    }

    private async Task ValidateInsightWidgetAsync(SemanticModel m, DashboardWidget w, string label)
    {
        var i = w.Insight ?? throw ValidationException.For("widgets", $"Widget phân tích “{label}”: chọn loại phân tích.");
        if (!InsightKinds.Contains(i.Kind)) throw ValidationException.For("widgets", $"Widget “{label}”: loại phân tích '{i.Kind}' không hợp lệ.");
        if (w.DrillReportId is not null) throw ValidationException.For("widgets", $"Widget phân tích “{label}” không mở báo cáo chi tiết.");
        if (i.Months is < StudioInsightService.MinFitMonths or > 36) throw ValidationException.For("widgets", $"Widget “{label}”: số tháng lịch sử 6–36.");
        if (i.Horizon is < 1 or > 12) throw ValidationException.For("widgets", $"Widget “{label}”: số tháng dự báo 1–12.");
        var measures = w.Measures ?? [];
        var dims = w.Dimensions ?? [];
        var time = m.Dimensions.First(d => d.DimensionType == "TIME" && d.IsActive).DimensionCode;
        if (measures.Any(c => m.Measure(c) is null)) throw ValidationException.For("widgets", $"Widget “{label}”: chỉ dùng chỉ số trong mô hình (không dùng trường tính).");
        switch (i.Kind)
        {
            case "FORECAST":
                if (measures.Count != 1 || dims.Count != 0) throw ValidationException.For("widgets", $"Dự báo “{label}”: chọn đúng một chỉ số, không chọn chiều.");
                if (i.GroupBy is not null) throw ValidationException.For("widgets", $"Dự báo “{label}” không có nhóm so sánh.");
                break;
            case "ANOMALY":
                if (measures.Count != 1 || dims.Count != 1) throw ValidationException.For("widgets", $"Bất thường “{label}”: chọn một chỉ số và một chiều.");
                if (i.GroupBy is not null && (dims[0].Dimension == time || m.Dimension(i.GroupBy) is not { DimensionType: not "TIME" } g || g.DimensionCode == dims[0].Dimension))
                    throw ValidationException.For("widgets", $"Bất thường “{label}”: nhóm so sánh phải là chiều khác (không phải thời gian).");
                break;
            default:
                if (measures.Count is < 2 or > SemanticPlanner.MaxMeasures) throw ValidationException.For("widgets", $"Khuyến nghị “{label}”: chọn 2–{SemanticPlanner.MaxMeasures} chỉ số.");
                if (dims.Count > 1 || dims.Any(x => x.Dimension == time)) throw ValidationException.For("widgets", $"Khuyến nghị “{label}”: tối đa một chiều (không phải thời gian).");
                if (i.GroupBy is not null) throw ValidationException.For("widgets", $"Khuyến nghị “{label}” không có nhóm so sánh.");
                break;
        }
        var dim = i.Kind == "FORECAST" ? new SemanticDimensionRef(time, DateBuckets.Month)
            : dims.Count == 0 ? new SemanticDimensionRef("PROJECT") : dims[0].Dimension == time ? new SemanticDimensionRef(time, DateBuckets.Month) : dims[0];
        try { await semantic.ValidateAsync(new SemanticQuery(measures, [dim], w.Filters)); }
        catch (ValidationException e) { throw ValidationException.For("widgets", $"Widget “{label}”: {e.Message}"); }
    }

    private async Task ValidateWidgetAsync(SemanticModel m, StudioDashboardDefinition d, DashboardWidget w)
    {
        var label = w.Title ?? w.Id;
        if (!WidgetIdRegex().IsMatch(w.Id)) throw ValidationException.For("widgets", $"Mã widget '{w.Id}' không hợp lệ.");
        if (!WidgetTypes.Contains(w.Type)) throw ValidationException.For("widgets", $"Loại widget '{w.Type}' không hợp lệ.");
        if (w.Title?.Length > 200) throw ValidationException.For("widgets", "Tiêu đề widget tối đa 200 ký tự.");
        if (w.Limit is < 1 or > 1000) throw ValidationException.For("widgets", $"Widget “{label}”: giới hạn dòng 1–1.000.");
        var measures = w.Measures ?? [];
        var dims = w.Dimensions ?? [];
        if (w.Type == "INSIGHT")
        {
            await ValidateInsightWidgetAsync(m, w, label);
            return;
        }
        if (w.Insight is not null) throw ValidationException.For("widgets", $"Widget “{label}”: cấu hình phân tích chỉ dùng cho widget Phân tích.");
        switch (w.Type)
        {
            case "KPI":
                if (measures.Count is < 1 or > 4) throw ValidationException.For("widgets", $"Thẻ KPI “{label}”: chọn 1–4 chỉ số.");
                if (dims.Count > 0) throw ValidationException.For("widgets", $"Thẻ KPI “{label}” không phân theo chiều.");
                break;
            case "TABLE":
                if (measures.Count is < 1 or > 8) throw ValidationException.For("widgets", $"Bảng “{label}”: chọn 1–8 chỉ số.");
                if (dims.Count > 3) throw ValidationException.For("widgets", $"Bảng “{label}”: tối đa 3 chiều.");
                break;
            default:
                if (measures.Count is < 1 or > 6) throw ValidationException.For("widgets", $"Biểu đồ “{label}”: chọn 1–6 chỉ số.");
                if (dims.Count != 1) throw ValidationException.For("widgets", $"Biểu đồ “{label}”: chọn đúng một chiều làm trục phân loại.");
                if (w.Type is "PIE" or "DONUT" && measures.Count != 1) throw ValidationException.For("widgets", $"Biểu đồ tròn “{label}” chỉ có một chỉ số.");
                var units = await semantic.UnitsAsync(measures, d.Calculations);
                if (units.Values.Distinct().Count() > 1)
                    throw ValidationException.For("widgets", $"Biểu đồ “{label}”: các chỉ số phải cùng đơn vị (một trục) – tách thành hai biểu đồ.");
                break;
        }

        // drill path: one dimension shown, each level a different dimension or a finer time bucket
        var path = new List<SemanticDimensionRef>();
        if (w.DrillPath is { Count: > 0 })
        {
            if (w.Type == "KPI" || dims.Count != 1) throw ValidationException.For("widgets", $"Widget “{label}”: chỉ widget một chiều mới đi sâu được.");
            if (w.DrillPath.Count > MaxDrillLevels) throw ValidationException.For("widgets", $"Widget “{label}”: tối đa {MaxDrillLevels} mức đi sâu.");
            path.Add(dims[0]);
            foreach (var next in w.DrillPath)
            {
                var prev = path[^1];
                var nd = m.Dimension(next.Dimension) ?? throw ValidationException.For("widgets", $"Widget “{label}”: chiều '{next.Dimension}' không có trong mô hình.");
                if (nd.DimensionType == "TIME" && m.Dimension(prev.Dimension)?.DimensionType == "TIME")
                {
                    if (Array.IndexOf(BucketOrder, next.Bucket ?? DateBuckets.Month) <= Array.IndexOf(BucketOrder, prev.Bucket ?? DateBuckets.Month))
                        throw ValidationException.For("widgets", $"Widget “{label}”: mức thời gian sau phải chi tiết hơn (năm → quý → tháng → ngày).");
                }
                else if (path.Any(x => x.Dimension == next.Dimension))
                    throw ValidationException.For("widgets", $"Widget “{label}”: chiều {nd.DisplayName} đã có trong đường đi sâu.");
                path.Add(next);
            }
        }

        var levels = path.Count > 0 ? path.Select(x => (IReadOnlyList<SemanticDimensionRef>)[x]).ToList() : [w.Type == "KPI" ? [] : dims];
        foreach (var lv in levels)
        {
            try
            {
                await semantic.ValidateAsync(new SemanticQuery(measures, lv, [.. d.FixedFilters ?? [], .. w.Filters ?? []], w.Sort, w.Limit, true, d.Calculations));
            }
            catch (ValidationException e)
            {
                throw ValidationException.For("widgets", $"Widget “{label}”: {e.Message}");
            }
        }

        if (w.DrillReportId is { } rid)
        {
            if (w.DrillReportParameter is null) throw ValidationException.For("widgets", $"Widget “{label}”: chọn tham số của báo cáo chi tiết.");
            var r = await studioReports.GetStudioReportAsync(me.TenantId, me.UserId, rid)
                    ?? throw ValidationException.For("widgets", $"Widget “{label}”: không tìm thấy báo cáo chi tiết.");
            var p = (StudioReportService.Parse(r.DefinitionJson).Parameters ?? []).FirstOrDefault(x => x.Code == w.DrillReportParameter)
                    ?? throw ValidationException.For("widgets", $"Widget “{label}”: báo cáo “{r.ReportName}” không có tham số {w.DrillReportParameter}.");
            var shown = path.Count > 0 ? path : dims;
            if (p.Op is not (FilterOps.Eq or FilterOps.In) || m.Dimension(p.Dimension)?.DimensionType == "TIME" || shown.All(x => x.Dimension != p.Dimension))
                throw ValidationException.For("widgets", $"Widget “{label}”: tham số “{p.Label}” phải là phép Bằng/Thuộc trên một chiều widget hiển thị.");
        }
        else if (w.DrillReportParameter is not null) throw ValidationException.For("widgets", $"Widget “{label}”: chọn báo cáo chi tiết.");
    }

    // ------------------------------------------------------------------ write
    private static void ValidateHeader(StudioDashboardInput i)
    {
        if (string.IsNullOrWhiteSpace(i.DashboardName) || i.DashboardName.Trim().Length > 255) throw ValidationException.For("dashboardName", "Nhập tên dashboard (tối đa 255 ký tự).");
        if (i.Description?.Length > 1000) throw ValidationException.For("description", "Mô tả tối đa 1000 ký tự.");
        if (i.ChangeNote?.Length > 500) throw ValidationException.For("changeNote", "Lý do thay đổi tối đa 500 ký tự.");
    }

    public async Task<StudioDashboardDetail> CreateAsync(StudioDashboardInput i)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.DashboardManage);
        ValidateHeader(i);
        var def = Normalize(i.Definition);
        await ValidateStructureAsync(def);
        var json = JsonSerializer.Serialize(def, AnalyticsService.Json);
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertStudioDashboardAsync(me.TenantId, me.UserId, i.DashboardName.Trim(), i.Description?.Trim(), json, i.IsShared);
            await repo.InsertDashboardVersionAsync(me.TenantId, newId, 1, i.DashboardName.Trim(), json, i.ChangeNote?.Trim() ?? "Tạo dashboard", me.UserId);
            await audit.WriteAsync("CREATE", "rpt.Dashboard", newId, null, new { i.DashboardName, Kind = "STUDIO", Widgets = def.Widgets.Count, i.IsShared });
            return newId;
        });
        return await GetAsync(id);
    }

    public async Task<StudioDashboardDetail> UpdateAsync(long id, StudioDashboardInput i, string? note = null)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.DashboardManage);
        ValidateHeader(i);
        if (string.IsNullOrEmpty(i.RowVersion)) throw ValidationException.For("rowVersion", "Thiếu phiên bản dữ liệu – tải lại dashboard.");
        var r = await RowAsync(id);
        if (!r.CanEdit) throw new ForbiddenException("Bạn chỉ xem được dashboard này.");
        if (r.OwnerUserId != me.UserId && i.IsShared != r.IsShared) throw new ForbiddenException("Chỉ người tạo được đổi phạm vi chia sẻ.");
        var def = Normalize(i.Definition);
        await ValidateStructureAsync(def);
        var json = JsonSerializer.Serialize(def, AnalyticsService.Json);
        await db.InTransactionAsync(async () =>
        {
            var version = await repo.UpdateStudioDashboardAsync(id, me.UserId, i.DashboardName.Trim(), i.Description?.Trim(), json, i.IsShared, i.RowVersion)
                          ?? throw new ConflictException("Dashboard đã được người khác sửa – tải lại để xem bản mới nhất.");
            await repo.InsertDashboardVersionAsync(me.TenantId, id, version, i.DashboardName.Trim(), json, note ?? i.ChangeNote?.Trim(), me.UserId);
            await audit.WriteAsync("UPDATE", "rpt.Dashboard", id, new { r.DashboardName, Version = r.CurrentVersion },
                new { i.DashboardName, Version = version, Note = note ?? i.ChangeNote });
        });
        return await GetAsync(id);
    }

    public async Task<StudioDashboardDetail> RestoreAsync(long id, int version, RestoreInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.DashboardManage);
        var r = await RowAsync(id);
        var v = await repo.DashboardVersionAsync(r.Id, version) ?? throw new NotFoundException("Phiên bản dashboard", version);
        return await UpdateAsync(id, new StudioDashboardInput(v.DashboardName, r.Description, Parse(v.DefinitionJson), r.IsShared, null, input.RowVersion),
            $"Khôi phục từ phiên bản {version}");
    }

    public async Task DeleteAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.DashboardManage);
        var r = await RowAsync(id);
        if (r.OwnerUserId != me.UserId) throw new ForbiddenException("Chỉ người tạo được xóa dashboard.");
        await db.InTransactionAsync(async () =>
        {
            await repo.DeleteStudioDashboardAsync(id, me.UserId);
            await audit.WriteAsync("DELETE", "rpt.Dashboard", id, new { r.DashboardName, Kind = "STUDIO" }, null);
        });
    }

    public async Task<StudioDashboardDetail> ShareAsync(long id, IReadOnlyList<ShareInput> shares)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.DashboardManage);
        var r = await RowAsync(id);
        if (r.OwnerUserId != me.UserId) throw new ForbiddenException("Chỉ người tạo được chia sẻ dashboard.");
        await Sharing.ValidateAsync(reports, me.TenantId, me.UserId, shares);
        var roles = await repo.DashboardRolesAsync(id);
        var missing = roles.Where(x => shares.All(s => s.RoleId != x.RoleId)).Select(x => x.RoleName).ToList();
        if (missing.Count > 0)
            throw ValidationException.For("shares", $"Dashboard đang là trang chính của vai trò {string.Join(", ", missing)} – bỏ gán vai trò trước khi thôi chia sẻ.");
        await db.InTransactionAsync(async () =>
        {
            await reports.ReplaceSharesAsync(me.TenantId, me.UserId, null, id, shares);
            await audit.WriteAsync("SHARE", "rpt.Dashboard", id, null, shares);
        });
        return await GetAsync(id);
    }

    /// <summary>
    /// Proposes the dashboard as the home dashboard of these roles; each role also gets a read share so its members can open it.
    /// It grants no data: each member still sees only what their own rights allow.
    /// </summary>
    public async Task<StudioDashboardDetail> SetRolesAsync(long id, DashboardRolesInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.DashboardManage);
        var r = await RowAsync(id);
        if (r.OwnerUserId != me.UserId) throw new ForbiddenException("Chỉ người tạo được gán dashboard cho vai trò.");
        var roleIds = (input.RoleIds ?? []).Distinct().ToList();
        if (roleIds.Count > 20) throw ValidationException.For("roleIds", "Tối đa 20 vai trò.");
        if (roleIds.Count > 0 && !await reports.UsersAndRolesExistAsync(me.TenantId, [], roleIds))
            throw ValidationException.For("roleIds", "Vai trò không tồn tại.");
        var shares = (await reports.SharesAsync(null, id)).Select(s => new ShareInput(s.UserId, s.RoleId, s.CanEdit)).ToList();
        shares.AddRange(roleIds.Where(rid => shares.All(s => s.RoleId != rid)).Select(rid => new ShareInput(null, rid, false)));
        var before = await repo.DashboardRolesAsync(id);
        await db.InTransactionAsync(async () =>
        {
            await reports.ReplaceSharesAsync(me.TenantId, me.UserId, null, id, shares);
            await repo.ReplaceDashboardRolesAsync(me.TenantId, me.UserId, id, roleIds);
            await audit.WriteAsync("ASSIGN_ROLES", "rpt.Dashboard", id, before.Select(x => x.RoleId), roleIds);
        });
        return await GetAsync(id);
    }

    // ------------------------------------------------------------------ role templates
    /// <summary>Templates with, for the caller, which widgets they could see (a template only holds codes – the data is always live).</summary>
    public async Task<IReadOnlyList<DashboardTemplateDto>> TemplatesAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Report.DashboardManage);
        var m = await model.LoadAsync();
        var list = new List<DashboardTemplateDto>();
        foreach (var t in DashboardTemplates.All)
        {
            var def = Normalize(t.Definition);
            var widgets = new List<TemplateWidgetInfo>();
            foreach (var w in def.Widgets)
            {
                var reason = await WidgetProblemAsync(m, def, w);
                widgets.Add(new TemplateWidgetInfo(w.Title ?? w.Id, w.Type, reason is null, reason));
            }
            list.Add(new DashboardTemplateDto(t.Code, t.Name, t.Description, t.AudienceRoleCode, t.Audience, widgets));
        }
        return list;
    }

    private async Task<string?> WidgetProblemAsync(SemanticModel m, StudioDashboardDefinition def, DashboardWidget w)
    {
        try
        {
            await ValidateWidgetAsync(m, def, w);
            return null;
        }
        catch (ForbiddenException e) { return e.Message; }
        catch (ValidationException e) { return e.Message; }
    }

    /// <summary>Creates a dashboard from a template with only the widgets the caller may see; the others are listed, not silently dropped.</summary>
    public async Task<DashboardFromTemplateResult> CreateFromTemplateAsync(DashboardFromTemplateInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.DashboardManage);
        var t = DashboardTemplates.All.FirstOrDefault(x => x.Code == (input.TemplateCode ?? "").Trim().ToUpperInvariant())
                ?? throw new NotFoundException("Mẫu dashboard", input.TemplateCode ?? "");
        var def = Normalize(t.Definition);
        var m = await model.LoadAsync();
        var keep = new List<DashboardWidget>();
        var omitted = new List<string>();
        foreach (var w in def.Widgets)
            if (await WidgetProblemAsync(m, def, w) is { } reason) omitted.Add($"{w.Title ?? w.Id}: {reason}");
            else keep.Add(w);
        if (keep.Count == 0) throw new ForbiddenException("Bạn không có quyền với dữ liệu nào trong mẫu này.");
        var usable = new HashSet<string>();
        foreach (var w in keep) usable.UnionWith(await semantic.FilterableDimensionsAsync(w.Measures ?? [], def.Calculations));
        var filters = (def.Filters ?? []).Where(f => usable.Contains(f.Dimension)).ToList();
        var name = string.IsNullOrWhiteSpace(input.DashboardName) ? t.Name : input.DashboardName.Trim();
        var detail = await CreateAsync(new StudioDashboardInput(name, t.Description, def with { Widgets = keep, Filters = filters }, false,
            $"Tạo từ mẫu “{t.Name}”"));
        if (!input.AssignToAudienceRole) return new DashboardFromTemplateResult(detail, omitted);
        // D6-05: role dashboards – the dashboard is shown to the template's audience role (the same assignment as SetRolesAsync, by its owner)
        var found = await roles.RolesByCodeAsync(me.TenantId, [t.AudienceRoleCode]);
        if (!found.TryGetValue(t.AudienceRoleCode, out var roleId))
        {
            return new DashboardFromTemplateResult(detail, omitted, null, [$"Chưa gán vai trò: chưa có vai trò {t.AudienceRoleCode} ({t.Audience})."]);
        }
        var assigned = await SetRolesAsync(detail.Id, new DashboardRolesInput([roleId]));
        // the role's own rights are not changed here (RBAC is configured by the administrator): say so when the role cannot open dashboards yet
        var notes = new List<string>();
        if (!await repo.RoleHasAnyPermissionAsync(me.TenantId, roleId, [Permissions.Report.View, Permissions.Report.Manage, Permissions.Report.DashboardManage]))
            notes.Add($"Vai trò {t.AudienceRoleCode} chưa có quyền xem báo cáo ({Permissions.Report.View}) – quản trị viên cấp quyền này cho vai trò để người dùng mở được dashboard.");
        return new DashboardFromTemplateResult(assigned, omitted, t.AudienceRoleCode, notes);
    }
}

// ------------------------------------------------------------------ templates
public sealed record DashboardTemplate(string Code, string Name, string Description, string AudienceRoleCode, string Audience,
    StudioDashboardDefinition Definition);

/// <summary>
/// Role templates: definitions only (measure / dimension codes of the system model). Nothing in them is data – every number comes from the
/// tenant's documents when the dashboard runs, with the viewer's rights.
/// </summary>
public static class DashboardTemplates
{
    private static SemanticDimensionRef D(string code, string? bucket = null) => new(code, bucket);
    private static readonly SemanticDimensionRef Year = D("TIME", DateBuckets.Year), Quarter = D("TIME", DateBuckets.Quarter), Month = D("TIME", DateBuckets.Month);
    private static IReadOnlyList<SemanticSort> Desc(string key) => [new SemanticSort(key, true)];

    public static readonly IReadOnlyList<DashboardTemplate> All =
    [
        new("EXECUTIVE", "Tổng quan doanh nghiệp", "Doanh thu, chi phí, lợi nhuận, dòng tiền và công nợ toàn công ty.", "DIRECTOR", "Ban lãnh đạo",
            new StudioDashboardDefinition(
            [
                new("kpi", "KPI", "Kết quả kinh doanh", ["CONTRACT_REVENUE_VALUE", "REVENUE_RECOGNIZED", "GROSS_PROFIT", "PROFIT_MARGIN"], Span: 12),
                new("by-project", "BAR", "Doanh thu và chi phí theo dự án", ["REVENUE_RECOGNIZED", "COST_ACTUAL"], [D("PROJECT")],
                    Sort: Desc("REVENUE_RECOGNIZED"), Limit: 20, Span: 8, DrillPath: [D("COST_CODE")]),
                new("collection", "KPI", "Thu tiền", ["CASH_RECEIVED", "COLLECTION_RATE"], Span: 4),
                new("cash", "LINE", "Tiền thu và tiền chi theo thời gian", ["CASH_RECEIVED", "COST_PAID"], [Year], Span: 6, DrillPath: [Quarter, Month]),
                new("debts", "KPI", "Công nợ", ["RECEIVABLE_OPEN", "RECEIVABLE_OVERDUE", "PAYABLE_OPEN", "PAYABLE_OVERDUE"], Span: 6),
            ],
            [new ReportParameter("BRANCH", "Chi nhánh", "BRANCH", FilterOps.In), new ReportParameter("PROJECT", "Dự án", "PROJECT", FilterOps.In)])),

        new("PROJECT_CONTROL", "Kiểm soát dự án", "Ngân sách, cam kết, chi phí theo mã chi phí và các vấn đề hiện trường của dự án.", "PROJECT_MANAGER",
            "Giám đốc dự án",
            new StudioDashboardDefinition(
            [
                new("budget", "KPI", "Ngân sách", ["BUDGET_APPROVED", "COST_COMMITTED", "BUDGET_VARIANCE", "COMMITTED_VS_BUDGET_PCT"], Span: 12),
                new("by-cost-code", "BAR", "Ngân sách và cam kết theo mã chi phí", ["BUDGET_APPROVED", "COST_COMMITTED"], [D("COST_CODE")],
                    Sort: Desc("BUDGET_APPROVED"), Limit: 30, Span: 8),
                new("site", "KPI", "Hiện trường", ["FIELD_ISSUE_OPEN", "FIELD_ISSUE_OVERDUE", "WBS_OVERDUE_ITEMS", "INCIDENT_COUNT"], Span: 4),
                new("projects", "TABLE", "Theo dự án", ["BUDGET_APPROVED", "COST_COMMITTED", "COST_ACTUAL", "BUDGET_USED_PCT"], [D("PROJECT")],
                    Sort: Desc("BUDGET_APPROVED"), Limit: 50, Span: 12),
            ],
            [new ReportParameter("PROJECT", "Dự án", "PROJECT", FilterOps.In)])),

        // V068 – project cost by WBS (docs/18 §5). Analyse one project at a time: a WBS code is unique inside its project only.
        new("COST_WBS", "Kiểm soát chi phí theo WBS", "Ngân sách, cam kết, thực hiện theo hạng mục WBS và mã chi phí, kế hoạch – thực hiện theo tháng, quyết toán.",
            "PROJECT_MANAGER", "Giám đốc dự án / kiểm soát chi phí",
            new StudioDashboardDefinition(
            [
                new("kpi", "KPI", "Chi phí dự án", ["WBS_BUDGET", "WBS_COMMITTED", "WBS_INCURRED", "WBS_COMMITTED_PCT"], Span: 12),
                new("by-wbs", "BAR", "Ngân sách, cam kết, thực hiện theo WBS", ["WBS_BUDGET", "WBS_COMMITTED", "WBS_INCURRED"], [D("WBS")],
                    Sort: Desc("WBS_BUDGET"), Limit: 30, Span: 8, DrillPath: [D("COST_CODE")]),
                new("settled", "KPI", "Quyết toán", ["WBS_SETTLED_COST", "WBS_SETTLEMENT_COUNT"], Span: 4),
                new("monthly", "LINE", "Kế hoạch và thực hiện theo tháng", ["WBS_PLANNED_MONTH", "WBS_INCURRED_MONTH"], [Year], Span: 12,
                    DrillPath: [Quarter, Month]),
                new("over", "TABLE", "WBS × mã chi phí – vượt ngân sách trước", ["WBS_BUDGET", "WBS_COMMITTED", "WBS_INCURRED", "WBS_FORECAST_ETC", "WBS_OVER_BUDGET"],
                    [D("WBS"), D("COST_CODE")], Sort: Desc("WBS_OVER_BUDGET"), Limit: 100, Span: 12),
            ],
            [new ReportParameter("PROJECT", "Dự án", "PROJECT", FilterOps.In)])),

        new("FINANCE", "Dòng tiền và công nợ", "Công nợ phải thu, phải trả, quá hạn và dòng tiền thu – chi.", "ACCOUNTANT", "Tài chính kế toán",
            new StudioDashboardDefinition(
            [
                new("debts", "KPI", "Công nợ", ["RECEIVABLE_OPEN", "RECEIVABLE_OVERDUE", "PAYABLE_OPEN", "PAYABLE_OVERDUE"], Span: 12),
                new("payables", "BAR", "Phải trả theo nhà cung cấp", ["PAYABLE_OPEN", "PAYABLE_OVERDUE"], [D("PARTNER")],
                    Sort: Desc("PAYABLE_OPEN"), Limit: 15, Span: 6),
                new("receivables", "BAR", "Phải thu theo đối tác", ["RECEIVABLE_OPEN", "RECEIVABLE_OVERDUE"], [D("PARTNER")],
                    Sort: Desc("RECEIVABLE_OPEN"), Limit: 15, Span: 6),
                new("cash", "AREA", "Tiền thu và tiền chi", ["CASH_RECEIVED", "COST_PAID"], [Year], Span: 12, DrillPath: [Quarter, Month]),
            ],
            [new ReportParameter("PROJECT", "Dự án", "PROJECT", FilterOps.In)])),

        new("PROCUREMENT", "Mua hàng", "Giá trị mua theo nhóm vật tư, vật tư và nhà cung cấp.", "PROCUREMENT", "Phòng mua hàng",
            new StudioDashboardDefinition(
            [
                new("po", "KPI", "Đơn mua hàng", ["PO_VALUE"], Span: 4),
                new("by-category", "BAR", "Mua theo nhóm vật tư", ["PO_LINE_AMOUNT"], [D("MATERIAL_CATEGORY")], Sort: Desc("PO_LINE_AMOUNT"),
                    Limit: 20, Span: 8, DrillPath: [D("MATERIAL")]),
                new("by-supplier", "DONUT", "Giá trị đơn mua theo nhà cung cấp", ["PO_VALUE"], [D("PARTNER")], Sort: Desc("PO_VALUE"), Limit: 10, Span: 6),
                new("materials", "TABLE", "Vật tư", ["PO_LINE_QTY", "PO_LINE_AMOUNT"], [D("MATERIAL")], Sort: Desc("PO_LINE_AMOUNT"), Limit: 50, Span: 6),
            ],
            [new ReportParameter("PROJECT", "Dự án", "PROJECT", FilterOps.In), new ReportParameter("PERIOD", "Thời gian", "TIME", FilterOps.Between)])),

        // D6-05 (06_PROJECT_RESOURCES.md §4): role dashboards for QS, materials / warehouse and engineering – only measures of the existing semantic
        // model (rpt.* / Report Studio), no new table. Purchasing keeps the PROCUREMENT template above. Assigned to the role with AssignToAudienceRole.
        new("QS", "Dự toán – khối lượng (QS)", "Giá trị hợp đồng, doanh thu ghi nhận, ngân sách – cam kết – thực hiện theo dự án và hạng mục WBS.", "QS",
            "Dự toán – QS",
            new StudioDashboardDefinition(
            [
                new("kpi", "KPI", "Hợp đồng và ngân sách", ["CONTRACT_REVENUE_VALUE", "REVENUE_RECOGNIZED", "BUDGET_APPROVED", "COST_COMMITTED"], Span: 12),
                new("projects", "TABLE", "Theo dự án", ["CONTRACT_REVENUE_VALUE", "REVENUE_RECOGNIZED", "BUDGET_APPROVED", "COST_COMMITTED", "COST_ACTUAL"],
                    [D("PROJECT")], Sort: Desc("CONTRACT_REVENUE_VALUE"), Limit: 50, Span: 12),
                new("by-wbs", "BAR", "Ngân sách, cam kết, thực hiện theo WBS", ["WBS_BUDGET", "WBS_COMMITTED", "WBS_INCURRED"], [D("WBS")],
                    Sort: Desc("WBS_BUDGET"), Limit: 30, Span: 8, DrillPath: [D("COST_CODE")]),
                new("settled", "KPI", "Quyết toán", ["WBS_SETTLED_COST", "WBS_SETTLEMENT_COUNT"], Span: 4),
                new("uncommitted", "TABLE", "WBS × mã chi phí – còn chưa cam kết / vượt ngân sách",
                    ["WBS_BUDGET", "WBS_COMMITTED", "WBS_UNCOMMITTED", "WBS_OVER_BUDGET"], [D("WBS"), D("COST_CODE")], Sort: Desc("WBS_OVER_BUDGET"), Limit: 100,
                    Span: 12),
            ],
            [new ReportParameter("PROJECT", "Dự án", "PROJECT", FilterOps.In)])),

        new("MATERIALS", "Vật tư – kho", "Giá trị tồn kho theo nhóm vật tư, dự án và vật tư; số lượng, giá trị và đơn giá mua theo vật tư.", "WAREHOUSE",
            "Kho – vật tư",
            new StudioDashboardDefinition(
            [
                new("stock", "KPI", "Tồn kho", ["STOCK_VALUE"], Span: 4),
                new("by-category", "BAR", "Tồn kho theo nhóm vật tư", ["STOCK_VALUE"], [D("MATERIAL_CATEGORY")], Sort: Desc("STOCK_VALUE"), Limit: 20,
                    Span: 8, DrillPath: [D("MATERIAL")]),
                new("by-project", "BAR", "Tồn kho theo dự án", ["STOCK_VALUE"], [D("PROJECT")], Sort: Desc("STOCK_VALUE"), Limit: 20, Span: 6),
                new("purchased", "TABLE", "Mua theo vật tư", ["PO_LINE_QTY", "PO_LINE_AMOUNT", "AVG_PURCHASE_PRICE"], [D("MATERIAL")],
                    Sort: Desc("PO_LINE_AMOUNT"), Limit: 50, Span: 6),
                new("materials", "TABLE", "Tồn theo vật tư", ["STOCK_VALUE"], [D("MATERIAL")], Sort: Desc("STOCK_VALUE"), Limit: 100, Span: 12),
            ],
            [new ReportParameter("PROJECT", "Dự án", "PROJECT", FilterOps.In)])),

        new("ENGINEERING", "Kỹ thuật – hiện trường", "Tiến độ đã xác nhận, hạng mục quá hạn kế hoạch, vấn đề hiện trường, sự cố và công việc theo dự án.",
            "SITE_ENGINEER", "Kỹ thuật – kỹ sư công trường",
            new StudioDashboardDefinition(
            [
                new("kpi", "KPI", "Hiện trường", ["PROJECT_AVG_PROGRESS", "WBS_OVERDUE_ITEMS", "FIELD_ISSUE_OPEN", "FIELD_ISSUE_OVERDUE"], Span: 12),
                new("progress", "BAR", "Tiến độ đã xác nhận theo dự án", ["PROJECT_AVG_PROGRESS"], [D("PROJECT")], Sort: Desc("PROJECT_AVG_PROGRESS"),
                    Limit: 20, Span: 6),
                new("issues", "BAR", "Vấn đề hiện trường theo dự án", ["FIELD_ISSUE_OPEN", "FIELD_ISSUE_OVERDUE"], [D("PROJECT")],
                    Sort: Desc("FIELD_ISSUE_OPEN"), Limit: 20, Span: 6),
                new("projects", "TABLE", "Theo dự án", ["WBS_OVERDUE_ITEMS", "INCIDENT_COUNT", "TASK_OPEN", "TASK_OVERDUE", "TASK_AVG_PROGRESS"], [D("PROJECT")],
                    Sort: Desc("WBS_OVERDUE_ITEMS"), Limit: 50, Span: 12),
            ],
            [new ReportParameter("PROJECT", "Dự án", "PROJECT", FilterOps.In)])),

        // Phase 7 – executive dashboards with analysis widgets (forecasts are labelled as forecasts; recommendations are advice for people)
        new("CEO", "Bảng điều hành CEO", "Kết quả kinh doanh, sức khỏe dự án liên phân hệ kèm khuyến nghị, dự báo chi phí và tháng bất thường.", "DIRECTOR",
            "Tổng giám đốc / ban lãnh đạo",
            new StudioDashboardDefinition(
            [
                new("kpi", "KPI", "Kết quả kinh doanh", ["CONTRACT_REVENUE_VALUE", "REVENUE_RECOGNIZED", "GROSS_PROFIT", "PROFIT_MARGIN"], Span: 12),
                new("health", "INSIGHT", "Sức khỏe dự án & khuyến nghị", [.. InsightRules.HealthMeasures], [D("PROJECT")], Span: 12,
                    Insight: new InsightWidget("RECOMMENDATIONS")),
                new("cost-forecast", "INSIGHT", "Dự báo chi phí thực tế", ["COST_ACTUAL"], Span: 6, Insight: new InsightWidget("FORECAST", Months: 12, Horizon: 3)),
                new("cost-anomaly", "INSIGHT", "Tháng chi phí cam kết bất thường", ["COST_COMMITTED"], [Month], Span: 6,
                    Insight: new InsightWidget("ANOMALY", Months: 12)),
                new("by-project", "BAR", "Doanh thu và chi phí theo dự án", ["REVENUE_RECOGNIZED", "COST_ACTUAL"], [D("PROJECT")],
                    Sort: Desc("REVENUE_RECOGNIZED"), Limit: 20, Span: 12, DrillPath: [D("COST_CODE")]),
            ],
            [new ReportParameter("BRANCH", "Chi nhánh", "BRANCH", FilterOps.In), new ReportParameter("PROJECT", "Dự án", "PROJECT", FilterOps.In)])),

        new("CFO", "Bảng điều hành CFO", "Dòng tiền, công nợ, dự báo tiền thu – chi, giá mua bất thường và khuyến nghị tài chính theo dự án.", "ACCOUNTANT",
            "Giám đốc tài chính / kế toán trưởng",
            new StudioDashboardDefinition(
            [
                new("cash-kpi", "KPI", "Dòng tiền", ["CASH_RECEIVED", "COST_PAID", "NET_CASH", "COLLECTION_RATE"], Span: 12),
                new("cash-in-forecast", "INSIGHT", "Dự báo tiền thu", ["CASH_RECEIVED"], Span: 6, Insight: new InsightWidget("FORECAST", Months: 12, Horizon: 3)),
                new("cash-out-forecast", "INSIGHT", "Dự báo tiền chi", ["COST_PAID"], Span: 6, Insight: new InsightWidget("FORECAST", Months: 12, Horizon: 3)),
                new("finance-health", "INSIGHT", "Khuyến nghị tài chính theo dự án",
                    ["REVENUE_RECOGNIZED", "COST_ACTUAL", "RECEIVABLE_OPEN", "RECEIVABLE_OVERDUE", "PAYABLE_OVERDUE", "BUDGET_APPROVED", "COST_COMMITTED"],
                    [D("PROJECT")], Span: 12, Insight: new InsightWidget("RECOMMENDATIONS")),
                new("price-anomaly", "INSIGHT", "Giá mua bất thường theo nhà cung cấp (cùng vật tư)", ["AVG_PURCHASE_PRICE"], [D("PARTNER")], Span: 12,
                    Insight: new InsightWidget("ANOMALY", GroupBy: "MATERIAL")),
                new("debts", "KPI", "Công nợ", ["RECEIVABLE_OPEN", "RECEIVABLE_OVERDUE", "PAYABLE_OPEN", "PAYABLE_OVERDUE"], Span: 12),
            ],
            [new ReportParameter("PROJECT", "Dự án", "PROJECT", FilterOps.In)])),

        // V087 – Work Management phase 4 (docs/22-work-templates-reporting.md): task dashboards are Report Studio dashboards, no separate screen
        new("WORK_OVERVIEW", "Quản lý công việc – tổng quan", "Việc đang mở, quá hạn theo tuổi, hoàn thành đúng hạn, tạo mới – hoàn thành theo tháng và theo dự án.",
            "PROJECT_MANAGER", "Giám đốc dự án / điều phối công việc",
            new StudioDashboardDefinition(
            [
                new("kpi", "KPI", "Công việc", ["TASK_OPEN", "TASK_OVERDUE", "TASK_DONE", "TASK_ON_TIME_PCT"], Span: 12),
                new("by-status", "BAR", "Công việc theo trạng thái", ["TASK_COUNT"], [D("TASK_STATUS")], Sort: Desc("TASK_COUNT"), Limit: 30, Span: 6),
                new("overdue-age", "BAR", "Việc quá hạn theo số ngày quá hạn", ["TASK_OVERDUE"], [D("TASK_OVERDUE_AGE")], Limit: 10, Span: 6),
                new("throughput", "LINE", "Tạo mới và hoàn thành theo thời gian", ["TASK_CREATED", "TASK_COMPLETIONS"], [Year], Span: 12,
                    DrillPath: [Quarter, Month]),
                new("projects", "TABLE", "Theo dự án", ["TASK_COUNT", "TASK_OPEN", "TASK_OVERDUE", "TASK_OVERDUE_PCT", "TASK_ON_TIME_PCT", "TASK_OPEN_EST_HOURS"],
                    [D("PROJECT")], Sort: Desc("TASK_OPEN"), Limit: 50, Span: 12),
            ],
            [new ReportParameter("PROJECT", "Dự án", "PROJECT", FilterOps.In), new ReportParameter("PRIORITY", "Mức ưu tiên", "TASK_PRIORITY", FilterOps.In)])),

        new("WORK_TEAM", "Công việc theo người thực hiện", "Khối lượng việc đang giao (số việc, giờ ước tính), quá hạn, lượt hoàn thành và thời gian hoàn thành theo người.",
            "PROJECT_MANAGER", "Giám đốc dự án / trưởng bộ phận",
            new StudioDashboardDefinition(
            [
                new("kpi", "KPI", "Khối lượng việc", ["TASK_OPEN", "TASK_OPEN_EST_HOURS", "TASK_OVERDUE", "TASK_LEAD_TIME_AVG"], Span: 12),
                new("load", "BAR", "Việc đang mở và quá hạn theo người", ["TASK_OPEN", "TASK_OVERDUE"], [D("TASK_ASSIGNEE")], Sort: Desc("TASK_OPEN"),
                    Limit: 30, Span: 8, DrillPath: [D("PROJECT")]),
                new("priority", "DONUT", "Việc đang mở theo mức ưu tiên", ["TASK_OPEN"], [D("TASK_PRIORITY")], Span: 4),
                new("people", "TABLE", "Theo người thực hiện",
                    ["TASK_OPEN", "TASK_OPEN_EST_HOURS", "TASK_OVERDUE", "TASK_DAYS_OVERDUE_AVG", "TASK_COMPLETIONS", "TASK_REOPENS", "TASK_LEAD_TIME_AVG"],
                    [D("TASK_ASSIGNEE")], Sort: Desc("TASK_OPEN"), Limit: 100, Span: 12),
            ],
            [new ReportParameter("PROJECT", "Dự án", "PROJECT", FilterOps.In)])),

        new("WORK_SCHEDULE", "Kế hoạch công việc & phụ thuộc", "Phụ thuộc Gantt bị vi phạm theo ngày kế hoạch, việc quá hạn và tiến độ tự khai theo dự án.",
            "PROJECT_MANAGER", "Giám đốc dự án / kế hoạch",
            new StudioDashboardDefinition(
            [
                new("kpi", "KPI", "Kế hoạch", ["TASK_DEPENDENCY_COUNT", "TASK_DEPENDENCY_VIOLATED", "TASK_OVERDUE", "TASK_AVG_PROGRESS"], Span: 12),
                new("violations", "BAR", "Phụ thuộc bị vi phạm theo dự án", ["TASK_DEPENDENCY_VIOLATED"], [D("PROJECT")], Sort: Desc("TASK_DEPENDENCY_VIOLATED"),
                    Limit: 20, Span: 6),
                new("overdue", "BAR", "Việc quá hạn theo dự án", ["TASK_OVERDUE"], [D("PROJECT")], Sort: Desc("TASK_OVERDUE"), Limit: 20, Span: 6),
                new("projects", "TABLE", "Theo dự án", ["TASK_OPEN", "TASK_AVG_PROGRESS", "TASK_OVERDUE", "TASK_DEPENDENCY_COUNT", "TASK_DEPENDENCY_VIOLATED"],
                    [D("PROJECT")], Sort: Desc("TASK_DEPENDENCY_VIOLATED"), Limit: 50, Span: 12),
            ],
            [new ReportParameter("PROJECT", "Dự án", "PROJECT", FilterOps.In)])),
    ];

}
