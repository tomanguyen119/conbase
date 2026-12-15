using System.Text;
using Conbase.Application.Finance;
using Conbase.Infrastructure.Contracts;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>Statement files other than .xlsx / .csv: the several things banks call ".xls", and SWIFT MT940.</summary>
public class StatementFormatTests
{
    /// <summary>A real Excel 97-2003 (BIFF8) workbook: title row, header on row 3, a date cell formatted dd/MM/yyyy, numbers, Vietnamese text.</summary>
    internal const string BiffXls = "0M8R4KGxGuEAAAAAAAAAAAAAAAAAAAAAPgADAP7/CQAGAAAAAAAAAAAAAAABAAAACQAAAAAAAAAAEAAA/v///wAAAAD+////AAAAAAgAAAD///////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////8JCBAAAAYFALsNzAcAAAAABgAAAOEAAgCwBMEAAgAAAOIAAABcAHAATm9uZSAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgIEIAAgCwBGEBAgAAAD0BBAABAAIAnAACAA4AGQACAAAAEgACAAAAYwACAAAAEwACAAAArwECAAAAvAECAAAAQAACAAAAjQACAAAAPQASAOABWgDPP04qOAAAAAAAAQBYAiIAAgAAAA4AAgABALcBAgAAANoAAgAAADEAFQDIAAAA/3+QAQAAAAABAAUAQXJpYWwxABUAyAAAAP9/kAEAAAAAAQAFAEFyaWFsMQAVAMgAAAD/f5ABAAAAAAEABQBBcmlhbDEAFQDIAAAA/3+QAQAAAAABAAUAQXJpYWwxABUAyAAAAP9/kAEAAAAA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AAAAAAEPAP0ACgAAAAAAEQALAAAAPgISALYAAAAAAEAAAAAAAAAAAAAAAAoAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAQAAAAIAAAADAAAABAAAAAUAAAAGAAAABwAAAP7////9/////v////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////9SAG8AbwB0ACAARQBuAHQAcgB5AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAFgAFAf//////////AQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAP7///8AAAAAAAAAAFcAbwByAGsAYgBvAG8AawAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAASAAIB////////////////AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAH///////////////8AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAD+////AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAf///////////////wAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAP7///8AAAAAAAAAAA==";

    private static IReadOnlyList<Conbase.Application.Documents.SheetTable> ReadXls(byte[] bytes) => new SpreadsheetReader().Read(new MemoryStream(bytes), "saoke.xls");

    private static void AssertStatement(IReadOnlyList<Conbase.Application.Documents.SheetTable> sheets)
    {
        var p = BankStatementParser.Parse(sheets);
        Assert.NotNull(p.Map);
        Assert.Empty(p.Errors);
        Assert.Equal(2, p.Lines.Count);
        Assert.Equal((new DateOnly(2026, 3, 2), "IN", 1_500_000m, "FT001", "Thu tiền khách hàng A", 1_500_000m),
            (p.Lines[0].TxnDate, p.Lines[0].Direction, p.Lines[0].Amount, p.Lines[0].Reference, p.Lines[0].Description, p.Lines[0].Balance));
        Assert.Equal((new DateOnly(2026, 3, 3), "OUT", 25_000m, 1_475_000m), (p.Lines[1].TxnDate, p.Lines[1].Direction, p.Lines[1].Amount, p.Lines[1].Balance));
        Assert.True(BankStatementParser.CheckBalances(p.Map, p.Lines)!.Consistent);
    }

    [Fact]
    public void Reads_a_binary_excel_97_workbook() => AssertStatement(ReadXls(Convert.FromBase64String(BiffXls)));

    [Fact]
    public void Reads_an_html_table_saved_as_xls()
    {
        var html = """
            <html><head><meta http-equiv="Content-Type" content="text/html; charset=utf-8"><style>td{mso-number-format:"\@"}</style></head><body>
            <table border=1><tr><td colspan=6><b>SAO K&Ecirc; T&Agrave;I KHO&#7842;N</b></td></tr>
            <tr><th>Ngày giao dịch</th><th>Số tham chiếu</th><th>Ghi nợ</th><th>Ghi có</th><th>Số dư</th><th>Nội dung</th></tr>
            <tr><td>02/03/2026</td><td>FT001</td><td></td><td>1.500.000</td><td>1.500.000</td><td>Thu tiền<br>khách hàng A</td></tr>
            <tr><td>03/03/2026</td><td>FT002</td><td>25.000</td><td>&nbsp;</td><td>1.475.000</td><td>Phí chuyển tiền</td></tr>
            </table></body></html>
            """;
        var sheets = ReadXls(Encoding.UTF8.GetBytes(html));
        Assert.Equal("SAO KÊ TÀI KHOẢN", sheets[0].Rows[0][0]);
        var p = BankStatementParser.Parse(sheets);
        Assert.Equal("Thu tiền khách hàng A", p.Lines[0].Description);
        AssertStatement(sheets);
    }

    [Fact]
    public void Reads_an_xml_spreadsheet_2003_with_index_gaps()
    {
        var xml = """
            <?xml version="1.0"?>
            <Workbook xmlns="urn:schemas-microsoft-com:office:spreadsheet" xmlns:ss="urn:schemas-microsoft-com:office:spreadsheet">
             <Worksheet ss:Name="SaoKe"><Table>
              <Row><Cell><Data ss:Type="String">SAO KÊ</Data></Cell></Row>
              <Row ss:Index="3"><Cell><Data ss:Type="String">Ngày giao dịch</Data></Cell><Cell><Data ss:Type="String">Số tham chiếu</Data></Cell>
               <Cell><Data ss:Type="String">Ghi nợ</Data></Cell><Cell><Data ss:Type="String">Ghi có</Data></Cell><Cell><Data ss:Type="String">Số dư</Data></Cell>
               <Cell><Data ss:Type="String">Nội dung</Data></Cell></Row>
              <Row><Cell><Data ss:Type="DateTime">2026-03-02T00:00:00.000</Data></Cell><Cell><Data ss:Type="String">FT001</Data></Cell>
               <Cell ss:Index="4"><Data ss:Type="Number">1500000</Data></Cell><Cell><Data ss:Type="Number">1500000</Data></Cell>
               <Cell><Data ss:Type="String">Thu tiền khách hàng A</Data></Cell></Row>
              <Row><Cell><Data ss:Type="DateTime">2026-03-03T00:00:00.000</Data></Cell><Cell><Data ss:Type="String">FT002</Data></Cell>
               <Cell><Data ss:Type="Number">25000</Data></Cell><Cell/><Cell><Data ss:Type="Number">1475000</Data></Cell>
               <Cell><Data ss:Type="String">Phí chuyển tiền</Data></Cell></Row>
             </Table></Worksheet></Workbook>
            """;
        var sheets = ReadXls(Encoding.UTF8.GetBytes(xml));
        Assert.Equal("SaoKe", sheets[0].Name);
        AssertStatement(sheets);
    }

    [Fact]
    public void Reads_tab_separated_text_saved_as_xls() =>
        AssertStatement(ReadXls(Encoding.UTF8.GetBytes(
            "SAO KÊ\n\nNgày giao dịch\tSố tham chiếu\tGhi nợ\tGhi có\tSố dư\tNội dung\n02/03/2026\tFT001\t\t1.500.000\t1.500.000\tThu tiền khách hàng A\n" +
            "03/03/2026\tFT002\t25.000\t\t1.475.000\tPhí chuyển tiền\n")));

    [Fact]
    public void Refuses_xls_content_it_does_not_recognise() =>
        Assert.Throws<InvalidDataException>(() => ReadXls(Encoding.UTF8.GetBytes("this is not a spreadsheet")));

    [Fact]
    public void Xml_spreadsheet_with_a_dtd_is_refused()
    {
        var xml = """
            <?xml version="1.0"?><!DOCTYPE x [<!ENTITY e SYSTEM "file:///etc/passwd">]>
            <Workbook xmlns="urn:schemas-microsoft-com:office:spreadsheet"><Worksheet><Table><Row><Cell><Data>&e;</Data></Cell></Row></Table></Worksheet></Workbook>
            """;
        Assert.Throws<System.Xml.XmlException>(() => ReadXls(Encoding.UTF8.GetBytes(xml)));
    }

    // ------------------------------------------------------------------ MT940
    private const string Mt940 = """
        {1:F01VCBVVNVXAXXX0000000000}{2:O9401200260303VCBVVNVXAXXX00000000002603031200N}{4:
        :20:STMT260302
        :25:VCBVVNVX/0011004012345
        :28C:61/1
        :60F:C260301VND10000000,
        :61:2603020302C1500000,NTRFFT26061ABCD//FT26061XYZ
        :86:/ORDP//NAME/CONG TY CO PHAN ABC/ACCT/0071000123456/REMI/THANH TOAN HD 01/2026
        :61:2603030303D25000,NCHGNONREF//FEE260303
        PHI CHUYEN TIEN
        :86:PHI CHUYEN TIEN
        DIEN TU
        :62F:C260303VND11475000,
        -}
        {1:F01VCBVVNVXAXXX0000000000}{2:O9401200260304VCBVVNVXAXXX00000000002603041200N}{4:
        :20:STMT260304
        :25:VCBVVNVX/0011004012345
        :60F:C260303VND11475000,
        :61:260304RD300000,NTRFNONREF
        :86:?20HOAN TIEN?21DON HANG 77?32NGUYEN VAN?33 A?31123456789
        :62F:C260304VND11775000,
        -}
        """;

    [Fact]
    public void Mt940_statements_become_statement_lines_with_running_balances()
    {
        var r = Mt940Parser.Parse(Mt940);
        Assert.Empty(r.Errors);
        Assert.Equal(2, r.Statements.Count);
        Assert.Equal(("0011004012345", "VND", 10_000_000m, 11_475_000m, false), (Mt940Parser.Digits(r.Statements[0].Account), r.Statements[0].Currency,
            r.Statements[0].Opening, r.Statements[0].Closing, r.Statements[0].BalanceMismatch));
        var p = BankStatementParser.Parse(r.Sheet, Mt940Parser.Map);
        Assert.Empty(p.Errors);
        Assert.Equal(3, p.Lines.Count);
        var a = p.Lines[0];
        Assert.Equal((new DateOnly(2026, 3, 2), "IN", 1_500_000m, "FT26061XYZ", "CONG TY CO PHAN ABC", "0071000123456", "THANH TOAN HD 01/2026", 11_500_000m),
            (a.TxnDate, a.Direction, a.Amount, a.Reference, a.CounterpartyName, a.CounterpartyAccount, a.Description, a.Balance));
        var fee = p.Lines[1];
        Assert.Equal(("OUT", 25_000m, "FEE260303", "PHI CHUYEN TIEN DIEN TU PHI CHUYEN TIEN", 11_475_000m),
            (fee.Direction, fee.Amount, fee.Reference, fee.Description, fee.Balance));
        // RD = reversal of a debit = money in; "?" sub-fields give the counterparty; NONREF is no reference
        var rev = p.Lines[2];
        Assert.Equal(("IN", 300_000m, (string?)null, "NGUYEN VAN A", "123456789", "HOAN TIEN DON HANG 77", 11_775_000m),
            (rev.Direction, rev.Amount, rev.Reference, rev.CounterpartyName, rev.CounterpartyAccount, rev.Description, rev.Balance));
        var check = BankStatementParser.CheckBalances(true, p.Lines)!;
        Assert.Equal((true, 10_000_000m, 11_775_000m, new DateOnly(2026, 3, 4)), (check.Consistent, check.Opening, check.Closing, check.ClosingDate));
    }

    [Fact]
    public void Mt940_closing_balance_that_does_not_add_up_breaks_the_balance_check()
    {
        var r = Mt940Parser.Parse(Mt940.Replace(":62F:C260303VND11475000,", ":62F:C260303VND11400000,"));
        Assert.True(r.Statements[0].BalanceMismatch);
        var p = BankStatementParser.Parse(r.Sheet, Mt940Parser.Map);
        var check = BankStatementParser.CheckBalances(true, p.Lines)!;
        Assert.False(check.Consistent);
    }

    [Fact]
    public void Mt940_bad_lines_are_reported_not_guessed()
    {
        var r = Mt940Parser.Parse(":20:X\n:25:123456\n:60F:C260301VND0,\n:61:2603XXC1000,NTRFNONREF\n:61:260302C,NTRFNONREF\n:62F:C260302VND0,\n");
        Assert.Equal([4, 5], r.Errors.Select(e => e.RowNo));
        Assert.Single(r.Sheet.Rows);   // header only
    }

    [Theory]
    [InlineData("VCBVVNVX/0011004012345", "0011004012345", true)]
    [InlineData("0011004012345VND", "001-100-401-2345", true)]
    [InlineData("12345", "9912345", false)]
    [InlineData("0011004012345", "0011004099999", false)]
    public void Mt940_account_identification_is_compared_by_digits(string mt, string accountNo, bool same) => Assert.Equal(same, Mt940Parser.SameAccount(mt, accountNo));

    [Fact]
    public void Entry_date_across_new_year_takes_the_nearest_year()
    {
        var r = Mt940Parser.Parse(":20:X\n:25:1\n:60F:C251231VND0,\n:61:2512310102C1000,NTRFNONREF\n:62F:C260102VND1000,\n");
        Assert.Equal("2026-01-02", r.Sheet.Rows[1][0]);
    }
}
