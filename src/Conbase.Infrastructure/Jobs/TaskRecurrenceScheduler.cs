using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Conbase.Infrastructure.Jobs;

/// <summary>
/// Creates the tasks of recurring task rules (V087) every 15 minutes (first run 3 minutes after start), under the system identity of each
/// tenant/company. Each rule runs in its own scope and transaction; a failing rule is logged and does not stop the others. Idempotent: the
/// occurrence key (rule, date) is unique and the rule row is locked while it runs, so reruns and parallel instances never duplicate.
/// </summary>
public sealed class TaskRecurrenceScheduler(IServiceScopeFactory scopes, JobOptions job, ILogger<TaskRecurrenceScheduler> logger) : BackgroundService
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
            catch (Exception ex) { logger.LogError(ex, "Task recurrence scheduler failed"); }
            if (!await JobOptions.DelayAsync(Interval, stoppingToken)) return;
        }
    }

    /// <summary>Runs one rule now in its own system scope (used by "Tạo ngay" after the caller was authorised); returns the number of tasks created.</summary>
    public static async Task<int> RunRuleAsync(IServiceScopeFactory scopes, long tenantId, long companyId, long ruleId)
    {
        using var scope = scopes.CreateScope();
        scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(tenantId, companyId);
        return await scope.ServiceProvider.GetRequiredService<Conbase.Application.Work.TaskRecurrenceService>().GenerateRuleAsync(ruleId);
    }

    /// <summary>Runs every active rule once; returns the number of tasks created.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        IReadOnlyList<(long TenantId, long CompanyId)> companies;
        using (var scope = scopes.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(0, 0);
            companies = await scope.ServiceProvider.GetRequiredService<Conbase.Application.Work.TaskRecurrenceService>().GeneratorCompaniesAsync();
        }
        var created = 0;
        foreach (var (tenantId, companyId) in companies)
        {
            ct.ThrowIfCancellationRequested();
            IReadOnlyList<long> rules;
            using (var scope = scopes.CreateScope())
            {
                scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(tenantId, companyId);
                rules = await scope.ServiceProvider.GetRequiredService<Conbase.Application.Work.TaskRecurrenceService>().GeneratorRulesAsync();
            }
            foreach (var ruleId in rules)
            {
                ct.ThrowIfCancellationRequested();
                using var scope = scopes.CreateScope();
                scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(tenantId, companyId);
                try
                {
                    created += await scope.ServiceProvider.GetRequiredService<Conbase.Application.Work.TaskRecurrenceService>().GenerateRuleAsync(ruleId);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Recurring task rule {RuleId} failed (company {CompanyId}, tenant {TenantId})", ruleId, companyId, tenantId);
                }
            }
        }
        return created;
    }
}
