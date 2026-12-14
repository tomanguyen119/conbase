using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.AiOs;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Benchmark;

/// <summary>
/// S6 Project Benchmark. Data sets are computed per company from posted records (never typed in); comparisons only use projects of the same type
/// and size band; statistics need a minimum sample; values of projects outside the user's scope only ever appear inside aggregates; cost and financial
/// metrics also need the ledger permission; the industry benchmark uses anonymised data of consenting companies and is shown only above the anonymity
/// thresholds. AI agents call the same methods under their own identity, so they can never see more than the role they were given.
/// </summary>
public sealed class BenchmarkService(IBenchmarkRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit,
    IBusinessEvents events, INumberingService numbering, IClock clock, SystemActor system, BenchmarkOptions options)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // ------------------------------------------------------------------ access helpers
    private sealed record Access(IReadOnlySet<string> AllowedGroups, IReadOnlyList<string> HiddenGroups, HashSet<long> ViewIds, HashSet<long> LedgerIds)
    {
        public HashSet<long> VisibleFor(string group) => group is "COST" or "FINANCIAL" ? LedgerIds : ViewIds;
    }

    private async Task<Access> AccessAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Benchmark.View);
        var allowed = new HashSet<string>();
        var hidden = new List<string>();
        foreach (var g in BenchmarkValues.Groups)
        {
            var perm = BenchmarkValues.GroupPermission(g);
            if (perm is null || await authz.HasPermissionAsync(perm)) allowed.Add(g); else hidden.Add(g);
        }
        var viewIds = await repo.ProjectIdsInScopeAsync(me.TenantId, me.CompanyId, await authz.GetProjectScopeAsync(Permissions.Benchmark.View), me.UserId);
        var ledgerIds = allowed.Contains("COST")
            ? await repo.ProjectIdsInScopeAsync(me.TenantId, me.CompanyId, await authz.GetProjectScopeAsync(Permissions.Finance.LedgerView), me.UserId)
            : [];
        ledgerIds.IntersectWith(viewIds);
        return new Access(allowed, hidden, viewIds, ledgerIds);
    }

    private async Task<DataSetDto> DataSetOrThrowAsync(long? id)
    {
        if (id is { } dsId) return await repo.DataSetAsync(me.TenantId, me.CompanyId, dsId) ?? throw new NotFoundException("Bộ dữ liệu benchmark", dsId);
        return await repo.CurrentDataSetAsync(me.TenantId, me.CompanyId)
            ?? throw new BusinessRuleException("BENCHMARK_NO_DATASET",
                "Chưa có bộ dữ liệu benchmark của doanh nghiệp. Người có quyền quản lý benchmark cần chạy \"Tính lại dữ liệu\".");
    }

    // ------------------------------------------------------------------ catalogue
    public async Task<DefinitionCatalog> DefinitionsAsync()
    {
        var a = await AccessAsync();
        var defs = (await repo.DefinitionsAsync()).Where(d => a.AllowedGroups.Contains(d.MetricGroup)).ToList();
        return new DefinitionCatalog(defs, a.HiddenGroups.Select(g => BenchmarkValues.GroupNames[g]).ToList(),
            BenchmarkValues.Regions.Select(x => new OptionDto(x.Key, x.Value)).ToList(),
            BenchmarkValues.DeliveryMethods.Select(x => new OptionDto(x.Key, x.Value)).ToList(),
            BenchmarkValues.AreaBands.Select(b => new OptionDto(b.Code, b.Name)).ToList(),
            BenchmarkValues.ValueBands.Select(b => new OptionDto(b.Code, b.Name)).ToList(),
            await repo.ProjectTypesAsync(me.TenantId), BenchmarkValues.PricingTypes, Limitations);
    }

    /// <summary>Metrics the master list asks for that the ERP does not record yet – stated instead of approximated.</summary>
    public static readonly IReadOnlyList<string> Limitations =
    [
        "Chi phí vận chuyển: hệ thống chưa có mã chi phí riêng cho vận chuyển (nhóm chi phí chỉ gồm vật tư, nhân công, thiết bị, thầu phụ, chung, khác) – chưa tính.",
        "Chi phí sửa lỗi: phiếu NCR chưa ghi chi phí khắc phục – chưa tính; dùng số NCR và tỷ lệ kiểm tra không đạt thay thế.",
        "Vòng quay vốn: chưa có số dư vốn lưu động phân bổ theo dự án – chưa tính; dùng đỉnh dòng tiền âm và thời gian thu hồi công nợ.",
        "Thời gian từng giai đoạn: dùng tiến độ hạng mục WBS (đúng hạn, số ngày chậm) vì giai đoạn dự án chưa có ngày thực tế riêng.",
        "Mức độ hợp tác của nhà cung cấp: lấy từ điểm đánh giá đối tác do người dùng chấm (nếu có), không suy diễn.",
        "Giá trị tiền tệ không điều chỉnh trượt giá; dùng khoảng năm khởi công để chỉ so sánh dự án cùng thời kỳ.",
    ];

    // ------------------------------------------------------------------ project profile
    public async Task<ProfileDto> ProfileAsync(long projectId)
    {
        await authz.EnsurePermissionAsync(Permissions.Benchmark.View);
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Benchmark.View);
        return ToProfile(await repo.ProfileAsync(me.TenantId, me.CompanyId, projectId) ?? throw new NotFoundException("Dự án", projectId));
    }

    private static ProfileDto ToProfile(ProjectProfileRow p)
    {
        var missing = new List<string>();
        if (p.ProjectTypeCode is null) missing.Add("Loại công trình (sửa trong thông tin dự án)");
        if (p.GrossFloorArea is null) missing.Add("Diện tích sàn xây dựng");
        if (p.Region is null) missing.Add("Vùng");
        if (p.DeliveryMethod is null) missing.Add("Hình thức tổng thầu");
        if (p.StartDate is null) missing.Add("Ngày khởi công");
        if (p.ContractValue <= 0) missing.Add("Giá trị hợp đồng");
        var area = BenchmarkValues.AreaBand(p.GrossFloorArea);
        var value = BenchmarkValues.ValueBand(p.ContractValue);
        return new ProfileDto(p, area, value, missing, !p.BenchmarkExcluded && p.ProjectTypeCode is not null && (area is not null || value is not null));
    }

    public async Task<ProfileDto> UpdateProfileAsync(long projectId, BenchmarkProfileInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Project.Update);
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Project.Update);
        var before = await repo.ProfileAsync(me.TenantId, me.CompanyId, projectId) ?? throw new NotFoundException("Dự án", projectId);
        if (input.GrossFloorArea is { } g && (g <= 0 || g > 10_000_000)) throw ValidationException.For("grossFloorArea", "Diện tích sàn phải lớn hơn 0 và hợp lý (≤ 10 triệu m²).");
        if (input.FloorsAbove is < 0 or > 300) throw ValidationException.For("floorsAbove", "Số tầng nổi từ 0 đến 300.");
        if (input.FloorsBelow is < 0 or > 20) throw ValidationException.For("floorsBelow", "Số tầng hầm từ 0 đến 20.");
        var region = string.IsNullOrWhiteSpace(input.Region) ? null : input.Region.Trim().ToUpperInvariant();
        if (region is not null && !BenchmarkValues.Regions.ContainsKey(region)) throw ValidationException.For("region", "Vùng không hợp lệ.");
        var delivery = string.IsNullOrWhiteSpace(input.DeliveryMethod) ? null : input.DeliveryMethod.Trim().ToUpperInvariant();
        if (delivery is not null && !BenchmarkValues.DeliveryMethods.ContainsKey(delivery)) throw ValidationException.For("deliveryMethod", "Hình thức tổng thầu không hợp lệ.");
        var reason = AdminService.Optional(input.BenchmarkExcludedReason, "benchmarkExcludedReason", 500);
        if (input.BenchmarkExcluded && reason is null)
            throw ValidationException.For("benchmarkExcludedReason", "Cần ghi lý do loại dự án khỏi benchmark (ví dụ: dự án bất thường, phạm vi đặc biệt).");
        var clean = new BenchmarkProfileInput(input.GrossFloorArea, input.FloorsAbove, input.FloorsBelow, region,
            AdminService.Optional(input.Province, "province", 100), delivery, input.BenchmarkExcluded, input.BenchmarkExcluded ? reason : null);
        await db.InTransactionAsync(async () =>
        {
            await repo.UpdateProfileAsync(me.TenantId, projectId, clean, me.UserId);
            await audit.WriteAsync("BENCHMARK_PROFILE_UPDATE", "prj.Project", projectId,
                new { before.GrossFloorArea, before.FloorsAbove, before.FloorsBelow, before.Region, before.Province, before.DeliveryMethod, before.BenchmarkExcluded,
                    before.BenchmarkExcludedReason }, clean);
            return 0;
        });
        return ToProfile((await repo.ProfileAsync(me.TenantId, me.CompanyId, projectId))!);
    }

    // ------------------------------------------------------------------ data sets
    public async Task<DataSetDto> ComputeAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Benchmark.Manage);
        var id = await db.InTransactionAsync(() => ComputeCoreAsync("MANUAL", me.UserId));
        return (await repo.DataSetAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<IReadOnlyList<DataSetDto>> DataSetsAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Benchmark.View);
        return await repo.DataSetsAsync(me.TenantId, me.CompanyId, 20);
    }

    /// <summary>Scheduled daily computation; only the anonymous system actor of a background scope may call it.</summary>
    public async Task RunScheduledAsync()
    {
        if (!system.Active || system.UserId != 0 || system.TenantId == 0) throw new ForbiddenException("Chỉ tác vụ nền của hệ thống được tính benchmark định kỳ.");
        await db.InTransactionAsync(() => ComputeCoreAsync("SCHEDULED", null));
    }

    public Task<IReadOnlyList<(long TenantId, long CompanyId)>> CompaniesDueAsync() =>
        system.Active && system.UserId == 0 ? repo.CompaniesDueAsync(clock.Today) : throw new ForbiddenException("Chỉ tác vụ nền của hệ thống được liệt kê doanh nghiệp.");

    private async Task<long> ComputeCoreAsync(string trigger, long? userId)
    {
        await repo.AcquireComputeLockAsync(me.TenantId, me.CompanyId);
        var asOf = clock.Today;
        var defs = await repo.DefinitionsAsync();
        var projectFacts = await repo.ProjectFactsAsync(me.TenantId, me.CompanyId, asOf);
        var partnerFacts = await repo.PartnerFactsAsync(me.TenantId, me.CompanyId, asOf);
        var rows = BenchmarkEngine.ComputeProjects(defs, projectFacts, asOf).Concat(BenchmarkEngine.ComputePartners(defs, partnerFacts, asOf)).ToList();

        var dsId = await repo.InsertDataSetAsync(me.TenantId, me.CompanyId, asOf, trigger, userId is > 0 ? userId : null);
        await repo.InsertObservationsAsync(me.TenantId, me.CompanyId, dsId, rows);

        var shared = 0;
        if (options.PoolEnabled)
        {
            var granted = (await CurrentConsentAsync()).Where(c => c.Value == BenchmarkValues.Granted).Select(c => c.Key).ToHashSet();
            foreach (var cat in granted) shared += await ContributeAsync(cat, defs, rows, asOf);
        }
        var valid = rows.Count(r => r.Status == BenchmarkValues.Valid);
        await repo.FinishDataSetAsync(dsId, projectFacts.Count, partnerFacts.Count, valid, rows.Count - valid, shared);
        await audit.WriteAsync("BENCHMARK_COMPUTE", "bmk.DataSet", dsId, null,
            new { asOf, trigger, projects = projectFacts.Count, partners = partnerFacts.Count, valid, excluded = rows.Count - valid, shared });
        await events.PublishAsync(BusinessEventTypes.BenchmarkDataSetComputed, "bmk.DataSet", dsId,
            new { dataSetId = dsId, asOf, projects = projectFacts.Count, valid, excluded = rows.Count - valid }, null, $"bmk-dataset-{dsId}");
        return dsId;
    }

    // ------------------------------------------------------------------ comparison
    private sealed record Resolved(DataSetDto DataSet, CriteriaDto Criteria, long? SubjectId, IReadOnlyList<ObservationRow> SubjectRows,
        IReadOnlyList<DefinitionDto> Metrics, List<string> Hidden, Access Access, bool IncludeIndustry);

    private async Task<Resolved> ResolveAsync(CompareRequest req)
    {
        var a = await AccessAsync();
        var ds = await DataSetOrThrowAsync(req.DataSetId);
        var hidden = a.HiddenGroups.Select(g => BenchmarkValues.GroupNames[g]).ToList();
        var allDefs = (await repo.DefinitionsAsync()).Where(d => d.Subject == BenchmarkValues.Project).ToList();

        string? type = Norm(req.ProjectTypeCode), area = Norm(req.AreaBand), value = Norm(req.ValueBand);
        IReadOnlyList<ObservationRow> subjectRows = [];
        if (req.ProjectId is { } pid)
        {
            await authz.EnsureProjectAccessAsync(pid, Permissions.Benchmark.View);
            subjectRows = await repo.ProjectObservationsAsync(ds.Id, pid);
            if (subjectRows.Count == 0)
                throw new BusinessRuleException("BENCHMARK_PROJECT_NOT_IN_DATASET",
                    $"Dự án chưa có trong bộ dữ liệu ngày {ds.AsOfDate:dd/MM/yyyy} (dự án đang lập kế hoạch, đã hủy hoặc tạo sau lần tính). Hãy tính lại dữ liệu.");
            var s = subjectRows[0];
            if (s.ProjectTypeCode is null)
                throw new BusinessRuleException("BENCHMARK_NOT_COMPARABLE", "Dự án chưa khai báo loại công trình nên không có nhóm tương đồng để so sánh.");
            if (type is not null && type != s.ProjectTypeCode)
                throw new BusinessRuleException("BENCHMARK_NOT_COMPARABLE", "Không so sánh dự án với nhóm công trình khác loại. Bỏ chọn loại công trình hoặc chọn đúng loại của dự án.");
            if (area is not null && area != s.AreaBand)
                throw new BusinessRuleException("BENCHMARK_NOT_COMPARABLE", "Nhóm diện tích đã chọn khác nhóm diện tích của dự án.");
            if (value is not null && value != s.ValueBand)
                throw new BusinessRuleException("BENCHMARK_NOT_COMPARABLE", "Nhóm giá trị hợp đồng đã chọn khác nhóm giá trị của dự án.");
            type = s.ProjectTypeCode;
            if (area is null && value is null) { area = s.AreaBand; value = area is null ? s.ValueBand : null; }
            // cost and financial values of the subject itself need the ledger permission on that project
            if (!a.LedgerIds.Contains(pid))
                foreach (var g in new[] { "COST", "FINANCIAL" })
                    if (!hidden.Contains(BenchmarkValues.GroupNames[g])) hidden.Add(BenchmarkValues.GroupNames[g]);
        }
        if (type is null || (area is null && value is null))
            throw new BusinessRuleException("BENCHMARK_NOT_COMPARABLE", BenchmarkValues.ComparabilityMessage);
        if (area is not null && BenchmarkValues.AreaBands.All(b => b.Code != area)) throw ValidationException.For("areaBand", "Nhóm diện tích không hợp lệ.");
        if (value is not null && BenchmarkValues.ValueBands.All(b => b.Code != value)) throw ValidationException.For("valueBand", "Nhóm giá trị không hợp lệ.");
        var region = Norm(req.Region);
        if (region is not null && !BenchmarkValues.Regions.ContainsKey(region)) throw ValidationException.For("region", "Vùng không hợp lệ.");
        var pricing = Norm(req.PricingType);
        if (pricing is not null && !BenchmarkValues.PricingTypes.Contains(pricing)) throw ValidationException.For("pricingType", "Loại hợp đồng không hợp lệ.");
        var delivery = Norm(req.DeliveryMethod);
        if (delivery is not null && !BenchmarkValues.DeliveryMethods.ContainsKey(delivery)) throw ValidationException.For("deliveryMethod", "Hình thức tổng thầu không hợp lệ.");
        if (req.StartYearFrom is { } yf && req.StartYearTo is { } yt && yf > yt) throw ValidationException.For("startYearFrom", "Năm bắt đầu phải nhỏ hơn hoặc bằng năm kết thúc.");
        if (req.StartYearFrom is < 1990 or > 2100 || req.StartYearTo is < 1990 or > 2100) throw ValidationException.For("startYearFrom", "Năm khởi công không hợp lệ.");

        var allowedDefs = allDefs.Where(d => a.AllowedGroups.Contains(d.MetricGroup) && !hidden.Contains(BenchmarkValues.GroupNames[d.MetricGroup])).ToList();
        IReadOnlyList<DefinitionDto> metrics = allowedDefs;
        if (req.Metrics is { Count: > 0 } wanted)
        {
            var unknown = wanted.Where(w => allDefs.All(d => d.Code != w)).ToList();
            if (unknown.Count > 0) throw ValidationException.For("metrics", "Chỉ số không tồn tại: " + string.Join(", ", unknown));
            metrics = allowedDefs.Where(d => wanted.Contains(d.Code)).ToList();
        }
        var typeName = (await repo.ProjectTypesAsync(me.TenantId)).FirstOrDefault(t => t.Code == type)?.Name;
        return new Resolved(ds, new CriteriaDto(type, typeName, area, value, region, req.StartYearFrom, req.StartYearTo, pricing, delivery), req.ProjectId,
            subjectRows, metrics, hidden, a, req.IncludeIndustry);
    }

    private static string? Norm(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().ToUpperInvariant();

    private static bool Matches(ObservationRow o, CriteriaDto c) =>
        o.ProjectTypeCode == c.ProjectTypeCode
        && (c.AreaBand is null || o.AreaBand == c.AreaBand) && (c.ValueBand is null || o.ValueBand == c.ValueBand)
        && (c.Region is null || o.Region == c.Region)
        && (c.StartYearFrom is null || o.StartYear >= c.StartYearFrom) && (c.StartYearTo is null || o.StartYear <= c.StartYearTo)
        && (c.PricingType is null || o.PricingType == c.PricingType) && (c.DeliveryMethod is null || o.DeliveryMethod == c.DeliveryMethod);

    /// <summary>The peers of each metric (all valid matching observations except the subject) – internal, never returned as such.</summary>
    private async Task<(Dictionary<string, List<ObservationRow>> Candidates, int CandidateProjects)> PeersAsync(Resolved r)
    {
        var obs = r.Metrics.Count == 0 ? [] : await repo.ObservationsAsync(r.DataSet.Id, r.Metrics.Select(m => m.Code).ToList());
        var candidates = obs.Where(o => o.ProjectId is { } id && id != r.SubjectId && Matches(o, r.Criteria)).ToList();
        return (candidates.GroupBy(o => o.DefinitionCode).ToDictionary(g => g.Key, g => g.ToList()), candidates.Select(o => o.ProjectId).Distinct().Count());
    }

    public async Task<CompareResult> CompareAsync(CompareRequest req)
    {
        var r = await ResolveAsync(req);
        var (candidates, candidateProjects) = await PeersAsync(r);
        var names = await repo.ProjectNamesAsync(me.TenantId,
            candidates.Values.SelectMany(x => x).Select(o => o.ProjectId!.Value).Where(r.Access.ViewIds.Contains).Distinct().ToList());
        var consent = r.IncludeIndustry ? await CurrentConsentAsync() : new Dictionary<string, string>();

        var results = new List<MetricResult>();
        foreach (var d in r.Metrics)
        {
            var list = candidates.GetValueOrDefault(d.Code) ?? [];
            var valid = list.Where(o => o.Status == BenchmarkValues.Valid).ToList();
            var excluded = list.Where(o => o.Status != BenchmarkValues.Valid).ToList();
            var visible = r.Access.VisibleFor(d.MetricGroup);
            var restricted = valid.Any(o => !visible.Contains(o.ProjectId!.Value));
            var required = restricted ? Math.Max(d.MinSample, BenchmarkValues.RestrictedMinSample) : d.MinSample;
            var sufficient = valid.Count >= required;
            var values = valid.Select(o => o.Value!.Value).ToList();
            var stats = sufficient ? BenchmarkStats.Describe(values, withExtremes: !restricted) : null;

            SubjectValue? subject = null;
            if (r.SubjectId is not null && r.SubjectRows.FirstOrDefault(o => o.DefinitionCode == d.Code) is { } so)
            {
                decimal? rank = null; string? pos = null;
                if (so.Status == BenchmarkValues.Valid && stats is not null)
                {
                    rank = BenchmarkStats.PercentRank(values, so.Value!.Value);
                    pos = BenchmarkStats.Position(d.Direction, so.Value.Value, stats);
                }
                subject = new SubjectValue(so.Value, so.Status, so.ExclusionReason, so.Numerator, so.Denominator, so.SourceCount, rank, pos);
            }
            var peers = valid.Where(o => visible.Contains(o.ProjectId!.Value) && names.ContainsKey(o.ProjectId.Value))
                .OrderBy(o => o.Value)
                .Select(o => new PeerValue(o.ProjectId!.Value, names[o.ProjectId.Value].Code, names[o.ProjectId.Value].Name, o.Value!.Value, o.SourceCount))
                .ToList();
            var reasons = excluded.GroupBy(o => o.ExclusionReason ?? "").Select(g => new ReasonCount(g.Key, g.Count())).OrderByDescending(x => x.Count).ToList();
            var industry = r.IncludeIndustry && d.ConsentCategory is not null ? await IndustryAsync(d, r.Criteria, consent) : null;
            var message = sufficient
                ? $"So sánh với {valid.Count} dự án tương đồng có số liệu hợp lệ." + (restricted ? " Một số dự án ngoài phạm vi của bạn chỉ được tính vào thống kê, không hiển thị giá trị riêng; không hiện giá trị nhỏ nhất/lớn nhất." : "")
                : $"Không đủ mẫu: có {valid.Count} dự án tương đồng có số liệu hợp lệ, cần tối thiểu {required}. Chưa hiển thị thống kê để tránh kết luận sai."
                  + (restricted ? " (Ngưỡng cao hơn vì có dự án ngoài phạm vi của bạn.)" : "");
            results.Add(new MetricResult(d, valid.Count, required, sufficient, restricted, stats, subject, peers, valid.Count - peers.Count, excluded.Count,
                reasons, industry, message));
        }

        var notes = new List<string>
        {
            "Chỉ so sánh dự án cùng loại công trình và cùng nhóm quy mô; dự án được so sánh không tính vào mẫu của chính nó.",
            $"Số liệu tính từ chứng từ đã ghi sổ / đã xác nhận đến ngày {r.DataSet.AsOfDate:dd/MM/yyyy}; không có số liệu nhập tay hay ước lượng.",
            "Giá trị tiền không điều chỉnh trượt giá – nên giới hạn năm khởi công khi so sánh chi phí.",
        };
        if (r.Hidden.Count > 0) notes.Add("Không hiển thị nhóm chỉ số bạn không có quyền xem: " + string.Join(", ", r.Hidden) + ".");
        string? code = null, name = null;
        if (r.SubjectId is { } sid && (await repo.ProjectNamesAsync(me.TenantId, [sid])).TryGetValue(sid, out var n)) (code, name) = (n.Code, n.Name);
        return new CompareResult(r.DataSet.Id, r.DataSet.AsOfDate, r.Criteria, r.SubjectId, code, name, candidateProjects, results, r.Hidden, notes);
    }

    // ------------------------------------------------------------------ industry
    private async Task<IndustryStats> IndustryAsync(DefinitionDto d, CriteriaDto c, IReadOnlyDictionary<string, string> consent)
    {
        if (!options.PoolEnabled) return new IndustryStats("DISABLED", "Benchmark ngành chưa được bật trên hệ thống.", null, null, null, null, null);
        if (consent.GetValueOrDefault(d.ConsentCategory!) != BenchmarkValues.Granted)
            return new IndustryStats("NO_CONSENT",
                $"Doanh nghiệp chưa đồng ý chia sẻ dữ liệu nhóm \"{BenchmarkValues.GroupNames[d.ConsentCategory!]}\" nên không xem được benchmark ngành của nhóm này.",
                null, null, null, null, null);
        // one size dimension per cell keeps cells large enough to stay anonymous
        var (area, value) = d.RequiresArea || c.ValueBand is null ? (c.AreaBand, (string?)null) : ((string?)null, c.ValueBand);
        if (area is null && value is null)
            return new IndustryStats("NOT_COMPARABLE", "Chỉ số theo m² chỉ so sánh ngành theo nhóm diện tích sàn.", null, null, null, null, null);
        var cell = await repo.IndustryCellAsync(d.Code, c.ProjectTypeCode, area, value);
        var cellName = $"{c.ProjectTypeName ?? c.ProjectTypeCode} · {BandName(area, value)}";
        if (cell.Median is null)
            return new IndustryStats("INSUFFICIENT",
                $"Không đủ mẫu ngành (cần dữ liệu đã ẩn danh của ít nhất {BenchmarkValues.IndustryMinEnterprises} doanh nghiệp và {BenchmarkValues.IndustryMinProjects} dự án). Chưa hiển thị.",
                null, null, null, null, cellName);
        return new IndustryStats("OK", $"Thống kê ngành từ {cell.Projects} dự án của nhiều doanh nghiệp (đã ẩn danh).", cell.Projects, cell.P25, cell.Median, cell.P75, cellName);
    }

    private static string BandName(string? area, string? value) =>
        area is not null ? BenchmarkValues.AreaBands.First(b => b.Code == area).Name : BenchmarkValues.ValueBands.First(b => b.Code == value).Name;

    // ------------------------------------------------------------------ project tab
    public async Task<ProjectBenchmarkDto> ProjectAsync(long projectId)
    {
        var profile = await ProfileAsync(projectId);
        var ds = await repo.CurrentDataSetAsync(me.TenantId, me.CompanyId);
        var a = await AccessAsync();
        var canCost = a.LedgerIds.Contains(projectId);
        if (ds is null) return new ProjectBenchmarkDto(profile, null, null, "Chưa có bộ dữ liệu benchmark của doanh nghiệp.", [], canCost);
        CompareResult? cmp = null;
        string? reason = null;
        try { cmp = await CompareAsync(new CompareRequest(projectId, null, null, null, null, null, null, null, null, null, IncludeIndustry: true)); }
        catch (BusinessRuleException ex) when (ex.Code is "BENCHMARK_NOT_COMPARABLE" or "BENCHMARK_PROJECT_NOT_IN_DATASET") { reason = ex.Message; }

        IReadOnlyList<CostCodeLine> byCode = [];
        if (canCost && cmp is not null && profile.Project.GrossFloorArea is > 0 and var gfa)
            byCode = await CostByCodeAsync(projectId, gfa, cmp, a);
        return new ProjectBenchmarkDto(profile, ds, cmp, reason, byCode, canCost);
    }

    /// <summary>Cost per m² by top-level cost code (work item) against the median of completed similar projects (peers of COST_PER_M2).</summary>
    private async Task<IReadOnlyList<CostCodeLine>> CostByCodeAsync(long projectId, decimal gfa, CompareResult cmp, Access a)
    {
        var r = await ResolveAsync(new CompareRequest(projectId, null, cmp.Criteria.AreaBand, cmp.Criteria.ValueBand, null, null, null, null, null, ["COST_PER_M2"]));
        var (cand, _) = await PeersAsync(r);
        var peers = (cand.GetValueOrDefault("COST_PER_M2") ?? []).Where(o => o.Status == BenchmarkValues.Valid && o.GrossFloorArea is > 0).ToList();
        var lines = await repo.CostByRootCodeAsync(me.TenantId, peers.Select(p => p.ProjectId!.Value).Append(projectId).ToList());
        var restricted = peers.Any(p => !a.LedgerIds.Contains(p.ProjectId!.Value));
        var required = restricted ? BenchmarkValues.RestrictedMinSample : 3;
        var area = peers.ToDictionary(p => p.ProjectId!.Value, p => p.GrossFloorArea!.Value);
        var own = lines.Where(l => l.ProjectId == projectId).ToList();
        var total = own.Sum(l => l.Amount);
        return own.Select(l =>
        {
            var peerValues = lines.Where(x => x.ProjectId != projectId && x.CostCode == l.CostCode && x.Amount > 0).Select(x => x.Amount / area[x.ProjectId]).ToList();
            decimal? median = peerValues.Count >= required ? Math.Round(BenchmarkStats.Percentile(peerValues.OrderBy(v => v).ToList(), 0.5m), 2) : null;
            return new CostCodeLine(l.CostCode, l.CostName, l.Amount, Math.Round(l.Amount / gfa, 2), median, peerValues.Count,
                total == 0 ? null : Math.Round(l.Amount / total * 100, 2));
        }).OrderByDescending(l => l.Amount).ToList();
    }

    // ------------------------------------------------------------------ rankings (portfolio, cost risk, suppliers)
    public async Task<RankingResult> RankingAsync(string metric)
    {
        var a = await AccessAsync();
        var d = (await repo.DefinitionsAsync()).FirstOrDefault(x => x.Code == metric && x.Subject == BenchmarkValues.Project)
            ?? throw ValidationException.For("metric", "Chỉ số không tồn tại.");
        if (!a.AllowedGroups.Contains(d.MetricGroup)) throw new ForbiddenException($"Bạn không có quyền xem nhóm chỉ số {BenchmarkValues.GroupNames[d.MetricGroup]}.");
        var ds = await repo.CurrentDataSetAsync(me.TenantId, me.CompanyId);
        if (ds is null) return new RankingResult(d, null, null, [], 0, [], "Chưa có bộ dữ liệu benchmark của doanh nghiệp.");
        var obs = await repo.ObservationsAsync(ds.Id, [d.Code]);
        var visible = a.VisibleFor(d.MetricGroup);
        var mine = obs.Where(o => visible.Contains(o.ProjectId!.Value)).ToList();
        var valid = obs.Where(o => o.Status == BenchmarkValues.Valid && o.ProjectTypeCode is not null).ToList();
        var names = await repo.ProjectNamesAsync(me.TenantId, mine.Select(o => o.ProjectId!.Value).ToList());
        var items = new List<RankingItem>();
        foreach (var o in mine.Where(o => o.Status == BenchmarkValues.Valid))
        {
            var useArea = o.AreaBand is not null;
            var group = valid.Where(p => p.ProjectId != o.ProjectId && p.ProjectTypeCode == o.ProjectTypeCode
                && (useArea ? p.AreaBand == o.AreaBand : p.ValueBand == o.ValueBand)).ToList();
            var restricted = group.Any(p => !visible.Contains(p.ProjectId!.Value));
            var required = restricted ? Math.Max(d.MinSample, BenchmarkValues.RestrictedMinSample) : d.MinSample;
            Stats? s = group.Count >= required ? BenchmarkStats.Describe(group.Select(p => p.Value!.Value), false) : null;
            var label = $"{o.ProjectTypeCode} · {BandName(useArea ? o.AreaBand : null, useArea ? null : o.ValueBand)}";
            var n = names[o.ProjectId!.Value];
            items.Add(new RankingItem(o.ProjectId.Value, n.Code, n.Name, n.Status, o.Value!.Value, label, group.Count, s?.Median, s?.P75,
                s is null ? null : BenchmarkStats.PercentRank(group.Select(p => p.Value!.Value).ToList(), o.Value.Value),
                s is null ? null : BenchmarkStats.Position(d.Direction, o.Value.Value, s)));
        }
        var ordered = d.Direction == BenchmarkValues.HigherBetter ? items.OrderByDescending(i => i.Value).ToList() : items.OrderBy(i => i.Value).ToList();
        var excl = mine.Where(o => o.Status != BenchmarkValues.Valid).GroupBy(o => o.ExclusionReason ?? "")
            .Select(g => new ReasonCount(g.Key, g.Count())).OrderByDescending(x => x.Count).ToList();
        return new RankingResult(d, ds.Id, ds.AsOfDate, ordered, excl.Sum(x => x.Count), excl,
            $"{ordered.Count} dự án trong phạm vi của bạn có số liệu hợp lệ; mỗi dự án chỉ so với dự án cùng loại, cùng nhóm quy mô.");
    }

    /// <summary>
    /// Projects under construction whose committed cost per m² already exceeds the 75th percentile of the final cost per m² of completed similar
    /// projects – evidence-based early warning, not a forecast.
    /// </summary>
    public async Task<CostRiskResult> CostRiskAsync()
    {
        var a = await AccessAsync();
        if (!a.AllowedGroups.Contains("COST")) throw new ForbiddenException("Cần quyền xem sổ chi phí dự án để xem rủi ro chi phí.");
        var ds = await repo.CurrentDataSetAsync(me.TenantId, me.CompanyId);
        if (ds is null) return new CostRiskResult(null, null, [], 0, [], "Chưa có bộ dữ liệu benchmark của doanh nghiệp.");
        var obs = await repo.ObservationsAsync(ds.Id, ["COST_EXPOSURE_PER_M2", "COST_PER_M2", "COST_OVERRUN_PCT"]);
        var finals = obs.Where(o => o.DefinitionCode == "COST_PER_M2" && o.Status == BenchmarkValues.Valid).ToList();
        var budgets = obs.Where(o => o.DefinitionCode == "COST_OVERRUN_PCT").ToDictionary(o => o.ProjectId!.Value);
        var active = obs.Where(o => o.DefinitionCode == "COST_EXPOSURE_PER_M2" && o.ProjectStatus is "ACTIVE" or "ON_HOLD" && a.LedgerIds.Contains(o.ProjectId!.Value)).ToList();
        var names = await repo.ProjectNamesAsync(me.TenantId, active.Select(o => o.ProjectId!.Value).ToList());
        var notChecked = new List<string>();
        var risks = new List<CostRiskItem>();
        var checkedCount = 0;
        foreach (var o in active)
        {
            if (o.Status != BenchmarkValues.Valid) { notChecked.Add(o.ExclusionReason ?? ""); continue; }
            var peers = finals.Where(p => p.ProjectId != o.ProjectId && p.ProjectTypeCode == o.ProjectTypeCode && p.AreaBand == o.AreaBand).ToList();
            var restricted = peers.Any(p => !a.LedgerIds.Contains(p.ProjectId!.Value));
            var required = restricted ? BenchmarkValues.RestrictedMinSample : 3;
            if (peers.Count < required) { notChecked.Add($"Không đủ dự án tương đồng đã hoàn thành (cần {required})"); continue; }
            checkedCount++;
            var s = BenchmarkStats.Describe(peers.Select(p => p.Value!.Value), false);
            var exposure = o.Value!.Value;
            decimal? budgetPerM2 = budgets.TryGetValue(o.ProjectId!.Value, out var b) && b.Denominator is > 0 && o.GrossFloorArea is > 0
                ? Math.Round(b.Denominator.Value / o.GrossFloorArea.Value, 2) : null;
            if (exposure <= s.P75) continue;
            var label = $"{o.ProjectTypeCode} · {BandName(o.AreaBand, null)}";
            var evidence = new List<string>
            {
                $"Chi phí đã cam kết/phát sinh {exposure:N0} đ/m² cao hơn phân vị 75 ({s.P75:N0} đ/m²) và trung vị ({s.Median:N0} đ/m²) chi phí cuối cùng của {peers.Count} dự án {label} đã hoàn thành.",
            };
            if (budgetPerM2 is { } bp && bp > s.P75) evidence.Add($"Ngân sách đã duyệt ({bp:N0} đ/m²) cũng cao hơn phân vị 75 của nhóm.");
            if (b is { Status: BenchmarkValues.Valid, Value: > 0 }) evidence.Add($"Đã vượt ngân sách đã duyệt {b.Value:N1}%.");
            evidence.Add($"Dự án vẫn đang thi công: chi phí cuối cùng còn tăng thêm phần chưa cam kết.");
            var n = names[o.ProjectId.Value];
            risks.Add(new CostRiskItem(o.ProjectId.Value, n.Code, n.Name, o.GrossFloorArea ?? 0, exposure, budgetPerM2, s.Median, s.P75, peers.Count, label, evidence));
        }
        var nc = notChecked.GroupBy(x => x).Select(g => new ReasonCount(g.Key, g.Count())).OrderByDescending(x => x.Count).ToList();
        return new CostRiskResult(ds.Id, ds.AsOfDate, risks.OrderByDescending(x => x.ExposurePerM2 / x.PeerP75).ToList(), checkedCount, nc,
            risks.Count == 0 ? $"Không có dự án đang thi công nào vượt phân vị 75 của nhóm tương đồng ({checkedCount} dự án được kiểm tra)."
                : $"{risks.Count}/{checkedCount} dự án đang thi công có chi phí cam kết trên m² vượt phân vị 75 của dự án tương đồng đã hoàn thành.");
    }

    public const int SupplierMinSource = 3;

    public async Task<SupplierRanking> SuppliersAsync()
    {
        var a = await AccessAsync();
        if (!a.AllowedGroups.Contains("SUPPLIER")) throw new ForbiddenException("Cần quyền xem nhà cung cấp để xem xếp hạng nhà cung cấp, thầu phụ.");
        var defs = (await repo.DefinitionsAsync()).Where(d => d.Subject == BenchmarkValues.Partner).ToList();
        var ds = await repo.CurrentDataSetAsync(me.TenantId, me.CompanyId);
        if (ds is null) return new SupplierRanking(null, null, defs, [], SupplierMinSource, "Chưa có bộ dữ liệu benchmark của doanh nghiệp.");
        var obs = await repo.ObservationsAsync(ds.Id, defs.Select(d => d.Code).ToList());
        var byPartner = obs.Where(o => o.PartnerId is not null).GroupBy(o => o.PartnerId!.Value).ToDictionary(g => g.Key, g => g.ToList());
        var partners = await repo.PartnersAsync(me.TenantId, me.CompanyId, byPartner.Keys.ToList());
        var rows = partners.Select(p => new SupplierRow(p.Id, p.Code, p.Name, p.IsSupplier, p.IsSubcontractor,
                byPartner[p.Id].ToDictionary(o => o.DefinitionCode, o => new SupplierMetric(o.Value, o.Status, o.ExclusionReason, o.SourceCount, o.Numerator, o.Denominator)),
                p.Score, p.Evaluations))
            .OrderBy(r => r.PartnerName).ToList();
        return new SupplierRanking(ds.Id, ds.AsOfDate, defs, rows, SupplierMinSource,
            $"Chỉ số dựa trên dưới {SupplierMinSource} bản ghi chỉ mang tính tham khảo. Dữ liệu nhà cung cấp chỉ dùng nội bộ, không bao giờ chia sẻ ra ngoài doanh nghiệp.");
    }

    // ------------------------------------------------------------------ saved comparisons
    public async Task<ComparisonDetail> SaveComparisonAsync(SaveComparisonInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Benchmark.Manage);
        var title = AdminService.Required(input.Title, "title");
        var criteria = input.Criteria ?? throw ValidationException.For("criteria", "Thiếu điều kiện so sánh.");
        var result = await CompareAsync(criteria);
        var pinned = criteria with { DataSetId = result.DataSetId };
        var id = await db.InTransactionAsync(async () =>
        {
            var no = await numbering.NextAsync("BENCHMARK_COMPARISON", "BM");
            var newId = await repo.InsertComparisonAsync(me.TenantId, me.CompanyId, no, title, criteria.ProjectId, result.DataSetId,
                JsonSerializer.Serialize(pinned, Json), JsonSerializer.Serialize(result, Json), me.UserId);
            await audit.WriteAsync("BENCHMARK_COMPARISON_SAVE", "bmk.Comparison", newId, null, new { no, title, pinned });
            return newId;
        });
        return await GetComparisonAsync(id);
    }

    public async Task<IReadOnlyList<ComparisonListItem>> ComparisonsAsync(long? projectId, bool includeArchived)
    {
        var a = await AccessAsync();
        if (projectId is { } pid) await authz.EnsureProjectAccessAsync(pid, Permissions.Benchmark.View);
        return (await repo.ComparisonsAsync(me.TenantId, me.CompanyId, projectId, includeArchived))
            .Where(c => c.ProjectId is null || a.ViewIds.Contains(c.ProjectId.Value)).ToList();
    }

    /// <summary>
    /// A saved report is re-evaluated for the reader on its pinned (immutable) data set, so it shows the same numbers it was saved with but never
    /// more than the reader may see – the creator's rights do not travel with the report.
    /// </summary>
    public async Task<ComparisonDetail> GetComparisonAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Benchmark.View);
        var row = await repo.ComparisonAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Báo cáo benchmark", id);
        if (row.ProjectId is { } pid) await authz.EnsureProjectAccessAsync(pid, Permissions.Benchmark.View);
        var criteria = JsonSerializer.Deserialize<CompareRequest>(row.Criteria, Json)! with { DataSetId = row.DataSetId };
        var result = await CompareAsync(criteria);
        var header = (await repo.ComparisonsAsync(me.TenantId, me.CompanyId, row.ProjectId, true)).First(c => c.Id == id);
        return new ComparisonDetail(header, result);
    }

    public async Task<ComparisonListItem> ArchiveComparisonAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Benchmark.Manage);
        var row = await repo.ComparisonAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Báo cáo benchmark", id);
        if (row.ProjectId is { } pid) await authz.EnsureProjectAccessAsync(pid, Permissions.Benchmark.View);
        if (row.Status == "ARCHIVED") throw new BusinessRuleException("ALREADY_ARCHIVED", "Báo cáo đã được lưu trữ.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetComparisonStatusAsync(id, "ARCHIVED", me.UserId);
            await audit.WriteAsync("BENCHMARK_COMPARISON_ARCHIVE", "bmk.Comparison", id, new { row.Status }, new { Status = "ARCHIVED" });
            return 0;
        });
        return (await repo.ComparisonsAsync(me.TenantId, me.CompanyId, row.ProjectId, true)).First(c => c.Id == id);
    }

    // ------------------------------------------------------------------ consent
    private async Task<Dictionary<string, string>> CurrentConsentAsync() =>
        (await repo.ConsentHistoryAsync(me.TenantId, me.CompanyId)).GroupBy(h => h.Category)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(h => h.Id).First().Decision);

    public async Task<ConsentDto> ConsentAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Benchmark.View);
        var history = await repo.ConsentHistoryAsync(me.TenantId, me.CompanyId);
        var pool = options.PoolEnabled ? await repo.PoolCountsAsync(CompanyKey()) : new Dictionary<string, int>();
        var states = BenchmarkValues.ConsentCategories.Select(c =>
        {
            var last = history.Where(h => h.Category == c).OrderByDescending(h => h.Id).FirstOrDefault();
            return new ConsentState(c, BenchmarkValues.GroupNames[c], last?.Decision ?? "NOT_DECIDED", last?.PolicyVersion, last?.DecidedAt, last?.DecidedByName,
                pool.GetValueOrDefault(c));
        }).ToList();
        return new ConsentDto(options.PoolEnabled, BenchmarkValues.PolicyVersion, BenchmarkValues.PolicyText, states, history.Take(50).ToList(),
            BenchmarkValues.IndustryMinEnterprises, BenchmarkValues.IndustryMinProjects);
    }

    public async Task<ConsentDto> SetConsentAsync(ConsentInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Benchmark.ConsentManage);
        if (input.PolicyVersion != BenchmarkValues.PolicyVersion)
            throw new BusinessRuleException("BENCHMARK_POLICY_CHANGED", "Chính sách sử dụng dữ liệu đã thay đổi. Hãy đọc lại chính sách hiện hành trước khi quyết định.");
        if (input.Decisions is not { Count: > 0 } decisions) throw ValidationException.For("decisions", "Chưa chọn loại dữ liệu nào.");
        if (decisions.Select(d => d.Category).Distinct().Count() != decisions.Count) throw ValidationException.For("decisions", "Một loại dữ liệu bị chọn hai lần.");
        foreach (var d in decisions)
            if (!BenchmarkValues.ConsentCategories.Contains(d.Category)) throw ValidationException.For("decisions", $"Loại dữ liệu không hợp lệ: {d.Category}.");
        var note = AdminService.Optional(input.Note, "note", 1000);

        await db.InTransactionAsync(async () =>
        {
            await repo.AcquireComputeLockAsync(me.TenantId, me.CompanyId);
            var current = await CurrentConsentAsync();
            var changes = new List<object>();
            DataSetDto? ds = null;
            IReadOnlyList<DefinitionDto>? defs = null;
            foreach (var d in decisions)
            {
                var decision = d.Granted ? BenchmarkValues.Granted : BenchmarkValues.Revoked;
                if (current.GetValueOrDefault(d.Category) == decision) continue;
                // the first refusal is recorded too: "never shared" is a decision the company can show
                await repo.InsertConsentAsync(me.TenantId, me.CompanyId, d.Category, decision, BenchmarkValues.PolicyVersion, note, me.UserId);
                var removed = 0; var added = 0;
                if (options.PoolEnabled)
                {
                    if (!d.Granted) removed = await repo.DeletePoolAsync(CompanyKey(), d.Category);
                    else
                    {
                        ds ??= await repo.CurrentDataSetAsync(me.TenantId, me.CompanyId);
                        defs ??= await repo.DefinitionsAsync();
                        if (ds is not null)
                        {
                            var rows = await repo.ObservationsAsync(ds.Id, defs.Where(x => x.ConsentCategory == d.Category).Select(x => x.Code).ToList());
                            added = await ContributeAsync(d.Category, defs, rows, ds.AsOfDate);
                        }
                    }
                }
                changes.Add(new { d.Category, decision, removedFromPool = removed, contributed = added });
            }
            if (changes.Count > 0)
                await audit.WriteAsync("BENCHMARK_CONSENT", "bmk.SharingConsent", null, current, new { policy = BenchmarkValues.PolicyVersion, changes, note });
            return 0;
        });
        return await ConsentAsync();
    }

    /// <summary>Replaces this company's pooled values of one category with the valid observations given (anonymised: hashes, bands, values).</summary>
    private async Task<int> ContributeAsync(string category, IReadOnlyList<DefinitionDto> defs, IReadOnlyList<ObservationRow> rows, DateOnly on)
    {
        var codes = defs.Where(d => d.ConsentCategory == category).Select(d => d.Code).ToHashSet();
        await repo.DeletePoolAsync(CompanyKey(), category);
        var items = rows.Where(r => r.ProjectId is not null && r.Status == BenchmarkValues.Valid && r.ProjectTypeCode is not null && codes.Contains(r.DefinitionCode))
            .Select(r => (Hash($"p:{me.TenantId}:{r.ProjectId}"), r.DefinitionCode, category,
                new IndustryRow(r.ProjectTypeCode!, r.AreaBand, r.ValueBand, r.Region, r.StartYear, r.Value!.Value)))
            .ToList();
        return items.Count == 0 ? 0 : await repo.ContributeAsync(Hash($"t:{me.TenantId}"), CompanyKey(), items, on);
    }

    private string CompanyKey() => Hash($"c:{me.TenantId}:{me.CompanyId}");

    private string Hash(string s)
    {
        using var h = new HMACSHA256(Encoding.UTF8.GetBytes(options.PoolKey!));
        return Convert.ToHexString(h.ComputeHash(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();
    }
}
