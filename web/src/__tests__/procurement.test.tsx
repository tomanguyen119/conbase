import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { LabelBadge } from '../components/StatusBadge';
import { ProjectCostCard } from '../modules/purchasing/ProjectProcurementCards';
import { contractStatus, contractTransitions, poStatus, sourceLink } from '../utils/labels';
import type { ProjectCostSummary } from '../types/procurement';

describe('procurement labels', () => {
  it('renders the Vietnamese label of a status and falls back to the raw code', () => {
    const { rerender } = render(<LabelBadge map={poStatus} status="APPROVED" />);
    expect(screen.getByText(poStatus.APPROVED.label)).toBeInTheDocument();
    rerender(<LabelBadge map={poStatus} status="UNKNOWN_X" />);
    expect(screen.getByText('UNKNOWN_X')).toBeInTheDocument();
  });
  it('links workflow documents of phase 3 to their screens', () => {
    expect(sourceLink('PURCHASE_ORDER', 5)).toBe('/purchase-orders/5');
    expect(sourceLink('PURCHASE_REQUEST', 2)).toBe('/purchase-requests/2');
    expect(sourceLink('CONTRACT', 7)).toBe('/contracts/7');
    expect(sourceLink('VARIATION', 9)).toBe('/variations/9');
    expect(sourceLink('NOPE', 1)).toBeNull();
  });
  it('only offers contract transitions to known statuses and never out of a final state', () => {
    for (const [from, tos] of Object.entries(contractTransitions)) {
      expect(contractStatus[from]).toBeDefined();
      for (const to of tos) expect(contractStatus[to]).toBeDefined();
    }
    expect(contractTransitions.TERMINATED ?? []).toEqual([]);
    expect(contractTransitions.CANCELLED ?? []).toEqual([]);
  });
});

describe('ProjectCostCard', () => {
  afterEach(() => vi.restoreAllMocks());
  const summary = (over: Partial<ProjectCostSummary>): ProjectCostSummary => ({
    projectId: 1, currencyCode: 'VND', budgetAmount: 224_000_000, contractValue: 0, committedCost: 150_000_000, incurredCost: 0, settledCost: 0, committedRevenue: 0,
    budgetRemaining: 74_000_000, poCommittedLedger: 100_000_000, poCommittedDocuments: 100_000_000, contractCommittedLedger: 50_000_000, contractCommittedDocuments: 50_000_000,
    poReconciled: true, contractReconciled: true, stockIncurredLedger: 0, stockIncurredDocuments: 0, equipmentIncurredLedger: 0, equipmentIncurredDocuments: 0,
    stockReconciled: true, equipmentReconciled: true, bySource: [], ...over,
  });
  const mount = (s: ProjectCostSummary) => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(async input => {
      const url = String(input instanceof Request ? input.url : input);
      const data = url.includes('/cost-summary') ? s : { items: [], page: 1, pageSize: 20, totalCount: 0, totalPages: 0 };
      return new Response(JSON.stringify({ success: true, data }), { status: 200, headers: { 'Content-Type': 'application/json' } });
    });
    const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(<QueryClientProvider client={qc}><MemoryRouter><ProjectCostCard projectId={1} /></MemoryRouter></QueryClientProvider>);
  };
  it('shows that the committed ledger matches purchase orders and contracts', async () => {
    mount(summary({}));
    expect(await screen.findByText(/Đơn mua hàng: sổ cam kết khớp chứng từ/)).toBeInTheDocument();
    expect(screen.getByText(/Hợp đồng & phát sinh: sổ cam kết khớp chứng từ/)).toBeInTheDocument();
  });
  it('flags a mismatch and a budget overrun', async () => {
    mount(summary({ poReconciled: false, poCommittedLedger: 90_000_000, budgetRemaining: -5_000_000 }));
    expect(await screen.findByText(/Đơn mua hàng: sổ cam kết KHÔNG khớp chứng từ/)).toBeInTheDocument();
    expect(screen.getByText(/vượt ngân sách/)).toBeInTheDocument();
  });
});
