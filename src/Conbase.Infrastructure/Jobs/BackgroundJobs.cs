using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Mail;
using Conbase.Infrastructure.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Conbase.Infrastructure.Jobs;

public sealed class SmtpOptions
{
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public bool EnableSsl { get; set; } = true;
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string From { get; set; } = "no-reply@conbase.local";
    /// <summary>Development only: security mails (codes, reset links) are written as .eml files here instead of being sent.</summary>
    public string? PickupDirectory { get; set; }
}

public sealed class JobOptions
{
    /// <summary>Waits between iterations; returns false when the host is stopping (graceful exit, no crash on shutdown).</summary>
    internal static async Task<bool> DelayAsync(TimeSpan delay, CancellationToken ct)
    {
        try { await Task.Delay(delay, ct); return true; }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return false; }
    }

    public bool Enabled { get; set; } = true;
    public int IntervalSeconds { get; set; } = 60;
}

/// <summary>Sends queued e-mails (core.OutboxMessage) with retry/back-off. Without SMTP configuration messages stay PENDING – never reported as sent.</summary>
public sealed class OutboxDispatcher(DatabaseOptions db, SmtpOptions smtp, JobOptions job, ILogger<OutboxDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!job.Enabled) return;
        if (string.IsNullOrWhiteSpace(smtp.Host))
        {
            logger.LogWarning("Smtp:Host is not configured – outbound e-mails remain queued (core.OutboxMessage, Status=PENDING).");
            return;
        }
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await DispatchBatchAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "Outbox dispatch failed"); }
            if (!await JobOptions.DelayAsync(TimeSpan.FromSeconds(job.IntervalSeconds), stoppingToken)) return;
        }
    }

    public sealed record OutboxEmail(long Id, string Recipient, string? Subject, string Body, int Attempts);

    /// <summary>
    /// A B-06: claims a batch of due e-mails in one statement – rows locked by another dispatcher are skipped (UPDLOCK + READPAST), and each
    /// claimed row is leased for 5 minutes (NextAttemptAt) so no other instance picks it up while it is being sent. Sending then sets SENT, or
    /// the retry time. A dispatcher that dies mid-batch leaves its rows PENDING: they are retried once the lease expires.
    /// <paramref name="tenantId"/> narrows the claim to one tenant (tests); SQL Server 2014 compatible.
    /// </summary>
    public static async Task<IReadOnlyList<OutboxEmail>> ClaimEmailBatchAsync(SqlConnection conn, int size, long? tenantId = null, SqlTransaction? tx = null) =>
        (await conn.QueryAsync<OutboxEmail>("""
            WITH due AS (
                SELECT TOP (@size) Id, Recipient, Subject, Body, Attempts, NextAttemptAt FROM core.OutboxMessage WITH (UPDLOCK, READPAST, ROWLOCK)
                WHERE Status = N'PENDING' AND Channel = N'EMAIL' AND (NextAttemptAt IS NULL OR NextAttemptAt <= sysutcdatetime())
                  AND (@tenantId IS NULL OR TenantId = @tenantId)
                ORDER BY Id)
            UPDATE due SET NextAttemptAt = DATEADD(MINUTE, 5, sysutcdatetime())
            OUTPUT inserted.Id, inserted.Recipient, inserted.Subject, inserted.Body, inserted.Attempts;
            """, new { size, tenantId }, tx)).OrderBy(m => m.Id).ToList();

    private async Task DispatchBatchAsync(CancellationToken ct)
    {
        await using var conn = new SqlConnection(db.ConnectionString);
        await conn.OpenAsync(ct);
        var batch = await ClaimEmailBatchAsync(conn, 50); // A B-06: claimed, so a second instance never sends the same message
        using var client = new SmtpClient(smtp.Host, smtp.Port) { EnableSsl = smtp.EnableSsl };
        if (!string.IsNullOrEmpty(smtp.UserName)) client.Credentials = new NetworkCredential(smtp.UserName, smtp.Password);
        foreach (var m in batch)
        {
            try
            {
                using var mail = new MailMessage(smtp.From, m.Recipient, m.Subject ?? "", m.Body) { IsBodyHtml = false }; // bodies are plain text that contains user data
                await client.SendMailAsync(mail, ct);
                await conn.ExecuteAsync("UPDATE core.OutboxMessage SET Status = N'SENT', SentAt = sysutcdatetime(), Attempts = Attempts + 1 WHERE Id = @Id", new { m.Id });
            }
            catch (Exception ex) when (ex is SmtpException or InvalidOperationException or FormatException)
            {
                var attempts = m.Attempts + 1;
                await conn.ExecuteAsync("""
                    UPDATE core.OutboxMessage SET Attempts = @attempts, LastError = LEFT(@err, 2000),
                        Status = CASE WHEN @attempts >= 5 THEN N'FAILED' ELSE N'PENDING' END,
                        NextAttemptAt = DATEADD(MINUTE, POWER(2, @attempts), sysutcdatetime())
                    WHERE Id = @Id
                    """, new { m.Id, attempts, err = ex.Message });
            }
        }
    }
}

/// <summary>SLA monitor: reminds approvers of overdue workflow tasks (max 3 reminders, at most every 4 hours).</summary>
public sealed class WorkflowSlaMonitor(DatabaseOptions db, JobOptions job, ILogger<WorkflowSlaMonitor> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!job.Enabled) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "Workflow SLA monitor failed"); }
            if (!await JobOptions.DelayAsync(TimeSpan.FromSeconds(Math.Max(job.IntervalSeconds, 60)), stoppingToken)) return;
        }
    }

    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        await using var conn = new SqlConnection(db.ConnectionString);
        await conn.OpenAsync(ct);
        return await conn.ExecuteAsync("""
            DECLARE @due TABLE (TaskId bigint, TenantId bigint, Assignee bigint, Title nvarchar(255), InstanceId bigint);
            UPDATE TOP (500) t SET ReminderCount = t.ReminderCount + 1, UpdatedAt = sysutcdatetime()
            OUTPUT inserted.Id, inserted.TenantId, inserted.AssigneeUserId, i.Title, inserted.InstanceId INTO @due
            FROM wf.WorkflowTask t JOIN wf.WorkflowInstance i ON i.Id = t.InstanceId
            WHERE t.Status = N'PENDING' AND i.Status = N'PENDING' AND t.DueAt < sysutcdatetime() AND t.ReminderCount < 3
              AND (t.UpdatedAt IS NULL OR t.UpdatedAt < DATEADD(HOUR, -4, sysutcdatetime()));
            INSERT core.Notification(TenantId, UserId, Category, Title, EntityName, EntityId)
            SELECT TenantId, Assignee, N'APPROVAL', LEFT(N'Quá hạn phê duyệt: ' + ISNULL(Title, N''), 255), N'wf.WorkflowInstance', InstanceId FROM @due;
            INSERT wf.WorkflowHistory(TenantId, InstanceId, TaskId, Action, Comment)
            SELECT TenantId, InstanceId, TaskId, N'REMIND', N'Nhắc việc tự động (quá SLA)' FROM @due;
            """) + await EscalateAsync(conn);
    }

    /// <summary>
    /// Escalation: a task still pending one more SLA period after its due date (i.e. 2 × SLA after it was assigned) is escalated once
    /// to the step's EscalateToRoleId – those users are notified and the history records ESCALATE. The task itself stays with its
    /// approver (escalation informs, it never approves on anyone's behalf).
    /// </summary>
    public static Task<int> EscalateAsync(SqlConnection conn) =>
        conn.ExecuteAsync("""
            DECLARE @esc TABLE (TaskId bigint, TenantId bigint, CompanyId bigint, RoleId bigint, Assignee bigint, SubmittedBy bigint, Title nvarchar(255), InstanceId bigint);
            UPDATE TOP (500) t SET EscalatedAt = sysutcdatetime()
            OUTPUT inserted.Id, inserted.TenantId, i.CompanyId, s.EscalateToRoleId, inserted.AssigneeUserId, i.SubmittedBy, i.Title, inserted.InstanceId INTO @esc
            FROM wf.WorkflowTask t JOIN wf.WorkflowInstance i ON i.Id = t.InstanceId JOIN wf.WorkflowStep s ON s.Id = t.StepId
            WHERE t.Status = N'PENDING' AND i.Status = N'PENDING' AND t.EscalatedAt IS NULL AND s.EscalateToRoleId IS NOT NULL AND s.SlaHours IS NOT NULL
              AND t.DueAt < DATEADD(HOUR, -s.SlaHours, sysutcdatetime());
            -- one notification per escalation user and document (a step with several approvers escalates as one), never to a current
            -- approver of that document or to its submitter
            INSERT core.Notification(TenantId, UserId, Category, Title, Body, EntityName, EntityId)
            SELECT DISTINCT e.TenantId, u.Id, N'APPROVAL', LEFT(N'Leo thang phê duyệt quá hạn: ' + ISNULL(e.Title, N''), 255),
                   N'Phê duyệt đã quá 2 lần thời hạn SLA – cần đôn đốc người duyệt.', N'wf.WorkflowInstance', e.InstanceId
            FROM @esc e
            JOIN core.RoleAssignment a ON a.TenantId = e.TenantId AND a.RoleId = e.RoleId AND a.IsDeleted = 0
                 AND (a.ValidFrom IS NULL OR a.ValidFrom <= CAST(sysutcdatetime() AS date)) AND (a.ValidTo IS NULL OR a.ValidTo >= CAST(sysutcdatetime() AS date))
            LEFT JOIN core.UserGroupMember gm ON gm.GroupId = a.GroupId
            JOIN core.AppUser u ON u.Id = COALESCE(a.UserId, gm.UserId) AND u.IsDeleted = 0 AND u.Status = N'ACTIVE' AND u.IsLocked = 0 AND u.UserType = N'INTERNAL'
            WHERE u.Id <> e.SubmittedBy
              AND NOT EXISTS (SELECT 1 FROM @esc x WHERE x.InstanceId = e.InstanceId AND x.Assignee = u.Id)
              AND NOT EXISTS (SELECT 1 FROM wf.WorkflowTask pt WHERE pt.InstanceId = e.InstanceId AND pt.Status = N'PENDING' AND pt.AssigneeUserId = u.Id)
              AND EXISTS (SELECT 1 FROM core.UserCompany uc WHERE uc.UserId = u.Id AND uc.CompanyId = e.CompanyId);
            INSERT wf.WorkflowHistory(TenantId, InstanceId, TaskId, Action, Comment)
            SELECT TenantId, InstanceId, MIN(TaskId), N'ESCALATE', N'Leo thang tự động (quá 2 lần SLA)' FROM @esc GROUP BY TenantId, InstanceId;
            """);
}

/// <summary>
/// Runs the HrOnline directory sync for every tenant whose endpoint is due (SyncIntervalMinutes elapsed since LastSyncAt).
/// Each tenant runs in its own DI scope under a <see cref="Conbase.Application.Abstractions.SystemActor"/>, so no request user is
/// borrowed and every write is audited as the system. A failure in one tenant never stops the others.
/// </summary>
public sealed class HrOnlineSyncScheduler(IServiceScopeFactory scopes, JobOptions job, ILogger<HrOnlineSyncScheduler> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!job.Enabled) return;
        if (!await JobOptions.DelayAsync(TimeSpan.FromSeconds(30), stoppingToken)) return; // let migrations/bootstrap finish first
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "HrOnline scheduler failed"); }
            if (!await JobOptions.DelayAsync(TimeSpan.FromSeconds(Math.Max(job.IntervalSeconds, 60)), stoppingToken)) return;
        }
    }

    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        IReadOnlyList<Conbase.Application.Integrations.DueEndpoint> due;
        using (var scope = scopes.CreateScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<Conbase.Application.Integrations.IHrOnlineRepository>();
            var clock = scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.IClock>();
            due = await repo.DueEndpointsAsync(clock.UtcNow);
        }
        var ran = 0;
        foreach (var ep in due)
        {
            ct.ThrowIfCancellationRequested();
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(ep.TenantId, ep.CompanyId);
            try
            {
                await scope.ServiceProvider.GetRequiredService<Conbase.Application.Integrations.HrOnlineService>().RunDirectoryAsync("SCHEDULE");
                ran++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "HrOnline scheduled sync failed for tenant {TenantId}", ep.TenantId);
            }
        }
        return ran;
    }
}

/// <summary>
/// Bank connections with a schedule: every 15 minutes, fetches each active connection whose interval has elapsed (BankConnectionService), one
/// connection per DI scope under the system identity of its company. A failure is recorded on the connection's run history and never stops the others.
/// Connections without an interval are only fetched by hand.
/// </summary>
public sealed class BankConnectionScheduler(IServiceScopeFactory scopes, JobOptions job, ILogger<BankConnectionScheduler> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!job.Enabled) return;
        if (!await JobOptions.DelayAsync(TimeSpan.FromMinutes(2), stoppingToken)) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "Bank connection scheduler failed"); }
            if (!await JobOptions.DelayAsync(Interval, stoppingToken)) return;
        }
    }

    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        IReadOnlyList<Conbase.Application.Finance.DueBankConnection> due;
        using (var scope = scopes.CreateScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<Conbase.Application.Finance.IBankConnectionRepository>();
            var clock = scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.IClock>();
            due = await repo.DueAsync(clock.UtcNow);
        }
        var ran = 0;
        foreach (var c in due)
        {
            ct.ThrowIfCancellationRequested();
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(c.TenantId, c.CompanyId);
            try
            {
                await scope.ServiceProvider.GetRequiredService<Conbase.Application.Finance.BankConnectionService>().RunScheduledAsync(c.Id);
                ran++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Scheduled bank fetch failed for connection {ConnectionId} (tenant {TenantId})", c.Id, c.TenantId);
            }
        }
        return ran;
    }
}

/// <summary>
/// General ledger: every 5 minutes, each company that enabled automatic posting gets the entries of its new / cancelled documents. Runs per company
/// in its own scope as the anonymous system actor; nothing runs for a company that has not enabled the ledger (never on migrate).
/// </summary>
public sealed class GlPostingScheduler(IServiceScopeFactory scopes, JobOptions job, ILogger<GlPostingScheduler> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!job.Enabled) return;
        if (!await JobOptions.DelayAsync(TimeSpan.FromMinutes(3), stoppingToken)) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "General ledger scheduler failed"); }
            if (!await JobOptions.DelayAsync(Interval, stoppingToken)) return;
        }
    }

    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        IReadOnlyList<Conbase.Application.Accounting.GlEnabledCompany> companies;
        using (var scope = scopes.CreateScope())
            companies = await scope.ServiceProvider.GetRequiredService<Conbase.Application.Accounting.IGlRepository>().EnabledCompaniesAsync();
        var ran = 0;
        foreach (var c in companies)
        {
            ct.ThrowIfCancellationRequested();
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(c.TenantId, c.CompanyId);
            try
            {
                if (await scope.ServiceProvider.GetRequiredService<Conbase.Application.Accounting.GlService>().RunScheduledAsync() is not null) ran++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Scheduled ledger posting failed for company {CompanyId} (tenant {TenantId})", c.CompanyId, c.TenantId);
            }
        }
        return ran;
    }
}

/// <summary>
/// Cost Intelligence: every 6 hours each ACTIVE project gets its daily profit snapshot (once per day) and an anomaly scan. Runs per project in its own
/// scope as the anonymous system actor, so a failure in one tenant never stops the others and no user permission is borrowed.
/// </summary>
/// <summary>
/// S2: daily contract reminders – open obligations entering their 7-day window or overdue, contract events whose notice deadline is near or passed,
/// and bank guarantees 30 / 7 days before expiry or past expiry while still open (GuaranteeService).
/// Runs once per company under the system identity of that company; each reminder is sent at most twice (before the deadline, once overdue).
/// </summary>
public sealed class ContractReminderScheduler(IServiceScopeFactory scopes, JobOptions job, ILogger<ContractReminderScheduler> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(12);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!job.Enabled) return;
        if (!await JobOptions.DelayAsync(TimeSpan.FromMinutes(3), stoppingToken)) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "Contract reminder scheduler failed"); }
            if (!await JobOptions.DelayAsync(Interval, stoppingToken)) return;
        }
    }

    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        IReadOnlyList<(long TenantId, long CompanyId)> companies;
        using (var scope = scopes.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(0, 0);
            companies = await scope.ServiceProvider.GetRequiredService<Conbase.Application.Contracts.ContractObligationService>().ActiveCompaniesAsync();
        }
        var sent = 0;
        foreach (var (tenantId, companyId) in companies)
        {
            ct.ThrowIfCancellationRequested();
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(tenantId, companyId);
            try
            {
                var db = scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.IDbSession>();
                var svc = scope.ServiceProvider.GetRequiredService<Conbase.Application.Contracts.ContractObligationService>();
                var (o, n) = await db.InTransactionAsync(() => svc.RunRemindersAsync());
                var guarantees = scope.ServiceProvider.GetRequiredService<Conbase.Application.Contracts.GuaranteeService>();
                sent += o + n + await db.InTransactionAsync(() => guarantees.RunRemindersAsync());
                // D6-03: warranty period of a confirmed handover ended → remind to release the WARRANTY guarantees still active
                var handovers = scope.ServiceProvider.GetRequiredService<Conbase.Application.Projects.HandoverService>();
                sent += await db.InTransactionAsync(() => handovers.RunWarrantyRemindersAsync());
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Contract reminders failed for company {CompanyId} (tenant {TenantId})", companyId, tenantId);
            }
        }
        return sent;
    }
}

/// <summary>
/// V050: twice a day, reminds the person responsible for each scheduled cash fund when its periodic count comes due and once more when it is overdue
/// (CashCountScheduleService). Runs once per company under the system identity of that company.
/// </summary>
public sealed class CashCountReminderScheduler(IServiceScopeFactory scopes, JobOptions job, ILogger<CashCountReminderScheduler> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(12);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!job.Enabled) return;
        if (!await JobOptions.DelayAsync(TimeSpan.FromMinutes(4), stoppingToken)) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "Cash count reminder scheduler failed"); }
            if (!await JobOptions.DelayAsync(Interval, stoppingToken)) return;
        }
    }

    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        IReadOnlyList<(long TenantId, long CompanyId)> companies;
        using (var scope = scopes.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(0, 0);
            companies = await scope.ServiceProvider.GetRequiredService<Conbase.Application.Finance.CashCountScheduleService>().ActiveCompaniesAsync();
        }
        var sent = 0;
        foreach (var (tenantId, companyId) in companies)
        {
            ct.ThrowIfCancellationRequested();
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(tenantId, companyId);
            try
            {
                var db = scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.IDbSession>();
                var svc = scope.ServiceProvider.GetRequiredService<Conbase.Application.Finance.CashCountScheduleService>();
                sent += await db.InTransactionAsync(() => svc.RunRemindersAsync());
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Cash count reminders failed for company {CompanyId} (tenant {TenantId})", companyId, tenantId);
            }
        }
        return sent;
    }
}

/// <summary>S4: every 6 hours, reminds tender owners 7/3/1 days before the submission deadline (one Tender.DeadlineApproaching event per threshold).</summary>
public sealed class TenderDeadlineScheduler(IServiceScopeFactory scopes, JobOptions job, ILogger<TenderDeadlineScheduler> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(6);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!job.Enabled) return;
        if (!await JobOptions.DelayAsync(TimeSpan.FromMinutes(5), stoppingToken)) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "Tender deadline reminder failed"); }
            if (!await JobOptions.DelayAsync(Interval, stoppingToken)) return;
        }
    }

    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        IReadOnlyList<(long TenantId, long CompanyId)> companies;
        using (var scope = scopes.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(0, 0);
            companies = await scope.ServiceProvider.GetRequiredService<Conbase.Application.Tenders.TenderDeadlineService>().ActiveCompaniesAsync();
        }
        var published = 0;
        foreach (var (tenantId, companyId) in companies)
        {
            ct.ThrowIfCancellationRequested();
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(tenantId, companyId);
            try
            {
                var db = scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.IDbSession>();
                var svc = scope.ServiceProvider.GetRequiredService<Conbase.Application.Tenders.TenderDeadlineService>();
                published += (await db.InTransactionAsync(() => svc.RunAsync())).Published;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Tender deadline reminder failed for company {CompanyId} (tenant {TenantId})", companyId, tenantId);
            }
        }
        return published;
    }
}

/// <summary>S3: twice a day, forecasts 90 days per company and raises Cashflow.ShortfallForecast once per expected first shortfall date.</summary>
public sealed class CashflowWatchScheduler(IServiceScopeFactory scopes, JobOptions job, ILogger<CashflowWatchScheduler> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(12);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!job.Enabled) return;
        if (!await JobOptions.DelayAsync(TimeSpan.FromMinutes(4), stoppingToken)) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "Cashflow watch failed"); }
            if (!await JobOptions.DelayAsync(Interval, stoppingToken)) return;
        }
    }

    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        IReadOnlyList<(long TenantId, long CompanyId)> companies;
        using (var scope = scopes.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(0, 0);
            companies = await scope.ServiceProvider.GetRequiredService<Conbase.Application.Finance.CashflowService>().ActiveCompaniesAsync();
        }
        var published = 0;
        foreach (var (tenantId, companyId) in companies)
        {
            ct.ThrowIfCancellationRequested();
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(tenantId, companyId);
            try
            {
                var db = scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.IDbSession>();
                var svc = scope.ServiceProvider.GetRequiredService<Conbase.Application.Finance.CashflowService>();
                var r = await db.InTransactionAsync(() => svc.RunWatchAsync());
                if (r.Published) published++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Cashflow watch failed for company {CompanyId} (tenant {TenantId})", companyId, tenantId);
            }
        }
        return published;
    }
}

/// <summary>S6: once a day, recomputes the benchmark data set of every company whose current data set is older than today.</summary>
public sealed class BenchmarkScheduler(IServiceScopeFactory scopes, JobOptions job, ILogger<BenchmarkScheduler> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(6);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!job.Enabled) return;
        if (!await JobOptions.DelayAsync(TimeSpan.FromMinutes(6), stoppingToken)) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "Benchmark scheduler failed"); }
            if (!await JobOptions.DelayAsync(Interval, stoppingToken)) return;
        }
    }

    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        IReadOnlyList<(long TenantId, long CompanyId)> companies;
        using (var scope = scopes.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(0, 0);
            companies = await scope.ServiceProvider.GetRequiredService<Conbase.Application.Benchmark.BenchmarkService>().CompaniesDueAsync();
        }
        var ran = 0;
        foreach (var (tenantId, companyId) in companies)
        {
            ct.ThrowIfCancellationRequested();
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(tenantId, companyId);
            try
            {
                await scope.ServiceProvider.GetRequiredService<Conbase.Application.Benchmark.BenchmarkService>().RunScheduledAsync();
                ran++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Benchmark computation failed for company {CompanyId} (tenant {TenantId})", companyId, tenantId);
            }
        }
        return ran;
    }
}

/// <summary>
/// S7: takes new material issues / returns and equipment fuel logs into the carbon activity data of every company that has carbon sources, then
/// recalculates (a missing factor stays "not calculated"). Runs as the anonymous system actor of each company.
/// </summary>
public sealed class CarbonScheduler(IServiceScopeFactory scopes, JobOptions job, ILogger<CarbonScheduler> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(12);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!job.Enabled) return;
        if (!await JobOptions.DelayAsync(TimeSpan.FromMinutes(8), stoppingToken)) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "Carbon scheduler failed"); }
            if (!await JobOptions.DelayAsync(Interval, stoppingToken)) return;
        }
    }

    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        IReadOnlyList<(long TenantId, long CompanyId)> companies;
        using (var scope = scopes.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(0, 0);
            companies = await scope.ServiceProvider.GetRequiredService<Conbase.Application.Carbon.CarbonService>().CompaniesAsync();
        }
        var ran = 0;
        foreach (var (tenantId, companyId) in companies)
        {
            ct.ThrowIfCancellationRequested();
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(tenantId, companyId);
            try
            {
                await scope.ServiceProvider.GetRequiredService<Conbase.Application.Carbon.CarbonService>().RunScheduledAsync();
                ran++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Carbon synchronisation failed for company {CompanyId} (tenant {TenantId})", companyId, tenantId);
            }
        }
        return ran;
    }
}

public sealed class CostIntelligenceScheduler(IServiceScopeFactory scopes, JobOptions job, ILogger<CostIntelligenceScheduler> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(6);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!job.Enabled) return;
        if (!await JobOptions.DelayAsync(TimeSpan.FromMinutes(2), stoppingToken)) return; // let migrations/bootstrap finish first
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "Cost intelligence scheduler failed"); }
            if (!await JobOptions.DelayAsync(Interval, stoppingToken)) return;
        }
    }

    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        IReadOnlyList<Conbase.Application.Finance.ProjectRef> projects;
        using (var scope = scopes.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(0, 0);
            projects = await scope.ServiceProvider.GetRequiredService<Conbase.Application.Finance.CostIntelligenceService>().ActiveProjectsAsync();
        }
        var ran = 0;
        foreach (var p in projects)
        {
            ct.ThrowIfCancellationRequested();
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(p.TenantId, p.CompanyId);
            try
            {
                await scope.ServiceProvider.GetRequiredService<Conbase.Application.Finance.CostIntelligenceService>().RunScheduledAsync(p);
                ran++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Cost intelligence run failed for project {ProjectId} (tenant {TenantId})", p.ProjectId, p.TenantId);
            }
        }
        return ran;
    }
}

/// <summary>
/// AI OS worker: dispatches business events to subscribed agents/workflows, starts scheduled workflows, resumes runs whose approvals were decided
/// and executes queued runs. The tool registry is synchronised from code at start-up.
/// </summary>
public sealed class AiOsWorker(JobOptions job, Conbase.Application.AiOs.AiOsOptions options,
    Conbase.Application.AiOs.AiOrchestrator orchestrator, Conbase.Application.AiOs.AiEventDispatcher dispatcher, ILogger<AiOsWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!job.Enabled) return;
        if (!await JobOptions.DelayAsync(TimeSpan.FromSeconds(20), stoppingToken)) return; // let migrations/bootstrap finish first
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "AI OS worker failed"); }
            if (!await JobOptions.DelayAsync(TimeSpan.FromSeconds(Math.Max(options.WorkerIntervalSeconds, 2)), stoppingToken)) return;
        }
    }

    /// <summary>One full cycle; returns the number of runs executed.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        await dispatcher.DispatchAsync(ct);
        await dispatcher.ScheduleAsync(ct);
        await orchestrator.ResumeWaitingAsync(ct);
        return await orchestrator.RunQueuedAsync(50, ct);
    }
}

/// <summary>Emits time-based business events (stock below minimum, contracts expiring, payables due, overdue approvals, budget overruns).</summary>
public sealed class AiEventScanner(JobOptions job, Conbase.Application.AiOs.AiOsOptions options, Conbase.Application.AiOs.AiEventDispatcher dispatcher,
    ILogger<AiEventScanner> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!job.Enabled) return;
        if (!await JobOptions.DelayAsync(TimeSpan.FromSeconds(60), stoppingToken)) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await dispatcher.ScanAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "AI event scanner failed"); }
            if (!await JobOptions.DelayAsync(TimeSpan.FromMinutes(Math.Max(options.ScannerIntervalMinutes, 5)), stoppingToken)) return;
        }
    }
}

/// <summary>
/// S5 – processes uploaded IFC versions outside the HTTP request: claims one queued job at a time (UPDLOCK/READPAST, so several API instances can
/// run it), parses the file as a stream and bulk-writes elements and properties. A crash leaves the job RUNNING with an expiring lock; it is claimed
/// again until the attempt limit, then fails with a message.
/// </summary>
public sealed class BimProcessingWorker(IServiceScopeFactory scopes, JobOptions job, Conbase.Application.Bim.BimOptions options,
    ILogger<BimProcessingWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!job.Enabled) return;
        if (!await JobOptions.DelayAsync(TimeSpan.FromSeconds(15), stoppingToken)) return; // let migrations/bootstrap finish first
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "BIM processing worker failed"); }
            if (!await JobOptions.DelayAsync(TimeSpan.FromSeconds(Math.Max(options.WorkerIntervalSeconds, 1)), stoppingToken)) return;
        }
    }

    /// <summary>Processes queued versions until none is due (or <paramref name="max"/> were handled). Returns how many were handled.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct, int max = 20)
    {
        var handled = 0;
        while (handled < max)
        {
            ct.ThrowIfCancellationRequested();
            Conbase.Application.Bim.JobClaim? claim;
            using (var scope = scopes.CreateScope())
            {
                scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(0, 0);
                claim = await scope.ServiceProvider.GetRequiredService<Conbase.Application.Bim.IBimRepository>()
                    .ClaimNextJobAsync(options.LockMinutes, options.MaxAttempts);
            }
            if (claim is null) break;
            using (var scope = scopes.CreateScope())
            {
                scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(claim.TenantId, claim.CompanyId);
                try
                {
                    var outcome = await scope.ServiceProvider.GetRequiredService<Conbase.Application.Bim.BimProcessingService>().ProcessAsync(claim, ct);
                    logger.LogInformation("BIM version {VersionId}: {Status} ({Elements} elements)", claim.VersionId, outcome.Status, outcome.Elements);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // the lock expires and the job is claimed again (or failed for good once the attempt limit is reached)
                    logger.LogError(ex, "BIM processing failed for version {VersionId} (tenant {TenantId})", claim.VersionId, claim.TenantId);
                }
            }
            handled++;
        }
        return handled;
    }
}

/// <summary>
/// S9: drives the Unified Intelligence worker – every few minutes it consumes risk-relevant business events into the refresh queue and recomputes
/// the queued projects; once a day it writes a scheduled snapshot for every active project so trends exist even when nothing was published.
/// </summary>
public sealed class IntelligenceScheduler(Conbase.Application.Intelligence.IntelligenceWorker worker, JobOptions job, ILogger<IntelligenceScheduler> logger)
    : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);
    private DateOnly _lastDaily;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!job.Enabled) return;
        if (!await JobOptions.DelayAsync(TimeSpan.FromMinutes(3), stoppingToken)) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await worker.RunOnceAsync(stoppingToken);
                var today = DateOnly.FromDateTime(DateTime.UtcNow);
                if (today != _lastDaily)
                {
                    await worker.RunDailyAsync(stoppingToken);
                    _lastDaily = today;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "Unified intelligence scheduler failed"); }
            if (!await JobOptions.DelayAsync(Interval, stoppingToken)) return;
        }
    }
}

/// <summary>
/// Report distribution: starts the schedules that are due, then produces queued export files – each one in its own scope acting AS the person
/// who receives it (rights and project scope read from the database now), so no file ever holds more than its recipient may see – and finally
/// closes the schedule runs whose files are all done. Every 30 seconds by default (Jobs:IntervalSeconds caps it).
/// </summary>
public sealed class ReportDistributionWorker(IServiceScopeFactory scopes, JobOptions job, ILogger<ReportDistributionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!job.Enabled) return;
        if (!await JobOptions.DelayAsync(TimeSpan.FromSeconds(20), stoppingToken)) return; // let migrations/bootstrap finish first
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "Report distribution worker failed"); }
            if (!await JobOptions.DelayAsync(TimeSpan.FromSeconds(Math.Clamp(job.IntervalSeconds, 5, 30)), stoppingToken)) return;
        }
    }

    /// <summary>One pass: due schedules → queued files (up to <paramref name="maxJobs"/>) → finished runs. Returns the number of files handled.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct, int maxJobs = 50)
    {
        using (var scope = scopes.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(0, 0);
            await scope.ServiceProvider.GetRequiredService<Conbase.Application.Analytics.Semantic.ReportDistributionProcessor>().StartDueSchedulesAsync(ct);
        }
        var handled = 0;
        while (handled < maxJobs)
        {
            IReadOnlyList<Conbase.Application.Analytics.Semantic.ClaimedExportJob> claimed;
            using (var scope = scopes.CreateScope())
            {
                scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(0, 0);
                claimed = await scope.ServiceProvider.GetRequiredService<Conbase.Application.Analytics.Semantic.IStudioDistributionRepository>()
                    .ClaimExportJobsAsync(Math.Min(10, maxJobs - handled));
            }
            if (claimed.Count == 0) break;
            foreach (var c in claimed)
            {
                ct.ThrowIfCancellationRequested();
                using var scope = scopes.CreateScope();
                scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActAsRecipient(c.TenantId, c.CompanyId, c.UserId, c.IsTenantAdmin);
                try
                {
                    var status = await scope.ServiceProvider.GetRequiredService<Conbase.Application.Analytics.Semantic.ReportDistributionProcessor>()
                        .ProcessJobAsync(c.Id, ct);
                    logger.LogInformation("Report export {JobId} for user {UserId}: {Status}", c.Id, c.UserId, status);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Report export {JobId} failed", c.Id);
                }
                handled++;
            }
        }
        using (var scope = scopes.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(0, 0);
            await scope.ServiceProvider.GetRequiredService<Conbase.Application.Analytics.Semantic.ReportDistributionProcessor>().FinalizeRunsAsync(ct);
        }
        return handled;
    }
}

/// <summary>
/// Task reminders and overdue notices (Work Management). Runs every 15 minutes; each notice has a de-duplication key, so a rerun after a crash
/// never sends the same notice twice.
/// </summary>
public sealed class TaskReminderScheduler(IServiceScopeFactory scopes, JobOptions job, ILogger<TaskReminderScheduler> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!job.Enabled) return;
        if (!await JobOptions.DelayAsync(TimeSpan.FromMinutes(2), stoppingToken)) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "Task reminder scheduler failed"); }
            if (!await JobOptions.DelayAsync(Interval, stoppingToken)) return;
        }
    }

    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        IReadOnlyList<(long TenantId, long CompanyId)> companies;
        using (var scope = scopes.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(0, 0);
            companies = await scope.ServiceProvider.GetRequiredService<Conbase.Application.Work.WorkTaskService>().ReminderCompaniesAsync();
        }
        var sent = 0;
        foreach (var (tenantId, companyId) in companies)
        {
            ct.ThrowIfCancellationRequested();
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.SystemActor>().ActFor(tenantId, companyId);
            try
            {
                var db = scope.ServiceProvider.GetRequiredService<Conbase.Application.Abstractions.IDbSession>();
                var svc = scope.ServiceProvider.GetRequiredService<Conbase.Application.Work.WorkTaskService>();
                sent += await db.InTransactionAsync(() => svc.RunRemindersAsync());
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Task reminders failed for company {CompanyId} (tenant {TenantId})", companyId, tenantId);
            }
        }
        return sent;
    }
}
