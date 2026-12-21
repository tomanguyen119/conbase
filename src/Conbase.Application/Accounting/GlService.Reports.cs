using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Accounting;

public sealed record GlCompanyInfo(string CompanyName, string? TaxCode, string? Address);

public sealed record GlClosingDto(long Id, DateOnly PeriodFrom, DateOnly PeriodTo, decimal CogsAmount, decimal VatOffsetAmount, decimal CitAmount,
    decimal ProfitBeforeTax, decimal NetProfit, bool CarryForward, int EntryCount, string Status, string? Note, DateTime CreatedAt, string? CreatedByName,
    DateTime? CancelledAt, string? CancelledByName, string? CancelReason, decimal FxDiffAmount)
{
    public bool CanCancel { get; init; }
}

public sealed record GlClosingProject(long ProjectId, string ProjectCode, string ProjectName, decimal WipBalance, decimal RevenueInPeriod, decimal Suggested,
    decimal Amount, decimal? CostRatio = null);

public sealed record GlDraftLineView(string AccountCode, string AccountName, decimal Debit, decimal Credit, string? ProjectCode, string? Description);

public sealed record GlDraftView(string Step, DateOnly EntryDate, string Description, decimal Total, IReadOnlyList<GlDraftLineView> Lines);

public sealed record GlClosingPreview(DateOnly From, DateOnly To, DateOnly? LastClosingTo, IReadOnlyList<GlClosingProject> Projects, decimal Cogs, decimal VatIn,
    decimal VatOut, decimal VatOffset, decimal ProfitBeforeTax, decimal SuggestedCit, decimal Cit, decimal NetProfit, bool CanCarryForward,
    IReadOnlyList<GlDraftView> Entries, IReadOnlyList<string> Warnings, IReadOnlyList<string> Blockers)
{
    /// <summary>Net exchange difference of the revaluation (V057): gain &gt; 0, loss &lt; 0.</summary>
    public decimal FxDifference { get; init; }
}

public sealed record GlCancelClosingInput(string? Reason);

/// <summary>Period-end closing and the financial statements (V054).</summary>
public sealed partial class GlService
{
    public const int MaxCogsLines = 500;

    // ---------- closing ----------

    public async Task<IReadOnlyList<GlClosingDto>> ClosingsAsync()
    {
        await EnsureAsync(Permissions.Finance.GlView);
        var list = await repo.ClosingsAsync(me.TenantId, me.CompanyId);
        var canManage = await authz.HasPermissionAsync(Permissions.Finance.GlManage);
        var latest = await repo.LatestPostedClosingIdAsync(me.TenantId, me.CompanyId);
        return list.Select(c => c with { CanCancel = canManage && c.Id == latest }).ToList();
    }

    private sealed record ClosingWork(DateOnly From, DateOnly To, GlClosingPlan Plan, List<GlClosingProject> Projects, List<string> Warnings, List<string> Blockers,
        IReadOnlyDictionary<long, GlAccountDto> Accounts, IReadOnlyDictionary<long, (string Code, string Name)> ProjectNames);

    /// <summary>Everything the closing would post, computed from the ledger as it is now. Reads only.</summary>
    private async Task<ClosingWork> PlanClosingAsync(GlClosingInput input)
    {
        var to = input.To ?? throw ValidationException.For("to", "Chọn ngày kết chuyển (ngày cuối kỳ).");
        var last = await repo.LatestClosingToAsync(me.TenantId, me.CompanyId);
        var setting = (await repo.SettingAsync(me.TenantId, me.CompanyId))!;
        var fyStart = setting.FiscalYearStartMonth;
        var from = input.From ?? (last is { } l && l < to ? l.AddDays(1) : GlFiscalYear.Start(to, fyStart));
        if (from > to) throw ValidationException.For("from", "Từ ngày phải trước ngày kết chuyển.");
        if (to > clock.Today) throw ValidationException.For("to", "Không kết chuyển cho kỳ chưa kết thúc (ngày ở tương lai).");
        if (to.Year < 2000) throw ValidationException.For("to", "Ngày không hợp lệ.");
        if (input.CarryForward && !GlFiscalYear.IsYearEnd(to, fyStart))
            throw ValidationException.For("carryForward",
                $"Chỉ kết chuyển lợi nhuận sang lũy kế khi kết chuyển ngày cuối năm tài chính ({GlFiscalYear.End(to, fyStart):dd/MM/yyyy}).");
        if (input.CitAmount is { } cit && (cit < 0 || decimal.Round(cit, 0) != cit || cit > 999_999_999_999_999m))
            throw ValidationException.For("citAmount", "Thuế TNDN là số đồng nguyên không âm.");
        var cogsIn = input.Cogs?.Where(c => c.Amount != 0).ToList();
        if (cogsIn is not null)
        {
            if (cogsIn.Count > MaxCogsLines) throw ValidationException.For("cogs", $"Tối đa {MaxCogsLines} dự án.");
            if (cogsIn.Select(c => c.ProjectId).Distinct().Count() != cogsIn.Count) throw ValidationException.For("cogs", "Mỗi dự án chỉ một dòng.");
            for (var i = 0; i < cogsIn.Count; i++)
            {
                if (cogsIn[i].Amount < 0 || decimal.Round(cogsIn[i].Amount, 0) != cogsIn[i].Amount)
                    throw ValidationException.For($"cogs[{i}].amount", "Giá vốn là số đồng nguyên dương.");
                if (!await repo.ProjectOkAsync(me.TenantId, me.CompanyId, cogsIn[i].ProjectId)) throw ValidationException.For($"cogs[{i}].projectId", "Dự án không tồn tại.");
            }
        }

        var roles = await repo.RoleMapAsync(me.TenantId, me.CompanyId);
        var accounts = (await repo.AccountsAsync(me.TenantId, me.CompanyId)).ToDictionary(a => a.Id);
        var units = await repo.UnitsAsync(me.TenantId, me.CompanyId, to);
        var wipRoles = new[] { GlRoles.WipMaterial, GlRoles.WipLabor, GlRoles.WipMachine, GlRoles.WipSubcontract, GlRoles.WipOther };
        var wip = wipRoles.Where(roles.ContainsKey).Select(r => roles[r].Id).ToHashSet();
        // Where 621/622/623/627 balances go: the postable 154 account (the one the work-in-progress roles use first, else one named 154…).
        var wipTarget = wipRoles.Where(roles.ContainsKey).Select(r => roles[r])
            .Concat(accounts.Values.OrderBy(a => a.Code, StringComparer.Ordinal).Select(a => new GlAccountRef(a.Id, a.Code, a.Name, a.IsPostable, a.IsActive, false, true)))
            .FirstOrDefault(a => a.Code.StartsWith("154", StringComparison.Ordinal) && a.IsPostable && a.IsActive);
        if (wipTarget is not null) wip.Add(wipTarget.Id);
        // E18: periodic inventory method – production costs and work in progress pass through 631 (PERIODIC_COST role) at the closing.
        var periodicMethod = setting.InventoryMethod == GlOptions.Periodic;
        var periodic = periodicMethod && roles.TryGetValue(GlRoles.PeriodicCost, out var pc) && pc.IsActive && pc.IsPostable ? pc : null;
        if (periodic is not null) wip.Add(periodic.Id);
        var revenue = await repo.RevenueByProjectAsync(me.TenantId, me.CompanyId, from, to);
        bool WipOrMoved(GlUnit u) => wip.Contains(u.AccountId) || (wipTarget is not null && GlClosingRules.IsAutoProduction(u.Code));
        var wipByProject = units.Where(u => WipOrMoved(u) && u.ProjectId is not null).GroupBy(u => u.ProjectId!.Value)
            .ToDictionary(g => g.Key, g => g.Where(u => u.Net > 0).Sum(u => u.Net));
        var projectIds = wipByProject.Where(w => w.Value > 0).Select(w => w.Key).Union(revenue.Where(r => r.Value != 0).Select(r => r.Key))
            .Union(cogsIn?.Select(c => c.ProjectId) ?? []).ToList();
        var names = await repo.ProjectNamesAsync(me.TenantId, me.CompanyId, projectIds);
        var basis = (input.CogsBasis ?? GlCogsBasis.Wip).Trim().ToUpperInvariant();
        if (!GlCogsBasis.All.Contains(basis)) throw ValidationException.For("cogsBasis", "Cách gợi ý giá vốn không hợp lệ.");
        var plans = basis == GlCogsBasis.Ratio ? await repo.ProjectCostPlansAsync(me.TenantId, me.CompanyId, projectIds) : new Dictionary<long, (decimal, decimal)>();
        decimal? Ratio(long p) => plans.TryGetValue(p, out var x) && x.Budget > 0 && x.ContractValue > 0 ? decimal.Round(x.Budget / x.ContractValue, 4) : null;
        var noPlan = new List<string>();
        // Suggestion: the whole work in progress of a project that recognised revenue in the period (WIP), or (E21, RATIO) the revenue of the period × the
        // planned cost ratio – cost of the accepted work; the accountant adjusts it. The work still in progress stays in 154.
        // Whole dong, as a typed cost of sales must be: a work in progress of …603,5 suggests …603.
        decimal Suggest(long p) => decimal.Floor(SuggestExact(p));
        decimal SuggestExact(long p)
        {
            var rev = revenue.GetValueOrDefault(p);
            var w = wipByProject.GetValueOrDefault(p);
            if (rev <= 0) return 0;
            if (basis != GlCogsBasis.Ratio) return w;
            var (b, cv) = plans.GetValueOrDefault(p);
            return GlCogsBasis.Suggest(rev, w, b, cv) ?? w;
        }
        var cogs = cogsIn ?? projectIds.Select(p => new GlCogsInput(p, Suggest(p))).Where(c => c.Amount > 0).ToList();
        var projects = projectIds
            .Select(p => new GlClosingProject(p, names.GetValueOrDefault(p).Code ?? "", names.GetValueOrDefault(p).Name ?? "", wipByProject.GetValueOrDefault(p),
                revenue.GetValueOrDefault(p), Suggest(p), cogs.FirstOrDefault(c => c.ProjectId == p)?.Amount ?? 0, Ratio(p)))
            .OrderBy(p => p.ProjectCode, StringComparer.Ordinal).ToList();

        var blockers = new List<string>();
        // Foreign-currency revaluation (V057): every currency with a balance needs a rate of the closing date (at most MaxAgeDays old).
        GlFxRevaluation? fxPlan = null;
        var fxUnits = input.Revalue ? await repo.FxUnitsAsync(me.TenantId, me.CompanyId, to) : [];
        var fxRates = new Dictionary<long, decimal>();
        if (fxUnits.Count > 0)
        {
            var rates = await FxRatesAsync();
            var noRate = new List<string>();
            foreach (var c in fxUnits.Select(u => u.CurrencyId).Distinct())
                if (rates.Rate(c, to) is { } r) fxRates[c] = r;
                else noRate.Add(rates.Code(c));
            if (noRate.Count > 0)
                blockers.Add($"Chưa có tỷ giá {string.Join(", ", noRate.OrderBy(x => x, StringComparer.Ordinal))} trong {GlFxRates.MaxAgeDays} ngày đến {to:dd/MM/yyyy} "
                             + "để đánh giá lại số dư ngoại tệ: nhập ở Sổ cái → Tỷ giá (hoặc bỏ chọn “Đánh giá lại số dư ngoại tệ”).");
        }
        var fxNeedsRoles = fxUnits.Any(u => fxRates.TryGetValue(u.CurrencyId, out var r) && GlFxRates.Difference(u, r) != 0);
        var needed = new List<string> { GlRoles.PlResult, GlRoles.RetainedCurrent };
        if (fxNeedsRoles) needed.AddRange([GlRoles.FxGain, GlRoles.FxLoss]);
        if (cogs.Count > 0) needed.Add(GlRoles.Cogs);
        if (input.VatOffset) needed.AddRange([GlRoles.VatIn, GlRoles.VatOut]);
        if (input.CitAmount is null or > 0) needed.AddRange([GlRoles.CitExpense, GlRoles.CitPayable]);
        if (input.CarryForward) needed.Add(GlRoles.RetainedPrior);
        if (periodicMethod) needed.Add(GlRoles.PeriodicCost);
        var missing = needed.Distinct().Where(r => !roles.TryGetValue(r, out var a) || !a.IsActive || !a.IsPostable).ToList();
        if (missing.Count > 0)
        {
            var labels = GlRoles.Every.Where(r => missing.Contains(r.Code)).Select(r => $"{r.Label} ({r.DefaultAccount})");
            throw new BusinessRuleException("CLOSING_ROLES_MISSING",
                "Chưa gán tài khoản chi tiết cho vai trò kết chuyển: " + string.Join("; ", labels) + ". Bấm “Nạp hệ thống tài khoản TT99” hoặc gán ở Thiết lập kế toán → Tài khoản định khoản.");
        }
        var production = units.Where(u => GlClosingRules.IsProduction(u.Code) && (wipTarget is null || !GlClosingRules.IsAutoProduction(u.Code))
                                           && !(periodic is not null && wipTarget is not null && u.AccountId == periodic.Id))
            .GroupBy(u => u.Code).Where(g => g.Sum(u => u.Net) != 0).Select(g => g.Key).ToList();
        if (production.Count > 0)
            blockers.Add(wipTarget is null
                ? $"Tài khoản chi phí sản xuất {string.Join(", ", production)} còn số dư nhưng chưa có tài khoản 154 chi tiết đang dùng để kết chuyển sang: mở tài khoản 154 hoặc gán vai trò chi phí dở dang."
                : $"Tài khoản {string.Join(", ", production)} (giá thành – kiểm kê định kỳ) còn số dư nhưng công ty đang dùng phương pháp kê khai thường xuyên (hoặc tài khoản này "
                  + "không phải tài khoản gán vai trò giá thành sản xuất): kết chuyển bằng bút toán thủ công, hoặc chọn phương pháp kiểm kê định kỳ ở Thiết lập kế toán.");

        if (fxNeedsRoles) fxPlan = new GlFxRevaluation(fxUnits, fxRates, roles[GlRoles.FxGain], roles[GlRoles.FxLoss]);
        GlClosingPlan plan;
        try
        {
            plan = GlClosingRules.Build(to, $"KC {to:dd/MM/yyyy}", units, roles, wip, cogs, input.VatOffset, input.CitAmount, input.CarryForward, wipTarget, fxPlan, periodic,
                fyStart == 1 ? to.Year.ToString() : $"tài chính {GlFiscalYear.Start(to, fyStart):MM/yyyy}–{to:MM/yyyy}");
        }
        catch (ClosingAmountException ex)
        {
            var i = cogs.FindIndex(c => c.ProjectId == ex.ProjectId);
            throw ValidationException.For($"cogs[{Math.Max(i, 0)}].amount",
                $"Giá vốn của dự án {names.GetValueOrDefault(ex.ProjectId).Code} vượt chi phí dở dang hiện có ({ex.Available.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"))}).");
        }

        var warnings = new List<string>();
        if (basis == GlCogsBasis.Ratio)
        {
            noPlan.AddRange(projects.Where(p => p.RevenueInPeriod > 0 && p.CostRatio is null).Select(p => p.ProjectCode));
            if (noPlan.Count > 0)
                warnings.Add($"Dự án {string.Join(", ", noPlan.Take(10))}{(noPlan.Count > 10 ? "…" : "")} chưa có ngân sách chi phí hoặc giá trị hợp đồng: giá vốn gợi ý = toàn bộ chi phí dở dang.");
        }
        if (!setting.Enabled) warnings.Add("Định khoản tự động đang tắt: chứng từ mới chưa vào sổ cái, số kết chuyển có thể thiếu.");
        if (setting.IssueCount > 0) warnings.Add($"Còn {setting.IssueCount} chứng từ chưa định khoản được (xem Thiết lập kế toán → Chứng từ chưa định khoản).");
        if (last is { } lt && lt >= to) warnings.Add($"Đã có lần kết chuyển đến {lt:dd/MM/yyyy}: lần này chỉ kết chuyển phần phát sinh thêm sau đó.");
        if (plan.Drafts.Count == 0) blockers.Add("Không có số dư nào cần kết chuyển.");
        var closed = await repo.ClosedPeriodsAsync(me.TenantId, me.CompanyId);
        foreach (var d in plan.Drafts.Select(d => d.EntryDate).Distinct().Where(d => InClosed(d, closed)))
            blockers.Add($"Ngày {d:dd/MM/yyyy} thuộc kỳ kế toán đã khóa sổ.");
        if (await repo.LaterClosingExistsAsync(me.TenantId, me.CompanyId, to))
            blockers.Add("Đã có lần kết chuyển cho kỳ sau ngày này: hủy lần kết chuyển sau trước (kết chuyển theo thứ tự).");
        return new ClosingWork(from, to, plan, projects, warnings, blockers, accounts, names);
    }

    private static GlDraftView View(GlDraft d, IReadOnlyDictionary<long, GlAccountDto> accounts, IReadOnlyDictionary<long, (string Code, string Name)> projects) =>
        new(d.SourceKey!, d.EntryDate, d.Description, d.Total, d.Lines.Select(l => new GlDraftLineView(l.AccountCode,
            accounts.TryGetValue(l.AccountId, out var a) ? a.Name : "", l.Debit, l.Credit,
            l.ProjectId is { } p ? projects.GetValueOrDefault(p).Code : null, l.Description)).ToList());

    public async Task<GlClosingPreview> PreviewClosingAsync(GlClosingInput input)
    {
        await EnsureAsync(Permissions.Finance.GlManage);
        var w = await PlanClosingAsync(input);
        var names = w.ProjectNames;
        if (w.Plan.Drafts.Any(d => d.Lines.Any(l => l.ProjectId is { } p && !names.ContainsKey(p))))
            names = await repo.ProjectNamesAsync(me.TenantId, me.CompanyId, w.Plan.Drafts.SelectMany(d => d.Lines).Where(l => l.ProjectId is not null)
                .Select(l => l.ProjectId!.Value).Distinct().ToList());
        var p = w.Plan;
        return new GlClosingPreview(w.From, w.To, await repo.LatestClosingToAsync(me.TenantId, me.CompanyId), w.Projects, p.Cogs, p.VatIn, p.VatOut, p.VatOffset,
            p.ProfitBeforeTax, p.SuggestedCit, p.Cit, p.NetProfit, GlFiscalYear.IsYearEnd(w.To, (await repo.SettingAsync(me.TenantId, me.CompanyId))!.FiscalYearStartMonth),
            p.Drafts.Select(d => View(d, w.Accounts, names)).ToList(), w.Warnings, w.Blockers) { FxDifference = p.FxDifference };
    }

    /// <summary>Posts the closing previewed with the same input. Documents are posted first (when automatic posting is on) so the closing sees them.</summary>
    public async Task<GlClosingDto> CloseAsync(GlClosingInput input)
    {
        await EnsureAsync(Permissions.Finance.GlManage);
        if (!input.Confirm) throw ValidationException.For("confirm", "Xác nhận đã xem trước các bút toán kết chuyển.");
        var setting = (await repo.SettingAsync(me.TenantId, me.CompanyId))!;
        if (setting is { Enabled: true, StartDate: not null }) await RunAsync(ModeManual, setting.StartDate.Value);
        var note = Clean(input.Note, 500);
        var id = await db.InTransactionAsync(async () =>
        {
            await repo.EnsureSettingAsync(me.TenantId, me.CompanyId);
            await repo.LockAsync(me.CompanyId);
            var w = await PlanClosingAsync(input);
            if (w.Blockers.Count > 0) throw new BusinessRuleException("CLOSING_BLOCKED", string.Join(" ", w.Blockers));
            var closingId = await repo.InsertClosingAsync(me.TenantId, me.CompanyId, w.From, w.To, w.Plan, input.CarryForward, note, me.UserId);
            foreach (var d in w.Plan.Drafts) await repo.InsertEntryAsync(me.TenantId, me.CompanyId, d with { SourceId = closingId }, null, me.UserId);
            await repo.SetClosingEntryCountAsync(closingId, w.Plan.Drafts.Count);
            await audit.WriteAsync("CLOSE", "gl.Closing", closingId, null, new
            {
                w.From, w.To, w.Plan.Cogs, w.Plan.VatOffset, w.Plan.Cit, w.Plan.ProfitBeforeTax, w.Plan.NetProfit, input.CarryForward, entries = w.Plan.Drafts.Count,
                w.Plan.FxDifference,
            });
            return closingId;
        });
        return (await ClosingsAsync()).First(c => c.Id == id);
    }

    /// <summary>Cancels the latest closing by reversal entries dated as the originals (its period must still be open).</summary>
    public async Task<GlClosingDto> CancelClosingAsync(long id, GlCancelClosingInput input)
    {
        await EnsureAsync(Permissions.Finance.GlManage);
        var reason = Clean(input.Reason, 400) ?? throw ValidationException.For("reason", "Nhập lý do hủy kết chuyển.");
        await db.InTransactionAsync(async () =>
        {
            await repo.LockAsync(me.CompanyId);
            var c = await repo.ClosingAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Lần kết chuyển", id);
            if (c.Status != "POSTED") throw new BusinessRuleException("CLOSING_CANCELLED", "Lần kết chuyển đã được hủy.");
            if (await repo.LatestPostedClosingIdAsync(me.TenantId, me.CompanyId) != id)
                throw new BusinessRuleException("LATER_CLOSING_EXISTS", "Chỉ hủy được lần kết chuyển mới nhất: hủy các lần sau trước.");
            var entries = await repo.ClosingEntriesAsync(me.TenantId, me.CompanyId, id);
            var closed = await repo.ClosedPeriodsAsync(me.TenantId, me.CompanyId);
            if (entries.FirstOrDefault(e => InClosed(e.EntryDate, closed)) is { } locked)
                throw new BusinessRuleException("PERIOD_CLOSED", $"Ngày {locked.EntryDate:dd/MM/yyyy} thuộc kỳ kế toán đã khóa sổ: mở lại kỳ trước khi hủy kết chuyển.");
            var lines = await repo.EntryLinesAsync(entries.Select(e => e.EntryId).ToList());
            foreach (var e in entries)
            {
                var d = GlPostingRules.Reverse(e with { CancelDate = e.EntryDate }, lines[e.EntryId]);
                await repo.InsertEntryAsync(me.TenantId, me.CompanyId, d with { Description = GlPostingRules.Clip($"Hủy kết chuyển: {reason} – {e.Description}", 500) },
                    null, me.UserId);
            }
            if (await repo.CancelClosingAsync(me.TenantId, me.CompanyId, id, reason, me.UserId) == 0)
                throw new ConflictException("Lần kết chuyển vừa được thay đổi – tải lại rồi thử lại.");
            await audit.WriteAsync("CANCEL", "gl.Closing", id, new { c.Status }, new { Status = "CANCELLED", reason, reversed = entries.Count });
        });
        return (await ClosingsAsync()).First(c => c.Id == id);
    }

    // ---------- financial statements ----------

    /// <summary>E20: the month the company's fiscal year starts (1 = calendar year).</summary>
    private async Task<int> FiscalStartAsync() => (await repo.SettingAsync(me.TenantId, me.CompanyId))?.FiscalYearStartMonth ?? 1;

    private async Task<GlStatement> WithCompanyAsync(GlStatement s)
    {
        var c = await repo.CompanyInfoAsync(me.CompanyId);
        return s with { CompanyName = c.CompanyName, TaxCode = c.TaxCode, Address = c.Address };
    }

    /// <summary>B01-DN as of a date; comparative = the start of the year (số đầu năm): the end of the previous year plus opening-balance entries dated 01/01.</summary>
    public async Task<GlStatement> BalanceSheetAsync(DateOnly asOf)
    {
        await EnsureAsync(Permissions.Finance.GlView);
        if (asOf.Year is < 2000 or > 2200) throw ValidationException.For("asOf", "Ngày không hợp lệ.");
        var prev = GlFiscalYear.Start(asOf, await FiscalStartAsync()).AddDays(-1);
        var s = GlStatements.B01(asOf, prev, await repo.UnitsAsync(me.TenantId, me.CompanyId, asOf), await repo.UnitsAsync(me.TenantId, me.CompanyId, prev, prev.AddDays(1)),
            await ReclassMapAsync(asOf), await ReclassMapAsync(prev));
        return await WithCompanyAsync(s);
    }

    private async Task<Dictionary<string, decimal>> ReclassMapAsync(DateOnly asOf) =>
        (await repo.ReclassAsync(me.TenantId, me.CompanyId, asOf)).ToDictionary(r => r.LineCode, r => r.Amount, StringComparer.Ordinal);

    /// <summary>The long-term reclassification of B01 at a date, with each short-term line's figure before reclassification.</summary>
    public async Task<GlReclassView> ReclassAsync(DateOnly asOf)
    {
        await EnsureAsync(Permissions.Finance.GlView);
        if (asOf.Year is < 2000 or > 2200) throw ValidationException.For("asOf", "Ngày không hợp lệ.");
        var rows = await repo.ReclassAsync(me.TenantId, me.CompanyId, asOf);
        var (values, _) = GlStatements.B01Values(await repo.UnitsAsync(me.TenantId, me.CompanyId, asOf,
            GlFiscalYear.IsYearEnd(asOf, await FiscalStartAsync()) ? asOf.AddDays(1) : null));
        var lines = GlStatements.LongTermOf.Select(kv =>
        {
            var r = rows.FirstOrDefault(x => x.LineCode == kv.Key);
            return new GlReclassLine(kv.Key, GlStatements.B01Name(kv.Key), kv.Value, GlStatements.B01Name(kv.Value), values.GetValueOrDefault(kv.Key), r?.Amount ?? 0, r?.Note);
        }).ToList();
        var last = rows.OrderByDescending(r => r.UpdatedAt).FirstOrDefault();
        var canManage = await authz.HasPermissionAsync(Permissions.Finance.GlManage);
        return new GlReclassView(asOf, lines, last?.UpdatedAt, last?.UpdatedByName, canManage);
    }

    /// <summary>Replaces the long-term amounts of a date (0 / missing = all short-term). Presentation only: no journal entry.</summary>
    public async Task<GlReclassView> SaveReclassAsync(GlReclassInput input)
    {
        await EnsureAsync(Permissions.Finance.GlManage);
        if (input.AsOf.Year is < 2000 or > 2200) throw ValidationException.For("asOf", "Ngày không hợp lệ.");
        var lines = (input.Lines ?? []).Where(l => l.Amount != 0).ToList();
        if (lines.Count > GlStatements.LongTermOf.Count) throw ValidationException.For("lines", "Quá nhiều dòng.");
        if (lines.Select(l => l.LineCode).Distinct(StringComparer.Ordinal).Count() != lines.Count) throw ValidationException.For("lines", "Mỗi chỉ tiêu chỉ một dòng.");
        var view = await ReclassAsync(input.AsOf);
        var clean = new List<GlReclassInputLine>();
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            var row = view.Lines.FirstOrDefault(x => x.LineCode == l.LineCode)
                ?? throw ValidationException.For($"lines[{i}].lineCode", "Chỉ tiêu không phân loại dài hạn được.");
            if (l.Amount < 0 || decimal.Round(l.Amount, 0) != l.Amount || l.Amount > 999_999_999_999_999m)
                throw ValidationException.For($"lines[{i}].amount", "Số tiền là số đồng nguyên dương.");
            if (l.Amount > row.ShortTermBalance)
                throw ValidationException.For($"lines[{i}].amount",
                    $"Phần dài hạn không vượt số dư chỉ tiêu {row.LineCode} ({row.ShortTermBalance.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"))}).");
            clean.Add(new GlReclassInputLine(l.LineCode, l.Amount, Clean(l.Note, 300)));
        }
        var before = view.Lines.Where(x => x.Amount != 0).ToDictionary(x => x.LineCode, x => x.Amount);
        await db.InTransactionAsync(async () =>
        {
            await repo.LockAsync(me.CompanyId);
            await repo.ReplaceReclassAsync(me.TenantId, me.CompanyId, input.AsOf, clean, me.UserId);
            await audit.WriteAsync("RECLASS", "gl.StatementReclass", me.CompanyId, before,
                new { input.AsOf, lines = clean.ToDictionary(c => c.LineCode, c => c.Amount) });
            return 0;
        });
        return await ReclassAsync(input.AsOf);
    }

    /// <summary>B02-DN for a period; comparative = the same dates one year earlier. The closing's transfers to 911 / 421 are left out; its cost of sales and income tax are kept.</summary>
    public async Task<GlStatement> IncomeStatementAsync(DateOnly from, DateOnly to)
    {
        await EnsureAsync(Permissions.Finance.GlView);
        CheckStatementRange(from, to);
        var (pf, pt) = (from.AddYears(-1), to.AddYears(-1));
        var roles = await repo.RoleMapAsync(me.TenantId, me.CompanyId);
        var interest = roles.TryGetValue(GlRoles.InterestExpense, out var ia) ? ia.Code : null;
        var s = GlStatements.B02(from, to, pf, pt, await repo.TurnoverAsync(me.TenantId, me.CompanyId, from, to), await repo.TurnoverAsync(me.TenantId, me.CompanyId, pf, pt),
            interest);
        return await WithCompanyAsync(s);
    }

    /// <summary>
    /// B03-DN (direct method) for a period; comparative = the same dates one year earlier. Opening-balance entries are balances, not cash flows:
    /// those dated in the period are part of line 60 (tiền đầu kỳ), so 70 still equals the ledger cash at the end.
    /// </summary>
    public async Task<GlStatement> CashFlowAsync(DateOnly from, DateOnly to)
    {
        await EnsureAsync(Permissions.Finance.GlView);
        CheckStatementRange(from, to);
        var (pf, pt) = (from.AddYears(-1), to.AddYears(-1));
        var t = me.TenantId;
        var c = me.CompanyId;
        var s = GlStatements.B03(from, to, pf, pt, await repo.CashEntryLinesAsync(t, c, from, to), await repo.CashEntryLinesAsync(t, c, pf, pt),
            await repo.CashBalanceAsync(t, c, from.AddDays(-1), to), await repo.CashBalanceAsync(t, c, to),
            await repo.CashBalanceAsync(t, c, pf.AddDays(-1), pt), await repo.CashBalanceAsync(t, c, pt));
        return await WithCompanyAsync(s);
    }

    private static void CheckStatementRange(DateOnly from, DateOnly to)
    {
        if (to < from) throw ValidationException.For("to", "Đến ngày phải sau từ ngày.");
        if (to.DayNumber - from.DayNumber > 366) throw ValidationException.For("from", "Báo cáo tối đa 1 năm.");
        if (from.Year < 2001 || to.Year > 2200) throw ValidationException.For("from", "Ngày không hợp lệ.");
    }
}
