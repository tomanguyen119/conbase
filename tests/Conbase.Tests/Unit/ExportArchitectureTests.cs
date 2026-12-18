using System.Reflection;
using System.Text.RegularExpressions;
using Conbase.Api.Controllers;
using Conbase.Api.Infrastructure;
using Conbase.Application.Security;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>
/// Spec N §39 / §45 as invariants (docs/27-export-inventory.md): no module hands out a file without the Export Security Pipeline.
/// <list type="bullet">
/// <item>Reflection: every API action returns either the JSON envelope (ApiResponse) or <see cref="ExportActionResult"/>, which only
/// <see cref="ExportResults"/> creates; a FileResult / IActionResult return type fails unless reviewed below.</item>
/// <item>Source scan: no File(…) / PhysicalFile(…) / FileContentResult / stream result / static-file mapping in src/Conbase.Api outside the helper,
/// except the reviewed allow-list.</item>
/// <item>Source scan: an <see cref="ExportResult"/> is only created inside the pipeline implementations (Security folders) – a module cannot
/// fabricate one to skip the pipeline.</item>
/// </list>
/// </summary>
public class ExportArchitectureTests
{
    /// <summary>Actions that may return a plain IActionResult because they never return a file (reviewed).</summary>
    private static readonly string[] ReviewedNonFileActions =
    [
        // SePay webhook: JSON acknowledgement for the bank gateway (status codes the gateway expects), never a file.
        "SePayWebhookController.Receive", "SePayWebhookController.ReceiveSigned",
    ];

    /// <summary>
    /// Reviewed places in src/Conbase.Api that may serve files without the pipeline. Only the built web application (SPA shell, JS, CSS, fonts)
    /// from wwwroot – public by nature, no tenant data. Stored files can never be there: StorageExposureCheck stops the API at start-up when
    /// Storage:RootPath is inside the web root.
    /// </summary>
    private static readonly (string File, string Pattern, string Why)[] ReviewedStaticFiles =
    [
        ("Program.cs", "UseStaticFiles", "built SPA assets from wwwroot (no tenant data)"),
        ("Program.cs", "MapFallbackToFile", "SPA shell index.html for client-side routes"),
        ("Program.cs", "UseDefaultFiles", "index.html of the SPA"),
    ];

    private static readonly Regex FileReturn = new(
        @"(?<![\w.])(File|PhysicalFile|base\.File|this\.File)\s*\(|\bnew\s+(FileContentResult|FileStreamResult|PhysicalFileResult|VirtualFileResult)\b|"
        + @"\b(Results|TypedResults)\.(File|Stream|Bytes|PhysicalFile)\s*\(|\bSendFileAsync\s*\(|Response\.Body\.Write|\bUseStaticFiles\b|\bMapFallbackToFile\b|\bUseDefaultFiles\b|\bUseFileServer\b|\bUseDirectoryBrowser\b",
        RegexOptions.Compiled);

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Conbase.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root (Conbase.sln) not found from " + AppContext.BaseDirectory);
    }

    private static IEnumerable<(string Rel, string[] Lines)> Sources(string relDir)
    {
        var root = RepoRoot();
        foreach (var f in Directory.EnumerateFiles(Path.Combine(root, relDir), "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, f).Replace('\\', '/');
            if (rel.Contains("/obj/") || rel.Contains("/bin/")) continue;
            yield return (rel, File.ReadAllLines(f));
        }
    }

    private static string StripComment(string line)
    {
        var i = line.IndexOf("//", StringComparison.Ordinal);
        return i >= 0 ? line[..i] : line;
    }

    private static IEnumerable<MethodInfo> Actions() =>
        typeof(ApiControllerBase).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t))
            .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
            .Where(m => m.GetCustomAttributes<HttpMethodAttribute>().Any());

    private static Type Unwrap(Type t) =>
        t.IsGenericType && (t.GetGenericTypeDefinition() == typeof(Task<>) || t.GetGenericTypeDefinition() == typeof(ValueTask<>)) ? t.GetGenericArguments()[0] : t;

    private static bool IsEnvelope(Type t) =>
        t.IsGenericType && t.GetGenericTypeDefinition() == typeof(ActionResult<>)
        && t.GetGenericArguments()[0] is { IsGenericType: true } inner && inner.GetGenericTypeDefinition() == typeof(ApiResponse<>);

    [Fact]
    public void Every_action_returns_the_json_envelope_or_an_export_result()
    {
        var actions = Actions().ToList();
        Assert.True(actions.Count > 300);
        var offending = actions
            .Where(m => Unwrap(m.ReturnType) is var r && !IsEnvelope(r) && r != typeof(ExportActionResult))
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}")
            .Where(n => !ReviewedNonFileActions.Contains(n))
            .OrderBy(n => n).ToList();
        Assert.True(offending.Count == 0, "Actions that may return a file without the Export Security Pipeline: " + string.Join(", ", offending));
    }

    [Fact]
    public void No_action_declares_a_file_result_type()
    {
        var files = Actions().Where(m => typeof(FileResult).IsAssignableFrom(Unwrap(m.ReturnType))).Select(m => $"{m.DeclaringType!.Name}.{m.Name}").ToList();
        Assert.Empty(files);
    }

    [Fact]
    public void Export_actions_are_exactly_the_inventoried_ones()
    {
        // keep in step with docs/27-export-inventory.md and ExportPipelineTests (each one is exercised there or in its module's tests)
        string[] inventoried =
        [
            "PartnersController.Export", "ProjectsController.Export", "DocumentsController.Download", "ReportsController.Export",
            "StudioExportsController.Download", "BimController.VersionFile", "ClientPortalController.Download", "FieldIntelligenceController.PhotoFile",
            "EstimatesController.Export", "BoqSheetController.Export", "PortalController.Download", "WbsBuilderController.Export",
            "WorkManagementController.AttachmentFile", "BudgetsController.Export", "EstimateLibraryController.Template",
            "WatermarkController.AssetContent", // V090 logo preview (sec.watermark.manage)
            // Export Security Pipeline (V091): the export log itself, and signed download links (handlers produce through the pipeline)
            "ExportSecurityController.ExportAudit", "SignedDownloadController.Download",
        ];
        var actual = Actions().Where(m => Unwrap(m.ReturnType) == typeof(ExportActionResult))
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}").OrderBy(x => x).ToList();
        Assert.Equal(inventoried.OrderBy(x => x), actual);
    }

    [Fact]
    public void Api_source_never_returns_a_file_outside_the_export_helper()
    {
        var hits = new List<string>();
        foreach (var (rel, lines) in Sources("src/Conbase.Api"))
        {
            if (rel.EndsWith("/Infrastructure/ExportResults.cs", StringComparison.Ordinal)) continue; // the helper itself
            var name = Path.GetFileName(rel);
            for (var i = 0; i < lines.Length; i++)
            {
                foreach (Match m in FileReturn.Matches(StripComment(lines[i])))
                {
                    if (ReviewedStaticFiles.Any(a => a.File == name && m.Value.Contains(a.Pattern, StringComparison.Ordinal))) continue;
                    hits.Add($"{rel}:{i + 1}: {lines[i].Trim()}");
                }
            }
        }
        Assert.True(hits.Count == 0, "File responses outside ExportResults (route them through the Export Security Pipeline):\n" + string.Join("\n", hits));
    }

    [Fact]
    public void Only_the_pipeline_creates_export_results()
    {
        var rx = new Regex(@"new\s+(Conbase\.Application\.Security\.|Sec\.|Security\.)?ExportResult\s*\(", RegexOptions.Compiled);
        var hits = new List<string>();
        foreach (var dir in new[] { "src/Conbase.Api", "src/Conbase.Application", "src/Conbase.Infrastructure" })
        foreach (var (rel, lines) in Sources(dir))
        {
            if (rel.Contains("/Security/", StringComparison.Ordinal)) continue; // pipeline implementations (Application or Infrastructure)
            for (var i = 0; i < lines.Length; i++)
                if (rx.IsMatch(StripComment(lines[i]))) hits.Add($"{rel}:{i + 1}");
        }
        Assert.True(hits.Count == 0, "ExportResult created outside the Export Security Pipeline: " + string.Join(", ", hits));
    }

    [Fact]
    public void The_source_scan_recognises_every_bypass_form()
    {
        // guards the regex itself: each of these lines must be caught
        string[] bypasses =
        [
            "return File(bytes, \"application/pdf\", name);", "=> File(s, type);", "return PhysicalFile(path, type);",
            "return new FileContentResult(bytes, type);", "return new FileStreamResult(stream, type);", "return Results.File(bytes);",
            "await Response.SendFileAsync(path);", "await Response.Body.WriteAsync(bytes);", "app.UseStaticFiles(new StaticFileOptions());",
            "return base.File(bytes, type);",
        ];
        Assert.All(bypasses, b => Assert.Matches(FileReturn, b));
        string[] fine = ["var f = form.File;", "File.Exists(path)", "new IncomingFile(form.File.FileName, x)", "await models.VersionFileAsync(id, v);"];
        Assert.All(fine, f => Assert.DoesNotMatch(FileReturn, f));
    }

    [Fact]
    public void Export_codes_used_by_the_modules_are_in_the_catalog()
    {
        var types = typeof(ExportDocumentTypes).GetFields().Select(f => (string)f.GetValue(null)!).ToHashSet();
        Assert.Equal(types.OrderBy(x => x), ExportCatalog.Points.Select(p => p.DocumentType).Distinct().OrderBy(x => x));
        var modules = typeof(ExportModules).GetFields().Select(f => (string)f.GetValue(null)!).ToHashSet();
        Assert.All(ExportCatalog.Points, p => Assert.Contains(p.Module, modules));
        Assert.All(ExportCatalog.Points, p => Assert.Contains(p.Purpose, new[] { ExportPurposes.Export, ExportPurposes.Download, ExportPurposes.Print }));
    }

    [Theory]
    [InlineData("BaoCao_1.xlsx", "BaoCao_1.xlsx")]
    [InlineData("Ngân sách NS-01_202612181000.xlsx", "Ngân sách NS-01_202612181000.xlsx")]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("..\\..\\boot.ini", "boot.ini")]
    [InlineData("a\"b;c\r\nd.pdf", "a_b_c__d.pdf")]
    [InlineData(".htaccess", "htaccess")]
    [InlineData("", "tep-tai-xuong")]
    [InlineData("   ", "tep-tai-xuong")]
    public void Safe_file_names(string input, string expected) => Assert.Equal(expected, ExportResults.SafeFileName(input));

    [Fact]
    public void Long_file_names_keep_their_extension()
    {
        var s = ExportResults.SafeFileName(new string('x', 400) + ".xlsx");
        Assert.Equal(150, s.Length);
        Assert.EndsWith(".xlsx", s);
    }

    [Fact]
    public void Storage_inside_the_web_root_is_refused()
    {
        var content = Path.Combine(Path.GetTempPath(), "cb-api");
        var web = Path.Combine(content, "wwwroot");
        Assert.NotNull(StorageExposureCheck.Problem(Path.Combine(web, "storage"), web, content));
        Assert.NotNull(StorageExposureCheck.Problem(web, web, content));
        Assert.NotNull(StorageExposureCheck.Problem(Path.Combine(web, "STORAGE", ".."), null, content));
        Assert.Throws<InvalidOperationException>(() => StorageExposureCheck.Ensure(Path.Combine(web, "files"), web, content));
        Assert.Null(StorageExposureCheck.Problem(Path.Combine(content, "storage"), web, content));
        Assert.Null(StorageExposureCheck.Problem(Path.Combine(content, "wwwroot-files"), web, content)); // a sibling, not inside
    }

    [Theory]
    [InlineData("PUBLIC", DocumentClassifications.Public)]
    [InlineData("INTERNAL", DocumentClassifications.Internal)]
    [InlineData("CONFIDENTIAL", DocumentClassifications.Confidential)]
    [InlineData("RESTRICTED", DocumentClassifications.HighlyConfidential)]
    [InlineData(null, null)]
    [InlineData("OTHER", null)]
    public void Document_confidentiality_maps_to_a_classification(string? confidentiality, string? expected) =>
        Assert.Equal(expected, ExportFiles.ClassificationOf(confidentiality));
}
