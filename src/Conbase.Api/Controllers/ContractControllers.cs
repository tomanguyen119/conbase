using Conbase.Application.Contracts;
using Conbase.Application.Rfqs;
using Conbase.Application.Subcontracts;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

[Route("api/contracts")]
public sealed class ContractsController(ContractService svc, GuaranteeService guarantees) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<ContractListItem>>>> List([FromQuery] ContractQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<ContractDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<ContractDetail>>> Create(ContractInput input) => Created(await svc.CreateAsync(input));
    [HttpPost("from-award/{awardId:long}")] public async Task<ActionResult<ApiResponse<ContractDetail>>> FromAward(long awardId, ContractFromAwardInput input) => Created(await svc.CreateFromAwardAsync(awardId, input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<ContractDetail>>> Update(long id, ContractInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/submit")] public async Task<ActionResult<ApiResponse<ContractDetail>>> Submit(long id) => Ok(await svc.SubmitAsync(id));
    [HttpPost("{id:long}/status")] public async Task<ActionResult<ApiResponse<ContractDetail>>> Status(long id, ContractStatusInput input) => Ok(await svc.ChangeStatusAsync(id, input));
    [HttpPost("{id:long}/guarantees")] public async Task<ActionResult<ApiResponse<ContractDetail>>> AddGuarantee(long id, GuaranteeInput input) => Created(await svc.AddGuaranteeAsync(id, input));
    [HttpPost("{id:long}/guarantees/{guaranteeId:long}/release")] public async Task<ActionResult<ApiResponse<ContractDetail>>> ReleaseGuarantee(long id, long guaranteeId)
    {
        await guarantees.ReleaseAsync(guaranteeId, new GuaranteeStatusInput(null, null), id);
        return Ok(await svc.GetAsync(id));
    }
    [HttpPost("{id:long}/variations")] public async Task<ActionResult<ApiResponse<VariationDetail>>> CreateVariation(long id, VariationInput input) => Created(await svc.CreateVariationAsync(id, input));
}

/// <summary>Register of bank guarantees across contracts: list, summary, release, claim, mark expired, bank amendment (extension).</summary>
[Route("api/guarantees")]
public sealed class GuaranteesController(GuaranteeService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<GuaranteeListItem>>>> List([FromQuery] GuaranteeQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("summary")] public async Task<ActionResult<ApiResponse<GuaranteeSummary>>> Summary() => Ok(await svc.SummaryAsync());
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<GuaranteeDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost("{id:long}/release")] public async Task<ActionResult<ApiResponse<GuaranteeDetail>>> Release(long id, GuaranteeStatusInput input) => Ok(await svc.ReleaseAsync(id, input));
    [HttpPost("{id:long}/claim")] public async Task<ActionResult<ApiResponse<GuaranteeDetail>>> Claim(long id, GuaranteeStatusInput input) => Ok(await svc.ClaimAsync(id, input));
    [HttpPost("{id:long}/expire")] public async Task<ActionResult<ApiResponse<GuaranteeDetail>>> Expire(long id, GuaranteeStatusInput input) => Ok(await svc.ExpireAsync(id, input));
    [HttpPost("{id:long}/extend")] public async Task<ActionResult<ApiResponse<GuaranteeDetail>>> Extend(long id, GuaranteeExtendInput input) => Ok(await svc.ExtendAsync(id, input));
}

/// <summary>Price-adjustment appendices of framework contracts (approval CONTRACT_APPENDIX).</summary>
[Route("api/price-appendices")]
public sealed class PriceAppendicesController(PriceAppendixService svc) : ApiControllerBase
{
    [HttpPost("contract/{contractId:long}")] public async Task<ActionResult<ApiResponse<PriceAppendixDetail>>> Create(long contractId, PriceAppendixInput input) => Created(await svc.CreateAsync(contractId, input));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<PriceAppendixDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<PriceAppendixDetail>>> Update(long id, PriceAppendixInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/submit")] public async Task<ActionResult<ApiResponse<PriceAppendixDetail>>> Submit(long id) => Ok(await svc.SubmitAsync(id));
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<PriceAppendixDetail>>> Cancel(long id, ReasonInput input) => Ok(await svc.CancelAsync(id, input));
}

[Route("api/variations")]
public sealed class VariationsController(ContractService svc) : ApiControllerBase
{
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<VariationDetail>>> Get(long id) => Ok(await svc.GetVariationAsync(id));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<VariationDetail>>> Update(long id, VariationInput input) => Ok(await svc.UpdateVariationAsync(id, input));
    [HttpPost("{id:long}/submit")] public async Task<ActionResult<ApiResponse<VariationDetail>>> Submit(long id) => Ok(await svc.SubmitVariationAsync(id));
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<VariationDetail>>> Cancel(long id) => Ok(await svc.CancelVariationAsync(id));
}

[Route("api/work-packages")]
public sealed class WorkPackagesController(WorkPackageService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<WorkPackageListItem>>>> List([FromQuery] WorkPackageQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<WorkPackageDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    /// <summary>Estimate (approved BOQ) work items of the project with the quantity still free to package, and the units for new items.</summary>
    [HttpGet("sources")] public async Task<ActionResult<ApiResponse<WorkPackageSources>>> Sources([FromQuery] long projectId, [FromQuery] long? excludePackageId) =>
        Ok(await svc.SourcesAsync(projectId, excludePackageId));
    [HttpPost] public async Task<ActionResult<ApiResponse<WorkPackageDetail>>> Create(WorkPackageInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<WorkPackageDetail>>> Update(long id, WorkPackageInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<WorkPackageDetail>>> Cancel(long id, ReasonInput input) => Ok(await svc.CancelAsync(id, input));
    [HttpPost("{id:long}/rfq")] public async Task<ActionResult<ApiResponse<RfqDetail>>> Rfq(long id, WorkPackageRfqInput input) => Created(await svc.CreateRfqAsync(id, input));
}
