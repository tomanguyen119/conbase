import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { securityMonitorApi } from '../services/securityApi';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import SecurityMonitorPage from '../pages/security/SecurityMonitorPage';
import type { Me } from '../types/api';
import type { MonitorSummary, TenantAlert } from '../types/security';

const me = (permissions: string[]): Me => ({
  userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false,
  mustChangePassword: false, companies: [], permissions,
});
const wrap = (ui: ReactNode, path: string) =>
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><MemoryRouter initialEntries={[path]}>{ui}</MemoryRouter></QueryClientProvider>);

const summary: MonitorSummary = {
  days: 30, from: '2026-11-14T00:00:00Z',
  totals: { signInSuccess: 120, signInFailed: 37, blocked: 2, highRiskEvents: 1, distinctFailingIps: 4, exports: 9 },
  daily: [{ day: '2026-12-13', success: 10, failed: 6 }, { day: '2026-12-14', success: 12, failed: 1 }],
  topIps: [{ ipAddress: '203.0.113.7', failures: 25, accounts: 6, successes: 0, lastAt: '2026-12-14T02:00:00Z' }],
  topAccounts: [{ userId: 5, userName: 'ketoan01', failures: 8, distinctIps: 3, lastAt: '2026-12-14T02:00:00Z' }],
  openAlerts: [{ severity: 'HIGH', count: 1 }, { severity: 'MEDIUM', count: 2 }],
  openIncidents: 1,
  posture: { activeUsers: 20, usersWithMfa: 15, adminsWithoutMfa: 1, lockedOut: 0, activeSessions: 18, singleFactorSessions: 3 },
  eventTypes: [{ eventType: 'SIGN_IN', count: 157 }],
};
const alert: TenantAlert = {
  id: 7, alertType: 'PASSWORD_SPRAY', severity: 'HIGH', title: 'Dò mật khẩu từ 203.0.113.7', detail: '6 tài khoản đăng nhập sai', status: 'OPEN',
  createdAt: '2026-12-14T01:00:00Z', lastSeenAt: '2026-12-14T02:00:00Z', occurrences: 3, userId: null, userName: null,
  acknowledgedByName: null, acknowledgedAt: null, handledByName: null, handledAt: null, note: null, incidentId: null, incidentNo: null,
};

beforeEach(() => vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} }));
afterEach(() => { vi.restoreAllMocks(); vi.unstubAllGlobals(); useAuth.setState({ me: null, status: 'anonymous' }); });

describe('SecurityMonitorPage', () => {
  it('shows the overview from the server summary only', async () => {
    useAuth.setState({ me: me([P.sec.monitorView]), status: 'authenticated' });
    const spy = vi.spyOn(securityMonitorApi, 'summary').mockResolvedValue(summary);
    wrap(<SecurityMonitorPage />, '/admin/security-monitor');
    expect(await screen.findByText('203.0.113.7')).toBeInTheDocument();
    expect(screen.getByText('ketoan01')).toBeInTheDocument();
    expect(screen.getByText('Cảnh báo cần xử lý')).toBeInTheDocument();
    expect(screen.getByText('1 mức cao')).toBeInTheDocument();
    expect(spy).toHaveBeenCalledWith(7);
  });

  it('requires a conclusion before resolving an alert and sends it to the API', async () => {
    useAuth.setState({ me: me([P.sec.monitorView, P.sec.incidentManage]), status: 'authenticated' });
    vi.spyOn(securityMonitorApi, 'alerts').mockResolvedValue({ items: [alert], page: 1, pageSize: 20, total: 1 });
    const resolve = vi.spyOn(securityMonitorApi, 'resolve').mockResolvedValue(undefined as never);
    wrap(<SecurityMonitorPage />, '/admin/security-monitor?tab=alerts');
    fireEvent.click((await screen.findAllByText(alert.title))[0]);
    const dialog = await screen.findByRole('dialog');
    fireEvent.click(within(dialog).getByRole('button', { name: 'Đóng cảnh báo' }));
    expect(await within(dialog).findByText('Nhập kết luận trước khi đóng cảnh báo.')).toBeInTheDocument();
    expect(resolve).not.toHaveBeenCalled();
    fireEvent.change(within(dialog).getByLabelText(/Ghi chú \/ kết luận/), { target: { value: 'Đã xác minh, IP bị chặn ở tường lửa' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Đóng cảnh báo' }));
    await waitFor(() => expect(resolve).toHaveBeenCalledWith(7, 'Đã xác minh, IP bị chặn ở tường lửa'));
  });

  it('is read-only for a viewer without incident-manage rights', async () => {
    useAuth.setState({ me: me([P.sec.monitorView]), status: 'authenticated' });
    vi.spyOn(securityMonitorApi, 'alerts').mockResolvedValue({ items: [alert], page: 1, pageSize: 20, total: 1 });
    wrap(<SecurityMonitorPage />, '/admin/security-monitor?tab=alerts');
    fireEvent.click((await screen.findAllByText(alert.title))[0]);
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).queryByRole('button', { name: 'Đóng cảnh báo' })).toBeNull();
    expect(within(dialog).queryByRole('button', { name: 'Tạo sự cố' })).toBeNull();
  });
});
