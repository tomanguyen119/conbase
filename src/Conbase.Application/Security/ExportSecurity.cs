namespace Conbase.Application.Security;

// Shared contract of the Export Security Pipeline and the Watermark Service (spec "PHẦN N – Watermark & DLP").
// Every file a user receives from Conbase (exports, prints, generated documents, attachment / BIM downloads) is produced through
// IExportSecurityPipeline.ExportAsync: authentication + tenant come from ICurrentUser, the module checks its own data permission
// BEFORE calling, the pipeline then classifies, applies export policy (deny / MFA / approval / max rows / max size), watermarks
// via IWatermarkService, writes the export audit log and returns the file. Modules never write watermarks themselves.
// The default implementations below are pass-through; the real ones replace them in DI.

public static class ExportFormats
{
    public const string Pdf = "PDF", Xlsx = "XLSX", Docx = "DOCX", Pptx = "PPTX", Csv = "CSV", Png = "PNG", Jpg = "JPG", Ifc = "IFC", Other = "OTHER";
    public static readonly string[] All = [Pdf, Xlsx, Docx, Pptx, Csv, Png, Jpg, Ifc, Other];

    /// <summary>Format from a file name's extension (anything unknown is OTHER).</summary>
    public static string FromFileName(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".pdf" => Pdf, ".xlsx" => Xlsx, ".docx" => Docx, ".pptx" => Pptx, ".csv" => Csv, ".png" => Png, ".jpg" or ".jpeg" => Jpg, ".ifc" => Ifc,
        _ => Other,
    };
}

public static class DocumentClassifications
{
    public const string Public = "PUBLIC", Internal = "INTERNAL", Confidential = "CONFIDENTIAL", HighlyConfidential = "HIGHLY_CONFIDENTIAL";
    public static readonly string[] All = [Public, Internal, Confidential, HighlyConfidential];
}

/// <summary>
/// What is being exported. Module = functional area code (e.g. "FINANCE", "ESTIMATE", "REPORT_STUDIO", "DOCUMENT", "BIM", "WORK");
/// DocumentType = kind of document inside the module (e.g. "CASH_VOUCHER", "WBS_EXCEL", "ATTACHMENT", "IFC_MODEL").
/// Classification null = the pipeline decides from the document-classification rules (default INTERNAL).
/// Purpose: EXPORT (download of generated data), PRINT (printable output), DOWNLOAD (stored original file, e.g. an attachment).
/// </summary>
public sealed record ExportRequest(string Module, string DocumentType, string Format, string FileName, string? DocumentCode = null,
    string? EntityName = null, long? EntityId = null, long? ProjectId = null, string? Classification = null, int? RowCount = null,
    string Purpose = ExportPurposes.Export);

public static class ExportPurposes
{
    public const string Export = "EXPORT", Print = "PRINT", Download = "DOWNLOAD", Preview = "PREVIEW";
}

/// <summary>A produced file. Sidecars are extra files delivered with it (e.g. README for CSV, manifest for IFC) – the pipeline zips them when present.</summary>
public sealed record ExportFile(byte[] Content, string ContentType, string FileName, IReadOnlyList<ExportFile>? Sidecars = null)
{
    // Streaming (additive): a stored file (IFC model up to 2 GB, document, attachment) is described by its length and a way to open it instead of
    // its bytes. Content is then empty. Only ExportFiles.StoredAsync creates such a file and only the HTTP helper (ExportResults) sends one;
    // the pipeline loads it into memory (up to ExportSecurityOptions.MaxInMemoryBytes) when a watermark or a sidecar zip has to change it.
    /// <summary>Where the bytes come from when the file is streamed (null: the bytes are in <see cref="Content"/>).</summary>
    public ExportFileSource? Source { get; init; }
    /// <summary>True when the bytes are not in memory but read from <see cref="Source"/> while the response is written.</summary>
    public bool IsStreamed => Source is not null;
    /// <summary>Size in bytes – known before a streamed file is opened (policy "max file size" is checked on it before any byte is read).</summary>
    public long Length => Source?.Length ?? Content.LongLength;
}

/// <summary>A stored file that can be opened for reading. <see cref="OpenAsync"/> is called at most once; the caller disposes the stream.</summary>
public sealed record ExportFileSource(long Length, Func<CancellationToken, Task<Stream>> OpenAsync);

/// <summary>The file to send plus what happened to it (watermark applied or why not, audit id) – notes are shown to the user, never secrets.</summary>
public sealed record ExportResult(ExportFile File, long? AuditId, string? Classification, bool Watermarked, IReadOnlyList<string> Notes)
{
    /// <summary>
    /// Set by the pipeline when <see cref="File"/> is streamed: the audit row is written by <see cref="ExportDelivery.CompleteAsync"/> after the
    /// last byte was handed to the response (or the client went away), with the SHA-256 computed while streaming. <see cref="AuditId"/> is then null
    /// up front. Null for an in-memory file (audited before it is sent) and for the pass-through pipeline (no audit).
    /// </summary>
    public ExportDelivery? Delivery { get; init; }
}

/// <summary>How the sending of a streamed file ended (see <see cref="ExportDeliveryOutcome"/>).</summary>
public static class ExportDeliveryStatus
{
    /// <summary>Every byte of the response (whole file, or the requested range) was written to the response.</summary>
    public const string Completed = "COMPLETED";
    /// <summary>The client disconnected / cancelled before the last byte.</summary>
    public const string Aborted = "ABORTED";
    /// <summary>Reading the stored file failed (server side).</summary>
    public const string Failed = "FAILED";
    /// <summary>The Range header asked for bytes outside the file (HTTP 416, nothing sent).</summary>
    public const string RangeNotSatisfiable = "RANGE_NOT_SATISFIABLE";
}

/// <summary>
/// What was actually sent of a streamed file: <paramref name="BytesSent"/> bytes, their SHA-256 (<paramref name="Sha256"/>, only for
/// <see cref="ExportDeliveryStatus.Completed"/>), and – for an HTTP range request – the inclusive byte range of the file that was asked for.
/// </summary>
public sealed record ExportDeliveryOutcome(string Status, long BytesSent, string? Sha256, long TotalLength, long? RangeFrom = null, long? RangeTo = null,
    string? Error = null)
{
    public bool IsPartial => RangeFrom is not null;
}

/// <summary>Completion hook of one streamed export: writes its audit row exactly once (later calls are ignored).</summary>
public sealed class ExportDelivery(Func<ExportDeliveryOutcome, Task<long?>> complete)
{
    private int _done;

    /// <summary>Records the outcome; returns the audit id (null when nothing is recorded, e.g. a preview with audit tracking off).</summary>
    public Task<long?> CompleteAsync(ExportDeliveryOutcome outcome) =>
        Interlocked.Exchange(ref _done, 1) == 0 ? complete(outcome) : Task.FromResult<long?>(null);

    public bool IsCompleted => Volatile.Read(ref _done) == 1;
}

public interface IExportSecurityPipeline
{
    /// <summary>
    /// Runs the export: policy check first (may throw ForbiddenException / BusinessRuleException with codes EXPORT_DENIED, EXPORT_MFA_REQUIRED,
    /// EXPORT_APPROVAL_REQUIRED, EXPORT_TOO_MANY_ROWS, EXPORT_TOO_LARGE), then <paramref name="produce"/>, then watermark + audit.
    /// A failed export is audited too (result FAILED / DENIED).
    /// When <paramref name="produce"/> returns a streamed stored file (<see cref="ExportFile.IsStreamed"/>) that nothing would change (IFC, or no
    /// watermark and no sidecar), the result stays streamed and carries <see cref="ExportResult.Delivery"/> (audit after the last byte); otherwise the
    /// file is loaded into memory first – refused with EXPORT_TOO_LARGE_FOR_WATERMARK (422) above ExportSecurityOptions.MaxInMemoryBytes.
    /// </summary>
    Task<ExportResult> ExportAsync(ExportRequest request, Func<Task<ExportFile>> produce);
}

/// <summary>Who / what a watermark is resolved for. Values come from the authenticated identity on the server, never from the client.</summary>
public sealed record WatermarkScope(string Module, string DocumentType, string Format, string Classification, string Purpose, string? DocumentCode,
    DateTime ExportedAt);

/// <summary>
/// Resolved watermark for one file. Text is already rendered (variables substituted). Visual settings come from the template.
/// PolicyVersion identifies the exact policy version used (stored in the export audit log).
/// </summary>
public sealed record WatermarkDecision(bool Apply, string Text, string? HeaderText, string? FooterText, WatermarkStyle Style, long? PolicyId,
    int? PolicyVersion, long? TemplateId, IReadOnlyList<string> Notes)
{
    public static WatermarkDecision None(string? note = null) =>
        new(false, "", null, null, WatermarkStyle.Default, null, null, null, note is null ? [] : [note]);

    // Watermark Service (V090) – additive details used by the format appliers and the export audit; defaults keep older callers valid.
    /// <summary>Classification the decision was made for (PUBLIC / INTERNAL / CONFIDENTIAL / HIGHLY_CONFIDENTIAL).</summary>
    public string? Classification { get; init; }
    /// <summary>Embed an invisible mark (document metadata / custom properties / image comment) – see <see cref="InvisibleMark"/>.</summary>
    public bool Invisible { get; init; }
    /// <summary>Non-secret trace string written as metadata when <see cref="Invisible"/> is on (tenant, user id, time, policy version).</summary>
    public string? InvisibleMark { get; init; }
    /// <summary>Spec §35 "Enable Audit Tracking": whether views/downloads/exports under this decision should be written to the export audit.</summary>
    public bool AuditTracking { get; init; } = true;
    /// <summary>Exporter's display name and export time (server clock) for sidecars of formats without a visual watermark (CSV, IFC).</summary>
    public string? ExportedBy { get; init; }
    public DateTime? ExportedAt { get; init; }
}

/// <summary>Result of applying a watermark: the file (the SAME instance when nothing was changed), whether a mark was applied, and notes for the user.</summary>
public sealed record WatermarkApplication(ExportFile File, bool Applied, IReadOnlyList<string> Notes);

/// <summary>Visual settings of a watermark. Position: CENTER, TOP_LEFT, TOP_RIGHT, BOTTOM_LEFT, BOTTOM_RIGHT, DIAGONAL_REPEAT, FULL_PAGE_PATTERN.</summary>
public sealed record WatermarkStyle(string FontFamily, double FontSize, string ColorHex, double Opacity, double RotationDegrees, string Position,
    double SpacingX, double SpacingY, byte[]? Logo, string? LogoContentType)
{
    public static readonly WatermarkStyle Default = new("Inter", 28, "#64748B", 0.15, -35, "DIAGONAL_REPEAT", 260, 180, null, null);

    /// <summary>OVERLAY (over the content) or BACKGROUND (under it, where the format allows) – additive, V090.</summary>
    public string Layer { get; init; } = "OVERLAY";
}

/// <summary>Watermark shown over sensitive screens (decided by the server for the signed-in user; not a screenshot block).</summary>
public sealed record UiWatermark(bool Enabled, string Text, WatermarkStyle Style, IReadOnlyList<string> Modules);

public interface IWatermarkService
{
    /// <summary>Resolves the policy (system → tenant → role/user → module → document/classification) for the current user.</summary>
    Task<WatermarkDecision> ResolveAsync(WatermarkScope scope);

    /// <summary>Applies a decision to a file according to its format. Must not break the file (formulas, charts, layout, IFC structure);
    /// when an element cannot be preserved or the format has no visual watermark, the file is returned unchanged with a note / sidecar.</summary>
    ExportFile Apply(ExportFile file, string format, WatermarkDecision decision);

    /// <summary>Same as <see cref="Apply"/> but also says whether a mark was applied and why not (additive, V090).</summary>
    WatermarkApplication ApplyDetailed(ExportFile file, string format, WatermarkDecision decision)
    {
        var result = Apply(file, format, decision);
        return new(result, !ReferenceEquals(result, file), []);
    }

    /// <summary>UI watermark for the current user (null = off).</summary>
    Task<UiWatermark?> ForUiAsync();
}

/// <summary>Pass-through default (no watermark) – replaced by the real service.</summary>
public sealed class NoWatermarkService : IWatermarkService
{
    public Task<WatermarkDecision> ResolveAsync(WatermarkScope scope) => Task.FromResult(WatermarkDecision.None());
    public ExportFile Apply(ExportFile file, string format, WatermarkDecision decision) => file;
    public Task<UiWatermark?> ForUiAsync() => Task.FromResult<UiWatermark?>(null);
}

/// <summary>Pass-through default (no policy, no audit) – replaced by the real pipeline.</summary>
public sealed class PassThroughExportPipeline : IExportSecurityPipeline
{
    public async Task<ExportResult> ExportAsync(ExportRequest request, Func<Task<ExportFile>> produce) =>
        new(await produce(), null, request.Classification, false, []); // a streamed file stays streamed (no watermark, no audit)
}
