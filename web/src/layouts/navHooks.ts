import { useEffect, useMemo } from 'react';
import { useLocation } from 'react-router-dom';
import { useAuth } from '../stores/authStore';
import { useNav } from '../stores/navStore';
import { applyLayout } from './navLayout';
import { groupOfPath, navGroups, type NavGroup } from './navigation';

/** The menu as this user arranged it (or the default), before permissions. */
export function useArrangedNav(): NavGroup[] {
  const layout = useNav(s => s.layout);
  return useMemo(() => applyLayout(navGroups, layout), [layout]);
}

/** Groups and items the signed-in user may open, in the user's own arrangement (UX only – each route and API checks the permission again). */
export function useVisibleNav(): NavGroup[] {
  const me = useAuth(s => s.me);
  const arranged = useArrangedNav();
  return useMemo(() => {
    const can = (perms?: string[]) => !perms || (!!me && perms.some(p => me.permissions.includes(p)));
    return arranged.map(g => ({ ...g, items: g.items.filter(i => can(i.perms)) })).filter(g => g.items.length > 0);
  }, [me, arranged]);
}

/** Loads this account's pinned screens and menu arrangement, and opens the group of the current page. */
export function useNavSync() {
  const userId = useAuth(s => s.me?.userId);
  const loadFavorites = useNav(s => s.loadFavorites);
  const loadLayout = useNav(s => s.loadLayout);
  const openGroup = useNav(s => s.openGroup);
  const arranged = useArrangedNav();
  const { pathname } = useLocation();
  useEffect(() => { if (userId != null) { loadFavorites(userId); void loadLayout(userId); } }, [userId, loadFavorites, loadLayout]);
  useEffect(() => { const g = groupOfPath(pathname, arranged); if (g) openGroup(g); }, [pathname, openGroup, arranged]);
}
