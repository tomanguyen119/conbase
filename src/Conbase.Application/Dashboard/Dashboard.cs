using Conbase.Application.Abstractions;
using Conbase.Domain;

namespace Conbase.Application.Dashboard;

public sealed record StatusCount(string Status, int Count, decimal ContractValue, decimal BudgetAmount);
public sealed record AttentionProject(long Id, string ProjectCode, string ProjectName, DateOnly? PlannedEndDate, decimal ProgressPercent, string Reason);
public sealed record DashboardSummary(int ProjectCount, decimal TotalContractValue, decimal TotalBudget, int ActiveProjects, int DelayedProjects,
    int MyPendingApprovals, int MyOverdueApprovals, int MyOpenTasks, int UnreadNotifications, IReadOnlyList<StatusCount> ProjectsByStatus,
    IReadOnlyList<AttentionProject> NeedsAttention, bool CanViewProjects);

public interface IDashboardRepository
{
    Task<(IReadOnlyList<StatusCount> ByStatus, IReadOnlyList<AttentionProject> Attention, int Delayed)> ProjectStatsAsync(
        long tenantId, long companyId, ProjectScope scope, long userId, DateOnly today);
    Task<(int Pending, int Overdue, int OpenTasks, int Unread)> PersonalStatsAsync(long tenantId, long userId, DateTime now);
}

public sealed class DashboardService(IDashboardRepository repo, ICurrentUser me, IAuthorizationService authz, IClock clock)
{
    public async Task<DashboardSummary> GetAsync()
    {
        var canView = await authz.HasPermissionAsync(Permissions.Project.View);
        IReadOnlyList<StatusCount> byStatus = [];
        IReadOnlyList<AttentionProject> attention = [];
        var delayed = 0;
        if (canView)
        {
            var scope = await authz.GetProjectScopeAsync(Permissions.Project.View);
            (byStatus, attention, delayed) = await repo.ProjectStatsAsync(me.TenantId, me.CompanyId, scope, me.UserId, clock.Today);
        }
        var (pending, overdue, tasks, unread) = await repo.PersonalStatsAsync(me.TenantId, me.UserId, clock.UtcNow);
        var live = byStatus.Where(s => s.Status != ProjectStatus.Cancelled).ToList();
        return new DashboardSummary(
            live.Sum(s => s.Count), live.Sum(s => s.ContractValue), live.Sum(s => s.BudgetAmount),
            byStatus.Where(s => s.Status == ProjectStatus.Active).Sum(s => s.Count), delayed, pending, overdue, tasks, unread, byStatus, attention, canView);
    }
}
