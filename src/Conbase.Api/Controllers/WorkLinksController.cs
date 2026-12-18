using Conbase.Application.Work;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

/// <summary>
/// Work Management phase 6 (V089): tasks linked to construction records, "Tạo công việc" from a record (idempotent by clientRequestId) and
/// progress proposals for a WBS item (a draft report of the existing progress flow – never a verified one). Every rule is in <see cref="WorkLinkService"/>.
/// </summary>
[Route("api/work")]
public sealed class WorkLinksController(WorkLinkService svc) : ApiControllerBase
{
    [HttpGet("link-types")] public async Task<ActionResult<ApiResponse<IReadOnlyList<LinkTypeDto>>>> Types() => Ok(await svc.TypesAsync());

    [HttpGet("tasks/{id:long}/links")] public async Task<ActionResult<ApiResponse<TaskLinksView>>> Links(long id) => Ok(await svc.LinksAsync(id));
    [HttpGet("tasks/{id:long}/link-candidates")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<LinkCandidateDto>>>> Candidates(long id, [FromQuery] string entityName, [FromQuery] string? search) =>
        Ok(await svc.CandidatesAsync(id, entityName, search));
    [HttpPost("tasks/{id:long}/links")]
    public async Task<ActionResult<ApiResponse<TaskLinksView>>> AddLink(long id, TaskLinkInput input) => Ok(await svc.AddLinkAsync(id, input));
    [HttpDelete("tasks/{id:long}/links/{linkId:long}")]
    public async Task<ActionResult<ApiResponse<TaskLinksView>>> RemoveLink(long id, long linkId) => Ok(await svc.RemoveLinkAsync(id, linkId));

    [HttpGet("records/{entityName}/{entityId:long}/tasks")]
    public async Task<ActionResult<ApiResponse<RecordTasksView>>> RecordTasks(string entityName, long entityId) => Ok(await svc.RecordTasksAsync(entityName, entityId));
    [HttpPost("records/{entityName}/{entityId:long}/tasks")]
    public async Task<ActionResult<ApiResponse<TaskDetail>>> CreateFromRecord(string entityName, long entityId, FollowUpTaskInput input) =>
        Ok(await svc.CreateFromRecordAsync(entityName, entityId, input));

    [HttpGet("wbs-proposals")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<WbsProposalDto>>>> Proposals([FromQuery] long projectId) => Ok(await svc.ProposalsAsync(projectId));
    [HttpPost("wbs-proposals")]
    public async Task<ActionResult<ApiResponse<ProgressProposalResult>>> Propose(ProgressProposalInput input) => Created(await svc.ProposeAsync(input));
}
