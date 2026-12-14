import { describe, expect, it } from 'vitest';
import { definitionText, formatDimension, formatMeasure, toChartResult } from '../modules/studio/format';
import type { ModelMeasure, SemanticColumn, SemanticResult } from '../types/studio';

const col = (over: Partial<SemanticColumn>): SemanticColumn => ({ key: 'k', kind: 'MEASURE', code: 'C', label: 'L', dataType: 'NUMBER', unit: null, decimals: null, bucket: null, ...over });
const measure = (over: Partial<ModelMeasure>): ModelMeasure => ({
  id: 1, measureCode: 'COST_COMMITTED', displayName: 'Chi phí cam kết', description: 'x', kind: 'BASE', sourceCode: 'COST', sourceName: 'Sổ chi phí dự án',
  fieldCode: 'amount', fieldName: 'Số tiền', aggregate: 'SUM', filters: [], expression: null, references: [], unit: 'MONEY', decimalPlaces: 0, nullRule: 'ZERO',
  scopeNote: null, ownerName: null, version: 1, status: 'ACTIVE', isSystem: true, accessible: true, sensitive: false, dimensions: [], rowVersion: 'AA==', updatedAt: null, ...over,
});

describe('studio formatting', () => {
  it('formats money, percent and counts with the Vietnamese locale', () => {
    expect(formatMeasure(121_500_000, 'MONEY', 0)).toBe('121.500.000');
    expect(formatMeasure(121.5, 'PERCENT', 1)).toBe('121,5%');
    expect(formatMeasure(82, 'PERCENT', 0)).toBe('82%');
    expect(formatMeasure(3, 'COUNT', 0)).toBe('3');
  });

  it('never shows a missing value as zero', () => {
    expect(formatMeasure(null, 'PERCENT', 1)).toBe('—');
    expect(formatMeasure('', 'MONEY', 0)).toBe('—');
    expect(formatMeasure(0, 'MONEY', 0)).toBe('0');
  });

  it('labels time buckets and empty keys', () => {
    expect(formatDimension('2026-11-01', col({ kind: 'DIMENSION', bucket: 'MONTH' }))).toBe('11/2026');
    expect(formatDimension('2026-08-01', col({ kind: 'DIMENSION', bucket: 'QUARTER' }))).toBe('Q3/2026');
    expect(formatDimension('2026-01-01', col({ kind: 'DIMENSION', bucket: 'YEAR' }))).toBe('2026');
    expect(formatDimension(null, col({ kind: 'DIMENSION' }))).toBe('(trống)');
  });

  it('describes how a measure is computed', () => {
    expect(definitionText(measure({}))).toBe('Tổng Số tiền — Sổ chi phí dự án');
    expect(definitionText(measure({ aggregate: 'COUNT', fieldCode: '*', fieldName: null, filters: [{ field: 'status', op: 'IN', values: ['OPEN', 'LATE'] }] })))
      .toBe('Đếm số dòng — Sổ chi phí dự án · status IN OPEN, LATE');
    expect(definitionText(measure({ kind: 'FORMULA', expression: 'PCT([A1], [B1])' }))).toBe('PCT([A1], [B1])');
  });
});

describe('studio chart input', () => {
  const result = (columns: SemanticColumn[], rows: SemanticResult['rows']): SemanticResult =>
    ({ columns, rows, totals: null, truncated: false, limit: 1000, totalRows: rows.length, lineage: [], warnings: [], subQueries: 1, durationMs: 1 });

  it('draws only measures sharing the first unit – one axis, never two scales', () => {
    const r = result([
      col({ key: 'PROJECT', kind: 'DIMENSION', code: 'PROJECT', label: 'Dự án' }),
      col({ key: 'PROJECT__label', kind: 'LABEL', code: 'PROJECT', label: 'Tên' }),
      col({ key: 'A', code: 'COST_COMMITTED', label: 'Cam kết', unit: 'MONEY' }),
      col({ key: 'B', code: 'BUDGET_APPROVED', label: 'Ngân sách', unit: 'MONEY' }),
      col({ key: 'C', code: 'COMMITTED_VS_BUDGET_PCT', label: 'Tỷ lệ', unit: 'PERCENT' }),
    ], [['P1', 'Nhà xưởng', 66, 80, 82.5], ['P2', null, 10, 0, null]]);
    const chart = toChartResult(r)!;
    expect(chart.skipped).toEqual(['Tỷ lệ']);
    expect(chart.result.columns.map(c => c.label)).toEqual(['Dự án', 'Cam kết', 'Ngân sách']);
    expect(chart.result.rows).toEqual([['Nhà xưởng', 66, 80], ['P2', 10, 0]]);
  });

  it('needs exactly one dimension', () => {
    expect(toChartResult(result([col({ code: 'X', unit: 'MONEY' })], [[1]]))).toBeNull();
  });
});
