using Conbase.Application.Benchmark;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>S6 – the pure benchmark engine: honest exclusions, formulas, bands and statistics identical to SQL Server PERCENTILE_CONT.</summary>
public class BenchmarkEngineTests
{
    private static readonly DateOnly AsOf = new(2026, 12, 14);

    private static DefinitionDto Def(string code, string group = "COST", bool area = false, bool completed = false, string dir = "LOWER_BETTER",
        string subject = "PROJECT") =>
        new(code, group, subject, code, "d", "f", "u", "s", "p", "c", dir, area, completed, 3, null, 0);

    private static ProjectFacts Facts(decimal? gfa = 2_000m, string status = "COMPLETED", string? type = "CIVIL", bool excluded = false) =>
        new(1, status, type, gfa, "SOUTH", "EPC", new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31),
            status is "COMPLETED" ? new DateOnly(2026, 2, 9) : null, 25_000_000_000m, excluded, excluded ? "Dự án đặc biệt" : null, "LUMP_SUM");

    private static ObservationRow One(DefinitionDto d, ProjectFacts f) => Assert.Single(BenchmarkEngine.ComputeProjects([d], [f], AsOf));

    [Fact]
    public void Gates_exclude_with_reasons_in_order()
    {
        var perM2 = Def("COST_PER_M2", area: true, completed: true);
        var f = Facts() with { CostIncurred = 20_000_000_000m, CostEntries = 12 };
        Assert.StartsWith("Dự án được loại khỏi benchmark: Dự án đặc biệt", One(perM2, f with { BenchmarkExcluded = true, BenchmarkExcludedReason = "Dự án đặc biệt" }).ExclusionReason);
        Assert.Equal("Chưa khai báo loại công trình", One(perM2, f with { ProjectTypeCode = null }).ExclusionReason);
        Assert.StartsWith("Dự án chưa hoàn thành", One(perM2, f with { Status = "ACTIVE", ActualEndDate = null }).ExclusionReason);
        Assert.Equal("Chưa khai báo diện tích sàn", One(perM2, f with { GrossFloorArea = null }).ExclusionReason);
        var ok = One(perM2, f);
        Assert.Equal(("VALID", 10_000_000m, 12), (ok.Status, ok.Value!.Value, ok.SourceCount));
        Assert.Equal((20_000_000_000m, 2_000m), (ok.Numerator!.Value, ok.Denominator!.Value));
        Assert.Equal(("A2", "V2", 2025), (ok.AreaBand, ok.ValueBand, ok.StartYear!.Value));
        Assert.Equal(new DateOnly(2026, 2, 9), ok.PeriodTo); // a completed project's period ends at completion
        Assert.Null(ok.ExclusionReason);
    }

    [Fact]
    public void Missing_data_is_excluded_not_counted_as_zero()
    {
        var f = Facts();
        Assert.Equal("Chưa có chi phí thực tế trong sổ chi phí dự án", One(Def("COST_TOTAL"), f).ExclusionReason);
        // zero NCR only counts where quality was inspected
        Assert.StartsWith("Chưa có kiểm tra chất lượng hoàn tất", One(Def("NCR_PER_1000M2", "QUALITY", area: true), f).ExclusionReason);
        var inspected = One(Def("NCR_PER_1000M2", "QUALITY", area: true), f with { InspectionsDone = 4 });
        Assert.Equal(("VALID", 0m), (inspected.Status, inspected.Value!.Value));
        Assert.Equal("Chưa có ngân sách đã duyệt", One(Def("COST_OVERRUN_PCT"), f with { CostIncurred = 1 }).ExclusionReason);
        Assert.Equal("Chưa có nhật ký công trường đã xác nhận ghi số người", One(Def("LABOR_MANDAYS_PER_M2", "PRODUCTIVITY", area: true, completed: true), f).ExclusionReason);
        Assert.Equal("Chưa có tiền thu / chi đã xác nhận gắn dự án", One(Def("NEGATIVE_CASH_PEAK_PCT", "FINANCIAL"), f).ExclusionReason);
    }

    [Fact]
    public void Formulas_follow_the_definitions()
    {
        var f = Facts() with
        {
            CostIncurred = 10_000m, CostCommitted = 12_000m, CostEntries = 5, CostLabor = 2_500m, CostMaterial = 5_000m, CostUncoded = 1_000m,
            ApprovedBudget = 10_000m, RevenueIncurred = 12_500m, RevenueEntries = 2,
            WbsFinished = 4, WbsOnTime = 3, WbsDelayDays = 10, InspectedWbs = 5, ReworkWbs = 1, FirstPassWbs = 4, InspectionsDone = 8, InspectionsFailed = 2,
            NcrCount = 4, NcrMajor = 1, Mandays = 1_000m, Diaries = 40, AcceptedValue = 5_000_000m, Acceptances = 3,
            CollectionWeightedDays = 3_000m, CollectedAmount = 100m, Collections = 2, PaidPayables = 4, PaidOnTime = 3, CashMinCumulative = -2_500_000_000m, CashDays = 9,
        };
        decimal V(string code, string group = "COST", bool area = false, bool completed = false) => One(Def(code, group, area, completed), f).Value!.Value;
        Assert.Equal(25m, V("COST_SHARE_LABOR"));
        Assert.Equal(50m, V("COST_SHARE_MATERIAL"));
        Assert.Equal(20m, V("COST_OVERRUN_PCT")); // max(committed, incurred) vs budget
        Assert.Equal(6m, V("COST_EXPOSURE_PER_M2", area: true));
        Assert.Equal(404m, V("DURATION_DAYS", "SCHEDULE", completed: true));
        Assert.Equal(40m, V("PROJECT_DELAY_DAYS", "SCHEDULE", completed: true));
        Assert.Equal(75m, V("WBS_ON_TIME_RATE", "SCHEDULE"));
        Assert.Equal(2.5m, V("WBS_AVG_DELAY_DAYS", "SCHEDULE"));
        Assert.Equal(20m, V("REWORK_RATE", "SCHEDULE"));
        Assert.Equal(80m, V("FIRST_PASS_RATE", "QUALITY"));
        Assert.Equal(25m, V("INSPECTION_FAIL_RATE", "QUALITY"));
        Assert.Equal(2m, V("NCR_PER_1000M2", "QUALITY", area: true));
        Assert.Equal(25m, V("MAJOR_NCR_SHARE", "QUALITY"));
        Assert.Equal(0.5m, V("LABOR_MANDAYS_PER_M2", "PRODUCTIVITY", area: true, completed: true));
        Assert.Equal(5_000m, V("VALUE_PER_MANDAY", "PRODUCTIVITY"));
        Assert.Equal(Math.Round(2_000m / 404m, 6), V("AREA_PER_DAY", "PRODUCTIVITY", area: true, completed: true));
        Assert.Equal(20m, V("GROSS_MARGIN_PCT", "FINANCIAL", completed: true));
        Assert.Equal(30m, V("COLLECTION_DAYS", "FINANCIAL"));
        Assert.Equal(75m, V("ON_TIME_PAYMENT_RATE", "FINANCIAL"));
        Assert.Equal(10m, V("NEGATIVE_CASH_PEAK_PCT", "FINANCIAL"));
        // more than 20 % of cost without a cost code makes the cost structure unreliable
        Assert.StartsWith("Hơn 20%", One(Def("COST_SHARE_LABOR"), f with { CostUncoded = 2_500m }).ExclusionReason);
    }

    [Fact]
    public void Partner_metrics_and_bands()
    {
        var defs = new[]
        {
            Def("SUP_ON_TIME_DELIVERY", "SUPPLIER", subject: "PARTNER"), Def("SUP_DEFECT_RATE", "SUPPLIER", subject: "PARTNER"),
            Def("SUP_PRICE_INDEX", "SUPPLIER", subject: "PARTNER"),
        };
        var rows = BenchmarkEngine.ComputePartners(defs, [new PartnerFacts(7) { Deliveries = 8, DeliveriesOnTime = 6, IncomingInspections = 3, IncomingFailed = 1, Ncrs = 1 }], AsOf);
        Assert.Equal(75m, rows.Single(r => r.DefinitionCode == "SUP_ON_TIME_DELIVERY").Value);
        Assert.Equal(50m, rows.Single(r => r.DefinitionCode == "SUP_DEFECT_RATE").Value);
        Assert.Equal("EXCLUDED", rows.Single(r => r.DefinitionCode == "SUP_PRICE_INDEX").Status);
        Assert.All(rows, r => Assert.Equal((7L, (long?)null), (r.PartnerId!.Value, r.ProjectId)));

        Assert.Equal(("A1", "A2", "A5"), (BenchmarkValues.AreaBand(999m), BenchmarkValues.AreaBand(1_000m), BenchmarkValues.AreaBand(80_000m)));
        Assert.Null(BenchmarkValues.AreaBand(null));
        Assert.Equal(("V1", "V3", "V5"), (BenchmarkValues.ValueBand(9_999_999_999m), BenchmarkValues.ValueBand(50_000_000_000m), BenchmarkValues.ValueBand(2e12m)));
        Assert.Null(BenchmarkValues.ValueBand(0));
    }

    [Fact]
    public void Statistics_match_percentile_cont_and_read_the_direction()
    {
        var s = BenchmarkStats.Describe([4m, 1m, 3m, 2m]);
        Assert.Equal((4, 1m, 1.75m, 2.5m, 3.25m, 4m, 2.5m), (s.N, s.Min!.Value, s.P25, s.Median, s.P75, s.Max!.Value, s.Mean));
        var masked = BenchmarkStats.Describe([4m, 1m, 3m, 2m], withExtremes: false);
        Assert.Null(masked.Min);
        Assert.Null(masked.Max);
        Assert.Equal(5m, BenchmarkStats.Percentile([5m], 0.75m));
        Assert.Equal(50m, BenchmarkStats.PercentRank([1m, 2m, 3m, 4m], 2.5m));
        Assert.Equal(37.5m, BenchmarkStats.PercentRank([1m, 2m, 3m, 4m], 2m)); // ties count half
        Assert.Equal("BETTER", BenchmarkStats.Position("LOWER_BETTER", 1m, s));
        Assert.Equal("WORSE", BenchmarkStats.Position("HIGHER_BETTER", 1m, s));
        Assert.Equal("HIGH", BenchmarkStats.Position("NEUTRAL", 4m, s));
        Assert.Equal("TYPICAL", BenchmarkStats.Position("LOWER_BETTER", 3.25m, s));
    }
}
