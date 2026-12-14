using Conbase.Application.Integrations;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

/// <summary>
/// HrOnline connector: HrOnline stays the single source of HR data. Conbase mirrors departments/employees,
/// locks leavers and pulls labour cost into project budgets. The API key is write-only.
/// </summary>
[Route("api/integrations/hronline")]
public sealed class HrOnlineController(HrOnlineService svc) : ApiControllerBase
{
    [HttpGet("config")] public async Task<ActionResult<ApiResponse<HrOnlineConfigDto>>> Config() => Ok(await svc.ConfigAsync());
    [HttpPut("config")] public async Task<ActionResult<ApiResponse<HrOnlineConfigDto>>> SaveConfig(HrOnlineConfigInput input) => Ok(await svc.SaveConfigAsync(input));
    [HttpPost("test")] public async Task<ActionResult<ApiResponse<HrOnlineTestResult>>> Test() => Ok(await svc.TestAsync());
    [HttpPost("sync")] public async Task<ActionResult<ApiResponse<SyncRunDto>>> Sync() => Ok(await svc.SyncDirectoryAsync());
    [HttpPost("labor-pull")] public async Task<ActionResult<ApiResponse<SyncRunDto>>> PullLabor(LaborPullInput input) => Ok(await svc.PullLaborAsync(input));
    [HttpGet("runs")] public async Task<ActionResult<ApiResponse<PagedResult<SyncRunDto>>>> Runs([FromQuery] ListQuery q) => Ok(await svc.RunsAsync(q));
    [HttpGet("employees")] public async Task<ActionResult<ApiResponse<PagedResult<HrEmployeeDto>>>> Employees([FromQuery] HrEmployeeQuery q) => Ok(await svc.EmployeesAsync(q));
    [HttpPost("employees/{id:long}/link")] public async Task<ActionResult<ApiResponse<HrEmployeeDto>>> Link(long id, LinkUserInput input) => Ok(await svc.LinkAsync(id, input));
}
