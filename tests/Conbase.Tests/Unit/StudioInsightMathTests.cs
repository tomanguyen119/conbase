using Conbase.Application.Analytics.Semantic;

namespace Conbase.Tests.Unit;

/// <summary>Report Studio phase 7: the statistics, the recommendation rules and the grounding of the AI narrative (pure functions).</summary>
public class StudioInsightMathTests
{
    [Fact]
    public void A_perfect_trend_is_kept_and_extrapolated_with_zero_width_intervals()
    {
        var pts = Enumerable.Range(0, 8).Select(i => ((double)i, 10.0 + 10 * i)).ToList();
        var fit = InsightMath.Linear(pts);
        Assert.True(fit.Trend);
        Assert.Equal(10, fit.Slope, 6);
        Assert.Equal(1, fit.RSquared, 6);
        var (y, h80, h95) = InsightMath.Predict(fit, 8);
        Assert.Equal(90, y, 6);
        Assert.Equal(0, h80, 6);
        Assert.Equal(0, h95, 6);
    }

    [Fact]
    public void A_noisy_trend_has_widening_intervals_and_95_is_wider_than_80()
    {
        double[] ys = [10, 14, 19, 18, 26, 27, 33, 31, 39, 42];
        var fit = InsightMath.Linear(ys.Select((y, i) => ((double)i, y)).ToList());
        Assert.True(fit.Trend);
        Assert.InRange(fit.Slope, 3, 4);
        var near = InsightMath.Predict(fit, 10);
        var far = InsightMath.Predict(fit, 14);
        Assert.True(near.H95 > near.H80 && near.H80 > 0);
        Assert.True(far.H80 > near.H80, "uncertainty grows with the distance from the data");
        // t quantiles: df = 8
        Assert.Equal(1.397, InsightMath.T(8, false));
        Assert.Equal(2.306, InsightMath.T(8, true));
        Assert.Equal(1.960, InsightMath.T(200, true));
    }

    [Fact]
    public void Noise_without_a_significant_slope_is_forecast_as_its_mean_not_extrapolated()
    {
        double[] ys = [50, 70, 40, 65, 45, 60, 55, 48];
        var fit = InsightMath.Linear(ys.Select((y, i) => ((double)i, y)).ToList());
        Assert.False(fit.Trend);
        Assert.Equal(0, fit.Slope);
        Assert.Equal(ys.Average(), InsightMath.Predict(fit, 20).Y, 6);
        Assert.True(InsightMath.Predict(fit, 20).H80 > 0);
    }

    [Fact]
    public void Robust_outliers_flag_the_spike_and_handle_equal_values()
    {
        var o = InsightMath.Outliers([100, 102, 98, 150]);
        var spike = Assert.Single(o);
        Assert.Equal(3, spike.Index);
        Assert.True(spike.High);
        Assert.Equal(101, spike.Median, 6);
        Assert.InRange(spike.Z!.Value, 16, 17);                         // 0.6745 × 49 / 2
        Assert.Equal(48.5, spike.DeviationPct!.Value, 1);

        // MAD = 0 (most values equal): a 30 % deviation is enough, a small one is not
        var flat = InsightMath.Outliers([10, 10, 10, 10, 14, 10.5]);
        Assert.Equal([4], flat.Select(x => x.Index));
        Assert.Null(flat[0].Z);
        Assert.Empty(InsightMath.Outliers([1, 1000]));                  // fewer than 3 values: nothing to compare with
        Assert.Empty(InsightMath.Outliers([10, 11, 12, 13, 14]));
    }

    private static string Fmt(string code, decimal? v) => v?.ToString("N0") ?? "—";

    [Fact]
    public void Rules_name_their_evidence_and_never_fire_without_the_measures()
    {
        var over = InsightRules.Evaluate(new Dictionary<string, decimal?> { ["BUDGET_APPROVED"] = 80, ["COST_COMMITTED"] = 86, ["COST_ACTUAL"] = 10 }, Fmt);
        var r = Assert.Single(over);
        Assert.Equal(("COMMITTED_OVER_BUDGET", "CRITICAL"), (r.Code, r.Severity));
        Assert.Equal(["COST_COMMITTED", "BUDGET_APPROVED"], r.Evidence);
        Assert.Contains("phê duyệt", r.Action);                         // a person decides

        var near = InsightRules.Evaluate(new Dictionary<string, decimal?> { ["BUDGET_APPROVED"] = 100, ["COST_COMMITTED"] = 92 }, Fmt);
        Assert.Equal("COMMITTED_NEAR_BUDGET", Assert.Single(near).Code);
        var none = InsightRules.Evaluate(new Dictionary<string, decimal?> { ["BUDGET_APPROVED"] = 0, ["COST_COMMITTED"] = 5 }, Fmt);
        Assert.Equal("NO_BUDGET", Assert.Single(none).Code);
        // without the budget measure (e.g. not visible to the user) no budget rule can fire
        Assert.Empty(InsightRules.Evaluate(new Dictionary<string, decimal?> { ["COST_COMMITTED"] = 5 }, Fmt));

        var finance = InsightRules.Evaluate(new Dictionary<string, decimal?>
        {
            ["REVENUE_RECOGNIZED"] = 100, ["COST_ACTUAL"] = 120, ["RECEIVABLE_OPEN"] = 50, ["RECEIVABLE_OVERDUE"] = 30, ["PAYABLE_OVERDUE"] = 0,
            ["INCIDENT_COUNT"] = 1,
        }, Fmt);
        Assert.Equal(["NEGATIVE_MARGIN", "RECEIVABLE_OVERDUE", "SAFETY_INCIDENT"], finance.Select(x => x.Code));
        Assert.Equal("CRITICAL", finance.Single(x => x.Code == "RECEIVABLE_OVERDUE").Severity);  // 30 of 50 overdue
        Assert.Contains("có chuyên môn", finance.Single(x => x.Code == "SAFETY_INCIDENT").Action);
    }

    [Fact]
    public void The_ai_narrative_keeps_only_points_backed_by_the_cited_facts()
    {
        var facts = new Dictionary<string, string>
        {
            ["F1"] = "Giá trị đơn mua tăng: 70.000.000 (10/2026) → 80.000.000 (11/2026), chênh lệch 10.000.000 (14,3 %).",
            ["R1"] = "Dự án A: Chi phí cam kết vượt ngân sách. Cam kết 86.000.000 so với ngân sách 80.000.000.",
        };
        var answer = new StudioInsightService.AiInsightAnswer("Giá trị đơn mua tăng 10.000.000 so với tháng trước. Dự kiến tháng sau đạt 95.000.000.",
        [
            new("Mức tăng 10.000.000 (14,3 %) cần được theo dõi.", ["F1"]),
            new("Dự án A vượt ngân sách 6.000.000.", ["R1"]),            // 6.000.000 is not in R1 → dropped
            new("Cam kết 86.000.000 cao hơn ngân sách.", ["X9"]),          // no existing fact cited → dropped
            new("Cam kết 86.000.000 cao hơn ngân sách 80.000.000.", ["F1"]), // number not in the cited fact → dropped
        ]);
        var (n, dropped) = StudioInsightService.Ground(answer, facts);
        Assert.Equal("Giá trị đơn mua tăng 10.000.000 so với tháng trước.", n.Summary);   // the invented 95.000.000 sentence is gone
        var p = Assert.Single(n.Points);
        Assert.Equal(["F1"], p.Facts);
        Assert.Equal(4, dropped);
    }
}
