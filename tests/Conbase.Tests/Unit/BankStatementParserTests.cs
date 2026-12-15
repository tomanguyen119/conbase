using Conbase.Application.Documents;
using Conbase.Application.Finance;
using Xunit;

namespace Conbase.Tests.Unit;

public class BankStatementParserTests
{
    private static SheetTable Sheet(params string[][] rows) => new("S", rows.Select(r => (IReadOnlyList<string>)r.ToList()).ToList());

    [Theory]
    [InlineData("1.000.000", 1_000_000)]
    [InlineData("1,000,000", 1_000_000)]
    [InlineData("1000000.00", 1_000_000)]
    [InlineData("1 000 000 VND", 1_000_000)]
    [InlineData("2.500.000,50", 2_500_000.5)]
    [InlineData("2,500,000.50", 2_500_000.5)]
    [InlineData("+22.000", 22_000)]
    [InlineData("-120000", -120_000)]
    [InlineData("(250.000)", -250_000)]
    [InlineData("12,500", 12_500)]
    [InlineData("0.5", 0.5)]
    [InlineData("1234,5", 1234.5)]
    [InlineData("1500000 đ", 1_500_000)]
    public void Reads_money_in_the_usual_formats(string raw, double expected) => Assert.Equal((decimal)expected, BankStatementParser.ParseAmount(raw));

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1.00.000")]
    [InlineData("12/03")]
    public void Never_guesses_unreadable_money(string raw) => Assert.Null(BankStatementParser.ParseAmount(raw));

    [Theory]
    [InlineData("05/03/2026", 2026, 3, 5)]
    [InlineData("5/3/2026", 2026, 3, 5)]
    [InlineData("05-03-2026 14:22:10", 2026, 3, 5)]
    [InlineData("2026-03-05", 2026, 3, 5)]
    [InlineData("46086", 2026, 3, 5)]   // Excel serial date
    public void Reads_dates_day_first(string raw, int y, int m, int d) => Assert.Equal(new DateOnly(y, m, d), BankStatementParser.ParseDate(raw));

    [Fact]
    public void Finds_the_header_below_the_title_and_skips_totals()
    {
        var sheet = Sheet(
            ["NGÂN HÀNG TMCP NGOẠI THƯƠNG"],
            ["SAO KÊ TÀI KHOẢN", "", "Từ ngày 01/03/2026"],
            ["STT", "Ngày GD", "Số bút toán", "Tên tài khoản đối ứng", "Tài khoản đối ứng", "Phát sinh nợ", "Phát sinh có", "Số dư", "Diễn giải"],
            ["1", "05/03/2026", "FT001", "CONG TY ABC", "0071000123", "", "15.000.000", "15.000.000", "TT HD 12"],
            ["2", "06/03/2026", "FT002", "", "", "22.000", "", "14.978.000", "Phi"],
            ["", "Cộng phát sinh", "", "", "", "22.000", "15.000.000", "", ""]);
        var map = BankStatementParser.Detect(sheet)!;
        Assert.Equal(new StatementColumnMap(3, 1, 6, 5, null, 2, 8, 3, 4, 7), map);
        var p = BankStatementParser.Parse(sheet, map);
        Assert.Empty(p.Errors);
        Assert.Equal(2, p.Lines.Count);
        Assert.Equal(new StatementLineDraft(4, new DateOnly(2026, 3, 5), "IN", 15_000_000m, "FT001", "TT HD 12", "CONG TY ABC", "0071000123", 15_000_000m),
            p.Lines[0]);
        Assert.Equal(new StatementBalanceCheck(true, "ASC", 0m, 14_978_000m, new DateOnly(2026, 3, 6), null, 0), BankStatementParser.CheckBalances(map, p.Lines));
        Assert.Equal(("OUT", 22_000m), (p.Lines[1].Direction, p.Lines[1].Amount));
    }

    [Fact]
    public void Signed_amount_column_and_row_errors()
    {
        var sheet = Sheet(
            ["Posting Date", "Description", "Amount", "Balance"],
            ["2026-03-05", "Customer", "1500000", "1500000"],
            ["2026-03-06", "Fee", "-11000", "1489000"],
            ["2026-03-07", "Broken", "12/03", ""],
            ["2026-03-08", "Cents", "100.5", ""]);
        var p = BankStatementParser.Parse([sheet]);
        Assert.Equal((2, null as int?), (p.Map!.AmountColumn, p.Map.CreditColumn));
        Assert.Equal(["IN", "OUT"], p.Lines.Select(l => l.Direction));
        Assert.Equal([4, 5], p.Errors.Select(e => e.RowNo));
    }

    [Fact]
    public void Balances_newest_first_broken_or_missing()
    {
        var desc = Sheet(
            ["Ngày", "Ghi nợ", "Ghi có", "Số dư"],
            ["07/03/2026", "50.000", "", "1.950.000"],
            ["06/03/2026", "", "1.000.000", "2.000.000"],
            ["05/03/2026", "", "1.000.000", "1.000.000"]);
        var p = BankStatementParser.Parse([desc]);
        Assert.Equal(new StatementBalanceCheck(true, "DESC", 0m, 1_950_000m, new DateOnly(2026, 3, 7), null, 0), BankStatementParser.CheckBalances(p.Map, p.Lines));

        var broken = Sheet(
            ["Ngày", "Ghi nợ", "Ghi có", "Số dư"],
            ["05/03/2026", "", "1.000.000", "1.000.000"],
            ["06/03/2026", "", "1.000.000", "2.500.000"]);
        p = BankStatementParser.Parse([broken]);
        Assert.Equal((false, 3 as int?), (BankStatementParser.CheckBalances(p.Map, p.Lines)!.Consistent, BankStatementParser.CheckBalances(p.Map, p.Lines)!.BrokenRowNo));

        var missing = Sheet(
            ["Ngày", "Ghi nợ", "Ghi có", "Số dư"],
            ["05/03/2026", "", "1.000.000", "1.000.000"],
            ["06/03/2026", "", "1.000.000", ""]);
        p = BankStatementParser.Parse([missing]);
        Assert.Equal(new StatementBalanceCheck(false, null, null, null, null, 3, 1), BankStatementParser.CheckBalances(p.Map, p.Lines));

        var none = Sheet(["Ngày", "Ghi có"], ["05/03/2026", "1.000.000"]);
        p = BankStatementParser.Parse([none]);
        Assert.Null(p.Map!.BalanceColumn);
        Assert.Null(BankStatementParser.CheckBalances(p.Map, p.Lines));
    }

    [Fact]
    public void No_header_means_no_map()
    {
        Assert.Null(BankStatementParser.Detect(Sheet(["a", "b"], ["1", "2"])));
        Assert.Null(BankStatementParser.Parse([Sheet(["a", "b"])]).Map);
    }
}
