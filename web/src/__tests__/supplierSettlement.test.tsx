import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { ReceiptDiscrepancyDetailPage, ReceiptDiscrepancyFormPage } from '../pages/inventory/ReceiptDiscrepancyPages';
import { PoPaymentsTab, SupplierPaymentFormPage } from '../pages/purchasing/SupplierPaymentPages';
import { navGroups, routeTitles } from '../layouts/navigation';
import { discrepancyApi } from '../services/operationsApi';
import { supplierPayApi } from '../services/procurementApi';
import { HttpError } from '../services/http';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { DiscrepancyDetail, DiscrepancyPoInfo } from '../types/operations';
import type { PoPaymentPosition } from '../types/procurement';
import { discrepancyResolutionsFor } from '../utils/labels';

const me = (permissions: string[]): Me => ({
  userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false,
  mustChangePassword: false, companies: [], permissions,
});
const wrap = (ui: ReactNode, path = '/', route = '*') => render(
  <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
    <MemoryRouter initialEntries={[path]}><Routes><Route path={route} element={ui} /></Routes></MemoryRouter>
  </QueryClientProvider>);
const paged = <T,>(items: T[]) => ({ items, total: items.length, page: 1, pageSize: 20 });

const poInfo: DiscrepancyPoInfo = {
  poId: 5, poNo: 'PO-005', projectId: 1, projectName: 'Dự án A', partnerId: 9, partnerName: 'NCC Thép', status: 'PARTIALLY_RECEIVED', deliveryWarehouseId: 3,
  lines: [
    { poLineId: 51, lineNo: 1, materialId: 11, materialCode: 'THEP-10', materialName: 'Thép D10', uomCode: 'KG', quantity: 1000, receivedQuantity: 900, returnedQuantity: 0, unitPrice: 20000 },
    { poLineId: 52, lineNo: 2, materialId: 12, materialCode: 'XM-40', materialName: 'Xi măng PCB40', uomCode: 'BAO', quantity: 200, receivedQuantity: 200, returnedQuantity: 0, unitPrice: 100000 },
  ],
};
const position = (p: Partial<PoPaymentPosition> = {}): PoPaymentPosition => ({
  poId: 5, poNo: 'PO-005', poStatus: 'RECEIVED', projectId: 1, partnerId: 9, partnerName: 'NCC Thép', contractId: null, contractNo: null,
  orderedSubtotal: 40_000_000, orderedTotal: 44_000_000, receivedSubtotal: 38_000_000, discountValue: 1_000_000, invoicedSubtotal: 30_000_000, invoicedTotal: 33_000_000,
  advanceRequested: 10_000_000, advancePaid: 10_000_000, advanceUnpaid: 0, advanceRecovered: 0, advanceRecoveryPending: 0, invoicePaid: 0, invoiceOpen: 33_000_000,
  settled: false, openDiscrepancies: 0, liveRequests: 0, advanceOutstanding: 10_000_000, settledSubtotal: 37_000_000,
  openPayables: [
    { payableId: 71, payableNo: 'AP-071', invoiceNo: 'HD-001', dueDate: '2027-01-20', amount: 22_000_000, paidAmount: 0, scheduledAmount: 0, unscheduled: 22_000_000, inRequestNo: null },
    { payableId: 72, payableNo: 'AP-072', invoiceNo: 'HD-002', dueDate: '2027-01-25', amount: 11_000_000, paidAmount: 0, scheduledAmount: 0, unscheduled: 11_000_000, inRequestNo: 'DNTT-0001' },
  ],
  settlementBlockers: ['Hóa đơn (30.000.000) chưa khớp giá trị nhận sau giảm giá (37.000.000).'], ...p,
});

afterEach(() => { vi.restoreAllMocks(); useAuth.setState({ me: null }); });

describe('menu', () => {
  it('lists supplier payments under Mua hàng and discrepancies under Kho công trình, ≤ 10 items per group', () => {
    expect(navGroups.find(g => g.key === 'supply')!.items.map(i => i.to)).toContain('/supplier-payments');
    expect(navGroups.find(g => g.key === 'stock')!.items.map(i => i.to)).toContain('/receipt-discrepancies');
    for (const g of navGroups) expect(g.items.length).toBeLessThanOrEqual(10);
    expect(routeTitles['receipt-discrepancies']).toBeTruthy();
    expect(routeTitles['supplier-payments']).toBeTruthy();
  });
  it('offers only resolutions that make sense for the issue', () => {
    expect(discrepancyResolutionsFor('SHORT')).toEqual(['RETURN', 'REDELIVER']);
    expect(discrepancyResolutionsFor('OVER')).toEqual(['RETURN', 'ACCEPT']);
    expect(discrepancyResolutionsFor('DEFECT')).toContain('DISCOUNT');
  });
});

describe('receipt discrepancy form', () => {
  it('sends only the ticked lines; a SHORT line sends accepted = actual', async () => {
    useAuth.setState({ me: me([P.inv.stockPost, P.inv.stockView]) });
    vi.spyOn(discrepancyApi, 'po').mockResolvedValue(poInfo);
    const create = vi.spyOn(discrepancyApi, 'create').mockResolvedValue({ id: 8, discrepancyNo: 'BBSL-0001' } as DiscrepancyDetail);
    wrap(<ReceiptDiscrepancyFormPage />, '/receipt-discrepancies/new?poId=5&stockDocumentId=44');
    fireEvent.click(await screen.findByRole('checkbox', { name: 'Chọn Thép D10' }));
    fireEvent.change(screen.getByLabelText('Theo phiếu giao'), { target: { value: '1000' } });
    fireEvent.change(screen.getByLabelText('Thực nhận'), { target: { value: '900' } });
    expect(screen.getByText(/Sai lệch: 100/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Lưu nháp' }));
    await waitFor(() => expect(create).toHaveBeenCalled());
    const body = create.mock.calls[0]![0];
    expect(body.poId).toBe(5);
    expect(body.stockDocumentId).toBe(44);
    expect(body.lines).toEqual([{ poLineId: 51, issueType: 'SHORT', deliveredQuantity: 1000, actualQuantity: 900, acceptedQuantity: 900, note: null }]);
  });
  it('maps server line errors back to the row', async () => {
    useAuth.setState({ me: me([P.inv.stockPost]) });
    vi.spyOn(discrepancyApi, 'po').mockResolvedValue(poInfo);
    vi.spyOn(discrepancyApi, 'create').mockRejectedValue(new HttpError(400, { code: 'VALIDATION', message: 'Dữ liệu không hợp lệ', details: { 'lines[0].ActualQuantity': ['Thực nhận phải nhỏ hơn số theo phiếu giao.'] } }));
    wrap(<ReceiptDiscrepancyFormPage />, '/receipt-discrepancies/new?poId=5');
    fireEvent.click(await screen.findByRole('checkbox', { name: 'Chọn Xi măng PCB40' }));
    fireEvent.click(screen.getByRole('button', { name: 'Lưu nháp' }));
    expect(await screen.findByText('Thực nhận phải nhỏ hơn số theo phiếu giao.')).toBeInTheDocument();
  });
});

describe('receipt discrepancy detail', () => {
  const doc = (status: string): DiscrepancyDetail => ({
    id: 8, discrepancyNo: 'BBSL-0001', poId: 5, poNo: 'PO-005', stockDocumentId: null, stockDocNo: null, projectId: 1, projectCode: 'DA-A', projectName: 'Dự án A',
    partnerId: 9, partnerName: 'NCC Thép', warehouseId: 3, warehouseName: 'Kho A', recordDate: '2027-01-05', deliveryNoteNo: null, supplierRepName: null, note: null, status,
    confirmedAt: null, confirmedByName: null, resolvedAt: null, resolvedByName: null, resolutionNote: null, cancelReason: null, rowVersion: 'AA==', createdAt: '2027-01-05', createdBy: 1, createdByName: 'Thủ kho',
    lines: [{ id: 81, lineNo: 1, poLineId: 52, materialId: 12, materialCode: 'XM-40', materialName: 'Xi măng PCB40', uomCode: 'BAO', issueType: 'DEFECT', orderedQuantity: 200,
      deliveredQuantity: 200, actualQuantity: 200, acceptedQuantity: 180, issueQuantity: 20, unitPrice: 100000, resolution: null, discountAmount: 0, note: null }],
  });
  it('lets purchasing resolve a confirmed record with a discount capped at issue × price', async () => {
    useAuth.setState({ me: me([P.pur.orderManage, P.pur.orderView]) });
    vi.spyOn(discrepancyApi, 'get').mockResolvedValue(doc('CONFIRMED'));
    const resolve = vi.spyOn(discrepancyApi, 'resolve').mockResolvedValue(doc('RESOLVED'));
    wrap(<ReceiptDiscrepancyDetailPage />, '/receipt-discrepancies/8', '/receipt-discrepancies/:id');
    expect(screen.queryByRole('button', { name: 'Xác nhận' })).not.toBeInTheDocument();
    fireEvent.click(await screen.findByRole('button', { name: 'Chốt xử lý' }));
    fireEvent.change(screen.getByLabelText('Cách xử lý'), { target: { value: 'DISCOUNT' } });
    expect(screen.getByText(/Tối đa 2\.000\.000/)).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText(/Số tiền giảm/), { target: { value: '1000000' } });
    fireEvent.click(screen.getAllByRole('button', { name: 'Chốt xử lý' }).at(-1)!);
    await waitFor(() => expect(resolve).toHaveBeenCalledWith(8, { note: null, lines: [{ lineId: 81, resolution: 'DISCOUNT', discountAmount: 1000000 }] }));
  });
});

describe('supplier payment request', () => {
  it('PAYMENT form: only free invoices are selectable; recovery is sent', async () => {
    useAuth.setState({ me: me([P.pur.orderManage, P.pur.orderView]) });
    vi.spyOn(supplierPayApi, 'position').mockResolvedValue(position());
    const create = vi.spyOn(supplierPayApi, 'create').mockResolvedValue({ id: 3, requestNo: 'DNTT-0002' } as never);
    wrap(<SupplierPaymentFormPage />, '/supplier-payments/new?poId=5&type=PAYMENT');
    const inv1 = await screen.findByRole('checkbox', { name: 'Chọn hóa đơn HD-001' });
    expect(screen.getByRole('checkbox', { name: 'Chọn hóa đơn HD-002' })).toBeDisabled();
    fireEvent.click(inv1);
    fireEvent.change(screen.getByLabelText(/Thu hồi tạm ứng/), { target: { value: '6000000' } });
    fireEvent.click(screen.getByRole('button', { name: 'Lưu nháp' }));
    await waitFor(() => expect(create).toHaveBeenCalled());
    expect(create.mock.calls[0]![0]).toMatchObject({ requestType: 'PAYMENT', poId: 5, payableIds: [71], advanceRecovery: 6000000, amount: null });
  });
  it('SETTLEMENT form shows blockers and cannot be saved', async () => {
    useAuth.setState({ me: me([P.pur.orderManage]) });
    vi.spyOn(supplierPayApi, 'position').mockResolvedValue(position());
    wrap(<SupplierPaymentFormPage />, '/supplier-payments/new?poId=5&type=SETTLEMENT');
    expect(await screen.findByText(/chưa khớp giá trị nhận/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Lưu nháp' })).toBeDisabled();
  });
  it('PO tab: view-only users see the position but no request buttons', async () => {
    useAuth.setState({ me: me([P.pur.orderView]) });
    vi.spyOn(supplierPayApi, 'position').mockResolvedValue(position({ settlementBlockers: [] }));
    vi.spyOn(supplierPayApi, 'list').mockResolvedValue(paged([]));
    wrap(<PoPaymentsTab poId={5} />);
    expect(await screen.findByText('Tình hình thanh toán đơn hàng')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Đề nghị quyết toán' })).not.toBeInTheDocument();
  });
  it('W2-03: SETTLEMENT form shows the settlement warnings and the goods delivered straight to site, and can still be saved', async () => {
    useAuth.setState({ me: me([P.pur.orderManage]) });
    vi.spyOn(supplierPayApi, 'position').mockResolvedValue(position({
      settlementBlockers: [], directSubtotal: 30_000_000,
      settlementWarnings: ['Chênh lệch giá -1,000,000 sẽ ghi toàn bộ vào chi phí dự án khi quyết toán, trong khi hàng của đơn ước còn tồn kho 6,000,000.'],
    }));
    wrap(<SupplierPaymentFormPage />, '/supplier-payments/new?poId=5&type=SETTLEMENT');
    expect(await screen.findByText(/ước còn tồn kho/)).toBeInTheDocument();
    expect(screen.getByText('Lưu ý khi quyết toán:')).toBeInTheDocument();
    expect(screen.getByText(/giao thẳng công trình/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Lưu nháp' })).not.toBeDisabled();
  });
});
