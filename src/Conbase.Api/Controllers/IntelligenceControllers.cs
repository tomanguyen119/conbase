using Conbase.Application.Construction;
using Conbase.Application.Documents;
using Conbase.Application.Finance;
using Conbase.Shared;
using Conbase.Api.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Sec = Conbase.Application.Security;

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
    public async Task<ExportActionResult> PhotoFile(long id)
    {
        var file = await svc.PhotoFileAsync(id); // project view permission + project scope of the photo
        await using var _ = file.Content;
        return await this.ExportAsync(new Sec.ExportRequest(Sec.ExportModules.Construction, Sec.ExportDocumentTypes.SitePhoto,
            Sec.ExportFormats.FromFileName(file.FileName), file.FileName, file.DocumentCode, "ops.SitePhoto", id, file.ProjectId,
            Sec.ExportFiles.ClassificationOf(file.Confidentiality), Purpose: Sec.ExportPurposes.Download), () => Sec.ExportFiles.ReadAsync(file));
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

/// <summary>
/// S2 Contract & Claim Intelligence: reading contracts with verbatim citations (AI_EXTRACTED → USER_CONFIRMED / REJECTED), obligations, milestones,
/// contract events with notice deadlines and claims. Approval of a claim runs through the workflow; sending a notice or a claim is recorded by a person.
/// </summary>
[Route("api")]
public sealed class ContractIntelligenceController(Conbase.Application.Contracts.ContractReaderService reader,
    Conbase.Application.Contracts.ContractObligationService obligations, Conbase.Application.Contracts.ContractClaimService claims) : ApiControllerBase
{
    // overview & reading
    [HttpGet("contracts/{id:long}/intelligence")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Contracts.ContractIntelDto>>> Get(long id) => Ok(await reader.GetAsync(id));
    [HttpGet("contract-analyses/{id:long}/pages/{pageNo:int}")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Contracts.ContractPageDto>>> Page(long id, int pageNo) => Ok(await reader.PageAsync(id, pageNo));
    [HttpPost("contracts/{id:long}/analyses")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Contracts.AnalysisDto>>> Analyze(long id, Conbase.Application.Contracts.AnalyzeInput input,
        CancellationToken ct) => Created(await reader.AnalyzeAsync(id, input, ct));

    // clauses
    [HttpPost("contracts/{id:long}/clauses")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Contracts.ClauseDto>>> AddClause(long id, Conbase.Application.Contracts.ClauseInput input) =>
        Created(await reader.AddClauseAsync(id, input));
    [HttpPost("clauses/{id:long}/confirm")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Contracts.ClauseDto>>> Confirm(long id, Conbase.Application.Contracts.ClauseReviewInput input) =>
        Ok(await reader.ConfirmClauseAsync(id, input));
    [HttpPost("clauses/{id:long}/reject")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Contracts.ClauseDto>>> Reject(long id, Conbase.Application.Contracts.ContractNoteInput input) =>
        Ok(await reader.RejectClauseAsync(id, input));

    // obligations & milestones
    [HttpPost("contracts/{id:long}/obligations")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Contracts.ObligationDto>>> CreateObligation(long id,
        Conbase.Application.Contracts.ObligationInput input) => Created(await obligations.CreateObligationAsync(id, input));
    [HttpPut("obligations/{id:long}")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Contracts.ObligationDto>>> UpdateObligation(long id,
        Conbase.Application.Contracts.ObligationInput input) => Ok(await obligations.UpdateObligationAsync(id, input));
    [HttpPost("obligations/{id:long}/status")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Contracts.ObligationDto>>> ObligationStatus(long id,
        Conbase.Application.Contracts.ObligationStatusInput input) => Ok(await obligations.SetObligationStatusAsync(id, input));
    [HttpPost("contracts/{id:long}/milestones")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Contracts.ContractMilestoneDto>>> CreateMilestone(long id,
        Conbase.Application.Contracts.ContractMilestoneInput input) => Created(await obligations.CreateMilestoneAsync(id, input));
    [HttpPost("contract-milestones/{id:long}/status")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Contracts.ContractMilestoneDto>>> MilestoneStatus(long id,
        Conbase.Application.Contracts.MilestoneStatusInput input) => Ok(await obligations.SetMilestoneStatusAsync(id, input));

    // events
    [HttpPost("contracts/{id:long}/events")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Contracts.ContractEventDto>>> CreateEvent(long id,
        Conbase.Application.Contracts.ContractEventInput input) => Created(await obligations.CreateEventAsync(id, input));
    [HttpPost("contract-events/{id:long}/notice")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Contracts.ContractEventDto>>> Notice(long id,
        Conbase.Application.Contracts.EventNoticeInput input) => Ok(await obligations.RecordNoticeAsync(id, input));
    [HttpPost("contract-events/{id:long}/close")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Contracts.ContractEventDto>>> CloseEvent(long id,
        Conbase.Application.Contracts.ContractNoteInput input) => Ok(await obligations.CloseEventAsync(id, input));

    // claims
    public sealed record ClaimCreateBody(string ClaimType, string Title, string Basis, decimal? ClaimedAmount, int? ClaimedDays,
        IReadOnlyList<Conbase.Application.Contracts.ContractClaimEvidenceInput>? Evidence);

    [HttpPost("contracts/{id:long}/claims")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Contracts.ContractClaimDetail>>> CreateClaim(long id, ClaimCreateBody body) =>
        Created(await claims.CreateAsync(id, new Conbase.Application.Contracts.ContractClaimInput(body.ClaimType, body.Title, body.Basis, body.ClaimedAmount,
            body.ClaimedDays), body.Evidence));
    [HttpGet("contract-claims/{id:long}")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Contracts.ContractClaimDetail>>> GetClaim(long id) => Ok(await claims.GetAsync(id));
    [HttpPut("contract-claims/{id:long}")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Contracts.ContractClaimDetail>>> UpdateClaim(long id, Conbase.Application.Contracts.ContractClaimInput input) =>
        Ok(await claims.UpdateAsync(id, input));
    [HttpPost("contract-claims/{id:long}/evidence")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Contracts.ContractClaimDetail>>> AddEvidence(long id,
        Conbase.Application.Contracts.ContractClaimEvidenceInput input) => Ok(await claims.AddEvidenceAsync(id, input));
    [HttpDelete("contract-claims/{id:long}/evidence/{evidenceId:long}")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Contracts.ContractClaimDetail>>> RemoveEvidence(long id, long evidenceId) =>
        Ok(await claims.RemoveEvidenceAsync(id, evidenceId));
    [HttpPost("contract-claims/{id:long}/submit")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Contracts.ContractClaimDetail>>> SubmitClaim(long id) => Ok(await claims.SubmitForApprovalAsync(id));
    [HttpPost("contract-claims/{id:long}/sent")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Contracts.ContractClaimDetail>>> ClaimSent(long id,
        Conbase.Application.Contracts.ContractClaimSubmissionInput input) => Ok(await claims.RecordSubmissionAsync(id, input));
    [HttpPost("contract-claims/{id:long}/decision")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Contracts.ContractClaimDetail>>> ClaimDecision(long id,
        Conbase.Application.Contracts.ContractClaimDecisionInput input) => Ok(await claims.RecordDecisionAsync(id, input));
    [HttpPost("contract-claims/{id:long}/close")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Contracts.ContractClaimDetail>>> CloseClaim(long id,
        Conbase.Application.Contracts.ContractNoteInput input) => Ok(await claims.CloseAsync(id, input));
}

/// <summary>
/// S3 Cashflow &amp; Financing Intelligence. Forecasts are computed from the books on each request (never stored); scenarios are declarative what-ifs
/// and never touch a ledger. Company views need company-wide data scope; project views need access to that project.
/// </summary>
[Route("api")]
public sealed class CashflowController(CashflowService svc) : ApiControllerBase
{
    [HttpGet("cashflow")]
    public async Task<ActionResult<ApiResponse<CashflowForecastDto>>> Forecast([FromQuery] CashflowQuery q) => Ok(await svc.ForecastAsync(q));
    [HttpGet("projects/{projectId:long}/cashflow")]
    public async Task<ActionResult<ApiResponse<CashflowForecastDto>>> ProjectForecast(long projectId, [FromQuery] CashflowQuery q) =>
        Ok(await svc.ProjectForecastAsync(projectId, q));
    [HttpGet("cashflow/compare")]
    public async Task<ActionResult<ApiResponse<ScenarioComparisonDto>>> Compare([FromQuery] long scenarioId, [FromQuery] CashflowQuery q) =>
        Ok(await svc.CompareAsync(scenarioId, q));
    [HttpGet("cashflow/working-capital")]
    public async Task<ActionResult<ApiResponse<WorkingCapitalDto>>> WorkingCapital([FromQuery] long? projectId) => Ok(await svc.WorkingCapitalAsync(projectId));
    [HttpGet("cashflow/dashboard")]
    public async Task<ActionResult<ApiResponse<CfoDashboardDto>>> Dashboard() => Ok(await svc.DashboardAsync());
    [HttpGet("cashflow/payment-priority")]
    public async Task<ActionResult<ApiResponse<PaymentPriorityDto>>> PaymentPriority([FromQuery] long? projectId) => Ok(await svc.PaymentPriorityAsync(projectId));

    [HttpGet("cashflow/items")]
    public async Task<ActionResult<ApiResponse<PagedResult<CashflowItemDto>>>> Items([FromQuery] CashflowItemQuery q) => Ok(await svc.ItemsAsync(q));
    [HttpPost("cashflow/items")]
    public async Task<ActionResult<ApiResponse<CashflowItemDto>>> CreateItem(CashflowItemInput input) => Created(await svc.CreateItemAsync(input));
    [HttpPut("cashflow/items/{id:long}")]
    public async Task<ActionResult<ApiResponse<CashflowItemDto>>> UpdateItem(long id, CashflowItemInput input) => Ok(await svc.UpdateItemAsync(id, input));
    [HttpPost("cashflow/items/{id:long}/cancel")]
    public async Task<ActionResult<ApiResponse<CashflowItemDto>>> CancelItem(long id, CashflowCancelInput input) => Ok(await svc.CancelItemAsync(id, input));

    [HttpGet("cashflow/scenarios")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CashflowScenarioDto>>>> Scenarios([FromQuery] bool includeArchived = false) =>
        Ok(await svc.ScenariosAsync(includeArchived));
    [HttpGet("cashflow/scenarios/{id:long}")]
    public async Task<ActionResult<ApiResponse<CashflowScenarioDto>>> Scenario(long id) => Ok(await svc.ScenarioAsync(id));
    [HttpPost("cashflow/scenarios")]
    public async Task<ActionResult<ApiResponse<CashflowScenarioDto>>> CreateScenario(CashflowScenarioInput input) => Created(await svc.CreateScenarioAsync(input));
    [HttpPut("cashflow/scenarios/{id:long}")]
    public async Task<ActionResult<ApiResponse<CashflowScenarioDto>>> UpdateScenario(long id, CashflowScenarioInput input) =>
        Ok(await svc.UpdateScenarioAsync(id, input));
    [HttpPost("cashflow/scenarios/{id:long}/archive")]
    public async Task<ActionResult<ApiResponse<CashflowScenarioDto>>> Archive(long id, CashflowStatusInput input) =>
        Ok(await svc.SetScenarioStatusAsync(id, "ARCHIVED", input.RowVersion));
    [HttpPost("cashflow/scenarios/{id:long}/restore")]
    public async Task<ActionResult<ApiResponse<CashflowScenarioDto>>> Restore(long id, CashflowStatusInput input) =>
        Ok(await svc.SetScenarioStatusAsync(id, "ACTIVE", input.RowVersion));
}
