using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Conbase.Application.Abstractions;
using Conbase.Application.Ai;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Analytics.Semantic;

// ------------------------------------------------------------------ request / result
/// <param name="Kind">FORECAST · ANOMALY · VARIANCE · CROSS_MODULE</param>
/// <param name="Dimension">ANOMALY: TIME (monthly series) or an attribute (members compared with each other). VARIANCE: optional attribute to
/// break the change down by. CROSS_MODULE: the attribute rows are grouped by (default PROJECT).</param>
/// <param name="GroupBy">ANOMALY on an attribute: compare members only with their peers in the same group (e.g. supplier price per material).</param>
/// <param name="Months">History length in complete months (6–36) for FORECAST and ANOMALY over time.</param>
/// <param name="Horizon">FORECAST: months forecast, starting with the current month (1–12).</param>
/// <param name="PeriodA">VARIANCE: first period start (yyyy-MM); <paramref name="PeriodB"/> second; both <paramref name="PeriodMonths"/> long.</param>
/// <param name="Measures">CROSS_MODULE: measures from any module (default: the project health set).</param>
/// <param name="Explain">Also ask the tenant's AI for a narrative written ONLY from the computed facts (needs ai.assistant.use).</param>
public sealed record InsightRequest(string Kind, string? Measure = null, string? Dimension = null, string? GroupBy = null, int? Months = null,
    int? Horizon = null, string? PeriodA = null, string? PeriodB = null, int? PeriodMonths = null, IReadOnlyList<SemanticFilter>? Filters = null,
    IReadOnlyList<string>? Measures = null, bool Explain = false);

/// <param name="Kind">ACTUAL (complete month) · PARTIAL (current month, data to date) · FORECAST.</param>
/// <param name="Forecast">Fitted value on history (trend line) or the forecast; never presented as actual.</param>
public sealed record ForecastPoint(string Period, string Kind, decimal? Actual, decimal? Forecast, decimal? Low80, decimal? High80, decimal? Low95,
    decimal? High95);
public sealed record InsightForecast(IReadOnlyList<ForecastPoint> Points, string Method, string Trend, decimal? SlopePerMonth, decimal? RSquared,
    int UsedMonths, decimal? ForecastTotal, bool Reliable);
public sealed record AnomalyItem(string? GroupKey, string? GroupLabel, string? Key, string? Label, decimal Value, decimal Expected, decimal? DeviationPct,
    decimal? RobustZ, string Direction, string Severity);
public sealed record InsightAnomalies(string Mode, int Evaluated, int Groups, int SkippedGroups, IReadOnlyList<AnomalyItem> Items, string Method);
public sealed record VarianceItem(string? Key, string? Label, decimal? A, decimal? B, decimal? Delta, decimal? DeltaPct, decimal? SharePct);
public sealed record InsightVariance(string PeriodALabel, string PeriodBLabel, decimal? TotalA, decimal? TotalB, decimal? TotalDelta, decimal? TotalDeltaPct,
    bool Additive, IReadOnlyList<VarianceItem> Items, int OtherCount);
public sealed record CrossMeasure(string Code, string Name, string Unit, int Decimals);
public sealed record CrossRow(string? Key, string? Label, IReadOnlyList<decimal?> Values, string? Worst);
public sealed record InsightCross(string Dimension, string DimensionLabel, IReadOnlyList<CrossMeasure> Measures, IReadOnlyList<CrossRow> Rows,
    IReadOnlyList<decimal?> Totals, bool Truncated);
public sealed record InsightFinding(string Id, string Severity, string Text);
public sealed record InsightEvidence(string MeasureCode, string Name, decimal? Value, string Text);
/// <summary>Advisory only: the system never acts on it; a person with the right role decides (link opens the module).</summary>
public sealed record InsightRecommendation(string Id, string Code, string Severity, string? MemberKey, string? MemberLabel, string Title, string Detail,
    string Action, string? Link, IReadOnlyList<InsightEvidence> Evidence);
public sealed record NarrativePoint(string Text, IReadOnlyList<string> Facts);
public sealed record InsightNarrative(string Status, string? Message, string? Summary, IReadOnlyList<NarrativePoint> Points, string? Model);
public sealed record InsightResult(long? RunId, string Kind, string Status, string Title, DateTime RunAt, string? MeasureCode, string? MeasureName,
    string? Unit, int Decimals, InsightForecast? Forecast, InsightAnomalies? Anomalies, InsightVariance? Variance, InsightCross? Cross,
    IReadOnlyList<InsightFinding> Findings, IReadOnlyList<InsightRecommendation> Recommendations, string Summary, InsightNarrative? Narrative,
    IReadOnlyList<string> Warnings, IReadOnlyList<string> Denied, IReadOnlyList<LineageItem> Lineage);

public sealed record InsightRunInsert(long TenantId, long CompanyId, long UserId, string Kind, string? MeasureCode, string? DimensionCode, string RequestJson,
    string Status, int FindingCount, int AnomalyCount, int RecommendationCount, string Summary, string? NarrativeStatus, string? Narrative, string? Model,
    int TokensIn, int TokensOut, int DurationMs);
public sealed record InsightRunRow(long Id, string Kind, string? MeasureCode, string? DimensionCode, string RequestJson, string Status, int FindingCount,
    int AnomalyCount, int RecommendationCount, string? Summary, string? NarrativeStatus, string? Model, int DurationMs, DateTime CreatedAt);

public interface IStudioInsightRepository
{
    Task<long> InsertInsightRunAsync(InsightRunInsert r);
    Task<IReadOnlyList<InsightRunRow>> InsightRunsAsync(long tenantId, long userId, int take);
}

// ------------------------------------------------------------------ statistics (pure, unit tested)
public static class InsightMath
{
    private static readonly double[] T90 = [3.078, 1.886, 1.638, 1.533, 1.476, 1.440, 1.415, 1.397, 1.383, 1.372, 1.363, 1.356, 1.350, 1.345, 1.341,
        1.337, 1.333, 1.330, 1.328, 1.325, 1.323, 1.321, 1.319, 1.318, 1.316, 1.315, 1.314, 1.313, 1.311, 1.310];
    private static readonly double[] T975 = [12.706, 4.303, 3.182, 2.776, 2.571, 2.447, 2.365, 2.306, 2.262, 2.228, 2.201, 2.179, 2.160, 2.145, 2.131,
        2.120, 2.110, 2.101, 2.093, 2.086, 2.080, 2.074, 2.069, 2.064, 2.060, 2.056, 2.052, 2.048, 2.045, 2.042];
    /// <summary>Student t quantile for a two-sided 80 % or 95 % interval.</summary>
    public static double T(int df, bool p95) => df < 1 ? double.NaN : df <= 30 ? (p95 ? T975 : T90)[df - 1] : p95 ? 1.960 : 1.282;

    public sealed record Fit(int N, double Intercept, double Slope, double SlopeT, double RSquared, double StdErr, double XMean, double Sxx, bool Trend);

    /// <summary>
    /// Ordinary least squares of y on x. The trend is kept only when the slope is significant (|t| ≥ 2); otherwise the model is the mean level
    /// (a flat line) – a noisy series is not extrapolated as if it had a trend.
    /// </summary>
    public static Fit Linear(IReadOnlyList<(double X, double Y)> pts)
    {
        var n = pts.Count;
        if (n < 3) throw new ArgumentException("at least 3 points");
        double xm = pts.Average(p => p.X), ym = pts.Average(p => p.Y);
        double sxx = pts.Sum(p => (p.X - xm) * (p.X - xm)), sxy = pts.Sum(p => (p.X - xm) * (p.Y - ym)), syy = pts.Sum(p => (p.Y - ym) * (p.Y - ym));
        var slope = sxx == 0 ? 0 : sxy / sxx;
        var intercept = ym - slope * xm;
        var sse = pts.Sum(p => Math.Pow(p.Y - (intercept + slope * p.X), 2));
        var se = Math.Sqrt(sse / (n - 2));
        var seSlope = sxx == 0 ? double.PositiveInfinity : se / Math.Sqrt(sxx);
        var t = seSlope == 0 ? (slope == 0 ? 0 : double.PositiveInfinity) : slope / seSlope;
        var r2 = syy == 0 ? 0 : 1 - sse / syy;
        if (Math.Abs(t) >= 2) return new Fit(n, intercept, slope, t, r2, se, xm, sxx, true);
        // mean model: residual spread around the mean
        var seMean = Math.Sqrt(syy / (n - 1));
        return new Fit(n, ym, 0, t, r2, seMean, xm, sxx, false);
    }

    /// <summary>Point forecast and the half widths of the 80 % / 95 % prediction intervals at x.</summary>
    public static (double Y, double H80, double H95) Predict(Fit f, double x)
    {
        var y = f.Intercept + f.Slope * x;
        var factor = f.Trend ? Math.Sqrt(1 + 1.0 / f.N + (f.Sxx == 0 ? 0 : (x - f.XMean) * (x - f.XMean) / f.Sxx)) : Math.Sqrt(1 + 1.0 / f.N);
        var df = f.Trend ? f.N - 2 : f.N - 1;
        return (y, T(df, false) * f.StdErr * factor, T(df, true) * f.StdErr * factor);
    }

    public static double Median(IReadOnlyList<double> v)
    {
        var s = v.OrderBy(x => x).ToList();
        return s.Count == 0 ? double.NaN : s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
    }

    public sealed record Outlier(int Index, double Value, double Median, double? Z, double? DeviationPct, bool High);

    /// <summary>
    /// Robust outliers (Iglewicz–Hoaglin modified z-score on median / MAD, |z| ≥ 3.5). When more than half the values are equal (MAD = 0) a value is
    /// an outlier if it differs from the median by at least <paramref name="minRelative"/>. Needs at least 3 values (otherwise nothing is flagged).
    /// </summary>
    public static IReadOnlyList<Outlier> Outliers(IReadOnlyList<double> v, double zLimit = 3.5, double minRelative = 0.3)
    {
        if (v.Count < 3) return [];
        var med = Median(v);
        var mad = Median(v.Select(x => Math.Abs(x - med)).ToList());
        var list = new List<Outlier>();
        for (var i = 0; i < v.Count; i++)
        {
            var dev = med == 0 ? (double?)null : (v[i] - med) / Math.Abs(med) * 100;
            if (mad > 0)
            {
                var z = 0.6745 * (v[i] - med) / mad;
                if (Math.Abs(z) >= zLimit) list.Add(new Outlier(i, v[i], med, z, dev, v[i] > med));
            }
            else if (v[i] != med && (med == 0 || Math.Abs(v[i] - med) >= minRelative * Math.Abs(med)))
                list.Add(new Outlier(i, v[i], med, null, dev, v[i] > med));
        }
        return list;
    }
}

// ------------------------------------------------------------------ recommendation rules (pure, unit tested)
/// <summary>
/// Transparent rules over one member's cross-module values. Each rule names its evidence (the measure values it read) and an action for a person
/// to decide – nothing is executed, approved or paid by the system.
/// </summary>
public static class InsightRules
{
    public sealed record Rule(string Code, string Severity, string Title, string Detail, string Action, string? Link, IReadOnlyList<string> Evidence);

    public static IReadOnlyList<Rule> Evaluate(IReadOnlyDictionary<string, decimal?> v, Func<string, decimal?, string> fmt)
    {
        decimal? G(string c) => v.TryGetValue(c, out var x) ? x : null;
        bool Has(string c) => v.ContainsKey(c);
        var list = new List<Rule>();
        var budget = G("BUDGET_APPROVED");
        var committed = G("COST_COMMITTED");
        var actual = G("COST_ACTUAL");
        if (Has("BUDGET_APPROVED") && Has("COST_COMMITTED") && budget > 0 && committed > budget)
            list.Add(new("COMMITTED_OVER_BUDGET", "CRITICAL", "Chi phí cam kết vượt ngân sách",
                $"Cam kết {fmt("COST_COMMITTED", committed)} so với ngân sách được duyệt {fmt("BUDGET_APPROVED", budget)} (vượt {fmt("COST_COMMITTED", committed - budget)}).",
                "Rà soát các đơn hàng/hợp đồng chưa thực hiện và lập điều chỉnh ngân sách trình người có thẩm quyền phê duyệt.", "/budgets",
                ["COST_COMMITTED", "BUDGET_APPROVED"]));
        else if (Has("BUDGET_APPROVED") && Has("COST_COMMITTED") && budget > 0 && committed >= budget * 0.9m)
            list.Add(new("COMMITTED_NEAR_BUDGET", "WARNING", "Chi phí cam kết sắp chạm ngân sách",
                $"Cam kết {fmt("COST_COMMITTED", committed)} đã ≥ 90% ngân sách {fmt("BUDGET_APPROVED", budget)}.",
                "Kiểm soát các cam kết mới; dự trù phần việc còn lại trước khi đặt thêm hàng.", "/budgets", ["COST_COMMITTED", "BUDGET_APPROVED"]));
        if (Has("BUDGET_APPROVED") && Has("COST_ACTUAL") && budget > 0 && actual > budget)
            list.Add(new("ACTUAL_OVER_BUDGET", "CRITICAL", "Chi phí thực tế vượt ngân sách",
                $"Chi phí thực tế {fmt("COST_ACTUAL", actual)} vượt ngân sách {fmt("BUDGET_APPROVED", budget)}.",
                "Phân tích nguyên nhân vượt chi theo mã chi phí và báo cáo ban điều hành.", "/budgets", ["COST_ACTUAL", "BUDGET_APPROVED"]));
        if (Has("BUDGET_APPROVED") && (budget ?? 0) == 0 && ((committed ?? 0) > 0 || (actual ?? 0) > 0))
            list.Add(new("NO_BUDGET", "WARNING", "Có chi phí nhưng chưa có ngân sách được duyệt",
                $"Đã phát sinh chi phí ({fmt(committed > 0 ? "COST_COMMITTED" : "COST_ACTUAL", committed > 0 ? committed : actual)}) nhưng chưa có ngân sách được duyệt – không so sánh được.",
                "Lập và trình duyệt ngân sách để kiểm soát chi phí.", "/budgets",
                [.. new[] { "BUDGET_APPROVED", "COST_COMMITTED", "COST_ACTUAL" }.Where(Has)]));
        var revenue = G("REVENUE_RECOGNIZED");
        if (Has("REVENUE_RECOGNIZED") && Has("COST_ACTUAL") && revenue > 0 && actual > revenue)
            list.Add(new("NEGATIVE_MARGIN", "CRITICAL", "Chi phí thực tế lớn hơn doanh thu ghi nhận",
                $"Doanh thu ghi nhận {fmt("REVENUE_RECOGNIZED", revenue)}, chi phí thực tế {fmt("COST_ACTUAL", actual)} – lãi gộp âm.",
                "Rà soát nghiệm thu/thanh toán chưa ghi nhận doanh thu và chi phí phát sinh ngoài dự toán.", "/receivables",
                ["REVENUE_RECOGNIZED", "COST_ACTUAL"]));
        var recOver = G("RECEIVABLE_OVERDUE");
        var recOpen = G("RECEIVABLE_OPEN");
        if (recOver > 0)
            list.Add(new("RECEIVABLE_OVERDUE", recOpen > 0 && recOver >= recOpen * 0.5m ? "CRITICAL" : "WARNING", "Công nợ phải thu quá hạn",
                $"Phải thu quá hạn {fmt("RECEIVABLE_OVERDUE", recOver)}" + (recOpen > 0 ? $" trên tổng phải thu còn lại {fmt("RECEIVABLE_OPEN", recOpen)}." : "."),
                "Đôn đốc chủ đầu tư thanh toán, đối chiếu hồ sơ nghiệm thu/thanh toán còn thiếu.", "/receivables",
                [.. new[] { "RECEIVABLE_OVERDUE", "RECEIVABLE_OPEN" }.Where(Has)]));
        var payOver = G("PAYABLE_OVERDUE");
        if (payOver > 0)
            list.Add(new("PAYABLE_OVERDUE", "WARNING", "Công nợ phải trả quá hạn",
                $"Phải trả quá hạn {fmt("PAYABLE_OVERDUE", payOver)}.",
                "Lập kế hoạch thanh toán theo thứ tự ưu tiên hoặc làm rõ khoản đang tranh chấp; mọi lệnh chi vẫn qua phê duyệt.", "/payables",
                ["PAYABLE_OVERDUE"]));
        if (G("FIELD_ISSUE_OVERDUE") > 0)
            list.Add(new("FIELD_ISSUE_OVERDUE", "WARNING", "Vấn đề hiện trường quá hạn xử lý",
                $"{fmt("FIELD_ISSUE_OVERDUE", G("FIELD_ISSUE_OVERDUE"))} vấn đề quá hạn xử lý.",
                "Giao người chịu trách nhiệm và hạn xử lý mới cho từng vấn đề.", "/field-issues", ["FIELD_ISSUE_OVERDUE"]));
        if (G("WBS_OVERDUE_ITEMS") > 0)
            list.Add(new("SCHEDULE_DELAY", "WARNING", "Hạng mục chậm tiến độ",
                $"{fmt("WBS_OVERDUE_ITEMS", G("WBS_OVERDUE_ITEMS"))} hạng mục đã quá ngày kết thúc kế hoạch mà chưa hoàn thành.",
                "Cập nhật tiến độ thực tế và lập kế hoạch đẩy nhanh cho các hạng mục trên đường găng.", null, ["WBS_OVERDUE_ITEMS"]));
        if (G("INCIDENT_COUNT") > 0)
            list.Add(new("SAFETY_INCIDENT", "WARNING", "Có sự cố an toàn được ghi nhận",
                $"{fmt("INCIDENT_COUNT", G("INCIDENT_COUNT"))} sự cố trong phạm vi phân tích.",
                "Cán bộ an toàn có chuyên môn rà soát nguyên nhân và biện pháp phòng ngừa (hệ thống không tự đánh giá an toàn).", null, ["INCIDENT_COUNT"]));
        return list;
    }

    /// <summary>Measures the project health analysis reads by default (only those the user may see are used).</summary>
    public static readonly string[] HealthMeasures =
    [
        "BUDGET_APPROVED", "COST_COMMITTED", "COST_ACTUAL", "REVENUE_RECOGNIZED", "RECEIVABLE_OPEN", "RECEIVABLE_OVERDUE", "PAYABLE_OVERDUE",
        "FIELD_ISSUE_OVERDUE", "WBS_OVERDUE_ITEMS", "INCIDENT_COUNT",
    ];
}

// ------------------------------------------------------------------ service
/// <summary>
/// Advanced analytics on the semantic layer. Every number comes from semantic queries run with the CALLER's rights (sources, project scope,
/// sensitive fields checked at run time; origin INSIGHT or WIDGET in the query log); the statistics are computed by the server and stated with their
/// method. Forecasts are labelled as forecasts and never mixed with actuals; too little data is said, not filled in. Recommendations are rules
/// with their evidence and remain advice for a person. The optional AI narrative receives only these computed facts and every number it writes is
/// checked against them.
/// </summary>
public sealed partial class StudioInsightService(SemanticQueryService semantic, SemanticModelService model, IStudioInsightRepository repo,
    IAiRepository ai, ILlmClient llm, ISecretProtector secrets, IClock clock, ICurrentUser me, IAuthorizationService authz)
{
    public static readonly string[] Kinds = ["FORECAST", "ANOMALY", "VARIANCE", "CROSS_MODULE"];
    public const int MinFitMonths = 6, MaxItems = 100, HistorySize = 30, MaxFilters = 10;
    public const string UsageFeature = "STUDIO_INSIGHT", ToolName = "write_insight";
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private static readonly string[] Additive = ["SUM", "COUNT", "COUNT_DISTINCT"];

    public async Task<IReadOnlyList<InsightRunRow>> HistoryAsync()
    {
        await model.EnsureReaderAsync();
        return await repo.InsightRunsAsync(me.TenantId, me.UserId, HistorySize);
    }

    /// <summary>Analysis requested from the insight page: computed, optionally narrated, and logged in the user's history.</summary>
    public async Task<InsightResult> AnalyzeAsync(InsightRequest input, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var r = await ComputeAsync(input, "INSIGHT", ct);
        InsightNarrative? narrative = null;
        int tin = 0, tout = 0;
        if (input.Explain)
            (narrative, tin, tout) = await NarrateAsync(r, ct);
        var warnings = r.Warnings.ToList();
        if (narrative?.Status == "OK" && narrative.Message is { } m) warnings.Add(m);
        var request = JsonSerializer.Serialize(Normalize(input), AnalyticsService.Json);
        var id = await repo.InsertInsightRunAsync(new InsightRunInsert(me.TenantId, me.CompanyId, me.UserId, r.Kind, r.MeasureCode, Normalize(input).Dimension,
            request, r.Status, r.Findings.Count, r.Anomalies?.Items.Count ?? 0, r.Recommendations.Count, r.Summary, narrative?.Status,
            narrative?.Status == "OK" ? NarrativeText(narrative) : null, narrative?.Model, tin, tout, (int)sw.ElapsedMilliseconds));
        return r with { RunId = id, Narrative = narrative, Warnings = warnings };
    }

    private static string NarrativeText(InsightNarrative n) =>
        string.Join("\n", new[] { n.Summary }.Concat(n.Points.Select(p => "• " + p.Text)).Where(x => !string.IsNullOrEmpty(x)));

    internal static InsightRequest Normalize(InsightRequest r)
    {
        static string? U(string? x) => string.IsNullOrWhiteSpace(x) ? null : x.Trim().ToUpperInvariant();
        return r with
        {
            Kind = U(r.Kind) ?? "", Measure = U(r.Measure), Dimension = U(r.Dimension), GroupBy = U(r.GroupBy),
            PeriodA = string.IsNullOrWhiteSpace(r.PeriodA) ? null : r.PeriodA.Trim(), PeriodB = string.IsNullOrWhiteSpace(r.PeriodB) ? null : r.PeriodB.Trim(),
            Measures = r.Measures?.Select(x => (x ?? "").Trim().ToUpperInvariant()).Where(x => x.Length > 0).ToList(),
            Filters = r.Filters ?? [],
        };
    }

    /// <summary>Computes an analysis as the current user (also used by dashboard INSIGHT widgets with origin WIDGET). Nothing is stored.</summary>
    public async Task<InsightResult> ComputeAsync(InsightRequest input, string origin, CancellationToken ct = default)
    {
        await model.EnsureReaderAsync();
        var q = Normalize(input);
        if (!Kinds.Contains(q.Kind)) throw ValidationException.For("kind", "Loại phân tích không hợp lệ (FORECAST, ANOMALY, VARIANCE, CROSS_MODULE).");
        if (q.Filters!.Count > MaxFilters) throw ValidationException.For("filters", $"Tối đa {MaxFilters} điều kiện lọc.");
        var m = await model.LoadAsync();
        var time = m.Dimensions.First(d => d.DimensionType == "TIME" && d.IsActive);
        DimensionRow? Attr(string? code, string field, bool required)
        {
            if (code is null) return required ? throw ValidationException.For(field, "Chọn chiều phân tích.") : null;
            var d = m.Dimension(code) ?? throw ValidationException.For(field, $"Chiều '{code}' không có trong mô hình.");
            if (d.DimensionType == "TIME") throw ValidationException.For(field, "Chiều thời gian không dùng ở đây.");
            return d;
        }
        if (q.Kind != "CROSS_MODULE" && q.Filters.Any(f => (f.Dimension ?? "").Trim().ToUpperInvariant() == time.DimensionCode))
            throw ValidationException.For("filters", "Khoảng thời gian do phân tích quyết định (số tháng / kỳ so sánh) – không lọc thêm theo thời gian.");
        MeasureRow? measure = null;
        if (q.Kind != "CROSS_MODULE")
        {
            if (q.Measure is null) throw ValidationException.For("measure", "Chọn chỉ số cần phân tích.");
            measure = m.Measure(q.Measure) ?? throw ValidationException.For("measure", $"Chỉ số '{q.Measure}' không có trong mô hình.");
            if (measure.Status != "ACTIVE") throw ValidationException.For("measure", $"Chỉ số {measure.DisplayName} đã ngừng sử dụng.");
        }
        var months = q.Months ?? 12;
        if (months is < MinFitMonths or > 36) throw ValidationException.For("months", "Số tháng lịch sử từ 6 đến 36.");
        var ctx = new Ctx(m, time, measure, q, origin);
        return q.Kind switch
        {
            "FORECAST" => await ForecastAsync(ctx, months, q.Horizon ?? 3, ct),
            "ANOMALY" => q.Dimension == time.DimensionCode
                ? await TimeAnomalyAsync(ctx, months, ct)
                : await PeerAnomalyAsync(ctx, Attr(q.Dimension, "dimension", true)!, Attr(q.GroupBy, "groupBy", false), ct),
            "VARIANCE" => await VarianceAsync(ctx, Attr(q.Dimension, "dimension", false), ct),
            _ => await CrossAsync(ctx, Attr(q.Dimension ?? "PROJECT", "dimension", true)!, ct),
        };
    }

    private sealed record Ctx(SemanticModel Model, DimensionRow Time, MeasureRow? Measure, InsightRequest Q, string Origin);

    private static bool IsAdditive(SemanticModel m, MeasureRow x) => x.Kind == "BASE" && x.Aggregate is { } a && Additive.Contains(a);

    // ------------------------------------------------------------------ helpers
    private static DateOnly MonthOf(object? key) => key switch
    {
        DateTime d => new DateOnly(d.Year, d.Month, 1),
        DateOnly d => new DateOnly(d.Year, d.Month, 1),
        DateTimeOffset d => new DateOnly(d.Year, d.Month, 1),
        string s when DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) => new DateOnly(d.Year, d.Month, 1),
        _ => throw new InvalidOperationException("unexpected time key"),
    };
    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Ym(DateOnly d) => d.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    internal static string MonthLabel(DateOnly d) => d.ToString("MM/yyyy", CultureInfo.InvariantCulture);
    private static decimal? Dec(object? v) => v switch { null => null, decimal d => d, IConvertible c => c.ToDecimal(CultureInfo.InvariantCulture), _ => null };
    private static string? KeyText(object? k) => k switch
    {
        null => null,
        DateTime d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => k.ToString(),
    };

    internal static string Fmt(decimal? v, string unit, int decimals)
    {
        if (v is null) return "—";
        var d = unit == "PERCENT" ? Math.Clamp(decimals, 0, 2) : unit is "MONEY" or "COUNT" ? 0 : Math.Clamp(decimals, 0, 4);
        return Math.Round(v.Value, d, MidpointRounding.AwayFromZero).ToString("N" + d, Vi) + (unit == "PERCENT" ? " %" : "");
    }
    private static string Pct(decimal? v) => v is null ? "—" : Math.Round(v.Value, 1, MidpointRounding.AwayFromZero).ToString("N1", Vi) + " %";
    private static decimal R(double v, int decimals) => Math.Round((decimal)v, Math.Clamp(decimals, 0, 6), MidpointRounding.AwayFromZero);
    private static decimal? Rn(double? v, int decimals) => v is null || double.IsNaN(v.Value) || double.IsInfinity(v.Value) ? null : R(v.Value, decimals);

    private InsightResult Result(Ctx c, string status, string title, List<InsightFinding> findings, List<InsightRecommendation> recs, List<string> warnings,
        IReadOnlyList<LineageItem> lineage, InsightForecast? forecast = null, InsightAnomalies? anomalies = null, InsightVariance? variance = null,
        InsightCross? cross = null, IReadOnlyList<string>? denied = null)
    {
        var summary = string.Join(" ", findings.Select(f => f.Text));
        return new InsightResult(null, c.Q.Kind, status, title, clock.UtcNow, c.Measure?.MeasureCode, c.Measure?.DisplayName, c.Measure?.Unit,
            c.Measure?.DecimalPlaces ?? 0, forecast, anomalies, variance, cross, findings, recs, summary, null, warnings.Distinct().ToList(), denied ?? [], lineage);
    }

    /// <summary>Monthly series of the measure for [start, end) – months without rows are 0 for additive base measures, otherwise gaps.</summary>
    private async Task<(List<(DateOnly Month, decimal? Value)> Series, SemanticResult Raw)> SeriesAsync(Ctx c, DateOnly start, DateOnly end, CancellationToken ct)
    {
        var filters = new List<SemanticFilter>(c.Q.Filters!)
        {
            new(c.Time.DimensionCode, FilterOps.Gte, Iso(start)), new(c.Time.DimensionCode, FilterOps.Lt, Iso(end)),
        };
        var res = await semantic.RunAsync(new SemanticQuery([c.Measure!.MeasureCode], [new SemanticDimensionRef(c.Time.DimensionCode, DateBuckets.Month)],
            filters, null, 100, false), c.Origin, ct);
        var ki = res.Columns.ToList().FindIndex(x => x.Kind == "DIMENSION");
        var vi = res.Columns.ToList().FindIndex(x => x.Kind == "MEASURE");
        var map = new Dictionary<DateOnly, decimal?>();
        foreach (var row in res.Rows)
            if (row[ki] is not null) map[MonthOf(row[ki])] = Dec(row[vi]);
        var zero = IsAdditive(c.Model, c.Measure);
        var list = new List<(DateOnly, decimal?)>();
        for (var d = start; d < end; d = d.AddMonths(1))
            list.Add((d, map.TryGetValue(d, out var v) ? v ?? (zero ? 0 : null) : zero ? 0 : null));
        return (list, res);
    }

    // ------------------------------------------------------------------ forecast
    private async Task<InsightResult> ForecastAsync(Ctx c, int months, int horizon, CancellationToken ct)
    {
        if (horizon is < 1 or > 12) throw ValidationException.For("horizon", "Số tháng dự báo từ 1 đến 12.");
        var x = c.Measure!;
        var today = clock.Today;
        var current = new DateOnly(today.Year, today.Month, 1);
        var (series, raw) = await SeriesAsync(c, current.AddMonths(-months), current.AddMonths(1), ct);
        var history = series.Take(months).ToList();
        var partial = series[^1];
        var warnings = raw.Warnings.ToList();
        var findings = new List<InsightFinding>();
        var title = $"Dự báo {x.DisplayName}";
        int dec = x.DecimalPlaces;

        // data may start later than the window (new company / module): leading empty months are not “zero activity”
        var first = history.FindIndex(p => p.Value is { } v && v != 0);
        if (first > 0 && IsAdditive(c.Model, x))
        {
            warnings.Add($"Dữ liệu bắt đầu từ {MonthLabel(history[first].Month)} – {first} tháng trước đó không có chứng từ và không được dùng để dự báo.");
            history = history.Skip(first).ToList();
        }
        var used = history.Select((p, i) => (p, i)).Where(t => t.p.Value is not null).Select(t => (X: (double)t.i, Y: (double)t.p.Value!.Value)).ToList();
        var points = new List<ForecastPoint>();
        var title2 = title;
        if (first < 0 || used.Count < MinFitMonths)
        {
            points.AddRange(history.Select(p => new ForecastPoint(Ym(p.Month), "ACTUAL", p.Value, null, null, null, null, null)));
            points.Add(new ForecastPoint(Ym(partial.Month), "PARTIAL", partial.Value, null, null, null, null, null));
            findings.Add(new("F1", "INFO", $"Chỉ có {(first < 0 ? 0 : used.Count)} tháng có dữ liệu cho {x.DisplayName} (cần ít nhất {MinFitMonths} tháng) – chưa đủ để dự báo, không hiển thị số dự báo."));
            return Result(c, "INSUFFICIENT", title2, findings, [], warnings, raw.Lineage,
                forecast: new InsightForecast(points, "Không dự báo (thiếu dữ liệu)", "UNKNOWN", null, null, used.Count, null, false));
        }
        var fit = InsightMath.Linear(used);
        var nonNegative = x.Unit is "MONEY" or "COUNT" && used.All(p => p.Y >= 0);
        var clipped = false;
        decimal? Clip(double v) { if (nonNegative && v < 0) { clipped = true; return 0; } return R(v, dec); }
        for (var i = 0; i < history.Count; i++)
        {
            var (y, _, _) = InsightMath.Predict(fit, i);
            points.Add(new ForecastPoint(Ym(history[i].Month), "ACTUAL", history[i].Value, Clip(y), null, null, null, null));
        }
        decimal total = 0;
        var fcMonths = new List<DateOnly>();
        for (var h = 0; h < horizon; h++)
        {
            var month = current.AddMonths(h);
            var (y, h80, h95) = InsightMath.Predict(fit, history.Count + h);
            var fy = Clip(y)!.Value;
            total += fy;
            fcMonths.Add(month);
            points.Add(new ForecastPoint(Ym(month), h == 0 ? "PARTIAL" : "FORECAST", h == 0 ? partial.Value : null, fy, Clip(y - h80), R(y + h80, dec),
                Clip(y - h95), R(y + h95, dec)));
        }
        var mean = used.Average(p => p.Y);
        var max = history.Where(p => p.Value is not null).MaxBy(p => p.Value)!;
        var trend = !fit.Trend ? "FLAT" : fit.Slope > 0 ? "UP" : "DOWN";
        var reliable = fit.Trend ? fit.RSquared >= 0.3 : true;
        string F(double v) => Fmt(R(v, dec), x.Unit, dec);
        findings.Add(new("F1", "INFO", $"Lịch sử {used.Count} tháng ({MonthLabel(history[0].Month)}–{MonthLabel(history[^1].Month)}): trung bình {F(mean)}/tháng, cao nhất {Fmt(max.Value, x.Unit, dec)} ({MonthLabel(max.Month)})."));
        findings.Add(new("F2", trend == "FLAT" ? "INFO" : "WARNING", trend == "FLAT"
            ? "Không có xu hướng tăng/giảm rõ rệt – dự báo theo mức trung bình của lịch sử."
            : $"Xu hướng {(trend == "UP" ? "tăng" : "giảm")} khoảng {F(Math.Abs(fit.Slope))} mỗi tháng (R² = {fit.RSquared.ToString("N2", Vi)})."));
        findings.Add(new("F3", "INFO", $"DỰ BÁO (không phải số thực tế) {horizon} tháng {MonthLabel(fcMonths[0])}–{MonthLabel(fcMonths[^1])}: tổng {Fmt(total, x.Unit, dec)}; tháng {MonthLabel(fcMonths[0])} dự báo {Fmt(points.First(p => p.Period == Ym(fcMonths[0])).Forecast, x.Unit, dec)}, khoảng 80% từ {Fmt(points.First(p => p.Period == Ym(fcMonths[0])).Low80, x.Unit, dec)} đến {Fmt(points.First(p => p.Period == Ym(fcMonths[0])).High80, x.Unit, dec)}."));
        if (partial.Value is { } pv)
            findings.Add(new("F4", "INFO", $"Tháng {MonthLabel(partial.Month)} đến ngày {today:dd/MM} đã ghi nhận {Fmt(pv, x.Unit, dec)} (số thực tế, chưa đủ tháng)."));
        if (!reliable) warnings.Add("Xu hướng yếu (R² < 0,3): dự báo chỉ mang tính tham khảo.");
        if (used.Count < 12) warnings.Add($"Lịch sử ngắn ({used.Count} tháng): khoảng dự báo rộng, chưa phản ánh tính mùa vụ.");
        if (clipped) warnings.Add("Phần dự báo/khoảng dự báo âm được đưa về 0 (chỉ số không âm).");
        warnings.Add("Phương pháp: hồi quy tuyến tính theo tháng (giữ xu hướng khi |t| ≥ 2, nếu không dùng mức trung bình), khoảng dự báo 80% / 95% theo phân phối Student.");
        var method = fit.Trend ? "Hồi quy tuyến tính theo tháng" : "Mức trung bình (không có xu hướng rõ rệt)";
        return Result(c, "OK", title2, findings, [], warnings, raw.Lineage,
            forecast: new InsightForecast(points, method, trend, fit.Trend ? R(fit.Slope, dec) : null, R(fit.RSquared, 4), used.Count, total, reliable));
    }

    // ------------------------------------------------------------------ anomalies
    private async Task<InsightResult> TimeAnomalyAsync(Ctx c, int months, CancellationToken ct)
    {
        var x = c.Measure!;
        var today = clock.Today;
        var current = new DateOnly(today.Year, today.Month, 1);
        var (series, raw) = await SeriesAsync(c, current.AddMonths(-months), current, ct);
        var warnings = raw.Warnings.ToList();
        var first = series.FindIndex(p => p.Value is { } v && v != 0);
        if (first > 0 && IsAdditive(c.Model, x)) series = series.Skip(first).ToList();
        var pts = series.Where(p => p.Value is not null).ToList();
        var title = $"Bất thường theo tháng – {x.DisplayName}";
        var findings = new List<InsightFinding>();
        if (first < 0 || pts.Count < MinFitMonths)
        {
            findings.Add(new("F1", "INFO", $"Chỉ có {(first < 0 ? 0 : pts.Count)} tháng có dữ liệu (cần ít nhất {MinFitMonths}) – chưa đủ để xác định bất thường."));
            return Result(c, "INSUFFICIENT", title, findings, [], warnings, raw.Lineage,
                anomalies: new InsightAnomalies("TIME", pts.Count, 1, 1, [], Method()));
        }
        var outs = InsightMath.Outliers(pts.Select(p => (double)p.Value!.Value).ToList());
        var items = outs.Select(o => new AnomalyItem(null, null, Iso(pts[o.Index].Month), MonthLabel(pts[o.Index].Month), pts[o.Index].Value!.Value,
            R(o.Median, x.DecimalPlaces), Rn(o.DeviationPct, 1), Rn(o.Z, 2), o.High ? "HIGH" : "LOW", Severity(o))).ToList();
        var median = R(InsightMath.Median(pts.Select(p => (double)p.Value!.Value).ToList()), x.DecimalPlaces);
        findings.Add(new("F1", items.Count > 0 ? "WARNING" : "INFO", $"Đã xét {pts.Count} tháng ({MonthLabel(pts[0].Month)}–{MonthLabel(pts[^1].Month)}), trung vị {Fmt(median, x.Unit, x.DecimalPlaces)}/tháng: {(items.Count == 0 ? "không có tháng bất thường." : $"{items.Count} tháng bất thường.")}"));
        var n = 2;
        foreach (var a in items.Take(10))
            findings.Add(new($"F{n++}", a.Severity, $"Tháng {a.Label}: {Fmt(a.Value, x.Unit, x.DecimalPlaces)} – {(a.Direction == "HIGH" ? "cao" : "thấp")} hơn trung vị {Fmt(a.Expected, x.Unit, x.DecimalPlaces)}{(a.DeviationPct is { } d ? $" ({Pct(Math.Abs(d))})" : "")}."));
        var recs = items.Where(a => a.Direction == "HIGH").Take(5).Select((a, i) => new InsightRecommendation($"R{i + 1}", "ANOMALY_REVIEW", a.Severity, a.Key, a.Label,
            $"Kiểm tra số liệu tháng {a.Label}", $"{x.DisplayName} tháng {a.Label} là {Fmt(a.Value, x.Unit, x.DecimalPlaces)}, cao hơn nhiều so với mức thường gặp {Fmt(a.Expected, x.Unit, x.DecimalPlaces)}.",
            "Đối chiếu chứng từ phát sinh trong tháng (ghi trùng, ghi sai kỳ, khoản bất thường) trước khi dùng số liệu để ra quyết định.", null,
            [new InsightEvidence(x.MeasureCode, x.DisplayName, a.Value, Fmt(a.Value, x.Unit, x.DecimalPlaces))])).ToList();
        return Result(c, "OK", title, findings, recs, warnings, raw.Lineage, anomalies: new InsightAnomalies("TIME", pts.Count, 1, 0, items, Method()));
    }

    private static string Severity(InsightMath.Outlier o) =>
        (o.Z is { } z && Math.Abs(z) >= 5) || (o.DeviationPct is { } d && Math.Abs(d) >= 100) ? "CRITICAL" : "WARNING";
    private static string Method() =>
        "Điểm z hiệu chỉnh trên trung vị/MAD (Iglewicz–Hoaglin), bất thường khi |z| ≥ 3,5; khi đa số giá trị bằng nhau: lệch ≥ 30% so với trung vị. Cần ít nhất 3 giá trị để so sánh.";

    private async Task<InsightResult> PeerAnomalyAsync(Ctx c, DimensionRow dim, DimensionRow? group, CancellationToken ct)
    {
        var x = c.Measure!;
        if (group is not null && group.Id == dim.Id) throw ValidationException.For("groupBy", "Nhóm so sánh phải khác chiều phân tích.");
        var dims = new List<SemanticDimensionRef>();
        if (group is not null) dims.Add(new(group.DimensionCode));
        dims.Add(new(dim.DimensionCode));
        var res = await semantic.RunAsync(new SemanticQuery([x.MeasureCode], dims, c.Q.Filters, null, 2000, false), c.Origin, ct);
        var cols = res.Columns.ToList();
        int K(string code) => cols.FindIndex(cc => cc.Kind == "DIMENSION" && cc.Code == code);
        int L(string code) => cols.FindIndex(cc => cc.Kind == "LABEL" && cc.Code == code);
        var vi = cols.FindIndex(cc => cc.Kind == "MEASURE");
        string? Lab(object?[] row, string code) { var i = L(code); var k = KeyText(row[K(code)]); return i >= 0 ? row[i] as string ?? k : k; }
        var warnings = res.Warnings.ToList();
        if (res.Truncated) warnings.Add("Dữ liệu bị giới hạn số dòng – hãy lọc hẹp hơn để xét đủ.");
        var rows = res.Rows.Where(r => Dec(r[vi]) is not null).ToList();
        var groups = group is null ? [rows] : rows.GroupBy(r => KeyText(r[K(group.DimensionCode)])).Select(g => g.ToList()).ToList();
        var items = new List<AnomalyItem>();
        var skipped = 0;
        foreach (var g in groups)
        {
            if (g.Count < 3) { skipped++; continue; }
            var vals = g.Select(r => (double)Dec(r[vi])!.Value).ToList();
            foreach (var o in InsightMath.Outliers(vals))
            {
                var row = g[o.Index];
                items.Add(new AnomalyItem(group is null ? null : KeyText(row[K(group.DimensionCode)]), group is null ? null : Lab(row, group.DimensionCode),
                    KeyText(row[K(dim.DimensionCode)]), Lab(row, dim.DimensionCode), Dec(row[vi])!.Value, R(o.Median, x.DecimalPlaces), Rn(o.DeviationPct, 1),
                    Rn(o.Z, 2), o.High ? "HIGH" : "LOW", Severity(o)));
            }
        }
        items = items.OrderByDescending(a => a.Severity == "CRITICAL").ThenByDescending(a => Math.Abs(a.DeviationPct ?? 0)).Take(MaxItems).ToList();
        var title = $"Bất thường – {x.DisplayName} theo {dim.DisplayName.ToLowerInvariant()}" + (group is null ? "" : $" (so trong cùng {group.DisplayName.ToLowerInvariant()})");
        var findings = new List<InsightFinding>();
        var evaluatedGroups = groups.Count - skipped;
        if (evaluatedGroups == 0)
        {
            findings.Add(new("F1", "INFO", group is null
                ? $"Chỉ có {rows.Count} {dim.DisplayName.ToLowerInvariant()} có dữ liệu (cần ít nhất 3) – chưa đủ để so sánh."
                : $"Không nhóm {group.DisplayName.ToLowerInvariant()} nào có từ 3 {dim.DisplayName.ToLowerInvariant()} trở lên – chưa đủ để so sánh."));
            return Result(c, "INSUFFICIENT", title, findings, [], warnings, res.Lineage,
                anomalies: new InsightAnomalies(group is null ? "MEMBERS" : "PEERS", rows.Count, groups.Count, skipped, [], Method()));
        }
        findings.Add(new("F1", items.Count > 0 ? "WARNING" : "INFO",
            $"Đã so sánh {rows.Count} giá trị" + (group is null ? "" : $" trong {evaluatedGroups} nhóm {group.DisplayName.ToLowerInvariant()}") +
            $": {(items.Count == 0 ? "không phát hiện giá trị bất thường." : $"{items.Count} giá trị bất thường.")}"));
        if (skipped > 0) warnings.Add($"{skipped} nhóm có dưới 3 giá trị nên không so sánh được.");
        var n = 2;
        foreach (var a in items.Take(10))
            findings.Add(new($"F{n++}", a.Severity, $"{a.Label}{(a.GroupLabel is null ? "" : $" ({a.GroupLabel})")}: {Fmt(a.Value, x.Unit, x.DecimalPlaces)} – {(a.Direction == "HIGH" ? "cao" : "thấp")} hơn trung vị {Fmt(a.Expected, x.Unit, x.DecimalPlaces)}{(a.DeviationPct is { } d ? $" ({Pct(Math.Abs(d))})" : "")}."));
        var recs = items.Where(a => a.Direction == "HIGH").Take(5).Select((a, i) => new InsightRecommendation($"R{i + 1}", "ANOMALY_REVIEW", a.Severity, a.Key, a.Label,
            $"Kiểm tra {a.Label}{(a.GroupLabel is null ? "" : $" – {a.GroupLabel}")}",
            $"{x.DisplayName} {Fmt(a.Value, x.Unit, x.DecimalPlaces)} so với trung vị {Fmt(a.Expected, x.Unit, x.DecimalPlaces)} của nhóm so sánh.",
            dim.DimensionCode == "PARTNER" ? "Đối chiếu báo giá/đơn hàng của nhà cung cấp này với các nhà cung cấp khác trước lần đặt hàng tới; mọi thay đổi vẫn qua quy trình mua hàng."
                : "Đối chiếu chứng từ gốc để xác nhận số liệu trước khi dùng cho quyết định.", null,
            [new InsightEvidence(x.MeasureCode, x.DisplayName, a.Value, Fmt(a.Value, x.Unit, x.DecimalPlaces))])).ToList();
        return Result(c, "OK", title, findings, recs, warnings, res.Lineage,
            anomalies: new InsightAnomalies(group is null ? "MEMBERS" : "PEERS", rows.Count, groups.Count, skipped, items, Method()));
    }

    // ------------------------------------------------------------------ variance (why did it change?)
    private static DateOnly ParseMonth(string? s, string field) =>
        s is not null && DateOnly.TryParseExact(s + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : throw ValidationException.For(field, "Kỳ theo dạng yyyy-MM.");

    private async Task<InsightResult> VarianceAsync(Ctx c, DimensionRow? dim, CancellationToken ct)
    {
        var x = c.Measure!;
        var len = c.Q.PeriodMonths ?? 1;
        if (len is < 1 or > 12) throw ValidationException.For("periodMonths", "Độ dài kỳ từ 1 đến 12 tháng.");
        var today = clock.Today;
        var current = new DateOnly(today.Year, today.Month, 1);
        var b = c.Q.PeriodB is null ? current.AddMonths(-len) : ParseMonth(c.Q.PeriodB, "periodB");
        var a = c.Q.PeriodA is null ? b.AddMonths(-len) : ParseMonth(c.Q.PeriodA, "periodA");
        if (a.AddMonths(len) > b) throw ValidationException.For("periodA", "Kỳ trước phải kết thúc trước kỳ sau.");
        if (b > current) throw ValidationException.For("periodB", "Kỳ sau không được ở tương lai.");
        string Label(DateOnly s) => len == 1 ? MonthLabel(s) : $"{MonthLabel(s)}–{MonthLabel(s.AddMonths(len - 1))}";
        async Task<SemanticResult> Run(DateOnly s) => await semantic.RunAsync(new SemanticQuery([x.MeasureCode],
            dim is null ? [] : [new SemanticDimensionRef(dim.DimensionCode)],
            [.. c.Q.Filters!, new(c.Time.DimensionCode, FilterOps.Gte, Iso(s)), new(c.Time.DimensionCode, FilterOps.Lt, Iso(s.AddMonths(len)))], null, 2000, true), c.Origin, ct);
        var ra = await Run(a);
        var rb = await Run(b);
        var warnings = ra.Warnings.Concat(rb.Warnings).ToList();
        if (ra.Truncated || rb.Truncated) warnings.Add("Dữ liệu bị giới hạn số dòng – hãy lọc hẹp hơn.");
        decimal? Total(SemanticResult r)
        {
            var vi = r.Columns.ToList().FindIndex(cc => cc.Kind == "MEASURE");
            return dim is null ? (r.Rows.Count > 0 ? Dec(r.Rows[0][vi]) : null) : r.Totals is null ? null : Dec(r.Totals[vi]);
        }
        var ta = Total(ra) ?? (IsAdditive(c.Model, x) ? 0 : null);
        var tb = Total(rb) ?? (IsAdditive(c.Model, x) ? 0 : null);
        var additive = IsAdditive(c.Model, x);
        var td = ta is null || tb is null ? null : tb - ta;
        decimal? DPct(decimal? va, decimal? d) => va is null or 0 || d is null ? null : Math.Round(d.Value / Math.Abs(va.Value) * 100, 1);
        var items = new List<VarianceItem>();
        var other = 0;
        if (dim is not null)
        {
            Dictionary<string, (string? Label, decimal? V)> Map(SemanticResult r)
            {
                var cols = r.Columns.ToList();
                int k = cols.FindIndex(cc => cc.Kind == "DIMENSION"), l = cols.FindIndex(cc => cc.Kind == "LABEL"), v = cols.FindIndex(cc => cc.Kind == "MEASURE");
                return r.Rows.ToDictionary(row => KeyText(row[k]) ?? "\u0000", row => (l >= 0 ? row[l] as string ?? KeyText(row[k]) : KeyText(row[k]), Dec(row[v])));
            }
            var ma = Map(ra);
            var mb = Map(rb);
            var all = ma.Keys.Union(mb.Keys).Select(key =>
            {
                var va = ma.TryGetValue(key, out var p) ? p.V : additive ? 0 : null;
                var vb = mb.TryGetValue(key, out var q2) ? q2.V : additive ? 0 : null;
                var d = va is null || vb is null ? null : vb - va;
                var label = (mb.TryGetValue(key, out var lb) ? lb.Label : null) ?? (ma.TryGetValue(key, out var la) ? la.Label : null);
                return new VarianceItem(key == "\u0000" ? null : key, key == "\u0000" ? "(Trống)" : label, va, vb, d, DPct(va, d),
                    additive && td is not null and not 0 && d is not null ? Math.Round(d.Value / td.Value * 100, 1) : null);
            }).OrderByDescending(i => Math.Abs(i.Delta ?? 0)).ToList();
            items = all.Take(MaxItems).ToList();
            other = Math.Max(0, all.Count - MaxItems);
        }
        var title = $"Biến động {x.DisplayName}: {Label(a)} → {Label(b)}" + (dim is null ? "" : $" theo {dim.DisplayName.ToLowerInvariant()}");
        var findings = new List<InsightFinding>();
        string F(decimal? v) => Fmt(v, x.Unit, x.DecimalPlaces);
        findings.Add(new("F1", "INFO", td is null
            ? $"{x.DisplayName}: kỳ {Label(a)} {F(ta)}, kỳ {Label(b)} {F(tb)} – không tính được chênh lệch."
            : $"{x.DisplayName} {(td > 0 ? "tăng" : td < 0 ? "giảm" : "không đổi")}: {F(ta)} ({Label(a)}) → {F(tb)} ({Label(b)}), chênh lệch {F(td)}{(DPct(ta, td) is { } p ? $" ({Pct(p)})" : "")}."));
        if (dim is not null && td is not null and not 0 && items.Count > 0)
        {
            var same = items.Where(i => i.Delta is { } d && Math.Sign(d) == Math.Sign(td.Value)).Take(3).ToList();
            if (same.Count > 0)
                findings.Add(new("F2", "INFO", $"Đóng góp chính: " + string.Join("; ", same.Select(i => $"{i.Label} {F(i.Delta)}{(i.SharePct is { } s ? $" ({Pct(s)} tổng chênh lệch)" : "")}")) + "."));
            var newOnes = items.Count(i => (i.A ?? 0) == 0 && (i.B ?? 0) != 0);
            var gone = items.Count(i => (i.A ?? 0) != 0 && (i.B ?? 0) == 0);
            if (newOnes + gone > 0)
                findings.Add(new("F3", "INFO", $"{newOnes} {dim.DisplayName.ToLowerInvariant()} mới phát sinh trong kỳ {Label(b)}, {gone} không còn phát sinh."));
            var opposite = items.Where(i => i.Delta is { } d && Math.Sign(d) == -Math.Sign(td.Value)).Take(1).ToList();
            if (opposite.Count > 0)
                findings.Add(new("F4", "INFO", $"Ngược chiều lớn nhất: {opposite[0].Label} {F(opposite[0].Delta)}."));
        }
        else if (dim is not null && items.Count == 0)
            findings.Add(new("F2", "INFO", "Không có dữ liệu trong cả hai kỳ."));
        if (!additive && dim is not null) warnings.Add("Chỉ số không cộng dồn được (tỷ lệ/trung bình): không tính tỷ trọng đóng góp vào tổng chênh lệch.");
        var lineage = ra.Lineage;
        return Result(c, "OK", title, findings, [], warnings, lineage,
            variance: new InsightVariance(Label(a), Label(b), ta, tb, td, DPct(ta, td), additive, items, other));
    }

    // ------------------------------------------------------------------ cross-module + recommendations
    private async Task<InsightResult> CrossAsync(Ctx c, DimensionRow dim, CancellationToken ct)
    {
        var codes = c.Q.Measures is { Count: > 0 } ? c.Q.Measures.Distinct().ToList() : InsightRules.HealthMeasures.ToList();
        if (codes.Count > SemanticPlanner.MaxMeasures) throw ValidationException.For("measures", $"Tối đa {SemanticPlanner.MaxMeasures} chỉ số.");
        var denied = new List<string>();
        var warnings = new List<string>();
        var usable = new List<MeasureRow>();
        foreach (var code in codes)
        {
            var mr = c.Model.Measure(code) ?? throw ValidationException.For("measures", $"Chỉ số '{code}' không có trong mô hình.");
            if (mr.Status != "ACTIVE") { warnings.Add($"Chỉ số {mr.DisplayName} đã ngừng sử dụng – bỏ qua."); continue; }
            try { await semantic.ValidateAsync(new SemanticQuery([code], [new SemanticDimensionRef(dim.DimensionCode)])); usable.Add(mr); }
            catch (ForbiddenException) { denied.Add(mr.DisplayName); }
            catch (ValidationException) { warnings.Add($"{mr.DisplayName} không phân tích được theo {dim.DisplayName.ToLowerInvariant()} – bỏ qua."); }
        }
        if (denied.Count > 0) warnings.Add($"Không có quyền xem: {string.Join(", ", denied)} – phân tích không gồm các chỉ số này.");
        var title = $"Phân tích liên phân hệ theo {dim.DisplayName.ToLowerInvariant()}";
        if (usable.Count == 0)
            return Result(c, "INSUFFICIENT", title, [new("F1", "INFO", "Không có chỉ số nào bạn được xem để phân tích.")], [], warnings, [], denied: denied);
        var res = await semantic.RunAsync(new SemanticQuery(usable.Select(u => u.MeasureCode).ToList(), [new SemanticDimensionRef(dim.DimensionCode)],
            c.Q.Filters, null, 500, true), c.Origin, ct);
        warnings.AddRange(res.Warnings);
        var cols = res.Columns.ToList();
        int k = cols.FindIndex(cc => cc.Kind == "DIMENSION"), l = cols.FindIndex(cc => cc.Kind == "LABEL");
        var idx = usable.Select(u => cols.FindIndex(cc => cc.Kind == "MEASURE" && cc.Code == u.MeasureCode)).ToList();
        string Fm(string code, decimal? v) { var mm = usable.FirstOrDefault(u => u.MeasureCode == code); return mm is null ? Fmt(v, "NUMBER", 2) : Fmt(v, mm.Unit, mm.DecimalPlaces); }
        var recs = new List<InsightRecommendation>();
        var ruleTitles = new Dictionary<string, string>();
        var rows = new List<CrossRow>();
        foreach (var row in res.Rows)
        {
            var key = KeyText(row[k]);
            var label = l >= 0 ? row[l] as string ?? key : key;
            var values = idx.Select(i => Dec(row[i])).ToList();
            var dict = usable.Select((u, i) => (u.MeasureCode, values[i])).ToDictionary(t => t.MeasureCode, t => t.Item2);
            var rules = InsightRules.Evaluate(dict, Fm);
            foreach (var r in rules) ruleTitles[r.Code] = r.Title;
            foreach (var r in rules)
                recs.Add(new InsightRecommendation("", r.Code, r.Severity, key, label ?? "(Trống)", $"{label ?? "(Trống)"}: {r.Title}", r.Detail, r.Action, r.Link,
                    r.Evidence.Select(e => { var mm = usable.First(u => u.MeasureCode == e); return new InsightEvidence(e, mm.DisplayName, dict[e], Fm(e, dict[e])); }).ToList()));
            rows.Add(new CrossRow(key, label, values, rules.OrderBy(r => r.Severity == "CRITICAL" ? 0 : 1).FirstOrDefault()?.Severity));
        }
        recs = recs.OrderBy(r => r.Severity == "CRITICAL" ? 0 : 1).ThenBy(r => r.Code).Take(MaxItems).Select((r, i) => r with { Id = $"R{i + 1}" }).ToList();
        var findings = new List<InsightFinding>
        {
            new("F1", recs.Any(r => r.Severity == "CRITICAL") ? "CRITICAL" : recs.Count > 0 ? "WARNING" : "INFO",
                $"Đã phân tích {rows.Count} {dim.DisplayName.ToLowerInvariant()} trên {usable.Count} chỉ số từ {usable.Select(u => u.DataSourceId ?? -u.Id).Distinct().Count()} nguồn dữ liệu: " +
                (recs.Count == 0 ? "không có dấu hiệu cần xử lý theo các quy tắc." : $"{rows.Count(r => r.Worst is not null)} {dim.DisplayName.ToLowerInvariant()} có {recs.Count} khuyến nghị ({recs.Count(r => r.Severity == "CRITICAL")} nghiêm trọng).")),
        };
        var n = 2;
        foreach (var g in recs.GroupBy(r => r.Code).OrderBy(g => g.First().Severity == "CRITICAL" ? 0 : 1).Take(6))
            findings.Add(new($"F{n++}", g.First().Severity, $"{ruleTitles[g.Key]}: {g.Count()} ({string.Join(", ", g.Take(3).Select(r => r.MemberLabel))}{(g.Count() > 3 ? ", …" : "")})."));
        var totals = res.Totals is null ? usable.Select(_ => (decimal?)null).ToList() : idx.Select(i => Dec(res.Totals[i])).ToList();
        warnings.Add("Khuyến nghị được tạo bằng quy tắc minh bạch trên số liệu bạn được xem; hệ thống không tự thực hiện, phê duyệt hay thanh toán.");
        return Result(c, "OK", title, findings, recs, warnings, res.Lineage,
            cross: new InsightCross(dim.DimensionCode, dim.DisplayName, usable.Select(u => new CrossMeasure(u.MeasureCode, u.DisplayName, u.Unit, u.DecimalPlaces)).ToList(),
                rows.OrderBy(r => r.Worst == "CRITICAL" ? 0 : r.Worst == "WARNING" ? 1 : 2).ThenBy(r => r.Label).ToList(), totals, res.Truncated),
            denied: denied);
    }

    // ------------------------------------------------------------------ AI narrative (facts only)
    private async Task<(InsightNarrative, int, int)> NarrateAsync(InsightResult r, CancellationToken ct)
    {
        static InsightNarrative Stop(string status, string message, string? model = null) => new(status, message, null, [], model);
        if (!await authz.HasPermissionAsync(Permissions.Ai.Use)) return (Stop("NO_PERMISSION", "Bạn chưa được cấp quyền dùng trợ lý AI – xem phần tóm tắt tự động bên dưới."), 0, 0);
        if (r.Findings.Count == 0) return (Stop("EMPTY", "Không có dữ kiện để AI diễn giải."), 0, 0);
        if (await ai.ActiveProviderAsync(me.TenantId) is not { } provider)
            return (Stop("NO_PROVIDER", "Doanh nghiệp chưa cấu hình nhà cung cấp AI – xem phần tóm tắt tự động."), 0, 0);
        var period = AiAdminService.Period(clock);
        var budget = await ai.EnsureBudgetAsync(me.TenantId, period);
        if (budget is null || AiAdminService.Exhausted(budget))
            return (Stop("BUDGET", budget is null ? "Chưa thiết lập ngân sách AI của doanh nghiệp." : "Đã dùng hết ngân sách AI của tháng.", provider.DefaultModel), 0, 0);
        var facts = new Dictionary<string, string>();
        foreach (var f in r.Findings) facts[f.Id] = f.Text;
        foreach (var x in r.Recommendations.Take(20)) facts[x.Id] = $"{x.Title}. {x.Detail} Gợi ý: {x.Action}";
        var user = new StringBuilder($"Phân tích: {r.Title}\nDữ kiện (do hệ thống tính từ số liệu người dùng được xem):\n");
        foreach (var (id, text) in facts) user.Append(id).Append(": ").Append(text).Append('\n');
        if (r.Warnings.Count > 0) user.Append("Lưu ý: ").Append(string.Join(" ", r.Warnings.Take(6))).Append('\n');
        var system = """
            Bạn là chuyên viên phân tích quản trị của doanh nghiệp xây dựng. Viết diễn giải ngắn bằng tiếng Việt CHỈ từ các dữ kiện được cung cấp.
            Quy tắc bắt buộc: không thêm số liệu nào không có trong dữ kiện; chép nguyên văn con số từ dữ kiện; mỗi ý phải ghi mã dữ kiện làm căn cứ;
            số dự báo phải gọi là dự báo, không trình bày như số thực tế; nếu dữ kiện nói thiếu dữ liệu thì nói rõ là thiếu; chỉ gợi ý hành động cho
            người có thẩm quyền quyết định, không khẳng định đã/ sẽ tự thực hiện, phê duyệt, thanh toán hay đánh giá an toàn. Trả lời bằng công cụ write_insight.
            """;
        var schema = JsonDocument.Parse("""
            {"type":"object","properties":{
              "summary":{"type":"string","description":"2-3 câu tóm tắt, chỉ dùng số có trong dữ kiện"},
              "points":{"type":"array","maxItems":6,"items":{"type":"object","properties":{
                 "text":{"type":"string"},"facts":{"type":"array","items":{"type":"string"},"description":"mã dữ kiện (F1, R2…) làm căn cứ"}},
                 "required":["text","facts"]}}},
             "required":["summary","points"]}
            """).RootElement;
        LlmResponse resp;
        try
        {
            resp = await llm.CompleteAsync(AiAdminService.Endpoint(provider, secrets),
                new LlmRequest(provider.DefaultModel, system, [new LlmMessage("user", user.ToString())],
                    [new LlmTool(ToolName, "Trả về diễn giải dựa trên dữ kiện. Đây là cách DUY NHẤT để trả lời.", schema)], 1500), ct);
        }
        catch (LlmException ex) { return (Stop("ERROR", "Nhà cung cấp AI không phản hồi (" + ex.Message + ").", provider.DefaultModel), 0, 0); }
        await ai.AddUsageAsync(me.TenantId, period, provider.Id, me.UserId, provider.DefaultModel, UsageFeature, resp.TokensIn, resp.TokensOut,
            AiAdminService.Cost(provider, resp.TokensIn, resp.TokensOut));
        if (resp.StopReason == "refusal") return (Stop("REFUSED", "Mô hình AI từ chối yêu cầu này.", provider.DefaultModel), resp.TokensIn, resp.TokensOut);
        var call = resp.ToolCalls.FirstOrDefault(t => t.Name == ToolName);
        AiInsightAnswer? answer = null;
        try { if (call is not null) answer = JsonSerializer.Deserialize<AiInsightAnswer>(call.ArgumentsJson, AnalyticsService.Json); }
        catch (JsonException) { answer = null; }
        if (answer is null) return (Stop("ERROR", "AI không trả về diễn giải đúng định dạng.", provider.DefaultModel), resp.TokensIn, resp.TokensOut);
        var (narrative, dropped) = Ground(answer, facts);
        var message = dropped > 0 ? $"Đã bỏ {dropped} ý của AI có số liệu hoặc căn cứ không khớp với dữ kiện." : null;
        if (narrative.Summary is null && narrative.Points.Count == 0)
            return (new InsightNarrative("EMPTY", message ?? "AI không đưa ra được diễn giải kiểm chứng được.", null, [], provider.DefaultModel), resp.TokensIn, resp.TokensOut);
        return (narrative with { Message = message, Model = provider.DefaultModel }, resp.TokensIn, resp.TokensOut);
    }

    public sealed record AiInsightPoint(string? Text, List<string>? Facts);
    public sealed record AiInsightAnswer(string? Summary, List<AiInsightPoint>? Points);

    /// <summary>
    /// Keeps only what the facts support: a point must cite existing facts and every number it writes must appear in THOSE facts; the summary's
    /// numbers must appear in some fact. Everything else is dropped (counted for the user).
    /// </summary>
    public static (InsightNarrative Narrative, int Dropped) Ground(AiInsightAnswer a, IReadOnlyDictionary<string, string> facts)
    {
        var dropped = 0;
        var tmp = new List<string>();
        var all = string.Join(" ", facts.Values);
        var summary = StudioAiService.CleanExplanation(a.Summary, all, tmp);
        if (tmp.Count > 0) dropped++;
        var points = new List<NarrativePoint>();
        foreach (var p in (a.Points ?? []).Take(6))
        {
            var text = (p.Text ?? "").Trim();
            var cited = (p.Facts ?? []).Select(x => (x ?? "").Trim().ToUpperInvariant()).Where(facts.ContainsKey).Distinct().ToList();
            if (text.Length == 0) continue;
            if (cited.Count == 0) { dropped++; continue; }
            var w = new List<string>();
            var clean = StudioAiService.CleanExplanation(text, string.Join(" ", cited.Select(x => facts[x])), w);
            if (w.Count > 0 || clean is null) { dropped++; continue; }
            points.Add(new NarrativePoint(clean.Length > 600 ? clean[..600] : clean, cited));
        }
        return (new InsightNarrative("OK", null, summary, points, null), dropped);
    }
}
