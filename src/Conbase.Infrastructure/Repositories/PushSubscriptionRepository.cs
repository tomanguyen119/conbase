using Conbase.Application.Abstractions;
using Conbase.Application.Notifications;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

/// <summary>core.PushSubscription (V095). Every statement is scoped to the caller's tenant and user, except the take-over of a browser
/// endpoint (unique per browser): a browser belongs to whoever signed in and turned push on last.</summary>
public sealed class PushSubscriptionRepository(IDbSession db) : RepositoryBase(db), IPushSubscriptionRepository
{
    public Task<long> UpsertAsync(long tenantId, long userId, string endpoint, byte[] endpointHash, string p256dh, string auth, string? userAgent) =>
        ScalarAsync<long>("""
            DECLARE @id bigint;
            SELECT @id = Id FROM core.PushSubscription WITH (UPDLOCK, HOLDLOCK) WHERE EndpointHash = @endpointHash;
            IF @id IS NULL
            BEGIN
                INSERT core.PushSubscription(TenantId, UserId, Endpoint, EndpointHash, P256dh, Auth, UserAgent)
                VALUES (@tenantId, @userId, @endpoint, @endpointHash, @p256dh, @auth, @userAgent);
                SET @id = SCOPE_IDENTITY();
            END
            ELSE
                UPDATE core.PushSubscription SET TenantId = @tenantId, UserId = @userId, Endpoint = @endpoint, P256dh = @p256dh, Auth = @auth,
                    UserAgent = @userAgent, FailCount = 0, RevokedAt = NULL, RevokeReason = NULL, UpdatedAt = sysutcdatetime()
                WHERE Id = @id;
            SELECT @id;
            """, new { tenantId, userId, endpoint, endpointHash, p256dh, auth, userAgent });

    public Task<int> RevokeOldestBeyondAsync(long tenantId, long userId, int keep) =>
        ExecAsync("""
            UPDATE s SET RevokedAt = sysutcdatetime(), RevokeReason = N'REPLACED', UpdatedAt = sysutcdatetime()
            FROM core.PushSubscription s
            WHERE s.TenantId = @tenantId AND s.UserId = @userId AND s.RevokedAt IS NULL
              AND s.Id NOT IN (SELECT TOP (@keep) Id FROM core.PushSubscription WHERE TenantId = @tenantId AND UserId = @userId AND RevokedAt IS NULL
                               ORDER BY COALESCE(UpdatedAt, CreatedAt) DESC, Id DESC)
            """, new { tenantId, userId, keep });

    public Task<long?> RevokeOwnAsync(long tenantId, long userId, byte[] endpointHash, string reason) =>
        ScalarAsync<long?>("""
            UPDATE core.PushSubscription SET RevokedAt = sysutcdatetime(), RevokeReason = @reason, UpdatedAt = sysutcdatetime()
            OUTPUT inserted.Id
            WHERE EndpointHash = @endpointHash AND TenantId = @tenantId AND UserId = @userId AND RevokedAt IS NULL
            """, new { tenantId, userId, endpointHash, reason });

    public Task<int> RevokeOwnByIdAsync(long tenantId, long userId, long id) =>
        ExecAsync("""
            UPDATE core.PushSubscription SET RevokedAt = sysutcdatetime(), RevokeReason = N'USER', UpdatedAt = sysutcdatetime()
            WHERE Id = @id AND TenantId = @tenantId AND UserId = @userId AND RevokedAt IS NULL
            """, new { tenantId, userId, id });

    public async Task<IReadOnlyList<(long Id, string Endpoint, string? UserAgent, DateTime CreatedAt, DateTime? LastSuccessAt)>> ListOwnAsync(long tenantId, long userId) =>
        (await QueryAsync<(long, string, string?, DateTime, DateTime?)>("""
            SELECT Id, Endpoint, UserAgent, CreatedAt, LastSuccessAt FROM core.PushSubscription
            WHERE TenantId = @tenantId AND UserId = @userId AND RevokedAt IS NULL ORDER BY Id DESC
            """, new { tenantId, userId })).ToList();
}
