import { describe, expect, it } from 'vitest';
import { render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { NormWarnings, StockIssueLines } from '../modules/purchasing/StockIssue';
import { canIssueFrom, isStockIssue, supplyWarehouses, toIssue } from '../modules/purchasing/stockIssue';
import type { PrDetail, PrLineDto } from '../types/procurement';
import type { WarehouseListItem } from '../types/operations';

const wh = (p: Partial<WarehouseListItem>): WarehouseListItem => ({
  id: 1, warehouseCode: 'K', warehouseName: 'Kho', warehouseType: 'CENTRAL', projectId: null, projectCode: null, projectName: null, address: null, keeperUserId: null,
  keeperName: null, materials: 0, stockValue: 0, isCounting: false, status: 'ACTIVE', ...p,
});
const line = (p: Partial<PrLineDto> = {}): PrLineDto => ({
  id: 7, lineNo: 1, materialId: 3, materialCode: 'XM', materialName: 'Xi măng', description: null, uomId: 1, uomCode: 'bao', quantity: 60, estimatedUnitPrice: 0,
  estimatedAmount: 0, boqItemId: null, boqItemNo: 'A.1', costCodeId: null, costCode: null, requiredDate: null, orderedQuantity: 0, reservedQuantity: 0,
  remainingQuantity: 60, issuedQuantity: 25, stockReservedQuantity: 35, ...p,
});
const pr = (p: Partial<PrDetail> = {}): PrDetail => ({
  id: 9, prNo: 'DNC-2026-00001', projectId: 5, projectCode: 'DA', projectName: 'Dự án', requestDate: '2026-12-01', requiredDate: null, requestedBy: 1, requestedByName: 'A',
  purpose: null, estimatedAmount: 0, workflowInstanceId: null, status: 'APPROVED', rowVersion: '', createdAt: '', lines: [line()], rfqs: [], purchaseOrders: [],
  requestType: 'STOCK_ISSUE', ...p,
});

describe('stock-issue request helpers', () => {
  it('offers open, non-quarantine warehouses; a site warehouse only to its own project', () => {
    const list = [wh({ id: 1 }), wh({ id: 2, warehouseType: 'SITE', projectId: 5 }), wh({ id: 3, warehouseType: 'SITE', projectId: 6 }),
      wh({ id: 4, warehouseType: 'QUARANTINE' }), wh({ id: 5, status: 'CLOSED' })];
    expect(supplyWarehouses(list, 5).map(w => w.id)).toEqual([1, 2]);
  });
  it('issues only approved stock-issue requests with something left', () => {
    expect(toIssue(line())).toBe(35);
    expect(toIssue(line({ issuedQuantity: 70 }))).toBe(0);
    expect(canIssueFrom(pr())).toBe(true);
    expect(canIssueFrom(pr({ status: 'PENDING_APPROVAL' }))).toBe(false);
    expect(canIssueFrom(pr({ lines: [line({ issuedQuantity: 60 })] }))).toBe(false);
    expect(canIssueFrom(pr({ requestType: 'PURCHASE' }))).toBe(false);
    expect(isStockIssue({ requestType: undefined })).toBe(false);
  });
});

describe('stock-issue request views', () => {
  it('shows requested, reserved, issued and still to issue', () => {
    render(<MemoryRouter><StockIssueLines pr={pr()} /></MemoryRouter>);
    const cells = screen.getAllByRole('cell').map(c => c.textContent);
    expect(cells).toEqual(expect.arrayContaining(['60 bao', '35', '25']));
    expect(screen.getAllByRole('row')).toHaveLength(2);
  });
  it('warns about the BOQ norm without blocking and stays silent without warnings', () => {
    const { container, rerender } = render(<NormWarnings warnings={[]} />);
    expect(container).toBeEmptyDOMElement();
    rerender(<NormWarnings warnings={[{ lineNo: 1, materialCode: 'XM', materialName: 'Xi măng', uomCode: 'bao', boqItemNo: 'A.1', normQuantity: 30, issuedQuantity: 25,
      requestedQuantity: 10, totalQuantity: 35, excessQuantity: 5 }]} />);
    expect(screen.getByText(/Vượt định mức/)).toBeInTheDocument();
    expect(screen.getByText(/định mức 30 bao; đã xuất 25 \+ đề nghị 10 = 35 \(vượt 5\)/)).toBeInTheDocument();
  });
});
