using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Conbase.Application.Estimates;
using Conbase.Application.Finance;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;
using Xunit.Abstractions;

namespace Conbase.Tests.Integration;

/// <summary>
/// Runs only when CONBASE_SCALE_TEST=1 (minutes and gigabytes – never part of the normal suite):
/// <c>CONBASE_SCALE_TEST=1 dotnet test tests/Conbase.Tests --filter "FullyQualifiedName~EstimateScaleTests"</c>
/// (add CONBASE_TEST_SQLCOMPAT=legacy for the SQL Server 2014 statements). CONBASE_SCALE_LINES changes the size (default 100 000).
/// </summary>
public sealed class ScaleFactAttribute : FactAttribute
{
    public ScaleFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("CONBASE_SCALE_TEST") != "1") Skip = "Kiểm thử quy mô lớn: đặt CONBASE_SCALE_TEST=1 để chạy.";
    }
}

/// <summary>
/// D4-02: one construction estimate with up to 100 000 work lines ("mỗi dự toán công trình có thể lên đến 100k record công việc") through the real API –
/// batch save, paged reading, export, unit price analysis with 3 resources per line (300 000 rows) and repricing, approval with the content fingerprint,
/// estimate on a company template (snapshot), resource summary, report, budget from the estimate, new version, comparison, deletion. Every total is checked
/// against a sum computed here independently; the time of every step is written to the test output.
/// </summary>
[Collection("api")]
public class EstimateScaleTests(ConbaseFactory f, ITestOutputHelper output)
{
    private const string Lib = "/api/est-library";
    private const int Batch = BoqSheetService.MaxBatch;
    private readonly List<string> _log = [];

    private static int Lines => int.TryParse(Environment.GetEnvironmentVariable("CONBASE_SCALE_LINES"), out var n) && n >= Batch ? n / Batch * Batch : 100_000;

    private async Task<T> Step<T>(string name, Func<Task<T>> work, Func<T, string>? info = null)
    {
        var sw = Stopwatch.StartNew();
        var r = await work();
        var line = $"{name,-58} {sw.Elapsed.TotalSeconds,8:F2} s{(info is null ? "" : "  " + info(r))}";
        _log.Add(line);
        output.WriteLine(line);
        return r;
    }

    private static string Mb(string body) => $"{Encoding.UTF8.GetByteCount(body) / 1048576.0:F1} MB";

    /// <summary>A client with a long timeout: the times measured here are the server's, not the default 100 s limit of HttpClient.</summary>
    private async Task<ApiClient> LoginAsync(string user, string password)
    {
        var http = f.CreateClient();
        http.Timeout = TimeSpan.FromMinutes(30);
        var api = new ApiClient(http);
        await api.LoginAsync("T1", user, password);
        return api;
    }

    // line b.i (b = section 0.., i = 1..4 999): quantity and manual price; consumption of the 3 resources by sort order
    private static decimal Qty(int i) => 1m + i % 97 / 10m;
    private static decimal Price(int i) => 10_000m + i % 13 * 1_000m;
    private static decimal ConsM(int sort) => 100m + sort % 5 * 10m;
    private const decimal ConsL = 1.5m;
    private static decimal ConsE(int sort) => 0.1m + sort % 3 * 0.05m;
    private const decimal PriceM = 1_650m, PriceL = 300_000m, PriceE = 500_000m;
    private static decimal R4(decimal v) => Math.Round(v, 4, MidpointRounding.AwayFromZero);

    [ScaleFact]
    public async Task Hundred_thousand_work_lines_go_through_the_whole_estimate_chain()
    {
        var lines = Lines;
        var sections = lines / Batch;
        output.WriteLine($"Quy mô: {lines:N0} dòng ({sections} hạng mục × {Batch - 1:N0} công tác), chế độ SQL: "
                         + (Environment.GetEnvironmentVariable("CONBASE_TEST_SQLCOMPAT") ?? "modern") + $", CPU: {Environment.ProcessorCount}");
        var admin = await LoginAsync("admin", ConbaseFactory.AdminPassword);
        var dirUser = await TestData.CreateUserAsync(f, admin, "dir", [("DIRECTOR", "TENANT", null)]);
        var director = await LoginAsync(dirUser.UserName, TestData.Password);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var qsUser = await TestData.CreateUserAsync(f, admin, "qs", [("QS", "PROJECT", project.Id)]);
        var qs = await LoginAsync(qsUser.UserName, TestData.Password);
        var accUser = await TestData.CreateUserAsync(f, admin, "acc", [("ACCOUNTANT", "COMPANY", null)]);
        var accountant = await LoginAsync(accUser.UserName, TestData.Password);
        var m3 = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "M3").Id;
        var file = await qs.OkAsync(qs.PostAsync<EstimateFileDetail>("/api/estimate-files",
            new { fileName = "Dự toán 100k dòng", fileType = "CONTRACT", projectId = project.Id, currencyCode = "VND" }));
        var boqId = file.Versions.Single().BoqId;
        // a small second estimate: read while the large one is being saved (lock escalation on est.BoqItem would block it)
        var other = await qs.OkAsync(qs.PostAsync<EstimateFileDetail>("/api/estimate-files",
            new { fileName = "Dự toán nhỏ song song", fileType = "CONTRACT", projectId = project.Id, currencyCode = "VND" }));
        var otherId = other.Versions.Single().BoqId;
        var otherRev = (await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{otherId}/sheet"))).ContentRevision;
        await qs.OkAsync(qs.PostAsync<BoqBatchResult>($"/api/boqs/{otherId}/items/batch", new
        {
            baseRevision = otherRev, upserts = new[] { new { key = "x", itemNo = "1", itemType = "WORK", description = "Dòng nhỏ", uomId = m3, quantity = 1m, unitPrice = 1m, sortOrder = 1 } },
        }));

        // ================================================================ 1. batch save: N / 5 000 requests of 5 000 lines
        var revision = (await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{boqId}/sheet"))).ContentRevision;
        decimal expected = 0;
        var sw = Stopwatch.StartNew();
        var slowest = TimeSpan.Zero;
        var probeMax = TimeSpan.Zero;
        for (var b = 0; b < sections; b++)
        {
            var rows = new List<object>(Batch) { new { key = $"s{b}", itemNo = $"{b + 1}", itemType = "SECTION", description = $"Hạng mục {b + 1}", sortOrder = b * 10_000 } };
            for (var i = 1; i < Batch; i++)
            {
                expected += Qty(i) * Price(i);
                rows.Add(new
                {
                    key = $"r{b}-{i}", itemNo = $"{b + 1}.{i}", itemType = "WORK", description = $"Công tác bê tông móng cột trục {b + 1}.{i} – đá 1x2 mác 250",
                    uomId = m3, quantity = Qty(i), unitPrice = Price(i), sortOrder = b * 10_000 + i, parentKey = $"s{b}", workCode = $"AF.{11000 + i % 900}",
                });
            }
            var one = Stopwatch.StartNew();
            var save = qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch", new { baseRevision = revision, upserts = rows });
            // probe: another estimate's sheet read while this batch is written
            while (!save.IsCompleted)
            {
                var p = Stopwatch.StartNew();
                await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{otherId}/sheet?limit=50"));
                if (p.Elapsed > probeMax) probeMax = p.Elapsed;
                await Task.Delay(50);
            }
            var r = await qs.OkAsync(save);
            if (one.Elapsed > slowest) slowest = one.Elapsed;
            Assert.Equal(Batch, r.Keys.Count);
            revision = r.ContentRevision;
        }
        var saveLine = $"{"1. Lưu " + sections + " lô × 5 000 dòng",-58} {sw.Elapsed.TotalSeconds,8:F2} s  lô chậm nhất {slowest.TotalSeconds:F2} s · đọc BOQ khác song song tối đa {probeMax.TotalSeconds:F2} s";
        _log.Add(saveLine); output.WriteLine(saveLine);
        var head = await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{boqId}/sheet?limit=1"));
        Assert.Equal((lines, expected), (head.Total, head.TotalAmount));

        // ================================================================ 2. paged reading (5 000 per page) and the unpaged GET
        var all = await Step("2a. Đọc theo trang 5 000 dòng (toàn bộ)", async () =>
        {
            var list = new List<BoqSheetRow>(lines);
            for (var offset = 0; offset < lines; offset += Batch)
                list.AddRange((await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{boqId}/sheet?offset={offset}&limit={Batch}"))).Rows);
            return list;
        }, l => $"{l.Count:N0} dòng");
        Assert.Equal(lines, all.Select(r => r.Id).Distinct().Count());
        Assert.Equal(expected, all.Where(r => r.ItemType != "SECTION").Sum(r => r.Amount));
        await Step("2b. Đọc trang cuối (offset cuối, 50 dòng)", async () =>
            (await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{boqId}/sheet?offset={lines - 50}&limit=50"))).Rows.Count, n => $"{n} dòng");
        var unpaged = await Step("2c. GET /sheet không phân trang", () => qs.GetAsync<BoqSheet>($"/api/boqs/{boqId}/sheet"),
            r => $"{(int)r.Status} · {r.Data?.Rows.Count:N0}/{r.Data?.Total:N0} dòng · {Mb(r.Body)}");
        Assert.Equal(HttpStatusCode.OK, unpaged.Status);
        Assert.Equal(lines, unpaged.Data!.Total);
        Assert.True(unpaged.Data.Rows.Count <= 50_000, "an unpaged read is capped (the client pages with offset / limit)");
        var detail = await Step("2d. GET /api/boqs/{id} (BoqDetail)", () => qs.GetAsync<BoqDetail>($"/api/boqs/{boqId}"),
            r => $"{(int)r.Status} · {r.Data?.Items.Count:N0} dòng · {Mb(r.Body)}");
        Assert.Equal(HttpStatusCode.OK, detail.Status);

        // ================================================================ 3. 5 000 changed prices in one batch
        var changed = all.Where(r => r.ItemType == "WORK").Take(Batch).ToList();
        var upd = await Step("3. Sửa giá 5 000 dòng trong 1 lô", () => qs.OkAsync(qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch", new
        {
            baseRevision = revision, upserts = changed.Select(r => new
            {
                id = r.Id, itemNo = r.ItemNo, itemType = r.ItemType, description = r.Description, uomId = r.UomId, quantity = r.Quantity, unitPrice = r.UnitPrice + 1,
                sortOrder = r.SortOrder, parentItemId = r.ParentItemId, workCode = r.WorkCode, note = r.Note,
            }),
        })), r => $"{r.Rows.Count:N0} dòng");
        expected += changed.Sum(r => r.Quantity);
        Assert.Equal(expected, upd.TotalAmount);
        revision = upd.ContentRevision;

        // ================================================================ 4. sheet export (every line)
        var xlsx = await Step("4. Xuất Excel bảng dự toán (export.xlsx)", async () =>
        {
            using var res = await qs.Http.GetAsync($"/api/boqs/{boqId}/export.xlsx?takeoff=false");
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            return await res.Content.ReadAsByteArrayAsync();
        }, b => $"{b.Length / 1048576.0:F1} MB · {XlsxRows(b):N0} hàng");
        Assert.Equal(3 + lines + 1, XlsxRows(xlsx)); // title, version, header rows (row 3 is empty), every line, the total row

        // ================================================================ 5. unit price analysis: 3 resources per work line, then repricing
        var res = TestData.Unique("R");
        async Task<long> Resource(string suffix, string name, string type, string uom) =>
            (await qs.OkAsync(qs.PostAsync<ResourceDto>($"{Lib}/resources", new { resourceCode = res + suffix, resourceName = name, resourceType = type, uomText = uom }))).Id;
        var cement = await Resource("V", "Xi măng PCB40", "MATERIAL", "kg");
        var labor = await Resource("N", "Nhân công 3,5/7", "LABOR", "công");
        var mixer = await Resource("M", "Máy trộn 250l", "EQUIPMENT", "ca");
        var set = await qs.OkAsync(qs.PostAsync<PriceSetDto>($"{Lib}/price-sets",
            new { setCode = TestData.Unique("BG"), setName = "Khảo sát giá", sourceType = "MARKET_SURVEY", periodFrom = "2026-10-01" }));
        await qs.OkAsync(qs.PostAsync<PriceBatchResult>($"{Lib}/price-sets/{set.Id}/prices/batch",
            new { upserts = new[] { new { resourceId = cement, unitPrice = PriceM }, new { resourceId = labor, unitPrice = PriceL }, new { resourceId = mixer, unitPrice = PriceE } } }));
        set = await qs.OkAsync(qs.GetAsync<PriceSetDto>($"{Lib}/price-sets/{set.Id}"));
        await qs.OkAsync(qs.PostAsync<PriceSetDto>($"{Lib}/price-sets/{set.Id}/publish", new { rowVersion = set.RowVersion }));
        await Step("5a. Nạp 3 tài nguyên/dòng bằng SQL (chuẩn bị, không phải API)", async () =>
        {
            await using var cn = new SqlConnection(f.ConnectionString);
            return await cn.ExecuteAsync("""
                INSERT est.BoqItemResource (TenantId, BoqItemId, ResourceId, ComponentType, ResourceCode, ResourceName, UomText, NormConsumption, Consumption, UnitPrice,
                    PriceMode, PriceSetId, PriceSetCode, SortOrder)
                SELECT i.TenantId, i.Id, r.Id, r.ResourceType, r.ResourceCode, r.ResourceName, r.UomText, c.Cons, c.Cons, 0, N'PRICESET', @set, NULL, c.Sort
                FROM est.BoqItem i
                CROSS APPLY (VALUES (@cement, CAST(100 + i.SortOrder % 5 * 10 AS decimal(19,6)), 1), (@labor, CAST(1.5 AS decimal(19,6)), 2),
                                    (@mixer, CAST(0.1 + i.SortOrder % 3 * 0.05 AS decimal(19,6)), 3)) c(ResourceId, Cons, Sort)
                JOIN est.Resource r ON r.Id = c.ResourceId
                WHERE i.BoqId = @boq AND i.ItemType = N'WORK';
                UPDATE est.BoqItem SET PriceSource = N'ANALYSIS', CoefMaterial = 1, CoefLabor = 1, CoefEquipment = 1 WHERE BoqId = @boq AND ItemType = N'WORK';
                """, new { boq = boqId, cement, labor, mixer, set = set.Id }, commandTimeout: 600);
        }, n => $"{n:N0} hàng");
        await qs.OkAsync(qs.PutAsync<List<BoqPriceSourceDto>>($"/api/boqs/{boqId}/price-sources", new { priceSetIds = new[] { set.Id } }));
        var works = all.Where(r => r.ItemType == "WORK").ToList();
        decimal Unit(int sort) => R4(ConsM(sort) * PriceM) + R4(ConsL * PriceL) + R4(ConsE(sort) * PriceE);
        var analysed = works.Sum(r => R4(r.Quantity * Unit(r.SortOrder)));
        var preview = await Step("5b. Xem trước tính lại giá (reprice/preview)", () => qs.PostAsync<RepricePreview>($"/api/boqs/{boqId}/reprice/preview", null),
            r => $"{(int)r.Status} · {Mb(r.Body)}");
        Assert.Equal(HttpStatusCode.OK, preview.Status);
        Assert.Equal(analysed, preview.Data!.NewTotal);
        var repriced = await Step("5c. Áp dụng tính lại giá (reprice)", () => qs.OkAsync(qs.PostAsync<RepriceResult>($"/api/boqs/{boqId}/reprice",
            new { baseRevision = preview.Data.BaseRevision })), r => $"{r.Items:N0} dòng · {r.Components:N0} thành phần");
        Assert.Equal(analysed, repriced.TotalAmount);
        Assert.Equal(works.Count * 3, repriced.Components);

        // ================================================================ 6. approval of the version with the content fingerprint
        var review = await Step("6a. Trình + duyệt phiên bản (vân tay nội dung)", () => EstimateReview.ApproveVersionAsync(qs, director, boqId),
            r => r.Integrity);
        Assert.Equal(("APPROVED", "MATCH", analysed), (review.Status, review.Integrity, review.ApprovedTotal!.Value));
        var again = await Step("6b. Đọc trạng thái duyệt (tính lại vân tay)", () => qs.OkAsync(qs.GetAsync<EstimateReviewDto>($"/api/boqs/{boqId}/review")), r => r.Integrity);
        Assert.Equal(review.ApprovedFingerprint, again.CurrentFingerprint);

        // ================================================================ 7. estimate on a company template: snapshot of 300 000 lines + 300 000 resources
        var template = await EstimateCalcKit.TemplateAsync(admin);
        var estimate = await Step("7. Lập dự toán (POST /api/estimates, ảnh chụp)", () => qs.OkAsync(qs.PostAsync<EstimateDto>("/api/estimates",
            EstimateCalcKit.Body(template, boqId, "BUDGET", 5m, 5m, 8m))), e => $"{e.EstimateNo} · {e.TotalAmount:N0}");
        Assert.Equal(analysed, estimate.DirectCost);
        Assert.Equal(EstimateService.EstimateTotal(analysed, 5m, 5m, 8m), estimate.TotalAmount);
        await using (var cn = new SqlConnection(f.ConnectionString))
        {
            var (lineCount, lineSum, resCount) = await cn.QuerySingleAsync<(int, decimal, int)>("""
                SELECT (SELECT COUNT(*) FROM est.EstimateLine WHERE EstimateId = @id), (SELECT SUM(Amount) FROM est.EstimateLine WHERE EstimateId = @id),
                       (SELECT COUNT(*) FROM est.EstimateResource WHERE EstimateId = @id)
                """, new { id = estimate.Id });
            Assert.Equal((works.Count * 3, analysed, works.Count * 3), (lineCount, lineSum, resCount));
        }

        // ================================================================ 8. resource summary, report, export
        var summary = await Step("8a. Tổng hợp tài nguyên (resources)", () => qs.OkAsync(qs.GetAsync<ResourceSummary>($"/api/estimates/{estimate.Id}/resources")),
            s => $"{s.Groups.Sum(g => g.Rows.Count)} tài nguyên");
        var resRows = summary.Groups.Single().Rows;
        Assert.Equal(works.Sum(r => R4(r.Quantity * ConsM(r.SortOrder) * PriceM)), resRows.Single(r => r.ResourceType == "MATERIAL").Amount);
        Assert.Equal(works.Sum(r => R4(r.Quantity * ConsL * PriceL)), resRows.Single(r => r.ResourceType == "LABOR").Amount);
        Assert.Equal(works.Sum(r => R4(r.Quantity * ConsE(r.SortOrder) * PriceE)), resRows.Single(r => r.ResourceType == "EQUIPMENT").Amount);
        Assert.All(summary.Reconciliation, x => Assert.Equal(0m, x.Difference));
        await Step("8b. Tổng hợp tài nguyên theo hạng mục", () => qs.OkAsync(qs.GetAsync<ResourceSummary>($"/api/estimates/{estimate.Id}/resources?groupBy=section")),
            s => $"{s.Groups.Count} nhóm");
        var report = await Step("8c. Báo cáo dự toán (report, kiểm tra vân tay ảnh chụp)", () => qs.GetAsync<EstimateReport>($"/api/estimates/{estimate.Id}/report"),
            r => $"{(int)r.Status} · {Mb(r.Body)}");
        Assert.True(report.Data!.SnapshotVerified);
        Assert.Equal(analysed, report.Data.DirectTotal);
        Assert.Equal(works.Count, report.Data.Sections.Sum(s => s.Rows.Count));
        await Step("8d. Xuất Excel dự toán (SUMMARY)", async () =>
        {
            using var r = await qs.Http.GetAsync($"/api/estimates/{estimate.Id}/export?format=xlsx&report=SUMMARY");
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            return (await r.Content.ReadAsByteArrayAsync()).Length;
        }, n => $"{n / 1024.0:F0} KB");
        await Step("8e. Xuất Excel dự toán (FULL, chi tiết + tài nguyên)", async () =>
        {
            using var r = await qs.Http.GetAsync($"/api/estimates/{estimate.Id}/export?format=xlsx&report=FULL");
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            return (await r.Content.ReadAsByteArrayAsync()).Length;
        }, n => $"{n / 1048576.0:F1} MB");

        // ================================================================ 9. approved estimate → budget
        await Step("9a. Trình + duyệt dự toán", () => EstimateReview.ApproveEstimateAsync(qs, director, estimate.Id), e => e.Status);
        async Task<long> Code(string name, string element) =>
            (await admin.OkAsync(admin.PostAsync<CostCodeDto>("/api/boqs/cost-codes", new { costCode = TestData.Unique("NS"), costName = name, costElement = element }))).Id;
        var vl = await Code("Vật liệu", "MATERIAL");
        var nc = await Code("Nhân công", "LABOR");
        var mtc = await Code("Máy thi công", "EQUIPMENT");
        var khac = await Code("Khác", "OTHER");
        var budget = await accountant.OkAsync(accountant.PostAsync<BudgetDetail>($"/api/projects/{project.Id}/budgets", null));
        budget = await Step("9b. Ngân sách từ dự toán", () => accountant.OkAsync(accountant.PostAsync<BudgetDetail>($"/api/budgets/{budget.Id}/from-estimate", new
        {
            estimateId = estimate.Id, rowVersion = budget.RowVersion, defaultCostCodeId = khac,
            elementCostCodes = new { material = vl, labor = nc, equipment = mtc },
        })), b => $"{b.Lines.Count} dòng ngân sách");
        Assert.Equal(budget.Lines.Sum(l => l.Amount), budget.TotalAmount);
        Assert.True(Math.Abs(budget.TotalAmount - analysed) < 10m, $"budget {budget.TotalAmount} vs direct cost {analysed}");

        // ================================================================ 10. new version, comparison, deletion of 5 000 lines
        var v2 = await Step("10a. Tạo phiên bản mới (sao chép dòng + phân tích)", () => qs.PostAsync<BoqDetail>($"/api/boqs/{boqId}/versions", new { revisionNote = "v2" }),
            r => $"{(int)r.Status} · {Mb(r.Body)}");
        Assert.Equal(HttpStatusCode.OK, v2.Status);
        var v2Id = v2.Data!.Id;
        Assert.Equal(analysed, v2.Data.TotalAmount);
        var cmp = await Step("10b. So sánh v1 – v2", () => qs.GetAsync<BoqCompareResult>($"/api/boqs/{boqId}/compare/{v2Id}"), r => $"{(int)r.Status} · {Mb(r.Body)}");
        Assert.Equal((0, 0, 0, works.Count), (cmp.Data!.Added, cmp.Data.Removed, cmp.Data.Changed, cmp.Data.Same));
        var v2Rev = (await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{v2Id}/sheet?limit=1"))).ContentRevision;
        var lastSection = (await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{v2Id}/sheet?offset={lines - Batch}&limit={Batch}"))).Rows;
        Assert.Equal(Batch, lastSection.Count);
        var deleted = await Step("10c. Xóa 5 000 dòng (1 hạng mục) trong 1 lô", () => qs.OkAsync(qs.PostAsync<BoqBatchResult>($"/api/boqs/{v2Id}/items/batch",
            new { baseRevision = v2Rev, deletes = lastSection.Select(r => r.Id) })), r => $"{r.Deleted.Count:N0} dòng");
        var removedAmount = lastSection.Where(r => r.ItemType != "SECTION").Sum(r => r.Amount);
        Assert.Equal(analysed - removedAmount, deleted.TotalAmount);
        var cmp2 = await Step("10d. So sánh v1 – v2 sau khi xóa", () => qs.OkAsync(qs.GetAsync<BoqCompareResult>($"/api/boqs/{boqId}/compare/{v2Id}")),
            r => $"{r.Removed:N0} dòng bỏ");
        Assert.Equal((0, Batch - 1, works.Count - Batch + 1), (cmp2.Added, cmp2.Removed, cmp2.Same));
        Assert.Equal(-removedAmount, cmp2.DeltaTotal);

        // the statements that took the most time in this database (plan cache) – where the remaining time goes
        await using (var cn = new SqlConnection(f.ConnectionString))
        {
            var top = await cn.QueryAsync<(long Count, long TotalMs, long MaxMs, long Reads, string Text)>("""
                SELECT TOP 15 qs.execution_count, qs.total_elapsed_time / 1000, qs.max_elapsed_time / 1000, qs.total_logical_reads,
                       LEFT(REPLACE(REPLACE(SUBSTRING(st.text, qs.statement_start_offset / 2 + 1,
                            (CASE qs.statement_end_offset WHEN -1 THEN DATALENGTH(st.text) ELSE qs.statement_end_offset END - qs.statement_start_offset) / 2 + 1),
                            CHAR(13), ' '), CHAR(10), ' '), 160)
                FROM sys.dm_exec_query_stats qs CROSS APPLY sys.dm_exec_sql_text(qs.sql_handle) st
                CROSS APPLY (SELECT CAST(value AS int) AS dbid FROM sys.dm_exec_plan_attributes(qs.plan_handle) WHERE attribute = N'dbid') pa
                WHERE pa.dbid = DB_ID()
                ORDER BY qs.total_elapsed_time DESC
                """);
            output.WriteLine("");
            output.WriteLine("==== Câu lệnh SQL tốn thời gian nhất (lần · tổng ms · max ms · logical reads) ====");
            foreach (var t in top) output.WriteLine($"{t.Count,7} {t.TotalMs,9} {t.MaxMs,8} {t.Reads,12}  {System.Text.RegularExpressions.Regex.Replace(t.Text, @"\s+", " ")}");
        }

        output.WriteLine("");
        output.WriteLine("==== Tóm tắt ====");
        foreach (var l in _log) output.WriteLine(l);
    }

    /// <summary>Rows of the first worksheet of an .xlsx, counted in its XML (no workbook model loaded).</summary>
    private static int XlsxRows(byte[] xlsx)
    {
        using var zip = new ZipArchive(new MemoryStream(xlsx), ZipArchiveMode.Read);
        var entry = zip.Entries.First(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal));
        using var reader = new StreamReader(entry.Open());
        return RowTag().Matches(reader.ReadToEnd()).Count;
    }

    private static Regex RowTag() => new(@"<(\w+:)?row[ >]", RegexOptions.Compiled);
}
