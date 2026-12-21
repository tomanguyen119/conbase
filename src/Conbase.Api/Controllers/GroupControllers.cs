using Conbase.Application.BusinessConfig;
using Conbase.Application.CustomFields;
using Conbase.Application.Group;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

/// <summary>
/// Đợt 7 – hợp nhất số liệu tập đoàn, chỉ đọc (BAD-015). The companies in view are resolved from the identity (core.UserCompany + grp.consolidation.view
/// per company); <c>companyIds</c> only narrows that set. Module: reporting.
/// </summary>
[Route("api/group")]
public sealed class GroupController(GroupService svc) : ApiControllerBase
{
    [HttpGet("companies")] public async Task<ActionResult<ApiResponse<IReadOnlyList<GroupCompanyDto>>>> Companies() => Ok(await svc.CompaniesAsync());
    [HttpGet("summary")] public async Task<ActionResult<ApiResponse<GroupSummary>>> Summary([FromQuery] GroupQuery q) => Ok(await svc.SummaryAsync(q));
    [HttpGet("projects")] public async Task<ActionResult<ApiResponse<GroupProjects>>> Projects([FromQuery] GroupQuery q) => Ok(await svc.ProjectsAsync(q));
    [HttpGet("intercompany-partners")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<IntercompanyPartnerDto>>>> IntercompanyPartners() => Ok(await svc.IntercompanyPartnersAsync());
    [HttpPut("intercompany-partners/{partnerId:long}")]
    public async Task<ActionResult<ApiResponse<IntercompanyPartnerDto>>> Link(long partnerId, IntercompanyLinkInput input) => Ok(await svc.LinkAsync(partnerId, input));
}

/// <summary>Đợt 7 – trường tùy biến: definitions (core.customfield.manage) and typed values (permission of the source document). Module: admin (core).</summary>
[Route("api/custom-fields")]
public sealed class CustomFieldsController(CustomFieldService svc) : ApiControllerBase
{
    [HttpGet("entity-types")]
    public ActionResult<ApiResponse<IReadOnlyList<CustomFieldEntity>>> EntityTypes() => Ok(CustomFieldCatalog.Entities);
    [HttpGet("lookup-types")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CustomFieldLookupType>>>> LookupTypes() => Ok(await svc.LookupTypesAsync());
    [HttpGet("definitions")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CustomFieldDefinitionDto>>>> Definitions([FromQuery] string? entityType, [FromQuery] bool includeInactive = false) =>
        Ok(await svc.DefinitionsAsync(entityType, includeInactive));
    [HttpPost("definitions")]
    public async Task<ActionResult<ApiResponse<CustomFieldDefinitionDto>>> Create(CustomFieldDefinitionInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("definitions/{id:long}")]
    public async Task<ActionResult<ApiResponse<CustomFieldDefinitionDto>>> Update(long id, CustomFieldDefinitionUpdate input) => Ok(await svc.UpdateAsync(id, input));
    [HttpDelete("definitions/{id:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> Delete(long id) { await svc.DeleteAsync(id); return Ok(true); }
    [HttpGet("definitions/{id:long}/options")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CustomFieldLookupValue>>>> Options(long id) => Ok(await svc.LookupOptionsAsync(id));
    [HttpGet("values/{entityType}/{entityId:long}")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CustomFieldValueDto>>>> Values(string entityType, long entityId) => Ok(await svc.ValuesAsync(entityType, entityId));
    [HttpPut("values/{entityType}/{entityId:long}")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CustomFieldValueDto>>>> SaveValues(string entityType, long entityId, CustomFieldValuesInput input) =>
        Ok(await svc.SaveValuesAsync(entityType, entityId, input));
}

/// <summary>Đợt 7 (BAD-014) – tenant display labels of statuses: read by any signed-in user, changed with core.config.manage. Codes never change. Module: admin.</summary>
[Route("api/status-labels")]
public sealed class StatusLabelsController(StatusLabelService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<IReadOnlyList<StatusLabelDto>>>> Labels() => Ok(await svc.LabelsAsync());
    [HttpGet("catalog")] public async Task<ActionResult<ApiResponse<StatusLabelCatalogDto>>> Catalog() => Ok(await svc.CatalogAsync());
    [HttpPut] public async Task<ActionResult<ApiResponse<IReadOnlyList<StatusLabelDto>>>> Set(StatusLabelInput input) => Ok(await svc.SetAsync(input));
}
