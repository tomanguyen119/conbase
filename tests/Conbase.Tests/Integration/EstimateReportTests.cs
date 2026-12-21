using System.Net;
using System.Security.Cryptography;
using ClosedXML.Excel;
using Conbase.Application.Estimates;
using Conbase.Application.Materials;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Construction estimation – phase 5 (docs/19 §5.8, §5.10, V078): the snapshot written with an estimate (direct cost lines that add up to the BOQ to the
/// last digit, resources), the resource summary (by type, by section, unit conversion to the material's base unit, fuel from machine shifts, reconciliation
/// with the unit price analysis), reports read from the snapshot only, Excel / PDF made on the server with the snapshot hash, logged with the file SHA-256,
/// refused when the snapshot was altered. Prices here are test values.
/// </summary>
[Collection("api")]
public class EstimateReportTests(ConbaseFactory f)
{
    private const string Lib = "/api/est-library";

    private static object Row(string key, string itemNo, string type, string desc, long? uomId = null, decimal qty = 0, decimal price = 0, int sort = 0,
        string? parentKey = null) =>
        new { key, itemNo, itemType = type, description = desc, uomId, quantity = qty, unitPrice = price, sortOrder = sort, parentKey };

    private sealed record Setup(ApiClient Admin, ApiClient Qs, long ProjectId, long BoqId, long CementMaterial, string Res, EstimateDto Estimate);

    private async Task<Setup> SetupAsync()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var qsUser = await TestData.CreateUserAsync(f, admin, "qs", [("QS", "PROJECT", project.Id)]);
        var qs = await f.LoginAsync(qsUser.UserName, TestData.Password);
        var cat = await Commercial.CatalogAsync(admin);
        var m3 = cat.Uoms.Single(u => u.UomCode == "M3").Id;
        var bao = cat.Uoms.Single(u => u.UomCode == "BAO").Id;
        var cement = await Commercial.ActiveMaterialAsync(admin, "Xi măng PCB40", "KG");
        await admin.OkAsync(admin.PostAsync<UomConversionDto>("/api/materials/uom-conversions",
            new { materialId = cement.Id, fromUomId = bao, toUomId = cement.BaseUomId, factor = 50m }));

        var res = TestData.Unique("R");
        async Task<long> Resource(string suffix, string name, string type, string uom, long? materialId = null, long? fuel = null, decimal? perShift = null) =>
            (await qs.OkAsync(qs.PostAsync<ResourceDto>($"{Lib}/resources", new
            {
                resourceCode = res + suffix, resourceName = name, resourceType = type, uomText = uom, materialId, fuelResourceId = fuel, fuelPerShift = perShift,
            }))).Id;
        var cementR = await Resource("V", "Xi măng PCB40", "MATERIAL", "bao", cement.Id);
        var nails = await Resource("P", "Đinh các loại", "SUPPLY", "kg");
        var labor = await Resource("N", "Nhân công 3,5/7", "LABOR", "công");
        var diesel = await Resource("F", "Dầu diesel", "FUEL", "lít");
        var mixer = await Resource("M", "Máy trộn 250l", "EQUIPMENT", "ca", fuel: diesel, perShift: 8.5m);
        var book = await qs.OkAsync(qs.PostAsync<PriceSetDto>($"{Lib}/price-sets",
            new { setCode = TestData.Unique("BG"), setName = "Khảo sát giá", sourceType = "MARKET_SURVEY", periodFrom = "2026-10-01" }));
        await qs.OkAsync(qs.PostAsync<PriceBatchResult>($"{Lib}/price-sets/{book.Id}/prices/batch", new
        {
            upserts = new object[]
            {
                new { resourceId = cementR, unitPrice = 82_500m }, new { resourceId = nails, unitPrice = 25_000m },
                new { resourceId = labor, unitPrice = 300_000m }, new { resourceId = mixer, unitPrice = 500_000m },
            },
        }));
        book = await qs.OkAsync(qs.GetAsync<PriceSetDto>($"{Lib}/price-sets/{book.Id}"));
        await qs.OkAsync(qs.PostAsync<PriceSetDto>($"{Lib}/price-sets/{book.Id}/publish", new { rowVersion = book.RowVersion }));
        var normSet = await qs.OkAsync(qs.PostAsync<NormSetDto>($"{Lib}/norm-sets",
            new { setCode = TestData.Unique("DM"), setName = "Định mức doanh nghiệp", sourceType = "ENTERPRISE" }));
        var norm = await qs.OkAsync(qs.PostAsync<NormDto>($"{Lib}/norm-sets/{normSet.Id}/norms", new
        {
            normCode = "AF.11111", workName = "Bê tông lót móng", uomText = "m3",
            components = new object[]
            {
                new { resourceId = cementR, componentType = "MATERIAL", consumption = 4m },
                new { resourceId = nails, componentType = "MATERIAL", consumption = 0.2m },
                new { resourceId = labor, componentType = "LABOR", consumption = 1.5m },
                new { resourceId = mixer, componentType = "EQUIPMENT", consumption = 0.1m },
            },
        }));
        var setRv = (await qs.OkAsync(qs.GetAsync<NormSetDto>($"{Lib}/norm-sets/{normSet.Id}"))).RowVersion;   // only a published book is used (D1-08)
        await qs.OkAsync(qs.PostAsync<NormSetDto>($"{Lib}/norm-sets/{normSet.Id}/publish", new { rowVersion = setRv }));
        var file = await qs.OkAsync(qs.PostAsync<EstimateFileDetail>("/api/estimate-files",
            new { fileName = "Dự toán tổng hợp tài nguyên", fileType = "INTERNAL", projectId = project.Id, currencyCode = "VND" }));
        var boqId = file.Versions.Single().BoqId;
        await qs.OkAsync(qs.PutAsync<List<BoqPriceSourceDto>>($"/api/boqs/{boqId}/price-sources", new { priceSetIds = new[] { book.Id } }));
        var sheet = await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{boqId}/sheet"));
        var saved = await qs.OkAsync(qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch", new
        {
            baseRevision = sheet.ContentRevision,
            upserts = new[]
            {
                Row("s1", "1", "SECTION", "Phần móng", sort: 1),
                Row("w1", "1.1", "WORK", "Bê tông lót móng", m3, 10.123m, 1m, 2, "s1"),
                Row("w2", "1.2", "WORK", "Đắp đất", m3, 4m, 100_000m, 3, "s1"),
                Row("s2", "2", "SECTION", "Phần thân", sort: 4),
                Row("w3", "2.1", "WORK", "Bê tông lót sàn", m3, 3m, 1m, 5, "s2"),
            },
        }));
        var revision = saved.ContentRevision;
        foreach (var (key, coefLabor) in new[] { ("w1", 1.1m), ("w3", 1m) })
        {
            var item = saved.Keys[key];
            var draft = await qs.OkAsync(qs.PostAsync<AnalysisDraft>($"/api/boqs/{boqId}/items/{item}/analysis/from-norm", new { normId = norm.Id }));
            var result = await qs.OkAsync(qs.PutAsync<AnalysisSaveResult>($"/api/boqs/{boqId}/items/{item}/analysis", new
            {
                baseRevision = revision, normId = norm.Id, coefMaterial = 1m, coefLabor, coefEquipment = 1m,
                components = draft.Components.Select(d => new
                {
                    resourceId = d.ResourceId, componentType = d.ComponentType, consumption = d.Consumption, normConsumption = d.NormConsumption,
                    priceMode = "PRICESET",
                }).ToArray(),
            }));
            revision = result.ContentRevision;
        }
        var estimate = await qs.OkAsync(qs.PostAsync<EstimateDto>("/api/estimates",
            new { boqId, estimateType = "BUDGET", overheadPct = 6.5m, profitPct = 5.5m, vatPct = 8m }));
        return new Setup(admin, qs, project.Id, boqId, cement.Id, res, estimate);
    }

    [Fact]
    public async Task The_estimate_keeps_a_snapshot_whose_direct_cost_lines_add_up_to_the_boq_and_whose_resources_are_summarised()
    {
        var s = await SetupAsync();
        var (qs, e) = (s.Qs, s.Estimate);
        // unit price: VL = 4 × 82 500 + 0.2 × 25 000 = 335 000 ; NC = 1.5 × 300 000 = 450 000 (× 1.1 on 1.1 = 495 000) ; M = 0.1 × 500 000 = 50 000
        var expectedDirect = Math.Round(10.123m * (335_000m + 495_000m + 50_000m), 4) + 400_000m + 3m * 835_000m;
        Assert.Equal(expectedDirect, e.DirectCost);

        await using (var db = new SqlConnection(f.ConnectionString))
        {
            var sum = await db.ExecuteScalarAsync<decimal>("SELECT SUM(Amount) FROM est.EstimateLine WHERE EstimateId = @id", new { id = e.Id });
            Assert.Equal(e.DirectCost, sum);
            var hash = await db.ExecuteScalarAsync<string>("SELECT SnapshotHash FROM est.Estimate WHERE Id = @id", new { id = e.Id });
            Assert.Matches("^[0-9a-f]{64}$", hash);
            // per analysed line: one line per element; the hand-priced line: one line
            var elements = (await db.QueryAsync<(string, int)>(
                "SELECT ItemNo, COUNT(*) FROM est.EstimateLine WHERE EstimateId = @id GROUP BY ItemNo ORDER BY ItemNo", new { id = e.Id })).ToList();
            Assert.Equal(new[] { ("1.1", 3), ("1.2", 1), ("2.1", 3) }, elements);
        }

        // ---- report: from the snapshot, by section, verified
        var report = await qs.OkAsync(qs.GetAsync<EstimateReport>($"/api/estimates/{e.Id}/report"));
        Assert.True(report.HasSnapshot);
        Assert.True(report.SnapshotVerified);
        Assert.Equal(e.DirectCost, report.DirectTotal);
        Assert.Equal(e.TotalAmount, report.CostTotal);
        Assert.Equal(new[] { "Phần móng", "Phần thân" }, report.Sections.Select(x => x.SectionName));
        Assert.Equal(new[] { "1.1", "1.2" }, report.Sections[0].Rows.Select(r => r.ItemNo));
        var r11 = report.Sections[0].Rows[0];
        Assert.Equal((335_000m, 495_000m, 50_000m, 880_000m), (r11.Material, r11.Labor, r11.Equipment, r11.UnitPrice));
        Assert.Equal(report.Sections.Sum(x => x.Amount), e.DirectCost);
        Assert.Equal(e.DirectCost, report.Elements.Sum(x => x.Amount));

        // ---- resources of the whole estimate, converted to the material's base unit
        var all = await qs.OkAsync(qs.GetAsync<ResourceSummary>($"/api/estimates/{e.Id}/resources?uom=base"));
        var rows = all.Groups.Single().Rows;
        var cement = rows.Single(r => r.ResourceCode == s.Res + "V");
        Assert.Equal(("MATERIAL", 13.123m * 4m, 82_500m, "KG"), (cement.ResourceType, cement.Quantity, cement.UnitPrice!.Value, cement.BaseUomCode!));
        Assert.Equal(13.123m * 4m * 50m, cement.BaseQuantity);
        Assert.Equal(Math.Round(10.123m * 4m * 82_500m, 4) + 3m * 4m * 82_500m, cement.Amount);
        Assert.Equal("SUPPLY", rows.Single(r => r.ResourceCode == s.Res + "P").ResourceType);
        // fuel from machine shifts: (10.123 + 3) × 0.1 ca × 8.5 l/ca, no amount (already in the shift price)
        var fuel = rows.Single(r => r.Derived);
        Assert.Equal(("FUEL", s.Res + "F", 13.123m * 0.1m * 8.5m, 0m), (fuel.ResourceType, fuel.ResourceCode, fuel.Quantity, fuel.Amount));
        Assert.Equal(new[] { "MATERIAL", "LABOR", "EQUIPMENT", "FUEL", "SUPPLY" },
            rows.Select(r => r.ResourceType).Distinct().ToArray());

        // ---- reconciliation with the unit price analysis: material and machine exact, labour differs by the 1.1 coefficient
        var recon = all.Reconciliation.ToDictionary(x => x.ComponentType);
        Assert.Equal(0m, recon["MATERIAL"].Difference);
        Assert.Equal(0m, recon["EQUIPMENT"].Difference);
        Assert.Equal(Math.Round(10.123m * 495_000m, 4) - Math.Round(10.123m * 1.5m * 300_000m, 4), recon["LABOR"].Difference);
        Assert.Equal(400_000m, all.ManualLinesAmount);
        Assert.Equal(e.DirectCost, recon.Values.Sum(x => x.AnalysisAmount) + all.ManualLinesAmount);

        // ---- by section, one type
        var bySection = await qs.OkAsync(qs.GetAsync<ResourceSummary>($"/api/estimates/{e.Id}/resources?groupBy=section&type=LABOR"));
        Assert.Equal(new[] { "Phần móng", "Phần thân" }, bySection.Groups.Select(g => g.SectionName));
        Assert.Equal(new[] { 10.123m * 1.5m, 3m * 1.5m }, bySection.Groups.Select(g => g.Rows.Single().Quantity));
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.GetAsync<ResourceSummary>($"/api/estimates/{e.Id}/resources?type=XYZ")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.GetAsync<ResourceSummary>($"/api/estimates/{e.Id}/resources?groupBy=wbs")).Status);

        // ---- the BOQ stays editable: deleting a line after the estimate is allowed, the estimate keeps its numbers (and becomes stale)
        var sheet = await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{s.BoqId}/sheet"));
        var w2 = sheet.Rows.Single(r => r.ItemNo == "1.2");
        await qs.OkAsync(qs.PostAsync<BoqBatchResult>($"/api/boqs/{s.BoqId}/items/batch",
            new { baseRevision = sheet.ContentRevision, deletes = new[] { w2.Id } }));
        var after = await qs.OkAsync(qs.GetAsync<EstimateReport>($"/api/estimates/{e.Id}/report"));
        Assert.True(after.Head.IsStale);
        Assert.Equal(report.DirectTotal, after.DirectTotal);
        Assert.Equal(new[] { "1.1", "1.2" }, after.Sections[0].Rows.Select(r => r.ItemNo));
        Assert.True(after.SnapshotVerified);

        // ---- Report Studio view
        await using (var db = new SqlConnection(f.ConnectionString))
        {
            var viewSum = await db.ExecuteScalarAsync<decimal>("SELECT SUM(Amount) FROM rpt.vw_EstimateResource WHERE EstimateNo = @no", new { no = e.EstimateNo });
            Assert.Equal(rows.Where(r => !r.Derived).Sum(r => r.Amount), viewSum);
            Assert.Equal(e.TotalAmount, await db.ExecuteScalarAsync<decimal>(
                "SELECT Amount FROM rpt.vw_EstimateCost WHERE EstimateNo = @no AND IsTotal = 1", new { no = e.EstimateNo }));
        }
    }

    [Fact]
    public async Task Exports_are_made_on_the_server_from_the_snapshot_logged_with_their_checksum_and_refused_when_the_snapshot_was_altered()
    {
        var s = await SetupAsync();
        var (qs, e) = (s.Qs, s.Estimate);
        string hash;
        await using (var db = new SqlConnection(f.ConnectionString))
            hash = await db.ExecuteScalarAsync<string>("SELECT SnapshotHash FROM est.Estimate WHERE Id = @id", new { id = e.Id }) ?? "";

        var xlsx = await qs.Http.GetAsync($"/api/estimates/{e.Id}/export?format=xlsx&report=FULL");
        Assert.Equal(HttpStatusCode.OK, xlsx.StatusCode);
        var xbytes = await xlsx.Content.ReadAsByteArrayAsync();
        var sha = Convert.ToHexString(SHA256.HashData(xbytes)).ToLowerInvariant();
        Assert.Equal(sha, xlsx.Headers.GetValues("X-Content-SHA256").Single());
        Assert.Contains(f.Exports.For("ESTIMATE", e.Id), x => x.Request is { DocumentType: "ESTIMATE_REPORT", Format: "XLSX" } && x.Produced); // docs/27
        using (var wb = new XLWorkbook(new MemoryStream(xbytes)))
        {
            var text = string.Join("\n", wb.Worksheets.First().CellsUsed().Select(c => c.GetString()));
            Assert.Contains(e.EstimateNo, text);
            Assert.Contains(hash, text);
            Assert.Contains("Bảng tổng hợp kinh phí", text);
            Assert.Contains("Bảng dự toán chi tiết", text);
            Assert.Contains("Bảng tổng hợp vật liệu", text);
            Assert.Contains("Bảng tổng hợp nhiên liệu", text);
            Assert.Contains("PHẦN MÓNG", text);
        }

        var pdf = await qs.Http.GetAsync($"/api/estimates/{e.Id}/export?format=pdf&report=SUMMARY");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType!.MediaType);
        var pbytes = await pdf.Content.ReadAsByteArrayAsync();
        using (var doc = UglyToad.PdfPig.PdfDocument.Open(pbytes))
        {
            var text = string.Join(" ", doc.GetPages().Select(p => p.Text));
            Assert.Contains(e.EstimateNo, text);
            Assert.Contains(hash, text);
        }

        var log = await qs.OkAsync(qs.GetAsync<List<EstimateExportDto>>($"/api/estimates/{e.Id}/exports"));
        Assert.Equal(new[] { ("PDF", "SUMMARY"), ("XLSX", "FULL") }, log.Select(x => (x.Format, x.ReportCode)));
        Assert.Equal((sha, hash, xbytes.Length, "DRAFT"), (log[1].FileSha256, log[1].SnapshotHash, log[1].ByteSize, log[1].EstimateStatus));

        Assert.Equal(HttpStatusCode.BadRequest, (await qs.Http.GetAsync($"/api/estimates/{e.Id}/export?format=docx")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.Http.GetAsync($"/api/estimates/{e.Id}/export?format=pdf&report=ALL")).StatusCode);

        // ---- outside the project: not found; no export logged
        var director = await Commercial.DirectorAsync(f, s.Admin);
        var outsider = await f.LoginAsync((await TestData.CreateUserAsync(f, s.Admin, "qs2",
            [("QS", "PROJECT", (await Fin.ActiveProjectAsync(f, s.Admin, director)).Id)])).UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync<EstimateReport>($"/api/estimates/{e.Id}/report")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync<ResourceSummary>($"/api/estimates/{e.Id}/resources")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.Http.GetAsync($"/api/estimates/{e.Id}/export?format=pdf")).StatusCode);
        Assert.Equal(2, (await qs.OkAsync(qs.GetAsync<List<EstimateExportDto>>($"/api/estimates/{e.Id}/exports"))).Count);

        // ---- the stored numbers are altered behind the application: the report says so, exports are refused
        await using (var db = new SqlConnection(f.ConnectionString))
            await db.ExecuteAsync("UPDATE est.EstimateLine SET UnitCost = UnitCost + 1 WHERE EstimateId = @id AND CostElement = N'LABOR'", new { id = e.Id });
        Assert.False((await qs.OkAsync(qs.GetAsync<EstimateReport>($"/api/estimates/{e.Id}/report"))).SnapshotVerified);
        var refused = await qs.GetAsync<object>($"/api/estimates/{e.Id}/export?format=pdf");
        Assert.Equal("SNAPSHOT_MISMATCH", refused.Error!.Code);
        Assert.Equal(2, (await qs.OkAsync(qs.GetAsync<List<EstimateExportDto>>($"/api/estimates/{e.Id}/exports"))).Count);

        // ---- an estimate without a snapshot (made before V078) is reported but not exported
        await using (var db = new SqlConnection(f.ConnectionString))
            await db.ExecuteAsync("UPDATE est.Estimate SET SnapshotHash = NULL WHERE Id = @id", new { id = e.Id });
        var legacy = await qs.OkAsync(qs.GetAsync<EstimateReport>($"/api/estimates/{e.Id}/report"));
        Assert.False(legacy.HasSnapshot);
        Assert.Empty(legacy.Sections);
        Assert.Equal("ESTIMATE_NO_SNAPSHOT", (await qs.GetAsync<object>($"/api/estimates/{e.Id}/export?format=xlsx")).Error!.Code);
        Assert.False((await qs.OkAsync(qs.GetAsync<ResourceSummary>($"/api/estimates/{e.Id}/resources"))).HasSnapshot);
    }
}
