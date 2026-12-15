import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { WorkPackageFormDialog } from '../pages/subcontracts/WorkPackageForm';
import { itemsBody, newRow, rowFromEstimate, rowsFromPackage, rowsTotal, validateRows, type FormRow } from '../modules/subcontracts/workPackageRows';
import { navGroups, groupOfPath, routeTitles } from '../layouts/navigation';
import { workPackageApi } from '../services/procurementApi';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { PackageableBoqItem, WorkPackageDetail } from '../types/procurement';

const me = (permissions: string[]): Me => ({
  userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false,
  mustChangePassword: false, companies: [], permissions,
});
const est = (p: Partial<PackageableBoqItem>): PackageableBoqItem => ({
  id: 11, boqId: 1, boqNo: 'BOQ-001', boqName: 'BOQ hợp đồng', versionNo: 1, parentItemId: 10, sectionNo: 'A', sectionDescription: 'Phần móng', itemNo: 'A.1',
  itemType: 'WORK', description: 'Bê tông móng M300', uomId: 3, uomCode: 'M3', quantity: 100, unitPrice: 2_000_000, packaged: 30, remaining: 70, sortOrder: 1, ...p,
});

afterEach(() => { vi.restoreAllMocks(); useAuth.setState({ me: null }); });

describe('work package rows', () => {
  it('an estimate row starts at the quantity still free and posts only its BOQ link', () => {
    const r = rowFromEstimate(est({}));
    expect(r).toMatchObject({ kind: 'boq', boqItemId: 11, quantity: '70' });
    expect(itemsBody([r])).toEqual([{ boqItemId: 11, quantity: 70, note: null }]);
  });

  it('a new row posts description, unit and price, with an empty number left to the server', () => {
    const r = { ...newRow(), description: ' Chống thấm ', uomId: '4', unitPrice: '150000', quantity: '12,5' } as ReturnType<typeof newRow>;
    expect(itemsBody([r])).toEqual([{ boqItemId: null, itemNo: null, description: 'Chống thấm', uomId: 4, unitPrice: 150000, quantity: 12.5, note: null }]);
    expect(rowsTotal([r, { ...rowFromEstimate(est({})), quantity: '2' }])).toBe(12.5 * 150000 + 2 * 2_000_000);
  });

  it('validation: needs a row, caps estimate quantity, requires new-item fields and unique numbers', () => {
    expect(validateRows([], () => undefined).items).toBeTruthy();
    const over = { ...rowFromEstimate(est({})), quantity: '71' };
    expect(validateRows([over], () => 70)['items[0].quantity']).toMatch(/còn lại/);
    const blank = newRow();
    const e = validateRows([blank], () => undefined);
    expect(Object.keys(e).sort()).toEqual(['items[0].description', 'items[0].quantity', 'items[0].unitPrice', 'items[0].uomId']);
    const a = { ...(newRow() as Extract<FormRow, { kind: 'new' }>), itemNo: 'X', description: 'a', uomId: '1', unitPrice: '1', quantity: '1' };
    const b = { ...a, key: a.key + 1000, itemNo: 'x' };
    expect(validateRows([a, b], () => undefined)['items[1].itemNo']).toBeTruthy();
  });

  it('an existing package keeps estimate lines and new lines apart', () => {
    const wp = {
      items: [
        { id: 1, boqItemId: 11, itemNo: 'A.1', description: 'BT', uomId: 3, uomCode: 'M3', quantity: 5, boqQuantity: 100, unitPrice: 2, amount: 10, note: null, isCustom: false },
        { id: 2, boqItemId: null, itemNo: 'PS.1', description: 'Mới', uomId: 4, uomCode: 'M2', quantity: 3, boqQuantity: null, unitPrice: 7, amount: 21, note: 'n', isCustom: true },
      ],
    } as unknown as WorkPackageDetail;
    const rows = rowsFromPackage(wp);
    expect(rows.map(r => r.kind)).toEqual(['boq', 'new']);
    expect(itemsBody(rows)[1]).toEqual({ boqItemId: null, itemNo: 'PS.1', description: 'Mới', uomId: 4, unitPrice: 7, quantity: 3, note: 'n' });
  });
});

describe('Dự toán & BOQ menu item', () => {
  it('sits in "Thi công" right after Dự án, gated by est.boq.view', () => {
    expect(navGroups.some(x => x.key === 'estimate')).toBe(false);
    const g = navGroups.find(x => x.key === 'projects')!;
    expect(g.label).toBe('Thi công');
    expect(g.items.slice(0, 2).map(i => [i.to, i.perms])).toEqual([['/projects', [P.prj.view]], ['/boqs', [P.est.boqView]]]);
    expect(groupOfPath('/boqs/12')).toBe('projects');
    expect(routeTitles.boqs).toBe('Dự toán công trình');
  });
});

describe('work package dialog', () => {
  it('adds items picked from the estimate and a new item, then posts both kinds', async () => {
    useAuth.setState({ me: me([P.sub.packageManage, P.sub.packageView]) });
    vi.spyOn(workPackageApi, 'sources').mockResolvedValue({
      boqItems: [est({}), est({ id: 12, itemNo: 'A.2', description: 'Bê tông lót', remaining: 0, packaged: 20, quantity: 20 })],
      uoms: [{ id: 4, uomCode: 'M2', uomName: 'Mét vuông' }],
    });
    const create = vi.spyOn(workPackageApi, 'create').mockResolvedValue({ id: 9, packageCode: 'GT-001' } as WorkPackageDetail);
    render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><MemoryRouter>
      <WorkPackageFormDialog open onClose={() => {}} projectId={5} onSaved={() => {}} /></MemoryRouter></QueryClientProvider>);
    const d = screen.getByRole('dialog');
    fireEvent.change(within(d).getByLabelText(/^Tên gói/), { target: { value: 'Móng' } });
    await waitFor(() => expect(within(d).getByRole('button', { name: 'Lấy từ dự toán' })).toBeEnabled());
    fireEvent.click(within(d).getByRole('button', { name: 'Lấy từ dự toán' }));
    const picker = within(d).getByRole('region', { name: 'Chọn hạng mục từ dự toán' });
    expect(within(picker).getByRole('checkbox', { name: /Bê tông lót/ })).toBeDisabled(); // nothing left to package
    fireEvent.click(within(picker).getByRole('checkbox', { name: /Bê tông móng M300/ }));
    fireEvent.click(within(picker).getByRole('button', { name: /Thêm 1 hạng mục/ }));
    expect(within(d).getByLabelText('Khối lượng (dòng 1)')).toHaveValue('70');
    fireEvent.click(within(d).getByRole('button', { name: 'Thêm hạng mục mới' }));
    fireEvent.change(within(d).getByLabelText(/^Mô tả công việc \(dòng 2\)/), { target: { value: 'Chống thấm' } });
    fireEvent.change(within(d).getByLabelText(/^ĐVT \(dòng 2\)/), { target: { value: '4' } });
    fireEvent.change(within(d).getByLabelText(/^Đơn giá dự kiến \(dòng 2\)/), { target: { value: '150000' } });
    fireEvent.change(within(d).getByLabelText(/^Khối lượng \(dòng 2\)/), { target: { value: '10' } });
    fireEvent.click(within(d).getByRole('button', { name: 'Lưu' }));
    await waitFor(() => expect(create).toHaveBeenCalled());
    expect(create.mock.calls[0]![0].items).toEqual([
      { boqItemId: 11, quantity: 70, note: null },
      { boqItemId: null, itemNo: null, description: 'Chống thấm', uomId: 4, unitPrice: 150000, quantity: 10, note: null },
    ]);
    expect(workPackageApi.sources).toHaveBeenCalledWith(5, undefined);
  });
});
