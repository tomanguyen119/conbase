using System.Collections.Concurrent;
using Conbase.Application.Abstractions;
using Conbase.Infrastructure.Data;
using Conbase.Shared;
using Dapper;
using Microsoft.Extensions.Caching.Memory;

namespace Conbase.Infrastructure.Services;

/// <summary>SQL predicate + parameters enforcing project data scope. Alias <c>p</c> must be prj.Project.</summary>
public static class ScopeSql
{
    public const string ProjectPredicate = """
        (@ScopeAll = 1
         OR p.CompanyId IN @ScopeCompanyIds
         OR p.BranchId IN @ScopeBranchIds
         OR p.Id IN @ScopeProjectIds
         OR (@ScopeAssigned = 1 AND (p.ProjectManagerUserId = @ScopeUserId OR EXISTS (
                SELECT 1 FROM prj.ProjectMember m WHERE m.ProjectId = p.Id AND m.UserId = @ScopeUserId AND m.IsActive = 1)))
         OR (@ScopeOwn = 1 AND p.CreatedBy = @ScopeUserId))
        """;

    public static DynamicParameters Params(ProjectScope scope, long userId, object? extra = null)
    {
        var dp = new DynamicParameters(extra);
        dp.Add("ScopeAll", scope.All);
        dp.Add("ScopeCompanyIds", scope.CompanyIds);
        dp.Add("ScopeBranchIds", scope.BranchIds);
        dp.Add("ScopeProjectIds", scope.ProjectIds);
        dp.Add("ScopeAssigned", scope.AssignedProjects);
        dp.Add("ScopeOwn", scope.Own);
        dp.Add("ScopeUserId", userId);
        return dp;
    }
}

/// <summary>
/// Permission + data-scope resolution. Grants are loaded from DB (not trusted from the token) and cached briefly per user;
/// role changes bump a per-tenant version so caches are invalidated immediately.
/// Scope is computed PER PERMISSION: only role assignments whose role contains that permission contribute their scope.
/// </summary>
public sealed class AuthorizationService(IDbSession db, ICurrentUser me, IMemoryCache cache, IClock clock, Conbase.Application.Identity.IdentityOptions identity)
    : RepositoryBase(db), IAuthorizationService
{
    private static readonly ConcurrentDictionary<long, int> TenantVersions = new();

    private sealed record Grant(string PermissionCode, string ScopeType, long? CompanyId, long? BranchId, long? ProjectId);

    /// <remarks>Only INTERNAL users and AI agent identities (SYSTEM, which cannot sign in) receive role grants: supplier/subcontractor portal
    /// accounts never gain internal permissions. A locked agent identity (agent paused or retired) has no permission at all.</remarks>
    private async Task<IReadOnlyList<Grant>> GrantsAsync()
    {
        if (!me.IsAuthenticated) throw new UnauthorizedException();
        var version = TenantVersions.GetOrAdd(me.TenantId, 0);
        var key = $"grants:{me.TenantId}:{me.UserId}:{version}:{clock.Today:yyyyMMdd}";
        if (cache.TryGetValue(key, out IReadOnlyList<Grant>? cached) && cached is not null) return cached;
        var rows = (await QueryAsync<Grant>("""
            SELECT DISTINCT p.PermissionCode, a.ScopeType, a.CompanyId, a.BranchId, a.ProjectId
            FROM core.RoleAssignment a
            JOIN core.Role r ON r.Id = a.RoleId AND r.TenantId = @TenantId AND r.IsDeleted = 0
            JOIN core.RolePermission rp ON rp.RoleId = a.RoleId
            JOIN core.Permission p ON p.Id = rp.PermissionId
            JOIN core.AppUser u ON u.Id = @UserId AND u.TenantId = @TenantId AND u.IsDeleted = 0 AND u.Status = N'ACTIVE' AND u.IsLocked = 0 AND u.UserType IN (N'INTERNAL', N'SYSTEM')
            WHERE a.TenantId = @TenantId AND a.IsDeleted = 0
              AND (a.ValidFrom IS NULL OR a.ValidFrom <= @Today) AND (a.ValidTo IS NULL OR a.ValidTo >= @Today)
              AND (a.UserId = @UserId OR a.GroupId IN (SELECT gm.GroupId FROM core.UserGroupMember gm WHERE gm.UserId = @UserId))
            """, new { me.TenantId, me.UserId, Today = clock.Today })).ToList();
        cache.Set(key, (IReadOnlyList<Grant>)rows, TimeSpan.FromSeconds(Math.Clamp(identity.PermissionCacheSeconds, 5, 300)));
        return rows;
    }

    public async Task<IReadOnlySet<string>> GetPermissionsAsync(CancellationToken ct = default)
    {
        if (me.IsTenantAdmin)
            return (await QueryAsync<string>("SELECT PermissionCode FROM core.Permission")).ToHashSet();
        return (await GrantsAsync()).Select(g => g.PermissionCode).ToHashSet();
    }

    public async Task<bool> HasPermissionAsync(string permission, CancellationToken ct = default) =>
        me.IsTenantAdmin || (await GrantsAsync()).Any(g => g.PermissionCode == permission);

    public async Task EnsurePermissionAsync(string permission, CancellationToken ct = default)
    {
        if (!await HasPermissionAsync(permission, ct)) throw new ForbiddenException($"Bạn không có quyền '{permission}'.");
    }

    public async Task<ProjectScope> GetProjectScopeAsync(string permission, CancellationToken ct = default)
    {
        if (me.IsTenantAdmin) return ProjectScope.Everything;
        var grants = (await GrantsAsync()).Where(g => g.PermissionCode == permission).ToList();
        if (grants.Any(g => g.ScopeType == "TENANT")) return ProjectScope.Everything;
        return new ProjectScope(
            false,
            grants.Where(g => g.ScopeType == "COMPANY" && g.CompanyId is not null).Select(g => g.CompanyId!.Value).Distinct().ToList(),
            grants.Where(g => g.ScopeType == "BRANCH" && g.BranchId is not null).Select(g => g.BranchId!.Value).Distinct().ToList(),
            grants.Where(g => g.ScopeType == "PROJECT" && g.ProjectId is not null).Select(g => g.ProjectId!.Value).Distinct().ToList(),
            grants.Any(g => g.ScopeType is "ASSIGNED_PROJECTS" or "DEPARTMENT"),
            grants.Any(g => g.ScopeType == "OWN"));
    }

    public async Task EnsureProjectAccessAsync(long projectId, string permission, CancellationToken ct = default)
    {
        await EnsurePermissionAsync(permission, ct);
        var scope = await GetProjectScopeAsync(permission, ct);
        var ok = await ScalarAsync<int>($"""
            SELECT COUNT(*) FROM prj.Project p
            WHERE p.Id = @Id AND p.TenantId = @TenantId AND p.CompanyId = @CompanyId AND p.IsDeleted = 0 AND {ScopeSql.ProjectPredicate}
            """, ScopeSql.Params(scope, me.UserId, new { Id = projectId, me.TenantId, me.CompanyId }));
        if (ok == 0) throw new NotFoundException("Dự án", projectId);
    }

    public void InvalidateTenantCache(long tenantId) => TenantVersions.AddOrUpdate(tenantId, 1, (_, v) => v + 1);

    /// <summary>Version stamp other caches (e.g. company access) include in their keys so one invalidation clears them all.</summary>
    public static int TenantVersion(long tenantId) => TenantVersions.GetOrAdd(tenantId, 0);
}
