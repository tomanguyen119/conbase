import { useRef, type KeyboardEvent } from 'react';
import { cx } from './cx';

export interface TabItem { key: string; label: string; count?: number }
/** WAI-ARIA tabs (arrow-key navigation); horizontally scrollable on mobile. */
export function Tabs({ items, value, onChange, idPrefix = 'tab' }: { items: TabItem[]; value: string; onChange: (k: string) => void; idPrefix?: string }) {
  const refs = useRef<(HTMLButtonElement | null)[]>([]);
  const onKey = (e: KeyboardEvent, i: number) => {
    const d = e.key === 'ArrowRight' ? 1 : e.key === 'ArrowLeft' ? -1 : 0;
    if (!d) return;
    e.preventDefault();
    const n = (i + d + items.length) % items.length;
    onChange(items[n].key); refs.current[n]?.focus();
  };
  return (
    <div role="tablist" className="no-scrollbar -mb-px flex gap-1 overflow-x-auto border-b border-line">
      {items.map((t, i) => {
        const active = t.key === value;
        return (
          <button key={t.key} ref={el => { refs.current[i] = el; }} role="tab" id={`${idPrefix}-${t.key}`} aria-selected={active} aria-controls={`${idPrefix}-panel-${t.key}`}
            tabIndex={active ? 0 : -1} onClick={() => onChange(t.key)} onKeyDown={e => onKey(e, i)}
            className={cx('flex min-h-[44px] shrink-0 items-center gap-2 border-b-2 px-3 text-sm font-medium transition-colors',
              active ? 'border-primary text-primary' : 'border-transparent text-ink-muted hover:text-ink')}>
            {t.label}
            {t.count != null && <span className={cx('rounded-full px-1.5 text-xs', active ? 'bg-primary-soft text-primary' : 'bg-slate-100 text-ink-muted')}>{t.count}</span>}
          </button>
        );
      })}
    </div>
  );
}
