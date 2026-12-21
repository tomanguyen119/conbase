using Conbase.Application.Abstractions;
using Conbase.Application.BusinessConfig;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Conbase.Api.Infrastructure;

/// <summary>
/// Đợt 5 – one server-side gate for switched-off modules (registered globally, never copied per controller). The action's controller is looked up
/// in <see cref="ModuleCatalog"/>; when its module is off for the caller's tenant / company every endpoint (read and write) answers
/// 403 MODULE_DISABLED before model binding, so nothing is read or changed. Core modules are never gated. Runs after authentication and
/// authorization (resource filter): anonymous endpoints and unauthenticated calls are left to their own checks.
/// </summary>
public sealed class ModuleGateFilter(ICurrentUser me, IModuleStateReader modules) : IAsyncResourceFilter
{
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        if (me.IsAuthenticated && me.TenantId > 0
            && context.ActionDescriptor is ControllerActionDescriptor action
            && ModuleCatalog.OfController(action.ControllerTypeInfo.Name) is { IsCore: false } module)
        {
            var snap = await modules.GetAsync(me.TenantId, me.CompanyId);
            if (!snap.IsEnabled(module)) throw new ModuleDisabledException(module);
        }
        await next();
    }
}
