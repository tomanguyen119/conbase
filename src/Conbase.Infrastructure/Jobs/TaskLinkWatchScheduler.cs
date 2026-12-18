using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Conbase.Infrastructure.Jobs;

/// <summary>
/// Work Management phase 6 (V089): watches the status of business records linked to open tasks and tells the task's people once when a record
/// reaches a status that matters (resolved, closed, approved, rejected, received…). Reads the records' own tables only – no hook into the other
/// modules. Runs every 15 minutes under the system identity of each tenant/company; each notice has a de-duplication key per link and transition.
/// </summary>
public sealed class TaskLinkWatchScheduler(IServiceScopeFactory scopes, JobOptions job, ILogger<TaskLinkWatchScheduler> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!job.Enabled) return;
        if (!await JobOptions.DelayAsync(TimeSpan.FromMinutes(3), stoppingToken)) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "Task link watch failed"); }
            if (!await JobOptions.DelayAsync(Interval, stoppingToken)) return;
        }
    }

    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        IReadOnlyList<(long TenantId, long CompanyId)> companies;
        using (var scope = scopes.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(0, 0);
            companies = await scope.ServiceProvider.GetRequiredService<Conbase.Application.Work.WorkLinkService>().WatchCompaniesAsync();
        }
        var sent = 0;
        foreach (var (tenantId, companyId) in companies)
        {
            ct.ThrowIfCancellationRequested();
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(tenantId, companyId);
            try
            {
                var db = scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.IDbSession>();
                var svc = scope.ServiceProvider.GetRequiredService<Conbase.Application.Work.WorkLinkService>();
                sent += await db.InTransactionAsync(() => svc.RunStatusWatchAsync());
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Task link watch failed for company {CompanyId} (tenant {TenantId})", companyId, tenantId);
            }
        }
        return sent;
    }
}
