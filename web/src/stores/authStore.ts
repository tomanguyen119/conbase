import { create } from 'zustand';
import { authApi } from '../services/api';
import { http } from '../services/http';
import { tokenStore } from '../services/tokenStore';
import type { Me } from '../types/api';

type Status = 'loading' | 'anonymous' | 'authenticated';

interface AuthState {
  status: Status;
  me: Me | null;
  companyId: number | null;
  bootstrap: () => Promise<void>;
  login: (tenant: string, user: string, password: string) => Promise<void>;
  logout: () => Promise<void>;
  reloadMe: () => Promise<void>;
  setCompany: (id: number) => void;
  can: (...perms: string[]) => boolean;
  reset: () => void;
}

function pickCompany(me: Me): number | null {
  const saved = tokenStore.companyId;
  if (saved && me.companies.some(c => c.id === saved)) return saved;
  return (me.companies.find(c => c.isDefault) ?? me.companies[0])?.id ?? null;
}

export const useAuth = create<AuthState>((set, get) => ({
  status: 'loading',
  me: null,
  companyId: null,
  async bootstrap() {
    if (!tokenStore.refreshToken) { set({ status: 'anonymous' }); return; }
    let r = await http.refreshTokens();
    if (r === 'error') { await new Promise(res => setTimeout(res, 1500)); r = await http.refreshTokens(); }
    if (r !== 'ok') {
      if (r === 'invalid') tokenStore.clear(); // transient failure keeps the refresh token so a reload can recover
      set({ status: 'anonymous' }); return;
    }
    try { await get().reloadMe(); } catch { tokenStore.clear(); set({ status: 'anonymous', me: null }); }
  },
  async login(tenant, user, password) {
    const tokens = await authApi.login(tenant.trim(), user.trim(), password);
    tokenStore.set(tokens);
    await get().reloadMe();
  },
  async reloadMe() {
    const me = await authApi.me();
    const companyId = pickCompany(me);
    tokenStore.setCompany(companyId);
    set({ me, companyId, status: 'authenticated' });
  },
  async logout() {
    const rt = tokenStore.refreshToken;
    try { if (rt) await authApi.logout(rt); } catch { /* server unreachable: still clear locally */ }
    get().reset();
  },
  setCompany(id) { tokenStore.setCompany(id); set({ companyId: id }); },
  can(...perms) {
    const me = get().me;
    if (!me) return false;
    return perms.some(p => me.permissions.includes(p));
  },
  reset() { tokenStore.clear(); set({ status: 'anonymous', me: null }); },
}));
