import { afterEach, beforeEach, describe, expect, it, onTestFinished, vi } from 'vitest';
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { b64urlToBytes, bytesToB64url } from '../services/webauthn';
import { http, HttpError, withStepUp } from '../services/http';
import { tokenStore } from '../services/tokenStore';
import { authApi } from '../services/api';
import { securityApi, securityAdminApi, signInApi } from '../services/securityApi';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import LoginPage from '../pages/auth/LoginPage';
import SecurityCenterPage from '../pages/security/SecurityCenterPage';
import SecurityPolicyPage from '../pages/security/SecurityPolicyPage';
import QrApprovePage from '../pages/security/QrApprovePage';
import { GlobalStepUp } from '../pages/security/stepUp';
import type { Me } from '../types/api';
import type { LoginResponse, SecurityOverview, TenantSecurityPolicy } from '../types/security';

const me = (permissions: string[], extra: Partial<Me> = {}): Me => ({
  userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false,
  mustChangePassword: false, companies: [], permissions, ...extra,
});
const wrap = (ui: ReactNode, path = '/') =>
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><MemoryRouter initialEntries={[path]}>{ui}</MemoryRouter></QueryClientProvider>);
const session = (token = 'acc'): LoginResponse => ({
  accessToken: token, accessTokenExpiresAt: null, refreshToken: null, refreshTokenExpiresAt: null, mfaRequired: false, mfaToken: null, mfaMethods: null, mfaEnrollRequired: false, emailHint: null,
});
const overview = (o: Partial<SecurityOverview> = {}): SecurityOverview => ({
  totpEnabled: false, emailOtpEnabled: false, emailOtpAllowed: true, passkeyCount: 0, recoveryCodesRemaining: 0, mfaRequiredByPolicy: false, mfaEnrollRequired: false,
  activeSessions: 1, devices: 1, openAlerts: 0, qrLoginEnabled: true, passkeyEnabled: true, email: 'u@x.vn', stepUpUntil: null, ...o,
});
const stepUpError = () => new HttpError(403, { code: 'STEP_UP_REQUIRED', message: 'Thao tác nhạy cảm' });

afterEach(() => { vi.restoreAllMocks(); vi.unstubAllGlobals(); localStorage.clear(); sessionStorage.clear(); tokenStore.accessToken = null; });

describe('base64url (WebAuthn wire format)', () => {
  it('round-trips bytes without padding or url-unsafe characters', () => {
    const bytes = new Uint8Array([0, 1, 2, 250, 251, 252, 253, 254, 255, 62, 63]);
    const s = bytesToB64url(bytes);
    expect(s).not.toMatch(/[+/=]/);
    expect(Array.from(b64urlToBytes(s))).toEqual(Array.from(bytes));
  });
});

describe('web session (refresh token only in an HttpOnly cookie)', () => {
  it('never stores a refresh token in script-readable storage and drops a legacy one', async () => {
    sessionStorage.setItem('conbase.rt', 'legacy');
    vi.resetModules();
    await import('../services/tokenStore');
    expect(sessionStorage.getItem('conbase.rt')).toBeNull();
    tokenStore.set({ accessToken: 'a1' });
    expect(tokenStore.hasSession).toBe(true);
    expect(JSON.stringify({ ...localStorage })).not.toContain('a1');
  });

  it('refreshes with the web client header and an empty body, serialised through a Web Lock', async () => {
    localStorage.setItem('conbase.session', '1');
    const fetchMock = vi.fn().mockResolvedValue(new Response(JSON.stringify({ success: true, data: { accessToken: 'new', accessTokenExpiresAt: '', refreshToken: '', refreshTokenExpiresAt: '' } }), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);
    const request = vi.fn((_n: string, cb: () => Promise<unknown>) => cb());
    vi.stubGlobal('navigator', { ...navigator, locks: { request } });
    expect(await http.refreshTokens()).toBe('ok');
    expect(request).toHaveBeenCalledWith('conbase-refresh', expect.any(Function));
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect(url).toContain('/api/auth/refresh');
    expect((init.headers as Record<string, string>)['X-Conbase-Client']).toBe('web');
    expect(init.body).toBe('{}');
    expect(tokenStore.accessToken).toBe('new');
  });

  it('does not try a refresh without a session hint', async () => {
    const fetchMock = vi.fn();
    vi.stubGlobal('fetch', fetchMock);
    expect(await http.refreshTokens()).toBe('invalid');
    expect(fetchMock).not.toHaveBeenCalled();
  });
});

describe('LoginPage', () => {
  beforeEach(() => {
    useAuth.setState({ me: null, status: 'anonymous' });
    vi.spyOn(authApi, 'site').mockResolvedValue({ resolved: true, tenantName: 'Công ty Xây dựng A' });
  });

  const fillPassword = () => {
    fireEvent.change(screen.getByLabelText(/Tên đăng nhập/), { target: { value: 'admin' } });
    fireEvent.change(screen.getByLabelText(/^Mật khẩu/), { target: { value: 'Secret#12345' } });
    fireEvent.click(screen.getByRole('button', { name: 'Đăng nhập' }));
  };

  it('asks for the second factor and signs in only after it is verified', async () => {
    vi.spyOn(authApi, 'login').mockResolvedValue({ ...session(), accessToken: null, mfaRequired: true, mfaToken: 'mt', mfaMethods: ['TOTP', 'RECOVERY'] });
    const verify = vi.spyOn(signInApi, 'verifyMfa').mockResolvedValue(session('after-mfa'));
    vi.spyOn(authApi, 'me').mockResolvedValue(me([]));
    wrap(<LoginPage />, '/login');
    fillPassword();
    expect(await screen.findByRole('heading', { name: 'Xác thực hai lớp' })).toBeInTheDocument();
    expect(useAuth.getState().status).toBe('anonymous');
    fireEvent.change(screen.getByLabelText(/Mã 6 số/), { target: { value: '123456' } });
    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận' }));
    await waitFor(() => expect(useAuth.getState().status).toBe('authenticated'));
    expect(verify).toHaveBeenCalledWith({ mfaToken: 'mt', method: 'TOTP', code: '123456', rememberDevice: false });
    expect(tokenStore.accessToken).toBe('after-mfa');
  });

  it('takes the enterprise from the link: no enterprise code field, the company is named, the API gets no code', async () => {
    const login = vi.spyOn(authApi, 'login').mockResolvedValue({ ...session(), accessToken: null, mfaRequired: true, mfaToken: 'mt', mfaMethods: ['TOTP'] });
    wrap(<LoginPage />, '/login');
    expect(await screen.findByText('Công ty Xây dựng A')).toBeInTheDocument();
    expect(screen.queryByLabelText(/Mã doanh nghiệp/)).not.toBeInTheDocument();
    fillPassword();
    await waitFor(() => expect(login).toHaveBeenCalledWith('admin', 'Secret#12345'));
  });

  it('offers QR and passkey tabs on a wide screen but only account & password on a phone', async () => {
    const mm = (phone: boolean) => vi.stubGlobal('matchMedia', (q: string) => ({
      matches: phone && q.includes('max-width: 767px'), media: q, onchange: null,
      addEventListener: () => {}, removeEventListener: () => {}, addListener: () => {}, removeListener: () => {}, dispatchEvent: () => false,
    }) as MediaQueryList);
    onTestFinished(() => { vi.unstubAllGlobals(); });
    mm(false);
    const { unmount } = wrap(<LoginPage />, '/login');
    expect(screen.getByRole('tab', { name: 'Mã QR' })).toBeInTheDocument();
    expect(screen.getByRole('tab', { name: 'Passkey' })).toBeInTheDocument();
    unmount();
    mm(true);
    wrap(<LoginPage />, '/login');
    expect(screen.queryByRole('tab', { name: 'Mã QR' })).not.toBeInTheDocument();
    expect(screen.queryByRole('tab', { name: 'Passkey' })).not.toBeInTheDocument();
    expect(screen.getByLabelText(/Tên đăng nhập/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Đăng nhập' })).toBeInTheDocument();
  });

  it('explains a link that belongs to no enterprise', async () => {
    vi.spyOn(authApi, 'site').mockResolvedValue({ resolved: false, tenantName: null });
    wrap(<LoginPage />, '/login');
    expect(await screen.findByText(/chưa được gán cho doanh nghiệp nào/)).toBeInTheDocument();
  });

  it('switches to a recovery code', async () => {
    vi.spyOn(authApi, 'login').mockResolvedValue({ ...session(), accessToken: null, mfaRequired: true, mfaToken: 'mt', mfaMethods: ['TOTP', 'RECOVERY'] });
    const verify = vi.spyOn(signInApi, 'verifyMfa').mockRejectedValue(new HttpError(400, { code: 'VALIDATION', message: 'Mã không đúng', details: { code: ['Mã không đúng.'] } }));
    wrap(<LoginPage />, '/login');
    fillPassword();
    fireEvent.click(await screen.findByRole('button', { name: /Mã khôi phục/ }));
    fireEvent.change(screen.getByLabelText(/^Mã khôi phục/), { target: { value: 'ABCDE-12345' } });
    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận' }));
    expect(await screen.findByText('Mã không đúng.')).toBeInTheDocument();
    expect(verify.mock.calls[0][0]).toMatchObject({ method: 'RECOVERY', code: 'ABCDE-12345' });
  });

  it('shows a QR code with the matching number and signs in once the phone approves', async () => {
    vi.spyOn(signInApi, 'qrStart').mockResolvedValue({ code: 'c'.repeat(43), pollSecret: 'p'.repeat(43), matchNumber: 47, expiresAt: '', expiresInSeconds: 90 });
    vi.spyOn(signInApi, 'qrCancel').mockResolvedValue('CANCELLED');
    const poll = vi.spyOn(signInApi, 'qrPoll').mockResolvedValueOnce({ status: 'SCANNED', login: null }).mockResolvedValue({ status: 'CONSUMED', login: session('qr') });
    vi.spyOn(authApi, 'me').mockResolvedValue(me([]));
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      wrap(<LoginPage />, '/login');
      fireEvent.click(screen.getByRole('tab', { name: 'Mã QR' }));
      expect(await screen.findByRole('img', { name: /Mã QR đăng nhập/ })).toBeInTheDocument();
      expect(screen.getByLabelText('Số xác nhận 47')).toBeInTheDocument();
      await act(async () => { await vi.advanceTimersByTimeAsync(2100); });
      expect(await screen.findByText(/Đã quét/)).toBeInTheDocument();
      await act(async () => { await vi.advanceTimersByTimeAsync(2100); });
      await waitFor(() => expect(useAuth.getState().status).toBe('authenticated'));
      expect(poll).toHaveBeenCalledWith('p'.repeat(43));
      expect(tokenStore.accessToken).toBe('qr');
    } finally { vi.useRealTimers(); }
  });
});

describe('SecurityCenterPage', () => {
  beforeEach(() => useAuth.setState({ me: me([]), status: 'authenticated' }));

  it('asks to re-authenticate before TOTP setup, then shows the QR once and returns recovery codes', async () => {
    vi.spyOn(securityApi, 'overview').mockResolvedValue(overview());
    vi.spyOn(securityApi, 'passkeys').mockResolvedValue([]);
    const setup = vi.spyOn(securityApi, 'totpSetup').mockRejectedValueOnce(stepUpError())
      .mockResolvedValue({ secret: 'JBSWY3DPEHPK3PXP', otpAuthUri: 'otpauth://totp/CONBASE:u?secret=JBSWY3DPEHPK3PXP&issuer=CONBASE', expiresAt: '2030-01-01T00:00:00Z' });
    const stepUp = vi.spyOn(securityApi, 'stepUp').mockResolvedValue({ until: '' });
    vi.spyOn(securityApi, 'totpConfirm').mockResolvedValue({ enabled: true, recoveryCodes: ['AAAAA-11111', 'BBBBB-22222'] });
    wrap(<SecurityCenterPage />, '/settings/security?tab=mfa');
    fireEvent.click(await screen.findByRole('button', { name: 'Thiết lập ứng dụng xác thực' }));
    fireEvent.change(await screen.findByLabelText(/Mật khẩu hiện tại/), { target: { value: 'pw' } });
    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận' }));
    expect(await screen.findByRole('img', { name: /thiết lập ứng dụng xác thực/ })).toBeInTheDocument();
    expect(stepUp).toHaveBeenCalledWith({ password: 'pw' });
    expect(setup).toHaveBeenCalledTimes(2);
    fireEvent.change(screen.getByLabelText(/^Mã xác thực/), { target: { value: '654321' } });
    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận & bật' }));
    expect(await screen.findByText('AAAAA-11111')).toBeInTheDocument();
    expect(screen.queryByLabelText('Khóa thiết lập')).toBeNull(); // the secret is gone once set up
    expect(screen.getByRole('button', { name: 'Hoàn tất' })).toBeDisabled();
  });

  it('does not offer to switch off the last factor when the tenant requires MFA', async () => {
    vi.spyOn(securityApi, 'overview').mockResolvedValue(overview({ totpEnabled: true, mfaRequiredByPolicy: true, recoveryCodesRemaining: 10 }));
    vi.spyOn(securityApi, 'passkeys').mockResolvedValue([]);
    wrap(<SecurityCenterPage />, '/settings/security?tab=mfa');
    expect(await screen.findByRole('button', { name: 'Tắt ứng dụng xác thực' })).toBeDisabled();
  });

  it('lists sessions and ends another one', async () => {
    vi.spyOn(securityApi, 'overview').mockResolvedValue(overview({ activeSessions: 2 }));
    vi.spyOn(securityApi, 'devices').mockResolvedValue([]);
    const base = { ipAddress: '10.0.0.1', userAgent: null, authMethod: 'PASSWORD', mfaMethod: 'TOTP', createdAt: '2026-01-01T00:00:00Z', lastSeenAt: '2026-01-01T00:00:00Z', expiresAt: '2026-02-01T00:00:00Z' };
    vi.spyOn(securityApi, 'sessions').mockResolvedValue([
      { ...base, sessionId: 'a', deviceName: 'Chrome trên Windows', isCurrent: true },
      { ...base, sessionId: 'b', deviceName: 'Safari trên iOS', isCurrent: false },
    ]);
    const revoke = vi.spyOn(securityApi, 'revokeSession').mockResolvedValue(true);
    wrap(<SecurityCenterPage />, '/settings/security?tab=sessions');
    expect(await screen.findByText('Phiên này')).toBeInTheDocument();
    fireEvent.click(screen.getAllByRole('button', { name: 'Kết thúc' })[1]);
    fireEvent.click(await screen.findByRole('button', { name: 'Kết thúc phiên' }));
    await waitFor(() => expect(revoke).toHaveBeenCalledWith('b'));
  });

  it('tells a user who must enrol why the rest of the app is closed', async () => {
    useAuth.setState({ me: me([], { mfaEnrollRequired: true }), status: 'authenticated' });
    vi.spyOn(securityApi, 'overview').mockResolvedValue(overview({ mfaEnrollRequired: true, mfaRequiredByPolicy: true }));
    wrap(<SecurityCenterPage />, '/settings/security');
    expect(await screen.findByText(/Doanh nghiệp yêu cầu xác thực hai lớp/)).toBeInTheDocument();
  });
});

describe('QrApprovePage', () => {
  it('approves only with the number chosen by the user and clears the code from the address bar', async () => {
    window.history.replaceState(null, '', '/qr#c=' + 'x'.repeat(43));
    vi.spyOn(securityApi, 'qrScan').mockResolvedValue({ requestIp: '203.0.113.9', device: 'Edge trên Windows', requestedAt: '2026-01-01T00:00:00Z', expiresAt: '2026-01-01T00:01:30Z', numberChoices: [12, 47, 83] });
    const approve = vi.spyOn(securityApi, 'qrApprove').mockResolvedValue(true);
    wrap(<QrApprovePage />, '/qr');
    fireEvent.click(await screen.findByRole('button', { name: 'Số 47' }));
    await waitFor(() => expect(approve).toHaveBeenCalledWith('x'.repeat(43), 47));
    expect(await screen.findByText(/Đã xác nhận/)).toBeInTheDocument();
    expect(window.location.hash).toBe('');
  });

  it('refuses a link without a code', async () => {
    window.history.replaceState(null, '', '/qr');
    const scan = vi.spyOn(securityApi, 'qrScan');
    wrap(<QrApprovePage />, '/qr');
    expect(await screen.findByText(/không hợp lệ/)).toBeInTheDocument();
    expect(scan).not.toHaveBeenCalled();
  });
});

describe('SecurityPolicyPage', () => {
  const policy: TenantSecurityPolicy = {
    tenantId: 1, mfaMode: 'OPTIONAL', mfaForAdmins: false, mfaForFinance: false, mfaForSensitive: false, mfaOnNewDevice: false, trustedDeviceDays: 30, sessionMaxHours: 336,
    idleTimeoutMinutes: 0, maxSessionsPerUser: 0, qrLoginEnabled: true, passkeyEnabled: true, emailOtpEnabled: true, passwordMinLength: 10, alertOnNewDevice: true,
    ipAllowlist: null, exportRequiresStepUp: false, updatedAt: null,
  };

  it('saves the policy after a step-up and shows the server validation', async () => {
    useAuth.setState({ me: me([P.sec.policyManage]), status: 'authenticated' });
    vi.spyOn(securityAdminApi, 'policy').mockResolvedValue(policy);
    vi.spyOn(securityAdminApi, 'users').mockResolvedValue([]);
    vi.spyOn(securityApi, 'stepUp').mockResolvedValue({ until: '' });
    const save = vi.spyOn(securityAdminApi, 'savePolicy').mockRejectedValueOnce(stepUpError())
      .mockRejectedValueOnce(new HttpError(400, { code: 'VALIDATION', message: 'Chính sách bảo mật không hợp lệ.', details: { SessionMaxHours: ['Từ 1 đến 720 giờ.'] } }));
    wrap(<SecurityPolicyPage />);
    fireEvent.change(await screen.findByLabelText(/Chế độ/), { target: { value: 'REQUIRED' } });
    fireEvent.click(screen.getByRole('button', { name: 'Lưu chính sách' }));
    fireEvent.change(await screen.findByLabelText(/Mật khẩu hiện tại/), { target: { value: 'pw' } });
    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận' }));
    expect(await screen.findByText('Từ 1 đến 720 giờ.')).toBeInTheDocument();
    expect(save).toHaveBeenCalledTimes(2);
    expect(save.mock.calls[1][0]).toMatchObject({ mfaMode: 'REQUIRED' });
  });

  it('offers user incident actions only with sec.incident.manage and never on oneself', async () => {
    useAuth.setState({ me: me([P.sec.incidentManage]), status: 'authenticated' });
    vi.spyOn(securityAdminApi, 'users').mockResolvedValue([
      { userId: 1, userName: 'u', fullName: 'Tôi', isTenantAdmin: true, totpEnabled: true, emailOtpEnabled: false, passkeyCount: 0, lastLoginAt: null, activeSessions: 1 },
      { userId: 2, userName: 'kt', fullName: 'Kế toán', isTenantAdmin: false, totpEnabled: true, emailOtpEnabled: false, passkeyCount: 1, lastLoginAt: null, activeSessions: 2 },
    ]);
    const policySpy = vi.spyOn(securityAdminApi, 'policy');
    wrap(<SecurityPolicyPage />);
    expect(await screen.findByText('Kế toán')).toBeInTheDocument();
    expect(screen.getAllByRole('button', { name: 'Đặt lại 2 lớp' })).toHaveLength(1);
    expect(policySpy).not.toHaveBeenCalled(); // no policy form without sec.policy.manage
  });
});

describe('export step-up (tenant policy, enforced by the server)', () => {
  it('asks for the password once, then retries the export', async () => {
    const stepUp = vi.spyOn(securityApi, 'stepUp').mockResolvedValue(undefined as never);
    const action = vi.fn().mockRejectedValueOnce(stepUpError()).mockResolvedValueOnce('file');
    wrap(<GlobalStepUp />);
    let p!: Promise<unknown>;
    await act(async () => { p = withStepUp(action); p.catch(() => undefined); });
    const pwd = await screen.findByLabelText(/Mật khẩu hiện tại/);
    fireEvent.change(pwd, { target: { value: 'Secret#12345' } });
    await act(async () => { fireEvent.click(screen.getByRole('button', { name: 'Xác nhận' })); await p; });
    await expect(p).resolves.toBe('file');
    expect(stepUp).toHaveBeenCalledWith({ password: 'Secret#12345' });
    expect(action).toHaveBeenCalledTimes(2);
  });

  it('does not retry when the user cancels, and passes other errors through untouched', async () => {
    const action = vi.fn().mockRejectedValue(stepUpError());
    wrap(<GlobalStepUp />);
    let p!: Promise<unknown>;
    await act(async () => { p = withStepUp(action); p.catch(() => undefined); });
    await screen.findByLabelText(/Mật khẩu hiện tại/);
    await act(async () => { fireEvent.keyDown(document.activeElement ?? document.body, { key: 'Escape' }); });
    await expect(p).rejects.toMatchObject({ error: { code: 'STEP_UP_CANCELLED' } });
    expect(action).toHaveBeenCalledTimes(1);
    const other = new HttpError(403, { code: 'FORBIDDEN', message: 'x' });
    await expect(withStepUp(() => Promise.reject(other))).rejects.toBe(other);
  });
});
