using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class AdminRepository(IDbSession db) : RepositoryBase(db), IAdminRepository
{
    // ------------------------------------------------------------ companies
    private const string CompanySelect = """
        SELECT Id, CompanyCode, CompanyName, ShortName, TaxCode, Address, Phone, Email, ParentCompanyId, BaseCurrencyId, Status
        FROM core.Company
        """;

    public async Task<IReadOnlyList<CompanyDto>> ListCompaniesAsync(long tenantId) =>
        (await QueryAsync<CompanyDto>($"{CompanySelect} WHERE TenantId = @tenantId AND IsDeleted = 0 ORDER BY CompanyName", new { tenantId })).ToList();

    public Task<CompanyDto?> GetCompanyAsync(long tenantId, long id) =>
        FirstAsync<CompanyDto>($"{CompanySelect} WHERE TenantId = @tenantId AND Id = @id AND IsDeleted = 0", new { tenantId, id });

    public Task<long?> FindCurrencyIdAsync(string code) => FirstAsync<long?>("SELECT Id FROM core.Currency WHERE CurrencyCode = @code", new { code });

    public async Task<bool> CompanyCodeExistsAsync(long tenantId, string code, long? excludeId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.Company WHERE TenantId = @tenantId AND CompanyCode = @code AND IsDeleted = 0 AND (@excludeId IS NULL OR Id <> @excludeId)",
            new { tenantId, code, excludeId }) > 0;

    public Task<long> InsertCompanyAsync(long tenantId, CompanyInput i, long currencyId, long userId) =>
        ScalarAsync<long>("""
            INSERT core.Company(TenantId, CompanyCode, CompanyName, ShortName, TaxCode, Address, Phone, Email, ParentCompanyId, BaseCurrencyId, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @CompanyCode, @CompanyName, @ShortName, @TaxCode, @Address, @Phone, @Email, @ParentCompanyId, @currencyId, @userId)
            """, new { tenantId, i.CompanyCode, i.CompanyName, i.ShortName, i.TaxCode, i.Address, i.Phone, i.Email, i.ParentCompanyId, currencyId, userId });

    public Task UpdateCompanyAsync(long tenantId, long id, CompanyInput i, long currencyId, long userId) =>
        ExecAsync("""
            UPDATE core.Company SET CompanyCode = @CompanyCode, CompanyName = @CompanyName, ShortName = @ShortName, TaxCode = @TaxCode, Address = @Address,
                Phone = @Phone, Email = @Email, ParentCompanyId = @ParentCompanyId, BaseCurrencyId = @currencyId, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE TenantId = @tenantId AND Id = @id
            """, new { tenantId, id, i.CompanyCode, i.CompanyName, i.ShortName, i.TaxCode, i.Address, i.Phone, i.Email, i.ParentCompanyId, currencyId, userId });

    public Task GrantCompanyToUserAsync(long tenantId, long userId, long companyId, bool isDefault) =>
        ExecAsync("""
            IF NOT EXISTS (SELECT 1 FROM core.UserCompany WHERE UserId = @userId AND CompanyId = @companyId)
            INSERT core.UserCompany(TenantId, UserId, CompanyId, IsDefault) VALUES (@tenantId, @userId, @companyId, @isDefault)
            """, new { tenantId, userId, companyId, isDefault });

    // ------------------------------------------------------------ branches
    public async Task<IReadOnlyList<BranchDto>> ListBranchesAsync(long tenantId, long companyId) =>
        (await QueryAsync<BranchDto>("SELECT Id, CompanyId, BranchCode, BranchName, Address, Status FROM core.Branch WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0 ORDER BY BranchCode",
            new { tenantId, companyId })).ToList();

    public Task<BranchDto?> GetBranchAsync(long tenantId, long companyId, long id) =>
        FirstAsync<BranchDto>("SELECT Id, CompanyId, BranchCode, BranchName, Address, Status FROM core.Branch WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND IsDeleted = 0",
            new { tenantId, companyId, id });

    public Task<long> InsertBranchAsync(long tenantId, long companyId, BranchInput i, long userId) =>
        ScalarAsync<long>("INSERT core.Branch(TenantId, CompanyId, BranchCode, BranchName, Address, Status, CreatedBy) OUTPUT inserted.Id VALUES (@tenantId, @companyId, @BranchCode, @BranchName, @Address, @Status, @userId)",
            new { tenantId, companyId, i.BranchCode, i.BranchName, i.Address, i.Status, userId });

    public Task UpdateBranchAsync(long tenantId, long companyId, long id, BranchInput i, long userId) =>
        ExecAsync("UPDATE core.Branch SET BranchCode = @BranchCode, BranchName = @BranchName, Address = @Address, Status = @Status, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id",
            new { tenantId, companyId, id, i.BranchCode, i.BranchName, i.Address, i.Status, userId });

    public async Task<bool> BranchCodeExistsAsync(long companyId, string code, long? excludeId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.Branch WHERE CompanyId = @companyId AND BranchCode = @code AND IsDeleted = 0 AND (@excludeId IS NULL OR Id <> @excludeId)",
            new { companyId, code, excludeId }) > 0;

    // ------------------------------------------------------------ departments
    private const string DeptSelect = """
        SELECT d.Id, d.CompanyId, d.DepartmentCode, d.DepartmentName, d.ParentDepartmentId, d.BranchId, d.HeadUserId, u.FullName AS HeadUserName, d.Status
        FROM core.Department d LEFT JOIN core.AppUser u ON u.Id = d.HeadUserId
        """;

    public async Task<IReadOnlyList<DepartmentDto>> ListDepartmentsAsync(long tenantId, long companyId) =>
        (await QueryAsync<DepartmentDto>($"{DeptSelect} WHERE d.TenantId = @tenantId AND d.CompanyId = @companyId AND d.IsDeleted = 0 ORDER BY d.DepartmentCode", new { tenantId, companyId })).ToList();

    public Task<DepartmentDto?> GetDepartmentAsync(long tenantId, long companyId, long id) =>
        FirstAsync<DepartmentDto>($"{DeptSelect} WHERE d.TenantId = @tenantId AND d.CompanyId = @companyId AND d.Id = @id AND d.IsDeleted = 0", new { tenantId, companyId, id });

    public Task<long> InsertDepartmentAsync(long tenantId, long companyId, DepartmentInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT core.Department(TenantId, CompanyId, DepartmentCode, DepartmentName, ParentDepartmentId, BranchId, HeadUserId, Status, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @companyId, @DepartmentCode, @DepartmentName, @ParentDepartmentId, @BranchId, @HeadUserId, @Status, @userId)
            """, new { tenantId, companyId, i.DepartmentCode, i.DepartmentName, i.ParentDepartmentId, i.BranchId, i.HeadUserId, i.Status, userId });

    public Task UpdateDepartmentAsync(long tenantId, long companyId, long id, DepartmentInput i, long userId) =>
        ExecAsync("""
            UPDATE core.Department SET DepartmentCode = @DepartmentCode, DepartmentName = @DepartmentName, ParentDepartmentId = @ParentDepartmentId,
                BranchId = @BranchId, HeadUserId = @HeadUserId, Status = @Status, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id
            """, new { tenantId, companyId, id, i.DepartmentCode, i.DepartmentName, i.ParentDepartmentId, i.BranchId, i.HeadUserId, i.Status, userId });

    public async Task<bool> DepartmentCodeExistsAsync(long companyId, string code, long? excludeId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.Department WHERE CompanyId = @companyId AND DepartmentCode = @code AND IsDeleted = 0 AND (@excludeId IS NULL OR Id <> @excludeId)",
            new { companyId, code, excludeId }) > 0;

    // ------------------------------------------------------------ users
    private static readonly Dictionary<string, string> UserSorts = new()
    {
        ["userName"] = "u.UserName", ["fullName"] = "u.FullName", ["email"] = "u.Email", ["lastLoginAt"] = "u.LastLoginAt", ["status"] = "u.Status",
    };

    public async Task<PagedResult<UserListItem>> ListUsersAsync(long tenantId, ListQuery q)
    {
        var where = "u.TenantId = @tenantId AND u.IsDeleted = 0 AND u.UserType <> N'SYSTEM' AND (@search IS NULL OR u.UserName LIKE @search OR u.FullName LIKE @search OR u.Email LIKE @search) AND (@status IS NULL OR u.Status = @status)";
        var p = new { tenantId, search = Like(q.Search), status = q.Status, q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM core.AppUser u WHERE {where}", p);
        var items = await QueryAsync<UserListItem>($"""
            SELECT u.Id, u.UserName, u.FullName, u.Email, u.Phone, u.UserType, d.DepartmentName, u.IsTenantAdmin, u.IsLocked, u.Status, u.LastLoginAt
            FROM core.AppUser u LEFT JOIN core.Department d ON d.Id = u.DepartmentId
            WHERE {where} ORDER BY {q.ResolveSort(UserSorts, "u.FullName")}, u.Id OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<UserListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private sealed record UserRow(long Id, string UserName, string FullName, string Email, string? Phone, string UserType, long? PartnerId,
        long? DepartmentId, string? HrOnlineEmployeeRef, bool IsTenantAdmin, bool IsLocked, bool MustChangePassword, string Status);

    public async Task<UserDetail?> GetUserAsync(long tenantId, long id)
    {
        using var grid = await MultiAsync($"""
            SELECT Id, UserName, FullName, Email, Phone, UserType, PartnerId, DepartmentId, HrOnlineEmployeeRef, IsTenantAdmin, IsLocked, MustChangePassword, Status
            FROM core.AppUser WHERE TenantId = @tenantId AND Id = @id AND IsDeleted = 0 AND UserType <> N'SYSTEM'; -- agent identities are managed by the AI OS only
            SELECT CompanyId FROM core.UserCompany WHERE UserId = @id ORDER BY CompanyId;
            {AssignmentSelect} WHERE a.TenantId = @tenantId AND a.UserId = @id AND a.IsDeleted = 0 ORDER BY r.RoleName;
            """, new { tenantId, id });
        var row = await grid.ReadFirstOrDefaultAsync<UserRow>();
        if (row is null) return null;
        var companies = (await grid.ReadAsync<long>()).ToList();
        var roles = (await grid.ReadAsync<RoleAssignmentDto>()).ToList();
        return new UserDetail(row.Id, row.UserName, row.FullName, row.Email, row.Phone, row.UserType, row.PartnerId, row.DepartmentId, row.HrOnlineEmployeeRef,
            row.IsTenantAdmin, row.IsLocked, row.MustChangePassword, row.Status, companies, roles);
    }

    public async Task<bool> UserNameOrEmailExistsAsync(long tenantId, string userName, string normalizedEmail, long? excludeId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM core.AppUser WHERE TenantId = @tenantId AND IsDeleted = 0 AND (@excludeId IS NULL OR Id <> @excludeId)
              AND ((@excludeId IS NULL AND UserName = @userName) OR NormalizedEmail = @normalizedEmail)
            """, new { tenantId, userName, normalizedEmail, excludeId }) > 0;

    public Task<long> InsertUserAsync(long tenantId, CreateUserInput i, string passwordHash, long createdBy) =>
        ScalarAsync<long>("""
            INSERT core.AppUser(TenantId, UserName, Email, NormalizedEmail, PasswordHash, FullName, Phone, UserType, PartnerId, DefaultCompanyId,
                DepartmentId, HrOnlineEmployeeRef, MustChangePassword, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @UserName, @Email, UPPER(@Email), @passwordHash, @FullName, @Phone, @UserType, @PartnerId, @defaultCompany,
                @DepartmentId, @HrOnlineEmployeeRef, 1, @createdBy)
            """, new { tenantId, i.UserName, i.Email, passwordHash, i.FullName, i.Phone, i.UserType, i.PartnerId, defaultCompany = i.CompanyIds[0],
                i.DepartmentId, i.HrOnlineEmployeeRef, createdBy });

    public Task UpdateUserAsync(long tenantId, long id, UpdateUserInput i, long updatedBy) =>
        ExecAsync("""
            UPDATE core.AppUser SET FullName = @FullName, Email = @Email, NormalizedEmail = UPPER(@Email), Phone = @Phone, DepartmentId = @DepartmentId,
                HrOnlineEmployeeRef = @HrOnlineEmployeeRef, Status = @Status,
                SecurityStamp = CASE WHEN Status <> @Status THEN NEWID() ELSE SecurityStamp END,
                UpdatedAt = sysutcdatetime(), UpdatedBy = @updatedBy
            WHERE TenantId = @tenantId AND Id = @id
            """, new { tenantId, id, i.FullName, i.Email, i.Phone, i.DepartmentId, i.HrOnlineEmployeeRef, i.Status, updatedBy });

    public async Task SetUserCompaniesAsync(long tenantId, long userId, IReadOnlyList<long> companyIds)
    {
        await ExecAsync("DELETE FROM core.UserCompany WHERE UserId = @userId AND CompanyId NOT IN @companyIds", new { userId, companyIds });
        await ExecAsync("""
            INSERT core.UserCompany(TenantId, UserId, CompanyId, IsDefault)
            SELECT @tenantId, @userId, c.Id, 0 FROM core.Company c
            WHERE c.TenantId = @tenantId AND c.Id IN @companyIds AND NOT EXISTS (SELECT 1 FROM core.UserCompany x WHERE x.UserId = @userId AND x.CompanyId = c.Id)
            """, new { tenantId, userId, companyIds });
        await ExecAsync("""
            UPDATE core.UserCompany SET IsDefault = CASE WHEN CompanyId = (SELECT MIN(CompanyId) FROM core.UserCompany WHERE UserId = @userId) THEN 1 ELSE 0 END
            WHERE UserId = @userId AND NOT EXISTS (SELECT 1 FROM core.UserCompany WHERE UserId = @userId AND IsDefault = 1)
            """, new { userId });
    }

    public Task<int> CountValidCompaniesAsync(long tenantId, IReadOnlyList<long> companyIds) =>
        ScalarAsync<int>("SELECT COUNT(*) FROM core.Company WHERE TenantId = @tenantId AND IsDeleted = 0 AND Id IN @companyIds", new { tenantId, companyIds });

    public Task SetLockAsync(long tenantId, long userId, bool locked, long updatedBy) =>
        ExecAsync("""
            UPDATE core.AppUser SET IsLocked = @locked, FailedLoginCount = 0, LockoutEndAt = NULL, SecurityStamp = NEWID(), UpdatedAt = sysutcdatetime(), UpdatedBy = @updatedBy
            WHERE TenantId = @tenantId AND Id = @userId;
            UPDATE core.RefreshToken SET RevokedAt = sysutcdatetime(), RevokedReason = N'LOCKED' WHERE UserId = @userId AND RevokedAt IS NULL AND @locked = 1;
            """, new { tenantId, userId, locked, updatedBy });

    public Task SetPasswordAsync(long tenantId, long userId, string hash, bool mustChange, long updatedBy) =>
        ExecAsync("""
            UPDATE core.AppUser SET PasswordHash = @hash, MustChangePassword = @mustChange, SecurityStamp = NEWID(), UpdatedAt = sysutcdatetime(), UpdatedBy = @updatedBy
            WHERE TenantId = @tenantId AND Id = @userId;
            UPDATE core.RefreshToken SET RevokedAt = sysutcdatetime(), RevokedReason = N'PASSWORD_RESET' WHERE UserId = @userId AND RevokedAt IS NULL;
            """, new { tenantId, userId, hash, mustChange, updatedBy });

    public async Task<bool> PartnerExistsAsync(long tenantId, long partnerId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.Partner WHERE TenantId = @tenantId AND Id = @partnerId AND IsDeleted = 0", new { tenantId, partnerId }) > 0;

    // ------------------------------------------------------------ roles & permissions
    public async Task<IReadOnlyList<PermissionDto>> ListPermissionsAsync() =>
        (await QueryAsync<PermissionDto>("SELECT Id, PermissionCode, ModuleCode, FeatureCode, ActionCode, Description FROM core.Permission ORDER BY PermissionCode")).ToList();

    public async Task<IReadOnlyList<long>> ResolvePermissionIdsAsync(IReadOnlyList<string> codes) =>
        codes.Count == 0 ? [] : (await QueryAsync<long>("SELECT Id FROM core.Permission WHERE PermissionCode IN @codes", new { codes })).ToList();

    public async Task<IReadOnlyList<RoleDto>> ListRolesAsync(long tenantId) =>
        (await QueryAsync<RoleDto>("""
            SELECT r.Id, r.RoleCode, r.RoleName, r.Description, r.IsSystem,
                   (SELECT COUNT(*) FROM core.RolePermission rp WHERE rp.RoleId = r.Id) AS PermissionCount,
                   (SELECT COUNT(*) FROM core.RoleAssignment a WHERE a.RoleId = r.Id AND a.IsDeleted = 0) AS AssignmentCount
            FROM core.Role r WHERE r.TenantId = @tenantId AND r.IsDeleted = 0 ORDER BY r.RoleName
            """, new { tenantId })).ToList();

    private sealed record RoleRow(long Id, string RoleCode, string RoleName, string? Description, bool IsSystem);

    public async Task<RoleDetail?> GetRoleAsync(long tenantId, long id)
    {
        using var grid = await MultiAsync("""
            SELECT Id, RoleCode, RoleName, Description, IsSystem FROM core.Role WHERE TenantId = @tenantId AND Id = @id AND IsDeleted = 0;
            SELECT p.PermissionCode FROM core.RolePermission rp JOIN core.Permission p ON p.Id = rp.PermissionId WHERE rp.RoleId = @id ORDER BY p.PermissionCode;
            """, new { tenantId, id });
        var r = await grid.ReadFirstOrDefaultAsync<RoleRow>();
        if (r is null) return null;
        var perms = (await grid.ReadAsync<string>()).ToList();
        return new RoleDetail(r.Id, r.RoleCode, r.RoleName, r.Description, r.IsSystem, perms);
    }

    public async Task<bool> RoleCodeExistsAsync(long tenantId, string code, long? excludeId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.Role WHERE TenantId = @tenantId AND RoleCode = @code AND IsDeleted = 0 AND (@excludeId IS NULL OR Id <> @excludeId)",
            new { tenantId, code, excludeId }) > 0;

    public Task<long> InsertRoleAsync(long tenantId, RoleInput i, long userId) =>
        ScalarAsync<long>("INSERT core.Role(TenantId, RoleCode, RoleName, Description, CreatedBy) OUTPUT inserted.Id VALUES (@tenantId, @RoleCode, @RoleName, @Description, @userId)",
            new { tenantId, i.RoleCode, i.RoleName, i.Description, userId });

    public Task UpdateRoleAsync(long tenantId, long id, RoleInput i, long userId) =>
        ExecAsync("UPDATE core.Role SET RoleCode = @RoleCode, RoleName = @RoleName, Description = @Description, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE TenantId = @tenantId AND Id = @id",
            new { tenantId, id, i.RoleCode, i.RoleName, i.Description, userId });

    public async Task SetRolePermissionsAsync(long tenantId, long roleId, IReadOnlyList<long> permissionIds, long userId)
    {
        await ExecAsync("DELETE FROM core.RolePermission WHERE RoleId = @roleId AND PermissionId NOT IN @permissionIds", new { roleId, permissionIds });
        await ExecAsync("""
            INSERT core.RolePermission(TenantId, RoleId, PermissionId, CreatedBy)
            SELECT @tenantId, @roleId, p.Id, @userId FROM core.Permission p
            WHERE p.Id IN @permissionIds AND NOT EXISTS (SELECT 1 FROM core.RolePermission x WHERE x.RoleId = @roleId AND x.PermissionId = p.Id)
            """, new { tenantId, roleId, permissionIds, userId });
    }

    private const string AssignmentSelect = """
        SELECT a.Id, a.UserId, a.GroupId, a.RoleId, r.RoleCode, r.RoleName, a.ScopeType, a.CompanyId, a.BranchId, a.DepartmentId, a.ProjectId,
               COALESCE(pr.ProjectCode + N' – ' + pr.ProjectName, c.CompanyName, b.BranchName, d.DepartmentName) AS ScopeLabel, a.ValidFrom, a.ValidTo
        FROM core.RoleAssignment a
        JOIN core.Role r ON r.Id = a.RoleId
        LEFT JOIN core.Company c ON c.Id = a.CompanyId
        LEFT JOIN core.Branch b ON b.Id = a.BranchId
        LEFT JOIN core.Department d ON d.Id = a.DepartmentId
        LEFT JOIN prj.Project pr ON pr.Id = a.ProjectId
        """;

    public Task<long> InsertRoleAssignmentAsync(long tenantId, long userId, RoleAssignmentInput i, long createdBy) =>
        ScalarAsync<long>("""
            INSERT core.RoleAssignment(TenantId, UserId, RoleId, ScopeType, CompanyId, BranchId, DepartmentId, ProjectId, ValidFrom, ValidTo, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @userId, @RoleId, @ScopeType, @CompanyId, @BranchId, @DepartmentId, @ProjectId, @ValidFrom, @ValidTo, @createdBy)
            """, new { tenantId, userId, i.RoleId, i.ScopeType, i.CompanyId, i.BranchId, i.DepartmentId, i.ProjectId, i.ValidFrom, i.ValidTo, createdBy });

    public Task<RoleAssignmentDto?> GetRoleAssignmentAsync(long tenantId, long id) =>
        FirstAsync<RoleAssignmentDto>($"{AssignmentSelect} WHERE a.TenantId = @tenantId AND a.Id = @id AND a.IsDeleted = 0", new { tenantId, id });

    public Task DeleteRoleAssignmentAsync(long tenantId, long id, long deletedBy) =>
        ExecAsync("UPDATE core.RoleAssignment SET IsDeleted = 1, UpdatedAt = sysutcdatetime(), UpdatedBy = @deletedBy WHERE TenantId = @tenantId AND Id = @id",
            new { tenantId, id, deletedBy });

    public async Task<bool> ScopeTargetValidAsync(long tenantId, RoleAssignmentInput i) => i.ScopeType switch
    {
        "COMPANY" => i.CompanyId is { } c && await ScalarAsync<int>("SELECT COUNT(*) FROM core.Company WHERE TenantId = @tenantId AND Id = @c AND IsDeleted = 0", new { tenantId, c }) > 0,
        "BRANCH" => i.BranchId is { } b && await ScalarAsync<int>("SELECT COUNT(*) FROM core.Branch WHERE TenantId = @tenantId AND Id = @b AND IsDeleted = 0", new { tenantId, b }) > 0,
        "DEPARTMENT" => i.DepartmentId is { } d && await ScalarAsync<int>("SELECT COUNT(*) FROM core.Department WHERE TenantId = @tenantId AND Id = @d AND IsDeleted = 0", new { tenantId, d }) > 0,
        "PROJECT" => i.ProjectId is { } p && await ScalarAsync<int>("SELECT COUNT(*) FROM prj.Project WHERE TenantId = @tenantId AND Id = @p AND IsDeleted = 0", new { tenantId, p }) > 0,
        _ => i.CompanyId is null && i.BranchId is null && i.DepartmentId is null && i.ProjectId is null,
    };

    // ------------------------------------------------------------ lookups
    public async Task<IReadOnlyList<LookupItem>> GetLookupAsync(long tenantId, string typeCode) =>
        (await QueryAsync<LookupItem>("""
            SELECT v.Id, v.ValueCode AS Code, v.ValueName AS Name, v.SortOrder
            FROM core.LookupValue v JOIN core.LookupType t ON t.Id = v.LookupTypeId
            WHERE t.TypeCode = @typeCode AND v.IsActive = 1 AND (v.TenantId IS NULL OR v.TenantId = @tenantId)
            ORDER BY v.SortOrder, v.ValueName
            """, new { tenantId, typeCode })).ToList();

    public async Task<IReadOnlyList<LookupItem>> ListCurrenciesAsync() =>
        (await QueryAsync<LookupItem>("SELECT Id, CurrencyCode AS Code, CurrencyName AS Name, 0 AS SortOrder FROM core.Currency ORDER BY CurrencyCode")).ToList();

    public async Task<IReadOnlyList<LookupItem>> ListCountriesAsync() =>
        (await QueryAsync<LookupItem>("SELECT Id, CountryCode AS Code, CountryName AS Name, 0 AS SortOrder FROM core.Country ORDER BY CountryName")).ToList();

    // ------------------------------------------------------------ audit
    public async Task<PagedResult<AuditLogDto>> ListAuditAsync(long tenantId, AuditQuery q, ProjectScope scope, long userId)
    {
        var where = """
            a.TenantId = @tenantId AND (@EntityName IS NULL OR a.EntityName = @EntityName) AND (@EntityId IS NULL OR a.EntityId = @EntityId)
            AND (@UserId IS NULL OR a.UserId = @UserId) AND (@ProjectId IS NULL OR a.ProjectId = @ProjectId)
            AND (@From IS NULL OR a.CreatedAt >= @From) AND (@To IS NULL OR a.CreatedAt < @To)
            AND (@search IS NULL OR a.Action LIKE @search OR a.EntityName LIKE @search)
            """;
        // H-05: narrower than the tenant → project rows of projects in scope, company rows of companies in scope, never tenant-level rows
        if (!scope.All)
            where += $"""

                AND a.EntityName NOT IN @TenantLevel AND a.EntityName NOT LIKE @TenantLevelPrefix
                AND ((a.ProjectId IS NOT NULL AND EXISTS (SELECT 1 FROM prj.Project p WHERE p.Id = a.ProjectId AND p.TenantId = a.TenantId
                                                          AND {ScopeSql.ProjectPredicate}))
                     OR (a.ProjectId IS NULL AND a.CompanyId IN @ScopeCompanyIds))
                """;
        var p = ScopeSql.Params(scope, userId, new { tenantId, q.EntityName, q.EntityId, q.UserId, q.ProjectId, q.From, q.To, search = Like(q.Search), q.Offset, q.PageSize });
        p.Add("TenantLevel", AuditScope.TenantLevelEntities);
        p.Add("TenantLevelPrefix", AuditScope.TenantLevelPrefix + "%");
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM core.AuditLog a WHERE {where}", p);
        var items = await QueryAsync<AuditLogDto>($"""
            SELECT a.Id, a.CreatedAt, a.UserId, u.FullName AS UserName, a.Action, a.EntityName, a.EntityId, a.BeforeJson, a.AfterJson, a.IpAddress, a.CompanyId, a.ProjectId
            FROM core.AuditLog a LEFT JOIN core.AppUser u ON u.Id = a.UserId
            WHERE {where} ORDER BY a.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<AuditLogDto>(items.ToList(), q.Page, q.PageSize, total);
    }

    // ------------------------------------------------------------ fiscal periods
    private const string PeriodSelect = "SELECT Id, PeriodCode, StartDate, EndDate, IsClosed, ClosedAt FROM core.FiscalPeriod";

    public async Task<IReadOnlyList<FiscalPeriodDto>> ListPeriodsAsync(long tenantId, long companyId) =>
        (await QueryAsync<FiscalPeriodDto>($"{PeriodSelect} WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0 ORDER BY StartDate DESC", new { tenantId, companyId })).ToList();

    public Task<FiscalPeriodDto?> GetPeriodAsync(long tenantId, long companyId, long id) =>
        FirstAsync<FiscalPeriodDto>($"{PeriodSelect} WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND IsDeleted = 0", new { tenantId, companyId, id });

    public Task<FiscalPeriodDto?> GetPeriodForUpdateAsync(long tenantId, long companyId, long id) =>
        FirstAsync<FiscalPeriodDto>("SELECT Id, PeriodCode, StartDate, EndDate, IsClosed, ClosedAt FROM core.FiscalPeriod WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND IsDeleted = 0",
            new { tenantId, companyId, id });

    public async Task<bool> PeriodOverlapsAsync(long tenantId, long companyId, DateOnly start, DateOnly end) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.FiscalPeriod WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0 AND StartDate <= @end AND EndDate >= @start",
            new { tenantId, companyId, start, end }) > 0;

    public Task<long> InsertPeriodAsync(long tenantId, long companyId, FiscalPeriodInput i, long userId) =>
        ScalarAsync<long>("INSERT core.FiscalPeriod(TenantId, CompanyId, PeriodCode, StartDate, EndDate, CreatedBy) OUTPUT inserted.Id VALUES (@tenantId, @companyId, @PeriodCode, @StartDate, @EndDate, @userId)",
            new { tenantId, companyId, i.PeriodCode, i.StartDate, i.EndDate, userId });

    public Task SetPeriodClosedAsync(long tenantId, long companyId, long id, bool closed, long userId) =>
        ExecAsync("""
            UPDATE core.FiscalPeriod SET IsClosed = @closed, ClosedAt = CASE WHEN @closed = 1 THEN sysutcdatetime() END, ClosedBy = CASE WHEN @closed = 1 THEN @userId END,
                UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id
            """, new { tenantId, companyId, id, closed, userId });

    public async Task<bool> IsDateInClosedPeriodAsync(long tenantId, long companyId, DateOnly date) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.FiscalPeriod WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0 AND IsClosed = 1 AND @date BETWEEN StartDate AND EndDate",
            new { tenantId, companyId, date }) > 0;
}
