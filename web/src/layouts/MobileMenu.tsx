import { useEffect } from 'react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import { LogOut, ScanLine, ShieldCheck, UserRound } from 'lucide-react';
import { Modal } from '../design-system';
import { queryClient } from '../services/queryClient';
import { useAuth } from '../stores/authStore';
import { useUi } from '../stores/uiStore';
import { initials } from '../utils/format';
import { CompanySwitcher } from './Header';
import { NavMenu } from './NavMenu';

/**
 * Phone menu (opened from the "Menu" button at the top right, as a drawer from the right edge): the same functions as the desktop sidebar, the user's own pages and the
 * QR scanner that signs the computer in. Uses the shared dialog (focus trap, Esc, focus restore); the first focus goes to the
 * QR tile rather than the search box so the phone keyboard does not pop up.
 */
export function MobileMenu() {
  const open = useUi(s => s.mobileNavOpen);
  const setOpen = useUi(s => s.setMobileNav);
  const { me, logout } = useAuth();
  const nav = useNavigate();
  const { pathname } = useLocation();
  const close = () => setOpen(false);
  useEffect(() => { setOpen(false); }, [pathname, setOpen]);
  if (!me) return null;

  const tile = 'flex min-h-[72px] flex-col items-center justify-center gap-1.5 rounded-lg border border-line bg-surface px-2 py-3 text-center text-xs font-medium text-ink hover:bg-slate-50';
  return (
    <Modal open={open} onClose={close} size="sm" placement="right"
      title={<span className="flex items-center gap-3"><span className="flex h-9 w-9 shrink-0 items-center justify-center rounded-full bg-navy text-xs font-semibold text-white" aria-hidden>{initials(me.fullName)}</span>
        <span className="min-w-0"><span className="block truncate text-base">{me.fullName}</span><span className="block truncate text-xs font-normal text-ink-muted">{me.userName}</span></span></span>}>
      <div className="space-y-4">
        <div className="grid grid-cols-3 gap-2">
          <Link to="/qr/scan" onClick={close} data-autofocus className={`${tile} border-primary/40 bg-primary-soft text-primary`}><ScanLine className="h-6 w-6" aria-hidden />Quét QR đăng nhập máy tính</Link>
          <Link to="/me" onClick={close} className={tile}><UserRound className="h-6 w-6 text-ink-muted" aria-hidden />Cá nhân</Link>
          <Link to="/settings/security" onClick={close} className={tile}><ShieldCheck className="h-6 w-6 text-ink-muted" aria-hidden />Bảo mật</Link>
        </div>
        {me.companies.length > 1 && <div className="[&_label]:w-full [&_select]:w-full [&_select]:max-w-none"><CompanySwitcher /></div>}
        <nav aria-label="Menu chức năng">
          <NavMenu variant="light" onNavigate={close} />
        </nav>
        <button type="button" onClick={async () => { close(); await logout(); queryClient.clear(); nav('/login', { replace: true }); }}
          className="flex h-11 w-full items-center justify-center gap-2 rounded-lg border border-line text-sm font-medium text-danger hover:bg-danger-soft">
          <LogOut className="h-4 w-4" aria-hidden />Đăng xuất
        </button>
      </div>
    </Modal>
  );
}
