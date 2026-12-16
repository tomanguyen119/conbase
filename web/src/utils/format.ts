const vnd = new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 0 });
const pct = new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 1 });
/** Quantities and factors keep their decimals (0,5 tấn; 1 bao = 0,025 tấn) – only money is shown in whole đồng. */
const qty = new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 6 });

export const fmtMoney = (v: number | null | undefined, currency = 'VND') => (v == null ? '—' : `${vnd.format(v)} ${currency === 'VND' ? '₫' : currency}`);
export const fmtNumber = (v: number | null | undefined) => (v == null ? '—' : qty.format(v));
export const fmtPercent = (v: number | null | undefined) => (v == null ? '—' : `${pct.format(v)}%`);

/** Compact money for KPI tiles: 12,5 tỷ / 850 tr. */
export function fmtCompactMoney(v: number | null | undefined): string {
  if (v == null) return '—';
  const abs = Math.abs(v);
  if (abs >= 1e9) return `${pct.format(v / 1e9)} tỷ`;
  if (abs >= 1e6) return `${pct.format(v / 1e6)} tr`;
  return vnd.format(v);
}

/** DateOnly "2026-03-01" or ISO datetime → dd/MM/yyyy (no timezone shift for DateOnly). */
export function fmtDate(v: string | null | undefined): string {
  if (!v) return '—';
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(v);
  if (m) return `${m[3]}/${m[2]}/${m[1]}`;
  const d = new Date(v);
  return Number.isNaN(d.getTime()) ? '—' : d.toLocaleDateString('vi-VN', { day: '2-digit', month: '2-digit', year: 'numeric' });
}
export function fmtDateTime(v: string | null | undefined): string {
  if (!v) return '—';
  const d = new Date(v);
  return Number.isNaN(d.getTime()) ? '—' : d.toLocaleString('vi-VN', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' });
}
export function fmtFileSize(b: number | null | undefined): string {
  if (b == null) return '—';
  if (b < 1024) return `${b} B`;
  if (b < 1024 * 1024) return `${(b / 1024).toFixed(1)} KB`;
  return `${(b / 1024 / 1024).toFixed(1)} MB`;
}
/** Parses user-typed Vietnamese-formatted numbers ("1.250.000" or "1250000,5"). Returns null for empty/invalid. */
export function parseNumber(s: string): number | null {
  const t = s.trim().replace(/\s/g, '').replace(/\./g, '').replace(',', '.');
  if (t === '') return null;
  const n = Number(t);
  return Number.isFinite(n) ? n : null;
}
export const initials = (name: string) => name.split(/\s+/).filter(Boolean).slice(-2).map(w => w[0]!.toUpperCase()).join('');
