using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Conbase.Infrastructure.Jobs;

/// <summary>
/// W2-01: equipment cost chain in the background, every 6 hours, as the anonymous system actor of each company that has work: starts planned
/// assignments whose date has come and charges the daily rate of active assignments up to the end of the previous month
/// (<see cref="Conbase.Application.Equipment.EquipmentService.RunScheduledAsync"/> – idempotent, one transaction per assignment, a per-company
/// application lock against concurrent runs). Assignments it cannot process are logged and left for a person.
/// </summary>
public sealed class EquipmentCostScheduler(IServiceScopeFactory scopes, JobOptions job, ILogger<EquipmentCostScheduler> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(6);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!job.Enabled) return;
        if (!await JobOptions.DelayAsync(TimeSpan.FromMinutes(4), stoppingToken)) return; // let migrations/bootstrap finish first
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "Equipment cost scheduler failed"); }
            if (!await JobOptions.DelayAsync(Interval, stoppingToken)) return;
        }
    }

    /// <summary>One pass over every company with work; returns the number of assignments started or charged.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        IReadOnlyList<(long TenantId, long CompanyId)> companies;
        using (var scope = scopes.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(0, 0);
            companies = await scope.ServiceProvider.GetRequiredService<Conbase.Application.Equipment.EquipmentService>().ScheduledCompaniesAsync();
        }
        var done = 0;
        foreach (var (tenantId, companyId) in companies)
        {
            ct.ThrowIfCancellationRequested();
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(tenantId, companyId);
            try
            {
                var r = await scope.ServiceProvider.GetRequiredService<Conbase.Application.Equipment.EquipmentService>().RunScheduledAsync();
                if (r.Locked) { logger.LogInformation("Equipment cost job already running for company {CompanyId} (tenant {TenantId})", companyId, tenantId); continue; }
                done += r.Started + r.Charged;
                foreach (var s in r.Skipped)
                    logger.LogWarning("Equipment cost job skipped an assignment of company {CompanyId} (tenant {TenantId}): {Reason}", companyId, tenantId, s);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Equipment cost job failed for company {CompanyId} (tenant {TenantId})", companyId, tenantId);
            }
        }
        return done;
    }
}
