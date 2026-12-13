import type { ReactNode } from 'react';
import { AlertTriangle, Inbox, Lock } from 'lucide-react';
import { Button } from './Button';
import { cx } from './cx';

export function EmptyState({ title, description, action, icon }: { title: string; description?: string; action?: ReactNode; icon?: ReactNode }) {
  return (
    <div className="flex flex-col items-center justify-center px-6 py-12 text-center">
      <div className="mb-3 rounded-full bg-slate-100 p-3 text-ink-muted">{icon ?? <Inbox className="h-6 w-6" />}</div>
      <p className="font-medium text-ink">{title}</p>
      {description && <p className="mt-1 max-w-sm text-sm text-ink-muted">{description}</p>}
      {action && <div className="mt-4">{action}</div>}
    </div>
  );
}
export function ErrorState({ error, onRetry }: { error: unknown; onRetry?: () => void }) {
  const status = (error as { status?: number })?.status;
  if (status === 403) return <EmptyState icon={<Lock className="h-6 w-6" />} title="Bạn không có quyền truy cập" description={(error as Error).message} />;
  return (
    <div role="alert" className="flex flex-col items-center px-6 py-12 text-center">
      <div className="mb-3 rounded-full bg-danger-soft p-3 text-danger"><AlertTriangle className="h-6 w-6" /></div>
      <p className="font-medium text-ink">Không tải được dữ liệu</p>
      <p className="mt-1 max-w-sm text-sm text-ink-muted">{error instanceof Error ? error.message : 'Lỗi không xác định'}</p>
      {onRetry && <Button variant="secondary" className="mt-4" onClick={onRetry}>Thử lại</Button>}
    </div>
  );
}
export function Alert({ tone = 'info', children, className }: { tone?: 'info' | 'warning' | 'danger' | 'success'; children: ReactNode; className?: string }) {
  const map = { info: 'bg-info-soft text-sky-900 border-sky-200', warning: 'bg-warning-soft text-amber-900 border-amber-200', danger: 'bg-danger-soft text-red-900 border-red-200', success: 'bg-success-soft text-green-900 border-green-200' };
  return <div role={tone === 'danger' ? 'alert' : 'status'} className={cx('rounded-lg border px-3 py-2 text-sm', map[tone], className)}>{children}</div>;
}
export function ProgressBar({ value, tone }: { value: number; tone?: 'primary' | 'danger' | 'success' }) {
  const v = Math.max(0, Math.min(100, value));
  const color = tone === 'danger' ? 'bg-danger' : tone === 'success' || v >= 100 ? 'bg-success' : 'bg-primary';
  return (
    <div className="h-1.5 w-full overflow-hidden rounded-full bg-slate-100" role="progressbar" aria-valuenow={v} aria-valuemin={0} aria-valuemax={100}>
      <div className={cx('h-full rounded-full', color)} style={{ width: `${v}%` }} />
    </div>
  );
}
