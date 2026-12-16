import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { ProjectCostAllocationCard, ProjectWbsCostCard, allocationPreview, sourceAmount, validateAllocation } from '../modules/finance/CostAllocationCards';
import { useAuth } from '../stores/authStore';
import type { Me } from '../types/api';
import type { CostBreakdown, CostSourceDetail, CostSourceDto, CostSpreadResult } from '../types/finance';
import type { ProjectProgress, WbsItemDto } from '../types/operations';

const me = (permissions: string[]): Me => ({ userId: 9, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const src = (o: Partial<CostSourceDto>): CostSourceDto => ({
  sourceType: 'CONTRACT', sourceId: 5, sourceNo: 'HD-001', description: null, partnerName: 'Thầu phụ A', posted: true, committed: 72_000_000, incurred: 0,
  unallocatedCommitted: 72_000_000, unallocatedIncurred: 0, basis: 'NONE', activeVersionNo: null, documentAmount: 0, ...o,
});
const wbsItem = (id: number, code: string, name: string): WbsItemDto => ({
  id, parentId: null, wbsCode: code, wbsName: name, level: 1, sortOrder: id, plannedStart: null, plannedEnd: null, actualStart: null, actualEnd: null, weight: 1,
  progressPercent: 0, responsibleUserId: null, responsibleName: null, isMilestone: false, isLeaf: true, pendingEntries: 0, verifiedEntries: 0, nodeType: null, status: 'ACTIVE',
  description: null,
});
const progress: ProjectProgress = { projectId: 7, progressPercent: 0, computedPercent: 0, reconciled: true, leafCount: 2, verifiedEntries: 0,
  items: [wbsItem(11, '01', 'Móng'), wbsItem(12, '02', 'Khung')] };
const contract = src({});
const acceptance = src({ sourceType: 'ACCEPTANCE', sourceId: 8, sourceNo: 'NT-01', committed: 0, incurred: 30_000_000, unallocatedCommitted: 0, basis: 'CONTRACT' });
const detail: CostSourceDetail = { source: contract, versions: [], split: [
  { stage: 'COMMITTED', wbsItemId: null, wbsCode: null, wbsName: null, costCodeId: null, costCode: null, costName: null, basis: 'NONE', amount: 72_000_000 }] };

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
const bodyOf = async (spy: ReturnType<typeof mockApi>, method: string, part: string) => {
  const call = spy.mock.calls.find(([i, init]) => String(i instanceof Request ? i.url : i).includes(part) && (init?.method ?? (i instanceof Request ? i.method : 'GET')) === method);
  if (!call) return undefined;
  const [i, init] = call;
  return JSON.parse(String(init?.body ?? (i instanceof Request ? await i.clone().text() : '')));
};

describe('cost allocation helpers', () => {
  it('previews shares like the server: rounded, the last line takes the remainder', () => {
    expect(allocationPreview(100, [1, 1, 1])).toEqual([33, 33, 34]);
    expect(allocationPreview(72_000_000, [60, 40])).toEqual([43_200_000, 28_800_000]);
    expect(allocationPreview(10, [1, 2], 2)).toEqual([3.33, 6.67]);
    expect(allocationPreview(10, [])).toEqual([]);
  });

  it('splits the incurred amount, else the committed one, else the amount of a document not yet posted', () => {
    expect(sourceAmount(acceptance)).toBe(30_000_000);
    expect(sourceAmount(contract)).toBe(72_000_000);
    expect(sourceAmount(src({ posted: false, committed: 0, documentAmount: 5_000_000 }))).toBe(5_000_000);
    expect(sourceAmount(src({ posted: true, committed: 0, documentAmount: 5_000_000 }))).toBe(0);
  });

  it('refuses incomplete lines, duplicates, a ratio other than 100 % and values not adding up to the amount', () => {
    const r = (wbsItemId: string, basis: string, costCodeId = '') => ({ wbsItemId, costCodeId, basis, note: '' });
    expect(validateAllocation('RATIO', [], 100)).toMatch(/ít nhất một dòng/);
    expect(validateAllocation('RATIO', [r('', '100')], 100)).toMatch(/Dòng 1: chọn/);
    expect(validateAllocation('RATIO', [r('1', '0')], 100)).toMatch(/lớn hơn 0/);
    expect(validateAllocation('RATIO', [r('1', '50'), r('1', '50')], 100)).toMatch(/hai lần/);
    expect(validateAllocation('RATIO', [r('1', '60'), r('2', '30')], 100)).toMatch(/100%/);
    expect(validateAllocation('RATIO', [r('1', '60'), r('2', '40')], 100)).toBeNull();
    expect(validateAllocation('VALUE', [r('1', '70')], 100)).toMatch(/phải bằng giá trị chứng từ/);
    expect(validateAllocation('VALUE', [r('1', '100')], 0)).toMatch(/chưa có giá trị/);
    expect(validateAllocation('FACTOR', [r('1', '1.5'), r('', '2', '9')], 0)).toBeNull();
  });
});

describe('cost allocation screens', () => {
  afterEach(() => vi.restoreAllMocks());

  describe('finance manager', () => {
    beforeEach(() => useAuth.setState({ me: me(['fin.ledger.view', 'fin.budget.manage']), status: 'authenticated' }));

    it('lists the sources with their basis, warns about unallocated cost and saves a first split by ratio', async () => {
      const spy = mockApi([
        ['/cost-allocation/sources/CONTRACT/5', detail], ['/cost-allocation/policy', { projectId: 7, missingWbsRule: 'WARN', updatedAt: null, updatedByName: null, rowVersion: null }],
        ['/cost-allocation/sources', [contract, acceptance]], ['/cost-allocation', detail], ['/wbs', progress], ['/cost-codes', []],
      ]);
      mount(<ProjectCostAllocationCard projectId={7} />);
      expect(await screen.findByText('Hợp đồng HD-001')).toBeInTheDocument();
      expect(screen.getByText('Theo hợp đồng')).toBeInTheDocument();
      expect(screen.getByText(/1 chứng từ có chi phí chưa phân bổ WBS/)).toBeInTheDocument();

      fireEvent.click(screen.getByRole('button', { name: 'Phân bổ Hợp đồng HD-001' }));
      const dialog = await screen.findByRole('dialog');
      await within(dialog).findByRole('option', { name: '02 – Khung' });
      fireEvent.change(within(dialog).getByLabelText('Hạng mục WBS dòng 1'), { target: { value: '11' } });
      fireEvent.change(within(dialog).getByLabelText('Tỷ lệ % dòng 1'), { target: { value: '60' } });
      fireEvent.click(within(dialog).getByRole('button', { name: 'Thêm dòng' }));
      fireEvent.change(within(dialog).getByLabelText('Hạng mục WBS dòng 2'), { target: { value: '12' } });
      fireEvent.change(within(dialog).getByLabelText('Tỷ lệ % dòng 2'), { target: { value: '30' } });
      fireEvent.click(within(dialog).getByRole('button', { name: 'Lưu phân bổ' }));
      expect(await within(dialog).findByText(/Tổng tỷ lệ phải bằng 100%/)).toBeInTheDocument();

      fireEvent.change(within(dialog).getByLabelText('Tỷ lệ % dòng 2'), { target: { value: '40' } });
      expect(within(dialog).getByLabelText('Số tiền dự kiến dòng 2')).toHaveTextContent('28.800.000');
      fireEvent.click(within(dialog).getByRole('button', { name: 'Lưu phân bổ' }));
      await waitFor(async () => expect(await bodyOf(spy, 'POST', '/cost-allocation')).toBeDefined());
      expect(await bodyOf(spy, 'POST', '/cost-allocation')).toEqual({
        sourceType: 'CONTRACT', sourceId: 5, sourceLineId: null, method: 'RATIO', reason: null, expectedVersionNo: null,
        lines: [{ wbsItemId: 11, costCodeId: null, basisValue: 60, note: null }, { wbsItemId: 12, costCodeId: null, basisValue: 40, note: null }],
      });
    });

    it('needs a reason to replace the split in force and sends the version it started from', async () => {
      const withVersion: CostSourceDetail = { ...detail, source: { ...contract, basis: 'OWN', activeVersionNo: 2, unallocatedCommitted: 0 }, versions: [{
        id: 30, versionNo: 2, method: 'RATIO', status: 'ACTIVE', reason: null, createdAt: '2026-12-01T03:00:00Z', createdByName: 'Kế toán', closedAt: null, closedByName: null,
        lines: [{ id: 1, wbsItemId: 11, wbsCode: '01', wbsName: 'Móng', costCodeId: null, costCode: null, costName: null, basisValue: 100, note: null, sortOrder: 1 }] }] };
      const spy = mockApi([
        ['/cost-allocation/sources/CONTRACT/5', withVersion], ['/cost-allocation/policy', { projectId: 7, missingWbsRule: 'ALLOW', updatedAt: null, updatedByName: null, rowVersion: 'AAA=' }],
        ['/cost-allocation/sources', [withVersion.source]], ['/cost-allocation/cancel', withVersion], ['/wbs', progress], ['/cost-codes', []],
      ]);
      mount(<ProjectCostAllocationCard projectId={7} />);
      fireEvent.click(await screen.findByRole('button', { name: 'Phân bổ Hợp đồng HD-001' }));
      const dialog = await screen.findByRole('dialog');
      expect(await within(dialog).findByText('Phiên bản 2')).toBeInTheDocument();
      fireEvent.click(within(dialog).getByRole('button', { name: 'Lưu phiên bản mới' }));
      expect(await within(dialog).findByText('Nhập lý do thay đổi phân bổ.')).toBeInTheDocument();
      fireEvent.change(within(dialog).getByLabelText(/Lý do thay đổi/), { target: { value: 'Đổi thiết kế' } });
      fireEvent.click(within(dialog).getByRole('button', { name: 'Hủy phân bổ' }));
      await waitFor(async () => expect(await bodyOf(spy, 'POST', '/cost-allocation/cancel')).toEqual(
        { sourceType: 'CONTRACT', sourceId: 5, sourceLineId: null, reason: 'Đổi thiết kế', expectedVersionNo: 2 }));
    });

    it('splits one posted line of an order on its own (VALUE = the line amount) and keeps the document split for the others', async () => {
      const po = src({ sourceType: 'PO', sourceId: 9, sourceNo: 'PO-009', committed: 7_000_000, unallocatedCommitted: 0, basis: 'OWN', activeVersionNo: 1 });
      const poDetail: CostSourceDetail = { source: po, split: [], versions: [{
        id: 40, versionNo: 1, method: 'RATIO', status: 'ACTIVE', reason: null, createdAt: '2026-12-01T03:00:00Z', createdByName: 'Kế toán', closedAt: null, closedByName: null,
        sourceLineId: null, lines: [{ id: 1, wbsItemId: 11, wbsCode: '01', wbsName: 'Móng', costCodeId: null, costCode: null, costName: null, basisValue: 100, note: null, sortOrder: 1 }] }],
        lines: [{ sourceLineId: 101, description: 'PO-009: Thép', costCode: null, committed: 5_000_000, incurred: 0, activeVersionNo: null },
          { sourceLineId: 102, description: 'PO-009: Xi măng', costCode: null, committed: 2_000_000, incurred: 0, activeVersionNo: null }] };
      const spy = mockApi([
        ['/cost-allocation/sources/PO/9', poDetail], ['/cost-allocation/policy', { projectId: 7, missingWbsRule: 'WARN', updatedAt: null, updatedByName: null, rowVersion: null }],
        ['/cost-allocation/sources', [po]], ['/cost-allocation', poDetail], ['/wbs', progress], ['/cost-codes', []],
      ]);
      mount(<ProjectCostAllocationCard projectId={7} />);
      fireEvent.click(await screen.findByRole('button', { name: 'Phân bổ Đơn mua hàng PO-009' }));
      const dialog = await screen.findByRole('dialog');
      fireEvent.change(await within(dialog).findByLabelText('Áp dụng cho'), { target: { value: '102' } });
      // the line has no split of its own yet: a first version, no reason needed
      expect(within(dialog).getByRole('button', { name: 'Lưu phân bổ' })).toBeInTheDocument();
      fireEvent.change(within(dialog).getByLabelText('Phương pháp'), { target: { value: 'VALUE' } });
      await within(dialog).findByRole('option', { name: '02 – Khung' });
      fireEvent.change(within(dialog).getByLabelText('Hạng mục WBS dòng 1'), { target: { value: '12' } });
      fireEvent.change(within(dialog).getByLabelText('Giá trị dòng 1'), { target: { value: '5000000' } });
      fireEvent.click(within(dialog).getByRole('button', { name: 'Lưu phân bổ' }));
      expect(await within(dialog).findByText(/phải bằng giá trị chứng từ \(2\.000\.000/)).toBeInTheDocument();
      fireEvent.change(within(dialog).getByLabelText('Giá trị dòng 1'), { target: { value: '2000000' } });
      fireEvent.click(within(dialog).getByRole('button', { name: 'Lưu phân bổ' }));
      await waitFor(async () => expect(await bodyOf(spy, 'POST', '/cost-allocation')).toMatchObject(
        { sourceType: 'PO', sourceId: 9, sourceLineId: 102, method: 'VALUE', expectedVersionNo: null, lines: [{ wbsItemId: 12, basisValue: 2_000_000 }] }));
    });

    it('previews the spread of overheads by budget and applies it only with a reason', async () => {
      const preview: CostSpreadResult = { applied: false, basis: 'BUDGET', notes: [], allocated: 0, skipped: 0,
        targets: [{ wbsItemId: 11, wbsCode: '01', wbsName: 'Móng', weight: 75_000_000, percent: 75 }, { wbsItemId: 12, wbsCode: '02', wbsName: 'Khung', weight: 25_000_000, percent: 25 }],
        sources: [{ sourceType: 'AP_INVOICE', sourceId: 3, sourceNo: 'HD-9', description: 'Điện nước lán trại', amount: 1_000_000, result: 'PREVIEW', message: null }] };
      const spy = mockApi([
        ['/cost-allocation/spread', preview], ['/cost-allocation/policy', { projectId: 7, missingWbsRule: 'WARN', updatedAt: null, updatedByName: null, rowVersion: null }],
        ['/cost-allocation/sources', [contract]],
      ]);
      mount(<ProjectCostAllocationCard projectId={7} />);
      fireEvent.click(await screen.findByRole('button', { name: 'Phân bổ chi phí chung' }));
      const dialog = await screen.findByRole('dialog');
      expect(within(dialog).getByRole('button', { name: 'Phân bổ' })).toBeDisabled();
      fireEvent.click(within(dialog).getByRole('button', { name: 'Xem trước' }));
      expect(await within(dialog).findByText('01 – Móng')).toBeInTheDocument();
      expect(within(dialog).getByText('75%')).toBeInTheDocument();
      expect(within(dialog).getByText('Sẽ phân bổ')).toBeInTheDocument();
      expect(await bodyOf(spy, 'POST', '/cost-allocation/spread')).toMatchObject({ basis: 'BUDGET', apply: false });
      fireEvent.click(within(dialog).getByRole('button', { name: 'Phân bổ' }));
      expect(await within(dialog).findByText('Nhập lý do phân bổ chi phí chung.')).toBeInTheDocument();
      fireEvent.change(within(dialog).getByLabelText(/Lý do/), { target: { value: 'Chi phí chung tháng 12' } });
      fireEvent.click(within(dialog).getByRole('button', { name: 'Phân bổ' }));
      await waitFor(() => expect(spy.mock.calls.filter(([i]) => String(i instanceof Request ? i.url : i).includes('/spread')).length).toBe(2));
    });
  });

  it('a reader sees the split and the rule but cannot change them', async () => {
    useAuth.setState({ me: me(['fin.ledger.view']), status: 'authenticated' });
    mockApi([['/cost-allocation/policy', { projectId: 7, missingWbsRule: 'BLOCK', updatedAt: null, updatedByName: null, rowVersion: 'AAA=' }],
      ['/cost-allocation/sources', [contract]]]);
    mount(<ProjectCostAllocationCard projectId={7} />);
    expect(await screen.findByRole('button', { name: 'Xem phân bổ Hợp đồng HD-001' })).toBeInTheDocument();
    await waitFor(() => expect(screen.getByLabelText('Khi chi phí chưa có WBS')).toHaveValue('BLOCK'));
    expect(screen.getByLabelText('Khi chi phí chưa có WBS')).toBeDisabled();
  });

  it('shows cost by WBS with the not-allocated row so the totals equal the ledger', async () => {
    useAuth.setState({ me: me(['fin.ledger.view']), status: 'authenticated' });
    const b: CostBreakdown = { projectId: 7, currencyCode: 'VND', missingWbsRule: 'WARN', committed: 72_000_000, incurred: 42_000_000, unallocatedCommitted: 0,
      unallocatedIncurred: 30_000_000, unallocatedSources: 1, rows: [
        { wbsItemId: 11, wbsCode: '01', wbsName: 'Móng', costCodeId: null, costCode: null, costName: null, committed: 72_000_000, incurred: 12_000_000 },
        { wbsItemId: null, wbsCode: null, wbsName: null, costCodeId: null, costCode: null, costName: null, committed: 0, incurred: 30_000_000 }] };
    mockApi([['/cost-allocation/breakdown', b]]);
    mount(<ProjectWbsCostCard projectId={7} />);
    expect(await screen.findByText('01 – Móng')).toBeInTheDocument();
    expect(screen.getByText('Chưa phân bổ WBS')).toBeInTheDocument();
    expect(screen.getByText('Chứng từ chưa phân bổ').nextSibling).toHaveTextContent('1');
  });
});
