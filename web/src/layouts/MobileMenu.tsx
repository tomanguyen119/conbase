import { useEffect } from 'react';
import { Link, useLocation } from 'react-router-dom';
import { Modal } from '../design-system';
import { useAuth } from '../stores/authStore';
import { useUi } from '../stores/uiStore';
import { NavMenu } from './NavMenu';
import { ConbaseLogo } from '../components/brand/ConbaseLogo';

/**
 * Phone menu (opened from the "Menu" button at the top left, as a drawer from the left edge): only the functions – the same
 * groups, search and pins as the desktop sidebar. Account, security, QR sign-in, company and logout live under the avatar at the
 * top right. Uses the shared dialog (focus trap, Esc, focus restore); focus starts on the drawer, not the search box, so the
 * phone keyboard does not pop up.
 */
export function MobileMenu() {
  const open = useUi(s => s.mobileNavOpen);
  const setOpen = useUi(s => s.setMobileNav);
  const me = useAuth(s => s.me);
  const { pathname } = useLocation();
  const close = () => setOpen(false);
  useEffect(() => { setOpen(false); }, [pathname, setOpen]);
  if (!me) return null;
  return (
    <Modal open={open} onClose={close} size="sm" placement="left" initialFocus="dialog" tone="dark"
      title={<><Link to="/" onClick={close} aria-label="Về trang chủ" className="inline-flex rounded-lg"><span aria-hidden><ConbaseLogo tone="inverse" /></span></Link><span className="sr-only">Menu</span></>}>
      <nav aria-label="Menu chức năng">
        <NavMenu variant="dark" onNavigate={close} />
      </nav>
    </Modal>
  );
}
