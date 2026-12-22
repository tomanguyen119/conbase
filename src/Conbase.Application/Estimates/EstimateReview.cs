using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Estimates;

/// <summary>Review state of a BOQ version (V080). <c>Integrity</c>: NONE (not approved through the review), MATCH, MISMATCH (content changed after
/// approval outside the application – evidence only, nothing is blocked or repaired).</summary>
public sealed record EstimateReviewDto(long BoqId, string Status, bool IsLocked, bool InDossier, long? CreatedBy, long? ReviewInstanceId, long? SubmittedBy,
    string? SubmittedByName, DateTime? SubmittedAt, long? ApprovedBy, string? ApprovedByName, DateTime? ApprovedAt, decimal? ApprovedTotal, decimal CurrentTotal,
    string Integrity, string? ApprovedFingerprint, string? CurrentFingerprint, bool CanSubmit);

public sealed record EstimateSubmitInput(string? Note);

public sealed record ReviewHead(long Id, string BoqNo, string BoqName, int VersionNo, string Status, bool IsLocked, long? CreatedBy, long? ProjectId,
    long? TenderPackageId, long? EstimateFileId, string? VariantCode, decimal TotalAmount, long? ReviewInstanceId, long? SubmittedBy, string? SubmittedByName,
    DateTime? SubmittedAt, long? ApprovedBy, string? ApprovedByName, DateTime? ApprovedAt, decimal? ApprovedTotal, byte[]? ApprovedHash, bool HasLines);

public interface IEstimateReviewRepository
{
    Task<ReviewHead?> HeadAsync(long tenantId, long boqId);
    Task SubmitAsync(long boqId, long instanceId, long userId);
    /// <summary>APPROVED + locked; the approver, the time, the total and the fingerprint of the content as it is now, in one statement.</summary>
    Task ApproveAsync(long boqId, long userId);
    Task BackToDraftAsync(long boqId, long userId);
    /// <summary>SHA-256 of the lines, the unit price analysis and the quantity takeoff of the BOQ (the same expression as at approval).</summary>
    Task<byte[]> FingerprintAsync(long boqId);
}

/// <summary>
/// Review of BOQs (docs/19 §5.9, V080/V081) – versions of estimate dossiers and BOQs outside a dossier alike: the BOQ is submitted to the ESTIMATE_VERSION
/// workflow (est.boq.manage, scope of the project or tender), cannot be edited while pending, and on approval is locked with a fingerprint of its content.
/// Rejected / returned / cancelled it goes back to draft. The workflow keeps who acted and when; the submitter cannot approve (workflow rule) and neither
/// can the author of the BOQ. Cost estimates calculated on an approved BOQ go through the COST_ESTIMATE workflow (<see cref="SubmitEstimateAsync"/>).
/// </summary>
public sealed class EstimateReviewService(IEstimateReviewRepository repo, EstimateService estimates, ICurrentUser me, IDbSession db, IAuditService audit,
    WorkflowService workflow, IAuthorizationService authz, IEstimateRepository estimateRepo)
{
    public async Task<EstimateReviewDto> GetAsync(long boqId)
    {
        var b = await estimates.ViewableAsync(boqId);
        var h = (await repo.HeadAsync(me.TenantId, b.Id))!;
        var canManage = await authz.HasPermissionAsync(Permissions.Estimate.BoqManage);
        return await DtoAsync(h, canManage);
    }

    public async Task<EstimateReviewDto> SubmitAsync(long boqId, EstimateSubmitInput input)
    {
        var b = await estimates.EditableHeadAsync(boqId);
        var h = (await repo.HeadAsync(me.TenantId, b.Id))!;
        if (!h.HasLines) throw new BusinessRuleException("BOQ_EMPTY", "BOQ chưa có dòng khối lượng.");
        var note = AdminService.Optional(input.Note, "note", 1000);
        await db.InTransactionAsync(async () =>
        {
            var title = h.EstimateFileId is null
                ? $"BOQ {h.BoqNo} – {h.BoqName} (phiên bản {h.VersionNo})"
                : $"Phiên bản dự toán {h.BoqNo} – {h.BoqName} (phương án {h.VariantCode} v{h.VersionNo})";
            if (note is not null) title = $"{title}: {note}";
            if (title.Length > 255) title = title[..255];
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.EstimateVersion, h.Id, h.BoqNo, title, h.TotalAmount, h.ProjectId, null));
            await repo.SubmitAsync(h.Id, instanceId, me.UserId);
            await audit.WriteAsync("SUBMIT", "est.Boq", h.Id, new { h.Status }, new { Status = BoqStatus.PendingApproval, instanceId, h.TotalAmount, note });
        });
        return await DtoAsync((await repo.HeadAsync(me.TenantId, h.Id))!, true);
    }

    private async Task<EstimateReviewDto> DtoAsync(ReviewHead h, bool canManage)
    {
        string integrity = "NONE";
        string? current = null;
        if (h.ApprovedHash is { Length: > 0 } approved)
        {
            var now = await repo.FingerprintAsync(h.Id);
            current = Convert.ToHexString(now);
            integrity = now.AsSpan().SequenceEqual(approved) ? "MATCH" : "MISMATCH";
        }
        return new EstimateReviewDto(h.Id, h.Status, h.IsLocked, h.EstimateFileId is not null, h.CreatedBy, h.ReviewInstanceId, h.SubmittedBy, h.SubmittedByName,
            h.SubmittedAt, h.ApprovedBy, h.ApprovedByName, h.ApprovedAt, h.ApprovedTotal, h.TotalAmount, integrity,
            h.ApprovedHash is { Length: > 0 } ? Convert.ToHexString(h.ApprovedHash) : null, current,
            canManage && h.Status == BoqStatus.Draft && !h.IsLocked && h.HasLines);
    }

    /// <summary>
    /// Submits a cost estimate to the COST_ESTIMATE workflow (est.estimate.manage). R1 is checked here and again at final approval: the BOQ must be
    /// approved or locked and unchanged since the estimate was calculated.
    /// </summary>
    public async Task<EstimateDto> SubmitEstimateAsync(long estimateId, EstimateSubmitInput input)
    {
        var e = await estimates.EstimateForAsync(estimateId, Permissions.Estimate.Manage);
        if (e.Status != "DRAFT") throw new BusinessRuleException("INVALID_STATUS", "Dự toán đã trình duyệt hoặc đã được xử lý.");
        await estimates.EnsureApprovableAsync(e.Id);
        var note = AdminService.Optional(input.Note, "note", 1000);
        await db.InTransactionAsync(async () =>
        {
            var title = $"Dự toán chi phí {e.EstimateNo}";
            if (note is not null) title = $"{title}: {note}";
            if (title.Length > 255) title = title[..255];
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.CostEstimate, e.Id, e.EstimateNo, title, e.TotalAmount, e.ProjectId, null));
            if (!await estimateRepo.SubmitEstimateAsync(e.Id, instanceId, me.UserId))
                throw new ConflictException("Dự toán vừa được người khác cập nhật. Tải lại rồi thử lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("SUBMIT", "est.Estimate", e.Id, new { e.Status }, new { Status = "PENDING_APPROVAL", instanceId, e.TotalAmount, note });
        });
        return (await estimateRepo.GetEstimateDtoAsync(me.TenantId, e.Id))!;
    }
}

/// <summary>Workflow callbacks of COST_ESTIMATE: approved → APPROVED (R1 checked again; the author cannot approve); rejected → REJECTED;
/// returned / cancelled → DRAFT (the author may correct the rates or make a new estimate and submit again).</summary>
public sealed class CostEstimateHandler(IEstimateRepository repo, EstimateService estimates, IAuditService audit, ICurrentUser me, SelfApprovalPolicy selfApproval) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.CostEstimate;

    /// <summary>Step conditions may read the estimate type (V093).</summary>
    public IReadOnlyList<ConditionField> ConditionFields { get; } =
        [new("estimateType", "Loại dự toán", "enum", [new("TENDER", "Dự thầu"), new("BUDGET", "Ngân sách"), new("REVISED", "Điều chỉnh")])];

    public async Task<IReadOnlyDictionary<string, string?>> ConditionValuesAsync(long documentId) =>
        new Dictionary<string, string?> { ["estimateType"] = (await repo.GetEstimateDtoAsync(me.TenantId, documentId))?.EstimateType };

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        try { await estimates.EnsureEstimateVisibleAsync(documentId); return true; }
        catch (AppException) { return false; }
    }

    private async Task<EstimateRow> PendingAsync(InstanceRow instance)
    {
        var e = await repo.GetEstimateAsync(me.TenantId, instance.CompanyId, instance.DocumentId) ?? throw new NotFoundException("Dự toán", instance.DocumentId);
        if (e.Status != "PENDING_APPROVAL" || e.WorkflowInstanceId != instance.Id)
            throw new BusinessRuleException("INVALID_STATUS", "Dự toán không ở trạng thái chờ duyệt của quy trình này.");
        return e;
    }

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        var e = await PendingAsync(instance);
        if (e.CreatedBy == me.UserId && !await selfApproval.AllowedAsync(instance)) throw new ForbiddenException("Người lập dự toán không được tự phê duyệt (cần quyền wf.approval.self).");
        await estimates.EnsureApprovableAsync(e.Id);
        await SetAsync(e, instance, "APPROVED", "APPROVE");
        // M-14: in the approval transaction, the approved estimate of an older version of the scope becomes SUPERSEDED (one current approved estimate)
        foreach (var old in await repo.SupersedePreviousAsync(me.TenantId, e.Id, me.UserId))
            await audit.WriteAsync("SUPERSEDE", "est.Estimate", old, new { Status = "APPROVED" }, new { Status = "SUPERSEDED", SupersededBy = e.Id });
    }

    public async Task OnRejectedAsync(InstanceRow instance) => await SetAsync(await PendingAsync(instance), instance, "REJECTED", "REJECT");
    public async Task OnReturnedAsync(InstanceRow instance) => await SetAsync(await PendingAsync(instance), instance, "DRAFT", "WORKFLOW_RETURNED");
    public async Task OnCancelledAsync(InstanceRow instance) => await SetAsync(await PendingAsync(instance), instance, "DRAFT", "WORKFLOW_CANCELLED");

    private async Task SetAsync(EstimateRow e, InstanceRow instance, string status, string action)
    {
        if (!await repo.DecideEstimateAsync(e.Id, instance.Id, status, me.UserId))
            throw new ConflictException("Dự toán vừa được người khác cập nhật. Tải lại rồi thử lại.", "CONCURRENCY_CONFLICT");
        await audit.WriteAsync(action, "est.Estimate", e.Id, new { e.Status }, new { Status = status, WorkflowInstanceId = instance.Id, e.TotalAmount });
    }
}

/// <summary>Workflow callbacks of ESTIMATE_VERSION: approve → APPROVED + locked + fingerprint; reject / return / cancel → DRAFT.</summary>
public sealed class EstimateVersionHandler(IEstimateReviewRepository repo, EstimateService estimates, IAuditService audit, ICurrentUser me, SelfApprovalPolicy selfApproval) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.EstimateVersion;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        try { await estimates.ViewableAsync(documentId); return true; }
        catch (AppException) { return false; }
    }

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        var h = await PendingAsync(instance);
        if (h.CreatedBy == me.UserId && !await selfApproval.AllowedAsync(instance)) throw new ForbiddenException("Người lập phiên bản dự toán không được tự phê duyệt (cần quyền wf.approval.self).");
        await repo.ApproveAsync(h.Id, me.UserId);
        // D4-02: the fingerprint stored by the approval itself (computing it again read the whole version a second time – seconds at 100 000 lines)
        var fp = (await repo.HeadAsync(me.TenantId, h.Id))?.ApprovedHash ?? await repo.FingerprintAsync(h.Id);
        await audit.WriteAsync("APPROVE", "est.Boq", h.Id, new { h.Status }, new
        {
            Status = BoqStatus.Approved, IsLocked = true, h.TotalAmount, WorkflowInstanceId = instance.Id, Fingerprint = Convert.ToHexString(fp),
        });
    }

    public Task OnRejectedAsync(InstanceRow instance) => BackAsync(instance, "WORKFLOW_REJECTED");
    public Task OnReturnedAsync(InstanceRow instance) => BackAsync(instance, "WORKFLOW_RETURNED");
    public Task OnCancelledAsync(InstanceRow instance) => BackAsync(instance, "WORKFLOW_CANCELLED");

    private async Task BackAsync(InstanceRow instance, string action)
    {
        var h = await PendingAsync(instance);
        await repo.BackToDraftAsync(h.Id, me.UserId);
        await audit.WriteAsync(action, "est.Boq", h.Id, new { h.Status }, new { Status = BoqStatus.Draft, WorkflowInstanceId = instance.Id });
    }

    private async Task<ReviewHead> PendingAsync(InstanceRow instance)
    {
        var h = await repo.HeadAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Phiên bản dự toán", instance.DocumentId);
        if (h.Status != BoqStatus.PendingApproval || h.ReviewInstanceId != instance.Id)
            throw new BusinessRuleException("INVALID_STATUS", "Phiên bản dự toán không ở trạng thái chờ duyệt của quy trình này.");
        return h;
    }
}
