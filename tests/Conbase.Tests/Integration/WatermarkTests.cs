using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Conbase.Application.Abstractions;
using Conbase.Application.Security;
using Conbase.Tests.Infrastructure;
using Conbase.Tests.Unit;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig;

namespace Conbase.Tests.Integration;

/// <summary>V090 Watermark Service: settings + versions, tenant isolation, admin vs user policies, preview, logos, permissions (spec §44 1–10, 15).</summary>
[Collection("api")]
public class WatermarkTests(ConbaseFactory f)
{
    private const string Url = "/api/security/watermark";

    private static object Template(string key, string text, long? logo = null, string? header = null) => new
    {
        templateKey = key, templateName = "Mẫu " + key, contentText = text, headerText = header, footerText = "Tài liệu nội bộ – không phát tán",
        fontFamily = "Arial", fontSize = 26, colorHex = "#334155", opacity = 0.2, rotationDegrees = -35, position = "DIAGONAL_REPEAT", spacingX = 260,
        spacingY = 180, logoAssetId = logo, layer = "OVERLAY",
    };

    private static object Rule(string scope, string? value = null, bool? enable = null, bool? export = null, bool? ui = null, string? template = null,
        string? format = null, bool? invisible = null) => new
    {
        sortOrder = 0, scopeType = scope, scopeValue = value, format, purpose = (string?)null, enableWatermark = enable, enableUi = ui,
        enableDocument = (bool?)null, enableExport = export, enablePrint = (bool?)null, enableDynamic = (bool?)null, enableInvisible = invisible,
        enableConfidential = (bool?)null, enableAudit = (bool?)null, templateKey = template, note = (string?)null,
    };

    private static object Policy(object[] templates, object[] rules, string? rowVersion, string[]? screens = null, string? note = null,
        bool allowEmail = false) => new
    {
        settings = new { copyrightText = "© ABC", allowUserEmail = allowEmail, allowIpAddress = false, allowSessionId = false, uiScreens = screens ?? ["ALL"],
            uiTemplateKey = (string?)null },
        templates, rules, changeNote = note, rowVersion,
    };

    private static Task<ApiClient.Result<WatermarkDecisionView>> Effective(ApiClient c, string format = "PDF", string classification = "INTERNAL",
        string module = "FINANCE") => c.GetAsync<WatermarkDecisionView>($"{Url}/effective?module={module}&documentType=CASH_VOUCHER&format={format}&classification={classification}&purpose=EXPORT");

    private async Task<ApiClient> UserAsync(ApiClient admin, string tenantCode, string role = "VIEWER")
    {
        var u = await TestData.CreateUserAsync(f, admin, "wm", [(role, "TENANT", null)]);
        return await f.LoginAsync(u.UserName, TestData.Password, tenantCode);
    }

    [Fact]
    public async Task Default_is_off_then_a_saved_policy_applies_versioned_and_isolated_per_tenant()
    {
        var (admin, _, tenantId) = await IdentityKit.NewTenantAsync(f);
        var view = await admin.OkAsync(admin.GetAsync<WatermarkSettingsView>(Url));
        Assert.True(view.IsSystemDefault);
        Assert.Null(view.RowVersion);
        Assert.True(view.OperatorEnabled);
        Assert.Empty(view.Policy.Rules);
        Assert.Contains(view.SystemDefaults.Rules, r => r.ScopeType == "SYSTEM" && r.EnableWatermark == false);
        Assert.Contains(view.Catalog.Roles, r => r.Code == WatermarkScopeTypes.TenantAdminRole);
        // §44.1: off – no watermark, no UI overlay
        Assert.False((await admin.OkAsync(Effective(admin))).Apply);
        Assert.Null((await admin.GetAsync<WatermarkUiView?>($"{Url}/ui")).Data);

        // §44.2: turned on
        var saved = await admin.OkAsync(admin.PutAsync<WatermarkSettingsView>(Url, Policy([Template("STD", "{COMPANY_NAME} – TÀI LIỆU NỘI BỘ – {USER_NAME}")],
            [Rule("TENANT", enable: true, export: true, ui: true, template: "STD", invisible: true)], null, note: "Bật watermark")));
        Assert.False(saved.IsSystemDefault);
        Assert.Equal(1, saved.Policy.VersionNo);
        var on = await admin.OkAsync(Effective(admin));
        Assert.True(on.Apply);
        Assert.Equal(1, on.PolicyVersion);
        Assert.StartsWith("Công ty TB", on.Text);
        var ui = (await admin.OkAsync(admin.GetAsync<WatermarkUiView?>($"{Url}/ui")))!;
        Assert.True(ui.Enabled);
        Assert.Equal(["ALL"], ui.Screens);

        // §44.3: the first tenant (T1) still has no watermark
        var t1 = await f.LoginAsync();
        Assert.False((await t1.OkAsync(Effective(t1))).Apply);
        Assert.DoesNotContain(await t1.OkAsync(t1.GetAsync<List<WatermarkVersionItem>>($"{Url}/versions")), v => v.ChangeNote == "Bật watermark");

        // concurrency: a stale or missing row version is refused
        Assert.Equal("CONCURRENCY_CONFLICT", (await admin.PutAsync<WatermarkSettingsView>(Url, Policy([], [Rule("TENANT", enable: false)], null))).Error!.Code);
        var v2 = await admin.OkAsync(admin.PutAsync<WatermarkSettingsView>(Url, Policy([Template("NEW", "BẢN MỚI – {DOCUMENT_CLASSIFICATION}")],
            [Rule("TENANT", enable: true, export: true, template: "NEW")], saved.RowVersion, note: "Đổi mẫu")));
        Assert.Equal("CONCURRENCY_CONFLICT", (await admin.PutAsync<WatermarkSettingsView>(Url, Policy([], [], saved.RowVersion))).Error!.Code);
        Assert.Equal(2, v2.Policy.VersionNo);

        // §44.15: the new version is used from now on; version 1 stays readable as history
        var now = await admin.OkAsync(Effective(admin));
        Assert.Equal(("BẢN MỚI – INTERNAL", 2), (now.Text, now.PolicyVersion!.Value));
        var versions = await admin.OkAsync(admin.GetAsync<List<WatermarkVersionItem>>($"{Url}/versions"));
        Assert.Equal([2, 1], versions.Select(v => v.VersionNo));
        Assert.True(versions[0].IsCurrent);
        var v1 = await admin.OkAsync(admin.GetAsync<WatermarkPolicySnapshot>($"{Url}/versions/1"));
        Assert.Equal("STD", Assert.Single(v1.Templates).TemplateKey);
        // restore = a new version with the old content
        var restored = await admin.OkAsync(admin.PostAsync<WatermarkSettingsView>($"{Url}/versions/1/restore", new { rowVersion = v2.RowVersion }));
        Assert.Equal(3, restored.Policy.VersionNo);
        Assert.StartsWith("Công ty TB", (await admin.OkAsync(Effective(admin))).Text);

        using var db = f.OpenDb();
        Assert.Equal(3, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE TenantId = @tenantId AND Action = N'WATERMARK_POLICY_SAVE'", new { tenantId }));
        Assert.Equal(3, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sec.WatermarkPolicyVersion WHERE TenantId = @tenantId", new { tenantId }));
        // tenant B cannot read tenant A's versions
        Assert.Equal(HttpStatusCode.NotFound, (await t1.GetAsync<WatermarkPolicySnapshot>($"{Url}/versions/3")).Status);
    }

    [Fact]
    public async Task Admin_and_user_get_different_watermarks_and_only_managers_can_configure()
    {
        var (admin, code, _) = await IdentityKit.NewTenantAsync(f);
        var user = await UserAsync(admin, code);
        // §44.12-like: a user without sec.watermark.manage cannot read or change the settings, preview or upload
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync<WatermarkSettingsView>(Url)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PutAsync<WatermarkSettingsView>(Url, Policy([], [], null))).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsync<WatermarkPreviewResult>($"{Url}/preview", new { })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync<List<WatermarkVersionItem>>($"{Url}/versions")).Status);

        var view = await admin.OkAsync(admin.GetAsync<WatermarkSettingsView>(Url));
        // §44.4: everyone gets the watermark except tenant administrators
        await admin.OkAsync(admin.PutAsync<WatermarkSettingsView>(Url, Policy([Template("STD", "{USER_NAME} – {EXPORT_DATETIME}")],
            [Rule("TENANT", enable: true, export: true, ui: true, template: "STD"), Rule("ROLE", WatermarkScopeTypes.TenantAdminRole, export: false, ui: false)],
            view.RowVersion)));
        Assert.False((await admin.OkAsync(Effective(admin))).Apply);
        Assert.Null((await admin.GetAsync<WatermarkUiView?>($"{Url}/ui")).Data);
        var mine = await user.OkAsync(Effective(user));
        Assert.True(mine.Apply);
        Assert.StartsWith("User wm", mine.Text);
        Assert.NotNull((await user.OkAsync(user.GetAsync<WatermarkUiView?>($"{Url}/ui")))?.Text);
        // §44.9: CSV can be switched off by format
        var csvOff = await admin.OkAsync(admin.GetAsync<WatermarkSettingsView>(Url));
        await admin.OkAsync(admin.PutAsync<WatermarkSettingsView>(Url, Policy([Template("STD", "{USER_NAME}")],
            [Rule("TENANT", enable: true, export: true, template: "STD"), Rule("TENANT", export: false, format: "CSV")], csvOff.RowVersion)));
        Assert.True((await user.OkAsync(Effective(user, "XLSX"))).Apply);
        Assert.False((await user.OkAsync(Effective(user, "CSV"))).Apply);
    }

    [Fact]
    public async Task Invalid_policies_are_refused_with_field_errors()
    {
        var (admin, _, _) = await IdentityKit.NewTenantAsync(f);
        async Task<HttpStatusCode> Put(object[] templates, object[] rules, string[]? screens = null) =>
            (await admin.PutAsync<WatermarkSettingsView>(Url, Policy(templates, rules, null, screens))).Status;
        Assert.Equal(HttpStatusCode.BadRequest, await Put([], [Rule("SYSTEM", enable: true)]));                               // system level is not tenant-editable
        Assert.Equal(HttpStatusCode.BadRequest, await Put([Template("A", "{USER_EMAIL}")], []));                             // e-mail needs explicit permission
        Assert.Equal(HttpStatusCode.BadRequest, await Put([Template("A", "{PASSWORD}")], []));                               // unknown variable
        Assert.Equal(HttpStatusCode.BadRequest, await Put([new { templateKey = "A", templateName = "A", contentText = "x", fontFamily = "Arial", fontSize = 20,
            colorHex = "red", opacity = 0.2, rotationDegrees = 0, position = "CENTER", spacingX = 100, spacingY = 100, layer = "OVERLAY" }], []));
        Assert.Equal(HttpStatusCode.BadRequest, await Put([], [Rule("ROLE", "999999", export: true)]));                      // role of no tenant
        Assert.Equal(HttpStatusCode.BadRequest, await Put([], [Rule("TENANT", template: "MISSING")]));
        Assert.Equal(HttpStatusCode.BadRequest, await Put([], [Rule("TENANT")], ["nowhere"]));
        Assert.Equal(HttpStatusCode.BadRequest, await Put([], [Rule("CLASSIFICATION", "SECRET")]));
        // a role of another tenant is refused too
        var t1 = await f.LoginAsync();
        var foreignRole = await TestData.RoleIdAsync(t1, "VIEWER");
        Assert.Equal(HttpStatusCode.BadRequest, await Put([], [Rule("ROLE", foreignRole.ToString(), export: true)]));
        Assert.True((await admin.OkAsync(admin.GetAsync<WatermarkSettingsView>(Url))).IsSystemDefault); // nothing was saved
    }

    private static MultipartFormDataContent Upload(byte[] bytes, string name)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(file, "file", name);
        form.Add(new StringContent("Logo ABC"), "name");
        return form;
    }

    [Fact]
    public async Task Preview_uses_the_real_appliers_on_a_draft_and_logos_are_checked_by_content()
    {
        var (admin, _, tenantId) = await IdentityKit.NewTenantAsync(f);
        // logos: PNG by magic bytes only, ≤ 1 MB
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendFormAsync<WatermarkAssetDto>($"{Url}/assets", Upload(Encoding.UTF8.GetBytes("<svg/>"), "x.png"))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendFormAsync<WatermarkAssetDto>($"{Url}/assets",
            Upload([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[1024 * 1024]], "big.png"))).Status);
        var logo = await admin.OkAsync(admin.SendFormAsync<WatermarkAssetDto>($"{Url}/assets", Upload(WatermarkApplierTests.Png(64, 32), "logo.png")));
        Assert.Equal((64, 32, "image/png"), (logo.Width, logo.Height, logo.ContentType));

        var draft = Policy([Template("STD", "MẬT – {USER_NAME} – {DOCUMENT_CODE}", logo.Id, "CONFIDENTIAL")],
            [Rule("TENANT", enable: true, export: true, template: "STD")], null);
        var preview = await admin.OkAsync(admin.PostAsync<WatermarkPreviewResult>($"{Url}/preview", new
        {
            draft, module = "CONTRACT", documentType = "CONTRACT", format = "PDF", classification = "CONFIDENTIAL", purpose = "EXPORT", documentCode = "HD-01",
        }));
        Assert.True(preview.Decision.Apply);
        Assert.True(preview.Decision.HasLogo);
        Assert.Null(preview.Decision.PolicyVersion); // a draft has no version yet
        Assert.StartsWith("MẬT – Quản trị B", preview.Decision.Text);
        Assert.EndsWith("HD-01", preview.Decision.Text);
        // §44.5 / §44.8: the sample PDF and PNG carry the mark
        using (var pdf = PdfDocument.Open(Convert.FromBase64String(preview.PdfBase64!)))
            Assert.Contains("HD-01", pdf.GetPage(1).Text);
        Assert.NotNull(new Conbase.Infrastructure.Watermarks.WatermarkApplier().ImageSize(Convert.FromBase64String(preview.PngBase64!)));
        // the designer previews the template being edited, even when no rule picks it yet (toggles still apply)
        var designed = Policy([Template("STD", "MẬT – {USER_NAME} – {DOCUMENT_CODE}", logo.Id, "CONFIDENTIAL"), Template("NEW", "BẢN NHÁP {DOCUMENT_CODE}")],
            [Rule("TENANT", enable: true, export: true, template: "STD")], null);
        var forced = await admin.OkAsync(admin.PostAsync<WatermarkPreviewResult>($"{Url}/preview", new
        {
            draft = designed, format = "PDF", classification = "INTERNAL", purpose = "EXPORT", documentCode = "HD-02", templateKey = "NEW",
        }));
        Assert.Equal("BẢN NHÁP HD-02", forced.Decision.Text);
        var notForced = await admin.OkAsync(admin.PostAsync<WatermarkPreviewResult>($"{Url}/preview", new
        {
            draft = designed, format = "PDF", classification = "INTERNAL", purpose = "PRINT", documentCode = "HD-02", templateKey = "NEW",
        }));
        Assert.False(notForced.Decision.Apply); // print is off in the draft: forcing the template does not switch it on
        // nothing was saved by the preview
        Assert.True((await admin.OkAsync(admin.GetAsync<WatermarkSettingsView>(Url))).IsSystemDefault);
        // an invalid draft is refused like a save
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<WatermarkPreviewResult>($"{Url}/preview",
            new { draft = Policy([Template("A", "{NOPE}")], [], null), format = "PDF" })).Status);

        // the logo is served to managers only, and never across tenants
        var t1 = await f.LoginAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await t1.GetAsync<object>($"{Url}/assets/{logo.Id}/content")).Status);
        await admin.OkAsync(admin.PostAsync<WatermarkAssetDto>($"{Url}/assets/{logo.Id}/archive", null));
        using var db = f.OpenDb();
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sec.WatermarkAsset WHERE TenantId = @tenantId AND IsArchived = 1", new { tenantId }));
    }

    [Fact]
    public async Task The_shared_service_resolves_for_the_current_identity_and_watermarks_files()
    {
        var (admin, _, tenantId) = await IdentityKit.NewTenantAsync(f);
        var view = await admin.OkAsync(admin.GetAsync<WatermarkSettingsView>(Url));
        await admin.OkAsync(admin.PutAsync<WatermarkSettingsView>(Url, Policy([Template("STD", "INTERNAL – {COMPANY_NAME} – {USER_NAME}")],
            [Rule("TENANT", enable: true, export: true, template: "STD")], view.RowVersion)));
        using var db = f.OpenDb();
        var (userId, companyId) = await db.QuerySingleAsync<(long, long)>(
            "SELECT TOP 1 u.Id, u.DefaultCompanyId FROM core.AppUser u WHERE u.TenantId = @tenantId AND u.IsTenantAdmin = 1", new { tenantId });

        using var scope = f.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<SystemActor>().ActAsRecipient(tenantId, companyId, userId, true);
        var service = scope.ServiceProvider.GetRequiredService<IWatermarkService>();
        Assert.IsType<WatermarkService>(service);
        var decision = await service.ResolveAsync(new WatermarkScope("REPORT", "STUDIO_REPORT", "PDF", "INTERNAL", "EXPORT", null, DateTime.UtcNow));
        Assert.True(decision.Apply);
        Assert.Equal(1, decision.PolicyVersion);
        var pdf = new Conbase.Infrastructure.Watermarks.WatermarkApplier().SamplePdf();
        var result = service.ApplyDetailed(new ExportFile(pdf, "application/pdf", "r.pdf"), "PDF", decision);
        Assert.True(result.Applied);
        using (var doc = PdfDocument.Open(result.File.Content)) Assert.Contains("INTERNAL", doc.GetPage(1).Text);
        // §44.10: an IFC file is returned unchanged (manifest only)
        var ifc = Encoding.ASCII.GetBytes("ISO-10303-21;\nHEADER;\nENDSEC;\nDATA;\nENDSEC;\nEND-ISO-10303-21;\n");
        var model = service.Apply(new ExportFile(ifc, "application/octet-stream", "m.ifc"), "IFC", decision);
        Assert.Equal(ifc, model.Content);
        Assert.Single(model.Sidecars!);
        // §44.1 again: another tenant's identity gets no watermark
        using var other = f.Services.CreateScope();
        var (t1User, t1Company) = await db.QuerySingleAsync<(long, long)>("SELECT TOP 1 Id, DefaultCompanyId FROM core.AppUser WHERE TenantId <> @tenantId AND IsTenantAdmin = 1 AND DefaultCompanyId IS NOT NULL ORDER BY Id", new { tenantId });
        var t1Tenant = await db.ExecuteScalarAsync<long>("SELECT TenantId FROM core.AppUser WHERE Id = @t1User", new { t1User });
        other.ServiceProvider.GetRequiredService<SystemActor>().ActAsRecipient(t1Tenant, t1Company, t1User, true);
        var none = await other.ServiceProvider.GetRequiredService<IWatermarkService>()
            .ResolveAsync(new WatermarkScope("REPORT", "STUDIO_REPORT", "PDF", "INTERNAL", "EXPORT", null, DateTime.UtcNow));
        Assert.False(none.Apply);
        var untouched = new ExportFile(pdf, "application/pdf", "r.pdf");
        Assert.Same(untouched, other.ServiceProvider.GetRequiredService<IWatermarkService>().Apply(untouched, "PDF", none));
    }
}
