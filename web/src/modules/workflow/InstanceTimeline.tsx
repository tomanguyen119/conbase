import { CheckCircle2, CircleDot, Clock, CornerUpLeft, Send, XCircle, Ban, UserCheck, Bell, SkipForward, Undo2, Megaphone } from 'lucide-react';
import { WorkflowStatusBadge } from '../../components/StatusBadge';
import { cx } from '../../design-system';
import type { InstanceDetail } from '../../types/api';
import { fmtDateTime, fmtMoney } from '../../utils/format';
import { documentType, workflowAction } from '../../utils/labels';

const icons: Record<string, { icon: typeof Send; color: string }> = {
  SUBMIT: { icon: Send, color: 'text-primary bg-primary-soft' }, APPROVE: { icon: CheckCircle2, color: 'text-success bg-success-soft' },
  REJECT: { icon: XCircle, color: 'text-danger bg-danger-soft' }, RETURN: { icon: CornerUpLeft, color: 'text-warning bg-warning-soft' },
  CANCEL: { icon: Ban, color: 'text-ink-muted bg-slate-100' }, DELEGATE: { icon: UserCheck, color: 'text-info bg-info-soft' },
  REMIND: { icon: Bell, color: 'text-warning bg-warning-soft' }, ESCALATE: { icon: Bell, color: 'text-danger bg-danger-soft' },
  AUTO_APPROVE: { icon: CheckCircle2, color: 'text-success bg-success-soft' }, SKIP: { icon: SkipForward, color: 'text-ink-muted bg-slate-100' },
  NOTIFY: { icon: Megaphone, color: 'text-info bg-info-soft' }, RETURN_PREVIOUS: { icon: Undo2, color: 'text-warning bg-warning-soft' },
};

/** Approval route (steps + assignees) and immutable history of a workflow instance. */
export function InstanceTimeline({ instance }: { instance: InstanceDetail }) {
  const steps = [...new Set(instance.tasks.map(t => t.stepNo))].sort((a, b) => a - b);
  return (
    <div className="space-y-6">
      <dl className="grid grid-cols-2 gap-x-4 gap-y-3 text-sm sm:grid-cols-4">
        <div><dt className="text-ink-muted">Loại chứng từ</dt><dd className="font-medium">{documentType[instance.documentType] ?? instance.documentType}</dd></div>
        <div><dt className="text-ink-muted">Trạng thái</dt><dd><WorkflowStatusBadge status={instance.status} /></dd></div>
        <div><dt className="text-ink-muted">Người trình</dt><dd className="font-medium">{instance.submittedByName}</dd></div>
        <div><dt className="text-ink-muted">Ngày trình</dt><dd>{fmtDateTime(instance.submittedAt)}</dd></div>
        {instance.amount != null && <div><dt className="text-ink-muted">Giá trị</dt><dd className="font-medium tabular-nums">{fmtMoney(instance.amount)}</dd></div>}
      </dl>

      <section aria-label="Tuyến phê duyệt">
        <h3 className="mb-2 text-sm font-semibold text-ink">Tuyến phê duyệt</h3>
        <ol className="space-y-2">
          {steps.map(no => {
            const all = instance.tasks.filter(t => t.stepNo === no);
            // Any-one-of steps fan out to every holder of the role: once someone acted, list the others as one summary line.
            // Tasks of an earlier round that was sent back (V095 "trả về bước trước") are kept for the record but no longer count.
            const earlier = all.filter(t => t.isSuperseded && t.status !== 'SKIPPED');
            const live = all.filter(t => !t.isSuperseded);
            const skipped = live.filter(t => t.status === 'SKIPPED');
            const tasks = live.filter(t => t.status !== 'SKIPPED');
            const current = instance.status === 'PENDING' && no === instance.currentStepNo;
            return (
              <li key={no} className={cx('rounded-lg border p-3', current ? 'border-primary bg-primary-soft/50' : 'border-line')}>
                <p className="mb-2 flex items-center gap-2 text-sm font-medium">
                  {current ? <CircleDot className="h-4 w-4 text-primary" aria-hidden /> : <Clock className="h-4 w-4 text-ink-muted" aria-hidden />}
                  Bước {no}: {all[0]?.stepName}{current && <span className="sr-only"> (bước hiện tại)</span>}
                </p>
                <ul className="space-y-1.5">
                  {tasks.map(t => (
                    <li key={t.id} className="flex flex-wrap items-center justify-between gap-2 text-sm">
                      <span>{t.assigneeName}</span>
                      <span className="flex items-center gap-2 text-xs text-ink-muted">
                        {t.actedAt ? fmtDateTime(t.actedAt) : t.dueAt ? `Hạn ${fmtDateTime(t.dueAt)}` : ''}
                        <WorkflowStatusBadge status={t.status} />
                      </span>
                    </li>
                  ))}
                  {earlier.map(t => (
                    <li key={t.id} className="flex flex-wrap items-center justify-between gap-2 text-sm text-ink-muted">
                      <span className="line-through decoration-slate-300">{t.assigneeName}</span>
                      <span className="flex items-center gap-2 text-xs">
                        {t.actedAt ? fmtDateTime(t.actedAt) : ''} <span>(lượt trước – đã trả về)</span>
                        <WorkflowStatusBadge status={t.status} />
                      </span>
                    </li>
                  ))}
                  {skipped.length > 0 && (
                    <li className="text-xs text-ink-muted" title={skipped.map(t => t.assigneeName).join(', ')}>
                      {tasks.length > 0 ? `${skipped.length} người duyệt khác không cần xử lý (bước đã hoàn tất)` : `${skipped.length} người duyệt – không cần xử lý`}
                    </li>)}
                </ul>
              </li>
            );
          })}
        </ol>
      </section>

      <section aria-label="Lịch sử xử lý">
        <h3 className="mb-3 text-sm font-semibold text-ink">Lịch sử xử lý</h3>
        <ol className="relative space-y-4 border-l border-line pl-6">
          {instance.history.map(h => {
            const ic = icons[h.action] ?? { icon: CircleDot, color: 'text-ink-muted bg-slate-100' };
            return (
              <li key={h.id} className="relative">
                <span className={cx('absolute -left-[37px] flex h-6 w-6 items-center justify-center rounded-full ring-4 ring-surface', ic.color)} aria-hidden><ic.icon className="h-3.5 w-3.5" /></span>
                <p className="text-sm"><b className="font-medium">{h.actorName ?? 'Hệ thống'}</b> · {workflowAction[h.action] ?? h.action}{h.stepNo ? ` (bước ${h.stepNo})` : ''}</p>
                <p className="text-xs text-ink-muted">{fmtDateTime(h.createdAt)}</p>
                {h.comment && <p className="mt-1 rounded-md bg-slate-50 px-3 py-2 text-sm text-ink">{h.comment}</p>}
              </li>
            );
          })}
        </ol>
      </section>
    </div>
  );
}
