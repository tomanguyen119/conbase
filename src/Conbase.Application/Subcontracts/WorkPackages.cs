using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Purchasing;
using Conbase.Application.Rfqs;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Subcontracts;

public sealed class WorkPackageQuery : ListQuery
{
    public long? ProjectId { get; set; }
}

public sealed record WorkPackageListItem(long Id, string PackageCode, string PackageName, long ProjectId, string ProjectCode, string ProjectName,
    decimal BudgetAmount, DateOnly? PlannedStart, DateOnly? PlannedEnd, int Items, long? ContractId, string? ContractNo, string Status);
public sealed record WorkPackageItemDto(long Id, long BoqItemId, string ItemNo, string Description, long? UomId, string? UomCode, decimal Quantity,
    decimal BoqQuantity, decimal UnitPrice, decimal Amount, string? Note);
public sealed record WorkPackageDetail(long Id, string PackageCode, string PackageName, long ProjectId, string ProjectCode, string ProjectName,
    string? ScopeOfWork, decimal BudgetAmount, DateOnly? PlannedStart, DateOnly? PlannedEnd, long? ContractId, string? ContractNo, string? ContractStatus,
    decimal? ContractValue, string Status, string RowVersion, DateTime CreatedAt, IReadOnlyList<WorkPackageItemDto> Items, IReadOnlyList<LinkedDocument> Rfqs);
public sealed record WorkPackageItemInput(long BoqItemId, decimal Quantity, string? Note);
public sealed record WorkPackageInput(long ProjectId, string PackageName, string? ScopeOfWork, decimal? BudgetAmount, DateOnly? PlannedStart,
    DateOnly? PlannedEnd, IReadOnlyList<WorkPackageItemInput> Items, string? RowVersion = null);
public sealed record WorkPackageRfqInput(string? Title, DateTime DeadlineAt, string CurrencyCode, string? DeliveryLocation, string? Terms);

public sealed record WorkPackageHeadRow(long Id, long TenantId, long CompanyId, long ProjectId, string PackageCode, string PackageName, long? ContractId, string Status);
public sealed record BoqItemAvailability(long Id, string ItemNo, string Description, long? UomId, decimal Quantity, decimal UnitPrice, decimal UsedElsewhere);
public sealed record CleanWorkPackageItem(long BoqItemId, decimal Quantity, string? Note);

public interface IWorkPackageRepository
{
    Task<PagedResult<WorkPackageListItem>> ListAsync(long tenantId, long companyId, WorkPackageQuery q, ProjectScope scope, long userId);
    Task<WorkPackageHeadRow?> GetHeadAsync(long tenantId, long companyId, long id, bool forUpdate = false);
    Task<WorkPackageDetail?> GetAsync(long tenantId, long id);
    Task<string?> ProjectStatusAsync(long tenantId, long companyId, long projectId);
    /// <summary>BOQ item of an approved BOQ of the project, with the quantity already packaged in other active packages.</summary>
    Task<BoqItemAvailability?> BoqItemAsync(long tenantId, long projectId, long boqItemId, long? excludePackageId);
    Task<string> NextCodeAsync(long projectId);
    Task<long> InsertAsync(long tenantId, long companyId, string code, WorkPackageInput i, decimal budget, long userId);
    Task<bool> UpdateAsync(long id, WorkPackageInput i, decimal budget, byte[] rowVersion, long userId);
    Task ReplaceItemsAsync(long tenantId, long packageId, IReadOnlyList<CleanWorkPackageItem> items, long userId);
    Task<bool> SetStatusAsync(long id, string fromStatus, string toStatus, long userId);
    Task<int> ActiveRfqCountAsync(long packageId);
}

/// <summary>
/// Subcontract work packages: a slice of the approved BOQ to be let to one subcontractor. Flow: DRAFT → (RFQ) BIDDING → (award approved) AWARDED →
/// (subcontract approved) CONTRACTED. A BOQ quantity can only be packaged once across active packages.
/// </summary>
public sealed class WorkPackageService(IWorkPackageRepository repo, RfqService rfqs, ICurrentUser me, IAuthorizationService authz, IDbSession db,
    IAuditService audit)
{
    public async Task<PagedResult<WorkPackageListItem>> ListAsync(WorkPackageQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Subcontract.PackageView);
        if (q.Status is not null && !WorkPackageStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        var scope = await authz.GetProjectScopeAsync(Permissions.Subcontract.PackageView);
        return await repo.ListAsync(me.TenantId, me.CompanyId, q, scope, me.UserId);
    }

    public async Task<WorkPackageDetail> GetAsync(long id)
    {
        var head = await HeadAsync(id, Permissions.Subcontract.PackageView);
        return (await repo.GetAsync(me.TenantId, head.Id))!;
    }

    public async Task<WorkPackageDetail> CreateAsync(WorkPackageInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Subcontract.PackageManage);
        await authz.EnsureProjectAccessAsync(input.ProjectId, Permissions.Subcontract.PackageManage);
        var id = await db.InTransactionAsync(async () =>
        {
            var (clean, items, budget) = await ValidateAsync(input, null);
            var code = await repo.NextCodeAsync(clean.ProjectId);
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, code, clean, budget, me.UserId);
            await repo.ReplaceItemsAsync(me.TenantId, newId, items, me.UserId);
            await audit.WriteAsync("CREATE", "sub.WorkPackage", newId, null, new { code, clean, items, budget });
            return newId;
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<WorkPackageDetail> UpdateAsync(long id, WorkPackageInput input)
    {
        var head = await HeadAsync(id, Permissions.Subcontract.PackageManage);
        if (head.Status != WorkPackageStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa gói thầu phụ ở trạng thái Nháp.");
        if (input.ProjectId != head.ProjectId) throw ValidationException.For("projectId", "Không đổi dự án của gói thầu phụ.");
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            var (clean, items, budget) = await ValidateAsync(input, id);
            if (!await repo.UpdateAsync(id, clean, budget, rv, me.UserId))
                throw new ConflictException("Gói thầu phụ đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.ReplaceItemsAsync(me.TenantId, id, items, me.UserId);
            await audit.WriteAsync("UPDATE", "sub.WorkPackage", id, null, new { clean, items, budget });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<WorkPackageDetail> CancelAsync(long id, ReasonInput input)
    {
        var head = await HeadAsync(id, Permissions.Subcontract.PackageManage);
        var reason = AdminService.Required(input.Reason, "reason", 1000);
        if (head.Status is not (WorkPackageStatus.Draft or WorkPackageStatus.Awarded))
            throw new BusinessRuleException("INVALID_STATUS", head.Status == WorkPackageStatus.Bidding
                ? "Gói đang mời báo giá – hủy phiên báo giá trước."
                : "Không thể hủy gói thầu phụ ở trạng thái này.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetStatusAsync(id, head.Status, WorkPackageStatus.Cancelled, me.UserId))
                throw new ConflictException("Gói thầu phụ vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("CANCEL", "sub.WorkPackage", id, new { head.Status }, new { Status = WorkPackageStatus.Cancelled, reason });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    /// <summary>Subcontract RFQ from the package (one active RFQ at a time). The package moves to BIDDING.</summary>
    public async Task<RfqDetail> CreateRfqAsync(long id, WorkPackageRfqInput input)
    {
        var head = await HeadAsync(id, Permissions.Subcontract.PackageManage);
        if (head.Status != WorkPackageStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ mời báo giá cho gói thầu phụ ở trạng thái Nháp.");
        var detail = (await repo.GetAsync(me.TenantId, id))!;
        if (detail.Items.Count == 0) throw new BusinessRuleException("PACKAGE_EMPTY", "Gói thầu phụ chưa có hạng mục.");
        var missingUom = detail.Items.FirstOrDefault(x => x.UomId is null);
        if (missingUom is not null) throw new BusinessRuleException("BOQ_ITEM_NO_UOM", $"Hạng mục {missingUom.ItemNo} chưa có đơn vị tính trong BOQ.");
        return await db.InTransactionAsync(async () =>
        {
            var locked = (await repo.GetHeadAsync(me.TenantId, me.CompanyId, id, forUpdate: true))!;
            if (locked.Status != WorkPackageStatus.Draft || await repo.ActiveRfqCountAsync(id) > 0)
                throw new ConflictException("Gói thầu phụ đã có phiên báo giá đang mở.", "PACKAGE_HAS_RFQ");
            var title = AdminService.Optional(input.Title, "title", 255) ?? $"Mời báo giá thầu phụ {head.PackageCode} – {head.PackageName}";
            var rfq = await rfqs.CreateForWorkPackageAsync(new RfqInput(head.ProjectId, title, "SUBCONTRACT", input.DeadlineAt, input.CurrencyCode,
                input.DeliveryLocation, input.Terms ?? detail.ScopeOfWork,
                detail.Items.Select(x => new RfqLineInput(null, x.Description, x.Note, x.UomId, x.Quantity, null, x.BoqItemId)).ToList()), id);
            await repo.SetStatusAsync(id, WorkPackageStatus.Draft, WorkPackageStatus.Bidding, me.UserId);
            await audit.WriteAsync("CREATE_RFQ", "sub.WorkPackage", id, new { head.Status }, new { Status = WorkPackageStatus.Bidding, rfqId = rfq.Id });
            return rfq;
        });
    }

    private async Task<WorkPackageHeadRow> HeadAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var head = await repo.GetHeadAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Gói thầu phụ", id);
        await authz.EnsureProjectAccessAsync(head.ProjectId, permission);
        return head;
    }

    private async Task<(WorkPackageInput, IReadOnlyList<CleanWorkPackageItem>, decimal)> ValidateAsync(WorkPackageInput i, long? id)
    {
        var status = await repo.ProjectStatusAsync(me.TenantId, me.CompanyId, i.ProjectId) ?? throw new NotFoundException("Dự án", i.ProjectId);
        if (status is not (ProjectStatus.Planning or ProjectStatus.Active)) throw new BusinessRuleException("PROJECT_NOT_OPEN", "Dự án không ở trạng thái cho phép lập gói thầu phụ.");
        if (i.PlannedStart is { } s && i.PlannedEnd is { } e && e < s) throw ValidationException.For("plannedEnd", "Ngày kết thúc phải sau ngày bắt đầu.");
        if (i.BudgetAmount is < 0) throw ValidationException.For("budgetAmount", "Ngân sách không được âm.");
        if (i.Items is null || i.Items.Count == 0) throw ValidationException.For("items", "Chọn ít nhất một hạng mục BOQ.");
        if (i.Items.Count > 500) throw ValidationException.For("items", "Tối đa 500 hạng mục.");
        if (i.Items.Select(x => x.BoqItemId).Distinct().Count() != i.Items.Count) throw ValidationException.For("items", "Mỗi hạng mục BOQ chỉ chọn một lần.");
        var items = new List<CleanWorkPackageItem>();
        decimal budget = 0;
        for (var n = 0; n < i.Items.Count; n++)
        {
            var x = i.Items[n];
            if (x.Quantity <= 0) throw ValidationException.For($"items[{n}].quantity", "Khối lượng phải > 0.");
            var b = await repo.BoqItemAsync(me.TenantId, i.ProjectId, x.BoqItemId, id)
                    ?? throw ValidationException.For($"items[{n}].boqItemId", "Hạng mục phải thuộc BOQ đã duyệt của dự án.");
            var available = b.Quantity - b.UsedElsewhere;
            if (x.Quantity > available)
                throw new BusinessRuleException("QTY_EXCEEDS_BOQ", $"Hạng mục {b.ItemNo}: khối lượng {x.Quantity:0.###} vượt khối lượng BOQ còn lại {available:0.###}.");
            items.Add(new CleanWorkPackageItem(x.BoqItemId, x.Quantity, AdminService.Optional(x.Note, $"items[{n}].note", 500)));
            budget += Math.Round(x.Quantity * b.UnitPrice, 4);
        }
        var clean = i with { PackageName = AdminService.Required(i.PackageName, "packageName"), ScopeOfWork = AdminService.Optional(i.ScopeOfWork, "scopeOfWork", 8000) };
        return (clean, items, i.BudgetAmount ?? budget);
    }
}
