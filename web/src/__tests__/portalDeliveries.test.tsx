import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { PortalOrderDetailPage } from '../pages/portal/PortalProcurementPages';
import { portalProcurementApi } from '../services/procurementApi';
import type { PortalDeliveryDto, PortalPoDetail } from '../types/procurement';

const order = (status = 'SENT') => ({
  id: 5, poNo: 'PO-005', companyName: 'Cty Xây dựng A', projectName: 'Nhà xưởng B', projectAddress: 'KCN C', orderDate: '2099-01-01', expectedDeliveryDate: '2099-01-10',
  subtotalAmount: 100, vatAmount: 10, totalAmount: 110, currencyCode: 'VND', paymentTerms: null, status, lines: [],
}) as unknown as PortalPoDetail;

const delivery = (d: Partial<PortalDeliveryDto> = {}): PortalDeliveryDto => ({
  id: 7, deliveryNo: 'GH-01', expectedDate: '2099-01-10', originalDate: '2099-01-10', actualDate: null, carrier: null, vehicleNo: null, note: 'Giao cổng số 2',
  status: 'SCHEDULED', delayReason: null, cancelReason: null, dispatchedAt: null, rowVersion: 'AAA=',
  lines: [{ poLineNo: 1, materialName: 'Xi măng PCB40', uomCode: 'BAO', plannedQuantity: 60, note: null }], ...d,
});

const show = (status = 'SENT', list = [delivery()]) => {
  vi.spyOn(portalProcurementApi, 'order').mockResolvedValue(order(status));
  vi.spyOn(portalProcurementApi, 'deliveries').mockResolvedValue(list);
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
    <MemoryRouter initialEntries={['/portal/orders/5']}><Routes><Route path="/portal/orders/:id" element={<PortalOrderDetailPage />} /></Routes></MemoryRouter>
  </QueryClientProvider>);
};

afterEach(() => { vi.restoreAllMocks(); });

describe('supplier portal deliveries', () => {
  it('lists the planned deliveries with what to ship and the buyer note', async () => {
    show();
    expect(await screen.findByText('GH-01')).toBeInTheDocument();
    expect(screen.getByText('Xi măng PCB40')).toBeInTheDocument();
    expect(screen.getByText(/Ghi chú bên mua: Giao cổng số 2/)).toBeInTheDocument();
  });

  it('confirming dispatch needs the vehicle plate before calling the server', async () => {
    show();
    const dispatch = vi.spyOn(portalProcurementApi, 'dispatch').mockResolvedValue(delivery({ status: 'IN_TRANSIT', vehicleNo: '29C-12345' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Xác nhận xuất hàng' }));
    const dlg = await screen.findByRole('dialog');
    fireEvent.click(within(dlg).getByRole('button', { name: 'Xác nhận' }));
    expect(await within(dlg).findByText('Nhập biển số xe để thủ kho đón hàng.')).toBeInTheDocument();
    expect(dispatch).not.toHaveBeenCalled();
    fireEvent.change(within(dlg).getByLabelText(/Biển số xe/), { target: { value: ' 29C-12345 ' } });
    fireEvent.click(within(dlg).getByRole('button', { name: 'Xác nhận' }));
    await waitFor(() => expect(dispatch).toHaveBeenCalledWith(7, { carrier: null, vehicleNo: '29C-12345', rowVersion: 'AAA=' }));
  });

  it('reporting a new date needs a reason', async () => {
    show();
    const reschedule = vi.spyOn(portalProcurementApi, 'reschedule').mockResolvedValue(delivery({ status: 'DELAYED' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Báo đổi ngày giao' }));
    const dlg = await screen.findByRole('dialog');
    fireEvent.change(within(dlg).getByLabelText(/Ngày giao mới/), { target: { value: '2099-01-15' } });
    fireEvent.click(within(dlg).getByRole('button', { name: 'Gửi bên mua' }));
    expect(await within(dlg).findByText('Nhập lý do.')).toBeInTheDocument();
    fireEvent.change(within(dlg).getByLabelText(/Lý do/), { target: { value: 'Nhà máy bảo trì' } });
    fireEvent.click(within(dlg).getByRole('button', { name: 'Gửi bên mua' }));
    await waitFor(() => expect(reschedule).toHaveBeenCalledWith(7, { expectedDate: '2099-01-15', reason: 'Nhà máy bảo trì', rowVersion: 'AAA=' }));
  });

  it('offers no action on deliveries already on the road', async () => {
    show('SENT', [delivery({ status: 'IN_TRANSIT', vehicleNo: '29C-1', dispatchedAt: '2099-01-09T01:00:00Z' })]);
    expect(await screen.findByText(/xe 29C-1/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Xác nhận xuất hàng' })).not.toBeInTheDocument();
  });

  it('offers no action when the order is closed', async () => {
    show('CLOSED');
    expect(await screen.findByText('GH-01')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Báo đổi ngày giao' })).not.toBeInTheDocument();
  });
});
