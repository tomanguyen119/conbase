using Conbase.Application.Analytics;
using Conbase.Infrastructure.Reporting;
using Conbase.Shared;
using Xunit;

namespace Conbase.Tests.Unit;

public class ReportSqlTests
{
    private static readonly DataSource Source = new(
        new DataSourceRow(1, "PROJECT", "Dự án", "rpt.vw_Project", "PRJ", "prj.project.view", "TenantId", "CompanyId", "ProjectId", 5000, true),
        [
            new DataFieldRow(1, 1, "projectCode", "ProjectCode", "Mã", "STRING", true, true, "COUNT,COUNT_DISTINCT", 1),
            new DataFieldRow(2, 1, "contractValue", "ContractValue", "Giá trị", "DECIMAL", true, false, "SUM,AVG,MIN,MAX", 2),
            new DataFieldRow(3, 1, "startDate", "StartDate", "Khởi công", "DATE", true, true, "MIN,MAX", 3),
        ]);

    private static QuerySpec Spec(QueryColumn[] cols, QueryFilter[]? filters = null, int? limit = null) => new(cols, filters, null, limit);

    [Fact]
    public void Compiles_to_parameterised_sql_with_tenant_company_and_project_scope()
    {
        var q = QueryValidator.Validate(Source, Spec(
            [new("startDate", Bucket: "MONTH"), new("contractValue", "SUM")],
            [new("projectCode", "CONTAINS", "50%_x"), new("startDate", "BETWEEN", "2026-01-01", "2026-12-31")]));
        var (sql, p) = ReportSql.Compile(q, 7, 9, [3, 4], allowNoProject: false);

        Assert.Contains("FROM [rpt].[vw_Project]", sql);
        Assert.Contains("[TenantId] = @tenantId", sql);
        Assert.Contains("[CompanyId] = @companyId", sql);
        // SQL Server 2016+: STRING_SPLIT; SQL Server 2014 (SqlCompat.Legacy, process-wide): the same list as an xml parameter
        Assert.Contains(Conbase.Infrastructure.Data.SqlCompat.Legacy ? "@projectIds.nodes(" : "STRING_SPLIT(@projectIds", sql);
        Assert.Contains("GROUP BY", sql);
        Assert.DoesNotContain("50%", sql);
        var ids = p.Get<object>("projectIds").ToString();
        Assert.Equal(Conbase.Infrastructure.Data.SqlCompat.Legacy ? "<a><i _k=\"0\">3</i><i _k=\"1\">4</i></a>" : "3,4", ids);
        Assert.Equal(1001, p.Get<int>("top"));
        Assert.Contains(p.ParameterNames, n => n.StartsWith('f'));
        Assert.Contains("%50[%][_]x%", p.ParameterNames.Select(n => p.Get<object>(n)?.ToString()));
    }

    [Theory]
    [InlineData("vw_Project")]
    [InlineData("dbo.AppUser")]
    [InlineData("rpt.vw_X]; DROP TABLE t; --")]
    [InlineData("rpt.Report")]
    public void Rejects_views_outside_the_rpt_vw_whitelist(string view) =>
        Assert.Throws<InvalidOperationException>(() => ReportSql.View(view));

    [Theory]
    [InlineData("A]B")]
    [InlineData("1abc")]
    [InlineData("a b")]
    [InlineData("a;--")]
    [InlineData("")]
    public void Rejects_unsafe_identifiers(string ident) =>
        Assert.Throws<InvalidOperationException>(() => ReportSql.Ident(ident));

    [Fact]
    public void Validator_rejects_unknown_fields_ops_and_aggregates()
    {
        Assert.Throws<ValidationException>(() => QueryValidator.Validate(Source, Spec([new("ProjectCode")])));
        Assert.Throws<ValidationException>(() => QueryValidator.Validate(Source, Spec([new("projectCode", "SUM")])));
        Assert.Throws<ValidationException>(() => QueryValidator.Validate(Source, Spec([new("startDate", "MAX", "MONTH")])));
        Assert.Throws<ValidationException>(() => QueryValidator.Validate(Source, Spec([new("contractValue", Bucket: "MONTH")])));
        Assert.Throws<ValidationException>(() => QueryValidator.Validate(Source, Spec([new("projectCode")], [new("projectCode", "GT", "a")])));
        Assert.Throws<ValidationException>(() => QueryValidator.Validate(Source, Spec([new("projectCode")], [new("contractValue", "EQ", "abc")])));
        Assert.Throws<ValidationException>(() => QueryValidator.Validate(Source, Spec([new("projectCode")], [new("startDate", "EQ", "13/01/2026")])));
        Assert.Throws<ValidationException>(() => QueryValidator.Validate(Source, Spec([new("projectCode")], [new("projectCode", "IN", Values: Enumerable.Range(0, 101).Select(i => i.ToString()).ToList())])));
        Assert.Throws<ValidationException>(() => QueryValidator.Validate(Source, Spec(Enumerable.Range(0, 21).Select(_ => new QueryColumn("projectCode")).ToArray())));
    }

    [Fact]
    public void Limit_is_capped_by_the_source_and_the_hard_limit()
    {
        Assert.Equal(5000, QueryValidator.Validate(Source, Spec([new("projectCode")], limit: 1_000_000)).Limit);
        Assert.Equal(50, QueryValidator.Validate(Source, Spec([new("projectCode")], limit: 50)).Limit);
        Assert.Equal(20, QueryValidator.Validate(Source, Spec([new("projectCode")], limit: 50), limitCap: 20).Limit);
    }
}
