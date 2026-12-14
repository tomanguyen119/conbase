using System.Globalization;
using Conbase.Application.Abstractions;
using Conbase.Shared;

namespace Conbase.Application.Analytics;

// ------------------------------------------------------------------ catalogue (rpt.DataSource / rpt.DataSourceField, managed by migrations)
public sealed record DataSourceRow(long Id, string SourceCode, string DisplayName, string ViewName, string ModuleCode, string RequiredPermission,
    string TenantColumn, string? CompanyColumn, string? ProjectColumn, int MaxRows, bool IsActive);

public sealed record DataFieldRow(long Id, long DataSourceId, string FieldCode, string ColumnName, string DisplayName, string DataType,
    bool IsFilterable, bool IsGroupable, string AllowedAggregates, int SortOrder)
{
    public IReadOnlyList<string> Aggregates => AllowedAggregates.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

public sealed record DataSource(DataSourceRow Source, IReadOnlyList<DataFieldRow> Fields);

public sealed record FieldDto(string FieldCode, string DisplayName, string DataType, bool Filterable, bool Groupable, IReadOnlyList<string> Aggregates,
    bool Sensitive = false);

/// <param name="Accessible">The caller holds the source's required permission; otherwise the source is listed but cannot be run.</param>
/// <param name="ViewName">Only for holders of rpt.datasource.manage.</param>
public sealed record DataSourceDto(string SourceCode, string DisplayName, string ModuleCode, bool Accessible, IReadOnlyList<FieldDto> Fields,
    string? ViewName, string? RequiredPermission, int MaxRows);

// ------------------------------------------------------------------ query specification (JSON, stored in rpt.Report / rpt.Widget QueryJson)
public static class Aggregates
{
    public const string Sum = "SUM", Avg = "AVG", Min = "MIN", Max = "MAX", Count = "COUNT", CountDistinct = "COUNT_DISTINCT";
    public static readonly string[] All = [Sum, Avg, Min, Max, Count, CountDistinct];
}

public static class DateBuckets
{
    public const string Day = "DAY", Month = "MONTH", Quarter = "QUARTER", Year = "YEAR";
    public static readonly string[] All = [Day, Month, Quarter, Year];
}

public static class FilterOps
{
    public const string Eq = "EQ", Ne = "NE", Gt = "GT", Gte = "GTE", Lt = "LT", Lte = "LTE", In = "IN", NotIn = "NOT_IN", Contains = "CONTAINS",
        StartsWith = "STARTS_WITH", Between = "BETWEEN", IsNull = "IS_NULL", NotNull = "NOT_NULL", LastDays = "LAST_DAYS", ThisMonth = "THIS_MONTH", ThisYear = "THIS_YEAR";

    public static IReadOnlyList<string> For(string dataType) => dataType switch
    {
        "STRING" => [Eq, Ne, In, NotIn, Contains, StartsWith, IsNull, NotNull],
        "NUMBER" or "MONEY" => [Eq, Ne, Gt, Gte, Lt, Lte, Between, In, IsNull, NotNull],
        "DATE" or "DATETIME" => [Eq, Gt, Gte, Lt, Lte, Between, LastDays, ThisMonth, ThisYear, IsNull, NotNull],
        "BOOL" => [Eq, Ne],
        _ => [],
    };
}

/// <summary>"*" with COUNT counts rows. Bucket groups a DATE field by day / month / quarter / year.</summary>
public sealed record QueryColumn(string Field, string? Aggregate = null, string? Bucket = null, string? Label = null);
public sealed record QueryFilter(string Field, string Op, string? Value = null, string? Value2 = null, IReadOnlyList<string>? Values = null);
/// <summary>Sort by output column position (0-based) so aggregated columns can be sorted too.</summary>
public sealed record QuerySort(int Column, bool Desc = false);

public sealed record QuerySpec(IReadOnlyList<QueryColumn> Columns, IReadOnlyList<QueryFilter>? Filters = null, IReadOnlyList<QuerySort>? Sort = null, int? Limit = null);

public sealed record ResultColumn(string Key, string Field, string Label, string DataType, string? Aggregate, string? Bucket);
public sealed record QueryResult(IReadOnlyList<ResultColumn> Columns, IReadOnlyList<object?[]> Rows, bool Truncated, int Limit);

/// <summary>A filter after validation: the value is already parsed to its CLR type (always sent as a SQL parameter, never concatenated).</summary>
public sealed record BoundFilter(DataFieldRow Field, string Op, object? Value, object? Value2, IReadOnlyList<object> Values);
public sealed record BoundColumn(DataFieldRow? Field, string? Aggregate, string? Bucket, ResultColumn Output);

/// <summary>A query that passed every whitelist check: only catalogue fields, allowed aggregates / groupings / operators, typed values.</summary>
public sealed record ValidatedQuery(DataSource Source, IReadOnlyList<BoundColumn> Columns, IReadOnlyList<BoundFilter> Filters, IReadOnlyList<QuerySort> Sort,
    bool Grouped, int Limit);

public sealed record ReportScope(long TenantId, long CompanyId, long UserId, ProjectScope Projects);

/// <summary>Compiles a validated query to parameterized SQL over the source's view and runs it under a read-only principal.</summary>
public interface IReportEngine
{
    Task<IReadOnlyList<DataSource>> SourcesAsync();
    Task<QueryResult> ExecuteAsync(ValidatedQuery query, ReportScope scope, CancellationToken ct = default);
}

/// <summary>
/// Whitelist validation of a report query. Every identifier must come from the catalogue; there is no free text that reaches SQL
/// except filter VALUES, which are parsed to typed parameters. Anything unknown is rejected (400), never ignored.
/// </summary>
public static class QueryValidator
{
    public const int MaxColumns = 20, MaxFilters = 20, MaxInValues = 100, DefaultLimit = 1000, HardLimit = 10_000, MaxStringValue = 500;

    public static ValidatedQuery Validate(DataSource source, QuerySpec? spec, int? limitCap = null)
    {
        if (spec?.Columns is null || spec.Columns.Count == 0) throw ValidationException.For("columns", "Chọn ít nhất một cột.");
        if (spec.Columns.Count > MaxColumns) throw ValidationException.For("columns", $"Tối đa {MaxColumns} cột.");
        var filters = spec.Filters ?? [];
        if (filters.Count > MaxFilters) throw ValidationException.For("filters", $"Tối đa {MaxFilters} điều kiện lọc.");
        var byCode = source.Fields.ToDictionary(f => f.FieldCode, StringComparer.Ordinal);

        var columns = new List<BoundColumn>();
        for (var i = 0; i < spec.Columns.Count; i++)
        {
            var c = spec.Columns[i];
            var agg = string.IsNullOrWhiteSpace(c.Aggregate) ? null : c.Aggregate.Trim().ToUpperInvariant();
            var bucket = string.IsNullOrWhiteSpace(c.Bucket) ? null : c.Bucket.Trim().ToUpperInvariant();
            if (agg is not null && !Aggregates.All.Contains(agg)) throw ValidationException.For($"columns[{i}].aggregate", $"Phép tổng hợp '{c.Aggregate}' không hợp lệ.");
            if (c.Field == "*")
            {
                if (agg != Aggregates.Count || bucket is not null) throw ValidationException.For($"columns[{i}]", "Chỉ dùng '*' với phép đếm (COUNT).");
                columns.Add(new BoundColumn(null, agg, null, new ResultColumn($"c{i}", "*", Label(c.Label, "Số dòng"), "NUMBER", agg, null)));
                continue;
            }
            if (!byCode.TryGetValue(c.Field ?? "", out var f)) throw ValidationException.For($"columns[{i}].field", $"Trường '{c.Field}' không có trong nguồn dữ liệu.");
            if (agg is not null && !f.Aggregates.Contains(agg)) throw ValidationException.For($"columns[{i}].aggregate", $"Trường '{f.DisplayName}' không cho phép {agg}.");
            if (bucket is not null)
            {
                if (!DateBuckets.All.Contains(bucket)) throw ValidationException.For($"columns[{i}].bucket", $"Nhóm thời gian '{c.Bucket}' không hợp lệ.");
                if (f.DataType is not ("DATE" or "DATETIME")) throw ValidationException.For($"columns[{i}].bucket", "Chỉ nhóm theo thời gian cho trường ngày.");
                if (agg is not null) throw ValidationException.For($"columns[{i}]", "Không dùng đồng thời nhóm thời gian và phép tổng hợp.");
            }
            var type = agg switch
            {
                Aggregates.Count or Aggregates.CountDistinct => "NUMBER",
                Aggregates.Avg => f.DataType == "MONEY" ? "MONEY" : "NUMBER",
                _ => bucket is not null ? "DATE" : f.DataType,
            };
            var label = Label(c.Label, agg is null ? f.DisplayName : $"{AggLabel(agg)} {f.DisplayName}".Trim());
            columns.Add(new BoundColumn(f, agg, bucket, new ResultColumn($"c{i}", f.FieldCode, label, type, agg, bucket)));
        }

        var grouped = columns.Any(c => c.Aggregate is not null);
        if (grouped)
            foreach (var c in columns.Where(c => c.Aggregate is null))
                if (!c.Field!.IsGroupable) throw ValidationException.For("columns", $"Không nhóm theo trường '{c.Field.DisplayName}' – hãy chọn phép tổng hợp cho trường này.");

        var bound = filters.Select((f, i) => Bind(byCode, f, i)).ToList();

        var sort = (spec.Sort ?? []).Take(5).ToList();
        foreach (var s in sort)
            if (s.Column < 0 || s.Column >= columns.Count) throw ValidationException.For("sort", "Cột sắp xếp không hợp lệ.");

        var cap = Math.Min(Math.Min(limitCap ?? HardLimit, source.Source.MaxRows), HardLimit);
        var limit = spec.Limit is null or <= 0 ? Math.Min(DefaultLimit, cap) : Math.Min(spec.Limit.Value, cap);
        return new ValidatedQuery(source, columns, bound, sort, grouped, limit);
    }

    private static string Label(string? given, string fallback)
    {
        var l = given?.Trim();
        return string.IsNullOrEmpty(l) ? fallback : l.Length > 100 ? l[..100] : l;
    }

    private static string AggLabel(string agg) => agg switch
    {
        Aggregates.Sum => "Tổng", Aggregates.Avg => "Trung bình", Aggregates.Min => "Nhỏ nhất", Aggregates.Max => "Lớn nhất",
        Aggregates.Count => "Số lượng", Aggregates.CountDistinct => "Số lượng khác nhau", _ => "",
    };

    private static BoundFilter Bind(IReadOnlyDictionary<string, DataFieldRow> byCode, QueryFilter f, int i)
    {
        var key = $"filters[{i}]";
        if (!byCode.TryGetValue(f.Field ?? "", out var field)) throw ValidationException.For($"{key}.field", $"Trường lọc '{f.Field}' không có trong nguồn dữ liệu.");
        if (!field.IsFilterable) throw ValidationException.For($"{key}.field", $"Không lọc theo trường '{field.DisplayName}'.");
        var op = (f.Op ?? "").Trim().ToUpperInvariant();
        if (!FilterOps.For(field.DataType).Contains(op)) throw ValidationException.For($"{key}.op", $"Phép so sánh '{f.Op}' không dùng được cho trường '{field.DisplayName}'.");
        switch (op)
        {
            case FilterOps.IsNull or FilterOps.NotNull or FilterOps.ThisMonth or FilterOps.ThisYear:
                return new BoundFilter(field, op, null, null, []);
            case FilterOps.LastDays:
                if (!int.TryParse(f.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var days) || days < 1 || days > 3660)
                    throw ValidationException.For($"{key}.value", "Số ngày từ 1 đến 3660.");
                return new BoundFilter(field, op, days, null, []);
            case FilterOps.In or FilterOps.NotIn:
                var values = (f.Values ?? []).Where(v => v is not null).ToList();
                if (values.Count == 0 || values.Count > MaxInValues) throw ValidationException.For($"{key}.values", $"Danh sách giá trị từ 1 đến {MaxInValues} phần tử.");
                return new BoundFilter(field, op, null, null, values.Select(v => Parse(field, v, $"{key}.values")).ToList());
            case FilterOps.Between:
                return new BoundFilter(field, op, Parse(field, f.Value, $"{key}.value"), Parse(field, f.Value2, $"{key}.value2"), []);
            case FilterOps.Contains or FilterOps.StartsWith:
                var text = (string)Parse(field, f.Value, $"{key}.value");
                var escaped = text.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");
                return new BoundFilter(field, op, op == FilterOps.Contains ? $"%{escaped}%" : $"{escaped}%", null, []);
            default:
                return new BoundFilter(field, op, Parse(field, f.Value, $"{key}.value"), null, []);
        }
    }

    private static object Parse(DataFieldRow field, string? raw, string key)
    {
        if (raw is null) throw ValidationException.For(key, $"Nhập giá trị lọc cho '{field.DisplayName}'.");
        switch (field.DataType)
        {
            case "STRING":
                if (raw.Length > MaxStringValue) throw ValidationException.For(key, $"Giá trị tối đa {MaxStringValue} ký tự.");
                return raw;
            case "NUMBER" or "MONEY":
                if (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var d)) return d;
                throw ValidationException.For(key, $"'{raw}' không phải là số.");
            case "DATE":
                if (DateOnly.TryParseExact(raw, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return date.ToDateTime(TimeOnly.MinValue);
                throw ValidationException.For(key, $"'{raw}' không phải ngày (yyyy-MM-dd).");
            case "DATETIME":
                if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt)) return dt;
                throw ValidationException.For(key, $"'{raw}' không phải thời điểm hợp lệ.");
            case "BOOL":
                if (bool.TryParse(raw, out var b)) return b;
                if (raw is "1" or "0") return raw == "1";
                throw ValidationException.For(key, $"'{raw}' không phải true/false.");
            default:
                throw ValidationException.For(key, "Kiểu dữ liệu không hỗ trợ lọc.");
        }
    }
}
