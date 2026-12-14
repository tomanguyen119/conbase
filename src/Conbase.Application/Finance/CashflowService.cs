using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

/// <summary>
/// S3 – Cashflow &amp; Financing Intelligence. Read-only over the books: it forecasts, compares what-if scenarios and recommends a payment order,
/// but never creates a payable, a payment plan, a payment order or a bank transaction, never borrows and never moves money.
/// The company-wide view needs company-wide data scope; a project view needs access to that project.
/// </summary>
public sealed class CashflowService(ICashflowRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit, IClock clock,
    SystemActor system, IBusinessEvents events, INotificationService notifications)
{
    private const int ProjectNegativeLookbackMonths = 12;

    // ---------------------------------------------------------------- access
    private async Task EnsureCompanyAsync(string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var scope = await authz.GetProjectScopeAsync(permission);
        if (!(scope.All || scope.CompanyIds.Contains(me.CompanyId)))
            throw new ForbiddenException("Dòng tiền toàn công ty cần phạm vi dữ liệu cấp công ty. Hãy xem dòng tiền theo từng dự án được giao.");
    }

    private async Task<(long Id, string ProjectCode)> EnsureProjectAsync(long projectId, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var p = await repo.ProjectAsync(me.TenantId, projectId);
        if (p is null || p.Value.CompanyId != me.CompanyId) throw new NotFoundException("Dự án", projectId);
        await authz.EnsureProjectAccessAsync(projectId, permission);
        return (p.Value.Id, p.Value.ProjectCode);
    }

    // ---------------------------------------------------------------- forecast
    public async Task<CashflowForecastDto> ForecastAsync(CashflowQuery q)
    {
        if (q.ProjectId is { } pid) await EnsureProjectAsync(pid, Permissions.Finance.CashflowView);
        else await EnsureCompanyAsync(Permissions.Finance.CashflowView);
        var scenario = q.ScenarioId is { } sid ? await ScenarioForReadAsync(sid) : null;
        return (await ComputeAsync(q.ProjectId, Horizon(q.HorizonDays, q.Grain, out var grain), grain, scenario, q.IncludeLines)).Dto;
    }

    public Task<CashflowForecastDto> ProjectForecastAsync(long projectId, CashflowQuery q)
    {
        q.ProjectId = projectId;
        return ForecastAsync(q);
    }

    public async Task<ScenarioComparisonDto> CompareAsync(long scenarioId, CashflowQuery q)
    {
        await EnsureCompanyAsync(Permissions.Finance.CashflowView);
        var scenario = await ScenarioForReadAsync(scenarioId);
        var days = Horizon(q.HorizonDays, q.Grain, out var grain);
        var basis = (await ComputeAsync(null, days, grain, null, false)).Dto;
        var alt = (await ComputeAsync(null, days, grain, scenario, false)).Dto;
        return Compare(basis, alt, scenario);
    }

    public static ScenarioComparisonDto Compare(CashflowForecastDto basis, CashflowForecastDto alt, CashflowScenarioDto scenario)
    {
        var periods = basis.Periods.Zip(alt.Periods, (b, s) => new ScenarioComparisonPeriod(b.Label, b.Closing, s.Closing, b.Net, s.Net)).ToList();
        var findings = new List<string>();
        if (basis.OpeningBalance is null)
            findings.Add("Chưa có số dư đầu kỳ (chưa có tài khoản ngân hàng/quỹ) – chỉ so sánh được tiền thu, tiền chi; không tính được thiếu hụt vốn.");
        if (alt.LowestBalance is { } sl && basis.LowestBalance is { } bl && sl != bl)
            findings.Add($"Số dư thấp nhất {(sl < bl ? "giảm" : "tăng")} {Math.Abs(sl - bl):N0} {basis.CurrencyCode} (từ {bl:N0} còn {sl:N0}).");
        if (alt.FundingGap is { } sg && basis.FundingGap is { } bg && sg != bg)
            findings.Add(sg > bg ? $"Nhu cầu vốn bổ sung tăng thêm {sg - bg:N0} {basis.CurrencyCode} (tổng {sg:N0})." : $"Nhu cầu vốn bổ sung giảm {bg - sg:N0} {basis.CurrencyCode}.");
        if (alt.FirstShortfallDate is { } sd && basis.FirstShortfallDate is not { } _)
            findings.Add($"Kịch bản làm phát sinh thiếu tiền từ ngày {sd:dd/MM/yyyy} (kế hoạch gốc không thiếu trong kỳ).");
        else if (alt.FirstShortfallDate is { } sd2 && basis.FirstShortfallDate is { } bd && sd2 < bd)
            findings.Add($"Thời điểm thiếu tiền đến sớm hơn {bd.DayNumber - sd2.DayNumber} ngày ({sd2:dd/MM/yyyy} thay vì {bd:dd/MM/yyyy}).");
        var shiftedIn = basis.TotalIn - alt.TotalIn;
        if (shiftedIn > 0) findings.Add($"{shiftedIn:N0} {basis.CurrencyCode} tiền thu bị đẩy ra ngoài kỳ dự báo.");
        var extraOut = alt.TotalOut - basis.TotalOut;
        if (extraOut > 0) findings.Add($"Tiền chi trong kỳ tăng {extraOut:N0} {basis.CurrencyCode}.");
        if (findings.Count == 0) findings.Add("Kịch bản không làm thay đổi dòng tiền trong kỳ dự báo (không có khoản nào chịu tác động).");
        return new ScenarioComparisonDto(scenario.Id, scenario.ScenarioName, basis.Grain, basis.LowestBalance, alt.LowestBalance, basis.FundingGap, alt.FundingGap,
            basis.FirstShortfallDate, alt.FirstShortfallDate, basis.TotalIn, alt.TotalIn, basis.TotalOut, alt.TotalOut, periods, findings, scenario.Adjustments);
    }

    private static int Horizon(int? horizonDays, string? grainIn, out string grain)
    {
        grain = string.IsNullOrWhiteSpace(grainIn) ? "MONTH" : grainIn.Trim().ToUpperInvariant();
        if (!CashflowTypes.Grains.Contains(grain)) throw ValidationException.For("grain", "Chu kỳ phải là DAY, WEEK, MONTH hoặc QUARTER.");
        var days = horizonDays ?? CashflowTypes.DefaultHorizonDays;
        if (days < 7 || days > CashflowTypes.MaxHorizonDays)
            throw ValidationException.For("horizonDays", $"Kỳ dự báo từ 7 đến {CashflowTypes.MaxHorizonDays} ngày.");
        if (grain == "DAY" && days > CashflowTypes.MaxDailyDays)
            throw ValidationException.For("horizonDays", $"Dự báo theo ngày tối đa {CashflowTypes.MaxDailyDays} ngày – chọn tuần hoặc tháng cho kỳ dài hơn.");
        return days;
    }

    private sealed record Computation(CashflowForecastDto Dto, List<CashflowLine> AllLines, CashflowInputs Inputs);

    /// <summary>The forecast itself; callers have already checked access (or run as the system job).</summary>
    private async Task<Computation> ComputeAsync(long? projectId, int days, string grain, CashflowScenarioDto? scenario, bool includeLines)
    {
        var today = clock.Today;
        var to = today.AddDays(days - 1);
        var x = await repo.LoadInputsAsync(me.TenantId, me.CompanyId, projectId, today);
        var (lines, gaps) = CashflowEngine.Build(x, to);
        if (scenario is not null) lines = CashflowEngine.Apply(lines, scenario.Adjustments, today);

        decimal? opening; decimal minimum; string openingSource;
        var banks = x.Banks.Select(b => new BankBalanceDto(b.Id, b.AccountCode, b.BankName, b.CurrencyCode, b.Balance, b.MinimumBalance,
            string.Equals(b.CurrencyCode, x.BaseCurrency, StringComparison.OrdinalIgnoreCase))).ToList();
        string? projectCode = null;
        if (projectId is { } pid)
        {
            var pos = (await repo.ProjectPositionsAsync(me.TenantId, me.CompanyId)).FirstOrDefault(p => p.ProjectId == pid);
            projectCode = x.Projects.FirstOrDefault(p => p.Id == pid)?.ProjectCode ?? pos?.ProjectCode;
            opening = pos?.Position ?? 0;
            minimum = 0;
            openingSource = "PROJECT_POSITION";
            banks = [];
        }
        else
        {
            var included = banks.Where(b => b.Included).ToList();
            opening = included.Count == 0 ? null : included.Sum(b => b.Balance);
            minimum = included.Sum(b => b.MinimumBalance);
            openingSource = "BANK_ACCOUNTS";
            if (included.Count == 0)
                gaps.Insert(0, new DataGap("NO_BANK_ACCOUNT", "CRITICAL",
                    "Chưa có tài khoản ngân hàng/quỹ đang hoạt động bằng " + x.BaseCurrency + ": không có số dư đầu kỳ nên KHÔNG tính được số dư cuối kỳ và thiếu hụt vốn.",
                    1, 0));
            var foreign = banks.Where(b => !b.Included).ToList();
            if (foreign.Count > 0)
                gaps.Add(new DataGap("FOREIGN_CURRENCY_BANK", "WARNING", $"Tài khoản ngoại tệ không được cộng vào số dư (chưa có tỷ giá quy đổi về {x.BaseCurrency}).",
                    foreign.Count, 0));
        }
        if (lines.Count == 0)
            gaps.Add(new DataGap("NO_CASH_MOVEMENT", "WARNING",
                "Không có công nợ, hợp đồng, đơn hàng, ngân sách hay khoản dự kiến nào để dự báo – kết quả chỉ là số dư hiện có.", 1, 0));

        var (periods, lowest, lowestDate, gap, firstShortfall) = CashflowEngine.Aggregate(lines, opening, minimum, today, to, grain);
        var inHorizon = lines.Where(l => l.Date is { } d && d <= to).OrderBy(l => l.Date).ThenBy(l => l.Direction).ThenByDescending(l => l.Amount).ToList();
        var after = lines.Where(l => l.Date is { } d && d > to).ToList();
        var unscheduled = lines.Where(l => l.Date is null).OrderByDescending(l => l.Amount).ToList();
        var totalIn = inHorizon.Where(l => l.Direction == "IN").Sum(l => l.Amount);
        var totalOut = inHorizon.Where(l => l.Direction == "OUT").Sum(l => l.Amount);
        var all = lines.Sum(l => l.Amount);
        var share = all == 0 ? 100m : Math.Round((all - unscheduled.Sum(l => l.Amount)) * 100m / all, 1);
        var scenarioRow = scenario;
        var dto = new CashflowForecastDto(projectId is null ? "COMPANY" : "PROJECT", projectId, projectCode, x.BaseCurrency, DateTime.UtcNow, today, to, grain,
            scenarioRow?.Id, scenarioRow?.ScenarioName, opening, openingSource, minimum, banks, periods, totalIn, totalOut, totalIn - totalOut,
            opening is null ? null : opening + totalIn - totalOut, lowest, lowestDate, gap, firstShortfall,
            after.Where(l => l.Direction == "IN").Sum(l => l.Amount), after.Where(l => l.Direction == "OUT").Sum(l => l.Amount),
            unscheduled.Where(l => l.Direction == "IN").Sum(l => l.Amount), unscheduled.Where(l => l.Direction == "OUT").Sum(l => l.Amount), share,
            CashflowEngine.Categories(inHorizon), gaps,
            includeLines ? inHorizon.Take(CashflowTypes.MaxLines).ToList() : [], includeLines ? unscheduled.Take(500).ToList() : [],
            includeLines && inHorizon.Count > CashflowTypes.MaxLines);
        return new Computation(dto, lines, x);
    }

    // ---------------------------------------------------------------- working capital
    public async Task<WorkingCapitalDto> WorkingCapitalAsync(long? projectId)
    {
        if (projectId is { } pid) await EnsureProjectAsync(pid, Permissions.Finance.CashflowView);
        else await EnsureCompanyAsync(Permissions.Finance.CashflowView);
        var today = clock.Today;
        var s = await repo.WorkingCapitalAsync(me.TenantId, me.CompanyId, projectId, today);
        var aging = await repo.AgingAsync(me.TenantId, me.CompanyId, projectId, today);
        var notes = new List<string>();
        decimal? cash;
        var (currency, bankRows) = await repo.BanksAsync(me.TenantId, me.CompanyId);
        if (projectId is { } p2)
        {
            cash = (await repo.ProjectPositionsAsync(me.TenantId, me.CompanyId)).FirstOrDefault(p => p.ProjectId == p2)?.Position ?? 0;
            notes.Add("Tiền của dự án = tiền đã thu từ khách hàng − tiền đã chi cho dự án qua ngân hàng (không phải số dư một tài khoản riêng).");
        }
        else
        {
            var included = bankRows.Where(b => string.Equals(b.CurrencyCode, currency, StringComparison.OrdinalIgnoreCase)).ToList();
            cash = included.Count == 0 ? null : included.Sum(b => b.Balance);
            if (cash is null) notes.Add("Chưa có tài khoản ngân hàng/quỹ: không tính được vốn lưu động.");
        }
        var retIn = Math.Max(0, s.RetentionIn);
        var retOut = Math.Max(0, s.RetentionOut);
        var advRecv = Math.Max(0, s.AdvanceInReceived - s.AdvanceInRecovered);
        var advPaid = Math.Max(0, s.AdvanceOutPaid - s.AdvanceOutRecovered);
        decimal? wc = cash is null ? null : cash + s.ArOpen + retIn + advPaid - s.ApOpen - retOut - advRecv;
        var dso = Gate(s.FirstReceivableDate, s.Billed90, s.ArOpen, today, "phải thu", "DSO = Phải thu còn mở ÷ Doanh thu ghi nhận công nợ 90 ngày gần nhất × 90");
        var dpo = Gate(s.FirstPayableDate, s.Purchased90, s.ApOpen, today, "phải trả", "DPO = Phải trả còn mở ÷ Chi phí ghi nhận công nợ 90 ngày gần nhất × 90");
        notes.Add("Giữ lại bảo hành tính từ hồ sơ thanh toán đã ghi nhận công nợ trừ các khoản hoàn trả giữ lại đã lập.");
        notes.Add("Tạm ứng chưa thu hồi = tạm ứng đã nhận/đã trả trừ phần đã khấu trừ trong hồ sơ thanh toán.");
        AgingBucket[] Buckets(string side) => new[] { "CURRENT", "1_30", "31_60", "61_90", "90_PLUS" }.Select(b =>
        {
            var r = aging.FirstOrDefault(a => a.Side == side && a.Bucket == b);
            return new AgingBucket(b, r?.Count ?? 0, r?.Amount ?? 0);
        }).ToArray();
        return new WorkingCapitalDto(projectId is null ? "COMPANY" : "PROJECT", projectId, currency, DateTime.UtcNow, cash, s.ArOpen, s.ArOverdue, Buckets("AR"),
            s.ApOpen, s.ApOverdue, Buckets("AP"), retIn, retOut, advRecv, advPaid, wc, s.ArOverdue + retIn, dso, dpo, notes);
    }

    /// <summary>DSO/DPO are only reported with at least 90 days of debt history and some billing in the last 90 days.</summary>
    public static GatedMetric Gate(DateOnly? first, decimal billed90, decimal open, DateOnly today, string what, string formula)
    {
        if (first is null) return new GatedMetric(null, $"Chưa có công nợ {what} nào trong hệ thống.", formula);
        if (today.DayNumber - first.Value.DayNumber < 90)
            return new GatedMetric(null, $"Lịch sử công nợ {what} mới có {today.DayNumber - first.Value.DayNumber} ngày (cần ít nhất 90 ngày).", formula);
        if (billed90 <= 0) return new GatedMetric(null, $"Không phát sinh công nợ {what} trong 90 ngày gần nhất.", formula);
        return new GatedMetric(Math.Round(open / billed90 * 90m, 1), null, formula);
    }

    // ---------------------------------------------------------------- CEO / CFO dashboard
    public async Task<CfoDashboardDto> DashboardAsync()
    {
        await EnsureCompanyAsync(Permissions.Finance.CashflowView);
        var today = clock.Today;
        var comp = await ComputeAsync(null, 90, "DAY", null, false);
        var f = comp.Dto;
        var dated = comp.AllLines.Where(l => l.Date is { } d && d <= today.AddDays(89)).ToList();
        var needs = new List<NeedWindow>();
        foreach (var n in new[] { 30, 60, 90 })
        {
            var ps = f.Periods.Where(p => p.Start <= today.AddDays(n - 1)).ToList();
            var cin = ps.Sum(p => p.CashIn);
            var cout = ps.Sum(p => p.CashOut);
            decimal? low = f.OpeningBalance is null || ps.Count == 0 ? null : ps.Min(p => p.LowestBalance);
            needs.Add(new NeedWindow(n, cin, cout, cin - cout, low, low is null ? null : Math.Max(0, f.MinimumCash - low.Value)));
        }

        var positions = await repo.ProjectPositionsAsync(me.TenantId, me.CompanyId);
        var flows = (await repo.ProjectMonthFlowsAsync(me.TenantId, me.CompanyId, new DateOnly(today.Year, today.Month, 1).AddMonths(-ProjectNegativeLookbackMonths)))
            .ToLookup(m => m.ProjectId);
        var projects = positions.Select(p =>
        {
            var future = dated.Where(l => l.ProjectId == p.ProjectId).Sum(l => l.Direction == "IN" ? l.Amount : -l.Amount);
            return p with { NegativeMonths = NegativeMonths(p.Position, flows[p.ProjectId].ToList(), today), Forecast90Position = p.Position + future };
        }).ToList();
        var negative = projects.Where(p => p.Position < 0 || p.Forecast90Position < 0).OrderBy(p => Math.Min(p.Position, p.Forecast90Position ?? 0)).ToList();
        var wc = await repo.WorkingCapitalAsync(me.TenantId, me.CompanyId, null, today);
        var overdue = await repo.OverdueAsync(me.TenantId, me.CompanyId, today, 20);
        var available = comp.Inputs.Banks.Where(b => string.Equals(b.CurrencyCode, f.CurrencyCode, StringComparison.OrdinalIgnoreCase)).ToList();

        var alerts = new List<CashflowAlert>();
        if (f.OpeningBalance is null)
            alerts.Add(new CashflowAlert("NO_BANK_ACCOUNT", "CRITICAL", "Chưa có tài khoản ngân hàng/quỹ – không xác định được tiền hiện có và nhu cầu vốn."));
        if (f.FirstShortfallDate is { } sd)
            alerts.Add(new CashflowAlert("SHORTFALL", "CRITICAL",
                $"Dự báo số dư xuống dưới mức tối thiểu từ {sd:dd/MM/yyyy}; nhu cầu vốn bổ sung trong 90 ngày: {f.FundingGap:N0} {f.CurrencyCode}."));
        if (wc.ArOverdue > 0)
            alerts.Add(new CashflowAlert("AR_OVERDUE", "WARNING", $"Phải thu quá hạn {wc.ArOverdue:N0} {f.CurrencyCode} – không được tính là sẽ thu trong dự báo."));
        if (wc.ApOverdue > 0) alerts.Add(new CashflowAlert("AP_OVERDUE", "WARNING", $"Phải trả quá hạn {wc.ApOverdue:N0} {f.CurrencyCode}."));
        foreach (var p in negative.Where(p => p.NegativeMonths >= 3).Take(5))
            alerts.Add(new CashflowAlert("PROJECT_NEGATIVE", "WARNING", $"Dự án {p.ProjectCode} có dòng tiền âm {p.NegativeMonths} tháng liên tiếp ({p.Position:N0} {f.CurrencyCode})."));
        var warningGaps = f.DataGaps.Count(g => g.Severity != "INFO" && g.Code != "NO_BANK_ACCOUNT");
        if (warningGaps > 0)
            alerts.Add(new CashflowAlert("DATA_QUALITY", "INFO", $"{warningGaps} vấn đề dữ liệu làm giảm độ tin cậy của dự báo (xem chi tiết ở trang Dòng tiền)."));

        return new CfoDashboardDto(f.CurrencyCode, DateTime.UtcNow, f.OpeningBalance, available.Count == 0 ? null : available.Sum(b => b.Available), f.MinimumCash,
            projects.Where(p => p.Position > 0).Sum(p => p.Position), projects, wc.ArOpen, wc.ArOverdue, wc.ApOpen, wc.ApOverdue, needs, f.FirstShortfallDate,
            negative, overdue, alerts, f.DataGaps, f.ScheduledSharePct);
    }

    /// <summary>Consecutive month-ends (ending with the last completed month) at which the project's cumulative cash position was below zero.</summary>
    public static int NegativeMonths(decimal currentPosition, IReadOnlyList<ProjectMonthFlow> flows, DateOnly today)
    {
        var position = currentPosition;
        var thisMonth = new DateOnly(today.Year, today.Month, 1);
        position -= flows.Where(f => f.Month >= thisMonth).Sum(f => f.CashIn - f.CashOut);   // back to the end of last month
        var count = 0;
        for (var m = thisMonth.AddMonths(-1); m >= thisMonth.AddMonths(-ProjectNegativeLookbackMonths); m = m.AddMonths(-1))
        {
            if (position >= 0) break;
            count++;
            position -= flows.Where(f => f.Month == m).Sum(f => f.CashIn - f.CashOut);
        }
        return count;
    }

    // ---------------------------------------------------------------- payment priority (recommendation only)
    public async Task<PaymentPriorityDto> PaymentPriorityAsync(long? projectId)
    {
        await EnsureCompanyAsync(Permissions.Finance.CashflowView);
        var today = clock.Today;
        var (currency, bankRows) = await repo.BanksAsync(me.TenantId, me.CompanyId);
        var banks = bankRows.Where(b => string.Equals(b.CurrencyCode, currency, StringComparison.OrdinalIgnoreCase)).ToList();
        decimal? available = banks.Count == 0 ? null : banks.Sum(b => b.Available);
        var planned = await repo.ApprovedNotOrderedAsync(me.TenantId, me.CompanyId);
        decimal? forNew = available is null ? null : available - planned;
        var rows = await repo.UnplannedPayablesAsync(me.TenantId, me.CompanyId, projectId);
        var items = Prioritise(rows, today, forNew);
        return new PaymentPriorityDto(DateTime.UtcNow, currency, available, planned, forNew, items,
            "Đề xuất thứ tự ưu tiên để người phụ trách lập kế hoạch chi tuần. Hệ thống không tự lập kế hoạch, không tạo lệnh chi và không chuyển tiền.");
    }

    public static List<PaymentPriorityItem> Prioritise(IReadOnlyList<CfPriorityRow> rows, DateOnly today, decimal? availableForNew)
    {
        static int Rank(string p) => p switch { "CRITICAL" => 0, "HIGH" => 1, "NORMAL" => 2, _ => 3 };
        var ranked = rows.Select(r =>
        {
            var late = today.DayNumber - r.DueDate.DayNumber;
            var critical = r.ContractType is "SUBCONTRACT" or "EQUIPMENT_RENTAL";
            var (priority, reason) = late > 30 ? ("CRITICAL", $"Quá hạn {late} ngày")
                : late > 0 && critical ? ("CRITICAL", $"Quá hạn {late} ngày – {(r.ContractType == "SUBCONTRACT" ? "nhà thầu phụ" : "thuê thiết bị")} có thể dừng thi công")
                : late > 0 ? ("HIGH", $"Quá hạn {late} ngày")
                : late >= -7 ? ("HIGH", $"Đến hạn trong {-late} ngày")
                : late >= -30 ? ("NORMAL", $"Đến hạn trong {-late} ngày")
                : ("LOW", $"Đến hạn {r.DueDate:dd/MM/yyyy}");
            return (r, late, priority, reason);
        }).OrderBy(t => Rank(t.priority)).ThenBy(t => t.r.DueDate).ThenByDescending(t => t.r.OpenAmount - t.r.ScheduledAmount).ToList();
        var cumulative = 0m;
        var result = new List<PaymentPriorityItem>();
        foreach (var (r, late, priority, reason) in ranked)
        {
            var amount = r.OpenAmount - r.ScheduledAmount;
            cumulative += amount;
            result.Add(new PaymentPriorityItem(r.PayableId, r.PayableNo, r.PartnerName, r.ProjectCode, r.ContractNo, r.ContractType, amount, r.DueDate,
                Math.Max(0, late), priority, reason, availableForNew is { } a && cumulative <= a, cumulative));
        }
        return result;
    }

    // ---------------------------------------------------------------- expected cash items (entered by people)
    public async Task<PagedResult<CashflowItemDto>> ItemsAsync(CashflowItemQuery q)
    {
        if (q.ProjectId is { } pid) await EnsureProjectAsync(pid, Permissions.Finance.CashflowView);
        else await EnsureCompanyAsync(Permissions.Finance.CashflowView);
        return await repo.ItemsAsync(me.TenantId, me.CompanyId, q);
    }

    private async Task<CashflowItemInput> ValidItemAsync(CashflowItemInput i)
    {
        var direction = (i.Direction ?? "").Trim().ToUpperInvariant();
        if (direction is not ("IN" or "OUT")) throw ValidationException.For("direction", "Chiều dòng tiền phải là IN (thu) hoặc OUT (chi).");
        var category = (i.Category ?? "").Trim().ToUpperInvariant();
        var allowed = direction == "IN" ? CashflowTypes.ItemCategoriesIn : CashflowTypes.ItemCategoriesOut;
        if (!allowed.Contains(category)) throw ValidationException.For("category", $"Nhóm không hợp lệ cho chiều {direction}: {string.Join(", ", allowed)}.");
        var description = AdminService.Required(i.Description, "description", 500);
        if (i.Amount <= 0 || i.Amount > 1_000_000_000_000_000m) throw ValidationException.For("amount", "Số tiền phải lớn hơn 0.");
        var recurrence = string.IsNullOrWhiteSpace(i.Recurrence) ? "NONE" : i.Recurrence.Trim().ToUpperInvariant();
        if (recurrence is not ("NONE" or "MONTHLY" or "QUARTERLY")) throw ValidationException.For("recurrence", "Lặp lại phải là NONE, MONTHLY hoặc QUARTERLY.");
        var today = clock.Today;
        if (recurrence == "NONE")
        {
            if (i.EndDate is not null) throw ValidationException.For("endDate", "Khoản không lặp lại không có ngày kết thúc.");
            if (i.StartDate < today) throw ValidationException.For("startDate", "Ngày dự kiến phải từ hôm nay trở đi (khoản đã phát sinh ghi vào công nợ hoặc ngân hàng).");
        }
        else
        {
            if (i.EndDate is { } e && e < i.StartDate) throw ValidationException.For("endDate", "Ngày kết thúc phải sau ngày bắt đầu.");
            if (i.EndDate is null) throw ValidationException.For("endDate", "Khoản lặp lại cần ngày kết thúc.");
            if (i.EndDate < today) throw ValidationException.For("endDate", "Khoản lặp lại đã kết thúc trong quá khứ.");
        }
        if (i.StartDate > today.AddYears(5) || i.EndDate > today.AddYears(10)) throw ValidationException.For("startDate", "Ngày quá xa so với hiện tại.");
        if (i.ProjectId is { } pid) await EnsureProjectAsync(pid, Permissions.Finance.CashflowManage);
        else await EnsureCompanyAsync(Permissions.Finance.CashflowManage);
        return i with { Direction = direction, Category = category, Description = description, Recurrence = recurrence };
    }

    public async Task<CashflowItemDto> CreateItemAsync(CashflowItemInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Finance.CashflowManage);
        var i = await ValidItemAsync(input);
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertItemAsync(me.TenantId, me.CompanyId, i, me.UserId);
            await audit.WriteAsync("CREATE", "fin.CashflowItem", newId, null, i with { RowVersion = null });
            return newId;
        });
        return (await repo.ItemAsync(me.TenantId, me.CompanyId, id))!;
    }

    private async Task<CashflowItemDto> ItemForWriteAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Finance.CashflowManage);
        var item = await repo.ItemAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Khoản dự kiến", id);
        if (item.ProjectId is { } pid) await EnsureProjectAsync(pid, Permissions.Finance.CashflowManage);
        else await EnsureCompanyAsync(Permissions.Finance.CashflowManage);
        if (item.Status != "ACTIVE") throw new BusinessRuleException("INVALID_TRANSITION", "Khoản dự kiến đã hủy.");
        return item;
    }

    public async Task<CashflowItemDto> UpdateItemAsync(long id, CashflowItemInput input)
    {
        var before = await ItemForWriteAsync(id);
        Contracts.ContractIntelAccess.Rv(input.RowVersion);
        var i = await ValidItemAsync(input);
        await db.InTransactionAsync(async () =>
        {
            if (await repo.UpdateItemAsync(id, i, me.UserId) != 1) throw Contracts.ContractIntelAccess.Stale("Khoản dự kiến");
            await audit.WriteAsync("UPDATE", "fin.CashflowItem", id, before with { RowVersion = "" }, i with { RowVersion = null });
        });
        return (await repo.ItemAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<CashflowItemDto> CancelItemAsync(long id, CashflowCancelInput input)
    {
        var before = await ItemForWriteAsync(id);
        var note = AdminService.Required(input.Reason, "reason", 500);
        Contracts.ContractIntelAccess.Rv(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (await repo.CancelItemAsync(id, note, input.RowVersion!, me.UserId) != 1) throw Contracts.ContractIntelAccess.Stale("Khoản dự kiến");
            await audit.WriteAsync("CANCEL", "fin.CashflowItem", id, new { before.Status }, new { Status = "CANCELLED", note });
        });
        return (await repo.ItemAsync(me.TenantId, me.CompanyId, id))!;
    }

    // ---------------------------------------------------------------- scenarios (declarative, never posted anywhere)
    public async Task<IReadOnlyList<CashflowScenarioDto>> ScenariosAsync(bool includeArchived)
    {
        await EnsureCompanyAsync(Permissions.Finance.CashflowView);
        return await repo.ScenariosAsync(me.TenantId, me.CompanyId, includeArchived);
    }

    public async Task<CashflowScenarioDto> ScenarioAsync(long id) => await ScenarioForReadAsync(id, true);

    private async Task<CashflowScenarioDto> ScenarioForReadAsync(long id, bool checkAccess = false)
    {
        if (checkAccess) await EnsureCompanyAsync(Permissions.Finance.CashflowView);
        return await repo.ScenarioAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Kịch bản dòng tiền", id);
    }

    private async Task<(string Name, string? Description, List<CashflowAdjustmentInput> Adjustments)> ValidScenarioAsync(CashflowScenarioInput s, long? exceptId)
    {
        var name = AdminService.Required(s.ScenarioName, "scenarioName", 150);
        var description = AdminService.Optional(s.Description, "description", 1000);
        if (s.Adjustments is null || s.Adjustments.Count == 0) throw ValidationException.For("adjustments", "Kịch bản cần ít nhất một giả định.");
        if (s.Adjustments.Count > 20) throw ValidationException.For("adjustments", "Tối đa 20 giả định cho một kịch bản.");
        var list = new List<CashflowAdjustmentInput>();
        for (var k = 0; k < s.Adjustments.Count; k++)
        {
            var a = s.Adjustments[k];
            var field = $"adjustments[{k}]";
            var type = (a.AdjustmentType ?? "").Trim().ToUpperInvariant();
            if (!CashflowTypes.AdjustmentTypes.Contains(type)) throw ValidationException.For(field, "Loại giả định không hợp lệ.");
            if (a.ProjectId is { } pid)
            {
                var p = await repo.ProjectAsync(me.TenantId, pid);
                if (p is null || p.Value.CompanyId != me.CompanyId) throw ValidationException.For(field, "Dự án không tồn tại.");
            }
            var note = AdminService.Optional(a.Note, field + ".note", 500);
            CashflowAdjustmentInput v = type switch
            {
                "CUSTOMER_DELAY" or "PROGRESS_DELAY" or "SUBCONTRACTOR_EARLY" => a.Days is >= 1 and <= 365
                    ? new CashflowAdjustmentInput(type, a.ProjectId, a.Days, null, null, null, note)
                    : throw ValidationException.For(field + ".days", "Số ngày từ 1 đến 365."),
                "MATERIAL_PRICE" => a.Percent is { } pc && pc != 0 && pc >= -50 && pc <= 200
                    ? new CashflowAdjustmentInput(type, a.ProjectId, null, Math.Round(pc, 4), null, null, note)
                    : throw ValidationException.For(field + ".percent", "Tỷ lệ thay đổi giá từ -50% đến 200% và khác 0."),
                _ => a.Amount is > 0 and <= 1_000_000_000_000_000m && a.EffectiveDate is not null
                    ? new CashflowAdjustmentInput(type, a.ProjectId, null, null, a.Amount, a.EffectiveDate, note)
                    : throw ValidationException.For(field + ".amount", "Chi phí phát sinh cần số tiền lớn hơn 0 và ngày dự kiến chi."),
            };
            list.Add(v);
        }
        if (await repo.ScenarioNameExistsAsync(me.CompanyId, name, exceptId)) throw new ConflictException("Tên kịch bản đã tồn tại.", "DUPLICATE_NAME");
        return (name, description, list);
    }

    public async Task<CashflowScenarioDto> CreateScenarioAsync(CashflowScenarioInput input)
    {
        await EnsureCompanyAsync(Permissions.Finance.CashflowManage);
        var (name, description, adjustments) = await ValidScenarioAsync(input, null);
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertScenarioAsync(me.TenantId, me.CompanyId, name, description, me.UserId);
            await repo.ReplaceAdjustmentsAsync(me.TenantId, newId, adjustments, me.UserId);
            await audit.WriteAsync("CREATE", "fin.CashflowScenario", newId, null, new { name, description, adjustments });
            return newId;
        });
        return (await repo.ScenarioAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<CashflowScenarioDto> UpdateScenarioAsync(long id, CashflowScenarioInput input)
    {
        await EnsureCompanyAsync(Permissions.Finance.CashflowManage);
        var before = await ScenarioForReadAsync(id);
        if (before.Status != "ACTIVE") throw new BusinessRuleException("INVALID_TRANSITION", "Kịch bản đã lưu trữ – không sửa được.");
        Contracts.ContractIntelAccess.Rv(input.RowVersion);
        var (name, description, adjustments) = await ValidScenarioAsync(input, id);
        await db.InTransactionAsync(async () =>
        {
            if (await repo.UpdateScenarioAsync(id, name, description, input.RowVersion!, me.UserId) != 1) throw Contracts.ContractIntelAccess.Stale("Kịch bản");
            await repo.ReplaceAdjustmentsAsync(me.TenantId, id, adjustments, me.UserId);
            await audit.WriteAsync("UPDATE", "fin.CashflowScenario", id, new { before.ScenarioName, before.Description, before.Adjustments },
                new { name, description, adjustments });
        });
        return (await repo.ScenarioAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<CashflowScenarioDto> SetScenarioStatusAsync(long id, string status, string? rowVersion)
    {
        await EnsureCompanyAsync(Permissions.Finance.CashflowManage);
        if (status is not ("ACTIVE" or "ARCHIVED")) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        var before = await ScenarioForReadAsync(id);
        if (before.Status == status) throw new BusinessRuleException("INVALID_TRANSITION", status == "ARCHIVED" ? "Kịch bản đã lưu trữ." : "Kịch bản đang dùng.");
        Contracts.ContractIntelAccess.Rv(rowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (await repo.SetScenarioStatusAsync(id, status, rowVersion!, me.UserId) != 1) throw Contracts.ContractIntelAccess.Stale("Kịch bản");
            await audit.WriteAsync(status == "ARCHIVED" ? "ARCHIVE" : "RESTORE", "fin.CashflowScenario", id, new { before.Status }, new { Status = status });
        });
        return (await repo.ScenarioAsync(me.TenantId, me.CompanyId, id))!;
    }

    // ---------------------------------------------------------------- watch (system job, twice a day)
    public Task<IReadOnlyList<(long TenantId, long CompanyId)>> ActiveCompaniesAsync()
    {
        if (!system.Active || system.UserId != 0) throw new ForbiddenException("Chỉ tác vụ hệ thống được quét dòng tiền.");
        return repo.ActiveCompaniesAsync();
    }

    /// <summary>
    /// Forecasts 90 days for the scope's company; when the balance is expected to fall below the minimum it publishes one
    /// Cashflow.ShortfallForecast event per (company, first shortfall date) and notifies the people who manage cash. Nothing else changes.
    /// </summary>
    public async Task<CashflowWatchResult> RunWatchAsync()
    {
        if (!system.Active || system.UserId != 0 || system.TenantId != me.TenantId) throw new ForbiddenException("Chỉ tác vụ hệ thống được quét dòng tiền.");
        var f = (await ComputeAsync(null, 90, "DAY", null, false)).Dto;
        if (f.FirstShortfallDate is not { } sd) return new CashflowWatchResult(false, null, f.FundingGap, false);
        var key = $"Cashflow.Shortfall:{me.CompanyId}:{sd:yyyyMMdd}";
        if (await repo.EventExistsAsync(me.TenantId, key)) return new CashflowWatchResult(true, sd, f.FundingGap, false);
        await events.PublishAsync(AiOs.BusinessEventTypes.CashflowShortfallForecast, "core.Company", me.CompanyId,
            new { companyId = me.CompanyId, firstShortfallDate = sd, fundingGap = f.FundingGap, lowestBalance = f.LowestBalance, lowestDate = f.LowestDate,
                minimumCash = f.MinimumCash, currency = f.CurrencyCode, horizonDays = 90,
                dataGaps = f.DataGaps.Where(g => g.Severity != "INFO").Select(g => g.Code).ToList() },
            null, key);
        var users = await repo.CompanyUsersWithPermissionAsync(me.TenantId, me.CompanyId, Permissions.Finance.CashflowManage);
        if (users.Count > 0)
            await notifications.NotifyAsync(me.TenantId, users, "FINANCE", $"Cảnh báo dòng tiền: dự báo thiếu tiền từ {sd:dd/MM/yyyy}",
                $"Số dư dự báo thấp nhất {f.LowestBalance:N0} {f.CurrencyCode} ngày {f.LowestDate:dd/MM/yyyy}; cần bổ sung khoảng {f.FundingGap:N0} {f.CurrencyCode} " +
                "để giữ mức tối thiểu. Xem trang Dòng tiền để kiểm tra giả định.", "core.Company", me.CompanyId);
        return new CashflowWatchResult(true, sd, f.FundingGap, true);
    }
}

public sealed record CashflowCancelInput(string? Reason, string? RowVersion);
public sealed record CashflowStatusInput(string? RowVersion);
public sealed record CashflowWatchResult(bool Shortfall, DateOnly? FirstShortfallDate, decimal? FundingGap, bool Published);
