using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Documents;
using Conbase.Application.Partners;
using Conbase.Application.Tenders;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Estimates;

/// <summary>A resource of the catalogue as matched during an import.</summary>
public sealed record ResourceKey(long Id, string ResourceCode, string ResourceName, string ResourceType, string UomText);

public sealed record NewResourceRow(string ResourceCode, string ResourceName, string ResourceType, string UomText, long? UomId, string SearchKey);

public sealed record NormImportComponent(long ResourceId, string ComponentType, decimal Consumption, int SortOrder);

public sealed record NormImportRow(string NormCode, string WorkName, string UomText, long? UomId, string? Chapter, string? WorkContent, string SearchKey,
    IReadOnlyList<NormImportComponent> Components);

/// <summary>A row read for approximate norm search (scored in the service).</summary>
public sealed record NormSearchRow(long NormId, long NormSetId, string SetCode, string SetName, string SourceType, string SetStatus, string NormCode,
    string WorkName, string UomText, string? Chapter);

public interface ILibraryRepository
{
    // legal documents
    Task<IReadOnlyList<LegalDocRow>> LegalDocsAsync(long tenantId);
    Task<bool> LegalDocNoTakenAsync(long tenantId, string docNo, long? exceptId);
    Task<bool> DocumentExistsAsync(long tenantId, long documentId);
    Task<long> InsertLegalAsync(long tenantId, LegalDocInput i, long userId);
    Task<bool> UpdateLegalAsync(long id, LegalDocInput i, byte[] rowVersion, bool clearVerification, long userId);
    Task<bool> VerifyLegalAsync(long id, byte[] rowVersion, string? note, long userId);
    Task<bool> LegalReferencedAsync(long id);
    Task DeleteLegalAsync(long id, long userId);

    // resources
    Task<PagedResult<ResourceDto>> ResourcesAsync(long tenantId, ResourceQuery q);
    Task<ResourceDto?> ResourceAsync(long tenantId, long id);
    Task<bool> ResourceCodeTakenAsync(long tenantId, string code, long? exceptId);
    Task<long> InsertResourceAsync(long tenantId, ResourceInput i, long? uomId, string searchKey, long userId);
    Task<bool> UpdateResourceAsync(long id, ResourceInput i, long? uomId, string searchKey, byte[] rowVersion, long userId);
    /// <summary>False when another resource uses it as its fuel.</summary>
    Task<bool> DeleteResourceAsync(long id);
    Task<bool> MaterialExistsAsync(long tenantId, long materialId);
    Task<IReadOnlyList<UomRef>> UomsAsync(long tenantId);
    Task<IReadOnlyList<ResourceKey>> ResourceKeysAsync(long tenantId);
    Task<int> CountResourcesAsync(long tenantId, IReadOnlyCollection<long> ids);
    Task<int> MaxCodeNumberAsync(long tenantId, string prefix);
    Task<IReadOnlyDictionary<string, long>> InsertResourcesAsync(long tenantId, IReadOnlyList<NewResourceRow> rows, long userId);

    // norm books
    Task<PagedResult<NormSetRow>> NormSetsAsync(long tenantId, NormSetQuery q, ProjectScope scope, long userId);
    Task<NormSetRow?> NormSetAsync(long tenantId, long id);
    Task<bool> NormSetCodeTakenAsync(long tenantId, string code, long? exceptId);
    Task<long> InsertNormSetAsync(long tenantId, NormSetInput i, long userId);
    Task<bool> UpdateNormSetAsync(long id, NormSetInput i, byte[] rowVersion, long userId);
    Task<bool> SetNormSetStatusAsync(long id, string status, byte[] rowVersion, string? overrideReason, long userId);
    Task<int> CopyNormsAsync(long fromSetId, long toSetId, long userId);
    Task<bool> HasChildSetsAsync(long id);
    Task<bool> NormsReferencedOutsideAsync(long setId);
    Task DeleteNormSetAsync(long id, long userId);
    Task<PagedResult<NormListItem>> NormsAsync(long setId, NormQuery q);
    Task<IReadOnlyList<string>> ChaptersAsync(long setId);
    Task<NormDto?> NormAsync(long normId);
    Task<long?> NormIdByCodeAsync(long setId, string code);
    Task<long> InsertNormAsync(long setId, NormInput i, long? uomId, string searchKey, long userId);
    Task UpdateNormAsync(long normId, NormInput i, long? uomId, string searchKey, long userId);
    Task ReplaceComponentsAsync(long normId, IReadOnlyList<NormComponentInput> components);
    Task<bool> NormReferencedAsync(long normId);
    Task DeleteNormAsync(long normId);
    Task<IReadOnlyDictionary<string, long>> NormCodesAsync(long setId);
    Task ImportNormsAsync(long setId, IReadOnlyList<NormImportRow> rows, long userId);
    Task<IReadOnlyList<NormSearchRow>> SearchNormsAsync(long tenantId, string? codePrefix, IReadOnlyList<string> words, IReadOnlyList<long>? setIds,
        bool includeDraft, int limit);
    Task<IReadOnlyList<NormSearchRow>> FuzzyCandidatesAsync(long tenantId, IReadOnlyList<string> fragments, IReadOnlyList<long>? setIds, bool includeDraft,
        int limit);
    Task<IReadOnlyList<NormCompareSide>> NormsByCodeAsync(long tenantId, string code);

    // price books
    Task<PagedResult<PriceSetRow>> PriceSetsAsync(long tenantId, PriceSetQuery q, ProjectScope scope, long userId);
    Task<PriceSetRow?> PriceSetAsync(long tenantId, long id);
    Task<bool> PriceSetCodeTakenAsync(long tenantId, string code, long? exceptId);
    Task<long> InsertPriceSetAsync(long tenantId, PriceSetInput i, long currencyId, long userId);
    Task<bool> UpdatePriceSetAsync(long id, PriceSetInput i, byte[] rowVersion, long userId);
    Task<bool> SetPriceSetStatusAsync(long id, string status, byte[] rowVersion, string? overrideReason, long userId);
    Task<int> CopyPricesAsync(long fromSetId, long toSetId, long userId);
    Task DeletePriceSetAsync(long id, long userId);
    Task<PagedResult<ResourcePriceDto>> PricesAsync(long setId, PriceQuery q);
    Task<int> UpsertPricesAsync(long setId, IReadOnlyList<PriceUpsert> rows, long userId);
    Task<int> DeletePricesAsync(long setId, IReadOnlyCollection<long> ids);
    Task<int> PriceCountAsync(long setId);
    Task<int> PricesFromHistoryAsync(long tenantId, long setId, long currencyId, PriceHistoryInput i, long userId);
    Task<IReadOnlyList<PriceCompareRow>> ComparePricesAsync(long setA, long setB);
    Task<bool> PartnerExistsAsync(long tenantId, long partnerId);
    Task<long?> CurrencyIdAsync(string code);
}

/// <summary>
/// The estimating library (docs/19 §5.3–§5.5): legal documents, resources, norm books from 4 sources and price books of 5 kinds, with Excel import
/// (preview, then commit) and search. Norms and prices are never generated: they come from files the enterprise imports (decision 2).
/// View: est.library.view; edit: est.library.manage; verifying a legal document: est.legal.verify (decision 4). Project books follow the project scope.
/// A published / retired GOVERNMENT or LOCAL norm book and a published / archived price book are read-only (also refused by database triggers).
/// </summary>
public sealed class LibraryService(ILibraryRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit, IClock clock,
    ISpreadsheetReader sheets, IPriceBuildUpRepository buildUps)
{
    public static readonly string[] DocKinds = ["LAW", "DECREE", "CIRCULAR", "DECISION", "LOCAL_PUBLICATION", "OTHER"];
    public static readonly string[] ResourceTypes = ["MATERIAL", "LABOR", "EQUIPMENT", "FUEL", "SUPPLY", "OTHER"];
    public static readonly string[] ComponentTypes = ["MATERIAL", "LABOR", "EQUIPMENT"];
    public static readonly string[] NormSources = ["GOVERNMENT", "LOCAL", "ENTERPRISE", "PROJECT"];
    public static readonly string[] PriceSources = ["GOV_PUBLISHED", "MARKET_SURVEY", "SUPPLIER_QUOTE", "ENTERPRISE_PLANNED", "PROJECT_INTERNAL"];
    public const int MaxComponents = 200, MaxImportNorms = 50_000, MaxImportPrices = 50_000, MaxPriceBatch = 10_000;
    public const long MaxImportBytes = 40L * 1024 * 1024;

    private static bool IsOfficial(string normSource) => normSource is "GOVERNMENT" or "LOCAL";

    /// <summary>Norms of a book can change: a draft, or a published enterprise / project book (changes are audited). Never a retired one.</summary>
    public static bool NormSetEditable(string sourceType, string status) => status == "DRAFT" || status == "PUBLISHED" && !IsOfficial(sourceType);

    // ============================================================== legal documents

    public async Task<IReadOnlyList<LegalDocDto>> LegalDocsAsync(LegalDocQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.LibraryView);
        if (q.DocKind is not null && !DocKinds.Contains(q.DocKind)) throw ValidationException.For("docKind", "Loại văn bản không hợp lệ.");
        var asOf = q.AsOf ?? clock.Today;
        var all = await repo.LegalDocsAsync(me.TenantId);
        var words = LibrarySearch.Words(q.Search);
        return all.Where(d => (q.DocKind is null || d.DocKind == q.DocKind)
                && words.All(w => LibrarySearch.Key(d.DocNo, d.Title, d.Issuer, d.Province).Contains(w)))
            .Select(d => ToDto(d, all, asOf)).OrderByDescending(d => d.IssuedDate ?? d.EffectiveFrom).ThenBy(d => d.DocNo).ToList();
    }

    public async Task<LegalDocDto> LegalDocAsync(long id, DateOnly? asOf = null)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.LibraryView);
        var all = await repo.LegalDocsAsync(me.TenantId);
        var d = all.FirstOrDefault(x => x.Id == id) ?? throw new NotFoundException("Văn bản pháp lý", id);
        return ToDto(d, all, asOf ?? clock.Today);
    }

    private static LegalDocDto ToDto(LegalDocRow d, IReadOnlyList<LegalDocRow> all, DateOnly asOf)
    {
        var replacement = d.ReplacedById is { } r ? all.FirstOrDefault(x => x.Id == r) : null;
        var amenders = all.Where(x => x.AmendsId == d.Id).ToList();
        var validity = LegalValidity.Of(d.EffectiveFrom, d.EffectiveTo, replacement?.EffectiveFrom, amenders.Select(a => a.EffectiveFrom), asOf);
        return new LegalDocDto(d.Id, d.DocNo, d.Title, d.DocKind, d.Issuer, d.Province, d.IssuedDate, d.EffectiveFrom, d.EffectiveTo, d.ReplacedById,
            replacement?.DocNo, d.AmendsId, d.AmendsId is { } a ? all.FirstOrDefault(x => x.Id == a)?.DocNo : null, amenders.Select(x => x.DocNo).ToList(),
            d.DocumentId, d.DocumentName, d.Note, d.VerifiedBy is not null, d.VerifiedByName, d.VerifiedAt, d.VerificationNote, validity, asOf,
            d.VerifiedBy is not null && LegalValidity.IsUsable(validity), d.RowVersion, d.UsedBy);
    }

    public async Task<LegalDocDto> CreateLegalAsync(LegalDocInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.LibraryManage);
        var clean = await CleanLegalAsync(input, null);
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertLegalAsync(me.TenantId, clean, me.UserId);
            await audit.WriteAsync("CREATE", "est.LegalDocument", newId, null, clean);
            return newId;
        });
        return await LegalDocAsync(id);
    }

    /// <summary>Edits a document. Changing its number, dates or replacement / amendment links clears the verification: it must be verified again.</summary>
    public async Task<LegalDocDto> UpdateLegalAsync(long id, LegalDocInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.LibraryManage);
        var before = await LegalDocAsync(id);
        var rv = PartnerService.ParseRowVersion(input.RowVersion);
        var clean = await CleanLegalAsync(input, id);
        var material = clean.DocNo != before.DocNo || clean.EffectiveFrom != before.EffectiveFrom || clean.EffectiveTo != before.EffectiveTo
            || clean.IssuedDate != before.IssuedDate || clean.ReplacedById != before.ReplacedById || clean.AmendsId != before.AmendsId
            || clean.DocKind != before.DocKind;
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateLegalAsync(id, clean, rv, material && before.IsVerified, me.UserId))
                throw new ConflictException("Văn bản đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE", "est.LegalDocument", id, before, new { clean, verificationCleared = material && before.IsVerified });
        });
        return await LegalDocAsync(id);
    }

    /// <summary>Confirms that the entry (number, dates, replacement) was checked against the official text. Separate permission (decision 4).</summary>
    public async Task<LegalDocDto> VerifyLegalAsync(long id, LegalVerifyInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.LegalVerify);
        var before = await LegalDocAsync(id);
        if (before.EffectiveFrom is null) throw new BusinessRuleException("LEGAL_NO_DATES", "Nhập ngày hiệu lực của văn bản trước khi xác nhận.");
        var rv = PartnerService.ParseRowVersion(input.RowVersion);
        var note = AdminService.Optional(input.Note, "note", 1000);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.VerifyLegalAsync(id, rv, note, me.UserId))
                throw new ConflictException("Văn bản đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("VERIFY", "est.LegalDocument", id, new { before.IsVerified }, new { note, before.Validity });
        });
        return await LegalDocAsync(id);
    }

    public async Task DeleteLegalAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.LibraryManage);
        var d = await LegalDocAsync(id);
        if (d.UsedBy > 0 || await repo.LegalReferencedAsync(id))
            throw new BusinessRuleException("LEGAL_IN_USE", "Văn bản đang là căn cứ của bộ định mức / bộ giá hoặc được văn bản khác thay thế / sửa đổi – không xóa được.");
        await db.InTransactionAsync(async () =>
        {
            await repo.DeleteLegalAsync(id, me.UserId);
            await audit.WriteAsync("DELETE", "est.LegalDocument", id, d, null);
        });
    }

    private async Task<LegalDocInput> CleanLegalAsync(LegalDocInput i, long? id)
    {
        var docNo = AdminService.Required(i.DocNo, "docNo", 100);
        if (!DocKinds.Contains(i.DocKind ?? "")) throw ValidationException.For("docKind", "Loại văn bản không hợp lệ.");
        if (await repo.LegalDocNoTakenAsync(me.TenantId, docNo, id)) throw ValidationException.For("docNo", "Số hiệu văn bản đã có.");
        if (i.EffectiveFrom is { } f && i.EffectiveTo is { } t && t < f) throw ValidationException.For("effectiveTo", "Ngày hết hiệu lực phải sau ngày hiệu lực.");
        if (i.IssuedDate is { } iss && i.EffectiveFrom is { } ef && ef < iss.AddYears(-1))
            throw ValidationException.For("effectiveFrom", "Ngày hiệu lực không hợp lý so với ngày ban hành.");
        var all = await repo.LegalDocsAsync(me.TenantId);
        foreach (var (link, field) in new[] { (i.ReplacedById, "replacedById"), (i.AmendsId, "amendsId") })
        {
            if (link is null) continue;
            if (link == id) throw ValidationException.For(field, "Văn bản không thể tự liên kết với chính nó.");
            if (all.All(x => x.Id != link)) throw ValidationException.For(field, "Văn bản liên kết không tồn tại.");
        }
        // a replacement chain must not loop back to this document
        if (id is not null && i.ReplacedById is { } next)
        {
            var seen = new HashSet<long> { id.Value };
            long? cur = next;
            while (cur is { } c)
            {
                if (!seen.Add(c)) throw ValidationException.For("replacedById", "Chuỗi văn bản thay thế bị lặp.");
                cur = all.FirstOrDefault(x => x.Id == c)?.ReplacedById;
            }
        }
        if (i.DocumentId is { } docId && !await repo.DocumentExistsAsync(me.TenantId, docId)) throw ValidationException.For("documentId", "Tệp đính kèm không tồn tại.");
        return i with
        {
            DocNo = docNo, Title = AdminService.Required(i.Title, "title", 500), Issuer = AdminService.Optional(i.Issuer, "issuer", 255),
            Province = AdminService.Optional(i.Province, "province", 100), Note = AdminService.Optional(i.Note, "note", 2000),
        };
    }

    /// <summary>The validity of the legal document of a book on the day the book applies from (else today) – for publishing and for warnings.</summary>
    private async Task<(LegalDocDto Doc, string Validity)?> LegalAtAsync(long? legalId, DateOnly? day)
    {
        if (legalId is null) return null;
        var doc = await LegalDocAsync(legalId.Value, day ?? clock.Today);
        return (doc, doc.Validity);
    }

    /// <summary>
    /// Publishing rule shared by norm and price books: an official book needs a verified legal document; a document that is not in force on the day the
    /// book applies from needs a written reason (kept on the book and in the audit log).
    /// </summary>
    private async Task<string?> CheckPublishLegalAsync(long? legalId, DateOnly? day, bool official, string? reasonInput)
    {
        var reason = AdminService.Optional(reasonInput, "legalOverrideReason", 1000);
        var legal = await LegalAtAsync(legalId, day);
        if (official && legal is null) throw new BusinessRuleException("LEGAL_REQUIRED", "Bộ Nhà nước / địa phương phải gắn văn bản pháp lý công bố trước khi phát hành.");
        if (legal is null) return reason;
        if (official && !legal.Value.Doc.IsVerified)
            throw new BusinessRuleException("LEGAL_NOT_VERIFIED", $"Văn bản {legal.Value.Doc.DocNo} chưa được người có thẩm quyền xác nhận hiệu lực.");
        if (!LegalValidity.IsUsable(legal.Value.Validity) && (reason is null || reason.Length < 10))
            throw new BusinessRuleException("LEGAL_NOT_EFFECTIVE",
                $"Văn bản {legal.Value.Doc.DocNo} {LegalValidity.Label(legal.Value.Validity)} vào ngày {legal.Value.Doc.ValidityDate:dd/MM/yyyy} – nhập lý do (ít nhất 10 ký tự) nếu vẫn phát hành.");
        return LegalValidity.IsUsable(legal.Value.Validity) ? null : reason;
    }

    // ============================================================== resources

    public async Task<PagedResult<ResourceDto>> ResourcesAsync(ResourceQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.LibraryView);
        if (q.ResourceType is not null && !ResourceTypes.Contains(q.ResourceType)) throw ValidationException.For("resourceType", "Loại tài nguyên không hợp lệ.");
        return await repo.ResourcesAsync(me.TenantId, q);
    }

    public async Task<ResourceDto> ResourceAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.LibraryView);
        return await repo.ResourceAsync(me.TenantId, id) ?? throw new NotFoundException("Tài nguyên", id);
    }

    public async Task<ResourceDto> CreateResourceAsync(ResourceInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.LibraryManage);
        var (clean, uomId) = await CleanResourceAsync(input, null);
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertResourceAsync(me.TenantId, clean, uomId, LibrarySearch.Key(clean.ResourceCode, clean.ResourceName, clean.Specification), me.UserId);
            await audit.WriteAsync("CREATE", "est.Resource", newId, null, clean);
            return newId;
        });
        return (await repo.ResourceAsync(me.TenantId, id))!;
    }

    /// <summary>Edits a resource. Its type cannot change once a norm uses it (the norm component type depends on it).</summary>
    public async Task<ResourceDto> UpdateResourceAsync(long id, ResourceInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.LibraryManage);
        var before = await ResourceAsync(id);
        var rv = PartnerService.ParseRowVersion(input.RowVersion);
        var (clean, uomId) = await CleanResourceAsync(input, id);
        if (clean.ResourceType != before.ResourceType && before.UsedInNorms > 0)
            throw ValidationException.For("resourceType", "Tài nguyên đã có trong định mức – không đổi loại được.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateResourceAsync(id, clean, uomId, LibrarySearch.Key(clean.ResourceCode, clean.ResourceName, clean.Specification), rv, me.UserId))
                throw new ConflictException("Tài nguyên đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE", "est.Resource", id, before, clean);
        });
        return (await repo.ResourceAsync(me.TenantId, id))!;
    }

    public async Task DeleteResourceAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.LibraryManage);
        var r = await ResourceAsync(id);
        if (r.UsedInNorms > 0 || r.UsedInPrices > 0)
            throw new BusinessRuleException("RESOURCE_IN_USE", "Tài nguyên đang có trong định mức hoặc bộ giá – ngừng sử dụng thay vì xóa.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.DeleteResourceAsync(id))
                throw new BusinessRuleException("RESOURCE_IN_USE", "Tài nguyên là nhiên liệu của một máy thi công hoặc đang có trong phân tích đơn giá – bỏ liên kết hoặc ngừng sử dụng thay vì xóa.");
            await audit.WriteAsync("DELETE", "est.Resource", id, r, null);
        });
    }

    private async Task<(ResourceInput, long?)> CleanResourceAsync(ResourceInput i, long? id)
    {
        var code = AdminService.Required(i.ResourceCode, "resourceCode", 50);
        if (await repo.ResourceCodeTakenAsync(me.TenantId, code, id)) throw ValidationException.For("resourceCode", "Mã tài nguyên đã có.");
        if (!ResourceTypes.Contains(i.ResourceType ?? "")) throw ValidationException.For("resourceType", "Loại tài nguyên không hợp lệ.");
        var uomText = AdminService.Required(i.UomText, "uomText", 30);
        if (i.MaterialId is { } m && !await repo.MaterialExistsAsync(me.TenantId, m)) throw ValidationException.For("materialId", "Vật tư không tồn tại.");
        if (i.FuelResourceId is not null || i.FuelPerShift is not null)
        {
            if (i.ResourceType != "EQUIPMENT") throw ValidationException.For("fuelResourceId", "Chỉ máy thi công có định mức nhiên liệu.");
            if (i.FuelResourceId is null || i.FuelPerShift is null or < 0 || decimal.Round(i.FuelPerShift.Value, 6) != i.FuelPerShift)
                throw ValidationException.For("fuelPerShift", "Nhập nhiên liệu và lượng nhiên liệu / ca (≥ 0, tối đa 6 số lẻ).");
            var fuel = await repo.ResourceAsync(me.TenantId, i.FuelResourceId.Value);
            if (fuel is null || fuel.ResourceType != "FUEL" || fuel.Id == id) throw ValidationException.For("fuelResourceId", "Chọn một tài nguyên loại nhiên liệu.");
        }
        var uom = BoqReading.ResolveUnit(uomText, await repo.UomsAsync(me.TenantId));
        return (i with
        {
            ResourceCode = code, ResourceName = AdminService.Required(i.ResourceName, "resourceName", 500), UomText = uomText,
            Grade = AdminService.Optional(i.Grade, "grade", 50), Specification = AdminService.Optional(i.Specification, "specification", 500),
        }, uom?.Id);
    }

    // ============================================================== norm books

    public async Task<PagedResult<NormSetDto>> NormSetsAsync(NormSetQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.LibraryView);
        if (q.SourceType is not null && !NormSources.Contains(q.SourceType)) throw ValidationException.For("sourceType", "Nguồn định mức không hợp lệ.");
        if (q.Status is not (null or "DRAFT" or "PUBLISHED" or "RETIRED")) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        var scope = await authz.GetProjectScopeAsync(Permissions.Estimate.LibraryView);
        var page = await repo.NormSetsAsync(me.TenantId, q, scope, me.UserId);
        var all = await repo.LegalDocsAsync(me.TenantId);
        return new PagedResult<NormSetDto>(page.Items.Select(r => NormSetDto(r, all)).ToList(), page.Page, page.PageSize, page.Total);
    }

    private NormSetDto NormSetDto(NormSetRow r, IReadOnlyList<LegalDocRow> legal)
    {
        string? validity = null;
        if (r.LegalDocumentId is { } lid && legal.FirstOrDefault(x => x.Id == lid) is { } d)
            validity = ToDto(d, legal, r.EffectiveFrom ?? clock.Today).Validity;
        return new NormSetDto(r.Id, r.SetCode, r.SetName, r.SourceType, r.LegalDocumentId, r.LegalDocNo, validity, r.VersionLabel, r.Province,
            r.EffectiveFrom, r.EffectiveTo, r.ParentSetId, r.ParentSetCode, r.ProjectId, r.ProjectCode, r.Description, r.Status, r.LegalOverrideReason,
            r.PublishedAt, r.PublishedByName, r.Norms, r.Components, NormSetEditable(r.SourceType, r.Status), r.RowVersion, r.CreatedAt);
    }

    public async Task<NormSetDto> NormSetAsync(long id) => NormSetDto(await NormSetRowAsync(id, Permissions.Estimate.LibraryView), await repo.LegalDocsAsync(me.TenantId));

    private async Task<NormSetRow> NormSetRowAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var s = await repo.NormSetAsync(me.TenantId, id) ?? throw new NotFoundException("Bộ định mức", id);
        if (s.ProjectId is { } p) await authz.EnsureProjectAccessAsync(p, permission);
        return s;
    }

    /// <summary>
    /// A new book (draft). With <c>CopyFromSetId</c> it is made from another book (any source): its norms and components are copied, each norm keeping
    /// SourceNormId, so the inherited book can be adjusted while the original stays untouched and comparable.
    /// </summary>
    public async Task<NormSetDto> CreateNormSetAsync(NormSetInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.LibraryManage);
        var clean = await CleanNormSetAsync(input, null);
        NormSetRow? parent = null;
        if (input.CopyFromSetId is { } from)
        {
            parent = await NormSetRowAsync(from, Permissions.Estimate.LibraryView);
            if (IsOfficial(clean.SourceType) && !IsOfficial(parent.SourceType))
                throw ValidationException.For("copyFromSetId", "Bộ Nhà nước / địa phương chỉ được tạo từ bộ Nhà nước / địa phương (văn bản sửa đổi).");
        }
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertNormSetAsync(me.TenantId, clean with { CopyFromSetId = parent?.Id }, me.UserId);
            var copied = parent is null ? 0 : await repo.CopyNormsAsync(parent.Id, newId, me.UserId);
            await audit.WriteAsync("CREATE", "est.NormSet", newId, null, new { clean, copiedFrom = parent?.SetCode, copied });
            return newId;
        });
        return await NormSetAsync(id);
    }

    public async Task<NormSetDto> UpdateNormSetAsync(long id, NormSetInput input)
    {
        var before = await NormSetRowAsync(id, Permissions.Estimate.LibraryManage);
        if (IsOfficial(before.SourceType) && before.Status != "DRAFT")
            throw new BusinessRuleException("NORM_SET_READ_ONLY", "Bộ định mức Nhà nước / địa phương đã phát hành là chỉ đọc.");
        if (before.Status == "RETIRED") throw new BusinessRuleException("NORM_SET_READ_ONLY", "Bộ định mức đã ngừng áp dụng là chỉ đọc.");
        if (input.SourceType != before.SourceType || input.ProjectId != before.ProjectId)
            throw ValidationException.For("sourceType", "Không đổi nguồn / dự án của bộ định mức đã tạo.");
        var rv = PartnerService.ParseRowVersion(input.RowVersion);
        var clean = await CleanNormSetAsync(input, id);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateNormSetAsync(id, clean, rv, me.UserId))
                throw new ConflictException("Bộ định mức đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE", "est.NormSet", id, before, clean);
        });
        return await NormSetAsync(id);
    }

    public async Task<NormSetDto> PublishNormSetAsync(long id, LibraryPublishInput input)
    {
        var s = await NormSetRowAsync(id, Permissions.Estimate.LibraryManage);
        if (s.Status != "DRAFT") throw new BusinessRuleException("INVALID_STATUS", "Chỉ phát hành bộ định mức đang nháp.");
        if (s.Norms == 0) throw new BusinessRuleException("NORM_SET_EMPTY", "Bộ định mức chưa có mã hiệu nào.");
        var rv = PartnerService.ParseRowVersion(input.RowVersion);
        var reason = await CheckPublishLegalAsync(s.LegalDocumentId, s.EffectiveFrom, IsOfficial(s.SourceType), input.LegalOverrideReason);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetNormSetStatusAsync(id, "PUBLISHED", rv, reason, me.UserId))
                throw new ConflictException("Bộ định mức đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("PUBLISH", "est.NormSet", id, new { s.Status }, new { Status = "PUBLISHED", legalOverrideReason = reason, s.Norms });
        });
        return await NormSetAsync(id);
    }

    public async Task<NormSetDto> RetireNormSetAsync(long id, LibraryPublishInput input)
    {
        var s = await NormSetRowAsync(id, Permissions.Estimate.LibraryManage);
        if (s.Status != "PUBLISHED") throw new BusinessRuleException("INVALID_STATUS", "Chỉ ngừng áp dụng bộ định mức đã phát hành.");
        var rv = PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetNormSetStatusAsync(id, "RETIRED", rv, s.LegalOverrideReason, me.UserId))
                throw new ConflictException("Bộ định mức đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("RETIRE", "est.NormSet", id, new { s.Status }, new { Status = "RETIRED" });
        });
        return await NormSetAsync(id);
    }

    /// <summary>Deletes a draft book and its norms. Refused when another book was made from it or its norms are the source of other norms.</summary>
    public async Task DeleteNormSetAsync(long id)
    {
        var s = await NormSetRowAsync(id, Permissions.Estimate.LibraryManage);
        if (s.Status != "DRAFT") throw new BusinessRuleException("INVALID_STATUS", "Chỉ xóa bộ định mức đang nháp – bộ đã phát hành thì ngừng áp dụng.");
        if (await repo.HasChildSetsAsync(id) || await repo.NormsReferencedOutsideAsync(id))
            throw new BusinessRuleException("NORM_SET_IN_USE", "Đã có bộ định mức khác kế thừa từ bộ này – không xóa được.");
        await db.InTransactionAsync(async () =>
        {
            await repo.DeleteNormSetAsync(id, me.UserId);
            await audit.WriteAsync("DELETE", "est.NormSet", id, s, null);
        });
    }

    private async Task<NormSetInput> CleanNormSetAsync(NormSetInput i, long? id)
    {
        var code = AdminService.Required(i.SetCode, "setCode", 50);
        if (await repo.NormSetCodeTakenAsync(me.TenantId, code, id)) throw ValidationException.For("setCode", "Mã bộ định mức đã có.");
        if (!NormSources.Contains(i.SourceType ?? "")) throw ValidationException.For("sourceType", "Nguồn định mức không hợp lệ.");
        if (i.SourceType == "PROJECT")
        {
            if (i.ProjectId is null) throw ValidationException.For("projectId", "Định mức dự án phải gắn với một dự án.");
            await authz.EnsureProjectAccessAsync(i.ProjectId.Value, Permissions.Estimate.LibraryManage);
        }
        else if (i.ProjectId is not null) throw ValidationException.For("projectId", "Chỉ định mức dự án mới gắn dự án.");
        if (i.EffectiveFrom is { } f && i.EffectiveTo is { } t && t < f) throw ValidationException.For("effectiveTo", "Ngày hết hiệu lực phải sau ngày hiệu lực.");
        if (i.LegalDocumentId is { } lid && (await repo.LegalDocsAsync(me.TenantId)).All(x => x.Id != lid))
            throw ValidationException.For("legalDocumentId", "Văn bản pháp lý không tồn tại.");
        return i with
        {
            SetCode = code, SetName = AdminService.Required(i.SetName, "setName", 255), VersionLabel = AdminService.Optional(i.VersionLabel, "versionLabel", 50),
            Province = AdminService.Optional(i.Province, "province", 100), Description = AdminService.Optional(i.Description, "description", 2000),
        };
    }

    // ------------------------------------------------------------------ norms

    public async Task<PagedResult<NormListItem>> NormsAsync(long setId, NormQuery q)
    {
        await NormSetRowAsync(setId, Permissions.Estimate.LibraryView);
        return await repo.NormsAsync(setId, q);
    }

    public async Task<IReadOnlyList<string>> ChaptersAsync(long setId)
    {
        await NormSetRowAsync(setId, Permissions.Estimate.LibraryView);
        return await repo.ChaptersAsync(setId);
    }

    public async Task<NormDto> NormAsync(long normId)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.LibraryView);
        var n = await repo.NormAsync(normId) ?? throw new NotFoundException("Định mức", normId);
        var s = await NormSetRowAsync(n.NormSetId, Permissions.Estimate.LibraryView);
        return n with { Editable = NormSetEditable(s.SourceType, s.Status) };
    }

    private async Task<NormSetRow> EditableSetAsync(long setId)
    {
        var s = await NormSetRowAsync(setId, Permissions.Estimate.LibraryManage);
        if (!NormSetEditable(s.SourceType, s.Status))
            throw new BusinessRuleException("NORM_SET_READ_ONLY", s.Status == "RETIRED"
                ? "Bộ định mức đã ngừng áp dụng là chỉ đọc."
                : "Bộ định mức Nhà nước / địa phương đã phát hành là chỉ đọc – tạo bộ doanh nghiệp kế thừa để điều chỉnh.");
        return s;
    }

    public async Task<NormDto> CreateNormAsync(long setId, NormInput input)
    {
        var s = await EditableSetAsync(setId);
        var (clean, uomId) = await CleanNormAsync(setId, input, null);
        var id = await db.InTransactionAsync(async () =>
        {
            var normId = await repo.InsertNormAsync(setId, clean, uomId, LibrarySearch.Key(clean.NormCode, clean.WorkName, clean.Chapter), me.UserId);
            await repo.ReplaceComponentsAsync(normId, clean.Components!);
            await audit.WriteAsync("CREATE_NORM", "est.NormSet", setId, null, new { normId, s.SetCode, clean });
            return normId;
        });
        return await NormAsync(id);
    }

    public async Task<NormDto> UpdateNormAsync(long normId, NormInput input)
    {
        var before = await NormAsync(normId);
        var s = await EditableSetAsync(before.NormSetId);
        var (clean, uomId) = await CleanNormAsync(before.NormSetId, input, normId);
        await db.InTransactionAsync(async () =>
        {
            await repo.UpdateNormAsync(normId, clean, uomId, LibrarySearch.Key(clean.NormCode, clean.WorkName, clean.Chapter), me.UserId);
            await repo.ReplaceComponentsAsync(normId, clean.Components!);
            await audit.WriteAsync("UPDATE_NORM", "est.NormSet", before.NormSetId, before, new { normId, s.SetCode, s.Status, clean });
        });
        return await NormAsync(normId);
    }

    public async Task DeleteNormAsync(long normId)
    {
        var before = await NormAsync(normId);
        await EditableSetAsync(before.NormSetId);
        if (await repo.NormReferencedAsync(normId))
            throw new BusinessRuleException("NORM_IN_USE", "Định mức là nguồn của định mức trong bộ khác (kế thừa) – không xóa được.");
        await db.InTransactionAsync(async () =>
        {
            await repo.DeleteNormAsync(normId);
            await audit.WriteAsync("DELETE_NORM", "est.NormSet", before.NormSetId, before, null);
        });
    }

    private async Task<(NormInput, long?)> CleanNormAsync(long setId, NormInput i, long? normId)
    {
        var code = AdminService.Required(i.NormCode, "normCode", 50);
        if (await repo.NormIdByCodeAsync(setId, code) is { } other && other != normId) throw ValidationException.For("normCode", "Mã hiệu đã có trong bộ định mức.");
        var uomText = AdminService.Required(i.UomText, "uomText", 30);
        var comps = i.Components ?? [];
        if (comps.Count > MaxComponents) throw ValidationException.For("components", $"Tối đa {MaxComponents} thành phần hao phí.");
        for (var k = 0; k < comps.Count; k++)
        {
            var c = comps[k];
            if (!ComponentTypes.Contains(c.ComponentType ?? "")) throw ValidationException.For($"components[{k}].componentType", "Loại hao phí là VL, NC hoặc M.");
            if (c.Consumption < 0 || decimal.Round(c.Consumption, 6) != c.Consumption || c.Consumption > 9_999_999_999_999m)
                throw ValidationException.For($"components[{k}].consumption", "Hao phí ≥ 0, tối đa 6 chữ số thập phân.");
            if (comps.Take(k).Any(x => x.ResourceId == c.ResourceId)) throw ValidationException.For($"components[{k}].resourceId", "Tài nguyên bị lặp trong định mức.");
            // D4-01: the wastage rate is the company's, for a material only (labour and machine shifts have no material loss)
            if (c.WastagePct is { } w)
            {
                if (c.ComponentType != "MATERIAL")
                    throw ValidationException.For($"components[{k}].wastagePct", "Tỷ lệ hao hụt chỉ khai báo cho hao phí vật liệu.");
                if (w < 0 || w > 100 || decimal.Round(w, 4) != w)
                    throw ValidationException.For($"components[{k}].wastagePct", "Tỷ lệ hao hụt từ 0 đến 100%, tối đa 4 chữ số thập phân.");
            }
            if (c.Note is { Length: > 255 }) throw ValidationException.For($"components[{k}].note", "Tối đa 255 ký tự.");
        }
        var ids = comps.Select(c => c.ResourceId).Distinct().ToList();
        if (await repo.CountResourcesAsync(me.TenantId, ids) != ids.Count) throw ValidationException.For("components", "Có tài nguyên không tồn tại.");
        var uom = BoqReading.ResolveUnit(uomText, await repo.UomsAsync(me.TenantId));
        return (i with
        {
            NormCode = code, WorkName = AdminService.Required(i.WorkName, "workName", 1000), UomText = uomText,
            Chapter = AdminService.Optional(i.Chapter, "chapter", 255), WorkContent = AdminService.Optional(i.WorkContent, "workContent", 4000),
            TechNote = AdminService.Optional(i.TechNote, "techNote", 2000), Components = comps.Select(c => c with { Note = c.Note?.Trim() }).ToList(),
        }, uom?.Id);
    }

    // ------------------------------------------------------------------ search & compare

    /// <summary>
    /// Norm lookup: by code prefix (AB.111…), by name (accent-free, every word), and approximately (trigram similarity, tolerant of typos) when the exact
    /// search finds fewer than <paramref name="limit"/>. Published books by default; drafts only on request. Project books follow the project scope.
    /// </summary>
    public async Task<IReadOnlyList<NormHit>> SearchNormsAsync(string? q, IReadOnlyList<long>? setIds, bool includeDraft, int limit = 50)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.LibraryView);
        limit = Math.Clamp(limit, 1, 200);
        var text = q?.Trim() ?? "";
        if (text.Length == 0) return [];
        if (text.Length > 200) throw ValidationException.For("q", "Tối đa 200 ký tự.");
        if (setIds is { Count: > 50 }) throw ValidationException.For("setIds", "Tối đa 50 bộ định mức.");
        var hits = new List<NormHit>();
        var seen = new HashSet<long>();
        void Add(NormSearchRow r, decimal score, string match) { if (seen.Add(r.NormId)) hits.Add(ToHit(r, score, match)); }
        if (LibrarySearch.LooksLikeCode(text))
            foreach (var r in await repo.SearchNormsAsync(me.TenantId, text, [], setIds, includeDraft, limit))
                Add(r, string.Equals(r.NormCode, text, StringComparison.OrdinalIgnoreCase) ? 1m : 0.95m, "CODE");
        var words = LibrarySearch.Words(text);
        if (hits.Count < limit && words.Count > 0)
            foreach (var r in await repo.SearchNormsAsync(me.TenantId, null, words, setIds, includeDraft, limit))
                Add(r, Math.Max(0.6m, LibrarySearch.Similarity(text, r.WorkName)), "NAME");
        if (hits.Count < limit && BoqReading.Fold(text).Length >= 3)
        {
            // approximate: candidates sharing the first 3 letters of a word (or a 3-letter piece of it), ranked by trigram similarity
            var fragments = words.Where(w => w.Length >= 3).SelectMany(w => new[] { w[..3], w.Length >= 6 ? w[3..6] : w[^3..] }).Distinct().Take(12).ToList();
            if (fragments.Count > 0)
            {
                var candidates = await repo.FuzzyCandidatesAsync(me.TenantId, fragments, setIds, includeDraft, 3000);
                foreach (var (r, score) in candidates.Where(c => !seen.Contains(c.NormId))
                             .Select(c => (c, Score: LibrarySearch.Similarity(text, c.WorkName))).Where(x => x.Score >= 0.45m)
                             .OrderByDescending(x => x.Score).Take(limit - hits.Count).ToList())
                    Add(r, score, "APPROXIMATE");
            }
        }
        var visible = await VisibleSetIdsAsync(hits.Select(h => h.NormSetId).Distinct().ToList());
        return hits.Where(h => visible.Contains(h.NormSetId)).OrderByDescending(h => h.Score).ThenBy(h => h.NormCode).Take(limit).ToList();
    }

    private static NormHit ToHit(NormSearchRow r, decimal score, string match) =>
        new(r.NormId, r.NormSetId, r.SetCode, r.SetName, r.SourceType, r.SetStatus, r.NormCode, r.WorkName, r.UomText, r.Chapter, score, match);

    /// <summary>Project books are visible only within the project scope (other books to every library reader of the tenant).</summary>
    private async Task<HashSet<long>> VisibleSetIdsAsync(IReadOnlyList<long> setIds)
    {
        var visible = new HashSet<long>();
        foreach (var id in setIds)
        {
            var s = await repo.NormSetAsync(me.TenantId, id);
            if (s is null) continue;
            if (s.ProjectId is { } p)
            {
                try { await authz.EnsureProjectAccessAsync(p, Permissions.Estimate.LibraryView); }
                catch (AppException e) when (e is NotFoundException or ForbiddenException) { continue; }
            }
            visible.Add(id);
        }
        return visible;
    }

    /// <summary>The same norm code in every book (Nhà nước, địa phương, doanh nghiệp, dự án) side by side.</summary>
    public async Task<NormCompareResult> CompareNormAsync(string code)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.LibraryView);
        var c = AdminService.Required(code, "code", 50);
        var sides = await repo.NormsByCodeAsync(me.TenantId, c);
        var visible = await VisibleSetIdsAsync(sides.Select(s => s.NormSetId).Distinct().ToList());
        return new NormCompareResult(c, sides.Where(s => visible.Contains(s.NormSetId)).ToList());
    }

    // ------------------------------------------------------------------ norm import

    /// <summary>Reads and checks a norm file without writing anything: counts, resources that would be created, errors with their row.</summary>
    public async Task<ImportPreview> PreviewNormImportAsync(long setId, IncomingFile file, LibraryImportOptions options)
    {
        await EditableSetAsync(setId);
        var plan = await PlanNormImportAsync(setId, file, options);
        return plan.Preview;
    }

    /// <summary>
    /// Imports a norm file into a book in one transaction: a code already in the book has its name, unit and components replaced; new codes are added;
    /// codes not in the file are kept. Any error in the file → nothing is written (the errors come back with their rows).
    /// </summary>
    public async Task<ImportResult> ImportNormsAsync(long setId, IncomingFile file, LibraryImportOptions options)
    {
        var s = await EditableSetAsync(setId);
        var plan = await PlanNormImportAsync(setId, file, options);
        var p = plan.Preview;
        if (p.Errors.Count > 0)
            throw new BusinessRuleException("IMPORT_INVALID", $"Tệp có {p.Errors.Count} lỗi – sửa rồi nhập lại: {LibraryImportReader.Describe(p.Errors)}.");
        if (p.NewResources.Count > 0 && !options.CreateMissingResources)
            throw new BusinessRuleException("IMPORT_MISSING_RESOURCES", $"{p.NewResources.Count} tài nguyên chưa có trong danh mục – bật “tạo tài nguyên mới” hoặc thêm trước.");
        return await db.InTransactionAsync(async () =>
        {
            var created = await CreateResourcesAsync(p.NewResources);
            var keys = plan.Keys;
            foreach (var (k, v) in created) keys[k] = v;
            var uoms = await repo.UomsAsync(me.TenantId);
            var rows = plan.Norms.Select(n => new NormImportRow(n.NormCode, n.WorkName, n.UomText, BoqReading.ResolveUnit(n.UomText, uoms)?.Id, n.Chapter,
                n.WorkContent, LibrarySearch.Key(n.NormCode, n.WorkName, n.Chapter),
                n.Components.Select((c, k) => new NormImportComponent(keys[ResourceLookupKey(c.ResourceCode, c.ResourceName, c.ResourceType, c.UomText)],
                    c.ResourceType, c.Consumption, (k + 1) * 10)).ToList())).ToList();
            await repo.ImportNormsAsync(setId, rows, me.UserId);
            await audit.WriteAsync("IMPORT_NORMS", "est.NormSet", setId, null,
                new { s.SetCode, file = file.FileName, p.Norms, p.Components, p.NewNorms, p.ReplacedNorms, createdResources = created.Count });
            return new ImportResult(p.Norms, p.Components, 0, created.Count, p.NewNorms, p.ReplacedNorms);
        });
    }

    private sealed record NormPlan(ImportPreview Preview, List<LibraryImportReader.ParsedNorm> Norms, Dictionary<string, long> Keys);

    private async Task<NormPlan> PlanNormImportAsync(long setId, IncomingFile file, LibraryImportOptions options)
    {
        var rows = ReadFile(file, options.SheetName);
        var head = rows.Take(30).ToList();
        var cols = LibraryImportReader.FindNormColumns(head)
            ?? throw ValidationException.For("file", "Không tìm thấy dòng tiêu đề: cần các cột Mã hiệu, Tên công tác, Tên tài nguyên (thành phần hao phí), Hao phí – dùng tệp mẫu.");
        var (norms, errors) = LibraryImportReader.ReadNorms(rows, cols);
        if (norms.Count > MaxImportNorms) errors.Insert(0, new ImportIssue(0, $"Tối đa {MaxImportNorms:N0} mã hiệu một lần nhập."));
        foreach (var n in norms)
        {
            if (n.Components.Count > MaxComponents) errors.Add(new ImportIssue(n.Row, $"Mã hiệu {n.NormCode}: quá {MaxComponents} thành phần hao phí."));
            foreach (var dup in n.Components.GroupBy(c => ResourceLookupKey(c.ResourceCode, c.ResourceName, c.ResourceType, c.UomText)).Where(g => g.Count() > 1))
                errors.Add(new ImportIssue(dup.Skip(1).First().Row, $"Mã hiệu {n.NormCode}: tài nguyên “{dup.First().ResourceName}” lặp lại."));
        }
        var (keys, newResources, existing, resourceErrors) = await MatchResourcesAsync(
            norms.SelectMany(n => n.Components).Select(c => (c.Row, c.ResourceCode, c.ResourceName, (string?)c.ResourceType, (string?)c.UomText)));
        errors.AddRange(resourceErrors);
        var codes = await repo.NormCodesAsync(setId);
        var replaced = norms.Count(n => codes.ContainsKey(n.NormCode));
        var notes = new List<string>();
        if (norms.Any(n => n.Components.Count == 0)) notes.Add($"{norms.Count(n => n.Components.Count == 0)} mã hiệu không có thành phần hao phí.");
        if (replaced > 0) notes.Add($"{replaced} mã hiệu đã có trong bộ sẽ được thay bằng nội dung trong tệp.");
        var preview = new ImportPreview(file.FileName, rows.Count, norms.Count, norms.Sum(n => n.Components.Count), 0, norms.Count - replaced, replaced,
            existing, newResources, errors.OrderBy(e => e.Row).Take(500).ToList(), notes);
        return new NormPlan(preview, norms, keys);
    }

    private List<IReadOnlyList<string>> ReadFile(IncomingFile file, string? sheetName)
    {
        if (file.Length <= 0) throw ValidationException.For("file", "Tệp rỗng.");
        if (file.Length > MaxImportBytes) throw ValidationException.For("file", $"Tệp tối đa {MaxImportBytes / 1024 / 1024} MB.");
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (ext is not (".xlsx" or ".csv")) throw ValidationException.For("file", "Chỉ nhận tệp .xlsx hoặc .csv.");
        try
        {
            using var stream = file.Open();
            return sheets.StreamRows(stream, file.FileName, sheetName, LibraryImportReader.MaxRows).ToList();
        }
        catch (Exception e) when (e is not AppException)
        {
            throw ValidationException.For("file", "Không đọc được tệp – kiểm tra định dạng .xlsx / .csv.");
        }
    }

    /// <summary>The key a parsed resource is matched by: its code when the file has one, else type + name + unit.</summary>
    private static string ResourceLookupKey(string? code, string name, string? type, string? uom) =>
        code is { Length: > 0 } ? "C|" + code.ToUpperInvariant() : "N|" + LibraryImportReader.MatchKey(name, type ?? "", uom ?? "");

    /// <summary>
    /// Matches the resources of a file to the catalogue: by code; without a code by type + name + unit. A code that exists with another type is an error
    /// (the file and the catalogue disagree). Unknown resources are listed as new (created on import when allowed).
    /// </summary>
    private async Task<(Dictionary<string, long> Keys, List<ImportResource> New, int Existing, List<ImportIssue> Errors)> MatchResourcesAsync(
        IEnumerable<(int Row, string? Code, string Name, string? Type, string? Uom)> items)
    {
        var catalogue = await repo.ResourceKeysAsync(me.TenantId);
        var byCode = catalogue.ToDictionary(r => r.ResourceCode.ToUpperInvariant());
        var byName = catalogue.GroupBy(r => LibraryImportReader.MatchKey(r.ResourceName, r.ResourceType, r.UomText)).ToDictionary(g => g.Key, g => g.First());
        var keys = new Dictionary<string, long>();
        var news = new Dictionary<string, ImportResource>();
        var errors = new List<ImportIssue>();
        var existing = new HashSet<long>();
        foreach (var (row, code, name, type, uom) in items)
        {
            var key = ResourceLookupKey(code, name, type, uom);
            if (keys.ContainsKey(key) || news.ContainsKey(key)) continue;
            if (code is { Length: > 0 })
            {
                if (byCode.TryGetValue(code.ToUpperInvariant(), out var r))
                {
                    if (type is not null && !TypeCompatible(r.ResourceType, type))
                    { errors.Add(new ImportIssue(row, $"Tài nguyên {code}: trong danh mục là loại {r.ResourceType}, trong tệp là {type}.")); continue; }
                    keys[key] = r.Id; existing.Add(r.Id); continue;
                }
            }
            else if (type is not null && uom is not null && byName.TryGetValue(LibraryImportReader.MatchKey(name, type, uom), out var r))
            { keys[key] = r.Id; existing.Add(r.Id); continue; }
            if (type is null || uom is null)
            { errors.Add(new ImportIssue(row, $"“{name}”: chưa có trong danh mục tài nguyên – cần loại và đơn vị để tạo mới.")); continue; }
            news[key] = new ImportResource(code, name, type, uom);
        }
        return (keys, news.Values.ToList(), existing.Count, errors);
    }

    /// <summary>A catalogue resource fits a file line: same type, or a fuel / supply / other resource listed as a material (VL) component.</summary>
    private static bool TypeCompatible(string catalogueType, string fileType) =>
        catalogueType == fileType || fileType == "MATERIAL" && catalogueType is "FUEL" or "SUPPLY" or "OTHER";

    /// <summary>Creates the new resources of an import (codes from the file, else generated by type: VL000001…). Returns lookup key → id.</summary>
    private async Task<Dictionary<string, long>> CreateResourcesAsync(IReadOnlyList<ImportResource> items)
    {
        var result = new Dictionary<string, long>();
        if (items.Count == 0) return result;
        var uoms = await repo.UomsAsync(me.TenantId);
        var counters = new Dictionary<string, int>();
        var fileCodes = items.Where(r => r.Code is not null).Select(r => r.Code!.ToUpperInvariant()).ToHashSet();
        var rows = new List<NewResourceRow>();
        var keyOf = new Dictionary<string, string>();
        foreach (var r in items)
        {
            var code = r.Code;
            if (code is null)
            {
                // above the highest number already used with this prefix, so a generated code never collides with the catalogue
                var prefix = LibraryImportReader.CodePrefix(r.ResourceType);
                if (!counters.TryGetValue(prefix, out var n)) n = await repo.MaxCodeNumberAsync(me.TenantId, prefix);
                do { n++; code = $"{prefix}{n:000000}"; } while (fileCodes.Contains(code));
                counters[prefix] = n;
            }
            keyOf[code.ToUpperInvariant()] = ResourceLookupKey(r.Code, r.Name, r.ResourceType, r.UomText);
            rows.Add(new NewResourceRow(code, LibraryImportReader.Truncate(r.Name, 500), r.ResourceType, r.UomText, BoqReading.ResolveUnit(r.UomText, uoms)?.Id,
                LibrarySearch.Key(code, r.Name)));
        }
        var ids = await repo.InsertResourcesAsync(me.TenantId, rows, me.UserId);
        foreach (var (code, id) in ids) result[keyOf[code.ToUpperInvariant()]] = id;
        await audit.WriteAsync("IMPORT_CREATE", "est.Resource", 0, null, new { count = rows.Count, codes = rows.Take(50).Select(r => r.ResourceCode) });
        return result;
    }

    /// <summary>Column headers of the import templates (an empty file to fill – never sample data).</summary>
    public async Task<IReadOnlyList<string>> TemplateHeadersAsync(string kind)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.LibraryView);
        return kind switch
        {
            "norms" => ["Chương", "Mã hiệu", "Tên công tác", "Đơn vị", "Thành phần công việc", "Loại", "Mã tài nguyên", "Tên tài nguyên", "Đơn vị tài nguyên", "Hao phí"],
            "prices" => ["Mã tài nguyên", "Tên tài nguyên", "Đơn vị", "Loại", "Đơn giá", "Thuế GTGT %", "Ghi chú"],
            _ => throw ValidationException.For("kind", "Mẫu không hợp lệ."),
        };
    }

    // ============================================================== price books

    public async Task<PagedResult<PriceSetDto>> PriceSetsAsync(PriceSetQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.LibraryView);
        if (q.SourceType is not null && !PriceSources.Contains(q.SourceType)) throw ValidationException.For("sourceType", "Loại bộ giá không hợp lệ.");
        if (q.Status is not (null or "DRAFT" or "PUBLISHED" or "ARCHIVED")) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        var scope = await authz.GetProjectScopeAsync(Permissions.Estimate.LibraryView);
        var page = await repo.PriceSetsAsync(me.TenantId, q, scope, me.UserId);
        var legal = await repo.LegalDocsAsync(me.TenantId);
        return new PagedResult<PriceSetDto>(page.Items.Select(r => PriceSetDto(r, legal)).ToList(), page.Page, page.PageSize, page.Total);
    }

    private PriceSetDto PriceSetDto(PriceSetRow r, IReadOnlyList<LegalDocRow> legal)
    {
        string? validity = null;
        if (r.LegalDocumentId is { } lid && legal.FirstOrDefault(x => x.Id == lid) is { } d)
            validity = ToDto(d, legal, r.PeriodFrom ?? r.PublishedDate ?? clock.Today).Validity;
        return new PriceSetDto(r.Id, r.SetCode, r.SetName, r.SourceType, r.Province, r.Area, r.PeriodFrom, r.PeriodTo, r.PublishedDate, r.LegalDocumentId,
            r.LegalDocNo, validity, r.ProjectId, r.ProjectCode, r.PartnerId, r.PartnerName, r.CurrencyCode, r.Description, r.Status, r.LegalOverrideReason,
            r.PublishedAt, r.PublishedByName, r.Prices, r.Status == "DRAFT", r.RowVersion, r.CreatedAt);
    }

    public async Task<PriceSetDto> PriceSetAsync(long id) => PriceSetDto(await PriceSetRowAsync(id, Permissions.Estimate.LibraryView), await repo.LegalDocsAsync(me.TenantId));

    private async Task<PriceSetRow> PriceSetRowAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var s = await repo.PriceSetAsync(me.TenantId, id) ?? throw new NotFoundException("Bộ giá", id);
        if (s.ProjectId is { } p) await authz.EnsureProjectAccessAsync(p, permission);
        return s;
    }

    private async Task<PriceSetRow> DraftPriceSetAsync(long id)
    {
        var s = await PriceSetRowAsync(id, Permissions.Estimate.LibraryManage);
        if (s.Status != "DRAFT") throw new BusinessRuleException("PRICE_SET_READ_ONLY", "Bộ giá đã phát hành là chỉ đọc – tạo bộ giá mới (sao chép) để điều chỉnh.");
        return s;
    }

    public async Task<PriceSetDto> CreatePriceSetAsync(PriceSetInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.LibraryManage);
        var (clean, currencyId) = await CleanPriceSetAsync(input, null);
        PriceSetRow? from = null;
        if (input.CopyFromSetId is { } f)
        {
            from = await PriceSetRowAsync(f, Permissions.Estimate.LibraryView);
            if (from.CurrencyId != currencyId) throw ValidationException.For("copyFromSetId", "Bộ giá nguồn khác loại tiền.");
        }
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertPriceSetAsync(me.TenantId, clean, currencyId, me.UserId);
            var copied = from is null ? 0 : await repo.CopyPricesAsync(from.Id, newId, me.UserId);
            await audit.WriteAsync("CREATE", "est.PriceSet", newId, null, new { clean, copiedFrom = from?.SetCode, copied });
            return newId;
        });
        return await PriceSetAsync(id);
    }

    public async Task<PriceSetDto> UpdatePriceSetAsync(long id, PriceSetInput input)
    {
        var before = await DraftPriceSetAsync(id);
        if (input.SourceType != before.SourceType || input.ProjectId != before.ProjectId)
            throw ValidationException.For("sourceType", "Không đổi loại / dự án của bộ giá đã tạo.");
        var rv = PartnerService.ParseRowVersion(input.RowVersion);
        var (clean, currencyId) = await CleanPriceSetAsync(input, id);
        if (currencyId != before.CurrencyId) throw ValidationException.For("currencyCode", "Không đổi loại tiền của bộ giá đã tạo.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdatePriceSetAsync(id, clean, rv, me.UserId))
                throw new ConflictException("Bộ giá đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE", "est.PriceSet", id, before, clean);
        });
        return await PriceSetAsync(id);
    }

    public async Task<PriceSetDto> PublishPriceSetAsync(long id, LibraryPublishInput input)
    {
        var s = await DraftPriceSetAsync(id);
        if (s.Prices == 0) throw new BusinessRuleException("PRICE_SET_EMPTY", "Bộ giá chưa có đơn giá nào.");
        // D4-01: a machine / labour price computed from the company's figures must still match them and the fuel / labour prices it uses
        var stale = await PriceBuildUpService.StaleAsync(buildUps, id);
        if (stale.Count > 0)
            throw new BusinessRuleException("PRICE_BUILDUP_STALE",
                $"Giá ca máy / nhân công chưa khớp số liệu tính giá – bấm “Tính lại” trước khi phát hành: {string.Join("; ", stale.Take(10))}.");
        var rv = PartnerService.ParseRowVersion(input.RowVersion);
        var reason = await CheckPublishLegalAsync(s.LegalDocumentId, s.PeriodFrom ?? s.PublishedDate, s.SourceType == "GOV_PUBLISHED", input.LegalOverrideReason);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetPriceSetStatusAsync(id, "PUBLISHED", rv, reason, me.UserId))
                throw new ConflictException("Bộ giá đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("PUBLISH", "est.PriceSet", id, new { s.Status }, new { Status = "PUBLISHED", legalOverrideReason = reason, s.Prices });
        });
        return await PriceSetAsync(id);
    }

    public async Task<PriceSetDto> ArchivePriceSetAsync(long id, LibraryPublishInput input)
    {
        var s = await PriceSetRowAsync(id, Permissions.Estimate.LibraryManage);
        if (s.Status != "PUBLISHED") throw new BusinessRuleException("INVALID_STATUS", "Chỉ lưu trữ bộ giá đã phát hành.");
        var rv = PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetPriceSetStatusAsync(id, "ARCHIVED", rv, s.LegalOverrideReason, me.UserId))
                throw new ConflictException("Bộ giá đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("ARCHIVE", "est.PriceSet", id, new { s.Status }, new { Status = "ARCHIVED" });
        });
        return await PriceSetAsync(id);
    }

    public async Task DeletePriceSetAsync(long id)
    {
        var s = await DraftPriceSetAsync(id);
        await db.InTransactionAsync(async () =>
        {
            await repo.DeletePriceSetAsync(id, me.UserId);
            await audit.WriteAsync("DELETE", "est.PriceSet", id, s, null);
        });
    }

    private async Task<(PriceSetInput, long)> CleanPriceSetAsync(PriceSetInput i, long? id)
    {
        var code = AdminService.Required(i.SetCode, "setCode", 50);
        if (await repo.PriceSetCodeTakenAsync(me.TenantId, code, id)) throw ValidationException.For("setCode", "Mã bộ giá đã có.");
        if (!PriceSources.Contains(i.SourceType ?? "")) throw ValidationException.For("sourceType", "Loại bộ giá không hợp lệ.");
        if (i.SourceType == "PROJECT_INTERNAL")
        {
            if (i.ProjectId is null) throw ValidationException.For("projectId", "Giá nội bộ dự án phải gắn với một dự án.");
            await authz.EnsureProjectAccessAsync(i.ProjectId.Value, Permissions.Estimate.LibraryManage);
        }
        else if (i.ProjectId is not null) throw ValidationException.For("projectId", "Chỉ giá nội bộ dự án mới gắn dự án.");
        if (i.PartnerId is { } partner)
        {
            if (i.SourceType != "SUPPLIER_QUOTE") throw ValidationException.For("partnerId", "Chỉ bộ giá báo giá nhà cung cấp mới gắn nhà cung cấp.");
            if (!await repo.PartnerExistsAsync(me.TenantId, partner)) throw ValidationException.For("partnerId", "Nhà cung cấp không tồn tại.");
        }
        if (i.PeriodFrom is { } f && i.PeriodTo is { } t && t < f) throw ValidationException.For("periodTo", "Kỳ áp dụng: ngày kết thúc phải sau ngày bắt đầu.");
        if (i.LegalDocumentId is { } lid && (await repo.LegalDocsAsync(me.TenantId)).All(x => x.Id != lid))
            throw ValidationException.For("legalDocumentId", "Văn bản pháp lý không tồn tại.");
        var currencyId = await repo.CurrencyIdAsync((i.CurrencyCode ?? "VND").Trim().ToUpperInvariant()) ?? throw ValidationException.For("currencyCode", "Tiền tệ không hợp lệ.");
        return (i with
        {
            SetCode = code, SetName = AdminService.Required(i.SetName, "setName", 255), Province = AdminService.Optional(i.Province, "province", 100),
            Area = AdminService.Optional(i.Area, "area", 100), Description = AdminService.Optional(i.Description, "description", 2000),
        }, currencyId);
    }

    public async Task<PagedResult<ResourcePriceDto>> PricesAsync(long setId, PriceQuery q)
    {
        await PriceSetRowAsync(setId, Permissions.Estimate.LibraryView);
        if (q.ResourceType is not null && !ResourceTypes.Contains(q.ResourceType)) throw ValidationException.For("resourceType", "Loại tài nguyên không hợp lệ.");
        return await repo.PricesAsync(setId, q);
    }

    /// <summary>Adds / changes / removes prices of a draft book in one transaction (at most 10 000 lines).</summary>
    public async Task<PriceBatchResult> SavePricesAsync(long setId, PriceBatchInput input)
    {
        var s = await DraftPriceSetAsync(setId);
        var ups = input.Upserts ?? [];
        var dels = (input.Deletes ?? []).Distinct().ToList();
        if (ups.Count + dels.Count == 0) throw ValidationException.For("upserts", "Không có thay đổi.");
        if (ups.Count > MaxPriceBatch || dels.Count > MaxPriceBatch) throw ValidationException.For("upserts", $"Tối đa {MaxPriceBatch:N0} dòng một lần lưu.");
        for (var k = 0; k < ups.Count; k++)
        {
            var u = ups[k];
            if (u.UnitPrice < 0 || decimal.Round(u.UnitPrice, 4) != u.UnitPrice || u.UnitPrice > 999_999_999_999_999m)
                throw ValidationException.For($"upserts[{k}].unitPrice", "Đơn giá ≥ 0, tối đa 4 chữ số thập phân.");
            if (u.VatPct is < 0 or > 100) throw ValidationException.For($"upserts[{k}].vatPct", "Thuế GTGT từ 0 đến 100%.");
            if (u.Note is { Length: > 255 }) throw ValidationException.For($"upserts[{k}].note", "Tối đa 255 ký tự.");
        }
        if (ups.GroupBy(u => u.ResourceId).Any(g => g.Count() > 1)) throw ValidationException.For("upserts", "Một tài nguyên xuất hiện hai lần.");
        var ids = ups.Select(u => u.ResourceId).Distinct().ToList();
        if (await repo.CountResourcesAsync(me.TenantId, ids) != ids.Count) throw ValidationException.For("upserts", "Có tài nguyên không tồn tại.");
        return await db.InTransactionAsync(async () =>
        {
            var saved = ups.Count == 0 ? 0 : await repo.UpsertPricesAsync(setId, ups.Select(u => u with { Note = u.Note?.Trim() }).ToList(), me.UserId);
            var deleted = dels.Count == 0 ? 0 : await repo.DeletePricesAsync(setId, dels);
            await audit.WriteAsync("SAVE_PRICES", "est.PriceSet", setId, null, new { s.SetCode, saved, deleted, sample = ups.Take(20) });
            return new PriceBatchResult(saved, deleted, await repo.PriceCountAsync(setId));
        });
    }

    /// <summary>
    /// Fills a draft supplier-quote / market book from the purchase price history (mat.PriceHistory) of the materials linked to resources: the latest
    /// price of each, same unit and currency, within the dates (and supplier) given. No price is typed by hand.
    /// </summary>
    public async Task<PriceBatchResult> PricesFromHistoryAsync(long setId, PriceHistoryInput input)
    {
        var s = await DraftPriceSetAsync(setId);
        if (s.SourceType is not ("SUPPLIER_QUOTE" or "MARKET_SURVEY" or "ENTERPRISE_PLANNED" or "PROJECT_INTERNAL"))
            throw new BusinessRuleException("INVALID_SOURCE", "Giá công bố của Nhà nước chỉ nhập từ tệp công bố, không lấy từ lịch sử mua hàng.");
        if (input.From is { } f && input.To is { } t && t < f) throw ValidationException.For("to", "Ngày kết thúc phải sau ngày bắt đầu.");
        var partner = input.PartnerId ?? s.PartnerId;
        if (partner is { } p && !await repo.PartnerExistsAsync(me.TenantId, p)) throw ValidationException.For("partnerId", "Nhà cung cấp không tồn tại.");
        return await db.InTransactionAsync(async () =>
        {
            var n = await repo.PricesFromHistoryAsync(me.TenantId, setId, s.CurrencyId, input with { PartnerId = partner }, me.UserId);
            await audit.WriteAsync("PRICES_FROM_HISTORY", "est.PriceSet", setId, null, new { s.SetCode, input, partner, saved = n });
            return new PriceBatchResult(n, 0, await repo.PriceCountAsync(setId));
        });
    }

    public async Task<PriceCompareResult> ComparePricesAsync(long setA, long setB)
    {
        var a = await PriceSetRowAsync(setA, Permissions.Estimate.LibraryView);
        var b = await PriceSetRowAsync(setB, Permissions.Estimate.LibraryView);
        var rows = await repo.ComparePricesAsync(setA, setB);
        return new PriceCompareResult(a.Id, a.SetCode, b.Id, b.SetCode, rows.Count(r => r.PriceA is not null && r.PriceA == r.PriceB),
            rows.Count(r => r.PriceA is not null && r.PriceB is not null && r.PriceA != r.PriceB), rows.Count(r => r.PriceB is null),
            rows.Count(r => r.PriceA is null), rows);
    }

    // ------------------------------------------------------------------ price import

    public async Task<ImportPreview> PreviewPriceImportAsync(long setId, IncomingFile file, LibraryImportOptions options)
    {
        await DraftPriceSetAsync(setId);
        return (await PlanPriceImportAsync(file, options)).Preview;
    }

    public async Task<ImportResult> ImportPricesAsync(long setId, IncomingFile file, LibraryImportOptions options)
    {
        var s = await DraftPriceSetAsync(setId);
        var plan = await PlanPriceImportAsync(file, options);
        var p = plan.Preview;
        if (p.Errors.Count > 0)
            throw new BusinessRuleException("IMPORT_INVALID", $"Tệp có {p.Errors.Count} lỗi – sửa rồi nhập lại: {LibraryImportReader.Describe(p.Errors)}.");
        if (p.NewResources.Count > 0 && !options.CreateMissingResources)
            throw new BusinessRuleException("IMPORT_MISSING_RESOURCES", $"{p.NewResources.Count} tài nguyên chưa có trong danh mục – bật “tạo tài nguyên mới” hoặc thêm trước.");
        return await db.InTransactionAsync(async () =>
        {
            var created = await CreateResourcesAsync(p.NewResources);
            var keys = plan.Keys;
            foreach (var (k, v) in created) keys[k] = v;
            var ups = plan.Prices.Select(x => new PriceUpsert(keys[ResourceLookupKey(x.ResourceCode, x.ResourceName, x.ResourceType, x.UomText)], x.UnitPrice,
                x.VatPct, x.Note)).ToList();
            var saved = 0;
            foreach (var chunk in ups.Chunk(5000)) saved += await repo.UpsertPricesAsync(setId, chunk, me.UserId);
            await audit.WriteAsync("IMPORT_PRICES", "est.PriceSet", setId, null, new { s.SetCode, file = file.FileName, p.Prices, createdResources = created.Count });
            return new ImportResult(0, 0, saved, created.Count, 0, 0);
        });
    }

    private sealed record PricePlan(ImportPreview Preview, List<LibraryImportReader.ParsedPrice> Prices, Dictionary<string, long> Keys);

    private async Task<PricePlan> PlanPriceImportAsync(IncomingFile file, LibraryImportOptions options)
    {
        var rows = ReadFile(file, options.SheetName);
        var cols = LibraryImportReader.FindPriceColumns(rows.Take(30).ToList())
            ?? throw ValidationException.For("file", "Không tìm thấy dòng tiêu đề: cần các cột Tên tài nguyên và Đơn giá – dùng tệp mẫu.");
        var (prices, errors) = LibraryImportReader.ReadPrices(rows, cols);
        if (prices.Count > MaxImportPrices) errors.Insert(0, new ImportIssue(0, $"Tối đa {MaxImportPrices:N0} đơn giá một lần nhập."));
        var (keys, newResources, existing, resourceErrors) = await MatchResourcesAsync(prices.Select(x => (x.Row, x.ResourceCode, x.ResourceName, x.ResourceType, x.UomText)));
        errors.AddRange(resourceErrors);
        foreach (var dup in prices.GroupBy(x => ResourceLookupKey(x.ResourceCode, x.ResourceName, x.ResourceType, x.UomText)).Where(g => g.Count() > 1))
            errors.Add(new ImportIssue(dup.Skip(1).First().Row, $"“{dup.First().ResourceName}” có hai đơn giá trong tệp."));
        // the same catalogue resource reached through two different keys (code on one line, name on another)
        foreach (var dup in prices.Where(x => keys.ContainsKey(ResourceLookupKey(x.ResourceCode, x.ResourceName, x.ResourceType, x.UomText)))
                     .GroupBy(x => keys[ResourceLookupKey(x.ResourceCode, x.ResourceName, x.ResourceType, x.UomText)])
                     .Where(g => g.Select(x => ResourceLookupKey(x.ResourceCode, x.ResourceName, x.ResourceType, x.UomText)).Distinct().Count() > 1))
            errors.Add(new ImportIssue(dup.Skip(1).First().Row, $"“{dup.First().ResourceName}” có hai đơn giá trong tệp."));
        var notes = new List<string>();
        if (prices.Count(x => x.VatPct is null) is > 0 and var noVat) notes.Add($"{noVat} dòng không có thuế GTGT (để trống).");
        var preview = new ImportPreview(file.FileName, rows.Count, 0, 0, prices.Count, 0, 0, existing, newResources, errors.OrderBy(e => e.Row).Take(500).ToList(), notes);
        return new PricePlan(preview, prices, keys);
    }
}
