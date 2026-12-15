import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { InvestorContractCard, expectedPartnerId } from '../modules/projects/InvestorContractCard';
import { projectApi } from '../services/api';
import { contractApi } from '../services/procurementApi';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me, ProjectDetail } from '../types/api';

const me = (permissions: string[]): Me => ({
  userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false,
  mustChangePassword: false, companies: [], permissions,
});
const project = (over: Partial<ProjectDetail> = {}): ProjectDetail => ({
  id: 7, projectCode: 'DA-1', projectName: 'Nhà xưởng', investorPartnerId: 10, investorName: 'CĐT A', mainContractorPartnerId: null, mainContractorName: null,
  projectTypeId: null, projectTypeName: null, branchId: null, branchName: null, opportunityId: null, location: null, contractValue: 1_000, budgetAmount: 0,
  currencyId: 1, currencyCode: 'VND', startDate: null, plannedEndDate: null, actualEndDate: null, projectManagerUserId: null, projectManagerName: null,
  progressPercent: 0, description: null, status: 'PLANNING', rowVersion: 'x', createdAt: '2026-12-01T00:00:00Z', members: [],
  links: { contracts: 0, boqs: 0, purchaseRequests: 0, purchaseOrders: 0, workPackages: 0, acceptances: 0, documents: 0, openPayables: 0, risks: 0, tasks: 0 },
  investorContract: null, ...over,
});
const contract = (id: number, contractType: string, partnerId: number, status = 'DRAFT') => ({
  id, contractNo: `HD-${id}`, contractName: 'HĐ', contractType, direction: 'REVENUE', projectId: 7, projectCode: 'DA-1', projectName: 'Nhà xưởng',
  partnerId, partnerName: `Đối tác ${partnerId}`, signedDate: null, expiryDate: null, originalValue: 5_000, approvedVariationValue: 0, currentValue: 5_000,
  currencyCode: 'VND', status,
});
const show = (el: React.ReactNode) => render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><MemoryRouter>{el}</MemoryRouter></QueryClientProvider>);
afterEach(() => { vi.restoreAllMocks(); useAuth.setState({ me: null }); });

describe('project ↔ investor contract', () => {
  it('expects the investor for INVESTOR contracts and the main contractor (else the investor) for MAIN_CONTRACTOR ones', () => {
    expect(expectedPartnerId({ investorPartnerId: 1, mainContractorPartnerId: null }, 'INVESTOR')).toBe(1);
    expect(expectedPartnerId({ investorPartnerId: 1, mainContractorPartnerId: null }, 'MAIN_CONTRACTOR')).toBe(1);
    expect(expectedPartnerId({ investorPartnerId: 1, mainContractorPartnerId: 2 }, 'MAIN_CONTRACTOR')).toBe(2);
  });

  it('offers only revenue contracts signed with the project\'s investor and links the chosen one', async () => {
    useAuth.setState({ me: me([P.prj.update, P.ctr.view]) });
    vi.spyOn(contractApi, 'list').mockResolvedValue({
      items: [contract(1, 'INVESTOR', 10), contract(2, 'INVESTOR', 99), contract(3, 'INVESTOR', 10, 'CANCELLED'), contract(4, 'MAIN_CONTRACTOR', 10)],
      page: 1, pageSize: 100, totalCount: 4, totalPages: 1,
    } as never);
    const link = vi.spyOn(projectApi, 'setInvestorContract').mockResolvedValue(project({ investorContract: {
      id: 1, contractNo: 'HD-1', contractName: 'HĐ', contractType: 'INVESTOR', partnerId: 10, partnerName: 'CĐT A', currentValue: 5_000, signedDate: null, status: 'DRAFT',
    } }));
    show(<InvestorContractCard p={project()} />);
    expect(screen.getByText(/giá trị hợp đồng của dự án đang là số nhập tay/)).toBeInTheDocument();
    const select = await screen.findByRole('combobox', { name: 'Chọn hợp đồng của dự án' });
    expect([...(select as HTMLSelectElement).options].map(o => o.value)).toEqual(['', '1', '4']);
    expect(screen.queryByRole('button', { name: 'Lập HĐ chủ đầu tư' })).not.toBeInTheDocument(); // no ctr.contract.manage
    fireEvent.change(select, { target: { value: '1' } });
    fireEvent.click(screen.getByRole('button', { name: 'Chọn' }));
    await waitFor(() => expect(link).toHaveBeenCalledWith(7, 1));
  });

  it('shows the linked contract read-only for users who cannot change the project', () => {
    useAuth.setState({ me: me([P.prj.view]) });
    show(<InvestorContractCard p={project({ investorContract: {
      id: 1, contractNo: 'HD-1', contractName: 'Thi công nhà xưởng', contractType: 'INVESTOR', partnerId: 10, partnerName: 'CĐT A', currentValue: 5_000, signedDate: '2026-01-10', status: 'ACTIVE',
    } })} />);
    expect(screen.getByText('HD-1')).toBeInTheDocument();
    expect(screen.getByText('Thi công nhà xưởng')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Bỏ liên kết|Đổi hợp đồng/ })).not.toBeInTheDocument();
  });
});
