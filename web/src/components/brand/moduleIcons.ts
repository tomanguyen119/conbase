import { createLucideIcon } from 'lucide-react';

/**
 * The ten ConBase module icons from the brand sheet, drawn as 24px line icons on the lucide grid so they drop into the menu like any
 * lucide icon (same `LucideIcon` type, size and stroke). The main stroke follows `currentColor`; the accent stroke is brand orange
 * (overridable with `--icon-accent`, e.g. `[--icon-accent:currentColor]` for a one-colour context). Icons sit next to a text label and
 * are `aria-hidden` there – the orange part is decoration, never the only carrier of meaning.
 */
const A = { stroke: 'var(--icon-accent, #FF8A00)' } as const;

/** Dự án & WBS – clipboard with a check. */
export const ModuleProject = createLucideIcon('conbase-project', [
  ['rect', { x: '5', y: '4', width: '14', height: '17', rx: '2', key: 'a' }],
  ['rect', { x: '9', y: '2', width: '6', height: '4', rx: '1', key: 'b' }],
  ['path', { d: 'm9 12.5 2 2 4-4', ...A, key: 'c' }],
  ['path', { d: 'M9 17.5h6', key: 'd' }],
]);

/** Dự toán & Đấu thầu – stacked coins. */
export const ModuleEstimate = createLucideIcon('conbase-estimate', [
  ['ellipse', { cx: '9', cy: '5', rx: '6', ry: '2.5', key: 'a' }],
  ['path', { d: 'M3 5v12c0 1.4 2.7 2.5 6 2.5 1 0 2-.1 2.8-.3', key: 'b' }],
  ['path', { d: 'M3 11c0 1.4 2.7 2.5 6 2.5', key: 'c' }],
  ['path', { d: 'M15 5v4.5', key: 'd' }],
  ['ellipse', { cx: '17', cy: '13', rx: '4', ry: '2', ...A, key: 'e' }],
  ['path', { d: 'M13 13v5c0 1.1 1.8 2 4 2s4-.9 4-2v-5', ...A, key: 'f' }],
  ['path', { d: 'M13 15.5c0 1.1 1.8 2 4 2s4-.9 4-2', ...A, key: 'g' }],
]);

/** Mua hàng & Nhà cung cấp – shopping cart. */
export const ModulePurchasing = createLucideIcon('conbase-purchasing', [
  ['path', { d: 'M2 3h3l2.4 11.2a2 2 0 0 0 2 1.6h8.2a2 2 0 0 0 1.9-1.5L21 7H6', key: 'a' }],
  ['circle', { cx: '9.5', cy: '20', r: '1.5', key: 'b' }],
  ['circle', { cx: '17.5', cy: '20', r: '1.5', key: 'c' }],
  ['path', { d: 'M9.5 10.5h8.5', ...A, key: 'd' }],
]);

/** Thi công & Sản lượng – hard hat. */
export const ModuleConstruction = createLucideIcon('conbase-construction', [
  ['path', { d: 'M2.5 18h19', key: 'a' }],
  ['path', { d: 'M5 18v-3a7 7 0 0 1 14 0v3', key: 'b' }],
  ['path', { d: 'M10 8.5V5a1 1 0 0 1 1-1h2a1 1 0 0 1 1 1v3.5', ...A, key: 'c' }],
  ['path', { d: 'M4.5 21h15', key: 'd' }],
]);

/** Chi phí & Giá thành – stacked layers. */
export const ModuleCost = createLucideIcon('conbase-cost', [
  ['path', { d: 'M12 3 21 8l-9 5-9-5z', key: 'a' }],
  ['path', { d: 'm3 12 9 5 9-5', ...A, key: 'b' }],
  ['path', { d: 'm3 16 9 5 9-5', key: 'c' }],
]);

/** Kiểm soát ngân sách – bars under a rising trend. */
export const ModuleBudget = createLucideIcon('conbase-budget', [
  ['path', { d: 'M3 21h18', key: 'a' }],
  ['path', { d: 'M6 18v-3', key: 'b' }],
  ['path', { d: 'M10 18v-5', key: 'c' }],
  ['path', { d: 'M14 18v-4', key: 'd' }],
  ['path', { d: 'M18 18v-7', key: 'e' }],
  ['path', { d: 'm4 10 5-5 4 3 7-6', ...A, key: 'f' }],
  ['path', { d: 'M16 2h4v4', ...A, key: 'g' }],
]);

/** Hợp đồng & Cam kết – document being signed. */
export const ModuleContract = createLucideIcon('conbase-contract', [
  ['path', { d: 'M11 21H7a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h7l5 5v3', key: 'a' }],
  ['path', { d: 'M14 3v5h5', key: 'b' }],
  ['path', { d: 'M9 9h2', key: 'c' }],
  ['path', { d: 'M9 13h5', key: 'd' }],
  ['path', { d: 'm18.5 14.5 2 2-5 5h-2v-2z', ...A, key: 'e' }],
]);

/** Vật tư & Kho – packed crate. */
export const ModuleStock = createLucideIcon('conbase-stock', [
  ['path', { d: 'M21 8 12 3 3 8v8l9 5 9-5z', key: 'a' }],
  ['path', { d: 'm3 8 9 5 9-5', key: 'b' }],
  ['path', { d: 'M12 13v8', key: 'c' }],
  ['path', { d: 'm7.5 5.5 9 5v3.5', ...A, key: 'd' }],
]);

/** Thầu phụ & Nhà thầu – a team of three. */
export const ModuleSubcontract = createLucideIcon('conbase-subcontract', [
  ['circle', { cx: '12', cy: '8', r: '3', key: 'a' }],
  ['path', { d: 'M6.5 20v-1a5.5 5.5 0 0 1 11 0v1', key: 'b' }],
  ['circle', { cx: '5', cy: '10', r: '2', ...A, key: 'c' }],
  ['path', { d: 'M1.5 18.5a3.5 3.5 0 0 1 3-3.4', ...A, key: 'd' }],
  ['circle', { cx: '19', cy: '10', r: '2', ...A, key: 'e' }],
  ['path', { d: 'M22.5 18.5a3.5 3.5 0 0 0-3-3.4', ...A, key: 'f' }],
]);

/** Báo cáo & Dashboard – monitor with a rising chart. */
export const ModuleReport = createLucideIcon('conbase-report', [
  ['rect', { x: '2', y: '3', width: '20', height: '14', rx: '2', key: 'a' }],
  ['path', { d: 'M8 21h8', key: 'b' }],
  ['path', { d: 'M12 17v4', key: 'c' }],
  ['path', { d: 'm6 13 3-3 3 2 5-5', ...A, key: 'd' }],
  ['path', { d: 'M14 7h3v3', ...A, key: 'e' }],
]);

/** Brand-sheet order, for the icon gallery in docs and tests. */
export const moduleIcons = [
  { label: 'Dự án & WBS', icon: ModuleProject }, { label: 'Dự toán & Đấu thầu', icon: ModuleEstimate },
  { label: 'Mua hàng & Nhà cung cấp', icon: ModulePurchasing }, { label: 'Thi công & Sản lượng', icon: ModuleConstruction },
  { label: 'Chi phí & Giá thành', icon: ModuleCost }, { label: 'Kiểm soát ngân sách', icon: ModuleBudget },
  { label: 'Hợp đồng & Cam kết', icon: ModuleContract }, { label: 'Vật tư & Kho', icon: ModuleStock },
  { label: 'Thầu phụ & Nhà thầu', icon: ModuleSubcontract }, { label: 'Báo cáo & Dashboard', icon: ModuleReport },
] as const;
