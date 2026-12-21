using System.Net;
using Conbase.Application.Estimates;
using Conbase.Application.Projects;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Construction estimation – phase 4 (docs/19 §5.6–§5.7, V077): unit price analysis from a norm priced by the BOQ's price books, adjustments with reasons,
/// the sheet's price lock, repricing with a preview, cost summary templates (no rate of their own), estimates on the compatible template giving the former
/// numbers, legacy estimates, comparison, copy to a new version. Prices and rates here are test values.
/// </summary>
[Collection("api")]
public class EstimateAnalysisTests(ConbaseFactory f)
{
    private const string Lib = "/api/est-library";

    private sealed record Ctx(ApiClient Admin, ApiClient Director, ApiClient Qs, ProjectDetail Project, long M3, long BoqId, long FileId,
        long Cement, long Labor, long Mixer, long BookA, long BookB, long BookDraft, NormDto Norm, long NormSet);

    private static object Row(string key, string itemNo, string type, string desc, long? uomId = null, decimal qty = 0, decimal price = 0, int sort = 0,
        string? parentKey = null) =>
        new { key, itemNo, itemType = type, description = desc, uomId, quantity = qty, unitPrice = price, sortOrder = sort, parentKey };

    private static object Upd(BoqSheetRow r, decimal? qty = null, decimal? price = null) =>
        new
        {
            id = r.Id, itemNo = r.ItemNo, itemType = r.ItemType, description = r.Description, uomId = r.UomId, quantity = qty ?? r.Quantity,
            unitPrice = price ?? r.UnitPrice, sortOrder = r.SortOrder, parentItemId = r.ParentItemId, workCode = r.WorkCode, note = r.Note,
        };

    private static async Task<long> BookAsync(ApiClient qs, string name, IEnumerable<(long Resource, decimal Price)> prices, bool publish = true)
    {
        var set = await qs.OkAsync(qs.PostAsync<PriceSetDto>($"{Lib}/price-sets",
            new { setCode = TestData.Unique("BG"), setName = name, sourceType = "MARKET_SURVEY", periodFrom = "2026-10-01" }));
        await qs.OkAsync(qs.PostAsync<PriceBatchResult>($"{Lib}/price-sets/{set.Id}/prices/batch",
            new { upserts = prices.Select(p => new { resourceId = p.Resource, unitPrice = p.Price }).ToArray() }));
        if (publish)
        {
            set = await qs.OkAsync(qs.GetAsync<PriceSetDto>($"{Lib}/price-sets/{set.Id}"));
            await qs.OkAsync(qs.PostAsync<PriceSetDto>($"{Lib}/price-sets/{set.Id}/publish", new { rowVersion = set.RowVersion }));
        }
        return set.Id;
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
        var bookA = await BookAsync(qs, "Khảo sát giá A", [(cement, 1_650m), (labor, 300_000m), (mixer, 500_000m)]);
        var bookB = await BookAsync(qs, "Khảo sát giá B", [(cement, 1_800m)]);
        var bookDraft = await BookAsync(qs, "Bộ giá nháp", [(cement, 1m)], publish: false);
        var normSet = await qs.OkAsync(qs.PostAsync<NormSetDto>($"{Lib}/norm-sets",
            new { setCode = TestData.Unique("DM"), setName = "Định mức doanh nghiệp", sourceType = "ENTERPRISE" }));
        var norm = await qs.OkAsync(qs.PostAsync<NormDto>($"{Lib}/norm-sets/{normSet.Id}/norms", new
        {
            normCode = "AF.11111", workName = "Bê tông lót móng", uomText = "m3",
            components = new object[]
            {
                new { resourceId = cement, componentType = "MATERIAL", consumption = 200m },
                new { resourceId = labor, componentType = "LABOR", consumption = 1.5m },
                new { resourceId = mixer, componentType = "EQUIPMENT", consumption = 0.1m },
            },
        }));
        // only a norm of a published book is used in an analysis (D1-08, B8); an enterprise book stays editable once published
        var setRv = (await qs.OkAsync(qs.GetAsync<NormSetDto>($"{Lib}/norm-sets/{normSet.Id}"))).RowVersion;
        await qs.OkAsync(qs.PostAsync<NormSetDto>($"{Lib}/norm-sets/{normSet.Id}/publish", new { rowVersion = setRv }));
        var file = await qs.OkAsync(qs.PostAsync<EstimateFileDetail>("/api/estimate-files",
            new { fileName = "Dự toán phân tích đơn giá", fileType = "INTERNAL", projectId = project.Id, currencyCode = "VND" }));
        return new Ctx(admin, director, qs, project, m3, file.Versions.Single().BoqId, file.Id, cement, labor, mixer, bookA, bookB, bookDraft, norm, normSet.Id);
    }

    [Fact]
    public async Task Analysis_from_a_norm_priced_by_price_books_locks_the_sheet_price_and_reprices_with_a_preview()
    {
        var c = await SetupAsync();
        var (qs, boqId) = (c.Qs, c.BoqId);
        var sheet = await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{boqId}/sheet"));
        var saved = await qs.OkAsync(qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch", new
        {
            baseRevision = sheet.ContentRevision,
            upserts = new[]
            {
                Row("s", "1", "SECTION", "Phần móng", sort: 1),
                Row("w1", "1.1", "WORK", "Bê tông lót móng", c.M3, 10m, 1m, 2, "s"),
                Row("w2", "1.2", "WORK", "Đắp đất", c.M3, 4m, 100_000m, 3, "s"),
            },
        }));
        var w1 = saved.Keys["w1"];

        // ---- price books of the BOQ: published only, in priority order
        Assert.Empty(await qs.OkAsync(qs.GetAsync<List<BoqPriceSourceDto>>($"/api/boqs/{boqId}/price-sources")));
        var draftRefused = await qs.PutAsync<List<BoqPriceSourceDto>>($"/api/boqs/{boqId}/price-sources", new { priceSetIds = new[] { c.BookDraft } });
        Assert.Equal(HttpStatusCode.BadRequest, draftRefused.Status);
        Assert.Contains("chưa phát hành", draftRefused.Error!.Message);
        var sources = await qs.OkAsync(qs.PutAsync<List<BoqPriceSourceDto>>($"/api/boqs/{boqId}/price-sources", new { priceSetIds = new[] { c.BookA } }));
        Assert.Equal((c.BookA, 1), (sources.Single().PriceSetId, sources.Single().Priority));

        // ---- analysis proposed from the norm (nothing written)
        var draft = await qs.OkAsync(qs.PostAsync<AnalysisDraft>($"/api/boqs/{boqId}/items/{w1}/analysis/from-norm", new { normId = c.Norm.Id }));
        Assert.Equal((0, false), (draft.MissingPrices, draft.UomDiffers));
        Assert.Equal((330_000m, 450_000m, 50_000m), (draft.Cost.Material, draft.Cost.Labor, draft.Cost.Equipment));
        Assert.Equal("MANUAL", (await qs.OkAsync(qs.GetAsync<AnalysisDto>($"/api/boqs/{boqId}/items/{w1}/analysis"))).PriceSource);

        object Comp(AnalysisDraftComponent d, decimal? consumption = null, string? adjust = null, string mode = "PRICESET", decimal? price = null,
            string? manual = null) =>
            new
            {
                resourceId = d.ResourceId, componentType = d.ComponentType, consumption = consumption ?? d.Consumption, normConsumption = d.NormConsumption,
                priceMode = mode, unitPrice = price, adjustReason = adjust, manualReason = manual,
            };
        var cement = draft.Components.Single(x => x.ComponentType == "MATERIAL");
        var labor = draft.Components.Single(x => x.ComponentType == "LABOR");
        var mixer = draft.Components.Single(x => x.ComponentType == "EQUIPMENT");
        var revision = saved.ContentRevision;
        // a consumption that differs from the norm needs a reason; a typed price needs a reason
        var noReason = await qs.PutAsync<AnalysisSaveResult>($"/api/boqs/{boqId}/items/{w1}/analysis", new
        {
            baseRevision = revision, normId = c.Norm.Id, coefMaterial = 1m, coefLabor = 1m, coefEquipment = 1m,
            components = new[] { Comp(cement, 210m), Comp(labor), Comp(mixer) },
        });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.Status);
        Assert.True(noReason.Error!.Details!.ContainsKey("components[0].adjustReason"));
        var noManualReason = await qs.PutAsync<AnalysisSaveResult>($"/api/boqs/{boqId}/items/{w1}/analysis", new
        {
            baseRevision = revision, normId = c.Norm.Id, coefMaterial = 1m, coefLabor = 1m, coefEquipment = 1m,
            components = new[] { Comp(cement), Comp(labor, mode: "MANUAL", price: 320_000m), Comp(mixer) },
        });
        Assert.True(noManualReason.Error!.Details!.ContainsKey("components[1].manualReason"));
        var stale = await qs.PutAsync<AnalysisSaveResult>($"/api/boqs/{boqId}/items/{w1}/analysis", new
        {
            baseRevision = revision - 1, normId = c.Norm.Id, coefMaterial = 1m, coefLabor = 1m, coefEquipment = 1m, components = new[] { Comp(cement) },
        });
        Assert.Equal(HttpStatusCode.Conflict, stale.Status);

        var result = await qs.OkAsync(qs.PutAsync<AnalysisSaveResult>($"/api/boqs/{boqId}/items/{w1}/analysis", new
        {
            baseRevision = revision, normId = c.Norm.Id, coefMaterial = 1m, coefLabor = 1.1m, coefEquipment = 1m,
            components = new[]
            {
                Comp(cement, 210m, "Hao hụt thực tế công trường cao"), Comp(labor, mode: "MANUAL", price: 320_000m, manual: "Giá nhân công theo hợp đồng khoán"),
                Comp(mixer),
            },
        }));
        // VL = 210 × 1 650 = 346 500 ; NC = 1.5 × 320 000 × 1.1 = 528 000 ; M = 0.1 × 500 000 = 50 000
        var a = result.Analysis;
        Assert.Equal(("ANALYSIS", 346_500m, 528_000m, 50_000m, 924_500m), (a.PriceSource, a.MaterialCost!.Value, a.LaborCost!.Value, a.EquipmentCost!.Value, a.UnitPrice));
        Assert.Equal(("AF.11111", c.Norm.SetCode), (a.NormCode!, a.NormSetCode!));
        Assert.Equal(c.BookA, a.Components.Single(x => x.ComponentType == "MATERIAL").PriceSetId);
        Assert.Equal(("ANALYSIS", 3), (result.Row.PriceSource, result.Row.AnalysisComponents));
        Assert.Equal(9_245_000m + 400_000m, result.TotalAmount);

        // ---- the sheet refuses a typed price on an analysed line, accepts a quantity change
        var row = result.Row;
        var typed = await qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch",
            new { baseRevision = result.ContentRevision, upserts = new[] { Upd(row, price: 1_000_000m) } });
        Assert.Equal(HttpStatusCode.BadRequest, typed.Status);
        Assert.Contains("phân tích", typed.Error!.Message);
        var qty = await qs.OkAsync(qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch",
            new { baseRevision = result.ContentRevision, upserts = new[] { Upd(row, qty: 12m) } }));
        Assert.Equal(12m * 924_500m + 400_000m, qty.TotalAmount);

        // ---- book B first: repricing preview then apply (typed price kept, missing prices keep their price)
        await qs.OkAsync(qs.PutAsync<List<BoqPriceSourceDto>>($"/api/boqs/{boqId}/price-sources", new { priceSetIds = new[] { c.BookB, c.BookA } }));
        var preview = await qs.OkAsync(qs.PostAsync<RepricePreview>($"/api/boqs/{boqId}/reprice/preview", null));
        var pr = Assert.Single(preview.Rows);
        Assert.Equal((924_500m, 924_500m + 210m * 150m, 1, 0), (pr.OldUnitPrice, pr.NewUnitPrice, pr.Changed, pr.Missing));
        Assert.Equal(preview.OldTotal + 12m * 31_500m, preview.NewTotal);
        Assert.Equal(HttpStatusCode.Conflict, (await qs.PostAsync<RepriceResult>($"/api/boqs/{boqId}/reprice",
            new { baseRevision = preview.BaseRevision - 1 })).Status);
        var applied = await qs.OkAsync(qs.PostAsync<RepriceResult>($"/api/boqs/{boqId}/reprice", new { baseRevision = preview.BaseRevision }));
        Assert.Equal((1, 1, 0), (applied.Items, applied.Components, applied.MissingPrices));
        Assert.Equal(preview.NewTotal, applied.TotalAmount);
        a = await qs.OkAsync(qs.GetAsync<AnalysisDto>($"/api/boqs/{boqId}/items/{w1}/analysis"));
        Assert.Equal((1_800m, c.BookB), (a.Components.Single(x => x.ComponentType == "MATERIAL").UnitPrice,
            a.Components.Single(x => x.ComponentType == "MATERIAL").PriceSetId!.Value));
        Assert.Equal(320_000m, a.Components.Single(x => x.ComponentType == "LABOR").UnitPrice);
        // with only book B, the machine price is missing: it keeps its price and is counted
        await qs.OkAsync(qs.PutAsync<List<BoqPriceSourceDto>>($"/api/boqs/{boqId}/price-sources", new { priceSetIds = new[] { c.BookB } }));
        Assert.Equal(1, (await qs.OkAsync(qs.PostAsync<RepricePreview>($"/api/boqs/{boqId}/reprice/preview", null))).MissingPrices);

        // ---- save the analysis as a norm of the enterprise book
        var newNorm = await qs.OkAsync(qs.PostAsync<NormDto>($"/api/boqs/{boqId}/items/{w1}/analysis/save-as-norm",
            new { normSetId = c.NormSet, normCode = "AF.11111.DC" }));
        Assert.Equal((3, 210m), (newNorm.Components.Count, newNorm.Components.Single(x => x.ComponentType == "MATERIAL").Consumption));

        // ---- scope and permission: outside the project 404, a reader cannot write
        var outsider = await f.LoginAsync((await TestData.CreateUserAsync(f, c.Admin, "qs2",
            [("QS", "PROJECT", (await Fin.ActiveProjectAsync(f, c.Admin, c.Director)).Id)])).UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync<AnalysisDto>($"/api/boqs/{boqId}/items/{w1}/analysis")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PostAsync<RepricePreview>($"/api/boqs/{boqId}/reprice/preview", null)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Director.PutAsync<List<BoqPriceSourceDto>>($"/api/boqs/{boqId}/price-sources",
            new { priceSetIds = Array.Empty<long>() })).Status);

        // ---- a resource used in an analysis cannot be deleted; nor can a published book applied to a BOQ change
        Assert.Equal("RESOURCE_IN_USE", (await qs.DeleteAsync<bool>($"{Lib}/resources/{c.Mixer}")).Error!.Code);

        // ---- clearing the analysis: back to a typed price, the price stays
        var cur = await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{boqId}/sheet"));
        var cleared = await qs.OkAsync(qs.PutAsync<AnalysisSaveResult>($"/api/boqs/{boqId}/items/{w1}/analysis", new
        {
            baseRevision = cur.ContentRevision, coefMaterial = 1m, coefLabor = 1m, coefEquipment = 1m, components = Array.Empty<object>(),
        }));
        Assert.Equal(("MANUAL", 0, a.UnitPrice), (cleared.Row.PriceSource, cleared.Row.AnalysisComponents, cleared.Row.UnitPrice));
        Assert.Null(cleared.Analysis.MaterialCost);
    }

    [Fact]
    public async Task Templates_have_no_rate_of_their_own_and_estimates_keep_the_former_numbers()
    {
        var c = await SetupAsync();
        var (qs, boqId) = (c.Qs, c.BoqId);
        var sheet = await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{boqId}/sheet"));
        var saved = await qs.OkAsync(qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch", new
        {
            baseRevision = sheet.ContentRevision,
            upserts = new[] { Row("w1", "1", "WORK", "Bê tông lót", c.M3, 10m, 1m, 1), Row("w2", "2", "WORK", "Đắp đất", c.M3, 3m, 123_456.7891m, 2) },
        }));
        await qs.OkAsync(qs.PutAsync<List<BoqPriceSourceDto>>($"/api/boqs/{boqId}/price-sources", new { priceSetIds = new[] { c.BookA } }));
        var draft = await qs.OkAsync(qs.PostAsync<AnalysisDraft>($"/api/boqs/{boqId}/items/{saved.Keys["w1"]}/analysis/from-norm", new { normId = c.Norm.Id }));
        var result = await qs.OkAsync(qs.PutAsync<AnalysisSaveResult>($"/api/boqs/{boqId}/items/{saved.Keys["w1"]}/analysis", new
        {
            baseRevision = saved.ContentRevision, normId = c.Norm.Id, coefMaterial = 1m, coefLabor = 1m, coefEquipment = 1m,
            components = draft.Components.Select(d => new
            {
                resourceId = d.ResourceId, componentType = d.ComponentType, consumption = d.Consumption, normConsumption = d.NormConsumption, priceMode = "PRICESET",
            }),
        }));
        var direct = result.TotalAmount;                       // 10 × 830 000 + 3 × 123 456.7891
        Assert.Equal(8_300_000m + 370_370.3673m, direct);

        // ---- Q5 (Đợt 2): no template given (the former formula with the client's %) is refused; a company template with the same formulas gives
        // the former total, cost lines stored, preview shows before → after
        var compatBody = new { boqId, estimateType = "BUDGET", overheadPct = 6.5m, profitPct = 5.5m, vatPct = 8m };
        Assert.Equal("ESTIMATE_CALC_TEMPLATE_REQUIRED", (await qs.PostAsync<EstimateCalcPreview>($"/api/boqs/{boqId}/calculate/preview", compatBody)).Error?.Code);
        Assert.Equal("ESTIMATE_CALC_TEMPLATE_REQUIRED", (await qs.PostAsync<EstimateDto>("/api/estimates", compatBody)).Error?.Code);
        var body = await EstimateCalcKit.BodyAsync(qs, boqId, "BUDGET", 6.5m, 5.5m, 8m);
        var preview = await qs.OkAsync(qs.PostAsync<EstimateCalcPreview>($"/api/boqs/{boqId}/calculate/preview", body));
        Assert.False(preview.IsCompat);
        Assert.Null(preview.PreviousEstimateId);
        Assert.Equal((8_300_000m, 330_000m * 10, 450_000m * 10, 50_000m * 10), (preview.Inputs["VL"] + preview.Inputs["NC"] + preview.Inputs["M"],
            preview.Inputs["VL"], preview.Inputs["NC"], preview.Inputs["M"]));
        Assert.Equal(370_370.3673m, preview.Inputs["K"]);
        var expected = EstimateService.EstimateTotal(direct, 6.5m, 5.5m, 8m);
        Assert.Equal(expected, preview.Total);
        var e1 = await qs.OkAsync(qs.PostAsync<EstimateDto>("/api/estimates", body));
        Assert.Equal((expected, "Tổng hợp kinh phí (kiểm thử)", false), (e1.TotalAmount, e1.CalcTemplateName!, e1.CalcTemplateIsCompat));
        var lines1 = await qs.OkAsync(qs.GetAsync<EstimateCostSummary>($"/api/estimates/{e1.Id}/cost-lines"));
        Assert.False(lines1.IsLegacy);
        Assert.Equal(new[] { "TT", "C", "TL", "G", "GTGT", "GXD" }, lines1.Lines.Select(l => l.LineCode));
        Assert.Equal(expected, lines1.Lines[^1].Amount);
        Assert.Equal(e1.OverheadAmount, Math.Round(lines1.Lines.Single(l => l.LineCode == "C").Amount, 4));

        // ---- an estimate made before V077 (no template, no lines) is explained by recalculation with the same numbers
        await using (var db = new SqlConnection(f.ConnectionString))
        {
            await db.ExecuteAsync("""
                DELETE FROM est.EstimateCostLine WHERE EstimateId = @id;
                UPDATE est.Estimate SET CalcTemplateId = NULL, CalcInputs = NULL, InputHash = NULL, OverheadPct = 6.5, ProfitPct = 5.5, VatPct = 8 WHERE Id = @id;
                """, new { id = e1.Id }); // the % an estimate of the former formula kept
        }
        var legacy = await qs.OkAsync(qs.GetAsync<EstimateCostSummary>($"/api/estimates/{e1.Id}/cost-lines"));
        Assert.True(legacy.IsLegacy);
        Assert.Equal(e1.TotalAmount, legacy.Lines[^1].Amount);
        Assert.Equal(e1.TotalAmount, legacy.Total);

        // ---- a template: skeleton without rates; activating is allowed, calculating without rates is refused (no rate is assumed)
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Director.PostAsync<CalcTemplateDto>("/api/est-calc-templates",
            new { templateCode = "X", templateName = "x", fromSkeleton = true })).Status);
        var code = TestData.Unique("TH");
        var t = await qs.OkAsync(qs.PostAsync<CalcTemplateDto>("/api/est-calc-templates",
            new { templateCode = code, templateName = "Tổng hợp chi phí xây dựng", fromSkeleton = true, defaultRoundDecimals = 0 }));
        Assert.Equal(("DRAFT", 6, true), (t.Status, t.Lines.Count, t.Editable));
        Assert.All(t.Lines, l => Assert.Null(l.RatePct));
        var badFormula = await qs.PutAsync<CalcTemplateDto>($"/api/est-calc-templates/{t.Id}", new
        {
            templateCode = code, templateName = t.TemplateName, rowVersion = t.RowVersion,
            lines = new[] { new { lineCode = "A", lineName = "x", formula = "B + T" }, new { lineCode = "B", lineName = "y", formula = "T" } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, badFormula.Status);
        Assert.Contains("chưa được tính", badFormula.Error!.Message);
        var test = await qs.OkAsync(qs.PostAsync<CalcTestResult>($"/api/est-calc-templates/{t.Id}/test", new { t = 100m, vl = 10m, nc = 20m, m = 30m }));
        Assert.False(test.Ok);
        Assert.Contains("chưa có tỷ lệ", test.Error);
        t = await qs.OkAsync(qs.PostAsync<CalcTemplateDto>($"/api/est-calc-templates/{t.Id}/activate", new { rowVersion = t.RowVersion }));
        Assert.Equal(("ACTIVE", false), (t.Status, t.Editable));
        var noRates = await qs.PostAsync<EstimateDto>("/api/estimates", new { boqId, estimateType = "BUDGET", calcTemplateId = t.Id });
        Assert.Equal(HttpStatusCode.BadRequest, noRates.Status);
        Assert.True(noRates.Error!.Details!.ContainsKey("rates.C"));
        var rates = new Dictionary<string, decimal> { ["C"] = 6.5m, ["TL"] = 5.5m, ["GTGT"] = 8m };
        var preview2 = await qs.OkAsync(qs.PostAsync<EstimateCalcPreview>($"/api/boqs/{boqId}/calculate/preview",
            new { boqId, estimateType = "BUDGET", calcTemplateId = t.Id, rates }));
        Assert.Equal(e1.Id, preview2.PreviousEstimateId);
        Assert.Equal(Math.Round(direct, 0, MidpointRounding.AwayFromZero), preview2.Lines.Single(l => l.LineCode == "TT").Amount);
        Assert.NotNull(preview2.Lines.Single(l => l.LineCode == "G").Before);
        var e2 = await qs.OkAsync(qs.PostAsync<EstimateDto>("/api/estimates", new { boqId, estimateType = "BUDGET", calcTemplateId = t.Id, rates }));
        Assert.Equal((t.Id, false), (e2.CalcTemplateId!.Value, e2.CalcTemplateIsCompat));
        var lines2 = await qs.OkAsync(qs.GetAsync<EstimateCostSummary>($"/api/estimates/{e2.Id}/cost-lines"));
        // D1-08 (B11): overhead / VAT of a template estimate come from its cost lines, not 0
        Assert.Equal((6.5m, lines2.Lines.Single(l => l.LineCode == "C").Amount, lines2.Lines.Single(l => l.LineCode == "GTGT").Amount),
            (e2.OverheadPct, e2.OverheadAmount, e2.VatAmount));
        Assert.Equal(e2.TotalAmount, lines2.Lines[^1].Amount);
        Assert.Equal(Math.Round(lines2.Lines.Single(l => l.LineCode == "G").Amount * 0.08m, 0, MidpointRounding.AwayFromZero),
            lines2.Lines.Single(l => l.LineCode == "GTGT").Amount);
        Assert.Equal(8m, lines2.Lines.Single(l => l.LineCode == "GTGT").RatePct);

        // ---- compare two estimates line by line
        var cmp = await qs.OkAsync(qs.GetAsync<EstimateCompareResult>($"/api/estimates/{e1.Id}/compare/{e2.Id}"));
        Assert.Equal(e2.TotalAmount - e1.TotalAmount, cmp.DeltaTotal);
        Assert.Contains(cmp.Lines, l => l.LineCode == "GTGT" && l.AmountA is not null && l.AmountB is not null);

        // ---- an active template is read-only: a new version is made; a used template cannot be deleted
        Assert.Equal("TEMPLATE_READ_ONLY", (await qs.PutAsync<CalcTemplateDto>($"/api/est-calc-templates/{t.Id}",
            new { templateCode = code, templateName = "x", rowVersion = t.RowVersion, lines = new[] { new { lineCode = "A", lineName = "x", formula = "T" } } })).Error!.Code);
        Assert.Equal("TEMPLATE_READ_ONLY", (await qs.DeleteAsync<bool>($"/api/est-calc-templates/{t.Id}?rowVersion={Uri.EscapeDataString(t.RowVersion)}")).Error!.Code);
        var v2 = await qs.OkAsync(qs.PostAsync<CalcTemplateDto>($"/api/est-calc-templates/{t.Id}/versions", null));
        Assert.Equal((2, "DRAFT", t.Id), (v2.VersionNo, v2.Status, v2.PreviousVersionId!.Value));
        Assert.Equal("TEMPLATE_HAS_NEWER", (await qs.PostAsync<CalcTemplateDto>($"/api/est-calc-templates/{t.Id}/versions", null)).Error!.Code);
        var list = await qs.OkAsync(qs.GetAsync<PagedResult<CalcTemplateListItem>>($"/api/est-calc-templates?search={code}"));
        Assert.Equal(2, Assert.Single(list.Items).VersionNo);
        await qs.OkAsync(qs.DeleteAsync<bool>($"/api/est-calc-templates/{v2.Id}?rowVersion={Uri.EscapeDataString(v2.RowVersion)}"));
        Assert.Equal(1, (await qs.OkAsync(qs.GetAsync<CalcTemplateDto>($"/api/est-calc-templates/{t.Id}"))).UsedBy);
        // the system's compatible template (kept for estimates made before Q5; no longer created by a new calculation) is read-only
        var compat = (await qs.OkAsync(qs.GetAsync<PagedResult<CalcTemplateListItem>>("/api/est-calc-templates?pageSize=200"))).Items.FirstOrDefault(x => x.IsCompat);
        if (compat is not null)
            Assert.Equal("TEMPLATE_SYSTEM", (await qs.PostAsync<CalcTemplateDto>($"/api/est-calc-templates/{compat.Id}/versions", null)).Error!.Code);

        // ---- a new version copies the analysis, its coefficients and the price books
        await EstimateReview.ApproveVersionAsync(qs, c.Director, boqId);
        var next = await qs.OkAsync(qs.PostAsync<BoqDetail>($"/api/boqs/{boqId}/versions", new { revisionNote = "v2" }));
        Assert.Equal(direct, next.TotalAmount);
        var copied = next.Items.Single(i => i.ItemNo == "1");
        var copiedAnalysis = await qs.OkAsync(qs.GetAsync<AnalysisDto>($"/api/boqs/{next.Id}/items/{copied.Id}/analysis"));
        Assert.Equal(("ANALYSIS", 3, 830_000m, true), (copiedAnalysis.PriceSource, copiedAnalysis.Components.Count, copiedAnalysis.UnitPrice, copiedAnalysis.Editable));
        Assert.Equal(c.BookA, (await qs.OkAsync(qs.GetAsync<List<BoqPriceSourceDto>>($"/api/boqs/{next.Id}/price-sources"))).Single().PriceSetId);
        // an approved version is read-only
        Assert.False((await qs.OkAsync(qs.GetAsync<AnalysisDto>($"/api/boqs/{boqId}/items/{saved.Keys["w1"]}/analysis"))).Editable);
        // an analysed line of a draft can be deleted with the sheet (its components go with it)
        var nextSheet = await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{next.Id}/sheet"));
        var del = await qs.OkAsync(qs.PostAsync<BoqBatchResult>($"/api/boqs/{next.Id}/items/batch",
            new { baseRevision = nextSheet.ContentRevision, deletes = new[] { copied.Id } }));
        Assert.Equal(370_370.3673m, del.TotalAmount);
    }
}
