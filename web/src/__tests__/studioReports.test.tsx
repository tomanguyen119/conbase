import { describe, expect, it } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import { MatrixTable, SectionView } from '../modules/studio/report';
import { defaultParamValues } from '../modules/studio/format';
import type { MatrixResult, SectionRun, SemanticColumn } from '../types/studio';

const col = (over: Partial<SemanticColumn>): SemanticColumn => ({ key: 'k', kind: 'MEASURE', code: 'C', label: 'L', dataType: 'MONEY', unit: 'MONEY', decimals: 0, bucket: null, ...over });
const matrix: MatrixResult = {
  rowColumns: [col({ key: 'PROJECT', kind: 'DIMENSION', code: 'PROJECT', label: 'Dự án', unit: null })],
  column: col({ key: 'COST_CODE', kind: 'DIMENSION', code: 'COST_CODE', label: 'Mã chi phí', unit: null }),
  columnKeys: [{ key: null, label: null }, { key: 'CC1', label: 'Kết cấu thép' }],
  measures: [col({ key: 'COST_COMMITTED', code: 'COST_COMMITTED', label: 'Chi phí cam kết' })],
  rows: [{ headers: ['P1'], cells: [[1_500_000], [120_000_000]], total: [121_500_000] }, { headers: ['P2'], cells: [null, [10_000_000]], total: [10_000_000] }],
  columnTotals: [[1_500_000], [130_000_000]], grandTotal: [131_500_000], lineage: [], warnings: [], truncated: false,
};

describe('studio report rendering', () => {
  it('shows server totals for rows, columns and overall; empty combinations stay blank', () => {
    render(<MatrixTable m={matrix} testId="mx" />);
    const t = screen.getByTestId('mx');
    expect(within(t).getByText('(trống)')).toBeTruthy();
    expect(within(t).getByText('Kết cấu thép')).toBeTruthy();
    const rows = within(t).getAllByRole('row');
    expect(rows[1]!.textContent).toContain('121.500.000');
    expect(within(rows[2]!).getAllByRole('cell')[0]!.textContent).toBe('');
    expect(rows.at(-1)!.textContent).toContain('131.500.000');
  });

  it('never shows numbers of a section the reader may not see', () => {
    const s: SectionRun = { id: 'pay', type: 'KPI', title: 'Công nợ', width: 'FULL', chart: null, text: null, result: null, matrix: null, error: 'Bạn không có quyền xem dữ liệu “Công nợ phải trả”.', denied: true };
    render(<SectionView s={s} />);
    expect(screen.getByText(/Không có quyền/)).toBeTruthy();
    expect(screen.queryByTestId('kpi-pay')).toBeNull();
  });

  it('renders text sections as plain text, never as HTML', () => {
    const s: SectionRun = { id: 't', type: 'TEXT', title: 'Ghi chú', width: 'FULL', chart: null, text: '<b>đậm</b>', result: null, matrix: null, error: null, denied: false };
    const { container } = render(<SectionView s={s} />);
    expect(container.querySelector('b')).toBeNull();
    expect(screen.getByText('<b>đậm</b>')).toBeTruthy();
  });

  it('starts the reader from the author defaults', () => {
    expect(defaultParamValues([{ code: 'DU_AN', label: 'Dự án', dimension: 'PROJECT', op: 'IN', required: true, defaultValues: ['P1'] }]))
      .toEqual({ DU_AN: { value: null, value2: null, values: ['P1'] } });
  });
});
