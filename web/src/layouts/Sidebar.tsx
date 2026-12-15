import { NavLink } from 'react-router-dom';
import { ChevronsLeft, ChevronsRight } from 'lucide-react';
import { cx } from '../design-system';
import { useNav } from '../stores/navStore';
import { useUi } from '../stores/uiStore';
import { NavMenu } from './NavMenu';
import { useVisibleNav } from './navHooks';
import type { NavItem } from './navigation';

export function Logo({ compact }: { compact?: boolean }) {
  return (
    <div className="flex items-center gap-2.5">
      <svg viewBox="0 0 32 32" className="h-8 w-8 shrink-0" aria-hidden><rect width="32" height="32" rx="8" fill="#2563EB" /><path d="M9 22V12l7-4 7 4v10h-4v-6h-6v6z" fill="#fff" /></svg>
      {!compact && <span className="text-lg font-bold tracking-tight text-white">CONBASE</span>}
    </div>
  );
}

/** Icon-only rail: pinned screens, then one button per group that widens the sidebar with that group open. */
function Rail() {
  const groups = useVisibleNav();
  const favorites = useNav(s => s.favorites);
  const openGroup = useNav(s => s.openGroup);
  const toggle = useUi(s => s.toggleSidebar);
  const byTo = new Map(groups.flatMap(g => g.items).map(i => [i.to, i]));
  const pins = favorites.map(f => byTo.get(f)).filter((i): i is NavItem => !!i);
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
          <li key={g.key}>
            <button type="button" title={g.label} onClick={() => { openGroup(g.key); toggle(); }} className={cx(cell, 'hover:bg-white/10 hover:text-white')}>
              <g.icon className="h-5 w-5" aria-hidden /><span className="sr-only">Mở nhóm {g.label}</span>
            </button>
          </li>
        ))}
      </ul>
    </div>
  );
}

export function Sidebar() {
  const collapsed = useUi(s => s.sidebarCollapsed);
  const toggle = useUi(s => s.toggleSidebar);
  return (
    <aside aria-label="Điều hướng chính"
      className={cx('fixed inset-y-0 left-0 z-30 hidden flex-col bg-navy text-slate-300 transition-[width] duration-200 lg:flex', collapsed ? 'w-sidebar-collapsed' : 'w-sidebar')}>
      <div className={cx('flex h-16 shrink-0 items-center border-b border-white/10', collapsed ? 'justify-center' : 'px-5')}><Logo compact={collapsed} /></div>
      <nav aria-label="Menu chức năng" className="flex-1 overflow-y-auto py-3">
        {collapsed ? <Rail /> : <div className="px-3"><NavMenu variant="dark" /></div>}
      </nav>
      <button type="button" onClick={toggle} aria-label={collapsed ? 'Mở rộng thanh bên' : 'Thu gọn thanh bên'} aria-expanded={!collapsed}
        className="flex h-12 shrink-0 items-center justify-center gap-2 border-t border-white/10 text-sm hover:bg-white/5 hover:text-white">
        {collapsed ? <ChevronsRight className="h-5 w-5" /> : <><ChevronsLeft className="h-5 w-5" /> Thu gọn</>}
      </button>
    </aside>
  );
}
