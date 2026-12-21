import { useEffect, useRef, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Bell, Building, ChevronDown, ChevronRight, FolderKanban, LogOut, Menu, Plus, Search, Building2 } from 'lucide-react';
import * as BI from '../components/brand/brandIcons';
import { cx, IconButton, Modal, Spinner } from '../design-system';
import { notificationApi, partnerApi, projectApi } from '../services/api';
import { useAuth } from '../stores/authStore';
import { useDebounce } from '../hooks/useDebounce';
import { P } from '../types/permissions';
import { fmtDateTime, initials } from '../utils/format';
import { Breadcrumb } from './Breadcrumb';
import { useUi } from '../stores/uiStore';
import { queryClient } from '../services/queryClient';
import { CommandBox } from '../modules/unified/CommandBox';

function useOutside(ref: React.RefObject<HTMLElement>, onOut: () => void) {
  useEffect(() => {
    const h = (e: MouseEvent) => { if (ref.current && !ref.current.contains(e.target as Node)) onOut(); };
    const k = (e: KeyboardEvent) => { if (e.key === 'Escape') onOut(); };
    document.addEventListener('mousedown', h); document.addEventListener('keydown', k);
    return () => { document.removeEventListener('mousedown', h); document.removeEventListener('keydown', k); };
  }, [ref, onOut]);
}

function GlobalSearch() {
  const [text, setText] = useState('');
  const [open, setOpen] = useState(false);
  const q = useDebounce(text.trim(), 300);
  const box = useRef<HTMLDivElement>(null);
  const nav = useNavigate();
  const me = useAuth(s => s.me);
  const canP = !!me?.permissions.includes(P.prj.view), canPa = !!me?.permissions.includes(P.core.partnerView);
  useOutside(box, () => setOpen(false));
  const enabled = open && q.length >= 2;
  const projects = useQuery({ queryKey: ['gs-p', q], queryFn: () => projectApi.list({ search: q, pageSize: 5 }), enabled: enabled && canP });
  const partners = useQuery({ queryKey: ['gs-pa', q], queryFn: () => partnerApi.list({ search: q, pageSize: 5 }), enabled: enabled && canPa });
  const go = (to: string) => { setOpen(false); setText(''); nav(to); };
  useEffect(() => {
    const k = (e: KeyboardEvent) => { if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') { e.preventDefault(); box.current?.querySelector('input')?.focus(); } };
    document.addEventListener('keydown', k); return () => document.removeEventListener('keydown', k);
  }, []);
  const loading = projects.isFetching || partners.isFetching;
  const none = enabled && !loading && !projects.data?.items.length && !partners.data?.items.length;

  return (
    <div ref={box} className="relative hidden w-full max-w-md md:block">
      <Search className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-ink-muted" aria-hidden />
      <input type="search" value={text} onChange={e => { setText(e.target.value); setOpen(true); }} onFocus={() => setOpen(true)}
        placeholder="Tìm dự án, đối tác… (Ctrl+K)" aria-label="Tìm kiếm toàn hệ thống"
        className="h-10 w-full rounded-lg border border-line bg-canvas pl-9 pr-3 text-sm outline-none focus:border-primary focus:bg-surface focus:ring-2 focus:ring-primary/30" />
      {enabled && (
        <div className="absolute left-0 right-0 top-12 z-40 max-h-96 overflow-auto rounded-lg border border-line bg-surface py-2 shadow-pop" role="listbox" aria-label="Kết quả tìm kiếm">
          {loading && <div className="flex items-center gap-2 px-4 py-2 text-sm text-ink-muted"><Spinner className="h-4 w-4" /> Đang tìm…</div>}
          {!!projects.data?.items.length && <p className="px-4 pb-1 pt-1 text-xs font-semibold uppercase text-ink-muted">Dự án</p>}
          {projects.data?.items.map(p => (
            <button key={`p${p.id}`} role="option" aria-selected={false} onClick={() => go(`/projects/${p.id}`)} className="flex w-full items-center gap-3 px-4 py-2 text-left hover:bg-slate-50">
              <FolderKanban className="h-4 w-4 text-primary" aria-hidden /><span className="min-w-0 flex-1 truncate text-sm">{p.projectName}</span><span className="text-xs text-ink-muted">{p.projectCode}</span>
            </button>
          ))}
          {!!partners.data?.items.length && <p className="px-4 pb-1 pt-2 text-xs font-semibold uppercase text-ink-muted">Đối tác</p>}
          {partners.data?.items.map(p => (
            <button key={`pa${p.id}`} role="option" aria-selected={false} onClick={() => go(`/partners/${p.id}`)} className="flex w-full items-center gap-3 px-4 py-2 text-left hover:bg-slate-50">
              <Building2 className="h-4 w-4 text-info" aria-hidden /><span className="min-w-0 flex-1 truncate text-sm">{p.partnerName}</span><span className="text-xs text-ink-muted">{p.partnerCode}</span>
            </button>
          ))}
          {none && <p className="px-4 py-2 text-sm text-ink-muted">Không tìm thấy kết quả cho “{q}”.</p>}
        </div>
      )}
    </div>
  );
}

function QuickCreate() {
  const [open, setOpen] = useState(false);
  const box = useRef<HTMLDivElement>(null);
  useOutside(box, () => setOpen(false));
  const me = useAuth(s => s.me);
  const has = (p: string) => !!me?.permissions.includes(p);
  const items = [
    has(P.prj.create) && { to: '/projects/new', label: 'Dự án mới', icon: BI.FolderKanban },
    has(P.core.partnerManage) && { to: '/partners/new', label: 'Đối tác mới', icon: BI.Building2 },
    has(P.doc.upload) && { to: '/documents?upload=1', label: 'Tải lên tài liệu', icon: BI.Upload },
  ].filter(Boolean) as { to: string; label: string; icon: typeof Plus }[];
  if (!items.length) return null;
  return (
    <div ref={box} className="relative">
      <button type="button" onClick={() => setOpen(o => !o)} aria-haspopup="menu" aria-expanded={open}
        className="inline-flex h-10 shrink-0 items-center gap-1.5 whitespace-nowrap rounded-lg bg-primary px-3 text-sm font-medium text-white hover:bg-primary-dark">
        <Plus className="h-4 w-4" aria-hidden /><span className="hidden xl:inline">Tạo mới</span><span className="sr-only xl:hidden">Tạo mới</span>
      </button>
      {open && (
        <div role="menu" className="absolute right-0 top-12 z-40 w-56 rounded-lg border border-line bg-surface py-1 shadow-pop">
          {items.map(i => (
            <Link key={i.to} role="menuitem" to={i.to} onClick={() => setOpen(false)} className="flex items-center gap-3 px-4 py-2.5 text-sm hover:bg-slate-50">
              <i.icon className="h-4 w-4 text-primary" aria-hidden />{i.label}
            </Link>
          ))}
        </div>
      )}
    </div>
  );
}

function Notifications() {
  const [open, setOpen] = useState(false);
  const box = useRef<HTMLDivElement>(null);
  const qc = useQueryClient();
  useOutside(box, () => setOpen(false));
  const unread = useQuery({ queryKey: ['notif-unread'], queryFn: () => notificationApi.list({ unreadOnly: true, pageSize: 8 }), refetchInterval: 60_000 });
  const count = unread.data?.total ?? 0;
  const markAll = async () => { await notificationApi.markAllRead(); qc.invalidateQueries({ queryKey: ['notif-unread'] }); qc.invalidateQueries({ queryKey: ['notifications'] }); };
  return (
    <div ref={box} className="relative">
      <IconButton label={count ? `Thông báo (${count} chưa đọc)` : 'Thông báo'} aria-haspopup="dialog" aria-expanded={open} onClick={() => setOpen(o => !o)} className="relative">
        <Bell className="h-5 w-5" />
        {count > 0 && <span className="absolute right-0 top-0.5 min-w-[18px] rounded-full bg-danger px-1 text-center text-[10px] font-semibold leading-[18px] text-white">{count > 99 ? '99+' : count}</span>}
      </IconButton>
      {open && (
        <div role="dialog" aria-label="Thông báo" className="fixed inset-x-2 top-[3.75rem] z-40 rounded-lg border border-line bg-surface shadow-pop sm:absolute sm:inset-x-auto sm:right-0 sm:top-12 sm:w-[380px]">
          <div className="flex items-center justify-between border-b border-line px-4 py-3">
            <p className="font-semibold">Thông báo</p>
            {count > 0 && <button onClick={markAll} className="text-sm font-medium text-primary hover:underline">Đánh dấu đã đọc</button>}
          </div>
          <ul className="max-h-96 divide-y divide-line overflow-auto">
            {unread.data?.items.length === 0 && <li className="px-4 py-6 text-center text-sm text-ink-muted">Không có thông báo mới</li>}
            {unread.data?.items.map(n => (
              <li key={n.id} className="px-4 py-3">
                <p className="text-sm font-medium text-ink">{n.title}</p>
                {n.body && <p className="mt-0.5 line-clamp-2 text-sm text-ink-muted">{n.body}</p>}
                <p className="mt-1 text-xs text-slate-400">{fmtDateTime(n.createdAt)}</p>
              </li>
            ))}
          </ul>
          <Link to="/notifications" onClick={() => setOpen(false)} className="block border-t border-line px-4 py-2.5 text-center text-sm font-medium text-primary hover:bg-slate-50">Xem tất cả</Link>
        </div>
      )}
    </div>
  );
}

/** Company context selector. In the header a single company is shown as text only on wide screens. */
export function CompanySwitcher({ inHeader }: { inHeader?: boolean }) {
  const { me, companyId, setCompany } = useAuth();
  const qc = useQueryClient();
  if (!me || me.companies.length === 0) return null;
  const current = me.companies.find(c => c.id === companyId);
  if (me.companies.length === 1) return <span title={current?.companyName} className={cx('min-w-0 max-w-[200px] items-center gap-1.5 text-sm text-ink-muted', inHeader ? 'hidden 2xl:flex' : 'flex')}><Building className="h-4 w-4 shrink-0" aria-hidden /><span className="truncate">{current?.companyName}</span></span>;
  return (
    <label className="relative flex items-center">
      <span className="sr-only">Công ty đang làm việc</span>
      <select value={companyId ?? ''} onChange={e => { setCompany(Number(e.target.value)); qc.invalidateQueries(); }}
        className="h-10 max-w-[220px] appearance-none truncate rounded-lg border border-line bg-surface pl-3 pr-8 text-sm">
        {me.companies.map(c => <option key={c.id} value={c.id}>{c.companyName}</option>)}
      </select>
      <ChevronDown className="pointer-events-none absolute right-2.5 top-1/2 h-4 w-4 -translate-y-1/2 text-ink-muted" aria-hidden />
    </label>
  );
}

/** Desktop avatar menu: profile, password, security, menu settings and logout. */
function UserMenu() {
  const [open, setOpen] = useState(false);
  const box = useRef<HTMLDivElement>(null);
  useOutside(box, () => setOpen(false));
  const { me, logout } = useAuth();
  const nav = useNavigate();
  if (!me) return null;
  const item = 'flex items-center gap-3 px-4 py-2.5 text-sm hover:bg-slate-50';
  const close = () => setOpen(false);
  return (
    <div ref={box} className="relative">
      <button type="button" onClick={() => setOpen(o => !o)} aria-haspopup="menu" aria-expanded={open} aria-label="Tài khoản" title={me.fullName}
        className="flex h-10 shrink-0 items-center gap-2 rounded-lg p-1 hover:bg-slate-100">
        <span className="flex h-8 w-8 items-center justify-center rounded-full bg-navy text-xs font-semibold text-white">{initials(me.fullName)}</span>
        <span className="hidden max-w-[160px] text-left 2xl:block"><span className="block truncate whitespace-nowrap text-sm font-medium leading-tight">{me.fullName}</span><span className="block text-xs text-ink-muted">{me.userName}</span></span>
      </button>
      {open && (
        <div className="absolute right-0 top-12 z-40 w-60 rounded-lg border border-line bg-surface py-1 shadow-pop">
          <div className="border-b border-line px-4 py-3"><p className="truncate text-sm font-medium">{me.fullName}</p><p className="truncate text-xs text-ink-muted">{me.email || me.userName}</p></div>
          <div role="menu" aria-label="Tài khoản">
            <Link role="menuitem" to="/me" onClick={close} className={item}><BI.UserRound className="h-4 w-4 text-primary" aria-hidden />Thông tin cá nhân</Link>
            <Link role="menuitem" to="/me?tab=password" onClick={close} className={item}><BI.KeyRound className="h-4 w-4 text-primary" aria-hidden />Đổi mật khẩu</Link>
            <Link role="menuitem" to="/settings/security" onClick={close} className={item}><BI.ShieldCheck className="h-4 w-4 text-primary" aria-hidden />Bảo mật &amp; đăng nhập</Link>
            <Link role="menuitem" to="/settings/menu" onClick={close} className={item}><BI.SlidersHorizontal className="h-4 w-4 text-primary" aria-hidden />Tùy chỉnh menu</Link>
            <button role="menuitem" onClick={async () => { close(); await logout(); queryClient.clear(); nav('/login', { replace: true }); }}
              className={cx(item, 'w-full border-t border-line text-left text-danger hover:bg-danger-soft')}><LogOut className="h-4 w-4" aria-hidden />Đăng xuất</button>
          </div>
        </div>
      )}
    </div>
  );
}

/**
 * Phone avatar (top right): opens the account screen full-screen – profile, password, security, the QR scanner that signs a
 * computer in, the company switcher (several companies), menu settings and logout. Shared dialog: focus trap, Esc, focus restore.
 */
function MobileAccount() {
  const [open, setOpen] = useState(false);
  const { me, logout } = useAuth();
  const nav = useNavigate();
  if (!me) return null;
  const close = () => setOpen(false);
  const row = 'flex min-h-[52px] items-center gap-4 px-4 text-[15px] text-ink hover:bg-slate-50';
  const links = [
    { to: '/me', label: 'Thông tin cá nhân', icon: BI.UserRound },
    { to: '/me?tab=password', label: 'Đổi mật khẩu', icon: BI.KeyRound },
    { to: '/settings/security', label: 'Bảo mật & đăng nhập', icon: BI.ShieldCheck },
    { to: '/qr/scan', label: 'Quét QR đăng nhập máy tính', icon: BI.ScanLine },
    { to: '/settings/menu', label: 'Tùy chỉnh menu', icon: BI.SlidersHorizontal },
  ];
  return (
    <>
      <button type="button" onClick={() => setOpen(true)} aria-haspopup="dialog" aria-expanded={open} aria-label="Tài khoản" title={me.fullName}
        className="flex h-10 w-10 shrink-0 items-center justify-center rounded-lg hover:bg-slate-100">
        <span className="flex h-8 w-8 items-center justify-center rounded-full bg-navy text-xs font-semibold text-white" aria-hidden>{initials(me.fullName)}</span>
      </button>
      <Modal open={open} onClose={close} placement="full" initialFocus="dialog" title="Tài khoản">
        <div className="mx-auto max-w-lg space-y-5">
          <div className="flex items-center gap-4">
            <span className="flex h-14 w-14 shrink-0 items-center justify-center rounded-full bg-navy text-lg font-semibold text-white" aria-hidden>{initials(me.fullName)}</span>
            <div className="min-w-0"><p className="truncate text-lg font-semibold text-ink">{me.fullName}</p><p className="truncate text-sm text-ink-muted">{me.email || me.userName}</p></div>
          </div>
          {me.companies.length > 1 && <div className="[&_label]:w-full [&_select]:w-full [&_select]:max-w-none"><CompanySwitcher /></div>}
          <ul className="divide-y divide-line overflow-hidden rounded-card border border-line">
            {links.map(l => (
              <li key={l.to}><Link to={l.to} onClick={close} className={row}><l.icon className="h-5 w-5 shrink-0 text-primary" aria-hidden /><span className="flex-1">{l.label}</span><ChevronRight className="h-4 w-4 text-slate-400" aria-hidden /></Link></li>
            ))}
          </ul>
          <button type="button" onClick={async () => { close(); await logout(); queryClient.clear(); nav('/login', { replace: true }); }}
            className="flex h-12 w-full items-center justify-center gap-2 rounded-card border border-line text-[15px] font-medium text-danger hover:bg-danger-soft">
            <LogOut className="h-5 w-5" aria-hidden />Đăng xuất
          </button>
        </div>
      </Modal>
    </>
  );
}

/** Phone: opens the function menu as a drawer from the left. */
function MobileMenuButton() {
  const open = useUi(s => s.mobileNavOpen);
  const setOpen = useUi(s => s.setMobileNav);
  return (
    <button type="button" onClick={() => setOpen(true)} aria-haspopup="dialog" aria-expanded={open} aria-label="Menu" title="Menu"
      className={cx('flex h-10 w-10 shrink-0 items-center justify-center rounded-lg', open ? 'bg-primary-soft text-primary' : 'text-ink hover:bg-slate-100')}>
      <Menu className="h-6 w-6" aria-hidden />
    </button>
  );
}

export function Header() {
  return (
    <header className="sticky top-0 z-20 border-b border-line bg-surface/95 backdrop-blur">
      <div className="flex h-14 items-center gap-1 px-2 lg:hidden">
        <MobileMenuButton />
        <div className="ml-1 mr-1 min-w-0 flex-1"><Breadcrumb /></div>
        <CommandBox />
        <Notifications />
        <MobileAccount />
      </div>
      <div className="hidden h-16 items-center gap-4 px-6 lg:flex">
        <div className="min-w-[180px] flex-1"><Breadcrumb /></div>
        <GlobalSearch />
        <CommandBox shortcut />
        <CompanySwitcher inHeader />
        <QuickCreate />
        <Notifications />
        <UserMenu />
      </div>
    </header>
  );
}
