using System.Data;

namespace Conbase.Application.Abstractions;

/// <summary>Identity of the caller, resolved from the JWT + X-Company-Id header.</summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    long UserId { get; }
    long TenantId { get; }
    /// <summary>Company context of the request (validated against core.UserCompany).</summary>
    long CompanyId { get; }
    bool IsTenantAdmin { get; }
    string? IpAddress { get; }
    string? CorrelationId { get; }
    /// <summary>Session id (sid claim = refresh-token family). Null for background actors and tokens issued before sessions existed.</summary>
    Guid? SessionId => null;
}

/// <summary>Scoped database session: one connection per request, optional ambient transaction.</summary>
public interface IDbSession
{
    IDbConnection Connection { get; }
    IDbTransaction? Transaction { get; }
    Task<T> InTransactionAsync<T>(Func<Task<T>> work, IsolationLevel isolation = IsolationLevel.ReadCommitted, CancellationToken ct = default);
    Task InTransactionAsync(Func<Task> work, IsolationLevel isolation = IsolationLevel.ReadCommitted, CancellationToken ct = default);
}

public interface IClock
{
    DateTime UtcNow { get; }
    DateOnly Today { get; }
}

public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string password, string hash);
}

public sealed record AccessToken(string Token, DateTime ExpiresAt);

public interface ITokenService
{
    AccessToken CreateAccessToken(long userId, long tenantId, string userName, bool isTenantAdmin, Guid securityStamp, Guid? sessionId = null);
    /// <summary>Returns (plain token for the client, SHA-256 hash for storage).</summary>
    (string Plain, string Hash) CreateRefreshToken();
    string HashRefreshToken(string plain);
}

public sealed record StoredFile(string StorageKey, long Size, string Sha256);

public interface IFileStorage
{
    Task<StoredFile> SaveAsync(long tenantId, Stream content, string extension, CancellationToken ct);
    Task<Stream> OpenReadAsync(string storageKey, CancellationToken ct);
}

/// <summary>Effective project data scope for one permission.</summary>
public sealed record ProjectScope(bool All, IReadOnlyList<long> CompanyIds, IReadOnlyList<long> BranchIds, IReadOnlyList<long> ProjectIds, bool AssignedProjects, bool Own)
{
    public static readonly ProjectScope Everything = new(true, [], [], [], false, false);
    public bool IsEmpty => !All && CompanyIds.Count == 0 && BranchIds.Count == 0 && ProjectIds.Count == 0 && !AssignedProjects && !Own;
    /// <summary>Every project of the company: a tenant-wide grant, or a COMPANY grant on it. What company-level records (no project) need.</summary>
    public bool CoversCompany(long companyId) => All || CompanyIds.Contains(companyId);
}

public interface IAuthorizationService
{
    Task<IReadOnlySet<string>> GetPermissionsAsync(CancellationToken ct = default);
    Task<bool> HasPermissionAsync(string permission, CancellationToken ct = default);
    Task EnsurePermissionAsync(string permission, CancellationToken ct = default);
    Task<ProjectScope> GetProjectScopeAsync(string permission, CancellationToken ct = default);
    /// <summary>Throws NotFound when the project is outside the caller's scope for this permission (no existence leak).</summary>
    Task EnsureProjectAccessAsync(long projectId, string permission, CancellationToken ct = default);
    void InvalidateTenantCache(long tenantId);
}

public interface IAuditService
{
    Task WriteAsync(string action, string entityName, long? entityId, object? before, object? after, CancellationToken ct = default);
}

public interface INumberingService
{
    /// <summary>Allocates the next document number for the current company, e.g. PRJ-2026-00001. Must run inside a transaction.</summary>
    Task<string> NextAsync(string sequenceCode, string prefix, CancellationToken ct = default);

    /// <summary>
    /// A B-04: like <see cref="NextAsync(string, string, CancellationToken)"/>, but numbered in the year of the document date (a voucher dated
    /// 30/12/2026 entered on 02/01/2027 gets "…-2026-…" from the 2026 counter). Must run inside a transaction.
    /// </summary>
    Task<string> NextAsync(string sequenceCode, string prefix, DateOnly documentDate, CancellationToken ct = default);

    /// <summary>
    /// Moves this year's counter of the current company up to at least <paramref name="value"/> (never down), so the next number is above it.
    /// For codes unique across the tenant while counters are per company. Must run inside a transaction.
    /// </summary>
    Task EnsureAtLeastAsync(string sequenceCode, string prefix, long value, CancellationToken ct = default);
}

public interface INotificationService
{
    Task NotifyAsync(long tenantId, IEnumerable<long> userIds, string category, string title, string? body, string? entityName, long? entityId, CancellationToken ct = default);
    /// <summary>
    /// Like <see cref="NotifyAsync"/>, but at most once per (user, <paramref name="dedupKey"/>): a retried request or a re-run reminder job
    /// does not notify twice (V084, unique index). Returns how many notifications were actually created.
    /// </summary>
    Task<int> NotifyOnceAsync(long tenantId, IEnumerable<long> userIds, string dedupKey, string category, string title, string? body, string? entityName,
        long? entityId, CancellationToken ct = default);

    /// <summary>
    /// V095: queues a Web Push message (core.OutboxMessage channel PUSH) for each user who has at least one active registered device
    /// (core.PushSubscription); users without a device are skipped. <paramref name="url"/> is an in-app path opened when the notification is clicked.
    /// The message is end-to-end encrypted for each device by the push dispatcher.
    /// </summary>
    Task PushAsync(long tenantId, IEnumerable<long> userIds, string title, string? body, string url, CancellationToken ct = default);

    /// <summary>
    /// V095: queues a plain-text e-mail (core.OutboxMessage channel EMAIL) to each active user with an address. With
    /// <paramref name="onlyIfOptedIn"/> only users who turned on "e-mail me about approvals" (core.UserPreference notify.channels) receive it.
    /// Never put passwords, codes, tokens or links that grant access in the body: outbox bodies are stored in clear.
    /// </summary>
    Task EmailAsync(long tenantId, IEnumerable<long> userIds, string subject, string body, bool onlyIfOptedIn, CancellationToken ct = default);
}

/// <summary>
/// Scoped marker used by background jobs that must run application services for a tenant without a signed-in user
/// (e.g. the scheduled HrOnline sync). While active, <see cref="ICurrentUser"/> reports that tenant/company and UserId 0,
/// so permission checks fail closed and audit rows are written as "system".
/// </summary>
public sealed class SystemActor
{
    public bool Active { get; private set; }
    public long TenantId { get; private set; }
    public long CompanyId { get; private set; }
    /// <summary>Set when an AI agent acts under its own identity (core.AppUser of type SYSTEM); 0 for the anonymous system actor.</summary>
    public long UserId { get; private set; }

    public void ActFor(long tenantId, long companyId)
    {
        if (Active) throw new InvalidOperationException("SystemActor is already active in this scope.");
        (Active, TenantId, CompanyId) = (true, tenantId, companyId);
    }

    /// <summary>
    /// Runs the scope as an agent identity: <see cref="ICurrentUser"/> reports that user as authenticated (never tenant admin), so RBAC and
    /// data scope apply exactly as for a person holding the same role assignments.
    /// </summary>
    public void ActAs(long tenantId, long companyId, long agentUserId)
    {
        if (agentUserId <= 0) throw new ArgumentOutOfRangeException(nameof(agentUserId));
        ActFor(tenantId, companyId);
        UserId = agentUserId;
    }

    /// <summary>Tenant-admin flag of the person a background export runs as (read from core.AppUser at run time); never set for agents.</summary>
    public bool IsTenantAdmin { get; private set; }

    /// <summary>
    /// Runs the scope as a real person – used only by the report export worker to produce a file FOR that person: rights, data scope and the
    /// tenant-admin flag are those stored for the user now, exactly as if they opened the report themselves.
    /// </summary>
    public void ActAsRecipient(long tenantId, long companyId, long userId, bool isTenantAdmin)
    {
        ActAs(tenantId, companyId, userId);
        IsTenantAdmin = isTenantAdmin;
    }
}

/// <summary>
/// Business event bus (transactional outbox, table ai.BusinessEvent). Modules publish facts ("PurchaseRequest.Submitted"); the AI OS decides
/// which agents react. Publishing inside a service transaction means a rollback also discards the event. The idempotency key makes a repeated
/// publish (retry, scanner re-run) a no-op.
/// </summary>
public interface IBusinessEvents
{
    Task PublishAsync(string eventType, string entityType, long? entityId, object payload, long? projectId = null, string? idempotencyKey = null,
        CancellationToken ct = default);
}
