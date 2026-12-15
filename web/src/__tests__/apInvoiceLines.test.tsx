import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { useState, type ReactNode } from 'react';
import { InvoiceLinesCard, InvoiceLinesEditor } from '../pages/finance/ApInvoiceLines';
import { blankLine, buildLines, lineTotals, toDrafts, type LineDraft } from '../modules/finance/invoiceLines';
import { apInvoiceApi } from '../services/financeApi';
import type { ApInvoiceDetail, ApInvoiceLineDto } from '../types/finance';

const wrap = (ui: ReactNode) => render(
  <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);

afterEach(() => { vi.restoreAllMocks(); });

const line = (l: Partial<ApInvoiceLineDto> = {}): ApInvoiceLineDto => ({
  id: 11, lineNo: 1, description: 'Xi măng Nghi Sơn PCB40', uomText: 'tấn', quantity: 2, unitPrice: 1_800_000, vatRate: 10, amount: 3_600_000, vatAmount: 360_000,
  matches: [], matchedAmount: 0, ...l,
});
const invoice = (lines: ApInvoiceLineDto[]): ApInvoiceDetail => ({
  id: 7, invoiceSeries: 'C26TAA', invoiceNo: '123', invoiceDate: '2099-01-05', partnerId: 3, partnerName: 'NCC VLXD', projectId: 1, projectCode: 'DA01',
  projectName: 'Nhà xưởng', poId: 5, poNo: 'DMH-005', poSubtotal: 25_000_000, subtotalAmount: 3_300_000, vatAmount: 330_000, totalAmount: 3_630_000, dueDate: null,
  description: null, status: 'POSTED', rowVersion: 'AAAAAAAAB9E=', createdAt: '2099-01-05T00:00:00Z', payableId: 9, payableNo: 'CNPT-9', payablePaid: 0,
  payableStatus: 'OPEN', lines,
});

describe('invoice lines helpers', () => {
  it('sums lines with VAT rounded per line half away from zero, discount lines negative', () => {
    const ls: LineDraft[] = [
      { ...blankLine(), description: 'Thép', amount: '1.000.005', vatRate: '10' },
      { ...blankLine(), description: 'Chiết khấu', amount: '-300.005', vatRate: '10' },
    ];
    expect(lineTotals(ls)).toEqual({ amount: 700_000, vat: 100_001 - 30_001 });
    const built = buildLines(ls);
    expect(Array.isArray(built) && built.map(b => b.amount)).toEqual([1_000_005, -300_005]);
  });

  it('rejects incomplete lines and never sends matches for discount lines', () => {
    expect(buildLines([{ ...blankLine(), amount: '100' }])).toMatch(/Dòng 1: nhập tên/);
    expect(buildLines([{ ...blankLine(), description: 'X', amount: '0' }])).toMatch(/khác 0/);
    expect(buildLines([{ ...blankLine(), description: 'X', amount: '5', quantity: '0' }])).toMatch(/số lượng phải > 0/);
    const kept = buildLines([{ ...blankLine(), description: 'CK', amount: '-5', matches: [{ poLineId: 1, quantity: 1, amount: 1 }] }]);
    expect(Array.isArray(kept) && kept[0]!.matches).toEqual([]);
    // matches of saved lines survive an edit of the draft
    expect(toDrafts([line({ matches: [{ id: 1, poLineId: 51, poLineNo: 1, materialCode: 'XM', materialName: 'Xi măng', uomCode: 'BAO', quantity: 40, amount: 3_600_000 }] })])[0]!.matches)
      .toEqual([{ poLineId: 51, quantity: 40, amount: 3_600_000 }]);
  });
});

function EditorHost({ onUse }: { onUse: (a: number, v: number) => void }) {
  const [lines, setLines] = useState<LineDraft[]>([]);
  return <InvoiceLinesEditor lines={lines} setLines={setLines} subtotal={1_000_000} vat={100_000} onUseTotals={onUse} />;
}

describe('invoice lines editor', () => {
  it('computes the amount from quantity × price and offers the line totals when they differ from the header', async () => {
    const onUse = vi.fn();
    wrap(<EditorHost onUse={onUse} />);
    fireEvent.click(screen.getByRole('button', { name: 'Thêm dòng' }));
    fireEvent.change(screen.getByLabelText('Hàng hóa, dịch vụ dòng 1'), { target: { value: 'Xi măng PCB40' } });
    fireEvent.change(screen.getByLabelText('Số lượng'), { target: { value: '2,5' } });
    fireEvent.change(screen.getByLabelText('Đơn giá'), { target: { value: '1800000' } });
    expect(screen.getByLabelText('Thành tiền')).toHaveValue('4500000');
    expect(screen.getByRole('status')).toHaveTextContent('tiền hàng 4.500.000 · VAT 450.000 – khác tiền hàng / VAT của hóa đơn');
    fireEvent.click(screen.getByRole('button', { name: 'Lấy tổng các dòng' }));
    expect(onUse).toHaveBeenCalledWith(4_500_000, 450_000);
    fireEvent.click(screen.getByRole('button', { name: 'Xóa dòng 1' }));
    expect(screen.queryByRole('status')).not.toBeInTheDocument();
  });
});

describe('matching invoice lines to order lines', () => {
  it('shows header-only invoices plainly', () => {
    wrap(<InvoiceLinesCard invoice={invoice([])} canMatch />);
    expect(screen.getByText(/Hóa đơn chỉ ghi tổng tiền/)).toBeInTheDocument();
  });

  it('matches a line in the order unit with the remaining amount prefilled, and keeps discount lines out', async () => {
    vi.spyOn(apInvoiceApi, 'poLines').mockResolvedValue([
      { id: 51, lineNo: 1, materialCode: 'XM', materialName: 'Xi măng PCB40', uomCode: 'BAO', quantity: 100, unitPrice: 90_000, netReceived: 30, matchedElsewhere: 20, matchedAmountElsewhere: 1_800_000 },
    ]);
    const save = vi.spyOn(apInvoiceApi, 'matches').mockResolvedValue(invoice([]));
    wrap(<InvoiceLinesCard invoice={invoice([line(), line({ id: 12, lineNo: 2, description: 'Chiết khấu', uomText: null, quantity: null, unitPrice: null, amount: -300_000, vatAmount: -30_000 })])} canMatch />);
    expect(screen.getByText('Chiết khấu – không ghép')).toBeInTheDocument();
    expect(screen.getAllByRole('button', { name: /Ghép dòng/ })).toHaveLength(1);
    fireEvent.click(screen.getByRole('button', { name: 'Ghép dòng 1 với đơn hàng' }));
    const dialog = await screen.findByRole('dialog');
    expect(dialog).toHaveTextContent('đơn vị tính của dòng đơn hàng');
    await waitFor(() => expect(screen.getByRole('option', { name: /#1 Xi măng PCB40/ })).toBeInTheDocument());
    fireEvent.change(screen.getByLabelText('Dòng đơn hàng 1'), { target: { value: '51' } });
    expect(screen.getByLabelText('Số tiền')).toHaveValue('3600000');
    expect(screen.getByLabelText('Số lượng (BAO)')).toHaveValue(''); // tấn ≠ BAO: the user converts
    expect(dialog).toHaveTextContent('Còn ghép được 80');
    fireEvent.change(screen.getByLabelText('Số lượng (BAO)'), { target: { value: '90' } });
    expect(dialog).toHaveTextContent('Vượt số lượng đặt');
        fireEvent.change(screen.getByLabelText('Số lượng (BAO)'), { target: { value: '40' } });
    fireEvent.click(screen.getByRole('button', { name: 'Lưu' }));
    await waitFor(() => expect(save).toHaveBeenCalledWith(7, { rowVersion: 'AAAAAAAAB9E=', lines: [{ lineId: 11, matches: [{ poLineId: 51, quantity: 40, amount: 3_600_000 }] }] }));
  });
});
