using Conbase.Application.Abstractions;
using Conbase.Application.Auth;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Link → enterprise (core.TenantHost, V083). All tenants: the host is looked up before anyone is signed in.</summary>
public sealed class TenantSiteRepository(IDbSession db) : RepositoryBase(db), ITenantSiteRepository
{
    public Task<TenantSite?> ByHostAsync(string hostName) =>
        FirstAsync<TenantSite?>("""
            SELECT t.Id AS TenantId, t.TenantCode, t.TenantName, t.Status
            FROM core.TenantHost h JOIN core.Tenant t ON t.Id = h.TenantId
            WHERE h.HostName = @hostName AND h.IsActive = 1
            """, new { hostName });

    public Task<TenantSite?> ByCodeAsync(string tenantCode) =>
        FirstAsync<TenantSite?>("SELECT Id AS TenantId, TenantCode, TenantName, Status FROM core.Tenant WHERE TenantCode = @tenantCode", new { tenantCode });
}
