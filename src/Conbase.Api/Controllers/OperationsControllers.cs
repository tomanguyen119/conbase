using Conbase.Application.Construction;
using Conbase.Application.Equipment;
using Conbase.Application.Rfqs;
using Conbase.Shared;
using Conbase.Api.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Sec = Conbase.Application.Security;

namespace Conbase.Api.Controllers;

/// <summary>Construction execution scoped to one project: WBS & progress, diaries, quality, safety, incidents.</summary>
[Route("api/projects/{projectId:long}")]
public sealed class ProjectOperationsController(ConstructionService svc) : ApiControllerBase
{
    [HttpGet("wbs")] public async Task<ActionResult<ApiResponse<ProjectProgress>>> Wbs(long projectId) => Ok(await svc.GetProgressAsync(projectId));
    [HttpPost("wbs")] public async Task<ActionResult<ApiResponse<ProjectProgress>>> CreateWbs(long projectId, WbsInput input) => Created(await svc.CreateWbsAsync(projectId, input));
    [HttpPut("wbs/{id:long}")] public async Task<ActionResult<ApiResponse<ProjectProgress>>> UpdateWbs(long projectId, long id, WbsInput input) => Ok(await svc.UpdateWbsAsync(projectId, id, input));
    [HttpDelete("wbs/{id:long}")] public async Task<ActionResult<ApiResponse<ProjectProgress>>> DeleteWbs(long projectId, long id) => Ok(await svc.DeleteWbsAsync(projectId, id));

    [HttpGet("progress")] public async Task<ActionResult<ApiResponse<PagedResult<ProgressEntryDto>>>> Progress(long projectId, [FromQuery] ProgressQuery q) => Ok(await svc.ListProgressAsync(projectId, q));
    [HttpPost("progress")] public async Task<ActionResult<ApiResponse<ProgressEntryDto>>> CreateProgress(long projectId, ProgressInput input) => Created(await svc.CreateProgressAsync(projectId, input));
    [HttpGet("progress-contracts")] public async Task<ActionResult<ApiResponse<IReadOnlyList<ProgressContractOption>>>> ProgressContracts(long projectId, [FromQuery] long boqItemId) => Ok(await svc.ProgressContractsAsync(projectId, boqItemId));

    [HttpGet("diaries")] public async Task<ActionResult<ApiResponse<PagedResult<DiaryListItem>>>> Diaries(long projectId, [FromQuery] ListQuery q) => Ok(await svc.ListDiariesAsync(projectId, q));
    [HttpPost("diaries")] public async Task<ActionResult<ApiResponse<DiaryDetail>>> CreateDiary(long projectId, DiaryInput input) => Created(await svc.CreateDiaryAsync(projectId, input));
    [HttpGet("diary-equipment")] public async Task<ActionResult<ApiResponse<IReadOnlyList<SiteEquipmentDto>>>> DiaryEquipment(long projectId, [FromQuery] DateOnly? date) => Ok(await svc.SiteEquipmentAsync(projectId, date));

    [HttpGet("inspections")] public async Task<ActionResult<ApiResponse<PagedResult<InspectionDto>>>> Inspections(long projectId, [FromQuery] OpsQuery q) => Ok(await svc.ListInspectionsAsync(projectId, q));
    [HttpPost("inspections")] public async Task<ActionResult<ApiResponse<InspectionDto>>> CreateInspection(long projectId, InspectionInput input) => Created(await svc.CreateInspectionAsync(projectId, input));
    [HttpGet("ncrs")] public async Task<ActionResult<ApiResponse<PagedResult<NcrDto>>>> Ncrs(long projectId, [FromQuery] OpsQuery q) => Ok(await svc.ListNcrsAsync(projectId, q));
    [HttpPost("ncrs")] public async Task<ActionResult<ApiResponse<NcrDto>>> CreateNcr(long projectId, NcrInput input) => Created(await svc.CreateNcrAsync(projectId, input));
    [HttpGet("safety")] public async Task<ActionResult<ApiResponse<PagedResult<SafetyDto>>>> Safety(long projectId, [FromQuery] OpsQuery q) => Ok(await svc.ListSafetyAsync(projectId, q));
    [HttpPost("safety")] public async Task<ActionResult<ApiResponse<SafetyDto>>> CreateSafety(long projectId, SafetyInput input) => Created(await svc.CreateSafetyAsync(projectId, input));
    [HttpGet("incidents")] public async Task<ActionResult<ApiResponse<PagedResult<IncidentDto>>>> Incidents(long projectId, [FromQuery] OpsQuery q) => Ok(await svc.ListIncidentsAsync(projectId, q));
    [HttpPost("incidents")] public async Task<ActionResult<ApiResponse<IncidentDto>>> ReportIncident(long projectId, IncidentInput input) => Created(await svc.ReportIncidentAsync(projectId, input));
}

[Route("api/progress-entries")]
public sealed class ProgressEntriesController(ConstructionService svc) : ApiControllerBase
{
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<ProgressEntryDto>>> Update(long id, ProgressInput input) => Ok(await svc.UpdateProgressAsync(id, input));
    [HttpPost("{id:long}/submit")] public async Task<ActionResult<ApiResponse<ProgressEntryDto>>> Submit(long id) => Ok(await svc.SubmitProgressAsync(id));
    [HttpPost("{id:long}/verify")] public async Task<ActionResult<ApiResponse<ProgressEntryDto>>> Verify(long id) => Ok(await svc.VerifyProgressAsync(id));
    [HttpPost("{id:long}/reject")] public async Task<ActionResult<ApiResponse<ProgressEntryDto>>> Reject(long id, ReasonInput input) => Ok(await svc.RejectProgressAsync(id, input));
    [HttpDelete("{id:long}")] public async Task<ActionResult<ApiResponse<object?>>> Delete(long id) { await svc.DeleteProgressAsync(id); return Ok<object?>(null); }
}

[Route("api/site-diaries")]
public sealed class SiteDiariesController(ConstructionService svc) : ApiControllerBase
{
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<DiaryDetail>>> Get(long id) => Ok(await svc.GetDiaryAsync(id));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<DiaryDetail>>> Update(long id, DiaryInput input) => Ok(await svc.UpdateDiaryAsync(id, input));
    [HttpPost("{id:long}/submit")] public async Task<ActionResult<ApiResponse<DiaryDetail>>> Submit(long id) => Ok(await svc.SubmitDiaryAsync(id));
    [HttpPost("{id:long}/confirm")] public async Task<ActionResult<ApiResponse<DiaryDetail>>> Confirm(long id) => Ok(await svc.ConfirmDiaryAsync(id));
    [HttpPost("{id:long}/return")] public async Task<ActionResult<ApiResponse<DiaryDetail>>> Return(long id, ReasonInput input) => Ok(await svc.ReturnDiaryAsync(id, input));
}

[Route("api")]
public sealed class QualitySafetyController(ConstructionService svc) : ApiControllerBase
{
    [HttpPost("inspections/{id:long}/complete")] public async Task<ActionResult<ApiResponse<InspectionDto>>> Complete(long id, InspectionResultInput input) => Ok(await svc.CompleteInspectionAsync(id, input));
    [HttpPost("ncrs/{id:long}/status")] public async Task<ActionResult<ApiResponse<NcrDto>>> NcrStatus(long id, StatusInput input) => Ok(await svc.SetNcrStatusAsync(id, input));
    [HttpPost("safety-records/{id:long}/close")] public async Task<ActionResult<ApiResponse<SafetyDto>>> CloseSafety(long id, CloseSafetyInput input) => Ok(await svc.CloseSafetyAsync(id, input));
    [HttpPost("incidents/{id:long}/status")] public async Task<ActionResult<ApiResponse<IncidentDto>>> IncidentStatus(long id, IncidentStatusInput input) => Ok(await svc.SetIncidentStatusAsync(id, input));
}

[Route("api/asset-counts")]
public sealed class AssetCountsController(AssetCountService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<AssetCountListItem>>>> List([FromQuery] AssetCountQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<AssetCountDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<AssetCountDetail>>> Create(AssetCountInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}/lines/{lineId:long}")] public async Task<ActionResult<ApiResponse<AssetCountDetail>>> Line(long id, long lineId, AssetCountLineInput input) => Ok(await svc.UpdateLineAsync(id, lineId, input));
    [HttpPost("{id:long}/complete")] public async Task<ActionResult<ApiResponse<AssetCountDetail>>> Complete(long id, CompleteCountInput input) => Ok(await svc.CompleteAsync(id, input));
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<AssetCountDetail>>> Cancel(long id, Conbase.Application.Rfqs.ReasonInput input) => Ok(await svc.CancelAsync(id, input));
    [HttpPost("{id:long}/lines/{lineId:long}/resolve")] public async Task<ActionResult<ApiResponse<AssetCountDetail>>> Resolve(long id, long lineId, ResolveCountLineInput input) => Ok(await svc.ResolveLineAsync(id, lineId, input));
}

[Route("api/equipment-depreciation")]
public sealed class EquipmentDepreciationController(DepreciationService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<IReadOnlyList<DepreciationRunListItem>>>> List([FromQuery] int? year) => Ok(await svc.ListAsync(year));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<DepreciationRunDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpGet("periods")] public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.Admin.FiscalPeriodDto>>>> Periods() => Ok(await svc.PeriodsAsync());
    [HttpPost("preview")] public async Task<ActionResult<ApiResponse<DepreciationPreview>>> Preview(DepreciationRunInput input) => Ok(await svc.PreviewAsync(input));
    [HttpPost] public async Task<ActionResult<ApiResponse<DepreciationRunDetail>>> Run(DepreciationRunInput input) => Created(await svc.RunAsync(input));
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<DepreciationRunDetail>>> Cancel(long id, Conbase.Application.Rfqs.ReasonInput input) => Ok(await svc.CancelAsync(id, input));
}

[Route("api/equipment")]
public sealed class EquipmentController(EquipmentService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<EquipmentListItem>>>> List([FromQuery] EquipmentQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<EquipmentDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<EquipmentDetail>>> Create(EquipmentInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<EquipmentDetail>>> Update(long id, EquipmentInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/condition")] public async Task<ActionResult<ApiResponse<EquipmentDetail>>> Condition(long id, ConditionInput input) => Ok(await svc.SetConditionAsync(id, input));
    [HttpPost("{id:long}/dispose")] public async Task<ActionResult<ApiResponse<EquipmentDetail>>> Dispose(long id, DisposeInput input) => Ok(await svc.DisposeAsync(id, input));
    [HttpGet("{id:long}/disposal")] public async Task<ActionResult<ApiResponse<DisposalPrintDto>>> Disposal(long id) => Ok(await svc.DisposalPrintAsync(id));
    [HttpPost("{id:long}/transfer")] public async Task<ActionResult<ApiResponse<EquipmentDetail>>> Transfer(long id, TransferInput input) => Ok(await svc.TransferAsync(id, input));
    [HttpPost("{id:long}/assign")] public async Task<ActionResult<ApiResponse<EquipmentDetail>>> Assign(long id, AssignInput input) => Ok(await svc.AssignAsync(id, input));
    [HttpPost("{id:long}/return")] public async Task<ActionResult<ApiResponse<EquipmentDetail>>> Return(long id, ReturnInput input) => Ok(await svc.ReturnAsync(id, input));
    [HttpPost("{id:long}/start-assignment")] public async Task<ActionResult<ApiResponse<EquipmentDetail>>> StartAssignment(long id) => Ok(await svc.StartPlannedAsync(id));
    [HttpPost("{id:long}/cancel-planned")] public async Task<ActionResult<ApiResponse<EquipmentDetail>>> CancelPlanned(long id) => Ok(await svc.CancelPlannedAsync(id));
    [HttpPost("{id:long}/charge-rate")] public async Task<ActionResult<ApiResponse<EquipmentDetail>>> ChargeRate(long id, ChargeRateInput input) => Ok(await svc.ChargeRateAsync(id, input));
    [HttpPost("{id:long}/usage")] public async Task<ActionResult<ApiResponse<EquipmentDetail>>> Usage(long id, UsageInput input) => Created(await svc.LogUsageAsync(id, input));
    [HttpPost("{id:long}/maintenance")] public async Task<ActionResult<ApiResponse<EquipmentDetail>>> Maintenance(long id, MaintenanceInput input) => Created(await svc.PlanMaintenanceAsync(id, input));
    [HttpPost("maintenance/{maintenanceId:long}/complete")] public async Task<ActionResult<ApiResponse<EquipmentDetail>>> CompleteMaintenance(long maintenanceId, CompleteMaintenanceInput input) => Ok(await svc.CompleteMaintenanceAsync(maintenanceId, input));
    [HttpPost("maintenance/{maintenanceId:long}/cancel")] public async Task<ActionResult<ApiResponse<EquipmentDetail>>> CancelMaintenance(long maintenanceId) => Ok(await svc.CancelMaintenanceAsync(maintenanceId));
    [HttpPost("{id:long}/costs")] public async Task<ActionResult<ApiResponse<EquipmentDetail>>> AddCost(long id, OperatingCostInput input) => Created(await svc.AddCostAsync(id, input));
    [HttpPost("costs/{costId:long}/reverse")] public async Task<ActionResult<ApiResponse<EquipmentDetail>>> ReverseCost(long costId, ReasonInput input) => Ok(await svc.ReverseCostAsync(costId, input));
}

/// <summary>V062 WBS Builder of a project: next code, move, stop / resume, copy, from BOQ, Excel, templates, versions (baselines).</summary>
[Route("api/projects/{projectId:long}/wbs")]
public sealed class WbsBuilderController(WbsBuilderService svc) : ApiControllerBase
{
    [HttpGet("next-code")] public async Task<ActionResult<ApiResponse<WbsNextCode>>> NextCode(long projectId, [FromQuery] long? parentId) => Ok(await svc.NextCodeAsync(projectId, parentId));
    [HttpPost("move")] public async Task<ActionResult<ApiResponse<ProjectProgress>>> Move(long projectId, WbsMoveInput input) => Ok(await svc.MoveAsync(projectId, input));
    [HttpPost("{id:long}/status")] public async Task<ActionResult<ApiResponse<ProjectProgress>>> Status(long projectId, long id, WbsStatusInput input) => Ok(await svc.SetStatusAsync(projectId, id, input.Status));
    [HttpPost("{id:long}/cost-bearing")] public async Task<ActionResult<ApiResponse<ProjectProgress>>> CostBearing(long projectId, long id, WbsCostBearingInput input) => Ok(await svc.SetCostBearingAsync(projectId, id, input));
    [HttpPost("copy")] public async Task<ActionResult<ApiResponse<WbsBuildResult>>> Copy(long projectId, WbsCopyInput input) => Ok(await svc.CopyAsync(projectId, input));
    [HttpPost("from-boq")] public async Task<ActionResult<ApiResponse<WbsBuildResult>>> FromBoq(long projectId, WbsFromBoqInput input) => Ok(await svc.FromBoqAsync(projectId, input));
    [HttpPost("save-template")] public async Task<ActionResult<ApiResponse<WbsTemplateDetail>>> SaveTemplate(long projectId, WbsTemplateInput input) => Created(await svc.SaveTemplateAsync(projectId, input));

    [HttpGet("export")]
    public async Task<ExportActionResult> Export(long projectId)
    {
        var rows = await svc.ExportRowsAsync(projectId); // project view permission + project scope
        var name = Excel.FileName("WBS");
        return await this.ExportAsync(new Sec.ExportRequest(Sec.ExportModules.Construction, Sec.ExportDocumentTypes.Wbs, Sec.ExportFormats.Xlsx, name,
            null, "prj.Project", projectId, projectId, RowCount: rows.Count), () => Task.FromResult(Excel.Build("WBS", WbsBuilderService.ExcelHeaders, rows, name)));
    }

    /// <summary>Checks (apply=false) or imports (apply=true) an Excel / CSV file with the export's columns. Nothing is written when a row has an error.</summary>
    [HttpPost("import")][RequestSizeLimit(10_000_000)]
    public async Task<ActionResult<ApiResponse<WbsImportResult>>> Import(long projectId, [FromForm] ImportForm form)
    {
        if (form.File is null || form.File.Length == 0) throw ValidationException.For("file", "Chọn tệp Excel.");
        await using var stream = form.File.OpenReadStream();
        return Ok(await svc.ImportAsync(projectId, stream, form.File.FileName, form.Apply));
    }

    [HttpGet("baselines")] public async Task<ActionResult<ApiResponse<IReadOnlyList<WbsBaselineDto>>>> Baselines(long projectId) => Ok(await svc.BaselinesAsync(projectId));
    [HttpPost("baselines")] public async Task<ActionResult<ApiResponse<WbsBaselineDto>>> CreateBaseline(long projectId, WbsBaselineInput input) => Created(await svc.CreateBaselineAsync(projectId, input));
    [HttpGet("baselines/{baselineId:long}/compare")] public async Task<ActionResult<ApiResponse<WbsCompareResult>>> Compare(long projectId, long baselineId) => Ok(await svc.CompareAsync(projectId, baselineId));

    public sealed class ImportForm
    {
        public IFormFile? File { get; set; }
        public bool Apply { get; set; }
    }
}

/// <summary>Company WBS templates (saved from a project, applied with POST /api/projects/{id}/wbs/copy).</summary>
[Route("api/wbs-templates")]
public sealed class WbsTemplatesController(WbsBuilderService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<IReadOnlyList<WbsTemplateDto>>>> List() => Ok(await svc.TemplatesAsync());
    [HttpGet("settings")] public async Task<ActionResult<ApiResponse<WbsSettingDto>>> Settings() => Ok(await svc.SettingAsync());
    [HttpPut("settings")] public async Task<ActionResult<ApiResponse<WbsSettingDto>>> SaveSettings(WbsSettingInput input) => Ok(await svc.SaveSettingAsync(input));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<WbsTemplateDetail>>> Get(long id) => Ok(await svc.TemplateAsync(id));
    [HttpDelete("{id:long}")] public async Task<ActionResult<ApiResponse<bool>>> Delete(long id) { await svc.DeleteTemplateAsync(id); return Ok(true); }
}
