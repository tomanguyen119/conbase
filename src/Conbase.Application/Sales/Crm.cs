using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Partners;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Sales;

public sealed class OpportunityQuery : ListQuery
{
    public string? Stage { get; set; }
    public long? OwnerUserId { get; set; }
    public long? CustomerPartnerId { get; set; }
}

public sealed record OpportunityListItem(long Id, string OpportunityCode, string OpportunityName, long CustomerPartnerId, string CustomerName,
    decimal EstimatedValue, decimal WinProbability, decimal ExpectedRevenue, DateOnly? ExpectedAwardDate, long OwnerUserId, string OwnerName, string Stage,
    int OpenActivities);

public sealed record ActivityDto(long Id, string ActivityType, string Subject, string? Description, long? PartnerId, string? PartnerName, long? ContactId,
    string? ContactName, long? OpportunityId, string? OpportunityName, DateTime? ScheduledAt, DateTime? CompletedAt, long OwnerUserId, string OwnerName,
    string? Outcome, string Status);

public sealed record LinkedTenderDto(long Id, string PackageCode, string PackageName, decimal? BidPrice, string Status);

public sealed record OpportunityDetail(long Id, string OpportunityCode, string OpportunityName, long CustomerPartnerId, string CustomerName,
    long? InvestorPartnerId, string? InvestorName, long? ContactId, string? ContactName, long? SourceId, string? SourceName, long? ProjectTypeId,
    string? ProjectTypeName, string? Location, decimal EstimatedValue, decimal WinProbability, decimal ExpectedRevenue, DateOnly? ExpectedAwardDate,
    long OwnerUserId, string OwnerName, string Stage, string? LostReason, long? ConvertedProjectId, string? ConvertedProjectCode, string? Description,
    string RowVersion, DateTime CreatedAt, IReadOnlyList<ActivityDto> Activities, IReadOnlyList<LinkedTenderDto> Tenders);

public sealed record OpportunityInput(string? OpportunityCode, string OpportunityName, long CustomerPartnerId, long? InvestorPartnerId, long? ContactId,
    long? SourceId, long? ProjectTypeId, string? Location, decimal EstimatedValue, decimal WinProbability, DateOnly? ExpectedAwardDate, long? OwnerUserId,
    string? Description, string? RowVersion = null);

public sealed record StageInput(string Stage, string? LostReason, long? ConvertedProjectId);
public sealed record PipelineStage(string Stage, int Count, decimal EstimatedValue, decimal ExpectedRevenue);

public sealed class ActivityQuery : ListQuery
{
    public long? OpportunityId { get; set; }
    public long? PartnerId { get; set; }
    public bool Mine { get; set; }
}

public sealed record ActivityInput(string ActivityType, string Subject, string? Description, long? PartnerId, long? ContactId, long? OpportunityId,
    DateTime? ScheduledAt, long? OwnerUserId);
public sealed record CompleteActivityInput(string? Outcome, bool Cancel = false);

public interface ICrmRepository
{
    Task<PagedResult<OpportunityListItem>> ListAsync(long tenantId, long companyId, OpportunityQuery q);
    Task<OpportunityDetail?> GetAsync(long tenantId, long companyId, long id);
    Task<bool> CodeExistsAsync(long companyId, string code, long? excludeId);
    Task<long> InsertAsync(long tenantId, long companyId, OpportunityInput input, long ownerId, long userId);
    Task<bool> UpdateAsync(long tenantId, long companyId, long id, OpportunityInput input, long ownerId, byte[] rowVersion, long userId);
    Task SetStageAsync(long id, string stage, string? lostReason, long? projectId, decimal? probability, long userId);
    Task<IReadOnlyList<PipelineStage>> PipelineAsync(long tenantId, long companyId);
    Task<bool> ContactOfPartnerAsync(long contactId, long partnerId);
    Task<bool> LookupValidAsync(long tenantId, long id, string typeCode);
    Task<bool> InternalUserAsync(long tenantId, long userId);
    Task<bool> ProjectInCompanyAsync(long tenantId, long companyId, long projectId);

    Task<PagedResult<ActivityDto>> ListActivitiesAsync(long tenantId, long companyId, ActivityQuery q, long userId);
    Task<ActivityDto?> GetActivityAsync(long tenantId, long companyId, long id);
    Task<long> InsertActivityAsync(long tenantId, long companyId, ActivityInput input, long ownerId, long userId);
    Task SetActivityStatusAsync(long id, string status, string? outcome, long userId);
}

public sealed class CrmService(ICrmRepository repo, IPartnerRepository partners, ICurrentUser me, IAuthorizationService authz, IDbSession db,
    IAuditService audit, INumberingService numbering, INotificationService notifications)
{
    /// <summary>M-19: tender statuses in which the package is still running – its result decides WON / LOST of the opportunity.</summary>
    public static readonly string[] RunningTenderStatuses = [TenderStatus.Preparing, TenderStatus.PriceApproval, TenderStatus.Submitted, TenderStatus.Opened];

    private static readonly string[] ActivityTypes = ["CALL", "MEETING", "EMAIL", "VISIT", "TASK", "NOTE"];

    public async Task<PagedResult<OpportunityListItem>> ListAsync(OpportunityQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Crm.View);
        if (q.Stage is not null && !OpportunityStage.All.Contains(q.Stage)) throw ValidationException.For("stage", "Giai đoạn không hợp lệ.");
        return await repo.ListAsync(me.TenantId, me.CompanyId, q);
    }

    public async Task<IReadOnlyList<PipelineStage>> PipelineAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Crm.View);
        return await repo.PipelineAsync(me.TenantId, me.CompanyId);
    }

    public async Task<OpportunityDetail> GetAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Crm.View);
        return await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Cơ hội", id);
    }

    public async Task<OpportunityDetail> CreateAsync(OpportunityInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Crm.Manage);
        var (clean, owner) = await ValidateAsync(input, null);
        var id = await db.InTransactionAsync(async () =>
        {
            var code = clean.OpportunityCode ?? await numbering.NextAsync("OPPORTUNITY", "CH");
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, clean with { OpportunityCode = code }, owner, me.UserId);
            await audit.WriteAsync("CREATE", "crm.Opportunity", newId, null, clean with { OpportunityCode = code });
            return newId;
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<OpportunityDetail> UpdateAsync(long id, OpportunityInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Crm.Manage);
        var before = await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Cơ hội", id);
        if (OpportunityStage.Closed.Contains(before.Stage)) throw new BusinessRuleException("OPPORTUNITY_CLOSED", "Cơ hội đã kết thúc, không thể chỉnh sửa.");
        var (clean, owner) = await ValidateAsync(input with { OpportunityCode = input.OpportunityCode ?? before.OpportunityCode }, id);
        var rv = PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateAsync(me.TenantId, me.CompanyId, id, clean, owner, rv, me.UserId))
                throw new ConflictException("Cơ hội đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE", "crm.Opportunity", id, before, clean);
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<OpportunityDetail> ChangeStageAsync(long id, StageInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Crm.Manage);
        var o = await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Cơ hội", id);
        if (!OpportunityStage.All.Contains(input.Stage)) throw ValidationException.For("stage", "Giai đoạn không hợp lệ.");
        if (OpportunityStage.Closed.Contains(o.Stage)) throw new BusinessRuleException("OPPORTUNITY_CLOSED", "Cơ hội đã kết thúc.");
        if (input.Stage == o.Stage) return o;
        // M-19: while a linked tender package is running, WON / LOST come from its result (RecordResultAsync), never by hand
        if (input.Stage is "WON" or "LOST" && o.Tenders.FirstOrDefault(t => RunningTenderStatuses.Contains(t.Status)) is { } running)
            throw new BusinessRuleException("OPPORTUNITY_TENDER_ACTIVE",
                $"Cơ hội đang có gói thầu {running.PackageCode} chưa có kết quả – kết quả Thắng/Thua được cập nhật khi ghi kết quả gói thầu.");
        var reason = AdminService.Optional(input.LostReason, "lostReason", 1000);
        if (input.Stage is "LOST" or "CANCELLED" && reason is null) throw ValidationException.For("lostReason", "Vui lòng nhập lý do.");
        if (input.ConvertedProjectId is { } pid)
        {
            if (input.Stage != "WON") throw ValidationException.For("convertedProjectId", "Chỉ gắn dự án khi cơ hội thắng.");
            if (!await repo.ProjectInCompanyAsync(me.TenantId, me.CompanyId, pid)) throw ValidationException.For("convertedProjectId", "Dự án không hợp lệ.");
        }
        decimal? probability = input.Stage switch { "WON" => 100m, "LOST" or "CANCELLED" => 0m, _ => null };
        await db.InTransactionAsync(async () =>
        {
            await repo.SetStageAsync(id, input.Stage, reason, input.ConvertedProjectId, probability, me.UserId);
            await audit.WriteAsync("CHANGE_STAGE", "crm.Opportunity", id, new { o.Stage }, new { input.Stage, reason, input.ConvertedProjectId });
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    /// <summary>
    /// Used by the tender module when the result of a linked tender is recorded. An open opportunity takes the result. M-19: an opportunity
    /// already closed with the same result is left as it is; one closed with a DIFFERENT result (or cancelled) is not overwritten and not skipped
    /// silently either – the conflict is written to the audit log (TENDER_RESULT_CONFLICT) and the opportunity owner is notified.
    /// </summary>
    internal async Task CloseFromTenderAsync(long opportunityId, bool won, string? note, long? tenderId = null, string? tenderCode = null)
    {
        var o = await repo.GetAsync(me.TenantId, me.CompanyId, opportunityId);
        if (o is null) return;
        var stage = won ? "WON" : "LOST";
        if (OpportunityStage.Closed.Contains(o.Stage))
        {
            if (o.Stage == stage) return;
            await audit.WriteAsync("TENDER_RESULT_CONFLICT", "crm.Opportunity", opportunityId, new { o.Stage, o.LostReason },
                new { TenderResult = stage, TenderPackageId = tenderId, PackageCode = tenderCode, note, OpportunityStage = o.Stage });
            await notifications.NotifyAsync(me.TenantId, [o.OwnerUserId], "CRM",
                $"Kết quả gói thầu {tenderCode} ({(won ? "Trúng thầu" : "Trượt thầu")}) khác kết quả cơ hội {o.OpportunityCode} ({o.Stage})",
                "Cơ hội đã đóng trước khi có kết quả gói thầu nên không được cập nhật tự động. Vui lòng kiểm tra và điều chỉnh báo cáo kinh doanh.",
                "crm.Opportunity", opportunityId);
            return;
        }
        await repo.SetStageAsync(opportunityId, stage, won ? null : note ?? "Trượt thầu", null, won ? 100m : 0m, me.UserId);
        await audit.WriteAsync("CHANGE_STAGE", "crm.Opportunity", opportunityId, new { o.Stage }, new { Stage = stage, source = "TENDER_RESULT" });
    }

    // ------------------------------------------------------------ activities
    public async Task<PagedResult<ActivityDto>> ListActivitiesAsync(ActivityQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Crm.View);
        if (q.Status is not null && q.Status is not ("PLANNED" or "DONE" or "CANCELLED")) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        return await repo.ListActivitiesAsync(me.TenantId, me.CompanyId, q, me.UserId);
    }

    public async Task<ActivityDto> CreateActivityAsync(ActivityInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Crm.ActivityManage);
        if (!ActivityTypes.Contains(input.ActivityType)) throw ValidationException.For("activityType", "Loại hoạt động không hợp lệ.");
        var clean = input with { Subject = AdminService.Required(input.Subject, "subject"), Description = AdminService.Optional(input.Description, "description", 4000) };
        if (clean.OpportunityId is { } oid)
        {
            var o = await repo.GetAsync(me.TenantId, me.CompanyId, oid) ?? throw ValidationException.For("opportunityId", "Cơ hội không hợp lệ.");
            clean = clean with { PartnerId = clean.PartnerId ?? o.CustomerPartnerId };
        }
        if (clean.PartnerId is null && clean.OpportunityId is null) throw ValidationException.For("partnerId", "Chọn khách hàng hoặc cơ hội.");
        if (clean.PartnerId is { } pid && await partners.GetAsync(me.TenantId, pid) is null) throw ValidationException.For("partnerId", "Đối tác không tồn tại.");
        if (clean.ContactId is { } cid && (clean.PartnerId is null || !await repo.ContactOfPartnerAsync(cid, clean.PartnerId.Value)))
            throw ValidationException.For("contactId", "Người liên hệ không thuộc đối tác.");
        var owner = clean.OwnerUserId ?? me.UserId;
        if (!await repo.InternalUserAsync(me.TenantId, owner)) throw ValidationException.For("ownerUserId", "Người phụ trách không hợp lệ.");
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertActivityAsync(me.TenantId, me.CompanyId, clean, owner, me.UserId);
            await audit.WriteAsync("CREATE", "crm.Activity", newId, null, clean);
            return newId;
        });
        return (await repo.GetActivityAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<ActivityDto> CompleteActivityAsync(long id, CompleteActivityInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Crm.ActivityManage);
        var a = await repo.GetActivityAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Hoạt động", id);
        if (a.Status != "PLANNED") throw new BusinessRuleException("ACTIVITY_CLOSED", "Hoạt động đã kết thúc.");
        var outcome = AdminService.Optional(input.Outcome, "outcome", 1000);
        if (!input.Cancel && outcome is null) throw ValidationException.For("outcome", "Nhập kết quả hoạt động.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetActivityStatusAsync(id, input.Cancel ? "CANCELLED" : "DONE", outcome, me.UserId);
            await audit.WriteAsync(input.Cancel ? "CANCEL" : "COMPLETE", "crm.Activity", id, new { a.Status }, new { outcome });
        });
        return (await repo.GetActivityAsync(me.TenantId, me.CompanyId, id))!;
    }

    private async Task<(OpportunityInput, long Owner)> ValidateAsync(OpportunityInput i, long? id)
    {
        var clean = i with
        {
            OpportunityCode = string.IsNullOrWhiteSpace(i.OpportunityCode) ? null : AdminService.NormalizeCode(i.OpportunityCode, "opportunityCode"),
            OpportunityName = AdminService.Required(i.OpportunityName, "opportunityName"), Location = AdminService.Optional(i.Location, "location", 255),
            Description = AdminService.Optional(i.Description, "description", 20000),
        };
        if (clean.EstimatedValue < 0) throw ValidationException.For("estimatedValue", "Giá trị không được âm.");
        if (clean.WinProbability is < 0 or > 100) throw ValidationException.For("winProbability", "Xác suất từ 0 đến 100%.");
        if (clean.OpportunityCode is not null && await repo.CodeExistsAsync(me.CompanyId, clean.OpportunityCode, id)) throw ValidationException.For("opportunityCode", "Mã cơ hội đã tồn tại.");
        var customer = await partners.GetAsync(me.TenantId, clean.CustomerPartnerId);
        if (customer is null || customer.Status != "ACTIVE" || !(customer.IsCustomer || customer.IsInvestor))
            throw ValidationException.For("customerPartnerId", "Khách hàng phải là đối tác đang hoạt động có vai trò Khách hàng/Chủ đầu tư.");
        if (clean.InvestorPartnerId is { } inv && await partners.GetAsync(me.TenantId, inv) is not { IsInvestor: true })
            throw ValidationException.For("investorPartnerId", "Chủ đầu tư không hợp lệ.");
        if (clean.ContactId is { } c && !await repo.ContactOfPartnerAsync(c, clean.CustomerPartnerId)) throw ValidationException.For("contactId", "Người liên hệ không thuộc khách hàng.");
        if (clean.SourceId is { } s && !await repo.LookupValidAsync(me.TenantId, s, "LEAD_SOURCE")) throw ValidationException.For("sourceId", "Nguồn không hợp lệ.");
        if (clean.ProjectTypeId is { } t && !await repo.LookupValidAsync(me.TenantId, t, "PROJECT_TYPE")) throw ValidationException.For("projectTypeId", "Loại dự án không hợp lệ.");
        var owner = clean.OwnerUserId ?? me.UserId;
        if (!await repo.InternalUserAsync(me.TenantId, owner)) throw ValidationException.For("ownerUserId", "Người phụ trách không hợp lệ.");
        return (clean, owner);
    }
}
