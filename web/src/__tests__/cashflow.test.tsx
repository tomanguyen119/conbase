import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import type { ReactNode } from 'react';
import { chartRows, describeAdjustment, hasShortfall } from '../modules/cashflow/labels';
import { DataGaps, ForecastChart, ForecastSummary, ItemsCard, ScenarioDialog, WorkingCapitalView } from '../modules/cashflow/CashflowViews';
import { CfoDashboardView } from '../pages/finance/CashflowPages';
import { cashflowApi } from '../services/cashflowApi';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { CashflowForecast, CashflowPeriod, CfoDashboard, WorkingCapital } from '../types/cashflow';

const me = (permissions: string[]): Me => ({ userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const mount = (ui: ReactNode) => render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);

const period = (label: string, closing: number, gap: number | null): CashflowPeriod => ({
  start: '2026-12-01', end: '2026-12-31', label, opening: 0, cashIn: 10, cashOut: 20, net: -10, closing, lowestBalance: closing, lowestDate: '2026-12-31',
  fundingGap: gap, inByType: {}, outByType: {},
});
const forecast = (over: Partial<CashflowForecast> = {}): CashflowForecast => ({
  scope: 'COMPANY', projectId: null, projectCode: null, currencyCode: 'VND', asOf: '2026-12-14T00:00:00Z', from: '2026-12-14', to: '2027-06-12', grain: 'MONTH',
  scenarioId: null, scenarioName: null, openingBalance: null, openingSource: 'NONE', minimumCash: 0, bankAccounts: [], periods: [period('T12/2026', -70_000_000, null)],
  totalIn: 0, totalOut: 70_000_000, net: -70_000_000, closingBalance: null, lowestBalance: null, lowestDate: null, fundingGap: null, firstShortfallDate: null,
  afterHorizonIn: 0, afterHorizonOut: 0, unscheduledIn: 0, unscheduledOut: 0, scheduledSharePct: 100, categories: [],
  dataGaps: [{ code: 'NO_BANK_ACCOUNT', severity: 'CRITICAL', message: 'Chưa có tài khoản ngân hàng/quỹ – không xác định được số dư đầu kỳ.', count: 1, amount: 0 }],
  lines: [], unscheduled: [], linesTruncated: false, ...over,
});

afterEach(() => { vi.restoreAllMocks(); vi.unstubAllGlobals(); useAuth.setState({ me: null }); });

describe('cashflow labels', () => {
  it('describes each scenario assumption in plain words', () => {
    const money = (v: number) => `${v}đ`;
    const base = { days: null, percent: null, amount: null, effectiveDate: null, projectCode: null };
    expect(describeAdjustment({ ...base, adjustmentType: 'CUSTOMER_DELAY', days: 30 }, money)).toBe('CĐT thanh toán chậm 30 ngày');
    expect(describeAdjustment({ ...base, adjustmentType: 'MATERIAL_PRICE', percent: 10, projectCode: 'DA01' }, money)).toBe('Giá vật tư thay đổi +10% (dự án DA01)');
    expect(describeAdjustment({ ...base, adjustmentType: 'EXTRA_COST', amount: 5, effectiveDate: '2027-01-10' }, money)).toBe('Chi phí phát sinh ngoài dự toán 5đ từ 2027-01-10');
  });

  it('maps periods to chart rows and detects a funding need only from a positive gap', () => {
    expect(chartRows([period('T1', 5, 0)])).toEqual([{ name: 'T1', in: 10, out: 20, closing: 5, lowest: 5 }]);
    expect(hasShortfall([period('T1', 5, 0), period('T2', 5, null)])).toBe(false);
    expect(hasShortfall([period('T1', -5, 5)])).toBe(true);
  });
});

describe('forecast with missing data', () => {
  it('never shows a funding gap or closing balance it cannot compute, and lists the data gap', () => {
    mount(<><ForecastSummary f={forecast()} /><DataGaps gaps={forecast().dataGaps} /></>);
    const summary = screen.getByTestId('cf-summary');
    expect(summary).toHaveTextContent('Chưa xác định');
    expect(summary).toHaveTextContent('Không tính được');
    expect(summary).toHaveTextContent('Thiếu số dư đầu kỳ');
    expect(screen.getByTestId('data-gaps')).toHaveTextContent('không xác định được số dư đầu kỳ');
  });

  it('renders nothing when there is no gap', () => {
    const { container } = mount(<DataGaps gaps={[]} />);
    expect(container).toBeEmptyDOMElement();
  });

  it('offers a table view of the chart and warns that balances started from zero', () => {
    vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
    mount(<ForecastChart f={forecast()} />);
    fireEvent.click(screen.getByRole('button', { name: /Xem dạng bảng/ }));
    expect(screen.getByTestId('cf-periods')).toHaveTextContent('T12/2026');
    expect(screen.getByText(/Số dư tính từ 0/)).toBeInTheDocument();
  });

  it('shows the funding gap and the first shortfall date when the opening is known', () => {
    mount(<ForecastSummary f={forecast({ openingBalance: 10_000_000, closingBalance: -60_000_000, fundingGap: 60_000_000, firstShortfallDate: '2027-01-05' })} />);
    expect(screen.getByTestId('cf-summary')).toHaveTextContent(/60\.000\.000/);
    expect(screen.getByTestId('cf-summary')).toHaveTextContent('Thiếu từ 05/01/2027');
  });
});

describe('cashflow actions follow permissions', () => {
  it('hides add/edit for a viewer and shows them to a manager', async () => {
    const items = { items: [{ id: 1, projectId: null, projectCode: null, direction: 'OUT' as const, category: 'TAX', description: 'Thuế GTGT', amount: 5, startDate: '2027-01-20', recurrence: 'NONE', endDate: null, status: 'ACTIVE', createdByName: null, createdAt: '', rowVersion: 'AA==' }], total: 1, page: 1, pageSize: 100 };
    vi.spyOn(cashflowApi, 'items').mockResolvedValue(items as never);
    useAuth.setState({ me: me([P.fin.cashflowView]) });
    const v = mount(<ItemsCard />);
    expect(await screen.findByText('Thuế GTGT')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Thêm khoản/ })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Sửa' })).toBeNull();
    v.unmount();
    useAuth.setState({ me: me([P.fin.cashflowView, P.fin.cashflowManage]) });
    mount(<ItemsCard />);
    expect(await screen.findByRole('button', { name: /Thêm khoản/ })).toBeInTheDocument();
  });

  it('validates a scenario before calling the API', async () => {
    const create = vi.spyOn(cashflowApi, 'createScenario').mockResolvedValue({} as never);
    mount(<ScenarioDialog open onClose={() => {}} />);
    fireEvent.click(screen.getByRole('button', { name: 'Lưu kịch bản' }));
    expect(await screen.findByText('Đặt tên kịch bản.')).toBeInTheDocument();
    expect(create).not.toHaveBeenCalled();
    fireEvent.change(screen.getByLabelText(/Tên kịch bản/), { target: { value: 'CĐT chậm 30 ngày' } });
    fireEvent.click(screen.getByRole('button', { name: 'Lưu kịch bản' }));
    await waitFor(() => expect(create).toHaveBeenCalledWith(expect.objectContaining({ scenarioName: 'CĐT chậm 30 ngày', adjustments: [expect.objectContaining({ adjustmentType: 'CUSTOMER_DELAY', days: 30 })] })));
  });
});

describe('working capital and CFO dashboard', () => {
  it('does not compute DSO/DPO without enough accounting data', () => {
    const gated = { value: null, reason: 'Chưa đủ 90 ngày dữ liệu doanh thu', formula: 'Phải thu bình quân / doanh thu × số ngày' };
    const w: WorkingCapital = { scope: 'COMPANY', projectId: null, currencyCode: 'VND', asOf: '', cash: null, receivablesOpen: 0, receivablesOverdue: 0, receivableAging: [],
      payablesOpen: 0, payablesOverdue: 0, payableAging: [], retentionHeldByCustomers: 0, retentionWeHold: 0, advancesReceivedUnrecovered: 0, advancesPaidUnrecovered: 0,
      workingCapital: null, tiedUp: 0, dso: gated, dpo: { ...gated, reason: 'Chưa đủ dữ liệu mua vào' }, notes: [] };
    mount(<WorkingCapitalView w={w} />);
    expect(screen.getAllByText('Chưa tính')).toHaveLength(2);
    expect(screen.getByText('Chưa đủ 90 ngày dữ liệu doanh thu')).toBeInTheDocument();
    expect(screen.getByText('Không tính được')).toBeInTheDocument();
  });

  it('flags projects with prolonged negative cashflow and states the agent never moves money', () => {
    const d: CfoDashboard = { currencyCode: 'VND', asOf: '2026-12-14T00:00:00Z', cashOnHand: 100, cashAvailable: 100, minimumCash: 0, cashAtProjects: -50,
      projects: [{ projectId: 7, projectCode: 'DA07', projectName: 'Nhà xưởng', received: 0, paid: 50, position: -50, negativeMonths: 3, forecast90Position: null }],
      receivablesOpen: 0, receivablesOverdue: 0, payablesOpen: 0, payablesOverdue: 0, needs: [{ days: 30, cashIn: 0, cashOut: 0, net: 0, lowestBalance: 100, fundingGap: 0 }],
      firstShortfallDate: null, negativeProjects: [], overdue: [], alerts: [], dataGaps: [], scheduledSharePct: 100 };
    mount(<CfoDashboardView d={d} />);
    expect(screen.getByTestId('cf-projects')).toHaveTextContent('Âm 3 tháng');
    expect(screen.getByText(/không tự vay vốn, cam kết tín dụng hay chuyển tiền/)).toBeInTheDocument();
  });
});
