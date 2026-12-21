using Conbase.Application.Inventory;
using Conbase.Application.Rfqs;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

[Route("api/warehouses")]
public sealed class WarehousesController(InventoryService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<WarehouseListItem>>>> List([FromQuery] WarehouseQuery q) => Ok(await svc.ListWarehousesAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<WarehouseDetail>>> Get(long id) => Ok(await svc.GetWarehouseAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<WarehouseDetail>>> Create(WarehouseInput input) => Created(await svc.CreateWarehouseAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<WarehouseDetail>>> Update(long id, WarehouseInput input) => Ok(await svc.UpdateWarehouseAsync(id, input));
    [HttpPost("{id:long}/close")] public async Task<ActionResult<ApiResponse<WarehouseDetail>>> Close(long id) => Ok(await svc.CloseWarehouseAsync(id));
    [HttpPut("{id:long}/min-levels")] public async Task<ActionResult<ApiResponse<WarehouseDetail>>> SetMin(long id, MinLevelInput input) => Ok(await svc.SetMinLevelAsync(id, input));
    [HttpDelete("{id:long}/min-levels/{materialId:long}")] public async Task<ActionResult<ApiResponse<WarehouseDetail>>> RemoveMin(long id, long materialId) => Ok(await svc.RemoveMinLevelAsync(id, materialId));
}

[Route("api/stock-documents")]
public sealed class StockDocumentsController(InventoryService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<StockDocListItem>>>> List([FromQuery] StockDocQuery q) => Ok(await svc.ListDocsAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<StockDocDetail>>> Get(long id) => Ok(await svc.GetDocAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<StockDocDetail>>> Create(StockDocInput input) => Created(await svc.CreateDocAsync(input));
    [HttpGet("pending-receipts")] public async Task<ActionResult<ApiResponse<PagedResult<PendingReceiptItem>>>> Pending([FromQuery] PendingReceiptQuery q) => Ok(await svc.PendingReceiptsAsync(q));
    [HttpPost("from-request/{prId:long}")] public async Task<ActionResult<ApiResponse<StockDocDetail>>> FromRequest(long prId, IssueFromRequestInput input) => Created(await svc.CreateIssueFromRequestAsync(prId, input));
    [HttpPost("from-po/{poId:long}")] public async Task<ActionResult<ApiResponse<StockDocDetail>>> FromPo(long poId, ReceiptFromPoInput input) => Created(await svc.CreateReceiptFromPoAsync(poId, input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<StockDocDetail>>> Update(long id, StockDocInput input) => Ok(await svc.UpdateDocAsync(id, input));
    [HttpPost("{id:long}/post")] public async Task<ActionResult<ApiResponse<StockDocDetail>>> Post(long id) => Ok(await svc.PostDocAsync(id));
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<StockDocDetail>>> Cancel(long id, ReasonInput input) => Ok(await svc.CancelDocAsync(id, input));
}

[Route("api/stock-counts")]
public sealed class StockCountsController(InventoryService svc, StockCountApprovalService approval) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<StockCountListItem>>>> List([FromQuery] StockCountQuery q) => Ok(await svc.ListCountsAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<StockCountDetail>>> Get(long id) => Ok(await svc.GetCountAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<StockCountDetail>>> Start(StockCountInput input) => Created(await svc.StartCountAsync(input));
    [HttpPut("{id:long}/lines")] public async Task<ActionResult<ApiResponse<StockCountDetail>>> Save(long id, CountedInput input) => Ok(await svc.SaveCountedAsync(id, input));
    [HttpPost("{id:long}/complete")] public async Task<ActionResult<ApiResponse<StockCountDetail>>> Complete(long id) => Ok(await approval.CompleteAsync(id));
}

[Route("api/inventory")]
public sealed class InventoryReportsController(InventoryService svc) : ApiControllerBase
{
    [HttpGet("balances")] public async Task<ActionResult<ApiResponse<PagedResult<BalanceItem>>>> Balances([FromQuery] BalanceQuery q) => Ok(await svc.BalancesAsync(q));
    [HttpGet("serials")] public async Task<ActionResult<ApiResponse<PagedResult<SerialItem>>>> Serials([FromQuery] SerialQuery q) => Ok(await svc.SerialsAsync(q));
    [HttpGet("serials/{id:long}/history")] public async Task<ActionResult<ApiResponse<IReadOnlyList<SerialMove>>>> SerialHistory(long id) => Ok(await svc.SerialHistoryAsync(id));
    [HttpGet("stock-card")] public async Task<ActionResult<ApiResponse<StockCard>>> Card([FromQuery] long warehouseId, [FromQuery] long materialId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to) =>
        Ok(await svc.StockCardAsync(warehouseId, materialId, from, to));
    [HttpGet("movement-summary")] public async Task<ActionResult<ApiResponse<IReadOnlyList<MovementSummaryRow>>>> Summary([FromQuery] long warehouseId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to) =>
        Ok(await svc.MovementSummaryAsync(warehouseId, from, to));
    [HttpGet("reconciliation")] public async Task<ActionResult<ApiResponse<StockReconciliation>>> Reconcile() => Ok(await svc.ReconcileAsync());
}

[Route("api/receipt-discrepancies")]
public sealed class ReceiptDiscrepanciesController(ReceiptDiscrepancyService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<DiscrepancyListItem>>>> List([FromQuery] DiscrepancyQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("po/{poId:long}")] public async Task<ActionResult<ApiResponse<DiscrepancyPoInfo>>> Po(long poId) => Ok(await svc.PoInfoAsync(poId));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<DiscrepancyDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<DiscrepancyDetail>>> Create(DiscrepancyInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<DiscrepancyDetail>>> Update(long id, DiscrepancyInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/confirm")] public async Task<ActionResult<ApiResponse<DiscrepancyDetail>>> Confirm(long id) => Ok(await svc.ConfirmAsync(id));
    [HttpPost("{id:long}/resolve")]
    public async Task<ActionResult<ApiResponse<DiscrepancyDetail>>> Resolve(long id, DiscrepancyResolveInput input) => Ok(await svc.ResolveAsync(id, input));
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<DiscrepancyDetail>>> Cancel(long id, ReasonInput input) => Ok(await svc.CancelAsync(id, input));
}
