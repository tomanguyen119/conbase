using System.Text.Json;
using System.Text.RegularExpressions;
using Conbase.Shared;

namespace Conbase.Application.Workflow;

/// <summary>
/// An approval workflow drawn as a diagram (V094; shared workflow-engine design, HrOnline v2 WORKFLOW_ARCHITECTURE.md §2.1 "Graph").
/// Node types:
///   start     – exactly one; one outgoing edge.
///   approval  – an approval step (<see cref="GraphNode.Step"/>, same options as a linear step); one outgoing edge, followed once the step is approved.
///               Rejection or return always ends the request, as in a linear workflow.
///   condition – branches tried in order (<see cref="GraphNode.Branches"/>, whitelisted clauses, AND); the first that holds is taken, otherwise
///               the "else" output (<see cref="GraphRules.ElseHandle"/>) when connected. Read on the subject snapshot captured at submission.
///   notify    – notification to the submitter / a role / a person when the request passes the node (in-app, and – V095 – optionally e-mail
///               and Web Push); one outgoing edge.
///   parallel  – (V095) split: every branch (<see cref="GraphNode.Branches"/>, labels only) starts at once; one outgoing edge per branch.
///   join      – (V095) the branches of one parallel node meet here; the request goes on once every branch that was taken is finished.
///               One outgoing edge. A parallel region holds no end node and no nested parallel node, and is entered only through its split.
///   approved  – end: the request is approved.
///   rejected  – end: the request cannot be submitted along this branch (refused at submission with ROUTE_REJECTED).
/// The diagram is acyclic. The path is fixed at submission (route: the nodes and the edges taken); parallel branches run side by side.
/// </summary>
public sealed record WorkflowGraph(IReadOnlyList<GraphNode>? Nodes, IReadOnlyList<GraphEdge>? Edges);

/// <param name="Step">approval only. StepNo, MinAmount and Conditions are ignored (numbering follows the diagram; conditions live in condition nodes).</param>
/// <param name="Branches">condition: 1..10 branches with clauses; parallel: 2..10 branches (labels only).</param>
/// <param name="Notify">notify only.</param>
public sealed record GraphNode(string Id, string Type, double X, double Y, string? Name, StepInput? Step = null,
    IReadOnlyList<GraphBranch>? Branches = null, GraphNotify? Notify = null);
public sealed record GraphBranch(string Id, string Label, IReadOnlyList<StepCondition>? Conditions, string? ConditionText = null);
/// <summary>Recipients: the submitter, everyone holding a role in the document's scope, and/or one person. Message is optional (default: the node name).
/// Email / Push (V095): also queue an e-mail to recipients with an address, and a Web Push message to their registered devices.</summary>
public sealed record GraphNotify(bool ToRequester, long? RoleId, long? UserId, string? Message, bool Email = false, bool Push = false);
/// <param name="SourceHandle">condition nodes: the branch id or "else"; parallel nodes: the branch id; other nodes: null.</param>
public sealed record GraphEdge(string Source, string? SourceHandle, string Target);

/// <summary>One node a submission passes (Branch: the branch label taken at a condition node).</summary>
public sealed record RouteStep(string NodeId, string Type, string? Name, string? Branch);
/// <summary>Outcome: APPROVED (reaches an approved end), REJECTED (reaches a rejected end), NO_BRANCH (a condition with no matching branch and no "else").</summary>
/// <param name="Edges">the edges taken (source, target) – a node waits until the sources of all its taken incoming edges are done.</param>
public sealed record GraphRoute(IReadOnlyList<RouteStep> Steps, string Outcome, string? StoppedAt, IReadOnlyList<RouteEdge>? Edges = null);
public sealed record RouteEdge(string Source, string Target);

/// <summary>Progress of a diagram request (wf.WorkflowInstance.RouteJson, V095): the nodes and edges of the route and the nodes already passed.</summary>
public sealed record RouteState(List<string> Nodes, List<RouteEdge> Edges, HashSet<string> Done, bool Legacy = false)
{
    /// <summary>Sources of the taken edges into a node.</summary>
    public IEnumerable<string> Predecessors(string node) => Edges.Where(e => e.Target == node).Select(e => e.Source).Distinct();
    /// <summary>Not passed yet and every taken incoming edge comes from a node already passed.</summary>
    public bool Ready(string node) => !Done.Contains(node) && Predecessors(node).All(Done.Contains);
}

public static class GraphRules
{
    public const string Start = "start", Approval = "approval", Condition = "condition", Notify = "notify", Approved = "approved", Rejected = "rejected",
        Parallel = "parallel", Join = "join";
    public static readonly string[] NodeTypes = [Start, Approval, Condition, Notify, Approved, Rejected, Parallel, Join];
    public const string ElseHandle = "else";
    public const int MaxNodes = 80, MaxEdges = 200, MaxApprovalNodes = 30, MaxBranches = 10;
    private static readonly Regex IdPattern = new("^[A-Za-z0-9_-]{1,40}$", RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static string Serialize(WorkflowGraph g) => JsonSerializer.Serialize(g, Json);
    public static WorkflowGraph? Parse(string? json) => string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<WorkflowGraph>(json, Json);
    private sealed record RouteJson(List<string>? Nodes, List<string[]>? Edges, List<string>? Done);

    public static string SerializeRoute(RouteState state) => JsonSerializer.Serialize(
        new RouteJson(state.Nodes, state.Edges.Select(e => new[] { e.Source, e.Target }).ToList(), state.Nodes.Where(state.Done.Contains).ToList()), Json);

    /// <summary>A new route state: nothing passed yet.</summary>
    public static RouteState NewState(GraphRoute route) =>
        new(route.Steps.Select(s => s.NodeId).ToList(), (route.Edges ?? []).ToList(), []);

    /// <summary>
    /// Reads RouteJson. V095 format: {nodes, edges, done}. V094 format (a list of node ids, one path): the edges are the consecutive pairs and
    /// <see cref="RouteState.Legacy"/> is set – the engine then marks the nodes before the current step as passed.
    /// </summary>
    public static RouteState? ParseRoute(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        if (json.TrimStart().StartsWith('['))
        {
            var ids = JsonSerializer.Deserialize<List<string>>(json, Json) ?? [];
            if (ids.Count == 0) return null;
            return new(ids, ids.Zip(ids.Skip(1), (a, b) => new RouteEdge(a, b)).ToList(), [], true);
        }
        var r = JsonSerializer.Deserialize<RouteJson>(json, Json);
        if (r?.Nodes is not { Count: > 0 } nodes) return null;
        return new(nodes, (r.Edges ?? []).Where(e => e is { Length: 2 }).Select(e => new RouteEdge(e[0], e[1])).ToList(), (r.Done ?? []).ToHashSet());
    }

    public static string TypeLabel(string type) => type switch
    {
        Start => "Bắt đầu", Approval => "Bước duyệt", Condition => "Điều kiện", Notify => "Gửi thông báo", Approved => "Đã duyệt", Rejected => "Không duyệt",
        Parallel => "Song song", Join => "Gộp nhánh", _ => type,
    };

    public static string Label(GraphNode n) => string.IsNullOrWhiteSpace(n.Name) ? TypeLabel(n.Type) : n.Name.Trim();

    /// <summary>
    /// Structural checks (400 with a readable message): ids, types, one start, at least one approved end, edges between known nodes, one output per
    /// node (one per branch for conditions, "else" optional), no edge into start or out of an end, every node reachable, no cycle, 1..30 approval nodes.
    /// Branch clauses are validated against <paramref name="fields"/>. Returns the graph trimmed of whitespace and the approval nodes in step order
    /// (a topological order – along any path the step numbers increase).
    /// </summary>
    public static (WorkflowGraph Graph, IReadOnlyList<GraphNode> ApprovalOrder) Validate(WorkflowGraph? input, IReadOnlyList<ConditionField> fields)
    {
        var nodesIn = input?.Nodes ?? [];
        var edgesIn = input?.Edges ?? [];
        if (nodesIn.Count < 3) throw ValidationException.For("graph", "Sơ đồ cần ít nhất nút Bắt đầu, một bước duyệt và nút Đã duyệt.");
        if (nodesIn.Count > MaxNodes) throw ValidationException.For("graph", $"Sơ đồ tối đa {MaxNodes} nút.");
        if (edgesIn.Count > MaxEdges) throw ValidationException.For("graph", $"Sơ đồ tối đa {MaxEdges} đường nối.");

        var nodes = new List<GraphNode>();
        foreach (var n in nodesIn)
        {
            if (n is null || !IdPattern.IsMatch(n.Id ?? "")) throw ValidationException.For("graph.nodes", "Mã nút không hợp lệ.");
            if (!NodeTypes.Contains(n.Type)) throw ValidationException.For("graph.nodes", $"Loại nút '{n.Type}' không hợp lệ.");
            if (!double.IsFinite(n.X) || !double.IsFinite(n.Y) || Math.Abs(n.X) > 100_000 || Math.Abs(n.Y) > 100_000)
                throw ValidationException.For("graph.nodes", "Tọa độ nút không hợp lệ.");
            var name = string.IsNullOrWhiteSpace(n.Name) ? null : n.Name.Trim();
            if (name is { Length: > 150 }) throw ValidationException.For("graph.nodes", "Tên nút tối đa 150 ký tự.");
            var node = n with { Name = name, Step = null, Branches = null, Notify = null };
            switch (n.Type)
            {
                case Approval:
                    if (n.Step is null) throw ValidationException.For("graph.nodes", $"Nút “{Label(n)}” chưa cấu hình người duyệt.");
                    if (name is null) throw ValidationException.For("graph.nodes", "Bước duyệt cần có tên.");
                    node = node with { Step = n.Step with { StepName = name, MinAmount = null, Conditions = [] } };
                    break;
                case Condition:
                    var branches = n.Branches ?? [];
                    if (branches.Count is 0 or > MaxBranches)
                        throw ValidationException.For("graph.nodes", $"Nút điều kiện “{Label(n)}” cần từ 1 đến {MaxBranches} nhánh.");
                    var list = new List<GraphBranch>();
                    foreach (var b in branches)
                    {
                        if (b is null || !IdPattern.IsMatch(b.Id ?? "") || b.Id == ElseHandle)
                            throw ValidationException.For("graph.nodes", $"Mã nhánh của “{Label(n)}” không hợp lệ.");
                        var label = (b.Label ?? "").Trim();
                        if (label.Length is 0 or > 100) throw ValidationException.For("graph.nodes", $"Mỗi nhánh của “{Label(n)}” cần tên (tối đa 100 ký tự).");
                        var clauses = WorkflowConditions.Validate(b.Conditions, fields, "graph.nodes");
                        if (clauses.Count == 0) throw ValidationException.For("graph.nodes", $"Nhánh “{label}” của “{Label(n)}” chưa có điều kiện.");
                        list.Add(new GraphBranch(b.Id!, label, clauses));
                    }
                    if (list.Select(b => b.Id).Distinct().Count() != list.Count) throw ValidationException.For("graph.nodes", $"Mã nhánh của “{Label(n)}” bị trùng.");
                    node = node with { Branches = list };
                    break;
                case Parallel:
                    var pbranches = n.Branches ?? [];
                    if (pbranches.Count is < 2 or > MaxBranches)
                        throw ValidationException.For("graph.nodes", $"Nút song song “{Label(n)}” cần từ 2 đến {MaxBranches} nhánh.");
                    var plist = new List<GraphBranch>();
                    foreach (var b in pbranches)
                    {
                        if (b is null || !IdPattern.IsMatch(b.Id ?? "") || b.Id == ElseHandle)
                            throw ValidationException.For("graph.nodes", $"Mã nhánh của “{Label(n)}” không hợp lệ.");
                        var label = (b.Label ?? "").Trim();
                        if (label.Length is 0 or > 100) throw ValidationException.For("graph.nodes", $"Mỗi nhánh của “{Label(n)}” cần tên (tối đa 100 ký tự).");
                        plist.Add(new GraphBranch(b.Id!, label, null));
                    }
                    if (plist.Select(b => b.Id).Distinct().Count() != plist.Count) throw ValidationException.For("graph.nodes", $"Mã nhánh của “{Label(n)}” bị trùng.");
                    node = node with { Branches = plist };
                    break;
                case Notify:
                    var nt = n.Notify ?? throw ValidationException.For("graph.nodes", $"Nút “{Label(n)}” chưa chọn người nhận.");
                    if (!nt.ToRequester && nt.RoleId is null && nt.UserId is null)
                        throw ValidationException.For("graph.nodes", $"Nút “{Label(n)}” chưa chọn người nhận.");
                    var msg = string.IsNullOrWhiteSpace(nt.Message) ? null : nt.Message.Trim();
                    if (msg is { Length: > 500 }) throw ValidationException.For("graph.nodes", "Nội dung thông báo tối đa 500 ký tự.");
                    node = node with { Notify = new GraphNotify(nt.ToRequester, nt.RoleId, nt.UserId, msg, nt.Email, nt.Push) };
                    break;
            }
            nodes.Add(node);
        }
        if (nodes.Select(n => n.Id).Distinct().Count() != nodes.Count) throw ValidationException.For("graph.nodes", "Mã nút bị trùng.");
        var byId = nodes.ToDictionary(n => n.Id);
        if (nodes.Count(n => n.Type == Start) != 1) throw ValidationException.For("graph", "Sơ đồ cần đúng một nút Bắt đầu.");
        if (!nodes.Any(n => n.Type == Approved)) throw ValidationException.For("graph", "Sơ đồ cần ít nhất một nút Đã duyệt.");
        var approvals = nodes.Count(n => n.Type == Approval);
        if (approvals is 0 or > MaxApprovalNodes) throw ValidationException.For("graph", $"Sơ đồ cần từ 1 đến {MaxApprovalNodes} bước duyệt.");

        var edges = new List<GraphEdge>();
        foreach (var e in edgesIn)
        {
            if (e is null || !byId.TryGetValue(e.Source ?? "", out var src) || !byId.TryGetValue(e.Target ?? "", out var dst))
                throw ValidationException.For("graph.edges", "Đường nối tới nút không tồn tại.");
            if (src.Id == dst.Id) throw ValidationException.For("graph.edges", $"Nút “{Label(src)}” không được nối vào chính nó.");
            if (dst.Type == Start) throw ValidationException.For("graph.edges", "Không được nối vào nút Bắt đầu.");
            if (src.Type is Approved or Rejected) throw ValidationException.For("graph.edges", $"Nút kết thúc “{Label(src)}” không có đường ra.");
            string? handle = null;
            if (src.Type is Condition or Parallel)
            {
                handle = e.SourceHandle;
                if ((src.Type == Parallel || handle != ElseHandle) && src.Branches!.All(b => b.Id != handle))
                    throw ValidationException.For("graph.edges", $"Đường ra của “{Label(src)}” không gắn với nhánh nào.");
            }
            edges.Add(new GraphEdge(src.Id, handle, dst.Id));
        }
        foreach (var g in edges.GroupBy(e => (e.Source, e.SourceHandle)))
            if (g.Count() > 1) throw ValidationException.For("graph.edges", $"“{Label(byId[g.Key.Source])}” có nhiều hơn một đường ra cho cùng một nhánh.");
        foreach (var n in nodes)
        {
            var outs = edges.Where(e => e.Source == n.Id).ToList();
            switch (n.Type)
            {
                case Start or Approval or Notify or Join when outs.Count == 0:
                    throw ValidationException.For("graph.edges", $"Nút “{Label(n)}” chưa nối tới bước tiếp theo.");
                case Condition or Parallel:
                    foreach (var b in n.Branches!)
                        if (outs.All(e => e.SourceHandle != b.Id))
                            throw ValidationException.For("graph.edges", $"Nhánh “{b.Label}” của “{Label(n)}” chưa nối tới bước tiếp theo.");
                    break;
            }
        }

        // reachability + topological order (Kahn; ties by position left→right, top→bottom so numbering follows the drawing)
        var start = nodes.Single(n => n.Type == Start);
        var reached = new HashSet<string> { start.Id };
        var queue = new Queue<string>([start.Id]);
        while (queue.Count > 0)
        {
            var from = queue.Dequeue();
            foreach (var e in edges.Where(e => e.Source == from))
                if (reached.Add(e.Target)) queue.Enqueue(e.Target);
        }
        if (nodes.FirstOrDefault(n => !reached.Contains(n.Id)) is { } orphan)
            throw ValidationException.For("graph", $"Nút “{Label(orphan)}” không nằm trên đường đi nào từ nút Bắt đầu.");

        var indegree = nodes.ToDictionary(n => n.Id, n => edges.Where(e => e.Target == n.Id).Select(e => e.Source).Distinct().Count());
        var ready = new List<GraphNode> { start };
        var order = new List<GraphNode>();
        while (ready.Count > 0)
        {
            var next = ready.OrderBy(n => n.X).ThenBy(n => n.Y).ThenBy(n => n.Id, StringComparer.Ordinal).First();
            ready.Remove(next);
            order.Add(next);
            foreach (var t in edges.Where(e => e.Source == next.Id).Select(e => e.Target).Distinct())
                if (--indegree[t] == 0) ready.Add(byId[t]);
        }
        if (order.Count != nodes.Count) throw ValidationException.For("graph", "Sơ đồ có vòng lặp – các đường nối phải đi theo một chiều tới nút kết thúc.");
        ValidateParallelRegions(nodes, edges, byId);

        return (new WorkflowGraph(nodes, edges), order.Where(n => n.Type == Approval).ToList());
    }

    /// <summary>
    /// Parallel regions (V095). For every parallel node: the nodes reached from its branches before a join form its region; every branch must meet at
    /// the same join, with no end node and no nested parallel node on the way, no branch wired straight into the join, and no edge from outside the
    /// region into it (so a join knows exactly which branches it waits for). Every join belongs to exactly one parallel node.
    /// </summary>
    private static void ValidateParallelRegions(List<GraphNode> nodes, List<GraphEdge> edges, Dictionary<string, GraphNode> byId)
    {
        var joinOwner = new Dictionary<string, string>();
        foreach (var p in nodes.Where(n => n.Type == Parallel))
        {
            var region = new HashSet<string>();
            var joins = new HashSet<string>();
            var queue = new Queue<string>();
            foreach (var e in edges.Where(e => e.Source == p.Id))
            {
                if (byId[e.Target].Type == Join)
                    throw ValidationException.For("graph.edges", $"Nhánh của “{Label(p)}” nối thẳng vào “{Label(byId[e.Target])}” – mỗi nhánh song song cần ít nhất một bước.");
                queue.Enqueue(e.Target);
            }
            while (queue.Count > 0)
            {
                var n = byId[queue.Dequeue()];
                if (n.Type == Join) { joins.Add(n.Id); continue; }
                if (!region.Add(n.Id)) continue;
                if (n.Type is Approved or Rejected)
                    throw ValidationException.For("graph", $"Các nhánh của “{Label(p)}” phải gặp nhau ở nút Gộp nhánh trước khi tới “{Label(n)}”.");
                if (n.Type == Parallel)
                    throw ValidationException.For("graph", $"Không đặt nút song song “{Label(n)}” bên trong nhánh của “{Label(p)}”.");
                foreach (var e in edges.Where(e => e.Source == n.Id)) queue.Enqueue(e.Target);
            }
            if (joins.Count != 1)
                throw ValidationException.For("graph", $"Các nhánh của “{Label(p)}” phải gộp về cùng một nút Gộp nhánh.");
            var join = joins.Single();
            foreach (var id in region)
                if (edges.FirstOrDefault(e => e.Target == id && e.Source != p.Id && !region.Contains(e.Source)) is { } outside)
                    throw ValidationException.For("graph.edges", $"“{Label(byId[id])}” thuộc nhánh song song của “{Label(p)}” nhưng có đường nối từ “{Label(byId[outside.Source])}” bên ngoài.");
            if (edges.FirstOrDefault(e => e.Target == join && !region.Contains(e.Source)) is { } stray)
                throw ValidationException.For("graph.edges", $"“{Label(byId[join])}” chỉ nhận đường nối từ các nhánh của “{Label(p)}” (không từ “{Label(byId[stray.Source])}”).");
            if (!joinOwner.TryAdd(join, p.Id))
                throw ValidationException.For("graph", $"“{Label(byId[join])}” đang gộp nhánh của nhiều nút song song.");
        }
        if (nodes.FirstOrDefault(n => n.Type == Join && !joinOwner.ContainsKey(n.Id)) is { } lone)
            throw ValidationException.For("graph", $"Nút “{Label(lone)}” không gộp nhánh của nút song song nào.");
    }

    /// <summary>
    /// The path a submission takes, given the subject values (pure – used by the engine at submission and by the simulation): a condition takes its
    /// first matching branch (or "else"), a parallel node takes all its branches. Steps are in a topological order (ties left→right, top→bottom).
    /// </summary>
    public static GraphRoute Route(WorkflowGraph graph, IReadOnlyDictionary<string, string?> subject)
    {
        var nodes = (graph.Nodes ?? []).ToDictionary(n => n.Id);
        var edges = graph.Edges ?? [];
        var visited = new Dictionary<string, RouteStep>();
        var taken = new List<RouteEdge>();
        var queue = new Queue<GraphNode>([nodes.Values.Single(n => n.Type == Start)]);
        var outcome = "APPROVED";
        string? stoppedAt = null;
        void Go(GraphNode from, GraphEdge e)
        {
            taken.Add(new(from.Id, e.Target));
            if (!visited.ContainsKey(e.Target) && queue.All(q => q.Id != e.Target)) queue.Enqueue(nodes[e.Target]);
        }
        while (queue.Count > 0 && stoppedAt is null)
        {
            var current = queue.Dequeue();
            if (visited.ContainsKey(current.Id)) continue;
            if (visited.Count > nodes.Count) throw new InvalidOperationException("Workflow graph has a cycle.");
            switch (current.Type)
            {
                case Approved: visited[current.Id] = new(current.Id, current.Type, Label(current), null); break;
                case Rejected:
                    visited[current.Id] = new(current.Id, current.Type, Label(current), null);
                    (outcome, stoppedAt) = ("REJECTED", Label(current));
                    break;
                case Condition:
                    var branch = current.Branches!.FirstOrDefault(b => WorkflowConditions.Evaluate(b.Conditions ?? [], subject).Ok);
                    var handle = branch?.Id ?? ElseHandle;
                    var edge = edges.FirstOrDefault(e => e.Source == current.Id && e.SourceHandle == handle);
                    visited[current.Id] = new(current.Id, current.Type, Label(current), branch?.Label ?? (edge is null ? null : "Trường hợp khác"));
                    if (edge is null) (outcome, stoppedAt) = ("NO_BRANCH", Label(current));
                    else Go(current, edge);
                    break;
                case Parallel:
                    visited[current.Id] = new(current.Id, current.Type, Label(current), null);
                    foreach (var b in current.Branches!)
                        if (edges.FirstOrDefault(e => e.Source == current.Id && e.SourceHandle == b.Id) is { } be) Go(current, be);
                    break;
                default:
                    visited[current.Id] = new(current.Id, current.Type, Label(current), null);
                    Go(current, edges.First(e => e.Source == current.Id));
                    break;
            }
        }
        var used = taken.Distinct().Where(e => visited.ContainsKey(e.Source) && visited.ContainsKey(e.Target)).ToList();
        // topological order of the visited nodes along the taken edges
        var indegree = visited.Keys.ToDictionary(id => id, id => used.Count(e => e.Target == id));
        var ready = visited.Keys.Where(id => indegree[id] == 0).Select(id => nodes[id]).ToList();
        var steps = new List<RouteStep>();
        while (ready.Count > 0)
        {
            var next = ready.OrderBy(n => n.X).ThenBy(n => n.Y).ThenBy(n => n.Id, StringComparer.Ordinal).First();
            ready.Remove(next);
            steps.Add(visited[next.Id]);
            foreach (var e in used.Where(e => e.Source == next.Id))
                if (--indegree[e.Target] == 0) ready.Add(nodes[e.Target]);
        }
        return new(steps, outcome, stoppedAt, used);
    }
}
