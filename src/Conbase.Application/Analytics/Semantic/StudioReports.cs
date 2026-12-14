using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Conbase.Application.Abstractions;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Analytics.Semantic;

// ------------------------------------------------------------------ definition (stored as JSON in rpt.Report.DefinitionJson, ReportKind = STUDIO)
/// <summary>A run-time filter the reader fills in (project, period…). The operator is fixed by the author; only values come from the reader.</summary>
public sealed record ReportParameter(string Code, string Label, string Dimension, string Op = "EQ", bool Required = false, string? DefaultValue = null,
    string? DefaultValue2 = null, IReadOnlyList<string>? DefaultValues = null);

/// <param name="Type">KPI · TABLE · MATRIX · CHART · TEXT</param>
/// <param name="ColumnDimension">MATRIX only: the dimension spread across columns.</param>
/// <param name="Chart">CHART only: BAR · LINE · AREA · PIE · DONUT (one axis – all measures share one unit).</param>
public sealed record ReportSection(string Id, string Type, string? Title = null, IReadOnlyList<string>? Measures = null,
    IReadOnlyList<SemanticDimensionRef>? Dimensions = null, SemanticDimensionRef? ColumnDimension = null, IReadOnlyList<SemanticFilter>? Filters = null,
    IReadOnlyList<SemanticSort>? Sort = null, int? Limit = null, string? Chart = null, string? Text = null, string Width = "FULL", bool ShowTotals = true);

/// <summary>Filters apply at three levels: report (fixed), parameters (reader), section. Calculations are shared by all sections.</summary>
public sealed record StudioReportDefinition(IReadOnlyList<ReportSection> Sections, IReadOnlyList<ReportParameter>? Parameters = null,
    IReadOnlyList<SemanticFilter>? Filters = null, IReadOnlyList<SemanticCalculation>? Calculations = null);

public sealed record StudioReportInput(string ReportName, string? Description, StudioReportDefinition Definition, bool IsShared = false,
    string? ChangeNote = null, string? RowVersion = null);
public sealed record ParamValue(string? Value = null, string? Value2 = null, IReadOnlyList<string>? Values = null);
public sealed record StudioRunInput(IReadOnlyDictionary<string, ParamValue>? Parameters = null);
public sealed record StudioPreviewInput(StudioReportDefinition Definition, IReadOnlyDictionary<string, ParamValue>? Parameters = null);
public sealed record RestoreInput(string RowVersion);

// ------------------------------------------------------------------ rows / DTOs
public sealed record StudioReportRow(long Id, string ReportName, string? Description, string DefinitionJson, int CurrentVersion, long OwnerUserId,
    string OwnerName, bool IsShared, bool CanEdit, string RowVersion, DateTime UpdatedAt);
public sealed record StudioReportListItem(long Id, string ReportName, string? Description, int CurrentVersion, long OwnerUserId, string OwnerName,
    bool IsShared, bool IsOwner, bool CanEdit, DateTime UpdatedAt);
public sealed record ReportVersionRow(int Version, string ReportName, string? ChangeNote, DateTime CreatedAt, string? CreatedByName);
public sealed record StudioReportDetail(long Id, string ReportName, string? Description, StudioReportDefinition Definition, int Version, long OwnerUserId,
    string OwnerName, bool IsShared, bool IsOwner, bool CanEdit, IReadOnlyList<ShareDto> Shares, string RowVersion, DateTime UpdatedAt);

public sealed record AppliedParameter(string Code, string Label, string Dimension, string Op, string? Value, string? Value2, IReadOnlyList<string>? Values);
public sealed record MatrixKey(object? Key, string? Label);
/// <param name="Cells">One array per column key, holding the measures in order; null when the combination has no data.</param>
public sealed record MatrixRow(object?[] Headers, IReadOnlyList<object?[]?> Cells, object?[] Total);
public sealed record MatrixResult(IReadOnlyList<SemanticColumn> RowColumns, SemanticColumn Column, IReadOnlyList<MatrixKey> ColumnKeys,
    IReadOnlyList<SemanticColumn> Measures, IReadOnlyList<MatrixRow> Rows, IReadOnlyList<object?[]?> ColumnTotals, object?[]? GrandTotal,
    IReadOnlyList<LineageItem> Lineage, IReadOnlyList<string> Warnings, bool Truncated);
/// <param name="Denied">The reader lacks the right to part of this section's data: nothing of it is shown (other sections still are).</param>
public sealed record SectionRun(string Id, string Type, string? Title, string Width, string? Chart, string? Text, SemanticResult? Result, MatrixResult? Matrix,
    string? Error, bool Denied);
public sealed record StudioReportRun(long? ReportId, string? ReportName, int? Version, DateTime RunAt, IReadOnlyList<AppliedParameter> Parameters,
    IReadOnlyList<SectionRun> Sections);

public interface IStudioReportRepository
{
    Task<PagedResult<StudioReportListItem>> ListStudioReportsAsync(long tenantId, long userId, ListQuery q);
    Task<StudioReportRow?> GetStudioReportAsync(long tenantId, long userId, long id);
    Task<long> InsertStudioReportAsync(long tenantId, long userId, string name, string? description, string definitionJson, bool isShared);
    /// <summary>Optimistic concurrency; bumps CurrentVersion. Null when the row changed meanwhile.</summary>
    Task<int?> UpdateStudioReportAsync(long id, long userId, string name, string? description, string definitionJson, bool isShared, string rowVersion);
    Task InsertReportVersionAsync(long tenantId, long reportId, int version, string name, string definitionJson, string? note, long userId);
    Task<IReadOnlyList<ReportVersionRow>> ReportVersionsAsync(long reportId);
    Task<(string ReportName, string DefinitionJson)?> ReportVersionAsync(long reportId, int version);
}

// ------------------------------------------------------------------ service
/// <summary>
/// Report builder on the semantic layer. A report stores only codes (measures, dimensions), calculation formulas and filters; each run
/// re-validates the definition and executes every section as the reader – rights are checked when it runs, not when it was saved.
/// Sharing / visibility reuse rpt.Report + rpt.Share; every saved definition is an immutable version.
/// </summary>
public sealed partial class StudioReportService(IStudioReportRepository repo, IReportRepository reports, SemanticQueryService semantic,
    SemanticModelService model, IAuthorizationService authz, ICurrentUser me, IAuditService audit, IDbSession db)
{
    public const int MaxSections = 20, MaxParameters = 8, MaxMatrixColumns = 40, MaxTextLength = 4000;
    public static readonly string[] SectionTypes = ["KPI", "TABLE", "MATRIX", "CHART", "TEXT"];
    public static readonly string[] ChartTypes = ["BAR", "LINE", "AREA", "PIE", "DONUT"];
    internal static readonly string[] ParameterOps = [FilterOps.Eq, FilterOps.In, FilterOps.Between, FilterOps.Gte, FilterOps.Lte, FilterOps.LastDays,
        FilterOps.ThisMonth, FilterOps.ThisYear];
    internal static readonly string[] TimeOnlyOps = [FilterOps.LastDays, FilterOps.ThisMonth, FilterOps.ThisYear, FilterOps.Between, FilterOps.Gte, FilterOps.Lte];

    [GeneratedRegex("^[a-z0-9_-]{1,40}$")] private static partial Regex SectionIdRegex();
    [GeneratedRegex("^[A-Z][A-Z0-9_]{1,29}$")] private static partial Regex ParamCodeRegex();

    private async Task EnsureViewAsync()
    {
        var perms = await authz.GetPermissionsAsync();
        if (!perms.Contains(Permissions.Report.View) && !perms.Contains(Permissions.Report.Manage)) throw new ForbiddenException();
    }

    private async Task<StudioReportRow> RowAsync(long id) => await repo.GetStudioReportAsync(me.TenantId, me.UserId, id) ?? throw new NotFoundException("Báo cáo", id);

    public static StudioReportDefinition Parse(string json) =>
        JsonSerializer.Deserialize<StudioReportDefinition>(json, AnalyticsService.Json) ?? new StudioReportDefinition([]);

    // ------------------------------------------------------------------ read
    public async Task<PagedResult<StudioReportListItem>> ListAsync(ListQuery q)
    {
        await EnsureViewAsync();
        return await repo.ListStudioReportsAsync(me.TenantId, me.UserId, q);
    }

    public async Task<StudioReportDetail> GetAsync(long id)
    {
        await EnsureViewAsync();
        var r = await RowAsync(id);
        var isOwner = r.OwnerUserId == me.UserId;
        return new StudioReportDetail(r.Id, r.ReportName, r.Description, Parse(r.DefinitionJson), r.CurrentVersion, r.OwnerUserId, r.OwnerName, r.IsShared,
            isOwner, r.CanEdit && await authz.HasPermissionAsync(Permissions.Report.Manage), isOwner ? await reports.SharesAsync(r.Id, null) : [], r.RowVersion,
            r.UpdatedAt);
    }

    public async Task<IReadOnlyList<ReportVersionRow>> VersionsAsync(long id)
    {
        await EnsureViewAsync();
        var r = await RowAsync(id);
        return await repo.ReportVersionsAsync(r.Id);
    }

    public async Task<StudioReportDefinition> VersionAsync(long id, int version)
    {
        await EnsureViewAsync();
        var r = await RowAsync(id);
        var v = await repo.ReportVersionAsync(r.Id, version) ?? throw new NotFoundException("Phiên bản báo cáo", version);
        return Parse(v.DefinitionJson);
    }

    // ------------------------------------------------------------------ run
    /// <param name="origin">Query-log origin: REPORT when a person opens it, SCHEDULE / EXPORT when the background export runs it as its recipient.</param>
    public async Task<StudioReportRun> RunAsync(long id, StudioRunInput? input, CancellationToken ct = default, string origin = "REPORT")
    {
        await EnsureViewAsync();
        var r = await RowAsync(id);
        return await ExecuteAsync(Parse(r.DefinitionJson), input?.Parameters, r.Id, r.ReportName, r.CurrentVersion, ct, origin);
    }

    /// <summary>Runs an unsaved draft (the builder's live preview). Same checks as a saved report; nothing is stored.</summary>
    /// <param name="origin">Query-log origin: REPORT for the builder, AI when the draft came from the AI generator.</param>
    public async Task<StudioReportRun> PreviewAsync(StudioPreviewInput input, CancellationToken ct = default, string origin = "REPORT")
    {
        await model.EnsureReaderAsync();
        var def = Normalize(input.Definition);
        await ValidateStructureAsync(def);
        return await ExecuteAsync(def, input.Parameters, null, null, null, ct, origin);
    }

    /// <summary>Normalizes and validates a draft with the caller's rights (structure, codes, sources the caller may read); runs and stores nothing.</summary>
    public async Task<StudioReportDefinition> CheckAsync(StudioReportDefinition? draft)
    {
        var def = Normalize(draft);
        await ValidateStructureAsync(def);
        return def;
    }

    private async Task<StudioReportRun> ExecuteAsync(StudioReportDefinition def, IReadOnlyDictionary<string, ParamValue>? values, long? id, string? name, int? version,
        CancellationToken ct, string origin = "REPORT")
    {
        var applied = ApplyParameters(def.Parameters, values);
        var paramFilters = applied.Where(a => a.Value is not null || a.Values is { Count: > 0 } || a.Op is FilterOps.ThisMonth or FilterOps.ThisYear)
            .Select(a => new SemanticFilter(a.Dimension, a.Op, a.Value, a.Value2, a.Values)).ToList();
        var sections = new List<SectionRun>();
        foreach (var s in def.Sections)
        {
            ct.ThrowIfCancellationRequested();
            if (s.Type == "TEXT")
            {
                sections.Add(new SectionRun(s.Id, s.Type, s.Title, s.Width, null, s.Text, null, null, null, false));
                continue;
            }
            var filters = (def.Filters ?? []).Concat(paramFilters).Concat(s.Filters ?? []).ToList();
            try
            {
                if (s.Type == "MATRIX")
                    sections.Add(new SectionRun(s.Id, s.Type, s.Title, s.Width, null, null, null, await MatrixAsync(s, filters, def.Calculations, ct, origin), null, false));
                else
                {
                    var q = new SemanticQuery(s.Measures ?? [], s.Type == "KPI" ? [] : s.Dimensions, filters, s.Sort, s.Limit, s.Type != "CHART" && s.ShowTotals,
                        def.Calculations);
                    sections.Add(new SectionRun(s.Id, s.Type, s.Title, s.Width, s.Chart, null, await semantic.RunAsync(q, origin, ct), null, null, false));
                }
            }
            catch (ForbiddenException e)
            {
                sections.Add(new SectionRun(s.Id, s.Type, s.Title, s.Width, s.Chart, null, null, null, e.Message, true));
            }
            catch (ValidationException e)
            {
                sections.Add(new SectionRun(s.Id, s.Type, s.Title, s.Width, s.Chart, null, null, null, e.Message, false));
            }
        }
        return new StudioReportRun(id, name, version, DateTime.UtcNow, applied, sections);
    }

    /// <summary>Reader values over author defaults; the operator stays the author's. Missing required values are refused (never silently unfiltered).</summary>
    internal static IReadOnlyList<AppliedParameter> ApplyParameters(IReadOnlyList<ReportParameter>? parameters, IReadOnlyDictionary<string, ParamValue>? values,
        string noun = "Báo cáo", string what = "tham số")
    {
        var ps = parameters ?? [];
        var given = (values ?? new Dictionary<string, ParamValue>()).ToDictionary(kv => kv.Key.Trim().ToUpperInvariant(), kv => kv.Value);
        foreach (var k in given.Keys)
            if (ps.All(p => p.Code != k)) throw ValidationException.For("parameters", $"{noun} không có {what} '{k}'.");
        var list = new List<AppliedParameter>();
        foreach (var p in ps)
        {
            var v = given.GetValueOrDefault(p.Code);
            static string? Clean(string? x) => string.IsNullOrWhiteSpace(x) ? null : x.Trim();
            var value = Clean(v?.Value) ?? (v is null ? Clean(p.DefaultValue) : null);
            var value2 = Clean(v?.Value2) ?? (v is null ? Clean(p.DefaultValue2) : null);
            var list2 = (v?.Values ?? (v is null ? p.DefaultValues : null))?.Select(Clean).OfType<string>().ToList();
            if (list2 is { Count: > QueryValidator.MaxInValues }) throw ValidationException.For("parameters", $"“{p.Label}”: tối đa {QueryValidator.MaxInValues} giá trị.");
            var hasValue = p.Op switch
            {
                FilterOps.ThisMonth or FilterOps.ThisYear => true,
                FilterOps.In => list2 is { Count: > 0 },
                FilterOps.Between => value is not null && value2 is not null,
                _ => value is not null,
            };
            if (p.Op == FilterOps.Between && (value is null) != (value2 is null))
                throw ValidationException.For("parameters", $"“{p.Label}”: nhập đủ giá trị từ và đến.");
            if (!hasValue && p.Required) throw ValidationException.For("parameters", $"Nhập giá trị cho “{p.Label}”.");
            list.Add(hasValue
                ? new AppliedParameter(p.Code, p.Label, p.Dimension, p.Op, p.Op == FilterOps.In ? null : value, p.Op == FilterOps.Between ? value2 : null,
                    p.Op == FilterOps.In ? list2 : null)
                : new AppliedParameter(p.Code, p.Label, p.Dimension, p.Op, null, null, null));
        }
        return list;
    }

    /// <summary>
    /// Pivot: rows × one column dimension. Three semantic runs – detail (rows + column), row totals (+ grand total), column totals – so every
    /// total is computed from the data (ratios of totals), never by adding cells.
    /// </summary>
    private async Task<MatrixResult> MatrixAsync(ReportSection s, IReadOnlyList<SemanticFilter> filters, IReadOnlyList<SemanticCalculation>? calcs,
        CancellationToken ct, string origin = "REPORT")
    {
        var rowDims = s.Dimensions ?? [];
        var col = s.ColumnDimension!;
        var measures = s.Measures ?? [];
        var detail = await semantic.RunAsync(new SemanticQuery(measures, [.. rowDims, col], filters, null, QueryValidator.HardLimit, false, calcs), origin, ct);
        var byRow = await semantic.RunAsync(new SemanticQuery(measures, rowDims, filters, s.Sort, s.Limit, true, calcs), origin, ct);
        var byCol = await semantic.RunAsync(new SemanticQuery(measures, [col], filters, null, QueryValidator.HardLimit, false, calcs), origin, ct);

        var colCode = col.Dimension.Trim().ToUpperInvariant();
        int Index(SemanticResult r, string kind, string code) => r.Columns.ToList().FindIndex(c => c.Kind == kind && c.Code == code);
        var colKeyIdx = Index(byCol, "DIMENSION", colCode);
        var colLabelIdx = Index(byCol, "LABEL", colCode);
        if (byCol.Rows.Count > MaxMatrixColumns)
            throw ValidationException.For("sections", $"Chiều cột có {byCol.Rows.Count} giá trị (tối đa {MaxMatrixColumns}) – hãy lọc thêm hoặc chọn nhóm thời gian lớn hơn.");
        var keys = byCol.Rows.Select(r => new MatrixKey(r[colKeyIdx], colLabelIdx >= 0 ? r[colLabelIdx]?.ToString() : null)).ToList();
        var measureCols = byRow.Columns.Where(c => c.Kind == "MEASURE").ToList();
        object?[] Measures(SemanticResult r, object?[] row) => measureCols.Select(m => row[Index(r, "MEASURE", m.Code)]).ToArray();

        var headerIdx = byRow.Columns.Select((c, i) => (c, i)).Where(x => x.c.Kind != "MEASURE").Select(x => x.i).ToList();
        var rowDimCodes = byRow.Columns.Where(c => c.Kind == "DIMENSION").Select(c => c.Code).ToList();
        string RowKey(SemanticResult r, object?[] row) => string.Join('\u001f', rowDimCodes.Select(code => KeyText(row[Index(r, "DIMENSION", code)])));
        var detailColIdx = Index(detail, "DIMENSION", colCode);
        var cells = new Dictionary<string, object?[]>(StringComparer.Ordinal);
        foreach (var row in detail.Rows)
            cells[RowKey(detail, row) + '\u001e' + KeyText(row[detailColIdx])] = Measures(detail, row);

        var rows = byRow.Rows.Select(row =>
        {
            var rk = RowKey(byRow, row);
            return new MatrixRow(headerIdx.Select(i => row[i]).ToArray(), keys.Select(k => cells.GetValueOrDefault(rk + '\u001e' + KeyText(k.Key))).ToList(),
                Measures(byRow, row));
        }).ToList();
        var grand = rowDims.Count == 0 ? (byRow.Rows.Count > 0 ? Measures(byRow, byRow.Rows[0]) : null) : byRow.Totals is { } t ? Measures(byRow, t) : null;
        if (rowDims.Count == 0) rows = [new MatrixRow([], rows.FirstOrDefault()?.Cells ?? keys.Select(_ => (object?[]?)null).ToList(), grand ?? [])];
        var warnings = detail.Warnings.Concat(byRow.Warnings).Concat(byCol.Warnings).Distinct().ToList();
        return new MatrixResult(headerIdx.Select(i => byRow.Columns[i]).ToList(), byCol.Columns[colKeyIdx], keys, measureCols, rows,
            byCol.Rows.Select(r => (object?[]?)Measures(byCol, r)).ToList(), grand, byRow.Lineage, warnings, detail.Truncated || byRow.Truncated || byCol.Truncated);
    }

    private static string KeyText(object? v) => v switch
    {
        null => "\u0000",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString() ?? "\u0000",
    };

    // ------------------------------------------------------------------ validation
    private static StudioReportDefinition Normalize(StudioReportDefinition? d)
    {
        if (d is null) throw ValidationException.For("definition", "Thiếu nội dung báo cáo.");
        static string U(string? x) => (x ?? "").Trim().ToUpperInvariant();
        static SemanticDimensionRef? Dim(SemanticDimensionRef? r) => r is null ? null : new SemanticDimensionRef(U(r.Dimension), string.IsNullOrWhiteSpace(r.Bucket) ? null : U(r.Bucket));
        return new StudioReportDefinition(
            (d.Sections ?? []).Select(s => s with
            {
                Id = (s.Id ?? "").Trim(), Type = U(s.Type), Title = string.IsNullOrWhiteSpace(s.Title) ? null : s.Title.Trim(),
                Measures = (s.Measures ?? []).Select(U).ToList(), Dimensions = (s.Dimensions ?? []).Select(x => Dim(x)!).ToList(), ColumnDimension = Dim(s.ColumnDimension),
                Filters = s.Filters ?? [], Sort = s.Sort ?? [], Chart = string.IsNullOrWhiteSpace(s.Chart) ? null : U(s.Chart), Width = U(s.Width) is "HALF" ? "HALF" : "FULL",
            }).ToList(),
            (d.Parameters ?? []).Select(p => p with { Code = U(p.Code), Label = (p.Label ?? "").Trim(), Dimension = U(p.Dimension), Op = U(p.Op) is "" ? FilterOps.Eq : U(p.Op) }).ToList(),
            d.Filters ?? [],
            (d.Calculations ?? []).Select(c => c with { Code = U(c.Code) }).ToList());
    }

    /// <summary>Structure, then every section through the semantic planner with the caller's rights (sources, sensitive fields).</summary>
    private async Task ValidateStructureAsync(StudioReportDefinition d)
    {
        if (d.Sections.Count == 0) throw ValidationException.For("sections", "Thêm ít nhất một phần cho báo cáo.");
        if (d.Sections.Count > MaxSections) throw ValidationException.For("sections", $"Tối đa {MaxSections} phần.");
        if (d.Sections.Select(s => s.Id).Distinct().Count() != d.Sections.Count) throw ValidationException.For("sections", "Mã phần bị trùng.");
        if ((d.Parameters?.Count ?? 0) > MaxParameters) throw ValidationException.For("parameters", $"Tối đa {MaxParameters} tham số.");
        var m = await model.LoadAsync();

        var placeholder = new List<SemanticFilter>();
        foreach (var p in d.Parameters ?? [])
        {
            if (!ParamCodeRegex().IsMatch(p.Code)) throw ValidationException.For("parameters", $"Mã tham số '{p.Code}' không hợp lệ (2–30 ký tự: chữ in hoa, số, _).");
            if (p.Label.Length is < 1 or > 100) throw ValidationException.For("parameters", $"Tham số {p.Code}: nhập tên hiển thị (tối đa 100 ký tự).");
            var dim = m.Dimension(p.Dimension) ?? throw ValidationException.For("parameters", $"Tham số {p.Label}: chiều '{p.Dimension}' không có trong mô hình.");
            if (!ParameterOps.Contains(p.Op)) throw ValidationException.For("parameters", $"Tham số {p.Label}: phép lọc '{p.Op}' không dùng được cho tham số.");
            if (TimeOnlyOps.Contains(p.Op) && dim.DimensionType != "TIME")
                throw ValidationException.For("parameters", $"Tham số {p.Label}: phép lọc khoảng chỉ dùng cho chiều thời gian.");
            if (p.DefaultValues is { Count: > QueryValidator.MaxInValues }) throw ValidationException.For("parameters", $"Tham số {p.Label}: quá nhiều giá trị mặc định.");
            // checked against every section with a representative value: the parameter must apply to all of the report's measures
            placeholder.Add(new SemanticFilter(p.Dimension, FilterOps.IsNull));
        }
        if (d.Parameters!.Select(p => p.Code).Distinct().Count() != d.Parameters!.Count) throw ValidationException.For("parameters", "Mã tham số bị trùng.");

        foreach (var s in d.Sections)
        {
            var label = s.Title ?? s.Id;
            if (!SectionIdRegex().IsMatch(s.Id)) throw ValidationException.For("sections", $"Mã phần '{s.Id}' không hợp lệ.");
            if (!SectionTypes.Contains(s.Type)) throw ValidationException.For("sections", $"Loại phần '{s.Type}' không hợp lệ.");
            if (s.Title?.Length > 200) throw ValidationException.For("sections", "Tiêu đề phần tối đa 200 ký tự.");
            if (s.Limit is < 1 or > QueryValidator.HardLimit) throw ValidationException.For("sections", $"Phần “{label}”: giới hạn dòng 1–{QueryValidator.HardLimit:N0}.");
            var measures = s.Measures ?? [];
            var dims = s.Dimensions ?? [];
            switch (s.Type)
            {
                case "TEXT":
                    if (string.IsNullOrWhiteSpace(s.Text) || s.Text.Length > MaxTextLength)
                        throw ValidationException.For("sections", $"Phần văn bản “{label}”: nhập nội dung (tối đa {MaxTextLength} ký tự).");
                    if (measures.Count > 0 || dims.Count > 0) throw ValidationException.For("sections", $"Phần văn bản “{label}” không chứa chỉ số.");
                    continue;
                case "KPI":
                    if (measures.Count is < 1 or > 6) throw ValidationException.For("sections", $"Thẻ KPI “{label}”: chọn 1–6 chỉ số.");
                    if (dims.Count > 0 || s.ColumnDimension is not null) throw ValidationException.For("sections", $"Thẻ KPI “{label}” không phân theo chiều.");
                    break;
                case "TABLE":
                    if (measures.Count < 1) throw ValidationException.For("sections", $"Bảng “{label}”: chọn ít nhất một chỉ số.");
                    break;
                case "CHART":
                    if (measures.Count is < 1 or > 6) throw ValidationException.For("sections", $"Biểu đồ “{label}”: chọn 1–6 chỉ số.");
                    if (dims.Count != 1) throw ValidationException.For("sections", $"Biểu đồ “{label}”: chọn đúng một chiều làm trục phân loại.");
                    if (s.Chart is null || !ChartTypes.Contains(s.Chart)) throw ValidationException.For("sections", $"Biểu đồ “{label}”: chọn loại biểu đồ.");
                    if (s.Chart is "PIE" or "DONUT" && measures.Count != 1) throw ValidationException.For("sections", $"Biểu đồ tròn “{label}” chỉ có một chỉ số.");
                    var units = await semantic.UnitsAsync(measures, d.Calculations);
                    if (units.Values.Distinct().Count() > 1)
                        throw ValidationException.For("sections", $"Biểu đồ “{label}”: các chỉ số phải cùng đơn vị (một trục) – tách thành hai biểu đồ.");
                    break;
                case "MATRIX":
                    if (measures.Count is < 1 or > 4) throw ValidationException.For("sections", $"Ma trận “{label}”: chọn 1–4 chỉ số.");
                    if (dims.Count > 4) throw ValidationException.For("sections", $"Ma trận “{label}”: tối đa 4 chiều dòng.");
                    if (s.ColumnDimension is null) throw ValidationException.For("sections", $"Ma trận “{label}”: chọn chiều cột.");
                    if (dims.Any(x => x.Dimension == s.ColumnDimension.Dimension))
                        throw ValidationException.For("sections", $"Ma trận “{label}”: chiều cột không được trùng chiều dòng.");
                    break;
            }
            if (s.Type != "MATRIX" && s.ColumnDimension is not null) throw ValidationException.For("sections", $"Chỉ ma trận mới có chiều cột (phần “{label}”).");
            var allDims = s.ColumnDimension is null ? dims : [.. dims, s.ColumnDimension];
            var filters = (d.Filters ?? []).Concat(placeholder).Concat(s.Filters ?? []).ToList();
            try
            {
                await semantic.ValidateAsync(new SemanticQuery(measures, allDims, filters, s.Sort, s.Limit, true, d.Calculations));
            }
            catch (ValidationException e)
            {
                throw ValidationException.For("sections", $"Phần “{label}”: {e.Message}");
            }
        }
    }

    // ------------------------------------------------------------------ write
    private static void ValidateHeader(StudioReportInput i)
    {
        if (string.IsNullOrWhiteSpace(i.ReportName) || i.ReportName.Trim().Length > 255) throw ValidationException.For("reportName", "Nhập tên báo cáo (tối đa 255 ký tự).");
        if (i.Description?.Length > 1000) throw ValidationException.For("description", "Mô tả tối đa 1000 ký tự.");
        if (i.ChangeNote?.Length > 500) throw ValidationException.For("changeNote", "Lý do thay đổi tối đa 500 ký tự.");
    }

    public async Task<StudioReportDetail> CreateAsync(StudioReportInput i)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.Manage);
        ValidateHeader(i);
        var def = Normalize(i.Definition);
        await ValidateStructureAsync(def);
        var json = JsonSerializer.Serialize(def, AnalyticsService.Json);
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertStudioReportAsync(me.TenantId, me.UserId, i.ReportName.Trim(), i.Description?.Trim(), json, i.IsShared);
            await repo.InsertReportVersionAsync(me.TenantId, newId, 1, i.ReportName.Trim(), json, i.ChangeNote?.Trim() ?? "Tạo báo cáo", me.UserId);
            await audit.WriteAsync("CREATE", "rpt.Report", newId, null, new { i.ReportName, Kind = "STUDIO", Sections = def.Sections.Count, i.IsShared });
            return newId;
        });
        return await GetAsync(id);
    }

    public async Task<StudioReportDetail> UpdateAsync(long id, StudioReportInput i, string? note = null)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.Manage);
        ValidateHeader(i);
        if (string.IsNullOrEmpty(i.RowVersion)) throw ValidationException.For("rowVersion", "Thiếu phiên bản dữ liệu – tải lại báo cáo.");
        var r = await RowAsync(id);
        if (!r.CanEdit) throw new ForbiddenException("Bạn chỉ xem được báo cáo này.");
        if (r.OwnerUserId != me.UserId && i.IsShared != r.IsShared) throw new ForbiddenException("Chỉ người tạo được đổi phạm vi chia sẻ.");
        var def = Normalize(i.Definition);
        await ValidateStructureAsync(def);
        var json = JsonSerializer.Serialize(def, AnalyticsService.Json);
        await db.InTransactionAsync(async () =>
        {
            var version = await repo.UpdateStudioReportAsync(id, me.UserId, i.ReportName.Trim(), i.Description?.Trim(), json, i.IsShared, i.RowVersion)
                          ?? throw new ConflictException("Báo cáo đã được người khác sửa – tải lại để xem bản mới nhất.");
            await repo.InsertReportVersionAsync(me.TenantId, id, version, i.ReportName.Trim(), json, note ?? i.ChangeNote?.Trim(), me.UserId);
            await audit.WriteAsync("UPDATE", "rpt.Report", id, new { r.ReportName, Version = r.CurrentVersion }, new { i.ReportName, Version = version, Note = note ?? i.ChangeNote });
        });
        return await GetAsync(id);
    }

    /// <summary>Restoring writes a new version from an old snapshot (history is never rewritten); the snapshot is validated with today's rights.</summary>
    public async Task<StudioReportDetail> RestoreAsync(long id, int version, RestoreInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.Manage);
        var r = await RowAsync(id);
        var v = await repo.ReportVersionAsync(r.Id, version) ?? throw new NotFoundException("Phiên bản báo cáo", version);
        return await UpdateAsync(id, new StudioReportInput(v.ReportName, r.Description, Parse(v.DefinitionJson), r.IsShared, null, input.RowVersion),
            $"Khôi phục từ phiên bản {version}");
    }

    public async Task DeleteAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.Manage);
        var r = await RowAsync(id);
        if (r.OwnerUserId != me.UserId) throw new ForbiddenException("Chỉ người tạo được xóa báo cáo.");
        await db.InTransactionAsync(async () =>
        {
            await reports.DeleteReportAsync(id, me.UserId);
            await audit.WriteAsync("DELETE", "rpt.Report", id, new { r.ReportName, Kind = "STUDIO" }, null);
        });
    }

    public async Task<StudioReportDetail> ShareAsync(long id, IReadOnlyList<ShareInput> shares)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.Manage);
        var r = await RowAsync(id);
        if (r.OwnerUserId != me.UserId) throw new ForbiddenException("Chỉ người tạo được chia sẻ báo cáo.");
        await Sharing.ValidateAsync(reports, me.TenantId, me.UserId, shares);
        await db.InTransactionAsync(async () =>
        {
            await reports.ReplaceSharesAsync(me.TenantId, me.UserId, id, null, shares);
            await audit.WriteAsync("SHARE", "rpt.Report", id, null, shares);
        });
        return await GetAsync(id);
    }
}
