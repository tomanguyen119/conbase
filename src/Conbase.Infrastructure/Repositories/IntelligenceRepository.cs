using Conbase.Application.Abstractions;
using Conbase.Application.AiOs;
using Conbase.Application.Intelligence;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;
using Dapper;

namespace Conbase.Infrastructure.Repositories;

/// <summary>
/// S9 Unified Intelligence data access. Signals are read-only aggregates over the owning modules' tables (contract obligations / events / claims,
/// client approvals); the intel tables hold only derived results (snapshots, queue, recommendations, command history).
/// </summary>
public sealed class IntelligenceRepository(IDbSession db) : RepositoryBase(db), IIntelligenceRepository
{
    private static SqlCompat.ListParameter Ids(IReadOnlyCollection<long> ids) => SqlCompat.Csv(string.Join(',', ids));
    private static string InIds => $"(SELECT CAST(s.value AS bigint) FROM {SqlCompat.SplitCsv("@idList")} s)";

    private const string ProjectColumns = """
        p.Id, p.TenantId, p.CompanyId, p.ProjectCode, p.ProjectName, p.Status, p.StartDate, p.PlannedEndDate, ISNULL(p.ProgressPercent, 0) AS ProgressPercent,
        p.ContractValue, p.ProjectManagerUserId, cu.CurrencyCode
        """;

    // ------------------------------------------------------------------ signals
    public Task<RiskProject?> ProjectAsync(long tenantId, long companyId, long projectId) => FirstAsync<RiskProject?>($"""
        SELECT {ProjectColumns}
        FROM prj.Project p JOIN core.Currency cu ON cu.Id = p.CurrencyId
        WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND p.Id = @projectId AND p.IsDeleted = 0
        """, new { tenantId, companyId, projectId });

    public async Task<ContractSignals> ContractSignalsAsync(long projectId, DateOnly today, DateTime now)
    {
        var r = await FirstAsync<ContractCounts>("""
            SELECT
              (SELECT COUNT(*) FROM ctr.Contract c WHERE c.ProjectId = @projectId AND c.IsDeleted = 0 AND c.Status <> N'CANCELLED') AS Contracts,
              (SELECT COUNT(*) FROM ctr.Obligation o WHERE o.ProjectId = @projectId AND o.IsDeleted = 0 AND o.Status = N'OPEN' AND o.Party = N'OURS'
                  AND o.DueDate < @today) AS OverdueObligations,
              (SELECT COUNT(*) FROM ctr.Obligation o WHERE o.ProjectId = @projectId AND o.IsDeleted = 0 AND o.Status = N'OPEN' AND o.Party = N'OURS'
                  AND o.DueDate >= @today AND o.DueDate <= DATEADD(day, 14, @today)) AS ObligationsDueSoon,
              (SELECT COUNT(*) FROM ctr.ContractEvent e WHERE e.ProjectId = @projectId AND e.IsDeleted = 0 AND e.Status = N'RECORDED'
                  AND e.NoticeDueDate < @today) AS NoticesOverdue,
              (SELECT COUNT(*) FROM ctr.ContractEvent e WHERE e.ProjectId = @projectId AND e.IsDeleted = 0 AND e.Status = N'RECORDED'
                  AND e.NoticeDueDate >= @today AND e.NoticeDueDate <= DATEADD(day, 7, @today)) AS NoticesDueSoon,
              (SELECT MIN(e.NoticeDueDate) FROM ctr.ContractEvent e WHERE e.ProjectId = @projectId AND e.IsDeleted = 0 AND e.Status = N'RECORDED'
                  AND e.NoticeDueDate >= @today) AS NextNoticeDue,
              (SELECT COUNT(*) FROM ctr.ContractEvent e WHERE e.ProjectId = @projectId AND e.IsDeleted = 0 AND e.Status <> N'CLOSED'
                  AND (ISNULL(e.ImpactDays, 0) > 0 OR ISNULL(e.ImpactAmount, 0) > 0)) AS OpenImpactEvents,
              (SELECT COUNT(*) FROM ctr.ContractEvent e WHERE e.ProjectId = @projectId AND e.IsDeleted = 0 AND e.Status <> N'CLOSED'
                  AND (ISNULL(e.ImpactDays, 0) > 0 OR ISNULL(e.ImpactAmount, 0) > 0)
                  AND NOT EXISTS (SELECT 1 FROM ctr.ClaimEvidence ev JOIN ctr.Claim cl ON cl.Id = ev.ClaimId
                                  WHERE ev.EventId = e.Id AND cl.IsDeleted = 0 AND cl.Status NOT IN (N'CANCELLED', N'WITHDRAWN'))) AS ImpactEventsWithoutClaim,
              (SELECT COUNT(*) FROM ctr.Claim cl WHERE cl.ProjectId = @projectId AND cl.IsDeleted = 0
                  AND cl.Status IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'SUBMITTED')) AS OpenClaims
            """, new { projectId, today });
        return new ContractSignals(r!.Contracts, r.OverdueObligations, r.ObligationsDueSoon, r.NoticesOverdue, r.NoticesDueSoon, r.NextNoticeDue, r.OpenImpactEvents,
            r.ImpactEventsWithoutClaim, r.OpenClaims, now);
    }

    private sealed record ContractCounts(int Contracts, int OverdueObligations, int ObligationsDueSoon, int NoticesOverdue, int NoticesDueSoon, DateOnly? NextNoticeDue,
        int OpenImpactEvents, int ImpactEventsWithoutClaim, int OpenClaims);

    public async Task<ClientSignals> ClientSignalsAsync(long projectId, DateOnly today, DateTime now)
    {
        var r = await FirstAsync<ClientCounts>("""
            SELECT
              CAST(ISNULL((SELECT s.IsEnabled FROM cpt.ProjectSetting s WHERE s.ProjectId = @projectId), 0) AS bit) AS PortalEnabled,
              (SELECT COUNT(*) FROM cpt.Approval a WHERE a.ProjectId = @projectId AND a.Status = N'PENDING') AS Pending,
              (SELECT COUNT(*) FROM cpt.Approval a WHERE a.ProjectId = @projectId AND a.Status = N'PENDING' AND a.DueDate < @today) AS Overdue,
              (SELECT COUNT(*) FROM cpt.Approval a WHERE a.ProjectId = @projectId AND a.Status = N'NEEDS_INFO') AS NeedsInfo,
              ISNULL((SELECT MAX(DATEDIFF(day, a.DueDate, @today)) FROM cpt.Approval a
                      WHERE a.ProjectId = @projectId AND a.Status = N'PENDING' AND a.DueDate < @today), 0) AS MaxDaysOverdue
            """, new { projectId, today });
        return new ClientSignals(r!.PortalEnabled, r.Pending, r.Overdue, r.NeedsInfo, r.MaxDaysOverdue, now);
    }

    private sealed record ClientCounts(bool PortalEnabled, int Pending, int Overdue, int NeedsInfo, int MaxDaysOverdue);

    public async Task<IReadOnlyList<RiskProject>> ActiveProjectsAsync(long? tenantId, long? companyId) =>
        (await QueryAsync<RiskProject>($"""
            SELECT {ProjectColumns}
            FROM prj.Project p JOIN core.Currency cu ON cu.Id = p.CurrencyId JOIN core.Tenant t ON t.Id = p.TenantId
            WHERE p.IsDeleted = 0 AND p.Status IN (N'ACTIVE', N'PLANNING', N'ON_HOLD') AND t.Status = N'ACTIVE'
              AND (@tenantId IS NULL OR p.TenantId = @tenantId) AND (@companyId IS NULL OR p.CompanyId = @companyId)
            ORDER BY p.TenantId, p.Id
            """, new { tenantId, companyId })).ToList();

    public async Task<IReadOnlyList<(long TenantId, long CompanyId)>> ActiveCompaniesAsync() =>
        (await QueryAsync<(long, long)>("""
            SELECT DISTINCT p.TenantId, p.CompanyId FROM prj.Project p JOIN core.Tenant t ON t.Id = p.TenantId
            WHERE p.IsDeleted = 0 AND p.Status IN (N'ACTIVE', N'PLANNING', N'ON_HOLD') AND t.Status = N'ACTIVE'
            """)).ToList();

    // ------------------------------------------------------------------ scope
    public async Task<HashSet<long>> ProjectIdsInScopeAsync(long tenantId, long companyId, ProjectScope scope, long userId, IReadOnlyCollection<long>? among = null)
    {
        if (scope.IsEmpty || among is { Count: 0 }) return [];
        var dp = ScopeSql.Params(scope, userId, new { tenantId, companyId, idList = among is null ? SqlCompat.NullList : Ids(among), filter = among is not null });
        return (await QueryAsync<long>($"""
            SELECT p.Id FROM prj.Project p
            WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND p.IsDeleted = 0 AND {ScopeSql.ProjectPredicate}
              AND (@filter = 0 OR p.Id IN {InIds})
            """, dp)).ToHashSet();
    }

    // ------------------------------------------------------------------ snapshots
    public Task UpsertSnapshotAsync(long tenantId, long companyId, long projectId, DateOnly date, string source, RiskAssessment a, string factorsJson, string? correlationId) =>
        ExecAsync("""
            MERGE intel.ProjectRiskSnapshot WITH (HOLDLOCK) AS t
            USING (SELECT @projectId AS ProjectId, @date AS SnapshotDate) AS s ON t.ProjectId = s.ProjectId AND t.SnapshotDate = s.SnapshotDate
            WHEN MATCHED THEN UPDATE SET ComputedAt = @computedAt, Source = @source, OverallScore = @score, OverallLevel = @level, AssessedFactors = @assessed,
                 InsufficientFactors = @insufficient, FactorsJson = @factorsJson, CorrelationId = @correlationId
            WHEN NOT MATCHED THEN INSERT (TenantId, CompanyId, ProjectId, SnapshotDate, ComputedAt, Source, OverallScore, OverallLevel, AssessedFactors,
                 InsufficientFactors, FactorsJson, CorrelationId)
                 VALUES (@tenantId, @companyId, @projectId, @date, @computedAt, @source, @score, @level, @assessed, @insufficient, @factorsJson, @correlationId);
            """, new
        {
            tenantId, companyId, projectId, date, source, computedAt = a.ComputedAt, score = a.OverallScore, level = a.OverallLevel, assessed = a.Assessed,
            insufficient = a.Insufficient, factorsJson, correlationId,
        });

    private const string SnapshotColumns = """
        s.ProjectId, s.SnapshotDate, s.ComputedAt, s.Source, s.OverallScore, s.OverallLevel, s.AssessedFactors, s.InsufficientFactors, s.FactorsJson
        """;

    public Task<SnapshotRow?> LatestSnapshotAsync(long projectId) => FirstAsync<SnapshotRow?>($"""
        SELECT TOP (1) {SnapshotColumns} FROM intel.ProjectRiskSnapshot s WHERE s.ProjectId = @projectId ORDER BY s.SnapshotDate DESC
        """, new { projectId });

    public async Task<IReadOnlyList<SnapshotRow>> SnapshotsAsync(long projectId, int take) =>
        (await QueryAsync<SnapshotRow>($"""
            SELECT TOP (@take) {SnapshotColumns} FROM intel.ProjectRiskSnapshot s WHERE s.ProjectId = @projectId ORDER BY s.SnapshotDate DESC
            """, new { projectId, take })).ToList();

    public async Task<IReadOnlyList<PortfolioRow>> PortfolioAsync(long tenantId, long companyId, IReadOnlyCollection<long> projectIds) =>
        projectIds.Count == 0 ? [] : (await QueryAsync<PortfolioRow>($"""
            SELECT p.Id AS ProjectId, p.ProjectCode, p.ProjectName, p.Status, ISNULL(p.ProgressPercent, 0) AS ProgressPercent, u.FullName AS ManagerName,
                   p.ProjectManagerUserId, s.SnapshotDate, s.FactorsJson,
                   (SELECT COUNT(*) FROM intel.Recommendation r WHERE r.ProjectId = p.Id AND r.Status = N'OPEN') AS OpenRecommendations
            FROM prj.Project p
            LEFT JOIN core.AppUser u ON u.Id = p.ProjectManagerUserId
            OUTER APPLY (SELECT TOP (1) x.SnapshotDate, x.FactorsJson FROM intel.ProjectRiskSnapshot x WHERE x.ProjectId = p.Id ORDER BY x.SnapshotDate DESC) s
            WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND p.IsDeleted = 0 AND p.Status <> N'CANCELLED' AND p.Id IN {InIds}
            ORDER BY p.ProjectCode
            """, new { tenantId, companyId, idList = Ids(projectIds) })).ToList();

    // ------------------------------------------------------------------ refresh queue
    public async Task<long> CheckpointAsync(string consumer) =>
        await FirstAsync<long?>("SELECT LastEventId FROM intel.ConsumerCheckpoint WHERE ConsumerCode = @consumer", new { consumer }) ?? -1;

    public async Task<IReadOnlyList<EventTouch>> EventsAfterAsync(long afterId, IReadOnlyCollection<string> eventTypes, DateTime occurredBefore, int take) =>
        (await QueryAsync<EventTouch>("""
            SELECT TOP (@take) e.Id AS EventId, e.TenantId, p.CompanyId, e.ProjectId, e.EventType, e.CorrelationId
            FROM ai.BusinessEvent e
            JOIN prj.Project p ON p.Id = e.ProjectId AND p.TenantId = e.TenantId AND p.IsDeleted = 0
            WHERE e.Id > @afterId AND e.ProjectId IS NOT NULL AND e.EventType IN @eventTypes
              -- stop at the first event that has not settled yet, so the checkpoint never moves past an event still to be read
              AND e.Id < ISNULL((SELECT MIN(x.Id) FROM ai.BusinessEvent x WHERE x.Id > @afterId AND x.EventType IN @eventTypes AND x.OccurredAt > @occurredBefore),
                                9223372036854775807)
            ORDER BY e.Id
            """, new { afterId, eventTypes, occurredBefore, take })).ToList();

    public Task<long> MaxEventIdAsync() => ScalarAsync<long>("SELECT ISNULL(MAX(Id), 0) FROM ai.BusinessEvent");

    public Task SaveCheckpointAsync(string consumer, long lastEventId, DateTime now) => ExecAsync("""
        MERGE intel.ConsumerCheckpoint WITH (HOLDLOCK) AS t USING (SELECT @consumer AS ConsumerCode) AS s ON t.ConsumerCode = s.ConsumerCode
        WHEN MATCHED THEN UPDATE SET LastEventId = CASE WHEN @lastEventId > t.LastEventId THEN @lastEventId ELSE t.LastEventId END, UpdatedAt = @now
        WHEN NOT MATCHED THEN INSERT (ConsumerCode, LastEventId, UpdatedAt) VALUES (@consumer, @lastEventId, @now);
        """, new { consumer, lastEventId, now });

    public Task EnqueueAsync(long tenantId, long companyId, long projectId, string reason, long? eventId, string? correlationId, DateTime now) => ExecAsync("""
        MERGE intel.RiskRefresh WITH (HOLDLOCK) AS t USING (SELECT @projectId AS ProjectId) AS s ON t.ProjectId = s.ProjectId
        WHEN MATCHED THEN UPDATE SET Reason = @reason, EventCount = t.EventCount + 1, UpdatedAt = @now,
             LastEventId = CASE WHEN @eventId IS NULL OR (t.LastEventId IS NOT NULL AND t.LastEventId > @eventId) THEN t.LastEventId ELSE @eventId END,
             CorrelationId = ISNULL(@correlationId, t.CorrelationId)
        WHEN NOT MATCHED THEN INSERT (TenantId, CompanyId, ProjectId, Reason, LastEventId, CorrelationId, RequestedAt)
             VALUES (@tenantId, @companyId, @projectId, @reason, @eventId, @correlationId, @now);
        """, new { tenantId, companyId, projectId, reason, eventId, correlationId, now });

    public async Task<IReadOnlyList<RefreshDue>> DueRefreshesAsync(DateTime now, int take) =>
        (await QueryAsync<RefreshDue>("""
            SELECT TOP (@take) r.Id, r.TenantId, r.CompanyId, r.ProjectId, r.Reason, r.CorrelationId, r.Attempts
            FROM intel.RiskRefresh r
            WHERE r.Status = N'PENDING' AND (r.NextAttemptAt IS NULL OR r.NextAttemptAt <= @now)
            ORDER BY r.Id
            """, new { now, take })).ToList();

    public Task CompleteRefreshAsync(long id) => ExecAsync("DELETE FROM intel.RiskRefresh WHERE Id = @id", new { id });

    public Task FailRefreshAsync(long id, string error, DateTime? nextAttemptAt, bool deadLetter, DateTime now) => ExecAsync("""
        UPDATE intel.RiskRefresh SET Attempts = Attempts + 1, LastError = @error, NextAttemptAt = @nextAttemptAt,
               Status = CASE WHEN @deadLetter = 1 THEN N'DEAD_LETTER' ELSE N'PENDING' END, UpdatedAt = @now
        WHERE Id = @id
        """, new { id, error, nextAttemptAt, deadLetter, now });

    public async Task<RiskQueueDto> QueueAsync(long tenantId, long companyId, IReadOnlyCollection<long> projectIds)
    {
        var checkpoint = await FirstAsync<long?>("SELECT LastEventId FROM intel.ConsumerCheckpoint WHERE ConsumerCode = @c", new { c = IntelligenceWorker.Consumer });
        if (projectIds.Count == 0) return new RiskQueueDto(0, 0, checkpoint, []);
        var items = (await QueryAsync<RiskRefreshItem>($"""
            SELECT TOP (200) r.Id, r.ProjectId, p.ProjectCode, r.Reason, r.LastEventId, r.EventCount, r.CorrelationId, r.RequestedAt, r.Status, r.Attempts,
                   r.NextAttemptAt, r.LastError
            FROM intel.RiskRefresh r JOIN prj.Project p ON p.Id = r.ProjectId
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.ProjectId IN {InIds}
            ORDER BY CASE WHEN r.Status = N'DEAD_LETTER' THEN 0 ELSE 1 END, r.Id
            """, new { tenantId, companyId, idList = Ids(projectIds) })).ToList();
        return new RiskQueueDto(items.Count(i => i.Status == "PENDING"), items.Count(i => i.Status == "DEAD_LETTER"), checkpoint, items);
    }

    public async Task<bool> RequeueDeadLetterAsync(long tenantId, long companyId, long id, DateTime now) =>
        await ExecAsync("""
            UPDATE intel.RiskRefresh SET Status = N'PENDING', Attempts = 0, NextAttemptAt = NULL, UpdatedAt = @now
            WHERE Id = @id AND TenantId = @tenantId AND CompanyId = @companyId AND Status = N'DEAD_LETTER'
            """, new { id, tenantId, companyId, now }) == 1;

    // ------------------------------------------------------------------ recommendations
    public async Task<(long Id, bool Created)> UpsertRecommendationAsync(long tenantId, long companyId, long projectId, RecommendationDraft d, string evidenceJson, DateTime now)
    {
        var existing = await FirstAsync<Existing?>("""
            SELECT Id, Status FROM intel.Recommendation WITH (UPDLOCK, HOLDLOCK) WHERE ProjectId = @projectId AND Fingerprint = @fp
            """, new { projectId, fp = d.Fingerprint });
        var p = new
        {
            tenantId, companyId, projectId, rule = d.RuleCode, fp = d.Fingerprint, d.Severity, d.Title, d.Explanation, action = d.ActionText, route = d.ActionRoute,
            domains = string.Join(',', d.Domains), evidenceJson, now,
        };
        if (existing is not null)
        {
            // a resolved recommendation whose condition is back opens again; acknowledged / dismissed ones keep the person's decision
            await ExecAsync("""
                UPDATE intel.Recommendation SET Severity = @Severity, Title = @Title, Explanation = @Explanation, ActionText = @action, ActionRoute = @route,
                       Domains = @domains, EvidenceJson = @evidenceJson, LastDetectedAt = @now,
                       Status = CASE WHEN Status = N'RESOLVED' THEN N'OPEN' ELSE Status END,
                       ResolvedAt = CASE WHEN Status = N'RESOLVED' THEN NULL ELSE ResolvedAt END,
                       FirstDetectedAt = CASE WHEN Status = N'RESOLVED' THEN @now ELSE FirstDetectedAt END
                WHERE Id = @id
                """, new { p.Severity, p.Title, p.Explanation, p.action, p.route, p.domains, p.evidenceJson, now, id = existing.Id });
            return (existing.Id, existing.Status == "RESOLVED");
        }
        var id = await ScalarAsync<long>("""
            INSERT intel.Recommendation (TenantId, CompanyId, ProjectId, RuleCode, Fingerprint, Severity, Title, Explanation, ActionText, ActionRoute, Domains,
                EvidenceJson, FirstDetectedAt, LastDetectedAt)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @projectId, @rule, @fp, @Severity, @Title, @Explanation, @action, @route, @domains, @evidenceJson, @now, @now)
            """, p);
        return (id, true);
    }

    private sealed record Existing(long Id, string Status);

    public Task<int> ResolveMissingRecommendationsAsync(long projectId, IReadOnlyCollection<string> fingerprints, DateTime now) => ExecAsync($"""
        UPDATE intel.Recommendation SET Status = N'RESOLVED', ResolvedAt = @now
        WHERE ProjectId = @projectId AND Status IN (N'OPEN', N'ACKNOWLEDGED')
          AND Fingerprint NOT IN (SELECT s.value FROM {SqlCompat.SplitCsv("@fps")} s)
        """, new { projectId, fps = SqlCompat.Csv(string.Join(',', fingerprints)), now });

    private static readonly string RecommendationColumns = $"""
        r.Id, r.TenantId, r.CompanyId, r.ProjectId, p.ProjectCode, p.ProjectName, r.RuleCode, r.Fingerprint, r.Severity, r.Title, r.Explanation, r.ActionText,
        r.ActionRoute, r.Domains, r.EvidenceJson, r.Status, r.FirstDetectedAt, r.LastDetectedAt, r.DecidedAt, u.FullName AS DecidedByName, r.DecisionNote,
        r.ResolvedAt, {RowVersionB64("r.RowVersion")} AS RowVersion
        """;

    public async Task<PagedResult<RecommendationRow>> RecommendationsAsync(long tenantId, long companyId, IReadOnlyCollection<long> projectIds, RecommendationQuery q)
    {
        if (projectIds.Count == 0) return new PagedResult<RecommendationRow>([], q.Page, q.PageSize, 0);
        var where = $"""
            r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.ProjectId IN {InIds}
            AND (@projectId IS NULL OR r.ProjectId = @projectId) AND (@status IS NULL OR r.Status = @status)
            AND (@statusDefault = 0 OR r.Status IN (N'OPEN', N'ACKNOWLEDGED'))
            AND (@severity IS NULL OR r.Severity = @severity) AND (@search IS NULL OR r.Title LIKE @search OR p.ProjectCode LIKE @search OR p.ProjectName LIKE @search)
            """;
        var args = new
        {
            tenantId, companyId, idList = Ids(projectIds), projectId = q.ProjectId, status = q.Status, statusDefault = q.Status is null ? 1 : 0,
            severity = q.Severity, search = Like(q.Search), q.Offset, q.PageSize,
        };
        using var g = await MultiAsync($"""
            SELECT COUNT(*) FROM intel.Recommendation r JOIN prj.Project p ON p.Id = r.ProjectId WHERE {where};
            SELECT {RecommendationColumns}
            FROM intel.Recommendation r JOIN prj.Project p ON p.Id = r.ProjectId LEFT JOIN core.AppUser u ON u.Id = r.DecidedBy
            WHERE {where}
            ORDER BY CASE r.Severity WHEN N'HIGH' THEN 0 WHEN N'MEDIUM' THEN 1 ELSE 2 END, r.LastDetectedAt DESC, r.Id DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            """, args);
        var total = await g.ReadSingleAsync<long>();
        var items = (await g.ReadAsync<RecommendationRow>()).ToList();
        return new PagedResult<RecommendationRow>(items, q.Page, q.PageSize, total);
    }

    public async Task<RecommendationRow?> RecommendationAsync(long tenantId, long companyId, long id) =>
        await FirstAsync<RecommendationRow?>($"""
            SELECT {RecommendationColumns}
            FROM intel.Recommendation r JOIN prj.Project p ON p.Id = r.ProjectId LEFT JOIN core.AppUser u ON u.Id = r.DecidedBy
            WHERE r.Id = @id AND r.TenantId = @tenantId AND r.CompanyId = @companyId
            """, new { id, tenantId, companyId });

    public async Task<bool> DecideRecommendationAsync(long id, string from, string to, string? note, long userId, DateTime now, byte[]? rowVersion) =>
        await ExecAsync("""
            UPDATE intel.Recommendation
            SET Status = @to,
                DecidedAt = CASE WHEN @to = N'OPEN' THEN NULL ELSE @now END,
                DecidedBy = CASE WHEN @to = N'OPEN' THEN NULL ELSE @userId END,
                DecisionNote = @note
            WHERE Id = @id AND Status = @from AND (@rowVersion IS NULL OR RowVersion = @rowVersion)
            """, new { id, from, to, note, userId, now, rowVersion }) == 1;

    // ------------------------------------------------------------------ CEO
    public async Task<CeoPortfolioRow> CeoPortfolioAsync(long tenantId, long companyId, IReadOnlyCollection<long> projectIds, DateOnly today) =>
        projectIds.Count == 0 ? new CeoPortfolioRow(0, 0, 0, 0, 0, 0, 0) : (await FirstAsync<CeoPortfolioRow>($"""
            SELECT COUNT(*) AS Projects,
                   SUM(CASE WHEN p.Status = N'ACTIVE' THEN 1 ELSE 0 END) AS Active,
                   SUM(CASE WHEN p.Status = N'PLANNING' THEN 1 ELSE 0 END) AS Planning,
                   SUM(CASE WHEN p.Status = N'COMPLETED' THEN 1 ELSE 0 END) AS Completed,
                   CAST(ISNULL(SUM(ISNULL(p.ContractValue, 0)), 0) AS decimal(19,4)) AS ContractValue,
                   CAST(ISNULL(AVG(CASE WHEN p.Status = N'ACTIVE' THEN ISNULL(p.ProgressPercent, 0) END), 0) AS decimal(9,2)) AS AvgProgress,
                   SUM(CASE WHEN p.Status = N'ACTIVE' AND p.PlannedEndDate < @today AND ISNULL(p.ProgressPercent, 0) < 100 THEN 1 ELSE 0 END) AS Delayed
            FROM prj.Project p
            WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND p.IsDeleted = 0 AND p.Status <> N'CANCELLED' AND p.Id IN {InIds}
            """, new { tenantId, companyId, today, idList = Ids(projectIds) }))!;

    public async Task<IReadOnlyList<ProfitSnapshotLite>> LatestProfitSnapshotsAsync(long tenantId, long companyId, IReadOnlyCollection<long> projectIds, DateOnly today) =>
        projectIds.Count == 0 ? [] : (await QueryAsync<ProfitSnapshotLite>($"""
            -- with neither a budget nor any cost the "margin" is the whole revenue: that is no forecast, so it is left out (NULL)
            SELECT p.Id AS ProjectId, p.ProjectCode, p.ProjectName, s.SnapshotDate, s.RevenueAtCompletion,
                   CASE WHEN s.Budget > 0 OR s.EstimateAtCompletion > 0 THEN s.ProjectedProfit END AS ProjectedProfit,
                   CASE WHEN s.Budget > 0 OR s.EstimateAtCompletion > 0 THEN s.MarginPct END AS MarginPct,
                   CAST(CASE WHEN s.RevenueAtCompletion > 0 AND s.Budget > 0 THEN (s.RevenueAtCompletion - s.Budget) / s.RevenueAtCompletion * 100 END AS decimal(9,2)) AS BudgetedMarginPct,
                   o.MarginPct AS MarginPct30dAgo
            FROM prj.Project p
            CROSS APPLY (SELECT TOP (1) x.SnapshotDate, x.RevenueAtCompletion, x.ProjectedProfit, x.MarginPct, x.Budget, x.EstimateAtCompletion
                         FROM fin.ProfitSnapshot x WHERE x.ProjectId = p.Id ORDER BY x.SnapshotDate DESC) s
            OUTER APPLY (SELECT TOP (1) y.MarginPct FROM fin.ProfitSnapshot y
                         WHERE y.ProjectId = p.Id AND (y.Budget > 0 OR y.EstimateAtCompletion > 0) AND y.SnapshotDate <= DATEADD(day, -30, @today) ORDER BY y.SnapshotDate DESC) o
            WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND p.IsDeleted = 0 AND p.Status IN (N'ACTIVE', N'PLANNING', N'ON_HOLD')
              AND p.Id IN {InIds}
            """, new { tenantId, companyId, today, idList = Ids(projectIds) })).ToList();

    // ------------------------------------------------------------------ command
    public async Task<IReadOnlyList<CommandCandidate>> ProjectCandidatesAsync(long tenantId, long companyId, IReadOnlyCollection<long> projectIds) =>
        projectIds.Count == 0 ? [] : (await QueryAsync<CommandCandidate>($"""
            SELECT p.Id AS ProjectId, p.ProjectCode, p.ProjectName FROM prj.Project p
            WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND p.IsDeleted = 0 AND p.Status <> N'CANCELLED' AND p.Id IN {InIds}
            ORDER BY CASE p.Status WHEN N'ACTIVE' THEN 0 WHEN N'PLANNING' THEN 1 ELSE 2 END, p.ProjectCode
            """, new { tenantId, companyId, idList = Ids(projectIds) })).ToList();

    public Task<long> InsertCommandAsync(long tenantId, long companyId, long userId, string text, string intent, long? projectId, string? route, string outcome) =>
        ScalarAsync<long>("""
            INSERT intel.CommandLog (TenantId, CompanyId, UserId, CommandText, Intent, ProjectId, Route, Outcome)
            OUTPUT inserted.Id VALUES (@tenantId, @companyId, @userId, @text, @intent, @projectId, @route, @outcome)
            """, new { tenantId, companyId, userId, text, intent, projectId, route, outcome });

    public async Task<IReadOnlyList<CommandLogItem>> CommandHistoryAsync(long tenantId, long userId, int take) =>
        (await QueryAsync<CommandLogItem>("""
            SELECT TOP (@take) c.Id, c.CommandText, c.Intent, c.ProjectId, p.ProjectCode, c.Route, c.Outcome, c.CreatedAt
            FROM intel.CommandLog c LEFT JOIN prj.Project p ON p.Id = c.ProjectId
            WHERE c.TenantId = @tenantId AND c.UserId = @userId ORDER BY c.Id DESC
            """, new { tenantId, userId, take })).ToList();
}

/// <summary>ai.AutonomyPolicy – the tenant's autonomy matrix.</summary>
public sealed class AutonomyRepository(IDbSession db) : RepositoryBase(db), IAutonomyRepository
{
    public async Task<IReadOnlyList<AutonomyRuleRow>> ActiveRulesAsync(long tenantId) =>
        (await QueryAsync<AutonomyRuleRow>("SELECT AgentId, Domain, ToolCode, MaxLevel FROM ai.AutonomyPolicy WHERE TenantId = @tenantId AND IsActive = 1",
            new { tenantId })).ToList();

    private static readonly string Columns = $"""
        a.Id, a.AgentId, g.AgentCode, g.AgentName, a.Domain, a.ToolCode, a.MaxLevel, a.Note, a.IsActive, a.CreatedAt, u.FullName AS CreatedByName, a.UpdatedAt,
        {RowVersionB64("a.RowVersion")} AS RowVersion
        """;

    public async Task<IReadOnlyList<AutonomyPolicyDto>> ListAsync(long tenantId, bool includeInactive) =>
        (await QueryAsync<AutonomyPolicyDto>($"""
            SELECT {Columns} FROM ai.AutonomyPolicy a LEFT JOIN ai.Agent g ON g.Id = a.AgentId LEFT JOIN core.AppUser u ON u.Id = a.CreatedBy
            WHERE a.TenantId = @tenantId AND (@includeInactive = 1 OR a.IsActive = 1)
            ORDER BY a.IsActive DESC, g.AgentCode, a.Domain, a.ToolCode, a.Id
            """, new { tenantId, includeInactive })).ToList();

    public async Task<AutonomyPolicyDto?> GetAsync(long tenantId, long id) =>
        await FirstAsync<AutonomyPolicyDto?>($"""
            SELECT {Columns} FROM ai.AutonomyPolicy a LEFT JOIN ai.Agent g ON g.Id = a.AgentId LEFT JOIN core.AppUser u ON u.Id = a.CreatedBy
            WHERE a.TenantId = @tenantId AND a.Id = @id
            """, new { tenantId, id });

    public async Task<bool> DuplicateAsync(long tenantId, long? agentId, string? domain, string? toolCode, long? exceptId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM ai.AutonomyPolicy
            WHERE TenantId = @tenantId AND IsActive = 1 AND (@exceptId IS NULL OR Id <> @exceptId)
              AND ((AgentId IS NULL AND @agentId IS NULL) OR AgentId = @agentId)
              AND ((Domain IS NULL AND @domain IS NULL) OR Domain = @domain)
              AND ((ToolCode IS NULL AND @toolCode IS NULL) OR ToolCode = @toolCode)
            """, new { tenantId, agentId, domain, toolCode, exceptId }) > 0;

    public Task<long> InsertAsync(long tenantId, AutonomyPolicyInput i, long userId) => ScalarAsync<long>("""
        INSERT ai.AutonomyPolicy (TenantId, AgentId, Domain, ToolCode, MaxLevel, Note, CreatedBy)
        OUTPUT inserted.Id VALUES (@tenantId, @AgentId, @Domain, @ToolCode, @MaxLevel, @Note, @userId)
        """, new { tenantId, i.AgentId, i.Domain, i.ToolCode, i.MaxLevel, i.Note, userId });

    public async Task<bool> UpdateAsync(long tenantId, long id, AutonomyPolicyInput i, long userId, byte[] rowVersion) =>
        await ExecAsync("""
            UPDATE ai.AutonomyPolicy SET AgentId = @AgentId, Domain = @Domain, ToolCode = @ToolCode, MaxLevel = @MaxLevel, Note = @Note,
                   UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE TenantId = @tenantId AND Id = @id AND IsActive = 1 AND RowVersion = @rowVersion
            """, new { tenantId, id, i.AgentId, i.Domain, i.ToolCode, i.MaxLevel, i.Note, userId, rowVersion }) == 1;

    public async Task<bool> DeactivateAsync(long tenantId, long id, long userId, byte[]? rowVersion) =>
        await ExecAsync("""
            UPDATE ai.AutonomyPolicy SET IsActive = 0, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE TenantId = @tenantId AND Id = @id AND IsActive = 1 AND (@rowVersion IS NULL OR RowVersion = @rowVersion)
            """, new { tenantId, id, userId, rowVersion }) == 1;
}
