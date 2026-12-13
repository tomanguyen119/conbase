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

    private async Task DispatchBatchAsync(CancellationToken ct)
    {
        await using var conn = new SqlConnection(db.ConnectionString);
        await conn.OpenAsync(ct);
        var batch = await conn.QueryAsync<(long Id, string Recipient, string? Subject, string Body, int Attempts)>("""
            SELECT TOP 50 Id, Recipient, Subject, Body, Attempts FROM core.OutboxMessage
            WHERE Status = N'PENDING' AND Channel = N'EMAIL' AND (NextAttemptAt IS NULL OR NextAttemptAt <= sysutcdatetime()) ORDER BY Id
            """);
        using var client = new SmtpClient(smtp.Host, smtp.Port) { EnableSsl = smtp.EnableSsl };
        if (!string.IsNullOrEmpty(smtp.UserName)) client.Credentials = new NetworkCredential(smtp.UserName, smtp.Password);
        foreach (var m in batch)
        {
            try
            {
                using var mail = new MailMessage(smtp.From, m.Recipient, m.Subject ?? "", m.Body) { IsBodyHtml = true };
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
            """);
    }
}
