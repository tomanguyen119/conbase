using System.Net;
using Conbase.Application.Estimates;
using Conbase.Application.Finance;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>V061 CBS: attributes, edit with concurrency, no cycle, cascade stop, delete refused while used (with where), defaults never overwrite.</summary>
[Collection("api")]
public class CostCodeTests(ConbaseFactory f)
{
    [Fact]
    public async Task Cbs_tree_edit_stop_delete_and_defaults()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var kg = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "KG");

        // ---- create a small tree with the new attributes (old clients still send only code / name / element)
        var root = await admin.OkAsync(admin.PostAsync<CostCodeDto>("/api/boqs/cost-codes", new
        {
            costCode = TestData.Unique("QL"), costName = "Quản lý công trường", costElement = "OVERHEAD", costBehavior = "INDIRECT", variability = "FIXED",
            allocationRule = "TIME", isTimeRelated = true, sortOrder = 5, description = "Lương ban chỉ huy, lán trại",
        }));
        Assert.Equal(("INDIRECT", "FIXED", "TIME", true, 5), (root.CostBehavior, root.Variability, root.AllocationRule, root.IsTimeRelated, root.SortOrder));
        var child = await admin.OkAsync(admin.PostAsync<CostCodeDto>("/api/boqs/cost-codes", new
        {
            costCode = TestData.Unique("QL"), costName = "Lương ban chỉ huy", parentId = root.Id, costElement = "LABOR", defaultUomId = kg.Id,
        }));
        Assert.Equal(("DIRECT", "VARIABLE", "NONE", "KG"), (child.CostBehavior, child.Variability, child.AllocationRule, child.DefaultUomCode));
        var grand = await admin.OkAsync(admin.PostAsync<CostCodeDto>("/api/boqs/cost-codes", new
        {
            costCode = TestData.Unique("QL"), costName = "Phụ cấp", parentId = child.Id, costElement = "LABOR",
        }));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CostCodeDto>("/api/boqs/cost-codes", new
        {
            costCode = TestData.Unique("X"), costName = "Sai", costElement = "LABOR", costBehavior = "HALF",
        })).Status);

        // ---- edit: a node cannot move under itself or its descendants; a stale row version is refused
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<CostCodeDto>($"/api/boqs/cost-codes/{root.Id}", new
        {
            root.CostCode, root.CostName, parentId = grand.Id, root.CostElement, rowVersion = root.RowVersion,
        })).Status);
        var edited = await admin.OkAsync(admin.PutAsync<CostCodeDto>($"/api/boqs/cost-codes/{child.Id}", new
        {
            child.CostCode, costName = "Lương BCH công trường", parentId = root.Id, costElement = "LABOR", costBehavior = "INDIRECT", variability = "FIXED",
            allocationRule = "TIME", isTimeRelated = true, rowVersion = child.RowVersion,
        }));
        Assert.Equal(("Lương BCH công trường", "INDIRECT", (long?)null), (edited.CostName, edited.CostBehavior, edited.DefaultUomId));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsync<CostCodeDto>($"/api/boqs/cost-codes/{child.Id}", new
        {
            child.CostCode, costName = "Cũ", parentId = root.Id, costElement = "LABOR", rowVersion = child.RowVersion,
        })).Status);

        // ---- stop the root: the whole branch stops; a stopped code cannot be picked as parent; the child cannot restart before its parent
        var all = await admin.OkAsync(admin.PostAsync<List<CostCodeDto>>($"/api/boqs/cost-codes/{root.Id}/active", new { isActive = false }));
        Assert.All(all.Where(c => c.Id == root.Id || c.Id == child.Id || c.Id == grand.Id), c => Assert.False(c.IsActive));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CostCodeDto>("/api/boqs/cost-codes", new
        {
            costCode = TestData.Unique("X"), costName = "Con mới", parentId = root.Id, costElement = "LABOR",
        })).Status);
        Assert.Equal("PARENT_INACTIVE", (await admin.PostAsync<List<CostCodeDto>>($"/api/boqs/cost-codes/{child.Id}/active", new { isActive = true })).Error!.Code);
        await admin.OkAsync(admin.PostAsync<List<CostCodeDto>>($"/api/boqs/cost-codes/{root.Id}/active", new { isActive = true }));
        all = await admin.OkAsync(admin.PostAsync<List<CostCodeDto>>($"/api/boqs/cost-codes/{child.Id}/active", new { isActive = true }));
        Assert.True(all.Single(c => c.Id == child.Id).IsActive);
        Assert.False(all.Single(c => c.Id == grand.Id).IsActive); // resuming does not cascade: each code is turned back on on purpose

        // ---- delete: refused while it has children or is used (the message says where); allowed once free
        Assert.Equal("COST_CODE_HAS_CHILDREN", (await admin.DeleteAsync<bool>($"/api/boqs/cost-codes/{root.Id}")).Error!.Code);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var budget = await admin.OkAsync(admin.PostAsync<BudgetDetail>($"/api/projects/{project.Id}/budgets", null));
        await admin.OkAsync(admin.PutAsync<BudgetDetail>($"/api/budgets/{budget.Id}", new
        {
            lines = new object[] { new { costCodeId = child.Id, description = "Lương BCH", amount = 10_000_000m } }, rowVersion = budget.RowVersion,
        }));
        await admin.OkAsync(admin.DeleteAsync<bool>($"/api/boqs/cost-codes/{grand.Id}"));
        var inUse = (await admin.DeleteAsync<bool>($"/api/boqs/cost-codes/{child.Id}")).Error!;
        Assert.Equal("COST_CODE_IN_USE", inUse.Code);
        Assert.Contains("1 dòng ngân sách", inUse.Message);
        // the code of a used node cannot change (documents and reports show it); its name can
        edited = await admin.OkAsync(admin.GetAsync<List<CostCodeDto>>("/api/boqs/cost-codes")).ContinueWith(t => t.Result.Single(c => c.Id == child.Id));
        Assert.Equal("COST_CODE_IN_USE", (await admin.PutAsync<CostCodeDto>($"/api/boqs/cost-codes/{child.Id}", new
        {
            costCode = TestData.Unique("NEW"), edited.CostName, parentId = root.Id, costElement = "LABOR", rowVersion = edited.RowVersion,
        })).Error!.Code);
        var list = await admin.OkAsync(admin.GetAsync<List<CostCodeDto>>("/api/boqs/cost-codes"));
        Assert.DoesNotContain(list, c => c.Id == grand.Id);
        Assert.Contains(list, c => c.Id == child.Id);

        // ---- defaults: only missing codes are added, an existing one keeps its own name, a second load adds nothing
        var first = await admin.OkAsync(admin.PostAsync<CostCodeDefaultsResult>("/api/boqs/cost-codes/defaults", null));
        Assert.Equal(11, first.Added + first.Skipped);
        var khac = first.Items.Single(c => c.CostCode == "KHAC");
        await admin.OkAsync(admin.PutAsync<CostCodeDto>($"/api/boqs/cost-codes/{khac.Id}", new
        {
            khac.CostCode, costName = "Chi phí khác của công ty", khac.CostElement, costBehavior = khac.CostBehavior, rowVersion = khac.RowVersion,
        }));
        var second = await admin.OkAsync(admin.PostAsync<CostCodeDefaultsResult>("/api/boqs/cost-codes/defaults", null));
        Assert.Equal((0, 11), (second.Added, second.Skipped));
        Assert.Equal("Chi phí khác của công ty", second.Items.Single(c => c.CostCode == "KHAC").CostName);
        var qlct = second.Items.Single(c => c.CostCode == "QLCT");
        Assert.True(qlct.IsTimeRelated);
        Assert.Equal("INDIRECT", qlct.CostBehavior);

        // ---- server-side permission: a user without BOQ management cannot change the CBS (can still read it where allowed)
        var accountant = await Fin.AccountantAsync(f, admin);
        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.PostAsync<CostCodeDefaultsResult>("/api/boqs/cost-codes/defaults", null)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.DeleteAsync<bool>($"/api/boqs/cost-codes/{root.Id}")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.PostAsync<List<CostCodeDto>>($"/api/boqs/cost-codes/{root.Id}/active", new { isActive = false })).Status);
    }

    /// <summary>Mô phỏng 10 dự án: nhiều người bấm "nạp CBS mặc định" cùng lúc trên một doanh nghiệp mới → trước đây 409 DUPLICATE; nay mọi lần đều thành công, mỗi mã đúng một lần.</summary>
    [Fact]
    public async Task Loading_default_cbs_concurrently_is_idempotent()
    {
        var (admin, _, _) = await IdentityKit.NewTenantAsync(f);
        var before = (await admin.OkAsync(admin.GetAsync<List<CostCodeDto>>("/api/boqs/cost-codes"))).Select(c => c.CostCode).ToHashSet();
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => admin.PostAsync<CostCodeDefaultsResult>("/api/boqs/cost-codes/defaults", null)));
        Assert.All(results, r => Assert.True(r.Status == HttpStatusCode.OK, $"{r.Status} {r.Error?.Code}"));
        var added = results.Sum(r => r.Data!.Added);
        var codes = results[0].Data!.Items.Select(c => c.CostCode).ToList();
        var after = (await admin.OkAsync(admin.GetAsync<List<CostCodeDto>>("/api/boqs/cost-codes"))).Select(c => c.CostCode).ToList();
        Assert.Equal(after.Count, after.Distinct().Count());
        Assert.Equal(after.Count - before.Count, added);
        Assert.All(new[] { "VT", "NC", "MTB", "TP", "KHAC" }, c => Assert.Contains(c, after));
        Assert.NotEmpty(codes);
    }
}
