using Conbase.Application.Abstractions;
using Conbase.Application.Work;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;
using Dapper;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Task templates and recurring task rules (V087).</summary>
public sealed class TaskTemplateRepository(IDbSession db) : RepositoryBase(db), ITaskTemplateRepository
{
    private async Task<IReadOnlyList<T>> Q<T>(string sql, object? p = null) => (await QueryAsync<T>(sql, p)).AsList();

    // ---- templates -----------------------------------------------------------------------------------------------------------------------

    public Task<IReadOnlyList<TaskTemplateListItem>> ListAsync(long tenantId, bool includeInactive, string? search) => Q<TaskTemplateListItem>($"""
        SELECT t.Id, t.TemplateName, t.Description, t.IsActive,
               (SELECT COUNT(*) FROM prj.TaskTemplateItem i WHERE i.TemplateId = t.Id) AS ItemCount,
               (SELECT COUNT(*) FROM prj.TaskRecurrence r WHERE r.TemplateId = t.Id AND r.Status = N'ACTIVE') AS ActiveRuleCount,
               u.FullName AS CreatedByName, t.CreatedAt, {RowVersionB64("t.RowVersion")} AS RowVersion
        FROM prj.TaskTemplate t
        LEFT JOIN core.AppUser u ON u.Id = t.CreatedBy
        WHERE t.TenantId = @tenantId AND (@includeInactive = 1 OR t.IsActive = 1)
          AND (@search IS NULL OR t.TemplateName LIKE N'%' + @search + N'%' OR t.Description LIKE N'%' + @search + N'%')
        ORDER BY t.IsActive DESC, t.TemplateName
        """, new { tenantId, includeInactive, search });

    public async Task<TaskTemplateHead?> HeadAsync(long tenantId, long id) => (await Q<TaskTemplateHead>($"""
        SELECT t.Id, t.TenantId, t.TemplateName, t.Description, t.IsActive, t.SourceTaskId, u.FullName AS CreatedByName, t.CreatedAt,
               {RowVersionB64("t.RowVersion")} AS RowVersion
        FROM prj.TaskTemplate t
        LEFT JOIN core.AppUser u ON u.Id = t.CreatedBy
        WHERE t.Id = @id AND t.TenantId = @tenantId
        """, new { tenantId, id })).FirstOrDefault();

    public Task<IReadOnlyList<TaskTemplateItemRow>> ItemsAsync(long templateId) => Q<TaskTemplateItemRow>("""
        SELECT Id, ParentItemId, Title, Description, Priority, EstimatedHours, StartOffsetDays, DueOffsetDays, RequiresApproval, SortOrder
        FROM prj.TaskTemplateItem WHERE TemplateId = @templateId ORDER BY SortOrder, Id
        """, new { templateId });

    public Task<IReadOnlyList<(long ItemId, string Title)>> ChecklistAsync(long templateId) => Q<(long, string)>("""
        SELECT c.ItemId, c.Title FROM prj.TaskTemplateChecklistItem c JOIN prj.TaskTemplateItem i ON i.Id = c.ItemId
        WHERE i.TemplateId = @templateId ORDER BY c.ItemId, c.SortOrder, c.Id
        """, new { templateId });

    public async Task<bool> NameTakenAsync(long tenantId, string name, long? exceptId) => await ScalarAsync<int>("""
        SELECT COUNT(*) FROM prj.TaskTemplate WHERE TenantId = @tenantId AND TemplateName = @name AND (@exceptId IS NULL OR Id <> @exceptId)
        """, new { tenantId, name, exceptId }) > 0;

    public Task<int> ActiveRuleCountAsync(long templateId) => ScalarAsync<int>(
        "SELECT COUNT(*) FROM prj.TaskRecurrence WHERE TemplateId = @templateId AND Status = N'ACTIVE'", new { templateId });

    public Task<long> InsertTemplateAsync(long tenantId, string name, string? description, bool isActive, long? sourceTaskId, long userId) =>
        ScalarAsync<long>("""
            INSERT prj.TaskTemplate (TenantId, TemplateName, Description, IsActive, SourceTaskId, CreatedBy)
            OUTPUT INSERTED.Id VALUES (@tenantId, @name, @description, @isActive, @sourceTaskId, @userId)
            """, new { tenantId, name, description, isActive, sourceTaskId, userId });

    public async Task<bool> UpdateTemplateAsync(long id, string name, string? description, bool isActive, byte[]? rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE prj.TaskTemplate SET TemplateName = @name, Description = @description, IsActive = @isActive, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND (@rowVersion IS NULL OR RowVersion = @rowVersion)
            """, new { id, name, description, isActive, rowVersion, userId }) == 1;

    public async Task ReplaceItemsAsync(long tenantId, long templateId, IReadOnlyList<(TaskTemplateItemInput Item, int? ParentIndex)> items)
    {
        await ExecAsync("""
            DELETE c FROM prj.TaskTemplateChecklistItem c JOIN prj.TaskTemplateItem i ON i.Id = c.ItemId WHERE i.TemplateId = @templateId;
            UPDATE prj.TaskTemplateItem SET ParentItemId = NULL WHERE TemplateId = @templateId;
            DELETE prj.TaskTemplateItem WHERE TemplateId = @templateId;
            """, new { templateId });
        var ids = new long[items.Count];
        for (var n = 0; n < items.Count; n++)
        {
            var (i, parent) = items[n];
            ids[n] = await ScalarAsync<long>("""
                INSERT prj.TaskTemplateItem (TenantId, TemplateId, ParentItemId, Title, Description, Priority, EstimatedHours, StartOffsetDays, DueOffsetDays,
                                             RequiresApproval, SortOrder)
                OUTPUT INSERTED.Id
                VALUES (@tenantId, @templateId, @parentId, @Title, @Description, @Priority, @EstimatedHours, @StartOffsetDays, @DueOffsetDays,
                        @RequiresApproval, @sort)
                """, new
            {
                tenantId, templateId, parentId = parent is { } p ? ids[p] : (long?)null, i.Title, i.Description, i.Priority, i.EstimatedHours,
                i.StartOffsetDays, i.DueOffsetDays, i.RequiresApproval, sort = (n + 1) * 10,
            });
            var c = 0;
            foreach (var title in i.Checklist ?? [])
                await ExecAsync("""
                    INSERT prj.TaskTemplateChecklistItem (TenantId, ItemId, Title, SortOrder) VALUES (@tenantId, @itemId, @title, @sort)
                    """, new { tenantId, itemId = ids[n], title, sort = (++c) * 10 });
        }
    }

    public Task<IReadOnlyList<TaskTreeRow>> TaskTreeAsync(long tenantId, long rootTaskId, bool includeSubtasks) => Q<TaskTreeRow>("""
        WITH tree AS (
            SELECT t.Id, 0 AS Lvl FROM prj.ProjectTask t WHERE t.Id = @rootTaskId AND t.TenantId = @tenantId AND t.IsDeleted = 0
            UNION ALL
            SELECT c.Id, tree.Lvl + 1 FROM prj.ProjectTask c JOIN tree ON c.ParentTaskId = tree.Id
            WHERE @includeSubtasks = 1 AND c.IsDeleted = 0 AND c.Status <> N'CANCELLED' AND tree.Lvl < 10
        )
        SELECT t.Id, CASE WHEN t.Id = @rootTaskId THEN NULL ELSE t.ParentTaskId END AS ParentTaskId, t.Title, t.Description, t.Priority, t.EstimatedHours,
               CASE WHEN t.IsMilestone = 1 THEN t.DueDate ELSE t.StartDate END AS StartDate, t.DueDate, t.RequiresApproval, t.SortOrder
        FROM tree JOIN prj.ProjectTask t ON t.Id = tree.Id
        """, new { tenantId, rootTaskId, includeSubtasks });

    public async Task<IReadOnlyList<(long TaskId, string Title)>> TaskChecklistsAsync(IReadOnlyCollection<long> taskIds) =>
        taskIds.Count == 0 ? [] : await Q<(long, string)>(
            "SELECT TaskId, Title FROM prj.TaskChecklistItem WHERE TaskId IN @taskIds ORDER BY TaskId, SortOrder, Id", new { taskIds });

    public Task SetTaskOriginAsync(long taskId, long templateId, long? occurrenceId) => ExecAsync(
        "UPDATE prj.ProjectTask SET TemplateId = @templateId, RecurrenceOccurrenceId = @occurrenceId WHERE Id = @taskId",
        new { taskId, templateId, occurrenceId });

    // ---- recurrence rules ----------------------------------------------------------------------------------------------------------------

    private static string RuleSelect => $"""
        SELECT r.Id, r.ProjectId, p.ProjectCode, p.ProjectName, r.TemplateId, t.TemplateName, t.IsActive AS TemplateActive, r.RuleName,
               r.AssigneeUserId, a.FullName AS AssigneeName, r.Frequency, r.IntervalCount, CAST(r.WeekDays AS int) AS WeekDays,
               CAST(r.MonthDay AS int) AS MonthDay, r.StartDate, r.EndDate, r.MaxOccurrences, r.LeadDays, r.Status,
               (SELECT COUNT(*) FROM prj.TaskRecurrenceOccurrence o WHERE o.RecurrenceId = r.Id) AS GeneratedCount,
               r.LastOccurrenceDate, r.LastRunAt, r.LastRunNote, cu.FullName AS CreatedByName, r.CreatedAt, {RowVersionB64("r.RowVersion")} AS RowVersion,
               r.HolidayPolicy
        FROM prj.TaskRecurrence r
        JOIN prj.Project p ON p.Id = r.ProjectId
        JOIN prj.TaskTemplate t ON t.Id = r.TemplateId
        LEFT JOIN core.AppUser a ON a.Id = r.AssigneeUserId
        LEFT JOIN core.AppUser cu ON cu.Id = r.CreatedBy
        """;

    public Task<IReadOnlyList<TaskRecurrenceDto>> RulesAsync(long tenantId, long companyId, long? projectId, ProjectScope scope, long userId) =>
        Q<TaskRecurrenceDto>($"""
            {RuleSelect}
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND p.IsDeleted = 0 AND (@projectId IS NULL OR r.ProjectId = @projectId)
              AND {ScopeSql.ProjectPredicate}
            ORDER BY CASE r.Status WHEN N'ACTIVE' THEN 0 WHEN N'PAUSED' THEN 1 ELSE 2 END, p.ProjectCode, r.RuleName
            """, ScopeSql.Params(scope, userId, new { tenantId, companyId, projectId }));

    public async Task<TaskRecurrenceDto?> RuleAsync(long tenantId, long companyId, long id) => (await Q<TaskRecurrenceDto>($"""
        {RuleSelect}
        WHERE r.Id = @id AND r.TenantId = @tenantId AND r.CompanyId = @companyId AND p.IsDeleted = 0
        """, new { tenantId, companyId, id })).FirstOrDefault();

    public Task<long> InsertRuleAsync(long tenantId, long companyId, TaskRecurrenceInput i, long userId) => ScalarAsync<long>("""
        INSERT prj.TaskRecurrence (TenantId, CompanyId, ProjectId, TemplateId, RuleName, AssigneeUserId, Frequency, IntervalCount, WeekDays, MonthDay,
                                   StartDate, EndDate, MaxOccurrences, LeadDays, Status, CreatedBy, HolidayPolicy)
        OUTPUT INSERTED.Id
        VALUES (@tenantId, @companyId, @ProjectId, @TemplateId, @RuleName, @AssigneeUserId, @Frequency, @IntervalCount, @WeekDays, @MonthDay,
                @StartDate, @EndDate, @MaxOccurrences, @LeadDays, N'ACTIVE', @userId, ISNULL(@HolidayPolicy, N'KEEP'))
        """, new
    {
        tenantId, companyId, userId, i.ProjectId, i.TemplateId, i.RuleName, i.AssigneeUserId, i.Frequency, i.IntervalCount, i.WeekDays, i.MonthDay,
        i.StartDate, i.EndDate, i.MaxOccurrences, i.LeadDays, i.HolidayPolicy,
    });

    public async Task<bool> UpdateRuleAsync(long id, TaskRecurrenceInput i, byte[]? rowVersion, long userId) => await ExecAsync("""
        UPDATE prj.TaskRecurrence SET TemplateId = @TemplateId, RuleName = @RuleName, AssigneeUserId = @AssigneeUserId, Frequency = @Frequency,
               IntervalCount = @IntervalCount, WeekDays = @WeekDays, MonthDay = @MonthDay, StartDate = @StartDate, EndDate = @EndDate,
               MaxOccurrences = @MaxOccurrences, LeadDays = @LeadDays, HolidayPolicy = ISNULL(@HolidayPolicy, HolidayPolicy), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND Status <> N'ENDED' AND (@rowVersion IS NULL OR RowVersion = @rowVersion)
        """, new
    {
        id, rowVersion, userId, i.TemplateId, i.RuleName, i.AssigneeUserId, i.Frequency, i.IntervalCount, i.WeekDays, i.MonthDay, i.StartDate,
        i.EndDate, i.MaxOccurrences, i.LeadDays, i.HolidayPolicy,
    }) == 1;

    public async Task<bool> SetRuleStatusAsync(long id, string status, byte[]? rowVersion, long userId) => await ExecAsync("""
        UPDATE prj.TaskRecurrence SET Status = @status, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND (@rowVersion IS NULL OR RowVersion = @rowVersion)
        """, new { id, status, rowVersion, userId }) == 1;

    public Task<IReadOnlyList<TaskOccurrenceDto>> OccurrencesAsync(long ruleId, int max) => Q<TaskOccurrenceDto>("""
        SELECT TOP (@max) o.OccurrenceDate, o.TaskCount, o.CreatedAt, f.Id AS FirstTaskId, f.TaskNo AS FirstTaskNo, o.TaskDate
        FROM prj.TaskRecurrenceOccurrence o
        OUTER APPLY (SELECT TOP 1 t.Id, t.TaskNo FROM prj.ProjectTask t WHERE t.RecurrenceOccurrenceId = o.Id AND t.IsDeleted = 0 ORDER BY t.Id) f
        WHERE o.RecurrenceId = @ruleId
        ORDER BY o.OccurrenceDate DESC
        """, new { ruleId, max });

    // ---- generator -----------------------------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<(long TenantId, long CompanyId)>> CompaniesWithActiveRulesAsync() =>
        await Q<(long, long)>("SELECT DISTINCT TenantId, CompanyId FROM prj.TaskRecurrence WHERE Status = N'ACTIVE'");

    public Task<IReadOnlyList<long>> ActiveRuleIdsAsync(long tenantId, long companyId) => Q<long>(
        "SELECT Id FROM prj.TaskRecurrence WHERE TenantId = @tenantId AND CompanyId = @companyId AND Status = N'ACTIVE' ORDER BY Id",
        new { tenantId, companyId });

    public async Task<RecurrenceRunRow?> LockRuleAsync(long tenantId, long companyId, long id) => (await Q<RecurrenceRunRow>("""
        SELECT Id, TenantId, CompanyId, ProjectId, TemplateId, RuleName, AssigneeUserId, Frequency, IntervalCount, CAST(WeekDays AS int) AS WeekDays,
               CAST(MonthDay AS int) AS MonthDay, StartDate, EndDate, MaxOccurrences, LeadDays, Status, CreatedBy, UpdatedBy, HolidayPolicy
        FROM prj.TaskRecurrence WITH (UPDLOCK, ROWLOCK)
        WHERE Id = @id AND TenantId = @tenantId AND CompanyId = @companyId
        """, new { tenantId, companyId, id })).FirstOrDefault();

    public Task<int> OccurrenceCountAsync(long ruleId) => ScalarAsync<int>(
        "SELECT COUNT(*) FROM prj.TaskRecurrenceOccurrence WHERE RecurrenceId = @ruleId", new { ruleId });

    public async Task<long?> TryInsertOccurrenceAsync(long tenantId, long ruleId, DateOnly date, DateOnly? taskDate = null)
    {
        try
        {
            return await ScalarAsync<long?>("""
                INSERT prj.TaskRecurrenceOccurrence (TenantId, RecurrenceId, OccurrenceDate, TaskDate)
                OUTPUT INSERTED.Id
                SELECT @tenantId, @ruleId, @date, @taskDate
                WHERE NOT EXISTS (SELECT 1 FROM prj.TaskRecurrenceOccurrence WITH (UPDLOCK, HOLDLOCK) WHERE RecurrenceId = @ruleId AND OccurrenceDate = @date)
                """, new { tenantId, ruleId, date, taskDate });
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 2601 or 2627)
        {
            return null;
        }
    }

    public Task SetOccurrenceTaskCountAsync(long occurrenceId, int count) => ExecAsync(
        "UPDATE prj.TaskRecurrenceOccurrence SET TaskCount = @count WHERE Id = @occurrenceId", new { occurrenceId, count });

    // written only when something changed: a run that changes nothing leaves the row (and its rowversion) alone, so a person editing the rule
    // is not refused with a conflict every time the generator passes
    public Task MarkRunAsync(long ruleId, string status, string? note, DateTime runAt) => ExecAsync("""
        DECLARE @last date = (SELECT MAX(OccurrenceDate) FROM prj.TaskRecurrenceOccurrence WHERE RecurrenceId = @ruleId);
        UPDATE prj.TaskRecurrence SET Status = @status, LastRunNote = @note, LastRunAt = @runAt, LastOccurrenceDate = @last
        WHERE Id = @ruleId
          AND (Status <> @status OR ISNULL(LastRunNote, N'') <> ISNULL(@note, N'') OR ISNULL(LastOccurrenceDate, '19000101') <> ISNULL(@last, '19000101'))
        """, new { ruleId, status, note, runAt });
}
