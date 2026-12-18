using ClosedXML.Excel;
using Conbase.Application.Estimates;
using Conbase.Shared;
using Conbase.Api.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Sec = Conbase.Application.Security;

namespace Conbase.Api.Controllers;

/// <summary>Estimate dossiers (V075). Permissions and project / tender scope are checked in <see cref="EstimateFileService"/>.</summary>
[Route("api/estimate-files")]
public sealed class EstimateFilesController(EstimateFileService svc) : ApiControllerBase
{
    [HttpGet("types")] public async Task<ActionResult<ApiResponse<IReadOnlyList<EstimateTypeDto>>>> Types() => Ok(await svc.TypesAsync());
    [HttpPut("types/{fileType}")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<EstimateTypeDto>>>> UpdateType(string fileType, EstimateTypeInput input) => Ok(await svc.UpdateTypeAsync(fileType, input));
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<EstimateFileListItem>>>> List([FromQuery] EstimateFileQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<EstimateFileDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<EstimateFileDetail>>> Create(EstimateFileInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<EstimateFileDetail>>> Update(long id, EstimateFileInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/archive")] public async Task<ActionResult<ApiResponse<EstimateFileDetail>>> Archive(long id) => Ok(await svc.SetArchivedAsync(id, true));
    [HttpPost("{id:long}/restore")] public async Task<ActionResult<ApiResponse<EstimateFileDetail>>> Restore(long id) => Ok(await svc.SetArchivedAsync(id, false));
    [HttpPost("{id:long}/variants")] public async Task<ActionResult<ApiResponse<EstimateFileDetail>>> AddVariant(long id, EstimateVariantInput input) => Ok(await svc.AddVariantAsync(id, input));
    /// <summary>Contract estimate versions of the project an INTERNAL variant can be taken from (V079).</summary>
    [HttpGet("{id:long}/contract-sources")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ContractSourceDto>>>> ContractSources(long id) => Ok(await svc.ContractSourcesAsync(id));
    [HttpPost("{id:long}/attach")] public async Task<ActionResult<ApiResponse<EstimateFileDetail>>> Attach(long id, EstimateAttachInput input) => Ok(await svc.AttachAsync(id, input));
}

/// <summary>Estimate sheet of a BOQ version: paged lines, batch save, quantity takeoff, comparison, Excel export (risks R4 / R5).</summary>
[Route("api/boqs/{id:long}")]
public sealed class BoqSheetController(BoqSheetService svc) : ApiControllerBase
{
    [HttpGet("sheet")]
    public async Task<ActionResult<ApiResponse<BoqSheet>>> Sheet(long id, [FromQuery] int offset = 0, [FromQuery] int limit = 50_000) => Ok(await svc.SheetAsync(id, offset, limit));

    [HttpPost("items/batch")][RequestSizeLimit(16_000_000)]
    public async Task<ActionResult<ApiResponse<BoqBatchResult>>> SaveBatch(long id, BoqBatchInput input) => Ok(await svc.SaveBatchAsync(id, input));

    [HttpGet("items/{itemId:long}/takeoff")]
    public async Task<ActionResult<ApiResponse<TakeoffDto>>> Takeoff(long id, long itemId) => Ok(await svc.TakeoffAsync(id, itemId));

    [HttpPut("items/{itemId:long}/takeoff")][RequestSizeLimit(4_000_000)]
    public async Task<ActionResult<ApiResponse<TakeoffSaveResult>>> SaveTakeoff(long id, long itemId, TakeoffSaveInput input) => Ok(await svc.SaveTakeoffAsync(id, itemId, input));

    [HttpGet("compare/{otherId:long}")]
    public async Task<ActionResult<ApiResponse<BoqCompareResult>>> Compare(long id, long otherId) => Ok(await svc.CompareAsync(id, otherId));

    /// <summary>The sheet as .xlsx: lines (and, with <c>takeoff=true</c>, their takeoff lines under them). Text cells are written as text, never as formulas.</summary>
    [HttpGet("export.xlsx")]
    public async Task<ExportActionResult> Export(long id, [FromQuery] bool takeoff = true)
    {
        var (sheet, lines) = await svc.ExportDataAsync(id, takeoff); // BOQ view permission + scope
        var fileName = $"{sheet.BoqNo}-v{sheet.VersionNo}.xlsx";
        return await this.ExportAsync(new Sec.ExportRequest(Sec.ExportModules.Estimate, Sec.ExportDocumentTypes.BoqSheet, Sec.ExportFormats.Xlsx, fileName,
            sheet.BoqNo, "est.Boq", sheet.BoqId, RowCount: sheet.Rows.Count + lines.Count), () => Task.FromResult(BuildBoqWorkbook(sheet, lines, fileName)));
    }

    private static Sec.ExportFile BuildBoqWorkbook(Conbase.Application.Estimates.BoqSheet sheet,
        IReadOnlyList<(long BoqItemId, Conbase.Application.Estimates.TakeoffLineDto Line)> lines, string fileName)
    {
        var byItem = lines.GroupBy(l => l.BoqItemId).ToDictionary(g => g.Key, g => g.Select(x => x.Line).ToList());
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Du toan");
        ws.Cell(1, 1).Value = $"{sheet.BoqNo} – {sheet.BoqName}";
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(2, 1).Value = $"Phiên bản {sheet.VersionNo} · trạng thái {sheet.Status} · lần sửa {sheet.ContentRevision} · tiền tệ {sheet.CurrencyCode}";
        string[] headers = ["STT", "Mã hiệu", "Nội dung công việc", "ĐVT", "Khối lượng", "Đơn giá", "Thành tiền", "Nguồn KL", "Ghi chú"];
        const int headerRow = 4;
        for (var c = 0; c < headers.Length; c++) ws.Cell(headerRow, c + 1).Value = headers[c];
        ws.Row(headerRow).Style.Font.Bold = true;
        var qtyFormat = sheet.QuantityDecimals == 0 ? "#,##0" : "#,##0." + new string('0', sheet.QuantityDecimals);
        var r = headerRow + 1;
        foreach (var row in sheet.Rows)
        {
            ws.Cell(r, 1).Value = row.ItemNo;
            if (row.WorkCode is not null) ws.Cell(r, 2).Value = row.WorkCode;
            ws.Cell(r, 3).Value = row.Description;
            if (row.ItemType == "SECTION") ws.Row(r).Style.Font.Bold = true;
            else
            {
                if (row.UomCode is not null) ws.Cell(r, 4).Value = row.UomCode;
                ws.Cell(r, 5).Value = row.Quantity; ws.Cell(r, 5).Style.NumberFormat.Format = qtyFormat;
                ws.Cell(r, 6).Value = row.UnitPrice; ws.Cell(r, 6).Style.NumberFormat.Format = "#,##0";
                ws.Cell(r, 7).Value = row.Amount; ws.Cell(r, 7).Style.NumberFormat.Format = "#,##0";
                ws.Cell(r, 8).Value = row.QuantitySource == "TAKEOFF" ? "Diễn giải" : "Nhập tay";
            }
            if (row.Note is not null) ws.Cell(r, 9).Value = row.Note;
            r++;
            if (!byItem.TryGetValue(row.Id, out var tl)) continue;
            foreach (var t in tl)
            {
                var dims = string.Join(" × ", new[] { t.D1, t.D2, t.D3, t.Count }.Where(v => v is not null).Select(v => v!.Value.ToString("0.######")));
                ws.Cell(r, 3).Value = $"{(t.IsDeduction ? "Trừ: " : "")}{t.Description}{(t.Formula is null ? (dims.Length > 0 ? $" ({dims})" : "") : $" [{t.Formula}]")}";
                ws.Cell(r, 5).Value = t.IsDeduction ? -t.Result : t.Result; ws.Cell(r, 5).Style.NumberFormat.Format = "#,##0.######";
                var place = string.Join(" / ", new[] { t.Floor, t.Zone, t.SubZone, t.ComponentType, t.DrawingRef }.Where(v => !string.IsNullOrEmpty(v)));
                if (place.Length > 0) ws.Cell(r, 9).Value = place;
                ws.Row(r).Style.Font.Italic = true;
                r++;
            }
        }
        ws.Cell(r, 3).Value = "Tổng cộng"; ws.Cell(r, 3).Style.Font.Bold = true;
        ws.Cell(r, 7).Value = sheet.TotalAmount; ws.Cell(r, 7).Style.NumberFormat.Format = "#,##0"; ws.Cell(r, 7).Style.Font.Bold = true;
        ws.SheetView.FreezeRows(headerRow);
        ws.Column(3).Width = 60;
        foreach (var c in new[] { 1, 2, 4, 5, 6, 7, 8 }) ws.Column(c).AdjustToContents(headerRow, Math.Min(r, headerRow + 300));
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return new Sec.ExportFile(ms.ToArray(), Excel.XlsxContentType, fileName);
    }
}

[Route("api/formulas")]
public sealed class FormulasController(BoqSheetService svc) : ApiControllerBase
{
    /// <summary>Checks a takeoff formula and computes it for the given D1, D2, D3, N. Reads and writes nothing.</summary>
    [HttpPost("evaluate")][RequestSizeLimit(8_192)]
    public async Task<ActionResult<ApiResponse<FormulaEvalResult>>> Evaluate(FormulaEvalInput input) => Ok(await svc.EvaluateAsync(input));
}

/// <summary>
/// Unit price analysis of BOQ lines, price books applied to a BOQ and repricing (V077, docs/19 §5.6). Access and draft checks are in
/// <see cref="UnitPriceAnalysisService"/>.
/// </summary>
[Route("api/boqs/{id:long}")]
public sealed class BoqAnalysisController(UnitPriceAnalysisService svc, EstimateService estimates) : ApiControllerBase
{
    [HttpGet("items/{itemId:long}/analysis")]
    public async Task<ActionResult<ApiResponse<AnalysisDto>>> Analysis(long id, long itemId) => Ok(await svc.GetAsync(id, itemId));

    [HttpPut("items/{itemId:long}/analysis")][RequestSizeLimit(2_000_000)]
    public async Task<ActionResult<ApiResponse<AnalysisSaveResult>>> SaveAnalysis(long id, long itemId, AnalysisSaveInput input) =>
        Ok(await svc.SaveAsync(id, itemId, input));

    [HttpPost("items/{itemId:long}/analysis/from-norm")]
    public async Task<ActionResult<ApiResponse<AnalysisDraft>>> FromNorm(long id, long itemId, AnalysisFromNormInput input) =>
        Ok(await svc.FromNormAsync(id, itemId, input));

    [HttpPost("items/{itemId:long}/analysis/save-as-norm")]
    public async Task<ActionResult<ApiResponse<NormDto>>> SaveAsNorm(long id, long itemId, SaveAsNormInput input) => Ok(await svc.SaveAsNormAsync(id, itemId, input));

    [HttpPost("resource-prices")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<AnalysisDraftComponent>>>> ResourcePrices(long id, ResourcePricesInput input) =>
        Ok(await svc.ResourcePricesAsync(id, input));

    [HttpGet("price-sources")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<BoqPriceSourceDto>>>> PriceSources(long id) => Ok(await svc.PriceSourcesAsync(id));

    [HttpPut("price-sources")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<BoqPriceSourceDto>>>> SetPriceSources(long id, BoqPriceSourcesInput input) =>
        Ok(await svc.SetPriceSourcesAsync(id, input));

    [HttpPost("reprice/preview")]
    public async Task<ActionResult<ApiResponse<RepricePreview>>> RepricePreview(long id) => Ok(await svc.RepricePreviewAsync(id));

    [HttpPost("reprice")]
    public async Task<ActionResult<ApiResponse<RepriceResult>>> Reprice(long id, RepriceApplyInput input) => Ok(await svc.RepriceApplyAsync(id, input));

    /// <summary>The cost summary an estimate would get on this BOQ, next to the latest estimate (nothing is written).</summary>
    [HttpPost("calculate/preview")]
    public async Task<ActionResult<ApiResponse<EstimateCalcPreview>>> CalculatePreview(long id, EstimateInput input) =>
        Ok(await estimates.PreviewEstimateAsync(input with { BoqId = id }));
}

/// <summary>Internal construction estimate from the contract estimate (V079): planned margin line by line, target cost.</summary>
[Route("api/boqs/{id:long}")]
public sealed class InternalEstimateController(InternalEstimateService svc) : ApiControllerBase
{
    [HttpGet("contract-margin")]
    public async Task<ActionResult<ApiResponse<ContractMargin>>> Margin(long id) => Ok(await svc.MarginAsync(id));
    [HttpPut("target-cost")]
    public async Task<ActionResult<ApiResponse<TargetCostResult>>> TargetCost(long id, TargetCostInput input) => Ok(await svc.SetTargetCostAsync(id, input));
}

/// <summary>Review of BOQs – dossier versions and BOQs outside a dossier (V080/V081): state with the approval fingerprint check, submission to the ESTIMATE_VERSION workflow, QS review.</summary>
[Route("api/boqs/{id:long}")]
public sealed class EstimateReviewController(EstimateReviewService svc, EstimateQsService qs) : ApiControllerBase
{
    /// <summary>QS review (read only): findings with basis and confidence, norm suggestions for lines priced by hand.</summary>
    [HttpGet("qs-review")]
    public async Task<ActionResult<ApiResponse<QsReview>>> QsReview(long id, [FromQuery] bool suggestNorms = true) => Ok(await qs.ReviewAsync(id, suggestNorms));
    [HttpGet("review")] public async Task<ActionResult<ApiResponse<EstimateReviewDto>>> Review(long id) => Ok(await svc.GetAsync(id));
    [HttpPost("submit-review")]
    public async Task<ActionResult<ApiResponse<EstimateReviewDto>>> Submit(long id, EstimateSubmitInput input) => Ok(await svc.SubmitAsync(id, input));
}

/// <summary>Cost summary templates (V077, docs/19 §5.7): view with est.boq.view, change with est.template.manage.</summary>
[Route("api/est-calc-templates")]
public sealed class CalcTemplatesController(CalcTemplateService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<CalcTemplateListItem>>>> List([FromQuery] CalcTemplateQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<CalcTemplateDto>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<CalcTemplateDto>>> Create(CalcTemplateInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<CalcTemplateDto>>> Update(long id, CalcTemplateInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/activate")]
    public async Task<ActionResult<ApiResponse<CalcTemplateDto>>> Activate(long id, CalcTemplateStatusInput input) => Ok(await svc.ActivateAsync(id, input));
    [HttpPost("{id:long}/retire")]
    public async Task<ActionResult<ApiResponse<CalcTemplateDto>>> Retire(long id, CalcTemplateStatusInput input) => Ok(await svc.RetireAsync(id, input));
    [HttpPost("{id:long}/versions")] public async Task<ActionResult<ApiResponse<CalcTemplateDto>>> NewVersion(long id) => Ok(await svc.NewVersionAsync(id));
    [HttpDelete("{id:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> Delete(long id, [FromQuery] string? rowVersion) { await svc.DeleteAsync(id, rowVersion); return Ok(true); }
    [HttpPost("{id:long}/test")]
    public async Task<ActionResult<ApiResponse<CalcTestResult>>> Test(long id, CalcTemplateTestInput input) => Ok(await svc.TestAsync(id, input));
    [HttpPost("test")] public async Task<ActionResult<ApiResponse<CalcTestResult>>> TestLines(CalcTemplateTestInput input) => Ok(await svc.TestAsync(null, input));
}
