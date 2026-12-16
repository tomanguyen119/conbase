import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { BoqMappingCard, ChangeOrdersCard, allocate } from '../modules/estimates/BoqMappingCards';
import { ProfitByWbsCard } from '../modules/estimates/ProfitByWbsCard';
import { useAuth } from '../stores/authStore';
import { documentType, sourceLink } from '../utils/labels';
import type { Me } from '../types/api';
import type { BoqMappingDetail, BoqMappingHead, BoqMappingOverview, Profitability } from '../types/commercial';
import type { ProjectProgress, WbsItemDto } from '../types/operations';

const me = (permissions: string[]): Me => ({ userId: 9, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const wbsItem = (id: number, code: string, name: string): WbsItemDto => ({
  id, parentId: null, wbsCode: code, wbsName: name, level: 1, sortOrder: id, plannedStart: null, plannedEnd: null, actualStart: null, actualEnd: null, weight: 1,
  progressPercent: 0, responsibleUserId: null, responsibleName: null, isMilestone: false, isLeaf: true, pendingEntries: 0, verifiedEntries: 0, nodeType: null, status: 'ACTIVE',
  description: null,
});
const progress: ProjectProgress = { projectId: 7, progressPercent: 0, computedPercent: 0, reconciled: true, leafCount: 2, verifiedEntries: 0,
  items: [wbsItem(11, '01', 'Móng'), wbsItem(12, '02', 'Khung')] };
const head = (o: Partial<BoqMappingHead>): BoqMappingHead => ({
  id: 1, projectId: 7, versionNo: 1, status: 'APPROVED', effectiveDate: null, reason: null, workflowInstanceId: 70, approvedAt: '2026-12-01T00:00:00Z',
  createdAt: '2026-11-30T00:00:00Z', createdBy: 9, createdByName: 'U', lines: 1, rowVersion: 'RV==', ...o,
});
const current: BoqMappingDetail = { head: head({}), allocated: 600_000_000, lines: [{
  id: 1, commercialBoqItemId: 101, commercialItemNo: 'C1', commercialDescription: 'Bê tông', constructionBoqItemId: 201, constructionItemNo: 'K1', constructionDescription: 'Bê tông móng',
  wbsItemId: null, resolvedWbsItemId: 11, wbsCode: '01', wbsName: 'Móng', method: 'RATIO', rate: 60, value: null, quantity: null, allocated: 600_000_000, note: null, sortOrder: 1 }] };
const draft: BoqMappingDetail = { head: head({ id: 2, versionNo: 2, status: 'DRAFT', workflowInstanceId: null, approvedAt: null, lines: 0, rowVersion: 'DR==' }), allocated: 0, lines: [] };
const overview = (o: Partial<BoqMappingOverview> = {}): BoqMappingOverview => ({
  projectId: 7, currencyCode: 'VND', decimals: 0, current: head({}), open: null, versions: [head({})],
  commercialItems: [{ id: 101, boqId: 1, boqNo: 'BOQ-1', boqVersion: 1, boqStatus: 'APPROVED', contractId: 5, contractNo: 'HĐ-01', itemNo: 'C1', description: 'Bê tông',
    uomCode: 'M3', quantity: 100, unitPrice: 10_000_000, amount: 1_000_000_000, variationAmount: 0, allocated: 600_000_000, unallocated: 400_000_000 }],
  constructionItems: [{ id: 201, boqId: 2, boqNo: 'BOQ-2', boqVersion: 1, boqStatus: 'APPROVED', itemNo: 'K1', description: 'Bê tông móng', uomCode: 'M3', quantity: 50, amount: 1,
    wbsItemId: 11, wbsCode: '01', wbsName: 'Móng', costCodeId: null, costCode: null }],
  alerts: [{ code: 'VARIATION_APPROVED', severity: 'warning', message: 'Phát sinh PS-01 (HĐ-01) được duyệt sau phiên bản liên kết hiện hành – kiểm tra liên kết.', wbsCodes: ['01'] }],
  ...o,
});
const profit: Profitability = {
  projectId: 7, currencyCode: 'VND', mappingVersion: 1, contractRevenue: 1_000_000_000, approvedVariation: 0, ledgerRevenue: 1_000_000_000, boqRevenue: 1_000_000_000,
  allocatedRevenue: 600_000_000, unmappedRevenue: 400_000_000, budget: 500_000_000, committed: 300_000_000, actual: 100_000_000, estimateToComplete: 600_000_000,
  estimateAtCompletion: 700_000_000, unallocatedCost: 0, forecastProfit: 300_000_000, margin: 30,
  wbs: [{ wbsItemId: 11, parentId: null, level: 1, wbsCode: '01', wbsName: 'Móng', contractRevenue: 600_000_000, variationRevenue: 0, revenue: 600_000_000, budget: 500_000_000,
    committed: 300_000_000, actual: 100_000_000, estimateToComplete: 600_000_000, estimateAtCompletion: 700_000_000, forecastProfit: -100_000_000, margin: -16.67, noRevenue: false },
  { wbsItemId: 12, parentId: null, level: 1, wbsCode: '02', wbsName: 'Khung', contractRevenue: 0, variationRevenue: 0, revenue: 0, budget: 10, committed: 0, actual: 0,
    estimateToComplete: 10, estimateAtCompletion: 10, forecastProfit: -10, margin: null, noRevenue: true }],
  commercial: [{ itemId: 101, contractId: 5, contractNo: 'HĐ-01', boqNo: 'BOQ-1', itemNo: 'C1', description: 'Bê tông', contractRevenue: 1_000_000_000, variationRevenue: 0,
    revenue: 1_000_000_000, mapped: 600_000_000, estimateAtCompletion: 700_000_000, forecastProfit: 300_000_000, margin: 30 }],
  contracts: [{ contractId: 5, contractNo: 'HĐ-01', revenue: 1_000_000_000, estimateAtCompletion: 700_000_000, forecastProfit: 300_000_000, margin: 30 }],
  warnings: ['Doanh thu chưa liên kết với công việc thi công: 400.000.000.'],
};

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

describe('BOQ mapping (V066)', () => {
  afterEach(() => vi.restoreAllMocks());

  it('allocates like the server and the workflow document opens the project', () => {
    expect(allocate('RATIO', 33.3333, null, null, 1_000_000, 0, 0)).toBe(333_333);
    expect(allocate('VALUE', null, 1234.5678, null, 0, 0, 2)).toBe(1234.57);
    expect(allocate('QUANTITY', null, null, 2.5, 0, 10_000_000, 0)).toBe(25_000_000);
    expect(documentType.BOQ_MAPPING).toBe('Liên kết BOQ thương mại – thi công');
    expect(sourceLink('BOQ_MAPPING', 3)).toBe('/boq-mappings/3');
  });

  describe('with BOQ rights', () => {
    beforeEach(() => useAuth.setState({ me: me(['est.boq.view', 'est.boq.manage']), status: 'authenticated' }));

    it('shows the alerts with their WBS and the lines of the version in force', async () => {
      mockApi([['/boq-mappings/1', current], ['/boq-mapping', overview()]]);
      mount(<BoqMappingCard projectId={7} editable />);
      expect(await screen.findByText(/Phát sinh PS-01/)).toBeInTheDocument();
      expect(screen.getByText('01', { selector: 'b' })).toBeInTheDocument();
      expect(await screen.findByText('Bê tông móng')).toBeInTheDocument();
      expect(screen.getByText(/Chưa phân bổ/).nextSibling?.textContent).toMatch(/400\.000\.000/);
    });

    it('edits the draft: previews the allocation, flags over-allocation and sends the lines', async () => {
      const spy = mockApi([['/wbs', progress], ['/boq-mappings/2', draft], ['/boq-mappings/1', current],
        ['/boq-mapping', overview({ open: draft.head, versions: [draft.head, head({})] })]]);
      mount(<BoqMappingCard projectId={7} editable />);
      const editBtn = await screen.findByRole('button', { name: 'Sửa dòng' });
      await waitFor(() => expect(editBtn).toBeEnabled());
      fireEvent.click(editBtn);
      const dlg = await screen.findByRole('dialog');
      fireEvent.click(within(dlg).getByRole('button', { name: 'Thêm dòng' }));
      fireEvent.change(within(dlg).getByLabelText('Dòng thương mại 1'), { target: { value: '101' } });
      fireEvent.change(within(dlg).getByLabelText('Dòng thi công 1'), { target: { value: '201' } });
      fireEvent.change(within(dlg).getByLabelText('Tỷ lệ (%) dòng 1'), { target: { value: '60' } });
      expect(within(dlg).getByText('600.000.000')).toBeInTheDocument();
      fireEvent.click(within(dlg).getByRole('button', { name: 'Thêm dòng' }));
      fireEvent.change(within(dlg).getByLabelText('Dòng thương mại 2'), { target: { value: '101' } });
      fireEvent.change(within(dlg).getByLabelText('Loại đích 2'), { target: { value: 'W' } });
      await waitFor(() => expect(within(dlg).getByLabelText('Hạng mục WBS 2')).toHaveTextContent('02 – Khung'));
      fireEvent.change(within(dlg).getByLabelText('Hạng mục WBS 2'), { target: { value: '12' } });
      fireEvent.change(within(dlg).getByLabelText('Cách liên kết 2'), { target: { value: 'VALUE' } });
      fireEvent.change(within(dlg).getByLabelText('Giá trị dòng 2'), { target: { value: '500000000' } });
      expect(within(dlg).getByText(/Vượt giá trị dòng thương mại/)).toBeInTheDocument();
      fireEvent.change(within(dlg).getByLabelText('Giá trị dòng 2'), { target: { value: '400000000' } });
      expect(within(dlg).queryByText(/Vượt giá trị dòng thương mại/)).toBeNull();
      fireEvent.click(within(dlg).getByRole('button', { name: 'Lưu nháp' }));
      await waitFor(() => expect(callOf(spy, 'PUT', '/boq-mappings/2')).toBeTruthy());
      expect(await bodyOf(spy, 'PUT', '/boq-mappings/2')).toEqual({
        effectiveDate: null, reason: null, rowVersion: 'DR==', lines: [
          { commercialBoqItemId: 101, constructionBoqItemId: 201, wbsItemId: null, method: 'RATIO', rate: 60, value: null, quantity: null, note: null },
          { commercialBoqItemId: 101, constructionBoqItemId: null, wbsItemId: 12, method: 'VALUE', rate: null, value: 400_000_000, quantity: null, note: null }],
      });
    });

    it('lists change orders and filters them by kind', async () => {
      mockApi([['/change-orders', [
        { kind: 'VARIATION_REVENUE', id: 1, documentNo: 'PS-01', title: 'Tăng C2', status: 'APPROVED', amount: 50_000_000, date: '2026-12-02T00:00:00Z', reference: 'HĐ-01' },
        { kind: 'MAPPING', id: 2, documentNo: 'LK-1', title: '', status: 'APPROVED', amount: null, date: '2026-12-01T00:00:00Z', reference: null }]]]);
      mount(<ChangeOrdersCard projectId={7} />);
      expect(await screen.findByText('PS-01')).toBeInTheDocument();
      fireEvent.change(screen.getByLabelText('Loại'), { target: { value: 'MAPPING' } });
      expect(screen.queryByText('PS-01')).toBeNull();
      expect(screen.getByText('LK-1')).toBeInTheDocument();
    });
  });

  it('without est.boq.manage there is no draft action', async () => {
    useAuth.setState({ me: me(['est.boq.view']), status: 'authenticated' });
    mockApi([['/boq-mappings/1', current], ['/boq-mapping', overview()]]);
    mount(<BoqMappingCard projectId={7} editable />);
    expect(await screen.findByText('Bê tông móng')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Phiên bản/ })).toBeNull();
  });

  it('shows the profit by WBS, by commercial line and by contract, with forecasts labelled', async () => {
    useAuth.setState({ me: me(['fin.profit.view']), status: 'authenticated' });
    mockApi([['/profitability', profit]]);
    mount(<ProfitByWbsCard projectId={7} />);
    expect(await screen.findByText(/Doanh thu chưa liên kết/)).toBeInTheDocument();
    expect(screen.getByText('Chưa có doanh thu')).toBeInTheDocument();
    expect(screen.getByText('-100.000.000')).toHaveClass('text-danger');
    fireEvent.click(screen.getByRole('tab', { name: 'Theo hợp đồng' }));
    const table = screen.getByRole('table', { name: 'Lợi nhuận theo hợp đồng doanh thu' });
    expect(within(table).getByText('HĐ-01')).toBeInTheDocument();
    expect(screen.getByText(/EAC và lợi nhuận là số dự báo/)).toBeInTheDocument();
  });
});
