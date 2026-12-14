using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Rfqs;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Purchasing;

public sealed class PrQuery : ListQuery
{
    public long? ProjectId { get; set; }
}

public sealed record PrListItem(long Id, string PrNo, long ProjectId, string ProjectCode, string ProjectName, DateOnly RequestDate, DateOnly? RequiredDate,
    string RequestedByName, decimal EstimatedAmount, int Lines, string Status);

/// <summary>ReservedQuantity = quantity on purchase orders that are not cancelled (drafts included), OrderedQuantity = on approved POs.</summary>
public sealed record PrLineDto(long Id, int LineNo, long MaterialId, string MaterialCode, string MaterialName, string? Description, long UomId, string UomCode,
    decimal Quantity, decimal EstimatedUnitPrice, decimal EstimatedAmount, long? BoqItemId, string? BoqItemNo, long? CostCodeId, string? CostCode,
    DateOnly? RequiredDate, decimal OrderedQuantity, decimal ReservedQuantity, decimal RemainingQuantity);

public sealed record LinkedDocument(long Id, string No, string Title, string Status, decimal? Amount);

public sealed record PrDetail(long Id, string PrNo, long ProjectId, string ProjectCode, string ProjectName, DateOnly RequestDate, DateOnly? RequiredDate,
    long RequestedBy, string RequestedByName, string? Purpose, decimal EstimatedAmount, long? WorkflowInstanceId, string Status, string RowVersion,
    DateTime CreatedAt, IReadOnlyList<PrLineDto> Lines, IReadOnlyList<LinkedDocument> Rfqs, IReadOnlyList<LinkedDocument> PurchaseOrders);

public sealed record PrLineInput(long MaterialId, string? Description, decimal Quantity, decimal? EstimatedUnitPrice, long? BoqItemId, long? CostCodeId,
    DateOnly? RequiredDate);
public sealed record PrInput(long ProjectId, DateOnly? RequestDate, DateOnly? RequiredDate, string? Purpose, IReadOnlyList<PrLineInput> Lines, string? RowVersion = null);
public sealed record PrRfqInput(string Title, DateTime DeadlineAt, string CurrencyCode, string? DeliveryLocation, string? Terms, IReadOnlyList<long>? LineIds);

public sealed record PrHeadRow(long Id, long TenantId, long CompanyId, string PrNo, long ProjectId, long RequestedBy, decimal EstimatedAmount, string Status);
public sealed record PrLineRemaining(long Id, long PrId, long MaterialId, long UomId, string Description, decimal Quantity, decimal Reserved, long? BoqItemId, long? CostCodeId);
public sealed record CleanPrLine(long MaterialId, string Description, long UomId, decimal Quantity, decimal EstimatedUnitPrice, long? BoqItemId, long? CostCodeId,
    DateOnly? RequiredDate);

public interface IPurchaseRequestRepository
{
    Task<PagedResult<PrListItem>> ListAsync(long tenantId, long companyId, PrQuery q, ProjectScope scope, long userId);
    Task<PrHeadRow?> GetHeadAsync(long tenantId, long companyId, long id, bool forUpdate = false);
    Task<PrHeadRow?> GetHeadByIdAsync(long tenantId, long id);
    Task<PrDetail?> GetAsync(long tenantId, long id);
    Task<MaterialRef?> MaterialAsync(long tenantId, long materialId);
    Task<decimal?> LatestPriceAsync(long tenantId, long materialId);
    /// <summary>BOQ item of an APPROVED/LOCKED BOQ of the project (not a section).</summary>
    Task<bool> BoqItemUsableAsync(long tenantId, long projectId, long boqItemId);
    Task<bool> CostCodeUsableAsync(long tenantId, long costCodeId);
    Task<long> InsertAsync(long tenantId, long companyId, string prNo, long projectId, DateOnly requestDate, DateOnly? requiredDate, string? purpose,
        decimal amount, long userId);
    Task<bool> UpdateAsync(long id, DateOnly requestDate, DateOnly? requiredDate, string? purpose, decimal amount, byte[] rowVersion, long userId);
    Task ReplaceLinesAsync(long tenantId, long prId, IReadOnlyList<CleanPrLine> lines, long userId);
    Task SetStatusAsync(long id, string status, long userId);
    Task SetWorkflowAsync(long id, long instanceId, long userId);
    Task<IReadOnlyList<PrLineRemaining>> RemainingLinesAsync(long prId, long? excludePoId = null);
    Task<int> ActivePoCountAsync(long prId);
    Task<long?> PrIdOfLineAsync(long tenantId, long prLineId);
    /// <summary>Adds (or removes with a negative delta) approved quantities and re-derives the PR status from them.</summary>
    Task ApplyOrderedAsync(IReadOnlyList<(long PrLineId, decimal Delta)> deltas, long userId);
}

public sealed class PurchaseRequestService(
    IPurchaseRequestRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit, INumberingService numbering,
    WorkflowService workflow, RfqService rfqs, IClock clock, IBusinessEvents events)
{
    public async Task<PagedResult<PrListItem>> ListAsync(PrQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Purchase.RequestView);
        if (q.Status is not null && !PrStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        var scope = await authz.GetProjectScopeAsync(Permissions.Purchase.RequestView);
        return await repo.ListAsync(me.TenantId, me.CompanyId, q, scope, me.UserId);
    }

    public async Task<PrDetail> GetAsync(long id)
    {
        var head = await HeadAsync(id, Permissions.Purchase.RequestView);
        return (await repo.GetAsync(me.TenantId, head.Id))!;
    }

    public async Task<PrDetail> CreateAsync(PrInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Purchase.RequestCreate);
        await authz.EnsureProjectAccessAsync(input.ProjectId, Permissions.Purchase.RequestCreate);
        var (requestDate, requiredDate, purpose, lines) = await ValidateAsync(input);
        var id = await db.InTransactionAsync(async () =>
        {
            var no = await numbering.NextAsync("PURCHASE_REQUEST", "DNM");
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, no, input.ProjectId, requestDate, requiredDate, purpose, Total(lines), me.UserId);
            await repo.ReplaceLinesAsync(me.TenantId, newId, lines, me.UserId);
            await audit.WriteAsync("CREATE", "pur.PurchaseRequest", newId, null, new { input.ProjectId, requestDate, requiredDate, purpose, lines });
            await events.PublishAsync(AiOs.BusinessEventTypes.PurchaseRequestCreated, "pur.PurchaseRequest", newId,
                new { purchaseRequestId = newId, prNo = no, projectId = input.ProjectId, requiredDate, estimatedAmount = Total(lines), lineCount = lines.Count },
                input.ProjectId, $"pr:{newId}:created");
            return newId;
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<PrDetail> UpdateAsync(long id, PrInput input)
    {
        var head = await EditableAsync(id);
        if (input.ProjectId != head.ProjectId) throw ValidationException.For("projectId", "Không được đổi dự án của đề nghị mua.");
        var (requestDate, requiredDate, purpose, lines) = await ValidateAsync(input);
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateAsync(id, requestDate, requiredDate, purpose, Total(lines), rv, me.UserId))
                throw new ConflictException("Đề nghị mua đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.ReplaceLinesAsync(me.TenantId, id, lines, me.UserId);
            await audit.WriteAsync("UPDATE", "pur.PurchaseRequest", id, null, new { requestDate, requiredDate, purpose, lines });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<PrDetail> SubmitAsync(long id)
    {
        var head = await EditableAsync(id);
        var detail = (await repo.GetAsync(me.TenantId, id))!;
        if (detail.Lines.Count == 0) throw new BusinessRuleException("PR_NO_LINES", "Đề nghị mua chưa có dòng vật tư.");
        await db.InTransactionAsync(async () =>
        {
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.PurchaseRequest, id, head.PrNo,
                $"Đề nghị mua {head.PrNo} – {detail.ProjectName}", head.EstimatedAmount, head.ProjectId, null));
            await repo.SetWorkflowAsync(id, instanceId, me.UserId);
            await audit.WriteAsync("SUBMIT", "pur.PurchaseRequest", id, new { head.Status }, new { Status = PrStatus.PendingApproval, instanceId });
            await events.PublishAsync(AiOs.BusinessEventTypes.PurchaseRequestSubmitted, "pur.PurchaseRequest", id,
                new { purchaseRequestId = id, prNo = head.PrNo, projectId = head.ProjectId, estimatedAmount = head.EstimatedAmount, workflowInstanceId = instanceId },
                head.ProjectId, $"pr:{id}:submitted:{instanceId}");
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    /// <summary>A request can be cancelled while nothing has been sourced from it (no live purchase order).</summary>
    public async Task<PrDetail> CancelAsync(long id, ReasonInput input)
    {
        var head = await HeadAsync(id, Permissions.Purchase.RequestCreate);
        var reason = AdminService.Required(input.Reason, "reason", 1000);
        if (head.Status is not (PrStatus.Draft or PrStatus.Rejected or PrStatus.Approved))
            throw new BusinessRuleException("INVALID_STATUS", "Chỉ hủy đề nghị ở trạng thái Nháp, Bị từ chối hoặc Đã duyệt (chưa đặt hàng).");
        await db.InTransactionAsync(async () =>
        {
            if (await repo.ActivePoCountAsync(id) > 0) throw new BusinessRuleException("PR_HAS_ORDERS", "Đề nghị đã có đơn mua hàng – không thể hủy.");
            await repo.SetStatusAsync(id, PrStatus.Cancelled, me.UserId);
            await audit.WriteAsync("CANCEL", "pur.PurchaseRequest", id, new { head.Status }, new { Status = PrStatus.Cancelled, reason });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    /// <summary>Stops further sourcing; quantities already ordered stay as they are.</summary>
    public async Task<PrDetail> CloseAsync(long id)
    {
        var head = await HeadAsync(id, Permissions.Purchase.RequestCreate);
        if (!PrStatus.Orderable.Contains(head.Status)) throw new BusinessRuleException("INVALID_STATUS", "Chỉ đóng đề nghị đã duyệt.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetStatusAsync(id, PrStatus.Closed, me.UserId);
            await audit.WriteAsync("CLOSE", "pur.PurchaseRequest", id, new { head.Status }, new { Status = PrStatus.Closed });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    /// <summary>Creates a draft RFQ for the not-yet-ordered quantities of an approved request (lines keep the link to the request line).</summary>
    public async Task<RfqDetail> CreateRfqAsync(long id, PrRfqInput input)
    {
        var head = await HeadAsync(id, Permissions.Purchase.RequestView);
        if (!PrStatus.Orderable.Contains(head.Status)) throw new BusinessRuleException("PR_NOT_APPROVED", "Chỉ lập yêu cầu báo giá từ đề nghị đã duyệt.");
        var remaining = (await repo.RemainingLinesAsync(id)).Where(l => l.Quantity - l.Reserved > 0).ToList();
        if (input.LineIds is { Count: > 0 } ids) remaining = remaining.Where(l => ids.Contains(l.Id)).ToList();
        if (remaining.Count == 0) throw new BusinessRuleException("PR_NOTHING_TO_SOURCE", "Không còn khối lượng nào cần mua.");
        return await rfqs.CreateAsync(new RfqInput(head.ProjectId, input.Title, "MATERIAL", input.DeadlineAt, input.CurrencyCode, input.DeliveryLocation, input.Terms,
            remaining.Select(l => new RfqLineInput(l.MaterialId, l.Description, null, l.UomId, l.Quantity - l.Reserved, l.Id, l.BoqItemId)).ToList(),
            null, id));
    }

    // ------------------------------------------------------------ helpers
    private static decimal Total(IReadOnlyList<CleanPrLine> lines) => lines.Sum(l => Math.Round(l.Quantity * l.EstimatedUnitPrice, 4));

    private async Task<PrHeadRow> HeadAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var head = await repo.GetHeadAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Đề nghị mua", id);
        await authz.EnsureProjectAccessAsync(head.ProjectId, permission);
        return head;
    }

    /// <summary>Drafts and rejected requests are edited by the requester only.</summary>
    private async Task<PrHeadRow> EditableAsync(long id)
    {
        var head = await HeadAsync(id, Permissions.Purchase.RequestCreate);
        if (head.Status is not (PrStatus.Draft or PrStatus.Rejected))
            throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa/trình đề nghị ở trạng thái Nháp hoặc Bị từ chối.");
        if (head.RequestedBy != me.UserId && !me.IsTenantAdmin) throw new ForbiddenException("Chỉ người lập được sửa hoặc trình đề nghị này.");
        return head;
    }

    private async Task<(DateOnly, DateOnly?, string?, IReadOnlyList<CleanPrLine>)> ValidateAsync(PrInput i)
    {
        var requestDate = i.RequestDate ?? clock.Today;
        if (i.RequiredDate is { } rd && rd < requestDate) throw ValidationException.For("requiredDate", "Ngày cần hàng phải sau ngày đề nghị.");
        var purpose = AdminService.Optional(i.Purpose, "purpose", 1000);
        if (i.Lines is null || i.Lines.Count == 0) throw ValidationException.For("lines", "Cần ít nhất một dòng vật tư.");
        if (i.Lines.Count > 300) throw ValidationException.For("lines", "Tối đa 300 dòng.");
        var lines = new List<CleanPrLine>();
        for (var n = 0; n < i.Lines.Count; n++)
        {
            var l = i.Lines[n];
            if (l.Quantity <= 0) throw ValidationException.For($"lines[{n}].quantity", "Số lượng phải > 0.");
            if (l.EstimatedUnitPrice is < 0) throw ValidationException.For($"lines[{n}].estimatedUnitPrice", "Đơn giá dự kiến không được âm.");
            var m = await repo.MaterialAsync(me.TenantId, l.MaterialId) ?? throw ValidationException.For($"lines[{n}].materialId", "Vật tư không tồn tại.");
            if (m.Status != MaterialStatus.Active) throw ValidationException.For($"lines[{n}].materialId", $"Vật tư '{m.Name}' chưa được kích hoạt.");
            if (l.BoqItemId is { } b && !await repo.BoqItemUsableAsync(me.TenantId, i.ProjectId, b))
                throw ValidationException.For($"lines[{n}].boqItemId", "Hạng mục BOQ phải thuộc BOQ đã duyệt của dự án.");
            if (l.CostCodeId is { } c && !await repo.CostCodeUsableAsync(me.TenantId, c)) throw ValidationException.For($"lines[{n}].costCodeId", "Mã chi phí không hợp lệ.");
            var price = l.EstimatedUnitPrice ?? await repo.LatestPriceAsync(me.TenantId, l.MaterialId) ?? 0m;
            lines.Add(new CleanPrLine(l.MaterialId, AdminService.Optional(l.Description, $"lines[{n}].description", 1000) ?? m.Name, m.BaseUomId, l.Quantity,
                price, l.BoqItemId, l.CostCodeId, l.RequiredDate));
        }
        if (lines.GroupBy(l => (l.MaterialId, l.BoqItemId)).Any(g => g.Count() > 1))
            throw ValidationException.For("lines", "Mỗi vật tư (theo hạng mục BOQ) chỉ xuất hiện một lần – gộp số lượng.");
        return (requestDate, i.RequiredDate, purpose, lines);
    }
}

/// <summary>PURCHASE_REQUEST approval. Rejected requests can be corrected and re-submitted by the requester.</summary>
public sealed class PurchaseRequestHandler(IPurchaseRequestRepository repo, IAuditService audit, ICurrentUser me, IAuthorizationService authz,
    INotificationService notifications) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.PurchaseRequest;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        var pr = await repo.GetHeadByIdAsync(me.TenantId, documentId);
        if (pr is null) return false;
        try { await authz.EnsureProjectAccessAsync(pr.ProjectId, Permissions.Purchase.RequestView); return true; }
        catch (AppException) { return false; }
    }

    public Task OnApprovedAsync(InstanceRow instance) => SetAsync(instance, PrStatus.Approved, "Đề nghị mua {0} đã được duyệt");
    public Task OnRejectedAsync(InstanceRow instance) => SetAsync(instance, PrStatus.Rejected, "Đề nghị mua {0} bị từ chối");
    public Task OnReturnedAsync(InstanceRow instance) => SetAsync(instance, PrStatus.Draft, "Đề nghị mua {0} được trả lại để chỉnh sửa");
    public Task OnCancelledAsync(InstanceRow instance) => SetAsync(instance, PrStatus.Draft, null);

    private async Task SetAsync(InstanceRow instance, string status, string? message)
    {
        var pr = await repo.GetHeadByIdAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Đề nghị mua", instance.DocumentId);
        await repo.SetStatusAsync(pr.Id, status, me.UserId);
        await audit.WriteAsync("WORKFLOW_" + status, "pur.PurchaseRequest", pr.Id, new { pr.Status }, new { Status = status, WorkflowInstanceId = instance.Id });
        if (message is not null)
            await notifications.NotifyAsync(me.TenantId, [pr.RequestedBy], "PURCHASE", string.Format(message, pr.PrNo), null, "pur.PurchaseRequest", pr.Id);
    }
}
