using Conbase.Application.Abstractions;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

/// <summary>core.IdempotencyKey (V107): one row per tenant, scope and key; unique index UX_core_IdempotencyKey.</summary>
public sealed class IdempotencyRepository(IDbSession db) : RepositoryBase(db), IIdempotencyRepository
{
    private const string Cols = "Id, CompanyId, CreatedBy, RequestHash, ResultId";

    public Task<IdempotencyRecord?> FindAsync(long tenantId, string scope, string key) =>
        FirstAsync<IdempotencyRecord?>($"SELECT {Cols} FROM core.IdempotencyKey WHERE TenantId = @tenantId AND Scope = @scope AND IdemKey = @key",
            new { tenantId, scope, key });

    // UPDLOCK + HOLDLOCK: a concurrent request with the same key blocks on the key range until the first transaction ends (no duplicate-key error)
    public Task<IdempotencyRecord?> ClaimAsync(long tenantId, long companyId, string scope, string key, string requestHash, long userId) =>
        FirstAsync<IdempotencyRecord?>($"""
            DECLARE @inserted int;
            INSERT core.IdempotencyKey(TenantId, CompanyId, Scope, IdemKey, RequestHash, CreatedBy)
            SELECT @tenantId, @companyId, @scope, @key, @requestHash, @userId
            WHERE NOT EXISTS (SELECT 1 FROM core.IdempotencyKey WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @tenantId AND Scope = @scope AND IdemKey = @key);
            SET @inserted = @@ROWCOUNT;
            SELECT {Cols} FROM core.IdempotencyKey WHERE TenantId = @tenantId AND Scope = @scope AND IdemKey = @key AND @inserted = 0;
            """, new { tenantId, companyId, scope, key, requestHash, userId });

    public Task CompleteAsync(long tenantId, string scope, string key, long resultId) =>
        ExecAsync("UPDATE core.IdempotencyKey SET ResultId = @resultId WHERE TenantId = @tenantId AND Scope = @scope AND IdemKey = @key",
            new { tenantId, scope, key, resultId });
}
