using Conbase.Shared;

namespace Conbase.Application.Integrations;

// ------------------------------------------------------------------ configuration
public sealed record HrOnlineConfigDto(bool Configured, string? BaseUrl, string? ApiKeyHint, long? CompanyId, string? CompanyName, bool AutoLockLeavers,
    int? SyncIntervalMinutes, bool IsActive, DateTime? LastSyncAt, string? LastSyncStatus, string? RowVersion);
/// <summary>ApiKey is write-only: null keeps the stored key.</summary>
public sealed record HrOnlineConfigInput(string BaseUrl, string? ApiKey, long CompanyId, bool AutoLockLeavers, int? SyncIntervalMinutes, bool IsActive,
    string? RowVersion);
public sealed record HrOnlineTestResult(bool Ok, string Message, int Departments, int Employees);

public sealed record SyncRunDto(long Id, string SyncKind, string TriggerType, DateTime StartedAt, DateTime? FinishedAt, string Status,
    string? StatsJson, string? Message, string? TriggeredByName);
public sealed record DirectorySyncStats(int DepartmentsCreated, int DepartmentsUpdated, int EmployeesNew, int EmployeesUpdated, int UsersLinked,
    int UsersMoved, int UsersLocked, int LeaversNotLocked, int LeaverPendingTasks, IReadOnlyList<string> Errors);
public sealed record LaborPullInput(long FiscalPeriodId);
public sealed record LaborPullStats(int Imported, int AlreadyImported, int Skipped, decimal Amount, IReadOnlyList<string> Errors);

public sealed record HrEmployeeDto(long Id, string EmployeeRef, string? EmployeeCode, string FullName, string? Email, string? DepartmentRef,
    string? DepartmentName, string? JobTitle, string Status, DateOnly? TerminationDate, long? UserId, string? UserName, bool UserLocked, DateTime LastSyncedAt);
public sealed class HrEmployeeQuery : ListQuery
{
    /// <summary>linked | unlinked</summary>
    public string? Link { get; set; }
}
public sealed record LinkUserInput(long? UserId);

// ------------------------------------------------------------------ HrOnline connector contract v1 (see docs/06-api.md)
public sealed record HrDepartment(string? Ref, string? Code, string? Name, string? ParentRef, string? HeadEmployeeRef, bool? Active);
public sealed record HrEmployee(string? Ref, string? Code, string? FullName, string? Email, string? Phone, string? DepartmentRef, string? JobTitle,
    string? Status, DateOnly? TerminationDate);
public sealed record HrLaborCost(string? BatchRef, string? ProjectCode, int? EmployeeCount, decimal? Amount);

public sealed record HrEndpoint(string BaseUrl, string ApiKey);

public interface IHrOnlineClient
{
    Task<IReadOnlyList<HrDepartment>> DepartmentsAsync(HrEndpoint e, CancellationToken ct = default);
    Task<IReadOnlyList<HrEmployee>> EmployeesAsync(HrEndpoint e, CancellationToken ct = default);
    Task<IReadOnlyList<HrLaborCost>> LaborCostsAsync(HrEndpoint e, string period, CancellationToken ct = default);
}

/// <summary>HrOnline could not be reached or answered with something unusable. The message never contains the key or the response body.</summary>
public sealed class HrOnlineException(string message) : Exception(message);

// ------------------------------------------------------------------ persistence
public sealed record HrEndpointRow(long Id, long TenantId, string? BaseUrl, string? SecretEncrypted, long? CompanyId, string? CompanyName, bool AutoLockLeavers,
    int? SyncIntervalMinutes, bool IsActive, DateTime? LastSyncAt, string? LastSyncStatus, byte[] RowVersion);
public sealed record HrDeptRow(long Id, string DepartmentCode, string DepartmentName, string? HrOnlineRef, long? ParentDepartmentId, long? HeadUserId, string Status);
public sealed record HrEmployeeRow(long Id, string EmployeeRef, string? EmployeeCode, string FullName, string? Email, string? Phone, string? DepartmentRef,
    string? JobTitle, string Status, DateOnly? TerminationDate, long? UserId);
public sealed record HrUserRow(long Id, string FullName, string? HrOnlineEmployeeRef, long? DepartmentId, bool IsLocked, string Status, string UserType);
public sealed record DueEndpoint(long TenantId, long CompanyId);

public interface IHrOnlineRepository
{
    Task<HrEndpointRow?> GetEndpointAsync(long tenantId, bool forUpdate = false);
    Task<long> InsertEndpointAsync(long tenantId, HrOnlineConfigInput i, string? secret, long userId);
    Task<bool> UpdateEndpointAsync(long tenantId, long id, HrOnlineConfigInput i, string? secret, byte[] rowVersion, long userId);
    Task<IReadOnlyList<DueEndpoint>> DueEndpointsAsync(DateTime now);
    Task SetLastSyncAsync(long endpointId, DateTime at, string status);

    Task<long> StartRunAsync(long tenantId, long endpointId, string kind, string trigger, DateTime at, long? userId);
    Task FinishRunAsync(long runId, DateTime at, string status, string? statsJson, string? message);
    Task<PagedResult<SyncRunDto>> ListRunsAsync(long tenantId, ListQuery q);

    Task<IReadOnlyList<HrDeptRow>> DepartmentsAsync(long tenantId, long companyId);
    Task<long> InsertDepartmentAsync(long tenantId, long companyId, string code, string name, string hrRef, string status);
    Task UpdateDepartmentAsync(long id, string name, string hrRef, string status);
    Task SetDepartmentParentAsync(long id, long? parentId);
    Task SetDepartmentHeadAsync(long id, long? headUserId);

    Task<IReadOnlyList<HrEmployeeRow>> EmployeesAsync(long tenantId);
    Task<long> InsertEmployeeAsync(long tenantId, HrEmployeeRow e, DateTime at);
    Task UpdateEmployeeAsync(long id, HrEmployeeRow e, DateTime at);
    Task<PagedResult<HrEmployeeDto>> ListEmployeesAsync(long tenantId, long? companyId, HrEmployeeQuery q);
    Task<HrEmployeeRow?> GetEmployeeAsync(long tenantId, long id);

    Task<IReadOnlyList<HrUserRow>> InternalUsersAsync(long tenantId);
    Task<IReadOnlyList<long>> UserIdsByEmailAsync(long tenantId, string normalizedEmail);
    Task SetUserHrRefAsync(long tenantId, long userId, string? hrRef);
    Task SetEmployeeUserAsync(long employeeId, long? userId);
    Task SetUserDepartmentAsync(long tenantId, long userId, long? departmentId);
    Task LockUserAsync(long tenantId, long userId);
    Task<int> PendingTaskCountAsync(long tenantId, long userId);

    Task<long?> ProjectIdByCodeAsync(long tenantId, long companyId, string projectCode);
}
