using System.Globalization;

namespace Conbase.Application.Analytics.Semantic;

/// <summary>
/// Business-formula language of the KPI registry. A formula is parsed into a small AST and evaluated in decimal arithmetic over the
/// values of other measures – it is never translated to SQL and never executed as code. Grammar:
/// <code>
/// expr    := or
/// or      := and ("OR" and)*
/// and     := cmp ("AND" cmp)*
/// cmp     := add (("=" | "&lt;&gt;" | "&lt;" | "&lt;=" | "&gt;" | "&gt;=") add)?
/// add     := mul (("+" | "-") mul)*
/// mul     := unary (("*" | "/") unary)*
/// unary   := "-" unary | "NOT" unary | primary
/// primary := number | "[" MEASURE_CODE "]" | FUNC "(" expr ("," expr)* ")" | "(" expr ")"
/// </code>
/// Functions: IF, ROUND, ABS, MIN, MAX, COALESCE, DIVIDE (safe division) and PCT (a / b × 100, safe).
/// Null propagates (unknown stays unknown); a division by zero gives null, never 0 and never an exception.
/// </summary>
public static class Formula
{
    public const int MaxLength = 1000, MaxDepth = 30, MaxNodes = 200;

    public static readonly IReadOnlyDictionary<string, (int Min, int Max, string Help)> Functions = new Dictionary<string, (int, int, string)>(StringComparer.Ordinal)
    {
        ["IF"] = (3, 3, "IF(điều kiện, giá trị khi đúng, giá trị khi sai)"),
        ["ROUND"] = (1, 2, "ROUND(giá trị, số chữ số thập phân)"),
        ["ABS"] = (1, 1, "ABS(giá trị)"),
        ["MIN"] = (2, 10, "MIN(a, b, …)"),
        ["MAX"] = (2, 10, "MAX(a, b, …)"),
        ["COALESCE"] = (2, 10, "COALESCE(a, b, …) – giá trị đầu tiên có dữ liệu"),
        ["DIVIDE"] = (2, 2, "DIVIDE(tử, mẫu) – mẫu bằng 0 hoặc trống thì kết quả trống"),
        ["PCT"] = (2, 2, "PCT(tử, mẫu) = tử / mẫu × 100 – mẫu bằng 0 hoặc trống thì kết quả trống"),
    };

    public static FormulaAst Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new FormulaException("Công thức trống.", 0);
        if (text.Length > MaxLength) throw new FormulaException($"Công thức tối đa {MaxLength} ký tự.", MaxLength);
        var parser = new Parser(Lex(text));
        var root = parser.ParseAll();
        var refs = new SortedSet<string>(StringComparer.Ordinal);
        var nodes = 0;
        var depth = Walk(root, 1, refs, ref nodes);
        if (nodes > MaxNodes) throw new FormulaException($"Công thức quá phức tạp (tối đa {MaxNodes} thành phần).", 0);
        if (depth > MaxDepth) throw new FormulaException($"Công thức lồng quá sâu (tối đa {MaxDepth} cấp).", 0);
        return new FormulaAst(root, refs.ToList(), nodes, depth, Canonical(root));
    }

    /// <summary>Evaluates with the values of the referenced measures (null = no data).</summary>
    public static decimal? Evaluate(FormulaAst ast, Func<string, decimal?> value) => Eval(ast.Root, value);

    private static int Walk(FormulaNode n, int depth, ISet<string> refs, ref int nodes)
    {
        nodes++;
        switch (n)
        {
            case RefNode r: refs.Add(r.Code); return depth;
            case UnaryNode u: return Walk(u.Operand, depth + 1, refs, ref nodes);
            case BinaryNode b:
                var l = Walk(b.Left, depth + 1, refs, ref nodes);
                var rr = Walk(b.Right, depth + 1, refs, ref nodes);
                return Math.Max(l, rr);
            case CallNode c:
                var max = depth;
                foreach (var a in c.Args) max = Math.Max(max, Walk(a, depth + 1, refs, ref nodes));
                return max;
            default: return depth;
        }
    }

    private static string Canonical(FormulaNode n) => n switch
    {
        NumberNode x => x.Value.ToString(CultureInfo.InvariantCulture),
        RefNode r => $"[{r.Code}]",
        UnaryNode u => u.Op == "NOT" ? $"NOT {Canonical(u.Operand)}" : $"-{Canonical(u.Operand)}",
        BinaryNode b => $"({Canonical(b.Left)} {b.Op} {Canonical(b.Right)})",
        CallNode c => $"{c.Name}({string.Join(", ", c.Args.Select(Canonical))})",
        _ => "?",
    };

    private static decimal? Eval(FormulaNode n, Func<string, decimal?> value)
    {
        try
        {
            switch (n)
            {
                case NumberNode x: return x.Value;
                case RefNode r: return value(r.Code);
                case UnaryNode u:
                    var o = Eval(u.Operand, value);
                    if (o is null) return null;
                    return u.Op == "NOT" ? (o.Value == 0 ? 1 : 0) : -o.Value;
                case BinaryNode b:
                    if (b.Op is "AND" or "OR")
                    {
                        var la = Eval(b.Left, value);
                        var ra = Eval(b.Right, value);
                        if (b.Op == "AND")
                        {
                            if (la == 0 || ra == 0) return 0;
                            return la is null || ra is null ? null : 1;
                        }
                        if (la is { } lv && lv != 0 || ra is { } rv && rv != 0) return 1;
                        return la is null || ra is null ? null : 0;
                    }
                    var l = Eval(b.Left, value);
                    var r2 = Eval(b.Right, value);
                    if (l is null || r2 is null) return null;
                    return b.Op switch
                    {
                        "+" => l + r2,
                        "-" => l - r2,
                        "*" => l * r2,
                        "/" => r2 == 0 ? null : l / r2,
                        "=" => l == r2 ? 1 : 0,
                        "<>" => l != r2 ? 1 : 0,
                        "<" => l < r2 ? 1 : 0,
                        "<=" => l <= r2 ? 1 : 0,
                        ">" => l > r2 ? 1 : 0,
                        ">=" => l >= r2 ? 1 : 0,
                        _ => null,
                    };
                case CallNode c: return Call(c, value);
                default: return null;
            }
        }
        catch (OverflowException) { return null; }
        catch (DivideByZeroException) { return null; }
    }

    private static decimal? Call(CallNode c, Func<string, decimal?> value)
    {
        switch (c.Name)
        {
            case "IF":
                var cond = Eval(c.Args[0], value);
                return cond is { } cv && cv != 0 ? Eval(c.Args[1], value) : Eval(c.Args[2], value);
            case "COALESCE":
                foreach (var a in c.Args)
                    if (Eval(a, value) is { } v) return v;
                return null;
        }
        var args = c.Args.Select(a => Eval(a, value)).ToList();
        if (args.Any(a => a is null)) return null;
        var x = args.Select(a => a!.Value).ToList();
        return c.Name switch
        {
            "ROUND" => Math.Round(x[0], x.Count > 1 ? (int)Math.Clamp(x[1], 0, 10) : 0, MidpointRounding.AwayFromZero),
            "ABS" => Math.Abs(x[0]),
            "MIN" => x.Min(),
            "MAX" => x.Max(),
            "DIVIDE" => x[1] == 0 ? null : x[0] / x[1],
            "PCT" => x[1] == 0 ? null : x[0] / x[1] * 100m,
            _ => null,
        };
    }

    // ------------------------------------------------------------------ lexer
    private enum T { Number, Ref, Ident, Op, LParen, RParen, Comma, End }
    private readonly record struct Token(T Kind, string Text, int Pos);

    private static List<Token> Lex(string s)
    {
        var list = new List<Token>();
        var i = 0;
        while (i < s.Length)
        {
            var ch = s[i];
            if (char.IsWhiteSpace(ch)) { i++; continue; }
            var start = i;
            if (char.IsAsciiDigit(ch) || ch == '.' && i + 1 < s.Length && char.IsAsciiDigit(s[i + 1]))
            {
                while (i < s.Length && (char.IsAsciiDigit(s[i]) || s[i] == '.')) i++;
                list.Add(new Token(T.Number, s[start..i], start));
                continue;
            }
            if (ch == '[')
            {
                var end = s.IndexOf(']', i + 1);
                if (end < 0) throw new FormulaException("Thiếu dấu ] đóng tên chỉ số.", i);
                var code = s[(i + 1)..end].Trim();
                if (code.Length is < 2 or > 50 || code.Any(c => !(char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c == '_')))
                    throw new FormulaException($"Tên chỉ số '[{code}]' không hợp lệ (chỉ chữ in hoa, số và _).", i);
                list.Add(new Token(T.Ref, code, i));
                i = end + 1;
                continue;
            }
            if (char.IsAsciiLetter(ch))
            {
                while (i < s.Length && (char.IsAsciiLetterOrDigit(s[i]) || s[i] == '_')) i++;
                list.Add(new Token(T.Ident, s[start..i].ToUpperInvariant(), start));
                continue;
            }
            switch (ch)
            {
                case '(': list.Add(new Token(T.LParen, "(", i++)); continue;
                case ')': list.Add(new Token(T.RParen, ")", i++)); continue;
                case ',': list.Add(new Token(T.Comma, ",", i++)); continue;
                case '+' or '-' or '*' or '/' or '=': list.Add(new Token(T.Op, ch.ToString(), i++)); continue;
                case '<' or '>':
                    if (i + 1 < s.Length && (s[i + 1] == '=' || ch == '<' && s[i + 1] == '>')) { list.Add(new Token(T.Op, s.Substring(i, 2), i)); i += 2; }
                    else list.Add(new Token(T.Op, ch.ToString(), i++));
                    continue;
                default:
                    throw new FormulaException($"Ký tự '{ch}' không được phép trong công thức.", i);
            }
        }
        list.Add(new Token(T.End, "", s.Length));
        return list;
    }

    // ------------------------------------------------------------------ recursive-descent parser
    private sealed class Parser(List<Token> tokens)
    {
        private int _i;
        private Token Peek => tokens[_i];
        private Token Next() => tokens[_i++];

        public FormulaNode ParseAll()
        {
            var n = Or();
            if (Peek.Kind != T.End) throw new FormulaException($"Không hiểu '{Peek.Text}' ở vị trí {Peek.Pos + 1}.", Peek.Pos);
            return n;
        }

        private bool IsWord(string w) => Peek.Kind == T.Ident && Peek.Text == w;

        private FormulaNode Or()
        {
            var l = And();
            while (IsWord("OR")) { Next(); l = new BinaryNode("OR", l, And()); }
            return l;
        }

        private FormulaNode And()
        {
            var l = Cmp();
            while (IsWord("AND")) { Next(); l = new BinaryNode("AND", l, Cmp()); }
            return l;
        }

        private FormulaNode Cmp()
        {
            var l = Add();
            if (Peek.Kind == T.Op && Peek.Text is "=" or "<>" or "<" or "<=" or ">" or ">=")
            {
                var op = Next().Text;
                return new BinaryNode(op, l, Add());
            }
            return l;
        }

        private FormulaNode Add()
        {
            var l = Mul();
            while (Peek.Kind == T.Op && Peek.Text is "+" or "-") { var op = Next().Text; l = new BinaryNode(op, l, Mul()); }
            return l;
        }

        private FormulaNode Mul()
        {
            var l = Unary();
            while (Peek.Kind == T.Op && Peek.Text is "*" or "/") { var op = Next().Text; l = new BinaryNode(op, l, Unary()); }
            return l;
        }

        private FormulaNode Unary()
        {
            if (Peek.Kind == T.Op && Peek.Text == "-") { Next(); return new UnaryNode("-", Unary()); }
            if (IsWord("NOT")) { Next(); return new UnaryNode("NOT", Unary()); }
            return Primary();
        }

        private FormulaNode Primary()
        {
            var t = Next();
            switch (t.Kind)
            {
                case T.Number:
                    if (!decimal.TryParse(t.Text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d))
                        throw new FormulaException($"Số '{t.Text}' không hợp lệ.", t.Pos);
                    return new NumberNode(d);
                case T.Ref: return new RefNode(t.Text);
                case T.LParen:
                    var inner = Or();
                    Expect(T.RParen, "Thiếu dấu ) đóng.");
                    return inner;
                case T.Ident:
                    if (!Functions.TryGetValue(t.Text, out var fn))
                        throw new FormulaException($"Hàm '{t.Text}' không được hỗ trợ. Hàm cho phép: {string.Join(", ", Functions.Keys)}. Tham chiếu chỉ số phải đặt trong [ ].", t.Pos);
                    Expect(T.LParen, $"Sau {t.Text} phải có dấu (.");
                    var args = new List<FormulaNode> { Or() };
                    while (Peek.Kind == T.Comma) { Next(); args.Add(Or()); }
                    Expect(T.RParen, $"Thiếu dấu ) đóng hàm {t.Text}.");
                    if (args.Count < fn.Min || args.Count > fn.Max)
                        throw new FormulaException($"Hàm {t.Text} cần {(fn.Min == fn.Max ? fn.Min.ToString(CultureInfo.InvariantCulture) : $"{fn.Min}–{fn.Max}")} tham số: {fn.Help}.", t.Pos);
                    return new CallNode(t.Text, args);
                case T.End: throw new FormulaException("Công thức kết thúc đột ngột.", t.Pos);
                default: throw new FormulaException($"Không mong đợi '{t.Text}' ở vị trí {t.Pos + 1}.", t.Pos);
            }
        }

        private void Expect(T kind, string message)
        {
            if (Peek.Kind != kind) throw new FormulaException(message, Peek.Pos);
            Next();
        }
    }
}

public sealed class FormulaException(string message, int position) : Exception(message)
{
    public int Position { get; } = position;
}

public abstract record FormulaNode;
public sealed record NumberNode(decimal Value) : FormulaNode;
public sealed record RefNode(string Code) : FormulaNode;
public sealed record UnaryNode(string Op, FormulaNode Operand) : FormulaNode;
public sealed record BinaryNode(string Op, FormulaNode Left, FormulaNode Right) : FormulaNode;
public sealed record CallNode(string Name, IReadOnlyList<FormulaNode> Args) : FormulaNode;

/// <param name="References">Measure codes used, sorted, without duplicates.</param>
/// <param name="Canonical">Normalised text (fully parenthesised) – shown in lineage so the evaluation order is explicit.</param>
public sealed record FormulaAst(FormulaNode Root, IReadOnlyList<string> References, int Nodes, int Depth, string Canonical);
