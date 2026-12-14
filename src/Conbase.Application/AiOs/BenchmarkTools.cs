using System.Text.Json.Nodes;
using Conbase.Application.Benchmark;
using Conbase.Domain;

namespace Conbase.Application.AiOs.Tools;

// ====================================================================== S6 – Project Benchmark (read-only)
// The tools call BenchmarkService under the executing identity: project scope, the ledger / vendor permission of each metric group, the minimum
// sample and the industry anonymity thresholds all apply exactly as for a person. None of them recomputes data, saves a report or changes consent.

public sealed class BenchmarkProjectPositionTool(BenchmarkService benchmark) : AiTool
{
    public override ToolDefinition Definition { get; } = new("benchmark.project_position", "Vị trí của dự án so với dự án tương đồng",
        "So sánh một dự án với các dự án cùng loại, cùng nhóm quy mô của doanh nghiệp: với mỗi chỉ số trả giá trị của dự án, số mẫu, trung vị, phân vị 25/75, "
        + "thứ hạng phần trăm và vị trí (BETTER/TYPICAL/WORSE theo chiều tốt của chỉ số), hoặc lý do không đủ mẫu / không tính được. Kèm chi phí trên m² "
        + "theo hạng mục (mã chi phí cấp 1) so với trung vị nhóm.", "BENCHMARK", """
        {"type":"object","properties":{"projectId":{"type":"integer","minimum":1}},"required":["projectId"],"additionalProperties":false}
        """, null, Permissions.Benchmark.View, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var r = await benchmark.ProjectAsync(In.Long(input, "projectId"));
        return new
        {
            r.Profile.Project.ProjectCode, r.Profile.Project.ProjectName, r.Profile.Project.Status, r.Profile.AreaBand, r.Profile.ValueBand,
            MissingProfile = r.Profile.Missing, r.NotComparableReason, DataSetAsOf = r.DataSet?.AsOfDate,
            Criteria = r.Comparison?.Criteria, r.Comparison?.CandidateProjects, HiddenGroups = r.Comparison?.HiddenGroups,
            Metrics = r.Comparison?.Metrics.Select(m => new
            {
                m.Definition.Code, m.Definition.Name, m.Definition.Unit, m.Definition.Direction, m.SampleSize, m.Sufficient,
                Value = m.Subject?.Value, SubjectStatus = m.Subject?.Status, m.Subject?.ExclusionReason, m.Subject?.PercentRank, m.Subject?.Position,
                Median = m.Stats?.Median, P25 = m.Stats?.P25, P75 = m.Stats?.P75, m.Message,
                Industry = m.Industry is { Status: "OK" } i ? new { i.Median, i.P25, i.P75, i.ProjectCount } : null,
            }),
            CostByCode = r.CostByCode.Take(15),
        };
    }
}

public sealed class BenchmarkRankingTool(BenchmarkService benchmark) : AiTool
{
    public override ToolDefinition Definition { get; } = new("benchmark.ranking", "Xếp hạng dự án theo một chỉ số",
        "Xếp hạng các dự án trong phạm vi được xem theo một chỉ số benchmark (tốt nhất trước theo chiều của chỉ số). Mỗi dự án chỉ so với dự án cùng loại, "
        + "cùng nhóm quy mô; trung vị/phân vị 75 của nhóm chỉ có khi đủ mẫu. Dùng để tìm dự án hiệu quả nhất, năng suất thấp hơn benchmark.", "BENCHMARK", """
        {"type":"object","properties":{"metric":{"type":"string","minLength":3,"maxLength":50}},"required":["metric"],"additionalProperties":false}
        """, null, Permissions.Benchmark.View, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var r = await benchmark.RankingAsync(In.Str(input, "metric") ?? "");
        return new
        {
            r.Definition.Code, r.Definition.Name, r.Definition.Unit, r.Definition.Direction, r.AsOfDate, r.Message, r.ExcludedCount,
            ExcludedReasons = r.ExcludedReasons.Take(5), Items = r.Items.Take(30),
        };
    }
}

public sealed class BenchmarkCostRiskTool(BenchmarkService benchmark) : AiTool
{
    public override ToolDefinition Definition { get; } = new("benchmark.cost_risk", "Dự án có nguy cơ vượt benchmark chi phí",
        "Các dự án đang thi công có chi phí đã cam kết/phát sinh trên m² vượt phân vị 75 chi phí cuối cùng của dự án tương đồng đã hoàn thành, kèm bằng chứng "
        + "(số mẫu, trung vị, phân vị 75, ngân sách). Dự án không kiểm tra được có lý do (thiếu diện tích, không đủ mẫu).", "BENCHMARK", """
        {"type":"object","properties":{},"additionalProperties":false}
        """, null, Permissions.Finance.LedgerView, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var r = await benchmark.CostRiskAsync();
        return new { r.AsOfDate, r.Message, r.Checked, NotChecked = r.NotChecked.Take(5), AtRisk = r.AtRisk.Take(20) };
    }
}

public sealed class BenchmarkSuppliersTool(BenchmarkService benchmark) : AiTool
{
    public override ToolDefinition Definition { get; } = new("benchmark.suppliers", "Benchmark nhà cung cấp, thầu phụ",
        "Chỉ số nội bộ của nhà cung cấp/thầu phụ: tỷ lệ giao đúng hạn, chỉ số giá so với trung vị (100 = bằng trung vị), tỷ lệ lỗi, số vấn đề hiện trường, "
        + "điểm đánh giá. Chỉ số dựa trên ít bản ghi chỉ mang tính tham khảo. Dùng để tìm nhà cung cấp chất lượng tốt.", "BENCHMARK", """
        {"type":"object","properties":{"metric":{"type":"string","enum":["SUP_ON_TIME_DELIVERY","SUP_PRICE_INDEX","SUP_DEFECT_RATE","SUP_FIELD_ISSUES"]}},"additionalProperties":false}
        """, null, Permissions.Vendor.View, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var r = await benchmark.SuppliersAsync();
        var metric = In.Str(input, "metric") ?? "SUP_ON_TIME_DELIVERY";
        var dir = r.Definitions.FirstOrDefault(d => d.Code == metric)?.Direction ?? BenchmarkValues.HigherBetter;
        var withValue = r.Partners.Where(p => p.Metrics.TryGetValue(metric, out var m) && m.Value is not null).ToList();
        var ordered = dir == BenchmarkValues.HigherBetter ? withValue.OrderByDescending(p => p.Metrics[metric].Value) : withValue.OrderBy(p => p.Metrics[metric].Value);
        return new
        {
            r.AsOfDate, r.Message, r.MinSourceCount, Metric = metric, Direction = dir,
            Partners = ordered.Take(30).Select(p => new
            {
                p.PartnerId, p.PartnerCode, p.PartnerName, p.EvaluationScore, p.Evaluations,
                Metrics = p.Metrics.Where(m => m.Value.Value is not null).ToDictionary(m => m.Key, m => new { m.Value.Value, m.Value.SourceCount }),
            }),
        };
    }
}
