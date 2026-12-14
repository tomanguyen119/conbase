using Conbase.Application.Abstractions;
using Conbase.Application.Integrations;
using Conbase.Infrastructure.Data;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class HrOnlineRepository(IDbSession db) : RepositoryBase(db), IHrOnlineRepository
{
    // ------------------------------------------------------------ endpoint
    public Task<HrEndpointRow?> GetEndpointAsync(long tenantId, bool forUpdate = false) =>
        FirstAsync<HrEndpointRow>($"""
            SELECT e.Id, e.TenantId, e.BaseUrl, e.SecretEncrypted, e.CompanyId, c.CompanyName, e.AutoLockLeavers, e.SyncIntervalMinutes, e.IsActive,
                   e.LastSyncAt, e.LastSyncStatus, e.RowVersion
            FROM core.IntegrationEndpoint e {(forUpdate ? "WITH (UPDLOCK, HOLDLOCK)" : "")} LEFT JOIN core.Company c ON c.Id = e.CompanyId
            WHERE e.TenantId = @tenantId AND e.SystemType = N'HRONLINE' AND e.IsDeleted = 0
            """, new { tenantId });

    public Task<long> InsertEndpointAsync(long tenantId, HrOnlineConfigInput i, string? secret, long userId) =>
        ScalarAsync<long>("""
            INSERT core.IntegrationEndpoint(TenantId, EndpointCode, EndpointName, SystemType, BaseUrl, AuthType, SecretEncrypted, IsActive,
                CompanyId, AutoLockLeavers, SyncIntervalMinutes, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, N'HRONLINE', N'HrOnline', N'HRONLINE', @BaseUrl, N'API_KEY', @secret, @IsActive, @CompanyId, @AutoLockLeavers, @SyncIntervalMinutes, @userId)
            """, new { tenantId, i.BaseUrl, secret, i.IsActive, i.CompanyId, i.AutoLockLeavers, i.SyncIntervalMinutes, userId });

    public async Task<bool> UpdateEndpointAsync(long tenantId, long id, HrOnlineConfigInput i, string? secret, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE core.IntegrationEndpoint SET BaseUrl = @BaseUrl, SecretEncrypted = COALESCE(@secret, SecretEncrypted), IsActive = @IsActive,
                CompanyId = @CompanyId, AutoLockLeavers = @AutoLockLeavers, SyncIntervalMinutes = @SyncIntervalMinutes, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE TenantId = @tenantId AND Id = @id AND RowVersion = @rowVersion
            """, new { tenantId, id, i.BaseUrl, secret, i.IsActive, i.CompanyId, i.AutoLockLeavers, i.SyncIntervalMinutes, rowVersion, userId }) == 1;

    public async Task<IReadOnlyList<DueEndpoint>> DueEndpointsAsync(DateTime now) =>
        (await QueryAsync<DueEndpoint>("""
            SELECT e.TenantId, e.CompanyId FROM core.IntegrationEndpoint e JOIN core.Tenant t ON t.Id = e.TenantId
            WHERE e.SystemType = N'HRONLINE' AND e.IsDeleted = 0 AND e.IsActive = 1 AND e.CompanyId IS NOT NULL AND e.SyncIntervalMinutes IS NOT NULL
              AND (e.LastSyncAt IS NULL OR e.LastSyncAt <= DATEADD(MINUTE, -e.SyncIntervalMinutes, @now))
            """, new { now })).ToList();

    public Task SetLastSyncAsync(long endpointId, DateTime at, string status) =>
        ExecAsync("UPDATE core.IntegrationEndpoint SET LastSyncAt = @at, LastSyncStatus = @status WHERE Id = @endpointId", new { endpointId, at, status });

    // ------------------------------------------------------------ runs
    public Task<long> StartRunAsync(long tenantId, long endpointId, string kind, string trigger, DateTime at, long? userId) =>
        ScalarAsync<long>("""
            INSERT core.IntegrationSyncRun(TenantId, EndpointId, SyncKind, TriggerType, StartedAt, Status, TriggeredBy)
            OUTPUT inserted.Id VALUES (@tenantId, @endpointId, @kind, @trigger, @at, N'RUNNING', @userId)
            """, new { tenantId, endpointId, kind, trigger, at, userId });

    public Task FinishRunAsync(long runId, DateTime at, string status, string? statsJson, string? message) =>
        ExecAsync("UPDATE core.IntegrationSyncRun SET FinishedAt = @at, Status = @status, StatsJson = @statsJson, Message = LEFT(@message, 2000) WHERE Id = @runId",
            new { runId, at, status, statsJson, message });

    public async Task<PagedResult<SyncRunDto>> ListRunsAsync(long tenantId, ListQuery q)
    {
        var p = new { tenantId, q.Offset, q.PageSize };
        var total = await ScalarAsync<long>("SELECT COUNT_BIG(*) FROM core.IntegrationSyncRun WHERE TenantId = @tenantId", p);
        var items = await QueryAsync<SyncRunDto>("""
            SELECT r.Id, r.SyncKind, r.TriggerType, r.StartedAt, r.FinishedAt, r.Status, r.StatsJson, r.Message, u.FullName AS TriggeredByName
            FROM core.IntegrationSyncRun r LEFT JOIN core.AppUser u ON u.Id = r.TriggeredBy
            WHERE r.TenantId = @tenantId ORDER BY r.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<SyncRunDto>(items.ToList(), q.Page, q.PageSize, total);
    }

    // ------------------------------------------------------------ departments
    public async Task<IReadOnlyList<HrDeptRow>> DepartmentsAsync(long tenantId, long companyId) =>
        (await QueryAsync<HrDeptRow>("""
            SELECT Id, DepartmentCode, DepartmentName, HrOnlineRef, ParentDepartmentId, HeadUserId, Status
            FROM core.Department WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0
            """, new { tenantId, companyId })).ToList();

    public Task<long> InsertDepartmentAsync(long tenantId, long companyId, string code, string name, string hrRef, string status) =>
        ScalarAsync<long>("""
            INSERT core.Department(TenantId, CompanyId, DepartmentCode, DepartmentName, HrOnlineRef, Status)
            OUTPUT inserted.Id VALUES (@tenantId, @companyId, @code, @name, @hrRef, @status)
            """, new { tenantId, companyId, code, name, hrRef, status });

    public Task UpdateDepartmentAsync(long id, string name, string hrRef, string status) =>
        ExecAsync("UPDATE core.Department SET DepartmentName = @name, HrOnlineRef = @hrRef, Status = @status, UpdatedAt = sysutcdatetime() WHERE Id = @id",
            new { id, name, hrRef, status });

    public Task SetDepartmentParentAsync(long id, long? parentId) =>
        ExecAsync("UPDATE core.Department SET ParentDepartmentId = @parentId, UpdatedAt = sysutcdatetime() WHERE Id = @id", new { id, parentId });

    public Task SetDepartmentHeadAsync(long id, long? headUserId) =>
        ExecAsync("UPDATE core.Department SET HeadUserId = @headUserId, UpdatedAt = sysutcdatetime() WHERE Id = @id", new { id, headUserId });

    // ------------------------------------------------------------ employees
    private const string EmpCols = "Id, EmployeeRef, EmployeeCode, FullName, Email, Phone, DepartmentRef, JobTitle, Status, TerminationDate, UserId";

    public async Task<IReadOnlyList<HrEmployeeRow>> EmployeesAsync(long tenantId) =>
        (await QueryAsync<HrEmployeeRow>($"SELECT {EmpCols} FROM core.HrEmployee WHERE TenantId = @tenantId", new { tenantId })).ToList();

    public Task<HrEmployeeRow?> GetEmployeeAsync(long tenantId, long id) =>
        FirstAsync<HrEmployeeRow>($"SELECT {EmpCols} FROM core.HrEmployee WHERE TenantId = @tenantId AND Id = @id", new { tenantId, id });

    public Task<long> InsertEmployeeAsync(long tenantId, HrEmployeeRow e, DateTime at) =>
        ScalarAsync<long>("""
            INSERT core.HrEmployee(TenantId, EmployeeRef, EmployeeCode, FullName, Email, Phone, DepartmentRef, JobTitle, Status, TerminationDate, FirstSyncedAt, LastSyncedAt)
            OUTPUT inserted.Id VALUES (@tenantId, @EmployeeRef, @EmployeeCode, @FullName, @Email, @Phone, @DepartmentRef, @JobTitle, @Status, @TerminationDate, @at, @at)
            """, new { tenantId, e.EmployeeRef, e.EmployeeCode, e.FullName, e.Email, e.Phone, e.DepartmentRef, e.JobTitle, e.Status, e.TerminationDate, at });

    public Task UpdateEmployeeAsync(long id, HrEmployeeRow e, DateTime at) =>
        ExecAsync("""
            UPDATE core.HrEmployee SET EmployeeCode = @EmployeeCode, FullName = @FullName, Email = @Email, Phone = @Phone, DepartmentRef = @DepartmentRef,
                JobTitle = @JobTitle, Status = @Status, TerminationDate = @TerminationDate, LastSyncedAt = @at
            WHERE Id = @id
            """, new { id, e.EmployeeCode, e.FullName, e.Email, e.Phone, e.DepartmentRef, e.JobTitle, e.Status, e.TerminationDate, at });

    public async Task<PagedResult<HrEmployeeDto>> ListEmployeesAsync(long tenantId, long? companyId, HrEmployeeQuery q)
    {
        var where = """
            e.TenantId = @tenantId AND (@status IS NULL OR e.Status = @status)
            AND (@link IS NULL OR (@link = 'linked' AND e.UserId IS NOT NULL) OR (@link = 'unlinked' AND e.UserId IS NULL))
            AND (@search IS NULL OR e.FullName LIKE @search OR e.EmployeeCode LIKE @search OR e.EmployeeRef LIKE @search OR e.Email LIKE @search)
            """;
        var p = new { tenantId, companyId, status = q.Status?.ToUpperInvariant(), link = q.Link?.ToLowerInvariant(), search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM core.HrEmployee e WHERE {where}", p);
        var items = await QueryAsync<HrEmployeeDto>($"""
            SELECT e.Id, e.EmployeeRef, e.EmployeeCode, e.FullName, e.Email, e.DepartmentRef, d.DepartmentName, e.JobTitle, e.Status, e.TerminationDate,
                   e.UserId, u.UserName, CAST(ISNULL(u.IsLocked, 0) AS bit) AS UserLocked, e.LastSyncedAt
            FROM core.HrEmployee e
            LEFT JOIN core.Department d ON d.TenantId = e.TenantId AND d.CompanyId = @companyId AND d.HrOnlineRef = e.DepartmentRef AND d.IsDeleted = 0
            LEFT JOIN core.AppUser u ON u.Id = e.UserId
            WHERE {where}
            ORDER BY CASE e.Status WHEN N'TERMINATED' THEN 1 ELSE 0 END, e.FullName OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<HrEmployeeDto>(items.ToList(), q.Page, q.PageSize, total);
    }

    // ------------------------------------------------------------ users
    public async Task<IReadOnlyList<HrUserRow>> InternalUsersAsync(long tenantId) =>
        (await QueryAsync<HrUserRow>("""
            SELECT Id, FullName, HrOnlineEmployeeRef, DepartmentId, IsLocked, Status, UserType
            FROM core.AppUser WHERE TenantId = @tenantId AND IsDeleted = 0 AND UserType = N'INTERNAL'
            """, new { tenantId })).ToList();

    public async Task<IReadOnlyList<long>> UserIdsByEmailAsync(long tenantId, string normalizedEmail) =>
        (await QueryAsync<long>("SELECT Id FROM core.AppUser WHERE TenantId = @tenantId AND NormalizedEmail = @normalizedEmail AND IsDeleted = 0 AND UserType = N'INTERNAL'",
            new { tenantId, normalizedEmail })).ToList();

    /// <summary>A reference belongs to one account: it is taken off any other account first.</summary>
    public Task SetUserHrRefAsync(long tenantId, long userId, string? hrRef) =>
        ExecAsync("""
            IF @hrRef IS NOT NULL
                UPDATE core.AppUser SET HrOnlineEmployeeRef = NULL, UpdatedAt = sysutcdatetime() WHERE TenantId = @tenantId AND HrOnlineEmployeeRef = @hrRef AND Id <> @userId;
            UPDATE core.AppUser SET HrOnlineEmployeeRef = @hrRef, UpdatedAt = sysutcdatetime() WHERE TenantId = @tenantId AND Id = @userId;
            """, new { tenantId, userId, hrRef });

    public Task SetEmployeeUserAsync(long employeeId, long? userId) =>
        ExecAsync("""
            IF @userId IS NOT NULL
                UPDATE o SET UserId = NULL FROM core.HrEmployee o JOIN core.HrEmployee e ON e.Id = @employeeId AND o.TenantId = e.TenantId
                WHERE o.UserId = @userId AND o.Id <> @employeeId;
            UPDATE core.HrEmployee SET UserId = @userId WHERE Id = @employeeId;
            """, new { employeeId, userId });

    public Task SetUserDepartmentAsync(long tenantId, long userId, long? departmentId) =>
        ExecAsync("UPDATE core.AppUser SET DepartmentId = @departmentId, UpdatedAt = sysutcdatetime() WHERE TenantId = @tenantId AND Id = @userId",
            new { tenantId, userId, departmentId });

    /// <summary>Same effect as an administrator's lock: sign-in refused, security stamp rotated, refresh tokens revoked.</summary>
    public Task LockUserAsync(long tenantId, long userId) =>
        ExecAsync("""
            UPDATE core.AppUser SET IsLocked = 1, FailedLoginCount = 0, LockoutEndAt = NULL, SecurityStamp = NEWID(), UpdatedAt = sysutcdatetime()
            WHERE TenantId = @tenantId AND Id = @userId;
            UPDATE core.RefreshToken SET RevokedAt = sysutcdatetime(), RevokedReason = N'HR_TERMINATED' WHERE UserId = @userId AND RevokedAt IS NULL;
            """, new { tenantId, userId });

    public Task<int> PendingTaskCountAsync(long tenantId, long userId) =>
        ScalarAsync<int>("""
            SELECT COUNT(*) FROM wf.WorkflowTask t JOIN wf.WorkflowInstance i ON i.Id = t.InstanceId
            WHERE t.TenantId = @tenantId AND t.AssigneeUserId = @userId AND t.Status = N'PENDING' AND i.Status = N'PENDING'
            """, new { tenantId, userId });

    public Task<long?> ProjectIdByCodeAsync(long tenantId, long companyId, string projectCode) =>
        FirstAsync<long?>("SELECT Id FROM prj.Project WHERE TenantId = @tenantId AND CompanyId = @companyId AND ProjectCode = @projectCode AND IsDeleted = 0",
            new { tenantId, companyId, projectCode });
}
