using Conbase.Application.AiOs;
using Conbase.Application.Intelligence;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

/// <summary>
/// S9 Unified Intelligence: CEO 360, portfolio and project risk (every factor carries its data kind, time and source module), cross-module
/// recommendations, the global command box (read / navigate only – it never writes) and the event-driven risk refresh queue.
/// Permission and data scope are enforced in the services; a reader only sees the risk domains their own permissions allow.
/// </summary>
[Route("api/intelligence")]
public sealed class UnifiedIntelligenceController(ProjectIntelligenceService projects, PortfolioService portfolio, RecommendationService recommendations,
    CommandService commands, RiskQueueService queue, UnifiedIntelligencePilotService pilot) : ApiControllerBase
{
    [HttpGet("ceo")] public async Task<ActionResult<ApiResponse<Ceo360Dto>>> Ceo() => Ok(await portfolio.CeoAsync());
    [HttpGet("portfolio-risk")]
    public async Task<ActionResult<ApiResponse<PortfolioRiskDto>>> PortfolioRisk([FromQuery] PortfolioQuery q) => Ok(await portfolio.RiskAsync(q));

    [HttpGet("projects/{projectId:long}/overview")]
    public async Task<ActionResult<ApiResponse<Project360Dto>>> Overview(long projectId) => Ok(await projects.OverviewAsync(projectId));
    [HttpGet("projects/{projectId:long}/risk")]
    public async Task<ActionResult<ApiResponse<VisibleAssessment>>> Risk(long projectId) => Ok(await projects.RiskAsync(projectId));
    [HttpPost("projects/{projectId:long}/risk/refresh")]
    public async Task<ActionResult<ApiResponse<VisibleAssessment>>> Refresh(long projectId) => Ok(await projects.RefreshAsync(projectId));
    [HttpGet("projects/{projectId:long}/trend")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<RiskTrendPoint>>>> Trend(long projectId) => Ok(await projects.TrendAsync(projectId));

    [HttpGet("recommendations")]
    public async Task<ActionResult<ApiResponse<PagedResult<RecommendationDto>>>> Recommendations([FromQuery] RecommendationQuery q) => Ok(await recommendations.ListAsync(q));
    [HttpPost("recommendations/{id:long}/decision")]
    public async Task<ActionResult<ApiResponse<RecommendationDto>>> Decide(long id, RecommendationDecisionInput input) => Ok(await recommendations.DecideAsync(id, input));

    [HttpPost("command")] public async Task<ActionResult<ApiResponse<CommandResult>>> Command(CommandInput input) => Ok(await commands.RunAsync(input));
    [HttpGet("command/history")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CommandLogItem>>>> History() => Ok(await commands.HistoryAsync());
    [HttpGet("command/examples")]
    public ActionResult<ApiResponse<IReadOnlyList<string>>> Examples() => Ok(CommandParser.Examples);

    [HttpGet("queue")] public async Task<ActionResult<ApiResponse<RiskQueueDto>>> Queue() => Ok(await queue.GetAsync());
    [HttpPost("queue/{id:long}/requeue")]
    public async Task<ActionResult<ApiResponse<bool>>> Requeue(long id) { await queue.RequeueAsync(id); return Ok(true); }

    [HttpPost("agent/install")]
    public async Task<ActionResult<ApiResponse<UnifiedInstallResult>>> InstallAgent() => Ok(await pilot.InstallAsync());
}

/// <summary>Autonomy matrix: per tenant / agent / business domain / tool ceilings on the execution level. A rule can only lower a level.</summary>
[Route("api/ai/autonomy-policies")]
public sealed class AutonomyPolicyController(AutonomyService svc) : ApiControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<AutonomyPolicyDto>>>> List([FromQuery] bool includeInactive = false) => Ok(await svc.ListAsync(includeInactive));
    [HttpGet("domains")] public ActionResult<ApiResponse<IReadOnlyList<string>>> Domains() => Ok<IReadOnlyList<string>>(AutonomyMatrix.Domains);
    [HttpPost] public async Task<ActionResult<ApiResponse<AutonomyPolicyDto>>> Create(AutonomyPolicyInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")]
    public async Task<ActionResult<ApiResponse<AutonomyPolicyDto>>> Update(long id, AutonomyPolicyInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/deactivate")]
    public async Task<ActionResult<ApiResponse<AutonomyPolicyDto>>> Deactivate(long id, [FromBody] DeactivateInput? input) => Ok(await svc.DeactivateAsync(id, input?.RowVersion));
    [HttpGet("effective")]
    public async Task<ActionResult<ApiResponse<EffectiveLevel>>> Effective([FromQuery] long agentId, [FromQuery] string toolCode) => Ok(await svc.EffectiveAsync(agentId, toolCode));

    public sealed record DeactivateInput(string? RowVersion);
}
