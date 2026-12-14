using System.Text.Json.Nodes;
using Conbase.Application.Tenders;
using Conbase.Domain;

namespace Conbase.Application.AiOs.Tools;

// ====================================================================== S4 – Tender Intelligence (read-only)
// The tools call the tender services in the executing identity's scope (tnd.tender.view / est.boq.view, company). None changes data: there is no tool to
// confirm a requirement, decide Bid/No-Bid, set or submit a price, or send a bid. Pricing is not visible to the agent role.

public sealed class TenderBriefTool(TenderReaderService reader) : AiTool
{
    public override ToolDefinition Definition { get; } = new("tnd.tender_brief", "Tóm tắt hồ sơ mời thầu",
        "Tóm tắt một gói thầu: hạn nộp, tài liệu đã đọc, các yêu cầu (đã xác nhận / chờ xác nhận) kèm trang và trích dẫn nguyên văn, mức đáp ứng, "
        + "và danh sách thiếu sót của hồ sơ (checklist). Chỉ dùng yêu cầu có trích dẫn – không tự thêm điều kiện.", "TENDER", """
        {"type":"object","properties":{"tenderId":{"type":"integer","minimum":1}},"required":["tenderId"],"additionalProperties":false}
        """, null, Permissions.Tender.View, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var d = await reader.GetAsync(In.Long(input, "tenderId"));
        return new
        {
            d.TenderPackageId, d.PackageCode, d.PackageName, d.Status, d.SubmissionDeadline,
            Documents = d.Documents.Select(x => new { x.DocumentId, x.FileName }),
            Analyses = d.Analyses.Take(10).Select(a => new { a.Id, a.FileName, a.Status, a.PageCount, a.KeptCount, a.DiscardedCount }),
            Requirements = d.Requirements.Where(r => r.Status != TenderIntelValues.Rejected).Take(80).Select(r => new
            {
                r.Id, r.Category, r.Title, r.Status, r.IsMandatory, r.Value, r.Unit, r.PageNo, r.FileName, Quote = Cut(r.Quote, 400), r.Compliance,
            }),
            d.Gaps, d.Confirmed, d.Met, d.NotMet,
        };
    }

    private static string? Cut(string? s, int n) => s is null || s.Length <= n ? s : s[..n] + "…";
}

public sealed class BidAssessmentTool(BidDecisionService bids) : AiTool
{
    public override ToolDefinition Definition { get; } = new("tnd.bid_assessment", "Đánh giá Bid/No-Bid",
        "Đánh giá Bid/No-Bid mới nhất của gói thầu: tiêu chí, trọng số, điểm do người chấm, điểm gợi ý từ dữ liệu và căn cứ, kết quả khuyến nghị kèm lý do, "
        + "quyết định (nếu đã có). Chỉ đọc – quyết định dự thầu thuộc người có thẩm quyền.", "TENDER", """
        {"type":"object","properties":{"tenderId":{"type":"integer","minimum":1}},"required":["tenderId"],"additionalProperties":false}
        """, null, Permissions.Tender.View, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var list = await bids.ListAsync(In.Long(input, "tenderId"));
        var e = list.FirstOrDefault(x => x.Status != "SUPERSEDED");
        if (e is null) return new { Evaluation = (object?)null, Note = "Gói thầu chưa có đánh giá Bid/No-Bid." };
        return new
        {
            Evaluation = new
            {
                e.Id, e.EvaluationNo, e.Status, e.Score, e.AssessedWeightPct, e.Recommendation, e.Reasons, e.Conditions, e.Decision, e.DecisionNote,
                Scores = e.Scores.Select(s => new { s.Code, s.Name, s.Weight, s.IsKnockout, s.Score, s.SuggestedScore, s.Facts, s.Note }),
            },
        };
    }
}

public sealed class BoqCheckTool(BoqIntelService boq) : AiTool
{
    public override ToolDefinition Definition { get; } = new("est.boq_check", "Kiểm tra BOQ",
        "Kiểm tra một BOQ: dòng thiếu đơn vị tính, khối lượng, đơn giá; số hiệu trùng; gợi ý đơn vị từ mô tả; giá lịch sử (đơn mua hàng đã duyệt, BOQ đã duyệt) "
        + "và mức lệch. Gợi ý không được tự áp dụng.", "TENDER", """
        {"type":"object","properties":{"boqId":{"type":"integer","minimum":1}},"required":["boqId"],"additionalProperties":false}
        """, null, Permissions.Estimate.BoqView, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var a = await boq.AnalyzeAsync(In.Long(input, "boqId"));
        return new
        {
            a.BoqId, a.BoqNo, a.Status, a.Items, a.Sections, a.TotalAmount, IssueCount = a.Issues.Count, Issues = a.Issues.Take(60), a.UnitHints,
            PriceHints = a.PriceHints.Take(40), a.ByElement, a.Notes,
        };
    }
}
