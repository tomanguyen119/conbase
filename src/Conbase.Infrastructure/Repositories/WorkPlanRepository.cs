using Conbase.Application.Abstractions;
using Conbase.Application.Work;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Dapper;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Calendar and workload reads (V086). Visibility uses the same scope predicate as the task list; HR data is joined in place, never copied.</summary>
public sealed class WorkPlanRepository(IDbSession db) : RepositoryBase(db), IWorkPlanRepository
{
    private async Task<IReadOnlyList<T>> Q<T>(string sql, object? p = null) => (await QueryAsync<T>(sql, p)).AsList();

    private const string OpenCats = "(N'TODO', N'IN_PROGRESS')";
    private const string Involved = """
        (t.AssigneeUserId = @userId OR EXISTS (SELECT 1 FROM prj.TaskMember im WHERE im.TaskId = t.Id AND im.UserId = @userId))
        """;

    // ---- capacity (core.Setting, tenant level) ---------------------------------------------------------------------------------------

    public Task<CapacitySettingRow?> CapacityAsync(long tenantId) => FirstAsync<CapacitySettingRow>($"""
        SELECT Id, SettingValue, {RowVersionB64("RowVersion")} AS RowVersion FROM core.Setting
        WHERE TenantId = @tenantId AND CompanyId IS NULL AND SettingKey = @key AND IsDeleted = 0
        """, new { tenantId, key = WorkPlanService.CapacityKey });

    public async Task<bool> SaveCapacityAsync(long tenantId, string value, byte[]? rowVersion, long userId)
    {
        var p = new { tenantId, key = WorkPlanService.CapacityKey, value, rowVersion, userId };
        if (rowVersion is null)
            // first save: refused (409) when someone saved in the meantime – their row version was not seen
            return await ExecAsync("""
                INSERT core.Setting (TenantId, CompanyId, SettingKey, SettingValue, CreatedBy)
                SELECT @tenantId, NULL, @key, @value, @userId
                WHERE NOT EXISTS (SELECT 1 FROM core.Setting WITH (UPDLOCK, HOLDLOCK)
                                  WHERE TenantId = @tenantId AND CompanyId IS NULL AND SettingKey = @key AND IsDeleted = 0)
                """, p) == 1;
        return await ExecAsync("""
            UPDATE core.Setting SET SettingValue = @value, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE TenantId = @tenantId AND CompanyId IS NULL AND SettingKey = @key AND IsDeleted = 0 AND RowVersion = @rowVersion
            """, p) == 1;
    }

    // ---- calendar ------------------------------------------------------------------------------------------------------------------

    public Task<IReadOnlyList<CalendarTask>> CalendarTasksAsync(long tenantId, long companyId, CalendarQuery q, ProjectScope scope, long userId, DateOnly today,
        int max) => Q<CalendarTask>($"""
        SELECT TOP (@max) t.Id, t.TaskNo, t.Title, t.ProjectId, p.ProjectCode, ISNULL(s.StatusName, t.StatusCode) AS StatusName, t.Status AS Category,
               t.Priority, t.AssigneeUserId, a.FullName AS AssigneeName, t.StartDate, t.DueDate, t.IsMilestone,
               CAST(CASE WHEN t.Status IN {OpenCats} AND t.DueDate < @today THEN 1 ELSE 0 END AS bit) AS Overdue, {RowVersionB64("t.RowVersion")} AS RowVersion
        FROM prj.ProjectTask t
        JOIN prj.Project p ON p.Id = t.ProjectId
        LEFT JOIN prj.TaskStatus s ON s.TenantId = t.TenantId AND s.StatusCode = t.StatusCode
        LEFT JOIN core.AppUser a ON a.Id = t.AssigneeUserId
        WHERE t.TenantId = @tenantId AND t.CompanyId = @companyId AND t.IsDeleted = 0 AND p.IsDeleted = 0
          AND (t.StartDate IS NOT NULL OR t.DueDate IS NOT NULL)
          AND ISNULL(t.StartDate, t.DueDate) <= @to AND ISNULL(t.DueDate, t.StartDate) >= @from
          AND (@projectId IS NULL OR t.ProjectId = @projectId)
          AND (@mine = 0 OR {Involved})
          AND ({Involved} OR {ScopeSql.ProjectPredicate})
        ORDER BY ISNULL(t.StartDate, t.DueDate), t.SortOrder, t.Id
        """, ScopeSql.Params(scope, userId, new { tenantId, companyId, from = q.From, to = q.To, projectId = q.ProjectId, mine = q.Mine, userId, today, max }));

    public Task<IReadOnlyList<CalendarMilestone>> MilestonesAsync(long projectId, DateOnly from, DateOnly to) => Q<CalendarMilestone>("""
        SELECT Id, ProjectId, MilestoneName, PlannedDate, ActualDate, Status FROM prj.Milestone
        WHERE ProjectId = @projectId AND Status <> N'CANCELLED' AND PlannedDate BETWEEN @from AND @to
        ORDER BY PlannedDate, Id
        """, new { projectId, from, to });

    public Task<string?> ProjectLabelAsync(long tenantId, long projectId) => ScalarAsync<string?>(
        "SELECT ProjectCode + N' – ' + ProjectName FROM prj.Project WHERE Id = @projectId AND TenantId = @tenantId", new { tenantId, projectId });

    // ---- workload ------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Leaf tasks only (a parent's estimate and its sub-tasks' estimates would otherwise be counted twice), not cancelled, not milestones, with an
    /// assignee and a due date, overlapping the window, on projects in the caller's scope (involvement alone does not reveal other people's load).
    /// </summary>
    public Task<IReadOnlyList<WorkloadTaskRow>> WorkloadTasksAsync(long tenantId, long companyId, WorkloadQuery q, ProjectScope scope, long userId) =>
        Q<WorkloadTaskRow>($"""
        SELECT t.Id AS TaskId, t.AssigneeUserId, t.StartDate, t.DueDate, t.EstimatedHours
        FROM prj.ProjectTask t
        JOIN prj.Project p ON p.Id = t.ProjectId
        WHERE t.TenantId = @tenantId AND t.CompanyId = @companyId AND t.IsDeleted = 0 AND p.IsDeleted = 0
          AND t.Status <> N'CANCELLED' AND t.IsMilestone = 0 AND t.AssigneeUserId IS NOT NULL AND t.DueDate IS NOT NULL
          AND ISNULL(t.StartDate, t.DueDate) <= @to AND t.DueDate >= @from
          AND (@projectId IS NULL OR t.ProjectId = @projectId)
          AND NOT EXISTS (SELECT 1 FROM prj.ProjectTask c WHERE c.ParentTaskId = t.Id AND c.IsDeleted = 0 AND c.Status <> N'CANCELLED')
          AND {ScopeSql.ProjectPredicate}
        """, ScopeSql.Params(scope, userId, new { tenantId, companyId, from = q.From, to = q.To, projectId = q.ProjectId }));

    public Task<IReadOnlyList<long>> ProjectMemberIdsAsync(long projectId) => Q<long>("""
        SELECT m.UserId FROM prj.ProjectMember m WHERE m.ProjectId = @projectId AND m.IsActive = 1
        UNION SELECT p.ProjectManagerUserId FROM prj.Project p WHERE p.Id = @projectId AND p.ProjectManagerUserId IS NOT NULL
        """, new { projectId });

    public Task<IReadOnlyList<WorkloadPersonRow>> PeopleAsync(long tenantId, IReadOnlyCollection<long> userIds, long? departmentId) => Q<WorkloadPersonRow>($"""
        SELECT u.Id AS UserId, u.FullName, h.EmployeeCode, d.DepartmentName, h.JobTitle, h.Status AS HrStatus, h.TerminationDate
        FROM core.AppUser u
        LEFT JOIN core.HrEmployee h ON h.TenantId = u.TenantId AND h.UserId = u.Id
        LEFT JOIN core.Department d ON d.Id = u.DepartmentId AND d.IsDeleted = 0
        WHERE u.TenantId = @tenantId AND u.Id IN (SELECT CAST(value AS bigint) FROM {SqlCompat.SplitCsv("@ids")} s)
          AND (@departmentId IS NULL OR u.DepartmentId = @departmentId)
        """, new { tenantId, ids = SqlCompat.Csv(string.Join(',', userIds)), departmentId });

    public Task<IReadOnlyList<LoggedRow>> LoggedAsync(long tenantId, long companyId, IReadOnlyCollection<long> userIds, DateOnly from, DateOnly to, long? projectId,
        ProjectScope scope, long userId) => Q<LoggedRow>($"""
        SELECT e.UserId, e.WorkDate, SUM(e.Hours) AS Hours
        FROM prj.TimeEntry e
        JOIN prj.Timesheet s ON s.Id = e.TimesheetId
        JOIN prj.Project p ON p.Id = e.ProjectId
        WHERE e.TenantId = @tenantId AND s.CompanyId = @companyId AND e.WorkDate BETWEEN @from AND @to
          AND e.UserId IN (SELECT CAST(value AS bigint) FROM {SqlCompat.SplitCsv("@ids")} s)
          AND (@projectId IS NULL OR e.ProjectId = @projectId)
          AND {ScopeSql.ProjectPredicate}
        GROUP BY e.UserId, e.WorkDate
        """, ScopeSql.Params(scope, userId, new { tenantId, companyId, from, to, projectId, ids = SqlCompat.Csv(string.Join(',', userIds)) }));

    public async Task<bool> HrLinkedAsync(long tenantId) =>
        await ScalarAsync<int>("SELECT CASE WHEN EXISTS (SELECT 1 FROM core.HrEmployee WHERE TenantId = @tenantId AND UserId IS NOT NULL) THEN 1 ELSE 0 END",
            new { tenantId }) == 1;
}
