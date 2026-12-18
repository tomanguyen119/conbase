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
/// Tenant working calendar (V092): holidays / days off (whole or half) and compensatory working days. Read with prj.task.view, maintained with
/// prj.task.config. Rules are enforced in <see cref="WorkCalendarService"/>.
/// </summary>
[Route("api/work/calendar-days")]
public sealed class WorkCalendarController(WorkCalendarService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<WorkCalendarYear>>> Year([FromQuery] int year) => Ok(await svc.YearAsync(year));
    [HttpGet("range")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<WorkCalendarDayInfo>>>> Range([FromQuery] DateOnly from, [FromQuery] DateOnly to) =>
        Ok(await svc.RangeAsync(from, to));
    [HttpPost] public async Task<ActionResult<ApiResponse<WorkCalendarDayDto>>> Create(WorkCalendarDayInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")]
    public async Task<ActionResult<ApiResponse<WorkCalendarDayDto>>> Update(long id, WorkCalendarDayInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpDelete("{id:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> Delete(long id, [FromQuery] string? rowVersion)
    {
        await svc.DeleteAsync(id, rowVersion);
        return Ok(true);
    }
    [HttpPost("copy")]
    public async Task<ActionResult<ApiResponse<WorkCalendarCopyResult>>> Copy(WorkCalendarCopyInput input) => Ok(await svc.CopyYearAsync(input));

    /// <summary>Checks (apply=false) or imports (apply=true) an Excel / CSV file. Nothing is written when a row has an error.</summary>
    [HttpPost("import")][RequestSizeLimit(2_000_000)]
    public async Task<ActionResult<ApiResponse<WorkCalendarImportResult>>> Import([FromForm] ImportForm form)
    {
        if (form.File is null || form.File.Length == 0) throw ValidationException.For("file", "Chọn tệp Excel hoặc CSV.");
        await using var stream = form.File.OpenReadStream();
        return Ok(await svc.ImportAsync(stream, form.File.FileName, form.Apply));
    }

    public sealed class ImportForm
    {
        public IFormFile? File { get; set; }
        public bool Apply { get; set; }
    }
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
