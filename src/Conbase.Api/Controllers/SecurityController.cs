using Conbase.Application.Abstractions;
using Conbase.Application.Identity;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

public sealed record EmailOtpConfirmRequest(string RequestId, string Code);
public sealed record EmailOtpStartResponse(string RequestId);
public sealed record StepUpResponse(DateTime Until);

/// <summary>Security Center (own account) and tenant security administration. Every action is checked server-side in the services:
/// own-account endpoints act only on the signed-in user, admin endpoints require sec.* permissions and stay inside the caller's tenant.</summary>
[Route("api/security")]
public sealed class SecurityController(
    SecurityCenterService center, MfaService mfa, PasskeyManagementService passkeys, QrLoginService qr) : ApiControllerBase
{
    private ClientInfo Client => AuthCookies.Client(HttpContext);

    [HttpPost("step-up")]
    public async Task<ActionResult<ApiResponse<StepUpResponse>>> StepUp(StepUpRequest req) => Ok(new StepUpResponse(await mfa.StepUpAsync(req, Client)));

    // ---------------------------------------------------------------- own account
    [HttpGet("me/overview")]
    public async Task<ActionResult<ApiResponse<SecurityOverview>>> Overview() => Ok(await center.OverviewAsync());

    [HttpGet("me/sessions")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<SessionView>>>> Sessions() => Ok(await center.SessionsAsync());

    [HttpDelete("me/sessions/{sessionId:guid}")]
    public async Task<ActionResult<ApiResponse<bool>>> RevokeSession(Guid sessionId)
    {
        await center.RevokeSessionAsync(sessionId);
        return Ok(true);
    }

    [HttpPost("me/sessions/revoke-others")]
    public async Task<ActionResult<ApiResponse<int>>> RevokeOthers() => Ok(await center.RevokeOtherSessionsAsync());

    [HttpGet("me/devices")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<DeviceView>>>> Devices() => Ok(await center.DevicesAsync());

    [HttpDelete("me/devices/{id:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> RevokeDevice(long id)
    {
        await center.RevokeDeviceAsync(id);
        return Ok(true);
    }

    [HttpPost("me/devices/{id:long}/untrust")]
    public async Task<ActionResult<ApiResponse<bool>>> UntrustDevice(long id)
    {
        await center.UntrustDeviceAsync(id);
        return Ok(true);
    }

    [HttpGet("me/login-history")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<LoginHistoryItem>>>> LoginHistory() => Ok(await center.LoginHistoryAsync());

    [HttpGet("me/events")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<SecurityEventView>>>> Events() => Ok(await center.EventsAsync());

    [HttpGet("me/alerts")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<AlertView>>>> Alerts() => Ok(await center.AlertsAsync());

    [HttpPost("me/totp/setup")]
    public async Task<ActionResult<ApiResponse<TotpSetupResponse>>> TotpSetup() => Ok(await mfa.StartTotpAsync());

    [HttpPost("me/totp/confirm")]
    public async Task<ActionResult<ApiResponse<EnrollResult>>> TotpConfirm(CodeRequest req) => Ok(await mfa.ConfirmTotpAsync(req));

    [HttpDelete("me/totp")]
    public async Task<ActionResult<ApiResponse<bool>>> TotpDisable()
    {
        await mfa.DisableTotpAsync();
        return Ok(true);
    }

    [HttpPost("me/email-otp/start")]
    public async Task<ActionResult<ApiResponse<EmailOtpStartResponse>>> EmailOtpStart() => Ok(new EmailOtpStartResponse(await mfa.StartEmailOtpAsync(Client)));

    [HttpPost("me/email-otp/confirm")]
    public async Task<ActionResult<ApiResponse<EnrollResult>>> EmailOtpConfirm(EmailOtpConfirmRequest req) =>
        Ok(await mfa.ConfirmEmailOtpAsync(req.RequestId, new CodeRequest(req.Code)));

    [HttpDelete("me/email-otp")]
    public async Task<ActionResult<ApiResponse<bool>>> EmailOtpDisable()
    {
        await mfa.DisableEmailOtpAsync();
        return Ok(true);
    }

    [HttpPost("me/recovery-codes")]
    public async Task<ActionResult<ApiResponse<RecoveryCodesResponse>>> RegenerateRecoveryCodes() => Ok(await mfa.RegenerateRecoveryCodesAsync());

    [HttpGet("me/passkeys")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PasskeyView>>>> Passkeys() => Ok(await passkeys.ListAsync());

    [HttpPost("me/passkeys/options")]
    public async Task<ActionResult<ApiResponse<WebAuthnOptionsResponse>>> PasskeyOptions() => Ok(await passkeys.RegisterOptionsAsync());

    [HttpPost("me/passkeys")]
    public async Task<ActionResult<ApiResponse<EnrollResult>>> RegisterPasskey(PasskeyAttestation req) => Ok(await passkeys.RegisterAsync(req));

    [HttpDelete("me/passkeys/{id:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> DeletePasskey(long id)
    {
        await passkeys.DeleteAsync(id);
        return Ok(true);
    }

    // ---------------------------------------------------------------- QR sign-in (phone side)
    [HttpPost("qr/scan")]
    public async Task<ActionResult<ApiResponse<QrScanResponse>>> QrScan(QrCodeRequest req) => Ok(await qr.ScanAsync(req));

    [HttpPost("qr/approve")]
    public async Task<ActionResult<ApiResponse<bool>>> QrApprove(QrApproveRequest req)
    {
        await qr.ApproveAsync(req);
        return Ok(true);
    }

    [HttpPost("qr/reject")]
    public async Task<ActionResult<ApiResponse<bool>>> QrReject(QrCodeRequest req)
    {
        await qr.RejectAsync(req);
        return Ok(true);
    }

    // ---------------------------------------------------------------- tenant administration
    [HttpGet("policy")]
    public async Task<ActionResult<ApiResponse<TenantSecurityPolicy>>> GetPolicy() => Ok(await center.GetPolicyAsync());

    [HttpPut("policy")]
    public async Task<ActionResult<ApiResponse<TenantSecurityPolicy>>> SavePolicy(TenantSecurityPolicy policy) => Ok(await center.SavePolicyAsync(policy));

    [HttpGet("users")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<UserMfaStatus>>>> Users([FromQuery] string? search) => Ok(await center.UsersMfaAsync(search));

    [HttpPost("users/{userId:long}/reset-mfa")]
    public async Task<ActionResult<ApiResponse<bool>>> ResetMfa(long userId)
    {
        await center.AdminResetMfaAsync(userId);
        return Ok(true);
    }

    [HttpPost("users/{userId:long}/revoke-sessions")]
    public async Task<ActionResult<ApiResponse<int>>> RevokeUserSessions(long userId) => Ok(await center.AdminRevokeSessionsAsync(userId));
}

/// <summary>Tenant security monitoring and incident response. Reading needs sec.monitor.view (or sec.incident.manage); every change needs
/// sec.incident.manage – checked in <see cref="SecurityMonitorService"/>. The tenant always comes from the signed-in identity.</summary>
[Route("api/security/monitor")]
public sealed class SecurityMonitorController(SecurityMonitorService svc) : ApiControllerBase
{
    [HttpGet("summary")]
    public async Task<ActionResult<ApiResponse<MonitorSummary>>> Summary([FromQuery] int days = 7) => Ok(await svc.SummaryAsync(days));

    [HttpGet("events")]
    public async Task<ActionResult<ApiResponse<PagedResult<TenantEventView>>>> Events([FromQuery] SecurityEventQuery q) => Ok(await svc.EventsAsync(q));

    [HttpGet("alerts")]
    public async Task<ActionResult<ApiResponse<PagedResult<TenantAlertView>>>> Alerts([FromQuery] SecurityAlertQuery q) => Ok(await svc.AlertsAsync(q));

    [HttpPost("alerts/{id:long}/acknowledge")]
    public async Task<ActionResult<ApiResponse<bool>>> Acknowledge(long id, AlertActionInput input) { await svc.AcknowledgeAlertAsync(id, input); return Ok(true); }

    [HttpPost("alerts/{id:long}/resolve")]
    public async Task<ActionResult<ApiResponse<bool>>> Resolve(long id, AlertActionInput input) { await svc.ResolveAlertAsync(id, input); return Ok(true); }

    [HttpGet("responders")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ResponderOption>>>> Responders() => Ok(await svc.RespondersAsync());

    [HttpGet("incidents")]
    public async Task<ActionResult<ApiResponse<PagedResult<IncidentRow>>>> Incidents([FromQuery] IncidentQuery q) => Ok(await svc.IncidentsAsync(q));

    [HttpGet("incidents/{id:long}")]
    public async Task<ActionResult<ApiResponse<IncidentDetail>>> Incident(long id) => Ok(await svc.IncidentAsync(id));

    [HttpPost("incidents")]
    public async Task<ActionResult<ApiResponse<IncidentDetail>>> CreateIncident(IncidentInput input) => Ok(await svc.CreateIncidentAsync(input));

    [HttpPut("incidents/{id:long}")]
    public async Task<ActionResult<ApiResponse<IncidentDetail>>> UpdateIncident(long id, IncidentUpdateInput input) => Ok(await svc.UpdateIncidentAsync(id, input));

    [HttpPost("incidents/{id:long}/status")]
    public async Task<ActionResult<ApiResponse<IncidentDetail>>> Transition(long id, IncidentTransitionInput input) => Ok(await svc.TransitionAsync(id, input));

    [HttpPost("incidents/{id:long}/notes")]
    public async Task<ActionResult<ApiResponse<IncidentDetail>>> AddNote(long id, IncidentNoteInput input) => Ok(await svc.AddNoteAsync(id, input));

    [HttpPost("incidents/{id:long}/alerts")]
    public async Task<ActionResult<ApiResponse<IncidentDetail>>> LinkAlerts(long id, IncidentLinkInput input) => Ok(await svc.LinkAlertsAsync(id, input));

    [HttpPost("incidents/{id:long}/contain")]
    public async Task<ActionResult<ApiResponse<IncidentDetail>>> Contain(long id, IncidentContainInput input) => Ok(await svc.ContainAsync(id, input));
}
