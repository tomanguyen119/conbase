using System.Net;
using System.Net.Http.Headers;
using Conbase.Application.ClientPortal;
using Conbase.Application.Construction;
using Conbase.Application.Documents;
using Conbase.Application.Finance;
using Conbase.Application.Projects;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// S8 – Client Portal through the real API and database. The mandatory cases: an investor changing the projectId in the URL gets 404, an investor
/// account calling any internal API gets 403, only the publication layer is visible (no cost / budget, no unpublished or withdrawn content, only
/// published versions), decisions need the APPROVER role and the password (a wrong one counts as a failed sign-in), and every step leaves history,
/// audit and activity records. The assistant only answers from the same data.
/// </summary>
[Collection("api")]
public class ClientPortalTests(ConbaseFactory f)
{
    private const string ClientPassword = "Client#Pass12345";
    private static readonly byte[] Pdf = "%PDF-1.7\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF"u8.ToArray();
    private static readonly byte[] Pdf2 = "%PDF-1.7\n2 0 obj<<>>endobj\ntrailer<<>>\n%%EOF"u8.ToArray();
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00, 0xFF, 0xD9];
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    private sealed record Client(ApiClient Api, long UserId, string UserName, long AccessId);

    private static string Base(long projectId) => $"/api/client-portal/projects/{projectId}";
    private static string Admin(long projectId) => $"/api/projects/{projectId}/client-portal";

    private static Task<PortalAdminDto> SettingsAsync(ApiClient admin, long projectId, bool enabled = true, bool progress = true, bool milestones = true,
        bool acceptances = true, bool finance = false) =>
        admin.OkAsync(admin.PutAsync<PortalAdminDto>($"{Admin(projectId)}/settings", new
        {
            isEnabled = enabled, showProgress = progress, showMilestones = milestones, showAcceptances = acceptances, showFinance = finance,
            welcomeNote = "Chào mừng quý chủ đầu tư",
        }));

    /// <summary>Creates an investor account through the contractor API, then signs in and changes the temporary password like a real user.</summary>
    private async Task<Client> ClientAsync(ApiClient admin, long projectId, string role = "APPROVER", bool finance = false)
    {
        var name = TestData.Unique("cdt").ToLowerInvariant();
        var created = await admin.OkAsync(admin.PostAsync<ClientUserCreated>($"{Admin(projectId)}/users", new
        {
            userName = name, fullName = "Đại diện CĐT " + name, email = name + "@cdt.test", accessRole = role, canViewFinance = finance,
        }));
        Assert.Equal((role, "ACTIVE"), (created.Access.AccessRole, created.Access.Status));
        var first = await f.LoginAsync(name, created.TemporaryPassword);
        Assert.Equal("PASSWORD_CHANGE_REQUIRED", (await first.GetAsync<ClientMe>("/api/client-portal/me")).Error!.Code);
        await first.OkAsync(first.PostAsync<bool>("/api/auth/change-password", new { currentPassword = created.TemporaryPassword, newPassword = ClientPassword }));
        return new Client(await f.LoginAsync(name, ClientPassword), created.UserId, name, created.Access.Id);
    }

    private static async Task<DocumentDetail> DocAsync(ApiClient api, long projectId, string title, string category = "DESIGN", string confidentiality = "INTERNAL",
        byte[]? bytes = null)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes ?? Pdf);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", "ban-ve.pdf");
        form.Add(new StringContent(title), "title");
        form.Add(new StringContent(category), "category");
        form.Add(new StringContent(confidentiality), "confidentiality");
        form.Add(new StringContent(projectId.ToString()), "projectId");
        return await api.OkAsync(api.SendFormAsync<DocumentDetail>("/api/documents", form));
    }

    private static Task<PublicationListItem> PublishAsync(ApiClient admin, long projectId, string type, long sourceId, string? category = "DRAWING") =>
        admin.OkAsync(admin.PostAsync<PublicationListItem>($"{Admin(projectId)}/publications", new { itemType = type, sourceId, category, note = "Bản phát hành cho CĐT" }));

    private static async Task<byte[]> BytesAsync(ApiClient api, string url)
    {
        using var res = await api.Http.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Content.ReadAsByteArrayAsync();
    }

    private async Task<long> MilestoneAsync(long projectId, string name, DateOnly planned)
    {
        await using var db = f.OpenDb();
        return await db.ExecuteScalarAsync<long>("""
            INSERT prj.Milestone(TenantId, ProjectId, MilestoneName, MilestoneType, PlannedDate, Status)
            OUTPUT inserted.Id
            SELECT TenantId, Id, @name, N'HANDOVER', @planned, N'PLANNED' FROM prj.Project WHERE Id = @projectId
            """, new { projectId, name, planned = planned.ToDateTime(TimeOnly.MinValue) });
    }

    // ===================================================================================================== isolation
    [Fact]
    public async Task Client_changing_projectId_in_the_url_gets_404_and_every_internal_api_is_403()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var other = await Fin.ActiveProjectAsync(f, admin, director);                          // another investor
        var sibling = await TestData.CreateProjectAsync(admin, project.InvestorPartnerId);      // same investor, not granted
        foreach (var id in new[] { project.Id, other.Id, sibling.Id }) await SettingsAsync(admin, id);
        var c = await ClientAsync(admin, project.Id);
        var otherPub = await PublishAsync(admin, other.Id, "DOCUMENT", (await DocAsync(admin, other.Id, "Bản vẽ dự án khác")).Id);
        var ownPub = await PublishAsync(admin, project.Id, "DOCUMENT", (await DocAsync(admin, project.Id, "Bản vẽ kiến trúc")).Id);

        var me = await c.Api.OkAsync(c.Api.GetAsync<ClientMe>("/api/client-portal/me"));
        Assert.Equal(project.Id, Assert.Single(me.Projects).ProjectId);
        Assert.Equal(project.Id, (await c.Api.OkAsync(c.Api.GetAsync<ClientOverview>($"{Base(project.Id)}/overview"))).Project.ProjectId);

        // changing the project id in the URL: another investor's project, a project of the same investor that was not granted, an id that does not exist
        foreach (var pid in new[] { other.Id, sibling.Id, 987_654_321L })
        {
            foreach (var path in new[] { "overview", "progress", "milestones", "acceptances", "documents", "photos", "issues", "models", "reports", "threads", "approvals", "activity" })
                Assert.True((await c.Api.GetAsync<object>($"{Base(pid)}/{path}")).Status == HttpStatusCode.NotFound, $"{pid}/{path} must be 404");
            Assert.Equal(HttpStatusCode.NotFound, (await c.Api.PostAsync<object>($"{Base(pid)}/ask", new { question = "Tiến độ?" })).Status);
            Assert.Equal(HttpStatusCode.NotFound, (await c.Api.PostAsync<object>($"{Base(pid)}/threads", new { subject = "x", body = "y" })).Status);
        }
        // a publication of another project is not reachable through the own project either
        Assert.Equal(HttpStatusCode.NotFound, (await c.Api.GetAsync<object>($"{Base(other.Id)}/files/{otherPub.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Api.GetAsync<object>($"{Base(project.Id)}/files/{otherPub.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Api.GetAsync<object>($"{Base(project.Id)}/documents/{otherPub.Id}")).Status);
        Assert.Equal(Pdf, await BytesAsync(c.Api, $"{Base(project.Id)}/files/{ownPub.Id}"));
        // docs/27: the external user's download went through the Export Security Pipeline; the 404s above never reached it
        Assert.Contains(f.Exports.For("CLIENT_PORTAL", ownPub.Id), x => x.Request.ProjectId == project.Id && x.Produced && x.Streamed);
        Assert.Empty(f.Exports.For("CLIENT_PORTAL", otherPub.Id));

        // every internal API answers 403 for an investor account, whatever the screen shows
        foreach (var url in new[]
                 {
                     "/api/projects", $"/api/projects/{project.Id}", $"/api/projects/{project.Id}/wbs", $"{Admin(project.Id)}", "/api/documents",
                     $"/api/documents/{ownPub.SourceId}", "/api/admin/users", "/api/partners", "/api/contracts", "/api/portal/profile", "/api/ai/status",
                     "/api/purchase-orders", "/api/receivables",
                 })
        {
            var r = await c.Api.GetAsync<object>(url);
            Assert.True(r.Status == HttpStatusCode.Forbidden && r.Error?.Code == "CLIENT_PORTAL_ONLY", $"{url}: {(int)r.Status} {r.Body}");
        }
        Assert.Equal("CLIENT_PORTAL_ONLY", (await c.Api.PostAsync<object>($"{Admin(project.Id)}/publications", new { itemType = "DOCUMENT", sourceId = 1 })).Error!.Code);
        Assert.Equal("CLIENT", (await c.Api.OkAsync(c.Api.GetAsync<Conbase.Application.Auth.MeResponse>("/api/auth/me"))).UserType);
        Assert.Equal(HttpStatusCode.OK, (await c.Api.GetAsync<object>("/api/notifications")).Status);
        // ...and the client portal refuses internal accounts
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync<ClientMe>("/api/client-portal/me")).Status);

        // access lifecycle: portal switched off, access expired, access revoked → the project disappears (404)
        await SettingsAsync(admin, project.Id, enabled: false);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Api.GetAsync<ClientOverview>($"{Base(project.Id)}/overview")).Status);
        await SettingsAsync(admin, project.Id);
        await admin.OkAsync(admin.PutAsync<AccessDto>($"{Admin(project.Id)}/accesses/{c.AccessId}", new
        {
            accessRole = "APPROVER", canViewFinance = false, validFrom = D(Today.AddDays(-30)), validTo = D(Today.AddDays(-1)),
        }));
        Assert.Equal(HttpStatusCode.NotFound, (await c.Api.GetAsync<ClientOverview>($"{Base(project.Id)}/overview")).Status);
        await admin.OkAsync(admin.PutAsync<AccessDto>($"{Admin(project.Id)}/accesses/{c.AccessId}", new { accessRole = "APPROVER", canViewFinance = false }));
        Assert.Equal(HttpStatusCode.OK, (await c.Api.GetAsync<ClientOverview>($"{Base(project.Id)}/overview")).Status);

        // an investor account can only be granted projects of its own investor; internal accounts are never granted
        Assert.Equal("CLIENT_PARTNER_MISMATCH", (await admin.PostAsync<AccessDto>($"{Admin(other.Id)}/accesses", new { userId = c.UserId, accessRole = "VIEWER" })).Error!.Code);
        var adminId = (await admin.OkAsync(admin.GetAsync<Conbase.Application.Auth.MeResponse>("/api/auth/me"))).UserId;
        Assert.Equal("NOT_CLIENT_USER", (await admin.PostAsync<AccessDto>($"{Admin(project.Id)}/accesses", new { userId = adminId, accessRole = "VIEWER" })).Error!.Code);
        Assert.Equal("ACCESS_EXISTS", (await admin.PostAsync<AccessDto>($"{Admin(project.Id)}/accesses", new { userId = c.UserId, accessRole = "VIEWER" })).Error!.Code);
        await admin.OkAsync(admin.PostAsync<AccessDto>($"{Admin(sibling.Id)}/accesses", new { userId = c.UserId, accessRole = "VIEWER" }));
        Assert.Equal(2, (await c.Api.OkAsync(c.Api.GetAsync<ClientMe>("/api/client-portal/me"))).Projects.Count);

        var revoked = await admin.OkAsync(admin.PostAsync<AccessDto>($"{Admin(project.Id)}/accesses/{c.AccessId}/revoke", new { reason = "Đổi người đại diện" }));
        Assert.Equal("REVOKED", revoked.Status);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Api.GetAsync<ClientOverview>($"{Base(project.Id)}/overview")).Status);
        Assert.Equal(sibling.Id, Assert.Single((await c.Api.OkAsync(c.Api.GetAsync<ClientMe>("/api/client-portal/me"))).Projects).ProjectId);

        // deactivating the account closes the portal for it at once and it can no longer sign in
        await admin.OkAsync(admin.PostAsync<PortalAdminDto>($"{Admin(sibling.Id)}/users/{c.UserId}/deactivate", new { reason = "Thôi phụ trách dự án" }));
        Assert.Contains((await c.Api.GetAsync<ClientMe>("/api/client-portal/me")).Status, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
        Assert.Equal(HttpStatusCode.Unauthorized, await f.CreateClient().PostAsJsonLogin(c.UserName, ClientPassword));

        // contractor actions were audited and logged per project
        await using var db = f.OpenDb();
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE Action IN (N'CPT_REVOKE', N'CPT_GRANT', N'CPT_UPDATE_ACCESS', N'CPT_DEACTIVATE_CLIENT_USER') AND EntityId IN (@a, @u)",
            new { a = c.AccessId, u = c.UserId }) >= 3);
    }

    // ===================================================================================================== publication layer
    [Fact]
    public async Task Client_sees_only_published_content_and_published_versions_never_cost_or_confidential_files()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        await SettingsAsync(admin, project.Id);
        var c = await ClientAsync(admin, project.Id, "VIEWER");

        var drawing = await DocAsync(admin, project.Id, "Bản vẽ mặt bằng tầng 1");
        var secret = await DocAsync(admin, project.Id, "Phân tích giá vốn", "OTHER", "CONFIDENTIAL");
        var tender = await DocAsync(admin, project.Id, "Chiến lược giá dự thầu", "TENDER");
        Assert.Empty(await c.Api.OkAsync(c.Api.GetAsync<IReadOnlyList<ClientDocumentDto>>($"{Base(project.Id)}/documents")));
        Assert.Equal(HttpStatusCode.NotFound, (await c.Api.GetAsync<object>($"{Base(project.Id)}/files/1")).Status);

        // only shareable documents are offered; confidential / tender files cannot be published at all
        var candidates = await admin.OkAsync(admin.GetAsync<IReadOnlyList<CandidateDto>>($"{Admin(project.Id)}/candidates?itemType=DOCUMENT"));
        Assert.Contains(candidates, x => x.SourceId == drawing.Id);
        Assert.DoesNotContain(candidates, x => x.SourceId == secret.Id || x.SourceId == tender.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<PublicationListItem>($"{Admin(project.Id)}/publications", new { itemType = "DOCUMENT", sourceId = secret.Id, category = "OTHER" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<PublicationListItem>($"{Admin(project.Id)}/publications", new { itemType = "DOCUMENT", sourceId = tender.Id, category = "OTHER" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<PublicationListItem>($"{Admin(project.Id)}/publications", new { itemType = "DOCUMENT", sourceId = drawing.Id, category = "NOPE" })).Status);

        var pub = await PublishAsync(admin, project.Id, "DOCUMENT", drawing.Id);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync<PublicationListItem>($"{Admin(project.Id)}/publications", new { itemType = "DOCUMENT", sourceId = drawing.Id, category = "DRAWING" })).Status);
        var docs = await c.Api.OkAsync(c.Api.GetAsync<IReadOnlyList<ClientDocumentDto>>($"{Base(project.Id)}/documents?category=DRAWING"));
        var d = Assert.Single(docs);
        Assert.Equal(("DRAWING", "CONTRACTOR", 1), (d.Category, d.Origin, Assert.Single(d.Versions).VersionNo));
        Assert.Equal(Pdf, await BytesAsync(c.Api, $"{Base(project.Id)}/files/{pub.Id}"));

        // a new internal version stays internal until the contractor publishes it
        var v2Form = new MultipartFormDataContent();
        var v2File = new ByteArrayContent(Pdf2);
        v2File.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        v2Form.Add(v2File, "file", "ban-ve-v2.pdf");
        v2Form.Add(new StringContent("Sửa kích thước trục 3"), "changeNote");
        await admin.OkAsync(admin.SendFormAsync<DocumentDetail>($"/api/documents/{drawing.Id}/versions", v2Form));
        Assert.Single((await c.Api.OkAsync(c.Api.GetAsync<ClientDocumentDto>($"{Base(project.Id)}/documents/{pub.Id}"))).Versions);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Api.GetAsync<object>($"{Base(project.Id)}/files/{pub.Id}?version=2")).Status);
        Assert.Equal(Pdf, await BytesAsync(c.Api, $"{Base(project.Id)}/files/{pub.Id}"));
        var listed = (await admin.OkAsync(admin.GetAsync<Conbase.Shared.PagedResult<PublicationListItem>>($"{Admin(project.Id)}/publications"))).Items.Single(x => x.Id == pub.Id);
        Assert.Equal((1, 2), (listed.LatestVersionNo, listed.SourceCurrentVersion));
        await admin.OkAsync(admin.PostAsync<PublicationListItem>($"{Admin(project.Id)}/publications/{pub.Id}/versions", new { note = "Phát hành lần 2" }));
        Assert.Equal("NO_NEW_VERSION", (await admin.PostAsync<PublicationListItem>($"{Admin(project.Id)}/publications/{pub.Id}/versions", new { note = "x" })).Error!.Code);
        Assert.Equal([2, 1], (await c.Api.OkAsync(c.Api.GetAsync<ClientDocumentDto>($"{Base(project.Id)}/documents/{pub.Id}"))).Versions.Select(v => v.VersionNo).ToArray());
        Assert.Equal(Pdf2, await BytesAsync(c.Api, $"{Base(project.Id)}/files/{pub.Id}"));
        Assert.Equal(Pdf, await BytesAsync(c.Api, $"{Base(project.Id)}/files/{pub.Id}?version=1"));

        // field issue + site photo: published one by one; an unpublished issue stays invisible (also to the assistant)
        var issue = await admin.OkAsync(admin.PostAsync<FieldIssueDetail>($"/api/projects/{project.Id}/field-issues", new
        {
            issueType = "QUALITY", title = "Rỗ mặt bê tông cột C3", description = "Rỗ tổ ong sau tháo cốp pha.", severity = "HIGH", location = "Trục C3",
        }));
        var hidden = await admin.OkAsync(admin.PostAsync<FieldIssueDetail>($"/api/projects/{project.Id}/field-issues", new
        {
            issueType = "SAFETY", title = "Tranh chấp nội bộ với thầu phụ", description = "Không công bố.", severity = "LOW", location = "Kho",
        }));
        var photoForm = new MultipartFormDataContent();
        var img = new ByteArrayContent(Jpeg);
        img.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        photoForm.Add(img, "file", "cot-c3.jpg");
        photoForm.Add(new StringContent("BEFORE"), "stage");
        photoForm.Add(new StringContent("Cột C3 trước sửa chữa"), "caption");
        var photo = await admin.OkAsync(admin.SendFormAsync<SitePhotoDto>($"/api/field-issues/{issue.Id}/photos", photoForm));
        var issuePub = await PublishAsync(admin, project.Id, "FIELD_ISSUE", issue.Id, null);
        var photoPub = await PublishAsync(admin, project.Id, "PHOTO", photo.Id, null);
        Assert.Equal(("ISSUE", "PHOTO"), (issuePub.Category, photoPub.Category));
        var issues = await c.Api.OkAsync(c.Api.GetAsync<IReadOnlyList<IssueDto>>($"{Base(project.Id)}/issues"));
        Assert.Equal(issue.IssueNo, Assert.Single(issues).IssueNo);
        Assert.Equal("Cột C3 trước sửa chữa", Assert.Single(await c.Api.OkAsync(c.Api.GetAsync<IReadOnlyList<PhotoDto>>($"{Base(project.Id)}/photos"))).Caption);
        Assert.Equal(Jpeg, await BytesAsync(c.Api, $"{Base(project.Id)}/files/{photoPub.Id}"));
        var ask = await c.Api.OkAsync(c.Api.PostAsync<AskResult>($"{Base(project.Id)}/ask", new { question = "Có vấn đề nào chưa xử lý không?" }));
        Assert.Equal(ClientPortalEngine.AskIssues, ask.Intent);
        Assert.Contains(ask.Facts, x => x.Contains(issue.IssueNo));
        Assert.DoesNotContain(ask.Facts, x => x.Contains(hidden.IssueNo) || x.Contains("Tranh chấp"));

        // the overview never carries contract value, budget or cost (contract value 12.5 bn and budget 11 bn of the test project)
        var raw = (await c.Api.GetAsync<ClientOverview>($"{Base(project.Id)}/overview")).Body;
        foreach (var forbidden in new[] { "12500000000", "11000000000", "budget", "contractValue\":1", "Phân tích giá vốn", "Chiến lược giá" })
            Assert.DoesNotContain(forbidden, raw, StringComparison.OrdinalIgnoreCase);

        // withdrawal removes it at once
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<PublicationListItem>($"{Admin(project.Id)}/publications/{pub.Id}/withdraw", new { reason = "" })).Status);
        await admin.OkAsync(admin.PostAsync<PublicationListItem>($"{Admin(project.Id)}/publications/{pub.Id}/withdraw", new { reason = "Phát hành nhầm" }));
        Assert.Empty(await c.Api.OkAsync(c.Api.GetAsync<IReadOnlyList<ClientDocumentDto>>($"{Base(project.Id)}/documents")));
        Assert.Equal(HttpStatusCode.NotFound, (await c.Api.GetAsync<object>($"{Base(project.Id)}/files/{pub.Id}")).Status);
        Assert.Equal("PUBLICATION_WITHDRAWN", (await admin.PostAsync<PublicationListItem>($"{Admin(project.Id)}/publications/{pub.Id}/withdraw", new { reason = "x" })).Error!.Code);

        // a VIEWER reads but cannot write
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Api.PostAsync<ThreadDto>($"{Base(project.Id)}/threads", new { subject = "Hỏi", body = "Nội dung" })).Status);

        await using var check = f.OpenDb();
        Assert.True(await check.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE Action = N'CLIENT_DOWNLOAD' AND UserId = @UserId", new { c.UserId }) >= 4);
        Assert.True(await check.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM cpt.ActivityLog WHERE ProjectId = @Id AND Side = N'CLIENT' AND Action = N'DOWNLOAD'", new { project.Id }) >= 4);
        Assert.Equal(3, await check.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE Action = N'CPT_PUBLISH' AND EntityName = N'cpt.Publication' AND EntityId IN @ids",
            new { ids = new[] { pub.Id, issuePub.Id, photoPub.Id } }));
        var activity = await c.Api.OkAsync(c.Api.GetAsync<Conbase.Shared.PagedResult<ActivityDto>>($"{Base(project.Id)}/activity"));
        Assert.All(activity.Items, a => Assert.Equal("CLIENT", a.Side));
        Assert.Contains(activity.Items, a => a.Action == "ASK");
    }

    // ===================================================================================================== progress + assistant
    [Fact]
    public async Task Progress_shows_confirmed_progress_against_the_plan_and_the_assistant_answers_only_from_what_the_client_may_see()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        await SettingsAsync(admin, project.Id);
        var c = await ClientAsync(admin, project.Id);
        var engUser = await TestData.CreateUserAsync(f, admin, "engc", [("SITE_ENGINEER", "COMPANY", null)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);

        await admin.OkAsync(admin.PostAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs", new
        {
            wbsCode = "K1", wbsName = "Kết cấu tầng 1", weight = 1m, plannedStart = D(Today.AddDays(-100)), plannedEnd = D(Today.AddDays(100)),
        }));
        var wbs = await admin.OkAsync(admin.PostAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs", new
        {
            wbsCode = "K2", wbsName = "Hoàn thiện mặt tiền", weight = 1m, plannedStart = D(Today.AddDays(-30)), plannedEnd = D(Today.AddDays(-1)),
        }));
        var k1 = wbs.Items.Single(i => i.WbsCode == "K1");
        var k2 = wbs.Items.Single(i => i.WbsCode == "K2");
        var e1 = await eng.OkAsync(eng.PostAsync<ProgressEntryDto>($"/api/projects/{project.Id}/progress", new { wbsItemId = k1.Id, progressPercent = 50m }));
        await eng.OkAsync(eng.PostAsync<ProgressEntryDto>($"/api/progress-entries/{e1.Id}/submit", null));
        await admin.OkAsync(admin.PostAsync<ProgressEntryDto>($"/api/progress-entries/{e1.Id}/verify", null));
        // 90 % entered but not verified: never shown to the investor
        var e2 = await eng.OkAsync(eng.PostAsync<ProgressEntryDto>($"/api/projects/{project.Id}/progress", new { wbsItemId = k2.Id, progressPercent = 90m }));
        await eng.OkAsync(eng.PostAsync<ProgressEntryDto>($"/api/progress-entries/{e2.Id}/submit", null));

        var p = await c.Api.OkAsync(c.Api.GetAsync<ProgressDto>($"{Base(project.Id)}/progress"));
        var r1 = p.Items.Single(i => i.Id == k1.Id);
        var r2 = p.Items.Single(i => i.Id == k2.Id);
        Assert.Equal((50m, (decimal?)50.25m, ClientPortalEngine.OnTrack), (r1.ActualPercent, r1.PlannedPercent, r1.State));
        Assert.Equal((0m, (decimal?)100m, ClientPortalEngine.Delayed), (r2.ActualPercent, r2.PlannedPercent, r2.State));
        Assert.Equal((25m, (decimal?)75.13m, 1), (p.Summary.ActualPercent, p.Summary.PlannedPercent, p.Summary.DelayedItems));
        Assert.Equal(k2.Id, Assert.Single(p.Delayed).Id);

        var milestone = await MilestoneAsync(project.Id, "Bàn giao mặt bằng tầng 1", Today.AddDays(3));
        await MilestoneAsync(project.Id, "Nghiệm thu móng", Today.AddDays(-5));
        var overview = await c.Api.OkAsync(c.Api.GetAsync<ClientOverview>($"{Base(project.Id)}/overview"));
        Assert.Equal((25m, true), (overview.Progress!.ActualPercent, overview.Sections.CanApprove));
        Assert.Contains(overview.UpcomingMilestones, m => m.Id == milestone);

        var a1 = await c.Api.OkAsync(c.Api.PostAsync<AskResult>($"{Base(project.Id)}/ask", new { question = "Dự án đã hoàn thành bao nhiêu phần trăm?" }));
        Assert.Equal(ClientPortalEngine.AskProgress, a1.Intent);
        Assert.Contains("25%", a1.Answer);
        Assert.Contains("75,13%", a1.Answer);
        var a2 = await c.Api.OkAsync(c.Api.PostAsync<AskResult>($"{Base(project.Id)}/ask", new { question = "Hạng mục nào đang CHẬM?" }));
        Assert.Equal(ClientPortalEngine.AskDelayed, a2.Intent);
        Assert.Contains(a2.Facts, x => x.StartsWith("K2 Hoàn thiện mặt tiền"));
        var a3 = await c.Api.OkAsync(c.Api.PostAsync<AskResult>($"{Base(project.Id)}/ask", new { question = "Các mốc tuần tới là gì?" }));
        Assert.Equal(ClientPortalEngine.AskMilestones, a3.Intent);
        Assert.Contains(a3.Facts, x => x.Contains("Bàn giao mặt bằng tầng 1"));
        Assert.Contains(a3.Facts, x => x.StartsWith("Quá hạn") && x.Contains("Nghiệm thu móng"));
        var a4 = await c.Api.OkAsync(c.Api.PostAsync<AskResult>($"{Base(project.Id)}/ask", new { question = "Hồ sơ nào đang chờ tôi phê duyệt?" }));
        Assert.Equal((ClientPortalEngine.AskApprovals, "Không có hồ sơ nào đang chờ chủ đầu tư phê duyệt."), (a4.Intent, a4.Answer));
        var a5 = await c.Api.OkAsync(c.Api.PostAsync<AskResult>($"{Base(project.Id)}/ask", new { question = "Thời tiết hôm nay?" }));
        Assert.Equal(ClientPortalEngine.AskUnknown, a5.Intent);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Api.PostAsync<AskResult>($"{Base(project.Id)}/ask", new { question = "" })).Status);

        // sections the contractor turns off disappear from the pages AND from the assistant
        await SettingsAsync(admin, project.Id, progress: false, milestones: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Api.GetAsync<ProgressDto>($"{Base(project.Id)}/progress")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Api.GetAsync<object>($"{Base(project.Id)}/milestones")).Status);
        overview = await c.Api.OkAsync(c.Api.GetAsync<ClientOverview>($"{Base(project.Id)}/overview"));
        Assert.Equal(((ProgressSummary?)null, (decimal?)null, 0), (overview.Progress, overview.Project.ActualPercent, overview.UpcomingMilestones.Count));
        var hiddenAnswer = await c.Api.OkAsync(c.Api.PostAsync<AskResult>($"{Base(project.Id)}/ask", new { question = "Tiến độ hoàn thành bao nhiêu %?" }));
        Assert.Equal((ClientPortalEngine.AskProgress, 0), (hiddenAnswer.Intent, hiddenAnswer.Facts.Count));
        Assert.Contains("chưa công bố", hiddenAnswer.Answer);
        Assert.DoesNotContain("25", hiddenAnswer.Answer);
    }

    // ===================================================================================================== approvals
    [Fact]
    public async Task Approval_needs_the_approver_role_and_password_and_keeps_full_history_audit_events_and_notifications()
    {
        var admin = await f.LoginAsync();
        var adminId = (await admin.OkAsync(admin.GetAsync<Conbase.Application.Auth.MeResponse>("/api/auth/me"))).UserId;
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        await SettingsAsync(admin, project.Id);
        var drawing = await DocAsync(admin, project.Id, "Hồ sơ thiết kế kỹ thuật");
        var draft = await DocAsync(admin, project.Id, "Bản nháp chưa phát hành");
        var pub = await PublishAsync(admin, project.Id, "DOCUMENT", drawing.Id, "DESIGN");

        // no approver account yet → the contractor cannot submit
        Assert.Equal("NO_CLIENT_APPROVER", (await admin.PostAsync<ApprovalDto>($"{Admin(project.Id)}/approvals", new
        {
            requestType = "DESIGN", title = "Phê duyệt thiết kế kỹ thuật", publicationIds = new[] { pub.Id },
        })).Error!.Code);
        var approver = await ClientAsync(admin, project.Id);
        var viewer = await ClientAsync(admin, project.Id, "VIEWER");

        // only published documents can be put in front of the client
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ApprovalDto>($"{Admin(project.Id)}/approvals", new
        {
            requestType = "DESIGN", title = "x", publicationIds = new[] { draft.Id + 1_000_000 },
        })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ApprovalDto>($"{Admin(project.Id)}/approvals", new { requestType = "DESIGN", title = "x" })).Status);
        var ap = await admin.OkAsync(admin.PostAsync<ApprovalDto>($"{Admin(project.Id)}/approvals", new
        {
            requestType = "DESIGN", title = "Phê duyệt thiết kế kỹ thuật", description = "Kính đề nghị CĐT xem xét", dueDate = D(Today.AddDays(7)),
            publicationIds = new[] { pub.Id },
        }));
        Assert.Equal((ClientPortalValues.Pending, 1, 1), (ap.Header.Status, ap.Header.Round, ap.Header.Documents));
        Assert.Equal((pub.Id, (int?)1), (Assert.Single(ap.Items).PublicationId, ap.Items[0].VersionNo));
        var url = $"{Base(project.Id)}/approvals/{ap.Header.Id}/decision";

        // a VIEWER sees it but cannot decide
        Assert.Single(await viewer.Api.OkAsync(viewer.Api.GetAsync<IReadOnlyList<ApprovalListItem>>($"{Base(project.Id)}/approvals?status=PENDING")));
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.Api.PostAsync<ApprovalDto>(url, new { action = "APPROVE", password = ClientPassword })).Status);
        // validation: password and reason are required
        Assert.Equal(HttpStatusCode.BadRequest, (await approver.Api.PostAsync<ApprovalDto>(url, new { action = "APPROVE" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await approver.Api.PostAsync<ApprovalDto>(url, new { action = "REJECT", password = ClientPassword })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await approver.Api.PostAsync<ApprovalDto>(url, new { action = "SIGN", password = ClientPassword })).Status);
        // a wrong password is a failed sign-in and changes nothing
        var wrong = await approver.Api.PostAsync<ApprovalDto>(url, new { action = "APPROVE", password = "Sai#Mat-khau1" });
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "REAUTH_FAILED"), (wrong.Status, wrong.Error!.Code));
        await using (var db = f.OpenDb())
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT FailedLoginCount FROM core.AppUser WHERE Id = @UserId", new { approver.UserId }));
        Assert.Equal(ClientPortalValues.Pending, (await approver.Api.OkAsync(approver.Api.GetAsync<ApprovalDto>($"{Base(project.Id)}/approvals/{ap.Header.Id}"))).Header.Status);

        // request information → contractor resubmits → approve
        var needsInfo = await approver.Api.OkAsync(approver.Api.PostAsync<ApprovalDto>(url, new
        {
            action = "REQUEST_INFO", comment = "Bổ sung thuyết minh tính toán kết cấu", password = ClientPassword,
        }));
        Assert.Equal((ClientPortalValues.NeedsInfo, "Bổ sung thuyết minh tính toán kết cấu"), (needsInfo.Header.Status, needsInfo.DecisionComment));
        Assert.Equal("APPROVAL_NOT_PENDING", (await approver.Api.PostAsync<ApprovalDto>(url, new { action = "APPROVE", password = ClientPassword })).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ApprovalDto>($"{Admin(project.Id)}/approvals/{ap.Header.Id}/resubmit", new { comment = "" })).Status);
        var resubmitted = await admin.OkAsync(admin.PostAsync<ApprovalDto>($"{Admin(project.Id)}/approvals/{ap.Header.Id}/resubmit", new
        {
            comment = "Đã bổ sung thuyết minh", publicationIds = new[] { pub.Id },
        }));
        Assert.Equal((ClientPortalValues.Pending, 2), (resubmitted.Header.Status, resubmitted.Header.Round));
        var approved = await approver.Api.OkAsync(approver.Api.PostAsync<ApprovalDto>(url, new { action = "APPROVE", comment = "Đồng ý", password = ClientPassword }));
        Assert.Equal(ClientPortalValues.Approved, approved.Header.Status);
        Assert.EndsWith(approver.UserName, approved.Header.DecidedByName);
        Assert.Equal(["SUBMIT", "REQUEST_INFO", "RESUBMIT", "APPROVE"], approved.History.Select(h => h.Action).ToArray());
        Assert.All(approved.History.Where(h => h.Action is "REQUEST_INFO" or "APPROVE"), h => Assert.Equal(("CLIENT", true), (h.ActorSide, h.Reauthenticated)));
        Assert.All(approved.History.Where(h => h.Action is "SUBMIT" or "RESUBMIT"), h => Assert.Equal(("CONTRACTOR", false), (h.ActorSide, h.Reauthenticated)));
        Assert.Equal("APPROVAL_CLOSED", (await admin.PostAsync<ApprovalDto>($"{Admin(project.Id)}/approvals/{ap.Header.Id}/cancel", new { reason = "x" })).Error!.Code);

        await using (var db = f.OpenDb())
        {
            Assert.Equal(2, await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'cpt.Approval' AND EntityId = @Id AND Action IN (N'CLIENT_REQUEST_INFO', N'CLIENT_APPROVE')", new { ap.Header.Id }));
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'cpt.Approval' AND EntityId = @Id AND Action = N'CLIENT_REAUTH_FAILED'", new { ap.Header.Id }));
            Assert.Equal(2, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ai.BusinessEvent WHERE EventType = N'ClientPortal.ApprovalDecided' AND EntityId = @Id", new { ap.Header.Id }));
            // the project manager (contractor) is told about each decision; the client approvers about each submission
            Assert.Equal(2, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.Notification WHERE UserId = @adminId AND EntityName = N'cpt.Approval' AND EntityId = @Id", new { adminId, ap.Header.Id }));
            Assert.Equal(2, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.Notification WHERE UserId = @UserId AND EntityName = N'cpt.Approval' AND EntityId = @Id", new { approver.UserId, ap.Header.Id }));
            Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.Notification WHERE UserId = @UserId AND EntityName = N'cpt.Approval'", new { viewer.UserId }));
        }
        Assert.Contains((await approver.Api.OkAsync(approver.Api.GetAsync<Conbase.Shared.PagedResult<ActivityDto>>($"{Base(project.Id)}/activity"))).Items,
            a => a.Action == "APPROVAL_APPROVE" && a.TargetId == ap.Header.Id);

        // milestone confirmation is an approval: it records the client's confirmation, the internal milestone itself is not changed
        var mid = await MilestoneAsync(project.Id, "Hoàn thành phần thô", Today.AddDays(2));
        Assert.Contains(await admin.OkAsync(admin.GetAsync<IReadOnlyList<MilestoneDto>>($"{Admin(project.Id)}/milestones")), m => m.Id == mid);
        var conf = await admin.OkAsync(admin.PostAsync<ApprovalDto>($"{Admin(project.Id)}/approvals", new
        {
            requestType = "MILESTONE", title = "Xác nhận hoàn thành phần thô", milestoneId = mid,
        }));
        Assert.Equal("MILESTONE_PENDING", (await admin.PostAsync<ApprovalDto>($"{Admin(project.Id)}/approvals", new
        {
            requestType = "MILESTONE", title = "Lần 2", milestoneId = mid,
        })).Error!.Code);
        await approver.Api.OkAsync(approver.Api.PostAsync<ApprovalDto>($"{Base(project.Id)}/approvals/{conf.Header.Id}/decision", new { action = "APPROVE", password = ClientPassword }));
        var ms = (await approver.Api.OkAsync(approver.Api.GetAsync<IReadOnlyList<MilestoneDto>>($"{Base(project.Id)}/milestones"))).Single(m => m.Id == mid);
        Assert.Equal(("PLANNED", "APPROVED"), (ms.Status, ms.ConfirmationStatus));
        Assert.NotNull(ms.ConfirmedAt);

        // five wrong passwords lock the account exactly like the sign-in form
        var reject = await admin.OkAsync(admin.PostAsync<ApprovalDto>($"{Admin(project.Id)}/approvals", new
        {
            requestType = "SUBMITTAL", title = "Mẫu gạch ốp lát", publicationIds = new[] { pub.Id },
        }));
        var rurl = $"{Base(project.Id)}/approvals/{reject.Header.Id}/decision";
        for (var i = 0; i < 4; i++)
            Assert.Equal("REAUTH_FAILED", (await approver.Api.PostAsync<ApprovalDto>(rurl, new { action = "REJECT", comment = "Không đạt", password = "Sai#" + i })).Error!.Code);
        Assert.Equal("REAUTH_LOCKED", (await approver.Api.PostAsync<ApprovalDto>(rurl, new { action = "REJECT", comment = "Không đạt", password = ClientPassword })).Error!.Code);
        Assert.Equal(HttpStatusCode.Unauthorized, await f.CreateClient().PostAsJsonLogin(approver.UserName, ClientPassword));
        Assert.Equal(ClientPortalValues.Pending, (await viewer.Api.OkAsync(viewer.Api.GetAsync<ApprovalDto>($"{Base(project.Id)}/approvals/{reject.Header.Id}"))).Header.Status);
        var cancelled = await admin.OkAsync(admin.PostAsync<ApprovalDto>($"{Admin(project.Id)}/approvals/{reject.Header.Id}/cancel", new { reason = "Thay mẫu khác" }));
        Assert.Equal(ClientPortalValues.Cancelled, cancelled.Header.Status);
    }

    // ===================================================================================================== threads, client upload, reports
    [Fact]
    public async Task Reviewer_comments_and_sends_documents_and_published_reports_are_frozen_snapshots()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        await SettingsAsync(admin, project.Id);
        var c = await ClientAsync(admin, project.Id, "REVIEWER");
        var pub = await PublishAsync(admin, project.Id, "DOCUMENT", (await DocAsync(admin, project.Id, "Biên bản họp giao ban")).Id, "MINUTES");

        // feedback on a published document
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Api.PostAsync<ThreadDto>($"{Base(project.Id)}/threads", new
        {
            kind = "FEEDBACK", subject = "x", body = "y", targetType = "PUBLICATION", targetId = pub.Id + 1_000_000,
        })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Api.PostAsync<ThreadDto>($"{Base(project.Id)}/threads", new { kind = "FEEDBACK", subject = "", body = "y" })).Status);
        var t = await c.Api.OkAsync(c.Api.PostAsync<ThreadDto>($"{Base(project.Id)}/threads", new
        {
            kind = "CLARIFICATION", subject = "Làm rõ mục 3 biên bản", body = "Đề nghị làm rõ thời hạn hoàn thành tầng 5.", targetType = "PUBLICATION", targetId = pub.Id,
        }));
        Assert.Equal(("OPEN", "CLIENT", "Biên bản họp giao ban"), (t.Header.Status, t.Header.CreatedSide, t.Header.TargetLabel));
        var inbox = await admin.OkAsync(admin.GetAsync<IReadOnlyList<ThreadListItem>>($"{Admin(project.Id)}/threads?status=OPEN"));
        Assert.Contains(inbox, x => x.Id == t.Header.Id);
        var answered = await admin.OkAsync(admin.PostAsync<ThreadDto>($"{Admin(project.Id)}/threads/{t.Header.Id}/messages", new { body = "Thời hạn tầng 5 là 30/06." }));
        Assert.Equal(("ANSWERED", 2), (answered.Header.Status, answered.Messages.Count));
        var reopened = await c.Api.OkAsync(c.Api.PostAsync<ThreadDto>($"{Base(project.Id)}/threads/{t.Header.Id}/messages", new { body = "Cảm ơn, đã rõ." }));
        Assert.Equal(("OPEN", "CLIENT"), (reopened.Header.Status, reopened.Messages[^1].AuthorSide));
        Assert.Equal("CLOSED", (await c.Api.OkAsync(c.Api.PostAsync<ThreadDto>($"{Base(project.Id)}/threads/{t.Header.Id}/close", null))).Header.Status);
        Assert.Equal("THREAD_CLOSED", (await admin.PostAsync<ThreadDto>($"{Admin(project.Id)}/threads/{t.Header.Id}/messages", new { body = "x" })).Error!.Code);

        // the investor sends a document: it becomes a project document (INTERNAL, of the investor) and a CLIENT publication
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Pdf);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", "y-kien-cdt.pdf");
        form.Add(new StringContent("Ý kiến chất lượng hoàn thiện"), "title");
        form.Add(new StringContent("QUALITY"), "category");
        var sent = await c.Api.OkAsync(c.Api.SendFormAsync<ClientDocumentDto>($"{Base(project.Id)}/documents", form));
        Assert.Equal(("CLIENT", "QUALITY"), (sent.Origin, sent.Category));
        Assert.StartsWith("TLCDT-", sent.DocumentNo);
        var bad = new MultipartFormDataContent();
        var exe = new ByteArrayContent("MZ\x90\0"u8.ToArray());
        bad.Add(exe, "file", "virus.exe");
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Api.SendFormAsync<ClientDocumentDto>($"{Base(project.Id)}/documents", bad)).Status);
        var pubs = await admin.OkAsync(admin.GetAsync<Conbase.Shared.PagedResult<PublicationListItem>>($"{Admin(project.Id)}/publications?itemType=DOCUMENT"));
        Assert.Contains(pubs.Items, x => x.Id == sent.PublicationId && x.Origin == "CLIENT");
        await using (var db = f.OpenDb())
        {
            var row = await db.QuerySingleAsync<(long ProjectId, long PartnerId, string Confidentiality)>(
                "SELECT d.ProjectId, d.PartnerId, d.Confidentiality FROM doc.Document d WHERE d.DocumentNo = @DocumentNo", new { sent.DocumentNo });
            Assert.Equal((project.Id, project.InvestorPartnerId, "INTERNAL"), row);
        }

        // weekly report: drafts are invisible, the published one is frozen, a withdrawn one disappears
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ReportDto>($"{Admin(project.Id)}/reports", new
        {
            reportType = "WEEKLY", periodFrom = D(Today), periodTo = D(Today.AddDays(-1)), title = "x", summary = "y",
        })).Status);
        var report = await admin.OkAsync(admin.PostAsync<ReportDto>($"{Admin(project.Id)}/reports", new
        {
            reportType = "WEEKLY", periodFrom = D(Today.AddDays(-6)), periodTo = D(Today), title = "Báo cáo tuần", summary = "Thi công kết cấu tầng 3.",
            nextSteps = "Đổ bê tông sàn tầng 3.",
        }));
        Assert.StartsWith("BCCDT-", report.Header.ReportNo);
        Assert.Empty(await c.Api.OkAsync(c.Api.GetAsync<IReadOnlyList<ReportListItem>>($"{Base(project.Id)}/reports")));
        Assert.Equal(HttpStatusCode.NotFound, (await c.Api.GetAsync<ReportDto>($"{Base(project.Id)}/reports/{report.Header.Id}")).Status);
        await admin.OkAsync(admin.PostAsync<ReportDto>($"{Admin(project.Id)}/reports/{report.Header.Id}/publish", null));
        var seen = await c.Api.OkAsync(c.Api.GetAsync<ReportDto>($"{Base(project.Id)}/reports/{report.Header.Id}"));
        Assert.Equal(("PUBLISHED", "Thi công kết cấu tầng 3.", Today), (seen.Header.Status, seen.Summary, seen.Snapshot.AsOf));
        Assert.Equal("REPORT_NOT_DRAFT", (await admin.PutAsync<ReportDto>($"{Admin(project.Id)}/reports/{report.Header.Id}", new
        {
            reportType = "WEEKLY", periodFrom = D(Today.AddDays(-6)), periodTo = D(Today), title = "Sửa", summary = "Sửa",
        })).Error!.Code);
        await admin.OkAsync(admin.PostAsync<ReportDto>($"{Admin(project.Id)}/reports/{report.Header.Id}/withdraw", new { reason = "Số liệu sai" }));
        Assert.Equal(HttpStatusCode.NotFound, (await c.Api.GetAsync<ReportDto>($"{Base(project.Id)}/reports/{report.Header.Id}")).Status);

        await using var check = f.OpenDb();
        Assert.Equal(2, await check.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ai.BusinessEvent WHERE EventType = N'ClientPortal.FeedbackReceived' AND EntityId = @Id", new { t.Header.Id }));
        Assert.True(await check.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE Action IN (N'CLIENT_THREAD', N'CLIENT_REPLY', N'CLIENT_CLOSE_THREAD', N'CLIENT_UPLOAD', N'CLIENT_SUBMIT_DOCUMENT') AND UserId = @UserId",
            new { c.UserId }) >= 5);
    }

    // ===================================================================================================== finance (revenue side only)
    [Fact]
    public async Task Finance_shows_only_the_investors_revenue_contract_claims_and_receipts_when_both_setting_and_account_allow_it()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var a2 = boq.Items.Single(i => i.ItemNo == "A.2");
        var contract = await Fin.ContractAsync(admin, director, "INVESTOR", project.Id, project.InvestorPartnerId, [(a2.Id, 20m, 1_500_000m)], 10m, 0m, 0m);
        var acc = await Fin.ApprovedAcceptanceAsync(admin, director, "INVESTOR", project.Id, contract.Id, a2.Id, 20m);
        var claim = await admin.OkAsync(admin.PostAsync<ClaimDetail>("/api/payment-claims", new { contractId = contract.Id, acceptanceIds = new[] { acc.Id } }));
        claim = await admin.OkAsync(admin.PostAsync<ClaimDetail>($"/api/payment-claims/{claim.Id}/submit", null));
        await Commercial.ApproveAsync(director, claim.WorkflowInstanceId!.Value);
        await accountant.OkAsync(accountant.PostAsync<ClaimDetail>($"/api/payment-claims/{claim.Id}/certify", new { certifiedAmount = 33_000_000m }));

        await SettingsAsync(admin, project.Id, finance: true);
        var cfo = await ClientAsync(admin, project.Id, "VIEWER", finance: true);
        var site = await ClientAsync(admin, project.Id, "VIEWER");

        var fin = await cfo.Api.OkAsync(cfo.Api.GetAsync<FinanceDto>($"{Base(project.Id)}/finance"));
        Assert.Equal(contract.ContractNo, Assert.Single(fin.Contracts).ContractNo);
        var cl = Assert.Single(fin.Claims);
        Assert.Equal(("CERTIFIED", (decimal?)33_000_000m, 33_000_000m), (cl.Status, cl.CertifiedAmount, cl.Invoiced));
        Assert.Equal((33_000_000m, 33_000_000m, 0m, 33_000_000m), (fin.CertifiedTotal, fin.InvoicedTotal, fin.ReceivedTotal, fin.OutstandingTotal));
        Assert.Equal((decimal?)30_000_000m, Assert.Single(await cfo.Api.OkAsync(cfo.Api.GetAsync<IReadOnlyList<AcceptanceDto>>($"{Base(project.Id)}/acceptances"))).Amount);
        Assert.NotNull((await cfo.Api.OkAsync(cfo.Api.GetAsync<ClientOverview>($"{Base(project.Id)}/overview"))).Finance);
        var acceptAsk = await cfo.Api.OkAsync(cfo.Api.PostAsync<AskResult>($"{Base(project.Id)}/ask", new { question = "Những nghiệm thu nào đã hoàn tất?" }));
        Assert.Equal(ClientPortalEngine.AskAcceptances, acceptAsk.Intent);
        Assert.Contains(acceptAsk.Facts, x => x.StartsWith(acc.AcceptanceNo));

        // an account without the finance right sees acceptances without amounts and no finance at all
        Assert.Equal(HttpStatusCode.Forbidden, (await site.Api.GetAsync<FinanceDto>($"{Base(project.Id)}/finance")).Status);
        Assert.Null(Assert.Single(await site.Api.OkAsync(site.Api.GetAsync<IReadOnlyList<AcceptanceDto>>($"{Base(project.Id)}/acceptances"))).Amount);
        Assert.Null((await site.Api.OkAsync(site.Api.GetAsync<ClientOverview>($"{Base(project.Id)}/overview"))).Finance);
        // and when the contractor turns the section off, nobody sees it
        await SettingsAsync(admin, project.Id, finance: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await cfo.Api.GetAsync<FinanceDto>($"{Base(project.Id)}/finance")).Status);
    }

    // ===================================================================================================== contractor-side permissions
    [Fact]
    public async Task Contractor_side_needs_cpt_permissions_and_project_scope()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        var engUser = await TestData.CreateUserAsync(f, admin, "engp", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        var pmUser = await TestData.CreateUserAsync(f, admin, "pmp", [("PROJECT_MANAGER", "PROJECT", project.Id)]);
        var pm = await f.LoginAsync(pmUser.UserName, TestData.Password);

        // engineer: can view the portal of its project, cannot manage or publish
        Assert.Equal(HttpStatusCode.OK, (await eng.GetAsync<PortalAdminDto>(Admin(project.Id))).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PutAsync<PortalAdminDto>($"{Admin(project.Id)}/settings", new { isEnabled = true })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<PublicationListItem>($"{Admin(project.Id)}/publications", new { itemType = "DOCUMENT", sourceId = 1 })).Status);
        // project manager: manages its own project, another project is 404
        await pm.OkAsync(pm.PutAsync<PortalAdminDto>($"{Admin(project.Id)}/settings", new { isEnabled = true, showProgress = true }));
        Assert.Equal(HttpStatusCode.NotFound, (await pm.GetAsync<PortalAdminDto>(Admin(other.Id))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await pm.PutAsync<PortalAdminDto>($"{Admin(other.Id)}/settings", new { isEnabled = true })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await pm.GetAsync<IReadOnlyList<MilestoneDto>>($"{Admin(other.Id)}/milestones")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await pm.PostAsync<ClientUserCreated>($"{Admin(project.Id)}/users", new
        {
            userName = TestData.Unique("cdtpm").ToLowerInvariant(), fullName = "Ban QLDA", email = TestData.Unique("q").ToLowerInvariant() + "@cdt.test", accessRole = "BOSS",
        })).Status);
        Assert.Equal("DUPLICATE_USER", (await pm.PostAsync<ClientUserCreated>($"{Admin(project.Id)}/users", new
        {
            userName = engUser.UserName, fullName = "Trùng", email = "dup@cdt.test", accessRole = "VIEWER",
        })).Error!.Code);
        var reset = await pm.PostAsync<PasswordResetResult>($"{Admin(project.Id)}/users/{engUser.Id}/reset-password", null);
        Assert.Equal(HttpStatusCode.NotFound, reset.Status); // internal accounts are never handled here
    }
}

internal static class ClientPortalTestExtensions
{
    /// <summary>Plain sign-in attempt that returns only the status (used to show a locked account cannot sign in).</summary>
    public static async Task<HttpStatusCode> PostAsJsonLogin(this HttpClient http, string user, string password)
    {
        using var res = await http.PostAsync("/api/auth/login",
            System.Net.Http.Json.JsonContent.Create(new { tenantCode = "T1", userName = user, password }));
        return res.StatusCode;
    }
}
