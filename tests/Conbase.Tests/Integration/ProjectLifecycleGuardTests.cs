using System.Net;
using Conbase.Application.Contracts;
using Conbase.Application.Projects;
using Conbase.Application.Workflow;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Project lifecycle guards: a cancelled project can never be re-activated by a pending activation request (H-01 / BUG-01), and a project cannot be
/// completed or closed while acceptances, payment claims, NCRs or final settlements are still open (M-09 / Q1 / BUG-04).
/// </summary>
[Collection("api")]
public class ProjectLifecycleGuardTests(ConbaseFactory f)
{
    private async Task<(ApiClient Admin, ApiClient Pm, ApiClient Dir, ProjectDetail Project, long InstanceId)> PendingActivationAsync(string tag)
    {
        var admin = await f.LoginAsync();
        var director = await TestData.CreateUserAsync(f, admin, "dir" + tag, [("DIRECTOR", "COMPANY", null)]);
        var pm = await TestData.CreateUserAsync(f, admin, "pm" + tag, [("PROJECT_MANAGER", "ASSIGNED_PROJECTS", null)]);
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id, pm.Id);
        var pmApi = await f.LoginAsync(pm.UserName, TestData.Password);
        var instanceId = await pmApi.OkAsync(pmApi.PostAsync<long>($"/api/projects/{project.Id}/submit-activation", null));
        var dirApi = await f.LoginAsync(director.UserName, TestData.Password);
        return (admin, pmApi, dirApi, project, instanceId);
    }

    private static async Task<long> TaskIdAsync(ApiClient dir, long instanceId)
    {
        var tasks = await dir.OkAsync(dir.GetAsync<PagedResult<TaskListItem>>("/api/workflow/tasks"));
        return tasks.Items.Single(t => t.InstanceId == instanceId).TaskId;
    }

    [Fact]
    public async Task Cancelling_a_project_withdraws_its_pending_activation_and_it_cannot_be_reactivated()
    {
        var (admin, _, dir, project, instanceId) = await PendingActivationAsync("c");
        var taskId = await TaskIdAsync(dir, instanceId);

        var cancelled = await admin.OkAsync(admin.PostAsync<ProjectDetail>($"/api/projects/{project.Id}/status", new { status = "CANCELLED", reason = "CĐT dừng dự án" }));
        Assert.Equal("CANCELLED", cancelled.Status);

        await using (var db = f.OpenDb())
        {
            Assert.Equal("CANCELLED", await db.ExecuteScalarAsync<string>("SELECT Status FROM wf.WorkflowInstance WHERE Id = @instanceId", new { instanceId }));
            Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM wf.WorkflowTask WHERE InstanceId = @instanceId AND Status = N'PENDING'", new { instanceId }));
        }

        // the approver's old task is closed – approving it no longer re-activates the project
        var approve = await dir.PostAsync<InstanceDetail>($"/api/workflow/tasks/{taskId}/act", new { action = "APPROVE", comment = "Đồng ý" });
        Assert.NotEqual(HttpStatusCode.OK, approve.Status);
        Assert.Equal("CANCELLED", (await admin.OkAsync(admin.GetAsync<ProjectDetail>($"/api/projects/{project.Id}"))).Status);
    }

    [Fact]
    public async Task Approving_activation_of_a_project_no_longer_in_planning_is_refused()
    {
        var (admin, _, dir, project, instanceId) = await PendingActivationAsync("g");
        var taskId = await TaskIdAsync(dir, instanceId);
        // the project left PLANNING by another path while the request was pending (legacy data / data fix)
        await using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE prj.Project SET Status = N'CANCELLED' WHERE Id = @id", new { id = project.Id });

        var approve = await dir.PostAsync<InstanceDetail>($"/api/workflow/tasks/{taskId}/act", new { action = "APPROVE", comment = "Đồng ý" });
        Assert.Equal("INVALID_STATUS", approve.Error?.Code);
        Assert.Equal("CANCELLED", (await admin.OkAsync(admin.GetAsync<ProjectDetail>($"/api/projects/{project.Id}"))).Status);
        await using (var db = f.OpenDb())
            Assert.Equal("PENDING", await db.ExecuteScalarAsync<string>("SELECT Status FROM wf.WorkflowInstance WHERE Id = @instanceId", new { instanceId }));
    }

    [Fact]
    public async Task Project_cannot_be_completed_or_closed_while_documents_are_open()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var contract = await admin.OkAsync(admin.PostAsync<ContractDetail>("/api/contracts", new
        {
            contractType = "INVESTOR", projectId = project.Id, partnerId = investor.Id, contractName = "Hợp đồng " + TestData.Unique("C"), signedDate = "2026-01-10",
            currencyCode = "VND", originalValue = 1_000_000_000m, vatRate = 8m, advancePercent = 0m, retentionPercent = 5m, warrantyMonths = 12, pricingType = "LUMP_SUM",
        }));
        var p = new { id = project.Id, contractId = contract.Id, no = TestData.Unique("X") };
        await using (var db = f.OpenDb())
        {
            await db.ExecuteAsync("UPDATE prj.Project SET Status = N'ACTIVE' WHERE Id = @id", p);
            await db.ExecuteAsync("""
                INSERT acp.Acceptance(TenantId, CompanyId, AcceptanceNo, AcceptanceType, ProjectId, AcceptanceDate, Status)
                SELECT TenantId, CompanyId, N'NT-' + @no, N'WORK', Id, '2026-06-01', N'PENDING_APPROVAL' FROM prj.Project WHERE Id = @id;
                INSERT acp.PaymentClaim(TenantId, CompanyId, ClaimNo, ContractId, ProjectId, Direction, PeriodNo, ClaimDate, Status)
                SELECT TenantId, CompanyId, N'TT-' + @no, @contractId, Id, N'RECEIVABLE', 1, '2026-06-02', N'SUBMITTED' FROM prj.Project WHERE Id = @id;
                INSERT ops.NonConformance(TenantId, CompanyId, ProjectId, NcrNo, Description, Severity, Status)
                SELECT TenantId, CompanyId, Id, N'NCR-' + @no, N'Nứt dầm', N'MAJOR', N'OPEN' FROM prj.Project WHERE Id = @id;
                INSERT acp.FinalSettlement(TenantId, CompanyId, ContractId, SettlementDate, ContractValue, VariationValue, AcceptedValue, PaidValue, RetentionValue, FinalValue, Status)
                SELECT TenantId, CompanyId, @contractId, '2026-06-03', 0, 0, 0, 0, 0, 0, N'DRAFT' FROM prj.Project WHERE Id = @id;
                """, p);
        }

        var blocked = await admin.PostAsync<ProjectDetail>($"/api/projects/{project.Id}/status", new { status = "COMPLETED" });
        Assert.Equal("PROJECT_HAS_OPEN_ITEMS", blocked.Error?.Code);
        Assert.Contains("1 biên bản nghiệm thu", blocked.Error!.Message);
        Assert.Contains("1 hồ sơ thanh toán", blocked.Error.Message);
        Assert.Contains("1 NCR", blocked.Error.Message);
        Assert.Contains("1 quyết toán", blocked.Error.Message);
        Assert.Equal("ACTIVE", (await admin.OkAsync(admin.GetAsync<ProjectDetail>($"/api/projects/{project.Id}"))).Status);

        // closing out every document one by one: only when none is left the project completes
        await using (var db = f.OpenDb())
        {
            await db.ExecuteAsync("UPDATE acp.Acceptance SET Status = N'APPROVED' WHERE ProjectId = @id", p);
            await db.ExecuteAsync("UPDATE acp.PaymentClaim SET Status = N'CERTIFIED' WHERE ProjectId = @id", p);
            await db.ExecuteAsync("UPDATE ops.NonConformance SET Status = N'CLOSED' WHERE ProjectId = @id", p);
        }
        var still = await admin.PostAsync<ProjectDetail>($"/api/projects/{project.Id}/status", new { status = "COMPLETED" });
        Assert.Equal("PROJECT_HAS_OPEN_ITEMS", still.Error?.Code);
        Assert.DoesNotContain("nghiệm thu", still.Error!.Message);

        await using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE acp.FinalSettlement SET Status = N'APPROVED' WHERE ContractId = @contractId", p);
        var completed = await admin.OkAsync(admin.PostAsync<ProjectDetail>($"/api/projects/{project.Id}/status", new { status = "COMPLETED" }));
        Assert.Equal("COMPLETED", completed.Status);

        // a document reopened after completion (e.g. a late NCR) also blocks closing
        await using (var db = f.OpenDb())
            await db.ExecuteAsync("""
                INSERT ops.NonConformance(TenantId, CompanyId, ProjectId, NcrNo, Description, Severity, Status)
                SELECT TenantId, CompanyId, Id, N'NCR2-' + @no, N'Thấm sàn', N'MINOR', N'IN_PROGRESS' FROM prj.Project WHERE Id = @id
                """, p);
        var close = await admin.PostAsync<ProjectDetail>($"/api/projects/{project.Id}/status", new { status = "CLOSED" });
        Assert.Equal("PROJECT_HAS_OPEN_ITEMS", close.Error?.Code);
        await using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE ops.NonConformance SET Status = N'CLOSED' WHERE ProjectId = @id", p);
        Assert.Equal("CLOSED", (await admin.OkAsync(admin.PostAsync<ProjectDetail>($"/api/projects/{project.Id}/status", new { status = "CLOSED" }))).Status);
    }
}
