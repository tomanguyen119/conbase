using Conbase.Application.Construction;
using Conbase.Application.Work;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

/// <summary>D6-04: company site policy – acceptance quantity cap by subcontract (NONE / WARN / BLOCK) and piece-rate crew labour costing (on / off).</summary>
[Route("api/site-policy")]
public sealed class SitePolicyController(SitePolicyService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<SitePolicyDto>>> Get() => Ok(await svc.GetAsync());
    [HttpPut] public async Task<ActionResult<ApiResponse<SitePolicyDto>>> Save(SitePolicyInput input) => Ok(await svc.SaveAsync(input));
}

/// <summary>D6-04 (V125): crews, members and shifts of the company.</summary>
[Route("api/crews")]
public sealed class CrewsController(CrewService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<IReadOnlyList<CrewListItem>>>> List([FromQuery] string? search, [FromQuery] bool includeInactive = false) =>
        Ok(await svc.ListAsync(search, includeInactive));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<CrewDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<CrewDetail>>> Create(CrewInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<CrewDetail>>> Update(long id, CrewInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/members")] public async Task<ActionResult<ApiResponse<CrewDetail>>> AddMember(long id, CrewMemberInput input) => Ok(await svc.AddMemberAsync(id, input));
    [HttpPut("{id:long}/members/{memberId:long}")]
    public async Task<ActionResult<ApiResponse<CrewDetail>>> UpdateMember(long id, long memberId, CrewMemberInput input) => Ok(await svc.UpdateMemberAsync(id, memberId, input));
    [HttpDelete("{id:long}/members/{memberId:long}")]
    public async Task<ActionResult<ApiResponse<CrewDetail>>> RemoveMember(long id, long memberId) => Ok(await svc.RemoveMemberAsync(id, memberId));

    [HttpGet("shifts")] public async Task<ActionResult<ApiResponse<IReadOnlyList<ShiftDto>>>> Shifts([FromQuery] bool includeInactive = false) => Ok(await svc.ShiftsAsync(includeInactive));
    [HttpPost("shifts")] public async Task<ActionResult<ApiResponse<ShiftDto>>> CreateShift(ShiftInput input) => Created(await svc.CreateShiftAsync(input));
    [HttpPut("shifts/{id:long}")] public async Task<ActionResult<ApiResponse<ShiftDto>>> UpdateShift(long id, ShiftInput input) => Ok(await svc.UpdateShiftAsync(id, input));
}

/// <summary>D6-04 (V125): site attendance of crews – approved through the CREW_ATTENDANCE workflow.</summary>
[Route("api")]
public sealed class CrewAttendanceController(CrewAttendanceService svc) : ApiControllerBase
{
    [HttpGet("projects/{projectId:long}/crew-attendance")]
    public async Task<ActionResult<ApiResponse<PagedResult<CrewAttendanceListItem>>>> List(long projectId, [FromQuery] CrewAttendanceQuery q) => Ok(await svc.ListAsync(projectId, q));
    [HttpPost("projects/{projectId:long}/crew-attendance")]
    public async Task<ActionResult<ApiResponse<CrewAttendanceDetail>>> Create(long projectId, CrewAttendanceInput input) => Created(await svc.CreateAsync(projectId, input));
    [HttpGet("projects/{projectId:long}/crew-attendance/manpower")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ManpowerInput>>>> Manpower(long projectId, [FromQuery] DateOnly date) => Ok(await svc.DailyManpowerAsync(projectId, date));
    [HttpGet("crew-attendance/{id:long}")] public async Task<ActionResult<ApiResponse<CrewAttendanceDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPut("crew-attendance/{id:long}")]
    public async Task<ActionResult<ApiResponse<CrewAttendanceDetail>>> Update(long id, CrewAttendanceInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("crew-attendance/{id:long}/submit")] public async Task<ActionResult<ApiResponse<CrewAttendanceDetail>>> Submit(long id) => Ok(await svc.SubmitAsync(id));
    [HttpPost("crew-attendance/{id:long}/cancel")] public async Task<ActionResult<ApiResponse<CrewAttendanceDetail>>> Cancel(long id) => Ok(await svc.CancelAsync(id));
}

/// <summary>D6-04 (V126): work orders – project tasks of type WORK_ORDER with a BOQ item, an assigned quantity and a subcontract or a crew.</summary>
[Route("api/work/work-orders")]
public sealed class WorkOrdersController(WorkOrderService svc) : ApiControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<WorkOrderItem>>>> List([FromQuery] long projectId, [FromQuery] long? contractId, [FromQuery] long? crewId,
        [FromQuery] bool openOnly = false, [FromQuery] int page = 1, [FromQuery] int pageSize = 50) =>
        Ok(await svc.ListAsync(projectId, contractId, crewId, openOnly, page, pageSize));
    [HttpGet("{taskId:long}")] public async Task<ActionResult<ApiResponse<WorkOrderItem>>> Get(long taskId) => Ok(await svc.GetAsync(taskId));
    [HttpPost] public async Task<ActionResult<ApiResponse<WorkOrderItem>>> Create(WorkOrderInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{taskId:long}/quantity")]
    public async Task<ActionResult<ApiResponse<WorkOrderItem>>> SetQuantity(long taskId, WorkOrderQuantityInput input) => Ok(await svc.SetQuantityAsync(taskId, input));
}
