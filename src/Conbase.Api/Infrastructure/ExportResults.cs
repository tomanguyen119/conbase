using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using Conbase.Application.Documents;
using Conbase.Application.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace Conbase.Api.Infrastructure;

/// <summary>
/// The ONLY way an API action hands a file to a caller (spec N §39 / §45, docs/27-export-inventory.md). The action first runs its own
/// permission / tenant / scope checks (in the application service), then either
/// <list type="bullet">
/// <item><see cref="ExportAsync"/>: runs <see cref="IExportSecurityPipeline"/> here with a producer of the file, or</item>
/// <item><see cref="SendExport"/>: sends an <see cref="ExportResult"/> the application service already obtained from the pipeline.</item>
/// </list>
/// The response always carries a safe file name, <c>Cache-Control: private, no-store</c>, <c>nosniff</c> and the export headers below.
/// A stored file (<see cref="ExportStoredAsync"/>) is streamed from storage when the pipeline leaves its bytes unchanged (docs/26 §7): the
/// SHA-256 is computed while it is written and the audit row is recorded after the last byte – so <see cref="AuditIdHeader"/> is empty on such a
/// response and <see cref="AuditRefHeader"/> names the request the row is recorded under.
/// An architecture test (ExportArchitectureTests) fails when a controller returns a file any other way.
/// </summary>
public static class ExportResults
{
    /// <summary>Id of the export audit record (empty when the pipeline wrote none, and for a streamed file – its row is written after the last byte).</summary>
    public const string AuditIdHeader = "X-Export-Audit-Id";
    /// <summary>Request reference stored as CorrelationId in the export audit row (also for a streamed file, whose row is written at the end).</summary>
    public const string AuditRefHeader = "X-Export-Audit-Ref";
    /// <summary>"stream" when the file was sent straight from storage (bytes unchanged, never loaded into memory), "memory" otherwise.</summary>
    public const string DeliveryHeader = "X-Export-Delivery";
    /// <summary>"true" when a watermark was applied to the file, otherwise "false".</summary>
    public const string WatermarkedHeader = "X-Export-Watermarked";
    /// <summary>Classification the pipeline used (PUBLIC / INTERNAL / CONFIDENTIAL / HIGHLY_CONFIDENTIAL), when known.</summary>
    public const string ClassificationHeader = "X-Export-Classification";
    /// <summary>Notes for the user (e.g. why a format got no visual watermark), percent-encoded UTF-8, joined by " | ".</summary>
    public const string NotesHeader = "X-Export-Notes";

    public static readonly string[] ExposedHeaders = [AuditIdHeader, WatermarkedHeader, ClassificationHeader, NotesHeader, AuditRefHeader, DeliveryHeader];

    /// <summary>Runs the export pipeline (policy → produce → watermark → audit) and sends the result.</summary>
    public static async Task<ExportActionResult> ExportAsync(this ControllerBase controller, ExportRequest request, Func<Task<ExportFile>> produce,
        bool enableRangeProcessing = false)
    {
        var pipeline = controller.HttpContext.RequestServices.GetRequiredService<IExportSecurityPipeline>();
        var result = await pipeline.ExportAsync(request, produce);
        return controller.SendExport(result, enableRangeProcessing);
    }

    /// <summary>
    /// Runs the export pipeline for a stored file that the module service opened after its permission / scope checks. The file is offered to the
    /// pipeline as a stream (length known, nothing read): delivered byte-identical straight from storage when nothing changes it, loaded into
    /// memory (bounded) only when a watermark / sidecar zip must change it. The stored stream is closed at the end of the request.
    /// </summary>
    public static Task<ExportActionResult> ExportStoredAsync(this ControllerBase controller, ExportRequest request, FileDownload download,
        string? contentType = null, bool enableRangeProcessing = false)
    {
        controller.HttpContext.Response.RegisterForDisposeAsync(download.Content);
        return controller.ExportAsync(request, () => ExportFiles.StoredAsync(download, contentType, controller.HttpContext.RequestAborted),
            enableRangeProcessing);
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
        var http = context.HttpContext;
        var h = http.Response.Headers;
        h.CacheControl = "private, no-store";
        h.Pragma = "no-cache";
        h["X-Content-Type-Options"] = "nosniff";
        h[ExportResults.AuditIdHeader] = Result.AuditId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
        h[ExportResults.AuditRefHeader] = http.TraceIdentifier;
        h[ExportResults.WatermarkedHeader] = Result.Watermarked ? "true" : "false";
        h[ExportResults.DeliveryHeader] = file.IsStreamed ? "stream" : "memory";
        if (!string.IsNullOrEmpty(Result.Classification)) h[ExportResults.ClassificationHeader] = Result.Classification;
        if (Result.Notes.Count > 0)
        {
            var notes = string.Join(" | ", Result.Notes);
            if (notes.Length > 1000) notes = notes[..1000];
            h[ExportResults.NotesHeader] = Uri.EscapeDataString(notes);
        }
        var contentType = string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType;
        if (file.Source is { } source) return StreamAsync(http, source, contentType, ExportResults.SafeFileName(file.FileName));
        var inner = new FileContentResult(file.Content, contentType)
        {
            FileDownloadName = ExportResults.SafeFileName(file.FileName),
            EnableRangeProcessing = EnableRangeProcessing,
        };
        return inner.ExecuteResultAsync(context);
    }

    private const int BufferSize = 81920;

    /// <summary>
    /// Copies a stored file to the response without holding it in memory (pooled 80 KB buffer), hashing what is written (SHA-256), honouring one
    /// byte range when range processing is on (same rules as ASP.NET's file results: single range, If-Range ignored without validators, 416 outside
    /// the file). Then reports what was sent to <see cref="ExportResult.Delivery"/>, which writes the audit row.
    /// </summary>
    private async Task StreamAsync(HttpContext http, ExportFileSource source, string contentType, string fileName)
    {
        var response = http.Response;
        var ct = http.RequestAborted;
        var total = source.Length;
        long sent = 0;
        long? from = null, to = null;
        var status = ExportDeliveryStatus.Failed;
        string? error = null;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        Stream? input = null;
        try
        {
            response.ContentType = contentType;
            var cd = new ContentDispositionHeaderValue("attachment");
            cd.SetHttpFileName(fileName);
            response.Headers.ContentDisposition = cd.ToString();
            if (EnableRangeProcessing) response.Headers.AcceptRanges = "bytes";

            var range = EnableRangeProcessing ? RequestedRange(http.Request, total) : null;
            if (range is { Satisfiable: false })
            {
                response.StatusCode = StatusCodes.Status416RangeNotSatisfiable;
                response.Headers.ContentRange = $"bytes */{total}";
                response.ContentLength = 0;
                status = ExportDeliveryStatus.RangeNotSatisfiable;
                return;
            }
            try { input = await source.OpenAsync(ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { status = ExportDeliveryStatus.Aborted; return; }
            catch (Exception ex) { error = ex.GetType().Name; throw; }

            long start = 0, count = total;
            if (range is { From: var a, To: var b } && input.CanSeek)
            {
                start = a;
                count = b - a + 1;
                (from, to) = (a, b);
                input.Seek(start, SeekOrigin.Begin);
                response.StatusCode = StatusCodes.Status206PartialContent;
                response.Headers.ContentRange = $"bytes {a}-{b}/{total}";
            }
            response.ContentLength = count;

            while (sent < count)
            {
                int n;
                try { n = await input.ReadAsync(buffer.AsMemory(0, (int)Math.Min(BufferSize, count - sent)), ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { status = ExportDeliveryStatus.Aborted; return; }
                catch (Exception ex) { error = ex.GetType().Name; throw; }
                if (n == 0)
                {
                    error = "END_OF_FILE";
                    throw new IOException($"Stored file ended after {start + sent} of {total} bytes.");
                }
                try { await response.Body.WriteAsync(buffer.AsMemory(0, n), ct); }
                catch (Exception ex) when (ex is OperationCanceledException or IOException)
                {
                    // the client went away (as FileResult does: no error to the client, the connection is aborted)
                    status = ExportDeliveryStatus.Aborted;
                    http.Abort();
                    return;
                }
                hash.AppendData(buffer, 0, n);
                sent += n;
            }
            status = ExportDeliveryStatus.Completed;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
            if (Result.Delivery is { } delivery)
            {
                var sha = status == ExportDeliveryStatus.Completed ? Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant() : null;
                try { await delivery.CompleteAsync(new ExportDeliveryOutcome(status, sent, sha, total, from, to, error)); }
                catch (Exception ex)
                {
                    http.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("Conbase.Export")
                        .LogError(ex, "The export audit row of a streamed file could not be written ({Status}, {Bytes} bytes).", status, sent);
                    if (status == ExportDeliveryStatus.Completed) throw;
                }
            }
        }
    }

    internal sealed record ByteRange(bool Satisfiable, long From, long To);

    /// <summary>The single byte range asked for, or null to send the whole file (no / several ranges, unknown unit, If-Range without validators).</summary>
    internal static ByteRange? RequestedRange(HttpRequest request, long length)
    {
        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method)) return null;
        var raw = request.Headers.Range;
        if (raw.Count != 1 || length == 0) return null;
        if (request.Headers.ContainsKey(HeaderNames.IfRange)) return null; // no ETag / Last-Modified on exports: a conditional range gets the full file
        if (!RangeHeaderValue.TryParse(raw.ToString(), out var header) || !string.Equals(header.Unit.Value, "bytes", StringComparison.OrdinalIgnoreCase)
            || header.Ranges.Count != 1) return null;
        var r = header.Ranges.First();
        if (r.From is { } start)
        {
            if (start >= length) return new ByteRange(false, 0, 0);
            var end = r.To is { } e && e < length ? e : length - 1;
            return new ByteRange(true, start, end);
        }
        if (r.To is not { } suffix || suffix == 0) return new ByteRange(false, 0, 0);
        var bytes = Math.Min(suffix, length);
        return new ByteRange(true, length - bytes, length - 1);
    }
}
