using Conbase.Application.Documents;

namespace Conbase.Application.Security;

// Inventory of every place Conbase hands a file to someone (spec N §39 / §45; docs/27-export-inventory.md). The codes below are what the
// modules pass in ExportRequest.Module / DocumentType, so export policies, classification rules and the export audit log can name them.
// Adding a new file endpoint means: add its codes here, call the pipeline, and list the endpoint in ExportArchitectureTests.

public static class ExportModules
{
    public const string Partner = "PARTNER", Project = "PROJECT", Document = "DOCUMENT", Report = "REPORT", ReportStudio = "REPORT_STUDIO",
        Bim = "BIM", ClientPortal = "CLIENT_PORTAL", SupplierPortal = "SUPPLIER_PORTAL", Construction = "CONSTRUCTION", Estimate = "ESTIMATE",
        EstimateLibrary = "ESTIMATE_LIBRARY", Finance = "FINANCE", Work = "WORK", Security = "SECURITY"; // SECURITY: V090 logo, V091 export log
}

public static class ExportDocumentTypes
{
    public const string PartnerList = "PARTNER_LIST", ProjectList = "PROJECT_LIST", Document = "DOCUMENT", ReportData = "REPORT_DATA",
        StudioReport = "STUDIO_REPORT", StudioScheduledReport = "STUDIO_SCHEDULED_REPORT", IfcModel = "IFC_MODEL", PublishedFile = "PUBLISHED_FILE",
        PortalFile = "PORTAL_FILE", SitePhoto = "SITE_PHOTO", Wbs = "WBS", EstimateReport = "ESTIMATE_REPORT", BoqSheet = "BOQ_SHEET",
        ImportTemplate = "IMPORT_TEMPLATE", Budget = "BUDGET", TaskAttachment = "TASK_ATTACHMENT", WatermarkLogo = "WATERMARK_LOGO";
    public const string ExportAuditLog = "EXPORT_AUDIT_LOG"; // V091
}

/// <summary>One kind of file Conbase delivers. SuggestedClassification is only a suggestion for the admin's classification rules: the module
/// passes a classification itself only when the record carries one (doc.Document.Confidentiality).</summary>
public sealed record ExportPoint(string Module, string DocumentType, string Name, string Formats, string Purpose, string SuggestedClassification);

public static class ExportCatalog
{
    public static readonly IReadOnlyList<ExportPoint> Points =
    [
        new(ExportModules.Partner, ExportDocumentTypes.PartnerList, "Danh sách đối tác", "XLSX", ExportPurposes.Export, DocumentClassifications.Confidential),
        new(ExportModules.Project, ExportDocumentTypes.ProjectList, "Danh sách dự án", "XLSX", ExportPurposes.Export, DocumentClassifications.Confidential),
        new(ExportModules.Document, ExportDocumentTypes.Document, "Tài liệu (kho tài liệu)", "Mọi định dạng đã tải lên", ExportPurposes.Download, "Theo mức bảo mật của tài liệu"),
        new(ExportModules.Report, ExportDocumentTypes.ReportData, "Báo cáo tự lập (dữ liệu)", "XLSX, CSV", ExportPurposes.Export, DocumentClassifications.Confidential),
        new(ExportModules.ReportStudio, ExportDocumentTypes.StudioReport, "Report Studio – tệp xuất theo yêu cầu", "XLSX, PDF, CSV, XLSX theo mẫu", ExportPurposes.Export, DocumentClassifications.Confidential),
        new(ExportModules.ReportStudio, ExportDocumentTypes.StudioScheduledReport, "Report Studio – tệp gửi theo lịch", "XLSX, PDF, CSV, XLSX theo mẫu", ExportPurposes.Export, DocumentClassifications.Confidential),
        new(ExportModules.Bim, ExportDocumentTypes.IfcModel, "Mô hình IFC (trình xem 3D / tải xuống)", "IFC", ExportPurposes.Download, DocumentClassifications.Confidential),
        new(ExportModules.ClientPortal, ExportDocumentTypes.PublishedFile, "Cổng chủ đầu tư – tài liệu / ảnh / mô hình đã công bố", "Mọi định dạng đã công bố", ExportPurposes.Download, DocumentClassifications.Internal),
        new(ExportModules.SupplierPortal, ExportDocumentTypes.PortalFile, "Cổng nhà cung cấp – tệp của chính đối tác", "Mọi định dạng đã tải lên", ExportPurposes.Download, DocumentClassifications.Confidential),
        new(ExportModules.Construction, ExportDocumentTypes.SitePhoto, "Ảnh hiện trường", "JPG, PNG, WEBP", ExportPurposes.Download, DocumentClassifications.Internal),
        new(ExportModules.Construction, ExportDocumentTypes.Wbs, "Cấu trúc WBS dự án", "XLSX", ExportPurposes.Export, DocumentClassifications.Internal),
        new(ExportModules.Estimate, ExportDocumentTypes.EstimateReport, "Báo cáo dự toán (FULL / SUMMARY / DETAIL / RESOURCES)", "XLSX, PDF", ExportPurposes.Export, DocumentClassifications.Confidential),
        new(ExportModules.Estimate, ExportDocumentTypes.BoqSheet, "Bảng khối lượng / dự toán BOQ", "XLSX", ExportPurposes.Export, DocumentClassifications.Confidential),
        new(ExportModules.EstimateLibrary, ExportDocumentTypes.ImportTemplate, "Mẫu nhập định mức / bộ giá (chỉ tiêu đề cột)", "XLSX", ExportPurposes.Download, DocumentClassifications.Public),
        new(ExportModules.Finance, ExportDocumentTypes.Budget, "Ngân sách dự án", "XLSX", ExportPurposes.Export, DocumentClassifications.Confidential),
        new(ExportModules.Work, ExportDocumentTypes.TaskAttachment, "Tệp đính kèm công việc", "Mọi định dạng cho phép", ExportPurposes.Download, "Theo mức bảo mật của tài liệu"),
        new(ExportModules.Security, ExportDocumentTypes.WatermarkLogo, "Logo watermark (xem trong trang cài đặt)", "PNG, JPG", ExportPurposes.Download, DocumentClassifications.Internal),
        // V091: the export log (Bảo mật → Lịch sử xuất tài liệu) is itself exported through the pipeline, always classified CONFIDENTIAL
        new(ExportModules.Security, ExportDocumentTypes.ExportAuditLog, "Lịch sử xuất tài liệu", "XLSX, CSV", ExportPurposes.Export, DocumentClassifications.Confidential),
    ];
}

/// <summary>Helpers for modules that deliver a stored file through the pipeline.</summary>
public static class ExportFiles
{
    /// <summary>Reads (and closes) a stored file into an <see cref="ExportFile"/> held in memory.</summary>
    public static async Task<ExportFile> ReadAsync(FileDownload download, string? contentType = null, CancellationToken ct = default)
    {
        await using var s = download.Content;
        using var ms = s.CanSeek && s.Length is > 0 and < int.MaxValue ? new MemoryStream((int)s.Length) : new MemoryStream();
        await s.CopyToAsync(ms, ct);
        return new ExportFile(ms.ToArray(), contentType ?? download.ContentType, download.FileName);
    }

    /// <summary>
    /// A stored file as a streamed <see cref="ExportFile"/> (length known, nothing read yet): the pipeline delivers it byte-identical without loading
    /// it into memory when no watermark / sidecar has to change it, otherwise it loads it (bounded by ExportSecurityOptions.MaxInMemoryBytes).
    /// The stream is NOT closed here – the caller owns it (the HTTP helper disposes it at the end of the request). A stream that cannot seek has
    /// no known length: it is read into memory as before.
    /// </summary>
    public static async Task<ExportFile> StoredAsync(FileDownload download, string? contentType = null, CancellationToken ct = default)
    {
        var s = download.Content;
        if (!s.CanSeek) return await ReadAsync(download, contentType, ct);
        var opened = 0;
        var source = new ExportFileSource(s.Length, _ =>
        {
            if (Interlocked.Exchange(ref opened, 1) != 0) throw new InvalidOperationException("A stored export file can be opened only once.");
            if (s.Position != 0) s.Seek(0, SeekOrigin.Begin);
            return Task.FromResult(s);
        });
        return new ExportFile([], contentType ?? download.ContentType, download.FileName) { Source = source };
    }

    /// <summary>Loads a streamed file into memory (the caller has checked its length against the in-memory cap). In-memory files are returned as is.</summary>
    public static async Task<ExportFile> MaterializeAsync(ExportFile file, CancellationToken ct = default)
    {
        if (file.Source is not { } source) return file;
        if (source.Length > Array.MaxLength) throw new InvalidOperationException("File too large to load into memory.");
        var bytes = new byte[source.Length];
        var s = await source.OpenAsync(ct);
        var read = 0;
        while (read < bytes.Length)
        {
            var n = await s.ReadAsync(bytes.AsMemory(read), ct);
            if (n == 0) throw new IOException($"The stored file ended after {read} of {bytes.Length} bytes.");
            read += n;
        }
        return new ExportFile(bytes, file.ContentType, file.FileName, file.Sidecars);
    }

    /// <summary>doc.Document.Confidentiality → export classification (RESTRICTED is the highest level).</summary>
    public static string? ClassificationOf(string? confidentiality) => confidentiality switch
    {
        "PUBLIC" => DocumentClassifications.Public,
        "INTERNAL" => DocumentClassifications.Internal,
        "CONFIDENTIAL" => DocumentClassifications.Confidential,
        "RESTRICTED" => DocumentClassifications.HighlyConfidential,
        _ => null,
    };
}
