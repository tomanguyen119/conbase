import type { GroupFigures, GroupSummary } from '../../types/group';

/** The columns of the summary table, in display order (labels in Vietnamese; values are the server's, never recomputed here). */
export const figureColumns: { key: keyof GroupFigures; label: string }[] = [
  { key: 'revenueCommitted', label: 'Doanh thu cam kết' },
  { key: 'revenueIncurred', label: 'Doanh thu thực hiện' },
  { key: 'revenueSettled', label: 'Đã thu' },
  { key: 'costCommitted', label: 'Chi phí cam kết' },
  { key: 'costIncurred', label: 'Chi phí thực hiện' },
  { key: 'costSettled', label: 'Đã chi' },
  { key: 'receivableOpen', label: 'Phải thu còn lại' },
  { key: 'payableOpen', label: 'Phải trả còn lại' },
  { key: 'cash', label: 'Tiền (tiền hạch toán)' },
];

export const excludedReasonLabel: Record<string, string> = {
  NO_PERMISSION: 'Không có quyền xem',
  NOT_SELECTED: 'Không chọn',
};

/** True when any eliminated amount is non-zero – the page then shows the elimination row (never hides it when it is). */
export const hasEliminations = (s: GroupSummary) => figureColumns.some(c => s.eliminated[c.key] !== 0);

/** Check shown on the page: consolidated = total − eliminated, column by column, as the server returned them. */
export const consolidationHolds = (s: GroupSummary) =>
  figureColumns.every(c => Math.abs(s.total[c.key] - s.eliminated[c.key] - s.consolidated[c.key]) < 0.005);

/** Toggle one company in the selection; an empty selection means "every company the server allows". */
export const toggleCompany = (selected: number[], id: number) =>
  selected.includes(id) ? selected.filter(x => x !== id) : [...selected, id].sort((a, b) => a - b);
