using Conbase.Application.Abstractions;
using Conbase.Application.Tenders;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Estimates;

/// <summary>
/// A finding of the QS review. <c>Basis</c> says what the finding rests on (figures, norm / price book codes, dates) so a person can check it;
/// <c>Confidence</c> is 1 for a fact read from the data and lower for a suggestion (the library search score). Severity INFO / WARNING.
/// </summary>
public sealed record QsFinding(string Code, string Severity, long? ItemId, string? ItemNo, string Message, string Basis, decimal Confidence,
    IReadOnlyList<QsNormSuggestion>? Suggestions = null);

/// <summary>A norm of the library that may fit a manually priced line: never applied by the review.</summary>
public sealed record QsNormSuggestion(long NormId, string NormCode, string WorkName, string UomText, string SetCode, string SetName, string SetStatus,
    decimal Score, string Match);

public sealed record QsReview(long BoqId, string BoqNo, int VersionNo, string Status, int Lines, int AnalysedLines, int Findings, int Warnings,
    IReadOnlyList<QsFinding> Items, IReadOnlyList<string> Notes);

public sealed record QsLine(long Id, string ItemNo, string ItemType, string Description, string? WorkCode, string? UomCode, string QuantitySource,
    decimal Quantity, decimal UnitPrice, string PriceSource, long? NormId, string? NormCode, string? NormSetCode, string? NormSetStatus,
    DateTime? NormSetEffectiveTo, DateTime? NormLegalEffectiveTo, decimal? MaterialCost, decimal? LaborCost, decimal? EquipmentCost, int TakeoffCount,
    decimal? TakeoffTotal);

public sealed record QsComponent(long BoqItemId, string ComponentType, string ResourceCode, string ResourceName, string UomText, decimal? NormConsumption,
    decimal Consumption, decimal UnitPrice, string PriceMode, string? PriceSetCode, string? PriceSetStatus, DateTime? PriceSetPeriodTo,
    DateTime? PriceLegalEffectiveTo, string? ManualReason, string? AdjustReason);

public interface IEstimateQsRepository
{
    Task<IReadOnlyList<QsLine>> LinesAsync(long boqId);
    Task<IReadOnlyList<QsComponent>> ComponentsAsync(long boqId);
}

/// <summary>
/// QS review of an estimate version (docs/19 §5.9, V080) – read only. It complements est.boq_check (missing unit / quantity / price, duplicate numbers,
/// price history), which it does not repeat: norm adjustments and typed prices to look at, norm code ≠ work code, analysis that no longer adds up,
/// takeoff that does not give the quantity, norm books and price books out of force by status or by the dates of their legal document, and norms of the
/// library that may fit lines priced by hand. Nothing is changed: no approval, no edit of the estimate or of the library.
/// </summary>
public sealed class EstimateQsService(IEstimateQsRepository repo, EstimateService estimates, LibraryService library, IAuthorizationService authz, IClock clock,
    IBoqSheetRepository sheets)
{
    /// <summary>At most this many lines priced by hand get norm suggestions (each is a library search).</summary>
    public const int MaxSuggestedLines = 20;

    public async Task<QsReview> ReviewAsync(long boqId, bool suggestNorms = true)
    {
        var b = await estimates.ViewableAsync(boqId);
        var h = (await sheets.HeadAsync(b.Id))!;
        var lines = await repo.LinesAsync(b.Id);
        var comps = await repo.ComponentsAsync(b.Id);
        var notes = new List<string>();
        var findings = Analyse(lines, comps, clock.Today).ToList();
        if (suggestNorms)
        {
            if (await authz.HasPermissionAsync(Permissions.Estimate.LibraryView))
            {
                var manual = lines.Where(l => l.ItemType == "WORK" && l.PriceSource != "ANALYSIS").ToList();
                foreach (var l in manual.Take(MaxSuggestedLines))
                {
                    var q = !string.IsNullOrWhiteSpace(l.WorkCode) ? l.WorkCode! : l.Description;
                    var hits = await library.SearchNormsAsync(q.Length > 200 ? q[..200] : q, null, false, 3);
                    if (hits.Count == 0 && !string.IsNullOrWhiteSpace(l.WorkCode))
                        hits = await library.SearchNormsAsync(l.Description.Length > 200 ? l.Description[..200] : l.Description, null, false, 3);
                    var usable = hits.Where(x => x.Score >= 0.5m).ToList();
                    if (usable.Count == 0) continue;
                    var best = usable[0];
                    findings.Add(new QsFinding("NORM_SUGGESTION", "INFO", l.Id, l.ItemNo,
                        $"Dòng giá nhập tay có thể phân tích theo định mức {best.NormCode} – {Short(best.WorkName)}.",
                        $"Tra cứu thư viện theo \"{Short(q)}\": {string.Join("; ", usable.Select(x => $"{x.NormCode} ({x.SetCode}, {Match(x.Match)}, điểm {x.Score:0.00})"))}. "
                        + "Gợi ý – người lập kiểm tra đơn vị và nội dung công việc trước khi áp dụng.",
                        Math.Round(best.Score, 2),
                        usable.Select(x => new QsNormSuggestion(x.NormId, x.NormCode, x.WorkName, x.UomText, x.SetCode, x.SetName, x.SetStatus, Math.Round(x.Score, 2), x.Match))
                            .ToList()));
                }
                if (manual.Count > MaxSuggestedLines) notes.Add($"Chỉ gợi ý định mức cho {MaxSuggestedLines}/{manual.Count} dòng giá nhập tay đầu tiên.");
            }
            else notes.Add("Không có quyền xem thư viện định mức – bỏ qua gợi ý định mức.");
        }
        notes.Add("Kiểm tra chỉ đọc: không duyệt, không sửa dự toán hay thư viện. Lỗi thiếu ĐVT/khối lượng/đơn giá và giá lịch sử xem ở \"Kiểm tra BOQ\".");
        var ordered = findings.OrderBy(f => f.Severity == "WARNING" ? 0 : 1).ThenBy(f => f.ItemNo, StringComparer.Ordinal).ThenBy(f => f.Code).ToList();
        return new QsReview(b.Id, b.BoqNo, b.VersionNo, h.Status, lines.Count(l => l.ItemType != "SECTION"), lines.Count(l => l.PriceSource == "ANALYSIS"),
            ordered.Count, ordered.Count(f => f.Severity == "WARNING"), ordered, notes);
    }

    /// <summary>Deterministic findings (unit-tested): everything except the library suggestions.</summary>
    public static IEnumerable<QsFinding> Analyse(IReadOnlyList<QsLine> lines, IReadOnlyList<QsComponent> comps, DateOnly today)
    {
        var byItem = comps.ToLookup(c => c.BoqItemId);
        var day = today.ToDateTime(TimeOnly.MinValue);
        foreach (var l in lines.Where(l => l.ItemType != "SECTION"))
        {
            if (l.PriceSource == "ANALYSIS")
            {
                if (!string.IsNullOrWhiteSpace(l.WorkCode) && l.NormCode is not null && !string.Equals(l.WorkCode.Trim(), l.NormCode, StringComparison.OrdinalIgnoreCase))
                    yield return new QsFinding("WORK_CODE_NORM", "WARNING", l.Id, l.ItemNo,
                        $"Mã hiệu dòng ({l.WorkCode}) khác định mức đã phân tích ({l.NormCode}).",
                        $"Mã hiệu {l.WorkCode}; định mức {l.NormCode} ({l.NormSetCode}).", 1m);
                if (l.NormSetStatus == "RETIRED" || l.NormSetEffectiveTo is { } ne && ne < day || l.NormLegalEffectiveTo is { } le && le < day)
                    yield return new QsFinding("NORM_OUT_OF_FORCE", "WARNING", l.Id, l.ItemNo,
                        $"Định mức {l.NormCode} thuộc bộ {l.NormSetCode} đã hết hiệu lực hoặc ngừng áp dụng.",
                        $"Bộ định mức {l.NormSetCode}: trạng thái {l.NormSetStatus}"
                        + (l.NormSetEffectiveTo is { } a ? $", hiệu lực đến {a:dd/MM/yyyy}" : "")
                        + (l.NormLegalEffectiveTo is { } c ? $", văn bản pháp lý hiệu lực đến {c:dd/MM/yyyy}" : "") + $"; ngày kiểm tra {today:dd/MM/yyyy}.", 1m);
                var parts = (l.MaterialCost ?? 0) + (l.LaborCost ?? 0) + (l.EquipmentCost ?? 0);
                if (Math.Abs(parts - l.UnitPrice) > 1m)
                    yield return new QsFinding("ANALYSIS_TOTAL", "WARNING", l.Id, l.ItemNo,
                        "Đơn giá dòng không bằng tổng VL + NC + M của phân tích – mở phân tích đơn giá và lưu lại.",
                        $"VL {Vnd(l.MaterialCost ?? 0)} + NC {Vnd(l.LaborCost ?? 0)} + M {Vnd(l.EquipmentCost ?? 0)} = {Vnd(parts)}; đơn giá {Vnd(l.UnitPrice)}.", 1m);
                if (!byItem[l.Id].Any())
                    yield return new QsFinding("ANALYSIS_EMPTY", "WARNING", l.Id, l.ItemNo, "Dòng tính theo phân tích nhưng không có hao phí nào.",
                        "Nguồn đơn giá ANALYSIS, 0 thành phần hao phí.", 1m);
            }
            if (l.TakeoffCount > 0 && l.QuantitySource != "TAKEOFF" && l.TakeoffTotal is { } tt && tt != l.Quantity)
                yield return new QsFinding("TAKEOFF_QUANTITY", "WARNING", l.Id, l.ItemNo,
                    "Khối lượng nhập tay khác tổng diễn giải khối lượng của dòng.",
                    $"Diễn giải {l.TakeoffCount} dòng, tổng {Num(tt)}; khối lượng {Num(l.Quantity)} {l.UomCode}.", 1m);
            foreach (var c in byItem[l.Id])
            {
                if (c.NormConsumption is { } nc && nc != c.Consumption)
                    yield return new QsFinding("NORM_ADJUSTED", "INFO", l.Id, l.ItemNo,
                        $"{c.ResourceName}: hao phí đã điều chỉnh so với định mức.",
                        $"Định mức {Num(nc)} {c.UomText} → dùng {Num(c.Consumption)} ({Pct(nc, c.Consumption)}); lý do: {c.AdjustReason ?? "(không ghi)"}.", 1m);
                if (c.PriceMode == "MANUAL")
                    yield return new QsFinding("MANUAL_COMPONENT_PRICE", "INFO", l.Id, l.ItemNo,
                        $"{c.ResourceName}: đơn giá nhập tay, không lấy từ bộ giá.",
                        $"Giá {Vnd(c.UnitPrice)}/{c.UomText}; lý do: {c.ManualReason ?? "(không ghi)"}.", 1m);
                else if (c.PriceSetStatus == "ARCHIVED" || c.PriceSetPeriodTo is { } pe && pe < day || c.PriceLegalEffectiveTo is { } pl && pl < day)
                    yield return new QsFinding("PRICE_SET_OUT_OF_FORCE", "WARNING", l.Id, l.ItemNo,
                        $"{c.ResourceName}: giá lấy từ bộ giá {c.PriceSetCode} đã hết kỳ áp dụng hoặc đã lưu trữ.",
                        $"Bộ giá {c.PriceSetCode}: trạng thái {c.PriceSetStatus}"
                        + (c.PriceSetPeriodTo is { } a ? $", kỳ giá đến {a:dd/MM/yyyy}" : "")
                        + (c.PriceLegalEffectiveTo is { } d ? $", văn bản pháp lý hiệu lực đến {d:dd/MM/yyyy}" : "") + $"; ngày kiểm tra {today:dd/MM/yyyy}.", 1m);
                if (c.Consumption == 0)
                    yield return new QsFinding("ZERO_CONSUMPTION", "INFO", l.Id, l.ItemNo, $"{c.ResourceName}: hao phí bằng 0.",
                        $"Thành phần {c.ResourceCode} ({c.ComponentType}) hao phí 0.", 1m);
            }
        }
    }

    private static string Vnd(decimal v) => BidFloorRules.Vnd(v);
    private static string Num(decimal v) => v.ToString("#,##0.######", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"));
    private static string Pct(decimal from, decimal to) =>
        from == 0 ? "định mức 0" : ((to - from) / from * 100).ToString("+0.##;-0.##", System.Globalization.CultureInfo.GetCultureInfo("vi-VN")) + "%";
    private static string Short(string s) => s.Length > 80 ? s[..80] + "…" : s;
    private static string Match(string m) => m switch { "CODE" => "khớp mã", "NAME" => "khớp tên", _ => "gần đúng" };
}
