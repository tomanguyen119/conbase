import { useSyncExternalStore } from 'react';
export function useMediaQuery(query: string): boolean {
  return useSyncExternalStore(
    cb => { const m = window.matchMedia(query); m.addEventListener('change', cb); return () => m.removeEventListener('change', cb); },
    () => window.matchMedia(query).matches,
    () => false,
  );
}
export const useIsDesktop = () => useMediaQuery('(min-width: 1024px)');
