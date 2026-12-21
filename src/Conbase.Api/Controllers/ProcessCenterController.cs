using Conbase.Application.Processes;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

/// <summary>
/// Business Process Center (docs/conbase-audit/03_BUSINESS_PROCESS_CENTER.md): value chain (level 1), module process with live counts (level 2), step detail
/// (level 3) and document chain (level 4). Read-only; tenant and company from the signed-in identity, permissions and data scope checked in the services.
/// </summary>
[Route("api/process-center")]
public sealed class ProcessCenterController(ProcessCenterService svc, DocumentTraceService trace) : ApiControllerBase
{
    [HttpGet("map")]
    public async Task<ActionResult<ApiResponse<ProcessMap>>> Map([FromQuery] long? projectId) => Ok(await svc.MapAsync(projectId));

    [HttpGet("modules/{key}")]
    public async Task<ActionResult<ApiResponse<ProcessModuleView>>> Module(string key, [FromQuery] long? projectId) => Ok(await svc.ModuleAsync(key, projectId));

    [HttpGet("steps/{key}")]
    public async Task<ActionResult<ApiResponse<ProcessStepDetail>>> Step(string key, [FromQuery] long? projectId) => Ok(await svc.StepAsync(key, projectId));

    [HttpGet("trace/{docType}/{id:long}")]
    public async Task<ActionResult<ApiResponse<DocumentTraceResult>>> Trace(string docType, long id) => Ok(await trace.TraceAsync(docType, id));
}
