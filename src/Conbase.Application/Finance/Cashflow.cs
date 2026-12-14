using Conbase.Shared;

namespace Conbase.Application.Finance;

// =====================================================================================================================================
// S3 – Cashflow & Financing Intelligence: read models, inputs and the deterministic forecast engine.
// The forecast is computed from records that already exist; nothing here is AI-inferred and nothing is written to any ledger.
// =====================================================================================================================================

public static class CashflowTypes
{
    /// <summary>Recorded in the books: bank balances, payables / receivables (amount and due date), payment orders already created.</summary>
    public const string Actual = "ACTUAL";
    /// <summary>Decided or entered by a person: approved weekly payment plan lines, expected cash items.</summary>
    public const string UserConfirmed = "USER_CONFIRMED";
    /// <summary>Projected by a stated rule from contracts, payment terms, schedule, purchase orders and remaining budget.</summary>
    public const string Forecast = "FORECAST";
    /// <summary>Added or changed by a what-if scenario (never part of the base forecast).</summary>
    public const string Scenario = "SCENARIO";

    public static readonly string[] InCategories =
        ["CUSTOMER_ADVANCE", "CUSTOMER_PROGRESS", "CUSTOMER_RECEIVABLE", "CUSTOMER_RETENTION", "CUSTOMER_OTHER", "OTHER_INCOME", "FINANCING_IN"];
    public static readonly string[] OutCategories =
        ["MATERIAL", "SUBCONTRACT", "LABOR", "EQUIPMENT", "SITE", "TAX", "OVERHEAD", "FINANCING_OUT", "OTHER"];
    public static readonly string[] ItemCategoriesIn = ["CUSTOMER", "OTHER_INCOME", "FINANCING_IN"];
    public static readonly string[] ItemCategoriesOut = ["LABOR", "EQUIPMENT", "SITE", "TAX", "OVERHEAD", "FINANCING_OUT", "OTHER"];
    public static readonly string[] Grains = ["DAY", "WEEK", "MONTH", "QUARTER"];
    public static readonly string[] AdjustmentTypes = ["CUSTOMER_DELAY", "MATERIAL_PRICE", "PROGRESS_DELAY", "SUBCONTRACTOR_EARLY", "EXTRA_COST"];
    public const int MaxHorizonDays = 730, DefaultHorizonDays = 180, MaxDailyDays = 120, MaxLines = 3000;
}

// ---- inputs (rows read from the existing modules) ----------------------------------------------------------------------------------
public sealed record CfBank(long Id, string AccountCode, string BankName, string CurrencyCode, decimal Balance, decimal MinimumBalance, decimal PendingOut,
    decimal Available);
public sealed record CfPayable(long Id, string PayableNo, string? PartnerName, long? ProjectId, string? ProjectCode, long? ContractId, string? ContractNo,
    string? ContractType, bool FromPurchaseOrder, string SourceType, string Description, decimal OpenAmount, DateOnly DueDate);
public sealed record CfOrder(long Id, string OrderNo, long PayableId, decimal Amount, string Status);
public sealed record CfPlanLine(long Id, string PlanNo, long PayableId, decimal Amount, DateOnly WeekStart, DateOnly WeekEnd);
public sealed record CfReceivable(long Id, string ReceivableNo, string? PartnerName, long ProjectId, string ProjectCode, long? ContractId, string SourceType,
    string Description, decimal OpenAmount, DateOnly DueDate);
public sealed record CfContract(long Id, string ContractNo, string ContractName, string ContractType, string Direction, long ProjectId, string ProjectCode,
    string? PartnerName, string CurrencyCode, decimal CurrentValue, decimal VatRate, decimal AdvancePercent, decimal RetentionPercent, int WarrantyMonths,
    DateOnly? SignedDate, DateOnly? EffectiveDate, DateOnly? ExpiryDate, string Status, decimal Billed, bool HasAdvanceDebt, decimal RetentionReleased);
public sealed record CfTerm(long ContractId, int TermNo, string TermType, string Description, decimal? Percent, decimal? Amount, int? DueDays,
    DateOnly? PlannedDate, DateOnly? MilestoneDate, string? MilestoneStatus);
public sealed record CfContractWbs(long ContractId, decimal Remaining, DateOnly? PlannedStart, DateOnly? PlannedEnd);
public sealed record CfWbsLeaf(long ProjectId, decimal Weight, decimal ProgressPercent, DateOnly? PlannedStart, DateOnly? PlannedEnd);
public sealed record CfProject(long Id, string ProjectCode, string ProjectName, string Status, DateOnly? StartDate, DateOnly? PlannedEndDate,
    string CurrencyCode, bool HasApprovedBudget, int RevenueContracts);
public sealed record CfBudgetRemain(long ProjectId, string CostElement, decimal Remaining);
public sealed record CfPo(long Id, string PoNo, long ProjectId, string ProjectCode, string? SupplierName, string CurrencyCode, DateOnly OrderDate,
    DateOnly? ExpectedDeliveryDate, decimal Remaining);
public sealed record CfItem(long Id, long? ProjectId, string? ProjectCode, string Direction, string Category, string Description, decimal Amount,
    DateOnly StartDate, string Recurrence, DateOnly? EndDate);

public sealed record CashflowInputs(DateOnly Today, string BaseCurrency, IReadOnlyList<CfBank> Banks, IReadOnlyList<CfPayable> Payables,
    IReadOnlyList<CfOrder> Orders, IReadOnlyList<CfPlanLine> PlanLines, IReadOnlyList<CfReceivable> Receivables, IReadOnlyList<CfContract> Contracts,
    IReadOnlyList<CfTerm> Terms, IReadOnlyList<CfContractWbs> ContractWbs, IReadOnlyList<CfWbsLeaf> WbsLeaves, IReadOnlyList<CfProject> Projects,
    IReadOnlyList<CfBudgetRemain> BudgetRemaining, IReadOnlyList<CfPo> PurchaseOrders, IReadOnlyList<CfItem> Items);

// ---- output -------------------------------------------------------------------------------------------------------------------------
/// <summary>One expected cash movement. <see cref="Date"/> is null when the source has no date to schedule it on (listed as unscheduled).</summary>
public sealed record CashflowLine(DateOnly? Date, string Direction, string Category, string DataType, string Method, string SourceType, long? SourceId,
    string SourceRef, long? ProjectId, string? ProjectCode, string? Counterparty, string Description, decimal Amount, bool ScheduleBased,
    string? ContractType);

public sealed record DataGap(string Code, string Severity, string Message, int Count, decimal Amount);

public sealed record CashflowPeriod(DateOnly Start, DateOnly End, string Label, decimal Opening, decimal CashIn, decimal CashOut, decimal Net, decimal Closing,
    decimal LowestBalance, DateOnly LowestDate, decimal? FundingGap, IReadOnlyDictionary<string, decimal> InByType, IReadOnlyDictionary<string, decimal> OutByType);

public sealed record CategoryTotal(string Direction, string Category, decimal Amount, decimal Actual, decimal UserConfirmed, decimal Forecast, decimal Scenario);

public sealed record BankBalanceDto(long Id, string AccountCode, string BankName, string CurrencyCode, decimal Balance, decimal MinimumBalance, bool Included);

public sealed record CashflowForecastDto(string Scope, long? ProjectId, string? ProjectCode, string CurrencyCode, DateTime AsOf, DateOnly From, DateOnly To,
    string Grain, long? ScenarioId, string? ScenarioName, decimal? OpeningBalance, string OpeningSource, decimal MinimumCash,
    IReadOnlyList<BankBalanceDto> BankAccounts, IReadOnlyList<CashflowPeriod> Periods, decimal TotalIn, decimal TotalOut, decimal Net,
    decimal? ClosingBalance, decimal? LowestBalance, DateOnly? LowestDate, decimal? FundingGap, DateOnly? FirstShortfallDate,
    decimal AfterHorizonIn, decimal AfterHorizonOut, decimal UnscheduledIn, decimal UnscheduledOut, decimal ScheduledSharePct,
    IReadOnlyList<CategoryTotal> Categories, IReadOnlyList<DataGap> DataGaps, IReadOnlyList<CashflowLine> Lines, IReadOnlyList<CashflowLine> Unscheduled,
    bool LinesTruncated);

// ---- engine -------------------------------------------------------------------------------------------------------------------------
public static class CashflowEngine
{
    private sealed record Segment(DateOnly From, DateOnly To, decimal Weight);
    private sealed record Profile(IReadOnlyList<Segment> Segments, string Method, string Label);

    public static DateOnly EndOfMonth(DateOnly d) => new DateOnly(d.Year, d.Month, 1).AddMonths(1).AddDays(-1);
    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;

    public static string PayableCategory(string? contractType, bool fromPo) => contractType switch
    {
        "SUBCONTRACT" => "SUBCONTRACT",
        "SUPPLY" => "MATERIAL",
        "EQUIPMENT_RENTAL" => "EQUIPMENT",
        "SERVICE" => "SITE",
        _ => fromPo ? "MATERIAL" : "OTHER",
    };

    public static string ElementCategory(string costElement) => costElement switch
    {
        "MATERIAL" => "MATERIAL", "LABOR" => "LABOR", "EQUIPMENT" => "EQUIPMENT", "SUBCONTRACT" => "SUBCONTRACT", "OVERHEAD" => "OVERHEAD", _ => "SITE",
    };

    public static string ItemCategory(string category) => category == "CUSTOMER" ? "CUSTOMER_OTHER" : category;

    /// <summary>
    /// Builds every expected cash movement from <paramref name="x"/>. Rules (also in docs/02):
    /// payables – pending payment orders today, approved weekly-plan lines in their week, the rest on the due date (overdue → today);
    /// receivables – on the due date; overdue ones are NOT assumed collected (listed as unscheduled);
    /// contracts – value incl. VAT not yet turned into a payable/receivable, split into advance, milestone terms, progress (spread over the
    /// schedule and paid at month end + the progress term's days) and retention (after warranty);
    /// purchase orders not under a contract and not yet invoiced – on the expected delivery date;
    /// remaining budget (budget − max(committed, incurred) per cost code) – spread over the project schedule;
    /// cash items entered by people – on their dates.
    /// </summary>
    public static (List<CashflowLine> Lines, List<DataGap> Gaps) Build(CashflowInputs x, DateOnly horizonEnd)
    {
        var today = x.Today;
        var lines = new List<CashflowLine>();
        var gaps = new List<DataGap>();
        void Gap(string code, string severity, string message, int count, decimal amount)
        {
            if (count > 0) gaps.Add(new DataGap(code, severity, message, count, Math.Round(amount, 0)));
        }

        // ---------------------------------------------------------------- payables (documents in the books)
        var ordersBy = x.Orders.ToLookup(o => o.PayableId);
        var plansBy = x.PlanLines.ToLookup(p => p.PayableId);
        int overduePay = 0; decimal overduePayAmt = 0;
        foreach (var p in x.Payables.Where(p => p.OpenAmount > 0))
        {
            var category = PayableCategory(p.ContractType, p.FromPurchaseOrder);
            var rest = p.OpenAmount;
            foreach (var o in ordersBy[p.Id])
            {
                var amt = Math.Min(o.Amount, rest);
                if (amt <= 0) continue;
                rest -= amt;
                lines.Add(new CashflowLine(today, "OUT", category, CashflowTypes.Actual, "PAYMENT_ORDER", "pay.PaymentOrder", o.Id, $"{o.OrderNo} ({p.PayableNo})",
                    p.ProjectId, p.ProjectCode, p.PartnerName, $"Lệnh chi đã lập, chờ ngân hàng xác nhận – {p.Description}", amt, false, p.ContractType));
            }
            foreach (var l in plansBy[p.Id])
            {
                var amt = Math.Min(l.Amount, rest);
                if (amt <= 0) continue;
                rest -= amt;
                lines.Add(new CashflowLine(Max(today, l.WeekStart), "OUT", category, CashflowTypes.UserConfirmed, "PAYMENT_PLAN", "pay.PaymentPlanLine", l.Id,
                    $"{l.PlanNo} ({p.PayableNo})", p.ProjectId, p.ProjectCode, p.PartnerName, $"Kế hoạch chi tuần đã duyệt – {p.Description}", amt, false, p.ContractType));
            }
            if (rest <= 0) continue;
            var overdue = p.DueDate < today;
            if (overdue) { overduePay++; overduePayAmt += rest; }
            lines.Add(new CashflowLine(Max(today, p.DueDate), "OUT", category, CashflowTypes.Actual, overdue ? "PAYABLE_OVERDUE" : "PAYABLE_DUE", "fin.Payable", p.Id,
                p.PayableNo, p.ProjectId, p.ProjectCode, p.PartnerName,
                (overdue ? $"Quá hạn từ {p.DueDate:dd/MM/yyyy} – " : "") + p.Description, rest, false, p.ContractType));
        }
        Gap("OVERDUE_PAYABLES", "WARNING", "Công nợ phải trả đã quá hạn – được tính chi ngay hôm nay.", overduePay, overduePayAmt);

        // ---------------------------------------------------------------- receivables
        int overdueRec = 0; decimal overdueRecAmt = 0;
        foreach (var r in x.Receivables.Where(r => r.OpenAmount > 0))
        {
            var category = r.SourceType switch { "ADVANCE" => "CUSTOMER_ADVANCE", "RETENTION_RELEASE" => "CUSTOMER_RETENTION", _ => "CUSTOMER_RECEIVABLE" };
            if (r.DueDate < today)
            {
                overdueRec++; overdueRecAmt += r.OpenAmount;
                lines.Add(new CashflowLine(null, "IN", category, CashflowTypes.Actual, "RECEIVABLE_OVERDUE", "fin.Receivable", r.Id, r.ReceivableNo, r.ProjectId,
                    r.ProjectCode, r.PartnerName, $"Quá hạn từ {r.DueDate:dd/MM/yyyy}, chưa có ngày thu mới – {r.Description}", r.OpenAmount, false, null));
                continue;
            }
            lines.Add(new CashflowLine(r.DueDate, "IN", category, CashflowTypes.Actual, "RECEIVABLE_DUE", "fin.Receivable", r.Id, r.ReceivableNo, r.ProjectId,
                r.ProjectCode, r.PartnerName, r.Description, r.OpenAmount, false, null));
        }
        Gap("OVERDUE_RECEIVABLES", "WARNING",
            "Công nợ phải thu đã quá hạn KHÔNG được tính là sẽ thu (chưa có ngày thu mới). Ghi khoản dự kiến thu nếu đã thống nhất ngày với khách hàng.",
            overdueRec, overdueRecAmt);

        // ---------------------------------------------------------------- contracts: what is not yet a payable / receivable
        var termsBy = x.Terms.ToLookup(t => t.ContractId);
        var wbsBy = x.ContractWbs.ToLookup(w => w.ContractId);
        var leavesBy = x.WbsLeaves.ToLookup(w => w.ProjectId);
        var projects = x.Projects.ToDictionary(p => p.Id);
        int foreign = 0; decimal foreignAmt = 0, unschedAmt = 0, lagAmt = 0; int unsched = 0, noLag = 0, suspended = 0; decimal suspendedAmt = 0;
        foreach (var c in x.Contracts)
        {
            var gross = Math.Round(c.CurrentValue * (1 + c.VatRate / 100m), 0);
            var remaining = gross - c.Billed;
            if (remaining < 1) continue;
            if (!string.Equals(c.CurrencyCode, x.BaseCurrency, StringComparison.OrdinalIgnoreCase)) { foreign++; foreignAmt += remaining; continue; }
            if (c.Status == "SUSPENDED") { suspended++; suspendedAmt += remaining; continue; }
            var isIn = c.Direction == "REVENUE";
            var dir = isIn ? "IN" : "OUT";
            var cat = isIn ? "CUSTOMER_PROGRESS" : PayableCategory(c.ContractType, false);
            var label = $"{c.ContractNo} – {c.ContractName}";
            CashflowLine L(DateOnly? date, string category, string method, decimal amount, string description, bool scheduleBased) =>
                new(date, dir, category, CashflowTypes.Forecast, method, "ctr.Contract", c.Id, c.ContractNo, c.ProjectId, c.ProjectCode, c.PartnerName,
                    description, amount, scheduleBased, c.ContractType);
            var terms = termsBy[c.Id].ToList();
            projects.TryGetValue(c.ProjectId, out var project);
            var profile = ContractProfile(c, wbsBy[c.Id].ToList(), leavesBy[c.ProjectId].ToList(), project, today);

            // retention: released after the warranty
            var retentionLeft = Math.Max(0, Math.Round(c.CurrentValue * c.RetentionPercent / 100m, 0) - c.RetentionReleased);
            var retention = Math.Min(remaining, retentionLeft);
            // advance: only when nothing has been billed yet and no advance document exists
            var advance = 0m;
            if (c.AdvancePercent > 0 && !c.HasAdvanceDebt && c.Billed == 0)
                advance = Math.Min(remaining - retention, Math.Round(c.CurrentValue * c.AdvancePercent / 100m, 0));
            var progress = remaining - retention - advance;

            if (advance > 0)
            {
                var t = terms.FirstOrDefault(t => t.TermType == "ADVANCE");
                DateOnly? d = t?.PlannedDate ?? (c.EffectiveDate ?? c.SignedDate)?.AddDays(t?.DueDays ?? 0);
                var line = L(d is { } dd ? Max(today, dd) : null, isIn ? "CUSTOMER_ADVANCE" : cat, "CONTRACT_ADVANCE", advance,
                    $"Tạm ứng {c.AdvancePercent:0.##}% theo hợp đồng {label} (chưa lập chứng từ)", false);
                lines.Add(line);
                if (line.Date is null) { unsched++; unschedAmt += advance; }
            }

            // milestone / final terms with a future date are scheduled on that date
            foreach (var t in terms.Where(t => t.TermType is "MILESTONE" or "FINAL").OrderBy(t => t.TermNo))
            {
                if (progress <= 0) break;
                if (t.MilestoneStatus == "CANCELLED") continue;
                var amount = t.Amount ?? (t.Percent is { } pc ? Math.Round(gross * pc / 100m, 0) : (decimal?)null);
                DateOnly? d = t.PlannedDate ?? t.MilestoneDate?.AddDays(t.DueDays ?? 0);
                if (amount is not { } a || a <= 0 || d is not { } date || date < today) continue; // past or undated → stays in the progress pool
                var amt = Math.Min(a, progress);
                progress -= amt;
                lines.Add(L(date, cat, "CONTRACT_MILESTONE", amt, $"Đợt {t.TermNo}: {t.Description} – {label}", true));
            }

            if (progress >= 1)
            {
                var lag = terms.Where(t => t.TermType == "PROGRESS" && t.DueDays is not null).Select(t => t.DueDays!.Value).DefaultIfEmpty(-1).Min();
                if (lag < 0) { noLag++; lagAmt += progress; lag = 0; }
                if (profile is null)
                {
                    unsched++; unschedAmt += progress;
                    lines.Add(L(null, cat, "CONTRACT_UNSCHEDULED", progress,
                        $"Giá trị còn lại theo khối lượng của {label}: không có ngày hợp đồng, kế hoạch WBS hay ngày dự án để phân bổ", true));
                }
                else
                {
                    foreach (var (month, amt) in Spread(progress, profile.Segments, today))
                        lines.Add(L(EndOfMonth(month).AddDays(lag), cat, profile.Method, amt,
                            $"Thanh toán khối lượng tháng {month:MM/yyyy} ({profile.Label}, trả sau {lag} ngày) – {label}", true));
                }
            }

            if (retention >= 1)
            {
                var t = terms.FirstOrDefault(t => t.TermType == "RETENTION_RELEASE");
                var end = c.ExpiryDate ?? profile?.Segments.Max(s => s.To);
                DateOnly? d = t?.PlannedDate ?? end?.AddMonths(c.WarrantyMonths);
                var line = L(d is { } dd ? Max(today, dd) : null, isIn ? "CUSTOMER_RETENTION" : cat, "CONTRACT_RETENTION", retention,
                    $"Hoàn trả giữ lại {c.RetentionPercent:0.##}% sau bảo hành {c.WarrantyMonths} tháng – {label}", false);
                lines.Add(line);
                if (line.Date is null) { unsched++; unschedAmt += retention; }
            }
        }
        Gap("FOREIGN_CURRENCY_CONTRACT", "WARNING", $"Hợp đồng bằng ngoại tệ không được tính (chưa có tỷ giá quy đổi về {x.BaseCurrency}).", foreign, foreignAmt);
        Gap("SUSPENDED_CONTRACT", "INFO", "Hợp đồng đang tạm dừng: phần chưa lập chứng từ không được dự báo.", suspended, suspendedAmt);
        Gap("PAYMENT_LAG_MISSING", "WARNING",
            "Hợp đồng không có đợt thanh toán theo khối lượng kèm số ngày: dự báo coi như được thanh toán ngay cuối tháng thực hiện.", noLag, lagAmt);

        // ---------------------------------------------------------------- purchase orders outside contracts, not yet invoiced
        int poForeign = 0, poNoDate = 0; decimal poForeignAmt = 0, poNoDateAmt = 0;
        foreach (var po in x.PurchaseOrders.Where(p => p.Remaining >= 1))
        {
            if (!string.Equals(po.CurrencyCode, x.BaseCurrency, StringComparison.OrdinalIgnoreCase)) { poForeign++; poForeignAmt += po.Remaining; continue; }
            DateOnly? d = po.ExpectedDeliveryDate is { } e ? Max(today, e) : null;
            if (d is null) { poNoDate++; poNoDateAmt += po.Remaining; }
            lines.Add(new CashflowLine(d, "OUT", "MATERIAL", CashflowTypes.Forecast, "PO_DELIVERY", "pur.PurchaseOrder", po.Id, po.PoNo, po.ProjectId, po.ProjectCode,
                po.SupplierName, $"Đơn hàng {po.PoNo} đã duyệt, chưa có hóa đơn – dự kiến trả khi giao hàng", po.Remaining, false, null));
        }
        foreign += poForeign; foreignAmt += poForeignAmt;
        Gap("FOREIGN_CURRENCY_PO", "WARNING", $"Đơn mua hàng bằng ngoại tệ không được tính (chưa có tỷ giá quy đổi về {x.BaseCurrency}).", poForeign, poForeignAmt);
        Gap("PO_DELIVERY_DATE_MISSING", "WARNING", "Đơn mua hàng chưa có ngày giao dự kiến: không xếp được vào kỳ nào.", poNoDate, poNoDateAmt);

        // ---------------------------------------------------------------- remaining budget (work not yet contracted / ordered)
        int noBudget = 0, budgetNoSchedule = 0; decimal budgetNoScheduleAmt = 0;
        foreach (var p in x.Projects.Where(p => p.Status == "ACTIVE"))
        {
            if (!p.HasApprovedBudget) { noBudget++; continue; }
            var remaining = x.BudgetRemaining.Where(b => b.ProjectId == p.Id && b.Remaining >= 1).ToList();
            if (remaining.Count == 0) continue;
            var profile = ProjectProfile(p, leavesBy[p.Id].ToList(), today);
            foreach (var b in remaining)
            {
                var cat = ElementCategory(b.CostElement);
                if (profile is null)
                {
                    budgetNoSchedule++; budgetNoScheduleAmt += b.Remaining;
                    lines.Add(new CashflowLine(null, "OUT", cat, CashflowTypes.Forecast, "BUDGET_UNSCHEDULED", "fin.Budget", p.Id, p.ProjectCode, p.Id, p.ProjectCode, null,
                        $"Ngân sách {b.CostElement} còn lại chưa cam kết – dự án không có kế hoạch WBS hay ngày bắt đầu/kết thúc", b.Remaining, true, null));
                    continue;
                }
                foreach (var (month, amt) in Spread(b.Remaining, profile.Segments, today))
                    lines.Add(new CashflowLine(EndOfMonth(month), "OUT", cat, CashflowTypes.Forecast, "BUDGET_" + profile.Method, "fin.Budget", p.Id, p.ProjectCode,
                        p.Id, p.ProjectCode, null, $"Ngân sách {b.CostElement} còn lại chưa ký hợp đồng/đặt hàng, tháng {month:MM/yyyy} ({profile.Label}, chưa gồm VAT)",
                        amt, true, null));
            }
        }
        unsched += budgetNoSchedule; unschedAmt += budgetNoScheduleAmt;
        Gap("BUDGET_MISSING", "WARNING", "Dự án đang thi công chưa có ngân sách được duyệt: phần chi cho công việc chưa ký hợp đồng/đặt hàng không dự báo được.",
            noBudget, 0);
        Gap("SCHEDULE_MISSING", "WARNING",
            "Khoản không có ngày để xếp kỳ (thiếu ngày hợp đồng, kế hoạch WBS và ngày dự án): được liệt kê riêng, không tính vào số dư từng kỳ.", unsched, unschedAmt);
        Gap("NO_REVENUE_CONTRACT", "INFO", "Dự án đang thi công chưa có hợp đồng doanh thu hiệu lực: không có nguồn dự báo tiền thu theo khối lượng.",
            x.Projects.Count(p => p.Status == "ACTIVE" && p.RevenueContracts == 0), 0);

        // ---------------------------------------------------------------- expected cash items entered by people
        foreach (var it in x.Items)
        {
            var dates = new List<DateOnly>();
            if (it.Recurrence == "NONE") { if (it.StartDate >= today) dates.Add(it.StartDate); }
            else
            {
                var step = it.Recurrence == "QUARTERLY" ? 3 : 1;
                var end = it.EndDate ?? horizonEnd;
                for (var k = 0; k < 400; k++)
                {
                    var d = it.StartDate.AddMonths(k * step);
                    if (d > end || d > horizonEnd.AddYears(1)) break;
                    if (d >= today) dates.Add(d);
                }
            }
            foreach (var d in dates)
                lines.Add(new CashflowLine(d, it.Direction, ItemCategory(it.Category), CashflowTypes.UserConfirmed, "MANUAL_ITEM", "fin.CashflowItem", it.Id,
                    $"KDT-{it.Id}", it.ProjectId, it.ProjectCode, null, it.Description, it.Amount, false, null));
        }
        return (lines, gaps);
    }

    /// <summary>Applies a what-if scenario to a copy of the lines. Nothing is stored.</summary>
    public static List<CashflowLine> Apply(IReadOnlyList<CashflowLine> lines, IReadOnlyList<CashflowAdjustmentDto> adjustments, DateOnly today)
    {
        var result = lines.ToList();
        foreach (var a in adjustments)
        {
            bool InScope(CashflowLine l) => a.ProjectId is null || l.ProjectId == a.ProjectId;
            for (var i = 0; i < result.Count; i++)
            {
                var l = result[i];
                if (!InScope(l)) continue;
                switch (a.AdjustmentType)
                {
                    case "CUSTOMER_DELAY" when l.Direction == "IN" && l.Category.StartsWith("CUSTOMER_") && l.Date is { } d:
                        result[i] = l with { Date = d.AddDays(a.Days!.Value), DataType = CashflowTypes.Scenario };
                        break;
                    case "PROGRESS_DELAY" when l.ScheduleBased && l.Date is { } d:
                        result[i] = l with { Date = d.AddDays(a.Days!.Value), DataType = CashflowTypes.Scenario };
                        break;
                    case "SUBCONTRACTOR_EARLY" when l.Direction == "OUT" && l.Category == "SUBCONTRACT" && l.Date is { } d && d > today:
                        result[i] = l with { Date = Max(today, d.AddDays(-a.Days!.Value)), DataType = CashflowTypes.Scenario };
                        break;
                    case "MATERIAL_PRICE" when l.Direction == "OUT" && l.Category == "MATERIAL" && l.DataType is CashflowTypes.Forecast or CashflowTypes.Scenario:
                        result[i] = l with { Amount = Math.Round(l.Amount * (1 + a.Percent!.Value / 100m), 0), DataType = CashflowTypes.Scenario };
                        break;
                }
            }
            if (a.AdjustmentType == "EXTRA_COST")
                result.Add(new CashflowLine(Max(today, a.EffectiveDate!.Value), "OUT", "OTHER", CashflowTypes.Scenario, "SCENARIO_EXTRA_COST",
                    "fin.CashflowScenarioAdjustment", a.Id, $"KB-{a.LineNo}", a.ProjectId, a.ProjectCode, null,
                    "Kịch bản: chi phí phát sinh ngoài dự toán" + (string.IsNullOrEmpty(a.Note) ? "" : " – " + a.Note), a.Amount!.Value, false, null));
        }
        return result;
    }

    /// <summary>
    /// Sums the dated lines into periods and walks the balance day by day, so a dip inside a period is not hidden by the period total.
    /// Funding gap = the minimum cash requirement minus the lowest balance (only when the opening balance is known).
    /// </summary>
    public static (List<CashflowPeriod> Periods, decimal? Lowest, DateOnly? LowestDate, decimal? Gap, DateOnly? FirstShortfall) Aggregate(
        IReadOnlyList<CashflowLine> lines, decimal? opening, decimal minimumCash, DateOnly from, DateOnly to, string grain)
    {
        var byDay = lines.Where(l => l.Date is { } d && d >= from && d <= to).GroupBy(l => l.Date!.Value).ToDictionary(g => g.Key, g => g.ToList());
        var periods = new List<CashflowPeriod>();
        var balance = opening ?? 0m;
        decimal? lowest = null; DateOnly? lowestDate = null; DateOnly? firstShortfall = null;
        var start = from;
        while (start <= to)
        {
            var end = PeriodEnd(start, grain);
            if (end > to) end = to;
            var pOpening = balance;
            decimal cin = 0, cout = 0;
            var inBy = new Dictionary<string, decimal>(); var outBy = new Dictionary<string, decimal>();
            var pLowest = decimal.MaxValue; var pLowestDate = start;
            for (var d = start; d <= end; d = d.AddDays(1))
            {
                if (byDay.TryGetValue(d, out var ls))
                    foreach (var l in ls)
                    {
                        var target = l.Direction == "IN" ? inBy : outBy;
                        target[l.DataType] = target.GetValueOrDefault(l.DataType) + l.Amount;
                        if (l.Direction == "IN") { cin += l.Amount; balance += l.Amount; } else { cout += l.Amount; balance -= l.Amount; }
                    }
                if (balance < pLowest) { pLowest = balance; pLowestDate = d; }
                if (opening is not null && firstShortfall is null && balance < minimumCash) firstShortfall = d;
            }
            if (lowest is null || pLowest < lowest) { lowest = pLowest; lowestDate = pLowestDate; }
            periods.Add(new CashflowPeriod(start, end, Label(start, grain), pOpening, cin, cout, cin - cout, balance, pLowest, pLowestDate,
                opening is null ? null : Math.Max(0, minimumCash - pLowest), inBy, outBy));
            start = end.AddDays(1);
        }
        var gap = opening is null || lowest is null ? (decimal?)null : Math.Max(0, minimumCash - lowest.Value);
        return (periods, opening is null ? null : lowest, opening is null ? null : lowestDate, gap, firstShortfall);
    }

    public static DateOnly PeriodEnd(DateOnly start, string grain) => grain switch
    {
        "DAY" => start,
        "WEEK" => start.AddDays(((int)DayOfWeek.Sunday - (int)start.DayOfWeek + 7) % 7),
        "QUARTER" => new DateOnly(start.Year, (start.Month - 1) / 3 * 3 + 1, 1).AddMonths(3).AddDays(-1),
        _ => EndOfMonth(start),
    };

    public static string Label(DateOnly start, string grain) => grain switch
    {
        "DAY" => start.ToString("dd/MM/yyyy"),
        "WEEK" => $"Tuần {System.Globalization.ISOWeek.GetWeekOfYear(start.ToDateTime(TimeOnly.MinValue))}/{System.Globalization.ISOWeek.GetYear(start.ToDateTime(TimeOnly.MinValue))}",
        "QUARTER" => $"Q{(start.Month - 1) / 3 + 1}/{start.Year}",
        _ => start.ToString("MM/yyyy"),
    };

    /// <summary>Spreads an amount over the remaining part of the schedule, by month. Work whose planned end has passed falls in the current month.</summary>
    private static List<(DateOnly Month, decimal Amount)> Spread(decimal amount, IReadOnlyList<Segment> segments, DateOnly today)
    {
        var total = segments.Sum(s => s.Weight);
        var byMonth = new SortedDictionary<DateOnly, decimal>();
        if (total <= 0) return [(new DateOnly(today.Year, today.Month, 1), amount)];
        foreach (var s in segments)
        {
            var share = amount * s.Weight / total;
            if (s.To < today) { Add(today, share); continue; }
            var a = Max(s.From, today);
            var days = s.To.DayNumber - a.DayNumber + 1;
            for (var m = new DateOnly(a.Year, a.Month, 1); m <= s.To; m = m.AddMonths(1))
            {
                var mFrom = Max(m, a);
                var mTo = EndOfMonth(m) < s.To ? EndOfMonth(m) : s.To;
                Add(m, share * (mTo.DayNumber - mFrom.DayNumber + 1) / days);
            }
        }
        var list = byMonth.Select(kv => (kv.Key, Math.Round(kv.Value, 0))).Where(v => v.Item2 != 0).ToList();
        var diff = Math.Round(amount, 0) - list.Sum(v => v.Item2);
        if (list.Count > 0 && diff != 0) list[^1] = (list[^1].Key, list[^1].Item2 + diff);
        return list;

        void Add(DateOnly d, decimal v)
        {
            var m = new DateOnly(d.Year, d.Month, 1);
            byMonth[m] = byMonth.GetValueOrDefault(m) + v;
        }
    }

    private static Profile? ContractProfile(CfContract c, List<CfContractWbs> lines, List<CfWbsLeaf> leaves, CfProject? project, DateOnly today)
    {
        var all = lines.Sum(l => l.Remaining);
        var dated = lines.Where(l => l.Remaining > 0 && l.PlannedStart is not null && l.PlannedEnd is not null && l.PlannedEnd >= l.PlannedStart).ToList();
        if (all > 0 && dated.Sum(l => l.Remaining) >= all / 2)
            return new Profile(dated.Select(l => new Segment(l.PlannedStart!.Value, l.PlannedEnd!.Value, l.Remaining)).ToList(), "WBS_CONTRACT",
                "theo kế hoạch WBS của các dòng hợp đồng");
        if (WbsProfile(leaves) is { } w) return w;
        var start = c.EffectiveDate ?? c.SignedDate;
        if (start is { } s && c.ExpiryDate is { } e && e >= s)
            return new Profile([new Segment(s, e, 1)], "CONTRACT_DATES", "đều theo thời hạn hợp đồng");
        return project is null ? null : DatesProfile(project);
    }

    private static Profile? ProjectProfile(CfProject p, List<CfWbsLeaf> leaves, DateOnly today) => WbsProfile(leaves) ?? DatesProfile(p);

    private static Profile? WbsProfile(List<CfWbsLeaf> leaves)
    {
        var dated = leaves.Where(l => l.PlannedStart is not null && l.PlannedEnd is not null && l.PlannedEnd >= l.PlannedStart && l.ProgressPercent < 100).ToList();
        if (dated.Count == 0) return null;
        var useWeight = dated.Sum(l => l.Weight) > 0;
        var segs = dated.Select(l => new Segment(l.PlannedStart!.Value, l.PlannedEnd!.Value,
                (useWeight ? l.Weight : l.PlannedEnd!.Value.DayNumber - l.PlannedStart!.Value.DayNumber + 1) * (1 - l.ProgressPercent / 100m)))
            .Where(s => s.Weight > 0).ToList();
        return segs.Count == 0 ? null : new Profile(segs, "WBS_PROJECT", "theo kế hoạch và tiến độ WBS của dự án");
    }

    private static Profile? DatesProfile(CfProject p) =>
        p.StartDate is { } s && p.PlannedEndDate is { } e && e >= s ? new Profile([new Segment(s, e, 1)], "PROJECT_DATES", "đều theo thời gian dự án") : null;

    /// <summary>Category totals split by data type (for the "how reliable is this" view).</summary>
    public static List<CategoryTotal> Categories(IEnumerable<CashflowLine> lines) =>
        lines.GroupBy(l => (l.Direction, l.Category)).Select(g => new CategoryTotal(g.Key.Direction, g.Key.Category, g.Sum(l => l.Amount),
                g.Where(l => l.DataType == CashflowTypes.Actual).Sum(l => l.Amount), g.Where(l => l.DataType == CashflowTypes.UserConfirmed).Sum(l => l.Amount),
                g.Where(l => l.DataType == CashflowTypes.Forecast).Sum(l => l.Amount), g.Where(l => l.DataType == CashflowTypes.Scenario).Sum(l => l.Amount)))
            .OrderBy(c => c.Direction == "IN" ? 0 : 1).ThenByDescending(c => c.Amount).ToList();
}

// ---- scenarios, items, working capital, dashboard, payment priority ------------------------------------------------------------------
public sealed record CashflowAdjustmentDto(long Id, int LineNo, string AdjustmentType, long? ProjectId, string? ProjectCode, int? Days, decimal? Percent,
    decimal? Amount, DateOnly? EffectiveDate, string? Note);
public sealed record CashflowScenarioDto(long Id, string ScenarioName, string? Description, string Status, string? CreatedByName, DateTime CreatedAt,
    string RowVersion, IReadOnlyList<CashflowAdjustmentDto> Adjustments);
public sealed record CashflowAdjustmentInput(string? AdjustmentType, long? ProjectId, int? Days, decimal? Percent, decimal? Amount, DateOnly? EffectiveDate, string? Note);
public sealed record CashflowScenarioInput(string? ScenarioName, string? Description, IReadOnlyList<CashflowAdjustmentInput>? Adjustments, string? RowVersion = null);

public sealed record CashflowItemDto(long Id, long? ProjectId, string? ProjectCode, string Direction, string Category, string Description, decimal Amount,
    DateOnly StartDate, string Recurrence, DateOnly? EndDate, string Status, string? StatusNote, string? CreatedByName, DateTime CreatedAt, string RowVersion);
public sealed record CashflowItemInput(long? ProjectId, string? Direction, string? Category, string? Description, decimal Amount, DateOnly StartDate,
    string? Recurrence = null, DateOnly? EndDate = null, string? RowVersion = null);
public sealed class CashflowItemQuery : ListQuery
{
    public long? ProjectId { get; set; }
    public bool IncludeCancelled { get; set; }
}

public sealed record ScenarioComparisonPeriod(string Label, decimal BaseClosing, decimal ScenarioClosing, decimal BaseNet, decimal ScenarioNet);
public sealed record ScenarioComparisonDto(long ScenarioId, string ScenarioName, string Grain, decimal? BaseLowest, decimal? ScenarioLowest,
    decimal? BaseFundingGap, decimal? ScenarioFundingGap, DateOnly? BaseFirstShortfall, DateOnly? ScenarioFirstShortfall, decimal BaseIn, decimal ScenarioIn,
    decimal BaseOut, decimal ScenarioOut, IReadOnlyList<ScenarioComparisonPeriod> Periods, IReadOnlyList<string> Findings,
    IReadOnlyList<CashflowAdjustmentDto> Adjustments);

public sealed record AgingBucket(string Bucket, int Count, decimal Amount);
/// <summary>A metric that is only reported when the books support it; otherwise <see cref="Reason"/> says why.</summary>
public sealed record GatedMetric(decimal? Value, string? Reason, string Formula);
public sealed record WorkingCapitalDto(string Scope, long? ProjectId, string CurrencyCode, DateTime AsOf, decimal? Cash, decimal ReceivablesOpen,
    decimal ReceivablesOverdue, IReadOnlyList<AgingBucket> ReceivableAging, decimal PayablesOpen, decimal PayablesOverdue, IReadOnlyList<AgingBucket> PayableAging,
    decimal RetentionHeldByCustomers, decimal RetentionWeHold, decimal AdvancesReceivedUnrecovered, decimal AdvancesPaidUnrecovered,
    decimal? WorkingCapital, decimal TiedUp, GatedMetric Dso, GatedMetric Dpo, IReadOnlyList<string> Notes);

public sealed record WcSums(decimal ArOpen, decimal ArOverdue, decimal ApOpen, decimal ApOverdue, decimal RetentionIn, decimal RetentionOut,
    decimal AdvanceInReceived, decimal AdvanceInRecovered, decimal AdvanceOutPaid, decimal AdvanceOutRecovered, DateOnly? FirstReceivableDate,
    DateOnly? FirstPayableDate, decimal Billed90, decimal Purchased90);
public sealed record AgingRow(string Side, string Bucket, int Count, decimal Amount);

public sealed record ProjectCashPosition(long ProjectId, string ProjectCode, string ProjectName, decimal Received, decimal Paid, decimal Position,
    int NegativeMonths, decimal? Forecast90Position);
public sealed record ProjectMonthFlow(long ProjectId, DateOnly Month, decimal CashIn, decimal CashOut);
public sealed record OverdueItem(string Side, long Id, string DocumentNo, string? PartnerName, string? ProjectCode, decimal OpenAmount, DateOnly DueDate,
    int DaysOverdue);
public sealed record NeedWindow(int Days, decimal CashIn, decimal CashOut, decimal Net, decimal? LowestBalance, decimal? FundingGap);
public sealed record CashflowAlert(string Code, string Severity, string Message);
public sealed record CfoDashboardDto(string CurrencyCode, DateTime AsOf, decimal? CashOnHand, decimal? CashAvailable, decimal MinimumCash,
    decimal CashAtProjects, IReadOnlyList<ProjectCashPosition> Projects, decimal ReceivablesOpen, decimal ReceivablesOverdue, decimal PayablesOpen,
    decimal PayablesOverdue, IReadOnlyList<NeedWindow> Needs, DateOnly? FirstShortfallDate, IReadOnlyList<ProjectCashPosition> NegativeProjects,
    IReadOnlyList<OverdueItem> Overdue, IReadOnlyList<CashflowAlert> Alerts, IReadOnlyList<DataGap> DataGaps, decimal ScheduledSharePct);

public sealed record PaymentPriorityItem(long PayableId, string PayableNo, string? PartnerName, string? ProjectCode, string? ContractNo, string? ContractType,
    decimal Unplanned, DateOnly DueDate, int DaysOverdue, string Priority, string Reason, bool FitsAvailableCash, decimal CumulativeAmount);
public sealed record PaymentPriorityDto(DateTime AsOf, string CurrencyCode, decimal? AvailableCash, decimal AlreadyPlanned, decimal? AvailableForNew,
    IReadOnlyList<PaymentPriorityItem> Items, string Note);
public sealed record CfPriorityRow(long PayableId, string PayableNo, string? PartnerName, long? ProjectId, string? ProjectCode, string? ContractNo,
    string? ContractType, decimal OpenAmount, decimal ScheduledAmount, DateOnly DueDate);

public sealed class CashflowQuery
{
    public long? ProjectId { get; set; }
    public int? HorizonDays { get; set; }
    public string? Grain { get; set; }
    public long? ScenarioId { get; set; }
    public bool IncludeLines { get; set; } = true;
}

public interface ICashflowRepository
{
    Task<CashflowInputs> LoadInputsAsync(long tenantId, long companyId, long? projectId, DateOnly today);
    Task<(string BaseCurrency, IReadOnlyList<CfBank> Banks)> BanksAsync(long tenantId, long companyId);
    Task<WcSums> WorkingCapitalAsync(long tenantId, long companyId, long? projectId, DateOnly today);
    Task<IReadOnlyList<AgingRow>> AgingAsync(long tenantId, long companyId, long? projectId, DateOnly today);
    Task<IReadOnlyList<ProjectCashPosition>> ProjectPositionsAsync(long tenantId, long companyId);
    Task<IReadOnlyList<ProjectMonthFlow>> ProjectMonthFlowsAsync(long tenantId, long companyId, DateOnly from);
    Task<IReadOnlyList<OverdueItem>> OverdueAsync(long tenantId, long companyId, DateOnly today, int take);
    Task<IReadOnlyList<CfPriorityRow>> UnplannedPayablesAsync(long tenantId, long companyId, long? projectId);
    Task<decimal> ApprovedNotOrderedAsync(long tenantId, long companyId);

    Task<PagedResult<CashflowItemDto>> ItemsAsync(long tenantId, long companyId, CashflowItemQuery q);
    Task<CashflowItemDto?> ItemAsync(long tenantId, long companyId, long id);
    Task<long> InsertItemAsync(long tenantId, long companyId, CashflowItemInput i, long userId);
    Task<int> UpdateItemAsync(long id, CashflowItemInput i, long userId);
    Task<int> CancelItemAsync(long id, string note, string rowVersion, long userId);

    Task<IReadOnlyList<CashflowScenarioDto>> ScenariosAsync(long tenantId, long companyId, bool includeArchived);
    Task<CashflowScenarioDto?> ScenarioAsync(long tenantId, long companyId, long id);
    Task<long> InsertScenarioAsync(long tenantId, long companyId, string name, string? description, long userId);
    Task<int> UpdateScenarioAsync(long id, string name, string? description, string rowVersion, long userId);
    Task ReplaceAdjustmentsAsync(long tenantId, long scenarioId, IReadOnlyList<CashflowAdjustmentInput> adjustments, long userId);
    Task<int> SetScenarioStatusAsync(long id, string status, string rowVersion, long userId);
    Task<bool> ScenarioNameExistsAsync(long companyId, string name, long? exceptId);
    Task<(long Id, string ProjectCode, long CompanyId)?> ProjectAsync(long tenantId, long projectId);

    Task<IReadOnlyList<(long TenantId, long CompanyId)>> ActiveCompaniesAsync();
    Task<bool> EventExistsAsync(long tenantId, string idempotencyKey);
    Task<IReadOnlyList<long>> CompanyUsersWithPermissionAsync(long tenantId, long companyId, string permission);
}
