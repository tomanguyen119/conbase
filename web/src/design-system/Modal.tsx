import { useEffect, useId, useRef, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { X } from 'lucide-react';
import { cx } from './cx';

interface ModalProps { open: boolean; onClose: () => void; title: ReactNode; description?: ReactNode; children: ReactNode; footer?: ReactNode; size?: 'sm' | 'md' | 'lg' | 'xl'; placement?: 'center' | 'left' | 'full';
  /** 'dialog' focuses the dialog itself on open (no phone keyboard popping up for a search box); default focuses the first field. */
  initialFocus?: 'field' | 'dialog';
  /** 'dark' = navy panel like the desktop sidebar (the phone menu drawer). */
  tone?: 'light' | 'dark' }
const widths = { sm: 'sm:max-w-md', md: 'sm:max-w-xl', lg: 'sm:max-w-3xl', xl: 'sm:max-w-5xl' };

/**
 * Accessible dialog: focus trap, Esc to close, restores focus. Renders as a bottom sheet on mobile; placement="left" renders a
 * full-height drawer that slides in from the left edge (the phone menu at the top left); placement="full" fills the whole screen
 * (the phone account menu under the avatar).
 */
export function Modal({ open, onClose, title, description, children, footer, size = 'md', placement = 'center', initialFocus = 'field', tone = 'light' }: ModalProps) {
  const ref = useRef<HTMLDivElement>(null);
  const titleId = useId();
  const descId = useId();
  const closeRef = useRef(onClose);
  closeRef.current = onClose;

  useEffect(() => {
    if (!open) return;
    const prev = document.activeElement as HTMLElement | null;
    const node = ref.current!;
    const focusables = () => Array.from(node.querySelectorAll<HTMLElement>('a[href],button:not([disabled]),input:not([disabled]),select:not([disabled]),textarea:not([disabled]),[tabindex]:not([tabindex="-1"])'));
    (initialFocus === 'dialog' ? node : focusables().find(el => el.dataset.autofocus !== undefined || ['INPUT', 'SELECT', 'TEXTAREA'].includes(el.tagName)) ?? node).focus();
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') { e.stopPropagation(); closeRef.current(); }
      if (e.key === 'Tab') {
        const f = focusables(); if (!f.length) return;
        const first = f[0], last = f[f.length - 1];
        if (e.shiftKey && document.activeElement === first) { e.preventDefault(); last.focus(); }
        else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first.focus(); }
      }
    };
    document.addEventListener('keydown', onKey);
    const overflow = document.body.style.overflow;
    document.body.style.overflow = 'hidden';
    return () => { document.removeEventListener('keydown', onKey); document.body.style.overflow = overflow; prev?.focus?.(); };
  }, [open, initialFocus]);

  if (!open) return null;
  const drawer = placement === 'left', full = placement === 'full', dark = tone === 'dark';
  return createPortal(
    <div className={cx('fixed inset-0 z-50 flex', full ? '' : drawer ? 'justify-start' : 'items-end justify-center sm:items-center sm:p-4')}>
      <div className="absolute inset-0 bg-slate-900/50" onClick={onClose} aria-hidden />
      <div ref={ref} role="dialog" aria-modal="true" aria-labelledby={titleId} aria-describedby={description ? descId : undefined} tabIndex={-1}
        className={cx('relative flex flex-col shadow-pop outline-none', dark ? 'bg-navy text-slate-300' : 'bg-surface',
          full ? 'h-full w-full pt-[env(safe-area-inset-top)]' : drawer ? 'h-full w-[min(88vw,380px)] animate-drawer-in pt-[env(safe-area-inset-top)]' : cx('max-h-[92vh] w-full rounded-t-2xl sm:rounded-card', widths[size]))}>
        <div className={cx('flex items-start justify-between gap-4 border-b px-5 py-4', dark ? 'border-white/10' : 'border-line')}>
          <div>
            <h2 id={titleId} className={cx('text-lg font-semibold', dark ? 'text-white' : 'text-ink')}>{title}</h2>
            {description && <p id={descId} className="mt-0.5 text-sm text-ink-muted">{description}</p>}
          </div>
          <button type="button" onClick={onClose} aria-label="Đóng" className={cx('-m-2 rounded-lg p-2', dark ? 'text-slate-300 hover:bg-white/10 hover:text-white' : 'text-ink-muted hover:bg-slate-100')}><X className="h-5 w-5" /></button>
        </div>
        <div className={cx('min-h-0 overflow-y-auto px-5 py-4', dark && 'scroll-dark', (drawer || full) && 'flex-1 pb-[max(1rem,env(safe-area-inset-bottom))]')}>{children}</div>
        {footer && <div className="flex flex-col-reverse gap-2 border-t border-line px-5 py-3 pb-[max(0.75rem,env(safe-area-inset-bottom))] sm:flex-row sm:justify-end">{footer}</div>}
      </div>
    </div>,
    document.body,
  );
}
