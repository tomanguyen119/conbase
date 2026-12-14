using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.AiOs;

/// <summary>
/// Autonomy matrix (spec XIII): the highest execution level the tenant allows for an agent, a business domain (FINANCE, PROJECT, CONTRACT …),
/// a single tool, or a combination. The effective level of every tool call is the LOWEST of the agent's own level and all matching active rules,
/// so a rule can only restrict – never widen – what an agent may do. Spec levels map as: L1 Assist / L2 Suggest = OBSERVE / RECOMMEND,
/// L3 Draft / L4 Execute-with-approval = PROPOSE, L5 Controlled autonomy = EXECUTE (still behind the evaluation gate and approval rules).
/// </summary>
public sealed record AutonomyPolicyDto(long Id, long? AgentId, string? AgentCode, string? AgentName, string? Domain, string? ToolCode, string MaxLevel, string? Note,
    bool IsActive, DateTime CreatedAt, string? CreatedByName, DateTime? UpdatedAt, string RowVersion);
public sealed record AutonomyPolicyInput(long? AgentId, string? Domain, string? ToolCode, string MaxLevel, string? Note, string? RowVersion);
public sealed record AutonomyRuleRow(long? AgentId, string? Domain, string? ToolCode, string MaxLevel);
public sealed record EffectiveLevel(string Level, string AgentLevel, IReadOnlyList<string> CappedBy);

public interface IAutonomyRepository
{
    Task<IReadOnlyList<AutonomyRuleRow>> ActiveRulesAsync(long tenantId);
    Task<IReadOnlyList<AutonomyPolicyDto>> ListAsync(long tenantId, bool includeInactive);
    Task<AutonomyPolicyDto?> GetAsync(long tenantId, long id);
    Task<bool> DuplicateAsync(long tenantId, long? agentId, string? domain, string? toolCode, long? exceptId);
    Task<long> InsertAsync(long tenantId, AutonomyPolicyInput input, long userId);
    Task<bool> UpdateAsync(long tenantId, long id, AutonomyPolicyInput input, long userId, byte[] rowVersion);
    Task<bool> DeactivateAsync(long tenantId, long id, long userId, byte[]? rowVersion);
}

public static class AutonomyMatrix
{
    public static readonly string[] Domains = ["GENERAL", "WORKFLOW", "PROJECT", "FINANCE", "PROCUREMENT", "INVENTORY", "CONTRACT", "TENDER", "BIM", "BENCHMARK", "ESG",
        "SALES", "CLIENT"];

    /// <summary>Lowest of the agent's level and every matching rule (agent, domain and tool are each a wildcard when the rule leaves them empty).</summary>
    public static EffectiveLevel Resolve(string agentLevel, long? agentId, string domain, string toolCode, IEnumerable<AutonomyRuleRow> rules)
    {
        var level = agentLevel;
        var capped = new List<string>();
        foreach (var r in rules)
        {
            if (r.AgentId is { } a && a != agentId) continue;
            if (r.Domain is { } d && !string.Equals(d, domain, StringComparison.OrdinalIgnoreCase)) continue;
            if (r.ToolCode is { } t && !string.Equals(t, toolCode, StringComparison.OrdinalIgnoreCase)) continue;
            if (ExecutionLevels.Rank(r.MaxLevel) < ExecutionLevels.Rank(level))
            {
                level = r.MaxLevel;
                capped.Add(string.Join(" · ", new[] { r.AgentId is null ? null : "agent", r.Domain, r.ToolCode }.Where(x => x is not null)) + " → " + r.MaxLevel);
            }
        }
        return new EffectiveLevel(level, agentLevel, capped);
    }
}

public sealed class AutonomyService(IAutonomyRepository repo, IAiOsRepository os, ToolExecutionEngine engine, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit)
{
    public async Task<IReadOnlyList<AutonomyPolicyDto>> ListAsync(bool includeInactive)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentView);
        return await repo.ListAsync(me.TenantId, includeInactive);
    }

    private async Task<AutonomyPolicyInput> ValidateAsync(AutonomyPolicyInput input, long? exceptId)
    {
        if (!ExecutionLevels.All.Contains(input.MaxLevel)) throw ValidationException.For("maxLevel", "Mức tối đa không hợp lệ.");
        var domain = string.IsNullOrWhiteSpace(input.Domain) ? null : input.Domain.Trim().ToUpperInvariant();
        var tool = string.IsNullOrWhiteSpace(input.ToolCode) ? null : input.ToolCode.Trim();
        if (domain is not null && !AutonomyMatrix.Domains.Contains(domain)) throw ValidationException.For("domain", "Lĩnh vực nghiệp vụ không hợp lệ.");
        if (tool is { Length: > 80 }) throw ValidationException.For("toolCode", "Mã công cụ tối đa 80 ký tự.");
        if (tool is not null && engine.Find(tool) is null) throw ValidationException.For("toolCode", "Công cụ không tồn tại.");
        if (input.AgentId is { } aid && await os.AgentAsync(me.TenantId, aid) is null) throw ValidationException.For("agentId", "Agent không tồn tại.");
        if (input.AgentId is null && domain is null && tool is null)
            throw ValidationException.For("domain", "Chọn ít nhất một trong: agent, lĩnh vực nghiệp vụ, công cụ.");
        if (await repo.DuplicateAsync(me.TenantId, input.AgentId, domain, tool, exceptId))
            throw new ConflictException("Đã có quy tắc đang hiệu lực cho cùng agent / lĩnh vực / công cụ.", "AUTONOMY_DUPLICATE");
        return input with { Domain = domain, ToolCode = tool, Note = AdminService.Optional(input.Note, "note", 500) };
    }

    public async Task<AutonomyPolicyDto> CreateAsync(AutonomyPolicyInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentManage);
        var v = await ValidateAsync(input, null);
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertAsync(me.TenantId, v, me.UserId);
            await audit.WriteAsync("AI_AUTONOMY_CREATE", "ai.AutonomyPolicy", newId, null, new { v.AgentId, v.Domain, v.ToolCode, v.MaxLevel, v.Note });
            return newId;
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<AutonomyPolicyDto> UpdateAsync(long id, AutonomyPolicyInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentManage);
        var current = await repo.GetAsync(me.TenantId, id) ?? throw new NotFoundException("Quy tắc mức tự chủ", id);
        if (!current.IsActive) throw new BusinessRuleException("AUTONOMY_INACTIVE", "Quy tắc đã ngừng áp dụng.");
        if (string.IsNullOrWhiteSpace(input.RowVersion)) throw ValidationException.For("rowVersion", "Thiếu phiên bản dữ liệu.");
        var v = await ValidateAsync(input, id);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateAsync(me.TenantId, id, v, me.UserId, Convert.FromBase64String(input.RowVersion)))
                throw new ConflictException("Quy tắc vừa được người khác thay đổi. Tải lại và thử lại.");
            await audit.WriteAsync("AI_AUTONOMY_UPDATE", "ai.AutonomyPolicy", id, new { current.AgentId, current.Domain, current.ToolCode, current.MaxLevel },
                new { v.AgentId, v.Domain, v.ToolCode, v.MaxLevel, v.Note });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<AutonomyPolicyDto> DeactivateAsync(long id, string? rowVersion)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentManage);
        var current = await repo.GetAsync(me.TenantId, id) ?? throw new NotFoundException("Quy tắc mức tự chủ", id);
        if (!current.IsActive) return current;
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.DeactivateAsync(me.TenantId, id, me.UserId, string.IsNullOrWhiteSpace(rowVersion) ? null : Convert.FromBase64String(rowVersion)))
                throw new ConflictException("Quy tắc vừa được người khác thay đổi. Tải lại và thử lại.");
            await audit.WriteAsync("AI_AUTONOMY_DEACTIVATE", "ai.AutonomyPolicy", id, new { current.MaxLevel, current.IsActive }, new { IsActive = false });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    /// <summary>What an agent may actually do with a tool after the matrix is applied (shown on the agent page).</summary>
    public async Task<EffectiveLevel> EffectiveAsync(long agentId, string toolCode)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentView);
        var agent = await os.AgentAsync(me.TenantId, agentId) ?? throw new NotFoundException("Agent", agentId);
        var tool = engine.Find(toolCode)?.Definition ?? throw new NotFoundException("Công cụ", toolCode);
        return AutonomyMatrix.Resolve(agent.ExecutionLevel, agent.Id, tool.Domain, tool.Code, await repo.ActiveRulesAsync(me.TenantId));
    }
}
