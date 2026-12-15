using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Conbase.Application.Documents;

namespace Conbase.Application.Finance;

/// <summary>One statement (:20: … :62F:) of an MT940 file: account (:25:), currency, opening (:60F/M:) and closing (:62F/M:) balances, line count.</summary>
public sealed record Mt940Statement(string? Reference, string? Account, string? Currency, decimal? Opening, DateOnly? OpeningDate, decimal? Closing,
    DateOnly? ClosingDate, int LineCount, bool BalanceMismatch);

/// <param name="Sheet">The transactions as a sheet with the fixed columns of <see cref="Mt940Parser.Map"/>; row numbers are sheet rows (header = 1).</param>
/// <param name="Errors">Lines of the file that could not be read (file line numbers).</param>
public sealed record Mt940Result(SheetTable Sheet, IReadOnlyList<Mt940Statement> Statements, IReadOnlyList<StatementRowError> Errors);

/// <summary>
/// Reads a SWIFT MT940 customer statement (as exported by banks' host-to-host / corporate banking) into the same sheet shape as an Excel statement,
/// so preview, duplicate detection, balance check and matching are shared. Supported: several statements per file, SWIFT envelopes ({1:}{2:}{4: … -}),
/// :61: with optional entry date, RC / RD reversals and funds code, the bank reference after "//", supplementary details, multi-line :86: (free text,
/// "?20…?33" sub-fields or /NAME/ /ACCT/ /REMI/ codes). The running balance is computed from :60F: and checked against :62F:; when they disagree the
/// statement's last line carries the bank's closing balance so the balance check reports the break instead of hiding it.
/// </summary>
public static partial class Mt940Parser
{
    public static readonly StatementColumnMap Map = new(1, 0, 1, 2, null, 3, 4, 5, 6, 7);
    public static readonly string[] Headers = ["Ngày giao dịch", "Ghi có", "Ghi nợ", "Số tham chiếu", "Nội dung", "Tên đối ứng", "Tài khoản đối ứng", "Số dư"];

    /// <summary>True when the text looks like MT940 (has a statement line tag and a balance or reference tag).</summary>
    public static bool Looks(string text) => Tag61().IsMatch(text) && (text.Contains(":20:") || text.Contains(":60F:") || text.Contains(":60M:"));

    private sealed class Txn
    {
        public int FileLine;
        public DateOnly Date;
        public bool Credit;
        public decimal Amount;
        public string? Reference;
        public string? Supplementary;
        public string? Info;
        public decimal? Balance;
    }

    private sealed class Block
    {
        public string? Reference, Account, Currency;
        public decimal? Opening, Closing;
        public DateOnly? OpeningDate, ClosingDate;
        public readonly List<Txn> Txns = [];
    }

    public static Mt940Result Parse(string text)
    {
        var errors = new List<StatementRowError>();
        var blocks = new List<Block>();
        Block? b = null;
        Txn? lastTxn = null;
        string? tag = null;
        var value = new StringBuilder();
        var tagLine = 0;

        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (var i = 0; i <= lines.Length; i++)
        {
            var raw = i < lines.Length ? lines[i] : null;
            var line = raw is null ? null : Envelope().Replace(raw, "").TrimEnd();
            var m = line is null ? null : TagLine().Match(line);
            var endOfMessage = line is "-}" or "-" || (line?.StartsWith("-}") ?? false);
            if (line is null || endOfMessage || m!.Success)
            {
                if (tag is not null) Apply(tag, value.ToString(), tagLine);
                tag = null;
                value.Clear();
                if (line is null) break;
                if (endOfMessage) { lastTxn = null; continue; }
                tag = m!.Groups[1].Value;
                tagLine = i + 1;
                value.Append(m.Groups[2].Value);
            }
            else if (tag is not null) value.Append('\n').Append(line);
        }

        void Apply(string t, string v, int fileLine)
        {
            switch (t)
            {
                case "20":
                    b = new Block { Reference = Clip(v.Trim(), 50) };
                    blocks.Add(b);
                    lastTxn = null;
                    break;
                case "25":
                    Current().Account = Clip(v.Trim(), 50);
                    break;
                case "60F" or "60M":
                {
                    if (ParseBalance(v) is { } bal)
                    {
                        var cur = Current();
                        if (cur.Txns.Count > 0 || cur.Opening is not null) { cur = new Block { Account = cur.Account, Reference = cur.Reference }; blocks.Add(cur); b = cur; }
                        cur.Opening = bal.Amount; cur.OpeningDate = bal.Date; cur.Currency ??= bal.Currency;
                    }
                    else errors.Add(new StatementRowError(fileLine, "Số dư đầu kỳ (:60F:) không đọc được."));
                    break;
                }
                case "62F" or "62M":
                    if (ParseBalance(v) is { } close) { var cur = Current(); cur.Closing = close.Amount; cur.ClosingDate = close.Date; cur.Currency ??= close.Currency; }
                    else errors.Add(new StatementRowError(fileLine, "Số dư cuối kỳ (:62F:) không đọc được."));
                    break;
                case "61":
                {
                    var first = v.Split('\n')[0].Trim();
                    var sm = Statement61().Match(first);
                    if (!sm.Success) { errors.Add(new StatementRowError(fileLine, "Dòng giao dịch (:61:) không đúng định dạng MT940.")); lastTxn = null; break; }
                    var valueDate = Yymmdd(sm.Groups[1].Value);
                    if (valueDate is null) { errors.Add(new StatementRowError(fileLine, "Ngày giao dịch (:61:) không hợp lệ.")); lastTxn = null; break; }
                    var date = valueDate.Value;
                    if (sm.Groups[2].Success && EntryDate(sm.Groups[2].Value, valueDate.Value) is { } entry) date = entry;
                    if (!decimal.TryParse(sm.Groups[5].Value.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) || amount <= 0)
                    { errors.Add(new StatementRowError(fileLine, "Số tiền (:61:) không đọc được.")); lastTxn = null; break; }
                    var mark = sm.Groups[3].Value;
                    var customerRef = sm.Groups[7].Value.Trim();
                    var bankRef = sm.Groups[8].Success ? sm.Groups[8].Value.Trim() : "";
                    var reference = bankRef.Length > 0 ? bankRef : customerRef.Length > 0 && !customerRef.Equals("NONREF", StringComparison.OrdinalIgnoreCase) ? customerRef : null;
                    var rest = string.Join(' ', v.Split('\n').Skip(1).Select(x => x.Trim()).Where(x => x.Length > 0));
                    lastTxn = new Txn
                    {
                        FileLine = fileLine, Date = date, Credit = mark is "C" or "RD", Amount = amount, Reference = Clip(reference, 100),
                        Supplementary = rest.Length > 0 ? rest : null,
                    };
                    Current().Txns.Add(lastTxn);
                    break;
                }
                case "86":
                    if (lastTxn is not null && lastTxn.Info is null) lastTxn.Info = v;
                    break;
            }
        }

        Block Current()
        {
            if (b is null) { b = new Block(); blocks.Add(b); }
            return b;
        }

        // running balances, statement by statement
        var statements = new List<Mt940Statement>();
        foreach (var blk in blocks.Where(x => x.Txns.Count > 0 || x.Opening is not null || x.Closing is not null))
        {
            var mismatch = false;
            if (blk.Opening is { } running)
            {
                foreach (var t in blk.Txns) { running += t.Credit ? t.Amount : -t.Amount; t.Balance = running; }
                if (blk.Closing is { } close && running != close)
                {
                    mismatch = true;
                    if (blk.Txns.Count > 0) blk.Txns[^1].Balance = close;
                }
            }
            statements.Add(new Mt940Statement(blk.Reference, blk.Account, blk.Currency, blk.Opening, blk.OpeningDate, blk.Closing, blk.ClosingDate,
                blk.Txns.Count, mismatch));
        }

        var rows = new List<IReadOnlyList<string>> { Headers };
        foreach (var t in blocks.SelectMany(x => x.Txns))
        {
            if (rows.Count >= ISpreadsheetReader.MaxRows) { errors.Add(new StatementRowError(t.FileLine, $"Tệp có quá {ISpreadsheetReader.MaxRows - 1} giao dịch.")); break; }
            var (name, account, remittance) = Counterparty(t.Info);
            var description = string.Join(" ", new[] { remittance, t.Supplementary }.Where(x => !string.IsNullOrWhiteSpace(x)));
            rows.Add([
                t.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                t.Credit ? Money(t.Amount) : "", t.Credit ? "" : Money(t.Amount),
                t.Reference ?? "", description, name ?? "", account ?? "",
                t.Balance is { } bal ? Money(bal) : "",
            ]);
        }
        return new Mt940Result(new SheetTable("MT940", rows), statements, errors);
    }

    /// <summary>Counterparty name / account and remittance text out of :86: (structured sub-fields when present, the whole text otherwise).</summary>
    public static (string? Name, string? Account, string? Remittance) Counterparty(string? info)
    {
        if (string.IsNullOrWhiteSpace(info)) return (null, null, null);
        var flat = info.Replace("\n", "");
        if (QuestionFields().IsMatch(flat))
        {
            var fields = QuestionField().Matches(flat).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.Trim(), StringComparer.Ordinal);
            string? F(params string[] keys) => string.Join(" ", keys.Where(fields.ContainsKey).Select(k => fields[k]).Where(x => x.Length > 0)) is { Length: > 0 } s ? s : null;
            var remit = F("20", "21", "22", "23", "24", "25", "26", "27", "28", "29", "60", "61", "62", "63");
            return (Clip(F("32", "33"), 255), Clip(F("31"), 50), Clip(remit ?? F("00"), 1000));
        }
        if (SlashCodes().IsMatch(flat))
        {
            string? Code(string code)
            {
                var m = Regex.Match(flat, "/" + code + "/(.*?)(?=/(?:NAME|ACCT|REMI|ORDP|BENM|ADDR|EREF|PREF|ID|TRCD|BIC)/|$)", RegexOptions.None, TimeSpan.FromSeconds(1));
                return m.Success && m.Groups[1].Value.Trim().Trim('/') is { Length: > 0 } x ? x : null;
            }
            return (Clip(Code("NAME"), 255), Clip(Code("ACCT"), 50), Clip(Code("REMI") ?? info.Replace('\n', ' ').Trim(), 1000));
        }
        return (null, null, Clip(Regex.Replace(info, @"\s*\n\s*", " ").Trim(), 1000));
    }

    private static (decimal Amount, DateOnly Date, string Currency)? ParseBalance(string v)
    {
        var m = BalanceTag().Match(v.Trim());
        if (!m.Success || Yymmdd(m.Groups[2].Value) is not { } date) return null;
        if (!decimal.TryParse(m.Groups[4].Value.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)) return null;
        return (m.Groups[1].Value == "D" ? -amount : amount, date, m.Groups[3].Value);
    }

    private static DateOnly? Yymmdd(string s) =>
        DateOnly.TryParseExact("20" + s, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    /// <summary>Entry (booking) date MMDD: the year of the value date, moved by one year across a new year (value 31/12, booked 02/01).</summary>
    private static DateOnly? EntryDate(string mmdd, DateOnly valueDate)
    {
        DateOnly? Try(int y) => DateOnly.TryParseExact($"{y:0000}{mmdd}", "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        var candidates = new[] { Try(valueDate.Year - 1), Try(valueDate.Year), Try(valueDate.Year + 1) }.OfType<DateOnly>().ToList();
        return candidates.Count == 0 ? null : candidates.MinBy(d => Math.Abs(d.DayNumber - valueDate.DayNumber));
    }

    private static string Money(decimal v) => v.ToString(CultureInfo.InvariantCulture);
    private static string? Clip(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Length <= max ? s : s[..max];

    /// <summary>Digits of an account identification (":25:" may carry the BIC, a slash and a currency suffix).</summary>
    public static string Digits(string? s) => new((s ?? "").Where(char.IsAsciiDigit).ToArray());

    /// <summary>True when the :25: account identifies <paramref name="accountNo"/> (same digits, or one ends with the other and ≥ 6 digits).</summary>
    public static bool SameAccount(string? mt940Account, string accountNo)
    {
        var a = Digits(mt940Account);
        var b = Digits(accountNo);
        if (a.Length == 0 || b.Length == 0) return false;
        if (a == b) return true;
        return Math.Min(a.Length, b.Length) >= 6 && (a.EndsWith(b, StringComparison.Ordinal) || b.EndsWith(a, StringComparison.Ordinal));
    }

    [GeneratedRegex(@"^:(\d{2}[A-Z]?):(.*)$")] private static partial Regex TagLine();
    [GeneratedRegex(@"(?m)^:61:")] private static partial Regex Tag61();
    [GeneratedRegex(@"^\{1:[^}]*\}(\{2:[^}]*\})?(\{3:(\{[^}]*\})*\})?\{4:\s*")] private static partial Regex Envelope();
    [GeneratedRegex(@"^(\d{6})(\d{4})?(RC|RD|C|D)([A-Z])?(\d[\d,]{0,16})([NFS][A-Z0-9]{3})(.*?)(?://(.*))?$")] private static partial Regex Statement61();
    [GeneratedRegex(@"^(C|D)(\d{6})([A-Z]{3})(\d[\d,]*)$")] private static partial Regex BalanceTag();
    [GeneratedRegex(@"\?2\d")] private static partial Regex QuestionFields();
    [GeneratedRegex(@"\?(\d{2})([^?]*)")] private static partial Regex QuestionField();
    [GeneratedRegex(@"/(NAME|ACCT|REMI)/")] private static partial Regex SlashCodes();
}
