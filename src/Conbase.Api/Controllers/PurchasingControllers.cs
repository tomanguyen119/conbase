using Conbase.Application.Purchasing;
using Conbase.Application.Rfqs;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

[Route("api/purchase-requests")]
public sealed class PurchaseRequestsController(PurchaseRequestService svc, PrStockCheckService stock) : ApiControllerBase
{
    /// <summary>Stock already there or coming for materials of a request being written (informative, never blocks).</summary>
    [HttpGet("stock-check")] public async Task<ActionResult<ApiResponse<PrStockCheck>>> StockCheck([FromQuery] PrStockCheckQuery q) => Ok(await stock.CheckAsync(q));
    [HttpGet("{id:long}/stock-check")] public async Task<ActionResult<ApiResponse<PrStockCheck>>> RequestStockCheck(long id) => Ok(await stock.CheckRequestAsync(id));
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<PrListItem>>>> List([FromQuery] PrQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<PrDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<PrDetail>>> Create(PrInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<PrDetail>>> Update(long id, PrInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/submit")] public async Task<ActionResult<ApiResponse<PrDetail>>> Submit(long id) => Ok(await svc.SubmitAsync(id));
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<PrDetail>>> Cancel(long id, ReasonInput input) => Ok(await svc.CancelAsync(id, input));
    [HttpPost("{id:long}/close")] public async Task<ActionResult<ApiResponse<PrDetail>>> Close(long id) => Ok(await svc.CloseAsync(id));
    [HttpPost("{id:long}/rfq")] public async Task<ActionResult<ApiResponse<RfqDetail>>> Rfq(long id, PrRfqInput input) => Created(await svc.CreateRfqAsync(id, input));
}

[Route("api/purchase-orders")]
public sealed class PurchaseOrdersController(PurchaseOrderService svc, DeliveryService deliveries) : ApiControllerBase
{
    [HttpGet("{id:long}/deliveries")] public async Task<ActionResult<ApiResponse<IReadOnlyList<DeliveryDto>>>> Deliveries(long id) => Ok(await deliveries.ListByPoAsync(id));
    [HttpPost("{id:long}/deliveries")] public async Task<ActionResult<ApiResponse<DeliveryDto>>> CreateDelivery(long id, DeliveryInput input) => Created(await deliveries.CreateAsync(id, input));
    /// <summary>V119 (BAD-021): the site confirms goods delivered straight to site – cost incurred now, at the order price.</summary>
    [HttpPost("{id:long}/direct-deliveries")]
    public async Task<ActionResult<ApiResponse<DeliveryDto>>> ConfirmDirect(long id, DirectDeliveryInput input) => Ok(await deliveries.ConfirmDirectAsync(id, input));
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<PoListItem>>>> List([FromQuery] PoQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<PoDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<PoDetail>>> Create(PoInput input) => Created(await svc.CreateAsync(input));
    [HttpPost("from-award/{awardId:long}")] public async Task<ActionResult<ApiResponse<PoDetail>>> FromAward(long awardId, PoFromAwardInput input) => Created(await svc.CreateFromAwardAsync(awardId, input));
    [HttpPost("from-request/{prId:long}")] public async Task<ActionResult<ApiResponse<PoDetail>>> FromRequest(long prId, PoFromPrInput input) => Created(await svc.CreateFromPrAsync(prId, input));
    [HttpGet("framework-contracts")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<FrameworkContractOption>>>> Frameworks([FromQuery] long? supplierPartnerId, [FromQuery] DateOnly? onDate) =>
        Ok(await svc.FrameworkContractsAsync(supplierPartnerId, onDate));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<PoDetail>>> Update(long id, PoInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/submit")] public async Task<ActionResult<ApiResponse<PoDetail>>> Submit(long id) => Ok(await svc.SubmitAsync(id));
    [HttpPost("{id:long}/send")] public async Task<ActionResult<ApiResponse<PoDetail>>> Send(long id) => Ok(await svc.SendAsync(id));
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<PoDetail>>> Cancel(long id, ReasonInput input) => Ok(await svc.CancelAsync(id, input));
}

[Route("api/purchase-plans")]
public sealed class PurchasePlansController(PurchasePlanService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<PurchasePlanListItem>>>> List([FromQuery] PurchasePlanQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("candidates")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PurchasePlanCandidate>>>> Candidates([FromQuery] long projectId, [FromQuery] long? excludePlanId) =>
        Ok(await svc.CandidatesAsync(projectId, excludePlanId));
    [HttpGet("my-tasks")] public async Task<ActionResult<ApiResponse<PagedResult<MyPurchaseTask>>>> MyTasks([FromQuery] MyTaskQuery q) => Ok(await svc.MyTasksAsync(q));
    [HttpGet("buyers")] public async Task<ActionResult<ApiResponse<IReadOnlyList<BuyerOption>>>> Buyers([FromQuery] string? search) => Ok(await svc.BuyersAsync(search));
    [HttpGet("buyer-rules")] public async Task<ActionResult<ApiResponse<IReadOnlyList<BuyerRuleDto>>>> Rules() => Ok(await svc.RulesAsync());
    [HttpPut("buyer-rules")] public async Task<ActionResult<ApiResponse<IReadOnlyList<BuyerRuleDto>>>> SetRule(BuyerRuleInput input) => Ok(await svc.SetRuleAsync(input));
    [HttpDelete("buyer-rules/{ruleId:long}")] public async Task<ActionResult<ApiResponse<IReadOnlyList<BuyerRuleDto>>>> DeleteRule(long ruleId) => Ok(await svc.DeleteRuleAsync(ruleId));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<PurchasePlanDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<PurchasePlanDetail>>> Create(PurchasePlanInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<PurchasePlanDetail>>> Update(long id, PurchasePlanInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/issue")] public async Task<ActionResult<ApiResponse<PurchasePlanDetail>>> Issue(long id) => Ok(await svc.IssueAsync(id));
    [HttpPut("{id:long}/lines/{lineId:long}")]
    public async Task<ActionResult<ApiResponse<PurchasePlanDetail>>> Assign(long id, long lineId, PurchasePlanLineAssignInput input) => Ok(await svc.AssignLineAsync(id, lineId, input));
    [HttpPost("{id:long}/close")] public async Task<ActionResult<ApiResponse<PurchasePlanDetail>>> Close(long id) => Ok(await svc.CloseAsync(id));
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<PurchasePlanDetail>>> Cancel(long id, ReasonInput input) => Ok(await svc.CancelAsync(id, input));
}

[Route("api/projects/{projectId:long}")]
public sealed class ProjectLedgerController(LedgerService svc) : ApiControllerBase
{
    [HttpGet("cost-summary")] public async Task<ActionResult<ApiResponse<ProjectCostSummary>>> Summary(long projectId) => Ok(await svc.SummaryAsync(projectId));
    [HttpGet("ledger")] public async Task<ActionResult<ApiResponse<PagedResult<LedgerEntryDto>>>> Ledger(long projectId, [FromQuery] LedgerQuery q) => Ok(await svc.ListAsync(projectId, q));
}

/// <summary>V063 cost allocation of a project to WBS items / cost codes (versioned splits of the source documents) and the project's cost policy.</summary>
[Route("api/projects/{projectId:long}/cost-allocation")]
public sealed class CostAllocationController(Conbase.Application.Finance.CostAllocationService svc) : ApiControllerBase
{
    [HttpGet("sources")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.Finance.CostSourceDto>>>> Sources(long projectId,
        [FromQuery] Conbase.Application.Finance.CostSourceQuery q) => Ok(await svc.SourcesAsync(projectId, q));
    [HttpGet("sources/{sourceType}/{sourceId:long}")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Finance.CostSourceDetail>>> Source(long projectId, string sourceType, long sourceId) =>
        Ok(await svc.SourceAsync(projectId, sourceType, sourceId));
    [HttpPost]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Finance.CostSourceDetail>>> Save(long projectId, Conbase.Application.Finance.CostAllocationInput input) =>
        Ok(await svc.SaveAsync(projectId, input));
    [HttpPost("cancel")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Finance.CostSourceDetail>>> Cancel(long projectId, Conbase.Application.Finance.CostAllocationCancelInput input) =>
        Ok(await svc.CancelAsync(projectId, input));
    /// <summary>V069: spread cost not allocated to any WBS item over the project's items by budget or direct cost (preview unless <c>apply</c>).</summary>
    [HttpPost("spread")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Finance.CostSpreadResult>>> Spread(long projectId, Conbase.Application.Finance.CostSpreadInput input) =>
        Ok(await svc.SpreadAsync(projectId, input));
    [HttpGet("breakdown")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Finance.CostBreakdown>>> Breakdown(long projectId) => Ok(await svc.BreakdownAsync(projectId));
    [HttpGet("policy")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Finance.ProjectCostPolicyDto>>> Policy(long projectId) => Ok(await svc.PolicyAsync(projectId));
    [HttpPut("policy")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Finance.ProjectCostPolicyDto>>> SavePolicy(long projectId,
        Conbase.Application.Finance.ProjectCostPolicyInput input) => Ok(await svc.SavePolicyAsync(projectId, input));
}

/// <summary>Three-way match of purchase orders: ordered – received – invoiced (read-only).</summary>
[Route("api/po-matching")]
public sealed class PoMatchingController(PoMatchService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PoMatchPage>>> List([FromQuery] PoMatchQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{poId:long}")] public async Task<ActionResult<ApiResponse<PoMatchDetail>>> Get(long poId) => Ok(await svc.GetAsync(poId));
}

/// <summary>Scheduled deliveries (shipments) of purchase orders.</summary>
[Route("api/deliveries")]
public sealed class DeliveriesController(DeliveryService svc) : ApiControllerBase
{
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<DeliveryDto>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<DeliveryDto>>> Update(long id, DeliveryInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/reschedule")] public async Task<ActionResult<ApiResponse<DeliveryDto>>> Reschedule(long id, DeliveryRescheduleInput input) => Ok(await svc.RescheduleAsync(id, input));
    [HttpPost("{id:long}/dispatch")] public async Task<ActionResult<ApiResponse<DeliveryDto>>> Dispatch(long id, DeliveryDispatchInput input) => Ok(await svc.DispatchAsync(id, input));
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<DeliveryDto>>> Cancel(long id, ReasonInput input) => Ok(await svc.CancelAsync(id, input));
}
