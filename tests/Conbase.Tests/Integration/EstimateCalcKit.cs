using Conbase.Application.Estimates;
using Conbase.Tests.Infrastructure;

namespace Conbase.Tests.Integration;

/// <summary>
/// Đợt 2 (Q5 ở máy chủ): an estimate is calculated only with a cost summary template declared by the company. Tests that used to send the three %
/// of the former fixed formula create such a template here – the same formulas as the former formula, no rate of its own: the rates are given per
/// calculation – so their totals do not change.
/// </summary>
internal static class EstimateCalcKit
{
    /// <summary>Creates and activates a company template (needs the template permission: pass the admin client).</summary>
    public static async Task<long> TemplateAsync(ApiClient api)
    {
        var code = TestData.Unique("THKP");
        var t = await api.OkAsync(api.PostAsync<CalcTemplateDto>("/api/est-calc-templates", new
        {
            templateCode = code, templateName = "Tổng hợp kinh phí (kiểm thử)",
            lines = new object[]
            {
                new { lineCode = "TT", lineName = "Chi phí trực tiếp", formula = "T" },
                new { lineCode = "C", lineName = "Chi phí chung", formula = "TT * RATE / 100" },
                new { lineCode = "TL", lineName = "Lợi nhuận", formula = "(TT + C) * RATE / 100" },
                new { lineCode = "G", lineName = "Giá trị trước thuế", formula = "TT + C + TL" },
                new { lineCode = "GTGT", lineName = "Thuế GTGT", formula = "G * RATE / 100" },
                new { lineCode = "GXD", lineName = "Tổng giá trị sau thuế", formula = "G * (1 + RATE / 100)", roundDecimals = (int?)4 },
            },
        }));
        t = await api.OkAsync(api.PostAsync<CalcTemplateDto>($"/api/est-calc-templates/{t.Id}/activate", new { rowVersion = t.RowVersion }));
        return t.Id;
    }

    /// <summary>Body of POST /api/estimates on a company template with the given overhead / profit / VAT %.</summary>
    public static object Body(long templateId, long boqId, string estimateType, decimal overheadPct, decimal profitPct, decimal vatPct) => new
    {
        boqId, estimateType, overheadPct = 0m, profitPct = 0m, vatPct = 0m, calcTemplateId = templateId,
        rates = new Dictionary<string, decimal> { ["C"] = overheadPct, ["TL"] = profitPct, ["GTGT"] = vatPct, ["GXD"] = vatPct },
    };

    /// <summary>Creates a template with <paramref name="templateApi"/> and returns the estimate body.</summary>
    public static async Task<object> BodyAsync(ApiClient templateApi, long boqId, string estimateType, decimal overheadPct, decimal profitPct, decimal vatPct) =>
        Body(await TemplateAsync(templateApi), boqId, estimateType, overheadPct, profitPct, vatPct);
}
