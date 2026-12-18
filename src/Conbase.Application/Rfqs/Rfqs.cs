using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Rfqs;

// ------------------------------------------------------------------ internal DTOs
public sealed class RfqQuery : ListQuery
{
    public long? ProjectId { get; set; }
}

public sealed record RfqListItem(long Id, string RfqNo, string Title, string RfqType, long ProjectId, string ProjectCode, string ProjectName,
    DateTime DeadlineAt, string Status, int Invited, int Submitted, string CurrencyCode);

public sealed record RfqLineDto(long Id, int LineNo, long? MaterialId, string? MaterialCode, string Description, string? Specification, long UomId,
    string UomCode, decimal Quantity, long? PrLineId = null, long? BoqItemId = null);

public sealed record InvitationDto(long Id, long PartnerId, string PartnerName, string ContactEmail, DateTime InvitedAt, DateTime? FirstViewedAt,
    string Status, DateTime? LastSubmittedAt, int Revisions);

/// <summary>Prices are null while the RFQ is sealed: before opening nobody – internal users included – sees amounts.</summary>
public sealed record QuotationSummaryDto(long Id, long PartnerId, string PartnerName, int RevisionNo, DateTime SubmittedAt, string SubmittedByName,
    decimal? TotalAmount, int? DeliveryDays, DateOnly? ValidUntil, string Status);

public sealed record AwardDto(long Id, long QuotationId, long PartnerId, string PartnerName, decimal AwardedAmount, string? Reason, string Status,
    long? WorkflowInstanceId, DateTime? ApprovedAt, DateTime CreatedAt);

public sealed record RfqDetail(long Id, string RfqNo, string Title, string RfqType, long ProjectId, string ProjectCode, string ProjectName, int RoundNo,
    DateTime? IssueDate, DateTime DeadlineAt, bool IsSealed, DateTime? ClosedAt, DateTime? OpenedAt, string? OpenedByName, string CurrencyCode,
    string? DeliveryLocation, string? Terms, string Status, string RowVersion, DateTime CreatedAt, long? CreatedBy, bool PricesVisible,
    long? PurchaseRequestId, string? PrNo, long? WorkPackageId, string? WorkPackageCode,
    IReadOnlyList<RfqLineDto> Lines, IReadOnlyList<InvitationDto> Invitations, IReadOnlyList<QuotationSummaryDto> Quotations, IReadOnlyList<AwardDto> Awards);

public sealed record RfqLineInput(long? MaterialId, string? Description, string? Specification, long? UomId, decimal Quantity, long? PrLineId = null,
    long? BoqItemId = null);
/// <summary>PurchaseRequestId links the RFQ to an approved purchase request (set when the RFQ is created from it; never changed later).</summary>
public sealed record RfqInput(long ProjectId, string Title, string RfqType, DateTime DeadlineAt, string CurrencyCode, string? DeliveryLocation,
    string? Terms, IReadOnlyList<RfqLineInput> Lines, string? RowVersion = null, long? PurchaseRequestId = null);
public sealed record InviteInput(IReadOnlyList<long> PartnerIds);
public sealed record ReasonInput(string? Reason);
public sealed record EvaluationInput(long QuotationId, decimal CapabilityScore, decimal ExperienceScore, decimal ScheduleScore, decimal QualityScore,
    decimal HistoryScore, string? Note);
public sealed record AwardInput(long QuotationId, string? Reason);

public sealed record ComparisonCell(long QuotationId, decimal? UnitPrice, decimal? VatRate, decimal? Amount, string? BrandOffered, string? Origin, bool IsLowest);
public sealed record ComparisonLine(long RfqLineId, int LineNo, string Description, string UomCode, decimal Quantity, decimal? ReferencePrice,
    IReadOnlyList<ComparisonCell> Cells);
public sealed record ComparisonSupplier(long QuotationId, long PartnerId, string PartnerName, int RevisionNo, decimal SubtotalAmount, decimal VatAmount,
    decimal ShippingCost, decimal OtherCost, decimal DiscountAmount, decimal TotalAmount, int? DeliveryDays, string? PaymentTerms, int? WarrantyMonths,
    DateOnly? ValidUntil, int QuotedLines, bool IsLowestTotal, decimal PriceScore, decimal? AverageScore, int Evaluations, int? Rank);
public sealed record ComparisonDto(long RfqId, string CurrencyCode, IReadOnlyList<ComparisonSupplier> Suppliers, IReadOnlyList<ComparisonLine> Lines);

// ------------------------------------------------------------------ portal DTOs (supplier side: only the caller's own data)
public sealed record PortalRfqListItem(long Id, string RfqNo, string Title, string CompanyName, string ProjectName, DateTime DeadlineAt, string RfqStatus,
    string InvitationStatus, DateTime? LastSubmittedAt, decimal? MyTotal, bool CanSubmit);
public sealed record QuotationLineDto(long RfqLineId, decimal Quantity, decimal UnitPrice, decimal VatRate, decimal Amount, string? BrandOffered, string? Origin,
    int? DeliveryDays, string? Note);
public sealed record PortalQuotationDto(long Id, int RevisionNo, DateTime SubmittedAt, string SubmittedByName, DateOnly? ValidUntil, int? DeliveryDays,
    string? PaymentTerms, int? WarrantyMonths, decimal ShippingCost, decimal OtherCost, decimal DiscountAmount, decimal SubtotalAmount, decimal VatAmount,
    decimal TotalAmount, string? Note, string Status, IReadOnlyList<QuotationLineDto> Lines);
public sealed record PortalRfqDetail(long Id, string RfqNo, string Title, string RfqType, string CompanyName, string ProjectName, string? DeliveryLocation,
    string? Terms, DateTime DeadlineAt, string CurrencyCode, string RfqStatus, string InvitationStatus, bool CanSubmit, string? Result,
    IReadOnlyList<RfqLineDto> Lines, IReadOnlyList<PortalQuotationDto> MyQuotations);

public sealed record QuotationLineInput(long RfqLineId, decimal UnitPrice, decimal VatRate, string? BrandOffered, string? Origin, int? DeliveryDays, string? Note);
public sealed record QuotationInput(DateOnly? ValidUntil, int? DeliveryDays, string? PaymentTerms, int? WarrantyMonths, decimal ShippingCost, decimal OtherCost,
    decimal DiscountAmount, string? Note, IReadOnlyList<QuotationLineInput> Lines);

// ------------------------------------------------------------------ persistence rows
public sealed record RfqHeadRow(long Id, long TenantId, long CompanyId, string RfqNo, string Title, string RfqType, long ProjectId, DateTime DeadlineAt,
    DateTime? OpenedAt, long CurrencyId, string Status, long? CreatedBy, long? PurchaseRequestId, long? WorkPackageId);
public sealed record InvitationRow(long Id, long RfqId, long PartnerId, string ContactEmail, string Status);
public sealed record QuotationRow(long Id, long RfqId, long PartnerId, int RevisionNo, decimal TotalAmount, bool IsLatest, string Status);
public sealed record AwardRow(long Id, long TenantId, long RfqId, long ProjectId, long QuotationId, long PartnerId, decimal AwardedAmount, string Status);
public sealed record NewQuotation(long RfqId, long InvitationId, long PartnerId, int RevisionNo, long UserId, string SubmittedByName, string? Ip,
    QuotationInput Input, decimal Subtotal, decimal Vat, decimal Total);
public sealed record MaterialRef(long Id, string Name, long BaseUomId, string Status);
public sealed record VendorCandidate(long Id, string PartnerName, bool IsSupplier, bool IsSubcontractor, string Status, string? ApprovalStatus, string? Email);

public interface IRfqRepository
{
    Task<PagedResult<RfqListItem>> ListAsync(long tenantId, long companyId, RfqQuery q, ProjectScope scope, long userId);
    Task<RfqHeadRow?> GetHeadAsync(long tenantId, long companyId, long id, bool forUpdate = false);
    Task<RfqHeadRow?> GetHeadByIdAsync(long tenantId, long id);
    Task<RfqDetail?> GetAsync(long tenantId, long id, bool pricesVisible);
    Task<string?> ProjectStatusAsync(long tenantId, long companyId, long projectId);
    Task<MaterialRef?> MaterialAsync(long tenantId, long materialId);
    Task<bool> UomUsableAsync(long tenantId, long uomId);
    Task<long?> FindCurrencyIdAsync(string code);
    Task<long> InsertAsync(long tenantId, long companyId, string rfqNo, RfqInput input, long currencyId, long userId, long? workPackageId = null);
    Task<bool> UpdateAsync(long id, RfqInput input, long currencyId, byte[] rowVersion, long userId);
    Task ReplaceLinesAsync(long tenantId, long rfqId, IReadOnlyList<RfqLineInput> lines, long userId);
    Task<IReadOnlyList<VendorCandidate>> VendorCandidatesAsync(long tenantId, IReadOnlyList<long> partnerIds);
    Task<IReadOnlyList<long>> InvitedPartnerIdsAsync(long rfqId);
    Task<long> InsertInvitationAsync(long tenantId, long rfqId, long partnerId, string email, string tokenHash, DateTime expiresAt, DateTime now, long userId);
    Task<bool> DeleteInvitationAsync(long rfqId, long invitationId);
    Task<int> CountLinesAsync(long rfqId);
    Task SetIssuedAsync(long id, DateTime now, long userId);
    Task SetStatusAsync(long id, string status, long userId);
    Task SetClosedAsync(long id, DateTime now, long userId);
    Task SetOpenedAsync(long id, DateTime now, long userId);
    Task<bool> AllInvitationsAnsweredAsync(long rfqId);
    Task<IReadOnlyList<long>> PortalUserIdsAsync(long tenantId, IReadOnlyList<long> partnerIds);
    Task QueueEmailAsync(long tenantId, string recipient, string subject, string body);

    Task<QuotationRow?> GetQuotationAsync(long rfqId, long quotationId);
    Task<ComparisonDto> ComparisonAsync(long tenantId, long rfqId, long userId);
    Task UpsertEvaluationAsync(long tenantId, long rfqId, QuotationRow quotation, decimal priceScore, EvaluationInput input, decimal total, long userId);
    Task<bool> HasActiveAwardAsync(long rfqId);
    Task<long> InsertAwardAsync(long tenantId, long companyId, QuotationRow q, string? reason, long userId);
    Task SetAwardWorkflowAsync(long awardId, long instanceId, string status);
    Task<AwardRow?> GetAwardAsync(long tenantId, long awardId);
    Task SetAwardStatusAsync(long awardId, string status, DateTime? approvedAt, long userId);
    Task<int> RecordAwardPricesAsync(long tenantId, long awardId, DateOnly priceDate);
    /// <summary>Moves the work package of a subcontract RFQ along (only from the given status).</summary>
    Task SetWorkPackageStatusAsync(long workPackageId, string fromStatus, string toStatus, long userId);

    // portal – every query is filtered by the caller's PartnerId
    Task<PagedResult<PortalRfqListItem>> PortalListAsync(long tenantId, long partnerId, ListQuery q, DateTime now);
    Task<PortalRfqDetail?> PortalGetAsync(long tenantId, long partnerId, long rfqId, DateTime now);
    Task<InvitationRow?> GetInvitationForUpdateAsync(long tenantId, long rfqId, long partnerId);
    Task MarkViewedAsync(long invitationId, DateTime now);
    Task SetInvitationStatusAsync(long invitationId, string status);
    Task<IReadOnlyList<(long Id, decimal Quantity)>> LineQuantitiesAsync(long rfqId);
    Task<int> LatestRevisionAsync(long rfqId, long partnerId);
    Task SupersedeLatestAsync(long rfqId, long partnerId);
    Task<long> InsertQuotationAsync(long tenantId, NewQuotation q, IReadOnlyDictionary<long, decimal> quantities);
}

public sealed class RfqService(
    IRfqRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit, INumberingService numbering,
    WorkflowService workflow, INotificationService notifications, IClock clock, Purchasing.IPurchaseRequestRepository prs)
{
    public static readonly string[] Types = ["MATERIAL", "SERVICE"];

    public async Task<PagedResult<RfqListItem>> ListAsync(RfqQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Rfq.View);
        if (q.Status is not null && !RfqStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        var scope = await authz.GetProjectScopeAsync(Permissions.Rfq.View);
        return await repo.ListAsync(me.TenantId, me.CompanyId, q, scope, me.UserId);
    }

    public async Task<RfqDetail> GetAsync(long id)
    {
        var head = await HeadAsync(id, Permissions.Rfq.View);
        return (await repo.GetAsync(me.TenantId, head.Id, head.OpenedAt is not null))!;
    }

    public async Task<RfqDetail> CreateAsync(RfqInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Rfq.Manage);
        await authz.EnsureProjectAccessAsync(input.ProjectId, Permissions.Rfq.Manage);
        var (clean, currencyId) = await ValidateAsync(input, input.PurchaseRequestId, null);
        return await InsertAsync(clean, currencyId, null);
    }

    /// <summary>Subcontract RFQ generated from a work package (lines = the package's BOQ items). Called by the subcontract module.</summary>
    public async Task<RfqDetail> CreateForWorkPackageAsync(RfqInput input, long workPackageId)
    {
        await authz.EnsurePermissionAsync(Permissions.Rfq.Manage);
        await authz.EnsureProjectAccessAsync(input.ProjectId, Permissions.Rfq.Manage);
        var (clean, currencyId) = await ValidateAsync(input with { PurchaseRequestId = null }, null, workPackageId);
        return await InsertAsync(clean, currencyId, workPackageId);
    }

    private async Task<RfqDetail> InsertAsync(RfqInput clean, long currencyId, long? workPackageId)
    {
        var id = await db.InTransactionAsync(async () =>
        {
            var no = await numbering.NextAsync("RFQ", "YCBG");
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, no, clean, currencyId, me.UserId, workPackageId);
            await repo.ReplaceLinesAsync(me.TenantId, newId, clean.Lines, me.UserId);
            await audit.WriteAsync("CREATE", "pur.Rfq", newId, null, clean);
            return newId;
        });
        return (await repo.GetAsync(me.TenantId, id, false))!;
    }

    public async Task<RfqDetail> UpdateAsync(long id, RfqInput input)
    {
        var head = await HeadAsync(id, Permissions.Rfq.Manage);
        if (head.Status != RfqStatus.Draft) throw new BusinessRuleException("RFQ_NOT_DRAFT", "Chỉ sửa được phiên báo giá ở trạng thái Nháp.");
        if (input.ProjectId != head.ProjectId) throw ValidationException.For("projectId", "Không được đổi dự án của phiên báo giá.");
        if (head.WorkPackageId is not null && input.RfqType != head.RfqType) throw ValidationException.For("rfqType", "Không đổi loại phiên của gói thầu phụ.");
        var (clean, currencyId) = await ValidateAsync(input with { PurchaseRequestId = head.PurchaseRequestId }, head.PurchaseRequestId, head.WorkPackageId);
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateAsync(id, clean, currencyId, rv, me.UserId))
                throw new ConflictException("Phiên báo giá đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.ReplaceLinesAsync(me.TenantId, id, clean.Lines, me.UserId);
            await audit.WriteAsync("UPDATE", "pur.Rfq", id, null, clean);
        });
        return (await repo.GetAsync(me.TenantId, id, false))!;
    }

    /// <summary>Only active vendors with an APPROVED profile can be invited (supplier for materials; supplier or subcontractor for services).</summary>
    public async Task<RfqDetail> InviteAsync(long id, InviteInput input)
    {
        var head = await HeadAsync(id, Permissions.Rfq.Manage);
        if (head.Status is not (RfqStatus.Draft or RfqStatus.Open)) throw new BusinessRuleException("RFQ_CLOSED", "Phiên báo giá đã đóng, không mời thêm được.");
        if (head.Status == RfqStatus.Open && clock.UtcNow >= head.DeadlineAt) throw new BusinessRuleException("RFQ_DEADLINE_PASSED", "Đã quá hạn nộp báo giá.");
        var ids = (input.PartnerIds ?? []).Distinct().ToList();
        if (ids.Count == 0) throw ValidationException.For("partnerIds", "Chọn ít nhất một nhà cung cấp.");
        var already = await repo.InvitedPartnerIdsAsync(id);
        var candidates = await repo.VendorCandidatesAsync(me.TenantId, ids);
        foreach (var pid in ids)
        {
            var c = candidates.FirstOrDefault(x => x.Id == pid) ?? throw ValidationException.For("partnerIds", $"Đối tác {pid} không tồn tại.");
            if (already.Contains(pid)) throw new ConflictException($"'{c.PartnerName}' đã được mời.", "ALREADY_INVITED");
            var roleOk = head.RfqType switch { "MATERIAL" => c.IsSupplier, "SUBCONTRACT" => c.IsSubcontractor, _ => c.IsSupplier || c.IsSubcontractor };
            if (!roleOk || c.Status != "ACTIVE")
                throw ValidationException.For("partnerIds", head.RfqType == "SUBCONTRACT" ? $"'{c.PartnerName}' không phải thầu phụ đang hoạt động." : $"'{c.PartnerName}' không phải nhà cung cấp đang hoạt động.");
            if (c.ApprovalStatus != "APPROVED") throw new BusinessRuleException("VENDOR_NOT_APPROVED", $"'{c.PartnerName}' chưa được duyệt hồ sơ nhà cung cấp.");
            if (string.IsNullOrWhiteSpace(c.Email)) throw ValidationException.For("partnerIds", $"'{c.PartnerName}' chưa có e-mail liên hệ.");
        }
        await db.InTransactionAsync(async () =>
        {
            var now = clock.UtcNow;
            foreach (var c in candidates)
            {
                var token = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));
                await repo.InsertInvitationAsync(me.TenantId, id, c.Id, c.Email!, token, head.DeadlineAt, now, me.UserId);
            }
            await audit.WriteAsync("INVITE", "pur.Rfq", id, null, new { partnerIds = ids });
            if (head.Status == RfqStatus.Open) await AnnounceAsync(head, candidates.Select(c => (c.Id, c.Email!)).ToList());
        });
        return (await repo.GetAsync(me.TenantId, id, head.OpenedAt is not null))!;
    }

    public async Task<RfqDetail> RemoveInvitationAsync(long id, long invitationId)
    {
        var head = await HeadAsync(id, Permissions.Rfq.Manage);
        if (head.Status != RfqStatus.Draft) throw new BusinessRuleException("RFQ_NOT_DRAFT", "Chỉ gỡ lời mời khi phiên còn Nháp.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.DeleteInvitationAsync(id, invitationId)) throw new NotFoundException("Lời mời", invitationId);
            await audit.WriteAsync("REMOVE_INVITATION", "pur.Rfq", id, new { invitationId }, null);
        });
        return (await repo.GetAsync(me.TenantId, id, false))!;
    }

    public async Task<RfqDetail> IssueAsync(long id)
    {
        var head = await HeadAsync(id, Permissions.Rfq.Manage);
        if (head.Status != RfqStatus.Draft) throw new BusinessRuleException("RFQ_NOT_DRAFT", "Phiên báo giá đã phát hành.");
        if (head.DeadlineAt <= clock.UtcNow.AddMinutes(30)) throw ValidationException.For("deadlineAt", "Hạn nộp phải sau thời điểm phát hành ít nhất 30 phút.");
        if (await repo.CountLinesAsync(id) == 0) throw new BusinessRuleException("RFQ_NO_LINES", "Phiên báo giá chưa có dòng hàng.");
        var invited = await repo.InvitedPartnerIdsAsync(id);
        if (invited.Count == 0) throw new BusinessRuleException("RFQ_NO_INVITATIONS", "Chưa mời nhà cung cấp nào.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetIssuedAsync(id, clock.UtcNow, me.UserId);
            await audit.WriteAsync("ISSUE", "pur.Rfq", id, new { head.Status }, new { Status = RfqStatus.Open });
            var detail = (await repo.GetAsync(me.TenantId, id, false))!;
            await AnnounceAsync(head, detail.Invitations.Select(i => (i.PartnerId, i.ContactEmail)).ToList());
        });
        return (await repo.GetAsync(me.TenantId, id, false))!;
    }

    /// <summary>Stops submissions. Before the deadline this is only allowed once every invited vendor has answered.</summary>
    public async Task<RfqDetail> CloseAsync(long id)
    {
        var head = await HeadAsync(id, Permissions.Rfq.Manage);
        if (head.Status != RfqStatus.Open) throw new BusinessRuleException("RFQ_NOT_OPEN", "Phiên báo giá không ở trạng thái Đang nhận báo giá.");
        if (clock.UtcNow < head.DeadlineAt && !await repo.AllInvitationsAnsweredAsync(id))
            throw new BusinessRuleException("RFQ_DEADLINE_NOT_REACHED", "Chưa đến hạn nộp và vẫn còn nhà cung cấp chưa phản hồi.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetClosedAsync(id, clock.UtcNow, me.UserId);
            await audit.WriteAsync("CLOSE", "pur.Rfq", id, new { head.Status }, new { Status = RfqStatus.Closed });
        });
        return (await repo.GetAsync(me.TenantId, id, false))!;
    }

    /// <summary>Unseals quotations (separate permission). Only after submissions are closed.</summary>
    public async Task<RfqDetail> OpenAsync(long id)
    {
        var head = await HeadAsync(id, Permissions.Rfq.Open);
        // four-eyes on price disclosure: the person who drew up the RFQ never unseals the prices it attracted
        if (head.CreatedBy == me.UserId)
            throw new BusinessRuleException("RFQ_OPEN_SAME_USER", "Người lập yêu cầu báo giá không được tự mở niêm phong (nguyên tắc bốn mắt) – cần người khác có quyền mở niêm phong.");
        if (head.Status == RfqStatus.Open && clock.UtcNow >= head.DeadlineAt)
        {
            await db.InTransactionAsync(() => repo.SetClosedAsync(id, clock.UtcNow, me.UserId));
            head = head with { Status = RfqStatus.Closed };
        }
        if (head.Status != RfqStatus.Closed) throw new BusinessRuleException("RFQ_NOT_CLOSED", "Chỉ mở niêm phong sau khi phiên đã đóng nhận báo giá.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetOpenedAsync(id, clock.UtcNow, me.UserId);
            await audit.WriteAsync("UNSEAL", "pur.Rfq", id, new { head.Status }, new { Status = RfqStatus.Opened });
        });
        return (await repo.GetAsync(me.TenantId, id, true))!;
    }

    public async Task<RfqDetail> CancelAsync(long id, ReasonInput input)
    {
        var head = await HeadAsync(id, Permissions.Rfq.Manage);
        if (head.Status is RfqStatus.Awarded or RfqStatus.Cancelled) throw new BusinessRuleException("RFQ_FINAL", "Phiên đã kết thúc.");
        var reason = AdminService.Required(input.Reason, "reason", 1000);
        if (await repo.HasActiveAwardAsync(id)) throw new BusinessRuleException("AWARD_PENDING", "Đang có đề xuất chọn thầu – hãy hủy quy trình phê duyệt trước.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetStatusAsync(id, RfqStatus.Cancelled, me.UserId);
            if (head.WorkPackageId is { } wp) await repo.SetWorkPackageStatusAsync(wp, WorkPackageStatus.Bidding, WorkPackageStatus.Draft, me.UserId);
            await audit.WriteAsync("CANCEL", "pur.Rfq", id, new { head.Status }, new { Status = RfqStatus.Cancelled, reason });
            var invited = await repo.InvitedPartnerIdsAsync(id);
            await notifications.NotifyAsync(me.TenantId, await repo.PortalUserIdsAsync(me.TenantId, invited), "RFQ",
                $"Hủy yêu cầu báo giá {head.RfqNo}", reason, "pur.Rfq", id);
        });
        return (await repo.GetAsync(me.TenantId, id, head.OpenedAt is not null))!;
    }

    public async Task<ComparisonDto> ComparisonAsync(long id)
    {
        var head = await HeadAsync(id, Permissions.Rfq.View);
        if (head.OpenedAt is null) throw new BusinessRuleException("RFQ_SEALED", "Báo giá đang niêm phong – chỉ so sánh sau khi mở niêm phong.");
        return await repo.ComparisonAsync(me.TenantId, id, me.UserId);
    }

    public async Task<ComparisonDto> EvaluateAsync(long id, EvaluationInput input)
    {
        var head = await HeadAsync(id, Permissions.Rfq.Manage);
        if (head.Status != RfqStatus.Opened) throw new BusinessRuleException("RFQ_NOT_OPENED", "Chỉ chấm điểm khi đã mở niêm phong và chưa chọn thầu.");
        var q = await repo.GetQuotationAsync(id, input.QuotationId) ?? throw new NotFoundException("Báo giá", input.QuotationId);
        if (!q.IsLatest) throw ValidationException.For("quotationId", "Chỉ chấm bản báo giá mới nhất.");
        foreach (var (name, v) in new[] { ("capabilityScore", input.CapabilityScore), ("experienceScore", input.ExperienceScore), ("scheduleScore", input.ScheduleScore),
                     ("qualityScore", input.QualityScore), ("historyScore", input.HistoryScore) })
            if (v is < 0 or > 100) throw ValidationException.For(name, "Điểm từ 0 đến 100.");
        var comparison = await repo.ComparisonAsync(me.TenantId, id, me.UserId);
        var priceScore = comparison.Suppliers.First(s => s.QuotationId == q.Id).PriceScore;
        var total = Math.Round(priceScore * 0.40m + input.CapabilityScore * 0.15m + input.ExperienceScore * 0.10m + input.ScheduleScore * 0.15m
                               + input.QualityScore * 0.10m + input.HistoryScore * 0.10m, 2);
        var clean = input with { Note = AdminService.Optional(input.Note, "note", 2000) };
        await db.InTransactionAsync(async () =>
        {
            await repo.UpsertEvaluationAsync(me.TenantId, id, q, priceScore, clean, total, me.UserId);
            await audit.WriteAsync("EVALUATE", "pur.Rfq", id, null, new { q.Id, q.PartnerId, priceScore, clean, total });
        });
        return await repo.ComparisonAsync(me.TenantId, id, me.UserId);
    }

    /// <summary>The award is only a proposal: it takes effect when the QUOTE_AWARD workflow is approved by someone else.</summary>
    public async Task<RfqDetail> ProposeAwardAsync(long id, AwardInput input)
    {
        var head = await HeadAsync(id, Permissions.Rfq.Manage);
        if (head.Status != RfqStatus.Opened) throw new BusinessRuleException("RFQ_NOT_OPENED", "Chỉ đề xuất chọn thầu sau khi mở niêm phong.");
        var q = await repo.GetQuotationAsync(id, input.QuotationId) ?? throw new NotFoundException("Báo giá", input.QuotationId);
        if (!q.IsLatest || q.Status != "SUBMITTED") throw ValidationException.For("quotationId", "Chỉ chọn bản báo giá hiệu lực mới nhất.");
        var reason = AdminService.Optional(input.Reason, "reason", 2000);
        await db.InTransactionAsync(async () =>
        {
            if (await repo.HasActiveAwardAsync(id)) throw new ConflictException("Đã có đề xuất chọn thầu đang chờ duyệt hoặc đã duyệt.", "AWARD_EXISTS");
            var awardId = await repo.InsertAwardAsync(me.TenantId, me.CompanyId, q, reason, me.UserId);
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.QuoteAward, awardId, head.RfqNo,
                $"Chọn nhà cung cấp cho {head.RfqNo} – {head.Title}", q.TotalAmount, head.ProjectId, null));
            await repo.SetAwardWorkflowAsync(awardId, instanceId, "PENDING_APPROVAL");
            await audit.WriteAsync("PROPOSE_AWARD", "pur.Rfq", id, null, new { awardId, q.Id, q.PartnerId, q.TotalAmount, reason });
        });
        return (await repo.GetAsync(me.TenantId, id, true))!;
    }

    // ------------------------------------------------------------ helpers
    private async Task<RfqHeadRow> HeadAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var head = await repo.GetHeadAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Phiên báo giá", id);
        await authz.EnsureProjectAccessAsync(head.ProjectId, permission);
        return head;
    }

    private async Task AnnounceAsync(RfqHeadRow head, IReadOnlyList<(long PartnerId, string Email)> vendors)
    {
        var userIds = await repo.PortalUserIdsAsync(me.TenantId, vendors.Select(v => v.PartnerId).ToList());
        await notifications.NotifyAsync(me.TenantId, userIds, "RFQ", $"Mời báo giá {head.RfqNo}: {head.Title}",
            $"Hạn nộp: {head.DeadlineAt:dd/MM/yyyy HH:mm} (UTC). Đăng nhập cổng nhà cung cấp để xem và gửi báo giá.", "pur.Rfq", head.Id);
        foreach (var (_, email) in vendors)
            await repo.QueueEmailAsync(me.TenantId, email, $"[CONBASE] Mời báo giá {head.RfqNo}",
                $"Kính gửi Quý đối tác,\n\nQuý đối tác được mời tham gia báo giá '{head.Title}' (số {head.RfqNo}).\n" +
                $"Hạn nộp: {head.DeadlineAt:dd/MM/yyyy HH:mm} (UTC).\nVui lòng đăng nhập cổng nhà cung cấp để xem chi tiết và gửi báo giá.\n\nTrân trọng.");
    }

    private async Task<(RfqInput, long)> ValidateAsync(RfqInput i, long? prId, long? workPackageId)
    {
        if (workPackageId is not null ? i.RfqType != "SUBCONTRACT" : !Types.Contains(i.RfqType))
            throw ValidationException.For("rfqType", "Loại phiên không hợp lệ (gói thầu phụ lập từ phân hệ Thầu phụ).");
        IReadOnlyList<Purchasing.PrLineRemaining> prLines = [];
        if (prId is { } pid)
        {
            var pr = await prs.GetHeadAsync(me.TenantId, me.CompanyId, pid) ?? throw ValidationException.For("purchaseRequestId", "Đề nghị mua không tồn tại.");
            if (pr.ProjectId != i.ProjectId) throw ValidationException.For("purchaseRequestId", "Đề nghị mua thuộc dự án khác.");
            if (!PrStatus.Orderable.Contains(pr.Status)) throw new BusinessRuleException("PR_NOT_APPROVED", "Đề nghị mua chưa được duyệt hoặc đã đóng.");
            prLines = await prs.RemainingLinesAsync(pid);
        }
        var status = await repo.ProjectStatusAsync(me.TenantId, me.CompanyId, i.ProjectId) ?? throw new NotFoundException("Dự án", i.ProjectId);
        if (status is not (ProjectStatus.Planning or ProjectStatus.Active))
            throw new BusinessRuleException("PROJECT_NOT_OPEN", "Dự án không ở trạng thái cho phép mua hàng.");
        if (i.DeadlineAt <= clock.UtcNow) throw ValidationException.For("deadlineAt", "Hạn nộp phải ở tương lai.");
        var currencyId = await repo.FindCurrencyIdAsync((i.CurrencyCode ?? "").ToUpperInvariant()) ?? throw ValidationException.For("currencyCode", "Tiền tệ không hợp lệ.");
        var lines = new List<RfqLineInput>();
        if (i.Lines is null || i.Lines.Count == 0) throw ValidationException.For("lines", "Cần ít nhất một dòng hàng.");
        if (i.Lines.Count > 500) throw ValidationException.For("lines", "Tối đa 500 dòng.");
        for (var n = 0; n < i.Lines.Count; n++)
        {
            var l = i.Lines[n];
            if (l.Quantity <= 0) throw ValidationException.For($"lines[{n}].quantity", "Số lượng phải > 0.");
            var desc = AdminService.Optional(l.Description, $"lines[{n}].description", 1000);
            var uom = l.UomId;
            long? baseUom = null;
            if (l.MaterialId is { } mid)
            {
                var m = await repo.MaterialAsync(me.TenantId, mid) ?? throw ValidationException.For($"lines[{n}].materialId", "Vật tư không tồn tại.");
                if (m.Status != MaterialStatus.Active) throw ValidationException.For($"lines[{n}].materialId", $"Vật tư '{m.Name}' chưa được kích hoạt.");
                desc ??= m.Name;
                uom ??= m.BaseUomId;
                baseUom = m.BaseUomId;
            }
            if (desc is null) throw ValidationException.For($"lines[{n}].description", "Nhập mô tả hoặc chọn vật tư.");
            if (uom is not { } u || !await repo.UomUsableAsync(me.TenantId, u)) throw ValidationException.For($"lines[{n}].uomId", "Đơn vị tính không hợp lệ.");
            if (l.PrLineId is { } plid)
            {
                var pl = prLines.FirstOrDefault(x => x.Id == plid) ?? throw ValidationException.For($"lines[{n}].prLineId", "Dòng không thuộc đề nghị mua của phiên.");
                if (l.MaterialId != pl.MaterialId) throw ValidationException.For($"lines[{n}].materialId", "Vật tư phải trùng với dòng đề nghị mua.");
                // the request counts in the material's base unit; a line in another unit could not be set against it (V070)
                if (baseUom is { } bu && uom != bu) throw ValidationException.For($"lines[{n}].uomId", "Dòng theo đề nghị mua dùng đơn vị cơ sở của vật tư.");
                if (l.Quantity > pl.Quantity - pl.Reserved) throw ValidationException.For($"lines[{n}].quantity", $"Vượt khối lượng còn phải mua của đề nghị ({pl.Quantity - pl.Reserved:0.###}).");
            }
            if (l.BoqItemId is { } bid && !await prs.BoqItemUsableAsync(me.TenantId, i.ProjectId, bid))
                throw ValidationException.For($"lines[{n}].boqItemId", "Hạng mục BOQ phải thuộc BOQ đã duyệt của dự án.");
            // a work-package RFQ may carry lines without a BOQ link: work items added to the package outside the estimate
            lines.Add(l with { Description = desc, UomId = uom, Specification = AdminService.Optional(l.Specification, $"lines[{n}].specification", 2000) });
        }
        return (i with
        {
            Title = AdminService.Required(i.Title, "title"), DeliveryLocation = AdminService.Optional(i.DeliveryLocation, "deliveryLocation", 500),
            Terms = AdminService.Optional(i.Terms, "terms", 20000), Lines = lines,
        }, currencyId);
    }
}

/// <summary>Supplier-side RFQ operations. Every call resolves the caller's partner and filters by it in SQL.</summary>
public sealed class PortalRfqService(IRfqRepository repo, Vendors.PortalContext portal, IDbSession db, IAuditService audit, IClock clock, ICurrentUser me,
    IBusinessEvents events)
{
    public async Task<PagedResult<PortalRfqListItem>> ListAsync(ListQuery q)
    {
        var who = await portal.RequireAsync();
        return await repo.PortalListAsync(who.TenantId, who.PartnerId, q, clock.UtcNow);
    }

    public async Task<PortalRfqDetail> GetAsync(long rfqId)
    {
        var who = await portal.RequireAsync();
        var inv = await repo.GetInvitationForUpdateAsync(who.TenantId, rfqId, who.PartnerId);
        var detail = inv is null ? null : await repo.PortalGetAsync(who.TenantId, who.PartnerId, rfqId, clock.UtcNow);
        if (inv is null || detail is null) throw new NotFoundException("Yêu cầu báo giá", rfqId);
        if (inv.Status == "INVITED") await db.InTransactionAsync(() => repo.MarkViewedAsync(inv.Id, clock.UtcNow));
        return (await repo.PortalGetAsync(who.TenantId, who.PartnerId, rfqId, clock.UtcNow))!;
    }

    /// <summary>Each submission is a new immutable revision; the previous one becomes SUPERSEDED. Late submissions are refused.</summary>
    public async Task<PortalRfqDetail> SubmitAsync(long rfqId, QuotationInput input)
    {
        var who = await portal.RequireAsync();
        var clean = Validate(input);
        await db.InTransactionAsync(async () =>
        {
            var head = await repo.GetHeadByIdAsync(who.TenantId, rfqId);
            var inv = await repo.GetInvitationForUpdateAsync(who.TenantId, rfqId, who.PartnerId);
            if (head is null || inv is null || head.Status == RfqStatus.Draft) throw new NotFoundException("Yêu cầu báo giá", rfqId);
            if (head.Status != RfqStatus.Open || clock.UtcNow >= head.DeadlineAt)
                throw new BusinessRuleException("RFQ_DEADLINE_PASSED", "Phiên báo giá đã hết hạn hoặc đã đóng – không nhận báo giá.");
            var quantities = (await repo.LineQuantitiesAsync(rfqId)).ToDictionary(x => x.Id, x => x.Quantity);
            foreach (var l in clean.Lines)
                if (!quantities.ContainsKey(l.RfqLineId)) throw ValidationException.For("lines", $"Dòng {l.RfqLineId} không thuộc yêu cầu báo giá.");
            var subtotal = clean.Lines.Sum(l => Math.Round(quantities[l.RfqLineId] * l.UnitPrice, 4));
            var vat = clean.Lines.Sum(l => Math.Round(quantities[l.RfqLineId] * l.UnitPrice * l.VatRate / 100m, 4));
            var total = subtotal + vat + clean.ShippingCost + clean.OtherCost - clean.DiscountAmount;
            if (total < 0) throw ValidationException.For("discountAmount", "Chiết khấu vượt quá giá trị báo giá.");
            var revision = await repo.LatestRevisionAsync(rfqId, who.PartnerId) + 1;
            await repo.SupersedeLatestAsync(rfqId, who.PartnerId);
            var id = await repo.InsertQuotationAsync(who.TenantId,
                new NewQuotation(rfqId, inv.Id, who.PartnerId, revision, who.UserId, who.FullName, me.IpAddress, clean, subtotal, vat, total), quantities);
            await repo.SetInvitationStatusAsync(inv.Id, "SUBMITTED");
            await audit.WriteAsync("SUBMIT_QUOTATION", "pur.Quotation", id, null, new { rfqId, who.PartnerId, revision, total });
            // internal event only: the payload never reaches other suppliers
            await events.PublishAsync(AiOs.BusinessEventTypes.QuotationReceived, "pur.Quotation", id,
                new { quotationId = id, rfqId, partnerId = who.PartnerId, revision, totalAmount = total }, null, $"quotation:{id}:received");
        });
        return (await repo.PortalGetAsync(who.TenantId, who.PartnerId, rfqId, clock.UtcNow))!;
    }

    public async Task<PortalRfqDetail> DeclineAsync(long rfqId)
    {
        var who = await portal.RequireAsync();
        await db.InTransactionAsync(async () =>
        {
            var head = await repo.GetHeadByIdAsync(who.TenantId, rfqId);
            var inv = await repo.GetInvitationForUpdateAsync(who.TenantId, rfqId, who.PartnerId);
            if (head is null || inv is null || head.Status == RfqStatus.Draft) throw new NotFoundException("Yêu cầu báo giá", rfqId);
            if (head.Status != RfqStatus.Open || clock.UtcNow >= head.DeadlineAt) throw new BusinessRuleException("RFQ_DEADLINE_PASSED", "Phiên báo giá đã đóng.");
            if (inv.Status == "SUBMITTED") throw new BusinessRuleException("ALREADY_SUBMITTED", "Đã gửi báo giá – không thể từ chối tham gia.");
            await repo.SetInvitationStatusAsync(inv.Id, "DECLINED");
            await audit.WriteAsync("DECLINE_RFQ", "pur.RfqInvitation", inv.Id, null, new { rfqId, who.PartnerId });
        });
        return (await repo.PortalGetAsync(who.TenantId, who.PartnerId, rfqId, clock.UtcNow))!;
    }

    private static QuotationInput Validate(QuotationInput i)
    {
        if (i.Lines is null || i.Lines.Count == 0) throw ValidationException.For("lines", "Nhập đơn giá cho ít nhất một dòng.");
        if (i.Lines.Select(l => l.RfqLineId).Distinct().Count() != i.Lines.Count) throw ValidationException.For("lines", "Mỗi dòng chỉ báo giá một lần.");
        if (i.ShippingCost < 0 || i.OtherCost < 0 || i.DiscountAmount < 0) throw ValidationException.For("shippingCost", "Chi phí/chiết khấu không được âm.");
        if (i.DeliveryDays is < 0 or > 3650) throw ValidationException.For("deliveryDays", "Thời gian giao hàng không hợp lệ.");
        if (i.WarrantyMonths is < 0 or > 600) throw ValidationException.For("warrantyMonths", "Thời gian bảo hành không hợp lệ.");
        var lines = new List<QuotationLineInput>();
        foreach (var l in i.Lines)
        {
            if (l.UnitPrice < 0) throw ValidationException.For("lines.unitPrice", "Đơn giá không được âm.");
            if (l.VatRate is < 0 or > 100) throw ValidationException.For("lines.vatRate", "Thuế suất từ 0 đến 100%.");
            lines.Add(l with
            {
                BrandOffered = AdminService.Optional(l.BrandOffered, "lines.brandOffered", 150), Origin = AdminService.Optional(l.Origin, "lines.origin", 100),
                Note = AdminService.Optional(l.Note, "lines.note", 1000),
            });
        }
        return i with { PaymentTerms = AdminService.Optional(i.PaymentTerms, "paymentTerms", 1000), Note = AdminService.Optional(i.Note, "note", 4000), Lines = lines };
    }
}

/// <summary>QUOTE_AWARD approval: marks the RFQ awarded, records prices into the material price history and informs the vendor.</summary>
public sealed class QuoteAwardHandler(IRfqRepository repo, IAuditService audit, ICurrentUser me, IAuthorizationService authz, IClock clock,
    INotificationService notifications) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.QuoteAward;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        var award = await repo.GetAwardAsync(me.TenantId, documentId);
        if (award is null) return false;
        try { await authz.EnsureProjectAccessAsync(award.ProjectId, Permissions.Rfq.View); return true; }
        catch (AppException) { return false; }
    }

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        var award = await repo.GetAwardAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Đề xuất chọn thầu", instance.DocumentId);
        await repo.SetAwardStatusAsync(award.Id, "APPROVED", clock.UtcNow, me.UserId);
        await repo.SetStatusAsync(award.RfqId, RfqStatus.Awarded, me.UserId);
        var prices = await repo.RecordAwardPricesAsync(award.TenantId, award.Id, clock.Today);
        await audit.WriteAsync("AWARD", "pur.Rfq", award.RfqId, null, new { awardId = award.Id, award.PartnerId, award.AwardedAmount, prices, WorkflowInstanceId = instance.Id });
        var head = await repo.GetHeadByIdAsync(award.TenantId, award.RfqId);
        if (head?.WorkPackageId is { } wp) await repo.SetWorkPackageStatusAsync(wp, WorkPackageStatus.Bidding, WorkPackageStatus.Awarded, me.UserId);
        await notifications.NotifyAsync(award.TenantId, await repo.PortalUserIdsAsync(award.TenantId, [award.PartnerId]), "RFQ",
            $"Báo giá của Quý đối tác cho {head?.RfqNo} đã được chọn", "Bộ phận mua hàng sẽ liên hệ để ký hợp đồng/đơn hàng.", "pur.Rfq", award.RfqId);
    }

    public Task OnRejectedAsync(InstanceRow instance) => CloseAsync(instance, "REJECTED");
    public Task OnReturnedAsync(InstanceRow instance) => CloseAsync(instance, "REJECTED");
    public Task OnCancelledAsync(InstanceRow instance) => CloseAsync(instance, "CANCELLED");

    private async Task CloseAsync(InstanceRow instance, string status)
    {
        var award = await repo.GetAwardAsync(me.TenantId, instance.DocumentId);
        if (award is null) return;
        await repo.SetAwardStatusAsync(award.Id, status, null, me.UserId);
        await audit.WriteAsync("AWARD_" + status, "pur.Rfq", award.RfqId, null, new { awardId = award.Id, WorkflowInstanceId = instance.Id });
    }
}

// ------------------------------------------------------------------ V098: award adjustments ("dòng điều chỉnh")
/// <summary>Quotation-level amounts of the quotation behind an award: added after VAT on the quotation (total = subtotal + VAT + shipping + other − discount).</summary>
public sealed record QuoteAdjustments(long QuotationId, decimal DiscountAmount, decimal ShippingCost, decimal OtherCost);
/// <summary>
/// An adjustment line of a contract / purchase order drawn up from an award. GrossAmount: as quoted (VAT included, discount negative);
/// Amount: excluding VAT at <see cref="VatRate"/> – what the document's value and its commitment carry.
/// </summary>
public sealed record AdjustmentLine(string AdjustmentType, string Description, decimal VatRate, decimal GrossAmount, decimal Amount, long? QuotationId);
public sealed record AdjustmentLineDto(long Id, int LineNo, string AdjustmentType, string Description, decimal VatRate, decimal GrossAmount, decimal Amount);

/// <summary>
/// V098 – the quoted unit prices are kept on the lines of the contract / order; the quotation's discount, shipping and other costs become adjustment
/// lines so the document equals the approved award: value (excl. VAT) + VAT = award total. The quotation adds these amounts after VAT, so they are
/// read as VAT-inclusive: excluding VAT = gross / (1 + rate), split over the VAT rates of the document's lines in proportion to their gross value.
/// </summary>
public static class AwardAdjustments
{
    public const string Discount = "DISCOUNT";
    public const string Shipping = "SHIPPING";
    public const string Other = "OTHER";
    public static readonly string[] Types = [Discount, Shipping, Other];

    /// <summary>Rounding of money amounts of a document in the currency (VND has no minor unit).</summary>
    public static int Decimals(string? currencyCode) => currencyCode == "VND" ? 0 : 2;

    public static string Label(string type) => type switch
    {
        Discount => "Chiết khấu theo báo giá",
        Shipping => "Chi phí vận chuyển theo báo giá",
        _ => "Chi phí khác theo báo giá",
    };

    /// <summary>The quoted amounts, signed (discount negative), in a fixed order; zero amounts are left out.</summary>
    public static IReadOnlyList<(string Type, decimal Gross)> Gross(QuoteAdjustments q) =>
        new[] { (Discount, -q.DiscountAmount), (Shipping, q.ShippingCost), (Other, q.OtherCost) }.Where(x => x.Item2 != 0).ToList();

    /// <summary>
    /// The share of the quoted amounts for a document that covers only part of the award (purchase orders placed in several batches): cumulative
    /// ordered value × quoted amount / award value, minus what earlier documents already carry – the document that completes the award closes exactly.
    /// </summary>
    public static IReadOnlyList<(string Type, decimal Gross)> Share(IReadOnlyList<(string Type, decimal Gross)> quoted, decimal awardBase, decimal orderedBefore,
        decimal orderedNow, IReadOnlyDictionary<string, decimal> carriedBefore, int decimals)
    {
        var result = new List<(string, decimal)>();
        if (awardBase <= 0) return result;
        var cumulative = orderedBefore + orderedNow;
        foreach (var (type, gross) in quoted)
        {
            var cum = cumulative >= awardBase ? gross : Math.Round(gross * cumulative / awardBase, decimals, MidpointRounding.AwayFromZero);
            var share = cum - carriedBefore.GetValueOrDefault(type);
            if (share != 0) result.Add((type, share));
        }
        return result;
    }

    /// <summary>Adjustment lines for the given quoted (gross) amounts on a document whose lines carry the given (amount excl. VAT, VAT rate).</summary>
    public static IReadOnlyList<AdjustmentLine> Build(IReadOnlyList<(string Type, decimal Gross)> gross, IReadOnlyList<(decimal Amount, decimal VatRate)> lines,
        int decimals, long? quotationId)
    {
        var groups = lines.GroupBy(l => l.VatRate).Select(g => (Rate: g.Key, Gross: g.Sum(l => l.Amount * (1 + g.Key / 100m)))).OrderBy(g => g.Rate).ToList();
        if (groups.Count == 0 || groups.Sum(g => g.Gross) <= 0) groups = [(lines.Count > 0 ? lines[0].VatRate : 0m, 1m)];
        var total = groups.Sum(g => g.Gross);
        var result = new List<AdjustmentLine>();
        foreach (var (type, amount) in gross)
        {
            var left = amount;
            for (var i = 0; i < groups.Count; i++)
            {
                var part = i == groups.Count - 1 ? left : Math.Round(amount * groups[i].Gross / total, decimals, MidpointRounding.AwayFromZero);
                left -= part;
                if (part == 0) continue;
                var net = Math.Round(part / (1 + groups[i].Rate / 100m), decimals, MidpointRounding.AwayFromZero);
                var text = groups.Count > 1 ? $"{Label(type)} (thuế suất {groups[i].Rate:0.##}%)" : Label(type);
                result.Add(new AdjustmentLine(type, text, groups[i].Rate, part, net, quotationId));
            }
        }
        return result;
    }
}
