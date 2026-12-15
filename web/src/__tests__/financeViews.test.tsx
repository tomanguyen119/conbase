import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { AcceptanceListPage } from '../pages/finance/AcceptancePages';
import { ClaimListPage } from '../pages/finance/ClaimPages';
import { acceptanceViews, claimViews } from '../modules/finance/views';
import { acceptanceApi, claimApi } from '../services/financeApi';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';

const me = (permissions: string[]): Me => ({
  userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false,
  mustChangePassword: false, companies: [], permissions,
});
const empty = { items: [], page: 1, pageSize: 20, totalCount: 0, totalPages: 0 };
const show = (el: React.ReactNode) => render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><MemoryRouter>{el}</MemoryRouter></QueryClientProvider>);
afterEach(() => { vi.restoreAllMocks(); useAuth.setState({ me: null }); });

describe('module views over acceptances and payment claims', () => {
  it('investor completed value: only INVESTOR acceptances, no type filter to change', async () => {
    useAuth.setState({ me: me([P.acp.view]) });
    const list = vi.spyOn(acceptanceApi, 'list').mockResolvedValue(empty as never);
    show(<AcceptanceListPage view={acceptanceViews.find(v => v.key === 'investor')} />);
    expect(screen.getByRole('heading', { name: 'Xác nhận giá trị hoàn thành' })).toBeInTheDocument();
    await waitFor(() => expect(list).toHaveBeenCalledWith(expect.objectContaining({ acceptanceType: 'INVESTOR' })));
    expect(screen.queryByRole('combobox', { name: 'Lọc loại' })).not.toBeInTheDocument();
    expect(screen.getByRole('link', { name: /Tất cả biên bản/ })).toHaveAttribute('href', '/acceptances');
  });

  it('subcontractor payment requests ask the API for SUBCONTRACT contracts only', async () => {
    useAuth.setState({ me: me([P.acp.claimView]) });
    const list = vi.spyOn(claimApi, 'list').mockResolvedValue(empty as never);
    show(<ClaimListPage view={claimViews.find(v => v.key === 'subcontract')} />);
    expect(screen.getByRole('heading', { name: 'Đề nghị thanh toán thầu phụ' })).toBeInTheDocument();
    await waitFor(() => expect(list).toHaveBeenCalledWith(expect.objectContaining({ contractType: 'SUBCONTRACT' })));
  });

  it('investor requests and the central list use the server\'s direction values (RECEIVABLE / PAYABLE)', async () => {
    useAuth.setState({ me: me([P.acp.claimView]) });
    const list = vi.spyOn(claimApi, 'list').mockResolvedValue({ ...empty, items: [{ id: 1, claimNo: 'HS-1', contractId: 1, contractNo: 'HD-1', projectId: 1, projectCode: 'P1', partnerName: 'CĐT A', direction: 'RECEIVABLE', periodNo: 1, claimDate: '2026-12-01', grossAmount: 1, advanceRecovery: 0, retentionAmount: 0, deductions: 0, vatAmount: 0, netAmount: 1, certifiedAmount: null, certifiedDate: null, status: 'DRAFT' }], totalCount: 1, totalPages: 1 } as never);
    show(<ClaimListPage view={claimViews.find(v => v.key === 'investor')} />);
    await waitFor(() => expect(list).toHaveBeenCalledWith(expect.objectContaining({ direction: 'RECEIVABLE' })));
    vi.restoreAllMocks();
    vi.spyOn(claimApi, 'list').mockResolvedValue({ ...empty, items: [{ id: 1, claimNo: 'HS-1', contractId: 1, contractNo: 'HD-1', projectId: 1, projectCode: 'P1', partnerName: 'CĐT A', direction: 'RECEIVABLE', periodNo: 1, claimDate: '2026-12-01', grossAmount: 1, advanceRecovery: 0, retentionAmount: 0, deductions: 0, vatAmount: 0, netAmount: 1, certifiedAmount: null, certifiedDate: null, status: 'DRAFT' }], totalCount: 1, totalPages: 1 } as never);
    show(<ClaimListPage />);
    const dir = await screen.findByRole('combobox', { name: 'Lọc chiều' });
    expect([...(dir as HTMLSelectElement).options].map(o => o.value)).toEqual(['', 'RECEIVABLE', 'PAYABLE']);
    expect((await screen.findAllByText('Thu (CĐT)')).length).toBeGreaterThan(0);
  });
});
