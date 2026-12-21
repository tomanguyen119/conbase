using ClosedXML.Excel;
using Conbase.Application.Documents;
using Conbase.Application.Estimates;
using Conbase.Shared;
using Conbase.Api.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Sec = Conbase.Application.Security;

namespace Conbase.Api.Controllers;

/// <summary>
/// Estimating library (V076, docs/19 §5.3–§5.5): legal documents, resources, norm books, price books, Excel import (preview then commit) and lookup.
/// Permissions, project scope and read-only rules are checked in <see cref="LibraryService"/>.
/// </summary>
[Route("api/est-library")]
public sealed class EstimateLibraryController(LibraryService svc, PriceBuildUpService buildUps) : ApiControllerBase
{
    // ---- D4-01: machine shift / labour price build-ups of a price book (computed on the server into the book)
    [HttpGet("price-sets/{id:long}/build-ups")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PriceBuildUpDto>>>> BuildUps(long id) => Ok(await buildUps.ListAsync(id));
    [HttpPut("price-sets/{id:long}/build-ups/{resourceId:long}")]
    public async Task<ActionResult<ApiResponse<PriceBuildUpDto>>> SaveBuildUp(long id, long resourceId, PriceBuildUpInput input) =>
        Ok(await buildUps.SaveAsync(id, resourceId, input));
    [HttpDelete("price-sets/{id:long}/build-ups/{resourceId:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> DeleteBuildUp(long id, long resourceId) { await buildUps.DeleteAsync(id, resourceId); return Ok(true); }
    [HttpPost("price-sets/{id:long}/build-ups/recompute")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PriceBuildUpDto>>>> RecomputeBuildUps(long id) => Ok(await buildUps.RecomputeAsync(id));

    private const long UploadLimit = LibraryService.MaxImportBytes + 1024 * 1024;

    // ---------------------------------------------------------------- legal documents
    [HttpGet("legal-docs")] public async Task<ActionResult<ApiResponse<IReadOnlyList<LegalDocDto>>>> LegalDocs([FromQuery] LegalDocQuery q) => Ok(await svc.LegalDocsAsync(q));
    [HttpGet("legal-docs/{id:long}")]
    public async Task<ActionResult<ApiResponse<LegalDocDto>>> LegalDoc(long id, [FromQuery] DateOnly? asOf) => Ok(await svc.LegalDocAsync(id, asOf));
    [HttpPost("legal-docs")] public async Task<ActionResult<ApiResponse<LegalDocDto>>> CreateLegal(LegalDocInput input) => Created(await svc.CreateLegalAsync(input));
    [HttpPut("legal-docs/{id:long}")] public async Task<ActionResult<ApiResponse<LegalDocDto>>> UpdateLegal(long id, LegalDocInput input) => Ok(await svc.UpdateLegalAsync(id, input));
    [HttpPost("legal-docs/{id:long}/verify")]
    public async Task<ActionResult<ApiResponse<LegalDocDto>>> VerifyLegal(long id, LegalVerifyInput input) => Ok(await svc.VerifyLegalAsync(id, input));
    [HttpDelete("legal-docs/{id:long}")] public async Task<ActionResult<ApiResponse<bool>>> DeleteLegal(long id) { await svc.DeleteLegalAsync(id); return Ok(true); }

    // ---------------------------------------------------------------- resources
    [HttpGet("resources")] public async Task<ActionResult<ApiResponse<PagedResult<ResourceDto>>>> Resources([FromQuery] ResourceQuery q) => Ok(await svc.ResourcesAsync(q));
    [HttpGet("resources/{id:long}")] public async Task<ActionResult<ApiResponse<ResourceDto>>> Resource(long id) => Ok(await svc.ResourceAsync(id));
    [HttpPost("resources")] public async Task<ActionResult<ApiResponse<ResourceDto>>> CreateResource(ResourceInput input) => Created(await svc.CreateResourceAsync(input));
    [HttpPut("resources/{id:long}")] public async Task<ActionResult<ApiResponse<ResourceDto>>> UpdateResource(long id, ResourceInput input) => Ok(await svc.UpdateResourceAsync(id, input));
    [HttpDelete("resources/{id:long}")] public async Task<ActionResult<ApiResponse<bool>>> DeleteResource(long id) { await svc.DeleteResourceAsync(id); return Ok(true); }

    // ---------------------------------------------------------------- norm books
    [HttpGet("norm-sets")] public async Task<ActionResult<ApiResponse<PagedResult<NormSetDto>>>> NormSets([FromQuery] NormSetQuery q) => Ok(await svc.NormSetsAsync(q));
    [HttpGet("norm-sets/{id:long}")] public async Task<ActionResult<ApiResponse<NormSetDto>>> NormSet(long id) => Ok(await svc.NormSetAsync(id));
    [HttpPost("norm-sets")] public async Task<ActionResult<ApiResponse<NormSetDto>>> CreateNormSet(NormSetInput input) => Created(await svc.CreateNormSetAsync(input));
    [HttpPut("norm-sets/{id:long}")] public async Task<ActionResult<ApiResponse<NormSetDto>>> UpdateNormSet(long id, NormSetInput input) => Ok(await svc.UpdateNormSetAsync(id, input));
    [HttpPost("norm-sets/{id:long}/publish")]
    public async Task<ActionResult<ApiResponse<NormSetDto>>> PublishNormSet(long id, LibraryPublishInput input) => Ok(await svc.PublishNormSetAsync(id, input));
    [HttpPost("norm-sets/{id:long}/retire")]
    public async Task<ActionResult<ApiResponse<NormSetDto>>> RetireNormSet(long id, LibraryPublishInput input) => Ok(await svc.RetireNormSetAsync(id, input));
    [HttpDelete("norm-sets/{id:long}")] public async Task<ActionResult<ApiResponse<bool>>> DeleteNormSet(long id) { await svc.DeleteNormSetAsync(id); return Ok(true); }

    [HttpGet("norm-sets/{id:long}/norms")]
    public async Task<ActionResult<ApiResponse<PagedResult<NormListItem>>>> Norms(long id, [FromQuery] NormQuery q) => Ok(await svc.NormsAsync(id, q));
    [HttpGet("norm-sets/{id:long}/chapters")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<string>>>> Chapters(long id) => Ok(await svc.ChaptersAsync(id));
    [HttpPost("norm-sets/{id:long}/norms")]
    public async Task<ActionResult<ApiResponse<NormDto>>> CreateNorm(long id, NormInput input) => Created(await svc.CreateNormAsync(id, input));
    [HttpGet("norms/{normId:long}")] public async Task<ActionResult<ApiResponse<NormDto>>> Norm(long normId) => Ok(await svc.NormAsync(normId));
    [HttpPut("norms/{normId:long}")] public async Task<ActionResult<ApiResponse<NormDto>>> UpdateNorm(long normId, NormInput input) => Ok(await svc.UpdateNormAsync(normId, input));
    [HttpDelete("norms/{normId:long}")] public async Task<ActionResult<ApiResponse<bool>>> DeleteNorm(long normId) { await svc.DeleteNormAsync(normId); return Ok(true); }

    /// <summary>Lookup by code, by name (accent-free) or approximately. <paramref name="sets"/>: comma-separated book ids (optional).</summary>
    [HttpGet("norms/search")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<NormHit>>>> Search([FromQuery] string? q, [FromQuery] string? sets, [FromQuery] bool includeDraft = false,
        [FromQuery] int limit = 50) => Ok(await svc.SearchNormsAsync(q, ParseIds(sets), includeDraft, limit));

    [HttpGet("norms/compare")]
    public async Task<ActionResult<ApiResponse<NormCompareResult>>> CompareNorm([FromQuery] string? code) => Ok(await svc.CompareNormAsync(code ?? ""));

    [HttpPost("norm-sets/{id:long}/import/preview"), RequestSizeLimit(UploadLimit), RequestFormLimits(MultipartBodyLengthLimit = UploadLimit),
     Consumes("multipart/form-data")]
    public async Task<ActionResult<ApiResponse<ImportPreview>>> PreviewNorms(long id, [FromForm] ImportForm form) =>
        Ok(await svc.PreviewNormImportAsync(id, form.ToFile(), form.Options()));

    [HttpPost("norm-sets/{id:long}/import"), RequestSizeLimit(UploadLimit), RequestFormLimits(MultipartBodyLengthLimit = UploadLimit),
     Consumes("multipart/form-data")]
    public async Task<ActionResult<ApiResponse<ImportResult>>> ImportNorms(long id, [FromForm] ImportForm form) =>
        Ok(await svc.ImportNormsAsync(id, form.ToFile(), form.Options()));

    // ---------------------------------------------------------------- price books
    [HttpGet("price-sets")] public async Task<ActionResult<ApiResponse<PagedResult<PriceSetDto>>>> PriceSets([FromQuery] PriceSetQuery q) => Ok(await svc.PriceSetsAsync(q));
    [HttpGet("price-sets/{id:long}")] public async Task<ActionResult<ApiResponse<PriceSetDto>>> PriceSet(long id) => Ok(await svc.PriceSetAsync(id));
    [HttpPost("price-sets")] public async Task<ActionResult<ApiResponse<PriceSetDto>>> CreatePriceSet(PriceSetInput input) => Created(await svc.CreatePriceSetAsync(input));
    [HttpPut("price-sets/{id:long}")] public async Task<ActionResult<ApiResponse<PriceSetDto>>> UpdatePriceSet(long id, PriceSetInput input) => Ok(await svc.UpdatePriceSetAsync(id, input));
    [HttpPost("price-sets/{id:long}/publish")]
    public async Task<ActionResult<ApiResponse<PriceSetDto>>> PublishPriceSet(long id, LibraryPublishInput input) => Ok(await svc.PublishPriceSetAsync(id, input));
    [HttpPost("price-sets/{id:long}/archive")]
    public async Task<ActionResult<ApiResponse<PriceSetDto>>> ArchivePriceSet(long id, LibraryPublishInput input) => Ok(await svc.ArchivePriceSetAsync(id, input));
    [HttpDelete("price-sets/{id:long}")] public async Task<ActionResult<ApiResponse<bool>>> DeletePriceSet(long id) { await svc.DeletePriceSetAsync(id); return Ok(true); }

    [HttpGet("price-sets/{id:long}/prices")]
    public async Task<ActionResult<ApiResponse<PagedResult<ResourcePriceDto>>>> Prices(long id, [FromQuery] PriceQuery q) => Ok(await svc.PricesAsync(id, q));
    [HttpPost("price-sets/{id:long}/prices/batch"), RequestSizeLimit(8_000_000)]
    public async Task<ActionResult<ApiResponse<PriceBatchResult>>> SavePrices(long id, PriceBatchInput input) => Ok(await svc.SavePricesAsync(id, input));
    [HttpPost("price-sets/{id:long}/from-history")]
    public async Task<ActionResult<ApiResponse<PriceBatchResult>>> FromHistory(long id, PriceHistoryInput input) => Ok(await svc.PricesFromHistoryAsync(id, input));
    [HttpGet("price-sets/{id:long}/compare/{otherId:long}")]
    public async Task<ActionResult<ApiResponse<PriceCompareResult>>> ComparePrices(long id, long otherId) => Ok(await svc.ComparePricesAsync(id, otherId));

    [HttpPost("price-sets/{id:long}/import/preview"), RequestSizeLimit(UploadLimit), RequestFormLimits(MultipartBodyLengthLimit = UploadLimit),
     Consumes("multipart/form-data")]
    public async Task<ActionResult<ApiResponse<ImportPreview>>> PreviewPrices(long id, [FromForm] ImportForm form) =>
        Ok(await svc.PreviewPriceImportAsync(id, form.ToFile(), form.Options()));

    [HttpPost("price-sets/{id:long}/import"), RequestSizeLimit(UploadLimit), RequestFormLimits(MultipartBodyLengthLimit = UploadLimit),
     Consumes("multipart/form-data")]
    public async Task<ActionResult<ApiResponse<ImportResult>>> ImportPrices(long id, [FromForm] ImportForm form) =>
        Ok(await svc.ImportPricesAsync(id, form.ToFile(), form.Options()));

    /// <summary>Empty import template (headers only): <c>norms</c> or <c>prices</c>.</summary>
    [HttpGet("templates/{kind}.xlsx")]
    public async Task<ExportActionResult> Template(string kind)
    {
        var headers = await svc.TemplateHeadersAsync(kind); // library permission; unknown kind refused
        var fileName = $"mau-{kind}.xlsx";
        return await this.ExportAsync(new Sec.ExportRequest(Sec.ExportModules.EstimateLibrary, Sec.ExportDocumentTypes.ImportTemplate, Sec.ExportFormats.Xlsx,
            fileName, RowCount: 0, Purpose: Sec.ExportPurposes.Download), () => Task.FromResult(BuildTemplate(kind, headers, fileName)));
    }

    private static Sec.ExportFile BuildTemplate(string kind, IReadOnlyList<string> headers, string fileName)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(kind == "norms" ? "Dinh muc" : "Bo gia");
        for (var c = 0; c < headers.Count; c++) ws.Cell(1, c + 1).Value = headers[c];
        ws.Row(1).Style.Font.Bold = true;
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return new Sec.ExportFile(ms.ToArray(), Excel.XlsxContentType, fileName);
    }

    private static IReadOnlyList<long>? ParseIds(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv)) return null;
        var ids = new List<long>();
        foreach (var part in csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!long.TryParse(part, out var id) || id <= 0) throw ValidationException.For("sets", "Danh sách bộ định mức không hợp lệ.");
            ids.Add(id);
        }
        return ids;
    }

    public sealed class ImportForm
    {
        public IFormFile? File { get; set; }
        public string? SheetName { get; set; }
        public bool CreateMissingResources { get; set; } = true;

        public IncomingFile ToFile() => File is null
            ? throw ValidationException.For("file", "Chưa chọn tệp.")
            : new IncomingFile(File.FileName, File.ContentType, File.Length, File.OpenReadStream);

        public LibraryImportOptions Options() => new(string.IsNullOrWhiteSpace(SheetName) ? null : SheetName.Trim(), CreateMissingResources);
    }
}
