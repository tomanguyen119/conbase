import { describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { WidgetView } from '../modules/studio/dashboard';
import { clearCrossFilter, crossFilter, drillDown, drillUp, emptyBoardState, levelName, widgetPicks } from '../modules/studio/dashboardState';
import type { ModelDimension, SemanticColumn, SemanticResult, WidgetRun } from '../types/studio';

const col = (over: Partial<SemanticColumn>): SemanticColumn => ({ key: 'k', kind: 'MEASURE', code: 'C', label: 'L', dataType: 'MONEY', unit: 'MONEY', decimals: 0, bucket: null, ...over });
const byCostCode: SemanticResult = {
  columns: [col({ key: 'COST_CODE', kind: 'DIMENSION', code: 'COST_CODE', label: 'Mã chi phí', unit: null, dataType: 'STRING' }),
    col({ key: 'COST_CODE__label', kind: 'LABEL', code: 'COST_CODE', label: 'Mã chi phí – tên', unit: null, dataType: 'STRING' }),
    col({ key: 'COST_COMMITTED', code: 'COST_COMMITTED', label: 'Chi phí cam kết' })],
  rows: [['CC1', 'Bê tông móng', 60_000_000], [null, null, 6_000_000]],
  totals: null, truncated: false, limit: 50, totalRows: 2, lineage: [], warnings: [], subQueries: 1, durationMs: 3,
} as unknown as SemanticResult;
const dims = [
  { dimensionCode: 'PROJECT', displayName: 'Công trình / dự án', dimensionType: 'ATTRIBUTE', isActive: true },
  { dimensionCode: 'COST_CODE', displayName: 'Mã chi phí', dimensionType: 'ATTRIBUTE', isActive: true },
  { dimensionCode: 'TIME', displayName: 'Thời gian', dimensionType: 'TIME', isActive: true },
] as unknown as ModelDimension[];
const widget = (over: Partial<WidgetRun>): WidgetRun => ({
  id: 'w', type: 'TABLE', title: 'Theo mã chi phí', span: 6, dimension: { dimension: 'COST_CODE' }, next: null, drillLevel: 0, trail: [], crossFilter: true,
  drillThrough: null, result: byCostCode, error: null, denied: false, notes: [], ...over,
});
const actions = () => ({ picked: null as number | null, onPick: vi.fn(), onCrossFilter: vi.fn(), onClearSelection: vi.fn(), onDrill: vi.fn(), onUp: vi.fn(), onDrillThrough: vi.fn() });

describe('dashboard state', () => {
  it('keeps one cross-filter per widget and drops a widget’s own filter when it drills', () => {
    let s = crossFilter(emptyBoardState, 'proj', { key: 'DA-1', label: 'A' });
    s = crossFilter(s, 'proj', { key: 'DA-2', label: 'B' });
    s = crossFilter(s, 'time', { key: '2026-01-01' });
    expect(s.selections.map(x => [x.widgetId, x.key])).toEqual([['proj', 'DA-2'], ['time', '2026-01-01']]);
    s = drillDown(s, 'proj', { key: 'DA-2' });
    expect(s.selections.map(x => x.widgetId)).toEqual(['time']);
    expect(s.drill.proj).toEqual([{ key: 'DA-2' }]);
    s = drillDown(s, 'proj', { key: null, label: '(trống)' });
    expect(drillUp(s, 'proj').drill.proj).toEqual([{ key: 'DA-2' }]);
    expect(drillUp(drillUp(s, 'proj'), 'proj').drill.proj).toBeUndefined();
    expect(clearCrossFilter(s, 'time').selections).toEqual([]);
  });

  it('picks keep the server key (null for “no value”) and a readable label', () => {
    expect(widgetPicks(byCostCode)).toEqual([{ key: 'CC1', label: 'CC1 – Bê tông móng' }, { key: null, label: '(trống)' }]);
    expect(levelName({ dimension: 'TIME', bucket: 'QUARTER' }, dims)).toBe('Thời gian (quý)');
  });
});

describe('dashboard widget', () => {
  it('offers cross-filter, drill-down and drill-through from the keyboard-accessible picker', () => {
    const a = actions();
    const { rerender } = render(<WidgetView w={widget({ next: { dimension: 'TIME', bucket: 'MONTH' }, drillThrough: { reportId: 7, reportName: 'Chi tiết', parameter: 'MA', op: 'EQ' } })} dims={dims} actions={a} />);
    expect((screen.getByRole('button', { name: 'Lọc các widget khác' }) as HTMLButtonElement).disabled).toBe(true);
    fireEvent.change(screen.getByLabelText('Chọn giá trị – Theo mã chi phí'), { target: { value: '1' } });
    expect(a.onPick).toHaveBeenCalledWith(1);
    a.picked = 1;
    rerender(<WidgetView w={widget({ next: { dimension: 'TIME', bucket: 'MONTH' }, drillThrough: { reportId: 7, reportName: 'Chi tiết', parameter: 'MA', op: 'EQ' } })} dims={dims} actions={a} />);
    fireEvent.click(screen.getByRole('button', { name: 'Lọc các widget khác' }));
    expect(a.onCrossFilter).toHaveBeenCalledWith({ key: null, label: '(trống)' });
    fireEvent.click(screen.getByRole('button', { name: 'Đi sâu: Thời gian (tháng)' }));
    expect(a.onDrill).toHaveBeenCalledWith({ key: null, label: '(trống)' });
    // an empty key cannot be passed to a report parameter
    expect((screen.getByRole('button', { name: 'Mở “Chi tiết”' }) as HTMLButtonElement).disabled).toBe(true);
  });

  it('shows the drill trail and filters that do not apply, and never numbers of a denied widget', () => {
    const a = actions();
    render(<WidgetView w={widget({ drillLevel: 1, trail: [{ dimension: 'PROJECT', bucket: null, key: 'DA-1', label: 'Nhà A' }], notes: ['Lọc chéo theo “Mã chi phí” không áp dụng cho chỉ số của widget này.'] })} dims={dims} actions={a} />);
    expect(screen.getByText('Công trình / dự án: Nhà A')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Lên một mức' }));
    expect(a.onUp).toHaveBeenCalled();
    expect(screen.getByTestId('widget-note').textContent).toContain('không áp dụng');

    render(<WidgetView w={widget({ id: 'pay', type: 'KPI', title: 'Công nợ', denied: true, error: 'Bạn không có quyền xem dữ liệu “Công nợ phải trả”.', result: null })} dims={dims} actions={a} />);
    expect(screen.getByText(/Không có quyền/)).toBeTruthy();
    expect(screen.queryByTestId('kpi-pay')).toBeNull();
    expect(screen.queryByLabelText('Chọn giá trị – Công nợ')).toBeNull();
  });
});
