using System.Net;
using Conbase.Application.AiOs;
using Conbase.Application.Benchmark;
using Conbase.Application.Projects;
using Conbase.Infrastructure.Jobs;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// S6 – Project Benchmark through the real API and database: a data set computed from posted records, comparison of similar projects only,
/// the mandatory "not enough sample" case, exclusions with reasons, peers outside the user's scope only inside aggregates (with a higher threshold),
/// metric groups hidden without the finance / vendor permission, company isolation, the consent-gated anonymised industry pool with its
/// 5-enterprise / 10-project threshold, cost-risk warning from a real purchase order, the scheduled run and the read-only agent template.
/// Each test uses its own project type so that projects of other tests never enter its peer groups.
/// </summary>
[Collection("api")]
public class BenchmarkTests(ConbaseFactory f)
{
    private sealed record Ctx(long TenantId, long CompanyId, string TypeCode, long TypeId, long CostCodeId);

    private async Task<Ctx> SetupAsync(ApiClient admin)
    {
        var me = await admin.OkAsync(admin.GetAsync<Conbase.Application.Auth.MeResponse>("/api/auth/me"));
        await using var db = f.OpenDb();
        var tenantId = await db.ExecuteScalarAsync<long>("SELECT TenantId FROM core.AppUser WHERE Id = @id", new { id = me.UserId });
        var code = TestData.Unique("BT");
        var typeId = await db.ExecuteScalarAsync<long>("""
            INSERT core.LookupValue(TenantId, LookupTypeId, ValueCode, ValueName)
            OUTPUT inserted.Id SELECT @tenantId, t.Id, @code, N'Loại thử ' + @code FROM core.LookupType t WHERE t.TypeCode = N'PROJECT_TYPE'
            """, new { tenantId, code });
        var cc = await db.ExecuteScalarAsync<long>("""
            INSERT est.CostCode(TenantId, CostCode, CostName, CostElement) OUTPUT inserted.Id VALUES (@tenantId, @c, N'Vật tư chính', N'MATERIAL')
            """, new { tenantId, c = TestData.Unique("CC") });
        return new Ctx(tenantId, me.Companies[0].Id, code, typeId, cc);
    }

    private static long _source = 900_000_000;

    /// <summary>A project created through the API, typed and profiled; its status and ledger postings stand for the finished business flows.</summary>
    private async Task<ProjectDetail> ProjectAsync(ApiClient admin, Ctx c, decimal? gfa, decimal cost, bool completed = true, string region = "SOUTH")
    {
        var investor = await TestData.CreateInvestorAsync(admin);
        var p = await TestData.CreateProjectAsync(admin, investor.Id);
        await admin.OkAsync(admin.PutAsync<ProfileDto>($"/api/projects/{p.Id}/benchmark-profile", new
        {
            grossFloorArea = gfa, floorsAbove = (short)5, floorsBelow = (short)1, region, province = "TP. Hồ Chí Minh", deliveryMethod = "GENERAL_CONTRACTOR",
            benchmarkExcluded = false, benchmarkExcludedReason = (string?)null,
        }));
        await using var db = f.OpenDb();
        await db.ExecuteAsync("""
            UPDATE prj.Project SET ProjectTypeId = @TypeId, Status = @status, ActualEndDate = @end WHERE Id = @id
            """, new { c.TypeId, id = p.Id, status = completed ? "COMPLETED" : "ACTIVE", end = completed ? new DateTime(2026, 11, 30) : (DateTime?)null });
        if (cost > 0)
            await db.ExecuteAsync("""
                INSERT fin.ProjectLedger(TenantId, CompanyId, ProjectId, Category, Stage, CostCodeId, EntryDate, Amount, SourceType, SourceId, SourceLineId)
                VALUES (@TenantId, @CompanyId, @pid, N'COST', N'INCURRED', @CostCodeId, '2026-06-01', @cost, N'AP_INVOICE', @src, 1)
                """, new { c.TenantId, c.CompanyId, pid = p.Id, c.CostCodeId, cost, src = Interlocked.Increment(ref _source) });
        return p;
    }

    private static Task<DataSetDto> ComputeAsync(ApiClient api) => api.OkAsync(api.PostAsync<DataSetDto>("/api/benchmark/datasets", null));

    private static Task<ApiClient.Result<CompareResult>> CompareAsync(ApiClient api, object body) => api.PostAsync<CompareResult>("/api/benchmark/compare", body);

    private async Task<ApiClient> AsAsync(ApiClient admin, string prefix, params (string Role, string Scope, long? ProjectId)[] roles)
    {
        var u = await TestData.CreateUserAsync(f, admin, prefix, roles);
        return await f.LoginAsync(u.UserName, TestData.Password);
    }

    [Fact]
    public async Task Benchmark_data_is_insufficient_sample_and_non_comparable_projects_are_refused()
    {
        var admin = await f.LoginAsync();
        var c = await SetupAsync(admin);
        // three completed similar projects (3.000 m², band A2) + the subject: 10, 12, 14 and 13 million VND/m²
        var peers = new List<ProjectDetail>();
        foreach (var cost in new[] { 30_000_000_000m, 36_000_000_000m, 42_000_000_000m }) peers.Add(await ProjectAsync(admin, c, 3_000m, cost));
        var subject = await ProjectAsync(admin, c, 4_000m, 52_000_000_000m);
        var noArea = await ProjectAsync(admin, c, null, 20_000_000_000m);

        // without a data set nothing is compared
        var ds = await ComputeAsync(admin);
        Assert.True(ds.IsCurrent);
        Assert.True(ds.ProjectCount >= 5);

        var cmp = await admin.OkAsync(CompareAsync(admin, new { projectId = subject.Id, metrics = new[] { "COST_PER_M2", "DURATION_DAYS", "GROSS_MARGIN_PCT" } }));
        Assert.Equal((c.TypeCode, "A2", (string?)null), (cmp.Criteria.ProjectTypeCode, cmp.Criteria.AreaBand, cmp.Criteria.ValueBand));
        var perM2 = Assert.Single(cmp.Metrics, m => m.Definition.Code == "COST_PER_M2");
        Assert.True(perM2.Sufficient);
        Assert.Equal(3, perM2.SampleSize);
        Assert.Equal((10_000_000m, 12_000_000m, 14_000_000m), (perM2.Stats!.Min!.Value, perM2.Stats.Median, perM2.Stats.Max!.Value));
        Assert.Equal((11_000_000m, 13_000_000m), (perM2.Stats.P25, perM2.Stats.P75));
        Assert.Equal(13_000_000m, perM2.Subject!.Value);
        Assert.Equal("TYPICAL", perM2.Subject.Position);
        Assert.Equal(3, perM2.Peers.Count); // the admin sees every project of the company
        Assert.DoesNotContain(perM2.Peers, p => p.ProjectId == subject.Id); // never compared with itself
        // every metric carries its definition, formula, unit, source, period and comparison condition
        Assert.All(cmp.Metrics, m => Assert.False(string.IsNullOrWhiteSpace(m.Definition.Formula + m.Definition.DataSource + m.Definition.DataPeriod
            + m.Definition.ComparisonCondition + m.Definition.Unit)));
        // gross margin needs revenue: excluded with its reason, not guessed; and the "not enough sample" case
        var margin = Assert.Single(cmp.Metrics, m => m.Definition.Code == "GROSS_MARGIN_PCT");
        Assert.Equal(("EXCLUDED", "Chưa ghi nhận doanh thu trong sổ dự án"), (margin.Subject!.Status, margin.Subject.ExclusionReason));
        Assert.False(margin.Sufficient);
        Assert.Null(margin.Stats);
        Assert.Equal(0, margin.SampleSize);
        Assert.Contains("Không đủ mẫu", margin.Message);
        Assert.Contains(margin.ExcludedReasons, r => r.Reason == "Chưa ghi nhận doanh thu trong sổ dự án" && r.Count == 3);

        // optional filters narrow the peer group (start year, region, …)
        var year = await admin.OkAsync(CompareAsync(admin, new { projectId = peers[0].Id, metrics = new[] { "COST_PER_M2" }, startYearFrom = 2026, startYearTo = 2026 }));
        Assert.Equal(3, year.Metrics[0].SampleSize); // peers[1], peers[2] and the subject, all started in 2026
        var narrow = await admin.OkAsync(CompareAsync(admin, new { projectTypeCode = c.TypeCode, areaBand = "A2", region = "NORTH", metrics = new[] { "COST_PER_M2" } }));
        Assert.Equal(0, narrow.Metrics[0].SampleSize);
        await using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE prj.Project SET Region = N'NORTH' WHERE Id IN @ids", new { ids = new[] { peers[0].Id, peers[1].Id } });
        await ComputeAsync(admin);
        var north = await admin.OkAsync(CompareAsync(admin, new { projectTypeCode = c.TypeCode, areaBand = "A2", region = "NORTH", metrics = new[] { "COST_PER_M2" } }));
        var insufficient = north.Metrics[0];
        Assert.Equal((2, 3, false), (insufficient.SampleSize, insufficient.RequiredSample, insufficient.Sufficient));
        Assert.Null(insufficient.Stats);
        Assert.StartsWith("Không đủ mẫu: có 2 dự án", insufficient.Message);

        // the project without floor area: per-m² metrics are excluded with the reason; its comparison falls back to the contract value band
        var na = await admin.OkAsync(CompareAsync(admin, new { projectId = noArea.Id, metrics = new[] { "COST_PER_M2", "COST_TOTAL" } }));
        Assert.Equal(("V2", (string?)null), (na.Criteria.ValueBand, na.Criteria.AreaBand));
        Assert.Equal("Chưa khai báo diện tích sàn", na.Metrics.Single(m => m.Definition.Code == "COST_PER_M2").Subject!.ExclusionReason);
        Assert.Equal(20_000_000_000m, na.Metrics.Single(m => m.Definition.Code == "COST_TOTAL").Subject!.Value);

        // dissimilar projects are never compared directly
        Assert.Equal("BENCHMARK_NOT_COMPARABLE", (await CompareAsync(admin, new { areaBand = "A2" })).Error!.Code);
        Assert.Equal("BENCHMARK_NOT_COMPARABLE", (await CompareAsync(admin, new { projectTypeCode = c.TypeCode })).Error!.Code);
        Assert.Equal("BENCHMARK_NOT_COMPARABLE", (await CompareAsync(admin, new { projectId = subject.Id, projectTypeCode = "CIVIL" })).Error!.Code);
        Assert.Equal("BENCHMARK_NOT_COMPARABLE", (await CompareAsync(admin, new { projectId = subject.Id, areaBand = "A4" })).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await CompareAsync(admin, new { projectTypeCode = c.TypeCode, areaBand = "A2", metrics = new[] { "DROP TABLE" } })).Status);

        // an abnormal project is kept out with a reason (reason required)
        var noReason = await admin.PutAsync<ProfileDto>($"/api/projects/{peers[2].Id}/benchmark-profile", new { grossFloorArea = 3_000m, benchmarkExcluded = true });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.Status);
        await admin.OkAsync(admin.PutAsync<ProfileDto>($"/api/projects/{peers[2].Id}/benchmark-profile", new
        {
            grossFloorArea = 3_000m, region = "SOUTH", benchmarkExcluded = true, benchmarkExcludedReason = "Công trình có phạm vi đặc biệt (bể ngầm)",
        }));
        var ds3 = await ComputeAsync(admin);
        var after = await admin.OkAsync(CompareAsync(admin, new { projectId = subject.Id, metrics = new[] { "COST_PER_M2" } }));
        Assert.Equal(ds3.Id, after.DataSetId);
        Assert.Equal(2, after.Metrics[0].SampleSize);
        Assert.Contains(after.Metrics[0].ExcludedReasons, r => r.Reason.StartsWith("Dự án được loại khỏi benchmark: Công trình có phạm vi đặc biệt"));

        // one current data set per company; older ones are kept for saved reports; the computation is announced once
        await using (var db = f.OpenDb())
        {
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM bmk.DataSet WHERE CompanyId = @CompanyId AND IsCurrent = 1", c));
            Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM bmk.DataSet WHERE CompanyId = @CompanyId", c) >= 3);
            Assert.Equal(1, await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM ai.BusinessEvent WHERE EventType = N'Benchmark.DataSetComputed' AND EntityId = @id", new { id = ds3.Id }));
            Assert.True(await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM core.AuditLog WHERE Action = N'BENCHMARK_PROFILE_UPDATE' AND EntityId = @id", new { id = peers[2].Id }) is 2);
        }

        // saved report: pinned to its data set, re-read with the reader's rights; archived, never deleted
        var saved = await admin.OkAsync(admin.PostAsync<ComparisonDetail>("/api/benchmark/comparisons", new
        {
            title = "So sánh chi phí dự án mẫu", criteria = new { projectId = subject.Id, metrics = new[] { "COST_PER_M2" } },
        }));
        Assert.StartsWith("BM-", saved.Header.ComparisonNo);
        Assert.Equal(ds3.Id, saved.Result.DataSetId);
        await ComputeAsync(admin);
        var reread = await admin.OkAsync(admin.GetAsync<ComparisonDetail>($"/api/benchmark/comparisons/{saved.Header.Id}"));
        Assert.Equal(ds3.Id, reread.Result.DataSetId);
        Assert.Equal(2, reread.Result.Metrics[0].SampleSize);
        var archived = await admin.OkAsync(admin.PostAsync<ComparisonListItem>($"/api/benchmark/comparisons/{saved.Header.Id}/archive", null));
        Assert.Equal("ARCHIVED", archived.Status);
        Assert.DoesNotContain(await admin.OkAsync(admin.GetAsync<List<ComparisonListItem>>("/api/benchmark/comparisons")), x => x.Id == saved.Header.Id);
    }

    [Fact]
    public async Task Peers_outside_scope_stay_in_aggregates_and_permissions_hide_metric_groups()
    {
        var admin = await f.LoginAsync();
        var c = await SetupAsync(admin);
        var projects = new List<ProjectDetail>();
        foreach (var cost in new[] { 10_000_000_000m, 11_000_000_000m, 12_000_000_000m, 13_000_000_000m, 14_000_000_000m })
            projects.Add(await ProjectAsync(admin, c, 2_000m, cost));
        await ComputeAsync(admin);

        // a viewer of one project: the four other projects are outside the scope → stricter threshold (5), so no statistics yet
        var viewer = await AsAsync(admin, "bmv", ("VIEWER", "PROJECT", projects[0].Id));
        var r = await viewer.OkAsync(CompareAsync(viewer, new { projectId = projects[0].Id, metrics = new[] { "COST_PER_M2" } }));
        var m = r.Metrics[0];
        Assert.Equal((4, 5, true, false), (m.SampleSize, m.RequiredSample, m.Restricted, m.Sufficient));
        Assert.Empty(m.Peers);
        Assert.Equal(4, m.HiddenPeers);
        Assert.Null(m.Stats);
        // one more similar project: quartiles appear, but no project value, no min / max
        projects.Add(await ProjectAsync(admin, c, 2_000m, 15_000_000_000m));
        await ComputeAsync(admin);
        m = (await viewer.OkAsync(CompareAsync(viewer, new { projectId = projects[0].Id, metrics = new[] { "COST_PER_M2" } }))).Metrics[0];
        Assert.True(m.Sufficient);
        Assert.Equal((5, 5), (m.SampleSize, m.HiddenPeers));
        Assert.Empty(m.Peers);
        Assert.Null(m.Stats!.Min);
        Assert.Null(m.Stats.Max);
        Assert.Equal(6_500_000m, m.Stats.Median); // 5.5 – 6 – 6.5 – 7 – 7.5 million
        // outside the scope the project itself, its saved reports and its tab are not found
        Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync<ProjectBenchmarkDto>($"/api/projects/{projects[1].Id}/benchmark")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await CompareAsync(viewer, new { projectId = projects[1].Id })).Status);
        // reading is not managing: no recomputation, no profile change, no consent
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<DataSetDto>("/api/benchmark/datasets", null)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsync<ProfileDto>($"/api/projects/{projects[0].Id}/benchmark-profile", new { grossFloorArea = 1m })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsync<ConsentDto>("/api/benchmark/consent", new
        {
            decisions = new[] { new { category = "COST", granted = true } }, policyVersion = BenchmarkValues.PolicyVersion,
        })).Status);

        // the project tab of the viewer's own project: profile + comparison
        var tab = await viewer.OkAsync(viewer.GetAsync<ProjectBenchmarkDto>($"/api/projects/{projects[0].Id}/benchmark"));
        Assert.Null(tab.NotComparableReason);
        Assert.True(tab.CanSeeCost);
        Assert.Equal("A2", tab.Profile.AreaBand);
        var tabCost = Assert.Single(tab.Comparison!.Metrics, x => x.Definition.Code == "COST_PER_M2");
        Assert.Equal(5_000_000m, tabCost.Subject!.Value);
        Assert.Equal("BETTER", tabCost.Subject.Position);
        // cost per m² by work item: median of five peers that the viewer cannot see individually
        var line = Assert.Single(tab.CostByCode);
        Assert.Equal((5_000_000m, 6_500_000m, 5), (line.PerM2!.Value, line.PeerMedianPerM2!.Value, line.PeerCount));

        // QS reads benchmarks but not the ledger: cost and financial groups are hidden, not emptied
        var qs = await AsAsync(admin, "bmq", ("QS", "COMPANY", null));
        var defs = await qs.OkAsync(qs.GetAsync<DefinitionCatalog>("/api/benchmark/definitions"));
        Assert.DoesNotContain(defs.Definitions, d => d.MetricGroup is "COST" or "FINANCIAL" or "SUPPLIER");
        Assert.Contains("Chi phí", defs.HiddenGroups);
        var qsCmp = await qs.OkAsync(CompareAsync(qs, new { projectId = projects[0].Id }));
        Assert.DoesNotContain(qsCmp.Metrics, x => x.Definition.MetricGroup is "COST" or "FINANCIAL");
        Assert.Contains(qsCmp.Metrics, x => x.Definition.Code == "DURATION_DAYS");
        Assert.Equal(HttpStatusCode.Forbidden, (await qs.GetAsync<RankingResult>("/api/benchmark/ranking?metric=COST_PER_M2")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await qs.GetAsync<CostRiskResult>("/api/benchmark/cost-risk")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await qs.GetAsync<SupplierRanking>("/api/benchmark/suppliers")).Status);
        Assert.Empty((await qs.OkAsync(qs.GetAsync<ProjectBenchmarkDto>($"/api/projects/{projects[0].Id}/benchmark"))).CostByCode);
        // no benchmark permission at all
        var eng = await AsAsync(admin, "bme", ("SITE_ENGINEER", "COMPANY", null));
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.GetAsync<DefinitionCatalog>("/api/benchmark/definitions")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await CompareAsync(eng, new { projectTypeCode = c.TypeCode, areaBand = "A2" })).Status);

        // the ranking only lists the projects of the user's scope
        var ranking = await viewer.OkAsync(viewer.GetAsync<RankingResult>("/api/benchmark/ranking?metric=COST_PER_M2"));
        Assert.Equal(projects[0].Id, Assert.Single(ranking.Items).ProjectId);
        Assert.Equal(5, ranking.Items[0].PeerCount);
        var full = await admin.OkAsync(admin.GetAsync<RankingResult>("/api/benchmark/ranking?metric=COST_PER_M2"));
        var mine = full.Items.Where(i => projects.Any(p => p.Id == i.ProjectId)).ToList();
        Assert.Equal(projects.Select(p => p.Id), mine.Select(i => i.ProjectId)); // cheapest first

        // another company of the same tenant cannot use this company's data set or reports
        var dsId = (await admin.OkAsync(admin.GetAsync<List<DataSetDto>>("/api/benchmark/datasets")))[0].Id;
        var other = await admin.OkAsync(admin.PostAsync<Conbase.Application.Admin.CompanyDto>("/api/admin/companies",
            new { companyCode = TestData.Unique("BC"), companyName = "Công ty benchmark khác", baseCurrencyCode = "VND" }));
        var admin2 = await f.LoginAsync();
        admin2.UseCompany(other.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await CompareAsync(admin2, new { projectTypeCode = c.TypeCode, areaBand = "A2", dataSetId = dsId })).Status);
        Assert.Equal("BENCHMARK_NO_DATASET", (await CompareAsync(admin2, new { projectTypeCode = c.TypeCode, areaBand = "A2" })).Error!.Code);
        var ds2 = await ComputeAsync(admin2);
        Assert.Equal(0, ds2.ProjectCount);
        var none = await admin2.OkAsync(CompareAsync(admin2, new { projectTypeCode = c.TypeCode, areaBand = "A2", metrics = new[] { "COST_PER_M2" } }));
        Assert.Equal(0, none.Metrics[0].SampleSize); // company A's projects never appear in company B's results
    }

    [Fact]
    public async Task Industry_benchmark_needs_consent_and_anonymity_thresholds_and_revocation_removes_the_data()
    {
        var admin = await f.LoginAsync();
        var c = await SetupAsync(admin);
        var p1 = await ProjectAsync(admin, c, 6_000m, 60_000_000_000m);
        var p2 = await ProjectAsync(admin, c, 7_000m, 77_000_000_000m);
        await ComputeAsync(admin);

        var consent = await admin.OkAsync(admin.GetAsync<ConsentDto>("/api/benchmark/consent"));
        Assert.True(consent.PoolEnabled);
        Assert.Contains("ít nhất 5 doanh nghiệp và 10 dự án", consent.PolicyText);
        Assert.All(consent.Categories, s => Assert.Equal("NOT_DECIDED", s.Decision));

        var industry = (await admin.OkAsync(CompareAsync(admin, new { projectId = p1.Id, metrics = new[] { "COST_PER_M2" }, includeIndustry = true }))).Metrics[0].Industry!;
        Assert.Equal("NO_CONSENT", industry.Status);

        // the decision must be taken on the current policy
        Assert.Equal("BENCHMARK_POLICY_CHANGED", (await admin.PutAsync<ConsentDto>("/api/benchmark/consent", new
        {
            decisions = new[] { new { category = "COST", granted = true } }, policyVersion = "2020-01",
        })).Error!.Code);
        consent = await admin.OkAsync(admin.PutAsync<ConsentDto>("/api/benchmark/consent", new
        {
            decisions = new[] { new { category = "COST", granted = true }, new { category = "FINANCIAL", granted = false } },
            policyVersion = BenchmarkValues.PolicyVersion, note = "HĐQT đồng ý chia sẻ dữ liệu chi phí",
        }));
        Assert.Equal("GRANTED", consent.Categories.Single(x => x.Category == "COST").Decision);
        Assert.Equal("REVOKED", consent.Categories.Single(x => x.Category == "FINANCIAL").Decision);
        Assert.True(consent.Categories.Single(x => x.Category == "COST").ContributedValues >= 4);

        await using var db = f.OpenDb();
        // the pool has no tenant, company or project column and its keys are not ids
        var columns = (await db.QueryAsync<string>("SELECT name FROM sys.columns WHERE object_id = OBJECT_ID(N'bmk.IndustryObservation')")).ToList();
        Assert.DoesNotContain(columns, x => x is "TenantId" or "CompanyId" or "ProjectId" or "PartnerId");
        var keys = (await db.QueryAsync<(string ContributorKey, string ProjectKey, string Category, string Code)>(
            "SELECT ContributorKey, ProjectKey, Category, DefinitionCode FROM bmk.IndustryObservation WHERE ProjectTypeCode = @TypeCode", c)).ToList();
        Assert.NotEmpty(keys);
        Assert.All(keys, k => Assert.Matches("^[0-9a-f]{64}$", k.ProjectKey));
        Assert.All(keys, k => Assert.Equal("COST", k.Category)); // only what was consented
        Assert.DoesNotContain(keys, k => k.Code.StartsWith("SUP_"));
        Assert.Single(keys.Select(k => k.ContributorKey).Distinct());
        Assert.Equal(2, keys.Select(k => k.ProjectKey).Distinct().Count());

        // one enterprise: below the threshold, nothing shown
        industry = (await admin.OkAsync(CompareAsync(admin, new { projectId = p1.Id, metrics = new[] { "COST_PER_M2" }, includeIndustry = true }))).Metrics[0].Industry!;
        Assert.Equal("INSUFFICIENT", industry.Status);
        Assert.Null(industry.Median);
        Assert.Null(industry.ProjectCount);

        // pooled values of four other enterprises (test fixture rows): 5 enterprises but 9 projects → still withheld; the 10th project opens the cell
        var contributor = keys[0].ContributorKey;
        async Task AddAsync(string enterprise, int project, decimal value) => await db.ExecuteAsync("""
            INSERT bmk.IndustryObservation(ContributorKey, CompanyKey, ProjectKey, DefinitionCode, Category, Value, ProjectTypeCode, AreaBand, ContributedOn)
            VALUES (@e, @e, @p, N'COST_PER_M2', N'COST', @value, @TypeCode, N'A3', '2026-12-01')
            """, new { e = enterprise.PadRight(64, '0'), p = $"{enterprise}{project}".PadRight(64, '0'), value, c.TypeCode });
        var v = 8_000_000m;
        foreach (var e in new[] { "e1", "e2", "e3", "e4" })
            for (var i = 0; i < (e == "e4" ? 1 : 2); i++) await AddAsync(e, i, v += 500_000m);
        industry = (await admin.OkAsync(CompareAsync(admin, new { projectId = p1.Id, metrics = new[] { "COST_PER_M2" }, includeIndustry = true }))).Metrics[0].Industry!;
        Assert.Equal("INSUFFICIENT", industry.Status); // 5 enterprises, 9 projects
        await AddAsync("e4", 1, 12_000_000m);
        industry = (await admin.OkAsync(CompareAsync(admin, new { projectId = p1.Id, metrics = new[] { "COST_PER_M2" }, includeIndustry = true }))).Metrics[0].Industry!;
        Assert.Equal(("OK", 10), (industry.Status, industry.ProjectCount!.Value));
        var all = new List<decimal> { 10_000_000m, 11_000_000m, 8_500_000m, 9_000_000m, 9_500_000m, 10_000_000m, 10_500_000m, 11_000_000m, 11_500_000m, 12_000_000m }
            .OrderBy(x => x).ToList();
        Assert.Equal(BenchmarkStats.Percentile(all, 0.5m), industry.Median!.Value);
        Assert.Equal(BenchmarkStats.Percentile(all, 0.25m), industry.P25!.Value);

        // withdrawing consent removes this company's pooled data at once and closes its view of the industry
        consent = await admin.OkAsync(admin.PutAsync<ConsentDto>("/api/benchmark/consent", new
        {
            decisions = new[] { new { category = "COST", granted = false } }, policyVersion = BenchmarkValues.PolicyVersion,
        }));
        Assert.Equal(0, consent.Categories.Single(x => x.Category == "COST").ContributedValues);
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM bmk.IndustryObservation WHERE ContributorKey = @contributor", new { contributor }));
        industry = (await admin.OkAsync(CompareAsync(admin, new { projectId = p1.Id, metrics = new[] { "COST_PER_M2" }, includeIndustry = true }))).Metrics[0].Industry!;
        Assert.Equal("NO_CONSENT", industry.Status);
        Assert.Equal(3, consent.History.Count(h => h.Category is "COST" or "FINANCIAL"));
        Assert.Equal(2, await db.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.AuditLog WHERE Action = N'BENCHMARK_CONSENT' AND TenantId = @TenantId AND CompanyId = @CompanyId", c));
        await db.ExecuteAsync("DELETE FROM bmk.IndustryObservation WHERE ProjectTypeCode = @TypeCode", c);
        _ = p2;
    }

    [Fact]
    public async Task Cost_risk_comes_from_a_real_purchase_order_and_the_scheduler_and_agent_template_work()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var c = await SetupAsync(admin);
        // completed similar projects of 500 m² (band A1): 2.0, 2.4, 2.8 million VND/m²
        foreach (var cost in new[] { 1_000_000_000m, 1_200_000_000m, 1_400_000_000m }) await ProjectAsync(admin, c, 500m, cost);
        // a project under construction: a real approved purchase order commits cost against it
        var active = await Fin.ActiveProjectAsync(f, admin, director);
        await admin.OkAsync(admin.PutAsync<ProfileDto>($"/api/projects/{active.Id}/benchmark-profile", new { grossFloorArea = 400m, region = "SOUTH" }));
        await using (var db = f.OpenDb()) await db.ExecuteAsync("UPDATE prj.Project SET ProjectTypeId = @TypeId WHERE Id = @id", new { c.TypeId, id = active.Id });
        var steel = await Commercial.ActiveMaterialAsync(admin, "Thép benchmark " + TestData.Unique("T"));
        var (supplier, _) = await Commercial.SupplierAsync(f, admin, "NCC benchmark " + TestData.Unique("S"));
        await Ops.ApprovedPoAsync(admin, director, active.Id, supplier.PartnerId, steel.Id, 100_000m, 15_000m); // 1.5 billion committed

        // scheduled run (system actor, no user); a data set computed earlier today by another test is made older so the company is due
        await using (var db = f.OpenDb()) await db.ExecuteAsync("UPDATE bmk.DataSet SET AsOfDate = DATEADD(day, -1, AsOfDate) WHERE CompanyId = @CompanyId", c);
        var scheduler = new BenchmarkScheduler(f.Services.GetRequiredService<IServiceScopeFactory>(), new JobOptions(), NullLogger<BenchmarkScheduler>.Instance);
        Assert.True(await scheduler.RunOnceAsync(CancellationToken.None) >= 1);
        await using (var db = f.OpenDb())
        {
            var ds = await db.QuerySingleAsync<(long Id, string TriggerType, long? CreatedBy)>(
                "SELECT Id, TriggerType, CreatedBy FROM bmk.DataSet WHERE CompanyId = @CompanyId AND IsCurrent = 1", c);
            Assert.Equal(("SCHEDULED", (long?)null), (ds.TriggerType, ds.CreatedBy));
            await scheduler.RunOnceAsync(CancellationToken.None); // computed today → not due again
            Assert.Equal(ds.Id, await db.ExecuteScalarAsync<long>("SELECT Id FROM bmk.DataSet WHERE CompanyId = @CompanyId AND IsCurrent = 1", c));
        }

        var risk = await admin.OkAsync(admin.GetAsync<CostRiskResult>("/api/benchmark/cost-risk"));
        var item = Assert.Single(risk.AtRisk, x => x.ProjectId == active.Id);
        Assert.True(item.ExposurePerM2 >= 3_750_000m);
        Assert.Equal((2_400_000m, 2_600_000m, 3), (item.PeerMedian, item.PeerP75, item.PeerCount));
        Assert.Contains(item.Evidence, e => e.Contains("phân vị 75"));
        // the subject is under construction: final-cost metrics are excluded, the exposure metric is not
        var cmp = await admin.OkAsync(CompareAsync(admin, new { projectId = active.Id, metrics = new[] { "COST_PER_M2", "COST_EXPOSURE_PER_M2" } }));
        Assert.Equal("Dự án chưa hoàn thành (chỉ số chỉ so sánh dự án đã hoàn thành)",
            cmp.Metrics.Single(m => m.Definition.Code == "COST_PER_M2").Subject!.ExclusionReason);
        Assert.Equal("VALID", cmp.Metrics.Single(m => m.Definition.Code == "COST_EXPOSURE_PER_M2").Subject!.Status);

        // supplier benchmark: internal only, the supplier of the purchase order is listed with its records
        var sup = await admin.OkAsync(admin.GetAsync<SupplierRanking>("/api/benchmark/suppliers"));
        Assert.Equal(4, sup.Definitions.Count);
        Assert.Contains("không bao giờ chia sẻ", sup.Message);

        // the read-only agent template: draft, OBSERVE, least-privilege role; installing twice is refused
        var installed = await admin.OkAsync(admin.PostAsync<IntelligenceInstallResult>("/api/ai/os/templates/s6-benchmark", null));
        Assert.Equal(["BENCHMARK_AGENT"], installed.Agents);
        Assert.Equal("AI_AGENT_BENCHMARK", installed.RoleCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync<IntelligenceInstallResult>("/api/ai/os/templates/s6-benchmark", null)).Status);
        await using (var db = f.OpenDb())
        {
            var agent = await db.QuerySingleAsync<(string Status, string ExecutionLevel, string BusinessDomain)>(
                "SELECT Status, ExecutionLevel, BusinessDomain FROM ai.Agent WHERE AgentCode = N'BENCHMARK_AGENT' AND TenantId = @TenantId", c);
            Assert.Equal(("DRAFT", "OBSERVE", "BENCHMARK"), agent);
            var perms = (await db.QueryAsync<string>("""
                SELECT p.PermissionCode FROM core.RolePermission rp JOIN core.Permission p ON p.Id = rp.PermissionId JOIN core.Role r ON r.Id = rp.RoleId
                WHERE r.TenantId = @TenantId AND r.RoleCode = N'AI_AGENT_BENCHMARK'
                """, c)).ToList();
            Assert.Contains("bmk.benchmark.view", perms);
            Assert.DoesNotContain(perms, p => p is "bmk.benchmark.manage" or "bmk.consent.manage" || p.EndsWith(".manage") || p.EndsWith(".approve"));
        }
    }
}
