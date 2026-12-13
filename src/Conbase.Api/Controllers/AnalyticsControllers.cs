using System.Globalization;
using System.Text;
using Conbase.Application.Analytics;
using Conbase.Shared;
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
    public async Task<IActionResult> Export(long id, [FromQuery] string format = "xlsx")
    {
        var (report, result) = await svc.ExportAsync(id);
        var name = $"BaoCao_{id}_{DateTime.UtcNow:yyyyMMdd}";
        if (format.Equals("csv", StringComparison.OrdinalIgnoreCase))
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
            return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv; charset=utf-8", name + ".csv");
        }
        var file = Excel.File("BaoCao", result.Columns.Select(c => c.Label).ToArray(), result.Rows.Select(r => r.Select((v, i) => v switch
        {
            string s when result.Columns[i].DataType == "DATE" && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) => (object?)d,
            long l => (decimal)l,
            int n => (decimal)n,
            _ => v,
        }).ToArray()));
        file.FileDownloadName = name + ".xlsx";
        _ = report;
        return file;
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
