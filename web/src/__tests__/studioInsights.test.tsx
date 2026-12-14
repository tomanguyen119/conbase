import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import InsightsPage from '../pages/studio/InsightsPage';
import { InsightView } from '../modules/studio/insight';
import { WidgetView } from '../modules/studio/dashboard';
import { studioApi } from '../services/studioApi';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { InsightResult, ModelMeasure, SemanticModelDto, WidgetRun } from '../types/studio';

const me = (permissions: string[]): Me => ({ userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });

const measure = (code: string, name: string, dims: string[]): ModelMeasure => ({
  id: code.length, measureCode: code, displayName: name, description: '', kind: 'BASE', sourceCode: 'LEDGER', sourceName: 'Sổ chi phí', fieldCode: 'amount', fieldName: 'Số tiền',
  aggregate: 'SUM', filters: [], expression: null, references: [], unit: 'MONEY', decimalPlaces: 0, nullRule: 'ZERO', scopeNote: null, ownerName: null, version: 1, status: 'ACTIVE',
  isSystem: true, accessible: true, sensitive: false, dimensions: dims, rowVersion: 'A', updatedAt: null,
});
const model: SemanticModelDto = {
  sources: [], relationships: [], functions: [], capabilities: { manageModel: false, manageFields: false, viewSensitive: false, technical: false },
  measures: [measure('COST_ACTUAL', 'Chi phí thực tế', ['PROJECT', 'TIME']), measure('AVG_PURCHASE_PRICE', 'Đơn giá mua bình quân', ['PARTNER', 'MATERIAL', 'TIME'])],
  dimensions: [
    { id: 1, dimensionCode: 'PROJECT', displayName: 'Dự án', description: null, dimensionType: 'ATTRIBUTE', homeSource: null, hierarchy: null, isSystem: true, isActive: true, bindings: [] },
    { id: 2, dimensionCode: 'PARTNER', displayName: 'Đối tác', description: null, dimensionType: 'ATTRIBUTE', homeSource: null, hierarchy: null, isSystem: true, isActive: true, bindings: [] },
    { id: 3, dimensionCode: 'MATERIAL', displayName: 'Vật tư', description: null, dimensionType: 'ATTRIBUTE', homeSource: null, hierarchy: null, isSystem: true, isActive: true, bindings: [] },
    { id: 4, dimensionCode: 'TIME', displayName: 'Thời gian', description: null, dimensionType: 'TIME', homeSource: null, hierarchy: null, isSystem: true, isActive: true, bindings: [] },
  ],
};

const base: InsightResult = {
  runId: 7, kind: 'FORECAST', status: 'OK', title: 'Dự báo Chi phí thực tế', runAt: '2026-12-14T02:00:00Z', measureCode: 'COST_ACTUAL', measureName: 'Chi phí thực tế',
  unit: 'MONEY', decimals: 0, forecast: null, anomalies: null, variance: null, cross: null, findings: [], recommendations: [], summary: '', narrative: null, warnings: [],
  denied: [], lineage: [],
};
const forecast: InsightResult = {
  ...base, summary: 'Xu hướng tăng.',
  forecast: {
    method: 'Hồi quy tuyến tính', trend: 'UP', slopePerMonth: 10_000_000, rSquared: 1, usedMonths: 6, forecastTotal: 300_000_000, reliable: true,
    points: [
      { period: '10/2026', kind: 'ACTUAL', actual: 60_000_000, forecast: 60_000_000, low80: null, high80: null, low95: null, high95: null },
      { period: '11/2026', kind: 'ACTUAL', actual: 70_000_000, forecast: 70_000_000, low80: null, high80: null, low95: null, high95: null },
      { period: '12/2026', kind: 'PARTIAL', actual: 20_000_000, forecast: 80_000_000, low80: 75_000_000, high80: 85_000_000, low95: 72_000_000, high95: 88_000_000 },
      { period: '01/2027', kind: 'FORECAST', actual: null, forecast: 90_000_000, low80: 84_000_000, high80: 96_000_000, low95: 80_000_000, high95: 100_000_000 },
    ],
  },
  findings: [{ id: 'F3', severity: 'INFO', text: 'DỰ BÁO (không phải số thực tế): 3 tháng tới khoảng 300.000.000.' }],
};

function wrap(ui: React.ReactNode) {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter><Routes><Route path="*" element={ui} /></Routes></MemoryRouter></QueryClientProvider>);
}

beforeEach(() => vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} }));
afterEach(() => vi.restoreAllMocks());

describe('insight result', () => {
  it('labels forecast numbers as a forecast and keeps actual and forecast apart in the table view', () => {
    wrap(<InsightView r={forecast} />);
    expect(screen.getByText('Dự báo – không phải số thực tế')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Xem bảng số liệu' }));
    const rows = within(screen.getByTestId('forecast-table')).getAllByRole('row');
    expect(rows[1].textContent).toContain('Thực tế');
    expect(rows[1].textContent).toContain('60.000.000');
    expect(rows[3].textContent).toContain('Chưa đủ tháng');
    expect(within(rows[4]).getByText('Dự báo')).toBeTruthy();
    expect(rows[4].textContent).toContain('84.000.000 – 96.000.000');
    expect(rows[4].textContent).not.toContain('Thực tế');
  });

  it('shows insufficient data instead of numbers, denied measures and grounded AI points with their facts', () => {
    wrap(<InsightView r={{
      ...base, kind: 'CROSS_MODULE', status: 'OK', denied: ['Công nợ phải trả quá hạn'],
      cross: { dimension: 'PROJECT', dimensionLabel: 'Dự án', measures: [{ code: 'COST_COMMITTED', name: 'Chi phí cam kết', unit: 'MONEY', decimals: 0 }],
        rows: [{ key: 'DA-A', label: 'DA-A · Nhà xưởng', values: [86_000_000], worst: 'CRITICAL' }], totals: [86_000_000], truncated: false },
      recommendations: [{ id: 'R1', code: 'COMMITTED_OVER_BUDGET', severity: 'CRITICAL', memberKey: 'DA-A', memberLabel: 'DA-A · Nhà xưởng', title: 'Chi phí cam kết vượt ngân sách',
        detail: 'Cam kết 86.000.000 vượt ngân sách 80.000.000.', action: 'Rà soát hợp đồng/đơn hàng trước khi duyệt thêm.', link: '/budgets',
        evidence: [{ measureCode: 'COST_COMMITTED', name: 'Chi phí cam kết', value: 86_000_000, text: 'Chi phí cam kết: 86.000.000' }] }],
      narrative: { status: 'OK', message: 'Đã bỏ 1 ý không có căn cứ.', summary: 'Một dự án vượt ngân sách.', points: [{ text: 'DA-A cần rà soát.', facts: ['R1'] }], model: 'm' },
    }} />);
    expect(screen.getByText(/Không có quyền với: Công nợ phải trả quá hạn/)).toBeTruthy();
    expect(within(screen.getByTestId('cross-table')).getByText('86.000.000')).toBeTruthy();
    const rec = within(screen.getByTestId('recommendations'));
    expect(rec.getByText('Nghiêm trọng')).toBeTruthy();
    expect(rec.getByRole('link', { name: /Mở phân hệ/ }).getAttribute('href')).toBe('/budgets');
    const n = within(screen.getByTestId('insight-narrative'));
    expect(n.getByText('[R1]')).toBeTruthy();
    expect(n.getByText(/Đã bỏ 1 ý/)).toBeTruthy();
  });

  it('never draws a forecast when the history is too short', () => {
    wrap(<InsightView r={{ ...forecast, status: 'INSUFFICIENT', summary: 'Chỉ có 2 tháng có dữ liệu – chưa đủ để dự báo.' }} />);
    expect(screen.getByText(/chưa đủ để dự báo/)).toBeTruthy();
    expect(screen.queryByTestId('forecast-view')).toBeNull();
  });

  it('renders an analysis widget on a dashboard', () => {
    const w: WidgetRun = { id: 'f', type: 'INSIGHT', title: 'Dự báo chi phí', span: 6, dimension: null, next: null, drillLevel: 0, trail: [], crossFilter: false, drillThrough: null,
      result: null, error: null, denied: false, notes: ['Bộ lọc thời gian của dashboard không áp dụng.'], insight: forecast };
    wrap(<WidgetView w={w} dims={model.dimensions} />);
    expect(within(screen.getByTestId('widget-f')).getByTestId('forecast-view')).toBeTruthy();
    expect(screen.getByTestId('widget-note').textContent).toContain('không áp dụng');
  });
});

describe('insights page', () => {
  it('sends a peer price anomaly request with the chosen grouping and no AI without the right', async () => {
    useAuth.setState({ me: me([P.rpt.view]) });
    vi.spyOn(studioApi, 'model').mockResolvedValue(model);
    vi.spyOn(studioApi, 'insightHistory').mockResolvedValue([]);
    const analyze = vi.spyOn(studioApi, 'analyzeInsight').mockResolvedValue({
      ...base, kind: 'ANOMALY', measureCode: 'AVG_PURCHASE_PRICE', summary: '1 giá trị bất thường.',
      anomalies: { mode: 'PEERS', evaluated: 4, groups: 1, skippedGroups: 0, method: 'Trung vị & MAD', items: [
        { groupKey: 'XM', groupLabel: 'Xi măng', key: 'NCC-D', label: 'NCC D', value: 150_000, expected: 101_000, deviationPct: 48.5, robustZ: 30, direction: 'HIGH', severity: 'CRITICAL' }] },
    });
    wrap(<InsightsPage />);
    fireEvent.click(await screen.findByRole('tab', { name: 'Bất thường' }));
    fireEvent.change(screen.getByLabelText('Chỉ số'), { target: { value: 'AVG_PURCHASE_PRICE' } });
    fireEvent.change(screen.getByLabelText('Xét theo'), { target: { value: 'PARTNER' } });
    fireEvent.change(screen.getByLabelText(/So sánh trong cùng/), { target: { value: 'MATERIAL' } });
    expect((screen.getByLabelText(/Giải thích bằng AI/) as HTMLInputElement).disabled).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: 'Phân tích' }));
    await waitFor(() => expect(analyze).toHaveBeenCalled());
    expect(analyze.mock.calls[0][0]).toMatchObject({ kind: 'ANOMALY', measure: 'AVG_PURCHASE_PRICE', dimension: 'PARTNER', groupBy: 'MATERIAL', explain: false, months: null });
    const t = within(await screen.findByTestId('anomaly-table'));
    expect(t.getByText('Xi măng')).toBeTruthy();
    expect(t.getByText('+48,5%')).toBeTruthy();
  });
});
