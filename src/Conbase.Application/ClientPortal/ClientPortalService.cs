using System.Globalization;
using System.Text.Json;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Auth;
using Conbase.Application.Documents;
using Conbase.Shared;

namespace Conbase.Application.ClientPortal;

/// <summary>
/// Resolves the signed-in investor account. Every client-portal call goes through here: a non-CLIENT account gets 403, and a project the
/// account was not granted (or that is disabled, revoked, expired, cancelled, or belongs to another investor) is reported as 404 – the same
/// answer as a project that does not exist, so ids cannot be probed.
/// </summary>
public sealed class ClientContext(IClientPortalRepository repo, ICurrentUser me, IClock clock)
{
    private ClientIdentity? _identity;
    private IReadOnlyList<ClientAccess>? _accesses;

    public async Task<ClientIdentity> RequireAsync()
    {
        if (_identity is not null) return _identity;
        if (!me.IsAuthenticated) throw new UnauthorizedException();
        _identity = await repo.ClientIdentityAsync(me.TenantId, me.UserId)
                    ?? throw new ForbiddenException("Chức năng chỉ dành cho tài khoản chủ đầu tư đang hoạt động.");
        return _identity;
    }

    public async Task<IReadOnlyList<ClientAccess>> AccessesAsync()
    {
        if (_accesses is not null) return _accesses;
        var who = await RequireAsync();
        _accesses = await repo.ClientAccessesAsync(who.TenantId, who.UserId, who.PartnerId, clock.Today);
        return _accesses;
    }

    public async Task<(ClientIdentity Who, ClientAccess Access)> ProjectAsync(long projectId)
    {
        var who = await RequireAsync();
        var access = (await AccessesAsync()).FirstOrDefault(a => a.ProjectId == projectId) ?? throw new NotFoundException("Dự án", projectId);
        return (who, access);
    }
}

/// <summary>
/// Client (investor) side of the portal. Reads only the publication layer: confirmed progress, milestones, investor acceptances and revenue-side
/// finance when the project's portal setting turns them on, plus what the contractor explicitly published (documents and their published versions,
/// photos, field issues, BIM models, reports). Never cost, budget, margin, purchase orders, supplier prices, tender files or other projects.
/// </summary>
public sealed class ClientPortalService(ClientContext ctx, IClientPortalRepository repo, ICurrentUser me, IClock clock, IDbSession db, IAuditService audit,
    IBusinessEvents events, INotificationService notifications, IAuthRepository auth, IPasswordHasher hasher, AuthOptions authOptions,
    IFileStorage storage, DocumentService documents)
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // ------------------------------------------------------------------ projects / overview
    public async Task<ClientMe> MeAsync()
    {
        var who = await ctx.RequireAsync();
        var items = await ProjectItemsAsync(await ctx.AccessesAsync());
        return new ClientMe(who.UserId, who.FullName, who.PartnerName, items);
    }

    public async Task<IReadOnlyList<ClientProjectItem>> ProjectsAsync() => await ProjectItemsAsync(await ctx.AccessesAsync());

    private async Task<IReadOnlyList<ClientProjectItem>> ProjectItemsAsync(IReadOnlyList<ClientAccess> accesses)
    {
        if (accesses.Count == 0) return [];
        var counts = (await repo.ClientCountsAsync(me.TenantId, accesses.Select(a => a.ProjectId).ToList())).ToDictionary(c => c.ProjectId);
        var list = new List<ClientProjectItem>();
        foreach (var a in accesses)
        {
            decimal? actual = null;
            if (a.ShowProgress) actual = (await repo.ProjectAsync(me.TenantId, a.ProjectId))?.ProgressPercent;
            var c = counts.GetValueOrDefault(a.ProjectId);
            list.Add(Item(a, actual, c.PendingApprovals, c.OpenThreads));
        }
        return list;
    }

    private static ClientProjectItem Item(ClientAccess a, decimal? actual, int pending, int threads) =>
        new(a.ProjectId, a.ProjectCode, a.ProjectName, a.Location, a.ProjectStatus, a.StartDate, a.PlannedEndDate, a.ActualEndDate, a.AccessRole,
            a.FinanceVisible, actual is null ? null : Math.Round(actual.Value, 2), pending, threads);

    private static Sections SectionsOf(ClientAccess a) =>
        new(a.ShowProgress, a.ShowMilestones, a.ShowAcceptances, a.FinanceVisible, a.CanComment, a.CanApprove, a.CanComment);

    public async Task<ClientOverview> OverviewAsync(long projectId)
    {
        var (who, a) = await ctx.ProjectAsync(projectId);
        var project = await repo.ProjectAsync(who.TenantId, projectId) ?? throw new NotFoundException("Dự án", projectId);
        var today = clock.Today;

        ProgressSummary? progress = null;
        if (a.ShowProgress) progress = ClientPortalEngine.Progress(await repo.WbsAsync(projectId), project.ProgressPercent, today).Summary;

        IReadOnlyList<MilestoneDto> upcoming = [];
        if (a.ShowMilestones)
            upcoming = (await repo.MilestonesAsync(projectId)).Where(m => m.Status is "PLANNED" or "DELAYED" && m.PlannedDate is { } d && d <= today.AddDays(30))
                .OrderBy(m => m.PlannedDate).Take(5).Select(Milestone).ToList();

        int accApproved = 0, accPending = 0;
        if (a.ShowAcceptances)
        {
            var acc = await repo.InvestorAcceptancesAsync(projectId, project.InvestorPartnerId!.Value);
            accApproved = acc.Count(x => x.Status == "APPROVED");
            accPending = acc.Count(x => x.Status == "PENDING_APPROVAL");
        }

        var photos = (await repo.PublishedPhotosAsync(projectId, null, null)).Take(6).ToList();
        var issues = (await repo.PublishedIssuesAsync(projectId)).Where(i => IsOpenIssue(i.Status)).Take(5).ToList();
        var approvals = (await repo.ApprovalsAsync(projectId, ClientPortalValues.Pending)).ToList();
        FinanceSummary? finance = null;
        if (a.FinanceVisible)
        {
            var f = await FinanceCoreAsync(projectId, project.InvestorPartnerId!.Value);
            finance = new FinanceSummary(f.ContractValue, f.CertifiedTotal, f.ReceivedTotal, f.OutstandingTotal, f.Contracts.FirstOrDefault()?.Status);
        }
        var latestReport = (await repo.ReportsAsync(projectId, true)).FirstOrDefault();
        var threads = (await repo.ThreadsAsync(projectId, null)).Count(t => t.Status != "CLOSED");

        await LogAsync(projectId, "VIEW_OVERVIEW", "PROJECT", projectId, null);
        var item = Item(a, a.ShowProgress ? project.ProgressPercent : null, approvals.Count, threads);
        return new ClientOverview(item, project.InvestorName, a.WelcomeNote, SectionsOf(a), progress, upcoming, accApproved, accPending, photos, issues,
            approvals, finance, latestReport, threads, ClientPortalValues.Disclaimer);
    }

    internal static bool IsOpenIssue(string status) => status is "OPEN" or "IN_PROGRESS";

    internal static MilestoneDto Milestone(MilestoneRow m) =>
        new(m.Id, m.MilestoneName, m.MilestoneType, m.PlannedDate, m.ActualDate, m.Status, m.WbsName, m.ConfirmationStatus, m.ConfirmationNo, m.ConfirmedAt);

    // ------------------------------------------------------------------ live sections (turned on per project by the contractor)
    public async Task<ProgressDto> ProgressAsync(long projectId)
    {
        var (who, a) = await ctx.ProjectAsync(projectId);
        if (!a.ShowProgress) throw SectionClosed();
        var project = await repo.ProjectAsync(who.TenantId, projectId) ?? throw new NotFoundException("Dự án", projectId);
        return ClientPortalEngine.Progress(await repo.WbsAsync(projectId), project.ProgressPercent, clock.Today);
    }

    public async Task<IReadOnlyList<MilestoneDto>> MilestonesAsync(long projectId)
    {
        var (_, a) = await ctx.ProjectAsync(projectId);
        if (!a.ShowMilestones) throw SectionClosed();
        return (await repo.MilestonesAsync(projectId)).Select(Milestone).ToList();
    }

    public async Task<IReadOnlyList<AcceptanceDto>> AcceptancesAsync(long projectId)
    {
        var (who, a) = await ctx.ProjectAsync(projectId);
        if (!a.ShowAcceptances) throw SectionClosed();
        var project = await repo.ProjectAsync(who.TenantId, projectId) ?? throw new NotFoundException("Dự án", projectId);
        return (await repo.InvestorAcceptancesAsync(projectId, project.InvestorPartnerId!.Value))
            .Select(x => new AcceptanceDto(x.Id, x.AcceptanceNo, x.AcceptanceDate, x.PeriodFrom, x.PeriodTo, x.Status, x.MilestoneName, x.ContractNo,
                a.FinanceVisible ? x.TotalAmount : null)).ToList();
    }

    public async Task<FinanceDto> FinanceAsync(long projectId)
    {
        var (who, a) = await ctx.ProjectAsync(projectId);
        if (!a.FinanceVisible) throw SectionClosed();
        var project = await repo.ProjectAsync(who.TenantId, projectId) ?? throw new NotFoundException("Dự án", projectId);
        await LogAsync(projectId, "VIEW_FINANCE", "PROJECT", projectId, null);
        return await FinanceCoreAsync(projectId, project.InvestorPartnerId!.Value);
    }

    private async Task<FinanceDto> FinanceCoreAsync(long projectId, long investorId)
    {
        var contracts = await repo.RevenueContractsAsync(projectId, investorId);
        var claims = await repo.ReceivableClaimsAsync(projectId, investorId);
        var (invoiced, received, open) = await repo.ReceivableTotalsAsync(projectId, investorId);
        var certified = claims.Where(c => c.Status == "CERTIFIED").Sum(c => c.CertifiedAmount ?? 0m);
        return new FinanceDto(contracts, claims, contracts.Sum(c => c.CurrentValue), certified, invoiced, received, open);
    }

    private static ForbiddenException SectionClosed() => new("Nhà thầu chưa công bố mục này trên cổng chủ đầu tư.");

    // ------------------------------------------------------------------ published content
    public async Task<IReadOnlyList<PhotoDto>> PhotosAsync(long projectId, DateOnly? from, DateOnly? to)
    {
        await ctx.ProjectAsync(projectId);
        if (from is { } f && to is { } t && t < f) throw ValidationException.For("to", "Đến ngày phải sau từ ngày.");
        return await repo.PublishedPhotosAsync(projectId, from, to);
    }

    public async Task<IReadOnlyList<IssueDto>> IssuesAsync(long projectId)
    {
        await ctx.ProjectAsync(projectId);
        return await repo.PublishedIssuesAsync(projectId);
    }

    public async Task<IReadOnlyList<ClientDocumentDto>> DocumentsAsync(long projectId, string? category, string? search)
    {
        await ctx.ProjectAsync(projectId);
        if (category is not null && !ClientPortalValues.DocumentCategories.ContainsKey(category)) throw ValidationException.For("category", "Nhóm tài liệu không hợp lệ.");
        return await repo.PublishedDocumentsAsync(projectId, category, AdminService.Optional(search, "search", 100));
    }

    public async Task<ClientDocumentDto> DocumentAsync(long projectId, long publicationId)
    {
        await ctx.ProjectAsync(projectId);
        return await repo.PublishedDocumentAsync(projectId, publicationId) ?? throw new NotFoundException("Tài liệu", publicationId);
    }

    /// <summary>Downloads a published document version, a published photo or a published BIM model file; anything else is 404.</summary>
    public async Task<FileDownload> DownloadAsync(long projectId, long publicationId, int? versionNo)
    {
        await ctx.ProjectAsync(projectId);
        var f = await repo.PublishedFileAsync(projectId, publicationId, versionNo) ?? throw new NotFoundException("Tệp", publicationId);
        await audit.WriteAsync("CLIENT_DOWNLOAD", "cpt.Publication", publicationId, null, new { projectId, f.DocumentId, versionNo, f.FileName });
        await LogAsync(projectId, "DOWNLOAD", "PUBLICATION", publicationId, f.FileName);
        return new FileDownload(await storage.OpenReadAsync(f.StorageKey, CancellationToken.None), f.FileName, f.ContentType, ProjectId: projectId);
    }

    /// <summary>Investor sends a document to the contractor (REVIEWER/APPROVER). It becomes a project document and a CLIENT-origin publication.</summary>
    public async Task<ClientDocumentDto> UploadAsync(long projectId, string? category, string? title, string? note, IncomingFile file)
    {
        var (who, a) = await ctx.ProjectAsync(projectId);
        if (!a.CanComment) throw new ForbiddenException("Tài khoản chỉ có quyền xem, không được gửi tài liệu.");
        var cat = category ?? "OTHER";
        if (!ClientPortalValues.DocumentCategories.ContainsKey(cat)) throw ValidationException.For("category", "Nhóm tài liệu không hợp lệ.");
        var cleanNote = AdminService.Optional(note, "note", 1000);
        var cleanTitle = AdminService.Optional(title, "title", 255) ?? Path.GetFileNameWithoutExtension(file.FileName);
        if (string.IsNullOrWhiteSpace(cleanTitle)) cleanTitle = "Tài liệu chủ đầu tư";
        cleanTitle = cleanTitle.Length > 255 ? cleanTitle[..255] : cleanTitle;

        var (docId, _) = await documents.UploadForClientAsync(who.TenantId, a.CompanyId, projectId, who.PartnerId, who.UserId, DocumentCategoryOf(cat), cleanTitle, file);
        var pubId = await db.InTransactionAsync(async () =>
        {
            var id = await repo.InsertPublicationAsync(who.TenantId, a.CompanyId, projectId, ClientPortalValues.Document, ClientPortalValues.Client, docId, null, cat,
                cleanTitle, cleanNote, who.UserId);
            await repo.InsertPublicationVersionAsync(who.TenantId, id, 1, cleanNote, who.UserId);
            await audit.WriteAsync("CLIENT_SUBMIT_DOCUMENT", "cpt.Publication", id, null, new { projectId, docId, cat, cleanTitle });
            await repo.LogAsync(who.TenantId, projectId, who.UserId, ClientPortalValues.Client, "UPLOAD", "PUBLICATION", id, cleanTitle, me.IpAddress);
            return id;
        });
        await notifications.NotifyAsync(who.TenantId, await repo.ContractorRecipientsAsync(projectId), "CLIENT_PORTAL",
            $"Chủ đầu tư gửi tài liệu: {cleanTitle}", $"{who.PartnerName} – {a.ProjectName}", "cpt.Publication", pubId);
        return (await repo.PublishedDocumentAsync(projectId, pubId))!;
    }

    /// <summary>Portal categories map onto the document module's categories (the portal's own category stays on the publication).</summary>
    internal static string DocumentCategoryOf(string portalCategory) => portalCategory switch
    {
        "DESIGN" or "DRAWING" => "DESIGN",
        "ACCEPTANCE" => "ACCEPTANCE",
        "PAYMENT" => "PAYMENT",
        "HANDOVER" => "ASBUILT",
        "QUALITY" => "TECHNICAL",
        "MINUTES" => "PROJECT",
        _ => "OTHER",
    };

    public async Task<IReadOnlyList<BimPublicationDto>> ModelsAsync(long projectId)
    {
        await ctx.ProjectAsync(projectId);
        return await repo.PublishedModelsAsync(projectId);
    }

    public async Task<IReadOnlyList<ReportListItem>> ReportsAsync(long projectId)
    {
        await ctx.ProjectAsync(projectId);
        return await repo.ReportsAsync(projectId, true);
    }

    public async Task<ReportDto> ReportAsync(long projectId, long id)
    {
        await ctx.ProjectAsync(projectId);
        var r = await repo.ReportAsync(projectId, id);
        if (r is null || r.Value.Header.Status != "PUBLISHED") throw new NotFoundException("Báo cáo", id);
        await LogAsync(projectId, "VIEW_REPORT", "REPORT", id, r.Value.Header.ReportNo);
        return new ReportDto(r.Value.Header, r.Value.Summary, r.Value.NextSteps, JsonSerializer.Deserialize<ReportSnapshot>(r.Value.Snapshot, Json)!);
    }

    // ------------------------------------------------------------------ threads (comment / clarification / feedback)
    public async Task<IReadOnlyList<ThreadListItem>> ThreadsAsync(long projectId, string? status)
    {
        await ctx.ProjectAsync(projectId);
        if (status is not null && status is not ("OPEN" or "ANSWERED" or "CLOSED")) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        return await repo.ThreadsAsync(projectId, status);
    }

    public async Task<ThreadDto> ThreadAsync(long projectId, long id)
    {
        await ctx.ProjectAsync(projectId);
        return await repo.ThreadAsync(projectId, id) ?? throw new NotFoundException("Trao đổi", id);
    }

    public async Task<ThreadDto> CreateThreadAsync(long projectId, ThreadInput input)
    {
        var (who, a) = await ctx.ProjectAsync(projectId);
        if (!a.CanComment) throw new ForbiddenException("Tài khoản chỉ có quyền xem, không được góp ý.");
        var kind = input.Kind ?? "COMMENT";
        if (!ClientPortalValues.ThreadKinds.ContainsKey(kind)) throw ValidationException.For("kind", "Loại trao đổi không hợp lệ.");
        var subject = AdminService.Required(input.Subject, "subject", 255);
        var body = AdminService.Required(input.Body, "body", 4000);
        var target = input.TargetType ?? "PROJECT";
        if (!ClientPortalValues.ThreadTargets.Contains(target)) throw ValidationException.For("targetType", "Đối tượng không hợp lệ.");
        long? targetId = target == "PROJECT" ? null : input.TargetId ?? throw ValidationException.For("targetId", "Chọn đối tượng cần trao đổi.");
        if (target == "MILESTONE" && !a.ShowMilestones || target == "WBS" && !a.ShowProgress
            || targetId is { } tid && !await repo.TargetExistsAsync(projectId, target, tid, true))
            throw ValidationException.For("targetId", "Đối tượng không tồn tại hoặc chưa được công bố.");

        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertThreadAsync(who.TenantId, a.CompanyId, projectId, kind, subject, target, targetId, ClientPortalValues.Client, who.UserId);
            await repo.InsertMessageAsync(who.TenantId, newId, who.UserId, ClientPortalValues.Client, body);
            await audit.WriteAsync("CLIENT_THREAD", "cpt.Thread", newId, null, new { projectId, kind, subject, target, targetId });
            await repo.LogAsync(who.TenantId, projectId, who.UserId, ClientPortalValues.Client, "THREAD_CREATE", "THREAD", newId, subject, me.IpAddress);
            return newId;
        });
        await events.PublishAsync(AiOs.BusinessEventTypes.ClientFeedbackReceived, "cpt.Thread", id,
            new { threadId = id, projectId, kind, targetType = target, targetId, partnerId = who.PartnerId }, projectId, $"cpt-thread:{id}:created");
        await notifications.NotifyAsync(who.TenantId, await repo.ContractorRecipientsAsync(projectId), "CLIENT_PORTAL",
            $"{ClientPortalValues.ThreadKinds[kind]} từ chủ đầu tư: {subject}", $"{who.PartnerName} – {a.ProjectName}", "cpt.Thread", id);
        return (await repo.ThreadAsync(projectId, id))!;
    }

    public async Task<ThreadDto> ReplyAsync(long projectId, long threadId, MessageInput input)
    {
        var (who, a) = await ctx.ProjectAsync(projectId);
        if (!a.CanComment) throw new ForbiddenException("Tài khoản chỉ có quyền xem, không được góp ý.");
        var body = AdminService.Required(input.Body, "body", 4000);
        var thread = await repo.ThreadAsync(projectId, threadId) ?? throw new NotFoundException("Trao đổi", threadId);
        if (thread.Header.Status == "CLOSED") throw new BusinessRuleException("THREAD_CLOSED", "Trao đổi đã đóng.");
        await db.InTransactionAsync(async () =>
        {
            await repo.InsertMessageAsync(who.TenantId, threadId, who.UserId, ClientPortalValues.Client, body);
            await repo.SetThreadStatusAsync(threadId, "OPEN", null);
            await audit.WriteAsync("CLIENT_REPLY", "cpt.Thread", threadId, null, new { projectId });
            await repo.LogAsync(who.TenantId, projectId, who.UserId, ClientPortalValues.Client, "THREAD_REPLY", "THREAD", threadId, null, me.IpAddress);
        });
        await events.PublishAsync(AiOs.BusinessEventTypes.ClientFeedbackReceived, "cpt.Thread", threadId,
            new { threadId, projectId, kind = thread.Header.Kind, reply = true, partnerId = who.PartnerId }, projectId);
        await notifications.NotifyAsync(who.TenantId, await repo.ContractorRecipientsAsync(projectId), "CLIENT_PORTAL",
            $"Chủ đầu tư trả lời: {thread.Header.Subject}", $"{who.PartnerName} – {a.ProjectName}", "cpt.Thread", threadId);
        return (await repo.ThreadAsync(projectId, threadId))!;
    }

    public async Task<ThreadDto> CloseThreadAsync(long projectId, long threadId)
    {
        var (who, a) = await ctx.ProjectAsync(projectId);
        if (!a.CanComment) throw new ForbiddenException("Tài khoản chỉ có quyền xem.");
        var thread = await repo.ThreadAsync(projectId, threadId) ?? throw new NotFoundException("Trao đổi", threadId);
        if (thread.Header.Status == "CLOSED") return thread;
        await db.InTransactionAsync(async () =>
        {
            await repo.SetThreadStatusAsync(threadId, "CLOSED", who.UserId);
            await audit.WriteAsync("CLIENT_CLOSE_THREAD", "cpt.Thread", threadId, new { thread.Header.Status }, new { Status = "CLOSED" });
            await repo.LogAsync(who.TenantId, projectId, who.UserId, ClientPortalValues.Client, "THREAD_CLOSE", "THREAD", threadId, null, me.IpAddress);
        });
        return (await repo.ThreadAsync(projectId, threadId))!;
    }

    // ------------------------------------------------------------------ approvals
    public async Task<IReadOnlyList<ApprovalListItem>> ApprovalsAsync(long projectId, string? status)
    {
        await ctx.ProjectAsync(projectId);
        if (status is not null && status is not (ClientPortalValues.Pending or ClientPortalValues.Approved or ClientPortalValues.Rejected
                or ClientPortalValues.NeedsInfo or ClientPortalValues.Cancelled))
            throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        return await repo.ApprovalsAsync(projectId, status);
    }

    public async Task<ApprovalDto> ApprovalAsync(long projectId, long id)
    {
        await ctx.ProjectAsync(projectId);
        return await repo.ApprovalAsync(projectId, id) ?? throw new NotFoundException("Yêu cầu phê duyệt", id);
    }

    /// <summary>
    /// Approve / reject / request more information. Only an APPROVER of this project may decide, and only after re-entering the account password:
    /// a wrong password counts as a failed sign-in (5 failures lock the account like the login form does). Every decision is written to the approval
    /// history (with the re-authentication flag and IP), the audit log and the portal activity log, and the contractor is notified.
    /// </summary>
    public async Task<ApprovalDto> DecideAsync(long projectId, long id, DecisionInput input)
    {
        var (who, a) = await ctx.ProjectAsync(projectId);
        if (!a.CanApprove) throw new ForbiddenException("Chỉ tài khoản có vai trò Phê duyệt của dự án mới được quyết định.");
        var action = input.Action ?? throw ValidationException.For("action", "Chọn quyết định.");
        var status = action switch
        {
            ClientPortalValues.Approve => ClientPortalValues.Approved,
            ClientPortalValues.Reject => ClientPortalValues.Rejected,
            ClientPortalValues.RequestInfo => ClientPortalValues.NeedsInfo,
            _ => throw ValidationException.For("action", "Quyết định không hợp lệ."),
        };
        var comment = AdminService.Optional(input.Comment, "comment", 2000);
        if (action != ClientPortalValues.Approve && comment is null)
            throw ValidationException.For("comment", action == ClientPortalValues.Reject ? "Nhập lý do từ chối." : "Nhập nội dung cần bổ sung / làm rõ.");
        if (string.IsNullOrEmpty(input.Password)) throw ValidationException.For("password", "Nhập mật khẩu để xác thực phê duyệt.");

        // Check the request before asking for the password, so a stale screen does not cost a failed attempt.
        var current = await repo.ApprovalForUpdateAsync(projectId, id) ?? throw new NotFoundException("Yêu cầu phê duyệt", id);
        if (current.Status != ClientPortalValues.Pending) throw new ConflictException("Yêu cầu không còn ở trạng thái chờ phê duyệt.", "APPROVAL_NOT_PENDING");

        await ReauthenticateAsync(projectId, id, input.Password);

        await db.InTransactionAsync(async () =>
        {
            var row = await repo.ApprovalForUpdateAsync(projectId, id) ?? throw new NotFoundException("Yêu cầu phê duyệt", id);
            if (row.Status != ClientPortalValues.Pending) throw new ConflictException("Yêu cầu không còn ở trạng thái chờ phê duyệt.", "APPROVAL_NOT_PENDING");
            await repo.DecideApprovalAsync(id, status, who.UserId, comment);
            await repo.InsertApprovalHistoryAsync(who.TenantId, id, action, row.Round, who.UserId, ClientPortalValues.Client, comment, true, me.IpAddress);
            await audit.WriteAsync("CLIENT_" + action, "cpt.Approval", id, new { row.Status, row.Round },
                new { Status = status, comment, reauthenticated = true, partnerId = who.PartnerId });
            await repo.LogAsync(who.TenantId, projectId, who.UserId, ClientPortalValues.Client, "APPROVAL_" + action, "APPROVAL", id, row.Title, me.IpAddress);
        });
        await events.PublishAsync(AiOs.BusinessEventTypes.ClientApprovalDecided, "cpt.Approval", id,
            new { approvalId = id, projectId, current.RequestType, decision = action, status, round = current.Round, current.MilestoneId }, projectId,
            $"cpt-approval:{id}:r{current.Round}:decided");
        var label = action switch { ClientPortalValues.Approve => "đã phê duyệt", ClientPortalValues.Reject => "từ chối", _ => "yêu cầu bổ sung" };
        await notifications.NotifyAsync(who.TenantId, await repo.ContractorRecipientsAsync(projectId), "CLIENT_PORTAL",
            $"Chủ đầu tư {label}: {current.Title}", comment, "cpt.Approval", id);
        return (await repo.ApprovalAsync(projectId, id))!;
    }

    private async Task ReauthenticateAsync(long projectId, long approvalId, string password)
    {
        var user = await auth.FindByIdAsync(me.UserId) ?? throw new UnauthorizedException();
        var now = clock.UtcNow;
        if (user.Status != "ACTIVE" || user.IsLocked) throw new UnauthorizedException("Tài khoản đã bị khóa hoặc ngừng hoạt động.");
        if (user.LockoutEndAt is { } end && end > now)
            throw new BusinessRuleException("REAUTH_LOCKED", $"Tài khoản tạm khóa do nhập sai mật khẩu nhiều lần. Thử lại sau {Math.Ceiling((end - now).TotalMinutes)} phút.");
        if (hasher.Verify(password, user.PasswordHash)) return;

        var failed = user.FailedLoginCount + 1;
        DateTime? lockout = failed >= authOptions.MaxFailedAttempts ? now.AddMinutes(authOptions.LockoutMinutes) : null;
        await auth.RecordFailedLoginAsync(user.Id, lockout is null ? failed : 0, lockout);
        await auth.WriteLoginLogAsync(user.TenantId, user.Id, user.UserName, false, "REAUTH_FAILED", me.IpAddress, null);
        await audit.WriteAsync("CLIENT_REAUTH_FAILED", "cpt.Approval", approvalId, null, new { projectId, failed, locked = lockout is not null });
        await LogAsync(projectId, "REAUTH_FAILED", "APPROVAL", approvalId, null);
        throw new BusinessRuleException("REAUTH_FAILED", lockout is null
            ? $"Mật khẩu xác thực không đúng (còn {authOptions.MaxFailedAttempts - failed} lần thử)."
            : $"Mật khẩu xác thực không đúng. Tài khoản tạm khóa {authOptions.LockoutMinutes} phút.");
    }

    // ------------------------------------------------------------------ activity
    public async Task<PagedResult<ActivityDto>> ActivityAsync(long projectId, ListQuery q)
    {
        var (who, _) = await ctx.ProjectAsync(projectId);
        return await repo.ActivityAsync(projectId, who.UserId, q);
    }

    private async Task LogAsync(long projectId, string action, string? targetType, long? targetId, string? detail)
    {
        var who = await ctx.RequireAsync();
        await repo.LogAsync(who.TenantId, projectId, who.UserId, ClientPortalValues.Client, action, targetType, targetId,
            detail is { Length: > 500 } ? detail[..500] : detail, me.IpAddress);
    }

    // ------------------------------------------------------------------ client assistant
    /// <summary>
    /// Read-only assistant for the investor. It classifies the question and answers from the SAME methods the portal pages use, so it can only ever
    /// see what this account may see on this project (sections the contractor turned on, published content). It has no tools, no SQL, no access to
    /// internal modules and never changes anything – deciding an approval still needs the approval screen and a password.
    /// </summary>
    public async Task<AskResult> AskAsync(long projectId, AskInput input)
    {
        var (_, a) = await ctx.ProjectAsync(projectId);
        var question = AdminService.Required(input.Question, "question", 500);
        var intent = ClientPortalEngine.Classify(question);
        var today = clock.Today;
        var facts = new List<string>();
        var sources = new List<string>();
        string answer;

        switch (intent)
        {
            case ClientPortalEngine.AskProgress:
            case ClientPortalEngine.AskDelayed:
            {
                if (!a.ShowProgress) { answer = "Nhà thầu chưa công bố tiến độ của dự án này trên cổng."; break; }
                var p = await ProgressAsync(projectId);
                sources.Add("Tiến độ đã được nhà thầu xác nhận");
                var s = p.Summary;
                facts.Add($"Hoàn thành thực tế: {Pct(s.ActualPercent)}");
                if (s.PlannedPercent is { } plan) facts.Add($"Kế hoạch đến {today:dd/MM/yyyy}: {Pct(plan)} (chênh lệch {Signed(s.Variance!.Value)} điểm %)");
                facts.Add($"Hạng mục chậm: {s.DelayedItems}");
                if (intent == ClientPortalEngine.AskProgress)
                {
                    answer = s.PlannedPercent is { } pl
                        ? $"Dự án đã hoàn thành {Pct(s.ActualPercent)} khối lượng (đã xác nhận), so với kế hoạch {Pct(pl)} đến hôm nay; có {s.DelayedItems} hạng mục chậm."
                        : $"Dự án đã hoàn thành {Pct(s.ActualPercent)} khối lượng (đã xác nhận). Chưa có kế hoạch ngày để so sánh.";
                }
                else
                {
                    var top = p.Delayed.Take(10).ToList();
                    foreach (var d in top)
                        facts.Add($"{d.WbsCode} {d.WbsName}: thực tế {Pct(d.ActualPercent)} / kế hoạch {Pct(d.PlannedPercent ?? 0)}" +
                                  (d.PlannedEnd is { } e ? $", hạn {e:dd/MM/yyyy}" : ""));
                    answer = top.Count == 0
                        ? "Hiện không có hạng mục nào chậm quá ngưỡng 5 điểm % so với kế hoạch."
                        : $"Có {p.Delayed.Count} hạng mục đang chậm so với kế hoạch; chậm nhiều nhất: {string.Join("; ", top.Take(3).Select(d => $"{d.WbsCode} {d.WbsName}"))}.";
                }
                break;
            }
            case ClientPortalEngine.AskApprovals:
            {
                var pending = await repo.ApprovalsAsync(projectId, ClientPortalValues.Pending);
                sources.Add("Yêu cầu phê duyệt trên cổng");
                foreach (var x in pending.Take(10))
                    facts.Add($"{x.ApprovalNo} – {x.Title} ({ClientPortalValues.RequestTypes.GetValueOrDefault(x.RequestType, x.RequestType)})" +
                              (x.DueDate is { } d ? $", hạn {d:dd/MM/yyyy}" + (d < today ? " – đã quá hạn" : "") : ""));
                answer = pending.Count == 0
                    ? "Không có hồ sơ nào đang chờ chủ đầu tư phê duyệt."
                    : $"Có {pending.Count} hồ sơ đang chờ chủ đầu tư phê duyệt." +
                      (a.CanApprove ? " Bạn có thể mở mục Phê duyệt để xem và quyết định (cần nhập lại mật khẩu)." : " Tài khoản của bạn chỉ xem, người có vai trò Phê duyệt sẽ quyết định.");
                break;
            }
            case ClientPortalEngine.AskIssues:
            {
                var issues = (await repo.PublishedIssuesAsync(projectId)).Where(i => IsOpenIssue(i.Status)).ToList();
                var threads = (await repo.ThreadsAsync(projectId, null)).Where(t => t.Status != "CLOSED").ToList();
                sources.Add("Vấn đề hiện trường nhà thầu công bố");
                sources.Add("Trao đổi trên cổng");
                foreach (var i in issues.Take(10))
                    facts.Add($"{i.IssueNo} – {i.Title} (mức {i.Severity}, {(i.Status == "OPEN" ? "chưa xử lý" : "đang xử lý")})" + (i.DueDate is { } d ? $", hạn {d:dd/MM/yyyy}" : ""));
                foreach (var t in threads.Take(5)) facts.Add($"Trao đổi: {t.Subject} ({(t.Status == "OPEN" ? "chờ nhà thầu trả lời" : "đã trả lời")})");
                answer = issues.Count == 0 && threads.Count == 0
                    ? "Không có vấn đề hay trao đổi nào đang mở."
                    : $"Có {issues.Count} vấn đề hiện trường chưa xử lý xong và {threads.Count} trao đổi đang mở.";
                break;
            }
            case ClientPortalEngine.AskMilestones:
            {
                if (!a.ShowMilestones) { answer = "Nhà thầu chưa công bố mốc tiến độ của dự án này trên cổng."; break; }
                // "Next week" = the next 7 days; overdue milestones that are not achieved are listed too.
                var all = await repo.MilestonesAsync(projectId);
                var open = all.Where(m => m.Status is "PLANNED" or "DELAYED" && m.PlannedDate is not null).ToList();
                var next = open.Where(m => m.PlannedDate >= today && m.PlannedDate <= today.AddDays(7)).OrderBy(m => m.PlannedDate).ToList();
                var overdue = open.Where(m => m.PlannedDate < today).OrderBy(m => m.PlannedDate).ToList();
                sources.Add("Mốc tiến độ dự án");
                foreach (var m in next) facts.Add($"{m.PlannedDate:dd/MM/yyyy}: {m.MilestoneName}");
                foreach (var m in overdue.Take(5)) facts.Add($"Quá hạn từ {m.PlannedDate:dd/MM/yyyy}: {m.MilestoneName}");
                answer = next.Count == 0
                    ? "Không có mốc nào trong 7 ngày tới." + (overdue.Count > 0 ? $" Có {overdue.Count} mốc đã quá hạn kế hoạch chưa đạt." : "")
                    : $"Có {next.Count} mốc trong 7 ngày tới (đến {today.AddDays(7):dd/MM/yyyy})." + (overdue.Count > 0 ? $" Ngoài ra {overdue.Count} mốc đã quá hạn chưa đạt." : "");
                break;
            }
            case ClientPortalEngine.AskAcceptances:
            {
                if (!a.ShowAcceptances) { answer = "Nhà thầu chưa công bố thông tin nghiệm thu của dự án này trên cổng."; break; }
                var acc = await AcceptancesAsync(projectId);
                var done = acc.Where(x => x.Status == "APPROVED").ToList();
                sources.Add("Nghiệm thu với chủ đầu tư");
                foreach (var x in done.Take(10))
                    facts.Add($"{x.AcceptanceNo}" + (x.AcceptanceDate is { } d ? $" ngày {d:dd/MM/yyyy}" : "") + (x.MilestoneName is { } mn ? $" – {mn}" : ""));
                var waiting = acc.Count(x => x.Status == "PENDING_APPROVAL");
                answer = done.Count == 0
                    ? "Chưa có biên bản nghiệm thu nào hoàn tất." + (waiting > 0 ? $" {waiting} biên bản đang chờ duyệt." : "")
                    : $"Đã hoàn tất {done.Count} biên bản nghiệm thu." + (waiting > 0 ? $" {waiting} biên bản đang chờ duyệt." : "");
                break;
            }
            default:
                answer = "Tôi có thể trả lời: dự án đã hoàn thành bao nhiêu phần trăm; hạng mục nào đang chậm; hồ sơ nào đang chờ tôi phê duyệt; " +
                         "vấn đề nào chưa xử lý; mốc tiến độ tuần tới; những nghiệm thu đã hoàn tất.";
                break;
        }

        await LogAsync(projectId, "ASK", "PROJECT", projectId, $"{intent}: {question}");
        return new AskResult(question, intent, answer, facts, sources, today);
    }

    private static string Pct(decimal v) => v.ToString("0.##", Vi) + "%";
    private static string Signed(decimal v) => (v > 0 ? "+" : "") + v.ToString("0.##", Vi);
}
