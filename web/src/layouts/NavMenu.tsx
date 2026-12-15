import { useEffect, useId, useMemo, useRef, useState } from 'react';
import { NavLink, useNavigate } from 'react-router-dom';
import { ChevronDown, Search, SlidersHorizontal, Star, X } from 'lucide-react';
import { cx } from '../design-system';
import { useNav } from '../stores/navStore';
import { fold, type NavItem } from './navigation';
import { useVisibleNav } from './navHooks';

type Variant = 'dark' | 'light';

const styles = {
  dark: {
    search: 'border-white/10 bg-white/5 text-white placeholder:text-slate-400 focus:border-primary focus:bg-white/10',
    head: 'text-slate-400 hover:bg-white/5 hover:text-white',
    link: 'hover:bg-white/10 hover:text-white', active: 'bg-primary text-white',
    star: 'text-slate-500 hover:text-amber-300', starOn: 'text-amber-300', muted: 'text-slate-400',
  },
  light: {
    search: 'border-line bg-canvas text-ink placeholder:text-ink-muted focus:border-primary focus:bg-surface',
    head: 'text-ink-muted hover:bg-slate-100 hover:text-ink',
    link: 'text-ink hover:bg-slate-100', active: 'bg-primary-soft text-primary',
    star: 'text-slate-400 hover:text-amber-500', starOn: 'text-amber-500', muted: 'text-ink-muted',
  },
} as const;

function Item({ item, variant, onNavigate, pinned }: { item: NavItem; variant: Variant; onNavigate?: () => void; pinned: boolean }) {
  const toggleFavorite = useNav(s => s.toggleFavorite);
  const nameId = useId();
  const st = styles[variant];
  return (
    <li className="group/item relative">
      <NavLink to={item.to} end={item.end} onClick={onNavigate}
        className={({ isActive }) => cx('flex min-h-[40px] items-center gap-3 rounded-lg py-2 pl-3 pr-10 text-sm font-medium transition-colors', isActive ? st.active : st.link)}>
        <item.icon className="h-5 w-5 shrink-0" aria-hidden />
        <span id={nameId} className="min-w-0 flex-1 truncate">{item.label}</span>
      </NavLink>
      {/* the button's name stays generic (it must not read like a form label such as "Kỳ kế toán"); the item it acts on is its description */}
      <button type="button" onClick={() => toggleFavorite(item.to)} aria-pressed={pinned} aria-describedby={nameId}
        aria-label={pinned ? 'Bỏ ghim khỏi Truy cập nhanh' : 'Ghim vào Truy cập nhanh'} title={pinned ? 'Bỏ ghim' : 'Ghim lên đầu menu'}
        className={cx('absolute right-1 top-1/2 flex h-8 w-8 -translate-y-1/2 items-center justify-center rounded-md transition-opacity focus-visible:opacity-100',
          pinned ? st.starOn : st.star, variant === 'dark' && !pinned && 'opacity-0 group-hover/item:opacity-100')}>
        <Star className="h-4 w-4" fill={pinned ? 'currentColor' : 'none'} aria-hidden />
      </button>
    </li>
  );
}

/**
 * The full menu: a search box, the user's pinned screens ("Truy cập nhanh") and collapsible groups. Shared by the desktop
 * sidebar and the mobile menu so both always offer exactly the same functions.
 */
export function NavMenu({ variant, onNavigate, autoFocusSearch }: { variant: Variant; onNavigate?: () => void; autoFocusSearch?: boolean }) {
  const groups = useVisibleNav();
  const open = useNav(s => s.open);
  const favorites = useNav(s => s.favorites);
  const toggleGroup = useNav(s => s.toggleGroup);
  const [q, setQ] = useState('');
  const nav = useNavigate();
  const input = useRef<HTMLInputElement>(null);
  const baseId = useId();
  const st = styles[variant];

  useEffect(() => { if (autoFocusSearch) input.current?.focus(); }, [autoFocusSearch]);
  useEffect(() => {
    if (variant !== 'dark') return; // "/" focuses the menu search on desktop, as in most web apps
    const k = (e: KeyboardEvent) => {
      const t = e.target as HTMLElement | null;
      if (e.key !== '/' || e.ctrlKey || e.metaKey || e.altKey || t?.closest('input,textarea,select,[contenteditable="true"]')) return;
      e.preventDefault(); input.current?.focus();
    };
    document.addEventListener('keydown', k); return () => document.removeEventListener('keydown', k);
  }, [variant]);

  const term = fold(q.trim());
  const results = useMemo(() => !term ? [] : groups
    .map(g => ({ ...g, items: g.items.filter(i => fold(`${i.label} ${i.keywords ?? ''} ${g.label}`).includes(term)) }))
    .filter(g => g.items.length > 0), [groups, term]);
  const flat = results.flatMap(g => g.items);
  const byTo = useMemo(() => new Map(groups.flatMap(g => g.items).map(i => [i.to, i])), [groups]);
  const pins = favorites.map(f => byTo.get(f)).filter((i): i is NavItem => !!i);

  const go = (i: NavItem) => { setQ(''); onNavigate?.(); nav(i.to); };
  const list = (items: NavItem[], label?: string) => (
    <ul className="space-y-0.5" aria-label={label}>
      {items.map(i => <Item key={i.to} item={i} variant={variant} onNavigate={() => { setQ(''); onNavigate?.(); }} pinned={favorites.includes(i.to)} />)}
    </ul>
  );

  return (
    <div className="space-y-3">
      <div className="relative">
        <Search className={cx('pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2', st.muted)} aria-hidden />
        <input ref={input} type="search" value={q} onChange={e => setQ(e.target.value)} aria-label="Tìm chức năng"
          placeholder={variant === 'dark' ? 'Tìm chức năng… ( / )' : 'Tìm chức năng…'}
          onKeyDown={e => { if (e.key === 'Enter' && flat[0]) { e.preventDefault(); go(flat[0]); } if (e.key === 'Escape' && q) { e.stopPropagation(); setQ(''); } }}
          className={cx('h-10 w-full rounded-lg border pl-9 pr-9 text-sm outline-none focus:ring-2 focus:ring-primary/30 [&::-webkit-search-cancel-button]:hidden', st.search)} />
        {q && <button type="button" onClick={() => { setQ(''); input.current?.focus(); }} aria-label="Xóa tìm kiếm"
          className={cx('absolute right-1 top-1/2 flex h-8 w-8 -translate-y-1/2 items-center justify-center rounded-md', st.muted)}><X className="h-4 w-4" aria-hidden /></button>}
      </div>

      {term ? (
        <div role="region" aria-label="Kết quả tìm chức năng" aria-live="polite">
          {results.length === 0 && <p className={cx('px-3 py-2 text-sm', st.muted)}>Không có chức năng nào khớp “{q.trim()}”.</p>}
          {results.map(g => (
            <div key={g.key} className="mb-2">
              <p className={cx('px-3 pb-1 text-[11px] font-semibold uppercase tracking-wider', st.muted)}>{g.label}</p>
              {list(g.items)}
            </div>
          ))}
        </div>
      ) : (
        <>
          {pins.length > 0 && (
            <div>
              <p className={cx('flex items-center gap-1.5 px-3 pb-1 text-[11px] font-semibold uppercase tracking-wider', st.muted)}><Star className="h-3 w-3" aria-hidden />Truy cập nhanh</p>
              {list(pins, 'Truy cập nhanh')}
            </div>
          )}
          <div className="space-y-1">
            {groups.map(g => {
              const isOpen = open.includes(g.key);
              const panel = `${baseId}-${g.key}`;
              return (
                <div key={g.key}>
                  <button type="button" onClick={() => toggleGroup(g.key)} aria-expanded={isOpen} aria-controls={panel}
                    className={cx('flex min-h-[36px] w-full items-center gap-2 rounded-lg px-3 text-left text-[11px] font-semibold uppercase tracking-wider transition-colors', st.head)}>
                    <span className="min-w-0 flex-1 truncate">{g.label}</span>
                    <span className="text-[10px] font-medium normal-case tracking-normal opacity-70">{g.items.length}</span>
                    <ChevronDown className={cx('h-4 w-4 shrink-0 transition-transform', !isOpen && '-rotate-90')} aria-hidden />
                  </button>
                  <div id={panel} hidden={!isOpen} className="pb-1">{isOpen && list(g.items)}</div>
                </div>
              );
            })}
          </div>
          <NavLink to="/settings/menu" onClick={onNavigate}
            className={({ isActive }) => cx('flex min-h-[36px] items-center gap-2 rounded-lg px-3 text-xs font-medium transition-colors', isActive ? st.active : st.head)}>
            <SlidersHorizontal className="h-4 w-4 shrink-0" aria-hidden />Tùy chỉnh menu
          </NavLink>
        </>
      )}
    </div>
  );
}
