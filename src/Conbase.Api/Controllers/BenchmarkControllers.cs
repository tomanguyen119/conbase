using Conbase.Application.Benchmark;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

/// <summary>
/// S6 Project Benchmark: metric catalogue, comparison of similar projects, project benchmark tab and profile, company data sets, saved comparison
/// reports, portfolio ranking, cost-risk warning, supplier benchmark and the company's consent to the anonymised industry benchmark. Permission,
/// project scope, minimum sample and anonymity rules are enforced in <see cref="BenchmarkService"/>.
/// </summary>
[Route("api")]
public sealed class BenchmarkController(BenchmarkService benchmark) : ApiControllerBase
{
    [HttpGet("benchmark/definitions")]
    public async Task<ActionResult<ApiResponse<DefinitionCatalog>>> Definitions() => Ok(await benchmark.DefinitionsAsync());

    [HttpPost("benchmark/compare")]
    public async Task<ActionResult<ApiResponse<CompareResult>>> Compare(CompareRequest request) => Ok(await benchmark.CompareAsync(request));

    [HttpGet("projects/{projectId:long}/benchmark")]
    public async Task<ActionResult<ApiResponse<ProjectBenchmarkDto>>> Project(long projectId) => Ok(await benchmark.ProjectAsync(projectId));

    [HttpGet("projects/{projectId:long}/benchmark-profile")]
    public async Task<ActionResult<ApiResponse<ProfileDto>>> Profile(long projectId) => Ok(await benchmark.ProfileAsync(projectId));

    [HttpPut("projects/{projectId:long}/benchmark-profile")]
    public async Task<ActionResult<ApiResponse<ProfileDto>>> UpdateProfile(long projectId, BenchmarkProfileInput input) =>
        Ok(await benchmark.UpdateProfileAsync(projectId, input));

    [HttpGet("benchmark/datasets")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<DataSetDto>>>> DataSets() => Ok(await benchmark.DataSetsAsync());

    /// <summary>Recomputes the company's data set from posted records (the previous one is kept for saved reports).</summary>
    [HttpPost("benchmark/datasets")]
    public async Task<ActionResult<ApiResponse<DataSetDto>>> Compute() => Created(await benchmark.ComputeAsync());

    [HttpGet("benchmark/ranking")]
    public async Task<ActionResult<ApiResponse<RankingResult>>> Ranking([FromQuery] string metric) => Ok(await benchmark.RankingAsync(metric));

    [HttpGet("benchmark/cost-risk")]
    public async Task<ActionResult<ApiResponse<CostRiskResult>>> CostRisk() => Ok(await benchmark.CostRiskAsync());

    [HttpGet("benchmark/suppliers")]
    public async Task<ActionResult<ApiResponse<SupplierRanking>>> Suppliers() => Ok(await benchmark.SuppliersAsync());

    [HttpGet("benchmark/comparisons")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ComparisonListItem>>>> Comparisons([FromQuery] long? projectId, [FromQuery] bool includeArchived = false) =>
        Ok(await benchmark.ComparisonsAsync(projectId, includeArchived));

    [HttpPost("benchmark/comparisons")]
    public async Task<ActionResult<ApiResponse<ComparisonDetail>>> Save(SaveComparisonInput input) => Created(await benchmark.SaveComparisonAsync(input));

    [HttpGet("benchmark/comparisons/{id:long}")]
    public async Task<ActionResult<ApiResponse<ComparisonDetail>>> Comparison(long id) => Ok(await benchmark.GetComparisonAsync(id));

    [HttpPost("benchmark/comparisons/{id:long}/archive")]
    public async Task<ActionResult<ApiResponse<ComparisonListItem>>> Archive(long id) => Ok(await benchmark.ArchiveComparisonAsync(id));

    [HttpGet("benchmark/consent")]
    public async Task<ActionResult<ApiResponse<ConsentDto>>> Consent() => Ok(await benchmark.ConsentAsync());

    [HttpPut("benchmark/consent")]
    public async Task<ActionResult<ApiResponse<ConsentDto>>> SetConsent(ConsentInput input) => Ok(await benchmark.SetConsentAsync(input));
}
