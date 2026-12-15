import { describe, expect, it } from 'vitest';
import { render, screen } from '@testing-library/react';
import { StockCheckCard, StockHint } from '../modules/purchasing/StockCheck';
import { qtyByMaterial, stockVerdict } from '../modules/purchasing/stockCoverage';
import type { PrStockCheck, PrStockCheckItem } from '../types/procurement';

const item = (p: Partial<PrStockCheckItem> = {}): PrStockCheckItem => {
  const base = { materialId: 1, materialCode: 'XM', materialName: 'Xi măng', uomCode: 'tấn', siteStock: 70, otherStock: 215, onOrder: 60, requested: 25, warehouses: null, ...p };
  return { ...base, covered: base.siteStock + base.onOrder + base.requested, ...p };
};

describe('stock check helpers', () => {
  it('sums repeated materials and skips empty lines', () => {
    const m = qtyByMaterial([{ materialId: 1, quantity: 10 }, { materialId: 1, quantity: 5 }, { materialId: 2, quantity: null }, { materialId: null, quantity: 3 }]);
    expect([...m]).toEqual([[1, 15]]);
  });
  it('rates coverage from site stock, open orders and other requests only', () => {
    expect(stockVerdict(item(), 155)).toBe('covered');
    expect(stockVerdict(item(), 156)).toBe('partial');
    // stock in other warehouses alone does not count as covered
    expect(stockVerdict(item({ siteStock: 0, onOrder: 0, requested: 0 }), 1)).toBe('none');
  });
});

describe('StockHint', () => {
  it('warns when the request is already covered', () => {
    render(<StockHint item={item()} quantity={100} />);
    expect(screen.getByRole('status')).toHaveTextContent('Tồn kho công trình 70 · kho khác 215 · đang về 60 · đề nghị khác 25 tấn');
    expect(screen.getByRole('status')).toHaveTextContent('đã đủ cho số lượng này');
  });
  it('stays neutral when more is needed', () => {
    render(<StockHint item={item()} quantity={500} />);
    expect(screen.getByRole('status')).not.toHaveTextContent('đã đủ');
  });
});

describe('StockCheckCard', () => {
  const check = (canView: boolean): PrStockCheck => ({
    projectId: 9, canViewWarehouses: canView,
    items: [
      item({ warehouses: canView ? [{ warehouseId: 5, warehouseCode: 'K-CT', warehouseName: 'Kho công trình A', warehouseType: 'SITE', projectId: 9, projectCode: 'DA01', materialId: 1, quantity: 70 }] : null }),
      item({ materialId: 2, materialCode: 'TH', materialName: 'Thép', siteStock: 0, onOrder: 0, requested: 0, otherStock: 0 }),
    ],
  });
  it('lists materials, flags covered ones and shows warehouses to stock viewers', () => {
    render(<StockCheckCard check={check(true)} quantities={new Map([[1, 100], [2, 4]])} />);
    expect(screen.getByText(/1 vật tư đã đủ/)).toBeInTheDocument();
    expect(screen.getAllByRole('row')).toHaveLength(3);
    expect(screen.getByText('Đã đủ')).toBeInTheDocument();
    expect(screen.getByText(/Kho công trình A/)).toBeInTheDocument();
    expect(screen.queryByText(/cần quyền xem tồn kho/)).toBeNull();
  });
  it('hides the per-warehouse list without stock permission', () => {
    render(<StockCheckCard check={check(false)} quantities={new Map([[1, 500], [2, 4]])} />);
    expect(screen.queryByText(/vật tư đã đủ/)).toBeNull();
    expect(screen.queryByText(/Theo kho/)).toBeNull();
    expect(screen.getByText(/cần quyền xem tồn kho/)).toBeInTheDocument();
  });
});
