using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Conbase.Infrastructure.Data;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>
/// SQL Server 2014 support: every migration batch is runnable after <see cref="LegacyMigrationRewriter"/>, and JSON lists convert to the XML the
/// legacy statements read. (SqlCompat.Legacy itself is process-wide, so the statements are exercised by running the whole suite with
/// CONBASE_TEST_SQLCOMPAT=legacy, and on a real SQL Server 2014 in CI.)
/// </summary>
public class SqlCompatTests
{
    private static IEnumerable<(string File, string Sql)> Migrations()
    {
        var asm = typeof(LegacyMigrationRewriter).Assembly;
        foreach (var name in asm.GetManifestResourceNames().Where(n => Regex.IsMatch(n, @"V\d+__.*\.sql$")).OrderBy(n => n))
        {
            using var reader = new StreamReader(asm.GetManifestResourceStream(name)!, Encoding.UTF8);
            yield return (name, reader.ReadToEnd());
        }
    }

    [Fact]
    public void Every_migration_batch_has_no_SQL_2016_construct_after_rewriting()
    {
        var problems = new List<string>();
        var count = 0;
        foreach (var (file, sql) in Migrations())
        {
            count++;
            foreach (var batch in Regex.Split(sql, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase).Where(b => !string.IsNullOrWhiteSpace(b)))
                foreach (var part in LegacyMigrationRewriter.Rewrite(batch))
                    if (LegacyMigrationRewriter.FindUnsupported(part) is { } hit)
                        problems.Add($"{file}: {hit}");
        }
        Assert.True(count >= 100, $"only {count} migrations found");
        Assert.Empty(problems);
    }

    /// <summary>Rollback scripts are run by hand with sqlcmd (no rewriting), so they are written for SQL Server 2014 directly.</summary>
    [Fact]
    public void Rollback_scripts_run_on_SQL_2014_as_written()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "database", "rollback"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var files = Directory.GetFiles(Path.Combine(dir!.FullName, "database", "rollback"), "*.down.sql");
        Assert.NotEmpty(files);
        var problems = new List<string>();
        foreach (var f in files)
            foreach (var batch in Regex.Split(File.ReadAllText(f), @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
            {
                // the V095 rollback picks ISJSON or dbo.ConbaseIsJson at run time
                var check = batch.Replace("EXEC (N'ALTER TABLE wf.WorkflowInstance ADD CONSTRAINT CK_wf_WorkflowInstance_RouteJson CHECK (RouteJson IS NULL OR ISJSON(RouteJson) = 1)')", "");
                if (LegacyMigrationRewriter.FindUnsupported(check) is { } hit) problems.Add($"{Path.GetFileName(f)}: {hit}");
            }
        Assert.Empty(problems);
    }

    [Fact]
    public void Create_or_alter_becomes_stub_plus_alter()
    {
        var parts = LegacyMigrationRewriter.Rewrite("-- note\nCREATE OR ALTER VIEW rpt.vw_X AS SELECT 1 AS A");
        Assert.Equal(2, parts.Count);
        Assert.StartsWith("IF OBJECT_ID(N'rpt.vw_X') IS NULL EXEC (N'CREATE VIEW rpt.vw_X AS SELECT 1 AS StubColumn')", parts[0]);
        Assert.Contains("ALTER VIEW rpt.vw_X AS SELECT 1 AS A", parts[1]);
        Assert.Null(LegacyMigrationRewriter.FindUnsupported(parts[1]));

        var fn = LegacyMigrationRewriter.Rewrite("CREATE OR ALTER FUNCTION fin.fn_X(@p bigint) RETURNS TABLE AS RETURN SELECT @p AS P");
        Assert.Contains("RETURNS TABLE AS RETURN SELECT 1 AS StubColumn", fn[0]);
        Assert.StartsWith("ALTER FUNCTION fin.fn_X(@p bigint)", fn[1]);
    }

    [Fact]
    public void Isjson_uses_the_prelude_function()
    {
        var part = Assert.Single(LegacyMigrationRewriter.Rewrite("ALTER TABLE x ADD CONSTRAINT CK CHECK (ISJSON(J) = 1)"));
        Assert.Contains("dbo.ConbaseIsJson(J) = 1", part);
        Assert.Null(LegacyMigrationRewriter.FindUnsupported(part));
    }

    [Fact]
    public void Unsupported_constructs_are_found_in_code_and_in_dynamic_sql_but_not_in_comments()
    {
        Assert.Equal("STRING_AGG", LegacyMigrationRewriter.FindUnsupported("SELECT STRING_AGG(x, ',') FROM t"));
        Assert.NotNull(LegacyMigrationRewriter.FindUnsupported("EXEC (N'SELECT * FROM OPENJSON(@j)')"));
        Assert.Null(LegacyMigrationRewriter.FindUnsupported("-- OPENJSON is not used here\nSELECT 1 /* FOR JSON */"));
    }

    [Fact]
    public void Json_array_of_scalars_becomes_indexed_items()
    {
        var x = XElement.Parse(SqlCompat.JsonToXml("[5, \"a<b\", null, 1E+3, true]"));
        var items = x.Elements("i").ToList();
        Assert.Equal(["0", "1", "2", "3", "4"], items.Select(i => (string)i.Attribute("_k")!));   // a row per element, as OPENJSON
        Assert.Equal(["5", "a<b", "", "1000", "true"], items.Select(i => i.Value));
        Assert.Empty(items[2].Nodes());                                                         // no text(): NULL in SQL
    }

    [Fact]
    public void Json_array_of_objects_becomes_attributes_with_nested_json_kept()
    {
        var x = XElement.Parse(SqlCompat.JsonToXml("[{\"Id\":7,\"Name\":\"Bê tông\",\"Note\":null,\"Tags\":[1,2],\"Price\":12.50}]"));
        var o = Assert.Single(x.Elements("o"));
        Assert.Equal("0", (string)o.Attribute("_k")!);
        Assert.Equal("7", (string)o.Attribute("Id")!);
        Assert.Equal("Bê tông", (string)o.Attribute("Name")!);
        Assert.Null(o.Attribute("Note"));
        Assert.Equal("[1,2]", (string)o.Attribute("Tags")!);
        Assert.Equal("12.50", (string)o.Attribute("Price")!);
    }

    [Fact]
    public void Control_characters_invalid_in_xml_are_dropped()
    {
        var x = XElement.Parse(SqlCompat.JsonToXml("[\"a\\u0001b\\tc\"]"));
        Assert.Equal("ab\tc", x.Element("i")!.Value);
    }

    [Fact]
    public void Only_arrays_can_be_sent_as_lists() =>
        Assert.Throws<NotSupportedException>(() => SqlCompat.JsonToXml("{\"a\":1}"));

    /// <summary>The guard behind CONBASE_TEST_SQLCOMPAT=legacy (Infrastructure/Sql2014Guard.cs): a 2016+ function anywhere in a statement
    /// is caught – SQL Server 2014 compiles the whole statement, also a branch switched off by a parameter.</summary>
    [Fact]
    public void Sql2014_guard_finds_2016_functions_outside_strings_and_comments()
    {
        Assert.Equal("JSON_VALUE", Conbase.Tests.Infrastructure.Sql2014Guard.Find("SELECT 1 WHERE (@off = 0 OR JSON_VALUE(p, '$.a') = 'true')"));
        Assert.NotNull(Conbase.Tests.Infrastructure.Sql2014Guard.Find("SELECT TRIM (x) FROM t"));
        Assert.Null(Conbase.Tests.Infrastructure.Sql2014Guard.Find("SELECT LTRIM(RTRIM(x)), N'OPENJSON(' AS s -- STRING_AGG\n FROM t /* FOR JSON */"));
    }
}
