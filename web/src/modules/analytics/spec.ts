import type { Cell, DataSourceDto, FieldDto, QueryResult, QuerySpec, ReportVisual, ResultColumn } from '../../types/analytics';
import { fmtNumber } from '../../utils/format';

export const aggregateLabel: Record<string, string> = { SUM: 'Tổng', AVG: 'Trung bình', MIN: 'Nhỏ nhất', MAX: 'Lớn nhất', COUNT: 'Đếm', COUNT_DISTINCT: 'Đếm khác nhau' };
export const bucketLabel: Record<string, string> = { DAY: 'Theo ngày', MONTH: 'Theo tháng', QUARTER: 'Theo quý', YEAR: 'Theo năm' };
export const opLabel: Record<string, string> = {
  EQ: 'bằng', NE: 'khác', GT: 'lớn hơn', GTE: 'từ (≥)', LT: 'nhỏ hơn', LTE: 'đến (≤)', IN: 'thuộc danh sách', NOT_IN: 'không thuộc danh sách',
  CONTAINS: 'chứa', STARTS_WITH: 'bắt đầu bằng', BETWEEN: 'trong khoảng', IS_NULL: 'để trống', NOT_NULL: 'có giá trị', LAST_DAYS: 'trong N ngày gần đây',
  THIS_MONTH: 'trong tháng này', THIS_YEAR: 'trong năm nay',
};
export const visualLabel: Record<string, string> = {
  TABLE: 'Bảng', KPI: 'Chỉ số (KPI)', PROGRESS: 'Tiến độ so với mục tiêu', BAR: 'Cột', LINE: 'Đường', AREA: 'Vùng', PIE: 'Tròn', DONUT: 'Vành khuyên',
};
export const VISUALS = ['TABLE', 'BAR', 'LINE', 'AREA', 'PIE', 'DONUT', 'KPI', 'PROGRESS'] as const;

/** Allowed filter operators per data type (mirror of FilterOps.For on the server, which validates again). */
export function opsFor(dataType: string): string[] {
  switch (dataType) {
    case 'STRING': return ['EQ', 'NE', 'IN', 'NOT_IN', 'CONTAINS', 'STARTS_WITH', 'IS_NULL', 'NOT_NULL'];
    case 'NUMBER': case 'MONEY': return ['EQ', 'NE', 'GT', 'GTE', 'LT', 'LTE', 'BETWEEN', 'IN', 'IS_NULL', 'NOT_NULL'];
    case 'DATE': case 'DATETIME': return ['EQ', 'GT', 'GTE', 'LT', 'LTE', 'BETWEEN', 'LAST_DAYS', 'THIS_MONTH', 'THIS_YEAR', 'IS_NULL', 'NOT_NULL'];
    case 'BOOL': return ['EQ', 'NE'];
    default: return [];
  }
}
export const opArity = (op: string): 0 | 1 | 2 | 'list' =>
  ['IS_NULL', 'NOT_NULL', 'THIS_MONTH', 'THIS_YEAR'].includes(op) ? 0 : op === 'BETWEEN' ? 2 : op === 'IN' || op === 'NOT_IN' ? 'list' : 1;

export const fieldOf = (source: DataSourceDto | undefined, code: string): FieldDto | undefined => source?.fields.find(f => f.fieldCode === code);

export function columnTitle(source: DataSourceDto | undefined, c: { field: string; aggregate?: string | null; bucket?: string | null; label?: string | null }) {
  if (c.label) return c.label;
  const name = c.field === '*' ? 'Số dòng' : fieldOf(source, c.field)?.displayName ?? c.field;
  if (c.aggregate) return c.field === '*' ? 'Số dòng' : `${aggregateLabel[c.aggregate] ?? c.aggregate} ${name.toLowerCase()}`;
  if (c.bucket) return `${name} (${(bucketLabel[c.bucket] ?? c.bucket).toLowerCase()})`;
  return name;
}

/** Client-side mirror of the server rules, so the designer explains a problem before the request (the server still decides). */
export function specProblems(source: DataSourceDto | undefined, spec: QuerySpec): string[] {
  const out: string[] = [];
  if (!source) return ['Chọn nguồn dữ liệu.'];
  if (spec.columns.length === 0) out.push('Thêm ít nhất một cột.');
  const grouped = spec.columns.some(c => c.aggregate);
  for (const c of spec.columns) {
    if (c.field === '*') { if (c.aggregate !== 'COUNT') out.push('“Số dòng” chỉ dùng với phép Đếm.'); continue; }
    const f = fieldOf(source, c.field);
    if (!f) { out.push(`Trường “${c.field}” không có trong nguồn.`); continue; }
    if (grouped && !c.aggregate && !f.groupable) out.push(`“${f.displayName}” không nhóm được – chọn phép gộp cho cột này.`);
  }
  for (const flt of spec.filters ?? []) {
    const ar = opArity(flt.op);
    if (ar === 1 && !flt.value) out.push(`Nhập giá trị lọc cho “${fieldOf(source, flt.field)?.displayName ?? flt.field}”.`);
    if (ar === 2 && (!flt.value || !flt.value2)) out.push('Nhập đủ hai giá trị cho điều kiện “trong khoảng”.');
    if (ar === 'list' && !(flt.values ?? []).length) out.push('Nhập ít nhất một giá trị cho danh sách.');
  }
  return out;
}

export function isNumeric(c: ResultColumn) { return c.aggregate != null || c.dataType === 'NUMBER' || c.dataType === 'MONEY'; }

/** Label column = first non-numeric column; values = numeric (aggregated first) columns, unless the visual says otherwise. */
export function chartColumns(result: QueryResult, visual: ReportVisual | null | undefined) {
  const cols = result.columns;
  const label = visual?.labelColumn ?? cols.findIndex(c => !isNumeric(c));
  const values = visual?.valueColumns?.length ? visual.valueColumns : cols.map((c, i) => (isNumeric(c) && i !== label ? i : -1)).filter(i => i >= 0);
  return { label: label >= 0 ? label : null, values };
}

export function formatCell(v: Cell, c: ResultColumn): string {
  if (v == null || v === '') return '—';
  if (typeof v === 'boolean') return v ? 'Có' : 'Không';
  if (typeof v === 'number') return fmtNumber(c.aggregate === 'AVG' || c.dataType === 'NUMBER' ? Math.round(v * 100) / 100 : v);
  if (c.dataType === 'DATE' || c.bucket) {
    const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(v);
    if (m) {
      if (c.bucket === 'YEAR') return m[1];
      if (c.bucket === 'QUARTER') return `Q${Math.floor((+m[2] - 1) / 3) + 1}/${m[1]}`;
      if (c.bucket === 'MONTH') return `${m[2]}/${m[1]}`;
      return `${m[3]}/${m[2]}/${m[1]}`;
    }
  }
  return String(v);
}

export const toNumber = (v: Cell) => (typeof v === 'number' ? v : typeof v === 'string' && v.trim() !== '' && !Number.isNaN(+v) ? +v : 0);

/** Validated categorical palette, assigned in fixed slot order (never cycled; >8 series fold into "Khác"). */
export const SERIES = ['#2563eb', '#f47230', '#00b894', '#f2a600', '#ee7fac', '#008a17', '#6a4ce2', '#ec4647'];
