using System.Net;
using System.Net.Http.Headers;
using Conbase.Application.AiOs;
using Conbase.Application.Carbon;
using Conbase.Application.Documents;
using Conbase.Application.Equipment;
using Conbase.Application.Inventory;
using Conbase.Application.Projects;
using Conbase.Infrastructure.Jobs;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// S7 – Sustainability &amp; Carbon through the real API and database: the mandatory "carbon emission without a factor" case (not calculated, never zero,
/// listed as a gap), recalculation when a factor is added / retired, unit conversion, material and fuel taken from posted stock documents and equipment
/// logs without double counting, Scope 1 / 3 by ownership, verification by someone other than the author with a document, permission and project
/// scope, rule-based anomalies, draft ESG report, scheduled run and the read-only agent template.
/// Each test uses its own sub-type / material codes so factors of other tests never apply.
/// </summary>
[Collection("api")]
public class CarbonTests(ConbaseFactory f)
{
    private static readonly byte[] Pdf = "%PDF-1.7\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF"u8.ToArray();
    private static string Today => DateTime.UtcNow.AddHours(7).ToString("yyyy-MM-dd");

    private async Task<ApiClient> AsAsync(ApiClient admin, string prefix, params (string Role, string Scope, long? ProjectId)[] roles)
    {
        var u = await TestData.CreateUserAsync(f, admin, prefix, roles);
        return await f.LoginAsync(u.UserName, TestData.Password);
    }

    private static async Task<DocumentDetail> DocAsync(ApiClient api, long? projectId, string title = "Hóa đơn điện")
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Pdf);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", "chung-tu.pdf");
        form.Add(new StringContent(title), "title");
        form.Add(new StringContent("OTHER"), "category");
        form.Add(new StringContent("INTERNAL"), "confidentiality");
        if (projectId is not null) form.Add(new StringContent(projectId.Value.ToString()), "projectId");
        return await api.OkAsync(api.SendFormAsync<DocumentDetail>("/api/documents", form));
    }

    private static object Factor(string code, string type, string unit, decimal value, string? sub = null, string? fuel = null, long? materialId = null,
        long? categoryId = null, string validFrom = "2020-01-01", long? supersedesId = null) => new
    {
        factorCode = code, name = "Hệ số thử " + code, activityType = type, materialId, materialCategoryId = categoryId, fuelType = fuel, subType = sub, unit, value,
        gasBasis = "CO2E", source = "Tài liệu nguồn do doanh nghiệp cung cấp (dữ liệu kiểm thử)", sourceYear = 2024, versionLabel = "v1",
        method = "Phát thải = dữ liệu hoạt động × hệ số", boundary = type == "MATERIAL" ? "CRADLE_TO_GATE" : type == "FUEL" ? "COMBUSTION" : "OTHER",
        validFrom, supersedesId,
    };

    private static Task<ActivityDetail> ActivityAsync(ApiClient api, long projectId, object body) =>
        api.OkAsync(api.PostAsync<ActivityDetail>($"/api/projects/{projectId}/carbon-activities", body));

    private static Task<DashboardDto> DashboardAsync(ApiClient api, long projectId) =>
        api.OkAsync(api.GetAsync<DashboardDto>($"/api/projects/{projectId}/sustainability-dashboard"));

    [Fact]
    public async Task Carbon_emission_without_a_factor_is_not_calculated_never_zero_and_is_recalculated_when_a_factor_is_configured()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var esg = await AsAsync(admin, "esg", ("ESG_OFFICER", "COMPANY", null));
        var sub = TestData.Unique("GRID").ToUpperInvariant().Replace("-", "_");

        // no factors are pre-installed: the record stays "missing factor" with no value
        var a = await ActivityAsync(esg, project.Id, new
        {
            activityType = "ELECTRICITY", activityDate = Today, quantity = 2500m, unit = "KWH", subType = sub, dataQuality = "ESTIMATED", description = "Điện công trường",
        });
        Assert.Equal((CarbonValues.MissingFactor, (decimal?)null, (byte)2, "S2_SITE_ELECTRICITY"), (a.Activity.CalcStatus, a.Activity.EmissionKg, a.Activity.Scope, a.Activity.ScopeCategory));
        Assert.Contains("không tính bằng 0", a.Activity.CalcNote);
        Assert.StartsWith("CA", a.Activity.RecordNo);
        Assert.Empty(a.History);
        var d = await DashboardAsync(esg, project.Id);
        Assert.Equal(0m, d.TotalKg);
        Assert.Empty(d.ByScope); // nothing is summed: the gap is reported instead
        Assert.Equal((1, 0, 1), (d.Completeness.Total, d.Completeness.Calculated, d.Completeness.NotCalculated));
        var gap = Assert.Single(d.MissingFactors);
        Assert.Equal((sub, 1, 2500m), (gap.KeyName, gap.Records, gap.Quantity));
        Assert.Contains(d.Assumptions, x => x.Contains("chưa tính được"));
        Assert.Contains("không phải tuyên bố đạt chứng nhận", d.Disclaimer);
        Assert.Empty(await esg.OkAsync(esg.GetAsync<IReadOnlyList<EmissionRecordDto>>($"/api/projects/{project.Id}/carbon-emissions")));

        // validation: material only from stock documents, measured data needs a document, required factor attributes
        Assert.Equal(HttpStatusCode.BadRequest, (await esg.PostAsync<ActivityDetail>($"/api/projects/{project.Id}/carbon-activities", new
        {
            activityType = "MATERIAL", activityDate = Today, quantity = 1m, unit = "KG", subType = "X",
        })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await esg.PostAsync<ActivityDetail>($"/api/projects/{project.Id}/carbon-activities", new
        {
            activityType = "ELECTRICITY", activityDate = Today, quantity = 1m, unit = "KWH", subType = sub, dataQuality = "MEASURED",
        })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await esg.PostAsync<ActivityDetail>($"/api/projects/{project.Id}/carbon-activities", new
        {
            activityType = "ELECTRICITY", activityDate = Today, quantity = 0m, unit = "KWH", subType = sub,
        })).Status);
        var noSource = await esg.PostAsync<FactorDto>("/api/esg/emission-factors", new { factorCode = TestData.Unique("EF"), name = "x", activityType = "ELECTRICITY", subType = sub, unit = "KWH", value = 0.5m });
        Assert.Equal(HttpStatusCode.BadRequest, noSource.Status);

        // configuring the factor (per MWh) recalculates: 2 500 kWh = 2.5 MWh × 680 kg
        var code = TestData.Unique("EF").ToUpperInvariant();
        var factor = await esg.OkAsync(esg.PostAsync<FactorDto>("/api/esg/emission-factors", Factor(code, "ELECTRICITY", "MWH", 680m, sub: sub)));
        Assert.Equal((CarbonValues.Unverified, "ACTIVE", 1), (factor.VerificationStatus, factor.Status, factor.UsedBy));
        var calc = await esg.OkAsync(esg.GetAsync<ActivityDetail>($"/api/carbon-activities/{a.Activity.Id}"));
        Assert.Equal((CarbonValues.Calculated, (decimal?)1700m, (long?)factor.Id), (calc.Activity.CalcStatus, calc.Activity.EmissionKg, calc.Activity.FactorId));
        var h = Assert.Single(calc.History);
        Assert.Equal((0.001m, 680m, "MWH", true), (h.ConversionFactor, h.FactorValue, h.FactorUnit, h.IsCurrent));
        Assert.Equal(1700m, (await DashboardAsync(esg, project.Id)).TotalKg);
        Assert.Single(await esg.OkAsync(esg.GetAsync<IReadOnlyList<EmissionRecordDto>>($"/api/projects/{project.Id}/carbon-emissions")));

        // a second factor for the same key and period is refused; a superseding one takes over from its date
        Assert.Equal(HttpStatusCode.Conflict, (await esg.PostAsync<FactorDto>("/api/esg/emission-factors", Factor(TestData.Unique("EF"), "ELECTRICITY", "KWH", 0.7m, sub: sub))).Status);
        Assert.Equal("ESG_FACTOR_CODE_EXISTS", (await esg.PostAsync<FactorDto>("/api/esg/emission-factors", Factor(code, "ELECTRICITY", "KWH", 0.7m, sub: sub + "_B"))).Error!.Code);

        // a unit that cannot be converted exactly is reported, not guessed
        var km = await ActivityAsync(esg, project.Id, new { activityType = "ELECTRICITY", activityDate = Today, quantity = 10m, unit = "KM", subType = sub });
        Assert.Equal((CarbonValues.UnitMismatch, (decimal?)null), (km.Activity.CalcStatus, km.Activity.EmissionKg));

        // retiring the factor takes the value away again: back to "missing factor", history kept but no longer current
        var retired = await esg.OkAsync(esg.PostAsync<FactorDto>($"/api/esg/emission-factors/{factor.Id}/retire", new { reason = "Nguồn bị thu hồi" }));
        Assert.Equal("RETIRED", retired.Status);
        calc = await esg.OkAsync(esg.GetAsync<ActivityDetail>($"/api/carbon-activities/{a.Activity.Id}"));
        Assert.Equal((CarbonValues.MissingFactor, (decimal?)null), (calc.Activity.CalcStatus, calc.Activity.EmissionKg));
        Assert.False(Assert.Single(calc.History).IsCurrent);
        Assert.Equal(0m, (await DashboardAsync(esg, project.Id)).TotalKg);

        // audit trail of the factor lifecycle
        await using var db = f.OpenDb();
        var actions = (await db.QueryAsync<string>("SELECT Action FROM core.AuditLog WHERE EntityName = N'esg.EmissionFactor' AND EntityId = @id", new { id = factor.Id })).ToList();
        Assert.Contains("ESG_FACTOR_CREATE", actions);
        Assert.Contains("ESG_FACTOR_RETIRE", actions);
    }

    [Fact]
    public async Task Material_and_fuel_come_from_posted_documents_once_with_scope_by_ownership_and_verification_needs_another_person_and_a_document()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var esg = await AsAsync(admin, "esg1", ("ESG_OFFICER", "COMPANY", null));
        var checker = await AsAsync(admin, "esg2", ("ESG_OFFICER", "COMPANY", null));

        // material: receipt → issue 400 kg to the project → 50 kg returned from site
        var steel = await Commercial.ActiveMaterialAsync(admin, "Thép carbon");
        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho CT carbon");
        await Ops.DocAsync(admin, new { docType = "RECEIPT", warehouseId = site.Id, reason = "Tồn đầu kỳ", lines = new[] { new { materialId = steel.Id, quantity = 1000m, unitCost = 18_000m } } });
        await Ops.DocAsync(admin, new { docType = "ISSUE", warehouseId = site.Id, lines = new[] { new { materialId = steel.Id, quantity = 400m } } });
        await Ops.DocAsync(admin, new { docType = "RETURN_FROM_SITE", warehouseId = site.Id, lines = new[] { new { materialId = steel.Id, quantity = 50m } } });

        // fuel: an owned excavator and a rented crane on the project
        var (lessor, _) = await Commercial.SupplierAsync(f, admin, "Cho thuê thiết bị");
        var owned = await admin.OkAsync(admin.PostAsync<EquipmentDetail>("/api/equipment", new { equipmentName = "Máy xúc carbon", equipmentType = "MACHINE", ownershipType = "OWNED" }));
        var rented = await admin.OkAsync(admin.PostAsync<EquipmentDetail>("/api/equipment", new
        {
            equipmentName = "Cẩu thuê carbon", equipmentType = "MACHINE", ownershipType = "RENTED", ownerPartnerId = lessor.PartnerId,
        }));
        foreach (var e in new[] { owned, rented })
        {
            await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{e.Id}/assign", new { projectId = project.Id, fromDate = Today }));
        }
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{owned.Id}/usage", new { usageDate = Today, hours = 8m, fuelLiters = 120m }));
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{rented.Id}/usage", new { usageDate = Today, hours = 5m, fuelLiters = 40m }));

        var sync = await esg.OkAsync(esg.PostAsync<SyncResult>($"/api/projects/{project.Id}/carbon-sync", null));
        Assert.Equal((4, 0, 0), (sync.Added, sync.Updated, sync.Voided));
        Assert.Equal(0, sync.Calculated);
        var list = await esg.OkAsync(esg.GetAsync<PagedResult<ActivityDto>>($"/api/projects/{project.Id}/carbon-activities"));
        var issue = list.Items.Single(x => x.SourceType == "STOCK_ISSUE");
        var ret = list.Items.Single(x => x.SourceType == "STOCK_RETURN");
        Assert.Equal((400m, "KG", (byte)3, "S3_MATERIAL", CarbonValues.MissingFactor), (issue.Quantity, issue.Unit, issue.Scope, issue.ScopeCategory, issue.CalcStatus));
        Assert.Equal(-50m, ret.Quantity);
        var ownFuel = list.Items.Single(x => x.EquipmentId == owned.Id);
        var rentFuel = list.Items.Single(x => x.EquipmentId == rented.Id);
        Assert.Equal(((byte)1, "S1_EQUIPMENT_FUEL", CarbonValues.MissingData), (ownFuel.Scope, ownFuel.ScopeCategory, ownFuel.CalcStatus)); // no fuel type yet
        Assert.Equal(((byte)3, "S3_RENTED_EQUIPMENT"), (rentFuel.Scope, rentFuel.ScopeCategory));
        // ERP-derived records are corrected at their source, not here
        Assert.Equal("ESG_ACTIVITY_FROM_SOURCE", (await esg.PutAsync<ActivityDetail>($"/api/carbon-activities/{issue.Id}", new
        {
            activityType = "OTHER", activityDate = Today, quantity = 1m, unit = "KG", subType = "X",
        })).Error!.Code);

        // a second synchronisation never counts the same line or log twice
        var again = await esg.OkAsync(esg.PostAsync<SyncResult>($"/api/projects/{project.Id}/carbon-sync", null));
        Assert.Equal((0, 0, 0, 0), (again.Added, again.Updated, again.Voided, again.Changed));

        // factors: one for the steel's category (per tonne), one for the steel itself (per kg) which takes precedence, one for diesel
        var catFactor = await esg.OkAsync(esg.PostAsync<FactorDto>("/api/esg/emission-factors", Factor(TestData.Unique("EF"), "MATERIAL", "TAN", 2000m, categoryId: steel.CategoryId)));
        var matFactor = await esg.OkAsync(esg.PostAsync<FactorDto>("/api/esg/emission-factors", Factor(TestData.Unique("EF"), "MATERIAL", "KG", 1.85m, materialId: steel.Id)));
        // the equipment fuel types are set by someone with equipment rights; the logs are brought up to date
        Assert.Equal(HttpStatusCode.Forbidden, (await esg.PutAsync<EquipmentFuelDto>($"/api/esg/equipment/{owned.Id}/fuel-type", new { fuelType = "DIESEL" })).Status);
        foreach (var e in new[] { owned, rented })
            Assert.Equal("DIESEL", (await admin.OkAsync(admin.PutAsync<EquipmentFuelDto>($"/api/esg/equipment/{e.Id}/fuel-type", new { fuelType = "DIESEL" }))).FuelType);
        var diesel = TestData.Unique("EF");
        await using (var db = f.OpenDb())
        {
            // retire diesel factors other tests may have created in this company so the expected numbers do not depend on test order
            await db.ExecuteAsync("UPDATE esg.EmissionFactor SET Status = N'RETIRED', RetiredReason = N'test isolation' WHERE FuelType = N'DIESEL' AND Status = N'ACTIVE'");
        }
        await esg.OkAsync(esg.PostAsync<FactorDto>("/api/esg/emission-factors", Factor(diesel, "FUEL", "L", 2.7m, fuel: "DIESEL")));

        var dash = await DashboardAsync(esg, project.Id);
        Assert.Equal(120m * 2.7m, dash.ByScope.Single(s => s.Scope == 1).EmissionKg);
        Assert.Equal(400m * 1.85m - 50m * 1.85m + 40m * 2.7m, dash.ByScope.Single(s => s.Scope == 3).EmissionKg);
        Assert.Equal(400m * 1.85m - 50m * 1.85m, dash.ByMaterial.Single().EmissionKg);
        Assert.Equal(2, dash.ByEquipment.Count);
        Assert.Equal((4, 4), (dash.Completeness.Total, dash.Completeness.Calculated));
        Assert.Equal(2, catFactor.UsedBy); // used until the material's own factor was configured
        Assert.Equal(0, (await esg.OkAsync(esg.GetAsync<FactorDto>($"/api/esg/emission-factors/{catFactor.Id}"))).UsedBy);
        Assert.Equal(2, (await esg.OkAsync(esg.GetAsync<FactorDto>($"/api/esg/emission-factors/{matFactor.Id}"))).UsedBy);

        // verification: never by the author; a factor needs its source document
        var doc = await DocAsync(esg, null, "Công bố hệ số thép");
        Assert.Equal("ESG_SELF_VERIFY", (await esg.PostAsync<FactorDto>($"/api/esg/emission-factors/{matFactor.Id}/verify", new { documentId = doc.Id })).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await checker.PostAsync<FactorDto>($"/api/esg/emission-factors/{matFactor.Id}/verify", new { documentId = (long?)null })).Status);
        var verified = await checker.OkAsync(checker.PostAsync<FactorDto>($"/api/esg/emission-factors/{matFactor.Id}/verify", new { documentId = doc.Id, note = "Đã đối chiếu" }));
        Assert.Equal((CarbonValues.Verified, doc.Id), (verified.VerificationStatus, verified.VerificationDocumentId));

        // a typed-in record: verified only with its document, by someone else, and then it can no longer be edited
        var bill = await DocAsync(esg, project.Id);
        var waste = await ActivityAsync(esg, project.Id, new
        {
            activityType = "WASTE", activityDate = Today, quantity = 3m, unit = "TAN", subType = "PHE_THAI_XD", dataQuality = "INVOICED", documentId = bill.Id,
        });
        var noDoc = await ActivityAsync(esg, project.Id, new { activityType = "WASTE", activityDate = Today, quantity = 1m, unit = "TAN", subType = "PHE_THAI_XD" });
        Assert.Equal("ESG_SELF_VERIFY", (await esg.PostAsync<ActivityDetail>($"/api/carbon-activities/{waste.Activity.Id}/verify", new { })).Error!.Code);
        Assert.Equal("ESG_VERIFY_NEEDS_DOCUMENT", (await checker.PostAsync<ActivityDetail>($"/api/carbon-activities/{noDoc.Activity.Id}/verify", new { })).Error!.Code);
        var v = await checker.OkAsync(checker.PostAsync<ActivityDetail>($"/api/carbon-activities/{waste.Activity.Id}/verify", new { note = "Khớp phiếu cân" }));
        Assert.Equal(CarbonValues.Verified, v.Activity.VerificationStatus);
        Assert.Equal("ESG_ACTIVITY_VERIFIED", (await esg.PutAsync<ActivityDetail>($"/api/carbon-activities/{waste.Activity.Id}", new
        {
            activityType = "WASTE", activityDate = Today, quantity = 4m, unit = "TAN", subType = "PHE_THAI_XD", dataQuality = "INVOICED", documentId = bill.Id,
        })).Error!.Code);
        // voiding keeps the record (with its reason) – nothing is deleted
        var voided = await esg.OkAsync(esg.PostAsync<ActivityDetail>($"/api/carbon-activities/{noDoc.Activity.Id}/void", new { reason = "Nhập trùng" }));
        Assert.Equal(("VOID", "Nhập trùng"), (voided.Activity.Status, voided.Activity.VoidReason));
        Assert.Equal(HttpStatusCode.BadRequest, (await esg.PostAsync<ActivityDetail>($"/api/carbon-activities/{waste.Activity.Id}/void", new { reason = "" })).Status);
    }

    [Fact]
    public async Task Carbon_data_respects_permissions_and_project_scope_even_through_the_api()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var mine = await TestData.CreateProjectAsync(admin, investor.Id);
        var other = await TestData.CreateProjectAsync(admin, investor.Id);
        var esg = await AsAsync(admin, "esg3", ("ESG_OFFICER", "COMPANY", null));
        var rec = await ActivityAsync(esg, other.Id, new { activityType = "WATER", activityDate = Today, quantity = 20m, unit = "M3", subType = "NUOC_MAY" });

        // an engineer of one project: may record data there, may not configure or verify, and cannot see the other project at all
        var eng = await AsAsync(admin, "esge", ("SITE_ENGINEER", "PROJECT", mine.Id));
        await ActivityAsync(eng, mine.Id, new { activityType = "WATER", activityDate = Today, quantity = 5m, unit = "M3", subType = "NUOC_MAY" });
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<FactorDto>("/api/esg/emission-factors", Factor(TestData.Unique("EF"), "WATER", "M3", 0.3m, sub: "NUOC_MAY"))).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<ActivityDetail>($"/api/carbon-activities/{rec.Activity.Id}/verify", new { })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await eng.GetAsync<DashboardDto>($"/api/projects/{other.Id}/sustainability-dashboard")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await eng.GetAsync<ActivityDetail>($"/api/carbon-activities/{rec.Activity.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await eng.PostAsync<ActivityDetail>($"/api/projects/{other.Id}/carbon-activities", new
        {
            activityType = "WATER", activityDate = Today, quantity = 1m, unit = "M3", subType = "NUOC_MAY",
        })).Status);
        var company = await eng.OkAsync(eng.GetAsync<DashboardDto>("/api/esg/dashboard"));
        Assert.DoesNotContain(company.ByProject, p => p.Id == other.Id);
        Assert.Equal(1, company.Completeness.Total);
        // company-wide reports and targets need company-wide scope
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<ReportDto>("/api/esg/reports", new { title = "x", periodFrom = "2026-01-01", periodTo = Today })).Status);

        // a user without any ESG permission is refused even if the UI hides nothing
        var qs = await AsAsync(admin, "esgq", ("QS", "COMPANY", null));
        Assert.Equal(HttpStatusCode.Forbidden, (await qs.GetAsync<DashboardDto>("/api/esg/dashboard")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await qs.GetAsync<IReadOnlyList<FactorDto>>("/api/esg/emission-factors")).Status);
    }

    [Fact]
    public async Task Insights_draft_report_targets_scheduled_run_and_read_only_agent()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var esg = await AsAsync(admin, "esg4", ("ESG_OFFICER", "COMPANY", null));

        // six logs of one machine: five at 10 L/h and one at 40 L/h → abnormal consumption against the machine's own median
        var eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>("/api/equipment", new { equipmentName = "Máy ủi carbon", equipmentType = "MACHINE", ownershipType = "OWNED" }));
        var start = DateTime.UtcNow.AddHours(7).Date.AddDays(-10);
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/assign", new { projectId = project.Id, fromDate = start.ToString("yyyy-MM-dd") }));
        for (var i = 0; i < 6; i++)
            await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/usage", new
            {
                usageDate = start.AddDays(i + 1).ToString("yyyy-MM-dd"), hours = 8m, fuelLiters = i == 5 ? 320m : 80m,
            }));

        // the scheduled run takes the logs (no fuel type → "missing data", not zero) and publishes the event the agent subscribes to
        var scheduler = new CarbonScheduler(f.Services.GetRequiredService<IServiceScopeFactory>(), new JobOptions(), NullLogger<CarbonScheduler>.Instance);
        var ran = await scheduler.RunOnceAsync(CancellationToken.None);
        Assert.True(ran >= 1);
        var list = await esg.OkAsync(esg.GetAsync<PagedResult<ActivityDto>>($"/api/projects/{project.Id}/carbon-activities"));
        Assert.Equal(6, list.Total);
        Assert.All(list.Items, x => Assert.Equal((CarbonValues.MissingData, (decimal?)null), (x.CalcStatus, x.EmissionKg)));
        await using (var db = f.OpenDb())
            Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ai.BusinessEvent WHERE EventType = N'Carbon.EmissionsCalculated' AND ProjectId IS NULL") >= 1);

        var insights = await esg.OkAsync(esg.GetAsync<InsightDto>($"/api/esg/insights?projectId={project.Id}"));
        var high = Assert.Single(insights.Anomalies, a => a.Kind == "FUEL_RATE_HIGH");
        Assert.Equal(eq.EquipmentCode, high.EquipmentCode);
        Assert.Contains(high.Evidence, e => e.Contains("Trung vị"));
        Assert.Contains(insights.Suggestions, s => s.Code == "CHECK_FUEL_USE");

        // targets and a draft ESG report: snapshot with assumptions, gaps and the disclaimer – never "audited" or "certified"
        var target = await esg.OkAsync(esg.PostAsync<TargetDto>("/api/esg/targets", new { projectId = project.Id, targetYear = DateTime.UtcNow.Year, targetType = "ABSOLUTE", targetValue = 100m }));
        Assert.Equal("ACTIVE", target.Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await esg.PostAsync<TargetDto>("/api/esg/targets", new { projectId = project.Id, targetYear = 2026, targetType = "NET_ZERO", targetValue = 0m })).Status);
        // an ESG officer scoped to the whole company sets a company-wide target (not only a tenant-wide grant)
        var companyTarget = await esg.OkAsync(esg.PostAsync<TargetDto>("/api/esg/targets", new { projectId = (long?)null, targetYear = DateTime.UtcNow.Year + 1, targetType = "ABSOLUTE", targetValue = 1000m }));
        Assert.Null(companyTarget.ProjectId);
        var report = await esg.OkAsync(esg.PostAsync<ReportDto>("/api/esg/reports", new
        {
            title = "Báo cáo phát thải nháp", projectId = project.Id, periodFrom = start.ToString("yyyy-MM-dd"), periodTo = Today,
        }));
        Assert.Equal("DRAFT", report.Header.Status);
        Assert.StartsWith("BẢN NHÁP", report.Content.Status);
        Assert.Contains("chưa được kiểm toán", report.Content.Disclaimer);
        Assert.Contains(report.Content.DataGaps, g => g.Contains("MISSING_DATA"));
        Assert.NotEmpty(report.Content.NotIncluded);
        Assert.Equal(6, report.Content.Figures.Completeness.NotCalculated);
        var archived = await esg.OkAsync(esg.PostAsync<ReportDto>($"/api/esg/reports/{report.Header.Id}/archive", null));
        Assert.Equal("ARCHIVED", archived.Header.Status);

        // the read-only agent template: draft, OBSERVE, least-privilege role; installing twice is refused
        var installed = await admin.OkAsync(admin.PostAsync<IntelligenceInstallResult>("/api/ai/os/templates/s7-sustainability", null));
        Assert.Equal(["SUSTAINABILITY_AGENT"], installed.Agents);
        Assert.Equal("AI_AGENT_ESG", installed.RoleCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync<IntelligenceInstallResult>("/api/ai/os/templates/s7-sustainability", null)).Status);
        await using (var db = f.OpenDb())
        {
            var agent = await db.QuerySingleAsync<(string Status, string ExecutionLevel, string BusinessDomain)>(
                "SELECT TOP 1 Status, ExecutionLevel, BusinessDomain FROM ai.Agent WHERE AgentCode = N'SUSTAINABILITY_AGENT' ORDER BY Id DESC");
            Assert.Equal(("DRAFT", "OBSERVE", "SUSTAINABILITY"), agent);
            var perms = (await db.QueryAsync<string>("""
                SELECT DISTINCT p.PermissionCode FROM core.RolePermission rp JOIN core.Permission p ON p.Id = rp.PermissionId JOIN core.Role r ON r.Id = rp.RoleId
                WHERE r.RoleCode = N'AI_AGENT_ESG'
                """)).ToList();
            Assert.Contains("esg.carbon.view", perms);
            Assert.DoesNotContain(perms, p => p.StartsWith("esg.") && p != "esg.carbon.view");
            Assert.DoesNotContain(perms, p => p.EndsWith(".manage") || p.EndsWith(".approve") || p.EndsWith(".verify"));
            // tool lists read in C# (SQL Server 2014 has no OPENJSON)
            var tools = (await db.QueryAsync<string>("""
                SELECT v.AllowedToolsJson FROM ai.Agent a JOIN ai.AgentVersion v ON v.AgentId = a.Id
                WHERE a.AgentCode = N'SUSTAINABILITY_AGENT'
                """)).SelectMany(j => System.Text.Json.JsonSerializer.Deserialize<List<string>>(j) ?? []).ToList();
            Assert.All(tools, t => Assert.StartsWith("esg.", t));
        }
    }
}
