namespace Conbase.Application.Accounting;

/// <summary>Balance of one account for one partner / project (debit − credit), as of a date.</summary>
public sealed record GlUnit(long AccountId, string Code, long? PartnerId, long? ProjectId, decimal Net);

public sealed record GlCogsInput(long ProjectId, decimal Amount);

public sealed record GlClosingInput(DateOnly? From, DateOnly? To, IReadOnlyList<GlCogsInput>? Cogs, bool VatOffset = true, decimal? CitAmount = null,
    bool CarryForward = false, string? Note = null, bool Confirm = false, bool Revalue = true, string? CogsBasis = null);

/// <summary>E21: how the closing suggests a project's cost of sales.</summary>
public static class GlCogsBasis
{
    /// <summary>The whole work in progress of a project that recognised revenue in the period (default, unchanged).</summary>
    public const string Wip = "WIP";
    /// <summary>Revenue of the period (khối lượng nghiệm thu đã ghi doanh thu) × planned cost ratio (ngân sách chi phí / giá trị hợp đồng), at most the work in progress.</summary>
    public const string Ratio = "RATIO";
    public static readonly string[] All = [Wip, Ratio];

    public static decimal? Suggest(decimal revenue, decimal wip, decimal budget, decimal contractValue)
    {
        if (revenue <= 0 || wip <= 0) return 0;
        if (budget <= 0 || contractValue <= 0) return null;
        return Math.Min(wip, decimal.Round(revenue * budget / contractValue, 0, MidpointRounding.AwayFromZero));
    }
}

public sealed record GlClosingPlan(List<GlDraft> Drafts, decimal Cogs, decimal VatIn, decimal VatOut, decimal VatOffset, decimal ProfitBeforeTax,
    decimal SuggestedCit, decimal Cit, decimal NetProfit)
{
    /// <summary>Net exchange difference of the revaluation step (gain &gt; 0, loss &lt; 0).</summary>
    public decimal FxDifference { get; init; }
}

/// <summary>Revaluation of foreign-currency monetary balances: the balances, the closing-date rate of each currency and the gain / loss accounts.</summary>
public sealed record GlFxRevaluation(IReadOnlyList<GlFxUnit> Units, IReadOnlyDictionary<long, decimal> Rates, GlAccountRef Gain, GlAccountRef Loss);

/// <summary>
/// Period-end closing arithmetic (kết chuyển cuối kỳ). Pure: from the balances as of the closing date it builds, in order,
/// FX (đánh giá lại số dư ngoại tệ – V057), PROD (621/622/623/627 → 154 – V056), COGS (chi phí dở dang của dự án → giá vốn), VAT (khấu trừ thuế GTGT đầu vào với đầu ra), CIT (chi phí thuế TNDN), PL (doanh thu, chi phí → 911),
/// RESULT (911 → lợi nhuận năm nay) and, at year end on request, CARRY (lợi nhuận năm nay → lũy kế, dated the next day). Each step sees the
/// balances the steps before it left, so closing again later only closes what was posted after (bút toán phát sinh sau khi kết chuyển).
/// </summary>
public static class GlClosingRules
{
    public const string StepFx = "FX", StepProduction = "PROD", StepCogs = "COGS", StepVat = "VAT", StepCit = "CIT", StepPl = "PL", StepResult = "RESULT", StepCarry = "CARRY",
        StepWipEnd = "WIPEND";

    /// <summary>Production cost accounts (TT200-style 621/622/623/627, 631): balances there belong in 154 before closing, never in 911.</summary>
    public static readonly string[] ProductionPrefixes = ["621", "622", "623", "627", "631"];

    public static bool IsProduction(string code) => ProductionPrefixes.Any(p => code.StartsWith(p, StringComparison.Ordinal));

    /// <summary>621/622/623/627 are moved by the closing itself (to 154, or to 631 under the periodic method – E18); 631 is closed by the closing only when the
    /// company uses the periodic method and maps the PERIODIC_COST role to it.</summary>
    public static bool IsAutoProduction(string code) => IsProduction(code) && !code.StartsWith("631", StringComparison.Ordinal);

    /// <summary>Revenue, expense and income-tax accounts (classes 5–8) closed to 911.</summary>
    public static bool IsResult(string code) => code.Length > 0 && code[0] is '5' or '6' or '7' or '8' && !IsProduction(code);

    public const decimal CitRate = 0.20m;

    /// <summary>
    /// E17: where a production cost account goes when 154 is split by cost item (1541…1548): 621 → the account of the material work-in-progress role,
    /// 622 → labour, 623 → machine, 627 → other – when that role is mapped to a postable 154x account; otherwise the single work-in-progress target.
    /// </summary>
    public static GlAccountRef ProductionTarget(string code, IReadOnlyDictionary<string, GlAccountRef> roles, GlAccountRef fallback)
    {
        var role = code.StartsWith("621", StringComparison.Ordinal) ? GlRoles.WipMaterial
            : code.StartsWith("622", StringComparison.Ordinal) ? GlRoles.WipLabor
            : code.StartsWith("623", StringComparison.Ordinal) ? GlRoles.WipMachine
            : code.StartsWith("627", StringComparison.Ordinal) ? GlRoles.WipOther : null;
        return role is not null && roles.TryGetValue(role, out var a) && a.IsPostable && a.IsActive && a.Code.StartsWith("154", StringComparison.Ordinal)
            ? a : fallback;
    }

    public static GlClosingPlan Build(DateOnly to, string sourceNo, IReadOnlyList<GlUnit> units, IReadOnlyDictionary<string, GlAccountRef> roles,
        IReadOnlySet<long> wipAccountIds, IReadOnlyList<GlCogsInput> cogs, bool vatOffset, decimal? citAmount, bool carryForward, GlAccountRef? wipTarget = null,
        GlFxRevaluation? fx = null, GlAccountRef? periodic = null, string? yearLabel = null)
    {
        var bal = new Dictionary<(long Acc, string Code, long? Partner, long? Project), decimal>();
        foreach (var u in units) bal[(u.AccountId, u.Code, u.PartnerId, u.ProjectId)] = bal.GetValueOrDefault((u.AccountId, u.Code, u.PartnerId, u.ProjectId)) + u.Net;
        var drafts = new List<GlDraft>();

        void Post(string step, DateOnly date, string description, List<GlDraftLine> lines)
        {
            lines = lines.Where(l => l.Debit != 0 || l.Credit != 0).ToList();
            if (lines.Count == 0) return;
            if (lines.Sum(l => l.Debit) != lines.Sum(l => l.Credit)) throw new InvalidOperationException($"Closing step {step} does not balance.");
            foreach (var l in lines)
            {
                var k = (l.AccountId, l.AccountCode, l.PartnerId, l.ProjectId);
                bal[k] = bal.GetValueOrDefault(k) + l.Debit - l.Credit;
            }
            drafts.Add(new GlDraft(GlSource.Closing, 0, step, date, sourceNo, description, GlKind.Closing, null,
                lines.OrderByDescending(l => l.Debit > 0).ToList()));
        }

        static GlDraftLine Dr(GlAccountRef a, decimal v, long? partner = null, long? project = null, string? d = null) =>
            new(a.Id, a.Code, v, 0, partner, project, null, d);
        static GlDraftLine Cr(GlAccountRef a, decimal v, long? partner = null, long? project = null, string? d = null) =>
            new(a.Id, a.Code, 0, v, partner, project, null, d);
        static GlDraftLine Reverse((long Acc, string Code, long? Partner, long? Project) k, decimal net, string? d) =>
            new(k.Acc, k.Code, net < 0 ? -net : 0, net > 0 ? net : 0, k.Partner, k.Project, null, d);

        // ---- 0a. revaluation of foreign-currency cash, receivables, payables, loans at the closing-date rate (đánh giá lại khoản mục tiền tệ có gốc ngoại tệ).
        // The balance's carrying amount moves to original amount × rate; the net difference is a financial income (gain) or expense (loss). The lines keep
        // the currency (original amount 0), so the next revaluation starts from the revalued amount; a fully settled balance (original amount 0) clears its
        // remaining VND – the realised difference of the period.
        var fxNet = 0m;
        if (fx is not null)
        {
            var lines = new List<GlDraftLine>();
            foreach (var u in fx.Units.OrderBy(u => u.Code, StringComparer.Ordinal).ThenBy(u => u.CurrencyId).ThenBy(u => u.PartnerId).ThenBy(u => u.BankAccountId))
            {
                if (!fx.Rates.TryGetValue(u.CurrencyId, out var rate)) continue;
                var diff = GlFxRates.Difference(u, rate);
                if (diff == 0) continue;
                var note = $"Đánh giá lại {u.FxNet:N2} theo tỷ giá {rate:N2}";
                lines.Add(new GlDraftLine(u.AccountId, u.Code, diff > 0 ? diff : 0, diff < 0 ? -diff : 0, u.PartnerId, null, u.BankAccountId, note, u.CurrencyId, 0));
                fxNet += diff;
            }
            if (fxNet > 0) lines.Add(Cr(fx.Gain, fxNet, d: "Lãi chênh lệch tỷ giá"));
            else if (fxNet < 0) lines.Add(Dr(fx.Loss, -fxNet, d: "Lỗ chênh lệch tỷ giá"));
            if (lines.Count > 0)
                Post(StepFx, to, "Đánh giá lại số dư có gốc ngoại tệ cuối kỳ (chênh lệch tỷ giá)", lines);
        }

        // ---- 0'. E18 periodic inventory method (kiểm kê định kỳ): opening work in progress (154x) and 621/622/623/627 → 631 of the same project /
        // partner; the cost of sales then comes out of 631 and what is left in 631 goes back to 154 as the closing work in progress (step WIPEND).
        if (periodic is not null && wipTarget is not null)
        {
            var moved = bal.Where(b => b.Value != 0 && b.Key.Acc != periodic.Id
                                       && (IsAutoProduction(b.Key.Code) || (wipAccountIds.Contains(b.Key.Acc) && b.Key.Code.StartsWith("154", StringComparison.Ordinal))))
                .OrderBy(b => b.Key.Code, StringComparer.Ordinal).ThenBy(b => b.Key.Project).ThenBy(b => b.Key.Partner).ToList();
            if (moved.Count > 0)
            {
                var lines = new List<GlDraftLine>();
                foreach (var b in moved)
                {
                    lines.Add(Reverse(b.Key, b.Value, $"Kết chuyển {b.Key.Code}"));
                    lines.Add(b.Value > 0 ? Dr(periodic, b.Value, b.Key.Partner, b.Key.Project, $"Từ {b.Key.Code}")
                        : Cr(periodic, -b.Value, b.Key.Partner, b.Key.Project, $"Từ {b.Key.Code}"));
                }
                Post(StepProduction, to, $"Kết chuyển chi phí dở dang đầu kỳ và chi phí sản xuất (621, 622, 623, 627) sang giá thành sản xuất ({periodic.Code})", lines);
            }
        }
        // ---- 0. production cost accounts 621/622/623/627 → 154 of the same project / partner (kết chuyển chi phí sản xuất)
        else if (wipTarget is not null)
        {
            var prod = bal.Where(b => IsAutoProduction(b.Key.Code) && b.Key.Acc != wipTarget.Id && b.Value != 0)
                .OrderBy(b => b.Key.Code, StringComparer.Ordinal).ThenBy(b => b.Key.Project).ThenBy(b => b.Key.Partner).ToList();
            if (prod.Count > 0)
            {
                var lines = new List<GlDraftLine>();
                foreach (var b in prod)
                {
                    var target = ProductionTarget(b.Key.Code, roles, wipTarget);
                    lines.Add(Reverse(b.Key, b.Value, $"Kết chuyển {b.Key.Code}"));
                    lines.Add(b.Value > 0 ? Dr(target, b.Value, b.Key.Partner, b.Key.Project, $"Từ {b.Key.Code}") : Cr(target, -b.Value, b.Key.Partner, b.Key.Project, $"Từ {b.Key.Code}"));
                }
                Post(StepProduction, to, "Kết chuyển chi phí sản xuất (621, 622, 623, 627) sang chi phí sản xuất kinh doanh dở dang", lines);
            }
        }

        // ---- 1. project cost → cost of sales, spread over the project's work-in-progress balances
        var cogsTotal = 0m;
        if (cogs.Count > 0)
        {
            var lines = new List<GlDraftLine>();
            foreach (var c in cogs)
            {
                var wip = bal.Where(b => wipAccountIds.Contains(b.Key.Acc) && b.Key.Project == c.ProjectId && b.Value > 0).OrderByDescending(b => b.Value).ToList();
                var available = wip.Sum(b => b.Value);
                if (c.Amount > available) throw new ClosingAmountException(c.ProjectId, available);
                var shares = Spread(c.Amount, wip.Select(b => b.Value).ToList());
                lines.Add(Dr(roles[GlRoles.Cogs], c.Amount, null, c.ProjectId, "Giá vốn công trình"));
                for (var i = 0; i < wip.Count; i++)
                    if (shares[i] > 0) lines.Add(new GlDraftLine(wip[i].Key.Acc, wip[i].Key.Code, 0, shares[i], wip[i].Key.Partner, c.ProjectId, null, "Kết chuyển chi phí dở dang"));
                cogsTotal += c.Amount;
            }
            Post(StepCogs, to, "Kết chuyển chi phí sản xuất kinh doanh dở dang sang giá vốn", lines);
        }

        // ---- 1'. periodic method: what is left in 631 is the closing work in progress → 154 (chi phí dở dang cuối kỳ)
        if (periodic is not null && wipTarget is not null)
        {
            var left = bal.Where(b => b.Key.Acc == periodic.Id && b.Value != 0).OrderBy(b => b.Key.Project).ThenBy(b => b.Key.Partner).ToList();
            if (left.Count > 0)
            {
                var lines = new List<GlDraftLine>();
                foreach (var b in left)
                {
                    lines.Add(Reverse(b.Key, b.Value, "Chi phí dở dang cuối kỳ"));
                    lines.Add(b.Value > 0 ? Dr(wipTarget, b.Value, b.Key.Partner, b.Key.Project, $"Từ {periodic.Code}")
                        : Cr(wipTarget, -b.Value, b.Key.Partner, b.Key.Project, $"Từ {periodic.Code}"));
                }
                Post(StepWipEnd, to, $"Kết chuyển chi phí sản xuất kinh doanh dở dang cuối kỳ ({periodic.Code} → {wipTarget.Code})", lines);
            }
        }

        // ---- 2. input VAT against output VAT
        decimal Sum(Func<(long Acc, string Code, long? Partner, long? Project), bool> f) => bal.Where(b => f(b.Key)).Sum(b => b.Value);
        var vatIn = roles.TryGetValue(GlRoles.VatIn, out var vin) ? Sum(k => k.Acc == vin.Id) : 0;
        var vatOut = roles.TryGetValue(GlRoles.VatOut, out var vout) ? -Sum(k => k.Acc == vout.Id) : 0;
        var offset = vatOffset ? Math.Max(0, Math.Min(vatIn, vatOut)) : 0;
        if (offset > 0) Post(StepVat, to, "Khấu trừ thuế GTGT đầu vào với thuế GTGT đầu ra", [Dr(vout!, offset), Cr(vin!, offset)]);

        // ---- 3. corporate income tax of the period (amount decided by the accountant; suggestion = 20 % of a positive profit before tax)
        var profitBeforeTax = -Sum(k => IsResult(k.Code) && !k.Code.StartsWith("821", StringComparison.Ordinal));
        var suggested = profitBeforeTax > 0 ? decimal.Round(profitBeforeTax * CitRate, 0, MidpointRounding.AwayFromZero) : 0;
        var cit = citAmount ?? suggested; // null = take the suggestion; 0 = no tax entry
        if (cit > 0) Post(StepCit, to, "Chi phí thuế thu nhập doanh nghiệp hiện hành", [Dr(roles[GlRoles.CitExpense], cit), Cr(roles[GlRoles.CitPayable], cit)]);

        // ---- 4. revenue, expenses and tax → 911 (each partner / project balance closed on its own)
        var pl = roles[GlRoles.PlResult];
        var open = bal.Where(b => IsResult(b.Key.Code) && b.Value != 0).OrderBy(b => b.Key.Code, StringComparer.Ordinal).ToList();
        if (open.Count > 0)
        {
            var lines = open.Select(b => Reverse(b.Key, b.Value, null)).ToList();
            var expenses = open.Where(b => b.Value > 0).Sum(b => b.Value);
            var revenue = -open.Where(b => b.Value < 0).Sum(b => b.Value);
            lines.Add(Dr(pl, expenses, d: "Kết chuyển chi phí"));
            lines.Add(Cr(pl, revenue, d: "Kết chuyển doanh thu, thu nhập"));
            Post(StepPl, to, "Kết chuyển doanh thu, thu nhập, chi phí xác định kết quả kinh doanh", lines);
        }

        // ---- 5. the result → profit after tax of the year
        var current = roles[GlRoles.RetainedCurrent];
        var result = bal.Where(b => b.Key.Code.StartsWith('9') && b.Value != 0).ToList();
        var net911 = result.Sum(b => b.Value); // credit (< 0) = profit
        if (result.Count > 0)
        {
            var lines = result.Select(b => Reverse(b.Key, b.Value, null)).ToList();
            lines.Add(net911 < 0 ? Cr(current, -net911) : Dr(current, net911));
            Post(StepResult, to, net911 <= 0 ? "Kết chuyển lãi" : "Kết chuyển lỗ", lines);
        }

        // ---- 6. year end: this year's profit → accumulated, on the first day of the next year
        if (carryForward)
        {
            var prior = roles[GlRoles.RetainedPrior];
            var cur = bal.Where(b => b.Key.Acc == current.Id && b.Value != 0).ToList();
            var net = cur.Sum(b => b.Value);
            if (cur.Count > 0)
            {
                var lines = cur.Select(b => Reverse(b.Key, b.Value, null)).ToList();
                lines.Add(net < 0 ? Cr(prior, -net) : Dr(prior, net));
                Post(StepCarry, to.AddDays(1), $"Kết chuyển lợi nhuận sau thuế năm {yearLabel ?? to.Year.ToString()} sang lũy kế", lines);
            }
        }

        return new GlClosingPlan(drafts, cogsTotal, vatIn, vatOut, offset, profitBeforeTax, suggested, cit, -net911) { FxDifference = fxNet };
    }

    /// <summary>Splits a whole-VND amount over weights (largest remainder), never more than each weight.</summary>
    public static decimal[] Spread(decimal amount, IReadOnlyList<decimal> weights)
    {
        var total = weights.Sum();
        var shares = new decimal[weights.Count];
        if (total <= 0 || amount <= 0) return shares;
        var rem = new List<(int I, decimal Frac)>();
        for (var i = 0; i < weights.Count; i++)
        {
            var exact = amount * weights[i] / total;
            shares[i] = Math.Min(Math.Floor(exact), weights[i]);
            rem.Add((i, exact - shares[i]));
        }
        var left = amount - shares.Sum();
        foreach (var (i, _) in rem.OrderByDescending(r => r.Frac).ThenByDescending(r => weights[r.I]))
        {
            if (left <= 0) break;
            if (shares[i] + 1 > weights[i]) continue;
            shares[i] += 1;
            left -= 1;
        }
        // Weights with fractions of a dong (a 154 balance of …603,5): whole-dong steps may not reach the amount; the rest goes to the room left
        // under each weight, so the credit lines always add up to the amount (amount ≤ total weights is the caller's check).
        for (var i = 0; i < weights.Count && left > 0; i++)
        {
            var take = Math.Min(left, weights[i] - shares[i]);
            if (take <= 0) continue;
            shares[i] += take;
            left -= take;
        }
        return shares;
    }
}

/// <summary>The amount asked for a project is more than its work-in-progress balance.</summary>
public sealed class ClosingAmountException(long projectId, decimal available) : Exception
{
    public long ProjectId { get; } = projectId;
    public decimal Available { get; } = available;
}
