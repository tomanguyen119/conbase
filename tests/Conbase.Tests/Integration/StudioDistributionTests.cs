using System.Net;
using ClosedXML.Excel;
using Conbase.Application.Analytics.Semantic;
using Conbase.Infrastructure.Jobs;
using Conbase.Tests.Infrastructure;
using Dapper;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Conbase.Tests.Integration;

/// <summary>
/// Report Studio phase 6: schedules, distribution and exports. Files are produced by the real background worker, each AS its recipient: the
/// numbers come from the documents of <see cref="SemanticLayerTests.WorldAsync"/> (project A: 80M budget, 66M committed; project B: 10M
/// committed) and each file holds only what that person may see now.
/// </summary>
[Collection("api")]
public class StudioDistributionTests(ConbaseFactory f)
{
    private const string Schedules = "/api/studio/schedules";

    private ReportDistributionWorker Worker() =>
        new(f.Services.GetRequiredService<IServiceScopeFactory>(), new JobOptions(), NullLogger<ReportDistributionWorker>.Instance);

    private static object Definition(SemanticLayerTests.World w) => new
    {
        sections = new object[]
        {
            new { id = "k", type = "KPI", title = "Tổng quan", measures = new[] { "COST_COMMITTED", "BUDGET_APPROVED" } },
            new { id = "t", type = "TABLE", title = "Theo dự án", measures = new[] { "COST_COMMITTED" }, dimensions = new[] { new { dimension = "PROJECT" } }, showTotals = true },
            new { id = "n", type = "TEXT", title = "Ghi chú", text = "=HYPERLINK(\"x\") chỉ là chữ" },
        },
        filters = new[] { new { dimension = "PROJECT", op = "IN", values = new[] { w.A.ProjectCode, w.B.ProjectCode } } },
    };

    private static async Task<StudioReportDetail> ReportAsync(SemanticLayerTests.World w, params long[] shareWith)
    {
        var r = await w.Admin.OkAsync(w.Admin.PostAsync<StudioReportDetail>("/api/studio/reports",
            new { reportName = "Chi phí định kỳ " + TestData.Unique("D"), definition = Definition(w) }));
        if (shareWith.Length > 0)
            r = await w.Admin.OkAsync(w.Admin.PutAsync<StudioReportDetail>($"/api/studio/reports/{r.Id}/shares",
                shareWith.Select(u => new { userId = u, roleId = (long?)null, canEdit = false }).ToArray()));
        return r;
    }

    private static async Task<byte[]> DownloadAsync(ApiClient api, long jobId)
    {
        var res = await api.Http.GetAsync($"/api/studio/exports/{jobId}/download");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.True(res.Headers.Contains("X-Export-Watermarked")); // sent through the Export Security Pipeline (docs/27)
        return await res.Content.ReadAsByteArrayAsync();
    }

    private static List<string> Texts(byte[] xlsx)
    {
        using var wb = new XLWorkbook(new MemoryStream(xlsx));
        return wb.Worksheets.SelectMany(ws => ws.CellsUsed()).Select(c => c.Value.ToString()).ToList();
    }

    private static decimal KpiValue(byte[] xlsx, string label)
    {
        using var wb = new XLWorkbook(new MemoryStream(xlsx));
        var cell = wb.Worksheet(1).CellsUsed().First(c => c.GetString() == label);
        return cell.CellRight().GetValue<decimal>();
    }

    [Fact]
    public async Task Each_recipient_gets_a_file_made_with_their_own_rights_now_and_only_they_can_download_it()
    {
        var w = await SemanticLayerTests.WorldAsync(f);
        var pm = await TestData.CreateUserAsync(f, w.Admin, "rpm", [("PROJECT_MANAGER", "PROJECT", w.A.Id)]);
        var dir = await TestData.CreateUserAsync(f, w.Admin, "rdir", [("DIRECTOR", "TENANT", null)]);
        var pmApi = await f.LoginAsync(pm.UserName, TestData.Password);
        var dirApi = await f.LoginAsync(dir.UserName, TestData.Password);
        var report = await ReportAsync(w, pm.Id, dir.Id);

        var s = await w.Admin.OkAsync(w.Admin.PostAsync<ScheduleDto>(Schedules, new
        {
            reportId = report.Id, scheduleName = "Gửi chi phí hằng tuần", format = "XLSX", frequency = "WEEKLY", timeOfDay = "07:30", dayOfWeek = 1,
            recipientUserIds = new[] { pm.Id, dir.Id }, deliverEmail = true, isActive = true,
        }));
        Assert.Equal(2, s.Recipients.Count);
        Assert.NotNull(s.NextRunAt);
        var next = s.NextRunAt!.Value + TimeSpan.FromHours(7); // Vietnam time
        Assert.Equal((DayOfWeek.Monday, new TimeSpan(7, 30, 0)), (next.DayOfWeek, next.TimeOfDay));

        var run = await w.Admin.OkAsync(w.Admin.PostAsync<ScheduleRunDto>($"{Schedules}/{s.Id}/run", null));
        Assert.Equal(("MANUAL", "RUNNING", 2), (run.TriggerKind, run.Status, run.Jobs.Count));
        // a second manual run while the first is producing files is refused
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Admin.PostAsync<ScheduleRunDto>($"{Schedules}/{s.Id}/run", null)).Status);
        await Worker().RunOnceAsync(CancellationToken.None);

        var runs = await w.Admin.OkAsync(w.Admin.GetAsync<List<ScheduleRunDto>>($"{Schedules}/{s.Id}/runs"));
        var done = runs.Single(r => r.Id == run.Id);
        Assert.Equal(("DONE", 2, 0, 0), (done.Status, done.Delivered, done.Denied, done.Failed));
        Assert.Equal("DONE", (await w.Admin.OkAsync(w.Admin.GetAsync<ScheduleDto>($"{Schedules}/{s.Id}"))).LastStatus);

        // the PM's file: project A only (66M committed); the director's: A and B (76M)
        var pmJob = (await pmApi.OkAsync(pmApi.GetAsync<List<ExportJobDto>>("/api/studio/exports"))).Single(j => j.ScheduleId == s.Id);
        var dirJob = (await dirApi.OkAsync(dirApi.GetAsync<List<ExportJobDto>>("/api/studio/exports"))).Single(j => j.ScheduleId == s.Id);
        Assert.True(pmJob.CanDownload);
        Assert.Equal(("DONE", "Gửi chi phí hằng tuần", report.ReportName), (pmJob.Status, pmJob.ScheduleName, pmJob.ReportName));
        Assert.EndsWith(".xlsx", pmJob.FileName);
        var pmFile = await DownloadAsync(pmApi, pmJob.Id);
        var pmTexts = Texts(pmFile);
        Assert.Contains(w.A.ProjectCode, pmTexts);
        Assert.DoesNotContain(w.B.ProjectCode, pmTexts);
        Assert.Equal(66_000_000m, KpiValue(pmFile, "Chi phí cam kết"));
        Assert.Contains(pmTexts, t => t.Contains(pm.FullName)); // the file says whose rights it was made with
        Assert.Contains("=HYPERLINK(\"x\") chỉ là chữ", pmTexts); // text stays text
        using (var wb = new XLWorkbook(new MemoryStream(pmFile))) Assert.DoesNotContain(wb.Worksheet(1).CellsUsed(), c => c.HasFormula);
        var dirFile = await DownloadAsync(dirApi, dirJob.Id);
        Assert.Contains(w.B.ProjectCode, Texts(dirFile));
        Assert.Equal(76_000_000m, KpiValue(dirFile, "Chi phí cam kết"));

        // a file is its recipient's only: not the other recipient's, not the schedule owner's (a tenant admin) – 404 either way
        Assert.Equal(HttpStatusCode.NotFound, (await pmApi.Http.GetAsync($"/api/studio/exports/{dirJob.Id}/download")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await w.Admin.Http.GetAsync($"/api/studio/exports/{pmJob.Id}/download")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await w.Admin.GetAsync<ExportJobDto>($"/api/studio/exports/{pmJob.Id}")).Status);

        using var db = f.OpenDb();
        // e-mail: a link, never the numbers; in-app notification on the job; audit; queries logged as SCHEDULE for the recipient
        var mail = await db.QuerySingleAsync<(string Subject, string Body)>("SELECT Subject, Body FROM core.OutboxMessage WHERE Recipient = @Email", new { pm.Email });
        Assert.Contains(report.ReportName, mail.Subject);
        Assert.Contains("Tệp xuất của tôi", mail.Body);
        Assert.DoesNotContain("66.000.000", mail.Body);
        Assert.DoesNotContain("66000000", mail.Body);
        Assert.Equal(1, await db.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.Notification WHERE UserId = @Id AND EntityName = N'rpt.ExportJob' AND EntityId = @JobId", new { pm.Id, JobId = pmJob.Id }));
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'rpt.ExportJob' AND EntityId = @Id AND Action = N'EXPORT'",
            new { pmJob.Id }) == 1);
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM rpt.QueryLog WHERE UserId = @Id AND Origin = N'SCHEDULE'", new { pm.Id }) >= 2);
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'rpt.ExportJob' AND EntityId = @Id AND Action = N'DOWNLOAD'",
            new { pmJob.Id }) == 1);

        // rights changed after the schedule was saved: the PM's share is removed → the next run refuses the PM, still serves the director
        await w.Admin.OkAsync(w.Admin.PutAsync<StudioReportDetail>($"/api/studio/reports/{report.Id}/shares",
            new[] { new { userId = (long?)dir.Id, roleId = (long?)null, canEdit = false } }));
        var run2 = await w.Admin.OkAsync(w.Admin.PostAsync<ScheduleRunDto>($"{Schedules}/{s.Id}/run", null));
        await Worker().RunOnceAsync(CancellationToken.None);
        var after = (await w.Admin.OkAsync(w.Admin.GetAsync<List<ScheduleRunDto>>($"{Schedules}/{s.Id}/runs"))).Single(r => r.Id == run2.Id);
        Assert.Equal(("PARTIAL", 1, 1), (after.Status, after.Delivered, after.Denied));
        var denied = after.Jobs.Single(j => j.UserId == pm.Id);
        Assert.Equal("DENIED", denied.Status);
        Assert.Contains("không còn được chia sẻ", denied.Message);
        Assert.Null(await db.ExecuteScalarAsync<string?>("SELECT StorageKey FROM rpt.ExportJob WHERE Id = @JobId", new { denied.JobId }));
        Assert.Equal(1, await db.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.Notification n JOIN core.AppUser u ON u.Id = n.UserId WHERE u.UserName = N'admin' AND n.TenantId = u.TenantId AND n.EntityName = N'rpt.ReportSchedule' AND n.EntityId = @Id",
            new { s.Id }));

        // a schedule cannot even be saved for someone the report is not shared with (or outside the company's internal users)
        var bad = await w.Admin.PutAsync<ScheduleDto>($"{Schedules}/{s.Id}", new
        {
            reportId = report.Id, scheduleName = "Gửi chi phí hằng tuần", format = "XLSX", frequency = "WEEKLY", timeOfDay = "07:30", dayOfWeek = 1,
            recipientUserIds = new[] { pm.Id, dir.Id }, deliverEmail = true, isActive = true, rowVersion = s.RowVersion,
        });
        Assert.Equal(HttpStatusCode.BadRequest, bad.Status);
        Assert.Contains(pm.FullName, bad.Error!.Message);
    }

    [Fact]
    public async Task Exports_on_demand_in_pdf_csv_and_on_the_users_excel_template()
    {
        var w = await SemanticLayerTests.WorldAsync(f);
        var pmUser = await TestData.CreateUserAsync(f, w.Admin, "xpm", [("PROJECT_MANAGER", "PROJECT", w.A.Id)]);
        var pm = await f.LoginAsync(pmUser.UserName, TestData.Password);
        var report = await ReportAsync(w, pmUser.Id);

        var pdf = await pm.OkAsync(pm.PostAsync<ExportJobDto>($"/api/studio/reports/{report.Id}/exports", new { format = "PDF" }));
        var csv = await pm.OkAsync(pm.PostAsync<ExportJobDto>($"/api/studio/reports/{report.Id}/exports", new { format = "CSV" }));
        Assert.Equal("QUEUED", pdf.Status);
        Assert.False(pdf.CanDownload);
        Assert.Equal(HttpStatusCode.BadRequest, (await pm.Http.GetAsync($"/api/studio/exports/{pdf.Id}/download")).StatusCode);
        await Worker().RunOnceAsync(CancellationToken.None);

        var pdfJob = await pm.OkAsync(pm.GetAsync<ExportJobDto>($"/api/studio/exports/{pdf.Id}"));
        Assert.Equal("DONE", pdfJob.Status);
        using (var doc = UglyToad.PdfPig.PdfDocument.Open(await DownloadAsync(pm, pdf.Id)))
        {
            var text = string.Join("\n", doc.GetPages().Select(p => p.Text));
            Assert.Contains(report.ReportName, text);
            Assert.Contains(w.A.ProjectCode, text);
            Assert.DoesNotContain(w.B.ProjectCode, text);
            Assert.Contains("66.000.000", text);
            Assert.Contains("Chi phí cam kết", text);
            Assert.Contains("Trang 1/", text);
        }
        var csvBytes = await DownloadAsync(pm, csv.Id);
        Assert.Equal([0xEF, 0xBB, 0xBF], csvBytes[..3]);
        var csvText = System.Text.Encoding.UTF8.GetString(csvBytes[3..]);
        Assert.Contains("66000000", csvText);
        Assert.Contains("\"'=HYPERLINK(\"\"x\"\") chỉ là chữ\"", csvText); // a formula-looking text is neutralised
        Assert.DoesNotContain(w.B.ProjectCode, csvText);

        // Excel template: the PM's own analysed template, filled from the report drafted from it (sections keep the template's block ids)
        var upload = await pm.OkAsync(pm.SendFormAsync<TemplateAnalysis>("/api/studio/templates", Form(StudioTemplateTests.CostReport(), "Mẫu chi phí.xlsx")));
        var fromTemplate = await pm.OkAsync(pm.PostAsync<StudioReportDetail>("/api/studio/reports",
            new { reportName = "Theo mẫu " + TestData.Unique("M"), definition = upload.Draft!.Definition }));
        var tj = await pm.OkAsync(pm.PostAsync<ExportJobDto>($"/api/studio/reports/{fromTemplate.Id}/exports", new { format = "XLSX_TEMPLATE", templateId = upload.Id }));
        await Worker().RunOnceAsync(CancellationToken.None);
        var tjDone = await pm.OkAsync(pm.GetAsync<ExportJobDto>($"/api/studio/exports/{tj.Id}"));
        Assert.Equal("DONE", tjDone.Status);
        Assert.Contains("Lãi vay", tjDone.Message); // the unmapped column is reported, left empty
        var filled = await DownloadAsync(pm, tj.Id);
        using (var x = SpreadsheetDocument.Open(new MemoryStream(filled), false))
        {
            var wbp = x.WorkbookPart!;
            var ws = wbp.WorksheetParts.Single().Worksheet;
            string? V(string r) => ws.Descendants<Cell>().FirstOrDefault(c => c.CellReference == r) is { } c
                ? c.CellFormula is { } fm ? "=" + fm.Text : c.InlineString?.InnerText ?? c.CellValue?.Text : null;
            Assert.Equal("66000000", V("B3"));   // KPI cells: the PM's numbers, not the template's 123 456 / 999 999
            Assert.Equal("80000000", V("B4"));
            Assert.Equal("1", V("A9"));          // STT
            Assert.Contains(V("B9"), new[] { w.A.ProjectName, w.A.ProjectCode });
            Assert.Equal("80000000", V("C9"));
            Assert.Equal("66000000", V("D9"));
            Assert.Equal("14000000", V("E9"));
            Assert.Equal(82.5m, decimal.Parse(V("F9")!, System.Globalization.CultureInfo.InvariantCulture));
            Assert.True(string.IsNullOrEmpty(V("G9")));
            Assert.True(string.IsNullOrEmpty(V("B10")) && string.IsNullOrEmpty(V("C10"))); // sample row 2 cleared (PM sees one project)
            Assert.Equal("=SUM(C9:C10)", V("C11")); // the template's total formula stays (recalculated on open)
            Assert.True(wbp.Workbook.CalculationProperties!.FullCalculationOnLoad!.Value);
            var all = string.Join("|", ws.Descendants<Cell>().Select(c => c.CellValue?.Text ?? c.InlineString?.InnerText));
            Assert.DoesNotContain("123456", all);
            Assert.DoesNotContain("999999", all);
            Assert.DoesNotContain("Dự án mẫu", all);
            Assert.Empty(wbp.WorksheetParts.Single().DrawingsPart!.ChartParts.Single().ChartSpace.Descendants<DocumentFormat.OpenXml.Drawing.Charts.NumberingCache>());
        }

        // checks: the template must be the requester's own Excel template; format known; another user cannot see the job
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Admin.PostAsync<ExportJobDto>($"/api/studio/reports/{report.Id}/exports",
            new { format = "XLSX_TEMPLATE", templateId = upload.Id })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await pm.PostAsync<ExportJobDto>($"/api/studio/reports/{report.Id}/exports", new { format = "DOCX" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await pm.PostAsync<ExportJobDto>($"/api/studio/reports/{report.Id}/exports", new { format = "XLSX_TEMPLATE" })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await w.Admin.GetAsync<ExportJobDto>($"/api/studio/exports/{pdf.Id}")).Status);
        // a report not shared with the user cannot be exported (404, as for opening it)
        var priv = await ReportAsync(w);
        Assert.Equal(HttpStatusCode.NotFound, (await pm.PostAsync<ExportJobDto>($"/api/studio/reports/{priv.Id}/exports", new { format = "PDF" })).Status);
    }

    [Fact]
    public async Task Schedule_rules_validation_and_permissions()
    {
        var w = await SemanticLayerTests.WorldAsync(f);
        var pm = await TestData.CreateUserAsync(f, w.Admin, "vpm", [("PROJECT_MANAGER", "PROJECT", w.A.Id)]);
        var viewer = await TestData.CreateUserAsync(f, w.Admin, "vview", [("VIEWER", "TENANT", null)]);
        var viewerApi = await f.LoginAsync(viewer.UserName, TestData.Password);
        var report = await ReportAsync(w, pm.Id);
        object Body() => new
        {
            reportId = report.Id, scheduleName = "Lịch tháng", format = "CSV", frequency = "MONTHLY", timeOfDay = "18:00", dayOfMonth = 28,
            recipientUserIds = new[] { pm.Id }, deliverEmail = false, isActive = true,
        };

        // view-only users cannot schedule (manage right), even through the API
        Assert.Equal(HttpStatusCode.Forbidden, (await viewerApi.PostAsync<ScheduleDto>(Schedules, Body())).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewerApi.GetAsync<List<ScheduleDto>>(Schedules)).Status);

        async Task Bad(object body, string field)
        {
            var r = await w.Admin.PostAsync<ScheduleDto>(Schedules, body);
            Assert.Equal(HttpStatusCode.BadRequest, r.Status);
            Assert.True(r.Error!.Details!.ContainsKey(field), $"{field}: {r.Body}");
        }
        await Bad(new { reportId = report.Id, scheduleName = "x", format = "CSV", frequency = "HOURLY", timeOfDay = "18:00", recipientUserIds = new[] { pm.Id } }, "frequency");
        await Bad(new { reportId = report.Id, scheduleName = "x", format = "CSV", frequency = "DAILY", timeOfDay = "25:00", recipientUserIds = new[] { pm.Id } }, "timeOfDay");
        await Bad(new { reportId = report.Id, scheduleName = "x", format = "CSV", frequency = "MONTHLY", timeOfDay = "08:00", dayOfMonth = 31, recipientUserIds = new[] { pm.Id } }, "dayOfMonth");
        await Bad(new { reportId = report.Id, scheduleName = "x", format = "CSV", frequency = "DAILY", timeOfDay = "08:00", recipientUserIds = Array.Empty<long>() }, "recipientUserIds");
        await Bad(new { reportId = report.Id, scheduleName = "x", format = "XLSX_TEMPLATE", frequency = "DAILY", timeOfDay = "08:00", recipientUserIds = new[] { pm.Id } }, "templateId");
        await Bad(new { reportId = report.Id, scheduleName = "x", format = "CSV", frequency = "DAILY", timeOfDay = "08:00", recipientUserIds = new[] { viewer.Id } }, "recipientUserIds");
        await Bad(new { reportId = report.Id, scheduleName = "x", format = "CSV", frequency = "DAILY", timeOfDay = "08:00", recipientUserIds = new[] { 999_999_999L } }, "recipientUserIds");

        var s = await w.Admin.OkAsync(w.Admin.PostAsync<ScheduleDto>(Schedules, Body()));
        var next = s.NextRunAt!.Value + TimeSpan.FromHours(7);
        Assert.Equal((28, new TimeSpan(18, 0, 0)), (next.Day, next.TimeOfDay));
        Assert.Contains(await w.Admin.OkAsync(w.Admin.GetAsync<List<RecipientCandidate>>($"{Schedules}/recipients?search={pm.UserName}")), c => c.UserId == pm.Id);
        Assert.DoesNotContain(await w.Admin.OkAsync(w.Admin.GetAsync<List<RecipientCandidate>>($"{Schedules}/recipients?search={pm.UserName}")), c => c.UserId == viewer.Id);

        // another manager does not see or run someone else's schedule
        var pmApi = await f.LoginAsync(pm.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.NotFound, (await pmApi.GetAsync<ScheduleDto>($"{Schedules}/{s.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await pmApi.PostAsync<ScheduleRunDto>($"{Schedules}/{s.Id}/run", null)).Status);

        // the worker starts a due schedule once (another worker pass in the same minute does not start it again) and moves NextRunAt on
        using var db = f.OpenDb();
        await db.ExecuteAsync("UPDATE rpt.ReportSchedule SET NextRunAt = DATEADD(MINUTE, -1, SYSUTCDATETIME()) WHERE Id = @Id", new { s.Id });
        await Task.WhenAll(Worker().RunOnceAsync(CancellationToken.None), Worker().RunOnceAsync(CancellationToken.None));
        await Worker().RunOnceAsync(CancellationToken.None);
        var runs = await w.Admin.OkAsync(w.Admin.GetAsync<List<ScheduleRunDto>>($"{Schedules}/{s.Id}/runs"));
        var scheduled = Assert.Single(runs);
        Assert.Equal(("SCHEDULE", "DONE", 1), (scheduled.TriggerKind, scheduled.Status, scheduled.Delivered));
        var moved = await w.Admin.OkAsync(w.Admin.GetAsync<ScheduleDto>($"{Schedules}/{s.Id}"));
        Assert.True(moved.NextRunAt > DateTime.UtcNow);
        Assert.NotNull(moved.LastRunAt);

        // pausing clears the next run; deleting is soft and audited
        var paused = await w.Admin.OkAsync(w.Admin.PutAsync<ScheduleDto>($"{Schedules}/{s.Id}", new
        {
            reportId = report.Id, scheduleName = "Lịch tháng", format = "CSV", frequency = "MONTHLY", timeOfDay = "18:00", dayOfMonth = 28,
            recipientUserIds = new[] { pm.Id }, deliverEmail = false, isActive = false, rowVersion = moved.RowVersion,
        }));
        Assert.Null(paused.NextRunAt);
        Assert.Equal(HttpStatusCode.Conflict, (await w.Admin.PutAsync<ScheduleDto>($"{Schedules}/{s.Id}", new
        {
            reportId = report.Id, scheduleName = "Lịch tháng", format = "CSV", frequency = "MONTHLY", timeOfDay = "18:00", dayOfMonth = 28,
            recipientUserIds = new[] { pm.Id }, isActive = true, rowVersion = moved.RowVersion,
        })).Status);
        await w.Admin.OkAsync(w.Admin.DeleteAsync<bool>($"{Schedules}/{s.Id}"));
        Assert.Equal(HttpStatusCode.NotFound, (await w.Admin.GetAsync<ScheduleDto>($"{Schedules}/{s.Id}")).Status);
        Assert.True(await db.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'rpt.ReportSchedule' AND EntityId = @Id AND Action IN (N'CREATE', N'UPDATE', N'DELETE')", new { s.Id }) == 3);
    }

    private static MultipartFormDataContent Form(byte[] bytes, string fileName)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        form.Add(file, "file", fileName);
        return form;
    }
}
