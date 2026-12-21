using Conbase.Application.Abstractions;
using Conbase.Shared;

namespace Conbase.Application.Admin;

public sealed record CompanyDto(long Id, string CompanyCode, string CompanyName, string? ShortName, string? TaxCode, string? Address,
    string? Phone, string? Email, long? ParentCompanyId, long BaseCurrencyId, string Status);
public sealed record CompanyInput(string CompanyCode, string CompanyName, string? ShortName, string? TaxCode, string? Address,
    string? Phone, string? Email, long? ParentCompanyId, string BaseCurrencyCode);

public sealed record BranchDto(long Id, long CompanyId, string BranchCode, string BranchName, string? Address, string Status);
public sealed record BranchInput(string BranchCode, string BranchName, string? Address, string Status = "ACTIVE");

public sealed record DepartmentDto(long Id, long CompanyId, string DepartmentCode, string DepartmentName, long? ParentDepartmentId,
    long? BranchId, long? HeadUserId, string? HeadUserName, string Status);
public sealed record DepartmentInput(string DepartmentCode, string DepartmentName, long? ParentDepartmentId, long? BranchId, long? HeadUserId, string Status = "ACTIVE");

public sealed record UserListItem(long Id, string UserName, string FullName, string Email, string? Phone, string UserType,
    string? DepartmentName, bool IsTenantAdmin, bool IsLocked, string Status, DateTime? LastLoginAt);
public sealed record RoleAssignmentDto(long Id, long? UserId, long? GroupId, long RoleId, string RoleCode, string RoleName, string ScopeType,
    long? CompanyId, long? BranchId, long? DepartmentId, long? ProjectId, string? ScopeLabel, DateOnly? ValidFrom, DateOnly? ValidTo);
public sealed record UserDetail(long Id, string UserName, string FullName, string Email, string? Phone, string UserType, long? PartnerId,
    long? DepartmentId, string? HrOnlineEmployeeRef, bool IsTenantAdmin, bool IsLocked, bool MustChangePassword, string Status,
    IReadOnlyList<long> CompanyIds, IReadOnlyList<RoleAssignmentDto> Roles);
public sealed record CreateUserInput(string UserName, string FullName, string Email, string? Phone, string Password, string UserType,
    long? PartnerId, long? DepartmentId, string? HrOnlineEmployeeRef, IReadOnlyList<long> CompanyIds);
public sealed record UpdateUserInput(string FullName, string Email, string? Phone, long? DepartmentId, string? HrOnlineEmployeeRef,
    string Status, IReadOnlyList<long> CompanyIds);
public sealed record ResetPasswordInput(string NewPassword);
public sealed record RoleAssignmentInput(long RoleId, string ScopeType, long? CompanyId, long? BranchId, long? DepartmentId, long? ProjectId,
    DateOnly? ValidFrom, DateOnly? ValidTo);

public sealed record RoleDto(long Id, string RoleCode, string RoleName, string? Description, bool IsSystem, int PermissionCount, int AssignmentCount);
public sealed record RoleDetail(long Id, string RoleCode, string RoleName, string? Description, bool IsSystem, IReadOnlyList<string> Permissions);
public sealed record RoleInput(string RoleCode, string RoleName, string? Description, IReadOnlyList<string> Permissions);
public sealed record PermissionDto(long Id, string PermissionCode, string ModuleCode, string FeatureCode, string ActionCode, string? Description);

public sealed record LookupItem(long Id, string Code, string Name, int SortOrder);
public sealed record AuditLogDto(long Id, DateTime CreatedAt, long? UserId, string? UserName, string Action, string EntityName, long? EntityId,
    string? BeforeJson, string? AfterJson, string? IpAddress, long? CompanyId = null, long? ProjectId = null);
public sealed class AuditQuery : ListQuery
{
    public string? EntityName { get; set; }
    public long? EntityId { get; set; }
    public long? UserId { get; set; }
    /// <summary>H-05: rows of one project (V108, core.AuditLog.ProjectId).</summary>
    public long? ProjectId { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
}
public sealed record FiscalPeriodDto(long Id, string PeriodCode, DateOnly StartDate, DateOnly EndDate, bool IsClosed, DateTime? ClosedAt);
public sealed record FiscalPeriodInput(string PeriodCode, DateOnly StartDate, DateOnly EndDate);
public sealed record PeriodActionInput(string? Reason);
public sealed record GenerateYearInput(int Year);

public interface IAdminRepository
{
    // companies
    Task<IReadOnlyList<CompanyDto>> ListCompaniesAsync(long tenantId);
    Task<CompanyDto?> GetCompanyAsync(long tenantId, long id);
    Task<long?> FindCurrencyIdAsync(string code);
    Task<bool> CompanyCodeExistsAsync(long tenantId, string code, long? excludeId);
    Task<long> InsertCompanyAsync(long tenantId, CompanyInput input, long currencyId, long userId);
    Task UpdateCompanyAsync(long tenantId, long id, CompanyInput input, long currencyId, long userId);
    Task GrantCompanyToUserAsync(long tenantId, long userId, long companyId, bool isDefault);
    // branches / departments
    Task<IReadOnlyList<BranchDto>> ListBranchesAsync(long tenantId, long companyId);
    Task<BranchDto?> GetBranchAsync(long tenantId, long companyId, long id);
    Task<long> InsertBranchAsync(long tenantId, long companyId, BranchInput input, long userId);
    Task UpdateBranchAsync(long tenantId, long companyId, long id, BranchInput input, long userId);
    Task<bool> BranchCodeExistsAsync(long companyId, string code, long? excludeId);
    Task<IReadOnlyList<DepartmentDto>> ListDepartmentsAsync(long tenantId, long companyId);
    Task<DepartmentDto?> GetDepartmentAsync(long tenantId, long companyId, long id);
    Task<long> InsertDepartmentAsync(long tenantId, long companyId, DepartmentInput input, long userId);
    Task UpdateDepartmentAsync(long tenantId, long companyId, long id, DepartmentInput input, long userId);
    Task<bool> DepartmentCodeExistsAsync(long companyId, string code, long? excludeId);
    // users
    Task<PagedResult<UserListItem>> ListUsersAsync(long tenantId, ListQuery q);
    Task<UserDetail?> GetUserAsync(long tenantId, long id);
    Task<bool> UserNameOrEmailExistsAsync(long tenantId, string userName, string normalizedEmail, long? excludeId);
    Task<long> InsertUserAsync(long tenantId, CreateUserInput input, string passwordHash, long createdBy);
    Task UpdateUserAsync(long tenantId, long id, UpdateUserInput input, long updatedBy);
    Task SetUserCompaniesAsync(long tenantId, long userId, IReadOnlyList<long> companyIds);
    Task<int> CountValidCompaniesAsync(long tenantId, IReadOnlyList<long> companyIds);
    Task SetLockAsync(long tenantId, long userId, bool locked, long updatedBy);
    Task SetPasswordAsync(long tenantId, long userId, string hash, bool mustChange, long updatedBy);
    Task<bool> PartnerExistsAsync(long tenantId, long partnerId);
    // roles & permissions
    Task<IReadOnlyList<PermissionDto>> ListPermissionsAsync();
    Task<IReadOnlyList<long>> ResolvePermissionIdsAsync(IReadOnlyList<string> codes);
    Task<IReadOnlyList<RoleDto>> ListRolesAsync(long tenantId);
    Task<RoleDetail?> GetRoleAsync(long tenantId, long id);
    Task<bool> RoleCodeExistsAsync(long tenantId, string code, long? excludeId);
    Task<long> InsertRoleAsync(long tenantId, RoleInput input, long userId);
    Task UpdateRoleAsync(long tenantId, long id, RoleInput input, long userId);
    Task SetRolePermissionsAsync(long tenantId, long roleId, IReadOnlyList<long> permissionIds, long userId);
    Task<long> InsertRoleAssignmentAsync(long tenantId, long userId, RoleAssignmentInput input, long createdBy);
    Task<RoleAssignmentDto?> GetRoleAssignmentAsync(long tenantId, long id);
    Task DeleteRoleAssignmentAsync(long tenantId, long id, long deletedBy);
    Task<bool> ScopeTargetValidAsync(long tenantId, RoleAssignmentInput input);
    // lookups
    Task<IReadOnlyList<LookupItem>> GetLookupAsync(long tenantId, string typeCode);
    Task<IReadOnlyList<LookupItem>> ListCurrenciesAsync();
    Task<IReadOnlyList<LookupItem>> ListCountriesAsync();
    // audit
    /// <summary>H-05: rows the caller may see under the data scope of core.audit.view (see <see cref="AuditScope"/>).</summary>
    Task<PagedResult<AuditLogDto>> ListAuditAsync(long tenantId, AuditQuery q, ProjectScope scope, long userId);
    // fiscal periods
    Task<IReadOnlyList<FiscalPeriodDto>> ListPeriodsAsync(long tenantId, long companyId);
    Task<FiscalPeriodDto?> GetPeriodAsync(long tenantId, long companyId, long id);
    Task<bool> PeriodOverlapsAsync(long tenantId, long companyId, DateOnly start, DateOnly end);
    Task<long> InsertPeriodAsync(long tenantId, long companyId, FiscalPeriodInput input, long userId);
    Task SetPeriodClosedAsync(long tenantId, long companyId, long id, bool closed, long userId);
    Task<FiscalPeriodDto?> GetPeriodForUpdateAsync(long tenantId, long companyId, long id);
    Task<bool> IsDateInClosedPeriodAsync(long tenantId, long companyId, DateOnly date);
}

/// <summary>
/// H-05 (A B-03): who sees which audit row. A tenant-wide scope (TENANT, or the tenant administrator) sees every row of the tenant. Any narrower
/// scope sees a row of a project (ProjectId) when the project is in that scope, and a row without project when it belongs to a company of the
/// scope (COMPANY). Rows about users, roles, grants, companies and security settings are tenant-level: tenant-wide scope only.
/// </summary>
public static class AuditScope
{
    public static readonly string[] TenantLevelEntities =
        ["core.AppUser", "core.Role", "core.RoleAssignment", "core.Company", "core.Setting", "core.IntegrationEndpoint", "core.PushSubscription", "core.HrEmployee"];
    public const string TenantLevelPrefix = "sec.";
}
