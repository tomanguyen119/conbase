import type { Tone } from '../../design-system/Badge';
import type { Discipline, FourDStatus, MappingStatus, TargetType, VersionStatus } from '../../types/bim';

export const disciplineLabel: Record<Discipline, string> = {
  ARCHITECTURE: 'Kiến trúc', STRUCTURE: 'Kết cấu', MEP: 'Cơ điện (MEP)', CIVIL: 'Hạ tầng', COORDINATION: 'Mô hình phối hợp', OTHER: 'Khác',
};
export const versionStatus: Record<VersionStatus, { label: string; tone: Tone }> = {
  PENDING: { label: 'Chờ xử lý', tone: 'neutral' }, PROCESSING: { label: 'Đang xử lý', tone: 'info' },
  READY: { label: 'Sẵn sàng', tone: 'success' }, FAILED: { label: 'Lỗi tệp', tone: 'danger' },
};
export const mappingStatus: Record<MappingStatus, { label: string; tone: Tone }> = {
  ACTIVE: { label: 'Đang liên kết', tone: 'success' }, ORPHANED: { label: 'Mất cấu kiện', tone: 'warning' }, REMOVED: { label: 'Đã gỡ', tone: 'neutral' },
};
export const targetLabel: Record<TargetType, string> = {
  WBS: 'Hạng mục WBS', BOQ_ITEM: 'Dòng BOQ', COST_CODE: 'Mã chi phí', MATERIAL: 'Vật tư', PO: 'Đơn mua hàng', CONTRACT: 'Hợp đồng / thầu phụ',
  DOCUMENT: 'Tài liệu', ISSUE: 'Sự cố hiện trường', QUALITY: 'Kiểm tra chất lượng', ACCEPTANCE: 'Nghiệm thu', VARIATION: 'Phát sinh (change request)',
};
export const changeAction: Record<string, string> = {
  CREATED: 'Tạo liên kết', ORPHANED: 'Mất cấu kiện ở phiên bản mới', RESTORED: 'Cấu kiện xuất hiện lại', REMAPPED: 'Gán lại cấu kiện', REMOVED: 'Gỡ liên kết',
};
export const quantityFlag: Record<string, { label: string; tone: Tone }> = {
  OK: { label: 'Khớp (±5%)', tone: 'success' }, MODEL_MORE: { label: 'Mô hình nhiều hơn', tone: 'warning' }, MODEL_LESS: { label: 'Mô hình ít hơn', tone: 'warning' },
  PARTIAL: { label: 'Thiếu số liệu một phần', tone: 'info' }, UNKNOWN_UNIT: { label: 'Đơn vị không quy đổi được', tone: 'neutral' },
  NO_MODEL_QUANTITY: { label: 'Mô hình không có khối lượng', tone: 'neutral' }, NO_BOQ_QUANTITY: { label: 'BOQ chưa có khối lượng', tone: 'neutral' },
};

/**
 * 4D status: label, badge tone and the colour painted on the model. Each colour comes with a text label in the legend and the inspector, so status is never
 * shown by colour alone (WCAG 1.4.1). Colours are distinguishable for the common colour-vision deficiencies (blue / orange / red / grey families).
 */
export const fourDStatus: Record<FourDStatus, { label: string; tone: Tone; color: string }> = {
  COMPLETED: { label: 'Hoàn thành', tone: 'success', color: '#1d4ed8' },
  IN_PROGRESS: { label: 'Đang thi công', tone: 'info', color: '#0ea5e9' },
  PLANNED_ACTIVE: { label: 'Đến kỳ thi công', tone: 'primary', color: '#a78bfa' },
  DELAYED: { label: 'Chậm tiến độ', tone: 'danger', color: '#dc2626' },
  NOT_STARTED: { label: 'Chưa đến kỳ', tone: 'neutral', color: '#cbd5e1' },
  NO_SCHEDULE: { label: 'WBS chưa có kế hoạch', tone: 'warning', color: '#f59e0b' },
  UNMAPPED: { label: 'Chưa gán WBS', tone: 'neutral', color: '#e2e8f0' },
};
export const fourDOrder: FourDStatus[] = ['DELAYED', 'IN_PROGRESS', 'PLANNED_ACTIVE', 'NOT_STARTED', 'COMPLETED', 'NO_SCHEDULE', 'UNMAPPED'];
export const mappedColor = '#16a34a';
export const orphanColor = '#f59e0b';

/** GlobalId → colour for the 4D view; elements in no list keep their model colour (null). */
export function fourDColors(elements: Record<string, string[]>): Map<string, string> {
  const out = new Map<string, string>();
  for (const s of fourDOrder) {
    const color = fourDStatus[s].color;
    for (const g of elements[s] ?? []) if (!out.has(g)) out.set(g, color);
  }
  return out;
}

/** A 22-character IFC GlobalId (base-64 alphabet of IFC). */
export const isGlobalId = (s: string) => /^[0-3][0-9A-Za-z_$]{21}$/.test(s.trim());

/** Distance between two points in model units (metres after scaling), shown with two decimals. */
export function distance(a: [number, number, number], b: [number, number, number]): number {
  return Math.hypot(a[0] - b[0], a[1] - b[1], a[2] - b[2]);
}
export const fmtMeters = (m: number) => `${m.toLocaleString('vi-VN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })} m`;

/** Days between two ISO dates (inclusive slider range for the 4D timeline). */
export function dayRange(start: string, end: string): number {
  return Math.max(0, Math.round((Date.parse(end) - Date.parse(start)) / 86_400_000));
}
export function addDays(iso: string, days: number): string {
  const d = new Date(Date.parse(iso) + days * 86_400_000);
  return d.toISOString().slice(0, 10);
}

/** Camera and visibility state of a viewpoint; validated before restoring (data from the server is never trusted blindly). */
export interface CameraState { position: [number, number, number]; target: [number, number, number] }
export interface ViewState { hidden: string[]; isolated: string[] | null; section: number | null; colorMode: string }
const vec = (v: unknown): v is [number, number, number] => Array.isArray(v) && v.length === 3 && v.every(n => typeof n === 'number' && Number.isFinite(n));
export function parseCamera(json: string): CameraState | null {
  try {
    const o = JSON.parse(json) as Record<string, unknown>;
    return vec(o.position) && vec(o.target) ? { position: o.position, target: o.target } : null;
  } catch { return null; }
}
export function parseViewState(json: string | null): ViewState {
  const empty: ViewState = { hidden: [], isolated: null, section: null, colorMode: 'model' };
  if (!json) return empty;
  try {
    const o = JSON.parse(json) as Record<string, unknown>;
    const ids = (v: unknown) => (Array.isArray(v) ? v.filter((x): x is string => typeof x === 'string' && isGlobalId(x)) : []);
    return {
      hidden: ids(o.hidden), isolated: Array.isArray(o.isolated) ? ids(o.isolated) : null,
      section: typeof o.section === 'number' && Number.isFinite(o.section) ? o.section : null,
      colorMode: typeof o.colorMode === 'string' ? o.colorMode : 'model',
    };
  } catch { return empty; }
}

/** Short IFC class name for people: IFCWALLSTANDARDCASE → Wall standard case. */
export function ifcTypeLabel(t: string): string {
  const known: Record<string, string> = {
    IFCWALL: 'Tường', IFCWALLSTANDARDCASE: 'Tường', IFCSLAB: 'Sàn', IFCCOLUMN: 'Cột', IFCBEAM: 'Dầm', IFCDOOR: 'Cửa đi', IFCWINDOW: 'Cửa sổ',
    IFCSTAIR: 'Cầu thang', IFCSTAIRFLIGHT: 'Vế thang', IFCRAILING: 'Lan can', IFCROOF: 'Mái', IFCFOOTING: 'Móng', IFCPILE: 'Cọc', IFCCOVERING: 'Lớp hoàn thiện',
    IFCPLATE: 'Tấm', IFCMEMBER: 'Thanh', IFCCURTAINWALL: 'Vách kính', IFCREINFORCINGBAR: 'Cốt thép', IFCPIPESEGMENT: 'Ống', IFCDUCTSEGMENT: 'Ống gió',
    IFCFURNISHINGELEMENT: 'Nội thất', IFCBUILDINGELEMENTPROXY: 'Cấu kiện khác',
  };
  return known[t] ?? t.replace(/^IFC/, '').toLowerCase().replace(/^./, c => c.toUpperCase());
}

const qty = new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 3 });
/** Model quantities (m, m², m³, kg) keep up to three decimals: a 400×400 column is 0,48 m³, not 0. */
export const fmtQty = (v: number | null | undefined) => (v == null ? '—' : qty.format(v));
