import { create } from 'zustand';

const KEY = 'conbase.sidebar';
interface UiState { sidebarCollapsed: boolean; toggleSidebar: () => void; mobileNavOpen: boolean; setMobileNav: (v: boolean) => void }
export const useUi = create<UiState>(set => ({
  sidebarCollapsed: localStorage.getItem(KEY) === '1',
  toggleSidebar: () => set(s => { localStorage.setItem(KEY, s.sidebarCollapsed ? '0' : '1'); return { sidebarCollapsed: !s.sidebarCollapsed }; }),
  mobileNavOpen: false,
  setMobileNav: v => set({ mobileNavOpen: v }),
}));
