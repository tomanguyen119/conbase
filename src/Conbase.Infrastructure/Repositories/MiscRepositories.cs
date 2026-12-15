using Conbase.Application.Abstractions;
using Conbase.Application.Dashboard;
using Conbase.Application.Notifications;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class DashboardRepository(IDbSession db) : RepositoryBase(db), IDashboardRepository
{
    public async Task<(IReadOnlyList<StatusCount> ByStatus, IReadOnlyList<AttentionProject> Attention, int Delayed)> ProjectStatsAsync(
        long tenantId, long companyId, ProjectScope scope, long userId, DateOnly today)
    {
        var where = $"p.TenantId = @tenantId AND p.CompanyId = @companyId AND p.IsDeleted = 0 AND {ScopeSql.ProjectPredicate}";
        var soon = today.AddDays(30);
        using var grid = await MultiAsync($"""
            SELECT p.Status, COUNT(*) AS Count, ISNULL(SUM(p.ContractValue), 0) AS ContractValue, ISNULL(SUM(p.BudgetAmount), 0) AS BudgetAmount
            FROM prj.Project p WHERE {where} GROUP BY p.Status ORDER BY p.Status;

            SELECT TOP 8 p.Id, p.ProjectCode, p.ProjectName, p.PlannedEndDate, p.ProgressPercent,
                   CASE WHEN p.PlannedEndDate < @today THEN N'DELAYED' ELSE N'DUE_SOON' END AS Reason
            FROM prj.Project p
            WHERE {where} AND p.Status = N'ACTIVE' AND p.PlannedEndDate IS NOT NULL AND p.PlannedEndDate <= @soon
            ORDER BY p.PlannedEndDate;

            SELECT COUNT(*) FROM prj.Project p WHERE {where} AND p.Status = N'ACTIVE' AND p.PlannedEndDate < @today;
            """, ScopeSql.Params(scope, userId, new { tenantId, companyId, today, soon }));
        var byStatus = (await grid.ReadAsync<StatusCount>()).ToList();
        var attention = (await grid.ReadAsync<AttentionProject>()).ToList();
        var delayed = await grid.ReadFirstAsync<int>();
        return (byStatus, attention, delayed);
    }

    public async Task<(int Pending, int Overdue, int OpenTasks, int Unread)> PersonalStatsAsync(long tenantId, long userId, DateTime now)
    {
        using var grid = await MultiAsync("""
            SELECT COUNT(*) FROM wf.WorkflowTask t JOIN wf.WorkflowInstance i ON i.Id = t.InstanceId
            WHERE t.TenantId = @tenantId AND t.AssigneeUserId = @userId AND t.Status = N'PENDING' AND i.Status = N'PENDING';
            SELECT COUNT(*) FROM wf.WorkflowTask t JOIN wf.WorkflowInstance i ON i.Id = t.InstanceId
            WHERE t.TenantId = @tenantId AND t.AssigneeUserId = @userId AND t.Status = N'PENDING' AND i.Status = N'PENDING' AND t.DueAt < @now;
            SELECT COUNT(*) FROM prj.ProjectTask WHERE TenantId = @tenantId AND AssigneeUserId = @userId AND IsDeleted = 0 AND Status IN (N'TODO', N'IN_PROGRESS');
            SELECT COUNT(*) FROM core.Notification WHERE TenantId = @tenantId AND UserId = @userId AND IsRead = 0;
            """, new { tenantId, userId, now });
        return (await grid.ReadFirstAsync<int>(), await grid.ReadFirstAsync<int>(), await grid.ReadFirstAsync<int>(), await grid.ReadFirstAsync<int>());
    }
}

public sealed class NotificationRepository(IDbSession db) : RepositoryBase(db), INotificationRepository
{
    public async Task<PagedResult<NotificationDto>> ListAsync(long tenantId, long userId, bool unreadOnly, ListQuery q)
    {
        const string where = "TenantId = @tenantId AND UserId = @userId AND (@unreadOnly = 0 OR IsRead = 0)";
        var p = new { tenantId, userId, unreadOnly, q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM core.Notification WHERE {where}", p);
        var items = await QueryAsync<NotificationDto>($"""
            SELECT Id, Category, Title, Body, EntityName, EntityId, IsRead, CreatedAt FROM core.Notification
            WHERE {where} ORDER BY Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<NotificationDto>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<int> MarkReadAsync(long tenantId, long userId, long? id, DateTime now) =>
        ExecAsync("UPDATE core.Notification SET IsRead = 1, ReadAt = @now WHERE TenantId = @tenantId AND UserId = @userId AND IsRead = 0 AND (@id IS NULL OR Id = @id)",
            new { tenantId, userId, id, now });
}

public sealed class UserPreferenceRepository(IDbSession db) : RepositoryBase(db), Conbase.Application.Preferences.IUserPreferenceRepository
{
    public Task<Conbase.Application.Preferences.StoredPreference?> GetAsync(long tenantId, long userId, string key) =>
        FirstAsync<Conbase.Application.Preferences.StoredPreference>(
            "SELECT PrefValue, COALESCE(UpdatedAt, CreatedAt) AS UpdatedAt FROM core.UserPreference WHERE TenantId = @tenantId AND UserId = @userId AND PrefKey = @key",
            new { tenantId, userId, key });

    public Task SaveAsync(long tenantId, long userId, string key, string json, DateTime now) =>
        ExecAsync("""
            UPDATE core.UserPreference WITH (UPDLOCK, SERIALIZABLE) SET PrefValue = @json, UpdatedAt = @now
            WHERE TenantId = @tenantId AND UserId = @userId AND PrefKey = @key;
            IF @@ROWCOUNT = 0
                INSERT INTO core.UserPreference (TenantId, UserId, PrefKey, PrefValue, CreatedAt) VALUES (@tenantId, @userId, @key, @json, @now);
            """, new { tenantId, userId, key, json, now });

    public Task<int> DeleteAsync(long tenantId, long userId, string key) =>
        ExecAsync("DELETE FROM core.UserPreference WHERE TenantId = @tenantId AND UserId = @userId AND PrefKey = @key", new { tenantId, userId, key });
}
