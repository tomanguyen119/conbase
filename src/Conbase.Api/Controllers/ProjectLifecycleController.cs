using Conbase.Application.Construction;
using Conbase.Application.Projects;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

/// <summary>
/// D6-03 project lifecycle (design 06 §2): change requests, baseline approval and schedule variance, weekly plan, close checks, closeout checklists,
/// handovers and the company settings of these. Each service checks the permission, the company and the project scope.
/// </summary>
public sealed class ProjectLifecycleController(
    ProjectLifecycleSettingsService settings, ProjectCloseChecks closeChecks, ChangeRequestService changes, BaselineApprovalService baselines,
    WeeklyPlanService weekly, CloseoutService closeout, HandoverService handovers) : ApiControllerBase
{
    // ---- company settings
    [HttpGet("api/project-lifecycle/settings")]
    public async Task<ActionResult<ApiResponse<ProjectLifecycleSettingsDto>>> Settings() => Ok(await settings.GetAsync());
    [HttpPut("api/project-lifecycle/settings")]
    public async Task<ActionResult<ApiResponse<ProjectLifecycleSettingsDto>>> SaveSettings(ProjectLifecycleSettingsInput input) => Ok(await settings.SaveAsync(input));

    // ---- closeout templates of the company
    [HttpGet("api/project-lifecycle/closeout-templates")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CloseoutChecklistDto>>>> Templates() => Ok(await closeout.TemplatesAsync());
    [HttpPost("api/project-lifecycle/closeout-templates")]
    public async Task<ActionResult<ApiResponse<CloseoutChecklistDto>>> CreateTemplate(CloseoutTemplateInput input) => Created(await closeout.CreateTemplateAsync(input));
    [HttpPut("api/project-lifecycle/closeout-templates/{id:long}")]
    public async Task<ActionResult<ApiResponse<CloseoutChecklistDto>>> UpdateTemplate(long id, CloseoutTemplateInput input, [FromQuery] string? rowVersion) =>
        Ok(await closeout.UpdateTemplateAsync(id, input, rowVersion));
    [HttpDelete("api/project-lifecycle/closeout-templates/{id:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> DeleteTemplate(long id) { await closeout.DeleteTemplateAsync(id); return Ok(true); }

    // ---- close check
    [HttpGet("api/projects/{projectId:long}/close-check")]
    public async Task<ActionResult<ApiResponse<ProjectCloseCheck>>> CloseCheck(long projectId) => Ok(await closeChecks.CheckAsync(projectId));

    // ---- change requests
    [HttpGet("api/projects/{projectId:long}/change-requests")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ChangeRequestDto>>>> ChangeRequests(long projectId) => Ok(await changes.ListAsync(projectId));
    [HttpGet("api/projects/{projectId:long}/change-requests/{id:long}")]
    public async Task<ActionResult<ApiResponse<ChangeRequestDto>>> ChangeRequest(long projectId, long id) => Ok(await changes.GetAsync(projectId, id));
    [HttpPost("api/projects/{projectId:long}/change-requests")]
    public async Task<ActionResult<ApiResponse<ChangeRequestDto>>> CreateChangeRequest(long projectId, ChangeRequestInput input) =>
        Created(await changes.CreateAsync(projectId, input));
    [HttpPut("api/projects/{projectId:long}/change-requests/{id:long}")]
    public async Task<ActionResult<ApiResponse<ChangeRequestDto>>> UpdateChangeRequest(long projectId, long id, ChangeRequestInput input) =>
        Ok(await changes.UpdateAsync(projectId, id, input));
    [HttpPost("api/projects/{projectId:long}/change-requests/{id:long}/submit")]
    public async Task<ActionResult<ApiResponse<ChangeRequestDto>>> SubmitChangeRequest(long projectId, long id, RowVersionInput input) =>
        Ok(await changes.SubmitAsync(projectId, id, input));
    [HttpPost("api/projects/{projectId:long}/change-requests/{id:long}/cancel")]
    public async Task<ActionResult<ApiResponse<ChangeRequestDto>>> CancelChangeRequest(long projectId, long id, RowVersionInput input) =>
        Ok(await changes.CancelAsync(projectId, id, input));

    // ---- baseline approval, schedule variance, weekly plan
    [HttpPost("api/projects/{projectId:long}/wbs/baselines/{id:long}/submit")]
    public async Task<ActionResult<ApiResponse<WbsBaselineDto>>> SubmitBaseline(long projectId, long id) => Ok(await baselines.SubmitAsync(projectId, id));
    [HttpGet("api/projects/{projectId:long}/wbs/baselines/current")]
    public async Task<ActionResult<ApiResponse<WbsBaselineDto?>>> CurrentBaseline(long projectId) => Ok(await baselines.CurrentAsync(projectId));
    [HttpGet("api/projects/{projectId:long}/schedule-variance")]
    public async Task<ActionResult<ApiResponse<ScheduleVariance>>> ScheduleVariance(long projectId) => Ok(await baselines.VarianceAsync(projectId));
    [HttpGet("api/projects/{projectId:long}/weekly-plan")]
    public async Task<ActionResult<ApiResponse<WeeklyPlan>>> WeeklyPlan(long projectId, [FromQuery] DateOnly? weekOf) => Ok(await weekly.GetAsync(projectId, weekOf));

    // ---- closeout checklists of the project
    [HttpGet("api/projects/{projectId:long}/closeout-checklists")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CloseoutChecklistDto>>>> Checklists(long projectId) => Ok(await closeout.ProjectChecklistsAsync(projectId));
    [HttpPost("api/projects/{projectId:long}/closeout-checklists")]
    public async Task<ActionResult<ApiResponse<CloseoutChecklistDto>>> CreateChecklist(long projectId, CloseoutChecklistInput input) =>
        Created(await closeout.CreateProjectChecklistAsync(projectId, input));
    [HttpPost("api/projects/{projectId:long}/closeout-checklists/{checklistId:long}/items")]
    public async Task<ActionResult<ApiResponse<CloseoutChecklistDto>>> AddItem(long projectId, long checklistId, CloseoutItemInput input) =>
        Created(await closeout.AddItemAsync(projectId, checklistId, input));
    [HttpPut("api/projects/{projectId:long}/closeout-checklists/{checklistId:long}/items/{itemId:long}")]
    public async Task<ActionResult<ApiResponse<CloseoutChecklistDto>>> UpdateItem(long projectId, long checklistId, long itemId, CloseoutItemInput input) =>
        Ok(await closeout.UpdateItemAsync(projectId, checklistId, itemId, input));
    [HttpDelete("api/projects/{projectId:long}/closeout-checklists/{checklistId:long}/items/{itemId:long}")]
    public async Task<ActionResult<ApiResponse<CloseoutChecklistDto>>> DeleteItem(long projectId, long checklistId, long itemId, [FromQuery] string? rowVersion) =>
        Ok(await closeout.DeleteItemAsync(projectId, checklistId, itemId, rowVersion));
    [HttpPost("api/projects/{projectId:long}/closeout-checklists/{checklistId:long}/items/{itemId:long}/status")]
    public async Task<ActionResult<ApiResponse<CloseoutChecklistDto>>> ItemStatus(long projectId, long checklistId, long itemId, CloseoutItemStatusInput input) =>
        Ok(await closeout.SetItemStatusAsync(projectId, checklistId, itemId, input));

    // ---- handovers
    [HttpGet("api/projects/{projectId:long}/handovers")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<HandoverDto>>>> Handovers(long projectId) => Ok(await handovers.ListAsync(projectId));
    [HttpGet("api/projects/{projectId:long}/handovers/{id:long}")]
    public async Task<ActionResult<ApiResponse<HandoverDetail>>> Handover(long projectId, long id) => Ok(await handovers.GetAsync(projectId, id));
    [HttpPost("api/projects/{projectId:long}/handovers")]
    public async Task<ActionResult<ApiResponse<HandoverDetail>>> CreateHandover(long projectId, HandoverInput input) => Created(await handovers.CreateAsync(projectId, input));
    [HttpPut("api/projects/{projectId:long}/handovers/{id:long}")]
    public async Task<ActionResult<ApiResponse<HandoverDetail>>> UpdateHandover(long projectId, long id, HandoverInput input) =>
        Ok(await handovers.UpdateAsync(projectId, id, input));
    [HttpPost("api/projects/{projectId:long}/handovers/{id:long}/confirm")]
    public async Task<ActionResult<ApiResponse<HandoverDetail>>> ConfirmHandover(long projectId, long id, RowVersionInput input) =>
        Ok(await handovers.ConfirmAsync(projectId, id, input));
    [HttpPost("api/projects/{projectId:long}/handovers/{id:long}/cancel")]
    public async Task<ActionResult<ApiResponse<HandoverDetail>>> CancelHandover(long projectId, long id, RowVersionInput input) =>
        Ok(await handovers.CancelAsync(projectId, id, input));
}
