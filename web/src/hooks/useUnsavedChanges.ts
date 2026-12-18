import { useEffect } from 'react';
import { useBlocker } from 'react-router-dom';

/**
 * Warns before leaving a page with unsaved changes: the browser's own prompt on reload/close, and a blocker for in-app navigation
 * (the page shows its confirm dialog while `blocker.state === 'blocked'` and calls proceed()/reset()).
 */
export function useUnsavedChanges(dirty: boolean) {
  useEffect(() => {
    if (!dirty) return;
    const h = (e: BeforeUnloadEvent) => { e.preventDefault(); e.returnValue = ''; };
    window.addEventListener('beforeunload', h);
    return () => window.removeEventListener('beforeunload', h);
  }, [dirty]);
  return useBlocker(({ currentLocation, nextLocation }) => dirty && currentLocation.pathname !== nextLocation.pathname);
}
