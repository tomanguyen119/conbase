using Conbase.Application.Bim;
using Conbase.Application.Work;
using Conbase.Shared;

namespace Conbase.Tests.Unit;

/// <summary>
/// D6-05: verbatim copies of the two critical path implementations as they were before the shared CPM library (Gantt: prj.TaskDependency,
/// WBS 4D: prj.WbsDependency) – the reference the new library must reproduce exactly when every day is a working day. Test code only.
/// </summary>
internal static class LegacyCpm
{
    public static Dictionary<long, GanttEngine.Cpm> GanttCriticalPath(IReadOnlyDictionary<long, GanttEngine.Node> nodes, IReadOnlyList<GanttEngine.Edge> edges)
    {
        var dated = nodes.Values.Where(n => n.Dated).ToDictionary(n => n.Id);
        var links = edges.Where(e => dated.ContainsKey(e.Pred) && dated.ContainsKey(e.Succ)).ToList();
        var order = TopoOrder(dated.Keys.ToList(), links);
        var incoming = links.GroupBy(e => e.Succ).ToDictionary(g => g.Key, g => g.ToList());
        var outgoing = links.GroupBy(e => e.Pred).ToDictionary(g => g.Key, g => g.ToList());
        var es = new Dictionary<long, int>();
        foreach (var id in order)
        {
            var n = dated[id];
            var start = n.S!.Value;
            if (incoming.TryGetValue(id, out var ins))
                foreach (var e in ins) start = Math.Max(start, MinStart(e, new GanttEngine.Node(e.Pred, es[e.Pred], es[e.Pred] + dated[e.Pred].Dur, false), n.Dur));
            es[id] = start;
        }
        if (es.Count == 0) return [];
        var finish = es.Max(kv => kv.Value + dated[kv.Key].Dur);
        var lf = new Dictionary<long, int>();
        foreach (var id in order.Reverse())
        {
            var dur = dated[id].Dur;
            var late = finish;
            if (outgoing.TryGetValue(id, out var outs))
                foreach (var e in outs)
                {
                    var sLf = lf[e.Succ]; var sLs = sLf - dated[e.Succ].Dur;
                    late = Math.Min(late, e.Type switch
                    {
                        "SS" => sLs - e.Lag + dur,
                        "FF" => sLf - e.Lag,
                        "SF" => sLf - e.Lag + dur,
                        _ => sLs - e.Lag,
                    });
                }
            lf[id] = late;
        }
        return order.ToDictionary(id => id, id => new GanttEngine.Cpm(es[id], es[id] + dated[id].Dur, lf[id] - dated[id].Dur, lf[id]));
    }

    public static IReadOnlyList<long> TopoOrder(IReadOnlyCollection<long> ids, IReadOnlyList<GanttEngine.Edge> edges)
    {
        var indeg = ids.ToDictionary(i => i, _ => 0);
        foreach (var e in edges) if (indeg.ContainsKey(e.Succ) && indeg.ContainsKey(e.Pred)) indeg[e.Succ]++;
        var next = edges.Where(e => indeg.ContainsKey(e.Pred) && indeg.ContainsKey(e.Succ)).GroupBy(e => e.Pred).ToDictionary(g => g.Key, g => g.ToList());
        var q = new Queue<long>(ids.Where(i => indeg[i] == 0));
        var order = new List<long>(ids.Count);
        while (q.Count > 0)
        {
            var n = q.Dequeue();
            order.Add(n);
            if (!next.TryGetValue(n, out var outs)) continue;
            foreach (var e in outs) if (--indeg[e.Succ] == 0) q.Enqueue(e.Succ);
        }
        if (order.Count != ids.Count) throw new BusinessRuleException("DEPENDENCY_CYCLE", "Các phụ thuộc tạo thành vòng lặp.");
        return order;
    }

    public static int MinStart(GanttEngine.Edge d, GanttEngine.Node p, int succDur) => d.Type switch
    {
        "SS" => p.S!.Value + d.Lag,
        "FF" => p.E!.Value + d.Lag - succDur,
        "SF" => p.S!.Value + d.Lag - succDur,
        _ => p.E!.Value + d.Lag,
    };

    public static FourDEngine.CpmResult FourDCriticalPath(IReadOnlyList<WbsScheduleRow> items, IReadOnlyList<DependencyRow> deps)
    {
        var dated = items.Where(i => i.PlannedStart is not null && i.PlannedEnd is not null && i.PlannedEnd >= i.PlannedStart).ToDictionary(i => i.Id);
        if (dated.Count == 0) return new FourDEngine.CpmResult(new Dictionary<long, FourDEngine.CpmTask>(), [], null, null, "Chưa có hạng mục nào có ngày bắt đầu và kết thúc kế hoạch.");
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
            return new FourDEngine.CpmResult(new Dictionary<long, FourDEngine.CpmTask>(), [], origin, dated.Values.Max(i => i.PlannedEnd),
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
            return new FourDEngine.CpmTask(n, es[n], es[n] + dur[n], lf[n] - dur[n], lf[n], tf, tf <= 0);
        });
        var path = tasks.Values.Where(t => t.Critical).OrderBy(t => t.EarlyStart).ThenBy(t => t.EarlyFinish).Select(t => t.Id).ToList();
        string? msg = edges.Count == 0
            ? "Chưa khai báo quan hệ phụ thuộc giữa các hạng mục – đường găng chỉ dựa trên ngày kế hoạch (hạng mục kết thúc muộn nhất)."
            : skipped > 0 ? $"{skipped} quan hệ phụ thuộc bỏ qua vì hạng mục chưa có ngày kế hoạch." : null;
        return new FourDEngine.CpmResult(tasks, path, origin, origin.AddDays(finish - 1), msg);
    }

}
