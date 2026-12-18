using System.Net;
using System.Net.Sockets;
using Conbase.Application.Abstractions;
using Conbase.Application.Auth;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Identity;

public sealed class StepUpRequiredException()
    : AppException("STEP_UP_REQUIRED", "Thao tác nhạy cảm: vui lòng xác nhận lại mật khẩu hoặc mã xác thực.", 403);

/// <summary>IP allowlist in CIDR notation ("203.0.113.0/24, 198.51.100.7"). An empty list allows every address.</summary>
public static class IpRules
{
    public static IReadOnlyList<(IPAddress Network, int Prefix)> Parse(string? list)
    {
        var rules = new List<(IPAddress, int)>();
        if (string.IsNullOrWhiteSpace(list)) return rules;
        foreach (var raw in list.Split(new[] { ',', ';', '\n', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = raw.Split('/');
            if (parts.Length > 2 || !IPAddress.TryParse(parts[0], out var ip))
                throw ValidationException.For("ipAllowlist", $"'{raw}' không phải địa chỉ IP/CIDR hợp lệ.");
            ip = Normalize(ip);
            var max = ip.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
            var prefix = max;
            if (parts.Length == 2 && (!int.TryParse(parts[1], out prefix) || prefix < 0 || prefix > max))
                throw ValidationException.For("ipAllowlist", $"'{raw}' có độ dài tiền tố không hợp lệ.");
            rules.Add((ip, prefix));
        }
        return rules;
    }

    public static bool Allowed(string? list, string? ip)
    {
        var rules = Parse(list);
        if (rules.Count == 0) return true;
        if (ip is null || !IPAddress.TryParse(ip, out var addr)) return false;
        addr = Normalize(addr);
        return rules.Any(r => Matches(r.Network, r.Prefix, addr));
    }

    private static IPAddress Normalize(IPAddress ip) => ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;

    private static bool Matches(IPAddress network, int prefix, IPAddress ip)
    {
        if (network.AddressFamily != ip.AddressFamily) return false;
        var a = network.GetAddressBytes();
        var b = ip.GetAddressBytes();
        var full = prefix / 8;
        for (var i = 0; i < full; i++) if (a[i] != b[i]) return false;
        var rest = prefix % 8;
        if (rest == 0) return true;
        var mask = (byte)(0xFF << (8 - rest));
        return (a[full] & mask) == (b[full] & mask);
    }
}

/// <summary>Human-readable device label from the User-Agent. Informational only (a User-Agent is trivially forged).</summary>
public static class DeviceNames
{
    public static (string Name, string? Os, string? Browser) Parse(string? ua)
    {
        ua ??= "";
        string? os = ua.Contains("Windows", StringComparison.OrdinalIgnoreCase) ? "Windows"
            : ua.Contains("iPhone", StringComparison.OrdinalIgnoreCase) || ua.Contains("iPad", StringComparison.OrdinalIgnoreCase) ? "iOS"
            : ua.Contains("Android", StringComparison.OrdinalIgnoreCase) ? "Android"
            : ua.Contains("Mac OS", StringComparison.OrdinalIgnoreCase) ? "macOS"
            : ua.Contains("Linux", StringComparison.OrdinalIgnoreCase) ? "Linux" : null;
        string? browser = ua.Contains("Edg/", StringComparison.Ordinal) ? "Edge"
            : ua.Contains("Firefox/", StringComparison.Ordinal) ? "Firefox"
            : ua.Contains("Chrome/", StringComparison.Ordinal) ? "Chrome"
            : ua.Contains("Safari/", StringComparison.Ordinal) ? "Safari" : null;
        var name = (browser, os) switch
        {
            (null, null) => "Thiết bị không xác định",
            (null, _) => os!,
            (_, null) => browser!,
            _ => $"{browser} trên {os}",
        };
        return (name, os, browser);
    }
}

public sealed class SecurityPolicyService(ISecurityRepository repo, IClock clock)
{
    public async Task<TenantSecurityPolicy> GetAsync(long tenantId) =>
        await repo.GetPolicyAsync(tenantId) ?? new TenantSecurityPolicy { TenantId = tenantId };

    /// <summary>Whether the tenant policy obliges this user to have a second factor (everyone, or by the permissions the user holds).</summary>
    public async Task<bool> MfaRequiredAsync(TenantSecurityPolicy p, long userId, bool isTenantAdmin)
    {
        if (p.MfaMode == "REQUIRED") return true;
        if (!p.MfaForAdmins && !p.MfaForFinance && !p.MfaForSensitive) return false;
        if (isTenantAdmin) return true; // a tenant admin holds every permission
        var perms = (await repo.PermissionCodesAsync(p.TenantId, userId, clock.Today)).ToHashSet(StringComparer.Ordinal);
        return (p.MfaForAdmins && Permissions.MfaGroups.Admin.Any(perms.Contains))
            || (p.MfaForFinance && Permissions.MfaGroups.Finance.Any(perms.Contains))
            || (p.MfaForSensitive && Permissions.MfaGroups.Sensitive.Any(perms.Contains));
    }

    public static void Validate(TenantSecurityPolicy p)
    {
        var errors = new Dictionary<string, string[]>();
        void Check(bool ok, string field, string message) { if (!ok) errors[field] = [message]; }
        Check(p.MfaMode is "OPTIONAL" or "REQUIRED", "mfaMode", "Chế độ MFA không hợp lệ.");
        Check(p.TrustedDeviceDays is >= 0 and <= 90, "trustedDeviceDays", "Từ 0 đến 90 ngày.");
        Check(p.SessionMaxHours is >= 1 and <= 720, "sessionMaxHours", "Từ 1 đến 720 giờ.");
        Check(p.IdleTimeoutMinutes == 0 || p.IdleTimeoutMinutes is >= 15 and <= 1440, "idleTimeoutMinutes", "0 (tắt) hoặc từ 15 đến 1440 phút.");
        Check(p.MaxSessionsPerUser is >= 0 and <= 50, "maxSessionsPerUser", "Từ 0 (không giới hạn) đến 50.");
        Check(p.PasswordMinLength is >= 10 and <= 64, "passwordMinLength", "Từ 10 đến 64 ký tự.");
        Check((p.IpAllowlist?.Length ?? 0) <= 2000, "ipAllowlist", "Danh sách IP quá dài.");
        if (errors.Count > 0) throw new ValidationException("Chính sách bảo mật không hợp lệ.", errors);
        IpRules.Parse(p.IpAllowlist);
    }
}

/// <summary>Writes the security event stream and raises de-duplicated alerts. Never pass passwords, codes, tokens or secrets in any field.</summary>
public sealed class SecurityEvents(
    ISecurityRepository repo, ICurrentUser me, INotificationService notifications, ISecurityMonitorRepository monitor, SecurityDetectionOptions detection,
    IdentityOptions identity)
{
    public Task<long> WriteAsync(SecurityEventEntry e) =>
        repo.InsertEventAsync(e with
        {
            CorrelationId = e.CorrelationId ?? me.CorrelationId,
            Detail = e.Detail is { Length: > 1000 } d ? d[..1000] : e.Detail,
            UserAgent = e.UserAgent is { Length: > 500 } u ? u[..500] : e.UserAgent,
        });

    /// <summary>Raises an alert, or bumps the occurrence count of the open alert with the same key. Only a new alert notifies: the affected user
    /// (unless <paramref name="notifyUser"/> is false) and, from MEDIUM up, the tenant's incident responders (in-app; HIGH and above also by e-mail
    /// with the title and a link only). Returns true when a new alert was created.</summary>
    public async Task<bool> AlertAsync(long tenantId, long? userId, string type, string severity, string title, string? detail, long? eventId, string dedupKey,
        bool notifyUser = true)
    {
        if (!await repo.RaiseAlertAsync(tenantId, userId, type, severity, title, detail, eventId, dedupKey)) return false;
        if (notifyUser && userId is not null)
            await notifications.NotifyAsync(tenantId, [userId.Value], "SECURITY", title, detail, "sec.SecurityAlert", null);
        if (SecuritySeverities.Rank(severity) < SecuritySeverities.Rank("MEDIUM")) return true;

        var responders = (await monitor.RespondersAsync(tenantId, Permissions.Security.IncidentManage))
            .Where(r => r.Id != userId && !(me.IsAuthenticated && r.Id == me.UserId && me.TenantId == tenantId)).ToList();
        if (responders.Count == 0) return true;
        await notifications.NotifyAsync(tenantId, responders.Select(r => r.Id), "SECURITY", $"[Bảo mật · {severity}] {title}",
            "Mở Quản trị doanh nghiệp → Giám sát bảo mật để xem và xử lý.", "sec.SecurityAlert", null);
        if (detection.EmailHighAlerts && SecuritySeverities.Rank(severity) >= SecuritySeverities.Rank("HIGH"))
        {
            var link = string.IsNullOrWhiteSpace(identity.AppUrl) ? "" : $"\n\n{identity.AppUrl!.TrimEnd('/')}/admin/security-monitor";
            foreach (var r in responders.Take(20))
                if ((await repo.ContactAsync(r.Id))?.Email is { Length: > 0 } email)
                    await monitor.QueueEmailAsync(tenantId, email, $"[CONBASE] Cảnh báo bảo mật mức {severity}",
                        $"Xin chào {r.FullName},\n\nHệ thống vừa ghi nhận cảnh báo bảo mật: {title}.{link}\n\n" +
                        "Chi tiết chỉ xem được sau khi đăng nhập. CONBASE không bao giờ yêu cầu mật khẩu hoặc mã xác thực qua e-mail.");
        }
        return true;
    }
}

/// <summary>Creates sessions: device record, session row (sid = refresh-token family), refresh + access tokens, new-device alert.</summary>
public sealed class SessionIssuer(
    ISecurityRepository repo, IAuthRepository auth, ITokenService tokens, IClock clock, IDbSession db, AuthOptions authOptions,
    IdentityOptions options, SecurityPolicyService policies, SecurityEvents events, ISessionStateCache cache, SecurityDetector detector)
{
    public static bool ValidDeviceKey(string? key) => key is { Length: >= 32 and <= 100 } && Base64Url.TryDecode(key, out _);

    public async Task<DeviceRow?> FindDeviceAsync(long userId, string? deviceKey) =>
        ValidDeviceKey(deviceKey) ? await repo.FindDeviceAsync(userId, Secrets.Hash(deviceKey!)) : null;

    public async Task<AuthOutcome> IssueAsync(LoginUser user, string authMethod, string? mfaMethod, ClientInfo client, bool enrollRequired, bool rememberDevice)
    {
        var policy = await policies.GetAsync(user.TenantId);
        var now = clock.UtcNow;
        DateTime? trustUntil = rememberDevice && mfaMethod is not null and not MfaMethods.TrustedDevice && policy.TrustedDeviceDays > 0
            ? now.AddDays(policy.TrustedDeviceDays) : null;
        var device = await ResolveDeviceAsync(user, client, trustUntil);

        var sid = Guid.NewGuid();
        var sessionExpires = now.AddHours(policy.SessionMaxHours);
        var refreshExpires = Min(now.AddDays(authOptions.RefreshTokenDays), sessionExpires);
        var (plain, hash) = tokens.CreateRefreshToken();
        await db.InTransactionAsync(async () =>
        {
            await repo.InsertSessionAsync(sid, user.TenantId, user.Id, device.Id, authMethod, mfaMethod, client.Ip, client.UserAgent, sessionExpires,
                now.AddMinutes(options.StepUpMinutes), enrollRequired);
            await auth.InsertRefreshTokenAsync(user.TenantId, user.Id, hash, sid, refreshExpires, client.Ip);
        });
        await auth.WriteLoginLogAsync(user.TenantId, user.Id, user.UserName, true, null, client.Ip, client.UserAgent);

        if (policy.MaxSessionsPerUser > 0)
        {
            var active = await repo.ActiveSessionsOldestFirstAsync(user.Id);
            foreach (var old in active.Where(s => s != sid).Take(Math.Max(0, active.Count - policy.MaxSessionsPerUser)))
                await RevokeAsync(user.Id, "MAX_SESSIONS", only: old);
        }

        var access = tokens.CreateAccessToken(user.Id, user.TenantId, user.UserName, user.IsTenantAdmin, user.SecurityStamp, sid);
        var eventId = await events.WriteAsync(new SecurityEventEntry("LOGIN_SUCCESS", "SUCCESS", "INFO", user.TenantId, user.Id, client.Ip, client.UserAgent,
            device.Id, sid, authMethod, $"mfa={mfaMethod ?? "none"}{(enrollRequired ? "; enrollment required" : "")}{(device.IsNew ? "; new device" : "")}"));
        if (device.IsNew && device.HadDevices && policy.AlertOnNewDevice)
            await events.AlertAsync(user.TenantId, user.Id, "NEW_DEVICE", "LOW", $"Đăng nhập từ thiết bị mới: {device.Name}",
                $"Địa chỉ IP {client.Ip ?? "không rõ"} lúc {now:dd/MM/yyyy HH:mm} UTC. Nếu không phải bạn, hãy đổi mật khẩu và thu hồi phiên trong Cài đặt → Bảo mật.",
                eventId, $"NEW_DEVICE:{user.Id}:{device.Id}");
        await detector.AfterSignInAsync(user, client, device.IsNew, device.HadDevices, eventId);

        return new AuthOutcome(new LoginResponse(access.Token, access.ExpiresAt, plain, refreshExpires, MfaEnrollRequired: enrollRequired), device.Key);
    }

    private async Task<(long Id, string Key, string Name, bool IsNew, bool HadDevices)> ResolveDeviceAsync(LoginUser user, ClientInfo client, DateTime? trustUntil)
    {
        var key = ValidDeviceKey(client.DeviceKey) ? client.DeviceKey! : null;
        if (key is not null)
        {
            var existing = await repo.FindDeviceAsync(user.Id, Secrets.Hash(key));
            if (existing is { RevokedAt: null })
            {
                await repo.TouchDeviceAsync(existing.Id, client.Ip, trustUntil);
                return (existing.Id, key, existing.DeviceName, false, true);
            }
            if (existing is not null) key = null; // a revoked device key is never accepted again
        }
        key ??= Secrets.NewToken(32);
        var had = await repo.CountDevicesAsync(user.Id) > 0;
        var (name, os, browser) = DeviceNames.Parse(client.UserAgent);
        var id = await repo.InsertDeviceAsync(user.TenantId, user.Id, Secrets.Hash(key), name, os, browser, client.Ip);
        if (trustUntil is not null) await repo.TouchDeviceAsync(id, client.Ip, trustUntil);
        return (id, key, name, true, had);
    }

    /// <summary>Revokes sessions (and their refresh tokens) and drops the cached session state so access tokens stop working.</summary>
    public async Task<int> RevokeAsync(long userId, string reason, Guid? only = null, Guid? except = null, long? deviceId = null)
    {
        var sids = await repo.RevokeSessionsAsync(userId, reason, only, except, deviceId);
        foreach (var s in sids) cache.InvalidateSession(s);
        return sids.Count;
    }

    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
}

/// <summary>Recent re-authentication for sensitive actions (passkey/TOTP changes, recovery codes, …).</summary>
public sealed class StepUpGuard(ISecurityRepository repo, ICurrentUser me, IClock clock)
{
    public async Task<SessionRow> CurrentSessionAsync()
    {
        if (me.SessionId is not { } sid) throw new StepUpRequiredException();
        var s = await repo.FindSessionAsync(sid);
        if (s is null || s.UserId != me.UserId || s.TenantId != me.TenantId || s.RevokedAt is not null) throw new UnauthorizedException();
        return s;
    }

    public async Task EnsureAsync()
    {
        var s = await CurrentSessionAsync();
        if (s.StepUpUntil is null || s.StepUpUntil <= clock.UtcNow) throw new StepUpRequiredException();
    }
}

/// <summary>
/// Bulk data exports (Excel/CSV of reports, partner/project lists, Report Studio export jobs). When the tenant policy sets
/// <see cref="TenantSecurityPolicy.ExportRequiresStepUp"/>, the caller's session must hold a recent step-up (5 minutes),
/// checked here on the server, not only in the UI. Off by default, so existing exports keep working unchanged.
/// Every file that leaves the system is recorded as a DATA_EXPORT security event (resource name only, never the data)
/// and watched for unusual volume.
/// </summary>
public sealed class ExportGuard(SecurityPolicyService policies, StepUpGuard stepUp, ICurrentUser me, SecurityEvents events, SecurityDetector detector,
    Security.ExportActorContext exportContext)
{
    public async Task EnsureAsync()
    {
        exportContext.MarkSecurityEventByCaller(); // Export Security Pipeline (V091): this endpoint records DATA_EXPORT itself (RecordAsync)
        var p = await policies.GetAsync(me.TenantId);
        if (p.ExportRequiresStepUp) await stepUp.EnsureAsync();
    }

    /// <summary>Call once the data was read (permission and scope checks passed): <paramref name="resource"/> names what left the system,
    /// e.g. "partners.xlsx" or "report:12.csv".</summary>
    public async Task RecordAsync(string resource, int? rows = null)
    {
        await events.WriteAsync(new SecurityEventEntry("DATA_EXPORT", "SUCCESS", "INFO", me.TenantId, me.UserId, me.IpAddress,
            SessionId: me.SessionId, Resource: resource, Detail: rows is null ? null : $"rows:{rows}"));
        await detector.AfterExportAsync(resource);
    }
}
