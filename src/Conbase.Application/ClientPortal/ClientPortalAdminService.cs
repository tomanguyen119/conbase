using System.Text.Json;
using System.Text.RegularExpressions;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.ClientPortal;

/// <summary>
/// Contractor side of the client portal (internal users, project-scoped): turn the portal on for a project, choose the live sections, create the
/// investor's accounts and grant / revoke project access, publish content (the publication layer the client reads), write weekly / monthly reports,
/// answer threads and submit packages for the client's decision. Every call checks the cpt.* permission AND the user's project data scope.
/// </summary>
public sealed partial class ClientPortalAdminService(IClientPortalRepository repo, IAuthorizationService authz, ICurrentUser me, IClock clock, IDbSession db,
    IAuditService audit, INumberingService numbering, INotificationService notifications, IAdminRepository users, IPasswordHasher hasher)
{
    [GeneratedRegex("^[a-zA-Z0-9_.@-]{3,100}$")] private static partial Regex UserNameRegex();

    /// <summary>Document categories that are never offered for publication: tender strategy, supplier and subcontractor files.</summary>
    internal static readonly string[] NeverPublishedDocumentCategories = ["TENDER", "SUPPLIER", "SUBCONTRACTOR"];

    private async Task<PortalProjectRow> ProjectAsync(long projectId, string permission)
    {
        await authz.EnsureProjectAccessAsync(projectId, permission);
        return await repo.ProjectAsync(me.TenantId, projectId) ?? throw new NotFoundException("Dự án", projectId);
    }

    // ------------------------------------------------------------------ settings & accounts
    public async Task<PortalAdminDto> GetAsync(long projectId)
    {
        var p = await ProjectAsync(projectId, Permissions.ClientPortal.View);
        var setting = await repo.SettingAsync(projectId) ?? new PortalSettingDto(false, true, true, true, false, null, null, null);
        var accesses = await repo.AccessesAsync(projectId);
        var orgUsers = p.InvestorPartnerId is { } inv ? await repo.OrganizationUsersAsync(me.TenantId, inv) : [];
        var counts = (await repo.ClientCountsAsync(me.TenantId, [projectId])).FirstOrDefault();
        var publications = (int)(await repo.PublicationsAsync(projectId, new PublicationQuery { Status = "ACTIVE", PageSize = 1 })).Total;
        return new PortalAdminDto(p.Id, p.ProjectCode, p.ProjectName, p.InvestorPartnerId, p.InvestorName, setting, accesses, orgUsers, publications,
            counts.PendingApprovals, counts.OpenThreads);
    }

    public async Task<PortalAdminDto> SaveSettingAsync(long projectId, SettingInput input)
    {
        var p = await ProjectAsync(projectId, Permissions.ClientPortal.Manage);
        var clean = input with { WelcomeNote = AdminService.Optional(input.WelcomeNote, "welcomeNote", 1000) };
        if (clean.IsEnabled && p.Status == "CANCELLED") throw new BusinessRuleException("PROJECT_CANCELLED", "Dự án đã hủy, không thể mở cổng chủ đầu tư.");
        var before = await repo.SettingAsync(projectId);
        await db.InTransactionAsync(async () =>
        {
            await repo.UpsertSettingAsync(me.TenantId, p.CompanyId, projectId, clean, me.UserId);
            await audit.WriteAsync("CPT_SETTING", "cpt.ProjectSetting", projectId, before, clean);
            await LogAsync(projectId, "SETTING", "PROJECT", projectId, clean.IsEnabled ? "Bật cổng" : "Tắt cổng");
        });
        return await GetAsync(projectId);
    }

    /// <summary>Creates an account of the project's investor (UserType CLIENT, temporary password that must be changed) and grants it this project.</summary>
    public async Task<ClientUserCreated> CreateClientUserAsync(long projectId, CreateClientUserInput input)
    {
        var p = await ProjectAsync(projectId, Permissions.ClientPortal.Manage);
        var investor = p.InvestorPartnerId ?? throw new BusinessRuleException("NO_INVESTOR", "Dự án chưa có chủ đầu tư.");
        var userName = (input.UserName ?? "").Trim();
        if (!UserNameRegex().IsMatch(userName)) throw ValidationException.For("userName", "Tên đăng nhập 3–100 ký tự (chữ, số, _ . @ -).");
        var email = AdminService.Email(input.Email, "email", true)!;
        var fullName = AdminService.Required(input.FullName, "fullName", 150);
        var phone = AdminService.Optional(input.Phone, "phone", 30);
        var role = Role(input.AccessRole);
        Validity(clock.Today, input.ValidTo);
        if (await users.UserNameOrEmailExistsAsync(me.TenantId, userName, email.ToUpperInvariant(), null))
            throw new ConflictException("Tên đăng nhập hoặc email đã tồn tại.", "DUPLICATE_USER");

        var password = Vendors.VendorService.GenerateTemporaryPassword();
        var (userId, accessId) = await db.InTransactionAsync(async () =>
        {
            var account = new CreateUserInput(userName, fullName, email, phone, password, ClientPortalValues.UserType, investor, null, null, [p.CompanyId]);
            var uid = await users.InsertUserAsync(me.TenantId, account, hasher.Hash(password), me.UserId);
            await users.SetUserCompaniesAsync(me.TenantId, uid, [p.CompanyId]);
            var aid = await repo.InsertAccessAsync(me.TenantId, p.CompanyId, projectId, uid, investor, role, input.CanViewFinance, null, input.ValidTo, me.UserId);
            await audit.WriteAsync("CPT_CREATE_CLIENT_USER", "core.AppUser", uid, null, new { userName, email, partnerId = investor, projectId, role, input.CanViewFinance });
            await LogAsync(projectId, "CLIENT_USER_CREATE", "USER", uid, userName);
            return (uid, aid);
        });
        return new ClientUserCreated(userId, userName, password, (await repo.AccessAsync(projectId, accessId))!);
    }

    /// <summary>Grants an existing investor account access to this project. The account must belong to THIS project's investor organization.</summary>
    public async Task<AccessDto> GrantAccessAsync(long projectId, GrantAccessInput input)
    {
        var p = await ProjectAsync(projectId, Permissions.ClientPortal.Manage);
        var role = Role(input.AccessRole);
        var userId = input.UserId ?? throw ValidationException.For("userId", "Chọn tài khoản chủ đầu tư.");
        if (input.ValidFrom is { } f && input.ValidTo is { } t && t < f) throw ValidationException.For("validTo", "Ngày hết hạn phải sau ngày bắt đầu.");
        var user = await repo.UserAsync(me.TenantId, userId) ?? throw new NotFoundException("Tài khoản", userId);
        if (user.UserType != ClientPortalValues.UserType) throw new BusinessRuleException("NOT_CLIENT_USER", "Chỉ cấp quyền cổng cho tài khoản chủ đầu tư.");
        if (user.PartnerId != p.InvestorPartnerId)
            throw new BusinessRuleException("CLIENT_PARTNER_MISMATCH", "Tài khoản thuộc tổ chức khác chủ đầu tư của dự án này.");
        if (user.Status != "ACTIVE") throw new BusinessRuleException("USER_INACTIVE", "Tài khoản đã ngừng hoạt động.");
        if (await repo.HasActiveAccessAsync(projectId, userId)) throw new ConflictException("Tài khoản đã có quyền truy cập dự án.", "ACCESS_EXISTS");

        var id = await db.InTransactionAsync(async () =>
        {
            await repo.EnsureUserCompanyAsync(userId, p.CompanyId);
            var aid = await repo.InsertAccessAsync(me.TenantId, p.CompanyId, projectId, userId, user.PartnerId!.Value, role, input.CanViewFinance,
                input.ValidFrom, input.ValidTo, me.UserId);
            await audit.WriteAsync("CPT_GRANT", "cpt.ProjectAccess", aid, null, new { projectId, userId, role, input.CanViewFinance, input.ValidFrom, input.ValidTo });
            await LogAsync(projectId, "ACCESS_GRANT", "USER", userId, user.UserName);
            return aid;
        });
        return (await repo.AccessAsync(projectId, id))!;
    }

    public async Task<AccessDto> UpdateAccessAsync(long projectId, long accessId, UpdateAccessInput input)
    {
        await ProjectAsync(projectId, Permissions.ClientPortal.Manage);
        var role = Role(input.AccessRole);
        if (input.ValidFrom is { } f && input.ValidTo is { } t && t < f) throw ValidationException.For("validTo", "Ngày hết hạn phải sau ngày bắt đầu.");
        var current = await repo.AccessAsync(projectId, accessId) ?? throw new NotFoundException("Quyền truy cập", accessId);
        if (current.Status != "ACTIVE") throw new BusinessRuleException("ACCESS_REVOKED", "Quyền truy cập đã bị thu hồi.");
        await db.InTransactionAsync(async () =>
        {
            await repo.UpdateAccessAsync(accessId, role, input.CanViewFinance, input.ValidFrom, input.ValidTo);
            await audit.WriteAsync("CPT_UPDATE_ACCESS", "cpt.ProjectAccess", accessId,
                new { current.AccessRole, current.CanViewFinance, current.ValidFrom, current.ValidTo }, new { role, input.CanViewFinance, input.ValidFrom, input.ValidTo });
            await LogAsync(projectId, "ACCESS_UPDATE", "USER", current.UserId, $"{current.UserName}: {role}");
        });
        return (await repo.AccessAsync(projectId, accessId))!;
    }

    public async Task<AccessDto> RevokeAccessAsync(long projectId, long accessId, PortalReasonInput input)
    {
        await ProjectAsync(projectId, Permissions.ClientPortal.Manage);
        var reason = AdminService.Required(input.Reason, "reason", 500);
        var current = await repo.AccessAsync(projectId, accessId) ?? throw new NotFoundException("Quyền truy cập", accessId);
        if (current.Status != "ACTIVE") return current;
        await db.InTransactionAsync(async () =>
        {
            await repo.RevokeAccessAsync(accessId, reason, me.UserId);
            await audit.WriteAsync("CPT_REVOKE", "cpt.ProjectAccess", accessId, new { current.Status }, new { Status = "REVOKED", reason });
            await LogAsync(projectId, "ACCESS_REVOKE", "USER", current.UserId, current.UserName);
        });
        return (await repo.AccessAsync(projectId, accessId))!;
    }

    /// <summary>New temporary password for an investor account that has (or had) access to this project; it must be changed at next sign-in.</summary>
    public async Task<PasswordResetResult> ResetPasswordAsync(long projectId, long userId)
    {
        var user = await ClientUserOfProjectAsync(projectId, userId);
        var password = Vendors.VendorService.GenerateTemporaryPassword();
        await db.InTransactionAsync(async () =>
        {
            await users.SetPasswordAsync(me.TenantId, userId, hasher.Hash(password), true, me.UserId);
            await audit.WriteAsync("CPT_RESET_PASSWORD", "core.AppUser", userId, null, new { projectId });
            await LogAsync(projectId, "CLIENT_USER_RESET_PASSWORD", "USER", userId, user.UserName);
        });
        return new PasswordResetResult(userId, user.UserName, password);
    }

    /// <summary>Deactivates an investor account (all its project accesses are revoked). Its history stays.</summary>
    public async Task<PortalAdminDto> DeactivateUserAsync(long projectId, long userId, PortalReasonInput input)
    {
        var reason = AdminService.Required(input.Reason, "reason", 500);
        var user = await ClientUserOfProjectAsync(projectId, userId);
        await db.InTransactionAsync(async () =>
        {
            await repo.SetUserStatusAsync(me.TenantId, userId, "INACTIVE", me.UserId);
            await repo.RevokeAllAccessAsync(me.TenantId, userId, reason, me.UserId);
            await audit.WriteAsync("CPT_DEACTIVATE_CLIENT_USER", "core.AppUser", userId, new { user.Status }, new { Status = "INACTIVE", reason });
            await LogAsync(projectId, "CLIENT_USER_DEACTIVATE", "USER", userId, user.UserName);
        });
        return await GetAsync(projectId);
    }

    private async Task<(long Id, long? PartnerId, string UserType, string Status, string UserName)> ClientUserOfProjectAsync(long projectId, long userId)
    {
        var p = await ProjectAsync(projectId, Permissions.ClientPortal.Manage);
        var user = await repo.UserAsync(me.TenantId, userId);
        if (user is null || user.Value.UserType != ClientPortalValues.UserType || user.Value.PartnerId != p.InvestorPartnerId
            || !(await repo.AccessesAsync(projectId)).Any(a => a.UserId == userId))
            throw new NotFoundException("Tài khoản chủ đầu tư", userId);
        return user.Value;
    }

    private static string Role(string? role) =>
        role is not null && ClientPortalValues.Roles.ContainsKey(role) ? role : throw ValidationException.For("accessRole", "Vai trò không hợp lệ.");

    private static void Validity(DateOnly today, DateOnly? validTo)
    {
        if (validTo is { } t && t < today) throw ValidationException.For("validTo", "Ngày hết hạn phải từ hôm nay trở đi.");
    }

    // ------------------------------------------------------------------ publications
    public async Task<PagedResult<PublicationListItem>> PublicationsAsync(long projectId, PublicationQuery q)
    {
        await ProjectAsync(projectId, Permissions.ClientPortal.View);
        if (q.ItemType is not null && !ClientPortalValues.ItemTypes.Contains(q.ItemType)) throw ValidationException.For("itemType", "Loại nội dung không hợp lệ.");
        if (q.Status is not null && q.Status is not ("ACTIVE" or "WITHDRAWN")) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        return await repo.PublicationsAsync(projectId, q);
    }

    /// <summary>What can still be published: project documents that are not confidential/restricted and not tender / supplier files, site photos,
    /// field issues, BIM models with a processed version – minus what is already published.</summary>
    public async Task<IReadOnlyList<CandidateDto>> CandidatesAsync(long projectId, string? itemType, string? search)
    {
        await ProjectAsync(projectId, Permissions.ClientPortal.Publish);
        var type = itemType ?? ClientPortalValues.Document;
        if (!ClientPortalValues.ItemTypes.Contains(type)) throw ValidationException.For("itemType", "Loại nội dung không hợp lệ.");
        return await repo.CandidatesAsync(me.TenantId, projectId, type, AdminService.Optional(search, "search", 100));
    }

    public async Task<PublicationListItem> PublishAsync(long projectId, PublishInput input)
    {
        var p = await ProjectAsync(projectId, Permissions.ClientPortal.Publish);
        var type = input.ItemType ?? throw ValidationException.For("itemType", "Chọn loại nội dung.");
        if (!ClientPortalValues.ItemTypes.Contains(type)) throw ValidationException.For("itemType", "Loại nội dung không hợp lệ.");
        var sourceId = input.SourceId ?? throw ValidationException.For("sourceId", "Chọn nội dung cần công bố.");
        var category = type switch
        {
            ClientPortalValues.Photo => "PHOTO",
            ClientPortalValues.FieldIssue => "ISSUE",
            ClientPortalValues.BimModel => "BIM",
            _ => input.Category is not null && ClientPortalValues.DocumentCategories.ContainsKey(input.Category)
                ? input.Category : throw ValidationException.For("category", "Chọn nhóm tài liệu."),
        };
        var note = AdminService.Optional(input.Note, "note", 1000);
        var source = await repo.SourceAsync(me.TenantId, projectId, type, sourceId);
        // A source that is not of this project, is confidential / restricted, tender / supplier material or not processed is simply "not found".
        if (!source.Exists) throw ValidationException.For("sourceId", "Nội dung không tồn tại, không thuộc dự án hoặc không được phép công bố.");
        if (await repo.SourcePublishedAsync(projectId, type, sourceId)) throw new ConflictException("Nội dung đã được công bố.", "ALREADY_PUBLISHED");
        var title = AdminService.Optional(input.Title, "title", 255) ?? source.Title;
        if (title.Length > 255) title = title[..255];

        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertPublicationAsync(me.TenantId, p.CompanyId, projectId, type, ClientPortalValues.Contractor, sourceId, source.BimVersionId,
                category, title, note, me.UserId);
            if (type == ClientPortalValues.Document) await repo.InsertPublicationVersionAsync(me.TenantId, newId, source.CurrentVersion ?? 1, note, me.UserId);
            await audit.WriteAsync("CPT_PUBLISH", "cpt.Publication", newId, null, new { projectId, type, sourceId, category, title, version = source.CurrentVersion });
            await LogAsync(projectId, "PUBLISH", "PUBLICATION", newId, title);
            return newId;
        });
        await NotifyClientsAsync(projectId, null, $"Nhà thầu công bố: {title}", p.ProjectName, "cpt.Publication", id);
        return (await repo.PublicationAsync(projectId, id))!;
    }

    /// <summary>Publishes the document's current version (a newer version uploaded in the document module) to the client.</summary>
    public async Task<PublicationListItem> PublishVersionAsync(long projectId, long publicationId, PublishVersionInput input)
    {
        var p = await ProjectAsync(projectId, Permissions.ClientPortal.Publish);
        var note = AdminService.Optional(input.Note, "note", 500);
        var pub = await repo.PublicationAsync(projectId, publicationId) ?? throw new NotFoundException("Nội dung công bố", publicationId);
        if (pub.Status != "ACTIVE") throw new BusinessRuleException("PUBLICATION_WITHDRAWN", "Nội dung đã bị thu hồi.");
        if (pub.ItemType != ClientPortalValues.Document) throw new BusinessRuleException("NOT_A_DOCUMENT", "Chỉ tài liệu mới có phiên bản.");
        var source = await repo.SourceAsync(me.TenantId, projectId, pub.ItemType, pub.SourceId);
        if (!source.Exists) throw new BusinessRuleException("SOURCE_NOT_PUBLISHABLE", "Tài liệu gốc không còn được phép công bố (đổi mức bảo mật hoặc đã lưu trữ).");
        var latest = await repo.LatestPublishedVersionAsync(publicationId) ?? 0;
        if ((source.CurrentVersion ?? 0) <= latest)
            throw new BusinessRuleException("NO_NEW_VERSION", $"Phiên bản {latest} là phiên bản mới nhất của tài liệu – hãy tải phiên bản mới trong module Tài liệu trước.");
        await db.InTransactionAsync(async () =>
        {
            await repo.InsertPublicationVersionAsync(me.TenantId, publicationId, source.CurrentVersion!.Value, note, me.UserId);
            await audit.WriteAsync("CPT_PUBLISH_VERSION", "cpt.Publication", publicationId, new { version = latest }, new { version = source.CurrentVersion, note });
            await LogAsync(projectId, "PUBLISH_VERSION", "PUBLICATION", publicationId, $"{pub.Title} v{source.CurrentVersion}");
        });
        await NotifyClientsAsync(projectId, null, $"Phiên bản mới: {pub.Title} (v{source.CurrentVersion})", p.ProjectName, "cpt.Publication", publicationId);
        return (await repo.PublicationAsync(projectId, publicationId))!;
    }

    public async Task<PublicationListItem> WithdrawAsync(long projectId, long publicationId, PortalReasonInput input)
    {
        await ProjectAsync(projectId, Permissions.ClientPortal.Publish);
        var reason = AdminService.Required(input.Reason, "reason", 500);
        await db.InTransactionAsync(async () =>
        {
            var pub = await repo.PublicationForUpdateAsync(projectId, publicationId) ?? throw new NotFoundException("Nội dung công bố", publicationId);
            if (pub.Status != "ACTIVE") throw new BusinessRuleException("PUBLICATION_WITHDRAWN", "Nội dung đã bị thu hồi.");
            await repo.WithdrawPublicationAsync(publicationId, reason, me.UserId);
            await audit.WriteAsync("CPT_WITHDRAW", "cpt.Publication", publicationId, new { pub.Status }, new { Status = "WITHDRAWN", reason });
            await LogAsync(projectId, "WITHDRAW", "PUBLICATION", publicationId, reason);
        });
        return (await repo.PublicationAsync(projectId, publicationId))!;
    }

    /// <summary>Project milestones the contractor may ask the investor to confirm (MILESTONE approval requests).</summary>
    public async Task<IReadOnlyList<MilestoneDto>> MilestonesAsync(long projectId)
    {
        await ProjectAsync(projectId, Permissions.ClientPortal.View);
        return (await repo.MilestonesAsync(projectId)).Select(ClientPortalService.Milestone).ToList();
    }

    // ------------------------------------------------------------------ reports
    public async Task<IReadOnlyList<ReportListItem>> ReportsAsync(long projectId)
    {
        await ProjectAsync(projectId, Permissions.ClientPortal.View);
        return await repo.ReportsAsync(projectId, false);
    }

    public async Task<ReportDto> ReportAsync(long projectId, long id)
    {
        await ProjectAsync(projectId, Permissions.ClientPortal.View);
        var r = await repo.ReportAsync(projectId, id) ?? throw new NotFoundException("Báo cáo", id);
        return new ReportDto(r.Header, r.Summary, r.NextSteps, JsonSerializer.Deserialize<ReportSnapshot>(r.Snapshot, ClientPortalService.Json)!);
    }

    public async Task<ReportDto> CreateReportAsync(long projectId, ReportInput input)
    {
        var p = await ProjectAsync(projectId, Permissions.ClientPortal.Publish);
        var clean = CleanReport(input);
        var snapshot = await SnapshotAsync(p, clean.PeriodFrom!.Value, clean.PeriodTo!.Value);
        var id = await db.InTransactionAsync(async () =>
        {
            var no = await numbering.NextAsync("CPT_REPORT", "BCCDT");
            var newId = await repo.InsertReportAsync(me.TenantId, p.CompanyId, projectId, no, clean, snapshot, me.UserId);
            await audit.WriteAsync("CPT_REPORT_CREATE", "cpt.Report", newId, null, new { no, clean.ReportType, clean.PeriodFrom, clean.PeriodTo, clean.Title });
            await LogAsync(projectId, "REPORT_CREATE", "REPORT", newId, no);
            return newId;
        });
        return await ReportAsync(projectId, id);
    }

    public async Task<ReportDto> UpdateReportAsync(long projectId, long id, ReportInput input)
    {
        var p = await ProjectAsync(projectId, Permissions.ClientPortal.Publish);
        var current = await repo.ReportAsync(projectId, id) ?? throw new NotFoundException("Báo cáo", id);
        if (current.Header.Status != "DRAFT") throw new BusinessRuleException("REPORT_NOT_DRAFT", "Chỉ sửa được báo cáo nháp.");
        var clean = CleanReport(input);
        var snapshot = await SnapshotAsync(p, clean.PeriodFrom!.Value, clean.PeriodTo!.Value);
        await db.InTransactionAsync(async () =>
        {
            await repo.UpdateReportAsync(id, clean, snapshot, me.UserId);
            await audit.WriteAsync("CPT_REPORT_UPDATE", "cpt.Report", id, new { current.Header.Title }, new { clean.Title, clean.PeriodFrom, clean.PeriodTo });
        });
        return await ReportAsync(projectId, id);
    }

    /// <summary>Publishing re-takes the snapshot so the client sees the figures as of the publication day; afterwards the report is frozen.</summary>
    public async Task<ReportDto> PublishReportAsync(long projectId, long id)
    {
        var p = await ProjectAsync(projectId, Permissions.ClientPortal.Publish);
        var current = await repo.ReportAsync(projectId, id) ?? throw new NotFoundException("Báo cáo", id);
        if (current.Header.Status != "DRAFT") throw new BusinessRuleException("REPORT_NOT_DRAFT", "Báo cáo đã công bố hoặc đã thu hồi.");
        var input = new ReportInput(current.Header.ReportType, current.Header.PeriodFrom, current.Header.PeriodTo, current.Header.Title, current.Summary, current.NextSteps);
        var snapshot = await SnapshotAsync(p, current.Header.PeriodFrom, current.Header.PeriodTo);
        await db.InTransactionAsync(async () =>
        {
            await repo.UpdateReportAsync(id, input, snapshot, me.UserId);
            await repo.PublishReportAsync(id, me.UserId);
            await audit.WriteAsync("CPT_REPORT_PUBLISH", "cpt.Report", id, new { Status = "DRAFT" }, new { Status = "PUBLISHED" });
            await LogAsync(projectId, "REPORT_PUBLISH", "REPORT", id, current.Header.ReportNo);
        });
        await NotifyClientsAsync(projectId, null, $"Báo cáo mới: {current.Header.Title}", p.ProjectName, "cpt.Report", id);
        return await ReportAsync(projectId, id);
    }

    public async Task<ReportDto> WithdrawReportAsync(long projectId, long id, PortalReasonInput input)
    {
        await ProjectAsync(projectId, Permissions.ClientPortal.Publish);
        var reason = AdminService.Required(input.Reason, "reason", 500);
        var current = await repo.ReportAsync(projectId, id) ?? throw new NotFoundException("Báo cáo", id);
        if (current.Header.Status != "PUBLISHED") throw new BusinessRuleException("REPORT_NOT_PUBLISHED", "Chỉ thu hồi được báo cáo đã công bố.");
        await db.InTransactionAsync(async () =>
        {
            await repo.WithdrawReportAsync(id, reason, me.UserId);
            await audit.WriteAsync("CPT_REPORT_WITHDRAW", "cpt.Report", id, new { Status = "PUBLISHED" }, new { Status = "WITHDRAWN", reason });
            await LogAsync(projectId, "REPORT_WITHDRAW", "REPORT", id, reason);
        });
        return await ReportAsync(projectId, id);
    }

    private ReportInput CleanReport(ReportInput i)
    {
        var type = i.ReportType is "WEEKLY" or "MONTHLY" ? i.ReportType : throw ValidationException.For("reportType", "Chọn báo cáo tuần hoặc tháng.");
        var from = i.PeriodFrom ?? throw ValidationException.For("periodFrom", "Chọn kỳ báo cáo.");
        var to = i.PeriodTo ?? throw ValidationException.For("periodTo", "Chọn kỳ báo cáo.");
        if (to < from) throw ValidationException.For("periodTo", "Đến ngày phải sau từ ngày.");
        if ((to.DayNumber - from.DayNumber) > (type == "WEEKLY" ? 13 : 62)) throw ValidationException.For("periodTo", "Kỳ báo cáo quá dài so với loại báo cáo.");
        if (from > clock.Today) throw ValidationException.For("periodFrom", "Kỳ báo cáo chưa bắt đầu.");
        return new ReportInput(type, from, to, AdminService.Required(i.Title, "title", 255), AdminService.Required(i.Summary, "summary", 4000),
            AdminService.Optional(i.NextSteps, "nextSteps", 2000));
    }

    /// <summary>Report figures come only from what the client may see: confirmed progress, milestones, investor acceptances, published issues/photos.</summary>
    private async Task<string> SnapshotAsync(PortalProjectRow p, DateOnly from, DateOnly to)
    {
        var today = clock.Today;
        var progress = ClientPortalEngine.Progress(await repo.WbsAsync(p.Id), p.ProgressPercent, today);
        var milestones = (await repo.MilestonesAsync(p.Id))
            .Where(m => m.PlannedDate is { } d && d >= from && d <= to.AddDays(14) || m.ActualDate is { } a && a >= from && a <= to)
            .Select(ClientPortalService.Milestone).ToList();
        var acceptances = p.InvestorPartnerId is { } inv ? await repo.InvestorAcceptancesAsync(p.Id, inv) : [];
        var issues = await repo.PublishedIssuesAsync(p.Id);
        var photos = await repo.PublishedPhotosAsync(p.Id, from, to);
        var decided = (await repo.ApprovalsAsync(p.Id, null)).Count(x => x.DecidedAt is { } d && DateOnly.FromDateTime(d) >= from && DateOnly.FromDateTime(d) <= to);
        var snapshot = new ReportSnapshot(today, progress.Summary.ActualPercent, progress.Summary.PlannedPercent,
            progress.Items.Where(x => x.ParentId is null).Take(20).ToList(), progress.Delayed.Take(10).ToList(), milestones,
            acceptances.Count(x => x.Status == "APPROVED"), issues.Count(x => ClientPortalService.IsOpenIssue(x.Status)),
            issues.Count(x => x.Status is "RESOLVED" or "VERIFIED"), photos.Select(x => x.PublicationId).Take(24).ToList(), decided);
        return JsonSerializer.Serialize(snapshot, ClientPortalService.Json);
    }

    // ------------------------------------------------------------------ threads
    public async Task<IReadOnlyList<ThreadListItem>> ThreadsAsync(long projectId, string? status)
    {
        await ProjectAsync(projectId, Permissions.ClientPortal.View);
        if (status is not null && status is not ("OPEN" or "ANSWERED" or "CLOSED")) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        return await repo.ThreadsAsync(projectId, status);
    }

    public async Task<ThreadDto> ThreadAsync(long projectId, long id)
    {
        await ProjectAsync(projectId, Permissions.ClientPortal.View);
        return await repo.ThreadAsync(projectId, id) ?? throw new NotFoundException("Trao đổi", id);
    }

    public async Task<ThreadDto> CreateThreadAsync(long projectId, ThreadInput input)
    {
        var p = await ProjectAsync(projectId, Permissions.ClientPortal.Publish);
        var kind = input.Kind ?? "COMMENT";
        if (!ClientPortalValues.ThreadKinds.ContainsKey(kind)) throw ValidationException.For("kind", "Loại trao đổi không hợp lệ.");
        var subject = AdminService.Required(input.Subject, "subject", 255);
        var body = AdminService.Required(input.Body, "body", 4000);
        var target = input.TargetType ?? "PROJECT";
        if (!ClientPortalValues.ThreadTargets.Contains(target)) throw ValidationException.For("targetType", "Đối tượng không hợp lệ.");
        long? targetId = target == "PROJECT" ? null : input.TargetId ?? throw ValidationException.For("targetId", "Chọn đối tượng cần trao đổi.");
        // The client must be able to open what the thread is about.
        if (targetId is { } tid && !await repo.TargetExistsAsync(projectId, target, tid, true))
            throw ValidationException.For("targetId", "Đối tượng không tồn tại hoặc chưa công bố cho chủ đầu tư.");
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertThreadAsync(me.TenantId, p.CompanyId, projectId, kind, subject, target, targetId, ClientPortalValues.Contractor, me.UserId);
            await repo.InsertMessageAsync(me.TenantId, newId, me.UserId, ClientPortalValues.Contractor, body);
            await repo.SetThreadStatusAsync(newId, "ANSWERED", null);
            await audit.WriteAsync("CPT_THREAD", "cpt.Thread", newId, null, new { projectId, kind, subject, target, targetId });
            await LogAsync(projectId, "THREAD_CREATE", "THREAD", newId, subject);
            return newId;
        });
        await NotifyClientsAsync(projectId, null, $"Nhà thầu gửi trao đổi: {subject}", p.ProjectName, "cpt.Thread", id);
        return (await repo.ThreadAsync(projectId, id))!;
    }

    public async Task<ThreadDto> ReplyAsync(long projectId, long threadId, MessageInput input)
    {
        var p = await ProjectAsync(projectId, Permissions.ClientPortal.Publish);
        var body = AdminService.Required(input.Body, "body", 4000);
        var thread = await repo.ThreadAsync(projectId, threadId) ?? throw new NotFoundException("Trao đổi", threadId);
        if (thread.Header.Status == "CLOSED") throw new BusinessRuleException("THREAD_CLOSED", "Trao đổi đã đóng.");
        await db.InTransactionAsync(async () =>
        {
            await repo.InsertMessageAsync(me.TenantId, threadId, me.UserId, ClientPortalValues.Contractor, body);
            await repo.SetThreadStatusAsync(threadId, "ANSWERED", null);
            await audit.WriteAsync("CPT_REPLY", "cpt.Thread", threadId, null, new { projectId });
            await LogAsync(projectId, "THREAD_REPLY", "THREAD", threadId, null);
        });
        await NotifyClientsAsync(projectId, null, $"Nhà thầu trả lời: {thread.Header.Subject}", p.ProjectName, "cpt.Thread", threadId);
        return (await repo.ThreadAsync(projectId, threadId))!;
    }

    public async Task<ThreadDto> CloseThreadAsync(long projectId, long threadId)
    {
        await ProjectAsync(projectId, Permissions.ClientPortal.Publish);
        var thread = await repo.ThreadAsync(projectId, threadId) ?? throw new NotFoundException("Trao đổi", threadId);
        if (thread.Header.Status == "CLOSED") return thread;
        await db.InTransactionAsync(async () =>
        {
            await repo.SetThreadStatusAsync(threadId, "CLOSED", me.UserId);
            await audit.WriteAsync("CPT_CLOSE_THREAD", "cpt.Thread", threadId, new { thread.Header.Status }, new { Status = "CLOSED" });
            await LogAsync(projectId, "THREAD_CLOSE", "THREAD", threadId, null);
        });
        return (await repo.ThreadAsync(projectId, threadId))!;
    }

    // ------------------------------------------------------------------ approvals
    public async Task<IReadOnlyList<ApprovalListItem>> ApprovalsAsync(long projectId, string? status)
    {
        await ProjectAsync(projectId, Permissions.ClientPortal.View);
        return await repo.ApprovalsAsync(projectId, status);
    }

    public async Task<ApprovalDto> ApprovalAsync(long projectId, long id)
    {
        await ProjectAsync(projectId, Permissions.ClientPortal.View);
        return await repo.ApprovalAsync(projectId, id) ?? throw new NotFoundException("Yêu cầu phê duyệt", id);
    }

    /// <summary>Submits a package for the investor's decision. The package can only hold documents already PUBLISHED to the client (pinned to the
    /// latest published version), so the client always decides on exactly what it can open. A milestone confirmation names a milestone instead.</summary>
    public async Task<ApprovalDto> SubmitAsync(long projectId, ApprovalInput input)
    {
        var p = await ProjectAsync(projectId, Permissions.ClientPortal.ApprovalSubmit);
        var setting = await repo.SettingAsync(projectId);
        if (setting is not { IsEnabled: true }) throw new BusinessRuleException("PORTAL_DISABLED", "Cổng chủ đầu tư của dự án chưa bật.");
        if ((await repo.ProjectUserIdsAsync(projectId, ClientPortalValues.Approver)).Count == 0)
            throw new BusinessRuleException("NO_CLIENT_APPROVER", "Chủ đầu tư chưa có tài khoản vai trò Phê duyệt cho dự án.");
        var type = input.RequestType is not null && ClientPortalValues.RequestTypes.ContainsKey(input.RequestType)
            ? input.RequestType : throw ValidationException.For("requestType", "Loại yêu cầu không hợp lệ.");
        var clean = input with
        {
            Title = AdminService.Required(input.Title, "title", 255),
            Description = AdminService.Optional(input.Description, "description", 4000),
            PublicationIds = input.PublicationIds?.Distinct().ToList() ?? [],
        };
        if (clean.DueDate is { } due && due < clock.Today) throw ValidationException.For("dueDate", "Hạn phản hồi phải từ hôm nay trở đi.");
        if (type == "MILESTONE")
        {
            var mid = clean.MilestoneId ?? throw ValidationException.For("milestoneId", "Chọn mốc cần chủ đầu tư xác nhận.");
            if (!setting.ShowMilestones) throw new BusinessRuleException("MILESTONES_HIDDEN", "Mục mốc tiến độ chưa công bố cho chủ đầu tư.");
            if (!await repo.MilestoneBelongsAsync(projectId, mid)) throw ValidationException.For("milestoneId", "Mốc không thuộc dự án.");
            if (await repo.OpenMilestoneApprovalExistsAsync(mid)) throw new ConflictException("Mốc đang có yêu cầu xác nhận chưa xử lý.", "MILESTONE_PENDING");
        }
        else
        {
            if (clean.MilestoneId is not null) throw ValidationException.For("milestoneId", "Chỉ yêu cầu xác nhận mốc mới gắn mốc.");
            if (clean.PublicationIds!.Count == 0) throw ValidationException.For("publicationIds", "Chọn ít nhất một tài liệu đã công bố.");
        }
        var items = await PublishedItemsAsync(projectId, clean.PublicationIds!);

        var id = await db.InTransactionAsync(async () =>
        {
            var no = await numbering.NextAsync("CPT_APPROVAL", "PDCDT");
            var newId = await repo.InsertApprovalAsync(me.TenantId, p.CompanyId, projectId, no, clean, type, me.UserId);
            foreach (var (pubId, version) in items) await repo.InsertApprovalItemAsync(me.TenantId, newId, pubId, version, 1);
            await repo.InsertApprovalHistoryAsync(me.TenantId, newId, "SUBMIT", 1, me.UserId, ClientPortalValues.Contractor, clean.Description, false, me.IpAddress);
            await audit.WriteAsync("CPT_APPROVAL_SUBMIT", "cpt.Approval", newId, null,
                new { no, type, clean.Title, clean.MilestoneId, clean.DueDate, documents = items.Select(i => new { i.PublicationId, i.VersionNo }) });
            await LogAsync(projectId, "APPROVAL_SUBMIT", "APPROVAL", newId, no);
            return newId;
        });
        await NotifyClientsAsync(projectId, ClientPortalValues.Approver, $"Yêu cầu phê duyệt: {clean.Title}", p.ProjectName, "cpt.Approval", id);
        return (await repo.ApprovalAsync(projectId, id))!;
    }

    /// <summary>After the client asked for more information (or rejected), the contractor answers and resubmits: a new round with the updated documents.</summary>
    public async Task<ApprovalDto> ResubmitAsync(long projectId, long id, ResubmitInput input)
    {
        var p = await ProjectAsync(projectId, Permissions.ClientPortal.ApprovalSubmit);
        var comment = AdminService.Required(input.Comment, "comment", 2000);
        var current = await repo.ApprovalForUpdateAsync(projectId, id) ?? throw new NotFoundException("Yêu cầu phê duyệt", id);
        if (current.Status is not (ClientPortalValues.NeedsInfo or ClientPortalValues.Rejected))
            throw new BusinessRuleException("APPROVAL_NOT_RETURNED", "Chỉ gửi lại yêu cầu đã bị từ chối hoặc được yêu cầu bổ sung.");
        var pubIds = input.PublicationIds?.Distinct().ToList()
                     ?? (await repo.ApprovalAsync(projectId, id))!.Items.Where(i => i.Round == current.Round).Select(i => i.PublicationId).ToList();
        if (current.RequestType != "MILESTONE" && pubIds.Count == 0) throw ValidationException.For("publicationIds", "Chọn ít nhất một tài liệu đã công bố.");
        var items = await PublishedItemsAsync(projectId, pubIds);
        var round = current.Round + 1;
        await db.InTransactionAsync(async () =>
        {
            var row = await repo.ApprovalForUpdateAsync(projectId, id) ?? throw new NotFoundException("Yêu cầu phê duyệt", id);
            if (row.Status != current.Status || row.Round != current.Round) throw new ConflictException("Yêu cầu vừa được cập nhật, vui lòng tải lại.", "CONCURRENT_UPDATE");
            await repo.ResubmitApprovalAsync(id, round);
            foreach (var (pubId, version) in items) await repo.InsertApprovalItemAsync(me.TenantId, id, pubId, version, round);
            await repo.InsertApprovalHistoryAsync(me.TenantId, id, "RESUBMIT", round, me.UserId, ClientPortalValues.Contractor, comment, false, me.IpAddress);
            await audit.WriteAsync("CPT_APPROVAL_RESUBMIT", "cpt.Approval", id, new { current.Status, current.Round }, new { Status = ClientPortalValues.Pending, round });
            await LogAsync(projectId, "APPROVAL_RESUBMIT", "APPROVAL", id, current.Title);
        });
        await NotifyClientsAsync(projectId, ClientPortalValues.Approver, $"Gửi lại để phê duyệt: {current.Title}", p.ProjectName, "cpt.Approval", id);
        return (await repo.ApprovalAsync(projectId, id))!;
    }

    public async Task<ApprovalDto> CancelAsync(long projectId, long id, PortalReasonInput input)
    {
        await ProjectAsync(projectId, Permissions.ClientPortal.ApprovalSubmit);
        var reason = AdminService.Required(input.Reason, "reason", 500);
        await db.InTransactionAsync(async () =>
        {
            var row = await repo.ApprovalForUpdateAsync(projectId, id) ?? throw new NotFoundException("Yêu cầu phê duyệt", id);
            if (row.Status is not (ClientPortalValues.Pending or ClientPortalValues.NeedsInfo or ClientPortalValues.Rejected))
                throw new BusinessRuleException("APPROVAL_CLOSED", "Yêu cầu đã được phê duyệt hoặc đã hủy.");
            await repo.CancelApprovalAsync(id, me.UserId);
            await repo.InsertApprovalHistoryAsync(me.TenantId, id, "CANCEL", row.Round, me.UserId, ClientPortalValues.Contractor, reason, false, me.IpAddress);
            await audit.WriteAsync("CPT_APPROVAL_CANCEL", "cpt.Approval", id, new { row.Status }, new { Status = ClientPortalValues.Cancelled, reason });
            await LogAsync(projectId, "APPROVAL_CANCEL", "APPROVAL", id, reason);
        });
        return (await repo.ApprovalAsync(projectId, id))!;
    }

    private async Task<List<(long PublicationId, int? VersionNo)>> PublishedItemsAsync(long projectId, IReadOnlyList<long> publicationIds)
    {
        var items = new List<(long, int?)>();
        foreach (var pubId in publicationIds)
        {
            var pub = await repo.PublicationAsync(projectId, pubId);
            if (pub is null || pub.Status != "ACTIVE" || pub.ItemType != ClientPortalValues.Document)
                throw ValidationException.For("publicationIds", $"Tài liệu #{pubId} chưa được công bố cho chủ đầu tư.");
            items.Add((pubId, await repo.LatestPublishedVersionAsync(pubId)));
        }
        return items;
    }

    // ------------------------------------------------------------------ activity / helpers
    public async Task<PagedResult<ActivityDto>> ActivityAsync(long projectId, long? userId, ListQuery q)
    {
        await ProjectAsync(projectId, Permissions.ClientPortal.View);
        return await repo.ActivityAsync(projectId, userId, q);
    }

    private Task LogAsync(long projectId, string action, string? targetType, long? targetId, string? detail) =>
        repo.LogAsync(me.TenantId, projectId, me.UserId, ClientPortalValues.Contractor, action, targetType, targetId,
            detail is { Length: > 500 } ? detail[..500] : detail, me.IpAddress);

    private async Task NotifyClientsAsync(long projectId, string? role, string title, string? body, string entity, long entityId)
    {
        var setting = await repo.SettingAsync(projectId);
        if (setting is not { IsEnabled: true }) return;
        await notifications.NotifyAsync(me.TenantId, await repo.ProjectUserIdsAsync(projectId, role), "CLIENT_PORTAL", title, body, entity, entityId);
    }
}
