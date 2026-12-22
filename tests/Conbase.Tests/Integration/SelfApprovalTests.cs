using Conbase.Application.Admin;
using Conbase.Application.Auth;
using Conbase.Application.Estimates;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// 22/12/2026 (chủ sản phẩm): người trình được tự duyệt chứng từ của mình khi được phân quyền wf.approval.self – theo phạm vi của chứng từ.
/// Không có quyền (hoặc quyền ở dự án khác) → vẫn tách người trình khỏi người duyệt như trước. Kèm: vai trò mẫu kế toán có eqp.equipment.manage.
/// </summary>
[Collection("api")]
public class SelfApprovalTests(ConbaseFactory f)
{
    [Fact]
    public async Task Submitter_approves_own_document_only_with_self_approve_permission_in_scope()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        var m3 = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "M3").Id;
        var r = await TestData.CreateUserAsync(f, admin, "selfr", [("QS", "PROJECT", project.Id)]);

        await admin.OkAsync(admin.PostAsync<DefinitionDto>("/api/workflow/definitions", new
        {
            workflowCode = TestData.Unique("SELF"), workflowName = "Dự toán – người lập duyệt", documentType = "COST_ESTIMATE", projectId = project.Id,
            priority = 0, isActive = true,
            steps = new object[] { new { stepNo = 1, stepName = "Người lập duyệt", approvalMode = "ANY", approverType = "USER", approverUserId = r.Id, slaHours = 24, allowDelegate = true } },
        }));
        var boq = await admin.OkAsync(admin.PostAsync<BoqDetail>("/api/boqs", new { boqName = "BOQ tự duyệt", boqType = "CONTRACT", projectId = project.Id, currencyCode = "VND" }));
        await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{boq.Id}/items", new
        {
            itemNo = "1", itemType = "WORK", description = "Bê tông móng", uomId = m3, quantity = 10m, unitPrice = 1_000_000m, sortOrder = 1,
        }));
        await EstimateReview.ApproveBoqAsync(admin, director, boq.Id);
        var rApi = await f.LoginAsync(r.UserName, TestData.Password);

        // A: no wf.approval.self → the submitter is not an approver → nobody left on the step
        var estA = await rApi.OkAsync(rApi.PostAsync<EstimateDto>("/api/estimates", await EstimateCalcKit.BodyAsync(admin, boq.Id, "BUDGET", 5m, 5m, 8m)));
        Assert.Equal("NO_APPROVER", (await rApi.PostAsync<EstimateDto>($"/api/estimates/{estA.Id}/submit", new { note = (string?)null })).Error!.Code);

        // B: the permission granted on ANOTHER project does not count for this document
        var role = await admin.OkAsync(admin.PostAsync<RoleDetail>("/api/admin/roles", new
        {
            roleCode = TestData.Unique("SELFAP"), roleName = "Tự duyệt chứng từ", description = (string?)null, permissions = new[] { Permissions.Workflow.SelfApprove },
        }));
        await admin.OkAsync(admin.PostAsync<RoleAssignmentDto>($"/api/admin/users/{r.Id}/roles", new { roleId = role.Id, scopeType = "PROJECT", companyId = (long?)null, projectId = other.Id }));
        Assert.Equal("NO_APPROVER", (await rApi.PostAsync<EstimateDto>($"/api/estimates/{estA.Id}/submit", new { note = (string?)null })).Error!.Code);
        Assert.Equal("DRAFT", (await rApi.OkAsync(rApi.GetAsync<EstimateDto>($"/api/estimates/{estA.Id}"))).Status);

        // C: granted on this project → the submitter gets the task and approves their own estimate
        await admin.OkAsync(admin.PostAsync<RoleAssignmentDto>($"/api/admin/users/{r.Id}/roles", new { roleId = role.Id, scopeType = "PROJECT", companyId = (long?)null, projectId = project.Id }));
        var sent = await rApi.OkAsync(rApi.PostAsync<EstimateDto>($"/api/estimates/{estA.Id}/submit", new { note = (string?)null }));
        var detail = await Commercial.ApproveAsync(rApi, sent.WorkflowInstanceId!.Value);
        Assert.Equal("APPROVED", detail.Status);
        Assert.Equal("APPROVED", (await rApi.OkAsync(rApi.GetAsync<EstimateDto>($"/api/estimates/{estA.Id}"))).Status);
    }

    [Fact]
    public async Task Accountant_template_manages_equipment()
    {
        var admin = await f.LoginAsync();
        var acc = await TestData.CreateUserAsync(f, admin, "acceq", [("ACCOUNTANT", "COMPANY", null)]);
        var api = await f.LoginAsync(acc.UserName, TestData.Password);
        var me = await api.OkAsync(api.GetAsync<MeResponse>("/api/auth/me"));
        Assert.Contains(Permissions.Equipment.Manage, me.Permissions);
        Assert.DoesNotContain(Permissions.Workflow.SelfApprove, me.Permissions);
    }
}
