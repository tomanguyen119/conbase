import { describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { availableQty, failedLines, qcHold, qcLineNote, quarantineLines, supplierReturnLines } from '../pages/inventory/qcActions';
import { projectOpenItems } from '../modules/projects/openItems';
import { ProjectStatusDialog } from '../modules/projects/ProjectStatusDialog';
import { budgetSourceWarning, estimateErrorMessage, newerApprovedVersion } from '../modules/estimates/estimateVersions';
import { HttpError } from '../services/http';
import type { StockDocDetail, StockLineDto } from '../types/operations';

const line = (o: Partial<StockLineDto>): StockLineDto => ({
  id: 1, lineNo: 1, materialId: 7, materialCode: 'THEP10', materialName: 'Thép D10', uomCode: 'KG', quantity: 1000, unitCost: 15_000, amount: 15_000_000,
  lotId: 3, lotNo: 'L01', lotExpiryDate: null, poLineId: 11, boqItemId: null, boqItemNo: null, costCodeId: 5, costCode: 'VL', qcStatus: 'PASSED', note: null, ...o,
});
const doc = (lines: StockLineDto[], o: Partial<StockDocDetail> = {}) => ({ docType: 'RECEIPT', status: 'POSTED', poId: 9, lines, ...o });

describe('Q3 – stock held by a failed inspection', () => {
  it('available = quantity − QC hold (hold missing = 0)', () => {
    expect(availableQty({ quantity: 80, qcHoldQuantity: 50 })).toBe(30);
    expect(availableQty({ quantity: 80 })).toBe(80);
    expect(qcHold({})).toBe(0);
    expect(availableQty({ quantity: 5, qcHoldQuantity: 5 })).toBe(0);
  });

  it('shows the condition of a CONDITIONAL line and the reason of a FAILED one', () => {
    expect(qcLineNote(line({ qcStatus: 'CONDITIONAL', qcFindings: 'Chỉ dùng cho kết cấu phụ' }))).toBe('Điều kiện sử dụng: Chỉ dùng cho kết cấu phụ');
    expect(qcLineNote(line({ qcStatus: 'FAILED', qcFindings: 'Sai mác' }))).toContain('Lý do: Sai mác');
    expect(qcLineNote(line({ qcStatus: 'FAILED' }))).toContain('chỉ chuyển kho cách ly hoặc trả nhà cung cấp');
    expect(qcLineNote(line({ qcStatus: 'PASSED' }))).toBeNull();
  });

  it('prepares the quarantine transfer and the supplier return of the failed lines only', () => {
    const d = doc([line({}), line({ id: 2, lineNo: 2, qcStatus: 'FAILED', quantity: 500, entryUomCode: 'TAN', entryQuantity: 0.5 })]);
    expect(failedLines(d).map(l => l.id)).toEqual([2]);
    expect(failedLines({ ...d, status: 'DRAFT' })).toEqual([]);
    const q = quarantineLines(d);
    expect(q).toHaveLength(1);
    expect(q[0]).toMatchObject({ materialId: 7, quantity: '500', uom: 'KG', lotId: '3', poLineId: null });
    const r = supplierReturnLines(d);
    expect(r[0]).toMatchObject({ materialId: 7, quantity: '0.5', uom: 'TAN', lotId: '3', poLineId: 11 });
    // a receipt not made from an order cannot be returned from here
    expect(supplierReturnLines({ ...d, poId: null })).toEqual([]);
  });
});

const openItemsError = () => new HttpError(422, {
  code: 'PROJECT_HAS_OPEN_ITEMS', message: 'Không thể chuyển dự án sang Hoàn thành: còn 1 biên bản nghiệm thu chưa duyệt, 1 NCR chưa đóng.',
  details: { acceptances: ['12|NT-0001|PENDING_APPROVAL'], ncrs: ['4|NCR-0002|OPEN'] },
});

describe('Q1 – PROJECT_HAS_OPEN_ITEMS', () => {
  it('reads the open documents from the error details', () => {
    const g = projectOpenItems(openItemsError(), 5)!;
    expect(g.map(x => x.kind)).toEqual(['acceptances', 'ncrs']);
    expect(g[0].items[0]).toEqual({ id: 12, docNo: 'NT-0001', status: 'PENDING_APPROVAL', statusLabel: 'Chờ duyệt', href: '/acceptances/12' });
    expect(g[1].items[0].href).toBe('/projects/5?tab=quality');
    expect(projectOpenItems(new HttpError(422, { code: 'INVALID_TRANSITION', message: 'x' }), 5)).toBeNull();
    expect(projectOpenItems(new Error('x'), 5)).toBeNull();
  });

  it('lists them with links in the status dialog', async () => {
    const onConfirm = vi.fn().mockRejectedValue(openItemsError());
    render(<MemoryRouter><ProjectStatusDialog open projectId={5} title="Chuyển sang “Hoàn thành”" message="m" requireReason={false} onClose={() => {}} onConfirm={onConfirm} /></MemoryRouter>);
    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận' }));
    expect(await screen.findByRole('link', { name: 'NT-0001' })).toHaveAttribute('href', '/acceptances/12');
    expect(screen.getByRole('link', { name: 'NCR-0002' })).toHaveAttribute('href', '/projects/5?tab=quality');
    expect(screen.getByText('Biên bản nghiệm thu chưa duyệt (1)')).toBeInTheDocument();
    expect(screen.getByRole('alert')).toHaveTextContent('còn 1 biên bản nghiệm thu');
    expect(screen.queryByRole('button', { name: 'Xác nhận' })).toBeNull();
  });
});

describe('M-14 – estimate versions', () => {
  const est = (id: number, versionNo: number, status: string, estimateType = 'BUDGET') => ({ id, versionNo, status, estimateType });
  it('flags a draft older than an approved version of the same type', () => {
    const all = [est(1, 1, 'DRAFT'), est(2, 2, 'APPROVED'), est(3, 3, 'DRAFT'), est(4, 1, 'DRAFT', 'TENDER')];
    expect(newerApprovedVersion(all[0], all)).toBe(2);
    expect(newerApprovedVersion(all[2], all)).toBeNull();
    expect(newerApprovedVersion(all[3], all)).toBeNull();
    expect(newerApprovedVersion(est(5, 1, 'SUPERSEDED'), all)).toBeNull();
  });

  it('explains ESTIMATE_VERSION_OUTDATED', () => {
    const e = new HttpError(422, { code: 'ESTIMATE_VERSION_OUTDATED', message: 'Đã có dự toán phiên bản 2 mới hơn được duyệt – phiên bản 1 không thể duyệt nữa.' });
    expect(estimateErrorMessage(e)).toMatch(/^Phiên bản dự toán đã cũ: Đã có dự toán phiên bản 2/);
    expect(estimateErrorMessage(new HttpError(422, { code: 'X', message: 'khác' }))).toBe('khác');
  });

  it('warns on a budget whose source estimate was superseded', () => {
    expect(budgetSourceWarning({ estimateNo: 'DT-01', estimateVersionNo: 1, estimateSuperseded: true, estimateNewestVersionNo: 2 }))
      .toContain('Dự toán nguồn DT-01 (phiên bản 1) đã có phiên bản mới – phiên bản 2 đã được duyệt');
    expect(budgetSourceWarning({ estimateNo: 'DT-01', estimateVersionNo: 1, estimateSuperseded: false })).toBeNull();
    expect(budgetSourceWarning({ estimateNo: null })).toBeNull();
  });
});
