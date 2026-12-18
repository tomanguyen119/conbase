import { afterEach, describe, expect, it, vi } from 'vitest';
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { http, HttpError, withExportGuards } from '../services/http';
import { securityApi } from '../services/securityApi';
import { exportSecurityApi } from '../services/exportSecurityApi';
import { GlobalStepUp } from '../pages/security/stepUp';
import { GlobalExportNotice } from '../pages/security/exportNotice';
import ExportPolicyPage from '../pages/security/ExportPolicyPage';
import ExportAuditPage from '../pages/security/ExportAuditPage';
import { useAuth } from '../stores/authStore';
import { navGroups } from '../layouts/navigation';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { ExportAuditRow, ExportCatalog, ExportPolicy } from '../types/exportSecurity';

const wrap = (ui: ReactNode) =>
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);
const me = (permissions: string[]): Me => ({
  userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false,
  mustChangePassword: false, companies: [], permissions,
});
const err = (status: number, code: string, message = code, details?: Record<string, string[]>) => new HttpError(status, { code, message, details });
const json = (data: unknown, status = 200) => new Response(JSON.stringify(status < 400 ? { success: true, data } : { success: false, error: data }), { status });

afterEach(() => { vi.restoreAllMocks(); vi.unstubAllGlobals(); });

describe('export guards (EXPORT_* codes of the Export Security Pipeline)', () => {
  it('EXPORT_MFA_REQUIRED asks for an authenticator code only, then retries once', async () => {
    const stepUp = vi.spyOn(securityApi, 'stepUp').mockResolvedValue(undefined as never);
    const action = vi.fn().mockRejectedValueOnce(err(422, 'EXPORT_MFA_REQUIRED', 'Cần xác thực 2 lớp')).mockResolvedValueOnce('file');
    wrap(<GlobalStepUp />);
    let p!: Promise<unknown>;
    await act(async () => { p = withExportGuards(action); p.catch(() => undefined); });
    const code = await screen.findByLabelText(/Mã từ ứng dụng xác thực/);
    expect(screen.queryByText('Dùng mật khẩu')).not.toBeInTheDocument(); // a password is not a second factor
    expect(screen.getByText('Cần xác thực 2 lớp')).toBeInTheDocument();
    fireEvent.change(code, { target: { value: '123456' } });
    await act(async () => { fireEvent.click(screen.getByRole('button', { name: 'Xác nhận' })); await p; });
    await expect(p).resolves.toBe('file');
    expect(stepUp).toHaveBeenCalledWith({ code: '123456' });
    expect(action).toHaveBeenCalledTimes(2);
  });

  it('EXPORT_APPROVAL_REQUIRED shows the request number and resolves without a file', async () => {
    const action = vi.fn().mockRejectedValue(err(422, 'EXPORT_APPROVAL_REQUIRED', 'Đã gửi yêu cầu phê duyệt.', { requestNo: ['YCX-0001'], status: ['PENDING'] }));
    wrap(<GlobalExportNotice />);
    let p!: Promise<unknown>;
    await act(async () => { p = withExportGuards(action); p.catch(() => undefined); });
    expect(await screen.findByText('YCX-0001')).toBeInTheDocument();
    await act(async () => { fireEvent.click(screen.getByRole('button', { name: 'Đã hiểu' })); await p; });
    await expect(p).resolves.toBeNull();
    expect(action).toHaveBeenCalledTimes(1);
  });

  it('passes denials and limits through with the server message', async () => {
    for (const code of ['EXPORT_DENIED', 'EXPORT_TOO_MANY_ROWS', 'EXPORT_TOO_LARGE']) {
      const e = err(code === 'EXPORT_DENIED' ? 403 : 422, code, `msg ${code}`);
      await expect(withExportGuards(() => Promise.reject(e))).rejects.toBe(e);
    }
  });

  it('asks before a warned export (CSV of a confidential document) and downloads nothing when cancelled', async () => {
    const fetchMock = vi.fn().mockResolvedValueOnce(json({ allowed: true, classification: 'CONFIDENTIAL', requiresMfa: false, mfaSatisfied: false, requiresApproval: false,
      warning: 'Tệp CSV không thể gắn watermark.', maxRows: null, maxFileSize: null, denyMessage: null }));
    vi.stubGlobal('fetch', fetchMock);
    wrap(<GlobalExportNotice />);
    let p!: Promise<unknown>;
    await act(async () => { p = http.download('/api/x/export', { format: 'csv' }, 'x.csv', { module: 'SECURITY', documentType: 'EXPORT_AUDIT_LOG', format: 'CSV' }); p.catch(() => undefined); });
    expect(await screen.findByText('Tệp CSV không thể gắn watermark.')).toBeInTheDocument();
    await act(async () => { fireEvent.click(screen.getByRole('button', { name: 'Hủy' })); await p; });
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(String(fetchMock.mock.calls[0][0])).toContain('/api/security/exports/preflight?module=SECURITY&documentType=EXPORT_AUDIT_LOG&format=CSV');
  });

  it('refuses before producing when the preflight says the export is denied', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValueOnce(json({ allowed: false, classification: 'INTERNAL', requiresMfa: false, mfaSatisfied: false, requiresApproval: false,
      warning: null, maxRows: null, maxFileSize: null, denyMessage: 'Chính sách không cho phép.' })));
    wrap(<GlobalExportNotice />);
    await expect(http.download('/api/x/export', undefined, 'x.csv', { module: 'M', documentType: 'D', format: 'CSV' }))
      .rejects.toMatchObject({ error: { code: 'EXPORT_DENIED', message: 'Chính sách không cho phép.' } });
  });
});

const catalog: ExportCatalog = {
  modules: [{ module: 'SECURITY', documentTypes: ['EXPORT_AUDIT_LOG'] }, { module: 'FINANCE', documentTypes: [] }],
  points: [{ module: 'SECURITY', documentType: 'EXPORT_AUDIT_LOG', name: 'Lịch sử xuất tài liệu', formats: 'XLSX, CSV', purpose: 'EXPORT', suggestedClassification: 'CONFIDENTIAL' }],
  formats: ['PDF', 'XLSX', 'CSV'], purposes: ['EXPORT', 'PRINT'], classifications: ['PUBLIC', 'INTERNAL', 'CONFIDENTIAL', 'HIGHLY_CONFIDENTIAL'],
  actions: ['ALLOW', 'DENY', 'REQUIRE_MFA', 'REQUIRE_APPROVAL', 'MAX_ROWS', 'MAX_FILE_SIZE'], roles: [{ id: 7, roleCode: 'ACC', roleName: 'Kế toán' }],
};
const policy = (o: Partial<ExportPolicy>): ExportPolicy => ({
  id: 1, tenantId: 1, policyName: 'Chặn CSV mật', policyAction: 'DENY', roleId: null, roleName: null, module: null, documentType: null, classification: 'CONFIDENTIAL',
  exportFormat: 'CSV', purpose: null, limitValue: null, note: null, isActive: true, versionNo: 2, createdAt: '2026-12-01T00:00:00Z', updatedAt: null,
  updatedByName: null, rowVersion: 'AAA=', isSystem: false, ...o,
});

describe('Chính sách xuất tài liệu', () => {
  it('lists tenant and system rules; system rules are read-only', async () => {
    vi.spyOn(exportSecurityApi, 'catalog').mockResolvedValue(catalog);
    vi.spyOn(exportSecurityApi, 'policies').mockResolvedValue([policy({}), policy({ id: 2, tenantId: null, isSystem: true, policyName: 'Quy tắc hệ thống', policyAction: 'MAX_ROWS', limitValue: 5000, classification: null, exportFormat: null })]);
    wrap(<ExportPolicyPage />);
    expect(await screen.findByText('Chặn CSV mật')).toBeInTheDocument();
    expect(screen.getByText('Quy tắc hệ thống')).toBeInTheDocument();
    expect(screen.getByText(/Giới hạn số dòng: 5\.000 dòng/)).toBeInTheDocument();
    expect(screen.getAllByRole('button', { name: 'Sửa' })).toHaveLength(1);
    expect(screen.getAllByRole('button', { name: 'Lịch sử' })).toHaveLength(2);
  });

  it('validates a limit and sends a role-scoped policy with its size in bytes', async () => {
    vi.spyOn(exportSecurityApi, 'catalog').mockResolvedValue(catalog);
    vi.spyOn(exportSecurityApi, 'policies').mockResolvedValue([]);
    const create = vi.spyOn(exportSecurityApi, 'createPolicy').mockResolvedValue(policy({}));
    wrap(<ExportPolicyPage />);
    fireEvent.click(await screen.findByRole('button', { name: 'Thêm quy tắc' }));
    fireEvent.change(screen.getByLabelText(/Tên quy tắc/), { target: { value: 'Giới hạn Excel kế toán' } });
    fireEvent.change(screen.getByLabelText(/Hành động/), { target: { value: 'MAX_FILE_SIZE' } });
    fireEvent.click(screen.getByRole('button', { name: 'Lưu' }));
    expect(await screen.findByText('Nhập số nguyên dương.')).toBeInTheDocument();
    expect(create).not.toHaveBeenCalled();
    fireEvent.change(screen.getByLabelText(/Dung lượng tối đa/), { target: { value: '2048' } });
    fireEvent.change(screen.getByLabelText('Vai trò'), { target: { value: '7' } });
    fireEvent.change(screen.getByLabelText('Định dạng'), { target: { value: 'XLSX' } });
    await act(async () => { fireEvent.click(screen.getByRole('button', { name: 'Lưu' })); });
    await waitFor(() => expect(create).toHaveBeenCalled());
    expect(create.mock.calls[0][0]).toMatchObject({ policyAction: 'MAX_FILE_SIZE', limitValue: 2048 * 1024, roleId: 7, exportFormat: 'XLSX', module: null, rowVersion: null });
  });
});

const row = (o: Partial<ExportAuditRow>): ExportAuditRow => ({
  id: 10, createdAt: '2026-12-18T03:00:00Z', userId: 1, userName: 'kt', fullName: 'Kế toán A', actorType: 'USER', actorDetail: null, module: 'FINANCE',
  documentType: 'GL', exportFormat: 'XLSX', purpose: 'EXPORT', classification: 'CONFIDENTIAL', fileName: 'so-cai.xlsx', documentCode: null, entityName: null,
  entityId: null, projectId: null, result: 'SUCCESS', reasonCode: null, exportPolicyId: null, exportPolicyVersion: null, watermarkPolicyId: 3,
  watermarkPolicyVersion: 2, watermarked: true, rowCountValue: 120, fileSize: 2048, fileSha256: 'ab'.repeat(32), approvalRequestId: null, notes: null,
  ipAddress: '203.0.113.7', userAgent: 'UA', deviceName: null, ...o,
});

describe('Lịch sử xuất tài liệu', () => {
  it('shows attempts with their result and exports the log through the pipeline', async () => {
    vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
    useAuth.setState({ me: me([P.sec.exportAudit]) });
    vi.spyOn(exportSecurityApi, 'catalog').mockResolvedValue(catalog);
    vi.spyOn(exportSecurityApi, 'audit').mockResolvedValue({ items: [row({}), row({ id: 11, result: 'DENIED', reasonCode: 'EXPORT_DENIED', fileName: 'bang-luong.csv', watermarked: false })], page: 1, pageSize: 25, total: 2 });
    vi.spyOn(exportSecurityApi, 'stats').mockResolvedValue({ total: 2, success: 1, denied: 1, failed: 0, pendingApproval: 0, watermarked: 1, totalBytes: 2048,
      byModule: [{ key: 'FINANCE', count: 2 }], byFormat: [], byClassification: [], topUsers: [], byDay: [{ key: '2026-12-18', count: 2 }] });
    const exp = vi.spyOn(exportSecurityApi, 'exportAudit').mockResolvedValue(undefined);
    wrap(<ExportAuditPage />);
    expect((await screen.findAllByText('so-cai.xlsx')).length).toBeGreaterThan(0);
    expect(screen.getAllByText('Chính sách chặn xuất').length).toBeGreaterThan(0);
    await act(async () => { fireEvent.click(screen.getByRole('button', { name: 'Xuất CSV' })); });
    expect(exp).toHaveBeenCalledWith(expect.objectContaining({ from: expect.any(String), to: expect.any(String) }), 'csv');
  });
});

describe('navigation', () => {
  it('puts the export screens in the "Bảo mật" group, gated by their permissions, and no group exceeds 10 items', () => {
    const g = navGroups.find(x => x.key === 'security')!;
    expect(g.items.map(i => [i.to, i.perms])).toEqual([['/security/export-log', [P.sec.exportAudit]], ['/security/export-policies', [P.sec.exportManage]],
      ['/settings/security/watermark', [P.sec.watermarkManage]]]);
    for (const x of navGroups) expect(x.items.length).toBeLessThanOrEqual(10);
  });
});
