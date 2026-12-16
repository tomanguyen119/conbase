using Conbase.Application.Accounting;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

/// <summary>
/// Tax returns prepared from the application's data (01/GTGT, provisional CIT, 03/TNDN worksheet): draft → finalize → (supplement / cancel).
/// Nothing is filed from here. Company of the request (X-Company-Id).
/// </summary>
[Route("api/gl/tax-returns")]
public sealed class TaxReturnsController(TaxReturnService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<IReadOnlyList<TaxReturnDto>>>> List([FromQuery] int? year) => Ok(await svc.ListAsync(year));
    /// <summary>A draft is recomputed from the current data on every read; a finalized return shows the frozen figures.</summary>
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<TaxReturnDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<TaxReturnDetail>>> Create(TaxReturnCreateInput input) => Ok(await svc.CreateAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<TaxReturnDetail>>> Update(long id, TaxReturnUpdateInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/finalize")] public async Task<ActionResult<ApiResponse<TaxReturnDetail>>> Finalize(long id) => Ok(await svc.FinalizeAsync(id));
    [HttpPost("{id:long}/cancel")]
    public async Task<ActionResult<ApiResponse<TaxReturnDetail>>> Cancel(long id, TaxReturnCancelInput input) => Ok(await svc.CancelAsync(id, input));
}
