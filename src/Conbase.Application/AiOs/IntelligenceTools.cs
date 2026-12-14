using System.Text.Json.Nodes;
using Conbase.Application.Construction;
using Conbase.Application.Finance;
using Conbase.Domain;

namespace Conbase.Application.AiOs.Tools;

// ====================================================================== S1 – Cost & Field Intelligence (read-only)
// Every tool calls the normal application service in the executing identity's scope, so fin.profit.view / prj.project.view and the project data scope
// apply exactly as for a person. None of them changes data: agents explain findings and recommend; people decide.

public sealed class CostIntelligenceTool(CostIntelligenceService costs) : AiTool
{
    public override ToolDefinition Definition { get; } = new("fin.cost_intelligence", "Lợi nhuận & dự báo chi phí dự án",
        "Bức tranh lợi nhuận của một dự án: doanh thu hợp đồng, ngân sách gốc/hiện hành, chi phí cam kết/phát sinh/đã chi (THỰC TẾ), EAC, lợi nhuận và biên dự kiến "
        + "(DỰ BÁO), giá trị thu được (EV/CPI/SPI chỉ khi đủ dữ liệu – nếu không có lý do), cảnh báo phương pháp và các mã chi phí lệch nhiều nhất.",
        "FINANCE", """
        {"type":"object","properties":{"projectId":{"type":"integer","minimum":1}},"required":["projectId"],"additionalProperties":false}
        """, null, Permissions.Finance.ProfitView, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var d = await costs.GetAsync(In.Long(input, "projectId"));
        return new
        {
            d.ProjectId, d.ProjectCode, d.ProjectName, d.CurrencyCode,
            Actual = new { d.Committed, d.Incurred, d.Settled, d.UnallocatedCost, d.RevenueIncurred, d.RevenueSettled },
            Plan = new { d.RevenueAtCompletion, d.RevenueSource, d.OriginalBudget, d.CurrentBudget, d.BudgetedMarginPct },
            Forecast = new { d.EstimateAtCompletion, d.EstimateToComplete, d.ProjectedProfit, d.MarginPct, Warnings = d.EacWarnings },
            d.ProgressPercent,
            EarnedValue = d.EarnedValue.Available
                ? (object)new { Available = true, d.EarnedValue.EarnedValue, d.EarnedValue.PlannedValue, d.EarnedValue.ActualCost, d.EarnedValue.Cpi, d.EarnedValue.Spi,
                    d.EarnedValue.EacByCpi, Notes = d.EarnedValue.Missing }
                : new { Available = false, Reasons = d.EarnedValue.Missing },
            WorstLines = d.Lines.OrderBy(l => l.Variance).Take(8)
                .Select(l => new { l.CostCodeId, l.CostCode, l.CostName, l.Budget, l.Committed, l.Incurred, l.EstimateAtCompletion, l.Variance, l.EacMethod }),
            Trend = d.Trend.Take(8).Select(t => new { t.SnapshotDate, t.EstimateAtCompletion, t.ProjectedProfit, t.MarginPct }),
            d.OpenAnomalies, d.HighAnomalies,
        };
    }
}

public sealed class ListCostAnomaliesTool(CostIntelligenceService costs) : AiTool
{
    public override ToolDefinition Definition { get; } = new("fin.list_cost_anomalies", "Cảnh báo bất thường chi phí",
        "Các cảnh báo bất thường chi phí đang mở của một dự án (giá cao hơn lịch sử, nghi trùng hóa đơn, vượt ngân sách, chi phí chưa gắn mã, vượt định mức, "
        + "chi phí đi trước tiến độ, công nợ vượt hợp đồng) kèm bằng chứng và độ tin cậy. Lọc theo ruleCode nếu cần.",
        "FINANCE", """
        {"type":"object","properties":{"projectId":{"type":"integer","minimum":1},"ruleCode":{"type":"string","maxLength":40}},
         "required":["projectId"],"additionalProperties":false}
        """, null, Permissions.Finance.ProfitView, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var page = await costs.AnomaliesAsync(In.Long(input, "projectId"), new AnomalyQuery { Rule = In.Str(input, "ruleCode"), PageSize = 30 });
        return new
        {
            page.Total,
            Items = page.Items.Select(a => new
            {
                AnomalyId = a.Id, a.RuleCode, a.Severity, a.Confidence, a.Title, a.Explanation, a.Suggestion, a.ActualValue, a.ExpectedValue, a.DeviationPct,
                a.AmountAtRisk, a.SourceType, a.SourceId, a.SourceRef, a.Status, a.LastDetectedAt, a.Evidence,
            }),
        };
    }
}

public sealed class FieldSummaryTool(FieldIssueService field) : AiTool
{
    public override ToolDefinition Definition { get; } = new("ops.field_summary", "Tình hình hiện trường",
        "Tổng hợp hiện trường của một dự án: vấn đề đang mở theo loại/mức độ, quá hạn, chờ xác minh, thiếu ảnh, NCR/sự cố mở, ngày thiếu nhật ký và các cảnh báo.",
        "PROJECT", """
        {"type":"object","properties":{"projectId":{"type":"integer","minimum":1}},"required":["projectId"],"additionalProperties":false}
        """, null, Permissions.Project.View, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct) =>
        await field.SummaryAsync(In.Long(input, "projectId"));
}

public sealed class GetFieldIssueTool(FieldIssueService field) : AiTool
{
    public override ToolDefinition Definition { get; } = new("ops.get_field_issue", "Chi tiết vấn đề hiện trường",
        "Chi tiết một vấn đề hiện trường: loại, mức độ, mô tả, vị trí/hạng mục, người phụ trách, hạn xử lý, trạng thái, nguyên nhân/biện pháp và số ảnh.",
        "PROJECT", """
        {"type":"object","properties":{"fieldIssueId":{"type":"integer","minimum":1}},"required":["fieldIssueId"],"additionalProperties":false}
        """, null, Permissions.Project.View, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var d = await field.GetAsync(In.Long(input, "fieldIssueId"));
        return new
        {
            FieldIssueId = d.Id, d.ProjectId, d.ProjectCode, d.IssueNo, d.IssueType, d.Title, d.Description, d.Location, d.WbsItemId, d.WbsCode, d.Severity,
            d.Status, d.ObservedAt, d.AssigneeName, d.ResponsiblePartnerName, d.DueDate, d.RootCause, d.Resolution, d.NcrNo, d.IncidentNo, d.Overdue,
            PhotoCount = d.Photos.Count,
        };
    }
}
