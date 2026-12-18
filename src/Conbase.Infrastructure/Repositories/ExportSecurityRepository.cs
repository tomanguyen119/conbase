using Conbase.Application.Abstractions;
using Conbase.Application.Security;
using Conbase.Infrastructure.Data;
using Conbase.Shared;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Export control / DLP data (V091). Every query is bound to one tenant; system-level rows (TenantId NULL) are read together with the tenant's.</summary>
public sealed class ExportSecurityRepository(IDbSession db, DatabaseOptions options) : RepositoryBase(db), IExportSecurityRepository
{
    private async Task<IReadOnlyList<T>> Q<T>(string sql, object? p = null) => (await QueryAsync<T>(sql, p)).AsList();

    // ---- classification rules ----------------------------------------------------------------------------------------------------------

    private static string RuleSelect => $"""
        SELECT r.Id, r.TenantId, r.Module, r.DocumentType, r.Classification, r.Note, r.IsActive, r.VersionNo, r.CreatedAt, r.UpdatedAt,
               u.FullName AS UpdatedByName, {RowVersionB64("r.RowVersion")} AS RowVersion
        FROM sec.DocumentClassificationRule r
        LEFT JOIN core.AppUser u ON u.Id = ISNULL(r.UpdatedBy, r.CreatedBy)
        """;

    public Task<IReadOnlyList<ClassificationRuleDto>> ClassificationRulesAsync(long tenantId, bool activeOnly) => Q<ClassificationRuleDto>($"""
        {RuleSelect}
        WHERE (r.TenantId = @tenantId OR r.TenantId IS NULL) AND r.IsDeleted = 0 AND (@activeOnly = 0 OR r.IsActive = 1)
        ORDER BY CASE WHEN r.TenantId IS NULL THEN 1 ELSE 0 END, r.Module, r.DocumentType
        """, new { tenantId, activeOnly });

    public Task<ClassificationRuleDto?> ClassificationRuleAsync(long tenantId, long id) => FirstAsync<ClassificationRuleDto>($"""
        {RuleSelect} WHERE r.Id = @id AND (r.TenantId = @tenantId OR r.TenantId IS NULL) AND r.IsDeleted = 0
        """, new { tenantId, id });

    public async Task<bool> ClassificationRuleExistsAsync(long tenantId, string module, string? documentType, long exceptId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM sec.DocumentClassificationRule
            WHERE TenantId = @tenantId AND Module = @module AND ISNULL(DocumentType, N'') = ISNULL(@documentType, N'') AND IsDeleted = 0 AND Id <> @exceptId
            """, new { tenantId, module, documentType, exceptId }) > 0;

    public Task<long> InsertClassificationRuleAsync(long tenantId, ClassificationRuleInput i, long userId) => ScalarAsync<long>("""
        INSERT sec.DocumentClassificationRule (TenantId, Module, DocumentType, Classification, Note, IsActive, CreatedBy) OUTPUT inserted.Id
        VALUES (@tenantId, @Module, @DocumentType, @Classification, @Note, @IsActive, @userId)
        """, new { tenantId, userId, i.Module, i.DocumentType, i.Classification, i.Note, i.IsActive });

    public async Task<bool> UpdateClassificationRuleAsync(long tenantId, long id, ClassificationRuleInput i, byte[]? rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE sec.DocumentClassificationRule
            SET Module = @Module, DocumentType = @DocumentType, Classification = @Classification, Note = @Note, IsActive = @IsActive,
                VersionNo = VersionNo + 1, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND TenantId = @tenantId AND IsDeleted = 0 AND (@rowVersion IS NULL OR RowVersion = @rowVersion)
            """, new { tenantId, id, userId, rowVersion, i.Module, i.DocumentType, i.Classification, i.Note, i.IsActive }) == 1;

    public async Task<bool> DeleteClassificationRuleAsync(long tenantId, long id, byte[]? rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE sec.DocumentClassificationRule SET IsDeleted = 1, IsActive = 0, VersionNo = VersionNo + 1, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND TenantId = @tenantId AND IsDeleted = 0 AND (@rowVersion IS NULL OR RowVersion = @rowVersion)
            """, new { tenantId, id, userId, rowVersion }) == 1;

    // ---- export policies -----------------------------------------------------------------------------------------------------------------

    private static string PolicySelect => $"""
        SELECT p.Id, p.TenantId, p.PolicyName, p.PolicyAction, p.RoleId, ro.RoleName, p.Module, p.DocumentType, p.Classification, p.ExportFormat, p.Purpose,
               p.LimitValue, p.Note, p.IsActive, p.VersionNo, p.CreatedAt, p.UpdatedAt, u.FullName AS UpdatedByName, {RowVersionB64("p.RowVersion")} AS RowVersion
        FROM sec.ExportPolicy p
        LEFT JOIN core.Role ro ON ro.Id = p.RoleId
        LEFT JOIN core.AppUser u ON u.Id = ISNULL(p.UpdatedBy, p.CreatedBy)
        """;

    public Task<IReadOnlyList<ExportPolicyDto>> PoliciesAsync(long tenantId, bool activeOnly) => Q<ExportPolicyDto>($"""
        {PolicySelect}
        WHERE (p.TenantId = @tenantId OR p.TenantId IS NULL) AND p.IsDeleted = 0 AND (@activeOnly = 0 OR p.IsActive = 1)
        ORDER BY CASE WHEN p.TenantId IS NULL THEN 1 ELSE 0 END, p.PolicyName, p.Id
        """, new { tenantId, activeOnly });

    public Task<ExportPolicyDto?> PolicyAsync(long tenantId, long id) => FirstAsync<ExportPolicyDto>($"""
        {PolicySelect} WHERE p.Id = @id AND (p.TenantId = @tenantId OR p.TenantId IS NULL) AND p.IsDeleted = 0
        """, new { tenantId, id });

    public Task<long> InsertPolicyAsync(long tenantId, ExportPolicyInput i, long userId) => ScalarAsync<long>("""
        INSERT sec.ExportPolicy (TenantId, PolicyName, PolicyAction, RoleId, Module, DocumentType, Classification, ExportFormat, Purpose, LimitValue, Note,
                                 IsActive, CreatedBy) OUTPUT inserted.Id
        VALUES (@tenantId, @PolicyName, @PolicyAction, @RoleId, @Module, @DocumentType, @Classification, @ExportFormat, @Purpose, @LimitValue, @Note,
                @IsActive, @userId)
        """, new
    {
        tenantId, userId, i.PolicyName, i.PolicyAction, i.RoleId, i.Module, i.DocumentType, i.Classification, i.ExportFormat, i.Purpose, i.LimitValue,
        i.Note, i.IsActive,
    });

    public async Task<bool> UpdatePolicyAsync(long tenantId, long id, ExportPolicyInput i, byte[]? rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE sec.ExportPolicy
            SET PolicyName = @PolicyName, PolicyAction = @PolicyAction, RoleId = @RoleId, Module = @Module, DocumentType = @DocumentType,
                Classification = @Classification, ExportFormat = @ExportFormat, Purpose = @Purpose, LimitValue = @LimitValue, Note = @Note,
                IsActive = @IsActive, VersionNo = VersionNo + 1, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND TenantId = @tenantId AND IsDeleted = 0 AND (@rowVersion IS NULL OR RowVersion = @rowVersion)
            """, new
        {
            tenantId, id, userId, rowVersion, i.PolicyName, i.PolicyAction, i.RoleId, i.Module, i.DocumentType, i.Classification, i.ExportFormat,
            i.Purpose, i.LimitValue, i.Note, i.IsActive,
        }) == 1;

    public async Task<bool> DeletePolicyAsync(long tenantId, long id, byte[]? rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE sec.ExportPolicy SET IsDeleted = 1, IsActive = 0, VersionNo = VersionNo + 1, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND TenantId = @tenantId AND IsDeleted = 0 AND (@rowVersion IS NULL OR RowVersion = @rowVersion)
            """, new { tenantId, id, userId, rowVersion }) == 1;

    public async Task<bool> RoleExistsAsync(long tenantId, long roleId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.Role WHERE Id = @roleId AND TenantId = @tenantId AND IsDeleted = 0", new { tenantId, roleId }) > 0;

    public async Task<IReadOnlyList<ExportRoleOption>> RolesAsync(long tenantId) =>
        (await QueryAsync<ExportRoleOption>("SELECT Id, RoleCode, RoleName FROM core.Role WHERE TenantId = @tenantId AND IsDeleted = 0 ORDER BY RoleName", new { tenantId })).AsList();

    public Task InsertChangeAsync(long tenantId, string entityType, long entityId, int versionNo, string changeType, string snapshotJson, long? userId) =>
        ExecAsync("""
            INSERT sec.ExportPolicyChange (TenantId, EntityType, EntityId, VersionNo, ChangeType, SnapshotJson, ChangedBy)
            VALUES (@tenantId, @entityType, @entityId, @versionNo, @changeType, @snapshotJson, @userId)
            """, new { tenantId, entityType, entityId, versionNo, changeType, snapshotJson, userId });

    public Task<IReadOnlyList<PolicyChangeDto>> ChangesAsync(long tenantId, string entityType, long entityId) => Q<PolicyChangeDto>("""
        SELECT c.Id, c.VersionNo, c.ChangeType, c.SnapshotJson, u.FullName AS ChangedByName, c.ChangedAt
        FROM sec.ExportPolicyChange c LEFT JOIN core.AppUser u ON u.Id = c.ChangedBy
        WHERE c.TenantId = @tenantId AND c.EntityType = @entityType AND c.EntityId = @entityId
        ORDER BY c.VersionNo DESC, c.Id DESC
        """, new { tenantId, entityType, entityId });

    // ---- identity facts ------------------------------------------------------------------------------------------------------------------

    public Task<IReadOnlyList<long>> RoleIdsOfUserAsync(long tenantId, long userId, DateOnly today) => Q<long>("""
        SELECT DISTINCT a.RoleId
        FROM core.RoleAssignment a
        JOIN core.Role r ON r.Id = a.RoleId AND r.TenantId = @tenantId AND r.IsDeleted = 0
        WHERE a.TenantId = @tenantId AND a.IsDeleted = 0
          AND (a.ValidFrom IS NULL OR a.ValidFrom <= @today) AND (a.ValidTo IS NULL OR a.ValidTo >= @today)
          AND (a.UserId = @userId OR a.GroupId IN (SELECT gm.GroupId FROM core.UserGroupMember gm WHERE gm.UserId = @userId))
        """, new { tenantId, userId, today = today.ToDateTime(TimeOnly.MinValue) });

    public Task<SessionStepUp?> SessionAsync(Guid sessionId) => FirstAsync<SessionStepUp>("""
        SELECT TenantId, UserId, RevokedAt, CreatedAt, StepUpUntil, StepUpMethod, AuthMethod, MfaMethod FROM sec.UserSession WHERE SessionId = @sessionId
        """, new { sessionId });

    public Task<ActiveUser?> ActiveUserAsync(long tenantId, long userId, long companyId) => FirstAsync<ActiveUser>("""
        SELECT u.Id, u.TenantId, u.IsTenantAdmin,
               CAST(CASE WHEN u.DefaultCompanyId = @companyId
                          OR EXISTS (SELECT 1 FROM core.UserCompany uc WHERE uc.UserId = u.Id AND uc.CompanyId = @companyId) THEN 1 ELSE 0 END AS bit) AS InCompany
        FROM core.AppUser u
        WHERE u.Id = @userId AND u.TenantId = @tenantId AND u.IsDeleted = 0 AND u.Status = N'ACTIVE' AND u.IsLocked = 0 AND u.UserType <> N'SYSTEM'
        """, new { tenantId, userId, companyId });

    // ---- approval requests ---------------------------------------------------------------------------------------------------------------

    private const string ApprovalHeadSelect = """
        SELECT Id, TenantId, CompanyId, RequestNo, RequestedBy, Fingerprint, Module, DocumentType, ExportFormat, Purpose, Classification, FileName, DocumentCode,
               ProjectId, Status, WorkflowInstanceId, ExpiresAt, UsedAt
        FROM sec.ExportApprovalRequest
        """;

    public Task<long?> ClaimApprovalGrantAsync(long tenantId, long userId, string fingerprint, DateTime now) => ScalarAsync<long?>("""
        UPDATE TOP (1) sec.ExportApprovalRequest WITH (UPDLOCK, READPAST)
        SET UsedAt = @now, UpdatedAt = sysutcdatetime()
        OUTPUT inserted.Id
        WHERE TenantId = @tenantId AND RequestedBy = @userId AND Fingerprint = @fingerprint AND Status = N'APPROVED' AND UsedAt IS NULL AND ExpiresAt > @now
        """, new { tenantId, userId, fingerprint, now });

    public Task ReleaseApprovalGrantAsync(long id) =>
        ExecAsync("UPDATE sec.ExportApprovalRequest SET UsedAt = NULL, UpdatedAt = sysutcdatetime() WHERE Id = @id AND UsedAuditId IS NULL", new { id });

    public Task LinkApprovalGrantAuditAsync(long id, long auditId) =>
        ExecAsync("UPDATE sec.ExportApprovalRequest SET UsedAuditId = @auditId, UpdatedAt = sysutcdatetime() WHERE Id = @id", new { id, auditId });

    public Task<ExportApprovalHead?> PendingApprovalAsync(long tenantId, long userId, string fingerprint) => FirstAsync<ExportApprovalHead>($"""
        {ApprovalHeadSelect}
        WHERE TenantId = @tenantId AND RequestedBy = @userId AND Fingerprint = @fingerprint AND Status = N'PENDING'
        ORDER BY Id DESC
        """, new { tenantId, userId, fingerprint });

    public Task<long> InsertApprovalAsync(NewExportApproval a) => ScalarAsync<long>("""
        INSERT sec.ExportApprovalRequest (TenantId, CompanyId, RequestNo, RequestedBy, Fingerprint, Module, DocumentType, ExportFormat, Purpose, Classification,
                                          FileName, DocumentCode, EntityName, EntityId, ProjectId, RowCountHint)
        OUTPUT inserted.Id
        VALUES (@TenantId, @CompanyId, @RequestNo, @RequestedBy, @Fingerprint, @Module, @DocumentType, @Format, @Purpose, @Classification,
                LEFT(@FileName, 260), LEFT(@DocumentCode, 100), LEFT(@EntityName, 100), @EntityId, @ProjectId, @RowCount)
        """, new
    {
        a.TenantId, a.CompanyId, a.RequestNo, a.RequestedBy, a.Fingerprint, a.Request.Module, a.Request.DocumentType, a.Request.Format, a.Request.Purpose,
        a.Classification, a.Request.FileName, a.Request.DocumentCode, a.Request.EntityName, a.Request.EntityId, a.Request.ProjectId, a.Request.RowCount,
    });

    public Task SetApprovalWorkflowAsync(long id, long instanceId) =>
        ExecAsync("UPDATE sec.ExportApprovalRequest SET WorkflowInstanceId = @instanceId, UpdatedAt = sysutcdatetime() WHERE Id = @id", new { id, instanceId });

    public Task<ExportApprovalHead?> ApprovalAsync(long tenantId, long id, bool forUpdate = false) => FirstAsync<ExportApprovalHead>(
        forUpdate
            ? """
              SELECT Id, TenantId, CompanyId, RequestNo, RequestedBy, Fingerprint, Module, DocumentType, ExportFormat, Purpose, Classification, FileName,
                     DocumentCode, ProjectId, Status, WorkflowInstanceId, ExpiresAt, UsedAt
              FROM sec.ExportApprovalRequest WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND TenantId = @tenantId
              """
            : $"{ApprovalHeadSelect} WHERE Id = @id AND TenantId = @tenantId", new { tenantId, id });

    public async Task<bool> SetApprovalStatusAsync(long id, string from, string to, DateTime decidedAt, DateTime? expiresAt) =>
        await ExecAsync("""
            UPDATE sec.ExportApprovalRequest SET Status = @to, DecidedAt = @decidedAt, ExpiresAt = @expiresAt, UpdatedAt = sysutcdatetime()
            WHERE Id = @id AND Status = @from
            """, new { id, from, to, decidedAt, expiresAt }) == 1;

    public async Task<PagedResult<ExportApprovalRow>> ApprovalsAsync(long tenantId, long? requestedBy, ListQuery q)
    {
        var p = new { tenantId, requestedBy, search = Like(q.Search), status = q.Status, q.Offset, q.PageSize };
        const string where = """
            WHERE a.TenantId = @tenantId AND (@requestedBy IS NULL OR a.RequestedBy = @requestedBy) AND (@status IS NULL OR a.Status = @status)
              AND (@search IS NULL OR a.RequestNo LIKE @search OR a.FileName LIKE @search OR a.Module LIKE @search OR a.DocumentType LIKE @search
                   OR a.DocumentCode LIKE @search)
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM sec.ExportApprovalRequest a {where}", p);
        var items = await Q<ExportApprovalRow>($"""
            SELECT a.Id, a.RequestNo, a.RequestedBy, u.FullName AS RequestedByName, a.Module, a.DocumentType, a.ExportFormat, a.Purpose, a.Classification,
                   a.FileName, a.DocumentCode, a.Status, a.WorkflowInstanceId, a.CreatedAt, a.DecidedAt, a.ExpiresAt, a.UsedAt
            FROM sec.ExportApprovalRequest a LEFT JOIN core.AppUser u ON u.Id = a.RequestedBy
            {where}
            ORDER BY a.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<ExportApprovalRow>(items, q.Page, q.PageSize, total);
    }

    // ---- export audit log ----------------------------------------------------------------------------------------------------------------

    private const string InsertAuditSql = """
        INSERT sec.ExportAuditLog (TenantId, CompanyId, UserId, ActorType, ActorDetail, Module, DocumentType, ExportFormat, Purpose, Classification, FileName,
            DocumentCode, EntityName, EntityId, ProjectId, Result, ReasonCode, ExportPolicyId, ExportPolicyVersion, WatermarkPolicyId, WatermarkPolicyVersion,
            WatermarkTemplateId, Watermarked, RowCountValue, FileSize, FileSha256, ApprovalRequestId, Notes, IpAddress, UserAgent, DeviceName, SessionId,
            CorrelationId)
        OUTPUT inserted.Id
        SELECT @TenantId, @CompanyId, @UserId, @ActorType, @ActorDetail, @Module, @DocumentType, @ExportFormat, @Purpose, @Classification, @FileName,
            @DocumentCode, @EntityName, @EntityId, @ProjectId, @Result, @ReasonCode, @ExportPolicyId, @ExportPolicyVersion, @WatermarkPolicyId,
            @WatermarkPolicyVersion, @WatermarkTemplateId, @Watermarked, @RowCount, @FileSize, @FileSha256, @ApprovalRequestId, @Notes, @IpAddress,
            s.UserAgent, d.DeviceName, @SessionId, @CorrelationId
        FROM (SELECT 1 AS One) x
        LEFT JOIN sec.UserSession s ON s.SessionId = @SessionId AND s.TenantId = @TenantId
        LEFT JOIN sec.UserDevice d ON d.Id = s.DeviceId
        """;

    public async Task<long> InsertAuditAsync(ExportAuditEntry e)
    {
        if (Db.Transaction is null) return await ScalarAsync<long>(InsertAuditSql, e);
        // inside a caller's transaction: write on an own connection so the row survives that transaction's rollback
        await using var conn = new SqlConnection(options.ConnectionString);
        await conn.OpenAsync();
        return await conn.ExecuteScalarAsync<long>(InsertAuditSql, e);
    }

    // search also matches CorrelationId = the X-Export-Audit-Ref header of a file response (a streamed file's row is written after its last byte)
    private static string AuditWhere => """
        WHERE l.TenantId = @tenantId
          AND (@from IS NULL OR l.CreatedAt >= @from) AND (@to IS NULL OR l.CreatedAt < @to)
          AND (@userId IS NULL OR l.UserId = @userId) AND (@module IS NULL OR l.Module = @module) AND (@documentType IS NULL OR l.DocumentType = @documentType)
          AND (@format IS NULL OR l.ExportFormat = @format) AND (@classification IS NULL OR l.Classification = @classification)
          AND (@result IS NULL OR l.Result = @result) AND (@purpose IS NULL OR l.Purpose = @purpose)
          AND (@search IS NULL OR l.FileName LIKE @search OR l.DocumentCode LIKE @search OR l.Module LIKE @search OR l.DocumentType LIKE @search
               OR u.FullName LIKE @search OR u.UserName LIKE @search OR l.IpAddress LIKE @search
               OR l.CorrelationId LIKE @search)
        """;

    // business dates are Vietnam time (UTC+7, no daylight saving): a day filter covers that local day
    private static object AuditParams(long tenantId, ExportAuditQuery q, int? max = null) => new
    {
        tenantId,
        from = q.From?.ToDateTime(TimeOnly.MinValue).AddHours(-7),
        to = q.To?.AddDays(1).ToDateTime(TimeOnly.MinValue).AddHours(-7),
        q.UserId, module = Blank(q.Module), documentType = Blank(q.DocumentType), format = Blank(q.Format), classification = Blank(q.Classification),
        result = Blank(q.Result), purpose = Blank(q.Purpose), search = Like(q.Search), q.Offset, q.PageSize, max = max ?? 0,
    };

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().ToUpperInvariant();

    private const string AuditColumns = """
        l.Id, l.CreatedAt, l.UserId, u.UserName, u.FullName, l.ActorType, l.ActorDetail, l.Module, l.DocumentType, l.ExportFormat, l.Purpose, l.Classification,
        l.FileName, l.DocumentCode, l.EntityName, l.EntityId, l.ProjectId, l.Result, l.ReasonCode, l.ExportPolicyId, l.ExportPolicyVersion, l.WatermarkPolicyId,
        l.WatermarkPolicyVersion, l.Watermarked, l.RowCountValue, l.FileSize, l.FileSha256, l.ApprovalRequestId, l.Notes, l.IpAddress, l.UserAgent, l.DeviceName
        """;

    public async Task<PagedResult<ExportAuditRow>> AuditAsync(long tenantId, ExportAuditQuery q)
    {
        var p = AuditParams(tenantId, q);
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM sec.ExportAuditLog l LEFT JOIN core.AppUser u ON u.Id = l.UserId {AuditWhere}", p);
        var items = await Q<ExportAuditRow>($"""
            SELECT {AuditColumns}
            FROM sec.ExportAuditLog l LEFT JOIN core.AppUser u ON u.Id = l.UserId
            {AuditWhere}
            ORDER BY l.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<ExportAuditRow>(items, q.Page, q.PageSize, total);
    }

    public Task<IReadOnlyList<ExportAuditRow>> AuditForExportAsync(long tenantId, ExportAuditQuery q, int max) => Q<ExportAuditRow>($"""
        SELECT TOP (@max) {AuditColumns}
        FROM sec.ExportAuditLog l LEFT JOIN core.AppUser u ON u.Id = l.UserId
        {AuditWhere}
        ORDER BY l.Id DESC
        """, AuditParams(tenantId, q, max));

    private sealed record Totals(int Total, int Success, int Denied, int Failed, int PendingApproval, int Watermarked, long TotalBytes);

    public async Task<ExportAuditStats> AuditStatsAsync(long tenantId, ExportAuditQuery q)
    {
        var p = AuditParams(tenantId, q);
        var from = $"FROM sec.ExportAuditLog l LEFT JOIN core.AppUser u ON u.Id = l.UserId {AuditWhere}";
        using var grid = await MultiAsync($"""
            SELECT COUNT(*) AS Total, ISNULL(SUM(CASE WHEN l.Result = N'SUCCESS' THEN 1 ELSE 0 END), 0) AS Success,
                   ISNULL(SUM(CASE WHEN l.Result = N'DENIED' THEN 1 ELSE 0 END), 0) AS Denied, ISNULL(SUM(CASE WHEN l.Result = N'FAILED' THEN 1 ELSE 0 END), 0) AS Failed,
                   ISNULL(SUM(CASE WHEN l.Result = N'PENDING_APPROVAL' THEN 1 ELSE 0 END), 0) AS PendingApproval,
                   ISNULL(SUM(CASE WHEN l.Watermarked = 1 THEN 1 ELSE 0 END), 0) AS Watermarked,
                   CAST(ISNULL(SUM(CASE WHEN l.Result = N'SUCCESS' THEN l.FileSize ELSE 0 END), 0) AS bigint) AS TotalBytes
            {from};
            SELECT TOP (10) l.Module AS [Key], COUNT(*) AS [Count] {from} GROUP BY l.Module ORDER BY COUNT(*) DESC, l.Module;
            SELECT l.ExportFormat AS [Key], COUNT(*) AS [Count] {from} GROUP BY l.ExportFormat ORDER BY COUNT(*) DESC, l.ExportFormat;
            SELECT l.Classification AS [Key], COUNT(*) AS [Count] {from} GROUP BY l.Classification ORDER BY COUNT(*) DESC, l.Classification;
            SELECT TOP (10) ISNULL(u.FullName, N'Hệ thống') AS [Key], COUNT(*) AS [Count] {from} GROUP BY u.FullName ORDER BY COUNT(*) DESC, u.FullName;
            SELECT TOP (60) CONVERT(char(10), CAST(DATEADD(HOUR, 7, l.CreatedAt) AS date), 23) AS [Key], COUNT(*) AS [Count] {from}
            GROUP BY CAST(DATEADD(HOUR, 7, l.CreatedAt) AS date) ORDER BY CAST(DATEADD(HOUR, 7, l.CreatedAt) AS date) DESC;
            """, p);
        var t = await grid.ReadFirstAsync<Totals>();
        var byModule = (await grid.ReadAsync<ExportStatBucket>()).AsList();
        var byFormat = (await grid.ReadAsync<ExportStatBucket>()).AsList();
        var byClass = (await grid.ReadAsync<ExportStatBucket>()).AsList();
        var users = (await grid.ReadAsync<ExportStatBucket>()).AsList();
        var days = (await grid.ReadAsync<ExportStatBucket>()).AsList();
        days.Reverse();
        return new ExportAuditStats(t.Total, t.Success, t.Denied, t.Failed, t.PendingApproval, t.Watermarked, t.TotalBytes, byModule, byFormat, byClass, users, days);
    }

    public async Task<IReadOnlyList<(string Module, string DocumentType)>> KnownDocumentTypesAsync(long tenantId) =>
        (await QueryAsync<(string, string)>("""
            SELECT Module, DocumentType FROM sec.ExportAuditLog WHERE TenantId = @tenantId GROUP BY Module, DocumentType
            UNION SELECT Module, DocumentType FROM sec.DocumentClassificationRule WHERE (TenantId = @tenantId OR TenantId IS NULL) AND IsDeleted = 0 AND DocumentType IS NOT NULL
            UNION SELECT Module, DocumentType FROM sec.ExportPolicy WHERE (TenantId = @tenantId OR TenantId IS NULL) AND IsDeleted = 0 AND Module IS NOT NULL AND DocumentType IS NOT NULL
            """, new { tenantId })).AsList();
}
