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
