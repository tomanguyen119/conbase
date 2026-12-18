using System.Globalization;
using System.Text.Json;
using Conbase.Shared;

namespace Conbase.Application.Workflow;

/// <summary>A field a step condition may read. Type: number | project | department | enum.</summary>
public sealed record ConditionField(string Field, string Label, string Type, IReadOnlyList<ConditionOption>? Options = null);
public sealed record ConditionOption(string Value, string Label);

/// <summary>One clause of a step condition: <c>field operator values</c>. Operators: eq, ne, gt, ge, lt, le, in. Clauses are combined with AND.</summary>
public sealed record StepCondition(string Field, string Operator, IReadOnlyList<string> Values);

/// <summary>
/// Safe, whitelisted step conditions (no expression language, no code execution): a closed list of fields – the document amount, its project,
/// the requester's department and the fields a document handler declares in <see cref="IWorkflowDocumentHandler.ConditionFields"/> – compared with
/// a closed list of operators. Validated when the definition is saved; evaluated on the subject snapshot captured at submission.
/// </summary>
public static class WorkflowConditions
{
    public const string Amount = "amount";
    public const string ProjectId = "projectId";
    public const string RequesterDepartmentId = "requesterDepartmentId";
    public const int MaxClauses = 10;
    public const int MaxValues = 50;

    public static readonly IReadOnlyList<ConditionField> BuiltIn =
    [
        new(Amount, "Giá trị chứng từ", "number"),
        new(ProjectId, "Dự án", "project"),
        new(RequesterDepartmentId, "Phòng ban người trình", "department"),
    ];

    private static readonly Dictionary<string, string> OperatorText = new()
    {
        ["eq"] = "=", ["ne"] = "≠", ["gt"] = ">", ["ge"] = "≥", ["lt"] = "<", ["le"] = "≤", ["in"] = "thuộc",
    };

    public static IReadOnlyList<string> OperatorsFor(string type) =>
        type == "number" ? ["eq", "ne", "gt", "ge", "lt", "le", "in"] : ["eq", "ne", "in"];

    /// <summary>Checks the clauses against the allowed fields and normalises the values (invariant numbers, ids as integers). Throws 400.</summary>
    public static IReadOnlyList<StepCondition> Validate(IReadOnlyList<StepCondition>? input, IReadOnlyList<ConditionField> fields, string path = "steps.conditions")
    {
        if (input is null || input.Count == 0) return [];
        if (input.Count > MaxClauses) throw ValidationException.For(path, $"Tối đa {MaxClauses} điều kiện mỗi bước.");
        var result = new List<StepCondition>();
        foreach (var c in input)
        {
            var field = fields.FirstOrDefault(f => f.Field == c?.Field)
                ?? throw ValidationException.For(path, $"Trường điều kiện '{c?.Field}' không được hỗ trợ cho loại chứng từ này.");
            var op = (c!.Operator ?? "").Trim().ToLowerInvariant();
            if (!OperatorsFor(field.Type).Contains(op)) throw ValidationException.For(path, $"Toán tử '{c.Operator}' không dùng được với “{field.Label}”.");
            var raw = (c.Values ?? []).Select(v => (v ?? "").Trim()).Where(v => v.Length > 0).Distinct().ToList();
            if (raw.Count == 0) throw ValidationException.For(path, $"Nhập giá trị cho điều kiện “{field.Label}”.");
            if (op != "in" && raw.Count != 1) throw ValidationException.For(path, $"Điều kiện “{field.Label}” chỉ nhận một giá trị (dùng “thuộc” cho nhiều giá trị).");
            if (raw.Count > MaxValues) throw ValidationException.For(path, $"Tối đa {MaxValues} giá trị mỗi điều kiện.");
            var values = new List<string>();
            foreach (var v in raw)
            {
                switch (field.Type)
                {
                    case "number":
                        if (!decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) || d < 0 || d > 1_000_000_000_000_000m)
                            throw ValidationException.For(path, $"“{field.Label}”: '{v}' không phải số hợp lệ.");
                        values.Add(d.ToString(CultureInfo.InvariantCulture));
                        break;
                    case "project" or "department":
                        if (!long.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
                            throw ValidationException.For(path, $"“{field.Label}”: mã không hợp lệ.");
                        values.Add(id.ToString(CultureInfo.InvariantCulture));
                        break;
                    default: // enum
                        if (field.Options is null || field.Options.All(o => o.Value != v))
                            throw ValidationException.For(path, $"“{field.Label}”: giá trị '{v}' không hợp lệ.");
                        values.Add(v);
                        break;
                }
            }
            result.Add(new StepCondition(field.Field, op, values.Distinct().ToList()));
        }
        return result;
    }

    /// <summary>True when every clause holds. A missing value satisfies only "≠". Returns the first clause that failed.</summary>
    public static (bool Ok, StepCondition? Failed) Evaluate(IReadOnlyList<StepCondition> conditions, IReadOnlyDictionary<string, string?> subject)
    {
        foreach (var c in conditions)
            if (!Holds(c, subject.TryGetValue(c.Field, out var v) ? v : null)) return (false, c);
        return (true, null);
    }

    public static bool Holds(StepCondition c, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return c.Operator == "ne";
        var numeric = decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var n);
        bool Eq(string v) => numeric && decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var x) ? n == x : string.Equals(value, v, StringComparison.Ordinal);
        int? Cmp() => numeric && decimal.TryParse(c.Values[0], NumberStyles.Number, CultureInfo.InvariantCulture, out var x) ? n.CompareTo(x) : null;
        return c.Operator switch
        {
            "eq" => Eq(c.Values[0]),
            "ne" => !Eq(c.Values[0]),
            "in" => c.Values.Any(Eq),
            "gt" => Cmp() is > 0,
            "ge" => Cmp() is >= 0,
            "lt" => Cmp() is < 0,
            "le" => Cmp() is <= 0,
            _ => false,
        };
    }

    /// <summary>Readable form, e.g. "Giá trị chứng từ ≥ 50.000.000 và Dự án thuộc {A, B}". <paramref name="name"/> resolves ids (field, id) to names.</summary>
    public static string? Describe(IReadOnlyList<StepCondition> conditions, IReadOnlyList<ConditionField> fields, Func<string, string, string?>? name = null)
    {
        if (conditions.Count == 0) return null;
        return string.Join(" và ", conditions.Select(c =>
        {
            var f = fields.FirstOrDefault(x => x.Field == c.Field);
            string Show(string v) => f?.Type switch
            {
                "number" => FormatNumber(decimal.Parse(v, CultureInfo.InvariantCulture)),
                "enum" => f.Options?.FirstOrDefault(o => o.Value == v)?.Label ?? v,
                "project" or "department" => name?.Invoke(c.Field, v) ?? $"#{v}",
                _ => v,
            };
            var values = c.Operator == "in" ? "{" + string.Join(", ", c.Values.Select(Show)) + "}" : Show(c.Values[0]);
            return $"{f?.Label ?? c.Field} {OperatorText.GetValueOrDefault(c.Operator, c.Operator)} {values}";
        }));
    }

    /// <summary>Vietnamese grouping (dot for thousands, comma for decimals) without depending on the server's ICU data.</summary>
    public static string FormatNumber(decimal d)
    {
        var s = d.ToString("#,##0.####", CultureInfo.InvariantCulture);
        return s.Replace(',', '\u0001').Replace('.', ',').Replace('\u0001', '.');
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string? Serialize(IReadOnlyList<StepCondition> conditions) => conditions.Count == 0 ? null : JsonSerializer.Serialize(conditions, Json);

    public static IReadOnlyList<StepCondition> Parse(string? json) =>
        string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<StepCondition>>(json, Json) ?? [];

    public static string SerializeSubject(IReadOnlyDictionary<string, string?> subject) => JsonSerializer.Serialize(subject, Json);

    public static IReadOnlyDictionary<string, string?> ParseSubject(string? json) =>
        string.IsNullOrWhiteSpace(json) ? new Dictionary<string, string?>() : JsonSerializer.Deserialize<Dictionary<string, string?>>(json, Json) ?? new();
}

/// <summary>Pure rules of the engine, kept apart for unit tests.</summary>
public static class WorkflowRules
{
    public static readonly string[] ApprovalModes = ["ANY", "ALL", "QUORUM"];
    public const int MaxManagerLevel = 5;

    /// <summary>Whether a step is complete after an approval: ANY – one approval; ALL – nobody left pending; QUORUM – n approvals.</summary>
    public static bool StepComplete(string mode, int? quorum, int approved, int pending) => mode switch
    {
        "ALL" => pending == 0,
        "QUORUM" => approved >= (quorum ?? 1),
        _ => approved >= 1,
    };

    /// <summary>How many approvals the step needs given its resolved approvers.</summary>
    public static int Required(string mode, int? quorum, int approvers) => mode switch
    {
        "ALL" => approvers,
        "QUORUM" => quorum ?? 1,
        _ => 1,
    };

    /// <summary>
    /// Line manager of level n: walking up the submitter's department tree (closest first), the n-th distinct active head that is not the submitter.
    /// Level 1 equals REQUESTER_MANAGER (the head of their department, or the first head above when they head it themselves).
    /// </summary>
    public static long? LineManagerAt(IEnumerable<long> headsClosestFirst, long requester, int level)
    {
        if (level < 1) return null;
        var seen = new HashSet<long>();
        foreach (var h in headsClosestFirst)
        {
            if (h == requester || !seen.Add(h)) continue;
            if (seen.Count == level) return h;
        }
        return null;
    }
}
