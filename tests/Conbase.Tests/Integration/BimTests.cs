using System.Net;
using System.Net.Http.Headers;
using Conbase.Application.AiOs;
using Conbase.Application.Bim;
using Conbase.Application.Construction;
using Conbase.Application.Estimates;
using Conbase.Application.Finance;
using Conbase.Application.Projects;
using Conbase.Application.Purchasing;
using Conbase.Infrastructure.Jobs;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// S5 – Project Digital Twin through the real API, the real background worker and the real database, with real IFC4 files (tests/fixtures/bim):
/// upload → background processing → elements → links to ERP records → a new model version (links kept by GlobalId, lost ones ORPHANED, restored when the
/// element comes back, remapped by a person), broken files, 4D from verified field progress only, 5D without counting a transaction twice,
/// permissions, project scope and tenant isolation.
/// </summary>
[Collection("api")]
public class BimTests(ConbaseFactory f)
{
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", "bim", name);
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    private async Task<ApiClient> AsAsync(ApiClient admin, string prefix, params (string Role, string Scope, long? ProjectId)[] roles)
    {
        var u = await TestData.CreateUserAsync(f, admin, prefix, roles);
        return await f.LoginAsync(u.UserName, TestData.Password);
    }

    private BimProcessingWorker Worker() =>
        new(f.Services.GetRequiredService<IServiceScopeFactory>(), new JobOptions(), new BimOptions(), NullLogger<BimProcessingWorker>.Instance);

    private static Task<ApiClient.Result<ModelVersionDto>> UploadAsync(ApiClient api, long modelId, byte[] content, string fileName, string? note = null)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);
        if (note is not null) form.Add(new StringContent(note), "changeNote");
        return api.SendFormAsync<ModelVersionDto>($"/api/bim/models/{modelId}/versions", form);
    }

    private static Task<ApiClient.Result<ModelVersionDto>> UploadFixtureAsync(ApiClient api, long modelId, string name) =>
        UploadAsync(api, modelId, File.ReadAllBytes(Fixture(name)), name);

    private static Task<BimModelDto> ModelAsync(ApiClient api, long projectId, string discipline = "STRUCTURE") =>
        api.OkAsync(api.PostAsync<BimModelDto>($"/api/projects/{projectId}/bim/models", new
        {
            modelCode = TestData.Unique("M"), modelName = "Mô hình kết cấu", discipline, description = (string?)null,
        }));

    private static async Task<Dictionary<string, ElementDto>> ElementsByTagAsync(ApiClient api, long modelId, long? versionId = null)
    {
        var page = await api.OkAsync(api.GetAsync<PagedResult<ElementDto>>(
            $"/api/bim/models/{modelId}/elements?pageSize=100" + (versionId is null ? "" : $"&versionId={versionId}")));
        return page.Items.Where(e => e.Tag is not null).ToDictionary(e => e.Tag!);
    }

    private static Task<MappingCreateResult> MapAsync(ApiClient api, long modelId, IEnumerable<string> guids, string type, long targetId) =>
        api.OkAsync(api.PostAsync<MappingCreateResult>("/api/bim/elements/mappings", new
        {
            modelId, globalIds = guids.ToArray(), targetType = type, targetId, note = (string?)null,
        }));

    /// <summary>Uploads a fixture and runs the background worker once; the version must be READY.</summary>
    private async Task<ModelVersionDto> ProcessedAsync(ApiClient api, long modelId, string fixture)
    {
        var v = await api.OkAsync(UploadFixtureAsync(api, modelId, fixture));
        Assert.Equal(BimValues.Pending, v.Status);
        Assert.True(await Worker().RunOnceAsync(CancellationToken.None) >= 1);
        var detail = await api.OkAsync(api.GetAsync<BimModelDetail>($"/api/bim/models/{modelId}"));
        var done = detail.Versions.Single(x => x.Id == v.Id);
        Assert.True(done.Status == BimValues.Ready, $"version {done.VersionNo}: {done.Status} {done.Error}");
        return done;
    }

    [Fact]
    public async Task Ifc_upload_is_processed_in_the_background_and_links_survive_a_new_model_version_by_global_id()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var model = await ModelAsync(admin, project.Id);
        Assert.Equal("DUPLICATE_CODE", (await admin.PostAsync<BimModelDto>($"/api/projects/{project.Id}/bim/models", new
        {
            modelCode = model.ModelCode, modelName = "Trùng mã", discipline = "MEP",
        })).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<BimModelDto>($"/api/projects/{project.Id}/bim/models", new
        {
            modelCode = TestData.Unique("M"), modelName = "Sai bộ môn", discipline = "REVIT",
        })).Status);

        // 1. the upload only stores the file and queues it: nothing is parsed inside the request
        var queued = await admin.OkAsync(UploadFixtureAsync(admin, model.Id, "building-v1.ifc"));
        Assert.Equal((1, BimValues.Pending, 0), (queued.VersionNo, queued.Status, queued.ElementCount));
        await using (var db = f.OpenDb())
        {
            Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM bim.Element WHERE VersionId = @id", new { id = queued.Id }));
            Assert.Equal("QUEUED", await db.ExecuteScalarAsync<string>("SELECT Status FROM bim.ProcessingJob WHERE VersionId = @id", new { id = queued.Id }));
        }
        Assert.Equal("BIM_NO_VERSION", (await admin.GetAsync<PagedResult<ElementDto>>($"/api/bim/models/{model.Id}/elements")).Error!.Code);
        // only IFC files are accepted (Revit native is not supported)
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync(admin, model.Id, "dummy"u8.ToArray(), "model.rvt")).Status);

        // 2. the worker parses it: 14 elements on 2 storeys, quantities in SI units, the event is published once
        Assert.Equal(1, await Worker().RunOnceAsync(CancellationToken.None));
        Assert.Equal(0, await Worker().RunOnceAsync(CancellationToken.None)); // nothing left
        var detail = await admin.OkAsync(admin.GetAsync<BimModelDetail>($"/api/bim/models/{model.Id}"));
        var v1 = Assert.Single(detail.Versions);
        Assert.Equal((BimValues.Ready, "IFC4", 14, 2, true), (v1.Status, v1.IfcSchema, v1.ElementCount, v1.StoreyCount, v1.IsCurrent));
        Assert.Equal(["Tầng 1", "Tầng 2"], detail.Storeys.Select(s => s.Name));
        Assert.Equal(3.2m, detail.Storeys[1].Elevation);
        Assert.Contains(detail.Types, t => t.IfcType == "IFCWALL" && t.Count == 8);

        var els = await ElementsByTagAsync(admin, model.Id);
        Assert.Equal(14, els.Count);
        Assert.Equal(("IFCCOLUMN", "Cột C4", "Tầng 1"), (els["C4"].IfcType, els["C4"].Name, els["C4"].StoreyName));
        Assert.Equal(0.48m, els["C4"].Volume);
        var walls = await admin.OkAsync(admin.GetAsync<PagedResult<ElementDto>>($"/api/bim/models/{model.Id}/elements?ifcType=IFCWALL&storeyId={detail.Storeys[0].Id}"));
        Assert.Equal(4, walls.Total);
        var byGuid = await admin.OkAsync(admin.GetAsync<PagedResult<ElementDto>>($"/api/bim/models/{model.Id}/elements?search={els["W11"].GlobalId}"));
        Assert.Equal("W11", Assert.Single(byGuid.Items).Tag);
        var w11 = await admin.OkAsync(admin.GetAsync<ElementDetailDto>($"/api/bim/elements/{els["W11"].GlobalId}?modelId={model.Id}"));
        Assert.Contains(w11.Properties, p => p.SetName == "Pset_WallCommon" && p.Name == "FireRating" && p.Value == "REI 120");
        Assert.Equal(BimValues.Unmapped, w11.FourDStatus);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<ElementDetailDto>($"/api/bim/models/{model.Id}/elements/0000000000000000000000")).Status);

        // 3. link the columns to a WBS item and the slabs to a BOQ line (many-to-many, by GlobalId; the ERP keys stay ERP keys)
        var wbs = await admin.OkAsync(admin.PostAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs", new { wbsCode = "K1", wbsName = "Kết cấu tầng 1", weight = 1m }));
        var k1 = wbs.Items.Single(i => i.WbsCode == "K1");
        var columns = new[] { "C1", "C2", "C3", "C4" }.Select(t => els[t].GlobalId).ToArray();
        var created = await MapAsync(admin, model.Id, columns, "WBS", k1.Id);
        Assert.Equal((4, 0), (created.Created, created.AlreadyMapped));
        Assert.All(created.Mappings, m => Assert.Equal(("K1", BimValues.Active, 1), (m.TargetCode, m.Status, m.ValidFromVersionNo)));
        var again = await MapAsync(admin, model.Id, columns, "WBS", k1.Id); // idempotent: no duplicate link
        Assert.Equal((0, 4), (again.Created, again.AlreadyMapped));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<MappingCreateResult>("/api/bim/elements/mappings", new
        {
            modelId = model.Id, globalIds = new[] { "not-a-guid" }, targetType = "WBS", targetId = k1.Id,
        })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<MappingCreateResult>("/api/bim/elements/mappings", new
        {
            modelId = model.Id, globalIds = new[] { columns[0] }, targetType = "EMPLOYEE", targetId = 1,
        })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync<MappingCreateResult>("/api/bim/elements/mappings", new
        {
            modelId = model.Id, globalIds = new[] { columns[0] }, targetType = "WBS", targetId = long.MaxValue,
        })).Status);
        // a WBS item of another project cannot be linked
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        var otherWbs = (await admin.OkAsync(admin.PostAsync<ProjectProgress>($"/api/projects/{other.Id}/wbs", new { wbsCode = "X", wbsName = "Khác", weight = 1m }))).Items.Single();
        Assert.Equal("BIM_TARGET_OTHER_PROJECT", (await admin.PostAsync<MappingCreateResult>("/api/bim/elements/mappings", new
        {
            modelId = model.Id, globalIds = new[] { columns[0] }, targetType = "WBS", targetId = otherWbs.Id,
        })).Error!.Code);
        var c4Link = created.Mappings.Single(m => m.GlobalId == els["C4"].GlobalId);

        // 4. version 2: C4 removed, beam B21 added, W11 changed. The worker carries links by GlobalId; C4's link is ORPHANED, never deleted
        var v2 = await ProcessedAsync(admin, model.Id, "building-v2.ifc");
        Assert.Equal((2, 14, true), (v2.VersionNo, v2.ElementCount, v2.IsCurrent));
        var links = await admin.OkAsync(admin.GetAsync<PagedResult<MappingDto>>($"/api/projects/{project.Id}/bim/mappings?modelId={model.Id}"));
        Assert.Equal(4, links.Total);
        Assert.Equal(BimValues.Orphaned, links.Items.Single(m => m.Id == c4Link.Id).Status);
        Assert.All(links.Items.Where(m => m.Id != c4Link.Id), m => Assert.Equal((BimValues.Active, 2), (m.Status, m.LastSeenVersionNo)));
        Assert.Equal(1, (await admin.OkAsync(admin.GetAsync<BimModelDetail>($"/api/bim/models/{model.Id}"))).Mappings
            .Single(s => s.Status == BimValues.Orphaned).Count);
        var history = await admin.OkAsync(admin.GetAsync<List<MappingChangeDto>>($"/api/bim/mappings/{c4Link.Id}/history"));
        Assert.Equal(["ORPHANED", "CREATED"], history.Select(h => h.Action));
        Assert.Equal(2, history[0].VersionNo);
        await using (var db = f.OpenDb())
        {
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ai.BusinessEvent WHERE IdempotencyKey = @k", new { k = $"Bim.VersionProcessed:{v2.Id}" }));
            Assert.Equal(4, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM bim.ElementMapping WHERE ModelId = @id", new { id = model.Id }));
        }
        var orphans = await admin.OkAsync(admin.GetAsync<List<OrphanDto>>($"/api/bim/models/{model.Id}/orphans"));
        var orphan = Assert.Single(orphans);
        Assert.Equal(("IFCCOLUMN", "Cột C4"), (orphan.LastSeen!.IfcType, orphan.LastSeen.Name));
        Assert.All(orphan.Suggestions, s => Assert.Equal("IFCCOLUMN", s.IfcType)); // suggestions are only suggestions: nothing was remapped
        var oldEls = await ElementsByTagAsync(admin, model.Id, v1.Id);
        var newEls = await ElementsByTagAsync(admin, model.Id);
        Assert.False(newEls.ContainsKey("C4"));
        Assert.Equal(oldEls["W11"].GlobalId, newEls["W11"].GlobalId);
        // linking an element that is not in the current version is refused
        Assert.Equal("BIM_ELEMENT_NOT_IN_VERSION", (await admin.PostAsync<MappingCreateResult>("/api/bim/elements/mappings", new
        {
            modelId = model.Id, globalIds = new[] { els["C4"].GlobalId }, targetType = "WBS", targetId = k1.Id,
        })).Error!.Code);

        // 5. compare: +B21, −C4, W11 changed; the removed element carries one link
        var cmp = await admin.OkAsync(admin.GetAsync<VersionCompareDto>($"/api/bim/models/{model.Id}/compare?from={v1.Id}&to={v2.Id}"));
        Assert.Equal((1, 1, 1), (cmp.Added, cmp.Removed, cmp.MappingsOnRemoved));
        Assert.True(cmp.Changed >= 1);
        Assert.Equal("B21", cmp.Items.Single(i => i.Change == "ADDED").Tag);
        Assert.Equal("C4", cmp.Items.Single(i => i.Change == "REMOVED").Tag);
        Assert.Contains(cmp.Items, i => i.Change == "CHANGED" && i.Tag == "W11");

        // 6. the same element coming back (version 3 = the v1 file) restores the link
        var v3 = await ProcessedAsync(admin, model.Id, "building-v1.ifc");
        Assert.Equal(3, v3.VersionNo);
        var restored = await admin.OkAsync(admin.GetAsync<PagedResult<MappingDto>>($"/api/projects/{project.Id}/bim/mappings?modelId={model.Id}"));
        Assert.All(restored.Items, m => Assert.Equal(BimValues.Active, m.Status));
        Assert.Equal("RESTORED", (await admin.OkAsync(admin.GetAsync<List<MappingChangeDto>>($"/api/bim/mappings/{c4Link.Id}/history")))[0].Action);

        // 7. version 4 drops C4 again; a person remaps the lost link to the new beam (a duplicate remap is refused), or removes it with a reason
        await ProcessedAsync(admin, model.Id, "building-v2.ifc");
        newEls = await ElementsByTagAsync(admin, model.Id);
        Assert.Equal("DUPLICATE_MAPPING", (await admin.PostAsync<MappingDto>($"/api/bim/mappings/{c4Link.Id}/remap",
            new { newGlobalId = newEls["C1"].GlobalId, note = "trùng" })).Error!.Code);
        var remapped = await admin.OkAsync(admin.PostAsync<MappingDto>($"/api/bim/mappings/{c4Link.Id}/remap",
            new { newGlobalId = newEls["B21"].GlobalId, note = "Cột C4 thay bằng dầm B21" }));
        Assert.Equal((BimValues.Active, newEls["B21"].GlobalId), (remapped.Status, remapped.GlobalId));
        history = await admin.OkAsync(admin.GetAsync<List<MappingChangeDto>>($"/api/bim/mappings/{c4Link.Id}/history"));
        Assert.Equal("REMAPPED", history[0].Action);
        Assert.Equal((els["C4"].GlobalId, newEls["B21"].GlobalId), (history[0].OldGlobalId, history[0].NewGlobalId));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<bool>($"/api/bim/mappings/{c4Link.Id}/remove", new { reason = "" })).Status);
        await admin.OkAsync(admin.PostAsync<bool>($"/api/bim/mappings/{c4Link.Id}/remove", new { reason = "Thiết kế bỏ cấu kiện" }));
        await using (var db = f.OpenDb()) // removal is a status: the record and its history stay
            Assert.Equal("REMOVED", await db.ExecuteScalarAsync<string>("SELECT Status FROM bim.ElementMapping WHERE Id = @id", new { id = c4Link.Id }));
        Assert.DoesNotContain((await admin.OkAsync(admin.GetAsync<PagedResult<MappingDto>>($"/api/projects/{project.Id}/bim/mappings?modelId={model.Id}"))).Items,
            m => m.Id == c4Link.Id);

        // 8. viewpoints: JSON camera only, deleted by their author
        var vp = await admin.OkAsync(admin.PostAsync<ViewpointDto>($"/api/bim/models/{model.Id}/viewpoints", new
        {
            versionId = v2.Id, name = "Góc nhìn cột tầng 1", camera = """{"position":[10,10,10],"target":[0,0,0]}""", state = """{"hidden":[]}""",
        }));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ViewpointDto>($"/api/bim/models/{model.Id}/viewpoints", new
        {
            versionId = v2.Id, name = "Sai", camera = "SELECT 1", state = (string?)null,
        })).Status);
        Assert.Single(await admin.OkAsync(admin.GetAsync<List<ViewpointDto>>($"/api/bim/models/{model.Id}/viewpoints")));
        await admin.OkAsync(admin.DeleteAsync<bool>($"/api/bim/models/{model.Id}/viewpoints/{vp.Id}"));
        Assert.Empty(await admin.OkAsync(admin.GetAsync<List<ViewpointDto>>($"/api/bim/models/{model.Id}/viewpoints")));

        // 9. the processed file is served for the browser viewer
        var file = await admin.Http.GetAsync($"/api/bim/models/{model.Id}/versions/{v1.Id}/file");
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.StartsWith("ISO-10303-21", await file.Content.ReadAsStringAsync());
        // export inventory (docs/27): the IFC is handed out through the Export Security Pipeline, unchanged, as a DOWNLOAD
        var ifc = Assert.Single(f.Exports.For("BIM", v1.Id));
        Assert.Equal(("IFC_MODEL", "IFC", "DOWNLOAD", "bim.ModelVersion"), (ifc.Request.DocumentType, ifc.Request.Format, ifc.Request.Purpose, ifc.Request.EntityName));
        Assert.True(ifc.Produced);
        Assert.True(ifc.Streamed); // an IFC is always streamed from storage (up to 2 GB), docs/26 §7
    }

    [Fact]
    public async Task An_ifc_file_without_elements_never_becomes_the_current_version_and_leaves_the_links_active()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var model = await ModelAsync(admin, project.Id);
        var v1 = await ProcessedAsync(admin, model.Id, "building-v1.ifc");
        var els = await ElementsByTagAsync(admin, model.Id);
        var wbs = await admin.OkAsync(admin.PostAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs", new { wbsCode = "K1", wbsName = "Kết cấu", weight = 1m }));
        var created = await MapAsync(admin, model.Id, new[] { "C1", "C2" }.Select(t => els[t].GlobalId), "WBS", wbs.Items.Single(i => i.WbsCode == "K1").Id);
        Assert.Equal(2, created.Created);

        // a valid IFC with only the project and one storey: parsed without error, but 0 elements → FAILED with the reason, v1 stays current
        var empty = """
            ISO-10303-21;
            HEADER;FILE_DESCRIPTION((''),'2;1');FILE_NAME('empty.ifc','2026-01-01T00:00:00',(''),(''),'','','');FILE_SCHEMA(('IFC4'));ENDSEC;
            DATA;
            #1=IFCSIUNIT(*,.LENGTHUNIT.,.MILLI.,.METRE.);
            #2=IFCUNITASSIGNMENT((#1));
            #10=IFCBUILDINGSTOREY('0aaaaaaaaaaaaaaaaaaaa1',$,'Storey 1',$,$,$,$,$,.ELEMENT.,0.);
            ENDSEC;
            END-ISO-10303-21;
            """;
        var queued = await admin.OkAsync(UploadAsync(admin, model.Id, System.Text.Encoding.ASCII.GetBytes(empty), "empty.ifc"));
        Assert.Equal(2, queued.VersionNo);
        Assert.Equal(1, await Worker().RunOnceAsync(CancellationToken.None));
        var detail = await admin.OkAsync(admin.GetAsync<BimModelDetail>($"/api/bim/models/{model.Id}"));
        var failed = detail.Versions.Single(v => v.Id == queued.Id);
        Assert.Equal((BimValues.Failed, false), (failed.Status, failed.IsCurrent));
        Assert.Contains("BIM_NO_ELEMENTS", failed.Error);
        Assert.True(detail.Versions.Single(v => v.Id == v1.Id).IsCurrent);
        var links = await admin.OkAsync(admin.GetAsync<PagedResult<MappingDto>>($"/api/projects/{project.Id}/bim/mappings?modelId={model.Id}"));
        Assert.All(links.Items, m => Assert.Equal((BimValues.Active, 1), (m.Status, m.LastSeenVersionNo)));
        Assert.Equal(2, (await ElementsByTagAsync(admin, model.Id)).Count(e => e.Key is "C1" or "C2"));
        await using (var db = f.OpenDb())
        {
            Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM bim.Element WHERE VersionId = @id", new { id = queued.Id }));
            Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ai.BusinessEvent WHERE IdempotencyKey = @k", new { k = $"Bim.VersionProcessed:{queued.Id}" }));
        }

        // the next real version becomes current as usual
        var v3 = await ProcessedAsync(admin, model.Id, "building-v2.ifc");
        Assert.Equal((3, true), (v3.VersionNo, v3.IsCurrent));
    }

    [Fact]
    public async Task Broken_ifc_files_fail_with_a_reason_and_a_large_model_is_written_in_batches()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var model = await ModelAsync(admin, project.Id);

        // a truncated file: accepted as an upload (it starts like IFC), then FAILED by the worker with the parser's reason; no partial rows remain
        var good = File.ReadAllBytes(Fixture("building-v1.ifc"));
        var broken = await admin.OkAsync(UploadAsync(admin, model.Id, good[..(good.Length / 2)], "cut.ifc"));
        await Worker().RunOnceAsync(CancellationToken.None);
        var failed = (await admin.OkAsync(admin.GetAsync<BimModelDetail>($"/api/bim/models/{model.Id}"))).Versions.Single(v => v.Id == broken.Id);
        Assert.Equal(BimValues.Failed, failed.Status);
        Assert.Contains("IFC", failed.Error);
        Assert.False(failed.IsCurrent);
        await using (var db = f.OpenDb())
            Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM bim.Element WHERE VersionId = @id", new { id = broken.Id }));
        // a file that is not IFC at all is refused at upload (content check), whatever its name
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync(admin, model.Id, "%PDF-1.7 not a model"u8.ToArray(), "fake.ifc")).Status);
        // retry re-queues a failed version only; it fails again with the same reason
        Assert.Equal(BimValues.Pending, (await admin.OkAsync(admin.PostAsync<ModelVersionDto>($"/api/bim/models/{model.Id}/versions/{broken.Id}/retry", null))).Status);
        await Worker().RunOnceAsync(CancellationToken.None);
        Assert.Equal(BimValues.Failed, (await admin.OkAsync(admin.GetAsync<BimModelDetail>($"/api/bim/models/{model.Id}"))).Versions.Single(v => v.Id == broken.Id).Status);
        Assert.Equal("BIM_NO_VERSION", (await admin.GetAsync<FourDDto>($"/api/projects/{project.Id}/bim/progress?modelId={model.Id}")).Error!.Code);

        // a 30 000-element model: streamed parse + bulk insert in batches, then paged reads
        var large = string.Join('\n', Conbase.Tests.Unit.IfcReaderTests.LargeModel(30_000));
        var big = await admin.OkAsync(UploadAsync(admin, model.Id, System.Text.Encoding.ASCII.GetBytes(large), "large.ifc"));
        await Worker().RunOnceAsync(CancellationToken.None);
        var detail = await admin.OkAsync(admin.GetAsync<BimModelDetail>($"/api/bim/models/{model.Id}"));
        var v = detail.Versions.Single(x => x.Id == big.Id);
        Assert.True(v.Status == BimValues.Ready, v.Error);
        Assert.Equal((30_000, 10, true), (v.ElementCount, v.StoreyCount, v.IsCurrent));
        var page = await admin.OkAsync(admin.GetAsync<PagedResult<ElementDto>>($"/api/bim/models/{model.Id}/elements?page=150&pageSize=100"));
        Assert.Equal((30_000L, 100), (page.Total, page.Items.Count));
        await using (var db = f.OpenDb())
            Assert.Equal(30_000, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM bim.Element WHERE VersionId = @id", new { id = big.Id }));
    }

    [Fact]
    public async Task Four_d_uses_only_verified_field_progress_and_five_d_reconciles_with_the_ledger_without_double_counting()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var eng = await AsAsync(admin, "engb", ("SITE_ENGINEER", "COMPANY", null));
        var model = await ModelAsync(admin, project.Id);
        await ProcessedAsync(admin, model.Id, "building-v1.ifc");
        var els = await ElementsByTagAsync(admin, model.Id);

        // schedule: K1 (columns) half-way through its window, K2 (walls of storey 1) half-way through a short window; K2 must follow K1
        var wbs = await admin.OkAsync(admin.PostAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs", new
        {
            wbsCode = "K1", wbsName = "Cột tầng 1", weight = 1m, plannedStart = D(Today.AddDays(-100)), plannedEnd = D(Today.AddDays(100)),
        }));
        wbs = await admin.OkAsync(admin.PostAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs", new
        {
            wbsCode = "K2", wbsName = "Tường tầng 1", weight = 1m, plannedStart = D(Today.AddDays(-10)), plannedEnd = D(Today.AddDays(10)),
        }));
        var k1 = wbs.Items.Single(i => i.WbsCode == "K1");
        var k2 = wbs.Items.Single(i => i.WbsCode == "K2");
        await MapAsync(admin, model.Id, new[] { "C1", "C2", "C3", "C4" }.Select(t => els[t].GlobalId), "WBS", k1.Id);
        await MapAsync(admin, model.Id, new[] { "W11", "W12", "W13", "W14" }.Select(t => els[t].GlobalId), "WBS", k2.Id);
        var dep = await admin.OkAsync(admin.PostAsync<WbsDependencyDto>($"/api/projects/{project.Id}/wbs-dependencies", new
        {
            predecessorId = k1.Id, successorId = k2.Id, dependencyType = "SS", lagDays = 0,
        }));
        Assert.Equal("WBS_DEPENDENCY_CYCLE", (await admin.PostAsync<WbsDependencyDto>($"/api/projects/{project.Id}/wbs-dependencies", new
        {
            predecessorId = k2.Id, successorId = k1.Id, dependencyType = "FS", lagDays = 0,
        })).Error!.Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<WbsDependencyDto>($"/api/projects/{project.Id}/wbs-dependencies", new
        {
            predecessorId = k1.Id, successorId = k2.Id, dependencyType = "FF", lagDays = 1,
        })).Status);

        // K1: 50 % verified. K2: 90 % entered and submitted but NOT verified – it must not count
        var e1 = await eng.OkAsync(eng.PostAsync<ProgressEntryDto>($"/api/projects/{project.Id}/progress", new { wbsItemId = k1.Id, progressPercent = 50m }));
        await eng.OkAsync(eng.PostAsync<ProgressEntryDto>($"/api/progress-entries/{e1.Id}/submit", null));
        await admin.OkAsync(admin.PostAsync<ProgressEntryDto>($"/api/progress-entries/{e1.Id}/verify", null));
        var e2 = await eng.OkAsync(eng.PostAsync<ProgressEntryDto>($"/api/projects/{project.Id}/progress", new { wbsItemId = k2.Id, progressPercent = 90m }));
        await eng.OkAsync(eng.PostAsync<ProgressEntryDto>($"/api/progress-entries/{e2.Id}/submit", null));

        var fourD = await admin.OkAsync(admin.GetAsync<FourDDto>($"/api/projects/{project.Id}/bim/progress?modelId={model.Id}"));
        var r1 = fourD.Wbs.Single(w => w.Id == k1.Id);
        var r2 = fourD.Wbs.Single(w => w.Id == k2.Id);
        Assert.Equal((50m, 1, BimValues.InProgress), (r1.ActualPct, r1.VerifiedEntries, r1.Status));
        Assert.Equal((0m, 0, BimValues.Delayed), (r2.ActualPct, r2.VerifiedEntries, r2.Status));
        Assert.Equal(4, fourD.Elements[BimValues.InProgress].Count);
        Assert.Equal(4, fourD.Elements[BimValues.Delayed].Count);
        Assert.Contains(els["C1"].GlobalId, fourD.Elements[BimValues.InProgress]);
        Assert.Equal(6, fourD.UnmappedElements); // 2 slabs + 4 walls of storey 2 have no schedule link – they are not guessed from geometry
        Assert.Null(fourD.ScheduleMessage);
        // the timeline slider: before K2 starts nothing on the walls is due yet
        var early = await admin.OkAsync(admin.GetAsync<FourDDto>($"/api/projects/{project.Id}/bim/progress?modelId={model.Id}&date={D(Today.AddDays(-20))}"));
        Assert.Equal(BimValues.NotStarted, early.Wbs.Single(w => w.Id == k2.Id).Status);
        Assert.Equal(0m, early.Wbs.Single(w => w.Id == k1.Id).ActualPct); // verified on today – not yet on that date
        var element = await admin.OkAsync(admin.GetAsync<ElementDetailDto>($"/api/bim/models/{model.Id}/elements/{els["W11"].GlobalId}"));
        Assert.Equal(BimValues.Delayed, element.FourDStatus);

        // 5D: an approved BOQ (A.1 200 m on the slabs), an approved budget on a cost code (linked to the columns), a PO on that cost code and one
        // without any link. Every ERP amount appears once: allocated to elements or unallocated, and the totals equal the ledger.
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var a1 = boq.Items.Single(i => i.ItemNo == "A.1");
        await MapAsync(admin, model.Id, new[] { els["S1"].GlobalId, els["S2"].GlobalId }, "BOQ_ITEM", a1.Id);
        var cc = await admin.OkAsync(admin.PostAsync<CostCodeDto>("/api/boqs/cost-codes", new { costCode = TestData.Unique("CP"), costName = "Bê tông cột", costElement = "MATERIAL" }));
        var budget = await admin.OkAsync(admin.PostAsync<BudgetDetail>($"/api/projects/{project.Id}/budgets", null));
        budget = await admin.OkAsync(admin.PutAsync<BudgetDetail>($"/api/budgets/{budget.Id}", new
        {
            lines = new object[] { new { costCodeId = cc.Id, description = "Bê tông cột", amount = 80_000_000m } }, rowVersion = budget.RowVersion,
        }));
        budget = await admin.OkAsync(admin.PostAsync<BudgetDetail>($"/api/budgets/{budget.Id}/submit", null));
        await Commercial.ApproveAsync(director, budget.WorkflowInstanceId!.Value);
        await MapAsync(admin, model.Id, new[] { "C1", "C2", "C3", "C4" }.Select(t => els[t].GlobalId), "COST_CODE", cc.Id);
        var cement = await Commercial.ActiveMaterialAsync(admin, "Xi măng PCB40 " + TestData.Unique("X"));
        var (supplier, _) = await Commercial.SupplierAsync(f, admin, "NCC bê tông " + TestData.Unique("S"));
        var po = await admin.OkAsync(admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = project.Id, supplierPartnerId = supplier.PartnerId, currencyCode = "VND",
            lines = new[] { new { materialId = cement.Id, quantity = 1_000m, unitPrice = 60_000m, vatRate = 10m, costCodeId = (long?)cc.Id } },
        }));
        po = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/submit", null));
        await Commercial.ApproveAsync(director, po.WorkflowInstanceId!.Value);
        await Ops.ApprovedPoAsync(admin, director, project.Id, supplier.PartnerId, cement.Id, 100m, 60_000m); // no cost code, no WBS → unallocated

        foreach (var groupBy in new[] { "STOREY", "IFC_TYPE", "WBS", "ELEMENT" })
        {
            var five = await admin.OkAsync(admin.GetAsync<FiveDDto>($"/api/projects/{project.Id}/bim/cost?modelId={model.Id}&groupBy={groupBy}"));
            Assert.Equal(five.ProjectTotal.BoqValue, five.Allocated.BoqValue + five.Unallocated.BoqValue);
            Assert.Equal(five.ProjectTotal.Budget, five.Allocated.Budget + five.Unallocated.Budget);
            Assert.Equal(five.ProjectTotal.Committed, five.Allocated.Committed + five.Unallocated.Committed);
            Assert.Equal(five.Allocated.Committed, five.Rows.Sum(r => r.Committed ?? 0)); // the groups add up to the allocated part, nothing twice
            Assert.Equal(five.Allocated.BoqValue, five.Rows.Sum(r => r.BoqValue ?? 0));
        }
        var byStorey = await admin.OkAsync(admin.GetAsync<FiveDDto>($"/api/projects/{project.Id}/bim/cost?modelId={model.Id}&groupBy=STOREY"));
        await using (var db = f.OpenDb())
        {
            var committed = await db.ExecuteScalarAsync<decimal>(
                "SELECT SUM(Amount) FROM fin.ProjectLedger WHERE ProjectId = @id AND Category = N'COST' AND Stage = N'COMMITTED'", new { id = project.Id });
            Assert.Equal(committed, byStorey.ProjectTotal.Committed);
        }
        Assert.Equal(60_000_000m, byStorey.Allocated.Committed);           // the PO on the linked cost code, spread over the columns
        Assert.Equal(6_000_000m, byStorey.Unallocated.Committed);          // the PO without a link stays unallocated – not spread, not dropped
        Assert.Equal(80_000_000m, byStorey.Allocated.Budget);
        Assert.Equal(200_000_000m, byStorey.Allocated.BoqValue);           // A.1 on the two slabs
        Assert.Equal(24_000_000m, byStorey.Unallocated.BoqValue);          // A.2 has no element
        var storey1 = byStorey.Rows.Single(r => r.Label == "Tầng 1");
        Assert.Equal((100_000_000m, 80_000_000m, 60_000_000m), (storey1.BoqValue!.Value, storey1.Budget!.Value, storey1.Committed!.Value));
        var colCost = (await admin.OkAsync(admin.GetAsync<ElementDetailDto>($"/api/bim/models/{model.Id}/elements/{els["C1"].GlobalId}"))).Cost!;
        Assert.Equal((20_000_000m, 15_000_000m), (colCost.Budget!.Value, colCost.Committed!.Value)); // equal volumes → a quarter each

        // quantities: model volume of the slabs (2 × 20 m³) vs BOQ 100 m³ → flagged for the QS, nothing certified
        var qc = await admin.OkAsync(admin.GetAsync<QuantityCheckDto>($"/api/bim/models/{model.Id}/quantity-check"));
        var line = Assert.Single(qc.Lines);
        Assert.Equal(("A.1", 100m, 40m, "MODEL_LESS"), (line.ItemNo, line.BoqQuantity, line.ModelQuantity!.Value, line.Flag));

        // a site engineer sees the model and 4D; reading the BOQ (template 18/12/2026) they see the quantity check and BOQ values in 5D,
        // but never budget, committed or actual cost
        await eng.OkAsync(eng.GetAsync<FourDDto>($"/api/projects/{project.Id}/bim/progress?modelId={model.Id}"));
        var engFiveD = await eng.OkAsync(eng.GetAsync<FiveDDto>($"/api/projects/{project.Id}/bim/cost?modelId={model.Id}"));
        Assert.All(engFiveD.Rows.Append(engFiveD.ProjectTotal), r => Assert.True(r.Budget is null && r.Committed is null && r.Actual is null, r.Key));
        await eng.OkAsync(eng.GetAsync<QuantityCheckDto>($"/api/bim/models/{model.Id}/quantity-check"));
        await admin.OkAsync(admin.DeleteAsync<bool>($"/api/wbs-dependencies/{dep.Id}"));
    }

    [Fact]
    public async Task Permissions_project_scope_and_tenant_isolation_hold_through_the_api()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var model = await ModelAsync(admin, project.Id);
        await ProcessedAsync(admin, model.Id, "building-v1.ifc");
        var els = await ElementsByTagAsync(admin, model.Id);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var link = (await MapAsync(admin, model.Id, [els["S1"].GlobalId], "BOQ_ITEM", boq.Items.Single(i => i.ItemNo == "A.1").Id)).Mappings.Single();
        var wbs = (await admin.OkAsync(admin.PostAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs", new { wbsCode = "P1", wbsName = "Phần 1", weight = 1m }))).Items.Single();

        // every record type the picker offers can be listed (each query runs against the real schema and maps to the DTO)
        foreach (var type in new[] { "WBS", "BOQ_ITEM", "COST_CODE", "MATERIAL", "PO", "CONTRACT", "DOCUMENT", "ISSUE", "QUALITY", "ACCEPTANCE", "VARIATION" })
        {
            var opts = await admin.OkAsync(admin.GetAsync<PagedResult<TargetOptionDto>>($"/api/bim/models/{model.Id}/mapping-targets?type={type}"));
            if (type == "WBS") Assert.Contains(opts.Items, o => o.Id == wbs.Id && o.Code == "P1" && o.Extra == null);
        }
        Assert.Contains((await admin.OkAsync(admin.GetAsync<PagedResult<TargetOptionDto>>($"/api/bim/models/{model.Id}/mapping-targets?type=WBS&search=P1"))).Items, o => o.Id == wbs.Id);

        // a user who views the model but not the BOQ: the link exists, the BOQ line itself is hidden (no est.boq.view)
        var roleId = (await admin.OkAsync(admin.PostAsync<Conbase.Application.Admin.RoleDetail>("/api/admin/roles", new
        {
            roleCode = TestData.Unique("BIMV"), roleName = "Chỉ xem mô hình", description = (string?)null,
            permissions = new[] { Conbase.Domain.Permissions.Bim.View, Conbase.Domain.Permissions.Project.View },
        }))).Id;
        var modelOnlyUser = await TestData.CreateUserAsync(f, admin, "bimv", []);
        await admin.OkAsync(admin.PostAsync<Conbase.Application.Admin.RoleAssignmentDto>($"/api/admin/users/{modelOnlyUser.Id}/roles", new
        {
            roleId, scopeType = "COMPANY", companyId = await TestData.CompanyIdAsync(admin),
        }));
        var modelOnly = await f.LoginAsync(modelOnlyUser.UserName, TestData.Password);
        var masked = Assert.Single((await modelOnly.OkAsync(modelOnly.GetAsync<ElementDetailDto>($"/api/bim/models/{model.Id}/elements/{els["S1"].GlobalId}"))).Mappings);
        Assert.True(masked.Hidden);
        Assert.Null(masked.TargetCode);
        Assert.Null(masked.TargetName);

        // site engineer (template 18/12/2026: reads the BOQ): sees the linked BOQ line but no cost; cannot upload or map
        var eng = await AsAsync(admin, "engm", ("SITE_ENGINEER", "COMPANY", null));
        var seen = await eng.OkAsync(eng.GetAsync<ElementDetailDto>($"/api/bim/models/{model.Id}/elements/{els["S1"].GlobalId}"));
        var shown = Assert.Single(seen.Mappings);
        Assert.False(shown.Hidden);
        Assert.NotNull(shown.TargetCode);
        Assert.True(seen.Cost is null || seen.Cost is { Budget: null, Committed: null, Actual: null }); // BOQ value only
        Assert.Equal(HttpStatusCode.Forbidden, (await UploadFixtureAsync(eng, model.Id, "building-v2.ifc")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<MappingCreateResult>("/api/bim/elements/mappings", new
        {
            modelId = model.Id, globalIds = new[] { els["W11"].GlobalId }, targetType = "WBS", targetId = wbs.Id,
        })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<bool>($"/api/bim/mappings/{link.Id}/remove", new { reason = "x" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<BimModelDto>($"/api/projects/{project.Id}/bim/models", new
        {
            modelCode = "X", modelName = "x", discipline = "MEP",
        })).Status);

        // QS: maps elements, but cannot link to a record type it may not view (purchase orders)
        var qs = await AsAsync(admin, "qsm", ("QS", "COMPANY", null));
        await MapAsync(qs, model.Id, [els["W11"].GlobalId], "WBS", wbs.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await qs.GetAsync<PagedResult<TargetOptionDto>>($"/api/bim/models/{model.Id}/mapping-targets?type=PO")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await qs.PostAsync<bool>($"/api/bim/models/{model.Id}/versions/1/retry", null)).Status);

        // a project manager of another project does not see this model at all
        var otherPmUser = await TestData.CreateUserAsync(f, admin, "pmo", [("PROJECT_MANAGER", "ASSIGNED_PROJECTS", null)]);
        await Fin.ActiveProjectAsync(f, admin, director, otherPmUser.Id);
        var otherPm = await f.LoginAsync(otherPmUser.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.NotFound, (await otherPm.GetAsync<BimModelDetail>($"/api/bim/models/{model.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await otherPm.GetAsync<PagedResult<ElementDto>>($"/api/bim/models/{model.Id}/elements")).Status);
        Assert.DoesNotContain((await otherPm.OkAsync(otherPm.GetAsync<PagedResult<BimModelDto>>("/api/bim/models?pageSize=200"))).Items, m => m.Id == model.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await otherPm.PostAsync<MappingCreateResult>("/api/bim/elements/mappings", new
        {
            modelId = model.Id, globalIds = new[] { els["W12"].GlobalId }, targetType = "WBS", targetId = wbs.Id,
        })).Status);

        // tenant isolation: the model moved to another tenant is not found, whoever asks; its links are not listed
        await using var db = f.OpenDb();
        var tenantId = await db.ExecuteScalarAsync<long>("INSERT core.Tenant(TenantCode, TenantName) OUTPUT INSERTED.Id VALUES (@c, N'Doanh nghiệp B')", new { c = TestData.Unique("TB") });
        await db.ExecuteAsync("UPDATE bim.Model SET TenantId = @tenantId WHERE Id = @id", new { tenantId, id = model.Id });
        await db.ExecuteAsync("UPDATE bim.ElementMapping SET TenantId = @tenantId WHERE ModelId = @id", new { tenantId, id = model.Id });
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<BimModelDetail>($"/api/bim/models/{model.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<ElementDetailDto>($"/api/bim/elements/{els["S1"].GlobalId}?modelId={model.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<List<MappingChangeDto>>($"/api/bim/mappings/{link.Id}/history")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync<bool>($"/api/bim/mappings/{link.Id}/remove", new { reason = "x" })).Status);
        Assert.Empty((await admin.OkAsync(admin.GetAsync<PagedResult<MappingDto>>($"/api/projects/{project.Id}/bim/mappings"))).Items);
    }

    [Fact]
    public async Task S5_template_installs_one_observe_only_digital_twin_agent_with_read_only_tools()
    {
        var admin = await f.LoginAsync();
        var r = await admin.OkAsync(admin.PostAsync<IntelligenceInstallResult>("/api/ai/os/templates/s5-digital-twin", null));
        Assert.Equal([DigitalTwinPilotService.TwinAgent], r.Agents);
        Assert.Equal([BusinessEventTypes.BimVersionProcessed], r.Subscriptions);
        Assert.Equal("PILOT_INSTALLED", (await admin.PostAsync<IntelligenceInstallResult>("/api/ai/os/templates/s5-digital-twin", null)).Error!.Code);
        var agents = await admin.OkAsync(admin.GetAsync<PagedResult<AgentListItem>>("/api/ai/os/agents?pageSize=200"));
        var agent = Assert.Single(agents.Items, x => x.AgentCode == DigitalTwinPilotService.TwinAgent);
        Assert.Equal((AgentStatus.Draft, ExecutionLevels.Observe), (agent.Status, agent.ExecutionLevel));
        var tools = await admin.OkAsync(admin.GetAsync<List<ToolDto>>("/api/ai/os/tools"));
        foreach (var code in new[] { "bim.model_health", "bim.progress_4d", "bim.cost_5d", "bim.quantity_check" })
            Assert.Equal((RiskLevels.Read, ToolCategories.Query), (Assert.Single(tools, t => t.ToolCode == code).RiskLevel, tools.Single(t => t.ToolCode == code).ActionCategory));
        // no BIM tool writes: links, progress, quantities, quality and acceptance stay with people
        Assert.All(tools.Where(t => t.ToolCode.StartsWith("bim.")), t => Assert.Equal(RiskLevels.Read, t.RiskLevel));
        // the agent role reads models, schedule and cost – it cannot map
        await using var db = f.OpenDb();
        var perms = (await db.QueryAsync<string>("""
            SELECT p.PermissionCode FROM core.RolePermission rp JOIN core.Role r ON r.Id = rp.RoleId JOIN core.Permission p ON p.Id = rp.PermissionId
            WHERE r.RoleCode = N'AI_AGENT_BIM'
            """)).ToHashSet();
        Assert.Contains("bim.model.view", perms);
        Assert.DoesNotContain("bim.mapping.manage", perms);
        Assert.DoesNotContain("bim.model.manage", perms);
    }
}
