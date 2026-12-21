using System.Net;
using Dapper;
using Conbase.Application.Construction;
using Conbase.Application.Finance;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Đợt 2 – W2-05: liên thông Hiện trường / Chất lượng → Nghiệm thu.
/// D2-1: chính sách chất lượng theo dự án OFF / WARN (mặc định) / BLOCK – WBS của biên bản còn NCR mở hoặc phiếu kiểm tra FAIL chưa xử lý.
/// Gợi ý dòng nghiệm thu = KL hiện trường đã xác nhận − KL đã nghiệm thu (không tự lập chứng từ).
/// D4: đối chiếu % tiến độ WBS – % giá trị hiện trường – % giá trị đã nghiệm thu theo WBS (chỉ đọc, kiểm phạm vi dự án).
/// Các kiểu dữ liệu đọc phản hồi khai báo cục bộ để test biên dịch được trên mã cũ (và FAIL ở bước khẳng định).
/// </summary>
[Collection("api")]
public class AcceptanceQualityLinkTests(ConbaseFactory f)
{
    private sealed record QualityIssue(string Kind, long Id, string RefNo, string? WbsCode, string? Detail);
    private sealed record Acc(long Id, string Status, long? WorkflowInstanceId, string RowVersion, string? QualityRule,
        List<QualityIssue>? QualityWarnings);
    private sealed record Policy(long ProjectId, string AcceptanceOverSiteRule, string? AcceptanceQualityRule);
    private sealed record Suggestion(long BoqItemId, string ItemNo, string Description, string? UomCode, long? ContractLineId, decimal UnitPrice, decimal Limit,
        decimal Verified, decimal Accepted, decimal Pending, decimal Suggested);
    private sealed record ReconRow(long? WbsItemId, long? ParentId, string? WbsCode, string? WbsName, int Level, decimal ProgressPercent, decimal BoqValue,
        decimal SiteValue, decimal SitePercent, decimal InternalAcceptedValue, decimal InternalAcceptedPercent, decimal RevenueAcceptedValue,
        decimal RevenueAcceptedPercent, decimal CostAcceptedValue, decimal CostAcceptedPercent);
    private sealed record Recon(long ProjectId, List<ReconRow> Rows);

    private static object Internal(long projectId, long boqItemId, decimal qty, long? wbsItemId = null, string? rowVersion = null) => new
    {
        acceptanceType = "WORK", projectId, contractId = (long?)null, wbsItemId, rowVersion,
        lines = new[] { new { boqItemId, quantity = qty, note = (string?)null } },
    };

    private static async Task VerifiedProgressAsync(ConbaseFactory f, long projectId, long boqItemId, decimal qty)
    {
        await using var db = f.OpenDb();
        await db.ExecuteAsync("""
            DECLARE @u bigint = (SELECT TOP 1 Id FROM core.AppUser ORDER BY Id);
            INSERT ops.ProgressEntry(TenantId, CompanyId, ProjectId, BoqItemId, EntryDate, Quantity, ReportedBy, VerifiedBy, Status)
            SELECT p.TenantId, p.CompanyId, p.Id, @boqItemId, CAST(SYSUTCDATETIME() AS date), @qty, @u, @u, N'VERIFIED' FROM prj.Project p WHERE p.Id = @projectId
            """, new { projectId, boqItemId, qty });
    }

    private static async Task<long> WbsAsync(ApiClient api, long projectId, string code, long? parentId = null)
    {
        var p = await api.OkAsync(api.PostAsync<ProjectProgress>($"/api/projects/{projectId}/wbs", new { parentId, wbsCode = code, wbsName = "Hạng mục " + code, weight = 1m }));
        return p.Items.Single(i => i.WbsCode == code).Id;
    }

    private static async Task<InspectionDto> InspectionAsync(ApiClient api, long projectId, long wbsItemId, string result)
    {
        var i = await api.OkAsync(api.PostAsync<InspectionDto>($"/api/projects/{projectId}/inspections", new { inspectionType = "WORK", wbsItemId }));
        return await api.OkAsync(api.PostAsync<InspectionDto>($"/api/inspections/{i.Id}/complete", new { result, findings = result == "PASS" ? null : "Rỗ mặt bê tông" }));
    }

    [Fact]
    public async Task D2_1_open_ncr_or_unresolved_failed_inspection_on_the_acceptance_wbs_warns_by_default_and_blocks_when_the_project_says_so()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var a1 = boq.Items.Single(i => i.ItemNo == "A.1").Id;
        var a2 = boq.Items.Single(i => i.ItemNo == "A.2").Id;
        var wA = await WbsAsync(admin, project.Id, "A");
        var wA1 = await WbsAsync(admin, project.Id, "A1", wA);
        var wB = await WbsAsync(admin, project.Id, "B");

        // a failed work inspection on the child A1, nothing done about it yet
        var fail = await InspectionAsync(admin, project.Id, wA1, "FAIL");
        var acc = await admin.OkAsync(admin.PostAsync<Acc>("/api/acceptances", Internal(project.Id, a1, 10m, wA)));
        Assert.Equal("WARN", acc.QualityRule);                                            // default: warn, do not block
        var w = Assert.Single(acc.QualityWarnings!);
        Assert.Equal(("INSPECTION_FAIL", fail.InspectionNo), (w.Kind, w.RefNo));
        // another WBS: nothing to report
        var onB = await admin.OkAsync(admin.PostAsync<Acc>("/api/acceptances", Internal(project.Id, a1, 1m, wB)));
        Assert.Empty(onB.QualityWarnings!);

        // an NCR raised on the inspection: reported as an open NCR (the failed inspection is being handled through it)
        var ncr = await admin.OkAsync(admin.PostAsync<NcrDto>($"/api/projects/{project.Id}/ncrs", new { inspectionId = fail.Id, description = "Sửa rỗ mặt", severity = "MAJOR" }));
        acc = await admin.OkAsync(admin.GetAsync<Acc>($"/api/acceptances/{acc.Id}"));
        w = Assert.Single(acc.QualityWarnings!);
        Assert.Equal(("NCR_OPEN", ncr.NcrNo), (w.Kind, w.RefNo));

        // the WBS of the BOQ items counts too: A.2 belongs to A1, the acceptance carries no WBS of its own
        await using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE est.BoqItem SET WbsItemId = @wA1 WHERE Id = @a2", new { wA1, a2 });
        var byItem = await admin.OkAsync(admin.PostAsync<Acc>("/api/acceptances", Internal(project.Id, a2, 1m)));
        Assert.Contains(byItem.QualityWarnings!, x => x.Kind == "NCR_OPEN");

        // BLOCK: the policy sits next to the site-quantity rule (same endpoint, same table) – that rule is unchanged
        var pol = await admin.OkAsync(admin.PutAsync<Policy>($"/api/acceptances/site-policy/{project.Id}", new { acceptanceQualityRule = "BLOCK" }));
        Assert.Equal(("BLOCK", "BLOCK"), (pol.AcceptanceQualityRule, pol.AcceptanceOverSiteRule));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<Policy>($"/api/acceptances/site-policy/{project.Id}", new { acceptanceQualityRule = "MAYBE" })).Status);
        var refused = await admin.PostAsync<Acc>($"/api/acceptances/{acc.Id}/submit", null);
        Assert.Equal("ACCEPTANCE_QUALITY_OPEN_ISSUES", refused.Error!.Code);
        Assert.Contains(ncr.NcrNo, refused.Error.Message);
        Assert.Equal("DRAFT", (await admin.OkAsync(admin.GetAsync<Acc>($"/api/acceptances/{acc.Id}"))).Status);
        Assert.Equal("ACCEPTANCE_QUALITY_OPEN_ISSUES", (await admin.PostAsync<Acc>("/api/acceptances", Internal(project.Id, a1, 1m, wA))).Error!.Code);
        Assert.Equal("ACCEPTANCE_QUALITY_OPEN_ISSUES",
            (await admin.PutAsync<Acc>($"/api/acceptances/{acc.Id}", Internal(project.Id, a1, 11m, wA, acc.RowVersion))).Error!.Code);
        // an acceptance on another WBS is not affected
        await admin.OkAsync(admin.PostAsync<Acc>($"/api/acceptances/{onB.Id}/submit", null));

        // the NCR is closed: the failed inspection counts as handled, the acceptance goes through
        await admin.OkAsync(admin.PostAsync<NcrDto>($"/api/ncrs/{ncr.Id}/status", new { status = "CLOSED" }));
        acc = await admin.OkAsync(admin.PostAsync<Acc>($"/api/acceptances/{acc.Id}/submit", null));
        Assert.Equal("PENDING_APPROVAL", acc.Status);
        Assert.Empty(acc.QualityWarnings!);

        // a failed inspection followed by a passed re-inspection of the same WBS is handled as well
        var wC = await WbsAsync(admin, project.Id, "C");
        await InspectionAsync(admin, project.Id, wC, "FAIL");
        Assert.Equal("ACCEPTANCE_QUALITY_OPEN_ISSUES", (await admin.PostAsync<Acc>("/api/acceptances", Internal(project.Id, a1, 1m, wC))).Error!.Code);
        await InspectionAsync(admin, project.Id, wC, "PASS");
        var onC = await admin.OkAsync(admin.PostAsync<Acc>("/api/acceptances", Internal(project.Id, a1, 1m, wC)));
        Assert.Empty(onC.QualityWarnings!);

        // OFF: no check, no warning
        var wD = await WbsAsync(admin, project.Id, "D");
        await InspectionAsync(admin, project.Id, wD, "FAIL");
        pol = await admin.OkAsync(admin.PutAsync<Policy>($"/api/acceptances/site-policy/{project.Id}", new { acceptanceQualityRule = "OFF" }));
        Assert.Equal("OFF", pol.AcceptanceQualityRule);
        var off = await admin.OkAsync(admin.PostAsync<Acc>("/api/acceptances", Internal(project.Id, a1, 1m, wD)));
        Assert.Equal(("OFF", 0), (off.QualityRule, off.QualityWarnings?.Count ?? 0));
        // the old body (site rule only) still works and leaves the quality rule alone
        pol = await admin.OkAsync(admin.PutAsync<Policy>($"/api/acceptances/site-policy/{project.Id}", new { acceptanceOverSiteRule = "SECOND_APPROVER" }));
        Assert.Equal(("SECOND_APPROVER", "OFF"), (pol.AcceptanceOverSiteRule, pol.AcceptanceQualityRule));
    }

    [Fact]
    public async Task Site_suggestion_is_the_verified_site_quantity_less_what_the_stream_already_accepted_and_creates_nothing()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var a1 = boq.Items.Single(i => i.ItemNo == "A.1").Id; // BOQ 100 m³
        await VerifiedProgressAsync(f, project.Id, a1, 40m);  // A.2: no site report

        // internal stream: 15 approved, 5 waiting for approval
        var done = await admin.OkAsync(admin.PostAsync<Acc>("/api/acceptances", Internal(project.Id, a1, 15m)));
        done = await admin.OkAsync(admin.PostAsync<Acc>($"/api/acceptances/{done.Id}/submit", null));
        await Commercial.ApproveAsync(director, done.WorkflowInstanceId!.Value);
        var waiting = await admin.OkAsync(admin.PostAsync<Acc>("/api/acceptances", Internal(project.Id, a1, 5m)));
        await admin.OkAsync(admin.PostAsync<Acc>($"/api/acceptances/{waiting.Id}/submit", null));

        async Task<int> CountAsync() { await using var db = f.OpenDb(); return await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM acp.Acceptance WHERE ProjectId = @Id", new { project.Id }); }
        var before = await CountAsync();
        var s = await admin.OkAsync(admin.GetAsync<List<Suggestion>>($"/api/acceptances/site-suggestion?projectId={project.Id}"));
        var row = Assert.Single(s);
        Assert.Equal((a1, 40m, 15m, 5m, 20m, (long?)null), (row.BoqItemId, row.Verified, row.Accepted, row.Pending, row.Suggested, row.ContractLineId));
        Assert.Equal(before, await CountAsync()); // nothing created

        // the suggestion is accepted as is (user may still change it): 15 + 5 + 20 = 40 ≤ site 40
        var next = await admin.OkAsync(admin.PostAsync<Acc>("/api/acceptances", Internal(project.Id, a1, row.Suggested)));
        await admin.OkAsync(admin.PostAsync<Acc>($"/api/acceptances/{next.Id}/submit", null));
        Assert.Empty(await admin.OkAsync(admin.GetAsync<List<Suggestion>>($"/api/acceptances/site-suggestion?projectId={project.Id}")));

        // a subcontract is its own stream: the whole verified quantity, at the contract line and price
        var (sub, _) = await Commercial.SupplierAsync(f, admin, "Thầu phụ bê tông gợi ý", "SUBCONTRACTOR");
        var contract = await Fin.ContractAsync(admin, director, "SUBCONTRACT", project.Id, sub.PartnerId, [(a1, 30m, 1_500_000m)], 8m, 0m, 5m);
        var c = Assert.Single(await admin.OkAsync(admin.GetAsync<List<Suggestion>>($"/api/acceptances/site-suggestion?projectId={project.Id}&contractId={contract.Id}")));
        Assert.NotNull(c.ContractLineId);
        Assert.Equal((40m, 0m, 30m, 1_500_000m), (c.Verified, c.Accepted, c.Suggested, c.UnitPrice)); // capped by the contract quantity 30

        // project scope: an engineer of another project gets nothing of this one
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        var eng = await TestData.CreateUserAsync(f, admin, "acsug", [("SITE_ENGINEER", "PROJECT", other.Id)]);
        var engApi = await f.LoginAsync(eng.UserName, TestData.Password);
        // out of the user's project scope: refused like any other project document (404, the project is not disclosed)
        Assert.Equal(HttpStatusCode.NotFound, (await engApi.GetAsync<List<Suggestion>>($"/api/acceptances/site-suggestion?projectId={project.Id}")).Status);
        await engApi.OkAsync(engApi.GetAsync<List<Suggestion>>($"/api/acceptances/site-suggestion?projectId={other.Id}"));
    }

    [Fact]
    public async Task D4_progress_reconciliation_compares_wbs_progress_site_value_and_accepted_value_per_wbs()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var a1 = boq.Items.Single(i => i.ItemNo == "A.1").Id; // 100 m³ × 2 000 000
        var a2 = boq.Items.Single(i => i.ItemNo == "A.2").Id; // 20 m³ × 1 200 000
        var wA = await WbsAsync(admin, project.Id, "A");
        var wA1 = await WbsAsync(admin, project.Id, "A1", wA);
        var wB = await WbsAsync(admin, project.Id, "B");
        await using (var db = f.OpenDb())
        {
            await db.ExecuteAsync("UPDATE est.BoqItem SET WbsItemId = @wA1 WHERE Id IN (@a1, @a2)", new { wA1, a1, a2 });
            await db.ExecuteAsync("UPDATE prj.WbsItem SET ProgressPercent = 50 WHERE Id IN (@wA, @wA1)", new { wA, wA1 }); // as verified progress would set it
        }
        await VerifiedProgressAsync(f, project.Id, a1, 40m);
        var acc = await admin.OkAsync(admin.PostAsync<Acc>("/api/acceptances", Internal(project.Id, a1, 15m)));
        acc = await admin.OkAsync(admin.PostAsync<Acc>($"/api/acceptances/{acc.Id}/submit", null));
        await Commercial.ApproveAsync(director, acc.WorkflowInstanceId!.Value);

        var r = await admin.OkAsync(admin.GetAsync<Recon>($"/api/acceptances/progress-reconciliation/{project.Id}"));
        var leaf = r.Rows.Single(x => x.WbsItemId == wA1);
        Assert.Equal((50m, 224_000_000m, 80_000_000m, 35.71m, 30_000_000m, 13.39m), (leaf.ProgressPercent, leaf.BoqValue, leaf.SiteValue, leaf.SitePercent,
            leaf.InternalAcceptedValue, leaf.InternalAcceptedPercent));
        var parent = r.Rows.Single(x => x.WbsItemId == wA); // rolled up from its children
        Assert.Equal((224_000_000m, 80_000_000m, 30_000_000m), (parent.BoqValue, parent.SiteValue, parent.InternalAcceptedValue));
        var b = r.Rows.Single(x => x.WbsItemId == wB);
        Assert.Equal((0m, 0m, 0m), (b.BoqValue, b.SiteValue, b.SitePercent));

        // read only and project-scoped
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        var eng = await TestData.CreateUserAsync(f, admin, "acrec", [("SITE_ENGINEER", "PROJECT", other.Id)]);
        var engApi = await f.LoginAsync(eng.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.NotFound, (await engApi.GetAsync<Recon>($"/api/acceptances/progress-reconciliation/{project.Id}")).Status);
        await engApi.OkAsync(engApi.GetAsync<Recon>($"/api/acceptances/progress-reconciliation/{other.Id}"));
    }
}
