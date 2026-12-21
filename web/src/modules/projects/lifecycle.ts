// D6-03 project lifecycle – pure helpers of the "Vòng đời & bàn giao" tab (tested without a server).
import type { Tone } from '../../design-system/Badge';
import type { ChangeRequestItemInput, CloseoutChecklistDto } from '../../types/projectLifecycle';

type L = Record<string, { label: string; tone: Tone }>;
export const changeRequestStatus: L = {
  DRAFT: { label: 'Nháp', tone: 'neutral' }, PENDING: { label: 'Chờ duyệt', tone: 'warning' }, APPROVED: { label: 'Đã duyệt – đã áp dụng', tone: 'success' },
  CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const baselineStatus: L = {
  DRAFT: { label: 'Nháp', tone: 'neutral' }, PENDING: { label: 'Chờ duyệt', tone: 'warning' }, APPROVED: { label: 'Đã duyệt', tone: 'success' },
};
export const closeoutItemStatus: L = {
  NOT_SUBMITTED: { label: 'Chưa nộp', tone: 'neutral' }, SUBMITTED: { label: 'Đã nộp', tone: 'info' }, APPROVED: { label: 'Đã duyệt', tone: 'success' },
};
export const handoverStatus: L = {
  DRAFT: { label: 'Nháp', tone: 'neutral' }, CONFIRMED: { label: 'Đã bàn giao', tone: 'success' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const lifecycleErrorText: Record<string, string> = {
  WBS_SCHEDULE_CHANGE_REQUIRES_CR: 'Công ty yêu cầu đổi ngày đã chốt trong baseline qua Change Request.',
  CHANGE_REQUEST_OVERLAP: 'Hạng mục đang nằm trong Change Request khác chờ duyệt.',
  CHANGE_REQUEST_STALE: 'WBS đã thay đổi sau khi trình – rút yêu cầu và trình lại.',
  HANDOVER_NOT_APPROVED_BY_CLIENT: 'Chủ đầu tư chưa duyệt yêu cầu hồ sơ bàn giao trên cổng CĐT.',
  HANDOVER_DATE_FUTURE: 'Ngày bàn giao chưa tới.',
};

/** Moves allowed for a closeout item (same rule as the server): chưa nộp → đã nộp → đã duyệt; a submitted item can be sent back, an approved one reopened. */
export function closeoutNextStatuses(status: string): string[] {
  switch (status) {
    case 'NOT_SUBMITTED': return ['SUBMITTED'];
    case 'SUBMITTED': return ['APPROVED', 'NOT_SUBMITTED'];
    case 'APPROVED': return ['SUBMITTED'];
    default: return [];
  }
}

/** Required items approved / required items of a checklist (0 % when it has none – the server counts an empty checklist as incomplete). */
export function checklistProgress(c: Pick<CloseoutChecklistDto, 'items'>): { required: number; approved: number; percent: number } {
  const required = c.items.filter(i => i.isRequired);
  const approved = required.filter(i => i.status === 'APPROVED').length;
  return { required: required.length, approved, percent: required.length ? Math.round((approved / required.length) * 100) : 0 };
}

const iso = (y: number, m: number, d: number) => `${String(y).padStart(4, '0')}-${String(m).padStart(2, '0')}-${String(d).padStart(2, '0')}`;
const daysIn = (y: number, m: number) => new Date(Date.UTC(y, m, 0)).getUTCDate();

/** End of the warranty entered by the company: handover date + months, the day clamped to the month's end (as DateOnly.AddMonths on the server). */
export function warrantyEnd(handoverDate: string, months: number | null | undefined): string | null {
  if (months == null || !handoverDate) return null;
  const [y, m, d] = handoverDate.split('-').map(Number);
  const total = (m - 1) + months;
  const ny = y + Math.floor(total / 12), nm = (total % 12) + 1;
  return iso(ny, nm, Math.min(d, daysIn(ny, nm)));
}

/** Monday of the week of an ISO date. */
export function weekStartOf(date: string): string {
  const [y, m, d] = date.split('-').map(Number);
  const t = new Date(Date.UTC(y, m - 1, d));
  t.setUTCDate(t.getUTCDate() - ((t.getUTCDay() + 6) % 7));
  return t.toISOString().slice(0, 10);
}
export function addDays(date: string, days: number): string {
  const [y, m, d] = date.split('-').map(Number);
  const t = new Date(Date.UTC(y, m - 1, d + days));
  return t.toISOString().slice(0, 10);
}

/** Days later (+) / earlier (−) than the baseline, as text. */
export function slipText(days: number | null): string {
  if (days == null) return '—';
  if (days === 0) return 'Đúng baseline';
  return days > 0 ? `Trễ ${days} ngày` : `Sớm ${-days} ngày`;
}

/** One editable line of a change request (strings straight from the inputs). */
export interface ChangeRequestDraftLine {
  wbsItemId: number | null; newStart: string; newEnd: string; newWeight: string; unit: string; oldQuantity: string; newQuantity: string; estimatedCost: string; note: string;
}
export const emptyDraftLine = (): ChangeRequestDraftLine =>
  ({ wbsItemId: null, newStart: '', newEnd: '', newWeight: '', unit: '', oldQuantity: '', newQuantity: '', estimatedCost: '', note: '' });

const num = (s: string): number | null | 'bad' => {
  const t = s.trim().replace(/\s/g, '').replace(',', '.');
  if (!t) return null;
  const n = Number(t);
  return Number.isFinite(n) ? n : 'bad';
};

/**
 * Checks the lines and turns them into the request body. Mirrors the server's checks so the user sees them before sending; the server checks again.
 * `current` gives each WBS item's planned dates and weight (a line must change something).
 */
export function buildChangeRequestItems(lines: ChangeRequestDraftLine[], current: Map<number, { plannedStart: string | null; plannedEnd: string | null; weight: number; wbsCode: string }>):
  { items: ChangeRequestItemInput[]; errors: string[] } {
  const errors: string[] = [];
  const items: ChangeRequestItemInput[] = [];
  const seen = new Set<number>();
  if (lines.length === 0) errors.push('Thêm ít nhất một hạng mục WBS.');
  lines.forEach((l, i) => {
    const n = i + 1;
    if (l.wbsItemId == null) { errors.push(`Dòng ${n}: chọn hạng mục WBS.`); return; }
    if (seen.has(l.wbsItemId)) { errors.push(`Dòng ${n}: hạng mục đã có ở dòng trước.`); return; }
    seen.add(l.wbsItemId);
    const w = current.get(l.wbsItemId);
    if (!w) { errors.push(`Dòng ${n}: hạng mục WBS không thuộc dự án.`); return; }
    const weight = num(l.newWeight), oldQ = num(l.oldQuantity), newQ = num(l.newQuantity), cost = num(l.estimatedCost);
    if (weight === 'bad' || oldQ === 'bad' || newQ === 'bad' || cost === 'bad') { errors.push(`Dòng ${n} (${w.wbsCode}): số không hợp lệ.`); return; }
    if (weight != null && (weight < 0 || weight > 100000)) { errors.push(`Dòng ${n} (${w.wbsCode}): trọng số từ 0 đến 100.000.`); return; }
    if ((oldQ != null && oldQ < 0) || (newQ != null && newQ < 0)) { errors.push(`Dòng ${n} (${w.wbsCode}): khối lượng không được âm.`); return; }
    const start = l.newStart || w.plannedStart, end = l.newEnd || w.plannedEnd;
    if (start && end && end < start) { errors.push(`Dòng ${n} (${w.wbsCode}): ngày kết thúc phải sau ngày bắt đầu.`); return; }
    const changes = (!!l.newStart && l.newStart !== w.plannedStart) || (!!l.newEnd && l.newEnd !== w.plannedEnd) || (weight != null && weight !== w.weight)
      || newQ !== oldQ || (cost != null && cost !== 0);
    if (!changes) { errors.push(`Dòng ${n} (${w.wbsCode}): không có thay đổi nào.`); return; }
    items.push({
      wbsItemId: l.wbsItemId, newStart: l.newStart || null, newEnd: l.newEnd || null, newWeight: weight, unit: l.unit.trim() || null,
      oldQuantity: oldQ, newQuantity: newQ, estimatedCost: cost, note: l.note.trim() || null,
    });
  });
  return { items, errors };
}
