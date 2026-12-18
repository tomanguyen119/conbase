using System.Reflection;
using Conbase.Application.Security;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics.Operations.SpecialGraphicsState;
using UglyToad.PdfPig.Tokens;
using UglyToad.PdfPig.Writer;

namespace Conbase.Infrastructure.Watermarks;

/// <summary>
/// PDF watermark with PdfPig (Apache-2.0): every page of the original is copied unchanged (its content stream is not rewritten) and a new
/// content stream is added after it (overlay) or before it (background layer). The original content is wrapped in q … Q so whatever graphics
/// state it leaves cannot shift the watermark. Transparency uses an ExtGState added to the page resources; when a page's resources cannot be
/// extended the colour is lightened instead (same look on white paper). Encrypted PDFs (re-writing would drop the protection) and PDFs with
/// form fields (re-writing would drop the fields) are returned unchanged with a note.
/// </summary>
internal static class PdfWatermarker
{
    private const string GsName = "CbWmGs";
    private const int MaxPages = 2000;
    private static readonly FieldInfo? PageDictionaryField = typeof(PdfPageBuilder).GetField("pageDictionary", BindingFlags.NonPublic | BindingFlags.Instance);

    public static WatermarkApplication Apply(ExportFile file, WatermarkDecision d)
    {
        PdfDocument doc;
        try { doc = PdfDocument.Open(file.Content); }
        catch (Exception) { return new(file, false, ["PDF không đọc được – tệp giữ nguyên, không có watermark."]); }
        using (doc)
        {
            if (doc.IsEncrypted) return new(file, false, ["PDF được mã hóa – không đóng watermark để không làm mất bảo vệ của tệp; tệp giữ nguyên."]);
            if (doc.TryGetForm(out var form) && form.Fields.Count > 0)
                return new(file, false, ["PDF có biểu mẫu (form) – không đóng watermark để không làm mất các trường nhập liệu; tệp giữ nguyên."]);
            if (doc.NumberOfPages > MaxPages) return new(file, false, [$"PDF quá {MaxPages} trang – tệp giữ nguyên, không có watermark."]);

            var notes = new List<string>();
            var b = new PdfDocumentBuilder();
            var font = b.AddTrueTypeFont(WatermarkApplier.Regular.Value);
            var bold = b.AddTrueTypeFont(WatermarkApplier.Bold.Value);
            CopyInformation(doc, b, d);
            var logo = new LogoState(d.Style.Logo, d.Style.LogoContentType);
            var lightened = false;
            var background = d.Style.Layer == WatermarkLayers.Background;
            for (var i = 1; i <= doc.NumberOfPages; i++)
            {
                var source = doc.GetPage(i);
                var page = b.AddPage(doc, i);
                var transparent = TryAddTransparency(page, d.Style.Opacity);
                lightened |= !transparent;
                // [before: background marks; q] [original content, untouched] [after: Q; overlay marks, header, footer]
                page.NewContentStreamBefore();
                if (background) Draw(page, d, font, bold, source, i, doc.NumberOfPages, transparent, logo, marks: true, frame: false);
                page.CurrentStream.Operations.Add(Push.Value);
                page.SelectContentStream(page.ContentStreams.Count - 1);
                page.NewContentStreamAfter();
                page.CurrentStream.Operations.Add(Pop.Value);
                Draw(page, d, font, bold, source, i, doc.NumberOfPages, transparent, logo, marks: !background, frame: true);
            }
            if (doc.TryGetBookmarks(out var bookmarks)) b.Bookmarks = bookmarks;
            if (lightened) notes.Add("Một số trang PDF không hỗ trợ độ trong suốt – watermark dùng màu nhạt tương đương.");
            if (background) notes.Add("Watermark nền nằm dưới nội dung: trang có ảnh phủ kín (bản scan) có thể che mất watermark nền.");
            var bytes = b.Build();
            using (var check = PdfDocument.Open(bytes))
                if (check.NumberOfPages != doc.NumberOfPages) return new(file, false, ["Không đóng được watermark PDF an toàn – tệp giữ nguyên."]);
            return new(file with { Content = bytes }, true, notes);
        }
    }

    private static void CopyInformation(PdfDocument doc, PdfDocumentBuilder b, WatermarkDecision d)
    {
        var info = doc.Information;
        b.DocumentInformation.Title = info.Title;
        b.DocumentInformation.Author = info.Author;
        b.DocumentInformation.Subject = info.Subject;
        b.DocumentInformation.Keywords = info.Keywords;
        b.DocumentInformation.Creator = info.Creator;
        if (d.Invisible && d.InvisibleMark is { } mark) b.DocumentInformation.CustomMetadata["ConbaseWatermark"] = mark;
    }

    /// <summary>Adds an ExtGState with fill/stroke alpha to the page resources (PdfPig exposes no API for it – the page dictionary is extended directly;
    /// the field is checked by the unit tests, so a library upgrade that renames it fails a test instead of silently losing transparency).</summary>
    private static bool TryAddTransparency(PdfPageBuilder page, double opacity)
    {
        if (PageDictionaryField?.GetValue(page) is not Dictionary<NameToken, IToken> pd) return false;
        if (!pd.TryGetValue(NameToken.Resources, out var res) || res is not DictionaryToken resources) return false;
        var data = resources.Data.ToDictionary(k => NameToken.Create(k.Key), k => k.Value);
        var states = new Dictionary<NameToken, IToken>();
        if (data.TryGetValue(NameToken.ExtGState, out var existing))
        {
            if (existing is not DictionaryToken ext) return false; // indirect ExtGState dictionary: not merged
            foreach (var kv in ext.Data) states[NameToken.Create(kv.Key)] = kv.Value;
        }
        var a = new NumericToken(Math.Round(Math.Clamp(opacity, 0.02, 1), 3));
        states[NameToken.Create(GsName)] = new DictionaryToken(new Dictionary<NameToken, IToken> { [NameToken.Create("ca")] = a, [NameToken.Create("CA")] = a });
        data[NameToken.ExtGState] = new DictionaryToken(states);
        pd[NameToken.Resources] = new DictionaryToken(data);
        return true;
    }

    private static double Width(PdfPageBuilder page, string text, double size, PdfDocumentBuilder.AddedFont font)
    {
        var letters = page.MeasureText(text, size, new PdfPoint(0, 0), font);
        return letters.Count == 0 ? 0 : letters[^1].EndBaseLine.X - letters[0].StartBaseLine.X;
    }

    /// <summary>Viewer-space → user-space transform for rotated pages (/Rotate 90/180/270) and media boxes not at the origin.</summary>
    private static (double W, double H, double[] Matrix) ViewerSpace(Page source)
    {
        var box = source.MediaBox.Bounds;
        double w = box.Width, h = box.Height, x0 = box.Left, y0 = box.Bottom;
        return source.Rotation.Value switch
        {
            90 => (h, w, [0, 1, -1, 0, x0 + w, y0]),
            180 => (w, h, [-1, 0, 0, -1, x0 + w, y0 + h]),
            270 => (h, w, [0, -1, 1, 0, x0, y0 + h]),
            _ => (w, h, [1, 0, 0, 1, x0, y0]),
        };
    }

    private static void Draw(PdfPageBuilder page, WatermarkDecision d, PdfDocumentBuilder.AddedFont font, PdfDocumentBuilder.AddedFont bold, Page source,
        int pageNo, int pageCount, bool transparent, LogoState logo, bool marks, bool frame)
    {
        var s = d.Style;
        var (w, h, m) = ViewerSpace(source);
        var ops = page.CurrentStream.Operations;
        ops.Add(Push.Value);
        ops.Add(new ModifyCurrentTransformationMatrix(m));
        if (marks)
        {
            ops.Add(Push.Value);
            if (transparent) ops.Add(new SetGraphicsStateParametersFromDictionary(NameToken.Create(GsName)));
            var (r, g, bl) = transparent ? WatermarkApplier.Rgb(s.ColorHex) : WatermarkApplier.OverWhite(s.ColorHex, s.Opacity);
            page.SetTextAndFillColor(r, g, bl);
            Marks(page, d, bold, w, h, logo);
            page.ResetColor();
            ops.Add(Pop.Value);
        }
        if (frame)
        {
            // header / footer: readable small text (not transparent), page numbers on every page
            var (hr, hg, hb) = WatermarkApplier.Rgb(s.ColorHex);
            page.SetTextAndFillColor(hr, hg, hb);
            const double small = 7.5;
            if (d.HeaderText is { Length: > 0 } header)
            {
                var text = Fit(page, header, small, bold, w - 48);
                page.AddText(text, small, new PdfPoint((w - Width(page, text, small, bold)) / 2, h - 14), bold);
            }
            var label = $"Trang {pageNo}/{pageCount}";
            var labelWidth = Width(page, label, small, font);
            if (d.FooterText is { Length: > 0 } footer)
                page.AddText(Fit(page, footer, small, font, w - 72 - labelWidth), small, new PdfPoint(24, 9), font);
            page.AddText(label, small, new PdfPoint(w - 24 - labelWidth, 9), font);
            page.ResetColor();
        }
        ops.Add(Pop.Value);
    }

    private static string Fit(PdfPageBuilder page, string text, double size, PdfDocumentBuilder.AddedFont font, double max)
    {
        if (Width(page, text, size, font) <= max) return text;
        var t = text;
        while (t.Length > 4 && Width(page, t + "…", size, font) > max) t = t[..^1];
        return t.TrimEnd() + "…";
    }

    private static void Marks(PdfPageBuilder page, WatermarkDecision d, PdfDocumentBuilder.AddedFont font, double w, double h, LogoState logo)
    {
        var s = d.Style;
        var ops = page.CurrentStream.Operations;
        var pattern = s.Position == WatermarkPositions.FullPagePattern;
        var size = pattern ? Math.Max(8, s.FontSize * 0.6) : s.FontSize;
        var textWidth = Width(page, d.Text, size, font);
        var angle = -s.RotationDegrees * Math.PI / 180; // designer angles are screen angles (y down); PDF user space has y up
        double cos = Math.Cos(angle), sin = Math.Sin(angle);

        void TextAt(double cx, double cy, double rcos, double rsin, double dx)
        {
            ops.Add(Push.Value);
            ops.Add(new ModifyCurrentTransformationMatrix([rcos, rsin, -rsin, rcos, cx, cy]));
            page.AddText(d.Text, size, new PdfPoint(dx, -size / 3), font);
            ops.Add(Pop.Value);
        }

        if (WatermarkPositions.IsRepeat(s.Position))
        {
            var stepX = Math.Max(textWidth + 40, s.SpacingX * (pattern ? 0.6 : 1));
            var stepY = Math.Max(size * 2.2, s.SpacingY * (pattern ? 0.5 : 1));
            foreach (var (x, y) in WatermarkApplier.Tiles(w, h, stepX, stepY, pattern))
            {
                // tile origin in the rotated frame around the page centre
                var px = w / 2 + x * cos - y * sin;
                var py = h / 2 + x * sin + y * cos;
                if (px < -stepX || px > w + stepX || py < -stepX || py > h + stepX) continue;
                TextAt(px, py, cos, sin, -textWidth / 2);
            }
            logo.Draw(page, w / 2 - w * 0.15, h / 2 - w * 0.15, w * 0.3);
            return;
        }

        // a single mark is shrunk to stay on the page
        var limit = WatermarkApplier.SingleLimit(w, h, angle, s.Position == WatermarkPositions.Center);
        if (textWidth > limit) { size *= limit / textWidth; textWidth = limit; }
        const double margin = 36;
        var (ax, ay, dx) = s.Position switch
        {
            WatermarkPositions.TopLeft => (margin, h - margin - size, 0.0),
            WatermarkPositions.TopRight => (w - margin, h - margin - size, -textWidth),
            WatermarkPositions.BottomLeft => (margin, margin + size, 0.0),
            WatermarkPositions.BottomRight => (w - margin, margin + size, -textWidth),
            _ => (w / 2, h / 2, -textWidth / 2),
        };
        TextAt(ax, ay, cos, sin, dx);
        if (logo.Present)
        {
            var side = s.Position == WatermarkPositions.Center ? w * 0.25 : 56;
            var lx = s.Position switch
            {
                WatermarkPositions.TopLeft or WatermarkPositions.BottomLeft => margin,
                WatermarkPositions.TopRight or WatermarkPositions.BottomRight => w - margin - side,
                _ => w / 2 - side / 2,
            };
            var ly = s.Position switch
            {
                WatermarkPositions.TopLeft or WatermarkPositions.TopRight => ay - side - size,
                WatermarkPositions.BottomLeft or WatermarkPositions.BottomRight => ay + size * 1.5,
                _ => h / 2 + size * 1.5,
            };
            logo.Draw(page, lx, ly, side);
        }
    }

    /// <summary>The logo is embedded once and drawn on every page, fitted into a square of the given side keeping its aspect ratio.</summary>
    private sealed class LogoState(byte[]? bytes, string? contentType)
    {
        private readonly (int Width, int Height)? size = bytes is null ? null : ImageWatermarker.Size(bytes);
        private PdfPageBuilder.AddedImage? added;
        public bool Present => bytes is not null && size is not null;

        public void Draw(PdfPageBuilder page, double x, double y, double side)
        {
            if (!Present) return;
            var (iw, ih) = size!.Value;
            var (lw, lh) = iw >= ih ? (side, side * ih / iw) : (side * iw / ih, side);
            var rect = new PdfRectangle(x, y, x + lw, y + lh);
            if (added is null) added = contentType == "image/jpeg" ? page.AddJpeg(bytes!, rect) : page.AddPng(bytes!, rect);
            else page.AddImage(added, rect);
        }
    }

    /// <summary>One A4 page that looks like a Conbase report (title, metadata, a table) for the designer preview.</summary>
    public static byte[] Sample()
    {
        var b = new PdfDocumentBuilder();
        var font = b.AddTrueTypeFont(WatermarkApplier.Regular.Value);
        var bold = b.AddTrueTypeFont(WatermarkApplier.Bold.Value);
        var p = b.AddPage(PageSize.A4);
        double w = p.PageSize.Width, h = p.PageSize.Height, y = h - 60;
        p.AddText("BÁO CÁO MẪU – XEM TRƯỚC WATERMARK", 15, new PdfPoint(40, y), bold);
        y -= 20;
        p.SetTextAndFillColor(90, 90, 90);
        p.AddText("Dữ liệu minh họa để xem trước, không phải số liệu thật.", 9, new PdfPoint(40, y), font);
        p.ResetColor();
        y -= 30;
        string[] head = ["STT", "Hạng mục", "Đơn vị", "Khối lượng"];
        double[] cols = [40, 80, 330, 420];
        p.SetTextAndFillColor(235, 238, 243);
        p.DrawRectangle(new PdfPoint(36, y - 6), w - 72, 20, 0.5, true);
        p.ResetColor();
        for (var c = 0; c < head.Length; c++) p.AddText(head[c], 9, new PdfPoint(cols[c], y), bold);
        for (var r = 1; r <= 18; r++)
        {
            y -= 22;
            p.DrawLine(new PdfPoint(36, y - 6), new PdfPoint(w - 36, y - 6), 0.3);
            string[] row = [r.ToString(System.Globalization.CultureInfo.InvariantCulture), $"Hạng mục minh họa {r}", "m³", "—"];
            for (var c = 0; c < row.Length; c++) p.AddText(row[c], 9, new PdfPoint(cols[c], y), font);
        }
        return b.Build();
    }
}
