import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import ContractListPage from '../pages/contracts/ContractPages';
import { contractKinds, kindOfContract } from '../modules/contracts/kinds';
import { navGroups } from '../layouts/navigation';
import { contractApi } from '../services/procurementApi';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';

const me = (permissions: string[]): Me => ({
  userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false,
  mustChangePassword: false, companies: [], permissions,
});
const empty = { items: [], total: 0, page: 1, pageSize: 20 };
const show = (ui: React.ReactNode) =>
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);

afterEach(() => { vi.restoreAllMocks(); useAuth.setState({ me: null }); });

describe('contract kinds', () => {
  it('cover every contract type exactly once', () => {
    const types = contractKinds.flatMap(k => k.types);
    expect(new Set(types).size).toBe(types.length);
    expect([...types].sort()).toEqual(['EQUIPMENT_RENTAL', 'INVESTOR', 'MAIN_CONTRACTOR', 'SERVICE', 'SUBCONTRACT', 'SUPPLY']);
    expect(kindOfContract('MAIN_CONTRACTOR')?.key).toBe('revenue');
  });

  it('sit in the module where the work is done', () => {
    const groupOf = (to: string) => navGroups.find(g => g.items.some(i => i.to === to))?.key;
    expect(groupOf('/contracts/revenue')).toBe('sales');
    expect(groupOf('/contracts/subcontract')).toBe('projects');
    expect(groupOf('/contracts/supply')).toBe('supply');
    expect(groupOf('/contracts/service')).toBe('supply');
    expect(groupOf('/contracts/equipment-rental')).toBe('assets');
  });

  it('a kind page asks the API for its contracts only and creates only its own type', async () => {
    useAuth.setState({ me: me([P.ctr.view, P.ctr.manage]) });
    const list = vi.spyOn(contractApi, 'list').mockResolvedValue(empty as never);
    show(<ContractListPage kind="supply" />);
    expect(screen.getByRole('heading', { name: 'Hợp đồng nhà cung cấp' })).toBeInTheDocument();
    await waitFor(() => expect(list).toHaveBeenCalledWith(expect.objectContaining({ contractType: 'SUPPLY' })));
    expect(screen.queryByLabelText('Lọc theo loại')).not.toBeInTheDocument();
    expect(screen.queryByLabelText('Lọc theo chiều')).not.toBeInTheDocument();
    expect(within(screen.getByRole('navigation', { name: 'Chức năng liên quan' })).getByRole('link', { name: 'Đơn hàng nhà cung cấp' })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Tạo hợp đồng nhà cung cấp' }));
    const type = await screen.findByLabelText(/^Loại hợp đồng/);
    expect([...(type as HTMLSelectElement).options].map(o => o.value)).toEqual(['SUPPLY']);
  });

  it('the revenue page filters by direction and offers both revenue types', async () => {
    useAuth.setState({ me: me([P.ctr.view]) });
    const list = vi.spyOn(contractApi, 'list').mockResolvedValue(empty as never);
    show(<ContractListPage kind="revenue" />);
    await waitFor(() => expect(list).toHaveBeenCalledWith(expect.objectContaining({ direction: 'REVENUE' })));
    const filter = screen.getByLabelText('Lọc theo loại') as HTMLSelectElement;
    expect([...filter.options].map(o => o.value)).toEqual(['', 'INVESTOR', 'MAIN_CONTRACTOR']);
    expect(screen.queryByRole('button', { name: /Tạo/ })).not.toBeInTheDocument(); // no manage permission
  });

  it('the overall list links to every kind', () => {
    useAuth.setState({ me: me([P.ctr.view]) });
    vi.spyOn(contractApi, 'list').mockResolvedValue(empty as never);
    show(<ContractListPage />);
    const nav = screen.getByRole('navigation', { name: 'Hợp đồng theo loại' });
    for (const k of contractKinds) expect(within(nav).getByRole('link', { name: k.label })).toHaveAttribute('href', k.path);
  });
});
