using System.Globalization;

namespace Conbase.Application.Carbon;

/// <summary>
/// Pure calculation rules of S7: Emission = Activity data × Emission factor. A record gets a value only when a factor configured by the company
/// applies (same activity type and key, valid on the activity date) and the units are identical or exactly convertible; otherwise it gets the
/// reason it could not be calculated. Nothing is estimated and a missing factor is never treated as zero.
/// </summary>
public static class CarbonEngine
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    public static string KeyOf(string activityType, long? materialId, long? categoryId, string? fuelType, string? subType) => activityType switch
    {
        CarbonValues.Material => materialId is { } m ? $"material:{m}" : $"category:{categoryId}",
        CarbonValues.Fuel => $"fuel:{fuelType}",
        _ => $"sub:{subType?.ToUpperInvariant()}",
    };

    /// <summary>Finds the applicable factor: the most specific key first (a material before its category), then the latest validity, then the newest.</summary>
    public static FactorKey? FindFactor(ActivityCalc a, IReadOnlyList<FactorKey> factors)
    {
        var candidates = factors.Where(f => f.Status == "ACTIVE" && f.ActivityType == a.ActivityType && f.ValidFrom <= a.ActivityDate
                                             && (f.ValidTo is null || f.ValidTo >= a.ActivityDate)).ToList();
        IEnumerable<FactorKey> pick = a.ActivityType switch
        {
            CarbonValues.Material => candidates.Where(f => f.MaterialId is not null && f.MaterialId == a.MaterialId) is var exact && exact.Any()
                ? exact
                : candidates.Where(f => f.MaterialId is null && f.MaterialCategoryId is not null && f.MaterialCategoryId == a.MaterialCategoryId),
            CarbonValues.Fuel => candidates.Where(f => f.FuelType == a.FuelType),
            _ => candidates.Where(f => string.Equals(f.SubType, a.SubType, StringComparison.OrdinalIgnoreCase)),
        };
        return pick.OrderByDescending(f => f.ValidFrom).ThenByDescending(f => f.Id).FirstOrDefault();
    }

    /// <summary>Factor that turns a quantity in <paramref name="from"/> into <paramref name="to"/>, or null when no exact / configured conversion exists.</summary>
    public static decimal? Conversion(string from, string to, long? materialId, IReadOnlyList<UomConversionRow> conversions)
    {
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) return 1m;
        foreach (var (f, t, k) in CarbonValues.ExactConversions)
        {
            if (Eq(f, from) && Eq(t, to)) return k;
            if (Eq(t, from) && Eq(f, to)) return 1m / k;
        }
        // configured conversions: the material's own first, then the tenant-wide ones
        var scopes = materialId is null ? new long?[] { null } : [materialId, null];
        foreach (var scope in scopes)
        {
            var rows = conversions.Where(c => c.MaterialId == scope).ToList();
            if (rows.FirstOrDefault(c => Eq(c.FromUom, from) && Eq(c.ToUom, to)) is { } direct) return direct.Factor;
            if (rows.FirstOrDefault(c => Eq(c.FromUom, to) && Eq(c.ToUom, from)) is { Factor: > 0 } inverse) return 1m / inverse.Factor;
        }
        return null;

        static bool Eq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    public static CalcResult Calculate(ActivityCalc a, IReadOnlyList<FactorKey> factors, IReadOnlyList<UomConversionRow> conversions)
    {
        var missing = a.ActivityType switch
        {
            CarbonValues.Material when a.MaterialId is null => "Thiếu vật tư của bản ghi.",
            CarbonValues.Fuel when string.IsNullOrEmpty(a.FuelType) => "Chưa khai báo loại nhiên liệu (thiết bị hoặc bản ghi) – không biết dùng hệ số nào.",
            CarbonValues.Fuel when !CarbonValues.FuelTypes.ContainsKey(a.FuelType!) => "Thiết bị chạy điện / không dùng nhiên liệu nhưng có ghi nhận nhiên liệu – cần kiểm tra lại.",
            not (CarbonValues.Material or CarbonValues.Fuel) when string.IsNullOrWhiteSpace(a.SubType) => "Chưa chọn loại chi tiết (mã hệ số) của bản ghi.",
            _ => null,
        };
        if (missing is not null) return new CalcResult(CarbonValues.MissingData, missing, null, null, null, null, null, null);

        var factor = FindFactor(a, factors);
        if (factor is null)
            return new CalcResult(CarbonValues.MissingFactor,
                $"Chưa có hệ số phát thải đang hiệu lực ngày {a.ActivityDate.ToString("dd/MM/yyyy", Vi)} cho {Describe(a)} – chưa tính, không tính bằng 0.",
                null, null, null, null, null, null);

        var conv = Conversion(a.Unit, factor.Unit, a.MaterialId, conversions);
        if (conv is null)
            return new CalcResult(CarbonValues.UnitMismatch,
                $"Đơn vị của bản ghi ({a.Unit}) khác đơn vị của hệ số {factor.FactorCode} ({factor.Unit}) và chưa có quy đổi – chưa tính.",
                factor.Id, null, factor.Unit, factor.Value, null, null);

        var kg = Math.Round(a.Quantity * conv.Value * factor.Value, 6, MidpointRounding.AwayFromZero);
        var method = conv == 1m
            ? $"{Fmt(a.Quantity)} {a.Unit} × {Fmt(factor.Value)} kg CO2e/{factor.Unit} (hệ số {factor.FactorCode})"
            : $"{Fmt(a.Quantity)} {a.Unit} × {Fmt(conv.Value)} ({a.Unit}→{factor.Unit}) × {Fmt(factor.Value)} kg CO2e/{factor.Unit} (hệ số {factor.FactorCode})";
        return new CalcResult(CarbonValues.Calculated, null, factor.Id, conv, factor.Unit, factor.Value, kg, method);
    }

    private static string Describe(ActivityCalc a) => a.ActivityType switch
    {
        CarbonValues.Material => "vật tư này (và nhóm vật tư của nó)",
        CarbonValues.Fuel => $"nhiên liệu {CarbonValues.FuelTypes.GetValueOrDefault(a.FuelType ?? "", a.FuelType ?? "")}",
        _ => $"{CarbonValues.ActivityTypes.GetValueOrDefault(a.ActivityType, a.ActivityType).ToLowerInvariant()} loại \"{a.SubType}\"",
    };

    private static string Fmt(decimal v) => v.ToString("#,##0.######", Vi);

    // ------------------------------------------------------------------ anomalies
    public static decimal Median(IReadOnlyList<decimal> values)
    {
        if (values.Count == 0) return 0;
        var s = values.OrderBy(v => v).ToList();
        return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2m;
    }

    /// <summary>Minimum number of logs with hours before a machine's own consumption rate is used as its reference.</summary>
    public const int FuelMinLogs = 5;
    public const decimal FuelRatio = 2m;
    public const decimal ElectricityRatio = 1.5m;

    /// <summary>
    /// Fuel use per operating hour far above the machine's own median (≥ 5 logs with hours), and fuel logged without any operating hours.
    /// Each finding names its evidence; nothing is judged against a generic norm.
    /// </summary>
    public static IReadOnlyList<AnomalyDto> FuelAnomalies(IReadOnlyList<FuelPoint> points)
    {
        var result = new List<AnomalyDto>();
        foreach (var g in points.GroupBy(p => p.EquipmentId))
        {
            foreach (var p in g.Where(p => p.Hours == 0 && p.Liters > 0))
                result.Add(new AnomalyDto("FUEL_WITHOUT_HOURS", "WARNING", p.ProjectId, p.ProjectCode, p.EquipmentId, p.EquipmentCode, p.ActivityId, p.RecordNo, p.Date,
                    $"{p.EquipmentCode}: ghi nhận {Fmt(p.Liters)} lít nhiên liệu nhưng 0 giờ hoạt động ngày {p.Date.ToString("dd/MM/yyyy", Vi)}.",
                    [$"Nhật ký máy {p.RecordNo}: {Fmt(p.Liters)} L, 0 giờ"]));
            var withHours = g.Where(p => p.Hours > 0).ToList();
            if (withHours.Count < FuelMinLogs) continue;
            var median = Median(withHours.Select(p => p.Liters / p.Hours).ToList());
            if (median <= 0) continue;
            foreach (var p in withHours.Where(p => p.Liters / p.Hours > median * FuelRatio))
            {
                var rate = p.Liters / p.Hours;
                result.Add(new AnomalyDto("FUEL_RATE_HIGH", "WARNING", p.ProjectId, p.ProjectCode, p.EquipmentId, p.EquipmentCode, p.ActivityId, p.RecordNo, p.Date,
                    $"{p.EquipmentCode}: tiêu hao {Fmt(Math.Round(rate, 2))} L/giờ ngày {p.Date.ToString("dd/MM/yyyy", Vi)}, gấp {Fmt(Math.Round(rate / median, 1))} lần mức trung vị của chính máy này.",
                    [$"{Fmt(p.Liters)} L / {Fmt(p.Hours)} giờ", $"Trung vị {Fmt(Math.Round(median, 2))} L/giờ trên {withHours.Count} nhật ký có giờ máy", $"Ngưỡng cảnh báo: > {FuelRatio}× trung vị"]));
            }
        }
        return result;
    }

    /// <summary>A month's metered electricity above 1.5× the average of the 3 previous months of the same project (needs those 3 months).</summary>
    public static IReadOnlyList<AnomalyDto> ElectricityAnomalies(IReadOnlyList<ElectricityMonth> months)
    {
        var result = new List<AnomalyDto>();
        foreach (var g in months.GroupBy(m => m.ProjectId))
        {
            var list = g.OrderBy(m => m.Month, StringComparer.Ordinal).ToList();
            for (var i = 3; i < list.Count; i++)
            {
                var prev = list.Skip(i - 3).Take(3).ToList();
                if (!Consecutive(prev.Select(p => p.Month).Append(list[i].Month).ToList())) continue;
                var avg = prev.Average(p => p.Kwh);
                if (avg <= 0 || list[i].Kwh <= avg * ElectricityRatio) continue;
                result.Add(new AnomalyDto("ELECTRICITY_JUMP", "INFO", g.Key, list[i].ProjectCode, null, null, null, null, null,
                    $"{list[i].ProjectCode}: điện tháng {list[i].Month} là {Fmt(Math.Round(list[i].Kwh))} kWh, gấp {Fmt(Math.Round(list[i].Kwh / avg, 1))} lần trung bình 3 tháng trước.",
                    [.. prev.Select(p => $"{p.Month}: {Fmt(Math.Round(p.Kwh))} kWh"), $"Ngưỡng: > {ElectricityRatio}× trung bình 3 tháng"]));
            }
        }
        return result;
    }

    private static bool Consecutive(IReadOnlyList<string> months)
    {
        for (var i = 1; i < months.Count; i++)
        {
            var a = DateOnly.ParseExact(months[i - 1] + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);
            var b = DateOnly.ParseExact(months[i] + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (a.AddMonths(1) != b) return false;
        }
        return true;
    }
}
