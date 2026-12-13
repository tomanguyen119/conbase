using Conbase.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

/// <summary>All business endpoints require authentication; fine-grained permission + data scope are enforced in the application services.</summary>
[ApiController]
[Authorize]
[Produces("application/json")]
public abstract class ApiControllerBase : ControllerBase
{
    protected ActionResult<ApiResponse<T>> Ok<T>(T data) => base.Ok(ApiResponse<T>.Ok(data, HttpContext.TraceIdentifier));
    protected ActionResult<ApiResponse<T>> Created<T>(T data) => StatusCode(201, ApiResponse<T>.Ok(data, HttpContext.TraceIdentifier));
}
