using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using ClosedXML.Excel;
using Conbase.Application.Estimates;
using Conbase.Application.Projects;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;
using Xunit.Abstractions;

namespace Conbase.Tests.Integration;

/// <summary>
/// Construction estimation – phase 3 (docs/19 §5.3–§5.5, V076): legal documents and their validity, resources, norm books (4 sources, inheritance,
/// read-only official books also enforced by the database), price books (5 kinds), Excel import with preview, lookup, compare, 20 000 norms.
/// </summary>
[Collection("api")]
public class EstimateLibraryTests(ConbaseFactory f, ITestOutputHelper output)
{
    private const string Url = "/api/est-library";

    private async Task<(ApiClient Admin, ApiClient Director, ApiClient Qs, ProjectDetail Project)> SetupAsync()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var qsUser = await TestData.CreateUserAsync(f, admin, "qs", [("QS", "PROJECT", project.Id)]);
        return (admin, director, await f.LoginAsync(qsUser.UserName, TestData.Password), project);
    }

    private static MultipartFormDataContent Form(byte[] bytes, string name, bool createMissing = true)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", name);
        form.Add(new StringContent(createMissing ? "true" : "false"), "createMissingResources");
        return form;
    }

    private static byte[] Xlsx(IEnumerable<object?[]> rows)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("DM");
        var r = 1;
        foreach (var row in rows)
        {
            for (var c = 0; c < row.Length; c++)
                if (row[c] is { } v) ws.Cell(r, c + 1).Value = v is decimal d ? d : v.ToString();
            r++;
        }
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static readonly object?[] NormHeader = ["Chương", "Mã hiệu", "Tên công tác", "Đơn vị", "Loại", "Mã tài nguyên", "Tên tài nguyên", "Đơn vị tài nguyên", "Hao phí"];

    /// <summary>A small norm file: per norm one material, one labour and one machine line (codes of resources given, unique to the test).</summary>
    private static byte[] NormFile(string prefix, string res, int count, decimal factor = 1m)
    {
        var rows = new List<object?[]> { NormHeader };
        for (var i = 1; i <= count; i++)
        {
            var code = $"{prefix}.{i:00000}";
            rows.Add(["AF.1", code, $"Bê tông móng mác {100 + i % 300} đá 1x2 số {i}", "m3", null, null, null, null, null]);
            rows.Add([null, null, null, null, "VL", $"{res}V{i % 50}", $"Xi măng {res} loại {i % 50}", "kg", 200m + i % 7]);
            rows.Add([null, null, null, null, "NC", $"{res}N{i % 5}", $"Nhân công {res} bậc {i % 5}", "công", 1.5m * factor]);
            rows.Add([null, null, null, null, "M", $"{res}M{i % 10}", $"Máy trộn {res} {i % 10}", "ca", 0.095m]);
        }
        return Xlsx(rows);
    }

    private async Task<LegalDocDto> LegalAsync(ApiClient api, string effectiveFrom, string? docNo = null) =>
        await api.OkAsync(api.PostAsync<LegalDocDto>($"{Url}/legal-docs", new
        {
            docNo = docNo ?? TestData.Unique("TT") + "/2026/TT-BXD", title = "Thông tư ban hành định mức xây dựng", docKind = "CIRCULAR", issuer = "Bộ Xây dựng",
            issuedDate = effectiveFrom, effectiveFrom,
        }));

    [Fact]
    public async Task Legal_documents_validity_verification_and_publishing_rules()
    {
        var (admin, director, qs, _) = await SetupAsync();
        var a = await LegalAsync(qs, "2020-01-01");
        Assert.Equal((LegalValidity.Effective, false, false), (a.Validity, a.IsVerified, a.Usable));
        // verification is a separate permission: not the QS
        Assert.Equal(HttpStatusCode.Forbidden, (await qs.PostAsync<LegalDocDto>($"{Url}/legal-docs/{a.Id}/verify", new { note = "x", rowVersion = a.RowVersion })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.PostAsync<LegalDocDto>($"{Url}/legal-docs", new { docNo = a.DocNo, title = "x", docKind = "CIRCULAR" })).Status);

        // an official book cannot be published on an unverified document
        var res = await qs.OkAsync(qs.PostAsync<ResourceDto>($"{Url}/resources",
            new { resourceCode = TestData.Unique("R"), resourceName = "Xi măng PCB40", resourceType = "MATERIAL", uomText = "kg" }));
        var gov = await qs.OkAsync(qs.PostAsync<NormSetDto>($"{Url}/norm-sets", new
        {
            setCode = TestData.Unique("DM"), setName = "Định mức dự toán xây dựng", sourceType = "GOVERNMENT", legalDocumentId = a.Id, effectiveFrom = "2021-01-01",
        }));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await qs.PostAsync<NormSetDto>($"{Url}/norm-sets/{gov.Id}/publish", new { rowVersion = gov.RowVersion })).Status);
        var norm = await qs.OkAsync(qs.PostAsync<NormDto>($"{Url}/norm-sets/{gov.Id}/norms", new
        {
            normCode = "AF.11111", workName = "Bê tông lót móng", uomText = "m3",
            components = new[] { new { resourceId = res.Id, componentType = "MATERIAL", consumption = 200.85m } },
        }));
        gov = await qs.OkAsync(qs.GetAsync<NormSetDto>($"{Url}/norm-sets/{gov.Id}"));
        var r = await qs.PostAsync<NormSetDto>($"{Url}/norm-sets/{gov.Id}/publish", new { rowVersion = gov.RowVersion });
        Assert.Equal("LEGAL_NOT_VERIFIED", r.Error!.Code);
        a = await director.OkAsync(director.PostAsync<LegalDocDto>($"{Url}/legal-docs/{a.Id}/verify", new { note = "Đối chiếu bản gốc", rowVersion = a.RowVersion }));
        Assert.True(a is { IsVerified: true, Usable: true });
        gov = await qs.OkAsync(qs.PostAsync<NormSetDto>($"{Url}/norm-sets/{gov.Id}/publish", new { rowVersion = gov.RowVersion }));
        Assert.Equal(("PUBLISHED", false, LegalValidity.Effective), (gov.Status, gov.Editable, gov.LegalValidity));

        // published official book: read-only through the API …
        Assert.Equal("NORM_SET_READ_ONLY", (await qs.PutAsync<NormDto>($"{Url}/norms/{norm.Id}", new
        {
            normCode = "AF.11111", workName = "sửa", uomText = "m3", components = Array.Empty<object>(),
        })).Error!.Code);
        Assert.Equal("NORM_SET_READ_ONLY", (await admin.DeleteAsync<bool>($"{Url}/norms/{norm.Id}")).Error!.Code);
        Assert.Equal("NORM_SET_READ_ONLY", (await admin.PostAsync<NormDto>($"{Url}/norm-sets/{gov.Id}/norms",
            new { normCode = "AF.2", workName = "x", uomText = "m3" })).Error!.Code);
        // … and in the database (trigger), even for a direct UPDATE
        await using (var db = new SqlConnection(f.ConnectionString))
        {
            var ex = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync("UPDATE est.NormComponent SET Consumption = 1 WHERE NormId = @Id", new { norm.Id }));
            Assert.Equal(50076, ex.Number);
            ex = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync("UPDATE est.Norm SET WorkName = N'x' WHERE Id = @Id", new { norm.Id }));
            Assert.Equal(50076, ex.Number);
        }
        Assert.Equal("Bê tông lót móng", (await qs.OkAsync(qs.GetAsync<NormDto>($"{Url}/norms/{norm.Id}"))).WorkName);

        // a document replaced later: editing its links clears the verification; a book applying after the replacement needs a reason
        var b = await LegalAsync(qs, "2023-01-01");
        a = await qs.OkAsync(qs.PutAsync<LegalDocDto>($"{Url}/legal-docs/{a.Id}", new
        {
            docNo = a.DocNo, title = a.Title, docKind = a.DocKind, issuer = a.Issuer, issuedDate = a.IssuedDate, effectiveFrom = a.EffectiveFrom,
            replacedById = b.Id, rowVersion = a.RowVersion,
        }));
        Assert.Equal((LegalValidity.Replaced, false, b.DocNo), (a.Validity, a.IsVerified, a.ReplacedByNo));
        Assert.Equal(LegalValidity.Effective, (await qs.OkAsync(qs.GetAsync<LegalDocDto>($"{Url}/legal-docs/{a.Id}?asOf=2022-06-30"))).Validity);
        a = await director.OkAsync(director.PostAsync<LegalDocDto>($"{Url}/legal-docs/{a.Id}/verify", new { rowVersion = a.RowVersion }));
        var late = await qs.OkAsync(qs.PostAsync<NormSetDto>($"{Url}/norm-sets", new
        {
            setCode = TestData.Unique("DM"), setName = "Định mức áp dụng 2024", sourceType = "GOVERNMENT", legalDocumentId = a.Id, effectiveFrom = "2024-01-01",
            copyFromSetId = gov.Id,
        }));
        Assert.Equal((1, LegalValidity.Replaced), (late.Norms, late.LegalValidity));
        r = await qs.PostAsync<NormSetDto>($"{Url}/norm-sets/{late.Id}/publish", new { rowVersion = late.RowVersion });
        Assert.Equal("LEGAL_NOT_EFFECTIVE", r.Error!.Code);
        Assert.Contains("đã bị thay thế", r.Error.Message);
        late = await qs.OkAsync(qs.PostAsync<NormSetDto>($"{Url}/norm-sets/{late.Id}/publish",
            new { rowVersion = late.RowVersion, legalOverrideReason = "Hợp đồng ký trước ngày văn bản thay thế có hiệu lực" }));
        Assert.Equal("Hợp đồng ký trước ngày văn bản thay thế có hiệu lực", late.LegalOverrideReason);

        // documents in use cannot be deleted; listing filters by text
        Assert.Equal("LEGAL_IN_USE", (await qs.DeleteAsync<bool>($"{Url}/legal-docs/{a.Id}")).Error!.Code);
        Assert.Equal("LEGAL_IN_USE", (await qs.DeleteAsync<bool>($"{Url}/legal-docs/{b.Id}")).Error!.Code);   // replaces A
        var list = await qs.OkAsync(qs.GetAsync<List<LegalDocDto>>($"{Url}/legal-docs?search={Uri.EscapeDataString(a.DocNo[..8])}"));
        Assert.Contains(list, x => x.Id == a.Id && x.UsedBy == 2);
        var spare = await LegalAsync(qs, "2025-01-01");
        await qs.OkAsync(qs.DeleteAsync<bool>($"{Url}/legal-docs/{spare.Id}"));
        Assert.Equal(HttpStatusCode.NotFound, (await qs.GetAsync<LegalDocDto>($"{Url}/legal-docs/{spare.Id}")).Status);
        // retired: read-only too
        late = await qs.OkAsync(qs.PostAsync<NormSetDto>($"{Url}/norm-sets/{late.Id}/retire", new { rowVersion = late.RowVersion }));
        Assert.Equal("RETIRED", late.Status);
        Assert.Equal("INVALID_STATUS", (await qs.DeleteAsync<bool>($"{Url}/norm-sets/{late.Id}")).Error!.Code);
    }

    [Fact]
    public async Task Enterprise_book_inherits_a_state_book_and_is_compared_norm_by_norm()
    {
        var (admin, director, qs, project) = await SetupAsync();
        var legal = await LegalAsync(qs, "2020-01-01");
        legal = await director.OkAsync(director.PostAsync<LegalDocDto>($"{Url}/legal-docs/{legal.Id}/verify", new { rowVersion = legal.RowVersion }));
        var res = TestData.Unique("I");
        var gov = await qs.OkAsync(qs.PostAsync<NormSetDto>($"{Url}/norm-sets", new
        {
            setCode = TestData.Unique("DM"), setName = "Định mức Nhà nước", sourceType = "GOVERNMENT", legalDocumentId = legal.Id, effectiveFrom = "2021-01-01",
        }));
        var prefix = TestData.Unique("AX");
        var imported = await qs.OkAsync(qs.SendFormAsync<ImportResult>($"{Url}/norm-sets/{gov.Id}/import", Form(NormFile(prefix, res, 5), "dm.xlsx")));
        Assert.Equal((5, 15, 5, 0), (imported.Norms, imported.Components, imported.NewNorms, imported.ReplacedNorms));
        Assert.Equal(15, imported.CreatedResources);
        gov = await qs.OkAsync(qs.GetAsync<NormSetDto>($"{Url}/norm-sets/{gov.Id}"));
        gov = await qs.OkAsync(qs.PostAsync<NormSetDto>($"{Url}/norm-sets/{gov.Id}/publish", new { rowVersion = gov.RowVersion }));

        // enterprise book from the state book: the copy is editable, the original is not touched
        var ent = await qs.OkAsync(qs.PostAsync<NormSetDto>($"{Url}/norm-sets", new
        {
            setCode = TestData.Unique("DN"), setName = "Định mức doanh nghiệp", sourceType = "ENTERPRISE", copyFromSetId = gov.Id,
        }));
        Assert.Equal((5, 15, gov.Id, true), (ent.Norms, ent.Components, ent.ParentSetId, ent.Editable));
        var entNorms = await qs.OkAsync(qs.GetAsync<PagedResult<NormListItem>>($"{Url}/norm-sets/{ent.Id}/norms?pageSize=50"));
        Assert.All(entNorms.Items, n => Assert.True(n.SourceNormId is not null && !n.Changed));
        var first = await qs.OkAsync(qs.GetAsync<NormDto>($"{Url}/norms/{entNorms.Items[0].Id}"));
        Assert.Equal(gov.SetCode, first.SourceSetCode);
        var labor = first.Components.Single(c => c.ComponentType == "LABOR");
        var upd = await qs.OkAsync(qs.PutAsync<NormDto>($"{Url}/norms/{first.Id}", new
        {
            normCode = first.NormCode, workName = first.WorkName, uomText = first.UomText, chapter = first.Chapter,
            components = first.Components.Select(c => new { resourceId = c.ResourceId, componentType = c.ComponentType, consumption = c.ComponentType == "LABOR" ? 1.2m : c.Consumption }),
        }));
        Assert.Equal((1.2m, 1.5m), (upd.Components.Single(c => c.ComponentType == "LABOR").Consumption, upd.Components.Single(c => c.ComponentType == "LABOR").SourceConsumption));
        entNorms = await qs.OkAsync(qs.GetAsync<PagedResult<NormListItem>>($"{Url}/norm-sets/{ent.Id}/norms?pageSize=50"));
        Assert.Single(entNorms.Items, n => n.Changed);
        var cmp = await qs.OkAsync(qs.GetAsync<NormCompareResult>($"{Url}/norms/compare?code={first.NormCode}"));
        Assert.Equal(["GOVERNMENT", "ENTERPRISE"], cmp.Sides.Select(s => s.SourceType).ToArray());
        Assert.Equal(1.5m, cmp.Sides[0].Components.Single(c => c.ComponentType == "LABOR").Consumption);
        Assert.Equal(1.5m, labor.Consumption);

        // the state book can be deleted neither while published nor while inherited; the draft enterprise book can
        Assert.Equal("INVALID_STATUS", (await qs.DeleteAsync<bool>($"{Url}/norm-sets/{gov.Id}")).Error!.Code);
        // an enterprise book cannot become an official one through copying
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.PostAsync<NormSetDto>($"{Url}/norm-sets", new
        {
            setCode = TestData.Unique("DM"), setName = "x", sourceType = "LOCAL", copyFromSetId = ent.Id,
        })).Status);
        // enterprise published books stay editable (audited); the source norm cannot be deleted while copied
        ent = await qs.OkAsync(qs.PostAsync<NormSetDto>($"{Url}/norm-sets/{ent.Id}/publish", new { rowVersion = ent.RowVersion }));
        Assert.True(ent.Editable);
        await qs.OkAsync(qs.PutAsync<NormDto>($"{Url}/norms/{first.Id}", new
        {
            normCode = first.NormCode, workName = first.WorkName + " (DN)", uomText = first.UomText, components = Array.Empty<object>(),
        }));

        // a project book is visible only within the project scope
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        var outsider = await f.LoginAsync((await TestData.CreateUserAsync(f, admin, "qs", [("QS", "PROJECT", other.Id)])).UserName, TestData.Password);
        var prj = await qs.OkAsync(qs.PostAsync<NormSetDto>($"{Url}/norm-sets", new
        {
            setCode = TestData.Unique("DA"), setName = "Định mức riêng dự án", sourceType = "PROJECT", projectId = project.Id, copyFromSetId = ent.Id,
        }));
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync<NormSetDto>($"{Url}/norm-sets/{prj.Id}")).Status);
        Assert.DoesNotContain((await outsider.OkAsync(outsider.GetAsync<PagedResult<NormSetDto>>($"{Url}/norm-sets?pageSize=200&sourceType=PROJECT"))).Items, s => s.Id == prj.Id);
        Assert.Contains((await qs.OkAsync(qs.GetAsync<PagedResult<NormSetDto>>($"{Url}/norm-sets?pageSize=200&sourceType=PROJECT"))).Items, s => s.Id == prj.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PostAsync<NormSetDto>($"{Url}/norm-sets", new
        {
            setCode = TestData.Unique("DA"), setName = "x", sourceType = "PROJECT", projectId = project.Id,
        })).Status);
        var hits = await outsider.OkAsync(outsider.GetAsync<List<NormHit>>($"{Url}/norms/search?q={first.NormCode}&includeDraft=true"));
        Assert.DoesNotContain(hits, h => h.NormSetId == prj.Id);
        Assert.Contains(hits, h => h.NormSetId == gov.Id);

        // deleting the draft project book; the enterprise one is now inherited and cannot be deleted
        await qs.OkAsync(qs.DeleteAsync<bool>($"{Url}/norm-sets/{prj.Id}"));
        Assert.Equal(HttpStatusCode.NotFound, (await qs.GetAsync<NormSetDto>($"{Url}/norm-sets/{prj.Id}")).Status);
    }

    [Fact]
    public async Task Import_preview_reports_errors_and_nothing_is_written_until_the_file_is_clean()
    {
        var (_, _, qs, _) = await SetupAsync();
        var set = await qs.OkAsync(qs.PostAsync<NormSetDto>($"{Url}/norm-sets", new { setCode = TestData.Unique("DN"), setName = "DN", sourceType = "ENTERPRISE" }));
        var res = TestData.Unique("E");
        var bad = Xlsx([
            NormHeader,
            ["AF", "AF.1", "Bê tông", "m3", "VL", $"{res}1", "Xi măng", "kg", 100m],
            [null, null, null, null, "XX", null, "Cát", "m3", 0.5m],
            [null, "AF.2", null, "m3", null, null, null, null, null],
        ]);
        var preview = await qs.OkAsync(qs.SendFormAsync<ImportPreview>($"{Url}/norm-sets/{set.Id}/import/preview", Form(bad, "loi.xlsx")));
        Assert.Equal(1, preview.Norms);
        Assert.Equal(2, preview.Errors.Count);
        Assert.Equal([3, 4], preview.Errors.Select(e => e.Row).ToArray());
        Assert.Single(preview.NewResources);
        var r = await qs.SendFormAsync<ImportResult>($"{Url}/norm-sets/{set.Id}/import", Form(bad, "loi.xlsx"));
        Assert.Equal("IMPORT_INVALID", r.Error!.Code);
        Assert.Equal(0, (await qs.OkAsync(qs.GetAsync<NormSetDto>($"{Url}/norm-sets/{set.Id}"))).Norms);
        // a missing resource is refused when creation is off
        var good = Xlsx([NormHeader, ["AF", "AF.1", "Bê tông", "m3", "VL", $"{res}1", "Xi măng", "kg", 100m]]);
        Assert.Equal("IMPORT_MISSING_RESOURCES", (await qs.SendFormAsync<ImportResult>($"{Url}/norm-sets/{set.Id}/import", Form(good, "a.xlsx", false))).Error!.Code);
        // not a spreadsheet / no header
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.SendFormAsync<ImportPreview>($"{Url}/norm-sets/{set.Id}/import/preview",
            Form(Encoding.UTF8.GetBytes("abc"), "x.xlsx"))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.SendFormAsync<ImportPreview>($"{Url}/norm-sets/{set.Id}/import/preview",
            Form(Encoding.UTF8.GetBytes("a;b\n1;2\n"), "x.csv"))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.SendFormAsync<ImportPreview>($"{Url}/norm-sets/{set.Id}/import/preview",
            Form([1, 2, 3], "x.pdf"))).Status);
        // CSV works too, and a resource of the catalogue is matched by code (no new resource)
        await qs.OkAsync(qs.SendFormAsync<ImportResult>($"{Url}/norm-sets/{set.Id}/import", Form(good, "a.xlsx")));
        var csv = "Mã hiệu;Tên công tác;Đơn vị;Loại;Mã tài nguyên;Tên tài nguyên;Đơn vị tài nguyên;Hao phí\nAF.1;Bê tông sửa;m3;VL;" + res + "1;Xi măng;kg;120,5\n";
        var p2 = await qs.OkAsync(qs.SendFormAsync<ImportPreview>($"{Url}/norm-sets/{set.Id}/import/preview", Form(Encoding.UTF8.GetBytes(csv), "dm.csv")));
        Assert.Equal((1, 0, 1, 0), (p2.Norms, p2.NewNorms, p2.ReplacedNorms, p2.NewResources.Count));
        await qs.OkAsync(qs.SendFormAsync<ImportResult>($"{Url}/norm-sets/{set.Id}/import", Form(Encoding.UTF8.GetBytes(csv), "dm.csv")));
        var norms = await qs.OkAsync(qs.GetAsync<PagedResult<NormListItem>>($"{Url}/norm-sets/{set.Id}/norms"));
        var n = await qs.OkAsync(qs.GetAsync<NormDto>($"{Url}/norms/{Assert.Single(norms.Items).Id}"));
        Assert.Equal(("Bê tông sửa", 120.5m), (n.WorkName, Assert.Single(n.Components).Consumption));
        // template: headers only
        var tpl = await qs.Http.GetAsync($"{Url}/templates/norms.xlsx");
        Assert.Equal(HttpStatusCode.OK, tpl.StatusCode);
        using var wb = new XLWorkbook(await tpl.Content.ReadAsStreamAsync());
        Assert.Equal(1, wb.Worksheet(1).LastRowUsed()!.RowNumber());
    }

    [Fact]
    public async Task Twenty_thousand_norms_import_and_lookup_by_code_name_and_approximately()
    {
        var (_, _, qs, _) = await SetupAsync();
        var set = await qs.OkAsync(qs.PostAsync<NormSetDto>($"{Url}/norm-sets", new { setCode = TestData.Unique("DN"), setName = "Định mức lớn", sourceType = "ENTERPRISE" }));
        var prefix = TestData.Unique("BZ");
        var res = TestData.Unique("B");
        var sw = Stopwatch.StartNew();
        var file = NormFile(prefix, res, 20_000);
        output.WriteLine($"file {file.Length / 1024} KB built in {sw.ElapsedMilliseconds} ms");
        sw.Restart();
        var preview = await qs.OkAsync(qs.SendFormAsync<ImportPreview>($"{Url}/norm-sets/{set.Id}/import/preview", Form(file, "dm20000.xlsx")));
        output.WriteLine($"preview {sw.ElapsedMilliseconds} ms");
        Assert.Equal((20_000, 60_000, 20_000, 0), (preview.Norms, preview.Components, preview.NewNorms, preview.Errors.Count));
        Assert.Equal(65, preview.NewResources.Count);
        sw.Restart();
        var result = await qs.OkAsync(qs.SendFormAsync<ImportResult>($"{Url}/norm-sets/{set.Id}/import", Form(file, "dm20000.xlsx")));
        var importMs = sw.ElapsedMilliseconds;
        output.WriteLine($"import {importMs} ms");
        Assert.Equal((20_000, 60_000, 65), (result.Norms, result.Components, result.CreatedResources));
        Assert.True(importMs < 120_000, $"import took {importMs} ms");
        set = await qs.OkAsync(qs.GetAsync<NormSetDto>($"{Url}/norm-sets/{set.Id}"));
        Assert.Equal((20_000, 60_000), (set.Norms, set.Components));

        sw.Restart();
        var page = await qs.OkAsync(qs.GetAsync<PagedResult<NormListItem>>($"{Url}/norm-sets/{set.Id}/norms?page=500&pageSize=20"));
        Assert.Equal(20_000, page.Total);
        var byCode = await qs.OkAsync(qs.GetAsync<List<NormHit>>($"{Url}/norms/search?q={prefix}.12345&sets={set.Id}&includeDraft=true"));
        Assert.Equal(($"{prefix}.12345", "CODE", 1m), (byCode[0].NormCode, byCode[0].Match, byCode[0].Score));
        var byName = await qs.OkAsync(qs.GetAsync<List<NormHit>>($"{Url}/norms/search?q={Uri.EscapeDataString("bê tông số 12345")}&sets={set.Id}&includeDraft=true"));
        Assert.Contains(byName, h => h.NormCode == $"{prefix}.12345" && h.Match == "NAME");
        var fuzzy = await qs.OkAsync(qs.GetAsync<List<NormHit>>($"{Url}/norms/search?q={Uri.EscapeDataString("be tog mong mac 145 da 1x2 so 1234S")}&sets={set.Id}&includeDraft=true&limit=10"));
        Assert.NotEmpty(fuzzy);
        Assert.All(fuzzy, h => Assert.Equal("APPROXIMATE", h.Match));
        output.WriteLine($"lookups {sw.ElapsedMilliseconds} ms; fuzzy top {fuzzy[0].NormCode} {fuzzy[0].WorkName} {fuzzy[0].Score}");
        Assert.True(sw.ElapsedMilliseconds < 20_000);
        // drafts are not searched unless asked
        Assert.Empty(await qs.OkAsync(qs.GetAsync<List<NormHit>>($"{Url}/norms/search?q={prefix}.12345&sets={set.Id}")));

        // re-import of the same file: every code replaced, no duplicate
        sw.Restart();
        result = await qs.OkAsync(qs.SendFormAsync<ImportResult>($"{Url}/norm-sets/{set.Id}/import", Form(NormFile(prefix, res, 20_000, 2m), "dm20000b.xlsx")));
        output.WriteLine($"re-import {sw.ElapsedMilliseconds} ms");
        Assert.Equal((0, 20_000, 0), (result.NewNorms, result.ReplacedNorms, result.CreatedResources));
        set = await qs.OkAsync(qs.GetAsync<NormSetDto>($"{Url}/norm-sets/{set.Id}"));
        Assert.Equal((20_000, 60_000), (set.Norms, set.Components));
        var any = await qs.OkAsync(qs.GetAsync<NormDto>($"{Url}/norms/{page.Items[0].Id}"));
        Assert.Equal(3m, any.Components.Single(c => c.ComponentType == "LABOR").Consumption);
        // delete the draft (20 000 norms) in one go
        sw.Restart();
        await qs.OkAsync(qs.DeleteAsync<bool>($"{Url}/norm-sets/{set.Id}"));
        output.WriteLine($"delete {sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task Price_books_import_compare_history_and_read_only_once_published()
    {
        var (admin, director, qs, project) = await SetupAsync();
        var res = TestData.Unique("P");
        var header = new object?[] { "Mã tài nguyên", "Tên tài nguyên", "Đơn vị", "Loại", "Đơn giá", "Thuế GTGT %", "Ghi chú" };
        var fileA = Xlsx([
            header,
            [$"{res}1", "Xi măng PCB40", "kg", "VL", 1650m, 8m, "Giao tại công trình"],
            [$"{res}2", "Cát vàng", "m3", "VL", 350000m, null, null],
            [$"{res}3", "Nhân công 3,5/7", "công", "NC", 312000m, null, null],
        ]);
        var a = await qs.OkAsync(qs.PostAsync<PriceSetDto>($"{Url}/price-sets", new
        {
            setCode = TestData.Unique("BG"), setName = "Khảo sát giá Q4/2026", sourceType = "MARKET_SURVEY", province = "TP. Hồ Chí Minh", periodFrom = "2026-10-01",
            periodTo = "2026-12-31",
        }));
        var pv = await qs.OkAsync(qs.SendFormAsync<ImportPreview>($"{Url}/price-sets/{a.Id}/import/preview", Form(fileA, "gia.xlsx")));
        Assert.Equal((3, 3, 0), (pv.Prices, pv.NewResources.Count, pv.Errors.Count));
        var imp = await qs.OkAsync(qs.SendFormAsync<ImportResult>($"{Url}/price-sets/{a.Id}/import", Form(fileA, "gia.xlsx")));
        Assert.Equal((3, 3), (imp.Prices, imp.CreatedResources));
        var prices = await qs.OkAsync(qs.GetAsync<PagedResult<ResourcePriceDto>>($"{Url}/price-sets/{a.Id}/prices"));
        Assert.Equal((1650m, 8m), (prices.Items.Single(p => p.ResourceCode == $"{res}1").UnitPrice, prices.Items.Single(p => p.ResourceCode == $"{res}1").VatPct));
        Assert.Equal("LABOR", prices.Items.Single(p => p.ResourceCode == $"{res}3").ResourceType);

        // B: copy of A, one price changed, one removed, one added (batch)
        var b = await qs.OkAsync(qs.PostAsync<PriceSetDto>($"{Url}/price-sets", new
        {
            setCode = TestData.Unique("BG"), setName = "Giá kế hoạch DN", sourceType = "ENTERPRISE_PLANNED", copyFromSetId = a.Id,
        }));
        Assert.Equal(3, b.Prices);
        var extra = await qs.OkAsync(qs.PostAsync<ResourceDto>($"{Url}/resources",
            new { resourceCode = $"{res}4", resourceName = "Máy trộn 250l", resourceType = "EQUIPMENT", uomText = "ca" }));
        var id1 = prices.Items.Single(p => p.ResourceCode == $"{res}1").ResourceId;
        var id2 = prices.Items.Single(p => p.ResourceCode == $"{res}2").ResourceId;
        var saved = await qs.OkAsync(qs.PostAsync<PriceBatchResult>($"{Url}/price-sets/{b.Id}/prices/batch", new
        {
            upserts = new object[] { new { resourceId = id1, unitPrice = 1815m, vatPct = 8m }, new { resourceId = extra.Id, unitPrice = 450000m } },
            deletes = new[] { id2 },
        }));
        Assert.Equal((2, 1, 3), (saved.Saved, saved.Deleted, saved.Prices));
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.PostAsync<PriceBatchResult>($"{Url}/price-sets/{b.Id}/prices/batch",
            new { upserts = new[] { new { resourceId = id1, unitPrice = -1m } } })).Status);
        var cmp = await qs.OkAsync(qs.GetAsync<PriceCompareResult>($"{Url}/price-sets/{a.Id}/compare/{b.Id}"));
        Assert.Equal((1, 1, 1, 1), (cmp.Same, cmp.Changed, cmp.OnlyA, cmp.OnlyB));
        Assert.Equal((165m, 10m), (cmp.Rows.Single(r => r.ResourceId == id1).Diff, cmp.Rows.Single(r => r.ResourceId == id1).DiffPct));

        // published: read-only (API and database)
        a = await qs.OkAsync(qs.GetAsync<PriceSetDto>($"{Url}/price-sets/{a.Id}"));
        a = await qs.OkAsync(qs.PostAsync<PriceSetDto>($"{Url}/price-sets/{a.Id}/publish", new { rowVersion = a.RowVersion }));
        Assert.Equal(("PUBLISHED", false), (a.Status, a.Editable));
        Assert.Equal("PRICE_SET_READ_ONLY", (await qs.PostAsync<PriceBatchResult>($"{Url}/price-sets/{a.Id}/prices/batch",
            new { upserts = new[] { new { resourceId = id1, unitPrice = 1m } } })).Error!.Code);
        Assert.Equal("PRICE_SET_READ_ONLY", (await qs.SendFormAsync<ImportResult>($"{Url}/price-sets/{a.Id}/import", Form(fileA, "gia.xlsx"))).Error!.Code);
        await using (var db = new SqlConnection(f.ConnectionString))
        {
            var ex = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync("UPDATE est.ResourcePrice SET UnitPrice = 1 WHERE PriceSetId = @Id", new { a.Id }));
            Assert.Equal(50076, ex.Number);
        }
        // resources used by a book cannot be deleted
        Assert.Equal("RESOURCE_IN_USE", (await qs.DeleteAsync<bool>($"{Url}/resources/{id1}")).Error!.Code);

        // a state price book needs a verified legal document
        var gov = await qs.OkAsync(qs.PostAsync<PriceSetDto>($"{Url}/price-sets", new
        {
            setCode = TestData.Unique("CB"), setName = "Công bố giá VLXD tháng 11/2026", sourceType = "GOV_PUBLISHED", province = "Bình Dương", copyFromSetId = a.Id,
        }));
        Assert.Equal("LEGAL_REQUIRED", (await qs.PostAsync<PriceSetDto>($"{Url}/price-sets/{gov.Id}/publish", new { rowVersion = gov.RowVersion })).Error!.Code);
        Assert.Equal("INVALID_SOURCE", (await qs.PostAsync<PriceBatchResult>($"{Url}/price-sets/{gov.Id}/from-history", new { })).Error!.Code);

        // supplier quote from the purchase price history of the linked material
        var mat = await Commercial.ActiveMaterialAsync(admin, "Xi măng PCB40");
        var kg = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "KG");
        var linked = await qs.OkAsync(qs.PostAsync<ResourceDto>($"{Url}/resources",
            new { resourceCode = $"{res}5", resourceName = "Xi măng PCB40 (vật tư)", resourceType = "MATERIAL", uomText = "kg", materialId = mat.Id }));
        Assert.Equal(kg.Id, linked.UomId);
        await using (var db = new SqlConnection(f.ConnectionString))
        {
            await db.ExecuteAsync("""
                DECLARE @vnd bigint = (SELECT Id FROM core.Currency WHERE CurrencyCode = 'VND');
                DECLARE @t bigint = (SELECT TenantId FROM mat.Material WHERE Id = @m);
                INSERT mat.PriceHistory (TenantId, MaterialId, UomId, UnitPrice, CurrencyId, PriceDate, SourceType) VALUES
                    (@t, @m, @u, 1700, @vnd, '2026-09-01', N'QUOTATION'), (@t, @m, @u, 1750, @vnd, '2026-11-01', N'QUOTATION'),
                    (@t, @m, @u, 1600, @vnd, '2026-11-15', N'PURCHASE_ORDER');
                """, new { m = mat.Id, u = kg.Id });
        }
        var quote = await qs.OkAsync(qs.PostAsync<PriceSetDto>($"{Url}/price-sets", new
        {
            setCode = TestData.Unique("BG"), setName = "Báo giá NCC", sourceType = "SUPPLIER_QUOTE",
        }));
        var fh = await qs.OkAsync(qs.PostAsync<PriceBatchResult>($"{Url}/price-sets/{quote.Id}/from-history", new { from = "2026-01-01", onlyQuotations = true }));
        Assert.Equal(1, fh.Prices);
        var qp = Assert.Single((await qs.OkAsync(qs.GetAsync<PagedResult<ResourcePriceDto>>($"{Url}/price-sets/{quote.Id}/prices"))).Items);
        Assert.Equal((linked.Id, 1750m), (qp.ResourceId, qp.UnitPrice));
        fh = await qs.OkAsync(qs.PostAsync<PriceBatchResult>($"{Url}/price-sets/{quote.Id}/from-history", new { onlyQuotations = false }));
        Assert.Equal(1600m, Assert.Single((await qs.OkAsync(qs.GetAsync<PagedResult<ResourcePriceDto>>($"{Url}/price-sets/{quote.Id}/prices"))).Items).UnitPrice);

        // project-internal prices follow the project scope
        var internalSet = await qs.OkAsync(qs.PostAsync<PriceSetDto>($"{Url}/price-sets", new
        {
            setCode = TestData.Unique("NB"), setName = "Giá nội bộ dự án", sourceType = "PROJECT_INTERNAL", projectId = project.Id,
        }));
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        var outsider = await f.LoginAsync((await TestData.CreateUserAsync(f, admin, "qs", [("QS", "PROJECT", other.Id)])).UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync<PriceSetDto>($"{Url}/price-sets/{internalSet.Id}")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.PostAsync<PriceSetDto>($"{Url}/price-sets", new
        {
            setCode = TestData.Unique("NB"), setName = "x", sourceType = "MARKET_SURVEY", projectId = project.Id,
        })).Status);
        // a user without library rights sees nothing
        var noRights = await f.LoginAsync((await TestData.CreateUserAsync(f, admin, "acc", [("ACCOUNTANT", "COMPANY", null)])).UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await noRights.GetAsync<PagedResult<PriceSetDto>>($"{Url}/price-sets")).Status);
    }
}
