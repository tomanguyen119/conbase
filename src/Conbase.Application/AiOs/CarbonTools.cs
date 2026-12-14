using System.Text.Json.Nodes;
using Conbase.Application.Carbon;
using Conbase.Domain;

namespace Conbase.Application.AiOs.Tools;

// ====================================================================== S7 – Sustainability & Carbon (read-only)
// The tools call CarbonService under the executing identity: permission and project scope apply exactly as for a person. None of them creates factors,
// enters or verifies data, synchronises documents or saves a report.

public sealed class CarbonDashboardTool(CarbonService carbon) : AiTool
{
    public override ToolDefinition Definition { get; } = new("esg.dashboard", "Tổng hợp phát thải carbon",
        "Tổng phát thải (kg CO2e) đã tính theo Scope, theo nguồn, theo dự án, vật liệu, thiết bị, nhà thầu phụ, theo tháng và trên m², kèm mức độ đầy đủ dữ liệu "
        + "(số bản ghi đã tính / chưa tính / đã xác minh / ước tính), nhóm thiếu hệ số, các giả định và tuyên bố giới hạn. Bản ghi chưa tính KHÔNG nằm trong tổng.",
        "SUSTAINABILITY", """
        {"type":"object","properties":{"projectId":{"type":"integer","minimum":1},"from":{"type":"string","format":"date"},"to":{"type":"string","format":"date"}},
         "additionalProperties":false}
        """, null, Permissions.Sustainability.View, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var d = await carbon.DashboardAsync(In.Date(input, "from"), In.Date(input, "to"), In.OptLong(input, "projectId"));
        return new
        {
            d.From, d.To, d.ProjectCode, d.TotalKg, d.ByScope, ByCategory = d.ByCategory.Take(12), ByProject = d.ByProject.Take(15), ByMaterial = d.ByMaterial.Take(10),
            ByEquipment = d.ByEquipment.Take(10), BySubcontractor = d.BySubcontractor.Take(10), Monthly = d.Monthly.TakeLast(12), d.KgPerM2, d.Completeness,
            MissingFactors = d.MissingFactors.Take(15), MissingData = d.MissingData.Take(15), d.Targets, d.Assumptions, d.Disclaimer,
        };
    }
}

public sealed class CarbonInsightsTool(CarbonService carbon) : AiTool
{
    public override ToolDefinition Definition { get; } = new("esg.insights", "Bất thường tiêu hao và gợi ý giảm phát thải",
        "Phát hiện theo quy tắc: tiêu hao nhiên liệu/giờ vượt 2 lần trung vị của chính máy đó, nhiên liệu ghi nhận khi 0 giờ máy, điện tháng tăng trên 1,5 lần "
        + "trung bình 3 tháng trước; cùng các gợi ý tiết kiệm điện/nhiên liệu, giảm phát thải, bổ sung hệ số – mỗi mục có bằng chứng.", "SUSTAINABILITY", """
        {"type":"object","properties":{"projectId":{"type":"integer","minimum":1}},"additionalProperties":false}
        """, null, Permissions.Sustainability.View, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var r = await carbon.InsightsAsync(In.OptLong(input, "projectId"));
        return new { Anomalies = r.Anomalies.Take(25), r.Suggestions, r.Note };
    }
}

public sealed class CarbonFactorsTool(CarbonService carbon) : AiTool
{
    public override ToolDefinition Definition { get; } = new("esg.factors", "Hệ số phát thải đã cấu hình",
        "Danh sách hệ số phát thải doanh nghiệp đã nhập: mã, loại hoạt động, đối tượng, đơn vị, giá trị, nguồn, năm, phiên bản, phương pháp, phạm vi, hiệu lực, "
        + "trạng thái xác minh. Dùng để nêu nguồn hệ số; không tự tạo hay ước đoán hệ số.", "SUSTAINABILITY", """
        {"type":"object","properties":{"activityType":{"type":"string","enum":["MATERIAL","FUEL","ELECTRICITY","WATER","TRANSPORT","WASTE","SUBCONTRACT","EQUIPMENT_RENTAL","OTHER"]}},
         "additionalProperties":false}
        """, null, Permissions.Sustainability.View, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var list = await carbon.FactorsAsync(In.Str(input, "activityType"), "ACTIVE", null);
        return list.Take(60).Select(f => new
        {
            f.FactorCode, f.Name, f.ActivityType, f.MaterialCode, f.MaterialCategoryName, f.FuelType, f.SubType, f.Unit, f.Value, f.GasBasis, f.Source,
            f.SourceYear, f.VersionLabel, f.Boundary, f.ValidFrom, f.ValidTo, f.VerificationStatus, f.UsedBy,
        });
    }
}

public sealed class CarbonMaterialOptionsTool(CarbonService carbon) : AiTool
{
    public override ToolDefinition Definition { get; } = new("esg.material_options", "So sánh phát thải phương án vật liệu",
        "Tính phát thải sản xuất vật liệu của 2–10 phương án (vật tư, khối lượng, đơn vị) theo hệ số đã cấu hình; phương án chưa có hệ số trả lý do thay vì số. "
        + "Không bao gồm vận chuyển, hao hụt; không thay cho đánh giá kỹ thuật.", "SUSTAINABILITY", """
        {"type":"object","properties":{"options":{"type":"array","minItems":2,"maxItems":10,"items":{"type":"object","properties":{
           "label":{"type":"string","maxLength":100},"materialId":{"type":"integer","minimum":1},"quantity":{"type":"number","exclusiveMinimum":0},
           "unit":{"type":"string","maxLength":20}},"required":["materialId","quantity"],"additionalProperties":false}}},
         "required":["options"],"additionalProperties":false}
        """, null, Permissions.Sustainability.View, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var options = (input["options"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(o => new MaterialOptionInput(In.Str(o, "label"), In.Long(o, "materialId"), In.Dec(o, "quantity"), In.Str(o, "unit"))).ToList();
        return await carbon.MaterialOptionsAsync(new MaterialOptionsInput(options, null));
    }
}
