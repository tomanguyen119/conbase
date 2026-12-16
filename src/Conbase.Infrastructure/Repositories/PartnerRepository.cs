using Conbase.Application.Abstractions;
using Conbase.Application.Partners;
using Conbase.Infrastructure.Data;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class PartnerRepository(IDbSession db) : RepositoryBase(db), IPartnerRepository
{
    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["partnerCode"] = "PartnerCode", ["partnerName"] = "PartnerName", ["taxCode"] = "TaxCode", ["status"] = "Status",
    };

    public async Task<PagedResult<PartnerListItem>> ListAsync(long tenantId, PartnerQuery q)
    {
        var where = """
            TenantId = @tenantId AND IsDeleted = 0
            AND (@search IS NULL OR PartnerCode LIKE @search OR PartnerName LIKE @search OR ShortName LIKE @search OR TaxCode LIKE @search)
            AND (@status IS NULL OR Status = @status)
            AND (@role IS NULL OR (@role = 'CUSTOMER' AND IsCustomer = 1) OR (@role = 'INVESTOR' AND IsInvestor = 1) OR (@role = 'SUPPLIER' AND IsSupplier = 1)
                 OR (@role = 'SUBCONTRACTOR' AND IsSubcontractor = 1) OR (@role = 'COMPETITOR' AND IsCompetitor = 1)
                 OR (@role = 'VENDOR' AND (IsSupplier = 1 OR IsSubcontractor = 1)))
            """;
        var p = new { tenantId, search = Like(q.Search), status = q.Status, role = q.Role?.ToUpperInvariant(), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM core.Partner WHERE {where}", p);
        var items = await QueryAsync<PartnerListItem>($"""
            SELECT Id, PartnerCode, PartnerName, ShortName, TaxCode, Phone, Email, IsCustomer, IsInvestor, IsSupplier, IsSubcontractor, IsCompetitor, Status
            FROM core.Partner WHERE {where} ORDER BY {q.ResolveSort(Sorts, "PartnerName")}, Id OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<PartnerListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private sealed record Row(long Id, string PartnerCode, string PartnerName, string? ShortName, string PartnerType, string? TaxCode, string? Address,
        long? CountryId, string? Phone, string? Email, string? Website, string? LegalRepresentative, bool IsCustomer, bool IsInvestor, bool IsSupplier,
        bool IsSubcontractor, bool IsCompetitor, string? Note, string Status, string RowVersion);

    public async Task<PartnerDetail?> GetAsync(long tenantId, long id)
    {
        using var grid = await MultiAsync($"""
            SELECT Id, PartnerCode, PartnerName, ShortName, PartnerType, TaxCode, Address, CountryId, Phone, Email, Website, LegalRepresentative,
                   IsCustomer, IsInvestor, IsSupplier, IsSubcontractor, IsCompetitor, Note, Status, {RowVersionB64("RowVersion")} AS RowVersion
            FROM core.Partner WHERE TenantId = @tenantId AND Id = @id AND IsDeleted = 0;
            SELECT Id, FullName, Position, Phone, Email, IsPrimary FROM core.PartnerContact WHERE PartnerId = @id AND IsActive = 1 ORDER BY IsPrimary DESC, FullName;
            SELECT Id, BankName, BankBranch, AccountNo, AccountName, IsDefault FROM core.PartnerBankAccount WHERE PartnerId = @id AND IsActive = 1 ORDER BY IsDefault DESC, BankName;
            """, new { tenantId, id });
        var r = await grid.ReadFirstOrDefaultAsync<Row>();
        if (r is null) return null;
        var contacts = (await grid.ReadAsync<PartnerContactDto>()).ToList();
        var banks = (await grid.ReadAsync<PartnerBankAccountDto>()).ToList();
        return new PartnerDetail(r.Id, r.PartnerCode, r.PartnerName, r.ShortName, r.PartnerType, r.TaxCode, r.Address, r.CountryId, r.Phone, r.Email,
            r.Website, r.LegalRepresentative, r.IsCustomer, r.IsInvestor, r.IsSupplier, r.IsSubcontractor, r.IsCompetitor, r.Note, r.Status, r.RowVersion,
            contacts, banks);
    }

    public Task<long> MaxCodeNumberAsync(long tenantId, string codePrefix) =>
        ScalarAsync<long>("""
            SELECT ISNULL(MAX(TRY_CONVERT(bigint, SUBSTRING(PartnerCode, LEN(@codePrefix) + 1, 20))), 0)
            FROM core.Partner
            WHERE TenantId = @tenantId AND PartnerCode LIKE @pattern AND SUBSTRING(PartnerCode, LEN(@codePrefix) + 1, 20) NOT LIKE N'%[^0-9]%'
            """, new { tenantId, codePrefix, pattern = codePrefix.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + "%" });

    public async Task<bool> CodeExistsAsync(long tenantId, string code, long? excludeId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.Partner WHERE TenantId = @tenantId AND PartnerCode = @code AND IsDeleted = 0 AND (@excludeId IS NULL OR Id <> @excludeId)",
            new { tenantId, code, excludeId }) > 0;

    private sealed record IdName(long Id, string PartnerName);

    public async Task<(long Id, string Name)?> FindByTaxCodeAsync(long tenantId, string taxCode, long? excludeId)
    {
        var row = await FirstAsync<IdName>("SELECT TOP 1 Id, PartnerName FROM core.Partner WHERE TenantId = @tenantId AND TaxCode = @taxCode AND IsDeleted = 0 AND (@excludeId IS NULL OR Id <> @excludeId)",
            new { tenantId, taxCode, excludeId });
        return row is null ? null : (row.Id, row.PartnerName);
    }

    public Task<long> InsertAsync(long tenantId, PartnerInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT core.Partner(TenantId, PartnerCode, PartnerName, ShortName, PartnerType, TaxCode, Address, CountryId, Phone, Email, Website, LegalRepresentative,
                IsCustomer, IsInvestor, IsSupplier, IsSubcontractor, IsCompetitor, Note, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @PartnerCode, @PartnerName, @ShortName, @PartnerType, @TaxCode, @Address, @CountryId, @Phone, @Email, @Website, @LegalRepresentative,
                @IsCustomer, @IsInvestor, @IsSupplier, @IsSubcontractor, @IsCompetitor, @Note, @Status, @userId)
            """, new { tenantId, i.PartnerCode, i.PartnerName, i.ShortName, i.PartnerType, i.TaxCode, i.Address, i.CountryId, i.Phone, i.Email, i.Website,
                i.LegalRepresentative, i.IsCustomer, i.IsInvestor, i.IsSupplier, i.IsSubcontractor, i.IsCompetitor, i.Note, i.Status, userId });

    public async Task<bool> UpdateAsync(long tenantId, long id, PartnerInput i, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE core.Partner SET PartnerCode = @PartnerCode, PartnerName = @PartnerName, ShortName = @ShortName, PartnerType = @PartnerType, TaxCode = @TaxCode,
                Address = @Address, CountryId = @CountryId, Phone = @Phone, Email = @Email, Website = @Website, LegalRepresentative = @LegalRepresentative,
                IsCustomer = @IsCustomer, IsInvestor = @IsInvestor, IsSupplier = @IsSupplier, IsSubcontractor = @IsSubcontractor, IsCompetitor = @IsCompetitor,
                Note = @Note, Status = @Status, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE TenantId = @tenantId AND Id = @id AND RowVersion = @rowVersion AND IsDeleted = 0
            """, new { tenantId, id, rowVersion, i.PartnerCode, i.PartnerName, i.ShortName, i.PartnerType, i.TaxCode, i.Address, i.CountryId, i.Phone, i.Email,
                i.Website, i.LegalRepresentative, i.IsCustomer, i.IsInvestor, i.IsSupplier, i.IsSubcontractor, i.IsCompetitor, i.Note, i.Status, userId }) == 1;

    public Task<long> AddContactAsync(long tenantId, long partnerId, ContactInput i, long userId) =>
        ScalarAsync<long>("INSERT core.PartnerContact(TenantId, PartnerId, FullName, Position, Phone, Email, IsPrimary, CreatedBy) OUTPUT inserted.Id VALUES (@tenantId, @partnerId, @FullName, @Position, @Phone, @Email, @IsPrimary, @userId)",
            new { tenantId, partnerId, i.FullName, i.Position, i.Phone, i.Email, i.IsPrimary, userId });

    public async Task<bool> DeleteContactAsync(long tenantId, long partnerId, long contactId) =>
        await ExecAsync("UPDATE core.PartnerContact SET IsActive = 0, UpdatedAt = sysutcdatetime() WHERE TenantId = @tenantId AND PartnerId = @partnerId AND Id = @contactId AND IsActive = 1",
            new { tenantId, partnerId, contactId }) == 1;

    public Task<long> AddBankAccountAsync(long tenantId, long partnerId, BankAccountInput i, long userId) =>
        ScalarAsync<long>("INSERT core.PartnerBankAccount(TenantId, PartnerId, BankName, BankBranch, AccountNo, AccountName, IsDefault, CreatedBy) OUTPUT inserted.Id VALUES (@tenantId, @partnerId, @BankName, @BankBranch, @AccountNo, @AccountName, @IsDefault, @userId)",
            new { tenantId, partnerId, i.BankName, i.BankBranch, i.AccountNo, i.AccountName, i.IsDefault, userId });

    public async Task<bool> BankAccountExistsAsync(long partnerId, string bankName, string accountNo) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.PartnerBankAccount WHERE PartnerId = @partnerId AND BankName = @bankName AND AccountNo = @accountNo", new { partnerId, bankName, accountNo }) > 0;

    public Task ClearPrimaryContactAsync(long partnerId) => ExecAsync("UPDATE core.PartnerContact SET IsPrimary = 0 WHERE PartnerId = @partnerId", new { partnerId });
    public Task ClearDefaultBankAsync(long partnerId) => ExecAsync("UPDATE core.PartnerBankAccount SET IsDefault = 0 WHERE PartnerId = @partnerId", new { partnerId });
}
