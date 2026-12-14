using Conbase.Application.Ai;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

public sealed record ProposalRejectInput(string? Reason);

/// <summary>Assistant chat, conversations and action proposals (a proposal runs only when a person confirms it).</summary>
[Route("api/ai")]
public sealed class AiController(AiAssistantService svc) : ApiControllerBase
{
    [HttpGet("status")] public async Task<ActionResult<ApiResponse<AiStatus>>> Status() => Ok(await svc.StatusAsync());
    [HttpPost("chat")] public async Task<ActionResult<ApiResponse<ConversationDetail>>> Chat(ChatInput input, CancellationToken ct) => Ok(await svc.ChatAsync(input, ct));
    [HttpGet("conversations")] public async Task<ActionResult<ApiResponse<IReadOnlyList<ConversationListItem>>>> Conversations() => Ok(await svc.ConversationsAsync());
    [HttpGet("conversations/{id:long}")] public async Task<ActionResult<ApiResponse<ConversationDetail>>> Conversation(long id) => Ok(await svc.ConversationAsync(id));
    [HttpDelete("conversations/{id:long}")] public async Task<ActionResult<ApiResponse<bool>>> DeleteConversation(long id) { await svc.DeleteConversationAsync(id); return Ok(true); }

    [HttpGet("proposals")] public async Task<ActionResult<ApiResponse<PagedResult<ProposalDto>>>> Proposals([FromQuery] ProposalQuery q) => Ok(await svc.ProposalsAsync(q));
    [HttpGet("proposals/{id:long}")] public async Task<ActionResult<ApiResponse<ProposalDto>>> Proposal(long id) => Ok(await svc.ProposalAsync(id));
    [HttpPost("proposals/{id:long}/confirm")] public async Task<ActionResult<ApiResponse<ProposalDto>>> Confirm(long id) => Ok(await svc.ConfirmAsync(id));
    [HttpPost("proposals/{id:long}/reject")] public async Task<ActionResult<ApiResponse<ProposalDto>>> Reject(long id, ProposalRejectInput input) => Ok(await svc.RejectAsync(id, input.Reason));
}

/// <summary>AI administration: providers (keys are write-only), monthly budgets, usage.</summary>
[Route("api/ai/admin")]
public sealed class AiAdminController(AiAdminService svc) : ApiControllerBase
{
    [HttpGet("providers")] public async Task<ActionResult<ApiResponse<IReadOnlyList<ProviderDto>>>> Providers() => Ok(await svc.ProvidersAsync());
    [HttpPost("providers")] public async Task<ActionResult<ApiResponse<ProviderDto>>> Create(ProviderInput input) => Created(await svc.CreateProviderAsync(input));
    [HttpPut("providers/{id:long}")] public async Task<ActionResult<ApiResponse<ProviderDto>>> Update(long id, ProviderInput input) => Ok(await svc.UpdateProviderAsync(id, input));
    [HttpDelete("providers/{id:long}")] public async Task<ActionResult<ApiResponse<bool>>> Delete(long id) { await svc.DeleteProviderAsync(id); return Ok(true); }
    [HttpPost("providers/{id:long}/test")] public async Task<ActionResult<ApiResponse<ProviderTestResult>>> Test(long id) => Ok(await svc.TestProviderAsync(id));

    [HttpGet("budgets")] public async Task<ActionResult<ApiResponse<IReadOnlyList<BudgetDto>>>> Budgets() => Ok(await svc.BudgetsAsync());
    [HttpPut("budgets/{period}")] public async Task<ActionResult<ApiResponse<BudgetDto>>> SetBudget(string period, BudgetInput input) => Ok(await svc.SetBudgetAsync(period, input));
    [HttpGet("usage")] public async Task<ActionResult<ApiResponse<UsageReport>>> Usage([FromQuery] DateOnly? from, [FromQuery] DateOnly? to) => Ok(await svc.UsageAsync(from, to));
}

public sealed record WorkflowStatusInput(string Status);

/// <summary>
/// AI OS – Command Center: agents (registry, versions, identity, execution level), event subscriptions, automation workflows, runs, events,
/// tools, knowledge base, evaluation, cost and the kill switch. Every action is checked server-side (ai.agent.view / ai.agent.manage / …).
/// </summary>
[Route("api/ai/os")]
public sealed class AiOsController(Conbase.Application.AiOs.AiOsService svc, Conbase.Application.AiOs.EvaluationService evals,
    Conbase.Application.AiOs.ProcurementPilotService pilot, Conbase.Application.AiOs.IntelligencePilotService intelligence,
    Conbase.Application.AiOs.ContractPilotService contractPilot, Conbase.Application.AiOs.FinancingPilotService financingPilot,
    Conbase.Application.AiOs.TenderPilotService tenderPilot, Conbase.Application.AiOs.DigitalTwinPilotService twinPilot,
    Conbase.Application.AiOs.BenchmarkPilotService benchmarkPilot, Conbase.Application.AiOs.CarbonPilotService carbonPilot) : ApiControllerBase
{
    // overview & kill switch
    [HttpGet("overview")] public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.CommandCenterOverview>>> Overview() => Ok(await svc.OverviewAsync());
    [HttpPut("kill-switch")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.CommandCenterOverview>>> KillSwitch(Conbase.Application.AiOs.KillSwitchInput input) =>
        Ok(await svc.SetKillSwitchAsync(input));
    [HttpGet("cost")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.CostReport>>> Cost([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string? groupBy) =>
        Ok(await svc.CostAsync(from, to, groupBy));

    // agents
    [HttpGet("agents")]
    public async Task<ActionResult<ApiResponse<PagedResult<Conbase.Application.AiOs.AgentListItem>>>> Agents([FromQuery] Conbase.Application.AiOs.AgentQuery q) =>
        Ok(await svc.AgentsAsync(q));
    [HttpPost("agents")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.AgentDetail>>> CreateAgent(Conbase.Application.AiOs.AgentInput input) =>
        Created(await svc.CreateAgentAsync(input));
    [HttpGet("agents/{id:long}")] public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.AgentDetail>>> Agent(long id) => Ok(await svc.AgentAsync(id));
    [HttpPut("agents/{id:long}")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.AgentDetail>>> UpdateAgent(long id, Conbase.Application.AiOs.AgentUpdateInput input) =>
        Ok(await svc.UpdateAgentAsync(id, input));
    [HttpPost("agents/{id:long}/versions")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.AgentDetail>>> PublishVersion(long id, Conbase.Application.AiOs.AgentVersionInput input) =>
        Ok(await svc.PublishVersionAsync(id, input));
    [HttpPost("agents/{id:long}/versions/{versionId:long}/activate")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.AgentDetail>>> ActivateVersion(long id, long versionId) =>
        Ok(await svc.ActivateVersionAsync(id, versionId));
    [HttpPost("agents/{id:long}/activate")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.AgentDetail>>> Activate(long id) => Ok(await svc.ActivateAgentAsync(id));
    [HttpPost("agents/{id:long}/pause")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.AgentDetail>>> Pause(long id, Conbase.Application.AiOs.StatusReasonInput input) =>
        Ok(await svc.PauseAgentAsync(id, input));
    [HttpPost("agents/{id:long}/retire")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.AgentDetail>>> Retire(long id, Conbase.Application.AiOs.StatusReasonInput input) =>
        Ok(await svc.RetireAgentAsync(id, input));
    [HttpPut("agents/{id:long}/level")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.AgentDetail>>> Level(long id, Conbase.Application.AiOs.ExecutionLevelInput input) =>
        Ok(await svc.SetExecutionLevelAsync(id, input));
    [HttpPost("agents/{id:long}/roles")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.AgentIdentityDto>>> AssignRole(long id, Conbase.Application.Admin.RoleAssignmentInput input) =>
        Ok(await svc.AssignIdentityRoleAsync(id, input));
    [HttpDelete("agents/{id:long}/roles/{assignmentId:long}")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.AgentIdentityDto>>> RemoveRole(long id, long assignmentId) =>
        Ok(await svc.RemoveIdentityRoleAsync(id, assignmentId));
    [HttpGet("agents/{id:long}/metrics")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.AgentMetrics>>> Metrics(long id, [FromQuery] int days = 30) => Ok(await svc.MetricsAsync(id, days));
    [HttpGet("agents/{id:long}/memory")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.AiOs.MemoryDto>>>> Memory(long id) => Ok(await svc.MemoryAsync(id));
    [HttpDelete("agents/{id:long}/memory/{memoryId:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> DeleteMemory(long id, long memoryId) { await svc.DeleteMemoryAsync(id, memoryId); return Ok(true); }

    // subscriptions
    [HttpGet("subscriptions")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.AiOs.SubscriptionDto>>>> Subscriptions([FromQuery] long? agentId) =>
        Ok(await svc.SubscriptionsAsync(agentId));
    [HttpPost("agents/{id:long}/subscriptions")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.SubscriptionDto>>> Subscribe(long id, Conbase.Application.AiOs.SubscriptionInput input) =>
        Created(await svc.CreateSubscriptionAsync(id, input));
    [HttpPut("subscriptions/{id:long}")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.SubscriptionDto>>> UpdateSubscription(long id, Conbase.Application.AiOs.SubscriptionInput input) =>
        Ok(await svc.UpdateSubscriptionAsync(id, input));
    [HttpDelete("subscriptions/{id:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> DeleteSubscription(long id) { await svc.DeleteSubscriptionAsync(id); return Ok(true); }

    // workflows
    [HttpGet("workflows")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.AiOs.WorkflowDto>>>> Workflows() => Ok(await svc.WorkflowsAsync());
    [HttpGet("workflows/{id:long}")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.WorkflowDto>>> Workflow(long id) => Ok(await svc.WorkflowAsync(id));
    [HttpPost("workflows")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.WorkflowDto>>> CreateWorkflow(Conbase.Application.AiOs.WorkflowInput input) =>
        Created(await svc.CreateWorkflowAsync(input));
    [HttpPut("workflows/{id:long}")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.WorkflowDto>>> UpdateWorkflow(long id, Conbase.Application.AiOs.WorkflowInput input) =>
        Ok(await svc.UpdateWorkflowAsync(id, input));
    [HttpPut("workflows/{id:long}/status")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.WorkflowDto>>> WorkflowStatus(long id, WorkflowStatusInput input) =>
        Ok(await svc.SetWorkflowStatusAsync(id, input.Status));

    // runs
    [HttpGet("runs")]
    public async Task<ActionResult<ApiResponse<PagedResult<Conbase.Application.AiOs.RunListItem>>>> Runs([FromQuery] Conbase.Application.AiOs.RunQuery q) =>
        Ok(await svc.RunsAsync(q));
    [HttpGet("runs/{id:long}")] public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.RunDetail>>> Run(long id) => Ok(await svc.RunAsync(id));
    [HttpPost("runs")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.RunDetail>>> StartRun(Conbase.Application.AiOs.ManualRunInput input) =>
        Created(await svc.StartRunAsync(input));
    [HttpPost("runs/{id:long}/cancel")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.RunDetail>>> Cancel(long id, Conbase.Application.AiOs.StatusReasonInput input) =>
        Ok(await svc.CancelRunAsync(id, input));
    [HttpPost("runs/{id:long}/retry")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.RunDetail>>> Retry(long id) => Ok(await svc.RetryRunAsync(id));
    [HttpPost("runs/{id:long}/feedback")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.RunDetail>>> Feedback(long id, Conbase.Application.AiOs.FeedbackInput input) =>
        Ok(await svc.FeedbackAsync(id, input));

    // events
    [HttpGet("event-types")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.AiOs.EventTypeDto>>>> EventTypes() => Ok(await svc.EventTypesAsync());
    [HttpGet("events")]
    public async Task<ActionResult<ApiResponse<PagedResult<Conbase.Application.AiOs.BusinessEventDto>>>> Events([FromQuery] Conbase.Application.AiOs.EventQuery q) =>
        Ok(await svc.EventsAsync(q));
    [HttpPost("events/{id:long}/requeue")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.BusinessEventDto>>> Requeue(long id) => Ok(await svc.RequeueEventAsync(id));
    [HttpPost("events/simulate")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.BusinessEventDto>>> Simulate(Conbase.Application.AiOs.SimulateEventInput input) =>
        Created(await svc.SimulateEventAsync(input));

    // tools
    [HttpGet("tools")] public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.AiOs.ToolDto>>>> Tools() => Ok(await svc.ToolsAsync());
    [HttpPut("tools/{code}")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.AiOs.ToolDto>>>> ToolSetting(string code, Conbase.Application.AiOs.ToolSettingInput input) =>
        Ok(await svc.SetToolSettingAsync(code, input));

    // knowledge base
    [HttpGet("knowledge")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.AiOs.KnowledgeListItem>>>> Knowledge() => Ok(await svc.KnowledgeAsync());
    [HttpGet("knowledge/{id:long}")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.KnowledgeDetail>>> KnowledgeDoc(long id) => Ok(await svc.KnowledgeDocAsync(id));
    [HttpPost("knowledge")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.KnowledgeDetail>>> CreateKnowledge(Conbase.Application.AiOs.KnowledgeInput input) =>
        Created(await svc.SaveKnowledgeAsync(null, input));
    [HttpPut("knowledge/{id:long}")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.KnowledgeDetail>>> UpdateKnowledge(long id, Conbase.Application.AiOs.KnowledgeInput input) =>
        Ok(await svc.SaveKnowledgeAsync(id, input));
    [HttpDelete("knowledge/{id:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> DeleteKnowledge(long id) { await svc.DeleteKnowledgeAsync(id); return Ok(true); }

    // evaluation
    // templates
    [HttpPost("templates/procurement-pilot")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.PilotInstallResult>>> InstallProcurementPilot() => Ok(await pilot.InstallAsync());
    [HttpPost("templates/s1-intelligence")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.IntelligenceInstallResult>>> InstallIntelligence() => Ok(await intelligence.InstallAsync());
    [HttpPost("templates/s2-contract")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.IntelligenceInstallResult>>> InstallContractAgent() => Ok(await contractPilot.InstallAsync());
    [HttpPost("templates/s3-finance")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.IntelligenceInstallResult>>> InstallFinancingAgent() => Ok(await financingPilot.InstallAsync());
    [HttpPost("templates/s4-tender")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.IntelligenceInstallResult>>> InstallTenderAgent() => Ok(await tenderPilot.InstallAsync());
    [HttpPost("templates/s5-digital-twin")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.IntelligenceInstallResult>>> InstallTwinAgent() => Ok(await twinPilot.InstallAsync());
    [HttpPost("templates/s6-benchmark")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.IntelligenceInstallResult>>> InstallBenchmarkAgent() => Ok(await benchmarkPilot.InstallAsync());
    [HttpPost("templates/s7-sustainability")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.IntelligenceInstallResult>>> InstallSustainabilityAgent() => Ok(await carbonPilot.InstallAsync());

    [HttpGet("eval/suites")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.AiOs.EvalSuiteDto>>>> Suites([FromQuery] long? agentId) => Ok(await evals.SuitesAsync(agentId));
    [HttpGet("eval/suites/{id:long}")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.EvalSuiteDto>>> Suite(long id) => Ok(await evals.SuiteAsync(id));
    [HttpPost("eval/suites")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.EvalSuiteDto>>> CreateSuite(Conbase.Application.AiOs.EvalSuiteInput input) =>
        Created(await evals.CreateSuiteAsync(input));
    [HttpPost("eval/suites/{id:long}/cases")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.EvalSuiteDto>>> AddCase(long id, Conbase.Application.AiOs.EvalCaseInput input) =>
        Ok(await evals.AddCaseAsync(id, input));
    [HttpPut("eval/suites/{id:long}/cases/{caseId:long}")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.EvalSuiteDto>>> UpdateCase(long id, long caseId, Conbase.Application.AiOs.EvalCaseInput input) =>
        Ok(await evals.UpdateCaseAsync(id, caseId, input));
    [HttpDelete("eval/suites/{id:long}/cases/{caseId:long}")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.EvalSuiteDto>>> DeleteCase(long id, long caseId) => Ok(await evals.DeleteCaseAsync(id, caseId));
    [HttpPost("eval/suites/{id:long}/run")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.EvalRunDto>>> RunSuite(long id) => Created(await evals.RunAsync(id));
    [HttpGet("eval/runs/{id:long}")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.AiOs.EvalRunDto>>> EvalRun(long id) => Ok(await evals.EvalRunAsync(id));
}
