using System.Net;
using Conbase.Application.Construction;
using Conbase.Application.Contracts;
using Conbase.Application.Projects;
using Conbase.Application.Workflow;
using Conbase.Infrastructure.Jobs;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// D6-03 – project lifecycle (design 06 §2): configurable close conditions (closing scenario with blockers), Change Request applied to the WBS on approval,
/// baseline approval (one current baseline) and the schedule guard, weekly plan, closeout checklist with as-built documents, handover with the client
/// portal approval and the warranty-end reminder. Company settings are changed in a tenant of the test's own so nothing leaks to other tests.
/// </summary>
[Collection("api")]
public class ProjectLifecycleTests(ConbaseFactory f)
{
    private static readonly DateOnly Today = Conbase.Infrastructure.Services.SystemClock.BusinessDate(DateTime.UtcNow);
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    private async Task<(ApiClient Admin, ApiClient Director, string Tenant)> TenantAsync()
    {
        var (admin, code, _) = await IdentityKit.NewTenantAsync(f);
        var dir = await TestData.CreateUserAsync(f, admin, "dir", [("DIRECTOR", "TENANT", null)]);
        return (admin, await f.LoginAsync(dir.UserName, TestData.Password, code), code);
    }

    private async Task<ProjectDetail> ActiveProjectAsync(ApiClient admin)
    {
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        await using var db = f.OpenDb();
        await db.ExecuteAsync("UPDATE prj.Project SET Status = N'ACTIVE' WHERE Id = @Id", new { project.Id });
        return project;
    }

    private static async Task<WbsItemDto> WbsAsync(ApiClient api, long projectId, string code, DateOnly start, DateOnly end, decimal weight = 1m)
    {
        var p = await api.OkAsync(api.PostAsync<ProjectProgress>($"/api/projects/{projectId}/wbs", new
        {
            wbsCode = code, wbsName = "Hạng mục " + code, weight, plannedStart = D(start), plannedEnd = D(end),
        }));
        return p.Items.Single(i => i.WbsCode == code);
    }

    private static async Task<InstanceDetail> ActAsync(ApiClient approver, long instanceId, string action = "APPROVE") =>
        await approver.OkAsync(ActRawAsync(approver, instanceId, action));

    private static async Task<ApiClient.Result<InstanceDetail>> ActRawAsync(ApiClient approver, long instanceId, string action = "APPROVE")
    {
        var tasks = await approver.OkAsync(approver.GetAsync<PagedResult<Conbase.Application.Workflow.TaskListItem>>("/api/workflow/tasks?pageSize=200"));
        var task = Assert.Single(tasks.Items, t => t.InstanceId == instanceId);
        return await approver.PostAsync<InstanceDetail>($"/api/workflow/tasks/{task.TaskId}/act", new { action, comment = "Ý kiến" });
    }

    // ------------------------------------------------------------------------------------------------------------------ scenario: closing with blockers
    [Fact]
    public async Task Closing_a_project_is_refused_while_blockers_remain_and_the_company_chooses_the_extra_checks()
    {
        var (admin, _, _) = await TenantAsync();
        var project = await ActiveProjectAsync(admin);
        var p = new { id = project.Id, no = TestData.Unique("X") };
        long ncrId, incidentId;
        await using (var db = f.OpenDb())
        {
            ncrId = await db.ExecuteScalarAsync<long>("""
                INSERT ops.NonConformance(TenantId, CompanyId, ProjectId, NcrNo, Description, Severity, Status)
                OUTPUT INSERTED.Id SELECT TenantId, CompanyId, Id, N'NCR-' + @no, N'Nứt dầm', N'MAJOR', N'OPEN' FROM prj.Project WHERE Id = @id
                """, p);
            incidentId = await db.ExecuteScalarAsync<long>("""
                INSERT ops.Incident(TenantId, CompanyId, ProjectId, IncidentNo, IncidentType, Severity, Description, IncidentAt, ReportedBy, Status)
                OUTPUT INSERTED.Id SELECT TenantId, CompanyId, Id, N'SC-' + @no, N'DAMAGE', N'LOW', N'Đổ giàn giáo', SYSUTCDATETIME(), CreatedBy, N'INVESTIGATING'
                FROM prj.Project WHERE Id = @id
                """, p);
        }

        // defaults: only the always-on rules (BAD-001/BAD-018) – unchanged code; the incident is not a blocker
        var settings = await admin.OkAsync(admin.GetAsync<ProjectLifecycleSettingsDto>("/api/project-lifecycle/settings"));
        Assert.False(settings.ScheduleChangeRequired);
        Assert.All(settings.CloseChecks, c => Assert.Equal(c.Locked, c.Enabled));
        var blocked = await admin.PostAsync<ProjectDetail>($"/api/projects/{project.Id}/status", new { status = "COMPLETED" });
        Assert.Equal("PROJECT_HAS_OPEN_ITEMS", blocked.Error?.Code);
        Assert.Equal(["ncrs"], blocked.Error!.Details!.Keys.ToArray());

        // the company switches the extra checks on; the core rules cannot be switched off
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<ProjectLifecycleSettingsDto>("/api/project-lifecycle/settings",
            new { scheduleChangeRequired = false, closeChecks = new Dictionary<string, bool> { ["ncrs"] = false } })).Status);
        settings = await admin.OkAsync(admin.PutAsync<ProjectLifecycleSettingsDto>("/api/project-lifecycle/settings",
            new { scheduleChangeRequired = false, closeChecks = new Dictionary<string, bool> { ["incidents"] = true, ["costSettlements"] = true, ["closeout"] = true } }));
        Assert.True(settings.CloseChecks.Single(c => c.Kind == "incidents").Enabled);

        var check = await admin.OkAsync(admin.GetAsync<ProjectCloseCheck>($"/api/projects/{project.Id}/close-check"));
        Assert.False(check.CanClose);
        Assert.Equal(["ncrs", "incidents", "closeout"], check.Blockers.Select(b => b.Kind).ToArray());

        blocked = await admin.PostAsync<ProjectDetail>($"/api/projects/{project.Id}/status", new { status = "COMPLETED" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, blocked.Status);
        Assert.Equal("PROJECT_CLOSE_BLOCKED", blocked.Error?.Code);
        var d = blocked.Error!.Details!;
        Assert.Equal([$"{ncrId}|NCR-{p.no}|OPEN"], d["ncrs"]);
        Assert.Equal([$"{incidentId}|SC-{p.no}|INVESTIGATING"], d["incidents"]);
        Assert.Equal(["0|Chưa lập checklist hồ sơ hoàn công|MISSING"], d["closeout"]);
        Assert.Contains("sự cố", blocked.Error.Message);

        // closeout checklist from a company template: an optional item does not block, a required one must be APPROVED with an as-built document
        var template = await admin.OkAsync(admin.PostAsync<CloseoutChecklistDto>("/api/project-lifecycle/closeout-templates", new
        {
            checklistName = "Hồ sơ hoàn công nội bộ", items = new[] { new { itemName = "Bản vẽ hoàn công", isRequired = true }, new { itemName = "Ảnh hiện trạng", isRequired = false } },
        }));
        var list = await admin.OkAsync(admin.PostAsync<CloseoutChecklistDto>($"/api/projects/{project.Id}/closeout-checklists", new { templateId = template.Id }));
        Assert.Equal(2, list.Items.Count);
        Assert.Equal(template.Id, list.SourceChecklistId);
        var drawing = list.Items.Single(i => i.IsRequired);
        long asBuiltId, otherDocId;
        await using (var db = f.OpenDb())
        {
            const string doc = """
                INSERT doc.Document(TenantId, CompanyId, ProjectId, DocumentNo, Title, Category) OUTPUT INSERTED.Id
                SELECT TenantId, CompanyId, Id, @docNo, N'Bản vẽ', @category FROM prj.Project WHERE Id = @id
                """;
            asBuiltId = await db.ExecuteScalarAsync<long>(doc, new { p.id, docNo = "HC-" + p.no, category = "ASBUILT" });
            otherDocId = await db.ExecuteScalarAsync<long>(doc, new { p.id, docNo = "KT-" + p.no, category = "TECHNICAL" });
        }
        var itemUrl = $"/api/projects/{project.Id}/closeout-checklists/{list.Id}/items/{drawing.Id}/status";
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CloseoutChecklistDto>(itemUrl, new { status = "SUBMITTED", rowVersion = drawing.RowVersion })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CloseoutChecklistDto>(itemUrl,
            new { status = "SUBMITTED", documentId = otherDocId, rowVersion = drawing.RowVersion })).Status);
        Assert.Equal("INVALID_TRANSITION", (await admin.PostAsync<CloseoutChecklistDto>(itemUrl,
            new { status = "APPROVED", documentId = asBuiltId, rowVersion = drawing.RowVersion })).Error?.Code);
        list = await admin.OkAsync(admin.PostAsync<CloseoutChecklistDto>(itemUrl, new { status = "SUBMITTED", documentId = asBuiltId, rowVersion = drawing.RowVersion }));
        drawing = list.Items.Single(i => i.Id == drawing.Id);
        Assert.Equal("HC-" + p.no, drawing.DocumentNo);
        check = await admin.OkAsync(admin.GetAsync<ProjectCloseCheck>($"/api/projects/{project.Id}/close-check"));
        Assert.Equal([$"{drawing.Id}|Hồ sơ hoàn công nội bộ – Bản vẽ hoàn công|SUBMITTED"], check.Blockers.Single(b => b.Kind == "closeout").Items
            .Select(i => $"{i.Id}|{i.DocNo}|{i.Status}").ToArray());
        list = await admin.OkAsync(admin.PostAsync<CloseoutChecklistDto>(itemUrl, new { status = "APPROVED", rowVersion = drawing.RowVersion }));
        Assert.Equal(1, list.ApprovedRequiredCount);
        // a submitted item cannot be deleted
        Assert.Equal("INVALID_STATUS", (await admin.DeleteAsync<CloseoutChecklistDto>(
            $"/api/projects/{project.Id}/closeout-checklists/{list.Id}/items/{drawing.Id}?rowVersion={Uri.EscapeDataString(list.Items.Single(i => i.Id == drawing.Id).RowVersion)}")).Error?.Code);

        // only the incident is left: still PROJECT_CLOSE_BLOCKED (a company check)
        await using (var db = f.OpenDb()) await db.ExecuteAsync("UPDATE ops.NonConformance SET Status = N'CLOSED' WHERE Id = @ncrId", new { ncrId });
        blocked = await admin.PostAsync<ProjectDetail>($"/api/projects/{project.Id}/status", new { status = "COMPLETED" });
        Assert.Equal("PROJECT_CLOSE_BLOCKED", blocked.Error?.Code);
        Assert.Equal(["incidents"], blocked.Error!.Details!.Keys.ToArray());

        await using (var db = f.OpenDb()) await db.ExecuteAsync("UPDATE ops.Incident SET Status = N'CLOSED' WHERE Id = @incidentId", new { incidentId });
        Assert.True((await admin.OkAsync(admin.GetAsync<ProjectCloseCheck>($"/api/projects/{project.Id}/close-check"))).CanClose);
        var done = await admin.OkAsync(admin.PostAsync<ProjectDetail>($"/api/projects/{project.Id}/status", new { status = "COMPLETED" }));
        Assert.Equal("COMPLETED", done.Status);
    }

    // ------------------------------------------------------------------------------------------------------------------ baseline + change request
    [Fact]
    public async Task Baseline_is_approved_through_the_workflow_and_dates_frozen_in_it_change_only_through_an_approved_change_request()
    {
        var (admin, director, _) = await TenantAsync();
        var project = await ActiveProjectAsync(admin);
        var a = await WbsAsync(admin, project.Id, "A", new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31));
        var b = await WbsAsync(admin, project.Id, "B", new DateOnly(2026, 4, 1), new DateOnly(2026, 4, 30));
        var baseUrl = $"/api/projects/{project.Id}/wbs/baselines";

        // a new baseline is a draft; approval makes it current, a later approved one replaces it as current
        var v1 = await admin.OkAsync(admin.PostAsync<WbsBaselineDto>(baseUrl, new { baselineName = "Kế hoạch gốc" }));
        Assert.Equal(("DRAFT", false), (v1.Status, v1.IsCurrent));
        Assert.Null(await admin.OkAsync(admin.GetAsync<WbsBaselineDto?>($"{baseUrl}/current")));
        v1 = await admin.OkAsync(admin.PostAsync<WbsBaselineDto>($"{baseUrl}/{v1.Id}/submit", null));
        Assert.Equal("PENDING", v1.Status);
        Assert.Equal("INVALID_STATUS", (await admin.PostAsync<WbsBaselineDto>($"{baseUrl}/{v1.Id}/submit", null)).Error?.Code);
        await ActAsync(director, v1.WorkflowInstanceId!.Value);
        var current = await admin.OkAsync(admin.GetAsync<WbsBaselineDto?>($"{baseUrl}/current"));
        Assert.Equal((v1.Id, "APPROVED", true), (current!.Id, current.Status, current.IsCurrent));

        // returned baseline goes back to draft
        var v2 = await admin.OkAsync(admin.PostAsync<WbsBaselineDto>(baseUrl, new { baselineName = "Điều chỉnh 1" }));
        v2 = await admin.OkAsync(admin.PostAsync<WbsBaselineDto>($"{baseUrl}/{v2.Id}/submit", null));
        await ActAsync(director, v2.WorkflowInstanceId!.Value, "REJECT");
        var all = await admin.OkAsync(admin.GetAsync<List<WbsBaselineDto>>(baseUrl));
        Assert.Equal("DRAFT", all.Single(x => x.Id == v2.Id).Status);
        v2 = await admin.OkAsync(admin.PostAsync<WbsBaselineDto>($"{baseUrl}/{v2.Id}/submit", null));
        await ActAsync(director, v2.WorkflowInstanceId!.Value);
        all = await admin.OkAsync(admin.GetAsync<List<WbsBaselineDto>>(baseUrl));
        Assert.Equal([v2.Id], all.Where(x => x.IsCurrent).Select(x => x.Id).ToArray());
        Assert.Equal("APPROVED", all.Single(x => x.Id == v1.Id).Status);

        var variance = await admin.OkAsync(admin.GetAsync<ScheduleVariance>($"/api/projects/{project.Id}/schedule-variance"));
        Assert.Equal(v2.Id, variance.Baseline!.Id);
        Assert.Equal(0, variance.Lines.Single(l => l.WbsItemId == a.Id).FinishSlipDays);

        // setting off (default): dates may still be edited directly
        object Edit(WbsItemDto w, DateOnly end, string? name = null) => new
        {
            wbsCode = w.WbsCode, wbsName = name ?? w.WbsName, weight = w.Weight, plannedStart = D(w.PlannedStart!.Value), plannedEnd = D(end),
        };
        b = (await admin.OkAsync(admin.PutAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs/{b.Id}", Edit(b, new DateOnly(2026, 5, 2))))).Items.Single(i => i.Id == b.Id);
        Assert.Equal(2, (await admin.OkAsync(admin.GetAsync<ScheduleVariance>($"/api/projects/{project.Id}/schedule-variance"))).Lines.Single(l => l.WbsItemId == b.Id).FinishSlipDays);

        // setting on: a date frozen in the approved baseline is refused, other fields are not
        await admin.OkAsync(admin.PutAsync<ProjectLifecycleSettingsDto>("/api/project-lifecycle/settings", new { scheduleChangeRequired = true }));
        var refused = await admin.PutAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs/{a.Id}", Edit(a, new DateOnly(2026, 4, 15)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.Status);
        Assert.Equal("WBS_SCHEDULE_CHANGE_REQUIRES_CR", refused.Error?.Code);
        await admin.OkAsync(admin.PutAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs/{a.Id}", Edit(a, a.PlannedEnd!.Value, "Móng (đổi tên)")));

        // a director (no prj.change.manage) cannot raise a change request
        var crUrl = $"/api/projects/{project.Id}/change-requests";
        object Cr(long wbsId, DateOnly newEnd, decimal? newWeight = null) => new
        {
            title = "Kéo dài móng do mưa", reason = "Mưa kéo dài 2 tuần",
            items = new[] { new { wbsItemId = wbsId, newEnd = D(newEnd), newWeight, unit = "m3", oldQuantity = 100m, newQuantity = 120m, estimatedCost = 50_000_000m } },
        };
        Assert.Equal(HttpStatusCode.Forbidden, (await director.PostAsync<ChangeRequestDto>(crUrl, Cr(a.Id, new DateOnly(2026, 4, 15)))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ChangeRequestDto>(crUrl, new { title = "Trống", items = Array.Empty<object>() })).Status);

        var cr = await admin.OkAsync(admin.PostAsync<ChangeRequestDto>(crUrl, Cr(a.Id, new DateOnly(2026, 4, 15), 3m)));
        Assert.Equal(("DRAFT", 1, 50_000_000m), (cr.Status, cr.ItemCount, cr.EstimatedCostTotal));
        Assert.Equal(new DateOnly(2026, 3, 31), cr.Items.Single().OldEnd);
        cr = await admin.OkAsync(admin.PostAsync<ChangeRequestDto>($"{crUrl}/{cr.Id}/submit", new { rowVersion = cr.RowVersion }));
        Assert.Equal("PENDING", cr.Status);

        // one pending request per WBS item
        var other = await admin.OkAsync(admin.PostAsync<ChangeRequestDto>(crUrl, Cr(a.Id, new DateOnly(2026, 4, 20))));
        Assert.Equal("CHANGE_REQUEST_OVERLAP", (await admin.PostAsync<ChangeRequestDto>($"{crUrl}/{other.Id}/submit", new { rowVersion = other.RowVersion })).Error?.Code);
        await admin.OkAsync(admin.PostAsync<ChangeRequestDto>($"{crUrl}/{other.Id}/cancel", new { rowVersion = other.RowVersion }));

        // approval applies the new end date and weight to the WBS
        await ActAsync(director, cr.WorkflowInstanceId!.Value);
        cr = await admin.OkAsync(admin.GetAsync<ChangeRequestDto>($"{crUrl}/{cr.Id}"));
        Assert.Equal("APPROVED", cr.Status);
        var wbs = await admin.OkAsync(admin.GetAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs"));
        var aNow = wbs.Items.Single(i => i.Id == a.Id);
        Assert.Equal((new DateOnly(2026, 3, 1), new DateOnly(2026, 4, 15), 3m), (aNow.PlannedStart!.Value, aNow.PlannedEnd!.Value, aNow.Weight));
        Assert.Equal(15, (await admin.OkAsync(admin.GetAsync<ScheduleVariance>($"/api/projects/{project.Id}/schedule-variance"))).Lines.Single(l => l.WbsItemId == a.Id).FinishSlipDays);

        // the WBS moved after submission: approval refused (CHANGE_REQUEST_STALE), the request stays pending
        var stale = await admin.OkAsync(admin.PostAsync<ChangeRequestDto>(crUrl, Cr(b.Id, new DateOnly(2026, 5, 20))));
        stale = await admin.OkAsync(admin.PostAsync<ChangeRequestDto>($"{crUrl}/{stale.Id}/submit", new { rowVersion = stale.RowVersion }));
        await using (var db = f.OpenDb()) await db.ExecuteAsync("UPDATE prj.WbsItem SET PlannedEnd = '2026-05-10' WHERE Id = @Id", new { b.Id });
        var act = await ActRawAsync(director, stale.WorkflowInstanceId!.Value);
        Assert.Equal("CHANGE_REQUEST_STALE", act.Error?.Code);
        Assert.Equal("PENDING", (await admin.OkAsync(admin.GetAsync<ChangeRequestDto>($"{crUrl}/{stale.Id}"))).Status);
        Assert.Equal(new DateOnly(2026, 5, 10), (await admin.OkAsync(admin.GetAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs"))).Items.Single(i => i.Id == b.Id).PlannedEnd);
        // rejected → back to draft
        await ActAsync(director, stale.WorkflowInstanceId!.Value, "REJECT");
        Assert.Equal("DRAFT", (await admin.OkAsync(admin.GetAsync<ChangeRequestDto>($"{crUrl}/{stale.Id}"))).Status);

        var listed = await admin.OkAsync(admin.GetAsync<List<ChangeRequestDto>>(crUrl));
        Assert.Equal(["APPROVED", "CANCELLED", "DRAFT"], listed.Select(x => x.Status).Order().ToArray());
    }

    // ------------------------------------------------------------------------------------------------------------------ weekly plan
    [Fact]
    public async Task Weekly_plan_lists_the_tasks_of_the_week()
    {
        var admin = await f.LoginAsync();
        var project = await ActiveProjectAsync(admin);
        var monday = WeeklyPlanService.WeekStartOf(new DateOnly(2026, 6, 10));
        Assert.Equal(new DateOnly(2026, 6, 8), monday);
        await using (var db = f.OpenDb())
        {
            const string sql = """
                INSERT prj.ProjectTask(TenantId, CompanyId, ProjectId, Title, StatusCode, Status, StartDate, DueDate)
                SELECT p.TenantId, p.CompanyId, p.Id, @title, @status, @status, @start, @due
                FROM prj.Project p WHERE p.Id = @id
                """;
            await db.ExecuteAsync(sql, new { id = project.Id, title = "Đổ bê tông sàn 2", status = "TODO", start = new DateTime(2026, 6, 5), due = new DateTime(2026, 6, 9) });
            await db.ExecuteAsync(sql, new { id = project.Id, title = "Nghiệm thu cốt thép", status = "DONE", start = new DateTime(2026, 6, 12), due = new DateTime(2026, 6, 12) });
            await db.ExecuteAsync(sql, new { id = project.Id, title = "Tuần sau", status = "TODO", start = new DateTime(2026, 6, 15), due = new DateTime(2026, 6, 16) });
            await db.ExecuteAsync(sql, new { id = project.Id, title = "Đã hủy", status = "CANCELLED", start = new DateTime(2026, 6, 9), due = new DateTime(2026, 6, 9) });
        }
        var plan = await admin.OkAsync(admin.GetAsync<WeeklyPlan>($"/api/projects/{project.Id}/weekly-plan?weekOf=2026-06-10"));
        Assert.Equal((monday, new DateOnly(2026, 6, 14)), (plan.WeekStart, plan.WeekEnd));
        Assert.Equal(["Đổ bê tông sàn 2", "Nghiệm thu cốt thép"], plan.Tasks.Select(t => t.Title).ToArray());
        Assert.Equal((2, 1), (plan.Total, plan.Done));
        Assert.True(plan.Tasks[0].Overdue == (Today > new DateOnly(2026, 6, 9)));
    }

    // ------------------------------------------------------------------------------------------------------------------ handover + warranty reminder
    [Fact]
    public async Task Handover_needs_the_client_approval_it_links_and_the_warranty_end_reminds_to_release_the_guarantee_once()
    {
        var admin = await f.LoginAsync();
        var project = await ActiveProjectAsync(admin);
        var investor = await TestData.CreateInvestorAsync(admin);
        var contract = await admin.OkAsync(admin.PostAsync<ContractDetail>("/api/contracts", new
        {
            contractType = "INVESTOR", projectId = project.Id, partnerId = investor.Id, contractName = "HĐ thi công " + TestData.Unique("C"), currencyCode = "VND",
            originalValue = 1_000_000_000m, vatRate = 8m, advancePercent = 0m, retentionPercent = 5m, warrantyMonths = 12, pricingType = "LUMP_SUM",
        }));
        var gNo = TestData.Unique("BLBH");
        await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/{contract.Id}/guarantees", new
        {
            guaranteeType = "WARRANTY", issuingBank = "Vietinbank CN Hà Nội", guaranteeNo = gNo, amount = 50_000_000m, issueDate = D(Today.AddDays(-400)),
            expiryDate = D(Today.AddDays(60)),
        }));
        long approvalId;
        await using (var db = f.OpenDb())
            approvalId = await db.ExecuteScalarAsync<long>("""
                INSERT cpt.Approval(TenantId, CompanyId, ProjectId, ApprovalNo, RequestType, Title, SubmittedBy, Status)
                OUTPUT INSERTED.Id SELECT TenantId, CompanyId, Id, @no, N'HANDOVER', N'Hồ sơ bàn giao', CreatedBy, N'PENDING' FROM prj.Project WHERE Id = @Id
                """, new { project.Id, no = TestData.Unique("PD") });

        var url = $"/api/projects/{project.Id}/handovers";
        var handoverDate = Today.AddMonths(-13);
        // the warranty period is what the company enters – none is preset
        var created = await admin.OkAsync(admin.PostAsync<HandoverDetail>(url, new
        {
            title = "Bàn giao toàn bộ công trình", handoverDate = D(handoverDate), receiverName = "Ban QLDA chủ đầu tư", receiverPartnerId = investor.Id,
            warrantyMonths = 12, portalApprovalId = approvalId,
        }));
        var h = created.Handover;
        Assert.Equal(("DRAFT", handoverDate.AddMonths(12)), (h.Status, h.WarrantyEndDate!.Value));
        Assert.Contains(created.WarrantyGuarantees, g => g.GuaranteeNo == gNo && g.Status == "ACTIVE");
        Assert.True(created.WarrantyEnded);

        Assert.Equal("HANDOVER_NOT_APPROVED_BY_CLIENT", (await admin.PostAsync<HandoverDetail>($"{url}/{h.Id}/confirm", new { rowVersion = h.RowVersion })).Error?.Code);
        await using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE cpt.Approval SET Status = N'APPROVED', DecidedAt = SYSUTCDATETIME(), DecidedBy = SubmittedBy WHERE Id = @approvalId", new { approvalId });
        h = (await admin.OkAsync(admin.PostAsync<HandoverDetail>($"{url}/{h.Id}/confirm", new { rowVersion = h.RowVersion }))).Handover;
        Assert.Equal("CONFIRMED", h.Status);
        Assert.Equal("INVALID_STATUS", (await admin.PostAsync<HandoverDetail>($"{url}/{h.Id}/cancel", new { rowVersion = h.RowVersion })).Error?.Code);

        // a handover in the future cannot be confirmed yet
        var future = (await admin.OkAsync(admin.PostAsync<HandoverDetail>(url, new
        {
            title = "Bàn giao hạng mục phụ", handoverDate = D(Today.AddDays(10)), receiverName = "Ban QLDA", warrantyMonths = 24,
        }))).Handover;
        Assert.Equal("HANDOVER_DATE_FUTURE", (await admin.PostAsync<HandoverDetail>($"{url}/{future.Id}/confirm", new { rowVersion = future.RowVersion })).Error?.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<HandoverDetail>(url, new
        {
            title = "Sai", handoverDate = D(Today), receiverName = "X", warrantyMonths = 601,
        })).Status);

        // a person cannot run the reminders; the scheduler reminds once
        using (var scope = f.Services.CreateScope())
            await Assert.ThrowsAsync<ForbiddenException>(() => scope.ServiceProvider.GetRequiredService<HandoverService>().RunWarrantyRemindersAsync());
        var scheduler = new ContractReminderScheduler(f.Services.GetRequiredService<IServiceScopeFactory>(), new JobOptions(), NullLogger<ContractReminderScheduler>.Instance);
        await scheduler.RunOnceAsync(CancellationToken.None);
        await scheduler.RunOnceAsync(CancellationToken.None);
        await using (var db = f.OpenDb())
        {
            var notes = (await db.QueryAsync<string>("SELECT Body FROM core.Notification WHERE EntityName = N'prj.Handover' AND EntityId = @Id", new { h.Id })).ToList();
            var body = Assert.Single(notes); // the creator is also the project's only recipient here
            Assert.Contains(gNo, body);
            Assert.Equal(Today, DateOnly.FromDateTime(await db.ExecuteScalarAsync<DateTime>("SELECT WarrantyRemindedOn FROM prj.Handover WHERE Id = @Id", new { h.Id })));
            Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.Notification WHERE EntityName = N'prj.Handover' AND EntityId = @Id", new { future.Id }));
        }
        var listed = await admin.OkAsync(admin.GetAsync<List<HandoverDto>>(url));
        Assert.Equal(2, listed.Count);
    }
}
