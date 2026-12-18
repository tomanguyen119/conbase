using Conbase.Application.Estimates;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>V080: full comparison (changes per line, analysis components, sections, cost elements) and the deterministic QS findings.</summary>
public class EstimateReviewUnitTests
{
    private static BoqCompareItem Item(long id, string no, string type = "WORK", long? parent = null, decimal qty = 1, decimal price = 100, long? src = null,
        string ps = "MANUAL", string? norm = null, decimal? m = null, decimal? l = null, decimal? e = null, int tk = 0, string? sig = null) =>
        new(id, src, no, type, null, "Dòng " + no, type == "SECTION" ? null : "m3", qty, price, type == "SECTION" ? 0 : qty * price, (int)id, parent, ps, norm,
            m, l, e, tk, sig);

    private static BoqCompareResource Res(long item, long res, decimal cons, decimal price, string type = "MATERIAL") =>
        new(item, res, type, "R" + res, "Tài nguyên " + res, "kg", cons, price);

    [Fact]
    public void Matched_line_lists_every_kind_of_change()
    {
        var a = new[] { Item(1, "1", qty: 2, price: 100, ps: "ANALYSIS", norm: "AF.111", tk: 1, sig: "x") };
        var b = new[] { Item(11, "1", qty: 3, price: 120, src: 1, ps: "MANUAL", norm: null, tk: 2, sig: "y") };
        var row = Assert.Single(BoqSheetService.Compare(a, b, [Res(1, 7, 1.5m, 10m)], []));
        Assert.Equal("CHANGED", row.Status);
        Assert.Equal(["QUANTITY", "PRICE", "NORM", "PRICE_SOURCE", "ANALYSIS", "TAKEOFF"], row.Changes!);
        Assert.Equal(("AF.111", (string?)null), (row.NormA, row.NormB));
        var removed = Assert.Single(row.Resources!);
        Assert.Equal(("REMOVED", 1.5m, (decimal?)null), (removed.Status, removed.ConsumptionA, removed.ConsumptionB));
    }

    [Fact]
    public void Same_line_with_same_analysis_and_takeoff_is_same()
    {
        var a = new[] { Item(1, "1", tk: 1, sig: "s") };
        var b = new[] { Item(2, "1", src: 1, tk: 1, sig: "s") };
        var row = Assert.Single(BoqSheetService.Compare(a, b, [Res(1, 7, 1m, 5m)], [Res(2, 7, 1m, 5m)]));
        Assert.Equal("SAME", row.Status);
        Assert.Empty(row.Changes!);
        Assert.Null(row.Resources);
    }

    [Fact]
    public void Resource_diffs_pair_by_resource()
    {
        var d = BoqSheetService.ResourceDiffs([Res(1, 1, 1m, 10m), Res(1, 2, 2m, 20m)], [Res(2, 1, 1m, 11m), Res(2, 3, 3m, 30m)]);
        Assert.Equal(["CHANGED", "ADDED", "REMOVED"], d.Select(x => x.Status));
        Assert.Equal((10m, 11m), (d[0].UnitPriceA!.Value, d[0].UnitPriceB!.Value));
    }

    [Fact]
    public void Sections_and_elements_total_both_sides()
    {
        var a = new[] { Item(1, "1", "SECTION"), Item(2, "1.1", parent: 1, qty: 10, price: 100), Item(3, "9", qty: 1, price: 50) };
        var b = new[]
        {
            Item(11, "1", "SECTION", src: 1), Item(12, "1.1", parent: 11, qty: 10, price: 120, src: 2, ps: "ANALYSIS", m: 70, l: 30, e: 20),
            Item(13, "2", "SECTION"), Item(14, "2.1", parent: 13, qty: 2, price: 10),
        };
        var rows = BoqSheetService.Compare(a, b);
        var s = BoqSheetService.Sections(a, b, rows);
        Assert.Equal((1000m, 1200m), (s.Single(x => x.ItemNo == "1").AmountA, s.Single(x => x.ItemNo == "1").AmountB));
        Assert.Equal((0m, 20m), (s.Single(x => x.ItemNo == "2").AmountA, s.Single(x => x.ItemNo == "2").AmountB));
        Assert.Equal((50m, 0m), (s.Single(x => x.ItemNo == "").AmountA, s.Single(x => x.ItemNo == "").AmountB));
        var el = BoqSheetService.Elements(a, b);
        Assert.Equal((700m, 300m, 200m), (el.MaterialB, el.LaborB, el.EquipmentB));
        Assert.Equal((1050m, 20m), (el.NotAnalysedA, el.NotAnalysedB));
        Assert.Equal(0m, el.MaterialA);
    }

    private static QsLine Line(long id, string no, string ps = "MANUAL", string? work = null, string? norm = null, string? setStatus = "PUBLISHED",
        DateTime? setTo = null, DateTime? legalTo = null, decimal price = 100, decimal? m = null, decimal? l = null, decimal? e = null, string qsrc = "MANUAL",
        decimal qty = 5, int tk = 0, decimal? tkTotal = null) =>
        new(id, no, "WORK", "Công việc " + no, work, "m3", qsrc, qty, price, ps, norm is null ? null : 9, norm, norm is null ? null : "DM-01", norm is null ? null : setStatus,
            setTo, legalTo, m, l, e, tk, tkTotal);

    private static QsComponent Comp(long item, decimal? normC, decimal cons, string mode = "PRICESET", string? setStatus = "PUBLISHED", DateTime? periodTo = null,
        string? manual = null, string? adjust = null) =>
        new(item, "MATERIAL", "VL01", "Xi măng", "kg", normC, cons, 1500, mode, mode == "PRICESET" ? "BG-Q1" : null, mode == "PRICESET" ? setStatus : null,
            periodTo, null, manual, adjust);

    [Fact]
    public void Qs_findings_have_basis_and_confidence()
    {
        var today = new DateOnly(2026, 12, 18);
        var lines = new[]
        {
            Line(1, "1.1", "ANALYSIS", work: "AF.111", norm: "AF.112", price: 100, m: 60, l: 30, e: 10),
            Line(2, "1.2", "ANALYSIS", norm: "AF.113", setStatus: "RETIRED", price: 100, m: 50, l: 20, e: 10),
            Line(3, "1.3", tk: 2, tkTotal: 4.5m, qty: 5),
            Line(4, "1.4", "ANALYSIS", norm: "AF.114", legalTo: new DateTime(2026, 1, 1), price: 10, m: 10),
            Line(5, "1.5", "ANALYSIS", norm: "AF.115", price: 0, m: 0),
        };
        var comps = new[]
        {
            Comp(1, 1.0m, 1.1m, adjust: "Biện pháp thi công"),
            Comp(1, null, 2m, mode: "MANUAL", manual: "Báo giá NCC"),
            Comp(2, 1m, 1m, setStatus: "ARCHIVED"),
            Comp(4, 1m, 1m, periodTo: new DateTime(2026, 6, 30)),
            Comp(4, 1m, 0m),
        };
        var f = EstimateQsService.Analyse(lines, comps, today).ToList();
        Assert.All(f, x => Assert.True(x.Basis.Length > 0 && x.Confidence == 1m));
        Assert.Contains(f, x => x is { Code: "WORK_CODE_NORM", ItemNo: "1.1", Severity: "WARNING" });
        Assert.Contains(f, x => x is { Code: "NORM_ADJUSTED", ItemNo: "1.1" } && x.Basis.Contains("+10%") && x.Basis.Contains("Biện pháp"));
        Assert.Contains(f, x => x is { Code: "MANUAL_COMPONENT_PRICE", ItemNo: "1.1" } && x.Basis.Contains("Báo giá NCC"));
        Assert.Contains(f, x => x is { Code: "NORM_OUT_OF_FORCE", ItemNo: "1.2" });
        Assert.Contains(f, x => x is { Code: "ANALYSIS_TOTAL", ItemNo: "1.2" });
        Assert.Contains(f, x => x is { Code: "PRICE_SET_OUT_OF_FORCE", ItemNo: "1.2" });
        Assert.Contains(f, x => x is { Code: "TAKEOFF_QUANTITY", ItemNo: "1.3" });
        Assert.Contains(f, x => x is { Code: "NORM_OUT_OF_FORCE", ItemNo: "1.4" } && x.Basis.Contains("01/01/2026"));
        Assert.Contains(f, x => x is { Code: "PRICE_SET_OUT_OF_FORCE", ItemNo: "1.4" } && x.Basis.Contains("30/06/2026"));
        Assert.Contains(f, x => x is { Code: "ZERO_CONSUMPTION", ItemNo: "1.4" });
        Assert.Contains(f, x => x is { Code: "ANALYSIS_EMPTY", ItemNo: "1.5" });
        Assert.DoesNotContain(f, x => x.ItemNo == "1.1" && x.Code is "ANALYSIS_TOTAL" or "NORM_OUT_OF_FORCE");
    }

    [Fact]
    public void Clean_analysed_line_has_no_findings()
    {
        var f = EstimateQsService.Analyse([Line(1, "1", "ANALYSIS", work: "af.111", norm: "AF.111", price: 100, m: 70, l: 30)],
            [Comp(1, 1m, 1m, periodTo: new DateTime(2027, 1, 1))], new DateOnly(2026, 12, 18));
        Assert.Empty(f);
    }
}
