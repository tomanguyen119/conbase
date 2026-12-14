import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { CommandDialog } from '../modules/unified/CommandBox';
import { ProjectIntelTab } from '../modules/unified/ProjectIntelTab';
import { FactorList, RecommendationList } from '../modules/unified/UnifiedViews';
import { visibleApps } from '../modules/unified/apps';
import { decisionProblem, nextStatuses, ruleProblem, safeRoute } from '../modules/unified/labels';
import { unifiedApi } from '../services/unifiedApi';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { Project360Dto, RecommendationDto, RiskFactor, VisibleAssessment } from '../types/unified';

const me = (permissions: string[]): Me => ({ userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const mount = (ui: ReactNode) => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);
};
afterEach(() => { vi.restoreAllMocks(); });

const factor = (o: Partial<RiskFactor>): RiskFactor => ({
  code: 'SCHEDULE_SLIP', domain: 'SCHEDULE', title: 'Chênh lệch tiến độ kế hoạch – thực tế', level: 'HIGH', score: 70, value: 'Kế hoạch 60% · thực tế 45%',
  threshold: 'Chậm ≥ 5 / 10 / 20 điểm %', explanation: 'Tiến độ đã xác nhận chậm 15 điểm %.', dataKind: 'CONFIRMED', asOf: '2026-12-14T03:00:00Z',
  source: { label: 'Tiến độ dự án', route: '/projects/7?tab=progress' }, missing: [], ...o,
});
const rec = (o: Partial<RecommendationDto>): RecommendationDto => ({
  id: 5, projectId: 7, projectCode: 'DA-07', projectName: 'Nhà xưởng', ruleCode: 'DELAY_CLAIM', severity: 'HIGH', title: 'Tiến độ chậm có sự kiện hợp đồng chưa được khiếu nại',
  explanation: 'x', actionText: 'Rà soát sự kiện.', actionRoute: '/projects/7?tab=contracts', domains: ['CONTRACT', 'SCHEDULE'],
  evidence: [{ factorCode: 'CONTRACT_UNCLAIMED', domain: 'CONTRACT', title: 'Sự kiện chưa khiếu nại', level: 'WATCH', value: '1/1', dataKind: 'ACTUAL', asOf: '2026-12-14T03:00:00Z', sourceLabel: 'Hợp đồng', route: null }],
  status: 'OPEN', firstDetectedAt: '2026-12-14T03:00:00Z', lastDetectedAt: '2026-12-14T03:00:00Z', decidedAt: null, decidedByName: null, decisionNote: null, resolvedAt: null, rowVersion: 'AAA=', ...o,
});

describe('rules', () => {
  it('lets people acknowledge, dismiss (with a reason) or reopen – never resolve', () => {
    expect(nextStatuses('OPEN')).toEqual(['ACKNOWLEDGED', 'DISMISSED']);
    expect(nextStatuses('RESOLVED')).toEqual([]);
    expect(decisionProblem('DISMISSED', ' ')).toMatch(/lý do/);
    expect(decisionProblem('ACKNOWLEDGED', '')).toBeNull();
  });
  it('follows only internal routes and needs a target for an autonomy rule', () => {
    expect(safeRoute('/projects/1?tab=intel')).toBe('/projects/1?tab=intel');
    expect(safeRoute('//evil.example')).toBeNull();
    expect(safeRoute('https://evil.example')).toBeNull();
    expect(ruleProblem('', '', ' ')).toMatch(/ít nhất một/);
    expect(ruleProblem('', 'FINANCE', '')).toBeNull();
  });
  it('shows only the apps a permission opens', () => {
    expect(visibleApps([])).toEqual([]);
    const names = visibleApps([P.intel.view, P.esg.view]).map(a => a.to);
    expect(names).toEqual(['/intelligence', '/sustainability']);
  });
});

describe('risk factors', () => {
  it('print kind, time and source next to every value and show missing data as missing', () => {
    mount(<FactorList factors={[factor({}), factor({ code: 'COST_MARGIN', domain: 'COST', title: 'Biên lợi nhuận dự kiến', level: 'INSUFFICIENT', value: null, dataKind: 'ACTUAL',
      explanation: 'Chưa có ngân sách và chưa ghi nhận chi phí.', missing: ['x'] }), factor({ code: 'COST_EROSION', domain: 'COST', title: 'Xu hướng biên', level: 'WATCH', dataKind: 'FORECAST' })]} />);
    const slip = screen.getByTestId('factor-SCHEDULE_SLIP');
    expect(within(slip).getByText('Đã xác nhận')).toBeInTheDocument();
    expect(within(slip).getByRole('link', { name: 'Tiến độ dự án' })).toHaveAttribute('href', '/projects/7?tab=progress');
    expect(within(screen.getByTestId('factor-COST_MARGIN')).getByText('Thiếu dữ liệu')).toBeInTheDocument();
    expect(within(screen.getByTestId('factor-COST_EROSION')).getByText('Dự báo')).toBeInTheDocument();
  });
});

describe('recommendations', () => {
  it('require a reason to dismiss and send the row version', async () => {
    const decide = vi.spyOn(unifiedApi, 'decide').mockResolvedValue(rec({ status: 'DISMISSED' }));
    const changed = vi.fn();
    mount(<RecommendationList items={[rec({})]} canDecide onChanged={changed} />);
    fireEvent.click(screen.getByRole('button', { name: 'Bỏ qua' }));
    const dialog = await screen.findByRole('dialog');
    fireEvent.click(within(dialog).getByRole('button', { name: 'Bỏ qua' }));
    expect(await within(dialog).findByText('Nhập lý do bỏ qua khuyến nghị.')).toBeInTheDocument();
    expect(decide).not.toHaveBeenCalled();
    fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: 'Đã thỏa thuận gia hạn' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Bỏ qua' }));
    await waitFor(() => expect(decide).toHaveBeenCalledWith(5, { status: 'DISMISSED', note: 'Đã thỏa thuận gia hạn', rowVersion: 'AAA=' }));
    await waitFor(() => expect(changed).toHaveBeenCalled());
  });
  it('offer no decision buttons without the permission', () => {
    mount(<RecommendationList items={[rec({})]} canDecide={false} />);
    expect(screen.queryByRole('button', { name: 'Bỏ qua' })).toBeNull();
    expect(screen.getByRole('link', { name: /Mở màn hình liên quan/ })).toHaveAttribute('href', '/projects/7?tab=contracts');
  });
});

describe('project 360 tab', () => {
  it('names the hidden domains and hides their sections', async () => {
    useAuth.setState({ me: me([P.intel.view]) });
    const risk: VisibleAssessment = { projectId: 7, projectCode: 'DA-07', projectName: 'Nhà xưởng', projectStatus: 'ACTIVE', computedAt: '2026-12-14T03:00:00Z', snapshotDate: '2026-12-14',
      source: 'MANUAL', overallScore: 70, overallLevel: 'HIGH', assessed: 3, insufficient: 0, factors: [factor({})], hiddenDomains: ['CONTRACT', 'COST'], stale: false };
    const o: Project360Dto = { projectId: 7, projectCode: 'DA-07', projectName: 'Nhà xưởng', projectStatus: 'ACTIVE', progressPercent: 45, asOf: '2026-12-14T03:00:00Z', risk,
      sections: [{ domain: 'CONTRACT', title: 'Hợp đồng', visible: false, hiddenReason: 'Bạn không có quyền xem mảng này của dự án.', level: null, facts: [], route: null },
        { domain: 'SCHEDULE', title: 'Tiến độ', visible: true, hiddenReason: null, level: 'HIGH', facts: [{ label: 'Tiến độ xác nhận', value: '45%', dataKind: 'CONFIRMED', asOf: null, sourceLabel: 'WBS', note: null }], route: '/projects/7?tab=progress' }],
      recommendations: [], summary: ['Mức rủi ro: Cao.'], trend: [{ date: '2026-12-14', score: 70, level: 'HIGH' }] };
    vi.spyOn(unifiedApi, 'overview').mockResolvedValue(o);
    vi.spyOn(unifiedApi, 'risk').mockResolvedValue(risk);
    mount(<ProjectIntelTab projectId={7} />);
    expect(await screen.findByText(/Không gồm các mảng bạn không có quyền xem: Hợp đồng, Chi phí & lợi nhuận/)).toBeInTheDocument();
    expect(within(screen.getByTestId('section-CONTRACT')).getByText('Bạn không có quyền xem mảng này của dự án.')).toBeInTheDocument();
    expect(within(screen.getByTestId('section-SCHEDULE')).getByText('45%')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Bỏ qua' })).toBeNull();
  });
});

describe('global command', () => {
  it('asks the server, shows the answer with its provenance and offers candidates', async () => {
    vi.spyOn(unifiedApi, 'examples').mockResolvedValue(['Dự án nào có nguy cơ thiếu tiền trong 30 ngày tới?']);
    const cmd = vi.spyOn(unifiedApi, 'command')
      .mockResolvedValueOnce({ intent: 'PROFIT', intentLabel: 'Phân tích lợi nhuận', outcome: 'AMBIGUOUS', message: 'Có nhiều dự án phù hợp.', projectId: null, projectCode: null, route: null,
        lines: [], candidates: [{ projectId: 1, projectCode: 'DA-01', projectName: 'Nhà xưởng A' }, { projectId: 2, projectCode: 'DA-02', projectName: 'Nhà xưởng B' }], suggestions: [] })
      .mockResolvedValueOnce({ intent: 'CASH', intentLabel: 'Dòng tiền', outcome: 'ANSWERED', message: 'Trong phạm vi bạn được xem.', projectId: null, projectCode: null, route: '/cashflow',
        lines: [{ text: 'Toàn công ty: không dự báo thiếu hụt trong 30 ngày tới.', dataKind: 'FORECAST', asOf: '2026-12-14T03:00:00Z', sourceLabel: 'Dự báo dòng tiền 30 ngày', route: '/cashflow' }],
        candidates: [], suggestions: [] });
    mount(<CommandDialog onClose={() => {}} />);
    const box = screen.getByRole('textbox', { name: 'Câu hỏi' });
    fireEvent.change(box, { target: { value: 'a' } });
    fireEvent.click(screen.getByRole('button', { name: 'Hỏi' }));
    expect(await screen.findByText('Nhập câu hỏi từ 3 ký tự.')).toBeInTheDocument();
    expect(cmd).not.toHaveBeenCalled();
    fireEvent.change(box, { target: { value: 'lợi nhuận nhà xưởng' } });
    fireEvent.click(screen.getByRole('button', { name: 'Hỏi' }));
    fireEvent.click(await screen.findByRole('button', { name: 'DA-02 · Nhà xưởng B' }));
    await waitFor(() => expect(cmd).toHaveBeenLastCalledWith('lợi nhuận nhà xưởng', 2));
    const result = await screen.findByTestId('command-result');
    expect(within(result).getByText('Toàn công ty: không dự báo thiếu hụt trong 30 ngày tới.')).toBeInTheDocument();
    expect(within(result).getByText('Dự báo')).toBeInTheDocument();
  });
});
