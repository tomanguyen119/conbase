using System.Net;
using Conbase.Application.Estimates;
using Conbase.Application.Projects;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Đợt 1 – D1-08: kiểm soát phân tích đơn giá và tổng hợp kinh phí (discovery C: B3, B4, B5, B8, B11).
/// - B5: đơn vị định mức "100m3" quy đổi về đơn vị dòng "m3"; đơn vị không tương thích bị chặn.
/// - B3: hao phí định mức đọc lại trên máy chủ (không tin giá trị client gửi); loại hao phí phải khớp loại tài nguyên và định mức.
/// - B8: chỉ dùng định mức của bộ đã phát hành; bộ giá phải đã phát hành và còn hiệu lực ở ngày lập giá của hồ sơ.
/// - B4: dòng nhập giá tay loại VL/NC/M đi vào đúng VL/NC/M của bảng tổng hợp (K chỉ còn phần khác).
/// - B11: dự toán theo mẫu cấu hình trả chi phí chung / lợi nhuận / VAT theo các khoản đã tính, không phải 0.
/// Giá, định mức, tỷ lệ ở đây là số liệu thử nghiệm.
/// </summary>
[Collection("api")]
public class UnitPriceAnalysisGuardTests(ConbaseFactory f)
{
    private const string Lib = "/api/est-library";

    private sealed record Ctx(ApiClient Qs, ProjectDetail Project, long M3, long BoqId, long Cement, long Labor, long Mixer, long Book, long NormSet);

    private static object Row(string key, string itemNo, string type, string desc, long? uomId = null, decimal qty = 0, decimal price = 0, int sort = 0) =>
        new { key, itemNo, itemType = type, description = desc, uomId, quantity = qty, unitPrice = price, sortOrder = sort };

    private static async Task<PriceSetDto> BookAsync(ApiClient qs, IEnumerable<(long Resource, decimal Price)> prices, string? from = "2020-01-01",
        string? to = null, bool publish = true)
    {
        var set = await qs.OkAsync(qs.PostAsync<PriceSetDto>($"{Lib}/price-sets",
            new { setCode = TestData.Unique("BG"), setName = "Bộ giá thử", sourceType = "MARKET_SURVEY", periodFrom = from, periodTo = to }));
        await qs.OkAsync(qs.PostAsync<PriceBatchResult>($"{Lib}/price-sets/{set.Id}/prices/batch",
            new { upserts = prices.Select(p => new { resourceId = p.Resource, unitPrice = p.Price }).ToArray() }));
        set = await qs.OkAsync(qs.GetAsync<PriceSetDto>($"{Lib}/price-sets/{set.Id}"));
        if (publish) set = await qs.OkAsync(qs.PostAsync<PriceSetDto>($"{Lib}/price-sets/{set.Id}/publish", new { rowVersion = set.RowVersion }));
        return set;
    }

    private static async Task<NormDto> NormAsync(ApiClient qs, long setId, string uom, params (long Resource, string Type, decimal Consumption)[] comps) =>
        await qs.OkAsync(qs.PostAsync<NormDto>($"{Lib}/norm-sets/{setId}/norms", new
        {
            normCode = TestData.Unique("AF"), workName = "Bê tông lót móng", uomText = uom,
            components = comps.Select(c => new { resourceId = c.Resource, componentType = c.Type, consumption = c.Consumption }).ToArray(),
        }));

    private static async Task PublishNormSetAsync(ApiClient qs, long setId)
    {
        var s = await qs.OkAsync(qs.GetAsync<NormSetDto>($"{Lib}/norm-sets/{setId}"));
        await qs.OkAsync(qs.PostAsync<NormSetDto>($"{Lib}/norm-sets/{setId}/publish", new { rowVersion = s.RowVersion }));
    }

    private async Task<Ctx> SetupAsync()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var qsUser = await TestData.CreateUserAsync(f, admin, "qs", [("QS", "PROJECT", project.Id)]);
        var qs = await f.LoginAsync(qsUser.UserName, TestData.Password);
        var m3 = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "M3").Id;
        var res = TestData.Unique("R");
        async Task<long> Resource(string suffix, string name, string type, string uom) =>
            (await qs.OkAsync(qs.PostAsync<ResourceDto>($"{Lib}/resources",
                new { resourceCode = res + suffix, resourceName = name, resourceType = type, uomText = uom }))).Id;
        var cement = await Resource("V", "Xi măng PCB40", "MATERIAL", "kg");
        var labor = await Resource("N", "Nhân công 3,5/7", "LABOR", "công");
        var mixer = await Resource("M", "Máy trộn 250l", "EQUIPMENT", "ca");
        var book = await BookAsync(qs, [(cement, 1_000m), (labor, 300_000m), (mixer, 500_000m)]);
        var normSet = await qs.OkAsync(qs.PostAsync<NormSetDto>($"{Lib}/norm-sets",
            new { setCode = TestData.Unique("DM"), setName = "Định mức doanh nghiệp", sourceType = "ENTERPRISE" }));
        var file = await qs.OkAsync(qs.PostAsync<EstimateFileDetail>("/api/estimate-files",
            new { fileName = "Kiểm soát phân tích đơn giá", fileType = "INTERNAL", projectId = project.Id, currencyCode = "VND" }));
        return new Ctx(qs, project, m3, file.Versions.Single().BoqId, cement, labor, mixer, book.Id, normSet.Id);
    }

    private static async Task<long> LineAsync(Ctx c, string type = "WORK", decimal qty = 10m, decimal price = 1m)
    {
        var sheet = await c.Qs.OkAsync(c.Qs.GetAsync<BoqSheet>($"/api/boqs/{c.BoqId}/sheet"));
        var saved = await c.Qs.OkAsync(c.Qs.PostAsync<BoqBatchResult>($"/api/boqs/{c.BoqId}/items/batch", new
        {
            baseRevision = sheet.ContentRevision,
            upserts = new[] { Row("w", TestData.Unique("1."), type, "Công tác thử", c.M3, qty, price, 1) },
        }));
        return saved.Keys["w"];
    }

    private static async Task<int> RevisionAsync(Ctx c) => (await c.Qs.OkAsync(c.Qs.GetAsync<BoqSheet>($"/api/boqs/{c.BoqId}/sheet"))).ContentRevision;

    private static object Comp(long resource, string type, decimal consumption, decimal? normConsumption, string? adjust = null) =>
        new { resourceId = resource, componentType = type, consumption, normConsumption, priceMode = "PRICESET", adjustReason = adjust };

    // ------------------------------------------------------------------ B5

    [Fact]
    public void Norm_unit_multiplier_is_read_and_incompatible_units_have_no_factor()
    {
        Assert.Equal(0.01m, NormUnit.Factor("100m3", "M3"));
        Assert.Equal(0.01m, NormUnit.Factor("100 m³", "m3"));
        Assert.Equal(0.001m, NormUnit.Factor("1000 m2", "M2"));
        Assert.Equal(1m, NormUnit.Factor("m3", "M3"));
        Assert.Equal(1m, NormUnit.Factor("tấn", "TAN"));
        Assert.Equal(0.001m, NormUnit.Factor("1 tấn", "KG"));        // 1 kg = 0,001 tấn
        Assert.Equal(1m, NormUnit.Factor("100m3", "100m3"));
        Assert.Null(NormUnit.Factor("100m3", "TAN"));
        Assert.Null(NormUnit.Factor("m2", "M3"));
        Assert.Null(NormUnit.Factor("100m3", null));
        Assert.Equal(1m, NormUnit.Factor("m3", null));
    }

    [Fact]
    public async Task Norm_per_100m3_is_converted_to_the_line_unit_and_incompatible_units_are_blocked()
    {
        var c = await SetupAsync();
        var qs = c.Qs;
        var per100 = await NormAsync(qs, c.NormSet, "100m3", (c.Cement, "MATERIAL", 20_000m), (c.Labor, "LABOR", 150m), (c.Mixer, "EQUIPMENT", 10m));
        var perTon = await NormAsync(qs, c.NormSet, "tấn", (c.Cement, "MATERIAL", 1_000m));
        await PublishNormSetAsync(qs, c.NormSet);
        await qs.OkAsync(qs.PutAsync<List<BoqPriceSourceDto>>($"/api/boqs/{c.BoqId}/price-sources", new { priceSetIds = new[] { c.Book } }));
        var item = await LineAsync(c);

        var draft = await qs.OkAsync(qs.PostAsync<AnalysisDraft>($"/api/boqs/{c.BoqId}/items/{item}/analysis/from-norm", new { normId = per100.Id }));
        Assert.True(draft.UomDiffers);
        Assert.Equal((200m, 1.5m, 0.1m), (draft.Components.Single(x => x.ComponentType == "MATERIAL").Consumption,
            draft.Components.Single(x => x.ComponentType == "LABOR").Consumption, draft.Components.Single(x => x.ComponentType == "EQUIPMENT").Consumption));
        Assert.Equal(200_000m + 450_000m + 50_000m, draft.Cost.UnitPrice);

        // the consumption of the norm unit (×100) saved as is: the server's norm consumption is per m3 → a reason is required
        var raw = await qs.PutAsync<AnalysisSaveResult>($"/api/boqs/{c.BoqId}/items/{item}/analysis", new
        {
            baseRevision = await RevisionAsync(c), normId = per100.Id, coefMaterial = 1m, coefLabor = 1m, coefEquipment = 1m,
            components = new[] { Comp(c.Cement, "MATERIAL", 20_000m, 20_000m), Comp(c.Labor, "LABOR", 150m, 150m), Comp(c.Mixer, "EQUIPMENT", 10m, 10m) },
        });
        Assert.Equal(HttpStatusCode.BadRequest, raw.Status);
        Assert.True(raw.Error!.Details!.ContainsKey("components[0].adjustReason"));

        var ok = await qs.OkAsync(qs.PutAsync<AnalysisSaveResult>($"/api/boqs/{c.BoqId}/items/{item}/analysis", new
        {
            baseRevision = await RevisionAsync(c), normId = per100.Id, coefMaterial = 1m, coefLabor = 1m, coefEquipment = 1m,
            components = draft.Components.Select(d => Comp(d.ResourceId, d.ComponentType, d.Consumption, d.NormConsumption)).ToArray(),
        }));
        Assert.Equal(700_000m, ok.Analysis.UnitPrice);
        Assert.Equal(200m, ok.Analysis.Components.Single(x => x.ComponentType == "MATERIAL").NormConsumption);

        // tấn vs m3: no conversion known → blocked when proposing and when saving
        var incompatible = await qs.PostAsync<AnalysisDraft>($"/api/boqs/{c.BoqId}/items/{item}/analysis/from-norm", new { normId = perTon.Id });
        Assert.Equal("NORM_UOM_INCOMPATIBLE", incompatible.Error!.Code);
        var saveIncompatible = await qs.PutAsync<AnalysisSaveResult>($"/api/boqs/{c.BoqId}/items/{item}/analysis", new
        {
            baseRevision = await RevisionAsync(c), normId = perTon.Id, coefMaterial = 1m, coefLabor = 1m, coefEquipment = 1m,
            components = new[] { Comp(c.Cement, "MATERIAL", 1_000m, 1_000m) },
        });
        Assert.Equal("NORM_UOM_INCOMPATIBLE", saveIncompatible.Error!.Code);
    }

    // ------------------------------------------------------------------ B3

    [Fact]
    public async Task Norm_consumption_is_read_on_the_server_and_component_types_must_match_the_resource()
    {
        var c = await SetupAsync();
        var qs = c.Qs;
        var norm = await NormAsync(qs, c.NormSet, "m3", (c.Cement, "MATERIAL", 1.02m), (c.Labor, "LABOR", 1.5m));
        await PublishNormSetAsync(qs, c.NormSet);
        await qs.OkAsync(qs.PutAsync<List<BoqPriceSourceDto>>($"/api/boqs/{c.BoqId}/price-sources", new { priceSetIds = new[] { c.Book } }));
        var item = await LineAsync(c);

        // client claims the norm says 1.5 (norm = 1.02): refused without a reason
        var forged = await qs.PutAsync<AnalysisSaveResult>($"/api/boqs/{c.BoqId}/items/{item}/analysis", new
        {
            baseRevision = await RevisionAsync(c), normId = norm.Id, coefMaterial = 1m, coefLabor = 1m, coefEquipment = 1m,
            components = new[] { Comp(c.Cement, "MATERIAL", 1.5m, 1.5m), Comp(c.Labor, "LABOR", 1.5m, 1.5m) },
        });
        Assert.Equal(HttpStatusCode.BadRequest, forged.Status);
        Assert.True(forged.Error!.Details!.ContainsKey("components[0].adjustReason"));

        // a norm component left without a norm consumption is still compared with the norm
        var omitted = await qs.PutAsync<AnalysisSaveResult>($"/api/boqs/{c.BoqId}/items/{item}/analysis", new
        {
            baseRevision = await RevisionAsync(c), normId = norm.Id, coefMaterial = 1m, coefLabor = 1m, coefEquipment = 1m,
            components = new[] { Comp(c.Cement, "MATERIAL", 1.5m, null), Comp(c.Labor, "LABOR", 1.5m, null) },
        });
        Assert.True(omitted.Error!.Details!.ContainsKey("components[0].adjustReason"));

        // a labour resource declared as material
        var wrongType = await qs.PutAsync<AnalysisSaveResult>($"/api/boqs/{c.BoqId}/items/{item}/analysis", new
        {
            baseRevision = await RevisionAsync(c), normId = (long?)null, coefMaterial = 1m, coefLabor = 1m, coefEquipment = 1m,
            components = new[] { Comp(c.Labor, "MATERIAL", 1.5m, null) },
        });
        Assert.Equal(HttpStatusCode.BadRequest, wrongType.Status);
        Assert.True(wrongType.Error!.Details!.ContainsKey("components[0].componentType"));

        // with the reason: saved, the stored norm consumption is the norm's (not the client's)
        var saved = await qs.OkAsync(qs.PutAsync<AnalysisSaveResult>($"/api/boqs/{c.BoqId}/items/{item}/analysis", new
        {
            baseRevision = await RevisionAsync(c), normId = norm.Id, coefMaterial = 1m, coefLabor = 1m, coefEquipment = 1m,
            components = new[] { Comp(c.Cement, "MATERIAL", 1.5m, 1.5m, "Hao hụt thực tế công trường"), Comp(c.Labor, "LABOR", 1.5m, 1.5m) },
        }));
        Assert.Equal(1.02m, saved.Analysis.Components.Single(x => x.ComponentType == "MATERIAL").NormConsumption);
    }

    // ------------------------------------------------------------------ B8

    [Fact]
    public async Task Draft_norm_sets_and_price_sets_out_of_period_or_archived_are_not_used()
    {
        var c = await SetupAsync();
        var qs = c.Qs;
        var norm = await NormAsync(qs, c.NormSet, "m3", (c.Cement, "MATERIAL", 1m));
        var item = await LineAsync(c);

        // a norm of a draft book
        var draftNorm = await qs.PostAsync<AnalysisDraft>($"/api/boqs/{c.BoqId}/items/{item}/analysis/from-norm", new { normId = norm.Id });
        Assert.Equal("NORM_SET_NOT_PUBLISHED", draftNorm.Error!.Code);
        var saveDraftNorm = await qs.PutAsync<AnalysisSaveResult>($"/api/boqs/{c.BoqId}/items/{item}/analysis", new
        {
            baseRevision = await RevisionAsync(c), normId = norm.Id, coefMaterial = 1m, coefLabor = 1m, coefEquipment = 1m,
            components = new[] { new { resourceId = c.Cement, componentType = "MATERIAL", consumption = 1m, priceMode = "MANUAL", unitPrice = 1m, manualReason = "Giá thử nghiệm" } },
        });
        Assert.Equal("NORM_SET_NOT_PUBLISHED", saveDraftNorm.Error!.Code);
        await PublishNormSetAsync(qs, c.NormSet);

        // a book whose period ended before the price date (the estimate file has no prepared date: today) / starts after it
        var expired = await BookAsync(qs, [(c.Cement, 2m)], "2020-01-01", "2020-12-31");
        var future = await BookAsync(qs, [(c.Cement, 3m)], "2099-01-01");
        foreach (var book in new[] { expired, future })
        {
            var refused = await qs.PutAsync<List<BoqPriceSourceDto>>($"/api/boqs/{c.BoqId}/price-sources", new { priceSetIds = new[] { book.Id } });
            Assert.Equal(HttpStatusCode.BadRequest, refused.Status);
            Assert.Contains("hiệu lực", refused.Error!.Message);
        }

        // a book archived after it was applied: no longer read
        await qs.OkAsync(qs.PutAsync<List<BoqPriceSourceDto>>($"/api/boqs/{c.BoqId}/price-sources", new { priceSetIds = new[] { c.Book } }));
        var ok = await qs.OkAsync(qs.PostAsync<AnalysisDraft>($"/api/boqs/{c.BoqId}/items/{item}/analysis/from-norm", new { normId = norm.Id }));
        Assert.Equal(0, ok.MissingPrices);
        var book1 = await qs.OkAsync(qs.GetAsync<PriceSetDto>($"{Lib}/price-sets/{c.Book}"));
        await qs.OkAsync(qs.PostAsync<PriceSetDto>($"{Lib}/price-sets/{c.Book}/archive", new { rowVersion = book1.RowVersion }));
        var after = await qs.OkAsync(qs.PostAsync<AnalysisDraft>($"/api/boqs/{c.BoqId}/items/{item}/analysis/from-norm", new { normId = norm.Id }));
        Assert.Equal(1, after.MissingPrices);
        var save = await qs.PutAsync<AnalysisSaveResult>($"/api/boqs/{c.BoqId}/items/{item}/analysis", new
        {
            baseRevision = await RevisionAsync(c), normId = norm.Id, coefMaterial = 1m, coefLabor = 1m, coefEquipment = 1m,
            components = new[] { Comp(c.Cement, "MATERIAL", 1m, 1m) },
        });
        Assert.Equal(HttpStatusCode.BadRequest, save.Status);
        Assert.True(save.Error!.Details!.ContainsKey("components[0].priceMode"));
    }

    // ------------------------------------------------------------------ B4 + B11

    [Fact]
    public async Task Hand_priced_labour_lines_feed_NC_and_template_estimates_show_overhead_profit_and_vat()
    {
        var c = await SetupAsync();
        var qs = c.Qs;
        await LineAsync(c, "LABOR", 1m, 50_000_000m);
        await LineAsync(c, "WORK", 2m, 1_000_000m);

        var code = TestData.Unique("TH");
        var t = await qs.OkAsync(qs.PostAsync<CalcTemplateDto>("/api/est-calc-templates",
            new { templateCode = code, templateName = "CPC theo nhân công", fromSkeleton = true, defaultRoundDecimals = 0 }));
        t = await qs.OkAsync(qs.PutAsync<CalcTemplateDto>($"/api/est-calc-templates/{t.Id}", new
        {
            templateCode = code, templateName = t.TemplateName, rowVersion = t.RowVersion, defaultRoundDecimals = 0,
            lines = new object[]
            {
                new { lineCode = "TT", lineName = "Chi phí trực tiếp", formula = "VL + NC + M + K" },
                new { lineCode = "C", lineName = "Chi phí chung", formula = "NC * RATE / 100", ratePct = 10m },
                new { lineCode = "TL", lineName = "Thu nhập chịu thuế tính trước", formula = "(TT + C) * RATE / 100", ratePct = 5m },
                new { lineCode = "G", lineName = "Trước thuế", formula = "TT + C + TL" },
                new { lineCode = "GTGT", lineName = "Thuế GTGT", formula = "G * RATE / 100", ratePct = 8m },
                new { lineCode = "GXD", lineName = "Sau thuế", formula = "G + GTGT" },
            },
        }));
        t = await qs.OkAsync(qs.PostAsync<CalcTemplateDto>($"/api/est-calc-templates/{t.Id}/activate", new { rowVersion = t.RowVersion }));

        var preview = await qs.OkAsync(qs.PostAsync<EstimateCalcPreview>($"/api/boqs/{c.BoqId}/calculate/preview",
            new { boqId = c.BoqId, estimateType = "BUDGET", calcTemplateId = t.Id }));
        Assert.Equal((50_000_000m, 2_000_000m), (preview.Inputs["NC"], preview.Inputs["K"]));
        Assert.Equal(5_000_000m, preview.Lines.Single(l => l.LineCode == "C").Amount);

        var e = await qs.OkAsync(qs.PostAsync<EstimateDto>("/api/estimates", new { boqId = c.BoqId, estimateType = "BUDGET", calcTemplateId = t.Id }));
        var lines = await qs.OkAsync(qs.GetAsync<EstimateCostSummary>($"/api/estimates/{e.Id}/cost-lines"));
        decimal L(string code) => lines.Lines.Single(l => l.LineCode == code).Amount;
        Assert.Equal((L("C"), L("TL"), L("GTGT")), (e.OverheadAmount, e.ProfitAmount, e.VatAmount));
        Assert.Equal((10m, 5m, 8m), (e.OverheadPct, e.ProfitPct, e.VatPct));
        Assert.NotEqual(0m, e.VatAmount);
    }
}
