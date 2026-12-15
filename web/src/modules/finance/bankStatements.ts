import type { StatementColumnMap } from '../../types/finance';

/** The column fields a user can correct, in display order. */
export const MAP_FIELDS: { key: keyof Omit<StatementColumnMap, 'headerRow'>; label: string }[] = [
  { key: 'dateColumn', label: 'Ngày giao dịch' },
  { key: 'creditColumn', label: 'Tiền vào (ghi có)' },
  { key: 'debitColumn', label: 'Tiền ra (ghi nợ)' },
  { key: 'amountColumn', label: 'Số tiền có dấu (âm = tiền ra)' },
  { key: 'referenceColumn', label: 'Số tham chiếu' },
  { key: 'descriptionColumn', label: 'Nội dung' },
  { key: 'counterpartyNameColumn', label: 'Tên người chuyển / nhận' },
  { key: 'counterpartyAccountColumn', label: 'Tài khoản đối ứng' },
  { key: 'balanceColumn', label: 'Số dư (để đối chiếu cuối kỳ)' },
];

/** Excel column letter of a zero-based index (0 → A, 26 → AA). */
export function columnLetter(i: number): string {
  let s = '';
  for (let n = i + 1; n > 0; n = Math.floor((n - 1) / 26)) s = String.fromCharCode(65 + ((n - 1) % 26)) + s;
  return s;
}

/** Choices for a column select: "C – Số tiền ghi có"; empty headers still selectable by letter. */
export function columnOptions(headers: string[], min = 0): { value: number; label: string }[] {
  const n = Math.max(headers.length, min);
  return Array.from({ length: n }, (_, i) => ({ value: i, label: headers[i]?.trim() ? `${columnLetter(i)} – ${headers[i].trim()}` : `Cột ${columnLetter(i)}` }));
}

/** Problems of a column map the user edited (same rules as the server), keyed by field; empty = OK. */
export function mapErrors(m: StatementColumnMap): Partial<Record<keyof StatementColumnMap | 'money', string>> {
  const e: Partial<Record<keyof StatementColumnMap | 'money', string>> = {};
  if (!Number.isInteger(m.headerRow) || m.headerRow < 1) e.headerRow = 'Dòng tiêu đề phải ≥ 1.';
  const two = m.creditColumn != null || m.debitColumn != null;
  if (!two && m.amountColumn == null) e.money = 'Chọn cột tiền vào / tiền ra, hoặc một cột số tiền có dấu.';
  else if (two && m.amountColumn != null) e.money = 'Chọn hoặc cột số tiền có dấu, hoặc cột tiền vào / tiền ra – không chọn cả hai.';
  const used = MAP_FIELDS.map(f => m[f.key]).filter((v): v is number => v != null);
  if (new Set(used).size !== used.length) e.money ??= 'Mỗi cột chỉ dùng cho một mục.';
  return e;
}

/** Signed amount for display: + for money in, − for money out. */
export const signedAmount = (direction: string, amount: number) => (direction === 'IN' ? amount : -amount);

/** File types the import accepts (Excel 2007+/97-2003, CSV, MT940 SWIFT text). */
export const STATEMENT_ACCEPT = '.xlsx,.xls,.csv,.sta,.mt940,.940,.txt';
const MT940_EXT = ['.sta', '.mt940', '.940', '.txt'];
/** True for an MT940 file name: such files carry fixed fields, so there are no columns to choose. */
export const isMt940Name = (name: string) => MT940_EXT.some(x => name.toLowerCase().endsWith(x));

export const statementFormatLabel: Record<string, string> = { XLSX: 'Excel', XLS: 'Excel 97-2003', CSV: 'CSV', MT940: 'MT940', API: 'API ngân hàng', WEBHOOK: 'Webhook SePay' };

/** The address SePay must call: this site's own origin + the webhook path (the API is served from the same origin). */
export const webhookUrl = (path = '/api/integrations/sepay/webhook', origin = window.location.origin) => `${origin.replace(/\/+$/, '')}${path}`;

/** scheme://host:port of a URL (lower case); the secret belongs to this origin, a path change keeps it. */
export function origin(url: string): string {
  try { return url.trim() ? new URL(url.trim()).origin.toLowerCase() : ''; } catch { return url.trim().toLowerCase(); }
}

export interface ConnectionForm {
  providerCode: string; baseUrl: string; clientId: string; secret: string; syncIntervalMinutes: string; lookbackDays: string; isActive: boolean;
}

/**
 * Client check of a bank connection, mirroring the server: provider chosen; https base URL when the provider needs one; the secret is required when
 * none is stored yet or when the provider / server address changes (the old secret is never sent to another server); interval 60–10080 minutes or
 * empty (manual only); look-back 0–31 days.
 */
export function connectionErrors(f: ConnectionForm, p: { needsBaseUrl: boolean; needsSecret: boolean } | undefined,
  saved: { providerCode: string; baseUrl: string | null; hasSecret: boolean } | null): Record<string, string> {
  const e: Record<string, string> = {};
  if (!p) e.providerCode = 'Chọn chuẩn kết nối.';
  const url = f.baseUrl.trim();
  if (p?.needsBaseUrl) {
    if (!url) e.baseUrl = 'Nhập địa chỉ API của ngân hàng.';
    else if (!/^https:\/\/[^\s/]+/i.test(url)) e.baseUrl = 'Địa chỉ phải bắt đầu bằng https://';
    else if (url.length > 500) e.baseUrl = 'Tối đa 500 ký tự.';
  }
  const audienceChanged = !!saved && (saved.providerCode !== f.providerCode || origin(saved.baseUrl ?? '') !== origin(url));
  if (p?.needsSecret && !f.secret && (!saved?.hasSecret || audienceChanged))
    e.secret = audienceChanged ? 'Đổi máy chủ / chuẩn kết nối thì phải nhập lại khóa bí mật.' : 'Nhập khóa bí mật (API key / token) do ngân hàng cấp.';
  if (f.clientId.length > 200) e.clientId = 'Tối đa 200 ký tự.';
  if (f.syncIntervalMinutes.trim()) {
    const n = Number(f.syncIntervalMinutes);
    if (!Number.isInteger(n) || n < 60 || n > 10080) e.syncIntervalMinutes = 'Từ 60 đến 10.080 phút (7 ngày), hoặc để trống để chỉ lấy khi bấm.';
  }
  const lb = Number(f.lookbackDays);
  if (!f.lookbackDays.trim() || !Number.isInteger(lb) || lb < 0 || lb > 31) e.lookbackDays = 'Từ 0 đến 31 ngày.';
  return e;
}
