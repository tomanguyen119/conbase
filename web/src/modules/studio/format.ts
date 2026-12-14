import type { Cell, ModelMeasure, SemanticColumn, SemanticResult } from '../../types/studio';
import type { QueryResult } from '../../types/analytics';

const nf = (d: number) => new Intl.NumberFormat('vi-VN', { minimumFractionDigits: 0, maximumFractionDigits: d });

export const unitLabel: Record<string, string> = { MONEY: 'Tiền (VND)', PERCENT: 'Phần trăm', COUNT: 'Số lượng', NUMBER: 'Số', DAYS: 'Ngày' };
export const kindLabel: Record<string, string> = { BASE: 'Chỉ số gốc', FORMULA: 'Công thức' };
export const roleLabel: Record<string, string> = { DIMENSION: 'Chiều', MEASURE: 'Số đo', ATTRIBUTE: 'Thuộc tính' };
export const bucketOptions = [['YEAR', 'Năm'], ['QUARTER', 'Quý'], ['MONTH', 'Tháng'], ['DAY', 'Ngày']] as const;

/** A measure value with its unit; an empty value stays visibly empty ("—"), it is never shown as 0. */
export function formatMeasure(v: Cell, unit: string | null, decimals: number | null): string {
  if (v == null || v === '') return '—';
  const n = typeof v === 'number' ? v : Number(v);
  if (!Number.isFinite(n)) return String(v);
  const d = decimals ?? 0;
  if (unit === 'PERCENT') return `${nf(Math.max(d, 1)).format(n)}%`;
  return nf(unit === 'MONEY' ? d : Math.max(d, unit === 'NUMBER' ? 2 : 0)).format(n);
}

export function formatDimension(v: Cell, c: SemanticColumn): string {
  if (v == null || v === '') return '(trống)';
  if (c.bucket && typeof v === 'string') {
    const [y, m, d] = v.split('-');
    if (c.bucket === 'YEAR') return y!;
    if (c.bucket === 'QUARTER') return `Q${Math.floor((Number(m) - 1) / 3) + 1}/${y}`;
    if (c.bucket === 'MONTH') return `${m}/${y}`;
    return `${d}/${m}/${y}`;
  }
  return String(v);
}

export const formatCellOf = (v: Cell, c: SemanticColumn) => (c.kind === 'MEASURE' ? formatMeasure(v, c.unit, c.decimals) : formatDimension(v, c));

/** One readable line for how a base measure is computed: aggregate · field · source (+ fixed filters). */
export function definitionText(m: ModelMeasure): string {
  if (m.kind === 'FORMULA') return m.expression ?? '';
  const agg: Record<string, string> = { SUM: 'Tổng', AVG: 'Trung bình', MIN: 'Nhỏ nhất', MAX: 'Lớn nhất', COUNT: 'Đếm', COUNT_DISTINCT: 'Đếm khác nhau' };
  const field = m.fieldCode === '*' || !m.fieldName ? 'số dòng' : m.fieldName;
  const filters = m.filters.length ? ` · ${m.filters.map(f => `${f.field} ${f.op} ${f.values?.join(', ') ?? f.value ?? ''}`.trim()).join('; ')}` : '';
  return `${agg[m.aggregate ?? ''] ?? m.aggregate} ${field} — ${m.sourceName ?? m.sourceCode}${filters}`;
}

/**
 * Chart input for the shared ResultView: the first dimension (its name when there is one) as the category, measures as series.
 * Only measures with the same unit as the first one are drawn together – one axis, never two scales.
 */
export function toChartResult(r: SemanticResult): { result: QueryResult; skipped: string[] } | null {
  const dims = r.columns.filter(c => c.kind === 'DIMENSION');
  if (dims.length !== 1) return null;
  const dim = dims[0]!;
  const label = r.columns.find(c => c.kind === 'LABEL' && c.code === dim.code) ?? dim;
  const measures = r.columns.filter(c => c.kind === 'MEASURE');
  const unit = measures[0]?.unit;
  const drawn = measures.filter(m => m.unit === unit);
  const li = r.columns.indexOf(label);
  const di = r.columns.indexOf(dim);
  const columns = [
    { key: 'l', field: label.code, label: dim.label, dataType: 'STRING', aggregate: null, bucket: null },
    ...drawn.map(m => ({ key: m.key, field: m.code, label: m.label, dataType: m.unit === 'MONEY' ? 'MONEY' : 'NUMBER', aggregate: 'SUM', bucket: null })),
  ];
  const rows = r.rows.map(row => [
    row[li] == null && li !== di ? formatDimension(row[di] ?? null, dim) : label === dim ? formatDimension(row[di] ?? null, dim) : (row[li] as string),
    ...drawn.map(m => row[r.columns.indexOf(m)] ?? null),
  ]);
  return { result: { columns, rows, truncated: r.truncated, limit: r.limit }, skipped: measures.filter(m => m.unit !== unit).map(m => m.label) };
}
