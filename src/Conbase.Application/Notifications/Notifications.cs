using Conbase.Application.Abstractions;
using Conbase.Shared;

namespace Conbase.Application.Notifications;

public sealed record NotificationDto(long Id, string Category, string Title, string? Body, string? EntityName, long? EntityId, bool IsRead, DateTime CreatedAt);

public interface INotificationRepository
{
    Task<PagedResult<NotificationDto>> ListAsync(long tenantId, long userId, bool unreadOnly, ListQuery q);
    Task<int> MarkReadAsync(long tenantId, long userId, long? id, DateTime now);
}

public sealed class NotificationQueryService(INotificationRepository repo, ICurrentUser me, IClock clock)
{
    public Task<PagedResult<NotificationDto>> ListAsync(bool unreadOnly, ListQuery q) => repo.ListAsync(me.TenantId, me.UserId, unreadOnly, q);
    public Task<int> MarkReadAsync(long? id) => repo.MarkReadAsync(me.TenantId, me.UserId, id, clock.UtcNow);
}
