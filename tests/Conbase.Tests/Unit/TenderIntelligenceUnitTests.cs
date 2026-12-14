using Conbase.Application.Contracts;
using Conbase.Application.Tenders;
using Xunit;
using V = Conbase.Application.Tenders.TenderIntelValues;

namespace Conbase.Tests.Unit;

/// <summary>S4 pure rules: the verbatim check on tender requirements, the checklist, weighted Bid/No-Bid, the price build-up and the BOQ reader.</summary>
public class TenderIntelligenceUnitTests
{
    private static readonly UomRef[] Uoms =
    [
        new(1, "M", "Mét"), new(2, "M2", "Mét vuông"), new(3, "M3", "Mét khối"), new(4, "TAN", "Tấn"), new(5, "CAI", "Cái"), new(6, "LS", "Trọn gói"),
    ];

    private static readonly string[] Pages =
    [
        "=== hồ sơ === Bảo đảm dự thầu: 2% giá gói thầu, hiệu lực 120 ngày kể từ ngày đóng thầu.",
        "Nhà thầu phải có tối thiểu 02 hợp đồng tương tự đã hoàn thành trong 5 năm gần đây.",
    ];

    private static IReadOnlyList<string> Normalized => Pages.Select(ClauseCheck.Normalize).ToList();

    [Fact]
    public void Requirement_is_kept_only_with_a_verbatim_quote_and_a_value_written_in_it()
    {
        var ok = RequirementCheck.Verify(new RequirementFinding(1, "BID_SECURITY", "Bảo đảm dự thầu", "Bảo đảm dự thầu: 2% giá gói thầu", null, 2m, "PERCENT",
            true, 0.9m), Normalized);
        Assert.True(ok.Kept);
        Assert.Equal((1, 2m, "PERCENT"), (ok.PageNo, ok.Value, ok.Unit));

        // wrong page is corrected, a misread value is dropped (the person types it in)
        var moved = RequirementCheck.Verify(new RequirementFinding(1, "QUALIFICATION", "Kinh nghiệm",
            "có tối thiểu 02 hợp đồng tương tự đã hoàn thành trong 5 năm gần đây", null, 3m, "COUNT", true, 0.8m), Normalized);
        Assert.True(moved.Kept);
        Assert.Equal(2, moved.PageNo);
        Assert.Null(moved.Value);
        Assert.Contains("không chứa số này", moved.Note);

        // invented condition: not in the document → discarded
        var invented = RequirementCheck.Verify(new RequirementFinding(2, "PENALTY", "Phạt", "Phạt chậm tiến độ 0,5% mỗi ngày, tối đa 20% giá hợp đồng", null,
            0.5m, "PERCENT", false, 0.7m), Normalized);
        Assert.False(invented.Kept);
        Assert.Contains("không có nguyên văn", invented.DiscardReason);

        // unknown category goes to OTHER; a bare number is not evidence
        Assert.Equal("OTHER", RequirementCheck.Verify(new RequirementFinding(1, "XYZ", "t", "hiệu lực 120 ngày kể từ ngày đóng thầu", null, null, null, false,
            null), Normalized).Category);
        Assert.False(RequirementCheck.Verify(new RequirementFinding(1, "BID_SECURITY", "t", "2%", null, 2m, "PERCENT", false, null), Normalized).Kept);
    }

    [Fact]
    public void Parse_ignores_items_without_a_quote_and_text_around_the_json()
    {
        var list = RequirementCheck.Parse("""
            Kết quả: {"requirements":[{"page":1,"category":"SCOPE","title":"Phạm vi","quote":"Thi công phần thân","mandatory":true},{"page":2,"title":"x"}]}
            """);
        var r = Assert.Single(list);
        Assert.True(r.Mandatory);
        Assert.Empty(RequirementCheck.Parse("không có json"));
    }

    [Fact]
    public void Checklist_reports_missing_categories_mandatory_not_met_and_the_deadline()
    {
        var now = new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc);
        var gaps = TenderChecklist.Gaps(
        [
            ("BID_SECURITY", V.Confirmed, "MET", true, "Bảo đảm dự thầu"),
            ("QUALIFICATION", V.Confirmed, "NOT_MET", true, "02 hợp đồng tương tự"),
            ("PAYMENT", V.Extracted, "UNASSESSED", false, "Thanh toán"),
        ], 1, now.AddHours(30), now);
        Assert.Contains(gaps, g => g.Code == "MANDATORY_NOT_MET" && g.Severity == "CRITICAL" && g.Message.Contains("02 hợp đồng"));
        Assert.Contains(gaps, g => g.Code == "CATEGORY_MISSING" && g.Category == "PAYMENT"); // only an AI proposal – not confirmed
        Assert.DoesNotContain(gaps, g => g.Code == "CATEGORY_MISSING" && g.Category == "BID_SECURITY");
        Assert.Contains(gaps, g => g.Code == "PENDING_REVIEW");
        Assert.Contains(gaps, g => g.Code == "DEADLINE_NEAR");
        Assert.DoesNotContain(gaps, g => g.Code == "NOT_READ");

        var none = TenderChecklist.Gaps([], 0, null, now);
        Assert.Contains(none, g => g.Code == "NOT_READ");
        Assert.Contains(none, g => g.Code == "NO_DEADLINE");
        Assert.Contains(TenderChecklist.Gaps([], 1, now.AddDays(-1), now), g => g.Code == "DEADLINE_PASSED");
    }

    private static List<ScoreInputRow> Rows(params int?[] scores) =>
        BidScoring.Defaults.Select((d, i) => new ScoreInputRow(d.Code, d.Name, d.Weight, d.Knockout, i < scores.Length ? scores[i] : null)).ToList();

    [Fact]
    public void Bid_no_bid_needs_enough_assessed_weight_and_explains_every_conclusion()
    {
        Assert.Equal(100m, BidScoring.Defaults.Sum(d => d.Weight));
        var few = BidScoring.Evaluate(Rows(5, 5, 5), []);
        Assert.Equal(V.Insufficient, few.Recommendation);
        Assert.Contains(few.Reasons, r => r.Contains("chưa đủ để kết luận"));

        var good = BidScoring.Evaluate(Rows(4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4), []);
        Assert.Equal((V.Bid, 80m, 100m), (good.Recommendation, good.Score, good.AssessedWeightPct));
        Assert.NotEmpty(good.Reasons);

        var middle = BidScoring.Evaluate(Rows(3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3), []);
        Assert.Equal(V.ConditionalBid, middle.Recommendation);

        // a knock-out criterion (finance) at 1 → No-Bid whatever the total
        var knocked = BidScoring.Evaluate(Rows(5, 5, 5, 5, 1, 5, 5, 5, 5, 5, 5, 5), []);
        Assert.Equal(V.NoBid, knocked.Recommendation);
        Assert.StartsWith("Tiêu chí loại trừ", knocked.Reasons[0]);

        // a mandatory tender requirement not met caps the result at a conditional bid with that condition
        var capped = BidScoring.Evaluate(Rows(4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4), ["Chứng chỉ ISO 9001"]);
        Assert.Equal(V.ConditionalBid, capped.Recommendation);
        Assert.Contains(capped.Conditions, c => c.Contains("ISO 9001"));
    }

    [Fact]
    public void Suggestions_follow_the_data()
    {
        Assert.Null(BidScoring.SuggestFromCompliance(3, 0, 0, 0));
        Assert.Equal(1, BidScoring.SuggestFromCompliance(3, 2, 0, 1));
        Assert.Equal(5, BidScoring.SuggestFromCompliance(2, 2, 0, 0));
        Assert.Equal(0, BidScoring.SuggestFromMargin(-1m));
        Assert.Equal(4, BidScoring.SuggestFromMargin(8m));
        Assert.Null(BidScoring.SuggestFromOverdue(0, 0, 0));
        Assert.Equal(1, BidScoring.SuggestFromOverdue(3, 1, 120));
    }

    [Fact]
    public void Price_build_up_break_even_and_material_sensitivity()
    {
        var comps = new Dictionary<string, decimal> { ["MATERIAL"] = 600_000_000m, ["LABOR"] = 250_000_000m, ["SITE_OVERHEAD"] = 150_000_000m };
        var f = Pricing.Compute(comps, 5m, 3m, 0.5m, 6m, 8m);
        Assert.Equal(1_000_000_000m, f.CostBase);
        Assert.Equal((50_000_000m, 30_000_000m, 5_000_000m), (f.CompanyOverhead, f.Contingency, f.Insurance));
        Assert.Equal(1_085_000_000m, f.TotalCost);
        Assert.Equal(65_100_000m, f.Profit);
        Assert.Equal(1_150_100_000m, f.PriceExclVat);
        Assert.Equal(92_008_000m, f.Vat);
        Assert.Equal(1_242_108_000m, f.BidPrice);
        Assert.Equal(f.TotalCost, f.BreakEvenPriceExclVat);
        Assert.Equal(Math.Round(65_100_000m / 1_150_100_000m * 100m, 2), f.MarginPct);

        var s = Pricing.Sensitivity(comps, 5m, 3m, 0.5m, f.PriceExclVat);
        var m10 = Assert.Single(s, p => p.Driver == "MATERIAL" && p.ChangePct == 10m);
        // +10 % material = +60 M cost base = +65.1 M total cost at the same price
        Assert.Equal(f.Profit - 65_100_000m, m10.Profit);
        Assert.Contains(s, p => p.Driver == "ALL_DIRECT" && p.ChangePct == 10m && p.Profit < 0);
    }

    [Fact]
    public void Boq_reader_finds_the_header_and_reports_missing_units_instead_of_guessing()
    {
        IReadOnlyList<IReadOnlyList<string>> sheet =
        [
            ["BẢNG KHỐI LƯỢNG MỜI THẦU"],
            ["STT", "Nội dung công việc", "Đơn vị", "Khối lượng", "Đơn giá"],
            ["(1)", "(2)", "(3)", "(4)", "(5)"],
            ["A", "PHẦN MÓNG", "", "", ""],
            ["1", "Bê tông móng M300", "m³", "120,5", "1.850.000"],
            ["2", "Cốt thép móng (tấn)", "", "12", ""],
            ["3", "Ván khuôn", "xyz", "abc", ""],
            ["3", "Đắp đất", "md", "1,234.5", "50000"],
        ];
        var map = BoqReading.FindColumns(sheet);
        Assert.NotNull(map);
        Assert.Equal((1, 0, 1, 2, 3, 4), (map!.HeaderRow, map.ItemNo, map.Description, map.Unit, map.Quantity, map.UnitPrice));
        var rows = BoqReading.ReadRows(sheet, map, Uoms);
        Assert.Equal(5, rows.Count);
        Assert.Equal("SECTION", rows[0].ItemType);
        Assert.Equal(("M3", 120.5m, 1_850_000m), (rows[1].UomCode, rows[1].Quantity, rows[1].UnitPrice));
        Assert.True(BoqReading.Importable(rows[1]));

        // BOQ thiếu đơn vị: reported, a suggestion from the description is shown, the row is NOT importable as is
        var noUnit = rows[2];
        Assert.Null(noUnit.UomId);
        Assert.Contains("Thiếu đơn vị tính.", noUnit.Issues);
        Assert.Equal("TAN", noUnit.SuggestedUomCode);
        Assert.False(BoqReading.Importable(noUnit));

        Assert.Contains(rows[3].Issues, i => i.Contains("không có trong danh mục"));
        Assert.Contains(rows[3].Issues, i => i.Contains("không phải số"));
        Assert.False(BoqReading.Importable(rows[3]));
        // duplicate number renamed and reported; English thousand separators read
        Assert.Equal(("3-8", "M", 1234.5m), (rows[4].ItemNo, rows[4].UomCode, rows[4].Quantity));
        Assert.Contains(rows[4].Issues, i => i.Contains("bị trùng"));
    }

    [Fact]
    public void Units_and_numbers_resolve_by_code_name_or_common_spelling()
    {
        Assert.Equal("M2", BoqReading.ResolveUnit("m²", Uoms)?.Code);
        Assert.Equal("M2", BoqReading.ResolveUnit("Mét vuông", Uoms)?.Code);
        Assert.Equal("LS", BoqReading.ResolveUnit("Trọn gói", Uoms)?.Code);
        Assert.Equal("TAN", BoqReading.ResolveUnit("tấn", Uoms)?.Code);
        Assert.Null(BoqReading.ResolveUnit("hộp", Uoms));
        Assert.Equal(1_234_567.5m, BoqReading.Number("1.234.567,5"));
        Assert.Equal(1_234_567.5m, BoqReading.Number("1,234,567.5"));
        Assert.Equal(12.5m, BoqReading.Number("12,5"));
        Assert.Null(BoqReading.Number("-"));
    }

    [Fact]
    public void Deadline_thresholds_are_7_3_and_1_days()
    {
        var now = new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc);
        Assert.Null(TenderDeadlineService.Threshold(now.AddDays(8), now));
        Assert.Equal(7, TenderDeadlineService.Threshold(now.AddDays(6.5), now));
        Assert.Equal(3, TenderDeadlineService.Threshold(now.AddDays(2), now));
        Assert.Equal(1, TenderDeadlineService.Threshold(now.AddHours(5), now));
        Assert.Null(TenderDeadlineService.Threshold(now.AddHours(-1), now));
    }
}
