import type { TokenResponse } from '../types/api';

// Access token lives in memory only. The refresh token is kept in sessionStorage (tab-scoped) so a reload keeps the session
// while closing the tab ends it. The server rotates it on every use and revokes the family on reuse.
const RT = 'conbase.rt';
const CO = 'conbase.company';

export const tokenStore = {
  accessToken: null as string | null,
  get refreshToken() { return sessionStorage.getItem(RT); },
  get companyId(): number | null { const v = localStorage.getItem(CO); return v ? Number(v) : null; },
  set(t: TokenResponse) { this.accessToken = t.accessToken; sessionStorage.setItem(RT, t.refreshToken); },
  setCompany(id: number | null) { if (id) localStorage.setItem(CO, String(id)); else localStorage.removeItem(CO); },
  clear() { this.accessToken = null; sessionStorage.removeItem(RT); },
};
