using Conbase.Application.Estimates;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>Estimating library (V076): legal validity from dates, search keys and similarity, the norm / price file reader.</summary>
public class EstimateLibraryUnitTests
{
    private static readonly DateOnly D = new(2026, 6, 1);

    [Fact]
    public void Legal_validity_comes_from_the_dates_and_the_documents_that_replace_or_amend_it()
    {
        Assert.Equal(LegalValidity.Unknown, LegalValidity.Of(null, null, null, [], D));
        Assert.Equal(LegalValidity.NotYet, LegalValidity.Of(D.AddDays(1), null, null, [], D));
        Assert.Equal(LegalValidity.Effective, LegalValidity.Of(D, null, null, [], D));
        Assert.Equal(LegalValidity.Effective, LegalValidity.Of(D.AddYears(-1), D, null, [], D));             // last day still in force
        Assert.Equal(LegalValidity.Expired, LegalValidity.Of(D.AddYears(-1), D.AddDays(-1), null, [], D));
        Assert.Equal(LegalValidity.Effective, LegalValidity.Of(D.AddYears(-1), null, D.AddDays(1), [], D)); // replacement not yet in force
        Assert.Equal(LegalValidity.Replaced, LegalValidity.Of(D.AddYears(-1), null, D, [], D));
        Assert.Equal(LegalValidity.Amended, LegalValidity.Of(D.AddYears(-1), null, null, [D.AddMonths(1), D.AddDays(-3)], D));
        Assert.Equal(LegalValidity.Effective, LegalValidity.Of(D.AddYears(-1), null, null, [D.AddMonths(1), null], D));
        Assert.True(LegalValidity.IsUsable(LegalValidity.Amended));
        Assert.False(LegalValidity.IsUsable(LegalValidity.Unknown));
        Assert.False(LegalValidity.IsUsable(LegalValidity.Replaced));
        Assert.Equal("đã bị thay thế", LegalValidity.Label(LegalValidity.Replaced));
    }

    [Fact]
    public void Search_keys_fold_accents_and_similarity_tolerates_typos()
    {
        Assert.Equal("af11111 be tong lot mong da 4x6", LibrarySearch.Key("AF.11111", "Bê tông lót móng, đá 4x6"));
        Assert.Equal(["be", "tong", "250"], LibrarySearch.Words("Bê  tông M 250 bê"));
        Assert.True(LibrarySearch.LooksLikeCode("AF.11111"));
        Assert.True(LibrarySearch.LooksLikeCode("V0001"));
        Assert.False(LibrarySearch.LooksLikeCode("bê tông"));
        Assert.False(LibrarySearch.LooksLikeCode(""));
        var exact = LibrarySearch.Similarity("bê tông móng", "Bê tông móng đá 1x2 mác 250");
        var typo = LibrarySearch.Similarity("be tong mog", "Bê tông móng đá 1x2 mác 250");
        var other = LibrarySearch.Similarity("be tong mog", "Lắp dựng cốt thép cột");
        Assert.Equal(1m, exact);
        Assert.True(typo >= 0.45m, $"typo {typo}");
        Assert.True(other < 0.3m, $"other {other}");
    }

    private static List<IReadOnlyList<string>> Rows(params string[][] rows) => rows.Select(r => (IReadOnlyList<string>)r.ToList()).ToList();

    [Fact]
    public void Norm_reader_reads_the_grouped_layout_with_group_headings_and_reports_rows()
    {
        var rows = Rows(
            ["ĐỊNH MỨC DỰ TOÁN – PHẦN XÂY DỰNG"],
            [],
            ["Chương", "Mã hiệu", "Tên công tác", "Đơn vị", "Mã tài nguyên", "Tên tài nguyên", "Đơn vị tài nguyên", "Hao phí"],
            ["AF.1", "AF.11111", "Bê tông lót móng đá 4x6, chiều rộng ≤ 250 cm", "m3", "", "", "", ""],
            ["", "", "", "", "", "Vật liệu:", "", ""],
            ["", "", "", "", "V001", "Xi măng PCB30", "kg", "200,85"],
            ["", "", "", "", "", "Cát vàng", "m3", "0.531"],
            ["", "", "", "", "", "Nhân công:", "", ""],
            ["", "", "", "", "N3", "Nhân công 3,0/7", "công", "1,64"],
            ["", "", "", "", "", "Máy thi công:", "", ""],
            ["", "", "", "", "", "Máy trộn 250l", "ca", "0,095"],
            ["AF.1", "AF.11112", "Bê tông lót móng rộng > 250 cm", "m3", "", "", "", ""],
            ["", "", "", "", "", "Xi măng PCB30", "kg", "abc"],
            ["", "", "", "", "", "Cát vàng", "", "0.5"],
            ["", "", "", "", "", "Không rõ loại", "m3", "0.1"],
            ["", "AF.11113", "", "m3", "", "", "", ""]);
        var cols = LibraryImportReader.FindNormColumns(rows)!;
        Assert.Equal(2, cols.Header);
        var (norms, errors) = LibraryImportReader.ReadNorms(rows, cols);
        Assert.Equal(2, norms.Count);
        var n = norms[0];
        Assert.Equal(("AF.11111", "m3", "AF.1", 4), (n.NormCode, n.UomText, n.Chapter, n.Row));
        Assert.Equal(4, n.Components.Count);
        Assert.Equal(("V001", "MATERIAL", 200.85m), (n.Components[0].ResourceCode, n.Components[0].ResourceType, n.Components[0].Consumption));
        Assert.Equal(("LABOR", 1.64m), (n.Components[2].ResourceType, n.Components[2].Consumption));
        Assert.Equal(("EQUIPMENT", 0.095m), (n.Components[3].ResourceType, n.Components[3].Consumption));
        Assert.Empty(norms[1].Components);
        // errors carry their row: bad number, unknown type (no heading under AF.11112), missing name
        Assert.Contains(errors, e => e.Row == 13 && e.Message.Contains("abc"));
        Assert.Contains(errors, e => e.Row == 14 && e.Message.Contains("loại hao phí"));
        Assert.Contains(errors, e => e.Row == 15 && e.Message.Contains("loại hao phí"));
        Assert.Contains(errors, e => e.Row == 16 && e.Message.Contains("thiếu tên công tác"));
    }

    [Fact]
    public void Norm_reader_reads_the_flat_layout_with_a_type_column()
    {
        var rows = Rows(
            ["Mã hiệu", "Tên công tác", "Đơn vị", "Loại", "Tên tài nguyên", "Đơn vị tài nguyên", "Hao phí"],
            ["AB.111", "Đào đất", "100m3", "NC", "Nhân công 3/7", "công", "5"],
            ["AB.111", "Đào đất", "100m3", "M", "Máy đào 0,8m3", "ca", "0,25"],
            ["AB.112", "Đào đất cấp II", "100m3", "VL", "Gỗ ván", "m3", "0.0123456"]);
        var cols = LibraryImportReader.FindNormColumns(rows)!;
        var (norms, errors) = LibraryImportReader.ReadNorms(rows, cols);
        Assert.Equal(2, norms.Count);
        Assert.Equal(2, norms[0].Components.Count);
        Assert.Empty(norms[1].Components);
        Assert.Contains(errors, e => e.Row == 4 && e.Message.Contains("6 chữ số"));
        Assert.Null(LibraryImportReader.FindNormColumns(Rows(["A", "B"], ["1", "2"])));
    }

    [Fact]
    public void Price_reader_reads_prices_vat_and_types()
    {
        var rows = Rows(
            ["BẢNG GIÁ VẬT LIỆU XÂY DỰNG QUÝ IV/2026"],
            ["STT", "Mã tài nguyên", "Tên tài nguyên", "Đơn vị", "Loại", "Đơn giá", "Thuế GTGT %", "Ghi chú"],
            ["", "", "I. Vật liệu", "", "", "", "", ""],
            ["1", "V001", "Xi măng PCB30", "kg", "VL", "1.650", "8", "Tại TP"],
            ["2", "", "Dầu diesel", "lít", "NL", "21500,5", "0,1", ""],
            ["3", "", "Thép", "kg", "XYZ", "18000", "", ""],
            ["4", "", "Đá", "m3", "", "-5", "", ""],
            ["5", "", "Cát", "m3", "", "350000", "120", ""]);
        var cols = LibraryImportReader.FindPriceColumns(rows)!;
        var (prices, errors) = LibraryImportReader.ReadPrices(rows, cols);
        Assert.Equal(2, prices.Count);
        Assert.Equal(("V001", 1650m, 8m, "MATERIAL", "Tại TP"), (prices[0].ResourceCode, prices[0].UnitPrice, prices[0].VatPct, prices[0].ResourceType, prices[0].Note));
        Assert.Equal(("FUEL", 21500.5m, 10m), (prices[1].ResourceType, prices[1].UnitPrice, prices[1].VatPct));
        Assert.Equal([6, 7, 8], errors.Select(e => e.Row).ToArray());
        Assert.Equal("VL", LibraryImportReader.CodePrefix("MATERIAL"));
        Assert.Equal("TN", LibraryImportReader.CodePrefix("OTHER"));
    }
}
