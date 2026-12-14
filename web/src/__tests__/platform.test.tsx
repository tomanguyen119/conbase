import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { treeOrder } from '../utils/tree';
import { periodActions } from '../utils/periods';
import { periodApi } from '../services/platformApi';
import PeriodsPage from '../pages/admin/PeriodsPage';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { FiscalPeriodDto } from '../types/platform';

const me = (permissions: string[]): Me => ({ userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const wrap = (ui: ReactNode) => render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);
const year = new Date().getFullYear();
const period = (m: number, isClosed: boolean): FiscalPeriodDto => {
  const mm = String(m).padStart(2, '0');
  return { id: m, periodCode: `${year}-${mm}`, startDate: `${year}-${mm}-01`, endDate: `${year}-${mm}-28`, isClosed, closedAt: isClosed ? `${year}-${mm}-28T10:00:00Z` : null };
};

describe('treeOrder', () => {
  it('orders depth-first with depth and keeps orphans as roots', () => {
    const items = [{ id: 3, p: 2 }, { id: 1, p: null }, { id: 2, p: 1 }, { id: 9, p: 77 }];
    expect(treeOrder(items, x => x.p).map(r => [r.item.id, r.depth])).toEqual([[1, 0], [2, 1], [3, 2], [9, 0]]);
  });

  it('never loops on bad data (a cycle is simply not rendered twice)', () => {
    const items = [{ id: 1, p: 2 }, { id: 2, p: 1 }, { id: 3, p: null }];
    const out = treeOrder(items, x => x.p);
    expect(out.map(r => r.item.id)).toEqual([3]);
  });
});

describe('fiscal period sequence', () => {
  it('allows closing only the first open period and reopening only the last closed one', () => {
    const list = [period(3, false), period(1, true), period(2, true), period(4, false)];
    const r = periodActions(list);
    expect(list.filter(r.canClose).map(p => p.id)).toEqual([3]);
    expect(list.filter(r.canReopen).map(p => p.id)).toEqual([2]);
  });
});

describe('PeriodsPage', () => {
  beforeEach(() => useAuth.setState({ me: null, status: 'anonymous' }));
  afterEach(() => vi.restoreAllMocks());

  it('shows the next close action and hides reopen without core.period.reopen', async () => {
    vi.spyOn(periodApi, 'list').mockResolvedValue([period(1, true), period(2, false), period(3, false)]);
    useAuth.setState({ me: me([P.core.periodManage]), status: 'authenticated' });
    wrap(<PeriodsPage />);
    expect(await screen.findByText(`Kỳ ${year}-02`)).toBeInTheDocument();
    expect(screen.getAllByRole('button', { name: 'Khóa sổ' })).toHaveLength(1);
    expect(screen.queryByRole('button', { name: 'Mở lại' })).toBeNull();
  });

  it('offers reopen on the latest closed period with the reopen permission', async () => {
    vi.spyOn(periodApi, 'list').mockResolvedValue([period(1, true), period(2, true), period(3, false)]);
    useAuth.setState({ me: me([P.core.periodManage, P.core.periodReopen]), status: 'authenticated' });
    wrap(<PeriodsPage />);
    expect(await screen.findAllByRole('button', { name: 'Mở lại' })).toHaveLength(1);
  });
});
