using System.Net;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Auth;
using Conbase.Domain;
using Conbase.Shared;
using Microsoft.Extensions.Logging;

namespace Conbase.Application.Identity;

// ================================================================ options & models

/// <summary>Thresholds of the suspicious-activity rules (config section Security:Detection). Rules only raise alerts for a person to review:
/// they never lock, revoke or disable anything on their own.</summary>
public sealed class SecurityDetectionOptions
{
    public bool Enabled { get; set; } = true;
    /// <summary>Sliding window of the per-IP rules.</summary>
    public int WindowMinutes { get; set; } = 15;
    /// <summary>Password spraying: failures from one IP against at least this many different accounts of the tenant inside the window.</summary>
    public int SprayDistinctAccounts { get; set; } = 5;
    /// <summary>Brute force from one IP: at least this many failures inside the window (whatever the accounts).</summary>
    public int IpFailureThreshold { get; set; } = 20;
    /// <summary>A successful sign-in after at least this many failures of the same account inside <see cref="SuccessAfterFailuresWindowMinutes"/>.</summary>
    public int SuccessAfterFailures { get; set; } = 3;
    public int SuccessAfterFailuresWindowMinutes { get; set; } = 30;
    /// <summary>Bulk exports (Excel/CSV/report files) by one user within one hour.</summary>
    public int ExportsPerHour { get; set; } = 20;
    /// <summary>How far back successful sign-ins count as "known networks" of a user.</summary>
    public int NetworkLookbackDays { get; set; } = 90;
    /// <summary>Queue an e-mail to incident responders for HIGH/CRITICAL alerts (title and link only – never event details).</summary>
    public bool EmailHighAlerts { get; set; } = true;
}

public static class IncidentStatuses
{
    public const string Open = "OPEN", Contained = "CONTAINED", Resolved = "RESOLVED", Closed = "CLOSED";
    public static readonly string[] All = [Open, Contained, Resolved, Closed];

    public static bool CanMove(string from, string to) => (from, to) switch
    {
        (Open, Contained) or (Open, Resolved) => true,
        (Contained, Resolved) => true,
        (Resolved, Closed) or (Resolved, Open) => true,
        _ => false,
    };
}

public static class SecuritySeverities
{
    public static readonly string[] All = ["LOW", "MEDIUM", "HIGH", "CRITICAL"];
    public static int Rank(string s) => Array.IndexOf(All, s);
}

public static class IncidentCategories
{
    public static readonly string[] All =
        ["ACCOUNT_COMPROMISE", "BRUTE_FORCE", "DATA_EXFILTRATION", "PRIVILEGE_MISUSE", "MALWARE", "PHISHING", "MISCONFIGURATION", "LOST_DEVICE", "OTHER"];
}

public static class ContainmentActions
{
    public const string RevokeSessions = "REVOKE_SESSIONS", ResetMfa = "RESET_MFA", LockAccount = "LOCK_ACCOUNT";
    public static readonly string[] All = [RevokeSessions, ResetMfa, LockAccount];
}

public sealed record IpFailureStats(int Failures, int Accounts);

public sealed record MonitorTotals(int SignInSuccess, int SignInFailed, int Blocked, int HighRiskEvents, int DistinctFailingIps, int Exports);
public sealed record DailySignIns(DateTime Day, int Success, int Failed);
public sealed record IpActivity(string IpAddress, int Failures, int Accounts, int Successes, DateTime LastAt);
public sealed record AccountActivity(long? UserId, string UserName, int Failures, int DistinctIps, DateTime LastAt);
public sealed record SeverityCount(string Severity, int Count);
public sealed record TypeCount(string EventType, int Count);
public sealed record SecurityPosture(int ActiveUsers, int UsersWithMfa, int AdminsWithoutMfa, int LockedOut, int ActiveSessions, int SingleFactorSessions);

public sealed record MonitorSummary(
    int Days, DateTime From, MonitorTotals Totals, IReadOnlyList<DailySignIns> Daily, IReadOnlyList<IpActivity> TopIps,
    IReadOnlyList<AccountActivity> TopAccounts, IReadOnlyList<SeverityCount> OpenAlerts, int OpenIncidents, SecurityPosture Posture,
    IReadOnlyList<TypeCount> EventTypes);

public sealed class SecurityEventQuery : ListQuery
{
    public string? EventType { get; set; }
    public string? Risk { get; set; }
    public string? Result { get; set; }
    public long? UserId { get; set; }
    public string? Ip { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
}

public sealed class SecurityAlertQuery : ListQuery
{
    public string? Severity { get; set; }
    public string? AlertType { get; set; }
    /// <summary>Only alerts not attached to an incident yet.</summary>
    public bool Unlinked { get; set; }
}

public sealed class IncidentQuery : ListQuery
{
    public string? Severity { get; set; }
}

public sealed record TenantEventView(long Id, DateTime CreatedAt, string EventType, string Result, string RiskLevel, long? UserId, string? UserName,
    string? IpAddress, string? UserAgent, string? Resource, string? Detail);

public sealed record TenantAlertView(long Id, string AlertType, string Severity, string Title, string? Detail, string Status, DateTime CreatedAt,
    DateTime? LastSeenAt, int Occurrences, long? UserId, string? UserName, string? AcknowledgedByName, DateTime? AcknowledgedAt,
    string? HandledByName, DateTime? HandledAt, string? Note, long? IncidentId, string? IncidentNo);

public sealed record AlertRow(long Id, long TenantId, long? UserId, string Status, string Severity, long? IncidentId);

public sealed record IncidentRow(long Id, string IncidentNo, string Title, string Severity, string Category, string Status, string? Summary,
    long? OwnerId, string? OwnerName, DateTime DetectedAt, DateTime? ContainedAt, DateTime? ResolvedAt, DateTime? ClosedAt, string? Resolution,
    string? RootCause, string? LessonsLearned, long CreatedBy, string CreatedByName, DateTime CreatedAt, DateTime UpdatedAt, int AlertCount);

public sealed record IncidentLogItem(long Id, string Action, string? FromStatus, string? ToStatus, long? TargetUserId, string? TargetUserName,
    string? Note, string ByUserName, DateTime CreatedAt);

public sealed record IncidentDetail(IncidentRow Incident, IReadOnlyList<TenantAlertView> Alerts, IReadOnlyList<IncidentLogItem> Timeline,
    IReadOnlyList<string> AllowedTransitions);

public sealed record AlertActionInput(string? Note);
public sealed record IncidentInput(string Title, string Severity, string Category, string? Summary, long? OwnerId, IReadOnlyList<long>? AlertIds);
public sealed record IncidentUpdateInput(string Title, string Severity, string Category, string? Summary, long? OwnerId);
public sealed record IncidentTransitionInput(string Status, string? Note, string? Resolution, string? RootCause, string? LessonsLearned);
public sealed record IncidentNoteInput(string Note);
public sealed record IncidentLinkInput(IReadOnlyList<long> AlertIds);
public sealed record IncidentContainInput(string Action, long UserId, string Reason);
public sealed record ResponderOption(long Id, string UserName, string FullName);

public interface ISecurityMonitorRepository
{
    // detection
    Task<IpFailureStats> IpFailuresAsync(long tenantId, string ip, DateTime since);
    Task<IReadOnlyList<string?>> FailureIpsForUserAsync(long userId, DateTime since);
    /// <summary>IPs of earlier successful sign-ins (the newest one – the sign-in being checked – is skipped).</summary>
    Task<IReadOnlyList<string>> EarlierSuccessIpsAsync(long userId, DateTime since, int limit);
    Task<int> CountUserEventsAsync(long userId, string eventType, DateTime since);
    Task QueueEmailAsync(long tenantId, string recipient, string subject, string body);
    Task<IReadOnlyList<ResponderOption>> RespondersAsync(long tenantId, string permission);

    // dashboard
    Task<MonitorSummary> SummaryAsync(long tenantId, DateTime since, int days, DateTime now);
    Task<PagedResult<TenantEventView>> EventsAsync(long tenantId, SecurityEventQuery q);
    Task<PagedResult<TenantAlertView>> AlertsAsync(long tenantId, SecurityAlertQuery q);
    Task<IReadOnlyList<TenantAlertView>> AlertsByIdsAsync(long tenantId, IReadOnlyList<long> ids);
    Task<AlertRow?> GetAlertAsync(long tenantId, long id);
    Task<bool> AcknowledgeAlertAsync(long tenantId, long id, long by, string? note);
    Task<bool> ResolveAlertAsync(long tenantId, long id, long by, string note);

    // incidents
    Task<long> InsertIncidentAsync(long tenantId, IncidentInput input, DateTime detectedAt, long by);
    Task<IncidentRow?> GetIncidentAsync(long tenantId, long id);
    Task<PagedResult<IncidentRow>> ListIncidentsAsync(long tenantId, IncidentQuery q);
    Task UpdateIncidentAsync(long tenantId, long id, IncidentUpdateInput input, long by);
    Task<bool> SetIncidentStatusAsync(long tenantId, long id, string from, IncidentTransitionInput input, long by);
    Task<bool> LinkAlertAsync(long tenantId, long incidentId, long alertId, long by);
    Task AcknowledgeLinkedAlertsAsync(long tenantId, long incidentId, long by);
    Task ResolveLinkedAlertsAsync(long tenantId, long incidentId, long by, string note);
    Task<IReadOnlyList<TenantAlertView>> IncidentAlertsAsync(long tenantId, long incidentId);
    Task InsertIncidentLogAsync(long tenantId, long incidentId, string action, string? from, string? to, long? targetUserId, string? note, long by);
    Task<IReadOnlyList<IncidentLogItem>> IncidentLogAsync(long tenantId, long incidentId);
}

// ================================================================ detection

/// <summary>Rule-based detection of suspicious sign-ins, bulk exports and privilege changes. Each rule writes at most one OPEN alert per
/// subject (repeats raise its occurrence count) and notifies the tenant's incident responders. Nothing is blocked or disabled automatically:
/// rate limits and temporary lockout already protect sign-in; the alert asks a person to decide.</summary>
public sealed class SecurityDetector(
    ISecurityMonitorRepository repo, SecurityEvents events, SecurityDetectionOptions options, IClock clock, ICurrentUser me,
    ILogger<SecurityDetector> logger)
{
    /// <summary>After a failed sign-in (password, second factor, passkey) in a known tenant.</summary>
    public Task AfterSignInFailureAsync(long tenantId, string? ip) => Guard("sign-in failure", async () =>
    {
        if (string.IsNullOrWhiteSpace(ip)) return;
        var since = clock.UtcNow.AddMinutes(-options.WindowMinutes);
        var stats = await repo.IpFailuresAsync(tenantId, ip, since);
        if (stats.Accounts >= options.SprayDistinctAccounts)
        {
            var id = await events.WriteAsync(new SecurityEventEntry("PASSWORD_SPRAY_DETECTED", "FAILURE", "HIGH", tenantId, null, ip,
                Detail: $"{stats.Failures} failures against {stats.Accounts} accounts in {options.WindowMinutes} min"));
            await events.AlertAsync(tenantId, null, "PASSWORD_SPRAY", "HIGH", $"Nghi dò mật khẩu hàng loạt từ IP {ip}",
                $"{stats.Failures} lần đăng nhập sai vào {stats.Accounts} tài khoản khác nhau trong {options.WindowMinutes} phút. " +
                "Kiểm tra nguồn IP, cân nhắc chặn ở tường lửa/WAF và yêu cầu các tài khoản liên quan đổi mật khẩu.", id, $"SPRAY:{ip}");
        }
        else if (stats.Failures >= options.IpFailureThreshold)
        {
            var id = await events.WriteAsync(new SecurityEventEntry("IP_BRUTE_FORCE_DETECTED", "FAILURE", "MEDIUM", tenantId, null, ip,
                Detail: $"{stats.Failures} failures in {options.WindowMinutes} min"));
            await events.AlertAsync(tenantId, null, "IP_BRUTE_FORCE", "MEDIUM", $"Nhiều lần đăng nhập sai từ IP {ip}",
                $"{stats.Failures} lần đăng nhập sai trong {options.WindowMinutes} phút.", id, $"IPBRUTE:{ip}");
        }
    });

    /// <summary>After a session was issued: success right after repeated failures, and a new device on a network never used before.</summary>
    public Task AfterSignInAsync(LoginUser user, ClientInfo client, bool newDevice, bool hadDevices, long eventId) => Guard("sign-in", async () =>
    {
        var now = clock.UtcNow;
        var failureIps = await repo.FailureIpsForUserAsync(user.Id, now.AddMinutes(-options.SuccessAfterFailuresWindowMinutes));
        if (failureIps.Count >= options.SuccessAfterFailures)
        {
            var otherIps = failureIps.Where(i => i is not null).Distinct().Count(i => i != client.Ip);
            var severity = otherIps > 0 ? "HIGH" : "MEDIUM";
            await events.AlertAsync(user.TenantId, user.Id, "SUCCESS_AFTER_FAILURES", severity,
                $"{user.UserName}: đăng nhập thành công sau {failureIps.Count} lần sai",
                $"Trong {options.SuccessAfterFailuresWindowMinutes} phút có {failureIps.Count} lần xác thực sai" +
                (otherIps > 0 ? $" (từ {otherIps} địa chỉ IP khác với lần đăng nhập thành công)" : "") +
                $" trước lần đăng nhập thành công từ IP {client.Ip ?? "không rõ"}. Xác minh với người dùng; nếu không phải họ, thu hồi phiên và đặt lại mật khẩu.",
                eventId, $"SAF:{user.Id}");
        }

        if (!newDevice || !hadDevices || Network(client.Ip) is not { } network) return;
        var known = await repo.EarlierSuccessIpsAsync(user.Id, now.AddDays(-options.NetworkLookbackDays), 500);
        if (known.Count == 0 || known.Any(ip => Network(ip) == network)) return;
        await events.AlertAsync(user.TenantId, user.Id, "UNUSUAL_SIGN_IN", "MEDIUM", $"{user.UserName}: đăng nhập từ thiết bị mới và mạng chưa từng dùng",
            $"Thiết bị mới, địa chỉ IP {client.Ip} thuộc mạng {network} chưa xuất hiện trong {options.NetworkLookbackDays} ngày qua. " +
            "IP và trình duyệt chỉ là dấu hiệu, không phải bằng chứng: hãy xác minh với người dùng.", eventId, $"UNUSUAL:{user.Id}:{network}",
            notifyUser: false);
    });

    /// <summary>After a bulk export: an unusual number of exports by one user within an hour.</summary>
    public Task AfterExportAsync(string resource) => Guard("export", async () =>
    {
        var count = await repo.CountUserEventsAsync(me.UserId, "DATA_EXPORT", clock.UtcNow.AddHours(-1));
        if (count < options.ExportsPerHour) return;
        await events.AlertAsync(me.TenantId, me.UserId, "MASS_EXPORT", "MEDIUM", $"Xuất dữ liệu bất thường: {count} lần trong 1 giờ",
            $"Người dùng đã xuất {count} tệp dữ liệu trong 1 giờ (gần nhất: {resource}). Kiểm tra nhu cầu công việc; " +
            "có thể bật chính sách \"Xuất dữ liệu phải xác nhận lại danh tính\".", null, $"EXPORT:{me.UserId}", notifyUser: false);
    });

    /// <summary>A permission change made by an administrator: always an event; an alert to the other responders when it touches
    /// administration, finance approval or sensitive configuration permissions.</summary>
    public Task PrivilegeChangedAsync(string eventType, long? targetUserId, string resource, IReadOnlyCollection<string> permissions, string detail) =>
        Guard("privilege change", async () =>
        {
            var sensitive = permissions.Where(IsSensitive).Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToList();
            var id = await events.WriteAsync(new SecurityEventEntry(eventType, "SUCCESS", sensitive.Count > 0 ? "MEDIUM" : "LOW", me.TenantId, targetUserId,
                me.IpAddress, SessionId: me.SessionId, Resource: resource, Detail: $"{detail}; by user {me.UserId}"));
            if (sensitive.Count == 0) return;
            await events.AlertAsync(me.TenantId, targetUserId, "PRIVILEGE_CHANGE", "MEDIUM", "Thay đổi quyền nhạy cảm",
                $"{detail}. Quyền liên quan: {string.Join(", ", sensitive)}. Người thực hiện: user {me.UserId}. Xác nhận thay đổi có phê duyệt.",
                id, $"PRIV:{resource}", notifyUser: false);
        });

    public static bool IsSensitive(string permission) =>
        permission.StartsWith("sec.", StringComparison.OrdinalIgnoreCase)
        || Permissions.MfaGroups.Admin.Contains(permission, StringComparer.OrdinalIgnoreCase)
        || Permissions.MfaGroups.Finance.Contains(permission, StringComparer.OrdinalIgnoreCase)
        || Permissions.MfaGroups.Sensitive.Contains(permission, StringComparer.OrdinalIgnoreCase);

    /// <summary>The network an address belongs to for "known network" purposes: /24 for IPv4, /48 for IPv6. Loopback/unknown → null.</summary>
    public static string? Network(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip) || !IPAddress.TryParse(ip, out var a)) return null;
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        if (IPAddress.IsLoopback(a)) return null;
        var b = a.GetAddressBytes();
        return b.Length == 4 ? $"{b[0]}.{b[1]}.{b[2]}.0/24" : $"{Convert.ToHexString(b, 0, 6).ToLowerInvariant()}::/48";
    }

    // detection never makes a sign-in, export or administration action fail
    private async Task Guard(string what, Func<Task> rule)
    {
        if (!options.Enabled) return;
        try { await rule(); }
        catch (Exception ex) { logger.LogWarning(ex, "Security detection after {What} failed", what); }
    }
}

// ================================================================ dashboard, alerts, incidents

/// <summary>Tenant security monitoring (Quản trị doanh nghiệp → Giám sát bảo mật). Reading needs sec.monitor.view; handling alerts and
/// incidents needs sec.incident.manage. Only security metadata is shown – never business records, passwords, codes or tokens.</summary>
public sealed class SecurityMonitorService(
    ISecurityMonitorRepository repo, ICurrentUser me, IAuthorizationService authz, IClock clock, IDbSession db, IAuditService audit,
    SecurityEvents events, StepUpGuard stepUp, SecurityCenterService center, AdminService admin)
{
    private async Task EnsureViewAsync()
    {
        if (!await authz.HasPermissionAsync(Permissions.Security.IncidentManage)) await authz.EnsurePermissionAsync(Permissions.Security.MonitorView);
    }

    private Task EnsureManageAsync() => authz.EnsurePermissionAsync(Permissions.Security.IncidentManage);

    public async Task<MonitorSummary> SummaryAsync(int days)
    {
        await EnsureViewAsync();
        days = Math.Clamp(days, 1, 90);
        var now = clock.UtcNow;
        return await repo.SummaryAsync(me.TenantId, now.Date.AddDays(1 - days), days, now);
    }

    public async Task<PagedResult<TenantEventView>> EventsAsync(SecurityEventQuery q)
    {
        await EnsureViewAsync();
        q.EventType = Clean(q.EventType, 40)?.ToUpperInvariant();
        q.Risk = Clean(q.Risk, 10)?.ToUpperInvariant();
        q.Result = Clean(q.Result, 10)?.ToUpperInvariant();
        q.Ip = Clean(q.Ip, 64);
        return await repo.EventsAsync(me.TenantId, q);
    }

    public async Task<PagedResult<TenantAlertView>> AlertsAsync(SecurityAlertQuery q)
    {
        await EnsureViewAsync();
        q.Status = Clean(q.Status, 12)?.ToUpperInvariant();
        q.Severity = Clean(q.Severity, 10)?.ToUpperInvariant();
        q.AlertType = Clean(q.AlertType, 40)?.ToUpperInvariant();
        return await repo.AlertsAsync(me.TenantId, q);
    }

    public async Task<IReadOnlyList<ResponderOption>> RespondersAsync()
    {
        await EnsureViewAsync();
        return await repo.RespondersAsync(me.TenantId, Permissions.Security.IncidentManage);
    }

    public async Task AcknowledgeAlertAsync(long id, AlertActionInput input)
    {
        await EnsureManageAsync();
        var alert = await repo.GetAlertAsync(me.TenantId, id) ?? throw new NotFoundException("Cảnh báo", id);
        if (alert.Status != "OPEN") throw new BusinessRuleException("ALERT_NOT_OPEN", "Chỉ cảnh báo đang mở mới được tiếp nhận.");
        if (!await repo.AcknowledgeAlertAsync(me.TenantId, id, me.UserId, Clean(input.Note, 1000)))
            throw new ConflictException("Cảnh báo vừa được người khác xử lý. Tải lại để xem trạng thái mới.");
        await audit.WriteAsync("ALERT_ACKNOWLEDGE", "sec.SecurityAlert", id, new { alert.Status }, new { Status = "ACKNOWLEDGED", input.Note });
        await Event("SECURITY_ALERT_ACKNOWLEDGED", $"alert:{id}");
    }

    public async Task ResolveAlertAsync(long id, AlertActionInput input)
    {
        await EnsureManageAsync();
        var note = Clean(input.Note, 1000) ?? throw ValidationException.For("note", "Nhập kết luận xử lý (ví dụ: đã xác minh với người dùng, cảnh báo sai…).");
        var alert = await repo.GetAlertAsync(me.TenantId, id) ?? throw new NotFoundException("Cảnh báo", id);
        if (alert.Status == "RESOLVED") throw new BusinessRuleException("ALERT_RESOLVED", "Cảnh báo đã được đóng.");
        if (!await repo.ResolveAlertAsync(me.TenantId, id, me.UserId, note))
            throw new ConflictException("Cảnh báo vừa được người khác xử lý. Tải lại để xem trạng thái mới.");
        await audit.WriteAsync("ALERT_RESOLVE", "sec.SecurityAlert", id, new { alert.Status }, new { Status = "RESOLVED", Note = note });
        await Event("SECURITY_ALERT_RESOLVED", $"alert:{id}");
    }

    // ---------------------------------------------------------------- incidents

    public async Task<PagedResult<IncidentRow>> IncidentsAsync(IncidentQuery q)
    {
        await EnsureViewAsync();
        q.Status = Clean(q.Status, 12)?.ToUpperInvariant();
        q.Severity = Clean(q.Severity, 10)?.ToUpperInvariant();
        return await repo.ListIncidentsAsync(me.TenantId, q);
    }

    public async Task<IncidentDetail> IncidentAsync(long id)
    {
        await EnsureViewAsync();
        return await DetailAsync(id);
    }

    public async Task<IncidentDetail> CreateIncidentAsync(IncidentInput input)
    {
        await EnsureManageAsync();
        var clean = await ValidateAsync(input.Title, input.Severity, input.Category, input.Summary, input.OwnerId ?? me.UserId);
        var alertIds = input.AlertIds?.Distinct().ToList() ?? [];
        if (alertIds.Count > 100) throw ValidationException.For("alertIds", "Tối đa 100 cảnh báo mỗi lần.");
        var alerts = alertIds.Count == 0 ? [] : await repo.AlertsByIdsAsync(me.TenantId, alertIds);
        if (alerts.Count != alertIds.Count) throw ValidationException.For("alertIds", "Có cảnh báo không tồn tại.");
        if (alerts.Any(a => a.IncidentId is not null)) throw ValidationException.For("alertIds", "Có cảnh báo đã thuộc một sự cố khác.");
        var detectedAt = alerts.Count > 0 ? alerts.Min(a => a.CreatedAt) : clock.UtcNow;
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertIncidentAsync(me.TenantId, input with
            {
                Title = clean.Title, Severity = clean.Severity, Category = clean.Category, Summary = clean.Summary, OwnerId = clean.OwnerId,
            }, detectedAt, me.UserId);
            await repo.InsertIncidentLogAsync(me.TenantId, newId, "CREATED", null, IncidentStatuses.Open, null, clean.Summary, me.UserId);
            foreach (var a in alertIds)
            {
                if (!await repo.LinkAlertAsync(me.TenantId, newId, a, me.UserId))
                    throw new ConflictException("Có cảnh báo vừa được gắn vào sự cố khác. Tải lại và thử lại.");
                await repo.InsertIncidentLogAsync(me.TenantId, newId, "LINK_ALERT", null, null, null, AlertNote(alerts, a), me.UserId);
            }
            await repo.AcknowledgeLinkedAlertsAsync(me.TenantId, newId, me.UserId);
            return newId;
        });
        var detail = await DetailAsync(id);
        await audit.WriteAsync("CREATE", "sec.SecurityIncident", id, null, detail.Incident);
        await Event("SECURITY_INCIDENT_OPENED", $"incident:{detail.Incident.IncidentNo}", clean.Severity is "HIGH" or "CRITICAL" ? "HIGH" : "MEDIUM");
        return detail;
    }

    public async Task<IncidentDetail> UpdateIncidentAsync(long id, IncidentUpdateInput input)
    {
        await EnsureManageAsync();
        var before = await repo.GetIncidentAsync(me.TenantId, id) ?? throw new NotFoundException("Sự cố", id);
        if (before.Status == IncidentStatuses.Closed) throw new BusinessRuleException("INCIDENT_CLOSED", "Sự cố đã đóng, không thể sửa.");
        var clean = await ValidateAsync(input.Title, input.Severity, input.Category, input.Summary, input.OwnerId);
        await db.InTransactionAsync(async () =>
        {
            await repo.UpdateIncidentAsync(me.TenantId, id, new IncidentUpdateInput(clean.Title, clean.Severity, clean.Category, clean.Summary, clean.OwnerId), me.UserId);
            var changes = new List<string>();
            if (before.Severity != clean.Severity) changes.Add($"mức độ {before.Severity} → {clean.Severity}");
            if (before.OwnerId != clean.OwnerId) changes.Add("đổi người phụ trách");
            if (before.Category != clean.Category) changes.Add($"phân loại {before.Category} → {clean.Category}");
            if (before.Title != clean.Title || before.Summary != clean.Summary) changes.Add("cập nhật mô tả");
            await repo.InsertIncidentLogAsync(me.TenantId, id, "UPDATED", null, null, null, changes.Count == 0 ? "không đổi" : string.Join("; ", changes), me.UserId);
        });
        var detail = await DetailAsync(id);
        await audit.WriteAsync("UPDATE", "sec.SecurityIncident", id, before, detail.Incident);
        return detail;
    }

    public async Task<IncidentDetail> TransitionAsync(long id, IncidentTransitionInput input)
    {
        await EnsureManageAsync();
        var before = await repo.GetIncidentAsync(me.TenantId, id) ?? throw new NotFoundException("Sự cố", id);
        var to = (input.Status ?? "").Trim().ToUpperInvariant();
        if (!IncidentStatuses.All.Contains(to)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        if (!IncidentStatuses.CanMove(before.Status, to))
            throw new BusinessRuleException("INCIDENT_TRANSITION", $"Không thể chuyển sự cố từ {before.Status} sang {to}.");
        var clean = new IncidentTransitionInput(to, Clean(input.Note, 2000), Clean(input.Resolution, 2000) ?? before.Resolution,
            Clean(input.RootCause, 2000) ?? before.RootCause, Clean(input.LessonsLearned, 2000) ?? before.LessonsLearned);
        if (to == IncidentStatuses.Contained && clean.Note is null)
            throw ValidationException.For("note", "Mô tả biện pháp ngăn chặn đã thực hiện.");
        if (to == IncidentStatuses.Resolved && clean.Resolution is null)
            throw ValidationException.For("resolution", "Nhập kết quả xử lý trước khi chuyển sang \"Đã xử lý\".");
        if (to == IncidentStatuses.Closed)
        {
            var fe = new Dictionary<string, string[]>();
            if (clean.RootCause is null) fe["rootCause"] = ["Nhập nguyên nhân gốc trước khi đóng sự cố."];
            if (clean.LessonsLearned is null) fe["lessonsLearned"] = ["Nhập bài học kinh nghiệm / biện pháp phòng ngừa trước khi đóng sự cố."];
            if (fe.Count > 0) throw new ValidationException(fe.Values.First()[0], fe);
        }
        if (to == IncidentStatuses.Open && clean.Note is null) throw ValidationException.For("note", "Nhập lý do mở lại sự cố.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetIncidentStatusAsync(me.TenantId, id, before.Status, clean, me.UserId))
                throw new ConflictException("Sự cố vừa được người khác cập nhật. Tải lại để xem trạng thái mới.");
            await repo.InsertIncidentLogAsync(me.TenantId, id, "STATUS", before.Status, to, null,
                clean.Note ?? (to == IncidentStatuses.Resolved ? clean.Resolution : null), me.UserId);
            if (to == IncidentStatuses.Resolved)
                await repo.ResolveLinkedAlertsAsync(me.TenantId, id, me.UserId, $"Đóng theo sự cố {before.IncidentNo}");
        });
        var detail = await DetailAsync(id);
        await audit.WriteAsync("STATUS", "sec.SecurityIncident", id, new { before.Status }, new { detail.Incident.Status, clean.Note });
        await Event($"SECURITY_INCIDENT_{to}", $"incident:{before.IncidentNo}");
        return detail;
    }

    public async Task<IncidentDetail> AddNoteAsync(long id, IncidentNoteInput input)
    {
        await EnsureManageAsync();
        var note = Clean(input.Note, 2000) ?? throw ValidationException.For("note", "Nhập nội dung ghi chú.");
        var inc = await repo.GetIncidentAsync(me.TenantId, id) ?? throw new NotFoundException("Sự cố", id);
        if (inc.Status == IncidentStatuses.Closed) throw new BusinessRuleException("INCIDENT_CLOSED", "Sự cố đã đóng.");
        await repo.InsertIncidentLogAsync(me.TenantId, id, "NOTE", null, null, null, note, me.UserId);
        return await DetailAsync(id);
    }

    public async Task<IncidentDetail> LinkAlertsAsync(long id, IncidentLinkInput input)
    {
        await EnsureManageAsync();
        var inc = await repo.GetIncidentAsync(me.TenantId, id) ?? throw new NotFoundException("Sự cố", id);
        if (inc.Status is IncidentStatuses.Closed or IncidentStatuses.Resolved)
            throw new BusinessRuleException("INCIDENT_NOT_ACTIVE", "Chỉ gắn cảnh báo vào sự cố đang xử lý.");
        var ids = input.AlertIds?.Distinct().ToList() ?? [];
        if (ids.Count is 0 or > 100) throw ValidationException.For("alertIds", "Chọn từ 1 đến 100 cảnh báo.");
        var alerts = await repo.AlertsByIdsAsync(me.TenantId, ids);
        if (alerts.Count != ids.Count) throw ValidationException.For("alertIds", "Có cảnh báo không tồn tại.");
        if (alerts.Any(a => a.IncidentId is not null)) throw ValidationException.For("alertIds", "Có cảnh báo đã thuộc một sự cố.");
        await db.InTransactionAsync(async () =>
        {
            foreach (var a in ids)
            {
                if (!await repo.LinkAlertAsync(me.TenantId, id, a, me.UserId))
                    throw new ConflictException("Có cảnh báo vừa được gắn vào sự cố khác. Tải lại và thử lại.");
                await repo.InsertIncidentLogAsync(me.TenantId, id, "LINK_ALERT", null, null, null, AlertNote(alerts, a), me.UserId);
            }
            await repo.AcknowledgeLinkedAlertsAsync(me.TenantId, id, me.UserId);
        });
        return await DetailAsync(id);
    }

    /// <summary>Containment chosen by a responder for one account. Each action reuses the existing administration path, with its own permission,
    /// tenant and anti-escalation checks; locking and resetting the second factor also require a fresh identity confirmation.</summary>
    public async Task<IncidentDetail> ContainAsync(long id, IncidentContainInput input)
    {
        await EnsureManageAsync();
        var inc = await repo.GetIncidentAsync(me.TenantId, id) ?? throw new NotFoundException("Sự cố", id);
        if (inc.Status is IncidentStatuses.Closed or IncidentStatuses.Resolved)
            throw new BusinessRuleException("INCIDENT_NOT_ACTIVE", "Chỉ thực hiện ngăn chặn trên sự cố đang xử lý.");
        var action = (input.Action ?? "").Trim().ToUpperInvariant();
        if (!ContainmentActions.All.Contains(action)) throw ValidationException.For("action", "Biện pháp không hợp lệ.");
        var reason = Clean(input.Reason, 1000);
        if (reason is null || reason.Length < 5) throw ValidationException.For("reason", "Nhập lý do (tối thiểu 5 ký tự): biện pháp này ảnh hưởng tới người dùng.");
        string note;
        switch (action)
        {
            case ContainmentActions.RevokeSessions:
                note = $"Thu hồi {await center.AdminRevokeSessionsAsync(input.UserId)} phiên. {reason}";
                break;
            case ContainmentActions.ResetMfa:
                await center.AdminResetMfaAsync(input.UserId); // step-up + responder checks inside
                note = $"Đặt lại xác thực hai lớp, thu hồi mọi phiên. {reason}";
                break;
            default:
                await stepUp.EnsureAsync();
                await admin.SetUserLockAsync(input.UserId, true); // needs core.user.manage as well
                var n = await center.AdminRevokeSessionsAsync(input.UserId);
                note = $"Khóa tài khoản, thu hồi {n} phiên. {reason}";
                break;
        }
        await repo.InsertIncidentLogAsync(me.TenantId, id, $"CONTAIN_{action}", null, null, input.UserId, note, me.UserId);
        return await DetailAsync(id);
    }

    private async Task<IncidentDetail> DetailAsync(long id)
    {
        var inc = await repo.GetIncidentAsync(me.TenantId, id) ?? throw new NotFoundException("Sự cố", id);
        var alerts = await repo.IncidentAlertsAsync(me.TenantId, id);
        var log = await repo.IncidentLogAsync(me.TenantId, id);
        var allowed = IncidentStatuses.All.Where(s => IncidentStatuses.CanMove(inc.Status, s)).ToList();
        return new IncidentDetail(inc, alerts, log, allowed);
    }

    private async Task<(string Title, string Severity, string Category, string? Summary, long? OwnerId)> ValidateAsync(
        string? title, string? severity, string? category, string? summary, long? ownerId)
    {
        var fe = new Dictionary<string, string[]>();
        var t = Clean(title, 300);
        if (t is null || t.Length < 5) fe["title"] = ["Nhập tiêu đề sự cố (tối thiểu 5 ký tự)."];
        var sev = (severity ?? "").Trim().ToUpperInvariant();
        if (!SecuritySeverities.All.Contains(sev)) fe["severity"] = ["Mức độ không hợp lệ."];
        var cat = (category ?? "").Trim().ToUpperInvariant();
        if (!IncidentCategories.All.Contains(cat)) fe["category"] = ["Phân loại không hợp lệ."];
        if (ownerId is { } o && !(await repo.RespondersAsync(me.TenantId, Permissions.Security.IncidentManage)).Any(r => r.Id == o))
            fe["ownerId"] = ["Người phụ trách phải là người dùng của doanh nghiệp có quyền xử lý sự cố bảo mật."];
        if (fe.Count > 0) throw new ValidationException(fe.Values.First()[0], fe);
        return (t!, sev, cat, Clean(summary, 2000), ownerId);
    }

    private Task<long> Event(string type, string resource, string risk = "LOW") =>
        events.WriteAsync(new SecurityEventEntry(type, "SUCCESS", risk, me.TenantId, me.UserId, me.IpAddress, SessionId: me.SessionId, Resource: resource));

    /// <summary>Timeline note for a linked alert: its number and system-generated title (never user-typed secrets).</summary>
    private static string AlertNote(IReadOnlyList<TenantAlertView> alerts, long id) =>
        alerts.FirstOrDefault(x => x.Id == id) is { } a ? $"#{a.Id} · {a.Title}" : $"#{id}";

    private static string? Clean(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Trim() is var t && t.Length > max ? t[..max] : s.Trim();
}
