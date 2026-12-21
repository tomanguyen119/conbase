// W2-04: đề nghị cấp vật tư từ kho (công trường → kho) – helpers shared by the request pages (kept apart for fast refresh and unit tests).
import type { PrDetail, PrLineDto } from '../../types/procurement';
import type { WarehouseListItem } from '../../types/operations';

export const STOCK_ISSUE = 'STOCK_ISSUE';
export const requestTypes: Record<string, string> = { PURCHASE: 'Đề nghị mua', STOCK_ISSUE: 'Cấp từ kho' };

export const isStockIssue = (pr: { requestType?: string | null }) => pr.requestType === STOCK_ISSUE;

/** Warehouses that can supply a project: open, not quarantine; a site warehouse only supplies its own project. */
export const supplyWarehouses = (ws: WarehouseListItem[], projectId: number | null) =>
  ws.filter(w => w.status === 'ACTIVE' && w.warehouseType !== 'QUARANTINE' && (w.warehouseType !== 'SITE' || w.projectId === projectId));

/** Still to issue on a request line (base unit). */
export const toIssue = (l: Pick<PrLineDto, 'quantity' | 'issuedQuantity'>) => Math.max(0, l.quantity - (l.issuedQuantity ?? 0));

/** An approved stock-issue request with something left to issue. */
export const canIssueFrom = (pr: Pick<PrDetail, 'requestType' | 'status' | 'lines'>) =>
  isStockIssue(pr) && pr.status === 'APPROVED' && pr.lines.some(l => toIssue(l) > 0);
