import type { ReactNode } from 'react';
import { fmtMoney } from '../../utils/format';

export const Money = ({ v, currency, strong }: { v: number | null | undefined; currency?: string; strong?: boolean }) =>
  <span className={`tabular-nums ${strong ? 'font-semibold' : ''}`}>{fmtMoney(v, currency)}</span>;

/** Summary row of label/amount pairs (used for claim figures, settlement, plan totals). */
export function Figures({ rows }: { rows: { label: ReactNode; value: number | null | undefined; strong?: boolean; negative?: boolean }[] }) {
  return (
    <dl className="divide-y divide-line text-sm">
      {rows.map((r, i) => (
        <div key={i} className="flex items-center justify-between gap-4 py-2">
          <dt className={r.strong ? 'font-semibold text-ink' : 'text-ink-muted'}>{r.label}</dt>
          <dd className={r.strong ? 'font-semibold' : ''}>{r.negative && r.value ? '−' : ''}<Money v={r.value} /></dd>
        </div>
      ))}
    </dl>
  );
}
