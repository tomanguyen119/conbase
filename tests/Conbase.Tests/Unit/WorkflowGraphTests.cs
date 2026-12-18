using Conbase.Application.Workflow;
using Conbase.Shared;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>V094 – approval workflows drawn as a diagram: structural validation, step numbering and the route a submission takes.</summary>
public class WorkflowGraphTests
{
    private static readonly IReadOnlyList<ConditionField> Fields =
    [
        .. WorkflowConditions.BuiltIn,
        new ConditionField("estimateType", "Loại dự toán", "enum", [new("TENDER", "Dự thầu"), new("BUDGET", "Ngân sách"), new("REVISED", "Điều chỉnh")]),
    ];

    private static StepInput Step() => new(0, "x", "ANY", "DEPARTMENT_HEAD", null, null, null, 24, true, null);
    private static GraphNode N(string id, string type, double x, double y = 0, string? name = null) => type switch
    {
        GraphRules.Approval => new(id, type, x, y, name ?? id, Step()),
        _ => new(id, type, x, y, name),
    };
    private static GraphNode Cond(string id, double x, params GraphBranch[] branches) => new(id, GraphRules.Condition, x, 0, id, Branches: branches);
    private static GraphBranch B(string id, string field, string op, params string[] values) => new(id, id, [new StepCondition(field, op, values)]);
    private static GraphEdge E(string s, string t, string? h = null) => new(s, h, t);

    /// <summary>start → c (big: amount ≥ 1000 → a2 → a3 | budget: type = BUDGET → a3 | else → a1) ; a1 → ok ; a3 → ok.</summary>
    private static WorkflowGraph Sample() => new(
    [
        N("s", "start", 0), Cond("c", 100, B("big", "amount", "ge", "1000"), B("budget", "estimateType", "eq", "BUDGET")),
        N("a1", "approval", 200, 300), N("a2", "approval", 200, 0), N("a3", "approval", 300), N("ok", "approved", 400),
        N("n", "notify", 250, 300) with { Notify = new GraphNotify(true, null, null, null) },
    ],
    [E("s", "c"), E("c", "a2", "big"), E("c", "a3", "budget"), E("c", "a1", "else"), E("a2", "a3"), E("a3", "ok"), E("a1", "n"), E("n", "ok")]);

    /// <summary><see cref="Sample"/> without the else branch (a1, n); <paramref name="elseTo"/> = where "else" goes instead (null = not connected).</summary>
    private static WorkflowGraph WithoutElse(string? elseTo)
    {
        var g = Sample();
        var nodes = g.Nodes!.Where(n => n.Id is not ("a1" or "n")).ToList();
        var edges = g.Edges!.Where(e => e.SourceHandle != "else" && e.Source is not ("a1" or "n")).ToList();
        if (elseTo is not null) { nodes.Add(N(elseTo, "rejected", 400, 500)); edges.Add(E("c", elseTo, "else")); }
        return new(nodes, edges);
    }

    private static Dictionary<string, string?> Subject(decimal amount, string type) => new() { ["amount"] = amount.ToString(System.Globalization.CultureInfo.InvariantCulture), ["estimateType"] = type };

    [Fact]
    public void Steps_are_numbered_in_diagram_order_so_numbers_grow_along_every_path()
    {
        var (graph, order) = GraphRules.Validate(Sample(), Fields);
        // a2 and a1 become ready together (same x): top first; a3 waits for both of its inputs
        Assert.Equal(["a2", "a1", "a3"], order.Select(n => n.Id));
        Assert.Equal(7, graph.Nodes!.Count);
        Assert.All(order, n => Assert.Equal(n.Name, n.Step!.StepName));
    }

    [Theory]
    [InlineData(5000, "TENDER", "big", "s,c,a2,a3,ok", "APPROVED")]
    [InlineData(10, "BUDGET", "budget", "s,c,a3,ok", "APPROVED")]
    [InlineData(10, "TENDER", "Trường hợp khác", "s,c,a1,n,ok", "APPROVED")]
    public void The_first_matching_branch_is_taken_otherwise_else(decimal amount, string type, string branch, string path, string outcome)
    {
        var (graph, _) = GraphRules.Validate(Sample(), Fields);
        var route = GraphRules.Route(graph, Subject(amount, type));
        Assert.Equal(path, string.Join(",", route.Steps.Select(s => s.NodeId)));
        Assert.Equal(branch, route.Steps.Single(s => s.Type == "condition").Branch);
        Assert.Equal(outcome, route.Outcome);
    }

    [Fact]
    public void A_rejected_end_or_a_missing_else_stops_the_route()
    {
        var (graph, _) = GraphRules.Validate(WithoutElse("no"), Fields);
        var rejected = GraphRules.Route(graph, Subject(10, "TENDER"));
        Assert.Equal(("REJECTED", "no"), (rejected.Outcome, rejected.Steps[^1].NodeId));
        Assert.Equal("APPROVED", GraphRules.Route(graph, Subject(10, "BUDGET")).Outcome);

        var (g2, _) = GraphRules.Validate(WithoutElse(null), Fields);
        var r = GraphRules.Route(g2, Subject(10, "TENDER"));
        Assert.Equal(("NO_BRANCH", "c"), (r.Outcome, r.StoppedAt));
    }

    public static TheoryData<string, Func<WorkflowGraph, WorkflowGraph>, string> Broken => new()
    {
        { "cycle", g => g with { Edges = [.. g.Edges!.Where(e => e.Source != "a3"), E("a3", "a2")] }, "vòng lặp" },
        { "orphan", g => g with { Nodes = [.. g.Nodes!, N("z", "approved", 900)] }, "không nằm trên đường đi" },
        { "branch without edge", g => g with { Edges = g.Edges!.Where(e => e.SourceHandle != "budget").ToList() }, "Nhánh “budget”" },
        { "approval without output", g => g with { Edges = g.Edges!.Where(e => e.Source != "a3").ToList() }, "chưa nối tới bước tiếp theo" },
        { "two starts", g => g with { Nodes = [.. g.Nodes!, N("s2", "start", -100)] }, "đúng một nút Bắt đầu" },
        { "no approved end", g => g with { Nodes = g.Nodes!.Select(n => n.Id == "ok" ? n with { Type = "rejected" } : n).ToList() }, "nút Đã duyệt" },
        { "edge out of an end", g => g with { Edges = [.. g.Edges!, E("ok", "a1")] }, "không có đường ra" },
        { "edge into start", g => g with { Edges = [.. g.Edges!, E("a1", "s")] }, "nút Bắt đầu" },
        { "two outputs", g => g with { Edges = [.. g.Edges!, E("a2", "ok")] }, "nhiều hơn một đường ra" },
        { "unknown handle", g => g with { Edges = [.. g.Edges!, E("c", "ok", "nope")] }, "không gắn với nhánh" },
        { "unknown node", g => g with { Edges = [.. g.Edges!, E("a1", "ghost")] }, "không tồn tại" },
        { "bad id", g => g with { Nodes = g.Nodes!.Select(n => n.Id == "a1" ? n with { Id = "a 1" } : n).ToList() }, "Mã nút" },
        { "bad type", g => g with { Nodes = g.Nodes!.Select(n => n.Id == "a1" ? n with { Type = "script" } : n).ToList() }, "Loại nút" },
        { "branch without clause", g => g with { Nodes = g.Nodes!.Select(n => n.Id == "c" ? n with { Branches = [new GraphBranch("big", "big", [])] } : n).ToList() }, "chưa có điều kiện" },
        { "field not allowed", g => g with { Nodes = g.Nodes!.Select(n => n.Id == "c" ? n with { Branches = [B("big", "salary", "ge", "1")] } : n).ToList() }, "không được hỗ trợ" },
        { "notify without recipient", g => g with { Nodes = g.Nodes!.Select(n => n.Id == "n" ? n with { Notify = new GraphNotify(false, null, null, null) } : n).ToList() }, "người nhận" },
        { "approval without approver", g => g with { Nodes = g.Nodes!.Select(n => n.Id == "a1" ? n with { Step = null } : n).ToList() }, "người duyệt" },
        { "infinite coordinate", g => g with { Nodes = g.Nodes!.Select(n => n.Id == "a1" ? n with { X = double.NaN } : n).ToList() }, "Tọa độ" },
    };

    [Theory]
    [MemberData(nameof(Broken))]
    public void Broken_diagrams_are_refused_with_a_readable_message(string defect, Func<WorkflowGraph, WorkflowGraph> breakIt, string message)
    {
        var ex = Assert.Throws<ValidationException>(() => GraphRules.Validate(breakIt(Sample()), Fields));
        Assert.False(string.IsNullOrEmpty(defect));
        Assert.Contains(message, ex.Message);
    }

    [Fact]
    public void Step_conditions_and_thresholds_inside_a_diagram_are_dropped_conditions_live_in_condition_nodes()
    {
        var g = Sample();
        g = g with { Nodes = g.Nodes!.Select(n => n.Id == "a1" ? n with { Step = Step() with { MinAmount = 5, Conditions = [new("amount", "ge", ["1"])] } } : n).ToList() };
        var (_, order) = GraphRules.Validate(g, Fields);
        var a1 = order.Single(n => n.Id == "a1").Step!;
        Assert.Null(a1.MinAmount);
        Assert.Empty(a1.Conditions!);
    }
}
