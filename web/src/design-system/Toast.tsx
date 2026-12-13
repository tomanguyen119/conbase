import { CheckCircle2, XCircle, Info, X } from 'lucide-react';
import { cx } from './cx';
import { useToasts } from './toastStore';

export function Toaster() {
  const { items, dismiss } = useToasts();
  return (
    <div aria-live="polite" className="pointer-events-none fixed inset-x-0 bottom-20 z-[60] flex flex-col items-center gap-2 px-4 lg:bottom-auto lg:left-auto lg:right-4 lg:top-4 lg:items-end">
      {items.map(t => {
        const Icon = t.tone === 'success' ? CheckCircle2 : t.tone === 'error' ? XCircle : Info;
        return (
          <div key={t.id} role={t.tone === 'error' ? 'alert' : 'status'}
            className="pointer-events-auto flex w-full max-w-sm items-start gap-3 rounded-lg border border-line bg-surface p-3 shadow-pop">
            <Icon className={cx('mt-0.5 h-5 w-5 shrink-0', t.tone === 'success' ? 'text-success' : t.tone === 'error' ? 'text-danger' : 'text-info')} />
            <p className="flex-1 text-sm text-ink">{t.message}</p>
            <button onClick={() => dismiss(t.id)} aria-label="Đóng thông báo" className="text-ink-muted hover:text-ink"><X className="h-4 w-4" /></button>
          </div>
        );
      })}
    </div>
  );
}
