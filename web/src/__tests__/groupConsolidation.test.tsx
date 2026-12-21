import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import GroupConsolidationPage from '../pages/group/GroupConsolidationPage';
import CustomFieldsPage from '../pages/admin/CustomFieldsPage';
import { groupApi, companyQuery } from '../services/groupApi';
import { customFieldsApi, statusLabelsApi } from '../services/customFieldsApi';
import { consolidationHolds, hasEliminations, toggleCompany } from '../modules/group/model';
import { applyStatusLabels, defaultStatusLabel, fieldCodeError, toDefinitionInput } from '../modules/customFields/model';
import { acceptanceStatus, projectStatus, settlementStatus } from '../utils/labels';
import { navGroups } from '../layouts/navigation';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { GroupFigures, GroupSummary } from '../types/group';

const me = (permissions: string[]): Me => ({ userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const wrap = (ui: ReactNode) => render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);
const fig = (o: Partial<GroupFigures> = {}): GroupFigures => ({
  costCommitted: 0, costIncurred: 0, costSettled: 0, revenueCommitted: 0, revenueIncurred: 0, revenueSettled: 0, receivableOpen: 0, payableOpen: 0, cash: 0, ...o,
});
const summary: GroupSummary = {
  currencyCode: 'VND',
  companies: [
    { companyId: 1, companyCode: 'HQ', companyName: 'Công ty mẹ', currencyCode: 'VND', total: fig({ receivableOpen: 14, cash: 100 }), intercompany: fig({ receivableOpen: 4 }) },
    { companyId: 2, companyCode: 'B', companyName: 'Công ty con', currencyCode: 'VND', total: fig({ payableOpen: 4, cash: 50 }), intercompany: fig({ payableOpen: 4 }) },
  ],
  excluded: [{ companyId: 3, companyCode: 'C', companyName: 'Công ty C', currencyCode: 'VND', parentCompanyId: null, included: false, excludedReason: 'NO_PERMISSION' }],
  total: fig({ receivableOpen: 14, payableOpen: 4, cash: 150 }), eliminated: fig({ receivableOpen: 4, payableOpen: 4 }),
  consolidated: fig({ receivableOpen: 10, payableOpen: 0, cash: 150 }), foreignCurrencyCash: [{ companyId: 2, companyCode: 'B', currencyCode: 'USD', balance: 1000 }],
  note: 'Số liệu quản trị … cần xác minh căn cứ …',
};

afterEach(() => { vi.restoreAllMocks(); useAuth.setState({ me: null }); });

describe('group consolidation model', () => {
  it('checks consolidated = total − eliminated and reports eliminations', () => {
    expect(consolidationHolds(summary)).toBe(true);
    expect(hasEliminations(summary)).toBe(true);
    expect(consolidationHolds({ ...summary, consolidated: fig({ receivableOpen: 14 }) })).toBe(false);
    expect(hasEliminations({ ...summary, eliminated: fig() })).toBe(false);
  });
  it('builds the company filter and toggles the selection', () => {
    expect(companyQuery([])).toBe('');
    expect(companyQuery([1, 2])).toBe('?companyIds=1&companyIds=2');
    expect(toggleCompany([2], 1)).toEqual([1, 2]);
    expect(toggleCompany([1, 2], 1)).toEqual([2]);
  });
  it('keeps every menu group within 10 items and lists the new screens', () => {
    for (const g of navGroups) expect(g.items.length).toBeLessThanOrEqual(10);
    const paths = navGroups.flatMap(g => g.items.map(i => i.to));
    expect(paths).toContain('/group');
    expect(paths).toContain('/admin/custom-fields');
  });
});

describe('GroupConsolidationPage', () => {
  it('shows each company, the eliminated row, the consolidated row and the companies without permission', async () => {
    useAuth.setState({ me: me([P.grp.consolidationView]) });
    vi.spyOn(groupApi, 'companies').mockResolvedValue([
      { companyId: 1, companyCode: 'HQ', companyName: 'Công ty mẹ', currencyCode: 'VND', parentCompanyId: null, included: true, excludedReason: null },
      { companyId: 3, companyCode: 'C', companyName: 'Công ty C', currencyCode: 'VND', parentCompanyId: null, included: false, excludedReason: 'NO_PERMISSION' },
    ]);
    vi.spyOn(groupApi, 'summary').mockResolvedValue(summary);
    vi.spyOn(groupApi, 'projects').mockResolvedValue({ currencyCode: 'VND', projects: [], excluded: [] });
    const link = vi.spyOn(groupApi, 'intercompanyPartners');
    wrap(<GroupConsolidationPage />);
    expect(await screen.findByText('HQ – Công ty mẹ')).toBeInTheDocument();
    expect(screen.getByText('Loại trừ giao dịch nội bộ')).toBeInTheDocument();
    expect(screen.getByText('Hợp nhất (quản trị)')).toBeInTheDocument();
    expect(screen.getByText('Không có quyền xem')).toBeInTheDocument();
    expect(screen.getByText(/không quy đổi/)).toBeInTheDocument();
    expect(screen.getByText(/cần xác minh căn cứ/)).toBeInTheDocument();
    expect(link).not.toHaveBeenCalled(); // marking partners needs grp.intercompany.manage
  });
});

describe('custom fields and status labels', () => {
  it('validates codes and shapes the input like the server expects', () => {
    expect(fieldCodeError('permit_no')).toBeNull();
    expect(fieldCodeError('1A')).not.toBeNull();
    expect(toDefinitionInput({ entityType: 'PROJECT', fieldCode: ' permit ', label: ' Giấy phép ', dataType: 'NUMBER', isRequired: true, lookupTypeCode: 'X', maxLength: '20', sortOrder: '2' }))
      .toEqual({ entityType: 'PROJECT', fieldCode: 'PERMIT', label: 'Giấy phép', dataType: 'NUMBER', isRequired: true, lookupTypeCode: null, maxLength: null, sortOrder: 2 });
  });
  it('relabels only the text of a status, keeps the tone and restores the default', () => {
    const tone = projectStatus.ACTIVE.tone;
    applyStatusLabels([{ docType: 'PROJECT', code: 'ACTIVE', label: 'Đang triển khai' }, { docType: 'ACCEPTANCE', code: 'DRAFT', label: 'Bản nháp NT' }]);
    expect(projectStatus.ACTIVE).toEqual({ label: 'Đang triển khai', tone });
    expect(acceptanceStatus.DRAFT.label).toBe('Bản nháp NT');
    expect(settlementStatus.DRAFT.label).toBe('Nháp'); // other draft flows untouched
    applyStatusLabels([]);
    expect(projectStatus.ACTIVE.label).toBe(defaultStatusLabel('PROJECT', 'ACTIVE'));
    expect(acceptanceStatus.DRAFT.label).toBe('Nháp');
  });
  it('lists definitions with their usage and offers delete only when unused', async () => {
    useAuth.setState({ me: me([P.core.customFieldManage]) });
    vi.spyOn(customFieldsApi, 'entityTypes').mockResolvedValue([{ code: 'PROJECT', name: 'Dự án', viewPermission: 'prj.project.view', writePermission: 'prj.project.update' }]);
    vi.spyOn(customFieldsApi, 'lookupTypes').mockResolvedValue([]);
    vi.spyOn(customFieldsApi, 'definitions').mockResolvedValue([
      { id: 1, entityType: 'PROJECT', fieldCode: 'PERMIT_NO', label: 'Số giấy phép', dataType: 'TEXT', isRequired: true, requiredSince: '2026-12-01T00:00:00Z', lookupTypeId: null, lookupTypeCode: null, maxLength: 20, sortOrder: 1, isActive: true, valueCount: 3 },
      { id: 2, entityType: 'PROJECT', fieldCode: 'GREEN', label: 'Công trình xanh', dataType: 'BOOL', isRequired: false, requiredSince: null, lookupTypeId: null, lookupTypeCode: null, maxLength: null, sortOrder: 2, isActive: true, valueCount: 0 },
    ]);
    const labels = vi.spyOn(statusLabelsApi, 'catalog');
    wrap(<CustomFieldsPage />);
    expect(await screen.findByText('Số giấy phép')).toBeInTheDocument();
    await waitFor(() => expect(screen.getAllByRole('button', { name: 'Xóa' })).toHaveLength(1));
    expect(labels).not.toHaveBeenCalled(); // status labels need core.config.manage
  });
});
