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
/// Review of estimate dossier versions (docs/19 §5.9, V080): the version is submitted to the ESTIMATE_VERSION workflow (est.boq.manage, scope of the
/// project or tender), cannot be edited while pending, and on approval is locked with a fingerprint of its content. Rejected / returned / cancelled it goes
/// back to draft. The workflow keeps who acted and when; the submitter cannot approve (workflow rule) and neither can the author of the version.
/// </summary>
public sealed class EstimateReviewService(IEstimateReviewRepository repo, EstimateService estimates, ICurrentUser me, IDbSession db, IAuditService audit,
    WorkflowService workflow, IAuthorizationService authz)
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
        if (h.EstimateFileId is null)
            throw new BusinessRuleException("NOT_IN_DOSSIER", "Chỉ trình duyệt phiên bản trong hồ sơ dự toán; BOQ ngoài hồ sơ được duyệt trực tiếp.");
        if (!h.HasLines) throw new BusinessRuleException("BOQ_EMPTY", "Phiên bản chưa có dòng khối lượng.");
        var note = AdminService.Optional(input.Note, "note", 1000);
        await db.InTransactionAsync(async () =>
        {
            var title = $"Phiên bản dự toán {h.BoqNo} – {h.BoqName} (phương án {h.VariantCode} v{h.VersionNo})";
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
            canManage && h.EstimateFileId is not null && h.Status == BoqStatus.Draft && !h.IsLocked && h.HasLines);
    }
}

/// <summary>Workflow callbacks of ESTIMATE_VERSION: approve → APPROVED + locked + fingerprint; reject / return / cancel → DRAFT.</summary>
public sealed class EstimateVersionHandler(IEstimateReviewRepository repo, EstimateService estimates, IAuditService audit, ICurrentUser me) : IWorkflowDocumentHandler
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
        if (h.CreatedBy == me.UserId) throw new ForbiddenException("Người lập phiên bản dự toán không được tự phê duyệt.");
        await repo.ApproveAsync(h.Id, me.UserId);
        var fp = await repo.FingerprintAsync(h.Id);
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
