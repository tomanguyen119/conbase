using System.Diagnostics;
using System.Net;
using ClosedXML.Excel;
using Conbase.Application.Estimates;
using Conbase.Application.Projects;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;
using Xunit.Abstractions;

namespace Conbase.Tests.Integration;

/// <summary>
/// Construction estimation – phase 2 (docs/19, V075): estimate dossiers with type settings, variants and versions; the estimate sheet saved in batches
/// with an optimistic revision; quantity takeoff with formulas; comparison; Excel export; the stale-estimate rule (R1); 10 000 lines.
/// </summary>
[Collection("api")]
public class EstimationTests(ConbaseFactory f, ITestOutputHelper output)
{
    private static object Row(string key, string itemNo, string type, string desc, long? uomId = null, decimal qty = 0, decimal price = 0, int sort = 0,
        string? parentKey = null, long? parentId = null, string? workCode = null) =>
        new { key, itemNo, itemType = type, description = desc, uomId, quantity = qty, unitPrice = price, sortOrder = sort, parentKey, parentItemId = parentId, workCode };

    private static object Upd(BoqSheetRow r, decimal? qty = null, decimal? price = null, string? itemNo = null, long? parentId = -1) =>
        new
        {
            id = r.Id, itemNo = itemNo ?? r.ItemNo, itemType = r.ItemType, description = r.Description, uomId = r.UomId, quantity = qty ?? r.Quantity,
            unitPrice = price ?? r.UnitPrice, sortOrder = r.SortOrder, parentItemId = parentId == -1 ? r.ParentItemId : parentId, workCode = r.WorkCode, note = r.Note,
        };

    private async Task<(ApiClient Admin, ApiClient Director, ApiClient Qs, ProjectDetail Project, long M3)> SetupAsync()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var qsUser = await TestData.CreateUserAsync(f, admin, "qs", [("QS", "PROJECT", project.Id)]);
        var qs = await f.LoginAsync(qsUser.UserName, TestData.Password);
        var m3 = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "M3").Id;
        return (admin, director, qs, project, m3);
    }

    [Fact]
    public async Task Dossier_types_investment_is_off_by_default_and_only_config_managers_switch_it()
    {
        var (admin, director, qs, project, _) = await SetupAsync();
        var types = await qs.OkAsync(qs.GetAsync<List<EstimateTypeDto>>("/api/estimate-files/types"));
        Assert.Equal(7, types.Count);
        var inv = types.Single(t => t.FileType == "INVESTMENT");
        Assert.False(inv.IsEnabled);
        Assert.Equal("Tổng mức đầu tư", inv.DisplayName);
        Assert.Equal("CONSTRUCTION", types.Single(t => t.FileType == "INTERNAL").BoqType);
        Assert.All(types.Where(t => t.FileType != "INVESTMENT"), t => Assert.True(t.IsEnabled));

        var body = new { fileName = "TMĐT nhà xưởng", fileType = "INVESTMENT", projectId = project.Id, currencyCode = "VND" };
        Assert.Equal("FILE_TYPE_DISABLED", (await qs.PostAsync<EstimateFileDetail>("/api/estimate-files", body)).Error!.Code);
        // the director views but does not configure
        Assert.Equal(HttpStatusCode.Forbidden, (await director.PutAsync<List<EstimateTypeDto>>("/api/estimate-files/types/INVESTMENT", new { isEnabled = true })).Status);
        types = await admin.OkAsync(admin.PutAsync<List<EstimateTypeDto>>("/api/estimate-files/types/INVESTMENT",
            new { isEnabled = true, displayName = "Tổng mức đầu tư (tư vấn)", showTakeoff = true, allowVariants = true }));
        Assert.True(types.Single(t => t.FileType == "INVESTMENT") is { IsEnabled: true, IsCustomized: true, DisplayName: "Tổng mức đầu tư (tư vấn)" });
        var file = await qs.OkAsync(qs.PostAsync<EstimateFileDetail>("/api/estimate-files", body));
        Assert.Equal("INVESTMENT", file.BoqType);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsync<List<EstimateTypeDto>>("/api/estimate-files/types/NOPE", new { isEnabled = true })).Status);
        await admin.OkAsync(admin.PutAsync<List<EstimateTypeDto>>("/api/estimate-files/types/INVESTMENT", new { isEnabled = false }));
        // a BOQ of a dossier-only type cannot be made outside a dossier
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<BoqDetail>("/api/boqs",
            new { boqName = "x", boqType = "DESIGN", projectId = project.Id, currencyCode = "VND" })).Status);
    }

    [Fact]
    public async Task Dossier_sheet_takeoff_versions_variants_compare_and_export_end_to_end()
    {
        var (admin, director, qs, project, m3) = await SetupAsync();
        var outsider = await f.LoginAsync((await TestData.CreateUserAsync(f, admin, "qs2", [("QS", "PROJECT", (await Fin.ActiveProjectAsync(f, admin, director)).Id)])).UserName, TestData.Password);

        // ---- dossier with its first variant A v1
        var file = await qs.OkAsync(qs.PostAsync<EstimateFileDetail>("/api/estimate-files", new
        {
            fileName = "Dự toán thi công nhà xưởng A", fileType = "INTERNAL", projectId = project.Id, currencyCode = "VND", workItemName = "Nhà xưởng A",
            location = "KCN Long Hậu", fundingSource = "Vốn tự có", workType = "Công nghiệp", workGrade = "III", preparedBy = "KS. Lập", preparedDate = "2026-12-01",
        }));
        Assert.StartsWith("HSDT-", file.FileNo);
        var a1 = Assert.Single(file.Versions);
        Assert.Equal(("A", 1, "DRAFT"), (a1.VariantCode, a1.VersionNo, a1.Status));
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync<EstimateFileDetail>($"/api/estimate-files/{file.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync<BoqSheet>($"/api/boqs/{a1.BoqId}/sheet")).Status);
        Assert.DoesNotContain((await outsider.OkAsync(outsider.GetAsync<PagedResult<EstimateFileListItem>>("/api/estimate-files?pageSize=200"))).Items, x => x.Id == file.Id);
        Assert.Contains((await qs.OkAsync(qs.GetAsync<PagedResult<EstimateFileListItem>>($"/api/estimate-files?projectId={project.Id}"))).Items, x => x.Id == file.Id);
        // type / project are fixed once made
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.PutAsync<EstimateFileDetail>($"/api/estimate-files/{file.Id}",
            new { fileName = "x", fileType = "CONTRACT", projectId = project.Id, rowVersion = file.RowVersion })).Status);
        file = await qs.OkAsync(qs.PutAsync<EstimateFileDetail>($"/api/estimate-files/{file.Id}",
            new { fileName = "Dự toán thi công nhà xưởng A (rev)", fileType = "INTERNAL", projectId = project.Id, checkedBy = "KS. Kiểm", rowVersion = file.RowVersion }));
        Assert.Equal("KS. Kiểm", file.CheckedBy);

        // ---- batch save: a section and three lines, the parent referenced by its client key
        var boqId = a1.BoqId;
        var sheet = await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{boqId}/sheet"));
        Assert.True(sheet.Editable);
        Assert.Equal(3, sheet.QuantityDecimals);
        var saved = await qs.OkAsync(qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch", new
        {
            baseRevision = sheet.ContentRevision,
            upserts = new[]
            {
                Row("w1", "1.1", "WORK", "Bê tông móng M250", m3, 10m, 1_500_000m, 2, parentKey: "s1", workCode: "af.22220"),
                Row("s1", "1", "SECTION", "Phần móng", sort: 1),
                Row("w2", "1.2", "WORK", "Xây tường gạch", m3, 20m, 900_000m, 3, parentKey: "s1"),
                Row("w3", "1.3", "WORK", "Đắp đất", m3, 5m, 100_000m, 4, parentKey: "s1"),
            },
        }));
        Assert.Equal(4, saved.Keys.Count);
        Assert.Equal(15_000_000m + 18_000_000m + 500_000m, saved.TotalAmount);
        Assert.Equal("AF.22220", saved.Rows.Single(r => r.ItemNo == "1.1").WorkCode);
        Assert.All(saved.Rows.Where(r => r.ItemType == "WORK"), r => Assert.Equal(saved.Keys["s1"], r.ParentItemId));
        // a stale screen cannot overwrite: 409, nothing written
        var stale = await qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch", new { baseRevision = sheet.ContentRevision, upserts = new[] { Row("x", "9", "WORK", "x", m3, 1, 1) } });
        Assert.Equal(HttpStatusCode.Conflict, stale.Status);
        // a bad row is named, nothing written
        var bad = await qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch", new
        {
            baseRevision = saved.ContentRevision,
            upserts = new[] { Row("ok", "2", "WORK", "Được", m3, 1, 1, 9), Row("dup", "1.2", "WORK", "Trùng số", m3, 1, 1, 10) },
        });
        Assert.Equal(HttpStatusCode.BadRequest, bad.Status);
        Assert.Contains("Dòng 2", bad.Error!.Message);
        Assert.True(bad.Error.Details!.ContainsKey("rows[1].itemNo"));
        Assert.Equal(4, (await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{boqId}/sheet"))).Total);
        // swapping two item numbers in one batch works (temporary numbers inside the transaction)
        var w2 = saved.Rows.Single(r => r.ItemNo == "1.2");
        var w3 = saved.Rows.Single(r => r.ItemNo == "1.3");
        saved = await qs.OkAsync(qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch", new
        {
            baseRevision = saved.ContentRevision, upserts = new[] { Upd(w2, itemNo: "1.3"), Upd(w3, itemNo: "1.2") },
        }));
        Assert.Equal("1.3", saved.Rows.Single(r => r.Id == w2.Id).ItemNo);
        // a section with children cannot be deleted alone; a loop is refused
        var section = (await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{boqId}/sheet"))).Rows.Single(r => r.ItemType == "SECTION");
        Assert.Equal("SECTION_HAS_CHILDREN", (await qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch",
            new { baseRevision = saved.ContentRevision, deletes = new[] { section.Id } })).Error!.Code);
        var sub = await qs.OkAsync(qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch", new
        {
            baseRevision = saved.ContentRevision, upserts = new[] { Row("s2", "1.9", "SECTION", "Nhóm con", sort: 9, parentId: section.Id) },
        }));
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch",
            new { baseRevision = sub.ContentRevision, upserts = new[] { Upd(section, parentId: sub.Keys["s2"]) } })).Status);
        saved = await qs.OkAsync(qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch",
            new { baseRevision = sub.ContentRevision, deletes = new[] { sub.Keys["s2"] } }));
        Assert.Equal([sub.Keys["s2"]], saved.Deleted);
        // the director views but does not edit
        Assert.Equal(HttpStatusCode.Forbidden, (await director.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch",
            new { baseRevision = saved.ContentRevision, deletes = new[] { w3.Id } })).Status);

        // ---- quantity takeoff on "1.1": 2 walls − 1 opening, by dimensions and by formula
        var w1 = (await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{boqId}/sheet"))).Rows.Single(r => r.ItemNo == "1.1");
        var badFormula = await qs.PutAsync<TakeoffSaveResult>($"/api/boqs/{boqId}/items/{w1.Id}/takeoff", new
        {
            baseRevision = saved.ContentRevision,
            lines = new object[] { new { description = "Móng M1", d1 = 2m, d2 = 1.5m, d3 = 0.4m, count = 4m }, new { description = "Lỗi", formula = "D1*(D2", d1 = 1m, d2 = 1m } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, badFormula.Status);
        Assert.True(badFormula.Error!.Details!.ContainsKey("lines[1].formula"));
        var to = await qs.OkAsync(qs.PutAsync<TakeoffSaveResult>($"/api/boqs/{boqId}/items/{w1.Id}/takeoff", new
        {
            baseRevision = saved.ContentRevision,
            lines = new object[]
            {
                new { description = "Móng M1", d1 = 2m, d2 = 1.5m, d3 = 0.4m, count = 4m, floor = "Tầng trệt", zone = "Trục 1-3", drawingRef = "KC-01" }, // 4.8
                new { description = "Móng M2", formula = "(D1+D2)/2*D3*N", d1 = 1.2m, d2 = 1.6m, d3 = 0.35m, count = 3m },                             // 1.47
                new { description = "Trừ hố ga", d1 = 0.5m, d2 = 0.5m, d3 = 0.4m, isDeduction = true },                                                // 0.1
            },
        }));
        Assert.Equal(6.17m, to.Row.Quantity);
        Assert.Equal("TAKEOFF", to.Row.QuantitySource);
        Assert.Equal(3, to.Row.TakeoffLines);
        Assert.Equal([4.8m, 1.47m, 0.1m], to.Takeoff.Lines.Select(l => l.Result));
        Assert.Equal(6.17m * 1_500_000m + 18_000_000m + 500_000m, to.TotalAmount);
        // the quantity of a takeoff line cannot be typed over in the sheet
        var w1Now = to.Row;
        var typed = await qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch", new { baseRevision = to.ContentRevision, upserts = new[] { Upd(w1Now, qty: 7m) } });
        Assert.Equal(HttpStatusCode.BadRequest, typed.Status);
        Assert.Contains("diễn giải", typed.Error!.Message);
        // the unit price still can
        var priced = await qs.OkAsync(qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch", new { baseRevision = to.ContentRevision, upserts = new[] { Upd(w1Now, price: 1_600_000m) } }));
        Assert.Equal(6.17m * 1_600_000m, priced.Rows.Single().Amount);
        var read = await qs.OkAsync(qs.GetAsync<TakeoffDto>($"/api/boqs/{boqId}/items/{w1.Id}/takeoff"));
        Assert.Equal(("Tầng trệt", "KC-01"), (read.Lines[0].Floor, read.Lines[0].DrawingRef));
        var formula = await qs.OkAsync(qs.PostAsync<FormulaEvalResult>("/api/formulas/evaluate", new { formula = "(d1+d2)/2*d3*n", d1 = 1.2m, d2 = 1.6m, d3 = 0.35m, n = 3m }));
        Assert.True(formula is { Ok: true, Value: 1.47m });
        Assert.Equal(["D1", "D2", "D3", "N"], formula.Variables);
        Assert.False((await qs.OkAsync(qs.PostAsync<FormulaEvalResult>("/api/formulas/evaluate", new { formula = "1/0" }))).Ok);

        // ---- R1: an estimate on a draft becomes stale when the BOQ changes; approval needs an approved, unchanged BOQ
        var est = await qs.OkAsync(qs.PostAsync<EstimateDto>("/api/estimates", new { boqId, estimateType = "BUDGET", overheadPct = 5m, profitPct = 5m, vatPct = 8m }));
        Assert.False(est.IsStale);
        Assert.Equal("BOQ_NOT_APPROVED", (await qs.PostAsync<EstimateDto>($"/api/estimates/{est.Id}/submit", new { note = (string?)null })).Error!.Code);
        var w3Now = (await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{boqId}/sheet"))).Rows.Single(r => r.Id == w3.Id);
        var changed = await qs.OkAsync(qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch",
            new { baseRevision = priced.ContentRevision, upserts = new[] { Upd(w3Now, qty: 6m) } }));
        var detail = await qs.OkAsync(qs.GetAsync<BoqDetail>($"/api/boqs/{boqId}"));
        Assert.True(detail.Estimates.Single(e => e.Id == est.Id).IsStale);
        Assert.Equal(file.Id, detail.EstimateFileId);
        Assert.Equal(("A", changed.ContentRevision), (detail.VariantCode, detail.ContentRevision));
        await EstimateReview.ApproveVersionAsync(qs, director, boqId);
        Assert.Equal("ESTIMATE_STALE", (await qs.PostAsync<EstimateDto>($"/api/estimates/{est.Id}/submit", new { note = (string?)null })).Error!.Code);
        var est2 = await qs.OkAsync(qs.PostAsync<EstimateDto>("/api/estimates", new { boqId, estimateType = "BUDGET", overheadPct = 5m, profitPct = 5m, vatPct = 8m }));
        Assert.Equal(changed.TotalAmount, est2.DirectCost);
        Assert.Equal("APPROVED", (await EstimateReview.ApproveEstimateAsync(qs, director, est2.Id)).Status);
        // approved: the sheet and the takeoff are read-only
        Assert.False((await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{boqId}/sheet"))).Editable);
        Assert.Equal("BOQ_LOCKED", (await qs.PutAsync<TakeoffSaveResult>($"/api/boqs/{boqId}/items/{w1.Id}/takeoff", new { baseRevision = changed.ContentRevision, lines = Array.Empty<object>() })).Error!.Code);

        // ---- new version A v2 keeps dossier, variant and takeoff; compare v1 ↔ v2
        var v2 = await qs.OkAsync(qs.PostAsync<BoqDetail>($"/api/boqs/{boqId}/versions", new { revisionNote = "Điều chỉnh theo bản vẽ rev.B" }));
        Assert.Equal((file.Id, "A", 2, "Điều chỉnh theo bản vẽ rev.B"), (v2.EstimateFileId!.Value, v2.VariantCode, v2.VersionNo, v2.RevisionNote));
        Assert.Equal("INVALID_STATUS", (await qs.PostAsync<BoqDetail>($"/api/boqs/{v2.Id}/versions", new { })).Error!.Code); // only from an approved one
        var v2Sheet = await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{v2.Id}/sheet"));
        var v2w1 = v2Sheet.Rows.Single(r => r.ItemNo == "1.1");
        Assert.Equal(("TAKEOFF", 3, 6.17m), (v2w1.QuantitySource, v2w1.TakeoffLines, v2w1.Quantity));
        var v2Changed = await qs.OkAsync(qs.PostAsync<BoqBatchResult>($"/api/boqs/{v2.Id}/items/batch", new
        {
            baseRevision = v2Sheet.ContentRevision,
            upserts = new[] { Upd(v2Sheet.Rows.Single(r => r.ItemNo == "1.2"), price: 950_000m), Row("n1", "1.4", "WORK", "Chống thấm", m3, 2m, 300_000m, 5, parentId: v2Sheet.Rows.Single(r => r.ItemType == "SECTION").Id) },
            deletes = new[] { v2Sheet.Rows.Single(r => r.ItemNo == "1.3").Id },
        }));
        var cmp = await qs.OkAsync(qs.GetAsync<BoqCompareResult>($"/api/boqs/{boqId}/compare/{v2.Id}"));
        Assert.Equal((1, 1, 1, 1), (cmp.Added, cmp.Removed, cmp.Changed, cmp.Same));
        Assert.Equal(v2Changed.TotalAmount - changed.TotalAmount, cmp.DeltaTotal);
        Assert.Equal(cmp.DeltaTotal, cmp.Rows.Sum(r => r.DeltaAmount));

        // ---- variant B copied from A v2 (draft): independent lines, A v2 stays freely editable
        file = await qs.OkAsync(qs.PostAsync<EstimateFileDetail>($"/api/estimate-files/{file.Id}/variants", new { variantCode = "b", variantName = "Phương án móng cọc", copyFromBoqId = v2.Id }));
        var b1 = file.Versions.Single(v => v.VariantCode == "B");
        Assert.Equal((1, v2Changed.TotalAmount), (b1.VersionNo, b1.TotalAmount));
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.PostAsync<EstimateFileDetail>($"/api/estimate-files/{file.Id}/variants", new { variantCode = "B" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.PostAsync<EstimateFileDetail>($"/api/estimate-files/{file.Id}/variants", new { variantCode = "Á B" })).Status);
        var bSheet = await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{b1.BoqId}/sheet"));
        Assert.Equal(3, bSheet.Rows.Single(r => r.ItemNo == "1.1").TakeoffLines);
        await qs.OkAsync(qs.PostAsync<BoqBatchResult>($"/api/boqs/{v2.Id}/items/batch",
            new { baseRevision = v2Changed.ContentRevision, deletes = new[] { v2Changed.Keys["n1"] } }));
        var cmpAb = await qs.OkAsync(qs.GetAsync<BoqCompareResult>($"/api/boqs/{v2.Id}/compare/{b1.BoqId}"));
        Assert.Equal(1, cmpAb.Added);
        // copying from another dossier is refused
        var other = await qs.OkAsync(qs.PostAsync<EstimateFileDetail>("/api/estimate-files", new { fileName = "Khác", fileType = "DESIGN", projectId = project.Id }));
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.PostAsync<EstimateFileDetail>($"/api/estimate-files/{other.Id}/variants", new { variantCode = "C", copyFromBoqId = v2.Id })).Status);

        // ---- legacy BOQ chain brought into the dossier as a variant (only the link changes)
        var legacy = await qs.OkAsync(qs.PostAsync<BoqDetail>("/api/boqs", new { boqName = "BOQ thi công cũ", boqType = "CONSTRUCTION", projectId = project.Id, currencyCode = "VND" }));
        var contractBoq = await qs.OkAsync(qs.PostAsync<BoqDetail>("/api/boqs", new { boqName = "BOQ HĐ", boqType = "CONTRACT", projectId = project.Id, currencyCode = "VND" }));
        Assert.Equal("BOQ_TYPE_MISMATCH", (await qs.PostAsync<EstimateFileDetail>($"/api/estimate-files/{file.Id}/attach", new { boqId = contractBoq.Id, variantCode = "OLD" })).Error!.Code);
        file = await qs.OkAsync(qs.PostAsync<EstimateFileDetail>($"/api/estimate-files/{file.Id}/attach", new { boqId = legacy.Id, variantCode = "OLD", variantName = "BOQ trước đây" }));
        Assert.Contains(file.Versions, v => v.BoqId == legacy.Id && v.VariantCode == "OLD");
        Assert.Equal("BOQ_IN_FILE", (await qs.PostAsync<EstimateFileDetail>($"/api/estimate-files/{file.Id}/attach", new { boqId = legacy.Id, variantCode = "OLD2" })).Error!.Code);

        // ---- Excel export: lines, takeoff lines (deduction negative), total
        var resp = await qs.Http.GetAsync($"/api/boqs/{v2.Id}/export.xlsx");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Contains(f.Exports.For("ESTIMATE", v2.Id), x => x.Request.DocumentType == "BOQ_SHEET"); // docs/27
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", resp.Content.Headers.ContentType!.MediaType);
        using (var wb = new XLWorkbook(new MemoryStream(await resp.Content.ReadAsByteArrayAsync())))
        {
            var ws = wb.Worksheet(1);
            var cells = ws.RangeUsed()!.CellsUsed().Select(c => c.GetString()).ToList();
            Assert.Contains("AF.22220", cells);
            Assert.Contains(cells, c => c.StartsWith("Trừ: Trừ hố ga"));
            var totalRow = ws.RowsUsed().Last();
            Assert.Equal("Tổng cộng", totalRow.Cell(3).GetString());
            var v2Total = (await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{v2.Id}/sheet"))).TotalAmount;
            Assert.Equal(v2Total, totalRow.Cell(7).GetValue<decimal>());
            Assert.Contains(ws.RowsUsed(), r => r.Cell(5).DataType == XLDataType.Number && r.Cell(5).GetValue<decimal>() == -0.1m);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.Http.GetAsync($"/api/boqs/{v2.Id}/export.xlsx")).StatusCode);

        // ---- archive blocks new variants; audit trail written
        file = await qs.OkAsync(qs.PostAsync<EstimateFileDetail>($"/api/estimate-files/{file.Id}/archive", null));
        Assert.Equal("FILE_ARCHIVED", (await qs.PostAsync<EstimateFileDetail>($"/api/estimate-files/{file.Id}/variants", new { variantCode = "Z" })).Error!.Code);
        await using var cn = new SqlConnection(f.ConnectionString);
        var actions = (await cn.QueryAsync<string>("SELECT DISTINCT Action FROM core.AuditLog WHERE (EntityName = N'est.Boq' AND EntityId IN (@a, @b)) OR (EntityName = N'est.EstimateFile' AND EntityId = @file)",
            new { a = boqId, b = v2.Id, file = file.Id })).ToHashSet();
        Assert.Superset(new HashSet<string> { "CREATE", "SAVE_SHEET", "SAVE_TAKEOFF", "NEW_VERSION", "ADD_VARIANT", "ATTACH_BOQ", "EXPORT", "ARCHIVE" }, actions);
    }

    [Fact]
    public async Task Ten_thousand_lines_are_saved_in_batches_read_in_pages_and_compared()
    {
        var (admin, director, qs, project, m3) = await SetupAsync();
        var file = await qs.OkAsync(qs.PostAsync<EstimateFileDetail>("/api/estimate-files", new { fileName = "Dự toán lớn", fileType = "CONTRACT", projectId = project.Id }));
        var boqId = file.Versions.Single().BoqId;
        var revision = (await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{boqId}/sheet"))).ContentRevision;
        var sw = Stopwatch.StartNew();
        decimal expected = 0;
        for (var batch = 0; batch < 2; batch++)
        {
            var rows = new List<object> { Row($"s{batch}", $"{batch + 1}", "SECTION", $"Hạng mục {batch + 1}", sort: batch * 10_000) };
            for (var i = 1; i < 5000; i++)
            {
                var qty = 1m + i % 97 / 10m;
                var price = 10_000m + i % 13 * 1_000m;
                expected += Math.Round(qty * price, 4);
                rows.Add(Row($"r{batch}-{i}", $"{batch + 1}.{i}", "WORK", $"Công tác {batch + 1}.{i}", m3, qty, price, batch * 10_000 + i, parentKey: $"s{batch}"));
            }
            var r = await qs.OkAsync(qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch", new { baseRevision = revision, upserts = rows }));
            revision = r.ContentRevision;
            Assert.Equal(5000, r.Keys.Count);
        }
        var saveTime = sw.Elapsed;
        sw.Restart();
        var sheet = await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{boqId}/sheet"));
        var readTime = sw.Elapsed;
        Assert.Equal(10_000, sheet.Total);
        Assert.Equal(10_000, sheet.Rows.Count);
        Assert.Equal(expected, sheet.TotalAmount);
        Assert.Equal(expected, sheet.Rows.Where(r => r.ItemType != "SECTION").Sum(r => r.Amount));
        var page = await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{boqId}/sheet?offset=9990&limit=50"));
        Assert.Equal((10_000, 10), (page.Total, page.Rows.Count));
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.GetAsync<BoqSheet>($"/api/boqs/{boqId}/sheet?limit=0")).Status);
        // too many lines in one batch
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch",
            new { baseRevision = revision, upserts = Enumerable.Range(0, 5001).Select(i => Row($"z{i}", $"Z{i}", "WORK", "z", m3, 1, 1)).ToList() })).Status);
        // 2 500 changed prices in one batch, then version 2 and a full comparison
        sw.Restart();
        var updates = sheet.Rows.Where(r => r.ItemType == "WORK").Take(2500).Select(r => Upd(r, price: r.UnitPrice + 1)).ToList();
        var upd = await qs.OkAsync(qs.PostAsync<BoqBatchResult>($"/api/boqs/{boqId}/items/batch", new { baseRevision = revision, upserts = updates }));
        var updateTime = sw.Elapsed;
        Assert.Equal(2500, upd.Rows.Count);
        var delta = sheet.Rows.Where(r => r.ItemType == "WORK").Take(2500).Sum(r => r.Quantity);
        Assert.Equal(expected + delta, upd.TotalAmount);
        await EstimateReview.ApproveVersionAsync(qs, director, boqId);
        sw.Restart();
        // a version inside a dossier keeps the dossier's type
        Assert.True((await qs.PostAsync<BoqDetail>($"/api/boqs/{boqId}/versions", new { boqType = "TENDER" })).Error!.Details!.ContainsKey("boqType"));
        var v2 = await qs.OkAsync(qs.PostAsync<BoqDetail>($"/api/boqs/{boqId}/versions", new { revisionNote = "v2" }));
        var cmp = await qs.OkAsync(qs.GetAsync<BoqCompareResult>($"/api/boqs/{boqId}/compare/{v2.Id}"));
        var versionTime = sw.Elapsed;
        Assert.Equal((0, 0, 0, 9998), (cmp.Added, cmp.Removed, cmp.Changed, cmp.Same));
        output.WriteLine($"save 10k: {saveTime.TotalSeconds:F1}s · read 10k: {readTime.TotalSeconds:F1}s · update 2.5k: {updateTime.TotalSeconds:F1}s · version+compare: {versionTime.TotalSeconds:F1}s");
        Assert.True(saveTime < TimeSpan.FromSeconds(60), $"saving 10 000 lines took {saveTime}");
        Assert.True(readTime < TimeSpan.FromSeconds(10), $"reading 10 000 lines took {readTime}");
    }
}
