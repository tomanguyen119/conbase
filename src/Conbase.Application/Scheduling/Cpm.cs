namespace Conbase.Application.Scheduling;

// Đợt 6 – D6-05 (docs/conbase-audit/06_PROJECT_RESOURCES.md §3.5): one critical path method for both dependency systems – the Gantt of tasks
// (prj.TaskDependency) and the WBS 4D / BIM view (prj.WbsDependency). The data of both systems is unchanged; each keeps its own rows and adapter.
// Durations, lags and float are counted in WORKING days of the company working calendar (V092, WorkCalendar) instead of calendar days. With a
// calendar where every day is a working day the results are exactly the former calendar-day results (unit tests compare both on random plans).

/// <summary>
/// A day axis that only counts working days. <see cref="Index"/>(d) = <c>anchor.DayNumber</c> + the number of working days in [anchor, d) (negative
/// direction before the anchor), so a working day and the next non-working days share the index of the following working day ("snap forward"), and
/// with every day working the index is simply <c>d.DayNumber</c>. <see cref="DateAt"/> is the working day of an index.
/// </summary>
public sealed class WorkingDayAxis
{
    private const int MaxSearch = 3700; // ~10 years of calendar days without one working day: the calendar is treated as "every day"
    private readonly Func<DateOnly, bool> isWorking;
    private readonly DateOnly anchor;
    private readonly bool allDays;
    // working days from the anchor forward (index anchor.DayNumber + k) and backward (index anchor.DayNumber - 1 - k)
    private readonly List<DateOnly> forward = [], backward = [];
    private DateOnly forwardScanned, backwardScanned;

    private WorkingDayAxis(Func<DateOnly, bool> isWorking, DateOnly anchor, bool allDays)
    {
        this.isWorking = isWorking;
        this.anchor = anchor;
        this.allDays = allDays;
        forwardScanned = anchor.AddDays(-1);
        backwardScanned = anchor;
    }

    /// <summary>Every day is a working day: the former calendar-day scheduling.</summary>
    public static readonly WorkingDayAxis AllDays = new(_ => true, new DateOnly(2000, 1, 1), true);

    /// <summary>An axis on a working calendar (anchored at <paramref name="anchor"/>, usually the earliest date of the plan).</summary>
    public static WorkingDayAxis Of(Func<DateOnly, bool> isWorking, DateOnly anchor)
    {
        // a calendar with no working day at all cannot schedule anything: fall back to calendar days rather than looping
        for (var d = anchor; d < anchor.AddDays(MaxSearch); d = d.AddDays(1)) if (isWorking(d)) return new(isWorking, anchor, false);
        return AllDays;
    }

    public bool IsAllDays => allDays;

    private void ExtendForward(int count)
    {
        var limit = 0;
        while (forward.Count < count && limit++ < count * 7 + MaxSearch)
        {
            forwardScanned = forwardScanned.AddDays(1);
            if (isWorking(forwardScanned)) forward.Add(forwardScanned);
        }
        if (forward.Count < count) throw new InvalidOperationException("Lịch làm việc không đủ ngày làm việc để tính đường găng.");
    }

    private void ExtendBackward(int count)
    {
        var limit = 0;
        while (backward.Count < count && limit++ < count * 7 + MaxSearch)
        {
            backwardScanned = backwardScanned.AddDays(-1);
            if (isWorking(backwardScanned)) backward.Add(backwardScanned);
        }
        if (backward.Count < count) throw new InvalidOperationException("Lịch làm việc không đủ ngày làm việc để tính đường găng.");
    }

    /// <summary>Working-day index of a date (a non-working date takes the index of the next working day).</summary>
    public int Index(DateOnly d)
    {
        if (allDays) return d.DayNumber;
        if (d >= anchor)
        {
            // number of forward working days strictly before d
            while (forwardScanned < d.AddDays(-1)) { forwardScanned = forwardScanned.AddDays(1); if (isWorking(forwardScanned)) forward.Add(forwardScanned); }
            var n = forward.BinarySearch(d);
            return anchor.DayNumber + (n >= 0 ? n : ~n);
        }
        while (backwardScanned > d) { backwardScanned = backwardScanned.AddDays(-1); if (isWorking(backwardScanned)) backward.Add(backwardScanned); }
        // backward is in descending order: count those ≥ d
        var count = 0;
        foreach (var b in backward) { if (b >= d) count++; else break; }
        return anchor.DayNumber - count;
    }

    /// <summary>The working day of an index.</summary>
    public DateOnly DateAt(int index)
    {
        if (allDays) return DateOnly.FromDayNumber(index);
        var k = index - anchor.DayNumber;
        if (k >= 0) { ExtendForward(k + 1); return forward[k]; }
        ExtendBackward(-k);
        return backward[-k - 1];
    }
}

/// <summary>
/// Critical path method on an end-exclusive axis: a task occupies [S, E) (E − S = its duration in axis days; a milestone or a task without a working day
/// is the point S = E). Links: FS S(succ) ≥ E(pred) + lag · SS S(succ) ≥ S(pred) + lag · FF E(succ) ≥ E(pred) + lag · SF E(succ) ≥ S(pred) + lag.
/// Early dates start no earlier than each task's own start (start-no-earlier-than); late dates run back from the latest early finish; total float =
/// late start − early start; critical = float ≤ 0. A loop is reported (the ids left over), never "solved".
/// </summary>
public static class CpmEngine
{
    public sealed record Node(long Id, int Start, int End)
    {
        public int Duration => End - Start;
    }

    public sealed record Link(long Pred, long Succ, string Type, int Lag);

    public sealed record Times(int Es, int Ef, int Ls, int Lf)
    {
        public int Float => Ls - Es;
    }

    /// <param name="Times">Empty when there is a loop.</param>
    /// <param name="Order">Topological order of the nodes (empty when there is a loop).</param>
    /// <param name="Cycle">Nodes left over by the topological sort (part of, or behind, a loop); empty when there is none.</param>
    public sealed record Result(IReadOnlyDictionary<long, Times> Times, IReadOnlyList<long> Order, IReadOnlyList<long> Cycle, int? Finish);

    /// <summary>Lowest start a successor of duration <paramref name="succDur"/> may have for one link from a predecessor at [predStart, predEnd).</summary>
    public static int MinStart(string type, int lag, int predStart, int predEnd, int succDur) => type switch
    {
        "SS" => predStart + lag,
        "FF" => predEnd + lag - succDur,
        "SF" => predStart + lag - succDur,
        _ => predEnd + lag,
    };

    /// <summary>Latest finish a predecessor of duration <paramref name="predDur"/> may have for one link to a successor at [succLs, succLf).</summary>
    public static int MaxFinish(string type, int lag, int succLs, int succLf, int predDur) => type switch
    {
        "SS" => succLs - lag + predDur,
        "FF" => succLf - lag,
        "SF" => succLf - lag + predDur,
        _ => succLs - lag,
    };

    /// <summary>Kahn's order; ties keep the order of <paramref name="ids"/>. Returns the order and the ids left over (loop).</summary>
    public static (IReadOnlyList<long> Order, IReadOnlyList<long> Left) TopoOrder(IReadOnlyList<long> ids, IReadOnlyList<Link> links)
    {
        var indeg = ids.ToDictionary(i => i, _ => 0);
        var valid = links.Where(e => indeg.ContainsKey(e.Pred) && indeg.ContainsKey(e.Succ)).ToList();
        foreach (var e in valid) indeg[e.Succ]++;
        var next = valid.GroupBy(e => e.Pred).ToDictionary(g => g.Key, g => g.ToList());
        var q = new Queue<long>(ids.Where(i => indeg[i] == 0));
        var order = new List<long>(ids.Count);
        while (q.Count > 0)
        {
            var n = q.Dequeue();
            order.Add(n);
            if (!next.TryGetValue(n, out var outs)) continue;
            foreach (var e in outs) if (--indeg[e.Succ] == 0) q.Enqueue(e.Succ);
        }
        return (order, order.Count == ids.Count ? [] : ids.Except(order).ToList());
    }

    /// <summary>Forward / backward pass over <paramref name="nodes"/> (axis units); links touching unknown nodes are ignored.</summary>
    public static Result Compute(IReadOnlyList<Node> nodes, IReadOnlyList<Link> links)
    {
        var byId = nodes.ToDictionary(n => n.Id);
        var valid = links.Where(e => byId.ContainsKey(e.Pred) && byId.ContainsKey(e.Succ)).ToList();
        var (order, left) = TopoOrder(nodes.Select(n => n.Id).ToList(), valid);
        if (left.Count > 0) return new Result(new Dictionary<long, Times>(), [], left, null);
        if (order.Count == 0) return new Result(new Dictionary<long, Times>(), [], [], null);
        var incoming = valid.GroupBy(e => e.Succ).ToDictionary(g => g.Key, g => g.ToList());
        var outgoing = valid.GroupBy(e => e.Pred).ToDictionary(g => g.Key, g => g.ToList());
        var es = new Dictionary<long, int>();
        foreach (var id in order)
        {
            var n = byId[id];
            var start = n.Start;
            if (incoming.TryGetValue(id, out var ins))
                foreach (var e in ins) start = Math.Max(start, MinStart(e.Type, e.Lag, es[e.Pred], es[e.Pred] + byId[e.Pred].Duration, n.Duration));
            es[id] = start;
        }
        var finish = order.Max(id => es[id] + byId[id].Duration);
        var lf = new Dictionary<long, int>();
        for (var k = order.Count - 1; k >= 0; k--)
        {
            var id = order[k];
            var dur = byId[id].Duration;
            var late = finish;
            if (outgoing.TryGetValue(id, out var outs))
                foreach (var e in outs) late = Math.Min(late, MaxFinish(e.Type, e.Lag, lf[e.Succ] - byId[e.Succ].Duration, lf[e.Succ], dur));
            lf[id] = late;
        }
        var times = order.ToDictionary(id => id, id => new Times(es[id], es[id] + byId[id].Duration, lf[id] - byId[id].Duration, lf[id]));
        return new Result(times, order, [], finish);
    }

    /// <summary>
    /// Dates → axis: a task [start, due] becomes [Index(start), Index(due + 1)) – its working days; a milestone (or a point) on day d becomes
    /// [Index(d), Index(d)). With <see cref="WorkingDayAxis.AllDays"/> this is (start.DayNumber, due.DayNumber + 1) – the former calendar-day spans.
    /// </summary>
    public static Node NodeOf(WorkingDayAxis axis, long id, DateOnly start, DateOnly due, bool milestone) =>
        milestone ? new Node(id, axis.Index(due), axis.Index(due)) : new Node(id, axis.Index(start), axis.Index(due.AddDays(1)));

    /// <summary>Day numbers (end-exclusive) → axis: the start and end days are mapped one by one (a milestone stays a point).</summary>
    public static Node NodeOfDays(WorkingDayAxis axis, long id, int startDay, int endDay) =>
        axis.IsAllDays ? new Node(id, startDay, endDay)
        : startDay == endDay ? new Node(id, axis.Index(DateOnly.FromDayNumber(startDay)), axis.Index(DateOnly.FromDayNumber(startDay)))
        : new Node(id, axis.Index(DateOnly.FromDayNumber(startDay)), axis.Index(DateOnly.FromDayNumber(endDay)));

    /// <summary>Last working day of an end-exclusive axis end (the point itself for a milestone).</summary>
    public static DateOnly FinishDate(WorkingDayAxis axis, int start, int end) => axis.DateAt(end > start ? end - 1 : end);
}

/// <summary>
/// The working-day axis of a company for a plan: its working calendar (V092 – standard working week of <c>work.capacity</c> adjusted by the tenant /
/// company calendar days) loaded around the plan's dates. Days far outside the loaded window follow the standard working week only.
/// </summary>
public sealed class ScheduleCalendarProvider(Work.WorkCalendarService calendars)
{
    public async Task<WorkingDayAxis> AxisAsync(long tenantId, long companyId, IReadOnlyCollection<DateOnly> dates)
    {
        if (dates.Count == 0) return WorkingDayAxis.AllDays;
        var from = dates.Min();
        var to = dates.Max();
        // lags and links can push early dates past the last planned date: a year of margin (no more than ~6 years in all)
        var loadFrom = from.AddDays(-31);
        var loadTo = to.AddDays(400);
        if (loadTo.DayNumber - loadFrom.DayNumber > 2200) loadTo = loadFrom.AddDays(2200);
        var calendar = await calendars.LoadAsync(tenantId, companyId, loadFrom, loadTo);
        return WorkingDayAxis.Of(calendar.IsWorkingDay, from);
    }
}
