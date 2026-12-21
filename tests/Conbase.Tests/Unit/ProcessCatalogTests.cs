using System.Text.RegularExpressions;
using Conbase.Application.Processes;
using Conbase.Infrastructure.Repositories;
using Conbase.Tests.Infrastructure;

namespace Conbase.Tests.Unit;

/// <summary>
/// The static process catalog (Đợt 3 – Business Process Center): consistent, backed by a fixed count query for every supported step, citing only error
/// codes the application really throws, and in step with the generated docs/conbase-audit/workflows files.
/// Regenerate the files: CONBASE_WRITE_WORKFLOWS=1 dotnet test tests/Conbase.Tests --filter "FullyQualifiedName~ProcessCatalogTests"
/// </summary>
public class ProcessCatalogTests
{
    [Fact]
    public void Catalog_is_consistent() => Assert.Empty(ProcessCatalog.Validate());

    [Fact]
    public void Every_supported_step_has_a_count_query_and_no_other_query_exists()
    {
        var supported = ProcessCatalog.Steps.Where(s => s.Supported).Select(s => s.Key).OrderBy(k => k).ToList();
        Assert.Equal(supported, ProcessMetricsRepository.CountedSteps.OrderBy(k => k).ToList());
        Assert.All(ProcessCatalog.Steps.Where(s => !s.Supported), s => Assert.Empty(s.Statuses));
    }

    [Fact]
    public void Every_trace_type_and_rule_has_a_query()
    {
        var repo = new DocumentTraceRepository(null!);
        Assert.All(TraceCatalog.Types, t => Assert.True(repo.HasType(t.Type), t.Type));
        Assert.All(TraceCatalog.Rules, r => Assert.True(repo.HasRule(r.Key), r.Key));
        Assert.Equal(TraceTypes.All.OrderBy(x => x), TraceCatalog.Types.Select(t => t.Type).OrderBy(x => x));
        Assert.All(ProcessCatalog.Steps.Where(s => s.TraceType is not null), s => Assert.NotNull(TraceCatalog.Type(s.TraceType!)));
    }

    [Fact]
    public void Count_and_trace_SQL_has_no_SQL_2016_construct()
    {
        foreach (var sql in ProcessMetricsRepository.AllSql.Concat(DocumentTraceRepository.AllSql))
            Assert.Null(Sql2014Guard.Find(sql));
    }

    /// <summary>A control rule shown to users must be an error the application really raises: the code appears quoted in the application or API code.</summary>
    [Fact]
    public void Every_rule_code_is_thrown_by_the_application()
    {
        var root = ExportArchitectureTests.RepoRoot();
        var code = string.Join('\n', new[] { "src/Conbase.Application", "src/Conbase.Api", "src/Conbase.Infrastructure" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(root, d), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Replace('\\', '/').Contains("/Processes/") && !f.Contains("/obj/") && !f.Contains("/bin/"))
            .Select(File.ReadAllText));
        var missing = ProcessCatalog.Steps.SelectMany(s => s.Rules).Select(r => r.Code).Distinct()
            .Where(c => !Regex.IsMatch(code, "\"" + Regex.Escape(c) + "\"")).ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void Workflow_docs_match_the_catalog()
    {
        var dir = Path.Combine(ExportArchitectureTests.RepoRoot(), "docs", "conbase-audit", "workflows");
        var files = ProcessMermaid.Files();
        if (Environment.GetEnvironmentVariable("CONBASE_WRITE_WORKFLOWS") == "1")
        {
            Directory.CreateDirectory(dir);
            foreach (var stale in Directory.EnumerateFiles(dir, "*.md").Where(f => !files.ContainsKey(Path.GetFileName(f)))) File.Delete(stale);
            foreach (var (name, content) in files) File.WriteAllText(Path.Combine(dir, name), content);
        }
        var problems = new List<string>();
        foreach (var (name, content) in files)
        {
            var path = Path.Combine(dir, name);
            if (!File.Exists(path)) problems.Add($"missing {name}");
            else if (File.ReadAllText(path).Replace("\r\n", "\n") != content) problems.Add($"outdated {name}");
        }
        problems.AddRange(Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir, "*.md").Select(Path.GetFileName).Where(n => !files.ContainsKey(n!)).Select(n => $"not generated {n}")
            : []);
        Assert.True(problems.Count == 0, $"docs/conbase-audit/workflows differ from the catalog ({string.Join(", ", problems)}). Run: {ProcessMermaid.RegenerateCommand}");
    }
}
