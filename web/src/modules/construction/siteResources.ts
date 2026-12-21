// D6-04 (BAD-030 §3.1–3.3): pure helpers of the crew / attendance / work-order / subcontract-quantity screens (unit-tested; the server enforces the rules).
import type { Tone } from '../../design-system/Badge';
import type { ContractSiteLine, QuantityCapRule } from '../../types/finance';
import type { ManpowerInput } from '../../types/operations';
import type { RateSource, WorkOrderItem } from '../../types/siteResources';

type L = Record<string, { label: string; tone: Tone }>;

export const quantityCapRule: Record<QuantityCapRule, { label: string; hint: string }> = {
  NONE: { label: 'Không kiểm', hint: 'Chỉ hiển thị khối lượng hiện trường đã xác nhận theo hợp đồng.' },
  WARN: { label: 'Cảnh báo', hint: 'Cho lập và trình, biên bản hiển thị dòng vượt khối lượng đã xác nhận theo hợp đồng (mặc định).' },
  BLOCK: { label: 'Chặn', hint: 'Không cho lưu / trình / duyệt khi lũy kế nghiệm thu vượt khối lượng đã xác nhận của chính hợp đồng.' },
};
export const crewType: Record<string, string> = { INTERNAL: 'Nội bộ', SUBCONTRACTOR: 'Của thầu phụ' };
export const attendanceStatus: L = {
  DRAFT: { label: 'Nháp', tone: 'neutral' }, PENDING_APPROVAL: { label: 'Chờ duyệt', tone: 'info' }, APPROVED: { label: 'Đã duyệt', tone: 'success' },
  REJECTED: { label: 'Bị từ chối', tone: 'danger' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const rateSource: Record<RateSource, string> = {
  CONTRACT: 'Đơn giá công của HĐ khoán', CREW: 'Đơn giá khoán của tổ đội', NONE: 'Không có đơn giá – không ghi chi phí', DISABLED: 'Công ty chưa bật ghi chi phí khoán',
};

const round2 = (v: number) => Math.round(v * 100) / 100;

/**
 * Totals of an attendance sheet as the server computes them: head count, man-days, and the man-days that would be costed – members with an
 * employment contract (HrOnline) excluded, times the shift factor.
 */
export function attendanceSummary(lines: { manDays: number; hasEmploymentContract: boolean }[], factor = 1) {
  const valid = lines.filter(l => Number.isFinite(l.manDays) && l.manDays > 0);
  const total = round2(valid.reduce((s, l) => s + l.manDays, 0));
  const costed = round2(valid.filter(l => !l.hasEmploymentContract).reduce((s, l) => s + l.manDays, 0) * factor);
  return { headCount: valid.length, total, costed, hrExcluded: valid.filter(l => l.hasEmploymentContract).length };
}

/** Piece-rate cost preview (null when costing is off or no rate): costed man-days × rate, rounded to the currency's decimals (VND: 0). */
export function costPreview(costed: number, rate: number | null | undefined, enabled: boolean, decimals = 0): number | null {
  if (!enabled || rate == null || rate <= 0 || costed <= 0) return null;
  const f = 10 ** decimals;
  return Math.round(costed * rate * f) / f;
}

/** Validates the lines typed on the attendance form (mirror of the server rules); key = field name of the line. */
export function attendanceLineErrors(lines: { memberId: number | null; manDays: string }[]): Record<string, string> {
  const errs: Record<string, string> = {};
  const seen = new Set<number>();
  lines.forEach((l, n) => {
    if (l.memberId == null) errs[`lines[${n}].memberId`] = 'Chọn người lao động.';
    else if (seen.has(l.memberId)) errs[`lines[${n}].memberId`] = 'Một người xuất hiện hai lần.';
    else seen.add(l.memberId);
    const v = Number(l.manDays.replace(',', '.'));
    if (!(v > 0 && v <= 3) || Math.round(v * 100) / 100 !== v) errs[`lines[${n}].manDays`] = 'Từ 0,01 đến 3 công.';
  });
  if (lines.length === 0) errs.lines = 'Chấm công ít nhất một người.';
  return errs;
}

/** Lines of a subcontract acceptance going past the site quantity verified for the contract, as messages – with the effect of the captured rule. */
export function contractSiteWarnings(lines: ContractSiteLine[] | undefined, rule: QuantityCapRule | null | undefined): { tone: 'warning' | 'danger' | 'info'; text: string }[] {
  const over = (lines ?? []).filter(l => l.exceeds);
  if (over.length === 0) return [];
  const tone = rule === 'BLOCK' ? 'danger' : rule === 'WARN' ? 'warning' : 'info';
  return over.map(l => ({
    tone,
    text: `${l.itemNo}: lũy kế ${fmt(l.accepted + l.pending + l.current)} > đã xác nhận theo hợp đồng ${fmt(l.verified)}`
      + (rule === 'BLOCK' ? ' – sẽ bị chặn khi trình / duyệt.' : rule === 'WARN' ? ' – cảnh báo, vẫn được trình.' : rule == null ? ' (biên bản lập trước chính sách – không kiểm).' : '.'),
  }));
}
const fmt = (v: number) => new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 3 }).format(v);

/** Progress of a work order: share of the assigned quantity verified / accepted, and what is left to execute (never below 0). */
export function workOrderProgress(w: Pick<WorkOrderItem, 'assignedQuantity' | 'verified' | 'accepted'>) {
  const pct = (v: number | null) => (v == null || w.assignedQuantity <= 0 ? null : Math.min(100, Math.round((v / w.assignedQuantity) * 1000) / 10));
  return { verifiedPct: pct(w.verified), acceptedPct: pct(w.accepted), remaining: w.verified == null ? null : Math.max(0, w.assignedQuantity - w.verified) };
}

/** Crew lines of the site diary from the day's attendance (the diary still accepts manual lines). */
export function manpowerRows(lines: ManpowerInput[], nextKey: () => number) {
  return lines.map(m => ({ key: nextKey(), partnerId: m.partnerId, partnerName: null as string | null, trade: m.tradeName, count: String(m.headCount) }));
}
