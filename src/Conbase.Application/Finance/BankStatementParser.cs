using System.Globalization;
using System.Text;
using Conbase.Application.Documents;

namespace Conbase.Application.Finance;

/// <summary>
/// Which columns of a statement sheet hold what (zero-based column indexes, one-based <c>HeaderRow</c>). Money is either two columns
/// (<c>CreditColumn</c> = money in, <c>DebitColumn</c> = money out) or one signed <c>AmountColumn</c> (negative = out).
/// </summary>
/// <c>BalanceColumn</c> (optional) is the bank's running balance after each line, used only to check the file and to reconcile the closing balance.
public sealed record StatementColumnMap(int HeaderRow, int DateColumn, int? CreditColumn, int? DebitColumn, int? AmountColumn, int? ReferenceColumn,
    int? DescriptionColumn, int? CounterpartyNameColumn, int? CounterpartyAccountColumn, int? BalanceColumn = null);

/// <param name="Balance">The bank's balance after this line, when the file has a balance column and the cell is readable.</param>
/// <param name="ExternalId">The gateway's own id of the transaction (SePay "id"); one line per id and account.</param>
public sealed record StatementLineDraft(int RowNo, DateOnly TxnDate, string Direction, decimal Amount, string? Reference, string? Description,
    string? CounterpartyName, string? CounterpartyAccount, decimal? Balance = null, string? ExternalId = null);

/// <summary>
/// The file's running balances checked line by line. <c>Consistent</c>: every line has a balance and each one equals the previous balance plus / minus
/// the line's amount, in the file's order (<c>Order</c> ASC = oldest first, DESC = newest first, as some banks export). Opening = before the oldest
/// line, Closing = after the newest line (dated <c>ClosingDate</c>). <c>BrokenRowNo</c> is the first row where the chain breaks or the balance is missing.
/// </summary>
public sealed record StatementBalanceCheck(bool Consistent, string? Order, decimal? Opening, decimal? Closing, DateOnly? ClosingDate, int? BrokenRowNo,
    int MissingCount);
public sealed record StatementRowError(int RowNo, string Message);
public sealed record ParsedStatement(string Sheet, StatementColumnMap? Map, IReadOnlyList<string> Headers, IReadOnlyList<StatementLineDraft> Lines,
    IReadOnlyList<StatementRowError> Errors);

/// <summary>
/// Reads a bank statement exported by any Vietnamese bank (Excel or CSV) without a per-bank template: the header row is found among the first rows by
/// its column titles (Vietnamese or English, with or without accents), dates and amounts are read in the usual formats (dd/MM/yyyy, Excel serial
/// dates, 1.000.000 / 1,000,000). Rows without a date or without money (titles, opening balance, totals) are skipped; rows that have a date but money
/// that cannot be read are reported as errors, never guessed. The user can correct the detected columns.
/// </summary>
public static class BankStatementParser
{
    public const int HeaderScanRows = 40;

    private static readonly string[] Excluded = ["so du", "balance", "luy ke"];
    private static readonly (string Field, string[] Contains, string[] Exact)[] Fields =
    [
        ("balance", ["so du", "balance", "luy ke"], []),
        ("counterpartyName", ["ten doi ung", "ten tai khoan doi ung", "ten tk doi ung", "nguoi chuyen", "don vi chuyen", "ten nguoi chuyen", "ten don vi doi ung",
            "remitter", "beneficiary", "counterparty name", "ten doi tac"], ["doi tac"]),
        ("counterpartyAccount", ["tai khoan doi ung", "so tai khoan doi ung", "tk doi ung", "so tk doi ung", "counterparty account", "tai khoan chuyen"], []),
        ("reference", ["so tham chieu", "ma giao dich", "ma gd", "so but toan", "so chung tu", "so ct", "so gd", "reference", "transaction no", "trace",
            "ref no", "ma tham chieu", "so giao dich"], ["ref", "ma"]),
        ("credit", ["ghi co", "so tien co", "phat sinh co", "tien vao", "credit", "so tien vao"], ["co", "thu", "cr"]),
        ("debit", ["ghi no", "so tien no", "phat sinh no", "tien ra", "debit", "so tien ra"], ["no", "chi", "dr"]),
        ("date", ["ngay giao dich", "ngay gd", "ngay hach toan", "ngay hieu luc", "transaction date", "posting date", "value date", "ngay"], ["date"]),
        ("description", ["noi dung", "dien giai", "mo ta", "description", "details", "chi tiet", "transaction detail"], []),
        ("amount", ["so tien", "amount"], []),
    ];

    /// <summary>Lower-case, no Vietnamese accents, single spaces, no punctuation.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var decomposed = text.Trim().ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>The header row (1-based) and columns, or null when no row looks like a statement header (date + money).</summary>
    public static StatementColumnMap? Detect(SheetTable sheet)
    {
        StatementColumnMap? best = null;
        var bestScore = 0;
        for (var r = 0; r < Math.Min(HeaderScanRows, sheet.Rows.Count); r++)
        {
            var map = DetectRow(sheet.Rows[r], r + 1, out var score);
            if (map is not null && score > bestScore) { best = map; bestScore = score; }
        }
        return best;
    }

    private static StatementColumnMap? DetectRow(IReadOnlyList<string> row, int rowNo, out int score)
    {
        score = 0;
        var headers = row.Select(Normalize).ToList();
        var found = new Dictionary<string, int>();
        foreach (var (field, contains, exact) in Fields)
        {
            for (var c = 0; c < headers.Count; c++)
            {
                var h = headers[c];
                if (h.Length == 0 || found.ContainsValue(c) || h.Length > 60) continue;
                if (field is "credit" or "debit" or "amount" && Excluded.Any(h.Contains)) continue;
                if (exact.Contains(h) || contains.Any(k => h == k || h.StartsWith(k + " ") || h.EndsWith(" " + k) || h.Contains(" " + k + " ") || (k.Contains(' ') && h.Contains(k))))
                {
                    found[field] = c;
                    break;
                }
            }
        }
        if (found.TryGetValue("balance", out var bc) && Normalize(row[bc]).Contains("dau ky")) found.Remove("balance");   // "Số dư đầu kỳ" title cell
        if (!found.ContainsKey("date")) return null;
        var hasTwo = found.ContainsKey("credit") || found.ContainsKey("debit");
        if (!hasTwo && !found.ContainsKey("amount")) return null;
        score = found.Count;
        int? Col(string f) => found.TryGetValue(f, out var c) ? c : null;
        return new StatementColumnMap(rowNo, found["date"], Col("credit"), Col("debit"), hasTwo ? null : Col("amount"), Col("reference"), Col("description"),
            Col("counterpartyName"), Col("counterpartyAccount"), Col("balance"));
    }

    /// <summary>Parses the first sheet with a recognisable header (or with <paramref name="map"/> on the first sheet that has rows).</summary>
    public static ParsedStatement Parse(IReadOnlyList<SheetTable> sheets, StatementColumnMap? map = null)
    {
        foreach (var sheet in sheets)
        {
            if (sheet.Rows.Count == 0) continue;
            var m = map ?? Detect(sheet);
            if (m is null) continue;
            return Parse(sheet, m);
        }
        var first = sheets.FirstOrDefault(s => s.Rows.Count > 0);
        return new ParsedStatement(first?.Name ?? "", null, [], [], []);
    }

    public static ParsedStatement Parse(SheetTable sheet, StatementColumnMap m)
    {
        var headerIndex = m.HeaderRow - 1;
        var headers = headerIndex >= 0 && headerIndex < sheet.Rows.Count ? sheet.Rows[headerIndex] : [];
        var lines = new List<StatementLineDraft>();
        var errors = new List<StatementRowError>();
        if (m.CreditColumn is null && m.DebitColumn is null && m.AmountColumn is null)
            return new ParsedStatement(sheet.Name, m, headers, lines, [new StatementRowError(m.HeaderRow, "Chưa chọn cột số tiền.")]);
        for (var r = Math.Max(0, headerIndex + 1); r < sheet.Rows.Count; r++)
        {
            var row = sheet.Rows[r];
            var rowNo = r + 1;
            string Cell(int? c) => c is { } i && i >= 0 && i < row.Count ? row[i].Trim() : "";
            if (row.All(string.IsNullOrWhiteSpace)) continue;
            var date = ParseDate(Cell(m.DateColumn));
            if (date is null) continue;   // titles, totals, footers
            decimal? credit = null, debit = null;
            var bad = false;
            if (m.AmountColumn is not null)
            {
                var raw = Cell(m.AmountColumn);
                if (raw.Length > 0)
                {
                    if (ParseAmount(raw) is { } a) { if (a > 0) credit = a; else if (a < 0) debit = -a; }
                    else bad = true;
                }
            }
            else
            {
                foreach (var (col, isCredit) in new[] { (m.CreditColumn, true), (m.DebitColumn, false) })
                {
                    var raw = Cell(col);
                    if (raw.Length == 0 || raw is "-") continue;
                    if (ParseAmount(raw) is { } a) { if (isCredit) credit = Math.Abs(a); else debit = Math.Abs(a); }
                    else bad = true;
                }
            }
            if (bad) { errors.Add(new StatementRowError(rowNo, "Số tiền không đọc được.")); continue; }
            if (credit is > 0 && debit is > 0) { errors.Add(new StatementRowError(rowNo, "Dòng có cả tiền vào và tiền ra.")); continue; }
            var amount = credit is > 0 ? credit.Value : debit ?? 0;
            if (amount <= 0) continue;   // opening balance or a row without money
            if (amount != decimal.Round(amount, 0)) { errors.Add(new StatementRowError(rowNo, "Số tiền có phần lẻ dưới 1 đồng.")); continue; }
            if (amount > 999_999_999_999_999m) { errors.Add(new StatementRowError(rowNo, "Số tiền quá lớn.")); continue; }
            var balance = m.BalanceColumn is null ? null : ParseAmount(Cell(m.BalanceColumn));
            if (balance is { } bv && (bv != decimal.Round(bv, 0) || Math.Abs(bv) > 999_999_999_999_999m)) balance = null;
            lines.Add(new StatementLineDraft(rowNo, date.Value, credit is > 0 ? "IN" : "OUT", amount, Clip(Cell(m.ReferenceColumn), 100),
                Clip(Cell(m.DescriptionColumn), 1000), Clip(Cell(m.CounterpartyNameColumn), 255), Clip(Cell(m.CounterpartyAccountColumn), 50), balance));
        }
        return new ParsedStatement(sheet.Name, m, headers, lines, errors);
    }

    /// <summary>Checks the running balances of the lines in file order; null when the file has no balance column.</summary>
    public static StatementBalanceCheck? CheckBalances(StatementColumnMap? map, IReadOnlyList<StatementLineDraft> lines) =>
        CheckBalances(map?.BalanceColumn is not null, lines);

    /// <param name="hasBalances">The source gives a running balance per line (a balance column, MT940, a bank API).</param>
    public static StatementBalanceCheck? CheckBalances(bool hasBalances, IReadOnlyList<StatementLineDraft> lines)
    {
        if (!hasBalances || lines.Count == 0) return null;
        var missing = lines.Count(l => l.Balance is null);
        if (missing > 0) return new StatementBalanceCheck(false, null, null, null, null, lines.First(l => l.Balance is null).RowNo, missing);
        static decimal Signed(StatementLineDraft l) => l.Direction == "IN" ? l.Amount : -l.Amount;
        int? BrokenAsc()
        {
            for (var i = 1; i < lines.Count; i++)
                if (lines[i].Balance != lines[i - 1].Balance + Signed(lines[i])) return lines[i].RowNo;
            return null;
        }
        int? BrokenDesc()
        {
            for (var i = 0; i < lines.Count - 1; i++)
                if (lines[i].Balance != lines[i + 1].Balance + Signed(lines[i])) return lines[i].RowNo;
            return null;
        }
        var newestFirst = lines[0].TxnDate > lines[^1].TxnDate;
        var closingDate = lines.Max(l => l.TxnDate);
        StatementBalanceCheck Asc() => new(true, "ASC", lines[0].Balance - Signed(lines[0]), lines[^1].Balance, closingDate, null, 0);
        StatementBalanceCheck Desc() => new(true, "DESC", lines[^1].Balance - Signed(lines[^1]), lines[0].Balance, closingDate, null, 0);
        var asc = BrokenAsc();
        var desc = lines.Count > 1 ? BrokenDesc() : lines[0].RowNo;
        if (newestFirst)
        {
            if (desc is null) return Desc();
            if (asc is null) return Asc();
            return new StatementBalanceCheck(false, "DESC", null, null, null, desc, 0);
        }
        if (asc is null) return Asc();
        if (desc is null) return Desc();
        return new StatementBalanceCheck(false, "ASC", null, null, null, asc, 0);
    }

    private static string? Clip(string s, int max) => s.Length == 0 ? null : s.Length <= max ? s : s[..max];

    private static readonly string[] DateFormats =
    [
        "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy", "dd.MM.yyyy", "yyyy-MM-dd", "yyyy/MM/dd", "dd/MM/yy", "d/M/yy",
        "dd/MM/yyyy HH:mm:ss", "dd/MM/yyyy HH:mm", "d/M/yyyy H:mm:ss", "d/M/yyyy H:mm", "dd-MM-yyyy HH:mm:ss", "dd-MM-yyyy HH:mm",
        "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm",
    ];

    /// <summary>dd/MM/yyyy (day first, as Vietnamese banks write it), ISO, or an Excel serial date number.</summary>
    public static DateOnly? ParseDate(string? raw)
    {
        var s = raw?.Trim();
        if (string.IsNullOrEmpty(s)) return null;
        if (DateTime.TryParseExact(s, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var d))
            return DateOnly.FromDateTime(d);
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial is >= 30000 and <= 80000)
            return DateOnly.FromDateTime(DateTime.FromOADate(Math.Floor(serial)));
        return null;
    }

    /// <summary>
    /// A money cell: "1.000.000", "1,000,000", "1000000.00", "1 000 000 VND", "+1.000.000", "-250,000", "(250.000)". When both separators occur, the last
    /// one is the decimal point; a single separator followed by exactly three digits in every group is a thousands separator.
    /// </summary>
    public static decimal? ParseAmount(string? raw)
    {
        var s = raw?.Trim();
        if (string.IsNullOrEmpty(s)) return null;
        var negative = false;
        if (s.StartsWith('(') && s.EndsWith(')')) { negative = true; s = s[1..^1]; }
        var sb = new StringBuilder();
        foreach (var c in s)
        {
            if (char.IsDigit(c) || c is '.' or ',') sb.Append(c);
            else if (c is '-' && sb.Length == 0) negative = !negative;
            else if (c is '+' or ' ' or ' ' && sb.Length == 0) continue;
            else if (c is ' ' or ' ' or '\'') continue;
            else if (char.IsLetter(c) || c is '₫') continue;   // VND, đ, ₫, CR/DR
            else return null;
        }
        var t = sb.ToString();
        if (t.Length == 0 || !t.Any(char.IsDigit)) return null;
        var lastDot = t.LastIndexOf('.');
        var lastComma = t.LastIndexOf(',');
        string normalized;
        if (lastDot >= 0 && lastComma >= 0)
        {
            var dec = lastDot > lastComma ? '.' : ',';
            var group = dec == '.' ? ',' : '.';
            normalized = t.Replace(group.ToString(), "").Replace(dec, '.');
        }
        else if (lastDot >= 0 || lastComma >= 0)
        {
            var sep = lastDot >= 0 ? '.' : ',';
            var parts = t.Split(sep);
            var thousands = parts.Length > 2 || (parts.Length == 2 && parts[1].Length == 3 && parts[0].Length is >= 1 and <= 3 && parts[0] != "0");
            if (parts.Length > 2 && parts.Skip(1).Any(p => p.Length != 3)) return null;
            normalized = thousands ? t.Replace(sep.ToString(), "") : t.Replace(sep, '.');
        }
        else normalized = t;
        if (!decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)) return null;
        return negative ? -v : v;
    }
}
