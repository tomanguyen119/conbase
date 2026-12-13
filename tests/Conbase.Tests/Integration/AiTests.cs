using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Conbase.Application.Ai;
using Conbase.Application.Projects;
using Conbase.Tests.Infrastructure;
using Dapper;

namespace Conbase.Tests.Integration;

[Collection("api")]
public class AiTests(ConbaseFactory f)
{
    private const string Key = "sk-test-key-0123456789-WXYZ";
    private static string Period => DateTime.UtcNow.AddHours(7).ToString("yyyy-MM");

    /// <summary>One active OpenAI-compatible provider and a generous budget for this month (idempotent).</summary>
    private async Task<ProviderDto> ConfigureAsync(ApiClient admin, long tokenLimit = 10_000_000)
    {
        f.Llm.Reset();
        var p = await admin.OkAsync(admin.PostAsync<ProviderDto>("/api/ai/admin/providers", new
        {
            providerCode = "COMPATIBLE", displayName = "LLM nội bộ", baseUrl = "https://llm.test/v1", apiKey = Key, defaultModel = "test-model",
            isActive = true, inputCostPerMTok = 2m, outputCostPerMTok = 10m,
        }));
        using (var db = f.OpenDb()) await db.ExecuteAsync("UPDATE ai.UsageBudget SET UsedTokens = 0, UsedCost = 0 WHERE PeriodMonth = @Period", new { Period });
        await admin.OkAsync(admin.PutAsync<BudgetDto>($"/api/ai/admin/budgets/{Period}", new { tokenLimit, costLimit = 1_000m }));
        return p;
    }

    private async Task<(ApiClient Api, long UserId)> ProcurementUserAsync(ApiClient admin, long projectId)
    {
        var u = await TestData.CreateUserAsync(f, admin, "aipur", [("PROCUREMENT", "PROJECT", projectId)]);
        return (await f.LoginAsync(u.UserName, TestData.Password), u.Id);
    }

    [Fact]
    public async Task Provider_keys_are_encrypted_never_returned_and_one_provider_is_active()
    {
        var admin = await f.LoginAsync();
        var first = await ConfigureAsync(admin);
        Assert.Equal("••••WXYZ", first.ApiKeyHint);
        Assert.True(first.IsActive);
        var raw = await admin.Http.GetStringAsync("/api/ai/admin/providers");
        Assert.DoesNotContain(Key, raw);
        using (var db = f.OpenDb())
        {
            var stored = await db.ExecuteScalarAsync<string>("SELECT ApiKeyEncrypted FROM ai.Provider WHERE Id = @Id", new { first.Id });
            Assert.StartsWith("v1:", stored);
            Assert.DoesNotContain("WXYZ", stored);
        }

        var second = await admin.OkAsync(admin.PostAsync<ProviderDto>("/api/ai/admin/providers", new
        {
            providerCode = "ANTHROPIC", displayName = "Claude", apiKey = "sk-ant-other-9999", defaultModel = "claude-opus-5-5", isActive = true,
        }));
        var all = await admin.OkAsync(admin.GetAsync<List<ProviderDto>>("/api/ai/admin/providers"));
        Assert.Single(all, p => p.IsActive);
        Assert.True(all.Single(p => p.Id == second.Id).IsActive);

        // update without a key keeps the stored one (activation of the second provider changed the first row: reload it)
        first = (await admin.OkAsync(admin.GetAsync<List<ProviderDto>>("/api/ai/admin/providers"))).Single(p => p.Id == first.Id);
        var updated = await admin.OkAsync(admin.PutAsync<ProviderDto>($"/api/ai/admin/providers/{first.Id}", new
        {
            providerCode = "COMPATIBLE", displayName = "LLM nội bộ 2", baseUrl = "https://llm.test/v1", apiKey = (string?)null, defaultModel = "test-model",
            isActive = true, rowVersion = first.RowVersion,
        }));
        Assert.Equal("••••WXYZ", updated.ApiKeyHint);
        Assert.False((await admin.OkAsync(admin.GetAsync<List<ProviderDto>>("/api/ai/admin/providers"))).Single(p => p.Id == second.Id).IsActive);

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ProviderDto>("/api/ai/admin/providers", new
        {
            providerCode = "COMPATIBLE", displayName = "x", baseUrl = "http://evil.example.com/v1", apiKey = "k", defaultModel = "m", isActive = false,
        })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ProviderDto>("/api/ai/admin/providers", new
        {
            providerCode = "LOCAL_SHELL", displayName = "x", apiKey = "k", defaultModel = "m", isActive = false,
        })).Status);

        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var (pur, _) = await ProcurementUserAsync(admin, project.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await pur.GetAsync<List<ProviderDto>>("/api/ai/admin/providers")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await pur.PutAsync<BudgetDto>($"/api/ai/admin/budgets/{Period}", new { tokenLimit = 1 })).Status);
        var status = await pur.OkAsync(pur.GetAsync<AiStatus>("/api/ai/status"));
        Assert.True(status.CanUse && status.Configured && !status.CanManage && !status.CanConfirm);
    }

    [Fact]
    public async Task Chat_needs_permission_a_provider_and_budget_and_is_metered()
    {
        var admin = await f.LoginAsync();
        var eng = await TestData.CreateUserAsync(f, admin, "aieng", [("SITE_ENGINEER", "TENANT", null)]);
        var engApi = await f.LoginAsync(eng.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await engApi.PostAsync<ConversationDetail>("/api/ai/chat", new { message = "xin chào" })).Status);

        using (var db = f.OpenDb()) await db.ExecuteAsync("UPDATE ai.Provider SET IsActive = 0");
        var r = await admin.PostAsync<ConversationDetail>("/api/ai/chat", new { message = "xin chào" });
        Assert.Equal("AI_NOT_CONFIGURED", r.Error?.Code);

        await ConfigureAsync(admin, tokenLimit: 150);
        f.Llm.ChatText("Chào anh/chị.", tokensIn: 100, tokensOut: 60);
        var c = await admin.OkAsync(admin.PostAsync<ConversationDetail>("/api/ai/chat", new { message = "xin chào" }));
        Assert.Equal(["USER", "ASSISTANT"], c.Messages.Select(m => m.Role));
        Assert.Equal("Chào anh/chị.", c.Messages[1].Content);

        var call = f.Llm.Calls.Single();
        Assert.Equal("https://llm.test/v1/chat/completions", call.Url);
        Assert.Equal("Bearer " + Key, call.Headers["authorization"]);
        Assert.Equal("system", (string?)call.Body["messages"]![0]!["role"]);
        Assert.Contains((call.Body["tools"] as JsonArray)!, t => (string?)t!["function"]!["name"] == "propose_action");

        // 160 tokens used ≥ limit 150 → the next call is refused before reaching the provider
        var over = await admin.PostAsync<ConversationDetail>("/api/ai/chat", new { conversationId = c.Id, message = "tiếp" });
        Assert.Equal("AI_BUDGET_EXCEEDED", over.Error?.Code);
        Assert.Single(f.Llm.Calls);
        var usage = await admin.OkAsync(admin.GetAsync<UsageReport>("/api/ai/admin/usage"));
        Assert.True(usage.TokensIn >= 100 && usage.TokensOut >= 60);
        using (var db = f.OpenDb())
            Assert.Equal(0.0008m, await db.ExecuteScalarAsync<decimal>("SELECT TOP 1 Cost FROM ai.UsageLog ORDER BY Id DESC")); // (100×2 + 60×10) / 1e6

        // provider failure → 503, no key or provider body leaked
        await ConfigureAsync(admin);
        f.Llm.Status(HttpStatusCode.Unauthorized);
        var failed = await admin.PostAsync<ConversationDetail>("/api/ai/chat", new { conversationId = c.Id, message = "tiếp" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.Status);
        Assert.Equal("AI_PROVIDER_ERROR", failed.Error?.Code);
        Assert.DoesNotContain("secret detail", failed.Body);
        Assert.DoesNotContain(Key, failed.Body);

        // someone else's conversation does not exist for you
        var acc = await TestData.CreateUserAsync(f, admin, "aiacc", [("ACCOUNTANT", "COMPANY", null)]);
        var accApi = await f.LoginAsync(acc.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.NotFound, (await accApi.GetAsync<ConversationDetail>($"/api/ai/conversations/{c.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await accApi.PostAsync<ConversationDetail>("/api/ai/chat", new { conversationId = c.Id, message = "x" })).Status);
    }

    [Fact]
    public async Task Tools_run_with_the_callers_permissions_and_scope()
    {
        var admin = await f.LoginAsync();
        await ConfigureAsync(admin);
        var investor = await TestData.CreateInvestorAsync(admin);
        var mine = await TestData.CreateProjectAsync(admin, investor.Id);
        var other = await TestData.CreateProjectAsync(admin, investor.Id);
        var (pur, _) = await ProcurementUserAsync(admin, mine.Id);

        f.Llm.ChatTool("search_projects", new { search = "" }, "c1");
        f.Llm.ChatTool("get_project", new { projectId = other.Id }, "c2");
        f.Llm.ChatTool("run_report_query", new { sourceCode = "PAYABLE", columns = new[] { new { field = "payableNo" } } }, "c3");
        f.Llm.ChatTool("run_report_query", new { sourceCode = "PROJECT", columns = new[] { new { field = "ProjectCode]; DROP TABLE core.Tenant; --" } } }, "c4");
        f.Llm.ChatText("Anh/chị đang phụ trách 1 dự án.");
        var c = await pur.OkAsync(pur.PostAsync<ConversationDetail>("/api/ai/chat", new { message = "Tôi có những dự án nào?", agentType = "PROCUREMENT" }));

        var calls = f.Llm.Calls.ToList();
        Assert.Equal(5, calls.Count);
        string ToolResult(int callIndex, string id) => (string)(calls[callIndex].Body["messages"] as JsonArray)!
            .Single(m => (string?)m!["role"] == "tool" && (string?)m["tool_call_id"] == id)!["content"]!;
        var search = ToolResult(1, "c1");
        Assert.Contains(mine.ProjectCode, search);
        Assert.DoesNotContain(other.ProjectCode, search);
        Assert.Contains("error", ToolResult(2, "c2"));                // other project: out of scope → not found
        Assert.Contains("Không có quyền", ToolResult(3, "c3"));        // no fin.payable.view
        Assert.Contains("error", ToolResult(4, "c4"));                // not a catalogue field
        Assert.Equal("Anh/chị đang phụ trách 1 dự án.", c.Messages.Last().Content);
        Assert.Equal(["search_projects", "get_project", "run_report_query"], c.Messages.Last().Tools);
        using var db = f.OpenDb();
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name = 'Tenant'"));
        Assert.Equal(5, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ai.UsageLog WHERE UserId = (SELECT UserId FROM ai.Conversation WHERE Id = @Id)", new { c.Id }));
    }

    [Fact]
    public async Task Tool_loop_is_capped()
    {
        var admin = await f.LoginAsync();
        await ConfigureAsync(admin);
        for (var i = 0; i <= AiAssistantService.MaxToolRounds; i++) f.Llm.ChatTool("list_my_approvals", new { }, $"loop{i}");
        var c = await admin.OkAsync(admin.PostAsync<ConversationDetail>("/api/ai/chat", new { message = "lặp" }));
        Assert.Equal(AiAssistantService.MaxToolRounds + 1, f.Llm.Calls.Count);
        Assert.Contains("Đã dừng", c.Messages.Last().Content);
    }

    [Fact]
    public async Task AI_only_proposes_and_a_person_confirms_before_anything_is_created()
    {
        var admin = await f.LoginAsync();
        await ConfigureAsync(admin);
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var steel = await Commercial.ActiveMaterialAsync(admin, "Thép AI");
        var (pur, purId) = await ProcurementUserAsync(admin, project.Id);

        var payload = new { projectId = project.Id, requiredDate = "2027-03-01", purpose = "Thép sàn tầng 3", lines = new[] { new { materialId = steel.Id, quantity = 1200m, estimatedUnitPrice = 16_500m } } };
        f.Llm.ChatTool("propose_action", new { actionType = "CREATE_PURCHASE_REQUEST_DRAFT", title = "Đề nghị mua thép sàn tầng 3", rationale = "Theo BOQ", payload }, "p1");
        f.Llm.ChatTool("propose_action", new { actionType = "APPROVE_PAYMENT_ORDER", title = "Duyệt chi", payload = new { id = 1 } }, "p2");
        f.Llm.ChatText("Tôi đã tạo đề xuất, anh/chị vui lòng bấm Xác nhận.");
        var c = await pur.OkAsync(pur.PostAsync<ConversationDetail>("/api/ai/chat", new { message = "Lập đề nghị mua 1.200 kg thép" }));

        var proposal = Assert.Single(c.Proposals); // the unsupported action was refused to the model, not stored
        Assert.Equal(ProposalStatus.Proposed, proposal.Status);
        Assert.True(proposal.CanConfirm);
        Assert.Equal(project.Id, proposal.Payload.GetProperty("projectId").GetInt64());
        Assert.Contains("CHƯA được thực hiện", (string)(f.Llm.Calls.ToList()[1].Body["messages"] as JsonArray)!.Single(m => (string?)m!["tool_call_id"] == "p1")!["content"]!);
        Assert.Contains("không được hỗ trợ", (string)(f.Llm.Calls.ToList()[2].Body["messages"] as JsonArray)!.Single(m => (string?)m!["tool_call_id"] == "p2")!["content"]!);
        using (var db = f.OpenDb())
            Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM pur.PurchaseRequest WHERE ProjectId = @Id", new { project.Id }));

        // another user without ai.action.confirm cannot see it; a viewer cannot act on it via the API either
        var acc = await TestData.CreateUserAsync(f, admin, "aiacc2", [("ACCOUNTANT", "COMPANY", null)]);
        var accApi = await f.LoginAsync(acc.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.NotFound, (await accApi.PostAsync<ProposalDto>($"/api/ai/proposals/{proposal.Id}/confirm", null)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await accApi.PostAsync<ProposalDto>($"/api/ai/proposals/{proposal.Id}/reject", new { reason = "x" })).Status);

        // a director (ai.action.confirm) sees it in the queue
        var director = await Commercial.DirectorAsync(f, admin);
        var queue = await director.OkAsync(director.GetAsync<Conbase.Shared.PagedResult<ProposalDto>>("/api/ai/proposals?status=PROPOSED"));
        Assert.Contains(queue.Items, p => p.Id == proposal.Id);

        // the owner confirms: the draft is created by the normal service, as the confirmer
        var done = await pur.OkAsync(pur.PostAsync<ProposalDto>($"/api/ai/proposals/{proposal.Id}/confirm", null));
        Assert.Equal(ProposalStatus.Executed, done.Status);
        Assert.Equal("pur.PurchaseRequest", done.TargetEntity);
        Assert.False(done.CanConfirm);
        using (var db = f.OpenDb())
        {
            var pr = await db.QuerySingleAsync<(string Status, long RequestedBy, decimal EstimatedAmount)>(
                "SELECT Status, RequestedBy, EstimatedAmount FROM pur.PurchaseRequest WHERE Id = @TargetId", new { done.TargetId });
            Assert.Equal("DRAFT", pr.Status);              // a draft: approval still goes through the workflow
            Assert.Equal(purId, pr.RequestedBy);
            Assert.Equal(19_800_000m, pr.EstimatedAmount);
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'ai.ActionProposal' AND EntityId = @Id AND Action = N'AI_CONFIRM'", new { proposal.Id }));
        }
        var again = await pur.PostAsync<ProposalDto>($"/api/ai/proposals/{proposal.Id}/confirm", null);
        Assert.Equal(HttpStatusCode.Conflict, again.Status);
        using (var db = f.OpenDb())
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM pur.PurchaseRequest WHERE ProjectId = @Id", new { project.Id }));

        // reject and expiry
        f.Llm.ChatTool("propose_action", new { actionType = "CREATE_PURCHASE_REQUEST_DRAFT", title = "Lần 2", payload }, "p3");
        f.Llm.ChatText("Đã lập đề xuất.");
        f.Llm.ChatTool("propose_action", new { actionType = "CREATE_PURCHASE_REQUEST_DRAFT", title = "Lần 3", payload }, "p4");
        f.Llm.ChatText("Đã lập đề xuất.");
        c = await pur.OkAsync(pur.PostAsync<ConversationDetail>("/api/ai/chat", new { conversationId = c.Id, message = "lập lại" }));
        c = await pur.OkAsync(pur.PostAsync<ConversationDetail>("/api/ai/chat", new { conversationId = c.Id, message = "lập lại nữa" }));
        var second = c.Proposals.Single(p => p.Title == "Lần 2");
        var third = c.Proposals.Single(p => p.Title == "Lần 3");
        var rejected = await pur.OkAsync(pur.PostAsync<ProposalDto>($"/api/ai/proposals/{second.Id}/reject", new { reason = "Đã có đề nghị" }));
        Assert.Equal(ProposalStatus.Rejected, rejected.Status);
        Assert.Equal(HttpStatusCode.Conflict, (await pur.PostAsync<ProposalDto>($"/api/ai/proposals/{second.Id}/confirm", null)).Status);
        using (var db = f.OpenDb()) await db.ExecuteAsync("UPDATE ai.ActionProposal SET CreatedAt = DATEADD(day, -8, CreatedAt) WHERE Id = @Id", new { third.Id });
        var expired = await pur.PostAsync<ProposalDto>($"/api/ai/proposals/{third.Id}/confirm", null);
        Assert.Equal("PROPOSAL_EXPIRED", expired.Error?.Code);
        Assert.Equal(ProposalStatus.Expired, (await pur.OkAsync(pur.GetAsync<ProposalDto>($"/api/ai/proposals/{third.Id}"))).Status);
        using (var db = f.OpenDb())
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM pur.PurchaseRequest WHERE ProjectId = @Id", new { project.Id }));
    }

    [Fact]
    public async Task A_confirmer_needs_the_target_permission_and_a_failed_execution_keeps_the_proposal_pending()
    {
        var admin = await f.LoginAsync();
        await ConfigureAsync(admin);
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var (pur, _) = await ProcurementUserAsync(admin, project.Id);
        // material id that does not exist: accepted as a proposal shape, refused by the service when confirmed
        var payload = new { projectId = project.Id, lines = new[] { new { materialId = 987_654_321L, quantity = 1m } } };
        f.Llm.ChatTool("propose_action", new { actionType = "CREATE_PURCHASE_REQUEST_DRAFT", title = "Sai vật tư", payload }, "x1");
        f.Llm.ChatText("Đã lập đề xuất.");
        var c = await pur.OkAsync(pur.PostAsync<ConversationDetail>("/api/ai/chat", new { message = "lập đề nghị" }));
        var p = Assert.Single(c.Proposals);

        var failed = await pur.PostAsync<ProposalDto>($"/api/ai/proposals/{p.Id}/confirm", null);
        Assert.True((int)failed.Status is 400 or 404 or 422, failed.Body);
        Assert.Equal(ProposalStatus.Proposed, (await pur.OkAsync(pur.GetAsync<ProposalDto>($"/api/ai/proposals/{p.Id}"))).Status);

        // a user with ai.action.confirm but without pur.request.create cannot execute it
        var dirUser = await TestData.CreateUserAsync(f, admin, "aidir", [("DIRECTOR", "COMPANY", null)]);
        var dir = await f.LoginAsync(dirUser.UserName, TestData.Password);
        var seen = await dir.OkAsync(dir.GetAsync<ProposalDto>($"/api/ai/proposals/{p.Id}"));
        Assert.False(seen.CanConfirm);
        Assert.Equal(HttpStatusCode.Forbidden, (await dir.PostAsync<ProposalDto>($"/api/ai/proposals/{p.Id}/confirm", null)).Status);
    }

    [Fact]
    public async Task Anthropic_requests_use_messages_api_and_replay_assistant_blocks()
    {
        var admin = await f.LoginAsync();
        f.Llm.Reset();
        await admin.OkAsync(admin.PostAsync<ProviderDto>("/api/ai/admin/providers", new
        {
            providerCode = "ANTHROPIC", displayName = "Claude", baseUrl = "https://anthropic.test", apiKey = "sk-ant-test-0000", defaultModel = "claude-opus-5-5",
            isActive = true, inputCostPerMTok = 4m, outputCostPerMTok = 20m,
        }));
        await admin.OkAsync(admin.PutAsync<BudgetDto>($"/api/ai/admin/budgets/{Period}", new { tokenLimit = 10_000_000L, costLimit = 1_000m }));

        f.Llm.Enqueue(_ => ScriptedLlm.Json(new
        {
            content = new object[]
            {
                new { type = "thinking", thinking = "", signature = "sig-abc" },
                new { type = "tool_use", id = "toolu_1", name = "list_my_approvals", input = new { } },
            },
            stop_reason = "tool_use", usage = new { input_tokens = 50, output_tokens = 10 },
        }));
        f.Llm.Enqueue(_ => ScriptedLlm.Json(new
        {
            content = new object[] { new { type = "text", text = "Không có việc chờ duyệt." } },
            stop_reason = "end_turn", usage = new { input_tokens = 80, output_tokens = 12, cache_read_input_tokens = 20 },
        }));
        var c = await admin.OkAsync(admin.PostAsync<ConversationDetail>("/api/ai/chat", new { message = "Tôi có việc gì cần duyệt?" }));
        Assert.Equal("Không có việc chờ duyệt.", c.Messages.Last().Content);

        var calls = f.Llm.Calls.ToList();
        Assert.Equal("https://anthropic.test/v1/messages", calls[0].Url);
        Assert.Equal("sk-ant-test-0000", calls[0].Headers["x-api-key"]);
        Assert.Equal("2026-10-21", calls[0].Headers["anthropic-version"]);
        Assert.Equal("claude-opus-5-5", (string?)calls[0].Body["model"]);
        Assert.NotNull(calls[0].Body["system"]);
        Assert.Null(calls[0].Body["thinking"]);
        Assert.Contains((calls[0].Body["tools"] as JsonArray)!, t => (string?)t!["name"] == "run_report_query" && t["input_schema"] is JsonObject);

        var messages = (calls[1].Body["messages"] as JsonArray)!;
        Assert.Equal(["user", "assistant", "user"], messages.Select(m => (string)m!["role"]!));
        var assistant = (messages[1]!["content"] as JsonArray)!;
        Assert.Equal("sig-abc", (string?)assistant[0]!["signature"]);   // thinking block replayed unchanged
        Assert.Equal("toolu_1", (string?)messages[2]!["content"]![0]!["tool_use_id"]);
        Assert.Equal("tool_result", (string?)messages[2]!["content"]![0]!["type"]);

        using var db = f.OpenDb();
        Assert.Equal(100, await db.ExecuteScalarAsync<int>("SELECT TOP 1 TokensIn FROM ai.UsageLog ORDER BY Id DESC"));
        await db.ExecuteAsync("UPDATE ai.Provider SET IsActive = 0");
    }
}
