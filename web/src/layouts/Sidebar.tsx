import { useEffect, useRef, useState } from 'react';
import { NavLink } from 'react-router-dom';
import { ChevronsLeft, ChevronsRight } from 'lucide-react';
import { cx } from '../design-system';
import { useNav } from '../stores/navStore';
import { useUi } from '../stores/uiStore';
import { NavMenu } from './NavMenu';
import { useVisibleNav } from './navHooks';
import type { NavGroup, NavItem } from './navigation';
import { ConbaseLogo } from '../components/brand/ConbaseLogo';

export function Logo({ compact }: { compact?: boolean }) {
  return (
    <ConbaseLogo tone="inverse" compact={compact} />
  );
}

/** Flyout of a collapsed-rail group: group title on top, its screens below, to the right of the rail at the hovered button. */
function RailFlyout({ group, top, left, onEnter, onLeave, onPick }: { group: NavGroup; top: number; left: number; onEnter: () => void; onLeave: () => void; onPick: () => void }) {
  const maxH = Math.max(160, window.innerHeight - top - 12);
  return (
    <div role="menu" aria-label={group.label} onMouseEnter={onEnter} onMouseLeave={onLeave}
      style={{ top, left, maxHeight: maxH }}
      className="scroll-dark fixed z-40 w-64 overflow-y-auto rounded-r-lg border border-l-0 border-white/10 bg-navy py-2 text-slate-300 shadow-pop">
      <p className="px-4 pb-2 pt-1 text-xs font-semibold uppercase tracking-wide text-white">{group.label}</p>
      <ul className="space-y-0.5 px-2">
        {group.items.map(i => (
          <li key={i.to}>
            <NavLink to={i.to} end={i.end} role="menuitem" onClick={onPick}
              className={({ isActive }) => cx('flex items-center gap-3 rounded-lg px-3 py-2 text-sm transition-colors', isActive ? 'bg-primary text-white' : 'hover:bg-white/10 hover:text-white')}>
              <i.icon className="h-4 w-4 shrink-0" aria-hidden /><span className="truncate">{i.label}</span>
            </NavLink>
          </li>
        ))}
      </ul>
    </div>
  );
}

/** Icon-only rail: pinned screens, then one button per group. Hover opens the group's flyout; a click widens the sidebar with that group open. */
function Rail() {
  const groups = useVisibleNav();
  const favorites = useNav(s => s.favorites);
  const openGroup = useNav(s => s.openGroup);
  const toggle = useUi(s => s.toggleSidebar);
  const [fly, setFly] = useState<{ key: string; top: number; left: number } | null>(null);
  const timer = useRef<number | undefined>(undefined);
  const cancelClose = () => window.clearTimeout(timer.current);
  const scheduleClose = () => { cancelClose(); timer.current = window.setTimeout(() => setFly(null), 150); };
  useEffect(() => () => window.clearTimeout(timer.current), []);
  useEffect(() => {
    if (!fly) return;
    const esc = (e: KeyboardEvent) => { if (e.key === 'Escape') setFly(null); };
    window.addEventListener('keydown', esc);
    return () => window.removeEventListener('keydown', esc);
  }, [fly]);
  const show = (key: string, el: HTMLElement) => {
    cancelClose();
    const r = el.getBoundingClientRect();
    const aside = el.closest('aside')?.getBoundingClientRect();
    setFly({ key, top: Math.max(8, r.top - 8), left: aside ? aside.right : r.right + 12 });
  };
  const byTo = new Map(groups.flatMap(g => g.items).map(i => [i.to, i]));
  const pins = favorites.map(f => byTo.get(f)).filter((i): i is NavItem => !!i);
  const flyGroup = fly ? groups.find(g => g.key === fly.key) : undefined;
  const cell = 'flex h-10 w-full items-center justify-center rounded-lg transition-colors';
  return (
    <div className="space-y-1 px-3">
      {pins.length > 0 && (
        <ul className="space-y-0.5 border-b border-white/10 pb-2" aria-label="Truy cập nhanh">
          {pins.map(i => (
            <li key={i.to}><NavLink to={i.to} end={i.end} title={i.label} className={({ isActive }) => cx(cell, isActive ? 'bg-primary text-white' : 'hover:bg-white/10 hover:text-white')}>
              <i.icon className="h-5 w-5" aria-hidden /><span className="sr-only">{i.label}</span></NavLink></li>
          ))}
        </ul>
      )}
      <ul className="space-y-0.5 pt-1">
        {groups.map(g => (
          <li key={g.key} onMouseEnter={e => show(g.key, e.currentTarget)} onMouseLeave={scheduleClose}>
            <button type="button" aria-haspopup="menu" aria-expanded={fly?.key === g.key} onClick={() => { setFly(null); openGroup(g.key); toggle(); }}
              className={cx(cell, fly?.key === g.key ? 'bg-white/10 text-white' : 'hover:bg-white/10 hover:text-white')}>
              <g.icon className="h-5 w-5" aria-hidden /><span className="sr-only">Mở nhóm {g.label}</span>
            </button>
          </li>
        ))}
      </ul>
      {fly && flyGroup && <RailFlyout group={flyGroup} top={fly.top} left={fly.left} onEnter={cancelClose} onLeave={scheduleClose} onPick={() => setFly(null)} />}
    </div>
  );
}

export function Sidebar() {
  const collapsed = useUi(s => s.sidebarCollapsed);
  const toggle = useUi(s => s.toggleSidebar);
  return (
    <aside aria-label="Điều hướng chính"
      className={cx('fixed inset-y-0 left-0 z-30 hidden flex-col bg-navy text-slate-300 transition-[width] duration-200 lg:flex', collapsed ? 'w-sidebar-collapsed' : 'w-sidebar')}>
      <div className={cx('flex h-16 shrink-0 items-center border-b border-white/10', collapsed ? 'justify-center' : 'px-5')}>
        <NavLink to="/" aria-label="Về trang chủ" title="Về trang chủ" className="rounded-lg"><Logo compact={collapsed} /></NavLink>
      </div>
      <nav aria-label="Menu chức năng" className="scroll-dark flex-1 overflow-y-auto py-3">
        {collapsed ? <Rail /> : <div className="px-3"><NavMenu variant="dark" /></div>}
      </nav>
      <button type="button" onClick={toggle} aria-label={collapsed ? 'Mở rộng thanh bên' : 'Thu gọn thanh bên'} aria-expanded={!collapsed}
        className="flex h-12 shrink-0 items-center justify-center gap-2 border-t border-white/10 text-sm hover:bg-white/5 hover:text-white">
        {collapsed ? <ChevronsRight className="h-5 w-5" /> : <><ChevronsLeft className="h-5 w-5" /> Thu gọn</>}
      </button>
    </aside>
  );
}
