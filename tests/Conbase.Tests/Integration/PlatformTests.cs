using System.Net;
using System.Text.Json;
using Conbase.Application.Admin;
using Conbase.Application.Finance;
using Conbase.Application.Integrations;
using Conbase.Application.Projects;
using Conbase.Application.Workflow;
using Conbase.Infrastructure.Jobs;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>Phase 7: organisation, fiscal periods, approval configuration (delegation, escalation).</summary>
[Collection("api")]
public class PlatformTests(ConbaseFactory f)
{
    [Fact]
    public async Task Fiscal_year_is_generated_and_periods_close_and_reopen_in_order_with_a_reason()
    {
        var admin = await f.LoginAsync();
        // a year this test database has never generated (runs accumulate in the shared dev database)
        int year;
        await using (var check = f.OpenDb())
        {
            var used = (await check.QueryAsync<int>("SELECT DISTINCT YEAR(StartDate) FROM core.FiscalPeriod")).ToHashSet();
            year = Enumerable.Range(2030, 71).Where(y => !used.Contains(y)).OrderBy(_ => Random.Shared.Next()).First();
        }
        var created = await admin.OkAsync(admin.PostAsync<List<FiscalPeriodDto>>("/api/admin/fiscal-periods/generate", new { year }));
        Assert.Equal(12, created.Count);
        Assert.Equal($"{year}-02", created[1].PeriodCode);
        Assert.Equal(new DateOnly(year, 2, DateTime.DaysInMonth(year, 2)), created[1].EndDate);
        Assert.Empty(await admin.OkAsync(admin.PostAsync<List<FiscalPeriodDto>>("/api/admin/fiscal-periods/generate", new { year })));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<List<FiscalPeriodDto>>("/api/admin/fiscal-periods/generate", new { year = 1800 })).Status);

        var (jan, feb, mar) = (created[0], created[1], created[2]);
        // February cannot close while January is open
        Assert.Equal("PERIOD_SEQUENCE", (await admin.PostAsync<FiscalPeriodDto>($"/api/admin/fiscal-periods/{feb.Id}/close", null)).Error!.Code);
        var closedJan = await admin.OkAsync(admin.PostAsync<FiscalPeriodDto>($"/api/admin/fiscal-periods/{jan.Id}/close", new { reason = "Khóa sổ tháng 1" }));
        Assert.True(closedJan.IsClosed);
        Assert.Equal("PERIOD_ALREADY_CLOSED", (await admin.PostAsync<FiscalPeriodDto>($"/api/admin/fiscal-periods/{jan.Id}/close", null)).Error!.Code);
        await admin.OkAsync(admin.PostAsync<FiscalPeriodDto>($"/api/admin/fiscal-periods/{feb.Id}/close", null));

        // reopening needs a reason, its own permission, and only the latest closed period of the year
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<FiscalPeriodDto>($"/api/admin/fiscal-periods/{feb.Id}/reopen", new { reason = "" })).Status);
        Assert.Equal("PERIOD_SEQUENCE", (await admin.PostAsync<FiscalPeriodDto>($"/api/admin/fiscal-periods/{jan.Id}/reopen", new { reason = "Điều chỉnh" })).Error!.Code);
        Assert.Equal("PERIOD_NOT_CLOSED", (await admin.PostAsync<FiscalPeriodDto>($"/api/admin/fiscal-periods/{mar.Id}/reopen", new { reason = "x" })).Error!.Code);
        var accountant = await TestData.CreateUserAsync(f, admin, "acp", [("ACCOUNTANT", "COMPANY", null)]);
        var acc = await f.LoginAsync(accountant.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await acc.PostAsync<FiscalPeriodDto>($"/api/admin/fiscal-periods/{feb.Id}/reopen", new { reason = "Điều chỉnh" })).Status);

        var reopened = await admin.OkAsync(admin.PostAsync<FiscalPeriodDto>($"/api/admin/fiscal-periods/{feb.Id}/reopen", new { reason = "Bổ sung hóa đơn tháng 2" }));
        Assert.False(reopened.IsClosed);
        await using var db = f.OpenDb();
        var audit = await db.ExecuteScalarAsync<string>("SELECT TOP 1 AfterJson FROM core.AuditLog WHERE EntityName = 'core.FiscalPeriod' AND EntityId = @Id AND Action = 'REOPEN_PERIOD' ORDER BY Id DESC", new { feb.Id });
        Assert.Contains("Bổ sung hóa đơn tháng 2", audit);
    }

    [Fact]
    public async Task Department_and_company_trees_reject_cycles()
    {
        var admin = await f.LoginAsync();
        var a = await admin.OkAsync(admin.PostAsync<DepartmentDto>("/api/admin/departments", new { departmentCode = TestData.Unique("PA"), departmentName = "Khối A", status = "ACTIVE" }));
        var b = await admin.OkAsync(admin.PostAsync<DepartmentDto>("/api/admin/departments", new { departmentCode = TestData.Unique("PB"), departmentName = "Phòng B", parentDepartmentId = a.Id, status = "ACTIVE" }));
        var cycle = await admin.PutAsync<DepartmentDto>($"/api/admin/departments/{a.Id}", new { a.DepartmentCode, a.DepartmentName, parentDepartmentId = b.Id, status = "ACTIVE" });
        Assert.Equal(HttpStatusCode.BadRequest, cycle.Status);
        var self = await admin.PutAsync<DepartmentDto>($"/api/admin/departments/{a.Id}", new { a.DepartmentCode, a.DepartmentName, parentDepartmentId = a.Id, status = "ACTIVE" });
        Assert.Equal(HttpStatusCode.BadRequest, self.Status);
    }

    private static object Step(long roleId, int? sla = 24, long? escalateTo = null, long? userId = null) => new
    {
        stepNo = 1, stepName = "Duyệt", approvalMode = "ANY", approverType = userId is null ? "ROLE" : "USER", approverRoleId = userId is null ? roleId : (long?)null,
        approverUserId = userId, slaHours = sla, allowDelegate = true, escalateToRoleId = escalateTo,
    };

    [Fact]
    public async Task Workflow_definitions_validate_their_references_and_can_be_deactivated()
    {
        var admin = await f.LoginAsync();
        var roleId = await TestData.RoleIdAsync(admin, "DIRECTOR");
        var code = TestData.Unique("WFV");
        object Def(object step, long? projectId = null) => new
        {
            workflowCode = code, workflowName = "Kiểm tra", documentType = "PURCHASE_REQUEST", projectId, priority = 0, isActive = true, steps = new[] { step },
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<DefinitionDto>("/api/workflow/definitions", Def(Step(999_999_999)))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<DefinitionDto>("/api/workflow/definitions", Def(Step(roleId, userId: 999_999_999)))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<DefinitionDto>("/api/workflow/definitions", Def(Step(roleId, sla: null, escalateTo: roleId)))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<DefinitionDto>("/api/workflow/definitions", Def(Step(roleId), projectId: 999_999_999))).Status);

        var def = await admin.OkAsync(admin.PostAsync<DefinitionDto>("/api/workflow/definitions", Def(Step(roleId, escalateTo: roleId))));
        var off = await admin.OkAsync(admin.PostAsync<DefinitionDto>($"/api/workflow/definitions/{def.Id}/deactivate", null));
        Assert.False(off.IsActive);
        Assert.Equal("DEFINITION_INACTIVE", (await admin.PostAsync<DefinitionDto>($"/api/workflow/definitions/{def.Id}/deactivate", null)).Error!.Code);
        Assert.Contains("PURCHASE_REQUEST", await admin.OkAsync(admin.GetAsync<List<string>>("/api/workflow/document-types")));
    }

    [Fact]
    public async Task Delegation_routes_new_tasks_to_the_delegate_and_is_guarded()
    {
        var admin = await f.LoginAsync();
        var director = await TestData.CreateUserAsync(f, admin, "dlg", [("DIRECTOR", "COMPANY", null)]);
        var deputy = await TestData.CreateUserAsync(f, admin, "dep", [("VIEWER", "COMPANY", null)]);
        var other = await TestData.CreateUserAsync(f, admin, "oth", [("VIEWER", "COMPANY", null)]);
        var pm = await TestData.CreateUserAsync(f, admin, "pmd", [("PROJECT_MANAGER", "ASSIGNED_PROJECTS", null)]);
        var dir = await f.LoginAsync(director.UserName, TestData.Password);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

        // guard rails
        Assert.Equal(HttpStatusCode.BadRequest, (await dir.PostAsync<DelegationDto>("/api/workflow/delegations",
            new { toUserId = director.Id, startDate = today, endDate = today.AddDays(3) })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await dir.PostAsync<DelegationDto>("/api/workflow/delegations",
            new { toUserId = deputy.Id, startDate = today.AddDays(3), endDate = today })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await dir.PostAsync<DelegationDto>("/api/workflow/delegations",
            new { fromUserId = other.Id, toUserId = deputy.Id, startDate = today, endDate = today.AddDays(3) })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await dir.GetAsync<PagedResult<DelegationDto>>("/api/workflow/delegations?box=all")).Status);

        var picks = await dir.OkAsync(dir.GetAsync<List<UserPick>>($"/api/workflow/delegate-candidates?search={deputy.UserName}"));
        Assert.Equal(deputy.Id, Assert.Single(picks).Id);
        Assert.Empty(await dir.OkAsync(dir.GetAsync<List<UserPick>>($"/api/workflow/delegate-candidates?search={director.UserName}")));

        var d = await dir.OkAsync(dir.PostAsync<DelegationDto>("/api/workflow/delegations",
            new { toUserId = deputy.Id, documentType = "PROJECT_ACTIVATION", startDate = today, endDate = today.AddDays(7) }));
        Assert.Equal(director.Id, d.FromUserId);
        Assert.Equal("DELEGATION_OVERLAP", (await dir.PostAsync<DelegationDto>("/api/workflow/delegations",
            new { toUserId = other.Id, startDate = today.AddDays(2), endDate = today.AddDays(9) })).Error!.Code);
        var mine = await dir.OkAsync(dir.GetAsync<PagedResult<DelegationDto>>("/api/workflow/delegations"));
        Assert.Contains(mine.Items, x => x.Id == d.Id);

        // a new activation task for the director goes to the deputy instead
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id, pm.Id);
        var pmApi = await f.LoginAsync(pm.UserName, TestData.Password);
        var instanceId = await pmApi.OkAsync(pmApi.PostAsync<long>($"/api/projects/{project.Id}/submit-activation", null));
        var deputyApi = await f.LoginAsync(deputy.UserName, TestData.Password);
        var tasks = await deputyApi.OkAsync(deputyApi.GetAsync<PagedResult<TaskListItem>>("/api/workflow/tasks?pageSize=200"));
        var task = Assert.Single(tasks.Items, t => t.InstanceId == instanceId);
        Assert.Equal(director.Id, task.DelegatedFromUserId);
        Assert.DoesNotContain((await dir.OkAsync(dir.GetAsync<PagedResult<TaskListItem>>("/api/workflow/tasks?pageSize=200"))).Items, t => t.InstanceId == instanceId);

        // someone else cannot cancel it (404), the owner can – once
        var otherApi = await f.LoginAsync(other.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.NotFound, (await otherApi.PostAsync<DelegationDto>($"/api/workflow/delegations/{d.Id}/cancel", null)).Status);
        Assert.False((await dir.OkAsync(dir.PostAsync<DelegationDto>($"/api/workflow/delegations/{d.Id}/cancel", null))).IsActive);
        Assert.Equal("DELEGATION_INACTIVE", (await dir.PostAsync<DelegationDto>($"/api/workflow/delegations/{d.Id}/cancel", null)).Error!.Code);

        // an administrator may delegate on behalf of someone and see every delegation
        var onBehalf = await admin.OkAsync(admin.PostAsync<DelegationDto>("/api/workflow/delegations",
            new { fromUserId = other.Id, toUserId = deputy.Id, startDate = today, endDate = today.AddDays(1) }));
        Assert.Contains((await admin.OkAsync(admin.GetAsync<PagedResult<DelegationDto>>("/api/workflow/delegations?box=all&pageSize=200"))).Items, x => x.Id == onBehalf.Id);
    }

    [Fact]
    public async Task Overdue_task_is_escalated_once_to_the_configured_role_without_being_approved()
    {
        var admin = await f.LoginAsync();
        var directorRole = await TestData.RoleIdAsync(admin, "DIRECTOR");
        var escalationRole = await TestData.RoleIdAsync(admin, "ACCOUNTANT");
        await TestData.CreateUserAsync(f, admin, "dire", [("DIRECTOR", "COMPANY", null)]);
        var boss = await TestData.CreateUserAsync(f, admin, "boss", [("ACCOUNTANT", "COMPANY", null)]);
        var pm = await TestData.CreateUserAsync(f, admin, "pme", [("PROJECT_MANAGER", "ASSIGNED_PROJECTS", null)]);
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id, pm.Id);
        await admin.OkAsync(admin.PostAsync<DefinitionDto>("/api/workflow/definitions", new
        {
            workflowCode = TestData.Unique("ESC"), workflowName = "Kích hoạt có leo thang", documentType = "PROJECT_ACTIVATION", projectId = project.Id,
            priority = 500, isActive = true, steps = new[] { Step(directorRole, sla: 4, escalateTo: escalationRole) },
        }));
        var pmApi = await f.LoginAsync(pm.UserName, TestData.Password);
        var instanceId = await pmApi.OkAsync(pmApi.PostAsync<long>($"/api/projects/{project.Id}/submit-activation", null));

        await using var db = f.OpenDb();
        // one SLA overdue: not escalated yet; two SLAs overdue: escalated once
        await db.ExecuteAsync("UPDATE wf.WorkflowTask SET DueAt = DATEADD(HOUR, -2, sysutcdatetime()) WHERE InstanceId = @instanceId", new { instanceId });
        await WorkflowSlaMonitor.EscalateAsync(db);
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM wf.WorkflowHistory WHERE InstanceId = @instanceId AND Action = 'ESCALATE'", new { instanceId }));
        await db.ExecuteAsync("UPDATE wf.WorkflowTask SET DueAt = DATEADD(HOUR, -5, sysutcdatetime()) WHERE InstanceId = @instanceId", new { instanceId });
        await WorkflowSlaMonitor.EscalateAsync(db);
        await WorkflowSlaMonitor.EscalateAsync(db);
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM wf.WorkflowHistory WHERE InstanceId = @instanceId AND Action = 'ESCALATE'", new { instanceId }));
        Assert.Equal(1, await db.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.Notification WHERE UserId = @u AND EntityId = @instanceId AND Title LIKE N'Leo thang%'", new { u = boss.Id, instanceId }));
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM wf.WorkflowTask WHERE InstanceId = @instanceId AND Status <> 'PENDING'", new { instanceId }));
        Assert.Equal("PENDING", await db.ExecuteScalarAsync<string>("SELECT Status FROM wf.WorkflowInstance WHERE Id = @instanceId", new { instanceId }));
    }
}

/// <summary>Phase 7: HrOnline is the single source of HR data – mirror, link, lock leavers, pull labour cost.</summary>
[Collection("api")]
public class HrOnlineTests(ConbaseFactory f)
{
    private const string Key = "hr-key-0123456789-SECRET";

    private async Task<HrOnlineConfigDto> ConfigureAsync(ApiClient admin, bool autoLock = true)
    {
        f.Hr.Reset();
        var companyId = await TestData.CompanyIdAsync(admin);
        var current = await admin.OkAsync(admin.GetAsync<HrOnlineConfigDto>("/api/integrations/hronline/config"));
        return await admin.OkAsync(admin.PutAsync<HrOnlineConfigDto>("/api/integrations/hronline/config", new
        {
            baseUrl = "https://hr.test/api/v1/", apiKey = Key, companyId, autoLockLeavers = autoLock, syncIntervalMinutes = 60, isActive = true, rowVersion = current.RowVersion,
        }));
    }

    private static object Emp(string reference, string name, string? email, string dept, string status = "ACTIVE", string? terminationDate = null) =>
        new { @ref = reference, code = reference, fullName = name, email, phone = "0900000000", departmentRef = dept, jobTitle = "Kỹ sư", status, terminationDate };

    [Fact]
    public async Task Configuration_validates_input_and_never_returns_the_key()
    {
        var admin = await f.LoginAsync();
        var cfg = await ConfigureAsync(admin);
        Assert.True(cfg.Configured);
        Assert.Equal("https://hr.test/api/v1", cfg.BaseUrl);
        Assert.DoesNotContain(Key, await admin.Http.GetStringAsync("/api/integrations/hronline/config"));
        await using (var db = f.OpenDb())
            Assert.DoesNotContain("SECRET", await db.ExecuteScalarAsync<string>("SELECT SecretEncrypted FROM core.IntegrationEndpoint WHERE SystemType = 'HRONLINE'"));

        var companyId = await TestData.CompanyIdAsync(admin);
        object Input(string url, int interval = 60) => new { baseUrl = url, apiKey = (string?)null, companyId, autoLockLeavers = true, syncIntervalMinutes = interval, isActive = true, rowVersion = cfg.RowVersion };
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<HrOnlineConfigDto>("/api/integrations/hronline/config", Input("http://hr.example.com"))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<HrOnlineConfigDto>("/api/integrations/hronline/config", Input("https://hr.test", 5))).Status);
        // stale row version
        var kept = await admin.OkAsync(admin.PutAsync<HrOnlineConfigDto>("/api/integrations/hronline/config", Input("https://hr.test/api/v1")));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsync<HrOnlineConfigDto>("/api/integrations/hronline/config", Input("https://hr.test/api/v1"))).Status);

        // a null key keeps the stored one: the fake HrOnline receives it as a bearer token
        f.Hr.Departments = [new { @ref = "D1", code = "KT", name = "Kỹ thuật" }];
        var test = await admin.OkAsync(admin.PostAsync<HrOnlineTestResult>("/api/integrations/hronline/test", null));
        Assert.True(test.Ok);
        Assert.Equal(1, test.Departments);
        Assert.All(f.Hr.Calls, c => Assert.Equal("Bearer " + Key, c.Authorization));
        Assert.NotNull(kept.RowVersion);

        // users without the integration permission are refused even through the API
        var viewer = await TestData.CreateUserAsync(f, admin, "hrv", [("VIEWER", "COMPANY", null)]);
        var v = await f.LoginAsync(viewer.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await v.GetAsync<HrOnlineConfigDto>("/api/integrations/hronline/config")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await v.PostAsync<SyncRunDto>("/api/integrations/hronline/sync", null)).Status);
    }

    [Fact]
    public async Task Directory_sync_mirrors_departments_links_accounts_and_locks_leavers()
    {
        var admin = await f.LoginAsync();
        await ConfigureAsync(admin);
        var worker = await TestData.CreateUserAsync(f, admin, "hrw", []);
        var stayer = await TestData.CreateUserAsync(f, admin, "hrs", []);
        var suffix = TestData.Unique("");
        var (root, site) = ($"R{suffix}", $"S{suffix}");
        f.Hr.Departments =
        [
            new { @ref = root, code = $"BGD{suffix}", name = "Ban giám đốc", parentRef = (string?)null, headEmployeeRef = $"E2{suffix}", active = true },
            new { @ref = site, code = $"CT{suffix}", name = "Ban chỉ huy công trường", parentRef = root, headEmployeeRef = (string?)null, active = true },
        ];
        f.Hr.Employees =
        [
            Emp($"E1{suffix}", "Nguyễn Văn Thợ", worker.Email.ToUpperInvariant(), site),
            Emp($"E2{suffix}", "Trần Thị Trưởng", stayer.Email, root),
            Emp($"E3{suffix}", "Lê Văn Không Tài Khoản", null, site),
        ];
        var run = await admin.OkAsync(admin.PostAsync<SyncRunDto>("/api/integrations/hronline/sync", null));
        Assert.Equal("SUCCESS", run.Status);
        var stats = JsonSerializer.Deserialize<DirectorySyncStats>(run.StatsJson!, ApiClient.Json)!;
        Assert.Equal((2, 3, 2), (stats.DepartmentsCreated, stats.EmployeesNew, stats.UsersLinked));

        var depts = await admin.OkAsync(admin.GetAsync<List<DepartmentDto>>("/api/admin/departments"));
        var rootDept = depts.Single(d => d.DepartmentCode == $"BGD{suffix}");
        var siteDept = depts.Single(d => d.DepartmentCode == $"CT{suffix}");
        Assert.Equal(rootDept.Id, siteDept.ParentDepartmentId);
        Assert.Equal(stayer.Id, rootDept.HeadUserId);
        var w = await admin.OkAsync(admin.GetAsync<UserDetail>($"/api/admin/users/{worker.Id}"));
        Assert.Equal((siteDept.Id, $"E1{suffix}"), (w.DepartmentId, w.HrOnlineEmployeeRef));

        var unlinked = await admin.OkAsync(admin.GetAsync<PagedResult<HrEmployeeDto>>($"/api/integrations/hronline/employees?link=unlinked&search=E3{suffix}"));
        Assert.Single(unlinked.Items);

        // the worker leaves: next sync locks the account and kills its sessions; nothing is deleted
        var session = await f.LoginAsync(worker.UserName, TestData.Password);
        f.Hr.Employees[0] = Emp($"E1{suffix}", "Nguyễn Văn Thợ", worker.Email, site, "TERMINATED", "2026-01-31");
        var second = await admin.OkAsync(admin.PostAsync<SyncRunDto>("/api/integrations/hronline/sync", null));
        Assert.Equal(1, JsonSerializer.Deserialize<DirectorySyncStats>(second.StatsJson!, ApiClient.Json)!.UsersLocked);
        Assert.True((await admin.OkAsync(admin.GetAsync<UserDetail>($"/api/admin/users/{worker.Id}"))).IsLocked);
        Assert.Equal(HttpStatusCode.Unauthorized, (await session.PostAsync<Tokens>("/api/auth/refresh", new { refreshToken = session.Tokens!.RefreshToken })).Status);
        var relogin = await f.CreateClient().PostAsJsonLogin(worker.UserName);
        Assert.NotEqual(HttpStatusCode.OK, relogin);
        Assert.False((await admin.OkAsync(admin.GetAsync<UserDetail>($"/api/admin/users/{stayer.Id}"))).IsLocked);
        var mirror = await admin.OkAsync(admin.GetAsync<PagedResult<HrEmployeeDto>>($"/api/integrations/hronline/employees?search=E1{suffix}"));
        Assert.Equal(("TERMINATED", worker.Id, true), (mirror.Items.Single().Status, mirror.Items.Single().UserId, mirror.Items.Single().UserLocked));
    }

    [Fact]
    public async Task Manual_link_is_unique_and_upstream_failure_is_recorded_without_leaking_details()
    {
        var admin = await f.LoginAsync();
        await ConfigureAsync(admin);
        var suffix = TestData.Unique("");
        var u = await TestData.CreateUserAsync(f, admin, "hrl", []);
        f.Hr.Employees = [Emp($"L1{suffix}", "Phạm Văn Một", null, "X"), Emp($"L2{suffix}", "Phạm Văn Hai", null, "X")];
        await admin.OkAsync(admin.PostAsync<SyncRunDto>("/api/integrations/hronline/sync", null));
        var list = await admin.OkAsync(admin.GetAsync<PagedResult<HrEmployeeDto>>($"/api/integrations/hronline/employees?search={suffix}"));
        var (one, two) = (list.Items.Single(e => e.EmployeeRef == $"L1{suffix}"), list.Items.Single(e => e.EmployeeRef == $"L2{suffix}"));
        var linked = await admin.OkAsync(admin.PostAsync<HrEmployeeDto>($"/api/integrations/hronline/employees/{one.Id}/link", new { userId = u.Id }));
        Assert.Equal(u.Id, linked.UserId);
        Assert.Equal("USER_ALREADY_LINKED", (await admin.PostAsync<HrEmployeeDto>($"/api/integrations/hronline/employees/{two.Id}/link", new { userId = u.Id })).Error!.Code);
        var unlinked = await admin.OkAsync(admin.PostAsync<HrEmployeeDto>($"/api/integrations/hronline/employees/{one.Id}/link", new { userId = (long?)null }));
        Assert.Null(unlinked.UserId);

        f.Hr.FailWith = HttpStatusCode.Unauthorized;
        var failed = await admin.OkAsync(admin.PostAsync<SyncRunDto>("/api/integrations/hronline/sync", null));
        Assert.Equal("FAILED", failed.Status);
        Assert.DoesNotContain("internal detail", failed.Message);
        Assert.Equal("FAILED", (await admin.OkAsync(admin.GetAsync<HrOnlineConfigDto>("/api/integrations/hronline/config"))).LastSyncStatus);
        var runs = await admin.OkAsync(admin.GetAsync<PagedResult<SyncRunDto>>("/api/integrations/hronline/runs"));
        Assert.Equal(failed.Id, runs.Items.First().Id);
    }

    [Fact]
    public async Task Scheduled_sync_runs_as_the_system_for_due_tenants_only()
    {
        var admin = await f.LoginAsync();
        await ConfigureAsync(admin);
        var suffix = TestData.Unique("");
        f.Hr.Departments = [new { @ref = $"Q{suffix}", code = $"Q{suffix}", name = "Phòng QA/QC" }];
        var scheduler = new HrOnlineSyncScheduler(f.Services.GetRequiredService<IServiceScopeFactory>(), new JobOptions(),
            f.Services.GetRequiredService<ILogger<HrOnlineSyncScheduler>>());
        await using var db = f.OpenDb();
        await db.ExecuteAsync("UPDATE core.IntegrationEndpoint SET LastSyncAt = NULL WHERE SystemType = 'HRONLINE'");
        Assert.Equal(1, await scheduler.RunOnceAsync(CancellationToken.None));
        var run = (await admin.OkAsync(admin.GetAsync<PagedResult<SyncRunDto>>("/api/integrations/hronline/runs"))).Items.First();
        Assert.Equal(("SCHEDULE", "SUCCESS", null), (run.TriggerType, run.Status, run.TriggeredByName));
        Assert.Contains((await admin.OkAsync(admin.GetAsync<List<DepartmentDto>>("/api/admin/departments"))), d => d.DepartmentCode == $"Q{suffix}");
        // just synced: not due again until the interval has passed
        Assert.Equal(0, await scheduler.RunOnceAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Labor_pull_imports_each_batch_once_and_respects_period_lock()
    {
        var admin = await f.LoginAsync();
        await ConfigureAsync(admin);
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var year = 1900 + Random.Shared.Next(0, 49);
        var period = await admin.OkAsync(admin.PostAsync<FiscalPeriodDto>("/api/admin/fiscal-periods", new { periodCode = $"{year}-05", startDate = $"{year}-05-01", endDate = $"{year}-05-31" }));
        var batch = TestData.Unique("HRB");
        f.Hr.LaborCosts[$"{year}-05"] =
        [
            new { batchRef = batch, projectCode = project.ProjectCode, employeeCount = 25, amount = 180_000_000m },
            new { batchRef = batch, projectCode = "KHONG-TON-TAI", employeeCount = 3, amount = 1_000_000m },
            new { batchRef = batch + "X", projectCode = project.ProjectCode, employeeCount = 0, amount = 5m },
        ];
        var run = await admin.OkAsync(admin.PostAsync<SyncRunDto>("/api/integrations/hronline/labor-pull", new { fiscalPeriodId = period.Id }));
        Assert.Equal("PARTIAL", run.Status);
        var stats = JsonSerializer.Deserialize<LaborPullStats>(run.StatsJson!, ApiClient.Json)!;
        Assert.Equal((1, 0, 2, 180_000_000m), (stats.Imported, stats.AlreadyImported, stats.Skipped, stats.Amount));

        var again = JsonSerializer.Deserialize<LaborPullStats>((await admin.OkAsync(admin.PostAsync<SyncRunDto>("/api/integrations/hronline/labor-pull", new { fiscalPeriodId = period.Id }))).StatsJson!, ApiClient.Json)!;
        Assert.Equal((0, 1), (again.Imported, again.AlreadyImported));
        var imports = await admin.OkAsync(admin.GetAsync<List<LaborImportDto>>($"/api/projects/{project.Id}/labor-costs"));
        Assert.Single(imports, i => i.HrOnlineBatchRef == batch);

        await admin.OkAsync(admin.PostAsync<FiscalPeriodDto>($"/api/admin/fiscal-periods/{period.Id}/close", new { reason = "Khóa sổ" }));
        Assert.Equal("PERIOD_CLOSED", (await admin.PostAsync<SyncRunDto>("/api/integrations/hronline/labor-pull", new { fiscalPeriodId = period.Id })).Error!.Code);
    }
}

internal static class LoginProbe
{
    public static async Task<HttpStatusCode> PostAsJsonLogin(this HttpClient http, string user)
    {
        var api = new ApiClient(http);
        return (await api.PostAsync<Tokens>("/api/auth/login", new { tenantCode = "T1", userName = user, password = TestData.Password })).Status;
    }
}

/// <summary>Per-user menu layout: each user reads and writes only their own, and the server checks shape and limits.</summary>
[Collection("api")]
public class UserPreferenceTests(ConbaseFactory f)
{
    private sealed record Pref(string Key, JsonElement? Value, DateTime? UpdatedAt);

    [Fact]
    public async Task Menu_layout_is_saved_per_user_validated_on_the_server_and_reset_to_default()
    {
        var admin = await f.LoginAsync();
        var other = await TestData.CreateUserAsync(f, admin, "nav", [("ACCOUNTANT", "COMPANY", null)]);
        var user = await f.LoginAsync(other.UserName, TestData.Password);
        const string url = "/api/me/preferences/nav.layout";

        Assert.Null((await user.OkAsync(user.GetAsync<Pref>(url))).Value);

        var layout = new
        {
            version = 1,
            groups = new object[]
            {
                new { key = "projects", label = "  Công trường  ", items = new[] { "/boqs", "/projects" } },
                new { key = "custom-hay-dung", label = "Hay dùng", items = new[] { "/work-packages" } },
            },
            hidden = new[] { "/documents", "/documents" },
            tenantId = 999, // ignored: never trusted from the client
        };
        var saved = await user.OkAsync(user.PutAsync<Pref>(url, layout));
        var v = saved.Value!.Value;
        Assert.Equal("Công trường", v.GetProperty("groups")[0].GetProperty("label").GetString());
        Assert.Equal(1, v.GetProperty("hidden").GetArrayLength());
        Assert.False(v.TryGetProperty("tenantId", out _));

        var read = await user.OkAsync(user.GetAsync<Pref>(url));
        Assert.Equal("custom-hay-dung", read.Value!.Value.GetProperty("groups")[1].GetProperty("key").GetString());
        // another user does not see it
        Assert.Null((await admin.OkAsync(admin.GetAsync<Pref>(url))).Value);

        // second save updates the same row
        await user.OkAsync(user.PutAsync<Pref>(url, new { version = 1, groups = new[] { new { key = "home", items = new[] { "/" } } }, hidden = Array.Empty<string>() }));
        await using (var db = f.OpenDb())
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.UserPreference WHERE UserId = @Id", new { other.Id }));

        // validation
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PutAsync<Pref>("/api/me/preferences/theme", layout)).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PutAsync<Pref>(url, new { version = 2, groups = Array.Empty<object>() })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PutAsync<Pref>(url, new { version = 1, groups = new[] { new { key = "Bad Key", items = Array.Empty<string>() } } })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PutAsync<Pref>(url, new { version = 1, groups = new[] { new { key = "a", items = new[] { "/x" } }, new { key = "a", items = Array.Empty<string>() } } })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PutAsync<Pref>(url, new { version = 1, groups = new[] { new { key = "a", items = new[] { "/x" } }, new { key = "b", items = new[] { "/x" } } } })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PutAsync<Pref>(url, new { version = 1, groups = new[] { new { key = "a", items = new[] { "https://evil.example" } } } })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PutAsync<Pref>(url, new { version = 1, groups = new[] { new { key = "a", label = new string('x', 61), items = Array.Empty<string>() } } })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PutAsync<Pref>(url, new { version = 1, groups = Enumerable.Range(0, 21).Select(i => new { key = $"g{i}", items = Array.Empty<string>() }) })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PutAsync<Pref>(url, new { version = 1, groups = "x" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PutAsync<Pref>(url, new { version = 1, groups = new[] { new { key = "a", items = Enumerable.Range(0, 900).Select(i => $"/path-number-{i}") } } })).Status);

        Assert.True(await user.OkAsync(user.DeleteAsync<bool>(url)));
        Assert.Null((await user.OkAsync(user.GetAsync<Pref>(url))).Value);
        Assert.False(await user.OkAsync(user.DeleteAsync<bool>(url)));

        var anon = new ApiClient(f.CreateClient());
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync<Pref>(url)).Status);
    }
}
