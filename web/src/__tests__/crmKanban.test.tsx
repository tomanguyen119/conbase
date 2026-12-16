import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { OpportunityListPage } from '../pages/crm/CrmPages';
import { kanbanStages, stageTargets } from '../pages/crm/OpportunityKanban';
import { crmApi } from '../services/commercialApi';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { OpportunityListItem } from '../types/commercial';

const me = (permissions: string[]): Me => ({ userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const mount = (ui: ReactNode, path = '/crm') => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter initialEntries={[path]}>{ui}</MemoryRouter></QueryClientProvider>);
};
const opp = (id: number, stage: string, o: Partial<OpportunityListItem> = {}): OpportunityListItem => ({
  id, opportunityCode: `CH-${id}`, opportunityName: `Cơ hội ${id}`, customerPartnerId: 1, customerName: 'Khách A', estimatedValue: 1_000_000_000, winProbability: 40,
  expectedRevenue: 400_000_000, expectedAwardDate: null, ownerUserId: 1, ownerName: 'Lan', stage, openActivities: 0, ...o,
});
const board: Record<string, OpportunityListItem[]> = { LEAD: [opp(1, 'LEAD'), opp(2, 'LEAD')], PROPOSAL: [opp(3, 'PROPOSAL')], WON: [opp(4, 'WON')] };

beforeEach(() => {
  localStorage.clear();
  useAuth.setState({ me: me([P.crm.view, P.crm.manage]) });
  vi.spyOn(crmApi, 'pipeline').mockResolvedValue([]);
  vi.spyOn(crmApi, 'list').mockImplementation(async p => {
    const items = board[p.stage as string] ?? [];
    return { items, page: 1, pageSize: 50, total: p.stage === 'LEAD' ? 75 : items.length };
  });
});
afterEach(() => { vi.restoreAllMocks(); useAuth.setState({ me: null }); localStorage.clear(); });

describe('opportunity kanban', () => {
  it('only lets open opportunities move, never back from a final stage', () => {
    expect(kanbanStages).toEqual(['LEAD', 'QUALIFIED', 'PROPOSAL', 'TENDERING', 'NEGOTIATION', 'WON', 'LOST']);
    expect(stageTargets('LEAD')).toContain('WON');
    expect(stageTargets('LEAD')).not.toContain('LEAD');
    expect(stageTargets('WON')).toEqual([]);
    expect(stageTargets('CANCELLED')).toEqual([]);
  });

  it('switches to the board, loads one column per stage and remembers the choice', async () => {
    mount(<OpportunityListPage />);
    fireEvent.click(await screen.findByRole('button', { name: 'Kanban' }));
    const lead = await screen.findByRole('region', { name: 'Tiềm năng' });
    expect(await within(lead).findByText('Cơ hội 1')).toBeInTheDocument();
    expect(within(lead).getByText(/Hiển thị 2\/75/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Kanban' })).toHaveAttribute('aria-pressed', 'true');
    expect(localStorage.getItem('conbase.crm.view')).toBe('kanban');
    await waitFor(() => expect(crmApi.list).toHaveBeenCalledWith(expect.objectContaining({ stage: 'NEGOTIATION', pageSize: 50 })));
    // a won card cannot be moved
    expect(screen.queryByLabelText('Chuyển giai đoạn CH-4')).toBeNull();
  });

  it('moves an open card directly and asks for a reason before marking it lost', async () => {
    const st = vi.spyOn(crmApi, 'stage').mockResolvedValue({} as never);
    mount(<OpportunityListPage />, '/crm?view=kanban');
    fireEvent.change(await screen.findByLabelText('Chuyển giai đoạn CH-1'), { target: { value: 'QUALIFIED' } });
    await waitFor(() => expect(st).toHaveBeenCalledWith(1, 'QUALIFIED', null, null));

    fireEvent.change(screen.getByLabelText('Chuyển giai đoạn CH-3'), { target: { value: 'LOST' } });
    const dialog = await screen.findByRole('dialog');
    fireEvent.click(within(dialog).getByRole('button', { name: 'Xác nhận' }));
    expect(await within(dialog).findByText('Vui lòng nhập lý do.')).toBeInTheDocument();
    expect(st).toHaveBeenCalledTimes(1);
    fireEvent.change(within(dialog).getByLabelText(/Lý do/), { target: { value: 'Giá cao' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Xác nhận' }));
    await waitFor(() => expect(st).toHaveBeenCalledWith(3, 'LOST', 'Giá cao', null));
  });

  it('read-only users see the board without move controls', async () => {
    useAuth.setState({ me: me([P.crm.view]) });
    mount(<OpportunityListPage />, '/crm?view=kanban');
    expect(await screen.findByText('Cơ hội 1')).toBeInTheDocument();
    expect(screen.queryByLabelText('Chuyển giai đoạn CH-1')).toBeNull();
  });
});
