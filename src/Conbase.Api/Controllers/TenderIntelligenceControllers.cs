using Conbase.Application.Sales;
using Conbase.Application.Tenders;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

/// <summary>
/// S4 Tender Intelligence: reading tender documents with verifiable citations, the requirements checklist, Bid/No-Bid assessment (decided by a person),
/// pricing scenarios (proposed into the existing price-approval workflow) and BOQ analysis/import. Every action checks permission and company in the service.
/// </summary>
[Route("api")]
public sealed class TenderIntelligenceController(TenderReaderService reader, BidDecisionService bids, TenderPricingService pricing, BidFloorService floors)
    : ApiControllerBase
{
    // reading & requirements
    [HttpGet("tenders/{id:long}/intelligence")]
    public async Task<ActionResult<ApiResponse<TenderIntelDto>>> Get(long id) => Ok(await reader.GetAsync(id));
    [HttpGet("tender-analyses/{id:long}/pages/{pageNo:int}")]
    public async Task<ActionResult<ApiResponse<TenderPageDto>>> Page(long id, int pageNo) => Ok(await reader.PageAsync(id, pageNo));
    [HttpPost("tenders/{id:long}/analyses")]
    public async Task<ActionResult<ApiResponse<TenderAnalysisDto>>> Analyze(long id, TenderAnalyzeInput input, CancellationToken ct) =>
        Created(await reader.AnalyzeAsync(id, input, ct));
    [HttpPost("tenders/{id:long}/requirements")]
    public async Task<ActionResult<ApiResponse<RequirementDto>>> AddRequirement(long id, RequirementInput input) => Created(await reader.AddAsync(id, input));
    [HttpPost("tender-requirements/{id:long}/confirm")]
    public async Task<ActionResult<ApiResponse<RequirementDto>>> Confirm(long id, RequirementReviewInput input) => Ok(await reader.ConfirmAsync(id, input));
    [HttpPost("tender-requirements/{id:long}/reject")]
    public async Task<ActionResult<ApiResponse<RequirementDto>>> Reject(long id, TenderNoteInput input) => Ok(await reader.RejectAsync(id, input));
    [HttpPut("tender-requirements/{id:long}/compliance")]
    public async Task<ActionResult<ApiResponse<RequirementDto>>> Compliance(long id, ComplianceInput input) => Ok(await reader.SetComplianceAsync(id, input));

    // bid / no-bid
    [HttpGet("tender-criteria")]
    public async Task<ActionResult<ApiResponse<BidCriteriaDto>>> Criteria() => Ok(await bids.CriteriaAsync());
    [HttpPut("tender-criteria")]
    public async Task<ActionResult<ApiResponse<BidCriteriaDto>>> SaveCriteria(BidCriteriaInput input) => Ok(await bids.SaveCriteriaAsync(input));
    [HttpGet("tenders/{id:long}/bid-evaluations")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<BidEvaluationDto>>>> Evaluations(long id) => Ok(await bids.ListAsync(id));
    [HttpPost("tenders/{id:long}/bid-evaluations")]
    public async Task<ActionResult<ApiResponse<BidEvaluationDto>>> CreateEvaluation(long id) => Created(await bids.CreateAsync(id));
    [HttpPut("bid-evaluations/{id:long}")]
    public async Task<ActionResult<ApiResponse<BidEvaluationDto>>> Score(long id, BidScoresInput input) => Ok(await bids.ScoreAsync(id, input));
    [HttpPost("bid-evaluations/{id:long}/refresh-facts")]
    public async Task<ActionResult<ApiResponse<BidEvaluationDto>>> RefreshFacts(long id) => Ok(await bids.RefreshFactsAsync(id));
    [HttpPost("bid-evaluations/{id:long}/decide")]
    public async Task<ActionResult<ApiResponse<BidEvaluationDto>>> Decide(long id, BidDecisionInput input) => Ok(await bids.DecideAsync(id, input));

    // pricing
    [HttpGet("tenders/{id:long}/pricing")]
    public async Task<ActionResult<ApiResponse<TenderPricingDto>>> Pricing(long id) => Ok(await pricing.GetAsync(id));
    [HttpPost("tenders/{id:long}/pricing-scenarios")]
    public async Task<ActionResult<ApiResponse<PricingScenarioDto>>> CreateScenario(long id, PricingScenarioInput input) => Created(await pricing.CreateAsync(id, input));
    [HttpPut("pricing-scenarios/{id:long}")]
    public async Task<ActionResult<ApiResponse<PricingScenarioDto>>> UpdateScenario(long id, PricingScenarioInput input) => Ok(await pricing.UpdateAsync(id, input));
    [HttpPost("pricing-scenarios/{id:long}/archive")]
    public async Task<ActionResult<ApiResponse<PricingScenarioDto>>> Archive(long id, BidRowVersionInput input) => Ok(await pricing.SetStatusAsync(id, "ARCHIVED", input));
    [HttpPost("pricing-scenarios/{id:long}/restore")]
    public async Task<ActionResult<ApiResponse<PricingScenarioDto>>> Restore(long id, BidRowVersionInput input) => Ok(await pricing.SetStatusAsync(id, "ACTIVE", input));
    [HttpPost("pricing-scenarios/{id:long}/propose-price")]
    public async Task<ActionResult<ApiResponse<TenderDetail>>> Propose(long id, ProposePriceInput input) => Ok(await pricing.ProposeAsync(id, input));

    // internal bid floor (V079): requested by one person, approved by another with tnd.bidfloor.approve
    [HttpGet("tenders/{id:long}/bid-floor")]
    public async Task<ActionResult<ApiResponse<BidFloorOverview>>> BidFloor(long id) => Ok(await floors.GetAsync(id));
    [HttpPost("tenders/{id:long}/bid-floor")]
    public async Task<ActionResult<ApiResponse<BidFloorOverview>>> RequestFloor(long id, BidFloorInput input) => Ok(await floors.RequestFloorAsync(id, input));
    [HttpPost("tenders/{id:long}/bid-floor/exceptions")]
    public async Task<ActionResult<ApiResponse<BidFloorOverview>>> RequestException(long id, BidFloorInput input) => Ok(await floors.RequestExceptionAsync(id, input));
    [HttpPost("bid-floors/{id:long}/approve")]
    public async Task<ActionResult<ApiResponse<BidFloorOverview>>> ApproveFloor(long id, BidFloorDecisionInput input) => Ok(await floors.DecideAsync(id, true, input));
    [HttpPost("bid-floors/{id:long}/reject")]
    public async Task<ActionResult<ApiResponse<BidFloorOverview>>> RejectFloor(long id, BidFloorDecisionInput input) => Ok(await floors.DecideAsync(id, false, input));
    [HttpPost("bid-floors/{id:long}/cancel")]
    public async Task<ActionResult<ApiResponse<BidFloorOverview>>> CancelFloor(long id, BidFloorDecisionInput input) => Ok(await floors.CancelAsync(id, input));
}

/// <summary>S4 BOQ support: missing-data check, unit/price suggestions (never applied automatically) and reviewed file import.</summary>
[Route("api/boqs")]
public sealed class BoqIntelligenceController(BoqIntelService svc) : ApiControllerBase
{
    [HttpGet("{id:long}/analysis")]
    public async Task<ActionResult<ApiResponse<BoqAnalysisDto>>> Analysis(long id) => Ok(await svc.AnalyzeAsync(id));
    [HttpPost("{id:long}/import/preview")]
    public async Task<ActionResult<ApiResponse<BoqImportPreviewDto>>> Preview(long id, BoqImportPreviewInput input) => Ok(await svc.PreviewAsync(id, input));
    [HttpPost("{id:long}/import")]
    public async Task<ActionResult<ApiResponse<BoqImportResult>>> Import(long id, BoqImportInput input) => Ok(await svc.ImportAsync(id, input));
}
