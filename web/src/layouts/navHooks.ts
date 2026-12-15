import { useEffect, useMemo } from 'react';
import { useLocation } from 'react-router-dom';
import { useAuth } from '../stores/authStore';
import { useNav } from '../stores/navStore';
import { groupOfPath, navGroups, type NavGroup } from './navigation';

/** Groups and items the signed-in user may open (UX only – each route and API checks the permission again). */
export function useVisibleNav(): NavGroup[] {
  const me = useAuth(s => s.me);
  return useMemo(() => {
    const can = (perms?: string[]) => !perms || (!!me && perms.some(p => me.permissions.includes(p)));
    return navGroups.map(g => ({ ...g, items: g.items.filter(i => can(i.perms)) })).filter(g => g.items.length > 0);
  }, [me]);
}

/** Loads this account's pinned screens and opens the group of the current page. */
export function useNavSync() {
  const userId = useAuth(s => s.me?.userId);
  const loadFavorites = useNav(s => s.loadFavorites);
  const openGroup = useNav(s => s.openGroup);
  const { pathname } = useLocation();
  useEffect(() => { if (userId != null) loadFavorites(userId); }, [userId, loadFavorites]);
  useEffect(() => { const g = groupOfPath(pathname); if (g) openGroup(g); }, [pathname, openGroup]);
}
