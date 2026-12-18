import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { Breadcrumb } from '../layouts/Breadcrumb';
import ContractMarginPage from '../pages/estimation/ContractMarginPage';
import { boqSheetApi } from '../services/estimationApi';
import { HttpError } from '../services/http';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { ContractMargin } from '../types/estimation';

const me = (permissions: string[]): Me => ({ userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const mount = () => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter initialEntries={['/boqs/5/contract-margin']}><Breadcrumb />
    <Routes><Route path="/boqs/:id/contract-margin" element={<ContractMarginPage />} /></Routes></MemoryRouter></QueryClientProvider>);
};
afterEach(() => { vi.restoreAllMocks(); useAuth.setState({ me: null }); });

const margin = (o: Partial<ContractMargin> = {}): ContractMargin => ({
  boqId: 5, boqNo: 'BOQ-NB', versionNo: 1, status: 'DRAFT', contractBoqId: 4, contractBoqNo: 'BOQ-HD', contractVersionNo: 2, contractStatus: 'APPROVED', currencyCode: 'VND',
  contractAmount: 130_000_000, amount: 113_000_000, margin: 17_000_000, marginPct: 13.08, targetCost: null, targetGap: null, marginAtTarget: null, marginPctAtTarget: null,
  matched: 2, added: 1, missing: 1, notes: ['1 dòng hợp đồng chưa có trong dự toán nội bộ.'],
  sections: [{ sectionNo: '1', sectionName: 'Phần móng', contractAmount: 120_000_000, amount: 113_000_000, margin: 7_000_000, marginPct: 5.83, rows: [
    { kind: 'MATCHED', itemId: 21, contractItemId: 11, itemNo: '1.1', description: 'Bê tông móng', uomText: 'm3', quantity: 100, unitPrice: 900_000, amount: 90_000_000,
      contractQuantity: 100, contractUnitPrice: 1_000_000, contractAmount: 100_000_000, margin: 10_000_000, marginPct: 10, quantityDiffers: false },
    { kind: 'ADDED', itemId: 23, contractItemId: null, itemNo: '1.3', description: 'Bơm hút nước', uomText: 'm3', quantity: 1, unitPrice: 3_000_000, amount: 3_000_000,
      contractQuantity: null, contractUnitPrice: null, contractAmount: 0, margin: -3_000_000, marginPct: null, quantityDiffers: false },
  ] }],
  ...o,
});

describe('Lãi kế hoạch dự toán nội bộ (V079)', () => {
  it('shows totals, line kinds and saves the target cost on a draft', async () => {
    useAuth.setState({ me: me([P.est.boqView, P.est.boqManage]) });
    vi.spyOn(boqSheetApi, 'contractMargin').mockResolvedValue(margin());
    const save = vi.spyOn(boqSheetApi, 'setTargetCost').mockResolvedValue({ boqId: 5, targetCost: 110_000_000 });
    mount();
    await screen.findByRole('heading', { name: 'Lãi kế hoạch – BOQ-NB v1' });
    expect(within(screen.getByRole('table')).getByText('Phát sinh nội bộ')).toBeInTheDocument();
    expect(screen.getByText('1 dòng hợp đồng chưa có trong dự toán nội bộ.')).toBeInTheDocument();
    expect(screen.getByRole('navigation', { name: 'Breadcrumb' })).toHaveTextContent('Lãi kế hoạch');
    fireEvent.change(screen.getByLabelText('Chi phí mục tiêu'), { target: { value: '110.000.000' } });
    fireEvent.click(screen.getByRole('button', { name: 'Lưu' }));
    await waitFor(() => expect(save).toHaveBeenCalledWith(5, 110_000_000));
  });

  it('is read-only once approved and warns when the internal estimate is over target', async () => {
    useAuth.setState({ me: me([P.est.boqView, P.est.boqManage]) });
    vi.spyOn(boqSheetApi, 'contractMargin').mockResolvedValue(margin({ status: 'APPROVED', targetCost: 110_000_000, targetGap: 3_000_000, marginAtTarget: 20_000_000, marginPctAtTarget: 15.38 }));
    mount();
    expect(await screen.findByText(/vượt mục tiêu/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Lưu' })).toBeNull();
  });

  it('explains when the BOQ was not made from a contract estimate', async () => {
    useAuth.setState({ me: me([P.est.boqView]) });
    vi.spyOn(boqSheetApi, 'contractMargin').mockRejectedValue(new HttpError(422, { code: 'NOT_FROM_CONTRACT', message: 'x', details: null }));
    mount();
    expect(await screen.findByText('Dự toán này không lập từ dự toán hợp đồng')).toBeInTheDocument();
  });
});
