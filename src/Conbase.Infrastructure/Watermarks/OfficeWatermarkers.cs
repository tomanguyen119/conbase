using System.Globalization;
using System.Security;
using System.Text;
using Conbase.Application.Security;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.CustomProperties;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.VariantTypes;
using SkiaSharp;
using P = DocumentFormat.OpenXml.Presentation;
using S = DocumentFormat.OpenXml.Spreadsheet;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Conbase.Infrastructure.Watermarks;

/// <summary>Invisible mark for Office files: a custom document property (File → Properties → Custom). Plain metadata – anyone can delete it.</summary>
internal static class OfficeMetadata
{
    public const string PropertyName = "ConbaseWatermark";
    private const string FormatId = "{D5CDD505-2E9C-101B-9397-08002B2CF9AE}";

    public static void Set(CustomFilePropertiesPart part, string value)
    {
        part.Properties ??= new Properties();
        var props = part.Properties;
        foreach (var old in props.Elements<CustomDocumentProperty>().Where(p => p.Name?.Value == PropertyName).ToList()) old.Remove();
        var pid = props.Elements<CustomDocumentProperty>().Select(p => p.PropertyId?.Value ?? 1).DefaultIfEmpty(1).Max() + 1;
        props.AppendChild(new CustomDocumentProperty(new VTLPWSTR(value)) { FormatId = FormatId, PropertyId = Math.Max(2, pid), Name = PropertyName });
    }

    public static byte[] Edit(byte[] content, Func<MemoryStream, bool> edit, out bool changed)
    {
        var ms = new MemoryStream();
        ms.Write(content);
        ms.Position = 0;
        changed = edit(ms);
        return changed ? ms.ToArray() : content;
    }
}

/// <summary>
/// XLSX: Excel has no page watermark, so (spec §39.2) the mark goes into the header/footer of every worksheet and chart sheet (shown in Page
/// Layout view and on paper, with page numbers) and, for repeated positions, into a sheet background picture (screen only – Excel never prints
/// it). Only the worksheet XML (headerFooter, picture) and the custom properties are touched; every other part of the package – formulas,
/// pivot caches, charts, data validation, conditional formatting, merged cells, defined names, styles – is copied byte for byte.
/// </summary>
public static class XlsxWatermarker
{
    private static readonly string[] AfterHeaderFooter = ["rowBreaks", "colBreaks", "customProperties", "cellWatches", "ignoredErrors", "smartTags", "drawing",
        "legacyDrawing", "legacyDrawingHF", "drawingHF", "picture", "oleObjects", "controls", "webPublishItems", "tableParts", "extLst"];
    private static readonly string[] AfterPicture = ["oleObjects", "controls", "webPublishItems", "tableParts", "extLst"];

    public static WatermarkApplication Apply(ExportFile file, WatermarkDecision d)
    {
        var notes = new List<string>();
        var bytes = OfficeMetadata.Edit(file.Content, ms =>
        {
            using var doc = SpreadsheetDocument.Open(ms, true);
            var wb = doc.WorkbookPart ?? throw new InvalidDataException("no workbook");
            var sheets = 0;
            byte[]? tile = null;
            var repeat = WatermarkPositions.IsRepeat(d.Style.Position) || d.Style.Layer == WatermarkLayers.Background;
            foreach (var part in wb.WorksheetParts)
            {
                var ws = part.Worksheet;
                Stamp(ws, d);
                if (repeat)
                {
                    if (ws.Elements<S.Picture>().Any()) notes.Add("Trang tính đã có ảnh nền – giữ nguyên ảnh nền cũ, chỉ đóng watermark ở header/footer.");
                    else
                    {
                        tile ??= Tile(d);
                        var image = part.AddImagePart(ImagePartType.Png);
                        using (var s = new MemoryStream(tile)) image.FeedData(s);
                        Insert(ws, new S.Picture { Id = part.GetIdOfPart(image) }, AfterPicture);
                    }
                }
                sheets++;
            }
            foreach (var part in wb.ChartsheetParts)
            {
                Stamp(part.Chartsheet, d);
                sheets++;
            }
            if (sheets == 0) return false;
            if (d.Invisible && d.InvisibleMark is { } mark) OfficeMetadata.Set(doc.CustomFilePropertiesPart ?? doc.AddCustomFilePropertiesPart(), mark);
            return true;
        }, out var changed);
        if (!changed) return new(file, false, ["Tệp Excel không có trang tính – tệp giữ nguyên."]);
        if (WatermarkPositions.IsRepeat(d.Style.Position))
            notes.Add("Excel: watermark chéo là ảnh nền trang tính (chỉ hiện trên màn hình, Excel không in ảnh nền); bản in có watermark ở header/footer.");
        else notes.Add("Excel: watermark nằm ở header/footer của từng trang tính (xem ở chế độ Page Layout và khi in).");
        return new(file with { Content = bytes }, true, notes.Distinct().ToList());
    }

    private static void Insert(OpenXmlCompositeElement parent, OpenXmlElement child, string[] after)
    {
        var next = parent.ChildElements.FirstOrDefault(c => after.Contains(c.LocalName));
        if (next is null) parent.AppendChild(child);
        else parent.InsertBefore(child, next);
    }

    private static void Stamp(OpenXmlCompositeElement sheet, WatermarkDecision d)
    {
        var hf = sheet.GetFirstChild<S.HeaderFooter>();
        if (hf is null)
        {
            hf = new S.HeaderFooter();
            Insert(sheet, hf, AfterHeaderFooter);
        }
        hf.OddHeader = new S.OddHeader(Header(hf.OddHeader?.Text, d));
        hf.OddFooter = new S.OddFooter(Footer(hf.OddFooter?.Text, d));
        if (hf.DifferentOddEven?.Value == true)
        {
            hf.EvenHeader = new S.EvenHeader(Header(hf.EvenHeader?.Text, d));
            hf.EvenFooter = new S.EvenFooter(Footer(hf.EvenFooter?.Text, d));
        }
        if (hf.DifferentFirst?.Value == true)
        {
            hf.FirstHeader = new S.FirstHeader(Header(hf.FirstHeader?.Text, d));
            hf.FirstFooter = new S.FirstFooter(Footer(hf.FirstFooter?.Text, d));
        }
    }

    public static string Escape(string s) => s.Replace("&", "&&");

    /// <summary>Splits an Excel header/footer string into its left / centre / right sections (formatting codes are kept as they are).</summary>
    public static (string L, string C, string R) Sections(string? code)
    {
        var parts = new Dictionary<char, StringBuilder> { ['L'] = new(), ['C'] = new(), ['R'] = new() };
        var current = 'C';
        var s = code ?? "";
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '&' && i + 1 < s.Length)
            {
                var n = s[i + 1];
                if (n is 'L' or 'C' or 'R') { current = n; i++; continue; }
                parts[current].Append(s[i]).Append(n);
                i++;
                continue;
            }
            parts[current].Append(s[i]);
        }
        return (parts['L'].ToString(), parts['C'].ToString(), parts['R'].ToString());
    }

    private static string Join(string l, string c, string r)
    {
        var sb = new StringBuilder();
        if (l.Length > 0) sb.Append("&L").Append(l);
        if (c.Length > 0) sb.Append("&C").Append(c);
        if (r.Length > 0) sb.Append("&R").Append(r);
        return sb.ToString();
    }

    private static string Styled(WatermarkDecision d, string text, bool bold, int size) =>
        $"&\"{d.Style.FontFamily},{(bold ? "Bold" : "Regular")}\"&{size}&K{d.Style.ColorHex.TrimStart('#').ToUpperInvariant()}{Escape(text)}";

    /// <summary>Excel allows 255 characters per header/footer: our text is shortened, the existing sections are never cut.</summary>
    private static string Fit(Func<string, string> build, string text)
    {
        var t = text;
        while (true)
        {
            var result = build(t);
            if (result.Length <= 255 || t.Length <= 8) return result.Length <= 255 ? result : result[..255];
            t = t[..Math.Max(8, t.Length - Math.Max(4, result.Length - 255))].TrimEnd() + "…";
        }
    }

    private static string Header(string? existing, WatermarkDecision d)
    {
        var (l, c, r) = Sections(existing);
        var label = d.HeaderText is { Length: > 0 } h && !d.Text.Contains(h, StringComparison.OrdinalIgnoreCase) ? h + " – " : "";
        return Fit(t =>
        {
            var mark = Styled(d, t, true, 11);
            if (c.Length == 0) return Join(l, mark, r);
            if (r.Length == 0) return Join(l, c, mark);
            if (l.Length == 0) return Join(mark, c, r);
            return Join(l, mark + "\n" + c, r);
        }, label + d.Text);
    }

    private static string Footer(string? existing, WatermarkDecision d)
    {
        var (l, c, r) = Sections(existing);
        var text = d.FooterText is { Length: > 0 } f ? f : d.Text;
        if (r.Length == 0) r = "Trang &P/&N";
        return Fit(t =>
        {
            var mark = Styled(d, t, false, 8);
            if (l.Length == 0) return Join(mark, c, r);
            if (c.Length == 0) return Join(l, mark, r);
            return Join(l + "\n" + mark, c, r);
        }, text);
    }

    /// <summary>A transparent tile with the rotated text (and logo) for the sheet background.</summary>
    private static byte[] Tile(WatermarkDecision d)
    {
        const int w = 900, h = 600;
        using var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(SKColors.Transparent);
            ImageWatermarker.Draw(canvas, w, h, d with { HeaderText = null, FooterText = null,
                Style = d.Style with { Position = WatermarkPositions.Center, FontSize = Math.Min(d.Style.FontSize, 30) } });
        }
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}

/// <summary>
/// DOCX: the standard Word watermark – a VML text shape (or a washed-out picture for the logo) anchored in the header, behind the text – in every
/// header used by the document (default, first-page and even-page headers of each section; a header is created for the first section when it
/// has none) plus a security footer line. Existing header/footer content, sections, page setup and the body are not changed.
/// </summary>
internal static class DocxWatermarker
{
    private const string Ns = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:v=\"urn:schemas-microsoft-com:vml\" "
                              + "xmlns:o=\"urn:schemas-microsoft-com:office:office\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"";

    private const string TextShapeType = """<v:shapetype id="_x0000_t136" coordsize="21600,21600" o:spt="136" adj="10800" path="m@7,l@8,m@5,21600l@6,21600e"><v:formulas><v:f eqn="sum #0 0 10800"/><v:f eqn="prod #0 2 1"/><v:f eqn="sum 21600 0 @1"/><v:f eqn="sum 0 0 @2"/><v:f eqn="sum 21600 0 @3"/><v:f eqn="if @0 @3 0"/><v:f eqn="if @0 21600 @1"/><v:f eqn="if @0 0 @2"/><v:f eqn="if @0 @4 21600"/><v:f eqn="mid @5 @6"/><v:f eqn="mid @8 @5"/><v:f eqn="mid @7 @8"/><v:f eqn="mid @6 @7"/><v:f eqn="sum @6 0 @5"/></v:formulas><v:path textpathok="t" o:connecttype="custom" o:connectlocs="@9,0;@10,10800;@11,21600;@12,10800" o:connectangles="270,180,90,0"/><v:textpath on="t" fitshape="t"/><v:handles><v:h position="#0,bottomRight" xrange="6629,14971"/></v:handles><o:lock v:ext="edit" text="t" shapetype="t"/></v:shapetype>""";

    private const string PictureShapeType = """<v:shapetype id="_x0000_t75" coordsize="21600,21600" o:spt="75" o:preferrelative="t" path="m@4@5l@4@11@9@11@9@5xe" filled="f" stroked="f"><v:stroke joinstyle="miter"/><v:formulas><v:f eqn="if lineDrawn pixelLineWidth 0"/><v:f eqn="sum @0 1 0"/><v:f eqn="sum 0 0 @1"/><v:f eqn="prod @2 1 2"/><v:f eqn="prod @3 21600 pixelWidth"/><v:f eqn="prod @3 21600 pixelHeight"/><v:f eqn="sum @0 0 1"/><v:f eqn="prod @6 1 2"/><v:f eqn="prod @7 21600 pixelWidth"/><v:f eqn="sum @8 21600 0"/><v:f eqn="prod @7 21600 pixelHeight"/><v:f eqn="sum @10 21600 0"/></v:formulas><v:path o:extrusionok="f" gradientshapeok="t" o:connecttype="rect"/><o:lock v:ext="edit" aspectratio="t"/></v:shapetype>""";

    public static WatermarkApplication Apply(ExportFile file, WatermarkDecision d)
    {
        var notes = new List<string>();
        var stamped = 0;
        var bytes = OfficeMetadata.Edit(file.Content, ms =>
        {
            using var doc = WordprocessingDocument.Open(ms, true);
            var main = doc.MainDocumentPart ?? throw new InvalidDataException("no document");
            var body = main.Document?.Body ?? throw new InvalidDataException("no body");
            var sections = body.Descendants<W.SectionProperties>().ToList();
            if (sections.Count == 0)
            {
                var last = new W.SectionProperties();
                body.AppendChild(last);
                sections.Add(last);
            }
            var evenAndOdd = main.DocumentSettingsPart?.Settings?.GetFirstChild<W.EvenAndOddHeaders>() is not null;
            var doneHeaders = new HashSet<string>();
            var doneFooters = new HashSet<string>();
            for (var i = 0; i < sections.Count; i++)
            {
                var sect = sections[i];
                var types = new List<W.HeaderFooterValues> { W.HeaderFooterValues.Default };
                if (sect.GetFirstChild<W.TitlePage>() is { } tp && (tp.Val is null || tp.Val.Value)) types.Add(W.HeaderFooterValues.First);
                if (evenAndOdd) types.Add(W.HeaderFooterValues.Even);
                foreach (var type in types)
                {
                    var hRef = sect.Elements<W.HeaderReference>().FirstOrDefault(r => (r.Type?.Value ?? W.HeaderFooterValues.Default) == type);
                    if (hRef?.Id?.Value is { } hid)
                    {
                        if (doneHeaders.Add(hid) && main.GetPartById(hid) is HeaderPart hp) { StampHeader(hp, d, ++stamped); }
                    }
                    else if (i == 0)
                    {
                        // the first section has no header of this kind: create one holding only the watermark (later sections inherit it)
                        var hp = main.AddNewPart<HeaderPart>();
                        hp.Header = new W.Header();
                        StampHeader(hp, d, ++stamped);
                        sect.PrependChild(new W.HeaderReference { Type = type, Id = main.GetIdOfPart(hp) });
                        doneHeaders.Add(main.GetIdOfPart(hp));
                    }
                    var fRef = sect.Elements<W.FooterReference>().FirstOrDefault(r => (r.Type?.Value ?? W.HeaderFooterValues.Default) == type);
                    if (d.FooterText is not { Length: > 0 } footer) continue;
                    if (fRef?.Id?.Value is { } fid)
                    {
                        if (doneFooters.Add(fid) && main.GetPartById(fid) is FooterPart fp) fp.Footer!.AppendChild(Line(footer, d, false));
                    }
                    else if (i == 0)
                    {
                        var fp = main.AddNewPart<FooterPart>();
                        fp.Footer = new W.Footer(Line(footer, d, false));
                        var after = sect.Elements<W.HeaderReference>().LastOrDefault();
                        var reference = new W.FooterReference { Type = type, Id = main.GetIdOfPart(fp) };
                        if (after is null) sect.PrependChild(reference); else sect.InsertAfter(reference, after);
                        doneFooters.Add(main.GetIdOfPart(fp));
                    }
                }
            }
            if (d.Invisible && d.InvisibleMark is { } mark) OfficeMetadata.Set(doc.CustomFilePropertiesPart ?? doc.AddCustomFilePropertiesPart(), mark);
            return stamped > 0;
        }, out var changed);
        if (!changed) return new(file, false, ["Không tìm thấy vị trí header để đóng watermark – tệp Word giữ nguyên."]);
        if (WatermarkPositions.IsRepeat(d.Style.Position)) notes.Add("Word: watermark là một dòng chữ chéo lớn giữa trang (kiểu watermark chuẩn của Word), không lặp dạng lưới.");
        return new(file with { Content = bytes }, true, notes);
    }

    private static W.Paragraph Line(string text, WatermarkDecision d, bool bold)
    {
        var color = d.Style.ColorHex.TrimStart('#').ToUpperInvariant();
        var props = new W.RunProperties(new W.RunFonts { Ascii = d.Style.FontFamily, HighAnsi = d.Style.FontFamily, ComplexScript = d.Style.FontFamily },
            new W.Color { Val = color }, new W.FontSize { Val = "16" });
        if (bold) props.PrependChild(new W.Bold());
        return new W.Paragraph(new W.ParagraphProperties(new W.Justification { Val = W.JustificationValues.Center }),
            new W.Run(props, new W.Text(text) { Space = SpaceProcessingModeValues.Preserve }));
    }

    private static string Num(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static (string H, string V, double Width) Anchor(WatermarkDecision d) => d.Style.Position switch
    {
        WatermarkPositions.TopLeft => ("left", "top", 220),
        WatermarkPositions.TopRight => ("right", "top", 220),
        WatermarkPositions.BottomLeft => ("left", "bottom", 220),
        WatermarkPositions.BottomRight => ("right", "bottom", 220),
        _ => ("center", "center", 468),
    };

    private static void StampHeader(HeaderPart part, WatermarkDecision d, int n)
    {
        var s = d.Style;
        var (hPos, vPos, width) = Anchor(d);
        var height = Math.Max(24, Math.Min(width / Math.Max(4, d.Text.Length) * 1.9, 160));
        var rotation = ((int)Math.Round(s.RotationDegrees) % 360 + 360) % 360; // VML: degrees clockwise, same sense as the designer
        var style = $"position:absolute;margin-left:0;margin-top:0;width:{Num(width)}pt;height:{Num(height)}pt;rotation:{rotation};z-index:-{251650000 + n};"
                    + $"mso-position-horizontal:{hPos};mso-position-horizontal-relative:margin;mso-position-vertical:{vPos};mso-position-vertical-relative:margin";
        var font = SecurityElement.Escape(s.FontFamily);
        var text = SecurityElement.Escape(d.Text);
        var opacity = Num(Math.Clamp(s.Opacity, 0.02, 1));
        var shape = $"""<w:r {Ns}><w:rPr><w:noProof/></w:rPr><w:pict>{TextShapeType}<v:shape id="ConbaseWatermark{n}" type="#_x0000_t136" style="{style}" o:allowincell="f" fillcolor="{s.ColorHex}" stroked="f"><v:fill opacity="{opacity}"/><v:textpath style="font-family:&quot;{font}&quot;;font-size:1pt" string="{text}"/></v:shape></w:pict></w:r>""";
        var header = part.Header!;
        var runs = new List<OpenXmlElement> { new W.Run(shape) };
        if (s.Logo is { } logo && ImageWatermarker.Size(logo) is { } size)
        {
            var image = part.AddImagePart(s.LogoContentType == "image/jpeg" ? ImagePartType.Jpeg : ImagePartType.Png);
            using (var st = new MemoryStream(logo)) image.FeedData(st);
            var lw = 160.0;
            var lh = lw * size.Height / size.Width;
            var logoStyle = $"position:absolute;margin-left:0;margin-top:0;width:{Num(lw)}pt;height:{Num(lh)}pt;z-index:-{251640000 + n};"
                            + "mso-position-horizontal:center;mso-position-horizontal-relative:margin;mso-position-vertical:center;mso-position-vertical-relative:margin";
            runs.Add(new W.Run($"""<w:r {Ns}><w:rPr><w:noProof/></w:rPr><w:pict>{PictureShapeType}<v:shape id="ConbaseWatermarkLogo{n}" type="#_x0000_t75" style="{logoStyle}" o:allowincell="f"><v:imagedata r:id="{part.GetIdOfPart(image)}" o:title="" gain="19661f" blacklevel="22938f"/></v:shape></w:pict></w:r>"""));
        }
        // the anchor runs go into the first existing paragraph (no extra blank line in the header); a header without paragraphs gets one
        var target = header.Elements<W.Paragraph>().FirstOrDefault();
        if (target is null)
        {
            target = new W.Paragraph();
            header.AppendChild(target);
        }
        foreach (var run in runs) target.AppendChild(run);
        if (d.HeaderText is { Length: > 0 } label) header.AppendChild(Line(label, d, true));
    }
}

/// <summary>
/// PPTX: a locked, non-selectable text box on every slide master (and on layouts / slides that hide the master's shapes, so no slide is left
/// unmarked) plus a small footer line. Like any master shape it sits under the slide content: a slide picture covering the whole slide hides it.
/// </summary>
internal static class PptxWatermarker
{
    private const string Ns = "xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"";

    public static WatermarkApplication Apply(ExportFile file, WatermarkDecision d)
    {
        var count = 0;
        var bytes = OfficeMetadata.Edit(file.Content, ms =>
        {
            using var doc = PresentationDocument.Open(ms, true);
            var pres = doc.PresentationPart ?? throw new InvalidDataException("no presentation");
            var size = pres.Presentation?.SlideSize;
            long cx = size?.Cx?.Value ?? 12192000, cy = size?.Cy?.Value ?? 6858000;
            foreach (var master in pres.SlideMasterParts)
            {
                if (master.SlideMaster?.CommonSlideData?.ShapeTree is { } tree) { Add(tree, d, cx, cy); count++; }
                foreach (var layout in master.SlideLayoutParts)
                    if (layout.SlideLayout is { } sl && sl.ShowMasterShapes?.Value == false && sl.CommonSlideData?.ShapeTree is { } lt) { Add(lt, d, cx, cy); count++; }
            }
            foreach (var slide in pres.SlideParts)
                if (slide.Slide is { } s && s.ShowMasterShapes?.Value == false && s.CommonSlideData?.ShapeTree is { } st) { Add(st, d, cx, cy); count++; }
            if (count == 0) return false;
            if (d.Invisible && d.InvisibleMark is { } mark) OfficeMetadata.Set(doc.CustomFilePropertiesPart ?? doc.AddCustomFilePropertiesPart(), mark);
            return true;
        }, out var changed);
        return changed
            ? new(file with { Content = bytes }, true, ["PowerPoint: watermark nằm trên slide master (dưới nội dung slide)."])
            : new(file, false, ["Tệp PowerPoint không có slide master – tệp giữ nguyên."]);
    }

    private static void Add(P.ShapeTree tree, WatermarkDecision d, long cx, long cy)
    {
        var s = d.Style;
        var next = tree.Descendants<P.NonVisualDrawingProperties>().Select(p => p.Id?.Value ?? 0u).DefaultIfEmpty(1u).Max() + 1;
        var color = s.ColorHex.TrimStart('#').ToUpperInvariant();
        var alpha = (int)Math.Round(Math.Clamp(s.Opacity, 0.02, 1) * 100000);
        var rot = (((long)Math.Round(s.RotationDegrees * 60000) % 21600000) + 21600000) % 21600000;
        var corner = s.Position is WatermarkPositions.TopLeft or WatermarkPositions.TopRight or WatermarkPositions.BottomLeft or WatermarkPositions.BottomRight;
        long w = corner ? cx / 3 : cx * 9 / 10, h = corner ? cy / 8 : cy / 4;
        var x = s.Position switch { WatermarkPositions.TopLeft or WatermarkPositions.BottomLeft => cx / 30, WatermarkPositions.TopRight or WatermarkPositions.BottomRight => cx - w - cx / 30, _ => (cx - w) / 2 };
        var y = s.Position switch { WatermarkPositions.TopLeft or WatermarkPositions.TopRight => cy / 30, WatermarkPositions.BottomLeft or WatermarkPositions.BottomRight => cy - h - cy / 12, _ => (cy - h) / 2 };
        var sz = (int)Math.Round(Math.Clamp(s.FontSize * (corner ? 0.6 : 1.4), 8, 200) * 100);
        tree.AppendChild(Box(next, "Conbase Watermark", d.Text, s.FontFamily, color, alpha, sz, true, rot, x, y, w, h));
        if (d.FooterText is { Length: > 0 } footer)
            tree.AppendChild(Box(next + 1, "Conbase Watermark Footer", footer, s.FontFamily, color, Math.Max(alpha, 60000), 900, false, 0, cx / 30, cy - cy / 16, cx * 14 / 15, cy / 20));
    }

    private static P.Shape Box(uint id, string name, string text, string font, string color, int alpha, int sz, bool bold, long rot, long x, long y, long w, long h)
    {
        var f = SecurityElement.Escape(font);
        return new P.Shape($"""<p:sp {Ns}><p:nvSpPr><p:cNvPr id="{id}" name="{name}"/><p:cNvSpPr txBox="1"><a:spLocks noGrp="1" noSelect="1" noRot="1" noMove="1" noResize="1" noTextEdit="1"/></p:cNvSpPr><p:nvPr userDrawn="1"/></p:nvSpPr><p:spPr><a:xfrm rot="{rot}"><a:off x="{x}" y="{y}"/><a:ext cx="{w}" cy="{h}"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom><a:noFill/></p:spPr><p:txBody><a:bodyPr wrap="square" anchor="ctr"/><a:lstStyle/><a:p><a:pPr algn="ctr"/><a:r><a:rPr lang="vi-VN" sz="{sz}" b="{(bold ? 1 : 0)}"><a:solidFill><a:srgbClr val="{color}"><a:alpha val="{alpha}"/></a:srgbClr></a:solidFill><a:latin typeface="{f}"/><a:cs typeface="{f}"/></a:rPr><a:t>{SecurityElement.Escape(text)}</a:t></a:r></a:p></p:txBody></p:sp>""");
    }
}
