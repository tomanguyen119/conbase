using System.Text.Json;

namespace Conbase.Application.Ai;

public static class AiProviderCodes
{
    public const string OpenAi = "OPENAI", Anthropic = "ANTHROPIC", AzureOpenAi = "AZURE_OPENAI", Compatible = "COMPATIBLE";
    public static readonly string[] All = [OpenAi, Anthropic, AzureOpenAi, Compatible];
}

public static class AiAgentTypes
{
    public static readonly string[] All = ["ASSISTANT", "PROJECT", "PROCUREMENT", "FINANCE", "DOCUMENT"];
}

public static class ProposalStatus
{
    public const string Proposed = "PROPOSED", Confirmed = "CONFIRMED", Rejected = "REJECTED", Executed = "EXECUTED", Expired = "EXPIRED";
    public static readonly string[] All = [Proposed, Confirmed, Rejected, Executed, Expired];
}

/// <summary>
/// The only business actions an AI can propose. Each creates a DRAFT document through the normal service, and only after a person confirms it.
/// Nothing here approves, pays, posts or deletes.
/// </summary>
public static class AiActions
{
    public const string CreatePurchaseRequestDraft = "CREATE_PURCHASE_REQUEST_DRAFT";
    public const string CreatePaymentPlanDraft = "CREATE_PAYMENT_PLAN_DRAFT";
    public static readonly string[] All = [CreatePurchaseRequestDraft, CreatePaymentPlanDraft];
}

// ------------------------------------------------------------------ admin
public sealed record ProviderDto(long Id, string ProviderCode, string DisplayName, string? BaseUrl, string DefaultModel, bool IsActive, string ApiKeyHint,
    decimal? InputCostPerMTok, decimal? OutputCostPerMTok, string RowVersion);
public sealed record ProviderInput(string ProviderCode, string DisplayName, string? BaseUrl, string? ApiKey, string DefaultModel, bool IsActive,
    decimal? InputCostPerMTok, decimal? OutputCostPerMTok, string? RowVersion = null);
public sealed record ProviderRow(long Id, string ProviderCode, string DisplayName, string? BaseUrl, string ApiKeyEncrypted, string DefaultModel, bool IsActive,
    decimal? InputCostPerMTok, decimal? OutputCostPerMTok, string RowVersion);
public sealed record ProviderTestResult(bool Ok, string Message, int TokensIn, int TokensOut);

public sealed record BudgetDto(long Id, string PeriodMonth, long? TokenLimit, decimal? CostLimit, long UsedTokens, decimal UsedCost);
public sealed record BudgetInput(long? TokenLimit, decimal? CostLimit);
public sealed record UsageRow(DateTime Day, long? UserId, string? UserName, string Model, string Feature, int Calls, long TokensIn, long TokensOut, decimal Cost);
public sealed record UsageReport(DateOnly From, DateOnly To, long TokensIn, long TokensOut, decimal Cost, IReadOnlyList<UsageRow> Rows);

public sealed record AiStatus(bool CanUse, bool CanConfirm, bool CanManage, bool Configured, string? ProviderName, string? Model, BudgetDto? Budget,
    bool BudgetExhausted, int PendingProposals);

// ------------------------------------------------------------------ assistant
public sealed record ChatInput(long? ConversationId, string Message, string? AgentType = null);
public sealed record ConversationListItem(long Id, string? Title, string AgentType, DateTime UpdatedAt, int PendingProposals);
public sealed record MessageDto(long Id, string Role, string Content, IReadOnlyList<string> Tools, DateTime CreatedAt);
public sealed record ProposalDto(long Id, long? ConversationId, string ActionType, string Title, string? Rationale, JsonElement Payload, string RequiredPermission,
    string Status, DateTime CreatedAt, DateTime ExpiresAt, string? RequestedByName, string? ConfirmedByName, DateTime? ConfirmedAt, DateTime? ExecutedAt,
    string? TargetEntity, long? TargetId, JsonElement? Result, bool CanConfirm);
public sealed record ConversationDetail(long Id, string? Title, string AgentType, IReadOnlyList<MessageDto> Messages, IReadOnlyList<ProposalDto> Proposals);

public sealed record ConversationRow(long Id, long UserId, string? Title, string AgentType, DateTime UpdatedAt);
public sealed record MessageRow(long Id, string Role, string Content, string? ToolCallsJson, DateTime CreatedAt);
public sealed record ProposalRow(long Id, long? ConversationId, long? UserId, string ActionType, string TargetEntity, long? TargetId, string PayloadJson,
    string? Rationale, string? Title, string RequiredPermission, string Status, DateTime CreatedAt, string? RequestedByName, long? ConfirmedBy,
    string? ConfirmedByName, DateTime? ConfirmedAt, DateTime? ExecutedAt, string? ResultJson);
public sealed class ProposalQuery : Conbase.Shared.ListQuery
{
    public long? ConversationId { get; set; }
}

// ------------------------------------------------------------------ LLM abstraction (provider-neutral)
public sealed record LlmToolCall(string Id, string Name, string ArgumentsJson);
/// <summary>Role: user | assistant | tool. Raw = the provider's own assistant content (e.g. thinking blocks), replayed unchanged to the same provider.</summary>
public sealed record LlmMessage(string Role, string? Text, IReadOnlyList<LlmToolCall>? ToolCalls = null, string? ToolCallId = null, bool IsError = false,
    string? Raw = null);
public sealed record LlmTool(string Name, string Description, JsonElement InputSchema);
public sealed record LlmRequest(string Model, string System, IReadOnlyList<LlmMessage> Messages, IReadOnlyList<LlmTool> Tools, int MaxTokens);
public sealed record LlmResponse(string? Text, IReadOnlyList<LlmToolCall> ToolCalls, int TokensIn, int TokensOut, string StopReason, string? Raw);
public sealed record LlmEndpoint(string ProviderCode, string? BaseUrl, string ApiKey);

public interface ILlmClient
{
    Task<LlmResponse> CompleteAsync(LlmEndpoint endpoint, LlmRequest request, CancellationToken ct = default);
}

/// <summary>The provider could not be reached or returned an error (message is safe to show: no key, no body echo).</summary>
public sealed class LlmException(string message) : Exception(message);

/// <summary>Symmetric protection for stored secrets (provider API keys). Keys are never returned by the API.</summary>
public interface ISecretProtector
{
    string Protect(string plain);
    string Unprotect(string protectedValue);
}

public interface IAiRepository
{
    Task<IReadOnlyList<ProviderRow>> ProvidersAsync(long tenantId);
    Task<ProviderRow?> ProviderAsync(long tenantId, long id);
    Task<ProviderRow?> ActiveProviderAsync(long tenantId);
    Task<long> InsertProviderAsync(long tenantId, ProviderInput i, string encryptedKey, long userId);
    Task<bool> UpdateProviderAsync(long id, ProviderInput i, string? encryptedKey, byte[] rowVersion, long userId);
    Task DeactivateOthersAsync(long tenantId, long exceptId, long userId);
    Task DeleteProviderAsync(long id, long userId);

    Task<IReadOnlyList<BudgetDto>> BudgetsAsync(long tenantId);
    /// <summary>The month's tenant budget; created from the latest earlier month's limits when missing (null when no budget was ever set).</summary>
    Task<BudgetDto?> EnsureBudgetAsync(long tenantId, string period);
    Task<BudgetDto> UpsertBudgetAsync(long tenantId, string period, long? tokenLimit, decimal? costLimit, long userId);
    Task AddUsageAsync(long tenantId, string period, long providerId, long userId, string model, string feature, int tokensIn, int tokensOut, decimal cost);
    Task<IReadOnlyList<UsageRow>> UsageAsync(long tenantId, DateOnly from, DateOnly to);

    Task<IReadOnlyList<ConversationListItem>> ConversationsAsync(long tenantId, long userId);
    Task<ConversationRow?> ConversationAsync(long tenantId, long userId, long id);
    Task<long> InsertConversationAsync(long tenantId, long userId, string agentType, string title);
    Task TouchConversationAsync(long id, long userId);
    Task DeleteConversationAsync(long id, long userId);
    Task<IReadOnlyList<MessageRow>> MessagesAsync(long conversationId, int take);
    Task<long> InsertMessageAsync(long tenantId, long conversationId, string role, string content, string? toolCallsJson, int tokensIn, int tokensOut);

    Task<long> InsertProposalAsync(long tenantId, long conversationId, long userId, string actionType, string targetEntity, string title, string? rationale,
        string payloadJson, string requiredPermission);
    Task<ProposalRow?> ProposalAsync(long tenantId, long id);
    Task<IReadOnlyList<ProposalRow>> ProposalsOfConversationAsync(long conversationId);
    /// <summary>Owner's proposals, or every proposal of the tenant when allTenant (confirmers).</summary>
    Task<Conbase.Shared.PagedResult<ProposalRow>> ListProposalsAsync(long tenantId, long userId, bool allTenant, ProposalQuery q);
    Task<int> PendingCountAsync(long tenantId, long userId, bool allTenant);
    /// <summary>PROPOSED → CONFIRMED (false when no longer pending: the caller reports a conflict).</summary>
    Task<bool> TryConfirmAsync(long id, long userId);
    Task MarkExecutedAsync(long id, long userId, long? targetId, string resultJson);
    Task<bool> RejectAsync(long id, long userId, string? reason);
    Task ExpireAsync(long tenantId, DateTime createdBefore);
}
