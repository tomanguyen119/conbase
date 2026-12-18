using System.Text;
using Conbase.Application.Security;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Infrastructure;

/// <summary>
/// The ONLY way an API action hands a file to a caller (spec N §39 / §45, docs/27-export-inventory.md). The action first runs its own
/// permission / tenant / scope checks (in the application service), then either
/// <list type="bullet">
/// <item><see cref="ExportAsync"/>: runs <see cref="IExportSecurityPipeline"/> here with a producer of the file, or</item>
/// <item><see cref="SendExport"/>: sends an <see cref="ExportResult"/> the application service already obtained from the pipeline.</item>
/// </list>
/// The response always carries a safe file name, <c>Cache-Control: private, no-store</c>, <c>nosniff</c> and the export headers below.
/// An architecture test (ExportArchitectureTests) fails when a controller returns a file any other way.
/// </summary>
public static class ExportResults
{
    /// <summary>Id of the export audit record (empty when the pipeline wrote none).</summary>
    public const string AuditIdHeader = "X-Export-Audit-Id";
    /// <summary>"true" when a watermark was applied to the file, otherwise "false".</summary>
    public const string WatermarkedHeader = "X-Export-Watermarked";
    /// <summary>Classification the pipeline used (PUBLIC / INTERNAL / CONFIDENTIAL / HIGHLY_CONFIDENTIAL), when known.</summary>
    public const string ClassificationHeader = "X-Export-Classification";
    /// <summary>Notes for the user (e.g. why a format got no visual watermark), percent-encoded UTF-8, joined by " | ".</summary>
    public const string NotesHeader = "X-Export-Notes";

    public static readonly string[] ExposedHeaders = [AuditIdHeader, WatermarkedHeader, ClassificationHeader, NotesHeader];

    /// <summary>Runs the export pipeline (policy → produce → watermark → audit) and sends the result.</summary>
    public static async Task<ExportActionResult> ExportAsync(this ControllerBase controller, ExportRequest request, Func<Task<ExportFile>> produce,
        bool enableRangeProcessing = false)
    {
        var pipeline = controller.HttpContext.RequestServices.GetRequiredService<IExportSecurityPipeline>();
        var result = await pipeline.ExportAsync(request, produce);
        return controller.SendExport(result, enableRangeProcessing);
    }

    /// <summary>Sends a file that already went through the pipeline (the application service called it).</summary>
    public static ExportActionResult SendExport(this ControllerBase controller, ExportResult result, bool enableRangeProcessing = false) =>
        new(result, enableRangeProcessing);

    /// <summary>
    /// File name safe for Content-Disposition and for every OS: no path, no control or reserved characters, no leading dots, at most
    /// 150 characters (extension kept). Vietnamese letters stay (the header carries them RFC 5987-encoded).
    /// </summary>
    public static string SafeFileName(string? name)
    {
        var raw = Path.GetFileName((name ?? "").Replace('\\', '/'));
        var sb = new StringBuilder(raw.Length);
        foreach (var c in raw.Normalize(NormalizationForm.FormC))
            sb.Append(char.IsControl(c) || c is '"' or '<' or '>' or ':' or '|' or '?' or '*' or '/' or '\\' or ';' or '%' ? '_' : c);
        var s = sb.ToString().Trim().TrimStart('.').Trim();
        if (s.Length == 0) return "tep-tai-xuong";
        if (s.Length <= 150) return s;
        var ext = Path.GetExtension(s);
        if (ext.Length > 12) ext = "";
        return s[..(150 - ext.Length)].TrimEnd() + ext;
    }
}

/// <summary>A file response produced only by <see cref="ExportResults"/> (typed, so a file-returning action cannot bypass the helper).</summary>
public sealed class ExportActionResult : IActionResult
{
    internal ExportActionResult(ExportResult result, bool enableRangeProcessing)
    {
        Result = result;
        EnableRangeProcessing = enableRangeProcessing;
    }

    public ExportResult Result { get; }
    public bool EnableRangeProcessing { get; }

    public Task ExecuteResultAsync(ActionContext context)
    {
        var file = Result.File;
        var h = context.HttpContext.Response.Headers;
        h.CacheControl = "private, no-store";
        h.Pragma = "no-cache";
        h["X-Content-Type-Options"] = "nosniff";
        h[ExportResults.AuditIdHeader] = Result.AuditId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
        h[ExportResults.WatermarkedHeader] = Result.Watermarked ? "true" : "false";
        if (!string.IsNullOrEmpty(Result.Classification)) h[ExportResults.ClassificationHeader] = Result.Classification;
        if (Result.Notes.Count > 0)
        {
            var notes = string.Join(" | ", Result.Notes);
            if (notes.Length > 1000) notes = notes[..1000];
            h[ExportResults.NotesHeader] = Uri.EscapeDataString(notes);
        }
        var inner = new FileContentResult(file.Content, string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType)
        {
            FileDownloadName = ExportResults.SafeFileName(file.FileName),
            EnableRangeProcessing = EnableRangeProcessing,
        };
        return inner.ExecuteResultAsync(context);
    }
}
