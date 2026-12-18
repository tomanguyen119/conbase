using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Xml.Linq;
using ClosedXML.Excel;
using Conbase.Application.Analytics.Semantic;
using Conbase.Application.Security;
using Conbase.Infrastructure.Contracts;
using Conbase.Infrastructure.Exports;
using Conbase.Infrastructure.Watermarks;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using SkiaSharp;
using ExportFormats = Conbase.Application.Security.ExportFormats;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Writer;
using P = DocumentFormat.OpenXml.Presentation;
using S = DocumentFormat.OpenXml.Spreadsheet;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Conbase.Tests.Unit;

/// <summary>V090 – format appliers: the mark is where each format can carry it, and nothing else in the file changes (spec §39, §44.5–10).</summary>
public class WatermarkApplierTests
{
    private static readonly WatermarkApplier Applier = new();
    private static readonly DateTime At = new(2026, 12, 14, 3, 30, 0, DateTimeKind.Utc);

    private static WatermarkDecision D(string position = WatermarkPositions.DiagonalRepeat, bool invisible = true, byte[]? logo = null,
        string text = "CONFIDENTIAL – NGUYỄN VĂN A – ABC CONSTRUCTION – 14/12/2026") =>
        new(true, text, "CONFIDENTIAL", "Tài liệu mật – không phát tán", new WatermarkStyle("Arial", 28, "#B91C1C", 0.2, -35, position, 260, 180, logo,
            logo is null ? null : "image/png"), 4, 7, null, [])
        {
            Classification = "CONFIDENTIAL", Invisible = invisible, InvisibleMark = invisible ? "conbase-wm;t=5;u=7;v=7" : null, ExportedBy = "Nguyễn Văn A",
            ExportedAt = At,
        };

    private static void Dump(string name, byte[] bytes)
    {
        if (Environment.GetEnvironmentVariable("WATERMARK_DUMP") is { Length: > 0 } dir) File.WriteAllBytes(Path.Combine(dir, name), bytes);
    }

    private static ExportFile F(byte[] content, string name) => new(content, "application/octet-stream", name);

    // ------------------------------------------------------------ nothing applied → same instance, byte-identical
    [Fact]
    public void Off_decision_and_unreadable_files_return_the_same_instance()
    {
        var file = F([1, 2, 3], "a.pdf");
        Assert.Same(file, Applier.Apply(file, ExportFormats.Pdf, WatermarkDecision.None()).File);
        foreach (var format in new[] { "PDF", "XLSX", "DOCX", "PPTX", "PNG", "JPG" })
        {
            var r = Applier.Apply(file, format, D());
            Assert.Same(file, r.File);
            Assert.False(r.Applied);
            Assert.NotEmpty(r.Notes);
        }
        var other = Applier.Apply(F([1], "x.dwg"), ExportFormats.Other, D());
        Assert.False(other.Applied);
    }

    // ------------------------------------------------------------ PDF
    private static ExportDocument Report()
    {
        var cols = new List<SemanticColumn>
        {
            new("PROJECT", "DIMENSION", "PROJECT", "Dự án", "STRING", null, null, null),
            new("COST", "MEASURE", "COST", "Chi phí cam kết", "MONEY", "MONEY", 0, null),
        };
        var rows = Enumerable.Range(1, 150).Select(i => new object?[] { $"DA-{i:000}", i * 1_000_000m }).ToList();
        var section = new SectionRun("t", "TABLE", "Theo dự án", "FULL", null, null, new SemanticResult(cols, rows, null, false, 1000, rows.Count, [], [], 1, 3),
            null, null, false);
        return ReportExportModel.Build(new StudioReportRun(7, "Chi phí", 3, At, [], [section]), "Báo cáo chi phí", "Nguyễn Văn Ánh");
    }

    [Fact]
    public void Pdf_from_the_report_exporter_gets_the_mark_on_every_page_and_keeps_its_text()
    {
        Assert.NotNull(typeof(PdfPageBuilder).GetField("pageDictionary", BindingFlags.NonPublic | BindingFlags.Instance)); // transparency hook
        var original = new ReportExporter(new ExcelTemplateReader()).Pdf(Report());
        var r = Applier.Apply(F(original, "bao-cao.pdf"), ExportFormats.Pdf, D());
        Dump("report.pdf", r.File.Content);
        Assert.True(r.Applied);
        using var before = PdfDocument.Open(original);
        using var after = PdfDocument.Open(r.File.Content);
        Assert.True(before.NumberOfPages >= 3);
        Assert.Equal(before.NumberOfPages, after.NumberOfPages);
        for (var i = 1; i <= after.NumberOfPages; i++)
        {
            var text = after.GetPage(i).Text;
            Assert.Contains(before.GetPage(i).Text, text);               // original content untouched
            Assert.Contains("NGUYỄNVĂNA", text.Replace(" ", ""));          // watermark text
            Assert.Contains($"Trang {i}/{after.NumberOfPages}", text);      // footer page numbers
            Assert.Contains("Tài liệu mật", text);                         // security footer
            Assert.Equal(before.GetPage(i).Width, after.GetPage(i).Width);
        }
        Assert.Contains("conbase-wm", after.Information.DocumentInformationDictionary!.ToString());
        Assert.Contains("/CbWmGs", Encoding.Latin1.GetString(r.File.Content));
        Assert.Equal("bao-cao.pdf", r.File.FileName);
    }

    [Theory]
    [InlineData(WatermarkPositions.Center)]
    [InlineData(WatermarkPositions.TopLeft)]
    [InlineData(WatermarkPositions.BottomRight)]
    [InlineData(WatermarkPositions.FullPagePattern)]
    public void Pdf_positions_rotated_pages_and_a_logo_work_on_any_pdf(string position)
    {
        var b = new PdfDocumentBuilder();
        var font = b.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica);
        var p1 = b.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
        p1.AddText("Page one", 12, new UglyToad.PdfPig.Core.PdfPoint(50, 700), font);
        var p2 = b.AddPage(UglyToad.PdfPig.Content.PageSize.A4, isPortrait: false);
        p2.SetRotation(new UglyToad.PdfPig.Content.PageRotationDegrees(90));
        p2.AddText("Page two", 12, new UglyToad.PdfPig.Core.PdfPoint(50, 400), font);
        var r = Applier.Apply(F(b.Build(), "x.pdf"), ExportFormats.Pdf, D(position, logo: Png(120, 60)));
        Dump($"any-{position}.pdf", r.File.Content);
        Assert.True(r.Applied);
        using var doc = PdfDocument.Open(r.File.Content);
        Assert.Equal(2, doc.NumberOfPages);
        Assert.Equal(90, doc.GetPage(2).Rotation.Value);
        Assert.Contains("Page two", doc.GetPage(2).Text);
        Assert.Contains("Trang 2/2", doc.GetPage(2).Text);
        Assert.NotEmpty(doc.GetPage(1).GetImages());
    }

    // ------------------------------------------------------------ XLSX: formulas, pivot, chart, validation, conditional formats, merged cells
    internal static byte[] RichWorkbook()
    {
        using var wb = new XLWorkbook();
        var data = wb.Worksheets.Add("Data");
        data.Cell(1, 1).Value = "Hạng mục";
        data.Cell(1, 2).Value = "Giá trị";
        string[] items = ["Móng", "Thân", "Mái"];
        for (var i = 0; i < items.Length; i++) { data.Cell(i + 2, 1).Value = items[i]; data.Cell(i + 2, 2).Value = (i + 1) * 100; }
        data.Cell(5, 1).Value = "Tổng";
        data.Cell(5, 2).FormulaA1 = "SUM(B2:B4)";
        data.Range("D1:E1").Merge();
        data.Cell(1, 4).Value = "Ô gộp";
        data.Range("B2:B4").CreateDataValidation().WholeNumber.Between(0, 1000);
        data.Range("B2:B4").AddConditionalFormat().WhenGreaterThan(150).Fill.SetBackgroundColor(XLColor.LightPink);
        var pivotSheet = wb.Worksheets.Add("Pivot");
        var pt = pivotSheet.PivotTables.Add("PT1", pivotSheet.Cell(1, 1), data.Range("A1:B4"));
        pt.RowLabels.Add("Hạng mục");
        pt.Values.Add("Giá trị");
        var withHeader = wb.Worksheets.Add("Header");
        withHeader.Cell(1, 1).Value = "x";
        withHeader.PageSetup.Header.Left.AddText("Công ty ABC");
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        // chart (ClosedXML cannot create one): a bar chart over Data!B2:B4 added with the Open XML SDK
        using (var doc = SpreadsheetDocument.Open(ms, true))
        {
            var sheetPart = (WorksheetPart)doc.WorkbookPart!.GetPartById(doc.WorkbookPart.Workbook.Sheets!.Elements<S.Sheet>().First().Id!);
            var drawings = sheetPart.AddNewPart<DrawingsPart>();
            var chart = drawings.AddNewPart<ChartPart>();
            using (var cs = chart.GetStream(FileMode.Create))
                cs.Write(Encoding.UTF8.GetBytes("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><c:chartSpace xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"><c:chart><c:plotArea><c:layout/><c:barChart><c:barDir val="col"/><c:grouping val="clustered"/><c:ser><c:idx val="0"/><c:order val="0"/><c:val><c:numRef><c:f>Data!$B$2:$B$4</c:f></c:numRef></c:val></c:ser><c:axId val="1"/><c:axId val="2"/></c:barChart><c:catAx><c:axId val="1"/><c:scaling><c:orientation val="minMax"/></c:scaling><c:axPos val="b"/><c:crossAx val="2"/></c:catAx><c:valAx><c:axId val="2"/><c:scaling><c:orientation val="minMax"/></c:scaling><c:axPos val="l"/><c:crossAx val="1"/></c:valAx></c:plotArea></c:chart></c:chartSpace>"""));
            var chartId = drawings.GetIdOfPart(chart);
            using (var ds = drawings.GetStream(FileMode.Create))
                ds.Write(Encoding.UTF8.GetBytes($"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><xdr:wsDr xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships" xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"><xdr:twoCellAnchor><xdr:from><xdr:col>6</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>1</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:to><xdr:col>12</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>15</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to><xdr:graphicFrame macro=""><xdr:nvGraphicFramePr><xdr:cNvPr id="2" name="Chart 1"/><xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr><xdr:xfrm><a:off x="0" y="0"/><a:ext cx="0" cy="0"/></xdr:xfrm><a:graphic><a:graphicData uri="http://schemas.openxmlformats.org/drawingml/2006/chart"><c:chart r:id="{chartId}"/></a:graphicData></a:graphic></xdr:graphicFrame><xdr:clientData/></xdr:twoCellAnchor></xdr:wsDr>"""));
            var ws = sheetPart.Worksheet;
            var drawing = new S.Drawing { Id = sheetPart.GetIdOfPart(drawings) };
            var before = ws.ChildElements.FirstOrDefault(c => c.LocalName is "legacyDrawing" or "tableParts" or "extLst");
            if (before is null) ws.AppendChild(drawing); else ws.InsertBefore(drawing, before);
        }
        return ms.ToArray();
    }

    private static Dictionary<string, byte[]> Entries(byte[] zip)
    {
        using var a = new ZipArchive(new MemoryStream(zip));
        return a.Entries.ToDictionary(e => e.FullName, e => { using var s = e.Open(); using var m = new MemoryStream(); s.CopyTo(m); return m.ToArray(); });
    }

    private static string WithoutMarks(byte[] sheetXml)
    {
        var x = XDocument.Load(new MemoryStream(sheetXml));
        x.Root!.Elements().Where(e => e.Name.LocalName is "headerFooter" or "picture").Remove();
        // the SDK may write namespace declarations in another order: compare names, attribute values and text only
        foreach (var e in x.Descendants().ToList())
            e.ReplaceAttributes(e.Attributes().Where(a => !a.IsNamespaceDeclaration).OrderBy(a => a.Name.ToString()).ToList());
        return string.Join("\n", x.Descendants().Select(e => e.Name + "|" + string.Join(",", e.Attributes().Select(a => a.Name + "=" + a.Value))
            + "|" + string.Concat(e.Nodes().OfType<XText>().Select(t => t.Value))));
    }

    [Fact]
    public void Xlsx_keeps_formulas_pivots_charts_validation_conditional_formats_merged_cells_and_sheets()
    {
        var original = RichWorkbook();
        var r = Applier.Apply(F(original, "bao-cao.xlsx"), ExportFormats.Xlsx, D());
        Dump("rich.xlsx", r.File.Content);
        Assert.True(r.Applied);
        var a = Entries(original);
        var b = Entries(r.File.Content);
        // every original part is still there; the only new parts are the background pictures and custom properties
        Assert.Empty(a.Keys.Except(b.Keys));
        Assert.All(b.Keys.Except(a.Keys), k => Assert.True(k.StartsWith("xl/media/") || k.StartsWith("docProps/custom") || k.Contains("_rels"), k));
        foreach (var (name, bytes) in a)
        {
            if (name.StartsWith("xl/worksheets/sheet") && name.EndsWith(".xml"))
                Assert.Equal(WithoutMarks(bytes), WithoutMarks(b[name])); // sheet XML equal except headerFooter / picture
            else if (!name.EndsWith(".rels") && name != "[Content_Types].xml")
                Assert.True(bytes.AsSpan().SequenceEqual(b[name]), $"part changed: {name}");
        }

        using var doc = SpreadsheetDocument.Open(new MemoryStream(r.File.Content), false);
        var wbPart = doc.WorkbookPart!;
        Assert.Equal(3, wbPart.WorksheetParts.Count());
        Assert.Single(wbPart.PivotTableCacheDefinitionParts);
        Assert.Single(wbPart.WorksheetParts.SelectMany(w => w.DrawingsPart?.ChartParts ?? []));
        foreach (var ws in wbPart.WorksheetParts)
        {
            var hf = ws.Worksheet.GetFirstChild<S.HeaderFooter>()!;
            Assert.Contains("NGUYỄN VĂN A", hf.OddHeader!.Text);
            Assert.Contains("&P/&N", hf.OddFooter!.Text);
            Assert.True(hf.OddHeader.Text.Length <= 255);
            Assert.NotNull(ws.Worksheet.GetFirstChild<S.Picture>());
        }
        Assert.Contains("conbase-wm", doc.CustomFilePropertiesPart!.Properties!.InnerText);

        using var x = new XLWorkbook(new MemoryStream(r.File.Content));
        var data = x.Worksheet("Data");
        Assert.Equal("SUM(B2:B4)", data.Cell(5, 2).FormulaA1);
        Assert.Single(data.MergedRanges);
        Assert.Single(data.DataValidations);
        Assert.Single(data.ConditionalFormats);
        Assert.Single(x.Worksheet("Pivot").PivotTables);
        // the existing left header section is kept, the watermark takes the empty centre section
        var header = x.Worksheet("Header").PageSetup.Header.Left.GetText(XLHFOccurrence.OddPages);
        Assert.Contains("Công ty ABC", header);
    }

    [Fact]
    public void Xlsx_header_sections_parse_and_escape()
    {
        Assert.Equal(("a", "b&&c", "&P"), XlsxWatermarker.Sections("&La&Cb&&c&R&P"));
        Assert.Equal(("", "plain", ""), XlsxWatermarker.Sections("plain"));
        Assert.Equal("A && B", XlsxWatermarker.Escape("A & B"));
        // a corner position puts the mark only in header/footer (no background picture)
        var r = Applier.Apply(F(RichWorkbook(), "x.xlsx"), ExportFormats.Xlsx, D(WatermarkPositions.TopRight, invisible: false));
        using var doc = SpreadsheetDocument.Open(new MemoryStream(r.File.Content), false);
        Assert.All(doc.WorkbookPart!.WorksheetParts, w => Assert.Null(w.Worksheet.GetFirstChild<S.Picture>()));
        Assert.Null(doc.CustomFilePropertiesPart);
    }

    // ------------------------------------------------------------ DOCX
    internal static byte[] TwoSectionDocx()
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            var header = main.AddNewPart<HeaderPart>();
            header.Header = new W.Header(new W.Paragraph(new W.Run(new W.Text("Tiêu đề công ty"))));
            var footer = main.AddNewPart<FooterPart>();
            footer.Footer = new W.Footer(new W.Paragraph(new W.Run(new W.Text("Chân trang gốc"))));
            var hid = main.GetIdOfPart(header);
            var fid = main.GetIdOfPart(footer);
            main.Document = new W.Document(new W.Body(
                new W.Paragraph(new W.Run(new W.Text("Phần 1"))),
                new W.Paragraph(new W.ParagraphProperties(new W.SectionProperties(
                    new W.HeaderReference { Type = W.HeaderFooterValues.Default, Id = hid }, new W.FooterReference { Type = W.HeaderFooterValues.Default, Id = fid },
                    new W.PageSize { Width = 11906, Height = 16838 }))),
                new W.Paragraph(new W.Run(new W.Text("Phần 2 – khổ ngang"))),
                new W.SectionProperties(new W.PageSize { Width = 16838, Height = 11906, Orient = W.PageOrientationValues.Landscape }, new W.TitlePage())));
        }
        return ms.ToArray();
    }

    [Fact]
    public void Docx_marks_every_header_keeps_sections_headers_footers_and_body()
    {
        var original = TwoSectionDocx();
        var r = Applier.Apply(F(original, "hop-dong.docx"), ExportFormats.Docx, D(logo: Png(80, 40)));
        Dump("contract.docx", r.File.Content);
        Assert.True(r.Applied);
        using var before = WordprocessingDocument.Open(new MemoryStream(original), false);
        using var doc = WordprocessingDocument.Open(new MemoryStream(r.File.Content), false);
        var main = doc.MainDocumentPart!;
        Assert.Equal(before.MainDocumentPart!.Document!.Body!.InnerText, main.Document!.Body!.InnerText);
        Assert.Equal(2, main.Document.Body.Descendants<W.SectionProperties>().Count());
        // the existing header keeps its text and gets the shape; the second section's first-page header did not exist and now carries only... nothing
        // (only the first section gets new headers – later sections inherit)
        var headers = main.HeaderParts.ToList();
        Assert.Contains(headers, h => h.Header!.InnerText.Contains("Tiêu đề công ty"));
        Assert.All(headers, h => Assert.Contains("NGUYỄN VĂN A", h.Header!.OuterXml));
        Assert.Contains(headers, h => h.ImageParts.Any());
        Assert.Contains(main.FooterParts, f => f.Footer!.InnerText.Contains("Chân trang gốc") && f.Footer.InnerText.Contains("Tài liệu mật"));
        var landscape = main.Document.Body.Elements<W.SectionProperties>().Single().GetFirstChild<W.PageSize>()!;
        Assert.Equal(W.PageOrientationValues.Landscape, landscape.Orient!.Value);
        Assert.Contains("conbase-wm", doc.CustomFilePropertiesPart!.Properties!.InnerText);
    }

    // ------------------------------------------------------------ PPTX (Conbase does not export PPTX today: used for attachment downloads)
    internal static byte[] MinimalPptx(bool slideHidesMaster)
    {
        const string a = "http://schemas.openxmlformats.org/drawingml/2006/main", p = "http://schemas.openxmlformats.org/presentationml/2006/main";
        string Tree(string extra = "") => $"""<p:cSld xmlns:p="{p}" xmlns:a="{a}"><p:spTree><p:nvGrpSpPr><p:cNvPr id="1" name=""/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/>{extra}</p:spTree></p:cSld>""";
        using var ms = new MemoryStream();
        using (var doc = PresentationDocument.Create(ms, PresentationDocumentType.Presentation))
        {
            var pres = doc.AddPresentationPart();
            var slide = pres.AddNewPart<SlidePart>();
            slide.Slide = new P.Slide(new P.CommonSlideData(Tree("""<p:sp xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"><p:nvSpPr><p:cNvPr id="2" name="Title"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr><p:spPr/><p:txBody><a:bodyPr/><a:p><a:r><a:t>Tiến độ dự án</a:t></a:r></a:p></p:txBody></p:sp>""")))
            { ShowMasterShapes = slideHidesMaster ? false : null };
            var layout = slide.AddNewPart<SlideLayoutPart>();
            layout.SlideLayout = new P.SlideLayout(new P.CommonSlideData(Tree()));
            var master = layout.AddNewPart<SlideMasterPart>();
            master.AddPart(layout);
            master.SlideMaster = new P.SlideMaster(new P.CommonSlideData(Tree()),
                new P.ColorMap { Background1 = DocumentFormat.OpenXml.Drawing.ColorSchemeIndexValues.Light1, Text1 = DocumentFormat.OpenXml.Drawing.ColorSchemeIndexValues.Dark1,
                    Background2 = DocumentFormat.OpenXml.Drawing.ColorSchemeIndexValues.Light2, Text2 = DocumentFormat.OpenXml.Drawing.ColorSchemeIndexValues.Dark2,
                    Accent1 = DocumentFormat.OpenXml.Drawing.ColorSchemeIndexValues.Accent1, Accent2 = DocumentFormat.OpenXml.Drawing.ColorSchemeIndexValues.Accent2,
                    Accent3 = DocumentFormat.OpenXml.Drawing.ColorSchemeIndexValues.Accent3, Accent4 = DocumentFormat.OpenXml.Drawing.ColorSchemeIndexValues.Accent4,
                    Accent5 = DocumentFormat.OpenXml.Drawing.ColorSchemeIndexValues.Accent5, Accent6 = DocumentFormat.OpenXml.Drawing.ColorSchemeIndexValues.Accent6,
                    Hyperlink = DocumentFormat.OpenXml.Drawing.ColorSchemeIndexValues.Hyperlink, FollowedHyperlink = DocumentFormat.OpenXml.Drawing.ColorSchemeIndexValues.FollowedHyperlink },
                new P.SlideLayoutIdList(new P.SlideLayoutId { Id = 2147483649U, RelationshipId = master.GetIdOfPart(layout) }));
            pres.AddPart(master);
            pres.Presentation = new P.Presentation(
                new P.SlideMasterIdList(new P.SlideMasterId { Id = 2147483648U, RelationshipId = pres.GetIdOfPart(master) }),
                new P.SlideIdList(new P.SlideId { Id = 256U, RelationshipId = pres.GetIdOfPart(slide) }),
                new P.SlideSize { Cx = 12192000, Cy = 6858000 }, new P.NotesSize { Cx = 6858000, Cy = 9144000 });
        }
        return ms.ToArray();
    }

    [Fact]
    public void Pptx_marks_the_slide_master_and_slides_that_hide_it()
    {
        var r = Applier.Apply(F(MinimalPptx(false), "x.pptx"), ExportFormats.Pptx, D());
        Assert.True(r.Applied);
        using (var doc = PresentationDocument.Open(new MemoryStream(r.File.Content), false))
        {
            var pres = doc.PresentationPart!;
            Assert.Contains("NGUYỄN VĂN A", pres.SlideMasterParts.Single().SlideMaster!.InnerText);
            Assert.Equal("Tiến độ dự án", pres.SlideParts.Single().Slide!.InnerText);
        }
        var hidden = Applier.Apply(F(MinimalPptx(true), "y.pptx"), ExportFormats.Pptx, D());
        using var doc2 = PresentationDocument.Open(new MemoryStream(hidden.File.Content), false);
        Assert.Contains("NGUYỄN VĂN A", doc2.PresentationPart!.SlideParts.Single().Slide!.InnerText);
    }

    // ------------------------------------------------------------ PNG / JPG
    internal static byte[] Png(int w, int h, SKEncodedImageFormat format = SKEncodedImageFormat.Png)
    {
        using var bmp = new SKBitmap(w, h);
        using (var c = new SKCanvas(bmp)) c.Clear(SKColors.White);
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(format, 95);
        return data.ToArray();
    }

    [Theory]
    [InlineData("PNG", WatermarkPositions.DiagonalRepeat)]
    [InlineData("JPG", WatermarkPositions.BottomRight)]
    [InlineData("PNG", WatermarkPositions.Center)]
    public void Images_keep_their_size_and_get_visible_pixels_and_metadata(string format, string position)
    {
        var original = Png(1200, 800, format == "PNG" ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg);
        var r = Applier.Apply(F(original, "anh." + format.ToLowerInvariant()), format, D(position, logo: Png(50, 50)));
        Dump($"image-{position}.{format.ToLowerInvariant()}", r.File.Content);
        Assert.True(r.Applied);
        using var bmp = SKBitmap.Decode(r.File.Content);
        Assert.Equal((1200, 800), (bmp.Width, bmp.Height));
        var changed = 0;
        for (var y = 0; y < bmp.Height; y += 4)
            for (var x = 0; x < bmp.Width; x += 4)
                if (bmp.GetPixel(x, y).Red < 250) changed++;
        Assert.True(changed > 100, $"only {changed} marked pixels");
        Assert.Contains("conbase-wm", Encoding.Latin1.GetString(r.File.Content));
        Assert.Equal((1200, 800), Applier.ImageSize(r.File.Content));
    }

    // ------------------------------------------------------------ CSV and IFC are never modified
    [Fact]
    public void Csv_content_is_never_changed_and_gets_a_readme_and_a_marked_name()
    {
        var csv = Encoding.UTF8.GetBytes("Mã,Giá trị\nDA-01,100\n");
        var r = Applier.Apply(F(csv, "du-an.csv"), ExportFormats.Csv, D());
        Assert.True(r.Applied);
        Assert.Equal(csv, r.File.Content);
        Assert.Equal("du-an_CONFIDENTIAL_20261214-0330.csv", r.File.FileName);
        var readme = Assert.Single(r.File.Sidecars!);
        Assert.Equal("README-du-an.txt", readme.FileName);
        var text = Encoding.UTF8.GetString(readme.Content);
        Assert.Contains("Người xuất: Nguyễn Văn A", text);
        Assert.Contains("14/12/2026 10:30", text);
        Assert.Contains(WatermarkApplier.Sha256(csv), text);
    }

    [Fact]
    public void Ifc_is_never_changed_and_gets_a_manifest()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "bim");
        var ifc = Directory.Exists(path) && Directory.GetFiles(path, "*.ifc").FirstOrDefault() is { } f
            ? File.ReadAllBytes(f)
            : Encoding.ASCII.GetBytes("ISO-10303-21;\nHEADER;\nENDSEC;\nDATA;\nENDSEC;\nEND-ISO-10303-21;\n");
        var r = Applier.Apply(F(ifc, "model.ifc"), ExportFormats.Ifc, D());
        Assert.True(r.Applied);
        Assert.Same(ifc, r.File.Content);
        Assert.Equal("model.ifc", r.File.FileName);
        var manifest = Assert.Single(r.File.Sidecars!);
        Assert.Equal("model.ifc.manifest.json", manifest.FileName);
        var json = System.Text.Json.JsonDocument.Parse(manifest.Content).RootElement;
        Assert.Equal(WatermarkApplier.Sha256(ifc), json.GetProperty("sha256").GetString());
        Assert.Equal("CONFIDENTIAL", json.GetProperty("classification").GetString());
        Assert.Equal(7, json.GetProperty("watermarkPolicyVersion").GetInt32());
    }

    [Fact]
    public void Samples_for_the_designer_preview_are_valid_files()
    {
        using var pdf = PdfDocument.Open(Applier.SamplePdf());
        Assert.Equal(1, pdf.NumberOfPages);
        Assert.NotNull(Applier.ImageSize(Applier.SamplePng()));
    }
}
