using Conbase.Application.Abstractions;
using Conbase.Application.AiOs;
using Conbase.Domain;
using Conbase.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace Conbase.Application.Intelligence;

/// <summary>
/// Event-driven integration for S9 (spec XII.2). Business events that touch a project (progress confirmed, PO approved, field issue, cost
/// anomaly, contract event, client decision…) mark the project for re-assessment. The consumer reads the event log in id order from its own
/// checkpoint (each event read once); repeated events for a project collapse into one queue row; the assessment is always RECOMPUTED FROM THE
/// SOURCE MODULES, so processing twice never double-counts. Failures are retried with back-off and parked as DEAD_LETTER after
/// <see cref="MaxAttempts"/> tries, visible and re-queueable by an administrator. A daily pass assesses every active project once.
/// </summary>
public sealed class IntelligenceWorker(IServiceScopeFactory scopes)
{
    public const string Consumer = "intel.risk";
    public const int MaxAttempts = 5, BatchSize = 500;
    /// <summary>Events younger than this are left for the next pass so a transaction still committing a lower id is not skipped.</summary>
    public static readonly TimeSpan SettleDelay = TimeSpan.FromMinutes(2);

    public static readonly IReadOnlyList<string> RiskEvents =
    [
        BusinessEventTypes.ProjectProgressUpdated, BusinessEventTypes.ProjectBudgetExceeded, BusinessEventTypes.PurchaseOrderApproved,
        BusinessEventTypes.FieldIssueCreated, BusinessEventTypes.CostAnomalyDetected, BusinessEventTypes.ContractEventRecorded,
        BusinessEventTypes.ContractObligationDue, BusinessEventTypes.ContractExpiring, BusinessEventTypes.PaymentDue,
        BusinessEventTypes.CashflowShortfallForecast, BusinessEventTypes.ClientApprovalDecided, BusinessEventTypes.ClientFeedbackReceived,
        BusinessEventTypes.BimVersionProcessed,
    ];

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];

    private static void EnsureSystem(SystemActor system)
    {
        if (!system.Active || system.UserId != 0) throw new ForbiddenException("Chỉ tác vụ nền của hệ thống được chạy bộ xử lý rủi ro.");
    }

    /// <summary>Reads new business events after the checkpoint and queues the projects they touch. Returns (events read, projects queued).</summary>
    public async Task<(int Read, int Queued)> ConsumeEventsAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var sp = scope.ServiceProvider;
        var system = sp.GetRequiredService<SystemActor>();
        system.ActFor(0, 0);
        EnsureSystem(system);
        var repo = sp.GetRequiredService<IIntelligenceRepository>();
        var clock = sp.GetRequiredService<IClock>();
        var checkpoint = await repo.CheckpointAsync(Consumer);
        if (checkpoint < 0)
        {
            // first start: begin at the current end of the log – the daily pass covers history, old events are not replayed
            await repo.SaveCheckpointAsync(Consumer, await repo.MaxEventIdAsync(), clock.UtcNow);
            return (0, 0);
        }
        var settled = await repo.EventsAfterAsync(checkpoint, RiskEvents, clock.UtcNow - SettleDelay, BatchSize);
        if (settled.Count == 0) return (0, 0);
        var queued = 0;
        foreach (var g in settled.GroupBy(e => e.ProjectId))
        {
            ct.ThrowIfCancellationRequested();
            var last = g.MaxBy(e => e.EventId)!;
            await repo.EnqueueAsync(last.TenantId, last.CompanyId!.Value, g.Key, Cut(string.Join(", ", g.Select(e => e.EventType).Distinct()), 80),
                last.EventId, last.CorrelationId, clock.UtcNow);
            queued++;
        }
        await repo.SaveCheckpointAsync(Consumer, settled.Max(e => e.EventId), clock.UtcNow);
        return (settled.Count, queued);
    }

    /// <summary>Re-assesses the queued projects that are due. Each project runs in its own scope as the system actor of its company.</summary>
    public async Task<(int Processed, int Failed, int DeadLettered)> ProcessQueueAsync(CancellationToken ct)
    {
        IReadOnlyList<RefreshDue> due;
        using (var scope = scopes.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<SystemActor>().ActFor(0, 0);
            var clock = scope.ServiceProvider.GetRequiredService<IClock>();
            due = await scope.ServiceProvider.GetRequiredService<IIntelligenceRepository>().DueRefreshesAsync(clock.UtcNow, 100);
        }
        int processed = 0, failed = 0, dead = 0;
        foreach (var item in due)
        {
            ct.ThrowIfCancellationRequested();
            using var scope = scopes.CreateScope();
            var sp = scope.ServiceProvider;
            var system = sp.GetRequiredService<SystemActor>();
            system.ActFor(item.TenantId, item.CompanyId);
            var repo = sp.GetRequiredService<IIntelligenceRepository>();
            var clock = sp.GetRequiredService<IClock>();
            try
            {
                var project = await repo.ProjectAsync(item.TenantId, item.CompanyId, item.ProjectId);
                await sp.GetRequiredService<IDbSession>().InTransactionAsync(async () =>
                {
                    if (project is not null && project.Status is not (ProjectStatus.Cancelled))
                    {
                        var signals = await sp.GetRequiredService<SignalCollector>().CollectAsync(project);
                        await sp.GetRequiredService<RiskWriter>().WriteAsync(signals, "EVENT", item.CorrelationId);
                    }
                    await repo.CompleteRefreshAsync(item.Id);
                });
                processed++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                var attempts = item.Attempts + 1;
                var deadLetter = attempts >= MaxAttempts;
                using var errScope = scopes.CreateScope();
                errScope.ServiceProvider.GetRequiredService<SystemActor>().ActFor(item.TenantId, item.CompanyId);
                await errScope.ServiceProvider.GetRequiredService<IIntelligenceRepository>().FailRefreshAsync(item.Id, Cut(ex.GetType().Name + ": " + ex.Message, 2000),
                    deadLetter ? null : clock.UtcNow.AddMinutes(Math.Pow(2, attempts)), deadLetter, clock.UtcNow);
                failed++;
                if (deadLetter) dead++;
            }
        }
        return (processed, failed, dead);
    }

    /// <summary>Daily pass: every active project without today's snapshot is assessed once (catches anything no event announced).</summary>
    public async Task<int> RunDailyAsync(CancellationToken ct)
    {
        IReadOnlyList<RiskProject> projects;
        DateOnly today;
        using (var scope = scopes.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<SystemActor>().ActFor(0, 0);
            today = scope.ServiceProvider.GetRequiredService<IClock>().Today;
            projects = await scope.ServiceProvider.GetRequiredService<IIntelligenceRepository>().ActiveProjectsAsync(null, null);
        }
        var done = 0;
        foreach (var p in projects)
        {
            ct.ThrowIfCancellationRequested();
            using var scope = scopes.CreateScope();
            var sp = scope.ServiceProvider;
            sp.GetRequiredService<SystemActor>().ActFor(p.TenantId, p.CompanyId);
            var repo = sp.GetRequiredService<IIntelligenceRepository>();
            if ((await repo.LatestSnapshotAsync(p.Id))?.SnapshotDate >= today) continue;
            try
            {
                await sp.GetRequiredService<IDbSession>().InTransactionAsync(async () =>
                {
                    var signals = await sp.GetRequiredService<SignalCollector>().CollectAsync(p);
                    await sp.GetRequiredService<RiskWriter>().WriteAsync(signals, "SCHEDULED", null);
                });
                done++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // the queue keeps the failure visible and retries it like an event-driven refresh
                await repo.EnqueueAsync(p.TenantId, p.CompanyId, p.Id, "Lỗi đánh giá định kỳ: " + ex.GetType().Name, null, null,
                    sp.GetRequiredService<IClock>().UtcNow);
            }
        }
        return done;
    }

    public async Task<RiskRunResult> RunOnceAsync(CancellationToken ct)
    {
        var (read, queued) = await ConsumeEventsAsync(ct);
        var (processed, failed, dead) = await ProcessQueueAsync(ct);
        return new RiskRunResult(read, queued, processed, failed, dead);
    }
}

/// <summary>Administration of the refresh queue: see pending / dead-letter items of projects in scope and put a dead letter back in the queue.</summary>
public sealed class RiskQueueService(IIntelligenceRepository repo, ICurrentUser me, IAuthorizationService authz, IAuditService audit, IClock clock)
{
    public async Task<RiskQueueDto> GetAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AutomationManage);
        var ids = await repo.ProjectIdsInScopeAsync(me.TenantId, me.CompanyId, await authz.GetProjectScopeAsync(Permissions.Ai.AutomationManage), me.UserId);
        return await repo.QueueAsync(me.TenantId, me.CompanyId, ids);
    }

    public async Task RequeueAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AutomationManage);
        var queue = await GetAsync();
        if (queue.Items.FirstOrDefault(i => i.Id == id) is not { Status: "DEAD_LETTER" } item) throw new NotFoundException("Mục chờ đánh giá lại", id);
        if (!await repo.RequeueDeadLetterAsync(me.TenantId, me.CompanyId, id, clock.UtcNow)) throw new NotFoundException("Mục chờ đánh giá lại", id);
        await audit.WriteAsync("INTEL_RISK_REQUEUE", "intel.RiskRefresh", id, new { item.Status, item.Attempts }, new { Status = "PENDING" });
    }
}
