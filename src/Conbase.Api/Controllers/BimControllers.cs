using Conbase.Application.Bim;
using Conbase.Application.Documents;
using Conbase.Shared;
using Conbase.Api.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Sec = Conbase.Application.Security;

namespace Conbase.Api.Controllers;

/// <summary>
/// S5 Project Digital Twin: IFC models and versions (processed in the background, never inside the request), elements and properties, links between
/// IFC elements (by GlobalId) and ERP records, version comparison, viewpoints, 4D progress and 5D cost on the model. Every action checks permission,
/// company and project scope in the services; a link target also requires the permission to view that kind of record.
/// </summary>
[Route("api")]
public sealed class BimController(BimModelService models, BimMappingService mappings, BimInsightService insight) : ApiControllerBase
{
    // ---- models & versions
    [HttpGet("projects/{projectId:long}/bim/models")]
    public async Task<ActionResult<ApiResponse<PagedResult<BimModelDto>>>> List(long projectId, [FromQuery] BimModelQuery q) =>
        Ok(await models.ListAsync(projectId, q));
    [HttpGet("bim/models")]
    public async Task<ActionResult<ApiResponse<PagedResult<BimModelDto>>>> ListAll([FromQuery] BimModelQuery q) => Ok(await models.ListAsync(null, q));
    [HttpPost("projects/{projectId:long}/bim/models")]
    public async Task<ActionResult<ApiResponse<BimModelDto>>> Create(long projectId, BimModelInput input) => Created(await models.CreateAsync(projectId, input));
    [HttpGet("bim/models/{id:long}")]
    public async Task<ActionResult<ApiResponse<BimModelDetail>>> Get(long id) => Ok(await models.GetAsync(id));
    [HttpPut("bim/models/{id:long}")]
    public async Task<ActionResult<ApiResponse<BimModelDto>>> Update(long id, BimModelUpdateBody body) =>
        Ok(await models.UpdateAsync(id, new BimModelInput(body.ModelCode, body.ModelName, body.Discipline, body.Description), body.Status));

    /// <summary>Stores the IFC file and queues it; the response returns at once with the version in PENDING.</summary>
    [HttpPost("bim/models/{id:long}/versions"), RequestSizeLimit(BimValues.MaxUploadBytes + 1024 * 1024),
     RequestFormLimits(MultipartBodyLengthLimit = BimValues.MaxUploadBytes + 1024 * 1024), Consumes("multipart/form-data")]
    public async Task<ActionResult<ApiResponse<ModelVersionDto>>> Upload(long id, [FromForm] BimUploadForm form)
    {
        if (form.File is null) throw ValidationException.For("file", "Chưa chọn tệp IFC.");
        return Created(await models.UploadVersionAsync(id,
            new IncomingFile(form.File.FileName, form.File.ContentType, form.File.Length, form.File.OpenReadStream), form.ChangeNote));
    }

    [HttpPost("bim/models/{id:long}/versions/{versionId:long}/retry")]
    public async Task<ActionResult<ApiResponse<ModelVersionDto>>> Retry(long id, long versionId) => Ok(await models.RetryAsync(id, versionId));

    /// <summary>The IFC file of a processed version, for the browser viewer (streamed, range requests allowed).</summary>
    [HttpGet("bim/models/{id:long}/versions/{versionId:long}/file")]
    public async Task<ExportActionResult> VersionFile(long id, long versionId)
    {
        var file = await models.VersionFileAsync(id, versionId); // BIM view permission, company / project scope, version READY
        // the original IFC bytes, streamed from storage (up to 2 GB, never loaded into memory): the pipeline applies the download policy and
        // audits with the SHA-256 of what was sent, but never changes the IFC structure; range requests are honoured
        return await this.ExportStoredAsync(new Sec.ExportRequest(Sec.ExportModules.Bim, Sec.ExportDocumentTypes.IfcModel, Sec.ExportFormats.Ifc, file.FileName,
                file.DocumentCode, "bim.ModelVersion", versionId, file.ProjectId, Sec.ExportFiles.ClassificationOf(file.Confidentiality),
                Purpose: Sec.ExportPurposes.Download),
            file, "application/octet-stream", enableRangeProcessing: true);
    }

    [HttpGet("bim/models/{id:long}/compare")]
    public async Task<ActionResult<ApiResponse<VersionCompareDto>>> Compare(long id, [FromQuery] long from, [FromQuery] long to, [FromQuery] string? change) =>
        Ok(await models.CompareAsync(id, from, to, change));

    // ---- elements
    [HttpGet("bim/models/{id:long}/elements")]
    public async Task<ActionResult<ApiResponse<PagedResult<ElementDto>>>> Elements(long id, [FromQuery] ElementQuery q) => Ok(await models.ElementsAsync(id, q));
    [HttpGet("bim/models/{id:long}/elements/{globalId}")]
    public async Task<ActionResult<ApiResponse<ElementDetailDto>>> Element(long id, string globalId, [FromQuery] long? versionId) =>
        Ok(await models.ElementAsync(id, globalId, versionId));
    /// <summary>Same as above with the model in the query (GlobalId is only unique within a model).</summary>
    [HttpGet("bim/elements/{globalId}")]
    public async Task<ActionResult<ApiResponse<ElementDetailDto>>> ElementByGuid(string globalId, [FromQuery] long modelId, [FromQuery] long? versionId) =>
        Ok(await models.ElementAsync(modelId, globalId, versionId));

    // ---- viewpoints
    [HttpGet("bim/models/{id:long}/viewpoints")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ViewpointDto>>>> Viewpoints(long id) => Ok(await models.ViewpointsAsync(id));
    [HttpPost("bim/models/{id:long}/viewpoints")]
    public async Task<ActionResult<ApiResponse<ViewpointDto>>> SaveViewpoint(long id, ViewpointInput input) => Created(await models.SaveViewpointAsync(id, input));
    [HttpDelete("bim/models/{id:long}/viewpoints/{viewpointId:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> DeleteViewpoint(long id, long viewpointId)
    {
        await models.DeleteViewpointAsync(id, viewpointId);
        return Ok(true);
    }

    // ---- mappings
    [HttpGet("bim/models/{id:long}/mapping-targets")]
    public async Task<ActionResult<ApiResponse<PagedResult<TargetOptionDto>>>> Targets(long id, [FromQuery] string type, [FromQuery] string? search) =>
        Ok(await mappings.TargetOptionsAsync(id, type, search));
    [HttpPost("bim/elements/mappings")]
    public async Task<ActionResult<ApiResponse<MappingCreateResult>>> Map(MappingInput input) => Created(await mappings.MapAsync(input));
    [HttpGet("projects/{projectId:long}/bim/mappings")]
    public async Task<ActionResult<ApiResponse<PagedResult<MappingDto>>>> Mappings(long projectId, [FromQuery] MappingQuery q) =>
        Ok(await mappings.ListAsync(projectId, q));
    [HttpGet("bim/models/{id:long}/orphans")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<OrphanDto>>>> Orphans(long id) => Ok(await mappings.OrphansAsync(id));
    [HttpPost("bim/mappings/{id:long}/remap")]
    public async Task<ActionResult<ApiResponse<MappingDto>>> Remap(long id, RemapInput input) => Ok(await mappings.RemapAsync(id, input));
    [HttpPost("bim/mappings/{id:long}/remove")]
    public async Task<ActionResult<ApiResponse<bool>>> Remove(long id, RemoveMappingInput input)
    {
        await mappings.RemoveAsync(id, input);
        return Ok(true);
    }
    [HttpGet("bim/mappings/{id:long}/history")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MappingChangeDto>>>> History(long id) => Ok(await mappings.HistoryAsync(id));

    // ---- 4D / 5D / quantities
    [HttpGet("projects/{projectId:long}/bim/progress")]
    public async Task<ActionResult<ApiResponse<FourDDto>>> Progress(long projectId, [FromQuery] long modelId, [FromQuery] DateOnly? date) =>
        Ok(await insight.FourDAsync(projectId, modelId, date));
    [HttpGet("projects/{projectId:long}/bim/cost")]
    public async Task<ActionResult<ApiResponse<FiveDDto>>> Cost(long projectId, [FromQuery] long modelId, [FromQuery] string? groupBy) =>
        Ok(await insight.FiveDAsync(projectId, modelId, groupBy));
    [HttpGet("bim/models/{id:long}/quantity-check")]
    public async Task<ActionResult<ApiResponse<QuantityCheckDto>>> QuantityCheck(long id) => Ok(await insight.QuantityCheckAsync(id));

    // ---- WBS dependencies (critical path)
    [HttpGet("projects/{projectId:long}/wbs-dependencies")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<WbsDependencyDto>>>> Dependencies(long projectId) => Ok(await insight.DependenciesAsync(projectId));
    [HttpPost("projects/{projectId:long}/wbs-dependencies")]
    public async Task<ActionResult<ApiResponse<WbsDependencyDto>>> AddDependency(long projectId, WbsDependencyInput input) =>
        Created(await insight.AddDependencyAsync(projectId, input));
    [HttpDelete("wbs-dependencies/{id:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> DeleteDependency(long id)
    {
        await insight.DeleteDependencyAsync(id);
        return Ok(true);
    }

    public sealed record BimModelUpdateBody(string ModelCode, string ModelName, string Discipline, string? Description, string? Status);

    public sealed class BimUploadForm
    {
        public IFormFile? File { get; set; }
        public string? ChangeNote { get; set; }
    }
}
