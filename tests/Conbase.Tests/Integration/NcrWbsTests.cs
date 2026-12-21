using System.Net;
using Conbase.Application.Construction;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// BAD-019 (BAD-P02): NCR có hạng mục WBS (tùy chọn; lập từ phiếu kiểm tra thì mặc định WBS của phiếu), kiểm tra thuộc dự án và đang dùng. Quy tắc chất lượng
/// → nghiệm thu (V112, OFF / WARN / BLOCK) xét cả NCR mở có WBS riêng (không gắn phiếu kiểm tra). NCR cũ không có WBS riêng vẫn theo WBS của phiếu kiểm tra.
/// Kiểu đọc phản hồi khai báo cục bộ để test biên dịch được trên mã cũ.
/// </summary>
[Collection("api")]
public class NcrWbsTests(ConbaseFactory f)
{
    private sealed record NcrView(long Id, string NcrNo, long? InspectionId, long? WbsItemId, string? WbsCode, string Status);
    private sealed record Page(List<NcrView> Items);
    private sealed record QualityIssue(string Kind, long Id, string RefNo, string? WbsCode);
    private sealed record Acc(long Id, string Status, string? QualityRule, List<QualityIssue>? QualityWarnings);

    private static object Internal(long projectId, long boqItemId, decimal qty, long? wbsItemId) => new
    {
        acceptanceType = "WORK", projectId, contractId = (long?)null, wbsItemId, lines = new[] { new { boqItemId, quantity = qty, note = (string?)null } },
    };

    private static async Task<long> WbsAsync(ApiClient api, long projectId, string code, long? parentId = null)
    {
        var p = await api.OkAsync(api.PostAsync<ProjectProgress>($"/api/projects/{projectId}/wbs", new { parentId, wbsCode = code, wbsName = "Hạng mục " + code, weight = 1m }));
        return p.Items.Single(i => i.WbsCode == code).Id;
    }

    [Fact]
    public async Task Ncr_takes_a_wbs_of_the_project_and_an_open_ncr_on_the_acceptance_wbs_is_reported_without_an_inspection()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var a1 = boq.Items.Single(i => i.ItemNo == "A.1").Id;
        var wA = await WbsAsync(admin, project.Id, "A");
        var wA1 = await WbsAsync(admin, project.Id, "A1", wA);
        var wB = await WbsAsync(admin, project.Id, "B");
        var wOff = await WbsAsync(admin, project.Id, "Z");
        await admin.OkAsync(admin.PostAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs/{wOff}/status", new { status = "INACTIVE" }));
        var foreign = await WbsAsync(admin, other.Id, "X");

        // validation: the WBS belongs to the project and is in use
        foreach (var bad in new[] { foreign, wOff })
        {
            var r = await admin.PostAsync<NcrView>($"/api/projects/{project.Id}/ncrs", new { description = "Sai cao độ", severity = "MINOR", wbsItemId = bad });
            Assert.Equal(HttpStatusCode.BadRequest, r.Status);
            Assert.True(r.Error?.Details?.ContainsKey("wbsItemId"));
        }

        // an NCR raised on its own (no inspection) on the child A1
        var ncr = await admin.OkAsync(admin.PostAsync<NcrView>($"/api/projects/{project.Id}/ncrs", new { description = "Thép chờ sai vị trí", severity = "MAJOR", wbsItemId = wA1 }));
        Assert.Equal(((long?)wA1, "A1", (long?)null), (ncr.WbsItemId, ncr.WbsCode, ncr.InspectionId));
        var listed = (await admin.OkAsync(admin.GetAsync<Page>($"/api/projects/{project.Id}/ncrs"))).Items.Single(n => n.Id == ncr.Id);
        Assert.Equal("A1", listed.WbsCode);

        // WARN (default): the acceptance of A (parent of A1) reports it; B does not
        var acc = await admin.OkAsync(admin.PostAsync<Acc>("/api/acceptances", Internal(project.Id, a1, 5m, wA)));
        var w = Assert.Single(acc.QualityWarnings!);
        Assert.Equal(("NCR_OPEN", ncr.NcrNo, "A1"), (w.Kind, w.RefNo, w.WbsCode));
        Assert.Empty((await admin.OkAsync(admin.PostAsync<Acc>("/api/acceptances", Internal(project.Id, a1, 1m, wB)))).QualityWarnings!);

        // BLOCK: submit refused while the NCR is open, accepted once it is closed
        await admin.OkAsync(admin.PutAsync<object>($"/api/acceptances/site-policy/{project.Id}", new { acceptanceQualityRule = "BLOCK" }));
        var refused = await admin.PostAsync<Acc>($"/api/acceptances/{acc.Id}/submit", null);
        Assert.Equal("ACCEPTANCE_QUALITY_OPEN_ISSUES", refused.Error?.Code);
        Assert.Contains(ncr.NcrNo, refused.Error!.Message);
        await admin.OkAsync(admin.PostAsync<NcrView>($"/api/ncrs/{ncr.Id}/status", new { status = "CLOSED" }));
        Assert.Equal("PENDING_APPROVAL", (await admin.OkAsync(admin.PostAsync<Acc>($"/api/acceptances/{acc.Id}/submit", null))).Status);

        // raised from an inspection: the inspection's WBS by default
        var insp = await admin.OkAsync(admin.PostAsync<InspectionDto>($"/api/projects/{project.Id}/inspections", new { inspectionType = "WORK", wbsItemId = wB }));
        insp = await admin.OkAsync(admin.PostAsync<InspectionDto>($"/api/inspections/{insp.Id}/complete", new { result = "FAIL", findings = "Rỗ mặt" }));
        var fromInsp = await admin.OkAsync(admin.PostAsync<NcrView>($"/api/projects/{project.Id}/ncrs", new { inspectionId = insp.Id, description = "Sửa rỗ", severity = "MINOR" }));
        Assert.Equal(((long?)wB, "B"), (fromInsp.WbsItemId, fromInsp.WbsCode));
        await using (var db = f.OpenDb())
            Assert.Equal(wB, await db.ExecuteScalarAsync<long?>("SELECT WbsItemId FROM ops.NonConformance WHERE Id = @Id", new { fromInsp.Id }));

        // an NCR without any WBS (no inspection, none chosen) is still accepted – it is not tied to an acceptance
        var loose = await admin.OkAsync(admin.PostAsync<NcrView>($"/api/projects/{project.Id}/ncrs", new { description = "Vệ sinh công trường", severity = "MINOR" }));
        Assert.Null(loose.WbsItemId);
    }
}
