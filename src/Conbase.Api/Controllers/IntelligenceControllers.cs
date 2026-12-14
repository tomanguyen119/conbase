using Conbase.Application.Construction;
using Conbase.Application.Documents;
using Conbase.Application.Finance;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

/// <summary>S1 Field Intelligence: field issues raised on site (mobile, offline-tolerant via clientRequestId) and site photos.</summary>
[Route("api")]
public sealed class FieldIntelligenceController(FieldIssueService svc) : ApiControllerBase
{
    [HttpGet("projects/{projectId:long}/field-issues")]
    public async Task<ActionResult<ApiResponse<PagedResult<FieldIssueListItem>>>> List(long projectId, [FromQuery] FieldIssueQuery q) => Ok(await svc.ListAsync(projectId, q));
    [HttpPost("projects/{projectId:long}/field-issues")]
    public async Task<ActionResult<ApiResponse<FieldIssueDetail>>> Create(long projectId, FieldIssueInput input) => Created(await svc.CreateAsync(projectId, input));
    [HttpGet("projects/{projectId:long}/field-intelligence")]
    public async Task<ActionResult<ApiResponse<FieldSummary>>> Summary(long projectId) => Ok(await svc.SummaryAsync(projectId));

    [HttpGet("field-issues/{id:long}")] public async Task<ActionResult<ApiResponse<FieldIssueDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPut("field-issues/{id:long}")]
    public async Task<ActionResult<ApiResponse<FieldIssueDetail>>> Update(long id, FieldIssueInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("field-issues/{id:long}/start")]
    public async Task<ActionResult<ApiResponse<FieldIssueDetail>>> Start(long id, IssueNoteInput input) => Ok(await svc.StartAsync(id, input));
    [HttpPost("field-issues/{id:long}/resolve")]
    public async Task<ActionResult<ApiResponse<FieldIssueDetail>>> Resolve(long id, IssueResolveInput input) => Ok(await svc.ResolveAsync(id, input));
    [HttpPost("field-issues/{id:long}/verify")]
    public async Task<ActionResult<ApiResponse<FieldIssueDetail>>> Verify(long id, IssueNoteInput input) => Ok(await svc.VerifyAsync(id, input));
    [HttpPost("field-issues/{id:long}/return")]
    public async Task<ActionResult<ApiResponse<FieldIssueDetail>>> Return(long id, IssueNoteInput input) => Ok(await svc.ReturnAsync(id, input));
    [HttpPost("field-issues/{id:long}/cancel")]
    public async Task<ActionResult<ApiResponse<FieldIssueDetail>>> Cancel(long id, IssueNoteInput input) => Ok(await svc.CancelAsync(id, input));

    [HttpPost("field-issues/{id:long}/photos"), RequestSizeLimit(DocumentService.MaxFileSize + 1024 * 1024), Consumes("multipart/form-data")]
    public async Task<ActionResult<ApiResponse<SitePhotoDto>>> AddIssuePhoto(long id, [FromForm] PhotoForm form) =>
        Created(await svc.AddIssuePhotoAsync(id, form.Meta(), form.Incoming()));

    [HttpGet("projects/{projectId:long}/site-photos")]
    public async Task<ActionResult<ApiResponse<PagedResult<SitePhotoDto>>>> Photos(long projectId, [FromQuery] SitePhotoQuery q) => Ok(await svc.PhotosAsync(projectId, q));
    [HttpPost("projects/{projectId:long}/site-photos"), RequestSizeLimit(DocumentService.MaxFileSize + 1024 * 1024), Consumes("multipart/form-data")]
    public async Task<ActionResult<ApiResponse<SitePhotoDto>>> AddProjectPhoto(long projectId, [FromForm] PhotoForm form) =>
        Created(await svc.AddProjectPhotoAsync(projectId, form.Meta(), form.Incoming()));

    [HttpGet("site-photos/{id:long}/file")]
    public async Task<IActionResult> PhotoFile(long id)
    {
        var file = await svc.PhotoFileAsync(id);
        Response.Headers.CacheControl = "private, max-age=300";
        return File(file.Content, file.ContentType, file.FileName);
    }

    public sealed class PhotoForm
    {
        public IFormFile? File { get; set; }
        public string? Stage { get; set; }
        public string? Caption { get; set; }
        public DateTime? TakenAt { get; set; }
        public decimal? Latitude { get; set; }
        public decimal? Longitude { get; set; }
        public long? SiteDiaryId { get; set; }
        public long? WbsItemId { get; set; }
        public string? ClientRequestId { get; set; }

        public PhotoMeta Meta() => new(Stage, Caption, TakenAt, Latitude, Longitude, SiteDiaryId, WbsItemId, ClientRequestId);
        public IncomingFile Incoming() => File is null
            ? throw ValidationException.For("file", "Chưa chọn ảnh.")
            : new IncomingFile(File.FileName, File.ContentType, File.Length, File.OpenReadStream);
    }
}

/// <summary>S1 Cost Intelligence: profit picture, profit trend and rule-based cost anomalies of a project.</summary>
[Route("api")]
public sealed class CostIntelligenceController(CostIntelligenceService svc) : ApiControllerBase
{
    [HttpGet("projects/{projectId:long}/cost-intelligence")]
    public async Task<ActionResult<ApiResponse<CostIntelligenceDto>>> Get(long projectId) => Ok(await svc.GetAsync(projectId));
    [HttpGet("projects/{projectId:long}/profit-snapshots")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ProfitSnapshotDto>>>> Snapshots(long projectId) => Ok(await svc.SnapshotsAsync(projectId));
    [HttpPost("projects/{projectId:long}/profit-snapshots")]
    public async Task<ActionResult<ApiResponse<ProfitSnapshotDto>>> Snapshot(long projectId) => Created(await svc.SnapshotAsync(projectId));
    [HttpGet("projects/{projectId:long}/cost-anomalies")]
    public async Task<ActionResult<ApiResponse<PagedResult<CostAnomalyDto>>>> Anomalies(long projectId, [FromQuery] AnomalyQuery q) => Ok(await svc.AnomaliesAsync(projectId, q));
    [HttpPost("projects/{projectId:long}/cost-anomalies/scan")]
    public async Task<ActionResult<ApiResponse<AnomalyScanResult>>> Scan(long projectId) => Ok(await svc.ScanAsync(projectId));
    [HttpPost("cost-anomalies/{id:long}/status")]
    public async Task<ActionResult<ApiResponse<CostAnomalyDto>>> Decide(long id, AnomalyDecisionInput input) => Ok(await svc.DecideAsync(id, input));
}
