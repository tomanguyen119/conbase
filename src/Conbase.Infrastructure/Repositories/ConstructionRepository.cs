using Conbase.Application.Abstractions;
using Conbase.Application.Construction;
using Conbase.Infrastructure.Data;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class ConstructionRepository(IDbSession db) : RepositoryBase(db), IConstructionRepository
{
    private sealed record ProjectRow(string Status, long? ProjectManagerUserId);

    public async Task<(string Status, long? ManagerUserId)?> ProjectAsync(long tenantId, long companyId, long projectId)
    {
        var r = await FirstAsync<ProjectRow?>("""
            SELECT Status, ProjectManagerUserId FROM prj.Project WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @projectId AND IsDeleted = 0
            """, new { tenantId, companyId, projectId });
        return r is null ? null : (r.Status, r.ProjectManagerUserId);
    }

    public async Task<bool> InternalUserAsync(long tenantId, long userId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM core.AppUser WHERE TenantId = @tenantId AND Id = @userId AND IsDeleted = 0 AND UserType = N'INTERNAL' AND Status = N'ACTIVE'
            """, new { tenantId, userId }) > 0;

    public async Task<bool> PartnerExistsAsync(long tenantId, long partnerId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.Partner WHERE TenantId = @tenantId AND Id = @partnerId AND IsDeleted = 0", new { tenantId, partnerId }) > 0;

    // ---- WBS ------------------------------------------------------------------------------------------------------------------

    private const string IsLeaf = "CAST(CASE WHEN EXISTS (SELECT 1 FROM prj.WbsItem c WHERE c.ParentId = w.Id) THEN 0 ELSE 1 END AS bit)";

    public async Task<IReadOnlyList<WbsItemDto>> WbsAsync(long projectId) =>
        (await QueryAsync<WbsItemDto>($"""
            SELECT w.Id, w.ParentId, w.WbsCode, w.WbsName, CAST(w.Level AS int) AS Level, w.SortOrder, w.PlannedStart, w.PlannedEnd, w.ActualStart, w.ActualEnd,
                   w.Weight, w.ProgressPercent, w.ResponsibleUserId, u.FullName AS ResponsibleName, w.IsMilestone, {IsLeaf} AS IsLeaf,
                   (SELECT COUNT(*) FROM ops.ProgressEntry e WHERE e.WbsItemId = w.Id AND e.IsDeleted = 0 AND e.Status IN (N'DRAFT', N'SUBMITTED')) AS PendingEntries,
                   (SELECT COUNT(*) FROM ops.ProgressEntry e WHERE e.WbsItemId = w.Id AND e.IsDeleted = 0 AND e.Status = N'VERIFIED') AS VerifiedEntries,
                   w.NodeType, w.Status, w.Description, w.IsCostBearing
            FROM prj.WbsItem w WITH (FORCESEEK) LEFT JOIN core.AppUser u ON u.Id = w.ResponsibleUserId -- seek theo dự án: không chạm WBS dự án khác đang bị khóa (V100)
            WHERE w.ProjectId = @projectId ORDER BY w.SortOrder, w.WbsCode
            """, new { projectId })).ToList();

    private const string RowSelect = $"""
        SELECT w.Id, w.ProjectId, w.ParentId, w.WbsCode, CAST(w.Level AS int) AS Level, w.Weight, w.ProgressPercent, w.ActualStart, w.ActualEnd, {IsLeaf} AS IsLeaf,
               w.Status
        FROM prj.WbsItem w
        """;

    public Task<WbsRow?> WbsItemAsync(long projectId, long id) =>
        FirstAsync<WbsRow?>($"{RowSelect} WHERE w.ProjectId = @projectId AND w.Id = @id", new { projectId, id });

    public async Task<IReadOnlyList<WbsRow>> WbsRowsAsync(long projectId, bool forUpdate = false) =>
        (await QueryAsync<WbsRow>($"""
            SELECT w.Id, w.ProjectId, w.ParentId, w.WbsCode, CAST(w.Level AS int) AS Level, w.Weight, w.ProgressPercent, w.ActualStart, w.ActualEnd, {IsLeaf} AS IsLeaf,
                   w.Status
            FROM prj.WbsItem w {(forUpdate ? "WITH (UPDLOCK, HOLDLOCK)" : "")} WHERE w.ProjectId = @projectId ORDER BY w.Id
            """, new { projectId })).ToList();

    /// <summary>Latest verified entry per WBS item (by entry date, then id).</summary>
    public async Task<IReadOnlyList<LatestProgress>> LatestVerifiedAsync(long projectId) =>
        (await QueryAsync<LatestProgress>("""
            SELECT x.WbsItemId, x.ProgressPercent, x.Entries FROM (
                SELECT e.WbsItemId, ISNULL(e.ProgressPercent, 0) AS ProgressPercent, COUNT(*) OVER (PARTITION BY e.WbsItemId) AS Entries,
                       ROW_NUMBER() OVER (PARTITION BY e.WbsItemId ORDER BY e.EntryDate DESC, e.Id DESC) AS rn
                FROM ops.ProgressEntry e WHERE e.ProjectId = @projectId AND e.WbsItemId IS NOT NULL AND e.IsDeleted = 0 AND e.Status = N'VERIFIED') x
            WHERE x.rn = 1
            """, new { projectId })).ToList();

    public async Task<bool> WbsCodeExistsAsync(long projectId, string code, long? excludeId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM prj.WbsItem WHERE ProjectId = @projectId AND WbsCode = @code AND (@excludeId IS NULL OR Id <> @excludeId)",
            new { projectId, code, excludeId }) > 0;

    public Task<int> WbsEntryCountAsync(long wbsItemId) =>
        ScalarAsync<int>("SELECT COUNT(*) FROM ops.ProgressEntry WHERE WbsItemId = @wbsItemId AND IsDeleted = 0", new { wbsItemId });

    public Task<int> WbsLiveEntryCountAsync(long wbsItemId) =>
        ScalarAsync<int>("""
            SELECT COUNT(*) FROM ops.ProgressEntry WHERE WbsItemId = @wbsItemId AND IsDeleted = 0 AND Status IN (N'DRAFT', N'SUBMITTED', N'VERIFIED')
            """, new { wbsItemId });

    public Task PurgeDeletedProgressAsync(long wbsItemId) =>
        ExecAsync("DELETE ops.ProgressEntry WHERE WbsItemId = @wbsItemId AND IsDeleted = 1 AND Status = N'DRAFT'", new { wbsItemId });

    public Task<long> InsertWbsAsync(long tenantId, long projectId, int level, WbsInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT prj.WbsItem(TenantId, ProjectId, ParentId, WbsCode, WbsName, Level, SortOrder, PlannedStart, PlannedEnd, Weight, ResponsibleUserId, IsMilestone,
                NodeType, Description, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @projectId, @ParentId, @WbsCode, @WbsName, @level, @SortOrder, @PlannedStart, @PlannedEnd, @Weight, @ResponsibleUserId, @IsMilestone,
                @NodeType, @Description, @userId)
            """, new { tenantId, projectId, level, i.ParentId, i.WbsCode, i.WbsName, i.SortOrder, i.PlannedStart, i.PlannedEnd, i.Weight, i.ResponsibleUserId,
            i.IsMilestone, i.NodeType, i.Description, userId });

    public Task UpdateWbsAsync(long id, int level, WbsInput i, long userId) =>
        ExecAsync("""
            UPDATE prj.WbsItem SET ParentId = @ParentId, WbsCode = @WbsCode, WbsName = @WbsName, Level = @level, SortOrder = @SortOrder, PlannedStart = @PlannedStart,
                   PlannedEnd = @PlannedEnd, Weight = @Weight, ResponsibleUserId = @ResponsibleUserId, IsMilestone = @IsMilestone, NodeType = @NodeType,
                   Description = @Description, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id
            """, new { id, level, i.ParentId, i.WbsCode, i.WbsName, i.SortOrder, i.PlannedStart, i.PlannedEnd, i.Weight, i.ResponsibleUserId, i.IsMilestone,
                i.NodeType, i.Description, userId });

    public Task DeleteWbsAsync(long id) => ExecAsync("DELETE prj.WbsItem WHERE Id = @id", new { id });

    public Task RelevelWbsAsync(long projectId) =>
        ExecAsync("""
            WITH t AS (
                SELECT Id, CAST(1 AS smallint) AS Lvl FROM prj.WbsItem WHERE ProjectId = @projectId AND ParentId IS NULL
                UNION ALL
                SELECT c.Id, CAST(t.Lvl + 1 AS smallint) FROM prj.WbsItem c JOIN t ON c.ParentId = t.Id WHERE c.ProjectId = @projectId)
            UPDATE w SET Level = t.Lvl FROM prj.WbsItem w JOIN t ON t.Id = w.Id WHERE w.Level <> t.Lvl
            OPTION (MAXRECURSION 20)
            """, new { projectId });

    public Task<IReadOnlyList<ReferenceCount>> WbsReferencesAsync(long wbsItemId) => ReferencesAsync("prj.WbsItem", wbsItemId);

    public Task SetWbsProgressAsync(long id, decimal percent) =>
        ExecAsync("UPDATE prj.WbsItem SET ProgressPercent = @percent, UpdatedAt = SYSUTCDATETIME() WHERE Id = @id", new { id, percent });

    public Task SetWbsActualsAsync(long id, DateOnly? actualStart, DateOnly? actualEnd) =>
        ExecAsync("UPDATE prj.WbsItem SET ActualStart = @actualStart, ActualEnd = @actualEnd, UpdatedAt = SYSUTCDATETIME() WHERE Id = @id",
            new { id, actualStart, actualEnd });

    public Task SetProjectProgressAsync(long projectId, decimal percent, long userId) =>
        ExecAsync("UPDATE prj.Project SET ProgressPercent = @percent, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @projectId AND ProgressPercent <> @percent",
            new { projectId, percent, userId });

    public Task<decimal> ProjectProgressAsync(long projectId) =>
        ScalarAsync<decimal>("SELECT ProgressPercent FROM prj.Project WHERE Id = @projectId", new { projectId });

    // ---- progress entries -----------------------------------------------------------------------------------------------------

    private const string ProgressSelect = """
        SELECT e.Id, e.EntryDate, e.WbsItemId, w.WbsCode, w.WbsName, e.BoqItemId, bi.ItemNo AS BoqItemNo, u.UomCode, e.Quantity,
               ISNULL(e.ProgressPercent, 0) AS ProgressPercent, e.SiteDiaryId, e.ReportedBy, ru.FullName AS ReportedByName, e.VerifiedBy,
               vu.FullName AS VerifiedByName, e.Note, e.Status, e.CreatedAt, e.ContractId, ct.ContractNo
        FROM ops.ProgressEntry e JOIN prj.WbsItem w ON w.Id = e.WbsItemId LEFT JOIN est.BoqItem bi ON bi.Id = e.BoqItemId LEFT JOIN mat.Uom u ON u.Id = bi.UomId
        JOIN core.AppUser ru ON ru.Id = e.ReportedBy LEFT JOIN core.AppUser vu ON vu.Id = e.VerifiedBy LEFT JOIN ctr.Contract ct ON ct.Id = e.ContractId
        """;

    public async Task<PagedResult<ProgressEntryDto>> ListProgressAsync(long projectId, ProgressQuery q)
    {
        const string where = """
            e.ProjectId = @projectId AND e.IsDeleted = 0 AND (@status IS NULL OR e.Status = @status) AND (@wbsItemId IS NULL OR e.WbsItemId = @wbsItemId)
            AND (@search IS NULL OR w.WbsCode LIKE @search OR w.WbsName LIKE @search OR e.Note LIKE @search)
            """;
        var p = new { projectId, status = q.Status, wbsItemId = q.WbsItemId, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM ops.ProgressEntry e JOIN prj.WbsItem w ON w.Id = e.WbsItemId WHERE {where}", p);
        var items = await QueryAsync<ProgressEntryDto>($"{ProgressSelect} WHERE {where} ORDER BY e.EntryDate DESC, e.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY", p);
        return new PagedResult<ProgressEntryDto>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<ProgressEntryDto?> ProgressAsync(long id) => FirstAsync<ProgressEntryDto?>($"{ProgressSelect} WHERE e.Id = @id AND e.IsDeleted = 0", new { id });

    public Task<ProgressRow?> ProgressRowAsync(long tenantId, long companyId, long id, bool forUpdate = false) =>
        FirstAsync<ProgressRow?>($"""
            SELECT Id, ProjectId, WbsItemId, BoqItemId, EntryDate, Quantity, ISNULL(ProgressPercent, 0) AS ProgressPercent, ReportedBy, Status
            FROM ops.ProgressEntry {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")}
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND IsDeleted = 0 AND WbsItemId IS NOT NULL
            """, new { tenantId, companyId, id });

    public Task<int> PendingProgressCountAsync(long wbsItemId, long? excludeId) =>
        ScalarAsync<int>("""
            SELECT COUNT(*) FROM ops.ProgressEntry WITH (UPDLOCK, HOLDLOCK)
            WHERE WbsItemId = @wbsItemId AND IsDeleted = 0 AND Status IN (N'DRAFT', N'SUBMITTED') AND (@excludeId IS NULL OR Id <> @excludeId)
            """, new { wbsItemId, excludeId });

    public Task<DateOnly?> LastVerifiedDateAsync(long wbsItemId) =>
        FirstAsync<DateOnly?>("SELECT TOP 1 EntryDate FROM ops.ProgressEntry WHERE WbsItemId = @wbsItemId AND IsDeleted = 0 AND Status = N'VERIFIED' ORDER BY EntryDate DESC", new { wbsItemId });

    /// <summary>BOQ quantity and the quantity already reported against it (verified or still pending; rejected entries do not count).</summary>
    public Task<BoqQuantity?> BoqQuantityAsync(long tenantId, long projectId, long boqItemId, long? excludeEntryId) =>
        FirstAsync<BoqQuantity?>("""
            SELECT bi.Id, bi.ItemNo, bi.Quantity,
                   ISNULL((SELECT SUM(e.Quantity) FROM ops.ProgressEntry e WITH (UPDLOCK, HOLDLOCK) WHERE e.BoqItemId = bi.Id AND e.IsDeleted = 0
                           AND e.Status IN (N'DRAFT', N'SUBMITTED', N'VERIFIED') AND (@excludeEntryId IS NULL OR e.Id <> @excludeEntryId)), 0) AS Reported,
                   bi.WbsItemId
            FROM est.BoqItem bi JOIN est.Boq b ON b.Id = bi.BoqId
            WHERE bi.TenantId = @tenantId AND bi.Id = @boqItemId AND b.ProjectId = @projectId AND b.IsDeleted = 0 AND b.Status IN (N'APPROVED', N'LOCKED')
              AND bi.ItemType <> N'SECTION'
            """, new { tenantId, projectId, boqItemId, excludeEntryId });

    public Task<long> InsertProgressAsync(long tenantId, long companyId, long projectId, ProgressInput i, DateOnly date, decimal qty, long userId) =>
        ScalarAsync<long>("""
            INSERT ops.ProgressEntry(TenantId, CompanyId, ProjectId, WbsItemId, BoqItemId, ContractId, EntryDate, Quantity, ProgressPercent, SiteDiaryId, ReportedBy, Note,
                Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @projectId, @WbsItemId, @BoqItemId, @ContractId, @date, @qty, @ProgressPercent, @SiteDiaryId, @userId, @Note, N'DRAFT', @userId)
            """, new { tenantId, companyId, projectId, i.WbsItemId, i.BoqItemId, i.ContractId, date, qty, i.ProgressPercent, i.SiteDiaryId, i.Note, userId });

    public async Task<bool> UpdateProgressAsync(long id, ProgressInput i, DateOnly date, decimal qty, long userId) =>
        await ExecAsync("""
            UPDATE ops.ProgressEntry SET BoqItemId = @BoqItemId, ContractId = @ContractId, EntryDate = @date, Quantity = @qty, ProgressPercent = @ProgressPercent,
                   SiteDiaryId = @SiteDiaryId, Note = @Note, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'DRAFT'
            """, new { id, i.BoqItemId, i.ContractId, date, qty, i.ProgressPercent, i.SiteDiaryId, i.Note, userId }) == 1;

    public async Task<IReadOnlyList<ManpowerInput>> AttendanceManpowerAsync(long projectId, DateOnly date) =>
        (await QueryAsync<ManpowerInput>("""
            SELECT c.PartnerId, LEFT(c.CrewName, 100) AS TradeName, COUNT(DISTINCT l.MemberId) AS HeadCount
            FROM res.CrewAttendance a JOIN res.Crew c ON c.Id = a.CrewId JOIN res.CrewAttendanceLine l ON l.AttendanceId = a.Id
            WHERE a.ProjectId = @projectId AND a.WorkDate = @date AND a.IsDeleted = 0 AND a.Status IN (N'APPROVED', N'PENDING_APPROVAL')
            GROUP BY c.Id, c.PartnerId, c.CrewName
            ORDER BY c.CrewName
            """, new { projectId, date })).ToList();

    public async Task<IReadOnlyList<ProgressContractOption>> ProgressContractsAsync(long tenantId, long companyId, long projectId, long boqItemId) =>
        (await QueryAsync<ProgressContractOption>("""
            SELECT c.Id, c.ContractNo, c.ContractName, p.PartnerName,
                   (SELECT SUM(l.ContractQuantity + l.VariationQuantity) FROM ctr.ContractLine l WHERE l.ContractId = c.Id AND l.BoqItemId = @boqItemId) AS ContractQuantity,
                   ISNULL((SELECT SUM(e.Quantity) FROM ops.ProgressEntry e WHERE e.ContractId = c.Id AND e.BoqItemId = @boqItemId AND e.IsDeleted = 0
                           AND e.Status = N'VERIFIED'), 0) AS Verified
            FROM ctr.Contract c LEFT JOIN core.Partner p ON p.Id = c.PartnerId
            WHERE c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.ProjectId = @projectId AND c.IsDeleted = 0
              AND c.ContractType = N'SUBCONTRACT' AND c.Direction = N'COST' AND c.Status IN (N'ACTIVE', N'COMPLETED')
              AND EXISTS (SELECT 1 FROM ctr.ContractLine l WHERE l.ContractId = c.Id AND l.BoqItemId = @boqItemId)
            ORDER BY c.ContractNo
            """, new { tenantId, companyId, projectId, boqItemId })).ToList();

    public Task<ProgressContractRef?> ProgressContractAsync(long tenantId, long companyId, long projectId, long contractId, long boqItemId) =>
        FirstAsync<ProgressContractRef?>("""
            SELECT c.Id, c.ContractNo, c.ContractType, c.Direction, c.Status,
                   CAST(CASE WHEN EXISTS (SELECT 1 FROM ctr.ContractLine l WHERE l.ContractId = c.Id AND l.BoqItemId = @boqItemId) THEN 1 ELSE 0 END AS bit) AS HasLine
            FROM ctr.Contract c
            WHERE c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.Id = @contractId AND c.ProjectId = @projectId AND c.IsDeleted = 0
            """, new { tenantId, companyId, projectId, contractId, boqItemId });

    public async Task<bool> SetProgressStatusAsync(long id, string from, string to, long userId, long? verifiedBy = null, string? note = null) =>
        await ExecAsync("""
            UPDATE ops.ProgressEntry SET Status = @to, VerifiedBy = ISNULL(@verifiedBy, VerifiedBy),
                   Note = CASE WHEN @note IS NULL THEN Note ELSE LEFT(ISNULL(Note + N' | ', N'') + N'Từ chối: ' + @note, 2000) END,
                   UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = @from
            """, new { id, from, to, userId, verifiedBy, note }) == 1;

    public async Task<bool> DeleteProgressAsync(long id, long userId) =>
        await ExecAsync("UPDATE ops.ProgressEntry SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id AND Status = N'DRAFT'",
            new { id, userId }) == 1;

    // ---- diaries --------------------------------------------------------------------------------------------------------------

    public async Task<PagedResult<DiaryListItem>> ListDiariesAsync(long projectId, ListQuery q)
    {
        const string where = """
            d.ProjectId = @projectId AND d.IsDeleted = 0 AND (@status IS NULL OR d.Status = @status)
            AND (@search IS NULL OR d.WorkSummary LIKE @search OR d.Issues LIKE @search)
            """;
        var p = new { projectId, status = q.Status, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM ops.SiteDiary d WHERE {where}", p);
        var items = await QueryAsync<DiaryListItem>($"""
            SELECT d.Id, d.DiaryDate, d.WeatherMorning, d.WeatherAfternoon, d.ManpowerCount, LEFT(d.WorkSummary, 300) AS WorkSummary, d.Status,
                   cu.FullName AS CreatedByName, fu.FullName AS ConfirmedByName
            FROM ops.SiteDiary d LEFT JOIN core.AppUser cu ON cu.Id = d.CreatedBy LEFT JOIN core.AppUser fu ON fu.Id = d.ConfirmedBy
            WHERE {where} ORDER BY d.DiaryDate DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<DiaryListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private sealed record DiaryRow(long Id, long ProjectId, string ProjectCode, string ProjectName, DateOnly DiaryDate, string? WeatherMorning,
        string? WeatherAfternoon, decimal? TemperatureC, int ManpowerCount, string? EquipmentSummary, string? WorkSummary, string? Issues, string? Instructions,
        long? CreatedBy, string? CreatedByName, long? ConfirmedBy, string? ConfirmedByName, DateTime? ConfirmedAt, string Status, string RowVersion);

    public async Task<DiaryDetail?> DiaryAsync(long tenantId, long id)
    {
        using var g = await MultiAsync($"""
            SELECT d.Id, d.ProjectId, p.ProjectCode, p.ProjectName, d.DiaryDate, d.WeatherMorning, d.WeatherAfternoon, d.TemperatureC, d.ManpowerCount,
                   d.EquipmentSummary, d.WorkSummary, d.Issues, d.Instructions, d.CreatedBy, cu.FullName AS CreatedByName, d.ConfirmedBy,
                   fu.FullName AS ConfirmedByName, d.ConfirmedAt, d.Status, {RowVersionB64("d.RowVersion")} AS RowVersion
            FROM ops.SiteDiary d JOIN prj.Project p ON p.Id = d.ProjectId LEFT JOIN core.AppUser cu ON cu.Id = d.CreatedBy
            LEFT JOIN core.AppUser fu ON fu.Id = d.ConfirmedBy
            WHERE d.TenantId = @tenantId AND d.Id = @id AND d.IsDeleted = 0;

            SELECT m.Id, m.PartnerId, pa.PartnerName, m.TradeName, m.HeadCount
            FROM ops.SiteDiaryManpower m LEFT JOIN core.Partner pa ON pa.Id = m.PartnerId WHERE m.DiaryId = @id ORDER BY m.Id;

            {ProgressSelect} WHERE e.SiteDiaryId = @id AND e.IsDeleted = 0 ORDER BY e.Id;

            SELECT de.Id, de.EquipmentId, eq.EquipmentCode, eq.EquipmentName, a.Id AS AssignmentId,
                   CAST(CASE WHEN a.Id IS NULL THEN 0 ELSE 1 END AS bit) AS Assigned, u.Hours AS UsageHours, u.FuelLiters, de.Note
            FROM ops.SiteDiaryEquipment de
            JOIN ops.SiteDiary d ON d.Id = de.DiaryId
            JOIN eqp.Equipment eq ON eq.Id = de.EquipmentId
            OUTER APPLY (SELECT TOP 1 x.Id FROM eqp.Assignment x WHERE x.EquipmentId = de.EquipmentId AND x.ProjectId = d.ProjectId
                         AND x.Status IN (N'ACTIVE', N'RETURNED') AND x.FromDate <= d.DiaryDate AND (x.ToDate IS NULL OR x.ToDate >= d.DiaryDate) ORDER BY x.Id DESC) a
            LEFT JOIN eqp.UsageLog u ON u.EquipmentId = de.EquipmentId AND u.ProjectId = d.ProjectId AND u.UsageDate = d.DiaryDate
            WHERE de.DiaryId = @id AND de.TenantId = @tenantId ORDER BY de.Id;
            """, new { tenantId, id });
        var r = await g.ReadFirstOrDefaultAsync<DiaryRow>();
        if (r is null) return null;
        var manpower = (await g.ReadAsync<ManpowerDto>()).ToList();
        var progress = (await g.ReadAsync<ProgressEntryDto>()).ToList();
        var equipment = (await g.ReadAsync<DiaryEquipmentDto>()).ToList();
        return new DiaryDetail(r.Id, r.ProjectId, r.ProjectCode, r.ProjectName, r.DiaryDate, r.WeatherMorning, r.WeatherAfternoon, r.TemperatureC, r.ManpowerCount,
            r.EquipmentSummary, r.WorkSummary, r.Issues, r.Instructions, r.CreatedBy, r.CreatedByName, r.ConfirmedBy, r.ConfirmedByName, r.ConfirmedAt, r.Status,
            r.RowVersion, manpower, progress, equipment);
    }

    public Task<DiaryHead?> DiaryHeadAsync(long tenantId, long companyId, long id, bool forUpdate = false) =>
        FirstAsync<DiaryHead?>($"""
            SELECT Id, ProjectId, DiaryDate, CreatedBy, Status FROM ops.SiteDiary {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")}
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND IsDeleted = 0
            """, new { tenantId, companyId, id });

    public async Task<bool> DiaryDateExistsAsync(long projectId, DateOnly date, long? excludeId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM ops.SiteDiary WITH (UPDLOCK, HOLDLOCK) WHERE ProjectId = @projectId AND DiaryDate = @date AND (@excludeId IS NULL OR Id <> @excludeId)
            """, new { projectId, date, excludeId }) > 0;

    public Task<long> InsertDiaryAsync(long tenantId, long companyId, long projectId, DiaryInput i, int manpower, long userId) =>
        ScalarAsync<long>("""
            INSERT ops.SiteDiary(TenantId, CompanyId, ProjectId, DiaryDate, WeatherMorning, WeatherAfternoon, TemperatureC, ManpowerCount, EquipmentSummary,
                WorkSummary, Issues, Instructions, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @projectId, @DiaryDate, @WeatherMorning, @WeatherAfternoon, @TemperatureC, @manpower, @EquipmentSummary, @WorkSummary,
                @Issues, @Instructions, N'DRAFT', @userId)
            """, new { tenantId, companyId, projectId, i.DiaryDate, i.WeatherMorning, i.WeatherAfternoon, i.TemperatureC, manpower, i.EquipmentSummary,
            i.WorkSummary, i.Issues, i.Instructions, userId });

    public async Task<bool> UpdateDiaryAsync(long id, DiaryInput i, int manpower, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE ops.SiteDiary SET DiaryDate = @DiaryDate, WeatherMorning = @WeatherMorning, WeatherAfternoon = @WeatherAfternoon, TemperatureC = @TemperatureC,
                   ManpowerCount = @manpower, EquipmentSummary = @EquipmentSummary, WorkSummary = @WorkSummary, Issues = @Issues, Instructions = @Instructions,
                   UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion AND Status = N'DRAFT'
            """, new { id, i.DiaryDate, i.WeatherMorning, i.WeatherAfternoon, i.TemperatureC, manpower, i.EquipmentSummary, i.WorkSummary, i.Issues,
            i.Instructions, rowVersion, userId }) == 1;

    public async Task ReplaceManpowerAsync(long tenantId, long diaryId, IReadOnlyList<ManpowerInput> lines, long userId)
    {
        await ExecAsync("DELETE ops.SiteDiaryManpower WHERE DiaryId = @diaryId", new { diaryId });
        foreach (var l in lines)
            await ExecAsync("""
                INSERT ops.SiteDiaryManpower(TenantId, DiaryId, PartnerId, TradeName, HeadCount, CreatedBy)
                VALUES (@tenantId, @diaryId, @PartnerId, @TradeName, @HeadCount, @userId)
                """, new { tenantId, diaryId, l.PartnerId, l.TradeName, l.HeadCount, userId });
    }

    public async Task<bool> SetDiaryStatusAsync(long id, string from, string to, long userId, bool confirm = false) =>
        await ExecAsync("""
            UPDATE ops.SiteDiary SET Status = @to, ConfirmedBy = CASE WHEN @confirm = 1 THEN @userId ELSE ConfirmedBy END,
                   ConfirmedAt = CASE WHEN @confirm = 1 THEN SYSUTCDATETIME() ELSE ConfirmedAt END, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = @from
            """, new { id, from, to, userId, confirm }) == 1;

    // ---- diary equipment (W2-08 / D8) ------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<SiteEquipmentDto>> SiteEquipmentAsync(long projectId, DateOnly date) =>
        (await QueryAsync<SiteEquipmentDto>("""
            SELECT a.EquipmentId, eq.EquipmentCode, eq.EquipmentName, a.Id AS AssignmentId, a.FromDate, a.ToDate, a.Status AS AssignmentStatus, u.Hours AS UsageHours
            FROM eqp.Assignment a
            JOIN eqp.Equipment eq ON eq.Id = a.EquipmentId AND eq.TenantId = a.TenantId AND eq.IsDeleted = 0
            LEFT JOIN eqp.UsageLog u ON u.EquipmentId = a.EquipmentId AND u.ProjectId = a.ProjectId AND u.UsageDate = @date
            WHERE a.ProjectId = @projectId AND a.Status IN (N'ACTIVE', N'RETURNED') AND a.FromDate <= @date AND (a.ToDate IS NULL OR a.ToDate >= @date)
            ORDER BY eq.EquipmentCode, a.Id
            """, new { projectId, date })).ToList();

    public Task<EquipmentRef?> EquipmentAsync(long tenantId, long companyId, long equipmentId) =>
        FirstAsync<EquipmentRef?>("""
            SELECT Id, EquipmentCode, EquipmentName FROM eqp.Equipment WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @equipmentId AND IsDeleted = 0
            """, new { tenantId, companyId, equipmentId });

    public Task<long?> AssignmentOnAsync(long equipmentId, long projectId, DateOnly date) =>
        FirstAsync<long?>("""
            SELECT TOP 1 Id FROM eqp.Assignment WHERE EquipmentId = @equipmentId AND ProjectId = @projectId AND Status IN (N'ACTIVE', N'RETURNED')
              AND FromDate <= @date AND (ToDate IS NULL OR ToDate >= @date) ORDER BY Id DESC
            """, new { equipmentId, projectId, date });

    public async Task ReplaceDiaryEquipmentAsync(long tenantId, long diaryId, IReadOnlyList<(DiaryEquipmentInput Line, long? AssignmentId)> lines, long userId)
    {
        await ExecAsync("DELETE ops.SiteDiaryEquipment WHERE DiaryId = @diaryId", new { diaryId });
        foreach (var (l, assignmentId) in lines)
            await ExecAsync("""
                INSERT ops.SiteDiaryEquipment(TenantId, DiaryId, EquipmentId, AssignmentId, Note, CreatedBy)
                VALUES (@tenantId, @diaryId, @EquipmentId, @assignmentId, @Note, @userId)
                """, new { tenantId, diaryId, l.EquipmentId, assignmentId, l.Note, userId });
    }

    public async Task<bool> UsageExistsAsync(long equipmentId, long projectId, DateOnly date) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM eqp.UsageLog WITH (UPDLOCK, HOLDLOCK) WHERE EquipmentId = @equipmentId AND ProjectId = @projectId AND UsageDate = @date",
            new { equipmentId, projectId, date }) > 0;

    public Task<long> InsertUsageAsync(long tenantId, long equipmentId, long projectId, DateOnly date, DiaryEquipmentInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT eqp.UsageLog(TenantId, EquipmentId, ProjectId, UsageDate, Hours, FuelLiters, OperatorName, Note, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @equipmentId, @projectId, @date, ISNULL(@Hours, 0), ISNULL(@FuelLiters, 0), @OperatorName, @Note, @userId)
            """, new { tenantId, equipmentId, projectId, date, i.Hours, i.FuelLiters, i.OperatorName, i.Note, userId });

    // ---- WBS → task sync (W2-08 / D5) --------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<long>> SyncWbsTasksAsync(long wbsItemId, long userId) =>
        (await QueryAsync<long>("""
            UPDATE t SET ProgressPercent = w.ProgressPercent, ActualStart = ISNULL(w.ActualStart, t.ActualStart), ActualEnd = w.ActualEnd,
                   WbsSyncedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            OUTPUT inserted.Id
            FROM prj.ProjectTask t
            JOIN prj.WbsItem w ON w.Id = t.WbsItemId
            WHERE t.WbsItemId = @wbsItemId AND t.IsDeleted = 0 AND t.Status IN (N'TODO', N'IN_PROGRESS')
              AND NOT EXISTS (SELECT 1 FROM prj.ProjectTask c WHERE c.ParentTaskId = t.Id AND c.IsDeleted = 0)
              AND (t.ProgressManualAt IS NULL OR (t.WbsSyncedAt IS NOT NULL AND t.ProgressManualAt < t.WbsSyncedAt))
            """, new { wbsItemId, userId })).ToList();

    // ---- quality ----------------------------------------------------------------------------------------------------------------

    private const string InspectionSelect = """
        SELECT i.Id, i.InspectionNo, i.InspectionType, i.WbsItemId, w.WbsCode, i.StockDocumentId, sd.DocNo AS StockDocNo, i.InspectionDate, i.InspectorUserId,
               u.FullName AS InspectorName, i.Findings, i.Result, i.Status,
               (SELECT COUNT(*) FROM ops.NonConformance n WHERE n.InspectionId = i.Id AND n.IsDeleted = 0 AND n.Status <> N'CLOSED') AS OpenNcrs
        FROM ops.QualityInspection i LEFT JOIN prj.WbsItem w ON w.Id = i.WbsItemId LEFT JOIN inv.StockDocument sd ON sd.Id = i.StockDocumentId
        JOIN core.AppUser u ON u.Id = i.InspectorUserId
        """;

    public async Task<PagedResult<InspectionDto>> ListInspectionsAsync(long projectId, OpsQuery q)
    {
        const string where = """
            i.ProjectId = @projectId AND i.IsDeleted = 0 AND (@status IS NULL OR i.Status = @status) AND (@type IS NULL OR i.InspectionType = @type)
            AND (@search IS NULL OR i.InspectionNo LIKE @search OR i.Findings LIKE @search)
            """;
        var p = new { projectId, status = q.Status, type = q.Type, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM ops.QualityInspection i WHERE {where}", p);
        var items = await QueryAsync<InspectionDto>($"{InspectionSelect} WHERE {where} ORDER BY i.InspectionDate DESC, i.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY", p);
        return new PagedResult<InspectionDto>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<InspectionDto?> InspectionAsync(long id) => FirstAsync<InspectionDto?>($"{InspectionSelect} WHERE i.Id = @id", new { id });

    public Task<InspectionHead?> InspectionHeadAsync(long tenantId, long companyId, long id) =>
        FirstAsync<InspectionHead?>("""
            SELECT Id, ProjectId, InspectionNo, InspectionType, StockDocumentId, Status, WbsItemId FROM ops.QualityInspection
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND IsDeleted = 0
            """, new { tenantId, companyId, id });

    private sealed record StockDocRef(string DocType, string Status, long? ProjectId, long? WarehouseProjectId);

    public async Task<(string DocType, string Status, long? ProjectId, long? WarehouseProjectId)?> StockDocAsync(long tenantId, long companyId, long id)
    {
        var r = await FirstAsync<StockDocRef?>("""
            SELECT d.DocType, d.Status, d.ProjectId, w.ProjectId AS WarehouseProjectId FROM inv.StockDocument d JOIN inv.Warehouse w ON w.Id = d.WarehouseId
            WHERE d.TenantId = @tenantId AND d.CompanyId = @companyId AND d.Id = @id AND d.IsDeleted = 0
            """, new { tenantId, companyId, id });
        return r is null ? null : (r.DocType, r.Status, r.ProjectId, r.WarehouseProjectId);
    }

    public Task<long> InsertInspectionAsync(long tenantId, long companyId, long projectId, string no, InspectionInput i, DateOnly date, long inspector, long userId) =>
        ScalarAsync<long>("""
            INSERT ops.QualityInspection(TenantId, CompanyId, ProjectId, InspectionNo, InspectionType, WbsItemId, StockDocumentId, InspectionDate, InspectorUserId,
                Findings, Result, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @projectId, @no, @InspectionType, @WbsItemId, @StockDocumentId, @date, @inspector, @Findings, N'PENDING', N'DRAFT', @userId)
            """, new { tenantId, companyId, projectId, no, i.InspectionType, i.WbsItemId, i.StockDocumentId, date, inspector, i.Findings, userId });

    public async Task<bool> CompleteInspectionAsync(long id, string result, string? findings, long userId) =>
        await ExecAsync("""
            UPDATE ops.QualityInspection SET Result = @result, Findings = ISNULL(@findings, Findings), Status = N'DONE', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'DRAFT'
            """, new { id, result, findings, userId }) == 1;

    /// <summary>
    /// The receipt's pending QC lines take the result. Q3 (V105): a FAILED result puts the received quantity on QC hold in the receiving balance – capped
    /// at what is still on hand there (units already issued or moved before the result are not traced). Balance rows are locked (UPDLOCK) like a posting.
    /// </summary>
    public Task<int> SetReceiptQcAsync(long stockDocumentId, string qcStatus, long userId) =>
        ScalarAsync<int>("""
            DECLARE @lines TABLE (MaterialId bigint NOT NULL, LotId bigint NULL, Quantity decimal(19,6) NOT NULL);
            UPDATE inv.StockDocumentLine SET QcStatus = @qcStatus, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            OUTPUT inserted.MaterialId, inserted.LotId, inserted.BaseQuantity INTO @lines
            WHERE DocumentId = @stockDocumentId AND QcStatus = N'PENDING';
            IF @qcStatus = N'FAILED'
                UPDATE b SET QcHoldQuantity = CASE WHEN b.QcHoldQuantity + x.Quantity > b.Quantity THEN b.Quantity ELSE b.QcHoldQuantity + x.Quantity END,
                       UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
                FROM inv.StockBalance b WITH (UPDLOCK)
                JOIN (SELECT MaterialId, LotId, SUM(Quantity) AS Quantity FROM @lines GROUP BY MaterialId, LotId) x
                  ON x.MaterialId = b.MaterialId AND (x.LotId = b.LotId OR (x.LotId IS NULL AND b.LotId IS NULL))
                WHERE b.WarehouseId = (SELECT d.WarehouseId FROM inv.StockDocument d WHERE d.Id = @stockDocumentId);
            SELECT COUNT(*) FROM @lines;
            """, new { stockDocumentId, qcStatus, userId });

    private const string NcrSelect = """
        SELECT n.Id, n.NcrNo, n.InspectionId, i.InspectionNo, n.Description, n.Severity, n.ResponsiblePartnerId, pa.PartnerName AS ResponsiblePartnerName, n.DueDate,
               n.ClosedAt, n.Status, n.CreatedAt, CAST(CASE WHEN n.Status <> N'CLOSED' AND n.DueDate < @today THEN 1 ELSE 0 END AS bit) AS Overdue,
               nw.Id AS WbsItemId, nw.WbsCode
        FROM ops.NonConformance n LEFT JOIN ops.QualityInspection i ON i.Id = n.InspectionId LEFT JOIN core.Partner pa ON pa.Id = n.ResponsiblePartnerId
             LEFT JOIN prj.WbsItem nw ON nw.Id = ISNULL(n.WbsItemId, i.WbsItemId)
        """;

    public async Task<PagedResult<NcrDto>> ListNcrsAsync(long projectId, OpsQuery q, DateOnly today)
    {
        const string where = """
            n.ProjectId = @projectId AND n.IsDeleted = 0 AND (@status IS NULL OR n.Status = @status) AND (@type IS NULL OR n.Severity = @type)
            AND (@search IS NULL OR n.NcrNo LIKE @search OR n.Description LIKE @search)
            """;
        var p = new { projectId, today, status = q.Status, type = q.Type, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM ops.NonConformance n WHERE {where}", p);
        var items = await QueryAsync<NcrDto>($"{NcrSelect} WHERE {where} ORDER BY CASE n.Status WHEN N'CLOSED' THEN 1 ELSE 0 END, n.DueDate, n.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY", p);
        return new PagedResult<NcrDto>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<NcrDto?> NcrAsync(long id, DateOnly today) => FirstAsync<NcrDto?>($"{NcrSelect} WHERE n.Id = @id", new { id, today });

    public Task<OpsHead?> NcrHeadAsync(long tenantId, long companyId, long id) =>
        FirstAsync<OpsHead?>("SELECT Id, ProjectId, Status FROM ops.NonConformance WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND IsDeleted = 0",
            new { tenantId, companyId, id });

    public Task<long> InsertNcrAsync(long tenantId, long companyId, long projectId, string no, NcrInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT ops.NonConformance(TenantId, CompanyId, ProjectId, InspectionId, NcrNo, Description, Severity, ResponsiblePartnerId, DueDate, Status, CreatedBy, WbsItemId)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @projectId, @InspectionId, @no, @Description, @Severity, @ResponsiblePartnerId, @DueDate, N'OPEN', @userId, @WbsItemId)
            """, new { tenantId, companyId, projectId, no, i.InspectionId, i.Description, i.Severity, i.ResponsiblePartnerId, i.DueDate, userId, i.WbsItemId });

    public async Task<bool> SetNcrStatusAsync(long id, string from, string to, long userId) =>
        await ExecAsync("""
            UPDATE ops.NonConformance SET Status = @to, ClosedAt = CASE WHEN @to = N'CLOSED' THEN SYSUTCDATETIME() ELSE ClosedAt END,
                   UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = @from
            """, new { id, from, to, userId }) == 1;

    // ---- safety -----------------------------------------------------------------------------------------------------------------

    private const string SafetySelect = """
        SELECT s.Id, s.RecordType, s.RecordDate, s.Description, s.Severity, s.ResponsiblePartnerId, pa.PartnerName AS ResponsiblePartnerName, s.CorrectiveAction,
               s.Status, u.FullName AS CreatedByName, s.CreatedAt
        FROM ops.SafetyRecord s LEFT JOIN core.Partner pa ON pa.Id = s.ResponsiblePartnerId LEFT JOIN core.AppUser u ON u.Id = s.CreatedBy
        """;

    public async Task<PagedResult<SafetyDto>> ListSafetyAsync(long projectId, OpsQuery q)
    {
        const string where = """
            s.ProjectId = @projectId AND s.IsDeleted = 0 AND (@status IS NULL OR s.Status = @status) AND (@type IS NULL OR s.RecordType = @type)
            AND (@search IS NULL OR s.Description LIKE @search)
            """;
        var p = new { projectId, status = q.Status, type = q.Type, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM ops.SafetyRecord s WHERE {where}", p);
        var items = await QueryAsync<SafetyDto>($"{SafetySelect} WHERE {where} ORDER BY s.RecordDate DESC, s.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY", p);
        return new PagedResult<SafetyDto>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<SafetyDto?> SafetyAsync(long id) => FirstAsync<SafetyDto?>($"{SafetySelect} WHERE s.Id = @id", new { id });

    public Task<OpsHead?> SafetyHeadAsync(long tenantId, long companyId, long id) =>
        FirstAsync<OpsHead?>("SELECT Id, ProjectId, Status FROM ops.SafetyRecord WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND IsDeleted = 0",
            new { tenantId, companyId, id });

    public Task<long> InsertSafetyAsync(long tenantId, long companyId, long projectId, SafetyInput i, DateOnly date, string status, long userId) =>
        ScalarAsync<long>("""
            INSERT ops.SafetyRecord(TenantId, CompanyId, ProjectId, RecordType, RecordDate, Description, Severity, ResponsiblePartnerId, CorrectiveAction, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @projectId, @RecordType, @date, @Description, @Severity, @ResponsiblePartnerId, @CorrectiveAction, @status, @userId)
            """, new { tenantId, companyId, projectId, i.RecordType, date, i.Description, i.Severity, i.ResponsiblePartnerId, i.CorrectiveAction, status, userId });

    public async Task<bool> CloseSafetyAsync(long id, string? correctiveAction, long userId) =>
        await ExecAsync("""
            UPDATE ops.SafetyRecord SET Status = N'CLOSED', CorrectiveAction = @correctiveAction, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'OPEN'
            """, new { id, correctiveAction, userId }) == 1;

    // ---- incidents --------------------------------------------------------------------------------------------------------------

    private const string IncidentSelect = """
        SELECT i.Id, i.IncidentNo, i.IncidentAt, i.IncidentType, i.Severity, i.Location, i.Description, i.InjuredCount, i.RootCause, i.CorrectiveAction,
               i.ReportedBy, u.FullName AS ReportedByName, i.Status, i.CreatedAt
        FROM ops.Incident i JOIN core.AppUser u ON u.Id = i.ReportedBy
        """;

    public async Task<PagedResult<IncidentDto>> ListIncidentsAsync(long projectId, OpsQuery q)
    {
        const string where = """
            i.ProjectId = @projectId AND i.IsDeleted = 0 AND (@status IS NULL OR i.Status = @status) AND (@type IS NULL OR i.IncidentType = @type)
            AND (@search IS NULL OR i.IncidentNo LIKE @search OR i.Description LIKE @search OR i.Location LIKE @search)
            """;
        var p = new { projectId, status = q.Status, type = q.Type, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM ops.Incident i WHERE {where}", p);
        var items = await QueryAsync<IncidentDto>($"{IncidentSelect} WHERE {where} ORDER BY i.IncidentAt DESC, i.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY", p);
        return new PagedResult<IncidentDto>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<IncidentDto?> IncidentAsync(long id) => FirstAsync<IncidentDto?>($"{IncidentSelect} WHERE i.Id = @id", new { id });

    public Task<IncidentHead?> IncidentHeadAsync(long tenantId, long companyId, long id) =>
        FirstAsync<IncidentHead?>("""
            SELECT Id, ProjectId, IncidentNo, Severity, RootCause, CorrectiveAction, Status FROM ops.Incident
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND IsDeleted = 0
            """, new { tenantId, companyId, id });

    public Task<long> InsertIncidentAsync(long tenantId, long companyId, long projectId, string no, IncidentInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT ops.Incident(TenantId, CompanyId, ProjectId, IncidentNo, IncidentAt, IncidentType, Severity, Location, Description, InjuredCount, ReportedBy, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @projectId, @no, @IncidentAt, @IncidentType, @Severity, @Location, @Description, @InjuredCount, @userId, N'REPORTED', @userId)
            """, new { tenantId, companyId, projectId, no, i.IncidentAt, i.IncidentType, i.Severity, i.Location, i.Description, i.InjuredCount, userId });

    public async Task<bool> SetIncidentStatusAsync(long id, string from, string to, string? rootCause, string? correctiveAction, long userId) =>
        await ExecAsync("""
            UPDATE ops.Incident SET Status = @to, RootCause = @rootCause, CorrectiveAction = @correctiveAction, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = @from
            """, new { id, from, to, rootCause, correctiveAction, userId }) == 1;
}
