using Conbase.Application.BusinessConfig;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

/// <summary>
/// Đợt 5 – Cấu hình doanh nghiệp (docs/conbase-audit/05_ENTERPRISE_BUSINESS_CONFIGURATION.md §6). Permission core.config.manage is checked in the
/// service for every action except menu-state (any signed-in user: the menu hides switched-off modules). Tenant and company come from the identity.
/// </summary>
[Route("api/business-config")]
public sealed class BusinessConfigController(BusinessConfigService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<BusinessConfigOverview>>> Get() => Ok(await svc.GetAsync());
    [HttpGet("catalog")] public async Task<ActionResult<ApiResponse<BusinessConfigCatalog>>> Catalog() => Ok(await svc.CatalogAsync());
    [HttpPost("preview")] public async Task<ActionResult<ApiResponse<PackPlan>>> Preview(PackInput input) => Ok(await svc.PreviewAsync(input));
    [HttpPost("apply")] public async Task<ActionResult<ApiResponse<PackPlan>>> Apply(PackInput input) => Ok(await svc.ApplyAsync(input));
    [HttpPut("models")] public async Task<ActionResult<ApiResponse<IReadOnlyList<string>>>> SetModels(ModelsInput input) => Ok(await svc.SetModelsAsync(input));

    [HttpGet("modules")] public async Task<ActionResult<ApiResponse<IReadOnlyList<ModuleStateDto>>>> Modules() => Ok(await svc.ModulesAsync());
    [HttpPut("modules/{key}")]
    public async Task<ActionResult<ApiResponse<ModuleStateDto>>> SetModule(string key, ModuleToggleInput input) => Ok(await svc.SetModuleAsync(key, input));
    [HttpDelete("modules/{key}/company-override")]
    public async Task<ActionResult<ApiResponse<ModuleStateDto>>> ClearOverride(string key) => Ok(await svc.ClearCompanyOverrideAsync(key));
    [HttpGet("menu-state")] public async Task<ActionResult<ApiResponse<ModuleMenuState>>> MenuState() => Ok(await svc.MenuStateAsync());

    [HttpGet("role-templates")] public async Task<ActionResult<ApiResponse<IReadOnlyList<RoleTemplateDto>>>> RoleTemplates() => Ok(await svc.RoleTemplatesAsync());
    [HttpPost("role-templates/{code}/create-role")]
    public async Task<ActionResult<ApiResponse<RoleTemplateDto>>> CreateRole(string code) => Created(await svc.CreateRoleFromTemplateAsync(code));
}
