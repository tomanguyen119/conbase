using Conbase.Application.Work;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

/// <summary>
/// Work Management phase 5: AI drafts (task breakdown, status update, weekly project report, priority/date review). Generating never changes
/// business data; applying needs an explicit confirmation and runs through the normal task services with the caller's own permissions.
/// All rules are enforced in <see cref="WorkAiService"/>.
/// </summary>
[Route("api/work/ai")]
public sealed class WorkAiController(WorkAiService svc) : ApiControllerBase
{
    [HttpGet("status")] public async Task<ActionResult<ApiResponse<WorkAiStatus>>> Status() => Ok(await svc.StatusAsync());
    [HttpPut("settings")]
    public async Task<ActionResult<ApiResponse<WorkAiStatus>>> Settings(WorkAiSettingInput input) => Ok(await svc.SetSettingAsync(input));

    [HttpPost("tasks/{id:long}/breakdown")]
    public async Task<ActionResult<ApiResponse<WorkAiDraftDto>>> Breakdown(long id, CancellationToken ct) => Created(await svc.BreakdownAsync(id, ct));
    [HttpPost("tasks/{id:long}/status-update")]
    public async Task<ActionResult<ApiResponse<WorkAiDraftDto>>> StatusUpdate(long id, CancellationToken ct) => Created(await svc.StatusUpdateAsync(id, ct));
    [HttpPost("projects/{projectId:long}/weekly-report")]
    public async Task<ActionResult<ApiResponse<WorkAiDraftDto>>> WeeklyReport(long projectId, CancellationToken ct) =>
        Created(await svc.WeeklyReportAsync(projectId, ct));
    [HttpPost("projects/{projectId:long}/schedule-review")]
    public async Task<ActionResult<ApiResponse<WorkAiDraftDto>>> ScheduleReview(long projectId, CancellationToken ct) =>
        Created(await svc.ScheduleReviewAsync(projectId, ct));

    [HttpGet("drafts")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<WorkAiDraftListItem>>>> Drafts([FromQuery] WorkAiDraftQuery q) => Ok(await svc.DraftsAsync(q));
    [HttpGet("drafts/{id:long}")] public async Task<ActionResult<ApiResponse<WorkAiDraftDto>>> Draft(long id) => Ok(await svc.DraftAsync(id));
    [HttpPost("drafts/{id:long}/apply")]
    public async Task<ActionResult<ApiResponse<WorkAiDraftDto>>> Apply(long id, WorkAiApplyInput input) => Ok(await svc.ApplyAsync(id, input));
    [HttpPost("drafts/{id:long}/discard")]
    public async Task<ActionResult<ApiResponse<WorkAiDraftDto>>> Discard(long id, WorkAiDiscardInput input) => Ok(await svc.DiscardAsync(id, input));
}
