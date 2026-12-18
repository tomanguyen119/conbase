using ClosedXML.Excel;
using Conbase.Application.Estimates;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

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
    public async Task<IActionResult> Export(long id, [FromQuery] bool takeoff = true)
    {
        var (sheet, lines) = await svc.ExportDataAsync(id, takeoff);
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
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{sheet.BoqNo}-v{sheet.VersionNo}.xlsx");
    }
}

[Route("api/formulas")]
public sealed class FormulasController(BoqSheetService svc) : ApiControllerBase
{
    /// <summary>Checks a takeoff formula and computes it for the given D1, D2, D3, N. Reads and writes nothing.</summary>
    [HttpPost("evaluate")][RequestSizeLimit(8_192)]
    public async Task<ActionResult<ApiResponse<FormulaEvalResult>>> Evaluate(FormulaEvalInput input) => Ok(await svc.EvaluateAsync(input));
}
