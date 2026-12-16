using System.Net;
using System.Net.Http.Headers;
using Conbase.Application.Admin;
using Conbase.Application.Documents;
using Conbase.Application.Partners;
using Conbase.Application.Projects;
using Conbase.Application.Workflow;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

[Collection("api")]
public class AuthorizationAndScopeTests(ConbaseFactory f)
{
    [Fact]
    public async Task User_without_permission_is_forbidden_even_if_calling_api_directly()
    {
        var admin = await f.LoginAsync();
        var viewer = await TestData.CreateUserAsync(f, admin, "viewer", [("VIEWER", "COMPANY", null)]);
        var api = await f.LoginAsync(viewer.UserName, TestData.Password);
        var investor = await TestData.CreateInvestorAsync(admin);

        var create = await api.PostAsync<ProjectDetail>("/api/projects", new { projectName = "X", investorPartnerId = investor.Id, currencyCode = "VND" });
        Assert.True(create.Status == HttpStatusCode.Forbidden, create.Body);
        var users = await api.GetAsync<object>("/api/admin/users");
        Assert.Equal(HttpStatusCode.Forbidden, users.Status);
        // but viewing is allowed
        await api.OkAsync(api.GetAsync<PagedResult<ProjectListItem>>("/api/projects"));
    }

    [Fact]
    public async Task Project_manager_only_sees_assigned_projects()
    {
        var admin = await f.LoginAsync();
        var pm = await TestData.CreateUserAsync(f, admin, "pm", [("PROJECT_MANAGER", "ASSIGNED_PROJECTS", null)]);
        var investor = await TestData.CreateInvestorAsync(admin);
        var mine = await TestData.CreateProjectAsync(admin, investor.Id, pm.Id);
        var other = await TestData.CreateProjectAsync(admin, investor.Id);

        var api = await f.LoginAsync(pm.UserName, TestData.Password);
        var list = await api.OkAsync(api.GetAsync<PagedResult<ProjectListItem>>("/api/projects?pageSize=200"));
        Assert.Contains(list.Items, p => p.Id == mine.Id);
        Assert.DoesNotContain(list.Items, p => p.Id == other.Id);

        Assert.Equal(HttpStatusCode.NotFound, (await api.GetAsync<ProjectDetail>($"/api/projects/{other.Id}")).Status);
        await api.OkAsync(api.GetAsync<ProjectDetail>($"/api/projects/{mine.Id}"));

        // write within scope is allowed, outside is not (404, no existence leak)
        var upd = await api.PutAsync<ProjectDetail>($"/api/projects/{other.Id}", new
        {
            projectName = "hack", investorPartnerId = investor.Id, currencyCode = "VND", rowVersion = other.RowVersion,
        });
        Assert.Equal(HttpStatusCode.NotFound, upd.Status);
    }

    [Fact]
    public async Task Project_scoped_role_grants_exactly_one_project()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var p1 = await TestData.CreateProjectAsync(admin, investor.Id);
        var p2 = await TestData.CreateProjectAsync(admin, investor.Id);
        var user = await TestData.CreateUserAsync(f, admin, "scoped", [("VIEWER", "PROJECT", p1.Id)]);
        var api = await f.LoginAsync(user.UserName, TestData.Password);
        var list = await api.OkAsync(api.GetAsync<PagedResult<ProjectListItem>>("/api/projects?pageSize=200"));
        Assert.Equal(new[] { p1.Id }, list.Items.Select(p => p.Id).ToArray());
        Assert.Equal(HttpStatusCode.NotFound, (await api.GetAsync<ProjectDetail>($"/api/projects/{p2.Id}")).Status);
    }

    [Fact]
    public async Task Company_header_for_foreign_company_is_rejected()
    {
        var admin = await f.LoginAsync();
        var other = await admin.OkAsync(admin.PostAsync<CompanyDto>("/api/admin/companies", new { companyCode = TestData.Unique("C"), companyName = "Công ty con", baseCurrencyCode = "VND" }));
        var user = await TestData.CreateUserAsync(f, admin, "co", [("VIEWER", "TENANT", null)]);
        var api = await f.LoginAsync(user.UserName, TestData.Password);
        api.UseCompany(other.Id);
        var r = await api.GetAsync<object>("/api/projects");
        Assert.Equal(HttpStatusCode.Forbidden, r.Status);
        Assert.Equal("COMPANY_FORBIDDEN", r.Error!.Code);

        // admin was granted the new company on creation → allowed, and data is isolated per company
        admin.UseCompany(other.Id);
        var list = await admin.OkAsync(admin.GetAsync<PagedResult<ProjectListItem>>("/api/projects"));
        Assert.Equal(0, list.Total);
    }
}

[Collection("api")]
public class PartnerTests(ConbaseFactory f)
{
    [Fact]
    public async Task Automatic_partner_codes_do_not_clash_when_a_second_company_starts_its_own_counter()
    {
        var admin = await f.LoginAsync();
        var first = await TestData.CreateInvestorAsync(admin);                     // company 1 has used DT-yyyy-00001 and more
        var other = await admin.OkAsync(admin.PostAsync<CompanyDto>("/api/admin/companies", new { companyCode = TestData.Unique("PC"), companyName = "Công ty mã đối tác", baseCurrencyCode = "VND" }));
        admin.UseCompany(other.Id);                                              // a fresh counter that would start at 00001 again
        var codes = new HashSet<string>();
        for (var i = 0; i < 3; i++)
        {
            var p = await admin.OkAsync(admin.PostAsync<PartnerDetail>("/api/partners", new { partnerName = $"Đối tác công ty 2 #{i}", partnerType = "ORGANIZATION", isSupplier = true }));
            Assert.StartsWith("DT-", p.PartnerCode);
            Assert.NotEqual(first.PartnerCode, p.PartnerCode);
            Assert.True(codes.Add(p.PartnerCode));
        }
    }

    [Fact]
    public async Task Duplicate_tax_code_is_blocked_with_guidance()
    {
        var admin = await f.LoginAsync();
        var tax = "03" + Random.Shared.Next(10000000, 99999999);
        await TestData.CreateInvestorAsync(admin, tax);
        var dup = await admin.PostAsync<PartnerDetail>("/api/partners", new { partnerName = "Trùng", partnerType = "ORGANIZATION", taxCode = tax, isSupplier = true });
        Assert.Equal(HttpStatusCode.Conflict, dup.Status);
        Assert.Equal("DUPLICATE_TAX_CODE", dup.Error!.Code);
    }

    [Fact]
    public async Task Stale_row_version_is_a_concurrency_conflict()
    {
        var admin = await f.LoginAsync();
        var p = await TestData.CreateInvestorAsync(admin);
        var body = new { partnerName = p.PartnerName + " v2", partnerType = "ORGANIZATION", isInvestor = true, status = "ACTIVE", rowVersion = p.RowVersion };
        await admin.OkAsync(admin.PutAsync<PartnerDetail>($"/api/partners/{p.Id}", body));
        var stale = await admin.PutAsync<PartnerDetail>($"/api/partners/{p.Id}", body with { partnerName = "v3" });
        Assert.Equal(HttpStatusCode.Conflict, stale.Status);
        Assert.Equal("CONCURRENCY_CONFLICT", stale.Error!.Code);
    }

    [Fact]
    public async Task Validation_errors_are_field_level()
    {
        var admin = await f.LoginAsync();
        var r = await admin.PostAsync<PartnerDetail>("/api/partners", new { partnerName = "", partnerType = "ORGANIZATION", isSupplier = true });
        Assert.Equal(HttpStatusCode.BadRequest, r.Status);
        Assert.True(r.Error!.Details!.ContainsKey("partnerName"));
    }

    [Fact]
    public async Task Contacts_and_bank_accounts_are_managed_and_export_works()
    {
        var admin = await f.LoginAsync();
        var p = await TestData.CreateInvestorAsync(admin);
        var withContact = await admin.OkAsync(admin.PostAsync<PartnerDetail>($"/api/partners/{p.Id}/contacts", new { fullName = "Nguyễn Văn A", email = "a@x.vn", isPrimary = true }));
        Assert.Single(withContact.Contacts);
        await admin.OkAsync(admin.PostAsync<PartnerDetail>($"/api/partners/{p.Id}/bank-accounts", new { bankName = "VCB", accountNo = "0011 0022", accountName = "CDT", isDefault = true }));
        var dup = await admin.PostAsync<PartnerDetail>($"/api/partners/{p.Id}/bank-accounts", new { bankName = "VCB", accountNo = "00110022", accountName = "CDT" });
        Assert.Equal(HttpStatusCode.BadRequest, dup.Status);

        using var res = await admin.Http.GetAsync("/api/partners/export");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", res.Content.Headers.ContentType!.MediaType);
    }
}

[Collection("api")]
public class ProjectAndWorkflowTests(ConbaseFactory f)
{
    [Fact]
    public async Task Activation_goes_through_approval_and_submitter_cannot_self_approve()
    {
        var admin = await f.LoginAsync();
        var director = await TestData.CreateUserAsync(f, admin, "dir", [("DIRECTOR", "COMPANY", null)]);
        var pm = await TestData.CreateUserAsync(f, admin, "pmw", [("PROJECT_MANAGER", "ASSIGNED_PROJECTS", null)]);
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id, pm.Id);
        Assert.StartsWith("DA-", project.ProjectCode);
        Assert.Equal("PLANNING", project.Status);

        var pmApi = await f.LoginAsync(pm.UserName, TestData.Password);
        var instanceId = await pmApi.OkAsync(pmApi.PostAsync<long>($"/api/projects/{project.Id}/submit-activation", null));
        var again = await pmApi.PostAsync<long>($"/api/projects/{project.Id}/submit-activation", null);
        Assert.Equal(HttpStatusCode.Conflict, again.Status);

        var dirApi = await f.LoginAsync(director.UserName, TestData.Password);
        var tasks = await dirApi.OkAsync(dirApi.GetAsync<PagedResult<TaskListItem>>("/api/workflow/tasks"));
        var task = Assert.Single(tasks.Items, t => t.InstanceId == instanceId);

        // reject requires a reason
        var noReason = await dirApi.PostAsync<InstanceDetail>($"/api/workflow/tasks/{task.TaskId}/act", new { action = "REJECT" });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.Status);

        // someone else cannot act on the director's task
        var stolen = await pmApi.PostAsync<InstanceDetail>($"/api/workflow/tasks/{task.TaskId}/act", new { action = "APPROVE" });
        Assert.Equal(HttpStatusCode.NotFound, stolen.Status);

        var done = await dirApi.OkAsync(dirApi.PostAsync<InstanceDetail>($"/api/workflow/tasks/{task.TaskId}/act", new { action = "APPROVE", comment = "Đồng ý" }));
        Assert.Equal("APPROVED", done.Status);
        Assert.Contains(done.History, h => h.Action == "SUBMIT");
        Assert.Contains(done.History, h => h.Action == "APPROVE");

        var after = await admin.OkAsync(admin.GetAsync<ProjectDetail>($"/api/projects/{project.Id}"));
        Assert.Equal("ACTIVE", after.Status);

        var replay = await dirApi.PostAsync<InstanceDetail>($"/api/workflow/tasks/{task.TaskId}/act", new { action = "APPROVE" });
        Assert.Equal(HttpStatusCode.Conflict, replay.Status);

        // the submitter got notified
        await using var db = f.OpenDb();
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.Notification WHERE UserId = @u AND Title LIKE N'Đã phê duyệt%'", new { u = pm.Id }) > 0);
        // and audit has before/after of the activation
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = 'prj.Project' AND EntityId = @id AND Action = 'ACTIVATE' AND BeforeJson IS NOT NULL AND AfterJson IS NOT NULL", new { id = project.Id }) == 1);
    }

    [Fact]
    public async Task Approval_history_of_a_document_is_hidden_from_users_outside_its_scope()
    {
        var admin = await f.LoginAsync();
        await TestData.CreateUserAsync(f, admin, "dirh", [("DIRECTOR", "COMPANY", null)]);
        var pm = await TestData.CreateUserAsync(f, admin, "pmh", [("PROJECT_MANAGER", "ASSIGNED_PROJECTS", null)]);
        var outsider = await TestData.CreateUserAsync(f, admin, "outh", [("PROJECT_MANAGER", "ASSIGNED_PROJECTS", null)]);
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id, pm.Id);
        var pmApi = await f.LoginAsync(pm.UserName, TestData.Password);
        await pmApi.OkAsync(pmApi.PostAsync<long>($"/api/projects/{project.Id}/submit-activation", null));

        var url = $"/api/workflow/documents/PROJECT_ACTIVATION/{project.Id}";
        Assert.NotNull(await pmApi.OkAsync(pmApi.GetAsync<InstanceDetail?>(url)));          // submitter
        Assert.NotNull(await admin.OkAsync(admin.GetAsync<InstanceDetail?>(url)));          // project in scope
        var outApi = await f.LoginAsync(outsider.UserName, TestData.Password);
        var hidden = await outApi.GetAsync<InstanceDetail?>(url);                             // not a member, no wf.instance.view
        Assert.Equal(HttpStatusCode.OK, hidden.Status);
        Assert.Null(hidden.Data);
    }

    [Fact]
    public async Task Admin_who_is_also_only_approver_cannot_approve_own_submission()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var me = await admin.OkAsync(admin.GetAsync<Conbase.Application.Auth.MeResponse>("/api/auth/me"));
        var project = await TestData.CreateProjectAsync(admin, investor.Id, me.UserId);
        // DIRECTOR role has nobody except possibly other test users; make sure admin alone is excluded from approvers
        var r = await admin.PostAsync<long>($"/api/projects/{project.Id}/submit-activation", null);
        if (r.Status == HttpStatusCode.OK)
        {
            var mine = await admin.OkAsync(admin.GetAsync<PagedResult<TaskListItem>>("/api/workflow/tasks"));
            Assert.DoesNotContain(mine.Items, t => t.InstanceId == r.Data);
        }
        else
        {
            Assert.Equal("NO_APPROVER", r.Error!.Code);
        }
    }

    [Fact]
    public async Task Incomplete_project_cannot_be_submitted_and_invalid_transitions_are_blocked()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var p = await TestData.CreateProjectAsync(admin, investor.Id, complete: false);
        var r = await admin.PostAsync<long>($"/api/projects/{p.Id}/submit-activation", null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.Status);
        Assert.Equal("INCOMPLETE_PROJECT", r.Error!.Code);

        var t = await admin.PostAsync<ProjectDetail>($"/api/projects/{p.Id}/status", new { status = "ACTIVE" });
        Assert.Equal("INVALID_TRANSITION", t.Error!.Code);
        var cancelNoReason = await admin.PostAsync<ProjectDetail>($"/api/projects/{p.Id}/status", new { status = "CANCELLED" });
        Assert.Equal(HttpStatusCode.BadRequest, cancelNoReason.Status);
        var cancelled = await admin.OkAsync(admin.PostAsync<ProjectDetail>($"/api/projects/{p.Id}/status", new { status = "CANCELLED", reason = "CĐT dừng dự án" }));
        Assert.Equal("CANCELLED", cancelled.Status);
    }

    [Fact]
    public async Task Project_with_transactions_cannot_be_deleted_but_empty_one_can()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var empty = await TestData.CreateProjectAsync(admin, investor.Id);
        await admin.OkAsync(admin.DeleteAsync<bool>($"/api/projects/{empty.Id}"));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<ProjectDetail>($"/api/projects/{empty.Id}")).Status);

        var used = await TestData.CreateProjectAsync(admin, investor.Id);
        await using (var db = f.OpenDb())
        {
            await db.ExecuteAsync("""
                INSERT ops.SiteDiary(TenantId, CompanyId, ProjectId, DiaryDate, WorkSummary) SELECT TenantId, CompanyId, Id, '2026-02-01', N'Đổ bê tông móng' FROM prj.Project WHERE Id = @id
                """, new { id = used.Id });
        }
        var del = await admin.DeleteAsync<bool>($"/api/projects/{used.Id}");
        Assert.Equal("PROJECT_HAS_TRANSACTIONS", del.Error!.Code);
    }

    [Fact]
    public async Task Members_drive_data_scope_and_duplicates_are_rejected()
    {
        var admin = await f.LoginAsync();
        var eng = await TestData.CreateUserAsync(f, admin, "eng", [("SITE_ENGINEER", "ASSIGNED_PROJECTS", null)]);
        var investor = await TestData.CreateInvestorAsync(admin);
        var p = await TestData.CreateProjectAsync(admin, investor.Id);
        var api = await f.LoginAsync(eng.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.NotFound, (await api.GetAsync<ProjectDetail>($"/api/projects/{p.Id}")).Status);

        var withMember = await admin.OkAsync(admin.PostAsync<ProjectDetail>($"/api/projects/{p.Id}/members", new { userId = eng.Id, projectRole = "ENGINEER" }));
        Assert.Contains(withMember.Members, m => m.UserId == eng.Id);
        var dup = await admin.PostAsync<ProjectDetail>($"/api/projects/{p.Id}/members", new { userId = eng.Id, projectRole = "ENGINEER" });
        Assert.Equal(HttpStatusCode.Conflict, dup.Status);

        await api.OkAsync(api.GetAsync<ProjectDetail>($"/api/projects/{p.Id}"));
    }

    [Fact]
    public async Task Workflow_definition_is_versioned()
    {
        var admin = await f.LoginAsync();
        var roleId = await TestData.RoleIdAsync(admin, "DIRECTOR");
        var code = TestData.Unique("WF");
        object Def(string name) => new
        {
            workflowCode = code, workflowName = name, documentType = "PURCHASE_REQUEST", priority = 0, isActive = true,
            steps = new[] { new { stepNo = 1, stepName = "Duyệt", approvalMode = "ANY", approverType = "ROLE", approverRoleId = roleId, slaHours = 24, allowDelegate = true } },
        };
        var v1 = await admin.OkAsync(admin.PostAsync<DefinitionDto>("/api/workflow/definitions", Def("v1")));
        var v2 = await admin.OkAsync(admin.PostAsync<DefinitionDto>("/api/workflow/definitions", Def("v2")));
        Assert.Equal(v1.VersionNo + 1, v2.VersionNo);
        var all = await admin.OkAsync(admin.GetAsync<List<DefinitionDto>>("/api/workflow/definitions"));
        Assert.False(all.Single(d => d.Id == v1.Id).IsActive);
        Assert.True(all.Single(d => d.Id == v2.Id).IsActive);
    }
}

[Collection("api")]
public class DocumentTests(ConbaseFactory f)
{
    private static MultipartFormDataContent Form(byte[] bytes, string fileName, string title, string confidentiality = "INTERNAL", long? projectId = null)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);
        form.Add(new StringContent(title), "title");
        form.Add(new StringContent("CONTRACT"), "category");
        form.Add(new StringContent(confidentiality), "confidentiality");
        if (projectId is not null) form.Add(new StringContent(projectId.Value.ToString()), "projectId");
        return form;
    }

    private static readonly byte[] Pdf = "%PDF-1.7\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF"u8.ToArray();

    [Fact]
    public async Task Linking_a_document_requires_access_to_the_target_records_project()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var mine = await TestData.CreateProjectAsync(admin, investor.Id);
        var other = await TestData.CreateProjectAsync(admin, investor.Id);
        var pm = await TestData.CreateUserAsync(f, admin, "lnk", [("PROJECT_MANAGER", "PROJECT", mine.Id)]);
        var api = await f.LoginAsync(pm.UserName, TestData.Password);

        MultipartFormDataContent Linked(long entityId, long? projectId = null)
        {
            var form = Form(Pdf, "bb.pdf", "Biên bản", projectId: projectId);
            form.Add(new StringContent("prj.Project"), "entityName");
            form.Add(new StringContent(entityId.ToString()), "entityId");
            return form;
        }

        await api.OkAsync(api.SendFormAsync<DocumentDetail>("/api/documents", Linked(mine.Id, mine.Id)));
        // same tenant and company, but a project this user is not assigned to (answered like a missing record: no existence leak)
        Assert.Equal(HttpStatusCode.NotFound, (await api.SendFormAsync<DocumentDetail>("/api/documents", Linked(other.Id))).Status);
        // a document of one project cannot be linked to a record of another
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendFormAsync<DocumentDetail>("/api/documents", Linked(other.Id, mine.Id))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendFormAsync<DocumentDetail>("/api/documents", Linked(long.MaxValue))).Status);
    }

    [Fact]
    public async Task Upload_version_download_roundtrip()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var doc = await admin.OkAsync(admin.SendFormAsync<DocumentDetail>("/api/documents", Form(Pdf, "hop-dong.pdf", "Hợp đồng thi công", projectId: project.Id)));
        Assert.StartsWith("TL-", doc.DocumentNo);
        Assert.Single(doc.Versions);

        var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent([.. Pdf, .. "\n%v2"u8.ToArray()]), "file", "hop-dong-v2.pdf");
        form.Add(new StringContent("Bổ sung phụ lục"), "changeNote");
        var v2 = await admin.OkAsync(admin.SendFormAsync<DocumentDetail>($"/api/documents/{doc.Id}/versions", form));
        Assert.Equal(2, v2.CurrentVersionNo);

        var bytes = await admin.Http.GetByteArrayAsync($"/api/documents/{doc.Id}/download?version=1");
        Assert.Equal(Pdf, bytes);

        var detail = await admin.OkAsync(admin.GetAsync<ProjectDetail>($"/api/projects/{project.Id}"));
        Assert.Equal(1, detail.Links.Documents);
    }

    [Theory]
    [InlineData("virus.exe", "MZ fake")]
    [InlineData("fake.pdf", "not a pdf at all")]
    [InlineData("image.png", "GIF89a")]
    public async Task Disallowed_or_spoofed_files_are_rejected(string fileName, string content)
    {
        var admin = await f.LoginAsync();
        var r = await admin.SendFormAsync<DocumentDetail>("/api/documents", Form(System.Text.Encoding.ASCII.GetBytes(content), fileName, "x"));
        Assert.Equal(HttpStatusCode.BadRequest, r.Status);
        Assert.True(r.Error!.Details!.ContainsKey("file"));
    }

    [Fact]
    public async Task Restricted_documents_are_invisible_to_others()
    {
        var admin = await f.LoginAsync();
        var doc = await admin.OkAsync(admin.SendFormAsync<DocumentDetail>("/api/documents", Form(Pdf, "mat.pdf", "Tài liệu mật", "RESTRICTED")));
        var viewer = await TestData.CreateUserAsync(f, admin, "dv", [("VIEWER", "COMPANY", null)]);
        var api = await f.LoginAsync(viewer.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.NotFound, (await api.GetAsync<DocumentDetail>($"/api/documents/{doc.Id}")).Status);
        var list = await api.OkAsync(api.GetAsync<PagedResult<DocumentListItem>>("/api/documents?pageSize=200"));
        Assert.DoesNotContain(list.Items, d => d.Id == doc.Id);
    }
}

[Collection("api")]
public class AdminTests(ConbaseFactory f)
{
    [Fact]
    public async Task Role_permissions_are_validated_and_take_effect()
    {
        var admin = await f.LoginAsync();
        var bad = await admin.PostAsync<RoleDetail>("/api/admin/roles", new { roleCode = TestData.Unique("R"), roleName = "x", permissions = new[] { "not.a.permission" } });
        Assert.Equal(HttpStatusCode.BadRequest, bad.Status);

        var role = await admin.OkAsync(admin.PostAsync<RoleDetail>("/api/admin/roles", new
        {
            roleCode = TestData.Unique("R"), roleName = "Đọc đối tác", permissions = new[] { "core.partner.view" },
        }));
        var user = await TestData.CreateUserAsync(f, admin, "rp", []);
        var api = await f.LoginAsync(user.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.GetAsync<object>("/api/partners")).Status);
        await admin.OkAsync(admin.PostAsync<RoleAssignmentDto>($"/api/admin/users/{user.Id}/roles", new { roleId = role.Id, scopeType = "TENANT" }));
        await api.OkAsync(api.GetAsync<PagedResult<PartnerListItem>>("/api/partners")); // cache invalidated immediately
    }

    [Fact]
    public async Task Users_cannot_lock_themselves_and_duplicates_conflict()
    {
        var admin = await f.LoginAsync();
        var me = await admin.OkAsync(admin.GetAsync<Conbase.Application.Auth.MeResponse>("/api/auth/me"));
        var r = await admin.PostAsync<bool>($"/api/admin/users/{me.UserId}/lock", null);
        Assert.Equal("SELF_LOCK", r.Error!.Code);

        var u = await TestData.CreateUserAsync(f, admin, "dupe", []);
        var companyId = await TestData.CompanyIdAsync(admin);
        var dup = await admin.PostAsync<UserDetail>("/api/admin/users", new
        {
            userName = u.UserName, fullName = "x", email = "other@t1.test", password = TestData.Password, userType = "INTERNAL", companyIds = new[] { companyId },
        });
        Assert.Equal(HttpStatusCode.Conflict, dup.Status);
    }

    [Fact]
    public async Task Fiscal_periods_cannot_overlap_and_can_be_closed()
    {
        var admin = await f.LoginAsync();
        var year = 2000 + Random.Shared.Next(100, 900);
        var p = await admin.OkAsync(admin.PostAsync<FiscalPeriodDto>("/api/admin/fiscal-periods", new { periodCode = $"{year}-01", startDate = $"{year}-01-01", endDate = $"{year}-01-31" }));
        var overlap = await admin.PostAsync<FiscalPeriodDto>("/api/admin/fiscal-periods", new { periodCode = $"{year}-1X", startDate = $"{year}-01-15", endDate = $"{year}-02-14" });
        Assert.Equal("PERIOD_OVERLAP", overlap.Error!.Code);
        await admin.OkAsync(admin.PostAsync<FiscalPeriodDto>($"/api/admin/fiscal-periods/{p.Id}/close", null));
        var list = await admin.OkAsync(admin.GetAsync<List<FiscalPeriodDto>>("/api/admin/fiscal-periods"));
        Assert.True(list.Single(x => x.Id == p.Id).IsClosed);
    }

    [Fact]
    public async Task Audit_log_is_queryable_with_before_and_after()
    {
        var admin = await f.LoginAsync();
        var p = await TestData.CreateInvestorAsync(admin);
        var logs = await admin.OkAsync(admin.GetAsync<PagedResult<AuditLogDto>>($"/api/admin/audit-logs?entityName=core.Partner&entityId={p.Id}"));
        var create = Assert.Single(logs.Items);
        Assert.Equal("CREATE", create.Action);
        Assert.Null(create.BeforeJson);
        Assert.Contains(p.PartnerName, create.AfterJson);
    }
}
