using Conbase.Application.Estimates;
using Conbase.Application.Sales;
using Conbase.Shared;
using Conbase.Api.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Sec = Conbase.Application.Security;

namespace Conbase.Api.Controllers;

[Route("api/crm")]
public sealed class CrmController(CrmService svc) : ApiControllerBase
{
    [HttpGet("opportunities")] public async Task<ActionResult<ApiResponse<PagedResult<OpportunityListItem>>>> List([FromQuery] OpportunityQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("pipeline")] public async Task<ActionResult<ApiResponse<IReadOnlyList<PipelineStage>>>> Pipeline() => Ok(await svc.PipelineAsync());
    [HttpGet("opportunities/{id:long}")] public async Task<ActionResult<ApiResponse<OpportunityDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost("opportunities")] public async Task<ActionResult<ApiResponse<OpportunityDetail>>> Create(OpportunityInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("opportunities/{id:long}")] public async Task<ActionResult<ApiResponse<OpportunityDetail>>> Update(long id, OpportunityInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("opportunities/{id:long}/stage")] public async Task<ActionResult<ApiResponse<OpportunityDetail>>> Stage(long id, StageInput input) => Ok(await svc.ChangeStageAsync(id, input));
    [HttpGet("activities")] public async Task<ActionResult<ApiResponse<PagedResult<ActivityDto>>>> Activities([FromQuery] ActivityQuery q) => Ok(await svc.ListActivitiesAsync(q));
    [HttpPost("activities")] public async Task<ActionResult<ApiResponse<ActivityDto>>> CreateActivity(ActivityInput input) => Created(await svc.CreateActivityAsync(input));
    [HttpPost("activities/{id:long}/complete")] public async Task<ActionResult<ApiResponse<ActivityDto>>> Complete(long id, CompleteActivityInput input) => Ok(await svc.CompleteActivityAsync(id, input));
}

[Route("api/tenders")]
public sealed class TendersController(TenderService svc, TenderResultService results, Conbase.Application.Contracts.GuaranteeService guarantees) : ApiControllerBase
{
    /// <summary>Records a bid bond for the package (listed in /api/guarantees?tenderPackageId=…).</summary>
    [HttpPost("{id:long}/bid-bonds")] public async Task<ActionResult<ApiResponse<Conbase.Application.Contracts.GuaranteeDetail>>> AddBidBond(long id,
        Conbase.Application.Contracts.BidBondInput input) => Created(await guarantees.AddBidBondAsync(id, input));
    [HttpGet("results")] public async Task<ActionResult<ApiResponse<TenderResultsReport>>> Results([FromQuery] TenderResultQuery q) => Ok(await results.ReportAsync(q));
    [HttpGet("{id:long}/history")] public async Task<ActionResult<ApiResponse<IReadOnlyList<TenderHistoryDto>>>> History(long id) => Ok(await results.HistoryAsync(id));
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<TenderListItem>>>> List([FromQuery] TenderQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<TenderDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<TenderDetail>>> Create(TenderInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<TenderDetail>>> Update(long id, TenderInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/tasks")] public async Task<ActionResult<ApiResponse<TenderDetail>>> AddTask(long id, TenderTaskInput input) => Ok(await svc.AddTaskAsync(id, input));
    [HttpPost("{id:long}/tasks/{taskId:long}/status")] public async Task<ActionResult<ApiResponse<TenderDetail>>> TaskStatus(long id, long taskId, TenderTaskStatusInput input) => Ok(await svc.SetTaskStatusAsync(id, taskId, input));
    [HttpDelete("{id:long}/tasks/{taskId:long}")] public async Task<ActionResult<ApiResponse<TenderDetail>>> RemoveTask(long id, long taskId) => Ok(await svc.RemoveTaskAsync(id, taskId));
    [HttpPost("{id:long}/price-revisions")] public async Task<ActionResult<ApiResponse<TenderDetail>>> SubmitPrice(long id, PriceRevisionInput input) => Ok(await svc.SubmitPriceAsync(id, input));
    [HttpPost("{id:long}/submit")] public async Task<ActionResult<ApiResponse<TenderDetail>>> SubmitBid(long id) => Ok(await svc.SubmitBidAsync(id));
    [HttpPost("{id:long}/opened")] public async Task<ActionResult<ApiResponse<TenderDetail>>> Opened(long id) => Ok(await svc.RecordOpeningAsync(id));
    [HttpPost("{id:long}/result")] public async Task<ActionResult<ApiResponse<TenderDetail>>> Result(long id, TenderResultInput input) => Ok(await svc.RecordResultAsync(id, input));
    [HttpPost("{id:long}/project")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Projects.ProjectDetail>>> CreateProject(long id, Conbase.Application.Projects.ProjectInput input) =>
        Created(await svc.CreateProjectAsync(id, input));
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<TenderDetail>>> Cancel(long id, Conbase.Application.Rfqs.ReasonInput input) => Ok(await svc.CancelAsync(id, input.Reason));
    [HttpPost("{id:long}/competitors")] public async Task<ActionResult<ApiResponse<TenderDetail>>> AddCompetitor(long id, CompetitorInput input) => Ok(await svc.AddCompetitorAsync(id, input));
    [HttpDelete("{id:long}/competitors/{competitorId:long}")] public async Task<ActionResult<ApiResponse<TenderDetail>>> RemoveCompetitor(long id, long competitorId) => Ok(await svc.RemoveCompetitorAsync(id, competitorId));
}

[Route("api/boqs")]
public sealed class BoqsController(EstimateService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<BoqListItem>>>> List([FromQuery] BoqQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<BoqDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<BoqDetail>>> Create(BoqInput input) => Created(await svc.CreateAsync(input));
    [HttpPost("{id:long}/items")] public async Task<ActionResult<ApiResponse<BoqDetail>>> AddItem(long id, BoqItemInput input) => Ok(await svc.AddItemAsync(id, input));
    [HttpPut("{id:long}/items/{itemId:long}")] public async Task<ActionResult<ApiResponse<BoqDetail>>> UpdateItem(long id, long itemId, BoqItemInput input) => Ok(await svc.UpdateItemAsync(id, itemId, input));
    [HttpDelete("{id:long}/items/{itemId:long}")] public async Task<ActionResult<ApiResponse<BoqDetail>>> RemoveItem(long id, long itemId) => Ok(await svc.RemoveItemAsync(id, itemId));
    [HttpPost("{id:long}/lock")] public async Task<ActionResult<ApiResponse<BoqDetail>>> Lock(long id) => Ok(await svc.LockAsync(id));
    [HttpPost("{id:long}/versions")] public async Task<ActionResult<ApiResponse<BoqDetail>>> NewVersion(long id, [FromBody] NewVersionInput? input) => Ok(await svc.NewVersionAsync(id, input?.BoqType, input?.RevisionNote));
    [HttpGet("cost-codes")] public async Task<ActionResult<ApiResponse<IReadOnlyList<CostCodeDto>>>> CostCodes() => Ok(await svc.CostCodesAsync());
    [HttpPost("cost-codes")] public async Task<ActionResult<ApiResponse<CostCodeDto>>> CreateCostCode(CostCodeInput input) => Created(await svc.CreateCostCodeAsync(input));
    [HttpPut("cost-codes/{codeId:long}")] public async Task<ActionResult<ApiResponse<CostCodeDto>>> UpdateCostCode(long codeId, CostCodeInput input) => Ok(await svc.UpdateCostCodeAsync(codeId, input));
    [HttpPost("cost-codes/{codeId:long}/active")] public async Task<ActionResult<ApiResponse<IReadOnlyList<CostCodeDto>>>> SetCostCodeActive(long codeId, CostCodeActiveInput input) => Ok(await svc.SetCostCodeActiveAsync(codeId, input.IsActive));
    [HttpDelete("cost-codes/{codeId:long}")] public async Task<ActionResult<ApiResponse<bool>>> DeleteCostCode(long codeId) { await svc.DeleteCostCodeAsync(codeId); return Ok(true); }
    [HttpPost("cost-codes/defaults")] public async Task<ActionResult<ApiResponse<CostCodeDefaultsResult>>> LoadDefaultCostCodes() => Ok(await svc.LoadDefaultCostCodesAsync());

    public sealed record NewVersionInput(string? BoqType, string? RevisionNote = null);
}

[Route("api/estimates")]
public sealed class EstimatesController(EstimateService svc, EstimateReportService reports, EstimateReviewService review) : ApiControllerBase
{
    [HttpGet("{id:long}/report")] public async Task<ActionResult<ApiResponse<EstimateReport>>> Report(long id) => Ok(await reports.ReportAsync(id));
    /// <summary>Resources of the estimate: type MATERIAL | LABOR | EQUIPMENT | FUEL | SUPPLY | OTHER, groupBy all | section, uom=base to convert.</summary>
    [HttpGet("{id:long}/resources")]
    public async Task<ActionResult<ApiResponse<ResourceSummary>>> Resources(long id, [FromQuery] string? type, [FromQuery] string? groupBy, [FromQuery] string? uom) =>
        Ok(await reports.ResourcesAsync(id, type, groupBy, uom == "base"));
    [HttpGet("{id:long}/exports")] public async Task<ActionResult<ApiResponse<IReadOnlyList<EstimateExportDto>>>> Exports(long id) => Ok(await reports.ExportsAsync(id));
    /// <summary>Excel / PDF made on the server from the estimate's snapshot (format xlsx | pdf; report FULL | SUMMARY | DETAIL | RESOURCES).</summary>
    [HttpGet("{id:long}/export")]
    public async Task<ExportActionResult> Export(long id, [FromQuery] string? format, [FromQuery] string? report)
    {
        var f = await reports.ExportAsync(id, format, report); // the service runs the Export Security Pipeline after its checks
        Response.Headers["X-Content-SHA256"] = f.Sha256;
        return this.SendExport(f.Result);
    }

    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<EstimateDto>>> Get(long id) => Ok(await svc.GetEstimateDtoAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<EstimateDto>>> Create(EstimateInput input) => Created(await svc.CreateEstimateAsync(input));
    /// <summary>Submits the estimate to the COST_ESTIMATE approval workflow (decided in the approval inbox).</summary>
    [HttpPost("{id:long}/submit")]
    public async Task<ActionResult<ApiResponse<EstimateDto>>> Submit(long id, [FromBody] EstimateSubmitInput? input) =>
        Ok(await review.SubmitEstimateAsync(id, input ?? new EstimateSubmitInput(null)));
    [HttpGet("{id:long}/cost-lines")] public async Task<ActionResult<ApiResponse<EstimateCostSummary>>> CostLines(long id) => Ok(await svc.CostSummaryAsync(id));
    [HttpGet("{id:long}/compare/{otherId:long}")]
    public async Task<ActionResult<ApiResponse<EstimateCompareResult>>> Compare(long id, long otherId) => Ok(await svc.CompareEstimatesAsync(id, otherId));
}
