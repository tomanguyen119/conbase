using System.Globalization;
using Conbase.Application.Construction;

namespace Conbase.Application.Intelligence;

/// <summary>
/// Project Risk Intelligence – a pure function from the signals of S1–S8 to risk factors. Every factor states its band, the value and threshold
/// behind it, what kind of data it is (actual, forecast, inferred, confirmed), when the data was read and where to open it. Missing data gives
/// INSUFFICIENT with the reason – never a reassuring zero. The overall level is computed only from the factors a reader may see.
/// </summary>
public static class RiskEngine
{
    public const decimal MinScheduleCoverage = 0.80m;

    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private static string Pct(decimal v) => v.ToString("0.#", Vi) + "%";
    private static string Pts(decimal v) => v.ToString("0.#", Vi) + " điểm %";
    private static string BandLabel(string band) => LevelLabel(band).ToLower(Vi);
    private static string Money(decimal v, string ccy) => v.ToString("#,##0", Vi) + " " + ccy;

    public static string ProjectRoute(long projectId, string tab) => $"/projects/{projectId}?tab={tab}";

    // ================================================================== factors
    public static IReadOnlyList<RiskFactor> Assess(ProjectSignals s)
    {
        var list = new List<RiskFactor>();
        list.AddRange(Schedule(s));
        list.AddRange(Cost(s));
        list.AddRange(Cash(s));
        list.AddRange(Contract(s));
        list.AddRange(Field(s));
        list.AddRange(Client(s));
        return list;
    }

    private static RiskFactor F(string code, string domain, string title, string band, string? value, string? threshold, string explanation, string kind,
        DateTime asOf, string source, string? route, params string[] missing) =>
        new(code, domain, title, band, RiskBands.ScoreOf(band), value, threshold, explanation, kind, asOf, new RiskSource(source, route), missing);

    private static RiskFactor Missing(string code, string domain, string title, DateTime asOf, string source, string? route, string reason) =>
        F(code, domain, title, RiskBands.Insufficient, null, null, reason, DataKinds.Actual, asOf, source, route, reason);

    // ---- schedule ----------------------------------------------------------------------------------------------------------------
    /// <summary>Weight share of every leaf in the project (siblings normalised by weight, equal shares when all weights are zero).</summary>
    public static Dictionary<long, decimal> LeafShares(IReadOnlyList<WbsItemDto> items)
    {
        var children = items.ToLookup(i => i.ParentId);
        var result = new Dictionary<long, decimal>();
        void Walk(long? parent, decimal share)
        {
            var kids = children[parent].ToList();
            if (kids.Count == 0) return;
            var total = kids.Sum(k => k.Weight);
            foreach (var k in kids)
            {
                var s = share * (total == 0 ? 1m / kids.Count : k.Weight / total);
                if (children[k.Id].Any()) Walk(k.Id, s);
                else result[k.Id] = s;
            }
        }
        Walk(null, 1m);
        return result;
    }

    /// <summary>Planned % complete today: Σ leaf share × elapsed fraction of its planned window, over the leaves that have planned dates.</summary>
    public static (decimal? PlannedPct, decimal Coverage) PlannedProgress(IReadOnlyList<WbsItemDto> items, DateOnly today)
    {
        var shares = LeafShares(items);
        var byId = items.ToDictionary(i => i.Id);
        decimal coverage = 0, planned = 0;
        foreach (var (id, share) in shares)
        {
            var it = byId[id];
            if (it.PlannedStart is not { } start || it.PlannedEnd is not { } end || end < start) continue;
            coverage += share;
            decimal frac = today < start ? 0 : today >= end ? 1 : (decimal)(today.DayNumber - start.DayNumber + 1) / (end.DayNumber - start.DayNumber + 1);
            planned += share * frac;
        }
        return coverage <= 0 ? (null, 0) : (Math.Round(planned / coverage * 100, 1, MidpointRounding.AwayFromZero), coverage);
    }

    private static IEnumerable<RiskFactor> Schedule(ProjectSignals s)
    {
        var p = s.Project;
        var route = ProjectRoute(p.Id, "progress");
        const string src = "Tiến độ dự án (WBS, khối lượng đã xác nhận)";
        if (s.Wbs is null)
        {
            var reason = s.Errors.GetValueOrDefault(RiskDomains.Schedule) ?? "Không đọc được WBS.";
            yield return Missing("SCHEDULE_SLIP", RiskDomains.Schedule, "Chênh lệch tiến độ kế hoạch – thực tế", s.Now, src, route, reason);
        }
        else if (s.Wbs.Count == 0)
            yield return Missing("SCHEDULE_SLIP", RiskDomains.Schedule, "Chênh lệch tiến độ kế hoạch – thực tế", s.Now, src, route, "Dự án chưa có WBS.");
        else
        {
            var (planned, coverage) = PlannedProgress(s.Wbs, s.Today);
            if (planned is null || coverage < MinScheduleCoverage)
                yield return Missing("SCHEDULE_SLIP", RiskDomains.Schedule, "Chênh lệch tiến độ kế hoạch – thực tế", s.Now, src, route,
                    $"Chỉ {Pct(Math.Round(coverage * 100, 1))} khối lượng WBS có ngày bắt đầu/kết thúc kế hoạch (cần ≥ {Pct(MinScheduleCoverage * 100)}).");
            else
            {
                var gap = planned.Value - p.ProgressPercent;
                var band = gap < 5 ? RiskBands.Ok : gap < 10 ? RiskBands.Watch : gap < 20 ? RiskBands.High : RiskBands.Critical;
                yield return F("SCHEDULE_SLIP", RiskDomains.Schedule, "Chênh lệch tiến độ kế hoạch – thực tế", band,
                    $"Kế hoạch {Pct(planned.Value)} · thực tế {Pct(p.ProgressPercent)}", "Chậm ≥ 5 / 10 / 20 điểm % → theo dõi / cao / nghiêm trọng",
                    gap <= 0 ? $"Tiến độ đã xác nhận đạt hoặc vượt kế hoạch ({Pts(-gap)})." : $"Tiến độ đã xác nhận chậm {Pts(gap)} so với kế hoạch tại ngày {s.Today:dd/MM/yyyy}.",
                    DataKinds.Confirmed, s.Now, src, route);
            }

            var dated = s.Wbs.Where(w => w.IsLeaf && w.PlannedEnd is not null).ToList();
            if (dated.Count == 0)
                yield return Missing("SCHEDULE_OVERDUE_ITEMS", RiskDomains.Schedule, "Hạng mục quá hạn kế hoạch", s.Now, src, route, "Chưa hạng mục nào có ngày kết thúc kế hoạch.");
            else
            {
                var late = dated.Where(w => w.PlannedEnd < s.Today && w.ProgressPercent < 100).ToList();
                var band = late.Count == 0 ? RiskBands.Ok : late.Count <= 2 ? RiskBands.Watch : RiskBands.High;
                yield return F("SCHEDULE_OVERDUE_ITEMS", RiskDomains.Schedule, "Hạng mục quá hạn kế hoạch", band, $"{late.Count}/{dated.Count} hạng mục",
                    "1–2 hạng mục → theo dõi, ≥ 3 → cao",
                    late.Count == 0 ? "Không có hạng mục nào quá ngày kết thúc kế hoạch mà chưa xong."
                        : "Quá hạn chưa xong: " + string.Join(", ", late.OrderBy(w => w.PlannedEnd).Take(5).Select(w => $"{w.WbsCode} ({w.ProgressPercent:0.#}%)")) + ".",
                    DataKinds.Confirmed, s.Now, src, route);
            }
        }

        const string title = "Hạn hoàn thành dự án";
        if (p.PlannedEndDate is not { } due)
            yield return Missing("SCHEDULE_DEADLINE", RiskDomains.Schedule, title, s.Now, "Thông tin dự án", ProjectRoute(p.Id, "overview"), "Dự án chưa có ngày hoàn thành kế hoạch.");
        else
        {
            var daysLeft = due.DayNumber - s.Today.DayNumber;
            string band; string text;
            if (p.ProgressPercent >= 100) (band, text) = (RiskBands.Ok, "Khối lượng đã xác nhận đạt 100%.");
            else if (daysLeft < 0) (band, text) = (RiskBands.Critical, $"Đã quá ngày hoàn thành kế hoạch {-daysLeft} ngày, tiến độ xác nhận {Pct(p.ProgressPercent)}.");
            else if (daysLeft <= 30 && p.ProgressPercent < 90) (band, text) = (RiskBands.High, $"Còn {daysLeft} ngày đến hạn nhưng tiến độ mới {Pct(p.ProgressPercent)}.");
            else if (daysLeft <= 60 && p.ProgressPercent < 75) (band, text) = (RiskBands.Watch, $"Còn {daysLeft} ngày đến hạn, tiến độ {Pct(p.ProgressPercent)}.");
            else (band, text) = (RiskBands.Ok, $"Còn {daysLeft} ngày đến hạn hoàn thành, tiến độ {Pct(p.ProgressPercent)}.");
            yield return F("SCHEDULE_DEADLINE", RiskDomains.Schedule, title, band, $"Hạn {due:dd/MM/yyyy}",
                "Quá hạn → nghiêm trọng; ≤ 30 ngày & < 90% → cao; ≤ 60 ngày & < 75% → theo dõi", text, DataKinds.Confirmed, s.Now, "Thông tin dự án + tiến độ đã xác nhận",
                route);
        }
    }

    // ---- cost --------------------------------------------------------------------------------------------------------------------
    private static IEnumerable<RiskFactor> Cost(ProjectSignals s)
    {
        var p = s.Project;
        var route = ProjectRoute(p.Id, "profit");
        const string src = "Cost Intelligence (sổ chi phí, ngân sách, hợp đồng doanh thu)";
        if (s.Cost is not { } c)
        {
            var reason = s.Errors.GetValueOrDefault(RiskDomains.Cost) ?? "Không đọc được dữ liệu chi phí.";
            yield return Missing("COST_MARGIN", RiskDomains.Cost, "Biên lợi nhuận dự kiến", s.Now, src, route, reason);
            yield break;
        }

        if (c.MarginPct is not { } margin)
            yield return Missing("COST_MARGIN", RiskDomains.Cost, "Biên lợi nhuận dự kiến", c.AsOf, src, route,
                "Chưa có doanh thu hợp đồng để tính lợi nhuận dự kiến.");
        else if (c.CurrentBudget <= 0 && c.EstimateAtCompletion <= 0)
            // with neither a budget nor any cost the "margin" is just revenue over nothing – not evidence the project is profitable
            yield return Missing("COST_MARGIN", RiskDomains.Cost, "Biên lợi nhuận dự kiến", c.AsOf, src, route,
                "Chưa có ngân sách và chưa ghi nhận chi phí nên chưa đánh giá được biên lợi nhuận.");
        else
        {
            string band; string text;
            if (margin < 0) (band, text) = (RiskBands.Critical, $"Dự báo lỗ: biên dự kiến {Pct(margin)}.");
            else if (c.BudgetedMarginPct is { } planned)
            {
                var drop = planned - margin;
                band = drop >= 5 ? RiskBands.High : drop >= 2 ? RiskBands.Watch : RiskBands.Ok;
                text = drop > 0 ? $"Biên dự kiến {Pct(margin)}, thấp hơn biên theo ngân sách {Pct(planned)} ({Pts(drop)})."
                    : $"Biên dự kiến {Pct(margin)}, không thấp hơn biên theo ngân sách {Pct(planned)}.";
            }
            else (band, text) = (margin < 3 ? RiskBands.Watch : RiskBands.Ok, $"Biên dự kiến {Pct(margin)} (chưa có biên theo ngân sách để so).");
            if (c.Warnings.Count > 0) text += " Lưu ý phương pháp: " + c.Warnings[0];
            yield return F("COST_MARGIN", RiskDomains.Cost, "Biên lợi nhuận dự kiến", band, Pct(margin),
                "Lỗ → nghiêm trọng; thấp hơn ngân sách ≥ 5 / 2 điểm % → cao / theo dõi", text, DataKinds.Forecast, c.AsOf, src, route);
        }

        if (c.CurrentBudget <= 0)
            yield return Missing("COST_OVERRUN", RiskDomains.Cost, "Dự báo chi phí so với ngân sách", c.AsOf, src, route, "Dự án chưa có ngân sách hiện hành.");
        else
        {
            var over = (c.EstimateAtCompletion - c.CurrentBudget) / c.CurrentBudget * 100;
            var band = over > 10 ? RiskBands.High : over > 3 ? RiskBands.Watch : RiskBands.Ok;
            yield return F("COST_OVERRUN", RiskDomains.Cost, "Dự báo chi phí so với ngân sách", band,
                $"EAC {Money(c.EstimateAtCompletion, p.CurrencyCode)} / ngân sách {Money(c.CurrentBudget, p.CurrencyCode)}", "Vượt > 3% → theo dõi, > 10% → cao",
                over > 0 ? $"Chi phí dự kiến khi hoàn thành vượt ngân sách {Pct(Math.Round(over, 1))}." : "Chi phí dự kiến khi hoàn thành nằm trong ngân sách.",
                DataKinds.Forecast, c.AsOf, src, route);
        }

        var points = c.Trend.Where(t => t.MarginPct is not null && t.Date >= s.Today.AddDays(-30)).OrderBy(t => t.Date).ToList();
        if (points.Count < 2)
            yield return Missing("COST_EROSION", RiskDomains.Cost, "Xu hướng biên lợi nhuận 30 ngày", c.AsOf, "Ảnh chụp lợi nhuận theo kỳ", route,
                "Chưa đủ 2 ảnh chụp lợi nhuận trong 30 ngày để xem xu hướng.");
        else
        {
            var drop = points[0].MarginPct!.Value - points[^1].MarginPct!.Value;
            var band = drop >= 3 ? RiskBands.High : drop >= 1.5m ? RiskBands.Watch : RiskBands.Ok;
            yield return F("COST_EROSION", RiskDomains.Cost, "Xu hướng biên lợi nhuận 30 ngày", band,
                $"{Pct(points[0].MarginPct!.Value)} → {Pct(points[^1].MarginPct!.Value)}", "Giảm ≥ 1,5 / 3 điểm % → theo dõi / cao",
                drop > 0 ? $"Biên dự kiến giảm {Pts(drop)} từ {points[0].Date:dd/MM} đến {points[^1].Date:dd/MM}." : "Biên dự kiến không giảm trong 30 ngày.",
                DataKinds.Forecast, c.AsOf, "Ảnh chụp lợi nhuận theo kỳ", route);
        }

        var aBand = c.HighAnomalies > 0 ? RiskBands.High : c.OpenAnomalies > 0 ? RiskBands.Watch : RiskBands.Ok;
        yield return F("COST_ANOMALY", RiskDomains.Cost, "Cảnh báo bất thường chi phí đang mở", aBand, $"{c.OpenAnomalies} mở · {c.HighAnomalies} mức cao",
            "Có cảnh báo → theo dõi; có cảnh báo mức cao → cao",
            c.OpenAnomalies == 0 ? "Không có cảnh báo bất thường chi phí đang mở." : $"{c.OpenAnomalies} cảnh báo bất thường đang chờ xử lý (phát hiện bằng quy tắc, cần người kiểm tra).",
            DataKinds.Inferred, c.AsOf, "Bộ phát hiện bất thường chi phí", route);
    }

    // ---- cash --------------------------------------------------------------------------------------------------------------------
    private static IEnumerable<RiskFactor> Cash(ProjectSignals s)
    {
        var p = s.Project;
        var route = ProjectRoute(p.Id, "cashflow");
        const string src = "Dòng tiền (đã thu / đã chi, công nợ)";
        if (s.Cash is not { } c)
        {
            yield return Missing("CASH_POSITION", RiskDomains.Cash, "Dòng tiền ròng của dự án", s.Now, src, route,
                s.Errors.GetValueOrDefault(RiskDomains.Cash) ?? "Không đọc được dữ liệu dòng tiền.");
            yield break;
        }
        if (c.Received == 0 && c.Paid == 0)
            yield return F("CASH_POSITION", RiskDomains.Cash, "Dòng tiền ròng của dự án", RiskBands.Ok, "Chưa phát sinh thu/chi", null,
                "Dự án chưa có giao dịch thu hoặc chi đã xác nhận.", DataKinds.Actual, c.AsOf, src, route);
        else
        {
            var position = c.Position ?? c.Received - c.Paid;
            var basis = Math.Max(p.ContractValue ?? 0, c.Paid);
            var ratio = position >= 0 || basis <= 0 ? 0 : -position / basis * 100;
            var band = position >= 0 ? RiskBands.Ok : ratio >= 25 ? RiskBands.Critical : ratio >= 10 ? RiskBands.High : RiskBands.Watch;
            yield return F("CASH_POSITION", RiskDomains.Cash, "Dòng tiền ròng của dự án", band, Money(position, p.CurrencyCode),
                "Âm → theo dõi; âm ≥ 10% / 25% giá trị hợp đồng → cao / nghiêm trọng",
                position >= 0 ? $"Đã thu {Money(c.Received, p.CurrencyCode)}, đã chi {Money(c.Paid, p.CurrencyCode)}: dự án không phải ứng vốn."
                    : $"Đã chi nhiều hơn đã thu {Money(-position, p.CurrencyCode)} ({Pct(Math.Round(ratio, 1))} giá trị cơ sở): doanh nghiệp đang ứng vốn cho dự án.",
                DataKinds.Actual, c.AsOf, src, route);
        }

        var share = c.ReceivablesOpen > 0 ? c.ReceivablesOverdue / c.ReceivablesOpen * 100 : 0;
        var big = p.ContractValue is > 0 && c.ReceivablesOverdue >= p.ContractValue.Value * 0.10m;
        var rBand = c.ReceivablesOverdue <= 0 ? RiskBands.Ok : share >= 50 || big ? RiskBands.High : RiskBands.Watch;
        yield return F("CASH_RECEIVABLE_OVERDUE", RiskDomains.Cash, "Công nợ phải thu quá hạn", rBand, Money(c.ReceivablesOverdue, p.CurrencyCode),
            "Có quá hạn → theo dõi; ≥ 50% công nợ mở hoặc ≥ 10% giá trị hợp đồng → cao",
            c.ReceivablesOverdue <= 0 ? "Không có công nợ phải thu quá hạn." : $"Quá hạn {Pct(Math.Round(share, 1))} trên tổng công nợ phải thu đang mở {Money(c.ReceivablesOpen, p.CurrencyCode)}.",
            DataKinds.Actual, c.AsOf, "Công nợ phải thu", route);
    }

    // ---- contract ----------------------------------------------------------------------------------------------------------------
    private static IEnumerable<RiskFactor> Contract(ProjectSignals s)
    {
        var p = s.Project;
        var route = ProjectRoute(p.Id, "contracts");
        const string src = "Contract Intelligence (nghĩa vụ, sự kiện, khiếu nại)";
        if (s.Contract is not { } c)
        {
            yield return Missing("CONTRACT_NOTICE", RiskDomains.Contract, "Hạn thông báo theo hợp đồng", s.Now, src, route,
                s.Errors.GetValueOrDefault(RiskDomains.Contract) ?? "Không đọc được dữ liệu hợp đồng.");
            yield break;
        }
        if (c.Contracts == 0)
        {
            yield return Missing("CONTRACT_NOTICE", RiskDomains.Contract, "Hạn thông báo theo hợp đồng", c.AsOf, src, route, "Dự án chưa có hợp đồng.");
            yield break;
        }
        var nBand = c.NoticesOverdue > 0 ? RiskBands.Critical : c.NoticesDueSoon > 0 ? RiskBands.High : RiskBands.Ok;
        yield return F("CONTRACT_NOTICE", RiskDomains.Contract, "Hạn thông báo theo hợp đồng", nBand, $"{c.NoticesOverdue} quá hạn · {c.NoticesDueSoon} trong 7 ngày",
            "Sắp đến hạn (7 ngày) → cao; đã quá hạn → nghiêm trọng (có thể mất quyền khiếu nại)",
            c.NoticesOverdue > 0 ? $"{c.NoticesOverdue} sự kiện hợp đồng đã quá hạn gửi thông báo mà chưa ghi nhận đã gửi."
                : c.NoticesDueSoon > 0 ? $"{c.NoticesDueSoon} sự kiện phải gửi thông báo trước {c.NextNoticeDue:dd/MM/yyyy}." : "Không có hạn thông báo nào sắp đến hoặc đã lỡ.",
            DataKinds.Actual, c.AsOf, src, route);

        var oBand = c.OverdueObligations >= 3 ? RiskBands.High : c.OverdueObligations > 0 || c.ObligationsDueSoon > 0 ? RiskBands.Watch : RiskBands.Ok;
        yield return F("CONTRACT_OBLIGATION", RiskDomains.Contract, "Nghĩa vụ hợp đồng của ta", oBand, $"{c.OverdueObligations} quá hạn · {c.ObligationsDueSoon} trong 14 ngày",
            "Có quá hạn hoặc sắp đến hạn → theo dõi; ≥ 3 quá hạn → cao",
            c.OverdueObligations > 0 ? $"{c.OverdueObligations} nghĩa vụ của ta đã quá hạn và chưa hoàn thành." : "Không có nghĩa vụ của ta quá hạn.",
            DataKinds.Actual, c.AsOf, src, route);

        var eBand = c.ImpactEventsWithoutClaim > 0 ? RiskBands.Watch : RiskBands.Ok;
        yield return F("CONTRACT_UNCLAIMED", RiskDomains.Contract, "Sự kiện ảnh hưởng chưa có hồ sơ khiếu nại", eBand,
            $"{c.ImpactEventsWithoutClaim}/{c.OpenImpactEvents} sự kiện", "Có sự kiện ảnh hưởng (ngày/tiền) chưa gắn khiếu nại → theo dõi",
            c.ImpactEventsWithoutClaim > 0 ? $"{c.ImpactEventsWithoutClaim} sự kiện có ảnh hưởng thời gian/chi phí chưa được dùng làm bằng chứng trong hồ sơ khiếu nại nào."
                : "Mọi sự kiện có ảnh hưởng đều đã có hồ sơ khiếu nại hoặc đã đóng.",
            DataKinds.Actual, c.AsOf, src, route);
    }

    // ---- field -------------------------------------------------------------------------------------------------------------------
    private static IEnumerable<RiskFactor> Field(ProjectSignals s)
    {
        var p = s.Project;
        var route = ProjectRoute(p.Id, "field");
        const string src = "Field Intelligence (vấn đề hiện trường, NCR, sự cố)";
        if (s.Field is not { } f)
        {
            yield return Missing("FIELD_SEVERE", RiskDomains.Field, "Vấn đề hiện trường nghiêm trọng", s.Now, src, route,
                s.Errors.GetValueOrDefault(RiskDomains.Field) ?? "Không đọc được dữ liệu hiện trường.");
            yield break;
        }
        var sBand = f.OpenHighOrCritical >= 3 ? RiskBands.Critical : f.OpenHighOrCritical > 0 || f.OpenIncidents > 0 ? RiskBands.High
            : f.OpenNcrs > 0 ? RiskBands.Watch : RiskBands.Ok;
        yield return F("FIELD_SEVERE", RiskDomains.Field, "Vấn đề hiện trường nghiêm trọng", sBand,
            $"{f.OpenHighOrCritical} vấn đề mức cao · {f.OpenIncidents} sự cố · {f.OpenNcrs} NCR", "NCR mở → theo dõi; vấn đề mức cao/sự cố → cao; ≥ 3 vấn đề mức cao → nghiêm trọng",
            f.OpenHighOrCritical + f.OpenIncidents == 0 ? "Không có vấn đề mức cao hay sự cố đang mở."
                : "Có vấn đề/sự cố mức cao đang mở – cần người có chuyên môn đánh giá; hệ thống không kết luận về an toàn.",
            DataKinds.Actual, f.AsOf, src, route);
        var oBand = f.Overdue >= 5 ? RiskBands.High : f.Overdue > 0 || f.DiaryMissingDays.Count >= 3 ? RiskBands.Watch : RiskBands.Ok;
        yield return F("FIELD_OVERDUE", RiskDomains.Field, "Vấn đề quá hạn & nhật ký thiếu", oBand,
            $"{f.Overdue} quá hạn · {f.DiaryMissingDays.Count} ngày thiếu nhật ký", "Có quá hạn hoặc ≥ 3 ngày thiếu nhật ký → theo dõi; ≥ 5 quá hạn → cao",
            $"{f.Overdue} vấn đề quá hạn xử lý, {f.AwaitingVerification} chờ xác minh; {f.DiaryMissingDays.Count} ngày gần đây chưa có nhật ký.",
            DataKinds.Actual, f.AsOf, src, route);
    }

    // ---- client ------------------------------------------------------------------------------------------------------------------
    private static IEnumerable<RiskFactor> Client(ProjectSignals s)
    {
        if (s.Client is not { } c || (!c.PortalEnabled && c.Pending == 0 && c.NeedsInfo == 0)) yield break; // not applicable without a portal
        var band = c.Overdue > 0 && c.MaxDaysOverdue > 14 ? RiskBands.High : c.Overdue > 0 || c.NeedsInfo > 0 ? RiskBands.Watch : RiskBands.Ok;
        yield return F("CLIENT_APPROVAL", RiskDomains.Client, "Hồ sơ chờ chủ đầu tư phê duyệt", band,
            $"{c.Pending} chờ duyệt · {c.Overdue} quá hạn · {c.NeedsInfo} cần bổ sung", "Quá hạn hoặc CĐT yêu cầu bổ sung → theo dõi; quá hạn > 14 ngày → cao",
            c.Overdue > 0 ? $"{c.Overdue} hồ sơ quá hạn phản hồi của CĐT (lâu nhất {c.MaxDaysOverdue} ngày)." : c.NeedsInfo > 0 ? $"CĐT yêu cầu bổ sung {c.NeedsInfo} hồ sơ."
                : "Không có hồ sơ quá hạn phản hồi.",
            DataKinds.Actual, c.AsOf, "Cổng chủ đầu tư (phê duyệt)", ProjectRoute(s.Project.Id, "client-portal"));
    }

    // ================================================================== overall
    public static (int Score, string Level, int Assessed, int Insufficient) Overall(IReadOnlyCollection<RiskFactor> factors)
    {
        var assessed = factors.Where(f => f.Level != RiskBands.Insufficient).ToList();
        var insufficient = factors.Count - assessed.Count;
        if (assessed.Count == 0) return (0, RiskBands.Unknown, 0, insufficient);
        var top = assessed.Max(f => f.Score);
        var serious = assessed.Count(f => RiskBands.Rank(f.Level) >= RiskBands.Rank(RiskBands.High));
        var score = Math.Min(100, top + Math.Max(0, serious - 1) * 3);
        var level = score >= 85 ? RiskBands.Critical : score >= 65 ? RiskBands.High : score >= 35 ? RiskBands.Watch : RiskBands.Low;
        return (score, level, assessed.Count, insufficient);
    }

    public static RiskAssessment Evaluate(ProjectSignals s)
    {
        var factors = Assess(s);
        var (score, level, assessed, insufficient) = Overall(factors);
        return new RiskAssessment(s.Project.Id, s.Now, score, level, assessed, insufficient, factors);
    }

    // ================================================================== cross-module recommendations
    private static bool AtLeast(RiskFactor? f, string band) => f is not null && RiskBands.Rank(f.Level) >= RiskBands.Rank(band);

    public static IReadOnlyList<RecommendationDraft> Recommend(ProjectSignals s, IReadOnlyList<RiskFactor> factors)
    {
        var by = factors.ToDictionary(f => f.Code);
        RiskFactor? Get(string code) => by.GetValueOrDefault(code);
        var p = s.Project;
        var list = new List<RecommendationDraft>();
        void Add(string rule, string severity, string title, string explanation, string action, string tab, params RiskFactor?[] evidence)
        {
            var ev = evidence.Where(e => e is not null).Select(e => new RecommendationEvidence(e!.Code, e.Domain, e.Title, e.Level, e.Value, e.DataKind, e.AsOf,
                e.Source.Label, e.Source.Route)).ToList();
            list.Add(new RecommendationDraft(rule, rule, severity, title, explanation, action, ProjectRoute(p.Id, tab),
                ev.Select(e => e.Domain).Distinct().OrderBy(d => d).ToList(), ev));
        }

        var slip = Get("SCHEDULE_SLIP");
        var deadline = Get("SCHEDULE_DEADLINE");
        var lateItems = Get("SCHEDULE_OVERDUE_ITEMS");
        var scheduleBad = AtLeast(slip, RiskBands.High) ? slip : AtLeast(deadline, RiskBands.High) ? deadline : null;

        if (scheduleBad is not null && s.Contract is { ImpactEventsWithoutClaim: > 0 } ce)
            Add("DELAY_CLAIM", "HIGH", "Tiến độ chậm có sự kiện hợp đồng chưa được khiếu nại",
                $"Tiến độ đang ở mức {BandLabel(scheduleBad.Level)} trong khi {ce.ImpactEventsWithoutClaim} sự kiện hợp đồng có ảnh hưởng thời gian/chi phí chưa có hồ sơ khiếu nại.",
                "Rà soát các sự kiện hợp đồng có ảnh hưởng và cân nhắc lập hồ sơ khiếu nại gia hạn/chi phí (bản nháp – cần người có thẩm quyền duyệt trước khi gửi).",
                "contracts", scheduleBad, Get("CONTRACT_UNCLAIMED"));

        if (AtLeast(Get("CONTRACT_NOTICE"), RiskBands.High))
            Add("NOTICE_DEADLINE", "HIGH", "Hạn gửi thông báo theo hợp đồng", Get("CONTRACT_NOTICE")!.Explanation,
                "Chuẩn bị và gửi thông báo theo điều khoản trước hạn, sau đó ghi nhận đã gửi trong hợp đồng để giữ quyền khiếu nại.", "contracts", Get("CONTRACT_NOTICE"));

        var margin = Get("COST_MARGIN");
        var costBad = new[] { margin, Get("COST_EROSION"), Get("COST_OVERRUN") }.Where(f => AtLeast(f, RiskBands.High)).ToList();
        if (costBad.Count > 0 && AtLeast(Get("COST_ANOMALY"), RiskBands.Watch))
            Add("MARGIN_ANOMALY", "HIGH", "Lợi nhuận suy giảm và có cảnh báo chi phí chưa xử lý",
                $"{string.Join("; ", costBad.Select(f => f!.Title + " ở mức " + BandLabel(f.Level)))}; đồng thời còn cảnh báo bất thường chi phí đang mở.",
                "Xử lý các cảnh báo bất thường chi phí (giá mua, trùng hóa đơn, vượt định mức) trước khi phát sinh thêm cam kết mua hàng/thầu phụ.",
                "profit", [.. costBad, Get("COST_ANOMALY")]);

        if (AtLeast(margin, RiskBands.Watch) && AtLeast(slip, RiskBands.High))
            Add("MARGIN_SCHEDULE", "MEDIUM", "Chậm tiến độ đang ảnh hưởng lợi nhuận",
                "Biên dự kiến đã giảm trong khi tiến độ xác nhận chậm so với kế hoạch; chi phí gián tiếp và chi phí kéo dài có thể chưa có trong dự báo.",
                "Cập nhật dự báo chi phí còn lại (ETC) theo tiến độ thực tế cho các mã chi phí gián tiếp/thời gian.", "profit", margin, slip);

        var position = Get("CASH_POSITION");
        var receivable = Get("CASH_RECEIVABLE_OVERDUE");
        if (AtLeast(receivable, RiskBands.Watch) && AtLeast(position, RiskBands.Watch))
            Add("COLLECT_CASH", "HIGH", "Dự án đang ứng vốn và có công nợ phải thu quá hạn",
                "Dự án đã chi nhiều hơn đã thu trong khi còn công nợ phải thu quá hạn.",
                "Ưu tiên đôn đốc thu hồi công nợ quá hạn của dự án; xem lại kế hoạch chi tuần của dự án trên màn dòng tiền.", "cashflow", position, receivable);

        var client = Get("CLIENT_APPROVAL");
        if (AtLeast(client, RiskBands.Watch) && (AtLeast(receivable, RiskBands.Watch) || AtLeast(position, RiskBands.Watch)))
            Add("CLIENT_APPROVAL_CASH", "MEDIUM", "Hồ sơ chờ CĐT có thể làm chậm thu tiền",
                "Có hồ sơ quá hạn phản hồi hoặc cần bổ sung trên cổng CĐT trong khi dòng tiền dự án đang căng.",
                "Liên hệ CĐT để xử lý hồ sơ đang chờ (bổ sung thông tin nếu được yêu cầu) để không chậm nghiệm thu/thanh toán.", "client-portal", client,
                AtLeast(receivable, RiskBands.Watch) ? receivable : position);

        var severe = Get("FIELD_SEVERE");
        if (AtLeast(severe, RiskBands.High) && (AtLeast(slip, RiskBands.Watch) || AtLeast(lateItems, RiskBands.Watch)))
            Add("FIELD_SCHEDULE", "HIGH", "Vấn đề hiện trường nghiêm trọng trong lúc tiến độ đang chậm",
                "Có vấn đề/sự cố mức cao đang mở trong khi tiến độ hoặc hạng mục đang chậm so với kế hoạch.",
                "Ưu tiên xử lý vấn đề hiện trường mức cao và nhờ người có chuyên môn đánh giá ảnh hưởng tới các hạng mục đang chậm.", "field", severe,
                AtLeast(slip, RiskBands.Watch) ? slip : lateItems);

        var missing = factors.Where(f => f.Level == RiskBands.Insufficient).ToList();
        if (missing.Count >= 3)
            Add("DATA_GAPS", "LOW", "Thiếu dữ liệu nền để đánh giá dự án",
                $"{missing.Count} yếu tố chưa đánh giá được: " + string.Join("; ", missing.Take(4).Select(m => m.Title + " – " + m.Explanation.TrimEnd('.'))) + ".",
                "Bổ sung dữ liệu nền (WBS có ngày kế hoạch, ngày hoàn thành, ngân sách, hợp đồng doanh thu) để hệ thống đánh giá đầy đủ.", "overview", [.. missing.Take(4)]);
        return list;
    }

    // ================================================================== reader projection
    public static string Summary(VisibleAssessment v)
    {
        if (v.OverallLevel == RiskBands.Unknown) return "Chưa đủ dữ liệu để đánh giá rủi ro tổng hợp trong phạm vi quyền của bạn.";
        return $"Mức rủi ro tổng hợp {LevelLabel(v.OverallLevel)} (điểm {v.OverallScore}/100) dựa trên {v.Assessed} yếu tố bạn có quyền xem"
            + (v.Insufficient > 0 ? $"; {v.Insufficient} yếu tố chưa đủ dữ liệu." : ".");
    }

    public static string LevelLabel(string level) => level switch
    {
        RiskBands.Low => "THẤP", RiskBands.Ok => "ỔN", RiskBands.Watch => "CẦN THEO DÕI", RiskBands.High => "CAO", RiskBands.Critical => "NGHIÊM TRỌNG",
        RiskBands.Insufficient => "THIẾU DỮ LIỆU", _ => "CHƯA ĐÁNH GIÁ",
    };

    public static string KindLabel(string kind) => kind switch
    {
        DataKinds.Actual => "thực tế", DataKinds.Forecast => "dự báo", DataKinds.Inferred => "suy luận", DataKinds.Confirmed => "đã xác nhận",
        DataKinds.Plan => "kế hoạch", _ => kind,
    };
}
