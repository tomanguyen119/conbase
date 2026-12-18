using Conbase.Application.Abstractions;
using Conbase.Domain;

namespace Conbase.Application.Workflow;

/// <summary>
/// Closes the pending request of a document that a business rule made obsolete (e.g. an exception to a bid floor that a new floor replaced).
/// Kept apart from <see cref="WorkflowService"/> so document handlers can use it without a dependency cycle (the engine depends on the handlers).
/// </summary>
public sealed class WorkflowObsoleteCanceller(IWorkflowRepository repo, ICurrentUser me, IDbSession db, IAuditService audit, IClock clock,
    INotificationService notifications)
{
    /// <summary>
    /// Runs inside the caller's transaction and does not call the document handler – the caller has already set the document's own status.
    /// Open tasks are cancelled and the history records why; the submitter is notified.
    /// </summary>
    public async Task CancelAsync(string documentType, long documentId, string reason)
    {
        if (db.Transaction is null) throw new InvalidOperationException("WorkflowObsoleteCanceller.CancelAsync must run inside a transaction.");
        if (await repo.FindLatestInstanceIdAsync(me.TenantId, documentType, documentId) is not { } id) return;
        var instance = await repo.GetInstanceForUpdateAsync(me.TenantId, id);
        if (instance is null || instance.Status != WorkflowStatus.Pending) return;
        await repo.CancelPendingTasksAsync(id, WorkflowStatus.Cancelled, me.UserId);
        await repo.UpdateInstanceAsync(id, instance.CurrentStepNo, WorkflowStatus.Cancelled, clock.UtcNow, me.UserId);
        await repo.InsertHistoryAsync(me.TenantId, id, null, WorkflowActions.Cancel, me.UserId, reason);
        await audit.WriteAsync("CANCEL_OBSOLETE", "wf.WorkflowInstance", id, instance, new { reason });
        await notifications.NotifyAsync(me.TenantId, [instance.SubmittedBy], "APPROVAL", $"Đã đóng yêu cầu phê duyệt: {instance.Title}", reason,
            instance.DocumentType, instance.DocumentId);
    }

}
