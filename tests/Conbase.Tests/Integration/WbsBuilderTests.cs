using System.Net;
using System.Text;
using ClosedXML.Excel;
using Conbase.Application.Construction;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>V062 – WBS Builder: codes, moves, stop / resume, copy, BOQ, Excel, templates, baselines.</summary>
[Collection("api")]
public class WbsBuilderTests(ConbaseFactory f)
{
    private static async Task<ProjectProgress> AddAsync(ApiClient api, long projectId, string code, string name, long? parentId = null, decimal weight = 1m,
        string? nodeType = null) =>
        await api.OkAsync(api.PostAsync<ProjectProgress>($"/api/projects/{projectId}/wbs", new { parentId, wbsCode = code, wbsName = name, weight, nodeType }));

    private static WbsItemDto Item(ProjectProgress p, string code) => p.Items.Single(i => i.WbsCode == code);

    private static MultipartFormDataContent Upload(byte[] bytes, string fileName, bool apply)
    {
        var form = new MultipartFormDataContent { { new ByteArrayContent(bytes), "file", fileName }, { new StringContent(apply ? "true" : "false"), "apply" } };
        return form;
    }

    [Fact]
    public async Task Wbs_tree_can_be_moved_stopped_copied_built_from_boq_and_versioned()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var pmUser = await TestData.CreateUserAsync(f, admin, "pm", [("PROJECT_MANAGER", "ASSIGNED_PROJECTS", null)]);
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id, pmUser.Id);
        var source = await TestData.CreateProjectAsync(admin, investor.Id, pmUser.Id);
        var pm = await f.LoginAsync(pmUser.UserName, TestData.Password);
        var engUser = await TestData.CreateUserAsync(f, admin, "ks", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        var url = $"/api/projects/{project.Id}/wbs";

        // ---- next code: "01", then parent code + ".01"
        Assert.Equal("01", (await pm.OkAsync(pm.GetAsync<WbsNextCode>($"{url}/next-code"))).Code);
        var wbs = await AddAsync(pm, project.Id, "01", "Phần móng", nodeType: "Giai đoạn");
        var p1 = Item(wbs, "01");
        Assert.Equal("Giai đoạn", p1.NodeType);
        Assert.Equal("ACTIVE", p1.Status);
        Assert.Equal("02", (await pm.OkAsync(pm.GetAsync<WbsNextCode>($"{url}/next-code"))).Code);
        Assert.Equal("01.01", (await pm.OkAsync(pm.GetAsync<WbsNextCode>($"{url}/next-code?parentId={p1.Id}"))).Code);
        await AddAsync(pm, project.Id, "01.01", "Đào đất", p1.Id);
        wbs = await AddAsync(pm, project.Id, "01.02", "Bê tông móng", p1.Id, 3m);
        Assert.Equal("01.03", (await pm.OkAsync(pm.GetAsync<WbsNextCode>($"{url}/next-code?parentId={p1.Id}"))).Code);
        wbs = await AddAsync(pm, project.Id, "02", "Phần thân");
        var p2 = Item(wbs, "02");
        var dig = Item(wbs, "01.01");
        var concrete = Item(wbs, "01.02");

        // ---- move: a branch goes under another parent, levels follow; cycles and > 10 levels are refused
        wbs = await pm.OkAsync(pm.PostAsync<ProjectProgress>($"{url}/move", new { items = new[] { new { id = p1.Id, parentId = (long?)p2.Id, sortOrder = 1 } } }));
        Assert.Equal(2, Item(wbs, "01").Level);
        Assert.Equal(3, Item(wbs, "01.02").Level);
        Assert.Equal(HttpStatusCode.BadRequest, (await pm.PostAsync<ProjectProgress>($"{url}/move", new
        {
            items = new[] { new { id = p2.Id, parentId = (long?)dig.Id, sortOrder = 1 } },
        })).Status);
        // a chain of 8 under 01.01 (level 3) → level 11 would be needed to move it one level deeper
        long? chainParent = dig.Id;
        for (var i = 1; i <= 7; i++) chainParent = Item(await AddAsync(pm, project.Id, $"C{i}", $"Cấp {i}", chainParent), $"C{i}").Id;
        Assert.Equal(10, Item(await pm.OkAsync(pm.GetAsync<ProjectProgress>(url)), "C7").Level);
        Assert.Equal(HttpStatusCode.BadRequest, (await pm.PostAsync<ProjectProgress>($"{url}/move", new
        {
            items = new[] { new { id = dig.Id, parentId = (long?)concrete.Id, sortOrder = 1 } },
        })).Status);
        // move back to the top and reorder
        wbs = await pm.OkAsync(pm.PostAsync<ProjectProgress>($"{url}/move", new
        {
            items = new[] { new { id = p1.Id, parentId = (long?)null, sortOrder = 1 }, new { id = p2.Id, parentId = (long?)null, sortOrder = 2 } },
        }));
        Assert.Equal(1, Item(wbs, "01").Level);
        Assert.Equal(9, Item(wbs, "C7").Level);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<ProjectProgress>($"{url}/move", new
        {
            items = new[] { new { id = p2.Id, parentId = (long?)null, sortOrder = 0 } },
        })).Status);

        // ---- stop / resume: the branch stops, no new progress report, a stopped parent takes no child, resume needs an active parent
        wbs = await pm.OkAsync(pm.PostAsync<ProjectProgress>($"{url}/{dig.Id}/status", new { status = "INACTIVE" }));
        Assert.Equal("INACTIVE", Item(wbs, "01.01").Status);
        Assert.Equal("INACTIVE", Item(wbs, "C7").Status);
        Assert.Equal("ACTIVE", Item(wbs, "01.02").Status);
        var c7 = Item(wbs, "C7");
        Assert.Equal(HttpStatusCode.BadRequest, (await eng.PostAsync<ProgressEntryDto>($"/api/projects/{project.Id}/progress", new { wbsItemId = c7.Id, progressPercent = 10m })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await pm.PostAsync<ProjectProgress>(url, new { parentId = c7.Id, wbsCode = "C8", wbsName = "x", weight = 1m })).Status);
        Assert.Equal("PARENT_INACTIVE", (await pm.PostAsync<ProjectProgress>($"{url}/{c7.Id}/status", new { status = "ACTIVE" })).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await pm.PostAsync<ProjectProgress>($"{url}/{c7.Id}/status", new { status = "DELETED" })).Status);
        // a stopped item cannot be linked to a new field issue
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<FieldIssueDetail>($"/api/projects/{project.Id}/field-issues", new
        {
            issueType = "QUALITY", title = "Sạt mái đào", description = "Mái đào hố móng bị sạt.", severity = "LOW", wbsItemId = dig.Id,
        })).Status);
        wbs = await pm.OkAsync(pm.PostAsync<ProjectProgress>($"{url}/{dig.Id}/status", new { status = "ACTIVE" }));
        Assert.Equal("ACTIVE", Item(wbs, "01.01").Status);
        Assert.Equal("INACTIVE", Item(wbs, "C1").Status); // resuming does not cascade

        // ---- delete: an item used by a document is kept, with the document named
        await admin.OkAsync(admin.PostAsync<FieldIssueDetail>($"/api/projects/{project.Id}/field-issues", new
        {
            issueType = "QUALITY", title = "Rỗ mặt bê tông", description = "Rỗ tổ ong sau tháo cốp pha.", severity = "LOW", wbsItemId = concrete.Id,
        }));
        var inUse = await pm.DeleteAsync<ProjectProgress>($"{url}/{concrete.Id}");
        Assert.Equal("WBS_IN_USE", inUse.Error!.Code);
        Assert.Contains("sự cố hiện trường", inUse.Error.Message);

        // ---- baseline: freeze, change, compare
        var b1 = await pm.OkAsync(pm.PostAsync<WbsBaselineDto>($"{url}/baselines", new { baselineName = "Kế hoạch ký hợp đồng" }));
        Assert.Equal(1, b1.BaselineNo);
        Assert.Equal(wbs.Items.Count, b1.ItemCount);
        await pm.OkAsync(pm.PutAsync<ProjectProgress>($"{url}/{concrete.Id}", new { parentId = p1.Id, wbsCode = "01.02", wbsName = "Bê tông móng M300", weight = 3m }));
        await AddAsync(pm, project.Id, "03", "Hoàn thiện");
        var cmp = await pm.OkAsync(pm.GetAsync<WbsCompareResult>($"{url}/baselines/{b1.Id}/compare"));
        Assert.Equal(1, cmp.Added);
        Assert.Equal(0, cmp.Removed);
        Assert.Equal(1, cmp.Changed);
        Assert.Contains("wbsName", cmp.Lines.Single(l => l.WbsCode == "01.02").Fields);
        Assert.Equal("ADDED", cmp.Lines.Single(l => l.WbsCode == "03").Change);
        Assert.Equal(2, (await pm.OkAsync(pm.PostAsync<WbsBaselineDto>($"{url}/baselines", new { baselineName = "Điều chỉnh 1" }))).BaselineNo);
        Assert.Equal(2, (await eng.OkAsync(eng.GetAsync<IReadOnlyList<WbsBaselineDto>>($"{url}/baselines"))).Count);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<WbsBaselineDto>($"{url}/baselines", new { baselineName = "x" })).Status);

        // ---- copy from another project: prefix, clash → DUPLICATE_CODE, under a chosen parent
        await AddAsync(pm, source.Id, "01", "Chuẩn bị", nodeType: "Giai đoạn");
        var src = await AddAsync(pm, source.Id, "02", "Kết cấu");
        await AddAsync(pm, source.Id, "02.01", "Cột", Item(src, "02").Id);
        Assert.Equal("DUPLICATE_CODE", (await pm.PostAsync<WbsBuildResult>($"{url}/copy", new { sourceProjectId = source.Id })).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await pm.PostAsync<WbsBuildResult>($"{url}/copy", new { sourceProjectId = source.Id, templateId = 1 })).Status);
        var copied = await pm.OkAsync(pm.PostAsync<WbsBuildResult>($"{url}/copy", new { sourceProjectId = source.Id, codePrefix = "cp-", targetParentId = p2.Id }));
        Assert.Equal(3, copied.Created);
        Assert.Equal(2, Item(copied.Progress, "CP-01").Level);
        Assert.Equal(3, Item(copied.Progress, "CP-02.01").Level);
        Assert.Equal(Item(copied.Progress, "CP-02").Id, Item(copied.Progress, "CP-02.01").ParentId);
        Assert.Equal("Giai đoạn", Item(copied.Progress, "CP-01").NodeType);

        // ---- templates: saved from a project (stopped branches left out), copied into another project, deleted
        var tplCode = TestData.Unique("WBS");
        var tpl = await pm.OkAsync(pm.PostAsync<WbsTemplateDetail>($"{url}/save-template", new { templateCode = tplCode, templateName = "Nhà dân dụng" }));
        Assert.Equal(copied.Progress.Items.Count(i => i.Status == "ACTIVE"), tpl.Template.ItemCount);
        Assert.DoesNotContain(tpl.Items, i => i.WbsCode == "C1");
        Assert.Equal(HttpStatusCode.BadRequest, (await pm.PostAsync<WbsTemplateDetail>($"{url}/save-template", new { templateCode = tplCode, templateName = "Trùng" })).Status);
        Assert.Contains(await pm.OkAsync(pm.GetAsync<IReadOnlyList<WbsTemplateDto>>("/api/wbs-templates")), t => t.Id == tpl.Template.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.GetAsync<IReadOnlyList<WbsTemplateDto>>("/api/wbs-templates")).Status);
        var target = await TestData.CreateProjectAsync(admin, investor.Id, pmUser.Id);
        var fromTpl = await pm.OkAsync(pm.PostAsync<WbsBuildResult>($"/api/projects/{target.Id}/wbs/copy", new { templateId = tpl.Template.Id }));
        Assert.Equal(tpl.Template.ItemCount, fromTpl.Created);
        Assert.Equal(1, Item(fromTpl.Progress, "01").Level);
        Assert.Equal(3, Item(fromTpl.Progress, "CP-02.01").Level);
        await pm.OkAsync(pm.DeleteAsync<bool>($"/api/wbs-templates/{tpl.Template.Id}"));
        Assert.Equal(HttpStatusCode.NotFound, (await pm.GetAsync<WbsTemplateDetail>($"/api/wbs-templates/{tpl.Template.Id}")).Status);

        // ---- from BOQ: sections and work lines become items, the BOQ is not changed
        var boq = await Procurement.ApprovedBoqAsync(admin, director, target.Id);
        var fromBoq = await pm.OkAsync(pm.PostAsync<WbsBuildResult>($"/api/projects/{target.Id}/wbs/from-boq", new { boqId = boq.Id, codePrefix = "BOQ-" }));
        Assert.Equal(3, fromBoq.Created);
        Assert.Equal("Hạng mục", Item(fromBoq.Progress, "BOQ-A").NodeType);
        Assert.Equal(Item(fromBoq.Progress, "BOQ-A").Id, Item(fromBoq.Progress, "BOQ-A.1").ParentId);
        Assert.Equal("Công việc", Item(fromBoq.Progress, "BOQ-A.2").NodeType);
        var boqAfter = await admin.OkAsync(admin.GetAsync<Conbase.Application.Estimates.BoqDetail>($"/api/boqs/{boq.Id}"));
        Assert.Equal(boq.Items.Count, boqAfter.Items.Count);
        Assert.Equal(boq.Status, boqAfter.Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await pm.PostAsync<WbsBuildResult>($"{url}/from-boq", new { boqId = boq.Id })).Status); // BOQ of another project

        // ---- Excel: export, change, preview, apply; errors write nothing
        var xlsx = await pm.Http.GetByteArrayAsync($"/api/projects/{target.Id}/wbs/export");
        Assert.Contains(f.Exports.For("CONSTRUCTION", target.Id), x => x.Request.DocumentType == "WBS" && x.Request.RowCount > 0); // docs/27
        byte[] edited;
        using (var wb = new XLWorkbook(new MemoryStream(xlsx)))
        {
            var ws = wb.Worksheets.First();
            Assert.Equal("Mã WBS", ws.Cell(1, 1).GetString());
            var row = ws.RowsUsed().First(r => r.Cell(1).GetString() == "BOQ-A.2");
            row.Cell(3).Value = "Bê tông lót đá 4x6";
            row.Cell(8).Value = "2027-01-05";
            row.Cell(9).Value = "2027-01-20";
            var last = ws.LastRowUsed()!.RowNumber();
            ws.Cell(last + 1, 1).Value = "BOQ-A.3";
            ws.Cell(last + 1, 2).Value = "BOQ-A";
            ws.Cell(last + 1, 3).Value = "Giằng móng";
            ws.Cell(last + 2, 1).Value = "BOQ-A.3.01";
            ws.Cell(last + 2, 2).Value = "BOQ-A.3";
            ws.Cell(last + 2, 3).Value = "Cốt thép giằng";
            ws.Cell(last + 2, 10).Value = "Có";
            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            edited = ms.ToArray();
        }
        var preview = await pm.OkAsync(pm.SendFormAsync<WbsImportResult>($"/api/projects/{target.Id}/wbs/import", Upload(edited, "wbs.xlsx", false)));
        Assert.False(preview.Applied);
        Assert.Equal(2, preview.Created);
        Assert.Equal(1, preview.Updated);
        Assert.Empty(preview.Errors);
        Assert.DoesNotContain((await pm.OkAsync(pm.GetAsync<ProjectProgress>($"/api/projects/{target.Id}/wbs"))).Items, i => i.WbsCode == "BOQ-A.3");
        var applied = await pm.OkAsync(pm.SendFormAsync<WbsImportResult>($"/api/projects/{target.Id}/wbs/import", Upload(edited, "wbs.xlsx", true)));
        Assert.True(applied.Applied);
        Assert.Equal("Bê tông lót đá 4x6", Item(applied.Progress!, "BOQ-A.2").WbsName);
        Assert.Equal(new DateOnly(2027, 1, 5), Item(applied.Progress!, "BOQ-A.2").PlannedStart);
        Assert.Equal(3, Item(applied.Progress!, "BOQ-A.3.01").Level);
        Assert.True(Item(applied.Progress!, "BOQ-A.3.01").IsMilestone);
        // the same file again changes nothing
        var again = await pm.OkAsync(pm.SendFormAsync<WbsImportResult>($"/api/projects/{target.Id}/wbs/import", Upload(edited, "wbs.xlsx", true)));
        Assert.Equal(0, again.Created + again.Updated);

        var bad = new StringBuilder("Mã WBS,Mã cha,Tên hạng mục,Trọng số,Bắt đầu KH\n")
            .Append("NEW-1,,Hạng mục mới,1,\n")
            .Append("BOQ-A.1,BOQ-A.2,Đổi cha,1,\n")    // parent change refused
            .Append("NEW-2,KHONG-CO,Cha không có,1,\n") // unknown parent
            .Append("NEW-3,,,1,\n")                    // no name
            .Append("NEW-4,,Trọng số sai,-1,\n")
            .Append("NEW-5,,Ngày sai,1,31/02/2027\n")
            .Append("NEW-1,,Lặp,1,\n");
        var rejected = await pm.OkAsync(pm.SendFormAsync<WbsImportResult>($"/api/projects/{target.Id}/wbs/import",
            Upload(Encoding.UTF8.GetBytes(bad.ToString()), "wbs.csv", true)));
        Assert.False(rejected.Applied);
        Assert.Equal([3, 4, 5, 6, 7, 8], rejected.Errors.Select(e => e.Row).ToArray());
        Assert.DoesNotContain((await pm.OkAsync(pm.GetAsync<ProjectProgress>($"/api/projects/{target.Id}/wbs"))).Items, i => i.WbsCode == "NEW-1");
        Assert.Equal(HttpStatusCode.BadRequest, (await pm.SendFormAsync<WbsImportResult>($"/api/projects/{target.Id}/wbs/import",
            Upload([1, 2, 3], "wbs.pdf", false))).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.SendFormAsync<WbsImportResult>($"{url}/import", Upload(edited, "wbs.xlsx", false))).Status);
    }
}
