using System.Text.Json;
using System.Text.Json.Nodes;
using Conbase.Application.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace Conbase.Application.AiOs;

public sealed record ScannedEvent(long TenantId, long? CompanyId, string EntityType, long? EntityId, long? ProjectId, string PayloadJson, string IdempotencyKey);

/// <summary>
/// Event-driven automation: turns pending business events into runs for the agents and workflows subscribed to them (no chatbot involved),
/// starts scheduled workflows, and emits time-based events (scanner). All steps are idempotent: re-running never creates duplicate runs or events.
/// </summary>
public sealed class AiEventDispatcher(IServiceScopeFactory scopes, AiOsOptions options)
{
    /// <summary>Dispatch attempts before an event is parked as DEAD_LETTER.</summary>
    public const int MaxDispatchAttempts = 5;

    public async Task<int> DispatchAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IAiOsRepository>();
        var clock = scope.ServiceProvider.GetRequiredService<IClock>();
        var events = await repo.PendingEventsAsync(100);
        var created = 0;
        foreach (var e in events)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (options.KillSwitch || (await repo.SettingAsync(e.TenantId)).KillSwitch)
                {
                    await repo.MarkEventAsync(e.Id, "SUPPRESSED", 0, "Kill switch đang bật – sự kiện được lưu nhưng không kích hoạt agent.");
                    continue;
                }
                var evt = EventNode(e);
                var runs = 0;
                foreach (var sub in await repo.SubscriptionsForEventAsync(e.TenantId, e.EventType))
                {
                    if (!Matches(sub.ConditionJson, evt)) continue;
                    if (sub.AgentId is { } agentId)
                    {
                        var agent = await repo.AgentAsync(e.TenantId, agentId);
                        if (agent is not { Status: AgentStatus.Active, CurrentVersionId: { } vid }) continue;
                        var version = (await repo.VersionAsync(e.TenantId, vid))!;
                        var company = e.CompanyId ?? await repo.IdentityCompanyAsync(agent.IdentityUserId) ?? await repo.DefaultCompanyAsync(e.TenantId);
                        var limited = await repo.RunsSinceAsync(agent.Id, clock.UtcNow.AddHours(-1)) >= version.MaxRunsPerHour;
                        var id = await repo.InsertRunAsync(new NewRun(e.TenantId, company, RunTriggers.Event, e.Id, sub.Id, null, null, agent.Id, vid, null,
                            e.ProjectId, Title(agent.AgentName, e), sub.Instruction, new JsonObject { ["event"] = evt }.ToJsonString(), 3,
                            clock.UtcNow.AddSeconds(Math.Max(version.TimeoutSeconds * 4, 600)), false, $"evt:{e.Id}:sub:{sub.Id}", null,
                            limited ? RunStatus.Cancelled : RunStatus.Queued, limited ? "RATE_LIMITED" : null,
                            limited ? $"Vượt giới hạn {version.MaxRunsPerHour} lượt chạy/giờ của agent." : null));
                        if (id is not null) runs++;
                    }
                    else if (sub.WorkflowId is { } wfId && await repo.WorkflowAsync(e.TenantId, wfId) is { Status: AgentStatus.Active } wf)
                    {
                        if (await CreateWorkflowRunAsync(repo, clock, wf, e, evt, $"evt:{e.Id}:sub:{sub.Id}") is not null) runs++;
                    }
                }
                foreach (var wf in await repo.ActiveWorkflowsForEventAsync(e.TenantId, e.EventType))
                {
                    if (!Matches(wf.ConditionsJson, evt)) continue;
                    if (await CreateWorkflowRunAsync(repo, clock, wf, e, evt, $"evt:{e.Id}:wf:{wf.Id}") is not null) runs++;
                }
                await repo.MarkEventAsync(e.Id, runs > 0 ? "DISPATCHED" : "NO_SUBSCRIBER", runs, null);
                created += runs;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await repo.FailEventAsync(e.Id, ex.Message.Length > 2000 ? ex.Message[..2000] : ex.Message, MaxDispatchAttempts);
            }
        }
        return created;
    }

    /// <summary>Scheduled workflows: one run per due slot (the slot number is part of the idempotency key).</summary>
    public async Task<int> ScheduleAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IAiOsRepository>();
        var clock = scope.ServiceProvider.GetRequiredService<IClock>();
        var created = 0;
        foreach (var wf in await repo.DueScheduledWorkflowsAsync(clock.UtcNow))
        {
            ct.ThrowIfCancellationRequested();
            if (options.KillSwitch || (await repo.SettingAsync(wf.TenantId)).KillSwitch) continue;
            var slot = (long)(clock.UtcNow - DateTime.UnixEpoch).TotalMinutes / Math.Max(wf.ScheduleMinutes ?? 60, 15);
            var id = await CreateWorkflowRunAsync(repo, clock, wf, null, null, $"sch:{wf.Id}:{slot}");
            await repo.MarkScheduledAsync(wf.Id, clock.UtcNow);
            if (id is not null) created++;
        }
        return created;
    }

    /// <summary>Time-based business events, only for tenants that have an active subscriber (agent or workflow) for the event type.</summary>
    public async Task<int> ScanAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IAiOsRepository>();
        var clock = scope.ServiceProvider.GetRequiredService<IClock>();
        var emitted = 0;
        foreach (var type in new[]
                 {
                     BusinessEventTypes.InventoryBelowMinimum, BusinessEventTypes.ContractExpiring, BusinessEventTypes.PaymentDue,
                     BusinessEventTypes.TaskOverdue, BusinessEventTypes.ProjectBudgetExceeded,
                 })
        {
            ct.ThrowIfCancellationRequested();
            var tenants = await repo.TenantsSubscribedAsync(type);
            if (tenants.Count == 0) continue;
            foreach (var s in await repo.ScanEventsAsync(type, tenants, clock.UtcNow, clock.Today))
                if (await repo.InsertEventAsync(s.TenantId, s.CompanyId, type, s.EntityType, s.EntityId, s.ProjectId, s.PayloadJson, s.IdempotencyKey, null, "SCANNER"))
                    emitted++;
        }
        return emitted;
    }

    internal static async Task<long?> CreateWorkflowRunAsync(IAiOsRepository repo, IClock clock, WorkflowRow wf, BusinessEventRow? e, JsonObject? evt,
        string key, long? requestedBy = null, JsonNode? input = null, long? projectId = null, string trigger = RunTriggers.Event)
    {
        var context = new JsonObject
        {
            ["event"] = evt?.DeepClone(),
            ["input"] = input?.DeepClone(),
            ["workflowSteps"] = JsonNode.Parse(wf.StepsJson),
        };
        if (!string.IsNullOrEmpty(wf.CompletionCriteria)) context["completion"] = JsonNode.Parse(wf.CompletionCriteria);
        var company = e?.CompanyId ?? await repo.DefaultCompanyAsync(wf.TenantId);
        return await repo.InsertRunAsync(new NewRun(wf.TenantId, company, e is null ? trigger : RunTriggers.Event, e?.Id, null, wf.Id, wf.VersionNo,
            null, null, null, e?.ProjectId ?? projectId, e is null ? wf.WorkflowName : Title(wf.WorkflowName, e), null, context.ToJsonString(), wf.MaxRetries + 1,
            clock.UtcNow.AddSeconds(wf.TimeoutSeconds), false, key, requestedBy));
    }

    internal static JsonObject EventNode(BusinessEventRow e) => new()
    {
        ["id"] = e.Id, ["eventType"] = e.EventType, ["entityType"] = e.EntityType, ["entityId"] = e.EntityId, ["projectId"] = e.ProjectId,
        ["occurredAt"] = e.OccurredAt, ["payload"] = JsonNode.Parse(e.PayloadJson),
    };

    internal static bool Matches(string? conditionsJson, JsonNode evt)
    {
        if (string.IsNullOrWhiteSpace(conditionsJson)) return true;
        var conditions = JsonSerializer.Deserialize<List<EventCondition>>(conditionsJson, ToolJson.Options) ?? [];
        return conditions.All(c => JsonPaths.Evaluate(c, evt));
    }

    private static string Title(string who, BusinessEventRow e)
    {
        var t = $"{who}: {e.EventType}" + (e.EntityId is { } id ? $" #{id}" : "");
        return t.Length > 255 ? t[..255] : t;
    }
}
