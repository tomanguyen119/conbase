using Conbase.Application.Abstractions;
using Conbase.Application.Work;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;
using Dapper;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Timesheets and time entries (V086). Every read is bound to the tenant; the service checks ownership, company and scope.</summary>
public sealed class TimesheetRepository(IDbSession db) : RepositoryBase(db), ITimesheetRepository
{
    private async Task<IReadOnlyList<T>> Q<T>(string sql, object? p = null) => (await QueryAsync<T>(sql, p)).AsList();

    private static string Header(string hint) => $"""
        SELECT s.Id, s.CompanyId, s.UserId, u.FullName AS UserName, s.WeekStart, s.Status, s.TotalHours, s.WorkflowInstanceId, s.SubmittedAt, s.SubmitNote,
               s.DecidedAt, d.FullName AS DecidedByName, s.ReopenCount, s.ReopenedAt, r.FullName AS ReopenedByName, s.ReopenReason,
               {RowVersionB64("s.RowVersion")} AS RowVersion
        FROM prj.Timesheet s {hint}
        JOIN core.AppUser u ON u.Id = s.UserId
        LEFT JOIN core.AppUser d ON d.Id = s.DecidedBy
        LEFT JOIN core.AppUser r ON r.Id = s.ReopenedBy
        """;

    public Task<TimesheetHeader?> SheetAsync(long tenantId, long companyId, long userId, DateOnly weekStart) => FirstAsync<TimesheetHeader>($"""
        {Header("")}
        WHERE s.TenantId = @tenantId AND s.CompanyId = @companyId AND s.UserId = @userId AND s.WeekStart = @weekStart
        """, new { tenantId, companyId, userId, weekStart });

    public Task<TimesheetHeader?> SheetByIdAsync(long tenantId, long id) => FirstAsync<TimesheetHeader>($"""
        {Header("")}
        WHERE s.Id = @id AND s.TenantId = @tenantId
        """, new { tenantId, id });

    public Task<TimesheetHeader?> LockSheetAsync(long tenantId, long id) => FirstAsync<TimesheetHeader>($"""
        {Header("WITH (UPDLOCK, ROWLOCK)")}
        WHERE s.Id = @id AND s.TenantId = @tenantId
        """, new { tenantId, id });

    public Task<long> EnsureSheetAsync(long tenantId, long companyId, long userId, DateOnly weekStart, long by) => ScalarAsync<long>("""
        DECLARE @id bigint = (SELECT Id FROM prj.Timesheet WITH (UPDLOCK, HOLDLOCK)
                              WHERE TenantId = @tenantId AND CompanyId = @companyId AND UserId = @userId AND WeekStart = @weekStart);
        IF @id IS NULL
        BEGIN
            INSERT prj.Timesheet (TenantId, CompanyId, UserId, WeekStart, Status, CreatedBy) VALUES (@tenantId, @companyId, @userId, @weekStart, N'DRAFT', @by);
            SET @id = SCOPE_IDENTITY();
        END
        SELECT @id;
        """, new { tenantId, companyId, userId, weekStart, by });

    private sealed record EntryFlat(long TaskId, string? TaskNo, string Title, long ProjectId, string ProjectCode, string Category, bool TaskDeleted, long Id,
        DateOnly WorkDate, decimal Hours, string? Note, string RowVersion);

    public async Task<IReadOnlyList<(TimesheetRow Row, TimeEntryDto Entry)>> EntriesAsync(long sheetId)
    {
        var rows = await Q<EntryFlat>($"""
            SELECT t.Id AS TaskId, t.TaskNo, t.Title, t.ProjectId, p.ProjectCode, t.Status AS Category, t.IsDeleted AS TaskDeleted,
                   e.Id, e.WorkDate, e.Hours, e.Note, {RowVersionB64("e.RowVersion")} AS RowVersion
            FROM prj.TimeEntry e
            JOIN prj.ProjectTask t ON t.Id = e.TaskId
            JOIN prj.Project p ON p.Id = e.ProjectId
            WHERE e.TimesheetId = @sheetId
            ORDER BY p.ProjectCode, t.TaskNo, e.WorkDate
            """, new { sheetId });
        return rows.Select(r => (new TimesheetRow(r.TaskId, r.TaskNo, r.Title, r.ProjectId, r.ProjectCode, r.Category, r.TaskDeleted, []),
            new TimeEntryDto(r.Id, r.TaskId, r.WorkDate, r.Hours, r.Note, r.RowVersion))).ToList();
    }

    public Task<string?> UserNameAsync(long tenantId, long userId) =>
        ScalarAsync<string?>("SELECT FullName FROM core.AppUser WHERE Id = @userId AND TenantId = @tenantId", new { tenantId, userId });

    // ---- entries -----------------------------------------------------------------------------------------------------------------

    public Task<TimeEntryHead?> EntryAsync(long tenantId, long id) => FirstAsync<TimeEntryHead>($"""
        SELECT Id, TimesheetId, UserId, TaskId, ProjectId, WorkDate, Hours, Note, {RowVersionB64("RowVersion")} AS RowVersion
        FROM prj.TimeEntry WHERE Id = @id AND TenantId = @tenantId
        """, new { tenantId, id });

    public async Task<bool> EntryExistsAsync(long sheetId, long taskId, DateOnly workDate) => await ScalarAsync<int>(
        "SELECT COUNT(*) FROM prj.TimeEntry WHERE TimesheetId = @sheetId AND TaskId = @taskId AND WorkDate = @workDate", new { sheetId, taskId, workDate }) > 0;

    public Task<long> InsertEntryAsync(long tenantId, long sheetId, long userId, long taskId, long projectId, DateOnly workDate, decimal hours, string? note) =>
        ScalarAsync<long>("""
        INSERT prj.TimeEntry (TenantId, TimesheetId, UserId, TaskId, ProjectId, WorkDate, Hours, Note, CreatedBy) OUTPUT INSERTED.Id
        VALUES (@tenantId, @sheetId, @userId, @taskId, @projectId, @workDate, @hours, @note, @userId)
        """, new { tenantId, sheetId, userId, taskId, projectId, workDate, hours, note });

    public async Task<bool> UpdateEntryAsync(long id, decimal hours, string? note, byte[] rowVersion, long userId) => await ExecAsync("""
        UPDATE prj.TimeEntry SET Hours = @hours, Note = @note, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id AND RowVersion = @rowVersion
        """, new { id, hours, note, rowVersion, userId }) == 1;

    public async Task<bool> DeleteEntryAsync(long id, byte[] rowVersion) =>
        await ExecAsync("DELETE prj.TimeEntry WHERE Id = @id AND RowVersion = @rowVersion", new { id, rowVersion }) == 1;

    public Task<decimal> DayTotalAsync(long tenantId, long userId, DateOnly workDate, long? exceptEntryId) => ScalarAsync<decimal>("""
        SELECT ISNULL(SUM(Hours), 0) FROM prj.TimeEntry
        WHERE TenantId = @tenantId AND UserId = @userId AND WorkDate = @workDate AND (@except IS NULL OR Id <> @except)
        """, new { tenantId, userId, workDate, except = exceptEntryId });

    public Task RecalcAsync(long sheetId, long userId) => ExecAsync("""
        UPDATE prj.Timesheet SET TotalHours = ISNULL((SELECT SUM(e.Hours) FROM prj.TimeEntry e WHERE e.TimesheetId = @sheetId), 0),
               UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @sheetId
        """, new { sheetId, userId });

    public Task<int> EntryCountAsync(long sheetId) => ScalarAsync<int>("SELECT COUNT(*) FROM prj.TimeEntry WHERE TimesheetId = @sheetId", new { sheetId });

    public Task<IReadOnlyList<long>> ProjectIdsAsync(long sheetId) =>
        Q<long>("SELECT DISTINCT ProjectId FROM prj.TimeEntry WHERE TimesheetId = @sheetId", new { sheetId });

    // ---- state -------------------------------------------------------------------------------------------------------------------

    public async Task<bool> SubmitAsync(long id, long instanceId, string? note, byte[] rowVersion, DateTime at, long userId) => await ExecAsync("""
        UPDATE prj.Timesheet SET Status = N'SUBMITTED', WorkflowInstanceId = @instanceId, SubmittedAt = @at, SubmitNote = @note, DecidedAt = NULL,
               DecidedBy = NULL, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND RowVersion = @rowVersion AND Status IN (N'DRAFT', N'REJECTED')
        """, new { id, instanceId, note, rowVersion, at, userId }) == 1;

    public async Task<bool> DecideAsync(long id, long instanceId, string status, DateTime at, long userId) => await ExecAsync("""
        UPDATE prj.Timesheet SET Status = @status, DecidedAt = @at, DecidedBy = @userId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND Status = N'SUBMITTED' AND WorkflowInstanceId = @instanceId
        """, new { id, instanceId, status, at, userId }) == 1;

    public async Task<bool> BackToDraftAsync(long id, long instanceId, long userId) => await ExecAsync("""
        UPDATE prj.Timesheet SET Status = N'DRAFT', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND Status = N'SUBMITTED' AND WorkflowInstanceId = @instanceId
        """, new { id, instanceId, userId }) == 1;

    public async Task<bool> ReopenAsync(long id, string reason, byte[] rowVersion, DateTime at, long userId) => await ExecAsync("""
        UPDATE prj.Timesheet SET Status = N'DRAFT', ReopenCount = ReopenCount + 1, ReopenedAt = @at, ReopenedBy = @userId, ReopenReason = @reason,
               UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND RowVersion = @rowVersion AND Status = N'APPROVED'
        """, new { id, reason, rowVersion, at, userId }) == 1;

    // ---- tasks and access --------------------------------------------------------------------------------------------------------

    private const string InvolvedNotWatcher = """
        (t.AssigneeUserId = @userId OR EXISTS (SELECT 1 FROM prj.TaskMember m WHERE m.TaskId = t.Id AND m.UserId = @userId AND m.MemberRole <> N'WATCHER'))
        """;

    public Task<TaskForLog?> TaskForLogAsync(long tenantId, long companyId, long taskId, long userId) => FirstAsync<TaskForLog>($"""
        SELECT t.Id, t.ProjectId, t.TaskNo, t.Status AS Category, CAST(CASE WHEN {InvolvedNotWatcher} THEN 1 ELSE 0 END AS bit) AS Involved
        FROM prj.ProjectTask t JOIN prj.Project p ON p.Id = t.ProjectId
        WHERE t.Id = @taskId AND t.TenantId = @tenantId AND t.CompanyId = @companyId AND t.IsDeleted = 0 AND p.IsDeleted = 0
        """, new { tenantId, companyId, taskId, userId });

    public Task<IReadOnlyList<LoggableTask>> LoggableTasksAsync(long tenantId, long companyId, long userId, string? search, int max) => Q<LoggableTask>($"""
        SELECT TOP (@max) t.Id, t.TaskNo, t.Title, t.ProjectId, p.ProjectCode, t.Status AS Category, t.StartDate, t.DueDate
        FROM prj.ProjectTask t JOIN prj.Project p ON p.Id = t.ProjectId
        WHERE t.TenantId = @tenantId AND t.CompanyId = @companyId AND t.IsDeleted = 0 AND p.IsDeleted = 0 AND t.Status <> N'CANCELLED'
          AND (t.Status <> N'DONE' OR t.CompletedAt >= DATEADD(DAY, -60, SYSUTCDATETIME()))
          AND {InvolvedNotWatcher}
          AND (@search IS NULL OR t.TaskNo LIKE @search OR t.Title LIKE @search OR p.ProjectCode LIKE @search)
        ORDER BY CASE WHEN t.Status = N'DONE' THEN 1 ELSE 0 END, CASE WHEN t.DueDate IS NULL THEN 1 ELSE 0 END, t.DueDate, t.Id
        """, new { tenantId, companyId, userId, search = Like(search), max });

    public async Task<bool> ParticipatesAsync(long tenantId, long sheetId, long userId) => await ScalarAsync<int>("""
        SELECT CASE WHEN EXISTS (
            SELECT 1 FROM wf.WorkflowInstance i JOIN wf.WorkflowTask k ON k.InstanceId = i.Id
            WHERE i.TenantId = @tenantId AND i.DocumentType = N'TIMESHEET' AND i.DocumentId = @sheetId
              AND (k.AssigneeUserId = @userId OR k.DelegatedFromUserId = @userId)) THEN 1 ELSE 0 END
        """, new { tenantId, sheetId, userId }) == 1;

    // ---- lists -------------------------------------------------------------------------------------------------------------------

    public async Task<PagedResult<TimesheetListItem>> ListSheetsAsync(long tenantId, long companyId, long? userId, TimesheetQuery q)
    {
        const string where = """
            s.TenantId = @tenantId AND s.CompanyId = @companyId AND (@userId IS NULL OR s.UserId = @userId) AND (@status IS NULL OR s.Status = @status)
            AND (@weekFrom IS NULL OR s.WeekStart >= @weekFrom) AND (@weekTo IS NULL OR s.WeekStart <= @weekTo)
            AND (@search IS NULL OR u.FullName LIKE @search)
            """;
        var p = new { tenantId, companyId, userId, status = q.Status, weekFrom = q.WeekFrom, weekTo = q.WeekTo, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM prj.Timesheet s JOIN core.AppUser u ON u.Id = s.UserId WHERE {where}", p);
        var items = await Q<TimesheetListItem>($"""
            SELECT s.Id, s.UserId, u.FullName AS UserName, s.WeekStart, s.Status, s.TotalHours, s.SubmittedAt, s.DecidedAt, s.ReopenCount
            FROM prj.Timesheet s JOIN core.AppUser u ON u.Id = s.UserId
            WHERE {where}
            ORDER BY s.WeekStart DESC, u.FullName, s.Id OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<TimesheetListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public async Task<TimeEntryList> ListEntriesAsync(long tenantId, long companyId, TimeEntryQuery q, ProjectScope scope, long userId)
    {
        var where = $"""
            e.TenantId = @tenantId AND s.CompanyId = @companyId AND p.IsDeleted = 0
            AND (@projectId IS NULL OR e.ProjectId = @projectId) AND (@person IS NULL OR e.UserId = @person)
            AND (@from IS NULL OR e.WorkDate >= @from) AND (@to IS NULL OR e.WorkDate <= @to)
            AND (@search IS NULL OR t.TaskNo LIKE @search OR t.Title LIKE @search OR u.FullName LIKE @search OR p.ProjectCode LIKE @search)
            AND (e.UserId = @userId OR {ScopeSql.ProjectPredicate})
            """;
        const string from = """
            FROM prj.TimeEntry e JOIN prj.Timesheet s ON s.Id = e.TimesheetId JOIN prj.Project p ON p.Id = e.ProjectId
            JOIN prj.ProjectTask t ON t.Id = e.TaskId JOIN core.AppUser u ON u.Id = e.UserId
            """;
        var p = ScopeSql.Params(scope, userId, new
        {
            tenantId, companyId, projectId = q.ProjectId, person = q.UserId, from = q.From, to = q.To, search = Like(q.Search), userId, q.Offset, q.PageSize,
        });
        var (total, hours) = await FirstAsync<(long, decimal)>($"SELECT COUNT_BIG(*), ISNULL(SUM(e.Hours), 0) {from} WHERE {where}", p);
        var items = await Q<TimeEntryListItem>($"""
            SELECT e.Id, e.WorkDate, e.UserId, u.FullName AS PersonName, e.TaskId, t.TaskNo, t.Title AS TaskTitle, e.ProjectId, p.ProjectCode, e.Hours, e.Note,
                   s.Status AS SheetStatus
            {from}
            WHERE {where}
            ORDER BY e.WorkDate DESC, u.FullName, t.TaskNo, e.Id OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new TimeEntryList(new PagedResult<TimeEntryListItem>(items.ToList(), q.Page, q.PageSize, total), hours);
    }
}
