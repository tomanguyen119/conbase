using System.Text.Json;
using Conbase.Application.Abstractions;
using Conbase.Application.Benchmark;
using Conbase.Application.Bim;
using Conbase.Application.Finance;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Intelligence;

internal static class IntelJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options)!;
}

/// <summary>Writes the outcome of one assessment: the day's snapshot and the project's recommendations (new / refreshed / resolved).</summary>
public sealed class RiskWriter(IIntelligenceRepository repo, INotificationService notifications, IClock clock, IBusinessEvents events)
{
    public async Task<(RiskAssessment Assessment, int NewRecommendations)> WriteAsync(ProjectSignals s, string source, string? correlationId)
    {
        var a = RiskEngine.Evaluate(s);
        var p = s.Project;
        var previous = await repo.LatestSnapshotAsync(p.Id);
        var escalated = RiskBands.Rank(a.OverallLevel == RiskBands.Low ? RiskBands.Ok : a.OverallLevel) >= RiskBands.Rank(RiskBands.High)
            // the very first scheduled assessment is a baseline, not an escalation; an event-driven or manual first assessment still is
            && (previous is null ? source != "SCHEDULED" : RiskBands.Rank(previous.OverallLevel == RiskBands.Low ? RiskBands.Ok : previous.OverallLevel) < RiskBands.Rank(a.OverallLevel));
        await repo.UpsertSnapshotAsync(p.TenantId, p.CompanyId, p.Id, s.Today, source, a, IntelJson.Serialize(a.Factors), correlationId);
        var drafts = RiskEngine.Recommend(s, a.Factors);
        var created = new List<RecommendationDraft>();
        foreach (var d in drafts)
        {
            var (_, isNew) = await repo.UpsertRecommendationAsync(p.TenantId, p.CompanyId, p.Id, d, IntelJson.Serialize(d.Evidence), clock.UtcNow);
            if (isNew) created.Add(d);
        }
        await repo.ResolveMissingRecommendationsAsync(p.Id, drafts.Select(d => d.Fingerprint).ToList(), clock.UtcNow);
        // the project manager is told THAT something needs attention – the figures stay behind the screen's own permission checks
        if (p.ProjectManagerUserId is { } pm && created.Any(c => c.Severity == "HIGH"))
            await notifications.NotifyAsync(p.TenantId, [pm], "INTEL_RECOMMENDATION", $"Khuyến nghị mới cho dự án {p.ProjectCode}",
                string.Join("; ", created.Where(c => c.Severity == "HIGH").Select(c => c.Title)), "prj.Project", p.Id);
        if (escalated)
            await events.PublishAsync(AiOs.BusinessEventTypes.ProjectRiskEscalated, "prj.Project", p.Id, new
            {
                projectId = p.Id, projectCode = p.ProjectCode, level = a.OverallLevel, score = a.OverallScore, previousLevel = previous?.OverallLevel,
                factors = a.Factors.Where(f => RiskBands.Rank(f.Level) >= RiskBands.Rank(RiskBands.High)).Select(f => new { f.Code, f.Domain, f.Level }).ToList(),
            }, p.Id, $"risk:{p.Id}:{s.Today:yyyyMMdd}:{a.OverallLevel}");
        return (a, created.Count);
    }
}

// ============================================================================================ project risk & 360
public sealed class ProjectIntelligenceService(IIntelligenceRepository repo, SignalCollector collector, RiskWriter writer, ICurrentUser me,
    IAuthorizationService authz, IClock clock, IAuditService audit, BimModelService bim, BenchmarkService benchmark)
{
    private async Task<RiskProject> ProjectAsync(long projectId)
    {
        await authz.EnsurePermissionAsync(Permissions.Intelligence.View);
        var p = await repo.ProjectAsync(me.TenantId, me.CompanyId, projectId) ?? throw new NotFoundException("Dự án", projectId);
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Intelligence.View);
        return p;
    }

    public async Task<VisibleAssessment> RiskAsync(long projectId)
    {
        var p = await ProjectAsync(projectId);
        var access = await DomainAccess.ForAsync(repo, authz, me, [p.Id]);
        var snap = await repo.LatestSnapshotAsync(p.Id);
        if (snap is null) return access.Project(p, [], null, null, null, stale: true);
        var factors = IntelJson.Deserialize<List<RiskFactor>>(snap.FactorsJson);
        return access.Project(p, factors, snap.ComputedAt, snap.SnapshotDate, snap.Source, snap.SnapshotDate < clock.Today);
    }

    /// <summary>Recomputes the assessment now from the owning modules (stored as today's snapshot) and returns what the reader may see.</summary>
    public async Task<VisibleAssessment> RefreshAsync(long projectId)
    {
        var p = await ProjectAsync(projectId);
        var signals = await collector.CollectAsync(p);
        var (a, created) = await writer.WriteAsync(signals, "MANUAL", me.CorrelationId);
        await audit.WriteAsync("INTEL_RISK_REFRESH", "prj.Project", p.Id, null, new { a.OverallLevel, a.OverallScore, newRecommendations = created });
        var access = await DomainAccess.ForAsync(repo, authz, me, [p.Id]);
        return access.Project(p, a.Factors, a.ComputedAt, signals.Today, "MANUAL", false);
    }

    /// <summary>
    /// Unified orchestrator for one project: reads every domain live, in the reader's own permissions, and returns sections with the kind and
    /// time of each figure, the risk factors, open recommendations and a short summary. Nothing is written.
    /// </summary>
    public async Task<Project360Dto> OverviewAsync(long projectId)
    {
        var p = await ProjectAsync(projectId);
        var access = await DomainAccess.ForAsync(repo, authz, me, [p.Id]);
        var s = await collector.CollectAsync(p);
        var factors = RiskEngine.Assess(s);
        var risk = access.Project(p, factors, s.Now, s.Today, "LIVE", false);
        var sections = new List<Project360Section>();

        Project360Section Section(string domain, Func<IReadOnlyList<Project360Fact>> facts, string tab)
        {
            var visible = access.CanSee(domain, p.Id);
            var levels = risk.Factors.Where(f => f.Domain == domain && f.Level != RiskBands.Insufficient).Select(f => f.Level).ToList();
            var level = levels.Count == 0 ? null : levels.MaxBy(RiskBands.Rank);
            return visible
                ? new Project360Section(domain, RiskDomains.Label(domain), true, null, level, facts(), RiskEngine.ProjectRoute(p.Id, tab))
                : new Project360Section(domain, RiskDomains.Label(domain), false, "Bạn không có quyền xem mảng này của dự án.", null, [], null);
        }
        static Project360Fact Fact(string label, string? value, string kind, DateTime? asOf, string src, string? note = null) => new(label, value, kind, asOf, src, note);
        string Money(decimal? v) => v is null ? "—" : v.Value.ToString("#,##0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN")) + " " + p.CurrencyCode;
        static string Pct(decimal? v) => v is null ? "—" : v.Value.ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("vi-VN")) + "%";
        static bool NoCostBase(CostSignals c) => c.CurrentBudget <= 0 && c.EstimateAtCompletion <= 0;
        const string NotAssessed = "Chưa đánh giá được";

        sections.Add(Section(RiskDomains.Schedule, () =>
        {
            var (planned, coverage) = s.Wbs is { Count: > 0 } w ? RiskEngine.PlannedProgress(w, s.Today) : (null, 0m);
            return
            [
                Fact("Tiến độ đã xác nhận", Pct(p.ProgressPercent), DataKinds.Confirmed, s.Now, "Khối lượng đã xác nhận (WBS)"),
                Fact("Tiến độ kế hoạch hôm nay", coverage >= RiskEngine.MinScheduleCoverage ? Pct(planned) : "Chưa đủ dữ liệu", DataKinds.Plan, s.Now, "Ngày kế hoạch WBS",
                    coverage > 0 && coverage < RiskEngine.MinScheduleCoverage ? $"Chỉ {Pct(Math.Round(coverage * 100, 1))} khối lượng có ngày kế hoạch" : null),
                Fact("Hạn hoàn thành", p.PlannedEndDate?.ToString("dd/MM/yyyy") ?? "Chưa đặt", DataKinds.Plan, null, "Thông tin dự án"),
            ];
        }, "progress"));
        sections.Add(Section(RiskDomains.Cost, () => s.Cost is not { } c ? [Fact("Dữ liệu chi phí", "Không đọc được", DataKinds.Actual, s.Now, "Cost Intelligence")] :
        [
            Fact("Doanh thu hợp đồng khi hoàn thành", Money(c.RevenueAtCompletion), DataKinds.Plan, c.AsOf, "Hợp đồng doanh thu + phát sinh đã duyệt"),
            Fact("Ngân sách hiện hành", Money(c.CurrentBudget), DataKinds.Plan, c.AsOf, "Ngân sách dự án"),
            Fact("Chi phí dự kiến khi hoàn thành (EAC)", Money(c.EstimateAtCompletion), DataKinds.Forecast, c.AsOf, "Cost Intelligence"),
            // with neither a budget nor any cost the "profit" is the whole revenue: no forecast is shown rather than a 100 % margin
            Fact("Lợi nhuận dự kiến", NoCostBase(c) ? NotAssessed : Money(c.ProjectedProfit), DataKinds.Forecast, c.AsOf, "Cost Intelligence"),
            Fact("Biên dự kiến", NoCostBase(c) ? NotAssessed : Pct(c.MarginPct), DataKinds.Forecast, c.AsOf, "Cost Intelligence",
                NoCostBase(c) ? "Chưa có ngân sách và chưa ghi nhận chi phí" : c.BudgetedMarginPct is { } b ? $"Biên theo ngân sách {Pct(b)}" : null),
        ], "profit"));
        sections.Add(Section(RiskDomains.Cash, () => s.Cash is not { } c ? [Fact("Dữ liệu dòng tiền", "Không đọc được", DataKinds.Actual, s.Now, "Dòng tiền")] :
        [
            Fact("Đã thu", Money(c.Received), DataKinds.Actual, c.AsOf, "Thu tiền đã xác nhận"),
            Fact("Đã chi", Money(c.Paid), DataKinds.Actual, c.AsOf, "Chi tiền đã xác nhận"),
            Fact("Công nợ phải thu quá hạn", Money(c.ReceivablesOverdue), DataKinds.Actual, c.AsOf, "Công nợ phải thu"),
            Fact("Công nợ phải trả quá hạn", Money(c.PayablesOverdue), DataKinds.Actual, c.AsOf, "Công nợ phải trả"),
        ], "cashflow"));
        sections.Add(Section(RiskDomains.Contract, () => s.Contract is not { } c ? [Fact("Dữ liệu hợp đồng", "Không đọc được", DataKinds.Actual, s.Now, "Hợp đồng")] :
        [
            Fact("Hợp đồng của dự án", c.Contracts.ToString(), DataKinds.Actual, c.AsOf, "Hợp đồng"),
            Fact("Nghĩa vụ của ta quá hạn", c.OverdueObligations.ToString(), DataKinds.Actual, c.AsOf, "Nghĩa vụ hợp đồng"),
            Fact("Hạn thông báo quá hạn / trong 7 ngày", $"{c.NoticesOverdue} / {c.NoticesDueSoon}", DataKinds.Actual, c.AsOf, "Sự kiện hợp đồng"),
            Fact("Khiếu nại đang xử lý", c.OpenClaims.ToString(), DataKinds.Actual, c.AsOf, "Khiếu nại hợp đồng"),
        ], "contracts"));
        sections.Add(Section(RiskDomains.Field, () => s.Field is not { } f ? [Fact("Dữ liệu hiện trường", "Không đọc được", DataKinds.Actual, s.Now, "Hiện trường")] :
        [
            Fact("Vấn đề đang mở", (f.Open + f.InProgress).ToString(), DataKinds.Actual, f.AsOf, "Vấn đề hiện trường"),
            Fact("Mức cao / nghiêm trọng", f.OpenHighOrCritical.ToString(), DataKinds.Actual, f.AsOf, "Vấn đề hiện trường"),
            Fact("Quá hạn xử lý", f.Overdue.ToString(), DataKinds.Actual, f.AsOf, "Vấn đề hiện trường"),
            Fact("NCR / sự cố mở", $"{f.OpenNcrs} / {f.OpenIncidents}", DataKinds.Actual, f.AsOf, "QA/QC & an toàn"),
        ], "field"));
        if (s.Client is { } cl && (cl.PortalEnabled || cl.Pending > 0))
            sections.Add(Section(RiskDomains.Client, () =>
            [
                Fact("Hồ sơ chờ CĐT duyệt", cl.Pending.ToString(), DataKinds.Actual, cl.AsOf, "Cổng chủ đầu tư"),
                Fact("Quá hạn phản hồi", cl.Overdue.ToString(), DataKinds.Actual, cl.AsOf, "Cổng chủ đầu tư"),
                Fact("CĐT yêu cầu bổ sung", cl.NeedsInfo.ToString(), DataKinds.Actual, cl.AsOf, "Cổng chủ đầu tư"),
            ], "client-portal"));
        sections.Add(await BimSectionAsync(p));
        sections.Add(await BenchmarkSectionAsync(p));

        var recs = await VisibleRecommendationsAsync(access, [p.Id], new RecommendationQuery { ProjectId = p.Id, PageSize = 20 });
        var trend = (await repo.SnapshotsAsync(p.Id, 30)).OrderBy(x => x.SnapshotDate).Select(x =>
        {
            var visible = IntelJson.Deserialize<List<RiskFactor>>(x.FactorsJson).Where(f => access.CanSee(f.Domain, p.Id)).ToList();
            var (score, level, _, _) = RiskEngine.Overall(visible);
            return new RiskTrendPoint(x.SnapshotDate, score, level);
        }).ToList();

        var summary = new List<string> { RiskEngine.Summary(risk) };
        summary.AddRange(risk.Factors.Where(f => RiskBands.Rank(f.Level) >= RiskBands.Rank(RiskBands.Watch)).OrderByDescending(f => f.Score).Take(4)
            .Select(f => $"{RiskDomains.Label(f.Domain)} – {f.Title}: {f.Explanation} (dữ liệu {RiskEngine.KindLabel(f.DataKind)}, tại {f.AsOf.ToLocalTime():dd/MM/yyyy HH:mm})."));
        if (recs.Count > 0) summary.Add($"Đề xuất hành động: {string.Join("; ", recs.Take(3).Select(r => r.ActionText))}");
        if (risk.HiddenDomains.Count > 0) summary.Add("Không gồm các mảng bạn không có quyền xem: " + string.Join(", ", risk.HiddenDomains.Select(RiskDomains.Label)) + ".");
        return new Project360Dto(p.Id, p.ProjectCode, p.ProjectName, p.Status, p.ProgressPercent, s.Now, risk, sections, recs, summary, trend);
    }

    private async Task<Project360Section> BimSectionAsync(RiskProject p)
    {
        const string title = "Mô hình BIM / Digital Twin";
        if (!await authz.HasPermissionAsync(Permissions.Bim.View)) return new("BIM", title, false, "Bạn không có quyền xem mô hình BIM.", null, [], null);
        try
        {
            var models = await bim.ListAsync(p.Id, new BimModelQuery { PageSize = 50 });
            var ready = models.Items.Count(m => m.LatestVersionStatus == "READY");
            return new("BIM", title, true, null, null,
            [
                new("Mô hình", models.Total.ToString(), DataKinds.Actual, clock.UtcNow, "Digital Twin", null),
                new("Mô hình có phiên bản đã xử lý", ready.ToString(), DataKinds.Actual, clock.UtcNow, "Digital Twin", null),
                new("Tổng số phần tử", models.Items.Sum(m => m.ElementCount).ToString("#,##0"), DataKinds.Actual, clock.UtcNow, "Digital Twin", null),
            ], RiskEngine.ProjectRoute(p.Id, "bim"));
        }
        catch (Exception ex) when (ex is NotFoundException or ForbiddenException) { return new("BIM", title, false, "Bạn không có quyền xem mô hình của dự án này.", null, [], null); }
    }

    private async Task<Project360Section> BenchmarkSectionAsync(RiskProject p)
    {
        const string title = "So sánh với dự án tương tự";
        if (!await authz.HasPermissionAsync(Permissions.Benchmark.View)) return new("BENCHMARK", title, false, "Bạn không có quyền xem benchmark.", null, [], null);
        try
        {
            var b = await benchmark.ProjectAsync(p.Id);
            if (b.Comparison is not { } cmp)
                return new("BENCHMARK", title, true, null, null,
                    [new("So sánh", b.NotComparableReason ?? "Chưa so sánh được", DataKinds.Actual, null, "Project Benchmark", null)], RiskEngine.ProjectRoute(p.Id, "benchmark"));
            var facts = cmp.Metrics.Where(m => m.Sufficient && m.Subject?.Value is not null).Take(4).Select(m => new Project360Fact(m.Definition.Name,
                $"{m.Subject!.Value:0.##} {m.Definition.Unit} (trung vị {m.Stats?.Median:0.##}, n = {m.SampleSize})", DataKinds.Actual,
                cmp.AsOfDate.ToDateTime(TimeOnly.MinValue), "Project Benchmark", m.Subject.Position)).ToList();
            if (facts.Count == 0) facts.Add(new("So sánh", "Chưa đủ mẫu dự án tương đồng", DataKinds.Actual, null, "Project Benchmark", null));
            return new("BENCHMARK", title, true, null, null, facts, RiskEngine.ProjectRoute(p.Id, "benchmark"));
        }
        catch (Exception ex) when (ex is NotFoundException or ForbiddenException) { return new("BENCHMARK", title, false, "Bạn không có quyền xem benchmark của dự án này.", null, [], null); }
    }

    public async Task<IReadOnlyList<RecommendationDto>> VisibleRecommendationsAsync(DomainAccess access, IReadOnlyCollection<long> projectIds, RecommendationQuery q)
    {
        var page = await repo.RecommendationsAsync(me.TenantId, me.CompanyId, projectIds, q);
        return page.Items.Select(RecommendationService.Map).Where(r => access.CanSeeAll(r.Domains, r.ProjectId)).ToList();
    }

    public async Task<IReadOnlyList<RiskTrendPoint>> TrendAsync(long projectId)
    {
        var p = await ProjectAsync(projectId);
        var access = await DomainAccess.ForAsync(repo, authz, me, [p.Id]);
        return (await repo.SnapshotsAsync(p.Id, 90)).OrderBy(x => x.SnapshotDate).Select(x =>
        {
            var visible = IntelJson.Deserialize<List<RiskFactor>>(x.FactorsJson).Where(f => access.CanSee(f.Domain, p.Id)).ToList();
            var (score, level, _, _) = RiskEngine.Overall(visible);
            return new RiskTrendPoint(x.SnapshotDate, score, level);
        }).ToList();
    }
}

// ============================================================================================ portfolio & CEO 360
public sealed class PortfolioService(IIntelligenceRepository repo, ICurrentUser me, IAuthorizationService authz, IClock clock, CashflowService cashflow)
{
    public async Task<(IReadOnlyList<long> Ids, DomainAccess Access)> ScopeAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Intelligence.View);
        var scope = await authz.GetProjectScopeAsync(Permissions.Intelligence.View);
        var ids = (await repo.ProjectIdsInScopeAsync(me.TenantId, me.CompanyId, scope, me.UserId)).ToList();
        return (ids, await DomainAccess.ForAsync(repo, authz, me, ids));
    }

    public async Task<PortfolioRiskDto> RiskAsync(PortfolioQuery q)
    {
        var (ids, access) = await ScopeAsync();
        return await BuildAsync(ids, access, q);
    }

    internal async Task<PortfolioRiskDto> BuildAsync(IReadOnlyList<long> ids, DomainAccess access, PortfolioQuery q)
    {
        var rows = await repo.PortfolioAsync(me.TenantId, me.CompanyId, ids);
        var items = new List<PortfolioRiskItem>();
        foreach (var r in rows)
        {
            if (q.Mine && r.ProjectManagerUserId != me.UserId) continue;
            if (!string.IsNullOrWhiteSpace(q.Search) && !(r.ProjectCode + " " + r.ProjectName).Contains(q.Search.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            var factors = r.FactorsJson is null ? [] : IntelJson.Deserialize<List<RiskFactor>>(r.FactorsJson).Where(f => access.CanSee(f.Domain, r.ProjectId)).ToList();
            var (score, level, _, insufficient) = r.FactorsJson is null ? (0, RiskBands.Unknown, 0, 0) : RiskEngine.Overall(factors);
            if (q.Level is { Length: > 0 } wanted && level != wanted) continue;
            items.Add(new PortfolioRiskItem(r.ProjectId, r.ProjectCode, r.ProjectName, r.Status, r.ProgressPercent, r.ManagerName, r.ProjectManagerUserId == me.UserId,
                r.SnapshotDate, score, level,
                factors.Where(f => RiskBands.Rank(f.Level) >= RiskBands.Rank(RiskBands.High)).OrderByDescending(f => f.Score).Take(3).Select(f => f.Title).ToList(),
                insufficient, r.OpenRecommendations));
        }
        items = items.OrderByDescending(i => i.OverallScore).ThenBy(i => i.ProjectCode).ToList();
        var byLevel = RiskBands.Overall.Select(l => new LevelCount(l, items.Count(i => i.OverallLevel == l))).ToList();
        return new PortfolioRiskDto(clock.UtcNow, items.Count, byLevel, items, items.Count(i => i.SnapshotDate is null));
    }

    /// <summary>CEO 360: portfolio, profit protection, cash, risk and project performance – each section only when the reader holds its permission.</summary>
    public async Task<Ceo360Dto> CeoAsync()
    {
        var (ids, access) = await ScopeAsync();
        var now = clock.UtcNow;
        var sections = new List<CeoSection>();
        string currency = "VND";

        var canProjects = await authz.HasPermissionAsync(Permissions.Project.View);
        CeoPortfolio? portfolio = null;
        if (canProjects)
        {
            var projectIds = (await repo.ProjectIdsInScopeAsync(me.TenantId, me.CompanyId, await authz.GetProjectScopeAsync(Permissions.Project.View), me.UserId, ids)).ToList();
            var r = await repo.CeoPortfolioAsync(me.TenantId, me.CompanyId, projectIds, clock.Today);
            portfolio = new CeoPortfolio(r.Projects, r.Active, r.Planning, r.Completed, r.ContractValue, r.AvgProgress, r.Delayed);
        }
        sections.Add(new CeoSection("portfolio", "Tổng quan danh mục", canProjects, canProjects ? null : "Cần quyền xem dự án.", DataKinds.Actual, now, "/projects"));

        CeoProfit? profit = null;
        var profitIds = ids.Where(id => access.CanSee(RiskDomains.Cost, id)).ToList();
        var canProfit = await authz.HasPermissionAsync(Permissions.Finance.ProfitView);
        if (canProfit)
        {
            var snaps = await repo.LatestProfitSnapshotsAsync(me.TenantId, me.CompanyId, profitIds, clock.Today);
            var withForecast = snaps.Where(x => x.MarginPct is not null).ToList();
            var revenue = withForecast.Sum(x => x.RevenueAtCompletion ?? 0);
            var projected = withForecast.Sum(x => x.ProjectedProfit ?? 0);
            CeoProfitProject Map(ProfitSnapshotLite x) => new(x.ProjectId, x.ProjectCode, x.ProjectName, x.MarginPct, x.BudgetedMarginPct,
                x.MarginPct is { } m && x.MarginPct30dAgo is { } old ? m - old : null, x.ProjectedProfit, x.SnapshotDate);
            profit = new CeoProfit(revenue, projected, revenue > 0 ? Math.Round(projected / revenue * 100, 2) : null, withForecast.Count, profitIds.Count - withForecast.Count,
                withForecast.Count(x => x.MarginPct < 0),
                withForecast.Where(x => x.MarginPct30dAgo is not null && x.MarginPct < x.MarginPct30dAgo).OrderBy(x => x.MarginPct - x.MarginPct30dAgo).Take(5).Select(Map).ToList(),
                withForecast.OrderBy(x => x.MarginPct).Take(5).Select(Map).ToList());
        }
        sections.Add(new CeoSection("profit", "Lợi nhuận & bảo vệ lợi nhuận", canProfit, canProfit ? null : "Cần quyền xem lợi nhuận dự án.", DataKinds.Forecast, now, "/intelligence"));

        CeoCash? cash = null;
        var canCash = await authz.HasPermissionAsync(Permissions.Finance.CashflowView);
        if (canCash)
        {
            try
            {
                var d = await cashflow.DashboardAsync();
                currency = d.CurrencyCode;
                cash = new CeoCash(d.CashOnHand, d.CashAvailable, d.MinimumCash, d.FirstShortfallDate, d.Needs.FirstOrDefault(n => n.Days == 30)?.FundingGap,
                    d.Needs.FirstOrDefault(n => n.Days == 90)?.FundingGap, d.ReceivablesOverdue, d.PayablesOverdue, d.NegativeProjects.Count,
                    d.Alerts.Select(a => a.Message).Take(5).ToList(), d.DataGaps.Select(g => g.Message).Take(5).ToList());
            }
            catch (ForbiddenException) { canCash = false; }
        }
        sections.Add(new CeoSection("cash", "Dòng tiền", canCash, canCash ? null : "Cần quyền xem dòng tiền toàn công ty.", DataKinds.Forecast, now, "/cashflow"));

        var risk = await BuildAsync(ids, access, new PortfolioQuery());
        sections.Add(new CeoSection("risk", "Rủi ro dự án", true, null, DataKinds.Inferred, now, "/intelligence?tab=pd"));

        var assessed = risk.Items.Where(i => i.SnapshotDate is not null).ToList();
        var slips = new List<(PortfolioRiskItem Item, decimal Gap)>();
        foreach (var row in await repo.PortfolioAsync(me.TenantId, me.CompanyId, assessed.Select(a => a.ProjectId).ToList()))
        {
            if (row.FactorsJson is null || !access.CanSee(RiskDomains.Schedule, row.ProjectId)) continue;
            var f = IntelJson.Deserialize<List<RiskFactor>>(row.FactorsJson).FirstOrDefault(x => x.Code == "SCHEDULE_SLIP" && x.Level != RiskBands.Insufficient);
            if (f is not null) slips.Add((assessed.First(a => a.ProjectId == row.ProjectId), f.Score));
        }
        var behind = slips.Where(x => RiskBands.Rank(x.Item.OverallLevel) >= 0 && x.Gap >= RiskBands.ScoreOf(RiskBands.Watch)).ToList();
        var performance = new CeoPerformance(slips.Count, behind.Count, null,
            behind.OrderByDescending(x => x.Gap).Take(5).Select(x => x.Item).ToList());
        sections.Add(new CeoSection("performance", "Hiệu suất tiến độ", canProjects, canProjects ? null : "Cần quyền xem dự án.", DataKinds.Confirmed, now, "/intelligence?tab=pd"));

        var recs = (await repo.RecommendationsAsync(me.TenantId, me.CompanyId, ids, new RecommendationQuery { Status = "OPEN", PageSize = 100 })).Items
            .Select(RecommendationService.Map).Where(r => access.CanSeeAll(r.Domains, r.ProjectId))
            .OrderBy(r => r.Severity == "HIGH" ? 0 : r.Severity == "MEDIUM" ? 1 : 2).ThenByDescending(r => r.LastDetectedAt).Take(10).ToList();
        return new Ceo360Dto(now, currency, sections, portfolio, profit, cash, risk, canProjects ? performance : null, recs);
    }
}

// ============================================================================================ recommendations
public sealed class RecommendationService(IIntelligenceRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit, IClock clock)
{
    public static RecommendationDto Map(RecommendationRow r) => new(r.Id, r.ProjectId, r.ProjectCode, r.ProjectName, r.RuleCode, r.Severity, r.Title, r.Explanation,
        r.ActionText, r.ActionRoute, r.Domains.Split(',', StringSplitOptions.RemoveEmptyEntries), IntelJson.Deserialize<List<RecommendationEvidence>>(r.EvidenceJson),
        r.Status, r.FirstDetectedAt, r.LastDetectedAt, r.DecidedAt, r.DecidedByName, r.DecisionNote, r.ResolvedAt, r.RowVersion);

    private static readonly string[] Statuses = ["OPEN", "ACKNOWLEDGED", "DISMISSED", "RESOLVED"];

    public async Task<PagedResult<RecommendationDto>> ListAsync(RecommendationQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Intelligence.View);
        if (q.Status is not null && !Statuses.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        if (q.Severity is not null && q.Severity is not ("LOW" or "MEDIUM" or "HIGH")) throw ValidationException.For("severity", "Mức độ không hợp lệ.");
        var ids = (await repo.ProjectIdsInScopeAsync(me.TenantId, me.CompanyId, await authz.GetProjectScopeAsync(Permissions.Intelligence.View), me.UserId,
            q.ProjectId is { } pid ? [pid] : null)).ToList();
        if (q.ProjectId is { } one && !ids.Contains(one)) throw new NotFoundException("Dự án", one);
        var access = await DomainAccess.ForAsync(repo, authz, me, ids);
        // visibility depends on the domains of each recommendation, so filter before paging
        var all = (await repo.RecommendationsAsync(me.TenantId, me.CompanyId, ids, new RecommendationQuery
        {
            ProjectId = q.ProjectId, Status = q.Status, Severity = q.Severity, Search = q.Search, Page = 1, PageSize = 200,
        })).Items.Select(Map).Where(r => access.CanSeeAll(r.Domains, r.ProjectId)).ToList();
        return new PagedResult<RecommendationDto>(all.Skip(q.Offset).Take(q.PageSize).ToList(), q.Page, q.PageSize, all.Count);
    }

    public async Task<RecommendationDto> DecideAsync(long id, RecommendationDecisionInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Intelligence.RecommendationManage);
        var row = await repo.RecommendationAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Khuyến nghị", id);
        await authz.EnsureProjectAccessAsync(row.ProjectId, Permissions.Intelligence.RecommendationManage);
        var dto = Map(row);
        var access = await DomainAccess.ForAsync(repo, authz, me, [row.ProjectId]);
        if (!access.CanSeeAll(dto.Domains, row.ProjectId)) throw new NotFoundException("Khuyến nghị", id);
        if (input.Status is not ("ACKNOWLEDGED" or "DISMISSED" or "OPEN")) throw ValidationException.For("status", "Chỉ được ghi nhận, bỏ qua hoặc mở lại khuyến nghị.");
        var note = input.Note?.Trim();
        if (input.Status == "DISMISSED" && string.IsNullOrWhiteSpace(note)) throw ValidationException.For("note", "Nhập lý do bỏ qua khuyến nghị.");
        if (note is { Length: > 1000 }) throw ValidationException.For("note", "Ghi chú tối đa 1000 ký tự.");
        var allowed = row.Status switch
        {
            "OPEN" => input.Status is "ACKNOWLEDGED" or "DISMISSED",
            "ACKNOWLEDGED" => input.Status is "DISMISSED" or "OPEN",
            "DISMISSED" => input.Status == "OPEN",
            _ => false,
        };
        if (!allowed) throw new BusinessRuleException("RECOMMENDATION_STATE", $"Không thể chuyển khuyến nghị từ {row.Status} sang {input.Status}.");
        await db.InTransactionAsync(async () =>
        {
            var ok = await repo.DecideRecommendationAsync(id, row.Status, input.Status, note, me.UserId, clock.UtcNow,
                string.IsNullOrWhiteSpace(input.RowVersion) ? null : Convert.FromBase64String(input.RowVersion));
            if (!ok) throw new ConflictException("Khuyến nghị vừa được người khác cập nhật. Tải lại và thử lại.");
            await audit.WriteAsync("INTEL_RECOMMENDATION_" + input.Status, "intel.Recommendation", id, new { row.Status }, new { input.Status, note });
        });
        return Map((await repo.RecommendationAsync(me.TenantId, me.CompanyId, id))!);
    }
}

// ============================================================================================ global command
public sealed class CommandService(IIntelligenceRepository repo, ICurrentUser me, IAuthorizationService authz, IClock clock, PortfolioService portfolio,
    ProjectIntelligenceService projects, CashflowService cashflow)
{
    public async Task<IReadOnlyList<CommandLogItem>> HistoryAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Intelligence.View);
        return await repo.CommandHistoryAsync(me.TenantId, me.UserId, 20);
    }

    public async Task<CommandResult> RunAsync(CommandInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Intelligence.View);
        var text = (input.Text ?? "").Trim();
        if (text.Length < 3) throw ValidationException.For("text", "Nhập yêu cầu (ít nhất 3 ký tự).");
        if (text.Length > 500) throw ValidationException.For("text", "Yêu cầu tối đa 500 ký tự.");
        var parsed = CommandParser.Parse(text);
        var (ids, access) = await portfolio.ScopeAsync();
        var result = await ResolveAsync(text, input.ProjectId, parsed, ids, access);
        await repo.InsertCommandAsync(me.TenantId, me.CompanyId, me.UserId, text, result.Intent, result.ProjectId, result.Route, result.Outcome);
        return result;
    }

    private static CommandAnswerLine Line(RiskFactor f) =>
        new($"{f.Title}: {RiskEngine.LevelLabel(f.Level)} – {f.Explanation}", f.DataKind, f.AsOf, f.Source.Label, f.Source.Route);

    private async Task<CommandResult> ResolveAsync(string text, long? projectId, CommandParser.Parsed parsed, IReadOnlyList<long> ids, DomainAccess access)
    {
        var intent = parsed.Intent;
        var label = CommandParser.Label(intent);
        if (intent == CommandParser.Unknown)
            return new(intent, label, "UNKNOWN", "Chưa hiểu yêu cầu. Hãy thử một trong các mẫu bên dưới.", null, null, null, [], [], CommandParser.Examples);

        // ---- company-wide intents
        if (intent == CommandParser.Portfolio || (intent == CommandParser.Cash && projectId is null && parsed.Portfolio))
            return await PortfolioAnswerAsync(intent, label, ids, access);

        // ---- project intents
        CommandCandidate? project = null;
        var candidates = await repo.ProjectCandidatesAsync(me.TenantId, me.CompanyId, ids);
        if (projectId is { } pid)
        {
            project = candidates.FirstOrDefault(c => c.ProjectId == pid);
            if (project is null) return new(intent, label, "FORBIDDEN", "Không tìm thấy dự án trong phạm vi của bạn.", null, null, null, [], [], []);
        }
        else
        {
            var matches = CommandParser.MatchProjects(text, candidates);
            if (matches.Count == 1) project = matches[0];
            else if (matches.Count > 1)
                return new(intent, label, "AMBIGUOUS", "Có nhiều dự án khớp với yêu cầu. Chọn một dự án.", null, null, null, [], matches, []);
        }

        if (project is null)
        {
            if (intent == CommandParser.Cash) return await PortfolioAnswerAsync(intent, label, ids, access);
            if (intent == CommandParser.Carbon) return new(intent, label, "NAVIGATED", "Mở màn hình phát thải carbon toàn công ty.", null, null, "/sustainability", [], [], []);
            if (intent == CommandParser.Benchmark) return new(intent, label, "NAVIGATED", "Mở màn hình benchmark.", null, null, "/benchmark", [], [], []);
            return new(intent, label, "NEEDS_PROJECT", "Yêu cầu này cần chọn một dự án (nhập mã dự án hoặc chọn trong danh sách).", null, null, null, [],
                candidates.Take(8).ToList(), []);
        }

        var pidValue = project.ProjectId;
        string Tab(string tab) => RiskEngine.ProjectRoute(pidValue, tab);
        (string Route, string[] Domains, string Message) plan = intent switch
        {
            CommandParser.Profit => (Tab("profit"), [RiskDomains.Cost], "Phân tích lợi nhuận"),
            CommandParser.Contract => (Tab("contracts"), [RiskDomains.Contract], "Rủi ro hợp đồng"),
            CommandParser.Cash => (Tab("cashflow"), [RiskDomains.Cash], "Dòng tiền dự án"),
            CommandParser.ProgressField => (Tab("intel"), [RiskDomains.Schedule, RiskDomains.Field], "Tiến độ & hiện trường"),
            CommandParser.Benchmark => (Tab("benchmark"), [], "So sánh với dự án tương tự"),
            CommandParser.Carbon => (Tab("carbon"), [], "Phát thải carbon"),
            CommandParser.Bim => (Tab("bim"), [], "Mô hình BIM"),
            CommandParser.Client => (Tab("client-portal"), [RiskDomains.Client], "Cổng chủ đầu tư"),
            _ => (Tab("intel"), RiskDomains.All, "Đánh giá tổng hợp"),
        };
        if (plan.Domains.Length == 0)
            return new(intent, label, "NAVIGATED", $"{plan.Message} – dự án {project.ProjectCode}.", pidValue, project.ProjectCode, plan.Route, [], [], []);

        var visibleDomains = plan.Domains.Where(d => access.CanSee(d, pidValue)).ToList();
        if (visibleDomains.Count == 0)
            return new(intent, label, "FORBIDDEN", $"Bạn không có quyền xem {string.Join(", ", plan.Domains.Select(RiskDomains.Label))} của dự án {project.ProjectCode}.",
                pidValue, project.ProjectCode, null, [], [], []);
        var overview = await projects.OverviewAsync(pidValue);
        var lines = overview.Risk.Factors.Where(f => visibleDomains.Contains(f.Domain)).OrderByDescending(f => f.Score).Select(Line).ToList();
        if (intent == CommandParser.Overview)
            lines.InsertRange(0, overview.Summary.Take(1).Select(s => new CommandAnswerLine(s, DataKinds.Inferred, overview.AsOf, "Unified Intelligence", Tab("intel"))));
        lines.AddRange(overview.Recommendations.Where(r => r.Domains.Any(visibleDomains.Contains)).Take(3)
            .Select(r => new CommandAnswerLine("Đề xuất: " + r.ActionText, DataKinds.Inferred, r.LastDetectedAt, "Khuyến nghị liên module", r.ActionRoute)));
        var hidden = plan.Domains.Except(visibleDomains).ToList();
        var message = $"{plan.Message} – dự án {project.ProjectCode} {project.ProjectName}. Dữ liệu tại {overview.AsOf.ToLocalTime():dd/MM/yyyy HH:mm}."
            + (hidden.Count > 0 ? $" Không gồm: {string.Join(", ", hidden.Select(RiskDomains.Label))} (không có quyền)." : "");
        return new(intent, label, "ANSWERED", message, pidValue, project.ProjectCode, plan.Route, lines, [], []);
    }

    private async Task<CommandResult> PortfolioAnswerAsync(string intent, string label, IReadOnlyList<long> ids, DomainAccess access)
    {
        var lines = new List<CommandAnswerLine>();
        string route;
        if (intent == CommandParser.Cash)
        {
            route = "/cashflow";
            if (!await authz.HasPermissionAsync(Permissions.Finance.CashflowView))
                return new(intent, label, "FORBIDDEN", "Bạn không có quyền xem dòng tiền.", null, null, null, [], [], []);
            try
            {
                var f = await cashflow.ForecastAsync(new CashflowQuery { HorizonDays = 30, Grain = "WEEK" });
                lines.Add(new(f.FirstShortfallDate is { } d
                        ? $"Toàn công ty: dự báo số dư xuống dưới mức tối thiểu từ {d:dd/MM/yyyy}, thiếu hụt tối đa {f.FundingGap:#,##0} {f.CurrencyCode} trong 30 ngày."
                        : "Toàn công ty: không dự báo thiếu hụt trong 30 ngày tới với dữ liệu hiện có.",
                    DataKinds.Forecast, f.AsOf, "Dự báo dòng tiền 30 ngày", "/cashflow"));
                foreach (var gap in f.DataGaps.Take(2)) lines.Add(new("Lưu ý dữ liệu: " + gap.Message, DataKinds.Actual, f.AsOf, "Dự báo dòng tiền", "/cashflow"));
            }
            catch (ForbiddenException)
            {
                lines.Add(new("Bạn không có quyền xem dự báo dòng tiền toàn công ty; chỉ liệt kê theo dự án.", DataKinds.Actual, clock.UtcNow, "Dòng tiền", null));
            }
            var risk = await portfolio.BuildAsync(ids, access, new PortfolioQuery());
            var rows = await repo.PortfolioAsync(me.TenantId, me.CompanyId, risk.Items.Select(i => i.ProjectId).ToList());
            foreach (var r in rows)
            {
                if (r.FactorsJson is null || !access.CanSee(RiskDomains.Cash, r.ProjectId)) continue;
                var bad = IntelJson.Deserialize<List<RiskFactor>>(r.FactorsJson)
                    .Where(x => x.Domain == RiskDomains.Cash && RiskBands.Rank(x.Level) >= RiskBands.Rank(RiskBands.High)).ToList();
                foreach (var x in bad)
                    lines.Add(new($"{r.ProjectCode} {r.ProjectName} – {x.Title}: {x.Explanation}", x.DataKind, x.AsOf, x.Source.Label, x.Source.Route));
            }
            if (lines.Count == 1) lines.Add(new("Không dự án nào có cảnh báo dòng tiền mức cao trong lần đánh giá gần nhất.", DataKinds.Inferred, clock.UtcNow, "Rủi ro dự án", "/intelligence"));
        }
        else
        {
            route = "/intelligence?tab=pd";
            var risk = await portfolio.BuildAsync(ids, access, new PortfolioQuery());
            foreach (var i in risk.Items.Where(i => RiskBands.Rank(i.OverallLevel) >= RiskBands.Rank(RiskBands.High)).Take(10))
                lines.Add(new($"{i.ProjectCode} {i.ProjectName}: {RiskEngine.LevelLabel(i.OverallLevel)} (điểm {i.OverallScore}) – {string.Join("; ", i.TopIssues)}",
                    DataKinds.Inferred, i.SnapshotDate?.ToDateTime(TimeOnly.MinValue), "Đánh giá rủi ro dự án", RiskEngine.ProjectRoute(i.ProjectId, "intel")));
            if (lines.Count == 0) lines.Add(new("Không có dự án nào ở mức rủi ro cao trong phạm vi bạn được xem.", DataKinds.Inferred, clock.UtcNow, "Đánh giá rủi ro dự án", route));
            if (risk.NotAssessed > 0) lines.Add(new($"{risk.NotAssessed} dự án chưa được đánh giá.", DataKinds.Actual, clock.UtcNow, "Đánh giá rủi ro dự án", route));
        }
        return new(intent, label, "ANSWERED", label + " – trong phạm vi dự án bạn được xem.", null, null, route, lines, [], []);
    }
}
