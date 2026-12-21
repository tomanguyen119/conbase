using Dapper;
using Conbase.Application.Contracts;
using Conbase.Application.Finance;
using Conbase.Application.Workflow;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Đợt 1 – D1-02: chốt chặn nghiệm thu.
/// H-08 / Q1: chỉ lập mới khi dự án ACTIVE; biên bản đã lập trước khi tạm dừng vẫn sửa / trình / duyệt được khi ON_HOLD; dự án đã đóng thì không.
/// M-07: nghiệm thu nội bộ kiểm lại lũy kế ≤ BOQ khi trình (đã duyệt + đang chờ duyệt) và khi duyệt (đã duyệt), có khóa hạng mục BOQ.
/// M-08 / Q2: lũy kế nghiệm thu theo hạng mục BOQ không vượt khối lượng hiện trường đã xác nhận (ops.ProgressEntry VERIFIED) – chặn mặc định;
/// chỉ vượt khi có lý do và chính sách dự án SECOND_APPROVER, và khi duyệt phải có ≥ 2 người duyệt khác người lập.
/// </summary>
[Collection("api")]
public class AcceptanceGuardTests(ConbaseFactory f)
{
    private static object Internal(long projectId, long boqItemId, decimal qty, string? overSiteReason = null, string? rowVersion = null) => new
    {
        acceptanceType = "WORK", projectId, contractId = (long?)null, rowVersion, overSiteReason,
        lines = new[] { new { boqItemId, quantity = qty, note = (string?)null } },
    };

    private static async Task SetProjectStatusAsync(ConbaseFactory f, long projectId, string status)
    {
        await using var db = f.OpenDb();
        await db.ExecuteAsync("UPDATE prj.Project SET Status = @status WHERE Id = @projectId", new { projectId, status });
    }

    /// <summary>Khối lượng hiện trường đã xác nhận (tạo thẳng trong CSDL – luồng báo cáo / xác nhận tiến độ đã có test riêng).</summary>
    private static async Task VerifiedProgressAsync(ConbaseFactory f, long projectId, long boqItemId, decimal qty, string status = "VERIFIED")
    {
        await using var db = f.OpenDb();
        await db.ExecuteAsync("""
            DECLARE @u bigint = (SELECT TOP 1 Id FROM core.AppUser ORDER BY Id);
            INSERT ops.ProgressEntry(TenantId, CompanyId, ProjectId, BoqItemId, EntryDate, Quantity, ReportedBy, VerifiedBy, Status)
            SELECT p.TenantId, p.CompanyId, p.Id, @boqItemId, CAST(SYSUTCDATETIME() AS date), @qty, @u, CASE WHEN @status = N'VERIFIED' THEN @u END, @status
            FROM prj.Project p WHERE p.Id = @projectId
            """, new { projectId, boqItemId, qty, status });
    }

    [Fact]
    public async Task H08_existing_acceptance_can_be_edited_submitted_and_approved_on_hold_but_none_is_created_and_closed_projects_are_refused()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var item = boq.Items.Single(i => i.ItemNo == "A.1").Id;

        var a = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>("/api/acceptances", Internal(project.Id, item, 10m)));
        var b = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>("/api/acceptances", Internal(project.Id, item, 5m)));

        await SetProjectStatusAsync(f, project.Id, "ON_HOLD");
        // no new acceptance while the project is on hold
        Assert.Equal("PROJECT_NOT_ACTIVE", (await admin.PostAsync<AcceptanceDetail>("/api/acceptances", Internal(project.Id, item, 1m))).Error!.Code);
        // the one made before the hold is corrected, submitted and approved
        a = await admin.OkAsync(admin.PutAsync<AcceptanceDetail>($"/api/acceptances/{a.Id}", Internal(project.Id, item, 12m, rowVersion: a.RowVersion)));
        Assert.Equal(12m, a.Lines.Single().CurrentQuantity);
        a = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>($"/api/acceptances/{a.Id}/submit", null));
        await Commercial.ApproveAsync(director, a.WorkflowInstanceId!.Value);
        Assert.Equal("APPROVED", (await admin.OkAsync(admin.GetAsync<AcceptanceDetail>($"/api/acceptances/{a.Id}"))).Status);

        // a closed project takes no more acceptance submissions
        await SetProjectStatusAsync(f, project.Id, "CLOSED");
        Assert.Equal("PROJECT_NOT_ACTIVE", (await admin.PostAsync<AcceptanceDetail>($"/api/acceptances/{b.Id}/submit", null)).Error!.Code);
        Assert.Equal("DRAFT", (await admin.OkAsync(admin.GetAsync<AcceptanceDetail>($"/api/acceptances/{b.Id}"))).Status);

        // nor approvals: b submitted while active, the project is cancelled before the decision
        await SetProjectStatusAsync(f, project.Id, "ACTIVE");
        b = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>($"/api/acceptances/{b.Id}/submit", null));
        await SetProjectStatusAsync(f, project.Id, "CANCELLED");
        var tasks = await director.OkAsync(director.GetAsync<Conbase.Shared.PagedResult<TaskListItem>>("/api/workflow/tasks?pageSize=200"));
        var task = Assert.Single(tasks.Items, t => t.InstanceId == b.WorkflowInstanceId);
        var act = await director.PostAsync<InstanceDetail>($"/api/workflow/tasks/{task.TaskId}/act", new { action = "APPROVE", comment = "Đồng ý" });
        Assert.Equal("PROJECT_NOT_ACTIVE", act.Error!.Code);
        Assert.Equal("PENDING_APPROVAL", (await admin.OkAsync(admin.GetAsync<AcceptanceDetail>($"/api/acceptances/{b.Id}"))).Status);
    }

    [Fact]
    public async Task M07_internal_acceptances_are_rechecked_against_the_boq_at_submit_and_at_approval()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var item = boq.Items.Single(i => i.ItemNo == "A.1").Id; // BOQ 100 m³

        // two drafts, each within the BOQ on its own (only approved quantities are counted while drafting)
        var a = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>("/api/acceptances", Internal(project.Id, item, 80m)));
        var b = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>("/api/acceptances", Internal(project.Id, item, 70m)));
        a = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>($"/api/acceptances/{a.Id}/submit", null));
        // 80 waiting + 70 > 100: refused at submission
        Assert.Equal("ACCEPTANCE_EXCEEDS_BOQ", (await admin.PostAsync<AcceptanceDetail>($"/api/acceptances/{b.Id}/submit", null)).Error!.Code);
        Assert.Equal("DRAFT", (await admin.OkAsync(admin.GetAsync<AcceptanceDetail>($"/api/acceptances/{b.Id}"))).Status);

        // data submitted before this check (both waiting): the first approval passes, the second is refused at approval
        await using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE acp.Acceptance SET Status = N'DRAFT' WHERE Id = @Id", new { a.Id });
        b = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>($"/api/acceptances/{b.Id}/submit", null));
        await using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE acp.Acceptance SET Status = N'PENDING_APPROVAL' WHERE Id = @Id", new { a.Id });
        await Commercial.ApproveAsync(director, a.WorkflowInstanceId!.Value);
        var tasks = await director.OkAsync(director.GetAsync<Conbase.Shared.PagedResult<TaskListItem>>("/api/workflow/tasks?pageSize=200"));
        var task = Assert.Single(tasks.Items, t => t.InstanceId == b.WorkflowInstanceId);
        var act = await director.PostAsync<InstanceDetail>($"/api/workflow/tasks/{task.TaskId}/act", new { action = "APPROVE", comment = "Đồng ý" });
        Assert.Equal("ACCEPTANCE_EXCEEDS_BOQ", act.Error!.Code);
        Assert.Equal("PENDING_APPROVAL", (await admin.OkAsync(admin.GetAsync<AcceptanceDetail>($"/api/acceptances/{b.Id}"))).Status);
        await using (var db = f.OpenDb())
            Assert.Equal(80m, await db.ExecuteScalarAsync<decimal>("""
                SELECT SUM(l.CurrentQuantity) FROM acp.AcceptanceLine l JOIN acp.Acceptance x ON x.Id = l.AcceptanceId
                WHERE x.ProjectId = @p AND x.IsInternal = 1 AND x.Status = N'APPROVED' AND l.BoqItemId = @item
                """, new { p = project.Id, item }));
    }

    [Fact]
    public async Task M08_acceptance_is_capped_by_the_verified_site_quantity_unless_overridden_with_a_reason_and_a_second_approver()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var item = boq.Items.Single(i => i.ItemNo == "A.1").Id;  // BOQ 100 m³
        var lean = boq.Items.Single(i => i.ItemNo == "A.2").Id;  // BOQ 20 m³, no site report: not capped by site quantity

        // site: 40 m³ verified, 30 m³ more only submitted (not verified)
        await VerifiedProgressAsync(f, project.Id, item, 40m);
        await VerifiedProgressAsync(f, project.Id, item, 30m, "SUBMITTED");

        var over = await admin.PostAsync<AcceptanceDetail>("/api/acceptances", Internal(project.Id, item, 50m));
        Assert.Equal("ACCEPTANCE_EXCEEDS_SITE_QUANTITY", over.Error!.Code);
        // a reason alone is not enough: the project policy blocks by default
        Assert.Equal("ACCEPTANCE_EXCEEDS_SITE_QUANTITY",
            (await admin.PostAsync<AcceptanceDetail>("/api/acceptances", Internal(project.Id, item, 50m, "Đo bóc lại hiện trường"))).Error!.Code);
        Assert.Equal("BLOCK", (await admin.OkAsync(admin.GetAsync<AcceptanceSitePolicyDto>($"/api/acceptances/site-policy/{project.Id}"))).AcceptanceOverSiteRule);
        // within the site quantity, and items without site reports, are accepted as before
        var ok = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>("/api/acceptances", Internal(project.Id, item, 40m)));
        Assert.False(ok.OverSiteQuantity);
        await admin.OkAsync(admin.PostAsync<AcceptanceDetail>("/api/acceptances", Internal(project.Id, lean, 10m)));

        // the contract stream is capped too: a subcontract on the same item cannot accept more than the site verified
        var (sub, _) = await Commercial.SupplierAsync(f, admin, "Thầu phụ bê tông", "SUBCONTRACTOR");
        var contract = await Fin.ContractAsync(admin, director, "SUBCONTRACT", project.Id, sub.PartnerId, [(item, 100m, 1_500_000m)], 8m, 0m, 5m);
        var subOver = await admin.PostAsync<AcceptanceDetail>("/api/acceptances", new
        {
            acceptanceType = "SUBCONTRACTOR", projectId = project.Id, contractId = contract.Id, lines = new[] { new { boqItemId = item, quantity = 45m, note = (string?)null } },
        });
        Assert.Equal("ACCEPTANCE_EXCEEDS_SITE_QUANTITY", subOver.Error!.Code);

        // the project allows going over with a reason and a second approver
        var policy = await admin.OkAsync(admin.PutAsync<AcceptanceSitePolicyDto>($"/api/acceptances/site-policy/{project.Id}", new { acceptanceOverSiteRule = "SECOND_APPROVER" }));
        Assert.Equal("SECOND_APPROVER", policy.AcceptanceOverSiteRule);
        Assert.Equal("ACCEPTANCE_EXCEEDS_SITE_QUANTITY", (await admin.PostAsync<AcceptanceDetail>("/api/acceptances", Internal(project.Id, item, 50m))).Error!.Code);
        await admin.OkAsync(admin.PostAsync<AcceptanceDetail>($"/api/acceptances/{ok.Id}/cancel", null));
        var x = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>("/api/acceptances", Internal(project.Id, item, 50m, "Khối lượng thực tế đo lại lớn hơn báo cáo")));
        Assert.True(x.OverSiteQuantity);
        Assert.Equal("Khối lượng thực tế đo lại lớn hơn báo cáo", x.OverSiteReason);

        // one approver (the default single-step route) is not enough
        x = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>($"/api/acceptances/{x.Id}/submit", null));
        var tasks = await director.OkAsync(director.GetAsync<Conbase.Shared.PagedResult<TaskListItem>>("/api/workflow/tasks?pageSize=200"));
        var task = Assert.Single(tasks.Items, t => t.InstanceId == x.WorkflowInstanceId);
        var act = await director.PostAsync<InstanceDetail>($"/api/workflow/tasks/{task.TaskId}/act", new { action = "APPROVE", comment = "Đồng ý" });
        Assert.Equal("ACCEPTANCE_SECOND_APPROVER_REQUIRED", act.Error!.Code);
        await admin.OkAsync(admin.PostAsync<bool>($"/api/workflow/instances/{x.WorkflowInstanceId}/cancel", new { comment = "Trình lại theo quy trình 2 cấp" }));
        Assert.Equal("DRAFT", (await admin.OkAsync(admin.GetAsync<AcceptanceDetail>($"/api/acceptances/{x.Id}"))).Status);

        // a two-step route for over-site acceptances of this project (step condition on the declared field overSiteQuantity)
        var d1 = await TestData.CreateUserAsync(f, admin, "acd1", [("DIRECTOR", "TENANT", null)]);
        var d2 = await TestData.CreateUserAsync(f, admin, "acd2", [("DIRECTOR", "TENANT", null)]);
        var fields = await admin.OkAsync(admin.GetAsync<IReadOnlyList<ConditionField>>("/api/workflow/condition-fields?documentType=ACCEPTANCE"));
        Assert.Contains(fields, c => c.Field == "overSiteQuantity");
        await admin.OkAsync(admin.PostAsync<DefinitionDto>("/api/workflow/definitions", new
        {
            workflowCode = TestData.Unique("ACV"), workflowName = "Nghiệm thu vượt hiện trường – 2 người duyệt", documentType = "ACCEPTANCE", projectId = project.Id,
            priority = 0, isActive = true,
            steps = new object[]
            {
                new { stepNo = 1, stepName = "Chỉ huy trưởng", approvalMode = "ANY", approverType = "USER", approverUserId = d1.Id, slaHours = 24 },
                new { stepNo = 2, stepName = "Người duyệt thứ hai", approvalMode = "ANY", approverType = "USER", approverUserId = d2.Id, slaHours = 24 },
            },
        }));
        x = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>($"/api/acceptances/{x.Id}/submit", null));
        await Commercial.ApproveAsync(await f.LoginAsync(d1.UserName, TestData.Password), x.WorkflowInstanceId!.Value);
        await Commercial.ApproveAsync(await f.LoginAsync(d2.UserName, TestData.Password), x.WorkflowInstanceId!.Value);
        x = await admin.OkAsync(admin.GetAsync<AcceptanceDetail>($"/api/acceptances/{x.Id}"));
        Assert.Equal(("APPROVED", true), (x.Status, x.OverSiteQuantity));
    }
}
