using System.Globalization;

namespace Conbase.Application.Estimates;

/// <summary>A formula that cannot be read or calculated. <see cref="Position"/> is the 0-based character position of the problem (-1 when not known).</summary>
public sealed class TakeoffFormulaException(string message, int position = -1) : Exception(message)
{
    public int Position { get; } = position;
}

/// <summary>
/// Safe arithmetic evaluator for quantity takeoff formulas (docs/19 §5.2). No code is ever executed: the text is tokenised and read by a recursive-descent
/// parser that computes in <see cref="decimal"/> only (no floating point, so 0.1 + 0.2 = 0.3 exactly).
/// Grammar (same specification as web/src/utils/formula.ts – keep both in step):
///   compare := additive [ ('=' | '&lt;&gt;' | '&lt;' | '&lt;=' | '&gt;' | '&gt;=') additive ]       → 1 or 0
///   additive := term { ('+' | '-') term }
///   term     := unary { ('*' | '×' | 'x' | '/' | ':') unary }
///   unary    := ('-' | '+') unary | power
///   power    := primary [ '^' unary ]                                (right-associative; integer exponent -20..20)
///   primary  := number | variable | PI | function '(' args ')' | '(' compare ')'
/// Numbers use '.' as the decimal point; ',' or ';' separate function arguments. Variables are case-insensitive (D1, D2, D3, N, ...).
/// Functions: ROUND(x[, n]) (n from -10 to 10, half away from zero like Excel), MIN, MAX (1–50 arguments), ABS, SQRT, IF(c, a, b).
/// Limits: 500 characters, 250 tokens, nesting depth 32. Division by zero, overflow and unknown names are errors, never silent zeros.
/// <para>Why not <c>Analytics.Semantic.Formula</c> (KPI formulas of Report Studio): that language is made for reporting – an unknown value or a division
/// by zero gives an empty result that propagates, and measures are written <c>[CODE]</c>. A quantity must never be silently empty or zero, the
/// takeoff writes dimensions as bare D1/D2/D3/N and uses powers and square roots. Changing the KPI language would alter stored KPI formulas,
/// so the two stay separate on purpose.</para>
/// </summary>
public static class FormulaEvaluator
{
    public const int MaxLength = 500;
    public const int MaxTokens = 250;
    public const int MaxDepth = 32;

    private enum Kind { Number, Name, Op, LParen, RParen, Sep, End }
    private readonly record struct Token(Kind Kind, string Text, decimal Value, int Pos);

    /// <summary>Evaluates <paramref name="formula"/>. <paramref name="variables"/> maps names (case-insensitive) to values; a null value means "not entered".</summary>
    public static decimal Evaluate(string? formula, IReadOnlyDictionary<string, decimal?>? variables = null)
    {
        if (string.IsNullOrWhiteSpace(formula)) throw new TakeoffFormulaException("Công thức trống.", 0);
        if (formula.Length > MaxLength) throw new TakeoffFormulaException($"Công thức tối đa {MaxLength} ký tự.", MaxLength);
        var vars = new Dictionary<string, decimal?>(StringComparer.OrdinalIgnoreCase);
        if (variables is not null) foreach (var (k, v) in variables) vars[k] = v;
        var parser = new Parser(Tokenize(formula), vars);
        try
        {
            var value = parser.Compare();
            parser.ExpectEnd();
            return value;
        }
        catch (OverflowException) { throw new TakeoffFormulaException("Kết quả vượt quá giới hạn số cho phép.", -1); }
    }

    /// <summary>Variables a formula refers to (upper case, in order of first use) – lets the screen show which dimensions are needed.</summary>
    public static IReadOnlyList<string> Variables(string? formula)
    {
        if (string.IsNullOrWhiteSpace(formula)) return [];
        var names = new List<string>();
        var tokens = Tokenize(formula);
        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (t.Kind != Kind.Name) continue;
            var isCall = i + 1 < tokens.Count && tokens[i + 1].Kind == Kind.LParen;
            var up = t.Text.ToUpperInvariant();
            if (isCall || up == "PI") continue;
            if (!names.Contains(up)) names.Add(up);
        }
        return names;
    }

    private static List<Token> Tokenize(string s)
    {
        var tokens = new List<Token>();
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < s.Length && char.IsAsciiDigit(s[i + 1])))
            {
                var start = i;
                while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
                if (i < s.Length && s[i] == '.')
                {
                    i++;
                    if (i >= s.Length || !char.IsAsciiDigit(s[i])) throw new TakeoffFormulaException("Số thập phân không hợp lệ (dùng dấu chấm, ví dụ 2.5).", start);
                    while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
                }
                if (i < s.Length && s[i] == '.') throw new TakeoffFormulaException("Số thập phân không hợp lệ.", start);
                var text = s[start..i];
                if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v))
                    throw new TakeoffFormulaException("Số quá lớn.", start);
                tokens.Add(new Token(Kind.Number, text, v, start));
            }
            else if (char.IsAsciiLetter(c) || c == '_')
            {
                var start = i;
                while (i < s.Length && (char.IsAsciiLetterOrDigit(s[i]) || s[i] == '_')) i++;
                var name = s[start..i];
                var afterValue = tokens.Count > 0 && tokens[^1].Kind is Kind.Number or Kind.RParen;
                // "2x3", "2 x 3", "(D1+1)xD2": an x written after a value is the multiplication sign written by hand.
                if (name is "x" or "X") tokens.Add(new Token(Kind.Op, "*", 0, start));
                else if (afterValue && name[0] is 'x' or 'X')
                {
                    tokens.Add(new Token(Kind.Op, "*", 0, start));
                    i = start + 1;
                }
                else if (name.Length > 30) throw new TakeoffFormulaException("Tên biến quá dài.", start);
                else tokens.Add(new Token(Kind.Name, name, 0, start));
            }
            else
            {
                var start = i;
                switch (c)
                {
                    case '(': tokens.Add(new Token(Kind.LParen, "(", 0, i++)); break;
                    case ')': tokens.Add(new Token(Kind.RParen, ")", 0, i++)); break;
                    case ',' or ';': tokens.Add(new Token(Kind.Sep, ",", 0, i++)); break;
                    case '+' or '-' or '*' or '/' or '^' or '=': tokens.Add(new Token(Kind.Op, c.ToString(), 0, i++)); break;
                    case '×': tokens.Add(new Token(Kind.Op, "*", 0, i++)); break;
                    case ':' or '÷': tokens.Add(new Token(Kind.Op, "/", 0, i++)); break;
                    case '<' or '>':
                        i++;
                        if (i < s.Length && (s[i] == '=' || (c == '<' && s[i] == '>'))) { tokens.Add(new Token(Kind.Op, $"{c}{s[i]}", 0, start)); i++; }
                        else tokens.Add(new Token(Kind.Op, c.ToString(), 0, start));
                        break;
                    default: throw new TakeoffFormulaException($"Ký tự không hợp lệ: '{c}'.", i);
                }
            }
            if (tokens.Count > MaxTokens) throw new TakeoffFormulaException($"Công thức quá dài (tối đa {MaxTokens} thành phần).", i);
        }
        tokens.Add(new Token(Kind.End, "", 0, s.Length));
        return tokens;
    }

    private static TakeoffFormulaException Error(string message, int start) => new(message, start);

    private sealed class Parser(List<Token> tokens, Dictionary<string, decimal?> vars)
    {
        private int _i;
        private int _depth;

        private Token Peek => tokens[_i];
        private Token Next() => tokens[_i++];

        public void ExpectEnd()
        {
            var t = Peek;
            if (t.Kind == Kind.RParen) throw Error("Thừa dấu ')'.", t.Pos);
            if (t.Kind != Kind.End) throw Error($"Không hiểu '{t.Text}' ở vị trí {t.Pos + 1}.", t.Pos);
        }

        private void Enter(int pos)
        {
            if (++_depth > MaxDepth) throw Error($"Công thức lồng quá sâu (tối đa {MaxDepth} cấp).", pos);
        }

        public decimal Compare()
        {
            var left = Additive();
            var t = Peek;
            if (t.Kind == Kind.Op && t.Text is "=" or "<>" or "<" or "<=" or ">" or ">=")
            {
                _i++;
                var right = Additive();
                var r = t.Text switch
                {
                    "=" => left == right, "<>" => left != right, "<" => left < right, "<=" => left <= right, ">" => left > right, _ => left >= right,
                };
                if (Peek.Kind == Kind.Op && Peek.Text is "=" or "<>" or "<" or "<=" or ">" or ">=")
                    throw Error("Không so sánh nối tiếp; dùng IF lồng nhau.", Peek.Pos);
                return r ? 1m : 0m;
            }
            return left;
        }

        private decimal Additive()
        {
            var v = Term();
            while (Peek.Kind == Kind.Op && Peek.Text is "+" or "-")
            {
                var op = Next();
                var r = Term();
                v = op.Text == "+" ? v + r : v - r;
            }
            return v;
        }

        private decimal Term()
        {
            var v = Unary();
            while (Peek.Kind == Kind.Op && Peek.Text is "*" or "/")
            {
                var op = Next();
                var r = Unary();
                if (op.Text == "*") v *= r;
                else
                {
                    if (r == 0) throw Error("Chia cho 0.", op.Pos);
                    v /= r;
                }
            }
            return v;
        }

        private decimal Unary()
        {
            var t = Peek;
            if (t.Kind == Kind.Op && t.Text is "-" or "+")
            {
                _i++;
                Enter(t.Pos);
                var v = Unary();
                _depth--;
                return t.Text == "-" ? -v : v;
            }
            return Power();
        }

        private decimal Power()
        {
            var b = Primary();
            if (Peek.Kind == Kind.Op && Peek.Text == "^")
            {
                var op = Next();
                Enter(op.Pos);
                var e = Unary();
                _depth--;
                if (e != decimal.Truncate(e) || e < -20 || e > 20)
                    throw Error("Số mũ phải là số nguyên từ -20 đến 20 (căn bậc hai dùng SQRT).", op.Pos);
                return Pow(b, (int)e, op.Pos);
            }
            return b;
        }

        private decimal Primary()
        {
            var t = Next();
            switch (t.Kind)
            {
                case Kind.Number:
                    return t.Value;
                case Kind.LParen:
                {
                    Enter(t.Pos);
                    var v = Compare();
                    if (Peek.Kind != Kind.RParen) throw Error("Thiếu dấu ')'.", Peek.Pos);
                    _i++;
                    _depth--;
                    return v;
                }
                case Kind.Name:
                {
                    var up = t.Text.ToUpperInvariant();
                    if (Peek.Kind == Kind.LParen) return Call(up, t);
                    if (up == "PI") return 3.1415926535897932384626433833m;
                    if (!vars.TryGetValue(up, out var value)) throw Error($"Không có biến '{t.Text}' (dùng D1, D2, D3, N).", t.Pos);
                    return value ?? throw Error($"Chưa nhập giá trị {up}.", t.Pos);
                }
                case Kind.End:
                    throw Error("Công thức chưa kết thúc.", t.Pos);
                case Kind.RParen:
                    throw Error("Thừa dấu ')' hoặc thiếu số trước ')'.", t.Pos);
                default:
                    throw Error($"Không hiểu '{t.Text}' ở vị trí {t.Pos + 1}.", t.Pos);
            }
        }

        private decimal Call(string name, Token at)
        {
            if (name is not ("ROUND" or "MIN" or "MAX" or "ABS" or "SQRT" or "IF" or "PI"))
                throw Error($"Không có hàm {name} (dùng ROUND, MIN, MAX, ABS, SQRT, IF).", at.Pos);
            var open = Next();
            Enter(open.Pos);
            var args = new List<decimal>();
            if (Peek.Kind != Kind.RParen)
            {
                args.Add(Compare());
                while (Peek.Kind == Kind.Sep) { _i++; args.Add(Compare()); }
            }
            if (Peek.Kind != Kind.RParen) throw Error($"Thiếu dấu ')' của hàm {name}.", Peek.Pos);
            _i++;
            _depth--;
            void Arity(int min, int max)
            {
                if (args.Count < min || args.Count > max)
                    throw Error(min == max ? $"Hàm {name} cần {min} đối số." : $"Hàm {name} cần từ {min} đến {max} đối số.", at.Pos);
            }
            switch (name)
            {
                case "PI": Arity(0, 0); return 3.1415926535897932384626433833m;
                case "ABS": Arity(1, 1); return Math.Abs(args[0]);
                case "MIN": Arity(1, 50); return args.Min();
                case "MAX": Arity(1, 50); return args.Max();
                case "IF": Arity(3, 3); return args[0] != 0 ? args[1] : args[2];
                case "SQRT":
                    Arity(1, 1);
                    if (args[0] < 0) throw Error("Không lấy căn bậc hai của số âm.", at.Pos);
                    return Sqrt(args[0]);
                default: // ROUND
                    Arity(1, 2);
                    var digits = args.Count == 2 ? args[1] : 0;
                    if (digits != decimal.Truncate(digits) || digits < -10 || digits > 10)
                        throw Error("Số chữ số làm tròn phải là số nguyên từ -10 đến 10.", at.Pos);
                    return Round(args[0], (int)digits);
            }
        }
    }

    /// <summary>Half away from zero, like Excel ROUND; negative digits round to tens, hundreds…</summary>
    public static decimal Round(decimal value, int digits)
    {
        if (digits >= 0) return Math.Round(value, Math.Min(digits, 28), MidpointRounding.AwayFromZero);
        var factor = Pow(10m, -digits, -1);
        return Math.Round(value / factor, 0, MidpointRounding.AwayFromZero) * factor;
    }

    private static decimal Pow(decimal b, int e, int pos)
    {
        if (e == 0) return 1m;
        if (b == 0 && e < 0) throw Error("Chia cho 0 (0 mũ âm).", pos);
        var result = 1m;
        for (var k = 0; k < Math.Abs(e); k++) result *= b;
        return e < 0 ? 1m / result : result;
    }

    private static decimal Sqrt(decimal x)
    {
        if (x == 0) return 0;
        var guess = (decimal)Math.Sqrt((double)x);
        for (var k = 0; k < 8; k++)
        {
            if (guess == 0) break;
            var next = (guess + x / guess) / 2m;
            if (next == guess) break;
            guess = next;
        }
        return guess;
    }
}
