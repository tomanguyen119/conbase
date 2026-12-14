using System.Net;
using System.Text.Json;
using Conbase.Application.Analytics;
using Conbase.Application.Analytics.Semantic;
using Conbase.Application.Finance;
using Conbase.Application.Estimates;
using Conbase.Application.Projects;
using Conbase.Application.Purchasing;
using Conbase.Tests.Infrastructure;
using Dapper;

namespace Conbase.Tests.Integration;

/// <summary>Report Studio phase 1: semantic layer – numbers equal the source documents, permissions are checked per run, formulas are versioned.</summary>
[Collection("api")]
public class SemanticLayerTests(ConbaseFactory f)
{
    internal sealed record World(ProjectDetail A, ProjectDetail B, ApiClient Admin, ApiClient Director, ApiClient Pm, long CostCodeId, string CostCode, long MaterialId);

    internal static object? Cell(SemanticResult r, object?[] row, string key)
    {
        var i = r.Columns.ToList().FindIndex(c => c.Key == key);
        Assert.True(i >= 0, $"column {key} missing");
        var v = (JsonElement?)row[i];
        return v is null || v.Value.ValueKind == JsonValueKind.Null ? null : v.Value.ValueKind == JsonValueKind.Number ? v.Value.GetDecimal() : v.Value.ToString();
    }

    private static object?[] Row(SemanticResult r, string projectCode) => r.Rows.Single(x => Cell(r, x, "PROJECT") as string == projectCode);

    private static Task<ApiClient.Result<SemanticResult>> Run(ApiClient api, object query) => api.PostAsync<SemanticResult>("/api/studio/query", query);

    /// <summary>
    /// A (active, PM = pm): approved budget 80M on cost code CC; PO 1000 × 60 000 on CC (60M) + PO 100 × 60 000 without cost code (6M).
    /// B: PO 10 × 1 000 000 (10M), no budget. Everything through the business APIs and approvals – no inserted numbers.
    /// </summary>
    internal static async Task<World> WorldAsync(ConbaseFactory f)
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var a = await Fin.ActiveProjectAsync(f, admin, director);
        var investor = await TestData.CreateInvestorAsync(admin);
        var b = await TestData.CreateProjectAsync(admin, investor.Id);
        var cc = await admin.OkAsync(admin.PostAsync<CostCodeDto>("/api/boqs/cost-codes", new { costCode = TestData.Unique("SL"), costName = "Bê tông móng", costElement = "MATERIAL" }));
        var budget = await admin.OkAsync(admin.PostAsync<BudgetDetail>($"/api/projects/{a.Id}/budgets", null));
        budget = await admin.OkAsync(admin.PutAsync<BudgetDetail>($"/api/budgets/{budget.Id}", new
        {
            lines = new object[] { new { costCodeId = cc.Id, description = "Bê tông móng", amount = 80_000_000m } }, rowVersion = budget.RowVersion,
        }));
        budget = await admin.OkAsync(admin.PostAsync<BudgetDetail>($"/api/budgets/{budget.Id}/submit", null));
        await Commercial.ApproveAsync(director, budget.WorkflowInstanceId!.Value);

        var cement = await Commercial.ActiveMaterialAsync(admin, "Xi măng " + TestData.Unique("SL"));
        var (supplier, _) = await Commercial.SupplierAsync(f, admin, "NCC ngữ nghĩa " + TestData.Unique("S"));
        var po = await admin.OkAsync(admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = a.Id, supplierPartnerId = supplier.PartnerId, currencyCode = "VND",
            lines = new[] { new { materialId = cement.Id, quantity = 1_000m, unitPrice = 60_000m, vatRate = 10m, costCodeId = (long?)cc.Id } },
        }));
        po = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/submit", null));
        await Commercial.ApproveAsync(director, po.WorkflowInstanceId!.Value);
        await Ops.ApprovedPoAsync(admin, director, a.Id, supplier.PartnerId, cement.Id, 100m, 60_000m);
        await Ops.ApprovedPoAsync(admin, director, b.Id, supplier.PartnerId, cement.Id, 10m, 1_000_000m);

        var pmUser = await TestData.CreateUserAsync(f, admin, "spm", [("PROJECT_MANAGER", "PROJECT", a.Id)]);
        return new World(a, b, admin, director, await f.LoginAsync(pmUser.UserName, TestData.Password), cc.Id, cc.CostCode, cement.Id);
    }

    private static object ByProject(World w, string[] measures, object[]? dims = null, object[]? filters = null) => new
    {
        measures,
        dimensions = dims ?? [new { dimension = "PROJECT" }],
        filters = (filters ?? []).Append(new { dimension = "PROJECT", op = "IN", values = new[] { w.A.ProjectCode, w.B.ProjectCode } }).ToArray(),
    };

    [Fact]
    public async Task Cross_source_measures_match_the_documents_and_totals_are_ratios_of_totals()
    {
        var w = await WorldAsync(f);
        var r = await w.Admin.OkAsync(Run(w.Admin, ByProject(w, ["COST_COMMITTED", "BUDGET_APPROVED", "COMMITTED_VS_BUDGET_PCT", "PO_VALUE", "PROJECT_COUNT"])));
        Assert.Equal(2, r.Rows.Count);
        var a = Row(r, w.A.ProjectCode);
        var b = Row(r, w.B.ProjectCode);
        Assert.Equal(66_000_000m, Cell(r, a, "COST_COMMITTED"));          // excl. VAT, both POs
        Assert.Equal(80_000_000m, Cell(r, a, "BUDGET_APPROVED"));
        Assert.Equal(82.5m, Cell(r, a, "COMMITTED_VS_BUDGET_PCT"));
        Assert.Equal(66_000_000m, Cell(r, a, "PO_VALUE"));
        Assert.Equal(w.A.ProjectName, Cell(r, a, "PROJECT__label"));
        Assert.Equal(10_000_000m, Cell(r, b, "COST_COMMITTED"));
        Assert.Equal(0m, Cell(r, b, "BUDGET_APPROVED"));                   // null rule ZERO
        Assert.Null(Cell(r, b, "COMMITTED_VS_BUDGET_PCT"));                // no budget → not computable, never 0 or ∞
        // totals from separate queries: 76 / 80 – not the average of 82.5 % and "empty"
        Assert.Equal(76_000_000m, Cell(r, r.Totals!, "COST_COMMITTED"));
        Assert.Equal(95m, Cell(r, r.Totals!, "COMMITTED_VS_BUDGET_PCT"));
        Assert.Equal(2m, Cell(r, r.Totals!, "PROJECT_COUNT"));
        Assert.Contains(r.Warnings, x => x.Contains("Tỷ lệ cam kết so với ngân sách") && x.Contains("1/2"));

        // reproducible against the reporting views themselves
        using var db = f.OpenDb();
        var ledger = await db.ExecuteScalarAsync<decimal>("""
            SELECT SUM(Amount) FROM rpt.vw_ProjectLedger WHERE ProjectCode IN @codes AND Category = N'COST' AND Stage = N'COMMITTED'
            """, new { codes = new[] { w.A.ProjectCode, w.B.ProjectCode } });
        Assert.Equal(ledger, Cell(r, r.Totals!, "COST_COMMITTED"));
        var again = await w.Admin.OkAsync(Run(w.Admin, ByProject(w, ["COST_COMMITTED", "BUDGET_APPROVED", "COMMITTED_VS_BUDGET_PCT", "PO_VALUE", "PROJECT_COUNT"])));
        Assert.Equal(JsonSerializer.Serialize(r.Rows), JsonSerializer.Serialize(again.Rows));

        // lineage explains every number: source, aggregate, fixed filters, formula, version
        var lineage = r.Lineage.Single(l => l.MeasureCode == "COST_COMMITTED");
        Assert.Equal(("PROJECT_LEDGER", "SUM", 1), (lineage.SourceCode, lineage.Aggregate, lineage.Version));
        Assert.Contains(lineage.Filters, x => x.Contains("COMMITTED"));
        var formula = r.Lineage.Single(l => l.MeasureCode == "COMMITTED_VS_BUDGET_PCT");
        Assert.Equal(["BUDGET_APPROVED", "COST_COMMITTED"], formula.BaseMeasures.Order());

        // a dimension the ledger does not carry is reached through the approved ledger → project relationship
        var status = await w.Admin.OkAsync(Run(w.Admin, ByProject(w, ["COST_COMMITTED"], [new { dimension = "PROJECT_STATUS" }])));
        Assert.Equal(66_000_000m, Cell(status, status.Rows.Single(x => Cell(status, x, "PROJECT_STATUS") as string == "ACTIVE"), "COST_COMMITTED"));
        Assert.Equal(76_000_000m, status.Rows.Sum(x => (decimal)Cell(status, x, "COST_COMMITTED")!));
        var onlyActive = await w.Admin.OkAsync(Run(w.Admin, ByProject(w, ["COST_COMMITTED"], [], [new { dimension = "PROJECT_STATUS", op = "EQ", value = "ACTIVE" }])));
        Assert.Equal(66_000_000m, Cell(onlyActive, onlyActive.Rows.Single(), "COST_COMMITTED"));

        // cost code: budget and commitments side by side; the PO without cost code stays visible as an empty key
        var byCc = await w.Admin.OkAsync(Run(w.Admin, new
        {
            measures = new[] { "BUDGET_APPROVED", "COST_COMMITTED" }, dimensions = new[] { new { dimension = "COST_CODE" } },
            filters = new[] { new { dimension = "PROJECT", op = "EQ", value = w.A.ProjectCode } },
        }));
        var ccRow = byCc.Rows.Single(x => Cell(byCc, x, "COST_CODE") as string == w.CostCode);
        Assert.Equal((80_000_000m, 60_000_000m), ((decimal)Cell(byCc, ccRow, "BUDGET_APPROVED")!, (decimal)Cell(byCc, ccRow, "COST_COMMITTED")!));
        Assert.Equal(6_000_000m, Cell(byCc, byCc.Rows.Single(x => Cell(byCc, x, "COST_CODE") is null), "COST_COMMITTED"));

        // weighted average purchase price (amount / quantity), not the mean of unit prices
        var price = await w.Admin.OkAsync(Run(w.Admin, new
        {
            measures = new[] { "PO_LINE_QTY", "PO_LINE_AMOUNT", "AVG_PURCHASE_PRICE" }, dimensions = new[] { new { dimension = "PROJECT" } },
            filters = new[] { new { dimension = "PROJECT", op = "IN", values = new[] { w.A.ProjectCode, w.B.ProjectCode } } },
        }));
        Assert.Equal(1_110m, Cell(price, price.Totals!, "PO_LINE_QTY"));
        Assert.Equal(Math.Round(76_000_000m / 1_110m, 6), Cell(price, price.Totals!, "AVG_PURCHASE_PRICE"));
        Assert.Equal(60_000m, Cell(price, Row(price, w.A.ProjectCode), "AVG_PURCHASE_PRICE"));
    }

    [Fact]
    public async Task Permissions_scope_and_sensitive_fields_are_checked_when_the_query_runs()
    {
        var w = await WorldAsync(f);
        // project manager of A: only A, even when asking for both
        var pm = await w.Pm.OkAsync(Run(w.Pm, ByProject(w, ["COST_COMMITTED", "BUDGET_APPROVED"])));
        Assert.Equal([w.A.ProjectCode], pm.Rows.Select(x => Cell(pm, x, "PROJECT") as string));
        Assert.Equal(66_000_000m, Cell(pm, pm.Totals!, "COST_COMMITTED"));

        // no right on the payables source → refused, not an empty / partial answer
        var denied = await Run(w.Pm, ByProject(w, ["COST_COMMITTED", "PAYABLE_OPEN"]));
        Assert.Equal(HttpStatusCode.Forbidden, denied.Status);

        // unit price is sensitive by default: the PM (no rpt.sensitive.view) can neither show nor filter on it
        var unit = await w.Pm.PostAsync<QueryResult>("/api/analytics/query", new
        {
            sourceCode = "PO_LINE", query = new { columns = new object[] { new { field = "poNo" }, new { field = "unitPrice", aggregate = "MAX" } } },
        });
        Assert.Equal(HttpStatusCode.Forbidden, unit.Status);
        var byFilter = await w.Pm.PostAsync<QueryResult>("/api/analytics/query", new
        {
            sourceCode = "PO_LINE", query = new { columns = new object[] { new { field = "poNo" } }, filters = new object[] { new { field = "unitPrice", op = "GT", value = "0" } } },
        });
        Assert.Equal(HttpStatusCode.Forbidden, byFilter.Status);
        Assert.Equal(HttpStatusCode.OK, (await w.Director.PostAsync<QueryResult>("/api/analytics/query", new
        {
            sourceCode = "PO_LINE", query = new { columns = new object[] { new { field = "poNo" }, new { field = "unitPrice", aggregate = "MAX" } } },
        })).Status);

        // a tenant policy can make another field sensitive; it applies at once to existing measures and is audited
        var model = await w.Admin.OkAsync(w.Admin.GetAsync<SemanticModelDto>("/api/studio/model"));
        var amount = model.Sources.Single(s => s.SourceCode == "PO_LINE").Fields.Single(x => x.FieldCode == "amount");
        Assert.False(amount.Sensitive);
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Pm.PutAsync<ModelFieldDto>($"/api/studio/model/fields/{amount.Id}/policy", new { isSensitive = true })).Status);
        try
        {
            var set = await w.Admin.OkAsync(w.Admin.PutAsync<ModelFieldDto>($"/api/studio/model/fields/{amount.Id}/policy", new { isSensitive = true, note = "Giá trị mua hàng" }));
            Assert.True(set is { Sensitive: true, HasTenantPolicy: true, SensitiveDefault: false });
            Assert.Equal(HttpStatusCode.Forbidden, (await Run(w.Pm, ByProject(w, ["PO_LINE_AMOUNT"]))).Status);
            Assert.Equal(HttpStatusCode.OK, (await Run(w.Director, ByProject(w, ["PO_LINE_AMOUNT"]))).Status);
        }
        finally
        {
            await w.Admin.OkAsync(w.Admin.PutAsync<ModelFieldDto>($"/api/studio/model/fields/{amount.Id}/policy", new { isSensitive = (bool?)null }));
        }
        Assert.Equal(HttpStatusCode.OK, (await Run(w.Pm, ByProject(w, ["PO_LINE_AMOUNT"]))).Status);
        using var db = f.OpenDb();
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'rpt.DataSourceField' AND EntityId = @id", new { id = amount.Id }) >= 2);

        // someone without any report permission gets nothing
        var eng = await TestData.CreateUserAsync(f, w.Admin, "seng", [("SITE_ENGINEER", "TENANT", null)]);
        var engApi = await f.LoginAsync(eng.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await engApi.GetAsync<SemanticModelDto>("/api/studio/model")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await Run(engApi, ByProject(w, ["PROJECT_COUNT"]))).Status);

        // every execution is logged with its outcome, including refusals
        var log = await db.QueryAsync<string>("SELECT TOP 20 Outcome FROM rpt.QueryLog ORDER BY Id DESC");
        Assert.Contains("DENIED", log);
        Assert.Contains("OK", log);
    }

    [Fact]
    public async Task Queries_are_validated_against_the_model_and_never_reach_sql_as_text()
    {
        var w = await WorldAsync(f);
        async Task Bad(object q, string? expect = null)
        {
            var r = await Run(w.Admin, q);
            Assert.True(r.Status == HttpStatusCode.BadRequest, $"expected 400 for {JsonSerializer.Serialize(q)}, got {(int)r.Status}: {r.Body}");
            if (expect is not null) Assert.Contains(expect, r.Body);
        }
        await Bad(new { measures = Array.Empty<string>() });
        await Bad(new { measures = new[] { "COST_ACTUAL; DROP TABLE core.Tenant" } });
        await Bad(new { measures = new[] { "COST_ACTUAL" }, dimensions = new[] { new { dimension = "NO_SUCH" } } });
        await Bad(new { measures = new[] { "COST_ACTUAL" }, dimensions = new[] { new { dimension = "TIME", bucket = "WEEK; --" } } });
        await Bad(new { measures = new[] { "COST_ACTUAL" }, dimensions = new[] { new { dimension = "PROJECT", bucket = "MONTH" } } });
        await Bad(new { measures = new[] { "COST_ACTUAL" }, filters = new[] { new { dimension = "PROJECT", op = "OR 1=1", value = "x" } } });
        // a filter that cannot be honoured is an error, never silently dropped: the project average progress has no cost code
        await Bad(new { measures = new[] { "PROJECT_AVG_PROGRESS" }, filters = new[] { new { dimension = "COST_CODE", op = "EQ", value = w.CostCode } } }, "Không phân tích được");
        // averages are not re-aggregated through a relationship
        await Bad(new { measures = new[] { "PROJECT_AVG_PROGRESS" }, dimensions = new[] { new { dimension = "MATERIAL" } } }, "Không phân tích được");
        // a hostile value is only a parameter
        var r = await w.Admin.OkAsync(Run(w.Admin, new { measures = new[] { "COST_COMMITTED" }, filters = new[] { new { dimension = "PROJECT", op = "EQ", value = "x' OR 1=1 --" } } }));
        Assert.Equal(0m, Cell(r, r.Rows.Single(), "COST_COMMITTED"));
    }

    [Fact]
    public async Task Formula_registry_is_validated_versioned_audited_and_tenant_owned()
    {
        var w = await WorldAsync(f);
        var code = TestData.Unique("KPI_").Replace("-", "_");
        object Formula(string expr, string? rv = null, string? note = null) => new
        {
            measureCode = code, displayName = "Tỷ lệ cam kết nội bộ", description = "Chi phí cam kết so với ngân sách được duyệt, dùng cho báo cáo tuần.",
            kind = "FORMULA", expression = expr, unit = "PERCENT", decimalPlaces = 1, nullRule = "NULL", rowVersion = rv, changeNote = note,
        };
        // only model managers
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Pm.PostAsync<ModelMeasureDto>("/api/studio/model/measures", Formula("[COST_COMMITTED]"))).Status);

        // the checker explains errors with a position and never executes anything
        async Task Invalid(string expr, string expect)
        {
            var c = await w.Admin.OkAsync(w.Admin.PostAsync<FormulaCheckResult>("/api/studio/model/formulas/check", new { expression = expr }));
            Assert.False(c.Valid, expr);
            Assert.Contains(expect, c.Error);
        }
        await Invalid("[COST_COMMITTED] +", "kết thúc");
        await Invalid("EXEC([COST_COMMITTED])", "không được hỗ trợ");
        await Invalid("[NOT_A_MEASURE] * 2", "không tồn tại");
        await Invalid("[cost_committed]", "không hợp lệ");
        await Invalid("1; DROP TABLE x", "không được phép");
        await Invalid("DIVIDE([COST_COMMITTED])", "2 tham số");
        var ok = await w.Admin.OkAsync(w.Admin.PostAsync<FormulaCheckResult>("/api/studio/model/formulas/check", new { expression = "PCT([GROSS_PROFIT], [REVENUE_RECOGNIZED])" }));
        Assert.True(ok.Valid);
        Assert.Equal(["COST_ACTUAL", "REVENUE_RECOGNIZED"], ok.BaseMeasures.Order());

        var m = await w.Admin.OkAsync(w.Admin.PostAsync<ModelMeasureDto>("/api/studio/model/measures", Formula("DIVIDE([COST_COMMITTED], [BUDGET_APPROVED]) * 100")));
        Assert.Equal((1, false, "ACTIVE"), (m.Version, m.IsSystem, m.Status));
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Admin.PostAsync<ModelMeasureDto>("/api/studio/model/measures", Formula("[COST_COMMITTED]"))).Status); // duplicate code

        var r = await w.Admin.OkAsync(Run(w.Admin, ByProject(w, [code])));
        Assert.Equal(82.5m, Cell(r, Row(r, w.A.ProjectCode), code));

        // a new version changes the number from now on and keeps the old definition
        m = await w.Admin.OkAsync(w.Admin.PutAsync<ModelMeasureDto>($"/api/studio/model/measures/{m.Id}", Formula("ROUND(PCT([COST_COMMITTED], [BUDGET_APPROVED]), 0)", m.RowVersion, "Làm tròn")));
        Assert.Equal(2, m.Version);
        r = await w.Admin.OkAsync(Run(w.Admin, ByProject(w, [code])));
        Assert.Equal(83m, Cell(r, Row(r, w.A.ProjectCode), code));
        Assert.Equal(2, r.Lineage.Single(l => l.MeasureCode == code).Version);
        var versions = await w.Admin.OkAsync(w.Admin.GetAsync<List<MeasureVersionDto>>($"/api/studio/model/measures/{m.Id}/versions"));
        Assert.Equal([2, 1], versions.Select(v => v.Version));
        Assert.Contains("DIVIDE", versions[1].Definition.GetProperty("expression").GetString());
        // stale row version → conflict, nothing changes
        Assert.Equal(HttpStatusCode.Conflict, (await w.Admin.PutAsync<ModelMeasureDto>($"/api/studio/model/measures/{m.Id}", Formula("[COST_COMMITTED]", Convert.ToBase64String(new byte[8])))).Status);

        // cycles are refused: a second formula using the first, then the first pointing back
        var code2 = code + "_X";
        var m2 = await w.Admin.OkAsync(w.Admin.PostAsync<ModelMeasureDto>("/api/studio/model/measures", new
        {
            measureCode = code2, displayName = "Biến thể", description = "Chỉ số phụ dùng chỉ số trên để kiểm tra vòng lặp.", kind = "FORMULA",
            expression = $"[{code}] + 1", unit = "NUMBER", nullRule = "NULL",
        }));
        var cycle = await w.Admin.PutAsync<ModelMeasureDto>($"/api/studio/model/measures/{m.Id}", Formula($"[{code2}] * 2", m.RowVersion));
        Assert.Equal(HttpStatusCode.BadRequest, cycle.Status);
        Assert.Contains("vòng lặp", cycle.Body);
        Assert.Contains("chính nó", (await w.Admin.PutAsync<ModelMeasureDto>($"/api/studio/model/measures/{m.Id}", Formula($"[{code}]", m.RowVersion))).Body);

        // in use by another formula → cannot be retired; system measures are read-only
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Admin.PostAsync<ModelMeasureDto>($"/api/studio/model/measures/{m.Id}/status", new { active = false, rowVersion = m.RowVersion })).Status);
        m2 = await w.Admin.OkAsync(w.Admin.PostAsync<ModelMeasureDto>($"/api/studio/model/measures/{m2.Id}/status", new { active = false, rowVersion = m2.RowVersion }));
        Assert.Equal("RETIRED", m2.Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Run(w.Admin, ByProject(w, [code2]))).Status);
        var model = await w.Admin.OkAsync(w.Admin.GetAsync<SemanticModelDto>("/api/studio/model"));
        var system = model.Measures.Single(x => x.MeasureCode == "COST_ACTUAL");
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Admin.PutAsync<ModelMeasureDto>($"/api/studio/model/measures/{system.Id}", new
        {
            measureCode = "COST_ACTUAL", displayName = "x", description = "Thử sửa chỉ số hệ thống – phải bị từ chối.", kind = "FORMULA", expression = "1", unit = "MONEY",
            rowVersion = system.RowVersion,
        })).Status);

        // base measures use the same whitelist as reports; sensitive fields need the sensitive permission
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Admin.PostAsync<ModelMeasureDto>("/api/studio/model/measures", new
        {
            measureCode = code + "_B", displayName = "Sai", description = "Trường không có trong danh mục nguồn dữ liệu.", kind = "BASE", sourceCode = "PROJECT_LEDGER",
            fieldCode = "Amount]) FROM core.AppUser --", aggregate = "SUM", unit = "MONEY",
        })).Status);
        var baseM = await w.Admin.OkAsync(w.Admin.PostAsync<ModelMeasureDto>("/api/studio/model/measures", new
        {
            measureCode = code + "_C", displayName = "Cam kết vật tư", description = "Chi phí cam kết từ đơn mua hàng (nguồn PO) trên sổ dự án.", kind = "BASE",
            sourceCode = "PROJECT_LEDGER", fieldCode = "amount", aggregate = "SUM", unit = "MONEY",
            filters = new object[] { new { field = "category", op = "EQ", value = "COST" }, new { field = "stage", op = "EQ", value = "COMMITTED" } },
        }));
        r = await w.Admin.OkAsync(Run(w.Admin, ByProject(w, [baseM.MeasureCode, "COST_COMMITTED"])));
        Assert.Equal(Cell(r, r.Totals!, "COST_COMMITTED"), Cell(r, r.Totals!, baseM.MeasureCode));

        // tenant isolation: another tenant's measure with the same code space is invisible and unusable
        using var db = f.OpenDb();
        var foreign = await db.ExecuteScalarAsync<long>("""
            INSERT rpt.Measure (TenantId, MeasureCode, DisplayName, Description, Kind, Expression, Unit, NullRule, Version, Status, IsSystem)
            OUTPUT INSERTED.Id VALUES (987654, N'FOREIGN_KPI', N'Khác', N'Chỉ số của doanh nghiệp khác', N'FORMULA', N'1', N'NUMBER', N'NULL', 1, N'ACTIVE', 0)
            """);
        try
        {
            model = await w.Admin.OkAsync(w.Admin.GetAsync<SemanticModelDto>("/api/studio/model"));
            Assert.DoesNotContain(model.Measures, x => x.MeasureCode == "FOREIGN_KPI");
            Assert.Equal(HttpStatusCode.BadRequest, (await Run(w.Admin, ByProject(w, ["FOREIGN_KPI"]))).Status);
            Assert.Equal(HttpStatusCode.NotFound, (await w.Admin.GetAsync<List<MeasureVersionDto>>($"/api/studio/model/measures/{foreign}/versions")).Status);
        }
        finally { await db.ExecuteAsync("DELETE rpt.Measure WHERE Id = @foreign", new { foreign }); }
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'rpt.Measure' AND EntityId = @id", new { id = m.Id }) >= 2);
    }
}
