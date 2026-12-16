import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import {
  BudgetEditor, BudgetImportDialog, ForecastDialog, ProjectCostControlCard, monthsBetween, remainingQtyEtc, spreadEvenly, validateBudgetRows, type BudgetRow,
} from '../modules/finance/CostControlCards';
import { useAuth } from '../stores/authStore';
import type { Me } from '../types/api';
import type { BudgetDetail, CostControl, CostControlRow } from '../types/finance';
import type { ProjectProgress, WbsItemDto } from '../types/operations';

const me = (permissions: string[]): Me => ({ userId: 9, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const wbsItem = (id: number, code: string, name: string): WbsItemDto => ({
  id, parentId: null, wbsCode: code, wbsName: name, level: 1, sortOrder: id, plannedStart: null, plannedEnd: null, actualStart: null, actualEnd: null, weight: 1,
  progressPercent: 0, responsibleUserId: null, responsibleName: null, isMilestone: false, isLeaf: true, pendingEntries: 0, verifiedEntries: 0, nodeType: null, status: 'ACTIVE',
  description: null,
});
const progress: ProjectProgress = { projectId: 7, progressPercent: 0, computedPercent: 0, reconciled: true, leafCount: 2, verifiedEntries: 0,
  items: [wbsItem(11, '01', 'Móng'), wbsItem(12, '02', 'Khung')] };
const codes = [{ id: 3, costCode: 'VL', costName: 'Vật liệu', parentId: null, costElement: 'MATERIAL', isActive: true },
  { id: 4, costCode: 'NC', costName: 'Nhân công', parentId: null, costElement: 'LABOR', isActive: true }];
const budget: BudgetDetail = {
  id: 50, projectId: 7, projectCode: 'P7', projectName: 'Dự án 7', budgetNo: 'NS-01', versionNo: 1, budgetType: 'ORIGINAL', totalAmount: 100_000_000, isCurrent: false,
  workflowInstanceId: null, approvedAt: null, status: 'DRAFT', rowVersion: 'AAAA', createdAt: '2026-12-01T00:00:00Z', createdBy: 9, estimateId: null, estimateNo: null,
  lines: [{ id: 1, costCodeId: 3, costCode: 'VL', costName: 'Vật liệu', wbsItemId: 11, wbsCode: '01', wbsName: 'Móng', description: null, amount: 100_000_000,
    periods: [{ month: '2027-01', amount: 40_000_000 }, { month: '2027-02', amount: 60_000_000 }] }],
};
const ccRow = (o: Partial<CostControlRow>): CostControlRow => ({
  wbsItemId: 11, wbsCode: '01', wbsName: 'Móng', progressPercent: 20, costCodeId: 3, costCode: 'VL', costName: 'Vật liệu',
  budget: 100_000_000, committed: 120_000_000, incurred: 30_000_000, settled: 0, estimateToComplete: 90_000_000, estimateAtCompletion: 120_000_000, variance: -20_000_000,
  earnedValue: 20_000_000, cpi: 0.6667, eacBasis: 'COMMITTED', forecastDate: null, forecastMethod: null, overBudget: true, ...o,
});
const control: CostControl = {
  projectId: 7, currencyCode: 'VND', budgetId: 50, budgetNo: 'NS-01', eacMethod: 'COMMITTED', budgetOverrunRule: 'WARN',
  budget: 150_000_000, committed: 120_000_000, incurred: 30_000_000, settled: 0, estimateToComplete: 140_000_000, estimateAtCompletion: 170_000_000, variance: -20_000_000,
  unphasedBudget: 50_000_000, overBudgetRows: 1,
  rows: [ccRow({}), ccRow({ wbsItemId: null, wbsCode: null, wbsName: null, progressPercent: null, costCodeId: 4, costCode: 'NC', costName: 'Nhân công', budget: 50_000_000,
    committed: 0, incurred: 0, estimateToComplete: 50_000_000, estimateAtCompletion: 50_000_000, variance: 0, earnedValue: null, cpi: null, eacBasis: 'BUDGET_REMAINING', overBudget: false })],
  months: [{ month: '2027-01', planned: 40_000_000, incurred: 30_000_000, cumulativePlanned: 40_000_000, cumulativeIncurred: 30_000_000 },
    { month: '2027-02', planned: 60_000_000, incurred: 0, cumulativePlanned: 100_000_000, cumulativeIncurred: 30_000_000 }],
};
const policy = { projectId: 7, missingWbsRule: 'WARN', updatedAt: null, updatedByName: null, rowVersion: 'PPP=', budgetOverrunRule: 'WARN', eacMethod: 'COMMITTED' };
const entries = [{ entryId: 900, entryDate: '2027-01-10', stage: 'INCURRED', sourceType: 'ACCEPTANCE', sourceId: 8, sourceNo: 'NT-01', partnerName: 'Thầu phụ A', basis: 'OWN', amount: 30_000_000, description: 'Nghiệm thu đợt 1' }];

function mockApi(routes: [string, unknown][]) {
  return vi.spyOn(globalThis, 'fetch').mockImplementation(async input => {
    const url = String(input instanceof Request ? input.url : input);
    const hit = routes.find(([k]) => url.includes(k));
    return new Response(JSON.stringify({ success: true, data: hit ? hit[1] : [] }), { status: 200, headers: { 'Content-Type': 'application/json' } });
  });
}
const mount = (ui: ReactNode) => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);
};
const callOf = (spy: ReturnType<typeof mockApi>, method: string, part: string) => spy.mock.calls.find(([i, init]) =>
  String(i instanceof Request ? i.url : i).includes(part) && (init?.method ?? (i instanceof Request ? i.method : 'GET')) === method);
const bodyOf = async (spy: ReturnType<typeof mockApi>, method: string, part: string) => {
  const call = callOf(spy, method, part);
  if (!call) return undefined;
  const [i, init] = call;
  return JSON.parse(String(init?.body ?? (i instanceof Request ? await i.clone().text() : '')));
};
const row = (o: Partial<BudgetRow>): BudgetRow => ({ costCodeId: '3', wbsItemId: '', description: '', amount: '100', periods: [], ...o });

describe('cost control helpers', () => {
  it('lists the months of a range, across a year end', () => {
    expect(monthsBetween('2026-11', '2027-02')).toEqual(['2026-11', '2026-12', '2027-01', '2027-02']);
    expect(monthsBetween('2027-02', '2027-01')).toEqual([]);
    expect(monthsBetween('2027-13', '2027-14')).toEqual([]);
    expect(monthsBetween('2000-01', '2030-12')).toHaveLength(120);
  });

  it('spreads evenly and the last month takes the remainder', () => {
    expect(spreadEvenly(100, ['2027-01', '2027-02', '2027-03'])).toEqual([
      { month: '2027-01', amount: 33 }, { month: '2027-02', amount: 33 }, { month: '2027-03', amount: 34 }]);
    expect(spreadEvenly(10, ['a', 'b', 'c'], 2).reduce((s, p) => s + p.amount, 0)).toBeCloseTo(10, 6);
    expect(spreadEvenly(0, ['2027-01'])).toEqual([]);
  });

  it('checks budget lines like the server', () => {
    expect(validateBudgetRows([row({}), row({ wbsItemId: '11' })])).toBeNull();
    expect(validateBudgetRows([row({ costCodeId: '' })])).toMatch(/chọn mã chi phí/);
    expect(validateBudgetRows([row({ amount: '-1' })])).toMatch(/không âm/);
    expect(validateBudgetRows([row({ wbsItemId: '11' }), row({ wbsItemId: '11' })])).toMatch(/Dòng 2: mã chi phí và hạng mục WBS/);
    expect(validateBudgetRows([row({ periods: [{ month: '2027-1', amount: '1' }] })])).toMatch(/yyyy-MM/);
    expect(validateBudgetRows([row({ periods: [{ month: '2027-01', amount: '1' }, { month: '2027-01', amount: '1' }] })])).toMatch(/hai lần/);
    expect(validateBudgetRows([row({ periods: [{ month: '2027-01', amount: '60' }, { month: '2027-02', amount: '41' }] })])).toMatch(/vượt số tiền dòng/);
  });

  it('computes a remaining-quantity forecast rounded to the currency', () => {
    expect(remainingQtyEtc(12.5, 1_000_001)).toBe(12_500_013);
    expect(remainingQtyEtc(1.005, 1, 2)).toBe(1);
  });
});

describe('cost control screens', () => {
  afterEach(() => vi.restoreAllMocks());

  describe('budget manager', () => {
    beforeEach(() => useAuth.setState({ me: me(['fin.ledger.view', 'fin.budget.manage', 'fin.report.view', 'fin.budget.view']), status: 'authenticated' }));

    it('shows WBS × cost code with EAC basis, flags the overrun, drills into documents and changes the EAC method', async () => {
      const spy = mockApi([['/cost-control/entries', entries], ['/cost-control', control], ['/cost-allocation/policy', policy], ['/wbs', progress], ['/cost-codes', codes]]);
      mount(<ProjectCostControlCard projectId={7} />);
      expect(await screen.findByText('01 – Móng')).toBeInTheDocument();
      expect(screen.getByText(/1 dòng có dự báo hoàn thành hoặc cam kết vượt ngân sách/)).toBeInTheDocument();
      expect(screen.getByText('Vượt ngân sách')).toBeInTheDocument();
      expect(screen.getByText('CPI 0.67')).toBeInTheDocument();
      expect(screen.getByText('Chưa phân bổ WBS')).toBeInTheDocument();
      expect(screen.getByText(/Chưa phân kỳ 50\.000\.000/)).toBeInTheDocument();
      expect(screen.getByText('01/2027')).toBeInTheDocument();

      fireEvent.click(screen.getByLabelText('Chỉ dòng vượt ngân sách'));
      expect(screen.queryByText('Chưa phân bổ WBS')).not.toBeInTheDocument();

      fireEvent.click(screen.getByRole('button', { name: 'Chứng từ 01 – Móng / VL' }));
      const dialog = await screen.findByRole('dialog');
      expect(await within(dialog).findByText(/NT-01/)).toBeInTheDocument();
      expect(within(dialog).getByText('Thầu phụ A')).toBeInTheDocument();
      expect(String(callOf(spy, 'GET', '/cost-control/entries')![0])).toMatch(/wbsItemId=11&costCodeId=3/);
      fireEvent.click(within(dialog).getAllByRole('button', { name: 'Đóng' }).at(-1)!);

      await waitFor(() => expect(screen.getByLabelText(/Cách tính dự báo hoàn thành/)).not.toBeDisabled());
      fireEvent.change(screen.getByLabelText(/Cách tính dự báo hoàn thành/), { target: { value: 'CPI' } });
      await waitFor(async () => expect(await bodyOf(spy, 'PUT', '/cost-allocation/policy')).toEqual({ missingWbsRule: 'WARN', rowVersion: 'PPP=', eacMethod: 'CPI' }));
    });

    it('edits WBS and monthly phasing of a budget line and keeps them on save', async () => {
      const spy = mockApi([['/wbs', progress], ['/cost-codes', codes], ['/budgets/50', budget]]);
      mount(<BudgetEditor budget={budget} open onClose={() => undefined} />);
      const dialog = await screen.findByRole('dialog');
      await within(dialog).findByRole('option', { name: '02 – Khung' });
      expect(within(dialog).getByLabelText('Hạng mục WBS dòng 1')).toHaveValue('11');
      fireEvent.click(within(dialog).getByRole('button', { name: /Phân kỳ dòng 1 \(2 tháng\)/ }));
      fireEvent.change(within(dialog).getByLabelText('Số tiền tháng 2 của dòng 1'), { target: { value: '70000000' } });
      fireEvent.click(within(dialog).getByRole('button', { name: 'Lưu' }));
      expect(await within(dialog).findByText(/tổng phân kỳ .* vượt số tiền dòng/)).toBeInTheDocument();

      fireEvent.change(within(dialog).getByLabelText('Từ tháng'), { target: { value: '2027-01' } });
      fireEvent.change(within(dialog).getByLabelText('Đến tháng'), { target: { value: '2027-04' } });
      fireEvent.click(within(dialog).getByRole('button', { name: 'Chia đều' }));
      expect(within(dialog).getByText(/Đã phân kỳ 100\.000\.000/)).toBeInTheDocument();
      fireEvent.click(within(dialog).getByRole('button', { name: 'Lưu' }));
      await waitFor(async () => expect(await bodyOf(spy, 'PUT', '/budgets/50')).toBeDefined());
      expect(await bodyOf(spy, 'PUT', '/budgets/50')).toEqual({ rowVersion: 'AAAA', lines: [{ costCodeId: 3, wbsItemId: 11, description: null, amount: 100_000_000,
        periods: ['2027-01', '2027-02', '2027-03', '2027-04'].map(month => ({ month, amount: 25_000_000 })) }] });
    });

    it('checks an Excel file first and lists its errors before anything is written', async () => {
      const spy = mockApi([['/budgets/50/import', { applied: false, lines: 2, total: 5, phasedLines: 0, errors: [{ row: 3, message: 'Mã chi phí "XX" không tồn tại.' }], budget: null }]]);
      mount(<BudgetImportDialog budget={budget} open onClose={() => undefined} />);
      const dialog = await screen.findByRole('dialog');
      fireEvent.click(within(dialog).getByRole('button', { name: 'Kiểm tra tệp' }));
      expect(await within(dialog).findByText('Chọn tệp Excel hoặc CSV.')).toBeInTheDocument();
      const file = new File(['x'], 'ngan-sach.xlsx');
      fireEvent.change(within(dialog).getByLabelText(/Tệp/), { target: { files: [file] } });
      fireEvent.click(within(dialog).getByRole('button', { name: 'Kiểm tra tệp' }));
      expect(await within(dialog).findByText(/Dòng 3: Mã chi phí "XX" không tồn tại/)).toBeInTheDocument();
      expect(within(dialog).queryByRole('button', { name: 'Ghi vào ngân sách' })).not.toBeInTheDocument();
      const form = callOf(spy, 'POST', '/budgets/50/import')![1]!.body as FormData;
      expect(form.get('apply')).toBe('false');
      expect(form.get('rowVersion')).toBe('AAAA');
    });

    it('sends a remaining-quantity forecast for a WBS item', async () => {
      const spy = mockApi([['/wbs', progress], ['/cost-codes', codes], ['/cost-forecasts', {}]]);
      mount(<ForecastDialog projectId={7} open costCodeId={3} wbsItemId={11} onClose={() => undefined} />);
      const dialog = await screen.findByRole('dialog');
      await within(dialog).findByRole('option', { name: '02 – Khung' });
      fireEvent.change(within(dialog).getByLabelText('Cách dự báo'), { target: { value: 'REMAINING_QTY' } });
      fireEvent.change(within(dialog).getByLabelText(/Khối lượng còn lại/), { target: { value: '10' } });
      fireEvent.change(within(dialog).getByLabelText(/Đơn giá/), { target: { value: '2500000' } });
      expect(within(dialog).getByText(/ETC = 25\.000\.000/)).toBeInTheDocument();
      fireEvent.click(within(dialog).getByRole('button', { name: 'Lưu' }));
      await waitFor(() => expect(callOf(spy, 'POST', '/cost-forecasts')).toBeDefined());
      await waitFor(async () => expect(await bodyOf(spy, 'POST', '/cost-forecasts')).toEqual({
        costCodeId: 3, wbsItemId: 11, estimateToComplete: 25_000_000, note: null, method: 'REMAINING_QTY', remainingQuantity: 10, unitCost: 2_500_000 }));
    });
  });

  it('a report reader sees cost control but cannot change the policy, forecast or open documents', async () => {
    useAuth.setState({ me: me(['fin.report.view']), status: 'authenticated' });
    mockApi([['/cost-control', control], ['/cost-allocation/policy', policy]]);
    mount(<ProjectCostControlCard projectId={7} />);
    expect(await screen.findByText('01 – Móng')).toBeInTheDocument();
    expect(screen.getByLabelText(/Cách tính dự báo hoàn thành/)).toBeDisabled();
    expect(screen.getByLabelText('Khi vượt ngân sách')).toBeDisabled();
    expect(screen.queryByRole('button', { name: /^Dự báo/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /^Chứng từ/ })).not.toBeInTheDocument();
  });
});
