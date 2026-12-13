import { NavLink } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { CheckSquare, FolderKanban, Home, ListTodo, UserRound } from 'lucide-react';
import { cx } from '../design-system';
import { dashboardApi } from '../services/api';

/** Mobile bottom navigation (5 items per the UX spec). Thumb-reachable, ≥44px targets, safe-area aware. */
export function BottomNav() {
  const summary = useQuery({ queryKey: ['dashboard'], queryFn: dashboardApi.summary, staleTime: 60_000 });
  const pending = summary.data?.myPendingApprovals ?? 0;
  const items = [
    { to: '/', label: 'Trang chủ', icon: Home, end: true },
    { to: '/projects', label: 'Dự án', icon: FolderKanban },
    { to: '/notifications', label: 'Công việc', icon: ListTodo },
    { to: '/approvals', label: 'Phê duyệt', icon: CheckSquare, badge: pending },
    { to: '/me', label: 'Cá nhân', icon: UserRound },
  ];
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
      </ul>
    </nav>
  );
}
