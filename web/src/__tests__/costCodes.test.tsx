import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { groupOfPath, navGroups } from '../layouts/navigation';
import CostCodePage, { cbsRows } from '../pages/catalog/CostCodePage';
import { boqApi, materialApi } from '../services/commercialApi';
import { useAuth } from '../stores/authStore';
import type { Me } from '../types/api';
import type { CostCodeDto, MaterialCatalog } from '../types/commercial';
import { P } from '../types/permissions';

const me = (permissions: string[]): Me => ({ userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const mount = (ui: ReactNode) => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);
};
const cc = (id: number, code: string, name: string, o: Partial<CostCodeDto> = {}): CostCodeDto => ({
  id, costCode: code, costName: name, parentId: null, costElement: 'MATERIAL', isActive: true, description: null, costBehavior: 'DIRECT', variability: 'VARIABLE',
  defaultUomId: null, defaultUomCode: null, allocationRule: 'NONE', isTimeRelated: false, sortOrder: 0, rowVersion: 'AA==', ...o,
});
const tree = [
  cc(1, 'QLCT', 'Quản lý công trường', { costElement: 'OVERHEAD', costBehavior: 'INDIRECT', variability: 'FIXED', isTimeRelated: true, sortOrder: 20 }),
  cc(2, 'VT', 'Vật tư', { sortOrder: 10 }),
  cc(3, 'VT.01', 'Thép', { parentId: 2, defaultUomCode: 'KG' }),
  cc(4, 'QLCT.01', 'Lương ban chỉ huy', { parentId: 1, costElement: 'LABOR', isActive: false }),
];

beforeEach(() => useAuth.setState({ me: me([P.est.boqView, P.est.boqManage]) }));
afterEach(() => { vi.restoreAllMocks(); useAuth.setState({ me: null }); });

describe('CBS tree', () => {
  it('orders siblings by display order then code, children under their parent, and hides collapsed branches', () => {
    expect(cbsRows(tree).map(r => [r.node.costCode, r.level])).toEqual([['VT', 0], ['VT.01', 1], ['QLCT', 0], ['QLCT.01', 1]]);
    expect(cbsRows(tree, new Set([2])).map(r => r.node.costCode)).toEqual(['VT', 'QLCT', 'QLCT.01']);
    // a node whose parent is not in the list (deleted) is shown at the top level instead of disappearing
    expect(cbsRows([cc(9, 'X', 'Mồ côi', { parentId: 99 })]).map(r => r.level)).toEqual([0]);
  });

  it('is listed under Danh mục for BOQ viewers, and the group keeps at most 10 items', () => {
    const g = navGroups.find(x => x.key === 'catalog')!;
    expect(g.items.find(i => i.to === '/cost-codes')?.perms).toEqual([P.est.boqView]);
    expect(groupOfPath('/cost-codes')).toBe('catalog');
    for (const x of navGroups) expect(x.items.length).toBeLessThanOrEqual(10);
  });

  it('shows the attributes, hides stopped codes by default and loads the defaults after confirmation', async () => {
    vi.spyOn(boqApi, 'costCodes').mockResolvedValue(tree);
    const load = vi.spyOn(boqApi, 'loadDefaultCostCodes').mockResolvedValue({ added: 9, skipped: 2, items: tree });
    mount(<CostCodePage />);
    expect(await screen.findByText('Quản lý công trường', { exact: false })).toBeInTheDocument();
    const row = screen.getByRole('rowheader', { name: /QLCT – Quản lý công trường/ }).closest('tr')!;
    expect(within(row).getByText('Gián tiếp · Cố định')).toBeInTheDocument();
    expect(within(row).getByText('Theo thời gian')).toBeInTheDocument();
    expect(screen.queryByText(/Lương ban chỉ huy/)).toBeNull();
    fireEvent.click(screen.getByRole('checkbox', { name: 'Hiện mã ngừng dùng' }));
    expect(await screen.findByText(/Lương ban chỉ huy/)).toBeInTheDocument();
    expect(screen.getByText('Ngừng dùng')).toBeInTheDocument();
    // collapse VT: its child disappears
    fireEvent.click(screen.getByRole('button', { name: 'Thu gọn VT' }));
    expect(screen.queryByText(/Thép/)).toBeNull();

    fireEvent.click(screen.getByRole('button', { name: 'Nạp CBS mặc định' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Nạp' }));
    await waitFor(() => expect(load).toHaveBeenCalled());
  });

  it('adds a child with the parent attributes prefilled and sends the new fields', async () => {
    vi.spyOn(boqApi, 'costCodes').mockResolvedValue(tree);
    vi.spyOn(materialApi, 'catalog').mockResolvedValue({ uoms: [{ id: 5, uomCode: 'KG', uomName: 'Kilogam', uomType: 'WEIGHT', isSystem: true }] } as unknown as MaterialCatalog);
    const create = vi.spyOn(boqApi, 'createCostCode').mockResolvedValue(tree[0]);
    mount(<CostCodePage />);
    fireEvent.click(await screen.findByRole('button', { name: 'Thêm mã con của QLCT' }));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByRole('textbox', { name: /^Mã/ })).toHaveValue('QLCT.');
    fireEvent.change(within(dialog).getByRole('textbox', { name: /^Mã/ }), { target: { value: 'qlct.02' } });
    fireEvent.change(within(dialog).getByRole('textbox', { name: /^Tên/ }), { target: { value: 'Lán trại' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Lưu' }));
    await waitFor(() => expect(create).toHaveBeenCalledWith(expect.objectContaining({
      costCode: 'QLCT.02', costName: 'Lán trại', parentId: 1, costElement: 'OVERHEAD', costBehavior: 'INDIRECT', variability: 'FIXED', isTimeRelated: true,
    })));
  });

  it('offers no change buttons to a user who can only view', async () => {
    useAuth.setState({ me: me([P.est.boqView]) });
    vi.spyOn(boqApi, 'costCodes').mockResolvedValue(tree);
    mount(<CostCodePage />);
    expect(await screen.findByText(/Thép/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Nạp CBS mặc định' })).toBeNull();
    expect(screen.queryByRole('button', { name: /Xóa / })).toBeNull();
  });
});
