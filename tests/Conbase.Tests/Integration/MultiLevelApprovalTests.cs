using Conbase.Application.Admin;
using Conbase.Application.Estimates;
using Conbase.Application.Workflow;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// V081 – multi-level approval chains (configured in wf, like the HR approval chains): the requester's manager (head of the requester's department, or
/// the next head above when the requester heads it), the head of the parent department, and a step that is approved automatically when its approver
/// already approved an earlier step of the same request. Exercised on COST_ESTIMATE with a definition scoped to one project, so other tests keep the
/// default single-step definition.
/// </summary>
[Collection("api")]
public class MultiLevelApprovalTests(ConbaseFactory f)
{
    [Fact]
    public async Task Requester_manager_then_parent_head_and_a_repeated_approver_is_skipped()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var m3 = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "M3").Id;

        // org: Khối (head H2) ⊃ Phòng (head H1) ∋ requester R
        var block = await admin.OkAsync(admin.PostAsync<DepartmentDto>("/api/admin/departments", new { departmentCode = TestData.Unique("KH"), departmentName = "Khối dự toán", status = "ACTIVE" }));
        var dept = await admin.OkAsync(admin.PostAsync<DepartmentDto>("/api/admin/departments",
            new { departmentCode = TestData.Unique("PD"), departmentName = "Phòng dự toán", parentDepartmentId = block.Id, status = "ACTIVE" }));
        var r = await TestData.CreateUserAsync(f, admin, "mlr", [("QS", "PROJECT", project.Id)]);
        var h1 = await TestData.CreateUserAsync(f, admin, "mlh1", [("QS", "PROJECT", project.Id)]);
        var h2 = await TestData.CreateUserAsync(f, admin, "mlh2", [("QS", "PROJECT", project.Id)]);
        await using (var db = f.OpenDb())
        {
            await db.ExecuteAsync("UPDATE core.Department SET HeadUserId = @h WHERE Id = @d", new { h = h2.Id, d = block.Id });
            await db.ExecuteAsync("UPDATE core.Department SET HeadUserId = @h WHERE Id = @d", new { h = h1.Id, d = dept.Id });
            await db.ExecuteAsync("UPDATE core.AppUser SET DepartmentId = @d WHERE Id IN @ids", new { d = dept.Id, ids = new[] { r.Id, h1.Id } });
            await db.ExecuteAsync("UPDATE core.AppUser SET DepartmentId = @d WHERE Id = @id", new { d = block.Id, id = h2.Id });
        }

        // the chain, for this project only
        var def = await admin.OkAsync(admin.PostAsync<DefinitionDto>("/api/workflow/definitions", new
        {
            workflowCode = TestData.Unique("ML"), workflowName = "Dự toán – 2 cấp quản lý", documentType = "COST_ESTIMATE", projectId = project.Id,
            priority = 0, isActive = true,
            steps = new object[]
            {
                new { stepNo = 1, stepName = "Quản lý trực tiếp", approvalMode = "ANY", approverType = "REQUESTER_MANAGER", slaHours = 24, allowDelegate = true },
                new { stepNo = 2, stepName = "Trưởng khối", approvalMode = "ANY", approverType = "PARENT_DEPARTMENT_HEAD", slaHours = 24, allowDelegate = true, skipIfApproved = true },
            },
        }));
        Assert.Equal(("PARENT_DEPARTMENT_HEAD", true), (def.Steps[1].ApproverType, def.Steps[1].SkipIfApproved));
        Assert.False(def.Steps[0].SkipIfApproved);

        var boq = await admin.OkAsync(admin.PostAsync<BoqDetail>("/api/boqs", new { boqName = "BOQ duyệt nhiều cấp", boqType = "CONTRACT", projectId = project.Id, currencyCode = "VND" }));
        await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{boq.Id}/items", new
        {
            itemNo = "1", itemType = "WORK", description = "Bê tông móng", uomId = m3, quantity = 10m, unitPrice = 1_000_000m, sortOrder = 1,
        }));
        await EstimateReview.ApproveBoqAsync(admin, director, boq.Id);
        var rApi = await f.LoginAsync(r.UserName, TestData.Password);
        var h1Api = await f.LoginAsync(h1.UserName, TestData.Password);
        var h2Api = await f.LoginAsync(h2.UserName, TestData.Password);
        async Task<List<TaskListItem>> Tasks(ApiClient api) => (await api.OkAsync(api.GetAsync<PagedResult<TaskListItem>>("/api/workflow/tasks?pageSize=200"))).Items.ToList();

        // A: R submits → step 1 goes to H1 (R's department head), step 2 to H2 (head of the parent department)
        var estA = await rApi.OkAsync(rApi.PostAsync<EstimateDto>("/api/estimates", new { boqId = boq.Id, estimateType = "BUDGET", overheadPct = 5m, profitPct = 5m, vatPct = 8m }));
        var sentA = await rApi.OkAsync(rApi.PostAsync<EstimateDto>($"/api/estimates/{estA.Id}/submit", new { note = (string?)null }));
        var instA = sentA.WorkflowInstanceId!.Value;
        Assert.DoesNotContain(await Tasks(h2Api), t => t.InstanceId == instA);
        await Commercial.ApproveAsync(h1Api, instA);
        Assert.Equal("PENDING_APPROVAL", (await rApi.OkAsync(rApi.GetAsync<EstimateDto>($"/api/estimates/{estA.Id}"))).Status);
        Assert.DoesNotContain(await Tasks(h1Api), t => t.InstanceId == instA);
        await Commercial.ApproveAsync(h2Api, instA);
        Assert.Equal("APPROVED", (await rApi.OkAsync(rApi.GetAsync<EstimateDto>($"/api/estimates/{estA.Id}"))).Status);
        var detailA = await rApi.OkAsync(rApi.GetAsync<InstanceDetail>($"/api/workflow/instances/{instA}"));
        Assert.Equal("APPROVED", detailA.Status);
        Assert.DoesNotContain(detailA.History, h => h.Action == "AUTO_APPROVE");

        // B: H1 (who heads the requester's department) submits → step 1 goes to the next head above (H2); step 2 is H2 again → approved automatically
        var estB = await h1Api.OkAsync(h1Api.PostAsync<EstimateDto>("/api/estimates", new { boqId = boq.Id, estimateType = "BUDGET", overheadPct = 4m, profitPct = 5m, vatPct = 8m }));
        var sentB = await h1Api.OkAsync(h1Api.PostAsync<EstimateDto>($"/api/estimates/{estB.Id}/submit", new { note = (string?)null }));
        var instB = sentB.WorkflowInstanceId!.Value;
        Assert.DoesNotContain(await Tasks(h1Api), t => t.InstanceId == instB);
        await Commercial.ApproveAsync(h2Api, instB);
        var detailB = await h1Api.OkAsync(h1Api.GetAsync<InstanceDetail>($"/api/workflow/instances/{instB}"));
        Assert.Equal("APPROVED", detailB.Status);
        var auto = Assert.Single(detailB.History, h => h.Action == "AUTO_APPROVE");
        Assert.Null(auto.ActorUserId);
        Assert.Contains("đã duyệt ở bước trước", auto.Comment);
        Assert.Equal("APPROVED", (await h1Api.OkAsync(h1Api.GetAsync<EstimateDto>($"/api/estimates/{estB.Id}"))).Status);

        // C: no head above the requester → the chain cannot start and nothing changes
        await using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE core.Department SET HeadUserId = NULL WHERE Id = @d", new { d = block.Id });
        var estC = await h1Api.OkAsync(h1Api.PostAsync<EstimateDto>("/api/estimates", new { boqId = boq.Id, estimateType = "BUDGET", overheadPct = 3m, profitPct = 5m, vatPct = 8m }));
        var failed = await h1Api.PostAsync<EstimateDto>($"/api/estimates/{estC.Id}/submit", new { note = (string?)null });
        Assert.Equal("NO_APPROVER", failed.Error!.Code);
        Assert.Equal("DRAFT", (await h1Api.OkAsync(h1Api.GetAsync<EstimateDto>($"/api/estimates/{estC.Id}"))).Status);
    }
}
