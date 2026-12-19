using System.Globalization;
using System.Text.Json;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.AiOs;
using Conbase.Infrastructure.Data;
using Conbase.Shared;
using Dapper;

namespace Conbase.Infrastructure.Repositories;

/// <summary>AI OS persistence (schema ai.*). Every statement is parameterised; dynamic fragments come only from fixed whitelists.</summary>
public sealed class AiOsRepository(IDbSession db) : RepositoryBase(db), IAiOsRepository
{
    private static readonly string[] Terminal = RunStatus.Terminal;

    // ================================================================== settings / kill switch
    public async Task<SettingRow> SettingAsync(long tenantId) =>
        await FirstAsync<SettingRow>("""
            SELECT s.KillSwitch, s.KillSwitchReason, s.KillSwitchAt, u.FullName AS KillSwitchByName
            FROM ai.Setting s LEFT JOIN core.AppUser u ON u.Id = s.KillSwitchBy WHERE s.TenantId = @tenantId
            """, new { tenantId }) ?? new SettingRow(false, null, null, null);

    public Task SetKillSwitchAsync(long tenantId, bool enabled, string? reason, long userId) => ExecAsync("""
        UPDATE ai.Setting WITH (UPDLOCK, HOLDLOCK)
        SET KillSwitch = @enabled, KillSwitchReason = @reason, KillSwitchAt = SYSUTCDATETIME(), KillSwitchBy = @userId, UpdatedAt = SYSUTCDATETIME()
        WHERE TenantId = @tenantId;
        IF @@ROWCOUNT = 0
            INSERT ai.Setting(TenantId, KillSwitch, KillSwitchReason, KillSwitchAt, KillSwitchBy, UpdatedAt)
            VALUES (@tenantId, @enabled, @reason, SYSUTCDATETIME(), @userId, SYSUTCDATETIME());
        """, new { tenantId, enabled, reason, userId });

    public Task CancelActiveRunsAsync(long tenantId, string reason, DateTime now) => ExecAsync("""
        UPDATE ai.AgentRun SET Status = N'CANCELLED', Outcome = N'KILL_SWITCH', Error = @reason, FinishedAt = @now, LockedUntil = NULL, UpdatedAt = @now
        WHERE TenantId = @tenantId AND Status IN (N'QUEUED', N'RUNNING')
        """, new { tenantId, reason = Cut(reason, 2000), now });

    // ================================================================== tool registry
    public async Task SyncToolsAsync(IEnumerable<ToolDefinition> tools)
    {
        var list = tools.ToList();
        foreach (var t in list)
            await ExecAsync("""
                UPDATE ai.Tool SET ToolName = @Name, Description = @Description, Domain = @Domain, InputSchema = @InputSchema, OutputSchema = @OutputSchema,
                    RequiredPermission = @RequiredPermission, RiskLevel = @Risk, ActionCategory = @Category, SupportsDryRun = @SupportsDryRun, IsActive = 1,
                    UpdatedAt = SYSUTCDATETIME()
                WHERE ToolCode = @Code;
                IF @@ROWCOUNT = 0
                    INSERT ai.Tool(ToolCode, ToolName, Description, Domain, InputSchema, OutputSchema, RequiredPermission, RiskLevel, ActionCategory, SupportsDryRun)
                    VALUES (@Code, @Name, @Description, @Domain, @InputSchema, @OutputSchema, @RequiredPermission, @Risk, @Category, @SupportsDryRun);
                """, new { t.Code, t.Name, t.Description, t.Domain, t.InputSchema, t.OutputSchema, t.RequiredPermission, t.Risk, t.Category, t.SupportsDryRun });
        var codes = list.Select(t => t.Code).ToList();
        await ExecAsync("UPDATE ai.Tool SET IsActive = 0, UpdatedAt = SYSUTCDATETIME() WHERE IsActive = 1 AND ToolCode NOT IN @codes",
            new { codes = codes.Count == 0 ? [""] : codes });
    }

    private const string ToolSettingSelect = """
        SELECT t.ToolCode, s.IsEnabled, s.AlwaysRequireApproval, s.MaxCallsPerHour
        FROM ai.ToolSetting s JOIN ai.Tool t ON t.Id = s.ToolId
        """;

    public Task<ToolSettingRow?> ToolSettingAsync(long tenantId, string toolCode) =>
        FirstAsync<ToolSettingRow>(ToolSettingSelect + " WHERE s.TenantId = @tenantId AND t.ToolCode = @toolCode", new { tenantId, toolCode });

    public async Task<IReadOnlyList<ToolSettingRow>> ToolSettingsAsync(long tenantId) =>
        (await QueryAsync<ToolSettingRow>(ToolSettingSelect + " WHERE s.TenantId = @tenantId", new { tenantId })).ToList();

    public Task UpsertToolSettingAsync(long tenantId, string toolCode, ToolSettingInput input, long userId) => ExecAsync("""
        DECLARE @toolId bigint = (SELECT Id FROM ai.Tool WHERE ToolCode = @toolCode);
        UPDATE ai.ToolSetting WITH (UPDLOCK, HOLDLOCK)
        SET IsEnabled = @IsEnabled, AlwaysRequireApproval = @AlwaysRequireApproval, MaxCallsPerHour = @MaxCallsPerHour, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE TenantId = @tenantId AND ToolId = @toolId;
        IF @@ROWCOUNT = 0
            INSERT ai.ToolSetting(TenantId, ToolId, IsEnabled, AlwaysRequireApproval, MaxCallsPerHour, UpdatedAt, UpdatedBy)
            VALUES (@tenantId, @toolId, @IsEnabled, @AlwaysRequireApproval, @MaxCallsPerHour, SYSUTCDATETIME(), @userId);
        """, new { tenantId, toolCode, input.IsEnabled, input.AlwaysRequireApproval, input.MaxCallsPerHour, userId });

    public Task<int> ToolCallsSinceAsync(long tenantId, string toolCode, DateTime since) => ScalarAsync<int>("""
        SELECT COUNT(*) FROM ai.ToolExecution WHERE TenantId = @tenantId AND ToolCode = @toolCode AND CreatedAt >= @since AND Status <> N'DENIED'
        """, new { tenantId, toolCode, since });

    public async Task<IReadOnlyDictionary<string, (int Calls, int Failures)>> ToolStatsAsync(long tenantId, DateTime since) =>
        (await QueryAsync<KeyCount2>("""
            SELECT ToolCode AS [Key], COUNT(*) AS A, SUM(CASE WHEN Status IN (N'FAILED', N'DENIED') THEN 1 ELSE 0 END) AS B
            FROM ai.ToolExecution WHERE TenantId = @tenantId AND CreatedAt >= @since GROUP BY ToolCode
            """, new { tenantId, since })).ToDictionary(r => r.Key, r => (r.A, r.B));

    public async Task<IReadOnlyDictionary<string, int>> ToolUsageByAgentsAsync(long tenantId) =>
        SqlCompat.Legacy ? await ToolUsageByAgentsLegacyAsync(tenantId) :
        (await QueryAsync<KeyCount2>("""
            SELECT CAST(j.value AS nvarchar(80)) AS [Key], COUNT(DISTINCT a.Id) AS A, 0 AS B
            FROM ai.Agent a JOIN ai.AgentVersion v ON v.Id = a.CurrentVersionId CROSS APPLY OPENJSON(v.AllowedToolsJson) j
            WHERE a.TenantId = @tenantId AND a.IsDeleted = 0 AND a.Status <> N'RETIRED'
            GROUP BY CAST(j.value AS nvarchar(80))
            """, new { tenantId })).ToDictionary(r => r.Key, r => r.A);

    /// <summary>SQL Server 2014 (no OPENJSON): the same count, reading each agent's tool list in C#.</summary>
    private async Task<IReadOnlyDictionary<string, int>> ToolUsageByAgentsLegacyAsync(long tenantId)
    {
        var rows = await QueryAsync<(long AgentId, string? Tools)>("""
            SELECT a.Id, v.AllowedToolsJson
            FROM ai.Agent a JOIN ai.AgentVersion v ON v.Id = a.CurrentVersionId
            WHERE a.TenantId = @tenantId AND a.IsDeleted = 0 AND a.Status <> N'RETIRED'
            """, new { tenantId });
        var agents = new Dictionary<string, HashSet<long>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (agentId, tools) in rows)
        {
            if (string.IsNullOrWhiteSpace(tools)) continue;
            using var doc = JsonDocument.Parse(tools);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) continue;
            foreach (var t in doc.RootElement.EnumerateArray())
            {
                var code = t.ValueKind == JsonValueKind.String ? t.GetString() : t.GetRawText();
                if (string.IsNullOrEmpty(code)) continue;
                if (code.Length > 80) code = code[..80];
                (agents.TryGetValue(code, out var set) ? set : agents[code] = []).Add(agentId);
            }
        }
        return agents.ToDictionary(kv => kv.Key, kv => kv.Value.Count, StringComparer.OrdinalIgnoreCase);
    }

    public Task<ToolExecRow?> ToolExecByKeyAsync(long tenantId, string key) => FirstAsync<ToolExecRow>("""
        SELECT Id, Status, OutputJson, ProposalId FROM ai.ToolExecution WHERE TenantId = @tenantId AND IdempotencyKey = @key
        """, new { tenantId, key });

    /// <summary>The idempotency key is stored only on the first record that uses it (later records of the same call keep the audit trail without the key).</summary>
    public Task InsertToolExecAsync(ToolExecRecord r) => ExecAsync("""
        INSERT ai.ToolExecution(TenantId, RunId, StepId, AgentId, ExecutedBy, ToolCode, InputJson, OutputJson, Status, PolicyDecision, PolicyReason, ProposalId,
            IdempotencyKey, DurationMs)
        SELECT @TenantId, @RunId, @StepId, @AgentId, @ExecutedBy, @ToolCode, @InputJson, @OutputJson, @Status, @PolicyDecision, @PolicyReason, @ProposalId,
            CASE WHEN @IdempotencyKey IS NULL OR EXISTS (SELECT 1 FROM ai.ToolExecution x WITH (UPDLOCK, HOLDLOCK) WHERE x.TenantId = @TenantId AND x.IdempotencyKey = @IdempotencyKey)
                 THEN NULL ELSE @IdempotencyKey END,
            @DurationMs
        """, new
        {
            r.TenantId, r.RunId, r.StepId, r.AgentId, r.ExecutedBy, ToolCode = Cut(r.ToolCode, 80), r.InputJson, r.OutputJson, r.Status,
            PolicyDecision = Cut(r.PolicyDecision, 30), PolicyReason = Cut(r.PolicyReason, 500), r.ProposalId, IdempotencyKey = Cut(r.IdempotencyKey, 200), r.DurationMs,
        });

    public Task<long> InsertAgentProposalAsync(long tenantId, long? runId, long? stepId, long? agentId, long userId, string toolCode, string? title, string? rationale,
        string payloadJson, string requiredPermission, string targetEntity, string risk, string? policyReason) => ScalarAsync<long>("""
        INSERT ai.ActionProposal(TenantId, ConversationId, UserId, ActionType, TargetEntity, Title, Rationale, PayloadJson, RequiredPermission, Status, CreatedBy,
            RunId, StepId, AgentId, ToolCode, RiskLevel, PolicyReason)
        OUTPUT INSERTED.Id
        VALUES (@tenantId, NULL, @userId, N'AGENT_TOOL', @targetEntity, @title, @rationale, @payloadJson, @requiredPermission, N'PROPOSED', @userId,
            @runId, @stepId, @agentId, @toolCode, @risk, @policyReason)
        """, new
        {
            tenantId, runId, stepId, agentId, userId, toolCode, title = Cut(title, 255), rationale, payloadJson, requiredPermission,
            targetEntity = Cut(targetEntity, 100), risk, policyReason = Cut(policyReason, 500),
        });

    public Task<long> InsertGateProposalAsync(long tenantId, long runId, long stepId, string title, string? body, string requiredPermission) => ScalarAsync<long>("""
        INSERT ai.ActionProposal(TenantId, ConversationId, UserId, ActionType, TargetEntity, Title, Rationale, PayloadJson, RequiredPermission, Status, RunId, StepId,
            RiskLevel, PolicyReason)
        OUTPUT INSERTED.Id
        VALUES (@tenantId, NULL, NULL, N'WORKFLOW_GATE', N'ai.AgentRun', @title, @body, @gateJson,
            @requiredPermission, N'PROPOSED', @runId, @stepId, N'MEDIUM', N'Bước phê duyệt của quy trình tự động')
        """, new { tenantId, runId, stepId, title = Cut(title, 255), body, requiredPermission, gateJson = JsonSerializer.Serialize(new { runId, stepId }) });

    // ================================================================== gateway: usage, cache, cost
    public async Task<(long Tokens, decimal Cost)> AgentUsageAsync(long agentId, DateTime since)
    {
        var r = await FirstAsync<SumRow>("""
            SELECT CAST(ISNULL(SUM(CAST(TokensIn AS bigint) + TokensOut), 0) AS bigint) AS Tokens, CAST(ISNULL(SUM(Cost), 0) AS decimal(19,4)) AS Cost
            FROM ai.UsageLog WHERE AgentId = @agentId AND CreatedAt >= @since
            """, new { agentId, since });
        return (r!.Tokens, r.Cost);
    }

    public async Task<(long Tokens, decimal Cost)> TenantUsageAsync(long tenantId, DateTime since)
    {
        var r = await FirstAsync<SumRow>("""
            SELECT CAST(ISNULL(SUM(CAST(TokensIn AS bigint) + TokensOut), 0) AS bigint) AS Tokens, CAST(ISNULL(SUM(Cost), 0) AS decimal(19,4)) AS Cost
            FROM ai.UsageLog WHERE TenantId = @tenantId AND AgentId IS NOT NULL AND CreatedAt >= @since
            """, new { tenantId, since });
        return (r!.Tokens, r.Cost);
    }

    public Task AddUsageAsync(UsageEntry e) => ExecAsync("""
        INSERT ai.UsageLog(TenantId, ProviderId, UserId, Model, Feature, TokensIn, TokensOut, Cost, AgentId, RunId, ProjectId, DepartmentId, CacheHit)
        VALUES (@TenantId, @ProviderId, @UserId, @Model, @Feature, @TokensIn, @TokensOut, @Cost, @AgentId, @RunId, @ProjectId, @DepartmentId, @CacheHit);
        UPDATE ai.UsageBudget SET UsedTokens = UsedTokens + @TokensIn + @TokensOut, UsedCost = UsedCost + @Cost, UpdatedAt = SYSUTCDATETIME()
        WHERE TenantId = @TenantId AND CompanyId IS NULL AND PeriodMonth = @Period;
        """, new
        {
            e.TenantId, e.ProviderId, e.UserId, Model = Cut(e.Model, 100)!, Feature = Cut(e.Feature, 50)!, e.TokensIn, e.TokensOut, e.Cost, e.AgentId, e.RunId,
            e.ProjectId, e.DepartmentId, e.CacheHit, e.Period,
        });

    public Task<string?> CacheGetAsync(long tenantId, string key, DateTime now) => FirstAsync<string>("""
        UPDATE ai.LlmCache SET Hits = Hits + 1 OUTPUT INSERTED.ResponseJson
        WHERE TenantId = @tenantId AND CacheKey = @key AND ExpiresAt > @now
        """, new { tenantId, key, now });

    public Task CachePutAsync(long tenantId, string key, string json, DateTime expiresAt) => ExecAsync("""
        UPDATE ai.LlmCache WITH (UPDLOCK, HOLDLOCK) SET ResponseJson = @json, ExpiresAt = @expiresAt, CreatedAt = SYSUTCDATETIME()
        WHERE TenantId = @tenantId AND CacheKey = @key;
        IF @@ROWCOUNT = 0 INSERT ai.LlmCache(TenantId, CacheKey, ResponseJson, ExpiresAt) VALUES (@tenantId, @key, @json, @expiresAt);
        DELETE TOP (100) FROM ai.LlmCache WHERE TenantId = @tenantId AND ExpiresAt < SYSUTCDATETIME();
        """, new { tenantId, key, json, expiresAt });

    public async Task<IReadOnlyList<CostRow>> CostAsync(long tenantId, DateTime from, DateTime to, string groupBy)
    {
        // whitelisted grouping expressions – never user text
        var (key, label) = groupBy switch
        {
            "department" => ("ISNULL(CAST(d.Id AS nvarchar(30)), N'-')", "d.DepartmentName"),
            "project" => ("ISNULL(p.ProjectCode, N'-')", "p.ProjectName"),
            "model" => ("l.Model", "CAST(NULL AS nvarchar(255))"),
            "day" => ("CONVERT(nvarchar(10), CAST(l.CreatedAt AS date), 23)", "CAST(NULL AS nvarchar(255))"),
            _ => ("ISNULL(ag.AgentCode, N'CHAT')", "ISNULL(ag.AgentName, N'Trợ lý AI (hội thoại)')"),
        };
        return (await QueryAsync<CostRow>($"""
            SELECT CAST({key} AS nvarchar(100)) AS [Key], CAST(MAX({label}) AS nvarchar(255)) AS Label, COUNT(*) AS Calls,
                   CAST(SUM(CAST(l.TokensIn AS bigint)) AS bigint) AS TokensIn, CAST(SUM(CAST(l.TokensOut AS bigint)) AS bigint) AS TokensOut,
                   CAST(SUM(l.Cost) AS decimal(19,4)) AS Cost, SUM(CAST(l.CacheHit AS int)) AS CacheHits
            FROM ai.UsageLog l
            LEFT JOIN ai.Agent ag ON ag.Id = l.AgentId
            LEFT JOIN core.AppUser u ON u.Id = l.UserId
            LEFT JOIN core.Department d ON d.Id = COALESCE(l.DepartmentId, u.DepartmentId)
            LEFT JOIN prj.Project p ON p.Id = l.ProjectId
            WHERE l.TenantId = @tenantId AND l.CreatedAt >= @from AND l.CreatedAt < @to
            GROUP BY {key}
            ORDER BY SUM(l.Cost) DESC
            """, new { tenantId, from, to })).ToList();
    }

    // ================================================================== knowledge & memory
    public async Task<IReadOnlyList<KnowledgeHit>> SearchKnowledgeAsync(long tenantId, IReadOnlyList<string> terms, string? domain, int take)
    {
        var p = new DynamicParameters(new { tenantId, domain, take });
        var parts = new List<string>();
        for (var i = 0; i < terms.Count && i < 8; i++)
        {
            p.Add("t" + i, Like(terms[i]));
            parts.Add($"CASE WHEN c.Content LIKE @t{i} THEN 1 ELSE 0 END + CASE WHEN d.Title LIKE @t{i} THEN 2 ELSE 0 END");
        }
        if (parts.Count == 0) return [];
        return (await QueryAsync<KnowledgeHit>($"""
            SELECT TOP (@take) x.DocumentId, x.Title, x.ChunkNo, x.Content, x.Score FROM (
                SELECT d.Id AS DocumentId, d.Title, c.ChunkNo, c.Content, ({string.Join(" + ", parts)}) AS Score
                FROM ai.KnowledgeChunk c JOIN ai.KnowledgeDocument d ON d.Id = c.DocumentId
                WHERE c.TenantId = @tenantId AND d.IsDeleted = 0 AND d.IsActive = 1 AND (@domain IS NULL OR d.Domain = @domain OR d.Domain = N'GENERAL')
            ) x WHERE x.Score > 0
            ORDER BY x.Score DESC, x.DocumentId, x.ChunkNo
            """, p)).ToList();
    }

    public async Task<IReadOnlyList<KnowledgeListItem>> KnowledgeListAsync(long tenantId) => (await QueryAsync<KnowledgeListItem>("""
        SELECT d.Id, d.Title, d.Domain, d.Tags, d.IsActive, d.VersionNo, (SELECT COUNT(*) FROM ai.KnowledgeChunk c WHERE c.DocumentId = d.Id) AS Chunks,
               COALESCE(d.UpdatedAt, d.CreatedAt) AS UpdatedAt
        FROM ai.KnowledgeDocument d WHERE d.TenantId = @tenantId AND d.IsDeleted = 0 ORDER BY d.Domain, d.Title
        """, new { tenantId })).ToList();

    public Task<KnowledgeDetail?> KnowledgeAsync(long tenantId, long id) => FirstAsync<KnowledgeDetail>($"""
        SELECT Id, Title, Domain, Content, Tags, IsActive, VersionNo, {RowVersionB64("RowVersion")} AS RowVersion
        FROM ai.KnowledgeDocument WHERE TenantId = @tenantId AND Id = @id AND IsDeleted = 0
        """, new { tenantId, id });

    public Task<long> InsertKnowledgeAsync(long tenantId, string title, string domain, string content, string? tags, bool isActive, long userId) => ScalarAsync<long>("""
        INSERT ai.KnowledgeDocument(TenantId, Title, Domain, Content, Tags, IsActive, CreatedBy) OUTPUT INSERTED.Id
        VALUES (@tenantId, @title, @domain, @content, @tags, @isActive, @userId)
        """, new { tenantId, title, domain, content, tags, isActive, userId });

    public async Task<bool> UpdateKnowledgeAsync(long id, string title, string domain, string content, string? tags, bool isActive, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE ai.KnowledgeDocument SET Title = @title, Domain = @domain, Content = @content, Tags = @tags, IsActive = @isActive, VersionNo = VersionNo + 1,
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion
            """, new { id, title, domain, content, tags, isActive, rowVersion, userId }) == 1;

    public async Task ReplaceChunksAsync(long tenantId, long documentId, IReadOnlyList<string> chunks)
    {
        await ExecAsync("DELETE FROM ai.KnowledgeChunk WHERE DocumentId = @documentId", new { documentId });
        for (var i = 0; i < chunks.Count; i++)
            await ExecAsync("INSERT ai.KnowledgeChunk(TenantId, DocumentId, ChunkNo, Content) VALUES (@tenantId, @documentId, @no, @content)",
                new { tenantId, documentId, no = i + 1, content = Cut(chunks[i], 4000) });
    }

    public Task DeleteKnowledgeAsync(long id, long userId) => ExecAsync("""
        UPDATE ai.KnowledgeDocument SET IsDeleted = 1, IsActive = 0, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id;
        DELETE FROM ai.KnowledgeChunk WHERE DocumentId = @id;
        """, new { id, userId });

    private const string MemorySelect = """
        SELECT Id, Scope, ScopeKey, MemoryKey, Content, SourceRunId, ExpiresAt, COALESCE(UpdatedAt, CreatedAt) AS UpdatedAt FROM ai.AgentMemory
        """;

    public async Task<IReadOnlyList<MemoryDto>> RecallMemoryAsync(long agentId, string scope, string scopeKey, string? key, DateTime now) =>
        (await QueryAsync<MemoryDto>("SELECT TOP (20) * FROM (" + MemorySelect + """
             WHERE AgentId = @agentId AND Scope = @scope AND ScopeKey = @scopeKey AND (@key IS NULL OR MemoryKey = @key) AND ExpiresAt > @now AND IsDeleted = 0
            ) m ORDER BY m.UpdatedAt DESC
            """, new { agentId, scope, scopeKey, key, now })).ToList();

    public Task SaveMemoryAsync(long tenantId, long agentId, string scope, string scopeKey, string key, string content, long? runId, DateTime expiresAt) => ExecAsync("""
        UPDATE ai.AgentMemory WITH (UPDLOCK, HOLDLOCK) SET Content = @content, SourceRunId = @runId, ExpiresAt = @expiresAt, UpdatedAt = SYSUTCDATETIME()
        WHERE AgentId = @agentId AND Scope = @scope AND ScopeKey = @scopeKey AND MemoryKey = @key AND IsDeleted = 0;
        IF @@ROWCOUNT = 0
            INSERT ai.AgentMemory(TenantId, AgentId, Scope, ScopeKey, MemoryKey, Content, SourceRunId, ExpiresAt)
            VALUES (@tenantId, @agentId, @scope, @scopeKey, @key, @content, @runId, @expiresAt);
        """, new { tenantId, agentId, scope, scopeKey = Cut(scopeKey, 100), key = Cut(key, 150), content = Cut(content, 4000), runId, expiresAt });

    public async Task<IReadOnlyList<MemoryDto>> MemoryOfAgentAsync(long agentId, DateTime now) =>
        (await QueryAsync<MemoryDto>("SELECT TOP (200) * FROM (" + MemorySelect + """
             WHERE AgentId = @agentId AND IsDeleted = 0 AND ExpiresAt > @now) m ORDER BY m.UpdatedAt DESC
            """, new { agentId, now })).ToList();

    public async Task<bool> DeleteMemoryAsync(long agentId, long memoryId) => await ExecAsync(
        "UPDATE ai.AgentMemory SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME() WHERE Id = @memoryId AND AgentId = @agentId AND IsDeleted = 0",
        new { agentId, memoryId }) == 1;

    // ================================================================== agents
    private const string AgentSelect = """
        SELECT Id, TenantId, AgentCode, AgentName, Description, BusinessDomain, IdentityUserId, OwnerDepartmentId, CurrentVersionId, ExecutionLevel, Status,
               StatusReason, RowVersion, CreatedAt
        FROM ai.Agent
        """;

    public Task<AgentRow?> AgentAsync(long tenantId, long id) =>
        FirstAsync<AgentRow>(AgentSelect + " WHERE TenantId = @tenantId AND Id = @id AND IsDeleted = 0", new { tenantId, id });

    public Task<AgentRow?> AgentByCodeAsync(long tenantId, string code) =>
        FirstAsync<AgentRow>(AgentSelect + " WHERE TenantId = @tenantId AND AgentCode = @code AND IsDeleted = 0", new { tenantId, code });

    public Task<AgentVersionRow?> VersionAsync(long tenantId, long versionId) => FirstAsync<AgentVersionRow>("""
        SELECT v.Id, v.AgentId, v.VersionNo, v.SystemInstructions, v.ProviderId, v.ModelTier, v.ModelOverride, v.AllowedToolsJson, v.AllowedDelegatesJson,
               v.ApprovalRulesJson, v.MaxSteps, v.MaxToolCalls, v.TimeoutSeconds, v.MaxRunsPerHour, v.MonthlyTokenLimit, v.MonthlyCostLimit, v.MemoryEnabled,
               v.MemoryRetentionDays, v.MinEvalAccuracy, v.MinToolSuccess, v.MaxHallucinationRate, v.MinEvalCases, v.ChangeNote, v.CreatedAt,
               u.FullName AS CreatedByName
        FROM ai.AgentVersion v LEFT JOIN core.AppUser u ON u.Id = v.CreatedBy
        WHERE v.TenantId = @tenantId AND v.Id = @versionId
        """, new { tenantId, versionId });

    public async Task<IReadOnlyList<AgentVersionSummary>> VersionsAsync(long agentId, long? currentVersionId) => (await QueryAsync<AgentVersionSummary>("""
        SELECT v.Id, v.VersionNo, v.ModelTier, v.ChangeNote, v.CreatedAt, u.FullName AS CreatedByName,
               CAST(CASE WHEN v.Id = @currentVersionId THEN 1 ELSE 0 END AS bit) AS IsCurrent
        FROM ai.AgentVersion v LEFT JOIN core.AppUser u ON u.Id = v.CreatedBy
        WHERE v.AgentId = @agentId ORDER BY v.VersionNo DESC
        """, new { agentId, currentVersionId })).ToList();

    public async Task<PagedResult<AgentListItem>> ListAgentsAsync(long tenantId, AgentQuery q, DateTime dayStart, DateTime monthStart, DateTime since24h)
    {
        const string where = """
            WHERE a.TenantId = @tenantId AND a.IsDeleted = 0 AND (@status IS NULL OR a.Status = @status) AND (@domain IS NULL OR a.BusinessDomain = @domain)
              AND (@search IS NULL OR a.AgentCode LIKE @search OR a.AgentName LIKE @search)
            """;
        var args = new { tenantId, status = q.Status, domain = q.Domain, search = Like(q.Search), dayStart, monthStart, since24h, q.Offset, q.PageSize };
        var total = await ScalarAsync<long>("SELECT COUNT(*) FROM ai.Agent a " + where, args);
        var items = await QueryAsync<AgentListItem>($"""
            SELECT a.Id, a.AgentCode, a.AgentName, a.BusinessDomain, a.Status, a.ExecutionLevel, v.VersionNo, v.ModelTier,
                   (SELECT COUNT(*) FROM ai.AgentRun r WHERE r.AgentId = a.Id AND r.CreatedAt >= @dayStart AND r.IsDryRun = 0) AS RunsToday,
                   (SELECT COUNT(*) FROM ai.AgentRun r WHERE r.AgentId = a.Id AND r.Status IN (N'QUEUED', N'RUNNING', N'WAITING_APPROVAL')) AS RunningRuns,
                   (SELECT COUNT(*) FROM ai.AgentRun r WHERE r.AgentId = a.Id AND r.CreatedAt >= @since24h AND r.IsDryRun = 0
                        AND r.Status IN (N'FAILED', N'TIMED_OUT', N'ESCALATED')) AS FailedRuns24h,
                   CAST((SELECT ISNULL(SUM(l.Cost), 0) FROM ai.UsageLog l WHERE l.AgentId = a.Id AND l.CreatedAt >= @monthStart) AS decimal(19,4)) AS CostMonth,
                   (SELECT MAX(r.CreatedAt) FROM ai.AgentRun r WHERE r.AgentId = a.Id) AS LastRunAt
            FROM ai.Agent a LEFT JOIN ai.AgentVersion v ON v.Id = a.CurrentVersionId
            {where}
            ORDER BY a.AgentCode OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, args);
        return new PagedResult<AgentListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<long> InsertIdentityUserAsync(long tenantId, long companyId, string userName, string fullName, string email, string passwordHash, long createdBy) =>
        ScalarAsync<long>("""
            DECLARE @ids TABLE (Id bigint);
            INSERT core.AppUser(TenantId, UserName, Email, NormalizedEmail, PasswordHash, FullName, UserType, DefaultCompanyId, Status, CreatedBy)
            OUTPUT INSERTED.Id INTO @ids
            VALUES (@tenantId, @userName, @email, UPPER(@email), @passwordHash, @fullName, N'SYSTEM', @companyId, N'ACTIVE', @createdBy);
            DECLARE @id bigint = (SELECT Id FROM @ids);
            INSERT core.UserCompany(TenantId, UserId, CompanyId, IsDefault, CreatedBy) VALUES (@tenantId, @id, @companyId, 1, @createdBy);
            SELECT @id;
            """, new { tenantId, companyId, userName = Cut(userName, 100), fullName = Cut(fullName, 150), email, passwordHash, createdBy });

    public Task<long> InsertAgentAsync(long tenantId, string code, string name, string? description, string domain, long identityUserId, long? departmentId, long userId) =>
        ScalarAsync<long>("""
            INSERT ai.Agent(TenantId, AgentCode, AgentName, Description, BusinessDomain, IdentityUserId, OwnerDepartmentId, CreatedBy) OUTPUT INSERTED.Id
            VALUES (@tenantId, @code, @name, @description, @domain, @identityUserId, @departmentId, @userId)
            """, new { tenantId, code, name, description, domain, identityUserId, departmentId, userId });

    public Task<long> InsertVersionAsync(long tenantId, long agentId, AgentVersionInput v, string toolsJson, string? delegatesJson, string? rulesJson, long userId) =>
        ScalarAsync<long>("""
            INSERT ai.AgentVersion(TenantId, AgentId, VersionNo, SystemInstructions, ProviderId, ModelTier, ModelOverride, AllowedToolsJson, AllowedDelegatesJson,
                ApprovalRulesJson, MaxSteps, MaxToolCalls, TimeoutSeconds, MaxRunsPerHour, MonthlyTokenLimit, MonthlyCostLimit, MemoryEnabled, MemoryRetentionDays,
                MinEvalAccuracy, MinToolSuccess, MaxHallucinationRate, MinEvalCases, ChangeNote, CreatedBy)
            OUTPUT INSERTED.Id
            SELECT @tenantId, @agentId, ISNULL(MAX(VersionNo), 0) + 1, @SystemInstructions, @ProviderId, @ModelTier, @ModelOverride, @toolsJson, @delegatesJson,
                @rulesJson, @MaxSteps, @MaxToolCalls, @TimeoutSeconds, @MaxRunsPerHour, @MonthlyTokenLimit, @MonthlyCostLimit, @MemoryEnabled, @MemoryRetentionDays,
                @MinEvalAccuracy, @MinToolSuccess, @MaxHallucinationRate, @MinEvalCases, @ChangeNote, @userId
            FROM ai.AgentVersion WITH (UPDLOCK, HOLDLOCK) WHERE AgentId = @agentId
            """, new
            {
                tenantId, agentId, v.SystemInstructions, v.ProviderId, v.ModelTier, v.ModelOverride, toolsJson, delegatesJson, rulesJson, v.MaxSteps, v.MaxToolCalls,
                v.TimeoutSeconds, v.MaxRunsPerHour, v.MonthlyTokenLimit, v.MonthlyCostLimit, v.MemoryEnabled, v.MemoryRetentionDays, v.MinEvalAccuracy,
                v.MinToolSuccess, v.MaxHallucinationRate, v.MinEvalCases, v.ChangeNote, userId,
            });

    public Task SetCurrentVersionAsync(long agentId, long versionId, long userId) => ExecAsync(
        "UPDATE ai.Agent SET CurrentVersionId = @versionId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @agentId",
        new { agentId, versionId, userId });

    public async Task<bool> UpdateAgentAsync(long id, string name, string? description, long? departmentId, byte[] rowVersion, long userId) => await ExecAsync("""
        UPDATE ai.Agent SET AgentName = @name, Description = @description, OwnerDepartmentId = @departmentId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion
        """, new { id, name, description, departmentId, rowVersion, userId }) == 1;

    public Task SetExecutionLevelAsync(long id, string level, long userId) => ExecAsync(
        "UPDATE ai.Agent SET ExecutionLevel = @level, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id", new { id, level, userId });

    public Task SetAgentStatusAsync(long id, string status, string? reason, long userId) => ExecAsync(
        "UPDATE ai.Agent SET Status = @status, StatusReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id",
        new { id, status, reason, userId });

    public Task CancelAgentRunsAsync(long agentId, string reason, DateTime now) => ExecAsync("""
        DECLARE @runs TABLE (Id bigint);
        UPDATE ai.AgentRun SET Status = N'CANCELLED', Error = @reason, FinishedAt = @now, LockedUntil = NULL, UpdatedAt = @now
        OUTPUT INSERTED.Id INTO @runs
        WHERE AgentId = @agentId AND Status IN (N'QUEUED', N'RUNNING', N'WAITING_APPROVAL');
        UPDATE ai.ActionProposal SET Status = N'REJECTED', ResultJson = @reasonJson, UpdatedAt = @now
        WHERE RunId IN (SELECT Id FROM @runs) AND Status = N'PROPOSED';
        """, new { agentId, reason = Cut(reason, 2000), reasonJson = ReasonJson(Cut(reason, 2000)), now });

    public Task SetIdentityLockedAsync(long userId, bool locked, long updatedBy) => ExecAsync("""
        UPDATE core.AppUser SET IsLocked = @locked, SecurityStamp = NEWID(), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @updatedBy
        WHERE Id = @userId AND UserType = N'SYSTEM'
        """, new { userId, locked, updatedBy });

    public async Task<(string UserName, bool IsLocked)> IdentityInfoAsync(long userId)
    {
        var r = await FirstAsync<IdentityRow>("SELECT UserName, IsLocked FROM core.AppUser WHERE Id = @userId", new { userId });
        return (r?.UserName ?? "", r?.IsLocked ?? true);
    }

    public async Task<IReadOnlyList<RoleAssignmentDto>> IdentityRolesAsync(long tenantId, long userId) => (await QueryAsync<RoleAssignmentDto>("""
        SELECT a.Id, a.UserId, a.GroupId, a.RoleId, r.RoleCode, r.RoleName, a.ScopeType, a.CompanyId, a.BranchId, a.DepartmentId, a.ProjectId,
               COALESCE(pr.ProjectCode + N' – ' + pr.ProjectName, c.CompanyName, b.BranchName, d.DepartmentName) AS ScopeLabel, a.ValidFrom, a.ValidTo
        FROM core.RoleAssignment a
        JOIN core.Role r ON r.Id = a.RoleId
        LEFT JOIN core.Company c ON c.Id = a.CompanyId
        LEFT JOIN core.Branch b ON b.Id = a.BranchId
        LEFT JOIN core.Department d ON d.Id = a.DepartmentId
        LEFT JOIN prj.Project pr ON pr.Id = a.ProjectId
        WHERE a.TenantId = @tenantId AND a.UserId = @userId AND a.IsDeleted = 0 ORDER BY r.RoleName
        """, new { tenantId, userId })).ToList();

    public async Task<IReadOnlyList<string>> RolePermissionsAsync(long roleId) => (await QueryAsync<string>("""
        SELECT p.PermissionCode FROM core.RolePermission rp JOIN core.Permission p ON p.Id = rp.PermissionId WHERE rp.RoleId = @roleId
        """, new { roleId })).ToList();

    public Task<long?> RoleByCodeAsync(long tenantId, string roleCode) => FirstAsync<long?>(
        "SELECT Id FROM core.Role WHERE TenantId = @tenantId AND RoleCode = @roleCode AND IsDeleted = 0", new { tenantId, roleCode });

    public Task<string?> DepartmentNameAsync(long tenantId, long departmentId) => FirstAsync<string>(
        "SELECT DepartmentName FROM core.Department WHERE TenantId = @tenantId AND Id = @departmentId AND IsDeleted = 0", new { tenantId, departmentId });

    public Task<long?> IdentityCompanyAsync(long userId) => FirstAsync<long?>("""
        SELECT COALESCE(u.DefaultCompanyId, (SELECT TOP (1) uc.CompanyId FROM core.UserCompany uc WHERE uc.UserId = u.Id ORDER BY uc.IsDefault DESC, uc.Id))
        FROM core.AppUser u WHERE u.Id = @userId
        """, new { userId });

    public Task<long> DefaultCompanyAsync(long tenantId) => ScalarAsync<long>(
        "SELECT TOP (1) Id FROM core.Company WHERE TenantId = @tenantId AND IsDeleted = 0 ORDER BY Id", new { tenantId });

    public Task<int> RunsSinceAsync(long agentId, DateTime since) => ScalarAsync<int>("""
        SELECT COUNT(*) FROM ai.AgentRun WHERE AgentId = @agentId AND CreatedAt >= @since AND IsDryRun = 0 AND TriggerType <> N'DELEGATION'
            AND NOT (Status = N'CANCELLED' AND Outcome = N'RATE_LIMITED')
        """, new { agentId, since });

    public async Task<AgentMetrics> AgentMetricsAsync(long agentId, string agentCode, int days, DateTime since)
    {
        var m = (await FirstAsync<MetricsRow>("""
            WITH runs AS (
                SELECT r.Id, r.Status, r.HumanIntervention, r.Feedback, r.StartedAt, r.FinishedAt
                FROM ai.AgentRun r
                WHERE r.CreatedAt >= @since AND r.IsDryRun = 0 AND r.Status IN (N'SUCCEEDED', N'FAILED', N'TIMED_OUT', N'ESCALATED')
                  AND (r.AgentId = @agentId OR EXISTS (SELECT 1 FROM ai.AgentRunStep s WHERE s.RunId = r.Id AND s.AgentId = @agentId))
            )
            SELECT
                (SELECT COUNT(*) FROM runs) AS Runs,
                (SELECT COUNT(*) FROM runs WHERE Status = N'SUCCEEDED') AS Completed,
                (SELECT COUNT(*) FROM runs WHERE Status IN (N'FAILED', N'TIMED_OUT')) AS Failed,
                (SELECT COUNT(*) FROM runs WHERE Status = N'ESCALATED') AS Escalated,
                (SELECT COUNT(*) FROM runs WHERE HumanIntervention = 1) AS Human,
                (SELECT COUNT(*) FROM runs WHERE Status = N'SUCCEEDED' AND HumanIntervention = 0) AS Autonomous,
                (SELECT COUNT(*) FROM runs WHERE Feedback IS NOT NULL) AS FeedbackCount,
                (SELECT COUNT(*) FROM runs WHERE Feedback = N'CORRECT') AS Correct,
                (SELECT COUNT(*) FROM runs r2 WHERE r2.Feedback = N'HALLUCINATION'
                    OR EXISTS (SELECT 1 FROM ai.ToolExecution t WHERE t.RunId = r2.Id AND t.PolicyDecision = N'UNGROUNDED_REFERENCE')) AS Hallucinated,
                (SELECT AVG(CAST(DATEDIFF(millisecond, StartedAt, FinishedAt) AS bigint)) FROM runs WHERE StartedAt IS NOT NULL AND FinishedAt IS NOT NULL) AS AvgMs,
                (SELECT COUNT(*) FROM ai.ToolExecution t WHERE t.AgentId = @agentId AND t.CreatedAt >= @since AND t.Status <> N'SIMULATED') AS ToolCalls,
                (SELECT COUNT(*) FROM ai.ToolExecution t WHERE t.AgentId = @agentId AND t.CreatedAt >= @since AND t.Status IN (N'FAILED', N'DENIED')) AS ToolFailures,
                CAST((SELECT ISNULL(SUM(CAST(l.TokensIn AS bigint)), 0) FROM ai.UsageLog l WHERE l.AgentId = @agentId AND l.CreatedAt >= @since) AS bigint) AS TokensIn,
                CAST((SELECT ISNULL(SUM(CAST(l.TokensOut AS bigint)), 0) FROM ai.UsageLog l WHERE l.AgentId = @agentId AND l.CreatedAt >= @since) AS bigint) AS TokensOut,
                CAST((SELECT ISNULL(SUM(l.Cost), 0) FROM ai.UsageLog l WHERE l.AgentId = @agentId AND l.CreatedAt >= @since) AS decimal(19,4)) AS Cost
            """, new { agentId, since }))!;
        static decimal? Rate(long n, long d) => d == 0 ? null : Math.Round((decimal)n / d, 4);
        return new AgentMetrics(agentId, agentCode, days, m.Runs, m.Completed, m.Failed, m.Escalated, Rate(m.Completed, m.Runs),
            Rate(m.ToolCalls - m.ToolFailures, m.ToolCalls), Rate(m.Failed + m.Escalated, m.Runs), Rate(m.Human, m.Runs), Rate(m.Hallucinated, m.Runs),
            Rate(m.Correct, m.FeedbackCount), m.FeedbackCount, m.Completed == 0 ? null : Math.Round(m.Cost / m.Completed, 4),
            m.AvgMs is null ? null : (int)Math.Min(m.AvgMs.Value, int.MaxValue), m.TokensIn, m.TokensOut, m.Cost, Rate(m.Autonomous, m.Runs));
    }

    private const string ActiveInternalUser = "u.IsDeleted = 0 AND u.IsLocked = 0 AND u.Status = N'ACTIVE' AND u.UserType = N'INTERNAL'";

    public Task<IReadOnlyList<long>> UsersWithRoleAsync(long tenantId, string roleCode) =>
        UsersAsync("r.RoleCode = @value", tenantId, roleCode);

    public Task<IReadOnlyList<long>> UsersWithRoleIdAsync(long tenantId, long roleId) =>
        UsersAsync("r.Id = @value", tenantId, roleId);

    public async Task<IReadOnlyList<long>> UsersWithPermissionAsync(long tenantId, string permission) => (await QueryAsync<long>($"""
        SELECT DISTINCT u.Id FROM core.AppUser u
        WHERE u.TenantId = @tenantId AND {ActiveInternalUser} AND (u.IsTenantAdmin = 1 OR EXISTS (
            SELECT 1 FROM core.RoleAssignment a
            JOIN core.RolePermission rp ON rp.RoleId = a.RoleId JOIN core.Permission p ON p.Id = rp.PermissionId
            WHERE a.TenantId = @tenantId AND a.IsDeleted = 0 AND p.PermissionCode = @permission
              AND (a.ValidFrom IS NULL OR a.ValidFrom <= CAST(SYSUTCDATETIME() AS date)) AND (a.ValidTo IS NULL OR a.ValidTo >= CAST(SYSUTCDATETIME() AS date))
              AND (a.UserId = u.Id OR a.GroupId IN (SELECT gm.GroupId FROM core.UserGroupMember gm WHERE gm.UserId = u.Id))))
        """, new { tenantId, permission })).ToList();

    private async Task<IReadOnlyList<long>> UsersAsync(string roleFilter, long tenantId, object value) => (await QueryAsync<long>($"""
        SELECT DISTINCT u.Id FROM core.AppUser u
        WHERE u.TenantId = @tenantId AND {ActiveInternalUser} AND EXISTS (
            SELECT 1 FROM core.RoleAssignment a JOIN core.Role r ON r.Id = a.RoleId
            WHERE a.TenantId = @tenantId AND a.IsDeleted = 0 AND r.IsDeleted = 0 AND {roleFilter}
              AND (a.ValidFrom IS NULL OR a.ValidFrom <= CAST(SYSUTCDATETIME() AS date)) AND (a.ValidTo IS NULL OR a.ValidTo >= CAST(SYSUTCDATETIME() AS date))
              AND (a.UserId = u.Id OR a.GroupId IN (SELECT gm.GroupId FROM core.UserGroupMember gm WHERE gm.UserId = u.Id)))
        """, new { tenantId, value })).ToList();

    // ================================================================== subscriptions & events
    public async Task<IReadOnlyList<SubscriptionDto>> SubscriptionsAsync(long tenantId, long? agentId) => (await QueryAsync<SubscriptionListRow>("""
        SELECT s.Id, s.AgentId, a.AgentCode, s.WorkflowId, w.WorkflowCode, s.EventType, s.ConditionJson, s.Instruction, s.IsActive, s.CreatedAt
        FROM ai.AgentSubscription s
        LEFT JOIN ai.Agent a ON a.Id = s.AgentId
        LEFT JOIN ai.AutomationWorkflow w ON w.Id = s.WorkflowId
        WHERE s.TenantId = @tenantId AND s.IsDeleted = 0 AND (@agentId IS NULL OR s.AgentId = @agentId)
        ORDER BY s.EventType, s.Id
        """, new { tenantId, agentId })).Select(r => new SubscriptionDto(r.Id, r.AgentId, r.AgentCode, r.WorkflowId, r.WorkflowCode, r.EventType,
        r.ConditionJson is null ? [] : JsonSerializer.Deserialize<List<EventCondition>>(r.ConditionJson, ToolJson.Options) ?? [], r.Instruction, r.IsActive, r.CreatedAt)).ToList();

    private const string SubscriptionSelect = "SELECT Id, TenantId, AgentId, WorkflowId, EventType, ConditionJson, Instruction, IsActive FROM ai.AgentSubscription";

    public Task<SubscriptionRow?> SubscriptionAsync(long tenantId, long id) =>
        FirstAsync<SubscriptionRow>(SubscriptionSelect + " WHERE TenantId = @tenantId AND Id = @id AND IsDeleted = 0", new { tenantId, id });

    public Task<long> InsertSubscriptionAsync(long tenantId, long? agentId, long? workflowId, string eventType, string? conditionJson, string? instruction,
        bool isActive, long userId) => ScalarAsync<long>("""
        INSERT ai.AgentSubscription(TenantId, AgentId, WorkflowId, EventType, ConditionJson, Instruction, IsActive, CreatedBy) OUTPUT INSERTED.Id
        VALUES (@tenantId, @agentId, @workflowId, @eventType, @conditionJson, @instruction, @isActive, @userId)
        """, new { tenantId, agentId, workflowId, eventType, conditionJson, instruction, isActive, userId });

    public Task UpdateSubscriptionAsync(long id, string eventType, string? conditionJson, string? instruction, bool isActive, long userId) => ExecAsync("""
        UPDATE ai.AgentSubscription SET EventType = @eventType, ConditionJson = @conditionJson, Instruction = @instruction, IsActive = @isActive,
            UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id
        """, new { id, eventType, conditionJson, instruction, isActive, userId });

    public Task DeleteSubscriptionAsync(long id, long userId) => ExecAsync(
        "UPDATE ai.AgentSubscription SET IsDeleted = 1, IsActive = 0, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id", new { id, userId });

    public async Task<IReadOnlyList<SubscriptionRow>> SubscriptionsForEventAsync(long tenantId, string eventType) =>
        (await QueryAsync<SubscriptionRow>(SubscriptionSelect + """
             WHERE TenantId = @tenantId AND EventType = @eventType AND IsActive = 1 AND IsDeleted = 0 ORDER BY Id
            """, new { tenantId, eventType })).ToList();

    public async Task<bool> InsertEventAsync(long tenantId, long? companyId, string eventType, string entityType, long? entityId, long? projectId, string payloadJson,
        string idempotencyKey, long? producedBy, string source, string? correlationId = null) => await ExecAsync("""
        INSERT ai.BusinessEvent(TenantId, CompanyId, EventType, EntityType, EntityId, ProjectId, PayloadJson, IdempotencyKey, ProducedBy, Source, SchemaVersion,
            CorrelationId)
        SELECT @tenantId, @companyId, @eventType, @entityType, @entityId, @projectId, @payloadJson, @idempotencyKey, @producedBy, @source, @schemaVersion,
            @correlationId
        WHERE NOT EXISTS (SELECT 1 FROM ai.BusinessEvent WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @tenantId AND IdempotencyKey = @idempotencyKey)
        """, new
        {
            tenantId, companyId, eventType, entityType = Cut(entityType, 100), entityId, projectId, payloadJson, idempotencyKey = Cut(idempotencyKey, 200),
            producedBy, source, schemaVersion = BusinessEventTypes.SchemaVersion, correlationId = correlationId is null ? null : Cut(correlationId, 64),
        }) == 1;

    private const string EventRowSelect = """
        SELECT Id, TenantId, CompanyId, EventType, EntityType, EntityId, ProjectId, PayloadJson, OccurredAt, ProducedBy, Source, Status FROM ai.BusinessEvent
        """;

    public async Task<IReadOnlyList<BusinessEventRow>> PendingEventsAsync(int take) =>
        (await QueryAsync<BusinessEventRow>($"SELECT TOP (@take) * FROM ({EventRowSelect} WHERE Status = N'PENDING' AND (NextAttemptAt IS NULL OR NextAttemptAt <= SYSUTCDATETIME())) e ORDER BY e.Id", new { take })).ToList();

    public Task MarkEventAsync(long id, string status, int runsCreated, string? error) => ExecAsync("""
        UPDATE ai.BusinessEvent SET Status = @status, RunsCreated = RunsCreated + @runsCreated, LastError = @error, DispatchedAt = SYSUTCDATETIME(), Attempts = Attempts + 1
        WHERE Id = @id
        """, new { id, status, runsCreated, error = Cut(error, 2000) });

    /// <summary>
    /// A failed dispatch goes back to PENDING with exponential back-off (30 s, 1, 2, 4 min…); after <paramref name="maxAttempts"/> it is parked as
    /// DEAD_LETTER for a person to inspect and requeue. Runs already created stay (their keys make the retry idempotent).
    /// </summary>
    public async Task<string> FailEventAsync(long id, string error, int maxAttempts) => await ScalarAsync<string>("""
        UPDATE ai.BusinessEvent SET Attempts = Attempts + 1, LastError = @error, DispatchedAt = SYSUTCDATETIME(),
            Status = CASE WHEN Attempts + 1 >= @maxAttempts THEN N'DEAD_LETTER' ELSE N'PENDING' END,
            NextAttemptAt = CASE WHEN Attempts + 1 >= @maxAttempts THEN NULL ELSE DATEADD(second, 30 * POWER(2, CASE WHEN Attempts > 8 THEN 8 ELSE Attempts END), SYSUTCDATETIME()) END
        OUTPUT inserted.Status
        WHERE Id = @id
        """, new { id, error = Cut(error, 2000), maxAttempts });

    public async Task<bool> RequeueEventAsync(long tenantId, long id) => await ExecAsync("""
        UPDATE ai.BusinessEvent SET Status = N'PENDING', Attempts = 0, NextAttemptAt = NULL
        WHERE TenantId = @tenantId AND Id = @id AND Status IN (N'DEAD_LETTER', N'FAILED')
        """, new { tenantId, id }) == 1;

    public Task<int> PendingEventCountAsync(long tenantId) =>
        ScalarAsync<int>("SELECT COUNT(*) FROM ai.BusinessEvent WHERE TenantId = @tenantId AND Status = N'PENDING'", new { tenantId });

    private const string EventDtoSelect = """
        SELECT e.Id, e.EventType, e.EntityType, e.EntityId, e.ProjectId, e.PayloadJson, e.OccurredAt, e.Source, e.Status, e.RunsCreated,
               u.FullName AS ProducedByName, e.LastError, e.Attempts, e.NextAttemptAt, e.CorrelationId, e.SchemaVersion
        FROM ai.BusinessEvent e LEFT JOIN core.AppUser u ON u.Id = e.ProducedBy
        """;

    public async Task<PagedResult<BusinessEventDto>> ListEventsAsync(long tenantId, EventQuery q)
    {
        const string where = """
            WHERE e.TenantId = @tenantId AND (@eventType IS NULL OR e.EventType = @eventType) AND (@status IS NULL OR e.Status = @status)
              AND (@search IS NULL OR e.EntityType LIKE @search OR e.EventType LIKE @search)
            """;
        var args = new { tenantId, eventType = q.EventType, status = q.Status, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>("SELECT COUNT(*) FROM ai.BusinessEvent e " + where, args);
        var items = await QueryAsync<EventDtoRow>(EventDtoSelect + "\n" + where + " ORDER BY e.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY", args);
        return new PagedResult<BusinessEventDto>(items.Select(ToDto).ToList(), q.Page, q.PageSize, total);
    }

    public async Task<BusinessEventDto?> EventAsync(long tenantId, long id) =>
        await FirstAsync<EventDtoRow>(EventDtoSelect + " WHERE e.TenantId = @tenantId AND e.Id = @id", new { tenantId, id }) is { } r ? ToDto(r) : null;

    public async Task<BusinessEventDto?> EventByKeyAsync(long tenantId, string key) =>
        await FirstAsync<EventDtoRow>(EventDtoSelect + " WHERE e.TenantId = @tenantId AND e.IdempotencyKey = @key", new { tenantId, key }) is { } r ? ToDto(r) : null;

    public async Task<IReadOnlyDictionary<string, (int Subscribers, int Last30)>> EventStatsAsync(long tenantId, DateTime since) =>
        (await QueryAsync<KeyCount2>("""
            SELECT x.EventType AS [Key], SUM(x.Subs) AS A, SUM(x.Events) AS B FROM (
                SELECT s.EventType, 1 AS Subs, 0 AS Events FROM ai.AgentSubscription s
                WHERE s.TenantId = @tenantId AND s.IsActive = 1 AND s.IsDeleted = 0
                UNION ALL
                SELECT w.EventType, 1, 0 FROM ai.AutomationWorkflow w
                WHERE w.TenantId = @tenantId AND w.IsDeleted = 0 AND w.Status = N'ACTIVE' AND w.TriggerType = N'EVENT'
                UNION ALL
                SELECT e.EventType, 0, 1 FROM ai.BusinessEvent e WHERE e.TenantId = @tenantId AND e.OccurredAt >= @since
            ) x GROUP BY x.EventType
            """, new { tenantId, since })).ToDictionary(r => r.Key, r => (r.A, r.B));

    public async Task<IReadOnlyList<long>> TenantsSubscribedAsync(string eventType) => (await QueryAsync<long>("""
        SELECT s.TenantId FROM ai.AgentSubscription s
        LEFT JOIN ai.Agent a ON a.Id = s.AgentId
        LEFT JOIN ai.AutomationWorkflow w ON w.Id = s.WorkflowId
        WHERE s.EventType = @eventType AND s.IsActive = 1 AND s.IsDeleted = 0 AND (a.Status = N'ACTIVE' OR w.Status = N'ACTIVE')
        UNION
        SELECT w.TenantId FROM ai.AutomationWorkflow w
        WHERE w.EventType = @eventType AND w.TriggerType = N'EVENT' AND w.Status = N'ACTIVE' AND w.IsDeleted = 0
        """, new { eventType })).ToList();

    /// <summary>Time-based events. Each query is bounded and keyed so that re-scanning never duplicates an event.</summary>
    public async Task<IReadOnlyList<ScannedEvent>> ScanEventsAsync(string eventType, IReadOnlyList<long> tenantIds, DateTime now, DateOnly today)
    {
        if (tenantIds.Count == 0) return [];
        var week = $"{ISOWeek.GetYear(today.ToDateTime(TimeOnly.MinValue))}W{ISOWeek.GetWeekOfYear(today.ToDateTime(TimeOnly.MinValue)):00}";
        var args = new { tenantIds, now, today, week, month = today.ToString("yyyy-MM", CultureInfo.InvariantCulture) };
        var sql = eventType switch
        {
            BusinessEventTypes.InventoryBelowMinimum => $"""
                SELECT TOP (500) w.TenantId, w.CompanyId, N'inv.MinStockLevel' AS EntityType, m.Id AS EntityId, w.ProjectId,
                    {SqlCompat.JsonObject(("warehouseId", "w.Id", SqlCompat.JsonKind.Number), ("warehouseCode", "w.WarehouseCode", SqlCompat.JsonKind.String), ("projectId", "w.ProjectId", SqlCompat.JsonKind.Number), ("materialId", "m.MaterialId", SqlCompat.JsonKind.Number), ("materialCode", "mt.MaterialCode", SqlCompat.JsonKind.String), ("materialName", "mt.MaterialName", SqlCompat.JsonKind.String), ("quantity", "ISNULL(q.Qty, 0)", SqlCompat.JsonKind.Number), ("minQuantity", "m.MinQuantity", SqlCompat.JsonKind.Number), ("reorderQuantity", "m.ReorderQuantity", SqlCompat.JsonKind.Number))} AS PayloadJson,
                    CONCAT(N'inv:', w.Id, N':', m.MaterialId, N':', @week) AS IdempotencyKey
                FROM inv.MinStockLevel m
                JOIN inv.Warehouse w ON w.Id = m.WarehouseId AND w.IsDeleted = 0 AND w.Status = N'ACTIVE'
                JOIN mat.Material mt ON mt.Id = m.MaterialId
                OUTER APPLY (SELECT SUM(b.Quantity) AS Qty FROM inv.StockBalance b WHERE b.WarehouseId = m.WarehouseId AND b.MaterialId = m.MaterialId) q
                WHERE m.TenantId IN @tenantIds AND ISNULL(q.Qty, 0) < m.MinQuantity
                ORDER BY m.Id
                """,
            BusinessEventTypes.ContractExpiring => $"""
                SELECT TOP (500) c.TenantId, c.CompanyId, N'ctr.Contract' AS EntityType, c.Id AS EntityId, c.ProjectId,
                    {SqlCompat.JsonObject(("contractId", "c.Id", SqlCompat.JsonKind.Number), ("contractNo", "c.ContractNo", SqlCompat.JsonKind.String), ("contractName", "c.ContractName", SqlCompat.JsonKind.String), ("projectId", "c.ProjectId", SqlCompat.JsonKind.Number), ("partnerId", "c.PartnerId", SqlCompat.JsonKind.Number), ("expiryDate", "c.ExpiryDate", SqlCompat.JsonKind.Date), ("daysLeft", "DATEDIFF(day, @today, c.ExpiryDate)", SqlCompat.JsonKind.Number))} AS PayloadJson,
                    CONCAT(N'ctr:', c.Id, N':', CONVERT(nvarchar(10), c.ExpiryDate, 23)) AS IdempotencyKey
                FROM ctr.Contract c
                WHERE c.TenantId IN @tenantIds AND c.IsDeleted = 0 AND c.Status = N'ACTIVE' AND c.ExpiryDate >= @today AND c.ExpiryDate <= DATEADD(day, 30, @today)
                ORDER BY c.ExpiryDate, c.Id
                """,
            BusinessEventTypes.PaymentDue => $"""
                SELECT TOP (500) p.TenantId, p.CompanyId, N'fin.Payable' AS EntityType, p.Id AS EntityId, p.ProjectId,
                    {SqlCompat.JsonObject(("payableId", "p.Id", SqlCompat.JsonKind.Number), ("payableNo", "p.PayableNo", SqlCompat.JsonKind.String), ("partnerId", "p.PartnerId", SqlCompat.JsonKind.Number), ("projectId", "p.ProjectId", SqlCompat.JsonKind.Number), ("contractId", "p.ContractId", SqlCompat.JsonKind.Number), ("dueDate", "p.DueDate", SqlCompat.JsonKind.Date), ("openAmount", "p.OpenAmount", SqlCompat.JsonKind.Number), ("daysLeft", "DATEDIFF(day, @today, p.DueDate)", SqlCompat.JsonKind.Number))} AS PayloadJson,
                    CONCAT(N'pay:', p.Id, N':', CONVERT(nvarchar(10), p.DueDate, 23)) AS IdempotencyKey
                FROM fin.Payable p
                WHERE p.TenantId IN @tenantIds AND p.IsDeleted = 0 AND p.Status IN (N'OPEN', N'PARTIALLY_PAID') AND p.OpenAmount > 0
                  AND p.DueDate <= DATEADD(day, 7, @today) AND p.DueDate >= DATEADD(day, -30, @today)
                ORDER BY p.DueDate, p.Id
                """,
            BusinessEventTypes.TaskOverdue => $"""
                SELECT TOP (500) t.TenantId, i.CompanyId, N'wf.WorkflowTask' AS EntityType, t.Id AS EntityId, i.ProjectId,
                    {SqlCompat.JsonObject(("taskId", "t.Id", SqlCompat.JsonKind.Number), ("instanceId", "t.InstanceId", SqlCompat.JsonKind.Number), ("documentType", "i.DocumentType", SqlCompat.JsonKind.String), ("documentId", "i.DocumentId", SqlCompat.JsonKind.Number), ("documentNo", "i.DocumentNo", SqlCompat.JsonKind.String), ("assigneeUserId", "t.AssigneeUserId", SqlCompat.JsonKind.Number), ("dueAt", "t.DueAt", SqlCompat.JsonKind.DateTime), ("hoursOverdue", "DATEDIFF(hour, t.DueAt, @now)", SqlCompat.JsonKind.Number))} AS PayloadJson,
                    CONCAT(N'task:', t.Id) AS IdempotencyKey
                FROM wf.WorkflowTask t JOIN wf.WorkflowInstance i ON i.Id = t.InstanceId
                WHERE t.TenantId IN @tenantIds AND t.Status = N'PENDING' AND t.DueAt IS NOT NULL AND t.DueAt < @now
                ORDER BY t.DueAt, t.Id
                """,
            BusinessEventTypes.ProjectBudgetExceeded => $"""
                SELECT TOP (500) p.TenantId, p.CompanyId, N'prj.Project' AS EntityType, p.Id AS EntityId, p.Id AS ProjectId,
                    {SqlCompat.JsonObject(("projectId", "p.Id", SqlCompat.JsonKind.Number), ("projectCode", "p.ProjectCode", SqlCompat.JsonKind.String), ("projectName", "p.ProjectName", SqlCompat.JsonKind.String), ("budgetAmount", "p.BudgetAmount", SqlCompat.JsonKind.Number), ("committedCost", "c.Committed", SqlCompat.JsonKind.Number), ("overAmount", "c.Committed - p.BudgetAmount", SqlCompat.JsonKind.Number), ("overPercent", "CAST(ROUND((c.Committed - p.BudgetAmount) * 100.0 / p.BudgetAmount, 2) AS decimal(9,2))", SqlCompat.JsonKind.Number))} AS PayloadJson,
                    CONCAT(N'budget:', p.Id, N':', @month) AS IdempotencyKey
                FROM prj.Project p
                CROSS APPLY (SELECT ISNULL(SUM(l.Amount), 0) AS Committed FROM fin.ProjectLedger l
                             WHERE l.ProjectId = p.Id AND l.Category = N'COST' AND l.Stage = N'COMMITTED') c
                WHERE p.TenantId IN @tenantIds AND p.IsDeleted = 0 AND p.BudgetAmount > 0 AND c.Committed > p.BudgetAmount
                ORDER BY p.Id
                """,
            _ => null,
        };
        return sql is null ? [] : (await QueryAsync<ScannedEvent>(sql, args)).ToList();
    }

    // ================================================================== workflows
    private const string WorkflowSelect = """
        SELECT w.Id, w.TenantId, w.WorkflowCode, w.WorkflowName, w.Description, w.TriggerType, w.EventType, w.ScheduleMinutes, w.ConditionsJson, w.StepsJson,
               w.TimeoutSeconds, w.MaxRetries, w.CompletionCriteria, w.EscalationRoleId, r.RoleName AS EscalationRoleName, w.Status, w.VersionNo,
               w.LastScheduledAt, w.RowVersion
        FROM ai.AutomationWorkflow w LEFT JOIN core.Role r ON r.Id = w.EscalationRoleId
        """;

    public async Task<IReadOnlyList<WorkflowRow>> WorkflowsAsync(long tenantId) =>
        (await QueryAsync<WorkflowRow>(WorkflowSelect + " WHERE w.TenantId = @tenantId AND w.IsDeleted = 0 ORDER BY w.WorkflowCode", new { tenantId })).ToList();

    public Task<WorkflowRow?> WorkflowAsync(long tenantId, long id) =>
        FirstAsync<WorkflowRow>(WorkflowSelect + " WHERE w.TenantId = @tenantId AND w.Id = @id AND w.IsDeleted = 0", new { tenantId, id });

    public Task<WorkflowRow?> WorkflowByCodeAsync(long tenantId, string code) =>
        FirstAsync<WorkflowRow>(WorkflowSelect + " WHERE w.TenantId = @tenantId AND w.WorkflowCode = @code AND w.IsDeleted = 0", new { tenantId, code });

    public async Task<IReadOnlyList<WorkflowRow>> ActiveWorkflowsForEventAsync(long tenantId, string eventType) => (await QueryAsync<WorkflowRow>(WorkflowSelect + """
         WHERE w.TenantId = @tenantId AND w.IsDeleted = 0 AND w.Status = N'ACTIVE' AND w.TriggerType = N'EVENT' AND w.EventType = @eventType ORDER BY w.Id
        """, new { tenantId, eventType })).ToList();

    public async Task<IReadOnlyList<WorkflowRow>> DueScheduledWorkflowsAsync(DateTime now) => (await QueryAsync<WorkflowRow>(WorkflowSelect + """
         WHERE w.IsDeleted = 0 AND w.Status = N'ACTIVE' AND w.TriggerType = N'SCHEDULE'
           AND (w.LastScheduledAt IS NULL OR DATEADD(minute, w.ScheduleMinutes, w.LastScheduledAt) <= @now)
         ORDER BY w.Id
        """, new { now })).ToList();

    public Task MarkScheduledAsync(long id, DateTime at) =>
        ExecAsync("UPDATE ai.AutomationWorkflow SET LastScheduledAt = @at WHERE Id = @id", new { id, at });

    public Task<long> InsertWorkflowAsync(long tenantId, WorkflowInput w, string? conditionsJson, string stepsJson, string? completionJson, long userId) =>
        ScalarAsync<long>("""
            INSERT ai.AutomationWorkflow(TenantId, WorkflowCode, WorkflowName, Description, TriggerType, EventType, ScheduleMinutes, ConditionsJson, StepsJson,
                TimeoutSeconds, MaxRetries, CompletionCriteria, EscalationRoleId, CreatedBy)
            OUTPUT INSERTED.Id
            VALUES (@tenantId, @WorkflowCode, @WorkflowName, @Description, @TriggerType, @EventType, @ScheduleMinutes, @conditionsJson, @stepsJson,
                @TimeoutSeconds, @MaxRetries, @completionJson, @EscalationRoleId, @userId)
            """, new
            {
                tenantId, w.WorkflowCode, w.WorkflowName, w.Description, w.TriggerType, EventType = w.TriggerType == "EVENT" ? w.EventType : null,
                ScheduleMinutes = w.TriggerType == "SCHEDULE" ? w.ScheduleMinutes : null, conditionsJson, stepsJson, w.TimeoutSeconds, w.MaxRetries,
                completionJson, w.EscalationRoleId, userId,
            });

    public async Task<bool> UpdateWorkflowAsync(long id, WorkflowInput w, string? conditionsJson, string stepsJson, string? completionJson, byte[] rowVersion,
        long userId) => await ExecAsync("""
        UPDATE ai.AutomationWorkflow SET WorkflowName = @WorkflowName, Description = @Description, TriggerType = @TriggerType, EventType = @EventType,
            ScheduleMinutes = @ScheduleMinutes, ConditionsJson = @conditionsJson, StepsJson = @stepsJson, TimeoutSeconds = @TimeoutSeconds, MaxRetries = @MaxRetries,
            CompletionCriteria = @completionJson, EscalationRoleId = @EscalationRoleId, VersionNo = VersionNo + 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion
        """, new
        {
            id, w.WorkflowName, w.Description, w.TriggerType, EventType = w.TriggerType == "EVENT" ? w.EventType : null,
            ScheduleMinutes = w.TriggerType == "SCHEDULE" ? w.ScheduleMinutes : null, conditionsJson, stepsJson, w.TimeoutSeconds, w.MaxRetries, completionJson,
            w.EscalationRoleId, rowVersion, userId,
        }) == 1;

    public Task SetWorkflowStatusAsync(long id, string status, long userId) => ExecAsync(
        "UPDATE ai.AutomationWorkflow SET Status = @status, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id", new { id, status, userId });

    public async Task<IReadOnlyDictionary<long, (int Runs, decimal Rate)>> WorkflowStatsAsync(long tenantId, DateTime since) =>
        (await QueryAsync<IdCount2>("""
            SELECT WorkflowId AS Id, COUNT(*) AS A, SUM(CASE WHEN Status = N'SUCCEEDED' THEN 1 ELSE 0 END) AS B
            FROM ai.AgentRun WHERE TenantId = @tenantId AND WorkflowId IS NOT NULL AND CreatedAt >= @since AND IsDryRun = 0
            GROUP BY WorkflowId
            """, new { tenantId, since })).ToDictionary(r => r.Id, r => (r.A, r.A == 0 ? 0m : Math.Round((decimal)r.B / r.A, 4)));

    // ================================================================== runs
    private const string RunSelect = """
        SELECT Id, TenantId, CompanyId, TriggerType, EventId, SubscriptionId, WorkflowId, WorkflowVersionNo, AgentId, AgentVersionId, ParentRunId, ProjectId,
               Title, Instruction, Status, Outcome, CurrentStepNo, ContextJson, Summary, Attempt, MaxAttempts, NextAttemptAt, DeadlineAt, StartedAt, FinishedAt,
               Error, TokensIn, TokensOut, Cost, ToolCalls, ToolFailures, HumanIntervention, InjectionSuspected, IsDryRun, Feedback, FeedbackNote, RequestedBy,
               CreatedAt
        FROM ai.AgentRun
        """;

    private const string RunItemSelect = """
        SELECT r.Id, r.Title, r.TriggerType, e.EventType, r.AgentId, ag.AgentCode, r.WorkflowId, w.WorkflowCode, r.Status, r.Outcome, r.CreatedAt, r.StartedAt,
               r.FinishedAt, r.TokensIn, r.TokensOut, r.Cost, r.ToolCalls, r.ToolFailures, r.HumanIntervention, r.InjectionSuspected, r.IsDryRun, r.Feedback,
               (SELECT COUNT(*) FROM ai.ActionProposal p WHERE p.RunId = r.Id AND p.Status = N'PROPOSED' AND p.IsDeleted = 0) AS PendingApprovals
        FROM ai.AgentRun r
        LEFT JOIN ai.BusinessEvent e ON e.Id = r.EventId
        LEFT JOIN ai.Agent ag ON ag.Id = r.AgentId
        LEFT JOIN ai.AutomationWorkflow w ON w.Id = r.WorkflowId
        """;

    public async Task<long?> InsertRunAsync(NewRun r)
    {
        try
        {
            return await FirstAsync<long?>("""
                INSERT ai.AgentRun(TenantId, CompanyId, TriggerType, EventId, SubscriptionId, WorkflowId, WorkflowVersionNo, AgentId, AgentVersionId, ParentRunId,
                    ProjectId, Title, Instruction, Status, Outcome, ContextJson, MaxAttempts, DeadlineAt, IsDryRun, IdempotencyKey, RequestedBy, Error, Attempt,
                    StartedAt, FinishedAt)
                OUTPUT INSERTED.Id
                SELECT @TenantId, @CompanyId, @TriggerType, @EventId, @SubscriptionId, @WorkflowId, @WorkflowVersionNo, @AgentId, @AgentVersionId, @ParentRunId,
                    @ProjectId, @Title, @Instruction, @Status, @Outcome, @ContextJson, @MaxAttempts, @DeadlineAt, @IsDryRun, @IdempotencyKey, @RequestedBy, @Error,
                    CASE WHEN @Status = N'RUNNING' THEN 1 ELSE 0 END,
                    CASE WHEN @Status = N'RUNNING' THEN SYSUTCDATETIME() END,
                    CASE WHEN @Status IN (N'SUCCEEDED', N'FAILED', N'CANCELLED', N'TIMED_OUT', N'ESCALATED') THEN SYSUTCDATETIME() END
                WHERE NOT EXISTS (SELECT 1 FROM ai.AgentRun WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @TenantId AND IdempotencyKey = @IdempotencyKey)
                """, new
            {
                r.TenantId, r.CompanyId, r.TriggerType, r.EventId, r.SubscriptionId, r.WorkflowId, r.WorkflowVersionNo, r.AgentId, r.AgentVersionId, r.ParentRunId,
                r.ProjectId, Title = Cut(r.Title, 255), Instruction = Cut(r.Instruction, 4000), r.Status, r.Outcome, r.ContextJson, r.MaxAttempts, r.DeadlineAt,
                r.IsDryRun, IdempotencyKey = Cut(r.IdempotencyKey, 200), r.RequestedBy, Error = Cut(r.Error, 2000),
            });
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 2601 or 2627)
        {
            return null; // created concurrently with the same idempotency key
        }
    }

    public Task<long?> ClaimNextRunAsync(DateTime now, DateTime lockUntil) => FirstAsync<long?>("""
        WITH next AS (
            SELECT TOP (1) * FROM ai.AgentRun WITH (UPDLOCK, READPAST, ROWLOCK)
            WHERE Status = N'QUEUED' AND (NextAttemptAt IS NULL OR NextAttemptAt <= @now)
            ORDER BY Id)
        UPDATE next SET Status = N'RUNNING', Attempt = Attempt + 1, StartedAt = ISNULL(StartedAt, @now), LockedUntil = @lockUntil, NextAttemptAt = NULL, UpdatedAt = @now
        OUTPUT INSERTED.Id
        """, new { now, lockUntil });

    public Task RecoverStaleRunsAsync(DateTime now) => ExecAsync("""
        -- a worker died while executing: retry if attempts remain, otherwise fail
        UPDATE ai.AgentRun
        SET Status = CASE WHEN Attempt >= MaxAttempts THEN N'FAILED' ELSE N'QUEUED' END,
            FinishedAt = CASE WHEN Attempt >= MaxAttempts THEN @now END,
            Error = N'Tiến trình xử lý bị gián đoạn.', LockedUntil = NULL, UpdatedAt = @now
        WHERE Status = N'RUNNING' AND LockedUntil IS NOT NULL AND LockedUntil < @now;
        -- delegated child runs execute inline in their parent's step
        UPDATE ai.AgentRun SET Status = N'FAILED', FinishedAt = @now, Error = N'Lượt chạy con bị gián đoạn.', UpdatedAt = @now
        WHERE Status = N'RUNNING' AND TriggerType = N'DELEGATION' AND StartedAt < DATEADD(hour, -2, @now);
        -- evaluations whose cases can no longer be graded (cancelled / interrupted runs)
        UPDATE er SET Status = N'FAILED', Error = N'Một số ca không được chấm (lượt chạy bị hủy hoặc gián đoạn).', FinishedAt = @now
        FROM ai.EvalRun er
        WHERE er.Status = N'RUNNING'
          AND NOT EXISTS (SELECT 1 FROM ai.AgentRun r WHERE r.TenantId = er.TenantId AND r.IdempotencyKey LIKE CONCAT(N'eval:', er.Id, N':%')
                          AND (r.Status IN (N'QUEUED', N'RUNNING', N'WAITING_APPROVAL') OR r.FinishedAt > DATEADD(minute, -1, @now)))
          AND (SELECT COUNT(*) FROM ai.EvalResult x WHERE x.EvalRunId = er.Id) < er.Cases;
        """, new { now });

    public async Task<IReadOnlyList<(long Id, long TenantId)>> WaitingRunsAsync() =>
        (await QueryAsync<IdTenant>("SELECT TOP (200) Id, TenantId FROM ai.AgentRun WHERE Status = N'WAITING_APPROVAL' ORDER BY UpdatedAt, Id"))
        .Select(r => (r.Id, r.TenantId)).ToList();

    public Task<RunRow?> RunAsync(long tenantId, long id) => FirstAsync<RunRow>(RunSelect + " WHERE TenantId = @tenantId AND Id = @id", new { tenantId, id });

    public Task<RunRow?> RunByIdAsync(long id) => FirstAsync<RunRow>(RunSelect + " WHERE Id = @id", new { id });

    public Task<RunListItem?> RunItemAsync(long tenantId, long id) =>
        FirstAsync<RunListItem>(RunItemSelect + " WHERE r.TenantId = @tenantId AND r.Id = @id", new { tenantId, id });

    public async Task<PagedResult<RunListItem>> ListRunsAsync(long tenantId, long companyId, ProjectScope scope, long userId, RunQuery q)
    {
        const string where = """
            WHERE r.TenantId = @tenantId AND (@status IS NULL OR r.Status = @status) AND (@agentId IS NULL OR r.AgentId = @agentId
                    OR EXISTS (SELECT 1 FROM ai.AgentRunStep s WHERE s.RunId = r.Id AND s.AgentId = @agentId))
              AND (@workflowId IS NULL OR r.WorkflowId = @workflowId) AND (@trigger IS NULL OR r.TriggerType = @trigger)
              AND (@includeEval = 1 OR r.IsDryRun = 0) AND r.ParentRunId IS NULL
              AND (@search IS NULL OR r.Title LIKE @search)
              AND r.CompanyId = @companyId
              AND (r.ProjectId IS NULL OR EXISTS (SELECT 1 FROM prj.Project p WHERE p.Id = r.ProjectId AND p.TenantId = r.TenantId AND
            """ + Services.ScopeSql.ProjectPredicate + "))";
        var args = Services.ScopeSql.Params(scope, userId, new
        {
            tenantId, companyId, status = q.Status, agentId = q.AgentId, workflowId = q.WorkflowId, trigger = q.Trigger, includeEval = q.IncludeEval || q.Trigger == RunTriggers.Eval,
            search = Like(q.Search), q.Offset, q.PageSize,
        });
        var total = await ScalarAsync<long>("SELECT COUNT(*) FROM ai.AgentRun r " + where, args);
        var items = await QueryAsync<RunListItem>(RunItemSelect + "\n" + where + " ORDER BY r.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY", args);
        return new PagedResult<RunListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public async Task<IReadOnlyList<RunListItem>> ChildRunsAsync(long runId) =>
        (await QueryAsync<RunListItem>(RunItemSelect + " WHERE r.ParentRunId = @runId ORDER BY r.Id", new { runId })).ToList();

    public async Task<RunCounts> RunCountsAsync(long tenantId, DateTime since) => (await FirstAsync<RunCounts>("""
        SELECT SUM(CASE WHEN Status = N'RUNNING' THEN 1 ELSE 0 END) AS Running,
               SUM(CASE WHEN Status = N'QUEUED' THEN 1 ELSE 0 END) AS Queued,
               SUM(CASE WHEN Status = N'WAITING_APPROVAL' THEN 1 ELSE 0 END) AS Waiting,
               SUM(CASE WHEN Status IN (N'FAILED', N'TIMED_OUT', N'ESCALATED') AND CreatedAt >= @since THEN 1 ELSE 0 END) AS Failed24h,
               SUM(CASE WHEN Status = N'SUCCEEDED' AND CreatedAt >= @since THEN 1 ELSE 0 END) AS Succeeded24h
        FROM (SELECT Status, CreatedAt FROM ai.AgentRun WHERE TenantId = @tenantId AND IsDryRun = 0 AND ParentRunId IS NULL
              UNION ALL SELECT NULL, NULL) x
        """, new { tenantId, since }) is { } c ? c : new RunCounts(0, 0, 0, 0, 0));

    public async Task<decimal?> AutomationRateAsync(long tenantId, DateTime since)
    {
        var r = (await FirstAsync<IdCount2>("""
            SELECT CAST(0 AS bigint) AS Id, COUNT(*) AS A, SUM(CASE WHEN Status = N'SUCCEEDED' AND HumanIntervention = 0 THEN 1 ELSE 0 END) AS B
            FROM ai.AgentRun WHERE TenantId = @tenantId AND CreatedAt >= @since AND IsDryRun = 0 AND ParentRunId IS NULL
              AND Status IN (N'SUCCEEDED', N'FAILED', N'TIMED_OUT', N'ESCALATED')
            """, new { tenantId, since }))!;
        return r.A == 0 ? null : Math.Round((decimal)r.B / r.A, 4);
    }

    public Task SaveProgressAsync(long runId, int currentStepNo, string contextJson, long addTokensIn, long addTokensOut, decimal addCost, int addCalls, int addFailures,
        bool injection, bool humanIntervention) => ExecAsync("""
        UPDATE ai.AgentRun SET CurrentStepNo = @currentStepNo, ContextJson = @contextJson, TokensIn = TokensIn + @addTokensIn, TokensOut = TokensOut + @addTokensOut,
            Cost = Cost + @addCost, ToolCalls = ToolCalls + @addCalls, ToolFailures = ToolFailures + @addFailures,
            InjectionSuspected = CASE WHEN @injection = 1 THEN 1 ELSE InjectionSuspected END,
            HumanIntervention = CASE WHEN @humanIntervention = 1 THEN 1 ELSE HumanIntervention END, UpdatedAt = SYSUTCDATETIME()
        WHERE Id = @runId
        """, new { runId, currentStepNo, contextJson, addTokensIn, addTokensOut, addCost, addCalls, addFailures, injection, humanIntervention });

    /// <summary>A run cancelled by a person (or the kill switch) stays cancelled even if a worker finishes the step it was executing.</summary>
    public Task FinishRunAsync(long id, string status, string? outcome, string? summary, string? error, DateTime now) => ExecAsync("""
        UPDATE ai.AgentRun SET Status = @status, Outcome = @outcome, Summary = @summary, Error = @error, FinishedAt = @now, LockedUntil = NULL, UpdatedAt = @now
        WHERE Id = @id AND (Status <> N'CANCELLED' OR @status = N'CANCELLED')
        """, new { id, status, outcome = Cut(outcome, 30), summary = Cut(summary, 4000), error = Cut(error, 2000), now });

    public Task RequeueAsync(long id, DateTime? nextAttemptAt, string? error, bool countsAsAttempt) => ExecAsync("""
        UPDATE ai.AgentRun SET Status = N'QUEUED', NextAttemptAt = @nextAttemptAt, Error = @error, LockedUntil = NULL,
            Attempt = CASE WHEN @countsAsAttempt = 1 OR Attempt = 0 THEN Attempt ELSE Attempt - 1 END,
            -- after waiting for people, the run gets its processing time again
            DeadlineAt = CASE WHEN @countsAsAttempt = 0 AND DeadlineAt IS NOT NULL
                              THEN DATEADD(second, DATEDIFF(second, CreatedAt, DeadlineAt), SYSUTCDATETIME()) ELSE DeadlineAt END,
            UpdatedAt = SYSUTCDATETIME()
        WHERE Id = @id AND Status IN (N'RUNNING', N'WAITING_APPROVAL')
        """, new { id, nextAttemptAt, error = Cut(error, 2000), countsAsAttempt });

    public Task SetWaitingAsync(long id) => ExecAsync(
        "UPDATE ai.AgentRun SET Status = N'WAITING_APPROVAL', LockedUntil = NULL, UpdatedAt = SYSUTCDATETIME() WHERE Id = @id AND Status = N'RUNNING'", new { id });

    public async Task<bool> CancelRunAsync(long id, string reason, DateTime now) => await ExecAsync("""
        UPDATE ai.AgentRun SET Status = N'CANCELLED', Error = @reason, FinishedAt = @now, LockedUntil = NULL, UpdatedAt = @now
        WHERE Id = @id AND Status IN (N'QUEUED', N'RUNNING', N'WAITING_APPROVAL');
        UPDATE ai.AgentRun SET Status = N'CANCELLED', Error = @reason, FinishedAt = @now, UpdatedAt = @now
        WHERE ParentRunId = @id AND Status IN (N'QUEUED', N'RUNNING', N'WAITING_APPROVAL');
        """, new { id, reason = Cut(reason, 2000), now }) >= 1;

    public Task RetryRunAsync(long id, DateTime deadline) => ExecAsync("""
        UPDATE ai.AgentRun SET Status = N'QUEUED', Attempt = 0, NextAttemptAt = NULL, Error = NULL, Outcome = NULL, FinishedAt = NULL, LockedUntil = NULL,
            DeadlineAt = @deadline, UpdatedAt = SYSUTCDATETIME()
        WHERE Id = @id AND Status IN (N'FAILED', N'ESCALATED', N'TIMED_OUT')
        """, new { id, deadline });

    public Task SetFeedbackAsync(long id, string feedback, string? note, long userId) => ExecAsync("""
        UPDATE ai.AgentRun SET Feedback = @feedback, FeedbackNote = @note, FeedbackBy = @userId, FeedbackAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME() WHERE Id = @id
        """, new { id, feedback, note, userId });

    public async Task<IReadOnlyList<RunProposalDto>> RunProposalsAsync(long runId) => (await QueryAsync<RunProposalDto>("""
        SELECT p.Id, p.ActionType, p.ToolCode, COALESCE(p.Title, p.ActionType) AS Title, p.Status, p.RiskLevel, p.PolicyReason, p.CreatedAt,
               cu.FullName AS ConfirmedByName, p.TargetEntity, p.TargetId
        FROM ai.ActionProposal p LEFT JOIN core.AppUser cu ON cu.Id = p.ConfirmedBy
        WHERE p.RunId = @runId AND p.IsDeleted = 0 ORDER BY p.Id
        """, new { runId })).ToList();

    public Task RejectRunProposalsAsync(long runId, long userId, string reason) => ExecAsync("""
        UPDATE ai.ActionProposal SET Status = N'REJECTED', ResultJson = @reasonJson, UpdatedAt = SYSUTCDATETIME(),
            UpdatedBy = @userId
        WHERE RunId = @runId AND Status = N'PROPOSED' AND IsDeleted = 0
        """, new { runId, userId, reasonJson = ReasonJson(reason) });

    public Task<long> InsertStepAsync(long tenantId, long runId, int stepNo, string key, string type, long? agentId, long? versionId, string? inputJson, int attempt) =>
        ScalarAsync<long>("""
            INSERT ai.AgentRunStep(TenantId, RunId, StepNo, StepKey, StepType, AgentId, AgentVersionId, Status, InputJson, Attempt) OUTPUT INSERTED.Id
            VALUES (@tenantId, @runId, @stepNo, @key, @type, @agentId, @versionId, N'RUNNING', @inputJson, @attempt)
            """, new { tenantId, runId, stepNo, key = Cut(key, 50), type, agentId, versionId, inputJson, attempt = Math.Max(attempt, 1) });

    public Task FinishStepAsync(long stepId, string status, string? outputJson, string? error, string? model, int llmCalls, int cacheHits, long tokensIn, long tokensOut,
        decimal cost) => ExecAsync("""
        UPDATE ai.AgentRunStep SET Status = @status, OutputJson = @outputJson, Error = @error, Model = @model, LlmCalls = @llmCalls, CacheHits = @cacheHits,
            TokensIn = @tokensIn, TokensOut = @tokensOut, Cost = @cost, FinishedAt = CASE WHEN @status IN (N'RUNNING', N'WAITING_APPROVAL') THEN NULL ELSE SYSUTCDATETIME() END
        WHERE Id = @stepId
        """, new { stepId, status, outputJson, error = Cut(error, 2000), model = Cut(model, 100), llmCalls, cacheHits, tokensIn, tokensOut, cost });

    public async Task<IReadOnlyList<RunStepDto>> StepsAsync(long runId) => (await QueryAsync<StepDtoRow>("""
        SELECT s.Id, s.StepNo, s.StepKey, s.StepType, a.AgentCode, v.VersionNo AS AgentVersionNo, s.Status, s.InputJson, s.OutputJson, s.Error, s.Attempt, s.Model,
               s.LlmCalls, s.CacheHits, s.TokensIn, s.TokensOut, s.Cost, s.StartedAt, s.FinishedAt
        FROM ai.AgentRunStep s LEFT JOIN ai.Agent a ON a.Id = s.AgentId LEFT JOIN ai.AgentVersion v ON v.Id = s.AgentVersionId
        WHERE s.RunId = @runId ORDER BY s.Id
        """, new { runId })).Select(s => new RunStepDto(s.Id, s.StepNo, s.StepKey, s.StepType, s.AgentCode, s.AgentVersionNo, s.Status, Json(s.InputJson),
        Json(s.OutputJson), s.Error, s.Attempt, s.Model, s.LlmCalls, s.CacheHits, s.TokensIn, s.TokensOut, s.Cost, s.StartedAt, s.FinishedAt)).ToList();

    public async Task<IReadOnlyList<ToolExecutionDto>> ToolExecsAsync(long runId) => (await QueryAsync<ToolExecDtoRow>("""
        SELECT t.Id, t.StepId, t.ToolCode, a.AgentCode, u.FullName AS ExecutedByName, t.InputJson, t.OutputJson, t.Status, t.PolicyDecision, t.PolicyReason,
               t.ProposalId, t.DurationMs, t.CreatedAt
        FROM ai.ToolExecution t LEFT JOIN ai.Agent a ON a.Id = t.AgentId LEFT JOIN core.AppUser u ON u.Id = t.ExecutedBy
        WHERE t.RunId = @runId ORDER BY t.Id
        """, new { runId })).Select(t => new ToolExecutionDto(t.Id, t.StepId, t.ToolCode, t.AgentCode, t.ExecutedByName, Json(t.InputJson), t.OutputJson, t.Status,
        t.PolicyDecision, t.PolicyReason, t.ProposalId, t.DurationMs, t.CreatedAt)).ToList();

    // ================================================================== evaluation
    private const string SuiteSelect = """
        SELECT s.Id, s.AgentId, a.AgentCode, s.SuiteName, s.Description FROM ai.EvalSuite s JOIN ai.Agent a ON a.Id = s.AgentId
        """;

    public async Task<IReadOnlyList<EvalSuiteRow>> EvalSuitesAsync(long tenantId, long? agentId) => (await QueryAsync<EvalSuiteRow>(SuiteSelect + """
         WHERE s.TenantId = @tenantId AND s.IsDeleted = 0 AND (@agentId IS NULL OR s.AgentId = @agentId) ORDER BY a.AgentCode, s.Id
        """, new { tenantId, agentId })).ToList();

    public Task<EvalSuiteRow?> EvalSuiteAsync(long tenantId, long id) =>
        FirstAsync<EvalSuiteRow>(SuiteSelect + " WHERE s.TenantId = @tenantId AND s.Id = @id AND s.IsDeleted = 0", new { tenantId, id });

    public Task<long> InsertEvalSuiteAsync(long tenantId, long agentId, string name, string? description, long userId) => ScalarAsync<long>("""
        INSERT ai.EvalSuite(TenantId, AgentId, SuiteName, Description, CreatedBy) OUTPUT INSERTED.Id VALUES (@tenantId, @agentId, @name, @description, @userId)
        """, new { tenantId, agentId, name, description, userId });

    public async Task<IReadOnlyList<EvalCaseRow>> EvalCasesAsync(long suiteId) => (await QueryAsync<EvalCaseRow>("""
        SELECT Id, SuiteId, CaseName, InputJson, ExpectedJson, IsActive FROM ai.EvalCase WHERE SuiteId = @suiteId AND IsDeleted = 0 ORDER BY Id
        """, new { suiteId })).ToList();

    public Task<long> InsertEvalCaseAsync(long tenantId, long suiteId, string name, string inputJson, string expectedJson, bool isActive, long userId) =>
        ScalarAsync<long>("""
            INSERT ai.EvalCase(TenantId, SuiteId, CaseName, InputJson, ExpectedJson, IsActive, CreatedBy) OUTPUT INSERTED.Id
            VALUES (@tenantId, @suiteId, @name, @inputJson, @expectedJson, @isActive, @userId)
            """, new { tenantId, suiteId, name, inputJson, expectedJson, isActive, userId });

    public Task UpdateEvalCaseAsync(long caseId, string name, string inputJson, string expectedJson, bool isActive) => ExecAsync(
        "UPDATE ai.EvalCase SET CaseName = @name, InputJson = @inputJson, ExpectedJson = @expectedJson, IsActive = @isActive WHERE Id = @caseId",
        new { caseId, name, inputJson, expectedJson, isActive });

    public Task DeleteEvalCaseAsync(long caseId) => ExecAsync("UPDATE ai.EvalCase SET IsDeleted = 1, IsActive = 0 WHERE Id = @caseId", new { caseId });

    public async Task<bool> RunningEvalAsync(long suiteId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM ai.EvalRun WHERE SuiteId = @suiteId AND Status = N'RUNNING'", new { suiteId }) > 0;

    public Task<long> InsertEvalRunAsync(long tenantId, long suiteId, long agentId, long versionId, int cases, long userId) => ScalarAsync<long>("""
        INSERT ai.EvalRun(TenantId, SuiteId, AgentId, AgentVersionId, Status, Cases, RequestedBy) OUTPUT INSERTED.Id
        VALUES (@tenantId, @suiteId, @agentId, @versionId, N'RUNNING', @cases, @userId)
        """, new { tenantId, suiteId, agentId, versionId, cases, userId });

    private const string EvalRunSelect = """
        SELECT er.Id, er.SuiteId, er.AgentVersionId, v.VersionNo AS AgentVersionNo, er.Status, er.Cases, er.Passed, er.Accuracy, er.TaskCompletionRate,
               er.ToolSuccessRate, er.HallucinationRate, er.ExceptionRate, er.TokensIn, er.TokensOut, er.TotalCost, er.AvgDurationMs, er.MeetsThresholds, er.Error,
               er.StartedAt, er.FinishedAt
        FROM ai.EvalRun er JOIN ai.AgentVersion v ON v.Id = er.AgentVersionId
        """;

    public async Task<EvalRunDto?> EvalRunAsync(long tenantId, long id)
    {
        var r = await FirstAsync<EvalRunHead>(EvalRunSelect + " WHERE er.TenantId = @tenantId AND er.Id = @id", new { tenantId, id });
        if (r is null) return null;
        var results = (await QueryAsync<EvalResultRow>("""
            SELECT x.Id, x.CaseId, c.CaseName, x.AgentRunId, x.Passed, x.Completed, x.Hallucination, x.IsException, x.ToolCalls, x.ToolFailures, x.Cost, x.DurationMs,
                   x.DetailsJson
            FROM ai.EvalResult x JOIN ai.EvalCase c ON c.Id = x.CaseId WHERE x.EvalRunId = @id ORDER BY x.Id
            """, new { id })).Select(x => new EvalResultDto(x.Id, x.CaseId, x.CaseName, x.AgentRunId, x.Passed, x.Completed, x.Hallucination, x.IsException,
            x.ToolCalls, x.ToolFailures, x.Cost, x.DurationMs, Json(x.DetailsJson))).ToList();
        return r.ToDto(results);
    }

    public async Task<IReadOnlyList<EvalRunDto>> EvalRunsAsync(long suiteId, int take) =>
        (await QueryAsync<EvalRunHead>($"SELECT TOP (@take) * FROM ({EvalRunSelect} WHERE er.SuiteId = @suiteId) x ORDER BY x.Id DESC", new { suiteId, take }))
        .Select(r => r.ToDto([])).ToList();

    public async Task<EvalRunDto?> LatestEvalAsync(long agentId, long versionId) =>
        (await FirstAsync<EvalRunHead>($"SELECT TOP (1) * FROM ({EvalRunSelect} WHERE er.AgentId = @agentId AND er.AgentVersionId = @versionId AND er.Status = N'COMPLETED') x ORDER BY x.Id DESC",
            new { agentId, versionId }))?.ToDto([]);

    public Task InsertEvalResultAsync(long tenantId, long evalRunId, long caseId, long runId, bool passed, bool completed, bool hallucination, bool isException,
        int toolCalls, int toolFailures, long tokensIn, long tokensOut, decimal cost, int durationMs, string? detailsJson) => ExecAsync("""
        INSERT ai.EvalResult(TenantId, EvalRunId, CaseId, AgentRunId, Passed, Completed, Hallucination, IsException, ToolCalls, ToolFailures, TokensIn, TokensOut,
            Cost, DurationMs, DetailsJson)
        SELECT @tenantId, @evalRunId, @caseId, @runId, @passed, @completed, @hallucination, @isException, @toolCalls, @toolFailures, @tokensIn, @tokensOut, @cost,
            @durationMs, @detailsJson
        WHERE NOT EXISTS (SELECT 1 FROM ai.EvalResult WITH (UPDLOCK, HOLDLOCK) WHERE EvalRunId = @evalRunId AND CaseId = @caseId)
        """, new { tenantId, evalRunId, caseId, runId, passed, completed, hallucination, isException, toolCalls, toolFailures, tokensIn, tokensOut, cost, durationMs, detailsJson });

    /// <summary>Computes the metrics once every case is graded and checks them against the thresholds of the evaluated version.</summary>
    public Task FinalizeEvalRunIfDoneAsync(long evalRunId) => ExecAsync("""
        UPDATE er SET Status = N'COMPLETED', Passed = s.Passed, Accuracy = m.Acc, TaskCompletionRate = m.Completion, ToolSuccessRate = m.ToolSuccess,
            HallucinationRate = m.Halluc, ExceptionRate = m.Exc, TokensIn = s.TokensIn, TokensOut = s.TokensOut, TotalCost = s.Cost, AvgDurationMs = s.AvgMs,
            MeetsThresholds = CASE WHEN er.Cases >= v.MinEvalCases AND m.Acc >= v.MinEvalAccuracy AND m.ToolSuccess >= v.MinToolSuccess
                                        AND m.Halluc <= v.MaxHallucinationRate THEN 1 ELSE 0 END,
            FinishedAt = SYSUTCDATETIME()
        FROM ai.EvalRun er WITH (UPDLOCK)
        JOIN ai.AgentVersion v ON v.Id = er.AgentVersionId
        CROSS APPLY (SELECT COUNT(*) AS N, ISNULL(SUM(CAST(Passed AS int)), 0) AS Passed, ISNULL(SUM(CAST(Completed AS int)), 0) AS Completed,
                            ISNULL(SUM(CAST(Hallucination AS int)), 0) AS Halluc, ISNULL(SUM(CAST(IsException AS int)), 0) AS Exc,
                            ISNULL(SUM(ToolCalls), 0) AS Calls, ISNULL(SUM(ToolFailures), 0) AS Failures, ISNULL(SUM(TokensIn), 0) AS TokensIn,
                            ISNULL(SUM(TokensOut), 0) AS TokensOut, ISNULL(SUM(Cost), 0) AS Cost, AVG(DurationMs) AS AvgMs
                     FROM ai.EvalResult WHERE EvalRunId = er.Id) s
        CROSS APPLY (SELECT CAST(s.Passed * 1.0 / NULLIF(er.Cases, 0) AS decimal(5,4)) AS Acc,
                            CAST(s.Completed * 1.0 / NULLIF(er.Cases, 0) AS decimal(5,4)) AS Completion,
                            CAST(CASE WHEN s.Calls = 0 THEN 1 ELSE (s.Calls - s.Failures) * 1.0 / s.Calls END AS decimal(5,4)) AS ToolSuccess,
                            CAST(s.Halluc * 1.0 / NULLIF(er.Cases, 0) AS decimal(5,4)) AS Halluc,
                            CAST(s.Exc * 1.0 / NULLIF(er.Cases, 0) AS decimal(5,4)) AS Exc) m
        WHERE er.Id = @evalRunId AND er.Status = N'RUNNING' AND s.N >= er.Cases
        """, new { evalRunId });

    // ================================================================== pilot samples
    public async Task<PilotSamples> PilotSamplesAsync(long tenantId, long companyId)
    {
        using var grid = await MultiAsync("""
            SELECT TOP (3) w.Id AS WarehouseId, w.WarehouseCode, m.MaterialId, mt.MaterialCode, w.ProjectId
            FROM inv.MinStockLevel m JOIN inv.Warehouse w ON w.Id = m.WarehouseId JOIN mat.Material mt ON mt.Id = m.MaterialId
            WHERE m.TenantId = @tenantId AND w.CompanyId = @companyId AND w.IsDeleted = 0 AND w.Status = N'ACTIVE' ORDER BY m.Id;
            SELECT TOP (5) Id, ProjectCode, ProjectName FROM prj.Project
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0 AND Status IN (N'PLANNING', N'ACTIVE') ORDER BY Id;
            SELECT TOP (5) Id, MaterialCode, MaterialName FROM mat.Material WHERE TenantId = @tenantId AND IsDeleted = 0 AND Status = N'ACTIVE' ORDER BY Id;
            SELECT TOP (5) Id, PrNo, ProjectId FROM pur.PurchaseRequest
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0 AND Status <> N'CANCELLED' ORDER BY Id DESC;
            """, new { tenantId, companyId });
        return new PilotSamples((await grid.ReadAsync<ShortageSample>()).ToList(), (await grid.ReadAsync<ProjectSample>()).ToList(),
            (await grid.ReadAsync<MaterialSample>()).ToList(), (await grid.ReadAsync<PrSample>()).ToList());
    }

    // ================================================================== helpers
    /// <summary><c>{"reason": …}</c> written in C# (FOR JSON is not available on SQL Server 2014); non-ASCII text kept readable as FOR JSON does.</summary>
    internal static string? ReasonJson(string? reason) => reason is null ? null
        : JsonSerializer.Serialize(new { reason }, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    private static string? Cut(string? s, int max) => s is null ? null : s.Length > max ? s[..max] : s;

    /// <summary>Stored JSON as an element; text that is not JSON (e.g. a delegated task) is returned as a JSON string.</summary>
    private static JsonElement? Json(string? s)
    {
        if (string.IsNullOrEmpty(s)) return null;
        try { return JsonDocument.Parse(s).RootElement.Clone(); }
        catch (JsonException) { return JsonSerializer.SerializeToElement(s); }
    }

    private static BusinessEventDto ToDto(EventDtoRow r) => new(r.Id, r.EventType, r.EntityType, r.EntityId, r.ProjectId,
        Json(r.PayloadJson) ?? JsonSerializer.SerializeToElement(new { }), r.OccurredAt, r.Source, r.Status, r.RunsCreated, r.ProducedByName, r.LastError,
        r.Attempts, r.NextAttemptAt, r.CorrelationId, r.SchemaVersion);

    private sealed record SumRow(long Tokens, decimal Cost);
    private sealed record KeyCount2(string Key, int A, int B);
    private sealed record IdCount2(long Id, int A, int B);
    private sealed record IdTenant(long Id, long TenantId);
    private sealed record IdentityRow(string UserName, bool IsLocked);

    private sealed record MetricsRow(int Runs, int Completed, int Failed, int Escalated, int Human, int Autonomous, int FeedbackCount, int Correct, int Hallucinated,
        long? AvgMs, int ToolCalls, int ToolFailures, long TokensIn, long TokensOut, decimal Cost);

    private sealed record SubscriptionListRow(long Id, long? AgentId, string? AgentCode, long? WorkflowId, string? WorkflowCode, string EventType, string? ConditionJson,
        string? Instruction, bool IsActive, DateTime CreatedAt);

    private sealed record EventDtoRow(long Id, string EventType, string EntityType, long? EntityId, long? ProjectId, string PayloadJson, DateTime OccurredAt,
        string Source, string Status, int RunsCreated, string? ProducedByName, string? LastError, int Attempts, DateTime? NextAttemptAt, string? CorrelationId,
        int SchemaVersion);

    private sealed record StepDtoRow(long Id, int StepNo, string StepKey, string StepType, string? AgentCode, int? AgentVersionNo, string Status, string? InputJson,
        string? OutputJson, string? Error, int Attempt, string? Model, int LlmCalls, int CacheHits, long TokensIn, long TokensOut, decimal Cost, DateTime StartedAt,
        DateTime? FinishedAt);

    private sealed record ToolExecDtoRow(long Id, long? StepId, string ToolCode, string? AgentCode, string? ExecutedByName, string InputJson, string? OutputJson,
        string Status, string PolicyDecision, string? PolicyReason, long? ProposalId, int DurationMs, DateTime CreatedAt);

    private sealed record EvalRunHead(long Id, long SuiteId, long AgentVersionId, int AgentVersionNo, string Status, int Cases, int Passed, decimal? Accuracy,
        decimal? TaskCompletionRate, decimal? ToolSuccessRate, decimal? HallucinationRate, decimal? ExceptionRate, long TokensIn, long TokensOut, decimal TotalCost,
        int? AvgDurationMs, bool MeetsThresholds, string? Error, DateTime StartedAt, DateTime? FinishedAt)
    {
        public EvalRunDto ToDto(IReadOnlyList<EvalResultDto> results) => new(Id, SuiteId, AgentVersionId, AgentVersionNo, Status, Cases, Passed, Accuracy,
            TaskCompletionRate, ToolSuccessRate, HallucinationRate, ExceptionRate, TokensIn, TokensOut, TotalCost, AvgDurationMs, MeetsThresholds, Error, StartedAt,
            FinishedAt, results);
    }

    private sealed record EvalResultRow(long Id, long CaseId, string CaseName, long? AgentRunId, bool Passed, bool Completed, bool Hallucination, bool IsException,
        int ToolCalls, int ToolFailures, decimal Cost, int DurationMs, string? DetailsJson);
}
