using System.Globalization;
using System.Text;

namespace Conbase.Application.Construction;

/// <summary>
/// V069 WBS_CODE_PATTERN: how the next WBS code is suggested, per company. Example <c>{PROJECT}-GD{L1:00}-{L2:00}-{L3:000}</c>:
/// level 1 = "DA-001-GD01", level 2 = parent code + "-" + "01", level 3 = parent code + "-" + "001". Tokens: <c>{PROJECT}</c> (project code, only before
/// L1), <c>{L1}</c> … <c>{L10}</c> in order (optional <c>:000</c> = zero-padded width, default 2). Between tokens only letters, digits and <c>. - _ /</c>.
/// Items deeper than the last level token fall back to "parent code + .NN". The user can always type another code (uniqueness is checked as before).
/// </summary>
public static class WbsCodePattern
{
    public const int MaxLength = 100;

    private sealed record Level(string Separator, int Width);
    private sealed record Parsed(string Prefix, IReadOnlyList<Level> Levels);

    /// <summary>Null when valid, else the reason in Vietnamese.</summary>
    public static string? Validate(string? pattern) => Parse(pattern, out _);

    private static string? Parse(string? pattern, out Parsed? parsed)
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(pattern)) return "Nhập mẫu mã.";
        if (pattern.Length > MaxLength) return $"Mẫu tối đa {MaxLength} ký tự.";
        var prefix = new StringBuilder();
        var levels = new List<Level>();
        var literal = new StringBuilder();
        for (var i = 0; i < pattern.Length;)
        {
            var c = pattern[i];
            if (c == '{')
            {
                var end = pattern.IndexOf('}', i);
                if (end < 0) return "Thiếu dấu } đóng.";
                var token = pattern[(i + 1)..end];
                if (token == "PROJECT")
                {
                    if (levels.Count > 0) return "{PROJECT} chỉ đặt trước {L1}.";
                    prefix.Append(literal).Append("{PROJECT}");
                    literal.Clear();
                }
                else if (token.Length >= 2 && token[0] == 'L')
                {
                    var parts = token[1..].Split(':');
                    if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n != levels.Count + 1 || n > 10)
                        return $"Mã cấp phải theo thứ tự {{L1}}, {{L2}}… (gặp {{{token}}}).";
                    var width = 2;
                    if (parts.Length > 2) return $"Định dạng {{{token}}} không hợp lệ.";
                    if (parts.Length == 2)
                    {
                        if (parts[1].Length is < 1 or > 6 || parts[1].Any(ch => ch != '0')) return $"Độ dài số của {{{token}}} viết bằng 1–6 chữ số 0, ví dụ {{L1:000}}.";
                        width = parts[1].Length;
                    }
                    if (levels.Count == 0) { prefix.Append(literal); levels.Add(new Level("", width)); }
                    else
                    {
                        if (literal.Length == 0) return $"Cần ký tự phân cách trước {{{token}}} (ví dụ - hoặc .).";
                        levels.Add(new Level(literal.ToString(), width));
                    }
                    literal.Clear();
                }
                else return $"Không hiểu {{{token}}} – chỉ dùng {{PROJECT}} và {{L1}}…{{L10}}.";
                i = end + 1;
                continue;
            }
            if (!(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or '/')) return $"Ký tự “{c}” không dùng được trong mã (chỉ chữ, số và . - _ /).";
            literal.Append(c);
            i++;
        }
        if (levels.Count == 0) return "Mẫu cần ít nhất {L1}.";
        if (literal.Length > 0) return "Không đặt ký tự sau mã cấp cuối cùng.";
        parsed = new Parsed(prefix.ToString(), levels);
        return null;
    }

    /// <summary>
    /// The next free code for a new child of <paramref name="parentId"/> (null = top level), or null when the pattern does not cover that level (the
    /// caller then uses the default suggestion). <paramref name="nodes"/> = the project's current items.
    /// </summary>
    public static string? Suggest(string pattern, string projectCode, IReadOnlyList<WbsNode> nodes, long? parentId)
    {
        if (Parse(pattern, out var p) is not null || p is null) return null;
        var parent = parentId is { } pid ? nodes.FirstOrDefault(n => n.Id == pid) : null;
        if (parentId is not null && parent is null) return null;
        var level = parent is null ? 1 : parent.Level + 1;
        if (level > p.Levels.Count) return null;
        var spec = p.Levels[level - 1];
        var head = parent is null ? p.Prefix.Replace("{PROJECT}", projectCode, StringComparison.Ordinal) : parent.WbsCode + spec.Separator;
        var taken = nodes.Select(n => n.WbsCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var max = 0;
        foreach (var code in nodes.Where(n => n.ParentId == parentId).Select(n => n.WbsCode))
        {
            if (!code.StartsWith(head, StringComparison.OrdinalIgnoreCase)) continue;
            var tail = code[head.Length..];
            if (tail.Length is > 0 and <= 9 && tail.All(char.IsAsciiDigit)) max = Math.Max(max, int.Parse(tail, CultureInfo.InvariantCulture));
        }
        for (var n = max + 1; n < max + 10_000; n++)
        {
            var code = head + n.ToString(new string('0', spec.Width), CultureInfo.InvariantCulture);
            if (code.Length > 50) return null;
            if (!taken.Contains(code)) return code;
        }
        return null;
    }
}
