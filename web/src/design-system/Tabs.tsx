import { useCallback, useEffect, useLayoutEffect, useRef, useState, type KeyboardEvent } from 'react';
import { ChevronLeft, ChevronRight } from 'lucide-react';
import { cx } from './cx';

import { groupOf, tabKeyTarget, type TabGroup, type TabItem } from './tabsModel';

/** Tracks whether a horizontally scrollable element has hidden content on either side. */
function useOverflow(el: React.RefObject<HTMLDivElement | null>) {
  const [edges, setEdges] = useState({ left: false, right: false });
  const update = useCallback(() => {
    const e = el.current;
    if (!e) return;
    const left = e.scrollLeft > 1, right = e.scrollLeft + e.clientWidth < e.scrollWidth - 1;
    setEdges(s => (s.left === left && s.right === right ? s : { left, right }));
  }, [el]);
  useEffect(() => {
    const e = el.current;
    if (!e) return;
    update();
    e.addEventListener('scroll', update, { passive: true });
    window.addEventListener('resize', update);
    const ro = typeof ResizeObserver !== 'undefined' ? new ResizeObserver(update) : null;
    ro?.observe(e);
    return () => { e.removeEventListener('scroll', update); window.removeEventListener('resize', update); ro?.disconnect(); };
  }, [el, update]);
  return { edges, update };
}

type Variant = 'line' | 'pill';

/**
 * WAI-ARIA tabs (arrow / Home / End keys). When the tabs do not fit, scroll buttons and a fade appear on the hidden side
 * and the selected tab is kept in view – on desktop as well as on phones.
 */
export function Tabs({ items, value, onChange, idPrefix = 'tab', variant = 'line', label, panelId }: {
  items: TabItem[]; value: string; onChange: (k: string) => void; idPrefix?: string; variant?: Variant;
  /** Accessible name of the tab list. */
  label?: string;
  /** Panel controlled by every tab (default: one panel per tab, `${idPrefix}-panel-${key}`). */
  panelId?: (key: string) => string;
}) {
  const refs = useRef<(HTMLButtonElement | null)[]>([]);
  const scroller = useRef<HTMLDivElement>(null);
  const { edges, update } = useOverflow(scroller);
  const onKey = (e: KeyboardEvent, i: number) => {
    const n = tabKeyTarget(e.key, i, items.length);
    if (n == null) return;
    e.preventDefault();
    onChange(items[n].key); refs.current[n]?.focus();
  };
  const activeIndex = items.findIndex(t => t.key === value);
  useLayoutEffect(() => {
    const b = refs.current[activeIndex], s = scroller.current;
    if (b && s && s.scrollWidth > s.clientWidth) {
      const l = b.offsetLeft - s.offsetLeft, r = l + b.offsetWidth;
      if (l < s.scrollLeft + 32) s.scrollLeft = Math.max(0, l - 32);
      else if (r > s.scrollLeft + s.clientWidth - 32) s.scrollLeft = r - s.clientWidth + 32;
    }
    update();
  }, [activeIndex, items.length, update]);
  const scrollBy = (dir: 1 | -1) => {
    const s = scroller.current;
    if (!s) return;
    const d = dir * Math.max(120, s.clientWidth * 0.7);
    if (typeof s.scrollBy === 'function') s.scrollBy({ left: d, behavior: 'smooth' }); else s.scrollLeft += d;
  };
  const pill = variant === 'pill';
  const arrow = (dir: 1 | -1) => (
    <button type="button" tabIndex={-1} aria-label={dir < 0 ? 'Xem các tab bên trái' : 'Xem các tab bên phải'} onClick={() => scrollBy(dir)}
      className={cx('absolute top-1/2 z-10 flex h-8 w-8 -translate-y-1/2 items-center justify-center rounded-full border border-line bg-surface text-ink-muted shadow-sm hover:text-ink',
        dir < 0 ? 'left-0' : 'right-0')}>
      {dir < 0 ? <ChevronLeft className="h-4 w-4" aria-hidden /> : <ChevronRight className="h-4 w-4" aria-hidden />}
    </button>
  );
  // Fade the clipped side (independent of the background colour) and leave room for the buttons.
  const fade = edges.left || edges.right
    ? `linear-gradient(to right, ${edges.left ? 'transparent 0, #000 56px' : '#000 0'}, ${edges.right ? '#000 calc(100% - 56px), transparent 100%' : '#000 100%'})`
    : undefined;
  return (
    <div className={cx('relative', !pill && '-mb-px border-b border-line')}>
      {edges.left && arrow(-1)}
      <div ref={scroller} role="tablist" aria-label={label} style={fade ? { maskImage: fade, WebkitMaskImage: fade } : undefined}
        className={cx('no-scrollbar flex overflow-x-auto', pill ? 'gap-2 py-1' : 'gap-1')}>
        {items.map((t, i) => {
          const active = t.key === value;
          return (
            <button key={t.key} type="button" ref={el => { refs.current[i] = el; }} role="tab" id={`${idPrefix}-${t.key}`} aria-selected={active}
              aria-controls={panelId ? panelId(t.key) : `${idPrefix}-panel-${t.key}`}
              tabIndex={active ? 0 : -1} onClick={() => onChange(t.key)} onKeyDown={e => onKey(e, i)}
              className={cx('flex shrink-0 items-center gap-2 text-sm font-medium transition-colors',
                pill
                  ? cx('min-h-[36px] rounded-full border px-3', active ? 'border-primary bg-primary-soft text-primary' : 'border-line text-ink-muted hover:border-slate-300 hover:text-ink')
                  : cx('min-h-[44px] border-b-2 px-3', active ? 'border-primary text-primary' : 'border-transparent text-ink-muted hover:text-ink'))}>
              {t.label}
              {t.count != null && <span className={cx('rounded-full px-1.5 text-xs', active ? 'bg-primary-soft text-primary' : 'bg-slate-100 text-ink-muted')}>{t.count}</span>}
            </button>
          );
        })}
      </div>
      {edges.right && arrow(1)}
    </div>
  );
}

/**
 * Two-level tabs for pages with many sections: a row of groups, then the sections of the selected group.
 * Empty groups are hidden; a group with one section shows no second row. Switching group reopens the section last used in it.
 */
export function GroupedTabs({ groups, value, onChange, idPrefix = 'tab', label }: {
  groups: TabGroup[]; value: string; onChange: (k: string) => void; idPrefix?: string; label?: string;
}) {
  const visible = groups.filter(g => g.items.length > 0);
  const current = groupOf(visible, value);
  const last = useRef<Record<string, string>>({});
  if (current && current.items.some(t => t.key === value)) last.current[current.key] = value;
  const pick = (gk: string) => {
    const g = visible.find(x => x.key === gk);
    if (!g) return;
    const remembered = last.current[gk];
    onChange(g.items.some(t => t.key === remembered) ? remembered! : g.items[0].key);
  };
  if (!current) return null;
  const single = current.items.length === 1;
  return (
    <div className="space-y-2">
      <Tabs idPrefix={`${idPrefix}-grp`} label={label} value={current.key} onChange={pick}
        panelId={() => (single ? `${idPrefix}-panel-${current.items[0].key}` : `${idPrefix}-sub`)}
        items={visible.map(g => ({ key: g.key, label: g.label }))} />
      {!single && (
        <div id={`${idPrefix}-sub`}>
          <Tabs idPrefix={idPrefix} variant="pill" label={`${current.label}: các mục`} value={value} onChange={onChange} items={current.items} />
        </div>
      )}
    </div>
  );
}
