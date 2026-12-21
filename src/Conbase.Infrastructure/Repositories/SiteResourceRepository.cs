using Conbase.Application.Abstractions;
using Conbase.Application.Construction;
using Conbase.Infrastructure.Data;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

/// <summary>D6-04 (V125): crews, members, shifts and site attendance (res schema).</summary>
public sealed class SiteResourceRepository(IDbSession db) : RepositoryBase(db), ISiteResourceRepository
{
    // ---- shifts ---------------------------------------------------------------------------------------------------------------

    private static readonly string ShiftSelect = $"""
        SELECT s.Id, s.ShiftCode, s.ShiftName, CONVERT(varchar(5), s.StartTime, 108) AS StartTime, CONVERT(varchar(5), s.EndTime, 108) AS EndTime,
               s.Factor, s.IsActive, {RowVersionB64("s.RowVersion")} AS RowVersion
        FROM res.Shift s
        """;

    public async Task<IReadOnlyList<ShiftDto>> ShiftsAsync(long tenantId, long companyId, bool includeInactive) =>
        (await QueryAsync<ShiftDto>($"{ShiftSelect} WHERE s.TenantId = @tenantId AND s.CompanyId = @companyId AND s.IsDeleted = 0 AND (@includeInactive = 1 OR s.IsActive = 1) ORDER BY s.StartTime, s.ShiftCode",
            new { tenantId, companyId, includeInactive })).ToList();

    public Task<ShiftDto?> ShiftAsync(long tenantId, long companyId, long id) =>
        FirstAsync<ShiftDto?>($"{ShiftSelect} WHERE s.TenantId = @tenantId AND s.CompanyId = @companyId AND s.Id = @id AND s.IsDeleted = 0",
            new { tenantId, companyId, id });

    public async Task<bool> ShiftCodeExistsAsync(long companyId, string code, long? exceptId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM res.Shift WHERE CompanyId = @companyId AND ShiftCode = @code AND IsDeleted = 0 AND (@exceptId IS NULL OR Id <> @exceptId)",
            new { companyId, code, exceptId }) > 0;

    public Task<long> InsertShiftAsync(long tenantId, long companyId, ShiftInput i, TimeSpan? start, TimeSpan? end, decimal factor, long userId) =>
        ScalarAsync<long>("""
            INSERT INTO res.Shift (TenantId, CompanyId, ShiftCode, ShiftName, StartTime, EndTime, Factor, IsActive, CreatedBy)
            VALUES (@tenantId, @companyId, @ShiftCode, @ShiftName, @start, @end, @factor, @IsActive, @userId);
            SELECT CAST(SCOPE_IDENTITY() AS bigint);
            """, new { tenantId, companyId, i.ShiftCode, i.ShiftName, start, end, factor, i.IsActive, userId });

    public async Task<bool> UpdateShiftAsync(long id, ShiftInput i, TimeSpan? start, TimeSpan? end, decimal factor, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE res.Shift SET ShiftCode = @ShiftCode, ShiftName = @ShiftName, StartTime = @start, EndTime = @end, Factor = @factor, IsActive = @IsActive,
                   UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion
            """, new { id, i.ShiftCode, i.ShiftName, start, end, factor, i.IsActive, rowVersion, userId }) == 1;

    // ---- crews ----------------------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<CrewListItem>> CrewsAsync(long tenantId, long companyId, string? search, bool includeInactive) =>
        (await QueryAsync<CrewListItem>("""
            SELECT c.Id, c.CrewCode, c.CrewName, c.CrewType, c.PartnerId, p.PartnerName, c.ContractId, ct.ContractNo, c.LeaderName, c.DailyRate, c.IsActive,
                   (SELECT COUNT(*) FROM res.CrewMember m WHERE m.CrewId = c.Id AND m.IsDeleted = 0 AND m.IsActive = 1) AS MemberCount
            FROM res.Crew c LEFT JOIN core.Partner p ON p.Id = c.PartnerId LEFT JOIN ctr.Contract ct ON ct.Id = c.ContractId
            WHERE c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.IsDeleted = 0 AND (@includeInactive = 1 OR c.IsActive = 1)
              AND (@search IS NULL OR c.CrewCode LIKE @search OR c.CrewName LIKE @search OR p.PartnerName LIKE @search)
            ORDER BY c.CrewCode
            """, new { tenantId, companyId, includeInactive, search = Like(search) })).ToList();

    public Task<CrewRow?> CrewRowAsync(long tenantId, long companyId, long id) =>
        FirstAsync<CrewRow?>("""
            SELECT Id, TenantId, CompanyId, CrewCode, CrewName, CrewType, PartnerId, ContractId, DailyRate, CostCodeId, IsActive
            FROM res.Crew WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND IsDeleted = 0
            """, new { tenantId, companyId, id });

    public Task<CrewDetail?> CrewAsync(long tenantId, long companyId, long id) =>
        FirstAsync<CrewDetail?>($"""
            SELECT c.Id, c.CrewCode, c.CrewName, c.CrewType, c.PartnerId, p.PartnerName, c.ContractId, ct.ContractNo, c.LeaderName, c.LeaderPhone, c.DailyRate,
                   c.CostCodeId, cc.CostCode, c.IsActive, {RowVersionB64("c.RowVersion")} AS RowVersion
            FROM res.Crew c LEFT JOIN core.Partner p ON p.Id = c.PartnerId LEFT JOIN ctr.Contract ct ON ct.Id = c.ContractId
                 LEFT JOIN est.CostCode cc ON cc.Id = c.CostCodeId
            WHERE c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.Id = @id AND c.IsDeleted = 0
            """, new { tenantId, companyId, id });

    public async Task<IReadOnlyList<CrewMemberDto>> MembersAsync(long crewId) =>
        (await QueryAsync<CrewMemberDto>($"""
            SELECT m.Id, m.HrEmployeeId, ISNULL(h.FullName, m.FullName) AS FullName, h.EmployeeCode, m.IdNumber, m.TradeName, m.JoinedOn, m.LeftOn, m.IsActive,
                   CAST(CASE WHEN m.HrEmployeeId IS NULL THEN 0 ELSE 1 END AS bit) AS HasEmploymentContract, {RowVersionB64("m.RowVersion")} AS RowVersion
            FROM res.CrewMember m LEFT JOIN core.HrEmployee h ON h.Id = m.HrEmployeeId
            WHERE m.CrewId = @crewId AND m.IsDeleted = 0
            ORDER BY m.IsActive DESC, ISNULL(h.FullName, m.FullName)
            """, new { crewId })).ToList();

    public async Task<bool> CrewCodeExistsAsync(long companyId, string code, long? exceptId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM res.Crew WHERE CompanyId = @companyId AND CrewCode = @code AND IsDeleted = 0 AND (@exceptId IS NULL OR Id <> @exceptId)",
            new { companyId, code, exceptId }) > 0;

    public Task<long> InsertCrewAsync(long tenantId, long companyId, CrewInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT INTO res.Crew (TenantId, CompanyId, CrewCode, CrewName, CrewType, PartnerId, ContractId, LeaderName, LeaderPhone, DailyRate, CostCodeId, IsActive, CreatedBy)
            VALUES (@tenantId, @companyId, @CrewCode, @CrewName, @CrewType, @PartnerId, @ContractId, @LeaderName, @LeaderPhone, @DailyRate, @CostCodeId, @IsActive, @userId);
            SELECT CAST(SCOPE_IDENTITY() AS bigint);
            """, new { tenantId, companyId, i.CrewCode, i.CrewName, i.CrewType, i.PartnerId, i.ContractId, i.LeaderName, i.LeaderPhone, i.DailyRate, i.CostCodeId, i.IsActive, userId });

    public async Task<bool> UpdateCrewAsync(long id, CrewInput i, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE res.Crew SET CrewCode = @CrewCode, CrewName = @CrewName, CrewType = @CrewType, PartnerId = @PartnerId, ContractId = @ContractId,
                   LeaderName = @LeaderName, LeaderPhone = @LeaderPhone, DailyRate = @DailyRate, CostCodeId = @CostCodeId, IsActive = @IsActive,
                   UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion
            """, new { id, i.CrewCode, i.CrewName, i.CrewType, i.PartnerId, i.ContractId, i.LeaderName, i.LeaderPhone, i.DailyRate, i.CostCodeId, i.IsActive, rowVersion, userId }) == 1;

    public async Task<bool> PartnerExistsAsync(long tenantId, long partnerId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.Partner WHERE TenantId = @tenantId AND Id = @partnerId AND IsDeleted = 0", new { tenantId, partnerId }) > 0;

    public async Task<bool> CostCodeActiveAsync(long tenantId, long costCodeId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM est.CostCode WHERE TenantId = @tenantId AND Id = @costCodeId AND IsDeleted = 0 AND IsActive = 1",
            new { tenantId, costCodeId }) > 0;

    public Task<CrewContractRef?> ContractAsync(long tenantId, long companyId, long contractId) =>
        FirstAsync<CrewContractRef?>("""
            SELECT Id, ContractNo, ProjectId, PartnerId, Direction, Status FROM ctr.Contract
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @contractId AND IsDeleted = 0
            """, new { tenantId, companyId, contractId });

    public async Task<(long LineId, decimal UnitPrice)?> ManDayLineAsync(long contractId)
    {
        var rows = (await QueryAsync<(long LineId, decimal UnitPrice)>($"""
            SELECT TOP (1) l.Id, l.UnitPrice FROM ctr.ContractLine l JOIN est.BoqItem bi ON bi.Id = l.BoqItemId JOIN mat.Uom u ON u.Id = bi.UomId
            WHERE l.ContractId = @contractId AND u.UomCode = N'{CrewValues.ManDayUom}' AND l.UnitPrice > 0
            ORDER BY l.Id
            """, new { contractId })).ToList();
        return rows.Count == 0 ? null : rows[0];
    }

    public Task<decimal> AcceptedOnContractLineAsync(long contractLineId) =>
        ScalarAsync<decimal>("""
            SELECT ISNULL(SUM(al.CurrentQuantity), 0)
            FROM ctr.ContractLine cl JOIN acp.Acceptance a ON a.ContractId = cl.ContractId AND a.IsDeleted = 0 AND a.Status IN (N'APPROVED', N'PENDING_APPROVAL')
                 JOIN acp.AcceptanceLine al ON al.AcceptanceId = a.Id AND al.BoqItemId = cl.BoqItemId
            WHERE cl.Id = @contractLineId
            """, new { contractLineId });

    // ---- members --------------------------------------------------------------------------------------------------------------

    public async Task<bool> HrEmployeeExistsAsync(long tenantId, long hrEmployeeId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.HrEmployee WHERE TenantId = @tenantId AND Id = @hrEmployeeId", new { tenantId, hrEmployeeId }) > 0;

    public async Task<bool> HrMemberExistsAsync(long crewId, long hrEmployeeId, long? exceptId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM res.CrewMember WHERE CrewId = @crewId AND HrEmployeeId = @hrEmployeeId AND IsDeleted = 0 AND (@exceptId IS NULL OR Id <> @exceptId)
            """, new { crewId, hrEmployeeId, exceptId }) > 0;

    private const string MemberRowSelect = """
        SELECT m.Id, m.CrewId, m.HrEmployeeId, m.JoinedOn, m.LeftOn, m.IsActive, ISNULL(h.FullName, m.FullName) AS FullName
        FROM res.CrewMember m LEFT JOIN core.HrEmployee h ON h.Id = m.HrEmployeeId
        """;

    public Task<CrewMemberRow?> MemberAsync(long crewId, long memberId) =>
        FirstAsync<CrewMemberRow?>($"{MemberRowSelect} WHERE m.CrewId = @crewId AND m.Id = @memberId AND m.IsDeleted = 0", new { crewId, memberId });

    public Task<long> InsertMemberAsync(long tenantId, long crewId, CrewMemberInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT INTO res.CrewMember (TenantId, CrewId, HrEmployeeId, FullName, IdNumber, TradeName, JoinedOn, LeftOn, IsActive, CreatedBy)
            VALUES (@tenantId, @crewId, @HrEmployeeId, @FullName, @IdNumber, @TradeName, @JoinedOn, @LeftOn, @IsActive, @userId);
            SELECT CAST(SCOPE_IDENTITY() AS bigint);
            """, new { tenantId, crewId, i.HrEmployeeId, i.FullName, i.IdNumber, i.TradeName, i.JoinedOn, i.LeftOn, i.IsActive, userId });

    public async Task<bool> UpdateMemberAsync(long id, CrewMemberInput i, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE res.CrewMember SET HrEmployeeId = @HrEmployeeId, FullName = @FullName, IdNumber = @IdNumber, TradeName = @TradeName, JoinedOn = @JoinedOn,
                   LeftOn = @LeftOn, IsActive = @IsActive, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion
            """, new { id, i.HrEmployeeId, i.FullName, i.IdNumber, i.TradeName, i.JoinedOn, i.LeftOn, i.IsActive, rowVersion, userId }) == 1;

    /// <summary>Soft delete; the ID-card number is wiped at once (no longer needed – minimum retention).</summary>
    public async Task<bool> DeleteMemberAsync(long id, long userId) =>
        await ExecAsync("""
            UPDATE res.CrewMember SET IsDeleted = 1, IsActive = 0, IdNumber = NULL, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id AND IsDeleted = 0
            """, new { id, userId }) == 1;

    public async Task<IReadOnlyList<CrewMemberRow>> MembersOfAsync(long crewId, IReadOnlyCollection<long> memberIds) =>
        memberIds.Count == 0 ? [] :
        (await QueryAsync<CrewMemberRow>($"{MemberRowSelect} WHERE m.CrewId = @crewId AND m.Id IN @memberIds AND m.IsDeleted = 0", new { crewId, memberIds })).ToList();

    // ---- attendance -----------------------------------------------------------------------------------------------------------

    public async Task<PagedResult<CrewAttendanceListItem>> AttendanceListAsync(long projectId, CrewAttendanceQuery q)
    {
        const string where = """
            a.ProjectId = @projectId AND a.IsDeleted = 0 AND (@status IS NULL OR a.Status = @status) AND (@crewId IS NULL OR a.CrewId = @crewId)
            AND (@from IS NULL OR a.WorkDate >= @from) AND (@to IS NULL OR a.WorkDate <= @to)
            AND (@search IS NULL OR a.AttendanceNo LIKE @search OR c.CrewName LIKE @search OR c.CrewCode LIKE @search)
            """;
        var p = new { projectId, status = q.Status, crewId = q.CrewId, from = q.From, to = q.To, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM res.CrewAttendance a JOIN res.Crew c ON c.Id = a.CrewId WHERE {where}", p);
        var items = await QueryAsync<CrewAttendanceListItem>($"""
            SELECT a.Id, a.AttendanceNo, a.ProjectId, a.CrewId, c.CrewCode, c.CrewName, a.ShiftId, s.ShiftName, a.WbsItemId, w.WbsCode, a.WorkDate,
                   a.HeadCount, a.TotalManDays, a.Status, a.CostAmount
            FROM res.CrewAttendance a JOIN res.Crew c ON c.Id = a.CrewId LEFT JOIN res.Shift s ON s.Id = a.ShiftId LEFT JOIN prj.WbsItem w ON w.Id = a.WbsItemId
            WHERE {where}
            ORDER BY a.WorkDate DESC, a.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<CrewAttendanceListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<CrewAttendanceRow?> AttendanceRowAsync(long tenantId, long id, bool forUpdate = false) =>
        FirstAsync<CrewAttendanceRow?>($"""
            SELECT Id, TenantId, CompanyId, AttendanceNo, ProjectId, CrewId, ShiftId, WbsItemId, WorkDate, TotalManDays, Status, WorkflowInstanceId, CreatedBy
            FROM res.CrewAttendance {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")}
            WHERE TenantId = @tenantId AND Id = @id AND IsDeleted = 0
            """, new { tenantId, id });

    public async Task<CrewAttendanceDetail?> AttendanceAsync(long tenantId, long id)
    {
        var d = await FirstAsync<CrewAttendanceDetail?>($"""
            SELECT a.Id, a.AttendanceNo, a.ProjectId, pr.ProjectCode, a.CrewId, c.CrewCode, c.CrewName, a.ShiftId, s.ShiftName, ISNULL(s.Factor, 1) AS ShiftFactor,
                   a.WbsItemId, w.WbsCode, a.WorkDate, a.HeadCount, a.TotalManDays, a.Note, a.Status, a.WorkflowInstanceId, a.ApprovedAt, a.UnitRate,
                   a.RateSource, a.CostedManDays, a.CostAmount, a.CreatedBy, cu.FullName AS CreatedByName, {RowVersionB64("a.RowVersion")} AS RowVersion
            FROM res.CrewAttendance a JOIN prj.Project pr ON pr.Id = a.ProjectId JOIN res.Crew c ON c.Id = a.CrewId LEFT JOIN res.Shift s ON s.Id = a.ShiftId
                 LEFT JOIN prj.WbsItem w ON w.Id = a.WbsItemId LEFT JOIN core.AppUser cu ON cu.Id = a.CreatedBy
            WHERE a.TenantId = @tenantId AND a.Id = @id AND a.IsDeleted = 0
            """, new { tenantId, id });
        if (d is null) return null;
        var lines = await QueryAsync<CrewAttendanceLineDto>("""
            SELECT l.Id, l.MemberId, ISNULL(h.FullName, m.FullName) AS FullName, CAST(CASE WHEN m.HrEmployeeId IS NULL THEN 0 ELSE 1 END AS bit) AS HasEmploymentContract,
                   l.ManDays, l.Note
            FROM res.CrewAttendanceLine l JOIN res.CrewMember m ON m.Id = l.MemberId LEFT JOIN core.HrEmployee h ON h.Id = m.HrEmployeeId
            WHERE l.AttendanceId = @id ORDER BY l.Id
            """, new { id });
        return d with { Lines = lines.ToList() };
    }

    private const string Live = "N'DRAFT', N'PENDING_APPROVAL', N'APPROVED'";

    public Task<string?> DuplicateAttendanceAsync(long projectId, long crewId, DateOnly date, long? shiftId, long? exceptId) =>
        FirstAsync<string?>($"""
            SELECT TOP (1) AttendanceNo FROM res.CrewAttendance
            WHERE ProjectId = @projectId AND CrewId = @crewId AND WorkDate = @date AND IsDeleted = 0 AND Status IN ({Live})
              AND ((@shiftId IS NULL AND ShiftId IS NULL) OR ShiftId = @shiftId) AND (@exceptId IS NULL OR Id <> @exceptId)
            """, new { projectId, crewId, date, shiftId, exceptId });

    public async Task<IReadOnlyList<(string FullName, string AttendanceNo)>> MembersAttendedAsync(IReadOnlyCollection<long> memberIds, DateOnly date, long? shiftId, long? exceptId)
    {
        if (memberIds.Count == 0) return [];
        // the same person (same member row, or the same HrOnline employee through another crew) on another live sheet of the day and shift
        return (await QueryAsync<(string FullName, string AttendanceNo)>($"""
            SELECT DISTINCT ISNULL(h.FullName, om.FullName) AS FullName, a.AttendanceNo
            FROM res.CrewMember m
                 JOIN res.CrewMember om ON om.Id = m.Id OR (m.HrEmployeeId IS NOT NULL AND om.HrEmployeeId = m.HrEmployeeId)
                 JOIN res.CrewAttendanceLine l ON l.MemberId = om.Id
                 JOIN res.CrewAttendance a ON a.Id = l.AttendanceId
                 LEFT JOIN core.HrEmployee h ON h.Id = om.HrEmployeeId
            WHERE m.Id IN @memberIds AND a.WorkDate = @date AND a.IsDeleted = 0 AND a.Status IN ({Live})
              AND ((@shiftId IS NULL AND a.ShiftId IS NULL) OR a.ShiftId = @shiftId) AND (@exceptId IS NULL OR a.Id <> @exceptId)
            """, new { memberIds, date, shiftId, exceptId })).ToList();
    }

    public Task<long> InsertAttendanceAsync(long tenantId, long companyId, string no, long projectId, CrewAttendanceInput i, DateOnly date, int headCount,
        decimal total, long userId) =>
        ScalarAsync<long>("""
            INSERT INTO res.CrewAttendance (TenantId, CompanyId, AttendanceNo, ProjectId, CrewId, ShiftId, WbsItemId, WorkDate, TotalManDays, HeadCount, Note, Status, CreatedBy)
            VALUES (@tenantId, @companyId, @no, @projectId, @CrewId, @ShiftId, @WbsItemId, @date, @total, @headCount, @Note, N'DRAFT', @userId);
            SELECT CAST(SCOPE_IDENTITY() AS bigint);
            """, new { tenantId, companyId, no, projectId, i.CrewId, i.ShiftId, i.WbsItemId, date, total, headCount, Note = Clean(i.Note), userId });

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public async Task<bool> UpdateAttendanceAsync(long id, CrewAttendanceInput i, DateOnly date, int headCount, decimal total, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE res.CrewAttendance SET ShiftId = @ShiftId, WbsItemId = @WbsItemId, WorkDate = @date, TotalManDays = @total, HeadCount = @headCount, Note = @Note,
                   UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND IsDeleted = 0 AND Status = N'DRAFT' AND RowVersion = @rowVersion
            """, new { id, i.ShiftId, i.WbsItemId, date, total, headCount, Note = Clean(i.Note), rowVersion, userId }) == 1;

    public async Task ReplaceAttendanceLinesAsync(long tenantId, long attendanceId, IReadOnlyList<CrewAttendanceLineInput> lines, long userId)
    {
        await ExecAsync("DELETE FROM res.CrewAttendanceLine WHERE AttendanceId = @attendanceId", new { attendanceId });
        foreach (var l in lines)
            await ExecAsync("""
                INSERT INTO res.CrewAttendanceLine (TenantId, AttendanceId, MemberId, ManDays, Note, CreatedBy)
                VALUES (@tenantId, @attendanceId, @MemberId, @ManDays, @Note, @userId)
                """, new { tenantId, attendanceId, l.MemberId, l.ManDays, Note = Clean(l.Note), userId });
    }

    public async Task<bool> SetAttendanceStatusAsync(long id, string from, string to, long userId, long? workflowInstanceId = null) =>
        await ExecAsync("""
            UPDATE res.CrewAttendance SET Status = @to, WorkflowInstanceId = ISNULL(@workflowInstanceId, WorkflowInstanceId), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND IsDeleted = 0 AND Status = @from
            """, new { id, from, to, userId, workflowInstanceId }) == 1;

    public async Task<IReadOnlyList<AttendanceCostLine>> CostLinesAsync(long attendanceId) =>
        (await QueryAsync<AttendanceCostLine>("""
            SELECT l.MemberId, l.ManDays, CAST(CASE WHEN m.HrEmployeeId IS NULL THEN 0 ELSE 1 END AS bit) AS HasEmploymentContract
            FROM res.CrewAttendanceLine l JOIN res.CrewMember m ON m.Id = l.MemberId
            WHERE l.AttendanceId = @attendanceId
            """, new { attendanceId })).ToList();

    public async Task<decimal> ShiftFactorAsync(long? shiftId) =>
        shiftId is null ? 1m : await ScalarAsync<decimal?>("SELECT Factor FROM res.Shift WHERE Id = @shiftId", new { shiftId }) ?? 1m;

    public Task SetApprovedAsync(long id, DateTime approvedAt, decimal? unitRate, string rateSource, decimal? costedManDays, decimal? costAmount, long userId) =>
        ExecAsync("""
            UPDATE res.CrewAttendance SET Status = N'APPROVED', ApprovedAt = @approvedAt, UnitRate = @unitRate, RateSource = @rateSource,
                   CostedManDays = @costedManDays, CostAmount = @costAmount, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'PENDING_APPROVAL'
            """, new { id, approvedAt, unitRate, rateSource, costedManDays, costAmount, userId });

    public async Task<(string? Status, long? BranchId)> ProjectAsync(long tenantId, long companyId, long projectId)
    {
        var rows = (await QueryAsync<(string? Status, long? BranchId)>("""
            SELECT Status, BranchId FROM prj.Project WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @projectId AND IsDeleted = 0
            """, new { tenantId, companyId, projectId })).ToList();
        return rows.Count == 0 ? (null, null) : rows[0];
    }

    public Task<int> ProjectDecimalsAsync(long tenantId, long projectId) =>
        ScalarAsync<int>("""
            SELECT ISNULL((SELECT CAST(cu.DecimalPlaces AS int) FROM prj.Project p JOIN core.Currency cu ON cu.Id = p.CurrencyId
                           WHERE p.TenantId = @tenantId AND p.Id = @projectId), 0)
            """, new { tenantId, projectId });
}
