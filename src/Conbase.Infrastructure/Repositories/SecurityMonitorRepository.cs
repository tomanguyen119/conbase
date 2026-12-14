using Conbase.Application.Abstractions;
using Conbase.Application.Identity;
using Conbase.Infrastructure.Data;
using Conbase.Shared;
using Dapper;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Security monitoring queries. Every statement is filtered by the tenant taken from the signed-in identity.</summary>
public sealed class SecurityMonitorRepository(IDbSession db) : RepositoryBase(db), ISecurityMonitorRepository
{
    private const string ActiveInternalUser = "u.IsDeleted = 0 AND u.IsLocked = 0 AND u.Status = N'ACTIVE' AND u.UserType = N'INTERNAL'";

    // ================================================================ detection

    public async Task<IpFailureStats> IpFailuresAsync(long tenantId, string ip, DateTime since) =>
        (await FirstAsync<IpFailureStats>("""
            SELECT COUNT(*) AS Failures, COUNT(DISTINCT UPPER(UserName)) AS Accounts
            FROM core.LoginLog WHERE TenantId = @tenantId AND IpAddress = @ip AND IsSuccess = 0 AND CreatedAt >= @since
            """, new { tenantId, ip, since }))!;

    public async Task<IReadOnlyList<string?>> FailureIpsForUserAsync(long userId, DateTime since) =>
        (await QueryAsync<string?>("""
            SELECT TOP (200) IpAddress FROM core.LoginLog
            WHERE UserId = @userId AND IsSuccess = 0 AND CreatedAt >= @since
              -- only failures after the previous successful sign-in count
              AND Id > ISNULL((SELECT MAX(s.Id) FROM core.LoginLog s WHERE s.UserId = @userId AND s.IsSuccess = 1 AND s.Id < (
                    SELECT MAX(l.Id) FROM core.LoginLog l WHERE l.UserId = @userId AND l.IsSuccess = 1)), 0)
              AND FailureReason NOT IN (N'ACCOUNT_DISABLED')
            """, new { userId, since })).ToList();

    public async Task<IReadOnlyList<string>> EarlierSuccessIpsAsync(long userId, DateTime since, int limit) =>
        (await QueryAsync<string>("""
            SELECT IpAddress FROM core.LoginLog
            WHERE UserId = @userId AND IsSuccess = 1 AND CreatedAt >= @since AND IpAddress IS NOT NULL
            ORDER BY Id DESC OFFSET 1 ROWS FETCH NEXT @limit ROWS ONLY
            """, new { userId, since, limit })).ToList();

    public Task<int> CountUserEventsAsync(long userId, string eventType, DateTime since) =>
        ScalarAsync<int>("SELECT COUNT(*) FROM sec.SecurityEvent WHERE UserId = @userId AND EventType = @eventType AND CreatedAt >= @since",
            new { userId, eventType, since });

    public Task QueueEmailAsync(long tenantId, string recipient, string subject, string body) =>
        ExecAsync("INSERT core.OutboxMessage(TenantId, Channel, Recipient, Subject, Body) VALUES (@tenantId, N'EMAIL', @recipient, @subject, @body)",
            new { tenantId, recipient, subject, body });

    public async Task<IReadOnlyList<ResponderOption>> RespondersAsync(long tenantId, string permission) =>
        (await QueryAsync<ResponderOption>($"""
            SELECT u.Id, u.UserName, u.FullName FROM core.AppUser u
            WHERE u.TenantId = @tenantId AND {ActiveInternalUser} AND (u.IsTenantAdmin = 1 OR EXISTS (
                SELECT 1 FROM core.RoleAssignment a
                JOIN core.RolePermission rp ON rp.RoleId = a.RoleId JOIN core.Permission p ON p.Id = rp.PermissionId
                WHERE a.TenantId = @tenantId AND a.IsDeleted = 0 AND p.PermissionCode = @permission
                  AND (a.ValidFrom IS NULL OR a.ValidFrom <= CAST(SYSUTCDATETIME() AS date)) AND (a.ValidTo IS NULL OR a.ValidTo >= CAST(SYSUTCDATETIME() AS date))
                  AND (a.UserId = u.Id OR a.GroupId IN (SELECT gm.GroupId FROM core.UserGroupMember gm WHERE gm.UserId = u.Id))))
            ORDER BY u.FullName
            """, new { tenantId, permission })).ToList();

    // ================================================================ dashboard

    public async Task<MonitorSummary> SummaryAsync(long tenantId, DateTime since, int days, DateTime now)
    {
        using var grid = await MultiAsync("""
            SELECT
                ISNULL(SUM(CASE WHEN IsSuccess = 1 THEN 1 ELSE 0 END), 0) AS SignInSuccess,
                ISNULL(SUM(CASE WHEN IsSuccess = 0 THEN 1 ELSE 0 END), 0) AS SignInFailed,
                (SELECT COUNT(*) FROM sec.SecurityEvent WHERE TenantId = @tenantId AND CreatedAt >= @since AND Result = N'BLOCKED') AS Blocked,
                (SELECT COUNT(*) FROM sec.SecurityEvent WHERE TenantId = @tenantId AND CreatedAt >= @since AND RiskLevel IN (N'HIGH', N'CRITICAL')) AS HighRiskEvents,
                COUNT(DISTINCT CASE WHEN IsSuccess = 0 THEN IpAddress END) AS DistinctFailingIps,
                (SELECT COUNT(*) FROM sec.SecurityEvent WHERE TenantId = @tenantId AND CreatedAt >= @since AND EventType = N'DATA_EXPORT') AS Exports
            FROM core.LoginLog WHERE TenantId = @tenantId AND CreatedAt >= @since;

            SELECT CAST(CreatedAt AS date) AS Day, SUM(CASE WHEN IsSuccess = 1 THEN 1 ELSE 0 END) AS Success, SUM(CASE WHEN IsSuccess = 0 THEN 1 ELSE 0 END) AS Failed
            FROM core.LoginLog WHERE TenantId = @tenantId AND CreatedAt >= @since GROUP BY CAST(CreatedAt AS date);

            SELECT TOP (10) IpAddress, SUM(CASE WHEN IsSuccess = 0 THEN 1 ELSE 0 END) AS Failures,
                   COUNT(DISTINCT CASE WHEN IsSuccess = 0 THEN UPPER(UserName) END) AS Accounts, SUM(CASE WHEN IsSuccess = 1 THEN 1 ELSE 0 END) AS Successes,
                   MAX(CreatedAt) AS LastAt
            FROM core.LoginLog WHERE TenantId = @tenantId AND CreatedAt >= @since AND IpAddress IS NOT NULL
            GROUP BY IpAddress HAVING SUM(CASE WHEN IsSuccess = 0 THEN 1 ELSE 0 END) > 0
            ORDER BY Failures DESC, LastAt DESC;

            SELECT TOP (10) MAX(UserId) AS UserId, MAX(UserName) AS UserName, COUNT(*) AS Failures, COUNT(DISTINCT IpAddress) AS DistinctIps, MAX(CreatedAt) AS LastAt
            FROM core.LoginLog WHERE TenantId = @tenantId AND CreatedAt >= @since AND IsSuccess = 0
            GROUP BY UPPER(UserName) ORDER BY Failures DESC, LastAt DESC;

            SELECT Severity, COUNT(*) AS Count FROM sec.SecurityAlert WHERE TenantId = @tenantId AND Status IN (N'OPEN', N'ACKNOWLEDGED') GROUP BY Severity;

            SELECT COUNT(*) FROM sec.SecurityIncident WHERE TenantId = @tenantId AND Status IN (N'OPEN', N'CONTAINED');

            SELECT
                (SELECT COUNT(*) FROM core.AppUser u WHERE u.TenantId = @tenantId AND u.IsDeleted = 0 AND u.Status = N'ACTIVE' AND u.UserType = N'INTERNAL') AS ActiveUsers,
                (SELECT COUNT(*) FROM core.AppUser u WHERE u.TenantId = @tenantId AND u.IsDeleted = 0 AND u.Status = N'ACTIVE' AND u.UserType = N'INTERNAL'
                    AND (EXISTS (SELECT 1 FROM sec.UserMfa m WHERE m.UserId = u.Id AND (m.TotpEnabledAt IS NOT NULL OR m.EmailOtpEnabled = 1))
                      OR EXISTS (SELECT 1 FROM sec.Passkey k WHERE k.UserId = u.Id AND k.RevokedAt IS NULL))) AS UsersWithMfa,
                (SELECT COUNT(*) FROM core.AppUser u WHERE u.TenantId = @tenantId AND u.IsDeleted = 0 AND u.Status = N'ACTIVE' AND u.IsTenantAdmin = 1
                    AND NOT EXISTS (SELECT 1 FROM sec.UserMfa m WHERE m.UserId = u.Id AND (m.TotpEnabledAt IS NOT NULL OR m.EmailOtpEnabled = 1))
                    AND NOT EXISTS (SELECT 1 FROM sec.Passkey k WHERE k.UserId = u.Id AND k.RevokedAt IS NULL)) AS AdminsWithoutMfa,
                (SELECT COUNT(*) FROM core.AppUser u WHERE u.TenantId = @tenantId AND u.IsDeleted = 0 AND (u.IsLocked = 1 OR u.LockoutEndAt > @now)) AS LockedOut,
                (SELECT COUNT(*) FROM sec.UserSession s WHERE s.TenantId = @tenantId AND s.RevokedAt IS NULL AND s.ExpiresAt > @now) AS ActiveSessions,
                (SELECT COUNT(*) FROM sec.UserSession s WHERE s.TenantId = @tenantId AND s.RevokedAt IS NULL AND s.ExpiresAt > @now AND s.MfaMethod IS NULL) AS SingleFactorSessions;

            SELECT TOP (40) EventType, COUNT(*) AS Count FROM sec.SecurityEvent WHERE TenantId = @tenantId AND CreatedAt >= @since
            GROUP BY EventType ORDER BY COUNT(*) DESC;
            """, new { tenantId, since, now });
        var totals = await grid.ReadFirstOrDefaultAsync<MonitorTotals>() ?? new MonitorTotals(0, 0, 0, 0, 0, 0);
        var dailyRows = (await grid.ReadAsync<DailySignIns>()).ToDictionary(d => d.Day.Date);
        var ips = (await grid.ReadAsync<IpActivity>()).ToList();
        var accounts = (await grid.ReadAsync<AccountActivity>()).ToList();
        var open = (await grid.ReadAsync<SeverityCount>()).ToList();
        var incidents = await grid.ReadFirstAsync<int>();
        var posture = await grid.ReadFirstAsync<SecurityPosture>();
        var types = (await grid.ReadAsync<TypeCount>()).ToList();
        // every day of the range, also the quiet ones, so the chart's time axis is continuous
        var daily = Enumerable.Range(0, days).Select(i => since.Date.AddDays(i))
            .Select(d => dailyRows.TryGetValue(d, out var r) ? r with { Day = d } : new DailySignIns(d, 0, 0)).ToList();
        return new MonitorSummary(days, since, totals, daily, ips, accounts, open, incidents, posture, types);
    }

    private static readonly Dictionary<string, string> EventSort = new(StringComparer.OrdinalIgnoreCase)
    {
        ["createdAt"] = "e.Id", ["eventType"] = "e.EventType", ["riskLevel"] = "e.RiskLevel", ["ipAddress"] = "e.IpAddress",
    };

    public async Task<PagedResult<TenantEventView>> EventsAsync(long tenantId, SecurityEventQuery q)
    {
        var where = """
            e.TenantId = @tenantId
              AND (@EventType IS NULL OR e.EventType = @EventType) AND (@Risk IS NULL OR e.RiskLevel = @Risk) AND (@Result IS NULL OR e.Result = @Result)
              AND (@UserId IS NULL OR e.UserId = @UserId) AND (@Ip IS NULL OR e.IpAddress = @Ip)
              AND (@From IS NULL OR e.CreatedAt >= @From) AND (@To IS NULL OR e.CreatedAt < @To)
              AND (@Search IS NULL OR u.UserName LIKE @Search OR u.FullName LIKE @Search OR e.IpAddress LIKE @Search OR e.Detail LIKE @Search OR e.Resource LIKE @Search)
            """;
        var p = new DynamicParameters(new { tenantId, q.EventType, q.Risk, q.Result, q.UserId, q.Ip, q.From, q.To, Search = Like(q.Search), q.Offset, q.PageSize });
        using var grid = await MultiAsync($"""
            SELECT COUNT(*) FROM sec.SecurityEvent e LEFT JOIN core.AppUser u ON u.Id = e.UserId WHERE {where};
            SELECT e.Id, e.CreatedAt, e.EventType, e.Result, e.RiskLevel, e.UserId, u.UserName, e.IpAddress, e.UserAgent, e.Resource, e.Detail
            FROM sec.SecurityEvent e LEFT JOIN core.AppUser u ON u.Id = e.UserId
            WHERE {where}
            ORDER BY {(q.Sort is null ? "e.Id DESC" : q.ResolveSort(EventSort, "e.Id"))} OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            """, p);
        var total = await grid.ReadFirstAsync<long>();
        return new PagedResult<TenantEventView>((await grid.ReadAsync<TenantEventView>()).ToList(), q.Page, q.PageSize, total);
    }

    private const string AlertSelect = """
        SELECT a.Id, a.AlertType, a.Severity, a.Title, a.Detail, a.Status, a.CreatedAt, a.LastSeenAt, a.Occurrences, a.UserId, u.UserName,
               ak.FullName AS AcknowledgedByName, a.AcknowledgedAt, h.FullName AS HandledByName, a.HandledAt, a.Note, ia.IncidentId, i.IncidentNo
        FROM sec.SecurityAlert a
        LEFT JOIN core.AppUser u ON u.Id = a.UserId
        LEFT JOIN core.AppUser ak ON ak.Id = a.AcknowledgedBy
        LEFT JOIN core.AppUser h ON h.Id = a.HandledBy
        LEFT JOIN sec.SecurityIncidentAlert ia ON ia.AlertId = a.Id
        LEFT JOIN sec.SecurityIncident i ON i.Id = ia.IncidentId
        """;

    public async Task<PagedResult<TenantAlertView>> AlertsAsync(long tenantId, SecurityAlertQuery q)
    {
        var where = """
            a.TenantId = @tenantId
              AND (@Status IS NULL OR (@Status = N'ACTIVE' AND a.Status IN (N'OPEN', N'ACKNOWLEDGED')) OR a.Status = @Status)
              AND (@Severity IS NULL OR a.Severity = @Severity) AND (@AlertType IS NULL OR a.AlertType = @AlertType)
              AND (@Unlinked = 0 OR ia.AlertId IS NULL)
              AND (@Search IS NULL OR a.Title LIKE @Search OR u.UserName LIKE @Search OR a.Detail LIKE @Search)
            """;
        var p = new { tenantId, q.Status, q.Severity, q.AlertType, q.Unlinked, Search = Like(q.Search), q.Offset, q.PageSize };
        using var grid = await MultiAsync($"""
            SELECT COUNT(*) FROM sec.SecurityAlert a LEFT JOIN core.AppUser u ON u.Id = a.UserId LEFT JOIN sec.SecurityIncidentAlert ia ON ia.AlertId = a.Id
            WHERE {where};
            {AlertSelect}
            WHERE {where}
            ORDER BY CASE a.Status WHEN N'OPEN' THEN 0 WHEN N'ACKNOWLEDGED' THEN 1 ELSE 2 END,
                     CASE a.Severity WHEN N'CRITICAL' THEN 0 WHEN N'HIGH' THEN 1 WHEN N'MEDIUM' THEN 2 ELSE 3 END, ISNULL(a.LastSeenAt, a.CreatedAt) DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            """, p);
        var total = await grid.ReadFirstAsync<long>();
        return new PagedResult<TenantAlertView>((await grid.ReadAsync<TenantAlertView>()).ToList(), q.Page, q.PageSize, total);
    }

    public async Task<IReadOnlyList<TenantAlertView>> AlertsByIdsAsync(long tenantId, IReadOnlyList<long> ids) =>
        (await QueryAsync<TenantAlertView>($"{AlertSelect} WHERE a.TenantId = @tenantId AND a.Id IN @ids", new { tenantId, ids })).ToList();

    public Task<AlertRow?> GetAlertAsync(long tenantId, long id) =>
        FirstAsync<AlertRow?>("""
            SELECT a.Id, a.TenantId, a.UserId, a.Status, a.Severity, ia.IncidentId
            FROM sec.SecurityAlert a LEFT JOIN sec.SecurityIncidentAlert ia ON ia.AlertId = a.Id
            WHERE a.TenantId = @tenantId AND a.Id = @id
            """, new { tenantId, id });

    public async Task<bool> AcknowledgeAlertAsync(long tenantId, long id, long by, string? note) =>
        await ExecAsync("""
            UPDATE sec.SecurityAlert SET Status = N'ACKNOWLEDGED', AcknowledgedBy = @by, AcknowledgedAt = sysutcdatetime(),
                   Note = COALESCE(LEFT(@note, 1000), Note), UpdatedAt = sysutcdatetime()
            WHERE TenantId = @tenantId AND Id = @id AND Status = N'OPEN'
            """, new { tenantId, id, by, note }) == 1;

    public async Task<bool> ResolveAlertAsync(long tenantId, long id, long by, string note) =>
        await ExecAsync("""
            UPDATE sec.SecurityAlert SET Status = N'RESOLVED', HandledBy = @by, HandledAt = sysutcdatetime(), Note = LEFT(@note, 1000),
                   AcknowledgedBy = ISNULL(AcknowledgedBy, @by), AcknowledgedAt = ISNULL(AcknowledgedAt, sysutcdatetime()), UpdatedAt = sysutcdatetime()
            WHERE TenantId = @tenantId AND Id = @id AND Status IN (N'OPEN', N'ACKNOWLEDGED')
            """, new { tenantId, id, by, note }) == 1;

    // ================================================================ incidents

    private const string IncidentSelect = """
        SELECT i.Id, i.IncidentNo, i.Title, i.Severity, i.Category, i.Status, i.Summary, i.OwnerId, o.FullName AS OwnerName, i.DetectedAt, i.ContainedAt,
               i.ResolvedAt, i.ClosedAt, i.Resolution, i.RootCause, i.LessonsLearned, i.CreatedBy, c.FullName AS CreatedByName, i.CreatedAt, i.UpdatedAt,
               (SELECT COUNT(*) FROM sec.SecurityIncidentAlert x WHERE x.IncidentId = i.Id) AS AlertCount
        FROM sec.SecurityIncident i
        LEFT JOIN core.AppUser o ON o.Id = i.OwnerId
        JOIN core.AppUser c ON c.Id = i.CreatedBy
        """;

    public async Task<long> InsertIncidentAsync(long tenantId, IncidentInput input, DateTime detectedAt, long by)
    {
        if (Db.Transaction is null) throw new InvalidOperationException("Incident numbering must run inside a transaction.");
        var year = DateTime.UtcNow.Year;
        var seq = await ScalarAsync<int>("""
            SELECT ISNULL(MAX(SeqNo), 0) + 1 FROM sec.SecurityIncident WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @tenantId AND YearNo = @year
            """, new { tenantId, year });
        return await ScalarAsync<long>("""
            INSERT sec.SecurityIncident(TenantId, IncidentNo, YearNo, SeqNo, Title, Severity, Category, Summary, OwnerId, DetectedAt, CreatedBy, UpdatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @no, @year, @seq, @Title, @Severity, @Category, @Summary, @OwnerId, @detectedAt, @by, @by)
            """, new { tenantId, no = $"SC-{year}-{seq:0000}", year, seq, input.Title, input.Severity, input.Category, input.Summary, input.OwnerId, detectedAt, by });
    }

    public Task<IncidentRow?> GetIncidentAsync(long tenantId, long id) =>
        FirstAsync<IncidentRow?>($"{IncidentSelect} WHERE i.TenantId = @tenantId AND i.Id = @id", new { tenantId, id });

    public async Task<PagedResult<IncidentRow>> ListIncidentsAsync(long tenantId, IncidentQuery q)
    {
        var where = """
            i.TenantId = @tenantId
              AND (@Status IS NULL OR (@Status = N'ACTIVE' AND i.Status IN (N'OPEN', N'CONTAINED')) OR i.Status = @Status)
              AND (@Severity IS NULL OR i.Severity = @Severity)
              AND (@Search IS NULL OR i.IncidentNo LIKE @Search OR i.Title LIKE @Search)
            """;
        var p = new { tenantId, q.Status, q.Severity, Search = Like(q.Search), q.Offset, q.PageSize };
        using var grid = await MultiAsync($"""
            SELECT COUNT(*) FROM sec.SecurityIncident i WHERE {where};
            {IncidentSelect}
            WHERE {where}
            ORDER BY CASE WHEN i.Status IN (N'OPEN', N'CONTAINED') THEN 0 ELSE 1 END,
                     CASE i.Severity WHEN N'CRITICAL' THEN 0 WHEN N'HIGH' THEN 1 WHEN N'MEDIUM' THEN 2 ELSE 3 END, i.DetectedAt DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            """, p);
        var total = await grid.ReadFirstAsync<long>();
        return new PagedResult<IncidentRow>((await grid.ReadAsync<IncidentRow>()).ToList(), q.Page, q.PageSize, total);
    }

    public Task UpdateIncidentAsync(long tenantId, long id, IncidentUpdateInput input, long by) =>
        ExecAsync("""
            UPDATE sec.SecurityIncident SET Title = @Title, Severity = @Severity, Category = @Category, Summary = @Summary, OwnerId = @OwnerId,
                   UpdatedBy = @by, UpdatedAt = sysutcdatetime()
            WHERE TenantId = @tenantId AND Id = @id
            """, new { tenantId, id, input.Title, input.Severity, input.Category, input.Summary, input.OwnerId, by });

    public async Task<bool> SetIncidentStatusAsync(long tenantId, long id, string from, IncidentTransitionInput input, long by) =>
        await ExecAsync("""
            UPDATE sec.SecurityIncident SET
                Status = @Status,
                ContainedAt = CASE WHEN @Status = N'CONTAINED' THEN sysutcdatetime() ELSE ContainedAt END,
                ResolvedAt = CASE WHEN @Status = N'RESOLVED' THEN sysutcdatetime() WHEN @Status = N'OPEN' THEN NULL ELSE ResolvedAt END,
                ClosedAt = CASE WHEN @Status = N'CLOSED' THEN sysutcdatetime() ELSE ClosedAt END,
                Resolution = @Resolution, RootCause = @RootCause, LessonsLearned = @LessonsLearned,
                UpdatedBy = @by, UpdatedAt = sysutcdatetime()
            WHERE TenantId = @tenantId AND Id = @id AND Status = @from
            """, new { tenantId, id, from, input.Status, input.Resolution, input.RootCause, input.LessonsLearned, by }) == 1;

    public async Task<bool> LinkAlertAsync(long tenantId, long incidentId, long alertId, long by) =>
        await ExecAsync("""
            INSERT sec.SecurityIncidentAlert(IncidentId, AlertId, TenantId, LinkedBy)
            SELECT @incidentId, a.Id, @tenantId, @by FROM sec.SecurityAlert a
            WHERE a.TenantId = @tenantId AND a.Id = @alertId
              AND EXISTS (SELECT 1 FROM sec.SecurityIncident i WHERE i.TenantId = @tenantId AND i.Id = @incidentId)
              AND NOT EXISTS (SELECT 1 FROM sec.SecurityIncidentAlert x WITH (UPDLOCK, HOLDLOCK) WHERE x.AlertId = a.Id)
            """, new { tenantId, incidentId, alertId, by }) == 1;

    public Task AcknowledgeLinkedAlertsAsync(long tenantId, long incidentId, long by) =>
        ExecAsync("""
            UPDATE a SET Status = N'ACKNOWLEDGED', AcknowledgedBy = @by, AcknowledgedAt = sysutcdatetime(), UpdatedAt = sysutcdatetime()
            FROM sec.SecurityAlert a JOIN sec.SecurityIncidentAlert x ON x.AlertId = a.Id
            WHERE x.IncidentId = @incidentId AND a.TenantId = @tenantId AND a.Status = N'OPEN'
            """, new { tenantId, incidentId, by });

    public Task ResolveLinkedAlertsAsync(long tenantId, long incidentId, long by, string note) =>
        ExecAsync("""
            UPDATE a SET Status = N'RESOLVED', HandledBy = @by, HandledAt = sysutcdatetime(), Note = LEFT(@note, 1000),
                   AcknowledgedBy = ISNULL(a.AcknowledgedBy, @by), AcknowledgedAt = ISNULL(a.AcknowledgedAt, sysutcdatetime()), UpdatedAt = sysutcdatetime()
            FROM sec.SecurityAlert a JOIN sec.SecurityIncidentAlert x ON x.AlertId = a.Id
            WHERE x.IncidentId = @incidentId AND a.TenantId = @tenantId AND a.Status IN (N'OPEN', N'ACKNOWLEDGED')
            """, new { tenantId, incidentId, by, note });

    public async Task<IReadOnlyList<TenantAlertView>> IncidentAlertsAsync(long tenantId, long incidentId) =>
        (await QueryAsync<TenantAlertView>($"{AlertSelect} WHERE a.TenantId = @tenantId AND ia.IncidentId = @incidentId ORDER BY a.CreatedAt",
            new { tenantId, incidentId })).ToList();

    public Task InsertIncidentLogAsync(long tenantId, long incidentId, string action, string? from, string? to, long? targetUserId, string? note, long by) =>
        ExecAsync("""
            INSERT sec.SecurityIncidentLog(IncidentId, TenantId, Action, FromStatus, ToStatus, TargetUserId, Note, ByUser)
            VALUES (@incidentId, @tenantId, @action, @from, @to, @targetUserId, LEFT(@note, 2000), @by)
            """, new { tenantId, incidentId, action, from, to, targetUserId, note, by });

    public async Task<IReadOnlyList<IncidentLogItem>> IncidentLogAsync(long tenantId, long incidentId) =>
        (await QueryAsync<IncidentLogItem>("""
            SELECT l.Id, l.Action, l.FromStatus, l.ToStatus, l.TargetUserId, t.UserName AS TargetUserName, l.Note, b.FullName AS ByUserName, l.CreatedAt
            FROM sec.SecurityIncidentLog l JOIN core.AppUser b ON b.Id = l.ByUser LEFT JOIN core.AppUser t ON t.Id = l.TargetUserId
            WHERE l.TenantId = @tenantId AND l.IncidentId = @incidentId ORDER BY l.Id
            """, new { tenantId, incidentId })).ToList();
}
