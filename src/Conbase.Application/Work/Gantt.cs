using Conbase.Application.Abstractions;
using Conbase.Application.Construction;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Work;

// ---- DTOs --------------------------------------------------------------------------------------------------------------------------------

public sealed record GanttTask(long Id, string? TaskNo, string Title, long? ParentTaskId, string StatusCode, string StatusName, string Category,
    string? AssigneeName, DateOnly? StartDate, DateOnly? DueDate, bool IsMilestone, decimal ProgressPercent, DateOnly? ActualStart, DateOnly? CompletedDate,
    DateOnly? ForecastStart, DateOnly? ForecastDue, bool ForecastLate, DateOnly? BaselineStart, DateOnly? BaselineDue, bool IsCritical, int? TotalFloat,
    int SortOrder, bool Locked, string RowVersion, long? WbsItemId = null, string? WbsCode = null, string? ProgressSource = null, DateTime? WbsSyncedAt = null,
    DateOnly? ActualEnd = null)
{
    /// <summary>W2-08 (D5) source of the task's progress: WBS = taken from the verified WBS progress (one way), MANUAL = updated by hand after the last
    /// sync (kept until "Đồng bộ lại từ WBS"), LINKED = linked to a WBS item, nothing synced yet; null = not linked.</summary>
    public const string SourceWbs = "WBS", SourceManual = "MANUAL", SourceLinked = "LINKED";

    public static string? Source(long? wbsItemId, DateTime? syncedAt, DateTime? manualAt) =>
        wbsItemId is null ? null
        : manualAt is { } m && (syncedAt is not { } s0 || m >= s0) ? SourceManual
        : syncedAt is not null ? SourceWbs : SourceLinked;
}
public sealed record GanttDependency(long Id, long PredecessorTaskId, long SuccessorTaskId, string DependencyType, int LagDays, bool Violated);
public sealed record GanttBaseline(long Id, int BaselineNo, string BaselineName, DateTime CreatedAt, int TaskCount);
public sealed record GanttProjectMilestone(long Id, string MilestoneName, DateOnly PlannedDate, DateOnly? ActualDate, string Status);
public sealed record GanttView(long ProjectId, string? ProjectLabel, DateOnly Today, IReadOnlyList<GanttTask> Tasks, IReadOnlyList<GanttDependency> Dependencies,
    IReadOnlyList<GanttBaseline> Baselines, long? BaselineId, IReadOnlyList<GanttProjectMilestone> ProjectMilestones, DateOnly? PlannedFinish,
    DateOnly? ForecastFinish, bool CanManage, bool Truncated);

public sealed record GanttChange(long TaskId, DateOnly? StartDate, DateOnly? DueDate, string? RowVersion = null);
public sealed record GanttNewDependency(long PredecessorTaskId, long SuccessorTaskId, string DependencyType, int LagDays);
public sealed record GanttPreviewInput(long ProjectId, IReadOnlyList<GanttChange>? Changes, GanttNewDependency? NewDependency, bool Cascade = true);
public sealed record GanttPreviewChange(long TaskId, string? TaskNo, string Title, DateOnly? OldStart, DateOnly? OldDue, DateOnly NewStart, DateOnly NewDue,
    bool Cascaded, string RowVersion);
public sealed record GanttViolation(long PredecessorTaskId, long SuccessorTaskId, string DependencyType, int LagDays, string Message);
public sealed record GanttPreview(IReadOnlyList<GanttPreviewChange> Changes, IReadOnlyList<GanttViolation> Violations, DateOnly? FinishBefore,
    DateOnly? FinishAfter, IReadOnlyList<long> CriticalAfter);
public sealed record GanttApplyInput(long ProjectId, IReadOnlyList<GanttChange> Changes);
public sealed record GanttDependencyInput(long ProjectId, long PredecessorTaskId, long SuccessorTaskId, string DependencyType, int LagDays,
    IReadOnlyList<GanttChange>? Shifts = null);

public sealed record GanttRow(long Id, string? TaskNo, string Title, long? ParentTaskId, string StatusCode, string StatusName, string Category,
    long? AssigneeUserId, string? AssigneeName, DateOnly? StartDate, DateOnly? DueDate, bool IsMilestone, decimal ProgressPercent, DateOnly? ActualStart,
    DateTime? CompletedAt, int SortOrder, string RowVersion);
public sealed record GanttDependencyRow(long Id, long PredecessorTaskId, long SuccessorTaskId, string DependencyType, int LagDays);
public sealed record GanttBaselineDate(long TaskId, DateOnly? StartDate, DateOnly? DueDate);
/// <summary>W2-08 (D5): WBS link and sync marks of a task (V115).</summary>
public sealed record GanttWbsSync(long TaskId, long? WbsItemId, string? WbsCode, DateOnly? ActualEnd, DateTime? WbsSyncedAt, DateTime? ProgressManualAt);

public interface IGanttRepository
{
    Task<IReadOnlyList<GanttRow>> TasksAsync(long tenantId, long projectId, int max);
    Task<IReadOnlyList<GanttDependencyRow>> DependenciesAsync(long projectId);
    Task<IReadOnlyList<GanttWbsSync>> WbsSyncAsync(long tenantId, long projectId);
    Task<IReadOnlyList<GanttBaseline>> BaselinesAsync(long projectId);
    Task<IReadOnlyList<GanttBaselineDate>> BaselineDatesAsync(long projectId, long baselineId);
    Task<IReadOnlyList<GanttProjectMilestone>> ProjectMilestonesAsync(long projectId);
    Task<string?> ProjectLabelAsync(long tenantId, long projectId);
    Task LockProjectTasksAsync(long projectId);
    Task<long> InsertDependencyAsync(long tenantId, long projectId, GanttNewDependency d, long userId);
    Task<GanttDependencyRow?> DependencyAsync(long projectId, long id);
    Task DeleteDependencyAsync(long id);
    Task<bool> SetDatesAsync(long taskId, DateOnly start, DateOnly due, byte[] rowVersion, long userId);
}

// ---- scheduling engine (pure; dates as day numbers) -----------------------------------------------------------------------------------

/// <summary>
/// Scheduling rules on a continuous day axis: a task occupies [S, E) with S = start day and E = due day + 1; a milestone is the point S = E = its day.
/// FS: S(succ) ≥ E(pred) + lag · SS: S(succ) ≥ S(pred) + lag · FF: E(succ) ≥ E(pred) + lag · SF: E(succ) ≥ S(pred) + lag. Calendar days (no
/// working calendar: no holiday data is available to Conbase yet). Tasks without both dates take no part. Moves are forward only.
/// </summary>
public static class GanttEngine
{
    public sealed record Node(long Id, int? S, int? E, bool Locked)
    {
        public bool Dated => S is not null && E is not null;
        public int Dur => E!.Value - S!.Value;
    }
    public sealed record Edge(long Pred, long Succ, string Type, int Lag);
    public sealed record Cpm(int Es, int Ef, int Ls, int Lf)
    {
        public int Float => Ls - Es;
    }

    public static (int S, int E)? Span(DateOnly? start, DateOnly? due, bool milestone)
    {
        if (due is null) return null;
        if (milestone) return (due.Value.DayNumber, due.Value.DayNumber);
        if (start is null) return null;
        return (start.Value.DayNumber, due.Value.DayNumber + 1);
    }

    public static (DateOnly Start, DateOnly Due) Dates(int s, int e) =>
        e == s ? (DateOnly.FromDayNumber(s), DateOnly.FromDayNumber(s)) : (DateOnly.FromDayNumber(s), DateOnly.FromDayNumber(e - 1));

    /// <summary>Lowest start the successor may have for this one link.</summary>
    public static int MinStart(Edge d, Node p, int succDur) => d.Type switch
    {
        "SS" => p.S!.Value + d.Lag,
        "FF" => p.E!.Value + d.Lag - succDur,
        "SF" => p.S!.Value + d.Lag - succDur,
        _ => p.E!.Value + d.Lag,
    };

    public static bool Satisfied(Edge d, Node p, Node s) => !p.Dated || !s.Dated || s.S!.Value >= MinStart(d, p, s.Dur);

    /// <summary>True when adding pred → succ closes a loop (succ already reaches pred).</summary>
    public static bool CreatesCycle(IEnumerable<Edge> edges, long pred, long succ)
    {
        if (pred == succ) return true;
        var next = edges.GroupBy(e => e.Pred).ToDictionary(g => g.Key, g => g.Select(e => e.Succ).ToList());
        var seen = new HashSet<long>();
        var stack = new Stack<long>([succ]);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            if (n == pred) return true;
            if (!seen.Add(n) || !next.TryGetValue(n, out var list)) continue;
            foreach (var m in list) stack.Push(m);
        }
        return false;
    }

    public static IReadOnlyList<long> TopoOrder(IReadOnlyCollection<long> ids, IReadOnlyList<Edge> edges)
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

    /// <summary>Pushes successors forward (keeping their duration) until every link holds; locked (closed) tasks never move.</summary>
    public static Dictionary<long, Node> Cascade(IReadOnlyDictionary<long, Node> nodes, IReadOnlyList<Edge> edges)
    {
        var cur = nodes.ToDictionary(k => k.Key, v => v.Value);
        var incoming = edges.GroupBy(e => e.Succ).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var id in TopoOrder(cur.Keys.ToList(), edges))
        {
            var n = cur[id];
            if (!n.Dated || n.Locked || !incoming.TryGetValue(id, out var ins)) continue;
            var need = ins.Where(e => cur.TryGetValue(e.Pred, out var p) && p.Dated).Select(e => MinStart(e, cur[e.Pred], n.Dur)).DefaultIfEmpty(int.MinValue).Max();
            if (need > n.S!.Value) cur[id] = n with { S = need, E = need + n.Dur };
        }
        return cur;
    }

    /// <summary>Critical path method: early dates from each task's own start (start-no-earlier-than) and its links, late dates back from the latest finish.</summary>
    public static Dictionary<long, Cpm> CriticalPath(IReadOnlyDictionary<long, Node> nodes, IReadOnlyList<Edge> edges)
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
                foreach (var e in ins) start = Math.Max(start, MinStart(e, new Node(e.Pred, es[e.Pred], es[e.Pred] + dated[e.Pred].Dur, false), n.Dur));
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
        return order.ToDictionary(id => id, id => new Cpm(es[id], es[id] + dated[id].Dur, lf[id] - dated[id].Dur, lf[id]));
    }

    /// <summary>
    /// Forecast: closed tasks at their actual dates; a started task finishes no earlier than planned and no earlier than today + its remaining
    /// share of the duration (by % complete); a task not started by its planned start starts today. Then links push successors forward.
    /// Never forecasts earlier than the plan.
    /// </summary>
    public static Dictionary<long, Node> Forecast(IReadOnlyList<GanttRow> rows, IReadOnlyList<Edge> edges, DateOnly today)
    {
        var t = today.DayNumber;
        var nodes = new Dictionary<long, Node>();
        foreach (var r in rows)
        {
            if (r.Category == TaskValues.Cancelled) { nodes[r.Id] = new Node(r.Id, null, null, true); continue; }
            var plan = Span(r.StartDate, r.DueDate, r.IsMilestone);
            if (r.Category == TaskValues.Done)
            {
                if (r.CompletedAt is not { } c) { nodes[r.Id] = new Node(r.Id, plan?.S, plan?.E, true); continue; }
                var day = DateOnly.FromDateTime(c).DayNumber;
                nodes[r.Id] = r.IsMilestone ? new Node(r.Id, day, day, true)
                    : new Node(r.Id, Math.Min(r.ActualStart?.DayNumber ?? plan?.S ?? day, day), day + 1, true);
                continue;
            }
            if (plan is not { } p) { nodes[r.Id] = new Node(r.Id, null, null, false); continue; }
            var dur = p.E - p.S;
            if (r.ActualStart is { } a)
            {
                var start = a.DayNumber;
                var remaining = (int)Math.Ceiling(dur * (100m - r.ProgressPercent) / 100m);
                var finish = Math.Max(start + dur, Math.Max(p.E, t + remaining));
                nodes[r.Id] = new Node(r.Id, start, finish, false);
            }
            else
            {
                var start = Math.Max(p.S, t);
                nodes[r.Id] = new Node(r.Id, start, start + dur, false);
            }
        }
        return Cascade(nodes, edges);
    }
}

// ---- service ------------------------------------------------------------------------------------------------------------------------------

/// <summary>
/// Gantt of a project's tasks (V085). Reading needs prj.task.view on the project; every change needs prj.task.manage and goes preview → confirm:
/// the preview computes the new dates (and the successors pushed by the links) without saving; apply re-checks everything on the server with each
/// task's row version and refuses any change that leaves a link touching a changed task broken. Closed tasks are never moved.
/// </summary>
public sealed class GanttService(IGanttRepository repo, IConstructionRepository projects, ICurrentUser me, IAuthorizationService authz, IDbSession db,
    IAuditService audit, INotificationService notifications, IClock clock)
{
    private const int MaxTasks = 2000;
    private static readonly string[] Types = ["FS", "SS", "FF", "SF"];
    private static readonly string[] OpenProject = [ProjectStatus.Planning, ProjectStatus.Active];
    private const string Conflict = "Kế hoạch vừa được người khác cập nhật. Tải lại rồi thử lại.";

    private async Task ProjectAsync(long projectId, string permission, bool requireOpen = false)
    {
        await authz.EnsurePermissionAsync(permission);
        var p = await projects.ProjectAsync(me.TenantId, me.CompanyId, projectId) ?? throw new NotFoundException("Dự án", projectId);
        await authz.EnsureProjectAccessAsync(projectId, permission);
        if (requireOpen && !OpenProject.Contains(p.Status)) throw new BusinessRuleException("PROJECT_NOT_OPEN", "Dự án không ở trạng thái đang thực hiện.");
    }

    private async Task<bool> ManagesAsync(long projectId)
    {
        if (!await authz.HasPermissionAsync(Permissions.WorkTask.Manage)) return false;
        try { await authz.EnsureProjectAccessAsync(projectId, Permissions.WorkTask.Manage); return true; }
        catch (NotFoundException) { return false; }
        catch (ForbiddenException) { return false; }
    }

    private static bool Closed(string category) => category is TaskValues.Done or TaskValues.Cancelled;

    private static Dictionary<long, GanttEngine.Node> Nodes(IEnumerable<GanttRow> rows) => rows.ToDictionary(r => r.Id, r =>
    {
        var span = GanttEngine.Span(r.StartDate, r.DueDate, r.IsMilestone);
        return new GanttEngine.Node(r.Id, span?.S, span?.E, Closed(r.Category));
    });

    private static List<GanttEngine.Edge> Edges(IEnumerable<GanttDependencyRow> deps) =>
        deps.Select(d => new GanttEngine.Edge(d.PredecessorTaskId, d.SuccessorTaskId, d.DependencyType, d.LagDays)).ToList();

    private static DateOnly? Finish(IEnumerable<GanttEngine.Node> nodes)
    {
        var ends = nodes.Where(n => n.Dated).Select(n => n.E == n.S ? n.E!.Value : n.E!.Value - 1).ToList();
        return ends.Count == 0 ? null : DateOnly.FromDayNumber(ends.Max());
    }

    public async Task<GanttView> GetAsync(long projectId, long? baselineId)
    {
        await ProjectAsync(projectId, Permissions.WorkTask.View);
        var rows = await repo.TasksAsync(me.TenantId, projectId, MaxTasks + 1);
        var truncated = rows.Count > MaxTasks;
        var list = rows.Take(MaxTasks).ToList();
        var ids = list.Select(r => r.Id).ToHashSet();
        var deps = (await repo.DependenciesAsync(projectId)).Where(d => ids.Contains(d.PredecessorTaskId) && ids.Contains(d.SuccessorTaskId)).ToList();
        var edges = Edges(deps);
        var nodes = Nodes(list);
        var cpm = GanttEngine.CriticalPath(nodes.Where(n => !n.Value.Locked).ToDictionary(), edges);
        var forecast = GanttEngine.Forecast(list, edges, clock.Today);
        var baselines = await repo.BaselinesAsync(projectId);
        if (baselineId is { } b && baselines.All(x => x.Id != b)) throw new NotFoundException("Phiên bản kế hoạch", b);
        var baseDates = baselineId is { } bid ? (await repo.BaselineDatesAsync(projectId, bid)).ToDictionary(x => x.TaskId) : [];
        var sync = (await repo.WbsSyncAsync(me.TenantId, projectId)).ToDictionary(x => x.TaskId);
        var tasks = list.Select(r =>
        {
            var f = forecast[r.Id];
            (DateOnly Start, DateOnly Due)? fd = f.Dated ? GanttEngine.Dates(f.S!.Value, f.E!.Value) : null;
            var c = cpm.TryGetValue(r.Id, out var x) ? x : null;
            baseDates.TryGetValue(r.Id, out var bd);
            sync.TryGetValue(r.Id, out var ws);
            return new GanttTask(r.Id, r.TaskNo, r.Title, r.ParentTaskId, r.StatusCode, r.StatusName, r.Category, r.AssigneeName, r.StartDate, r.DueDate,
                r.IsMilestone, r.ProgressPercent, r.ActualStart, r.CompletedAt is { } done ? DateOnly.FromDateTime(done) : null, fd?.Start, fd?.Due,
                fd is { } fx && r.DueDate is { } due && fx.Due > due && !Closed(r.Category), bd?.StartDate, bd?.DueDate, c is { Float: <= 0 }, c?.Float,
                r.SortOrder, Closed(r.Category), r.RowVersion, ws?.WbsItemId, ws?.WbsCode, GanttTask.Source(ws?.WbsItemId, ws?.WbsSyncedAt, ws?.ProgressManualAt),
                ws?.WbsSyncedAt, ws?.ActualEnd);
        }).ToList();
        var deps2 = deps.Select(d => new GanttDependency(d.Id, d.PredecessorTaskId, d.SuccessorTaskId, d.DependencyType, d.LagDays,
            !GanttEngine.Satisfied(new(d.PredecessorTaskId, d.SuccessorTaskId, d.DependencyType, d.LagDays), nodes[d.PredecessorTaskId], nodes[d.SuccessorTaskId])))
            .ToList();
        return new GanttView(projectId, await repo.ProjectLabelAsync(me.TenantId, projectId), clock.Today, tasks, deps2, baselines, baselineId,
            await repo.ProjectMilestonesAsync(projectId), Finish(nodes.Values.Where(n => !n.Locked)), Finish(forecast.Values),
            await ManagesAsync(projectId), truncated);
    }

    /// <summary>Validates a change set against the current plan and returns the plan after it (cascade optional) – nothing is saved.</summary>
    private async Task<(List<GanttRow> Rows, Dictionary<long, GanttEngine.Node> Before, Dictionary<long, GanttEngine.Node> After, List<GanttEngine.Edge> Edges,
        HashSet<long> Requested)> PlanAsync(long projectId, IReadOnlyList<GanttChange> changes, GanttNewDependency? extra, bool cascade)
    {
        if (changes.Count > 500) throw ValidationException.For("changes", "Tối đa 500 thay đổi một lần.");
        if (changes.Select(c => c.TaskId).Distinct().Count() != changes.Count) throw ValidationException.For("changes", "Một công việc chỉ được đổi một lần.");
        var rows = (await repo.TasksAsync(me.TenantId, projectId, int.MaxValue)).ToList();
        var byId = rows.ToDictionary(r => r.Id);
        var deps = Edges(await repo.DependenciesAsync(projectId));
        if (extra is not null)
        {
            ValidateLink(extra, byId);
            if (deps.Any(d => d.Pred == extra.PredecessorTaskId && d.Succ == extra.SuccessorTaskId))
                throw new BusinessRuleException("DEPENDENCY_EXISTS", "Hai công việc này đã có phụ thuộc.");
            if (GanttEngine.CreatesCycle(deps, extra.PredecessorTaskId, extra.SuccessorTaskId))
                throw new BusinessRuleException("DEPENDENCY_CYCLE", "Phụ thuộc này tạo vòng lặp (công việc sau đã dẫn tới công việc trước).");
            deps.Add(new(extra.PredecessorTaskId, extra.SuccessorTaskId, extra.DependencyType, extra.LagDays));
        }
        var before = Nodes(rows);
        var after = new Dictionary<long, GanttEngine.Node>(before);
        foreach (var c in changes)
        {
            var r = byId.GetValueOrDefault(c.TaskId) ?? throw new NotFoundException("Công việc", c.TaskId);
            if (Closed(r.Category)) throw new BusinessRuleException("TASK_CLOSED", $"Công việc {r.TaskNo} đã hoàn thành hoặc đã hủy – không dời lịch.");
            if (c.StartDate is not { } s || c.DueDate is not { } d) throw ValidationException.For("changes", $"Cần ngày bắt đầu và hạn của {r.TaskNo}.");
            if (s.Year < 2000 || d.Year > 2100) throw ValidationException.For("changes", "Ngày không hợp lệ.");
            if (r.IsMilestone && s != d) throw ValidationException.For("changes", $"{r.TaskNo} là mốc: ngày bắt đầu phải bằng hạn.");
            if (s > d) throw ValidationException.For("changes", $"Hạn của {r.TaskNo} phải sau ngày bắt đầu.");
            var span = GanttEngine.Span(s, d, r.IsMilestone)!.Value;
            after[c.TaskId] = before[c.TaskId] with { S = span.S, E = span.E };
        }
        if (cascade) after = GanttEngine.Cascade(after, deps);
        return (rows, before, after, deps, changes.Select(c => c.TaskId).ToHashSet());
    }

    private static void ValidateLink(GanttNewDependency d, IReadOnlyDictionary<long, GanttRow> byId)
    {
        if (!Types.Contains(d.DependencyType)) throw ValidationException.For("dependencyType", "Loại phụ thuộc phải là FS, SS, FF hoặc SF.");
        if (d.LagDays is < -365 or > 365) throw ValidationException.For("lagDays", "Độ trễ từ -365 đến 365 ngày.");
        if (d.PredecessorTaskId == d.SuccessorTaskId) throw ValidationException.For("successorTaskId", "Một công việc không phụ thuộc vào chính nó.");
        if (!byId.ContainsKey(d.PredecessorTaskId)) throw ValidationException.For("predecessorTaskId", "Công việc trước không thuộc dự án.");
        if (!byId.ContainsKey(d.SuccessorTaskId)) throw ValidationException.For("successorTaskId", "Công việc sau không thuộc dự án.");
    }

    private static List<GanttViolation> Violations(IReadOnlyDictionary<long, GanttEngine.Node> nodes, IEnumerable<GanttEngine.Edge> edges,
        IReadOnlyDictionary<long, GanttRow> byId) =>
        edges.Where(e => !GanttEngine.Satisfied(e, nodes[e.Pred], nodes[e.Succ])).Select(e => new GanttViolation(e.Pred, e.Succ, e.Type, e.Lag,
            $"{byId[e.Succ].TaskNo} chưa thỏa phụ thuộc {e.Type}{(e.Lag == 0 ? "" : $" {e.Lag:+#;-#} ngày")} với {byId[e.Pred].TaskNo}"
            + (nodes[e.Succ].Locked ? " (công việc đã đóng, không tự dời được)." : "."))).ToList();

    public async Task<GanttPreview> PreviewAsync(GanttPreviewInput input)
    {
        await ProjectAsync(input.ProjectId, Permissions.WorkTask.Manage);
        var (rows, before, after, edges, requested) = await PlanAsync(input.ProjectId, input.Changes ?? [], input.NewDependency, input.Cascade);
        var byId = rows.ToDictionary(r => r.Id);
        var changed = after.Where(kv => kv.Value.Dated && (kv.Value.S != before[kv.Key].S || kv.Value.E != before[kv.Key].E)).Select(kv =>
        {
            var r = byId[kv.Key];
            var (s, d) = GanttEngine.Dates(kv.Value.S!.Value, kv.Value.E!.Value);
            return new GanttPreviewChange(r.Id, r.TaskNo, r.Title, r.StartDate, r.DueDate, s, d, !requested.Contains(r.Id), r.RowVersion);
        }).OrderBy(c => byId[c.TaskId].SortOrder).ToList();
        var touched = changed.Select(c => c.TaskId).ToHashSet();
        if (input.NewDependency is { } nd) { touched.Add(nd.PredecessorTaskId); touched.Add(nd.SuccessorTaskId); }
        var cpm = GanttEngine.CriticalPath(after.Where(n => !n.Value.Locked).ToDictionary(), edges);
        return new GanttPreview(changed, Violations(after, edges.Where(e => touched.Contains(e.Pred) || touched.Contains(e.Succ)), byId),
            Finish(before.Values.Where(n => !n.Locked)), Finish(after.Values.Where(n => !n.Locked)),
            cpm.Where(kv => kv.Value.Float <= 0).Select(kv => kv.Key).ToList());
    }

    /// <summary>Saves dates exactly as confirmed (each with its row version); refuses when a link touching a changed task would be broken.</summary>
    public async Task<GanttView> ApplyAsync(GanttApplyInput input)
    {
        await ProjectAsync(input.ProjectId, Permissions.WorkTask.Manage, requireOpen: true);
        if (input.Changes is not { Count: > 0 }) throw ValidationException.For("changes", "Không có thay đổi.");
        await db.InTransactionAsync(async () =>
        {
            await repo.LockProjectTasksAsync(input.ProjectId);
            await SaveAsync(input.ProjectId, input.Changes, null);
        });
        return await GetAsync(input.ProjectId, null);
    }

    private async Task SaveAsync(long projectId, IReadOnlyList<GanttChange> changes, GanttNewDependency? link)
    {
        if (changes.Any(c => string.IsNullOrWhiteSpace(c.RowVersion))) throw ValidationException.For("changes", "Thiếu phiên bản dữ liệu (rowVersion).");
        var (rows, _, after, edges, requested) = await PlanAsync(projectId, changes, link, cascade: false);
        var byId = rows.ToDictionary(r => r.Id);
        var touched = new HashSet<long>(requested);
        if (link is not null) { touched.Add(link.PredecessorTaskId); touched.Add(link.SuccessorTaskId); }
        var broken = Violations(after, edges.Where(e => touched.Contains(e.Pred) || touched.Contains(e.Succ)), byId);
        if (broken.Count > 0) throw new BusinessRuleException("DEPENDENCY_VIOLATION", string.Join(" ", broken.Select(v => v.Message)));
        foreach (var c in changes)
        {
            var r = byId[c.TaskId];
            if (!await repo.SetDatesAsync(c.TaskId, c.StartDate!.Value, c.DueDate!.Value, Convert.FromBase64String(c.RowVersion!), me.UserId))
                throw new ConflictException(Conflict, "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("RESCHEDULE", TaskValues.EntityName, c.TaskId, new { r.StartDate, r.DueDate }, new { c.StartDate, c.DueDate });
            if (r.AssigneeUserId is { } a && a != me.UserId && r.DueDate != c.DueDate)
                await notifications.NotifyOnceAsync(me.TenantId, [a], $"task:{r.Id}:due:{c.DueDate:yyyyMMdd}", "TASK",
                    $"Hạn công việc {r.TaskNo} đổi sang {c.DueDate:dd/MM/yyyy}", r.Title, TaskValues.EntityName, r.Id);
        }
    }

    public async Task<GanttView> AddDependencyAsync(GanttDependencyInput input)
    {
        await ProjectAsync(input.ProjectId, Permissions.WorkTask.Manage, requireOpen: true);
        var link = new GanttNewDependency(input.PredecessorTaskId, input.SuccessorTaskId, (input.DependencyType ?? "").Trim().ToUpperInvariant(), input.LagDays);
        await db.InTransactionAsync(async () =>
        {
            await repo.LockProjectTasksAsync(input.ProjectId);
            await SaveAsync(input.ProjectId, input.Shifts ?? [], link);
            var id = await repo.InsertDependencyAsync(me.TenantId, input.ProjectId, link, me.UserId);
            await audit.WriteAsync("CREATE", "prj.TaskDependency", id, null, link);
        });
        return await GetAsync(input.ProjectId, null);
    }

    public async Task<GanttView> RemoveDependencyAsync(long projectId, long id)
    {
        await ProjectAsync(projectId, Permissions.WorkTask.Manage);
        var d = await repo.DependencyAsync(projectId, id) ?? throw new NotFoundException("Phụ thuộc", id);
        await db.InTransactionAsync(async () =>
        {
            await repo.DeleteDependencyAsync(id);
            await audit.WriteAsync("DELETE", "prj.TaskDependency", id, d, null);
        });
        return await GetAsync(projectId, null);
    }
}
