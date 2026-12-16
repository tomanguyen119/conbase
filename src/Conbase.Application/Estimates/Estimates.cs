using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Partners;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Estimates;

public sealed class BoqQuery : ListQuery
{
    public long? ProjectId { get; set; }
    public long? TenderPackageId { get; set; }
    public string? BoqType { get; set; }
    /// <summary>PROJECT: BOQs of projects only (the construction estimate); TENDER: bid BOQs only.</summary>
    public string? Owner { get; set; }
}

public sealed record BoqListItem(long Id, string BoqNo, string BoqName, string BoqType, long? ProjectId, string? ProjectCode, long? TenderPackageId,
    string? PackageCode, int VersionNo, decimal TotalAmount, string CurrencyCode, bool IsLocked, string Status, int Items, string? ProjectName = null,
    string? PackageName = null, DateTime? CreatedAt = null);

public sealed record BoqItemDto(long Id, long? ParentItemId, string ItemNo, string ItemType, string Description, string? Specification, long? UomId,
    string? UomCode, decimal Quantity, decimal UnitPrice, decimal Amount, long? MaterialId, string? MaterialCode, long? CostCodeId, string? CostCode, int SortOrder,
    long? WbsItemId = null, string? WbsCode = null, string? WbsName = null);

public sealed record EstimateDto(long Id, string EstimateNo, string EstimateType, long? ProjectId, long? TenderPackageId, long BoqId, string BoqNo, int VersionNo,
    decimal DirectCost, decimal OverheadPct, decimal ProfitPct, decimal VatPct, decimal OverheadAmount, decimal ProfitAmount, decimal VatAmount,
    decimal TotalAmount, DateTime? ApprovedAt, string Status, long? CreatedBy, string? CreatedByName, DateTime CreatedAt);

public sealed record BoqDetail(long Id, string BoqNo, string BoqName, string BoqType, long? ProjectId, string? ProjectCode, string? ProjectName,
    long? TenderPackageId, string? PackageCode, string? PackageName, long? SourceBoqId, int VersionNo, string CurrencyCode, decimal TotalAmount, bool IsLocked,
    string Status, string RowVersion, long? CreatedBy, DateTime CreatedAt, IReadOnlyList<BoqItemDto> Items, IReadOnlyList<EstimateDto> Estimates);

public sealed record BoqInput(string BoqName, string BoqType, long? ProjectId, long? TenderPackageId, string CurrencyCode);
/// <summary>A BOQ line. <c>WbsItemId</c> (V066) links a line of a project BOQ – above all a CONSTRUCTION BOQ – to a WBS item of the same project.</summary>
public sealed record BoqItemInput(long? ParentItemId, string ItemNo, string ItemType, string Description, string? Specification, long? UomId, decimal Quantity,
    decimal UnitPrice, long? MaterialId, long? CostCodeId, int SortOrder, long? WbsItemId = null);
public sealed record CostCodeDto(long Id, string CostCode, string CostName, long? ParentId, string CostElement, bool IsActive,
    string? Description = null, string CostBehavior = "DIRECT", string Variability = "VARIABLE", long? DefaultUomId = null, string? DefaultUomCode = null,
    string AllocationRule = "NONE", bool IsTimeRelated = false, int SortOrder = 0, string? RowVersion = null);
/// <summary>CBS node input. The attributes after CostElement are optional so older clients (code, name, parent, element) keep working.</summary>
public sealed record CostCodeInput(string CostCode, string CostName, long? ParentId, string CostElement, string? Description = null,
    string? CostBehavior = null, string? Variability = null, long? DefaultUomId = null, string? AllocationRule = null, bool IsTimeRelated = false,
    int SortOrder = 0, string? RowVersion = null);
public sealed record CostCodeActiveInput(bool IsActive);
public sealed record CostCodeDefaultsResult(int Added, int Skipped, IReadOnlyList<CostCodeDto> Items);
public sealed record EstimateInput(long BoqId, string EstimateType, decimal OverheadPct, decimal ProfitPct, decimal VatPct);

public sealed record BoqHead(long Id, string BoqNo, string BoqType, long? ProjectId, long? TenderPackageId, int VersionNo, long CurrencyId, bool IsLocked,
    string Status, long? CreatedBy, decimal TotalAmount);
public sealed record BoqItemRow(long Id, long BoqId, long? ParentItemId, string ItemType);
public sealed record MaterialUom(long BaseUomId, string Status);
public sealed record EstimateRow(long Id, long BoqId, string Status, long? CreatedBy);

public interface IEstimateRepository
{
    Task<PagedResult<BoqListItem>> ListAsync(long tenantId, long companyId, BoqQuery q, ProjectScope scope, bool includeTender, long userId);
    Task<BoqHead?> GetHeadAsync(long tenantId, long companyId, long id);
    Task<BoqDetail?> GetAsync(long tenantId, long companyId, long id);
    Task<bool> TenderInCompanyAsync(long tenantId, long companyId, long tenderId);
    Task<long?> FindCurrencyIdAsync(string code);
    Task<long> InsertAsync(long tenantId, long companyId, string boqNo, int version, long? sourceBoqId, BoqInput input, long currencyId, long userId);
    Task SetStatusAsync(long id, string status, bool? locked, long userId);
    Task<long> CopyItemsAsync(long tenantId, long fromBoqId, long toBoqId, long userId);
    Task RecalculateAsync(long boqId);

    Task<BoqItemRow?> GetItemAsync(long boqId, long itemId);
    Task<bool> ItemNoExistsAsync(long boqId, string itemNo, long? excludeId);
    Task<long> InsertItemAsync(long tenantId, long boqId, BoqItemInput input, long userId);
    Task UpdateItemAsync(long itemId, BoqItemInput input, long userId);
    Task<bool> ItemHasChildrenOrUsageAsync(long itemId);
    Task DeleteItemAsync(long itemId);
    Task<MaterialUom?> MaterialAsync(long tenantId, long materialId);
    Task<bool> UomUsableAsync(long tenantId, long uomId);
    /// <summary>Status of a WBS item of the project (ACTIVE / INACTIVE), null when it is not in the project.</summary>
    Task<string?> WbsStatusAsync(long tenantId, long projectId, long wbsItemId);

    Task<IReadOnlyList<CostCodeDto>> CostCodesAsync(long tenantId);
    Task<bool> CostCodeExistsAsync(long tenantId, long id);
    Task<bool> CostCodeTakenAsync(long tenantId, string code);
    Task<long> InsertCostCodeAsync(long tenantId, CostCodeInput input, long userId);
    Task<CostCodeDto?> CostCodeAsync(long tenantId, long id);
    Task<bool> UpdateCostCodeAsync(long tenantId, long id, CostCodeInput input, byte[] rowVersion, long userId);
    /// <summary>Ids of the code and every descendant (any depth), deleted rows excluded.</summary>
    Task<IReadOnlyList<long>> CostCodeSubtreeAsync(long tenantId, long id);
    Task SetCostCodesActiveAsync(long tenantId, IReadOnlyCollection<long> ids, bool active, long userId);
    Task<IReadOnlyList<ReferenceCount>> CostCodeReferencesAsync(long id);
    Task SoftDeleteCostCodeAsync(long tenantId, long id, long userId);

    Task<long> InsertEstimateAsync(long tenantId, long companyId, string estimateNo, BoqHead boq, EstimateInput input, decimal total, long userId);
    Task<EstimateRow?> GetEstimateAsync(long tenantId, long companyId, long id);
    Task<EstimateDto?> GetEstimateDtoAsync(long tenantId, long id);
    Task SetEstimateStatusAsync(long id, string status, long userId);
}

/// <summary>
/// BOQ (bill of quantities, versioned: TENDER → CONTRACT → BASELINE) and estimates built on it.
/// Project BOQs follow the project data scope; tender BOQs require tender access as well.
/// </summary>
public sealed class EstimateService(IEstimateRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit,
    INumberingService numbering, IClock clock)
{
    /// <summary>CONSTRUCTION (V066): the construction BOQ of a project (lines by WBS), separate from the commercial (contract) BOQ.</summary>
    public static readonly string[] BoqTypes = ["TENDER", "CONTRACT", "BASELINE", "VARIATION", "CONSTRUCTION"];
    private static readonly string[] ItemTypes = ["SECTION", "WORK", "MATERIAL", "LABOR", "EQUIPMENT", "PROVISIONAL"];
    private static readonly string[] CostElements = ["MATERIAL", "LABOR", "EQUIPMENT", "SUBCONTRACT", "OVERHEAD", "OTHER"];

    public async Task<PagedResult<BoqListItem>> ListAsync(BoqQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.BoqView);
        if (q.BoqType is not null && !BoqTypes.Contains(q.BoqType)) throw ValidationException.For("boqType", "Loại BOQ không hợp lệ.");
        if (q.Owner is not (null or "PROJECT" or "TENDER")) throw ValidationException.For("owner", "Chủ sở hữu BOQ không hợp lệ.");
        if (q.Status is not null && q.Status is not (BoqStatus.Draft or BoqStatus.Approved or BoqStatus.Locked or BoqStatus.Superseded))
            throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        var scope = await authz.GetProjectScopeAsync(Permissions.Estimate.BoqView);
        var includeTender = await authz.HasPermissionAsync(Permissions.Tender.View);
        return await repo.ListAsync(me.TenantId, me.CompanyId, q, scope, includeTender, me.UserId);
    }

    public async Task<BoqDetail> GetAsync(long id)
    {
        var head = await AccessAsync(id, Permissions.Estimate.BoqView);
        return (await repo.GetAsync(me.TenantId, me.CompanyId, head.Id))!;
    }

    public async Task<BoqDetail> CreateAsync(BoqInput input)
    {
        if (!BoqTypes.Contains(input.BoqType)) throw ValidationException.For("boqType", "Loại BOQ không hợp lệ.");
        if (input.ProjectId is null == input.TenderPackageId is null) throw ValidationException.For("projectId", "BOQ thuộc đúng một dự án hoặc một gói thầu.");
        await EnsureOwnerAccessAsync(input.ProjectId, input.TenderPackageId, Permissions.Estimate.BoqManage);
        if (input.BoqType == "TENDER" && input.TenderPackageId is null) throw ValidationException.For("boqType", "BOQ dự thầu phải gắn với gói thầu.");
        if (input.BoqType == "CONSTRUCTION" && input.ProjectId is null) throw ValidationException.For("boqType", "BOQ thi công phải thuộc một dự án.");
        var name = AdminService.Required(input.BoqName, "boqName");
        var currencyId = await repo.FindCurrencyIdAsync((input.CurrencyCode ?? "").ToUpperInvariant()) ?? throw ValidationException.For("currencyCode", "Tiền tệ không hợp lệ.");
        var id = await db.InTransactionAsync(async () =>
        {
            var no = await numbering.NextAsync("BOQ", "BOQ");
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, no, 1, null, input with { BoqName = name }, currencyId, me.UserId);
            await audit.WriteAsync("CREATE", "est.Boq", newId, null, input);
            return newId;
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<BoqDetail> AddItemAsync(long boqId, BoqItemInput input)
    {
        var head = await EditableAsync(boqId);
        var clean = await ValidateItemAsync(head, input, null);
        await db.InTransactionAsync(async () =>
        {
            var id = await repo.InsertItemAsync(me.TenantId, boqId, clean, me.UserId);
            await repo.RecalculateAsync(boqId);
            await audit.WriteAsync("ADD_ITEM", "est.Boq", boqId, null, new { itemId = id, clean });
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, boqId))!;
    }

    /// <summary>BOQ head after the view permission + project/tender scope check (another company's or out-of-scope BOQ → 404).</summary>
    public Task<BoqHead> ViewableAsync(long boqId) => AccessAsync(boqId, Permissions.Estimate.BoqView);

    /// <summary>BOQ head after the manage check; the BOQ must be a draft that is not locked.</summary>
    public Task<BoqHead> EditableHeadAsync(long boqId) => EditableAsync(boqId);

    /// <summary>
    /// Imports rows that a person has reviewed (file import). Every row passes the same validation as a hand-entered item; SECTION rows become parents
    /// of the rows that follow them. A row number that already exists in the BOQ gets a suffix. One transaction, one recalculation, one audit entry.
    /// </summary>
    public async Task<(int Imported, int Sections)> ImportItemsAsync(long boqId, IReadOnlyList<BoqItemInput> rows, object source)
    {
        var head = await EditableAsync(boqId);
        if (rows.Count == 0) throw ValidationException.For("rows", "Không có dòng hợp lệ để nhập.");
        if (rows.Count > 5000) throw ValidationException.For("rows", "Tối đa 5.000 dòng mỗi lần nhập.");
        var sections = 0;
        await db.InTransactionAsync(async () =>
        {
            long? parent = null;
            var order = 0;
            foreach (var r in rows)
            {
                var itemNo = (r.ItemNo ?? "").Trim();
                if (itemNo.Length > 0 && await repo.ItemNoExistsAsync(boqId, itemNo, null))
                {
                    var n = 2;
                    while (await repo.ItemNoExistsAsync(boqId, $"{itemNo}-{n}", null)) n++;
                    itemNo = $"{itemNo}-{n}";
                }
                var clean = await ValidateItemAsync(head, r with { ItemNo = itemNo, ParentItemId = r.ItemType == "SECTION" ? null : parent, SortOrder = ++order }, null);
                var id = await repo.InsertItemAsync(me.TenantId, boqId, clean, me.UserId);
                if (clean.ItemType == "SECTION") { parent = id; sections++; }
            }
            await repo.RecalculateAsync(boqId);
            await audit.WriteAsync("IMPORT_ITEMS", "est.Boq", boqId, null, new { rows = rows.Count, sections, source });
        });
        return (rows.Count - sections, sections);
    }

    public async Task<BoqDetail> UpdateItemAsync(long boqId, long itemId, BoqItemInput input)
    {
        var head = await EditableAsync(boqId);
        var item = await repo.GetItemAsync(boqId, itemId) ?? throw new NotFoundException("Dòng BOQ", itemId);
        var clean = await ValidateItemAsync(head, input, itemId);
        if (item.ItemType == "SECTION" && clean.ItemType != "SECTION" && await repo.ItemHasChildrenOrUsageAsync(itemId))
            throw new BusinessRuleException("SECTION_HAS_CHILDREN", "Hạng mục đang chứa dòng con – không đổi loại được.");
        await db.InTransactionAsync(async () =>
        {
            await repo.UpdateItemAsync(itemId, clean, me.UserId);
            await repo.RecalculateAsync(boqId);
            await audit.WriteAsync("UPDATE_ITEM", "est.Boq", boqId, item, clean);
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, boqId))!;
    }

    public async Task<BoqDetail> RemoveItemAsync(long boqId, long itemId)
    {
        _ = await EditableAsync(boqId);
        var item = await repo.GetItemAsync(boqId, itemId) ?? throw new NotFoundException("Dòng BOQ", itemId);
        if (await repo.ItemHasChildrenOrUsageAsync(itemId))
            throw new BusinessRuleException("ITEM_IN_USE", "Dòng có dòng con hoặc đã được dùng ở dự toán/gói thầu phụ/mua hàng – không xóa được.");
        await db.InTransactionAsync(async () =>
        {
            await repo.DeleteItemAsync(itemId);
            await repo.RecalculateAsync(boqId);
            await audit.WriteAsync("REMOVE_ITEM", "est.Boq", boqId, item, null);
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, boqId))!;
    }

    /// <summary>Approval needs est.estimate.approve and a different person from the BOQ author.</summary>
    public async Task<BoqDetail> ApproveAsync(long boqId)
    {
        var head = await AccessAsync(boqId, Permissions.Estimate.Approve);
        if (head.Status != BoqStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ duyệt BOQ ở trạng thái Nháp.");
        if (head.CreatedBy == me.UserId) throw new ForbiddenException("Người lập BOQ không được tự phê duyệt.");
        var detail = (await repo.GetAsync(me.TenantId, me.CompanyId, boqId))!;
        if (detail.Items.All(i => i.ItemType == "SECTION")) throw new BusinessRuleException("BOQ_EMPTY", "BOQ chưa có dòng khối lượng.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetStatusAsync(boqId, BoqStatus.Approved, null, me.UserId);
            await audit.WriteAsync("APPROVE", "est.Boq", boqId, new { head.Status }, new { Status = BoqStatus.Approved, head.TotalAmount });
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, boqId))!;
    }

    public async Task<BoqDetail> LockAsync(long boqId)
    {
        var head = await AccessAsync(boqId, Permissions.Estimate.BoqManage);
        if (head.Status != BoqStatus.Approved) throw new BusinessRuleException("INVALID_STATUS", "Chỉ khóa BOQ đã duyệt.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetStatusAsync(boqId, BoqStatus.Locked, true, me.UserId);
            await audit.WriteAsync("LOCK", "est.Boq", boqId, new { head.Status }, new { Status = BoqStatus.Locked });
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, boqId))!;
    }

    /// <summary>A new version copies every line (keeping the tree) and supersedes the previous one, which stays readable.</summary>
    public async Task<BoqDetail> NewVersionAsync(long boqId, string? boqType)
    {
        var head = await AccessAsync(boqId, Permissions.Estimate.BoqManage);
        if (head.Status is not (BoqStatus.Approved or BoqStatus.Locked)) throw new BusinessRuleException("INVALID_STATUS", "Chỉ tạo phiên bản mới từ BOQ đã duyệt/khóa.");
        var type = boqType ?? head.BoqType;
        if (!BoqTypes.Contains(type)) throw ValidationException.For("boqType", "Loại BOQ không hợp lệ.");
        if ((type == "CONSTRUCTION") != (head.BoqType == "CONSTRUCTION"))
            throw ValidationException.For("boqType", "BOQ thi công và BOQ thương mại là hai cấu trúc riêng – không đổi loại giữa hai cấu trúc.");
        var detail = (await repo.GetAsync(me.TenantId, me.CompanyId, boqId))!;
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, head.BoqNo, head.VersionNo + 1, head.Id,
                new BoqInput(detail.BoqName, type, head.ProjectId, head.TenderPackageId, detail.CurrencyCode), head.CurrencyId, me.UserId);
            var copied = await repo.CopyItemsAsync(me.TenantId, head.Id, newId, me.UserId);
            await repo.RecalculateAsync(newId);
            await repo.SetStatusAsync(head.Id, BoqStatus.Superseded, null, me.UserId);
            await audit.WriteAsync("NEW_VERSION", "est.Boq", newId, new { from = head.Id, head.VersionNo }, new { version = head.VersionNo + 1, copied, type });
            return newId;
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    // ------------------------------------------------------------ cost codes (CBS)
    private static readonly string[] CostBehaviors = ["DIRECT", "INDIRECT"];
    private static readonly string[] Variabilities = ["FIXED", "VARIABLE"];
    private static readonly string[] AllocationRules = ["NONE", "VALUE", "RATIO", "QUANTITY", "TIME", "FACTOR"];

    /// <summary>Default CBS (the 11 groups of the project cost specification). Loaded only on request; existing codes are never changed.</summary>
    internal static readonly (string Code, string Name, string Element, string Behavior, string Variability, string Rule, bool TimeRelated)[] DefaultCbs =
    [
        ("VT", "Vật tư", "MATERIAL", "DIRECT", "VARIABLE", "QUANTITY", false),
        ("NC", "Nhân công", "LABOR", "DIRECT", "VARIABLE", "TIME", false),
        ("MTB", "Máy thi công và thiết bị", "EQUIPMENT", "DIRECT", "VARIABLE", "TIME", false),
        ("TP", "Thầu phụ", "SUBCONTRACT", "DIRECT", "VARIABLE", "VALUE", false),
        ("VC", "Vận chuyển", "OTHER", "DIRECT", "VARIABLE", "QUANTITY", false),
        ("QLCT", "Quản lý công trường", "OVERHEAD", "INDIRECT", "FIXED", "TIME", true),
        ("ATLD", "An toàn lao động", "OVERHEAD", "INDIRECT", "FIXED", "TIME", true),
        ("DN", "Điện nước", "OVERHEAD", "INDIRECT", "VARIABLE", "TIME", true),
        ("TVTK", "Tư vấn và thiết kế", "OTHER", "INDIRECT", "FIXED", "VALUE", false),
        ("QLDN", "Chi phí quản lý doanh nghiệp phân bổ", "OVERHEAD", "INDIRECT", "FIXED", "RATIO", false),
        ("KHAC", "Chi phí khác", "OTHER", "INDIRECT", "VARIABLE", "VALUE", false),
    ];

    /// <summary>Vietnamese names of the tables that can refer to a cost code or a WBS item (delete refusal messages).</summary>
    internal static readonly Dictionary<string, string> ReferenceLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["est.BoqItem"] = "dòng BOQ", ["est.EstimateLine"] = "dòng dự toán", ["fin.BudgetLine"] = "dòng ngân sách", ["fin.CostForecast"] = "dự báo chi phí",
        ["fin.ExpenseRequest"] = "phiếu chi phí", ["fin.ProjectLedger"] = "sổ chi phí dự án", ["inv.StockDocumentLine"] = "dòng phiếu kho",
        ["inv.StockDocument"] = "phiếu kho", ["pay.CashVoucherAllocation"] = "phân bổ phiếu chi", ["pur.PurchaseOrderLine"] = "dòng đơn hàng",
        ["pur.PurchaseRequestLine"] = "dòng đề nghị mua", ["acp.Acceptance"] = "biên bản nghiệm thu", ["esg.ActivityRecord"] = "số liệu phát thải",
        ["ops.FieldIssue"] = "sự cố hiện trường", ["ops.ProgressEntry"] = "cập nhật tiến độ", ["ops.QualityInspection"] = "phiếu kiểm tra chất lượng",
        ["ops.SitePhoto"] = "ảnh hiện trường", ["prj.Milestone"] = "mốc tiến độ", ["prj.ProjectTask"] = "công việc", ["prj.WbsDependency"] = "liên kết tiến độ",
    };

    internal static string DescribeReferences(IEnumerable<ReferenceCount> refs) =>
        string.Join(", ", refs.Select(r => $"{r.Count:N0} {(ReferenceLabels.TryGetValue(r.TableName, out var l) ? l : r.TableName)}"));

    public async Task<IReadOnlyList<CostCodeDto>> CostCodesAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.BoqView);
        return await repo.CostCodesAsync(me.TenantId);
    }

    private async Task<CostCodeInput> CleanCostCodeAsync(CostCodeInput input, long? selfId)
    {
        var clean = input with
        {
            CostCode = AdminService.NormalizeCode(input.CostCode, "costCode"), CostName = AdminService.Required(input.CostName, "costName"),
            Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim(),
            CostBehavior = input.CostBehavior ?? "DIRECT", Variability = input.Variability ?? "VARIABLE", AllocationRule = input.AllocationRule ?? "NONE",
        };
        if (clean.CostName.Length > 255) throw ValidationException.For("costName", "Tên mã chi phí tối đa 255 ký tự.");
        if (clean.Description is { Length: > 1000 }) throw ValidationException.For("description", "Mô tả tối đa 1000 ký tự.");
        if (!CostElements.Contains(clean.CostElement)) throw ValidationException.For("costElement", "Yếu tố chi phí không hợp lệ.");
        if (!CostBehaviors.Contains(clean.CostBehavior)) throw ValidationException.For("costBehavior", "Chỉ chọn trực tiếp hoặc gián tiếp.");
        if (!Variabilities.Contains(clean.Variability)) throw ValidationException.For("variability", "Chỉ chọn cố định hoặc biến đổi.");
        if (!AllocationRules.Contains(clean.AllocationRule)) throw ValidationException.For("allocationRule", "Quy tắc phân bổ không hợp lệ.");
        if (clean.SortOrder is < 0 or > 1_000_000) throw ValidationException.For("sortOrder", "Thứ tự không hợp lệ.");
        if (clean.DefaultUomId is { } u && !await repo.UomUsableAsync(me.TenantId, u)) throw ValidationException.For("defaultUomId", "Đơn vị tính không hợp lệ.");
        if (clean.ParentId is { } p)
        {
            if (!await repo.CostCodeExistsAsync(me.TenantId, p)) throw ValidationException.For("parentId", "Mã cha không hợp lệ hoặc đã ngừng dùng.");
            if (selfId is { } self && (await repo.CostCodeSubtreeAsync(me.TenantId, self)).Contains(p))
                throw ValidationException.For("parentId", "Không chọn chính mã này hoặc mã con của nó làm mã cha.");
        }
        return clean;
    }

    public async Task<CostCodeDto> CreateCostCodeAsync(CostCodeInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.BoqManage);
        var clean = await CleanCostCodeAsync(input, null);
        if (await repo.CostCodeTakenAsync(me.TenantId, clean.CostCode)) throw ValidationException.For("costCode", "Mã chi phí đã tồn tại.");
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertCostCodeAsync(me.TenantId, clean, me.UserId);
            await audit.WriteAsync("CREATE", "est.CostCode", newId, null, clean);
            return newId;
        });
        return (await repo.CostCodeAsync(me.TenantId, id))!;
    }

    /// <summary>Edits a CBS node. The code itself can change only while nothing refers to it (documents keep the id, reports show the code).</summary>
    public async Task<CostCodeDto> UpdateCostCodeAsync(long id, CostCodeInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.BoqManage);
        var before = await repo.CostCodeAsync(me.TenantId, id) ?? throw new NotFoundException("Mã chi phí", id);
        var rv = PartnerService.ParseRowVersion(input.RowVersion);
        var clean = await CleanCostCodeAsync(input, id);
        if (!string.Equals(clean.CostCode, before.CostCode, StringComparison.Ordinal))
        {
            if (await repo.CostCodeTakenAsync(me.TenantId, clean.CostCode)) throw ValidationException.For("costCode", "Mã chi phí đã tồn tại.");
            var refs = await repo.CostCodeReferencesAsync(id);
            if (refs.Count > 0)
                throw new BusinessRuleException("COST_CODE_IN_USE", $"Không đổi được mã {before.CostCode} vì đã dùng trong {DescribeReferences(refs)}. Chỉ sửa được tên và thuộc tính.");
        }
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateCostCodeAsync(me.TenantId, id, clean, rv, me.UserId)) throw new ConflictException("Mã chi phí đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE", "est.CostCode", id, before, clean);
        });
        return (await repo.CostCodeAsync(me.TenantId, id))!;
    }

    /// <summary>Stops (or resumes) a code. Stopping cascades to every descendant; resuming needs an active parent. Stopped codes stay on old documents but
    /// cannot be picked on new ones.</summary>
    public async Task<IReadOnlyList<CostCodeDto>> SetCostCodeActiveAsync(long id, bool active)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.BoqManage);
        var code = await repo.CostCodeAsync(me.TenantId, id) ?? throw new NotFoundException("Mã chi phí", id);
        if (active && code.ParentId is { } p && !await repo.CostCodeExistsAsync(me.TenantId, p))
            throw new BusinessRuleException("PARENT_INACTIVE", "Mã cha đang ngừng dùng – bật lại mã cha trước.");
        IReadOnlyList<long> ids = active ? [id] : await repo.CostCodeSubtreeAsync(me.TenantId, id);
        await db.InTransactionAsync(async () =>
        {
            await repo.SetCostCodesActiveAsync(me.TenantId, ids, active, me.UserId);
            await audit.WriteAsync(active ? "ACTIVATE" : "DEACTIVATE", "est.CostCode", id, new { code.IsActive }, new { isActive = active, ids });
        });
        return await repo.CostCodesAsync(me.TenantId);
    }

    /// <summary>Deletes a code that has no child and that no document, budget, forecast or ledger row refers to; otherwise explains where it is used.</summary>
    public async Task DeleteCostCodeAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.BoqManage);
        var code = await repo.CostCodeAsync(me.TenantId, id) ?? throw new NotFoundException("Mã chi phí", id);
        if ((await repo.CostCodeSubtreeAsync(me.TenantId, id)).Count > 1)
            throw new BusinessRuleException("COST_CODE_HAS_CHILDREN", $"Mã {code.CostCode} còn mã con – xóa hoặc chuyển mã con trước.");
        var refs = await repo.CostCodeReferencesAsync(id);
        if (refs.Count > 0)
            throw new BusinessRuleException("COST_CODE_IN_USE", $"Không xóa được mã {code.CostCode} vì đã dùng trong {DescribeReferences(refs)}. Có thể chuyển sang ngừng dùng.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SoftDeleteCostCodeAsync(me.TenantId, id, me.UserId);
            await audit.WriteAsync("DELETE", "est.CostCode", id, code, null);
        });
    }

    /// <summary>Adds the default CBS groups that the tenant does not have yet (matched on code, deleted codes ignored). Never changes an existing code.</summary>
    public async Task<CostCodeDefaultsResult> LoadDefaultCostCodesAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.BoqManage);
        var (added, skipped) = await db.InTransactionAsync(async () =>
        {
            int a = 0, k = 0, order = 0;
            foreach (var d in DefaultCbs)
            {
                order += 10;
                if (await repo.CostCodeTakenAsync(me.TenantId, d.Code)) { k++; continue; }
                var input = new CostCodeInput(d.Code, d.Name, null, d.Element, null, d.Behavior, d.Variability, null, d.Rule, d.TimeRelated, order);
                await repo.InsertCostCodeAsync(me.TenantId, input, me.UserId);
                a++;
            }
            await audit.WriteAsync("LOAD_DEFAULTS", "est.CostCode", 0, null, new { added = a, skipped = k });
            return (a, k);
        });
        return new CostCodeDefaultsResult(added, skipped, await repo.CostCodesAsync(me.TenantId));
    }

    // ------------------------------------------------------------ estimates
    /// <summary>
    /// Total = (Direct + Overhead + Profit) × (1 + VAT), where Overhead = Direct × OH% and Profit = (Direct + Overhead) × Profit%.
    /// </summary>
    public static decimal EstimateTotal(decimal direct, decimal overheadPct, decimal profitPct, decimal vatPct)
    {
        var overhead = direct * overheadPct / 100m;
        var profit = (direct + overhead) * profitPct / 100m;
        var preTax = direct + overhead + profit;
        return Math.Round(preTax * (1 + vatPct / 100m), 4);
    }

    public async Task<EstimateDto> CreateEstimateAsync(EstimateInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.Manage);
        var head = await AccessAsync(input.BoqId, Permissions.Estimate.BoqView);
        if (head.Status == BoqStatus.Superseded) throw new BusinessRuleException("BOQ_SUPERSEDED", "BOQ đã có phiên bản mới hơn.");
        if (input.EstimateType is not ("TENDER" or "BUDGET" or "REVISED")) throw ValidationException.For("estimateType", "Loại dự toán không hợp lệ.");
        foreach (var (f, v) in new[] { ("overheadPct", input.OverheadPct), ("profitPct", input.ProfitPct), ("vatPct", input.VatPct) })
            if (v is < 0 or > 100) throw ValidationException.For(f, "Tỷ lệ từ 0 đến 100%.");
        var total = EstimateTotal(head.TotalAmount, input.OverheadPct, input.ProfitPct, input.VatPct);
        var id = await db.InTransactionAsync(async () =>
        {
            var no = await numbering.NextAsync("ESTIMATE", "DUTOAN");
            var newId = await repo.InsertEstimateAsync(me.TenantId, me.CompanyId, no, head, input, total, me.UserId);
            await audit.WriteAsync("CREATE", "est.Estimate", newId, null, new { input, head.TotalAmount, total });
            return newId;
        });
        return (await repo.GetEstimateDtoAsync(me.TenantId, id))!;
    }

    public async Task<EstimateDto> DecideEstimateAsync(long id, bool approve)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.Approve);
        var e = await repo.GetEstimateAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Dự toán", id);
        _ = await AccessAsync(e.BoqId, Permissions.Estimate.BoqView);
        if (e.Status != "DRAFT") throw new BusinessRuleException("INVALID_STATUS", "Dự toán đã được xử lý.");
        if (e.CreatedBy == me.UserId) throw new ForbiddenException("Người lập dự toán không được tự phê duyệt.");
        var status = approve ? "APPROVED" : "REJECTED";
        await db.InTransactionAsync(async () =>
        {
            await repo.SetEstimateStatusAsync(id, status, me.UserId);
            await audit.WriteAsync(approve ? "APPROVE" : "REJECT", "est.Estimate", id, new { e.Status }, new { Status = status, at = clock.UtcNow });
        });
        return (await repo.GetEstimateDtoAsync(me.TenantId, id))!;
    }

    // ------------------------------------------------------------ helpers
    private async Task EnsureOwnerAccessAsync(long? projectId, long? tenderId, string permission)
    {
        if (projectId is { } p) await authz.EnsureProjectAccessAsync(p, permission);
        else
        {
            await authz.EnsurePermissionAsync(permission);
            await authz.EnsurePermissionAsync(Permissions.Tender.View);
            if (tenderId is not { } t || !await repo.TenderInCompanyAsync(me.TenantId, me.CompanyId, t)) throw new NotFoundException("Gói thầu", tenderId ?? 0);
        }
    }

    private async Task<BoqHead> AccessAsync(long boqId, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var head = await repo.GetHeadAsync(me.TenantId, me.CompanyId, boqId) ?? throw new NotFoundException("BOQ", boqId);
        try { await EnsureOwnerAccessAsync(head.ProjectId, head.TenderPackageId, permission); }
        catch (NotFoundException) { throw new NotFoundException("BOQ", boqId); }
        return head;
    }

    private async Task<BoqHead> EditableAsync(long boqId)
    {
        var head = await AccessAsync(boqId, Permissions.Estimate.BoqManage);
        if (head.Status != BoqStatus.Draft || head.IsLocked) throw new BusinessRuleException("BOQ_LOCKED", "BOQ đã duyệt/khóa – hãy tạo phiên bản mới để điều chỉnh.");
        return head;
    }

    private async Task<BoqItemInput> ValidateItemAsync(BoqHead head, BoqItemInput i, long? itemId)
    {
        if (!ItemTypes.Contains(i.ItemType)) throw ValidationException.For("itemType", "Loại dòng không hợp lệ.");
        var itemNo = AdminService.Required(i.ItemNo, "itemNo", 50);
        var clean = i with
        {
            ItemNo = itemNo, Description = AdminService.Required(i.Description, "description", 1000),
            Specification = AdminService.Optional(i.Specification, "specification", 2000),
        };
        if (await repo.ItemNoExistsAsync(head.Id, itemNo, itemId)) throw ValidationException.For("itemNo", "Số hiệu dòng đã tồn tại trong BOQ.");
        if (clean.ParentItemId is { } parentId)
        {
            if (parentId == itemId) throw ValidationException.For("parentItemId", "Dòng không thể là cha của chính nó.");
            var parent = await repo.GetItemAsync(head.Id, parentId) ?? throw ValidationException.For("parentItemId", "Hạng mục cha không thuộc BOQ.");
            if (parent.ItemType != "SECTION") throw ValidationException.For("parentItemId", "Dòng cha phải là hạng mục (SECTION).");
        }
        if (clean.WbsItemId is { } wbsId)
        {
            if (head.ProjectId is not { } projectId) throw ValidationException.For("wbsItemId", "Chỉ BOQ của dự án mới gắn được hạng mục WBS.");
            var st = await repo.WbsStatusAsync(me.TenantId, projectId, wbsId) ?? throw ValidationException.For("wbsItemId", "Hạng mục WBS không thuộc dự án.");
            if (st != "ACTIVE") throw ValidationException.For("wbsItemId", "Hạng mục WBS đã ngừng sử dụng.");
        }
        if (clean.ItemType == "SECTION")
            return clean with { UomId = null, Quantity = 0, UnitPrice = 0, MaterialId = null };
        if (clean.Quantity < 0) throw ValidationException.For("quantity", "Khối lượng không được âm.");
        if (clean.UnitPrice < 0) throw ValidationException.For("unitPrice", "Đơn giá không được âm.");
        if (clean.MaterialId is { } mid)
        {
            var m = await repo.MaterialAsync(me.TenantId, mid) ?? throw ValidationException.For("materialId", "Vật tư không tồn tại.");
            if (m.Status != MaterialStatus.Active) throw ValidationException.For("materialId", "Vật tư chưa được kích hoạt.");
            clean = clean with { UomId = clean.UomId ?? m.BaseUomId };
        }
        if (clean.UomId is not { } u || !await repo.UomUsableAsync(me.TenantId, u)) throw ValidationException.For("uomId", "Đơn vị tính không hợp lệ.");
        if (clean.CostCodeId is { } cc && !await repo.CostCodeExistsAsync(me.TenantId, cc)) throw ValidationException.For("costCodeId", "Mã chi phí không hợp lệ.");
        return clean;
    }
}
