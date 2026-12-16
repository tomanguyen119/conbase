using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Partners;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Materials;

// ------------------------------------------------------------------ DTOs
public sealed record UomDto(long Id, string UomCode, string UomName, string UomType, bool IsSystem);
public sealed record CategoryDto(long Id, string CategoryCode, string CategoryName, string? EnglishName, int SortOrder, int MaterialCount);
public sealed record GroupDto(long Id, long CategoryId, string GroupCode, string GroupName, string? EnglishName);
public sealed record ManufacturerDto(long Id, string ManufacturerName, long? CountryId, string? CountryName, long? PartnerId, string? Website);
public sealed record BrandDto(long Id, string BrandName, long? ManufacturerId, string? ManufacturerName);
public sealed record ClassificationSystemDto(long Id, string SystemCode, string SystemName, string? Edition, string? Publisher);
public sealed record CountryDto(long Id, string CountryCode, string CountryName);

public sealed record MaterialCatalog(IReadOnlyList<UomDto> Uoms, IReadOnlyList<CategoryDto> Categories, IReadOnlyList<GroupDto> Groups,
    IReadOnlyList<BrandDto> Brands, IReadOnlyList<ManufacturerDto> Manufacturers, IReadOnlyList<ClassificationSystemDto> ClassificationSystems,
    IReadOnlyList<CountryDto> Countries);

public sealed class MaterialQuery : ListQuery
{
    public long? CategoryId { get; set; }
    public long? GroupId { get; set; }
    public long? BrandId { get; set; }
    /// <summary>true: only materials having at least one verified international code.</summary>
    public bool? HasVerifiedCode { get; set; }
}

public sealed record MaterialListItem(long Id, string MaterialCode, string MaterialName, string? Specification, long CategoryId, string CategoryName,
    string? GroupName, string? BrandName, string BaseUomCode, string Status, int InternationalCodes, int VerifiedCodes, decimal? LastPrice, DateOnly? LastPriceDate, bool TrackSerial = false);

public sealed record MaterialCodeDto(long Id, string CodeType, string Code, long? CompanyId, string? CompanyName, long? PartnerId, string? PartnerName,
    long? ManufacturerId, string? ManufacturerName, long? ClassificationSystemId, string? SystemCode, string? SystemName, bool IsVerified,
    string? VerifiedByName, DateTime? VerifiedAt, string? Note, long? CreatedBy);

public sealed record PriceDto(long Id, DateOnly PriceDate, decimal UnitPrice, string CurrencyCode, string UomCode, long? PartnerId, string? PartnerName,
    string SourceType, long? ProjectId, string? ProjectCode);

public sealed record VendorOfMaterialDto(long PartnerId, string PartnerName, string? VendorMaterialCode, int? LeadTimeDays, decimal? MinOrderQty);

public sealed record MaterialDetail(long Id, string MaterialCode, string MaterialName, string? EnglishName, long CategoryId, string CategoryName,
    long? GroupId, string? GroupName, string? Specification, long? BrandId, string? BrandName, long? ManufacturerId, string? ManufacturerName,
    long? OriginCountryId, string? OriginCountryName, long BaseUomId, string BaseUomCode, string? StandardDescription, string? TechnicalSpecification,
    bool IsStockItem, bool TrackLot, bool TrackSerial, string Status, string RowVersion, DateTime CreatedAt,
    IReadOnlyList<MaterialCodeDto> Codes, IReadOnlyList<PriceDto> Prices, IReadOnlyList<VendorOfMaterialDto> Vendors);

public sealed record MaterialInput(string? MaterialCode, string MaterialName, string? EnglishName, long CategoryId, long? GroupId, string? Specification,
    long? BrandId, long? ManufacturerId, long? OriginCountryId, long BaseUomId, string? StandardDescription, string? TechnicalSpecification,
    bool IsStockItem = true, bool TrackLot = false, bool TrackSerial = false, string? RowVersion = null);

public sealed record MaterialStatusInput(string Status);
public sealed record MaterialCodeInput(string CodeType, string Code, long? PartnerId, long? ManufacturerId, long? ClassificationSystemId, string? Note);
public sealed record ManualPriceInput(long? PartnerId, long UomId, decimal UnitPrice, string CurrencyCode, DateOnly PriceDate, long? ProjectId, string SourceType = "MANUAL");
public sealed record DuplicateCandidate(long Id, string MaterialCode, string MaterialName, string? Specification, string? BrandName, string BaseUomCode, bool ExactMatch);

public sealed record CategoryInput(string CategoryCode, string CategoryName, string? EnglishName, int SortOrder);
public sealed record GroupInput(long CategoryId, string GroupCode, string GroupName, string? EnglishName);
public sealed record BrandInput(string BrandName, long? ManufacturerId);
public sealed record ManufacturerInput(string ManufacturerName, long? CountryId, long? PartnerId, string? Website);
public sealed record UomInput(string UomCode, string UomName, string UomType);
/// <summary>1 FromUom = Factor ToUom; MaterialId null = for every material of the tenant (a material's own row wins). V070.</summary>
public sealed record UomConversionDto(long Id, long? MaterialId, string? MaterialCode, string? MaterialName, long FromUomId, string FromUomCode,
    long ToUomId, string ToUomCode, decimal Factor);
public sealed record UomConversionInput(long? MaterialId, long FromUomId, long ToUomId, decimal Factor);

public interface IMaterialRepository
{
    Task<MaterialCatalog> CatalogAsync(long tenantId);
    Task<PagedResult<MaterialListItem>> ListAsync(long tenantId, MaterialQuery q);
    Task<MaterialDetail?> GetAsync(long tenantId, long id);
    Task<IReadOnlyList<DuplicateCandidate>> FindDuplicatesAsync(long tenantId, string normalizedKey, string normalizedName, long? excludeId);
    Task<string> NextCodeAsync(long tenantId, string categoryCode);
    Task<bool> CodeExistsAsync(long tenantId, string code, long? excludeId);
    Task<long> InsertAsync(long tenantId, MaterialInput input, string key, long userId);
    Task<bool> UpdateAsync(long tenantId, long id, MaterialInput input, string key, byte[] rowVersion, long userId);
    Task SetStatusAsync(long tenantId, long id, string status, long userId);
    Task<bool> IsReferencedAsync(long id);
    Task SoftDeleteAsync(long tenantId, long id, long userId);

    Task<string?> CategoryCodeAsync(long tenantId, long categoryId);
    Task<bool> GroupInCategoryAsync(long tenantId, long groupId, long categoryId);
    Task<bool> BrandExistsAsync(long tenantId, long id);
    Task<bool> ManufacturerExistsAsync(long tenantId, long id);
    Task<bool> CountryExistsAsync(long id);
    Task<bool> UomUsableAsync(long tenantId, long id);
    Task<string?> ClassificationSystemCodeAsync(long id);
    Task<long?> FindCurrencyIdAsync(string code);

    Task<MaterialCodeDto?> GetCodeAsync(long tenantId, long materialId, long codeId);
    Task<bool> CodeMappingExistsAsync(long materialId, MaterialCodeInput input, long? companyId);
    Task<long> InsertCodeAsync(long tenantId, long materialId, MaterialCodeInput input, long? companyId, long userId);
    Task VerifyCodeAsync(long codeId, long userId);
    Task DeleteCodeAsync(long codeId);

    Task<long> InsertPriceAsync(long tenantId, long materialId, ManualPriceInput input, long currencyId);
    Task<IReadOnlyList<PriceDto>> PricesAsync(long tenantId, long materialId, int take);

    Task<long> InsertCategoryAsync(long tenantId, CategoryInput input, long userId);
    Task<bool> UpdateCategoryAsync(long tenantId, long id, CategoryInput input, long userId);
    Task<long> InsertGroupAsync(long tenantId, GroupInput input, long userId);
    Task<long> InsertBrandAsync(long tenantId, BrandInput input, long userId);
    Task<long> InsertManufacturerAsync(long tenantId, ManufacturerInput input, long userId);
    Task<long> InsertUomAsync(long tenantId, UomInput input);
    Task<IReadOnlyList<UomConversionDto>> ConversionsAsync(long tenantId, long? materialId);
    Task<long> InsertConversionAsync(long tenantId, UomConversionInput input, long userId);
    Task<bool> DeleteConversionAsync(long tenantId, long id);
    Task<bool> MaterialExistsAsync(long tenantId, long id);
}

public sealed class MaterialService(
    IMaterialRepository repo, IPartnerRepository partners, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit)
{
    private static readonly string[] UomTypes = ["LENGTH", "AREA", "VOLUME", "WEIGHT", "COUNT", "TIME", "SET", "OTHER"];

    public async Task<MaterialCatalog> CatalogAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Material.View);
        return await repo.CatalogAsync(me.TenantId);
    }

    public async Task<PagedResult<MaterialListItem>> ListAsync(MaterialQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Material.View);
        if (q.Status is not null && !MaterialStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        return await repo.ListAsync(me.TenantId, q);
    }

    public async Task<MaterialDetail> GetAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Material.View);
        return await repo.GetAsync(me.TenantId, id) ?? throw new NotFoundException("Vật tư", id);
    }

    /// <summary>Checks a draft against the catalogue before saving (same name/spec/brand/unit, or same name).</summary>
    public async Task<IReadOnlyList<DuplicateCandidate>> FindDuplicatesAsync(string? name, string? specification, long? brandId, long? baseUomId, long? excludeId)
    {
        await authz.EnsurePermissionAsync(Permissions.Material.View);
        if (string.IsNullOrWhiteSpace(name)) return [];
        var key = MaterialKey.Build(name, specification, brandId, baseUomId ?? 0);
        return await repo.FindDuplicatesAsync(me.TenantId, key, MaterialKey.Normalize(name), excludeId);
    }

    public async Task<MaterialDetail> CreateAsync(MaterialInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Material.Manage);
        var (clean, key, categoryCode) = await ValidateAsync(input, null);
        var id = await db.InTransactionAsync(async () =>
        {
            await EnsureNotDuplicateAsync(key, clean.MaterialName, null);
            var code = clean.MaterialCode ?? await repo.NextCodeAsync(me.TenantId, categoryCode);
            var newId = await repo.InsertAsync(me.TenantId, clean with { MaterialCode = code }, key, me.UserId);
            await audit.WriteAsync("CREATE", "mat.Material", newId, null, clean with { MaterialCode = code });
            return newId;
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<MaterialDetail> UpdateAsync(long id, MaterialInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Material.Manage);
        var before = await repo.GetAsync(me.TenantId, id) ?? throw new NotFoundException("Vật tư", id);
        var (clean, key, _) = await ValidateAsync(input with { MaterialCode = input.MaterialCode ?? before.MaterialCode }, id);
        if (before.Status != MaterialStatus.Draft && (clean.BaseUomId != before.BaseUomId || clean.MaterialCode != before.MaterialCode))
            throw new BusinessRuleException("MATERIAL_IN_USE", "Vật tư đã đưa vào sử dụng: không được đổi mã hoặc đơn vị tính cơ sở.");
        var rv = PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            await EnsureNotDuplicateAsync(key, clean.MaterialName, id);
            if (!await repo.UpdateAsync(me.TenantId, id, clean, key, rv, me.UserId))
                throw new ConflictException("Vật tư đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE", "mat.Material", id, before, clean);
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<MaterialDetail> ChangeStatusAsync(long id, MaterialStatusInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Material.Manage);
        var m = await repo.GetAsync(me.TenantId, id) ?? throw new NotFoundException("Vật tư", id);
        var ok = (m.Status, input.Status) switch
        {
            (MaterialStatus.Draft, MaterialStatus.Active) or (MaterialStatus.Active, MaterialStatus.Inactive) or (MaterialStatus.Inactive, MaterialStatus.Active) => true,
            _ => false,
        };
        if (!ok) throw new BusinessRuleException("INVALID_TRANSITION", $"Không thể chuyển trạng thái {m.Status} → {input.Status}.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetStatusAsync(me.TenantId, id, input.Status, me.UserId);
            await audit.WriteAsync("CHANGE_STATUS", "mat.Material", id, new { m.Status }, new { input.Status });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    /// <summary>Only unused drafts can be removed; anything referenced by a transaction is deactivated instead.</summary>
    public async Task DeleteAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Material.Manage);
        var m = await repo.GetAsync(me.TenantId, id) ?? throw new NotFoundException("Vật tư", id);
        if (m.Status != MaterialStatus.Draft || await repo.IsReferencedAsync(id))
            throw new BusinessRuleException("MATERIAL_IN_USE", "Vật tư đã sử dụng hoặc đã kích hoạt – không được xóa, hãy chuyển sang Ngừng sử dụng.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SoftDeleteAsync(me.TenantId, id, me.UserId);
            await audit.WriteAsync("DELETE", "mat.Material", id, m, null);
        });
    }

    // ------------------------------------------------------------ code mapping
    public async Task<MaterialDetail> AddCodeAsync(long materialId, MaterialCodeInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Material.Manage);
        _ = await repo.GetAsync(me.TenantId, materialId) ?? throw new NotFoundException("Vật tư", materialId);
        if (!MaterialCodeTypes.All.Contains(input.CodeType)) throw ValidationException.For("codeType", "Loại mã không hợp lệ.");
        var code = AdminService.Required(input.Code, "code", 100);
        var clean = input with { Code = code, Note = AdminService.Optional(input.Note, "note", 500), PartnerId = null, ManufacturerId = null, ClassificationSystemId = null };
        long? companyId = null;
        switch (input.CodeType)
        {
            case MaterialCodeTypes.Company:
                companyId = me.CompanyId;
                break;
            case MaterialCodeTypes.Supplier:
                var partner = input.PartnerId is { } pid ? await partners.GetAsync(me.TenantId, pid) : null;
                if (partner is null || !partner.IsSupplier) throw ValidationException.For("partnerId", "Chọn nhà cung cấp hợp lệ.");
                clean = clean with { PartnerId = partner.Id };
                break;
            case MaterialCodeTypes.Manufacturer:
                if (input.ManufacturerId is not { } mid || !await repo.ManufacturerExistsAsync(me.TenantId, mid)) throw ValidationException.For("manufacturerId", "Chọn nhà sản xuất hợp lệ.");
                clean = clean with { ManufacturerId = mid };
                break;
            case MaterialCodeTypes.International:
                var system = input.ClassificationSystemId is { } sid ? await repo.ClassificationSystemCodeAsync(sid) : null;
                if (system is null) throw ValidationException.For("classificationSystemId", "Mã quốc tế phải thuộc một hệ phân loại (UNSPSC, MasterFormat, OmniClass, Uniclass).");
                var (ok, hint) = ClassificationFormats.Check(system, code);
                if (!ok) throw ValidationException.For("code", $"Mã không đúng cấu trúc {system}. {hint}");
                clean = clean with { ClassificationSystemId = input.ClassificationSystemId };
                break;
        }
        if (await repo.CodeMappingExistsAsync(materialId, clean, companyId)) throw new ConflictException("Mã này đã được gắn cho vật tư.", "DUPLICATE_CODE");
        await db.InTransactionAsync(async () =>
        {
            var id = await repo.InsertCodeAsync(me.TenantId, materialId, clean, companyId, me.UserId);
            await audit.WriteAsync("ADD_CODE", "mat.Material", materialId, null, new { codeId = id, clean.CodeType, clean.Code, clean.ClassificationSystemId });
        });
        return (await repo.GetAsync(me.TenantId, materialId))!;
    }

    /// <summary>Four-eyes: whoever mapped a code cannot also verify it.</summary>
    public async Task<MaterialDetail> VerifyCodeAsync(long materialId, long codeId)
    {
        await authz.EnsurePermissionAsync(Permissions.Material.VerifyCode);
        var code = await repo.GetCodeAsync(me.TenantId, materialId, codeId) ?? throw new NotFoundException("Mã vật tư", codeId);
        if (code.IsVerified) throw new ConflictException("Mã đã được xác minh.", "ALREADY_VERIFIED");
        if (code.CreatedBy == me.UserId) throw new ForbiddenException("Người gắn mã không được tự xác minh mã đó.");
        await db.InTransactionAsync(async () =>
        {
            await repo.VerifyCodeAsync(codeId, me.UserId);
            await audit.WriteAsync("VERIFY_CODE", "mat.Material", materialId, null, new { codeId, code.CodeType, code.Code, code.SystemCode });
        });
        return (await repo.GetAsync(me.TenantId, materialId))!;
    }

    public async Task<MaterialDetail> RemoveCodeAsync(long materialId, long codeId)
    {
        await authz.EnsurePermissionAsync(Permissions.Material.Manage);
        var code = await repo.GetCodeAsync(me.TenantId, materialId, codeId) ?? throw new NotFoundException("Mã vật tư", codeId);
        if (code.IsVerified) await authz.EnsurePermissionAsync(Permissions.Material.VerifyCode);
        await db.InTransactionAsync(async () =>
        {
            await repo.DeleteCodeAsync(codeId);
            await audit.WriteAsync("REMOVE_CODE", "mat.Material", materialId, code, null);
        });
        return (await repo.GetAsync(me.TenantId, materialId))!;
    }

    // ------------------------------------------------------------ prices
    public async Task<IReadOnlyList<PriceDto>> PricesAsync(long materialId)
    {
        await authz.EnsurePermissionAsync(Permissions.Material.View);
        _ = await repo.GetAsync(me.TenantId, materialId) ?? throw new NotFoundException("Vật tư", materialId);
        return await repo.PricesAsync(me.TenantId, materialId, 200);
    }

    public async Task<MaterialDetail> AddPriceAsync(long materialId, ManualPriceInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Material.Manage);
        _ = await repo.GetAsync(me.TenantId, materialId) ?? throw new NotFoundException("Vật tư", materialId);
        if (input.SourceType is not ("MANUAL" or "MARKET")) throw ValidationException.For("sourceType", "Chỉ được nhập tay giá loại Thủ công hoặc Thị trường.");
        if (input.UnitPrice < 0) throw ValidationException.For("unitPrice", "Đơn giá không được âm.");
        if (!await repo.UomUsableAsync(me.TenantId, input.UomId)) throw ValidationException.For("uomId", "Đơn vị tính không hợp lệ.");
        if (input.PartnerId is { } pid && await partners.GetAsync(me.TenantId, pid) is null) throw ValidationException.For("partnerId", "Đối tác không tồn tại.");
        if (input.ProjectId is { } prj) await authz.EnsureProjectAccessAsync(prj, Permissions.Project.View);
        var currencyId = await repo.FindCurrencyIdAsync((input.CurrencyCode ?? "").ToUpperInvariant()) ?? throw ValidationException.For("currencyCode", "Tiền tệ không hợp lệ.");
        await db.InTransactionAsync(async () =>
        {
            var id = await repo.InsertPriceAsync(me.TenantId, materialId, input, currencyId);
            await audit.WriteAsync("ADD_PRICE", "mat.Material", materialId, null, new { priceId = id, input });
        });
        return (await repo.GetAsync(me.TenantId, materialId))!;
    }

    // ------------------------------------------------------------ catalogue
    public async Task<CategoryDto> SaveCategoryAsync(long? id, CategoryInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Material.Manage);
        var clean = input with
        {
            CategoryCode = AdminService.NormalizeCode(input.CategoryCode, "categoryCode"), CategoryName = AdminService.Required(input.CategoryName, "categoryName"),
            EnglishName = AdminService.Optional(input.EnglishName, "englishName", 255),
        };
        var newId = await db.InTransactionAsync(async () =>
        {
            long result;
            if (id is { } existing)
            {
                if (!await repo.UpdateCategoryAsync(me.TenantId, existing, clean, me.UserId)) throw new NotFoundException("Loại vật tư", existing);
                result = existing;
            }
            else result = await repo.InsertCategoryAsync(me.TenantId, clean, me.UserId);
            await audit.WriteAsync(id is null ? "CREATE" : "UPDATE", "mat.Category", result, null, clean);
            return result;
        });
        return (await repo.CatalogAsync(me.TenantId)).Categories.Single(c => c.Id == newId);
    }

    public async Task<GroupDto> CreateGroupAsync(GroupInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Material.Manage);
        if (await repo.CategoryCodeAsync(me.TenantId, input.CategoryId) is null) throw ValidationException.For("categoryId", "Loại vật tư không hợp lệ.");
        var clean = input with
        {
            GroupCode = AdminService.NormalizeCode(input.GroupCode, "groupCode"), GroupName = AdminService.Required(input.GroupName, "groupName"),
            EnglishName = AdminService.Optional(input.EnglishName, "englishName", 255),
        };
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertGroupAsync(me.TenantId, clean, me.UserId);
            await audit.WriteAsync("CREATE", "mat.MaterialGroup", newId, null, clean);
            return newId;
        });
        return (await repo.CatalogAsync(me.TenantId)).Groups.Single(g => g.Id == id);
    }

    public async Task<BrandDto> CreateBrandAsync(BrandInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Material.Manage);
        var clean = input with { BrandName = AdminService.Required(input.BrandName, "brandName", 150) };
        if (clean.ManufacturerId is { } m && !await repo.ManufacturerExistsAsync(me.TenantId, m)) throw ValidationException.For("manufacturerId", "Nhà sản xuất không hợp lệ.");
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertBrandAsync(me.TenantId, clean, me.UserId);
            await audit.WriteAsync("CREATE", "mat.Brand", newId, null, clean);
            return newId;
        });
        return (await repo.CatalogAsync(me.TenantId)).Brands.Single(b => b.Id == id);
    }

    public async Task<ManufacturerDto> CreateManufacturerAsync(ManufacturerInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Material.Manage);
        var clean = input with
        {
            ManufacturerName = AdminService.Required(input.ManufacturerName, "manufacturerName", 150), Website = AdminService.Optional(input.Website, "website", 255),
        };
        if (clean.CountryId is { } c && !await repo.CountryExistsAsync(c)) throw ValidationException.For("countryId", "Quốc gia không hợp lệ.");
        if (clean.PartnerId is { } p && await partners.GetAsync(me.TenantId, p) is null) throw ValidationException.For("partnerId", "Đối tác không tồn tại.");
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertManufacturerAsync(me.TenantId, clean, me.UserId);
            await audit.WriteAsync("CREATE", "mat.Manufacturer", newId, null, clean);
            return newId;
        });
        return (await repo.CatalogAsync(me.TenantId)).Manufacturers.Single(m => m.Id == id);
    }

    public async Task<UomDto> CreateUomAsync(UomInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Material.Manage);
        var clean = input with { UomCode = AdminService.NormalizeCode(input.UomCode, "uomCode"), UomName = AdminService.Required(input.UomName, "uomName", 100) };
        if (clean.UomCode.Length > 20) throw ValidationException.For("uomCode", "Mã đơn vị tối đa 20 ký tự.");
        if (!UomTypes.Contains(clean.UomType)) throw ValidationException.For("uomType", "Loại đơn vị không hợp lệ.");
        var catalog = await repo.CatalogAsync(me.TenantId);
        if (catalog.Uoms.Any(u => u.UomCode == clean.UomCode)) throw ValidationException.For("uomCode", "Mã đơn vị đã tồn tại.");
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertUomAsync(me.TenantId, clean);
            await audit.WriteAsync("CREATE", "mat.Uom", newId, null, clean);
            return newId;
        });
        return (await repo.CatalogAsync(me.TenantId)).Uoms.Single(u => u.Id == id);
    }

    // ------------------------------------------------------------ unit conversions (V070)
    public async Task<IReadOnlyList<UomConversionDto>> ConversionsAsync(long? materialId)
    {
        await authz.EnsurePermissionAsync(Permissions.Material.View);
        return await repo.ConversionsAsync(me.TenantId, materialId);
    }

    public async Task<UomConversionDto> CreateConversionAsync(UomConversionInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Material.Manage);
        if (input.MaterialId is { } mid && !await repo.MaterialExistsAsync(me.TenantId, mid)) throw ValidationException.For("materialId", "Vật tư không tồn tại.");
        if (!await repo.UomUsableAsync(me.TenantId, input.FromUomId)) throw ValidationException.For("fromUomId", "Đơn vị tính không hợp lệ.");
        if (!await repo.UomUsableAsync(me.TenantId, input.ToUomId)) throw ValidationException.For("toUomId", "Đơn vị tính không hợp lệ.");
        if (input.FromUomId == input.ToUomId) throw ValidationException.For("toUomId", "Hai đơn vị phải khác nhau.");
        if (input.Factor <= 0 || input.Factor > 1_000_000_000m) throw ValidationException.For("factor", "Hệ số quy đổi phải > 0 và ≤ 1.000.000.000.");
        if (decimal.Round(input.Factor, 6) != input.Factor) throw ValidationException.For("factor", "Hệ số quy đổi tối đa 6 chữ số thập phân.");
        // one declaration per pair and scope, in either direction (the inverse is derived)
        var existing = await repo.ConversionsAsync(me.TenantId, input.MaterialId);
        if (existing.Any(c => c.MaterialId == input.MaterialId && (c.FromUomId == input.FromUomId && c.ToUomId == input.ToUomId
                                                                   || c.FromUomId == input.ToUomId && c.ToUomId == input.FromUomId)))
            throw new ConflictException("Đã khai báo quy đổi giữa hai đơn vị này (theo một chiều là đủ) – xóa dòng cũ nếu cần đổi hệ số.", "DUPLICATE_CONVERSION");
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertConversionAsync(me.TenantId, input, me.UserId);
            await audit.WriteAsync("CREATE", "mat.UomConversion", newId, null, input);
            return newId;
        });
        return (await repo.ConversionsAsync(me.TenantId, input.MaterialId)).Single(c => c.Id == id);
    }

    /// <summary>Stock lines keep the factor they were posted with, so removing a conversion changes nothing already entered.</summary>
    public async Task DeleteConversionAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Material.Manage);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.DeleteConversionAsync(me.TenantId, id)) throw new NotFoundException("Quy đổi đơn vị", id);
            await audit.WriteAsync("DELETE", "mat.UomConversion", id, null, null);
        });
    }

    // ------------------------------------------------------------ helpers
    private async Task EnsureNotDuplicateAsync(string key, string name, long? excludeId)
    {
        var dup = (await repo.FindDuplicatesAsync(me.TenantId, key, MaterialKey.Normalize(name), excludeId)).FirstOrDefault(d => d.ExactMatch);
        if (dup is not null)
            throw new ConflictException($"Vật tư trùng với '{dup.MaterialCode} – {dup.MaterialName}' (cùng tên, quy cách, thương hiệu, đơn vị tính).", "DUPLICATE_MATERIAL");
    }

    private async Task<(MaterialInput, string Key, string CategoryCode)> ValidateAsync(MaterialInput i, long? id)
    {
        var clean = i with
        {
            MaterialCode = string.IsNullOrWhiteSpace(i.MaterialCode) ? null : AdminService.NormalizeCode(i.MaterialCode, "materialCode"),
            MaterialName = AdminService.Required(i.MaterialName, "materialName"),
            EnglishName = AdminService.Optional(i.EnglishName, "englishName", 255),
            Specification = AdminService.Optional(i.Specification, "specification", 1000),
            StandardDescription = AdminService.Optional(i.StandardDescription, "standardDescription", 2000),
            TechnicalSpecification = AdminService.Optional(i.TechnicalSpecification, "technicalSpecification", 20000),
        };
        if (clean.TrackSerial && clean.TrackLot) throw ValidationException.For("trackSerial", "Chỉ chọn quản lý theo lô hoặc theo serial.");
        var categoryCode = await repo.CategoryCodeAsync(me.TenantId, clean.CategoryId) ?? throw ValidationException.For("categoryId", "Loại vật tư không hợp lệ.");
        if (clean.GroupId is { } g && !await repo.GroupInCategoryAsync(me.TenantId, g, clean.CategoryId)) throw ValidationException.For("groupId", "Nhóm không thuộc loại vật tư đã chọn.");
        if (clean.BrandId is { } b && !await repo.BrandExistsAsync(me.TenantId, b)) throw ValidationException.For("brandId", "Thương hiệu không hợp lệ.");
        if (clean.ManufacturerId is { } m && !await repo.ManufacturerExistsAsync(me.TenantId, m)) throw ValidationException.For("manufacturerId", "Nhà sản xuất không hợp lệ.");
        if (clean.OriginCountryId is { } c && !await repo.CountryExistsAsync(c)) throw ValidationException.For("originCountryId", "Xuất xứ không hợp lệ.");
        if (!await repo.UomUsableAsync(me.TenantId, clean.BaseUomId)) throw ValidationException.For("baseUomId", "Đơn vị tính không hợp lệ.");
        if (clean.MaterialCode is not null && await repo.CodeExistsAsync(me.TenantId, clean.MaterialCode, id)) throw ValidationException.For("materialCode", "Mã vật tư đã tồn tại.");
        return (clean, MaterialKey.Build(clean.MaterialName, clean.Specification, clean.BrandId, clean.BaseUomId), categoryCode);
    }
}
