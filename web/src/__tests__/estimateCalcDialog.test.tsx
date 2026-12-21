import { describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { BoqDetail } from '../types/commercial';

// D1-08 (discovery C – B9, Q5): no prefilled 6,5 / 5,5 / 8 %, a cost summary template declared by the enterprise must be chosen.
const create = vi.fn();
const preview = vi.fn();
vi.mock('../services/commercialApi', () => ({ estimateApi: { create: (...a: unknown[]) => create(...a), costLines: vi.fn(), compare: vi.fn() } }));
vi.mock('../services/estimationApi', () => ({
  analysisApi: { calculatePreview: (...a: unknown[]) => preview(...a) },
  calcTemplateApi: {
    list: async () => ({
      items: [
        { id: 1, templateCode: 'COMPAT', templateName: 'Mặc định (tương thích)', versionNo: 1, isCompat: true, status: 'ACTIVE' },
        { id: 2, templateCode: 'DN01', templateName: 'Tổng hợp chi phí xây dựng', versionNo: 1, isCompat: false, status: 'ACTIVE' },
      ],
      total: 2, page: 1, pageSize: 200,
    }),
    get: async () => ({ id: 2, lines: [{ lineCode: 'C', lineName: 'Chi phí chung', formula: 'TT * RATE / 100', ratePct: 7, isVisible: true }] }),
  },
}));

import * as dialogs from '../modules/estimation/EstimateCalcDialogs';
import { EstimateCalcDialog, estimateBody } from '../modules/estimation/EstimateCalcDialogs';

const boq = { id: 9, tenderPackageId: null, currencyCode: 'VND', totalAmount: 1000, estimates: [], items: [] } as unknown as BoqDetail;

function renderDialog() {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><MemoryRouter><EstimateCalcDialog boq={boq} open onClose={() => {}} /></MemoryRouter></QueryClientProvider>);
}

describe('estimate calculation dialog', () => {
  it('has no prefilled legal rates', () => {
    expect((dialogs as Record<string, unknown>).COMPAT_DEFAULTS).toBeUndefined();
  });

  it('requires a template: without one nothing is sent and the field explains why', async () => {
    expect(estimateBody(9, 'BUDGET', null, [], {})).toEqual({ body: null, errors: { calcTemplateId: 'Chọn mẫu tổng hợp kinh phí do doanh nghiệp khai báo.' } });
    renderDialog();
    await screen.findByRole('option', { name: /DN01/ });
    expect(screen.queryByRole('option', { name: /tương thích/i })).toBeNull();
    for (const v of ['6,5', '5,5', '8']) expect(screen.queryByDisplayValue(v)).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Lập dự toán' }));
    expect(await screen.findByText('Chọn mẫu tổng hợp kinh phí do doanh nghiệp khai báo.')).toBeTruthy();
    expect(create).not.toHaveBeenCalled();
  });

  it('sends the chosen template and only the rates typed (an empty rate is the template\'s own)', async () => {
    expect(estimateBody(9, 'BUDGET', 2, [{ lineCode: 'C' }, { lineCode: 'TL' }], { C: '6,5', TL: '' }).body)
      .toEqual({ boqId: 9, estimateType: 'BUDGET', overheadPct: 0, profitPct: 0, vatPct: 0, calcTemplateId: 2, rates: { C: 6.5 } });
    expect(estimateBody(9, 'BUDGET', 2, [{ lineCode: 'C' }], { C: 'abc' }).errors).toEqual({ 'rates.C': 'Tỷ lệ không phải là số.' });
    create.mockResolvedValue({ id: 1 });
    renderDialog();
    await screen.findByRole('option', { name: /DN01/ });
    fireEvent.change(screen.getByLabelText(/Mẫu tổng hợp kinh phí/), { target: { value: '2' } });
    await screen.findByText(/Chi phí chung \(%\)/);
    fireEvent.click(screen.getByRole('button', { name: 'Lập dự toán' }));
    await waitFor(() => expect(create).toHaveBeenCalledWith({ boqId: 9, estimateType: 'BUDGET', overheadPct: 0, profitPct: 0, vatPct: 0, calcTemplateId: 2, rates: null }));
  });
});
