using Conbase.Application.AiOs;
using Conbase.Application.Construction;
using Conbase.Application.Intelligence;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>S9 – pure rules: risk factors and their bands, the overall score, cross-module recommendations, the command parser and the autonomy matrix.</summary>
public class UnifiedIntelligenceUnitTests
{
    private static readonly DateOnly Today = new(2026, 6, 15);
    private static readonly DateTime Now = new(2026, 6, 15, 3, 0, 0, DateTimeKind.Utc);

    private static RiskProject Project(decimal progress = 0, DateOnly? end = null) =>
        new(7, 1, 1, "DA-07", "Nhà xưởng Bình Dương", "ACTIVE", new DateOnly(2026, 1, 1), end ?? new DateOnly(2027, 6, 30), progress, 10_000_000_000m, 5, "VND");

    private static WbsItemDto Wbs(long id, long? parent, string code, decimal weight, DateOnly? start, DateOnly? end, decimal progress = 0, bool leaf = true) =>
        new(id, parent, code, code, parent is null ? 1 : 2, (int)id, start, end, null, null, weight, progress, null, null, false, leaf, 0, 0);

    private static ProjectSignals Signals(RiskProject p, IReadOnlyList<WbsItemDto>? wbs = null, CostSignals? cost = null, CashSignals? cash = null,
        ContractSignals? contract = null, FieldSummary? field = null, ClientSignals? client = null) =>
        new(p, Today, Now, wbs ?? [], cost, cash, contract, field, client, new Dictionary<string, string>());

    private static ContractSignals Contract(int noticesOverdue = 0, int noticesSoon = 0, int unclaimed = 0, int overdueObligations = 0) =>
        new(1, overdueObligations, 0, noticesOverdue, noticesSoon, noticesSoon > 0 ? Today.AddDays(3) : null, unclaimed, unclaimed, 0, Now);

    [Fact]
    public void Planned_progress_uses_weight_shares_and_elapsed_planned_windows()
    {
        // parent A (weight 3) = A1 (1) + A2 (1); B (1). A1 finished its window, A2 half way, B not started.
        var items = new[]
        {
            Wbs(1, null, "A", 3, null, null, leaf: false),
            Wbs(2, 1, "A1", 1, new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31)),
            Wbs(3, 1, "A2", 1, new DateOnly(2026, 6, 6), new DateOnly(2026, 6, 25)), // 10 of 20 days elapsed
            Wbs(4, null, "B", 1, new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 31)),
        };
        var shares = RiskEngine.LeafShares(items);
        Assert.Equal((0.375m, 0.375m, 0.25m), (shares[2], shares[3], shares[4]));
        var (planned, coverage) = RiskEngine.PlannedProgress(items, Today);
        Assert.Equal(1m, coverage);
        Assert.Equal(56.3m, planned); // 0.375 + 0.375 × 0.5 = 0.5625
    }

    [Fact]
    public void Schedule_slip_is_rated_on_confirmed_progress_and_needs_enough_dated_wbs()
    {
        var wbs = new[] { Wbs(1, null, "K1", 1, new DateOnly(2026, 1, 1), new DateOnly(2026, 6, 10)), Wbs(2, null, "K2", 1, new DateOnly(2026, 1, 1), new DateOnly(2026, 6, 10)) };
        var f = RiskEngine.Assess(Signals(Project(progress: 85), wbs));
        var slip = f.Single(x => x.Code == "SCHEDULE_SLIP");
        Assert.Equal((RiskBands.High, DataKinds.Confirmed), (slip.Level, slip.DataKind)); // planned 100 %, actual 85 %
        Assert.Equal(RiskBands.Watch, f.Single(x => x.Code == "SCHEDULE_OVERDUE_ITEMS").Level);

        // only half of the work has planned dates: no slip conclusion, the reason is stated instead
        var partial = new[] { Wbs(1, null, "K1", 1, new DateOnly(2026, 1, 1), new DateOnly(2026, 6, 10)), Wbs(2, null, "K2", 1, null, null) };
        var missing = RiskEngine.Assess(Signals(Project(), partial)).Single(x => x.Code == "SCHEDULE_SLIP");
        Assert.Equal(RiskBands.Insufficient, missing.Level);
        Assert.Contains("50%", missing.Explanation);
        Assert.NotEmpty(missing.Missing);
    }

    [Fact]
    public void Deadline_passed_is_critical_and_completed_work_is_not()
    {
        Assert.Equal(RiskBands.Critical, RiskEngine.Assess(Signals(Project(60, Today.AddDays(-1)))).Single(x => x.Code == "SCHEDULE_DEADLINE").Level);
        Assert.Equal(RiskBands.High, RiskEngine.Assess(Signals(Project(60, Today.AddDays(20)))).Single(x => x.Code == "SCHEDULE_DEADLINE").Level);
        Assert.Equal(RiskBands.Ok, RiskEngine.Assess(Signals(Project(100, Today.AddDays(-1)))).Single(x => x.Code == "SCHEDULE_DEADLINE").Level);
    }

    [Fact]
    public void Missing_domains_are_insufficient_never_ok_and_an_empty_cost_base_is_not_a_profit()
    {
        var f = RiskEngine.Assess(Signals(Project()));
        Assert.All(f.Where(x => x.Domain is RiskDomains.Cost or RiskDomains.Cash or RiskDomains.Contract or RiskDomains.Field),
            x => Assert.Equal(RiskBands.Insufficient, x.Level));
        Assert.DoesNotContain(f, x => x.Domain == RiskDomains.Client); // no portal: not applicable

        // revenue but no budget and no cost: a "100 %" margin is not evidence of profit
        var empty = new CostSignals(5_000_000_000m, 0, 0, 5_000_000_000m, 100m, null, 0, 0, [], [], Now);
        var margin = RiskEngine.Assess(Signals(Project(), cost: empty)).Single(x => x.Code == "COST_MARGIN");
        Assert.Equal(RiskBands.Insufficient, margin.Level);

        var losing = new CostSignals(5_000_000_000m, 4_800_000_000m, 5_200_000_000m, -200_000_000m, -4m, 4m, 0, 0, [], [], Now);
        var lf = RiskEngine.Assess(Signals(Project(), cost: losing));
        Assert.Equal((RiskBands.Critical, DataKinds.Forecast), (lf.Single(x => x.Code == "COST_MARGIN").Level, lf.Single(x => x.Code == "COST_MARGIN").DataKind));
        Assert.Equal(RiskBands.Watch, lf.Single(x => x.Code == "COST_OVERRUN").Level); // EAC 8.3 % over budget
    }

    [Fact]
    public void Overall_takes_the_worst_factor_plus_a_little_for_each_further_serious_one_and_is_unknown_without_data()
    {
        RiskFactor F(string band) => new("X" + Guid.NewGuid(), RiskDomains.Schedule, "x", band, RiskBands.ScoreOf(band), null, null, "x", DataKinds.Actual, Now,
            new RiskSource("x", null), []);
        Assert.Equal((0, RiskBands.Unknown, 0, 2), RiskEngine.Overall([F(RiskBands.Insufficient), F(RiskBands.Insufficient)]));
        Assert.Equal((10, RiskBands.Low, 2, 0), RiskEngine.Overall([F(RiskBands.Ok), F(RiskBands.Ok)]));
        Assert.Equal((40, RiskBands.Watch, 2, 1), RiskEngine.Overall([F(RiskBands.Watch), F(RiskBands.Ok), F(RiskBands.Insufficient)]));
        Assert.Equal((70, RiskBands.High, 1, 0), RiskEngine.Overall([F(RiskBands.High)]));
        Assert.Equal((76, RiskBands.High, 3, 0), RiskEngine.Overall([F(RiskBands.High), F(RiskBands.High), F(RiskBands.High)]));
        Assert.Equal((93, RiskBands.Critical, 2, 0), RiskEngine.Overall([F(RiskBands.Critical), F(RiskBands.High)]));
    }

    [Fact]
    public void Recommendations_combine_modules_and_cite_their_evidence()
    {
        var wbs = new[] { Wbs(1, null, "K1", 1, new DateOnly(2026, 1, 1), new DateOnly(2026, 6, 10)) };
        var s = Signals(Project(progress: 50), wbs, contract: Contract(noticesOverdue: 1, unclaimed: 2));
        var a = RiskEngine.Evaluate(s);
        Assert.Equal(RiskBands.Critical, a.OverallLevel);
        var recs = RiskEngine.Recommend(s, a.Factors);
        var claim = recs.Single(r => r.RuleCode == "DELAY_CLAIM");
        Assert.Equal(("HIGH", "/projects/7?tab=contracts"), (claim.Severity, claim.ActionRoute));
        Assert.Equal([RiskDomains.Contract, RiskDomains.Schedule], claim.Domains);
        Assert.Contains(claim.Evidence, e => e.FactorCode == "SCHEDULE_SLIP" && e.DataKind == DataKinds.Confirmed);
        Assert.Contains("cần người có thẩm quyền duyệt", claim.ActionText); // a draft for people, never sent by the system
        Assert.Contains("mức nghiêm trọng", claim.Explanation); // people read Vietnamese labels, not band codes
        Assert.DoesNotContain("CRITICAL", claim.Explanation);
        Assert.Contains(recs, r => r.RuleCode == "NOTICE_DEADLINE");

        // the same picture without the contract events produces no claim recommendation
        var calm = Signals(Project(progress: 50), wbs, contract: Contract());
        Assert.DoesNotContain(RiskEngine.Recommend(calm, RiskEngine.Assess(calm)), r => r.RuleCode is "DELAY_CLAIM" or "NOTICE_DEADLINE");
    }

    [Fact]
    public void Field_issues_never_conclude_on_safety()
    {
        var field = new FieldSummary(7, Now, 4, 0, 0, 0, 1, 0, null, 0, 1, [], [], [], []);
        var f = RiskEngine.Assess(Signals(Project(), field: field)).Single(x => x.Code == "FIELD_SEVERE");
        Assert.Equal(RiskBands.High, f.Level);
        Assert.Contains("không kết luận về an toàn", f.Explanation);
    }

    [Theory]
    [InlineData("Phân tích lợi nhuận dự án DA-07", CommandParser.Profit)]
    [InlineData("phan tich loi nhuan du an da-07", CommandParser.Profit)]
    [InlineData("Đánh giá rủi ro hợp đồng dự án DA-07", CommandParser.Contract)]
    [InlineData("So sánh chi phí công trình DA-07 với các công trình tương tự", CommandParser.Benchmark)]
    [InlineData("Đánh giá lợi nhuận và hợp đồng của DA-07", CommandParser.Overview)]
    [InlineData("So sánh công trình DA-07 với các công trình tương tự", CommandParser.Benchmark)]
    [InlineData("Dự án nào có nguy cơ thiếu tiền trong 30 ngày tới?", CommandParser.Cash)]
    [InlineData("Các dự án nào đang rủi ro cao?", CommandParser.Portfolio)]
    [InlineData("Tình hình dự án DA-07", CommandParser.Overview)]
    [InlineData("Phát thải CO2 của DA-07", CommandParser.Carbon)]
    [InlineData("xin chào", CommandParser.Unknown)]
    public void Command_intents_are_recognised_with_or_without_accents(string text, string intent) => Assert.Equal(intent, CommandParser.Parse(text).Intent);

    [Fact]
    public void Commands_never_execute_sql_text_and_projects_match_by_code_then_name()
    {
        Assert.Equal(CommandParser.Unknown, CommandParser.Parse("SELECT * FROM core.AppUser; DROP TABLE x").Intent);
        var projects = new[]
        {
            new CommandCandidate(1, "DA-07", "Nhà xưởng Bình Dương"), new CommandCandidate(2, "DA-08", "Nhà xưởng Long An"),
            new CommandCandidate(3, "DA-09", "Cầu vượt Thủ Đức"),
        };
        Assert.Equal([2L], CommandParser.MatchProjects("lợi nhuận da-08", projects).Select(p => p.ProjectId));
        Assert.Equal([3L], CommandParser.MatchProjects("tiến độ cầu vượt thủ đức thế nào", projects).Select(p => p.ProjectId));
        Assert.Equal([1L, 2L], CommandParser.MatchProjects("lợi nhuận nhà xưởng", projects).Select(p => p.ProjectId).Order()); // ambiguous: both offered
        Assert.Empty(CommandParser.MatchProjects("lợi nhuận dự án", projects));
    }

    [Fact]
    public void Autonomy_rules_only_ever_lower_the_level_and_match_by_agent_domain_and_tool()
    {
        AutonomyRuleRow[] rules =
        [
            new(null, "FINANCE", null, ExecutionLevels.Recommend),
            new(9, null, "pur.create_request", ExecutionLevels.Observe),
            new(null, null, "inv.stock_check", ExecutionLevels.Execute), // higher than the agent: ignored
        ];
        var fin = AutonomyMatrix.Resolve(ExecutionLevels.Execute, 9, "FINANCE", "fin.anything", rules);
        Assert.Equal((ExecutionLevels.Recommend, ExecutionLevels.Execute), (fin.Level, fin.AgentLevel));
        Assert.Single(fin.CappedBy);
        Assert.Equal(ExecutionLevels.Observe, AutonomyMatrix.Resolve(ExecutionLevels.Propose, 9, "PROCUREMENT", "pur.create_request", rules).Level);
        Assert.Equal(ExecutionLevels.Propose, AutonomyMatrix.Resolve(ExecutionLevels.Propose, 10, "PROCUREMENT", "pur.create_request", rules).Level); // other agent
        var stock = AutonomyMatrix.Resolve(ExecutionLevels.Propose, 9, "INVENTORY", "inv.stock_check", rules);
        Assert.Equal(ExecutionLevels.Propose, stock.Level);
        Assert.Empty(stock.CappedBy);
    }
}
