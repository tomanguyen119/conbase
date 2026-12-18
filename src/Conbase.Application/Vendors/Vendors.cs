using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Partners;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Vendors;

// ------------------------------------------------------------------ DTOs
public sealed record VendorRegistrationInput(string? TenantCode, string CompanyName, string TaxCode, string Email, string? Phone, string? Address,
    string VendorType, string? Description);
public sealed record VendorRegistrationReceipt(string RegistrationNo, string Message);

public sealed record VendorRegistrationDto(long Id, string RegistrationNo, string CompanyName, string TaxCode, string Email, string? Phone, string? Address,
    string VendorType, string? Description, DateTime CreatedAt, string? ReviewedByName, DateTime? ReviewedAt, long? PartnerId, string? PartnerName, string Status);

public sealed record ApproveRegistrationInput(bool CreatePortalUser, string? UserName, string? FullName);
public sealed record ApproveRegistrationResult(long PartnerId, string PartnerCode, long? PortalUserId, string? PortalUserName,
    /// <summary>Shown once to the reviewer to hand over through a secure channel; stored only as a hash. Must be changed at first login.</summary>
    string? TemporaryPassword);
public sealed record RejectInput(string Reason);

public sealed class VendorQuery : ListQuery
{
    /// <summary>PENDING | APPROVED | REJECTED | SUSPENDED | NONE (no profile yet)</summary>
    public string? Approval { get; set; }
    public string? Kind { get; set; } // SUPPLIER | SUBCONTRACTOR
}

public sealed record VendorListItem(long PartnerId, string PartnerCode, string PartnerName, string? TaxCode, bool IsSupplier, bool IsSubcontractor,
    string PartnerStatus, string? ApprovalStatus, int LegalDocuments, int ExpiringDocuments, int ExpiredDocuments, int Materials, int PortalUsers);

public sealed record VendorProfileDto(long Id, short? EstablishedYear, decimal? CharterCapital, int? EmployeeCount, string? SupplyCapacity, string? ServiceAreas,
    string? Certifications, string ApprovalStatus, string? ApprovedByName, DateTime? ApprovedAt, string RowVersion);
public sealed record LegalDocumentDto(long Id, string DocType, string? DocNo, DateOnly? IssueDate, DateOnly? ExpiryDate, long? DocumentId, string? DocumentTitle,
    string? VerifiedByName, DateTime? VerifiedAt, DateTime CreatedAt);
public sealed record VendorMaterialDto(long Id, long MaterialId, string MaterialCode, string MaterialName, string BaseUomCode, string? VendorMaterialCode,
    int? LeadTimeDays, decimal? MinOrderQty, bool IsActive);
public sealed record VendorTradeDto(long Id, long TradeId, string TradeName, int? ExperienceYears, decimal? MaxContractValue);
public sealed record PortalUserDto(long Id, string UserName, string FullName, string Email, string UserType, string Status, DateTime? LastLoginAt);

public sealed record VendorDetail(long PartnerId, string PartnerCode, string PartnerName, string? TaxCode, string? Address, string? Phone, string? Email,
    bool IsSupplier, bool IsSubcontractor, string PartnerStatus, VendorProfileDto? Profile, IReadOnlyList<LegalDocumentDto> LegalDocuments,
    IReadOnlyList<VendorMaterialDto> Materials, IReadOnlyList<VendorTradeDto> Trades, IReadOnlyList<PortalUserDto> PortalUsers);

public sealed record VendorProfileInput(short? EstablishedYear, decimal? CharterCapital, int? EmployeeCount, string? SupplyCapacity, string? ServiceAreas,
    string? Certifications, string? RowVersion);
public sealed record VendorApprovalInput(string Status, string? Note);
public sealed record LegalDocumentInput(string DocType, string? DocNo, DateOnly? IssueDate, DateOnly? ExpiryDate, long? DocumentId);
public sealed record VendorMaterialInput(long MaterialId, string? VendorMaterialCode, int? LeadTimeDays, decimal? MinOrderQty);
public sealed record VendorTradeInput(long TradeId, int? ExperienceYears, decimal? MaxContractValue);

public sealed record ExpiringDocumentDto(long Id, long PartnerId, string PartnerName, string DocType, string? DocNo, DateOnly ExpiryDate, int DaysLeft);

/// <summary>The supplier/subcontractor account behind a portal request (never an internal user).</summary>
public sealed record PortalIdentity(long UserId, long TenantId, long PartnerId, string FullName, string UserType);

public interface IVendorRepository
{
    Task<long?> FindTenantIdAsync(string tenantCode);
    Task<bool> HasOpenRegistrationAsync(long tenantId, string taxCode);
    Task<long> InsertRegistrationAsync(long tenantId, string registrationNo, VendorRegistrationInput input);
    Task<PagedResult<VendorRegistrationDto>> ListRegistrationsAsync(long tenantId, ListQuery q);
    Task<VendorRegistrationDto?> GetRegistrationForUpdateAsync(long tenantId, long id);
    Task CompleteRegistrationAsync(long id, string status, long? partnerId, long reviewerId);
    Task SetPartnerVendorFlagsAsync(long tenantId, long partnerId, bool supplier, bool subcontractor, long userId);

    Task<PagedResult<VendorListItem>> ListAsync(long tenantId, VendorQuery q, DateOnly today);
    Task<VendorDetail?> GetAsync(long tenantId, long partnerId);
    Task<long?> ProfileIdAsync(long partnerId);
    Task<long> InsertProfileAsync(long tenantId, long partnerId, VendorProfileInput input, string approvalStatus, long userId);
    Task<bool> UpdateProfileAsync(long tenantId, long partnerId, VendorProfileInput input, byte[] rowVersion, long userId);
    Task SetApprovalAsync(long tenantId, long partnerId, string status, long userId);

    Task<long> InsertLegalDocumentAsync(long tenantId, long partnerId, LegalDocumentInput input, long userId);
    Task<LegalDocumentDto?> GetLegalDocumentAsync(long partnerId, long id);
    Task VerifyLegalDocumentAsync(long id, long userId);
    Task DeleteLegalDocumentAsync(long id);
    Task<bool> DocumentBelongsToPartnerAsync(long tenantId, long documentId, long partnerId);
    Task<IReadOnlyList<ExpiringDocumentDto>> ExpiringDocumentsAsync(long tenantId, DateOnly today, int days);

    Task<bool> MaterialActiveAsync(long tenantId, long materialId);
    Task<bool> VendorMaterialExistsAsync(long partnerId, long materialId);
    Task<long> InsertVendorMaterialAsync(long tenantId, long partnerId, VendorMaterialInput input, long userId);
    Task<bool> DeleteVendorMaterialAsync(long partnerId, long id);
    Task<bool> TradeValidAsync(long tenantId, long tradeId);
    Task<long> UpsertTradeAsync(long tenantId, long partnerId, VendorTradeInput input, long userId);

    Task<PortalIdentity?> GetPortalIdentityAsync(long tenantId, long userId);
}

public sealed partial class VendorService(
    IVendorRepository repo, IPartnerRepository partners, IAdminRepository users, IPasswordHasher hasher, ICurrentUser me, IAuthorizationService authz,
    IDbSession db, IAuditService audit, INumberingService numbering, IClock clock, IBusinessEvents events)
{
    private static readonly string[] VendorTypes = ["SUPPLIER", "SUBCONTRACTOR", "BOTH"];
    private static readonly string[] Approvals = ["PENDING", "APPROVED", "REJECTED", "SUSPENDED"];
    public static readonly string[] LegalDocTypes = ["BUSINESS_LICENSE", "TAX_REGISTRATION", "ISO", "PERMIT", "FINANCIAL_STATEMENT", "INSURANCE", "OTHER"];

    [GeneratedRegex(@"^\d{10}(-\d{3})?$")] private static partial Regex TaxCodeRegex();

    // ------------------------------------------------------------ public self-registration (anonymous)
    /// <summary>
    /// Anonymous. The answer never reveals whether a tenant code exists or whether a tax code already has a pending file
    /// (audit PUB-1): input format errors are reported, everything else gets the same receipt. Unknown tenants and duplicate
    /// pending files are simply not stored – the earlier file stays under review.
    /// </summary>
    public async Task<VendorRegistrationReceipt> RegisterAsync(VendorRegistrationInput input)
    {
        // V083: the enterprise comes from the registration link (resolved by the API), not from a typed code
        if (string.IsNullOrWhiteSpace(input.TenantCode)) throw new ValidationException(Conbase.Application.Auth.TenantSiteResolver.NoEnterprise);
        var tenantCode = input.TenantCode.Trim();
        var taxCode = (input.TaxCode ?? "").Trim();
        if (!TaxCodeRegex().IsMatch(taxCode)) throw ValidationException.For("taxCode", "Mã số thuế gồm 10 chữ số (hoặc 10 số + '-' + 3 số chi nhánh).");
        if (!VendorTypes.Contains(input.VendorType)) throw ValidationException.For("vendorType", "Loại đăng ký không hợp lệ.");
        var clean = input with
        {
            CompanyName = AdminService.Required(input.CompanyName, "companyName"), TaxCode = taxCode, Email = AdminService.Email(input.Email, "email", true)!,
            Phone = AdminService.Optional(input.Phone, "phone", 30), Address = AdminService.Optional(input.Address, "address", 500),
            Description = AdminService.Optional(input.Description, "description", 4000),
        };
        var no = $"DK-{clock.UtcNow:yyyyMMdd}-{RandomNumberGenerator.GetHexString(6)}";
        var receipt = new VendorRegistrationReceipt(no, "Đã nhận hồ sơ đăng ký. Doanh nghiệp sẽ liên hệ qua e-mail sau khi thẩm định.");
        if (await repo.FindTenantIdAsync(tenantCode) is not { } tenantId) return receipt;
        if (await repo.HasOpenRegistrationAsync(tenantId, taxCode)) return receipt;
        await db.InTransactionAsync(() => repo.InsertRegistrationAsync(tenantId, no, clean));
        return receipt;
    }

    // ------------------------------------------------------------ review
    public async Task<PagedResult<VendorRegistrationDto>> ListRegistrationsAsync(ListQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Vendor.View);
        if (q.Status is not null && q.Status is not ("SUBMITTED" or "APPROVED" or "REJECTED")) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        return await repo.ListRegistrationsAsync(me.TenantId, q);
    }

    /// <summary>
    /// Approving links the registration to the partner with the same tax code (adding the supplier/subcontractor role) or creates it,
    /// creates an approved vendor profile and, optionally, a portal account that must change its password at first login.
    /// </summary>
    public async Task<ApproveRegistrationResult> ApproveRegistrationAsync(long id, ApproveRegistrationInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Vendor.Approve);
        return await db.InTransactionAsync(async () =>
        {
            var reg = await repo.GetRegistrationForUpdateAsync(me.TenantId, id) ?? throw new NotFoundException("Hồ sơ đăng ký", id);
            if (reg.Status != "SUBMITTED") throw new ConflictException("Hồ sơ đã được xử lý.", "REGISTRATION_CLOSED");
            var supplier = reg.VendorType is "SUPPLIER" or "BOTH";
            var subcontractor = reg.VendorType is "SUBCONTRACTOR" or "BOTH";

            long partnerId;
            if (await partners.FindByTaxCodeAsync(me.TenantId, reg.TaxCode, null) is { } existing)
            {
                partnerId = existing.Id;
                await repo.SetPartnerVendorFlagsAsync(me.TenantId, partnerId, supplier, subcontractor, me.UserId);
            }
            else
            {
                var code = await PartnerCodes.NextAsync(numbering, partners, me.TenantId);
                partnerId = await partners.InsertAsync(me.TenantId, new PartnerInput(code, reg.CompanyName, null, "ORGANIZATION", reg.TaxCode, reg.Address, null,
                    reg.Phone, reg.Email, null, null, false, false, supplier, subcontractor, false, reg.Description), me.UserId);
            }
            var partner = (await partners.GetAsync(me.TenantId, partnerId))!;
            if (partner.Status == "BLACKLISTED") throw new BusinessRuleException("PARTNER_BLACKLISTED", "Đối tác cùng mã số thuế đang trong danh sách đen.");

            if (await repo.ProfileIdAsync(partnerId) is null)
                await repo.InsertProfileAsync(me.TenantId, partnerId, new VendorProfileInput(null, null, null, null, null, null, null), "APPROVED", me.UserId);
            else
                await repo.SetApprovalAsync(me.TenantId, partnerId, "APPROVED", me.UserId);

            long? userId = null;
            string? userName = null, password = null;
            if (input.CreatePortalUser)
            {
                userName = (input.UserName ?? reg.TaxCode).Trim();
                if (!Regex.IsMatch(userName, "^[a-zA-Z0-9_.@-]{3,100}$")) throw ValidationException.For("userName", "Tên đăng nhập 3–100 ký tự (chữ, số, _ . @ -).");
                if (await users.UserNameOrEmailExistsAsync(me.TenantId, userName, reg.Email.ToUpperInvariant(), null))
                    throw new ConflictException("Tên đăng nhập hoặc e-mail đã có tài khoản.", "DUPLICATE_USER");
                password = GenerateTemporaryPassword();
                var account = new CreateUserInput(userName, AdminService.Optional(input.FullName, "fullName", 150) ?? reg.CompanyName, reg.Email, reg.Phone, password,
                    subcontractor && !supplier ? "SUBCONTRACTOR" : "SUPPLIER", partnerId, null, null, [me.CompanyId]);
                userId = await users.InsertUserAsync(me.TenantId, account, hasher.Hash(password), me.UserId);
                await users.SetUserCompaniesAsync(me.TenantId, userId.Value, [me.CompanyId]);
            }
            await repo.CompleteRegistrationAsync(id, "APPROVED", partnerId, me.UserId);
            await audit.WriteAsync("APPROVE_REGISTRATION", "sup.VendorRegistration", id, reg, new { partnerId, userId, userName });
            await events.PublishAsync(AiOs.BusinessEventTypes.SupplierRegistered, "core.Partner", partnerId,
                new { partnerId, partnerCode = partner.PartnerCode, companyName = reg.CompanyName, taxCode = reg.TaxCode, registrationId = id },
                null, $"supplier:{partnerId}:registered");
            return new ApproveRegistrationResult(partnerId, partner.PartnerCode, userId, userName, password);
        });
    }

    public async Task RejectRegistrationAsync(long id, RejectInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Vendor.Approve);
        var reason = AdminService.Required(input.Reason, "reason", 1000);
        await db.InTransactionAsync(async () =>
        {
            var reg = await repo.GetRegistrationForUpdateAsync(me.TenantId, id) ?? throw new NotFoundException("Hồ sơ đăng ký", id);
            if (reg.Status != "SUBMITTED") throw new ConflictException("Hồ sơ đã được xử lý.", "REGISTRATION_CLOSED");
            await repo.CompleteRegistrationAsync(id, "REJECTED", null, me.UserId);
            await audit.WriteAsync("REJECT_REGISTRATION", "sup.VendorRegistration", id, reg, new { reason });
        });
    }

    // ------------------------------------------------------------ vendor records
    public async Task<PagedResult<VendorListItem>> ListAsync(VendorQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Vendor.View);
        if (q.Approval is not null && !Approvals.Contains(q.Approval) && q.Approval != "NONE") throw ValidationException.For("approval", "Trạng thái duyệt không hợp lệ.");
        if (q.Kind is not null && q.Kind is not ("SUPPLIER" or "SUBCONTRACTOR")) throw ValidationException.For("kind", "Loại không hợp lệ.");
        return await repo.ListAsync(me.TenantId, q, clock.Today);
    }

    public async Task<VendorDetail> GetAsync(long partnerId)
    {
        await authz.EnsurePermissionAsync(Permissions.Vendor.View);
        return await repo.GetAsync(me.TenantId, partnerId) ?? throw new NotFoundException("Nhà cung cấp", partnerId);
    }

    public async Task<VendorDetail> SaveProfileAsync(long partnerId, VendorProfileInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Vendor.Manage);
        var v = await repo.GetAsync(me.TenantId, partnerId) ?? throw new NotFoundException("Nhà cung cấp", partnerId);
        await SaveProfileCoreAsync(v, input, me.UserId);
        return (await repo.GetAsync(me.TenantId, partnerId))!;
    }

    public async Task<VendorDetail> SetApprovalAsync(long partnerId, VendorApprovalInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Vendor.Approve);
        var v = await repo.GetAsync(me.TenantId, partnerId) ?? throw new NotFoundException("Nhà cung cấp", partnerId);
        if (v.Profile is null) throw new BusinessRuleException("NO_PROFILE", "Nhà cung cấp chưa có hồ sơ năng lực.");
        if (!Approvals.Contains(input.Status) || input.Status == "PENDING") throw ValidationException.For("status", "Trạng thái duyệt không hợp lệ.");
        var note = AdminService.Optional(input.Note, "note", 1000);
        if (input.Status is "REJECTED" or "SUSPENDED" && note is null) throw ValidationException.For("note", "Vui lòng nhập lý do.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetApprovalAsync(me.TenantId, partnerId, input.Status, me.UserId);
            await audit.WriteAsync("VENDOR_APPROVAL", "sup.VendorProfile", v.Profile.Id, new { v.Profile.ApprovalStatus }, new { input.Status, note });
        });
        return (await repo.GetAsync(me.TenantId, partnerId))!;
    }

    public async Task<VendorDetail> AddLegalDocumentAsync(long partnerId, LegalDocumentInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Vendor.Manage);
        _ = await repo.GetAsync(me.TenantId, partnerId) ?? throw new NotFoundException("Nhà cung cấp", partnerId);
        await AddLegalDocumentCoreAsync(partnerId, input, me.UserId);
        return (await repo.GetAsync(me.TenantId, partnerId))!;
    }

    public async Task<VendorDetail> VerifyLegalDocumentAsync(long partnerId, long docId)
    {
        await authz.EnsurePermissionAsync(Permissions.Vendor.Approve);
        var d = await repo.GetLegalDocumentAsync(partnerId, docId) ?? throw new NotFoundException("Hồ sơ pháp lý", docId);
        if (d.VerifiedAt is not null) throw new ConflictException("Hồ sơ đã được xác minh.", "ALREADY_VERIFIED");
        await db.InTransactionAsync(async () =>
        {
            await repo.VerifyLegalDocumentAsync(docId, me.UserId);
            await audit.WriteAsync("VERIFY_LEGAL_DOC", "sup.VendorLegalDocument", docId, null, new { partnerId, d.DocType, d.DocNo });
        });
        return (await repo.GetAsync(me.TenantId, partnerId))!;
    }

    public async Task<VendorDetail> RemoveLegalDocumentAsync(long partnerId, long docId)
    {
        await authz.EnsurePermissionAsync(Permissions.Vendor.Manage);
        var d = await repo.GetLegalDocumentAsync(partnerId, docId) ?? throw new NotFoundException("Hồ sơ pháp lý", docId);
        if (d.VerifiedAt is not null) throw new BusinessRuleException("LEGAL_DOC_VERIFIED", "Hồ sơ đã xác minh không được xóa; hãy bổ sung bản mới.");
        await db.InTransactionAsync(async () =>
        {
            await repo.DeleteLegalDocumentAsync(docId);
            await audit.WriteAsync("REMOVE_LEGAL_DOC", "sup.VendorLegalDocument", docId, d, null);
        });
        return (await repo.GetAsync(me.TenantId, partnerId))!;
    }

    public async Task<IReadOnlyList<ExpiringDocumentDto>> ExpiringDocumentsAsync(int days)
    {
        await authz.EnsurePermissionAsync(Permissions.Vendor.View);
        return await repo.ExpiringDocumentsAsync(me.TenantId, clock.Today, Math.Clamp(days, 1, 365));
    }

    public async Task<VendorDetail> AddMaterialAsync(long partnerId, VendorMaterialInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Vendor.Manage);
        var v = await repo.GetAsync(me.TenantId, partnerId) ?? throw new NotFoundException("Nhà cung cấp", partnerId);
        if (!v.IsSupplier) throw new BusinessRuleException("NOT_SUPPLIER", "Đối tác chưa có vai trò nhà cung cấp.");
        if (!await repo.MaterialActiveAsync(me.TenantId, input.MaterialId)) throw ValidationException.For("materialId", "Chỉ gắn vật tư đang sử dụng.");
        if (input.LeadTimeDays is < 0) throw ValidationException.For("leadTimeDays", "Thời gian giao hàng không được âm.");
        if (input.MinOrderQty is < 0) throw ValidationException.For("minOrderQty", "Số lượng tối thiểu không được âm.");
        if (await repo.VendorMaterialExistsAsync(partnerId, input.MaterialId)) throw new ConflictException("Vật tư đã có trong danh mục cung ứng.", "DUPLICATE");
        var clean = input with { VendorMaterialCode = AdminService.Optional(input.VendorMaterialCode, "vendorMaterialCode", 100) };
        await db.InTransactionAsync(async () =>
        {
            var id = await repo.InsertVendorMaterialAsync(me.TenantId, partnerId, clean, me.UserId);
            await audit.WriteAsync("ADD_VENDOR_MATERIAL", "sup.VendorMaterial", id, null, clean);
        });
        return (await repo.GetAsync(me.TenantId, partnerId))!;
    }

    public async Task<VendorDetail> RemoveMaterialAsync(long partnerId, long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Vendor.Manage);
        _ = await repo.GetAsync(me.TenantId, partnerId) ?? throw new NotFoundException("Nhà cung cấp", partnerId);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.DeleteVendorMaterialAsync(partnerId, id)) throw new NotFoundException("Vật tư cung ứng", id);
            await audit.WriteAsync("REMOVE_VENDOR_MATERIAL", "sup.VendorMaterial", id, new { partnerId }, null);
        });
        return (await repo.GetAsync(me.TenantId, partnerId))!;
    }

    public async Task<VendorDetail> SaveTradeAsync(long partnerId, VendorTradeInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Vendor.Manage);
        var v = await repo.GetAsync(me.TenantId, partnerId) ?? throw new NotFoundException("Nhà cung cấp", partnerId);
        if (!v.IsSubcontractor) throw new BusinessRuleException("NOT_SUBCONTRACTOR", "Đối tác chưa có vai trò thầu phụ.");
        if (!await repo.TradeValidAsync(me.TenantId, input.TradeId)) throw ValidationException.For("tradeId", "Chuyên ngành không hợp lệ.");
        if (input.ExperienceYears is < 0 or > 100) throw ValidationException.For("experienceYears", "Số năm kinh nghiệm không hợp lệ.");
        if (input.MaxContractValue is < 0) throw ValidationException.For("maxContractValue", "Giá trị không được âm.");
        await db.InTransactionAsync(async () =>
        {
            var id = await repo.UpsertTradeAsync(me.TenantId, partnerId, input, me.UserId);
            await audit.WriteAsync("SAVE_VENDOR_TRADE", "sup.VendorTrade", id, null, input);
        });
        return (await repo.GetAsync(me.TenantId, partnerId))!;
    }

    // ------------------------------------------------------------ shared with the portal
    internal async Task SaveProfileCoreAsync(VendorDetail v, VendorProfileInput input, long userId)
    {
        var clean = input with
        {
            SupplyCapacity = AdminService.Optional(input.SupplyCapacity, "supplyCapacity", 20000),
            ServiceAreas = AdminService.Optional(input.ServiceAreas, "serviceAreas", 1000),
            Certifications = AdminService.Optional(input.Certifications, "certifications", 2000),
        };
        if (clean.EstablishedYear is { } y && (y < 1900 || y > clock.Today.Year)) throw ValidationException.For("establishedYear", "Năm thành lập không hợp lệ.");
        if (clean.CharterCapital is < 0) throw ValidationException.For("charterCapital", "Vốn điều lệ không được âm.");
        if (clean.EmployeeCount is < 0) throw ValidationException.For("employeeCount", "Số nhân sự không được âm.");
        await db.InTransactionAsync(async () =>
        {
            if (v.Profile is null)
            {
                var id = await repo.InsertProfileAsync(me.TenantId, v.PartnerId, clean, "PENDING", userId);
                await audit.WriteAsync("CREATE", "sup.VendorProfile", id, null, clean);
            }
            else
            {
                if (!await repo.UpdateProfileAsync(me.TenantId, v.PartnerId, clean, PartnerService.ParseRowVersion(clean.RowVersion), userId))
                    throw new ConflictException("Hồ sơ đã được cập nhật bởi người khác. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
                await audit.WriteAsync("UPDATE", "sup.VendorProfile", v.Profile.Id, v.Profile, clean);
            }
        });
    }

    internal async Task AddLegalDocumentCoreAsync(long partnerId, LegalDocumentInput input, long userId)
    {
        if (!LegalDocTypes.Contains(input.DocType)) throw ValidationException.For("docType", "Loại hồ sơ không hợp lệ.");
        var clean = input with { DocNo = AdminService.Optional(input.DocNo, "docNo", 100) };
        if (clean.IssueDate is { } i && clean.ExpiryDate is { } e && e < i) throw ValidationException.For("expiryDate", "Ngày hết hạn phải sau ngày cấp.");
        if (clean.DocumentId is { } docId && !await repo.DocumentBelongsToPartnerAsync(me.TenantId, docId, partnerId))
            throw ValidationException.For("documentId", "Tệp đính kèm phải là tài liệu của chính đối tác này.");
        await db.InTransactionAsync(async () =>
        {
            var id = await repo.InsertLegalDocumentAsync(me.TenantId, partnerId, clean, userId);
            await audit.WriteAsync("ADD_LEGAL_DOC", "sup.VendorLegalDocument", id, null, new { partnerId, clean.DocType, clean.DocNo, clean.ExpiryDate });
        });
    }

    internal static string GenerateTemporaryPassword()
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ", lower = "abcdefghijkmnopqrstuvwxyz", digits = "23456789", special = "#@$%&*!";
        var all = upper + lower + digits + special;
        var chars = new List<char>
        {
            upper[RandomNumberGenerator.GetInt32(upper.Length)], lower[RandomNumberGenerator.GetInt32(lower.Length)],
            digits[RandomNumberGenerator.GetInt32(digits.Length)], special[RandomNumberGenerator.GetInt32(special.Length)],
        };
        while (chars.Count < 14) chars.Add(all[RandomNumberGenerator.GetInt32(all.Length)]);
        return new string(chars.OrderBy(_ => RandomNumberGenerator.GetInt32(int.MaxValue)).ToArray());
    }
}

/// <summary>Resolves the supplier/subcontractor behind a portal request. Internal accounts are refused, so portal endpoints never serve internal users.</summary>
public sealed class PortalContext(IVendorRepository repo, ICurrentUser me)
{
    private PortalIdentity? _identity;

    public async Task<PortalIdentity> RequireAsync()
    {
        if (_identity is not null) return _identity;
        if (!me.IsAuthenticated) throw new UnauthorizedException();
        _identity = await repo.GetPortalIdentityAsync(me.TenantId, me.UserId)
                    ?? throw new ForbiddenException("Chức năng chỉ dành cho tài khoản nhà cung cấp/thầu phụ đang hoạt động.");
        return _identity;
    }
}

/// <summary>A vendor maintains its own capability profile and legal records (verification stays with the buyer).</summary>
public sealed class VendorPortalService(PortalContext portal, IVendorRepository repo, VendorService vendors, Documents.PortalFileService files)
{
    public async Task<VendorDetail> GetAsync()
    {
        var who = await portal.RequireAsync();
        var v = await repo.GetAsync(who.TenantId, who.PartnerId) ?? throw new NotFoundException("Nhà cung cấp", who.PartnerId);
        return v with { PortalUsers = v.PortalUsers.Where(u => u.Id == who.UserId).ToList() };
    }

    public async Task<VendorDetail> SaveProfileAsync(VendorProfileInput input)
    {
        var who = await portal.RequireAsync();
        var v = await repo.GetAsync(who.TenantId, who.PartnerId) ?? throw new NotFoundException("Nhà cung cấp", who.PartnerId);
        await vendors.SaveProfileCoreAsync(v, input, who.UserId);
        return await GetAsync();
    }

    public async Task<VendorDetail> AddLegalDocumentAsync(LegalDocumentInput input)
    {
        var who = await portal.RequireAsync();
        // A vendor may only attach files it uploaded itself through the portal.
        if (input.DocumentId is { } docId && !await files.OwnsAsync(docId))
            throw ValidationException.For("documentId", "Tệp đính kèm phải do chính đơn vị bạn tải lên.");
        await vendors.AddLegalDocumentCoreAsync(who.PartnerId, input, who.UserId);
        return await GetAsync();
    }
}
