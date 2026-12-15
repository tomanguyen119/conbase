import type { TenderHistoryDto } from '../../types/commercial';
import { tenderStatus } from '../../utils/labels';

const label = (s: string | null) => (s ? tenderStatus[s]?.label ?? s : null);

/** "Đang chuẩn bị → Chờ duyệt giá"; the first row of a package (no previous status) is "Tạo gói thầu". Backfilled rows say so. */
export function historyTitle(h: Pick<TenderHistoryDto, 'fromStatus' | 'toStatus' | 'isBackfill'>) {
  if (h.isBackfill) return h.toStatus === 'PREPARING' ? 'Tạo gói thầu' : `${label(h.toStatus)} (ghi nhận lại khi nâng cấp)`;
  if (!h.fromStatus) return 'Tạo gói thầu';
  if (h.fromStatus === 'PRICE_APPROVAL' && h.toStatus === 'PREPARING') return 'Kết thúc trình giá';
  return `${label(h.fromStatus)} → ${label(h.toStatus)}`;
}

/** Our price vs the winner's: "+10 % so với đơn vị trúng" / "−3,5 %". */
export function gapText(gapPct: number | null) {
  if (gapPct == null) return null;
  const v = new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 2 }).format(Math.abs(gapPct));
  return gapPct === 0 ? 'Bằng giá đơn vị trúng' : `${gapPct > 0 ? 'Cao hơn' : 'Thấp hơn'} ${v}% so với đơn vị trúng`;
}

/** Default period: the last 12 months up to today (yyyy-mm-dd). */
export function lastTwelveMonths(today: string) {
  const [y, m, d] = today.split('-').map(Number);
  const from = new Date(Date.UTC(y - 1, m - 1, d));
  return { from: from.toISOString().slice(0, 10), to: today };
}
