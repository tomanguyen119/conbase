// Editable stock-document line used by StockDocFormDialog (kept out of the page module so it can be shared without breaking fast refresh).
export interface Line { key: number; materialId: number | null; label: string | null; uom: string; quantity: string; unitCost: string; lotId: string; lotNo: string; expiry: string; poLineId: number | null; boqItemId: number | null; costCodeId: number | null; note: string; trackSerial?: boolean; serials?: string; prLineId?: number | null }
let seq = 0;
export const blank = (): Line => ({ key: ++seq, materialId: null, label: null, uom: '', quantity: '', unitCost: '', lotId: '', lotNo: '', expiry: '', poLineId: null, boqItemId: null, costCodeId: null, note: '', trackSerial: false, serials: '' });
/** One serial per line of the text box (commas and semicolons also separate). */
export const splitSerials = (s: string | undefined): string[] => (s ?? '').split(/[\n,;]+/).map(x => x.trim()).filter(Boolean);
