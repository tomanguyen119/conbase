using System.Globalization;
using System.Text;
using Conbase.Api.Infrastructure;
using Conbase.Application.Analytics;
using Conbase.Shared;
using Sec = Conbase.Application.Security;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

public sealed record AdHocQuery(string SourceCode, QuerySpec Query);

[Route("api/analytics")]
public sealed class AnalyticsController(AnalyticsService svc) : ApiControllerBase
{
    [HttpGet("sources")] public async Task<ActionResult<ApiResponse<IReadOnlyList<DataSourceDto>>>> Sources() => Ok(await svc.SourcesAsync());
    [HttpPost("query")] public async Task<ActionResult<ApiResponse<QueryResult>>> Query(AdHocQuery q) => Ok(await svc.QueryAsync(q.SourceCode, q.Query));
    [HttpGet("share-targets")] public async Task<ActionResult<ApiResponse<ShareTargets>>> ShareTargets([FromQuery] string? search) => Ok(await svc.ShareTargetsAsync(search));
}

[Route("api/reports")]
public sealed class ReportsController(ReportService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<ReportListItem>>>> List([FromQuery] ListQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<ReportDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<ReportDetail>>> Create(ReportInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<ReportDetail>>> Update(long id, ReportInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpDelete("{id:long}")] public async Task<ActionResult<ApiResponse<bool>>> Delete(long id) { await svc.DeleteAsync(id); return Ok(true); }
    [HttpPost("{id:long}/run")] public async Task<ActionResult<ApiResponse<QueryResult>>> Run(long id) => Ok(await svc.RunAsync(id));
    [HttpPut("{id:long}/shares")] public async Task<ActionResult<ApiResponse<ReportDetail>>> Share(long id, IReadOnlyList<ShareInput> shares) => Ok(await svc.ShareAsync(id, shares));

    /// <summary>XLSX (typed cells) or CSV (UTF-8 BOM, formula-like cells neutralised).</summary>
    [HttpGet("{id:long}/export")]
    public async Task<ExportActionResult> Export(long id, [FromServices] Conbase.Application.Identity.ExportGuard guard, [FromQuery] string format = "xlsx")
    {
        await guard.EnsureAsync();
        var (report, result) = await svc.ExportAsync(id);
        var csv = format.Equals("csv", StringComparison.OrdinalIgnoreCase);
        var name = $"BaoCao_{id}_{DateTime.UtcNow:yyyyMMdd}" + (csv ? ".csv" : ".xlsx");
        var request = new Sec.ExportRequest(Sec.ExportModules.Report, Sec.ExportDocumentTypes.ReportData, csv ? Sec.ExportFormats.Csv : Sec.ExportFormats.Xlsx,
            name, $"RPT-{report.Id}", "rpt.Report", report.Id, RowCount: result.Rows.Count);
        return await this.ExportAsync(request, async () =>
        {
            await guard.RecordAsync($"report:{id}.{(csv ? "csv" : "xlsx")}", result.Rows.Count);
            if (csv)
            {
                var sb = new StringBuilder();
                sb.AppendLine(string.Join(',', result.Columns.Select(c => Csv(c.Label))));
                foreach (var row in result.Rows)
                    sb.AppendLine(string.Join(',', row.Select(v => v switch
                    {
                        null => "",
                        decimal d => d.ToString(CultureInfo.InvariantCulture),
                        long or int => Convert.ToString(v, CultureInfo.InvariantCulture)!,
                        bool b => b ? "1" : "0",
                        _ => Csv(v.ToString()!),
                    })));
                return new Sec.ExportFile(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv; charset=utf-8", name);
            }
            return Excel.Build("BaoCao", result.Columns.Select(c => c.Label).ToArray(), result.Rows.Select(r => r.Select((v, i) => v switch
            {
                string s when result.Columns[i].DataType == "DATE" && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) => (object?)d,
                long l => (decimal)l,
                int n => (decimal)n,
                _ => v,
            }).ToArray()), name);
        });
    }

    private static string Csv(string s)
    {
        if (s.Length > 0 && "=+-@\t\r".Contains(s[0])) s = "'" + s;
        return s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }
}

[Route("api/dashboards")]
public sealed class DashboardsController(BoardService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<DashboardListItem>>>> List([FromQuery] ListQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<BoardDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<BoardDetail>>> Create(DashboardInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<BoardDetail>>> Update(long id, DashboardInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpDelete("{id:long}")] public async Task<ActionResult<ApiResponse<bool>>> Delete(long id) { await svc.DeleteAsync(id); return Ok(true); }
    [HttpPost("{id:long}/widgets")] public async Task<ActionResult<ApiResponse<BoardDetail>>> AddWidget(long id, WidgetInput input) => Created(await svc.AddWidgetAsync(id, input));
    [HttpPut("{id:long}/widgets/{widgetId:long}")] public async Task<ActionResult<ApiResponse<BoardDetail>>> UpdateWidget(long id, long widgetId, WidgetInput input) => Ok(await svc.UpdateWidgetAsync(id, widgetId, input));
    [HttpDelete("{id:long}/widgets/{widgetId:long}")] public async Task<ActionResult<ApiResponse<BoardDetail>>> RemoveWidget(long id, long widgetId) => Ok(await svc.RemoveWidgetAsync(id, widgetId));
    [HttpGet("{id:long}/widgets/{widgetId:long}/data")] public async Task<ActionResult<ApiResponse<WidgetData>>> Data(long id, long widgetId) => Ok(await svc.DataAsync(id, widgetId));
    [HttpPut("{id:long}/layout")] public async Task<ActionResult<ApiResponse<BoardDetail>>> Layout(long id, IReadOnlyList<WidgetPosition> positions) => Ok(await svc.LayoutAsync(id, positions));
    [HttpPut("{id:long}/shares")] public async Task<ActionResult<ApiResponse<BoardDetail>>> Share(long id, IReadOnlyList<ShareInput> shares) => Ok(await svc.ShareAsync(id, shares));
}

public sealed record MeasureStatusInput(bool Active, string RowVersion);
public sealed record DimensionActiveInput(bool Active);

/// <summary>Report Studio semantic layer: data catalogue with business meaning, relationships, dimensions, KPI / formula registry.</summary>
[Route("api/studio/model")]
public sealed class StudioModelController(Conbase.Application.Analytics.Semantic.SemanticModelService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.SemanticModelDto>>> Get() => Ok(await svc.GetAsync());

    [HttpPost("measures")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.ModelMeasureDto>>> CreateMeasure(Conbase.Application.Analytics.Semantic.MeasureInput input) =>
        Created(await svc.CreateMeasureAsync(input));

    [HttpPut("measures/{id:long}")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.ModelMeasureDto>>> UpdateMeasure(long id, Conbase.Application.Analytics.Semantic.MeasureInput input) =>
        Ok(await svc.UpdateMeasureAsync(id, input));

    [HttpPost("measures/{id:long}/status")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.ModelMeasureDto>>> MeasureStatus(long id, MeasureStatusInput input) =>
        Ok(await svc.SetMeasureStatusAsync(id, input.Active, input.RowVersion));

    [HttpGet("measures/{id:long}/versions")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.Analytics.Semantic.MeasureVersionDto>>>> Versions(long id) => Ok(await svc.VersionsAsync(id));

    [HttpPost("formulas/check")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.FormulaCheckResult>>> CheckFormula(Conbase.Application.Analytics.Semantic.FormulaCheckInput input) =>
        Ok(await svc.CheckFormulaAsync(input));

    [HttpPut("fields/{id:long}/policy")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.ModelFieldDto>>> FieldPolicy(long id, Conbase.Application.Analytics.Semantic.FieldPolicyInput input) =>
        Ok(await svc.SetFieldPolicyAsync(id, input));

    [HttpPost("dimensions")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.ModelDimensionDto>>> CreateDimension(Conbase.Application.Analytics.Semantic.DimensionInput input) =>
        Created(await svc.CreateDimensionAsync(input));

    [HttpPost("dimensions/{id:long}/status")]
    public async Task<ActionResult<ApiResponse<bool>>> DimensionStatus(long id, DimensionActiveInput input) { await svc.SetDimensionActiveAsync(id, input.Active); return Ok(true); }

    [HttpGet("query-log")]
    public async Task<ActionResult<ApiResponse<PagedResult<Conbase.Application.Analytics.Semantic.QueryLogRow>>>> QueryLog([FromQuery] ListQuery q) =>
        Ok(await svc.QueryLogAsync(q));
}

[Route("api/studio/query")]
public sealed class StudioQueryController(Conbase.Application.Analytics.Semantic.SemanticQueryService svc) : ApiControllerBase
{
    /// <summary>Semantic query: measures × dimensions × filters, permission-checked per source at execution time.</summary>
    [HttpPost]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.SemanticResult>>> Run(Conbase.Application.Analytics.Semantic.SemanticQuery q, CancellationToken ct) =>
        Ok(await svc.RunAsync(q, "EXPLORE", ct));
}

[Route("api/studio/reports")]
public sealed class StudioReportsController(Conbase.Application.Analytics.Semantic.StudioReportService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<Conbase.Application.Analytics.Semantic.StudioReportListItem>>>> List([FromQuery] ListQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.StudioReportDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.StudioReportDetail>>> Create(Conbase.Application.Analytics.Semantic.StudioReportInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.StudioReportDetail>>> Update(long id, Conbase.Application.Analytics.Semantic.StudioReportInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpDelete("{id:long}")] public async Task<ActionResult<ApiResponse<bool>>> Delete(long id) { await svc.DeleteAsync(id); return Ok(true); }
    [HttpPut("{id:long}/shares")] public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.StudioReportDetail>>> Share(long id, IReadOnlyList<ShareInput> shares) => Ok(await svc.ShareAsync(id, shares));
    [HttpGet("{id:long}/versions")] public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.Analytics.Semantic.ReportVersionRow>>>> Versions(long id) => Ok(await svc.VersionsAsync(id));
    [HttpGet("{id:long}/versions/{version:int}")] public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.StudioReportDefinition>>> Version(long id, int version) => Ok(await svc.VersionAsync(id, version));
    [HttpPost("{id:long}/versions/{version:int}/restore")] public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.StudioReportDetail>>> Restore(long id, int version, Conbase.Application.Analytics.Semantic.RestoreInput input) => Ok(await svc.RestoreAsync(id, version, input));

    /// <summary>Runs the saved report for the caller with the reader's parameter values; each section is permission-checked now.</summary>
    [HttpPost("{id:long}/run")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.StudioReportRun>>> Run(long id, Conbase.Application.Analytics.Semantic.StudioRunInput? input, CancellationToken ct) =>
        Ok(await svc.RunAsync(id, input, ct));

    /// <summary>Live preview of an unsaved definition in the builder.</summary>
    [HttpPost("preview")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.StudioReportRun>>> Preview(Conbase.Application.Analytics.Semantic.StudioPreviewInput input, CancellationToken ct) =>
        Ok(await svc.PreviewAsync(input, ct));
}

/// <summary>Report Studio – dashboards on the semantic layer: global filters, cross-filter, drill-down / drill-through, role templates.</summary>
[Route("api/studio/dashboards")]
public sealed class StudioDashboardsController(Conbase.Application.Analytics.Semantic.StudioDashboardService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<Conbase.Application.Analytics.Semantic.StudioDashboardListItem>>>> List([FromQuery] ListQuery q, [FromQuery] bool forMyRoles = false) => Ok(await svc.ListAsync(q, forMyRoles));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.StudioDashboardDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.StudioDashboardDetail>>> Create(Conbase.Application.Analytics.Semantic.StudioDashboardInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.StudioDashboardDetail>>> Update(long id, Conbase.Application.Analytics.Semantic.StudioDashboardInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpDelete("{id:long}")] public async Task<ActionResult<ApiResponse<bool>>> Delete(long id) { await svc.DeleteAsync(id); return Ok(true); }
    [HttpPut("{id:long}/shares")] public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.StudioDashboardDetail>>> Share(long id, IReadOnlyList<ShareInput> shares) => Ok(await svc.ShareAsync(id, shares));
    [HttpPut("{id:long}/roles")] public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.StudioDashboardDetail>>> Roles(long id, Conbase.Application.Analytics.Semantic.DashboardRolesInput input) => Ok(await svc.SetRolesAsync(id, input));
    [HttpGet("{id:long}/versions")] public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.Analytics.Semantic.DashboardVersionRow>>>> Versions(long id) => Ok(await svc.VersionsAsync(id));
    [HttpGet("{id:long}/versions/{version:int}")] public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.StudioDashboardDefinition>>> Version(long id, int version) => Ok(await svc.VersionAsync(id, version));
    [HttpPost("{id:long}/versions/{version:int}/restore")] public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.StudioDashboardDetail>>> Restore(long id, int version, Conbase.Application.Analytics.Semantic.RestoreInput input) => Ok(await svc.RestoreAsync(id, version, input));
    [HttpGet("templates")] public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.Analytics.Semantic.DashboardTemplateDto>>>> Templates() => Ok(await svc.TemplatesAsync());
    [HttpPost("from-template")] public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.DashboardFromTemplateResult>>> FromTemplate(Conbase.Application.Analytics.Semantic.DashboardFromTemplateInput input) => Created(await svc.CreateFromTemplateAsync(input));

    /// <summary>Runs every widget for the caller with the dashboard state (global filters, cross-filter picks, drill levels); rights checked now.</summary>
    [HttpPost("{id:long}/run")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.StudioDashboardRun>>> Run(long id, Conbase.Application.Analytics.Semantic.DashboardRunInput? input, CancellationToken ct) =>
        Ok(await svc.RunAsync(id, input, ct));

    [HttpPost("preview")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.StudioDashboardRun>>> Preview(Conbase.Application.Analytics.Semantic.DashboardPreviewInput input, CancellationToken ct) =>
        Ok(await svc.PreviewAsync(input, ct));
}

/// <summary>Report Studio – AI generator: natural language → a validated report / dashboard draft. Never saves; the user saves through the builder.</summary>
[Route("api/studio/ai")]
public sealed class StudioAiController(Conbase.Application.Analytics.Semantic.StudioAiService svc) : ApiControllerBase
{
    [HttpPost("generate")] public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.StudioAiResult>>> Generate(Conbase.Application.Analytics.Semantic.StudioAiInput input, CancellationToken ct) => Ok(await svc.GenerateAsync(input, ct));
    [HttpGet("history")] public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.Analytics.Semantic.AiGenerationRow>>>> History() => Ok(await svc.HistoryAsync());
}

/// <summary>Report Studio – Excel / image templates: upload → layout + column mapping (editable) → a validated report draft. Never saves a report.</summary>
[Route("api/studio/templates")]
public sealed class StudioTemplatesController(Conbase.Application.Analytics.Semantic.StudioTemplateService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.Analytics.Semantic.TemplateListItem>>>> List() => Ok(await svc.ListAsync());
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.TemplateAnalysis>>> Get(long id) => Ok(await svc.GetAsync(id));

    [HttpPost, RequestSizeLimit(Conbase.Application.Analytics.Semantic.StudioTemplateService.MaxExcelBytes + 1024 * 1024), Consumes("multipart/form-data")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.TemplateAnalysis>>> Upload([FromForm] TemplateForm form, CancellationToken ct)
    {
        if (form.File is null) throw ValidationException.For("file", "Chưa chọn tệp mẫu.");
        return Created(await svc.AnalyzeAsync(new Conbase.Application.Documents.IncomingFile(form.File.FileName, form.File.ContentType, form.File.Length, form.File.OpenReadStream), ct));
    }

    /// <summary>Applies the user's mapping changes (kept on the template) and rebuilds the draft with the caller's rights.</summary>
    [HttpPost("{id:long}/draft")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.TemplateAnalysis>>> Draft(long id, Conbase.Application.Analytics.Semantic.TemplateDraftInput? input, CancellationToken ct) =>
        Ok(await svc.DraftAsync(id, input, ct));

    [HttpDelete("{id:long}")] public async Task<ActionResult<ApiResponse<bool>>> Delete(long id) { await svc.DeleteAsync(id); return Ok(true); }

    public sealed class TemplateForm
    {
        public IFormFile? File { get; set; }
    }
}

/// <summary>
/// Report Studio – files. An export is produced in the background AS the requester (rights checked when it runs) and only they can download it.
/// </summary>
[Route("api/studio")]
public sealed class StudioExportsController(Conbase.Application.Analytics.Semantic.StudioExportService svc) : ApiControllerBase
{
    [HttpPost("reports/{id:long}/exports")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.ExportJobDto>>> RequestExport(long id, Conbase.Application.Analytics.Semantic.ExportRequest input,
        [FromServices] Conbase.Application.Identity.ExportGuard guard)
    {
        await guard.EnsureAsync();
        return Created(await svc.RequestAsync(id, input));
    }

    [HttpGet("exports")] public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.Analytics.Semantic.ExportJobDto>>>> List() => Ok(await svc.ListAsync());
    [HttpGet("exports/{id:long}")] public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.ExportJobDto>>> Get(long id) => Ok(await svc.GetAsync(id));

    [HttpGet("exports/{id:long}/download")]
    public async Task<ExportActionResult> Download(long id, [FromServices] Conbase.Application.Identity.ExportGuard guard, CancellationToken ct)
    {
        await guard.EnsureAsync();
        var result = await svc.DownloadAsync(id, ct); // the service runs the Export Security Pipeline for the requester's own file
        await guard.RecordAsync($"studio-export:{id}:{result.File.FileName}");
        return this.SendExport(result);
    }
}

/// <summary>Report Studio – schedules: who receives which report, when, in which format (each recipient's own rights at run time).</summary>
[Route("api/studio/schedules")]
public sealed class StudioSchedulesController(Conbase.Application.Analytics.Semantic.StudioScheduleService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.Analytics.Semantic.ScheduleDto>>>> List() => Ok(await svc.ListAsync());
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.ScheduleDto>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.ScheduleDto>>> Create(Conbase.Application.Analytics.Semantic.ScheduleInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.ScheduleDto>>> Update(long id, Conbase.Application.Analytics.Semantic.ScheduleInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpDelete("{id:long}")] public async Task<ActionResult<ApiResponse<bool>>> Delete(long id) { await svc.DeleteAsync(id); return Ok(true); }
    [HttpPost("{id:long}/run")] public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.ScheduleRunDto>>> RunNow(long id) => Ok(await svc.RunNowAsync(id));
    [HttpGet("{id:long}/runs")] public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.Analytics.Semantic.ScheduleRunDto>>>> Runs(long id) => Ok(await svc.RunsAsync(id));
    [HttpGet("recipients")] public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.Analytics.Semantic.RecipientCandidate>>>> Recipients([FromQuery] string? search) => Ok(await svc.RecipientCandidatesAsync(search));
}

/// <summary>Report Studio – advanced analytics (forecast, anomalies, variance, cross-module with recommendations), computed with the caller's rights.</summary>
[Route("api/studio/insights")]
public sealed class StudioInsightsController(Conbase.Application.Analytics.Semantic.StudioInsightService svc) : ApiControllerBase
{
    [HttpPost("analyze")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Analytics.Semantic.InsightResult>>> Analyze(Conbase.Application.Analytics.Semantic.InsightRequest input, CancellationToken ct) =>
        Ok(await svc.AnalyzeAsync(input, ct));
    [HttpGet("history")] public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.Analytics.Semantic.InsightRunRow>>>> History() => Ok(await svc.HistoryAsync());
}
