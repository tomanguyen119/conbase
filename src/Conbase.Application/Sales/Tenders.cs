using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Partners;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Sales;

public sealed class TenderQuery : ListQuery
{
    public long? OpportunityId { get; set; }
}

public sealed record TenderListItem(long Id, string PackageCode, string PackageName, long InvestorPartnerId, string InvestorName, decimal EstimatedValue,
    decimal? BidPrice, DateTime? SubmissionDeadline, long OwnerUserId, string OwnerName, string Status, int TasksDone, int TasksTotal);

public sealed record TenderTaskDto(long Id, string Title, long? AssigneeUserId, string? AssigneeName, DateOnly? DueDate, DateTime? DoneAt, string Status);
public sealed record PriceRevisionDto(long Id, int RevisionNo, long? EstimateId, string? EstimateNo, decimal BidPrice, decimal DiscountPct, string? Reason,
    long? WorkflowInstanceId, string Status, DateTime CreatedAt, string? CreatedByName);
public sealed record CompetitorDto(long Id, long? PartnerId, string CompetitorName, decimal? BidPrice, decimal? TechnicalScore, int? Rank, bool IsWinner, string? Note);
public sealed record LinkedBoqDto(long Id, string BoqNo, string BoqName, int VersionNo, decimal TotalAmount, string Status);

public sealed record TenderDetail(long Id, string PackageCode, string PackageName, long? ProjectId, string? ProjectCode, long? OpportunityId,
    string? OpportunityName, long InvestorPartnerId, string InvestorName, decimal EstimatedValue, decimal PlannedBudget, decimal BidSecurityAmount,
    DateOnly? IssueDate, DateTime? SubmissionDeadline, DateTime? OpeningDate, long OwnerUserId, string OwnerName, string? ContractType, decimal? BidPrice,
    DateTime? BidPriceApprovedAt, DateOnly? ResultDate, string? ResultNote, string Status, string RowVersion, DateTime CreatedAt,
    IReadOnlyList<TenderTaskDto> Tasks, IReadOnlyList<PriceRevisionDto> Revisions, IReadOnlyList<CompetitorDto> Competitors, IReadOnlyList<LinkedBoqDto> Boqs);

public sealed record TenderInput(string? PackageCode, string PackageName, long? ProjectId, long? OpportunityId, long InvestorPartnerId, decimal EstimatedValue,
    decimal PlannedBudget, decimal BidSecurityAmount, DateOnly? IssueDate, DateTime? SubmissionDeadline, DateTime? OpeningDate, long? OwnerUserId,
    string? ContractType, string? RowVersion = null);
public sealed record TenderTaskInput(string Title, long? AssigneeUserId, DateOnly? DueDate);
public sealed record TenderTaskStatusInput(string Status);
public sealed record PriceRevisionInput(long? EstimateId, decimal BidPrice, decimal DiscountPct, string? Reason);
public sealed record CompetitorInput(long? PartnerId, string? CompetitorName, decimal? BidPrice, decimal? TechnicalScore, int? Rank, bool IsWinner, string? Note);
public sealed record TenderResultInput(string Result, DateOnly ResultDate, string? ResultNote);

public sealed record RevisionRow(long Id, long TenantId, long TenderPackageId, int RevisionNo, decimal BidPrice, string Status);
public sealed record EstimateRef(long Id, long? TenderPackageId, string Status);

public interface ITenderRepository
{
    Task<PagedResult<TenderListItem>> ListAsync(long tenantId, long companyId, TenderQuery q);
    Task<TenderDetail?> GetAsync(long tenantId, long companyId, long id);
    Task<bool> CodeExistsAsync(long companyId, string code, long? excludeId);
    Task<long> InsertAsync(long tenantId, long companyId, TenderInput input, long ownerId, long userId);
    Task<bool> UpdateAsync(long tenantId, long companyId, long id, TenderInput input, long ownerId, byte[] rowVersion, long userId);
    Task SetStatusAsync(long id, string status, long userId);
    Task SetResultAsync(long id, string status, DateOnly resultDate, string? note, long userId);
    /// <summary>Attaches the project created from a won package. False when the package already has a project (concurrent call).</summary>
    Task<bool> AttachProjectAsync(long id, long projectId, long userId);
    Task<bool> LinkOpportunityProjectAsync(long opportunityId, long projectId, long userId);
    Task SetApprovedPriceAsync(long id, decimal price, DateTime approvedAt, long userId);
    Task<bool> OpportunityInCompanyAsync(long tenantId, long companyId, long id);

    Task<long> InsertTaskAsync(long tenantId, long packageId, TenderTaskInput input, long userId);
    Task<bool> SetTaskStatusAsync(long packageId, long taskId, string status, long userId);
    Task<bool> DeleteTaskAsync(long packageId, long taskId);

    Task<int> NextRevisionNoAsync(long packageId);
    Task<long> InsertRevisionAsync(long tenantId, long packageId, int revisionNo, PriceRevisionInput input, long userId);
    Task SetRevisionWorkflowAsync(long revisionId, long instanceId, string status);
    Task<RevisionRow?> GetRevisionAsync(long tenantId, long revisionId);
    Task SetRevisionStatusAsync(long revisionId, string status, long userId);
    Task<EstimateRef?> GetEstimateAsync(long tenantId, long companyId, long estimateId);

    Task<long> InsertCompetitorAsync(long tenantId, long packageId, CompetitorInput input, string name, long userId);
    Task<bool> DeleteCompetitorAsync(long packageId, long id);
}

public sealed class TenderService(ITenderRepository repo, IPartnerRepository partners, ICrmRepository crmRepo, CrmService crm, ICurrentUser me,
    IAuthorizationService authz, IDbSession db, IAuditService audit, INumberingService numbering, WorkflowService workflow, IClock clock, IBusinessEvents events,
    Projects.ProjectService projects, Tenders.IBidFloorRepository floors)
{
    private static readonly string[] ContractTypes = ["LUMP_SUM", "UNIT_PRICE", "COST_PLUS", "MIXED"];

    public async Task<PagedResult<TenderListItem>> ListAsync(TenderQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Tender.View);
        if (q.Status is not null && !TenderStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        return await repo.ListAsync(me.TenantId, me.CompanyId, q);
    }

    public async Task<TenderDetail> GetAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Tender.View);
        return await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Gói thầu", id);
    }

    public async Task<TenderDetail> CreateAsync(TenderInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Tender.Manage);
        var (clean, owner) = await ValidateAsync(input, null);
        var id = await db.InTransactionAsync(async () =>
        {
            var code = clean.PackageCode ?? await numbering.NextAsync("TENDER", "GT");
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, clean with { PackageCode = code }, owner, me.UserId);
            await audit.WriteAsync("CREATE", "tnd.TenderPackage", newId, null, clean with { PackageCode = code });
            await events.PublishAsync(AiOs.BusinessEventTypes.TenderCreated, "tnd.TenderPackage", newId,
                new { tenderPackageId = newId, packageCode = code, packageName = clean.PackageName }, null, $"tender:{newId}:created");
            return newId;
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<TenderDetail> UpdateAsync(long id, TenderInput input)
    {
        var t = await EditableAsync(id);
        var (clean, owner) = await ValidateAsync(input with { PackageCode = input.PackageCode ?? t.PackageCode }, id);
        var rv = PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateAsync(me.TenantId, me.CompanyId, id, clean, owner, rv, me.UserId))
                throw new ConflictException("Gói thầu đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE", "tnd.TenderPackage", id, t, clean);
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    // ------------------------------------------------------------ preparation checklist
    public async Task<TenderDetail> AddTaskAsync(long id, TenderTaskInput input)
    {
        _ = await EditableAsync(id);
        var clean = input with { Title = AdminService.Required(input.Title, "title") };
        if (clean.AssigneeUserId is { } u && !await crmRepo.InternalUserAsync(me.TenantId, u)) throw ValidationException.For("assigneeUserId", "Người thực hiện không hợp lệ.");
        await db.InTransactionAsync(async () =>
        {
            var taskId = await repo.InsertTaskAsync(me.TenantId, id, clean, me.UserId);
            await audit.WriteAsync("ADD_TASK", "tnd.TenderPackage", id, null, new { taskId, clean.Title });
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<TenderDetail> SetTaskStatusAsync(long id, long taskId, TenderTaskStatusInput input)
    {
        _ = await EditableAsync(id);
        if (input.Status is not ("TODO" or "IN_PROGRESS" or "DONE")) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetTaskStatusAsync(id, taskId, input.Status, me.UserId)) throw new NotFoundException("Công việc", taskId);
            await audit.WriteAsync("TASK_STATUS", "tnd.TenderPackage", id, null, new { taskId, input.Status });
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<TenderDetail> RemoveTaskAsync(long id, long taskId)
    {
        _ = await EditableAsync(id);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.DeleteTaskAsync(id, taskId)) throw new NotFoundException("Công việc", taskId);
            await audit.WriteAsync("REMOVE_TASK", "tnd.TenderPackage", id, new { taskId }, null);
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    // ------------------------------------------------------------ bid price approval (TENDER_PRICE workflow)
    public async Task<TenderDetail> SubmitPriceAsync(long id, PriceRevisionInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Tender.Manage);
        var t = await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Gói thầu", id);
        if (t.Status != TenderStatus.Preparing) throw new BusinessRuleException("INVALID_STATUS", "Chỉ trình giá khi gói thầu đang chuẩn bị hồ sơ.");
        if (input.BidPrice <= 0) throw ValidationException.For("bidPrice", "Giá dự thầu phải > 0.");
        if (input.DiscountPct is < 0 or > 100) throw ValidationException.For("discountPct", "Giảm giá từ 0 đến 100%.");
        if (input.EstimateId is { } eid)
        {
            var e = await repo.GetEstimateAsync(me.TenantId, me.CompanyId, eid) ?? throw ValidationException.For("estimateId", "Dự toán không tồn tại.");
            if (e.TenderPackageId != id) throw ValidationException.For("estimateId", "Dự toán không thuộc gói thầu này.");
            if (e.Status != "APPROVED") throw ValidationException.For("estimateId", "Dự toán chưa được phê duyệt.");
        }
        var clean = input with { Reason = AdminService.Optional(input.Reason, "reason", 2000) };
        // V079: internal bid floor – below it only with an approved exception covering the price
        var floor = await floors.CheckAsync(me.TenantId, id);
        var (below, covered) = Tenders.BidFloorRules.Evaluate(input.BidPrice, floor);
        if (below && !covered) throw new BusinessRuleException("BID_BELOW_FLOOR", Tenders.BidFloorRules.Message(input.BidPrice, floor.Floor!.Value));
        await db.InTransactionAsync(async () =>
        {
            var no = await repo.NextRevisionNoAsync(id);
            var revId = await repo.InsertRevisionAsync(me.TenantId, id, no, clean, me.UserId);
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.TenderPrice, revId, $"{t.PackageCode}-R{no}",
                $"Giá dự thầu {t.PackageCode} – {t.PackageName} (lần {no})", clean.BidPrice, t.ProjectId, null));
            await repo.SetRevisionWorkflowAsync(revId, instanceId, "PENDING_APPROVAL");
            await repo.SetStatusAsync(id, TenderStatus.PriceApproval, me.UserId);
            await audit.WriteAsync("SUBMIT_PRICE", "tnd.TenderPackage", id, null, new { revId, no, clean.BidPrice, clean.DiscountPct });
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    /// <summary>The bid can only be submitted at the approved price and before the deadline.</summary>
    public async Task<TenderDetail> SubmitBidAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Tender.Manage);
        var t = await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Gói thầu", id);
        if (t.Status != TenderStatus.Preparing) throw new BusinessRuleException("INVALID_STATUS", "Gói thầu không ở trạng thái chuẩn bị.");
        var latest = t.Revisions.OrderByDescending(r => r.RevisionNo).FirstOrDefault();
        if (t.BidPrice is null || latest is null || latest.Status != "APPROVED")
            throw new BusinessRuleException("PRICE_NOT_APPROVED", "Giá dự thầu chưa được phê duyệt.");
        if (t.SubmissionDeadline is { } d && clock.UtcNow > d) throw new BusinessRuleException("DEADLINE_PASSED", "Đã quá thời điểm đóng thầu.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetStatusAsync(id, TenderStatus.Submitted, me.UserId);
            await audit.WriteAsync("SUBMIT_BID", "tnd.TenderPackage", id, new { t.Status }, new { Status = TenderStatus.Submitted, t.BidPrice });
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<TenderDetail> RecordOpeningAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Tender.Manage);
        var t = await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Gói thầu", id);
        if (t.Status != TenderStatus.Submitted) throw new BusinessRuleException("INVALID_STATUS", "Chỉ ghi nhận mở thầu sau khi đã nộp hồ sơ.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetStatusAsync(id, TenderStatus.Opened, me.UserId);
            await audit.WriteAsync("OPENED", "tnd.TenderPackage", id, new { t.Status }, new { Status = TenderStatus.Opened });
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<TenderDetail> RecordResultAsync(long id, TenderResultInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Tender.Manage);
        var t = await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Gói thầu", id);
        if (t.Status is not (TenderStatus.Submitted or TenderStatus.Opened)) throw new BusinessRuleException("INVALID_STATUS", "Chỉ ghi kết quả cho gói đã nộp thầu.");
        if (input.Result is not (TenderStatus.Won or TenderStatus.Lost)) throw ValidationException.For("result", "Kết quả phải là Trúng thầu hoặc Trượt thầu.");
        var note = AdminService.Optional(input.ResultNote, "resultNote", 2000);
        if (input.Result == TenderStatus.Lost && note is null) throw ValidationException.For("resultNote", "Nhập lý do trượt thầu (phục vụ rút kinh nghiệm).");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetResultAsync(id, input.Result, input.ResultDate, note, me.UserId);
            if (t.OpportunityId is { } oid) await crm.CloseFromTenderAsync(oid, input.Result == TenderStatus.Won, note, id, t.PackageCode);
            await audit.WriteAsync("RESULT", "tnd.TenderPackage", id, new { t.Status }, new { input.Result, input.ResultDate, note });
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    /// <summary>
    /// Won package → construction: creates the project (PLANNING) for the package. The investor and opportunity are taken from the package, not from the
    /// request; everything else is the normal project input and validation. The package then points to the project, so the investor contract signed
    /// for the package belongs to it.
    /// </summary>
    public async Task<Projects.ProjectDetail> CreateProjectAsync(long id, Projects.ProjectInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Tender.Manage);
        await authz.EnsurePermissionAsync(Permissions.Project.Create);
        var t = await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Gói thầu", id);
        if (t.Status != TenderStatus.Won) throw new BusinessRuleException("TENDER_NOT_WON", "Chỉ khởi tạo dự án từ gói thầu đã trúng.");
        if (t.ProjectId is not null) throw new ConflictException($"Gói thầu đã có dự án {t.ProjectCode}.", "TENDER_HAS_PROJECT");
        return await db.InTransactionAsync(async () =>
        {
            var p = await projects.CreateAsync(input with { InvestorPartnerId = t.InvestorPartnerId, OpportunityId = t.OpportunityId });
            if (!await repo.AttachProjectAsync(id, p.Id, me.UserId)) throw new ConflictException("Gói thầu vừa được gắn dự án khác. Vui lòng tải lại.", "TENDER_HAS_PROJECT");
            await audit.WriteAsync("CREATE_PROJECT", "tnd.TenderPackage", id, new { ProjectId = (long?)null }, new { ProjectId = p.Id, p.ProjectCode });
            // the opportunity of the package records the project it turned into (unless it already points to one)
            if (t.OpportunityId is { } oid && await repo.LinkOpportunityProjectAsync(oid, p.Id, me.UserId))
                await audit.WriteAsync("CONVERT", "crm.Opportunity", oid, new { ConvertedProjectId = (long?)null }, new { ConvertedProjectId = p.Id, p.ProjectCode });
            return p;
        });
    }

    public async Task<TenderDetail> CancelAsync(long id, string? reason)
    {
        await authz.EnsurePermissionAsync(Permissions.Tender.Manage);
        var t = await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Gói thầu", id);
        if (t.Status is TenderStatus.Won or TenderStatus.Lost or TenderStatus.Cancelled) throw new BusinessRuleException("TENDER_FINAL", "Gói thầu đã kết thúc.");
        if (t.Status == TenderStatus.PriceApproval) throw new BusinessRuleException("PRICE_PENDING", "Giá dự thầu đang chờ duyệt – hãy hủy quy trình trước.");
        var r = AdminService.Required(reason, "reason", 2000);
        await db.InTransactionAsync(async () =>
        {
            await repo.SetResultAsync(id, TenderStatus.Cancelled, clock.Today, r, me.UserId);
            await audit.WriteAsync("CANCEL", "tnd.TenderPackage", id, new { t.Status }, new { Status = TenderStatus.Cancelled, r });
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    // ------------------------------------------------------------ competitors
    public async Task<TenderDetail> AddCompetitorAsync(long id, CompetitorInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Tender.Manage);
        var t = await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Gói thầu", id);
        if (t.Status == TenderStatus.Cancelled) throw new BusinessRuleException("TENDER_FINAL", "Gói thầu đã hủy.");
        string name;
        if (input.PartnerId is { } pid)
        {
            var p = await partners.GetAsync(me.TenantId, pid) ?? throw ValidationException.For("partnerId", "Đối tác không tồn tại.");
            name = p.PartnerName;
        }
        else name = AdminService.Required(input.CompetitorName, "competitorName");
        if (input.BidPrice is < 0) throw ValidationException.For("bidPrice", "Giá không được âm.");
        if (input.TechnicalScore is < 0 or > 100) throw ValidationException.For("technicalScore", "Điểm kỹ thuật từ 0 đến 100.");
        if (input.Rank is < 1) throw ValidationException.For("rank", "Thứ hạng ≥ 1.");
        var clean = input with { Note = AdminService.Optional(input.Note, "note", 1000) };
        await db.InTransactionAsync(async () =>
        {
            var cid = await repo.InsertCompetitorAsync(me.TenantId, id, clean, name, me.UserId);
            await audit.WriteAsync("ADD_COMPETITOR", "tnd.TenderPackage", id, null, new { cid, name, clean.BidPrice });
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<TenderDetail> RemoveCompetitorAsync(long id, long competitorId)
    {
        await authz.EnsurePermissionAsync(Permissions.Tender.Manage);
        _ = await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Gói thầu", id);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.DeleteCompetitorAsync(id, competitorId)) throw new NotFoundException("Đối thủ", competitorId);
            await audit.WriteAsync("REMOVE_COMPETITOR", "tnd.TenderPackage", id, new { competitorId }, null);
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    private async Task<TenderDetail> EditableAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Tender.Manage);
        var t = await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Gói thầu", id);
        if (t.Status is not (TenderStatus.Preparing or TenderStatus.PriceApproval))
            throw new BusinessRuleException("TENDER_LOCKED", "Hồ sơ đã nộp/đã kết thúc – không chỉnh sửa được.");
        return t;
    }

    private async Task<(TenderInput, long Owner)> ValidateAsync(TenderInput i, long? id)
    {
        var clean = i with
        {
            PackageCode = string.IsNullOrWhiteSpace(i.PackageCode) ? null : AdminService.NormalizeCode(i.PackageCode, "packageCode"),
            PackageName = AdminService.Required(i.PackageName, "packageName"),
        };
        if (clean.EstimatedValue < 0 || clean.PlannedBudget < 0 || clean.BidSecurityAmount < 0) throw ValidationException.For("estimatedValue", "Giá trị không được âm.");
        if (clean.ContractType is not null && !ContractTypes.Contains(clean.ContractType)) throw ValidationException.For("contractType", "Loại hợp đồng không hợp lệ.");
        if (clean.SubmissionDeadline is { } s && clean.OpeningDate is { } o && o < s) throw ValidationException.For("openingDate", "Thời điểm mở thầu phải sau thời điểm đóng thầu.");
        if (clean.PackageCode is not null && await repo.CodeExistsAsync(me.CompanyId, clean.PackageCode, id)) throw ValidationException.For("packageCode", "Mã gói thầu đã tồn tại.");
        var investor = await partners.GetAsync(me.TenantId, clean.InvestorPartnerId);
        if (investor is null || !(investor.IsInvestor || investor.IsCustomer)) throw ValidationException.For("investorPartnerId", "Bên mời thầu phải là Chủ đầu tư/Khách hàng.");
        if (clean.OpportunityId is { } opp && !await repo.OpportunityInCompanyAsync(me.TenantId, me.CompanyId, opp)) throw ValidationException.For("opportunityId", "Cơ hội không hợp lệ.");
        if (clean.ProjectId is { } prj && !await crmRepo.ProjectInCompanyAsync(me.TenantId, me.CompanyId, prj)) throw ValidationException.For("projectId", "Dự án không hợp lệ.");
        var owner = clean.OwnerUserId ?? me.UserId;
        if (!await crmRepo.InternalUserAsync(me.TenantId, owner)) throw ValidationException.For("ownerUserId", "Người phụ trách không hợp lệ.");
        return (clean, owner);
    }
}

/// <summary>TENDER_PRICE approval: the approved revision becomes the package's bid price.</summary>
public sealed class TenderPriceHandler(ITenderRepository repo, IAuditService audit, ICurrentUser me, IAuthorizationService authz, IClock clock) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.TenderPrice;

    public async Task<bool> CanViewDocumentAsync(long documentId) =>
        await repo.GetRevisionAsync(me.TenantId, documentId) is not null && await authz.HasPermissionAsync(Permissions.Tender.View);

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        var rev = await repo.GetRevisionAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Lần trình giá", instance.DocumentId);
        await repo.SetRevisionStatusAsync(rev.Id, "APPROVED", me.UserId);
        await repo.SetApprovedPriceAsync(rev.TenderPackageId, rev.BidPrice, clock.UtcNow, me.UserId);
        await audit.WriteAsync("PRICE_APPROVED", "tnd.TenderPackage", rev.TenderPackageId, null, new { revisionId = rev.Id, rev.BidPrice, WorkflowInstanceId = instance.Id });
    }

    public Task OnRejectedAsync(InstanceRow instance) => CloseAsync(instance);
    public Task OnReturnedAsync(InstanceRow instance) => CloseAsync(instance);
    public Task OnCancelledAsync(InstanceRow instance) => CloseAsync(instance);

    private async Task CloseAsync(InstanceRow instance)
    {
        var rev = await repo.GetRevisionAsync(me.TenantId, instance.DocumentId);
        if (rev is null) return;
        await repo.SetRevisionStatusAsync(rev.Id, "REJECTED", me.UserId);
        await repo.SetStatusAsync(rev.TenderPackageId, TenderStatus.Preparing, me.UserId);
        await audit.WriteAsync("PRICE_NOT_APPROVED", "tnd.TenderPackage", rev.TenderPackageId, null, new { revisionId = rev.Id, instance.Status });
    }
}
