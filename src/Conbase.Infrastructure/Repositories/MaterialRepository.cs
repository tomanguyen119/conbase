using Conbase.Application.Abstractions;
using Conbase.Application.Materials;
using Conbase.Infrastructure.Data;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class MaterialRepository(IDbSession db) : RepositoryBase(db), IMaterialRepository, IUomConversionReader
{
    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["materialCode"] = "m.MaterialCode", ["materialName"] = "m.MaterialName", ["categoryName"] = "c.CategoryName", ["status"] = "m.Status",
        ["lastPrice"] = "lp.UnitPrice",
    };

    public async Task<MaterialCatalog> CatalogAsync(long tenantId)
    {
        using var g = await MultiAsync("""
            SELECT Id, UomCode, UomName, UomType, CAST(CASE WHEN TenantId IS NULL THEN 1 ELSE 0 END AS bit) AS IsSystem
            FROM mat.Uom WHERE TenantId IS NULL OR TenantId = @tenantId ORDER BY UomType, UomCode;
            SELECT c.Id, c.CategoryCode, c.CategoryName, c.EnglishName, c.SortOrder,
                   (SELECT COUNT(*) FROM mat.Material m WHERE m.CategoryId = c.Id AND m.IsDeleted = 0) AS MaterialCount
            FROM mat.Category c WHERE c.TenantId = @tenantId AND c.IsDeleted = 0 ORDER BY c.SortOrder, c.CategoryCode;
            SELECT Id, CategoryId, GroupCode, GroupName, EnglishName FROM mat.MaterialGroup WHERE TenantId = @tenantId AND IsDeleted = 0 ORDER BY GroupCode;
            SELECT b.Id, b.BrandName, b.ManufacturerId, mf.ManufacturerName
            FROM mat.Brand b LEFT JOIN mat.Manufacturer mf ON mf.Id = b.ManufacturerId WHERE b.TenantId = @tenantId AND b.IsDeleted = 0 ORDER BY b.BrandName;
            SELECT mf.Id, mf.ManufacturerName, mf.CountryId, co.CountryName, mf.PartnerId, mf.Website
            FROM mat.Manufacturer mf LEFT JOIN core.Country co ON co.Id = mf.CountryId WHERE mf.TenantId = @tenantId AND mf.IsDeleted = 0 ORDER BY mf.ManufacturerName;
            SELECT Id, SystemCode, SystemName, Edition, Publisher FROM mat.ClassificationSystem ORDER BY SystemCode;
            SELECT Id, CountryCode, CountryName FROM core.Country ORDER BY CountryName;
            """, new { tenantId });
        return new MaterialCatalog(
            (await g.ReadAsync<UomDto>()).ToList(), (await g.ReadAsync<CategoryDto>()).ToList(), (await g.ReadAsync<GroupDto>()).ToList(),
            (await g.ReadAsync<BrandDto>()).ToList(), (await g.ReadAsync<ManufacturerDto>()).ToList(),
            (await g.ReadAsync<ClassificationSystemDto>()).ToList(), (await g.ReadAsync<CountryDto>()).ToList());
    }

    public async Task<PagedResult<MaterialListItem>> ListAsync(long tenantId, MaterialQuery q)
    {
        const string where = """
            m.TenantId = @tenantId AND m.IsDeleted = 0
            AND (@search IS NULL OR m.MaterialCode LIKE @search OR m.MaterialName LIKE @search OR m.EnglishName LIKE @search OR m.Specification LIKE @search
                 OR EXISTS (SELECT 1 FROM mat.MaterialCode mc WHERE mc.MaterialId = m.Id AND mc.Code LIKE @search))
            AND (@status IS NULL OR m.Status = @status)
            AND (@categoryId IS NULL OR m.CategoryId = @categoryId)
            AND (@groupId IS NULL OR m.GroupId = @groupId)
            AND (@brandId IS NULL OR m.BrandId = @brandId)
            AND (@hasVerified IS NULL OR (@hasVerified = 1 AND EXISTS (SELECT 1 FROM mat.MaterialCode mc WHERE mc.MaterialId = m.Id AND mc.CodeType = N'INTERNATIONAL' AND mc.IsVerified = 1))
                 OR (@hasVerified = 0 AND NOT EXISTS (SELECT 1 FROM mat.MaterialCode mc WHERE mc.MaterialId = m.Id AND mc.CodeType = N'INTERNATIONAL' AND mc.IsVerified = 1)))
            """;
        const string from = """
            FROM mat.Material m
            JOIN mat.Category c ON c.Id = m.CategoryId
            JOIN mat.Uom u ON u.Id = m.BaseUomId
            LEFT JOIN mat.MaterialGroup g ON g.Id = m.GroupId
            LEFT JOIN mat.Brand b ON b.Id = m.BrandId
            OUTER APPLY (SELECT TOP 1 ph.UnitPrice, ph.PriceDate FROM mat.PriceHistory ph WHERE ph.MaterialId = m.Id ORDER BY ph.PriceDate DESC, ph.Id DESC) lp
            """;
        var p = new
        {
            tenantId, search = Like(q.Search), status = q.Status, categoryId = q.CategoryId, groupId = q.GroupId, brandId = q.BrandId,
            hasVerified = q.HasVerifiedCode, q.Offset, q.PageSize,
        };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM mat.Material m WHERE {where}", p);
        var order = q.ResolveSort(Sorts, "m.MaterialCode");
        var items = await QueryAsync<MaterialListItem>($"""
            SELECT m.Id, m.MaterialCode, m.MaterialName, m.Specification, m.CategoryId, c.CategoryName, g.GroupName, b.BrandName, u.UomCode AS BaseUomCode, m.Status,
                   (SELECT COUNT(*) FROM mat.MaterialCode mc WHERE mc.MaterialId = m.Id AND mc.CodeType = N'INTERNATIONAL') AS InternationalCodes,
                   (SELECT COUNT(*) FROM mat.MaterialCode mc WHERE mc.MaterialId = m.Id AND mc.CodeType = N'INTERNATIONAL' AND mc.IsVerified = 1) AS VerifiedCodes,
                   lp.UnitPrice AS LastPrice, lp.PriceDate AS LastPriceDate, m.TrackSerial
            {from} WHERE {where} ORDER BY {order}, m.Id OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<MaterialListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private sealed record Row(long Id, string MaterialCode, string MaterialName, string? EnglishName, long CategoryId, string CategoryName,
        long? GroupId, string? GroupName, string? Specification, long? BrandId, string? BrandName, long? ManufacturerId, string? ManufacturerName,
        long? OriginCountryId, string? OriginCountryName, long BaseUomId, string BaseUomCode, string? StandardDescription, string? TechnicalSpecification,
        bool IsStockItem, bool TrackLot, bool TrackSerial, string Status, string RowVersion, DateTime CreatedAt);

    private const string CodeSelect = """
        SELECT mc.Id, mc.CodeType, mc.Code, mc.CompanyId, co.CompanyName, mc.PartnerId, pa.PartnerName, mc.ManufacturerId, mf.ManufacturerName,
               mc.ClassificationSystemId, cs.SystemCode, cs.SystemName, mc.IsVerified, vu.FullName AS VerifiedByName, mc.VerifiedAt, mc.Note, mc.CreatedBy
        FROM mat.MaterialCode mc
        LEFT JOIN core.Company co ON co.Id = mc.CompanyId
        LEFT JOIN core.Partner pa ON pa.Id = mc.PartnerId
        LEFT JOIN mat.Manufacturer mf ON mf.Id = mc.ManufacturerId
        LEFT JOIN mat.ClassificationSystem cs ON cs.Id = mc.ClassificationSystemId
        LEFT JOIN core.AppUser vu ON vu.Id = mc.VerifiedBy
        """;

    private const string PriceSelect = """
        SELECT ph.Id, ph.PriceDate, ph.UnitPrice, cu.CurrencyCode, u.UomCode, ph.PartnerId, pa.PartnerName, ph.SourceType, ph.ProjectId, pr.ProjectCode
        FROM mat.PriceHistory ph
        JOIN core.Currency cu ON cu.Id = ph.CurrencyId
        JOIN mat.Uom u ON u.Id = ph.UomId
        LEFT JOIN core.Partner pa ON pa.Id = ph.PartnerId
        LEFT JOIN prj.Project pr ON pr.Id = ph.ProjectId
        """;

    public async Task<MaterialDetail?> GetAsync(long tenantId, long id)
    {
        using var g = await MultiAsync($"""
            SELECT m.Id, m.MaterialCode, m.MaterialName, m.EnglishName, m.CategoryId, c.CategoryName, m.GroupId, g.GroupName, m.Specification,
                   m.BrandId, b.BrandName, m.ManufacturerId, mf.ManufacturerName, m.OriginCountryId, co.CountryName AS OriginCountryName,
                   m.BaseUomId, u.UomCode AS BaseUomCode, m.StandardDescription, m.TechnicalSpecification, m.IsStockItem, m.TrackLot, m.TrackSerial,
                   m.Status, {RowVersionB64("m.RowVersion")} AS RowVersion, m.CreatedAt
            FROM mat.Material m
            JOIN mat.Category c ON c.Id = m.CategoryId
            JOIN mat.Uom u ON u.Id = m.BaseUomId
            LEFT JOIN mat.MaterialGroup g ON g.Id = m.GroupId
            LEFT JOIN mat.Brand b ON b.Id = m.BrandId
            LEFT JOIN mat.Manufacturer mf ON mf.Id = m.ManufacturerId
            LEFT JOIN core.Country co ON co.Id = m.OriginCountryId
            WHERE m.TenantId = @tenantId AND m.Id = @id AND m.IsDeleted = 0;

            {CodeSelect} WHERE mc.MaterialId = @id ORDER BY mc.CodeType, mc.Code;

            SELECT TOP 20 x.* FROM ({PriceSelect} WHERE ph.MaterialId = @id AND ph.TenantId = @tenantId) x ORDER BY x.PriceDate DESC, x.Id DESC;

            SELECT vm.PartnerId, pa.PartnerName, vm.VendorMaterialCode, vm.LeadTimeDays, vm.MinOrderQty
            FROM sup.VendorMaterial vm JOIN core.Partner pa ON pa.Id = vm.PartnerId
            WHERE vm.MaterialId = @id AND vm.TenantId = @tenantId AND vm.IsActive = 1 AND pa.IsDeleted = 0 ORDER BY pa.PartnerName;
            """, new { tenantId, id });
        var r = await g.ReadFirstOrDefaultAsync<Row>();
        if (r is null) return null;
        var codes = (await g.ReadAsync<MaterialCodeDto>()).ToList();
        var prices = (await g.ReadAsync<PriceDto>()).ToList();
        var vendors = (await g.ReadAsync<VendorOfMaterialDto>()).ToList();
        return new MaterialDetail(r.Id, r.MaterialCode, r.MaterialName, r.EnglishName, r.CategoryId, r.CategoryName, r.GroupId, r.GroupName, r.Specification,
            r.BrandId, r.BrandName, r.ManufacturerId, r.ManufacturerName, r.OriginCountryId, r.OriginCountryName, r.BaseUomId, r.BaseUomCode,
            r.StandardDescription, r.TechnicalSpecification, r.IsStockItem, r.TrackLot, r.TrackSerial, r.Status, r.RowVersion, r.CreatedAt, codes, prices, vendors);
    }

    public async Task<IReadOnlyList<DuplicateCandidate>> FindDuplicatesAsync(long tenantId, string normalizedKey, string normalizedName, long? excludeId)
    {
        // Exact identity match, plus same normalised name (first segment of the key) as "possible duplicates".
        var namePrefix = normalizedName + "|";
        return (await QueryAsync<DuplicateCandidate>("""
            SELECT TOP 10 m.Id, m.MaterialCode, m.MaterialName, m.Specification, b.BrandName, u.UomCode AS BaseUomCode,
                   CAST(CASE WHEN m.NormalizedKey = @normalizedKey THEN 1 ELSE 0 END AS bit) AS ExactMatch
            FROM mat.Material m JOIN mat.Uom u ON u.Id = m.BaseUomId LEFT JOIN mat.Brand b ON b.Id = m.BrandId
            WHERE m.TenantId = @tenantId AND m.IsDeleted = 0 AND (@excludeId IS NULL OR m.Id <> @excludeId)
              AND (m.NormalizedKey = @normalizedKey OR LEFT(m.NormalizedKey, LEN(@namePrefix)) = @namePrefix)
            ORDER BY CASE WHEN m.NormalizedKey = @normalizedKey THEN 0 ELSE 1 END, m.MaterialCode
            """, new { tenantId, normalizedKey, namePrefix, excludeId })).ToList();
    }

    public async Task<string> NextCodeAsync(long tenantId, string categoryCode)
    {
        var prefix = categoryCode + "-";
        var max = await ScalarAsync<int?>("""
            SELECT MAX(TRY_CAST(SUBSTRING(MaterialCode, LEN(@prefix) + 1, 50) AS int))
            FROM mat.Material WITH (UPDLOCK, HOLDLOCK)
            WHERE TenantId = @tenantId AND LEFT(MaterialCode, LEN(@prefix)) = @prefix
            """, new { tenantId, prefix });
        return prefix + ((max ?? 0) + 1).ToString("00000");
    }

    public async Task<bool> CodeExistsAsync(long tenantId, string code, long? excludeId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM mat.Material WHERE TenantId = @tenantId AND MaterialCode = @code AND IsDeleted = 0 AND (@excludeId IS NULL OR Id <> @excludeId)",
            new { tenantId, code, excludeId }) > 0;

    public Task<long> InsertAsync(long tenantId, MaterialInput i, string key, long userId) =>
        ScalarAsync<long>("""
            INSERT mat.Material(TenantId, MaterialCode, MaterialName, EnglishName, CategoryId, GroupId, Specification, BrandId, ManufacturerId, OriginCountryId,
                BaseUomId, StandardDescription, TechnicalSpecification, IsStockItem, TrackLot, TrackSerial, NormalizedKey, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @MaterialCode, @MaterialName, @EnglishName, @CategoryId, @GroupId, @Specification, @BrandId, @ManufacturerId, @OriginCountryId,
                @BaseUomId, @StandardDescription, @TechnicalSpecification, @IsStockItem, @TrackLot, @TrackSerial, @key, @userId)
            """, new { tenantId, i.MaterialCode, i.MaterialName, i.EnglishName, i.CategoryId, i.GroupId, i.Specification, i.BrandId, i.ManufacturerId, i.OriginCountryId,
                i.BaseUomId, i.StandardDescription, i.TechnicalSpecification, i.IsStockItem, i.TrackLot, i.TrackSerial, key, userId });

    public async Task<bool> UpdateAsync(long tenantId, long id, MaterialInput i, string key, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE mat.Material SET MaterialCode = @MaterialCode, MaterialName = @MaterialName, EnglishName = @EnglishName, CategoryId = @CategoryId, GroupId = @GroupId,
                Specification = @Specification, BrandId = @BrandId, ManufacturerId = @ManufacturerId, OriginCountryId = @OriginCountryId, BaseUomId = @BaseUomId,
                StandardDescription = @StandardDescription, TechnicalSpecification = @TechnicalSpecification, IsStockItem = @IsStockItem, TrackLot = @TrackLot,
                TrackSerial = @TrackSerial, NormalizedKey = @key, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE TenantId = @tenantId AND Id = @id AND RowVersion = @rowVersion AND IsDeleted = 0
            """, new { tenantId, id, rowVersion, i.MaterialCode, i.MaterialName, i.EnglishName, i.CategoryId, i.GroupId, i.Specification, i.BrandId, i.ManufacturerId,
                i.OriginCountryId, i.BaseUomId, i.StandardDescription, i.TechnicalSpecification, i.IsStockItem, i.TrackLot, i.TrackSerial, key, userId }) == 1;

    public Task SetStatusAsync(long tenantId, long id, string status, long userId) =>
        ExecAsync("UPDATE mat.Material SET Status = @status, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE TenantId = @tenantId AND Id = @id",
            new { tenantId, id, status, userId });

    public async Task<bool> IsReferencedAsync(long id) =>
        await ScalarAsync<int>("""
            SELECT CASE WHEN EXISTS (SELECT 1 FROM est.BoqItem WHERE MaterialId = @id) OR EXISTS (SELECT 1 FROM est.EstimateLine WHERE MaterialId = @id)
                OR EXISTS (SELECT 1 FROM mat.PriceHistory WHERE MaterialId = @id) OR EXISTS (SELECT 1 FROM sup.VendorMaterial WHERE MaterialId = @id)
                OR EXISTS (SELECT 1 FROM pur.PurchasePlanLine WHERE MaterialId = @id) OR EXISTS (SELECT 1 FROM pur.PurchaseRequestLine WHERE MaterialId = @id)
                OR EXISTS (SELECT 1 FROM pur.RfqLine WHERE MaterialId = @id) OR EXISTS (SELECT 1 FROM pur.PurchaseOrderLine WHERE MaterialId = @id)
                OR EXISTS (SELECT 1 FROM inv.StockDocumentLine WHERE MaterialId = @id) OR EXISTS (SELECT 1 FROM inv.StockLedger WHERE MaterialId = @id)
            THEN 1 ELSE 0 END
            """, new { id }) == 1;

    public Task SoftDeleteAsync(long tenantId, long id, long userId) =>
        ExecAsync("UPDATE mat.Material SET IsDeleted = 1, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE TenantId = @tenantId AND Id = @id", new { tenantId, id, userId });

    public Task<string?> CategoryCodeAsync(long tenantId, long categoryId) =>
        FirstAsync<string?>("SELECT CategoryCode FROM mat.Category WHERE TenantId = @tenantId AND Id = @categoryId AND IsDeleted = 0", new { tenantId, categoryId });

    public async Task<bool> GroupInCategoryAsync(long tenantId, long groupId, long categoryId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM mat.MaterialGroup WHERE TenantId = @tenantId AND Id = @groupId AND CategoryId = @categoryId AND IsDeleted = 0",
            new { tenantId, groupId, categoryId }) > 0;

    public async Task<bool> BrandExistsAsync(long tenantId, long id) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM mat.Brand WHERE TenantId = @tenantId AND Id = @id AND IsDeleted = 0", new { tenantId, id }) > 0;

    public async Task<bool> ManufacturerExistsAsync(long tenantId, long id) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM mat.Manufacturer WHERE TenantId = @tenantId AND Id = @id AND IsDeleted = 0", new { tenantId, id }) > 0;

    public async Task<bool> CountryExistsAsync(long id) => await ScalarAsync<int>("SELECT COUNT(*) FROM core.Country WHERE Id = @id", new { id }) > 0;

    public async Task<bool> UomUsableAsync(long tenantId, long id) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM mat.Uom WHERE Id = @id AND (TenantId IS NULL OR TenantId = @tenantId)", new { tenantId, id }) > 0;

    public Task<string?> ClassificationSystemCodeAsync(long id) => FirstAsync<string?>("SELECT SystemCode FROM mat.ClassificationSystem WHERE Id = @id", new { id });

    public Task<long?> FindCurrencyIdAsync(string code) => FirstAsync<long?>("SELECT Id FROM core.Currency WHERE CurrencyCode = @code", new { code });

    public Task<MaterialCodeDto?> GetCodeAsync(long tenantId, long materialId, long codeId) =>
        FirstAsync<MaterialCodeDto?>($"{CodeSelect} WHERE mc.Id = @codeId AND mc.MaterialId = @materialId AND mc.TenantId = @tenantId", new { tenantId, materialId, codeId });

    public async Task<bool> CodeMappingExistsAsync(long materialId, MaterialCodeInput i, long? companyId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM mat.MaterialCode
            WHERE MaterialId = @materialId AND CodeType = @CodeType AND Code = @Code
              AND ISNULL(CompanyId, 0) = ISNULL(@companyId, 0) AND ISNULL(PartnerId, 0) = ISNULL(@PartnerId, 0)
              AND ISNULL(ClassificationSystemId, 0) = ISNULL(@ClassificationSystemId, 0)
            """, new { materialId, i.CodeType, i.Code, companyId, i.PartnerId, i.ClassificationSystemId }) > 0;

    public Task<long> InsertCodeAsync(long tenantId, long materialId, MaterialCodeInput i, long? companyId, long userId) =>
        ScalarAsync<long>("""
            INSERT mat.MaterialCode(TenantId, MaterialId, CodeType, Code, CompanyId, PartnerId, ManufacturerId, ClassificationSystemId, IsVerified, Note, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @materialId, @CodeType, @Code, @companyId, @PartnerId, @ManufacturerId, @ClassificationSystemId, 0, @Note, @userId)
            """, new { tenantId, materialId, i.CodeType, i.Code, companyId, i.PartnerId, i.ManufacturerId, i.ClassificationSystemId, i.Note, userId });

    public Task VerifyCodeAsync(long codeId, long userId) =>
        ExecAsync("UPDATE mat.MaterialCode SET IsVerified = 1, VerifiedBy = @userId, VerifiedAt = sysutcdatetime(), UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @codeId",
            new { codeId, userId });

    public Task DeleteCodeAsync(long codeId) => ExecAsync("DELETE FROM mat.MaterialCode WHERE Id = @codeId", new { codeId });

    public Task<long> InsertPriceAsync(long tenantId, long materialId, ManualPriceInput i, long currencyId) =>
        ScalarAsync<long>("""
            INSERT mat.PriceHistory(TenantId, MaterialId, PartnerId, UomId, UnitPrice, CurrencyId, PriceDate, SourceType, ProjectId)
            OUTPUT inserted.Id VALUES (@tenantId, @materialId, @PartnerId, @UomId, @UnitPrice, @currencyId, @PriceDate, @SourceType, @ProjectId)
            """, new { tenantId, materialId, i.PartnerId, i.UomId, i.UnitPrice, currencyId, i.PriceDate, i.SourceType, i.ProjectId });

    public async Task<IReadOnlyList<PriceDto>> PricesAsync(long tenantId, long materialId, int take) =>
        (await QueryAsync<PriceDto>($"SELECT TOP (@take) x.* FROM ({PriceSelect} WHERE ph.MaterialId = @materialId AND ph.TenantId = @tenantId) x ORDER BY x.PriceDate DESC, x.Id DESC",
            new { tenantId, materialId, take })).ToList();

    public Task<long> InsertCategoryAsync(long tenantId, CategoryInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT mat.Category(TenantId, CategoryCode, CategoryName, EnglishName, SortOrder, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @CategoryCode, @CategoryName, @EnglishName, @SortOrder, @userId)
            """, new { tenantId, i.CategoryCode, i.CategoryName, i.EnglishName, i.SortOrder, userId });

    public async Task<bool> UpdateCategoryAsync(long tenantId, long id, CategoryInput i, long userId) =>
        await ExecAsync("""
            UPDATE mat.Category SET CategoryCode = @CategoryCode, CategoryName = @CategoryName, EnglishName = @EnglishName, SortOrder = @SortOrder,
                UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE TenantId = @tenantId AND Id = @id AND IsDeleted = 0
            """, new { tenantId, id, i.CategoryCode, i.CategoryName, i.EnglishName, i.SortOrder, userId }) == 1;

    public Task<long> InsertGroupAsync(long tenantId, GroupInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT mat.MaterialGroup(TenantId, CategoryId, GroupCode, GroupName, EnglishName, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @CategoryId, @GroupCode, @GroupName, @EnglishName, @userId)
            """, new { tenantId, i.CategoryId, i.GroupCode, i.GroupName, i.EnglishName, userId });

    public Task<long> InsertBrandAsync(long tenantId, BrandInput i, long userId) =>
        ScalarAsync<long>("INSERT mat.Brand(TenantId, BrandName, ManufacturerId, CreatedBy) OUTPUT inserted.Id VALUES (@tenantId, @BrandName, @ManufacturerId, @userId)",
            new { tenantId, i.BrandName, i.ManufacturerId, userId });

    public Task<long> InsertManufacturerAsync(long tenantId, ManufacturerInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT mat.Manufacturer(TenantId, ManufacturerName, CountryId, PartnerId, Website, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @ManufacturerName, @CountryId, @PartnerId, @Website, @userId)
            """, new { tenantId, i.ManufacturerName, i.CountryId, i.PartnerId, i.Website, userId });

    public Task<long> InsertUomAsync(long tenantId, UomInput i) =>
        ScalarAsync<long>("INSERT mat.Uom(TenantId, UomCode, UomName, UomType) OUTPUT inserted.Id VALUES (@tenantId, @UomCode, @UomName, @UomType)",
            new { tenantId, i.UomCode, i.UomName, i.UomType });

    public async Task<IReadOnlyList<UomConversionDto>> ConversionsAsync(long tenantId, long? materialId) =>
        (await QueryAsync<UomConversionDto>("""
            SELECT c.Id, c.MaterialId, m.MaterialCode, m.MaterialName, c.FromUomId, f.UomCode AS FromUomCode, c.ToUomId, t.UomCode AS ToUomCode, c.Factor
            FROM mat.UomConversion c JOIN mat.Uom f ON f.Id = c.FromUomId JOIN mat.Uom t ON t.Id = c.ToUomId LEFT JOIN mat.Material m ON m.Id = c.MaterialId
            WHERE c.TenantId = @tenantId AND (@materialId IS NULL OR c.MaterialId = @materialId OR c.MaterialId IS NULL)
            ORDER BY CASE WHEN c.MaterialId IS NULL THEN 0 ELSE 1 END, m.MaterialCode, f.UomCode, t.UomCode
            """, new { tenantId, materialId })).ToList();

    public Task<long> InsertConversionAsync(long tenantId, UomConversionInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT mat.UomConversion(TenantId, MaterialId, FromUomId, ToUomId, Factor, CreatedBy) OUTPUT inserted.Id
            VALUES (@tenantId, @MaterialId, @FromUomId, @ToUomId, @Factor, @userId)
            """, new { tenantId, i.MaterialId, i.FromUomId, i.ToUomId, i.Factor, userId });

    public async Task<bool> DeleteConversionAsync(long tenantId, long id) =>
        await ExecAsync("DELETE mat.UomConversion WHERE Id = @id AND TenantId = @tenantId", new { tenantId, id }) == 1;

    public async Task<bool> MaterialExistsAsync(long tenantId, long id) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM mat.Material WHERE Id = @id AND TenantId = @tenantId AND IsDeleted = 0", new { tenantId, id }) > 0;

    public async Task<(string From, string To)?> UomCodesAsync(long fromUomId, long toUomId) =>
        await FirstAsync<(string, string)?>("""
            SELECT f.UomCode, t.UomCode FROM mat.Uom f CROSS JOIN mat.Uom t WHERE f.Id = @fromUomId AND t.Id = @toUomId
            """, new { fromUomId, toUomId });

    public async Task<IReadOnlyList<Conbase.Application.Carbon.UomConversionRow>> MaterialConversionsAsync(long tenantId, long materialId) =>
        (await QueryAsync<Conbase.Application.Carbon.UomConversionRow>("""
            SELECT c.MaterialId, f.UomCode AS FromUom, t.UomCode AS ToUom, CAST(c.Factor AS decimal(28,10)) AS Factor
            FROM mat.UomConversion c JOIN mat.Uom f ON f.Id = c.FromUomId JOIN mat.Uom t ON t.Id = c.ToUomId
            WHERE c.TenantId = @tenantId AND (c.MaterialId = @materialId OR c.MaterialId IS NULL) AND c.Factor > 0
            """, new { tenantId, materialId })).ToList();
}
