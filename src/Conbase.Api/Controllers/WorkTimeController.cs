using Conbase.Application.Work;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

/// <summary>
/// Work Management phase 3 (V086): calendar and workload (read only; rescheduling from the calendar uses /api/work/gantt/preview + /apply) and the
/// tenant's standard working time used as capacity. Rules are enforced in <see cref="WorkPlanService"/>.
/// </summary>
[Route("api/work")]
public sealed class WorkPlanController(WorkPlanService svc) : ApiControllerBase
{
    [HttpGet("calendar")] public async Task<ActionResult<ApiResponse<CalendarView>>> Calendar([FromQuery] CalendarQuery q) => Ok(await svc.CalendarAsync(q));
    [HttpGet("workload")] public async Task<ActionResult<ApiResponse<WorkloadView>>> Workload([FromQuery] WorkloadQuery q) => Ok(await svc.WorkloadAsync(q));
    [HttpGet("capacity")] public async Task<ActionResult<ApiResponse<CapacitySettingsDto>>> Capacity() => Ok(await svc.CapacityAsync());
    [HttpPut("capacity")]
    public async Task<ActionResult<ApiResponse<CapacitySettingsDto>>> SaveCapacity(CapacitySettingsInput input) => Ok(await svc.SaveCapacityAsync(input));
}

/// <summary>
/// Timesheet – "Bảng giờ công" (V086): hours typed by each person per task and day, weekly sheets approved through the workflow engine (approval and
/// withdrawal use the existing /api/workflow endpoints). Rules are enforced in <see cref="TimesheetService"/>.
/// </summary>
[Route("api/work/time")]
public sealed class TimesheetController(TimesheetService svc) : ApiControllerBase
{
    [HttpGet("week")] public async Task<ActionResult<ApiResponse<TimesheetView>>> MyWeek([FromQuery] DateOnly? week) => Ok(await svc.MyWeekAsync(week));
    [HttpGet("tasks")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<LoggableTask>>>> Tasks([FromQuery] string? search) => Ok(await svc.LoggableTasksAsync(search));
    [HttpGet("sheets")] public async Task<ActionResult<ApiResponse<PagedResult<TimesheetListItem>>>> Sheets([FromQuery] TimesheetQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("sheets/{id:long}")] public async Task<ActionResult<ApiResponse<TimesheetView>>> Sheet(long id) => Ok(await svc.GetAsync(id));
    [HttpPost("sheets/{id:long}/submit")]
    public async Task<ActionResult<ApiResponse<TimesheetView>>> Submit(long id, TimesheetSubmitInput input) => Ok(await svc.SubmitAsync(id, input));
    [HttpPost("sheets/{id:long}/reopen")]
    public async Task<ActionResult<ApiResponse<TimesheetView>>> Reopen(long id, TimesheetReopenInput input) => Ok(await svc.ReopenAsync(id, input));

    [HttpGet("entries")] public async Task<ActionResult<ApiResponse<TimeEntryList>>> Entries([FromQuery] TimeEntryQuery q) => Ok(await svc.EntriesAsync(q));
    [HttpPost("entries")] public async Task<ActionResult<ApiResponse<TimesheetView>>> AddEntry(TimeEntryInput input) => Created(await svc.AddEntryAsync(input));
    [HttpPut("entries/{id:long}")]
    public async Task<ActionResult<ApiResponse<TimesheetView>>> UpdateEntry(long id, TimeEntryUpdateInput input) => Ok(await svc.UpdateEntryAsync(id, input));
    [HttpDelete("entries/{id:long}")]
    public async Task<ActionResult<ApiResponse<TimesheetView>>> DeleteEntry(long id, [FromQuery] string? rowVersion) => Ok(await svc.DeleteEntryAsync(id, rowVersion));
}
