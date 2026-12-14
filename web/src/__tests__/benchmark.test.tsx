import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { ComparisonTable, ProfileDialog } from '../modules/benchmark/BenchmarkViews';
import { ProjectBenchmarkTab } from '../modules/benchmark/ProjectBenchmarkTab';
import { fmtValue } from '../modules/benchmark/labels';
import { benchmarkApi } from '../services/benchmarkApi';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { CompareResult, DefinitionDto, MetricResult, ProfileDto, ProjectBenchmarkDto } from '../types/benchmark';

const me = (permissions: string[]): Me => ({ userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const mount = (ui: ReactNode) => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);
};
const def = (o: Partial<DefinitionDto>): DefinitionDto => ({
  code: 'COST_PER_M2', metricGroup: 'COST', subject: 'PROJECT', name: 'Chi phí trên m² sàn', definition: 'Chi phí thực tế chia cho diện tích sàn.', formula: 'Tổng chi phí ÷ diện tích sàn',
  unit: 'VND/m²', dataSource: 'fin.ProjectLedger (INCURRED)', dataPeriod: 'Lũy kế đến ngày tính', comparisonCondition: 'Cùng loại công trình và cùng nhóm diện tích sàn', direction: 'LOWER_BETTER',
  requiresArea: true, completedOnly: true, minSample: 3, consentCategory: 'COST', sortOrder: 20, ...o,
});
const metric = (o: Partial<MetricResult>): MetricResult => ({
  definition: def({}), sampleSize: 4, requiredSample: 3, sufficient: true, restricted: false,
  stats: { n: 4, min: 5_000_000, p25: 5_500_000, median: 6_500_000, p75: 7_000_000, max: 8_000_000, mean: 6_500_000 },
  subject: { value: 9_000_000, status: 'VALID', exclusionReason: null, numerator: 9e9, denominator: 1000, sourceCount: 12, percentRank: 100, position: 'WORSE' },
  peers: [], hiddenPeers: 0, excludedCount: 0, excludedReasons: [], industry: null, message: 'Đủ mẫu', ...o,
});
const result = (metrics: MetricResult[], o: Partial<CompareResult> = {}): CompareResult => ({
  dataSetId: 7, asOfDate: '2026-12-14', criteria: { projectTypeCode: 'CIVIL', projectTypeName: 'Dân dụng', areaBand: 'A2', valueBand: null, region: null, startYearFrom: null, startYearTo: null, pricingType: null, deliveryMethod: null },
  projectId: 3, projectCode: 'P1', projectName: 'Dự án 1', candidateProjects: 4, metrics, hiddenGroups: [], notes: [], ...o,
});
const profile = (o: Partial<ProfileDto['project']> = {}): ProfileDto => ({
  project: { id: 3, companyId: 1, projectCode: 'P1', projectName: 'Dự án 1', status: 'ACTIVE', projectTypeCode: 'CIVIL', projectTypeName: 'Dân dụng', grossFloorArea: 2500, floorsAbove: 5,
    floorsBelow: 1, region: 'SOUTH', province: 'TP.HCM', deliveryMethod: 'GENERAL_CONTRACTOR', benchmarkExcluded: false, benchmarkExcludedReason: null, contractValue: 2e10,
    startDate: '2025-01-01', plannedEndDate: '2026-06-30', actualEndDate: null, pricingType: 'LUMP_SUM', ...o },
  areaBand: 'A2', valueBand: 'V2', missing: [], comparable: true,
});

describe('Benchmark helpers', () => {
  it('formats values by unit and never invents a number', () => {
    expect(fmtValue(null, 'VND/m²')).toBe('—');
    expect(fmtValue(6_500_000.4, 'VND/m²')).toMatch(/6\.500\.000 ₫\/m²/);
    expect(fmtValue(12.5, '%')).toMatch(/12,5\s?%/);
    expect(fmtValue(3.456, 'công/m²')).toBe('3,46 công/m²');
  });
});

describe('Comparison table', () => {
  it('shows the insufficient-sample reason instead of statistics', () => {
    const m = metric({ sufficient: false, stats: null, sampleSize: 1, requiredSample: 3, message: 'Không đủ mẫu: có 1 dự án tương đồng có số liệu hợp lệ, cần tối thiểu 3.' });
    mount(<ComparisonTable r={result([m])} showSubject />);
    const row = screen.getByTestId('bmk-row-COST_PER_M2');
    expect(within(row).getByText('Không đủ mẫu')).toBeInTheDocument();
    expect(within(row).getByText(/cần tối thiểu 3/)).toBeInTheDocument();
    expect(within(row).getByText('1/3')).toBeInTheDocument();
    expect(within(row).queryByText(/6\.500\.000/)).toBeNull();
  });

  it('states sample size, position and the metric definition with formula and source', () => {
    mount(<ComparisonTable r={result([metric({})])} showSubject />);
    const row = screen.getByTestId('bmk-row-COST_PER_M2');
    expect(within(row).getByText('Kém hơn nhóm')).toBeInTheDocument();
    expect(within(row).getByText('4/3')).toBeInTheDocument();
    const toggle = within(row).getByRole('button', { name: /Chi phí trên m² sàn/ });
    expect(toggle).toHaveAttribute('aria-expanded', 'false');
    fireEvent.click(toggle);
    expect(toggle).toHaveAttribute('aria-expanded', 'true');
    const detail = screen.getByTestId('bmk-detail-COST_PER_M2');
    expect(within(detail).getByText('Tổng chi phí ÷ diện tích sàn')).toBeInTheDocument();
    expect(within(detail).getByText('fin.ProjectLedger (INCURRED)')).toBeInTheDocument();
    expect(within(detail).getByText('Cùng loại công trình và cùng nhóm diện tích sàn')).toBeInTheDocument();
  });

  it('marks restricted groups and hides extremes when peers are outside the scope', () => {
    const m = metric({ restricted: true, requiredSample: 5, sampleSize: 6, hiddenPeers: 6, stats: { n: 6, min: null, p25: 5e6, median: 6e6, p75: 7e6, max: null, mean: 6e6 } });
    mount(<ComparisonTable r={result([m], { hiddenGroups: ['FINANCIAL'] })} showSubject />);
    fireEvent.click(screen.getByRole('button', { name: /Chi phí trên m² sàn/ }));
    const detail = screen.getByTestId('bmk-detail-COST_PER_M2');
    expect(within(detail).getByText(/chỉ hiện số tổng hợp/)).toBeInTheDocument();
    expect(within(detail).queryByText(/· thấp nhất/)).toBeNull();
  });
});

describe('Profile dialog', () => {
  afterEach(() => vi.restoreAllMocks());
  it('requires a reason to exclude a project and validates numbers before calling the API', async () => {
    const update = vi.spyOn(benchmarkApi, 'updateProfile').mockResolvedValue(profile());
    const onSaved = vi.fn();
    mount(<ProfileDialog open onClose={() => {}} p={profile()} onSaved={onSaved} />);
    fireEvent.change(screen.getByLabelText('Tổng diện tích sàn (m²)'), { target: { value: '-5' } });
    fireEvent.click(screen.getByRole('checkbox', { name: /Loại dự án khỏi benchmark/ }));
    fireEvent.click(screen.getByRole('button', { name: 'Lưu' }));
    expect(await screen.findByText(/Diện tích sàn phải lớn hơn 0/)).toBeInTheDocument();
    expect(screen.getByText('Nhập lý do loại dự án khỏi benchmark.')).toBeInTheDocument();
    expect(update).not.toHaveBeenCalled();
    fireEvent.change(screen.getByLabelText('Tổng diện tích sàn (m²)'), { target: { value: '3200' } });
    fireEvent.change(screen.getByLabelText(/Lý do loại/), { target: { value: 'Công trình đặc thù' } });
    fireEvent.click(screen.getByRole('button', { name: 'Lưu' }));
    await waitFor(() => expect(update).toHaveBeenCalledWith(3, expect.objectContaining({ grossFloorArea: 3200, benchmarkExcluded: true, benchmarkExcludedReason: 'Công trình đặc thù' })));
    expect(onSaved).toHaveBeenCalled();
  });
});

describe('Project benchmark tab', () => {
  beforeEach(() => useAuth.setState({ me: me([P.bmk.view, P.prj.view]) }));
  afterEach(() => vi.restoreAllMocks());
  const dto = (o: Partial<ProjectBenchmarkDto>): ProjectBenchmarkDto => ({ profile: profile(), dataSet: null, comparison: null, notComparableReason: null, costByCode: [], canSeeCost: false, ...o });

  it('explains a missing data set instead of showing numbers, and hides edit/save without rights', async () => {
    vi.spyOn(benchmarkApi, 'project').mockResolvedValue(dto({}));
    vi.spyOn(benchmarkApi, 'definitions').mockRejectedValue(new Error('x'));
    mount(<ProjectBenchmarkTab projectId={3} />);
    expect(await screen.findByText('Chưa có bộ dữ liệu benchmark')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Cập nhật hồ sơ' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Lưu báo cáo' })).toBeNull();
  });

  it('shows why a project is not comparable', async () => {
    useAuth.setState({ me: me([P.bmk.view, P.prj.update, P.bmk.manage]) });
    vi.spyOn(benchmarkApi, 'project').mockResolvedValue(dto({
      dataSet: { id: 7, asOfDate: '2026-12-14', triggerType: 'MANUAL', projectCount: 5, partnerCount: 0, validCount: 40, excludedCount: 10, sharedCount: 0, isCurrent: true, createdAt: '2026-12-14T00:00:00Z', createdByName: 'Admin' },
      notComparableReason: 'Dự án chưa khai báo loại công trình.',
    }));
    vi.spyOn(benchmarkApi, 'definitions').mockRejectedValue(new Error('x'));
    mount(<ProjectBenchmarkTab projectId={3} />);
    expect(await screen.findByText('Dự án chưa khai báo loại công trình.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Cập nhật hồ sơ' })).toBeInTheDocument();
    expect(screen.queryByTestId('bmk-table')).toBeNull();
  });
});
