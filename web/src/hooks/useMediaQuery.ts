import { useSyncExternalStore } from 'react';
/** false where matchMedia is missing (old browsers, jsdom), so callers fall back to the full/desktop layout. */
const mql = (query: string) => (typeof window !== 'undefined' && typeof window.matchMedia === 'function' ? window.matchMedia(query) : null);
export function useMediaQuery(query: string): boolean {
  return useSyncExternalStore(
    cb => { const m = mql(query); m?.addEventListener('change', cb); return () => m?.removeEventListener('change', cb); },
    () => mql(query)?.matches ?? false,
    () => false,
  );
}
export const useIsDesktop = () => useMediaQuery('(min-width: 1024px)');
