using Conbase.Application.Abstractions;
using Conbase.Application.AiOs;

namespace Conbase.Infrastructure.Services;

/// <summary>
/// Event bus outbox: business services publish inside their own transaction, so an event exists if and only if the business change was committed.
/// The AI OS worker dispatches pending events to subscribed agents and workflows.
/// </summary>
public sealed class BusinessEventPublisher(IAiOsRepository repo, ICurrentUser me) : IBusinessEvents
{
    public async Task PublishAsync(string eventType, string entityType, long? entityId, object payload, long? projectId = null, string? idempotencyKey = null,
        CancellationToken ct = default)
    {
        if (!BusinessEventTypes.IsKnown(eventType)) throw new ArgumentException($"Unknown business event type {eventType}.", nameof(eventType));
        var key = idempotencyKey ?? $"{eventType}:{entityId}:{Guid.NewGuid():N}";
        await repo.InsertEventAsync(me.TenantId, me.CompanyId > 0 ? me.CompanyId : null, eventType, entityType, entityId, projectId, ToolJson.Serialize(payload), key,
            me.UserId > 0 ? me.UserId : null, "SERVICE", me.CorrelationId);
    }
}
