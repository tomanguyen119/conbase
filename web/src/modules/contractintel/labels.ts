import type { Tone } from '../../design-system/Badge';
import type { ClaimStatus, ClauseStatus, ValueUnit } from '../../types/contractintel';
import { fmtNumber } from '../../utils/format';

type L = Record<string, { label: string; tone: Tone }>;

export const clauseTypes: Record<string, string> = {
  PAYMENT_TERM: 'Thời hạn thanh toán', ADVANCE: 'Tạm ứng', RETENTION: 'Giữ lại bảo hành', WARRANTY: 'Thời gian bảo hành', DELAY_PENALTY: 'Phạt chậm tiến độ',
  NOTICE_PERIOD: 'Thời hạn thông báo', COMPLETION_TIME: 'Thời gian hoàn thành', PERFORMANCE_BOND: 'Bảo lãnh thực hiện', INSURANCE: 'Bảo hiểm',
  VARIATION: 'Thay đổi / phát sinh', PRICE_ADJUSTMENT: 'Điều chỉnh giá', TERMINATION: 'Chấm dứt hợp đồng', DISPUTE: 'Giải quyết tranh chấp', OTHER: 'Khác',
};
export const units: Record<ValueUnit, string> = { PERCENT: '%', DAYS: 'ngày', MONTHS: 'tháng', AMOUNT: 'số tiền' };
export const clauseStatus: Record<ClauseStatus, { label: string; tone: Tone }> = {
  AI_EXTRACTED: { label: 'AI đọc – chờ xác nhận', tone: 'warning' }, USER_CONFIRMED: { label: 'Đã xác nhận', tone: 'success' }, REJECTED: { label: 'Đã loại', tone: 'neutral' },
};
export const analysisStatus: L = {
  ANALYZED: { label: 'Đã đọc', tone: 'success' }, TEXT_ONLY: { label: 'Chỉ lưu văn bản', tone: 'info' }, NO_TEXT: { label: 'Không có lớp chữ', tone: 'warning' },
  FAILED: { label: 'Không đọc được', tone: 'danger' },
};
export const textSource: Record<string, string> = { PDF_TEXT: 'PDF có chữ', DOCX: 'Word', TEXT: 'Văn bản', NONE: 'Không có chữ' };
export const parties: Record<string, string> = { OURS: 'Bên ta', COUNTERPARTY: 'Bên kia' };
export const obligationStatus: L = { OPEN: { label: 'Đang mở', tone: 'info' }, DONE: { label: 'Đã thực hiện', tone: 'success' }, WAIVED: { label: 'Miễn / không thực hiện', tone: 'neutral' } };
export const milestoneTypes: Record<string, string> = { ACCEPTANCE: 'Nghiệm thu', PAYMENT: 'Thanh toán', HANDOVER: 'Bàn giao', OTHER: 'Khác' };
export const milestoneStatus: L = {
  PLANNED: { label: 'Kế hoạch', tone: 'info' }, ACHIEVED: { label: 'Đã đạt', tone: 'success' }, DELAYED: { label: 'Chậm', tone: 'danger' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const eventTypes: Record<string, string> = {
  EMPLOYER_DELAY: 'Chủ đầu tư/bên giao chậm', LATE_PAYMENT: 'Chậm thanh toán', DESIGN_CHANGE: 'Thay đổi thiết kế', SITE_ACCESS: 'Chậm bàn giao mặt bằng',
  SUSPENSION: 'Tạm dừng thi công', FORCE_MAJEURE: 'Bất khả kháng', ADDITIONAL_WORK: 'Công việc bổ sung', COUNTERPARTY_DEFAULT: 'Bên kia vi phạm', OTHER: 'Khác',
};
export const eventStatus: L = { RECORDED: { label: 'Chưa thông báo', tone: 'warning' }, NOTIFIED: { label: 'Đã thông báo', tone: 'success' }, CLOSED: { label: 'Đã đóng', tone: 'neutral' } };
export const claimTypes: Record<string, string> = { TIME: 'Gia hạn thời gian', COST: 'Chi phí', TIME_AND_COST: 'Thời gian và chi phí' };
export const claimStatus: Record<ClaimStatus, { label: string; tone: Tone }> = {
  DRAFT: { label: 'Nháp', tone: 'neutral' }, PENDING_APPROVAL: { label: 'Chờ duyệt nội bộ', tone: 'warning' }, APPROVED: { label: 'Đã duyệt – chờ gửi', tone: 'primary' },
  SUBMITTED: { label: 'Đã gửi bên kia', tone: 'info' }, ACCEPTED: { label: 'Được chấp nhận', tone: 'success' }, PARTIALLY_ACCEPTED: { label: 'Chấp nhận một phần', tone: 'success' },
  REJECTED: { label: 'Bị từ chối', tone: 'danger' }, WITHDRAWN: { label: 'Đã rút', tone: 'neutral' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const evidenceTypes: Record<string, string> = { CLAUSE: 'Điều khoản', EVENT: 'Sự kiện', DOCUMENT: 'Tài liệu', FIELD_ISSUE: 'Vấn đề hiện trường' };

/** "10%", "30 ngày", "24 tháng", "1.250.000.000" – or an em dash when the clause has no value. */
export function clauseValue(v: number | null | undefined, unit: string | null | undefined): string {
  if (v == null || !unit) return '—';
  if (unit === 'PERCENT') return `${fmtNumber(v)}%`;
  if (unit === 'DAYS') return `${fmtNumber(v)} ngày`;
  if (unit === 'MONTHS') return `${fmtNumber(v)} tháng`;
  return fmtNumber(v);
}

/** Notice deadline of a contract event as a badge: days left, due today, or overdue. Null when there is nothing to send. */
export function noticeBadge(status: string, dueDate: string | null, today: string): { label: string; tone: Tone } | null {
  if (status !== 'RECORDED') return null;
  if (!dueDate) return { label: 'Chưa có thời hạn thông báo đã xác nhận', tone: 'warning' };
  const days = Math.round((Date.parse(dueDate) - Date.parse(today)) / 86_400_000);
  if (days < 0) return { label: `Quá hạn thông báo ${-days} ngày`, tone: 'danger' };
  if (days === 0) return { label: 'Hạn thông báo hôm nay', tone: 'danger' };
  return { label: `Còn ${days} ngày để thông báo`, tone: days <= 3 ? 'warning' : 'info' };
}

export interface ClaimPerms { manage: boolean; submit: boolean }
export type ClaimAction = 'edit' | 'evidence' | 'submit' | 'sent' | 'decision' | 'cancel' | 'withdraw';

/** What a person may do with a claim in its state. There is never an action to send for the user automatically: "sent" records what a person did. */
export function claimActions(status: ClaimStatus, p: ClaimPerms): ClaimAction[] {
  const a: ClaimAction[] = [];
  if (status === 'DRAFT' && p.manage) a.push('edit', 'evidence', 'submit', 'cancel');
  if (status === 'APPROVED' && p.submit) a.push('sent');
  if (status === 'SUBMITTED' && p.submit) a.push('decision');
  if ((status === 'APPROVED' || status === 'SUBMITTED') && p.manage) a.push('withdraw');
  return a;
}

/** Same normalisation as the server's ClauseCheck (whitespace, typographic quotes/dashes, case) – used to highlight a quote on its page. */
export function normalizeText(s: string): string {
  return s.normalize('NFC').replace(/[“”„«»]/g, '"').replace(/[‘’‚]/g, "'").replace(/[‐‑‒–—−]/g, '-').replace(/[\u00AD\u200B\uFEFF]/g, '')
    .replace(/\s+/g, ' ').trim().toLowerCase();
}

/**
 * Splits a page into [before, quote, after] so the quote can be highlighted; whitespace in the page may differ from the quote.
 * Returns null when the quote is not on the page (the caller then shows the page without highlight).
 */
export function highlight(page: string, quote: string | null | undefined): [string, string, string] | null {
  if (!quote) return null;
  const q = normalizeText(quote);
  if (!q) return null;
  // map each normalised character back to its position in the original page
  const map: number[] = [];
  let norm = '';
  let space = false;
  const src = page.normalize('NFC');
  for (let i = 0; i < src.length; i++) {
    let c = src[i];
    if (/[“”„«»]/.test(c)) c = '"'; else if (/[‘’‚]/.test(c)) c = "'"; else if (/[‐‑‒–—−]/.test(c)) c = '-';
    if (/[\u00AD\u200B\uFEFF]/.test(c)) continue;
    if (/\s/.test(c)) { space = true; continue; }
    if (space && norm.length > 0) { norm += ' '; map.push(i); }
    space = false;
    norm += c.toLowerCase(); map.push(i);
  }
  const at = norm.indexOf(q);
  if (at < 0) return null;
  const start = map[at];
  const end = map[at + q.length - 1] + 1;
  return [src.slice(0, start), src.slice(start, end), src.slice(end)];
}
