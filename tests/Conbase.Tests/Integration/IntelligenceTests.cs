using System.Net;
using System.Net.Http.Headers;
using Conbase.Application.Abstractions;
using Conbase.Application.AiOs;
using Conbase.Application.Construction;
using Conbase.Application.Estimates;
using Conbase.Application.Finance;
using Conbase.Application.Purchasing;
using Conbase.Infrastructure.Jobs;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>S1 – Field Intelligence, Cost Intelligence and event-bus hardening.</summary>
[Collection("api")]
public class IntelligenceTests(ConbaseFactory f)
{
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00, 0xFF, 0xD9];
    private static readonly byte[] Pdf = "%PDF-1.7\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF"u8.ToArray();

    private static MultipartFormDataContent Photo(byte[] bytes, string fileName, string stage, string? clientRequestId = null)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(file, "file", fileName);
        form.Add(new StringContent(stage), "stage");
        form.Add(new StringContent("Ảnh hiện trường"), "caption");
        if (clientRequestId is not null) form.Add(new StringContent(clientRequestId), "clientRequestId");
        return form;
    }

    private static object Issue(string severity, string? clientRequestId = null, string type = "QUALITY") => new
    {
        issueType = type, title = "Rỗ mặt bê tông cột C3 tầng 2", description = "Rỗ tổ ong khoảng 30x40 cm sau tháo cốp pha.", severity,
        location = "Trục C3 – tầng 2", clientRequestId,
    };

    [Fact]
    public async Task Field_issue_is_idempotent_offline_needs_after_photo_and_a_second_person_to_verify()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        var engUser = await TestData.CreateUserAsync(f, admin, "eng", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);

        // offline retry: the same clientRequestId returns the same issue, never a duplicate
        var key = "offline-" + Guid.NewGuid().ToString("N")[..12];
        var issue = await eng.OkAsync(eng.PostAsync<FieldIssueDetail>($"/api/projects/{project.Id}/field-issues", Issue("HIGH", key)));
        Assert.StartsWith("HT-", issue.IssueNo);
        Assert.Equal(("OPEN", "HIGH"), (issue.Status, issue.Severity));
        var again = await eng.OkAsync(eng.PostAsync<FieldIssueDetail>($"/api/projects/{project.Id}/field-issues", Issue("HIGH", key)));
        Assert.Equal(issue.Id, again.Id);
        Assert.Equal("CLIENT_REQUEST_REUSED", (await admin.PostAsync<FieldIssueDetail>($"/api/projects/{project.Id}/field-issues", Issue("HIGH", key))).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await eng.PostAsync<FieldIssueDetail>($"/api/projects/{project.Id}/field-issues", Issue("HIGH", "bad key!"))).Status);
        await using (var db = f.OpenDb())
        {
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ops.FieldIssue WHERE ClientRequestId = @key", new { key }));
            var evt = await db.QuerySingleAsync<(int SchemaVersion, string? CorrelationId)>(
                "SELECT SchemaVersion, CorrelationId FROM ai.BusinessEvent WHERE IdempotencyKey = @k", new { k = $"FieldIssue.Created:{issue.Id}" });
            Assert.Equal(1, evt.SchemaVersion);
            Assert.False(string.IsNullOrEmpty(evt.CorrelationId));
        }

        // data scope: the engineer does not see another project's issues (404, not 403) and cannot report there
        var foreign = await admin.OkAsync(admin.PostAsync<FieldIssueDetail>($"/api/projects/{other.Id}/field-issues", Issue("LOW")));
        Assert.Equal(HttpStatusCode.NotFound, (await eng.GetAsync<FieldIssueDetail>($"/api/field-issues/{foreign.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await eng.PostAsync<FieldIssueDetail>($"/api/projects/{other.Id}/field-issues", Issue("LOW"))).Status);
        // no finance permission for a site engineer even though the UI would hide it
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.GetAsync<CostIntelligenceDto>($"/api/projects/{project.Id}/cost-intelligence")).Status);

        // photos: images only (magic bytes, not the file name), idempotent per clientRequestId
        Assert.Equal(HttpStatusCode.BadRequest, (await eng.SendFormAsync<SitePhotoDto>($"/api/field-issues/{issue.Id}/photos", Photo(Pdf, "fake.jpg", "BEFORE"))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await eng.SendFormAsync<SitePhotoDto>($"/api/field-issues/{issue.Id}/photos", Photo(Pdf, "doc.pdf", "BEFORE"))).Status);
        var before = await eng.OkAsync(eng.SendFormAsync<SitePhotoDto>($"/api/field-issues/{issue.Id}/photos", Photo(Jpeg, "truoc.jpg", "BEFORE", key + "-p1")));
        var beforeAgain = await eng.OkAsync(eng.SendFormAsync<SitePhotoDto>($"/api/field-issues/{issue.Id}/photos", Photo(Jpeg, "truoc.jpg", "BEFORE", key + "-p1")));
        Assert.Equal(before.Id, beforeAgain.Id);

        // HIGH severity: root cause and an AFTER photo are required before "resolved"
        Assert.Equal(HttpStatusCode.BadRequest, (await eng.PostAsync<FieldIssueDetail>($"/api/field-issues/{issue.Id}/resolve", new { resolution = "Đục bỏ, đổ bù vữa không co ngót" })).Status);
        Assert.Equal("ISSUE_AFTER_PHOTO_REQUIRED", (await eng.PostAsync<FieldIssueDetail>($"/api/field-issues/{issue.Id}/resolve",
            new { resolution = "Đục bỏ, đổ bù vữa không co ngót", rootCause = "Đầm không kỹ" })).Error!.Code);
        await eng.OkAsync(eng.SendFormAsync<SitePhotoDto>($"/api/field-issues/{issue.Id}/photos", Photo(Jpeg, "sau.jpg", "AFTER")));
        issue = await eng.OkAsync(eng.PostAsync<FieldIssueDetail>($"/api/field-issues/{issue.Id}/resolve",
            new { resolution = "Đục bỏ, đổ bù vữa không co ngót", rootCause = "Đầm không kỹ" }));
        Assert.Equal("RESOLVED", issue.Status);
        Assert.Equal(2, issue.Photos.Count);
        Assert.Equal("ISSUE_LOCKED", (await eng.SendFormAsync<SitePhotoDto>($"/api/field-issues/{issue.Id}/photos", Photo(Jpeg, "sau2.jpg", "AFTER"))).Error!.Code);

        // verification: not the engineer's permission (403 via the API even if a button were shown), and never by the resolver
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<FieldIssueDetail>($"/api/field-issues/{issue.Id}/verify", new { note = "ok" })).Status);
        var file = await eng.SendAsync<object>(new HttpRequestMessage(HttpMethod.Get, $"/api/site-photos/{before.Id}/file"));
        Assert.Equal(HttpStatusCode.OK, file.Status);
        Assert.Contains(f.Exports.For("CONSTRUCTION", before.Id), x => x.Request.DocumentType == "SITE_PHOTO"); // docs/27
        issue = await admin.OkAsync(admin.PostAsync<FieldIssueDetail>($"/api/field-issues/{issue.Id}/verify", new { note = "Đã kiểm tra hiện trường" }));
        Assert.Equal("VERIFIED", issue.Status);

        // four-eyes for the same person, in the service ...
        var mine = await admin.OkAsync(admin.PostAsync<FieldIssueDetail>($"/api/projects/{project.Id}/field-issues", Issue("LOW", type: "DELAY")));
        mine = await admin.OkAsync(admin.PostAsync<FieldIssueDetail>($"/api/field-issues/{mine.Id}/resolve", new { resolution = "Bổ sung nhân lực ca tối" }));
        Assert.Equal("FOUR_EYES", (await admin.PostAsync<FieldIssueDetail>($"/api/field-issues/{mine.Id}/verify", new { note = "ok" })).Error!.Code);
        // ... and in the database, whatever path writes the row
        await using (var db = f.OpenDb())
        {
            var ex = await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync(
                "UPDATE ops.FieldIssue SET Status = N'VERIFIED', VerifiedBy = ResolvedBy, VerifiedAt = SYSUTCDATETIME() WHERE Id = @id", new { id = mine.Id }));
            Assert.Contains("CK_ops_FieldIssue_FourEyes", ex.Message);
        }
        // the project manager (holds ops.issue.verify on this project) sends it back; a tenant-wide director only reads
        Assert.Equal(HttpStatusCode.Forbidden, (await director.PostAsync<FieldIssueDetail>($"/api/field-issues/{mine.Id}/return", new { note = "x" })).Status);
        var pmUser = await TestData.CreateUserAsync(f, admin, "pm", [("PROJECT_MANAGER", "PROJECT", project.Id)]);
        var pm = await f.LoginAsync(pmUser.UserName, TestData.Password);
        var back = await pm.OkAsync(pm.PostAsync<FieldIssueDetail>($"/api/field-issues/{mine.Id}/return", new { note = "Chưa đạt tiến độ" }));
        Assert.Equal("IN_PROGRESS", back.Status);
        Assert.Null(back.ResolvedBy);

        var summary = await admin.OkAsync(admin.GetAsync<FieldSummary>($"/api/projects/{project.Id}/field-intelligence"));
        Assert.Equal(1, summary.InProgress);
        Assert.Contains(summary.OpenByType, c => c.Key == "DELAY");
        var list = await eng.OkAsync(eng.GetAsync<PagedResult<FieldIssueListItem>>($"/api/projects/{project.Id}/field-issues?status=VERIFIED"));
        Assert.Equal(issue.Id, Assert.Single(list.Items).Id);
    }

    [Fact]
    public async Task Cost_intelligence_labels_actual_and_forecast_withholds_unreliable_ev_and_scans_without_duplicates()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var cc = await admin.OkAsync(admin.PostAsync<CostCodeDto>("/api/boqs/cost-codes", new { costCode = TestData.Unique("CP"), costName = "Vật tư chính", costElement = "MATERIAL" }));
        var budget = await admin.OkAsync(admin.PostAsync<BudgetDetail>($"/api/projects/{project.Id}/budgets", null));
        budget = await admin.OkAsync(admin.PutAsync<BudgetDetail>($"/api/budgets/{budget.Id}", new
        {
            lines = new object[] { new { costCodeId = cc.Id, description = "Thép", amount = 100_000_000m } }, rowVersion = budget.RowVersion,
        }));
        budget = await admin.OkAsync(admin.PostAsync<BudgetDetail>($"/api/budgets/{budget.Id}/submit", null));
        await Commercial.ApproveAsync(director, budget.WorkflowInstanceId!.Value);

        var steel = await Commercial.ActiveMaterialAsync(admin, "Thép D20");
        var (supplier, _) = await Commercial.SupplierAsync(f, admin, "NCC Thép CI");
        // PO 1 on the cost code: 120 M committed against a 100 M budget → OVER_BUDGET; PO 2 without cost code → UNALLOCATED_COST
        var po = await admin.OkAsync(admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = project.Id, supplierPartnerId = supplier.PartnerId, currencyCode = "VND",
            lines = new[] { new { materialId = steel.Id, quantity = 8_000m, unitPrice = 15_000m, vatRate = 10m, costCodeId = (long?)cc.Id } },
        }));
        po = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/submit", null));
        await Commercial.ApproveAsync(director, po.WorkflowInstanceId!.Value);
        await Ops.ApprovedPoAsync(admin, director, project.Id, supplier.PartnerId, steel.Id, 100m, 15_000m);

        var ci = await admin.OkAsync(admin.GetAsync<CostIntelligenceDto>($"/api/projects/{project.Id}/cost-intelligence"));
        Assert.Equal(("PROJECT", 12_500_000_000m), (ci.RevenueSource, ci.RevenueAtCompletion)); // no revenue contract yet → project contract value, flagged
        Assert.Contains(ci.EacWarnings, w => w.Contains("hợp đồng doanh thu"));
        Assert.Equal((100_000_000m, 1), (ci.OriginalBudget!.Value, ci.OriginalBudgetVersion!.Value));
        Assert.Equal(121_500_000m, ci.Committed);
        Assert.Equal(1_500_000m, ci.UnallocatedCost);
        Assert.Equal(ci.RevenueAtCompletion - ci.EstimateAtCompletion, ci.ProjectedProfit);
        // CPI/SPI are not reported without a WBS-mapped budget and verified progress
        Assert.False(ci.EarnedValue.Available);
        Assert.Null(ci.EarnedValue.Cpi);
        Assert.Contains(ci.EarnedValue.Missing, m => m.Contains("WBS"));
        Assert.Contains(ci.EarnedValue.Missing, m => m.Contains("xác nhận"));

        // anomaly scan: deterministic findings with evidence; re-scanning never duplicates and publishes once
        var scan = await admin.OkAsync(admin.PostAsync<AnomalyScanResult>($"/api/projects/{project.Id}/cost-anomalies/scan", null));
        Assert.Equal(2, scan.New);
        var rescan = await admin.OkAsync(admin.PostAsync<AnomalyScanResult>($"/api/projects/{project.Id}/cost-anomalies/scan", null));
        Assert.Equal((2, 0, 0), (rescan.Found, rescan.New, rescan.Cleared));
        var anomalies = await admin.OkAsync(admin.GetAsync<PagedResult<CostAnomalyDto>>($"/api/projects/{project.Id}/cost-anomalies"));
        Assert.Equal(2, anomalies.Total);
        var over = Assert.Single(anomalies.Items, a => a.RuleCode == "OVER_BUDGET");
        Assert.Equal(("HIGH", 120_000_000m, 100_000_000m, 20_000_000m), (over.Severity, over.ActualValue!.Value, over.ExpectedValue!.Value, over.AmountAtRisk!.Value));
        Assert.Equal(cc.Id, over.Evidence.GetProperty("costCodeId").GetInt64());
        Assert.Contains(anomalies.Items, a => a.RuleCode == "UNALLOCATED_COST");
        await using (var db = f.OpenDb())
            Assert.Equal(2, await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM ai.BusinessEvent WHERE EventType = N'Cost.AnomalyDetected' AND ProjectId = @id", new { id = project.Id }));

        // decisions need fin.anomaly.manage and a note; a dismissed finding stays dismissed on the next scan
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CostAnomalyDto>($"/api/cost-anomalies/{over.Id}/status", new { status = "DISMISSED" })).Status);
        var dismissed = await admin.OkAsync(admin.PostAsync<CostAnomalyDto>($"/api/cost-anomalies/{over.Id}/status",
            new { status = "DISMISSED", note = "Phát sinh đã được CĐT chấp thuận, chờ điều chỉnh ngân sách", rowVersion = over.RowVersion }));
        Assert.Equal("DISMISSED", dismissed.Status);
        Assert.Equal("INVALID_TRANSITION", (await admin.PostAsync<CostAnomalyDto>($"/api/cost-anomalies/{over.Id}/status", new { status = "ACKNOWLEDGED" })).Error!.Code);
        await admin.OkAsync(admin.PostAsync<AnomalyScanResult>($"/api/projects/{project.Id}/cost-anomalies/scan", null));
        var all = await admin.OkAsync(admin.GetAsync<PagedResult<CostAnomalyDto>>($"/api/projects/{project.Id}/cost-anomalies?status=ALL"));
        Assert.Equal("DISMISSED", all.Items.Single(a => a.Id == over.Id).Status);

        // a viewer reads the profit picture but cannot scan or decide
        var viewerUser = await TestData.CreateUserAsync(f, admin, "vw", [("VIEWER", "COMPANY", null)]);
        var viewer = await f.LoginAsync(viewerUser.UserName, TestData.Password);
        await viewer.OkAsync(viewer.GetAsync<CostIntelligenceDto>($"/api/projects/{project.Id}/cost-intelligence"));
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<AnomalyScanResult>($"/api/projects/{project.Id}/cost-anomalies/scan", null)).Status);

        // the scheduled job: one snapshot per project and day (a manual snapshot the same day updates it)
        var job = new CostIntelligenceScheduler(f.Services.GetRequiredService<IServiceScopeFactory>(), new JobOptions(), NullLogger<CostIntelligenceScheduler>.Instance);
        Assert.True(await job.RunOnceAsync(CancellationToken.None) > 0);
        await admin.OkAsync(admin.PostAsync<ProfitSnapshotDto>($"/api/projects/{project.Id}/profit-snapshots", null));
        var snaps = await admin.OkAsync(admin.GetAsync<List<ProfitSnapshotDto>>($"/api/projects/{project.Id}/profit-snapshots"));
        var snap = Assert.Single(snaps);
        Assert.Equal(("MANUAL", ci.EstimateAtCompletion), (snap.Source, snap.EstimateAtCompletion));
        Assert.Null(snap.Cpi);

        // the unauthenticated system path is closed to anything but the background job
        using (var scope = f.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<CostIntelligenceService>();
            await Assert.ThrowsAsync<ForbiddenException>(() => svc.ActiveProjectsAsync());
            await Assert.ThrowsAsync<ForbiddenException>(() => svc.RunScheduledAsync(new ProjectRef(1, 1, project.Id)));
        }
    }

    [Fact]
    public async Task Failing_events_back_off_then_dead_letter_and_only_a_person_requeues_them()
    {
        var admin = await f.LoginAsync();
        var key = "test-dead-" + Guid.NewGuid().ToString("N");
        var dispatcher = f.Services.GetRequiredService<AiEventDispatcher>();
        // drain the backlog other tests left behind, so the batch below is guaranteed to reach this event
        for (var i = 0; i < 50; i++)
        {
            await using var db0 = f.OpenDb();
            if (await db0.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ai.BusinessEvent WHERE Status = N'PENDING' AND (NextAttemptAt IS NULL OR NextAttemptAt <= SYSUTCDATETIME())") == 0) break;
            await dispatcher.DispatchAsync(CancellationToken.None);
        }
        long id;
        await using (var db = f.OpenDb())
            id = await db.ExecuteScalarAsync<long>("""
                INSERT ai.BusinessEvent(TenantId, EventType, EntityType, PayloadJson, IdempotencyKey, Source)
                OUTPUT inserted.Id
                SELECT TOP 1 Id, N'FieldIssue.Created', N'ops.FieldIssue', N'{not json', @key, N'MANUAL' FROM core.Tenant WHERE TenantCode = N'T1'
                """, new { key });

        await dispatcher.DispatchAsync(CancellationToken.None);
        await using (var db = f.OpenDb())
        {
            var (status, attempts, next) = await db.QuerySingleAsync<(string, int, DateTime?)>("SELECT Status, Attempts, NextAttemptAt FROM ai.BusinessEvent WHERE Id = @id", new { id });
            Assert.Equal(("PENDING", 1), (status, attempts));
            Assert.True(next > DateTime.UtcNow); // back-off: not picked up again right away
        }
        await dispatcher.DispatchAsync(CancellationToken.None);
        await using (var db = f.OpenDb())
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT Attempts FROM ai.BusinessEvent WHERE Id = @id", new { id }));

        for (var i = 0; i < AiEventDispatcher.MaxDispatchAttempts; i++)
        {
            await using (var db = f.OpenDb())
                await db.ExecuteAsync("UPDATE ai.BusinessEvent SET NextAttemptAt = DATEADD(minute, -1, SYSUTCDATETIME()) WHERE Id = @id AND Status = N'PENDING'", new { id });
            await dispatcher.DispatchAsync(CancellationToken.None);
        }
        var events = await admin.OkAsync(admin.GetAsync<PagedResult<BusinessEventDto>>("/api/ai/os/events?status=DEAD_LETTER&pageSize=200"));
        var dead = Assert.Single(events.Items, e => e.Id == id);
        Assert.Equal(AiEventDispatcher.MaxDispatchAttempts, dead.Attempts);
        Assert.NotNull(dead.LastError);

        var viewerUser = await TestData.CreateUserAsync(f, admin, "vw", [("VIEWER", "COMPANY", null)]);
        var viewer = await f.LoginAsync(viewerUser.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<BusinessEventDto>($"/api/ai/os/events/{id}/requeue", null)).Status);
        var requeued = await admin.OkAsync(admin.PostAsync<BusinessEventDto>($"/api/ai/os/events/{id}/requeue", null));
        Assert.Equal(("PENDING", 0), (requeued.Status, requeued.Attempts));
        Assert.Equal("EVENT_NOT_DEAD_LETTER", (await admin.PostAsync<BusinessEventDto>($"/api/ai/os/events/{id}/requeue", null)).Error!.Code);
        await using (var db = f.OpenDb()) // leave the queue clean for other tests
            await db.ExecuteAsync("UPDATE ai.BusinessEvent SET Status = N'SUPPRESSED' WHERE Id = @id", new { id });
    }

    [Fact]
    public async Task S1_agent_template_installs_read_only_draft_agents_once()
    {
        var admin = await f.LoginAsync();
        var r = await admin.OkAsync(admin.PostAsync<IntelligenceInstallResult>("/api/ai/os/templates/s1-intelligence", null));
        Assert.Equal([IntelligencePilotService.ProfitAgent, IntelligencePilotService.FieldAgent], r.Agents);
        Assert.Equal("PILOT_INSTALLED", (await admin.PostAsync<IntelligenceInstallResult>("/api/ai/os/templates/s1-intelligence", null)).Error!.Code);
        var agents = await admin.OkAsync(admin.GetAsync<PagedResult<AgentListItem>>("/api/ai/os/agents?pageSize=200"));
        foreach (var code in r.Agents)
        {
            var a = Assert.Single(agents.Items, x => x.AgentCode == code);
            Assert.Equal(AgentStatus.Draft, a.Status);
        }
        var tools = await admin.OkAsync(admin.GetAsync<List<ToolDto>>("/api/ai/os/tools"));
        foreach (var code in new[] { "fin.cost_intelligence", "fin.list_cost_anomalies", "ops.field_summary", "ops.get_field_issue" })
            Assert.Equal(RiskLevels.Read, Assert.Single(tools, t => t.ToolCode == code).RiskLevel);
    }
}

/// <summary>Pure rule functions of Cost Intelligence (no database).</summary>
public class CostRuleTests
{
    private static readonly DateOnly Today = new(2026, 6, 30);

    [Fact]
    public void Earned_value_needs_wbs_coverage_dates_and_verified_progress()
    {
        var none = CostIntelligenceService.EarnedValue(1_000m, 400m, [new WbsBudgetRow(null, 1_000m, null, null, null)], 3, Today);
        Assert.False(none.Available);
        Assert.Null(none.Cpi);
        var rows = new[]
        {
            new WbsBudgetRow(1, 600m, 50m, new DateOnly(2026, 6, 1), new DateOnly(2026, 7, 31)),
            new WbsBudgetRow(2, 400m, 0m, new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31)),
        };
        Assert.False(CostIntelligenceService.EarnedValue(1_000m, 400m, rows, 0, Today).Available); // nothing verified yet
        var ev = CostIntelligenceService.EarnedValue(1_000m, 400m, rows, 2, Today);
        Assert.True(ev.Available);
        Assert.Equal(300m, ev.EarnedValue);
        Assert.Equal(Math.Round(600m * 29m / 60m, 0), ev.PlannedValue);
        Assert.Equal(Math.Round(300m / 400m, 3), ev.Cpi);
        Assert.Equal(Math.Round(1_000m / ev.Cpi!.Value, 0), ev.EacByCpi);
    }

    [Fact]
    public void Price_rule_needs_three_comparable_samples_and_a_fifteen_percent_gap()
    {
        var line = new PoPriceRow(10, 1, "PO-1", Today, 5, "VT5", "Thép", 1, 1, 1_000m, 18_000m, "NCC A");
        PriceRefRow P(decimal price, long uom = 1) => new(5, uom, 1, price, Today.AddDays(-30), null);
        Assert.Empty(CostIntelligenceService.PriceRule([line], [P(15_000m), P(15_000m)])); // too few samples
        Assert.Empty(CostIntelligenceService.PriceRule([line], [P(15_000m), P(15_000m), P(15_000m, uom: 2)])); // different unit is not comparable
        Assert.Empty(CostIntelligenceService.PriceRule([line], [P(16_000m), P(16_000m), P(16_000m)])); // +12.5 %
        var hit = Assert.Single(CostIntelligenceService.PriceRule([line], [P(14_000m), P(15_000m), P(16_000m)]));
        Assert.Equal(("PRICE_ABOVE_HISTORY", 15_000m, 20.0m, 3_000_000m, "PRICE:10"), (hit.RuleCode, hit.ExpectedValue!.Value, hit.DeviationPct!.Value, hit.AmountAtRisk!.Value, hit.Fingerprint));
    }

    [Fact]
    public void Duplicate_invoice_and_payable_rules()
    {
        InvoiceRow I(long id, long partner, decimal total, int day) => new(id, "HD" + id, "C26T", Today.AddDays(day), partner, "NCC", total);
        var dup = Assert.Single(CostIntelligenceService.DuplicateInvoiceRule([I(1, 7, 5_000m, 0), I(2, 7, 5_000m, 5), I(3, 8, 5_000m, 1), I(4, 7, 5_000m, 30)]));
        Assert.Equal("DUP:1:2", dup.Fingerprint);
        Assert.Empty(CostIntelligenceService.PayableRule([new ContractPayableRow(1, "HD-1", "NTP", 1_000m, 10m, 1_105m, 3)])); // within VAT + 0.5 %
        var over = Assert.Single(CostIntelligenceService.PayableRule([new ContractPayableRow(1, "HD-1", "NTP", 1_000m, 10m, 1_200m, 3)]));
        Assert.Equal((1_100m, 100m), (over.ExpectedValue!.Value, over.AmountAtRisk!.Value));
    }
}
