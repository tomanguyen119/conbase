using Conbase.Application.Abstractions;
using Conbase.Application.Finance;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

public sealed class CashCountScheduleRepository(IDbSession db) : RepositoryBase(db), ICashCountScheduleRepository
{
    private const string LastCount = """
        (SELECT MAX(cc.CountDate) FROM pay.CashCount cc WHERE cc.BankAccountId = b.Id AND cc.Status = N'RECORDED' AND cc.IsDeleted = 0)
        """;

    public async Task<IReadOnlyList<CashCountScheduleDto>> ListAsync(long tenantId, long companyId) =>
        (await QueryAsync<CashCountScheduleDto>($"""
            SELECT b.Id AS BankAccountId, b.AccountCode, b.AccountName, cur.CurrencyCode, b.Status AS AccountStatus, b.OpeningDate,
                   s.Id AS ScheduleId, s.Frequency, s.ResponsibleUserId, u.FullName AS ResponsibleName, CAST(ISNULL(s.IsActive, 0) AS bit) AS IsActive,
                   s.EffectiveFrom, {LastCount} AS LastCountDate,
                   CASE WHEN s.Id IS NULL THEN NULL ELSE {RowVersionB64("s.RowVersion")} END AS RowVersion
            FROM pay.BankAccount b JOIN core.Currency cur ON cur.Id = b.CurrencyId
            LEFT JOIN pay.CashCountSchedule s ON s.BankAccountId = b.Id
            LEFT JOIN core.AppUser u ON u.Id = s.ResponsibleUserId
            WHERE b.TenantId = @tenantId AND b.CompanyId = @companyId AND b.AccountType = N'CASH' AND b.IsDeleted = 0
              AND (b.Status = N'ACTIVE' OR s.Id IS NOT NULL)
            ORDER BY b.AccountCode
            """, new { tenantId, companyId })).ToList();

    private const string RowSelect = $"""
        SELECT s.Id, s.TenantId, s.CompanyId, s.BankAccountId, b.AccountCode, b.AccountName, b.OpeningDate, s.Frequency, s.ResponsibleUserId,
               CAST(CASE WHEN ru.Id IS NOT NULL AND ru.IsDeleted = 0 AND ru.Status = N'ACTIVE' THEN 1 ELSE 0 END AS bit) AS ResponsibleActive,
               s.CreatedBy, s.IsActive, s.EffectiveFrom, s.LastReminderPeriodEnd, s.LastReminderStage, {LastCount} AS LastCountDate
        FROM pay.CashCountSchedule s JOIN pay.BankAccount b ON b.Id = s.BankAccountId LEFT JOIN core.AppUser ru ON ru.Id = s.ResponsibleUserId
        """;

    public Task<CashCountScheduleRow?> ByAccountAsync(long tenantId, long bankAccountId) =>
        FirstAsync<CashCountScheduleRow?>($"{RowSelect} WHERE s.TenantId = @tenantId AND s.BankAccountId = @bankAccountId", new { tenantId, bankAccountId });

    public Task<long> InsertAsync(long tenantId, long companyId, long bankAccountId, string frequency, long? responsibleUserId, bool isActive,
        DateOnly effectiveFrom, long userId) =>
        ScalarAsync<long>("""
            INSERT pay.CashCountSchedule(TenantId, CompanyId, BankAccountId, Frequency, ResponsibleUserId, IsActive, EffectiveFrom, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @bankAccountId, @frequency, @responsibleUserId, @isActive, @effectiveFrom, NULLIF(@userId, 0))
            """, new { tenantId, companyId, bankAccountId, frequency, responsibleUserId, isActive, effectiveFrom, userId });

    public async Task<bool> UpdateAsync(long id, string frequency, long? responsibleUserId, bool isActive, DateOnly effectiveFrom, bool resetReminder,
        long userId, byte[] rowVersion) =>
        await ExecAsync("""
            UPDATE pay.CashCountSchedule
            SET Frequency = @frequency, ResponsibleUserId = @responsibleUserId, IsActive = @isActive, EffectiveFrom = @effectiveFrom,
                LastReminderPeriodEnd = CASE WHEN @resetReminder = 1 THEN NULL ELSE LastReminderPeriodEnd END,
                LastReminderStage = CASE WHEN @resetReminder = 1 THEN NULL ELSE LastReminderStage END,
                UpdatedAt = sysutcdatetime(), UpdatedBy = NULLIF(@userId, 0)
            WHERE Id = @id AND RowVersion = @rowVersion
            """, new { id, frequency, responsibleUserId, isActive, effectiveFrom, resetReminder, userId, rowVersion }) == 1;

    public async Task<IReadOnlyList<CashCountScheduleRow>> ActiveAsync(long tenantId, long companyId) =>
        (await QueryAsync<CashCountScheduleRow>($"""
            {RowSelect}
            WHERE s.TenantId = @tenantId AND s.CompanyId = @companyId AND s.IsActive = 1 AND b.Status = N'ACTIVE' AND b.AccountType = N'CASH' AND b.IsDeleted = 0
            ORDER BY s.Id
            """, new { tenantId, companyId })).ToList();

    public Task MarkRemindedAsync(long id, DateOnly periodEnd, string stage) =>
        ExecAsync("UPDATE pay.CashCountSchedule SET LastReminderPeriodEnd = @periodEnd, LastReminderStage = @stage WHERE Id = @id",
            new { id, periodEnd, stage });

    public async Task<IReadOnlyList<(long TenantId, long CompanyId)>> ActiveCompaniesAsync() =>
        (await QueryAsync<(long, long)>("""
            SELECT DISTINCT s.TenantId, s.CompanyId FROM pay.CashCountSchedule s JOIN pay.BankAccount b ON b.Id = s.BankAccountId
            WHERE s.IsActive = 1 AND b.Status = N'ACTIVE' AND b.IsDeleted = 0
            """, null)).ToList();
}
