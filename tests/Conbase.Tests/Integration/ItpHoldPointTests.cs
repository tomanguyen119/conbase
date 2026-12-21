using System.Net;
using Conbase.Application.Construction;
using Conbase.Application.Quality;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// D6-05 (06_PROJECT_RESOURCES.md §3.4, BAD-030): ITP / hold points per WBS (V127 qa.InspectionTestPlan + qa.ItpItem), results recorded by the existing
/// quality inspections (ops.QualityInspection.ItpItemId), progress reports and acceptances warned or blocked by the company setting quality.itpEnforcement,
/// and an NCR suggested (not created) for a failed inspection.
/// </summary>
[Collection("api")]
public class ItpHoldPointTests(ConbaseFactory f)
{
    private sealed record Acc(long Id, string Status, string? ItpEnforcement, List<HoldPointStatus>? HoldPointWarnings);
    private sealed record NcrView(long Id, string NcrNo, long? InspectionId, long? WbsItemId, string Severity);

    private static async Task<long> WbsAsync(ApiClient api, long projectId, string code, long? parentId, string? nodeType)
    {
        var p = await api.OkAsync(api.PostAsync<ProjectProgress>($"/api/projects/{projectId}/wbs", new { parentId, wbsCode = code, wbsName = "Hạng mục " + code, weight = 1m, nodeType }));
        return p.Items.Single(i => i.WbsCode == code).Id;
    }

    private static async Task SetEnforcementAsync(ApiClient api, string value) =>
        Assert.Equal(value, (await api.OkAsync(api.PutAsync<ItpSettingsDto>("/api/quality/itp/settings", new { itpEnforcement = value }))).ItpEnforcement);

    [Fact]
    public async Task Hold_points_warn_or_block_progress_and_acceptance_until_an_inspection_passes_and_a_failed_one_suggests_an_ncr()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var a1Boq = boq.Items.Single(i => i.ItemNo == "A.1").Id;
        var tag = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var wA = await WbsAsync(admin, project.Id, "A", null, null);
        var wA1 = await WbsAsync(admin, project.Id, "A1", wA, "MONG-" + tag);
        var wB = await WbsAsync(admin, project.Id, "B", null, null);
        var foreign = await WbsAsync(admin, other.Id, "X", null, null);

        // validation
        object Plan(long? projectId, long? wbsItemId, string? workType, string code, params object[] items) =>
            new { projectId, wbsItemId, workType, planCode = code, planName = "ITP móng " + code, items };
        var hold = new { seqNo = 1, stepName = "Nghiệm thu cốt thép trước khi đổ bê tông", pointType = "HOLD", parties = "TVGS, chỉ huy trưởng", progressGate = 50m };
        var witness = new { seqNo = 2, stepName = "Chứng kiến lấy mẫu bê tông", pointType = "WITNESS", parties = "TVGS" };
        var final = new { seqNo = 3, stepName = "Nghiệm thu hoàn thành móng", pointType = "HOLD", parties = "Chủ đầu tư, TVGS" };
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ItpPlanDto>("/api/quality/itp/plans", Plan(project.Id, foreign, null, "ITP-X" + tag, hold))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ItpPlanDto>("/api/quality/itp/plans", Plan(project.Id, wA, null, "ITP-X" + tag))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ItpPlanDto>("/api/quality/itp/plans", Plan(null, null, null, "ITP-X" + tag, hold))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ItpPlanDto>("/api/quality/itp/plans",
            Plan(project.Id, wA, null, "ITP-X" + tag, hold, hold))).Status); // duplicate step number

        // a plan on the WBS branch A, DRAFT until activated: no effect yet
        var plan = await admin.OkAsync(admin.PostAsync<ItpPlanDto>("/api/quality/itp/plans", Plan(project.Id, wA, null, "ITP-A" + tag, hold, witness, final)));
        Assert.Equal(("DRAFT", 3, 100m), (plan.Status, plan.Items.Count, plan.Items[2].ProgressGate));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync<ItpPlanDto>("/api/quality/itp/plans", Plan(project.Id, wA, null, "ITP-A" + tag, hold))).Status);
        Assert.Empty(await admin.OkAsync(admin.GetAsync<List<HoldPointStatus>>($"/api/quality/itp/projects/{project.Id}/status")));
        plan = await admin.OkAsync(admin.PostAsync<ItpPlanDto>($"/api/quality/itp/plans/{plan.Id}/activate", new { rowVersion = plan.RowVersion }));
        Assert.Equal("ACTIVE", plan.Status);
        Assert.Equal("ITP_ACTIVE", (await admin.PutAsync<ItpPlanDto>($"/api/quality/itp/plans/{plan.Id}",
            new { projectId = project.Id, wbsItemId = wA, planCode = plan.PlanCode, planName = "x", items = new[] { hold }, rowVersion = plan.RowVersion })).Error?.Code);
        var step1 = plan.Items.Single(i => i.SeqNo == 1).Id;
        var step3 = plan.Items.Single(i => i.SeqNo == 3).Id;

        // a company-wide plan by work type (the WBS node type) applies to A1 too, in any project
        var typed = await admin.OkAsync(admin.PostAsync<ItpPlanDto>("/api/quality/itp/plans", Plan(null, null, "mong-" + tag.ToLowerInvariant(), "ITP-T" + tag,
            new { seqNo = 1, stepName = "Xem xét biện pháp thi công", pointType = "REVIEW", parties = (string?)null })));
        await admin.OkAsync(admin.PostAsync<ItpPlanDto>($"/api/quality/itp/plans/{typed.Id}/activate", new { rowVersion = typed.RowVersion }));

        var status = await admin.OkAsync(admin.GetAsync<List<HoldPointStatus>>($"/api/quality/itp/projects/{project.Id}/status?wbsItemId={wA}"));
        Assert.Equal(4, status.Count);
        Assert.All(status, s => Assert.Equal((wA1, "NOT_INSPECTED"), (s.WbsItemId, s.State)));
        Assert.Empty(await admin.OkAsync(admin.GetAsync<List<HoldPointStatus>>($"/api/quality/itp/projects/{project.Id}/status?wbsItemId={wB}")));

        try
        {
            // WARN (default): the progress report goes through, the check lists the steps gated at or below the reported progress
            await SetEnforcementAsync(admin, "WARN");
            var check = await admin.OkAsync(admin.GetAsync<HoldPointCheck>($"/api/quality/itp/projects/{project.Id}/check-progress?wbsItemId={wA1}&progressPercent=60"));
            Assert.Equal(("WARN", false), (check.Enforcement, check.Blocked));
            Assert.Equal([step1], check.Open.Where(o => o.PlanId == plan.Id).Select(o => o.ItpItemId));
            var entry = await admin.OkAsync(admin.PostAsync<ProgressEntryDto>($"/api/projects/{project.Id}/progress", new { wbsItemId = wA1, progressPercent = 60m }));

            // BLOCK: submitting the report is refused while the hold point is open; a report below the gate is not concerned
            await SetEnforcementAsync(admin, "BLOCK");
            Assert.False((await admin.OkAsync(admin.GetAsync<HoldPointCheck>($"/api/quality/itp/projects/{project.Id}/check-progress?wbsItemId={wA1}&progressPercent=40"))).Blocked);
            var refused = await admin.PostAsync<ProgressEntryDto>($"/api/progress-entries/{entry.Id}/submit", null);
            Assert.Equal("ITP_HOLD_POINT_OPEN", refused.Error?.Code);
            Assert.Contains("ITP-A" + tag, refused.Error!.Message);

            // the result is recorded by the existing quality inspection, linked to the step; it must apply to the inspection's WBS
            var wrong = await admin.PostAsync<InspectionDto>($"/api/projects/{project.Id}/inspections", new { inspectionType = "HOLD_POINT", wbsItemId = wB, itpItemId = step1 });
            Assert.Equal(HttpStatusCode.BadRequest, wrong.Status);
            Assert.True(wrong.Error?.Details?.ContainsKey("itpItemId"));
            var insp = await admin.OkAsync(admin.PostAsync<InspectionDto>($"/api/projects/{project.Id}/inspections", new { inspectionType = "HOLD_POINT", wbsItemId = wA1, itpItemId = step1 }));
            await using (var db = f.OpenDb())
                Assert.Equal(step1, await db.ExecuteScalarAsync<long?>("SELECT ItpItemId FROM ops.QualityInspection WHERE Id = @Id", new { insp.Id }));
            Assert.Equal("PENDING", (await admin.OkAsync(admin.GetAsync<List<HoldPointStatus>>($"/api/quality/itp/projects/{project.Id}/status?wbsItemId={wA1}")))
                .Single(s => s.ItpItemId == step1).State);
            Assert.Equal("ITP_HOLD_POINT_OPEN", (await admin.PostAsync<ProgressEntryDto>($"/api/progress-entries/{entry.Id}/submit", null)).Error?.Code);
            await admin.OkAsync(admin.PostAsync<InspectionDto>($"/api/inspections/{insp.Id}/complete", new { result = "PASS", findings = "Đạt" }));
            Assert.Equal("SUBMITTED", (await admin.OkAsync(admin.PostAsync<ProgressEntryDto>($"/api/progress-entries/{entry.Id}/submit", null))).Status);

            // acceptance of A: every step counts (no progress gate); BLOCK refuses it while the final hold point is open
            object Acceptance(long wbsItemId) => new
            {
                acceptanceType = "WORK", projectId = project.Id, contractId = (long?)null, wbsItemId,
                lines = new[] { new { boqItemId = a1Boq, quantity = 1m, note = (string?)null } },
            };
            Assert.Equal("ITP_HOLD_POINT_OPEN", (await admin.PostAsync<Acc>("/api/acceptances", Acceptance(wA))).Error?.Code);
            Assert.Equal("DRAFT", (await admin.OkAsync(admin.PostAsync<Acc>("/api/acceptances", Acceptance(wB)))).Status); // another branch
            await SetEnforcementAsync(admin, "WARN");
            var acc = await admin.OkAsync(admin.PostAsync<Acc>("/api/acceptances", Acceptance(wA)));
            Assert.Equal("WARN", acc.ItpEnforcement);
            Assert.Equal(["Chứng kiến lấy mẫu bê tông", "Nghiệm thu hoàn thành móng", "Xem xét biện pháp thi công"],
                acc.HoldPointWarnings!.Select(w => w.StepName).Order());
            await SetEnforcementAsync(admin, "BLOCK");
            Assert.Equal("ITP_HOLD_POINT_OPEN", (await admin.PostAsync<Acc>($"/api/acceptances/{acc.Id}/submit", null)).Error?.Code);

            // a failed inspection: an NCR is suggested, never created by itself; the user creates it with the existing NCR API
            var failed = await admin.OkAsync(admin.PostAsync<InspectionDto>($"/api/projects/{project.Id}/inspections", new { inspectionType = "FINAL", wbsItemId = wA, itpItemId = step3 }));
            Assert.False((await admin.OkAsync(admin.GetAsync<NcrSuggestion>($"/api/quality/itp/inspections/{failed.Id}/ncr-suggestion"))).Suggested); // not done yet
            await admin.OkAsync(admin.PostAsync<InspectionDto>($"/api/inspections/{failed.Id}/complete", new { result = "FAIL", findings = "Nứt mặt móng" }));
            var suggestion = await admin.OkAsync(admin.GetAsync<NcrSuggestion>($"/api/quality/itp/inspections/{failed.Id}/ncr-suggestion"));
            Assert.True(suggestion.Suggested);
            Assert.Equal(("MAJOR", (long?)wA, (long?)step3), (suggestion.Severity, suggestion.WbsItemId, suggestion.ItpItemId));
            Assert.Contains("Nứt mặt móng", suggestion.Description);
            await using (var db = f.OpenDb())
                Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ops.NonConformance WHERE InspectionId = @Id", new { failed.Id }));
            Assert.Equal("FAILED", (await admin.OkAsync(admin.GetAsync<List<HoldPointStatus>>($"/api/quality/itp/projects/{project.Id}/status?wbsItemId={wA1}")))
                .Single(s => s.ItpItemId == step3).State);
            var ncr = await admin.OkAsync(admin.PostAsync<NcrView>($"/api/projects/{project.Id}/ncrs",
                new { inspectionId = failed.Id, description = suggestion.Description, severity = suggestion.Severity }));
            var again = await admin.OkAsync(admin.GetAsync<NcrSuggestion>($"/api/quality/itp/inspections/{failed.Id}/ncr-suggestion"));
            Assert.False(again.Suggested);
            Assert.Equal([ncr.NcrNo], again.OpenNcrNos);

            // re-inspected and passed: only witness / review points remain – a warning, the submit goes through
            var redo = await admin.OkAsync(admin.PostAsync<InspectionDto>($"/api/projects/{project.Id}/inspections", new { inspectionType = "FINAL", wbsItemId = wA, itpItemId = step3 }));
            await admin.OkAsync(admin.PostAsync<InspectionDto>($"/api/inspections/{redo.Id}/complete", new { result = "PASS", findings = "Đã sửa" }));
            Assert.Equal("PENDING_APPROVAL", (await admin.OkAsync(admin.PostAsync<Acc>($"/api/acceptances/{acc.Id}/submit", null))).Status);
            var detail = await admin.OkAsync(admin.GetAsync<Acc>($"/api/acceptances/{acc.Id}"));
            Assert.Equal(2, detail.HoldPointWarnings!.Count);

            // NONE: nothing is checked
            await SetEnforcementAsync(admin, "NONE");
            Assert.Empty((await admin.OkAsync(admin.GetAsync<HoldPointCheck>($"/api/quality/itp/projects/{project.Id}/check-progress?wbsItemId={wA1}&progressPercent=100"))).Open);
        }
        finally
        {
            await SetEnforcementAsync(admin, "WARN");
        }

        // an active plan is not deleted; deactivated plans keep their steps (history of linked inspections)
        Assert.Equal("INVALID_STATUS", (await admin.DeleteAsync<bool>($"/api/quality/itp/plans/{plan.Id}?rowVersion={Uri.EscapeDataString(plan.RowVersion)}")).Error?.Code);
        plan = await admin.OkAsync(admin.GetAsync<ItpPlanDto>($"/api/quality/itp/plans/{plan.Id}"));
        plan = await admin.OkAsync(admin.PostAsync<ItpPlanDto>($"/api/quality/itp/plans/{plan.Id}/deactivate", new { rowVersion = plan.RowVersion }));
        Assert.Equal(("INACTIVE", 3), (plan.Status, plan.Items.Count));
        typed = await admin.OkAsync(admin.GetAsync<ItpPlanDto>($"/api/quality/itp/plans/{typed.Id}"));
        await admin.OkAsync(admin.PostAsync<ItpPlanDto>($"/api/quality/itp/plans/{typed.Id}/deactivate", new { rowVersion = typed.RowVersion }));
        Assert.Contains(await admin.OkAsync(admin.GetAsync<List<ItpPlanListItem>>($"/api/quality/itp/plans?projectId={project.Id}")), p => p.Id == plan.Id && p.HoldCount == 2);
    }

    [Fact]
    public async Task Itp_needs_quality_rights_on_the_project_and_the_setting_needs_config_rights()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var wbs = await WbsAsync(admin, project.Id, "A", null, null);
        var outsiderUser = await TestData.CreateUserAsync(f, admin, "ngoai", [("SITE_ENGINEER", "PROJECT", (await Fin.ActiveProjectAsync(f, admin, director)).Id)]);
        var outsider = await f.LoginAsync(outsiderUser.UserName, TestData.Password);
        var body = new
        {
            projectId = project.Id, wbsItemId = wbs, planCode = "ITP-" + Guid.NewGuid().ToString("N")[..8], planName = "ITP",
            items = new[] { new { seqNo = 1, stepName = "Kiểm tra", pointType = "HOLD" } },
        };
        // a project outside the user's scope is not shown (as for every project API); a company-wide plan needs the quality right on all projects
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PostAsync<ItpPlanDto>("/api/quality/itp/plans", body)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync<List<HoldPointStatus>>($"/api/quality/itp/projects/{project.Id}/status")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.PostAsync<ItpPlanDto>("/api/quality/itp/plans", new
        {
            projectId = (long?)null, workType = "MONG", planCode = "ITP-" + Guid.NewGuid().ToString("N")[..8], planName = "ITP",
            items = new[] { new { seqNo = 1, stepName = "Kiểm tra", pointType = "HOLD" } },
        })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.PutAsync<ItpSettingsDto>("/api/quality/itp/settings", new { itpEnforcement = "BLOCK" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<ItpSettingsDto>("/api/quality/itp/settings", new { itpEnforcement = "STOP" })).Status);
        // a QA/QC engineer with the quality right on the whole company keeps company-wide plans
        var companyQa = await f.LoginAsync((await TestData.CreateUserAsync(f, admin, "qacty", [("SITE_ENGINEER", "COMPANY", null)])).UserName, TestData.Password);
        var shared = await companyQa.OkAsync(companyQa.PostAsync<ItpPlanDto>("/api/quality/itp/plans", new
        {
            projectId = (long?)null, workType = "MONG", planCode = "ITP-" + Guid.NewGuid().ToString("N")[..8], planName = "ITP dùng chung",
            items = new[] { new { seqNo = 1, stepName = "Kiểm tra", pointType = "HOLD" } },
        }));
        Assert.True(shared.CanManage);
        var created = await admin.OkAsync(admin.PostAsync<ItpPlanDto>("/api/quality/itp/plans", body));
        Assert.True(created.CanManage);
        await admin.OkAsync(admin.DeleteAsync<bool>($"/api/quality/itp/plans/{created.Id}?rowVersion={Uri.EscapeDataString(created.RowVersion)}"));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<ItpPlanDto>($"/api/quality/itp/plans/{created.Id}")).Status);
    }
}
