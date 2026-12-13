using Conbase.Application.Purchasing;
using Conbase.Application.Rfqs;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

[Route("api/purchase-requests")]
public sealed class PurchaseRequestsController(PurchaseRequestService svc) : ApiControllerBase
{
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
public sealed class PurchaseOrdersController(PurchaseOrderService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<PoListItem>>>> List([FromQuery] PoQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<PoDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<PoDetail>>> Create(PoInput input) => Created(await svc.CreateAsync(input));
    [HttpPost("from-award/{awardId:long}")] public async Task<ActionResult<ApiResponse<PoDetail>>> FromAward(long awardId, PoFromAwardInput input) => Created(await svc.CreateFromAwardAsync(awardId, input));
    [HttpPost("from-request/{prId:long}")] public async Task<ActionResult<ApiResponse<PoDetail>>> FromRequest(long prId, PoFromPrInput input) => Created(await svc.CreateFromPrAsync(prId, input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<PoDetail>>> Update(long id, PoInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/submit")] public async Task<ActionResult<ApiResponse<PoDetail>>> Submit(long id) => Ok(await svc.SubmitAsync(id));
    [HttpPost("{id:long}/send")] public async Task<ActionResult<ApiResponse<PoDetail>>> Send(long id) => Ok(await svc.SendAsync(id));
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<PoDetail>>> Cancel(long id, ReasonInput input) => Ok(await svc.CancelAsync(id, input));
}

[Route("api/projects/{projectId:long}")]
public sealed class ProjectLedgerController(LedgerService svc) : ApiControllerBase
{
    [HttpGet("cost-summary")] public async Task<ActionResult<ApiResponse<ProjectCostSummary>>> Summary(long projectId) => Ok(await svc.SummaryAsync(projectId));
    [HttpGet("ledger")] public async Task<ActionResult<ApiResponse<PagedResult<LedgerEntryDto>>>> Ledger(long projectId, [FromQuery] LedgerQuery q) => Ok(await svc.ListAsync(projectId, q));
}
