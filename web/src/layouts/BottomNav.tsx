import { NavLink } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { CheckSquare, FolderKanban, Home, ListTodo, Menu } from 'lucide-react';
import { cx } from '../design-system';
import { dashboardApi } from '../services/api';
import { useUi } from '../stores/uiStore';

/** Mobile bottom navigation (4 shortcuts + Menu with every function, per the UX spec). Thumb-reachable, ≥44px targets, safe-area aware. */
export function BottomNav() {
  const summary = useQuery({ queryKey: ['dashboard'], queryFn: dashboardApi.summary, staleTime: 60_000 });
  const pending = summary.data?.myPendingApprovals ?? 0;
  const items = [
    { to: '/', label: 'Trang chủ', icon: Home, end: true },
    { to: '/projects', label: 'Dự án', icon: FolderKanban },
    { to: '/notifications', label: 'Công việc', icon: ListTodo },
    { to: '/approvals', label: 'Phê duyệt', icon: CheckSquare, badge: pending },
  ];
  const menuOpen = useUi(s => s.mobileNavOpen);
  const setMenu = useUi(s => s.setMobileNav);
  return (
    <nav aria-label="Điều hướng nhanh" className="fixed inset-x-0 bottom-0 z-30 border-t border-line bg-surface pb-[env(safe-area-inset-bottom)] lg:hidden">
      <ul className="grid grid-cols-5">
        {items.map(i => (
          <li key={i.to}>
            <NavLink to={i.to} end={i.end}
              className={({ isActive }) => cx('relative flex h-16 flex-col items-center justify-center gap-1 text-[11px] font-medium', isActive ? 'text-primary' : 'text-ink-muted')}>
              <i.icon className="h-5 w-5" aria-hidden />
              {i.label}
              {!!i.badge && <span className="absolute left-1/2 top-2 ml-2 min-w-[18px] rounded-full bg-danger px-1 text-center text-[10px] leading-[18px] text-white" aria-label={`${i.badge} chờ duyệt`}>{i.badge > 99 ? '99+' : i.badge}</span>}
            </NavLink>
          </li>
        ))}
        <li>
          <button type="button" onClick={() => setMenu(true)} aria-haspopup="dialog" aria-expanded={menuOpen}
            className={cx('flex h-16 w-full flex-col items-center justify-center gap-1 text-[11px] font-medium', menuOpen ? 'text-primary' : 'text-ink-muted')}>
            <Menu className="h-5 w-5" aria-hidden />
            Menu
          </button>
        </li>
      </ul>
    </nav>
  );
}
