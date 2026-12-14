using System.Security.Claims;
using Conbase.Application.Abstractions;
using Conbase.Infrastructure.Security;

namespace Conbase.Api.Infrastructure;

public sealed class HttpCurrentUser(IHttpContextAccessor accessor, SystemActor system) : ICurrentUser
{
    private ClaimsPrincipal? User => system.Active ? null : accessor.HttpContext?.User;

    public bool IsAuthenticated => system.Active ? system.UserId > 0 : User?.Identity?.IsAuthenticated == true;
    public long UserId => system.Active ? system.UserId : Claim(ConbaseClaims.UserId);
    public long TenantId => system.Active ? system.TenantId : Claim(ConbaseClaims.TenantId);
    public bool IsTenantAdmin => system.Active ? system.IsTenantAdmin : User?.FindFirstValue(ConbaseClaims.TenantAdmin) == "1";
    public long CompanyId => system.Active ? system.CompanyId : accessor.HttpContext?.Items[CompanyContextMiddleware.ItemKey] is long c ? c : 0;
    public string? IpAddress => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
    public string? CorrelationId => accessor.HttpContext?.TraceIdentifier;
    public Guid? SessionId => !system.Active && Guid.TryParseExact(User?.FindFirstValue(ConbaseClaims.SessionId), "N", out var sid) ? sid : null;

    private long Claim(string type) => long.TryParse(User?.FindFirstValue(type), out var v) ? v : 0;
}
