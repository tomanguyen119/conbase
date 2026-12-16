import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { CostSettlementCard, DelayScenarioCard, settlementScope, settlementTotals } from '../modules/finance/CostSettlementCards';
import { useAuth } from '../stores/authStore';
import { documentType, sourceLink } from '../utils/labels';
import type { Me } from '../types/api';
import type { CostSettlementDetail, CostSettlementHead, CostSettlementLine, CostSettlementOverview, DelayScenario } from '../types/finance';
import type { ProjectProgress, WbsItemDto } from '../types/operations';

const me = (permissions: string[]): Me => ({ userId: 9, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const wbsItem = (id: number, code: string, name: string, status = 'ACTIVE'): WbsItemDto => ({
  id, parentId: null, wbsCode: code, wbsName: name, level: 1, sortOrder: id, plannedStart: null, plannedEnd: null, actualStart: null, actualEnd: null, weight: 1,
  progressPercent: 0, responsibleUserId: null, responsibleName: null, isMilestone: false, isLeaf: true, pendingEntries: 0, verifiedEntries: 0, nodeType: null, status,
  description: null,
});
const progress: ProjectProgress = { projectId: 7, progressPercent: 0, computedPercent: 0, reconciled: true, leafCount: 2, verifiedEntries: 0,
  items: [wbsItem(11, '01', 'Móng'), wbsItem(12, '02', 'Khung', 'CANCELLED')] };
const head = (o: Partial<CostSettlementHead>): CostSettlementHead => ({
  id: 1, projectId: 7, wbsItemId: 11, wbsCode: '01', wbsName: 'Móng', settlementNo: 'QTCP-2026-00001', asOfDate: '2026-12-10', status: 'APPROVED', note: null,
  budget: 500, committed: 300, incurred: 280, settled: 200, estimateAtCompletion: 300, workflowInstanceId: null, submittedAt: null, approvedAt: '2026-12-11T00:00:00Z',
  reopenReason: null, reopenRequestedAt: null, reopenedAt: null, createdAt: '2026-12-10T00:00:00Z', createdByName: 'U', rowVersion: 'RV==', ...o,
});
const line = (o: Partial<CostSettlementLine>): CostSettlementLine => ({
  wbsItemId: 11, wbsCode: '01', wbsName: 'Móng', costCodeId: 3, costCode: 'VT', costName: 'Vật tư', budget: 500, committed: 300, incurred: 280, settled: 200,
  estimateToComplete: 20, estimateAtCompletion: 300, variance: 200, ...o,
});
const draft: CostSettlementDetail = { head: head({ id: 2, settlementNo: 'QTCP-2026-00002', status: 'DRAFT', approvedAt: null, rowVersion: 'DR==' }), currencyCode: 'VND', live: true,
  lines: [line({}), line({ costCodeId: null, costCode: null, costName: null, budget: 0, committed: 0, incurred: 50, settled: 0, estimateToComplete: 0, estimateAtCompletion: 50, variance: -50 })],
  postedAfterApproval: 0, warnings: [{ code: 'OPEN_COMMITMENT', severity: 'WARN', message: 'Còn cam kết chưa thực hiện: 20.' }] };
const approved: CostSettlementDetail = { head: head({}), currencyCode: 'VND', live: false, lines: [line({})], postedAfterApproval: 0, warnings: [] };
const overview = (o: Partial<CostSettlementOverview> = {}): CostSettlementOverview => ({
  projectId: 7, currencyCode: 'VND', items: [head({})], closedWbsItemIds: [11], projectClosed: false, ...o,
});

function mockApi(routes: [string, unknown][]) {
  return vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const url = String(input instanceof Request ? input.url : input);
    const method = init?.method ?? (input instanceof Request ? input.method : 'GET');
    // a key may start with the method ('POST /x'); otherwise it answers any method
    const hit = routes.find(([k]) => { const [m, part] = k.includes(' ') ? k.split(' ') : [null, k]; return (!m || m === method) && url.includes(part); });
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

describe('Cost settlement (V067)', () => {
  afterEach(() => vi.restoreAllMocks());

  it('labels the scope, sums the lines and opens the project from the workflow', () => {
    expect(settlementScope({ wbsItemId: null, wbsCode: null, wbsName: null })).toBe('Toàn dự án');
    expect(settlementScope({ wbsItemId: 11, wbsCode: '01', wbsName: 'Móng' })).toBe('WBS 01 – Móng');
    expect(settlementTotals(draft.lines)).toMatchObject({ budget: 500, incurred: 330, estimateAtCompletion: 350, variance: 150 });
    expect(documentType.COST_SETTLEMENT).toBe('Quyết toán chi phí WBS / dự án');
    expect(sourceLink('COST_SETTLEMENT', 4)).toBe('/cost-settlements/4');
  });

  describe('with budget rights', () => {
    beforeEach(() => useAuth.setState({ me: me(['fin.report.view', 'fin.budget.manage']), status: 'authenticated' }));

    it('lists settlements, shows the locked WBS and creates a draft for an active WBS item', async () => {
      const spy = mockApi([['/wbs', progress], ['POST /projects/7/cost-settlements', draft], ['/cost-settlements/2', draft], ['/cost-settlements', overview()]]);
      mount(<CostSettlementCard projectId={7} />);
      expect(await screen.findByText('QTCP-2026-00001')).toBeInTheDocument();
      expect(screen.getByText(/1 hạng mục WBS đang khóa chi phí/)).toBeInTheDocument();
      fireEvent.click(screen.getByRole('button', { name: 'Lập quyết toán' }));
      const dlg = await screen.findByRole('dialog');
      const scope = within(dlg).getByLabelText('Phạm vi');
      await waitFor(() => expect(scope).toHaveTextContent('01 – Móng'));
      expect(scope).not.toHaveTextContent('02 – Khung');
      fireEvent.change(scope, { target: { value: '11' } });
      fireEvent.change(within(dlg).getByLabelText(/Ngày chốt/), { target: { value: '2026-12-10' } });
      fireEvent.click(within(dlg).getByRole('button', { name: 'Lập nháp' }));
      await waitFor(() => expect(callOf(spy, 'POST', '/projects/7/cost-settlements')).toBeTruthy());
      expect(await bodyOf(spy, 'POST', '/projects/7/cost-settlements')).toEqual({ wbsItemId: 11, asOfDate: '2026-12-10', note: null });
      // the new draft opens with its live lines and warnings
      expect(await screen.findByText(/Còn cam kết chưa thực hiện/)).toBeInTheDocument();
      expect(screen.getByText('Chưa gán mã')).toBeInTheDocument();
      expect(screen.getByRole('button', { name: /Trình duyệt/ })).toBeInTheDocument();
    });

    it('refuses a future cut-off date on the client too', async () => {
      const spy = mockApi([['/wbs', progress], ['/cost-settlements', overview()]]);
      mount(<CostSettlementCard projectId={7} />);
      fireEvent.click(await screen.findByRole('button', { name: 'Lập quyết toán' }));
      const dlg = await screen.findByRole('dialog');
      fireEvent.change(within(dlg).getByLabelText(/Ngày chốt/), { target: { value: '2999-01-01' } });
      fireEvent.click(within(dlg).getByRole('button', { name: 'Lập nháp' }));
      expect(await within(dlg).findByText('Ngày chốt không được sau hôm nay.')).toBeInTheDocument();
      expect(callOf(spy, 'POST', '/cost-settlements')).toBeUndefined();
    });

    it('asks for a reason before requesting a reopen and sends it with the row version', async () => {
      const spy = mockApi([['/cost-settlements/1', approved], ['/cost-settlements', overview()]]);
      mount(<CostSettlementCard projectId={7} />);
      fireEvent.click(await screen.findByRole('button', { name: 'Xem quyết toán QTCP-2026-00001' }));
      fireEvent.click(await screen.findByRole('button', { name: /Đề nghị mở lại/ }));
      const confirm = await screen.findByRole('dialog', { name: 'Đề nghị mở lại quyết toán' });
      fireEvent.click(within(confirm).getByRole('button', { name: 'Gửi đề nghị' }));
      expect(await within(confirm).findByText('Vui lòng nhập lý do.')).toBeInTheDocument();
      fireEvent.change(within(confirm).getByLabelText(/Lý do mở lại/), { target: { value: 'Phát sinh hóa đơn bổ sung' } });
      fireEvent.click(within(confirm).getByRole('button', { name: 'Gửi đề nghị' }));
      await waitFor(() => expect(callOf(spy, 'POST', '/cost-settlements/1/reopen')).toBeTruthy());
      expect(await bodyOf(spy, 'POST', '/cost-settlements/1/reopen')).toEqual({ reason: 'Phát sinh hóa đơn bổ sung', rowVersion: 'RV==' });
    });
  });

  it('report viewers see settlements but cannot create or reopen', async () => {
    useAuth.setState({ me: me(['fin.report.view']), status: 'authenticated' });
    mockApi([['/cost-settlements/1', approved], ['/cost-settlements', overview({ projectClosed: true })]]);
    mount(<CostSettlementCard projectId={7} />);
    expect(await screen.findByText(/Chi phí toàn dự án đã quyết toán/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Lập quyết toán' })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Xem quyết toán QTCP-2026-00001' }));
    expect(await screen.findByText(/Số liệu đã chốt khi trình duyệt/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Đề nghị mở lại/ })).toBeNull();
  });

  it('delay scenario validates the months and shows EAC and profit before / after', async () => {
    useAuth.setState({ me: me(['fin.report.view']), status: 'authenticated' });
    const scenario: DelayScenario = { projectId: 7, currencyCode: 'VND', months: 2, plannedEndDate: '2027-03-31', newEndDate: '2027-05-31', budget: 1000,
      estimateAtCompletion: 900, extraCost: 200, newEstimateAtCompletion: 1100, variance: 100, newVariance: -100, revenueCommitted: 1500, profit: 600, newProfit: 400,
      lines: [{ costCodeId: 5, costCode: 'MTC', costName: 'Thuê máy', monthlyCost: 100, basis: 'RECENT_3M', extraCost: 200 }], notes: ['Chỉ tính chi phí theo thời gian.'] };
    const spy = mockApi([['/delay-scenario', scenario]]);
    mount(<DelayScenarioCard projectId={7} />);
    fireEvent.change(screen.getByLabelText('Số tháng chậm'), { target: { value: '40' } });
    fireEvent.click(screen.getByRole('button', { name: 'Tính' }));
    expect(await screen.findByText('Số tháng chậm từ 1 đến 36.')).toBeInTheDocument();
    expect(callOf(spy, 'GET', '/delay-scenario')).toBeUndefined();
    fireEvent.change(screen.getByLabelText('Số tháng chậm'), { target: { value: '2' } });
    fireEvent.click(screen.getByRole('button', { name: 'Tính' }));
    expect(await screen.findByText('MTC – Thuê máy')).toBeInTheDocument();
    expect(String(callOf(spy, 'GET', '/delay-scenario')?.[0])).toContain('months=2');
    expect(screen.getByText('Bình quân 3 tháng gần nhất')).toBeInTheDocument();
    expect(screen.getByText('Chỉ tính chi phí theo thời gian.')).toBeInTheDocument();
  });
});
