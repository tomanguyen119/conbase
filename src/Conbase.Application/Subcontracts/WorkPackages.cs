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
/// <summary>A package line: a BOQ work item (BoqItemId set, BoqQuantity = the BOQ quantity) or an item entered on the package (IsCustom).</summary>
public sealed record WorkPackageItemDto(long Id, long? BoqItemId, string ItemNo, string Description, long? UomId, string? UomCode, decimal Quantity,
    decimal? BoqQuantity, decimal UnitPrice, decimal Amount, string? Note, bool IsCustom);
public sealed record WorkPackageDetail(long Id, string PackageCode, string PackageName, long ProjectId, string ProjectCode, string ProjectName,
    string? ScopeOfWork, decimal BudgetAmount, DateOnly? PlannedStart, DateOnly? PlannedEnd, long? ContractId, string? ContractNo, string? ContractStatus,
    decimal? ContractValue, string Status, string RowVersion, DateTime CreatedAt, IReadOnlyList<WorkPackageItemDto> Items, IReadOnlyList<LinkedDocument> Rfqs);
/// <summary>Either BoqItemId (a work item of the project's approved estimate) or Description + UomId + UnitPrice (a new work item).</summary>
public sealed record WorkPackageItemInput(long? BoqItemId, decimal Quantity, string? Note, string? ItemNo = null, string? Description = null, long? UomId = null,
    decimal? UnitPrice = null);
public sealed record WorkPackageInput(long ProjectId, string PackageName, string? ScopeOfWork, decimal? BudgetAmount, DateOnly? PlannedStart,
    DateOnly? PlannedEnd, IReadOnlyList<WorkPackageItemInput> Items, string? RowVersion = null);
public sealed record WorkPackageRfqInput(string? Title, DateTime DeadlineAt, string CurrencyCode, string? DeliveryLocation, string? Terms);

public sealed record WorkPackageHeadRow(long Id, long TenantId, long CompanyId, long ProjectId, string PackageCode, string PackageName, long? ContractId, string Status);
public sealed record BoqItemAvailability(long Id, string ItemNo, string Description, long? UomId, decimal Quantity, decimal UnitPrice, decimal UsedElsewhere);
public sealed record CleanWorkPackageItem(long? BoqItemId, decimal Quantity, string? Note, string? ItemNo = null, string? Description = null, long? UomId = null,
    decimal? UnitPrice = null);
/// <summary>A work item of an approved/locked BOQ of the project with what is still free to package (Remaining = Quantity − Packaged elsewhere).</summary>
public sealed record PackageableBoqItem(long Id, long BoqId, string BoqNo, string BoqName, int VersionNo, long? ParentItemId, string? SectionNo,
    string? SectionDescription, string ItemNo, string ItemType, string Description, long? UomId, string? UomCode, decimal Quantity, decimal UnitPrice,
    decimal Packaged, decimal Remaining, int SortOrder);
public sealed record PackageUom(long Id, string UomCode, string UomName);
/// <summary>What a package can be built from: the estimate's work items and the units for items entered by hand.</summary>
public sealed record WorkPackageSources(IReadOnlyList<PackageableBoqItem> BoqItems, IReadOnlyList<PackageUom> Uoms);

public interface IWorkPackageRepository
{
    Task<PagedResult<WorkPackageListItem>> ListAsync(long tenantId, long companyId, WorkPackageQuery q, ProjectScope scope, long userId);
    Task<WorkPackageHeadRow?> GetHeadAsync(long tenantId, long companyId, long id, bool forUpdate = false);
    Task<WorkPackageDetail?> GetAsync(long tenantId, long id);
    Task<string?> ProjectStatusAsync(long tenantId, long companyId, long projectId);
    /// <summary>BOQ item of an approved BOQ of the project, with the quantity already packaged in other active packages.</summary>
    Task<BoqItemAvailability?> BoqItemAsync(long tenantId, long projectId, long boqItemId, long? excludePackageId);
    Task<IReadOnlyList<PackageableBoqItem>> PackageableBoqItemsAsync(long tenantId, long projectId, long? excludePackageId);
    Task<IReadOnlyList<PackageUom>> UomsAsync(long tenantId);
    Task<bool> UomUsableAsync(long tenantId, long uomId);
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

    /// <summary>
    /// Work items of the project's approved estimate (BOQ) with the quantity still free to package, plus the units for new items. Readable with
    /// sub.package.view in the project's scope: no est.boq.view needed to build a package. excludePackageId (when editing) counts that package's own
    /// quantities as free again; it must be a package of the same project.
    /// </summary>
    public async Task<WorkPackageSources> SourcesAsync(long projectId, long? excludePackageId)
    {
        await authz.EnsurePermissionAsync(Permissions.Subcontract.PackageView);
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Subcontract.PackageView);
        if (await repo.ProjectStatusAsync(me.TenantId, me.CompanyId, projectId) is null) throw new NotFoundException("Dự án", projectId);
        if (excludePackageId is { } ex && (await repo.GetHeadAsync(me.TenantId, me.CompanyId, ex))?.ProjectId != projectId)
            throw ValidationException.For("excludePackageId", "Gói thầu phụ không thuộc dự án.");
        return new WorkPackageSources(await repo.PackageableBoqItemsAsync(me.TenantId, projectId, excludePackageId), await repo.UomsAsync(me.TenantId));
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
        // RFQ lines keep the BOQ link of estimate items; new items go out by description + unit (no BOQ link)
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
        if (i.Items is null || i.Items.Count == 0) throw ValidationException.For("items", "Chọn ít nhất một hạng mục (từ dự toán hoặc thêm mới).");
        if (i.Items.Count > 500) throw ValidationException.For("items", "Tối đa 500 hạng mục.");
        var boqIds = i.Items.Where(x => x.BoqItemId is not null).Select(x => x.BoqItemId).ToList();
        if (boqIds.Distinct().Count() != boqIds.Count) throw ValidationException.For("items", "Mỗi hạng mục dự toán chỉ chọn một lần.");
        var items = new List<CleanWorkPackageItem>();
        var customNos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var explicitNos = i.Items.Where(x => x.BoqItemId is null && !string.IsNullOrWhiteSpace(x.ItemNo)).Select(x => x.ItemNo!.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        decimal budget = 0;
        for (var n = 0; n < i.Items.Count; n++)
        {
            var x = i.Items[n];
            if (x.Quantity <= 0) throw ValidationException.For($"items[{n}].quantity", "Khối lượng phải > 0.");
            var note = AdminService.Optional(x.Note, $"items[{n}].note", 500);
            if (x.BoqItemId is { } boqItemId)
            {
                if (x.Description is not null || x.UomId is not null || x.UnitPrice is not null || x.ItemNo is not null)
                    throw ValidationException.For($"items[{n}].boqItemId", "Hạng mục lấy từ dự toán dùng mô tả, ĐVT và đơn giá của dự toán.");
                var b = await repo.BoqItemAsync(me.TenantId, i.ProjectId, boqItemId, id)
                        ?? throw ValidationException.For($"items[{n}].boqItemId", "Hạng mục phải thuộc BOQ đã duyệt của dự án.");
                var available = b.Quantity - b.UsedElsewhere;
                if (x.Quantity > available)
                    throw new BusinessRuleException("QTY_EXCEEDS_BOQ", $"Hạng mục {b.ItemNo}: khối lượng {x.Quantity:0.###} vượt khối lượng BOQ còn lại {available:0.###}.");
                items.Add(new CleanWorkPackageItem(boqItemId, x.Quantity, note));
                budget += Math.Round(x.Quantity * b.UnitPrice, 4);
                continue;
            }
            // new work item, not in the estimate
            var description = AdminService.Required(x.Description, $"items[{n}].description", 1000);
            if (x.UomId is not { } uom || !await repo.UomUsableAsync(me.TenantId, uom)) throw ValidationException.For($"items[{n}].uomId", "Chọn đơn vị tính hợp lệ.");
            if (x.UnitPrice is not { } price || price < 0) throw ValidationException.For($"items[{n}].unitPrice", "Đơn giá dự kiến phải ≥ 0.");
            if (decimal.Round(price, 4) != price) throw ValidationException.For($"items[{n}].unitPrice", "Đơn giá tối đa 4 chữ số thập phân.");
            var itemNo = AdminService.Optional(x.ItemNo, $"items[{n}].itemNo", 50);
            if (itemNo is null) // PS.1, PS.2 … skipping numbers typed on other lines of the package
            {
                var k = 1;
                while (customNos.Contains($"PS.{k}") || explicitNos.Contains($"PS.{k}")) k++;
                itemNo = $"PS.{k}";
            }
            if (!customNos.Add(itemNo)) throw ValidationException.For($"items[{n}].itemNo", "Số hiệu hạng mục mới bị trùng trong gói.");
            items.Add(new CleanWorkPackageItem(null, x.Quantity, note, itemNo, description, uom, price));
            budget += Math.Round(x.Quantity * price, 4);
        }
        var clean = i with { PackageName = AdminService.Required(i.PackageName, "packageName"), ScopeOfWork = AdminService.Optional(i.ScopeOfWork, "scopeOfWork", 8000) };
        return (clean, items, i.BudgetAmount ?? budget);
    }
}
