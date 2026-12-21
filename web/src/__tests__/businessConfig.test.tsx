import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import BusinessConfigPage from '../pages/admin/BusinessConfigPage';
import { NavMenu } from '../layouts/NavMenu';
import { navGroups } from '../layouts/navigation';
import { businessConfigApi } from '../services/businessConfigApi';
import { disableWarning, disabledPathsOf, groupChanges, isPathDisabled } from '../modules/businessConfig/model';
import { useAuth } from '../stores/authStore';
import { useNav } from '../stores/navStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { BusinessConfigCatalog, ModuleState, PackPlan } from '../types/businessConfig';

const me = (permissions: string[]): Me => ({ userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const wrap = (ui: ReactNode) => render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);

const mod = (key: string, name: string, over: Partial<ModuleState> = {}): ModuleState => ({
  key, name, group: 'G', isCore: false, description: '', enabled: true, tenantValue: null, companyValue: null, openDocuments: 0, dependsOn: [], webPaths: [], ...over,
});
const catalog: BusinessConfigCatalog = {
  models: [{ code: 'EPC', name: 'Tổng thầu / EPC', description: 'd', modules: ['procurement'], roleTemplates: ['QAQC'], lookups: [], sequences: [] }],
  roleTemplates: [], modules: [],
};
const plan = (action: 'ADD' | 'KEEP'): PackPlan => ({
  models: ['EPC'], addCount: action === 'ADD' ? 2 : 0,
  changes: [
    { kind: 'ROLE', key: 'QAQC', name: 'Kỹ sư QA/QC', action, detail: null },
    { kind: 'MODULE', key: 'esg', name: 'ESG', action: 'INFO', detail: 'Không thuộc gói' },
    { kind: 'MODULE', key: 'procurement', name: 'Mua hàng', action, detail: null },
  ],
});

beforeEach(() => { useNav.setState({ open: ['home', 'catalog', 'stock'], favorites: [], favUser: null, layout: null, layoutUser: null, disabledPaths: [] }); });
afterEach(() => { vi.restoreAllMocks(); useAuth.setState({ me: null }); localStorage.clear(); });

describe('business config model', () => {
  it('hides a path and the pages under it, not look-alike paths', () => {
    const paths = disabledPathsOf([{ key: 'inventory', name: 'Kho', webPaths: ['/warehouses', '/stock-counts'] }, { key: 'x', name: 'X', webPaths: ['/warehouses'] }]);
    expect(paths).toEqual(['/warehouses', '/stock-counts']);
    expect(isPathDisabled('/warehouses', paths)).toBe(true);
    expect(isPathDisabled('/warehouses/5', paths)).toBe(true);
    expect(isPathDisabled('/warehouses-old', paths)).toBe(false);
    expect(isPathDisabled('/projects', paths)).toBe(false);
  });
  it('groups changes by kind with additions first', () => {
    const g = groupChanges(plan('ADD'));
    expect(g.map(x => x.kind)).toEqual(['MODULE', 'ROLE']);
    expect(g[0].items.map(i => i.action)).toEqual(['ADD', 'INFO']);
  });
  it('warns that nothing is deleted and mentions open approvals', () => {
    expect(disableWarning(mod('inventory', 'Kho', { openDocuments: 3 }))).toMatch(/3 chứng từ chờ duyệt.*không bị xóa/);
  });
});

describe('menu with switched-off modules', () => {
  it('hides the items of a disabled module and shows the configuration entry to administrators', () => {
    useAuth.setState({ me: me([P.inv.stockView, P.core.configManage, P.mat.view]) });
    useNav.setState({ disabledPaths: ['/warehouses', '/stock-documents', '/stock-counts', '/pending-receipts', '/receipt-discrepancies'] });
    render(<MemoryRouter><NavMenu variant="light" /></MemoryRouter>);
    expect(screen.queryByRole('link', { name: 'Danh sách kho' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Kho công trình/ })).not.toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Cấu hình doanh nghiệp' })).toBeInTheDocument();
    expect(navGroups.find(g => g.key === 'catalog')!.items.some(i => i.to === '/admin/business-config')).toBe(true);
  });
});

describe('BusinessConfigPage', () => {
  it('previews before applying and applies the same selection', async () => {
    vi.spyOn(businessConfigApi, 'catalog').mockResolvedValue(catalog);
    vi.spyOn(businessConfigApi, 'overview').mockResolvedValue({ models: [], modules: [] });
    vi.spyOn(businessConfigApi, 'modules').mockResolvedValue([mod('admin', 'Quản trị', { isCore: true }), mod('inventory', 'Kho công trình', { openDocuments: 2 })]);
    vi.spyOn(businessConfigApi, 'roleTemplates').mockResolvedValue([]);
    const preview = vi.spyOn(businessConfigApi, 'preview').mockResolvedValue(plan('ADD'));
    const apply = vi.spyOn(businessConfigApi, 'apply').mockResolvedValue(plan('ADD'));
    useAuth.setState({ me: me([P.core.configManage]) });
    wrap(<BusinessConfigPage />);

    const applyBtn = await screen.findByRole('button', { name: 'Áp dụng' });
    expect(applyBtn).toBeDisabled(); // never without a preview
    fireEvent.click(screen.getByLabelText('Tổng thầu / EPC'));
    fireEvent.click(screen.getByRole('button', { name: 'Xem trước' }));
    await waitFor(() => expect(preview).toHaveBeenCalledWith(['EPC']));
    expect(await screen.findByText(/2 mục sẽ được thêm/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Áp dụng' }));
    await waitFor(() => expect(apply).toHaveBeenCalledWith(['EPC']));
    expect(await screen.findByText(/Đã áp dụng: 2 mục/)).toBeInTheDocument();
  });

  it('asks for confirmation with the warning before switching a module off; core modules have no switch', async () => {
    vi.spyOn(businessConfigApi, 'catalog').mockResolvedValue(catalog);
    vi.spyOn(businessConfigApi, 'overview').mockResolvedValue({ models: [], modules: [] });
    vi.spyOn(businessConfigApi, 'modules').mockResolvedValue([mod('admin', 'Quản trị', { isCore: true }), mod('inventory', 'Kho công trình', { openDocuments: 2 })]);
    vi.spyOn(businessConfigApi, 'roleTemplates').mockResolvedValue([]);
    vi.spyOn(businessConfigApi, 'menuState').mockResolvedValue({ disabled: [] });
    const set = vi.spyOn(businessConfigApi, 'setModule').mockResolvedValue(mod('inventory', 'Kho công trình', { enabled: false }));
    wrap(<BusinessConfigPage />);

    const core = (await screen.findByText('Quản trị')).closest('li')!;
    expect(within(core).queryByRole('button', { name: 'Tắt' })).not.toBeInTheDocument();
    const inv = screen.getByText('Kho công trình').closest('li')!;
    fireEvent.click(within(inv).getByRole('button', { name: 'Tắt' }));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText(/2 chứng từ chờ duyệt/)).toBeInTheDocument();
    expect(within(dialog).getByText(/Dữ liệu không bị xóa/)).toBeInTheDocument();
    fireEvent.click(within(dialog).getByRole('button', { name: 'Tắt phân hệ' }));
    await waitFor(() => expect(set).toHaveBeenCalledWith('inventory', false, 'TENANT'));
  });
});
