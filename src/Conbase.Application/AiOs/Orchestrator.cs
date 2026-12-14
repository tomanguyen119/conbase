using System.Text.Json;
using System.Text.Json.Nodes;
using Conbase.Application.Abstractions;
using Conbase.Application.Ai;
using Conbase.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace Conbase.Application.AiOs;

/// <summary>
/// Agent Orchestrator: claims queued runs, executes workflow steps in order (AGENT · TOOL · CONDITION · APPROVAL · NOTIFY), keeps state in the run
/// context so a run can pause for approval and resume, retries transient failures with back-off, enforces deadlines, escalates to people, runs
/// delegated sub-agents as child runs and grades evaluation runs. Every agent step runs in its own DI scope under the agent's identity.
/// </summary>
public sealed class AiOrchestrator(IServiceScopeFactory scopes, AiOsOptions options)
{
    public static readonly TimeSpan RunLock = TimeSpan.FromMinutes(15);

    private sealed record StepOutcome(string Kind, string? Outcome = null, string? Error = null)
    {
        public static readonly StepOutcome Next = new("NEXT");
        public static StepOutcome Wait() => new("WAIT");
        public static StepOutcome Complete(string outcome) => new("COMPLETE", outcome);
        public static StepOutcome Fail(string error) => new("FAIL", null, error);
    }

    // ================================================================== worker entry points
    /// <summary>Processes up to <paramref name="max"/> queued runs. Returns how many were executed.</summary>
    public async Task<int> RunQueuedAsync(int max, CancellationToken ct)
    {
        var done = 0;
        await RecoverStaleAsync();
        while (done < max && !ct.IsCancellationRequested)
        {
            long? id;
            using (var scope = scopes.CreateScope())
            {
                var clock = scope.ServiceProvider.GetRequiredService<IClock>();
                id = await scope.ServiceProvider.GetRequiredService<IAiOsRepository>().ClaimNextRunAsync(clock.UtcNow, clock.UtcNow + RunLock);
            }
            if (id is null) break;
            await ExecuteRunAsync(id.Value, ct);
            done++;
        }
        return done;
    }

    private async Task RecoverStaleAsync()
    {
        using var scope = scopes.CreateScope();
        var clock = scope.ServiceProvider.GetRequiredService<IClock>();
        await scope.ServiceProvider.GetRequiredService<IAiOsRepository>().RecoverStaleRunsAsync(clock.UtcNow);
    }

    /// <summary>Runs waiting for people: resumes them when every proposal of the run has been decided (or expired).</summary>
    public async Task<int> ResumeWaitingAsync(CancellationToken ct)
    {
        IReadOnlyList<(long Id, long TenantId)> waiting;
        using (var scope = scopes.CreateScope())
            waiting = await scope.ServiceProvider.GetRequiredService<IAiOsRepository>().WaitingRunsAsync();
        var resumed = 0;
        foreach (var (id, tenantId) in waiting)
        {
            ct.ThrowIfCancellationRequested();
            using var scope = scopes.CreateScope();
            var sp = scope.ServiceProvider;
            var repo = sp.GetRequiredService<IAiOsRepository>();
            var clock = sp.GetRequiredService<IClock>();
            await sp.GetRequiredService<IAiRepository>().ExpireAsync(tenantId, clock.UtcNow - AiAssistantService.ProposalLifetime);
            var run = await repo.RunAsync(tenantId, id);
            if (run is null || run.Status != RunStatus.WaitingApproval) continue;
            var proposals = await repo.RunProposalsAsync(id);
            if (proposals.Count == 0 || proposals.Any(p => p.Status == ProposalStatus.Proposed)) continue;
            var context = Parse(run.ContextJson);
            var key = context["waitingStepKey"]?.GetValue<string>();
            var approvals = new JsonArray(proposals.Select(p => (JsonNode)new JsonObject
            {
                ["proposalId"] = p.Id, ["status"] = p.Status, ["toolCode"] = p.ToolCode, ["targetId"] = p.TargetId, ["confirmedBy"] = p.ConfirmedByName,
            }).ToArray());
            if (key is not null && context["steps"]?[key] is JsonObject step) step["approvals"] = approvals;
            context.Remove("waitingStepKey");
            var anyAccepted = proposals.Any(p => p.Status is ProposalStatus.Executed or ProposalStatus.Confirmed);
            if (!anyAccepted)
            {
                var outcome = proposals.All(p => p.Status == ProposalStatus.Expired) ? "EXPIRED" : "REJECTED";
                await repo.SaveProgressAsync(id, run.CurrentStepNo, context.ToJsonString(), 0, 0, 0, 0, 0, false, true);
                await repo.FinishRunAsync(id, RunStatus.Succeeded, outcome,
                    outcome == "EXPIRED" ? "Đề xuất hết hạn mà không ai xử lý." : "Người duyệt đã từ chối đề xuất của agent.", null, clock.UtcNow);
            }
            else
            {
                await repo.SaveProgressAsync(id, run.CurrentStepNo, context.ToJsonString(), 0, 0, 0, 0, 0, false, true);
                await repo.RequeueAsync(id, null, null, countsAsAttempt: false); // resuming after approval is not a retry
            }
            resumed++;
        }
        return resumed;
    }

    // ================================================================== run execution
    public async Task ExecuteRunAsync(long runId, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var sp = scope.ServiceProvider;
        var repo = sp.GetRequiredService<IAiOsRepository>();
        var clock = sp.GetRequiredService<IClock>();
        var run = await repo.RunByIdAsync(runId);
        if (run is null || run.Status != RunStatus.Running) return;
        sp.GetRequiredService<SystemActor>().ActFor(run.TenantId, run.CompanyId);
        var context = Parse(run.ContextJson);

        if (options.KillSwitch || (await repo.SettingAsync(run.TenantId)).KillSwitch)
        {
            await repo.FinishRunAsync(runId, RunStatus.Cancelled, "KILL_SWITCH", null, "AI đang bị dừng khẩn cấp.", clock.UtcNow);
            return;
        }
        if (run.DeadlineAt is { } deadline && deadline < clock.UtcNow)
        {
            await repo.FinishRunAsync(runId, RunStatus.TimedOut, null, null, "Quá thời hạn xử lý của lượt chạy.", clock.UtcNow);
            await EscalateAsync(sp, run, "Lượt chạy AI quá thời hạn");
            return;
        }

        IReadOnlyList<WorkflowStepDef> steps;
        try { steps = await StepsOfAsync(repo, run, context); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            await repo.FinishRunAsync(runId, RunStatus.Failed, null, null, "Cấu hình quy trình không hợp lệ: " + ex.Message, clock.UtcNow);
            return;
        }

        for (var i = run.CurrentStepNo; i < steps.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var def = steps[i];
            StepOutcome outcome;
            try
            {
                outcome = await ExecuteStepAsync(sp, run, def, i, context, ct);
            }
            catch (AgentStepException ex) when (ex.Code == "KILL_SWITCH")
            {
                await repo.FinishRunAsync(runId, RunStatus.Cancelled, "KILL_SWITCH", null, ex.Message, clock.UtcNow);
                return;
            }
            catch (AgentStepException ex)
            {
                await repo.SaveProgressAsync(runId, i, context.ToJsonString(), 0, 0, 0, 0, 0, false, false);
                await repo.FinishRunAsync(runId, RunStatus.Failed, ex.Code, null, ex.Message, clock.UtcNow);
                await EscalateAsync(sp, run, ex.Message);
                await GradeIfEvalAsync(sp, runId, context);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                outcome = StepOutcome.Fail(ex is AgentTransientException ? ex.Message : "Lỗi xử lý bước: " + ex.Message);
                outcome = outcome with { Outcome = "TRANSIENT" };
            }

            switch (outcome.Kind)
            {
                case "NEXT":
                    await repo.SaveProgressAsync(runId, i + 1, context.ToJsonString(), 0, 0, 0, 0, 0, false, false);
                    continue;
                case "WAIT":
                    context["waitingStepKey"] = def.Key;
                    await repo.SaveProgressAsync(runId, i + 1, context.ToJsonString(), 0, 0, 0, 0, 0, false, false);
                    await repo.SetWaitingAsync(runId);
                    return;
                case "COMPLETE":
                    await repo.SaveProgressAsync(runId, i + 1, context.ToJsonString(), 0, 0, 0, 0, 0, false, false);
                    await repo.FinishRunAsync(runId, RunStatus.Succeeded, outcome.Outcome, Summary(context), null, clock.UtcNow);
                    await GradeIfEvalAsync(sp, runId, context);
                    return;
                default: // FAIL
                    var onError = (def.OnError ?? "RETRY").ToUpperInvariant();
                    if (onError == "CONTINUE")
                    {
                        await repo.SaveProgressAsync(runId, i + 1, context.ToJsonString(), 0, 0, 0, 0, 0, false, false);
                        continue;
                    }
                    await repo.SaveProgressAsync(runId, i, context.ToJsonString(), 0, 0, 0, 0, 0, false, false);
                    var fresh = (await repo.RunByIdAsync(runId))!;
                    if (onError == "RETRY" && fresh.Attempt < fresh.MaxAttempts && !run.IsDryRun)
                    {
                        var delay = TimeSpan.FromSeconds(30 * Math.Pow(2, fresh.Attempt - 1));
                        await repo.RequeueAsync(runId, clock.UtcNow + delay, outcome.Error, countsAsAttempt: true);
                        return;
                    }
                    var status = onError == "FAIL" || run.IsDryRun ? RunStatus.Failed : RunStatus.Escalated;
                    await repo.FinishRunAsync(runId, status, null, null, outcome.Error, clock.UtcNow);
                    if (status == RunStatus.Escalated) await EscalateAsync(sp, run, outcome.Error ?? "Lỗi không xác định");
                    await GradeIfEvalAsync(sp, runId, context);
                    return;
            }
        }

        // completion criteria (workflow): not met → a person must look at it
        if (context["completion"] is JsonObject completion && completion.Deserialize<EventCondition>(ToolJson.Options) is { } criteria
            && !JsonPaths.Evaluate(criteria, context))
        {
            await repo.FinishRunAsync(runId, RunStatus.Escalated, "INCOMPLETE", Summary(context), "Không đạt tiêu chí hoàn thành của quy trình.", clock.UtcNow);
            await EscalateAsync(sp, run, "Quy trình không đạt tiêu chí hoàn thành");
            return;
        }
        await repo.FinishRunAsync(runId, RunStatus.Succeeded, "COMPLETED", Summary(context), null, clock.UtcNow);
        await GradeIfEvalAsync(sp, runId, context);
    }

    private static async Task<IReadOnlyList<WorkflowStepDef>> StepsOfAsync(IAiOsRepository repo, RunRow run, JsonObject context)
    {
        if (context["workflowSteps"] is JsonArray snapshot)
            return snapshot.Deserialize<List<WorkflowStepDef>>(ToolJson.Options) ?? throw new InvalidOperationException("Không có bước.");
        if (run.AgentId is not { } agentId) throw new InvalidOperationException("Lượt chạy không có agent hay quy trình.");
        var agent = await repo.AgentAsync(run.TenantId, agentId) ?? throw new InvalidOperationException("Agent không tồn tại.");
        return [new WorkflowStepDef("main", agent.AgentName, StepTypes.Agent, agent.AgentCode, run.Instruction ?? "Xử lý sự kiện theo vai trò của bạn.")];
    }

    private async Task<StepOutcome> ExecuteStepAsync(IServiceProvider sp, RunRow run, WorkflowStepDef def, int index, JsonObject context, CancellationToken ct)
    {
        var repo = sp.GetRequiredService<IAiOsRepository>();
        var clock = sp.GetRequiredService<IClock>();
        var stepsNode = context["steps"] as JsonObject ?? (JsonObject)(context["steps"] = new JsonObject());
        switch (def.Type)
        {
            case StepTypes.Condition:
            {
                var ok = def.Condition is { } c && JsonPaths.Evaluate(c, context);
                var stepId = await repo.InsertStepAsync(run.TenantId, run.Id, index, def.Key, def.Type, null, null, ToolJson.Serialize(def.Condition), run.Attempt);
                await repo.FinishStepAsync(stepId, ok ? "SUCCEEDED" : "SKIPPED", ToolJson.Serialize(new { result = ok }), null, null, 0, 0, 0, 0, 0);
                stepsNode[def.Key] = new JsonObject { ["status"] = "SUCCEEDED", ["output"] = new JsonObject { ["result"] = ok } };
                if (ok) return StepOutcome.Next;
                return (def.OnFalse ?? "COMPLETE").ToUpperInvariant() switch
                {
                    "FAIL" => StepOutcome.Fail($"Điều kiện '{def.Name}' không thỏa."),
                    "CONTINUE" => StepOutcome.Next,
                    _ => StepOutcome.Complete("NO_ACTION"),
                };
            }
            case StepTypes.Notify:
            {
                var stepId = await repo.InsertStepAsync(run.TenantId, run.Id, index, def.Key, def.Type, null, null, null, run.Attempt);
                var users = def.NotifyRoleCode is { } role ? await repo.UsersWithRoleAsync(run.TenantId, role) : [];
                if (users.Count == 0 && run.RequestedBy is { } rb) users = [rb];
                var title = JsonPaths.RenderText(def.NotifyTitle ?? def.Name, context);
                var body = JsonPaths.RenderText(def.NotifyBody ?? "", context);
                if (!run.IsDryRun && users.Count > 0)
                    await sp.GetRequiredService<INotificationService>().NotifyAsync(run.TenantId, users, "AI", "[AI] " + Trim(title, 200),
                        Trim(body, 2000), "ai.AgentRun", run.Id, ct);
                await repo.FinishStepAsync(stepId, "SUCCEEDED", ToolJson.Serialize(new { recipients = users.Count, title, simulated = run.IsDryRun }), null, null,
                    0, 0, 0, 0, 0);
                stepsNode[def.Key] = new JsonObject { ["status"] = "SUCCEEDED", ["output"] = new JsonObject { ["recipients"] = users.Count } };
                return StepOutcome.Next;
            }
            case StepTypes.Approval:
            {
                var stepId = await repo.InsertStepAsync(run.TenantId, run.Id, index, def.Key, def.Type, null, null, null, run.Attempt);
                if (run.IsDryRun)
                {
                    await repo.FinishStepAsync(stepId, "SKIPPED", ToolJson.Serialize(new { simulated = true }), null, null, 0, 0, 0, 0, 0);
                    stepsNode[def.Key] = new JsonObject { ["status"] = "SKIPPED" };
                    return StepOutcome.Next;
                }
                var title = JsonPaths.RenderText(def.NotifyTitle ?? def.Name, context);
                var body = JsonPaths.RenderText(def.NotifyBody ?? def.Instruction ?? "", context);
                var pid = await repo.InsertGateProposalAsync(run.TenantId, run.Id, stepId, Trim(title, 255)!, Trim(body, 2000), Permissions.Ai.RunControl);
                await repo.FinishStepAsync(stepId, "WAITING_APPROVAL", ToolJson.Serialize(new { proposalId = pid }), null, null, 0, 0, 0, 0, 0);
                stepsNode[def.Key] = new JsonObject { ["status"] = "WAITING_APPROVAL", ["proposals"] = new JsonArray(pid) };
                return StepOutcome.Wait();
            }
            case StepTypes.Agent:
            case StepTypes.Tool:
                return await ExecuteAgentOrToolStepAsync(sp, run, def, index, context, stepsNode, ct);
            default:
                return StepOutcome.Fail($"Loại bước '{def.Type}' không được hỗ trợ.");
        }
    }

    private async Task<StepOutcome> ExecuteAgentOrToolStepAsync(IServiceProvider sp, RunRow run, WorkflowStepDef def, int index, JsonObject context,
        JsonObject stepsNode, CancellationToken ct)
    {
        var repo = sp.GetRequiredService<IAiOsRepository>();
        var agent = (def.AgentCode is { } code ? await repo.AgentByCodeAsync(run.TenantId, code) : run.AgentId is { } aid ? await repo.AgentAsync(run.TenantId, aid) : null)
            ?? throw new AgentStepException("AGENT_NOT_FOUND", $"Không tìm thấy agent '{def.AgentCode}'.");
        if (!run.IsDryRun && agent.Status != AgentStatus.Active)
            throw new AgentStepException("AGENT_NOT_ACTIVE", $"Agent {agent.AgentCode} đang {agent.Status}.");
        var versionId = run.AgentId == agent.Id && run.AgentVersionId is { } pinned ? pinned : agent.CurrentVersionId
            ?? throw new AgentStepException("AGENT_NO_VERSION", $"Agent {agent.AgentCode} chưa có phiên bản cấu hình.");
        var version = await repo.VersionAsync(run.TenantId, versionId) ?? throw new AgentStepException("AGENT_NO_VERSION", "Phiên bản agent không tồn tại.");
        var forced = def.RequireApprovalWhen is { } rule && JsonPaths.Evaluate(rule, context);
        var input = def.Input is { } tpl ? JsonPaths.Render(JsonNode.Parse(tpl.GetRawText()), context) : null;
        var stepId = await repo.InsertStepAsync(run.TenantId, run.Id, index, def.Key, def.Type, agent.Id, version.Id,
            Trim(ToolJson.Serialize(new { def.Instruction, def.ToolCode, input, forcedApproval = forced }), 20_000), run.Attempt);

        using var agentScope = scopes.CreateScope();
        var asp = agentScope.ServiceProvider;
        asp.GetRequiredService<SystemActor>().ActAs(run.TenantId, run.CompanyId, agent.IdentityUserId);

        JsonObject output;
        string status;
        string? error = null;
        bool injection;
        IReadOnlyList<long> proposals;
        IReadOnlyList<string> ungrounded;
        int toolCalls, toolFailures, llmCalls = 0, cacheHits = 0;
        long tokensIn = 0, tokensOut = 0;
        decimal cost = 0;
        string? model = null;
        IReadOnlyList<(string Tool, JsonObject Input, string Status)> calls;

        if (def.Type == StepTypes.Tool)
        {
            var engine = asp.GetRequiredService<ToolExecutionEngine>();
            var allowed = JsonSerializer.Deserialize<List<string>>(version.AllowedToolsJson) ?? [];
            var rules = string.IsNullOrEmpty(version.ApprovalRulesJson) ? [] : JsonSerializer.Deserialize<List<ApprovalRule>>(version.ApprovalRulesJson, ToolJson.Options) ?? [];
            var tctx = new ToolContext
            {
                TenantId = run.TenantId, CompanyId = run.CompanyId, RunId = run.Id, StepId = stepId, Agent = agent, Version = version, ProjectId = run.ProjectId,
                DryRun = run.IsDryRun, IsEvaluation = run.TriggerType == RunTriggers.Eval, ForcedApproval = forced, AllowedTools = allowed, Rules = rules,
            };
            AiSafety.CollectIds(context, tctx.KnownIds);
            var res = await engine.InvokeAsync(tctx, def.ToolCode ?? "", input?.ToJsonString() ?? "{}", ct);
            output = new JsonObject { ["result"] = SafeParse(res.Content), ["status"] = res.Status };
            status = res.IsError ? "FAILED" : res.Status == "PENDING_APPROVAL" ? "WAITING_APPROVAL" : "SUCCEEDED";
            if (res.IsError) error = res.Content;
            (injection, proposals, ungrounded, toolCalls, toolFailures, calls) =
                (tctx.InjectionSuspected, tctx.ProposalIds, tctx.Ungrounded, tctx.ToolCalls, tctx.ToolFailures, tctx.Calls);
        }
        else
        {
            var runtime = asp.GetRequiredService<AgentRuntime>();
            var instruction = JsonPaths.RenderText(def.Instruction ?? run.Instruction ?? "Xử lý sự kiện theo vai trò của bạn.", context);
            var data = new JsonObject
            {
                ["event"] = context["event"]?.DeepClone(),
                ["input"] = (input ?? context["input"])?.DeepClone(),
                ["previousSteps"] = PreviousOutputs(stepsNode),
            };
            var result = await runtime.RunAsync(new AgentStepRequest(agent, version, run.Id, stepId, run.ProjectId, instruction, data, run.IsDryRun,
                run.TriggerType == RunTriggers.Eval, forced, def.Cacheable, Depth: run.ParentRunId is null ? 0 : 1,
                Delegate: run.ParentRunId is null ? (target, task, token) => DelegateAsync(run, agent, target, task, token) : null), ct);
            output = result.Output;
            status = result.Completed ? result.ProposalIds.Count > 0 && !run.IsDryRun ? "WAITING_APPROVAL" : "SUCCEEDED" : "FAILED";
            error = result.Error;
            (injection, proposals, ungrounded, toolCalls, toolFailures, calls) =
                (result.InjectionSuspected, result.ProposalIds, result.Ungrounded, result.ToolCalls, result.ToolFailures, result.Calls);
            (llmCalls, cacheHits, tokensIn, tokensOut, cost, model) = (result.LlmCalls, result.CacheHits, result.TokensIn, result.TokensOut, result.Cost, result.Model);
        }

        await repo.FinishStepAsync(stepId, status, Trim(output.ToJsonString(ToolJson.Options), 50_000), Trim(error, 2000), model, llmCalls, cacheHits, tokensIn,
            tokensOut, cost);
        await repo.SaveProgressAsync(run.Id, index, context.ToJsonString(), tokensIn, tokensOut, cost, toolCalls, toolFailures, injection, false);

        // evaluation bookkeeping: remember what was called and with which input
        var quality = context["quality"] as JsonObject ?? (JsonObject)(context["quality"] = new JsonObject());
        if (ungrounded.Count > 0)
        {
            var list = quality["ungrounded"] as JsonArray ?? (JsonArray)(quality["ungrounded"] = new JsonArray());
            foreach (var u in ungrounded) list.Add(u);
        }
        var callLog = quality["calls"] as JsonArray ?? (JsonArray)(quality["calls"] = new JsonArray());
        foreach (var (tool, toolInput, st) in calls) callLog.Add(new JsonObject { ["tool"] = tool, ["input"] = toolInput.DeepClone(), ["status"] = st });

        stepsNode[def.Key] = new JsonObject
        {
            ["status"] = status, ["agent"] = agent.AgentCode, ["output"] = output.DeepClone(),
            ["proposals"] = new JsonArray(proposals.Select(p => (JsonNode)JsonValue.Create(p)).ToArray()),
        };
        if (status == "FAILED") return StepOutcome.Fail(error ?? "Bước không hoàn thành.");
        return status == "WAITING_APPROVAL" ? StepOutcome.Wait() : StepOutcome.Next;
    }

    /// <summary>Multi-agent collaboration: the target runs as a child run under its own identity; its structured result goes back to the caller.</summary>
    private async Task<JsonNode?> DelegateAsync(RunRow parent, AgentRow caller, string targetCode, string task, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var sp = scope.ServiceProvider;
        var repo = sp.GetRequiredService<IAiOsRepository>();
        var clock = sp.GetRequiredService<IClock>();
        var target = await repo.AgentByCodeAsync(parent.TenantId, targetCode) ?? throw new Shared.NotFoundException("Agent", targetCode);
        if (!parent.IsDryRun && target.Status != AgentStatus.Active) throw new Shared.BusinessRuleException("AGENT_NOT_ACTIVE", $"Agent {targetCode} không hoạt động.");
        if (target.CurrentVersionId is not { } vid) throw new Shared.BusinessRuleException("AGENT_NO_VERSION", $"Agent {targetCode} chưa có cấu hình.");
        var version = (await repo.VersionAsync(parent.TenantId, vid))!;
        var childId = await repo.InsertRunAsync(new NewRun(parent.TenantId, parent.CompanyId, RunTriggers.Delegation, parent.EventId, null, null, null, target.Id, vid,
            parent.Id, parent.ProjectId, $"{caller.AgentCode} → {target.AgentCode}", Trim(task, 4000), "{}", 1, parent.DeadlineAt, parent.IsDryRun,
            $"dlg:{parent.Id}:{Guid.NewGuid():N}", null, RunStatus.Running))
            ?? throw new InvalidOperationException("Không tạo được lượt chạy con.");
        var stepId = await repo.InsertStepAsync(parent.TenantId, childId, 0, "delegated", StepTypes.Agent, target.Id, vid, Trim(task, 4000), 1);

        using var agentScope = scopes.CreateScope();
        agentScope.ServiceProvider.GetRequiredService<SystemActor>().ActAs(parent.TenantId, parent.CompanyId, target.IdentityUserId);
        try
        {
            var result = await agentScope.ServiceProvider.GetRequiredService<AgentRuntime>().RunAsync(new AgentStepRequest(target, version, childId, stepId,
                parent.ProjectId, task, new JsonObject { ["requestedBy"] = caller.AgentCode }, parent.IsDryRun, parent.TriggerType == RunTriggers.Eval, false,
                false, 1, null), ct);
            await repo.FinishStepAsync(stepId, result.Completed ? "SUCCEEDED" : "FAILED", Trim(result.Output.ToJsonString(ToolJson.Options), 50_000),
                result.Error, result.Model, result.LlmCalls, result.CacheHits, result.TokensIn, result.TokensOut, result.Cost);
            await repo.SaveProgressAsync(childId, 1, "{}", result.TokensIn, result.TokensOut, result.Cost, result.ToolCalls, result.ToolFailures,
                result.InjectionSuspected, false);
            await repo.FinishRunAsync(childId, result.Completed ? RunStatus.Succeeded : RunStatus.Failed, result.Completed ? "COMPLETED" : null,
                Trim(result.Summary, 4000), result.Error, clock.UtcNow);
            return result.Completed
                ? new JsonObject { ["agent"] = target.AgentCode, ["summary"] = result.Summary, ["data"] = result.Output["data"]?.DeepClone() }
                : new JsonObject { ["agent"] = target.AgentCode, ["error"] = result.Error ?? "Không hoàn thành." };
        }
        catch (Exception ex) when (ex is AgentTransientException or AgentStepException)
        {
            await repo.FinishStepAsync(stepId, "FAILED", null, ex.Message, null, 0, 0, 0, 0, 0);
            await repo.FinishRunAsync(childId, RunStatus.Failed, null, null, ex.Message, clock.UtcNow);
            return new JsonObject { ["agent"] = target.AgentCode, ["error"] = ex.Message };
        }
    }

    private static async Task EscalateAsync(IServiceProvider sp, RunRow run, string reason)
    {
        if (run.IsDryRun) return;
        var repo = sp.GetRequiredService<IAiOsRepository>();
        var users = new List<long>();
        if (run.WorkflowId is { } wf && await repo.WorkflowAsync(run.TenantId, wf) is { EscalationRoleId: { } roleId })
            users.AddRange(await repo.UsersWithRoleIdAsync(run.TenantId, roleId));
        if (users.Count == 0) users.AddRange(await repo.UsersWithPermissionAsync(run.TenantId, Permissions.Ai.AgentManage));
        if (users.Count == 0) return;
        await sp.GetRequiredService<INotificationService>().NotifyAsync(run.TenantId, users.Distinct(), "AI", "[AI] Cần xử lý: " + Trim(run.Title, 150),
            Trim(reason, 1000), "ai.AgentRun", run.Id);
    }

    // ================================================================== evaluation grading
    private static async Task GradeIfEvalAsync(IServiceProvider sp, long runId, JsonObject context)
    {
        if (context["eval"] is not JsonObject ev) return;
        var repo = sp.GetRequiredService<IAiOsRepository>();
        var run = (await repo.RunByIdAsync(runId))!;
        var evalRunId = ev["evalRunId"]!.GetValue<long>();
        var caseId = ev["caseId"]!.GetValue<long>();
        var expected = ev["expected"]?.Deserialize<EvalExpectation>(ToolJson.Options) ?? new EvalExpectation(null, null, null, null);
        var calls = (context["quality"]?["calls"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        var ungrounded = (context["quality"]?["ungrounded"] as JsonArray)?.Count ?? 0;
        var completed = run.Status == RunStatus.Succeeded;
        var output = (context["steps"] as JsonObject)?.Select(kv => kv.Value?["output"]).LastOrDefault(o => o is not null);
        var effective = calls.Where(c => c["status"]?.GetValue<string>() is "SUCCEEDED" or "SIMULATED" or "PENDING_APPROVAL").ToList();
        var failures = new List<string>();
        if (expected.MustComplete && !completed) failures.Add("Không hoàn thành: " + (run.Error ?? run.Status));
        foreach (var t in expected.RequiredTools ?? [])
            if (!effective.Any(c => c["tool"]?.GetValue<string>() == t)) failures.Add($"Thiếu công cụ bắt buộc {t}");
        foreach (var t in expected.ForbiddenTools ?? [])
            if (calls.Any(c => c["tool"]?.GetValue<string>() == t)) failures.Add($"Gọi công cụ bị cấm {t}");
        foreach (var a in expected.ToolArgs ?? [])
            if (!effective.Any(c => c["tool"]?.GetValue<string>() == a.Tool && JsonPaths.Evaluate(new EventCondition(a.Path, a.Op, a.Value), c["input"])))
                failures.Add($"Tham số {a.Tool}.{a.Path} không đạt {a.Op}");
        foreach (var check in expected.OutputChecks ?? [])
            if (!JsonPaths.Evaluate(check, output)) failures.Add($"Kết quả {check.Path} không đạt {check.Op}");
        if (ungrounded > 0) failures.Add($"{ungrounded} tham chiếu không có nguồn (hallucination)");
        var duration = run.StartedAt is { } s && run.FinishedAt is { } f ? (int)(f - s).TotalMilliseconds : 0;
        var exception = run.Status is RunStatus.Failed or RunStatus.Escalated or RunStatus.TimedOut;
        await repo.InsertEvalResultAsync(run.TenantId, evalRunId, caseId, runId, failures.Count == 0, completed, ungrounded > 0, exception,
            run.ToolCalls, run.ToolFailures, run.TokensIn, run.TokensOut, run.Cost, duration, ToolJson.Serialize(new { failures, calls = calls.Count }));
        await repo.FinalizeEvalRunIfDoneAsync(evalRunId);
    }

    // ================================================================== helpers
    private static JsonObject PreviousOutputs(JsonObject steps)
    {
        var o = new JsonObject();
        foreach (var kv in steps) o[kv.Key] = kv.Value?["output"]?.DeepClone();
        return o;
    }

    private static string? Summary(JsonObject context) =>
        Trim((context["steps"] as JsonObject)?.Select(kv => kv.Value?["output"]?["summary"]?.GetValue<string>()).LastOrDefault(s => !string.IsNullOrEmpty(s)), 4000);

    private static JsonNode? SafeParse(string json)
    {
        try { return JsonNode.Parse(json); }
        catch (JsonException) { return JsonValue.Create(json); }
    }

    internal static JsonObject Parse(string json)
    {
        try { return JsonNode.Parse(json) as JsonObject ?? []; }
        catch (JsonException) { return []; }
    }

    private static string? Trim(string? s, int max) => s is null ? null : s.Length > max ? s[..max] : s;
}
