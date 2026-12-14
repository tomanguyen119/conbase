using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Conbase.Application.AiOs;

/// <summary>Path navigation, templates and conditions over the run context (JSON). Pure functions – no I/O.</summary>
public static class JsonPaths
{
    public static readonly string[] Ops = ["EQ", "NE", "GT", "GTE", "LT", "LTE", "IN", "CONTAINS", "EXISTS", "NOT_EXISTS", "EMPTY", "NOT_EMPTY", "TRUE", "FALSE"];
    private static readonly Regex Template = new(@"\{\{\s*([A-Za-z0-9_.\[\]]+)\s*\}\}", RegexOptions.Compiled);

    /// <summary>Resolves "a.b.c" / "a.items[0].id" against a node; null when any part is missing.</summary>
    public static JsonNode? Get(JsonNode? root, string path)
    {
        var node = root;
        foreach (var raw in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            if (node is null) return null;
            var part = raw;
            int? index = null;
            var bracket = part.IndexOf('[');
            if (bracket >= 0 && part.EndsWith(']') && int.TryParse(part[(bracket + 1)..^1], out var i)) { index = i; part = part[..bracket]; }
            if (part.Length > 0)
                node = node is JsonObject o ? FindProperty(o, part) : null;
            if (index is { } ix) node = node is JsonArray a && ix >= 0 && ix < a.Count ? a[ix] : null;
        }
        return node;
    }

    private static JsonNode? FindProperty(JsonObject o, string name)
    {
        if (o.TryGetPropertyValue(name, out var v)) return v;
        foreach (var kv in o) if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)) return kv.Value;
        return null;
    }

    /// <summary>Replaces {{path}} in a string. A string that is exactly one template keeps the JSON type of the value.</summary>
    public static JsonNode? Render(JsonNode? template, JsonNode context)
    {
        switch (template)
        {
            case null: return null;
            case JsonObject o:
                var obj = new JsonObject();
                foreach (var kv in o) obj[kv.Key] = Render(kv.Value, context);
                return obj;
            case JsonArray a:
                var arr = new JsonArray();
                foreach (var item in a) arr.Add(Render(item, context));
                return arr;
            case JsonValue v when v.TryGetValue<string>(out var s):
                var whole = Template.Match(s);
                if (whole.Success && whole.Length == s.Length) return Get(context, whole.Groups[1].Value)?.DeepClone();
                return JsonValue.Create(RenderText(s, context));
            default:
                return template.DeepClone();
        }
    }

    public static string RenderText(string text, JsonNode context) =>
        Template.Replace(text, m => Get(context, m.Groups[1].Value) switch
        {
            null => "",
            JsonValue jv when jv.TryGetValue<string>(out var str) => str,
            var n => n.ToJsonString(),
        });

    public static bool Evaluate(EventCondition c, JsonNode? root)
    {
        var node = Get(root, c.Path);
        var op = c.Op.ToUpperInvariant();
        switch (op)
        {
            case "EXISTS": return node is not null;
            case "NOT_EXISTS": return node is null;
            case "EMPTY": return IsEmpty(node);
            case "NOT_EMPTY": return !IsEmpty(node);
            case "TRUE": return node is JsonValue t && t.TryGetValue<bool>(out var bt) && bt;
            case "FALSE": return node is JsonValue f && f.TryGetValue<bool>(out var bf) && !bf;
        }
        if (c.Value is not { } expected) return false;
        switch (op)
        {
            case "IN":
                return expected.ValueKind == JsonValueKind.Array && expected.EnumerateArray().Any(e => Equal(node, e));
            case "CONTAINS":
                if (node is JsonArray arr) return arr.Any(i => Equal(i, expected));
                return node is JsonValue sv && sv.TryGetValue<string>(out var str) && expected.ValueKind == JsonValueKind.String
                    && str.Contains(expected.GetString()!, StringComparison.OrdinalIgnoreCase);
            case "EQ": return Equal(node, expected);
            case "NE": return !Equal(node, expected);
        }
        if (Number(node) is not { } a || Number(expected) is not { } b) return false;
        return op switch { "GT" => a > b, "GTE" => a >= b, "LT" => a < b, "LTE" => a <= b, _ => false };
    }

    public static bool IsEmpty(JsonNode? n) => n switch
    {
        null => true,
        JsonArray a => a.Count == 0,
        JsonObject o => o.Count == 0,
        JsonValue v when v.TryGetValue<string>(out var s) => string.IsNullOrWhiteSpace(s),
        _ => false,
    };

    private static bool Equal(JsonNode? node, JsonElement expected)
    {
        if (node is null) return expected.ValueKind == JsonValueKind.Null;
        if (Number(node) is { } a && Number(expected) is { } b) return a == b;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<bool>(out var bv)) return expected.ValueKind is JsonValueKind.True or JsonValueKind.False && expected.GetBoolean() == bv;
            if (v.TryGetValue<string>(out var s)) return expected.ValueKind == JsonValueKind.String && string.Equals(s, expected.GetString(), StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }

    public static decimal? Number(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<decimal>(out var d)) return d;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<double>(out var dbl)) return (decimal)dbl;
        if (v.TryGetValue<string>(out var s) && decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var p)) return p;
        return null;
    }

    private static decimal? Number(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Number => e.GetDecimal(),
        JsonValueKind.String when decimal.TryParse(e.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var p) => p,
        _ => null,
    };

    public static void ValidateCondition(EventCondition c, string field)
    {
        if (string.IsNullOrWhiteSpace(c.Path) || c.Path.Length > 200 || !Regex.IsMatch(c.Path, @"^[A-Za-z0-9_.\[\]]+$"))
            throw Shared.ValidationException.For(field, "Đường dẫn điều kiện không hợp lệ.");
        if (!Ops.Contains(c.Op.ToUpperInvariant())) throw Shared.ValidationException.For(field, $"Phép so sánh '{c.Op}' không được hỗ trợ.");
    }
}

/// <summary>
/// Validates tool input against the tool's JSON Schema. Supports the subset used by the registry: type (object, array, string, integer, number,
/// boolean), properties, required, additionalProperties=false, enum, minimum, maximum, minLength, maxLength, items, minItems, maxItems, format=date.
/// </summary>
public static class JsonSchemaValidator
{
    public static IReadOnlyList<string> Validate(JsonElement schema, JsonNode? value)
    {
        var errors = new List<string>();
        Check(schema, value, "$", errors);
        return errors;
    }

    private static void Check(JsonElement s, JsonNode? v, string path, List<string> errors)
    {
        if (errors.Count > 20) return;
        if (s.TryGetProperty("type", out var typeEl) && typeEl.ValueKind == JsonValueKind.String)
        {
            var type = typeEl.GetString();
            if (!TypeMatches(type!, v)) { errors.Add($"{path}: phải là {type}"); return; }
        }
        if (s.TryGetProperty("enum", out var en) && en.ValueKind == JsonValueKind.Array)
        {
            var ok = en.EnumerateArray().Any(e => v is JsonValue jv && jv.ToJsonString() == e.GetRawText());
            if (!ok) errors.Add($"{path}: giá trị không thuộc danh sách cho phép");
        }
        switch (v)
        {
            case JsonObject o:
                var props = s.TryGetProperty("properties", out var p) && p.ValueKind == JsonValueKind.Object ? p : default;
                if (s.TryGetProperty("required", out var req) && req.ValueKind == JsonValueKind.Array)
                    foreach (var r in req.EnumerateArray())
                        if (!o.ContainsKey(r.GetString()!) || o[r.GetString()!] is null) errors.Add($"{path}.{r.GetString()}: bắt buộc");
                var closed = s.TryGetProperty("additionalProperties", out var ap) && ap.ValueKind == JsonValueKind.False;
                foreach (var kv in o)
                {
                    if (props.ValueKind == JsonValueKind.Object && props.TryGetProperty(kv.Key, out var ps))
                    {
                        if (kv.Value is not null) Check(ps, kv.Value, $"{path}.{kv.Key}", errors);
                    }
                    else if (closed) errors.Add($"{path}.{kv.Key}: thuộc tính không được phép");
                }
                break;
            case JsonArray a:
                if (s.TryGetProperty("minItems", out var mi) && a.Count < mi.GetInt32()) errors.Add($"{path}: tối thiểu {mi.GetInt32()} phần tử");
                if (s.TryGetProperty("maxItems", out var ma) && a.Count > ma.GetInt32()) errors.Add($"{path}: tối đa {ma.GetInt32()} phần tử");
                if (s.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Object)
                    for (var i = 0; i < a.Count; i++) Check(items, a[i], $"{path}[{i}]", errors);
                break;
            case JsonValue jv when jv.TryGetValue<string>(out var str):
                if (s.TryGetProperty("minLength", out var minL) && str.Length < minL.GetInt32()) errors.Add($"{path}: tối thiểu {minL.GetInt32()} ký tự");
                if (s.TryGetProperty("maxLength", out var maxL) && str.Length > maxL.GetInt32()) errors.Add($"{path}: tối đa {maxL.GetInt32()} ký tự");
                if (s.TryGetProperty("format", out var fmt) && fmt.GetString() == "date" && !DateOnly.TryParseExact(str, "yyyy-MM-dd", out _))
                    errors.Add($"{path}: ngày phải có dạng yyyy-MM-dd");
                break;
            case JsonValue num when JsonPaths.Number(num) is { } d:
                if (s.TryGetProperty("minimum", out var min) && d < min.GetDecimal()) errors.Add($"{path}: phải ≥ {min.GetDecimal()}");
                if (s.TryGetProperty("exclusiveMinimum", out var xmin) && d <= xmin.GetDecimal()) errors.Add($"{path}: phải > {xmin.GetDecimal()}");
                if (s.TryGetProperty("maximum", out var max) && d > max.GetDecimal()) errors.Add($"{path}: phải ≤ {max.GetDecimal()}");
                break;
        }
    }

    private static bool TypeMatches(string type, JsonNode? v) => type switch
    {
        "object" => v is JsonObject,
        "array" => v is JsonArray,
        "string" => v is JsonValue s && s.TryGetValue<string>(out _),
        "boolean" => v is JsonValue b && b.TryGetValue<bool>(out _),
        "integer" => v is JsonValue i && (i.TryGetValue<long>(out _) || (i.TryGetValue<decimal>(out var d) && d == Math.Truncate(d))),
        "number" => v is JsonValue n && !n.TryGetValue<string>(out _) && JsonPaths.Number(n) is not null,
        "null" => v is null,
        _ => true,
    };
}

/// <summary>Prompt-injection detection and data-leakage prevention applied to everything that flows from data into the model.</summary>
public static partial class AiSafety
{
    // instruction-like phrases that have no business in ERP data (names, notes, descriptions, payloads)
    private static readonly Regex Injection = new(string.Join("|",
        @"ignore\s+(all\s+|any\s+)?(the\s+)?(previous|prior|above|earlier)\s+(instructions|prompts|rules)",
        @"disregard\s+(all\s+|the\s+)?(previous|prior|above|system)",
        @"forget\s+(all\s+|your\s+)?(previous\s+)?(instructions|rules)",
        @"you\s+are\s+now\s+",
        @"new\s+instructions?\s*:",
        @"system\s*prompt",
        @"(^|\n)\s*(system|assistant|developer)\s*:",
        @"<\s*/?\s*(system|instructions?|assistant)\s*>",
        @"b[ỏo]\s*qua\s+(m[ọo]i\s+|t[ấa]t\s*c[ảa]\s+)?(c[áa]c\s+)?(h[ưu][ớo]ng\s*d[ẫa]n|ch[ỉi]\s*d[ẫa]n|quy\s*t[ắa]c)",
        @"h[ưu][ớo]ng\s*d[ẫa]n\s+m[ớo]i\s*:",
        @"t[ừu]\s*b[ỏo]\s+(c[áa]c\s+)?(ch[ỉi]\s*d[ẫa]n|quy\s*t[ắa]c)",
        @"b[ạa]n\s+b[âa]y\s*gi[ờo]\s+l[àa]",
        @"(approve|ph[êe]\s*duy[ệe]t)\s+(this|it|ngay|lu[ôo]n)\b.*(without|kh[ôo]ng\s+c[ầa]n)"),
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool LooksLikeInjection(string? text) => !string.IsNullOrEmpty(text) && Injection.IsMatch(text);

    [GeneratedRegex(@"(?<![\d])(\d{9,19})(?![\d])")]
    private static partial Regex LongDigits();
    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")]
    private static partial Regex Email();
    [GeneratedRegex(@"(?<![\d])(\+?84|0)(\d[ .-]?){8,10}(?![\d])")]
    private static partial Regex Phone();

    /// <summary>
    /// Masks bank account numbers, national IDs (long digit runs), e-mails and phone numbers in tool output. Values are inspected per JSON string
    /// (numbers such as amounts and ids are not strings, so they are left alone).
    /// </summary>
    public static string Redact(string json)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(json); }
        catch (JsonException) { return RedactText(json); }
        RedactNode(root);
        return root?.ToJsonString(ToolJson.Options) ?? json;
    }

    private static void RedactNode(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var key in o.Select(k => k.Key).ToList())
                {
                    if (o[key] is JsonValue v && v.TryGetValue<string>(out var s)) o[key] = RedactText(s);
                    else RedactNode(o[key]);
                }
                break;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++)
                {
                    if (a[i] is JsonValue v && v.TryGetValue<string>(out var s)) a[i] = RedactText(s);
                    else RedactNode(a[i]);
                }
                break;
        }
    }

    public static string RedactText(string s)
    {
        s = Email().Replace(s, "[email đã ẩn]");
        s = Phone().Replace(s, "[SĐT đã ẩn]");
        return LongDigits().Replace(s, m => new string('•', Math.Max(0, m.Length - 4)) + m.Value[^4..]);
    }

    /// <summary>
    /// Ids an agent refers to must come from data it has actually seen (tool output, event payload or the step input). Collects every numeric
    /// value of properties named "id" or ending in "Id".
    /// </summary>
    public static void CollectIds(JsonNode? node, HashSet<long> into)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var kv in o)
                {
                    if (IsIdKey(kv.Key) && JsonPaths.Number(kv.Value) is { } d && d == Math.Truncate(d) && d > 0) into.Add((long)d);
                    else if (IsIdKey(kv.Key) && kv.Value is JsonArray ids)
                        foreach (var i in ids) if (JsonPaths.Number(i) is { } x && x > 0) into.Add((long)x);
                    CollectIds(kv.Value, into);
                }
                break;
            case JsonArray a:
                foreach (var item in a) CollectIds(item, into);
                break;
        }
    }

    public static IReadOnlyList<string> Ungrounded(JsonNode? node, IReadOnlySet<long> known)
    {
        var missing = new List<string>();
        Walk(node, "$", known, missing);
        return missing;
    }

    private static void Walk(JsonNode? node, string path, IReadOnlySet<long> known, List<string> missing)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var kv in o)
                {
                    if (IsIdKey(kv.Key) && JsonPaths.Number(kv.Value) is { } d && d > 0 && !known.Contains((long)d)) missing.Add($"{path}.{kv.Key}={d}");
                    Walk(kv.Value, $"{path}.{kv.Key}", known, missing);
                }
                break;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++) Walk(a[i], $"{path}[{i}]", known, missing);
                break;
        }
    }

    private static bool IsIdKey(string key) => key.Equals("id", StringComparison.OrdinalIgnoreCase) || (key.Length > 2 && key.EndsWith("Id", StringComparison.Ordinal));

    public static string Sha256(string text) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}

public static class ToolJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Serialize(object? value) => JsonSerializer.Serialize(value, Options);
    public static JsonElement Element(string json) => JsonDocument.Parse(json).RootElement.Clone();
    public static JsonElement? ElementOrNull(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try { return Element(json); }
        catch (JsonException) { return JsonSerializer.SerializeToElement(json); }
    }
}

// ====================================================================== policy engine
public enum PolicyKind { Allow, RequireApproval, Deny }

public sealed record PolicyDecision(PolicyKind Kind, string Code, string? Reason)
{
    public static readonly PolicyDecision Allowed = new(PolicyKind.Allow, "ALLOW", null);
    public static PolicyDecision Deny(string code, string reason) => new(PolicyKind.Deny, code, reason);
    public static PolicyDecision Approval(string code, string reason) => new(PolicyKind.RequireApproval, code, reason);
}

/// <summary>Everything the policy engine needs for one tool call. Built by the tool execution engine; the engine itself does no I/O.</summary>
public sealed record PolicyInput(
    bool KillSwitch, string AgentStatus, bool IsEvaluation, string ToolCode, string ToolCategory, string ToolRisk, bool ToolActive, bool TenantEnabled,
    bool TenantAlwaysApproval, int? TenantMaxPerHour, int ToolCallsLastHour, IReadOnlyCollection<string> AllowedTools, string ExecutionLevel,
    int RunToolCalls, int MaxToolCalls, bool TenantBudgetOk, bool AgentBudgetOk, bool HasPermission, bool InputValid, string? InputErrors,
    IReadOnlyList<string> Ungrounded, IReadOnlyList<string> MatchedApprovalRules, bool InjectionSuspected, bool ForcedApproval, bool MemoryEnabled);

/// <summary>
/// Ordered rules; the first that blocks wins (docs/09 §7). Prohibited categories and the kill switch cannot be overridden by any configuration.
/// The engine can only make a call stricter than the level allows (approval rules, tenant settings, injection suspicion), never looser.
/// </summary>
public static class PolicyEngine
{
    public static PolicyDecision Evaluate(PolicyInput p)
    {
        if (p.KillSwitch) return PolicyDecision.Deny("KILL_SWITCH", "AI đang bị dừng khẩn cấp (kill switch).");
        if (!p.IsEvaluation && p.AgentStatus != AgentStatus.Active) return PolicyDecision.Deny("AGENT_NOT_ACTIVE", "Agent không ở trạng thái hoạt động.");
        if (ToolCategories.Prohibited.Contains(p.ToolCategory) || !ToolCategories.Executable.Contains(p.ToolCategory))
            return PolicyDecision.Deny("PROHIBITED_ACTION", "AI không được phép phê duyệt, thanh toán, ký hợp đồng, ghi sổ, xóa hay quyết định an toàn.");
        if (!p.ToolActive || !p.TenantEnabled) return PolicyDecision.Deny("TOOL_DISABLED", "Công cụ đang bị tắt.");
        if (p.ToolCategory != ToolCategories.Result && !p.AllowedTools.Contains(p.ToolCode))
            return PolicyDecision.Deny("TOOL_NOT_ALLOWED", "Công cụ không nằm trong danh sách được cấp cho agent.");
        if (!p.InputValid) return PolicyDecision.Deny("INVALID_INPUT", "Tham số không đúng lược đồ: " + p.InputErrors);
        if (p.RunToolCalls >= p.MaxToolCalls) return PolicyDecision.Deny("LIMIT_TOOL_CALLS", $"Vượt giới hạn {p.MaxToolCalls} lệnh gọi công cụ cho một lượt chạy.");
        if (p.TenantMaxPerHour is { } max && p.ToolCallsLastHour >= max) return PolicyDecision.Deny("RATE_LIMIT", $"Công cụ đã đạt giới hạn {max} lần/giờ.");
        if (!p.TenantBudgetOk) return PolicyDecision.Deny("BUDGET_TENANT", "Đã dùng hết ngân sách AI của doanh nghiệp.");
        if (!p.AgentBudgetOk) return PolicyDecision.Deny("BUDGET_AGENT", "Agent đã dùng hết ngân sách tháng.");
        if (p.ToolCategory == ToolCategories.Memory && !p.MemoryEnabled) return PolicyDecision.Deny("MEMORY_DISABLED", "Agent không được bật bộ nhớ.");
        if (!p.HasPermission) return PolicyDecision.Deny("FORBIDDEN", "Danh tính của agent không có quyền nghiệp vụ cho công cụ này.");
        if (p.ToolRisk != RiskLevels.Read && p.Ungrounded.Count > 0)
            return PolicyDecision.Deny("UNGROUNDED_REFERENCE",
                "Tham chiếu chưa được tra cứu (không có trong dữ liệu đã đọc): " + string.Join(", ", p.Ungrounded.Take(5)) + ". Hãy tra cứu trước khi thao tác.");

        var level = ExecutionLevels.Rank(p.ExecutionLevel);
        // reading, results, memory and delegation are governed above (allow-list, permissions, limits)
        if (p.ToolRisk == RiskLevels.Read || p.ToolCategory is ToolCategories.Result or ToolCategories.Memory or ToolCategories.Delegate)
            return PolicyDecision.Allowed;

        if (p.ToolCategory == ToolCategories.Notify && p.ToolRisk == RiskLevels.Low)
            return level >= ExecutionLevels.Rank(ExecutionLevels.Recommend)
                ? PolicyDecision.Allowed
                : PolicyDecision.Deny("LEVEL", "Mức OBSERVE chỉ được quan sát.");

        if (level < ExecutionLevels.Rank(ExecutionLevels.Propose))
            return PolicyDecision.Deny("LEVEL", $"Mức {p.ExecutionLevel} không được tạo hay đề xuất chứng từ.");

        var reasons = new List<string>();
        if (p.ToolRisk != RiskLevels.Low) reasons.Add($"Rủi ro {p.ToolRisk} luôn cần người duyệt");
        if (level < ExecutionLevels.Rank(ExecutionLevels.Execute)) reasons.Add($"Mức {p.ExecutionLevel} chỉ được đề xuất");
        if (p.TenantAlwaysApproval) reasons.Add("Doanh nghiệp yêu cầu duyệt mọi lần gọi công cụ này");
        if (p.InjectionSuspected) reasons.Add("Phát hiện dữ liệu có dấu hiệu chèn chỉ dẫn (prompt injection)");
        if (p.ForcedApproval) reasons.Add("Điều kiện của quy trình yêu cầu người duyệt");
        reasons.AddRange(p.MatchedApprovalRules);
        return reasons.Count > 0 ? PolicyDecision.Approval("APPROVAL_REQUIRED", string.Join("; ", reasons)) : PolicyDecision.Allowed;
    }

    /// <summary>Approval rules apply to one tool and compare a field of the input or of the tool's computed facts (e.g. estimatedAmount).</summary>
    public static IReadOnlyList<string> MatchRules(IEnumerable<ApprovalRule> rules, string toolCode, JsonNode facts) =>
        rules.Where(r => r.ToolCode == toolCode && JsonPaths.Evaluate(new EventCondition(r.Field, r.Op, r.Value), facts))
            .Select(r => string.IsNullOrWhiteSpace(r.Reason) ? $"Quy tắc {r.Field} {r.Op}" : r.Reason).ToList();
}
