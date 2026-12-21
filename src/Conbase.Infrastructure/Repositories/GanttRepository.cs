using Conbase.Application.Abstractions;
using Conbase.Application.Work;
using Conbase.Infrastructure.Data;
using Dapper;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Gantt reads and writes (V085). Every query is bound to one project; the service checks the caller's scope on that project first.</summary>
public sealed class GanttRepository(IDbSession db) : RepositoryBase(db), IGanttRepository
{
    private async Task<IReadOnlyList<T>> Q<T>(string sql, object? p = null) => (await QueryAsync<T>(sql, p)).AsList();

    public Task<IReadOnlyList<GanttRow>> TasksAsync(long tenantId, long projectId, int max) => Q<GanttRow>($"""
        SELECT TOP (@max) t.Id, t.TaskNo, t.Title, t.ParentTaskId, t.StatusCode, ISNULL(s.StatusName, t.StatusCode) AS StatusName, t.Status AS Category,
               t.AssigneeUserId, a.FullName AS AssigneeName, t.StartDate, t.DueDate, t.IsMilestone, t.ProgressPercent, t.ActualStart, t.CompletedAt,
               t.SortOrder, {RowVersionB64("t.RowVersion")} AS RowVersion
        FROM prj.ProjectTask t
        LEFT JOIN prj.TaskStatus s ON s.TenantId = t.TenantId AND s.StatusCode = t.StatusCode
        LEFT JOIN core.AppUser a ON a.Id = t.AssigneeUserId
        WHERE t.ProjectId = @projectId AND t.TenantId = @tenantId AND t.IsDeleted = 0
        ORDER BY t.SortOrder, t.Id
        """, new { tenantId, projectId, max });

    public Task<IReadOnlyList<GanttDependencyRow>> DependenciesAsync(long projectId) => Q<GanttDependencyRow>("""
        SELECT d.Id, d.PredecessorTaskId, d.SuccessorTaskId, d.DependencyType, d.LagDays
        FROM prj.TaskDependency d
        JOIN prj.ProjectTask p ON p.Id = d.PredecessorTaskId AND p.IsDeleted = 0
        JOIN prj.ProjectTask s ON s.Id = d.SuccessorTaskId AND s.IsDeleted = 0
        WHERE d.ProjectId = @projectId ORDER BY d.Id
        """, new { projectId });

    public Task<IReadOnlyList<GanttWbsSync>> WbsSyncAsync(long tenantId, long projectId) => Q<GanttWbsSync>("""
        SELECT t.Id AS TaskId, t.WbsItemId, w.WbsCode, t.ActualEnd, t.WbsSyncedAt, t.ProgressManualAt
        FROM prj.ProjectTask t LEFT JOIN prj.WbsItem w ON w.Id = t.WbsItemId
        WHERE t.ProjectId = @projectId AND t.TenantId = @tenantId AND t.IsDeleted = 0 AND t.WbsItemId IS NOT NULL
        """, new { tenantId, projectId });

    public Task<IReadOnlyList<GanttBaseline>> BaselinesAsync(long projectId) => Q<GanttBaseline>("""
        SELECT b.Id, b.BaselineNo, b.BaselineName, b.CreatedAt, (SELECT COUNT(*) FROM prj.TaskBaselineItem i WHERE i.BaselineId = b.Id) AS TaskCount
        FROM prj.WbsBaseline b WHERE b.ProjectId = @projectId ORDER BY b.BaselineNo DESC
        """, new { projectId });

    public Task<IReadOnlyList<GanttBaselineDate>> BaselineDatesAsync(long projectId, long baselineId) => Q<GanttBaselineDate>("""
        SELECT i.TaskId, i.StartDate, i.DueDate FROM prj.TaskBaselineItem i JOIN prj.WbsBaseline b ON b.Id = i.BaselineId
        WHERE i.BaselineId = @baselineId AND b.ProjectId = @projectId
        """, new { projectId, baselineId });

    public Task<IReadOnlyList<GanttProjectMilestone>> ProjectMilestonesAsync(long projectId) => Q<GanttProjectMilestone>("""
        SELECT Id, MilestoneName, PlannedDate, ActualDate, Status FROM prj.Milestone WHERE ProjectId = @projectId AND Status <> N'CANCELLED'
        ORDER BY PlannedDate, Id
        """, new { projectId });

    public Task<string?> ProjectLabelAsync(long tenantId, long projectId) => ScalarAsync<string?>(
        "SELECT ProjectCode + N' – ' + ProjectName FROM prj.Project WHERE Id = @projectId AND TenantId = @tenantId", new { tenantId, projectId });

    // serialises schedule changes of one project: two people rescheduling at once cannot both pass the dependency check on stale data
    public Task LockProjectTasksAsync(long projectId) => ExecAsync(
        "SELECT COUNT(*) FROM prj.Project WITH (UPDLOCK, HOLDLOCK) WHERE Id = @projectId", new { projectId });

    public Task<long> InsertDependencyAsync(long tenantId, long projectId, GanttNewDependency d, long userId) => ScalarAsync<long>("""
        INSERT prj.TaskDependency (TenantId, ProjectId, PredecessorTaskId, SuccessorTaskId, DependencyType, LagDays, CreatedBy) OUTPUT INSERTED.Id
        VALUES (@tenantId, @projectId, @PredecessorTaskId, @SuccessorTaskId, @DependencyType, @LagDays, @userId)
        """, new { tenantId, projectId, userId, d.PredecessorTaskId, d.SuccessorTaskId, d.DependencyType, d.LagDays });

    public Task<GanttDependencyRow?> DependencyAsync(long projectId, long id) => FirstAsync<GanttDependencyRow>("""
        SELECT Id, PredecessorTaskId, SuccessorTaskId, DependencyType, LagDays FROM prj.TaskDependency WHERE Id = @id AND ProjectId = @projectId
        """, new { projectId, id });

    public Task DeleteDependencyAsync(long id) => ExecAsync("DELETE prj.TaskDependency WHERE Id = @id", new { id });

    public async Task<bool> SetDatesAsync(long taskId, DateOnly start, DateOnly due, byte[] rowVersion, long userId) => await ExecAsync("""
        UPDATE prj.ProjectTask SET StartDate = @start, DueDate = @due,
               OverdueNotifiedOn = CASE WHEN DueDate IS NULL OR DueDate <> @due THEN NULL ELSE OverdueNotifiedOn END,
               UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @taskId AND IsDeleted = 0 AND RowVersion = @rowVersion
        """, new { taskId, start, due, rowVersion, userId }) == 1;
}
