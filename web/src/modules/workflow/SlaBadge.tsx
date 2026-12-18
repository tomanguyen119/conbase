import { AlarmClock } from 'lucide-react';
import { Badge } from '../../design-system';
import { fmtDateTime } from '../../utils/format';
import { asUtc, slaState } from './sla';

/** SLA as text (remaining / overdue) – the icon and colour only repeat what the text says. */
export function SlaBadge({ dueAt }: { dueAt: string | null }) {
  const s = slaState(dueAt);
  if (!s) return <span className="text-sm text-ink-muted">Không có hạn</span>;
  return (
    <span className="inline-flex flex-col items-start gap-0.5">
      <Badge tone={s.overdue ? 'danger' : s.soon ? 'warning' : 'neutral'}>{s.overdue && <AlarmClock className="h-3.5 w-3.5" aria-hidden />}{s.text}</Badge>
      <span className="text-xs text-ink-muted">Hạn {fmtDateTime(asUtc(dueAt!))}</span>
    </span>
  );
}

