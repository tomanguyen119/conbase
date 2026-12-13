// Editable stock-document line used by StockDocFormDialog (kept out of the page module so it can be shared without breaking fast refresh).
export interface Line { key: number; materialId: number | null; label: string | null; uom: string; quantity: string; unitCost: string; lotId: string; lotNo: string; expiry: string; poLineId: number | null; boqItemId: number | null; costCodeId: number | null; note: string }
let seq = 0;
export const blank = (): Line => ({ key: ++seq, materialId: null, label: null, uom: '', quantity: '', unitCost: '', lotId: '', lotNo: '', expiry: '', poLineId: null, boqItemId: null, costCodeId: null, note: '' });
