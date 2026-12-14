using System.Text.Json.Nodes;
using Conbase.Application.Bim;
using Conbase.Domain;

namespace Conbase.Application.AiOs.Tools;

// ====================================================================== S5 – Digital Twin (read-only)
// The tools call the BIM services in the executing identity's scope. None changes data: there is no tool to map/unmap elements, record progress,
// certify quantities or quality, or accept work. 4D uses only VERIFIED field progress; 5D allocates ERP amounts without counting a transaction twice.

public sealed class BimModelHealthTool(BimModelService models, BimMappingService mappings) : AiTool
{
    public override ToolDefinition Definition { get; } = new("bim.model_health", "Tình trạng mô hình BIM",
        "Tình trạng một mô hình BIM: các phiên bản IFC (trạng thái xử lý, cảnh báo, lỗi), số cấu kiện theo loại và tầng, số liên kết ERP theo loại, "
        + "liên kết bị mất sau khi cập nhật mô hình (ORPHANED) kèm gợi ý cấu kiện thay thế. Gợi ý không được tự áp dụng.", "BIM", """
        {"type":"object","properties":{"modelId":{"type":"integer","minimum":1}},"required":["modelId"],"additionalProperties":false}
        """, null, Permissions.Bim.View, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var modelId = In.Long(input, "modelId");
        var d = await models.GetAsync(modelId);
        var orphans = d.Model.CurrentVersionId is null ? [] : await mappings.OrphansAsync(modelId);
        return new
        {
            d.Model.Id, d.Model.ModelCode, d.Model.ModelName, d.Model.ProjectId, d.Model.ProjectCode, d.Model.Discipline, d.Model.CurrentVersionNo,
            d.Model.ElementCount, d.MappedElements,
            Versions = d.Versions.Take(10).Select(v => new { v.VersionNo, v.Status, v.IfcSchema, v.ElementCount, v.Error, Warnings = v.Warnings.Take(10), v.IsCurrent }),
            Types = d.Types.Take(30), Storeys = d.Storeys.Select(s => new { s.Name, s.Elevation, s.ElementCount }), d.Mappings,
            Orphaned = orphans.Take(30).Select(o => new
            {
                o.Mapping.Id, o.Mapping.GlobalId, o.Mapping.TargetType, o.Mapping.TargetCode, o.Mapping.LastSeenVersionNo,
                LastSeen = o.LastSeen is null ? null : new { o.LastSeen.IfcType, o.LastSeen.Name, o.LastSeen.Tag, o.LastSeen.StoreyName },
                Suggestions = o.Suggestions.Take(3).Select(s => new { s.GlobalId, s.IfcType, s.Name, s.Tag, s.StoreyName }),
            }),
            OrphanedCount = orphans.Count,
        };
    }
}

public sealed class BimProgress4dTool(BimModelService models, BimInsightService insight) : AiTool
{
    public override ToolDefinition Definition { get; } = new("bim.progress_4d", "Tiến độ 4D trên mô hình",
        "Tiến độ 4D của mô hình tại một ngày: trạng thái từng hạng mục WBS (kế hoạch so với thực tế ĐÃ XÁC NHẬN tại hiện trường), đường găng, số cấu kiện "
        + "theo trạng thái (chậm, đang làm, hoàn thành, chưa gán WBS). Tiến độ chỉ lấy từ nhật ký tiến độ đã xác nhận – không suy từ hình dạng mô hình.", "BIM", """
        {"type":"object","properties":{"modelId":{"type":"integer","minimum":1},"date":{"type":"string","format":"date"}},"required":["modelId"],"additionalProperties":false}
        """, null, Permissions.Bim.View, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var modelId = In.Long(input, "modelId");
        var m = (await models.GetAsync(modelId)).Model;
        DateOnly? date = In.Str(input, "date") is { } s && DateOnly.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;
        var r = await insight.FourDAsync(m.ProjectId, modelId, date);
        return new
        {
            r.Date, r.Summary, r.UnmappedElements, r.ScheduleMessage, r.ScheduleStart, r.ScheduleEnd, r.Notes,
            Delayed = r.Wbs.Where(w => w.Status == BimValues.Delayed).Take(40)
                .Select(w => new { w.WbsCode, w.WbsName, w.PlannedEnd, w.PlannedPct, w.ActualPct, w.VerifiedEntries, w.Critical, w.ElementCount }),
            Critical = r.Wbs.Where(w => w.Critical).Take(40).Select(w => new { w.WbsCode, w.WbsName, w.PlannedStart, w.PlannedEnd, w.Status }),
        };
    }
}

public sealed class BimCost5dTool(BimModelService models, BimInsightService insight) : AiTool
{
    public override ToolDefinition Definition { get; } = new("bim.cost_5d", "Chi phí 5D trên mô hình",
        "Chi phí 5D: giá trị BOQ, ngân sách, cam kết, thực chi, dự báo và chênh lệch, gom theo tầng / loại cấu kiện / WBS / cấu kiện. Phần không phân bổ được "
        + "lên mô hình được tách riêng; tổng phân bổ + không phân bổ khớp tổng dự án (không tính trùng). Chỉ hiện số liệu mà vai trò được phép xem.", "BIM", """
        {"type":"object","properties":{"modelId":{"type":"integer","minimum":1},"groupBy":{"type":"string","enum":["STOREY","IFC_TYPE","WBS","ELEMENT"]}},"required":["modelId"],"additionalProperties":false}
        """, null, Permissions.Bim.View, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var modelId = In.Long(input, "modelId");
        var m = (await models.GetAsync(modelId)).Model;
        var r = await insight.FiveDAsync(m.ProjectId, modelId, In.Str(input, "groupBy"));
        return new { r.GroupBy, Rows = r.Rows.Take(60), r.Allocated, r.Unallocated, r.ProjectTotal, r.MappedElements, r.RowsTruncated, r.Notes };
    }
}

public sealed class BimQuantityCheckTool(BimInsightService insight) : AiTool
{
    public override ToolDefinition Definition { get; } = new("bim.quantity_check", "Đối chiếu khối lượng mô hình – BOQ",
        "So khối lượng đo từ mô hình (thể tích/diện tích/chiều dài/khối lượng của các cấu kiện đã gán dòng BOQ) với khối lượng BOQ, đánh dấu lệch trên ±5%, "
        + "đơn vị không quy đổi được hoặc thiếu số liệu. Chỉ là đối chiếu tham khảo – không xác nhận khối lượng nghiệm thu.", "BIM", """
        {"type":"object","properties":{"modelId":{"type":"integer","minimum":1}},"required":["modelId"],"additionalProperties":false}
        """, null, Permissions.Estimate.BoqView, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var r = await insight.QuantityCheckAsync(In.Long(input, "modelId"));
        return new
        {
            Flagged = r.Lines.Where(l => l.Flag != "OK").Take(60), OkCount = r.Lines.Count(l => l.Flag == "OK"), LineCount = r.Lines.Count, r.Notes,
        };
    }
}
