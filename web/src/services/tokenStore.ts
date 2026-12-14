import type { TokenResponse } from '../types/api';

// Access token: memory only. Refresh token: an HttpOnly, SameSite=Strict cookie (cb_rt, path /api/auth) that scripts cannot read,
// sent only on calls carrying X-Conbase-Client: web. localStorage keeps a non-secret hint ("a session may exist") so a fresh tab
// knows whether to try a silent refresh – it grants nothing by itself.
const HINT = 'conbase.session';
const LEGACY_RT = 'conbase.rt';
const CO = 'conbase.company';

// Earlier builds kept the refresh token in sessionStorage: drop it so no long-lived secret stays in script-readable storage.
try { sessionStorage.removeItem(LEGACY_RT); } catch { /* storage unavailable */ }

export const tokenStore = {
  accessToken: null as string | null,
  /** True when a refresh cookie may exist (the server decides). */
  get hasSession() { return localStorage.getItem(HINT) === '1'; },
  get companyId(): number | null { const v = localStorage.getItem(CO); return v ? Number(v) : null; },
  set(t: Pick<TokenResponse, 'accessToken'>) { this.accessToken = t.accessToken; localStorage.setItem(HINT, '1'); },
  setCompany(id: number | null) { if (id) localStorage.setItem(CO, String(id)); else localStorage.removeItem(CO); },
  clear() { this.accessToken = null; localStorage.removeItem(HINT); },
};
