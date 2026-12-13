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
