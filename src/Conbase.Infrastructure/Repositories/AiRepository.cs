using Conbase.Application.Abstractions;
using Conbase.Application.Ai;
using Conbase.Infrastructure.Data;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class AiRepository(IDbSession db) : RepositoryBase(db), IAiRepository
{
    private static readonly string ProviderCols = $"""
        Id, ProviderCode, DisplayName, BaseUrl, ApiKeyEncrypted, DefaultModel, IsActive, InputCostPerMTok, OutputCostPerMTok, {RowVersionB64("RowVersion")} AS RowVersion,
        SmallModel, LargeModel
        """;

    // ------------------------------------------------------------------ providers
    public async Task<IReadOnlyList<ProviderRow>> ProvidersAsync(long tenantId) => (await QueryAsync<ProviderRow>(
        $"SELECT {ProviderCols} FROM ai.Provider WHERE TenantId = @tenantId AND IsDeleted = 0 ORDER BY IsActive DESC, DisplayName", new { tenantId })).ToList();

    public Task<ProviderRow?> ProviderAsync(long tenantId, long id) => FirstAsync<ProviderRow>(
        $"SELECT {ProviderCols} FROM ai.Provider WHERE TenantId = @tenantId AND Id = @id AND IsDeleted = 0", new { tenantId, id });

    public Task<ProviderRow?> ActiveProviderAsync(long tenantId) => FirstAsync<ProviderRow>(
        $"SELECT {ProviderCols} FROM ai.Provider WHERE TenantId = @tenantId AND IsActive = 1 AND IsDeleted = 0", new { tenantId });

    public Task<long> InsertProviderAsync(long tenantId, ProviderInput i, string encryptedKey, long userId) => ScalarAsync<long>("""
        INSERT ai.Provider(TenantId, ProviderCode, DisplayName, BaseUrl, ApiKeyEncrypted, DefaultModel, SmallModel, LargeModel, IsActive, InputCostPerMTok, OutputCostPerMTok, CreatedBy)
        OUTPUT INSERTED.Id
        VALUES (@tenantId, @ProviderCode, @DisplayName, @BaseUrl, @encryptedKey, @DefaultModel, @SmallModel, @LargeModel, 0, @InputCostPerMTok, @OutputCostPerMTok, @userId)
        """, new { tenantId, i.ProviderCode, i.DisplayName, i.BaseUrl, encryptedKey, i.DefaultModel, i.SmallModel, i.LargeModel, i.InputCostPerMTok, i.OutputCostPerMTok, userId });

    // inserted inactive, then activated after the others are switched off (filtered unique index: one active provider per tenant)
    public async Task<bool> UpdateProviderAsync(long id, ProviderInput i, string? encryptedKey, byte[] rowVersion, long userId) => await ExecAsync("""
        UPDATE ai.Provider SET ProviderCode = @ProviderCode, DisplayName = @DisplayName, BaseUrl = @BaseUrl,
            ApiKeyEncrypted = COALESCE(@encryptedKey, ApiKeyEncrypted), DefaultModel = @DefaultModel, SmallModel = @SmallModel, LargeModel = @LargeModel, IsActive = CASE WHEN @IsActive = 1 THEN IsActive ELSE 0 END,
            InputCostPerMTok = @InputCostPerMTok, OutputCostPerMTok = @OutputCostPerMTok, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion
        """, new { id, i.ProviderCode, i.DisplayName, i.BaseUrl, encryptedKey, i.DefaultModel, i.SmallModel, i.LargeModel, i.IsActive, i.InputCostPerMTok, i.OutputCostPerMTok, userId, rowVersion }) == 1;

    public async Task DeactivateOthersAsync(long tenantId, long exceptId, long userId)
    {
        await ExecAsync("""
            UPDATE ai.Provider SET IsActive = 0, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE TenantId = @tenantId AND Id <> @exceptId AND IsActive = 1
            """, new { tenantId, exceptId, userId });
        await ExecAsync("UPDATE ai.Provider SET IsActive = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @exceptId", new { exceptId, userId });
    }

    public Task DeleteProviderAsync(long id, long userId) => ExecAsync(
        "UPDATE ai.Provider SET IsDeleted = 1, IsActive = 0, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id", new { id, userId });

    // ------------------------------------------------------------------ budgets and usage (tenant budget: CompanyId NULL)
    private const string BudgetCols = "Id, PeriodMonth, TokenLimit, CostLimit, UsedTokens, UsedCost";

    public async Task<IReadOnlyList<BudgetDto>> BudgetsAsync(long tenantId) => (await QueryAsync<BudgetDto>(
        $"SELECT TOP (24) {BudgetCols} FROM ai.UsageBudget WHERE TenantId = @tenantId AND CompanyId IS NULL ORDER BY PeriodMonth DESC", new { tenantId })).ToList();

    public async Task<BudgetDto?> EnsureBudgetAsync(long tenantId, string period)
    {
        var b = await FirstAsync<BudgetDto>(
            $"SELECT {BudgetCols} FROM ai.UsageBudget WHERE TenantId = @tenantId AND CompanyId IS NULL AND PeriodMonth = @period", new { tenantId, period });
        if (b is not null) return b;
        // carry the latest earlier limits into the new month (usage starts at zero); the unique index settles a race
        await ExecAsync("""
            INSERT ai.UsageBudget(TenantId, CompanyId, PeriodMonth, TokenLimit, CostLimit)
            SELECT TOP (1) @tenantId, NULL, @period, TokenLimit, CostLimit
            FROM ai.UsageBudget WITH (UPDLOCK, HOLDLOCK)
            WHERE TenantId = @tenantId AND CompanyId IS NULL AND PeriodMonth < @period
              AND NOT EXISTS (SELECT 1 FROM ai.UsageBudget x WITH (UPDLOCK, HOLDLOCK) WHERE x.TenantId = @tenantId AND x.CompanyId IS NULL AND x.PeriodMonth = @period)
            ORDER BY PeriodMonth DESC
            """, new { tenantId, period });
        return await FirstAsync<BudgetDto>(
            $"SELECT {BudgetCols} FROM ai.UsageBudget WHERE TenantId = @tenantId AND CompanyId IS NULL AND PeriodMonth = @period", new { tenantId, period });
    }

    public async Task<BudgetDto> UpsertBudgetAsync(long tenantId, string period, long? tokenLimit, decimal? costLimit, long userId)
    {
        await ExecAsync("""
            UPDATE ai.UsageBudget WITH (UPDLOCK, HOLDLOCK) SET TokenLimit = @tokenLimit, CostLimit = @costLimit, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE TenantId = @tenantId AND CompanyId IS NULL AND PeriodMonth = @period;
            IF @@ROWCOUNT = 0
                INSERT ai.UsageBudget(TenantId, CompanyId, PeriodMonth, TokenLimit, CostLimit, CreatedBy) VALUES (@tenantId, NULL, @period, @tokenLimit, @costLimit, @userId);
            """, new { tenantId, period, tokenLimit, costLimit, userId });
        return (await FirstAsync<BudgetDto>(
            $"SELECT {BudgetCols} FROM ai.UsageBudget WHERE TenantId = @tenantId AND CompanyId IS NULL AND PeriodMonth = @period", new { tenantId, period }))!;
    }

    public Task AddUsageAsync(long tenantId, string period, long providerId, long userId, string model, string feature, int tokensIn, int tokensOut, decimal cost) =>
        ExecAsync("""
            INSERT ai.UsageLog(TenantId, ProviderId, UserId, Model, Feature, TokensIn, TokensOut, Cost)
            VALUES (@tenantId, @providerId, @userId, @model, @feature, @tokensIn, @tokensOut, @cost);
            UPDATE ai.UsageBudget SET UsedTokens = UsedTokens + @tokensIn + @tokensOut, UsedCost = UsedCost + @cost, UpdatedAt = SYSUTCDATETIME()
            WHERE TenantId = @tenantId AND CompanyId IS NULL AND PeriodMonth = @period;
            """, new { tenantId, period, providerId, userId, model, feature = feature.Length > 50 ? feature[..50] : feature, tokensIn, tokensOut, cost });

    public async Task<IReadOnlyList<UsageRow>> UsageAsync(long tenantId, DateOnly from, DateOnly to) => (await QueryAsync<UsageRow>("""
        SELECT CAST(l.CreatedAt AS date) AS Day, l.UserId, u.FullName AS UserName, l.Model, l.Feature, COUNT(*) AS Calls,
               SUM(CAST(l.TokensIn AS bigint)) AS TokensIn, SUM(CAST(l.TokensOut AS bigint)) AS TokensOut, SUM(l.Cost) AS Cost
        FROM ai.UsageLog l LEFT JOIN core.AppUser u ON u.Id = l.UserId
        WHERE l.TenantId = @tenantId AND l.CreatedAt >= @fromDt AND l.CreatedAt < @toDt
        GROUP BY CAST(l.CreatedAt AS date), l.UserId, u.FullName, l.Model, l.Feature
        ORDER BY Day DESC, Cost DESC
        """, new { tenantId, fromDt = from.ToDateTime(TimeOnly.MinValue), toDt = to.AddDays(1).ToDateTime(TimeOnly.MinValue) })).ToList();

    // ------------------------------------------------------------------ conversations
    public async Task<IReadOnlyList<ConversationListItem>> ConversationsAsync(long tenantId, long userId) => (await QueryAsync<ConversationListItem>("""
        SELECT TOP (100) c.Id, c.Title, c.AgentType, COALESCE(c.UpdatedAt, c.CreatedAt) AS UpdatedAt,
               (SELECT COUNT(*) FROM ai.ActionProposal p WHERE p.ConversationId = c.Id AND p.Status = N'PROPOSED' AND p.IsDeleted = 0) AS PendingProposals
        FROM ai.Conversation c
        WHERE c.TenantId = @tenantId AND c.UserId = @userId AND c.IsDeleted = 0
        ORDER BY COALESCE(c.UpdatedAt, c.CreatedAt) DESC
        """, new { tenantId, userId })).ToList();

    public Task<ConversationRow?> ConversationAsync(long tenantId, long userId, long id) => FirstAsync<ConversationRow>("""
        SELECT Id, UserId, Title, AgentType, COALESCE(UpdatedAt, CreatedAt) AS UpdatedAt
        FROM ai.Conversation WHERE TenantId = @tenantId AND UserId = @userId AND Id = @id AND IsDeleted = 0
        """, new { tenantId, userId, id });

    public Task<long> InsertConversationAsync(long tenantId, long userId, string agentType, string title) => ScalarAsync<long>("""
        INSERT ai.Conversation(TenantId, UserId, AgentType, Title, CreatedBy) OUTPUT INSERTED.Id VALUES (@tenantId, @userId, @agentType, @title, @userId)
        """, new { tenantId, userId, agentType, title });

    public Task TouchConversationAsync(long id, long userId) =>
        ExecAsync("UPDATE ai.Conversation SET UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id", new { id, userId });

    public Task DeleteConversationAsync(long id, long userId) =>
        ExecAsync("UPDATE ai.Conversation SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id", new { id, userId });

    public async Task<IReadOnlyList<MessageRow>> MessagesAsync(long conversationId, int take) => (await QueryAsync<MessageRow>("""
        SELECT Id, Role, Content, ToolCallsJson, CreatedAt FROM (
            SELECT TOP (@take) Id, Role, Content, ToolCallsJson, CreatedAt FROM ai.Message WHERE ConversationId = @conversationId ORDER BY Id DESC) x
        ORDER BY Id
        """, new { conversationId, take })).ToList();

    public Task<long> InsertMessageAsync(long tenantId, long conversationId, string role, string content, string? toolCallsJson, int tokensIn, int tokensOut) =>
        ScalarAsync<long>("""
            INSERT ai.Message(TenantId, ConversationId, Role, Content, ToolCallsJson, TokensIn, TokensOut) OUTPUT INSERTED.Id
            VALUES (@tenantId, @conversationId, @role, @content, @toolCallsJson, @tokensIn, @tokensOut)
            """, new { tenantId, conversationId, role, content, toolCallsJson, tokensIn, tokensOut });

    // ------------------------------------------------------------------ proposals
    private const string ProposalSelect = """
        SELECT p.Id, p.ConversationId, p.UserId, p.ActionType, p.TargetEntity, p.TargetId, p.PayloadJson, p.Rationale, p.Title, p.RequiredPermission, p.Status,
               p.CreatedAt, ru.FullName AS RequestedByName, p.ConfirmedBy, cu.FullName AS ConfirmedByName, p.ConfirmedAt, p.ExecutedAt, p.ResultJson,
               p.RunId, p.AgentId, ag.AgentCode, p.ToolCode, p.RiskLevel, p.PolicyReason
        FROM ai.ActionProposal p
        LEFT JOIN core.AppUser ru ON ru.Id = p.UserId
        LEFT JOIN core.AppUser cu ON cu.Id = p.ConfirmedBy
        LEFT JOIN ai.Agent ag ON ag.Id = p.AgentId
        """;

    public Task<long> InsertProposalAsync(long tenantId, long conversationId, long userId, string actionType, string targetEntity, string title, string? rationale,
        string payloadJson, string requiredPermission) => ScalarAsync<long>("""
        INSERT ai.ActionProposal(TenantId, ConversationId, UserId, ActionType, TargetEntity, Title, Rationale, PayloadJson, RequiredPermission, Status, CreatedBy)
        OUTPUT INSERTED.Id
        VALUES (@tenantId, @conversationId, @userId, @actionType, @targetEntity, @title, @rationale, @payloadJson, @requiredPermission, N'PROPOSED', @userId)
        """, new { tenantId, conversationId, userId, actionType, targetEntity, title, rationale, payloadJson, requiredPermission });

    public Task<ProposalRow?> ProposalAsync(long tenantId, long id) =>
        FirstAsync<ProposalRow>(ProposalSelect + " WHERE p.TenantId = @tenantId AND p.Id = @id AND p.IsDeleted = 0", new { tenantId, id });

    public async Task<IReadOnlyList<ProposalRow>> ProposalsOfConversationAsync(long conversationId) =>
        (await QueryAsync<ProposalRow>(ProposalSelect + " WHERE p.ConversationId = @conversationId AND p.IsDeleted = 0 ORDER BY p.Id", new { conversationId })).ToList();

    public async Task<PagedResult<ProposalRow>> ListProposalsAsync(long tenantId, long userId, bool allTenant, ProposalQuery q)
    {
        var where = """
            WHERE p.TenantId = @tenantId AND p.IsDeleted = 0 AND (@allTenant = 1 OR p.UserId = @userId)
              AND (@status IS NULL OR p.Status = @status) AND (@conversationId IS NULL OR p.ConversationId = @conversationId)
              AND (@search IS NULL OR p.Title LIKE @search ESCAPE '\' OR p.ActionType LIKE @search ESCAPE '\')
              AND (@origin IS NULL OR (@origin = N'AGENT' AND p.RunId IS NOT NULL) OR (@origin = N'CHAT' AND p.RunId IS NULL))
            """;
        var args = new { tenantId, userId, allTenant, status = q.Status, conversationId = q.ConversationId, search = Like(q.Search), origin = q.Origin, q.Offset, q.PageSize };
        var total = await ScalarAsync<long>("SELECT COUNT(*) FROM ai.ActionProposal p\n" + where, args);
        var items = await QueryAsync<ProposalRow>(ProposalSelect + "\n" + where + " ORDER BY p.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY", args);
        return new PagedResult<ProposalRow>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<int> PendingCountAsync(long tenantId, long userId, bool allTenant) => ScalarAsync<int>("""
        SELECT COUNT(*) FROM ai.ActionProposal WHERE TenantId = @tenantId AND IsDeleted = 0 AND Status = N'PROPOSED' AND (@allTenant = 1 OR UserId = @userId)
        """, new { tenantId, userId, allTenant });

    public async Task<bool> TryConfirmAsync(long id, long userId) => await ExecAsync("""
        UPDATE ai.ActionProposal SET Status = N'CONFIRMED', ConfirmedBy = @userId, ConfirmedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND Status = N'PROPOSED' AND IsDeleted = 0
        """, new { id, userId }) == 1;

    public Task MarkExecutedAsync(long id, long userId, long? targetId, string resultJson) => ExecAsync("""
        UPDATE ai.ActionProposal SET Status = N'EXECUTED', ExecutedAt = SYSUTCDATETIME(), TargetId = @targetId, ResultJson = @resultJson,
            UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND Status = N'CONFIRMED'
        """, new { id, userId, targetId, resultJson });

    public async Task<bool> RejectAsync(long id, long userId, string? reason) => await ExecAsync("""
        UPDATE ai.ActionProposal SET Status = N'REJECTED', ResultJson = CASE WHEN @reason IS NULL THEN NULL ELSE (SELECT @reason AS reason FOR JSON PATH, WITHOUT_ARRAY_WRAPPER) END,
            UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND Status = N'PROPOSED' AND IsDeleted = 0
        """, new { id, userId, reason }) == 1;

    public Task ExpireAsync(long tenantId, DateTime createdBefore) => ExecAsync("""
        UPDATE ai.ActionProposal SET Status = N'EXPIRED', UpdatedAt = SYSUTCDATETIME()
        WHERE TenantId = @tenantId AND Status = N'PROPOSED' AND CreatedAt < @createdBefore AND IsDeleted = 0
        """, new { tenantId, createdBefore });
}
