using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Documents;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Construction;

// ---- field issues ------------------------------------------------------------------------------------------------------------

public sealed record FieldIssueListItem(long Id, string IssueNo, string IssueType, string Title, string Severity, string Status, string? Location,
    long? WbsItemId, string? WbsCode, long? AssigneeUserId, string? AssigneeName, DateOnly? DueDate, DateTime ObservedAt, bool Overdue, int PhotoCount,
    string? CreatedByName, DateTime CreatedAt);

public sealed record SitePhotoDto(long Id, long ProjectId, long DocumentId, long? FieldIssueId, long? SiteDiaryId, string Stage, string? Caption,
    DateTime? TakenAt, decimal? Latitude, decimal? Longitude, string FileName, string ContentType, long FileSize, string? CreatedByName, DateTime CreatedAt);

public sealed record FieldIssueDetail(long Id, long ProjectId, string ProjectCode, string ProjectName, string IssueNo, string IssueType, string Title,
    string Description, string? Location, long? WbsItemId, string? WbsCode, string? WbsName, string Severity, string Status, DateTime ObservedAt,
    long? AssigneeUserId, string? AssigneeName, long? ResponsiblePartnerId, string? ResponsiblePartnerName, DateOnly? DueDate, string? RootCause,
    string? Resolution, DateTime? ResolvedAt, long? ResolvedBy, string? ResolvedByName, DateTime? VerifiedAt, long? VerifiedBy, string? VerifiedByName,
    string? StatusNote, long? NcrId, string? NcrNo, long? IncidentId, string? IncidentNo, long? SiteDiaryId, decimal? Latitude, decimal? Longitude,
    long CreatedBy, string? CreatedByName, DateTime CreatedAt, bool Overdue, string RowVersion, IReadOnlyList<SitePhotoDto> Photos);

public sealed record FieldIssueInput(string IssueType, string Title, string Description, string Severity, string? Location, long? WbsItemId,
    DateTime? ObservedAt, long? AssigneeUserId, long? ResponsiblePartnerId, DateOnly? DueDate, decimal? Latitude, decimal? Longitude, long? SiteDiaryId,
    long? NcrId, long? IncidentId, string? ClientRequestId, string? RowVersion = null);

public sealed record IssueResolveInput(string Resolution, string? RootCause, string? RowVersion);
public sealed record IssueNoteInput(string? Note, string? RowVersion);

public sealed record FieldIssueHead(long Id, long TenantId, long ProjectId, string IssueNo, string Severity, string Status, long? AssigneeUserId,
    long CreatedBy, long? ResolvedBy, string? RootCause);

public sealed class FieldIssueQuery : ListQuery
{
    public string? Type { get; set; }
    public string? Severity { get; set; }
    public bool Mine { get; set; }
    public bool Overdue { get; set; }
}

public sealed class SitePhotoQuery : ListQuery
{
    public long? FieldIssueId { get; set; }
    public long? SiteDiaryId { get; set; }
}

public sealed record PhotoMeta(string? Stage, string? Caption, DateTime? TakenAt, decimal? Latitude, decimal? Longitude, long? SiteDiaryId, long? WbsItemId,
    string? ClientRequestId);

/// <summary>A measured signal on the field situation of a project; <c>Kind</c> tells whether it is a fact or a derived alert.</summary>
public sealed record FieldAlert(string Code, string Severity, string Message, int Count);
public sealed record CountByKey(string Key, int Count);
public sealed record FieldSummary(long ProjectId, DateTime AsOf, int Open, int InProgress, int AwaitingVerification, int Overdue, int OpenHighOrCritical,
    int OpenWithoutPhoto, decimal? AvgResolutionDays, int OpenNcrs, int OpenIncidents, IReadOnlyList<DateOnly> DiaryMissingDays,
    IReadOnlyList<CountByKey> OpenByType, IReadOnlyList<CountByKey> OpenBySeverity, IReadOnlyList<FieldAlert> Alerts);

public static class FieldIssueValues
{
    public static readonly string[] Types =
        ["DELAY", "MATERIAL_SHORTAGE", "QUALITY", "DESIGN_ERROR", "CLASH", "SAFETY", "EQUIPMENT_DAMAGE", "EXTRA_QUANTITY", "SUBCONTRACTOR", "OTHER"];
    public static readonly string[] Severities = ["LOW", "MEDIUM", "HIGH", "CRITICAL"];
    public static readonly string[] PhotoStages = ["BEFORE", "AFTER", "GENERAL"];
    public static readonly string[] Working = ["OPEN", "IN_PROGRESS"];
    public static bool Serious(string severity) => severity is "HIGH" or "CRITICAL";
}

public interface IFieldIssueRepository
{
    Task<PagedResult<FieldIssueListItem>> ListAsync(long projectId, FieldIssueQuery q, long userId, DateOnly today);
    Task<FieldIssueDetail?> GetAsync(long tenantId, long id, DateOnly today);
    Task<FieldIssueHead?> HeadAsync(long tenantId, long companyId, long id);
    Task<long?> ByClientRequestAsync(long tenantId, string clientRequestId);
    Task<bool> WbsInProjectAsync(long projectId, long wbsItemId);
    Task<bool> DiaryInProjectAsync(long projectId, long diaryId);
    Task<bool> NcrInProjectAsync(long projectId, long ncrId);
    Task<bool> IncidentInProjectAsync(long projectId, long incidentId);
    Task<long> InsertAsync(long tenantId, long companyId, long projectId, string no, FieldIssueInput i, DateTime observedAt, long userId);
    Task<bool> UpdateAsync(long id, FieldIssueInput i, byte[]? rowVersion, long userId);
    Task<bool> SetStatusAsync(long id, string from, string to, long userId, byte[]? rowVersion, string? note = null);
    Task<bool> ResolveAsync(long id, string from, string resolution, string? rootCause, long userId, byte[]? rowVersion);
    Task<bool> VerifyAsync(long id, long userId, byte[]? rowVersion);
    Task<bool> ReturnAsync(long id, string note, long userId, byte[]? rowVersion);
    Task<int> PhotoCountAsync(long issueId, string stage);
    Task<long?> PhotoByClientRequestAsync(long tenantId, string clientRequestId);
    Task<long> InsertPhotoAsync(long tenantId, long projectId, long documentId, long? issueId, PhotoMeta m, string stage, long userId);
    Task<SitePhotoDto?> PhotoAsync(long tenantId, long id);
    Task<PagedResult<SitePhotoDto>> PhotosAsync(long projectId, SitePhotoQuery q);
    Task<FieldSummary> SummaryAsync(long projectId, DateTime now, DateOnly today);
}

/// <summary>
/// Field Intelligence: one register for everything that goes wrong on site. An issue is reported (also offline – the client request id makes a
/// re-sent draft a no-op), assigned, worked on, resolved with what was done and – for serious issues – an AFTER photo, and verified by another
/// person (four-eyes, also a database CHECK). NCRs and incidents keep their own registers; an issue only links to them.
/// </summary>
public sealed class FieldIssueService(IFieldIssueRepository repo, IConstructionRepository projects, ICurrentUser me, IAuthorizationService authz,
    IDbSession db, IAuditService audit, INumberingService numbering, INotificationService notifications, IClock clock, IBusinessEvents events,
    DocumentService documents)
{
    private static readonly string[] OpenProject = [ProjectStatus.Planning, ProjectStatus.Active];

    private async Task<(string Status, long? ManagerUserId)> ProjectAsync(long projectId, string permission, bool requireOpen = false)
    {
        await authz.EnsurePermissionAsync(permission);
        var p = await projects.ProjectAsync(me.TenantId, me.CompanyId, projectId) ?? throw new NotFoundException("Dự án", projectId);
        await authz.EnsureProjectAccessAsync(projectId, permission);
        if (requireOpen && !OpenProject.Contains(p.Status)) throw new BusinessRuleException("PROJECT_NOT_OPEN", "Dự án không ở trạng thái đang thực hiện.");
        return p;
    }

    private async Task<FieldIssueHead> HeadAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var h = await repo.HeadAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Vấn đề hiện trường", id);
        await authz.EnsureProjectAccessAsync(h.ProjectId, permission);
        return h;
    }

    private static byte[]? Rv(string? rowVersion) => string.IsNullOrWhiteSpace(rowVersion) ? null : Convert.FromBase64String(rowVersion);

    // ---- queries ---------------------------------------------------------------------------------------------------------------

    public async Task<PagedResult<FieldIssueListItem>> ListAsync(long projectId, FieldIssueQuery q)
    {
        await ProjectAsync(projectId, Permissions.Project.View);
        if (q.Type is not null && !FieldIssueValues.Types.Contains(q.Type)) throw ValidationException.For("type", "Loại vấn đề không hợp lệ.");
        if (q.Severity is not null && !FieldIssueValues.Severities.Contains(q.Severity)) throw ValidationException.For("severity", "Mức độ không hợp lệ.");
        return await repo.ListAsync(projectId, q, me.UserId, clock.Today);
    }

    public async Task<FieldIssueDetail> GetAsync(long id)
    {
        var h = await HeadAsync(id, Permissions.Project.View);
        return (await repo.GetAsync(me.TenantId, h.Id, clock.Today))!;
    }

    public async Task<FieldSummary> SummaryAsync(long projectId)
    {
        await ProjectAsync(projectId, Permissions.Project.View);
        return await repo.SummaryAsync(projectId, clock.UtcNow, clock.Today);
    }

    // ---- report & edit ---------------------------------------------------------------------------------------------------------

    private async Task<FieldIssueInput> ValidateAsync(long projectId, FieldIssueInput input)
    {
        if (!FieldIssueValues.Types.Contains(input.IssueType)) throw ValidationException.For("issueType", "Loại vấn đề không hợp lệ.");
        if (!FieldIssueValues.Severities.Contains(input.Severity)) throw ValidationException.For("severity", "Mức độ không hợp lệ.");
        if ((input.Latitude is null) != (input.Longitude is null)) throw ValidationException.For("latitude", "Cần cả vĩ độ và kinh độ (hoặc bỏ trống cả hai).");
        if (input.Latitude is < -90 or > 90 || input.Longitude is < -180 or > 180) throw ValidationException.For("latitude", "Tọa độ không hợp lệ.");
        if (input.DueDate is { } due && due < clock.Today.AddYears(-1)) throw ValidationException.For("dueDate", "Hạn xử lý không hợp lệ.");
        if (input.WbsItemId is { } w && !await repo.WbsInProjectAsync(projectId, w)) throw ValidationException.For("wbsItemId", "Hạng mục WBS không thuộc dự án hoặc đang ngừng sử dụng.");
        if (input.SiteDiaryId is { } d && !await repo.DiaryInProjectAsync(projectId, d)) throw ValidationException.For("siteDiaryId", "Nhật ký không thuộc dự án.");
        if (input.NcrId is { } n && !await repo.NcrInProjectAsync(projectId, n)) throw ValidationException.For("ncrId", "NCR không thuộc dự án.");
        if (input.IncidentId is { } inc && !await repo.IncidentInProjectAsync(projectId, inc)) throw ValidationException.For("incidentId", "Sự cố không thuộc dự án.");
        if (input.AssigneeUserId is { } a && !await projects.InternalUserAsync(me.TenantId, a)) throw ValidationException.For("assigneeUserId", "Người phụ trách không hợp lệ.");
        if (input.ResponsiblePartnerId is { } p && !await projects.PartnerExistsAsync(me.TenantId, p)) throw ValidationException.For("responsiblePartnerId", "Đối tác không tồn tại.");
        var client = AdminService.Optional(input.ClientRequestId, "clientRequestId", 64);
        if (client is not null && !System.Text.RegularExpressions.Regex.IsMatch(client, "^[A-Za-z0-9_-]{8,64}$"))
            throw ValidationException.For("clientRequestId", "Mã yêu cầu không hợp lệ.");
        return input with
        {
            Title = AdminService.Required(input.Title, "title", 255),
            Description = AdminService.Required(input.Description, "description", 20000),
            Location = AdminService.Optional(input.Location, "location", 255),
            ClientRequestId = client,
        };
    }

    public async Task<FieldIssueDetail> CreateAsync(long projectId, FieldIssueInput input)
    {
        var project = await ProjectAsync(projectId, Permissions.Construction.IssueReport, requireOpen: true);
        var clean = await ValidateAsync(projectId, input);
        // an offline draft sent twice: return what the first request created (only to the same reporter, same project)
        if (clean.ClientRequestId is { } cr && await repo.ByClientRequestAsync(me.TenantId, cr) is { } existing)
            return await SameRequestAsync(existing, projectId);
        if (clean.AssigneeUserId is not null && clean.AssigneeUserId != me.UserId && !await authz.HasPermissionAsync(Permissions.Construction.IssueManage)
            && project.ManagerUserId != me.UserId)
        {
            // reporters may propose themselves; assigning someone else is a management decision
            throw new ForbiddenException("Chỉ người quản lý vấn đề hiện trường mới giao việc cho người khác.");
        }
        var observed = clean.ObservedAt ?? clock.UtcNow;
        if (observed > clock.UtcNow.AddMinutes(5)) throw ValidationException.For("observedAt", "Thời điểm phát hiện không được ở tương lai.");
        if (observed < clock.UtcNow.AddDays(-60)) throw ValidationException.For("observedAt", "Thời điểm phát hiện quá cũ (tối đa 60 ngày).");
        long id;
        try
        {
            id = await db.InTransactionAsync(async () =>
            {
                var no = await numbering.NextAsync("FIELD_ISSUE", "HT");
                var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, projectId, no, clean, observed, me.UserId);
                await audit.WriteAsync("REPORT", "ops.FieldIssue", newId, null, clean);
                await events.PublishAsync(AiOs.BusinessEventTypes.FieldIssueCreated, "ops.FieldIssue", newId,
                    new { issueId = newId, issueNo = no, projectId, clean.IssueType, clean.Severity, clean.Title, clean.WbsItemId, clean.DueDate },
                    projectId, $"FieldIssue.Created:{newId}");
                return newId;
            });
        }
        catch (ConflictException) when (clean.ClientRequestId is not null)
        {
            // a concurrent retry of the same offline submission won the race: answer with that issue (or 409 if the key belongs to something else)
            var raced = await repo.ByClientRequestAsync(me.TenantId, clean.ClientRequestId);
            if (raced is null) throw;
            return await SameRequestAsync(raced.Value, projectId);
        }
        var dto = (await repo.GetAsync(me.TenantId, id, clock.Today))!;
        var notify = new List<long>();
        if (clean.AssigneeUserId is { } assignee && assignee != me.UserId) notify.Add(assignee);
        if (FieldIssueValues.Serious(clean.Severity) && project.ManagerUserId is { } pm && pm != me.UserId) notify.Add(pm);
        if (notify.Count > 0)
            await notifications.NotifyAsync(me.TenantId, notify, "FIELD_ISSUE", $"Vấn đề hiện trường {dto.IssueNo} – mức {clean.Severity}", clean.Title, "ops.FieldIssue", id);
        return dto;
    }

    private async Task<FieldIssueDetail> SameRequestAsync(long existingId, long projectId)
    {
        var dto = (await repo.GetAsync(me.TenantId, existingId, clock.Today))!;
        if (dto.ProjectId != projectId || dto.CreatedBy != me.UserId)
            throw new ConflictException("Mã yêu cầu đã được dùng cho một vấn đề khác.", "CLIENT_REQUEST_REUSED");
        return dto;
    }

    public async Task<FieldIssueDetail> UpdateAsync(long id, FieldIssueInput input)
    {
        var h = await HeadAsync(id, Permissions.Construction.IssueReport);
        var manager = await authz.HasPermissionAsync(Permissions.Construction.IssueManage);
        if (!manager && h.CreatedBy != me.UserId) throw new ForbiddenException("Chỉ người báo cáo hoặc người quản lý mới sửa được vấn đề này.");
        if (!FieldIssueValues.Working.Contains(h.Status)) throw new BusinessRuleException("ISSUE_LOCKED", "Vấn đề đã xử lý/đóng, không sửa được.");
        var clean = await ValidateAsync(h.ProjectId, input with { ClientRequestId = null });
        if (!manager && clean.AssigneeUserId != h.AssigneeUserId && clean.AssigneeUserId != me.UserId)
            throw new ForbiddenException("Chỉ người quản lý vấn đề hiện trường mới giao việc cho người khác.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateAsync(id, clean, Rv(input.RowVersion), me.UserId))
                throw new ConflictException("Vấn đề vừa được người khác cập nhật. Tải lại rồi thử lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE", "ops.FieldIssue", id, h, clean);
        });
        if (clean.AssigneeUserId is { } a && a != h.AssigneeUserId && a != me.UserId)
            await notifications.NotifyAsync(me.TenantId, [a], "FIELD_ISSUE", $"Bạn được giao xử lý vấn đề {h.IssueNo}", clean.Title, "ops.FieldIssue", id);
        return (await repo.GetAsync(me.TenantId, id, clock.Today))!;
    }

    // ---- lifecycle -------------------------------------------------------------------------------------------------------------

    private async Task<bool> CanWorkOnAsync(FieldIssueHead h) =>
        h.AssigneeUserId == me.UserId || h.CreatedBy == me.UserId || await authz.HasPermissionAsync(Permissions.Construction.IssueManage);

    public async Task<FieldIssueDetail> StartAsync(long id, IssueNoteInput input)
    {
        var h = await HeadAsync(id, Permissions.Construction.IssueReport);
        if (!await CanWorkOnAsync(h)) throw new ForbiddenException("Chỉ người phụ trách, người báo cáo hoặc người quản lý mới thao tác được.");
        if (h.Status != "OPEN") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ vấn đề đang mở mới chuyển sang Đang xử lý.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetStatusAsync(id, "OPEN", "IN_PROGRESS", me.UserId, Rv(input.RowVersion)))
                throw new ConflictException("Vấn đề vừa thay đổi. Tải lại rồi thử lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("START", "ops.FieldIssue", id, new { h.Status }, new { Status = "IN_PROGRESS" });
        });
        return (await repo.GetAsync(me.TenantId, id, clock.Today))!;
    }

    public async Task<FieldIssueDetail> ResolveAsync(long id, IssueResolveInput input)
    {
        var h = await HeadAsync(id, Permissions.Construction.IssueReport);
        if (!await CanWorkOnAsync(h)) throw new ForbiddenException("Chỉ người phụ trách, người báo cáo hoặc người quản lý mới ghi nhận đã xử lý.");
        if (!FieldIssueValues.Working.Contains(h.Status)) throw new BusinessRuleException("INVALID_TRANSITION", "Vấn đề không ở trạng thái đang mở/đang xử lý.");
        var resolution = AdminService.Required(input.Resolution, "resolution", 4000);
        var root = AdminService.Optional(input.RootCause, "rootCause", 4000) ?? h.RootCause;
        if (FieldIssueValues.Serious(h.Severity))
        {
            if (root is null) throw ValidationException.For("rootCause", "Vấn đề mức cao/nghiêm trọng phải ghi nguyên nhân.");
            if (await repo.PhotoCountAsync(id, "AFTER") == 0)
                throw new BusinessRuleException("ISSUE_AFTER_PHOTO_REQUIRED", "Vấn đề mức cao/nghiêm trọng cần ít nhất một ảnh SAU khi xử lý làm bằng chứng.");
        }
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.ResolveAsync(id, h.Status, resolution, root, me.UserId, Rv(input.RowVersion)))
                throw new ConflictException("Vấn đề vừa thay đổi. Tải lại rồi thử lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("RESOLVE", "ops.FieldIssue", id, new { h.Status }, new { Status = "RESOLVED", resolution, root });
        });
        if (h.CreatedBy != me.UserId)
            await notifications.NotifyAsync(me.TenantId, [h.CreatedBy], "FIELD_ISSUE", $"Vấn đề {h.IssueNo} đã được xử lý – chờ xác nhận", resolution, "ops.FieldIssue", id);
        return (await repo.GetAsync(me.TenantId, id, clock.Today))!;
    }

    public async Task<FieldIssueDetail> VerifyAsync(long id, IssueNoteInput input)
    {
        var h = await HeadAsync(id, Permissions.Construction.IssueVerify);
        if (h.Status != "RESOLVED") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ xác nhận được vấn đề đã xử lý.");
        if (h.ResolvedBy == me.UserId) throw new BusinessRuleException("FOUR_EYES", "Người xử lý không tự xác nhận kết quả của mình.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.VerifyAsync(id, me.UserId, Rv(input.RowVersion)))
                throw new ConflictException("Vấn đề vừa thay đổi. Tải lại rồi thử lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("VERIFY", "ops.FieldIssue", id, new { h.Status }, new { Status = "VERIFIED", input.Note });
        });
        return (await repo.GetAsync(me.TenantId, id, clock.Today))!;
    }

    /// <summary>The verifier does not accept the resolution: back to IN_PROGRESS with the reason; the next resolution is recorded afresh.</summary>
    public async Task<FieldIssueDetail> ReturnAsync(long id, IssueNoteInput input)
    {
        var h = await HeadAsync(id, Permissions.Construction.IssueVerify);
        if (h.Status != "RESOLVED") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ trả lại được vấn đề đã xử lý.");
        if (h.ResolvedBy == me.UserId) throw new BusinessRuleException("FOUR_EYES", "Người xử lý không tự đánh giá kết quả của mình.");
        var note = AdminService.Required(input.Note, "note", 1000);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.ReturnAsync(id, note, me.UserId, Rv(input.RowVersion)))
                throw new ConflictException("Vấn đề vừa thay đổi. Tải lại rồi thử lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("RETURN", "ops.FieldIssue", id, new { h.Status }, new { Status = "IN_PROGRESS", note });
        });
        var to = new[] { h.ResolvedBy, h.AssigneeUserId }.OfType<long>().Where(u => u != me.UserId).Distinct().ToList();
        if (to.Count > 0) await notifications.NotifyAsync(me.TenantId, to, "FIELD_ISSUE", $"Vấn đề {h.IssueNo} bị trả lại", note, "ops.FieldIssue", id);
        return (await repo.GetAsync(me.TenantId, id, clock.Today))!;
    }

    public async Task<FieldIssueDetail> CancelAsync(long id, IssueNoteInput input)
    {
        var h = await HeadAsync(id, Permissions.Construction.IssueManage);
        if (!FieldIssueValues.Working.Contains(h.Status)) throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ hủy được vấn đề đang mở/đang xử lý.");
        var note = AdminService.Required(input.Note, "note", 1000);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetStatusAsync(id, h.Status, "CANCELLED", me.UserId, Rv(input.RowVersion), note))
                throw new ConflictException("Vấn đề vừa thay đổi. Tải lại rồi thử lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("CANCEL", "ops.FieldIssue", id, new { h.Status }, new { Status = "CANCELLED", note });
        });
        return (await repo.GetAsync(me.TenantId, id, clock.Today))!;
    }

    // ---- photos ----------------------------------------------------------------------------------------------------------------

    public async Task<SitePhotoDto> AddIssuePhotoAsync(long issueId, PhotoMeta meta, IncomingFile file)
    {
        var h = await HeadAsync(issueId, Permissions.Construction.IssueReport);
        if (h.Status is "VERIFIED" or "CANCELLED") throw new BusinessRuleException("ISSUE_LOCKED", "Vấn đề đã đóng, không thêm ảnh được.");
        var stage = meta.Stage ?? "BEFORE";
        if (stage == "AFTER" && h.Status == "RESOLVED") throw new BusinessRuleException("ISSUE_LOCKED", "Ảnh sau xử lý phải được thêm trước khi ghi nhận đã xử lý.");
        return await StorePhotoAsync(h.ProjectId, issueId, h.IssueNo, meta, stage, file);
    }

    public async Task<SitePhotoDto> AddProjectPhotoAsync(long projectId, PhotoMeta meta, IncomingFile file)
    {
        await ProjectAsync(projectId, Permissions.Construction.IssueReport);
        if (meta.SiteDiaryId is { } d && !await repo.DiaryInProjectAsync(projectId, d)) throw ValidationException.For("siteDiaryId", "Nhật ký không thuộc dự án.");
        if (meta.WbsItemId is { } w && !await repo.WbsInProjectAsync(projectId, w)) throw ValidationException.For("wbsItemId", "Hạng mục WBS không thuộc dự án hoặc đang ngừng sử dụng.");
        return await StorePhotoAsync(projectId, null, null, meta, "GENERAL", file);
    }

    private async Task<SitePhotoDto> StorePhotoAsync(long projectId, long? issueId, string? issueNo, PhotoMeta meta, string stage, IncomingFile file)
    {
        if (!FieldIssueValues.PhotoStages.Contains(stage)) throw ValidationException.For("stage", "Giai đoạn ảnh không hợp lệ.");
        if ((meta.Latitude is null) != (meta.Longitude is null) || meta.Latitude is < -90 or > 90 || meta.Longitude is < -180 or > 180)
            throw ValidationException.For("latitude", "Tọa độ không hợp lệ.");
        if (meta.TakenAt is { } t && t > clock.UtcNow.AddMinutes(5)) throw ValidationException.For("takenAt", "Thời điểm chụp không được ở tương lai.");
        var client = AdminService.Optional(meta.ClientRequestId, "clientRequestId", 64);
        if (client is not null && !System.Text.RegularExpressions.Regex.IsMatch(client, "^[A-Za-z0-9_-]{8,64}$"))
            throw ValidationException.For("clientRequestId", "Mã yêu cầu không hợp lệ.");
        if (client is not null && await repo.PhotoByClientRequestAsync(me.TenantId, client) is { } existing)
        {
            var same = (await repo.PhotoAsync(me.TenantId, existing))!;
            if (same.ProjectId != projectId || same.FieldIssueId != issueId) throw new ConflictException("Mã yêu cầu đã được dùng cho ảnh khác.", "CLIENT_REQUEST_REUSED");
            return same;
        }
        var caption = AdminService.Optional(meta.Caption, "caption", 500);
        var clean = meta with { Caption = caption, ClientRequestId = client };
        var id = await db.InTransactionAsync(async () =>
        {
            var docId = await documents.StoreAttachmentAsync(
                new UploadMeta(caption ?? (issueNo is null ? "Ảnh hiện trường" : $"Ảnh {issueNo} ({stage})"), "PHOTO", projectId, null, "INTERNAL", "site-photo",
                    null, issueId is null ? (meta.SiteDiaryId is null ? null : "ops.SiteDiary") : "ops.FieldIssue", issueId ?? meta.SiteDiaryId),
                file, DocumentService.ImageExtensions);
            var photoId = await repo.InsertPhotoAsync(me.TenantId, projectId, docId, issueId, clean, stage, me.UserId);
            await audit.WriteAsync("ADD_PHOTO", "ops.SitePhoto", photoId, null, new { projectId, issueId, stage, docId });
            return photoId;
        });
        return (await repo.PhotoAsync(me.TenantId, id))!;
    }

    public async Task<PagedResult<SitePhotoDto>> PhotosAsync(long projectId, SitePhotoQuery q)
    {
        await ProjectAsync(projectId, Permissions.Project.View);
        return await repo.PhotosAsync(projectId, q);
    }

    public async Task<FileDownload> PhotoFileAsync(long photoId)
    {
        await authz.EnsurePermissionAsync(Permissions.Project.View);
        var p = await repo.PhotoAsync(me.TenantId, photoId) ?? throw new NotFoundException("Ảnh", photoId);
        await authz.EnsureProjectAccessAsync(p.ProjectId, Permissions.Project.View);
        if (await projects.ProjectAsync(me.TenantId, me.CompanyId, p.ProjectId) is null) throw new NotFoundException("Ảnh", photoId);
        return await documents.OpenAttachmentAsync(p.DocumentId);
    }
}
