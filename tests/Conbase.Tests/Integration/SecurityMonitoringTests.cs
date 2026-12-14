using System.Net;
using System.Text.Json;
using Conbase.Application.Identity;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Security Phase 4 – detection, monitoring dashboard, alert handling and incident response. Every scenario runs in its own tenant (B) so
/// counts are exact, and checks that tenant A neither sees nor can act on B's alerts and incidents.
/// </summary>
[Collection("api")]
public class SecurityMonitoringTests(ConbaseFactory f)
{
    private static ApiClient FromIp(ConbaseFactory f, string ip)
    {
        var api = new ApiClient(f.CreateClient());
        api.Http.DefaultRequestHeaders.Add(TestClientIpFilter.Header, ip);
        return api;
    }

    private static void UseIp(ApiClient api, string ip)
    {
        api.Http.DefaultRequestHeaders.Remove(TestClientIpFilter.Header);
        api.Http.DefaultRequestHeaders.Add(TestClientIpFilter.Header, ip);
    }

    private async Task<ApiClient.Result<LoginResponse>> FailAsync(string tenant, string user, string ip, string password = "Sai-Mat-Khau-123!") =>
        await IdentityKit.PasswordLoginAsync(FromIp(f, ip), tenant, user, password);

    private static async Task<List<TenantAlertView>> AlertsAsync(ApiClient api, string query = "") =>
        (await api.OkAsync(api.GetAsync<PagedResult<TenantAlertView>>($"/api/security/monitor/alerts?pageSize=200{query}"))).Items.ToList();

    private Task<int> SecurityNotificationsAsync(long userId) =>
        IdentityKit.ScalarAsync<int>(f, "SELECT COUNT(*) FROM core.Notification WHERE UserId = @userId AND Category = N'SECURITY'", new { userId });

    private Task<long> AdminIdAsync(long tenantId) =>
        IdentityKit.ScalarAsync<long>(f, "SELECT Id FROM core.AppUser WHERE TenantId = @tenantId AND UserName = N'admin'", new { tenantId });

    [Fact]
    public async Task Password_spraying_from_one_ip_raises_a_single_tenant_alert_seen_only_by_that_tenant()
    {
        var (adminB, tenantB, tenantIdB) = await IdentityKit.NewTenantAsync(f);
        var director = await TestData.CreateUserAsync(f, adminB, "dir", [("DIRECTOR", "TENANT", null)]);
        var directorId = director.Id;
        var adminIdB = await AdminIdAsync(tenantIdB);
        var before = await SecurityNotificationsAsync(adminIdB);
        const string ip = "203.0.113.77";
        const string password = "Spray-Probe-2026!";

        // four accounts: below the threshold, no alert
        for (var i = 0; i < 4; i++) Assert.Equal(HttpStatusCode.Unauthorized, (await FailAsync(tenantB, $"nguoi{i}", ip, password)).Status);
        Assert.DoesNotContain(await AlertsAsync(adminB, "&alertType=PASSWORD_SPRAY"), a => a.Title.Contains(ip));
        // the fifth distinct account crosses it; further attempts only count on the same open alert
        for (var i = 4; i < 7; i++) await FailAsync(tenantB, $"nguoi{i}", ip, password);
        // failures without a known client address never feed an IP rule
        for (var i = 0; i < 6; i++) await IdentityKit.PasswordLoginAsync(new ApiClient(f.CreateClient()), tenantB, $"khac{i}", password);

        var spray = Assert.Single(await AlertsAsync(adminB, "&alertType=PASSWORD_SPRAY"));
        Assert.Contains(ip, spray.Title);
        Assert.Equal("HIGH", spray.Severity);
        Assert.Equal("OPEN", spray.Status);
        Assert.Equal(3, spray.Occurrences);
        Assert.Null(spray.UserId);

        // responders (tenant admin) are told once, in-app and by e-mail (title + link only); a viewer without sec.incident.manage is not
        Assert.Equal(before + 1, await SecurityNotificationsAsync(adminIdB));
        Assert.Equal(0, await SecurityNotificationsAsync(directorId));
        var mail = await IdentityKit.ScalarAsync<string>(f,
            "SELECT TOP 1 Body FROM core.OutboxMessage WHERE TenantId = @tenantIdB AND Subject LIKE N'%HIGH%' ORDER BY Id DESC", new { tenantIdB });
        Assert.Contains("/admin/security-monitor", mail);
        Assert.DoesNotContain(password, mail);

        // the password tried is never written anywhere in the security stream
        Assert.Equal(0, await IdentityKit.ScalarAsync<int>(f,
            "SELECT COUNT(*) FROM sec.SecurityEvent WHERE TenantId = @tenantIdB AND (Detail LIKE N'%' + @password + N'%' OR Resource LIKE N'%' + @password + N'%')",
            new { tenantIdB, password }));

        // dashboard: the attacking IP tops the list; tenant A sees none of it
        var summary = await adminB.OkAsync(adminB.GetAsync<MonitorSummary>("/api/security/monitor/summary?days=7"));
        var top = summary.TopIps.First();
        Assert.Equal(ip, top.IpAddress);
        Assert.Equal(7, top.Failures);
        Assert.Equal(7, top.Accounts);
        Assert.True(summary.Totals.SignInFailed >= 13);
        Assert.Contains(summary.OpenAlerts, s => s.Severity == "HIGH");
        Assert.Equal(7, summary.Daily.Count);

        var adminA = await f.LoginAsync();
        Assert.DoesNotContain(await AlertsAsync(adminA, "&alertType=PASSWORD_SPRAY"), a => a.Id == spray.Id);
        var summaryA = await adminA.OkAsync(adminA.GetAsync<MonitorSummary>("/api/security/monitor/summary?days=7"));
        Assert.DoesNotContain(summaryA.TopIps, i => i.IpAddress == ip);
        Assert.Equal(HttpStatusCode.NotFound, (await adminA.PostAsync<bool>($"/api/security/monitor/alerts/{spray.Id}/acknowledge", new { note = "x" })).Status);
    }

    [Fact]
    public async Task Success_after_failures_and_a_new_device_on_an_unknown_network_are_flagged_without_blocking()
    {
        var (adminB, tenantB, _) = await IdentityKit.NewTenantAsync(f);
        var user = await TestData.CreateUserAsync(f, adminB, "kt", [("ACCOUNTANT", "TENANT", null)]);

        // usual place: first sign-in ever (nothing to compare with) then a second one from the same network
        var office = FromIp(f, "198.51.100.10");
        IdentityKit.Use(office, await office.OkAsync(IdentityKit.PasswordLoginAsync(office, tenantB, user.UserName)));
        var office2 = FromIp(f, "198.51.100.25");
        await office2.OkAsync(IdentityKit.PasswordLoginAsync(office2, tenantB, user.UserName));
        Assert.Empty((await AlertsAsync(adminB)).Where(a => a.UserId == user.Id && a.AlertType is "UNUSUAL_SIGN_IN" or "SUCCESS_AFTER_FAILURES"));

        // three wrong passwords from elsewhere, then the right one from yet another network on a new device
        for (var i = 0; i < 3; i++) await FailAsync(tenantB, user.UserName, "192.0.2.50");
        var elsewhere = FromIp(f, "203.0.113.200");
        var ok = await IdentityKit.PasswordLoginAsync(elsewhere, tenantB, user.UserName);
        Assert.Equal(HttpStatusCode.OK, ok.Status); // detection never blocks a sign-in

        var mine = (await AlertsAsync(adminB)).Where(a => a.UserId == user.Id).ToList();
        var saf = Assert.Single(mine, a => a.AlertType == "SUCCESS_AFTER_FAILURES");
        Assert.Equal("HIGH", saf.Severity); // the failures came from a different address than the success
        var unusual = Assert.Single(mine, a => a.AlertType == "UNUSUAL_SIGN_IN");
        Assert.Contains("203.0.113.0/24", unusual.Detail);

        // the next ordinary sign-in from the office raises nothing new
        await office.OkAsync(IdentityKit.PasswordLoginAsync(office, tenantB, user.UserName));
        Assert.Equal(mine.Count, (await AlertsAsync(adminB)).Count(a => a.UserId == user.Id));
    }

    [Fact]
    public async Task Bulk_exports_are_recorded_and_an_unusual_volume_raises_an_alert()
    {
        var (adminB, _, tenantIdB) = await IdentityKit.NewTenantAsync(f);
        for (var i = 0; i < 19; i++)
            Assert.Equal(HttpStatusCode.OK, (await adminB.Http.GetAsync("/api/partners/export")).StatusCode);
        Assert.Empty(await AlertsAsync(adminB, "&alertType=MASS_EXPORT"));
        Assert.Equal(HttpStatusCode.OK, (await adminB.Http.GetAsync("/api/projects/export")).StatusCode);

        var events = await adminB.OkAsync(adminB.GetAsync<PagedResult<TenantEventView>>("/api/security/monitor/events?eventType=DATA_EXPORT&pageSize=100"));
        Assert.Equal(20, events.Total);
        Assert.Contains(events.Items, e => e.Resource == "partners.xlsx" && e.Detail == "rows:0");
        Assert.Contains(events.Items, e => e.Resource == "projects.xlsx");
        var alert = Assert.Single(await AlertsAsync(adminB, "&alertType=MASS_EXPORT"));
        Assert.Equal("MEDIUM", alert.Severity);
        Assert.Contains("projects.xlsx", alert.Detail);
        Assert.Equal(1, await IdentityKit.ScalarAsync<int>(f, "SELECT COUNT(*) FROM sec.SecurityAlert WHERE TenantId = @tenantIdB", new { tenantIdB }));
    }

    [Fact]
    public async Task Granting_sensitive_permissions_alerts_the_other_responders_while_ordinary_roles_are_only_recorded()
    {
        var (adminB, _, tenantIdB) = await IdentityKit.NewTenantAsync(f);
        // a second responder: another tenant administrator
        var second = await TestData.CreateUserAsync(f, adminB, "sec", []);
        using (var db = f.OpenDb()) await db.ExecuteAsync("UPDATE core.AppUser SET IsTenantAdmin = 1 WHERE Id = @Id", new { second.Id });
        var before = await SecurityNotificationsAsync(second.Id);

        var storekeeper = await TestData.CreateUserAsync(f, adminB, "kho", [("WAREHOUSE", "TENANT", null)]);
        var director = await TestData.CreateUserAsync(f, adminB, "gd", [("DIRECTOR", "TENANT", null)]); // DIRECTOR includes sec.monitor.view

        var privilege = (await AlertsAsync(adminB, "&alertType=PRIVILEGE_CHANGE")).ToList();
        var forDirector = Assert.Single(privilege, a => a.UserId == director.Id);
        Assert.Contains("sec.monitor.view", forDirector.Detail);
        Assert.DoesNotContain(privilege, a => a.UserId == storekeeper.Id);
        // the second administrator is told; the one who made the change is not notified about their own action
        Assert.True(await SecurityNotificationsAsync(second.Id) > before);

        var granted = await adminB.OkAsync(adminB.GetAsync<PagedResult<TenantEventView>>("/api/security/monitor/events?eventType=PRIVILEGE_GRANTED&pageSize=50"));
        Assert.Contains(granted.Items, e => e.UserId == storekeeper.Id && e.RiskLevel == "LOW");
        Assert.Contains(granted.Items, e => e.UserId == director.Id && e.RiskLevel == "MEDIUM");
    }

    [Fact]
    public async Task Monitoring_needs_view_permission_and_handling_alerts_needs_incident_permission()
    {
        var (adminB, tenantB, _) = await IdentityKit.NewTenantAsync(f);
        var viewer = await IdentityKit.SignInAsync(f, tenantB, (await TestData.CreateUserAsync(f, adminB, "gd", [("DIRECTOR", "TENANT", null)])).UserName);
        var outsider = await IdentityKit.SignInAsync(f, tenantB, (await TestData.CreateUserAsync(f, adminB, "kho", [("WAREHOUSE", "TENANT", null)])).UserName);
        for (var i = 0; i < 5; i++) await FailAsync(tenantB, $"x{i}", "203.0.113.5");
        var alert = Assert.Single(await AlertsAsync(adminB, "&alertType=PASSWORD_SPRAY"));

        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync<MonitorSummary>("/api/security/monitor/summary")).Status);
        Assert.Contains(await AlertsAsync(viewer), a => a.Id == alert.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<bool>($"/api/security/monitor/alerts/{alert.Id}/acknowledge", new { note = "đã thấy" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<object>("/api/security/monitor/incidents",
            new { title = "Thử tạo sự cố", severity = "LOW", category = "OTHER" })).Status);
        foreach (var url in new[] { "/api/security/monitor/summary", "/api/security/monitor/events", "/api/security/monitor/alerts", "/api/security/monitor/incidents" })
            Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync<object>(url)).Status);

        await adminB.OkAsync(adminB.PostAsync<bool>($"/api/security/monitor/alerts/{alert.Id}/acknowledge", new { note = "Đang kiểm tra nguồn IP" }));
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await adminB.PostAsync<bool>($"/api/security/monitor/alerts/{alert.Id}/acknowledge", new { note = "lần 2" })).Status);
        var noNote = await adminB.PostAsync<bool>($"/api/security/monitor/alerts/{alert.Id}/resolve", new { note = " " });
        Assert.Equal(HttpStatusCode.BadRequest, noNote.Status);
        await adminB.OkAsync(adminB.PostAsync<bool>($"/api/security/monitor/alerts/{alert.Id}/resolve", new { note = "IP quét tự động, đã chặn ở tường lửa." }));
        var done = Assert.Single(await AlertsAsync(adminB, "&alertType=PASSWORD_SPRAY"));
        Assert.Equal("RESOLVED", done.Status);
        Assert.NotNull(done.AcknowledgedAt);
        Assert.NotNull(done.HandledAt);

        // once resolved, a new wave opens a new alert instead of hiding in the closed one
        await FailAsync(tenantB, "x9", "203.0.113.5");
        Assert.Equal(2, (await AlertsAsync(adminB, "&alertType=PASSWORD_SPRAY")).Count);
    }

    [Fact]
    public async Task An_incident_runs_from_detection_through_containment_to_a_closed_post_incident_review()
    {
        var (adminB, tenantB, tenantIdB) = await IdentityKit.NewTenantAsync(f);
        var victim = await TestData.CreateUserAsync(f, adminB, "nv", [("ACCOUNTANT", "TENANT", null)]);
        var victimApi = await IdentityKit.SignInAsync(f, tenantB, victim.UserName);
        for (var i = 0; i < 5; i++) await FailAsync(tenantB, i == 0 ? victim.UserName : $"y{i}", "203.0.113.9");
        var alert = Assert.Single(await AlertsAsync(adminB, "&alertType=PASSWORD_SPRAY"));

        var bad = await adminB.PostAsync<IncidentDetail>("/api/security/monitor/incidents", new { title = "x", severity = "SEVERE", category = "NOPE" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.Status);
        Assert.True(bad.Error!.Details!.ContainsKey("title") && bad.Error.Details.ContainsKey("severity") && bad.Error.Details.ContainsKey("category"));

        var created = await adminB.OkAsync(adminB.PostAsync<IncidentDetail>("/api/security/monitor/incidents", new
        {
            title = "Dò mật khẩu hàng loạt vào tài khoản kế toán", severity = "HIGH", category = "BRUTE_FORCE",
            summary = "Cảnh báo dò mật khẩu từ 203.0.113.9", alertIds = new[] { alert.Id },
        }));
        var id = created.Incident.Id;
        Assert.Matches(@"^SC-\d{4}-0001$", created.Incident.IncidentNo);
        Assert.Equal("OPEN", created.Incident.Status);
        Assert.Equal(alert.CreatedAt, created.Incident.DetectedAt, TimeSpan.FromSeconds(1));
        var linked = Assert.Single(created.Alerts);
        Assert.Equal("ACKNOWLEDGED", linked.Status);
        Assert.Equal(created.Incident.IncidentNo, linked.IncidentNo);
        Assert.Equal(new[] { "CONTAINED", "RESOLVED" }, created.AllowedTransitions);

        // an alert belongs to one incident only
        Assert.Equal(HttpStatusCode.BadRequest, (await adminB.PostAsync<IncidentDetail>("/api/security/monitor/incidents",
            new { title = "Sự cố trùng cảnh báo", severity = "LOW", category = "OTHER", alertIds = new[] { alert.Id } })).Status);
        // order of the life cycle is enforced; every step needs its record
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await adminB.PostAsync<IncidentDetail>($"/api/security/monitor/incidents/{id}/status",
            new { status = "CLOSED", rootCause = "a", lessonsLearned = "b", resolution = "c" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await adminB.PostAsync<IncidentDetail>($"/api/security/monitor/incidents/{id}/status", new { status = "CONTAINED" })).Status);

        // containment is a person's decision, with a reason, through the existing administration path
        Assert.Equal(HttpStatusCode.BadRequest, (await adminB.PostAsync<IncidentDetail>($"/api/security/monitor/incidents/{id}/contain",
            new { action = "REVOKE_SESSIONS", userId = victim.Id, reason = "" })).Status);
        Assert.Equal(HttpStatusCode.OK, (await victimApi.GetAsync<object>("/api/auth/me")).Status);
        var contained = await adminB.OkAsync(adminB.PostAsync<IncidentDetail>($"/api/security/monitor/incidents/{id}/contain",
            new { action = "REVOKE_SESSIONS", userId = victim.Id, reason = "Tài khoản bị dò mật khẩu, buộc đăng nhập lại" }));
        Assert.Equal(HttpStatusCode.Unauthorized, (await victimApi.GetAsync<object>("/api/auth/me")).Status);
        var step = Assert.Single(contained.Timeline, l => l.Action == "CONTAIN_REVOKE_SESSIONS");
        Assert.Equal(victim.UserName, step.TargetUserName);
        // the responder cannot use containment on their own account
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await adminB.PostAsync<IncidentDetail>($"/api/security/monitor/incidents/{id}/contain",
            new { action = "REVOKE_SESSIONS", userId = await AdminIdAsync(tenantIdB), reason = "thử tự thu hồi" })).Status);

        await adminB.OkAsync(adminB.PostAsync<IncidentDetail>($"/api/security/monitor/incidents/{id}/status",
            new { status = "CONTAINED", note = "Đã thu hồi phiên, chặn IP ở tường lửa" }));
        await adminB.OkAsync(adminB.PostAsync<IncidentDetail>($"/api/security/monitor/incidents/{id}/notes", new { note = "Người dùng xác nhận không lộ mật khẩu." }));
        Assert.Equal(HttpStatusCode.BadRequest, (await adminB.PostAsync<IncidentDetail>($"/api/security/monitor/incidents/{id}/status", new { status = "RESOLVED" })).Status);
        var resolved = await adminB.OkAsync(adminB.PostAsync<IncidentDetail>($"/api/security/monitor/incidents/{id}/status",
            new { status = "RESOLVED", resolution = "Không có đăng nhập trái phép; IP đã bị chặn." }));
        Assert.All(resolved.Alerts, a => Assert.Equal("RESOLVED", a.Status));

        var noReview = await adminB.PostAsync<IncidentDetail>($"/api/security/monitor/incidents/{id}/status", new { status = "CLOSED" });
        Assert.Equal(HttpStatusCode.BadRequest, noReview.Status);
        Assert.True(noReview.Error!.Details!.ContainsKey("rootCause") && noReview.Error.Details.ContainsKey("lessonsLearned"));
        var closed = await adminB.OkAsync(adminB.PostAsync<IncidentDetail>($"/api/security/monitor/incidents/{id}/status", new
        {
            status = "CLOSED", rootCause = "Mật khẩu yếu, chưa bật xác thực hai lớp cho phòng kế toán.",
            lessonsLearned = "Bật MFA bắt buộc cho nhóm tài chính; giới hạn IP văn phòng.",
        }));
        Assert.Equal("CLOSED", closed.Incident.Status);
        Assert.Empty(closed.AllowedTransitions);
        Assert.Equal(new[] { "CREATED", "LINK_ALERT", "CONTAIN_REVOKE_SESSIONS", "STATUS", "NOTE", "STATUS", "STATUS" }, closed.Timeline.Select(l => l.Action));
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await adminB.PostAsync<IncidentDetail>($"/api/security/monitor/incidents/{id}/notes", new { note = "sau khi đóng" })).Status);

        // tenant A: not listed, not readable, not changeable
        var adminA = await f.LoginAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await adminA.GetAsync<IncidentDetail>($"/api/security/monitor/incidents/{id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await adminA.PostAsync<IncidentDetail>($"/api/security/monitor/incidents/{id}/notes", new { note = "xâm nhập" })).Status);
        var listA = await adminA.OkAsync(adminA.GetAsync<PagedResult<IncidentRow>>("/api/security/monitor/incidents?pageSize=200"));
        Assert.DoesNotContain(listA.Items, i => i.Id == id);
        // tenant A cannot attach B's alert to its own incident
        Assert.Equal(HttpStatusCode.BadRequest, (await adminA.PostAsync<IncidentDetail>("/api/security/monitor/incidents",
            new { title = "Sự cố tenant A", severity = "LOW", category = "OTHER", alertIds = new[] { alert.Id } })).Status);

        // the timeline is append-only for the application account
        await using var runtime = new SqlConnection(new SqlConnectionStringBuilder(f.RuntimeConnectionString) { Pooling = false }.ConnectionString);
        await runtime.OpenAsync();
        var e = await Assert.ThrowsAsync<SqlException>(() => runtime.ExecuteAsync("UPDATE sec.SecurityIncidentLog SET Note = N'sửa' WHERE IncidentId = @id", new { id }));
        Assert.Equal(229, e.Number);
        e = await Assert.ThrowsAsync<SqlException>(() => runtime.ExecuteAsync("DELETE sec.SecurityIncidentLog WHERE IncidentId = @id", new { id }));
        Assert.Equal(229, e.Number);
    }

    [Fact]
    public async Task Events_are_filtered_and_paged_inside_the_tenant()
    {
        var (adminB, tenantB, _) = await IdentityKit.NewTenantAsync(f);
        for (var i = 0; i < 3; i++) await FailAsync(tenantB, "ai-do", "192.0.2.77");
        var failed = await adminB.OkAsync(adminB.GetAsync<PagedResult<TenantEventView>>("/api/security/monitor/events?eventType=login_failed&ip=192.0.2.77&pageSize=2"));
        Assert.Equal(3, failed.Total);
        Assert.Equal(2, failed.Items.Count);
        Assert.All(failed.Items, e => Assert.Equal("LOGIN_FAILED", e.EventType));
        var page2 = await adminB.OkAsync(adminB.GetAsync<PagedResult<TenantEventView>>("/api/security/monitor/events?eventType=LOGIN_FAILED&ip=192.0.2.77&pageSize=2&page=2"));
        Assert.Single(page2.Items);
        var adminA = await f.LoginAsync();
        var a = await adminA.OkAsync(adminA.GetAsync<PagedResult<TenantEventView>>("/api/security/monitor/events?ip=192.0.2.77"));
        Assert.Equal(0, a.Total);
    }
}
