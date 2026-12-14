namespace Conbase.Application.Bim;

// ====================================================================== S5 – pure 4D / 5D / quantity rules (unit tested, no I/O)

/// <summary>
/// 4D: status of a WBS item at a date from its planned dates and its VERIFIED field progress (cumulative % of the latest verified entry on or before the
/// date). Geometry never counts as progress: an element with no confirmed field data is at most "đến kỳ thi công – chưa có xác nhận".
/// </summary>
public static class FourDEngine
{
    /// <summary>Allowed lag of actual behind plan (percentage points) before an item counts as delayed.</summary>
    public const decimal Tolerance = 5m;

    public sealed record WbsState(long Id, DateOnly? PlannedStart, DateOnly? PlannedEnd, DateOnly? ActualStart, DateOnly? ActualEnd, decimal PlannedPct,
        decimal ActualPct, int VerifiedEntries, string Status);

    public static decimal PlannedPct(DateOnly? start, DateOnly? end, DateOnly date)
    {
        if (start is null || end is null) return 0;
        if (date < start) return 0;
        if (date >= end) return 100;
        var total = end.Value.DayNumber - start.Value.DayNumber + 1;
        var done = date.DayNumber - start.Value.DayNumber + 1;
        return Math.Round(100m * done / total, 2);
    }

    public static string Status(DateOnly? plannedStart, DateOnly? plannedEnd, decimal plannedPct, decimal actualPct, DateOnly date)
    {
        if (actualPct >= 100) return BimValues.Completed;
        if (plannedStart is null || plannedEnd is null) return actualPct > 0 ? BimValues.InProgress : BimValues.NoSchedule;
        if (date > plannedEnd) return BimValues.Delayed;
        if (actualPct > 0) return actualPct + Tolerance < plannedPct ? BimValues.Delayed : BimValues.InProgress;
        if (date < plannedStart) return BimValues.NotStarted;
        return plannedPct <= Tolerance ? BimValues.PlannedActive : BimValues.Delayed;
    }

    /// <summary>
    /// States of all WBS items at <paramref name="date"/>. A leaf uses its own verified entries; a parent with no entries of its own aggregates its children
    /// (weighted by WBS weight when set, else equally) and spans their dates when it has none.
    /// </summary>
    public static IReadOnlyDictionary<long, WbsState> States(IReadOnlyList<WbsScheduleRow> wbs, IReadOnlyList<VerifiedProgressRow> verified, DateOnly date,
        IReadOnlyDictionary<long, decimal>? weights = null)
    {
        var entries = verified.Where(v => v.EntryDate <= date).GroupBy(v => v.WbsItemId)
            .ToDictionary(g => g.Key, g => g.OrderBy(v => v.EntryDate).ToList());
        var children = wbs.Where(w => w.ParentId is not null).GroupBy(w => w.ParentId!.Value).ToDictionary(g => g.Key, g => g.Select(w => w.Id).ToList());
        var byId = wbs.ToDictionary(w => w.Id);
        var result = new Dictionary<long, WbsState>();

        WbsState Compute(long id, int depth)
        {
            if (result.TryGetValue(id, out var done)) return done;
            var w = byId[id];
            decimal actual;
            DateOnly? actualStart = null, actualEnd = null;
            var count = 0;
            DateOnly? ps = w.PlannedStart, pe = w.PlannedEnd;
            if (entries.TryGetValue(id, out var list) && list.Count > 0)
            {
                actual = Math.Min(100, list[^1].ProgressPercent);
                count = list.Count;
                actualStart = list.FirstOrDefault(e => e.ProgressPercent > 0)?.EntryDate;
                actualEnd = list.FirstOrDefault(e => e.ProgressPercent >= 100)?.EntryDate;
            }
            else if (children.TryGetValue(id, out var kids) && depth < 32)
            {
                var states = kids.Select(k => (State: Compute(k, depth + 1), Weight: weights is not null && weights.TryGetValue(k, out var wt) ? wt : 0m)).ToList();
                var totalWeight = states.Sum(s => s.Weight);
                actual = totalWeight > 0
                    ? Math.Round(states.Sum(s => s.State.ActualPct * s.Weight) / totalWeight, 2)
                    : Math.Round(states.Average(s => s.State.ActualPct), 2);
                count = states.Sum(s => s.State.VerifiedEntries);
                actualStart = states.Where(s => s.State.ActualStart is not null).Select(s => s.State.ActualStart).Min();
                actualEnd = actual >= 100 ? states.Select(s => s.State.ActualEnd).Max() : null;
                ps ??= states.Select(s => s.State.PlannedStart).Where(d => d is not null).Min();
                pe ??= states.Select(s => s.State.PlannedEnd).Where(d => d is not null).Max();
            }
            else actual = 0;
            var planned = PlannedPct(ps, pe, date);
            var st = new WbsState(id, ps, pe, actualStart, actualEnd, planned, actual, count, Status(ps, pe, planned, actual, date));
            result[id] = st;
            return st;
        }

        foreach (var w in wbs) Compute(w.Id, 0);
        return result;
    }

    private static readonly string[] Priority = [BimValues.Delayed, BimValues.InProgress, BimValues.PlannedActive, BimValues.NotStarted, BimValues.NoSchedule];

    /// <summary>Status of an element linked to several WBS items: completed only when all are; otherwise the most urgent of the others, and an element
    /// whose work is partly completed is in progress.</summary>
    public static string ElementStatus(IReadOnlyCollection<string> wbsStatuses)
    {
        if (wbsStatuses.Count == 0) return BimValues.Unmapped;
        if (wbsStatuses.All(s => s == BimValues.Completed)) return BimValues.Completed;
        if (wbsStatuses.Contains(BimValues.Delayed)) return BimValues.Delayed;
        if (wbsStatuses.Contains(BimValues.Completed) || wbsStatuses.Contains(BimValues.InProgress)) return BimValues.InProgress;
        return Priority.First(wbsStatuses.Contains);
    }

    // ---------------------------------------------------------------- critical path (CPM on prj.WbsDependency)
    public sealed record CpmTask(long Id, int EarlyStart, int EarlyFinish, int LateStart, int LateFinish, int TotalFloat, bool Critical);
    public sealed record CpmResult(IReadOnlyDictionary<long, CpmTask> Tasks, IReadOnlyList<long> CriticalPath, DateOnly? Start, DateOnly? Finish, string? Message);

    /// <summary>
    /// Critical path over the items that have planned dates. Each item starts no earlier than its planned start and respects its predecessors
    /// (FS, SS, FF, SF with lag in days); total float = late start − early start; critical = float ≤ 0. A cycle is reported, never "solved".
    /// </summary>
    public static CpmResult CriticalPath(IReadOnlyList<WbsScheduleRow> items, IReadOnlyList<DependencyRow> deps)
    {
        var dated = items.Where(i => i.PlannedStart is not null && i.PlannedEnd is not null && i.PlannedEnd >= i.PlannedStart).ToDictionary(i => i.Id);
        if (dated.Count == 0) return new CpmResult(new Dictionary<long, CpmTask>(), [], null, null, "Chưa có hạng mục nào có ngày bắt đầu và kết thúc kế hoạch.");
        var origin = dated.Values.Min(i => i.PlannedStart!.Value);
        int Off(DateOnly d) => d.DayNumber - origin.DayNumber;
        var dur = dated.ToDictionary(kv => kv.Key, kv => kv.Value.PlannedEnd!.Value.DayNumber - kv.Value.PlannedStart!.Value.DayNumber + 1);
        var edges = deps.Where(d => dated.ContainsKey(d.PredecessorId) && dated.ContainsKey(d.SuccessorId) && d.PredecessorId != d.SuccessorId).ToList();
        var skipped = deps.Count - edges.Count;

        // topological order (Kahn); a cycle leaves nodes unvisited
        var indeg = dated.Keys.ToDictionary(k => k, _ => 0);
        foreach (var e in edges) indeg[e.SuccessorId]++;
        var queue = new Queue<long>(indeg.Where(kv => kv.Value == 0).Select(kv => kv.Key).OrderBy(k => dated[k].PlannedStart));
        var order = new List<long>();
        var outs = edges.GroupBy(e => e.PredecessorId).ToDictionary(g => g.Key, g => g.ToList());
        var ins = edges.GroupBy(e => e.SuccessorId).ToDictionary(g => g.Key, g => g.ToList());
        while (queue.Count > 0)
        {
            var n = queue.Dequeue();
            order.Add(n);
            if (outs.TryGetValue(n, out var list))
                foreach (var e in list)
                    if (--indeg[e.SuccessorId] == 0) queue.Enqueue(e.SuccessorId);
        }
        if (order.Count < dated.Count)
        {
            var codes = dated.Keys.Except(order).Select(k => dated[k].WbsCode).OrderBy(c => c).Take(5);
            return new CpmResult(new Dictionary<long, CpmTask>(), [], origin, dated.Values.Max(i => i.PlannedEnd),
                $"Quan hệ phụ thuộc bị vòng lặp ({string.Join(", ", codes)}) – không tính được đường găng. Hãy sửa quan hệ phụ thuộc.");
        }

        var es = new Dictionary<long, int>();
        foreach (var n in order)
        {
            var start = Off(dated[n].PlannedStart!.Value);
            if (ins.TryGetValue(n, out var preds))
                foreach (var e in preds)
                {
                    var p = e.PredecessorId;
                    var c = e.DependencyType switch
                    {
                        "SS" => es[p] + e.LagDays,
                        "FF" => es[p] + dur[p] + e.LagDays - dur[n],
                        "SF" => es[p] + e.LagDays - dur[n],
                        _ => es[p] + dur[p] + e.LagDays, // FS
                    };
                    start = Math.Max(start, c);
                }
            es[n] = start;
        }
        var finish = order.Max(n => es[n] + dur[n]);
        var lf = new Dictionary<long, int>();
        for (var k = order.Count - 1; k >= 0; k--)
        {
            var n = order[k];
            var late = finish;
            if (outs.TryGetValue(n, out var succs))
                foreach (var e in succs)
                {
                    var s = e.SuccessorId;
                    var ls = lf[s] - dur[s];
                    var c = e.DependencyType switch
                    {
                        "SS" => ls - e.LagDays + dur[n],
                        "FF" => lf[s] - e.LagDays,
                        "SF" => lf[s] - e.LagDays + dur[n],
                        _ => ls - e.LagDays, // FS
                    };
                    late = Math.Min(late, c);
                }
            lf[n] = late;
        }
        var tasks = order.ToDictionary(n => n, n =>
        {
            var tf = lf[n] - dur[n] - es[n];
            return new CpmTask(n, es[n], es[n] + dur[n], lf[n] - dur[n], lf[n], tf, tf <= 0);
        });
        var path = tasks.Values.Where(t => t.Critical).OrderBy(t => t.EarlyStart).ThenBy(t => t.EarlyFinish).Select(t => t.Id).ToList();
        string? msg = edges.Count == 0
            ? "Chưa khai báo quan hệ phụ thuộc giữa các hạng mục – đường găng chỉ dựa trên ngày kế hoạch (hạng mục kết thúc muộn nhất)."
            : skipped > 0 ? $"{skipped} quan hệ phụ thuộc bỏ qua vì hạng mục chưa có ngày kế hoạch." : null;
        return new CpmResult(tasks, path, origin, origin.AddDays(finish - 1), msg);
    }
}

/// <summary>
/// 5D: allocates each ERP amount ONCE across the elements it is linked to, so totals reconcile with the source and nothing is counted twice.
/// Route of an amount: direct element link (BOQ item / cost code) → elements of its WBS item → unallocated. Weights: volume when every element has one,
/// else area, else length, else equal shares.
/// </summary>
public static class FiveDEngine
{
    public sealed record Amounts(decimal Boq, decimal Budget, decimal Committed, decimal Actual, decimal Forecast);
    /// <summary>One allocated share: element (null = unallocated), the WBS through which it came (null = direct link), the amounts.</summary>
    public sealed record Share(string? GlobalId, long? ViaWbs, Amounts Value);
    public sealed record Result(IReadOnlyList<Share> Shares, string Basis);

    public static IReadOnlyDictionary<string, decimal> Weights(IReadOnlyList<string> elements, IReadOnlyDictionary<string, ElementFact> facts, out string basis)
    {
        decimal? Q(string g, Func<ElementFact, decimal?> f) => facts.TryGetValue(g, out var x) ? f(x) : null;
        foreach (var (name, f) in new (string, Func<ElementFact, decimal?>)[] { ("VOLUME", x => x.Volume), ("AREA", x => x.Area), ("LENGTH", x => x.Length) })
        {
            if (elements.All(g => Q(g, f) is > 0))
            {
                var total = elements.Sum(g => Q(g, f)!.Value);
                basis = name;
                return elements.ToDictionary(g => g, g => Q(g, f)!.Value / total);
            }
        }
        basis = "EQUAL";
        return elements.ToDictionary(g => g, _ => 1m / elements.Count);
    }

    public sealed record Inputs(IReadOnlyList<ElementFact> Facts, IReadOnlyList<MappingLink> Links, IReadOnlyList<BoqLineRow> Boq, long? FallbackBoqId,
        IReadOnlyList<BudgetLineRow> Budget, IReadOnlyList<LedgerSumRow> Ledger);

    public static Result Allocate(Inputs i)
    {
        var facts = i.Facts.ToDictionary(f => f.GlobalId, StringComparer.Ordinal);
        // only links to elements present in the version count
        ILookup<long, string> Linked(string type) => i.Links.Where(l => l.TargetType == type && facts.ContainsKey(l.GlobalId))
            .ToLookup(l => l.TargetId, l => l.GlobalId);
        var byBoq = Linked("BOQ_ITEM");
        var byWbs = Linked("WBS");
        var byCostCode = Linked("COST_CODE");
        var shares = new List<Share>();
        var bases = new HashSet<string>();

        void Spread(IEnumerable<string> elementSet, long? via, Amounts a)
        {
            var list = elementSet.Distinct(StringComparer.Ordinal).ToList();
            if (list.Count == 0) { shares.Add(new Share(null, via, a)); return; }
            var w = Weights(list, facts, out var basis);
            bases.Add(basis);
            foreach (var g in list)
                shares.Add(new Share(g, via, new Amounts(a.Boq * w[g], a.Budget * w[g], a.Committed * w[g], a.Actual * w[g], a.Forecast * w[g])));
        }

        foreach (var b in i.Boq)
        {
            if (b.Amount == 0) continue;
            var a = new Amounts(b.Amount, 0, 0, 0, 0);
            if (byBoq[b.Id].Any()) Spread(byBoq[b.Id], null, a);
            else if (b.BoqId != i.FallbackBoqId) continue; // a BOQ other than the reference one counts only where it is linked directly
            else if (b.WbsItemId is { } w && byWbs[w].Any()) Spread(byWbs[w], w, a);
            else shares.Add(new Share(null, null, a));
        }
        foreach (var b in i.Budget)
        {
            var a = new Amounts(0, b.Amount, 0, 0, 0);
            if (b.WbsItemId is { } w && byWbs[w].Any()) Spread(byWbs[w], w, a);
            else if (byCostCode[b.CostCodeId].Any()) Spread(byCostCode[b.CostCodeId], null, a);
            else shares.Add(new Share(null, b.WbsItemId, a));
        }
        // ledger: committed and incurred per (WBS, cost code) bucket; forecast = max(committed, incurred) – the S1 EAC method without ETC
        foreach (var bucket in i.Ledger.GroupBy(l => (l.WbsItemId, l.CostCodeId)))
        {
            var committed = bucket.Where(l => l.Stage == "COMMITTED").Sum(l => l.Amount);
            var actual = bucket.Where(l => l.Stage == "INCURRED").Sum(l => l.Amount);
            var a = new Amounts(0, 0, committed, actual, Math.Max(committed, actual));
            if (a.Committed == 0 && a.Actual == 0) continue;
            var (wbs, cc) = bucket.Key;
            if (wbs is { } w && byWbs[w].Any()) Spread(byWbs[w], w, a);
            else if (cc is { } c && byCostCode[c].Any()) Spread(byCostCode[c], null, a);
            else shares.Add(new Share(null, wbs, a));
        }
        var basisText = bases.Count == 0 ? "NONE" : string.Join("+", bases.OrderBy(b => b));
        return new Result(shares, basisText);
    }

    public static Amounts Sum(IEnumerable<Share> shares)
    {
        decimal b = 0, bu = 0, c = 0, a = 0, f = 0;
        foreach (var s in shares) { b += s.Value.Boq; bu += s.Value.Budget; c += s.Value.Committed; a += s.Value.Actual; f += s.Value.Forecast; }
        return new Amounts(Math.Round(b, 2), Math.Round(bu, 2), Math.Round(c, 2), Math.Round(a, 2), Math.Round(f, 2));
    }
}

/// <summary>Model quantity vs BOQ quantity for BOQ items linked to elements. The model is a reference: a difference is a question for the QS, never a
/// certified quantity.</summary>
public static class QuantityRules
{
    public const decimal TolerancePct = 5m;

    /// <summary>Which element quantity a BOQ unit corresponds to, and the factor from the model unit (m, m², m³, kg) to the BOQ unit.</summary>
    public static (string Basis, decimal Factor) BasisOf(string? uom)
    {
        var u = (uom ?? "").Trim().ToUpperInvariant().Replace(" ", "").Replace("³", "3").Replace("²", "2").Replace(".", "");
        return u switch
        {
            "M3" or "MKHOI" or "M3BT" => ("VOLUME", 1m),
            "M2" or "MVUONG" => ("AREA", 1m),
            "M" or "MD" or "MDAI" => ("LENGTH", 1m),
            "KG" => ("WEIGHT", 1m),
            "TAN" or "TẤN" or "T" or "TON" => ("WEIGHT", 0.001m),
            "CAI" or "CÁI" or "CHIEC" or "CHIẾC" or "BO" or "BỘ" or "CK" or "CAUKIEN" or "CẤUKIỆN" or "COC" or "CỌC" or "PCS" or "EA" => ("COUNT", 1m),
            _ => ("UNKNOWN", 1m),
        };
    }

    public static (decimal? ModelQty, string Basis, int Missing) ModelQuantity(string? uom, IReadOnlyList<ElementFact> elements)
    {
        var (basis, factor) = BasisOf(uom);
        if (basis == "UNKNOWN") return (null, basis, 0);
        if (basis == "COUNT") return (elements.Count, basis, 0);
        decimal? Pick(ElementFact e) => basis switch { "VOLUME" => e.Volume, "AREA" => e.Area, "LENGTH" => e.Length, _ => e.Weight };
        var missing = elements.Count(e => Pick(e) is null);
        if (missing == elements.Count) return (null, basis, missing);
        return (Math.Round(elements.Sum(e => Pick(e) ?? 0) * factor, 4), basis, missing);
    }

    public static (decimal? DiffPct, string Flag) Compare(decimal boqQty, decimal? modelQty, string basis, int missing)
    {
        if (basis == "UNKNOWN") return (null, "UNKNOWN_UNIT");
        if (modelQty is null) return (null, "NO_MODEL_QUANTITY");
        if (boqQty == 0) return (null, "NO_BOQ_QUANTITY");
        var diff = Math.Round((modelQty.Value - boqQty) / boqQty * 100m, 2);
        if (missing > 0) return (diff, "PARTIAL");
        return (diff, Math.Abs(diff) <= TolerancePct ? "OK" : diff > 0 ? "MODEL_MORE" : "MODEL_LESS");
    }
}
