using System.Net;
using System.Net.Http.Headers;
using ClosedXML.Excel;
using Conbase.Application.Documents;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Spec N §44 items 11–13 (docs/27-export-inventory.md): files leave Conbase only through the Export Security Pipeline, after the module's own
/// permission and tenant checks. The test host wraps the registered pipeline in <see cref="ExportRecorder"/> (records calls, can refuse a user).
/// Other modules' downloads are asserted in their own tests (BIM, estimate, studio, client / supplier portal, WBS, budget, BOQ, task, photo, report).
/// </summary>
[Collection("api")]
public class ExportPipelineTests(ConbaseFactory f)
{
    private static readonly byte[] Pdf = "%PDF-1.7\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF"u8.ToArray();

    private static MultipartFormDataContent Form(byte[] bytes, string fileName, string title, string confidentiality, long? projectId)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", fileName);
        form.Add(new StringContent(title), "title");
        form.Add(new StringContent("CONTRACT"), "category");
        form.Add(new StringContent(confidentiality), "confidentiality");
        if (projectId is not null) form.Add(new StringContent(projectId.Value.ToString()), "projectId");
        return form;
    }

    private static void AssertExportHeaders(HttpResponseMessage res)
    {
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var cc = res.Headers.CacheControl!;
        Assert.True(cc.NoStore && cc.Private, $"Cache-Control: {cc}");
        Assert.Equal("nosniff", res.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.True(res.Headers.Contains("X-Export-Audit-Id"));
        Assert.Contains(res.Headers.GetValues("X-Export-Watermarked").Single(), new[] { "true", "false" });
        Assert.Equal("attachment", res.Content.Headers.ContentDisposition!.DispositionType);
    }

    [Fact]
    public async Task List_exports_go_through_the_pipeline_with_row_counts_and_open_as_xlsx()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        await TestData.CreateProjectAsync(admin, investor.Id);
        // a user of its own, so parallel tests' exports never mix with these calls
        var user = await TestData.CreateUserAsync(f, admin, "lst", [("DIRECTOR", "COMPANY", null)]);
        var api = await f.LoginAsync(user.UserName, TestData.Password);
        var me = user.Id;
        var before = f.Exports.Calls.Count(c => c.UserId == me);

        foreach (var (url, module, type) in new[] { ("/api/partners/export", "PARTNER", "PARTNER_LIST"), ("/api/projects/export", "PROJECT", "PROJECT_LIST") })
        {
            using var res = await api.Http.GetAsync(url);
            AssertExportHeaders(res);
            Assert.EndsWith(".xlsx", res.Content.Headers.ContentDisposition!.FileNameStar ?? res.Content.Headers.ContentDisposition.FileName);
            using var wb = new XLWorkbook(new MemoryStream(await res.Content.ReadAsByteArrayAsync()));
            var rows = wb.Worksheets.First().RowsUsed().Count() - 1;
            var call = f.Exports.Calls.Last(c => c.UserId == me && c.Request.Module == module);
            Assert.Equal((type, "XLSX", "EXPORT"), (call.Request.DocumentType, call.Request.Format, call.Request.Purpose));
            Assert.Equal(rows, call.Request.RowCount);
            Assert.True(rows >= 1);
            Assert.True(call.Produced);
        }
        Assert.True(f.Exports.Calls.Count(c => c.UserId == me) >= before + 2);

        // import templates (headers only) go through the pipeline too – nothing is handed out on a side path
        using var tpl = await api.Http.GetAsync("/api/est-library/templates/norms.xlsx");
        AssertExportHeaders(tpl);
        Assert.Contains(f.Exports.Calls, c => c.UserId == me && c.Request is { Module: "ESTIMATE_LIBRARY", DocumentType: "IMPORT_TEMPLATE", RowCount: 0 });
    }

    [Fact]
    public async Task Document_download_is_byte_identical_classified_and_refused_across_tenants()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var doc = await admin.OkAsync(admin.SendFormAsync<DocumentDetail>("/api/documents", Form(Pdf, "hop-dong-mat.pdf", "Hợp đồng mật", "CONFIDENTIAL", project.Id)));

        using (var res = await admin.Http.GetAsync($"/api/documents/{doc.Id}/download"))
        {
            AssertExportHeaders(res);
            Assert.Equal(Pdf, await res.Content.ReadAsByteArrayAsync()); // pass-through: unchanged bytes
            Assert.Equal("hop-dong-mat.pdf", res.Content.Headers.ContentDisposition!.FileNameStar);
        }
        var call = Assert.Single(f.Exports.For("DOCUMENT", doc.Id));
        Assert.True(call.Streamed); // no watermark decided → streamed from storage, byte-identical
        Assert.Equal(("DOCUMENT", "PDF", "DOWNLOAD", "CONFIDENTIAL", doc.DocumentNo, project.Id),
            (call.Request.DocumentType, call.Request.Format, call.Request.Purpose, call.Request.Classification, call.Request.DocumentCode, call.Request.ProjectId));

        // a user without document permission never reaches the pipeline
        var nobody = await TestData.CreateUserAsync(f, admin, "noexp", []);
        var nobodyApi = await f.LoginAsync(nobody.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await nobodyApi.Http.GetAsync($"/api/documents/{doc.Id}/download")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await nobodyApi.Http.GetAsync("/api/partners/export")).StatusCode);
        Assert.DoesNotContain(f.Exports.Calls, c => c.UserId == nobody.Id);

        // the same id moved to another tenant: 404 for everyone, nothing exported (no direct path to another tenant's file)
        await using (var db = f.OpenDb())
        {
            var tenantId = await db.ExecuteScalarAsync<long>("INSERT core.Tenant(TenantCode, TenantName) OUTPUT INSERTED.Id VALUES (@c, N'Doanh nghiệp B')",
                new { c = TestData.Unique("TB") });
            await db.ExecuteAsync("UPDATE doc.Document SET TenantId = @tenantId WHERE Id = @id", new { tenantId, id = doc.Id });
        }
        using (var res = await admin.Http.GetAsync($"/api/documents/{doc.Id}/download"))
        {
            Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
            Assert.StartsWith("application/json", res.Content.Headers.ContentType!.MediaType);
        }
        Assert.Single(f.Exports.For("DOCUMENT", doc.Id));
    }

    [Fact]
    public async Task A_refused_export_hands_out_no_file()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var doc = await admin.OkAsync(admin.SendFormAsync<DocumentDetail>("/api/documents", Form(Pdf, "bb.pdf", "Biên bản", "INTERNAL", project.Id)));
        var director = await TestData.CreateUserAsync(f, admin, "deny", [("DIRECTOR", "COMPANY", null)]);
        var api = await f.LoginAsync(director.UserName, TestData.Password);

        // allowed first: the director may export and download
        Assert.Equal(HttpStatusCode.OK, (await api.Http.GetAsync($"/api/documents/{doc.Id}/download")).StatusCode);

        // the policy now refuses this user: the module checks pass, the pipeline says no, no bytes leave
        f.Exports.DeniedUsers[director.Id] = true;
        foreach (var url in new[] { "/api/partners/export", $"/api/documents/{doc.Id}/download", "/api/projects/export" })
        {
            var r = await api.SendAsync<object>(new HttpRequestMessage(HttpMethod.Get, url));
            Assert.Equal((HttpStatusCode)422, r.Status);
            Assert.Equal("EXPORT_DENIED", r.Error!.Code);
            Assert.DoesNotContain("%PDF", r.Body);
        }
        var denied = f.Exports.Calls.Where(c => c.UserId == director.Id && c.Error == "EXPORT_DENIED").ToList();
        Assert.Equal(3, denied.Count);
        Assert.All(denied, d => Assert.False(d.Produced));
        f.Exports.DeniedUsers.TryRemove(director.Id, out _);
    }
}
