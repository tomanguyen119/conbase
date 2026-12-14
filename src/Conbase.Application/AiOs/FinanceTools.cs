using System.Text.Json.Nodes;
using Conbase.Application.Finance;
using Conbase.Domain;

namespace Conbase.Application.AiOs.Tools;

// ====================================================================== S3 – Cashflow & Financing Intelligence (read-only)
// The tools call CashflowService in the executing identity's scope (fin.cashflow.view + company-wide data scope, or project access for a project view).
// None changes data: there is no tool to plan a payment, create a payment order, move money, borrow or commit credit.

public sealed class CashflowSummaryTool(CashflowService cashflow) : AiTool
{
    public override ToolDefinition Definition { get; } = new("fin.cashflow_summary", "Dự báo dòng tiền",
        "Dự báo dòng tiền công ty (hoặc một dự án) theo kỳ: số dư đầu kỳ, tiền thu, tiền chi, dòng tiền thuần, số dư cuối kỳ, mức tối thiểu và thiếu hụt vốn. "
        + "Mỗi khoản ghi rõ loại dữ liệu (ACTUAL/USER_CONFIRMED/FORECAST/SCENARIO) và nguồn; có danh sách thiếu dữ liệu. Có thể áp dụng một kịch bản đã lưu để so sánh.",
        "FINANCE", """
        {"type":"object","properties":{"projectId":{"type":"integer","minimum":1},"horizonDays":{"type":"integer","minimum":7,"maximum":730},
         "grain":{"type":"string","enum":["DAY","WEEK","MONTH","QUARTER"]},"scenarioId":{"type":"integer","minimum":1}},"additionalProperties":false}
        """, null, Permissions.Finance.CashflowView, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var q = new CashflowQuery
        {
            ProjectId = In.OptLong(input, "projectId"), HorizonDays = (int?)In.OptLong(input, "horizonDays") ?? 90, Grain = In.Str(input, "grain") ?? "MONTH",
            IncludeLines = true,
        };
        CashflowForecastDto f;
        ScenarioComparisonDto? cmp = null;
        if (In.OptLong(input, "scenarioId") is { } sid && q.ProjectId is null)
        {
            cmp = await cashflow.CompareAsync(sid, q);
            q.ScenarioId = sid;
        }
        f = await cashflow.ForecastAsync(q);
        return new
        {
            f.Scope, f.ProjectCode, f.CurrencyCode, f.From, f.To, f.Grain, f.ScenarioName,
            Opening = new { f.OpeningBalance, f.OpeningSource, f.MinimumCash },
            Totals = new { f.TotalIn, f.TotalOut, f.Net, f.ClosingBalance, f.LowestBalance, f.LowestDate, f.FundingGap, f.FirstShortfallDate },
            Periods = f.Periods.Select(p => new { p.Label, p.Opening, p.CashIn, p.CashOut, p.Net, p.Closing, p.LowestBalance, p.FundingGap }),
            Categories = f.Categories.Select(c => new { c.Direction, c.Category, c.Amount, c.Actual, c.UserConfirmed, c.Forecast, c.Scenario }),
            LargestItems = f.Lines.OrderByDescending(l => l.Amount).Take(15)
                .Select(l => new { l.Date, l.Direction, l.Category, l.DataType, l.SourceRef, l.ProjectCode, l.Counterparty, l.Amount, l.Description }),
            Unscheduled = new { f.UnscheduledIn, f.UnscheduledOut, Top = f.Unscheduled.Take(8).Select(l => new { l.Direction, l.SourceRef, l.Amount, l.Description }) },
            f.AfterHorizonIn, f.AfterHorizonOut, f.ScheduledSharePct,
            DataGaps = f.DataGaps,
            Comparison = cmp is null ? null : new
            {
                cmp.BaseLowest, cmp.ScenarioLowest, cmp.BaseFundingGap, cmp.ScenarioFundingGap, cmp.BaseFirstShortfall, cmp.ScenarioFirstShortfall, cmp.Findings,
            },
        };
    }
}

public sealed class WorkingCapitalTool(CashflowService cashflow) : AiTool
{
    public override ToolDefinition Definition { get; } = new("fin.working_capital", "Vốn lưu động",
        "Vốn lưu động: tiền, phải thu/phải trả (kèm tuổi nợ), giữ lại bảo hành, tạm ứng chưa thu hồi, vốn bị chiếm dụng; DSO/DPO chỉ có khi dữ liệu đủ điều kiện "
        + "(nếu không có lý do).", "FINANCE", """
        {"type":"object","properties":{"projectId":{"type":"integer","minimum":1}},"additionalProperties":false}
        """, null, Permissions.Finance.CashflowView, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct) =>
        await cashflow.WorkingCapitalAsync(In.OptLong(input, "projectId"));
}

public sealed class PaymentPriorityTool(CashflowService cashflow) : AiTool
{
    public override ToolDefinition Definition { get; } = new("fin.payment_priority", "Đề xuất thứ tự thanh toán",
        "Các khoản phải trả chưa đưa vào kế hoạch chi, xếp theo mức ưu tiên (quá hạn, nhà thầu phụ/thiết bị, sắp đến hạn) và lũy kế so với tiền khả dụng. "
        + "Chỉ là đề xuất – người phụ trách tự lập kế hoạch chi tuần.", "FINANCE", """
        {"type":"object","properties":{"projectId":{"type":"integer","minimum":1},"take":{"type":"integer","minimum":1,"maximum":50}},"additionalProperties":false}
        """, null, Permissions.Finance.CashflowView, RiskLevels.Read, ToolCategories.Query);

    public override async Task<object?> ExecuteAsync(ToolContext ctx, JsonObject input, CancellationToken ct)
    {
        var d = await cashflow.PaymentPriorityAsync(In.OptLong(input, "projectId"));
        var take = (int?)In.OptLong(input, "take") ?? 20;
        return new { d.CurrencyCode, d.AvailableCash, d.AlreadyPlanned, d.AvailableForNew, Count = d.Items.Count, Items = d.Items.Take(take), d.Note };
    }
}
