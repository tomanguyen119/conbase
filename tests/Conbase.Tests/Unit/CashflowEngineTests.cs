using Conbase.Application.Finance;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>S3 – the forecast engine is pure: these tests pin the rules without a database.</summary>
public class CashflowEngineTests
{
    private static readonly DateOnly Today = new(2026, 12, 14);

    private static CashflowInputs Inputs(IReadOnlyList<CfBank>? banks = null, IReadOnlyList<CfPayable>? payables = null, IReadOnlyList<CfOrder>? orders = null,
        IReadOnlyList<CfPlanLine>? plans = null, IReadOnlyList<CfReceivable>? receivables = null, IReadOnlyList<CfContract>? contracts = null,
        IReadOnlyList<CfTerm>? terms = null, IReadOnlyList<CfProject>? projects = null, IReadOnlyList<CfBudgetRemain>? budget = null,
        IReadOnlyList<CfPo>? pos = null, IReadOnlyList<CfItem>? items = null, IReadOnlyList<CfWbsLeaf>? leaves = null) =>
        new(Today, "VND", banks ?? [], payables ?? [], orders ?? [], plans ?? [], receivables ?? [], contracts ?? [], terms ?? [], [], leaves ?? [],
            projects ?? [], budget ?? [], pos ?? [], items ?? []);

    private static CfPayable Payable(long id, decimal open, DateOnly due, string? contractType = null, bool fromPo = false) =>
        new(id, $"CNPT{id}", "NCC A", 1, "DA1", null, null, contractType, fromPo, "AP_INVOICE", "Hóa đơn", open, due);

    private static CfContract Contract(string direction, decimal value, decimal vat, decimal adv, decimal ret, decimal billed = 0, bool advanceDebt = false,
        string type = "INVESTOR", string currency = "VND", string status = "ACTIVE", DateOnly? expiry = null) =>
        new(10, "HD-10", "Thi công", type, direction, 1, "DA1", "CĐT", currency, value, vat, adv, ret, 12, new DateOnly(2026, 1, 10), null, expiry, status,
            billed, advanceDebt, 0);

    private static CfProject Project(DateOnly? start, DateOnly? end, bool budget = true, string status = "ACTIVE") =>
        new(1, "DA1", "Dự án 1", status, start, end, "VND", budget, 1);

    [Fact]
    public void Payable_is_split_into_pending_orders_approved_plan_and_remainder_without_double_counting()
    {
        var x = Inputs(payables: [Payable(1, 100_000_000m, Today.AddDays(20), "SUBCONTRACT")],
            orders: [new CfOrder(5, "UNC5", 1, 30_000_000m, "CREATED")],
            plans: [new CfPlanLine(7, "KHC7", 1, 50_000_000m, Today.AddDays(7), Today.AddDays(13))]);
        var (lines, _) = CashflowEngine.Build(x, Today.AddDays(90));
        Assert.Equal(100_000_000m, lines.Sum(l => l.Amount));
        Assert.All(lines, l => Assert.Equal(("OUT", "SUBCONTRACT"), (l.Direction, l.Category)));
        var order = Assert.Single(lines, l => l.SourceType == "pay.PaymentOrder");
        Assert.Equal((Today, CashflowTypes.Actual, 30_000_000m), (order.Date!.Value, order.DataType, order.Amount));
        var plan = Assert.Single(lines, l => l.SourceType == "pay.PaymentPlanLine");
        Assert.Equal((Today.AddDays(7), CashflowTypes.UserConfirmed, 50_000_000m), (plan.Date!.Value, plan.DataType, plan.Amount));
        var rest = Assert.Single(lines, l => l.SourceType == "fin.Payable");
        Assert.Equal((Today.AddDays(20), 20_000_000m), (rest.Date!.Value, rest.Amount));
    }

    [Fact]
    public void Overdue_payables_are_paid_today_but_overdue_receivables_are_never_assumed_collected()
    {
        var x = Inputs(payables: [Payable(1, 10m, Today.AddDays(-40))],
            receivables: [new CfReceivable(2, "CNPTH2", "CĐT", 1, "DA1", null, "PAYMENT_CLAIM", "Đợt 1", 50m, Today.AddDays(-5)),
                          new CfReceivable(3, "CNPTH3", "CĐT", 1, "DA1", null, "ADVANCE", "Tạm ứng", 7m, Today.AddDays(3))]);
        var (lines, gaps) = CashflowEngine.Build(x, Today.AddDays(90));
        Assert.Equal(Today, Assert.Single(lines, l => l.Direction == "OUT").Date);
        Assert.Null(Assert.Single(lines, l => l.SourceId == 2).Date);
        Assert.Equal(("CUSTOMER_ADVANCE", Today.AddDays(3)), (Assert.Single(lines, l => l.SourceId == 3).Category, lines.Single(l => l.SourceId == 3).Date!.Value));
        Assert.Contains(gaps, g => g.Code == "OVERDUE_RECEIVABLES" && g.Amount == 50m);
        Assert.Contains(gaps, g => g.Code == "OVERDUE_PAYABLES" && g.Count == 1);
    }

    [Fact]
    public void Contract_value_not_yet_billed_is_projected_once_as_advance_progress_and_retention()
    {
        // 1,000,000,000 + 10 % VAT; advance 10 %, retention 5 %; nothing billed; project runs Jan–Jun 2027
        var c = Contract("REVENUE", 1_000_000_000m, 10m, 10m, 5m);
        var x = Inputs(contracts: [c], terms: [new CfTerm(10, 1, "PROGRESS", "Theo khối lượng", 100m, null, 30, null, null, null)],
            projects: [Project(new DateOnly(2027, 1, 1), new DateOnly(2027, 6, 30))]);
        var (lines, gaps) = CashflowEngine.Build(x, Today.AddDays(730));
        var mine = lines.Where(l => l.SourceType == "ctr.Contract").ToList();
        Assert.Equal(1_100_000_000m, mine.Sum(l => l.Amount));
        Assert.All(mine, l => Assert.Equal(CashflowTypes.Forecast, l.DataType));
        Assert.Equal(100_000_000m, Assert.Single(mine, l => l.Category == "CUSTOMER_ADVANCE").Amount);
        var retention = Assert.Single(mine, l => l.Category == "CUSTOMER_RETENTION");
        Assert.Equal((50_000_000m, new DateOnly(2028, 6, 30)), (retention.Amount, retention.Date!.Value));     // end of schedule + 12 months warranty
        var progress = mine.Where(l => l.Category == "CUSTOMER_PROGRESS").ToList();
        Assert.Equal(6, progress.Count);
        Assert.Equal(new DateOnly(2027, 1, 31).AddDays(30), progress.Min(l => l.Date!.Value));                // paid at month end + 30 days
        Assert.All(progress, l => Assert.True(l.ScheduleBased));
        Assert.DoesNotContain(gaps, g => g.Code is "PAYMENT_LAG_MISSING" or "SCHEDULE_MISSING");

        // once the advance is a receivable (billed) the forecast keeps only the rest: still 1.1 bn in total, never 1.2
        var billed = Inputs(contracts: [c with { Billed = 100_000_000m, HasAdvanceDebt = true }], terms: x.Terms, projects: x.Projects,
            receivables: [new CfReceivable(9, "CNPTH9", "CĐT", 1, "DA1", 10, "ADVANCE", "Tạm ứng", 100_000_000m, Today.AddDays(5))]);
        var (lines2, _) = CashflowEngine.Build(billed, Today.AddDays(730));
        Assert.Equal(1_100_000_000m, lines2.Sum(l => l.Amount));
        Assert.DoesNotContain(lines2, l => l.Method == "CONTRACT_ADVANCE");
    }

    [Fact]
    public void Contract_without_dates_or_schedule_is_listed_unscheduled_and_foreign_currency_is_excluded()
    {
        var x = Inputs(contracts: [Contract("COST", 200m, 0m, 0m, 0m, type: "SUBCONTRACT"), Contract("REVENUE", 300m, 0, 0, 0, currency: "USD") with { Id = 11 }],
            projects: [Project(null, null)]);
        var (lines, gaps) = CashflowEngine.Build(x, Today.AddDays(180));
        var l = Assert.Single(lines);
        Assert.Null(l.Date);
        Assert.Equal(("SUBCONTRACT", 200m), (l.Category, l.Amount));
        Assert.Contains(gaps, g => g.Code == "SCHEDULE_MISSING" && g.Amount == 200m);
        Assert.Contains(gaps, g => g.Code == "PAYMENT_LAG_MISSING");
        Assert.Contains(gaps, g => g.Code == "FOREIGN_CURRENCY_CONTRACT" && g.Amount == 300m);
    }

    [Fact]
    public void Remaining_budget_is_spread_over_wbs_progress_and_missing_budget_is_reported()
    {
        var leaves = new[] { new CfWbsLeaf(1, 1, 50, new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31)), new CfWbsLeaf(1, 1, 0, new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 28)) };
        var x = Inputs(projects: [Project(null, null)], budget: [new CfBudgetRemain(1, "MATERIAL", 300m)], leaves: leaves);
        var (lines, _) = CashflowEngine.Build(x, Today.AddDays(180));
        Assert.Equal(300m, lines.Sum(l => l.Amount));
        Assert.Equal(100m, lines.Single(l => l.Date == new DateOnly(2027, 1, 31)).Amount);                    // half done → weight 0.5 vs 1
        Assert.Equal(200m, lines.Single(l => l.Date == new DateOnly(2027, 2, 28)).Amount);
        Assert.All(lines, l => Assert.Equal(("MATERIAL", CashflowTypes.Forecast), (l.Category, l.DataType)));

        var (_, gaps) = CashflowEngine.Build(Inputs(projects: [Project(null, null, budget: false)]), Today.AddDays(180));
        Assert.Contains(gaps, g => g.Code == "BUDGET_MISSING");
    }

    [Fact]
    public void Recurring_items_repeat_inside_the_horizon_and_purchase_orders_without_delivery_date_stay_unscheduled()
    {
        var x = Inputs(items: [new CfItem(1, null, null, "OUT", "OVERHEAD", "Lương văn phòng", 10m, new DateOnly(2026, 11, 25), "MONTHLY", new DateOnly(2027, 3, 25))],
            pos: [new CfPo(3, "PO3", 1, "DA1", "NCC", "VND", Today, null, 40m)]);
        var (lines, gaps) = CashflowEngine.Build(x, Today.AddDays(180));
        Assert.Equal([new DateOnly(2026, 12, 25), new DateOnly(2027, 1, 25), new DateOnly(2027, 2, 25), new DateOnly(2027, 3, 25)],
            lines.Where(l => l.SourceType == "fin.CashflowItem").Select(l => l.Date!.Value).ToArray());
        Assert.Null(Assert.Single(lines, l => l.SourceType == "pur.PurchaseOrder").Date);
        Assert.Contains(gaps, g => g.Code == "PO_DELIVERY_DATE_MISSING");
    }

    [Fact]
    public void Aggregate_walks_the_balance_daily_finds_the_funding_gap_and_returns_none_without_an_opening_balance()
    {
        CashflowLine L(int day, string dir, decimal amount) =>
            new(Today.AddDays(day), dir, dir == "IN" ? "OTHER_INCOME" : "OTHER", CashflowTypes.UserConfirmed, "MANUAL_ITEM", "fin.CashflowItem", day, "x", null, null,
                null, "x", amount, false, null);
        var lines = new[] { L(2, "OUT", 150m), L(5, "IN", 120m) };
        var (periods, lowest, lowestDate, gap, first) = CashflowEngine.Aggregate(lines, 100m, 20m, Today, Today.AddDays(30), "MONTH");
        Assert.Equal((-50m, Today.AddDays(2), 70m, Today.AddDays(2)), (lowest!.Value, lowestDate!.Value, gap!.Value, first!.Value));
        Assert.Equal(2, periods.Count);                                                                      // 14–31 Dec, 1–13 Jan
        Assert.Equal((100m, 120m, 150m, 70m), (periods[0].Opening, periods[0].CashIn, periods[0].CashOut, periods[0].Closing));
        Assert.Equal(-50m, periods[0].LowestBalance);                                                        // the dip inside the month is visible
        Assert.Equal(120m, periods[0].InByType[CashflowTypes.UserConfirmed]);

        var none = CashflowEngine.Aggregate(lines, null, 20m, Today, Today.AddDays(30), "WEEK");
        Assert.Null(none.Gap);
        Assert.Null(none.FirstShortfall);
        Assert.All(none.Periods, p => Assert.Null(p.FundingGap));
        Assert.Equal(DayOfWeek.Sunday, none.Periods[0].End.DayOfWeek);
    }

    [Fact]
    public void Scenarios_shift_or_scale_copies_and_never_touch_actuals_of_material()
    {
        CashflowLine L(string dir, string cat, string type, int day, decimal amount, bool schedule = false) =>
            new(Today.AddDays(day), dir, cat, type, "M", "s", 1, "r", 1, "DA1", null, "d", amount, schedule, null);
        var lines = new List<CashflowLine>
        {
            L("IN", "CUSTOMER_RECEIVABLE", CashflowTypes.Actual, 10, 100m),
            L("OUT", "MATERIAL", CashflowTypes.Actual, 10, 50m),
            L("OUT", "MATERIAL", CashflowTypes.Forecast, 20, 200m, true),
            L("OUT", "SUBCONTRACT", CashflowTypes.Actual, 40, 80m),
        };
        var adj = new List<CashflowAdjustmentDto>
        {
            new(1, 1, "CUSTOMER_DELAY", null, null, 30, null, null, null, null),
            new(2, 2, "MATERIAL_PRICE", null, null, null, 10m, null, null, null),
            new(3, 3, "SUBCONTRACTOR_EARLY", null, null, 60, null, null, null, null),
            new(4, 4, "EXTRA_COST", 1, "DA1", null, null, 5m, Today.AddDays(-3), "Xử lý nền"),
            new(5, 5, "PROGRESS_DELAY", 2, null, 15, null, null, null, null),                               // another project: no effect
        };
        var r = CashflowEngine.Apply(lines, adj, Today);
        Assert.Equal(Today.AddDays(40), r[0].Date);
        Assert.Equal((50m, CashflowTypes.Actual), (r[1].Amount, r[1].DataType));                             // a recorded invoice keeps its price
        Assert.Equal((220m, CashflowTypes.Scenario), (r[2].Amount, r[2].DataType));
        Assert.Equal(Today, r[3].Date);                                                                      // never before today
        Assert.Equal((Today, 5m, "OUT"), (r[4].Date!.Value, r[4].Amount, r[4].Direction));
        Assert.Equal(Today.AddDays(20), r[2].Date);
        Assert.Equal(100m, lines[0].Amount);                                                                 // the base list is untouched
        Assert.Equal(Today.AddDays(10), lines[0].Date);
    }

    [Fact]
    public void Payment_priority_puts_overdue_subcontractors_first_and_marks_what_fits_available_cash()
    {
        CfPriorityRow R(long id, int dueIn, decimal open, string? type = null) =>
            new(id, $"P{id}", "NCC", 1, "DA1", null, type, open, 0m, Today.AddDays(dueIn));
        var items = CashflowService.Prioritise([R(1, 40, 10m), R(2, -3, 20m, "SUBCONTRACT"), R(3, -3, 30m), R(4, -45, 5m), R(5, 5, 15m)], Today, 40m);
        Assert.Equal([4L, 2, 3, 5, 1], items.Select(i => i.PayableId).ToArray());
        Assert.Equal(["CRITICAL", "CRITICAL", "HIGH", "HIGH", "LOW"], items.Select(i => i.Priority).ToArray());
        Assert.Equal([true, true, false, false, false], items.Select(i => i.FitsAvailableCash).ToArray());
        Assert.All(CashflowService.Prioritise([R(1, 1, 1m)], Today, null), i => Assert.False(i.FitsAvailableCash));
    }

    [Fact]
    public void Dso_needs_ninety_days_of_history_and_recent_billing_and_negative_months_count_back_from_last_month()
    {
        Assert.Null(CashflowService.Gate(null, 0, 0, Today, "phải thu", "f").Value);
        Assert.Contains("30 ngày", CashflowService.Gate(Today.AddDays(-30), 10, 5, Today, "phải thu", "f").Reason);
        Assert.NotNull(CashflowService.Gate(Today.AddDays(-200), 0, 5, Today, "phải thu", "f").Reason);
        Assert.Equal(45m, CashflowService.Gate(Today.AddDays(-200), 100m, 50m, Today, "phải thu", "f").Value);

        // position now −30; this month +10 → end of Nov −40; Nov −20 → end of Oct −20; Oct −30 → end of Sep +10
        var flows = new[]
        {
            new ProjectMonthFlow(1, new DateOnly(2026, 12, 1), 10m, 0m), new ProjectMonthFlow(1, new DateOnly(2026, 11, 1), 0m, 20m),
            new ProjectMonthFlow(1, new DateOnly(2026, 10, 1), 0m, 30m),
        };
        Assert.Equal(2, CashflowService.NegativeMonths(-30m, flows, Today));
        Assert.Equal(0, CashflowService.NegativeMonths(25m, flows, Today));
    }
}
