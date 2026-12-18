using Conbase.Application.ClientPortal;
using Conbase.Application.Documents;
using Conbase.Shared;
using Conbase.Api.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Sec = Conbase.Application.Security;

namespace Conbase.Api.Controllers;

/// <summary>
/// S8 Client Portal – the investor's own API. Only CLIENT accounts get past <see cref="ClientContext"/>; every project id is checked against the
/// account's granted, enabled and still-valid project access (anything else is 404). The client middleware gate also keeps CLIENT accounts out of
/// every internal API, so hiding a menu is never the only protection.
/// </summary>
[Route("api/client-portal")]
public sealed class ClientPortalController(ClientPortalService svc) : ApiControllerBase
{
    [HttpGet("me")] public async Task<ActionResult<ApiResponse<ClientMe>>> Me() => Ok(await svc.MeAsync());
    [HttpGet("projects")] public async Task<ActionResult<ApiResponse<IReadOnlyList<ClientProjectItem>>>> Projects() => Ok(await svc.ProjectsAsync());

    [HttpGet("projects/{projectId:long}/overview")]
    public async Task<ActionResult<ApiResponse<ClientOverview>>> Overview(long projectId) => Ok(await svc.OverviewAsync(projectId));

    [HttpGet("projects/{projectId:long}/progress")]
    public async Task<ActionResult<ApiResponse<ProgressDto>>> Progress(long projectId) => Ok(await svc.ProgressAsync(projectId));

    [HttpGet("projects/{projectId:long}/milestones")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MilestoneDto>>>> Milestones(long projectId) => Ok(await svc.MilestonesAsync(projectId));

    [HttpGet("projects/{projectId:long}/acceptances")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<AcceptanceDto>>>> Acceptances(long projectId) => Ok(await svc.AcceptancesAsync(projectId));

    [HttpGet("projects/{projectId:long}/finance")]
    public async Task<ActionResult<ApiResponse<FinanceDto>>> Finance(long projectId) => Ok(await svc.FinanceAsync(projectId));

    [HttpGet("projects/{projectId:long}/photos")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PhotoDto>>>> Photos(long projectId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to) =>
        Ok(await svc.PhotosAsync(projectId, from, to));

    [HttpGet("projects/{projectId:long}/issues")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<IssueDto>>>> Issues(long projectId) => Ok(await svc.IssuesAsync(projectId));

    [HttpGet("projects/{projectId:long}/documents")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ClientDocumentDto>>>> Documents(long projectId, [FromQuery] string? category,
        [FromQuery] string? search) => Ok(await svc.DocumentsAsync(projectId, category, search));

    [HttpGet("projects/{projectId:long}/documents/{publicationId:long}")]
    public async Task<ActionResult<ApiResponse<ClientDocumentDto>>> Document(long projectId, long publicationId) => Ok(await svc.DocumentAsync(projectId, publicationId));

    [HttpPost("projects/{projectId:long}/documents"), RequestSizeLimit(DocumentService.MaxFileSize + 1024 * 1024), Consumes("multipart/form-data")]
    public async Task<ActionResult<ApiResponse<ClientDocumentDto>>> Upload(long projectId, [FromForm] ClientFileForm form)
    {
        if (form.File is null) throw ValidationException.For("file", "Chưa chọn tệp.");
        return Created(await svc.UploadAsync(projectId, form.Category, form.Title, form.Note,
            new IncomingFile(form.File.FileName, form.File.ContentType, form.File.Length, form.File.OpenReadStream)));
    }

    /// <summary>Downloads a published document version, a published photo or a published BIM model file.</summary>
    [HttpGet("projects/{projectId:long}/files/{publicationId:long}")]
    public async Task<ExportActionResult> Download(long projectId, long publicationId, [FromQuery] int? version)
    {
        var f = await svc.DownloadAsync(projectId, publicationId, version); // the client's granted project + an ACTIVE publication, else 404
        await using var _ = f.Content;
        return await this.ExportAsync(new Sec.ExportRequest(Sec.ExportModules.ClientPortal, Sec.ExportDocumentTypes.PublishedFile,
            Sec.ExportFormats.FromFileName(f.FileName), f.FileName, null, "cpt.Publication", publicationId, projectId, Purpose: Sec.ExportPurposes.Download),
            () => Sec.ExportFiles.ReadAsync(f));
    }

    [HttpGet("projects/{projectId:long}/models")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<BimPublicationDto>>>> Models(long projectId) => Ok(await svc.ModelsAsync(projectId));

    [HttpGet("projects/{projectId:long}/reports")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ReportListItem>>>> Reports(long projectId) => Ok(await svc.ReportsAsync(projectId));

    [HttpGet("projects/{projectId:long}/reports/{id:long}")]
    public async Task<ActionResult<ApiResponse<ReportDto>>> Report(long projectId, long id) => Ok(await svc.ReportAsync(projectId, id));

    [HttpGet("projects/{projectId:long}/threads")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ThreadListItem>>>> Threads(long projectId, [FromQuery] string? status) =>
        Ok(await svc.ThreadsAsync(projectId, status));

    [HttpGet("projects/{projectId:long}/threads/{id:long}")]
    public async Task<ActionResult<ApiResponse<ThreadDto>>> Thread(long projectId, long id) => Ok(await svc.ThreadAsync(projectId, id));

    [HttpPost("projects/{projectId:long}/threads")]
    public async Task<ActionResult<ApiResponse<ThreadDto>>> CreateThread(long projectId, ThreadInput input) => Created(await svc.CreateThreadAsync(projectId, input));

    [HttpPost("projects/{projectId:long}/threads/{id:long}/messages")]
    public async Task<ActionResult<ApiResponse<ThreadDto>>> Reply(long projectId, long id, MessageInput input) => Ok(await svc.ReplyAsync(projectId, id, input));

    [HttpPost("projects/{projectId:long}/threads/{id:long}/close")]
    public async Task<ActionResult<ApiResponse<ThreadDto>>> CloseThread(long projectId, long id) => Ok(await svc.CloseThreadAsync(projectId, id));

    [HttpGet("projects/{projectId:long}/approvals")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ApprovalListItem>>>> Approvals(long projectId, [FromQuery] string? status) =>
        Ok(await svc.ApprovalsAsync(projectId, status));

    [HttpGet("projects/{projectId:long}/approvals/{id:long}")]
    public async Task<ActionResult<ApiResponse<ApprovalDto>>> Approval(long projectId, long id) => Ok(await svc.ApprovalAsync(projectId, id));

    /// <summary>Approve / reject / request information – requires the APPROVER role on the project and the account password.</summary>
    [HttpPost("projects/{projectId:long}/approvals/{id:long}/decision")]
    public async Task<ActionResult<ApiResponse<ApprovalDto>>> Decide(long projectId, long id, DecisionInput input) => Ok(await svc.DecideAsync(projectId, id, input));

    [HttpGet("projects/{projectId:long}/activity")]
    public async Task<ActionResult<ApiResponse<PagedResult<ActivityDto>>>> Activity(long projectId, [FromQuery] ListQuery q) => Ok(await svc.ActivityAsync(projectId, q));

    /// <summary>Read-only assistant answering from this account's own portal data.</summary>
    [HttpPost("projects/{projectId:long}/ask")]
    public async Task<ActionResult<ApiResponse<AskResult>>> Ask(long projectId, AskInput input) => Ok(await svc.AskAsync(projectId, input));

    public sealed class ClientFileForm
    {
        public IFormFile? File { get; set; }
        public string? Title { get; set; }
        public string? Category { get; set; }
        public string? Note { get; set; }
    }
}

/// <summary>
/// Contractor side of the client portal (internal accounts). Permissions cpt.portal.view / cpt.portal.manage / cpt.content.publish /
/// cpt.approval.submit and the project data scope are enforced in <see cref="ClientPortalAdminService"/>.
/// </summary>
[Route("api/projects/{projectId:long}/client-portal")]
public sealed class ProjectClientPortalController(ClientPortalAdminService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PortalAdminDto>>> Get(long projectId) => Ok(await svc.GetAsync(projectId));
    [HttpPut("settings")] public async Task<ActionResult<ApiResponse<PortalAdminDto>>> Settings(long projectId, SettingInput input) => Ok(await svc.SaveSettingAsync(projectId, input));

    [HttpPost("users")]
    public async Task<ActionResult<ApiResponse<ClientUserCreated>>> CreateUser(long projectId, CreateClientUserInput input) =>
        Created(await svc.CreateClientUserAsync(projectId, input));

    [HttpPost("users/{userId:long}/reset-password")]
    public async Task<ActionResult<ApiResponse<PasswordResetResult>>> ResetPassword(long projectId, long userId) => Ok(await svc.ResetPasswordAsync(projectId, userId));

    [HttpPost("users/{userId:long}/deactivate")]
    public async Task<ActionResult<ApiResponse<PortalAdminDto>>> Deactivate(long projectId, long userId, PortalReasonInput input) =>
        Ok(await svc.DeactivateUserAsync(projectId, userId, input));

    [HttpPost("accesses")]
    public async Task<ActionResult<ApiResponse<AccessDto>>> Grant(long projectId, GrantAccessInput input) => Created(await svc.GrantAccessAsync(projectId, input));

    [HttpPut("accesses/{accessId:long}")]
    public async Task<ActionResult<ApiResponse<AccessDto>>> UpdateAccess(long projectId, long accessId, UpdateAccessInput input) =>
        Ok(await svc.UpdateAccessAsync(projectId, accessId, input));

    [HttpPost("accesses/{accessId:long}/revoke")]
    public async Task<ActionResult<ApiResponse<AccessDto>>> Revoke(long projectId, long accessId, PortalReasonInput input) =>
        Ok(await svc.RevokeAccessAsync(projectId, accessId, input));

    // ---- publications
    [HttpGet("publications")]
    public async Task<ActionResult<ApiResponse<PagedResult<PublicationListItem>>>> Publications(long projectId, [FromQuery] PublicationQuery q) =>
        Ok(await svc.PublicationsAsync(projectId, q));

    [HttpGet("candidates")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CandidateDto>>>> Candidates(long projectId, [FromQuery] string? itemType, [FromQuery] string? search) =>
        Ok(await svc.CandidatesAsync(projectId, itemType, search));

    [HttpPost("publications")]
    public async Task<ActionResult<ApiResponse<PublicationListItem>>> Publish(long projectId, PublishInput input) => Created(await svc.PublishAsync(projectId, input));

    [HttpPost("publications/{id:long}/versions")]
    public async Task<ActionResult<ApiResponse<PublicationListItem>>> PublishVersion(long projectId, long id, PublishVersionInput input) =>
        Ok(await svc.PublishVersionAsync(projectId, id, input));

    [HttpPost("publications/{id:long}/withdraw")]
    public async Task<ActionResult<ApiResponse<PublicationListItem>>> Withdraw(long projectId, long id, PortalReasonInput input) =>
        Ok(await svc.WithdrawAsync(projectId, id, input));

    // ---- reports
    [HttpGet("milestones")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MilestoneDto>>>> Milestones(long projectId) => Ok(await svc.MilestonesAsync(projectId));

    [HttpGet("reports")] public async Task<ActionResult<ApiResponse<IReadOnlyList<ReportListItem>>>> Reports(long projectId) => Ok(await svc.ReportsAsync(projectId));
    [HttpGet("reports/{id:long}")] public async Task<ActionResult<ApiResponse<ReportDto>>> Report(long projectId, long id) => Ok(await svc.ReportAsync(projectId, id));
    [HttpPost("reports")] public async Task<ActionResult<ApiResponse<ReportDto>>> CreateReport(long projectId, ReportInput input) => Created(await svc.CreateReportAsync(projectId, input));
    [HttpPut("reports/{id:long}")] public async Task<ActionResult<ApiResponse<ReportDto>>> UpdateReport(long projectId, long id, ReportInput input) => Ok(await svc.UpdateReportAsync(projectId, id, input));
    [HttpPost("reports/{id:long}/publish")] public async Task<ActionResult<ApiResponse<ReportDto>>> PublishReport(long projectId, long id) => Ok(await svc.PublishReportAsync(projectId, id));

    [HttpPost("reports/{id:long}/withdraw")]
    public async Task<ActionResult<ApiResponse<ReportDto>>> WithdrawReport(long projectId, long id, PortalReasonInput input) => Ok(await svc.WithdrawReportAsync(projectId, id, input));

    // ---- threads
    [HttpGet("threads")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ThreadListItem>>>> Threads(long projectId, [FromQuery] string? status) => Ok(await svc.ThreadsAsync(projectId, status));

    [HttpGet("threads/{id:long}")] public async Task<ActionResult<ApiResponse<ThreadDto>>> Thread(long projectId, long id) => Ok(await svc.ThreadAsync(projectId, id));
    [HttpPost("threads")] public async Task<ActionResult<ApiResponse<ThreadDto>>> CreateThread(long projectId, ThreadInput input) => Created(await svc.CreateThreadAsync(projectId, input));

    [HttpPost("threads/{id:long}/messages")]
    public async Task<ActionResult<ApiResponse<ThreadDto>>> Reply(long projectId, long id, MessageInput input) => Ok(await svc.ReplyAsync(projectId, id, input));

    [HttpPost("threads/{id:long}/close")] public async Task<ActionResult<ApiResponse<ThreadDto>>> CloseThread(long projectId, long id) => Ok(await svc.CloseThreadAsync(projectId, id));

    // ---- approvals
    [HttpGet("approvals")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ApprovalListItem>>>> Approvals(long projectId, [FromQuery] string? status) => Ok(await svc.ApprovalsAsync(projectId, status));

    [HttpGet("approvals/{id:long}")] public async Task<ActionResult<ApiResponse<ApprovalDto>>> Approval(long projectId, long id) => Ok(await svc.ApprovalAsync(projectId, id));
    [HttpPost("approvals")] public async Task<ActionResult<ApiResponse<ApprovalDto>>> Submit(long projectId, ApprovalInput input) => Created(await svc.SubmitAsync(projectId, input));

    [HttpPost("approvals/{id:long}/resubmit")]
    public async Task<ActionResult<ApiResponse<ApprovalDto>>> Resubmit(long projectId, long id, ResubmitInput input) => Ok(await svc.ResubmitAsync(projectId, id, input));

    [HttpPost("approvals/{id:long}/cancel")]
    public async Task<ActionResult<ApiResponse<ApprovalDto>>> Cancel(long projectId, long id, PortalReasonInput input) => Ok(await svc.CancelAsync(projectId, id, input));

    [HttpGet("activity")]
    public async Task<ActionResult<ApiResponse<PagedResult<ActivityDto>>>> Activity(long projectId, [FromQuery] long? userId, [FromQuery] ListQuery q) =>
        Ok(await svc.ActivityAsync(projectId, userId, q));
}
