using System.Net;
using Conbase.Application.Admin;
using Conbase.Application.Estimates;
using Conbase.Application.Projects;
using Conbase.Application.Workflow;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// V093 – approval workflow aligned with the shared workflow-engine design (HrOnline v2 WORKFLOW_ARCHITECTURE.md): line manager of level n,
/// QUORUM steps (concurrent approvals – one wins), whitelisted step conditions on a snapshot, per-step options, version pinning, a simulation
/// without side effects, inbox filters and bulk decisions. Exercised on COST_ESTIMATE with definitions scoped to a fresh project so other tests keep
/// the default single-step definition.
/// </summary>
[Collection("api")]
public class WorkflowDesignTests(ConbaseFactory f)
{
    private sealed record Ctx(ApiClient Admin, ProjectDetail Project, long BoqId, UserDetail R, UserDetail H1, UserDetail H2, UserDetail H3,
        UserDetail[] Q, string QuorumRole, ApiClient RApi, ApiClient H1Api, ApiClient H2Api, ApiClient H3Api, ApiClient[] QApi);

    /// <summary>Org: Công ty (H3) ⊃ Khối (H2) ⊃ Phòng (H1) ∋ requester R; three members Q1..Q3 of a fresh role used for quorum steps.</summary>
    private async Task<Ctx> SetupAsync()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var m3 = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "M3").Id;
        var top = await admin.OkAsync(admin.PostAsync<DepartmentDto>("/api/admin/departments", new { departmentCode = TestData.Unique("CT"), departmentName = "Ban giám đốc", status = "ACTIVE" }));
        var block = await admin.OkAsync(admin.PostAsync<DepartmentDto>("/api/admin/departments",
            new { departmentCode = TestData.Unique("KH"), departmentName = "Khối kỹ thuật", parentDepartmentId = top.Id, status = "ACTIVE" }));
        var dept = await admin.OkAsync(admin.PostAsync<DepartmentDto>("/api/admin/departments",
            new { departmentCode = TestData.Unique("PD"), departmentName = "Phòng dự toán", parentDepartmentId = block.Id, status = "ACTIVE" }));
        var qRole = TestData.Unique("WFQ");
        await admin.OkAsync(admin.PostAsync<RoleDetail>("/api/admin/roles", new { roleCode = qRole, roleName = "Hội đồng duyệt " + qRole, permissions = Array.Empty<string>() }));
        var r = await TestData.CreateUserAsync(f, admin, "wfr", [("QS", "PROJECT", project.Id)]);
        var h1 = await TestData.CreateUserAsync(f, admin, "wfh1", [("QS", "PROJECT", project.Id)]);
        var h2 = await TestData.CreateUserAsync(f, admin, "wfh2", [("QS", "PROJECT", project.Id)]);
        var h3 = await TestData.CreateUserAsync(f, admin, "wfh3", [("QS", "PROJECT", project.Id)]);
        var q = new UserDetail[3];
        for (var i = 0; i < 3; i++) q[i] = await TestData.CreateUserAsync(f, admin, $"wfq{i}", [("QS", "PROJECT", project.Id), (qRole, "PROJECT", project.Id)]);
        await using (var db = f.OpenDb())
        {
            await db.ExecuteAsync("UPDATE core.Department SET HeadUserId = @h WHERE Id = @d", new { h = h3.Id, d = top.Id });
            await db.ExecuteAsync("UPDATE core.Department SET HeadUserId = @h WHERE Id = @d", new { h = h2.Id, d = block.Id });
            await db.ExecuteAsync("UPDATE core.Department SET HeadUserId = @h WHERE Id = @d", new { h = h1.Id, d = dept.Id });
            await db.ExecuteAsync("UPDATE core.AppUser SET DepartmentId = @d WHERE Id IN @ids", new { d = dept.Id, ids = new[] { r.Id, h1.Id } });
            await db.ExecuteAsync("UPDATE core.AppUser SET DepartmentId = @d WHERE Id = @id", new { d = block.Id, id = h2.Id });
            await db.ExecuteAsync("UPDATE core.AppUser SET DepartmentId = @d WHERE Id = @id", new { d = top.Id, id = h3.Id });
        }
        var boq = await admin.OkAsync(admin.PostAsync<BoqDetail>("/api/boqs", new { boqName = "BOQ quy trình V093", boqType = "CONTRACT", projectId = project.Id, currencyCode = "VND" }));
        await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{boq.Id}/items", new
        {
            itemNo = "1", itemType = "WORK", description = "Bê tông móng", uomId = m3, quantity = 10m, unitPrice = 1_000_000m, sortOrder = 1,
        }));
        await EstimateReview.ApproveBoqAsync(admin, director, boq.Id);
        var qApi = new ApiClient[3];
        for (var i = 0; i < 3; i++) qApi[i] = await f.LoginAsync(q[i].UserName, TestData.Password);
        return new Ctx(admin, project, boq.Id, r, h1, h2, h3, q, qRole,
            await f.LoginAsync(r.UserName, TestData.Password), await f.LoginAsync(h1.UserName, TestData.Password),
            await f.LoginAsync(h2.UserName, TestData.Password), await f.LoginAsync(h3.UserName, TestData.Password), qApi);
    }

    private static async Task<List<TaskListItem>> Tasks(ApiClient api, string query = "") =>
        (await api.OkAsync(api.GetAsync<PagedResult<TaskListItem>>("/api/workflow/tasks?pageSize=200" + query))).Items.ToList();

    private static async Task<(long EstimateId, long InstanceId)> SubmitEstimateAsync(Ctx c, string type, decimal overhead)
    {
        var e = await c.RApi.OkAsync(c.RApi.PostAsync<EstimateDto>("/api/estimates", new { boqId = c.BoqId, estimateType = type, overheadPct = overhead, profitPct = 5m, vatPct = 8m }));
        var sent = await c.RApi.OkAsync(c.RApi.PostAsync<EstimateDto>($"/api/estimates/{e.Id}/submit", new { note = (string?)null }));
        return (e.Id, sent.WorkflowInstanceId!.Value);
    }

    private static Task<DefinitionDto> SaveAsync(Ctx c, string code, object[] steps, ApiClient? api = null) =>
        (api ?? c.Admin).OkAsync((api ?? c.Admin).PostAsync<DefinitionDto>("/api/workflow/definitions", new
        {
            workflowCode = code, workflowName = "Dự toán – quy trình " + code, documentType = "COST_ESTIMATE", projectId = c.Project.Id, priority = 0, isActive = true, steps,
        }));

    private static object[] DesignSteps(Ctx c, long qRoleId) =>
    [
        new { stepNo = 1, stepName = "Quản lý trực tiếp", approvalMode = "ANY", approverType = "LINE_MANAGER", managerLevel = 1, slaHours = 24, allowDelegate = true },
        new
        {
            stepNo = 2, stepName = "Quản lý cấp 3 – dự toán ngân sách", approvalMode = "ANY", approverType = "LINE_MANAGER", managerLevel = 3, slaHours = 48, allowDelegate = true,
            conditions = new[] { new { field = "estimateType", @operator = "in", values = new[] { "BUDGET", "REVISED" } } },
        },
        new
        {
            stepNo = 3, stepName = "Hội đồng 2/3", approvalMode = "QUORUM", quorumCount = 2, approverType = "ROLE", approverRoleId = qRoleId, slaHours = 72, allowDelegate = false,
            allowReturn = false, requireCommentOnReject = true,
            conditions = new object[]
            {
                new { field = "estimateType", @operator = "eq", values = new[] { "BUDGET" } },
                new { field = "amount", @operator = "ge", values = new[] { "1000" } },
            },
        },
    ];

    [Fact]
    public async Task Line_manager_levels_conditions_and_a_quorum_where_two_concurrent_approvals_have_one_winner()
    {
        var c = await SetupAsync();
        var qRoleId = await TestData.RoleIdAsync(c.Admin, c.QuorumRole);
        var def = await SaveAsync(c, TestData.Unique("WFD"), DesignSteps(c, qRoleId));
        Assert.Equal(("LINE_MANAGER", 3), (def.Steps[1].ApproverType, def.Steps[1].ManagerLevel));
        Assert.Equal(("QUORUM", 2, false), (def.Steps[2].ApprovalMode, def.Steps[2].QuorumCount, def.Steps[2].AllowReturn));
        Assert.Equal("Loại dự toán thuộc {Ngân sách, Điều chỉnh}", def.Steps[1].ConditionText);
        Assert.Equal("Loại dự toán = Ngân sách và Giá trị chứng từ ≥ 1.000", def.Steps[2].ConditionText);
        Assert.Null(def.Steps[0].ConditionText);
        Assert.True(def.Steps[0].RequireCommentOnReject);

        // A: BUDGET → line manager 1 (H1) → line manager 3 (H3, not H2) → quorum 2 of Q1..Q3
        var (estA, instA) = await SubmitEstimateAsync(c, "BUDGET", 5m);
        await using (var db = f.OpenDb())
        {
            var snap = await db.ExecuteScalarAsync<string>("SELECT SubjectSnapshotJson FROM wf.WorkflowInstance WHERE Id = @instA", new { instA });
            Assert.Contains("\"estimateType\":\"BUDGET\"", snap);
        }
        await Commercial.ApproveAsync(c.H1Api, instA);
        Assert.DoesNotContain(await Tasks(c.H2Api), t => t.InstanceId == instA);
        await Commercial.ApproveAsync(c.H3Api, instA);
        await Commercial.ApproveAsync(c.QApi[0], instA);
        Assert.Equal("PENDING_APPROVAL", (await c.RApi.OkAsync(c.RApi.GetAsync<EstimateDto>($"/api/estimates/{estA}"))).Status);

        // the quorum step does not allow returning, and its inbox row says so
        var q1Task = Assert.Single(await Tasks(c.QApi[1]), t => t.InstanceId == instA);
        Assert.False(q1Task.AllowReturn);
        Assert.False(q1Task.AllowDelegate);
        var ret = await c.QApi[1].PostAsync<InstanceDetail>($"/api/workflow/tasks/{q1Task.TaskId}/act", new { action = "RETURN", comment = "Bổ sung" });
        Assert.Equal("RETURN_NOT_ALLOWED", ret.Error!.Code);

        // Q2 and Q3 approve at the same moment: the second approval completes the quorum, the other gets 409 – never two completions
        var q2Task = Assert.Single(await Tasks(c.QApi[2]), t => t.InstanceId == instA);
        var both = await Task.WhenAll(
            c.QApi[1].PostAsync<InstanceDetail>($"/api/workflow/tasks/{q1Task.TaskId}/act", new { action = "APPROVE", comment = "Đồng ý" }),
            c.QApi[2].PostAsync<InstanceDetail>($"/api/workflow/tasks/{q2Task.TaskId}/act", new { action = "APPROVE", comment = "Đồng ý" }));
        Assert.Single(both, x => x.Status == HttpStatusCode.OK);
        var loser = Assert.Single(both, x => x.Status != HttpStatusCode.OK);
        Assert.Equal((HttpStatusCode.Conflict, "TASK_CLOSED"), (loser.Status, loser.Error!.Code));
        var detail = await c.RApi.OkAsync(c.RApi.GetAsync<InstanceDetail>($"/api/workflow/instances/{instA}"));
        Assert.Equal("APPROVED", detail.Status);
        Assert.Equal(2, detail.Tasks.Count(t => t.StepNo == 3 && t.Status == "APPROVED"));
        Assert.Equal(1, detail.Tasks.Count(t => t.StepNo == 3 && t.Status == "SKIPPED"));
        Assert.Equal(4, detail.History.Count(h => h.Action == "APPROVE"));
        Assert.Equal("APPROVED", (await c.RApi.OkAsync(c.RApi.GetAsync<EstimateDto>($"/api/estimates/{estA}"))).Status);

        // B: TENDER → step 2 and step 3 are skipped by their conditions (history SKIP, no actor), only the line manager approves
        var (estB, instB) = await SubmitEstimateAsync(c, "TENDER", 4m);
        await Commercial.ApproveAsync(c.H1Api, instB);
        var detailB = await c.RApi.OkAsync(c.RApi.GetAsync<InstanceDetail>($"/api/workflow/instances/{instB}"));
        Assert.Equal("APPROVED", detailB.Status);
        var skips = detailB.History.Where(h => h.Action == "SKIP").ToList();
        Assert.Equal(2, skips.Count);
        Assert.All(skips, s => Assert.Null(s.ActorUserId));
        Assert.Contains("Loại dự toán thuộc {Ngân sách, Điều chỉnh}", skips[0].Comment);
        Assert.Equal("APPROVED", (await c.RApi.OkAsync(c.RApi.GetAsync<EstimateDto>($"/api/estimates/{estB}"))).Status);

        // QUORUM larger than the people who can approve → the request cannot start
        await SaveAsync(c, def.WorkflowCode, [new { stepNo = 1, stepName = "Hội đồng 5", approvalMode = "QUORUM", quorumCount = 5, approverType = "ROLE", approverRoleId = qRoleId, allowDelegate = true }]);
        var e = await c.RApi.OkAsync(c.RApi.PostAsync<EstimateDto>("/api/estimates", new { boqId = c.BoqId, estimateType = "BUDGET", overheadPct = 3m, profitPct = 5m, vatPct = 8m }));
        Assert.Equal("QUORUM_UNREACHABLE", (await c.RApi.PostAsync<EstimateDto>($"/api/estimates/{e.Id}/submit", new { note = (string?)null })).Error!.Code);
        Assert.Equal("DRAFT", (await c.RApi.OkAsync(c.RApi.GetAsync<EstimateDto>($"/api/estimates/{e.Id}"))).Status);
    }

    [Fact]
    public async Task Invalid_designs_are_refused_on_save()
    {
        var c = await SetupAsync();
        var qRoleId = await TestData.RoleIdAsync(c.Admin, c.QuorumRole);
        async Task<string?> Fail(object step) =>
            (await c.Admin.PostAsync<DefinitionDto>("/api/workflow/definitions", new
            {
                workflowCode = TestData.Unique("BAD"), workflowName = "x", documentType = "COST_ESTIMATE", projectId = c.Project.Id, priority = 0, isActive = true, steps = new[] { step },
            })).Error?.Code;
        Assert.Equal("VALIDATION_ERROR", await Fail(new { stepNo = 1, stepName = "a", approvalMode = "ANY", approverType = "LINE_MANAGER", managerLevel = 6, allowDelegate = true }));
        Assert.Equal("VALIDATION_ERROR", await Fail(new { stepNo = 1, stepName = "a", approvalMode = "ANY", approverType = "LINE_MANAGER", allowDelegate = true }));
        Assert.Equal("VALIDATION_ERROR", await Fail(new { stepNo = 1, stepName = "a", approvalMode = "QUORUM", approverType = "ROLE", approverRoleId = qRoleId, allowDelegate = true }));
        Assert.Equal("VALIDATION_ERROR", await Fail(new { stepNo = 1, stepName = "a", approvalMode = "QUORUM", quorumCount = 2, approverType = "REQUESTER_MANAGER", allowDelegate = true }));
        Assert.Equal("VALIDATION_ERROR", await Fail(new
        {
            stepNo = 1, stepName = "a", approvalMode = "ANY", approverType = "REQUESTER_MANAGER", allowDelegate = true,
            conditions = new[] { new { field = "subject.salary", @operator = "eq", values = new[] { "1" } } },
        }));
        Assert.Equal("VALIDATION_ERROR", await Fail(new
        {
            stepNo = 1, stepName = "a", approvalMode = "ANY", approverType = "REQUESTER_MANAGER", allowDelegate = true,
            conditions = new[] { new { field = "projectId", @operator = "eq", values = new[] { "999999999" } } }, // not a project of this tenant
        }));
        // estimateType exists only for COST_ESTIMATE
        var other = await c.Admin.PostAsync<DefinitionDto>("/api/workflow/definitions", new
        {
            workflowCode = TestData.Unique("BAD"), workflowName = "x", documentType = "PURCHASE_REQUEST", projectId = c.Project.Id, priority = 0, isActive = true,
            steps = new[] { new { stepNo = 1, stepName = "a", approvalMode = "ANY", approverType = "REQUESTER_MANAGER", allowDelegate = true,
                conditions = new[] { new { field = "estimateType", @operator = "eq", values = new[] { "BUDGET" } } } } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, other.Status);
        var fields = await c.Admin.OkAsync(c.Admin.GetAsync<List<ConditionField>>("/api/workflow/condition-fields?documentType=COST_ESTIMATE"));
        Assert.Equal(["amount", "projectId", "requesterDepartmentId", "estimateType"], fields.Select(x => x.Field));
        Assert.Equal(HttpStatusCode.Forbidden, (await c.RApi.GetAsync<List<ConditionField>>("/api/workflow/condition-fields?documentType=COST_ESTIMATE")).Status);
    }

    [Fact]
    public async Task Existing_definitions_behave_as_before_and_running_requests_keep_their_version()
    {
        var c = await SetupAsync();
        var code = TestData.Unique("OLD");
        // a V081-style payload (no new properties): defaults reproduce the old behaviour
        var v1 = await SaveAsync(c, code,
        [
            new { stepNo = 1, stepName = "Quản lý trực tiếp", approvalMode = "ANY", approverType = "REQUESTER_MANAGER", slaHours = 24, allowDelegate = true },
            new { stepNo = 2, stepName = "Trưởng khối", approvalMode = "ALL", approverType = "PARENT_DEPARTMENT_HEAD", slaHours = 24, allowDelegate = true },
        ]);
        Assert.All(v1.Steps, s => Assert.True(s.AllowReturn && s.RequireCommentOnReject && s.Conditions.Count == 0 && s.ManagerLevel is null && s.QuorumCount is null));
        var (estA, instA) = await SubmitEstimateAsync(c, "BUDGET", 5m);
        await using (var db = f.OpenDb())
            Assert.Null(await db.ExecuteScalarAsync<string>("SELECT SubjectSnapshotJson FROM wf.WorkflowInstance WHERE Id = @instA", new { instA }));

        // v2 of the same code: a single step for H3 only
        var v2 = await SaveAsync(c, code, [new { stepNo = 1, stepName = "Giám đốc", approvalMode = "ANY", approverType = "USER", approverUserId = c.H3.Id, allowDelegate = true }]);
        Assert.Equal(v1.VersionNo + 1, v2.VersionNo);

        // the running request keeps v1: H1 then H2 (and not H3)
        await Commercial.ApproveAsync(c.H1Api, instA);
        Assert.DoesNotContain(await Tasks(c.H3Api), t => t.InstanceId == instA);
        // reject without a reason is still refused (default requireCommentOnReject)
        var h2Task = Assert.Single(await Tasks(c.H2Api), t => t.InstanceId == instA);
        Assert.True(h2Task.AllowReturn);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.H2Api.PostAsync<InstanceDetail>($"/api/workflow/tasks/{h2Task.TaskId}/act", new { action = "REJECT" })).Status);
        await Commercial.ApproveAsync(c.H2Api, instA);
        Assert.Equal("APPROVED", (await c.RApi.OkAsync(c.RApi.GetAsync<EstimateDto>($"/api/estimates/{estA}"))).Status);
        await using (var db = f.OpenDb())
            Assert.Equal(v1.Id, await db.ExecuteScalarAsync<long>("SELECT DefinitionId FROM wf.WorkflowInstance WHERE Id = @instA", new { instA }));

        // a new request uses v2
        var (_, instB) = await SubmitEstimateAsync(c, "BUDGET", 4m);
        Assert.Single(await Tasks(c.H3Api), t => t.InstanceId == instB);
        Assert.DoesNotContain(await Tasks(c.H1Api), t => t.InstanceId == instB);

        // return still works on a step without the new options
        var h3Task = Assert.Single(await Tasks(c.H3Api), t => t.InstanceId == instB);
        var returned = await c.H3Api.OkAsync(c.H3Api.PostAsync<InstanceDetail>($"/api/workflow/tasks/{h3Task.TaskId}/act", new { action = "RETURN", comment = "Bổ sung thuyết minh" }));
        Assert.Equal("RETURNED", returned.Status);
    }

    [Fact]
    public async Task Simulation_resolves_steps_approvers_and_delegation_without_writing_anything()
    {
        var c = await SetupAsync();
        var qRoleId = await TestData.RoleIdAsync(c.Admin, c.QuorumRole);
        var def = await SaveAsync(c, TestData.Unique("SIM"), DesignSteps(c, qRoleId));
        // H1 is away: delegation to H2 (also a valid colleague)
        var h1Delegation = await c.H1Api.OkAsync(c.H1Api.PostAsync<DelegationDto>("/api/workflow/delegations", new
        {
            toUserId = c.H2.Id, documentType = "COST_ESTIMATE", startDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)), endDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)),
        }));

        async Task<(int, int, int, int, int)> Counts()
        {
            await using var db = f.OpenDb();
            return (await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM wf.WorkflowInstance"), await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM wf.WorkflowTask"),
                await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM wf.WorkflowHistory"), await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog"),
                await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.Notification"));
        }
        var before = await Counts();

        var budget = await c.Admin.OkAsync(c.Admin.PostAsync<SimulationResult>("/api/workflow/simulate", new
        {
            documentType = "COST_ESTIMATE", amount = 2_000_000m, projectId = c.Project.Id, requesterUserId = c.R.Id, values = new Dictionary<string, string> { ["estimateType"] = "BUDGET" },
        }));
        Assert.Equal((def.Id, true), (budget.DefinitionId, budget.CanSubmit));
        Assert.Equal(["ACTIVE", "ACTIVE", "ACTIVE"], budget.Steps.Select(s => s.Status));
        var s1 = Assert.Single(budget.Steps[0].Approvers);
        Assert.Equal((c.H2.Id, (long?)c.H1.Id), (s1.UserId, s1.OnBehalfOfUserId)); // after delegation
        Assert.Equal(c.H3.Id, Assert.Single(budget.Steps[1].Approvers).UserId);
        Assert.Equal(c.Q.Select(q => q.Id).Order(), budget.Steps[2].Approvers.Select(a => a.UserId).Order());
        Assert.Equal((2, 72), (budget.Steps[2].RequiredApprovals, budget.Steps[2].SlaHours!.Value));

        var tender = await c.Admin.OkAsync(c.Admin.PostAsync<SimulationResult>("/api/workflow/simulate", new
        {
            documentType = "COST_ESTIMATE", amount = 2_000_000m, projectId = c.Project.Id, requesterUserId = c.R.Id, values = new Dictionary<string, string> { ["estimateType"] = "TENDER" },
        }));
        Assert.Equal(["ACTIVE", "SKIPPED_CONDITION", "SKIPPED_CONDITION"], tender.Steps.Select(s => s.Status));
        Assert.Contains("Loại dự toán", tender.Steps[1].Reason);

        // H1 as requester: level 1 is the next head above (H2), level 3 does not exist → NO_APPROVER and cannot submit
        var asH1 = await c.Admin.OkAsync(c.Admin.PostAsync<SimulationResult>("/api/workflow/simulate", new
        {
            documentType = "COST_ESTIMATE", amount = 2_000_000m, projectId = c.Project.Id, requesterUserId = c.H1.Id, values = new Dictionary<string, string> { ["estimateType"] = "BUDGET" },
        }));
        Assert.Equal(c.H2.Id, Assert.Single(asH1.Steps[0].Approvers).UserId);
        Assert.Equal("NO_APPROVER", asH1.Steps[1].Status);
        Assert.False(asH1.CanSubmit);
        Assert.NotEmpty(asH1.Warnings);

        // an unsaved draft: quorum larger than the role → QUORUM_UNREACHABLE
        var draft = await c.Admin.OkAsync(c.Admin.PostAsync<SimulationResult>("/api/workflow/simulate", new
        {
            documentType = "COST_ESTIMATE", amount = 2_000_000m, projectId = c.Project.Id, requesterUserId = c.R.Id,
            draft = new
            {
                workflowCode = "DRAFT", workflowName = "Nháp", documentType = "COST_ESTIMATE", projectId = c.Project.Id, priority = 0, isActive = true,
                steps = new[] { new { stepNo = 1, stepName = "Hội đồng 4", approvalMode = "QUORUM", quorumCount = 4, approverType = "ROLE", approverRoleId = qRoleId, allowDelegate = true } },
            },
        }));
        Assert.True(draft.IsDraft);
        Assert.Equal("QUORUM_UNREACHABLE", Assert.Single(draft.Steps).Status);
        Assert.False(draft.CanSubmit);

        // nothing was written by any simulation
        Assert.Equal(before, await Counts());

        // from an existing document: its submission gives amount / project / requester; the estimate type is read from the document
        var (_, inst) = await SubmitEstimateAsync(c, "TENDER", 5m);
        var instance = await c.RApi.OkAsync(c.RApi.GetAsync<InstanceDetail>($"/api/workflow/instances/{inst}"));
        var docs = await c.Admin.OkAsync(c.Admin.GetAsync<List<SimulationDocument>>("/api/workflow/simulate/documents?documentType=COST_ESTIMATE"));
        Assert.Contains(docs, d => d.DocumentId == instance.DocumentId);
        var fromDoc = await c.Admin.OkAsync(c.Admin.PostAsync<SimulationResult>("/api/workflow/simulate", new { documentType = "COST_ESTIMATE", documentId = instance.DocumentId }));
        Assert.Equal((c.R.Id, instance.Amount), (fromDoc.RequesterUserId, fromDoc.Amount));
        Assert.Equal("TENDER", fromDoc.Subject["estimateType"]);
        Assert.Equal(["ACTIVE", "SKIPPED_CONDITION", "SKIPPED_CONDITION"], fromDoc.Steps.Select(s => s.Status));

        // permission: the workflow configuration permission
        Assert.Equal(HttpStatusCode.Forbidden, (await c.RApi.PostAsync<SimulationResult>("/api/workflow/simulate", new { documentType = "COST_ESTIMATE" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.RApi.GetAsync<List<SimulationDocument>>("/api/workflow/simulate/documents?documentType=COST_ESTIMATE")).Status);
        await c.H1Api.OkAsync(c.H1Api.PostAsync<DelegationDto>($"/api/workflow/delegations/{h1Delegation.Id}/cancel", null));
    }

    [Fact]
    public async Task Inbox_filters_and_bulk_decisions_apply_the_single_task_rules_to_each_item()
    {
        var c = await SetupAsync();
        await SaveAsync(c, TestData.Unique("BLK"),
        [
            new { stepNo = 1, stepName = "Quản lý trực tiếp", approvalMode = "ANY", approverType = "LINE_MANAGER", managerLevel = 1, slaHours = 24, allowDelegate = true,
                  requireCommentOnReject = false },
            new { stepNo = 2, stepName = "Trưởng khối", approvalMode = "ANY", approverType = "LINE_MANAGER", managerLevel = 2, slaHours = 24, allowDelegate = true },
        ]);
        var (e1, i1) = await SubmitEstimateAsync(c, "BUDGET", 5m);
        var (_, i2) = await SubmitEstimateAsync(c, "BUDGET", 4m);
        var (e3, i3) = await SubmitEstimateAsync(c, "BUDGET", 3m);
        var (e4, i4) = await SubmitEstimateAsync(c, "BUDGET", 2m);
        var mine = (await Tasks(c.H1Api)).Where(t => t.InstanceId is var x && (x == i1 || x == i2 || x == i3 || x == i4)).ToDictionary(t => t.InstanceId);
        Assert.Equal(4, mine.Count);

        // filters: document type and overdue (one task past its SLA)
        await using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE wf.WorkflowTask SET DueAt = DATEADD(HOUR, -3, sysutcdatetime()) WHERE Id = @id", new { id = mine[i2].TaskId });
        var overdue = await Tasks(c.H1Api, "&overdue=true");
        Assert.Contains(overdue, t => t.TaskId == mine[i2].TaskId && t.IsOverdue);
        Assert.DoesNotContain(overdue, t => t.TaskId == mine[i1].TaskId);
        Assert.Equal(4, (await Tasks(c.H1Api, "&documentType=COST_ESTIMATE")).Count(t => mine.ContainsKey(t.InstanceId)));
        Assert.DoesNotContain(await Tasks(c.H1Api, "&documentType=PURCHASE_REQUEST"), t => mine.ContainsKey(t.InstanceId));
        Assert.Equal(HttpStatusCode.BadRequest, (await c.H1Api.GetAsync<PagedResult<TaskListItem>>("/api/workflow/tasks?documentType=NOPE")).Status);

        // single reject without a reason is accepted on a step with requireCommentOnReject = false
        var single = await c.H1Api.OkAsync(c.H1Api.PostAsync<InstanceDetail>($"/api/workflow/tasks/{mine[i4].TaskId}/act", new { action = "REJECT" }));
        Assert.Equal("REJECTED", single.Status);
        Assert.Equal("REJECTED", (await c.RApi.OkAsync(c.RApi.GetAsync<EstimateDto>($"/api/estimates/{e4}"))).Status);

        // bulk reject always needs a reason; bulk return is not offered
        Assert.Equal(HttpStatusCode.BadRequest, (await c.H1Api.PostAsync<BulkActResult>("/api/workflow/tasks/bulk-act", new { taskIds = new[] { mine[i1].TaskId }, action = "REJECT" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.H1Api.PostAsync<BulkActResult>("/api/workflow/tasks/bulk-act", new { taskIds = new[] { mine[i1].TaskId }, action = "RETURN", comment = "x" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.H1Api.PostAsync<BulkActResult>("/api/workflow/tasks/bulk-act",
            new { taskIds = Enumerable.Range(1, 51).Select(i => (long)i).ToArray(), action = "APPROVE" })).Status);

        // mixed: two own pending tasks, a task of someone else (H2's task on another request), an already closed task, a non-existent id
        await Commercial.ApproveAsync(c.H1Api, i3);
        var h2Task = Assert.Single(await Tasks(c.H2Api), t => t.InstanceId == i3);
        var bulk = await c.H1Api.OkAsync(c.H1Api.PostAsync<BulkActResult>("/api/workflow/tasks/bulk-act", new
        {
            taskIds = new[] { mine[i1].TaskId, mine[i2].TaskId, h2Task.TaskId, mine[i4].TaskId, 987_654_321L }, action = "APPROVE", comment = "Duyệt hàng loạt",
        }));
        Assert.Equal((2, 3), (bulk.Succeeded, bulk.Failed));
        Assert.True(bulk.Items.Single(x => x.TaskId == mine[i1].TaskId).Ok);
        Assert.Equal("PENDING", bulk.Items.Single(x => x.TaskId == mine[i1].TaskId).InstanceStatus); // moved on to step 2
        Assert.Equal("NOT_FOUND", bulk.Items.Single(x => x.TaskId == h2Task.TaskId).Code);       // not the caller's task: no existence leak
        Assert.Equal("TASK_CLOSED", bulk.Items.Single(x => x.TaskId == mine[i4].TaskId).Code);
        Assert.Equal("NOT_FOUND", bulk.Items.Single(x => x.TaskId == 987_654_321L).Code);
        Assert.Contains(await Tasks(c.H2Api), t => t.InstanceId == i1);
        Assert.Equal("PENDING_APPROVAL", (await c.RApi.OkAsync(c.RApi.GetAsync<EstimateDto>($"/api/estimates/{e1}"))).Status);

        // the requester never approves their own request in bulk either: R has no task, and H2's task is not R's
        var self = await c.RApi.OkAsync(c.RApi.PostAsync<BulkActResult>("/api/workflow/tasks/bulk-act", new { taskIds = new[] { h2Task.TaskId }, action = "APPROVE" }));
        Assert.Equal("NOT_FOUND", Assert.Single(self.Items).Code);

        // bulk reject with a reason, by H2 on step 2 (requireCommentOnReject default) – each item runs the document handler
        var h2Tasks = (await Tasks(c.H2Api)).Where(t => t.InstanceId == i1 || t.InstanceId == i3).Select(t => t.TaskId).ToArray();
        Assert.Equal(2, h2Tasks.Length);
        var rejected = await c.H2Api.OkAsync(c.H2Api.PostAsync<BulkActResult>("/api/workflow/tasks/bulk-act", new { taskIds = h2Tasks, action = "REJECT", comment = "Đơn giá chưa hợp lý" }));
        Assert.Equal((2, 0), (rejected.Succeeded, rejected.Failed));
        Assert.All(rejected.Items, x => Assert.Equal("REJECTED", x.InstanceStatus));
        Assert.Equal("REJECTED", (await c.RApi.OkAsync(c.RApi.GetAsync<EstimateDto>($"/api/estimates/{e3}"))).Status);
        var hist = await c.RApi.OkAsync(c.RApi.GetAsync<InstanceDetail>($"/api/workflow/instances/{i1}"));
        Assert.Contains(hist.History, h => h.Action == "REJECT" && h.Comment == "Đơn giá chưa hợp lý");
    }

    /// <summary>V094 diagram: start → condition (Ngân sách | Điều chỉnh | else) ; Ngân sách → H1 → notify (R + H3) → H2 → approved ;
    /// Điều chỉnh → "Không duyệt" ; else → H3 (named person) → approved.</summary>
    private static object Diagram(Ctx c, string code, bool cycle = false) => new
    {
        workflowCode = code, workflowName = "Dự toán – sơ đồ " + code, documentType = "COST_ESTIMATE", projectId = c.Project.Id, priority = 0, isActive = true,
        steps = Array.Empty<object>(),
        graph = new
        {
            nodes = new object[]
            {
                new { id = "start", type = "start", x = 0, y = 0 },
                new
                {
                    id = "c1", type = "condition", x = 150, y = 0, name = "Loại dự toán",
                    branches = new object[]
                    {
                        new { id = "b1", label = "Ngân sách", conditions = new[] { new { field = "estimateType", @operator = "eq", values = new[] { "BUDGET" } } } },
                        new { id = "b2", label = "Điều chỉnh", conditions = new[] { new { field = "estimateType", @operator = "eq", values = new[] { "REVISED" } } } },
                    },
                },
                new { id = "a1", type = "approval", x = 300, y = 0, name = "Trưởng phòng duyệt", step = new { stepName = "x", approvalMode = "ANY", approverType = "LINE_MANAGER", managerLevel = 1, slaHours = 24, allowDelegate = true } },
                new { id = "n1", type = "notify", x = 400, y = 0, name = "Báo người trình", notify = new { toRequester = true, userId = c.H3.Id, message = "Đã qua trưởng phòng" } },
                new { id = "a2", type = "approval", x = 500, y = 0, name = "Giám đốc khối duyệt", step = new { stepName = "x", approvalMode = "ANY", approverType = "LINE_MANAGER", managerLevel = 2, allowDelegate = true } },
                new { id = "a3", type = "approval", x = 300, y = 200, name = "Tổng giám đốc duyệt", step = new { stepName = "x", approvalMode = "ANY", approverType = "USER", approverUserId = c.H3.Id, allowDelegate = true } },
                new { id = "ok", type = "approved", x = 700, y = 0 },
                new { id = "no", type = "rejected", x = 300, y = 400 },
            },
            edges = new object[]
            {
                new { source = "start", target = "c1" },
                new { source = "c1", sourceHandle = "b1", target = "a1" },
                new { source = "c1", sourceHandle = "b2", target = "no" },
                new { source = "c1", sourceHandle = "else", target = "a3" },
                new { source = "a1", target = "n1" },
                new { source = "n1", target = "a2" },
                new { source = "a2", target = cycle ? "a1" : "ok" },
                new { source = "a3", target = "ok" },
            },
        },
    };

    [Fact]
    public async Task A_diagram_routes_each_document_by_its_condition_branch_notifies_on_the_way_and_refuses_a_rejected_branch()
    {
        var c = await SetupAsync();
        var bad = await c.Admin.PostAsync<DefinitionDto>("/api/workflow/definitions", Diagram(c, TestData.Unique("WFG"), cycle: true));
        Assert.Equal(HttpStatusCode.BadRequest, bad.Status);
        Assert.True(bad.Error!.Message.Contains("vòng lặp"), bad.Body);

        var def = await c.Admin.OkAsync(c.Admin.PostAsync<DefinitionDto>("/api/workflow/definitions", Diagram(c, TestData.Unique("WFG"))));
        Assert.NotNull(def.Graph);
        // approval nodes become steps numbered in diagram order: a1 (x 300, y 0), a3 (x 300, y 200), a2 (x 500)
        Assert.Equal([("a1", 1, "Trưởng phòng duyệt"), ("a3", 2, "Tổng giám đốc duyệt"), ("a2", 3, "Giám đốc khối duyệt")],
            def.Steps.Select(s => (s.NodeId!, s.StepNo, s.StepName)));
        Assert.Equal("Loại dự toán = Ngân sách", def.Graph!.Nodes!.Single(n => n.Id == "c1").Branches![0].ConditionText);

        // Ngân sách: H1 → (notify R + H3) → H2 → approved; H3 never gets a task
        var (estA, instA) = await SubmitEstimateAsync(c, "BUDGET", 5m);
        await using (var db = f.OpenDb())
            Assert.Equal("[\"start\",\"c1\",\"a1\",\"n1\",\"a2\",\"ok\"]", await db.ExecuteScalarAsync<string>("SELECT RouteJson FROM wf.WorkflowInstance WHERE Id = @instA", new { instA }));
        Assert.Equal(1, Assert.Single(await Tasks(c.H1Api), t => t.InstanceId == instA).StepNo);
        await Commercial.ApproveAsync(c.H1Api, instA);
        await using (var db = f.OpenDb())
        {
            var notified = (await db.QueryAsync<long>("SELECT UserId FROM core.Notification WHERE EntityName = N'wf.WorkflowInstance' AND EntityId = @instA AND Title LIKE N'Đã qua trưởng phòng:%'",
                new { instA })).Order().ToList();
            Assert.Equal(new[] { c.R.Id, c.H3.Id }.Order(), notified);
        }
        Assert.Equal(3, Assert.Single(await Tasks(c.H2Api), t => t.InstanceId == instA).StepNo);
        Assert.DoesNotContain(await Tasks(c.H3Api), t => t.InstanceId == instA);
        await Commercial.ApproveAsync(c.H2Api, instA);
        Assert.Equal("APPROVED", (await c.RApi.OkAsync(c.RApi.GetAsync<EstimateDto>($"/api/estimates/{estA}"))).Status);
        var hist = await c.RApi.OkAsync(c.RApi.GetAsync<InstanceDetail>($"/api/workflow/instances/{instA}"));
        Assert.Contains(hist.History, h => h.Action == "NOTIFY" && h.Comment!.Contains("2 người"));

        // else branch (Dự thầu): straight to the named person H3
        var (_, instB) = await SubmitEstimateAsync(c, "TENDER", 5m);
        Assert.Equal(2, Assert.Single(await Tasks(c.H3Api), t => t.InstanceId == instB).StepNo);
        Assert.DoesNotContain(await Tasks(c.H1Api), t => t.InstanceId == instB);

        // Điều chỉnh leads to "Không duyệt": the submission is refused and nothing is left pending
        var e = await c.RApi.OkAsync(c.RApi.PostAsync<EstimateDto>("/api/estimates", new { boqId = c.BoqId, estimateType = "REVISED", overheadPct = 5m, profitPct = 5m, vatPct = 8m }));
        var refused = await c.RApi.PostAsync<EstimateDto>($"/api/estimates/{e.Id}/submit", new { note = (string?)null });
        Assert.Equal(("ROUTE_REJECTED", HttpStatusCode.UnprocessableEntity), (refused.Error!.Code, refused.Status));
        Assert.Equal("DRAFT", (await c.RApi.OkAsync(c.RApi.GetAsync<EstimateDto>($"/api/estimates/{e.Id}"))).Status);

        // simulation shows the same route, the branch taken and only the steps on it
        SimulationResult Sim(string type) => c.Admin.OkAsync(c.Admin.PostAsync<SimulationResult>("/api/workflow/simulate", new
        {
            documentType = "COST_ESTIMATE", amount = 2_000_000m, projectId = c.Project.Id, requesterUserId = c.R.Id, definitionId = def.Id,
            values = new Dictionary<string, string> { ["estimateType"] = type },
        })).GetAwaiter().GetResult();
        var budget = Sim("BUDGET");
        Assert.Equal(("APPROVED", true), (budget.Outcome, budget.CanSubmit));
        Assert.Equal(["Trưởng phòng duyệt", "Giám đốc khối duyệt"], budget.Steps.Select(s => s.StepName));
        Assert.Equal("Ngân sách", budget.Route!.Single(r => r.NodeId == "c1").Branch);
        Assert.Equal(["start", "c1", "a1", "n1", "a2", "ok"], budget.Route!.Select(r => r.NodeId));
        var revised = Sim("REVISED");
        Assert.Equal(("REJECTED", false), (revised.Outcome, revised.CanSubmit));
        Assert.Contains(revised.Warnings, w => w.Contains("ROUTE_REJECTED"));
        Assert.Empty(revised.Steps);
        Assert.Equal("Trường hợp khác", Sim("TENDER").Route!.Single(r => r.NodeId == "c1").Branch);
    }
}
