/** Pure helpers for the asset screens (V047). The server re-validates everything. */

export const OWNED_DISPOSAL = ['SALE', 'SCRAP', 'TRANSFER', 'LOSS'] as const;

/** Disposal methods allowed for an ownership type: an owned asset is sold / scrapped / transferred / lost; a rented or leased one only goes back to its owner. */
export function disposalMethods(ownershipType: string): string[] {
  return ownershipType === 'OWNED' ? [...OWNED_DISPOSAL] : ['RETURN_OWNER'];
}

const isoParts = (d: string) => d.split('-').map(Number) as [number, number, number];

/**
 * Straight-line accumulated depreciation at `asOf` – same rule as EquipmentValues.Depreciation on the server:
 * (cost − residual) × full months since the purchase date / useful life, capped at cost − residual, rounded to whole VND.
 */
export function depreciation(cost: number, residual: number, lifeMonths: number | null, purchaseDate: string | null, asOf: string): number {
  if (!purchaseDate || !lifeMonths || lifeMonths <= 0 || cost <= residual || asOf <= purchaseDate) return 0;
  const [fy, fm, fd] = isoParts(purchaseDate);
  const [ty, tm, td] = isoParts(asOf);
  const months = (ty - fy) * 12 + tm - fm - (td < fd ? 1 : 0);
  if (months <= 0) return 0;
  if (months >= lifeMonths) return cost - residual;
  const v = ((cost - residual) * months) / lifeMonths;
  return Math.sign(v) * Math.round(Math.abs(v)); // away from zero, like MidpointRounding.AwayFromZero
}

/** E19: depreciation methods (TT45/2013 – đường thẳng, số dư giảm dần có điều chỉnh, theo số lượng / khối lượng sản phẩm). */
export const depreciationMethod: Record<string, string> = {
  STRAIGHT_LINE: 'Đường thẳng', DECLINING: 'Số dư giảm dần có điều chỉnh', UNITS: 'Theo sản lượng (giờ máy)',
};

export interface DisposalPreview { originalCost: number; accumulated: number; bookValue: number; gainLoss: number }

/** Book value and gain / loss shown before the disposal is saved (the server snapshots the same figures). */
export function disposalPreview(eq: { ownershipType: string; purchaseCost: number; residualValue: number; usefulLifeMonths: number | null; purchaseDate: string | null;
  depreciationMethod?: string; accumulatedDepreciation?: number },
  date: string, proceeds: number, cost: number): DisposalPreview {
  const owned = eq.ownershipType === 'OWNED';
  const originalCost = owned ? eq.purchaseCost : 0;
  // E19: declining-balance / units-of-production schedules are computed by the server: show its figure as of today (the disposal snapshots its own).
  const serverSide = (eq.depreciationMethod ?? 'STRAIGHT_LINE') !== 'STRAIGHT_LINE';
  const accumulated = !owned ? 0 : serverSide ? eq.accumulatedDepreciation ?? 0
    : depreciation(eq.purchaseCost, eq.residualValue, eq.usefulLifeMonths, eq.purchaseDate, date);
  const bookValue = originalCost - accumulated;
  return { originalCost, accumulated, bookValue, gainLoss: proceeds - cost - bookValue };
}

export interface DisposalForm { method: string; date: string; buyerId: number | null; proceeds: number | null; cost: number | null; reason: string }

/** Client-side checks mirroring EquipmentService.DisposeAsync; keys are the API field names. */
export function disposalErrors(f: DisposalForm, eq: { ownershipType: string; purchaseDate: string | null }, todayIso: string): Record<string, string> {
  const e: Record<string, string> = {};
  if (!f.reason.trim()) e.reason = 'Nhập lý do thanh lý.';
  if (!disposalMethods(eq.ownershipType).includes(f.method)) e.method = eq.ownershipType === 'OWNED' ? 'Chọn hình thức thanh lý.' : 'Thiết bị thuê chỉ trả lại bên cho thuê.';
  if (!f.date) e.disposalDate = 'Chọn ngày thanh lý.';
  else if (f.date > todayIso) e.disposalDate = 'Ngày thanh lý không được ở tương lai.';
  else if (eq.purchaseDate && f.date < eq.purchaseDate) e.disposalDate = 'Ngày thanh lý trước ngày mua / nhận.';
  if (f.proceeds != null && f.proceeds < 0) e.proceeds = 'Giá trị thu hồi không được âm.';
  if (eq.ownershipType !== 'OWNED' && (f.proceeds ?? 0) > 0) e.proceeds = 'Thiết bị thuê không có giá trị thu hồi.';
  if (f.cost != null && f.cost < 0) e.disposalCost = 'Chi phí thanh lý không được âm.';
  if (f.method === 'SALE' && !f.buyerId) e.buyerPartnerId = 'Bán thanh lý phải có bên mua.';
  return e;
}

/** Contract type an asset links to: a purchase (SUPPLY) for an owned asset, a rental contract otherwise. */
export const contractTypeFor = (ownershipType: string) => (ownershipType === 'OWNED' ? 'SUPPLY' : 'EQUIPMENT_RENTAL');

/** Where the asset is now, in words. */
export function assetLocation(x: { condition: string; currentProjectCode: string | null; currentWarehouseName: string | null }): string {
  if (x.condition === 'DISPOSED') return 'Đã thanh lý';
  if (x.currentProjectCode) return `Dự án ${x.currentProjectCode}`;
  if (x.currentWarehouseName) return `Kho ${x.currentWarehouseName}`;
  return 'Chưa xác định';
}

/** Client checks of a count line (mirrors AssetCountService.UpdateLineAsync). */
export function countLineError(result: string | null, condition: string | null, note: string): string | undefined {
  if (!result) return condition ? 'Chọn kết quả trước khi ghi tình trạng.' : undefined;
  if (result === 'MISSING' && condition) return 'Tài sản không tìm thấy thì không ghi tình trạng.';
  if (result === 'ELSEWHERE' && !note.trim()) return 'Ghi rõ tài sản đang ở đâu.';
  return undefined;
}

export const RESOLUTION_ACTIONS: Record<string, string> = {
  TRANSFER: 'Chuyển kho về nơi tìm thấy', CONDITION: 'Đổi tình trạng theo thực tế', DISPOSE: 'Thanh lý (mất / tổn thất)', NO_ACTION: 'Không điều chỉnh sổ',
};
const MANUAL = ['AVAILABLE', 'MAINTENANCE', 'BROKEN'];

/** Ways a count difference can be handled (mirrors AssetCountService.ResolveLineAsync); an asset already disposed can only be closed without adjustment. */
export function resolutionActions(l: { result: string | null; conditionChanged: boolean; actualCondition: string | null; ownershipType: string; equipmentStatus: string }): string[] {
  if (l.equipmentStatus !== 'ACTIVE') return ['NO_ACTION'];
  const out: string[] = [];
  if (l.result === 'ELSEWHERE') out.push('TRANSFER');
  if (l.conditionChanged && l.actualCondition && MANUAL.includes(l.actualCondition)) out.push('CONDITION');
  if (l.result === 'MISSING' && l.ownershipType === 'OWNED') out.push('DISPOSE');
  out.push('NO_ACTION');
  return out;
}

/** Client checks of a resolution: the holding warehouse for a transfer, a reason for a loss or for leaving the books as they are. */
export function resolutionErrors(f: { action: string; warehouseId: string; note: string }): Record<string, string> {
  const e: Record<string, string> = {};
  if (!f.action) e.action = 'Chọn cách xử lý.';
  if (f.action === 'TRANSFER' && !f.warehouseId) e.warehouseId = 'Chọn kho đang giữ tài sản.';
  if ((f.action === 'DISPOSE' || f.action === 'NO_ACTION') && !f.note.trim()) e.note = f.action === 'DISPOSE' ? 'Ghi lý do thanh lý (mất).' : 'Ghi lý do không điều chỉnh sổ.';
  return e;
}

/** W2-01: an operating cost form as sent to the server – optional WBS item / cost code ('' = none, the cost stays "not allocated"). */
export interface OperatingCostForm { projectId: string; date: string; type: string; amount: string; desc: string; wbsItemId: string; costCodeId: string }

/** W2-01: the request body of POST /api/equipment/{id}/costs, or an error message (Vietnamese) when the form is incomplete. */
export function operatingCostBody(f: OperatingCostForm, amount: number | null):
  { projectId: number; costDate: string | null; costType: string; amount: number; description: string | null; wbsItemId: number | null; costCodeId: number | null } | string {
  if (!f.projectId) return 'Chọn dự án.';
  if (amount == null || amount <= 0) return 'Số tiền phải lớn hơn 0.';
  return {
    projectId: Number(f.projectId), costDate: f.date || null, costType: f.type, amount, description: f.desc.trim() || null,
    wbsItemId: f.wbsItemId ? Number(f.wbsItemId) : null, costCodeId: f.costCodeId ? Number(f.costCodeId) : null,
  };
}

/** W2-01: label of a cost row – where it came from (daily rate / maintenance) and its WBS / cost code, when any. */
export function operatingCostOrigin(c: { maintenanceId?: number | null; wbsCode?: string | null; costCode?: string | null }): string {
  const parts: string[] = [];
  if (c.maintenanceId) parts.push(`Phiếu bảo dưỡng #${c.maintenanceId}`);
  if (c.wbsCode) parts.push(`WBS ${c.wbsCode}`);
  if (c.costCode) parts.push(`Mã CP ${c.costCode}`);
  return parts.join(' · ');
}

/** BAD-020: WBS items an assignment can be put on – in use and taking cost (the server refuses a summary item). */
export function assignmentWbsOptions<T extends { status: string; isCostBearing?: boolean }>(items: T[]): T[] {
  return items.filter(i => i.status === 'ACTIVE' && i.isCostBearing !== false);
}

/** Body of POST /api/equipment/{id}/assign; the WBS is optional (none = costs "not allocated", as before). */
export function assignBody(f: { projectId: number; from: string; rate: number | null; wbsItemId: string }) {
  return { projectId: f.projectId, fromDate: f.from || null, dailyRate: f.rate, responsibleUserId: null, wbsItemId: f.wbsItemId ? Number(f.wbsItemId) : null };
}
