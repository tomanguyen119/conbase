using Conbase.Application.Abstractions;
using Conbase.Application.Auth;
using Conbase.Application.Identity;
using Conbase.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Conbase.Api.Controllers;

/// <summary>
/// Cookies set by the sign-in endpoints. Both are HttpOnly (unreadable by scripts), SameSite=Strict and scoped to /api/auth.
///  - cb_dev: random device key (stored hashed server-side) – recognises a browser for "trusted device" / new-device alerts; never proof of identity.
///  - cb_rt: refresh token, only for the web app (header X-Conbase-Client: web), so it is never kept in localStorage. Other clients get it in the body.
/// </summary>
public static class AuthCookies
{
    public const string Device = "cb_dev", Refresh = "cb_rt", ClientHeader = "X-Conbase-Client";

    public static bool IsWeb(HttpRequest r) => string.Equals(r.Headers[ClientHeader], "web", StringComparison.OrdinalIgnoreCase);

    public static ClientInfo Client(HttpContext ctx) => new(
        ctx.Connection.RemoteIpAddress?.ToString(),
        ctx.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null,
        ctx.Request.Cookies[Device]);

    private static CookieOptions Options(HttpRequest r, DateTimeOffset expires) => new()
    {
        HttpOnly = true, Secure = r.IsHttps, SameSite = SameSiteMode.Strict, Path = "/api/auth", Expires = expires, IsEssential = true,
    };

    /// <summary>Writes the cookies and, for the web app, removes the refresh token from the response body.</summary>
    public static LoginResponse Apply(HttpContext ctx, LoginResponse body, string? deviceKey)
    {
        if (deviceKey is not null) ctx.Response.Cookies.Append(Device, deviceKey, Options(ctx.Request, DateTimeOffset.UtcNow.AddDays(400)));
        if (body.RefreshToken is null || !IsWeb(ctx.Request)) return body;
        ctx.Response.Cookies.Append(Refresh, body.RefreshToken, Options(ctx.Request, body.RefreshTokenExpiresAt ?? DateTimeOffset.UtcNow.AddDays(1).UtcDateTime));
        return body with { RefreshToken = null };
    }

    public static TokenResponse Apply(HttpContext ctx, TokenResponse body)
    {
        if (!IsWeb(ctx.Request)) return body;
        ctx.Response.Cookies.Append(Refresh, body.RefreshToken, Options(ctx.Request, body.RefreshTokenExpiresAt));
        return body with { RefreshToken = "" };
    }

    /// <summary>Body first (API/mobile clients); the cookie only with the web header, which a cross-site form cannot send.</summary>
    public static string? RefreshToken(HttpRequest r, string? body) =>
        !string.IsNullOrWhiteSpace(body) ? body : IsWeb(r) ? r.Cookies[Refresh] : null;

    public static void ClearRefresh(HttpContext ctx) =>
        ctx.Response.Cookies.Delete(Refresh, new CookieOptions { Path = "/api/auth", Secure = ctx.Request.IsHttps, SameSite = SameSiteMode.Strict, HttpOnly = true });
}

public sealed record OptionalRefreshRequest(string? RefreshToken);

[Route("api/auth")]
public sealed class AuthController(
    AuthService auth, MfaService mfa, PasskeyService passkeys, QrLoginService qr, PasswordResetService reset, ICurrentUser me, TenantSiteResolver sites,
    Conbase.Application.Abstractions.IAuthorizationService authz) : ApiControllerBase
{
    private ClientInfo Client => AuthCookies.Client(HttpContext);

    /// <summary>V083: the enterprise of this link (from the request's host); an enterprise code sent by the client may only confirm it.</summary>
    private Task<string?> TenantCodeAsync(string? requested) => sites.TenantCodeAsync(Request.Host.Host, requested);

    /// <summary>Which enterprise this sign-in link belongs to (name only), for the sign-in screens. Anonymous; every sign-in page load asks, so it shares the page-load cap ("refresh"), not the sign-in one.</summary>
    [HttpGet("site"), AllowAnonymous, EnableRateLimiting("refresh")]
    public async Task<ActionResult<ApiResponse<TenantSiteDto>>> Site() => Ok(await sites.DescribeAsync(Request.Host.Host));

    [HttpPost("login"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<ActionResult<ApiResponse<LoginResponse>>> Login(LoginRequest req)
    {
        var r = await auth.LoginAsync(req with { TenantCode = await TenantCodeAsync(req.TenantCode) }, Client);
        return Ok(AuthCookies.Apply(HttpContext, r.Response, r.DeviceKey));
    }

    [HttpPost("refresh"), AllowAnonymous, EnableRateLimiting("refresh")]
    public async Task<ActionResult<ApiResponse<TokenResponse>>> Refresh(OptionalRefreshRequest? req)
    {
        var token = AuthCookies.RefreshToken(Request, req?.RefreshToken) ?? throw new UnauthorizedException();
        try
        {
            return Ok(AuthCookies.Apply(HttpContext, await auth.RefreshAsync(token, Client)));
        }
        catch (UnauthorizedException)
        {
            if (AuthCookies.IsWeb(Request)) AuthCookies.ClearRefresh(HttpContext);
            throw;
        }
    }

    [HttpPost("logout"), AllowAnonymous]
    public async Task<ActionResult<ApiResponse<bool>>> Logout(OptionalRefreshRequest? req)
    {
        await auth.LogoutAsync(AuthCookies.RefreshToken(Request, req?.RefreshToken), me.IsAuthenticated ? me.SessionId : null,
            me.IsAuthenticated ? me.UserId : null);
        AuthCookies.ClearRefresh(HttpContext);
        return Ok(true);
    }

    [HttpGet("me")]
    public async Task<ActionResult<ApiResponse<MeResponse>>> Me()
    {
        var info = await auth.MeAsync(me.UserId, me.SessionId);
        var perms = (await authz.GetPermissionsAsync()).OrderBy(p => p).ToList();
        return Ok(info with { Permissions = perms });
    }

    [HttpPost("change-password")]
    public async Task<ActionResult<ApiResponse<bool>>> ChangePassword(ChangePasswordRequest req)
    {
        await auth.ChangePasswordAsync(me.UserId, req, Client);
        AuthCookies.ClearRefresh(HttpContext);
        return Ok(true);
    }

    // ---------------------------------------------------------------- second factor at sign-in

    [HttpPost("mfa/verify"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<ActionResult<ApiResponse<LoginResponse>>> VerifyMfa(MfaVerifyRequest req)
    {
        var r = await mfa.VerifyLoginAsync(req, Client);
        return Ok(AuthCookies.Apply(HttpContext, r.Response, r.DeviceKey));
    }

    [HttpPost("mfa/email"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<ActionResult<ApiResponse<bool>>> SendMfaEmail(MfaTokenRequest req)
    {
        await mfa.SendLoginEmailAsync(req, Client);
        return Ok(true);
    }

    [HttpPost("mfa/passkey-options"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<ActionResult<ApiResponse<WebAuthnOptionsResponse>>> MfaPasskeyOptions(MfaTokenRequest req) =>
        Ok(await mfa.LoginPasskeyOptionsAsync(req));

    // ---------------------------------------------------------------- passwordless passkey

    [HttpPost("passkey/options"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<ActionResult<ApiResponse<WebAuthnOptionsResponse>>> PasskeyOptions(PasskeyLoginOptionsRequest? req) =>
        Ok(await passkeys.LoginOptionsAsync(new PasskeyLoginOptionsRequest(await TenantCodeAsync(req?.TenantCode)), Client));

    [HttpPost("passkey/login"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<ActionResult<ApiResponse<LoginResponse>>> PasskeyLogin(PasskeyLoginRequest req)
    {
        var r = await passkeys.LoginAsync(req with { TenantCode = await TenantCodeAsync(req.TenantCode) }, Client);
        return Ok(AuthCookies.Apply(HttpContext, r.Response, r.DeviceKey));
    }

    // ---------------------------------------------------------------- QR sign-in (desktop side)

    [HttpPost("qr/start"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<ActionResult<ApiResponse<QrStartResponse>>> QrStart(QrStartRequest? req) =>
        Ok(await qr.StartAsync(new QrStartRequest(await TenantCodeAsync(req?.TenantCode)), Client));

    [HttpPost("qr/poll"), AllowAnonymous, EnableRateLimiting("qrpoll")]
    public async Task<ActionResult<ApiResponse<QrPollResponse>>> QrPoll(QrPollRequest req)
    {
        var (r, deviceKey) = await qr.PollAsync(req, Client);
        return Ok(r.Login is null ? r : r with { Login = AuthCookies.Apply(HttpContext, r.Login, deviceKey) });
    }

    [HttpPost("qr/cancel"), AllowAnonymous, EnableRateLimiting("qrpoll")]
    public async Task<ActionResult<ApiResponse<string>>> QrCancel(QrPollRequest req) => Ok(await qr.CancelAsync(req));

    // ---------------------------------------------------------------- password reset

    [HttpPost("password/forgot"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<ActionResult<ApiResponse<bool>>> Forgot(ForgotPasswordRequest req)
    {
        await reset.ForgotAsync(req with { TenantCode = await TenantCodeAsync(req.TenantCode) }, Client);
        return Ok(true); // same answer whether or not the account exists
    }

    [HttpPost("password/reset"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<ActionResult<ApiResponse<bool>>> Reset(ResetPasswordRequest req)
    {
        await reset.ResetAsync(req, Client);
        return Ok(true);
    }
}
