using System.Text.Json.Nodes;
using Conbase.Application.Estimates;
using Conbase.Domain;

namespace Conbase.Application.AiOs.Tools;

// ====================================================================== Construction estimation – QS review (V080, read-only)
// The tools call the estimate services in the executing identity's scope (est.boq.view, project / tender). None changes data: there is no tool to approve
// or submit a version, edit a line or an analysis, or change the norm / price library. Every finding carries its basis and a confidence.

public sealed class EstimateQsReviewTool(EstimateQsService qs) : AiTool
{
    public override ToolDefinition Definition { get; } = new("est.qs_review", "Kiểm tra QS phiên bản dự toán",
        "Rà soát một phiên bản dự toán theo góc nhìn QS: hao phí điều chỉnh so với định mức, giá nhập tay, mã hiệu khác định mức, phân tích không khớp "
        + "đơn giá, diễn giải khối lượng không khớp khối lượng, bộ định mức / bộ giá hết hiệu lực theo văn bản pháp lý, và định mức thư viện có thể "
        + "dùng cho dòng giá nhập tay. Mỗi phát hiện có căn cứ và độ tin cậy; đây là gợi ý cho người lập, không tự áp dụng, không duyệt.", "TENDER", """
        {"type":"object","properties":{"boqId":{"type":"integer","minimum":1},"suggestNorms":{"type":"boolean"}},"required":["boqId"],"additionalProperties":false}
        """, null, Permissions.Estimate.BoqView, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var suggest = input["suggestNorms"] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : true;
        var r = await qs.ReviewAsync(In.Long(input, "boqId"), suggest);
        return new { r.BoqId, r.BoqNo, r.VersionNo, r.Status, r.Lines, r.AnalysedLines, r.Findings, r.Warnings, Items = r.Items.Take(80), r.Notes };
    }
}

public sealed class EstimateVersionCompareTool(BoqSheetService sheets) : AiTool
{
    public override ToolDefinition Definition { get; } = new("est.version_compare", "So sánh hai phiên bản dự toán",
        "So sánh hai phiên bản / phương án dự toán: dòng thêm, bớt, thay đổi (khối lượng, đơn giá, nội dung, định mức, nguồn giá, hao phí, diễn giải "
        + "khối lượng), chênh lệch theo hạng mục và theo vật liệu / nhân công / máy. Chỉ đọc.", "TENDER", """
        {"type":"object","properties":{"boqIdA":{"type":"integer","minimum":1},"boqIdB":{"type":"integer","minimum":1}},"required":["boqIdA","boqIdB"],"additionalProperties":false}
        """, null, Permissions.Estimate.BoqView, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var r = await sheets.CompareAsync(In.Long(input, "boqIdA"), In.Long(input, "boqIdB"));
        var changed = r.Rows.Where(x => x.ItemType != "SECTION" && x.Status != "SAME").OrderByDescending(x => Math.Abs(x.DeltaAmount)).Take(60)
            .Select(x => new { x.Status, x.ItemNo, x.Description, x.UomCode, x.QuantityA, x.QuantityB, x.UnitPriceA, x.UnitPriceB, x.DeltaAmount, x.Changes,
                x.NormA, x.NormB, Resources = x.Resources?.Take(10) });
        return new { r.A, r.B, r.Added, r.Removed, r.Changed, r.Same, r.DeltaTotal, r.ChangeCounts, r.Sections, r.Elements, LargestChanges = changed };
    }
}
