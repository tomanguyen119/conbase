using Conbase.Application.Abstractions;
using Conbase.Application.Work;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;
using Dapper;

namespace Conbase.Infrastructure.Repositories;

public sealed class WorkTaskRepository(IDbSession db) : RepositoryBase(db), IWorkTaskRepository
{
    private async Task<IReadOnlyList<T>> Q<T>(string sql, object? p = null) => (await QueryAsync<T>(sql, p)).AsList();

    private const string OpenCats = "(N'TODO', N'IN_PROGRESS')";

    // one SELECT list for every task row shown in lists, boards and "my work" (column order = TaskListItem)
    private static string ItemSelect(string myRole) => $"""
        SELECT t.Id, t.TaskNo, t.ProjectId, p.ProjectCode, p.ProjectName, t.ParentTaskId, t.Title, t.Priority, t.StatusCode,
               ISNULL(s.StatusName, t.StatusCode) AS StatusName, t.Status AS Category, t.AssigneeUserId, a.FullName AS AssigneeName,
               t.StartDate, t.DueDate, t.ProgressPercent, t.EstimatedHours,
               (SELECT COUNT(*) FROM prj.ProjectTask c WHERE c.ParentTaskId = t.Id AND c.IsDeleted = 0) AS SubtaskCount,
               (SELECT COUNT(*) FROM prj.ProjectTask c WHERE c.ParentTaskId = t.Id AND c.IsDeleted = 0 AND c.Status = N'DONE') AS SubtaskDone,
               (SELECT COUNT(*) FROM prj.TaskChecklistItem k WHERE k.TaskId = t.Id) AS ChecklistTotal,
               (SELECT COUNT(*) FROM prj.TaskChecklistItem k WHERE k.TaskId = t.Id AND k.IsDone = 1) AS ChecklistDone,
               (SELECT COUNT(*) FROM prj.TaskComment m WHERE m.TaskId = t.Id AND m.IsDeleted = 0) AS CommentCount,
               CAST(CASE WHEN t.Status IN {OpenCats} AND t.DueDate < @today THEN 1 ELSE 0 END AS bit) AS Overdue,
               t.SortOrder, t.RequiresApproval, {myRole} AS MyRole, {RowVersionB64("t.RowVersion")} AS RowVersion
        FROM prj.ProjectTask t
        JOIN prj.Project p ON p.Id = t.ProjectId
        LEFT JOIN prj.TaskStatus s ON s.TenantId = t.TenantId AND s.StatusCode = t.StatusCode
        LEFT JOIN core.AppUser a ON a.Id = t.AssigneeUserId
        """;

    // the caller's strongest role on the task: assignee, approver, collaborator, watcher
    private const string MyRoleSql = """
        CASE WHEN t.AssigneeUserId = @userId THEN N'ASSIGNEE'
             ELSE (SELECT TOP 1 mm.MemberRole FROM prj.TaskMember mm WHERE mm.TaskId = t.Id AND mm.UserId = @userId
                   ORDER BY CASE mm.MemberRole WHEN N'APPROVER' THEN 1 WHEN N'COLLABORATOR' THEN 2 ELSE 3 END) END
        """;

    private const string Involved = """
        (t.AssigneeUserId = @userId OR EXISTS (SELECT 1 FROM prj.TaskMember im WHERE im.TaskId = t.Id AND im.UserId = @userId))
        """;

    // ---- workflow ----------------------------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<TaskStatusDto>> StatusesAsync(long tenantId) => await Q<TaskStatusDto>("""
        SELECT Id, StatusCode, StatusName, Category, SortOrder, WipLimit, IsDefault, IsActive FROM prj.TaskStatus WHERE TenantId = @tenantId
        ORDER BY SortOrder, Id
        """, new { tenantId });

    public async Task<IReadOnlyList<TaskTransitionDto>> TransitionsAsync(long tenantId) => await Q<TaskTransitionDto>("""
        SELECT f.StatusCode AS FromStatusCode, x.StatusCode AS ToStatusCode
        FROM prj.TaskTransition tr JOIN prj.TaskStatus f ON f.Id = tr.FromStatusId JOIN prj.TaskStatus x ON x.Id = tr.ToStatusId
        WHERE tr.TenantId = @tenantId ORDER BY f.SortOrder, x.SortOrder
        """, new { tenantId });

    public async Task SeedDefaultStatusesAsync(long tenantId, long userId)
    {
        // seeds only a tenant that has no workflow yet; the range lock makes two concurrent first visits safe
        if (await ScalarAsync<int>("SELECT COUNT(*) FROM prj.TaskStatus WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @tenantId", new { tenantId }) > 0) return;
        foreach (var (code, name, category, sort, isDefault) in TaskValues.DefaultStatuses)
            await ExecAsync("""
                INSERT prj.TaskStatus (TenantId, StatusCode, StatusName, Category, SortOrder, IsDefault, CreatedBy)
                VALUES (@tenantId, @code, @name, @category, @sort, @isDefault, @userId)
                """, new { tenantId, code, name, category, sort, isDefault, userId });
    }

    public async Task UpsertStatusAsync(long tenantId, TaskStatusInput s, long userId)
    {
        if (s.IsDefault) await ExecAsync("UPDATE prj.TaskStatus SET IsDefault = 0 WHERE TenantId = @tenantId AND IsDefault = 1 AND StatusCode <> @code",
            new { tenantId, code = s.StatusCode });
        await ExecAsync("""
            MERGE prj.TaskStatus WITH (HOLDLOCK) AS t
            USING (SELECT @tenantId AS TenantId, @code AS StatusCode) AS x ON t.TenantId = x.TenantId AND t.StatusCode = x.StatusCode
            WHEN MATCHED THEN UPDATE SET StatusName = @name, Category = @category, SortOrder = @sort, WipLimit = @wip, IsDefault = @isDefault,
                 IsActive = @isActive, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHEN NOT MATCHED THEN INSERT (TenantId, StatusCode, StatusName, Category, SortOrder, WipLimit, IsDefault, IsActive, CreatedBy)
                 VALUES (@tenantId, @code, @name, @category, @sort, @wip, @isDefault, @isActive, @userId);
            """, new
        {
            tenantId, code = s.StatusCode, name = s.StatusName, category = s.Category, sort = s.SortOrder, wip = s.WipLimit, isDefault = s.IsDefault,
            isActive = s.IsActive, userId,
        });
    }

    public async Task ReplaceTransitionsAsync(long tenantId, IReadOnlyList<TaskTransitionDto> transitions)
    {
        await ExecAsync("DELETE prj.TaskTransition WHERE TenantId = @tenantId", new { tenantId });
        foreach (var t in transitions)
            await ExecAsync("""
                INSERT prj.TaskTransition (TenantId, FromStatusId, ToStatusId)
                SELECT @tenantId, f.Id, x.Id FROM prj.TaskStatus f JOIN prj.TaskStatus x ON x.TenantId = f.TenantId AND x.StatusCode = @to
                WHERE f.TenantId = @tenantId AND f.StatusCode = @from
                """, new { tenantId, from = t.FromStatusCode, to = t.ToStatusCode });
    }

    public async Task<int> OpenTasksInStatusAsync(long tenantId, string statusCode) => await ScalarAsync<int>(
        "SELECT COUNT(*) FROM prj.ProjectTask WHERE TenantId = @tenantId AND StatusCode = @statusCode AND IsDeleted = 0",
        new { tenantId, statusCode });

    // ---- reads -------------------------------------------------------------------------------------------------------------------------

    public async Task<TaskHead?> HeadAsync(long tenantId, long companyId, long id, long userId)
    {
        var h = await FirstAsync<TaskHead>($"""
            SELECT t.Id, t.TenantId, t.CompanyId, t.ProjectId, t.TaskNo, t.Title, t.ParentTaskId, t.StatusCode, t.Status AS Category, t.AssigneeUserId,
                   t.RequiresApproval, t.DueDate, t.ReminderAt, t.CreatedBy, {RowVersionB64("t.RowVersion")} AS RowVersion
            FROM prj.ProjectTask t JOIN prj.Project p ON p.Id = t.ProjectId
            WHERE t.Id = @id AND t.TenantId = @tenantId AND t.CompanyId = @companyId AND t.IsDeleted = 0 AND p.IsDeleted = 0
            """, new { id, tenantId, companyId });
        if (h is null) return null;
        var roles = await Q<string>("SELECT MemberRole FROM prj.TaskMember WHERE TaskId = @id AND UserId = @userId", new { id, userId });
        return h with { MyRoles = roles.ToList() };
    }

    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["dueDate"] = "CASE WHEN t.DueDate IS NULL THEN 1 ELSE 0 END, t.DueDate", ["taskNo"] = "t.TaskNo", ["title"] = "t.Title",
        ["priority"] = "CASE t.Priority WHEN N'URGENT' THEN 4 WHEN N'HIGH' THEN 3 WHEN N'MEDIUM' THEN 2 ELSE 1 END",
        ["status"] = "s.SortOrder", ["createdAt"] = "t.CreatedAt", ["progress"] = "t.ProgressPercent",
    };

    public async Task<PagedResult<TaskListItem>> ListAsync(long tenantId, long companyId, TaskQuery q, ProjectScope scope, long userId, DateOnly today)
    {
        // visible = project in the caller's scope OR the caller takes part in the task
        var where = $"""
            t.TenantId = @tenantId AND t.CompanyId = @companyId AND t.IsDeleted = 0 AND p.IsDeleted = 0
            AND (@projectId IS NULL OR t.ProjectId = @projectId) AND (@assignee IS NULL OR t.AssigneeUserId = @assignee)
            AND (@statusCode IS NULL OR t.StatusCode = @statusCode) AND (@category IS NULL OR t.Status = @category)
            AND (@priority IS NULL OR t.Priority = @priority) AND (@parentId IS NULL OR t.ParentTaskId = @parentId)
            AND (@topLevel = 0 OR t.ParentTaskId IS NULL) AND (@openOnly = 0 OR t.Status IN {OpenCats})
            AND (@overdue = 0 OR (t.Status IN {OpenCats} AND t.DueDate < @today))
            AND (@dueFrom IS NULL OR t.DueDate >= @dueFrom) AND (@dueTo IS NULL OR t.DueDate <= @dueTo)
            AND (@search IS NULL OR t.TaskNo LIKE @search OR t.Title LIKE @search OR p.ProjectCode LIKE @search)
            AND (@mine = 0 OR {Involved})
            AND ({Involved} OR {ScopeSql.ProjectPredicate})
            """;
        var p = ScopeSql.Params(scope, userId, new
        {
            tenantId, companyId, projectId = q.ProjectId, assignee = q.AssigneeUserId, statusCode = q.StatusCode, category = q.Category,
            priority = q.Priority, parentId = q.ParentTaskId, topLevel = q.TopLevelOnly, openOnly = q.OpenOnly, overdue = q.Overdue, today,
            dueFrom = q.DueFrom, dueTo = q.DueTo, search = Like(q.Search), mine = q.Mine, userId, q.Offset, q.PageSize,
        });
        const string from = """
            FROM prj.ProjectTask t JOIN prj.Project p ON p.Id = t.ProjectId LEFT JOIN prj.TaskStatus s ON s.TenantId = t.TenantId AND s.StatusCode = t.StatusCode
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort) ? "t.SortOrder" : q.ResolveSort(Sorts, "t.SortOrder");
        var items = await Q<TaskListItem>($"""
            {ItemSelect(MyRoleSql)}
            WHERE {where}
            ORDER BY {order}, t.Id OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<TaskListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public async Task<IReadOnlyList<TaskListItem>> MyOpenAsync(long tenantId, long companyId, long userId, DateOnly today, int max) =>
        await Q<TaskListItem>($"""
            {ItemSelect(MyRoleSql)}
            WHERE t.TenantId = @tenantId AND t.CompanyId = @companyId AND t.IsDeleted = 0 AND p.IsDeleted = 0 AND t.Status IN {OpenCats}
              AND {Involved}
            ORDER BY CASE WHEN t.DueDate IS NULL THEN 1 ELSE 0 END, t.DueDate,
                     CASE t.Priority WHEN N'URGENT' THEN 1 WHEN N'HIGH' THEN 2 WHEN N'MEDIUM' THEN 3 ELSE 4 END, t.Id
            OFFSET 0 ROWS FETCH NEXT @max ROWS ONLY
            """, new { tenantId, companyId, userId, today, max });

    public async Task<int> WatchingCountAsync(long tenantId, long companyId, long userId) => await ScalarAsync<int>($"""
        SELECT COUNT(DISTINCT t.Id) FROM prj.ProjectTask t JOIN prj.TaskMember m ON m.TaskId = t.Id AND m.UserId = @userId AND m.MemberRole = N'WATCHER'
        WHERE t.TenantId = @tenantId AND t.CompanyId = @companyId AND t.IsDeleted = 0 AND t.Status IN {OpenCats}
        """, new { tenantId, companyId, userId });

    public async Task<IReadOnlyList<TaskListItem>> BoardAsync(long tenantId, long projectId, long userId, DateOnly today, int max) =>
        await Q<TaskListItem>($"""
            {ItemSelect(MyRoleSql)}
            WHERE t.TenantId = @tenantId AND t.ProjectId = @projectId AND t.IsDeleted = 0
              AND (t.Status IN {OpenCats} OR t.CompletedAt >= DATEADD(DAY, -30, SYSUTCDATETIME()) OR t.UpdatedAt >= DATEADD(DAY, -30, SYSUTCDATETIME()))
            ORDER BY t.SortOrder, t.Id
            OFFSET 0 ROWS FETCH NEXT @max ROWS ONLY
            """, new { tenantId, projectId, userId, today, max });

    public async Task<TaskCore?> CoreAsync(long tenantId, long id, DateOnly today) => await FirstAsync<TaskCore>($"""
        SELECT t.Id, t.TaskNo, t.ProjectId, p.ProjectCode, p.ProjectName, t.ParentTaskId, par.Title AS ParentTitle, t.Title, t.Description, t.Priority,
               t.StatusCode, ISNULL(s.StatusName, t.StatusCode) AS StatusName, t.Status AS Category, t.AssigneeUserId, a.FullName AS AssigneeName,
               t.WbsItemId, w.WbsCode, w.WbsName, t.StartDate, t.DueDate, t.ActualStart, t.CompletedAt, t.ProgressPercent, t.EstimatedHours, t.ReminderAt,
               t.RequiresApproval, t.IsMilestone, t.CreatedBy, c.FullName AS CreatedByName, t.CreatedAt,
               CAST(CASE WHEN t.Status IN {OpenCats} AND t.DueDate < @today THEN 1 ELSE 0 END AS bit) AS Overdue, {RowVersionB64("t.RowVersion")} AS RowVersion
        FROM prj.ProjectTask t
        JOIN prj.Project p ON p.Id = t.ProjectId
        LEFT JOIN prj.ProjectTask par ON par.Id = t.ParentTaskId
        LEFT JOIN prj.TaskStatus s ON s.TenantId = t.TenantId AND s.StatusCode = t.StatusCode
        LEFT JOIN core.AppUser a ON a.Id = t.AssigneeUserId
        LEFT JOIN core.AppUser c ON c.Id = t.CreatedBy
        LEFT JOIN prj.WbsItem w ON w.Id = t.WbsItemId
        WHERE t.Id = @id AND t.TenantId = @tenantId AND t.IsDeleted = 0
        """, new { id, tenantId, today });

    public async Task<IReadOnlyList<TaskMemberDto>> MembersAsync(long taskId) => await Q<TaskMemberDto>("""
        SELECT m.Id, m.UserId, u.FullName, m.MemberRole FROM prj.TaskMember m JOIN core.AppUser u ON u.Id = m.UserId
        WHERE m.TaskId = @taskId ORDER BY CASE m.MemberRole WHEN N'APPROVER' THEN 1 WHEN N'COLLABORATOR' THEN 2 ELSE 3 END, u.FullName
        """, new { taskId });

    public async Task<IReadOnlyList<TaskChecklistItemDto>> ChecklistAsync(long taskId) => await Q<TaskChecklistItemDto>($"""
        SELECT k.Id, k.Title, k.IsDone, u.FullName AS DoneByName, k.DoneAt, k.SortOrder, {RowVersionB64("k.RowVersion")} AS RowVersion
        FROM prj.TaskChecklistItem k LEFT JOIN core.AppUser u ON u.Id = k.DoneBy WHERE k.TaskId = @taskId ORDER BY k.SortOrder, k.Id
        """, new { taskId });

    public async Task<IReadOnlyList<TaskHistoryDto>> HistoryAsync(long taskId) => await Q<TaskHistoryDto>("""
        SELECT h.Id, h.FromStatusCode, h.ToStatusCode, h.Note, u.FullName AS ChangedByName, h.ChangedAt
        FROM prj.TaskStatusHistory h JOIN core.AppUser u ON u.Id = h.ChangedBy WHERE h.TaskId = @taskId ORDER BY h.ChangedAt DESC, h.Id DESC
        """, new { taskId });

    public async Task<IReadOnlyList<TaskCommentDto>> CommentsAsync(long taskId) => await Q<TaskCommentDto>("""
        SELECT c.Id, c.Body, c.CreatedBy, u.FullName AS CreatedByName, c.CreatedAt, c.EditedAt
        FROM prj.TaskComment c JOIN core.AppUser u ON u.Id = c.CreatedBy WHERE c.TaskId = @taskId AND c.IsDeleted = 0 ORDER BY c.CreatedAt, c.Id
        """, new { taskId });

    public async Task<IReadOnlyList<TaskAttachmentDto>> AttachmentsAsync(long tenantId, long taskId) => await Q<TaskAttachmentDto>("""
        SELECT d.Id AS DocumentId, d.DocumentNo, d.Title, v.FileName, v.FileSize, u.FullName AS CreatedByName, d.CreatedAt
        FROM doc.DocumentLink l
        JOIN doc.Document d ON d.Id = l.DocumentId AND d.IsDeleted = 0
        JOIN doc.DocumentVersion v ON v.DocumentId = d.Id AND v.VersionNo = d.CurrentVersionNo
        LEFT JOIN core.AppUser u ON u.Id = d.CreatedBy
        WHERE l.TenantId = @tenantId AND l.EntityName = N'prj.ProjectTask' AND l.EntityId = @taskId
        ORDER BY d.CreatedAt DESC
        """, new { tenantId, taskId });

    public async Task<bool> AttachmentOfTaskAsync(long tenantId, long taskId, long documentId) => await ScalarAsync<int>("""
        SELECT COUNT(*) FROM doc.DocumentLink l JOIN doc.Document d ON d.Id = l.DocumentId AND d.IsDeleted = 0
        WHERE l.TenantId = @tenantId AND l.EntityName = N'prj.ProjectTask' AND l.EntityId = @taskId AND l.DocumentId = @documentId
        """, new { tenantId, taskId, documentId }) > 0;

    // ---- structure ---------------------------------------------------------------------------------------------------------------------

    public async Task<bool> WbsInProjectAsync(long projectId, long wbsItemId) => await ScalarAsync<int>(
        "SELECT COUNT(*) FROM prj.WbsItem WHERE Id = @wbsItemId AND ProjectId = @projectId AND Status = N'ACTIVE'", new { projectId, wbsItemId }) > 0;

    public async Task<int> DepthAsync(long taskId) => await ScalarAsync<int>("""
        WITH up AS (SELECT Id, ParentTaskId, 1 AS Lvl FROM prj.ProjectTask WHERE Id = @taskId
                    UNION ALL SELECT t.Id, t.ParentTaskId, up.Lvl + 1 FROM prj.ProjectTask t JOIN up ON t.Id = up.ParentTaskId WHERE up.Lvl < 50)
        SELECT MAX(Lvl) FROM up
        """, new { taskId });

    public async Task<bool> IsDescendantAsync(long ancestorId, long candidateId) => await ScalarAsync<int>("""
        WITH down AS (SELECT Id, 1 AS Lvl FROM prj.ProjectTask WHERE ParentTaskId = @ancestorId
                      UNION ALL SELECT t.Id, down.Lvl + 1 FROM prj.ProjectTask t JOIN down ON t.ParentTaskId = down.Id WHERE down.Lvl < 50)
        SELECT COUNT(*) FROM down WHERE Id = @candidateId
        """, new { ancestorId, candidateId }) > 0;

    public async Task<int> OpenSubtasksAsync(long taskId) => await ScalarAsync<int>(
        $"SELECT COUNT(*) FROM prj.ProjectTask WHERE ParentTaskId = @taskId AND IsDeleted = 0 AND Status IN {OpenCats}", new { taskId });

    public async Task<int> SubtaskCountAsync(long taskId) => await ScalarAsync<int>(
        "SELECT COUNT(*) FROM prj.ProjectTask WHERE ParentTaskId = @taskId AND IsDeleted = 0", new { taskId });

    public async Task<bool> HasApproverAsync(long taskId) => await ScalarAsync<int>(
        "SELECT COUNT(*) FROM prj.TaskMember WHERE TaskId = @taskId AND MemberRole = N'APPROVER'", new { taskId }) > 0;

    public Task<string?> ProjectLabelAsync(long tenantId, long projectId) => ScalarAsync<string?>(
        "SELECT ProjectCode + N' – ' + ProjectName FROM prj.Project WHERE Id = @projectId AND TenantId = @tenantId", new { tenantId, projectId });

    public async Task<int> CountInStatusAsync(long projectId, string statusCode, long exceptTaskId) => await ScalarAsync<int>("""
        SELECT COUNT(*) FROM prj.ProjectTask WITH (UPDLOCK, HOLDLOCK)
        WHERE ProjectId = @projectId AND StatusCode = @statusCode AND IsDeleted = 0 AND Id <> @exceptTaskId
        """, new { projectId, statusCode, exceptTaskId });

    // ---- writes ------------------------------------------------------------------------------------------------------------------------

    public async Task<long> InsertAsync(long tenantId, long companyId, string taskNo, TaskInput i, string statusCode, string category, long userId) =>
        await ScalarAsync<long>("""
            INSERT prj.ProjectTask (TenantId, CompanyId, ProjectId, WbsItemId, Title, Description, AssigneeUserId, DueDate, Priority, Status, StatusCode,
                                    TaskNo, ParentTaskId, StartDate, EstimatedHours, ReminderAt, RequiresApproval, SortOrder, CreatedBy,
                                    ActualStart, IsMilestone)
            OUTPUT INSERTED.Id
            VALUES (@tenantId, @companyId, @ProjectId, @WbsItemId, @Title, @Description, @AssigneeUserId, @DueDate, @Priority, @category, @statusCode,
                    @taskNo, @ParentTaskId, @StartDate, @EstimatedHours, @ReminderAt, @RequiresApproval,
                    ISNULL((SELECT MAX(SortOrder) FROM prj.ProjectTask WHERE ProjectId = @ProjectId), 0) + 10, @userId,
                    CASE WHEN @category = N'IN_PROGRESS' THEN CAST(SYSUTCDATETIME() AS date) END, @IsMilestone)
            """, new
        {
            tenantId, companyId, taskNo, statusCode, category, userId, i.ProjectId, i.WbsItemId, i.Title, i.Description, i.AssigneeUserId, i.DueDate,
            i.Priority, i.ParentTaskId, i.StartDate, i.EstimatedHours, i.ReminderAt, i.RequiresApproval, i.IsMilestone,
        });

    public async Task<bool> UpdateAsync(long id, TaskInput i, bool reminderChanged, byte[]? rowVersion, long userId) => await ExecAsync("""
        UPDATE prj.ProjectTask SET Title = @Title, Description = @Description, Priority = @Priority, AssigneeUserId = @AssigneeUserId, WbsItemId = @WbsItemId,
               ParentTaskId = @ParentTaskId, StartDate = @StartDate, DueDate = @DueDate, EstimatedHours = @EstimatedHours, ReminderAt = @ReminderAt,
               ReminderSentAt = CASE WHEN @reminderChanged = 1 THEN NULL ELSE ReminderSentAt END,
               OverdueNotifiedOn = CASE WHEN DueDate IS NULL OR @DueDate IS NULL OR DueDate <> @DueDate THEN NULL ELSE OverdueNotifiedOn END,
               RequiresApproval = @RequiresApproval, IsMilestone = @IsMilestone, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND IsDeleted = 0 AND (@rowVersion IS NULL OR RowVersion = @rowVersion)
        """, new
    {
        id, rowVersion, userId, reminderChanged, i.Title, i.Description, i.Priority, i.AssigneeUserId, i.WbsItemId, i.ParentTaskId, i.StartDate, i.DueDate,
        i.EstimatedHours, i.ReminderAt, i.RequiresApproval, i.IsMilestone,
    }) == 1;

    public async Task<bool> SetStatusAsync(long id, string statusCode, string category, int? sortOrder, byte[]? rowVersion, long userId) => await ExecAsync("""
        UPDATE prj.ProjectTask SET StatusCode = @statusCode, Status = @category, SortOrder = ISNULL(@sortOrder, SortOrder),
               ActualStart = CASE WHEN ActualStart IS NULL AND @category IN (N'IN_PROGRESS', N'DONE') THEN CAST(SYSUTCDATETIME() AS date) ELSE ActualStart END,
               CompletedAt = CASE WHEN @category = N'DONE' THEN ISNULL(CompletedAt, SYSUTCDATETIME()) ELSE NULL END,
               ProgressPercent = CASE WHEN @category = N'DONE' THEN 100 ELSE ProgressPercent END,
               UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND IsDeleted = 0 AND (@rowVersion IS NULL OR RowVersion = @rowVersion)
        """, new { id, statusCode, category, sortOrder, rowVersion, userId }) == 1;

    public async Task<bool> SetProgressAsync(long id, decimal progress, byte[]? rowVersion, long userId) => await ExecAsync("""
        UPDATE prj.ProjectTask SET ProgressPercent = @progress, ProgressManualAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND IsDeleted = 0 AND (@rowVersion IS NULL OR RowVersion = @rowVersion)
        """, new { id, progress, rowVersion, userId }) == 1;

    // W2-08 (D5): "Đồng bộ lại từ WBS" – the hand figure is dropped and the task follows its WBS item again (open leaf task only)
    public async Task<bool> ResyncWbsAsync(long id, long userId) => await ExecAsync("""
        UPDATE t SET ProgressPercent = w.ProgressPercent, ActualStart = ISNULL(w.ActualStart, t.ActualStart), ActualEnd = w.ActualEnd,
               ProgressManualAt = NULL, WbsSyncedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        FROM prj.ProjectTask t JOIN prj.WbsItem w ON w.Id = t.WbsItemId
        WHERE t.Id = @id AND t.IsDeleted = 0 AND t.Status IN (N'TODO', N'IN_PROGRESS')
          AND NOT EXISTS (SELECT 1 FROM prj.ProjectTask c WHERE c.ParentTaskId = t.Id AND c.IsDeleted = 0)
        """, new { id, userId }) == 1;

    public async Task<bool> SoftDeleteAsync(long id, byte[]? rowVersion, long userId) => await ExecAsync("""
        UPDATE prj.ProjectTask SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND IsDeleted = 0 AND (@rowVersion IS NULL OR RowVersion = @rowVersion);
        -- a deleted task no longer constrains the schedule (V085)
        IF @@ROWCOUNT = 1 DELETE prj.TaskDependency WHERE PredecessorTaskId = @id OR SuccessorTaskId = @id;
        """, new { id, rowVersion, userId }) >= 1;

    public async Task<long> InsertHistoryAsync(long tenantId, long taskId, string? from, string to, string? note, long userId) => await ScalarAsync<long>("""
        INSERT prj.TaskStatusHistory (TenantId, TaskId, FromStatusCode, ToStatusCode, Note, ChangedBy) OUTPUT INSERTED.Id
        VALUES (@tenantId, @taskId, @from, @to, @note, @userId)
        """, new { tenantId, taskId, from, to, note, userId });

    // ---- members -----------------------------------------------------------------------------------------------------------------------

    public async Task<long?> MemberIdAsync(long taskId, long userId, string role) => await ScalarAsync<long?>(
        "SELECT Id FROM prj.TaskMember WHERE TaskId = @taskId AND UserId = @userId AND MemberRole = @role", new { taskId, userId, role });

    public async Task<long> InsertMemberAsync(long tenantId, long taskId, long userId, string role, long by) => await ScalarAsync<long>("""
        IF NOT EXISTS (SELECT 1 FROM prj.TaskMember WITH (UPDLOCK, HOLDLOCK) WHERE TaskId = @taskId AND UserId = @userId AND MemberRole = @role)
            INSERT prj.TaskMember (TenantId, TaskId, UserId, MemberRole, CreatedBy) VALUES (@tenantId, @taskId, @userId, @role, @by);
        SELECT Id FROM prj.TaskMember WHERE TaskId = @taskId AND UserId = @userId AND MemberRole = @role;
        """, new { tenantId, taskId, userId, role, by });

    public async Task<TaskMemberDto?> MemberAsync(long taskId, long memberId) => await FirstAsync<TaskMemberDto>("""
        SELECT m.Id, m.UserId, u.FullName, m.MemberRole FROM prj.TaskMember m JOIN core.AppUser u ON u.Id = m.UserId WHERE m.Id = @memberId AND m.TaskId = @taskId
        """, new { taskId, memberId });

    public Task DeleteMemberAsync(long memberId) => ExecAsync("DELETE prj.TaskMember WHERE Id = @memberId", new { memberId });

    public async Task<IReadOnlyList<(long UserId, string Role)>> MemberRolesAsync(long taskId) =>
        (await Q<(long, string)>("SELECT UserId, MemberRole FROM prj.TaskMember WHERE TaskId = @taskId", new { taskId })).ToList();

    // ---- checklist ---------------------------------------------------------------------------------------------------------------------

    public async Task<int> ChecklistCountAsync(long taskId) => await ScalarAsync<int>("SELECT COUNT(*) FROM prj.TaskChecklistItem WHERE TaskId = @taskId", new { taskId });

    public async Task<long> InsertChecklistAsync(long tenantId, long taskId, string title, int sortOrder, long userId) => await ScalarAsync<long>("""
        INSERT prj.TaskChecklistItem (TenantId, TaskId, Title, SortOrder, CreatedBy) OUTPUT INSERTED.Id VALUES (@tenantId, @taskId, @title, @sortOrder, @userId)
        """, new { tenantId, taskId, title, sortOrder, userId });

    public async Task<bool> ChecklistInTaskAsync(long taskId, long itemId) => await ScalarAsync<int>(
        "SELECT COUNT(*) FROM prj.TaskChecklistItem WHERE Id = @itemId AND TaskId = @taskId", new { taskId, itemId }) > 0;

    public async Task<bool> UpdateChecklistAsync(long itemId, string title, bool isDone, byte[]? rowVersion, long userId) => await ExecAsync("""
        UPDATE prj.TaskChecklistItem SET Title = @title, IsDone = @isDone,
               DoneBy = CASE WHEN @isDone = 1 THEN ISNULL(DoneBy, @userId) END, DoneAt = CASE WHEN @isDone = 1 THEN ISNULL(DoneAt, SYSUTCDATETIME()) END
        WHERE Id = @itemId AND (@rowVersion IS NULL OR RowVersion = @rowVersion)
        """, new { itemId, title, isDone, rowVersion, userId }) == 1;

    public Task DeleteChecklistAsync(long itemId) => ExecAsync("DELETE prj.TaskChecklistItem WHERE Id = @itemId", new { itemId });

    // ---- comments ----------------------------------------------------------------------------------------------------------------------

    public async Task<long?> CommentByClientRequestAsync(long tenantId, string clientRequestId) => await ScalarAsync<long?>(
        "SELECT Id FROM prj.TaskComment WHERE TenantId = @tenantId AND ClientRequestId = @clientRequestId", new { tenantId, clientRequestId });

    public async Task<(long TaskId, long CreatedBy)?> CommentOwnerAsync(long commentId)
    {
        var rows = await Q<(long, long)>("SELECT TaskId, CreatedBy FROM prj.TaskComment WHERE Id = @commentId", new { commentId });
        return rows.Count == 0 ? null : rows[0];
    }

    public async Task<long> InsertCommentAsync(long tenantId, long taskId, string body, string? clientRequestId, long userId)
    {
        try
        {
            return await ScalarAsync<long>("""
                INSERT prj.TaskComment (TenantId, TaskId, Body, ClientRequestId, CreatedBy) OUTPUT INSERTED.Id VALUES (@tenantId, @taskId, @body, @clientRequestId, @userId)
                """, new { tenantId, taskId, body, clientRequestId, userId });
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new ConflictException("Bình luận này đã được gửi.", "CLIENT_REQUEST_REUSED");
        }
    }

    public async Task<bool> InternalUsersAsync(long tenantId, IReadOnlyCollection<long> userIds) => await ScalarAsync<int>("""
        SELECT COUNT(*) FROM core.AppUser WHERE TenantId = @tenantId AND Id IN @userIds AND IsDeleted = 0 AND UserType = N'INTERNAL' AND Status = N'ACTIVE'
        """, new { tenantId, userIds }) == userIds.Distinct().Count();

    // ---- reminders ---------------------------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<TaskReminderRow>> DueRemindersAsync(long tenantId, long companyId, DateTime now, int max) =>
        await Q<TaskReminderRow>($"""
            SELECT TOP (@max) t.Id AS TaskId, t.TenantId, t.CompanyId, t.TaskNo, t.Title, t.AssigneeUserId, t.DueDate, t.ReminderAt
            FROM prj.ProjectTask t
            WHERE t.TenantId = @tenantId AND t.CompanyId = @companyId AND t.IsDeleted = 0 AND t.Status IN {OpenCats}
              AND t.ReminderAt <= @now AND t.ReminderSentAt IS NULL
            ORDER BY t.ReminderAt
            """, new { tenantId, companyId, now, max });

    public Task MarkReminderSentAsync(long taskId, DateTime sentAt) =>
        ExecAsync("UPDATE prj.ProjectTask SET ReminderSentAt = @sentAt WHERE Id = @taskId", new { taskId, sentAt });

    public async Task<IReadOnlyList<TaskReminderRow>> NewlyOverdueAsync(long tenantId, long companyId, DateOnly today, int max) =>
        await Q<TaskReminderRow>($"""
            SELECT TOP (@max) t.Id AS TaskId, t.TenantId, t.CompanyId, t.TaskNo, t.Title, t.AssigneeUserId, t.DueDate, t.ReminderAt
            FROM prj.ProjectTask t
            WHERE t.TenantId = @tenantId AND t.CompanyId = @companyId AND t.IsDeleted = 0 AND t.Status IN {OpenCats}
              AND t.DueDate < @today AND t.OverdueNotifiedOn IS NULL
            ORDER BY t.DueDate
            """, new { tenantId, companyId, today, max });

    public Task MarkOverdueNotifiedAsync(long taskId, DateOnly today) =>
        ExecAsync("UPDATE prj.ProjectTask SET OverdueNotifiedOn = @today WHERE Id = @taskId", new { taskId, today });

    public async Task<IReadOnlyList<(long TenantId, long CompanyId)>> CompaniesWithOpenTasksAsync() =>
        (await Q<(long, long)>($"""
            SELECT DISTINCT TenantId, CompanyId FROM prj.ProjectTask
            WHERE IsDeleted = 0 AND Status IN {OpenCats} AND ((ReminderAt IS NOT NULL AND ReminderSentAt IS NULL) OR (DueDate IS NOT NULL AND OverdueNotifiedOn IS NULL))
            """)).ToList();
}
