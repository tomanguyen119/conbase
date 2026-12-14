import { NavLink, Outlet, useNavigate } from 'react-router-dom';
import { FolderKanban, KeyRound, LogOut } from 'lucide-react';
import { cx } from '../design-system';
import { useAuth } from '../stores/authStore';
import { queryClient } from '../services/queryClient';
import { initials } from '../utils/format';

/**
 * Layout for investor (CLIENT) accounts. These accounts never see the internal application: the API answers 403 CLIENT_PORTAL_ONLY to
 * every endpoint outside /api/client-portal, and every project id is re-checked against the account's own grants (404 otherwise).
 */
export function ClientLayout() {
  const me = useAuth(s => s.me);
  const logout = useAuth(s => s.logout);
  const nav = useNavigate();
  const items = [
    { to: '/client', label: 'Dự án của tôi', icon: FolderKanban, end: true },
    { to: '/client/account', label: 'Tài khoản', icon: KeyRound },
  ];
  return (
    <div className="min-h-screen bg-canvas">
      <a href="#main" className="sr-only focus:not-sr-only focus:fixed focus:left-4 focus:top-4 focus:z-[70] focus:rounded-lg focus:bg-primary focus:px-4 focus:py-2 focus:text-white">Bỏ qua tới nội dung</a>
      <header className="sticky top-0 z-20 border-b border-white/10 bg-navy text-white">
        <div className="mx-auto flex h-16 max-w-7xl items-center gap-4 px-4 sm:px-6">
          <div className="flex items-center gap-2.5">
            <svg viewBox="0 0 32 32" className="h-8 w-8 shrink-0" aria-hidden><rect width="32" height="32" rx="8" fill="#2563EB" /><path d="M9 22V12l7-4 7 4v10h-4v-6h-6v6z" fill="#fff" /></svg>
            <span className="text-lg font-bold tracking-tight">CONBASE</span>
            <span className="hidden whitespace-nowrap rounded bg-white/10 px-2 py-0.5 text-xs md:inline">Cổng chủ đầu tư</span>
          </div>
          <nav aria-label="Điều hướng cổng chủ đầu tư" className="ml-2 flex gap-1">
            {items.map(i => <NavLink key={i.to} to={i.to} end={i.end} className={({ isActive }) => cx('flex h-10 items-center gap-2 whitespace-nowrap rounded-lg px-3 text-sm font-medium', isActive ? 'bg-primary' : 'text-slate-300 hover:bg-white/10 hover:text-white')}>
              <i.icon className="h-4 w-4" aria-hidden /><span className="hidden sm:inline">{i.label}</span><span className="sr-only sm:hidden">{i.label}</span></NavLink>)}
          </nav>
          <div className="ml-auto flex min-w-0 items-center gap-3">
            <span className="hidden min-w-0 max-w-[16rem] text-right text-sm sm:block"><span className="block truncate font-medium" title={me?.fullName}>{me?.fullName}</span>
              <span className="block text-xs text-slate-400">Chủ đầu tư</span></span>
            <span className="flex h-9 w-9 shrink-0 items-center justify-center rounded-full bg-primary text-sm font-semibold" aria-hidden>{initials(me?.fullName ?? '?')}</span>
            <button type="button" onClick={async () => { await logout(); queryClient.clear(); nav('/login', { replace: true }); }}
              className="flex h-10 shrink-0 items-center gap-1.5 whitespace-nowrap rounded-lg px-3 text-sm text-slate-300 hover:bg-white/10 hover:text-white">
              <LogOut className="h-4 w-4" aria-hidden /><span className="hidden sm:inline">Đăng xuất</span></button>
          </div>
        </div>
      </header>
      <main id="main" tabIndex={-1} className="mx-auto w-full max-w-7xl px-4 pb-16 pt-4 outline-none sm:px-6 lg:pt-6"><Outlet /></main>
    </div>
  );
}
