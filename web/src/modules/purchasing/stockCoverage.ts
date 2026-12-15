import type { PrStockCheckItem } from '../../types/procurement';

/** Requested quantity per material, summing lines that repeat the same material. */
export function qtyByMaterial(lines: { materialId: number | null; quantity: number | null }[]): Map<number, number> {
  const m = new Map<number, number>();
  for (const l of lines) if (l.materialId && l.quantity && l.quantity > 0) m.set(l.materialId, (m.get(l.materialId) ?? 0) + l.quantity);
  return m;
}

export type StockVerdict = 'none' | 'partial' | 'covered';
/**
 * Informative only, never blocks: "covered" when what the site already has, what is still to arrive on the project's
 * orders and what other open requests ask for already reach this request's quantity; "partial" when some of it is there.
 */
export function stockVerdict(item: PrStockCheckItem, quantity: number): StockVerdict {
  if (item.covered <= 0) return 'none';
  return item.covered >= quantity ? 'covered' : 'partial';
}
