using Conbase.Application.Abstractions;
using Conbase.Application.Vendors;
using Conbase.Infrastructure.Data;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class VendorRepository(IDbSession db) : RepositoryBase(db), IVendorRepository
{
    public Task<long?> FindTenantIdAsync(string tenantCode) =>
        FirstAsync<long?>("SELECT Id FROM core.Tenant WHERE TenantCode = @tenantCode AND Status = N'ACTIVE'", new { tenantCode });

    public async Task<bool> HasOpenRegistrationAsync(long tenantId, string taxCode) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM sup.VendorRegistration WHERE TenantId = @tenantId AND TaxCode = @taxCode AND Status = N'SUBMITTED' AND IsDeleted = 0",
            new { tenantId, taxCode }) > 0;

    public Task<long> InsertRegistrationAsync(long tenantId, string registrationNo, VendorRegistrationInput i) =>
        ScalarAsync<long>("""
            INSERT sup.VendorRegistration(TenantId, RegistrationNo, CompanyName, TaxCode, Email, Phone, Address, VendorType, Description)
            OUTPUT inserted.Id VALUES (@tenantId, @registrationNo, @CompanyName, @TaxCode, @Email, @Phone, @Address, @VendorType, @Description)
            """, new { tenantId, registrationNo, i.CompanyName, i.TaxCode, i.Email, i.Phone, i.Address, i.VendorType, i.Description });

    private const string RegistrationSelect = """
        SELECT r.Id, r.RegistrationNo, r.CompanyName, r.TaxCode, r.Email, r.Phone, r.Address, r.VendorType, r.Description, r.CreatedAt,
               u.FullName AS ReviewedByName, r.ReviewedAt, r.PartnerId, p.PartnerName, r.Status
        FROM sup.VendorRegistration r
        LEFT JOIN core.AppUser u ON u.Id = r.ReviewedBy
        LEFT JOIN core.Partner p ON p.Id = r.PartnerId
        """;

    public async Task<PagedResult<VendorRegistrationDto>> ListRegistrationsAsync(long tenantId, ListQuery q)
    {
        const string where = """
            r.TenantId = @tenantId AND r.IsDeleted = 0 AND (@status IS NULL OR r.Status = @status)
            AND (@search IS NULL OR r.CompanyName LIKE @search OR r.TaxCode LIKE @search OR r.RegistrationNo LIKE @search OR r.Email LIKE @search)
            """;
        var p = new { tenantId, status = q.Status, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM sup.VendorRegistration r WHERE {where}", p);
        var items = await QueryAsync<VendorRegistrationDto>($"""
            {RegistrationSelect} WHERE {where}
            ORDER BY CASE WHEN r.Status = N'SUBMITTED' THEN 0 ELSE 1 END, r.CreatedAt DESC, r.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<VendorRegistrationDto>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<VendorRegistrationDto?> GetRegistrationForUpdateAsync(long tenantId, long id) =>
        FirstAsync<VendorRegistrationDto?>($"""
            {RegistrationSelect.Replace("FROM sup.VendorRegistration r", "FROM sup.VendorRegistration r WITH (UPDLOCK, ROWLOCK)")}
            WHERE r.TenantId = @tenantId AND r.Id = @id AND r.IsDeleted = 0
            """, new { tenantId, id });

    public Task CompleteRegistrationAsync(long id, string status, long? partnerId, long reviewerId) =>
        ExecAsync("""
            UPDATE sup.VendorRegistration SET Status = @status, PartnerId = @partnerId, ReviewedBy = @reviewerId, ReviewedAt = sysutcdatetime(),
                UpdatedAt = sysutcdatetime(), UpdatedBy = @reviewerId
            WHERE Id = @id
            """, new { id, status, partnerId, reviewerId });

    public Task SetPartnerVendorFlagsAsync(long tenantId, long partnerId, bool supplier, bool subcontractor, long userId) =>
        ExecAsync("""
            UPDATE core.Partner SET IsSupplier = CASE WHEN @supplier = 1 THEN 1 ELSE IsSupplier END,
                IsSubcontractor = CASE WHEN @subcontractor = 1 THEN 1 ELSE IsSubcontractor END, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE TenantId = @tenantId AND Id = @partnerId
            """, new { tenantId, partnerId, supplier, subcontractor, userId });

    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["partnerCode"] = "p.PartnerCode", ["partnerName"] = "p.PartnerName", ["approvalStatus"] = "vp.ApprovalStatus",
    };

    public async Task<PagedResult<VendorListItem>> ListAsync(long tenantId, VendorQuery q, DateOnly today)
    {
        const string where = """
            p.TenantId = @tenantId AND p.IsDeleted = 0 AND (p.IsSupplier = 1 OR p.IsSubcontractor = 1)
            AND (@kind IS NULL OR (@kind = N'SUPPLIER' AND p.IsSupplier = 1) OR (@kind = N'SUBCONTRACTOR' AND p.IsSubcontractor = 1))
            AND (@approval IS NULL OR (@approval = N'NONE' AND vp.Id IS NULL) OR vp.ApprovalStatus = @approval)
            AND (@search IS NULL OR p.PartnerCode LIKE @search OR p.PartnerName LIKE @search OR p.TaxCode LIKE @search)
            """;
        const string from = "FROM core.Partner p LEFT JOIN sup.VendorProfile vp ON vp.PartnerId = p.Id AND vp.IsDeleted = 0";
        var p = new { tenantId, kind = q.Kind, approval = q.Approval, search = Like(q.Search), today, soon = today.AddDays(30), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var items = await QueryAsync<VendorListItem>($"""
            SELECT p.Id AS PartnerId, p.PartnerCode, p.PartnerName, p.TaxCode, p.IsSupplier, p.IsSubcontractor, p.Status AS PartnerStatus, vp.ApprovalStatus,
                   (SELECT COUNT(*) FROM sup.VendorLegalDocument d WHERE d.PartnerId = p.Id) AS LegalDocuments,
                   (SELECT COUNT(*) FROM sup.VendorLegalDocument d WHERE d.PartnerId = p.Id AND d.ExpiryDate >= @today AND d.ExpiryDate <= @soon) AS ExpiringDocuments,
                   (SELECT COUNT(*) FROM sup.VendorLegalDocument d WHERE d.PartnerId = p.Id AND d.ExpiryDate < @today) AS ExpiredDocuments,
                   (SELECT COUNT(*) FROM sup.VendorMaterial vm WHERE vm.PartnerId = p.Id AND vm.IsActive = 1) AS Materials,
                   (SELECT COUNT(*) FROM core.AppUser u WHERE u.PartnerId = p.Id AND u.IsDeleted = 0 AND u.UserType IN (N'SUPPLIER', N'SUBCONTRACTOR')) AS PortalUsers
            {from} WHERE {where} ORDER BY {q.ResolveSort(Sorts, "p.PartnerName")}, p.Id OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<VendorListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private sealed record Head(long PartnerId, string PartnerCode, string PartnerName, string? TaxCode, string? Address, string? Phone, string? Email,
        bool IsSupplier, bool IsSubcontractor, string PartnerStatus);

    public async Task<VendorDetail?> GetAsync(long tenantId, long partnerId)
    {
        using var g = await MultiAsync($"""
            SELECT p.Id AS PartnerId, p.PartnerCode, p.PartnerName, p.TaxCode, p.Address, p.Phone, p.Email, p.IsSupplier, p.IsSubcontractor, p.Status AS PartnerStatus
            FROM core.Partner p WHERE p.TenantId = @tenantId AND p.Id = @partnerId AND p.IsDeleted = 0 AND (p.IsSupplier = 1 OR p.IsSubcontractor = 1);

            SELECT vp.Id, vp.EstablishedYear, vp.CharterCapital, vp.EmployeeCount, vp.SupplyCapacity, vp.ServiceAreas, vp.Certifications, vp.ApprovalStatus,
                   u.FullName AS ApprovedByName, vp.ApprovedAt, {RowVersionB64("vp.RowVersion")} AS RowVersion
            FROM sup.VendorProfile vp LEFT JOIN core.AppUser u ON u.Id = vp.ApprovedBy
            WHERE vp.PartnerId = @partnerId AND vp.TenantId = @tenantId AND vp.IsDeleted = 0;

            SELECT d.Id, d.DocType, d.DocNo, d.IssueDate, d.ExpiryDate, d.DocumentId, doc.Title AS DocumentTitle, u.FullName AS VerifiedByName, d.VerifiedAt, d.CreatedAt
            FROM sup.VendorLegalDocument d LEFT JOIN doc.Document doc ON doc.Id = d.DocumentId LEFT JOIN core.AppUser u ON u.Id = d.VerifiedBy
            WHERE d.PartnerId = @partnerId AND d.TenantId = @tenantId ORDER BY d.ExpiryDate, d.Id;

            SELECT vm.Id, vm.MaterialId, m.MaterialCode, m.MaterialName, uo.UomCode AS BaseUomCode, vm.VendorMaterialCode, vm.LeadTimeDays, vm.MinOrderQty, vm.IsActive
            FROM sup.VendorMaterial vm JOIN mat.Material m ON m.Id = vm.MaterialId JOIN mat.Uom uo ON uo.Id = m.BaseUomId
            WHERE vm.PartnerId = @partnerId AND vm.TenantId = @tenantId ORDER BY m.MaterialCode;

            SELECT vt.Id, vt.TradeId, lv.ValueName AS TradeName, vt.ExperienceYears, vt.MaxContractValue
            FROM sup.VendorTrade vt JOIN core.LookupValue lv ON lv.Id = vt.TradeId
            WHERE vt.PartnerId = @partnerId AND vt.TenantId = @tenantId ORDER BY lv.SortOrder;

            SELECT u.Id, u.UserName, u.FullName, u.Email, u.UserType, u.Status, u.LastLoginAt
            FROM core.AppUser u WHERE u.TenantId = @tenantId AND u.PartnerId = @partnerId AND u.IsDeleted = 0 AND u.UserType IN (N'SUPPLIER', N'SUBCONTRACTOR')
            ORDER BY u.UserName;
            """, new { tenantId, partnerId });
        var h = await g.ReadFirstOrDefaultAsync<Head>();
        if (h is null) return null;
        var profile = await g.ReadFirstOrDefaultAsync<VendorProfileDto>();
        var docs = (await g.ReadAsync<LegalDocumentDto>()).ToList();
        var materials = (await g.ReadAsync<VendorMaterialDto>()).ToList();
        var trades = (await g.ReadAsync<VendorTradeDto>()).ToList();
        var portalUsers = (await g.ReadAsync<PortalUserDto>()).ToList();
        return new VendorDetail(h.PartnerId, h.PartnerCode, h.PartnerName, h.TaxCode, h.Address, h.Phone, h.Email, h.IsSupplier, h.IsSubcontractor, h.PartnerStatus,
            profile, docs, materials, trades, portalUsers);
    }

    public Task<long?> ProfileIdAsync(long partnerId) =>
        FirstAsync<long?>("SELECT Id FROM sup.VendorProfile WHERE PartnerId = @partnerId AND IsDeleted = 0", new { partnerId });

    public Task<long> InsertProfileAsync(long tenantId, long partnerId, VendorProfileInput i, string approvalStatus, long userId) =>
        ScalarAsync<long>("""
            INSERT sup.VendorProfile(TenantId, PartnerId, EstablishedYear, CharterCapital, EmployeeCount, SupplyCapacity, ServiceAreas, Certifications,
                ApprovalStatus, ApprovedBy, ApprovedAt, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @partnerId, @EstablishedYear, @CharterCapital, @EmployeeCount, @SupplyCapacity, @ServiceAreas, @Certifications, @approvalStatus,
                CASE WHEN @approvalStatus = N'APPROVED' THEN @userId END, CASE WHEN @approvalStatus = N'APPROVED' THEN sysutcdatetime() END, @userId)
            """, new { tenantId, partnerId, i.EstablishedYear, i.CharterCapital, i.EmployeeCount, i.SupplyCapacity, i.ServiceAreas, i.Certifications, approvalStatus, userId });

    public async Task<bool> UpdateProfileAsync(long tenantId, long partnerId, VendorProfileInput i, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE sup.VendorProfile SET EstablishedYear = @EstablishedYear, CharterCapital = @CharterCapital, EmployeeCount = @EmployeeCount,
                SupplyCapacity = @SupplyCapacity, ServiceAreas = @ServiceAreas, Certifications = @Certifications, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE TenantId = @tenantId AND PartnerId = @partnerId AND RowVersion = @rowVersion AND IsDeleted = 0
            """, new { tenantId, partnerId, rowVersion, i.EstablishedYear, i.CharterCapital, i.EmployeeCount, i.SupplyCapacity, i.ServiceAreas, i.Certifications, userId }) == 1;

    public Task SetApprovalAsync(long tenantId, long partnerId, string status, long userId) =>
        ExecAsync("""
            UPDATE sup.VendorProfile SET ApprovalStatus = @status, ApprovedBy = @userId, ApprovedAt = sysutcdatetime(), UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE TenantId = @tenantId AND PartnerId = @partnerId AND IsDeleted = 0
            """, new { tenantId, partnerId, status, userId });

    public Task<long> InsertLegalDocumentAsync(long tenantId, long partnerId, LegalDocumentInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT sup.VendorLegalDocument(TenantId, PartnerId, DocType, DocNo, IssueDate, ExpiryDate, DocumentId, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @partnerId, @DocType, @DocNo, @IssueDate, @ExpiryDate, @DocumentId, @userId)
            """, new { tenantId, partnerId, i.DocType, i.DocNo, i.IssueDate, i.ExpiryDate, i.DocumentId, userId });

    public Task<LegalDocumentDto?> GetLegalDocumentAsync(long partnerId, long id) =>
        FirstAsync<LegalDocumentDto?>("""
            SELECT d.Id, d.DocType, d.DocNo, d.IssueDate, d.ExpiryDate, d.DocumentId, doc.Title AS DocumentTitle, u.FullName AS VerifiedByName, d.VerifiedAt, d.CreatedAt
            FROM sup.VendorLegalDocument d LEFT JOIN doc.Document doc ON doc.Id = d.DocumentId LEFT JOIN core.AppUser u ON u.Id = d.VerifiedBy
            WHERE d.PartnerId = @partnerId AND d.Id = @id
            """, new { partnerId, id });

    public Task VerifyLegalDocumentAsync(long id, long userId) =>
        ExecAsync("UPDATE sup.VendorLegalDocument SET VerifiedBy = @userId, VerifiedAt = sysutcdatetime(), UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id",
            new { id, userId });

    public Task DeleteLegalDocumentAsync(long id) => ExecAsync("DELETE FROM sup.VendorLegalDocument WHERE Id = @id", new { id });

    public async Task<bool> DocumentBelongsToPartnerAsync(long tenantId, long documentId, long partnerId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM doc.Document WHERE TenantId = @tenantId AND Id = @documentId AND PartnerId = @partnerId AND IsDeleted = 0",
            new { tenantId, documentId, partnerId }) > 0;

    public async Task<IReadOnlyList<ExpiringDocumentDto>> ExpiringDocumentsAsync(long tenantId, DateOnly today, int days) =>
        (await QueryAsync<ExpiringDocumentDto>("""
            SELECT d.Id, d.PartnerId, p.PartnerName, d.DocType, d.DocNo, d.ExpiryDate, DATEDIFF(day, @today, d.ExpiryDate) AS DaysLeft
            FROM sup.VendorLegalDocument d JOIN core.Partner p ON p.Id = d.PartnerId
            WHERE d.TenantId = @tenantId AND p.IsDeleted = 0 AND d.ExpiryDate IS NOT NULL AND d.ExpiryDate <= @until
            ORDER BY d.ExpiryDate, p.PartnerName
            """, new { tenantId, today, until = today.AddDays(days) })).ToList();

    public async Task<bool> MaterialActiveAsync(long tenantId, long materialId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM mat.Material WHERE TenantId = @tenantId AND Id = @materialId AND IsDeleted = 0 AND Status = N'ACTIVE'",
            new { tenantId, materialId }) > 0;

    public async Task<bool> VendorMaterialExistsAsync(long partnerId, long materialId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM sup.VendorMaterial WHERE PartnerId = @partnerId AND MaterialId = @materialId", new { partnerId, materialId }) > 0;

    public Task<long> InsertVendorMaterialAsync(long tenantId, long partnerId, VendorMaterialInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT sup.VendorMaterial(TenantId, PartnerId, MaterialId, VendorMaterialCode, LeadTimeDays, MinOrderQty, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @partnerId, @MaterialId, @VendorMaterialCode, @LeadTimeDays, @MinOrderQty, @userId)
            """, new { tenantId, partnerId, i.MaterialId, i.VendorMaterialCode, i.LeadTimeDays, i.MinOrderQty, userId });

    public async Task<bool> DeleteVendorMaterialAsync(long partnerId, long id) =>
        await ExecAsync("DELETE FROM sup.VendorMaterial WHERE PartnerId = @partnerId AND Id = @id", new { partnerId, id }) == 1;

    public async Task<bool> TradeValidAsync(long tenantId, long tradeId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM core.LookupValue v JOIN core.LookupType t ON t.Id = v.LookupTypeId
            WHERE v.Id = @tradeId AND t.TypeCode = N'TRADE' AND v.IsActive = 1 AND (v.TenantId IS NULL OR v.TenantId = @tenantId)
            """, new { tenantId, tradeId }) > 0;

    public Task<long> UpsertTradeAsync(long tenantId, long partnerId, VendorTradeInput i, long userId) =>
        ScalarAsync<long>("""
            MERGE sup.VendorTrade WITH (HOLDLOCK) AS t
            USING (SELECT @partnerId AS PartnerId, @TradeId AS TradeId) AS s ON t.PartnerId = s.PartnerId AND t.TradeId = s.TradeId
            WHEN MATCHED THEN UPDATE SET ExperienceYears = @ExperienceYears, MaxContractValue = @MaxContractValue, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHEN NOT MATCHED THEN INSERT (TenantId, PartnerId, TradeId, ExperienceYears, MaxContractValue, CreatedBy)
                 VALUES (@tenantId, @partnerId, @TradeId, @ExperienceYears, @MaxContractValue, @userId)
            OUTPUT inserted.Id;
            """, new { tenantId, partnerId, i.TradeId, i.ExperienceYears, i.MaxContractValue, userId });

    public Task<PortalIdentity?> GetPortalIdentityAsync(long tenantId, long userId) =>
        FirstAsync<PortalIdentity?>("""
            SELECT u.Id AS UserId, u.TenantId, u.PartnerId, u.FullName, u.UserType
            FROM core.AppUser u JOIN core.Partner p ON p.Id = u.PartnerId
            WHERE u.TenantId = @tenantId AND u.Id = @userId AND u.IsDeleted = 0 AND u.Status = N'ACTIVE'
              AND u.UserType IN (N'SUPPLIER', N'SUBCONTRACTOR') AND p.IsDeleted = 0 AND p.Status = N'ACTIVE'
            """, new { tenantId, userId });
}
