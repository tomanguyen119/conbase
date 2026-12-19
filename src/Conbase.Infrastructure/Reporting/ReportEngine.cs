using System.Data;
using System.Text;
using System.Text.RegularExpressions;
using Conbase.Application.Abstractions;
using Conbase.Application.Analytics;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Caching.Memory;

namespace Conbase.Infrastructure.Reporting;

/// <summary>
/// SQL generation for a <see cref="ValidatedQuery"/>. The only identifiers emitted are the catalogue's view and column names, re-checked
/// against a strict pattern and bracket-quoted; every value is a parameter. Tenant, company and project scope are always added.
/// </summary>
public static partial class ReportSql
{
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]{0,127}\z")] private static partial Regex IdentifierRegex();
    [GeneratedRegex("^rpt\\.vw_[A-Za-z0-9_]{1,120}$")] private static partial Regex ViewRegex();

    public const string ReaderUser = "conbase_report_reader";

    public static string Ident(string name) =>
        IdentifierRegex().IsMatch(name) ? $"[{name}]" : throw new InvalidOperationException($"Catalogue identifier '{name}' is not allowed.");

    public static string View(string name) =>
        ViewRegex().IsMatch(name) ? $"[rpt].[{name[4..]}]" : throw new InvalidOperationException($"Catalogue view '{name}' is not allowed.");

    /// <param name="projectIds">null = every project of the company (scope ALL); otherwise the projects the caller may see.</param>
    /// <param name="allowNoProject">Rows without a project (company-level documents) need company-wide scope.</param>
    public static (string Sql, DynamicParameters Parameters) Compile(ValidatedQuery q, long tenantId, long companyId, IReadOnlyCollection<long>? projectIds, bool allowNoProject)
    {
        var s = q.Source.Source;
        var p = new DynamicParameters();
        var select = new List<string>();
        var groupBy = new List<string>();
        foreach (var c in q.Columns)
        {
            string expr;
            if (c.Field is null) expr = "COUNT_BIG(*)";
            else
            {
                var col = $"v.{Ident(c.Field.ColumnName)}";
                var baseExpr = c.Bucket switch
                {
                    DateBuckets.Year => $"DATEFROMPARTS(YEAR({col}), 1, 1)",
                    DateBuckets.Quarter => $"DATEFROMPARTS(YEAR({col}), (DATEPART(quarter, {col}) - 1) * 3 + 1, 1)",
                    DateBuckets.Month => $"DATEFROMPARTS(YEAR({col}), MONTH({col}), 1)",
                    DateBuckets.Day => $"CAST({col} AS date)",
                    _ => col,
                };
                expr = c.Aggregate switch
                {
                    Aggregates.Sum => $"SUM({baseExpr})",
                    Aggregates.Avg => $"AVG(CAST({baseExpr} AS decimal(19,4)))",
                    Aggregates.Min => $"MIN({baseExpr})",
                    Aggregates.Max => $"MAX({baseExpr})",
                    Aggregates.Count => $"COUNT_BIG({baseExpr})",
                    Aggregates.CountDistinct => $"COUNT_BIG(DISTINCT {baseExpr})",
                    _ => baseExpr,
                };
                if (q.Grouped && c.Aggregate is null) groupBy.Add(baseExpr);
            }
            select.Add($"{expr} AS {Ident(c.Output.Key)}");
        }

        var where = new List<string> { $"v.{Ident(s.TenantColumn)} = @tenantId" };
        p.Add("tenantId", tenantId);
        if (s.CompanyColumn is not null)
        {
            where.Add($"v.{Ident(s.CompanyColumn)} = @companyId");
            p.Add("companyId", companyId);
        }
        if (s.ProjectColumn is not null)
        {
            var pc = $"v.{Ident(s.ProjectColumn)}";
            var withProject = projectIds is null ? $"{pc} IS NOT NULL"
                : projectIds.Count == 0 ? "1 = 0"
                : $"{pc} IN (SELECT CAST(s.value AS bigint) FROM {SqlCompat.SplitCsv("@projectIds")} s)";
            if (projectIds is { Count: > 0 }) p.Add("projectIds", SqlCompat.Csv(string.Join(',', projectIds)));   // nvarchar(max) / xml
            where.Add(allowNoProject ? $"({pc} IS NULL OR {withProject})" : $"({withProject})");
        }

        for (var i = 0; i < q.Filters.Count; i++)
        {
            var f = q.Filters[i];
            var col = $"v.{Ident(f.Field.ColumnName)}";
            var name = $"f{i}";
            string Param(object? value, string n) { p.Add(n, value); return "@" + n; }
            where.Add(f.Op switch
            {
                FilterOps.Eq => $"{col} = {Param(f.Value, name)}",
                FilterOps.Ne => $"({col} <> {Param(f.Value, name)} OR {col} IS NULL)",
                FilterOps.Gt => $"{col} > {Param(f.Value, name)}",
                FilterOps.Gte => $"{col} >= {Param(f.Value, name)}",
                FilterOps.Lt => $"{col} < {Param(f.Value, name)}",
                FilterOps.Lte => $"{col} <= {Param(f.Value, name)}",
                FilterOps.Between => $"{col} BETWEEN {Param(f.Value, name)} AND {Param(f.Value2, name + "b")}",
                FilterOps.In => $"{col} IN {Param(f.Values, name)}",
                FilterOps.NotIn => $"({col} NOT IN {Param(f.Values, name)} OR {col} IS NULL)",
                FilterOps.Contains or FilterOps.StartsWith => $"{col} LIKE {Param(f.Value, name)}",
                FilterOps.IsNull => $"{col} IS NULL",
                FilterOps.NotNull => $"{col} IS NOT NULL",
                FilterOps.LastDays => $"{col} >= DATEADD(day, -{Param(f.Value, name)}, CAST(SYSDATETIME() AS date))",
                FilterOps.ThisMonth => $"{col} >= DATEFROMPARTS(YEAR(SYSDATETIME()), MONTH(SYSDATETIME()), 1) AND {col} < DATEADD(month, 1, DATEFROMPARTS(YEAR(SYSDATETIME()), MONTH(SYSDATETIME()), 1))",
                FilterOps.ThisYear => $"{col} >= DATEFROMPARTS(YEAR(SYSDATETIME()), 1, 1) AND {col} < DATEFROMPARTS(YEAR(SYSDATETIME()) + 1, 1, 1)",
                _ => throw new InvalidOperationException($"Operator {f.Op} not compiled."),
            });
        }

        var order = q.Sort.Count > 0
            ? string.Join(", ", q.Sort.Select(x => $"{Ident(q.Columns[x.Column].Output.Key)} {(x.Desc ? "DESC" : "ASC")}"))
            : q.Grouped && groupBy.Count > 0 ? string.Join(", ", groupBy) : Ident(q.Columns[0].Output.Key);
        p.Add("top", q.Limit + 1);

        var sql = new StringBuilder()
            .Append("SELECT TOP (@top) ").AppendJoin(", ", select)
            .Append(" FROM ").Append(View(s.ViewName)).Append(" v")
            .Append(" WHERE ").AppendJoin(" AND ", where);
        if (groupBy.Count > 0) sql.Append(" GROUP BY ").AppendJoin(", ", groupBy);
        sql.Append(" ORDER BY ").Append(order);
        return (sql.ToString(), p);
    }
}

public sealed class ReportEngine(IDbSession db, DatabaseOptions options, IMemoryCache cache) : RepositoryBase(db), IReportEngine
{
    private const string CacheKey = "rpt:catalogue";

    /// <summary>The catalogue only changes through migrations; cached for a few minutes.</summary>
    public async Task<IReadOnlyList<DataSource>> SourcesAsync()
    {
        if (cache.TryGetValue(CacheKey, out IReadOnlyList<DataSource>? hit) && hit is not null) return hit;
        var sources = (await QueryAsync<DataSourceRow>("""
            SELECT Id, SourceCode, DisplayName, ViewName, ModuleCode, RequiredPermission, TenantColumn, CompanyColumn, ProjectColumn, MaxRows, IsActive
            FROM rpt.DataSource WHERE IsActive = 1 ORDER BY DisplayName
            """)).ToList();
        var fields = (await QueryAsync<DataFieldRow>("""
            SELECT Id, DataSourceId, FieldCode, ColumnName, DisplayName, DataType, IsFilterable, IsGroupable, AllowedAggregates, SortOrder
            FROM rpt.DataSourceField ORDER BY DataSourceId, SortOrder, Id
            """)).ToLookup(f => f.DataSourceId);
        IReadOnlyList<DataSource> list = sources.Select(s => new DataSource(s, fields[s.Id].ToList())).ToList();
        cache.Set(CacheKey, list, TimeSpan.FromMinutes(5));
        return list;
    }

    public async Task<QueryResult> ExecuteAsync(ValidatedQuery query, ReportScope scope, CancellationToken ct = default)
    {
        // project visibility is resolved with the normal session (the report principal cannot read prj.*)
        IReadOnlyCollection<long>? projectIds = null;
        var ps = scope.Projects;
        var allowNoProject = ps.All || ps.CompanyIds.Contains(scope.CompanyId);
        if (!ps.All)
            projectIds = (await QueryAsync<long>($"""
                SELECT p.Id FROM prj.Project p WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND p.IsDeleted = 0 AND {ScopeSql.ProjectPredicate}
                """, ScopeSql.Params(ps, scope.UserId, new { tenantId = scope.TenantId, companyId = scope.CompanyId }))).ToList();

        var (sql, parameters) = ReportSql.Compile(query, scope.TenantId, scope.CompanyId, projectIds, allowNoProject);
        // Dedicated connection + read-only principal: the query can only SELECT rpt.vw_* views, whatever it contains.
        var batch = $"""
            EXECUTE AS USER = N'{ReportSql.ReaderUser}';
            BEGIN TRY
            {sql};
            END TRY
            BEGIN CATCH
                REVERT;
                THROW;
            END CATCH
            REVERT;
            """;
        await using var conn = new SqlConnection(options.ConnectionString);
        await conn.OpenAsync(ct);
        var rows = new List<object?[]>();
        await using (var reader = await conn.ExecuteReaderAsync(new CommandDefinition(batch, parameters, commandTimeout: 30, cancellationToken: ct)))
        {
            var n = query.Columns.Count;
            while (await reader.ReadAsync(ct))
            {
                var row = new object?[n];
                for (var i = 0; i < n; i++)
                {
                    var v = reader.IsDBNull(i) ? null : reader.GetValue(i);
                    row[i] = v switch
                    {
                        DateTime d when query.Columns[i].Output.DataType == "DATE" => d.ToString("yyyy-MM-dd"),
                        DateTime d => d.ToString("yyyy-MM-ddTHH:mm:ss"),
                        _ => v,
                    };
                }
                rows.Add(row);
            }
        }
        var truncated = rows.Count > query.Limit;
        if (truncated) rows.RemoveAt(rows.Count - 1);
        return new QueryResult(query.Columns.Select(c => c.Output).ToList(), rows, truncated, query.Limit);
    }
}
