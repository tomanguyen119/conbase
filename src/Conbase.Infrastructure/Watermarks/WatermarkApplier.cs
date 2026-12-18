using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Conbase.Application.Security;

namespace Conbase.Infrastructure.Watermarks;

/// <summary>
/// Applies a resolved <see cref="WatermarkDecision"/> to a file by format. Capabilities (honest, per format – spec §39):
/// <list type="bullet">
/// <item>PDF – text (and logo) on every page incl. multi-page, diagonal repeat / pattern / single position, header + footer with page numbers,
///   transparency; optional invisible mark in the document information. Encrypted PDFs and PDFs with form fields are returned unchanged with a note.</item>
/// <item>XLSX – header/footer of every worksheet and chart sheet (printed) + optional sheet background picture (screen only); everything else in the
///   package is left as it is (formulas, pivots, charts, validation, conditional formats, merged cells).</item>
/// <item>DOCX – Word-style watermark shape (text or washed-out logo) in the headers of every section + security footer; existing header/footer
///   content and section layout are kept.</item>
/// <item>PPTX – text box on every slide master (and on layouts/slides that hide master shapes).</item>
/// <item>PNG/JPG – text/logo drawn into the pixels (same size; JPEG re-encoded at quality 92); EXIF orientation is baked in, other EXIF is dropped.</item>
/// <item>CSV – content never changed: classification + time in the file name and a README sidecar.</item>
/// <item>IFC – never changed: JSON manifest sidecar (exporter, time, classification, SHA-256).</item>
/// </list>
/// Never throws for a damaged input: the original file comes back (same instance) with a note.
/// </summary>
public sealed class WatermarkApplier : IWatermarkApplier
{
    public WatermarkApplication Apply(ExportFile file, string format, WatermarkDecision decision)
    {
        if (!decision.Apply) return new(file, false, []);
        var fmt = (format ?? "").Trim().ToUpperInvariant();
        try
        {
            return fmt switch
            {
                ExportFormats.Pdf => PdfWatermarker.Apply(file, decision),
                ExportFormats.Xlsx => XlsxWatermarker.Apply(file, decision),
                ExportFormats.Docx => DocxWatermarker.Apply(file, decision),
                ExportFormats.Pptx => PptxWatermarker.Apply(file, decision),
                ExportFormats.Png or ExportFormats.Jpg => ImageWatermarker.Apply(file, decision),
                ExportFormats.Csv => Csv(file, decision),
                ExportFormats.Ifc => Ifc(file, decision),
                _ => new(file, false, [$"Định dạng {fmt} không hỗ trợ watermark – tệp giữ nguyên, việc tải được ghi nhật ký."]),
            };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // a damaged or unusual file must never block or corrupt the export
            return new(file, false, [$"Không áp dụng được watermark cho tệp {fmt} này (tệp không đọc được) – tệp giữ nguyên."]);
        }
    }

    public byte[] SamplePdf() => PdfWatermarker.Sample();
    public byte[] SamplePng() => ImageWatermarker.Sample();
    public (int Width, int Height)? ImageSize(byte[] image) => ImageWatermarker.Size(image);

    // ------------------------------------------------------------ formats without a visual watermark
    public static string Sha256(byte[] content) => Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();

    private static string When(WatermarkDecision d) => WatermarkResolver.VnTime(d.ExportedAt ?? DateTime.UtcNow);

    private static WatermarkApplication Csv(ExportFile file, WatermarkDecision d)
    {
        var name = Path.GetFileNameWithoutExtension(file.FileName);
        var ext = Path.GetExtension(file.FileName);
        var stamp = (d.ExportedAt ?? DateTime.UtcNow).ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
        var cls = d.Classification ?? DocumentClassifications.Internal;
        var newName = $"{name}_{cls}_{stamp}{(ext.Length == 0 ? ".csv" : ext)}";
        var sb = new StringBuilder();
        sb.AppendLine("CONBASE – THÔNG TIN TỆP XUẤT");
        sb.AppendLine($"Tệp: {newName}");
        sb.AppendLine($"Mức bảo mật: {cls}");
        if (d.ExportedBy is { Length: > 0 } by) sb.AppendLine($"Người xuất: {by}");
        sb.AppendLine($"Thời gian xuất: {When(d)} (giờ Việt Nam)");
        if (d.PolicyVersion is { } v) sb.AppendLine($"Phiên bản chính sách watermark: {v}");
        sb.AppendLine($"SHA-256 của tệp CSV: {Sha256(file.Content)}");
        sb.AppendLine($"Nhãn: {d.Text}");
        if (d.FooterText is { Length: > 0 } footer) sb.AppendLine(footer);
        sb.AppendLine();
        sb.AppendLine("CSV không hỗ trợ watermark hiển thị nên nội dung tệp không bị thay đổi. Việc xuất đã được ghi nhật ký.");
        sb.AppendLine("Không phát tán ngoài phạm vi được phép.");
        var readme = new ExportFile(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/plain; charset=utf-8",
            $"README-{name}.txt");
        return new(file with { FileName = newName, Sidecars = [.. file.Sidecars ?? [], readme] }, true,
            ["CSV: nội dung giữ nguyên; thông tin bảo mật nằm trong tên tệp và tệp README đi kèm."]);
    }

    private static readonly JsonSerializerOptions ManifestJson = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static WatermarkApplication Ifc(ExportFile file, WatermarkDecision d)
    {
        var manifest = new
        {
            file = file.FileName,
            sha256 = Sha256(file.Content),
            size = file.Content.Length,
            classification = d.Classification ?? DocumentClassifications.Internal,
            exportedBy = d.ExportedBy,
            exportedAt = When(d) + " (giờ Việt Nam)",
            exportedAtUtc = (d.ExportedAt ?? DateTime.UtcNow).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            watermarkPolicyVersion = d.PolicyVersion,
            label = d.Text,
            notice = "Tệp IFC không bị thay đổi (giữ nguyên cấu trúc mô hình). Việc tải đã được ghi nhật ký; không phát tán ngoài phạm vi được phép.",
        };
        var sidecar = new ExportFile(JsonSerializer.SerializeToUtf8Bytes(manifest, ManifestJson), "application/json", file.FileName + ".manifest.json");
        return new(file with { Sidecars = [.. file.Sidecars ?? [], sidecar] }, true,
            ["IFC: mô hình giữ nguyên; thông tin người xuất và mã băm nằm trong tệp manifest đi kèm."]);
    }

    // ------------------------------------------------------------ shared drawing helpers
    internal static (byte R, byte G, byte B) Rgb(string hex)
    {
        var h = (hex ?? "").TrimStart('#');
        if (h.Length != 6 || !int.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return (100, 116, 139);
        return ((byte)(v >> 16), (byte)(v >> 8 & 0xFF), (byte)(v & 0xFF));
    }

    /// <summary>The colour as it looks at this opacity over white (used where a format has no transparency).</summary>
    internal static (byte R, byte G, byte B) OverWhite(string hex, double opacity)
    {
        var (r, g, b) = Rgb(hex);
        var a = Math.Clamp(opacity, 0, 1);
        return ((byte)Math.Round(255 - (255 - r) * a), (byte)Math.Round(255 - (255 - g) * a), (byte)Math.Round(255 - (255 - b) * a));
    }

    internal static byte[] Font(bool bold)
    {
        var name = bold ? "DejaVuSans-Bold.ttf" : "DejaVuSans.ttf";
        using var s = typeof(WatermarkApplier).Assembly.GetManifestResourceStream("Conbase.Fonts." + name)
                      ?? throw new InvalidOperationException("Embedded font missing: " + name);
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    internal static readonly Lazy<byte[]> Regular = new(() => Font(false));
    internal static readonly Lazy<byte[]> Bold = new(() => Font(true));

    /// <summary>Longest text that fits a w×h page as one mark at this angle (centre: along the page; corners: about half the width).</summary>
    internal static double SingleLimit(double w, double h, double angleRad, bool center)
    {
        double c = Math.Abs(Math.Cos(angleRad)), s = Math.Abs(Math.Sin(angleRad));
        var along = Math.Min(c < 1e-6 ? double.MaxValue : w / c, s < 1e-6 ? double.MaxValue : h / s);
        return center ? 0.85 * along : Math.Min(0.45 * w / Math.Max(c, 0.3), 0.85 * along);
    }

    /// <summary>Tile origins (in a coordinate system rotated about the page centre) that cover a w×h page for a repeated watermark.</summary>
    internal static IEnumerable<(double X, double Y)> Tiles(double w, double h, double stepX, double stepY, bool stagger)
    {
        var half = Math.Sqrt(w * w + h * h) / 2 + Math.Max(stepX, stepY);
        var row = 0;
        for (var y = -half; y <= half; y += stepY, row++)
            for (var x = -half + (stagger && row % 2 == 1 ? stepX / 2 : 0); x <= half; x += stepX)
                yield return (x, y);
    }
}
