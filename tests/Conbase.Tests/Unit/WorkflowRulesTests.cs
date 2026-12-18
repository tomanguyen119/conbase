using Conbase.Application.Workflow;
using Conbase.Shared;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>V093 – pure rules of the approval engine: whitelisted step conditions, line manager of level n, ANY / ALL / QUORUM completion.</summary>
public class WorkflowRulesTests
{
    private static readonly IReadOnlyList<ConditionField> Fields =
    [
        .. WorkflowConditions.BuiltIn,
        new ConditionField("estimateType", "Loại dự toán", "enum", [new("TENDER", "Dự thầu"), new("BUDGET", "Ngân sách")]),
    ];

    private static StepCondition C(string field, string op, params string[] values) => new(field, op, values);
    private static Dictionary<string, string?> Subject(decimal amount, long? project = 7, string? type = "BUDGET", long? dept = 3) => new()
    {
        ["amount"] = amount.ToString(System.Globalization.CultureInfo.InvariantCulture), ["projectId"] = project?.ToString(),
        ["estimateType"] = type, ["requesterDepartmentId"] = dept?.ToString(),
    };

    [Theory]
    [InlineData("eq", "100", 100, true)]
    [InlineData("eq", "100.0", 100, true)]
    [InlineData("ne", "100", 100, false)]
    [InlineData("gt", "100", 100, false)]
    [InlineData("gt", "99.99", 100, true)]
    [InlineData("ge", "100", 100, true)]
    [InlineData("lt", "100", 100, false)]
    [InlineData("le", "100", 100, true)]
    [InlineData("lt", "50000000", 49_999_999.5, true)]
    public void Amount_comparisons(string op, string value, decimal amount, bool expected) =>
        Assert.Equal(expected, WorkflowConditions.Evaluate([C("amount", op, value)], Subject(amount)).Ok);

    [Fact]
    public void In_and_and_combination()
    {
        var conds = WorkflowConditions.Validate([C("estimateType", "in", "BUDGET", "TENDER"), C("projectId", "ne", "8"), C("amount", "ge", "1000")], Fields);
        Assert.True(WorkflowConditions.Evaluate(conds, Subject(1000)).Ok);
        var (ok, failed) = WorkflowConditions.Evaluate(conds, Subject(999));
        Assert.False(ok);
        Assert.Equal("amount", failed!.Field);
        Assert.False(WorkflowConditions.Evaluate(conds, Subject(5000, project: 8)).Ok);
        Assert.False(WorkflowConditions.Evaluate([C("estimateType", "in", "TENDER")], Subject(1)).Ok);
    }

    [Fact]
    public void Missing_value_only_satisfies_not_equal()
    {
        var s = Subject(10, project: null, dept: null);
        Assert.False(WorkflowConditions.Evaluate([C("projectId", "eq", "7")], s).Ok);
        Assert.False(WorkflowConditions.Evaluate([C("projectId", "in", "7", "8")], s).Ok);
        Assert.True(WorkflowConditions.Evaluate([C("projectId", "ne", "7")], s).Ok);
        Assert.False(WorkflowConditions.Evaluate([C("requesterDepartmentId", "eq", "3")], s).Ok);
        Assert.False(WorkflowConditions.Evaluate([C("unknownField", "eq", "3")], s).Ok);
    }

    [Theory]
    [InlineData("salary", "eq", "1")]          // field not whitelisted
    [InlineData("projectId", "gt", "1")]       // ordering operator on an id
    [InlineData("estimateType", "ge", "BUDGET")]
    [InlineData("estimateType", "eq", "DROP TABLE")] // enum value outside the options
    [InlineData("amount", "eq", "1e3")]        // not a plain number
    [InlineData("amount", "eq", "-5")]
    [InlineData("amount", "like", "5")]        // unknown operator
    [InlineData("projectId", "eq", "abc")]
    [InlineData("amount", "eq", "")]
    public void Validation_refuses_anything_outside_the_whitelist(string field, string op, string value) =>
        Assert.Throws<ValidationException>(() => WorkflowConditions.Validate([C(field, op, value)], Fields));

    [Fact]
    public void Validation_limits_and_normalises()
    {
        Assert.Throws<ValidationException>(() => WorkflowConditions.Validate([C("amount", "eq", "1", "2")], Fields)); // one value unless "in"
        Assert.Throws<ValidationException>(() => WorkflowConditions.Validate(Enumerable.Range(0, 11).Select(i => C("amount", "ge", $"{i}")).ToList(), Fields));
        var n = WorkflowConditions.Validate([C("amount", "GE", " 50000000.00 "), C("projectId", "in", "007", "7", "8")], Fields);
        Assert.Equal(("ge", "50000000.00"), (n[0].Operator, n[0].Values[0]));
        Assert.Equal(["7", "8"], n[1].Values); // ids normalised, duplicates removed
        Assert.Empty(WorkflowConditions.Validate(null, Fields));
    }

    [Fact]
    public void Readable_text_and_json_round_trip()
    {
        var conds = WorkflowConditions.Validate([C("amount", "ge", "50000000"), C("estimateType", "in", "BUDGET", "TENDER"), C("projectId", "eq", "7")], Fields);
        var text = WorkflowConditions.Describe(conds, Fields, (f, v) => f == "projectId" && v == "7" ? "DA-07 – Nhà xưởng" : null);
        Assert.Equal("Giá trị chứng từ ≥ 50.000.000 và Loại dự toán thuộc {Ngân sách, Dự thầu} và Dự án = DA-07 – Nhà xưởng", text);
        Assert.Null(WorkflowConditions.Describe([], Fields));
        var back = WorkflowConditions.Parse(WorkflowConditions.Serialize(conds));
        Assert.Equal(conds.Select(c => (c.Field, c.Operator, string.Join("|", c.Values))), back.Select(c => (c.Field, c.Operator, string.Join("|", c.Values))));
        Assert.Null(WorkflowConditions.Serialize([]));
        Assert.Equal("1.234.567,5", WorkflowConditions.FormatNumber(1_234_567.5m));
    }

    [Fact]
    public void Line_manager_levels_walk_up_distinct_heads()
    {
        // requester R = 1 in Phòng (head 2) ⊂ Ban (head 2 again) ⊂ Khối (head 3) ⊂ Công ty (head 4)
        long[] heads = [2, 2, 3, 4];
        Assert.Equal(2, WorkflowRules.LineManagerAt(heads, 1, 1));
        Assert.Equal(3, WorkflowRules.LineManagerAt(heads, 1, 2));
        Assert.Equal(4, WorkflowRules.LineManagerAt(heads, 1, 3));
        Assert.Null(WorkflowRules.LineManagerAt(heads, 1, 4));
        // the requester heads their own department → level 1 is the next head above (same as REQUESTER_MANAGER)
        Assert.Equal(3, WorkflowRules.LineManagerAt(heads, 2, 1));
        Assert.Equal(4, WorkflowRules.LineManagerAt(heads, 2, 2));
        Assert.Null(WorkflowRules.LineManagerAt([], 1, 1));
        Assert.Null(WorkflowRules.LineManagerAt(heads, 1, 0));
    }

    [Theory]
    [InlineData("ANY", null, 1, 2, true)]
    [InlineData("ANY", null, 0, 2, false)]
    [InlineData("ALL", null, 2, 1, false)]
    [InlineData("ALL", null, 3, 0, true)]
    [InlineData("QUORUM", 2, 1, 2, false)]
    [InlineData("QUORUM", 2, 2, 1, true)]
    [InlineData("QUORUM", 3, 3, 0, true)]
    [InlineData("QUORUM", 3, 2, 0, false)]
    public void Step_completion(string mode, int? quorum, int approved, int pending, bool complete) =>
        Assert.Equal(complete, WorkflowRules.StepComplete(mode, quorum, approved, pending));

    [Theory]
    [InlineData("ANY", null, 4, 1)]
    [InlineData("ALL", null, 4, 4)]
    [InlineData("QUORUM", 3, 4, 3)]
    public void Required_approvals(string mode, int? quorum, int approvers, int required) =>
        Assert.Equal(required, WorkflowRules.Required(mode, quorum, approvers));
}
