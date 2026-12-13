import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { Card, cx } from '../design-system';

export function StatCard({ label, value, hint, icon, tone = 'primary', to }: { label: string; value: ReactNode; hint?: ReactNode; icon: ReactNode; tone?: 'primary' | 'success' | 'warning' | 'danger' | 'info'; to?: string }) {
  const tones = { primary: 'bg-primary-soft text-primary', success: 'bg-success-soft text-success', warning: 'bg-warning-soft text-warning', danger: 'bg-danger-soft text-danger', info: 'bg-info-soft text-info' };
  const body = (
    <Card className={cx('flex h-full items-start gap-3 p-4', to && 'transition-shadow hover:shadow-pop')}>
      <div className={cx('hidden rounded-lg p-2.5 sm:block', tones[tone])} aria-hidden>{icon}</div>
      <div className="min-w-0">
        <p className="text-sm leading-snug text-ink-muted">{label}</p>
        <p className="mt-0.5 truncate text-xl font-semibold tabular-nums text-ink sm:text-2xl">{value}</p>
        {hint && <p className="mt-0.5 text-xs text-ink-muted">{hint}</p>}
      </div>
    </Card>
  );
  return to ? <Link to={to} className="block rounded-card focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary">{body}</Link> : body;
}
