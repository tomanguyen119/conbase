using Conbase.Application.Abstractions;
using Conbase.Application.Auth;
using Conbase.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Conbase.Api.Controllers;

[Route("api/auth")]
public sealed class AuthController(AuthService auth, ICurrentUser me, Conbase.Application.Abstractions.IAuthorizationService authz) : ApiControllerBase
{
    [HttpPost("login"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<ActionResult<ApiResponse<TokenResponse>>> Login(LoginRequest req) =>
        Ok(await auth.LoginAsync(req, HttpContext.Connection.RemoteIpAddress?.ToString(), Request.Headers.UserAgent.ToString()));

    [HttpPost("refresh"), AllowAnonymous, EnableRateLimiting("refresh")]
    public async Task<ActionResult<ApiResponse<TokenResponse>>> Refresh(RefreshRequest req) =>
        Ok(await auth.RefreshAsync(req.RefreshToken, HttpContext.Connection.RemoteIpAddress?.ToString()));

    [HttpPost("logout"), AllowAnonymous]
    public async Task<ActionResult<ApiResponse<bool>>> Logout(RefreshRequest req)
    {
        await auth.LogoutAsync(req.RefreshToken);
        return Ok(true);
    }

    [HttpGet("me")]
    public async Task<ActionResult<ApiResponse<MeResponse>>> Me()
    {
        var info = await auth.MeAsync(me.UserId);
        var perms = (await authz.GetPermissionsAsync()).OrderBy(p => p).ToList();
        return Ok(info with { Permissions = perms });
    }

    [HttpPost("change-password")]
    public async Task<ActionResult<ApiResponse<bool>>> ChangePassword(ChangePasswordRequest req)
    {
        await auth.ChangePasswordAsync(me.UserId, req);
        return Ok(true);
    }
}
