using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Partners;

public sealed class PartnerQuery : ListQuery
{
    /// <summary>CUSTOMER | INVESTOR | SUPPLIER | SUBCONTRACTOR | COMPETITOR</summary>
    public string? Role { get; set; }
}

public sealed record PartnerListItem(long Id, string PartnerCode, string PartnerName, string? ShortName, string? TaxCode, string? Phone,
    string? Email, bool IsCustomer, bool IsInvestor, bool IsSupplier, bool IsSubcontractor, bool IsCompetitor, string Status);

public sealed record PartnerContactDto(long Id, string FullName, string? Position, string? Phone, string? Email, bool IsPrimary);
public sealed record PartnerBankAccountDto(long Id, string BankName, string? BankBranch, string AccountNo, string AccountName, bool IsDefault);

public sealed record PartnerDetail(long Id, string PartnerCode, string PartnerName, string? ShortName, string PartnerType, string? TaxCode,
    string? Address, long? CountryId, string? Phone, string? Email, string? Website, string? LegalRepresentative, bool IsCustomer, bool IsInvestor,
    bool IsSupplier, bool IsSubcontractor, bool IsCompetitor, string? Note, string Status, string RowVersion,
    IReadOnlyList<PartnerContactDto> Contacts, IReadOnlyList<PartnerBankAccountDto> BankAccounts);

public sealed record PartnerInput(string? PartnerCode, string PartnerName, string? ShortName, string PartnerType, string? TaxCode, string? Address,
    long? CountryId, string? Phone, string? Email, string? Website, string? LegalRepresentative, bool IsCustomer, bool IsInvestor, bool IsSupplier,
    bool IsSubcontractor, bool IsCompetitor, string? Note, string Status = "ACTIVE", string? RowVersion = null);

public sealed record ContactInput(string FullName, string? Position, string? Phone, string? Email, bool IsPrimary);
public sealed record BankAccountInput(string BankName, string? BankBranch, string AccountNo, string AccountName, bool IsDefault);

public interface IPartnerRepository
{
    Task<PagedResult<PartnerListItem>> ListAsync(long tenantId, PartnerQuery q);
    Task<PartnerDetail?> GetAsync(long tenantId, long id);
    Task<bool> CodeExistsAsync(long tenantId, string code, long? excludeId);
    /// <summary>Highest number used after <paramref name="codePrefix"/> (e.g. "DT-2026-") by the tenant's partner codes; 0 when none.</summary>
    Task<long> MaxCodeNumberAsync(long tenantId, string codePrefix);
    Task<(long Id, string Name)?> FindByTaxCodeAsync(long tenantId, string taxCode, long? excludeId);
    Task<long> InsertAsync(long tenantId, PartnerInput input, long userId);
    /// <summary>Optimistic concurrency: returns false if RowVersion no longer matches.</summary>
    Task<bool> UpdateAsync(long tenantId, long id, PartnerInput input, byte[] rowVersion, long userId);
    Task<long> AddContactAsync(long tenantId, long partnerId, ContactInput input, long userId);
    Task<bool> DeleteContactAsync(long tenantId, long partnerId, long contactId);
    Task<long> AddBankAccountAsync(long tenantId, long partnerId, BankAccountInput input, long userId);
    Task<bool> BankAccountExistsAsync(long partnerId, string bankName, string accountNo);
    Task ClearPrimaryContactAsync(long partnerId);
    Task ClearDefaultBankAsync(long partnerId);
}

public sealed class PartnerService(IPartnerRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit, INumberingService numbering)
{
    public async Task<PagedResult<PartnerListItem>> ListAsync(PartnerQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.PartnerView);
        return await repo.ListAsync(me.TenantId, q);
    }

    public async Task<PartnerDetail> GetAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.PartnerView);
        return await repo.GetAsync(me.TenantId, id) ?? throw new NotFoundException("Đối tác", id);
    }

    public async Task<PartnerDetail> CreateAsync(PartnerInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.PartnerManage);
        var clean = await ValidateAsync(input, null);
        return await db.InTransactionAsync(async () =>
        {
            var code = clean.PartnerCode ?? await PartnerCodes.NextAsync(numbering, repo, me.TenantId);
            var id = await repo.InsertAsync(me.TenantId, clean with { PartnerCode = code }, me.UserId);
            var created = (await repo.GetAsync(me.TenantId, id))!;
            await audit.WriteAsync("CREATE", "core.Partner", id, null, created);
            return created;
        });
    }

    public async Task<PartnerDetail> UpdateAsync(long id, PartnerInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.PartnerManage);
        var before = await repo.GetAsync(me.TenantId, id) ?? throw new NotFoundException("Đối tác", id);
        var clean = await ValidateAsync(input with { PartnerCode = input.PartnerCode ?? before.PartnerCode }, id);
        var rv = ParseRowVersion(input.RowVersion);
        return await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateAsync(me.TenantId, id, clean, rv, me.UserId))
                throw new ConflictException("Dữ liệu đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            var after = (await repo.GetAsync(me.TenantId, id))!;
            await audit.WriteAsync("UPDATE", "core.Partner", id, before, after);
            return after;
        });
    }

    public async Task<PartnerDetail> AddContactAsync(long partnerId, ContactInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.PartnerManage);
        _ = await repo.GetAsync(me.TenantId, partnerId) ?? throw new NotFoundException("Đối tác", partnerId);
        var clean = input with
        {
            FullName = AdminService.Required(input.FullName, "fullName", 150),
            Position = AdminService.Optional(input.Position, "position", 100),
            Phone = AdminService.Optional(input.Phone, "phone", 30),
            Email = AdminService.Email(input.Email, "email", false),
        };
        return await db.InTransactionAsync(async () =>
        {
            if (clean.IsPrimary) await repo.ClearPrimaryContactAsync(partnerId);
            var id = await repo.AddContactAsync(me.TenantId, partnerId, clean, me.UserId);
            await audit.WriteAsync("ADD_CONTACT", "core.Partner", partnerId, null, new { contactId = id, clean.FullName });
            return (await repo.GetAsync(me.TenantId, partnerId))!;
        });
    }

    public async Task RemoveContactAsync(long partnerId, long contactId)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.PartnerManage);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.DeleteContactAsync(me.TenantId, partnerId, contactId)) throw new NotFoundException("Liên hệ", contactId);
            await audit.WriteAsync("REMOVE_CONTACT", "core.Partner", partnerId, new { contactId }, null);
        });
    }

    public async Task<PartnerDetail> AddBankAccountAsync(long partnerId, BankAccountInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.PartnerManage);
        _ = await repo.GetAsync(me.TenantId, partnerId) ?? throw new NotFoundException("Đối tác", partnerId);
        var clean = input with
        {
            BankName = AdminService.Required(input.BankName, "bankName", 150),
            BankBranch = AdminService.Optional(input.BankBranch, "bankBranch", 150),
            AccountNo = AdminService.Required(input.AccountNo, "accountNo", 50).Replace(" ", ""),
            AccountName = AdminService.Required(input.AccountName, "accountName", 150),
        };
        if (await repo.BankAccountExistsAsync(partnerId, clean.BankName, clean.AccountNo))
            throw ValidationException.For("accountNo", "Tài khoản ngân hàng đã tồn tại.");
        return await db.InTransactionAsync(async () =>
        {
            if (clean.IsDefault) await repo.ClearDefaultBankAsync(partnerId);
            var id = await repo.AddBankAccountAsync(me.TenantId, partnerId, clean, me.UserId);
            await audit.WriteAsync("ADD_BANK_ACCOUNT", "core.Partner", partnerId, null, new { bankAccountId = id, clean.BankName, clean.AccountNo });
            return (await repo.GetAsync(me.TenantId, partnerId))!;
        });
    }

    private async Task<PartnerInput> ValidateAsync(PartnerInput i, long? id)
    {
        var clean = i with
        {
            PartnerCode = string.IsNullOrWhiteSpace(i.PartnerCode) ? null : AdminService.NormalizeCode(i.PartnerCode, "partnerCode"),
            PartnerName = AdminService.Required(i.PartnerName, "partnerName"),
            ShortName = AdminService.Optional(i.ShortName, "shortName", 100),
            TaxCode = AdminService.Optional(i.TaxCode, "taxCode", 20)?.Replace(" ", ""),
            Address = AdminService.Optional(i.Address, "address", 500),
            Phone = AdminService.Optional(i.Phone, "phone", 30),
            Email = AdminService.Email(i.Email, "email", false),
            Website = AdminService.Optional(i.Website, "website", 255),
            LegalRepresentative = AdminService.Optional(i.LegalRepresentative, "legalRepresentative", 150),
        };
        if (clean.PartnerType is not ("ORGANIZATION" or "INDIVIDUAL")) throw ValidationException.For("partnerType", "Loại đối tác không hợp lệ.");
        if (clean.Status is not ("ACTIVE" or "INACTIVE" or "BLACKLISTED")) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        if (!(clean.IsCustomer || clean.IsInvestor || clean.IsSupplier || clean.IsSubcontractor || clean.IsCompetitor))
            throw ValidationException.For("roles", "Chọn ít nhất một vai trò cho đối tác.");
        if (clean.PartnerCode is not null && await repo.CodeExistsAsync(me.TenantId, clean.PartnerCode, id))
            throw ValidationException.For("partnerCode", "Mã đối tác đã tồn tại.");
        if (clean.TaxCode is not null && await repo.FindByTaxCodeAsync(me.TenantId, clean.TaxCode, id) is { } dup)
            throw new ConflictException($"Mã số thuế đã thuộc về đối tác '{dup.Name}' (Id {dup.Id}). Hãy bổ sung vai trò cho đối tác đó thay vì tạo mới.", "DUPLICATE_TAX_CODE");
        return clean;
    }

    internal static byte[] ParseRowVersion(string? rowVersion)
    {
        if (string.IsNullOrWhiteSpace(rowVersion)) throw ValidationException.For("rowVersion", "Thiếu RowVersion.");
        try { return Convert.FromBase64String(rowVersion); }
        catch (FormatException) { throw ValidationException.For("rowVersion", "RowVersion không hợp lệ."); }
    }
}

/// <summary>
/// Automatic partner codes (DT-yyyy-nnnnn). Codes are unique across the tenant but the counter is per company, so a second company's counter
/// can point at codes the first company already used: on a clash the counter jumps past the highest code in use, then a few more tries.
/// </summary>
public static class PartnerCodes
{
    public const string Sequence = "PARTNER", Prefix = "DT";

    public static async Task<string> NextAsync(INumberingService numbering, IPartnerRepository repo, long tenantId)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var code = await numbering.NextAsync(Sequence, Prefix);
            if (!await repo.CodeExistsAsync(tenantId, code, null)) return code;
            var yearPrefix = code[..(code.LastIndexOf('-') + 1)];
            await numbering.EnsureAtLeastAsync(Sequence, Prefix, await repo.MaxCodeNumberAsync(tenantId, yearPrefix));
        }
        throw new ConflictException("Mã đối tác tự sinh bị trùng, vui lòng nhập mã thủ công.");
    }
}
