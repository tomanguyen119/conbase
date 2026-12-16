import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { StockReconcileBanner } from '../pages/inventory/InventoryPages';
import { ProjectProgressCard } from '../modules/construction/ProjectConstructionCards';
import { useAuth } from '../stores/authStore';
import { fmtPercent } from '../utils/format';
import type { Me } from '../types/api';
import type { ProgressEntryDto, ProjectProgress, StockReconciliation, WbsItemDto } from '../types/operations';
import { incidentStatus, incidentTransitions, ncrStatus, ncrTransitions, stockDocCreatable, stockDocType } from '../utils/labels';

const me = (userId: number, permissions: string[]): Me => ({ userId, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const paged = <T,>(items: T[]) => ({ items, page: 1, pageSize: 20, total: items.length });

/** Routes fetch() to canned API payloads by URL fragment. */
function mockApi(routes: Record<string, unknown>) {
  vi.spyOn(globalThis, 'fetch').mockImplementation(async input => {
    const url = String(input instanceof Request ? input.url : input);
    const key = Object.keys(routes).find(k => url.includes(k));
    const data = key ? routes[key] : paged([]);
    return new Response(JSON.stringify({ success: true, data }), { status: 200, headers: { 'Content-Type': 'application/json' } });
  });
}
const mount = (ui: ReactNode) => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);
};

describe('phase-4 labels', () => {
  it('names every user-creatable stock document type', () => {
    for (const t of stockDocCreatable) expect(stockDocType[t]).toBeDefined();
    expect(stockDocCreatable).not.toContain('TRANSFER_IN');
    expect(stockDocCreatable).not.toContain('ADJUSTMENT');
  });
  it('only offers NCR and incident transitions to known statuses, never out of a closed one', () => {
    for (const [map, tr] of [[ncrStatus, ncrTransitions], [incidentStatus, incidentTransitions]] as const)
      for (const [from, tos] of Object.entries(tr)) { expect(map[from]).toBeDefined(); for (const to of tos) expect(map[to]).toBeDefined(); }
    expect(ncrTransitions.CLOSED ?? []).toEqual([]);
    expect(incidentTransitions.CLOSED ?? []).toEqual([]);
  });
});

describe('StockReconcileBanner', () => {
  afterEach(() => vi.restoreAllMocks());
  it('confirms that stock balances equal the stock ledger', async () => {
    mockApi({ '/api/inventory/reconciliation': { checked: 12, reconciled: true, mismatches: [] } satisfies StockReconciliation });
    mount(<StockReconcileBanner />);
    expect(await screen.findByText('Tồn kho khớp sổ kho.')).toBeInTheDocument();
    expect(screen.getByText(/12 số dư/)).toBeInTheDocument();
  });
  it('lists mismatching balances', async () => {
    mockApi({
      '/api/inventory/reconciliation': {
        checked: 3, reconciled: false,
        mismatches: [{ warehouseId: 1, warehouseCode: 'KHO-001', materialId: 2, materialCode: 'XM-PC40', lotId: null, balanceQty: 10, ledgerQty: 8, balanceValue: 1, ledgerValue: 1 }],
      } satisfies StockReconciliation,
    });
    mount(<StockReconcileBanner />);
    expect(await screen.findByText(/Phát hiện 1 số dư lệch sổ kho/)).toBeInTheDocument();
    expect(screen.getByText(/KHO-001 \/ XM-PC40/)).toBeInTheDocument();
  });
});

describe('ProjectProgressCard', () => {
  beforeEach(() => useAuth.setState({ me: null, status: 'anonymous' }));
  afterEach(() => vi.restoreAllMocks());
  const item = (o: Partial<WbsItemDto>): WbsItemDto => ({
    id: 1, parentId: null, wbsCode: '1', wbsName: 'Phần móng', level: 1, sortOrder: 1, plannedStart: null, plannedEnd: null, actualStart: null, actualEnd: null, weight: 1,
    progressPercent: 0, responsibleUserId: null, responsibleName: null, isMilestone: false, isLeaf: true, pendingEntries: 0, verifiedEntries: 0, nodeType: null, status: 'ACTIVE', description: null, ...o,
  });
  const progress: ProjectProgress = {
    projectId: 7, progressPercent: 63.33, computedPercent: 63.33, reconciled: true, leafCount: 2, verifiedEntries: 2,
    items: [item({ id: 1, wbsCode: '1', wbsName: 'Phần ngầm', isLeaf: false, progressPercent: 63.33 }), item({ id: 2, parentId: 1, level: 2, wbsCode: '1.1', wbsName: 'Đào đất', progressPercent: 100, verifiedEntries: 1 }),
      item({ id: 3, parentId: 1, level: 2, wbsCode: '1.2', wbsName: 'Bê tông móng', weight: 2, progressPercent: 45, pendingEntries: 1 })],
  };
  const entry = (o: Partial<ProgressEntryDto>): ProgressEntryDto => ({
    id: 10, entryDate: '2026-12-01', wbsItemId: 3, wbsCode: '1.2', wbsName: 'Bê tông móng', boqItemId: null, boqItemNo: null, uomCode: null, quantity: 0, progressPercent: 60,
    siteDiaryId: null, reportedBy: 5, reportedByName: 'Kỹ sư A', verifiedBy: null, verifiedByName: null, note: null, status: 'SUBMITTED', createdAt: '2026-12-01T00:00:00Z', ...o,
  });

  it('shows the project progress computed from verified entries and the WBS tree', async () => {
    mockApi({ '/api/projects/7/wbs': progress, '/api/projects/7/progress': paged([entry({})]) });
    mount(<ProjectProgressCard projectId={7} editable />);
    expect(await screen.findByText('Khớp tính toán WBS')).toBeInTheDocument();
    expect(screen.getAllByText(fmtPercent(63.33)).length).toBeGreaterThan(0);
    expect(screen.getAllByText(/Bê tông móng/).length).toBe(2); // WBS row + its submitted entry
    expect(screen.getByText('1 chờ xác nhận')).toBeInTheDocument();
  });

  it('lets another user verify a submitted entry but never its reporter (four-eyes)', async () => {
    mockApi({ '/api/projects/7/wbs': progress, '/api/projects/7/progress': paged([entry({})]) });
    useAuth.setState({ me: me(9, ['ops.progress.verify']), status: 'authenticated' });
    mount(<ProjectProgressCard projectId={7} editable />);
    expect(await screen.findByRole('button', { name: 'Xác nhận' })).toBeInTheDocument();
  });

  it('hides verify from the reporter of the entry', async () => {
    mockApi({ '/api/projects/7/wbs': progress, '/api/projects/7/progress': paged([entry({})]) });
    useAuth.setState({ me: me(5, ['ops.progress.verify', 'ops.diary.manage']), status: 'authenticated' });
    mount(<ProjectProgressCard projectId={7} editable />);
    expect(await screen.findByText('Kỹ sư A')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Xác nhận' })).not.toBeInTheDocument();
  });

  it('flags a stored progress that differs from the WBS computation', async () => {
    mockApi({ '/api/projects/7/wbs': { ...progress, progressPercent: 50, reconciled: false }, '/api/projects/7/progress': paged([]) });
    mount(<ProjectProgressCard projectId={7} editable={false} />);
    expect(await screen.findByText(`Lệch: tính lại ${fmtPercent(63.33)}`)).toBeInTheDocument();
  });
});
