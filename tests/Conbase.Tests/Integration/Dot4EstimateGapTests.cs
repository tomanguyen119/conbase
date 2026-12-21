using System.Net;
using System.Text.Json;
using Conbase.Application.Construction;
using Conbase.Application.Estimates;
using Conbase.Application.Finance;
using Conbase.Application.Projects;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Đợt 4 – D4-01 (khoảng trống C của discovery): dự toán theo số liệu doanh nghiệp khai báo.
/// - G1: tổng mức đầu tư = các khoản của mẫu tổng hợp kinh phí dùng biến đầu vào do doanh nghiệp khai báo (thiết bị, QLDA, tư vấn, khác, chỉ số giá);
///   dự phòng khối lượng theo tỷ lệ nhập, dự phòng trượt giá theo chỉ số giá nhập. Mẫu không có biến tính đúng như trước (hồi quy).
/// - G2: hao hụt vật liệu (%) khai báo trong định mức, áp vào đơn giá và khối lượng tài nguyên ở máy chủ, hiện trong tổng hợp tài nguyên.
/// - G3: giá ca máy / đơn giá nhân công tính từ số liệu doanh nghiệp nhập, ghi vào bộ giá (kỳ hiệu lực của bộ giá), dùng trong phân tích đơn giá.
/// - G5: chi phí chung của bảng tổng hợp kinh phí vào ngân sách theo WBS × CBS (gán WBS hoặc phân bổ theo chi phí trực tiếp).
/// Mọi giá, tỷ lệ, hệ số, mức lương ở đây là số liệu thử nghiệm, không phải giá trị pháp lý.
/// </summary>
[Collection("api")]
public class Dot4EstimateGapTests(ConbaseFactory f)
{
    private const string Lib = "/api/est-library";

    private sealed record Ctx(ApiClient Admin, ApiClient Qs, ProjectDetail Project, long M3);

    private async Task<Ctx> SetupAsync()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var qsUser = await TestData.CreateUserAsync(f, admin, "qs", [("QS", "PROJECT", project.Id)]);
        var qs = await f.LoginAsync(qsUser.UserName, TestData.Password);
        var m3 = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "M3").Id;
        return new Ctx(admin, qs, project, m3);
    }

    private static async Task<long> ResourceAsync(ApiClient qs, string name, string type, string uom, long? fuel = null, decimal? fuelPerShift = null) =>
        (await qs.OkAsync(qs.PostAsync<ResourceDto>($"{Lib}/resources", new
        {
            resourceCode = TestData.Unique("R"), resourceName = name, resourceType = type, uomText = uom, fuelResourceId = fuel, fuelPerShift,
        }))).Id;

    private static async Task<PriceSetDto> PriceSetAsync(ApiClient qs, string sourceType, IEnumerable<(long Resource, decimal Price)> prices,
        string from = "2020-01-01", bool publish = true)
    {
        var set = await qs.OkAsync(qs.PostAsync<PriceSetDto>($"{Lib}/price-sets",
            new { setCode = TestData.Unique("BG"), setName = "Bộ giá thử", sourceType, periodFrom = from }));
        var list = prices.ToList();
        if (list.Count > 0)
            await qs.OkAsync(qs.PostAsync<PriceBatchResult>($"{Lib}/price-sets/{set.Id}/prices/batch",
                new { upserts = list.Select(p => new { resourceId = p.Resource, unitPrice = p.Price }).ToArray() }));
        set = await qs.OkAsync(qs.GetAsync<PriceSetDto>($"{Lib}/price-sets/{set.Id}"));
        if (publish) set = await qs.OkAsync(qs.PostAsync<PriceSetDto>($"{Lib}/price-sets/{set.Id}/publish", new { rowVersion = set.RowVersion }));
        return set;
    }

    private static async Task<(long BoqId, long ItemId)> BoqLineAsync(Ctx c, decimal qty, decimal price)
    {
        var file = await c.Qs.OkAsync(c.Qs.PostAsync<EstimateFileDetail>("/api/estimate-files",
            new { fileName = "Dự toán Đợt 4", fileType = "INTERNAL", projectId = c.Project.Id, currencyCode = "VND" }));
        var boqId = file.Versions.Single().BoqId;
        var sheet = await c.Qs.OkAsync(c.Qs.GetAsync<BoqSheet>($"/api/boqs/{boqId}/sheet"));
        var saved = await c.Qs.OkAsync(c.Qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch", new
        {
            baseRevision = sheet.ContentRevision,
            upserts = new[] { new { key = "w", itemNo = "1", itemType = "WORK", description = "Bê tông móng", uomId = (long?)c.M3, quantity = qty, unitPrice = price, sortOrder = 1 } },
        }));
        return (boqId, saved.Keys["w"]);
    }

    private static async Task<int> RevisionAsync(ApiClient qs, long boqId) => (await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{boqId}/sheet"))).ContentRevision;

    // ================================================================== G1 – tổng mức đầu tư

    private static async Task<CalcTemplateDto> InvestmentTemplateAsync(ApiClient qs)
    {
        var t = await qs.OkAsync(qs.PostAsync<CalcTemplateDto>("/api/est-calc-templates", new
        {
            templateCode = TestData.Unique("TMDT"), templateName = "Tổng mức đầu tư (kiểm thử)", fileType = "INVESTMENT",
            variables = new object[]
            {
                new { variableCode = "GTB", variableName = "Chi phí thiết bị", valueKind = "AMOUNT", isRequired = true },
                new { variableCode = "GQLDA", variableName = "Chi phí quản lý dự án", valueKind = "AMOUNT", isRequired = true },
                new { variableCode = "GTV", variableName = "Chi phí tư vấn đầu tư xây dựng", valueKind = "AMOUNT", isRequired = false },
                new { variableCode = "GK", variableName = "Chi phí khác", valueKind = "AMOUNT", isRequired = false },
                new { variableCode = "IXD", variableName = "Chỉ số giá xây dựng bình quân", valueKind = "INDEX", isRequired = true },
            },
            lines = new object[]
            {
                new { lineCode = "GXD", lineName = "Chi phí xây dựng", formula = "T" },
                new { lineCode = "TB", lineName = "Chi phí thiết bị", formula = "GTB" },
                new { lineCode = "QLDA", lineName = "Chi phí quản lý dự án", formula = "GQLDA" },
                new { lineCode = "TV", lineName = "Chi phí tư vấn", formula = "GTV" },
                new { lineCode = "KHAC", lineName = "Chi phí khác", formula = "GK" },
                new { lineCode = "DP1", lineName = "Dự phòng khối lượng phát sinh", formula = "(GXD + TB + QLDA + TV + KHAC) * RATE / 100" },
                new { lineCode = "DP2", lineName = "Dự phòng trượt giá", formula = "(GXD + TB) * (IXD - 1)" },
                new { lineCode = "TMDT", lineName = "Tổng mức đầu tư", formula = "GXD + TB + QLDA + TV + KHAC + DP1 + DP2", roundDecimals = (int?)0 },
            },
        }));
        return await qs.OkAsync(qs.PostAsync<CalcTemplateDto>($"/api/est-calc-templates/{t.Id}/activate", new { rowVersion = t.RowVersion }));
    }

    [Fact]
    public async Task G1_investment_total_uses_company_declared_inputs_and_contingency_by_entered_rate_and_price_index()
    {
        var c = await SetupAsync();
        var qs = c.Qs;
        var (boqId, _) = await BoqLineAsync(c, 10m, 1_000_000m);
        var t = await InvestmentTemplateAsync(qs);
        var vars = JsonSerializer.SerializeToElement(t, ApiClient.Json).GetProperty("variables");
        Assert.Equal(5, vars.GetArrayLength());

        object Body(Dictionary<string, decimal>? values, decimal? dp1 = 5m) => new
        {
            boqId, estimateType = "BUDGET", calcTemplateId = t.Id,
            rates = dp1 is { } r ? new Dictionary<string, decimal> { ["DP1"] = r } : null, values,
        };
        var values = new Dictionary<string, decimal> { ["GTB"] = 2_000_000m, ["GQLDA"] = 300_000m, ["IXD"] = 1.05m };

        // required inputs: the index and the amounts declared required must be entered – nothing is assumed
        var missing = await qs.PostAsync<EstimateCalcPreview>($"/api/boqs/{boqId}/calculate/preview",
            Body(new Dictionary<string, decimal> { ["GTB"] = 2_000_000m, ["GQLDA"] = 300_000m }));
        Assert.Equal(HttpStatusCode.BadRequest, missing.Status);
        Assert.True(missing.Error!.Details!.ContainsKey("values.IXD"), missing.Body);
        var badIndex = await qs.PostAsync<EstimateCalcPreview>($"/api/boqs/{boqId}/calculate/preview",
            Body(new Dictionary<string, decimal>(values) { ["IXD"] = 0m }));
        Assert.True(badIndex.Error!.Details!.ContainsKey("values.IXD"), badIndex.Body);
        var unknown = await qs.PostAsync<EstimateCalcPreview>($"/api/boqs/{boqId}/calculate/preview",
            Body(new Dictionary<string, decimal>(values) { ["ZZZ"] = 1m }));
        Assert.Equal(HttpStatusCode.BadRequest, unknown.Status);
        // the contingency rate is the company's: no rate in the template and none entered → refused
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.PostAsync<EstimateCalcPreview>($"/api/boqs/{boqId}/calculate/preview", Body(values, null))).Status);

        var preview = await qs.OkAsync(qs.PostAsync<EstimateCalcPreview>($"/api/boqs/{boqId}/calculate/preview", Body(values)));
        decimal P(string code) => preview.Lines.Single(l => l.LineCode == code).Amount;
        Assert.Equal(10_000_000m, P("GXD"));
        Assert.Equal((2_000_000m, 300_000m, 0m, 0m), (P("TB"), P("QLDA"), P("TV"), P("KHAC")));
        Assert.Equal(615_000m, P("DP1"));      // 12 300 000 × 5 %
        Assert.Equal(600_000m, P("DP2"));      // 12 000 000 × (1,05 − 1)
        Assert.Equal(13_515_000m, preview.Total);
        Assert.Equal(1.05m, preview.Inputs["IXD"]);

        var e = await qs.OkAsync(qs.PostAsync<EstimateDto>("/api/estimates", Body(values)));
        Assert.Equal(13_515_000m, e.TotalAmount);
        var summary = await qs.OkAsync(qs.GetAsync<EstimateCostSummary>($"/api/estimates/{e.Id}/cost-lines"));
        Assert.Equal((615_000m, 600_000m), (summary.Lines.Single(l => l.LineCode == "DP1").Amount, summary.Lines.Single(l => l.LineCode == "DP2").Amount));
        Assert.Equal(2_000_000m, summary.Inputs["GTB"]);

        // a new version of the template keeps its declared inputs
        var v2 = await qs.OkAsync(qs.PostAsync<CalcTemplateDto>($"/api/est-calc-templates/{t.Id}/versions", null));
        Assert.Equal(5, JsonSerializer.SerializeToElement(v2, ApiClient.Json).GetProperty("variables").GetArrayLength());
    }

    [Fact]
    public async Task G1_variables_are_checked_when_the_template_is_saved()
    {
        var c = await SetupAsync();
        object Tpl(object variable, string formula = "T + GTB") => new
        {
            templateCode = TestData.Unique("TMDT"), templateName = "Mẫu lỗi", variables = new[] { variable },
            lines = new[] { new { lineCode = "TONG", lineName = "Tổng", formula } },
        };
        // an input name that is a standard input, an index that is not required, a kind that does not exist
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Qs.PostAsync<CalcTemplateDto>("/api/est-calc-templates",
            Tpl(new { variableCode = "VL", variableName = "Trùng", valueKind = "AMOUNT", isRequired = true }, "T"))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Qs.PostAsync<CalcTemplateDto>("/api/est-calc-templates",
            Tpl(new { variableCode = "IXD", variableName = "Chỉ số", valueKind = "INDEX", isRequired = false }, "T * IXD"))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Qs.PostAsync<CalcTemplateDto>("/api/est-calc-templates",
            Tpl(new { variableCode = "GTB", variableName = "Thiết bị", valueKind = "MONEY", isRequired = true }))).Status);
        // a line may not reuse an input's code
        var dup = await c.Qs.PostAsync<CalcTemplateDto>("/api/est-calc-templates", new
        {
            templateCode = TestData.Unique("TMDT"), templateName = "Mẫu lỗi",
            variables = new[] { new { variableCode = "GTB", variableName = "Thiết bị", valueKind = "AMOUNT", isRequired = true } },
            lines = new[] { new { lineCode = "GTB", lineName = "Thiết bị", formula = "T" } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, dup.Status);
        // sample run of the template with the inputs typed
        var ok = await c.Qs.OkAsync(c.Qs.PostAsync<CalcTemplateDto>("/api/est-calc-templates",
            Tpl(new { variableCode = "GTB", variableName = "Thiết bị", valueKind = "AMOUNT", isRequired = true })));
        var test = await c.Qs.OkAsync(c.Qs.PostAsync<CalcTestResult>($"/api/est-calc-templates/{ok.Id}/test",
            new { t = 100m, vl = 0m, nc = 0m, m = 0m, values = new Dictionary<string, decimal> { ["GTB"] = 50m } }));
        Assert.True(test.Ok, test.Error);
        Assert.Equal(150m, test.Total);
    }

    [Fact]
    public async Task G1_regression_template_without_inputs_computes_and_fingerprints_exactly_as_before()
    {
        var c = await SetupAsync();
        var (boqId, _) = await BoqLineAsync(c, 3m, 1_234_567.8912m);
        var templateId = await EstimateCalcKit.TemplateAsync(c.Qs);
        var e = await c.Qs.OkAsync(c.Qs.PostAsync<EstimateDto>("/api/estimates", EstimateCalcKit.Body(templateId, boqId, "BUDGET", 6.5m, 5.5m, 8m)));
        var direct = Math.Round(3m * 1_234_567.8912m, 4);
        Assert.Equal(EstimateService.EstimateTotal(direct, 6.5m, 5.5m, 8m), e.TotalAmount);
        await using var cn = new SqlConnection(f.ConnectionString);
        var row = await cn.QuerySingleAsync<(string CalcInputs, string InputHash, int BoqContentRevision)>(
            "SELECT CalcInputs, InputHash, BoqContentRevision FROM est.Estimate WHERE Id = @id", new { id = e.Id });
        // the fingerprint of an estimate on a template without declared inputs is the one computed before D4-01
        var (json, hash) = CalcTemplateService.Fingerprint(new
        {
            inputs = EstimateCalculator.Inputs(direct, 0.0000m, 0.0000m, 0.0000m),   // VL, NC, M as read from decimal(19,4)
            rates = new Dictionary<string, decimal> { ["C"] = 6.5m, ["TL"] = 5.5m, ["GTGT"] = 8m, ["GXD"] = 8m },
            templateId, TemplateVersion = 1, boqRevision = row.BoqContentRevision,
        });
        Assert.Equal(json, row.CalcInputs);
        Assert.Equal(hash, row.InputHash);
        var report = await c.Qs.OkAsync(c.Qs.GetAsync<EstimateReport>($"/api/estimates/{e.Id}/report"));
        Assert.True(report.SnapshotVerified);
    }

    // ================================================================== G2 – hao hụt vật liệu

    [Fact]
    public async Task G2_material_wastage_declared_in_the_norm_is_applied_to_unit_price_and_resource_quantity_on_the_server()
    {
        var c = await SetupAsync();
        var qs = c.Qs;
        var cement = await ResourceAsync(qs, "Xi măng PCB40", "MATERIAL", "kg");
        var labor = await ResourceAsync(qs, "Nhân công 3,5/7", "LABOR", "công");
        var mixer = await ResourceAsync(qs, "Máy trộn 250l", "EQUIPMENT", "ca");
        var book = await PriceSetAsync(qs, "MARKET_SURVEY", [(cement, 1_000m), (labor, 300_000m), (mixer, 500_000m)]);
        var normSet = await qs.OkAsync(qs.PostAsync<NormSetDto>($"{Lib}/norm-sets",
            new { setCode = TestData.Unique("DM"), setName = "Định mức doanh nghiệp", sourceType = "ENTERPRISE" }));
        object Comp(long r, string type, decimal q, decimal? w) => new { resourceId = r, componentType = type, consumption = q, wastagePct = w };
        // wastage only for materials
        var badNorm = await qs.PostAsync<NormDto>($"{Lib}/norm-sets/{normSet.Id}/norms", new
        {
            normCode = TestData.Unique("AF"), workName = "Bê tông", uomText = "m3",
            components = new[] { Comp(cement, "MATERIAL", 100m, 2m), Comp(labor, "LABOR", 1.5m, 3m) },
        });
        Assert.Equal(HttpStatusCode.BadRequest, badNorm.Status);
        Assert.True(badNorm.Error!.Details!.ContainsKey("components[1].wastagePct"), badNorm.Body);
        var norm = await qs.OkAsync(qs.PostAsync<NormDto>($"{Lib}/norm-sets/{normSet.Id}/norms", new
        {
            normCode = TestData.Unique("AF"), workName = "Bê tông", uomText = "m3",
            components = new[] { Comp(cement, "MATERIAL", 100m, 2m), Comp(labor, "LABOR", 1.5m, null), Comp(mixer, "EQUIPMENT", 0.1m, null) },
        }));
        Assert.Equal(2m, JsonSerializer.SerializeToElement(norm.Components.Single(x => x.ResourceId == cement), ApiClient.Json).GetProperty("wastagePct").GetDecimal());
        var ns = await qs.OkAsync(qs.GetAsync<NormSetDto>($"{Lib}/norm-sets/{normSet.Id}"));
        await qs.OkAsync(qs.PostAsync<NormSetDto>($"{Lib}/norm-sets/{normSet.Id}/publish", new { rowVersion = ns.RowVersion }));

        var (boqId, item) = await BoqLineAsync(c, 10m, 1m);
        await qs.OkAsync(qs.PutAsync<List<BoqPriceSourceDto>>($"/api/boqs/{boqId}/price-sources", new { priceSetIds = new[] { book.Id } }));
        var draft = await qs.OkAsync(qs.PostAsync<JsonElement>($"/api/boqs/{boqId}/items/{item}/analysis/from-norm", new { normId = norm.Id }));
        var draftCement = draft.GetProperty("components").EnumerateArray().Single(x => x.GetProperty("resourceId").GetInt64() == cement);
        Assert.Equal(2m, draftCement.GetProperty("wastagePct").GetDecimal());
        Assert.Equal(602_000m, draft.GetProperty("cost").GetProperty("unitPrice").GetDecimal());   // 100 × 1,02 × 1 000 + 450 000 + 50 000

        object Save(decimal? cementWastage, string? reason) => new
        {
            baseRevision = 0, normId = norm.Id, coefMaterial = 1m, coefLabor = 1m, coefEquipment = 1m,
            components = new object[]
            {
                new { resourceId = cement, componentType = "MATERIAL", consumption = 100m, priceMode = "PRICESET", wastagePct = cementWastage, adjustReason = reason },
                new { resourceId = labor, componentType = "LABOR", consumption = 1.5m, priceMode = "PRICESET" },
                new { resourceId = mixer, componentType = "EQUIPMENT", consumption = 0.1m, priceMode = "PRICESET" },
            },
        };
        async Task<Result> SaveAsync(decimal? w, string? reason)
        {
            var body = JsonSerializer.SerializeToElement(Save(w, reason), ApiClient.Json);
            var dict = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(body.GetRawText())!;
            dict["baseRevision"] = JsonSerializer.SerializeToElement(await RevisionAsync(qs, boqId));
            var r = await qs.PutAsync<AnalysisSaveResult>($"/api/boqs/{boqId}/items/{item}/analysis", dict);
            return new Result(r.Status, r.Data, r.Error);
        }
        // a wastage other than the norm's needs a reason
        var noReason = await SaveAsync(5m, null);
        Assert.Equal(HttpStatusCode.BadRequest, noReason.Status);
        Assert.True(noReason.Error!.Details!.ContainsKey("components[0].adjustReason"));
        // no wastage given: the norm's (read on the server) is used
        var saved = await SaveAsync(null, null);
        Assert.Equal(HttpStatusCode.OK, saved.Status);
        Assert.Equal(602_000m, saved.Data!.Row.UnitPrice);
        Assert.Equal(6_020_000m, saved.Data.TotalAmount);

        var templateId = await EstimateCalcKit.TemplateAsync(qs);
        var e = await qs.OkAsync(qs.PostAsync<EstimateDto>("/api/estimates", EstimateCalcKit.Body(templateId, boqId, "BUDGET", 0m, 0m, 0m)));
        var res = await qs.OkAsync(qs.GetAsync<JsonElement>($"/api/estimates/{e.Id}/resources"));
        var row = res.GetProperty("groups")[0].GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("resourceType").GetString() == "MATERIAL");
        Assert.Equal(1_020m, row.GetProperty("quantity").GetDecimal());            // 10 m3 × 100 kg × 1,02
        Assert.Equal(20m, row.GetProperty("wastageQuantity").GetDecimal());        // of which wastage
        Assert.Equal(1_020_000m, row.GetProperty("amount").GetDecimal());
        var report = await qs.OkAsync(qs.GetAsync<EstimateReport>($"/api/estimates/{e.Id}/report"));
        Assert.True(report.SnapshotVerified);
    }

    private sealed record Result(HttpStatusCode Status, AnalysisSaveResult? Data, ErrorBody? Error);

    [Fact]
    public void G2_regression_no_wastage_gives_the_former_unit_cost()
    {
        var comps = new[] { new ComponentCost("MATERIAL", 1.02m, 1_000m), new ComponentCost("LABOR", 1.5m, 300_000m) };
        Assert.Equal(new UnitCost(1_020m, 450_000m, 0m), EstimateCalculator.UnitCost(comps));
        Assert.Equal(1.02m, EstimateCalculator.Gross(1.02m, null));
        Assert.Equal(1.02m, EstimateCalculator.Gross(1.02m, 0m));
        Assert.Equal(1.0404m, EstimateCalculator.Gross(1.02m, 2m));
    }

    // ================================================================== G3 – giá ca máy / giá nhân công

    [Fact]
    public async Task G3_machine_shift_and_labour_prices_are_computed_from_company_inputs_into_the_price_book_and_used_by_the_analysis()
    {
        var c = await SetupAsync();
        var qs = c.Qs;
        var operatorRes = await ResourceAsync(qs, "Thợ điều khiển máy bậc 4/7", "LABOR", "công");
        var diesel = await ResourceAsync(qs, "Dầu diesel", "FUEL", "lít");
        var excavator = await ResourceAsync(qs, "Máy đào 1,25 m3", "EQUIPMENT", "ca", diesel, 20m);
        var set = await PriceSetAsync(qs, "ENTERPRISE_PLANNED", [(diesel, 20_000m)], "2020-01-01", publish: false);
        var url = $"{Lib}/price-sets/{set.Id}/build-ups";

        var labour = await qs.OkAsync(qs.PutAsync<JsonElement>($"{url}/{operatorRes}", new
        {
            kind = "LABOR", baseWage = 5_000_000m, gradeCoef = 2m, allowancePct = 10m, workingDays = 25m,
        }));
        Assert.Equal(440_000m, labour.GetProperty("unitPrice").GetDecimal());     // 5 000 000 × 2 × 1,1 / 25

        // every input the formula needs is required – nothing is filled in by the system
        var incomplete = await qs.PutAsync<JsonElement>($"{url}/{excavator}", new
        {
            kind = "MACHINE", originalPrice = 500_000_000m, depreciationPct = 12m, repairPct = 5m, otherPct = 4m, fuelAuxCoef = 1.05m,
        });
        Assert.Equal(HttpStatusCode.BadRequest, incomplete.Status);
        Assert.True(incomplete.Error!.Details!.ContainsKey("shiftsPerYear"), incomplete.Body);
        var noFuelCoef = await qs.PutAsync<JsonElement>($"{url}/{excavator}", new
        {
            kind = "MACHINE", originalPrice = 500_000_000m, depreciationPct = 12m, repairPct = 5m, otherPct = 4m, shiftsPerYear = 250m,
        });
        Assert.True(noFuelCoef.Error!.Details!.ContainsKey("fuelAuxCoef"), noFuelCoef.Body);

        var machine = await qs.OkAsync(qs.PutAsync<JsonElement>($"{url}/{excavator}", new
        {
            kind = "MACHINE", originalPrice = 500_000_000m, salvageValue = 50_000_000m, depreciationPct = 12m, repairPct = 5m, otherPct = 4m,
            shiftsPerYear = 250m, fuelAuxCoef = 1.05m, crew = new[] { new { laborResourceId = operatorRes, quantity = 1m } },
        }));
        Assert.Equal((216_000m, 100_000m, 420_000m, 440_000m, 80_000m),
            (machine.GetProperty("depreciationCost").GetDecimal(), machine.GetProperty("repairCost").GetDecimal(), machine.GetProperty("fuelCost").GetDecimal(),
             machine.GetProperty("operatorCost").GetDecimal(), machine.GetProperty("otherCost").GetDecimal()));
        Assert.Equal(1_256_000m, machine.GetProperty("unitPrice").GetDecimal());
        var prices = await qs.OkAsync(qs.GetAsync<PagedResult<ResourcePriceDto>>($"{Lib}/price-sets/{set.Id}/prices?pageSize=100"));
        Assert.Equal((1_256_000m, 440_000m), (prices.Items.Single(p => p.ResourceId == excavator).UnitPrice, prices.Items.Single(p => p.ResourceId == operatorRes).UnitPrice));
        var list = await qs.OkAsync(qs.GetAsync<JsonElement>(url));
        Assert.Equal(2, list.GetArrayLength());

        // the fuel price changes: the shift price is stale – the book is not published until it is recomputed on the server
        await qs.OkAsync(qs.PostAsync<PriceBatchResult>($"{Lib}/price-sets/{set.Id}/prices/batch", new { upserts = new[] { new { resourceId = diesel, unitPrice = 22_000m } } }));
        set = await qs.OkAsync(qs.GetAsync<PriceSetDto>($"{Lib}/price-sets/{set.Id}"));
        var stale = await qs.PostAsync<PriceSetDto>($"{Lib}/price-sets/{set.Id}/publish", new { rowVersion = set.RowVersion });
        Assert.Equal("PRICE_BUILDUP_STALE", stale.Error?.Code);
        var recomputed = await qs.OkAsync(qs.PostAsync<JsonElement>($"{url}/recompute", null));
        Assert.Equal(1_298_000m, recomputed.EnumerateArray().Single(x => x.GetProperty("resourceId").GetInt64() == excavator).GetProperty("unitPrice").GetDecimal());
        set = await qs.OkAsync(qs.GetAsync<PriceSetDto>($"{Lib}/price-sets/{set.Id}"));
        set = await qs.OkAsync(qs.PostAsync<PriceSetDto>($"{Lib}/price-sets/{set.Id}/publish", new { rowVersion = set.RowVersion }));
        // a published book is read-only: so is its build-up
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await qs.PostAsync<JsonElement>($"{url}/recompute", null)).Status);

        // the computed price feeds the unit price analysis through the normal (effective-period) lookup
        var (boqId, _) = await BoqLineAsync(c, 1m, 1m);
        await qs.OkAsync(qs.PutAsync<List<BoqPriceSourceDto>>($"/api/boqs/{boqId}/price-sources", new { priceSetIds = new[] { set.Id } }));
        var found = await qs.OkAsync(qs.PostAsync<List<AnalysisDraftComponent>>($"/api/boqs/{boqId}/resource-prices", new { resourceIds = new[] { excavator, operatorRes } }));
        Assert.Equal((1_298_000m, 440_000m), (found.Single(x => x.ResourceId == excavator).UnitPrice!.Value, found.Single(x => x.ResourceId == operatorRes).UnitPrice!.Value));
    }

    [Fact]
    public async Task G3_build_up_is_refused_on_a_government_book_and_on_a_book_without_effective_date()
    {
        var c = await SetupAsync();
        var labour = await ResourceAsync(c.Qs, "Nhân công 4/7", "LABOR", "công");
        var gov = await PriceSetAsync(c.Qs, "GOV_PUBLISHED", [], publish: false);
        var r = await c.Qs.PutAsync<JsonElement>($"{Lib}/price-sets/{gov.Id}/build-ups/{labour}",
            new { kind = "LABOR", baseWage = 1m, gradeCoef = 1m, workingDays = 26m });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.Status);
        var open = await c.Qs.OkAsync(c.Qs.PostAsync<PriceSetDto>($"{Lib}/price-sets",
            new { setCode = TestData.Unique("BG"), setName = "Không kỳ", sourceType = "ENTERPRISE_PLANNED" }));
        var noPeriod = await c.Qs.PutAsync<JsonElement>($"{Lib}/price-sets/{open.Id}/build-ups/{labour}",
            new { kind = "LABOR", baseWage = 1m, gradeCoef = 1m, workingDays = 26m });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noPeriod.Status);
        Assert.Equal("PRICE_SET_PERIOD_REQUIRED", noPeriod.Error?.Code);
    }

    // ================================================================== G5 – chi phí chung vào ngân sách WBS × CBS

    [Fact]
    public async Task G5_overhead_of_the_estimate_enters_the_budget_on_a_wbs_item_or_allocated_by_direct_cost()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        async Task<WbsItemDto> Wbs(string code, string name) =>
            (await admin.OkAsync(admin.PostAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs", new { parentId = (long?)null, wbsCode = code, wbsName = name, weight = 1m })))
            .Items.Single(i => i.WbsCode == code);
        async Task<CostCodeDto> Code(string name, string element) =>
            await admin.OkAsync(admin.PostAsync<CostCodeDto>("/api/boqs/cost-codes", new { costCode = TestData.Unique("NS"), costName = name, costElement = element }));
        var foundation = await Wbs("01", "Móng");
        var frame = await Wbs("02", "Khung");
        var work = await Code("Công tác", "OTHER");
        var overhead = await Code("Chi phí chung", "OVERHEAD");
        var m3 = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "M3");
        var boq = await admin.OkAsync(admin.PostAsync<BoqDetail>("/api/boqs", new { boqName = "BOQ ngân sách", boqType = "CONTRACT", projectId = project.Id, currencyCode = "VND" }));
        boq = await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{boq.Id}/items", new
        {
            itemNo = "A.1", itemType = "WORK", description = "Móng", uomId = m3.Id, quantity = 100m, unitPrice = 2_000_000m, costCodeId = work.Id, sortOrder = 1,
        }));
        boq = await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{boq.Id}/items", new
        {
            itemNo = "A.2", itemType = "WORK", description = "Khung", uomId = m3.Id, quantity = 20m, unitPrice = 1_200_000m, costCodeId = work.Id, sortOrder = 2,
        }));
        await using (var cn = new SqlConnection(f.ConnectionString))
            await cn.ExecuteAsync("UPDATE est.BoqItem SET WbsItemId = CASE ItemNo WHEN N'A.1' THEN @foundation ELSE @frame END WHERE BoqId = @boq",
                new { foundation = foundation.Id, frame = frame.Id, boq = boq.Id });
        boq = await EstimateReview.ApproveBoqAsync(admin, director, boq.Id);
        var est = await admin.OkAsync(admin.PostAsync<EstimateDto>("/api/estimates", await EstimateCalcKit.BodyAsync(admin, boq.Id, "BUDGET", 5m, 5m, 8m)));
        await EstimateReview.ApproveEstimateAsync(admin, director, est.Id);
        var budget = await accountant.OkAsync(accountant.PostAsync<BudgetDetail>($"/api/projects/{project.Id}/budgets", null));
        var url = $"/api/budgets/{budget.Id}/from-estimate";
        decimal Amount(BudgetDetail b, CostCodeDto code, WbsItemDto? w) => b.Lines.Where(l => l.CostCodeId == code.Id && l.WbsItemId == w?.Id).Sum(l => l.Amount);

        // overhead C = 5 % × 224 000 000 = 11 200 000 on the WBS item chosen
        budget = await accountant.OkAsync(accountant.PostAsync<BudgetDetail>(url, new
        {
            estimateId = est.Id, rowVersion = budget.RowVersion, indirectLines = new[] { new { lineCode = "C", costCodeId = overhead.Id, wbsItemId = (long?)frame.Id } },
        }));
        Assert.Equal((11_200_000m, 0m), (Amount(budget, overhead, frame), Amount(budget, overhead, null)));

        // allocated over the WBS items by their direct cost (200 000 000 / 24 000 000)
        budget = await accountant.OkAsync(accountant.PostAsync<BudgetDetail>(url, new
        {
            estimateId = est.Id, rowVersion = budget.RowVersion, indirectLines = new[] { new { lineCode = "C", costCodeId = overhead.Id, allocation = "DIRECT_COST" } },
        }));
        Assert.Equal((10_000_000m, 1_200_000m, 0m), (Amount(budget, overhead, foundation), Amount(budget, overhead, frame), Amount(budget, overhead, null)));
        Assert.Equal(235_200_000m, budget.TotalAmount);

        // a WBS item of another project is refused; WBS and allocation together are refused
        var otherProject = await Fin.ActiveProjectAsync(f, admin, director);
        var foreign = (await admin.OkAsync(admin.PostAsync<ProjectProgress>($"/api/projects/{otherProject.Id}/wbs", new { parentId = (long?)null, wbsCode = "09", wbsName = "Khác", weight = 1m })))
            .Items.Single(i => i.WbsCode == "09");
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<BudgetDetail>(url, new
        {
            estimateId = est.Id, rowVersion = budget.RowVersion, indirectLines = new[] { new { lineCode = "C", costCodeId = overhead.Id, wbsItemId = (long?)foreign.Id } },
        })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<BudgetDetail>(url, new
        {
            estimateId = est.Id, rowVersion = budget.RowVersion,
            indirectLines = new[] { new { lineCode = "C", costCodeId = overhead.Id, wbsItemId = (long?)frame.Id, allocation = "DIRECT_COST" } },
        })).Status);
    }

    [Fact]
    public void G5_allocation_by_direct_cost_adds_up_to_the_overhead_exactly()
    {
        var parts = Conbase.Application.Finance.BudgetService.AllocateByDirectCost(100m,
            [(1L, 1m), (2L, 1m), (3L, 1m)], 0);
        Assert.Equal(100m, parts.Sum(p => p.Amount));
        Assert.Equal([34m, 33m, 33m], parts.Select(p => p.Amount).ToArray());
    }
}
