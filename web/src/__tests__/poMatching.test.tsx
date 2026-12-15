import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import PoMatchingPage, { PoMatchingDetailPage } from '../pages/purchasing/PoMatchingPages';
import { poMatchApi } from '../services/procurementApi';
import type { PoMatchDetail, PoMatchListItem } from '../types/procurement';

const row = (r: Partial<PoMatchListItem> = {}): PoMatchListItem => ({
  poId: 5, poNo: 'DMH-005', poStatus: 'PARTIALLY_RECEIVED', orderDate: '2099-01-01', projectId: 1, projectCode: 'DA01', projectName: 'Nhà xưởng', partnerId: 9,
  partnerName: 'NCC Cát', currencyCode: 'VND', orderedSubtotal: 100_000, receivedSubtotal: 60_000, discountValue: 0, invoicedSubtotal: 0, settledSubtotal: 60_000,
  difference: -60_000, matchStatus: 'UNINVOICED', lastReceiptDate: '2099-01-05', lastInvoiceDate: null, openDiscrepancies: 1, ...r,
});

const wrap = (ui: ReactNode, path = '/po-matching', route = '/po-matching') => render(
  <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
    <MemoryRouter initialEntries={[path]}><Routes><Route path={route} element={ui} /></Routes></MemoryRouter>
  </QueryClientProvider>);

afterEach(() => { vi.restoreAllMocks(); });

describe('three-way match', () => {
  it('shows the summary tiles, the signed gap and open discrepancies, and filters from the tiles', async () => {
    const list = vi.spyOn(poMatchApi, 'list').mockResolvedValue({
      summary: { total: 3, overInvoiced: 1, overInvoicedValue: 30_000, uninvoiced: 1, uninvoicedValue: 60_000, waitingGoods: 0, matched: 1 },
      page: { items: [row(), row({ poId: 6, poNo: 'DMH-006', matchStatus: 'OVER_INVOICED', difference: 30_000, invoicedSubtotal: 30_000, settledSubtotal: 0, openDiscrepancies: 0 })], page: 1, pageSize: 20, total: 2 },
    });
    wrap(<PoMatchingPage />, '/po-matching?status=UNINVOICED');
    expect((await screen.findAllByText('DMH-005')).length).toBeGreaterThan(0);
    expect(list).toHaveBeenCalledWith(expect.objectContaining({ status: 'UNINVOICED' }));
    expect(screen.getByText(/chưa có hóa đơn 60\.000/)).toBeInTheDocument();
    expect(screen.getByText(/vượt 30\.000/)).toBeInTheDocument();
    expect(screen.getAllByText(/−60\.000/).length).toBeGreaterThan(0);
    expect(screen.getAllByText(/\+30\.000/).length).toBeGreaterThan(0);
    expect(screen.getByText('1 biên bản sai lệch chưa xử lý')).toBeInTheDocument();
    // the active tile clears the filter, the others set it
    expect(screen.getByRole('link', { name: /Hàng về chưa đủ hóa đơn/ })).toHaveAttribute('href', '/po-matching');
    expect(screen.getByRole('link', { name: /Hóa đơn vượt hàng nhận/ })).toHaveAttribute('href', '/po-matching?status=OVER_INVOICED');
  });

  it('details quantities per line and links receipts, invoices and discrepancies', async () => {
    const d: PoMatchDetail = {
      head: row(),
      lines: [{ lineNo: 1, materialCode: 'CAT', materialName: 'Cát vàng', uomCode: 'M3', quantity: 100, receivedQuantity: 70, returnedQuantity: 10, unitPrice: 1_000, orderedAmount: 100_000, netQuantity: 60, receivedAmount: 60_000, remainingQuantity: 40 }],
      stockDocuments: [{ id: 3, docNo: 'PN-03', docType: 'RECEIPT', docDate: '2099-01-05', status: 'POSTED', value: 70_000 }, { id: 4, docNo: 'PX-04', docType: 'RETURN_TO_SUPPLIER', docDate: '2099-01-06', status: 'POSTED', value: -10_000 }],
      invoices: [],
      discrepancies: [{ id: 8, discrepancyNo: 'BBSL-08', recordDate: '2099-01-05', status: 'CONFIRMED', discountAmount: 0 }],
    };
    vi.spyOn(poMatchApi, 'get').mockResolvedValue(d);
    wrap(<PoMatchingDetailPage />, '/po-matching/5', '/po-matching/:id');
    expect(await screen.findByRole('heading', { name: 'Đối chiếu đơn DMH-005' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'PN-03' })).toHaveAttribute('href', '/stock-documents/3');
    expect(screen.getByRole('link', { name: 'BBSL-08' })).toHaveAttribute('href', '/receipt-discrepancies/8');
    expect(screen.getByText('Nhà cung cấp chưa xuất hóa đơn cho đơn này.')).toBeInTheDocument();
    expect(screen.getByText('nhà cung cấp chưa xuất đủ hóa đơn')).toBeInTheDocument();
    const cells = screen.getByRole('table', { name: /theo dòng hàng/ });
    expect(cells).toHaveTextContent('Cát vàng');
    expect(cells).toHaveTextContent('40');
  });
});
