using System.Text.Json;
using System.Text.Json.Nodes;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.AiOs;

/// <summary>
/// Evaluation framework: test suites per agent, run as dry-run agent runs (write tools are simulated, nothing is changed) and graded against
/// expectations. Metrics: accuracy, task completion, tool success, hallucination (ungrounded references), exceptions, cost and time.
/// A passing evaluation of the current version is the only way to unlock EXECUTE – and even then a person has to raise the level.
/// </summary>
public sealed class EvaluationService(IAiOsRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit, IClock clock,
    AiOsOptions options)
{
    public async Task<IReadOnlyList<EvalSuiteDto>> SuitesAsync(long? agentId)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentView);
        var suites = await repo.EvalSuitesAsync(me.TenantId, agentId);
        var list = new List<EvalSuiteDto>();
        foreach (var s in suites) list.Add(await AssembleAsync(s));
        return list;
    }

    public async Task<EvalSuiteDto> SuiteAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentView);
        var s = await repo.EvalSuiteAsync(me.TenantId, id) ?? throw new NotFoundException("Bộ kiểm thử", id);
        return await AssembleAsync(s);
    }

    public async Task<EvalSuiteDto> CreateSuiteAsync(EvalSuiteInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.EvalRun);
        _ = await repo.AgentAsync(me.TenantId, input.AgentId) ?? throw ValidationException.For("agentId", "Agent không tồn tại.");
        var name = AdminService.Required(input.SuiteName, "suiteName", 255);
        var desc = AdminService.Optional(input.Description, "description", 1000);
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertEvalSuiteAsync(me.TenantId, input.AgentId, name, desc, me.UserId);
            await audit.WriteAsync("AI_EVAL_SUITE_CREATE", "ai.EvalSuite", newId, null, new { input.AgentId, name });
            return newId;
        });
        return await SuiteAsync(id);
    }

    public async Task<EvalSuiteDto> AddCaseAsync(long suiteId, EvalCaseInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.EvalRun);
        _ = await repo.EvalSuiteAsync(me.TenantId, suiteId) ?? throw new NotFoundException("Bộ kiểm thử", suiteId);
        var (name, inputJson, expectedJson) = Clean(input);
        await db.InTransactionAsync(async () =>
        {
            var id = await repo.InsertEvalCaseAsync(me.TenantId, suiteId, name, inputJson, expectedJson, input.IsActive, me.UserId);
            await audit.WriteAsync("AI_EVAL_CASE_CREATE", "ai.EvalCase", id, null, new { suiteId, name });
        });
        return await SuiteAsync(suiteId);
    }

    public async Task<EvalSuiteDto> UpdateCaseAsync(long suiteId, long caseId, EvalCaseInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.EvalRun);
        _ = await repo.EvalSuiteAsync(me.TenantId, suiteId) ?? throw new NotFoundException("Bộ kiểm thử", suiteId);
        var before = (await repo.EvalCasesAsync(suiteId)).FirstOrDefault(c => c.Id == caseId) ?? throw new NotFoundException("Ca kiểm thử", caseId);
        var (name, inputJson, expectedJson) = Clean(input);
        await db.InTransactionAsync(async () =>
        {
            await repo.UpdateEvalCaseAsync(caseId, name, inputJson, expectedJson, input.IsActive);
            await audit.WriteAsync("AI_EVAL_CASE_UPDATE", "ai.EvalCase", caseId, new { before.CaseName, before.ExpectedJson }, new { name, expectedJson });
        });
        return await SuiteAsync(suiteId);
    }

    public async Task<EvalSuiteDto> DeleteCaseAsync(long suiteId, long caseId)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.EvalRun);
        _ = await repo.EvalSuiteAsync(me.TenantId, suiteId) ?? throw new NotFoundException("Bộ kiểm thử", suiteId);
        var before = (await repo.EvalCasesAsync(suiteId)).FirstOrDefault(c => c.Id == caseId) ?? throw new NotFoundException("Ca kiểm thử", caseId);
        await db.InTransactionAsync(async () =>
        {
            await repo.DeleteEvalCaseAsync(caseId);
            await audit.WriteAsync("AI_EVAL_CASE_DELETE", "ai.EvalCase", caseId, new { before.CaseName }, null);
        });
        return await SuiteAsync(suiteId);
    }

    /// <summary>Queues one dry-run per active case against the agent's CURRENT version; the worker executes and grades them.</summary>
    public async Task<EvalRunDto> RunAsync(long suiteId)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.EvalRun);
        var suite = await repo.EvalSuiteAsync(me.TenantId, suiteId) ?? throw new NotFoundException("Bộ kiểm thử", suiteId);
        var agent = (await repo.AgentAsync(me.TenantId, suite.AgentId))!;
        if (agent.Status == AgentStatus.Retired) throw new BusinessRuleException("AGENT_RETIRED", "Agent đã ngừng sử dụng.");
        if (agent.CurrentVersionId is not { } vid) throw new BusinessRuleException("AGENT_NO_VERSION", "Agent chưa có cấu hình.");
        if (options.KillSwitch || (await repo.SettingAsync(me.TenantId)).KillSwitch) throw new BusinessRuleException("AI_KILL_SWITCH", "AI đang bị dừng khẩn cấp.");
        var cases = (await repo.EvalCasesAsync(suiteId)).Where(c => c.IsActive).ToList();
        if (cases.Count == 0) throw new BusinessRuleException("EVAL_NO_CASES", "Bộ kiểm thử chưa có ca nào đang hoạt động.");
        if (await repo.RunningEvalAsync(suiteId)) throw new BusinessRuleException("EVAL_RUNNING", "Bộ kiểm thử đang được chạy.");
        var version = (await repo.VersionAsync(me.TenantId, vid))!;
        var evalRunId = await db.InTransactionAsync(async () =>
        {
            var id = await repo.InsertEvalRunAsync(me.TenantId, suiteId, agent.Id, vid, cases.Count, me.UserId);
            foreach (var c in cases)
            {
                var input = JsonNode.Parse(c.InputJson)!.AsObject();
                var instruction = input["instruction"]?.GetValue<string>() ?? "";
                var context = new JsonObject
                {
                    ["event"] = input["eventType"] is null && input["eventPayload"] is null ? null : new JsonObject
                    {
                        ["eventType"] = input["eventType"]?.DeepClone(), ["payload"] = input["eventPayload"]?.DeepClone(),
                    },
                    ["eval"] = new JsonObject { ["evalRunId"] = id, ["caseId"] = c.Id, ["expected"] = JsonNode.Parse(c.ExpectedJson) },
                };
                await repo.InsertRunAsync(new NewRun(me.TenantId, me.CompanyId, RunTriggers.Eval, null, null, null, null, agent.Id, vid, null, null,
                    Trim($"Đánh giá {agent.AgentCode}: {c.CaseName}", 255)!, instruction, context.ToJsonString(), 1,
                    clock.UtcNow.AddSeconds(Math.Max(version.TimeoutSeconds * 4, 600)), true, $"eval:{id}:{c.Id}", me.UserId));
            }
            await audit.WriteAsync("AI_EVAL_RUN", "ai.EvalRun", id, null, new { suiteId, agent.AgentCode, version.VersionNo, cases = cases.Count });
            return id;
        });
        return (await repo.EvalRunAsync(me.TenantId, evalRunId))!;
    }

    public async Task<EvalRunDto> EvalRunAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.AgentView);
        return await repo.EvalRunAsync(me.TenantId, id) ?? throw new NotFoundException("Lượt đánh giá", id);
    }

    private async Task<EvalSuiteDto> AssembleAsync(EvalSuiteRow s)
    {
        var cases = (await repo.EvalCasesAsync(s.Id)).Select(ToDto).ToList();
        var runs = await repo.EvalRunsAsync(s.Id, 10);
        return new EvalSuiteDto(s.Id, s.AgentId, s.AgentCode, s.SuiteName, s.Description, cases, runs);
    }

    internal static EvalCaseDto ToDto(EvalCaseRow c)
    {
        var input = JsonNode.Parse(c.InputJson)!.AsObject();
        return new EvalCaseDto(c.Id, c.CaseName, input["instruction"]?.GetValue<string>() ?? "",
            input["eventPayload"] is { } p ? ToolJson.Element(p.ToJsonString()) : null, input["eventType"]?.GetValue<string>(),
            JsonSerializer.Deserialize<EvalExpectation>(c.ExpectedJson, ToolJson.Options)!, c.IsActive);
    }

    private static (string Name, string InputJson, string ExpectedJson) Clean(EvalCaseInput i)
    {
        var name = AdminService.Required(i.CaseName, "caseName", 255);
        var instruction = AdminService.Required(i.Instruction, "instruction", 4000);
        if (i.EventType is { } t && !BusinessEventTypes.IsKnown(t)) throw ValidationException.For("eventType", "Loại sự kiện không có trong danh mục.");
        if (i.EventPayload is { } p && p.ValueKind is not (JsonValueKind.Object or JsonValueKind.Null or JsonValueKind.Undefined))
            throw ValidationException.For("eventPayload", "Dữ liệu sự kiện phải là đối tượng JSON.");
        var e = i.Expected ?? throw ValidationException.For("expected", "Nhập kỳ vọng của ca kiểm thử.");
        foreach (var c in e.OutputChecks ?? []) JsonPaths.ValidateCondition(c, "expected.outputChecks");
        foreach (var a in e.ToolArgs ?? []) JsonPaths.ValidateCondition(new EventCondition(a.Path, a.Op, a.Value), "expected.toolArgs");
        if ((e.RequiredTools?.Count ?? 0) + (e.ForbiddenTools?.Count ?? 0) + (e.ToolArgs?.Count ?? 0) + (e.OutputChecks?.Count ?? 0) == 0 && !e.MustComplete)
            throw ValidationException.For("expected", "Ca kiểm thử cần ít nhất một kỳ vọng.");
        var input = new JsonObject
        {
            ["instruction"] = instruction,
            ["eventType"] = i.EventType,
            ["eventPayload"] = i.EventPayload is { ValueKind: JsonValueKind.Object } ep ? JsonNode.Parse(ep.GetRawText()) : null,
        };
        var json = input.ToJsonString();
        if (json.Length > 50_000) throw ValidationException.For("eventPayload", "Dữ liệu ca kiểm thử quá lớn.");
        return (name, json, ToolJson.Serialize(e));
    }

    private static string? Trim(string? s, int max) => s is null ? null : s.Length > max ? s[..max] : s;
}

public sealed record EvalSuiteRow(long Id, long AgentId, string AgentCode, string SuiteName, string? Description);
