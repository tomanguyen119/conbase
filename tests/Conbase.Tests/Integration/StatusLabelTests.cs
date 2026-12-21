using System.Net;
using Conbase.Application.BusinessConfig;
using Conbase.Application.Projects;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>Đợt 7 (BAD-014) – tenant status labels change only the text shown, never the status code or its CHECK constraint.</summary>
[Collection("api")]
public class StatusLabelTests(ConbaseFactory f)
{
    [Fact]
    public async Task A_tenant_relabels_a_status_without_changing_its_code()
    {
        var (admin, tenant, _) = await IdentityKit.NewTenantAsync(f);
        Assert.Empty(await admin.OkAsync(admin.GetAsync<List<StatusLabelDto>>("/api/status-labels")));
        var catalog = await admin.OkAsync(admin.GetAsync<StatusLabelCatalogDto>("/api/status-labels/catalog"));
        Assert.Contains("ON_HOLD", catalog.Codes["PROJECT"]);

        // only codes the database accepts
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<List<StatusLabelDto>>("/api/status-labels", new { docType = "PROJECT", code = "WAITING_TVGS", label = "Chờ TVGS ký" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<List<StatusLabelDto>>("/api/status-labels", new { docType = "INVOICE", code = "DRAFT", label = "Nháp" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<List<StatusLabelDto>>("/api/status-labels", new { docType = "PROJECT", code = "ACTIVE", label = new string('x', 101) })).Status);

        var labels = await admin.OkAsync(admin.PutAsync<List<StatusLabelDto>>("/api/status-labels", new { docType = "project", code = "active", label = " Đang triển khai " }));
        Assert.Equal(new StatusLabelDto("PROJECT", "ACTIVE", "Đang triển khai"), Assert.Single(labels));
        await admin.OkAsync(admin.PutAsync<List<StatusLabelDto>>("/api/status-labels", new { docType = "PROJECT", code = "ACTIVE", label = "Đang thi công (CT)" }));

        // the documents keep their codes: a project is still PLANNING, and the CHECK constraint is the original one
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        Assert.Equal("PLANNING", (await admin.OkAsync(admin.GetAsync<ProjectDetail>($"/api/projects/{project.Id}"))).Status);
        await using (var db = f.OpenDb())
            Assert.Contains("N'ON_HOLD'", await db.ExecuteScalarAsync<string>("SELECT definition FROM sys.check_constraints WHERE name = N'CK_prj_Project_Status'"));

        // every user of the tenant reads the labels; only configuration managers change them; other tenants see their own (none)
        var viewerUser = await TestData.CreateUserAsync(f, admin, "lbl", [("VIEWER", "TENANT", null)]);
        var viewer = await f.LoginAsync(viewerUser.UserName, TestData.Password, tenant);
        Assert.Equal("Đang thi công (CT)", Assert.Single(await viewer.OkAsync(viewer.GetAsync<List<StatusLabelDto>>("/api/status-labels"))).Label);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsync<List<StatusLabelDto>>("/api/status-labels", new { docType = "PROJECT", code = "ACTIVE", label = "X" })).Status);
        var (other, _, _) = await IdentityKit.NewTenantAsync(f);
        Assert.Empty(await other.OkAsync(other.GetAsync<List<StatusLabelDto>>("/api/status-labels")));

        // an empty label restores the default text
        Assert.Empty(await admin.OkAsync(admin.PutAsync<List<StatusLabelDto>>("/api/status-labels", new { docType = "PROJECT", code = "ACTIVE", label = "" })));
    }

    [Fact]
    public void Stored_keys_are_parsed_only_for_catalogue_codes()
    {
        Assert.Equal(("CONTRACT", "ACTIVE"), StatusLabelCatalog.Parse(StatusLabelCatalog.Key("CONTRACT", "ACTIVE")));
        Assert.Null(StatusLabelCatalog.Parse("status.CONTRACT.UNKNOWN.label"));
        Assert.Null(StatusLabelCatalog.Parse("module.work.enabled"));
    }
}
