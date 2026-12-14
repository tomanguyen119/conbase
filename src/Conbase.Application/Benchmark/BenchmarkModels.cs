using Conbase.Application.Abstractions;
using Conbase.Domain;

namespace Conbase.Application.Benchmark;

/// <summary>S6 Project Benchmark: codes, bands, thresholds and the industry-sharing policy text.</summary>
public static class BenchmarkValues
{
    public const string Project = "PROJECT", Partner = "PARTNER";
    public const string Valid = "VALID", Excluded = "EXCLUDED";
    public const string LowerBetter = "LOWER_BETTER", HigherBetter = "HIGHER_BETTER", Neutral = "NEUTRAL";
    public const string Internal = "INTERNAL", Industry = "INDUSTRY";
    public const string Granted = "GRANTED", Revoked = "REVOKED";

    public static readonly string[] Groups = ["COST", "SCHEDULE", "PRODUCTIVITY", "QUALITY", "FINANCIAL", "SUPPLIER"];
    public static readonly string[] ConsentCategories = ["COST", "SCHEDULE", "PRODUCTIVITY", "QUALITY", "FINANCIAL"];

    public static readonly IReadOnlyDictionary<string, string> GroupNames = new Dictionary<string, string>
    {
        ["COST"] = "Chi phí", ["SCHEDULE"] = "Tiến độ", ["PRODUCTIVITY"] = "Năng suất", ["QUALITY"] = "Chất lượng",
        ["FINANCIAL"] = "Tài chính", ["SUPPLIER"] = "Nhà cung cấp, thầu phụ",
    };

    public static readonly IReadOnlyDictionary<string, string> Regions = new Dictionary<string, string>
    {
        ["NORTH"] = "Miền Bắc", ["CENTRAL"] = "Miền Trung", ["HIGHLANDS"] = "Tây Nguyên", ["SOUTH"] = "Miền Nam",
    };

    public static readonly IReadOnlyDictionary<string, string> DeliveryMethods = new Dictionary<string, string>
    {
        ["GENERAL_CONTRACTOR"] = "Tổng thầu thi công", ["EPC"] = "Tổng thầu EPC", ["DESIGN_BUILD"] = "Thiết kế – thi công",
        ["CONSTRUCTION_ONLY"] = "Chỉ thi công", ["SUBCONTRACTOR"] = "Thầu phụ",
    };

    public static readonly string[] PricingTypes = ["LUMP_SUM", "UNIT_PRICE", "COST_PLUS", "MIXED"];

    /// <summary>Gross floor area bands (m²): projects are compared only inside the same band.</summary>
    public static readonly (string Code, string Name, decimal From, decimal? To)[] AreaBands =
    [
        ("A1", "Dưới 1.000 m²", 0, 1_000), ("A2", "1.000 – 5.000 m²", 1_000, 5_000), ("A3", "5.000 – 20.000 m²", 5_000, 20_000),
        ("A4", "20.000 – 50.000 m²", 20_000, 50_000), ("A5", "Từ 50.000 m²", 50_000, null),
    ];

    /// <summary>Contract value bands (VND).</summary>
    public static readonly (string Code, string Name, decimal From, decimal? To)[] ValueBands =
    [
        ("V1", "Dưới 10 tỷ", 0, 10_000_000_000m), ("V2", "10 – 50 tỷ", 10_000_000_000m, 50_000_000_000m),
        ("V3", "50 – 200 tỷ", 50_000_000_000m, 200_000_000_000m), ("V4", "200 – 1.000 tỷ", 200_000_000_000m, 1_000_000_000_000m),
        ("V5", "Từ 1.000 tỷ", 1_000_000_000_000m, null),
    ];

    public static string? AreaBand(decimal? gfa) => gfa is > 0 and var g ? AreaBands.First(b => g >= b.From && (b.To is null || g < b.To)).Code : null;
    public static string? ValueBand(decimal? value) => value is > 0 and var v ? ValueBands.First(b => v >= b.From && (b.To is null || v < b.To)).Code : null;

    /// <summary>Industry statistics are shown only when the cell holds data of at least this many distinct enterprises AND projects.</summary>
    public const int IndustryMinEnterprises = 5, IndustryMinProjects = 10;
    /// <summary>When some peers are outside the user's project scope, statistics need at least this many peers and min/max are hidden.</summary>
    public const int RestrictedMinSample = 5;

    /// <summary>The permission each metric group needs on top of bmk.benchmark.view (cost and financial values come from the ledger).</summary>
    public static string? GroupPermission(string group) => group switch
    {
        "COST" or "FINANCIAL" => Permissions.Finance.LedgerView,
        "SUPPLIER" => Permissions.Vendor.View,
        _ => null,
    };

    public const string PolicyVersion = "2026-12";
    public const string PolicyText =
        "CHÍNH SÁCH SỬ DỤNG DỮ LIỆU BENCHMARK NGÀNH (phiên bản 2026-12)\n"
        + "1. Benchmark nội bộ chỉ dùng dữ liệu của chính doanh nghiệp, không cần đồng ý chia sẻ và không bao giờ hiển thị cho doanh nghiệp khác.\n"
        + "2. Benchmark ngành chỉ dùng dữ liệu của các doanh nghiệp đã đồng ý chia sẻ, theo từng loại dữ liệu (chi phí, tiến độ, năng suất, chất lượng, tài chính). "
        + "Doanh nghiệp có thể từ chối hoặc rút lại đồng ý bất cứ lúc nào; khi rút lại, dữ liệu đã đóng góp của loại đó bị xóa khỏi kho ngành ngay.\n"
        + "3. Dữ liệu đóng góp chỉ gồm giá trị chỉ số đã tính và các thuộc tính phân nhóm (loại công trình, nhóm diện tích, nhóm giá trị, vùng, năm khởi công). "
        + "Không có tên, mã, địa chỉ dự án, tên doanh nghiệp, chủ đầu tư hay đối tác; doanh nghiệp và dự án được thay bằng mã băm một chiều.\n"
        + "4. Dữ liệu nhà cung cấp, thầu phụ và giá mua không bao giờ được chia sẻ ra ngoài doanh nghiệp.\n"
        + "5. Kết quả ngành chỉ hiển thị dưới dạng thống kê (phân vị 25 – trung vị – phân vị 75) và chỉ khi nhóm so sánh có dữ liệu của ít nhất "
        + "5 doanh nghiệp và 10 dự án; không hiển thị giá trị của từng dự án hay từng doanh nghiệp.\n"
        + "6. Để xem benchmark ngành của một loại dữ liệu, doanh nghiệp phải đồng ý chia sẻ chính loại dữ liệu đó (có đi có lại).\n"
        + "7. Mọi quyết định đồng ý / rút lại được ghi lịch sử (người quyết định, thời điểm, phiên bản chính sách).";

    public const string ComparabilityMessage =
        "Không so sánh trực tiếp các công trình không tương đồng: cần chọn loại công trình và ít nhất một nhóm quy mô (diện tích sàn hoặc giá trị hợp đồng).";
}

/// <summary>Benchmark options. Without <see cref="PoolKey"/> the industry pool is disabled (nothing is contributed, nothing is shown).</summary>
public sealed class BenchmarkOptions
{
    /// <summary>Server secret (≥ 32 characters) for the one-way hashes that stand for enterprises and projects in the industry pool.</summary>
    public string? PoolKey { get; set; }
    public bool PoolEnabled => PoolKey is { Length: >= 32 };
}

// ------------------------------------------------------------------ catalogue
public sealed record DefinitionDto(string Code, string MetricGroup, string Subject, string Name, string Definition, string Formula, string Unit,
    string DataSource, string DataPeriod, string ComparisonCondition, string Direction, bool RequiresArea, bool CompletedOnly, int MinSample,
    string? ConsentCategory, int SortOrder);

public sealed record DefinitionCatalog(IReadOnlyList<DefinitionDto> Definitions, IReadOnlyList<string> HiddenGroups,
    IReadOnlyList<OptionDto> Regions, IReadOnlyList<OptionDto> DeliveryMethods, IReadOnlyList<OptionDto> AreaBands, IReadOnlyList<OptionDto> ValueBands,
    IReadOnlyList<OptionDto> ProjectTypes, IReadOnlyList<string> PricingTypes, IReadOnlyList<string> Limitations);

public sealed record OptionDto(string Code, string Name);

// ------------------------------------------------------------------ project profile
public sealed record BenchmarkProfileInput(decimal? GrossFloorArea, short? FloorsAbove, short? FloorsBelow, string? Region, string? Province,
    string? DeliveryMethod, bool BenchmarkExcluded, string? BenchmarkExcludedReason);

public sealed record ProjectProfileRow(long Id, long CompanyId, string ProjectCode, string ProjectName, string Status, string? ProjectTypeCode, string? ProjectTypeName,
    decimal? GrossFloorArea, short? FloorsAbove, short? FloorsBelow, string? Region, string? Province, string? DeliveryMethod, bool BenchmarkExcluded,
    string? BenchmarkExcludedReason, decimal ContractValue, DateOnly? StartDate, DateOnly? PlannedEndDate, DateOnly? ActualEndDate, string? PricingType);

public sealed record ProfileDto(ProjectProfileRow Project, string? AreaBand, string? ValueBand, IReadOnlyList<string> Missing, bool Comparable);

// ------------------------------------------------------------------ facts (raw sums from posted records, one row per project / partner)
public sealed record ProjectFacts(long ProjectId, string Status, string? ProjectTypeCode, decimal? GrossFloorArea, string? Region, string? DeliveryMethod,
    DateOnly? StartDate, DateOnly? PlannedEndDate, DateOnly? ActualEndDate, decimal ContractValue, bool BenchmarkExcluded, string? BenchmarkExcludedReason,
    string? PricingType)
{
    public decimal CostIncurred { get; init; }
    public decimal CostCommitted { get; init; }
    public int CostEntries { get; init; }
    public decimal CostLabor { get; init; }
    public decimal CostMaterial { get; init; }
    public decimal CostEquipment { get; init; }
    public decimal CostSubcontract { get; init; }
    public decimal CostUncoded { get; init; }
    public decimal RevenueIncurred { get; init; }
    public int RevenueEntries { get; init; }
    public decimal? ApprovedBudget { get; init; }
    public int WbsFinished { get; init; }
    public int WbsOnTime { get; init; }
    public int WbsDelayDays { get; init; }
    public int InspectedWbs { get; init; }
    public int ReworkWbs { get; init; }
    public int FirstPassWbs { get; init; }
    public int InspectionsDone { get; init; }
    public int InspectionsFailed { get; init; }
    public int NcrCount { get; init; }
    public int NcrMajor { get; init; }
    public decimal Mandays { get; init; }
    public int Diaries { get; init; }
    public decimal AcceptedValue { get; init; }
    public int Acceptances { get; init; }
    public decimal EquipmentHours { get; init; }
    public int UsageLogs { get; init; }
    public decimal MaterialIssueValue { get; init; }
    public int StockDocuments { get; init; }
    public decimal CollectionWeightedDays { get; init; }
    public decimal CollectedAmount { get; init; }
    public int Collections { get; init; }
    public int PaidPayables { get; init; }
    public int PaidOnTime { get; init; }
    public decimal? CashMinCumulative { get; init; }
    public int CashDays { get; init; }
}

public sealed record PartnerFacts(long PartnerId)
{
    public int Deliveries { get; init; }
    public int DeliveriesOnTime { get; init; }
    public decimal? PriceIndex { get; init; }
    public int PricePoints { get; init; }
    public int IncomingInspections { get; init; }
    public int IncomingFailed { get; init; }
    public int Ncrs { get; init; }
    public int FieldIssues { get; init; }
}

/// <summary>One computed value (or the reason it could not be computed). Project attributes are copied so a data set never changes afterwards.</summary>
public sealed record ObservationRow(string DefinitionCode, long? ProjectId, long? PartnerId, string Status, decimal? Value, decimal? Numerator,
    decimal? Denominator, int SourceCount, string? ExclusionReason, DateOnly? PeriodFrom, DateOnly PeriodTo, string? ProjectStatus, string? ProjectTypeCode,
    string? AreaBand, string? ValueBand, string? Region, int? StartYear, string? PricingType, string? DeliveryMethod, decimal? GrossFloorArea);

public sealed record DataSetDto(long Id, DateOnly AsOfDate, string TriggerType, int ProjectCount, int PartnerCount, int ValidCount, int ExcludedCount,
    int SharedCount, bool IsCurrent, DateTime CreatedAt, string? CreatedByName);

// ------------------------------------------------------------------ comparison
public sealed record CompareRequest(long? ProjectId, string? ProjectTypeCode, string? AreaBand, string? ValueBand, string? Region, int? StartYearFrom,
    int? StartYearTo, string? PricingType, string? DeliveryMethod, IReadOnlyList<string>? Metrics, bool IncludeIndustry = false, long? DataSetId = null);

public sealed record Stats(int N, decimal? Min, decimal P25, decimal Median, decimal P75, decimal? Max, decimal Mean);

public sealed record SubjectValue(decimal? Value, string Status, string? ExclusionReason, decimal? Numerator, decimal? Denominator, int SourceCount,
    decimal? PercentRank, string? Position);

public sealed record PeerValue(long ProjectId, string ProjectCode, string ProjectName, decimal Value, int SourceCount);

public sealed record ReasonCount(string Reason, int Count);

public sealed record IndustryStats(string Status, string Message, int? ProjectCount, decimal? P25, decimal? Median, decimal? P75, string? Cell);

public sealed record MetricResult(DefinitionDto Definition, int SampleSize, int RequiredSample, bool Sufficient, bool Restricted, Stats? Stats,
    SubjectValue? Subject, IReadOnlyList<PeerValue> Peers, int HiddenPeers, int ExcludedCount, IReadOnlyList<ReasonCount> ExcludedReasons,
    IndustryStats? Industry, string Message);

public sealed record CriteriaDto(string ProjectTypeCode, string? ProjectTypeName, string? AreaBand, string? ValueBand, string? Region, int? StartYearFrom,
    int? StartYearTo, string? PricingType, string? DeliveryMethod);

public sealed record CompareResult(long DataSetId, DateOnly AsOfDate, CriteriaDto Criteria, long? ProjectId, string? ProjectCode, string? ProjectName,
    int CandidateProjects, IReadOnlyList<MetricResult> Metrics, IReadOnlyList<string> HiddenGroups, IReadOnlyList<string> Notes);

public sealed record CostCodeLine(string CostCode, string CostName, decimal Amount, decimal? PerM2, decimal? PeerMedianPerM2, int PeerCount, decimal? SharePct);

public sealed record ProjectBenchmarkDto(ProfileDto Profile, DataSetDto? DataSet, CompareResult? Comparison, string? NotComparableReason,
    IReadOnlyList<CostCodeLine> CostByCode, bool CanSeeCost);

// ------------------------------------------------------------------ saved comparisons
public sealed record SaveComparisonInput(string? Title, CompareRequest? Criteria);

public sealed record ComparisonListItem(long Id, string ComparisonNo, string Title, long? ProjectId, string? ProjectCode, long DataSetId, DateOnly AsOfDate,
    string Status, DateTime CreatedAt, string? CreatedByName, long CreatedBy);

public sealed record ComparisonRow(long Id, long CompanyId, string ComparisonNo, string Title, long? ProjectId, long DataSetId, string Criteria, string Status,
    DateTime CreatedAt, long CreatedBy);

public sealed record ComparisonDetail(ComparisonListItem Header, CompareResult Result);

// ------------------------------------------------------------------ rankings
public sealed record RankingItem(long ProjectId, string ProjectCode, string ProjectName, string Status, decimal Value, string PeerGroup, int PeerCount,
    decimal? PeerMedian, decimal? PeerP75, decimal? PercentRank, string? Position);

public sealed record RankingResult(DefinitionDto Definition, long? DataSetId, DateOnly? AsOfDate, IReadOnlyList<RankingItem> Items, int ExcludedCount,
    IReadOnlyList<ReasonCount> ExcludedReasons, string Message);

public sealed record CostRiskItem(long ProjectId, string ProjectCode, string ProjectName, decimal GrossFloorArea, decimal ExposurePerM2,
    decimal? BudgetPerM2, decimal PeerMedian, decimal PeerP75, int PeerCount, string PeerGroup, IReadOnlyList<string> Evidence);

public sealed record CostRiskResult(long? DataSetId, DateOnly? AsOfDate, IReadOnlyList<CostRiskItem> AtRisk, int Checked,
    IReadOnlyList<ReasonCount> NotChecked, string Message);

public sealed record SupplierRow(long PartnerId, string PartnerCode, string PartnerName, bool IsSupplier, bool IsSubcontractor,
    IReadOnlyDictionary<string, SupplierMetric> Metrics, decimal? EvaluationScore, int Evaluations);

public sealed record SupplierMetric(decimal? Value, string Status, string? ExclusionReason, int SourceCount, decimal? Numerator, decimal? Denominator);

public sealed record SupplierRanking(long? DataSetId, DateOnly? AsOfDate, IReadOnlyList<DefinitionDto> Definitions, IReadOnlyList<SupplierRow> Partners,
    int MinSourceCount, string Message);

// ------------------------------------------------------------------ consent
public sealed record ConsentState(string Category, string Name, string Decision, string? PolicyVersion, DateTime? DecidedAt, string? DecidedByName,
    int ContributedValues);

public sealed record ConsentHistoryItem(long Id, string Category, string Decision, string PolicyVersion, string? Note, DateTime DecidedAt, string? DecidedByName);

public sealed record ConsentDto(bool PoolEnabled, string PolicyVersion, string PolicyText, IReadOnlyList<ConsentState> Categories,
    IReadOnlyList<ConsentHistoryItem> History, int MinEnterprises, int MinProjects);

public sealed record ConsentDecision(string Category, bool Granted);
public sealed record ConsentInput(IReadOnlyList<ConsentDecision>? Decisions, string? PolicyVersion, string? Note);

public sealed record IndustryRow(string ProjectTypeCode, string? AreaBand, string? ValueBand, string? Region, int? StartYear, decimal Value);

public sealed record IndustryCell(int Enterprises, int Projects, decimal? P25, decimal? Median, decimal? P75);

/// <summary>Benchmark data access. Every read is limited to the tenant + company; peer visibility is applied by the service.</summary>
public interface IBenchmarkRepository
{
    Task<IReadOnlyList<DefinitionDto>> DefinitionsAsync();
    Task<IReadOnlyList<OptionDto>> ProjectTypesAsync(long tenantId);
    Task<ProjectProfileRow?> ProfileAsync(long tenantId, long companyId, long projectId);
    Task UpdateProfileAsync(long tenantId, long projectId, BenchmarkProfileInput i, long userId);

    Task<IReadOnlyList<ProjectFacts>> ProjectFactsAsync(long tenantId, long companyId, DateOnly asOf);
    Task<IReadOnlyList<PartnerFacts>> PartnerFactsAsync(long tenantId, long companyId, DateOnly asOf);

    Task AcquireComputeLockAsync(long tenantId, long companyId);
    Task<long> InsertDataSetAsync(long tenantId, long companyId, DateOnly asOf, string trigger, long? userId);
    Task InsertObservationsAsync(long tenantId, long companyId, long dataSetId, IReadOnlyList<ObservationRow> rows);
    Task FinishDataSetAsync(long dataSetId, int projects, int partners, int valid, int excluded, int shared);
    Task<DataSetDto?> CurrentDataSetAsync(long tenantId, long companyId);
    Task<DataSetDto?> DataSetAsync(long tenantId, long companyId, long id);
    Task<IReadOnlyList<DataSetDto>> DataSetsAsync(long tenantId, long companyId, int take);
    Task<IReadOnlyList<ObservationRow>> ObservationsAsync(long dataSetId, IReadOnlyCollection<string> codes);
    Task<IReadOnlyList<ObservationRow>> ProjectObservationsAsync(long dataSetId, long projectId);
    Task<IReadOnlyList<(long TenantId, long CompanyId)>> CompaniesDueAsync(DateOnly today);

    Task<HashSet<long>> ProjectIdsInScopeAsync(long tenantId, long companyId, ProjectScope scope, long userId);
    Task<IReadOnlyDictionary<long, (string Code, string Name, string Status)>> ProjectNamesAsync(long tenantId, IReadOnlyCollection<long> ids);
    Task<IReadOnlyList<(long ProjectId, string CostCode, string CostName, decimal Amount)>> CostByRootCodeAsync(long tenantId, IReadOnlyCollection<long> projectIds);

    Task<IReadOnlyList<(long Id, string Code, string Name, bool IsSupplier, bool IsSubcontractor, decimal? Score, int Evaluations)>> PartnersAsync(
        long tenantId, long companyId, IReadOnlyCollection<long> ids);

    Task<long> InsertComparisonAsync(long tenantId, long companyId, string no, string title, long? projectId, long dataSetId, string criteria, string result, long userId);
    Task<ComparisonRow?> ComparisonAsync(long tenantId, long companyId, long id);
    Task<IReadOnlyList<ComparisonListItem>> ComparisonsAsync(long tenantId, long companyId, long? projectId, bool includeArchived);
    Task SetComparisonStatusAsync(long id, string status, long userId);

    Task<IReadOnlyList<ConsentHistoryItem>> ConsentHistoryAsync(long tenantId, long companyId);
    Task InsertConsentAsync(long tenantId, long companyId, string category, string decision, string policyVersion, string? note, long userId);
    Task<int> DeletePoolAsync(string companyKey, string category);
    Task<int> ContributeAsync(string contributorKey, string companyKey, IReadOnlyList<(string ProjectKey, string Code, string Category, IndustryRow Row)> rows, DateOnly on);
    Task<IReadOnlyDictionary<string, int>> PoolCountsAsync(string companyKey);
    Task<IndustryCell> IndustryCellAsync(string code, string projectTypeCode, string? areaBand, string? valueBand);
}
