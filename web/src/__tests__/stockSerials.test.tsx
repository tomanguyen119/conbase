import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { SerialsTab } from '../pages/inventory/SerialsTab';
import { splitSerials } from '../pages/inventory/stockLines';
import { inventoryApi } from '../services/operationsApi';
import type { SerialItem } from '../types/operations';

const mount = (ui: ReactNode) => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);
};
const unit = (o: Partial<SerialItem>): SerialItem => ({
  id: 1, materialId: 3, materialCode: 'MB01', materialName: 'Máy bơm chìm', serialNo: 'P-001', status: 'IN_STOCK', warehouseId: 5, warehouseCode: 'KHO01',
  projectId: null, projectCode: null, lastDocumentId: 10, lastDocNo: 'NK-0001', createdAt: '2026-12-01T00:00:00Z', ...o,
});

afterEach(() => vi.restoreAllMocks());

describe('Serial-numbered units', () => {
  it('splits the serial box by line, comma or semicolon', () => {
    expect(splitSerials(' A1\nA2, A3;A4 \n\n')).toEqual(['A1', 'A2', 'A3', 'A4']);
    expect(splitSerials(undefined)).toEqual([]);
  });

  it('lists units with their place and shows a unit history', async () => {
    const list = vi.spyOn(inventoryApi, 'serials').mockResolvedValue({ items: [unit({}), unit({ id: 2, serialNo: 'P-002', status: 'ISSUED', warehouseId: null, warehouseCode: null, projectId: 4, projectCode: 'DA01' })], page: 1, pageSize: 20, total: 2 });
    vi.spyOn(inventoryApi, 'serialHistory').mockResolvedValue([
      { documentId: 10, docNo: 'NK-0001', docType: 'RECEIPT', docDate: '2026-12-01', status: 'POSTED', warehouseCode: 'KHO01', projectCode: null },
      { documentId: 11, docNo: 'XK-0001', docType: 'ISSUE', docDate: '2026-12-02', status: 'POSTED', warehouseCode: 'KHO01', projectCode: 'DA01' },
    ]);
    mount(<SerialsTab warehouseId={5} />);
    expect((await screen.findAllByText('P-001')).length).toBeGreaterThan(0);
    expect(list).toHaveBeenCalledWith(expect.objectContaining({ warehouseId: 5 }));
    expect(screen.getAllByText('Đã xuất cho dự án').length).toBeGreaterThan(0);
    expect(screen.getAllByText('Dự án DA01').length).toBeGreaterThan(0);

    fireEvent.change(screen.getByLabelText('Lọc trạng thái serial'), { target: { value: 'ISSUED' } });
    expect(list).toHaveBeenLastCalledWith(expect.objectContaining({ status: 'ISSUED', page: 1 }));

    fireEvent.click(screen.getAllByText('P-001')[0]);
    const dlg = await screen.findByRole('dialog');
    expect(await within(dlg).findByRole('link', { name: 'XK-0001' })).toHaveAttribute('href', '/stock-documents/11');
    expect(within(dlg).getByText(/Xuất cho công trình/)).toBeInTheDocument();
  });
});
