namespace Conbase.Application.Carbon;

/// <summary>S7 catalogue values. Emission factors are never part of it: every factor is entered by the company with its source.</summary>
public static class CarbonValues
{
    public const string Material = "MATERIAL", Fuel = "FUEL", Electricity = "ELECTRICITY", Water = "WATER", Transport = "TRANSPORT", Waste = "WASTE",
        Subcontract = "SUBCONTRACT", EquipmentRental = "EQUIPMENT_RENTAL", Other = "OTHER";

    public static readonly IReadOnlyDictionary<string, string> ActivityTypes = new Dictionary<string, string>
    {
        [Material] = "Vật liệu (sản xuất vật liệu)", [Fuel] = "Nhiên liệu", [Electricity] = "Điện", [Water] = "Nước", [Transport] = "Vận chuyển thuê ngoài",
        [Waste] = "Chất thải", [Subcontract] = "Nhà thầu phụ", [EquipmentRental] = "Thiết bị thuê", [Other] = "Khác",
    };

    /// <summary>Activity types a person may type in. Material comes only from posted stock documents (so it is never counted twice).</summary>
    public static readonly string[] ManualTypes = [Fuel, Electricity, Water, Transport, Waste, Subcontract, EquipmentRental, Other];

    public static readonly IReadOnlyDictionary<string, string> FuelTypes = new Dictionary<string, string>
    {
        ["DIESEL"] = "Dầu diesel", ["GASOLINE"] = "Xăng", ["LPG"] = "Khí hóa lỏng (LPG)", ["NATURAL_GAS"] = "Khí thiên nhiên", ["BIODIESEL"] = "Dầu sinh học",
    };
    /// <summary>Values allowed on eqp.Equipment.FuelType: the burnable fuels plus "electric" / "no fuel".</summary>
    public static readonly IReadOnlyDictionary<string, string> EquipmentFuelTypes = new Dictionary<string, string>(FuelTypes)
    {
        ["ELECTRIC"] = "Chạy điện (không đốt nhiên liệu)", ["NONE"] = "Không dùng nhiên liệu",
    };

    public static readonly IReadOnlyDictionary<string, string> Boundaries = new Dictionary<string, string>
    {
        ["COMBUSTION"] = "Đốt nhiên liệu (tại nguồn)", ["WELL_TO_WHEEL"] = "Toàn chu trình nhiên liệu", ["CRADLE_TO_GATE"] = "Khai thác → cổng nhà máy",
        ["CRADLE_TO_SITE"] = "Khai thác → công trường", ["GRID_AVERAGE"] = "Trung bình lưới điện", ["WASTE_TREATMENT"] = "Xử lý chất thải",
        ["SPEND_BASED"] = "Theo chi tiêu (VND)", ["OTHER"] = "Khác",
    };

    public static readonly IReadOnlyDictionary<string, string> DataQualities = new Dictionary<string, string>
    {
        ["MEASURED"] = "Đo đếm (công tơ, cân)", ["INVOICED"] = "Theo hóa đơn / phiếu giao", ["ESTIMATED"] = "Ước tính",
    };

    /// <summary>Units for non-material activities (material units are the material's own units of measure).</summary>
    public static readonly IReadOnlyDictionary<string, string> Units = new Dictionary<string, string>
    {
        ["L"] = "Lít", ["M3"] = "Mét khối", ["KG"] = "Kilôgam", ["TAN"] = "Tấn", ["KWH"] = "kWh", ["MWH"] = "MWh", ["KM"] = "Kilômét",
        ["TKM"] = "Tấn.km", ["GIO"] = "Giờ", ["VND"] = "VND (theo chi tiêu)",
    };

    /// <summary>Exact unit relations only (SI multiples). Anything else needs a conversion configured for the material.</summary>
    public static readonly IReadOnlyList<(string From, string To, decimal Factor)> ExactConversions =
    [
        ("TAN", "KG", 1000m), ("M3", "L", 1000m), ("MWH", "KWH", 1000m),
    ];

    public static readonly IReadOnlyDictionary<string, string> ScopeCategories = new Dictionary<string, string>
    {
        ["S1_EQUIPMENT_FUEL"] = "Nhiên liệu máy móc, xe công trình (thiết bị sở hữu / thuê tài chính)", ["S1_STATIONARY_FUEL"] = "Máy phát điện, thiết bị đốt nhiên liệu",
        ["S2_SITE_ELECTRICITY"] = "Điện công trường", ["S2_OFFICE_ELECTRICITY"] = "Điện văn phòng dự án",
        ["S3_MATERIAL"] = "Sản xuất vật liệu", ["S3_TRANSPORT"] = "Vận chuyển thuê ngoài", ["S3_SUBCONTRACT"] = "Nhà thầu phụ",
        ["S3_RENTED_EQUIPMENT"] = "Thiết bị thuê (nhiên liệu do bên cho thuê vận hành)", ["S3_WASTE"] = "Xử lý chất thải", ["S3_WATER"] = "Nước cấp", ["S3_OTHER"] = "Khác",
    };

    public const string Pending = "PENDING", Calculated = "CALCULATED", MissingFactor = "MISSING_FACTOR", UnitMismatch = "UNIT_MISMATCH", MissingData = "MISSING_DATA";
    public const string Manual = "MANUAL", StockIssue = "STOCK_ISSUE", StockReturn = "STOCK_RETURN", EquipmentUsage = "EQUIPMENT_USAGE";
    /// <summary>V073: invoiced purchase-order line never received into a warehouse – material delivered straight to site.</summary>
    public const string DirectDelivery = "DIRECT_DELIVERY";
    public const string Unverified = "UNVERIFIED", Verified = "VERIFIED";

    /// <summary>Statement attached to every dashboard and report – the system never claims certification or audit-readiness.</summary>
    public const string Disclaimer = "Số liệu phát thải tính theo hệ số do doanh nghiệp tự khai báo (Phát thải = Dữ liệu hoạt động × Hệ số phát thải). Đây là số liệu quản trị nội bộ, "
        + "chưa được kiểm toán hay xác minh độc lập, không phải tuyên bố đạt chứng nhận xanh hoặc tiêu chuẩn ESG nào.";

    /// <summary>
    /// Scope of a record. Fuel burnt by owned / leased machines is Scope 1; fuel of rented machines operated by the lessor is reported under Scope 3
    /// (rented equipment); electricity is Scope 2; the value-chain sources are Scope 3.
    /// </summary>
    public static (byte Scope, string Category) Classify(string type, string? hint)
    {
        return type switch
        {
            Fuel when hint == "RENTED" => (3, "S3_RENTED_EQUIPMENT"),
            Fuel when hint == "STATIONARY" => (1, "S1_STATIONARY_FUEL"),
            Fuel => (1, "S1_EQUIPMENT_FUEL"),
            Electricity when hint == "OFFICE" => (2, "S2_OFFICE_ELECTRICITY"),
            Electricity => (2, "S2_SITE_ELECTRICITY"),
            Material => (3, "S3_MATERIAL"),
            Transport => (3, "S3_TRANSPORT"),
            Subcontract => (3, "S3_SUBCONTRACT"),
            EquipmentRental => (3, "S3_RENTED_EQUIPMENT"),
            Waste => (3, "S3_WASTE"),
            Water => (3, "S3_WATER"),
            _ => (3, "S3_OTHER"),
        };
    }
}

// ------------------------------------------------------------------ factors
public sealed record FactorDto(long Id, string FactorCode, string Name, string ActivityType, long? MaterialId, string? MaterialCode, string? MaterialName,
    long? MaterialCategoryId, string? MaterialCategoryName, string? FuelType, string? SubType, string Unit, decimal Value, string GasBasis, string Source,
    int SourceYear, string VersionLabel, string Method, string Boundary, string? Region, DateOnly ValidFrom, DateOnly? ValidTo, string VerificationStatus,
    string? VerifiedByName, DateTime? VerifiedAt, long? VerificationDocumentId, string? VerificationNote, string Status, string? RetiredReason,
    long? SupersedesId, string? SupersedesCode, string? Note, DateTime CreatedAt, string? CreatedByName, long CreatedBy, int UsedBy);

public sealed record FactorInput(string? FactorCode, string? Name, string? ActivityType, long? MaterialId, long? MaterialCategoryId, string? FuelType,
    string? SubType, string? Unit, decimal? Value, string? GasBasis, string? Source, int? SourceYear, string? VersionLabel, string? Method, string? Boundary,
    string? Region, DateOnly? ValidFrom, DateOnly? ValidTo, long? SupersedesId, string? Note);

public sealed record ReasonInput(string? Reason);
public sealed record VerifyInput(long? DocumentId, string? Note);

/// <summary>The fields the calculation needs from a factor.</summary>
public sealed record FactorKey(long Id, string FactorCode, string ActivityType, long? MaterialId, long? MaterialCategoryId, string? FuelType, string? SubType,
    string Unit, decimal Value, DateOnly ValidFrom, DateOnly? ValidTo, string Status);

public sealed record UomConversionRow(long? MaterialId, string FromUom, string ToUom, decimal Factor);

// ------------------------------------------------------------------ activities
public sealed record ActivityInput(string? ActivityType, string? ScopeHint, DateOnly? ActivityDate, DateOnly? PeriodFrom, DateOnly? PeriodTo, decimal? Quantity,
    string? Unit, decimal? Hours, long? EquipmentId, long? PartnerId, string? FuelType, string? SubType, long? WbsItemId, string? Location,
    string? Description, long? DocumentId, string? DataQuality);

/// <summary>What the engine needs to calculate one record.</summary>
public sealed record ActivityCalc(long Id, string ActivityType, byte Scope, DateOnly ActivityDate, decimal Quantity, string Unit, long? MaterialId,
    long? MaterialCategoryId, string? FuelType, string? SubType, string CalcStatus, long? FactorId, decimal? EmissionKg);

public sealed record CalcResult(string Status, string? Note, long? FactorId, decimal? ConversionFactor, string? FactorUnit, decimal? FactorValue,
    decimal? EmissionKg, string? Method);

public sealed record ActivityDto(long Id, long ProjectId, string ProjectCode, string RecordNo, string ActivityType, byte Scope, string ScopeCategory,
    string SourceType, long? SourceId, string? SourceRef, DateOnly ActivityDate, DateOnly? PeriodFrom, DateOnly? PeriodTo, decimal Quantity, string Unit,
    decimal? Hours, long? MaterialId, string? MaterialCode, string? MaterialName, long? EquipmentId, string? EquipmentCode, string? EquipmentName,
    long? PartnerId, string? PartnerName, string? FuelType, string? SubType, long? WbsItemId, string? WbsCode, string? Location, string? Description,
    long? DocumentId, string? DocumentNo, string DataQuality, string CalcStatus, string? CalcNote, long? FactorId, string? FactorCode, decimal? EmissionKg,
    DateTime? CalculatedAt, string VerificationStatus, string? VerifiedByName, DateTime? VerifiedAt, string Status, string? VoidReason,
    DateTime CreatedAt, long? CreatedBy, string? CreatedByName, string RowVersion);

public sealed record EmissionRecordDto(long Id, long ActivityId, string RecordNo, string ActivityType, byte Scope, DateOnly ActivityDate, long FactorId,
    string FactorCode, string FactorName, string FactorSource, int FactorSourceYear, string FactorVersion, string FactorBoundary, string FactorVerification,
    decimal Quantity, string Unit, decimal ConversionFactor, string FactorUnit, decimal FactorValue, decimal EmissionKg, string Method, bool IsCurrent,
    DateTime CalculatedAt, string? CalculatedByName);

public sealed record ActivityDetail(ActivityDto Activity, IReadOnlyList<EmissionRecordDto> History);

public sealed record ActivityQuery(string? ActivityType, byte? Scope, string? CalcStatus, string? SourceType, DateOnly? From, DateOnly? To,
    bool IncludeVoid = false, int Page = 1, int PageSize = 50);

public sealed record SyncResult(int Added, int Updated, int Voided, int Calculated, int NotCalculated, int Changed);

// ------------------------------------------------------------------ dashboard
public sealed record ScopeTotal(byte Scope, decimal EmissionKg, int Records);
public sealed record NamedTotal(long? Id, string Code, string Name, decimal EmissionKg, int Records);
public sealed record MonthTotal(string Month, decimal Scope1Kg, decimal Scope2Kg, decimal Scope3Kg);
public sealed record StatusCount(string Status, int Records);
public sealed record MissingFactorGroup(string ActivityType, string Key, string KeyName, string Unit, int Records, decimal Quantity, DateOnly FirstDate, DateOnly LastDate);
public sealed record MissingDataItem(long ActivityId, string RecordNo, string ActivityType, string Status, string? Note);
public sealed record ProjectIntensity(long ProjectId, string ProjectCode, string ProjectName, decimal EmissionKg, decimal? GrossFloorArea, decimal? KgPerM2);
public sealed record TargetProgress(long Id, int TargetYear, byte? Scope, string TargetType, decimal TargetValue, decimal? Actual, decimal? PctOfTarget,
    string? Note, long? ProjectId);

public sealed record Completeness(int Total, int Calculated, int NotCalculated, decimal CalculatedPct, int Verified, decimal VerifiedPct,
    decimal EstimatedSharePct, IReadOnlyList<StatusCount> ByStatus);

public sealed record DashboardDto(DateOnly? From, DateOnly? To, long? ProjectId, string? ProjectCode, decimal TotalKg, IReadOnlyList<ScopeTotal> ByScope,
    IReadOnlyList<NamedTotal> ByCategory, IReadOnlyList<NamedTotal> ByProject, IReadOnlyList<NamedTotal> ByMaterial, IReadOnlyList<NamedTotal> ByEquipment,
    IReadOnlyList<NamedTotal> BySubcontractor, IReadOnlyList<MonthTotal> Monthly, decimal? GrossFloorArea, decimal? KgPerM2,
    IReadOnlyList<ProjectIntensity> Intensity, Completeness Completeness, IReadOnlyList<MissingFactorGroup> MissingFactors,
    IReadOnlyList<MissingDataItem> MissingData, IReadOnlyList<TargetProgress> Targets, IReadOnlyList<string> Assumptions, string Disclaimer);

// ------------------------------------------------------------------ anomalies, suggestions, options
public sealed record AnomalyDto(string Kind, string Severity, long? ProjectId, string? ProjectCode, long? EquipmentId, string? EquipmentCode,
    long? ActivityId, string? RecordNo, DateOnly? Date, string Message, IReadOnlyList<string> Evidence);

public sealed record SuggestionDto(string Code, string Title, string Detail, IReadOnlyList<string> Evidence);

public sealed record InsightDto(IReadOnlyList<AnomalyDto> Anomalies, IReadOnlyList<SuggestionDto> Suggestions, string Note);

public sealed record MaterialOptionInput(string? Label, long? MaterialId, decimal? Quantity, string? Unit);
public sealed record MaterialOptionsInput(IReadOnlyList<MaterialOptionInput>? Options, DateOnly? AsOf);
public sealed record MaterialOptionResult(string Label, long MaterialId, string MaterialCode, string MaterialName, decimal Quantity, string Unit, string Status,
    string? Note, string? FactorCode, string? FactorSource, int? FactorSourceYear, decimal? EmissionKg, decimal? DifferenceKg);
public sealed record MaterialOptionsResult(IReadOnlyList<MaterialOptionResult> Options, string Note);

// ------------------------------------------------------------------ targets, reports
public sealed record TargetInput(long? ProjectId, int? TargetYear, byte? Scope, string? TargetType, decimal? TargetValue, decimal? BaselineValue,
    int? BaselineYear, string? Note);
public sealed record TargetDto(long Id, long? ProjectId, string? ProjectCode, int TargetYear, byte? Scope, string TargetType, decimal TargetValue,
    decimal? BaselineValue, int? BaselineYear, string? Note, string Status, DateTime CreatedAt, string? CreatedByName);

public sealed record ReportInput(string? Title, long? ProjectId, DateOnly? PeriodFrom, DateOnly? PeriodTo);
public sealed record ReportListItem(long Id, string ReportNo, string Title, long? ProjectId, string? ProjectCode, DateOnly PeriodFrom, DateOnly PeriodTo,
    string Status, DateTime CreatedAt, string? CreatedByName);
public sealed record ReportRow(long Id, long CompanyId, string ReportNo, string Title, long? ProjectId, string? ProjectCode, DateOnly PeriodFrom,
    DateOnly PeriodTo, string Content, string Status, DateTime CreatedAt, string? CreatedByName);
public sealed record FactorUsed(string FactorCode, string Name, string ActivityType, decimal Value, string Unit, string GasBasis, string Source, int SourceYear,
    string VersionLabel, string Method, string Boundary, string VerificationStatus, int Records);
public sealed record ReportContent(string Status, string Disclaimer, DashboardDto Figures, IReadOnlyList<FactorUsed> Factors, IReadOnlyList<string> Assumptions,
    IReadOnlyList<string> DataGaps, IReadOnlyList<string> NotIncluded, DateTime GeneratedAt);
public sealed record ReportDto(ReportListItem Header, ReportContent Content);

public sealed record CatalogDto(IReadOnlyList<Option> ActivityTypes, IReadOnlyList<string> ManualTypes, IReadOnlyList<Option> FuelTypes,
    IReadOnlyList<Option> EquipmentFuelTypes, IReadOnlyList<Option> Boundaries, IReadOnlyList<Option> DataQualities, IReadOnlyList<Option> Units,
    IReadOnlyList<Option> ScopeCategories, IReadOnlyList<SubTypeOption> SubTypes, IReadOnlyList<Option> MaterialCategories, string Disclaimer);
public sealed record Option(string Code, string Name);
public sealed record SubTypeOption(string ActivityType, string SubType, string Unit, string FactorCode);

public sealed record EquipmentFuelInput(string? FuelType);
public sealed record EquipmentFuelDto(long Id, string EquipmentCode, string EquipmentName, string OwnershipType, string? FuelType);

/// <summary>Rows the synchronisation reads from ERP documents.</summary>
public sealed record StockSourceRow(long LineId, long ProjectId, string DocNo, string DocType, string DocStatus, DateOnly DocDate, long MaterialId,
    string MaterialName, decimal BaseQuantity, string BaseUom);
/// <summary>V073: an invoice line matched to an order line; Stocked = the order line has a posted warehouse receipt.</summary>
public sealed record DirectSourceRow(long MatchId, long ProjectId, string InvoiceNo, DateOnly InvoiceDate, long MaterialId, string MaterialName,
    decimal BaseQuantity, string BaseUom, bool Stocked);
public sealed record UsageSourceRow(long LogId, long ProjectId, long EquipmentId, string EquipmentCode, string OwnershipType, string? FuelType,
    DateOnly UsageDate, decimal FuelLiters, decimal Hours);
public sealed record ExistingSourceRow(long Id, string SourceType, long SourceId, long ProjectId, decimal Quantity, string? FuelType, byte Scope,
    string ScopeCategory, DateOnly ActivityDate, decimal? Hours, string Status);

public interface ICarbonRepository
{
    Task<IReadOnlyList<Option>> MaterialCategoriesAsync(long tenantId);
    Task<IReadOnlyList<SubTypeOption>> SubTypesAsync(long tenantId, long companyId);

    // factors
    Task<IReadOnlyList<FactorDto>> FactorsAsync(long tenantId, long companyId, string? activityType, string? status, string? search);
    Task<FactorDto?> FactorAsync(long tenantId, long companyId, long id);
    Task<bool> FactorCodeExistsAsync(long tenantId, long companyId, string code);
    Task<IReadOnlyList<FactorKey>> FactorKeysAsync(long tenantId, long companyId);
    Task<long> InsertFactorAsync(long tenantId, long companyId, FactorInput i, long userId);
    Task RetireFactorAsync(long id, string reason, DateOnly? validTo, long userId);
    Task VerifyFactorAsync(long id, long documentId, string? note, long userId);
    Task<(long Id, long CategoryId, string BaseUom, string Code, string Name)?> MaterialAsync(long tenantId, long materialId);
    Task<bool> MaterialCategoryExistsAsync(long tenantId, long categoryId);
    Task<bool> UomExistsAsync(long tenantId, string code);
    Task<IReadOnlyList<UomConversionRow>> ConversionsAsync(long tenantId);

    // activities
    Task<(IReadOnlyList<ActivityDto> Items, int Total)> ActivitiesAsync(long tenantId, long companyId, long projectId, ActivityQuery q);
    Task<ActivityDto?> ActivityAsync(long tenantId, long companyId, long id);
    Task<IReadOnlyList<EmissionRecordDto>> EmissionHistoryAsync(long activityId);
    Task<IReadOnlyList<EmissionRecordDto>> CurrentEmissionsAsync(long tenantId, long companyId, long projectId, DateOnly? from, DateOnly? to);
    Task<long> InsertActivityAsync(long tenantId, long companyId, long projectId, string recordNo, ActivityInput i, byte scope, string category,
        string sourceType, long? sourceId, string? sourceRef, long? materialId, long? userId);
    Task UpdateActivityAsync(long id, ActivityInput i, byte scope, string category, long userId);
    Task VoidActivityAsync(long id, string reason, long? userId);
    Task VerifyActivityAsync(long id, long userId);
    Task<IReadOnlyList<ActivityCalc>> CalcRowsAsync(long tenantId, long companyId, long? projectId, string? activityType);
    Task SaveCalculationAsync(long tenantId, long companyId, ActivityCalc a, CalcResult r, long? userId);

    // ERP sources
    Task<IReadOnlyList<StockSourceRow>> StockSourcesAsync(long tenantId, long companyId, long? projectId);
    Task<IReadOnlyList<DirectSourceRow>> DirectSourcesAsync(long tenantId, long companyId, long? projectId);
    /// <summary>Brings a voided ERP-sourced record back (its source is valid again): active, not calculated, ready for recalculation.</summary>
    Task ReactivateSourceActivityAsync(long id, decimal quantity, DateOnly date);
    Task<IReadOnlyList<UsageSourceRow>> UsageSourcesAsync(long tenantId, long companyId, long? projectId);
    Task<IReadOnlyList<ExistingSourceRow>> ExistingSourcesAsync(long tenantId, long companyId, long? projectId);
    Task UpdateSourceActivityAsync(long id, decimal quantity, decimal? hours, string? fuelType, byte scope, string category, DateOnly date);
    Task AcquireSyncLockAsync(long tenantId, long companyId);
    Task<IReadOnlyList<(long TenantId, long CompanyId)>> CompaniesWithSourcesAsync();

    // equipment
    Task<EquipmentFuelDto?> EquipmentAsync(long tenantId, long companyId, long id);
    Task SetEquipmentFuelAsync(long id, string? fuelType, long userId);
    Task<IReadOnlyList<EquipmentFuelDto>> EquipmentListAsync(long tenantId, long companyId);

    // dashboard
    Task<DashboardData> DashboardDataAsync(long tenantId, long companyId, IReadOnlyCollection<long> projectIds, DateOnly? from, DateOnly? to);
    Task<IReadOnlyList<(long Id, string Code, string Name, decimal? Gfa)>> ProjectsAsync(long tenantId, long companyId, IReadOnlyCollection<long> ids);
    Task<HashSet<long>> ProjectIdsInScopeAsync(long tenantId, long companyId, Conbase.Application.Abstractions.ProjectScope scope, long userId);
    Task<IReadOnlyList<FuelPoint>> FuelPointsAsync(long tenantId, long companyId, IReadOnlyCollection<long> projectIds, DateOnly from);
    Task<IReadOnlyList<ElectricityMonth>> ElectricityMonthsAsync(long tenantId, long companyId, IReadOnlyCollection<long> projectIds, DateOnly from);
    Task<bool> DocumentVisibleAsync(long tenantId, long companyId, long documentId, long? projectId);
    Task<bool> PartnerExistsAsync(long tenantId, long partnerId);
    Task<bool> WbsInProjectAsync(long projectId, long wbsItemId);
    Task<(string Code, string Status, decimal? Gfa)?> ProjectInfoAsync(long tenantId, long companyId, long projectId);

    // targets / reports
    Task<IReadOnlyList<TargetDto>> TargetsAsync(long tenantId, long companyId, long? projectId, bool includeArchived);
    Task<long> InsertTargetAsync(long tenantId, long companyId, TargetInput i, long userId);
    Task<TargetDto?> TargetAsync(long tenantId, long companyId, long id);
    Task ArchiveTargetAsync(long id, long userId);
    Task<IReadOnlyList<ReportListItem>> ReportsAsync(long tenantId, long companyId, long? projectId, bool includeArchived);
    Task<ReportRow?> ReportAsync(long tenantId, long companyId, long id);
    Task<long> InsertReportAsync(long tenantId, long companyId, string no, ReportInput i, string content, long userId);
    Task ArchiveReportAsync(long id, long userId);
    Task<IReadOnlyList<FactorUsed>> FactorsUsedAsync(long tenantId, long companyId, IReadOnlyCollection<long> projectIds, DateOnly from, DateOnly to);
}

public sealed record DashboardData(IReadOnlyList<ScopeTotal> ByScope, IReadOnlyList<NamedTotal> ByCategory, IReadOnlyList<NamedTotal> ByProject,
    IReadOnlyList<NamedTotal> ByMaterial, IReadOnlyList<NamedTotal> ByEquipment, IReadOnlyList<NamedTotal> BySubcontractor,
    IReadOnlyList<(string Month, byte Scope, decimal Kg)> Monthly, IReadOnlyList<StatusCount> ByStatus, int Verified, int Estimated, int Total,
    IReadOnlyList<MissingFactorGroup> MissingFactors, IReadOnlyList<MissingDataItem> MissingData);

public sealed record FuelPoint(long ActivityId, string RecordNo, long ProjectId, string ProjectCode, long EquipmentId, string EquipmentCode, DateOnly Date,
    decimal Liters, decimal Hours);
public sealed record ElectricityMonth(long ProjectId, string ProjectCode, string Month, decimal Kwh);
