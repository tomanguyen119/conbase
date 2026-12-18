using System.Net;
using Conbase.Application.AiOs;
using Conbase.Application.Estimates;
using Conbase.Application.Workflow;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>Helpers for approving a version of an estimate dossier through the ESTIMATE_VERSION workflow (V080).</summary>
internal static class EstimateReview
{
    /// <summary>Submits the dossier version (by <paramref name="submitter"/>, est.boq.manage) and approves it as <paramref name="approver"/>.</summary>
    public static async Task<EstimateReviewDto> ApproveVersionAsync(ApiClient submitter, ApiClient approver, long boqId)
    {
        var sent = await submitter.OkAsync(submitter.PostAsync<EstimateReviewDto>($"/api/boqs/{boqId}/submit-review", new { note = (string?)null }));
        await Commercial.ApproveAsync(approver, sent.ReviewInstanceId!.Value);
        return await submitter.OkAsync(submitter.GetAsync<EstimateReviewDto>($"/api/boqs/{boqId}/review"));
    }

    /// <summary>Approves any BOQ (in a dossier or not) through the ESTIMATE_VERSION workflow (V081: no direct approval) and returns it.</summary>
    public static async Task<BoqDetail> ApproveBoqAsync(ApiClient submitter, ApiClient approver, long boqId)
    {
        await ApproveVersionAsync(submitter, approver, boqId);
        return await submitter.OkAsync(submitter.GetAsync<BoqDetail>($"/api/boqs/{boqId}"));
    }

    /// <summary>Submits a cost estimate to the COST_ESTIMATE workflow (V081) and approves it as <paramref name="approver"/>.</summary>
    public static async Task<EstimateDto> ApproveEstimateAsync(ApiClient submitter, ApiClient approver, long estimateId)
    {
        var sent = await submitter.OkAsync(submitter.PostAsync<EstimateDto>($"/api/estimates/{estimateId}/submit", new { note = (string?)null }));
        Assert.Equal("PENDING_APPROVAL", sent.Status);
        await Commercial.ApproveAsync(approver, sent.WorkflowInstanceId!.Value);
        return await submitter.OkAsync(submitter.GetAsync<EstimateDto>($"/api/estimates/{estimateId}"));
    }
}

/// <summary>
/// Construction estimation – phase 7 (docs/19 §5.9, V080): versions of an estimate dossier go through the ESTIMATE_VERSION workflow (no direct approval),
/// cannot be edited while pending, are locked on approval with a fingerprint of their content (a change made outside the application shows as a
/// mismatch); the full comparison of two versions; the read-only QS review and its AI tools. Prices here are test values.
/// </summary>
[Collection("api")]
public class EstimateReviewTests(ConbaseFactory f)
{
    private static object Row(string key, string itemNo, string type, string desc, long? uomId = null, decimal qty = 0, decimal price = 0, int sort = 0,
        string? parentKey = null) =>
        new { key, itemNo, itemType = type, description = desc, uomId, quantity = qty, unitPrice = price, sortOrder = sort, parentKey };

    [Fact]
    public async Task Dossier_version_is_reviewed_by_workflow_locked_with_a_fingerprint_and_compared_in_full()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var qsUser = await TestData.CreateUserAsync(f, admin, "qsr", [("QS", "PROJECT", project.Id)]);
        var qs = await f.LoginAsync(qsUser.UserName, TestData.Password);
        var m3 = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "M3").Id;

        var file = await qs.OkAsync(qs.PostAsync<EstimateFileDetail>("/api/estimate-files",
            new { fileName = "Dự toán duyệt quy trình", fileType = "CONTRACT", projectId = project.Id, currencyCode = "VND" }));
        var boqId = file.Versions.Single().BoqId;

        // an empty version cannot be submitted
        Assert.Equal("BOQ_EMPTY", (await qs.PostAsync<EstimateReviewDto>($"/api/boqs/{boqId}/submit-review", new { note = (string?)null })).Error!.Code);
        var sheet = await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{boqId}/sheet"));
        var saved = await qs.OkAsync(qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch", new
        {
            baseRevision = sheet.ContentRevision,
            upserts = new[]
            {
                Row("s1", "1", "SECTION", "Phần móng", sort: 1),
                Row("a", "1.1", "WORK", "Bê tông móng", m3, 10m, 1_000_000m, 2, "s1"),
                Row("b", "1.2", "WORK", "Đào đất móng", m3, 30m, 100_000m, 3, "s1"),
                Row("s2", "2", "SECTION", "Phần thân", sort: 4),
                Row("c", "2.1", "WORK", "Xây tường", m3, 20m, 500_000m, 5, "s2"),
            },
        }));
        Assert.Equal(23_000_000m, saved.TotalAmount);

        // no direct approval of a BOQ any more (V081): every approval goes through the configured workflow
        Assert.Equal(HttpStatusCode.NotFound, (await director.PostAsync<BoqDetail>($"/api/boqs/{boqId}/approve", null)).Status);
        var state = await qs.OkAsync(qs.GetAsync<EstimateReviewDto>($"/api/boqs/{boqId}/review"));
        Assert.Equal(("DRAFT", true, "NONE", true), (state.Status, state.CanSubmit, state.Integrity, state.InDossier));

        // submitted: pending, not editable, not submittable twice
        var sent = await qs.OkAsync(qs.PostAsync<EstimateReviewDto>($"/api/boqs/{boqId}/submit-review", new { note = "Trình lần 1" }));
        Assert.Equal(("PENDING_APPROVAL", false), (sent.Status, sent.CanSubmit));
        Assert.Equal(qsUser.Id, sent.SubmittedBy);
        var now = await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{boqId}/sheet"));
        var line = now.Rows.Single(r => r.ItemNo == "1.1");
        var locked = await qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch", new
        {
            baseRevision = now.ContentRevision,
            upserts = new[] { new { id = line.Id, itemNo = line.ItemNo, itemType = line.ItemType, description = line.Description, uomId = line.UomId, quantity = 11m,
                unitPrice = line.UnitPrice, sortOrder = line.SortOrder, parentItemId = line.ParentItemId } },
        });
        Assert.Equal("BOQ_LOCKED", locked.Error!.Code);
        Assert.Equal("BOQ_LOCKED", (await qs.PostAsync<EstimateReviewDto>($"/api/boqs/{boqId}/submit-review", new { note = (string?)null })).Error!.Code);
        Assert.Contains((await qs.OkAsync(qs.GetAsync<EstimateFileDetail>($"/api/estimate-files/{file.Id}"))).Versions, v => v.Status == "PENDING_APPROVAL");

        // returned by the approver: back to draft and editable
        var tasks = await director.OkAsync(director.GetAsync<PagedResult<TaskListItem>>("/api/workflow/tasks?pageSize=200"));
        var task = Assert.Single(tasks.Items, t => t.InstanceId == sent.ReviewInstanceId);
        await director.OkAsync(director.PostAsync<InstanceDetail>($"/api/workflow/tasks/{task.TaskId}/act", new { action = "RETURN", comment = "Bổ sung" }));
        Assert.Equal("DRAFT", (await qs.OkAsync(qs.GetAsync<EstimateReviewDto>($"/api/boqs/{boqId}/review"))).Status);
        await qs.OkAsync(qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch", new
        {
            baseRevision = now.ContentRevision,
            upserts = new[] { new { id = line.Id, itemNo = line.ItemNo, itemType = line.ItemType, description = line.Description, uomId = line.UomId, quantity = 12m,
                unitPrice = line.UnitPrice, sortOrder = line.SortOrder, parentItemId = line.ParentItemId } },
        }));

        // approved through the workflow: APPROVED, locked, fingerprint matches
        var approved = await EstimateReview.ApproveVersionAsync(qs, director, boqId);
        Assert.Equal(("APPROVED", true, "MATCH"), (approved.Status, approved.IsLocked, approved.Integrity));
        Assert.Equal(25_000_000m, approved.ApprovedTotal);
        Assert.NotNull(approved.ApprovedBy);
        Assert.Equal(approved.ApprovedFingerprint, approved.CurrentFingerprint);
        Assert.Equal("BOQ_LOCKED", (await qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch",
            new { baseRevision = 0, upserts = Array.Empty<object>() })).Error!.Code);

        // a change made outside the application shows as a mismatch (evidence only); restored, it matches again
        await using (var db = new SqlConnection(f.ConnectionString))
            await db.ExecuteAsync("UPDATE est.BoqItem SET Quantity = 13 WHERE Id = @id", new { id = line.Id });
        var tampered = await qs.OkAsync(qs.GetAsync<EstimateReviewDto>($"/api/boqs/{boqId}/review"));
        Assert.Equal("MISMATCH", tampered.Integrity);
        Assert.NotEqual(tampered.ApprovedFingerprint, tampered.CurrentFingerprint);
        await using (var db = new SqlConnection(f.ConnectionString))
            await db.ExecuteAsync("UPDATE est.BoqItem SET Quantity = 12 WHERE Id = @id", new { id = line.Id });
        Assert.Equal("MATCH", (await qs.OkAsync(qs.GetAsync<EstimateReviewDto>($"/api/boqs/{boqId}/review"))).Integrity);

        // ---- full comparison with the next version: quantity, price, takeoff, an added line, a removed line, by section and by element
        var v2 = await qs.OkAsync(qs.PostAsync<BoqDetail>($"/api/boqs/{boqId}/versions", new { revisionNote = "Điều chỉnh" }));
        var s2 = await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{v2.Id}/sheet"));
        var conc = s2.Rows.Single(r => r.ItemNo == "1.1");
        var dig = s2.Rows.Single(r => r.ItemNo == "1.2");
        var wall = s2.Rows.Single(r => r.ItemNo == "2.1");
        var sec2 = s2.Rows.Single(r => r.ItemNo == "2");
        var b2 = await qs.OkAsync(qs.PostAsync<BoqBatchResult>($"/api/boqs/{v2.Id}/items/batch", new
        {
            baseRevision = s2.ContentRevision,
            upserts = new object[]
            {
                new { id = dig.Id, itemNo = dig.ItemNo, itemType = dig.ItemType, description = dig.Description, uomId = dig.UomId, quantity = dig.Quantity,
                    unitPrice = 120_000m, sortOrder = dig.SortOrder, parentItemId = dig.ParentItemId },
                new { key = "d", itemNo = "2.2", itemType = "WORK", description = "Trát tường", uomId = m3, quantity = 5m, unitPrice = 200_000m, sortOrder = 6,
                    parentItemId = sec2.Id },
            },
            deletes = new[] { wall.Id },
        }));
        await qs.OkAsync(qs.PutAsync<TakeoffSaveResult>($"/api/boqs/{v2.Id}/items/{conc.Id}/takeoff", new
        {
            baseRevision = b2.ContentRevision,
            lines = new object[] { new { description = "Móng M1", d1 = 2m, d2 = 2m, d3 = 1m, count = 3m } }, // 12 – same quantity, takeoff added
        }));
        var cmp = await qs.OkAsync(qs.GetAsync<BoqCompareResult>($"/api/boqs/{boqId}/compare/{v2.Id}"));
        Assert.Equal((1, 1), (cmp.Added, cmp.Removed));
        var rConc = cmp.Rows.Single(r => r.ItemNo == "1.1");
        Assert.Equal("CHANGED", rConc.Status);
        Assert.Equal(["TAKEOFF"], rConc.Changes!);
        Assert.Equal((0, 1), (rConc.TakeoffA, rConc.TakeoffB));
        Assert.Equal(["PRICE"], cmp.Rows.Single(r => r.ItemNo == "1.2").Changes!);
        Assert.Equal(1, cmp.ChangeCounts!["PRICE"]);
        Assert.Equal(1, cmp.ChangeCounts["TAKEOFF"]);
        var sections = cmp.Sections!;
        Assert.Equal((15_000_000m, 15_600_000m), (sections.Single(s => s.ItemNo == "1").AmountA, sections.Single(s => s.ItemNo == "1").AmountB));
        Assert.Equal((10_000_000m, 1_000_000m), (sections.Single(s => s.ItemNo == "2").AmountA, sections.Single(s => s.ItemNo == "2").AmountB));
        Assert.Equal((25_000_000m, 16_600_000m), (cmp.Elements!.NotAnalysedA, cmp.Elements.NotAnalysedB));
        Assert.Equal(cmp.DeltaTotal, sections.Sum(s => s.Delta));

        // ---- QS review: read only, every finding has a basis and a confidence in [0, 1]
        var review = await qs.OkAsync(qs.GetAsync<QsReview>($"/api/boqs/{v2.Id}/qs-review?suggestNorms=false"));
        Assert.Equal(3, review.Lines);
        Assert.All(review.Items, x => Assert.True(x.Basis.Length > 0 && x.Confidence is >= 0 and <= 1));
        Assert.Contains(review.Notes, n => n.Contains("chỉ đọc"));
        Assert.Equal((await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{v2.Id}/sheet"))).ContentRevision,
            (await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{v2.Id}/sheet"))).ContentRevision);

        // a BOQ outside any dossier goes through the same review workflow (V081); an empty one cannot be submitted
        var plain = await qs.OkAsync(qs.PostAsync<BoqDetail>("/api/boqs", new { boqName = "BOQ ngoài hồ sơ", boqType = "CONTRACT", projectId = project.Id, currencyCode = "VND" }));
        Assert.False((await qs.OkAsync(qs.GetAsync<EstimateReviewDto>($"/api/boqs/{plain.Id}/review"))).InDossier);
        Assert.Equal("BOQ_EMPTY", (await qs.PostAsync<EstimateReviewDto>($"/api/boqs/{plain.Id}/submit-review", new { note = (string?)null })).Error!.Code);
        await qs.OkAsync(qs.PostAsync<BoqDetail>($"/api/boqs/{plain.Id}/items", new
        {
            itemNo = "1", itemType = "WORK", description = "Bê tông lót", uomId = m3, quantity = 2m, unitPrice = 900_000m, sortOrder = 1,
        }));
        var plainSent = await qs.OkAsync(qs.PostAsync<EstimateReviewDto>($"/api/boqs/{plain.Id}/submit-review", new { note = (string?)null }));
        Assert.Equal("PENDING_APPROVAL", plainSent.Status);
        await Commercial.ApproveAsync(director, plainSent.ReviewInstanceId!.Value);
        Assert.Equal("APPROVED", (await qs.OkAsync(qs.GetAsync<BoqDetail>($"/api/boqs/{plain.Id}"))).Status);

        // the submitter gets no approval task even when also a director; another director approves
        var both = await TestData.CreateUserAsync(f, admin, "qsdir", [("QS", "PROJECT", project.Id), ("DIRECTOR", "TENANT", null)]);
        var qd = await f.LoginAsync(both.UserName, TestData.Password);
        var ownFile = await qd.OkAsync(qd.PostAsync<EstimateFileDetail>("/api/estimate-files",
            new { fileName = "Dự toán do QS kiêm giám đốc lập", fileType = "CONTRACT", projectId = project.Id, currencyCode = "VND" }));
        var ownBoq = ownFile.Versions.Single().BoqId;
        var ds = await qd.OkAsync(qd.GetAsync<BoqSheet>($"/api/boqs/{ownBoq}/sheet"));
        await qd.OkAsync(qd.PostAsync<BoqBatchResult>($"/api/boqs/{ownBoq}/items/batch",
            new { baseRevision = ds.ContentRevision, upserts = new[] { Row("x", "1", "WORK", "Bê tông lót", m3, 1m, 900_000m, 1) } }));
        var ownSent = await qd.OkAsync(qd.PostAsync<EstimateReviewDto>($"/api/boqs/{ownBoq}/submit-review", new { note = (string?)null }));
        var own = await qd.OkAsync(qd.GetAsync<PagedResult<TaskListItem>>("/api/workflow/tasks?pageSize=200"));
        Assert.DoesNotContain(own.Items, t => t.InstanceId == ownSent.ReviewInstanceId);
        await Commercial.ApproveAsync(director, ownSent.ReviewInstanceId!.Value);
        Assert.Equal("APPROVED", (await qd.OkAsync(qd.GetAsync<EstimateReviewDto>($"/api/boqs/{ownBoq}/review"))).Status);
    }

    [Fact]
    public async Task Qs_ai_tools_are_registered_read_only()
    {
        var admin = await f.LoginAsync();
        var tools = await admin.OkAsync(admin.GetAsync<List<ToolDto>>("/api/ai/os/tools"));
        foreach (var code in new[] { "est.qs_review", "est.version_compare" })
        {
            var t = Assert.Single(tools, x => x.ToolCode == code);
            Assert.Equal(("READ", "est.boq.view"), (t.RiskLevel, t.RequiredPermission));
        }
    }
}
