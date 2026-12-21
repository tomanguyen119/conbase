import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { DeliveriesTab } from '../modules/purchasing/DeliveriesTab';
import { PriceAppendixDialog, PriceAppendixView } from '../modules/contracts/PriceAppendix';
import { contractApi, deliveryApi } from '../services/procurementApi';
import { workflowApi } from '../services/api';
import { documentType, sourceLink } from '../utils/labels';
import type { ContractDetail, DeliveryDto, PoDetail, PriceAppendixDetail } from '../types/procurement';

const wrap = (ui: ReactNode) => render(
  <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);

afterEach(() => { vi.restoreAllMocks(); });

const po = {
  id: 5, poNo: 'PO-005', status: 'APPROVED', currencyCode: 'VND', expectedDeliveryDate: '2099-01-10', deliveryWarehouseId: 3,
  lines: [
    { id: 51, lineNo: 1, materialId: 11, materialCode: 'XM-40', materialName: 'Xi măng PCB40', uomCode: 'BAO', quantity: 100, receivedQuantity: 0 },
    { id: 52, lineNo: 2, materialId: 12, materialCode: 'CAT', materialName: 'Cát vàng', uomCode: 'M3', quantity: 20, receivedQuantity: 20 },
  ],
} as unknown as PoDetail;

const delivery = (d: Partial<DeliveryDto> = {}): DeliveryDto => ({
  id: 7, poId: 5, poNo: 'PO-005', deliveryNo: 'GH-01', expectedDate: '2099-01-12', originalDate: '2099-01-10', actualDate: null, carrier: 'An Phát', vehicleNo: '29C-12345',
  note: null, status: 'DELAYED', delayReason: 'Nhà máy chậm', cancelReason: null, dispatchedAt: null, dispatchedByName: null, stockDocumentId: null, stockDocNo: null,
  draftReceiptId: null, draftReceiptNo: null, isOverdue: false, rowVersion: 'AAA=', createdAt: '2099-01-01T00:00:00Z', createdByName: 'Mua hàng',
  lines: [{ id: 1, poLineId: 51, poLineNo: 1, materialId: 11, materialCode: 'XM-40', materialName: 'Xi măng PCB40', uomCode: 'BAO', orderedQuantity: 100, receivedQuantity: 0, plannedQuantity: 60, note: null }],
  ...d,
});

describe('labels', () => {
  it('names the appendix approval and links it to its contract', () => {
    expect(documentType.CONTRACT_APPENDIX).toBe('Phụ lục điều chỉnh giá');
    expect(sourceLink('CONTRACT_APPENDIX', 4)).toBe('/contract-appendices/4');
  });
});

describe('deliveries tab', () => {
  it('shows the first promised date and the delay reason, and offers receiving per delivery', async () => {
    vi.spyOn(deliveryApi, 'listByPo').mockResolvedValue([delivery()]);
    const onReceive = vi.fn();
    wrap(<DeliveriesTab po={po} canManage={false} canReceive onReceive={onReceive} />);
    expect(await screen.findByText('GH-01')).toBeInTheDocument();
    expect(screen.getByText('Giao chậm')).toBeInTheDocument();
    expect(screen.getByText(/hẹn ban đầu 10\/01\/2099/)).toBeInTheDocument();
    expect(screen.getByText(/Lý do đổi ngày: Nhà máy chậm/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Lập đợt giao' })).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Nhập kho đợt này' }));
    expect(onReceive).toHaveBeenCalledWith(7);
  });

  it('plans only what is left: lines received in full are not offered, the rest is prefilled with the free quantity', async () => {
    vi.spyOn(deliveryApi, 'listByPo').mockResolvedValue([delivery()]);
    const create = vi.spyOn(deliveryApi, 'create').mockResolvedValue(delivery({ id: 8, deliveryNo: 'GH-02' }));
    wrap(<DeliveriesTab po={po} canManage canReceive={false} onReceive={() => {}} />);
    fireEvent.click(await screen.findByRole('button', { name: 'Lập đợt giao' }));
    const dlg = await screen.findByRole('dialog');
    expect(within(dlg).queryByText(/Cát vàng/)).not.toBeInTheDocument();
    expect(within(dlg).getByText(/Còn có thể xếp: 40 BAO/)).toBeInTheDocument();
    const qty = within(dlg).getByLabelText('Số lượng giao (BAO)') as HTMLInputElement;
    expect(qty.value).toBe('40');
    fireEvent.change(qty, { target: { value: '50' } });
    fireEvent.click(within(dlg).getByRole('button', { name: 'Lập đợt giao' }));
    expect(await within(dlg).findByText('Tối đa 40')).toBeInTheDocument();
    expect(create).not.toHaveBeenCalled();
    fireEvent.change(qty, { target: { value: '40' } });
    fireEvent.click(within(dlg).getByRole('button', { name: 'Lập đợt giao' }));
    await waitFor(() => expect(create).toHaveBeenCalled());
    expect(create.mock.calls[0]![1].lines).toEqual([{ poLineId: 51, plannedQuantity: 40, note: null }]);
  });

  it('moving a delivery needs a reason', async () => {
    vi.spyOn(deliveryApi, 'listByPo').mockResolvedValue([delivery({ status: 'SCHEDULED', expectedDate: '2099-01-10', delayReason: null })]);
    const move = vi.spyOn(deliveryApi, 'reschedule').mockResolvedValue(delivery());
    wrap(<DeliveriesTab po={po} canManage canReceive={false} onReceive={() => {}} />);
    fireEvent.click(await screen.findByRole('button', { name: 'Đổi ngày' }));
    const dlg = await screen.findByRole('dialog');
    fireEvent.change(within(dlg).getByLabelText(/Ngày giao mới/), { target: { value: '2099-01-15' } });
    expect(within(dlg).getByText(/giao chậm so với hẹn ban đầu/)).toBeInTheDocument();
    fireEvent.click(within(dlg).getByRole('button', { name: 'Đổi ngày' }));
    expect(await within(dlg).findByText('Nhập lý do.')).toBeInTheDocument();
    fireEvent.change(within(dlg).getByLabelText(/Lý do/), { target: { value: 'Mưa lớn' } });
    fireEvent.click(within(dlg).getByRole('button', { name: 'Đổi ngày' }));
    await waitFor(() => expect(move).toHaveBeenCalledWith(7, { expectedDate: '2099-01-15', reason: 'Mưa lớn', rowVersion: 'AAA=' }));
  });

  it('BAD-021: the site confirms an open delivery as delivered straight to site, and the confirmed delivery shows it', async () => {
    const list = vi.spyOn(deliveryApi, 'listByPo').mockResolvedValue([delivery()]);
    const confirm = vi.spyOn(deliveryApi, 'confirmDirect').mockResolvedValue(delivery({ status: 'DELIVERED', directToSite: true }));
    wrap(<DeliveriesTab po={po} canManage={false} canReceive onReceive={() => {}} />);
    fireEvent.click(await screen.findByRole('button', { name: 'Xác nhận giao thẳng' }));
    const dlg = await screen.findByRole('dialog');
    expect(within(dlg).getByText(/chi phí thực hiện được ghi theo đơn giá đơn hàng/)).toBeInTheDocument();
    list.mockResolvedValue([delivery({ status: 'DELIVERED', actualDate: '2099-01-12', directToSite: true, confirmedAt: '2099-01-12T03:00:00Z', confirmedByName: 'Chỉ huy trưởng',
      lines: [{ ...delivery().lines[0]!, directQuantity: 60 }] })]);
    fireEvent.click(within(dlg).getByRole('button', { name: 'Xác nhận đã nhận tại công trường' }));
    await waitFor(() => expect(confirm).toHaveBeenCalledWith(5, { deliveryId: 7 }));
    expect(await screen.findByText('Giao thẳng công trường')).toBeInTheDocument();
    expect(screen.getByText(/Chỉ huy trưởng/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Xác nhận giao thẳng' })).not.toBeInTheDocument();
  });
});

const contract = {
  id: 3, contractNo: 'HĐNT-01', currencyCode: 'VND', vatRate: 8, expiryDate: '2099-12-31', frameworkCeiling: 100_000_000, isFramework: true, status: 'ACTIVE',
  priceItems: [{ id: 1, lineNo: 1, materialId: 11, materialCode: 'XM-40', materialName: 'Xi măng PCB40', uomCode: 'BAO', unitPrice: 85_000, vatRate: 8, maxQuantity: 300, orderedQuantity: 0, note: null }],
} as unknown as ContractDetail;

const appendix = (a: Partial<PriceAppendixDetail> = {}): PriceAppendixDetail => ({
  id: 4, contractId: 3, contractNo: 'HĐNT-01', contractName: 'HĐ', projectId: 1, projectCode: 'P1', partnerId: 9, partnerName: 'NCC', currencyCode: 'VND', appendixNo: 'PL-01',
  signedDate: '2099-01-01', effectiveDate: '2099-01-05', newExpiryDate: null, newCeiling: 150_000_000, contractExpiryDate: '2099-12-31', contractCeiling: 100_000_000,
  description: 'Điều chỉnh giá', status: 'DRAFT', workflowInstanceId: null, approvedAt: null, cancelReason: null, rowVersion: 'AAA=', createdAt: '', createdBy: 1, createdByName: 'A',
  items: [{ id: 1, lineNo: 1, materialId: 11, materialCode: 'XM-40', materialName: 'Xi măng PCB40', uomCode: 'BAO', oldUnitPrice: 85_000, oldVatRate: 8, unitPrice: 90_000, vatRate: 8, maxQuantity: 400, orderedQuantity: 0, note: null }],
  ...a,
});

describe('price appendix', () => {
  it('shows old → new price with the change, and drafts can be submitted', async () => {
    const submit = vi.spyOn(contractApi, 'submitPriceAppendix').mockResolvedValue(appendix({ status: 'PENDING_APPROVAL', workflowInstanceId: 9 }));
    vi.spyOn(workflowApi, 'forDocument').mockResolvedValue(null as never);
    const onChanged = vi.fn();
    wrap(<PriceAppendixView a={appendix()} contract={contract} canManage onChanged={onChanged} />);
    const row = screen.getByRole('row', { name: /XM-40/ });
    expect(within(row).getByText(/\+5\.000/)).toBeInTheDocument();
    expect(screen.getByText(/150\.000\.000/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Trình duyệt' }));
    fireEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Trình duyệt' }));
    await waitFor(() => expect(submit).toHaveBeenCalledWith(4));
    expect(onChanged).toHaveBeenCalled();
  });

  it('refuses an empty appendix before calling the server', async () => {
    const create = vi.spyOn(contractApi, 'createPriceAppendix');
    wrap(<PriceAppendixDialog contract={contract} open onClose={() => {}} onSaved={() => {}} />);
    fireEvent.click(screen.getByRole('button', { name: 'Lưu nháp' }));
    expect(await screen.findByText(/ít nhất một đơn giá, thời hạn hoặc hạn mức/)).toBeInTheDocument();
    expect(create).not.toHaveBeenCalled();
  });
});
