// Q3 (V105): stock whose incoming inspection FAILED is held – it only leaves the warehouse to a quarantine warehouse, back to the supplier or as a write-off.
// Helpers shared by the balance list and the stock document page (kept out of the page module so they can be tested without rendering it).
import type { BalanceItem, StockDocDetail, StockLineDto } from '../../types/operations';
import { blank, type Line } from './stockLines';

/** Quantity held by a failed inspection (0 when the server did not send it). */
export const qcHold = (b: Pick<BalanceItem, 'qcHoldQuantity'>): number => b.qcHoldQuantity ?? 0;
/** Quantity that can be issued / transferred to an ordinary warehouse. */
export const availableQty = (b: Pick<BalanceItem, 'quantity' | 'qcHoldQuantity'>): number => Math.max(0, b.quantity - qcHold(b));

/** Text under a receipt line: the condition of a CONDITIONAL result or the reason of a FAILED one (the inspection's findings). */
export function qcLineNote(l: Pick<StockLineDto, 'qcStatus' | 'qcFindings'>): string | null {
  if (l.qcStatus === 'CONDITIONAL') return l.qcFindings ? `Điều kiện sử dụng: ${l.qcFindings}` : 'Đạt có điều kiện – xem phiếu kiểm tra vật liệu.';
  if (l.qcStatus === 'FAILED') return `Không đạt – hàng bị khóa, chỉ chuyển kho cách ly hoặc trả nhà cung cấp${l.qcFindings ? `. Lý do: ${l.qcFindings}` : '.'}`;
  return null;
}

export const failedLines = (d: Pick<StockDocDetail, 'docType' | 'status' | 'lines'>): StockLineDto[] =>
  d.docType === 'RECEIPT' && d.status === 'POSTED' ? d.lines.filter(l => l.qcStatus === 'FAILED') : [];

/** Draft TRANSFER_OUT of the failed lines of a receipt to a quarantine warehouse (quantities in the base unit, same lot). */
export function quarantineLines(d: Pick<StockDocDetail, 'lines'>): Line[] {
  return d.lines.filter(l => l.qcStatus === 'FAILED').map(l => ({
    ...blank(), materialId: l.materialId, label: `${l.materialCode} – ${l.materialName}`, uom: l.uomCode, quantity: String(l.quantity),
    lotId: l.lotId ? String(l.lotId) : '', note: 'Hàng không đạt QC',
  }));
}

/** Draft RETURN_TO_SUPPLIER of the failed lines of a receipt made from an order (quantities in the order's unit, as the order line). */
export function supplierReturnLines(d: Pick<StockDocDetail, 'poId' | 'lines'>): Line[] {
  if (d.poId == null) return [];
  return d.lines.filter(l => l.qcStatus === 'FAILED' && l.poLineId != null).map(l => ({
    ...blank(), materialId: l.materialId, label: `${l.materialCode} – ${l.materialName}`, uom: l.entryUomCode ?? l.uomCode,
    quantity: String(l.entryQuantity ?? l.quantity), lotId: l.lotId ? String(l.lotId) : '', poLineId: l.poLineId, boqItemId: l.boqItemId,
    costCodeId: l.costCodeId, note: 'Trả hàng không đạt QC',
  }));
}
