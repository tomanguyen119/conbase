namespace Conbase.Application.Benchmark;

/// <summary>
/// Turns raw facts (sums of posted ERP records) into metric observations. Pure and deterministic: no database, no clock, no randomness.
/// A value that cannot be computed honestly is never guessed: the observation is EXCLUDED with the reason (missing floor area, project not completed,
/// no confirmed site diary, …), so it does not distort the sample and the user sees why.
/// </summary>
public static class BenchmarkEngine
{
    /// <summary>Share of ledger cost without a cost code above which the cost-structure shares are not reliable.</summary>
    public const decimal MaxUncodedShare = 0.20m;

    private readonly record struct Calc(decimal? Value, decimal? Num, decimal? Den, int Src, string? Reason)
    {
        public static Calc Ok(decimal value, decimal? num, decimal? den, int src) => new(value, num, den, src, null);
        public static Calc No(string reason, int src = 0) => new(null, null, null, src, reason);
    }

    public static bool IsCompleted(ProjectFacts f) => f.Status is "COMPLETED" or "CLOSED" && f.ActualEndDate is not null;

    public static IReadOnlyList<ObservationRow> ComputeProjects(IReadOnlyList<DefinitionDto> definitions, IReadOnlyList<ProjectFacts> projects, DateOnly asOf)
    {
        var defs = definitions.Where(d => d.Subject == BenchmarkValues.Project).ToList();
        var rows = new List<ObservationRow>(defs.Count * projects.Count);
        foreach (var f in projects)
        {
            var areaBand = BenchmarkValues.AreaBand(f.GrossFloorArea);
            var valueBand = BenchmarkValues.ValueBand(f.ContractValue);
            foreach (var d in defs)
            {
                var c = Gate(d, f) ?? Compute(d.Code, f);
                rows.Add(new ObservationRow(d.Code, f.ProjectId, null, c.Reason is null ? BenchmarkValues.Valid : BenchmarkValues.Excluded,
                    c.Reason is null ? Round(c.Value!.Value) : null, c.Reason is null ? c.Num : null, c.Reason is null ? c.Den : null, c.Src, c.Reason,
                    f.StartDate, f.ActualEndDate is { } e && e < asOf ? e : asOf, f.Status, f.ProjectTypeCode, areaBand, valueBand, f.Region,
                    f.StartDate?.Year, f.PricingType, f.DeliveryMethod, f.GrossFloorArea));
            }
        }
        return rows;
    }

    /// <summary>Conditions every metric of the definition shares (comparability), checked before the metric's own data.</summary>
    private static Calc? Gate(DefinitionDto d, ProjectFacts f)
    {
        if (f.BenchmarkExcluded) return Calc.No("Dự án được loại khỏi benchmark: " + (f.BenchmarkExcludedReason ?? "không ghi lý do"));
        if (f.ProjectTypeCode is null) return Calc.No("Chưa khai báo loại công trình");
        if (d.CompletedOnly && !IsCompleted(f)) return Calc.No("Dự án chưa hoàn thành (chỉ số chỉ so sánh dự án đã hoàn thành)");
        if (d.RequiresArea && f.GrossFloorArea is not > 0) return Calc.No("Chưa khai báo diện tích sàn");
        return null;
    }

    private static Calc Compute(string code, ProjectFacts f)
    {
        var gfa = f.GrossFloorArea ?? 0;
        var exposure = Math.Max(f.CostCommitted, f.CostIncurred);
        int? duration = f.StartDate is { } s && f.ActualEndDate is { } e ? e.DayNumber - s.DayNumber : null;
        const string noCost = "Chưa có chi phí thực tế trong sổ chi phí dự án";

        return code switch
        {
            "COST_TOTAL" => f.CostIncurred > 0 ? Calc.Ok(f.CostIncurred, f.CostIncurred, null, f.CostEntries) : Calc.No(noCost, f.CostEntries),
            "COST_PER_M2" => f.CostIncurred > 0 ? Calc.Ok(f.CostIncurred / gfa, f.CostIncurred, gfa, f.CostEntries) : Calc.No(noCost, f.CostEntries),
            "COST_SHARE_LABOR" => Share(f, f.CostLabor),
            "COST_SHARE_MATERIAL" => Share(f, f.CostMaterial),
            "COST_SHARE_EQUIPMENT" => Share(f, f.CostEquipment),
            "COST_SHARE_SUBCONTRACT" => Share(f, f.CostSubcontract),
            "COST_OVERRUN_PCT" => f.ApprovedBudget is not > 0 ? Calc.No("Chưa có ngân sách đã duyệt")
                : exposure <= 0 ? Calc.No("Chưa có chi phí cam kết hoặc thực tế", f.CostEntries)
                : Calc.Ok((exposure - f.ApprovedBudget.Value) / f.ApprovedBudget.Value * 100, exposure, f.ApprovedBudget.Value, f.CostEntries),
            "COST_EXPOSURE_PER_M2" => exposure > 0 ? Calc.Ok(exposure / gfa, exposure, gfa, f.CostEntries) : Calc.No("Chưa có chi phí cam kết hoặc thực tế", f.CostEntries),

            "DURATION_DAYS" => duration is null ? Calc.No("Thiếu ngày khởi công") : duration <= 0 ? Calc.No("Ngày hoàn thành không sau ngày khởi công")
                : Calc.Ok(duration.Value, duration.Value, null, 1),
            "PROJECT_DELAY_DAYS" => f.PlannedEndDate is not { } pe ? Calc.No("Thiếu ngày hoàn thành kế hoạch")
                : Calc.Ok(f.ActualEndDate!.Value.DayNumber - pe.DayNumber, f.ActualEndDate.Value.DayNumber - pe.DayNumber, null, 1),
            "WBS_ON_TIME_RATE" => f.WbsFinished > 0 ? Calc.Ok(Pct(f.WbsOnTime, f.WbsFinished), f.WbsOnTime, f.WbsFinished, f.WbsFinished)
                : Calc.No("Chưa có hạng mục WBS đã kết thúc có ngày kế hoạch"),
            "WBS_AVG_DELAY_DAYS" => f.WbsFinished > 0 ? Calc.Ok((decimal)f.WbsDelayDays / f.WbsFinished, f.WbsDelayDays, f.WbsFinished, f.WbsFinished)
                : Calc.No("Chưa có hạng mục WBS đã kết thúc có ngày kế hoạch"),
            "REWORK_RATE" => f.InspectedWbs > 0 ? Calc.Ok(Pct(f.ReworkWbs, f.InspectedWbs), f.ReworkWbs, f.InspectedWbs, f.InspectedWbs)
                : Calc.No("Chưa có kiểm tra công việc hoàn tất gắn hạng mục WBS"),

            "LABOR_MANDAYS_PER_M2" => f.Mandays > 0 ? Calc.Ok(f.Mandays / gfa, f.Mandays, gfa, f.Diaries)
                : Calc.No("Chưa có nhật ký công trường đã xác nhận ghi số người", f.Diaries),
            "VALUE_PER_MANDAY" => f.Mandays <= 0 ? Calc.No("Chưa có nhật ký công trường đã xác nhận ghi số người", f.Diaries)
                : f.AcceptedValue <= 0 ? Calc.No("Chưa có biên bản nghiệm thu chủ đầu tư đã duyệt")
                : Calc.Ok(f.AcceptedValue / f.Mandays, f.AcceptedValue, f.Mandays, f.Acceptances + f.Diaries),
            "EQUIPMENT_HOURS_PER_M2" => f.EquipmentHours > 0 ? Calc.Ok(f.EquipmentHours / gfa, f.EquipmentHours, gfa, f.UsageLogs)
                : Calc.No("Chưa có nhật ký hoạt động thiết bị tại dự án"),
            "AREA_PER_DAY" => duration is not > 0 ? Calc.No("Thiếu ngày khởi công hoặc ngày hoàn thành không hợp lệ")
                : Calc.Ok(gfa / duration.Value, gfa, duration.Value, 1),
            "MATERIAL_ISSUE_PER_M2" => f.MaterialIssueValue > 0 ? Calc.Ok(f.MaterialIssueValue / gfa, f.MaterialIssueValue, gfa, f.StockDocuments)
                : Calc.No("Chưa có phiếu xuất kho cho dự án", f.StockDocuments),

            // 0 NCR is a real result only where quality was actually inspected – otherwise "no defect" cannot be told from "not recorded"
            "NCR_PER_1000M2" => f.InspectionsDone > 0 ? Calc.Ok(f.NcrCount / gfa * 1000, f.NcrCount, gfa, f.InspectionsDone + f.NcrCount)
                : Calc.No("Chưa có kiểm tra chất lượng hoàn tất (không phân biệt được 0 lỗi với chưa ghi nhận)"),
            "MAJOR_NCR_SHARE" => f.NcrCount > 0 ? Calc.Ok(Pct(f.NcrMajor, f.NcrCount), f.NcrMajor, f.NcrCount, f.NcrCount) : Calc.No("Chưa có phiếu NCR"),
            "INSPECTION_FAIL_RATE" => f.InspectionsDone > 0 ? Calc.Ok(Pct(f.InspectionsFailed, f.InspectionsDone), f.InspectionsFailed, f.InspectionsDone, f.InspectionsDone)
                : Calc.No("Chưa có kiểm tra chất lượng hoàn tất"),
            "FIRST_PASS_RATE" => f.InspectedWbs > 0 ? Calc.Ok(Pct(f.FirstPassWbs, f.InspectedWbs), f.FirstPassWbs, f.InspectedWbs, f.InspectedWbs)
                : Calc.No("Chưa có kiểm tra công việc hoàn tất gắn hạng mục WBS"),

            "GROSS_MARGIN_PCT" => f.RevenueIncurred <= 0 ? Calc.No("Chưa ghi nhận doanh thu trong sổ dự án")
                : f.CostIncurred <= 0 ? Calc.No(noCost)
                : Calc.Ok((f.RevenueIncurred - f.CostIncurred) / f.RevenueIncurred * 100, f.RevenueIncurred - f.CostIncurred, f.RevenueIncurred,
                    f.RevenueEntries + f.CostEntries),
            "COLLECTION_DAYS" => f.Collections > 0 && f.CollectedAmount > 0
                ? Calc.Ok(f.CollectionWeightedDays / f.CollectedAmount, f.CollectionWeightedDays, f.CollectedAmount, f.Collections)
                : Calc.No("Chưa có khoản thu tiền gắn khoản phải thu của dự án"),
            "ON_TIME_PAYMENT_RATE" => f.PaidPayables > 0 ? Calc.Ok(Pct(f.PaidOnTime, f.PaidPayables), f.PaidOnTime, f.PaidPayables, f.PaidPayables)
                : Calc.No("Chưa có khoản phải trả đã thanh toán đủ có hạn thanh toán"),
            "NEGATIVE_CASH_PEAK_PCT" => f.ContractValue <= 0 ? Calc.No("Chưa có giá trị hợp đồng")
                : f.CashDays == 0 || f.CashMinCumulative is null ? Calc.No("Chưa có tiền thu / chi đã xác nhận gắn dự án")
                : Calc.Ok(Math.Max(0, -f.CashMinCumulative.Value) / f.ContractValue * 100, Math.Max(0, -f.CashMinCumulative.Value), f.ContractValue, f.CashDays),

            _ => Calc.No("Chỉ số chưa được hỗ trợ tính toán"),
        };
    }

    private static Calc Share(ProjectFacts f, decimal part)
    {
        if (f.CostIncurred <= 0) return Calc.No("Chưa có chi phí thực tế trong sổ chi phí dự án", f.CostEntries);
        if (f.CostUncoded / f.CostIncurred > MaxUncodedShare)
            return Calc.No($"Hơn {MaxUncodedShare * 100:0}% chi phí chưa gắn mã chi phí nên cơ cấu chi phí không tin cậy", f.CostEntries);
        return Calc.Ok(part / f.CostIncurred * 100, part, f.CostIncurred, f.CostEntries);
    }

    public static IReadOnlyList<ObservationRow> ComputePartners(IReadOnlyList<DefinitionDto> definitions, IReadOnlyList<PartnerFacts> partners, DateOnly asOf)
    {
        var defs = definitions.Where(d => d.Subject == BenchmarkValues.Partner).ToList();
        var rows = new List<ObservationRow>();
        foreach (var f in partners)
            foreach (var d in defs)
            {
                var c = d.Code switch
                {
                    "SUP_ON_TIME_DELIVERY" => f.Deliveries > 0 ? Calc.Ok(Pct(f.DeliveriesOnTime, f.Deliveries), f.DeliveriesOnTime, f.Deliveries, f.Deliveries)
                        : Calc.No("Chưa có đợt giao hàng đã giao có ngày hẹn"),
                    "SUP_PRICE_INDEX" => f.PriceIndex is { } pi && f.PricePoints > 0 ? Calc.Ok(pi, null, null, f.PricePoints)
                        : Calc.No("Chưa có giá mua của vật tư có từ 2 nhà cung cấp trở lên trong 12 tháng"),
                    "SUP_DEFECT_RATE" => f.IncomingInspections + f.Ncrs > 0
                        ? Calc.Ok(Pct(f.IncomingFailed + f.Ncrs, f.IncomingInspections + f.Ncrs), f.IncomingFailed + f.Ncrs, f.IncomingInspections + f.Ncrs,
                            f.IncomingInspections + f.Ncrs)
                        : Calc.No("Chưa có kiểm tra vật tư đầu vào hoặc NCR gán trách nhiệm"),
                    "SUP_FIELD_ISSUES" => Calc.Ok(f.FieldIssues, f.FieldIssues, null, f.FieldIssues),
                    _ => Calc.No("Chỉ số chưa được hỗ trợ tính toán"),
                };
                rows.Add(new ObservationRow(d.Code, null, f.PartnerId, c.Reason is null ? BenchmarkValues.Valid : BenchmarkValues.Excluded,
                    c.Reason is null ? Round(c.Value!.Value) : null, c.Reason is null ? c.Num : null, c.Reason is null ? c.Den : null, c.Src, c.Reason,
                    d.Code == "SUP_PRICE_INDEX" ? asOf.AddMonths(-12) : null, asOf, null, null, null, null, null, null, null, null, null));
            }
        return rows;
    }

    private static decimal Pct(decimal part, decimal whole) => whole == 0 ? 0 : part / whole * 100;
    private static decimal Round(decimal v) => Math.Round(v, 6, MidpointRounding.AwayFromZero);
}

/// <summary>Descriptive statistics with the same percentile definition as SQL Server PERCENTILE_CONT (linear interpolation).</summary>
public static class BenchmarkStats
{
    public static decimal Percentile(IReadOnlyList<decimal> sorted, decimal p)
    {
        if (sorted.Count == 0) throw new ArgumentException("Empty sample.", nameof(sorted));
        var idx = p * (sorted.Count - 1);
        var lo = (int)Math.Floor(idx);
        var hi = (int)Math.Ceiling(idx);
        return lo == hi ? sorted[lo] : sorted[lo] + (sorted[hi] - sorted[lo]) * (idx - lo);
    }

    public static Stats Describe(IEnumerable<decimal> values, bool withExtremes = true)
    {
        var s = values.OrderBy(v => v).ToList();
        return new Stats(s.Count, withExtremes ? s[0] : null, R(Percentile(s, 0.25m)), R(Percentile(s, 0.5m)), R(Percentile(s, 0.75m)),
            withExtremes ? s[^1] : null, R(s.Average()));
    }

    /// <summary>Share of the sample below the value (ties count half), 0–100.</summary>
    public static decimal PercentRank(IReadOnlyCollection<decimal> sample, decimal value)
    {
        if (sample.Count == 0) return 0;
        var below = sample.Count(v => v < value);
        var equal = sample.Count(v => v == value);
        return R((below + equal / 2m) / sample.Count * 100);
    }

    /// <summary>Where the value sits against the inter-quartile range, read in the metric's direction.</summary>
    public static string Position(string direction, decimal value, Stats s)
    {
        if (value < s.P25) return direction switch { BenchmarkValues.LowerBetter => "BETTER", BenchmarkValues.HigherBetter => "WORSE", _ => "LOW" };
        if (value > s.P75) return direction switch { BenchmarkValues.LowerBetter => "WORSE", BenchmarkValues.HigherBetter => "BETTER", _ => "HIGH" };
        return "TYPICAL";
    }

    private static decimal R(decimal v) => Math.Round(v, 4, MidpointRounding.AwayFromZero);
}
