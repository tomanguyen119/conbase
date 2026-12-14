using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Ai;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.AiOs;

/// <summary>
/// AI Command Center and administration of the AI OS: agents (identity, versions, status, execution level behind the evaluation gate), event
/// subscriptions, automation workflows, runs (control and feedback), events, tool settings, knowledge base, memory, cost and the kill switch.
/// Every change is audited; every endpoint checks its permission server-side.
/// </summary>
public sealed partial class AiOsService(IAiOsRepository repo, IAiRepository ai, IAdminRepository admin, ToolExecutionEngine tools, ICurrentUser me,
    IAuthorizationService authz, IDbSession db, IAuditService audit, IClock clock, IPasswordHasher hasher, AiOsOptions options)
{
    [GeneratedRegex("^[A-Z][A-Z0-9_]{1,49}$")]
    private static partial Regex CodePattern();

    // ================================================================== overview & kill switch
    public async Task<CommandCenterOverview> OverviewAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentView);
        var setting = await repo.SettingAsync(me.TenantId);
        var now = clock.UtcNow;
        var budget = await ai.EnsureBudgetAsync(me.TenantId, AiAdminService.Period(clock));
        var agents = await repo.ListAgentsAsync(me.TenantId, new AgentQuery { PageSize = 200 }, DayStart(), MonthStart(), now.AddHours(-24));
        var counts = await repo.RunCountsAsync(me.TenantId, now.AddHours(-24));
        var automation = await repo.AutomationRateAsync(me.TenantId, now.AddDays(-30));
        var recent = await repo.ListRunsAsync(me.TenantId, me.CompanyId, await authz.GetProjectScopeAsync(Permissions.Project.View), me.UserId, new RunQuery { PageSize = 15 });
        var (tokens, cost) = await repo.TenantUsageAsync(me.TenantId, MonthStart());
        return new CommandCenterOverview(options.KillSwitch || setting.KillSwitch, setting.KillSwitchReason, setting.KillSwitchAt, setting.KillSwitchByName,
            options.KillSwitch, agents.Items.Count(a => a.Status == AgentStatus.Active), agents.Items.Count(a => a.Status == AgentStatus.Paused),
            counts.Running, counts.Queued, counts.Waiting, counts.Failed24h, counts.Succeeded24h, await repo.PendingEventCountAsync(me.TenantId), automation,
            cost, tokens, budget?.CostLimit, agents.Items, recent.Items);
    }

    public async Task<CommandCenterOverview> SetKillSwitchAsync(KillSwitchInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.KillSwitch);
        var reason = AdminService.Optional(input.Reason, "reason", 500);
        if (input.Enabled && reason is null) throw ValidationException.For("reason", "Nhập lý do dừng khẩn cấp.");
        await db.InTransactionAsync(async () =>
        {
            var before = await repo.SettingAsync(me.TenantId);
            await repo.SetKillSwitchAsync(me.TenantId, input.Enabled, reason, me.UserId);
            // running and queued work stops now; waiting runs keep their proposals (people may still reject them)
            if (input.Enabled) await repo.CancelActiveRunsAsync(me.TenantId, "AI đang bị dừng khẩn cấp: " + reason, clock.UtcNow);
            await audit.WriteAsync(input.Enabled ? "AI_KILL_SWITCH_ON" : "AI_KILL_SWITCH_OFF", "ai.Setting", null, new { before.KillSwitch }, new { input.Enabled, reason });
        });
        return await OverviewAsync();
    }

    // ================================================================== agents
    public async Task<PagedResult<AgentListItem>> AgentsAsync(AgentQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentView);
        if (q.Status is not null && !AgentStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        return await repo.ListAgentsAsync(me.TenantId, q, DayStart(), MonthStart(), clock.UtcNow.AddHours(-24));
    }

    public async Task<AgentDetail> AgentAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentView);
        var agent = await repo.AgentAsync(me.TenantId, id) ?? throw new NotFoundException("Agent", id);
        return await DetailAsync(agent);
    }

    public async Task<AgentDetail> CreateAgentAsync(AgentInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentManage);
        var code = (input.AgentCode ?? "").Trim().ToUpperInvariant();
        if (!CodePattern().IsMatch(code)) throw ValidationException.For("agentCode", "Mã agent gồm chữ in hoa, số, dấu gạch dưới (2–50 ký tự), bắt đầu bằng chữ.");
        var name = AdminService.Required(input.AgentName, "agentName", 150);
        var desc = AdminService.Optional(input.Description, "description", 1000);
        if (!AgentDomains.All.Contains(input.BusinessDomain)) throw ValidationException.For("businessDomain", "Lĩnh vực không hợp lệ.");
        if (await repo.AgentByCodeAsync(me.TenantId, code) is not null) throw new ConflictException("Mã agent đã tồn tại.", "DUPLICATE_CODE");
        await EnsureDepartmentAsync(input.OwnerDepartmentId);
        var version = await CleanVersionAsync(input.Version, code);
        var id = await db.InTransactionAsync(async () =>
        {
            // the agent's own identity: a SYSTEM account that can never sign in (unknowable password, login refuses SYSTEM accounts)
            var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
            var userId = await repo.InsertIdentityUserAsync(me.TenantId, me.CompanyId, "agent." + code.ToLowerInvariant(), "AI · " + name,
                code.ToLowerInvariant() + "@agents.conbase.invalid", hasher.Hash(secret), me.UserId);
            var agentId = await repo.InsertAgentAsync(me.TenantId, code, name, desc, input.BusinessDomain, userId, input.OwnerDepartmentId, me.UserId);
            var versionId = await repo.InsertVersionAsync(me.TenantId, agentId, version.Input, version.ToolsJson, version.DelegatesJson, version.RulesJson, me.UserId);
            await repo.SetCurrentVersionAsync(agentId, versionId, me.UserId);
            await audit.WriteAsync("AI_AGENT_CREATE", "ai.Agent", agentId, null, new { code, name, input.BusinessDomain, identityUserId = userId, version = 1 });
            return agentId;
        });
        return await DetailAsync((await repo.AgentAsync(me.TenantId, id))!);
    }

    public async Task<AgentDetail> UpdateAgentAsync(long id, AgentUpdateInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentManage);
        var before = await repo.AgentAsync(me.TenantId, id) ?? throw new NotFoundException("Agent", id);
        var name = AdminService.Required(input.AgentName, "agentName", 150);
        var desc = AdminService.Optional(input.Description, "description", 1000);
        await EnsureDepartmentAsync(input.OwnerDepartmentId);
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateAgentAsync(id, name, desc, input.OwnerDepartmentId, rv, me.UserId))
                throw new ConflictException("Agent đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("AI_AGENT_UPDATE", "ai.Agent", id, new { before.AgentName, before.Description, before.OwnerDepartmentId },
                new { name, desc, input.OwnerDepartmentId });
        });
        return await AgentAsync(id);
    }

    /// <summary>Configuration changes never edit a version in place: a new immutable version is published and becomes current.</summary>
    public async Task<AgentDetail> PublishVersionAsync(long id, AgentVersionInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentManage);
        var agent = await repo.AgentAsync(me.TenantId, id) ?? throw new NotFoundException("Agent", id);
        if (agent.Status == AgentStatus.Retired) throw new BusinessRuleException("AGENT_RETIRED", "Agent đã ngừng sử dụng.");
        var version = await CleanVersionAsync(input, agent.AgentCode);
        await db.InTransactionAsync(async () =>
        {
            var versionId = await repo.InsertVersionAsync(me.TenantId, id, version.Input, version.ToolsJson, version.DelegatesJson, version.RulesJson, me.UserId);
            await SwitchVersionAsync(agent, versionId, "AI_AGENT_VERSION_PUBLISH");
        });
        return await AgentAsync(id);
    }

    /// <summary>Roll back (or forward) to an existing version.</summary>
    public async Task<AgentDetail> ActivateVersionAsync(long id, long versionId)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentManage);
        var agent = await repo.AgentAsync(me.TenantId, id) ?? throw new NotFoundException("Agent", id);
        var version = await repo.VersionAsync(me.TenantId, versionId);
        if (version is null || version.AgentId != id) throw new NotFoundException("Phiên bản", versionId);
        if (agent.CurrentVersionId == versionId) return await AgentAsync(id);
        await db.InTransactionAsync(() => SwitchVersionAsync(agent, versionId, "AI_AGENT_VERSION_ACTIVATE"));
        return await AgentAsync(id);
    }

    private async Task SwitchVersionAsync(AgentRow agent, long versionId, string action)
    {
        await repo.SetCurrentVersionAsync(agent.Id, versionId, me.UserId);
        // autonomy belongs to an evaluated version: a new version starts below EXECUTE until it passes its own evaluation
        if (agent.ExecutionLevel == ExecutionLevels.Execute && !await GateOpenAsync(agent.Id, versionId))
        {
            await repo.SetExecutionLevelAsync(agent.Id, ExecutionLevels.Propose, me.UserId);
            await audit.WriteAsync("AI_AGENT_LEVEL", "ai.Agent", agent.Id, new { Level = ExecutionLevels.Execute },
                new { Level = ExecutionLevels.Propose, Reason = "Phiên bản mới chưa đạt đánh giá – tự hạ mức thực thi" });
        }
        await audit.WriteAsync(action, "ai.Agent", agent.Id, new { agent.CurrentVersionId }, new { CurrentVersionId = versionId });
    }

    public async Task<AgentDetail> ActivateAgentAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentManage);
        var agent = await repo.AgentAsync(me.TenantId, id) ?? throw new NotFoundException("Agent", id);
        if (agent.Status == AgentStatus.Retired) throw new BusinessRuleException("AGENT_RETIRED", "Agent đã ngừng sử dụng, không kích hoạt lại được.");
        if (agent.CurrentVersionId is null) throw new BusinessRuleException("AGENT_NO_VERSION", "Agent chưa có cấu hình.");
        if ((await repo.IdentityRolesAsync(me.TenantId, agent.IdentityUserId)).Count == 0)
            throw new BusinessRuleException("AGENT_NO_ROLE", "Danh tính của agent chưa được gán vai trò nào – agent sẽ không có quyền đọc dữ liệu.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetAgentStatusAsync(id, AgentStatus.Active, null, me.UserId);
            await audit.WriteAsync("AI_AGENT_ACTIVATE", "ai.Agent", id, new { agent.Status }, new { Status = AgentStatus.Active });
        });
        return await AgentAsync(id);
    }

    public async Task<AgentDetail> PauseAgentAsync(long id, StatusReasonInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentManage);
        var agent = await repo.AgentAsync(me.TenantId, id) ?? throw new NotFoundException("Agent", id);
        var reason = AdminService.Required(input.Reason, "reason", 500);
        if (agent.Status != AgentStatus.Active) throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ tạm dừng được agent đang hoạt động.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetAgentStatusAsync(id, AgentStatus.Paused, reason, me.UserId);
            await repo.CancelAgentRunsAsync(id, "Agent bị tạm dừng: " + reason, clock.UtcNow);
            await audit.WriteAsync("AI_AGENT_PAUSE", "ai.Agent", id, new { agent.Status }, new { Status = AgentStatus.Paused, reason });
        });
        return await AgentAsync(id);
    }

    public async Task<AgentDetail> RetireAgentAsync(long id, StatusReasonInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentManage);
        var agent = await repo.AgentAsync(me.TenantId, id) ?? throw new NotFoundException("Agent", id);
        var reason = AdminService.Required(input.Reason, "reason", 500);
        if (agent.Status == AgentStatus.Retired) return await AgentAsync(id);
        await db.InTransactionAsync(async () =>
        {
            await repo.SetAgentStatusAsync(id, AgentStatus.Retired, reason, me.UserId);
            await repo.CancelAgentRunsAsync(id, "Agent ngừng sử dụng: " + reason, clock.UtcNow);
            await repo.SetIdentityLockedAsync(agent.IdentityUserId, true, me.UserId); // identity loses every permission
            await audit.WriteAsync("AI_AGENT_RETIRE", "ai.Agent", id, new { agent.Status }, new { Status = AgentStatus.Retired, reason });
        });
        authz.InvalidateTenantCache(me.TenantId);
        return await AgentAsync(id);
    }

    /// <summary>
    /// The execution level is raised only by a person, never automatically, and EXECUTE requires that the latest evaluation of the CURRENT version
    /// met its thresholds (accuracy, tool success, hallucination rate, number of cases).
    /// </summary>
    public async Task<AgentDetail> SetExecutionLevelAsync(long id, ExecutionLevelInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentManage);
        var agent = await repo.AgentAsync(me.TenantId, id) ?? throw new NotFoundException("Agent", id);
        if (!ExecutionLevels.All.Contains(input.Level)) throw ValidationException.For("level", "Mức thực thi không hợp lệ.");
        var reason = AdminService.Optional(input.Reason, "reason", 500);
        var raising = ExecutionLevels.Rank(input.Level) > ExecutionLevels.Rank(agent.ExecutionLevel);
        if (raising && reason is null) throw ValidationException.For("reason", "Nhập lý do nâng mức thực thi.");
        if (input.Level == ExecutionLevels.Execute && (agent.CurrentVersionId is not { } vid || !await GateOpenAsync(id, vid)))
            throw new BusinessRuleException("AUTONOMY_GATE",
                "Chưa đủ điều kiện tự thực hiện: phiên bản hiện tại phải có lần đánh giá gần nhất đạt các ngưỡng (độ chính xác, công cụ thành công, tỷ lệ bịa đặt, số ca kiểm thử).");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetExecutionLevelAsync(id, input.Level, me.UserId);
            await audit.WriteAsync("AI_AGENT_LEVEL", "ai.Agent", id, new { Level = agent.ExecutionLevel }, new { input.Level, reason });
        });
        return await AgentAsync(id);
    }

    public async Task<AgentIdentityDto> AssignIdentityRoleAsync(long id, RoleAssignmentInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentManage);
        await authz.EnsurePermissionAsync(Permissions.Core.RoleManage);
        var agent = await repo.AgentAsync(me.TenantId, id) ?? throw new NotFoundException("Agent", id);
        var role = await admin.GetRoleAsync(me.TenantId, input.RoleId) ?? throw ValidationException.For("roleId", "Vai trò không tồn tại.");
        if (!DataScopeTypes.All.Contains(input.ScopeType)) throw ValidationException.For("scopeType", "Phạm vi dữ liệu không hợp lệ.");
        if (!await admin.ScopeTargetValidAsync(me.TenantId, input)) throw ValidationException.For("scopeType", "Đối tượng phạm vi không hợp lệ.");
        // least privilege: an agent identity never receives administration or approval rights, nor rights that are prohibited for AI
        var forbidden = (await repo.RolePermissionsAsync(role.Id)).Where(p =>
            p.StartsWith("core.") && p != Permissions.Core.PartnerView || p.EndsWith(".approve") || p.StartsWith("ai.") && p != Permissions.Ai.DataPii
            || p.StartsWith("pay.") && !p.EndsWith(".view") || p is Permissions.Inventory.StockPost or Permissions.Workflow.InstanceView).ToList();
        if (forbidden.Count > 0)
            throw new BusinessRuleException("AGENT_ROLE_TOO_BROAD",
                "Vai trò chứa quyền không được cấp cho agent (quản trị, phê duyệt, thanh toán, ghi sổ, quản trị AI): " + string.Join(", ", forbidden.Take(6)));
        await db.InTransactionAsync(async () =>
        {
            var aid = await admin.InsertRoleAssignmentAsync(me.TenantId, agent.IdentityUserId, input, me.UserId);
            await audit.WriteAsync("AI_AGENT_ASSIGN_ROLE", "core.RoleAssignment", aid, null, new { agent = agent.AgentCode, role.RoleCode, input.ScopeType });
        });
        authz.InvalidateTenantCache(me.TenantId);
        return await IdentityAsync(agent);
    }

    public async Task<AgentIdentityDto> RemoveIdentityRoleAsync(long id, long assignmentId)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentManage);
        await authz.EnsurePermissionAsync(Permissions.Core.RoleManage);
        var agent = await repo.AgentAsync(me.TenantId, id) ?? throw new NotFoundException("Agent", id);
        var assignment = (await repo.IdentityRolesAsync(me.TenantId, agent.IdentityUserId)).FirstOrDefault(a => a.Id == assignmentId)
            ?? throw new NotFoundException("Phân quyền", assignmentId);
        await db.InTransactionAsync(async () =>
        {
            await admin.DeleteRoleAssignmentAsync(me.TenantId, assignmentId, me.UserId);
            await audit.WriteAsync("AI_AGENT_REVOKE_ROLE", "core.RoleAssignment", assignmentId, assignment, null);
        });
        authz.InvalidateTenantCache(me.TenantId);
        return await IdentityAsync(agent);
    }

    public async Task<AgentMetrics> MetricsAsync(long id, int days)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentView);
        var agent = await repo.AgentAsync(me.TenantId, id) ?? throw new NotFoundException("Agent", id);
        days = Math.Clamp(days, 1, 365);
        return await repo.AgentMetricsAsync(agent.Id, agent.AgentCode, days, clock.UtcNow.AddDays(-days));
    }

    public async Task<IReadOnlyList<MemoryDto>> MemoryAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentView);
        _ = await repo.AgentAsync(me.TenantId, id) ?? throw new NotFoundException("Agent", id);
        return await repo.MemoryOfAgentAsync(id, clock.UtcNow);
    }

    public async Task DeleteMemoryAsync(long id, long memoryId)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentManage);
        _ = await repo.AgentAsync(me.TenantId, id) ?? throw new NotFoundException("Agent", id);
        if (!await repo.DeleteMemoryAsync(id, memoryId)) throw new NotFoundException("Ghi nhớ", memoryId);
        await audit.WriteAsync("AI_MEMORY_DELETE", "ai.AgentMemory", memoryId, null, null);
    }

    // ================================================================== subscriptions
    public async Task<IReadOnlyList<SubscriptionDto>> SubscriptionsAsync(long? agentId)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentView);
        return await repo.SubscriptionsAsync(me.TenantId, agentId);
    }

    public async Task<SubscriptionDto> CreateSubscriptionAsync(long agentId, SubscriptionInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AutomationManage);
        _ = await repo.AgentAsync(me.TenantId, agentId) ?? throw new NotFoundException("Agent", agentId);
        var (cond, instruction) = CleanSubscription(input);
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertSubscriptionAsync(me.TenantId, agentId, null, input.EventType, cond, instruction, input.IsActive, me.UserId);
            await audit.WriteAsync("AI_SUBSCRIBE", "ai.AgentSubscription", newId, null, new { agentId, input.EventType, cond });
            return newId;
        });
        return (await repo.SubscriptionsAsync(me.TenantId, agentId)).First(s => s.Id == id);
    }

    public async Task<SubscriptionDto> UpdateSubscriptionAsync(long id, SubscriptionInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AutomationManage);
        var before = await repo.SubscriptionAsync(me.TenantId, id) ?? throw new NotFoundException("Đăng ký sự kiện", id);
        var (cond, instruction) = CleanSubscription(input);
        await db.InTransactionAsync(async () =>
        {
            await repo.UpdateSubscriptionAsync(id, input.EventType, cond, instruction, input.IsActive, me.UserId);
            await audit.WriteAsync("AI_SUBSCRIPTION_UPDATE", "ai.AgentSubscription", id, before, new { input.EventType, cond, input.IsActive });
        });
        return (await repo.SubscriptionsAsync(me.TenantId, before.AgentId)).First(s => s.Id == id);
    }

    public async Task DeleteSubscriptionAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AutomationManage);
        var before = await repo.SubscriptionAsync(me.TenantId, id) ?? throw new NotFoundException("Đăng ký sự kiện", id);
        await db.InTransactionAsync(async () =>
        {
            await repo.DeleteSubscriptionAsync(id, me.UserId);
            await audit.WriteAsync("AI_UNSUBSCRIBE", "ai.AgentSubscription", id, before, null);
        });
    }

    private static (string? Conditions, string? Instruction) CleanSubscription(SubscriptionInput input)
    {
        if (!BusinessEventTypes.IsKnown(input.EventType)) throw ValidationException.For("eventType", "Loại sự kiện không có trong danh mục.");
        var conditions = input.Conditions ?? [];
        if (conditions.Count > 10) throw ValidationException.For("conditions", "Tối đa 10 điều kiện.");
        foreach (var c in conditions) JsonPaths.ValidateCondition(c, "conditions");
        return (conditions.Count == 0 ? null : ToolJson.Serialize(conditions), AdminService.Optional(input.Instruction, "instruction", 2000));
    }

    // ================================================================== workflows
    public async Task<IReadOnlyList<WorkflowDto>> WorkflowsAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentView);
        var rows = await repo.WorkflowsAsync(me.TenantId);
        var stats = await repo.WorkflowStatsAsync(me.TenantId, clock.UtcNow.AddDays(-30));
        return rows.Select(w => ToDto(w, stats.GetValueOrDefault(w.Id))).ToList();
    }

    public async Task<WorkflowDto> WorkflowAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentView);
        var w = await repo.WorkflowAsync(me.TenantId, id) ?? throw new NotFoundException("Quy trình tự động", id);
        var stats = await repo.WorkflowStatsAsync(me.TenantId, clock.UtcNow.AddDays(-30));
        return ToDto(w, stats.GetValueOrDefault(w.Id));
    }

    public async Task<WorkflowDto> CreateWorkflowAsync(WorkflowInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AutomationManage);
        var clean = await CleanWorkflowAsync(input);
        if (await repo.WorkflowByCodeAsync(me.TenantId, clean.WorkflowCode) is not null) throw new ConflictException("Mã quy trình đã tồn tại.", "DUPLICATE_CODE");
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertWorkflowAsync(me.TenantId, clean, Conditions(clean), ToolJson.Serialize(clean.Steps), Completion(clean), me.UserId);
            await audit.WriteAsync("AI_WORKFLOW_CREATE", "ai.AutomationWorkflow", newId, null, new { clean.WorkflowCode, clean.TriggerType, clean.EventType });
            return newId;
        });
        return await WorkflowAsync(id);
    }

    /// <summary>Saving bumps the version; runs already started keep the step snapshot they began with.</summary>
    public async Task<WorkflowDto> UpdateWorkflowAsync(long id, WorkflowInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AutomationManage);
        var before = await repo.WorkflowAsync(me.TenantId, id) ?? throw new NotFoundException("Quy trình tự động", id);
        var clean = await CleanWorkflowAsync(input with { WorkflowCode = before.WorkflowCode });
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateWorkflowAsync(id, clean, Conditions(clean), ToolJson.Serialize(clean.Steps), Completion(clean), rv, me.UserId))
                throw new ConflictException("Quy trình đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("AI_WORKFLOW_UPDATE", "ai.AutomationWorkflow", id, new { before.VersionNo, before.StepsJson },
                new { VersionNo = before.VersionNo + 1, Steps = clean.Steps.Count });
        });
        return await WorkflowAsync(id);
    }

    public async Task<WorkflowDto> SetWorkflowStatusAsync(long id, string status)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AutomationManage);
        var w = await repo.WorkflowAsync(me.TenantId, id) ?? throw new NotFoundException("Quy trình tự động", id);
        if (status is not (AgentStatus.Active or AgentStatus.Paused or AgentStatus.Retired)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        if (w.Status == AgentStatus.Retired) throw new BusinessRuleException("WORKFLOW_RETIRED", "Quy trình đã ngừng sử dụng.");
        if (status == AgentStatus.Active)
        {
            // every agent the workflow relies on must exist; inactive agents make the run fail visibly rather than silently
            var steps = JsonSerializer.Deserialize<List<WorkflowStepDef>>(w.StepsJson, ToolJson.Options) ?? [];
            foreach (var code in steps.Where(s => s.AgentCode is not null).Select(s => s.AgentCode!).Distinct())
                if (await repo.AgentByCodeAsync(me.TenantId, code) is null) throw new BusinessRuleException("AGENT_NOT_FOUND", $"Agent {code} không tồn tại.");
        }
        await db.InTransactionAsync(async () =>
        {
            await repo.SetWorkflowStatusAsync(id, status, me.UserId);
            await audit.WriteAsync("AI_WORKFLOW_STATUS", "ai.AutomationWorkflow", id, new { w.Status }, new { Status = status });
        });
        return await WorkflowAsync(id);
    }

    private async Task<WorkflowInput> CleanWorkflowAsync(WorkflowInput i)
    {
        var code = (i.WorkflowCode ?? "").Trim().ToUpperInvariant();
        if (!CodePattern().IsMatch(code)) throw ValidationException.For("workflowCode", "Mã quy trình gồm chữ in hoa, số, dấu gạch dưới.");
        var name = AdminService.Required(i.WorkflowName, "workflowName", 255);
        if (i.TriggerType is not ("EVENT" or "SCHEDULE" or "MANUAL")) throw ValidationException.For("triggerType", "Kiểu kích hoạt không hợp lệ.");
        if (i.TriggerType == "EVENT" && (i.EventType is null || !BusinessEventTypes.IsKnown(i.EventType)))
            throw ValidationException.For("eventType", "Chọn loại sự kiện trong danh mục.");
        if (i.TriggerType == "SCHEDULE" && i.ScheduleMinutes is not (>= 15 and <= 10080)) throw ValidationException.For("scheduleMinutes", "Chu kỳ từ 15 phút đến 7 ngày.");
        if (i.TimeoutSeconds is < 30 or > 86400) throw ValidationException.For("timeoutSeconds", "Thời hạn từ 30 giây đến 24 giờ.");
        if (i.MaxRetries is < 0 or > 10) throw ValidationException.For("maxRetries", "Số lần thử lại từ 0 đến 10.");
        foreach (var c in i.Conditions ?? []) JsonPaths.ValidateCondition(c, "conditions");
        if (i.CompletionCriteria is { } cc) JsonPaths.ValidateCondition(cc, "completionCriteria");
        if (i.EscalationRoleId is { } rid && await admin.GetRoleAsync(me.TenantId, rid) is null) throw ValidationException.For("escalationRoleId", "Vai trò không tồn tại.");
        if (i.Steps is not { Count: > 0 and <= 20 }) throw ValidationException.For("steps", "Quy trình cần từ 1 đến 20 bước.");
        var keys = new HashSet<string>();
        var steps = new List<WorkflowStepDef>();
        foreach (var s in i.Steps)
        {
            var key = (s.Key ?? "").Trim();
            if (!Regex.IsMatch(key, "^[a-z][a-z0-9_]{0,49}$") || !keys.Add(key)) throw ValidationException.For("steps", $"Khóa bước '{key}' không hợp lệ hoặc bị trùng.");
            if (!StepTypes.All.Contains(s.Type)) throw ValidationException.For("steps", $"Loại bước '{s.Type}' không hợp lệ.");
            var stepName = AdminService.Required(s.Name, "steps.name", 255);
            if (s.Type is StepTypes.Agent or StepTypes.Tool)
            {
                if (s.AgentCode is null || await repo.AgentByCodeAsync(me.TenantId, s.AgentCode.Trim().ToUpperInvariant()) is null)
                    throw ValidationException.For("steps", $"Bước '{key}' cần agent hợp lệ.");
                if (s.Type == StepTypes.Agent && string.IsNullOrWhiteSpace(s.Instruction)) throw ValidationException.For("steps", $"Bước '{key}' cần nhiệm vụ.");
                if (s.Type == StepTypes.Tool && (s.ToolCode is null || tools.Find(s.ToolCode) is null)) throw ValidationException.For("steps", $"Bước '{key}' cần công cụ hợp lệ.");
            }
            if (s.Type == StepTypes.Condition)
            {
                if (s.Condition is null) throw ValidationException.For("steps", $"Bước điều kiện '{key}' cần điều kiện.");
                JsonPaths.ValidateCondition(s.Condition, "steps.condition");
                if (s.OnFalse is not (null or "COMPLETE" or "FAIL" or "CONTINUE")) throw ValidationException.For("steps", "onFalse: COMPLETE | FAIL | CONTINUE.");
            }
            if (s.RequireApprovalWhen is { } r) JsonPaths.ValidateCondition(r, "steps.requireApprovalWhen");
            if (s.OnError is not (null or "RETRY" or "FAIL" or "CONTINUE" or "ESCALATE")) throw ValidationException.For("steps", "onError: RETRY | FAIL | CONTINUE | ESCALATE.");
            if (s.Type == StepTypes.Notify && s.NotifyRoleCode is { } rc && await repo.RoleByCodeAsync(me.TenantId, rc) is null)
                throw ValidationException.For("steps", $"Vai trò nhận thông báo '{rc}' không tồn tại.");
            if ((s.Instruction?.Length ?? 0) > 4000 || (s.NotifyBody?.Length ?? 0) > 2000 || (s.NotifyTitle?.Length ?? 0) > 200)
                throw ValidationException.For("steps", "Nội dung bước quá dài.");
            steps.Add(s with { Key = key, Name = stepName, AgentCode = s.AgentCode?.Trim().ToUpperInvariant() });
        }
        return i with { WorkflowCode = code, WorkflowName = name, Description = AdminService.Optional(i.Description, "description", 1000), Steps = steps };
    }

    private static string? Conditions(WorkflowInput w) => w.Conditions is { Count: > 0 } c ? ToolJson.Serialize(c) : null;
    private static string? Completion(WorkflowInput w) => w.CompletionCriteria is { } c ? ToolJson.Serialize(c) : null;

    private static WorkflowDto ToDto(WorkflowRow w, (int Runs, decimal Rate) stats) => new(w.Id, w.WorkflowCode, w.WorkflowName, w.Description, w.TriggerType,
        w.EventType, w.ScheduleMinutes, w.ConditionsJson is null ? [] : JsonSerializer.Deserialize<List<EventCondition>>(w.ConditionsJson, ToolJson.Options) ?? [],
        JsonSerializer.Deserialize<List<WorkflowStepDef>>(w.StepsJson, ToolJson.Options) ?? [], w.TimeoutSeconds, w.MaxRetries,
        w.CompletionCriteria is null ? null : JsonSerializer.Deserialize<EventCondition>(w.CompletionCriteria, ToolJson.Options), w.EscalationRoleId,
        w.EscalationRoleName, w.Status, w.VersionNo, stats.Runs, stats.Rate, Convert.ToBase64String(w.RowVersion));

    // ================================================================== runs
    /// <summary>A run (its input, tool calls and outputs) is visible only inside the caller's company and project scope – the agent's own
    /// identity may have read more than the person looking at the run is allowed to see.</summary>
    private async Task<RunRow> ScopedRunAsync(long id)
    {
        var run = await repo.RunAsync(me.TenantId, id);
        if (run is null || run.CompanyId != me.CompanyId) throw new NotFoundException("Lượt chạy", id);
        if (run.ProjectId is { } pid)
        {
            try { await authz.EnsureProjectAccessAsync(pid, Permissions.Project.View); }
            catch (Exception e) when (e is NotFoundException or ForbiddenException) { throw new NotFoundException("Lượt chạy", id); }
        }
        return run;
    }

    public async Task<PagedResult<RunListItem>> RunsAsync(RunQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentView);
        if (q.Status is not null && !RunStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        return await repo.ListRunsAsync(me.TenantId, me.CompanyId, await authz.GetProjectScopeAsync(Permissions.Project.View), me.UserId, q);
    }

    public async Task<RunDetail> RunAsync(long id)
    {
        var perms = await authz.GetPermissionsAsync();
        if (!perms.Contains(Permissions.Ai.AgentView)) throw new ForbiddenException();
        var run = await ScopedRunAsync(id);
        var item = (await repo.RunItemAsync(me.TenantId, id))!;
        var evt = run.EventId is { } eid ? await repo.EventAsync(me.TenantId, eid) : null;
        var context = AiOrchestrator.Parse(run.ContextJson);
        context.Remove("workflowSteps"); // shown on the workflow page; the snapshot is kept in the database
        return new RunDetail(item, run.Instruction, run.Summary, run.Error, run.Attempt, run.MaxAttempts, run.DeadlineAt, run.ParentRunId, run.EventId, evt,
            ToolJson.Element(context.ToJsonString()), await repo.StepsAsync(id), await repo.ToolExecsAsync(id), await repo.RunProposalsAsync(id),
            await repo.ChildRunsAsync(id), run.FeedbackNote, perms.Contains(Permissions.Ai.RunControl));
    }

    public async Task<RunDetail> StartRunAsync(ManualRunInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.RunControl);
        if ((input.AgentId is null) == (input.WorkflowId is null)) throw ValidationException.For("agentId", "Chọn một agent hoặc một quy trình.");
        if (options.KillSwitch || (await repo.SettingAsync(me.TenantId)).KillSwitch)
            throw new BusinessRuleException("AI_KILL_SWITCH", "AI đang bị dừng khẩn cấp.");
        var instruction = AdminService.Optional(input.Instruction, "instruction", 4000);
        JsonNode? data = input.Input is { ValueKind: JsonValueKind.Object } i ? JsonNode.Parse(i.GetRawText()) : null;
        if (input.ProjectId is { } pid) await authz.EnsureProjectAccessAsync(pid, Permissions.Project.View);
        long? runId;
        if (input.AgentId is { } agentId)
        {
            var agent = await repo.AgentAsync(me.TenantId, agentId) ?? throw new NotFoundException("Agent", agentId);
            if (agent.Status != AgentStatus.Active || agent.CurrentVersionId is not { } vid)
                throw new BusinessRuleException("AGENT_NOT_ACTIVE", "Agent chưa được kích hoạt.");
            if (instruction is null) throw ValidationException.For("instruction", "Nhập nhiệm vụ cho agent.");
            var version = (await repo.VersionAsync(me.TenantId, vid))!;
            if (await repo.RunsSinceAsync(agentId, clock.UtcNow.AddHours(-1)) >= version.MaxRunsPerHour)
                throw new BusinessRuleException("RATE_LIMITED", $"Agent đã đạt giới hạn {version.MaxRunsPerHour} lượt chạy/giờ.");
            runId = await repo.InsertRunAsync(new NewRun(me.TenantId, me.CompanyId, RunTriggers.Manual, null, null, null, null, agentId, vid, null, input.ProjectId,
                Trim($"{agent.AgentName}: {instruction}", 255)!, instruction, new JsonObject { ["input"] = data }.ToJsonString(), 3,
                clock.UtcNow.AddSeconds(Math.Max(version.TimeoutSeconds * 4, 600)), false, $"man:{Guid.NewGuid():N}", me.UserId));
        }
        else
        {
            var wf = await repo.WorkflowAsync(me.TenantId, input.WorkflowId!.Value) ?? throw new NotFoundException("Quy trình tự động", input.WorkflowId!.Value);
            if (wf.Status != AgentStatus.Active) throw new BusinessRuleException("WORKFLOW_NOT_ACTIVE", "Quy trình chưa được kích hoạt.");
            runId = await AiEventDispatcher.CreateWorkflowRunAsync(repo, clock, wf, null, null, $"man:{Guid.NewGuid():N}", me.UserId, data, input.ProjectId,
                RunTriggers.Manual);
        }
        await audit.WriteAsync("AI_RUN_START", "ai.AgentRun", runId, null, new { input.AgentId, input.WorkflowId, instruction });
        return await RunAsync(runId!.Value);
    }

    public async Task<RunDetail> CancelRunAsync(long id, StatusReasonInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.RunControl);
        var run = await ScopedRunAsync(id);
        var reason = AdminService.Required(input.Reason, "reason", 500);
        if (RunStatus.Terminal.Contains(run.Status)) throw new BusinessRuleException("INVALID_TRANSITION", "Lượt chạy đã kết thúc.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.CancelRunAsync(id, "Hủy bởi người dùng: " + reason, clock.UtcNow))
                throw new ConflictException("Lượt chạy vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.RejectRunProposalsAsync(id, me.UserId, "Lượt chạy bị hủy");
            await audit.WriteAsync("AI_RUN_CANCEL", "ai.AgentRun", id, new { run.Status }, new { Status = RunStatus.Cancelled, reason });
        });
        return await RunAsync(id);
    }

    /// <summary>Resumes a failed/escalated/timed-out run from the step that failed (completed steps and executed drafts are not repeated).</summary>
    public async Task<RunDetail> RetryRunAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.RunControl);
        var run = await ScopedRunAsync(id);
        if (run.Status is not (RunStatus.Failed or RunStatus.Escalated or RunStatus.TimedOut) || run.IsDryRun || run.TriggerType == RunTriggers.Delegation)
            throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ chạy lại được lượt chạy lỗi, leo thang hoặc quá hạn.");
        if (options.KillSwitch || (await repo.SettingAsync(me.TenantId)).KillSwitch) throw new BusinessRuleException("AI_KILL_SWITCH", "AI đang bị dừng khẩn cấp.");
        await db.InTransactionAsync(async () =>
        {
            await repo.RetryRunAsync(id, clock.UtcNow.AddHours(1));
            await audit.WriteAsync("AI_RUN_RETRY", "ai.AgentRun", id, new { run.Status, run.Error }, new { Status = RunStatus.Queued });
        });
        return await RunAsync(id);
    }

    public async Task<RunDetail> FeedbackAsync(long id, FeedbackInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.RunControl);
        var run = await ScopedRunAsync(id);
        if (!RunFeedback.All.Contains(input.Feedback)) throw ValidationException.For("feedback", "Đánh giá không hợp lệ.");
        if (!RunStatus.Terminal.Contains(run.Status)) throw new BusinessRuleException("RUN_NOT_FINISHED", "Chỉ đánh giá lượt chạy đã kết thúc.");
        var note = AdminService.Optional(input.Note, "note", 1000);
        if (input.Feedback != RunFeedback.Correct && note is null) throw ValidationException.For("note", "Mô tả sai sót để cải thiện agent.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetFeedbackAsync(id, input.Feedback, note, me.UserId);
            await audit.WriteAsync("AI_RUN_FEEDBACK", "ai.AgentRun", id, new { run.Feedback }, new { input.Feedback, note });
        });
        return await RunAsync(id);
    }

    // ================================================================== events
    public async Task<IReadOnlyList<EventTypeDto>> EventTypesAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentView);
        var stats = await repo.EventStatsAsync(me.TenantId, clock.UtcNow.AddDays(-30));
        return BusinessEventTypes.Catalogue.Select(c =>
        {
            var s = stats.GetValueOrDefault(c.EventType);
            return new EventTypeDto(c.EventType, c.Description, c.Source, c.Emitted, s.Subscribers, s.Last30);
        }).ToList();
    }

    public async Task<PagedResult<BusinessEventDto>> EventsAsync(EventQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentView);
        return await repo.ListEventsAsync(me.TenantId, q);
    }

    /// <summary>Puts a dead-lettered (or legacy FAILED) event back in the queue after a person has looked at the cause.</summary>
    public async Task<BusinessEventDto> RequeueEventAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AutomationManage);
        var e = await repo.EventAsync(me.TenantId, id) ?? throw new NotFoundException("Sự kiện", id);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.RequeueEventAsync(me.TenantId, id))
                throw new BusinessRuleException("EVENT_NOT_DEAD_LETTER", "Chỉ đưa lại hàng đợi sự kiện đang ở trạng thái DEAD_LETTER hoặc FAILED.");
            await audit.WriteAsync("REQUEUE", "ai.BusinessEvent", id, new { e.Status, e.Attempts, e.LastError }, new { Status = "PENDING" });
        });
        return (await repo.EventAsync(me.TenantId, id))!;
    }

    /// <summary>Publishes a test event (source MANUAL) to try subscriptions and workflows. Agents still act only within their own permissions.</summary>
    public async Task<BusinessEventDto> SimulateEventAsync(SimulateEventInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AutomationManage);
        if (!BusinessEventTypes.IsKnown(input.EventType)) throw ValidationException.For("eventType", "Loại sự kiện không có trong danh mục.");
        var entity = AdminService.Required(input.EntityType, "entityType", 100);
        if (input.Payload.ValueKind != JsonValueKind.Object) throw ValidationException.For("payload", "Payload phải là đối tượng JSON.");
        var payload = input.Payload.GetRawText();
        if (payload.Length > 20_000) throw ValidationException.For("payload", "Payload quá lớn.");
        if (input.ProjectId is { } pid) await authz.EnsureProjectAccessAsync(pid, Permissions.Project.View);
        var key = $"manual:{Guid.NewGuid():N}";
        await db.InTransactionAsync(async () =>
        {
            await repo.InsertEventAsync(me.TenantId, me.CompanyId, input.EventType, entity, input.EntityId, input.ProjectId, payload, key, me.UserId, "MANUAL");
            await audit.WriteAsync("AI_EVENT_SIMULATE", "ai.BusinessEvent", null, null, new { input.EventType, entity, input.EntityId });
        });
        return (await repo.EventByKeyAsync(me.TenantId, key))!;
    }

    // ================================================================== tools
    public async Task<IReadOnlyList<ToolDto>> ToolsAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentView);
        var settings = (await repo.ToolSettingsAsync(me.TenantId)).ToDictionary(s => s.ToolCode);
        var stats = await repo.ToolStatsAsync(me.TenantId, clock.UtcNow.AddDays(-30));
        var usage = await repo.ToolUsageByAgentsAsync(me.TenantId);
        return tools.All.OrderBy(t => t.Definition.Domain).ThenBy(t => t.Definition.Code).Select(t =>
        {
            var d = t.Definition;
            var s = settings.GetValueOrDefault(d.Code);
            var st = stats.GetValueOrDefault(d.Code);
            return new ToolDto(d.Code, d.Name, d.Description, d.Domain, d.Schema, d.OutputSchema is null ? null : ToolJson.Element(d.OutputSchema),
                d.RequiredPermission, d.Risk, d.Category, d.SupportsDryRun, s?.IsEnabled ?? true, s?.AlwaysRequireApproval ?? false, s?.MaxCallsPerHour,
                st.Calls, st.Failures, usage.GetValueOrDefault(d.Code));
        }).ToList();
    }

    public async Task<IReadOnlyList<ToolDto>> SetToolSettingAsync(string code, ToolSettingInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AutomationManage);
        var tool = tools.Find(code) ?? throw new NotFoundException("Công cụ", code);
        if (tool.Definition.Category == ToolCategories.Result && !input.IsEnabled) throw new BusinessRuleException("TOOL_REQUIRED", "Công cụ nộp kết quả không tắt được.");
        if (input.MaxCallsPerHour is < 1 or > 100000) throw ValidationException.For("maxCallsPerHour", "Giới hạn từ 1 đến 100000 lần/giờ.");
        await db.InTransactionAsync(async () =>
        {
            await repo.UpsertToolSettingAsync(me.TenantId, tool.Definition.Code, input, me.UserId);
            await audit.WriteAsync("AI_TOOL_SETTING", "ai.ToolSetting", null, null, new { tool.Definition.Code, input.IsEnabled, input.AlwaysRequireApproval, input.MaxCallsPerHour });
        });
        return await ToolsAsync();
    }

    // ================================================================== knowledge base
    public async Task<IReadOnlyList<KnowledgeListItem>> KnowledgeAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentView);
        return await repo.KnowledgeListAsync(me.TenantId);
    }

    public async Task<KnowledgeDetail> KnowledgeDocAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentView);
        return await repo.KnowledgeAsync(me.TenantId, id) ?? throw new NotFoundException("Tài liệu tri thức", id);
    }

    public async Task<KnowledgeDetail> SaveKnowledgeAsync(long? id, KnowledgeInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.KnowledgeManage);
        var title = AdminService.Required(input.Title, "title", 255);
        if (!AgentDomains.All.Contains(input.Domain)) throw ValidationException.For("domain", "Lĩnh vực không hợp lệ.");
        var content = (input.Content ?? "").Trim();
        if (content.Length is < 20 or > 200_000) throw ValidationException.For("content", "Nội dung từ 20 đến 200.000 ký tự.");
        var tags = AdminService.Optional(input.Tags, "tags", 500);
        var chunks = Chunk(content);
        var savedId = await db.InTransactionAsync(async () =>
        {
            long docId;
            if (id is { } existing)
            {
                _ = await repo.KnowledgeAsync(me.TenantId, existing) ?? throw new NotFoundException("Tài liệu tri thức", existing);
                if (!await repo.UpdateKnowledgeAsync(existing, title, input.Domain, content, tags, input.IsActive, Partners.PartnerService.ParseRowVersion(input.RowVersion), me.UserId))
                    throw new ConflictException("Tài liệu đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
                docId = existing;
            }
            else docId = await repo.InsertKnowledgeAsync(me.TenantId, title, input.Domain, content, tags, input.IsActive, me.UserId);
            await repo.ReplaceChunksAsync(me.TenantId, docId, chunks);
            await audit.WriteAsync(id is null ? "AI_KNOWLEDGE_CREATE" : "AI_KNOWLEDGE_UPDATE", "ai.KnowledgeDocument", docId, null, new { title, input.Domain, chunks = chunks.Count });
            return docId;
        });
        return (await repo.KnowledgeAsync(me.TenantId, savedId))!;
    }

    public async Task DeleteKnowledgeAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.KnowledgeManage);
        var before = await repo.KnowledgeAsync(me.TenantId, id) ?? throw new NotFoundException("Tài liệu tri thức", id);
        await db.InTransactionAsync(async () =>
        {
            await repo.DeleteKnowledgeAsync(id, me.UserId);
            await audit.WriteAsync("AI_KNOWLEDGE_DELETE", "ai.KnowledgeDocument", id, new { before.Title }, null);
        });
    }

    /// <summary>Paragraph-aware chunks of at most ~1500 characters.</summary>
    public static IReadOnlyList<string> Chunk(string content)
    {
        var chunks = new List<string>();
        var current = new System.Text.StringBuilder();
        foreach (var para in content.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            for (var start = 0; start < para.Length; start += 1500)
            {
                var piece = para.Substring(start, Math.Min(1500, para.Length - start));
                if (current.Length + piece.Length + 2 > 1500 && current.Length > 0)
                {
                    chunks.Add(current.ToString());
                    current.Clear();
                }
                if (current.Length > 0) current.Append("\n\n");
                current.Append(piece);
            }
        }
        if (current.Length > 0) chunks.Add(current.ToString());
        return chunks;
    }

    // ================================================================== cost
    public async Task<CostReport> CostAsync(DateOnly? from, DateOnly? to, string? groupBy)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentView);
        var f = from ?? new DateOnly(clock.Today.Year, clock.Today.Month, 1);
        var t = to ?? clock.Today;
        if (t < f) throw ValidationException.For("to", "Đến ngày phải sau từ ngày.");
        if (t.DayNumber - f.DayNumber > 366) throw ValidationException.For("to", "Tối đa 1 năm.");
        var g = (groupBy ?? "agent").ToLowerInvariant();
        if (g is not ("agent" or "department" or "project" or "model" or "day")) throw ValidationException.For("groupBy", "Nhóm theo agent | department | project | model | day.");
        var rows = await repo.CostAsync(me.TenantId, f.ToDateTime(TimeOnly.MinValue), t.AddDays(1).ToDateTime(TimeOnly.MinValue), g);
        return new CostReport(f, t, g, rows.Sum(r => r.Cost), rows.Sum(r => r.TokensIn + r.TokensOut), rows);
    }

    // ================================================================== helpers
    internal async Task<bool> GateOpenAsync(long agentId, long versionId) =>
        await repo.LatestEvalAsync(agentId, versionId) is { Status: "COMPLETED", MeetsThresholds: true };

    private async Task<AgentDetail> DetailAsync(AgentRow a)
    {
        var current = a.CurrentVersionId is { } vid ? await repo.VersionAsync(me.TenantId, vid) : null;
        var provider = current?.ProviderId is { } pid ? await ai.ProviderAsync(me.TenantId, pid) : null;
        var latest = current is null ? null : await repo.LatestEvalAsync(a.Id, current.Id);
        return new AgentDetail(a.Id, a.AgentCode, a.AgentName, a.Description, a.BusinessDomain, a.Status, a.StatusReason, a.ExecutionLevel,
            a.OwnerDepartmentId, a.OwnerDepartmentId is { } d ? await repo.DepartmentNameAsync(me.TenantId, d) : null, current is null ? null : ToDto(current, provider?.DisplayName),
            await repo.VersionsAsync(a.Id, a.CurrentVersionId), await IdentityAsync(a), latest, latest is { Status: "COMPLETED", MeetsThresholds: true },
            Convert.ToBase64String(a.RowVersion), a.CreatedAt);
    }

    private async Task<AgentIdentityDto> IdentityAsync(AgentRow a)
    {
        var (userName, locked) = await repo.IdentityInfoAsync(a.IdentityUserId);
        return new AgentIdentityDto(a.IdentityUserId, userName, locked, await repo.IdentityRolesAsync(me.TenantId, a.IdentityUserId));
    }

    internal static AgentVersionDto ToDto(AgentVersionRow v, string? providerName) => new(v.Id, v.VersionNo, v.SystemInstructions, v.ProviderId, providerName,
        v.ModelTier, v.ModelOverride, JsonSerializer.Deserialize<List<string>>(v.AllowedToolsJson) ?? [],
        v.AllowedDelegatesJson is null ? [] : JsonSerializer.Deserialize<List<string>>(v.AllowedDelegatesJson) ?? [],
        v.ApprovalRulesJson is null ? [] : JsonSerializer.Deserialize<List<ApprovalRule>>(v.ApprovalRulesJson, ToolJson.Options) ?? [], v.MaxSteps, v.MaxToolCalls,
        v.TimeoutSeconds, v.MaxRunsPerHour, v.MonthlyTokenLimit, v.MonthlyCostLimit, v.MemoryEnabled, v.MemoryRetentionDays, v.MinEvalAccuracy, v.MinToolSuccess,
        v.MaxHallucinationRate, v.MinEvalCases, v.ChangeNote, v.CreatedAt, v.CreatedByName);

    public sealed record CleanVersion(AgentVersionInput Input, string ToolsJson, string? DelegatesJson, string? RulesJson);

    private async Task<CleanVersion> CleanVersionAsync(AgentVersionInput i, string selfCode)
    {
        if (i is null) throw ValidationException.For("version", "Thiếu cấu hình.");
        var instructions = (i.SystemInstructions ?? "").Trim();
        if (instructions.Length is < 20 or > 20_000) throw ValidationException.For("systemInstructions", "Chỉ dẫn hệ thống từ 20 đến 20.000 ký tự.");
        if (i.ProviderId is { } pid && await ai.ProviderAsync(me.TenantId, pid) is null) throw ValidationException.For("providerId", "Nhà cung cấp AI không tồn tại.");
        if (!ModelTiers.All.Contains(i.ModelTier)) throw ValidationException.For("modelTier", "Hạng mô hình: SMALL | STANDARD | LARGE.");
        var modelOverride = AdminService.Optional(i.ModelOverride, "modelOverride", 100);
        var allowed = (i.AllowedTools ?? []).Select(t => t.Trim()).Distinct().ToList();
        if (allowed.Count > 50) throw ValidationException.For("allowedTools", "Tối đa 50 công cụ.");
        foreach (var t in allowed)
            if (tools.Find(t) is not { } tool || tool.Definition.Code != t || tool.Definition.Category == ToolCategories.Result)
                throw ValidationException.For("allowedTools", $"Công cụ '{t}' không có trong Tool Registry.");
        var delegates = (i.AllowedDelegates ?? []).Select(d => d.Trim().ToUpperInvariant()).Distinct().ToList();
        if (delegates.Count > 10) throw ValidationException.For("allowedDelegates", "Tối đa 10 agent.");
        foreach (var d in delegates)
            if (d == selfCode || await repo.AgentByCodeAsync(me.TenantId, d) is null) throw ValidationException.For("allowedDelegates", $"Agent '{d}' không hợp lệ.");
        if (delegates.Count > 0 && !allowed.Contains("agent.delegate")) throw ValidationException.For("allowedDelegates", "Cần cấp công cụ agent.delegate để giao việc.");
        var rules = (i.ApprovalRules ?? []).ToList();
        if (rules.Count > 20) throw ValidationException.For("approvalRules", "Tối đa 20 quy tắc.");
        foreach (var r in rules)
        {
            if (!allowed.Contains(r.ToolCode)) throw ValidationException.For("approvalRules", $"Quy tắc cho công cụ '{r.ToolCode}' không được cấp.");
            JsonPaths.ValidateCondition(new EventCondition(r.Field, r.Op, r.Value), "approvalRules");
            if ((r.Reason?.Length ?? 0) > 300) throw ValidationException.For("approvalRules", "Lý do tối đa 300 ký tự.");
        }
        if (i.MaxSteps is < 1 or > 30) throw ValidationException.For("maxSteps", "Số vòng từ 1 đến 30.");
        if (i.MaxToolCalls is < 1 or > 100) throw ValidationException.For("maxToolCalls", "Số lệnh gọi công cụ từ 1 đến 100.");
        if (i.TimeoutSeconds is < 10 or > 3600) throw ValidationException.For("timeoutSeconds", "Thời hạn từ 10 đến 3600 giây.");
        if (i.MaxRunsPerHour is < 1 or > 1000) throw ValidationException.For("maxRunsPerHour", "Từ 1 đến 1000 lượt/giờ.");
        if (i.MonthlyTokenLimit is < 0 || i.MonthlyCostLimit is < 0) throw ValidationException.For("monthlyCostLimit", "Ngân sách không được âm.");
        if (i.MemoryRetentionDays is < 1 or > 3650) throw ValidationException.For("memoryRetentionDays", "Lưu từ 1 đến 3650 ngày.");
        if (i.MinEvalAccuracy is < 0 or > 1 || i.MinToolSuccess is < 0 or > 1 || i.MaxHallucinationRate is < 0 or > 1)
            throw ValidationException.For("minEvalAccuracy", "Ngưỡng là tỷ lệ từ 0 đến 1.");
        if (i.MinEvalCases is < 1 or > 1000) throw ValidationException.For("minEvalCases", "Số ca tối thiểu từ 1 đến 1000.");
        if (i.MemoryEnabled && !allowed.Contains("memory.recall") && !allowed.Contains("memory.save"))
            throw ValidationException.For("memoryEnabled", "Bật bộ nhớ cần cấp memory.recall hoặc memory.save.");
        var clean = i with
        {
            SystemInstructions = instructions, ModelOverride = modelOverride, AllowedTools = allowed, AllowedDelegates = delegates, ApprovalRules = rules,
            ChangeNote = AdminService.Optional(i.ChangeNote, "changeNote", 500),
        };
        return new CleanVersion(clean, JsonSerializer.Serialize(allowed), delegates.Count == 0 ? null : JsonSerializer.Serialize(delegates),
            rules.Count == 0 ? null : ToolJson.Serialize(rules));
    }

    private async Task EnsureDepartmentAsync(long? departmentId)
    {
        if (departmentId is { } d && await repo.DepartmentNameAsync(me.TenantId, d) is null) throw ValidationException.For("ownerDepartmentId", "Phòng ban không tồn tại.");
    }

    private DateTime DayStart() => clock.Today.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
    private DateTime MonthStart() => new(clock.Today.Year, clock.Today.Month, 1, 0, 0, 0, DateTimeKind.Utc);
    private static string? Trim(string? s, int max) => s is null ? null : s.Length > max ? s[..max] : s;
}
