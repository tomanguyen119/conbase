import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { PaymentOrderListPage, PaymentPlanDetailPage } from '../pages/finance/PaymentPages';
import { useAuth } from '../stores/authStore';
import type { Me } from '../types/api';
import type { PaymentOrderDto, PlanDetail, PlanLineDto } from '../types/finance';
import { P } from '../types/permissions';
import { claimStatus, orderStatus, payableStatus, planLineStatus, planStatus } from '../utils/labels';

const me = (userId: number, permissions: string[]): Me => ({ userId, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const paged = <T,>(items: T[]) => ({ items, page: 1, pageSize: 20, total: items.length });

let calls: { url: string; method: string }[] = [];
function mockApi(routes: Record<string, unknown>) {
  calls = [];
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const url = String(input instanceof Request ? input.url : input);
    const method = (init?.method ?? (input instanceof Request ? input.method : 'GET')).toUpperCase();
    calls.push({ url, method });
    const key = Object.keys(routes).find(k => url.includes(k));
    const data = key ? routes[key] : paged([]);
    return new Response(JSON.stringify({ success: true, data }), { status: 200, headers: { 'Content-Type': 'application/json' } });
  });
}
const mount = (ui: ReactNode, path = '/', url = '/') => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter initialEntries={[url]}><Routes><Route path={path} element={ui} /></Routes></MemoryRouter></QueryClientProvider>);
};

const order = (o: Partial<PaymentOrderDto>): PaymentOrderDto => ({
  id: 7, orderNo: 'LC-2026-00007', planId: 3, planNo: 'KHTT-2026-W51', planLineId: 11, payableId: 5, payableNo: 'CNPT-0005', partnerId: 9, partnerName: 'Thầu phụ Móng',
  partnerBankAccount: null, bankAccountId: 1, bankAccountCode: 'VCB-01', bankName: 'Vietcombank', amount: 7_200_000, bankReference: null, sentAt: null, confirmedAt: null,
  confirmedByName: null, failureReason: null, voucherNo: null, voucherDate: null, projectCode: 'DA-001', description: 'Tạm ứng', status: 'SENT_TO_BANK', createdAt: '2026-12-01T00:00:00Z',
  createdBy: 100, createdByName: 'Người lập', ...o,
});

describe('phase-5 labels', () => {
  it('labels every status the backend can return', () => {
    for (const s of ['DRAFT', 'PENDING_APPROVAL', 'APPROVED', 'REJECTED', 'EXECUTING', 'CLOSED', 'CANCELLED']) expect(planStatus[s]).toBeDefined();
    for (const s of ['PROPOSED', 'APPROVED', 'REJECTED', 'DEFERRED', 'PAID', 'CANCELLED']) expect(planLineStatus[s]).toBeDefined();
    for (const s of ['CREATED', 'SENT_TO_BANK', 'CONFIRMED', 'FAILED', 'CANCELLED']) expect(orderStatus[s]).toBeDefined();
    for (const s of ['OPEN', 'PARTIALLY_PAID', 'PAID', 'CANCELLED']) expect(payableStatus[s]).toBeDefined();
    for (const s of ['DRAFT', 'PENDING_APPROVAL', 'SUBMITTED', 'CERTIFIED', 'REJECTED', 'CANCELLED']) expect(claimStatus[s]).toBeDefined();
  });
  it('never shows a transfer sent to the bank as paid', () => {
    expect(orderStatus.SENT_TO_BANK.tone).not.toBe('success');
    expect(orderStatus.CONFIRMED.tone).toBe('success');
  });
});

describe('PaymentOrderListPage', () => {
  beforeEach(() => useAuth.setState({ me: null, status: 'anonymous' }));
  afterEach(() => vi.restoreAllMocks());

  it('does not let the maker of an order confirm it (four-eyes)', async () => {
    useAuth.setState({ me: me(100, [P.pay.planView, P.pay.planManage, P.pay.orderConfirm]), status: 'authenticated' });
    mockApi({ '/api/payment-orders': paged([order({})]) });
    mount(<PaymentOrderListPage />);
    expect((await screen.findAllByText('LC-2026-00007')).length).toBeGreaterThan(0);
    expect(screen.queryByRole('button', { name: 'Xác nhận chi' })).not.toBeInTheDocument();
  });

  it('requires a bank reference and an explicit statement check before confirming a payment', async () => {
    useAuth.setState({ me: me(200, [P.pay.planView, P.pay.orderConfirm]), status: 'authenticated' });
    mockApi({ '/api/payment-orders': paged([order({})]) });
    mount(<PaymentOrderListPage />);
    fireEvent.click((await screen.findAllByRole('button', { name: 'Xác nhận chi' }))[0]);
    fireEvent.click(await screen.findByRole('button', { name: 'Xác nhận đã chi' }));
    expect(await screen.findByText(/Nhập số tham chiếu giao dịch/)).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText(/Số tham chiếu ngân hàng/), { target: { value: 'FT26347' } });
    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận đã chi' }));
    expect(await screen.findByText(/đã đối chiếu chứng từ ngân hàng/)).toBeInTheDocument();
    expect(calls.some(c => c.url.includes('/confirm'))).toBe(false);
    fireEvent.click(screen.getByRole('checkbox', { name: /đã đối chiếu sao kê/ }));
    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận đã chi' }));
    await waitFor(() => expect(calls.some(c => c.url.includes('/api/payment-orders/7/confirm') && c.method === 'POST')).toBe(true));
  });

  it('offers no money actions without permissions', async () => {
    useAuth.setState({ me: me(300, [P.pay.planView]), status: 'authenticated' });
    mockApi({ '/api/payment-orders': paged([order({ status: 'CREATED' })]) });
    mount(<PaymentOrderListPage />);
    expect((await screen.findAllByText('LC-2026-00007')).length).toBeGreaterThan(0);
    expect(screen.queryByRole('button', { name: 'Xác nhận chi' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Đã gửi NH' })).not.toBeInTheDocument();
  });
});

describe('PaymentPlanDetailPage', () => {
  beforeEach(() => useAuth.setState({ me: null, status: 'anonymous' }));
  afterEach(() => vi.restoreAllMocks());
  const line: PlanLineDto = {
    id: 11, lineNo: 1, payableId: 5, payableNo: 'CNPT-0005', partnerId: 9, partnerName: 'Thầu phụ Móng', projectId: 1, projectCode: 'DA-001', contractNo: 'HD-01',
    description: 'Tạm ứng', openAmountSnapshot: 7_200_000, proposedAmount: 7_200_000, approvedAmount: 7_200_000, dueDate: '2026-12-20', priority: 'HIGH', sourceBankAccountId: 1,
    sourceBankCode: 'VCB-01', status: 'PROPOSED', orderId: null, orderNo: null, orderStatus: null, paidAmount: 0,
  };
  const plan = (o: Partial<PlanDetail>): PlanDetail => ({
    id: 3, planNo: 'KHTT-2026-W51', weekYear: 2026, weekNo: 51, weekStart: '2026-12-14', weekEnd: '2026-12-20', totalProposed: 7_200_000, totalApproved: 7_200_000, note: null,
    workflowInstanceId: 1, approvedAt: null, status: 'PENDING_APPROVAL', rowVersion: 'AA', createdAt: '2026-12-10T00:00:00Z', createdBy: 100, createdByName: 'Kế toán', currencyCode: 'VND',
    availableCash: 5_000_000, committedElsewhere: 0, lines: [line], ...o,
  });

  it('warns when the approved total exceeds available cash and hides approval edits from the plan author', async () => {
    useAuth.setState({ me: me(100, [P.pay.planView, P.pay.planApprove]), status: 'authenticated' });
    mockApi({ '/api/payment-plans/3': plan({}), '/api/workflow': null });
    mount(<PaymentPlanDetailPage />, '/payment-plans/:id', '/payment-plans/3');
    expect(await screen.findByText(/Tổng duyệt vượt tiền khả dụng/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Số duyệt' })).not.toBeInTheDocument();
  });

  it('lets another approver adjust the approved amount', async () => {
    useAuth.setState({ me: me(200, [P.pay.planView, P.pay.planApprove]), status: 'authenticated' });
    mockApi({ '/api/payment-plans/3': plan({ availableCash: 50_000_000 }), '/api/workflow': null });
    mount(<PaymentPlanDetailPage />, '/payment-plans/:id', '/payment-plans/3');
    expect(await screen.findByRole('button', { name: 'Số duyệt' })).toBeInTheDocument();
    expect(screen.queryByText(/Tổng duyệt vượt tiền khả dụng/)).not.toBeInTheDocument();
  });
});
