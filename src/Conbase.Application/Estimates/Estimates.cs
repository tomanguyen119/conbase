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
    long? WbsItemId = null, string? WbsCode = null, string? WbsName = null, string? WorkCode = null, string QuantitySource = "MANUAL", string? Note = null,
    int TakeoffLines = 0);

/// <summary>
/// An estimate (lần tính) on a BOQ. <c>IsStale</c> (risk R1, V075): the BOQ content changed after the estimate was calculated – it cannot be approved and
/// must be made again. Estimates made before V075 have no revision: they are stale when their direct cost differs from the BOQ total.
/// </summary>
public sealed record EstimateDto(long Id, string EstimateNo, string EstimateType, long? ProjectId, long? TenderPackageId, long BoqId, string BoqNo, int VersionNo,
    decimal DirectCost, decimal OverheadPct, decimal ProfitPct, decimal VatPct, decimal OverheadAmount, decimal ProfitAmount, decimal VatAmount,
    decimal TotalAmount, DateTime? ApprovedAt, string Status, long? CreatedBy, string? CreatedByName, DateTime CreatedAt, string? BoqStatus = null,
    int? BoqContentRevision = null, bool IsStale = false, long? CalcTemplateId = null, string? CalcTemplateName = null, bool CalcTemplateIsCompat = true,
    long? WorkflowInstanceId = null);

public sealed record BoqDetail(long Id, string BoqNo, string BoqName, string BoqType, long? ProjectId, string? ProjectCode, string? ProjectName,
    long? TenderPackageId, string? PackageCode, string? PackageName, long? SourceBoqId, int VersionNo, string CurrencyCode, decimal TotalAmount, bool IsLocked,
    string Status, string RowVersion, long? CreatedBy, DateTime CreatedAt, IReadOnlyList<BoqItemDto> Items, IReadOnlyList<EstimateDto> Estimates,
    long? EstimateFileId = null, string? FileNo = null, string? FileName = null, string? FileType = null, string? VariantCode = null, string? VariantName = null,
    string? RevisionNote = null, int QuantityDecimals = 3, int ContentRevision = 0);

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
/// <summary>
/// An estimate to calculate. <c>CalcTemplateId</c> null: the compatible template (former fixed formula) with the overhead / profit / VAT % given here.
/// With a template (V077), <c>Rates</c> (line code → %) fills or overrides its rates for this calculation and the three % are not used.
/// <c>Values</c> (D4-01): the values of the inputs the template declares (variable code → value: equipment, project management, consulting, other
/// costs, price index…), entered by the company for this estimate.
/// </summary>
public sealed record EstimateInput(long BoqId, string EstimateType, decimal OverheadPct, decimal ProfitPct, decimal VatPct, long? CalcTemplateId = null,
    IReadOnlyDictionary<string, decimal>? Rates = null, IReadOnlyDictionary<string, decimal>? Values = null);

public sealed record BoqHead(long Id, string BoqNo, string BoqType, long? ProjectId, long? TenderPackageId, int VersionNo, long CurrencyId, bool IsLocked,
    string Status, long? CreatedBy, decimal TotalAmount, int ContentRevision, long? EstimateFileId, string? VariantCode, string? VariantName, int QuantityDecimals);
/// <summary>A BOQ line as the item checks need it. <c>PriceSource</c> ANALYSIS (V077): the unit price comes from the unit price analysis.</summary>
public sealed record BoqItemRow(long Id, long BoqId, long? ParentItemId, string ItemType, string QuantitySource, decimal Quantity, string PriceSource,
    decimal UnitPrice);
/// <summary>Dossier / variant of a BOQ version (V075). Null for a BOQ outside any estimate dossier.</summary>
public sealed record BoqLink(long EstimateFileId, string VariantCode, string? VariantName, string? RevisionNote, int QuantityDecimals);

/// <summary>Everything item validation needs, loaded once per request (risk R5: no query per row).</summary>
public sealed class BoqItemLookups
{
    /// <summary>Item number → id of the lines of the BOQ (kept current while a batch is applied).</summary>
    public Dictionary<string, long> ItemNos { get; init; } = new(StringComparer.Ordinal);
    /// <summary>Id → item type of the lines of the BOQ.</summary>
    public Dictionary<long, string> ItemTypes { get; init; } = [];
    public HashSet<long> Uoms { get; init; } = [];
    public Dictionary<long, MaterialUom> Materials { get; init; } = [];
    public HashSet<long> ActiveCostCodes { get; init; } = [];
    /// <summary>WBS item id → status, for the WBS items of the project that were asked for.</summary>
    public Dictionary<long, string> Wbs { get; init; } = [];
    /// <summary>Id → parent id of the lines of the BOQ (loop check when a section moves).</summary>
    public Dictionary<long, long?> Parents { get; init; } = [];
}
public sealed record MaterialUom(long BaseUomId, string Status);
public sealed record EstimateRow(long Id, long BoqId, string Status, long? CreatedBy, string EstimateNo, decimal TotalAmount, long? ProjectId,
    long? WorkflowInstanceId);

public interface IEstimateRepository
{
    Task<PagedResult<BoqListItem>> ListAsync(long tenantId, long companyId, BoqQuery q, ProjectScope scope, bool includeTender, long userId);
    Task<BoqHead?> GetHeadAsync(long tenantId, long companyId, long id);
    Task<BoqDetail?> GetAsync(long tenantId, long companyId, long id);
    Task<bool> TenderInCompanyAsync(long tenantId, long companyId, long tenderId);
    Task<long?> FindCurrencyIdAsync(string code);
    Task<long> InsertAsync(long tenantId, long companyId, string boqNo, int version, long? sourceBoqId, BoqInput input, long currencyId, long userId,
        BoqLink? link = null);
    Task SetStatusAsync(long id, string status, bool? locked, long userId);
    /// <summary>Copies every line (tree, work code, quantity source, note) and its quantity takeoff. <paramref name="keepSource"/> false (variant copy):
    /// the copies do not keep a link to the source lines, so the source draft stays freely editable.</summary>
    Task<long> CopyItemsAsync(long tenantId, long fromBoqId, long toBoqId, long userId, bool keepSource = true);
    /// <summary>Recomputes the BOQ total and bumps its content revision (an estimate made on an older revision is stale – risk R1).</summary>
    Task RecalculateAsync(long boqId);
    /// <summary>Lookups for validating lines of <paramref name="boqId"/>: its item numbers, units, active cost codes, the given materials and WBS items.</summary>
    Task<BoqItemLookups> LookupsAsync(long tenantId, long boqId, long? projectId, IEnumerable<long> materialIds, IEnumerable<long> wbsIds);

    Task<BoqItemRow?> GetItemAsync(long boqId, long itemId);
    Task<bool> ItemNoExistsAsync(long boqId, string itemNo, long? excludeId);
    Task<long> InsertItemAsync(long tenantId, long boqId, BoqItemInput input, long userId);
    Task UpdateItemAsync(long itemId, BoqItemInput input, long userId);
    /// <summary>D4-02: many lines in few statements, ids in the order of <see cref="BoqItemWrite.K"/>; returns item number → id.</summary>
    Task<IReadOnlyDictionary<string, long>> InsertItemsAsync(long tenantId, long boqId, IReadOnlyList<BoqItemWrite> rows, long userId);
    /// <summary>Sets the parent of many lines of the BOQ at once.</summary>
    Task SetParentsAsync(long boqId, IReadOnlyList<(long ItemId, long ParentItemId)> links);
    Task<bool> ItemHasChildrenOrUsageAsync(long itemId);
    Task DeleteItemAsync(long itemId);
    Task<MaterialUom?> MaterialAsync(long tenantId, long materialId);
    Task<bool> UomUsableAsync(long tenantId, long uomId);
    /// <summary>Status of a WBS item of the project (ACTIVE / INACTIVE), null when it is not in the project.</summary>
    Task<string?> WbsStatusAsync(long tenantId, long projectId, long wbsItemId);

    Task<IReadOnlyList<CostCodeDto>> CostCodesAsync(long tenantId);
    Task<bool> CostCodeExistsAsync(long tenantId, long id);
    Task<bool> CostCodeTakenAsync(long tenantId, string code);
    /// <summary>Serializes "load default CBS" per tenant (transaction-scoped app lock) so concurrent calls stay idempotent.</summary>
    Task LockCostCodeDefaultsAsync(long tenantId);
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
    /// <summary>DRAFT → PENDING_APPROVAL with its workflow request.</summary>
    Task<bool> SubmitEstimateAsync(long id, long instanceId, long userId);
    /// <summary>PENDING_APPROVAL of workflow <paramref name="instanceId"/> → APPROVED (approval time set) / REJECTED / DRAFT.</summary>
    Task<bool> DecideEstimateAsync(long id, long instanceId, string status, long userId);
    /// <summary>M-14: the highest version of the estimate's scope (company, BOQ number, estimate type) that is APPROVED, the estimate itself excluded.</summary>
    Task<int?> NewestApprovedVersionAsync(long tenantId, long estimateId);
    /// <summary>M-14: marks the other APPROVED estimates of the estimate's scope SUPERSEDED (under the scope lock); returns their ids.</summary>
    Task<IReadOnlyList<long>> SupersedePreviousAsync(long tenantId, long estimateId, long userId);
}

/// <summary>
/// BOQ (bill of quantities, versioned: TENDER → CONTRACT → BASELINE) and estimates built on it.
/// Project BOQs follow the project data scope; tender BOQs require tender access as well.
/// </summary>
public sealed class EstimateService(IEstimateRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit,
    INumberingService numbering, ICalcTemplateRepository calc, IEstimateSnapshotRepository snapshots)
{
    /// <summary>CONSTRUCTION (V066): the construction BOQ of a project (lines by WBS), separate from the commercial (contract) BOQ.
    /// DESIGN, INVESTMENT, SETTLEMENT (V075) exist only inside an estimate dossier.</summary>
    public static readonly string[] BoqTypes = ["TENDER", "CONTRACT", "BASELINE", "VARIATION", "CONSTRUCTION", "DESIGN", "INVESTMENT", "SETTLEMENT"];
    private static readonly string[] DossierOnlyTypes = ["DESIGN", "INVESTMENT", "SETTLEMENT"];
    private static readonly string[] ItemTypes = ["SECTION", "WORK", "MATERIAL", "LABOR", "EQUIPMENT", "PROVISIONAL"];
    private static readonly string[] CostElements = ["MATERIAL", "LABOR", "EQUIPMENT", "SUBCONTRACT", "OVERHEAD", "OTHER"];

    public async Task<PagedResult<BoqListItem>> ListAsync(BoqQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.BoqView);
        if (q.BoqType is not null && !BoqTypes.Contains(q.BoqType)) throw ValidationException.For("boqType", "Loại BOQ không hợp lệ.");
        if (q.Owner is not (null or "PROJECT" or "TENDER")) throw ValidationException.For("owner", "Chủ sở hữu BOQ không hợp lệ.");
        if (q.Status is not null && q.Status is not (BoqStatus.Draft or BoqStatus.PendingApproval or BoqStatus.Approved or BoqStatus.Locked or BoqStatus.Superseded))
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
        if (DossierOnlyTypes.Contains(input.BoqType)) throw ValidationException.For("boqType", "Loại này chỉ lập trong hồ sơ dự toán.");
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
        var clean = ValidateItem(head, input, null, await LookupsAsync(head, [input]));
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
        // Lookups are read once (R5): item numbers, units, cost codes, the materials and WBS items the rows refer to. New rows are added to them as they go.
        var lookups = await LookupsAsync(head, rows);
        // D4-02: validated first (no query), then written in one INSERT (file order = id order, as one by one before) and one parent UPDATE –
        // 5 000 rows were 5 000 round trips inside the transaction
        var writes = new List<BoqItemWrite>(rows.Count);
        var parentOf = new List<(int Row, long ParentTemp)>();
        long? parent = null;
        long temp = -1;
        var order = 0;
        var index = 0;
        foreach (var r in rows)
        {
            index++;
            var itemNo = (r.ItemNo ?? "").Trim();
            if (itemNo.Length > 0 && lookups.ItemNos.ContainsKey(itemNo))
            {
                var n = 2;
                while (lookups.ItemNos.ContainsKey($"{itemNo}-{n}")) n++;
                itemNo = $"{itemNo}-{n}";
            }
            BoqItemInput clean;
            // H-07: values from a file are rounded to the allowed precision (the preview has already shown the rounding as a warning)
            var qty = RoundImported(r.Quantity, QuantityDecimals).Value;
            var price = RoundImported(r.UnitPrice, UnitPriceDecimals).Value;
            try { clean = ValidateItem(head, r with { Quantity = qty, UnitPrice = price, ItemNo = itemNo, ParentItemId = r.ItemType == "SECTION" ? null : parent, SortOrder = ++order }, null, lookups); }
            catch (ValidationException ex) { throw RowError(index, ex); }
            var id = temp--;
            lookups.ItemNos[clean.ItemNo] = id;
            lookups.ItemTypes[id] = clean.ItemType;
            lookups.Parents[id] = clean.ParentItemId;
            if (clean.ParentItemId is { } p) parentOf.Add((writes.Count, p));
            writes.Add(BoqItemWrite.From(writes.Count, null, clean with { ParentItemId = null }, null, null));
            if (clean.ItemType == "SECTION") { parent = id; sections++; }
        }
        await db.InTransactionAsync(async () =>
        {
            var ids = await repo.InsertItemsAsync(me.TenantId, boqId, writes, me.UserId);
            long Real(long tempId) => ids[writes[(int)(-tempId - 1)].ItemNo];
            await repo.SetParentsAsync(boqId, parentOf.Select(x => (ids[writes[x.Row].ItemNo], Real(x.ParentTemp))).ToList());
            await repo.RecalculateAsync(boqId);
            await audit.WriteAsync("IMPORT_ITEMS", "est.Boq", boqId, null, new { rows = rows.Count, sections, source });
        });
        return (rows.Count - sections, sections);
    }

    public async Task<BoqDetail> UpdateItemAsync(long boqId, long itemId, BoqItemInput input)
    {
        var head = await EditableAsync(boqId);
        var item = await repo.GetItemAsync(boqId, itemId) ?? throw new NotFoundException("Dòng BOQ", itemId);
        var clean = ValidateItem(head, input, itemId, await LookupsAsync(head, [input]));
        if (item.QuantitySource == "TAKEOFF" && clean.ItemType != "SECTION" && clean.Quantity != item.Quantity)
            throw new BusinessRuleException("QUANTITY_FROM_TAKEOFF", "Khối lượng dòng này lấy từ diễn giải khối lượng – sửa ở bảng diễn giải.");
        if (item.QuantitySource == "TAKEOFF" && clean.ItemType == "SECTION")
            throw new BusinessRuleException("QUANTITY_FROM_TAKEOFF", "Dòng có diễn giải khối lượng – xóa diễn giải trước khi đổi thành hạng mục.");
        if (item.ItemType == "SECTION" && clean.ItemType != "SECTION" && await repo.ItemHasChildrenOrUsageAsync(itemId))
            throw new BusinessRuleException("SECTION_HAS_CHILDREN", "Hạng mục đang chứa dòng con – không đổi loại được.");
        if (item.PriceSource == "ANALYSIS" && (clean.UnitPrice != item.UnitPrice || clean.ItemType == "SECTION"))
            throw new BusinessRuleException("PRICE_FROM_ANALYSIS", "Đơn giá dòng này lấy từ phân tích đơn giá – sửa ở bảng phân tích (hoặc bỏ phân tích).");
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
    /// <remarks>A version of an estimate dossier (V075) stays in its dossier and variant, keeps its type and copies the quantity takeoff too;
    /// <paramref name="revisionNote"/> says why the version was made.</remarks>
    public async Task<BoqDetail> NewVersionAsync(long boqId, string? boqType, string? revisionNote = null)
    {
        var head = await AccessAsync(boqId, Permissions.Estimate.BoqManage);
        if (head.Status is not (BoqStatus.Approved or BoqStatus.Locked)) throw new BusinessRuleException("INVALID_STATUS", "Chỉ tạo phiên bản mới từ BOQ đã duyệt/khóa.");
        var type = boqType ?? head.BoqType;
        if (!BoqTypes.Contains(type)) throw ValidationException.For("boqType", "Loại BOQ không hợp lệ.");
        if ((type == "CONSTRUCTION") != (head.BoqType == "CONSTRUCTION"))
            throw ValidationException.For("boqType", "BOQ thi công và BOQ thương mại là hai cấu trúc riêng – không đổi loại giữa hai cấu trúc.");
        if (head.EstimateFileId is not null && type != head.BoqType)
            throw ValidationException.For("boqType", "Phiên bản trong hồ sơ dự toán giữ nguyên loại của hồ sơ.");
        if (head.EstimateFileId is null && type != head.BoqType && DossierOnlyTypes.Contains(type))
            throw ValidationException.For("boqType", "Loại này chỉ lập trong hồ sơ dự toán.");
        var note = AdminService.Optional(revisionNote, "revisionNote", 1000);
        var detail = (await repo.GetAsync(me.TenantId, me.CompanyId, boqId))!;
        var link = head.EstimateFileId is { } fileId ? new BoqLink(fileId, head.VariantCode!, head.VariantName, note, head.QuantityDecimals) : null;
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, head.BoqNo, head.VersionNo + 1, head.Id,
                new BoqInput(detail.BoqName, type, head.ProjectId, head.TenderPackageId, detail.CurrencyCode), head.CurrencyId, me.UserId, link);
            var copied = await repo.CopyItemsAsync(me.TenantId, head.Id, newId, me.UserId);
            await repo.RecalculateAsync(newId);
            await repo.SetStatusAsync(head.Id, BoqStatus.Superseded, null, me.UserId);
            await audit.WriteAsync("NEW_VERSION", "est.Boq", newId, new { from = head.Id, head.VersionNo }, new { version = head.VersionNo + 1, copied, type, note });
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
            await repo.LockCostCodeDefaultsAsync(me.TenantId);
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
        // R1: the estimate records the content revision it was calculated on; a later change of the BOQ makes it stale (cannot be approved).
        var run = await ComputeAsync(head, input);
        var id = await db.InTransactionAsync(async () =>
        {
            var templateId = run.TemplateId ?? await calc.EnsureCompatAsync(me.TenantId, EstimateCalculator.CompatLines(), me.UserId);
            var no = await numbering.NextAsync("ESTIMATE", "DUTOAN");
            // the % columns keep their meaning (overhead / profit / VAT of the compatible formula); an estimate on another template shows its cost lines
            var stored = run.IsCompat ? input : input with { OverheadPct = 0, ProfitPct = 0, VatPct = 0 };
            var newId = await repo.InsertEstimateAsync(me.TenantId, me.CompanyId, no, head, stored, run.Total, me.UserId);
            var (json, hash) = CalcTemplateService.Fingerprint(new
            {
                inputs = run.Inputs, rates = run.Rates, templateId, run.TemplateVersion, boqRevision = head.ContentRevision,
            });
            await calc.SetEstimateCalcAsync(newId, templateId, json, hash);
            await calc.InsertCostLinesAsync(me.TenantId, newId, run.Lines);
            // V078: the direct cost lines and resources are written with the estimate; reports and exports read only this snapshot
            var (lines, resources) = EstimateSnapshot.Build(await snapshots.ItemsAsync(head.Id), await snapshots.ComponentsAsync(head.Id));
            // B10: the BOQ was read before the transaction; if it changed since (another person editing it) the estimate is refused with 409 – the
            // person makes it again on the BOQ as it is now – instead of failing with a server error or recording an older revision
            var now = await repo.GetHeadAsync(me.TenantId, me.CompanyId, head.Id);
            if (now is null || now.ContentRevision != head.ContentRevision || now.TotalAmount != head.TotalAmount || lines.Sum(l => l.Amount) != head.TotalAmount)
                throw new ConflictException("BOQ vừa được người khác sửa trong lúc lập dự toán – số liệu không còn khớp. Tải lại BOQ rồi lập lại dự toán.", "BOQ_CHANGED");
            await snapshots.InsertAsync(me.TenantId, newId, lines, resources, me.UserId);
            await snapshots.SetHashAsync(newId, await snapshots.ComputeHashAsync(newId));
            await audit.WriteAsync("CREATE", "est.Estimate", newId, null,
                new { input.BoqId, input.EstimateType, templateId, run.TemplateName, run.Rates, head.TotalAmount, total = run.Total, hash });
            return newId;
        });
        return (await repo.GetEstimateDtoAsync(me.TenantId, id))!;
    }

    /// <summary>
    /// The cost summary an estimate would get, next to the latest estimate of the same BOQ (before → after, by line code). Nothing is written.
    /// </summary>
    public async Task<EstimateCalcPreview> PreviewEstimateAsync(EstimateInput input)
    {
        var head = await AccessAsync(input.BoqId, Permissions.Estimate.BoqView);
        var run = await ComputeAsync(head, input);
        var previousId = await calc.LatestEstimateIdAsync(head.Id);
        EstimateCostSummary? previous = previousId is { } p ? await SummaryAsync(p) : null;
        var before = previous?.Lines.ToDictionary(l => l.LineCode, l => l.Amount, StringComparer.OrdinalIgnoreCase) ?? [];
        var lines = run.Lines.Select(l =>
        {
            decimal? b = before.TryGetValue(l.LineCode, out var v) ? v : null;
            return new CalcLineView(l.LineCode, l.LineName, l.Formula, l.RatePct, l.Amount, l.IsVisible, b, b is { } x ? l.Amount - x : null);
        }).ToList();
        var prevDto = previousId is { } pid ? await repo.GetEstimateDtoAsync(me.TenantId, pid) : null;
        return new EstimateCalcPreview(head.Id, run.TemplateId, run.TemplateName, run.IsCompat, run.Inputs, lines, run.Total, prevDto?.Id, prevDto?.EstimateNo,
            prevDto?.TotalAmount, prevDto?.IsStale ?? false);
    }

    /// <summary>
    /// The cost lines of an estimate. An estimate made before V077 has none stored: its lines are recalculated with the compatible template from its
    /// stored direct cost and % – they give back exactly its stored total (<c>IsLegacy</c>).
    /// </summary>
    public async Task<EstimateCostSummary> CostSummaryAsync(long estimateId)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.BoqView);
        var e = await repo.GetEstimateAsync(me.TenantId, me.CompanyId, estimateId) ?? throw new NotFoundException("Dự toán", estimateId);
        _ = await AccessAsync(e.BoqId, Permissions.Estimate.BoqView);
        return await SummaryAsync(estimateId);
    }

    /// <summary>Checks that the caller may see the estimate (BOQ view permission and the project scope / tender access of its BOQ).</summary>
    public async Task EnsureEstimateVisibleAsync(long estimateId)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.BoqView);
        var e = await repo.GetEstimateAsync(me.TenantId, me.CompanyId, estimateId) ?? throw new NotFoundException("Dự toán", estimateId);
        _ = await AccessAsync(e.BoqId, Permissions.Estimate.BoqView);
    }

    /// <summary>Two estimates side by side, line by line (by line code): templates, rates and amounts.</summary>
    public async Task<EstimateCompareResult> CompareEstimatesAsync(long idA, long idB)
    {
        if (idA == idB) throw ValidationException.For("b", "Chọn hai dự toán khác nhau để so sánh.");
        var a = await CostSummaryAsync(idA);
        var b = await CostSummaryAsync(idB);
        var byA = a.Lines.ToDictionary(l => l.LineCode, StringComparer.OrdinalIgnoreCase);
        var rows = new List<EstimateCompareLine>();
        foreach (var l in b.Lines)
        {
            byA.TryGetValue(l.LineCode, out var x);
            rows.Add(new EstimateCompareLine(l.LineCode, l.LineName, x?.Amount, l.Amount, x?.RatePct, l.RatePct, l.Amount - (x?.Amount ?? 0)));
        }
        var inB = b.Lines.Select(l => l.LineCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var l in a.Lines.Where(l => !inB.Contains(l.LineCode)))
            rows.Add(new EstimateCompareLine(l.LineCode, l.LineName, l.Amount, null, l.RatePct, null, -l.Amount));
        var dtoA = (await repo.GetEstimateDtoAsync(me.TenantId, idA))!;
        var dtoB = (await repo.GetEstimateDtoAsync(me.TenantId, idB))!;
        return new EstimateCompareResult(dtoA, dtoB, rows, b.Total - a.Total);
    }

    private sealed record CalcRun(long? TemplateId, string TemplateName, int TemplateVersion, bool IsCompat, IReadOnlyDictionary<string, decimal> Inputs,
        IReadOnlyDictionary<string, decimal> Rates, IReadOnlyList<CalcLineResult> Lines, decimal Total);

    /// <summary>Validates the input and runs the engine (no write). A template must be active; the compatible one is used when none is given.</summary>
    private async Task<CalcRun> ComputeAsync(BoqHead head, EstimateInput input)
    {
        if (input.EstimateType is not ("TENDER" or "BUDGET" or "REVISED")) throw ValidationException.For("estimateType", "Loại dự toán không hợp lệ.");
        var elements = await calc.DirectElementsAsync(head.Id);
        var inputs = EstimateCalculator.Inputs(head.TotalAmount, elements.Material, elements.Labor, elements.Equipment);
        CalcTemplateRow? t = null;
        // Q5 (Đợt 2): a new calculation always uses a cost summary template declared by the company – never the former fixed formula with % sent by
        // the client (the system "compatible" template). Estimates already made that way stay readable / exportable (SummaryAsync).
        if (input.CalcTemplateId is not { } tid) throw TemplateRequired();
        t = await calc.GetAsync(me.TenantId, tid) ?? throw ValidationException.For("calcTemplateId", "Mẫu tổng hợp kinh phí không tồn tại.");
        if (t.IsCompat) throw TemplateRequired();
        if (t.Status != "ACTIVE") throw ValidationException.For("calcTemplateId", "Chỉ dùng mẫu đang áp dụng.");
        IReadOnlyList<CalcLineResult> lines;
        IReadOnlyDictionary<string, decimal> rates;
        if (t is null || t.IsCompat)
        {
            foreach (var (f, v) in new[] { ("overheadPct", input.OverheadPct), ("profitPct", input.ProfitPct), ("vatPct", input.VatPct) })
                if (v is < 0 or > 100) throw ValidationException.For(f, "Tỷ lệ từ 0 đến 100%.");
            rates = EstimateCalculator.CompatRates(input.OverheadPct, input.ProfitPct, input.VatPct);
            lines = EstimateCalculator.Summarize(EstimateCalculator.CompatLines(), inputs, rates, null, MidpointRounding.ToEven);
            // the compatible template must give the former total to the last digit
            if (lines[^1].Amount != EstimateTotal(head.TotalAmount, input.OverheadPct, input.ProfitPct, input.VatPct))
                throw new InvalidOperationException("Compatible template differs from the former estimate formula.");
        }
        else
        {
            rates = input.Rates ?? new Dictionary<string, decimal>();
            // D4-01: the inputs the company declared on the template (equipment, project management, consulting, other, price index…). A template without
            // any keeps exactly the former inputs – and so the former fingerprint.
            var variables = CalcTemplateService.VarDefs(await calc.VariablesAsync(t.Id));
            if (variables.Count > 0)
            {
                IReadOnlyDictionary<string, decimal> values;
                try { values = EstimateCalculator.VariableValues(variables, input.Values); }
                catch (CalcException ex) { throw ValidationException.For(ex.LineCode is { } code ? $"values.{code}" : "values", ex.Message); }
                var all = new Dictionary<string, decimal>(inputs, StringComparer.OrdinalIgnoreCase);
                foreach (var (k, v) in values) all[k] = v;
                inputs = all;
            }
            else if (input.Values is { Count: > 0 } extra)
                throw ValidationException.For($"values.{extra.Keys.First()}", $"Mẫu không có biến đầu vào “{extra.Keys.First()}”.");
            try { lines = EstimateCalculator.Summarize(CalcTemplateService.Defs(await calc.LinesAsync(t.Id)), inputs, rates, t.DefaultRoundDecimals,
                    MidpointRounding.AwayFromZero, variables); }
            catch (CalcException ex) when (ex.Code == "INPUT_MISSING" && ex.LineCode is { } v) { throw ValidationException.For($"values.{v}", ex.Message); }
            catch (CalcException ex) { throw ValidationException.For(ex.LineCode is { } code ? $"rates.{code}" : "rates", ex.Message); }
        }
        if (lines[^1].Amount is < 0 or > 999_999_999_999_999m) throw ValidationException.For("rates", "Tổng giá trị dự toán không hợp lệ.");
        var total = Math.Round(lines[^1].Amount, 4, MidpointRounding.AwayFromZero);
        return new CalcRun(t?.Id, t?.TemplateName ?? "Mặc định (tương thích)", t?.VersionNo ?? 1, t is null || t.IsCompat, inputs, rates, lines, total);
    }

    private static BusinessRuleException TemplateRequired() => new("ESTIMATE_CALC_TEMPLATE_REQUIRED",
        "Chọn mẫu tổng hợp kinh phí do doanh nghiệp khai báo (Dự toán → Mẫu tổng hợp kinh phí) – không lập dự toán theo tỷ lệ điền sẵn.");

    private async Task<EstimateCostSummary> SummaryAsync(long estimateId)
    {
        var e = await calc.EstimateCalcAsync(me.TenantId, me.CompanyId, estimateId) ?? throw new NotFoundException("Dự toán", estimateId);
        var stored = await calc.CostLinesAsync(estimateId);
        if (stored.Count > 0)
        {
            var inputs = e.CalcInputs is { } json ? ReadInputs(json) : new Dictionary<string, decimal>();
            return new EstimateCostSummary(e.Id, e.EstimateNo, e.CalcTemplateId, e.TemplateName ?? "", e.IsCompat, false, inputs, stored, e.TotalAmount);
        }
        var legacyInputs = EstimateCalculator.Inputs(e.DirectCost, 0, 0, 0);
        var lines = EstimateCalculator.Summarize(EstimateCalculator.CompatLines(), legacyInputs,
            EstimateCalculator.CompatRates(e.OverheadPct, e.ProfitPct, e.VatPct), null, MidpointRounding.ToEven);
        return new EstimateCostSummary(e.Id, e.EstimateNo, null, "Mặc định (tương thích)", true, true, legacyInputs, lines, e.TotalAmount);
    }

    private static Dictionary<string, decimal> ReadInputs(string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            if (doc.RootElement.TryGetProperty("inputs", out var i) && i.ValueKind == System.Text.Json.JsonValueKind.Object)
                foreach (var p in i.EnumerateObject())
                    if (p.Value.TryGetDecimal(out var d)) result[p.Name] = d;
            return result;
        }
        catch (System.Text.Json.JsonException) { return []; }
    }

    /// <summary>The estimate for <paramref name="permission"/>: the permission, the company and the project scope / tender access of its BOQ.</summary>
    public async Task<EstimateRow> EstimateForAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var e = await repo.GetEstimateAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Dự toán", id);
        try { _ = await AccessAsync(e.BoqId, Permissions.Estimate.BoqView); }
        catch (NotFoundException) { throw new NotFoundException("Dự toán", id); }
        return e;
    }

    /// <summary>One estimate (est.boq.view and access to its BOQ) – used by the approval inbox to show the document.</summary>
    public async Task<EstimateDto> GetEstimateDtoAsync(long id)
    {
        var e = await EstimateForAsync(id, Permissions.Estimate.BoqView);
        return (await repo.GetEstimateDtoAsync(me.TenantId, e.Id))!;
    }

    /// <summary>R1: an estimate goes to approval – and is approved – only on an approved or locked BOQ that has not changed since it was calculated.</summary>
    public async Task EnsureApprovableAsync(long id)
    {
        var dto = await repo.GetEstimateDtoAsync(me.TenantId, id) ?? throw new NotFoundException("Dự toán", id);
        if (dto.IsStale)
            throw new BusinessRuleException("ESTIMATE_STALE", "BOQ đã thay đổi sau khi lập dự toán này – số liệu không còn khớp. Hãy lập lại dự toán trên BOQ hiện tại.");
        if (dto.BoqStatus is not (BoqStatus.Approved or BoqStatus.Locked))
            throw new BusinessRuleException("BOQ_NOT_APPROVED", "BOQ chưa được duyệt – duyệt BOQ trước khi duyệt dự toán.");
        // M-14: an older version is not approved over a newer one already approved (one current approved estimate per scope)
        if (await repo.NewestApprovedVersionAsync(me.TenantId, id) is { } newest && newest > dto.VersionNo)
            throw new BusinessRuleException("ESTIMATE_VERSION_OUTDATED",
                $"Đã có dự toán phiên bản {newest} mới hơn được duyệt – phiên bản {dto.VersionNo} không thể duyệt nữa. Hãy từ chối hoặc trả lại phiên bản này.");
    }

    // ------------------------------------------------------------ helpers
    /// <summary>Project scope (project BOQ / dossier) or tender access within the company (tender BOQ / dossier) for <paramref name="permission"/>.</summary>
    public async Task EnsureOwnerAccessAsync(long? projectId, long? tenderId, string permission)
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

    /// <summary>Lookups for validating <paramref name="rows"/> of the BOQ – one round trip whatever the number of rows.</summary>
    public Task<BoqItemLookups> LookupsAsync(BoqHead head, IEnumerable<BoqItemInput> rows)
    {
        var list = rows as IReadOnlyCollection<BoqItemInput> ?? rows.ToList();
        return repo.LookupsAsync(me.TenantId, head.Id, head.ProjectId, list.Where(r => r.MaterialId is not null).Select(r => r.MaterialId!.Value).Distinct(),
            list.Where(r => r.WbsItemId is not null).Select(r => r.WbsItemId!.Value).Distinct());
    }

    /// <summary>Precision and limits of a BOQ line (columns decimal(19,6) quantity, decimal(19,4) unit price, decimal(19,4) amount).</summary>
    public const int QuantityDecimals = 6;
    public const int UnitPriceDecimals = 4;
    public const decimal MaxQuantity = 9_999_999_999_999m;
    public const decimal MaxUnitPrice = 999_999_999_999_999m;
    public const decimal MaxAmount = 999_999_999_999_999m;

    /// <summary>
    /// H-07: a number read from a file (often a formula result stored as 18.849539999999998) rounded to <paramref name="decimals"/> places, half away
    /// from zero (the rounding used for quantities across the estimate: takeoff, formulas). <c>Rounded</c> tells the caller to warn the person.
    /// </summary>
    public static (decimal Value, bool Rounded) RoundImported(decimal value, int decimals)
    {
        var r = Math.Round(value, decimals, MidpointRounding.AwayFromZero);
        return (r, r != value);
    }

    /// <summary>A validation error of row <paramref name="row"/> (1-based) of a list: the message names the row, the field key is prefixed with it.</summary>
    public static ValidationException RowError(int row, ValidationException ex) =>
        new($"Dòng {row}: {ex.Message}", ex.Details?.ToDictionary(d => $"rows[{row - 1}].{d.Key}", d => d.Value.Select(m => $"Dòng {row}: {m}").ToArray()));

    /// <summary>
    /// Validates and normalises a line against preloaded lookups (no query). <paramref name="itemId"/> is the line being edited (null for a new line).
    /// The lookups must hold every line of the BOQ as it will be after the change (item numbers, types and parents).
    /// </summary>
    public static BoqItemInput ValidateItem(BoqHead head, BoqItemInput i, long? itemId, BoqItemLookups lk)
    {
        if (!ItemTypes.Contains(i.ItemType)) throw ValidationException.For("itemType", "Loại dòng không hợp lệ.");
        var itemNo = AdminService.Required(i.ItemNo, "itemNo", 50);
        var clean = i with
        {
            ItemNo = itemNo, Description = AdminService.Required(i.Description, "description", 1000),
            Specification = AdminService.Optional(i.Specification, "specification", 2000),
        };
        if (clean.SortOrder is < 0 or > 100_000_000) throw ValidationException.For("sortOrder", "Thứ tự không hợp lệ.");
        if (lk.ItemNos.TryGetValue(itemNo, out var sameNo) && sameNo != itemId) throw ValidationException.For("itemNo", $"Số hiệu dòng {itemNo} đã tồn tại trong BOQ.");
        if (clean.ParentItemId is { } parentId)
        {
            if (parentId == itemId) throw ValidationException.For("parentItemId", "Dòng không thể là cha của chính nó.");
            if (!lk.ItemTypes.TryGetValue(parentId, out var parentType)) throw ValidationException.For("parentItemId", "Hạng mục cha không thuộc BOQ.");
            if (parentType != "SECTION") throw ValidationException.For("parentItemId", "Dòng cha phải là hạng mục (SECTION).");
            if (itemId is { } self)
            {
                // moving a section under one of its own descendants would make a loop
                long? up = parentId;
                for (var guard = 0; up is { } u && guard < 1000; guard++)
                {
                    if (u == self) throw ValidationException.For("parentItemId", "Không chuyển hạng mục vào bên trong chính nó.");
                    up = lk.Parents.TryGetValue(u, out var next) ? next : null;
                }
            }
        }
        if (clean.WbsItemId is { } wbsId)
        {
            if (head.ProjectId is null) throw ValidationException.For("wbsItemId", "Chỉ BOQ của dự án mới gắn được hạng mục WBS.");
            if (!lk.Wbs.TryGetValue(wbsId, out var st)) throw ValidationException.For("wbsItemId", "Hạng mục WBS không thuộc dự án.");
            if (st != "ACTIVE") throw ValidationException.For("wbsItemId", "Hạng mục WBS đã ngừng sử dụng.");
        }
        if (clean.ItemType == "SECTION")
            return clean with { UomId = null, Quantity = 0, UnitPrice = 0, MaterialId = null };
        if (clean.Quantity < 0) throw ValidationException.For("quantity", "Khối lượng không được âm.");
        if (clean.UnitPrice < 0) throw ValidationException.For("unitPrice", "Đơn giá không được âm.");
        if (clean.Quantity > MaxQuantity) throw ValidationException.For("quantity", "Khối lượng quá lớn.");
        if (clean.UnitPrice > MaxUnitPrice) throw ValidationException.For("unitPrice", "Đơn giá quá lớn.");
        if (clean.Quantity != Math.Round(clean.Quantity, QuantityDecimals)) throw ValidationException.For("quantity", $"Khối lượng tối đa {QuantityDecimals} chữ số thập phân.");
        if (clean.UnitPrice != Math.Round(clean.UnitPrice, UnitPriceDecimals)) throw ValidationException.For("unitPrice", $"Đơn giá tối đa {UnitPriceDecimals} chữ số thập phân.");
        if (clean.Quantity * clean.UnitPrice > MaxAmount) throw ValidationException.For("unitPrice", "Thành tiền quá lớn.");
        if (clean.MaterialId is { } mid)
        {
            if (!lk.Materials.TryGetValue(mid, out var m)) throw ValidationException.For("materialId", "Vật tư không tồn tại.");
            if (m.Status != MaterialStatus.Active) throw ValidationException.For("materialId", "Vật tư chưa được kích hoạt.");
            clean = clean with { UomId = clean.UomId ?? m.BaseUomId };
        }
        if (clean.UomId is not { } u2 || !lk.Uoms.Contains(u2)) throw ValidationException.For("uomId", "Đơn vị tính không hợp lệ.");
        if (clean.CostCodeId is { } cc && !lk.ActiveCostCodes.Contains(cc)) throw ValidationException.For("costCodeId", "Mã chi phí không hợp lệ.");
        return clean;
    }
}
