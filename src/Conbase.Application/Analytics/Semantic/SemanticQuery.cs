using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Conbase.Application.Abstractions;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Analytics.Semantic;

// ------------------------------------------------------------------ request / result
/// <summary>A dimension to group by. TIME needs a bucket (YEAR, QUARTER, MONTH, DAY).</summary>
public sealed record SemanticDimensionRef(string Dimension, string? Bucket = null);
/// <summary>A filter on a dimension's key (TIME: on each source's business date). Same operators and typed values as report filters.</summary>
public sealed record SemanticFilter(string Dimension, string Op, string? Value = null, string? Value2 = null, IReadOnlyList<string>? Values = null);
/// <summary>Sort by a dimension code or a measure code.</summary>
public sealed record SemanticSort(string Key, bool Desc = false);
/// <summary>
/// A report-local formula (calculated field): same language and rules as registry formulas, evaluated after aggregation, never stored in the
/// registry. It may reference registry measures and earlier calculations; it is listed in <see cref="SemanticQuery.Measures"/> like any measure.
/// </summary>
public sealed record SemanticCalculation(string Code, string Label, string Expression, string Unit = "NUMBER", int Decimals = 2, string NullRule = "NULL");
public sealed record SemanticQuery(IReadOnlyList<string> Measures, IReadOnlyList<SemanticDimensionRef>? Dimensions = null,
    IReadOnlyList<SemanticFilter>? Filters = null, IReadOnlyList<SemanticSort>? Sort = null, int? Limit = null, bool IncludeTotals = true,
    IReadOnlyList<SemanticCalculation>? Calculations = null);

/// <param name="Kind">DIMENSION (key), LABEL (display name of the dimension key) or MEASURE.</param>
public sealed record SemanticColumn(string Key, string Kind, string Code, string Label, string DataType, string? Unit, int? Decimals, string? Bucket);
public sealed record LineageItem(string MeasureCode, string Name, string Kind, int Version, bool IsSystem, string? Description, string Unit, string NullRule,
    string? SourceCode, string? SourceName, string? Field, string? Aggregate, IReadOnlyList<string> Filters, string? Expression, string? Canonical,
    IReadOnlyList<string> BaseMeasures, IReadOnlyList<string> TimeFields, string? ScopeNote);
public sealed record SemanticResult(IReadOnlyList<SemanticColumn> Columns, IReadOnlyList<object?[]> Rows, object?[]? Totals, bool Truncated, int Limit,
    int TotalRows, IReadOnlyList<LineageItem> Lineage, IReadOnlyList<string> Warnings, int SubQueries, long DurationMs);

// ------------------------------------------------------------------ planning
/// <summary>How a dimension reaches a base measure's source: a column of the source itself, or a lookup through an approved many-to-one relationship.</summary>
public sealed record DimPath(DimensionRow Dimension, DataFieldRow? KeyField, DataFieldRow? LabelField, JoinRow? Join, DataFieldRow? JoinLeft,
    DataSource? Home, DataFieldRow? HomeKey, DataFieldRow? HomeLabel, DataFieldRow? HomeJoinRight)
{
    public bool Direct => Join is null;
}

public static class SemanticPlanner
{
    public const int MaxMeasures = 12, MaxDimensions = 6, MaxFilters = 20, MaxSubQueries = 16, DefaultLimit = 1000, MaxCalculations = 10;

    /// <summary>Report calculations as transient FORMULA measures (negative ids). Codes must not collide with the registry (active or retired).</summary>
    public static SemanticModel WithCalculations(SemanticModel m, IReadOnlyList<SemanticCalculation>? calcs, long tenantId)
    {
        if (calcs is not { Count: > 0 }) return m;
        if (calcs.Count > MaxCalculations) throw ValidationException.For("calculations", $"Tối đa {MaxCalculations} trường tính.");
        var extra = new List<MeasureRow>();
        foreach (var c in calcs)
        {
            var code = (c.Code ?? "").Trim().ToUpperInvariant();
            if (!SemanticModelService.CodeRegex().IsMatch(code)) throw ValidationException.For("calculations", $"Mã trường tính '{c.Code}' không hợp lệ (2–50 ký tự: chữ in hoa, số, _).");
            if (m.Measure(code) is not null || extra.Any(e => e.MeasureCode == code))
                throw ValidationException.For("calculations", $"Mã trường tính {code} trùng với một chỉ số đã có.");
            var label = (c.Label ?? "").Trim();
            if (label.Length is < 1 or > 100) throw ValidationException.For("calculations", $"Trường tính {code}: nhập tên (tối đa 100 ký tự).");
            var unit = (c.Unit ?? "NUMBER").Trim().ToUpperInvariant();
            if (!SemanticModelService.Units.Contains(unit)) throw ValidationException.For("calculations", $"Trường tính {code}: đơn vị không hợp lệ.");
            var nullRule = (c.NullRule ?? "NULL").Trim().ToUpperInvariant();
            if (!SemanticModelService.NullRules.Contains(nullRule)) throw ValidationException.For("calculations", $"Trường tính {code}: quy tắc giá trị trống không hợp lệ.");
            if (c.Decimals is < 0 or > 6) throw ValidationException.For("calculations", $"Trường tính {code}: số chữ số thập phân 0–6.");
            FormulaAst ast;
            try { ast = Formula.Parse(c.Expression); }
            catch (FormulaException e) { throw ValidationException.For("calculations", $"Trường tính {label}: {e.Message}"); }
            foreach (var r in ast.References)
                if (m.Measure(r) is null && extra.All(e => e.MeasureCode != r))
                    throw ValidationException.For("calculations", $"Trường tính {label} tham chiếu [{r}] không có (chỉ dùng chỉ số trong mô hình hoặc trường tính đứng trước).");
            extra.Add(new MeasureRow(-(extra.Count + 1), tenantId, code, label, "Trường tính của báo cáo", "FORMULA", null, null, null, null, c.Expression.Trim(), unit,
                (byte)c.Decimals, nullRule, null, null, null, 0, "ACTIVE", false, DateTime.UtcNow, null, ""));
        }
        return m.WithMeasures(extra);
    }

    /// <summary>Base measures behind a measure (itself when BASE), depth-limited, cycle-safe.</summary>
    public static IReadOnlyList<MeasureRow> BaseMeasures(SemanticModel m, MeasureRow x)
    {
        var result = new List<MeasureRow>();
        Collect(m, x, result, new HashSet<string>(), 0);
        return result;
    }

    private static void Collect(SemanticModel m, MeasureRow x, List<MeasureRow> acc, HashSet<string> path, int depth)
    {
        if (depth > SemanticModelService.MaxFormulaDepth) throw ValidationException.For("measures", $"Chỉ số {x.MeasureCode} lồng công thức quá sâu.");
        if (x.Kind == "BASE")
        {
            if (acc.All(a => a.Id != x.Id)) acc.Add(x);
            return;
        }
        if (!path.Add(x.MeasureCode)) throw ValidationException.For("measures", $"Công thức {x.MeasureCode} tạo vòng lặp.");
        foreach (var r in Formula.Parse(x.Expression).References)
        {
            var child = m.Measure(r) ?? throw ValidationException.For("measures", $"Công thức {x.MeasureCode} tham chiếu [{r}] không tồn tại.");
            Collect(m, child, acc, path, depth + 1);
        }
        path.Remove(x.MeasureCode);
    }

    /// <summary>Null when the dimension cannot be applied to this base measure (no binding and no approved relationship path).</summary>
    public static DimPath? Resolve(SemanticModel m, DimensionRow d, MeasureRow b)
    {
        if (b.DataSourceId is not { } sid || m.Source(sid) is not { } source) return null;
        if (m.Binding(d.Id, sid) is { } direct)
            return new DimPath(d, m.Field(direct.KeyFieldId)?.Field, direct.LabelFieldId is { } l ? m.Field(l)?.Field : null, null, null, null, null, null, null);
        // lookup: only additive aggregates survive re-aggregation over the many-to-one key
        if (d.HomeSourceId is not { } hid || hid == sid || b.Aggregate is not ("SUM" or "COUNT" or "MIN" or "MAX")) return null;
        if (m.ManyToOne(sid, hid) is not { } join || m.Binding(d.Id, hid) is not { } hb || m.Source(hid) is not { } home) return null;
        var left = m.Field(join.LeftFieldId);
        var right = m.Field(join.RightFieldId);
        if (left?.Source.Source.Id != source.Source.Id || right?.Source.Source.Id != hid) return null;
        return new DimPath(d, null, null, join, left.Value.Field, home, m.Field(hb.KeyFieldId)?.Field, hb.LabelFieldId is { } hl ? m.Field(hl)?.Field : null,
            right.Value.Field);
    }
}

/// <summary>
/// Runs a semantic query: measures × dimensions × filters. Every base measure becomes a whitelisted report query on its own source
/// (drill-across – fact sources are never joined to each other, so nothing is double-counted); results are merged on the dimension keys,
/// formulas are evaluated after aggregation, and totals come from separate queries (never by adding up ratios).
/// Each sub-query goes through <see cref="AnalyticsService.RunAsync"/>: source permission, project scope, sensitive fields and the
/// read-only principal are checked at execution time for the user who asks – never with elevated rights.
/// </summary>
public sealed class SemanticQueryService(SemanticModelService model, AnalyticsService analytics, ISemanticModelRepository repo, ICurrentUser me)
{
    public static readonly string[] Origins = ["EXPLORE", "REPORT", "WIDGET", "AI", "SCHEDULE", "EXPORT", "INSIGHT"];

    /// <summary>
    /// Checks a query without running it (used when a report / widget is saved): model rules, and that the caller may see every source and
    /// sensitive field it uses. Rights are checked again on every run – saving never grants anything.
    /// </summary>
    public async Task ValidateAsync(SemanticQuery q)
    {
        var perms = await model.EnsureReaderAsync();
        Plan plan;
        try { plan = await PlanAsync(q); }
        catch (FormulaException e) { throw ValidationException.For("measures", e.Message); }
        foreach (var b in plan.Bases)
        {
            var source = plan.Model.Source(b.DataSourceId!.Value)!;
            if (!perms.Contains(source.Source.RequiredPermission))
                throw new ForbiddenException($"Bạn không có quyền xem dữ liệu “{source.Source.DisplayName}” (chỉ số {b.DisplayName}).");
            if (b.FieldId is { } fid && plan.Model.IsSensitive(fid) && !perms.Contains(Permissions.Report.SensitiveView))
                throw new ForbiddenException($"Chỉ số {b.DisplayName} dùng dữ liệu nhạy cảm – bạn chưa được cấp quyền xem.");
        }
    }

    /// <summary>Unit of each requested measure / calculation (for chart checks), after the same validation as a run.</summary>
    public async Task<IReadOnlyDictionary<string, string>> UnitsAsync(IReadOnlyList<string> measures, IReadOnlyList<SemanticCalculation>? calcs)
    {
        var m = SemanticPlanner.WithCalculations(await model.LoadAsync(), calcs, me.TenantId);
        return measures.Select(c => (c ?? "").Trim().ToUpperInvariant()).Distinct().Select(c => m.Measure(c)).OfType<MeasureRow>()
            .ToDictionary(x => x.MeasureCode, x => x.Unit);
    }

    /// <summary>
    /// Active dimensions by which every base measure behind these measures can be grouped or filtered (directly or through an approved
    /// relationship). Dashboards use it to apply a shared / cross filter only where it is meaningful and to say so where it is not.
    /// </summary>
    public async Task<IReadOnlySet<string>> FilterableDimensionsAsync(IReadOnlyList<string> measures, IReadOnlyList<SemanticCalculation>? calcs)
    {
        var m = SemanticPlanner.WithCalculations(await model.LoadAsync(), calcs, me.TenantId);
        var bases = measures.Select(c => m.Measure((c ?? "").Trim().ToUpperInvariant())).OfType<MeasureRow>()
            .SelectMany(x => SemanticPlanner.BaseMeasures(m, x)).DistinctBy(b => b.Id).ToList();
        if (bases.Count == 0) return new HashSet<string>();
        return m.Dimensions.Where(d => d.IsActive && bases.All(b => SemanticPlanner.Resolve(m, d, b) is not null)).Select(d => d.DimensionCode).ToHashSet();
    }

    private sealed record Plan(SemanticModel Model, IReadOnlyList<MeasureRow> Requested, IReadOnlyList<MeasureRow> Bases,
        IReadOnlyList<(DimensionRow Dim, string? Bucket)> Dims, IReadOnlyList<(DimensionRow Dim, SemanticFilter Filter)> Filters,
        IReadOnlyDictionary<string, FormulaAst> Formulas);

    public async Task<SemanticResult> RunAsync(SemanticQuery q, string origin = "EXPLORE", CancellationToken ct = default)
    {
        await model.EnsureReaderAsync();
        if (!Origins.Contains(origin)) origin = "EXPLORE";
        var sw = Stopwatch.StartNew();
        var subQueries = 0;
        var hash = Hash(q);
        try
        {
            var plan = await PlanAsync(q);
            var warnings = new List<string>();
            var counter = new Counter();
            var rows = await ExecuteAsync(plan, plan.Dims, warnings, counter, ct);
            object?[]? totals = null;
            List<SemanticColumn> columns = Columns(plan);
            if (q.IncludeTotals && plan.Dims.Count > 0)
            {
                var t = await ExecuteAsync(plan, [], warnings, counter, ct);
                totals = t.Count > 0 ? Shape(plan, t[0], columns) : Shape(plan, new Merged([], []), columns);
            }
            subQueries = counter.Count;
            var shaped = rows.Select(r => Shape(plan, r, columns)).ToList();
            if (plan.Dims.Count == 0 && shaped.Count == 0) shaped.Add(Shape(plan, new Merged([], []), columns));
            Sort(shaped, columns, q.Sort, plan.Dims.Count);
            var limit = Math.Clamp(q.Limit is null or <= 0 ? SemanticPlanner.DefaultLimit : q.Limit.Value, 1, QueryValidator.HardLimit);
            var total = shaped.Count;
            var truncated = counter.Truncated || total > limit;
            if (total > limit) warnings.Add($"Chỉ hiển thị {limit:N0}/{total:N0} dòng – hãy lọc thêm.");
            NoDataWarnings(plan, shaped, totals, columns, warnings);
            var result = new SemanticResult(columns, shaped.Take(limit).ToList(), totals, truncated, limit, total, Lineage(plan), warnings.Distinct().ToList(),
                subQueries, sw.ElapsedMilliseconds);
            await LogAsync(origin, hash, q, plan, subQueries, result.Rows.Count, sw.ElapsedMilliseconds, truncated ? "TRUNCATED" : "OK", null);
            return result;
        }
        catch (Exception e) when (e is ForbiddenException or ValidationException or FormulaException or OperationCanceledException)
        {
            var outcome = e switch { ForbiddenException => "DENIED", ValidationException or FormulaException => "INVALID", _ => "TIMEOUT" };
            await LogAsync(origin, hash, q, null, subQueries, 0, sw.ElapsedMilliseconds, outcome, e.Message);
            if (e is FormulaException fe) throw ValidationException.For("measures", fe.Message);
            throw;
        }
        catch (Exception e) when (e is not AppException)
        {
            var timeout = e.Message.Contains("timeout", StringComparison.OrdinalIgnoreCase);
            await LogAsync(origin, hash, q, null, subQueries, 0, sw.ElapsedMilliseconds, timeout ? "TIMEOUT" : "ERROR", e.GetType().Name);
            if (timeout) throw new ValidationException("Truy vấn chạy quá thời gian cho phép – hãy lọc thêm hoặc bớt chỉ số.");
            throw;
        }
    }

    private sealed class Counter
    {
        public int Count;
        public bool Truncated;
    }

    // ------------------------------------------------------------------ planning
    private async Task<Plan> PlanAsync(SemanticQuery q)
    {
        var m = SemanticPlanner.WithCalculations(await model.LoadAsync(), q.Calculations, me.TenantId);
        var codes = (q.Measures ?? []).Select(c => (c ?? "").Trim().ToUpperInvariant()).ToList();
        if (codes.Count == 0) throw ValidationException.For("measures", "Chọn ít nhất một chỉ số.");
        if (codes.Count > SemanticPlanner.MaxMeasures) throw ValidationException.For("measures", $"Tối đa {SemanticPlanner.MaxMeasures} chỉ số.");
        if (codes.Distinct().Count() != codes.Count) throw ValidationException.For("measures", "Chỉ số bị chọn trùng.");
        var requested = codes.Select(c =>
        {
            var x = m.Measure(c) ?? throw ValidationException.For("measures", $"Chỉ số '{c}' không có trong mô hình.");
            if (x.Status != "ACTIVE") throw ValidationException.For("measures", $"Chỉ số {x.DisplayName} đã ngừng sử dụng.");
            return x;
        }).ToList();

        var formulas = new Dictionary<string, FormulaAst>();
        var bases = new List<MeasureRow>();
        foreach (var x in requested)
            foreach (var b in SemanticPlanner.BaseMeasures(m, x))
                if (bases.All(e => e.Id != b.Id)) bases.Add(b);
        foreach (var f in m.Measures.Where(x => x.Kind == "FORMULA"))
            if (requested.Any(r => r.MeasureCode == f.MeasureCode) || Uses(m, requested, f.MeasureCode))
                formulas[f.MeasureCode] = Formula.Parse(f.Expression);
        foreach (var b in bases)
            if (b.Status != "ACTIVE") throw ValidationException.For("measures", $"Chỉ số thành phần {b.DisplayName} đã ngừng sử dụng.");

        var dims = new List<(DimensionRow, string?)>();
        foreach (var d in q.Dimensions ?? [])
        {
            var dim = m.Dimension((d.Dimension ?? "").Trim().ToUpperInvariant()) ?? throw ValidationException.For("dimensions", $"Chiều '{d.Dimension}' không có trong mô hình.");
            if (dims.Any(x => x.Item1.Id == dim.Id)) throw ValidationException.For("dimensions", $"Chiều {dim.DisplayName} bị chọn trùng.");
            var bucket = string.IsNullOrWhiteSpace(d.Bucket) ? null : d.Bucket.Trim().ToUpperInvariant();
            if (dim.DimensionType == "TIME")
            {
                bucket ??= DateBuckets.Month;
                if (!DateBuckets.All.Contains(bucket)) throw ValidationException.For("dimensions", $"Nhóm thời gian '{d.Bucket}' không hợp lệ.");
            }
            else if (bucket is not null) throw ValidationException.For("dimensions", $"Chiều {dim.DisplayName} không nhóm theo thời gian.");
            dims.Add((dim, bucket));
        }
        if (dims.Count > SemanticPlanner.MaxDimensions) throw ValidationException.For("dimensions", $"Tối đa {SemanticPlanner.MaxDimensions} chiều.");

        var filters = new List<(DimensionRow, SemanticFilter)>();
        foreach (var f in q.Filters ?? [])
        {
            var dim = m.Dimension((f.Dimension ?? "").Trim().ToUpperInvariant()) ?? throw ValidationException.For("filters", $"Chiều lọc '{f.Dimension}' không có trong mô hình.");
            filters.Add((dim, f));
        }
        if (filters.Count > SemanticPlanner.MaxFilters) throw ValidationException.For("filters", $"Tối đa {SemanticPlanner.MaxFilters} điều kiện lọc.");

        // every base measure must honour every dimension and every filter – a filter is never silently ignored
        var problems = new List<string>();
        foreach (var b in bases)
            foreach (var d in dims.Select(x => x.Item1).Concat(filters.Select(x => x.Item1)).DistinctBy(x => x.Id))
                if (SemanticPlanner.Resolve(m, d, b) is null) problems.Add($"{b.DisplayName} × {d.DisplayName}");
        if (problems.Count > 0)
            throw ValidationException.For("dimensions", $"Không phân tích được theo chiều đã chọn (chưa có quan hệ được duyệt): {string.Join("; ", problems.Distinct().Take(6))}.");

        var groups = bases.Select(b => (b.DataSourceId, b.FilterJson)).Distinct().Count();
        if (groups > SemanticPlanner.MaxSubQueries) throw ValidationException.For("measures", "Truy vấn quá phức tạp – hãy bớt chỉ số.");
        return new Plan(m, requested, bases, dims, filters, formulas);
    }

    private static bool Uses(SemanticModel m, IEnumerable<MeasureRow> roots, string code)
    {
        var stack = new Stack<MeasureRow>(roots.Where(r => r.Kind == "FORMULA"));
        var seen = new HashSet<string>();
        while (stack.Count > 0)
        {
            var x = stack.Pop();
            if (!seen.Add(x.MeasureCode)) continue;
            foreach (var r in Formula.Parse(x.Expression).References)
            {
                if (r == code) return true;
                if (m.Measure(r) is { Kind: "FORMULA" } child) stack.Push(child);
            }
        }
        return false;
    }

    // ------------------------------------------------------------------ execution
    private sealed record Merged(object?[] Keys, string?[] Labels)
    {
        public Dictionary<string, decimal?> Values { get; } = new(StringComparer.Ordinal);
    }

    private async Task<List<Merged>> ExecuteAsync(Plan plan, IReadOnlyList<(DimensionRow Dim, string? Bucket)> dims, List<string> warnings, Counter counter,
        CancellationToken ct)
    {
        var m = plan.Model;
        var merged = new Dictionary<string, Merged>(StringComparer.Ordinal);
        var lookups = new Dictionary<string, Dictionary<string, (object?[] Keys, string?[] Labels)>?>();
        foreach (var group in plan.Bases.GroupBy(b => (b.DataSourceId, b.FilterJson)))
        {
            ct.ThrowIfCancellationRequested();
            var source = m.Source(group.Key.DataSourceId!.Value)!;
            var first = group.First();
            var paths = dims.Select(d => SemanticPlanner.Resolve(m, d.Dim, first)!).ToList();
            var filterPaths = plan.Filters.Select(f => (f.Filter, Path: SemanticPlanner.Resolve(m, f.Dim, first)!)).ToList();

            var columns = new List<QueryColumn>();
            var keyCol = new int[dims.Count];
            var labelCol = new int[dims.Count];
            var joinCols = new Dictionary<long, int>();
            for (var i = 0; i < dims.Count; i++)
            {
                var p = paths[i];
                labelCol[i] = -1;
                if (p.Direct)
                {
                    keyCol[i] = columns.Count;
                    columns.Add(new QueryColumn(p.KeyField!.FieldCode, null, dims[i].Bucket));
                    if (p.LabelField is not null && dims[i].Bucket is null)
                    {
                        labelCol[i] = columns.Count;
                        columns.Add(new QueryColumn(p.LabelField.FieldCode));
                    }
                }
                else keyCol[i] = -1;
            }
            foreach (var p in paths.Concat(filterPaths.Select(f => f.Path)).Where(p => !p.Direct))
                if (!joinCols.ContainsKey(p.Join!.Id))
                {
                    joinCols[p.Join.Id] = columns.Count;
                    columns.Add(new QueryColumn(p.JoinLeft!.FieldCode));
                }
            var measureCol = new Dictionary<string, int>();
            foreach (var b in group)
            {
                measureCol[b.MeasureCode] = columns.Count;
                columns.Add(new QueryColumn(b.FieldId is { } fid ? m.Field(fid)!.Value.Field.FieldCode : "*", b.Aggregate));
            }
            var queryFilters = SemanticModel.ParseFilters(group.Key.FilterJson).ToList();
            foreach (var (f, p) in filterPaths.Where(x => x.Path.Direct))
                queryFilters.Add(new QueryFilter(p.KeyField!.FieldCode, f.Op, f.Value, f.Value2, f.Values));

            var result = await analytics.RunAsync(source, new QuerySpec(columns, queryFilters, null, QueryValidator.HardLimit), QueryValidator.HardLimit);
            counter.Count++;
            if (result.Truncated)
            {
                counter.Truncated = true;
                warnings.Add($"Dữ liệu “{source.Source.DisplayName}” vượt {result.Limit:N0} nhóm – kết quả chưa đầy đủ, hãy lọc thêm.");
            }

            // lookups through approved many-to-one relationships (e.g. ledger → project → branch)
            var lookupByJoin = new Dictionary<long, Dictionary<string, (object?[] Keys, string?[] Labels)>?>();
            foreach (var joinId in joinCols.Keys)
            {
                var viaDims = Enumerable.Range(0, dims.Count).Where(i => !paths[i].Direct && paths[i].Join!.Id == joinId).ToList();
                var viaFilters = filterPaths.Where(f => !f.Path.Direct && f.Path.Join!.Id == joinId).ToList();
                var cacheKey = $"{joinId}|{string.Join(",", viaDims.Select(i => $"{dims[i].Dim.Id}"))}";
                if (!lookups.TryGetValue(cacheKey, out var map))
                {
                    map = await LookupAsync(paths, viaDims, viaFilters, dims.Count, warnings, counter);
                    lookups[cacheKey] = map;
                }
                lookupByJoin[joinId] = map;
            }

            foreach (var row in result.Rows)
            {
                var keys = new object?[dims.Count];
                var labels = new string?[dims.Count];
                var keep = true;
                for (var i = 0; i < dims.Count; i++)
                {
                    if (keyCol[i] >= 0)
                    {
                        keys[i] = row[keyCol[i]];
                        if (labelCol[i] >= 0) labels[i] = row[labelCol[i]]?.ToString();
                    }
                }
                foreach (var (joinId, col) in joinCols)
                {
                    var map = lookupByJoin[joinId];
                    if (map is null) continue;
                    var jk = KeyText(row[col]);
                    var hasFilter = filterPaths.Any(f => !f.Path.Direct && f.Path.Join!.Id == joinId);
                    if (!map.TryGetValue(jk, out var hit))
                    {
                        if (hasFilter) { keep = false; break; }
                        continue; // unmatched (e.g. company-level row without a project): dimension stays empty
                    }
                    for (var i = 0; i < dims.Count; i++)
                        if (!paths[i].Direct && paths[i].Join!.Id == joinId)
                        {
                            keys[i] = hit.Keys[i];
                            labels[i] = hit.Labels[i];
                        }
                }
                if (!keep) continue;
                var key = string.Join('\u001f', keys.Select(KeyText));
                if (!merged.TryGetValue(key, out var target))
                {
                    target = new Merged(keys, labels);
                    merged[key] = target;
                }
                else
                    for (var i = 0; i < dims.Count; i++)
                        target.Labels[i] ??= labels[i];
                foreach (var b in group)
                {
                    var v = ToDecimal(row[measureCol[b.MeasureCode]]);
                    target.Values[b.MeasureCode] = target.Values.TryGetValue(b.MeasureCode, out var prev) ? Combine(b.Aggregate!, prev, v) : v;
                }
            }
        }
        await FillLabelsAsync(plan, dims, merged.Values.ToList(), counter);
        return merged.Values.ToList();
    }

    /// <summary>Home-source rows: join key → dimension keys/labels. Null when there is nothing to look up (no dims, no filters).</summary>
    private async Task<Dictionary<string, (object?[] Keys, string?[] Labels)>?> LookupAsync(IReadOnlyList<DimPath> paths, IReadOnlyList<int> viaDims,
        IReadOnlyList<(SemanticFilter Filter, DimPath Path)> viaFilters, int dimCount, List<string> warnings, Counter counter)
    {
        var p0 = viaDims.Count > 0 ? paths[viaDims[0]] : viaFilters[0].Path;
        var home = p0.Home!;
        var columns = new List<QueryColumn> { new(p0.HomeJoinRight!.FieldCode) };
        var keyCol = new Dictionary<int, int>();
        var labelCol = new Dictionary<int, int>();
        foreach (var i in viaDims)
        {
            keyCol[i] = columns.Count;
            columns.Add(new QueryColumn(paths[i].HomeKey!.FieldCode));
            if (paths[i].HomeLabel is { } hl)
            {
                labelCol[i] = columns.Count;
                columns.Add(new QueryColumn(hl.FieldCode));
            }
        }
        columns.Add(new QueryColumn("*", Aggregates.Count)); // grouped → one row per distinct key combination
        var filters = viaFilters.Select(f => new QueryFilter(f.Path.HomeKey!.FieldCode, f.Filter.Op, f.Filter.Value, f.Filter.Value2, f.Filter.Values)).ToList();
        var result = await analytics.RunAsync(home, new QuerySpec(columns, filters, null, QueryValidator.HardLimit), QueryValidator.HardLimit);
        counter.Count++;
        if (result.Truncated)
        {
            counter.Truncated = true;
            warnings.Add($"Danh mục “{home.Source.DisplayName}” vượt {result.Limit:N0} dòng – kết quả chưa đầy đủ.");
        }
        var map = new Dictionary<string, (object?[], string?[])>(StringComparer.Ordinal);
        foreach (var row in result.Rows)
        {
            var keys = new object?[dimCount];
            var labels = new string?[dimCount];
            foreach (var (i, c) in keyCol) keys[i] = row[c];
            foreach (var (i, c) in labelCol) labels[i] = row[c]?.ToString();
            map[KeyText(row[0])] = (keys, labels);
        }
        return map;
    }

    /// <summary>Labels missing because a source carries only the key (e.g. payables by project code) are read from the dimension's home source.</summary>
    private async Task FillLabelsAsync(Plan plan, IReadOnlyList<(DimensionRow Dim, string? Bucket)> dims, List<Merged> rows, Counter counter)
    {
        var m = plan.Model;
        for (var i = 0; i < dims.Count; i++)
        {
            var d = dims[i].Dim;
            if (d.HomeSourceId is not { } hid || m.Binding(d.Id, hid) is not { LabelFieldId: { } lid } hb || m.Source(hid) is not { } home) continue;
            var missing = rows.Where(r => r.Labels[i] is null && r.Keys[i] is not null).Select(r => r.Keys[i]!.ToString()!).Distinct().ToList();
            if (missing.Count == 0) continue;
            var key = m.Field(hb.KeyFieldId)!.Value.Field;
            var label = m.Field(lid)!.Value.Field;
            var map = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var chunk in missing.Chunk(QueryValidator.MaxInValues))
            {
                try
                {
                    var r = await analytics.RunAsync(home, new QuerySpec([new QueryColumn(key.FieldCode), new QueryColumn(label.FieldCode), new QueryColumn("*", Aggregates.Count)],
                        [new QueryFilter(key.FieldCode, FilterOps.In, Values: chunk)], null, QueryValidator.HardLimit), QueryValidator.HardLimit);
                    counter.Count++;
                    foreach (var row in r.Rows) map[KeyText(row[0])] = row[1]?.ToString();
                }
                catch (ForbiddenException) { break; } // no right to the home source: keys are shown without names
            }
            foreach (var row in rows.Where(r => r.Labels[i] is null && r.Keys[i] is not null))
                row.Labels[i] = map.GetValueOrDefault(KeyText(row.Keys[i]));
        }
    }

    private static decimal? Combine(string aggregate, decimal? a, decimal? b) => (a, b) switch
    {
        (null, _) => b,
        (_, null) => a,
        _ => aggregate switch
        {
            "MIN" => Math.Min(a.Value, b.Value),
            "MAX" => Math.Max(a.Value, b.Value),
            _ => a + b, // SUM, COUNT (the planner refuses re-aggregation of AVG / COUNT_DISTINCT)
        },
    };

    private static decimal? ToDecimal(object? v) => v switch
    {
        null => null,
        decimal d => d,
        long l => l,
        int i => i,
        short s => s,
        byte b => b,
        double d => (decimal)d,
        float f => (decimal)f,
        bool b => b ? 1 : 0,
        _ => decimal.TryParse(v.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var x) ? x : null,
    };

    private static string KeyText(object? v) => v switch
    {
        null => "\u0000",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString() ?? "\u0000",
    };

    // ------------------------------------------------------------------ shaping
    private static List<SemanticColumn> Columns(Plan plan)
    {
        var list = new List<SemanticColumn>();
        foreach (var (dim, bucket) in plan.Dims)
        {
            var hasLabel = bucket is null && plan.Model.Bindings.Any(b => b.DimensionId == dim.Id && b.LabelFieldId is not null);
            list.Add(new SemanticColumn(dim.DimensionCode, "DIMENSION", dim.DimensionCode, dim.DisplayName + (bucket is null ? "" : $" ({BucketLabel(bucket)})"),
                dim.DimensionType == "TIME" ? "DATE" : "STRING", null, null, bucket));
            if (hasLabel) list.Add(new SemanticColumn(dim.DimensionCode + "__label", "LABEL", dim.DimensionCode, $"Tên {dim.DisplayName.ToLowerInvariant()}", "STRING", null, null, null));
        }
        foreach (var x in plan.Requested)
            list.Add(new SemanticColumn(x.MeasureCode, "MEASURE", x.MeasureCode, x.DisplayName, x.Unit == "MONEY" ? "MONEY" : "NUMBER", x.Unit, x.DecimalPlaces, null));
        return list;
    }

    private static string BucketLabel(string b) => b switch { "YEAR" => "năm", "QUARTER" => "quý", "MONTH" => "tháng", _ => "ngày" };

    private static object?[] Shape(Plan plan, Merged r, IReadOnlyList<SemanticColumn> columns)
    {
        var row = new object?[columns.Count];
        var cache = new Dictionary<string, decimal?>(StringComparer.Ordinal);
        for (var c = 0; c < columns.Count; c++)
        {
            var col = columns[c];
            var dimIndex = plan.Dims.Select((d, i) => (d, i)).FirstOrDefault(x => x.d.Dim.DimensionCode == col.Code).i;
            row[c] = col.Kind switch
            {
                "DIMENSION" => r.Keys.Length > dimIndex ? r.Keys[dimIndex] : null,
                "LABEL" => r.Labels.Length > dimIndex ? r.Labels[dimIndex] : null,
                _ => Value(plan, col.Code, r, cache, 0),
            };
        }
        return row;
    }

    /// <summary>Base value with its null rule, or the formula evaluated on this row's base values. Formula results are rounded to 6 decimals.</summary>
    private static decimal? Value(Plan plan, string code, Merged r, Dictionary<string, decimal?> cache, int depth)
    {
        if (cache.TryGetValue(code, out var hit)) return hit;
        var x = plan.Model.Measure(code)!;
        decimal? v;
        if (x.Kind == "BASE")
            v = r.Values.TryGetValue(code, out var raw) && raw is not null ? raw : x.NullRule == "ZERO" ? 0m : null;
        else
        {
            var ast = plan.Formulas.TryGetValue(code, out var a) ? a : Formula.Parse(x.Expression);
            v = depth > SemanticModelService.MaxFormulaDepth ? null : Formula.Evaluate(ast, c => Value(plan, c, r, cache, depth + 1));
            if (v is not null) v = Math.Round(v.Value, 6, MidpointRounding.AwayFromZero);
            else if (x.NullRule == "ZERO") v = 0m;
        }
        cache[code] = v;
        return v;
    }

    private static void Sort(List<object?[]> rows, IReadOnlyList<SemanticColumn> columns, IReadOnlyList<SemanticSort>? sort, int dimCount)
    {
        var keys = (sort ?? []).Take(5)
            .Select(s => (Index: columns.ToList().FindIndex(c => c.Kind != "LABEL" && c.Key.Equals((s.Key ?? "").Trim(), StringComparison.OrdinalIgnoreCase)), s.Desc))
            .Where(k => k.Index >= 0).ToList();
        if (keys.Count == 0) keys = columns.Select((c, i) => (i, c)).Where(x => x.c.Kind == "DIMENSION").Select(x => (x.i, false)).ToList();
        if (keys.Count == 0) return;
        rows.Sort((a, b) =>
        {
            foreach (var (i, desc) in keys)
            {
                var cmp = CompareValues(a[i], b[i]);
                if (cmp != 0) return desc ? -cmp : cmp;
            }
            return 0;
        });
    }

    /// <summary>Nulls last in both directions is not needed; nulls sort first ascending, consistently.</summary>
    private static int CompareValues(object? a, object? b)
    {
        if (a is null) return b is null ? 0 : -1;
        if (b is null) return 1;
        var da = ToDecimal(a);
        var db = ToDecimal(b);
        if (a is not string && b is not string && da is not null && db is not null) return da.Value.CompareTo(db.Value);
        return string.Compare(a.ToString(), b.ToString(), StringComparison.CurrentCulture);
    }

    private static void NoDataWarnings(Plan plan, List<object?[]> rows, object?[]? totals, IReadOnlyList<SemanticColumn> columns, List<string> warnings)
    {
        var check = totals is not null ? [totals] : rows;
        for (var c = 0; c < columns.Count; c++)
        {
            if (columns[c].Kind != "MEASURE") continue;
            var x = plan.Model.Measure(columns[c].Code)!;
            var bases = SemanticPlanner.BaseMeasures(plan.Model, x);
            if (check.All(r => r[c] is null))
                warnings.Add(x.Kind == "FORMULA"
                    ? $"“{x.DisplayName}” không tính được: thiếu dữ liệu hoặc mẫu số bằng 0 ({string.Join(", ", bases.Select(b => b.DisplayName))})."
                    : $"Chưa có dữ liệu cho “{x.DisplayName}” trong phạm vi bạn được xem.");
            else if (x.Kind == "BASE" && x.NullRule == "ZERO" && check.All(r => r[c] is 0m))
                warnings.Add($"“{x.DisplayName}” bằng 0 – chưa phát sinh dữ liệu trong phạm vi đã lọc.");
            else if (x.Kind == "FORMULA" && totals?[c] is not null && rows.Count(r => r[c] is null) is var missing and > 0)
                warnings.Add($"Dòng tổng của “{x.DisplayName}” tính trên tổng các thành phần, gồm cả {missing}/{rows.Count} dòng không tính được ở cấp chi tiết " +
                             "(thiếu mẫu số) – hãy đọc tổng cùng với chi tiết.");
        }
        var timeDim = plan.Dims.FirstOrDefault(d => d.Dim.DimensionType == "TIME").Dim ?? plan.Filters.FirstOrDefault(f => f.Dim.DimensionType == "TIME").Dim;
        if (timeDim is not null)
        {
            var notes = plan.Bases.Select(b => b.DataSourceId).Distinct()
                .Select(sid => plan.Model.Bindings.FirstOrDefault(x => x.DimensionId == timeDim.Id && x.DataSourceId == sid))
                .OfType<BindingRow>().Select(b => $"{plan.Model.Source(b.DataSourceId)?.Source.DisplayName}: {b.Note ?? plan.Model.Field(b.KeyFieldId)?.Field.DisplayName}")
                .Distinct().ToList();
            if (notes.Count > 1) warnings.Add($"Thời gian lấy theo ngày nghiệp vụ của từng nguồn – {string.Join("; ", notes)}.");
        }
    }

    private static IReadOnlyList<LineageItem> Lineage(Plan plan)
    {
        var m = plan.Model;
        var all = plan.Requested.Concat(plan.Bases).Concat(m.Measures.Where(x => plan.Formulas.ContainsKey(x.MeasureCode))).DistinctBy(x => x.Id).ToList();
        return all.Select(x =>
        {
            var src = x.DataSourceId is { } sid ? m.Source(sid) : null;
            var field = x.FieldId is { } fid ? m.Field(fid)?.Field : null;
            var filters = SemanticModel.ParseFilters(x.FilterJson).Select(f => FilterText(src, f)).ToList();
            var bases = x.Kind == "FORMULA" ? SemanticPlanner.BaseMeasures(m, x).Select(b => b.MeasureCode).ToList() : [];
            var time = (x.Kind == "BASE" ? [x] : SemanticPlanner.BaseMeasures(m, x))
                .Select(b => m.Dimensions.FirstOrDefault(d => d.DimensionType == "TIME") is { } t && b.DataSourceId is { } s ? m.Binding(t.Id, s) : null)
                .OfType<BindingRow>().Select(b => b.Note ?? m.Field(b.KeyFieldId)?.Field.DisplayName ?? "").Distinct().ToList();
            return new LineageItem(x.MeasureCode, x.DisplayName, x.Kind, x.Version, x.IsSystem, x.Description, x.Unit, x.NullRule, src?.Source.SourceCode,
                src?.Source.DisplayName, field?.DisplayName ?? (x.Kind == "BASE" ? "Số dòng" : null), x.Aggregate, filters, x.Expression,
                plan.Formulas.TryGetValue(x.MeasureCode, out var ast) ? ast.Canonical : null, bases, time, x.ScopeNote);
        }).ToList();
    }

    private static string FilterText(DataSource? src, QueryFilter f)
    {
        var name = src?.Fields.FirstOrDefault(x => x.FieldCode == f.Field)?.DisplayName ?? f.Field;
        var value = f.Values is { Count: > 0 } ? string.Join(", ", f.Values) : f.Value2 is not null ? $"{f.Value} – {f.Value2}" : f.Value;
        var op = f.Op switch
        {
            FilterOps.Eq => "=", FilterOps.Ne => "≠", FilterOps.Gt => ">", FilterOps.Gte => "≥", FilterOps.Lt => "<", FilterOps.Lte => "≤",
            FilterOps.In => "thuộc", FilterOps.NotIn => "không thuộc", FilterOps.Between => "trong khoảng", _ => f.Op,
        };
        return $"{name} {op} {value}".Trim();
    }

    // ------------------------------------------------------------------ audit trail of executions
    private static string Hash(SemanticQuery q) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(q, AnalyticsService.Json))));

    private async Task LogAsync(string origin, string hash, SemanticQuery q, Plan? plan, int subQueries, int rows, long ms, string outcome, string? error)
    {
        static string? Cut(string? s, int n) => s is null ? null : s.Length <= n ? s : s[..n];
        var sources = plan is null ? null : string.Join(",", plan.Bases.Select(b => plan.Model.Source(b.DataSourceId!.Value)?.Source.SourceCode).Distinct());
        await repo.WriteQueryLogAsync(new QueryLogEntry(me.TenantId, me.CompanyId, me.UserId, origin, hash,
            Cut(string.Join(",", q.Measures ?? []), 1000), Cut(string.Join(",", (q.Dimensions ?? []).Select(d => d.Bucket is null ? d.Dimension : $"{d.Dimension}:{d.Bucket}")), 500),
            Cut(sources, 500), subQueries, rows, (int)Math.Min(ms, int.MaxValue), outcome, Cut(error, 500)));
    }
}
