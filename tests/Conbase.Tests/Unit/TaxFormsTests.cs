using Conbase.Application.Accounting;
using Xunit;

namespace Conbase.Tests.Unit;

public class TaxFormsTests
{
    private const decimal M = 1_000_000m;
    private static readonly Dictionary<string, decimal> None = [];

    private static Dictionary<string, decimal> L(TaxComputation c) => c.Lines.ToDictionary(l => l.Code, l => l.Amount);

    private static VatSource Src(decimal inputVat = 0, decimal? carried = null) =>
        new(Kct: 5 * M, Zero: 1 * M, Value5: 20 * M, Vat5: 1 * M, Value8: 40 * M, Vat8: 3_200_000m, Value10: 200 * M, Vat10: 20 * M, Kkknt: 2 * M,
            OtherValue: 0, OtherVat: 0, PurchaseValue: 100 * M, InputVat: inputVat, CarriedIn: carried);

    [Fact]
    public void Vat_payable_follows_the_form_formulas()
    {
        var c = TaxForms.Vat(Src(10 * M, 3 * M), new Dictionary<string, decimal> { ["39a"] = 2 * M, ["37"] = 1 * M, ["38"] = 500_000m });
        var v = L(c);
        Assert.Equal(263 * M, v["27"]); // 0% 1 + 5% 20 + 10%/8% 240 + KKKNT 2
        Assert.Equal(24_200_000m, v["28"]);
        Assert.Equal(268 * M, v["34"]);
        Assert.Equal(14_200_000m, v["36"]);
        Assert.Equal(14_200_000m - 3 * M + 1 * M - 500_000m - 2 * M, v["40a"]);
        Assert.Equal((v["40a"], 0m, 0m), (v["40"], v["41"], v["43"]));
        Assert.Equal((c.Payable, c.CarryForward), (v["40"], 0m));
        Assert.Empty(c.Errors);
        Assert.Equal(800_000m, v["PL8G"]);
    }

    [Fact]
    public void Vat_not_yet_deducted_is_carried_forward_less_the_refund_asked()
    {
        var c = TaxForms.Vat(Src(30 * M, 2 * M), new Dictionary<string, decimal> { ["42"] = 4 * M });
        var v = L(c);
        Assert.Equal(-5_800_000m, v["36"]);
        Assert.Equal((0m, 7_800_000m, 3_800_000m), (v["40a"], v["41"], v["43"]));
        Assert.Equal((0m, 3_800_000m), (c.Payable, c.CarryForward));
        Assert.Contains(c.Lines, l => l.Code == "42" && l.IsManual);
        Assert.DoesNotContain(c.Lines, l => l.Code == "41" && l.Editable);
    }

    [Fact]
    public void Vat_rejects_figures_the_form_does_not_allow()
    {
        Assert.Contains(TaxForms.Vat(Src(10 * M), new Dictionary<string, decimal> { ["42"] = 1 }).Errors, e => e.Code == "42");
        Assert.Contains(TaxForms.Vat(Src(10 * M), new Dictionary<string, decimal> { ["25"] = 11 * M }).Errors, e => e.Code == "25");
        Assert.Contains(TaxForms.Vat(Src(10 * M), new Dictionary<string, decimal> { ["40b"] = 999 * M }).Errors, e => e.Code == "40b");
        Assert.Contains(TaxForms.Vat(Src(10 * M), new Dictionary<string, decimal> { ["23a"] = 101 * M }).Errors, e => e.Code == "23a");
        var overridden = L(TaxForms.Vat(Src(10 * M, 3 * M), new Dictionary<string, decimal> { ["22"] = 0, ["25"] = 8 * M, ["23"] = 90 * M }));
        Assert.Equal((0m, 8 * M, 90 * M), (overridden["22"], overridden["25"], overridden["23"]));
    }

    [Fact]
    public void Quarterly_cit_is_the_year_to_date_tax_less_the_earlier_quarters_never_negative()
    {
        var v = L(TaxForms.CitQuarter(100 * M, 20, 15 * M, new Dictionary<string, decimal> { ["T2"] = 5 * M, ["T5"] = 10 * M }));
        Assert.Equal((95 * M, 19 * M, 4 * M), (v["T6"], v["T8"], v["T10"]));
        var loss = L(TaxForms.CitQuarter(-50 * M, 20, 15 * M, None));
        Assert.Equal((0m, 0m, 0m), (loss["T6"], loss["T8"], loss["T10"]));
        Assert.Equal(1_700_000m, L(TaxForms.CitQuarter(10 * M, 17, 0, None))["T10"]);
    }

    [Fact]
    public void Yearly_cit_worksheet_adjusts_profit_deducts_losses_and_compares_with_provisional_payments()
    {
        var c = TaxForms.CitYear(200 * M, 20, 30 * M, new Dictionary<string, decimal> { ["B4"] = 20 * M, ["B11"] = 10 * M, ["C3a"] = 50 * M, ["X3"] = 1 * M });
        var v = L(c);
        Assert.Equal((20 * M, 10 * M, 210 * M, 210 * M, 160 * M, 160 * M), (v["B1"], v["B8"], v["B12"], v["C1"], v["C4"], v["C6"]));
        Assert.Equal((32 * M, 31 * M, 1 * M, 0m), (v["X2"], v["X4"], v["X6"], v["X7"]));
        Assert.Equal(24_800_000m - 30 * M < 0 ? 0 : 24_800_000m - 30 * M, v["X8"]);
        Assert.Empty(c.Errors);
        var short80 = L(TaxForms.CitYear(200 * M, 20, 10 * M, None));
        Assert.Equal((40 * M, 30 * M, 22 * M), (short80["X4"], short80["X6"], short80["X8"]));
        var over = TaxForms.CitYear(10 * M, 20, 5 * M, None);
        Assert.Equal((0m, 3 * M), (over.Payable, over.CarryForward));
        Assert.Contains(TaxForms.CitYear(10 * M, 20, 0, new Dictionary<string, decimal> { ["C3a"] = 11 * M }).Errors, e => e.Code == "C3a");
        Assert.Contains(TaxForms.CitYear(10 * M, 20, 0, new Dictionary<string, decimal> { ["X3"] = 3 * M }).Errors, e => e.Code == "X3");
    }

    [Fact]
    public void Periods_and_editable_indicators()
    {
        Assert.Equal((new DateOnly(2026, 7, 1), new DateOnly(2026, 9, 30)), TaxForm.Period("Q", 2026, 3));
        Assert.Equal((new DateOnly(2028, 2, 1), new DateOnly(2028, 2, 29)), TaxForm.Period("M", 2028, 2));
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)), TaxForm.Period("Y", 2026, 1));
        Assert.True(TaxForm.KindAllowed(TaxForm.Vat, "M"));
        Assert.False(TaxForm.KindAllowed(TaxForm.CitQuarter, "M"));
        Assert.False(TaxForm.PeriodNoOk("Q", 5));
        Assert.Equal(["22", "23", "23a", "24a", "25", "37", "38", "39a", "40b", "42"], TaxForms.Editable(TaxForm.Vat).Order(StringComparer.Ordinal));
        Assert.DoesNotContain("A1", TaxForms.Editable(TaxForm.CitYear));
        Assert.All(TaxForm.All, f => Assert.Equal(TaxForms.Defs(f).Length, TaxForms.Defs(f).Select(d => d.Code).Distinct().Count()));
    }

    [Theory]
    [InlineData("01/GTGT", "M", "2026-09-30", "2026-10-20")] // Tuesday
    [InlineData("01/GTGT", "M", "2026-05-31", "2026-06-22")] // 20/06 Saturday → Monday
    [InlineData("01/GTGT", "Q", "2026-09-30", "2026-11-02")] // 31/10 Saturday → Monday
    [InlineData("TNDN_Q", "Q", "2026-12-31", "2027-02-01")] // 30/01/2027 Saturday → Monday
    [InlineData("03/TNDN", "Y", "2026-12-31", "2027-03-31")]
    public void Filing_deadlines_move_off_weekends(string form, string kind, string to, string expected) =>
        Assert.Equal(DateOnly.Parse(expected), TaxAmendments.Deadline(form, kind, DateOnly.Parse(to)));

    [Fact]
    public void Supplement_lists_changed_indicators_and_estimates_late_interest()
    {
        static TaxLine T(string code, decimal amount, bool rate = false) => new(code, code, 0, false, false, false, amount, null, rate, false);
        var declared = new List<TaxLine> { T("32", 100 * M), T("40", 10 * M), T("TS", 20, rate: true) };
        var adjusted = new List<TaxLine> { T("32", 110 * M), T("40", 11 * M), T("TS", 25, rate: true) };
        var a = TaxAmendments.Build(TaxForm.Vat, "Q", new DateOnly(2026, 9, 30), 7, 0, declared, adjusted, 10 * M, 0, 11 * M, 0, new DateOnly(2026, 12, 2));
        Assert.Equal(["32", "40"], a.Lines.Select(l => l.Code));
        Assert.Equal((1 * M, 0m, 30, 9_000m), (a.PayableIncrease, a.PayableDecrease, a.LateDays, a.LateInterestEstimate)); // 1 m × 0.03 % × 30 days
        var before = TaxAmendments.Build(TaxForm.Vat, "Q", new DateOnly(2026, 9, 30), 7, 0, declared, adjusted, 10 * M, 0, 11 * M, 0, new DateOnly(2026, 11, 1));
        Assert.Equal((0, 0m), (before.LateDays, before.LateInterestEstimate)); // still before the deadline
        var down = TaxAmendments.Build(TaxForm.CitQuarter, "Q", new DateOnly(2026, 9, 30), 7, 0, adjusted, declared, 11 * M, 0, 10 * M, 0, new DateOnly(2027, 1, 1));
        Assert.Equal((0m, 1 * M, 0m), (down.PayableIncrease, down.PayableDecrease, down.LateInterestEstimate));
    }

    [Fact]
    public void Long_term_reclassification_moves_up_to_the_short_term_figure()
    {
        var values = new Dictionary<string, decimal> { ["320"] = 100 * M, ["131"] = 5 * M };
        var notes = GlStatements.ApplyReclass(values, new Dictionary<string, decimal> { ["320"] = 60 * M, ["131"] = 8 * M, ["411"] = 1 * M }, "số cuối kỳ");
        Assert.Equal((40 * M, 60 * M, 0m, 5 * M), (values["320"], values["338"], values["131"], values["211"]));
        Assert.Contains(notes, n => n.Contains("131"));
        Assert.False(values.ContainsKey("411"));
    }

    [Fact]
    public void Interest_line_takes_the_mapped_635_detail_account()
    {
        List<GlTurnover> t = [new(1, "6351", 3 * M, 1 * M), new(2, "6358", 5 * M, 0), new(3, "511", 0, 100 * M)];
        var s = GlStatements.B02(new DateOnly(2026, 1, 1), new DateOnly(2026, 6, 30), new DateOnly(2025, 1, 1), new DateOnly(2025, 6, 30), t, [], "6351");
        var l = s.Lines.ToDictionary(x => x.Code);
        Assert.Equal((7 * M, 2 * M), (l["22"].Current, l["23"].Current));
        Assert.DoesNotContain(s.Warnings, w => w.Contains("Chỉ tiêu 23"));
        Assert.Contains(GlStatements.B02(new DateOnly(2026, 1, 1), new DateOnly(2026, 6, 30), new DateOnly(2025, 1, 1), new DateOnly(2025, 6, 30), t, [], "642").Warnings,
            w => w.Contains("Chỉ tiêu 23"));
    }
}
