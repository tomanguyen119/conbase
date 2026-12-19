using Conbase.Application.Abstractions;
using Conbase.Application.Carbon;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Dapper;

namespace Conbase.Infrastructure.Repositories;

/// <summary>
/// S7 carbon data access. Totals only ever add up CALCULATED records of ACTIVE activities; records without a value are counted separately and never
/// summed as zero. Project lists are passed as a comma-separated string (STRING_SPLIT) so a large scope cannot exceed the SQL parameter limit.
/// </summary>
public sealed class CarbonRepository(IDbSession db) : RepositoryBase(db), ICarbonRepository
{
    private static SqlCompat.ListParameter Ids(IReadOnlyCollection<long> ids) => SqlCompat.Csv(string.Join(',', ids));
    private static string InIds => $"(SELECT CAST(s.value AS bigint) FROM {SqlCompat.SplitCsv("@idList")} s)";

    // ------------------------------------------------------------------ catalogue
    public async Task<IReadOnlyList<Option>> MaterialCategoriesAsync(long tenantId) =>
        (await QueryAsync<Option>("""
            SELECT CAST(Id AS nvarchar(20)) AS Code, CategoryCode + N' – ' + CategoryName AS Name FROM mat.Category
            WHERE TenantId = @tenantId AND IsDeleted = 0 ORDER BY SortOrder, CategoryName
            """, new { tenantId })).ToList();

    public async Task<IReadOnlyList<SubTypeOption>> SubTypesAsync(long tenantId, long companyId) =>
        (await QueryAsync<SubTypeOption>("""
            SELECT ActivityType, SubType, Unit, FactorCode FROM esg.EmissionFactor
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Status = N'ACTIVE' AND SubType IS NOT NULL
            ORDER BY ActivityType, SubType, ValidFrom DESC
            """, new { tenantId, companyId })).ToList();

    // ------------------------------------------------------------------ factors
    private const string FactorSelect = """
        SELECT f.Id, f.FactorCode, f.Name, f.ActivityType, f.MaterialId, m.MaterialCode, m.MaterialName, f.MaterialCategoryId, c.CategoryName AS MaterialCategoryName,
               f.FuelType, f.SubType, f.Unit, f.Value, f.GasBasis, f.Source, f.SourceYear, f.VersionLabel, f.Method, f.Boundary, f.Region, f.ValidFrom, f.ValidTo,
               f.VerificationStatus, vu.FullName AS VerifiedByName, f.VerifiedAt, f.VerificationDocumentId, f.VerificationNote, f.Status, f.RetiredReason,
               f.SupersedesId, sf.FactorCode AS SupersedesCode, f.Note, f.CreatedAt, cu.FullName AS CreatedByName, f.CreatedBy,
               (SELECT COUNT(*) FROM esg.ActivityRecord a WHERE a.FactorId = f.Id AND a.Status = N'ACTIVE' AND a.CalcStatus = N'CALCULATED') AS UsedBy
        FROM esg.EmissionFactor f
        LEFT JOIN mat.Material m ON m.Id = f.MaterialId
        LEFT JOIN mat.Category c ON c.Id = f.MaterialCategoryId
        LEFT JOIN core.AppUser vu ON vu.Id = f.VerifiedBy
        LEFT JOIN core.AppUser cu ON cu.Id = f.CreatedBy
        LEFT JOIN esg.EmissionFactor sf ON sf.Id = f.SupersedesId
        """;

    public async Task<IReadOnlyList<FactorDto>> FactorsAsync(long tenantId, long companyId, string? activityType, string? status, string? search) =>
        (await QueryAsync<FactorDto>($"""
            {FactorSelect}
            WHERE f.TenantId = @tenantId AND f.CompanyId = @companyId AND (@activityType IS NULL OR f.ActivityType = @activityType)
              AND (@status IS NULL OR f.Status = @status)
              AND (@search IS NULL OR f.FactorCode LIKE @search OR f.Name LIKE @search OR f.Source LIKE @search OR f.SubType LIKE @search OR m.MaterialName LIKE @search)
            ORDER BY f.Status, f.ActivityType, f.FactorCode
            """, new { tenantId, companyId, activityType, status, search = Like(search) })).ToList();

    public Task<FactorDto?> FactorAsync(long tenantId, long companyId, long id) =>
        FirstAsync<FactorDto>($"{FactorSelect} WHERE f.TenantId = @tenantId AND f.CompanyId = @companyId AND f.Id = @id", new { tenantId, companyId, id });

    public async Task<bool> FactorCodeExistsAsync(long tenantId, long companyId, string code) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM esg.EmissionFactor WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @tenantId AND CompanyId = @companyId AND FactorCode = @code",
            new { tenantId, companyId, code }) > 0;

    public async Task<IReadOnlyList<FactorKey>> FactorKeysAsync(long tenantId, long companyId) =>
        (await QueryAsync<FactorKey>("""
            SELECT Id, FactorCode, ActivityType, MaterialId, MaterialCategoryId, FuelType, SubType, Unit, Value, ValidFrom, ValidTo, Status
            FROM esg.EmissionFactor WHERE TenantId = @tenantId AND CompanyId = @companyId
            """, new { tenantId, companyId })).ToList();

    public Task<long> InsertFactorAsync(long tenantId, long companyId, FactorInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT esg.EmissionFactor(TenantId, CompanyId, FactorCode, Name, ActivityType, MaterialId, MaterialCategoryId, FuelType, SubType, Unit, Value, GasBasis,
                Source, SourceYear, VersionLabel, Method, Boundary, Region, ValidFrom, ValidTo, SupersedesId, Note, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @FactorCode, @Name, @ActivityType, @MaterialId, @MaterialCategoryId, @FuelType, @SubType, @Unit, @Value, @GasBasis,
                @Source, @SourceYear, @VersionLabel, @Method, @Boundary, @Region, @ValidFrom, @ValidTo, @SupersedesId, @Note, @userId)
            """, new
        {
            tenantId, companyId, i.FactorCode, i.Name, i.ActivityType, i.MaterialId, i.MaterialCategoryId, i.FuelType, i.SubType, i.Unit, i.Value, i.GasBasis,
            i.Source, i.SourceYear, i.VersionLabel, i.Method, i.Boundary, i.Region, i.ValidFrom, i.ValidTo, i.SupersedesId, i.Note, userId,
        });

    public Task RetireFactorAsync(long id, string reason, DateOnly? validTo, long userId) =>
        ExecAsync("""
            UPDATE esg.EmissionFactor SET Status = N'RETIRED', RetiredReason = @reason,
                   ValidTo = CASE WHEN @validTo IS NULL THEN ValidTo WHEN ValidTo IS NULL OR ValidTo > @validTo THEN @validTo ELSE ValidTo END,
                   UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'ACTIVE'
            """, new { id, reason, validTo, userId });

    public Task VerifyFactorAsync(long id, long documentId, string? note, long userId) =>
        ExecAsync("""
            UPDATE esg.EmissionFactor SET VerificationStatus = N'VERIFIED', VerifiedBy = @userId, VerifiedAt = sysutcdatetime(), VerificationDocumentId = @documentId,
                   VerificationNote = @note, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND VerificationStatus = N'UNVERIFIED'
            """, new { id, documentId, note, userId });

    public async Task<(long Id, long CategoryId, string BaseUom, string Code, string Name)?> MaterialAsync(long tenantId, long materialId)
    {
        var r = await QueryAsync<(long, long, string, string, string)>("""
            SELECT m.Id, m.CategoryId, u.UomCode, m.MaterialCode, m.MaterialName FROM mat.Material m JOIN mat.Uom u ON u.Id = m.BaseUomId
            WHERE m.TenantId = @tenantId AND m.Id = @materialId AND m.IsDeleted = 0
            """, new { tenantId, materialId });
        return r.Select(x => ((long, long, string, string, string)?)x).FirstOrDefault();
    }

    public async Task<bool> MaterialCategoryExistsAsync(long tenantId, long categoryId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM mat.Category WHERE TenantId = @tenantId AND Id = @categoryId AND IsDeleted = 0", new { tenantId, categoryId }) > 0;

    public async Task<bool> UomExistsAsync(long tenantId, string code) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM mat.Uom WHERE UomCode = @code AND (TenantId IS NULL OR TenantId = @tenantId)", new { tenantId, code }) > 0;

    public async Task<IReadOnlyList<UomConversionRow>> ConversionsAsync(long tenantId) =>
        (await QueryAsync<UomConversionRow>("""
            SELECT c.MaterialId, f.UomCode AS FromUom, t.UomCode AS ToUom, CAST(c.Factor AS decimal(28,10)) AS Factor
            FROM mat.UomConversion c JOIN mat.Uom f ON f.Id = c.FromUomId JOIN mat.Uom t ON t.Id = c.ToUomId
            WHERE c.TenantId = @tenantId AND c.Factor > 0
            """, new { tenantId })).ToList();

    // ------------------------------------------------------------------ activities
    private static readonly string ActivitySelect = $"""
        SELECT a.Id, a.ProjectId, p.ProjectCode, a.RecordNo, a.ActivityType, a.Scope, a.ScopeCategory, a.SourceType, a.SourceId, a.SourceRef, a.ActivityDate,
               a.PeriodFrom, a.PeriodTo, a.Quantity, a.Unit, a.Hours, a.MaterialId, m.MaterialCode, m.MaterialName, a.EquipmentId, e.EquipmentCode, e.EquipmentName,
               a.PartnerId, pa.PartnerName, a.FuelType, a.SubType, a.WbsItemId, w.WbsCode, a.Location, a.Description, a.DocumentId, d.DocumentNo, a.DataQuality,
               a.CalcStatus, a.CalcNote, a.FactorId, f.FactorCode, a.EmissionKg, a.CalculatedAt, a.VerificationStatus, vu.FullName AS VerifiedByName, a.VerifiedAt,
               a.Status, a.VoidReason, a.CreatedAt, a.CreatedBy, cu.FullName AS CreatedByName, {RowVersionB64("a.RowVersion")} AS RowVersion
        FROM esg.ActivityRecord a
        JOIN prj.Project p ON p.Id = a.ProjectId
        LEFT JOIN mat.Material m ON m.Id = a.MaterialId
        LEFT JOIN eqp.Equipment e ON e.Id = a.EquipmentId
        LEFT JOIN core.Partner pa ON pa.Id = a.PartnerId
        LEFT JOIN prj.WbsItem w ON w.Id = a.WbsItemId
        LEFT JOIN doc.Document d ON d.Id = a.DocumentId
        LEFT JOIN esg.EmissionFactor f ON f.Id = a.FactorId
        LEFT JOIN core.AppUser vu ON vu.Id = a.VerifiedBy
        LEFT JOIN core.AppUser cu ON cu.Id = a.CreatedBy
        """;

    public async Task<(IReadOnlyList<ActivityDto> Items, int Total)> ActivitiesAsync(long tenantId, long companyId, long projectId, ActivityQuery q)
    {
        const string where = """
            WHERE a.TenantId = @tenantId AND a.CompanyId = @companyId AND a.ProjectId = @projectId
              AND (@includeVoid = 1 OR a.Status = N'ACTIVE')
              AND (@type IS NULL OR a.ActivityType = @type) AND (@scope IS NULL OR a.Scope = @scope) AND (@calc IS NULL OR a.CalcStatus = @calc)
              AND (@source IS NULL OR a.SourceType = @source) AND (@from IS NULL OR a.ActivityDate >= @from) AND (@to IS NULL OR a.ActivityDate <= @to)
            """;
        var p = new
        {
            tenantId, companyId, projectId, includeVoid = q.IncludeVoid ? 1 : 0, type = q.ActivityType, scope = q.Scope, calc = q.CalcStatus,
            source = q.SourceType, from = q.From, to = q.To, skip = (q.Page - 1) * q.PageSize, take = q.PageSize,
        };
        using var grid = await MultiAsync($"""
            SELECT COUNT(*) FROM esg.ActivityRecord a {where};
            {ActivitySelect} {where} ORDER BY a.ActivityDate DESC, a.Id DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY;
            """, p);
        var total = await grid.ReadSingleAsync<int>();
        return ((await grid.ReadAsync<ActivityDto>()).ToList(), total);
    }

    public Task<ActivityDto?> ActivityAsync(long tenantId, long companyId, long id) =>
        FirstAsync<ActivityDto>($"{ActivitySelect} WHERE a.TenantId = @tenantId AND a.CompanyId = @companyId AND a.Id = @id", new { tenantId, companyId, id });

    private const string EmissionSelect = """
        SELECT r.Id, r.ActivityId, a.RecordNo, a.ActivityType, r.Scope, a.ActivityDate, r.FactorId, f.FactorCode, f.Name AS FactorName, f.Source AS FactorSource,
               f.SourceYear AS FactorSourceYear, f.VersionLabel AS FactorVersion, f.Boundary AS FactorBoundary, f.VerificationStatus AS FactorVerification,
               r.Quantity, r.Unit, r.ConversionFactor, r.FactorUnit, r.FactorValue, r.EmissionKg, r.Method, r.IsCurrent, r.CalculatedAt, u.FullName AS CalculatedByName
        FROM esg.EmissionRecord r
        JOIN esg.ActivityRecord a ON a.Id = r.ActivityId
        JOIN esg.EmissionFactor f ON f.Id = r.FactorId
        LEFT JOIN core.AppUser u ON u.Id = r.CalculatedBy
        """;

    public async Task<IReadOnlyList<EmissionRecordDto>> EmissionHistoryAsync(long activityId) =>
        (await QueryAsync<EmissionRecordDto>($"{EmissionSelect} WHERE r.ActivityId = @activityId ORDER BY r.Id DESC", new { activityId })).ToList();

    public async Task<IReadOnlyList<EmissionRecordDto>> CurrentEmissionsAsync(long tenantId, long companyId, long projectId, DateOnly? from, DateOnly? to) =>
        (await QueryAsync<EmissionRecordDto>($"""
            {EmissionSelect}
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND a.ProjectId = @projectId AND r.IsCurrent = 1 AND a.Status = N'ACTIVE'
              AND (@from IS NULL OR a.ActivityDate >= @from) AND (@to IS NULL OR a.ActivityDate <= @to)
            ORDER BY a.ActivityDate DESC, r.Id DESC
            """, new { tenantId, companyId, projectId, from, to })).ToList();

    public Task<long> InsertActivityAsync(long tenantId, long companyId, long projectId, string recordNo, ActivityInput i, byte scope, string category,
        string sourceType, long? sourceId, string? sourceRef, long? materialId, long? userId) =>
        ScalarAsync<long>("""
            INSERT esg.ActivityRecord(TenantId, CompanyId, ProjectId, RecordNo, ActivityType, Scope, ScopeCategory, SourceType, SourceId, SourceRef, ActivityDate,
                PeriodFrom, PeriodTo, Quantity, Unit, Hours, MaterialId, EquipmentId, PartnerId, FuelType, SubType, WbsItemId, Location, Description, DocumentId,
                DataQuality, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @projectId, @recordNo, @ActivityType, @scope, @category, @sourceType, @sourceId, @sourceRef, @ActivityDate,
                @PeriodFrom, @PeriodTo, @Quantity, @Unit, @Hours, @materialId, @EquipmentId, @PartnerId, @FuelType, @SubType, @WbsItemId, @Location, @Description,
                @DocumentId, @DataQuality, @userId)
            """, new
        {
            tenantId, companyId, projectId, recordNo, i.ActivityType, scope, category, sourceType, sourceId, sourceRef, i.ActivityDate, i.PeriodFrom, i.PeriodTo,
            i.Quantity, i.Unit, i.Hours, materialId, i.EquipmentId, i.PartnerId, i.FuelType, i.SubType, i.WbsItemId, i.Location, i.Description, i.DocumentId,
            i.DataQuality, userId,
        });

    public Task UpdateActivityAsync(long id, ActivityInput i, byte scope, string category, long userId) =>
        ExecAsync("""
            UPDATE esg.ActivityRecord SET ActivityType = @ActivityType, Scope = @scope, ScopeCategory = @category, ActivityDate = @ActivityDate,
                   PeriodFrom = @PeriodFrom, PeriodTo = @PeriodTo, Quantity = @Quantity, Unit = @Unit, Hours = @Hours, EquipmentId = @EquipmentId,
                   PartnerId = @PartnerId, FuelType = @FuelType, SubType = @SubType, WbsItemId = @WbsItemId, Location = @Location, Description = @Description,
                   DocumentId = @DocumentId, DataQuality = @DataQuality, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND SourceType = N'MANUAL' AND Status = N'ACTIVE' AND VerificationStatus = N'UNVERIFIED'
            """, new
        {
            id, i.ActivityType, scope, category, i.ActivityDate, i.PeriodFrom, i.PeriodTo, i.Quantity, i.Unit, i.Hours, i.EquipmentId, i.PartnerId, i.FuelType,
            i.SubType, i.WbsItemId, i.Location, i.Description, i.DocumentId, i.DataQuality, userId,
        });

    public Task VoidActivityAsync(long id, string reason, long? userId) =>
        ExecAsync("""
            UPDATE esg.ActivityRecord SET Status = N'VOID', VoidReason = @reason, VoidedBy = @userId, VoidedAt = sysutcdatetime(), UpdatedAt = sysutcdatetime(),
                   UpdatedBy = @userId
            WHERE Id = @id AND Status = N'ACTIVE';
            UPDATE esg.EmissionRecord SET IsCurrent = 0 WHERE ActivityId = @id AND IsCurrent = 1;
            """, new { id, reason, userId });

    public Task VerifyActivityAsync(long id, long userId) =>
        ExecAsync("""
            UPDATE esg.ActivityRecord SET VerificationStatus = N'VERIFIED', VerifiedBy = @userId, VerifiedAt = sysutcdatetime(), UpdatedAt = sysutcdatetime(),
                   UpdatedBy = @userId
            WHERE Id = @id AND VerificationStatus = N'UNVERIFIED' AND Status = N'ACTIVE'
            """, new { id, userId });

    public async Task<IReadOnlyList<ActivityCalc>> CalcRowsAsync(long tenantId, long companyId, long? projectId, string? activityType) =>
        (await QueryAsync<ActivityCalc>("""
            SELECT a.Id, a.ActivityType, a.Scope, a.ActivityDate, a.Quantity, a.Unit, a.MaterialId, m.CategoryId AS MaterialCategoryId, a.FuelType, a.SubType,
                   a.CalcStatus, a.FactorId, a.EmissionKg
            FROM esg.ActivityRecord a LEFT JOIN mat.Material m ON m.Id = a.MaterialId
            WHERE a.TenantId = @tenantId AND a.CompanyId = @companyId AND a.Status = N'ACTIVE'
              AND (@projectId IS NULL OR a.ProjectId = @projectId) AND (@activityType IS NULL OR a.ActivityType = @activityType)
            """, new { tenantId, companyId, projectId, activityType })).ToList();

    public Task SaveCalculationAsync(long tenantId, long companyId, ActivityCalc a, CalcResult r, long? userId) =>
        ExecAsync("""
            UPDATE esg.ActivityRecord SET CalcStatus = @Status, CalcNote = @Note, FactorId = @FactorId, EmissionKg = @EmissionKg, CalculatedAt = sysutcdatetime()
            WHERE Id = @id;
            UPDATE esg.EmissionRecord SET IsCurrent = 0 WHERE ActivityId = @id AND IsCurrent = 1;
            IF @Status = N'CALCULATED'
                INSERT esg.EmissionRecord(TenantId, CompanyId, ActivityId, FactorId, Scope, Quantity, Unit, ConversionFactor, FactorUnit, FactorValue, EmissionKg,
                    Method, IsCurrent, CalculatedBy)
                VALUES (@tenantId, @companyId, @id, @FactorId, @scope, @quantity, @unit, @ConversionFactor, @FactorUnit, @FactorValue, @EmissionKg, @Method, 1, @userId);
            """, new
        {
            tenantId, companyId, id = a.Id, r.Status, r.Note, r.FactorId, r.EmissionKg, r.ConversionFactor, r.FactorUnit, r.FactorValue, r.Method,
            scope = a.Scope, quantity = a.Quantity, unit = a.Unit, userId = userId is > 0 ? userId : null,
        });

    // ------------------------------------------------------------------ ERP sources
    public async Task<IReadOnlyList<StockSourceRow>> StockSourcesAsync(long tenantId, long companyId, long? projectId) =>
        (await QueryAsync<StockSourceRow>("""
            SELECT l.Id AS LineId, d.ProjectId, d.DocNo, d.DocType, d.Status AS DocStatus, d.DocDate, l.MaterialId, m.MaterialName, l.BaseQuantity, u.UomCode AS BaseUom
            FROM inv.StockDocumentLine l
            JOIN inv.StockDocument d ON d.Id = l.DocumentId
            JOIN mat.Material m ON m.Id = l.MaterialId
            JOIN mat.Uom u ON u.Id = m.BaseUomId
            WHERE d.TenantId = @tenantId AND d.CompanyId = @companyId AND d.IsDeleted = 0 AND d.ProjectId IS NOT NULL
              AND d.DocType IN (N'ISSUE', N'RETURN_FROM_SITE') AND d.Status IN (N'POSTED', N'CANCELLED')
              AND (@projectId IS NULL OR d.ProjectId = @projectId)
            ORDER BY d.DocDate, l.Id
            """, new { tenantId, companyId, projectId })).ToList();

    public async Task<IReadOnlyList<DirectSourceRow>> DirectSourcesAsync(long tenantId, long companyId, long? projectId) =>
        (await QueryAsync<DirectSourceRow>("""
            SELECT x.Id AS MatchId, i.ProjectId, i.InvoiceNo, i.InvoiceDate, pol.MaterialId, m.MaterialName,
                   CAST(x.Quantity * ISNULL(pol.BaseFactor, 1) AS decimal(19,6)) AS BaseQuantity, u.UomCode AS BaseUom,
                   CAST(CASE WHEN EXISTS (SELECT 1 FROM inv.StockDocumentLine sl JOIN inv.StockDocument sd ON sd.Id = sl.DocumentId
                                          WHERE sl.PoLineId = pol.Id AND sd.DocType = N'RECEIPT' AND sd.Status = N'POSTED' AND sd.IsDeleted = 0)
                             THEN 1 ELSE 0 END AS bit) AS Stocked
            FROM fin.ApInvoiceLineMatch x
            JOIN fin.ApInvoiceLine il ON il.Id = x.InvoiceLineId
            JOIN fin.ApInvoice i ON i.Id = il.ApInvoiceId
            JOIN pur.PurchaseOrderLine pol ON pol.Id = x.PoLineId
            JOIN mat.Material m ON m.Id = pol.MaterialId
            JOIN mat.Uom u ON u.Id = m.BaseUomId
            WHERE i.TenantId = @tenantId AND i.CompanyId = @companyId AND i.IsDeleted = 0 AND i.Status = N'POSTED'
              AND (@projectId IS NULL OR i.ProjectId = @projectId)
            ORDER BY i.InvoiceDate, x.Id
            """, new { tenantId, companyId, projectId })).ToList();

    public Task ReactivateSourceActivityAsync(long id, decimal quantity, DateOnly date) =>
        ExecAsync("""
            UPDATE esg.ActivityRecord SET Status = N'ACTIVE', VoidReason = NULL, VoidedBy = NULL, VoidedAt = NULL, Quantity = @quantity, ActivityDate = @date,
                   CalcStatus = N'PENDING', EmissionKg = NULL, UpdatedAt = sysutcdatetime()
            WHERE Id = @id AND Status = N'VOID'
            """, new { id, quantity, date });

    public async Task<IReadOnlyList<UsageSourceRow>> UsageSourcesAsync(long tenantId, long companyId, long? projectId) =>
        (await QueryAsync<UsageSourceRow>("""
            SELECT g.Id AS LogId, g.ProjectId, g.EquipmentId, e.EquipmentCode, e.OwnershipType, e.FuelType, g.UsageDate, g.FuelLiters, ISNULL(g.Hours, 0) AS Hours
            FROM eqp.UsageLog g
            JOIN eqp.Equipment e ON e.Id = g.EquipmentId
            JOIN prj.Project p ON p.Id = g.ProjectId
            WHERE e.TenantId = @tenantId AND e.CompanyId = @companyId AND p.CompanyId = @companyId AND g.FuelLiters > 0
              AND (@projectId IS NULL OR g.ProjectId = @projectId)
            ORDER BY g.UsageDate, g.Id
            """, new { tenantId, companyId, projectId })).ToList();

    public async Task<IReadOnlyList<ExistingSourceRow>> ExistingSourcesAsync(long tenantId, long companyId, long? projectId) =>
        (await QueryAsync<ExistingSourceRow>("""
            SELECT Id, SourceType, SourceId, ProjectId, Quantity, FuelType, Scope, ScopeCategory, ActivityDate, Hours, Status
            FROM esg.ActivityRecord
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND SourceId IS NOT NULL AND (@projectId IS NULL OR ProjectId = @projectId)
            """, new { tenantId, companyId, projectId })).ToList();

    public Task UpdateSourceActivityAsync(long id, decimal quantity, decimal? hours, string? fuelType, byte scope, string category, DateOnly date) =>
        ExecAsync("""
            UPDATE esg.ActivityRecord SET Quantity = @quantity, Hours = @hours, FuelType = @fuelType, Scope = @scope, ScopeCategory = @category, ActivityDate = @date,
                   UpdatedAt = sysutcdatetime()
            WHERE Id = @id AND Status = N'ACTIVE'
            """, new { id, quantity, hours, fuelType, scope, category, date });

    public Task AcquireSyncLockAsync(long tenantId, long companyId) =>
        ExecAsync("""
            DECLARE @r int;
            EXEC @r = sp_getapplock @Resource = @res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 60000;
            IF @r < 0 THROW 50001, N'Đang có một lần đồng bộ / tính lại carbon khác cho doanh nghiệp này. Vui lòng thử lại sau.', 1;
            """, new { res = $"esg:{tenantId}:{companyId}" });

    public async Task<IReadOnlyList<(long TenantId, long CompanyId)>> CompaniesWithSourcesAsync() =>
        (await QueryAsync<(long, long)>("""
            SELECT TenantId, CompanyId FROM esg.EmissionFactor
            UNION SELECT TenantId, CompanyId FROM esg.ActivityRecord
            UNION SELECT d.TenantId, d.CompanyId FROM inv.StockDocument d
                  WHERE d.ProjectId IS NOT NULL AND d.DocType IN (N'ISSUE', N'RETURN_FROM_SITE') AND d.Status = N'POSTED' AND d.IsDeleted = 0
            UNION SELECT e.TenantId, e.CompanyId FROM eqp.UsageLog g JOIN eqp.Equipment e ON e.Id = g.EquipmentId WHERE g.FuelLiters > 0
            """)).ToList();

    // ------------------------------------------------------------------ equipment
    public Task<EquipmentFuelDto?> EquipmentAsync(long tenantId, long companyId, long id) =>
        FirstAsync<EquipmentFuelDto>("""
            SELECT Id, EquipmentCode, EquipmentName, OwnershipType, FuelType FROM eqp.Equipment
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND IsDeleted = 0
            """, new { tenantId, companyId, id });

    public Task SetEquipmentFuelAsync(long id, string? fuelType, long userId) =>
        ExecAsync("UPDATE eqp.Equipment SET FuelType = @fuelType, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id", new { id, fuelType, userId });

    public async Task<IReadOnlyList<EquipmentFuelDto>> EquipmentListAsync(long tenantId, long companyId) =>
        (await QueryAsync<EquipmentFuelDto>("""
            SELECT Id, EquipmentCode, EquipmentName, OwnershipType, FuelType FROM eqp.Equipment
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0 ORDER BY EquipmentCode
            """, new { tenantId, companyId })).ToList();

    // ------------------------------------------------------------------ dashboard
    public async Task<DashboardData> DashboardDataAsync(long tenantId, long companyId, IReadOnlyCollection<long> projectIds, DateOnly? from, DateOnly? to)
    {
        if (projectIds.Count == 0)
            return new DashboardData([], [], [], [], [], [], [], [], 0, 0, 0, [], []);
        var baseWhere = $"""
            a.TenantId = @tenantId AND a.CompanyId = @companyId AND a.Status = N'ACTIVE' AND a.ProjectId IN {InIds}
            AND (@from IS NULL OR a.ActivityDate >= @from) AND (@to IS NULL OR a.ActivityDate <= @to)
            """;
        var calc = baseWhere + " AND a.CalcStatus = N'CALCULATED'";
        using var g = await MultiAsync($"""
            SELECT a.Scope, SUM(a.EmissionKg) AS EmissionKg, COUNT(*) AS Records FROM esg.ActivityRecord a WHERE {calc} GROUP BY a.Scope ORDER BY a.Scope;
            SELECT CAST(NULL AS bigint) AS Id, a.ScopeCategory AS Code, a.ScopeCategory AS Name, SUM(a.EmissionKg) AS EmissionKg, COUNT(*) AS Records
              FROM esg.ActivityRecord a WHERE {calc} GROUP BY a.ScopeCategory ORDER BY SUM(a.EmissionKg) DESC;
            SELECT p.Id, p.ProjectCode AS Code, p.ProjectName AS Name, SUM(a.EmissionKg) AS EmissionKg, COUNT(*) AS Records
              FROM esg.ActivityRecord a JOIN prj.Project p ON p.Id = a.ProjectId WHERE {calc} GROUP BY p.Id, p.ProjectCode, p.ProjectName ORDER BY SUM(a.EmissionKg) DESC;
            SELECT TOP 20 m.Id, m.MaterialCode AS Code, m.MaterialName AS Name, SUM(a.EmissionKg) AS EmissionKg, COUNT(*) AS Records
              FROM esg.ActivityRecord a JOIN mat.Material m ON m.Id = a.MaterialId WHERE {calc} GROUP BY m.Id, m.MaterialCode, m.MaterialName ORDER BY SUM(a.EmissionKg) DESC;
            SELECT TOP 20 e.Id, e.EquipmentCode AS Code, e.EquipmentName AS Name, SUM(a.EmissionKg) AS EmissionKg, COUNT(*) AS Records
              FROM esg.ActivityRecord a JOIN eqp.Equipment e ON e.Id = a.EquipmentId WHERE {calc} GROUP BY e.Id, e.EquipmentCode, e.EquipmentName ORDER BY SUM(a.EmissionKg) DESC;
            SELECT TOP 20 pa.Id, pa.PartnerCode AS Code, pa.PartnerName AS Name, SUM(a.EmissionKg) AS EmissionKg, COUNT(*) AS Records
              FROM esg.ActivityRecord a JOIN core.Partner pa ON pa.Id = a.PartnerId WHERE {calc} AND a.ActivityType = N'SUBCONTRACT'
              GROUP BY pa.Id, pa.PartnerCode, pa.PartnerName ORDER BY SUM(a.EmissionKg) DESC;
            SELECT CONVERT(char(7), a.ActivityDate, 126) AS Month, a.Scope, SUM(a.EmissionKg) AS Kg FROM esg.ActivityRecord a WHERE {calc}
              GROUP BY CONVERT(char(7), a.ActivityDate, 126), a.Scope;
            SELECT a.CalcStatus AS Status, COUNT(*) AS Records FROM esg.ActivityRecord a WHERE {baseWhere} GROUP BY a.CalcStatus;
            SELECT SUM(CASE WHEN a.VerificationStatus = N'VERIFIED' THEN 1 ELSE 0 END) AS Verified,
                   SUM(CASE WHEN a.DataQuality = N'ESTIMATED' THEN 1 ELSE 0 END) AS Estimated, COUNT(*) AS Total
              FROM esg.ActivityRecord a WHERE {baseWhere};
            SELECT a.ActivityType,
                   CASE a.ActivityType WHEN N'MATERIAL' THEN N'material:' + CAST(a.MaterialId AS nvarchar(20)) WHEN N'FUEL' THEN N'fuel:' + a.FuelType
                        ELSE N'sub:' + a.SubType END AS [Key],
                   CASE a.ActivityType WHEN N'MATERIAL' THEN MAX(m.MaterialCode) + N' – ' + MAX(m.MaterialName) WHEN N'FUEL' THEN a.FuelType ELSE a.SubType END AS KeyName,
                   a.Unit, COUNT(*) AS Records, SUM(a.Quantity) AS Quantity, MIN(a.ActivityDate) AS FirstDate, MAX(a.ActivityDate) AS LastDate
              FROM esg.ActivityRecord a LEFT JOIN mat.Material m ON m.Id = a.MaterialId
              WHERE {baseWhere} AND a.CalcStatus = N'MISSING_FACTOR'
              GROUP BY a.ActivityType, a.MaterialId, a.FuelType, a.SubType, a.Unit ORDER BY COUNT(*) DESC;
            SELECT TOP 50 a.Id AS ActivityId, a.RecordNo, a.ActivityType, a.CalcStatus AS Status, a.CalcNote AS Note
              FROM esg.ActivityRecord a WHERE {baseWhere} AND a.CalcStatus IN (N'UNIT_MISMATCH', N'MISSING_DATA', N'PENDING') ORDER BY a.ActivityDate DESC;
            """, new { tenantId, companyId, idList = Ids(projectIds), from, to });
        var byScope = (await g.ReadAsync<ScopeTotal>()).ToList();
        var byCategory = (await g.ReadAsync<NamedTotal>())
            .Select(c => c with { Name = CarbonValues.ScopeCategories.GetValueOrDefault(c.Code, c.Code) }).ToList();
        var byProject = (await g.ReadAsync<NamedTotal>()).ToList();
        var byMaterial = (await g.ReadAsync<NamedTotal>()).ToList();
        var byEquipment = (await g.ReadAsync<NamedTotal>()).ToList();
        var bySub = (await g.ReadAsync<NamedTotal>()).ToList();
        var monthly = (await g.ReadAsync<(string Month, byte Scope, decimal Kg)>()).ToList();
        var byStatus = (await g.ReadAsync<StatusCount>()).ToList();
        var counts = await g.ReadSingleAsync<(int? Verified, int? Estimated, int Total)>();
        var missingFactors = (await g.ReadAsync<MissingFactorGroup>())
            .Select(m => m.ActivityType == CarbonValues.Fuel ? m with { KeyName = CarbonValues.FuelTypes.GetValueOrDefault(m.KeyName, m.KeyName) } : m).ToList();
        var missingData = (await g.ReadAsync<MissingDataItem>()).ToList();
        return new DashboardData(byScope, byCategory, byProject, byMaterial, byEquipment, bySub, monthly, byStatus, counts.Verified ?? 0, counts.Estimated ?? 0,
            counts.Total, missingFactors, missingData);
    }

    public async Task<IReadOnlyList<(long Id, string Code, string Name, decimal? Gfa)>> ProjectsAsync(long tenantId, long companyId, IReadOnlyCollection<long> ids) =>
        ids.Count == 0 ? [] : (await QueryAsync<(long, string, string, decimal?)>($"""
            SELECT Id, ProjectCode, ProjectName, GrossFloorArea FROM prj.Project WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id IN {InIds}
            """, new { tenantId, companyId, idList = Ids(ids) })).ToList();

    public async Task<HashSet<long>> ProjectIdsInScopeAsync(long tenantId, long companyId, ProjectScope scope, long userId)
    {
        if (scope.IsEmpty) return [];
        return (await QueryAsync<long>($"""
            SELECT p.Id FROM prj.Project p WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND p.IsDeleted = 0 AND {ScopeSql.ProjectPredicate}
            """, ScopeSql.Params(scope, userId, new { tenantId, companyId }))).ToHashSet();
    }

    public async Task<IReadOnlyList<FuelPoint>> FuelPointsAsync(long tenantId, long companyId, IReadOnlyCollection<long> projectIds, DateOnly from) =>
        projectIds.Count == 0 ? [] : (await QueryAsync<FuelPoint>($"""
            SELECT a.Id AS ActivityId, a.RecordNo, a.ProjectId, p.ProjectCode, a.EquipmentId, e.EquipmentCode, a.ActivityDate AS Date, a.Quantity AS Liters,
                   ISNULL(a.Hours, 0) AS Hours
            FROM esg.ActivityRecord a JOIN prj.Project p ON p.Id = a.ProjectId JOIN eqp.Equipment e ON e.Id = a.EquipmentId
            WHERE a.TenantId = @tenantId AND a.CompanyId = @companyId AND a.Status = N'ACTIVE' AND a.ActivityType = N'FUEL' AND a.Unit = N'L'
              AND a.Hours IS NOT NULL AND a.ActivityDate >= @from AND a.ProjectId IN {InIds}
            """, new { tenantId, companyId, from, idList = Ids(projectIds) })).ToList();

    public async Task<IReadOnlyList<ElectricityMonth>> ElectricityMonthsAsync(long tenantId, long companyId, IReadOnlyCollection<long> projectIds, DateOnly from) =>
        projectIds.Count == 0 ? [] : (await QueryAsync<ElectricityMonth>($"""
            SELECT a.ProjectId, p.ProjectCode, CONVERT(char(7), a.ActivityDate, 126) AS Month,
                   SUM(CASE a.Unit WHEN N'MWH' THEN a.Quantity * 1000 ELSE a.Quantity END) AS Kwh
            FROM esg.ActivityRecord a JOIN prj.Project p ON p.Id = a.ProjectId
            WHERE a.TenantId = @tenantId AND a.CompanyId = @companyId AND a.Status = N'ACTIVE' AND a.ActivityType = N'ELECTRICITY' AND a.Unit IN (N'KWH', N'MWH')
              AND a.ActivityDate >= @from AND a.ProjectId IN {InIds}
            GROUP BY a.ProjectId, p.ProjectCode, CONVERT(char(7), a.ActivityDate, 126)
            """, new { tenantId, companyId, from, idList = Ids(projectIds) })).ToList();

    public async Task<bool> DocumentVisibleAsync(long tenantId, long companyId, long documentId, long? projectId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM doc.Document WHERE Id = @documentId AND TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0
              AND (@projectId IS NULL OR ProjectId IS NULL OR ProjectId = @projectId)
            """, new { tenantId, companyId, documentId, projectId }) > 0;

    public async Task<bool> PartnerExistsAsync(long tenantId, long partnerId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.Partner WHERE Id = @partnerId AND TenantId = @tenantId AND IsDeleted = 0", new { tenantId, partnerId }) > 0;

    public async Task<bool> WbsInProjectAsync(long projectId, long wbsItemId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM prj.WbsItem WHERE Id = @wbsItemId AND ProjectId = @projectId AND Status = N'ACTIVE'", new { projectId, wbsItemId }) > 0;

    public async Task<(string Code, string Status, decimal? Gfa)?> ProjectInfoAsync(long tenantId, long companyId, long projectId)
    {
        var r = await QueryAsync<(string, string, decimal?)>("""
            SELECT ProjectCode, Status, GrossFloorArea FROM prj.Project WHERE Id = @projectId AND TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0
            """, new { tenantId, companyId, projectId });
        return r.Select(x => ((string, string, decimal?)?)x).FirstOrDefault();
    }

    // ------------------------------------------------------------------ targets
    private const string TargetSelect = """
        SELECT t.Id, t.ProjectId, p.ProjectCode, t.TargetYear, t.Scope, t.TargetType, t.TargetValue, t.BaselineValue, t.BaselineYear, t.Note, t.Status, t.CreatedAt,
               u.FullName AS CreatedByName
        FROM esg.Target t LEFT JOIN prj.Project p ON p.Id = t.ProjectId LEFT JOIN core.AppUser u ON u.Id = t.CreatedBy
        """;

    public async Task<IReadOnlyList<TargetDto>> TargetsAsync(long tenantId, long companyId, long? projectId, bool includeArchived) =>
        (await QueryAsync<TargetDto>($"""
            {TargetSelect}
            WHERE t.TenantId = @tenantId AND t.CompanyId = @companyId AND (@projectId IS NULL OR t.ProjectId = @projectId)
              AND (@includeArchived = 1 OR t.Status = N'ACTIVE')
            ORDER BY t.Status, t.TargetYear DESC, t.Id DESC
            """, new { tenantId, companyId, projectId, includeArchived = includeArchived ? 1 : 0 })).ToList();

    public Task<long> InsertTargetAsync(long tenantId, long companyId, TargetInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT esg.Target(TenantId, CompanyId, ProjectId, TargetYear, Scope, TargetType, TargetValue, BaselineValue, BaselineYear, Note, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @ProjectId, @TargetYear, @Scope, @TargetType, @TargetValue, @BaselineValue, @BaselineYear, @Note, @userId)
            """, new { tenantId, companyId, i.ProjectId, i.TargetYear, i.Scope, i.TargetType, i.TargetValue, i.BaselineValue, i.BaselineYear, i.Note, userId });

    public Task<TargetDto?> TargetAsync(long tenantId, long companyId, long id) =>
        FirstAsync<TargetDto>($"{TargetSelect} WHERE t.TenantId = @tenantId AND t.CompanyId = @companyId AND t.Id = @id", new { tenantId, companyId, id });

    public Task ArchiveTargetAsync(long id, long userId) =>
        ExecAsync("UPDATE esg.Target SET Status = N'ARCHIVED', UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id", new { id, userId });

    // ------------------------------------------------------------------ reports
    public async Task<IReadOnlyList<ReportListItem>> ReportsAsync(long tenantId, long companyId, long? projectId, bool includeArchived) =>
        (await QueryAsync<ReportListItem>("""
            SELECT r.Id, r.ReportNo, r.Title, r.ProjectId, p.ProjectCode, r.PeriodFrom, r.PeriodTo, r.Status, r.CreatedAt, u.FullName AS CreatedByName
            FROM esg.Report r LEFT JOIN prj.Project p ON p.Id = r.ProjectId LEFT JOIN core.AppUser u ON u.Id = r.CreatedBy
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND (@projectId IS NULL OR r.ProjectId = @projectId)
              AND (@includeArchived = 1 OR r.Status = N'DRAFT')
            ORDER BY r.Id DESC
            """, new { tenantId, companyId, projectId, includeArchived = includeArchived ? 1 : 0 })).ToList();

    public Task<ReportRow?> ReportAsync(long tenantId, long companyId, long id) =>
        FirstAsync<ReportRow>("""
            SELECT r.Id, r.CompanyId, r.ReportNo, r.Title, r.ProjectId, p.ProjectCode, r.PeriodFrom, r.PeriodTo, r.Content, r.Status, r.CreatedAt,
                   u.FullName AS CreatedByName
            FROM esg.Report r LEFT JOIN prj.Project p ON p.Id = r.ProjectId LEFT JOIN core.AppUser u ON u.Id = r.CreatedBy
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.Id = @id
            """, new { tenantId, companyId, id });

    public Task<long> InsertReportAsync(long tenantId, long companyId, string no, ReportInput i, string content, long userId) =>
        ScalarAsync<long>("""
            INSERT esg.Report(TenantId, CompanyId, ReportNo, Title, ProjectId, PeriodFrom, PeriodTo, Content, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @no, @Title, @ProjectId, @PeriodFrom, @PeriodTo, @content, @userId)
            """, new { tenantId, companyId, no, i.Title, i.ProjectId, i.PeriodFrom, i.PeriodTo, content, userId });

    public Task ArchiveReportAsync(long id, long userId) =>
        ExecAsync("UPDATE esg.Report SET Status = N'ARCHIVED', UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id", new { id, userId });

    public async Task<IReadOnlyList<FactorUsed>> FactorsUsedAsync(long tenantId, long companyId, IReadOnlyCollection<long> projectIds, DateOnly from, DateOnly to) =>
        projectIds.Count == 0 ? [] : (await QueryAsync<FactorUsed>($"""
            SELECT f.FactorCode, f.Name, f.ActivityType, f.Value, f.Unit, f.GasBasis, f.Source, f.SourceYear, f.VersionLabel, f.Method, f.Boundary, f.VerificationStatus,
                   COUNT(*) AS Records
            FROM esg.ActivityRecord a JOIN esg.EmissionFactor f ON f.Id = a.FactorId
            WHERE a.TenantId = @tenantId AND a.CompanyId = @companyId AND a.Status = N'ACTIVE' AND a.CalcStatus = N'CALCULATED'
              AND a.ActivityDate BETWEEN @from AND @to AND a.ProjectId IN {InIds}
            GROUP BY f.FactorCode, f.Name, f.ActivityType, f.Value, f.Unit, f.GasBasis, f.Source, f.SourceYear, f.VersionLabel, f.Method, f.Boundary, f.VerificationStatus
            ORDER BY COUNT(*) DESC
            """, new { tenantId, companyId, from, to, idList = Ids(projectIds) })).ToList();
}
