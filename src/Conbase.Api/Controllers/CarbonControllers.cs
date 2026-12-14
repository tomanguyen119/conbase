using Conbase.Application.Carbon;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

/// <summary>
/// S7 Sustainability &amp; Carbon: emission factors (entered with source, never pre-installed), project activity data, emissions, dashboards, rule-based
/// insights, material option comparison, targets and draft ESG reports. Permission, project scope, validation and the "missing factor is never zero"
/// rule are enforced in <see cref="CarbonService"/>.
/// </summary>
[Route("api")]
public sealed class CarbonController(CarbonService carbon) : ApiControllerBase
{
    [HttpGet("esg/catalog")]
    public async Task<ActionResult<ApiResponse<CatalogDto>>> Catalog() => Ok(await carbon.CatalogAsync());

    // ---- factors
    [HttpGet("esg/emission-factors")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<FactorDto>>>> Factors([FromQuery] string? activityType, [FromQuery] string? status,
        [FromQuery] string? search) => Ok(await carbon.FactorsAsync(activityType, status, search));

    [HttpGet("esg/emission-factors/{id:long}")]
    public async Task<ActionResult<ApiResponse<FactorDto>>> Factor(long id) => Ok(await carbon.FactorAsync(id));

    [HttpPost("esg/emission-factors")]
    public async Task<ActionResult<ApiResponse<FactorDto>>> CreateFactor(FactorInput input) => Created(await carbon.CreateFactorAsync(input));

    [HttpPost("esg/emission-factors/{id:long}/retire")]
    public async Task<ActionResult<ApiResponse<FactorDto>>> RetireFactor(long id, ReasonInput input) => Ok(await carbon.RetireFactorAsync(id, input));

    [HttpPost("esg/emission-factors/{id:long}/verify")]
    public async Task<ActionResult<ApiResponse<FactorDto>>> VerifyFactor(long id, VerifyInput input) => Ok(await carbon.VerifyFactorAsync(id, input));

    // ---- activities & emissions
    [HttpGet("projects/{projectId:long}/carbon-activities")]
    public async Task<ActionResult<ApiResponse<PagedResult<ActivityDto>>>> Activities(long projectId, [FromQuery] string? activityType, [FromQuery] byte? scope,
        [FromQuery] string? calcStatus, [FromQuery] string? sourceType, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to,
        [FromQuery] bool includeVoid = false, [FromQuery] int page = 1, [FromQuery] int pageSize = 50) =>
        Ok(await carbon.ActivitiesAsync(projectId, new ActivityQuery(activityType, scope, calcStatus, sourceType, from, to, includeVoid, page, pageSize)));

    [HttpPost("projects/{projectId:long}/carbon-activities")]
    public async Task<ActionResult<ApiResponse<ActivityDetail>>> CreateActivity(long projectId, ActivityInput input) =>
        Created(await carbon.CreateActivityAsync(projectId, input));

    [HttpGet("carbon-activities/{id:long}")]
    public async Task<ActionResult<ApiResponse<ActivityDetail>>> Activity(long id) => Ok(await carbon.ActivityAsync(id));

    [HttpPut("carbon-activities/{id:long}")]
    public async Task<ActionResult<ApiResponse<ActivityDetail>>> UpdateActivity(long id, ActivityInput input) => Ok(await carbon.UpdateActivityAsync(id, input));

    [HttpPost("carbon-activities/{id:long}/void")]
    public async Task<ActionResult<ApiResponse<ActivityDetail>>> VoidActivity(long id, ReasonInput input) => Ok(await carbon.VoidActivityAsync(id, input));

    [HttpPost("carbon-activities/{id:long}/verify")]
    public async Task<ActionResult<ApiResponse<ActivityDetail>>> VerifyActivity(long id, VerifyInput input) => Ok(await carbon.VerifyActivityAsync(id, input));

    /// <summary>Takes material (posted stock issues / returns) and equipment fuel (usage logs) of the project, then recalculates its records.</summary>
    [HttpPost("projects/{projectId:long}/carbon-sync")]
    public async Task<ActionResult<ApiResponse<SyncResult>>> Sync(long projectId) => Ok(await carbon.SyncProjectAsync(projectId));

    [HttpGet("projects/{projectId:long}/carbon-emissions")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<EmissionRecordDto>>>> Emissions(long projectId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to) =>
        Ok(await carbon.EmissionsAsync(projectId, from, to));

    [HttpGet("projects/{projectId:long}/sustainability-dashboard")]
    public async Task<ActionResult<ApiResponse<DashboardDto>>> ProjectDashboard(long projectId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to) =>
        Ok(await carbon.ProjectDashboardAsync(projectId, from, to));

    [HttpGet("esg/dashboard")]
    public async Task<ActionResult<ApiResponse<DashboardDto>>> Dashboard([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] long? projectId) =>
        Ok(await carbon.DashboardAsync(from, to, projectId));

    [HttpGet("esg/insights")]
    public async Task<ActionResult<ApiResponse<InsightDto>>> Insights([FromQuery] long? projectId) => Ok(await carbon.InsightsAsync(projectId));

    [HttpPost("esg/material-options")]
    public async Task<ActionResult<ApiResponse<MaterialOptionsResult>>> MaterialOptions(MaterialOptionsInput input) => Ok(await carbon.MaterialOptionsAsync(input));

    // ---- targets & reports
    [HttpGet("esg/targets")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<TargetDto>>>> Targets([FromQuery] long? projectId, [FromQuery] bool includeArchived = false) =>
        Ok(await carbon.TargetsAsync(projectId, includeArchived));

    [HttpPost("esg/targets")]
    public async Task<ActionResult<ApiResponse<TargetDto>>> CreateTarget(TargetInput input) => Created(await carbon.CreateTargetAsync(input));

    [HttpPost("esg/targets/{id:long}/archive")]
    public async Task<ActionResult<ApiResponse<TargetDto>>> ArchiveTarget(long id) => Ok(await carbon.ArchiveTargetAsync(id));

    [HttpGet("esg/reports")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ReportListItem>>>> Reports([FromQuery] long? projectId, [FromQuery] bool includeArchived = false) =>
        Ok(await carbon.ReportsAsync(projectId, includeArchived));

    [HttpGet("esg/reports/{id:long}")]
    public async Task<ActionResult<ApiResponse<ReportDto>>> Report(long id) => Ok(await carbon.ReportAsync(id));

    /// <summary>Creates a DRAFT ESG report (snapshot of figures, factors, assumptions and data gaps). It is never marked as audited or certified.</summary>
    [HttpPost("esg/reports")]
    public async Task<ActionResult<ApiResponse<ReportDto>>> CreateReport(ReportInput input) => Created(await carbon.CreateReportAsync(input));

    [HttpPost("esg/reports/{id:long}/archive")]
    public async Task<ActionResult<ApiResponse<ReportDto>>> ArchiveReport(long id) => Ok(await carbon.ArchiveReportAsync(id));

    // ---- equipment fuel type (needed to convert usage-log fuel into emissions)
    [HttpGet("esg/equipment")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<EquipmentFuelDto>>>> Equipment() => Ok(await carbon.EquipmentAsync());

    [HttpPut("esg/equipment/{id:long}/fuel-type")]
    public async Task<ActionResult<ApiResponse<EquipmentFuelDto>>> SetFuel(long id, EquipmentFuelInput input) => Ok(await carbon.SetEquipmentFuelAsync(id, input));
}
