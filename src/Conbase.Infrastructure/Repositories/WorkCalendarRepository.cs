using Conbase.Application.Abstractions;
using Conbase.Application.Work;
using Conbase.Infrastructure.Data;
using Conbase.Shared;
using Dapper;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Tenant working calendar (V092): prj.WorkCalendarDay rows of the tenant (CompanyId NULL) and of one company – never another tenant's.</summary>
public sealed class WorkCalendarRepository(IDbSession db) : RepositoryBase(db), IWorkCalendarRepository
{
    private async Task<IReadOnlyList<T>> Q<T>(string sql, object? p = null) => (await QueryAsync<T>(sql, p)).AsList();

    private const string Duplicate = "Ngày này đã có trong lịch làm việc.";

    public Task<IReadOnlyList<WorkCalendarEntry>> EntriesAsync(long tenantId, long companyId, DateOnly from, DateOnly to) => Q<WorkCalendarEntry>("""
        SELECT CalendarDate AS Date, DayType, DayName, WorkingHours, CAST(CASE WHEN CompanyId IS NULL THEN 0 ELSE 1 END AS bit) AS CompanyOnly
        FROM prj.WorkCalendarDay
        WHERE TenantId = @tenantId AND (CompanyId IS NULL OR CompanyId = @companyId) AND CalendarDate BETWEEN @from AND @to
        ORDER BY CalendarDate
        """, new { tenantId, companyId, from, to });

    public Task<IReadOnlyList<WorkCalendarDayDto>> ListAsync(long tenantId, long companyId, DateOnly from, DateOnly to) => Q<WorkCalendarDayDto>($"""
        SELECT d.Id, d.CalendarDate, d.DayType, d.DayName, d.WorkingHours, CAST(CASE WHEN d.CompanyId IS NULL THEN 0 ELSE 1 END AS bit) AS CompanyOnly,
               c.CompanyName, d.Note, COALESCE(uu.FullName, cu.FullName) AS UpdatedByName, COALESCE(d.UpdatedAt, d.CreatedAt) AS UpdatedAt,
               {RowVersionB64("d.RowVersion")} AS RowVersion
        FROM prj.WorkCalendarDay d
        LEFT JOIN core.Company c ON c.Id = d.CompanyId
        LEFT JOIN core.AppUser cu ON cu.Id = d.CreatedBy
        LEFT JOIN core.AppUser uu ON uu.Id = d.UpdatedBy
        WHERE d.TenantId = @tenantId AND (d.CompanyId IS NULL OR d.CompanyId = @companyId) AND d.CalendarDate BETWEEN @from AND @to
        ORDER BY d.CalendarDate, d.ScopeCompanyId
        """, new { tenantId, companyId, from, to });

    public Task<WorkCalendarDayRow?> GetAsync(long tenantId, long companyId, long id) => FirstAsync<WorkCalendarDayRow>($"""
        SELECT Id, TenantId, CompanyId, CalendarDate, DayType, DayName, WorkingHours, Note, {RowVersionB64("RowVersion")} AS RowVersion
        FROM prj.WorkCalendarDay WHERE Id = @id AND TenantId = @tenantId AND (CompanyId IS NULL OR CompanyId = @companyId)
        """, new { tenantId, companyId, id });

    public async Task<bool> ExistsAsync(long tenantId, long? companyId, DateOnly date, long? exceptId) => await ScalarAsync<int>("""
        SELECT COUNT(*) FROM prj.WorkCalendarDay WITH (UPDLOCK, HOLDLOCK)
        WHERE TenantId = @tenantId AND ScopeCompanyId = ISNULL(@companyId, 0) AND CalendarDate = @date AND (@exceptId IS NULL OR Id <> @exceptId)
        """, new { tenantId, companyId, date, exceptId }) > 0;

    public async Task<long> InsertAsync(long tenantId, long? companyId, WorkCalendarDayInput i, long userId)
    {
        try
        {
            return await ScalarAsync<long>("""
                INSERT prj.WorkCalendarDay (TenantId, CompanyId, CalendarDate, DayType, DayName, WorkingHours, Note, CreatedBy)
                OUTPUT INSERTED.Id
                VALUES (@tenantId, @companyId, @CalendarDate, @DayType, @DayName, @WorkingHours, @Note, @userId)
                """, new { tenantId, companyId, userId, i.CalendarDate, i.DayType, i.DayName, i.WorkingHours, i.Note });
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new ConflictException(Duplicate, "DAY_EXISTS");
        }
    }

    public async Task<bool> UpdateAsync(long id, long? companyId, WorkCalendarDayInput i, byte[]? rowVersion, long userId)
    {
        try
        {
            return await ExecAsync("""
                UPDATE prj.WorkCalendarDay SET CompanyId = @companyId, CalendarDate = @CalendarDate, DayType = @DayType, DayName = @DayName,
                       WorkingHours = @WorkingHours, Note = @Note, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
                WHERE Id = @id AND RowVersion = @rowVersion
                """, new { id, companyId, rowVersion, userId, i.CalendarDate, i.DayType, i.DayName, i.WorkingHours, i.Note }) == 1;
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new ConflictException(Duplicate, "DAY_EXISTS");
        }
    }

    public async Task<bool> DeleteAsync(long id, byte[]? rowVersion) =>
        await ExecAsync("DELETE prj.WorkCalendarDay WHERE Id = @id AND RowVersion = @rowVersion", new { id, rowVersion }) == 1;
}
