import { useEffect, useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useLocation } from 'react-router-dom';
import { watermarkApi } from '../services/watermarkApi';
import { groupOfPath } from '../layouts/navigation';
import { buildTile, showsOn } from './watermarkTile';

const PHONE = '(max-width: 639px)';

function useCompact() {
  const [compact, setCompact] = useState(() => typeof window !== 'undefined' && !!window.matchMedia?.(PHONE).matches);
  useEffect(() => {
    const mq = window.matchMedia?.(PHONE);
    if (!mq) return;
    const on = () => setCompact(mq.matches);
    mq.addEventListener('change', on);
    return () => mq.removeEventListener('change', on);
  }, []);
  return compact;
}

/**
 * Screen watermark (Cài đặt → Bảo mật → Watermark, "Watermark trên giao diện"). Driven only by the server: the text is rendered there from
 * the signed-in user's identity and the tenant policy. Decorative: aria-hidden, pointer-events none, below menus and dialogs.
 * It identifies who looked at a screen – it cannot stop screenshots or photos.
 */
export function UiWatermark() {
  const q = useQuery({ queryKey: ['watermark', 'ui'], queryFn: watermarkApi.ui, staleTime: 5 * 60_000, retry: false, refetchOnWindowFocus: true });
  const { pathname } = useLocation();
  const compact = useCompact();
  const ui = q.data;
  const tile = useMemo(() => (ui?.enabled ? buildTile(ui, compact) : null), [ui, compact]);
  if (!ui?.enabled || !tile || !showsOn(ui.screens, groupOfPath(pathname))) return null;
  return (
    <div aria-hidden="true" data-testid="ui-watermark" data-screens={ui.screens.join(',')}
      className="pointer-events-none fixed inset-0 z-[35] select-none print:fixed"
      style={{
        backgroundImage: tile.image, backgroundRepeat: tile.repeat ? 'repeat' : 'no-repeat',
        backgroundPosition: tile.backgroundPosition, backgroundSize: `${tile.width}px ${tile.height}px`,
      }} />
  );
}
