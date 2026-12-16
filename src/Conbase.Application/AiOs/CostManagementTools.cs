using System.Text.Json.Nodes;
using Conbase.Application.Estimates;
using Conbase.Application.Finance;
using Conbase.Domain;

namespace Conbase.Application.AiOs.Tools;

// ====================================================================== V067 – Project cost management (read-only)
// By WBS (cost control V065, profit V066, settlement V067) – fin.cost_intelligence stays the by-cost-code profit picture. Every tool calls the normal
// application service in the executing identity's scope (permission + project data scope); none changes data.

public sealed class CostControlWbsTool(CostControlService costs) : AiTool
{
    public override ToolDefinition Definition { get; } = new("fin.cost_control_wbs", "Kiểm soát chi phí theo WBS",
        "Chi phí của một dự án theo hạng mục WBS (cộng các mã chi phí): ngân sách, cam kết, thực hiện, đã trả, ETC, EAC, chênh lệch (âm = vượt), EV/CPI "
        + "khi có tiến độ. Xếp theo mức vượt ngân sách lớn nhất trước. detail=true: trả từng cặp WBS × mã chi phí. wbsCode: chỉ hạng mục có mã bắt đầu bằng giá trị này.",
        "FINANCE", """
        {"type":"object","properties":{"projectId":{"type":"integer","minimum":1},"detail":{"type":"boolean"},"wbsCode":{"type":"string","maxLength":50},
         "top":{"type":"integer","minimum":1,"maximum":100}},"required":["projectId"],"additionalProperties":false}
        """, null, Permissions.Finance.ReportView, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var cc = await costs.GetAsync(In.Long(input, "projectId"));
        var prefix = In.Str(input, "wbsCode");
        var top = (int)(In.OptLong(input, "top") ?? 20);
        var detail = input["detail"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
        var rows = cc.Rows.Where(r => string.IsNullOrEmpty(prefix) || (r.WbsCode ?? "").StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
        object items = detail
            ? rows.OrderBy(r => r.Variance).Take(top).Select(r => new
            {
                r.WbsItemId, r.WbsCode, r.WbsName, r.CostCodeId, r.CostCode, r.CostName, r.Budget, r.Committed, r.Incurred, r.Settled, r.EstimateToComplete,
                r.EstimateAtCompletion, r.Variance, r.EacBasis, r.ProgressPercent, r.EarnedValue, r.Cpi, r.OverBudget,
            }).ToList()
            : rows.GroupBy(r => r.WbsItemId).Select(g =>
            {
                var ev = g.Sum(r => r.EarnedValue ?? 0);
                var inc = g.Sum(r => r.Incurred);
                return new
                {
                    WbsItemId = g.Key, WbsCode = g.First().WbsCode ?? "(chưa phân bổ WBS)", g.First().WbsName, g.First().ProgressPercent,
                    Budget = g.Sum(r => r.Budget), Committed = g.Sum(r => r.Committed), Incurred = inc, Settled = g.Sum(r => r.Settled),
                    EstimateToComplete = g.Sum(r => r.EstimateToComplete), EstimateAtCompletion = g.Sum(r => r.EstimateAtCompletion),
                    Variance = g.Sum(r => r.Variance), EarnedValue = ev > 0 ? ev : (decimal?)null, Cpi = ev > 0 && inc > 0 ? Math.Round(ev / inc, 4) : (decimal?)null,
                    OverBudgetLines = g.Count(r => r.OverBudget),
                };
            }).OrderBy(r => r.Variance).Take(top).ToList();
        return new
        {
            cc.ProjectId, cc.CurrencyCode, cc.BudgetNo, cc.EacMethod,
            Totals = new { cc.Budget, cc.Committed, cc.Incurred, cc.Settled, cc.EstimateToComplete, cc.EstimateAtCompletion, cc.Variance, cc.OverBudgetRows },
            Rows = items,
            Note = "Chênh lệch = ngân sách − EAC (âm = vượt ngân sách). Số liệu chưa VAT; Settled = đã thanh toán.",
        };
    }
}

public sealed class EacDelayScenarioTool(CostControlService costs) : AiTool
{
    public override ToolDefinition Definition { get; } = new("fin.eac_delay_scenario", "Kịch bản chậm tiến độ (what-if)",
        "Ước tính chi phí phát sinh thêm nếu dự án hoàn thành chậm N tháng: các mã chi phí theo thời gian (quản lý công trường, an toàn, điện nước, thuê máy "
        + "theo tháng…) tiếp tục phát sinh theo mức tháng (3 tháng gần nhất, hoặc ngân sách chia đều cho thời gian kế hoạch); trả EAC, chênh lệch ngân sách và "
        + "lợi nhuận trước/sau. Chỉ là ƯỚC TÍNH – không lưu, không thay đổi dự báo.",
        "FINANCE", """
        {"type":"object","properties":{"projectId":{"type":"integer","minimum":1},"months":{"type":"integer","minimum":1,"maximum":36}},
         "required":["projectId","months"],"additionalProperties":false}
        """, null, Permissions.Finance.ReportView, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct) =>
        await costs.DelayScenarioAsync(In.Long(input, "projectId"), (int)In.Long(input, "months"));
}

public sealed class ProfitByWbsTool(BoqMappingService mapping) : AiTool
{
    public override ToolDefinition Definition { get; } = new("fin.profit_by_wbs", "Lợi nhuận theo WBS / dòng thương mại / hợp đồng",
        "Lợi nhuận dự kiến của dự án theo hạng mục WBS, dòng BOQ thương mại và hợp đồng doanh thu: doanh thu (hợp đồng + phát sinh) giao cho WBS qua liên kết "
        + "BOQ thương mại – thi công đang hiệu lực, chi phí hoàn thành (EAC) từ kiểm soát chi phí. Kèm doanh thu chưa liên kết, chi phí chưa phân bổ và cảnh báo.",
        "FINANCE", """
        {"type":"object","properties":{"projectId":{"type":"integer","minimum":1},"top":{"type":"integer","minimum":1,"maximum":100}},
         "required":["projectId"],"additionalProperties":false}
        """, null, Permissions.Finance.ProfitView, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var p = await mapping.ProfitabilityAsync(In.Long(input, "projectId"));
        var top = (int)(In.OptLong(input, "top") ?? 15);
        return new
        {
            p.ProjectId, p.CurrencyCode, p.MappingVersion,
            Revenue = new { p.ContractRevenue, p.ApprovedVariation, p.LedgerRevenue, p.AllocatedRevenue, p.UnmappedRevenue },
            Cost = new { p.Budget, p.Committed, p.Actual, p.EstimateToComplete, p.EstimateAtCompletion, p.UnallocatedCost },
            p.ForecastProfit, p.Margin,
            WorstWbs = p.Wbs.OrderBy(w => w.ForecastProfit).Take(top)
                .Select(w => new { w.WbsItemId, w.WbsCode, w.WbsName, w.Level, w.Revenue, w.EstimateAtCompletion, w.ForecastProfit, w.Margin, w.NoRevenue }),
            Contracts = p.Contracts.Select(c => new { c.ContractId, c.ContractNo, c.Revenue, c.EstimateAtCompletion, c.ForecastProfit, c.Margin }),
            WorstCommercialLines = p.Commercial.OrderBy(c => c.ForecastProfit).Take(top)
                .Select(c => new { c.ItemId, c.BoqNo, c.ItemNo, c.Description, c.Revenue, c.EstimateAtCompletion, c.ForecastProfit, c.Margin }),
            p.Warnings,
        };
    }
}

public sealed class CostSettlementsTool(CostSettlementService settlements) : AiTool
{
    public override ToolDefinition Definition { get; } = new("fin.cost_settlements", "Quyết toán chi phí WBS",
        "Các quyết toán chi phí của một dự án (theo WBS / giai đoạn / toàn dự án): số, phạm vi, ngày chốt, trạng thái (nháp, chờ duyệt, đã duyệt, chờ mở lại, "
        + "đã mở lại), số liệu chốt và các hạng mục WBS đang khóa chi phí. settlementId: chi tiết một quyết toán kèm cảnh báo.",
        "FINANCE", """
        {"type":"object","properties":{"projectId":{"type":"integer","minimum":1},"settlementId":{"type":"integer","minimum":1}},
         "required":["projectId"],"additionalProperties":false}
        """, null, Permissions.Finance.ReportView, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var projectId = In.Long(input, "projectId");
        if (In.OptLong(input, "settlementId") is { } id)
        {
            var d = await settlements.GetAsync(id);
            if (d.Head.ProjectId != projectId) throw new Shared.NotFoundException("Quyết toán chi phí", id);
            return new { d.Head, d.CurrencyCode, d.Live, d.PostedAfterApproval, d.Warnings, Lines = d.Lines.OrderBy(l => l.Variance).Take(50) };
        }
        var o = await settlements.OverviewAsync(projectId);
        return new
        {
            o.ProjectId, o.CurrencyCode, o.ProjectClosed, ClosedWbsItems = o.ClosedWbsItemIds.Count,
            Items = o.Items.Select(h => new
            {
                h.Id, h.SettlementNo, Scope = h.WbsItemId is null ? "PROJECT" : h.WbsCode, h.WbsName, h.AsOfDate, h.Status, h.Budget, h.Committed, h.Incurred,
                h.Settled, h.EstimateAtCompletion, h.ApprovedAt, h.ReopenReason, h.ReopenedAt,
            }),
        };
    }
}
