using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Security;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Export Security Pipeline (V091, spec "PHẦN N" §39, §41, §42, §44 items 3/4/9/11–14): defaults keep today's behaviour, deny / allow by role, tenant
/// and classification, MFA step-up, approval through the workflow engine, row / size limits, sidecar zipping, the watermark step, the audit row
/// (hash and policy versions, never content), tenant isolation of the log, a background (system) export and signed download links.
/// Every test works in its own tenant, so its policies never touch other tests.
/// </summary>
[Collection("api")]
public class ExportSecurityTests(ConbaseFactory f)
{
    private const string AuditExport = "/api/security/exports/audit/export";

    private sealed record AuditRowDb(long Id, long TenantId, long? UserId, string ActorType, string? ActorDetail, string Module, string DocumentType,
        string ExportFormat, string Purpose, string Classification, string FileName, string Result, string? ReasonCode, long? ExportPolicyId,
        int? ExportPolicyVersion, long? WatermarkPolicyId, int? WatermarkPolicyVersion, bool Watermarked, int? RowCountValue, long? FileSize,
        string? FileSha256, long? ApprovalRequestId, string? Notes, string? IpAddress);

    private async Task<List<AuditRowDb>> AuditRowsAsync(long tenantId)
    {
        await using var db = f.OpenDb();
        return (await db.QueryAsync<AuditRowDb>("""
            SELECT Id, TenantId, UserId, ActorType, ActorDetail, Module, DocumentType, ExportFormat, Purpose, Classification, FileName, Result, ReasonCode,
                   ExportPolicyId, ExportPolicyVersion, WatermarkPolicyId, WatermarkPolicyVersion, Watermarked, RowCountValue, FileSize, FileSha256,
                   ApprovalRequestId, Notes, IpAddress
            FROM sec.ExportAuditLog WHERE TenantId = @tenantId ORDER BY Id
            """, new { tenantId })).ToList();
    }

    private static async Task<(HttpStatusCode Status, byte[] Body, HttpResponseMessage Res)> GetFileAsync(ApiClient api, string url)
    {
        var res = await api.Http.GetAsync(url);
        return (res.StatusCode, await res.Content.ReadAsByteArrayAsync(), res);
    }

    private static async Task<ErrorBody> ErrorAsync(ApiClient api, string url, HttpStatusCode expected)
    {
        var r = await api.GetAsync<object>(url);
        Assert.True(r.Status == expected, $"expected {(int)expected} but got {(int)r.Status}: {r.Body}");
        return r.Error!;
    }

    private static Task<ExportPolicyDto> PolicyAsync(ApiClient admin, object body) =>
        admin.OkAsync(admin.PostAsync<ExportPolicyDto>("/api/security/exports/policies", body));

    /// <summary>A role holding only sec.export.audit, so a plain user can run the export-log export.</summary>
    private static async Task<long> AuditRoleAsync(ApiClient admin) =>
        (await admin.OkAsync(admin.PostAsync<RoleDetail>("/api/admin/roles", new
        {
            roleCode = TestData.Unique("EXPAUD"), roleName = "Xem lịch sử xuất", description = (string?)null, permissions = new[] { Permissions.Security.ExportAudit },
        }))).Id;

    private async Task<(UserDetail User, ApiClient Api)> UserAsync(ApiClient admin, string tenantCode, long auditRoleId, params string[] templateRoles)
    {
        var u = await TestData.CreateUserAsync(f, admin, "exp", templateRoles.Select(r => (r, "TENANT", (long?)null)).ToArray());
        await admin.OkAsync(admin.PostAsync<RoleAssignmentDto>($"/api/admin/users/{u.Id}/roles", new { roleId = auditRoleId, scopeType = "TENANT" }));
        return (u, await f.LoginAsync(u.UserName, TestData.Password, tenantCode));
    }

    [Fact]
    public void The_real_pipeline_replaces_the_pass_through_default()
    {
        // the test host wraps the registered pipeline in RecordingExportPipeline (ExportRecorder.Decorate); the registration itself is the real one
        var services = new ServiceCollection();
        Conbase.Application.DependencyInjection.AddConbaseApplication(services);
        var d = services.Last(x => x.ServiceType == typeof(IExportSecurityPipeline));
        Assert.NotNull(d.ImplementationFactory);
        Assert.Contains(services, x => x.ServiceType == typeof(ExportSecurityPipeline));
        Assert.DoesNotContain(services, x => x.ServiceType == typeof(IExportSecurityPipeline) && x.ImplementationType == typeof(PassThroughExportPipeline));
        using var scope = f.Services.CreateScope();
        Assert.IsType<ExportSecurityPipeline>(scope.ServiceProvider.GetRequiredService<ExportSecurityPipeline>());
    }

    [Fact]
    public async Task Defaults_allow_and_every_export_is_audited_with_hash_but_never_content()
    {
        var (admin, _, tenantId) = await IdentityKit.NewTenantAsync(f);
        var (status, body, res) = await GetFileAsync(admin, AuditExport + "?format=xlsx");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("CONFIDENTIAL", res.Headers.GetValues("X-Export-Classification").Single());
        Assert.Equal("false", res.Headers.GetValues("X-Export-Watermarked").Single()); // no watermark service configured in this branch → none applied
        var auditId = long.Parse(res.Headers.GetValues("X-Export-Audit-Id").Single());

        var row = Assert.Single(await AuditRowsAsync(tenantId));
        Assert.Equal(auditId, row.Id);
        Assert.Equal(("SUCCESS", "USER", "SECURITY", "EXPORT_AUDIT_LOG", "XLSX", "EXPORT"), (row.Result, row.ActorType, row.Module, row.DocumentType, row.ExportFormat, row.Purpose));
        Assert.Equal(Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant(), row.FileSha256);
        Assert.Equal(body.LongLength, row.FileSize);
        Assert.Equal(0, row.RowCountValue);
        Assert.Null(row.ExportPolicyId);
        Assert.EndsWith(".xlsx", row.FileName);

        // the log has no column able to hold document content
        await using var db = f.OpenDb();
        var columns = (await db.QueryAsync<string>("SELECT name FROM sys.columns WHERE object_id = OBJECT_ID(N'sec.ExportAuditLog')")).ToList();
        Assert.DoesNotContain(columns, c => c.Contains("Content", StringComparison.OrdinalIgnoreCase) || c.Contains("Body", StringComparison.OrdinalIgnoreCase)
                                            || c.Contains("Data", StringComparison.OrdinalIgnoreCase));
        // the runtime login cannot rewrite history
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("""
            SELECT COUNT(*) FROM sys.database_permissions WHERE major_id = OBJECT_ID(N'sec.ExportAuditLog') AND state_desc = N'DENY' AND permission_name = N'DELETE'
            """));
        // the existing DATA_EXPORT security event is still written (mass-export detection keeps working)
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sec.SecurityEvent WHERE TenantId = @tenantId AND EventType = N'DATA_EXPORT'", new { tenantId }) >= 1);

        // the export of the log appears in the log itself, readable through the API with its statistics
        var list = await admin.OkAsync(admin.GetAsync<PagedResult<ExportAuditRow>>("/api/security/exports/audit?module=SECURITY"));
        Assert.Equal(1, list.Total);
        var stats = await admin.OkAsync(admin.GetAsync<ExportAuditStats>("/api/security/exports/audit/stats"));
        Assert.Equal((1, 1, 0), (stats.Total, stats.Success, stats.Denied));
        Assert.Equal("XLSX", Assert.Single(stats.ByFormat).Key);
    }

    [Fact]
    public async Task Deny_and_allow_by_role_classification_and_format_and_tenants_are_isolated()
    {
        var (a, codeA, tenantA) = await IdentityKit.NewTenantAsync(f);
        var (b, _, tenantB) = await IdentityKit.NewTenantAsync(f);
        var auditRole = await AuditRoleAsync(a);
        var (viewer, viewerApi) = await UserAsync(a, codeA, auditRole, "VIEWER");
        var (_, plainApi) = await UserAsync(a, codeA, auditRole);
        var viewerRoleId = await TestData.RoleIdAsync(a, "VIEWER");

        // §44.4: role VIEWER may not export from SECURITY; others may
        var deny = await PolicyAsync(a, new { policyName = "Chỉ xem không được xuất", policyAction = "DENY", roleId = viewerRoleId, module = "SECURITY", isActive = true });
        var refused = await ErrorAsync(viewerApi, AuditExport + "?format=xlsx", HttpStatusCode.Forbidden);
        Assert.Equal("EXPORT_DENIED", refused.Code);
        Assert.Equal(HttpStatusCode.OK, (await GetFileAsync(plainApi, AuditExport + "?format=xlsx")).Status);

        // a more specific ALLOW (role + format) opens CSV for that role; XLSX stays denied (§44.9 CSV handled by its own policy)
        await PolicyAsync(a, new { policyName = "Chỉ xem được xuất CSV", policyAction = "ALLOW", roleId = viewerRoleId, module = "SECURITY", exportFormat = "CSV", isActive = true });
        var csv = await GetFileAsync(viewerApi, AuditExport + "?format=csv");
        Assert.Equal(HttpStatusCode.OK, csv.Status);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, csv.Body[..3]); // a plain CSV: no watermark line was added to it
        Assert.Equal(HttpStatusCode.Forbidden, (await GetFileAsync(viewerApi, AuditExport + "?format=xlsx")).Status);

        // §44.12: no permission → no export, before the pipeline even runs
        var nobody = await TestData.CreateUserAsync(f, a, "nop", [("VIEWER", "TENANT", null)]);
        var nobodyApi = await f.LoginAsync(nobody.UserName, TestData.Password, codeA);
        Assert.Equal("FORBIDDEN", (await ErrorAsync(nobodyApi, AuditExport, HttpStatusCode.Forbidden)).Code);

        // classification: the tenant marks the log HIGHLY_CONFIDENTIAL and denies CSV at that level
        await a.OkAsync(a.PostAsync<ClassificationRuleDto>("/api/security/exports/classifications",
            new { module = "security", documentType = "export_audit_log", classification = "HIGHLY_CONFIDENTIAL", isActive = true }));
        await PolicyAsync(a, new { policyName = "Tuyệt mật không xuất CSV", policyAction = "DENY", classification = "HIGHLY_CONFIDENTIAL", exportFormat = "CSV", isActive = true });
        Assert.Equal("EXPORT_DENIED", (await ErrorAsync(plainApi, AuditExport + "?format=csv", HttpStatusCode.Forbidden)).Code);
        var xlsx = await GetFileAsync(plainApi, AuditExport + "?format=xlsx");
        Assert.Equal("HIGHLY_CONFIDENTIAL", xlsx.Res.Headers.GetValues("X-Export-Classification").Single());
        var pre = await plainApi.OkAsync(plainApi.GetAsync<ExportPreflight>("/api/security/exports/preflight?module=SECURITY&documentType=EXPORT_AUDIT_LOG&format=CSV"));
        Assert.Equal((false, "HIGHLY_CONFIDENTIAL"), (pre.Allowed, pre.Classification));
        Assert.NotNull(pre.Warning);
        Assert.NotNull(pre.DenyMessage);

        // §44.3: tenant B has none of A's policies – the same export is allowed there
        Assert.Equal(HttpStatusCode.OK, (await GetFileAsync(b, AuditExport + "?format=csv")).Status);
        var preB = await b.OkAsync(b.GetAsync<ExportPreflight>("/api/security/exports/preflight?module=SECURITY&documentType=EXPORT_AUDIT_LOG&format=CSV"));
        Assert.Equal((true, "INTERNAL"), (preB.Allowed, preB.Classification));

        // audit rows: the refusal names the deciding policy and its version; §44.13 each tenant sees only its own log
        var rowsA = await AuditRowsAsync(tenantA);
        var denied = rowsA.First(r => r.Result == "DENIED");
        Assert.Equal((viewer.Id, "EXPORT_DENIED", deny.Id, 1), (denied.UserId!.Value, denied.ReasonCode!, denied.ExportPolicyId!.Value, denied.ExportPolicyVersion!.Value));
        Assert.Null(denied.FileSha256);
        var logB = await b.OkAsync(b.GetAsync<PagedResult<ExportAuditRow>>("/api/security/exports/audit?pageSize=200"));
        Assert.All(logB.Items, r => Assert.DoesNotContain(rowsA, x => x.Id == r.Id));
        Assert.Single(await AuditRowsAsync(tenantB));
        // the catalog offers the tenant's own roles only (policy managers need no core.role.view)
        var catA = await a.OkAsync(a.GetAsync<ExportPolicyOptions>("/api/security/exports/catalog"));
        Assert.Contains(catA.Roles, r => r.Id == viewerRoleId);
        Assert.Contains(catA.Modules, m => m.Module == "SECURITY" && m.DocumentTypes.Contains("EXPORT_AUDIT_LOG"));
        Assert.DoesNotContain((await b.OkAsync(b.GetAsync<ExportPolicyOptions>("/api/security/exports/catalog"))).Roles, r => r.Id == viewerRoleId);
        // B sees nothing of A's policies and cannot change them (404, no existence leak)
        Assert.Empty(await b.OkAsync(b.GetAsync<List<PolicyChangeDto>>($"/api/security/exports/policies/{deny.Id}/history")));
        Assert.DoesNotContain(await b.OkAsync(b.GetAsync<List<ExportPolicyDto>>("/api/security/exports/policies")), x => x.Id == deny.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await b.PutAsync<object>($"/api/security/exports/policies/{deny.Id}",
            new { policyName = "x", policyAction = "ALLOW", isActive = true })).Status);
    }

    [Fact]
    public async Task Mfa_required_is_met_only_by_a_second_factor_step_up()
    {
        var (admin, code, tenantId) = await IdentityKit.NewTenantAsync(f);
        var auditRole = await AuditRoleAsync(admin);
        var (user, api) = await UserAsync(admin, code, auditRole);
        var (secret, _) = await IdentityKit.EnableTotpAsync(api);
        var mfa = await PolicyAsync(admin, new { policyName = "Xuất lịch sử phải MFA", policyAction = "REQUIRE_MFA", module = "SECURITY", isActive = true });

        Assert.Equal("EXPORT_MFA_REQUIRED", (await ErrorAsync(api, AuditExport, HttpStatusCode.UnprocessableEntity)).Code);
        var pre = await api.OkAsync(api.GetAsync<ExportPreflight>("/api/security/exports/preflight?module=SECURITY&documentType=EXPORT_AUDIT_LOG&format=XLSX"));
        Assert.Equal((true, true, false), (pre.Allowed, pre.RequiresMfa, pre.MfaSatisfied));

        // a password step-up is a re-authentication, not a second factor
        await api.OkAsync(api.PostAsync<object>("/api/security/step-up", new { password = TestData.Password }));
        Assert.Equal("EXPORT_MFA_REQUIRED", (await ErrorAsync(api, AuditExport, HttpStatusCode.UnprocessableEntity)).Code);

        await api.OkAsync(api.PostAsync<object>("/api/security/step-up", new { code = await IdentityKit.FreshTotpAsync(f, user.Id, secret) }));
        Assert.Equal(HttpStatusCode.OK, (await GetFileAsync(api, AuditExport)).Status);
        Assert.True((await api.OkAsync(api.GetAsync<ExportPreflight>(
            "/api/security/exports/preflight?module=SECURITY&documentType=EXPORT_AUDIT_LOG&format=XLSX"))).MfaSatisfied);

        // expired step-up → required again
        await IdentityKit.ExpireStepUpAsync(f, user.Id);
        Assert.Equal("EXPORT_MFA_REQUIRED", (await ErrorAsync(api, AuditExport, HttpStatusCode.UnprocessableEntity)).Code);

        var rows = await AuditRowsAsync(tenantId);
        Assert.Equal(["DENIED", "DENIED", "SUCCESS", "DENIED"], rows.Select(r => r.Result).ToArray());
        Assert.All(rows, r => Assert.Equal(mfa.Id, r.ExportPolicyId));
        Assert.All(rows.Where(r => r.Result == "DENIED"), r => Assert.Equal("EXPORT_MFA_REQUIRED", r.ReasonCode));
    }

    [Fact]
    public async Task Approval_goes_through_the_workflow_engine_and_grants_one_download()
    {
        var (admin, code, tenantId) = await IdentityKit.NewTenantAsync(f);
        var auditRole = await AuditRoleAsync(admin);
        var (requester, api) = await UserAsync(admin, code, auditRole);
        var director = await TestData.CreateUserAsync(f, admin, "dir", [("DIRECTOR", "TENANT", null)]);
        var directorApi = await f.LoginAsync(director.UserName, TestData.Password, code);
        var rule = await PolicyAsync(admin, new { policyName = "Lịch sử xuất cần duyệt", policyAction = "REQUIRE_APPROVAL", module = "SECURITY", isActive = true });

        var first = await ErrorAsync(api, AuditExport, HttpStatusCode.UnprocessableEntity);
        Assert.Equal("EXPORT_APPROVAL_REQUIRED", first.Code);
        var requestId = long.Parse(first.Details!["approvalRequestId"][0]);
        // asking again does not create a second request
        var again = await ErrorAsync(api, AuditExport, HttpStatusCode.UnprocessableEntity);
        Assert.Equal(requestId.ToString(), again.Details!["approvalRequestId"][0]);

        var mine = await api.OkAsync(api.GetAsync<PagedResult<ExportApprovalRow>>("/api/security/exports/approvals"));
        var req = Assert.Single(mine.Items);
        Assert.Equal(("PENDING", "SECURITY", "XLSX"), (req.Status, req.Module, req.ExportFormat));
        var instanceId = req.WorkflowInstanceId!.Value;

        // the requester cannot approve; the director (default EXPORT_REQUEST workflow, step "Ban lãnh đạo") does, in the approval inbox
        var tasks = await api.OkAsync(api.GetAsync<PagedResult<TaskListItem>>("/api/workflow/tasks?pageSize=200"));
        Assert.DoesNotContain(tasks.Items, t => t.InstanceId == instanceId);
        await Commercial.ApproveAsync(directorApi, instanceId);
        var detail = await api.OkAsync(api.GetAsync<InstanceDetail>($"/api/workflow/instances/{instanceId}"));
        Assert.Equal(("APPROVED", DocumentTypes.ExportRequest), (detail.Status, detail.DocumentType));

        // one download within the grant…
        var (status, body, _) = await GetFileAsync(api, AuditExport);
        Assert.Equal(HttpStatusCode.OK, status);
        // …then a new request is needed
        var third = await ErrorAsync(api, AuditExport, HttpStatusCode.UnprocessableEntity);
        Assert.NotEqual(requestId.ToString(), third.Details!["approvalRequestId"][0]);

        // another format is another scope: not covered by the grant
        var csv = await ErrorAsync(api, AuditExport + "?format=csv", HttpStatusCode.UnprocessableEntity);
        Assert.Equal("EXPORT_APPROVAL_REQUIRED", csv.Code);

        var all = await admin.OkAsync(admin.GetAsync<PagedResult<ExportApprovalRow>>("/api/security/exports/approvals?box=all"));
        var granted = all.Items.Single(x => x.Id == requestId);
        Assert.Equal("APPROVED", granted.Status);
        Assert.NotNull(granted.UsedAt);
        Assert.True(granted.ExpiresAt > DateTime.UtcNow);
        Assert.Equal(HttpStatusCode.OK, (await api.GetAsync<object>("/api/security/exports/approvals?box=all")).Status); // holds sec.export.audit
        var director403 = await directorApi.GetAsync<object>("/api/security/exports/approvals?box=all");
        Assert.Equal(HttpStatusCode.Forbidden, director403.Status);

        var rows = await AuditRowsAsync(tenantId);
        Assert.Equal(["PENDING_APPROVAL", "PENDING_APPROVAL", "SUCCESS", "PENDING_APPROVAL", "PENDING_APPROVAL"], rows.Select(r => r.Result).ToArray());
        var ok = rows.Single(r => r.Result == "SUCCESS");
        Assert.Equal((requestId, "APPROVAL_GRANT", rule.Id, requester.Id), (ok.ApprovalRequestId!.Value, ok.ReasonCode!, ok.ExportPolicyId!.Value, ok.UserId!.Value));
        Assert.Equal(Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant(), ok.FileSha256);

        // rejecting the pending request closes it and tells the requester
        var pendingInstance = (await api.OkAsync(api.GetAsync<PagedResult<ExportApprovalRow>>("/api/security/exports/approvals")))
            .Items.First(x => x.Status == "PENDING" && x.ExportFormat == "XLSX").WorkflowInstanceId!.Value;
        var dTasks = await directorApi.OkAsync(directorApi.GetAsync<PagedResult<TaskListItem>>("/api/workflow/tasks?pageSize=200"));
        var task = dTasks.Items.Single(t => t.InstanceId == pendingInstance);
        await directorApi.OkAsync(directorApi.PostAsync<InstanceDetail>($"/api/workflow/tasks/{task.TaskId}/act", new { action = "REJECT", comment = "Không cần thiết" }));
        Assert.Contains((await api.OkAsync(api.GetAsync<PagedResult<ExportApprovalRow>>("/api/security/exports/approvals"))).Items,
            x => x.WorkflowInstanceId == pendingInstance && x.Status == "REJECTED");
        await using var db = f.OpenDb();
        Assert.True(await db.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.Notification WHERE UserId = @u AND EntityName = N'sec.ExportApprovalRequest' AND Title LIKE N'%bị từ chối%'",
            new { u = requester.Id }) == 1);
    }

    [Fact]
    public async Task Row_and_size_limits_refuse_with_their_own_codes()
    {
        var (admin, _, tenantId) = await IdentityKit.NewTenantAsync(f);
        // two successful exports first, so the log has two rows to export
        Assert.Equal(HttpStatusCode.OK, (await GetFileAsync(admin, AuditExport)).Status);
        Assert.Equal(HttpStatusCode.OK, (await GetFileAsync(admin, AuditExport)).Status);
        var rows = await PolicyAsync(admin, new { policyName = "Tối đa 1 dòng", policyAction = "MAX_ROWS", module = "SECURITY", limitValue = 1, isActive = true });
        var e = await ErrorAsync(admin, AuditExport, HttpStatusCode.UnprocessableEntity);
        Assert.Equal("EXPORT_TOO_MANY_ROWS", e.Code);
        await admin.OkAsync(admin.DeleteAsync<bool>($"/api/security/exports/policies/{rows.Id}?rowVersion={Uri.EscapeDataString(rows.RowVersion)}"));

        var size = await PolicyAsync(admin, new { policyName = "Tối đa 100 byte", policyAction = "MAX_FILE_SIZE", limitValue = 100, isActive = true });
        Assert.Equal("EXPORT_TOO_LARGE", (await ErrorAsync(admin, AuditExport, HttpStatusCode.UnprocessableEntity)).Code);
        var pre = await admin.OkAsync(admin.GetAsync<ExportPreflight>("/api/security/exports/preflight?module=SECURITY&documentType=EXPORT_AUDIT_LOG&format=XLSX"));
        Assert.Equal(100, pre.MaxFileSize);

        var log = await AuditRowsAsync(tenantId);
        Assert.Equal(["SUCCESS", "SUCCESS", "DENIED", "DENIED"], log.Select(r => r.Result).ToArray());
        Assert.Equal(("EXPORT_TOO_MANY_ROWS", rows.Id, 1), (log[2].ReasonCode!, log[2].ExportPolicyId!.Value, log[2].ExportPolicyVersion!.Value));
        Assert.Equal(2, log[2].RowCountValue);
        Assert.Equal(("EXPORT_TOO_LARGE", size.Id), (log[3].ReasonCode!, log[3].ExportPolicyId!.Value));
        // a limit must be positive; a limit is refused on a non-limit policy by the database too
        var bad = await admin.PostAsync<object>("/api/security/exports/policies", new { policyName = "x", policyAction = "MAX_ROWS", limitValue = 0, isActive = true });
        Assert.Equal(HttpStatusCode.BadRequest, bad.Status);
    }

    [Fact]
    public async Task Policies_and_rules_are_versioned_with_history_and_concurrency()
    {
        var (admin, _, tenantId) = await IdentityKit.NewTenantAsync(f);
        var p = await PolicyAsync(admin, new { policyName = "CSV bị chặn", policyAction = "DENY", exportFormat = "CSV", isActive = true });
        var v2 = await admin.OkAsync(admin.PutAsync<ExportPolicyDto>($"/api/security/exports/policies/{p.Id}",
            new { policyName = "CSV bị chặn (tạm tắt)", policyAction = "DENY", exportFormat = "CSV", isActive = false, rowVersion = p.RowVersion }));
        Assert.Equal((2, false), (v2.VersionNo, v2.IsActive));
        var stale = await admin.PutAsync<object>($"/api/security/exports/policies/{p.Id}",
            new { policyName = "x", policyAction = "DENY", isActive = true, rowVersion = p.RowVersion });
        Assert.Equal(HttpStatusCode.Conflict, stale.Status);
        Assert.Equal(HttpStatusCode.OK, (await GetFileAsync(admin, AuditExport + "?format=csv")).Status); // inactive policy no longer applies (§44.15)
        await admin.OkAsync(admin.DeleteAsync<bool>($"/api/security/exports/policies/{p.Id}?rowVersion={Uri.EscapeDataString(v2.RowVersion)}"));
        var history = await admin.OkAsync(admin.GetAsync<List<PolicyChangeDto>>($"/api/security/exports/policies/{p.Id}/history"));
        Assert.Equal([("DELETE", 3), ("UPDATE", 2), ("CREATE", 1)], history.Select(h => (h.ChangeType, h.VersionNo)).ToArray());
        Assert.Contains("CSV bị chặn (tạm tắt)", history[1].SnapshotJson);
        Assert.DoesNotContain(await admin.OkAsync(admin.GetAsync<List<ExportPolicyDto>>("/api/security/exports/policies")), x => x.Id == p.Id);

        // a system-level rule (operator, TenantId NULL) is visible, applies, and is read-only for the tenant
        var module = TestData.Unique("ZZ");
        long systemRule;
        await using (var db = f.OpenDb())
            systemRule = await db.ExecuteScalarAsync<long>("""
                INSERT sec.DocumentClassificationRule (TenantId, Module, DocumentType, Classification) OUTPUT inserted.Id VALUES (NULL, @module, NULL, N'PUBLIC')
                """, new { module });
        try
        {
            var rules = await admin.OkAsync(admin.GetAsync<List<ClassificationRuleDto>>("/api/security/exports/classifications"));
            Assert.True(rules.Single(r => r.Id == systemRule).IsSystem);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsync<object>($"/api/security/exports/classifications/{systemRule}",
                new { module, classification = "INTERNAL", isActive = true })).Status);
            var pre = await admin.OkAsync(admin.GetAsync<ExportPreflight>($"/api/security/exports/preflight?module={module}&documentType=ANY_DOC&format=PDF"));
            Assert.Equal("PUBLIC", pre.Classification);
            // the tenant's own rule for the module wins over the system one
            var own = await admin.OkAsync(admin.PostAsync<ClassificationRuleDto>("/api/security/exports/classifications", new { module, classification = "CONFIDENTIAL", isActive = true }));
            Assert.Equal("CONFIDENTIAL", (await admin.OkAsync(admin.GetAsync<ExportPreflight>(
                $"/api/security/exports/preflight?module={module}&documentType=ANY_DOC&format=PDF"))).Classification);
            Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync<object>("/api/security/exports/classifications",
                new { module, classification = "PUBLIC", isActive = true })).Status);
            Assert.Equal(["CREATE"], (await admin.OkAsync(admin.GetAsync<List<PolicyChangeDto>>(
                $"/api/security/exports/classifications/{own.Id}/history"))).Select(h => h.ChangeType).ToArray());
        }
        finally
        {
            await using var db = f.OpenDb();
            await db.ExecuteAsync("DELETE sec.DocumentClassificationRule WHERE Id = @systemRule", new { systemRule });
        }
        // changes are in the general audit log too
        await using (var db = f.OpenDb())
            Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE TenantId = @tenantId AND EntityName = N'sec.ExportPolicy'", new { tenantId }) >= 3);
    }

    // ---- the pipeline itself, with a watermark test double --------------------------------------------------------------------------------

    private sealed class FakeMe(long tenantId, long companyId, long userId) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public long UserId => userId;
        public long TenantId => tenantId;
        public long CompanyId => companyId;
        public bool IsTenantAdmin => false;
        public string? IpAddress => "203.0.113.9";
        public string? CorrelationId => "test-export";
    }

    private sealed class RecordingWatermark(bool apply = true, Func<ExportFile, ExportFile>? transform = null) : IWatermarkService
    {
        public List<WatermarkScope> Scopes { get; } = [];
        public List<(string Format, WatermarkDecision Decision)> Applied { get; } = [];
        public Task<WatermarkDecision> ResolveAsync(WatermarkScope scope)
        {
            Scopes.Add(scope);
            return Task.FromResult(apply
                ? new WatermarkDecision(true, "CONFIDENTIAL – test", null, null, WatermarkStyle.Default, 4242, 7, 99, ["Đã gắn watermark thử."])
                : WatermarkDecision.None("Không gắn watermark."));
        }
        public ExportFile Apply(ExportFile file, string format, WatermarkDecision decision)
        {
            Applied.Add((format, decision));
            return transform?.Invoke(file) ?? file with { Content = [.. file.Content, .. "WM"u8.ToArray()] };
        }
        public Task<UiWatermark?> ForUiAsync() => Task.FromResult<UiWatermark?>(null);
    }

    private async Task<(long TenantId, long CompanyId, long UserId, ApiClient Admin)> TenantUserAsync()
    {
        var (admin, _, tenantId) = await IdentityKit.NewTenantAsync(f);
        var companyId = await TestData.CompanyIdAsync(admin);
        var u = await TestData.CreateUserAsync(f, admin, "pipe", [("VIEWER", "TENANT", null)]);
        return (tenantId, companyId, u.Id, admin);
    }

    [Fact]
    public async Task Watermark_step_gets_the_server_scope_and_its_policy_version_is_audited()
    {
        var (tenantId, companyId, userId, admin) = await TenantUserAsync();
        await admin.OkAsync(admin.PostAsync<ClassificationRuleDto>("/api/security/exports/classifications",
            new { module = "FINANCE", documentType = "CASH_VOUCHER", classification = "CONFIDENTIAL", isActive = true }));
        using var scope = f.Services.CreateScope();
        var wm = new RecordingWatermark();
        var pipeline = ActivatorUtilities.CreateInstance<ExportSecurityPipeline>(scope.ServiceProvider, new FakeMe(tenantId, companyId, userId), wm);
        var original = "%PDF-1.4 phiếu chi"u8.ToArray();
        var result = await pipeline.ExportAsync(new ExportRequest("FINANCE", "CASH_VOUCHER", ExportFormats.Pdf, "PC-0001.pdf", "PC-0001", "fin.CashVoucher", 1,
            Purpose: ExportPurposes.Print), () => Task.FromResult(new ExportFile(original, "application/pdf", "PC-0001.pdf")));

        var s = Assert.Single(wm.Scopes);
        Assert.Equal(("FINANCE", "CASH_VOUCHER", "PDF", "CONFIDENTIAL", "PRINT", "PC-0001"), (s.Module, s.DocumentType, s.Format, s.Classification, s.Purpose, s.DocumentCode));
        Assert.Equal("PDF", Assert.Single(wm.Applied).Format);
        Assert.True(result.Watermarked);
        Assert.Equal("CONFIDENTIAL", result.Classification);
        Assert.Contains("Đã gắn watermark thử.", result.Notes);
        Assert.Equal([.. original, .. "WM"u8.ToArray()], result.File.Content);

        var row = Assert.Single(await AuditRowsAsync(tenantId));
        Assert.Equal((4242L, 7, true), (row.WatermarkPolicyId!.Value, row.WatermarkPolicyVersion!.Value, row.Watermarked));
        Assert.Equal(Convert.ToHexString(SHA256.HashData(result.File.Content)).ToLowerInvariant(), row.FileSha256); // hash of what was delivered
        Assert.Equal(("PRINT", "203.0.113.9", userId), (row.Purpose, row.IpAddress!, row.UserId!.Value));
        Assert.Equal(result.AuditId, row.Id);

        // no watermark decided → Apply is not called, the file is delivered unchanged and audited as not watermarked
        var none = new RecordingWatermark(apply: false);
        var p2 = ActivatorUtilities.CreateInstance<ExportSecurityPipeline>(scope.ServiceProvider, new FakeMe(tenantId, companyId, userId), none);
        var r2 = await p2.ExportAsync(new ExportRequest("FINANCE", "CASH_VOUCHER", ExportFormats.Pdf, "PC-0002.pdf"),
            () => Task.FromResult(new ExportFile(original, "application/pdf", "PC-0002.pdf")));
        Assert.Empty(none.Applied);
        Assert.False(r2.Watermarked);
        Assert.Equal(original, r2.File.Content);
    }

    [Fact]
    public async Task Sidecars_are_zipped_and_failures_are_audited_and_rethrown()
    {
        var (tenantId, companyId, userId, _) = await TenantUserAsync();
        using var scope = f.Services.CreateScope();
        // the watermark service answers a CSV with a README sidecar (no visual watermark in a CSV, spec §39.5)
        var wm = new RecordingWatermark(transform: file => file with { Sidecars = [new ExportFile("Xuất bởi …"u8.ToArray(), "text/plain", "README.txt")] });
        var pipeline = ActivatorUtilities.CreateInstance<ExportSecurityPipeline>(scope.ServiceProvider, new FakeMe(tenantId, companyId, userId), wm);
        var csv = "Mã,Tên\r\nA,B\r\n"u8.ToArray();
        var r = await pipeline.ExportAsync(new ExportRequest("FINANCE", "BANK_BOOK", ExportFormats.Csv, "SoNganHang.csv", RowCount: 1),
            () => Task.FromResult(new ExportFile(csv, "text/csv", "SoNganHang.csv")));
        Assert.Equal(("SoNganHang.zip", "application/zip"), (r.File.FileName, r.File.ContentType));
        using (var zip = new ZipArchive(new MemoryStream(r.File.Content)))
        {
            Assert.Equal(["SoNganHang.csv", "README.txt"], zip.Entries.Select(e => e.FullName).ToArray());
            using var entry = zip.GetEntry("SoNganHang.csv")!.Open();
            using var ms = new MemoryStream();
            await entry.CopyToAsync(ms);
            Assert.Equal(csv, ms.ToArray()); // the CSV itself is untouched: no watermark row at the top
        }
        // an IFC is delivered unchanged (the in-app viewers load it from the same URL): its manifest is NOT zipped, it is recorded in the audit
        var ifc = "ISO-10303-21;\nHEADER;"u8.ToArray();
        var p2 = ActivatorUtilities.CreateInstance<ExportSecurityPipeline>(scope.ServiceProvider, new FakeMe(tenantId, companyId, userId),
            new RecordingWatermark(apply: false));
        var r2 = await p2.ExportAsync(new ExportRequest("BIM", "IFC_MODEL", ExportFormats.Ifc, "Model.ifc", Purpose: ExportPurposes.Download),
            () => Task.FromResult(new ExportFile(ifc, "application/x-step", "Model.ifc", [new ExportFile("{\"by\":\"u\"}"u8.ToArray(), "application/json", "Model.manifest.json")])));
        Assert.Equal(("Model.ifc", "application/x-step", ifc), (r2.File.FileName, r2.File.ContentType, r2.File.Content));
        Assert.Null(r2.File.Sidecars);
        // a CSV without a sidecar (no README asked by the policy) stays a plain CSV
        var r3 = await p2.ExportAsync(new ExportRequest("FINANCE", "BANK_BOOK", ExportFormats.Csv, "Plain.csv"),
            () => Task.FromResult(new ExportFile(csv, "text/csv", "Plain.csv")));
        Assert.Equal(("Plain.csv", csv), (r3.File.FileName, r3.File.Content));

        // produce fails → FAILED row, the original exception reaches the caller
        var boom = await Assert.ThrowsAsync<BusinessRuleException>(() => pipeline.ExportAsync(
            new ExportRequest("FINANCE", "BANK_BOOK", ExportFormats.Xlsx, "x.xlsx"), () => throw new BusinessRuleException("NO_DATA", "Không có dữ liệu.")));
        Assert.Equal("NO_DATA", boom.Code);
        // the watermark step fails → FAILED row, nothing delivered
        var broken = new RecordingWatermark(transform: _ => throw new InvalidOperationException("font missing"));
        var p3 = ActivatorUtilities.CreateInstance<ExportSecurityPipeline>(scope.ServiceProvider, new FakeMe(tenantId, companyId, userId), broken);
        await Assert.ThrowsAsync<InvalidOperationException>(() => p3.ExportAsync(new ExportRequest("FINANCE", "BANK_BOOK", ExportFormats.Pdf, "y.pdf"),
            () => Task.FromResult(new ExportFile([1], "application/pdf", "y.pdf"))));

        var rows = await AuditRowsAsync(tenantId);
        Assert.Equal(["SUCCESS", "SUCCESS", "SUCCESS", "FAILED", "FAILED"], rows.Select(x => x.Result).ToArray());
        Assert.Equal("SoNganHang.zip", rows[0].FileName);
        Assert.Contains(".zip", rows[0].Notes);
        Assert.Equal("Model.ifc", rows[1].FileName);
        Assert.Contains("Manifest Model.manifest.json", rows[1].Notes);
        Assert.Contains("{\"by\":\"u\"}", rows[1].Notes);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(ifc)).ToLowerInvariant(), rows[1].FileSha256);
        Assert.Equal(("NO_DATA", "WATERMARK_FAILED"), (rows[3].ReasonCode!, rows[4].ReasonCode!));
        Assert.Null(rows[3].FileSha256);
    }

    [Fact]
    public async Task A_background_export_is_audited_as_system_for_its_recipient_and_cannot_confirm_mfa()
    {
        var (tenantId, companyId, userId, admin) = await TenantUserAsync();
        using (var scope = f.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<SystemActor>().ActAsRecipient(tenantId, companyId, userId, false);
            scope.ServiceProvider.GetRequiredService<ExportActorContext>().DescribeSystemRun("Lịch gửi báo cáo #42");
            var wm = new RecordingWatermark();
            var pipeline = ActivatorUtilities.CreateInstance<ExportSecurityPipeline>(scope.ServiceProvider, wm);
            var r = await pipeline.ExportAsync(new ExportRequest("REPORT_STUDIO", "SCHEDULED_REPORT", ExportFormats.Xlsx, "BaoCao.xlsx", RowCount: 10),
                () => Task.FromResult(new ExportFile([1, 2], "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "BaoCao.xlsx")));
            Assert.True(r.Watermarked);
            Assert.Equal("REPORT_STUDIO", Assert.Single(wm.Scopes).Module);
        }
        var row = Assert.Single(await AuditRowsAsync(tenantId));
        Assert.Equal(("SYSTEM", userId, "SUCCESS"), (row.ActorType, row.UserId!.Value, row.Result));
        Assert.Contains("Lịch gửi báo cáo #42", row.ActorDetail);
        Assert.Contains($"#{userId}", row.ActorDetail);

        // a policy a job can never satisfy refuses the job (audited), instead of silently skipping it
        await PolicyAsync(admin, new { policyName = "Báo cáo phải MFA", policyAction = "REQUIRE_MFA", module = "REPORT_STUDIO", isActive = true });
        using (var scope = f.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<SystemActor>().ActAsRecipient(tenantId, companyId, userId, false);
            var pipeline = scope.ServiceProvider.GetRequiredService<IExportSecurityPipeline>();
            var e = await Assert.ThrowsAsync<ExportBlockedException>(() => pipeline.ExportAsync(
                new ExportRequest("REPORT_STUDIO", "SCHEDULED_REPORT", ExportFormats.Xlsx, "BaoCao.xlsx"), () => Task.FromResult(new ExportFile([1], "x", "BaoCao.xlsx"))));
            Assert.Equal("SYSTEM_CANNOT_CONFIRM", e.Code);
        }
        Assert.Equal("SYSTEM_CANNOT_CONFIRM", (await AuditRowsAsync(tenantId)).Last().ReasonCode);
    }

    // ---- signed download links ------------------------------------------------------------------------------------------------------------

    private sealed class TestLinkHandler(IAuthorizationService authz, IExportSecurityPipeline exports) : ISignedDownloadHandler
    {
        public string Resource => "TEST_FILE";
        public async Task<ExportResult> DownloadAsync(string key)
        {
            await authz.EnsurePermissionAsync(Permissions.Security.ExportAudit); // permission re-checked at download time
            return await exports.ExportAsync(new ExportRequest("SECURITY", "TEST_FILE", ExportFormats.Pdf, key + ".pdf", key),
                () => Task.FromResult(new ExportFile("%PDF-1.4"u8.ToArray(), "application/pdf", key + ".pdf")));
        }
    }

    [Fact]
    public async Task Signed_links_are_short_lived_bound_to_the_user_and_rechecked_when_used()
    {
        using var host = f.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddScoped<ISignedDownloadHandler, TestLinkHandler>()));
        var anonymous = new ApiClient(host.CreateClient());
        var (admin, code, tenantId) = await IdentityKit.NewTenantAsync(f);
        var companyId = await TestData.CompanyIdAsync(admin);
        var auditRole = await AuditRoleAsync(admin);
        var (user, _) = await UserAsync(admin, code, auditRole);

        string Issue(string resource, string key, int? minutes = null)
        {
            using var scope = host.Services.CreateScope();
            return ActivatorUtilities.CreateInstance<DownloadTokenService>(scope.ServiceProvider, new FakeMe(tenantId, companyId, user.Id)).Issue(resource, key, minutes);
        }

        var token = Issue("TEST_FILE", "HD-001");
        var res = await anonymous.Http.GetAsync($"/api/files/signed/{token}");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("%PDF-1.4", await res.Content.ReadAsStringAsync());
        Assert.True(res.Headers.CacheControl?.NoStore);
        var row = Assert.Single(await AuditRowsAsync(tenantId));
        Assert.Equal(("USER", user.Id, "SUCCESS"), (row.ActorType, row.UserId!.Value, row.Result));
        Assert.Contains("liên kết", row.ActorDetail);

        // tampered, unknown resource, garbage → 404 (no detail)
        var tampered = token[..^2] + (token[^1] == 'A' ? "BB" : "AA");
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.Http.GetAsync($"/api/files/signed/{tampered}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.Http.GetAsync($"/api/files/signed/{Issue("OTHER_FILE", "x")}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.Http.GetAsync("/api/files/signed/not-a-token")).StatusCode);

        // an expired link (issued 2 hours ago for 10 minutes) is refused
        string expired;
        using (var scope = host.Services.CreateScope())
            expired = ActivatorUtilities.CreateInstance<DownloadTokenService>(scope.ServiceProvider, new FakeMe(tenantId, companyId, user.Id),
                new FakeClock(DateTime.UtcNow.AddHours(-2))).Issue("TEST_FILE", "HD-OLD", 10);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.Http.GetAsync($"/api/files/signed/{expired}")).StatusCode);

        // permission is checked again when the link is used
        var link = Issue("TEST_FILE", "HD-002");
        await using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE core.RoleAssignment SET IsDeleted = 1 WHERE UserId = @u AND RoleId = @r", new { u = user.Id, r = auditRole });
        using (var scope = host.Services.CreateScope()) scope.ServiceProvider.GetRequiredService<IAuthorizationService>().InvalidateTenantCache(tenantId);
        Assert.Equal(HttpStatusCode.Forbidden, (await anonymous.Http.GetAsync($"/api/files/signed/{link}")).StatusCode);

        // a locked account's links stop working
        await using (var db = f.OpenDb())
        {
            await db.ExecuteAsync("UPDATE core.RoleAssignment SET IsDeleted = 0 WHERE UserId = @u AND RoleId = @r", new { u = user.Id, r = auditRole });
            await db.ExecuteAsync("UPDATE core.AppUser SET IsLocked = 1 WHERE Id = @u", new { u = user.Id });
        }
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.Http.GetAsync($"/api/files/signed/{Issue("TEST_FILE", "HD-003")}")).StatusCode);
        Assert.Single(await AuditRowsAsync(tenantId)); // only the one real download was audited
    }

    private sealed class FakeClock(DateTime now) : IClock
    {
        public DateTime UtcNow => now;
        public DateOnly Today => DateOnly.FromDateTime(now);
    }
}
