using System.Net;
using Conbase.Application.Analytics.Semantic;
using Conbase.Application.Estimates;
using Conbase.Application.Finance;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// M-14 (B7): estimates of one scope (the BOQ lineage – same BOQ number, its versions included – and the estimate type) are numbered 1, 2, 3…;
/// approving a newer one marks the approved one before it SUPERSEDED in the same approval, so one scope has at most one current approved estimate.
/// B10: an estimate made while its BOQ changes underneath answers 409, not 500. B6: export status labels.
/// </summary>
[Collection("api")]
public class EstimateVersionTests(ConbaseFactory f)
{
    private static object Body(long template, long boqId, string type = "BUDGET") => EstimateCalcKit.Body(template, boqId, type, 5m, 5m, 8m);

    [Fact]
    public async Task New_estimate_of_the_same_scope_gets_the_next_version_and_its_approval_supersedes_the_previous_one()
    {
        var admin = await f.LoginAsync();
        var tpl = await EstimateCalcKit.TemplateAsync(admin);
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);

        var e1 = await admin.OkAsync(admin.PostAsync<EstimateDto>("/api/estimates", Body(tpl, boq.Id)));
        Assert.Equal(1, e1.VersionNo);
        Assert.Equal("APPROVED", (await EstimateReview.ApproveEstimateAsync(admin, director, e1.Id)).Status);

        var e2 = await admin.OkAsync(admin.PostAsync<EstimateDto>("/api/estimates", Body(tpl, boq.Id)));
        Assert.Equal(2, e2.VersionNo);
        // another estimate type is another scope: its own numbering, it supersedes nothing
        var tender = await admin.OkAsync(admin.PostAsync<EstimateDto>("/api/estimates", Body(tpl, boq.Id, "TENDER")));
        Assert.Equal(1, tender.VersionNo);
        // a draft of the newer version does not touch the approved one
        Assert.Equal("APPROVED", (await admin.OkAsync(admin.GetAsync<EstimateDto>($"/api/estimates/{e1.Id}"))).Status);

        Assert.Equal("APPROVED", (await EstimateReview.ApproveEstimateAsync(admin, director, e2.Id)).Status);
        var old = await admin.OkAsync(admin.GetAsync<EstimateDto>($"/api/estimates/{e1.Id}"));
        Assert.Equal("SUPERSEDED", old.Status);
        Assert.NotNull(old.ApprovedAt); // the history keeps when it was approved
        var options = await admin.OkAsync(admin.GetAsync<List<BudgetEstimateOption>>($"/api/projects/{project.Id}/budget-estimates"));
        Assert.Equal([e2.Id], options.Select(o => o.Id).ToList());

        // a new version of the BOQ stays in the same scope: the estimate on it is version 3 and supersedes version 2 when approved
        var v2 = await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{boq.Id}/versions", new { boqType = (string?)null, revisionNote = "Điều chỉnh" }));
        Assert.Equal(boq.BoqNo, v2.BoqNo);
        await EstimateReview.ApproveBoqAsync(admin, director, v2.Id);
        var e3 = await admin.OkAsync(admin.PostAsync<EstimateDto>("/api/estimates", Body(tpl, v2.Id)));
        Assert.Equal(3, e3.VersionNo);
        await EstimateReview.ApproveEstimateAsync(admin, director, e3.Id);
        Assert.Equal("SUPERSEDED", (await admin.OkAsync(admin.GetAsync<EstimateDto>($"/api/estimates/{e2.Id}"))).Status);
        Assert.Equal("APPROVED", (await admin.OkAsync(admin.GetAsync<EstimateDto>($"/api/estimates/{e3.Id}"))).Status);

        await using var db = new SqlConnection(f.ConnectionString);
        var approved = await db.ExecuteScalarAsync<int>("""
            SELECT COUNT(*) FROM est.Estimate e JOIN est.Boq b ON b.Id = e.BoqId
            WHERE b.CompanyId = @company AND b.BoqNo = @no AND e.EstimateType = N'BUDGET' AND e.Status = N'APPROVED' AND e.IsDeleted = 0
            """, new { company = (await db.ExecuteScalarAsync<long>("SELECT CompanyId FROM est.Boq WHERE Id = @id", new { id = boq.Id })), no = boq.BoqNo });
        Assert.Equal(1, approved);
    }

    [Fact]
    public async Task Estimate_made_while_the_boq_changes_underneath_is_a_409_conflict_not_a_500()
    {
        var admin = await f.LoginAsync();
        var tpl = await EstimateCalcKit.TemplateAsync(admin);
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        // the lines change after the BOQ head (total, revision) was read: the snapshot no longer adds up to the head
        await using (var db = new SqlConnection(f.ConnectionString))
            await db.ExecuteAsync("UPDATE est.BoqItem SET Quantity = Quantity + 1 WHERE BoqId = @id AND ItemNo = N'A.1'", new { id = boq.Id });

        var r = await admin.PostAsync<EstimateDto>("/api/estimates", Body(tpl, boq.Id));
        Assert.Equal(HttpStatusCode.Conflict, r.Status);
        Assert.Equal("BOQ_CHANGED", r.Error!.Code);
        await using (var db = new SqlConnection(f.ConnectionString))
            Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM est.Estimate WHERE BoqId = @id", new { id = boq.Id }));
    }

    private static EstimateReport Report(string status) => new(
        new EstimateReportHead(1, "DT-0001", "BUDGET", 2, status, 1, "BOQ-0001", "BOQ", 1, "DA01", "Dự án", null, "VND", 100m, 100m,
            DateTime.UtcNow, "QS", null, "abc", null, null, false),
        true, true, [], 100m, [], [], 100m);

    private static string Meta(string status) =>
        EstimateReportService.Document(Report(status), null, "SUMMARY", "Người nhận", DateTime.UtcNow).Blocks.Single(b => b.Id == "meta").Text!;

    [Theory]
    [InlineData("DRAFT", "Nháp")]
    [InlineData("PENDING_APPROVAL", "Chờ duyệt")]
    [InlineData("APPROVED", "Đã duyệt")]
    [InlineData("REJECTED", "Từ chối")]
    [InlineData("SUPERSEDED", "Đã thay thế")]
    public void Export_shows_the_status_label_of_the_estimate(string status, string label)
    {
        var meta = Meta(status);
        Assert.Contains($"Trạng thái: {label}", meta);
        Assert.DoesNotContain(status, meta.Split('\n')[0]);
    }
}
