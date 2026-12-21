import { create } from 'zustand';
import { parseLayout, type NavLayout } from '../layouts/navLayout';
import { preferenceApi } from '../services/api';
import { businessConfigApi } from '../services/businessConfigApi';
import { disabledPathsOf } from '../modules/businessConfig/model';

/**
 * Menu preferences (nothing sensitive). On this device: which groups are open and which screens the user pinned (per
 * account so a shared computer does not mix two people's shortcuts). On the server, so it follows the user to every
 * device: their own menu arrangement ("nav.layout"); a per-account copy is cached here so the menu does not jump on load.
 */
const OPEN_KEY = 'conbase.nav.open';
const favKey = (userId: number) => `conbase.nav.fav.${userId}`;
const layoutKey = (userId: number) => `conbase.nav.layout.${userId}`;
export const NAV_LAYOUT_PREF = 'nav.layout';
const MAX_FAV = 8;

function read<T>(key: string, fallback: T): T {
  try { const v = localStorage.getItem(key); return v ? (JSON.parse(v) as T) : fallback; } catch { return fallback; }
}
function write(key: string, value: unknown) {
  try { localStorage.setItem(key, JSON.stringify(value)); } catch { /* private mode / quota: keep it in memory only */ }
}
const strings = (v: unknown): string[] => (Array.isArray(v) ? v.filter((x): x is string => typeof x === 'string') : []);

interface NavState {
  open: string[];
  favorites: string[];
  favUser: number | null;
  toggleGroup: (key: string) => void;
  openGroup: (key: string) => void;
  loadFavorites: (userId: number) => void;
  toggleFavorite: (to: string) => void;
  layout: NavLayout | null;
  layoutUser: number | null;
  loadLayout: (userId: number) => Promise<void>;
  saveLayout: (layout: NavLayout) => Promise<void>;
  resetLayout: () => Promise<void>;
  /** Đợt 5: menu paths of modules switched off for the current company (hidden from the menu). */
  disabledPaths: string[];
  loadModuleState: () => Promise<void>;
}

export const useNav = create<NavState>((set, get) => ({
  open: strings(read(OPEN_KEY, ['home'])),
  favorites: [],
  favUser: null,
  toggleGroup: key => set(s => {
    const open = s.open.includes(key) ? s.open.filter(k => k !== key) : [...s.open, key];
    write(OPEN_KEY, open);
    return { open };
  }),
  openGroup: key => { if (!get().open.includes(key)) get().toggleGroup(key); },
  loadFavorites: userId => { if (get().favUser !== userId) set({ favUser: userId, favorites: strings(read(favKey(userId), [])).slice(0, MAX_FAV) }); },
  toggleFavorite: to => set(s => {
    const favorites = s.favorites.includes(to) ? s.favorites.filter(f => f !== to) : [...s.favorites, to].slice(-MAX_FAV);
    if (s.favUser != null) write(favKey(s.favUser), favorites);
    return { favorites };
  }),
  layout: null,
  layoutUser: null,
  loadLayout: async userId => {
    if (get().layoutUser === userId) return;
    set({ layoutUser: userId, layout: parseLayout(read(layoutKey(userId), null)) });
    try {
      const res = await preferenceApi.get(NAV_LAYOUT_PREF);
      if (get().layoutUser !== userId) return; // signed out / switched account meanwhile
      const layout = parseLayout(res.value);
      write(layoutKey(userId), layout);
      set({ layout });
    } catch { /* offline or server error: keep the cached (or default) menu */ }
  },
  saveLayout: async layout => {
    const res = await preferenceApi.save(NAV_LAYOUT_PREF, layout);
    const saved = parseLayout(res.value) ?? layout;
    const u = get().layoutUser;
    if (u != null) write(layoutKey(u), saved);
    set({ layout: saved });
  },
  disabledPaths: [],
  loadModuleState: async () => {
    try { set({ disabledPaths: disabledPathsOf((await businessConfigApi.menuState()).disabled) }); }
    catch { /* offline or server error: keep the current menu (the server still refuses switched-off modules) */ }
  },
  resetLayout: async () => {
    await preferenceApi.reset(NAV_LAYOUT_PREF);
    const u = get().layoutUser;
    if (u != null) write(layoutKey(u), null);
    set({ layout: null });
  },
}));
