using System.Net;
using Conbase.Application.Ai;
using Conbase.Application.AiOs;
using Conbase.Application.Construction;
using Conbase.Application.Contracts;
using Conbase.Application.Intelligence;
using Conbase.Application.Projects;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// S9 – Unified Intelligence through the real API and database: a cross-module risk assessment (confirmed schedule slip + a contract event with an
/// overdue notice and no claim) with data kind and source on every factor, idempotent recommendations kept across recomputations with a human
/// decision, risk domains hidden by the reader's own permissions, project scope on every endpoint and in the command box, the event consumer with
/// its checkpoint, the dead-letter queue, the autonomy matrix capping a tool call, and the read-only orchestrator agent template.
/// </summary>
[Collection("api")]
public class UnifiedIntelligenceTests(ConbaseFactory f)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    private async Task<ApiClient> AsAsync(ApiClient admin, string prefix, params (string Role, string Scope, long? ProjectId)[] roles)
    {
        var u = await TestData.CreateUserAsync(f, admin, prefix, roles);
        return await f.LoginAsync(u.UserName, TestData.Password);
    }

    private sealed record Setup(ApiClient Admin, ProjectDetail Project, ContractDetail Contract, ContractEventDto Event);

    /// <summary>
    /// Active project (due 31/12) whose WBS planned 100 % of one item by yesterday with no verified progress, an approved investor contract and a
    /// recorded employer-delay event with 12 days of impact whose notice deadline has passed and which no claim uses.
    /// </summary>
    private async Task<Setup> RiskyProjectAsync()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var contract = await Fin.ContractAsync(admin, director, "INVESTOR", project.Id, project.InvestorPartnerId,
            [(boq.Items.Single(i => i.ItemNo == "A.2").Id, 20m, 1_500_000m)], 10m, 10m, 5m, 12);
        await admin.OkAsync(admin.PostAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs", new
        {
            wbsCode = "K1", wbsName = "Kết cấu móng", weight = 1m, plannedStart = D(Today.AddDays(-60)), plannedEnd = D(Today.AddDays(-1)),
        }));
        var ev = await admin.OkAsync(admin.PostAsync<ContractEventDto>($"/api/contracts/{contract.Id}/events", new
        {
            eventType = "EMPLOYER_DELAY", title = "Chậm bàn giao mặt bằng khu B", description = "Chủ đầu tư bàn giao mặt bằng khu B chậm so với tiến độ.",
            eventDate = D(Today.AddDays(-20)), impactDays = 12,
        }));
        // the notice deadline normally comes from a confirmed notice clause; here it is set directly to a passed date
        await using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE ctr.ContractEvent SET NoticeDueDate = @d WHERE Id = @Id", new { d = Today.AddDays(-2).ToDateTime(TimeOnly.MinValue), ev.Id });
        return new Setup(admin, project, contract, ev);
    }

    [Fact]
    public async Task Cross_module_risk_cites_kind_and_source_and_recommendations_are_idempotent_with_a_human_decision()
    {
        var s = await RiskyProjectAsync();
        var admin = s.Admin;
        var pid = s.Project.Id;

        // nothing is assessed until it is computed: no snapshot means UNKNOWN, never "low risk"
        var before = await admin.OkAsync(admin.GetAsync<VisibleAssessment>($"/api/intelligence/projects/{pid}/risk"));
        Assert.Equal((RiskBands.Unknown, true, 0), (before.OverallLevel, before.Stale, before.Factors.Count));

        var risk = await admin.OkAsync(admin.PostAsync<VisibleAssessment>($"/api/intelligence/projects/{pid}/risk/refresh", null));
        Assert.Equal(("MANUAL", RiskBands.Critical), (risk.Source, risk.OverallLevel));
        Assert.Empty(risk.HiddenDomains);
        var slip = risk.Factors.Single(x => x.Code == "SCHEDULE_SLIP");
        Assert.Equal((RiskBands.Critical, DataKinds.Confirmed, $"/projects/{pid}?tab=progress"), (slip.Level, slip.DataKind, slip.Source.Route));
        var notice = risk.Factors.Single(x => x.Code == "CONTRACT_NOTICE");
        Assert.Equal((RiskBands.Critical, DataKinds.Actual), (notice.Level, notice.DataKind));
        Assert.Equal(RiskBands.Watch, risk.Factors.Single(x => x.Code == "CONTRACT_UNCLAIMED").Level);
        // forecasts are labelled as forecasts, and no factor is ever without a time and a source
        Assert.All(risk.Factors.Where(x => x.Domain == RiskDomains.Cost && x.Level != RiskBands.Insufficient && x.Code != "COST_ANOMALY"),
            x => Assert.Equal(DataKinds.Forecast, x.DataKind));
        Assert.All(risk.Factors, x => Assert.False(string.IsNullOrWhiteSpace(x.Source.Label)));
        Assert.All(risk.Factors.Where(x => x.Level == RiskBands.Insufficient), x => Assert.NotEmpty(x.Missing));

        var recs = (await admin.OkAsync(admin.GetAsync<PagedResult<RecommendationDto>>($"/api/intelligence/recommendations?projectId={pid}"))).Items;
        var claim = recs.Single(r => r.RuleCode == "DELAY_CLAIM");
        Assert.Equal(("OPEN", "HIGH"), (claim.Status, claim.Severity));
        Assert.Contains(claim.Evidence, e => e.FactorCode == "CONTRACT_UNCLAIMED");
        Assert.Single(recs, r => r.RuleCode == "NOTICE_DEADLINE");

        // the project manager was told THAT something needs attention, and the escalation is one idempotent event
        await using (var db = f.OpenDb())
        {
            Assert.Equal(1, await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM ai.BusinessEvent WHERE EventType = N'Project.RiskEscalated' AND EntityId = @pid", new { pid }));
            Assert.True(await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM core.Notification WHERE EntityName = N'prj.Project' AND EntityId = @pid AND Category = N'INTEL_RECOMMENDATION'", new { pid }) >= 1);
            Assert.Equal(1, await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM core.AuditLog WHERE Action = N'INTEL_RISK_REFRESH' AND EntityId = @pid", new { pid = pid.ToString() }));
        }

        // a person dismisses one recommendation (with a reason); recomputing keeps the decision and creates no duplicate
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<RecommendationDto>($"/api/intelligence/recommendations/{claim.Id}/decision",
            new { status = "DISMISSED", rowVersion = claim.RowVersion })).Status);
        var dismissed = await admin.OkAsync(admin.PostAsync<RecommendationDto>($"/api/intelligence/recommendations/{claim.Id}/decision",
            new { status = "DISMISSED", note = "Đã thỏa thuận gia hạn bằng biên bản, không khiếu nại", rowVersion = claim.RowVersion }));
        Assert.Equal("DISMISSED", dismissed.Status);
        Assert.NotNull(dismissed.DecidedByName);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync<RecommendationDto>($"/api/intelligence/recommendations/{claim.Id}/decision",
            new { status = "OPEN", rowVersion = claim.RowVersion })).Status); // stale row version
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<RecommendationDto>($"/api/intelligence/recommendations/{claim.Id}/decision",
            new { status = "RESOLVED", rowVersion = dismissed.RowVersion })).Status); // resolution is the system's, from the data

        await admin.OkAsync(admin.PostAsync<VisibleAssessment>($"/api/intelligence/projects/{pid}/risk/refresh", null));
        var all = (await admin.OkAsync(admin.GetAsync<PagedResult<RecommendationDto>>($"/api/intelligence/recommendations?projectId={pid}&status=DISMISSED"))).Items;
        Assert.Equal(claim.Id, Assert.Single(all).Id);
        await using (var db = f.OpenDb())
        {
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM intel.Recommendation WHERE ProjectId = @pid AND RuleCode = N'DELAY_CLAIM'", new { pid }));
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM intel.ProjectRiskSnapshot WHERE ProjectId = @pid", new { pid }));
            Assert.Equal(1, await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM ai.BusinessEvent WHERE EventType = N'Project.RiskEscalated' AND EntityId = @pid", new { pid }));
            Assert.Equal(1, await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM core.AuditLog WHERE Action = N'INTEL_RECOMMENDATION_DISMISSED' AND EntityId = @id", new { id = claim.Id.ToString() }));

        }
        // when the source data changes (a person records the notice as sent), the notice recommendation resolves by itself
        string rowVersion;
        await using (var db = f.OpenDb())
            rowVersion = await db.ExecuteScalarAsync<string>("""
                SELECT CAST(N'' AS XML).value('xs:base64Binary(sql:column("RowVersion"))', 'varchar(20)') FROM ctr.ContractEvent WHERE Id = @Id
                """, new { s.Event.Id }) ?? "";
        await admin.OkAsync(admin.PostAsync<ContractEventDto>($"/api/contract-events/{s.Event.Id}/notice",
            new { notifiedOn = D(Today), reference = "CV 12/2026/CB", rowVersion }));
        risk = await admin.OkAsync(admin.PostAsync<VisibleAssessment>($"/api/intelligence/projects/{pid}/risk/refresh", null));
        Assert.Equal(RiskBands.Ok, risk.Factors.Single(x => x.Code == "CONTRACT_NOTICE").Level);
        var resolved = (await admin.OkAsync(admin.GetAsync<PagedResult<RecommendationDto>>($"/api/intelligence/recommendations?projectId={pid}&status=RESOLVED"))).Items;
        Assert.Contains(resolved, r => r.RuleCode == "NOTICE_DEADLINE" && r.ResolvedAt is not null);

        // the 360 view: every section comes from its module with kind and time; the trend has today's point
        var overview = await admin.OkAsync(admin.GetAsync<Project360Dto>($"/api/intelligence/projects/{pid}/overview"));
        Assert.All(overview.Sections.Where(x => x.Visible).SelectMany(x => x.Facts), fact => Assert.False(string.IsNullOrWhiteSpace(fact.DataKind)));
        Assert.Contains(overview.Sections, x => x.Domain == RiskDomains.Contract && x.Visible);
        Assert.Equal(Today, Assert.Single(overview.Trend).Date);
    }

    [Fact]
    public async Task Readers_see_only_the_risk_domains_and_projects_their_own_permissions_allow()
    {
        var s = await RiskyProjectAsync();
        var admin = s.Admin;
        var pid = s.Project.Id;
        await admin.OkAsync(admin.PostAsync<VisibleAssessment>($"/api/intelligence/projects/{pid}/risk/refresh", null));

        // template 18/12/2026: the site engineer reads contracts (to make acceptances), so the contract domain is visible to them
        var engTemplate = await AsAsync(admin, "intel-engt", ("SITE_ENGINEER", "COMPANY", null));
        Assert.DoesNotContain(RiskDomains.Contract, (await engTemplate.OkAsync(engTemplate.GetAsync<VisibleAssessment>($"/api/intelligence/projects/{pid}/risk"))).HiddenDomains);
        // an engineer without ctr.contract.view reads schedule and field risk but not contract, cost or cash – and the overall level is recomputed from what they see
        var engPermissions = Conbase.Domain.Permissions.All().Distinct()
            .Where(Conbase.Infrastructure.Bootstrap.RoleTemplates.All.Single(t => t.Code == "SITE_ENGINEER").Includes)
            .Where(p => p != Conbase.Domain.Permissions.Contract.View).ToArray();
        var roleId = (await admin.OkAsync(admin.PostAsync<Conbase.Application.Admin.RoleDetail>("/api/admin/roles", new
        {
            roleCode = TestData.Unique("ENG"), roleName = "Kỹ sư không xem HĐ", description = (string?)null, permissions = engPermissions,
        }))).Id;
        var engUser = await TestData.CreateUserAsync(f, admin, "intel-eng", []);
        await admin.OkAsync(admin.PostAsync<Conbase.Application.Admin.RoleAssignmentDto>($"/api/admin/users/{engUser.Id}/roles", new
        {
            roleId, scopeType = "COMPANY", companyId = await TestData.CompanyIdAsync(admin),
        }));
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        var r = await eng.OkAsync(eng.GetAsync<VisibleAssessment>($"/api/intelligence/projects/{pid}/risk"));
        Assert.Contains(RiskDomains.Contract, r.HiddenDomains);
        Assert.Contains(RiskDomains.Cost, r.HiddenDomains);
        Assert.Contains(RiskDomains.Cash, r.HiddenDomains);
        Assert.DoesNotContain(r.Factors, x => x.Domain is RiskDomains.Contract or RiskDomains.Cost or RiskDomains.Cash);
        Assert.Contains(r.Factors, x => x.Code == "SCHEDULE_SLIP");
        var recs = (await eng.OkAsync(eng.GetAsync<PagedResult<RecommendationDto>>($"/api/intelligence/recommendations?projectId={pid}"))).Items;
        Assert.DoesNotContain(recs, x => x.Domains.Contains(RiskDomains.Contract)); // DELAY_CLAIM cites contract data
        var overview = await eng.OkAsync(eng.GetAsync<Project360Dto>($"/api/intelligence/projects/{pid}/overview"));
        var contractSection = overview.Sections.Single(x => x.Domain == RiskDomains.Contract);
        Assert.False(contractSection.Visible);
        Assert.Empty(contractSection.Facts);
        // no decision rights, whatever the screen shows
        var any = (await admin.OkAsync(admin.GetAsync<PagedResult<RecommendationDto>>($"/api/intelligence/recommendations?projectId={pid}"))).Items.First();
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<RecommendationDto>($"/api/intelligence/recommendations/{any.Id}/decision",
            new { status = "ACKNOWLEDGED", rowVersion = any.RowVersion })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.GetAsync<RiskQueueDto>("/api/intelligence/queue")).Status);

        // a project manager scoped to another project cannot reach this one through any door
        var other = await TestData.CreateProjectAsync(admin, (await TestData.CreateInvestorAsync(admin)).Id);
        var pm = await AsAsync(admin, "intel-pm", ("PROJECT_MANAGER", "PROJECT", other.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await pm.GetAsync<Project360Dto>($"/api/intelligence/projects/{pid}/overview")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await pm.PostAsync<VisibleAssessment>($"/api/intelligence/projects/{pid}/risk/refresh", null)).Status);
        var portfolio = await pm.OkAsync(pm.GetAsync<PortfolioRiskDto>("/api/intelligence/portfolio-risk"));
        Assert.Equal([other.Id], portfolio.Items.Select(i => i.ProjectId));
        Assert.DoesNotContain((await pm.OkAsync(pm.GetAsync<PagedResult<RecommendationDto>>("/api/intelligence/recommendations"))).Items, x => x.ProjectId == pid);
        var ceo = await pm.OkAsync(pm.GetAsync<Ceo360Dto>("/api/intelligence/ceo"));
        Assert.Equal(1, ceo.Portfolio!.Projects);

        // the command box resolves names only among the projects the person may see and records what was asked
        var cmd = await pm.OkAsync(pm.PostAsync<CommandResult>("/api/intelligence/command", new { text = $"Đánh giá rủi ro hợp đồng dự án {s.Project.ProjectCode}" }));
        Assert.Equal((CommandParser.Contract, "NEEDS_PROJECT", (long?)null), (cmd.Intent, cmd.Outcome, cmd.ProjectId));
        Assert.DoesNotContain(s.Project.ProjectName, System.Text.Json.JsonSerializer.Serialize(cmd));
        var mine = await pm.OkAsync(pm.PostAsync<CommandResult>("/api/intelligence/command", new { text = $"Tiến độ dự án {other.ProjectCode}" }));
        Assert.Equal((other.Id, $"/projects/{other.Id}?tab=intel"), (mine.ProjectId!.Value, mine.Route));
        Assert.Equal(HttpStatusCode.BadRequest, (await pm.PostAsync<CommandResult>("/api/intelligence/command", new { text = "a" })).Status);
        var history = await pm.OkAsync(pm.GetAsync<IReadOnlyList<CommandLogItem>>("/api/intelligence/command/history"));
        Assert.Equal(2, history.Count);
        Assert.Null(history.Single(h => h.Outcome == "NEEDS_PROJECT").ProjectId);
    }

    [Fact]
    public async Task Business_events_feed_the_refresh_queue_through_a_checkpoint_and_failed_items_can_be_requeued_from_the_dead_letter()
    {
        var s = await RiskyProjectAsync();
        var admin = s.Admin;
        var pid = s.Project.Id;
        var worker = f.Services.GetRequiredService<IntelligenceWorker>();
        await worker.ConsumeEventsAsync(CancellationToken.None); // first start only sets the checkpoint (no replay of history)
        long checkpoint;
        await using (var db = f.OpenDb())
        {
            checkpoint = await db.ExecuteScalarAsync<long>("SELECT LastEventId FROM intel.ConsumerCheckpoint WHERE ConsumerCode = N'intel.risk'");
            // a risk-relevant business event of this project; time is moved back past the settle delay
            await db.ExecuteAsync("""
                INSERT ai.BusinessEvent(TenantId, CompanyId, EventType, EntityType, EntityId, ProjectId, PayloadJson, IdempotencyKey, OccurredAt, Source, Status,
                    RunsCreated, Attempts, SchemaVersion, CorrelationId)
                SELECT TenantId, CompanyId, N'Project.ProgressUpdated', N'prj.Project', Id, Id, N'{}', CONCAT(N'test-intel-', Id, N'-', NEWID()), SYSUTCDATETIME(),
                    N'SERVICE', N'NO_SUBSCRIBER', 0, 0, 1, N'corr-intel-test'
                FROM prj.Project WHERE Id = @pid
                """, new { pid });
            await db.ExecuteAsync("UPDATE ai.BusinessEvent SET OccurredAt = DATEADD(minute, -5, OccurredAt) WHERE Id > @checkpoint", new { checkpoint });
        }
        var (read, queued) = await worker.ConsumeEventsAsync(CancellationToken.None);
        Assert.True(read >= 1 && queued >= 1);
        Assert.Equal((0, 0), await worker.ConsumeEventsAsync(CancellationToken.None)); // the checkpoint moved: nothing is read twice
        var q = await admin.OkAsync(admin.GetAsync<RiskQueueDto>("/api/intelligence/queue"));
        var item = q.Items.Single(i => i.ProjectId == pid);
        Assert.Equal(("PENDING", "corr-intel-test"), (item.Status, item.CorrelationId));

        await worker.ProcessQueueAsync(CancellationToken.None);
        await using (var db = f.OpenDb())
        {
            Assert.Equal(("EVENT", "corr-intel-test"), await db.QuerySingleAsync<(string, string)>(
                "SELECT Source, CorrelationId FROM intel.ProjectRiskSnapshot WHERE ProjectId = @pid", new { pid }));
            Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM intel.RiskRefresh WHERE ProjectId = @pid", new { pid }));
            // an item that failed five times waits in the dead letter until a person requeues it
            await db.ExecuteAsync("""
                INSERT intel.RiskRefresh(TenantId, CompanyId, ProjectId, Reason, EventCount, RequestedAt, Status, Attempts, LastError)
                SELECT TenantId, CompanyId, Id, N'Project.ProgressUpdated', 1, SYSUTCDATETIME(), N'DEAD_LETTER', 5, N'SqlException: timeout' FROM prj.Project WHERE Id = @pid
                """, new { pid });
        }
        await worker.ProcessQueueAsync(CancellationToken.None);
        item = (await admin.OkAsync(admin.GetAsync<RiskQueueDto>("/api/intelligence/queue"))).Items.Single(i => i.ProjectId == pid);
        Assert.Equal(("DEAD_LETTER", 5), (item.Status, item.Attempts));
        await admin.OkAsync(admin.PostAsync<bool>($"/api/intelligence/queue/{item.Id}/requeue", null));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync<bool>($"/api/intelligence/queue/{item.Id}/requeue", null)).Status);
        await worker.ProcessQueueAsync(CancellationToken.None);
        await using (var db = f.OpenDb())
        {
            Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM intel.RiskRefresh WHERE ProjectId = @pid", new { pid }));
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE Action = N'INTEL_RISK_REQUEUE' AND EntityId = @id",
                new { id = item.Id.ToString() }));
        }
    }

    [Fact]
    public async Task The_autonomy_matrix_only_lowers_an_agents_level_and_the_orchestrator_template_is_read_only()
    {
        var admin = await f.LoginAsync();
        var agent = await admin.OkAsync(admin.PostAsync<AgentDetail>("/api/ai/os/agents", new
        {
            agentCode = TestData.Unique("AUT").Replace("-", "_"), agentName = "Agent tự chủ", businessDomain = "PROCUREMENT",
            version = new
            {
                systemInstructions = "Agent kiểm thử ma trận mức tự chủ. Chỉ dùng công cụ được cấp.", modelTier = "SMALL", allowedTools = new[] { "pur.create_request_draft", "mat.get_material" }, minEvalCases = 5,
                minEvalAccuracy = 0.9m, minToolSuccess = 0.9m, maxHallucinationRate = 0m,
            },
        }));
        // validation: a target is required, levels and tools must exist, the same target cannot have two active rules
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<AutonomyPolicyDto>("/api/ai/autonomy-policies", new { maxLevel = "OBSERVE" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<AutonomyPolicyDto>("/api/ai/autonomy-policies", new { agentId = agent.Id, maxLevel = "L9" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<AutonomyPolicyDto>("/api/ai/autonomy-policies",
            new { agentId = agent.Id, toolCode = "sql.run_anything", maxLevel = "OBSERVE" })).Status);
        var rule = await admin.OkAsync(admin.PostAsync<AutonomyPolicyDto>("/api/ai/autonomy-policies", new
        {
            agentId = agent.Id, domain = "PROCUREMENT", maxLevel = "OBSERVE", note = "Giai đoạn đầu: chỉ quan sát",
        }));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync<AutonomyPolicyDto>("/api/ai/autonomy-policies",
            new { agentId = agent.Id, domain = "PROCUREMENT", maxLevel = "RECOMMEND" })).Status);
        var viewer = await AsAsync(admin, "aut-view", ("SITE_ENGINEER", "COMPANY", null));
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<AutonomyPolicyDto>("/api/ai/autonomy-policies",
            new { agentId = agent.Id, toolCode = "mat.get_material", maxLevel = "OBSERVE" })).Status);

        // the agent is at PROPOSE (set directly: the evaluation gate is covered by the AI OS tests); the rule brings drafting back to OBSERVE
        await using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE ai.Agent SET ExecutionLevel = N'PROPOSE' WHERE Id = @Id", new { agent.Id });
        var eff = await admin.OkAsync(admin.GetAsync<EffectiveLevel>($"/api/ai/autonomy-policies/effective?agentId={agent.Id}&toolCode=pur.create_request_draft"));
        Assert.Equal(("OBSERVE", "PROPOSE"), (eff.Level, eff.AgentLevel));
        Assert.Single(eff.CappedBy);
        await using (var db = f.OpenDb())
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE Action = N'AI_AUTONOMY_CREATE' AND EntityId = @id",
                new { id = rule.Id.ToString() }));

        // deactivating the rule restores the agent's own level; history is kept, not deleted
        var off = await admin.OkAsync(admin.PostAsync<AutonomyPolicyDto>($"/api/ai/autonomy-policies/{rule.Id}/deactivate", new { rowVersion = rule.RowVersion }));
        Assert.False(off.IsActive);
        eff = await admin.OkAsync(admin.GetAsync<EffectiveLevel>($"/api/ai/autonomy-policies/effective?agentId={agent.Id}&toolCode=pur.create_request_draft"));
        Assert.Equal("PROPOSE", eff.Level);
        Assert.Contains((await admin.OkAsync(admin.GetAsync<IReadOnlyList<AutonomyPolicyDto>>("/api/ai/autonomy-policies?includeInactive=true"))),
            x => x.Id == rule.Id && !x.IsActive);

        // the orchestrator template: draft, OBSERVE, read-only role, no write tool
        var installed = await admin.OkAsync(admin.PostAsync<UnifiedInstallResult>("/api/intelligence/agent/install", null));
        Assert.Equal(("UNIFIED_INTELLIGENCE_AGENT", "AI_AGENT_INTEL", BusinessEventTypes.ProjectRiskEscalated), (installed.Agent, installed.RoleCode, installed.Subscription));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync<UnifiedInstallResult>("/api/intelligence/agent/install", null)).Status);
        await using (var db = f.OpenDb())
        {
            Assert.Equal(("DRAFT", "OBSERVE"), await db.QuerySingleAsync<(string, string)>(
                "SELECT TOP 1 Status, ExecutionLevel FROM ai.Agent WHERE AgentCode = N'UNIFIED_INTELLIGENCE_AGENT' ORDER BY Id DESC"));
            var perms = (await db.QueryAsync<string>("""
                SELECT DISTINCT p.PermissionCode FROM core.RolePermission rp JOIN core.Permission p ON p.Id = rp.PermissionId JOIN core.Role r ON r.Id = rp.RoleId
                WHERE r.RoleCode = N'AI_AGENT_INTEL'
                """)).ToList();
            Assert.Contains(Conbase.Domain.Permissions.Intelligence.View, perms);
            Assert.All(perms, p => Assert.EndsWith(".view", p));
            // tool lists read in C# (SQL Server 2014 has no OPENJSON)
            var tools = (await db.QueryAsync<string>("""
                SELECT v.AllowedToolsJson FROM ai.Agent a JOIN ai.AgentVersion v ON v.AgentId = a.Id
                WHERE a.AgentCode = N'UNIFIED_INTELLIGENCE_AGENT'
                """)).SelectMany(j => System.Text.Json.JsonSerializer.Deserialize<List<string>>(j) ?? []).ToList();
            Assert.Contains("intel.project_overview", tools);
            Assert.DoesNotContain(tools, t => t.Contains("create") || t.Contains("approve") || t.Contains("update"));
        }
    }
}
