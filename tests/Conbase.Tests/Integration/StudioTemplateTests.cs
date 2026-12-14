using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Conbase.Application.Ai;
using Conbase.Application.Analytics.Semantic;
using Conbase.Tests.Infrastructure;
using Dapper;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Conbase.Tests.Integration;

/// <summary>
/// Report Studio phase 5: Excel and image templates. The workbook is built here with the Open XML SDK (a real .xlsx: inline strings, numbers,
/// formulas with cached values, a merged two-level header, a total row and a bar chart). The template's numbers are never used – every number in
/// the draft comes from the preview, computed with the uploader's rights from the documents of <see cref="SemanticLayerTests.WorldAsync"/>.
/// </summary>
[Collection("api")]
public class StudioTemplateTests(ConbaseFactory f)
{
    private const string Url = "/api/studio/templates";
    private static string Period => DateTime.UtcNow.AddHours(7).ToString("yyyy-MM");
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52, 0x00, 0x00, 0x00, 0x01];

    // ------------------------------------------------------------------ workbook builder
    internal static byte[] Workbook(Dictionary<string, object> cells, string[]? merges = null, bool chart = false, string sheetName = "Báo cáo")
    {
        using var ms = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook))
        {
            var wbPart = doc.AddWorkbookPart();
            wbPart.Workbook = new Workbook();
            var wsPart = wbPart.AddNewPart<WorksheetPart>();
            var data = new SheetData();
            foreach (var g in cells.GroupBy(c => uint.Parse(new string(c.Key.SkipWhile(char.IsLetter).ToArray()))).OrderBy(g => g.Key))
            {
                var row = new Row { RowIndex = g.Key };
                foreach (var (reference, value) in g.OrderBy(c => c.Key.Length).ThenBy(c => c.Key, StringComparer.Ordinal))
                {
                    var cell = new Cell { CellReference = reference };
                    switch (value)
                    {
                        case string s:
                            cell.DataType = CellValues.InlineString;
                            cell.InlineString = new InlineString(new Text(s));
                            break;
                        case (string formula, decimal cached):
                            cell.CellFormula = new CellFormula(formula);
                            cell.CellValue = new CellValue(cached);
                            break;
                        default:
                            cell.CellValue = new CellValue(Convert.ToDecimal(value));
                            break;
                    }
                    row.Append(cell);
                }
                data.Append(row);
            }
            var ws = new Worksheet(data);
            if (merges is { Length: > 0 }) ws.Append(new MergeCells(merges.Select(m => new MergeCell { Reference = m })));
            wsPart.Worksheet = ws;
            if (chart)
            {
                var drawings = wsPart.AddNewPart<DrawingsPart>();
                using (var w = new StreamWriter(drawings.GetStream(FileMode.Create)))
                    w.Write("""<xdr:wsDr xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing"/>""");
                var chartPart = drawings.AddNewPart<ChartPart>();
                using var cw = new StreamWriter(chartPart.GetStream(FileMode.Create));
                cw.Write($"""
                    <c:chartSpace xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
                    <c:chart><c:title><c:tx><c:rich><a:bodyPr/><a:p><a:r><a:t>Chi phí theo dự án</a:t></a:r></a:p></c:rich></c:tx></c:title>
                    <c:plotArea><c:layout/><c:barChart><c:barDir val="col"/><c:grouping val="clustered"/>
                    <c:ser><c:idx val="0"/><c:order val="0"/>
                      <c:tx><c:strRef><c:f>'{sheetName}'!$D$8</c:f><c:strCache><c:ptCount val="1"/><c:pt idx="0"><c:v>Chi phí cam kết</c:v></c:pt></c:strCache></c:strRef></c:tx>
                      <c:cat><c:strRef><c:f>'{sheetName}'!$B$9:$B$10</c:f></c:strRef></c:cat>
                      <c:val><c:numRef><c:f>'{sheetName}'!$D$9:$D$10</c:f></c:numRef></c:val>
                    </c:ser><c:axId val="1"/><c:axId val="2"/></c:barChart></c:plotArea></c:chart></c:chartSpace>
                    """);
            }
            wbPart.Workbook.AppendChild(new Sheets(new Sheet { Id = wbPart.GetIdOfPart(wsPart), SheetId = 1, Name = sheetName }));
            wbPart.Workbook.Save();
        }
        return ms.ToArray();
    }

    /// <summary>A typical monthly cost report: title, a KPI pair, a table with a merged two-level header, formula columns, a total row, a chart.</summary>
    internal static byte[] CostReport() => Workbook(new()
    {
        ["A1"] = "BÁO CÁO CHI PHÍ DỰ ÁN",
        ["A3"] = "Chi phí cam kết", ["B3"] = 123_456m,
        ["A4"] = "Ngân sách được duyệt", ["B4"] = 999_999m,
        ["A6"] = "Bảng chi tiết theo dự án",
        ["A7"] = "STT", ["B7"] = "Dự án", ["C7"] = "Chi phí", ["E7"] = "Còn lại", ["F7"] = "Tỷ lệ (%)", ["G7"] = "Lãi vay", ["H7"] = "Ghi chú",
        ["C8"] = "Ngân sách được duyệt", ["D8"] = "Chi phí cam kết",
        ["A9"] = 1m, ["B9"] = "Dự án mẫu 1", ["C9"] = 500m, ["D9"] = 300m, ["E9"] = ("C9-D9", 200m), ["F9"] = ("D9/C9*100", 60m), ["G9"] = 7m, ["H9"] = "x",
        ["A10"] = 2m, ["B10"] = "Dự án mẫu 2", ["C10"] = 400m, ["D10"] = 100m, ["E10"] = ("C10-D10", 300m), ["F10"] = ("D10/C10*100", 25m), ["G10"] = 3m,
        ["B11"] = "Tổng cộng", ["C11"] = ("SUM(C9:C10)", 900m), ["D11"] = ("SUM(D9:D10)", 400m), ["E11"] = ("SUM(E9:E10)", 500m),
    }, ["C7:D7"], chart: true);

    private static MultipartFormDataContent Form(byte[] bytes, string fileName, string contentType)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "file", fileName);
        return form;
    }

    private const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private static Task<ApiClient.Result<TemplateAnalysis>> Upload(ApiClient api, byte[] bytes, string fileName, string type = Xlsx) =>
        api.SendFormAsync<TemplateAnalysis>(Url, Form(bytes, fileName, type));

    private static decimal? D(object? v) => v switch
    {
        null => null,
        JsonElement { ValueKind: JsonValueKind.Null } => null,
        JsonElement e => e.GetDecimal(),
        _ => Convert.ToDecimal(v),
    };
    private static decimal? Kpi(SemanticResult r, string code) => D(r.Rows.Single()[r.Columns.ToList().FindIndex(c => c.Code == code)]);
    private static object?[] RowOf(SemanticResult r, string projectCode) => r.Rows.Single(x => SemanticLayerTests.Cell(r, x, "PROJECT") as string == projectCode);
    private static decimal? Col(SemanticResult r, object?[] row, string code) => D(row[r.Columns.ToList().FindIndex(c => c.Code == code)]);

    private static TemplateMapping M(TemplateAnalysis a, string blockKind, string letter)
    {
        var b = a.Layout.Blocks.First(x => x.Kind == blockKind);
        var c = b.Columns.Single(x => x.Letter == letter);
        return a.Mappings.Single(m => m.BlockId == b.Id && m.Column == c.Index);
    }

    // ------------------------------------------------------------------ Excel
    [Fact]
    public async Task An_excel_template_becomes_a_mapped_validated_draft_previewed_with_the_users_rights()
    {
        var w = await SemanticLayerTests.WorldAsync(f);
        using var db = f.OpenDb();
        var reportsBefore = await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM rpt.Report");

        var a = await w.Pm.OkAsync(Upload(w.Pm, CostReport(), "Mẫu báo cáo chi phí.xlsx"));
        Assert.Equal(("ANALYZED", "EXCEL"), (a.Status, a.SourceKind));

        // layout: KPI pair, table with joined two-level header + total row, chart bound to the table's project column
        Assert.Equal(["KPI", "TABLE", "CHART"], a.Layout.Blocks.Select(b => b.Kind));
        var kpiBlock = a.Layout.Blocks[0];
        Assert.Equal("BÁO CÁO CHI PHÍ DỰ ÁN", kpiBlock.Title);
        var table = a.Layout.Blocks[1];
        Assert.Equal("Bảng chi tiết theo dự án", table.Title);
        Assert.True(table.HasTotalRow);
        Assert.Equal(["Dự án mẫu 1", "Dự án mẫu 2"], table.RowLabels);
        Assert.Equal("Chi phí – Ngân sách được duyệt", table.Columns.Single(c => c.Letter == "C").Header);
        Assert.Equal("Chi phí – Chi phí cam kết", table.Columns.Single(c => c.Letter == "D").Header);
        var e = table.Columns.Single(c => c.Letter == "E");
        Assert.Equal(("FORMULA", "C9-D9", 9), (e.Kind, e.Formula, e.FormulaRow));
        var chartBlock = a.Layout.Blocks[2];
        Assert.Equal(("BAR", "Chi phí theo dự án"), (chartBlock.ChartType, chartBlock.Title));

        // mapping with confidence; the template's own numbers are nowhere in the result
        Assert.Equal(("MEASURE", "COST_COMMITTED", "HIGH"), (M(a, "KPI", "B3").Target, M(a, "KPI", "B3").Code, M(a, "KPI", "B3").Confidence));
        Assert.Equal(("DIMENSION", "PROJECT", "HIGH"), (M(a, "TABLE", "B").Target, M(a, "TABLE", "B").Code, M(a, "TABLE", "B").Confidence));
        Assert.Equal(("MEASURE", "BUDGET_APPROVED", "MEDIUM"), (M(a, "TABLE", "C").Target, M(a, "TABLE", "C").Code, M(a, "TABLE", "C").Confidence));
        Assert.Equal(("CALCULATION", "LOW"), (M(a, "TABLE", "E").Target, M(a, "TABLE", "E").Confidence));
        Assert.Equal("CALCULATION", M(a, "TABLE", "F").Target);
        Assert.Equal("NONE", M(a, "TABLE", "G").Target);
        Assert.Equal("IGNORE", M(a, "TABLE", "A").Target);
        Assert.Equal("IGNORE", M(a, "TABLE", "H").Target);
        var json = JsonSerializer.Serialize(a);
        Assert.DoesNotContain("123456", json);
        Assert.DoesNotContain("999999", json);

        // draft: KPI + table (+ formulas as calculations) + chart, all validated; warnings say what was guessed or left out
        var draft = a.Draft!;
        var def = draft.Definition!;
        Assert.Equal(["KPI", "TABLE", "CHART"], def.Sections.Select(s => s.Type));
        var tbl = def.Sections[1];
        Assert.True(tbl.ShowTotals);
        Assert.Equal("PROJECT", tbl.Dimensions!.Single().Dimension);
        Assert.Equal(["BUDGET_APPROVED", "COST_COMMITTED", "CT_B2_E", "CT_B2_F"], tbl.Measures);
        var calcE = def.Calculations!.Single(c => c.Code == "CT_B2_E");
        Assert.Equal(("[BUDGET_APPROVED] - [COST_COMMITTED]", "MONEY"), (calcE.Expression, calcE.Unit));
        var calcF = def.Calculations!.Single(c => c.Code == "CT_B2_F");
        Assert.Equal(("[COST_COMMITTED] / [BUDGET_APPROVED] * 100", "PERCENT"), (calcF.Expression, calcF.Unit));
        Assert.Contains(draft.Warnings, x => x.Contains("Lãi vay") && x.Contains("chưa có dữ liệu"));
        Assert.Contains(draft.Warnings, x => x.Contains("Chi phí – Ngân sách được duyệt") && x.Contains("trung bình"));
        Assert.All(draft.Blocks, b => Assert.Equal("OK", b.Status));
        Assert.Contains(draft.Lineage, l => l.Code == "CT_B2_E" && l.Kind == "CALCULATION");

        // numbers come from the documents, with the PM's scope (project A only: 66M committed of 80M budget)
        Assert.Null(draft.PreviewError);
        var kpi = draft.Preview!.Sections.Single(s => s.Id == "b1").Result!;
        Assert.Equal(66_000_000m, Kpi(kpi, "COST_COMMITTED"));
        Assert.Equal(80_000_000m, Kpi(kpi, "BUDGET_APPROVED"));
        var rows = draft.Preview.Sections.Single(s => s.Id == "b2").Result!;
        Assert.DoesNotContain(rows.Rows, r => SemanticLayerTests.Cell(rows, r, "PROJECT") as string == w.B.ProjectCode);
        var rowA = RowOf(rows, w.A.ProjectCode);
        Assert.Equal(14_000_000m, Col(rows, rowA, "CT_B2_E"));

        // the user changes a mapping: the formula that used it can no longer be translated and says so; changes are kept on the template
        var changed = await w.Pm.OkAsync(w.Pm.PostAsync<TemplateAnalysis>($"{Url}/{a.Id}/draft", new
        {
            mappings = new object[] { new { blockId = table.Id, column = table.Columns.Single(c => c.Letter == "C").Index, target = "IGNORE" } },
        }));
        Assert.Equal(["COST_COMMITTED"], changed.Draft!.Definition!.Sections.Single(s => s.Id == "b2").Measures);
        Assert.Contains(changed.Draft.Warnings, x => x.Contains("Còn lại") && x.Contains("cột C chưa ánh xạ"));
        Assert.Equal("USER", (await w.Pm.OkAsync(w.Pm.GetAsync<TemplateAnalysis>($"{Url}/{a.Id}"))).Mappings
            .Single(m => m.BlockId == table.Id && m.Header.StartsWith("Chi phí – Ngân")).Confidence);
        var back = await w.Pm.OkAsync(w.Pm.PostAsync<TemplateAnalysis>($"{Url}/{a.Id}/draft", new
        {
            mappings = new object[] { new { blockId = table.Id, column = table.Columns.Single(c => c.Letter == "C").Index, target = "MEASURE", code = "BUDGET_APPROVED" } },
        }));
        Assert.Contains("CT_B2_E", back.Draft!.Definition!.Sections.Single(s => s.Id == "b2").Measures!);

        // a measure outside the PM's rights, an unknown code or an unknown column cannot be chosen
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Pm.PostAsync<TemplateAnalysis>($"{Url}/{a.Id}/draft", new
        {
            mappings = new object[] { new { blockId = table.Id, column = table.Columns.Single(c => c.Letter == "G").Index, target = "MEASURE", code = "PAYABLE_OPEN" } },
        })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Pm.PostAsync<TemplateAnalysis>($"{Url}/{a.Id}/draft", new
        {
            mappings = new object[] { new { blockId = table.Id, column = 99, target = "IGNORE" } },
        })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Pm.PostAsync<TemplateAnalysis>($"{Url}/{a.Id}/draft", new
        {
            mappings = new object[] { new { blockId = table.Id, column = 1, target = "SQL" } },
        })).Status);

        // the template is the uploader's: another user (even an admin) does not see it; the file is kept for the template export
        Assert.Equal(HttpStatusCode.NotFound, (await w.Admin.GetAsync<TemplateAnalysis>($"{Url}/{a.Id}")).Status);
        Assert.Contains(await w.Pm.OkAsync(w.Pm.GetAsync<List<TemplateListItem>>(Url)), x => x.Id == a.Id && x.BlockCount == 3);
        var stored = await db.QuerySingleAsync<(string StorageKey, string Sha256, long FileSize)>("SELECT StorageKey, Sha256, FileSize FROM rpt.ReportTemplate WHERE Id = @Id", new { a.Id });
        Assert.Equal(64, stored.Sha256.Length);
        Assert.True(stored.FileSize > 0);

        // nothing became a report; the preview is in the query log; the upload is audited
        Assert.Equal(reportsBefore, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM rpt.Report"));
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'rpt.ReportTemplate' AND EntityId = @Id", new { a.Id }) >= 1);

        // the draft saves through the normal builder API (checked again there)
        var saved = await w.Pm.OkAsync(w.Pm.PostAsync<StudioReportDetail>("/api/studio/reports",
            new { reportName = "Từ mẫu Excel " + TestData.Unique("T"), definition = back.Draft.Definition }));
        Assert.Equal(1, saved.Version);

        // delete (soft) – then gone for the user
        await w.Pm.OkAsync(w.Pm.DeleteAsync<bool>($"{Url}/{a.Id}"));
        Assert.Equal(HttpStatusCode.NotFound, (await w.Pm.GetAsync<TemplateAnalysis>($"{Url}/{a.Id}")).Status);
    }

    [Fact]
    public async Task Macros_disguised_or_broken_files_are_refused_and_rights_are_checked()
    {
        var admin = await f.LoginAsync();
        var good = CostReport();

        // a macro project inside an .xlsx package
        byte[] withMacro;
        using (var ms = new MemoryStream())
        {
            ms.Write(good);
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true))
            using (var s = zip.CreateEntry("xl/vbaProject.bin").Open()) s.Write("VBA"u8);
            withMacro = ms.ToArray();
        }
        var r = await Upload(admin, withMacro, "co-macro.xlsx");
        Assert.Equal(HttpStatusCode.BadRequest, r.Status);
        Assert.Contains("macro", r.Error!.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(admin, good, "mau.xlsm")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(admin, good, "mau.xls")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(admin, Encoding.UTF8.GetBytes("STT,Dự án\n1,A"), "gia.xlsx")).Status);   // not a zip
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(admin, Png, "anh.xlsx")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(admin, good, "mau.png", "image/png")).Status);                            // xlsx bytes as png
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(admin, good, "mau.exe", "application/octet-stream")).Status);

        // a workbook with no recognisable block is kept as FAILED with the reason (no draft)
        var empty = await admin.OkAsync(Upload(admin, Workbook(new() { ["A1"] = 5m }), "trong.xlsx"));
        Assert.Equal("FAILED", empty.Status);
        Assert.Null(empty.Draft);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<TemplateAnalysis>($"{Url}/{empty.Id}/draft", new { })).Status);

        // without rpt.report.manage nothing is accepted
        var project = await TestData.CreateProjectAsync(admin, (await TestData.CreateInvestorAsync(admin)).Id);
        var eng = await TestData.CreateUserAsync(f, admin, "teng", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var engApi = await f.LoginAsync(eng.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await Upload(engApi, good, "mau.xlsx")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await engApi.GetAsync<List<TemplateListItem>>(Url)).Status);
    }

    // ------------------------------------------------------------------ image (AI describes labels only)
    private async Task ConfigureAsync(ApiClient admin)
    {
        f.Llm.Reset();
        await admin.OkAsync(admin.PostAsync<ProviderDto>("/api/ai/admin/providers", new
        {
            providerCode = "COMPATIBLE", displayName = "LLM nội bộ", baseUrl = "https://llm.test/v1", apiKey = "sk-test-key-0123456789-TMPL",
            defaultModel = "vision-model", isActive = true, inputCostPerMTok = 2m, outputCostPerMTok = 10m,
        }));
        using (var db = f.OpenDb()) await db.ExecuteAsync("UPDATE ai.UsageBudget SET UsedTokens = 0, UsedCost = 0 WHERE PeriodMonth = @Period", new { Period });
        await admin.OkAsync(admin.PutAsync<BudgetDto>($"/api/ai/admin/budgets/{Period}", new { tokenLimit = 10_000_000L, costLimit = 1_000m }));
    }

    [Fact]
    public async Task An_image_template_is_described_by_the_ai_as_labels_only_and_mapped_with_the_users_rights()
    {
        var w = await SemanticLayerTests.WorldAsync(f);
        await ConfigureAsync(w.Admin);
        f.Llm.ChatTool(StudioTemplateService.VisionTool, new
        {
            blocks = new object[]
            {
                new { kind = "KPI", title = "Tổng quan", columns = new[] { new { header = "Chi phí cam kết", kind = "NUMBER" } } },
                new
                {
                    kind = "TABLE", title = "Chi tiết",
                    columns = new[]
                    {
                        new { header = "Dự án", kind = "TEXT" }, new { header = "Chi phí cam kết", kind = "NUMBER" },
                        new { header = "Công nợ phải trả còn lại", kind = "NUMBER" },
                    },
                    hasTotalRow = true,
                },
                new { kind = "CHART", title = "Theo tháng", chartType = "LINE", categoryLabel = "Tháng", series = new[] { "Chi phí cam kết" } },
            },
        }, "v1");
        var a = await w.Pm.OkAsync(Upload(w.Pm, Png, "anh-mau.png", "image/png"));
        Assert.Equal(("ANALYZED", "IMAGE", "vision-model"), (a.Status, a.SourceKind, a.Model));

        // the picture went to the provider as an image part; the request asks for labels, never values
        var call = f.Llm.Calls.Single();
        var user = (call.Body["messages"] as JsonArray)!.Single(m => (string?)m!["role"] == "user")!;
        var parts = (user["content"] as JsonArray)!;
        Assert.StartsWith("data:image/png;base64,", (string)parts.First(p => (string?)p!["type"] == "image_url")!["image_url"]!["url"]!);
        Assert.Equal(StudioTemplateService.VisionTool, (string)(call.Body["tools"] as JsonArray)![0]!["function"]!["name"]!);

        // payables are not the PM's: the column stays unmapped (with a warning) instead of being guessed
        var table = a.Layout.Blocks.Single(b => b.Kind == "TABLE");
        Assert.Equal("NONE", a.Mappings.Single(m => m.BlockId == table.Id && m.Header == "Công nợ phải trả còn lại").Target);
        Assert.Contains(a.Draft!.Warnings, x => x.Contains("Công nợ phải trả còn lại"));
        Assert.Equal(("DIMENSION", "TIME", "MONTH"), a.Mappings.Where(m => m.Header == "Tháng").Select(m => (m.Target, m.Code, m.Bucket)).Single());
        var def = a.Draft.Definition!;
        Assert.Equal(["KPI", "TABLE", "CHART"], def.Sections.Select(s => s.Type));
        Assert.Equal("LINE", def.Sections[2].Chart);
        Assert.Equal(66_000_000m, Kpi(a.Draft.Preview!.Sections.Single(s => s.Id == "b1").Result!, "COST_COMMITTED"));

        using var db = f.OpenDb();
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ai.UsageLog WHERE Feature = N'STUDIO_TEMPLATE'") >= 1);

        // without an AI provider an image cannot be read – said plainly, Excel still works
        using (var db2 = f.OpenDb()) await db2.ExecuteAsync("UPDATE ai.Provider SET IsActive = 0 WHERE TenantId = (SELECT TenantId FROM core.AppUser WHERE UserName = N'admin')");
        var none = await w.Pm.OkAsync(Upload(w.Pm, Png, "anh-2.png", "image/png"));
        Assert.Equal("FAILED", none.Status);
        Assert.Contains("chưa cấu hình", none.Message);
    }
}
