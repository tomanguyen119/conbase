import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { ProjectLifecycleTab } from '../modules/projects/ProjectLifecycleTab';
import {
  addDays, buildChangeRequestItems, checklistProgress, closeoutNextStatuses, emptyDraftLine, slipText, warrantyEnd, weekStartOf,
} from '../modules/projects/lifecycle';
import { projectOpenItems } from '../modules/projects/openItems';
import { projectLifecycleApi } from '../services/projectLifecycleApi';
import { HttpError } from '../services/http';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { CloseoutItemDto, ProjectLifecycleSettings } from '../types/projectLifecycle';

const me = (permissions: string[]): Me => ({
  userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false,
  mustChangePassword: false, companies: [], permissions,
});
const show = (el: React.ReactNode) => render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><MemoryRouter>{el}</MemoryRouter></QueryClientProvider>);
afterEach(() => { vi.restoreAllMocks(); useAuth.setState({ me: null }); });

const wbs = new Map([
  [1, { plannedStart: '2026-03-01', plannedEnd: '2026-03-31', weight: 1, wbsCode: 'A' }],
  [2, { plannedStart: null, plannedEnd: null, weight: 2, wbsCode: 'B' }],
]);

describe('D6-03 change request lines', () => {
  it('turns typed lines into the request body', () => {
    const r = buildChangeRequestItems([{ ...emptyDraftLine(), wbsItemId: 1, newEnd: '2026-04-15', newWeight: '3', unit: ' m3 ', oldQuantity: '100', newQuantity: '120', estimatedCost: '50 000 000' }], wbs);
    expect(r.errors).toEqual([]);
    expect(r.items).toEqual([{ wbsItemId: 1, newStart: null, newEnd: '2026-04-15', newWeight: 3, unit: 'm3', oldQuantity: 100, newQuantity: 120, estimatedCost: 50_000_000, note: null }]);
  });

  it('refuses empty, duplicate, unchanged, reversed or invalid lines', () => {
    expect(buildChangeRequestItems([], wbs).errors).toEqual(['Thêm ít nhất một hạng mục WBS.']);
    expect(buildChangeRequestItems([emptyDraftLine()], wbs).errors[0]).toContain('chọn hạng mục WBS');
    const dup = buildChangeRequestItems([{ ...emptyDraftLine(), wbsItemId: 1, newEnd: '2026-04-01' }, { ...emptyDraftLine(), wbsItemId: 1, newEnd: '2026-04-02' }], wbs);
    expect(dup.errors).toEqual(['Dòng 2: hạng mục đã có ở dòng trước.']);
    expect(buildChangeRequestItems([{ ...emptyDraftLine(), wbsItemId: 1, newEnd: '2026-03-31' }], wbs).errors[0]).toContain('không có thay đổi nào');
    expect(buildChangeRequestItems([{ ...emptyDraftLine(), wbsItemId: 1, newEnd: '2026-02-01' }], wbs).errors[0]).toContain('ngày kết thúc phải sau ngày bắt đầu');
    expect(buildChangeRequestItems([{ ...emptyDraftLine(), wbsItemId: 2, newWeight: 'abc' }], wbs).errors[0]).toContain('số không hợp lệ');
    expect(buildChangeRequestItems([{ ...emptyDraftLine(), wbsItemId: 2, newQuantity: '-1' }], wbs).errors[0]).toContain('không được âm');
    expect(buildChangeRequestItems([{ ...emptyDraftLine(), wbsItemId: 9, newWeight: '1' }], wbs).errors[0]).toContain('không thuộc dự án');
    // a quantity change alone is a change (WBS does not hold quantities: kept as the basis of the request)
    expect(buildChangeRequestItems([{ ...emptyDraftLine(), wbsItemId: 2, oldQuantity: '10', newQuantity: '12' }], wbs).errors).toEqual([]);
  });
});

describe('D6-03 helpers', () => {
  it('warranty end = handover date + months, clamped to the month end', () => {
    expect(warrantyEnd('2026-01-31', 1)).toBe('2026-02-28');
    expect(warrantyEnd('2025-12-15', 24)).toBe('2027-12-15');
    expect(warrantyEnd('2026-05-10', 0)).toBe('2026-05-10');
    expect(warrantyEnd('2026-05-10', null)).toBeNull();
  });
  it('week starts on Monday', () => {
    expect(weekStartOf('2026-06-10')).toBe('2026-06-08');
    expect(weekStartOf('2026-06-14')).toBe('2026-06-08');
    expect(weekStartOf('2026-06-08')).toBe('2026-06-08');
    expect(addDays('2026-06-08', 6)).toBe('2026-06-14');
    expect(addDays('2026-03-01', -1)).toBe('2026-02-28');
  });
  it('closeout item moves and checklist progress', () => {
    expect(closeoutNextStatuses('NOT_SUBMITTED')).toEqual(['SUBMITTED']);
    expect(closeoutNextStatuses('SUBMITTED')).toEqual(['APPROVED', 'NOT_SUBMITTED']);
    expect(closeoutNextStatuses('APPROVED')).toEqual(['SUBMITTED']);
    const item = (isRequired: boolean, status: string) => ({ isRequired, status }) as CloseoutItemDto;
    expect(checklistProgress({ items: [item(true, 'APPROVED'), item(true, 'SUBMITTED'), item(false, 'NOT_SUBMITTED')] })).toEqual({ required: 2, approved: 1, percent: 50 });
    expect(checklistProgress({ items: [] }).percent).toBe(0);
  });
  it('slip text', () => {
    expect(slipText(null)).toBe('—');
    expect(slipText(0)).toBe('Đúng baseline');
    expect(slipText(15)).toBe('Trễ 15 ngày');
    expect(slipText(-3)).toBe('Sớm 3 ngày');
  });
});

describe('D6-03 PROJECT_CLOSE_BLOCKED', () => {
  it('reads the company checks as well as the core ones', () => {
    const e = new HttpError(422, {
      code: 'PROJECT_CLOSE_BLOCKED', message: 'Không thể chuyển dự án sang Hoàn thành: còn 1 NCR chưa đóng, 1 sự cố chưa đóng, chưa lập checklist hồ sơ hoàn công.',
      details: { ncrs: ['4|NCR-0002|OPEN'], incidents: ['7|SC-0001|INVESTIGATING'], closeout: ['0|Chưa lập checklist hồ sơ hoàn công|MISSING'] },
    });
    const g = projectOpenItems(e, 5)!;
    expect(g.map(x => x.kind)).toEqual(['ncrs', 'incidents', 'closeout']);
    expect(g[1].items[0]).toEqual({ id: 7, docNo: 'SC-0001', status: 'INVESTIGATING', statusLabel: 'Đang điều tra', href: '/projects/5?tab=safety' });
    expect(g[2].items[0]).toMatchObject({ statusLabel: 'Chưa lập checklist', href: '/projects/5?tab=lifecycle' });
  });
});

const settings: ProjectLifecycleSettings = {
  scheduleChangeRequired: false,
  closeChecks: [
    { kind: 'ncrs', title: 'NCR chưa đóng', enabled: true, locked: true },
    { kind: 'incidents', title: 'Sự cố chưa đóng', enabled: false, locked: false },
  ],
};

describe('D6-03 lifecycle tab', () => {
  it('lists what blocks closing and lets a configurator switch a company check on', async () => {
    useAuth.setState({ me: me([P.prj.view, P.core.configManage]) });
    vi.spyOn(projectLifecycleApi, 'closeCheck').mockResolvedValue({
      projectId: 5, status: 'ACTIVE', canClose: false,
      blockers: [{ kind: 'ncrs', title: 'NCR chưa đóng', count: 1, configurable: false, items: [{ kind: 'ncrs', id: 4, docNo: 'NCR-0002', status: 'OPEN' }] }],
    });
    vi.spyOn(projectLifecycleApi, 'settings').mockResolvedValue(settings);
    const save = vi.spyOn(projectLifecycleApi, 'saveSettings').mockResolvedValue({ ...settings, closeChecks: settings.closeChecks.map(c => ({ ...c, enabled: true })) });
    show(<ProjectLifecycleTab projectId={5} status="ACTIVE" />);
    expect(await screen.findByRole('link', { name: 'NCR-0002' })).toHaveAttribute('href', '/projects/5?tab=quality');
    expect(screen.getByText(/Còn 1 mục chặn/)).toBeInTheDocument();
    // the core rule cannot be switched off
    expect(await screen.findByRole('checkbox', { name: 'NCR chưa đóng (luôn kiểm tra)' })).toBeDisabled();
    fireEvent.click(screen.getByRole('checkbox', { name: 'Sự cố chưa đóng' }));
    fireEvent.click(screen.getByRole('button', { name: 'Lưu cài đặt' }));
    await waitFor(() => expect(save).toHaveBeenCalledWith({ scheduleChangeRequired: false, closeChecks: { incidents: true } }));
  });

  it('without the configuration right the settings are read only and no change request can be raised', async () => {
    useAuth.setState({ me: me([P.prj.view]) });
    vi.spyOn(projectLifecycleApi, 'closeCheck').mockResolvedValue({ projectId: 5, status: 'ACTIVE', canClose: true, blockers: [] });
    vi.spyOn(projectLifecycleApi, 'settings').mockResolvedValue(settings);
    vi.spyOn(projectLifecycleApi, 'changeRequests').mockResolvedValue([]);
    show(<ProjectLifecycleTab projectId={5} status="ACTIVE" />);
    expect(await screen.findByText(/Không còn điều kiện chặn/)).toBeInTheDocument();
    expect(await screen.findByText(/Cần quyền cấu hình hệ thống/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Lưu cài đặt' })).toBeNull();
    fireEvent.click(screen.getByRole('tab', { name: 'Change Request' }));
    expect(await screen.findByText('Chưa có Change Request')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Lập Change Request' })).toBeNull();
  });
});
