using Conbase.Application.Abstractions;
using Conbase.Application.Analytics.Semantic;
using Conbase.Infrastructure.Data;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Schedules, runs and export jobs of the report studio (rpt.ReportSchedule / ScheduleRecipient / ScheduleRun / ExportJob).</summary>
public sealed class StudioDistributionRepository(IDbSession db) : RepositoryBase(db), IStudioDistributionRepository
{
    private const string JobColumns = """
        j.Id, j.TenantId, j.CompanyId, j.UserId, j.ReportId, j.ScheduleId, j.ScheduleRunId, j.Format, j.TemplateId, j.ParametersJson, j.DeliverEmail, j.Status,
        j.Message, j.ReportName, j.ReportVersion, j.FileName, j.ContentType, j.StorageKey, j.FileSize, j.Sha256, j.DeniedSections, j.DownloadCount, j.CreatedAt,
        j.FinishedAt, j.ExpiresAt, s.ScheduleName, r.ReportName AS CurrentReportName
        FROM rpt.ExportJob j LEFT JOIN rpt.ReportSchedule s ON s.Id = j.ScheduleId LEFT JOIN rpt.Report r ON r.Id = j.ReportId
        """;

    // ------------------------------------------------------------------ export jobs
    public Task<long> InsertExportJobAsync(ExportJobInsert j) => ScalarAsync<long>("""
        INSERT rpt.ExportJob (TenantId, CompanyId, UserId, ReportId, ScheduleId, ScheduleRunId, Format, TemplateId, ParametersJson, DeliverEmail, Status)
        OUTPUT inserted.Id
        VALUES (@TenantId, @CompanyId, @UserId, @ReportId, @ScheduleId, @ScheduleRunId, @Format, @TemplateId, @ParametersJson, @DeliverEmail, N'QUEUED')
        """, j);

    public Task<ExportJobRow?> GetExportJobAsync(long tenantId, long userId, long id) =>
        FirstAsync<ExportJobRow>($"SELECT {JobColumns} WHERE j.Id = @id AND j.TenantId = @tenantId AND j.UserId = @userId", new { tenantId, userId, id });

    public Task<ExportJobRow?> GetExportJobByIdAsync(long id) => FirstAsync<ExportJobRow>($"SELECT {JobColumns} WHERE j.Id = @id", new { id });

    public async Task<IReadOnlyList<ExportJobRow>> ListExportJobsAsync(long tenantId, long userId, int take) =>
        (await QueryAsync<ExportJobRow>($"SELECT TOP (@take) {JobColumns} WHERE j.TenantId = @tenantId AND j.UserId = @userId ORDER BY j.CreatedAt DESC, j.Id DESC",
            new { tenantId, userId, take })).ToList();

    public Task<int> PendingExportJobsAsync(long tenantId, long userId) => ScalarAsync<int>(
        "SELECT COUNT(*) FROM rpt.ExportJob WHERE TenantId = @tenantId AND UserId = @userId AND ScheduleId IS NULL AND Status IN (N'QUEUED', N'RUNNING')",
        new { tenantId, userId });

    public async Task<IReadOnlyList<ClaimedExportJob>> ClaimExportJobsAsync(int take)
    {
        await ExecAsync("""
            UPDATE rpt.ExportJob SET Status = N'QUEUED', StartedAt = NULL
            WHERE Status = N'RUNNING' AND StartedAt < DATEADD(MINUTE, -30, SYSUTCDATETIME())
            """);
        return (await QueryAsync<ClaimedExportJob>("""
            DECLARE @claimed TABLE (Id bigint);
            WITH next AS (SELECT TOP (@take) * FROM rpt.ExportJob WITH (ROWLOCK, READPAST, UPDLOCK) WHERE Status = N'QUEUED' ORDER BY Id)
            UPDATE next SET Status = N'RUNNING', StartedAt = SYSUTCDATETIME() OUTPUT inserted.Id INTO @claimed;
            SELECT j.Id, j.TenantId, j.CompanyId, j.UserId, CAST(ISNULL(u.IsTenantAdmin, 0) AS bit) AS IsTenantAdmin
            FROM @claimed c JOIN rpt.ExportJob j ON j.Id = c.Id LEFT JOIN core.AppUser u ON u.Id = j.UserId ORDER BY j.Id
            """, new { take })).ToList();
    }

    public Task CompleteExportJobAsync(long id, ExportJobResult r) => ExecAsync("""
        UPDATE rpt.ExportJob SET Status = @Status, Message = @Message, ReportName = COALESCE(@ReportName, ReportName), ReportVersion = @ReportVersion,
               FileName = @FileName, ContentType = @ContentType, StorageKey = @StorageKey, FileSize = @FileSize, Sha256 = @Sha256,
               DeniedSections = @DeniedSections, ExpiresAt = @ExpiresAt, FinishedAt = SYSUTCDATETIME()
        WHERE Id = @id
        """, new { id, r.Status, r.Message, r.ReportName, r.ReportVersion, r.FileName, r.ContentType, r.StorageKey, r.FileSize, r.Sha256, r.DeniedSections, r.ExpiresAt });

    public Task IncrementDownloadAsync(long id) => ExecAsync("UPDATE rpt.ExportJob SET DownloadCount = DownloadCount + 1 WHERE Id = @id", new { id });

    private const string UserColumns = """
        u.Id, u.TenantId, u.UserName, u.FullName, u.Email, u.UserType, u.Status, u.IsLocked, u.IsDeleted, u.IsTenantAdmin,
        CAST(CASE WHEN EXISTS (SELECT 1 FROM core.UserCompany uc WHERE uc.UserId = u.Id AND uc.CompanyId = @companyId) THEN 1 ELSE 0 END AS bit) AS InCompany
        """;

    public Task<RecipientUser?> GetRecipientAsync(long tenantId, long companyId, long userId) => FirstAsync<RecipientUser>(
        $"SELECT {UserColumns} FROM core.AppUser u WHERE u.Id = @userId AND u.TenantId = @tenantId", new { tenantId, companyId, userId });

    public async Task<IReadOnlyList<RecipientUser>> GetRecipientsAsync(long tenantId, long companyId, IReadOnlyList<long> userIds) =>
        userIds.Count == 0 ? [] : (await QueryAsync<RecipientUser>($"SELECT {UserColumns} FROM core.AppUser u WHERE u.TenantId = @tenantId AND u.Id IN @userIds",
            new { tenantId, companyId, userIds })).ToList();

    public async Task<IReadOnlyList<RecipientCandidate>> SearchRecipientsAsync(long tenantId, long companyId, string? search, int take) =>
        (await QueryAsync<RecipientCandidate>("""
        SELECT TOP (@take) u.Id AS UserId, u.FullName, u.Email, u.UserName
        FROM core.AppUser u
        WHERE u.TenantId = @tenantId AND u.IsDeleted = 0 AND u.IsLocked = 0 AND u.Status = N'ACTIVE' AND u.UserType = N'INTERNAL'
          AND EXISTS (SELECT 1 FROM core.UserCompany uc WHERE uc.UserId = u.Id AND uc.CompanyId = @companyId)
          AND (@search IS NULL OR u.FullName LIKE @search OR u.UserName LIKE @search OR u.Email LIKE @search)
        ORDER BY u.FullName, u.Id
        """, new { tenantId, companyId, search = Like(search), take })).ToList();

    public Task EnqueueEmailAsync(long tenantId, string recipient, string subject, string body) => ExecAsync(
        "INSERT core.OutboxMessage(TenantId, Channel, Recipient, Subject, Body) VALUES (@tenantId, N'EMAIL', @recipient, @subject, @body)",
        new { tenantId, recipient, subject, body });

    // ------------------------------------------------------------------ schedules
    private static readonly string ScheduleColumns = $"""
        s.Id, s.TenantId, s.CompanyId, s.OwnerUserId, o.FullName AS OwnerName, s.ReportId, r.ReportName, s.ScheduleName, s.Format, s.TemplateId,
        t.FileName AS TemplateName, s.ParametersJson, s.Frequency, s.TimeOfDay, s.DayOfWeek, s.DayOfMonth, s.DeliverEmail, s.IsActive, s.NextRunAt,
        s.LastRunAt, s.LastStatus, {RowVersionB64("s.RowVersion")} AS RowVersion
        FROM rpt.ReportSchedule s JOIN core.AppUser o ON o.Id = s.OwnerUserId LEFT JOIN rpt.Report r ON r.Id = s.ReportId AND r.IsDeleted = 0
        LEFT JOIN rpt.ReportTemplate t ON t.Id = s.TemplateId
        """;

    public async Task<IReadOnlyList<ScheduleRow>> ListSchedulesAsync(long tenantId, long ownerUserId) =>
        (await QueryAsync<ScheduleRow>($"SELECT {ScheduleColumns} WHERE s.TenantId = @tenantId AND s.OwnerUserId = @ownerUserId AND s.IsDeleted = 0 ORDER BY s.ScheduleName, s.Id",
            new { tenantId, ownerUserId })).ToList();

    public Task<ScheduleRow?> GetScheduleAsync(long tenantId, long id) =>
        FirstAsync<ScheduleRow>($"SELECT {ScheduleColumns} WHERE s.Id = @id AND s.TenantId = @tenantId AND s.IsDeleted = 0", new { tenantId, id });

    public Task<long> InsertScheduleAsync(ScheduleWrite s) => ScalarAsync<long>("""
        INSERT rpt.ReportSchedule (TenantId, CompanyId, OwnerUserId, ReportId, ScheduleName, Format, TemplateId, ParametersJson, Frequency, TimeOfDay,
            DayOfWeek, DayOfMonth, DeliverEmail, IsActive, NextRunAt)
        OUTPUT inserted.Id
        VALUES (@TenantId, @CompanyId, @OwnerUserId, @ReportId, @ScheduleName, @Format, @TemplateId, @ParametersJson, @Frequency, @TimeOfDay,
            @DayOfWeek, @DayOfMonth, @DeliverEmail, @IsActive, @NextRunAt)
        """, s);

    public async Task<bool> UpdateScheduleAsync(long id, ScheduleWrite s, string rowVersion)
    {
        byte[] rv;
        try { rv = Convert.FromBase64String(rowVersion); }
        catch (FormatException) { throw ValidationException.For("rowVersion", "Phiên bản dữ liệu không hợp lệ."); }
        return await ExecAsync("""
            UPDATE rpt.ReportSchedule SET ReportId = @ReportId, ScheduleName = @ScheduleName, Format = @Format, TemplateId = @TemplateId,
                   ParametersJson = @ParametersJson, Frequency = @Frequency, TimeOfDay = @TimeOfDay, DayOfWeek = @DayOfWeek, DayOfMonth = @DayOfMonth,
                   DeliverEmail = @DeliverEmail, IsActive = @IsActive, NextRunAt = @NextRunAt, UpdatedAt = SYSUTCDATETIME()
            WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rv
            """, new { id, rv, s.ReportId, s.ScheduleName, s.Format, s.TemplateId, s.ParametersJson, s.Frequency, s.TimeOfDay, s.DayOfWeek, s.DayOfMonth,
            s.DeliverEmail, s.IsActive, s.NextRunAt }) == 1;
    }

    public Task DeleteScheduleAsync(long id) => ExecAsync(
        "UPDATE rpt.ReportSchedule SET IsDeleted = 1, IsActive = 0, NextRunAt = NULL, UpdatedAt = SYSUTCDATETIME() WHERE Id = @id", new { id });

    public Task SetRecipientsAsync(long scheduleId, IReadOnlyList<long> userIds) => ExecAsync("""
        DELETE rpt.ScheduleRecipient WHERE ScheduleId = @scheduleId AND UserId NOT IN (SELECT value FROM OPENJSON(@ids) WITH (value bigint '$'));
        INSERT rpt.ScheduleRecipient (ScheduleId, UserId)
        SELECT @scheduleId, x.value FROM OPENJSON(@ids) WITH (value bigint '$') x
        WHERE NOT EXISTS (SELECT 1 FROM rpt.ScheduleRecipient r WHERE r.ScheduleId = @scheduleId AND r.UserId = x.value);
        """, new { scheduleId, ids = System.Text.Json.JsonSerializer.Serialize(userIds) });

    public async Task<IReadOnlyList<(long ScheduleId, ScheduleRecipientDto Recipient)>> RecipientsAsync(IReadOnlyList<long> scheduleIds)
    {
        if (scheduleIds.Count == 0) return [];
        var rows = await QueryAsync<(long ScheduleId, long UserId, string FullName, string? Email)>("""
            SELECT r.ScheduleId, u.Id, u.FullName, u.Email FROM rpt.ScheduleRecipient r JOIN core.AppUser u ON u.Id = r.UserId
            WHERE r.ScheduleId IN @scheduleIds ORDER BY u.FullName, u.Id
            """, new { scheduleIds });
        return rows.Select(r => (r.ScheduleId, new ScheduleRecipientDto(r.UserId, r.FullName, r.Email))).ToList();
    }

    public async Task<IReadOnlyList<DueSchedule>> DueSchedulesAsync(DateTime nowUtc, int take) => (await QueryAsync<DueSchedule>("""
        SELECT TOP (@take) Id, TenantId, CompanyId, OwnerUserId, NextRunAt, Frequency, TimeOfDay, DayOfWeek, DayOfMonth
        FROM rpt.ReportSchedule WHERE IsActive = 1 AND IsDeleted = 0 AND NextRunAt IS NOT NULL AND NextRunAt <= @nowUtc ORDER BY NextRunAt, Id
        """, new { nowUtc, take })).ToList();

    public async Task<bool> AdvanceScheduleAsync(long id, DateTime expected, DateTime? next, DateTime nowUtc) => await ExecAsync("""
        UPDATE rpt.ReportSchedule SET NextRunAt = @next, LastRunAt = @nowUtc WHERE Id = @id AND NextRunAt = @expected AND IsActive = 1 AND IsDeleted = 0
        """, new { id, expected, next, nowUtc }) == 1;

    public Task DeactivateScheduleAsync(long id, string lastStatus) => ExecAsync(
        "UPDATE rpt.ReportSchedule SET IsActive = 0, NextRunAt = NULL, LastStatus = @lastStatus, UpdatedAt = SYSUTCDATETIME() WHERE Id = @id",
        new { id, lastStatus });

    public Task<bool> HasOpenRunAsync(long scheduleId) => ScalarAsync<bool>(
        "SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM rpt.ScheduleRun WHERE ScheduleId = @scheduleId AND Status = N'RUNNING') THEN 1 ELSE 0 END AS bit)",
        new { scheduleId });

    public Task<long> StartRunAsync(long tenantId, long companyId, long scheduleId, long reportId, string format, long? templateId, string? parametersJson,
        bool deliverEmail, string triggerKind) => ScalarAsync<long>("""
        SET XACT_ABORT ON;
        BEGIN TRANSACTION;
        DECLARE @run TABLE (Id bigint);
        INSERT rpt.ScheduleRun (TenantId, ScheduleId, TriggerKind, Status) OUTPUT inserted.Id INTO @run VALUES (@tenantId, @scheduleId, @triggerKind, N'RUNNING');
        DECLARE @runId bigint = (SELECT Id FROM @run);
        INSERT rpt.ExportJob (TenantId, CompanyId, UserId, ReportId, ScheduleId, ScheduleRunId, Format, TemplateId, ParametersJson, DeliverEmail, Status)
        SELECT @tenantId, @companyId, r.UserId, @reportId, @scheduleId, @runId, @format, @templateId, @parametersJson, @deliverEmail, N'QUEUED'
        FROM rpt.ScheduleRecipient r WHERE r.ScheduleId = @scheduleId;
        COMMIT TRANSACTION;
        SELECT @runId;
        """, new { tenantId, companyId, scheduleId, reportId, format, templateId, parametersJson, deliverEmail, triggerKind });

    public async Task<IReadOnlyList<(long RunId, long TenantId, long ScheduleId)>> FinishedOpenRunsAsync(int take) =>
        (await QueryAsync<(long, long, long)>("""
        SELECT TOP (@take) r.Id, r.TenantId, r.ScheduleId FROM rpt.ScheduleRun r
        WHERE r.Status = N'RUNNING' AND NOT EXISTS (SELECT 1 FROM rpt.ExportJob j WHERE j.ScheduleRunId = r.Id AND j.Status IN (N'QUEUED', N'RUNNING'))
        ORDER BY r.Id
        """, new { take })).ToList();

    public async Task<IReadOnlyList<RunJobRow>> RunJobsAsync(IReadOnlyList<long> runIds) =>
        runIds.Count == 0 ? [] : (await QueryAsync<RunJobRow>("""
        SELECT j.Id AS JobId, j.ScheduleRunId AS RunId, j.UserId, u.FullName, j.Status, j.Message, j.DeniedSections
        FROM rpt.ExportJob j JOIN core.AppUser u ON u.Id = j.UserId WHERE j.ScheduleRunId IN @runIds ORDER BY u.FullName, j.Id
        """, new { runIds })).ToList();

    public Task FinalizeRunAsync(long runId, long scheduleId, string status, int delivered, int denied, int failed) => ExecAsync("""
        UPDATE rpt.ScheduleRun SET Status = @status, Delivered = @delivered, Denied = @denied, Failed = @failed, FinishedAt = SYSUTCDATETIME()
        WHERE Id = @runId AND Status = N'RUNNING';
        UPDATE rpt.ReportSchedule SET LastStatus = @status WHERE Id = @scheduleId;
        """, new { runId, scheduleId, status, delivered, denied, failed });

    public async Task<IReadOnlyList<ScheduleRunRow>> RunsAsync(long scheduleId, int take) => (await QueryAsync<ScheduleRunRow>("""
        SELECT TOP (@take) Id, ScheduleId, TriggerKind, Status, Delivered, Denied, Failed, StartedAt, FinishedAt
        FROM rpt.ScheduleRun WHERE ScheduleId = @scheduleId ORDER BY StartedAt DESC, Id DESC
        """, new { scheduleId, take })).ToList();
}
