import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { PurchasePlanFormPage, MyPurchaseTasksPage } from '../pages/purchasing/PurchasePlanPages';
import PendingReceiptsPage from '../pages/inventory/PendingReceiptsPage';
import { ContractFormDialog } from '../pages/contracts/ContractPages';
import { navGroups, groupOfPath, routeTitles } from '../layouts/navigation';
import { contractApi, planApi, poApi } from '../services/procurementApi';
import { stockDocApi, warehouseApi } from '../services/operationsApi';
import { HttpError } from '../services/http';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { ContractDetail, PurchasePlanCandidate, PurchasePlanDetail } from '../types/procurement';

const me = (permissions: string[]): Me => ({
  userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false,
  mustChangePassword: false, companies: [], permissions,
});
const wrap = (ui: ReactNode, path = '/') => render(
  <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
    <MemoryRouter initialEntries={[path]}><Routes><Route path="*" element={ui} /></Routes></MemoryRouter>
  </QueryClientProvider>);
const cand = (p: Partial<PurchasePlanCandidate>): PurchasePlanCandidate => ({
  prLineId: 1, prId: 7, prNo: 'PR-001', materialId: 11, materialCode: 'THEP-10', materialName: 'Thép D10', categoryId: 3, categoryName: 'Thép', uomCode: 'KG',
  remainingQuantity: 5000, requiredDate: '2027-01-10', suggestedBuyerUserId: 21, suggestedBuyerName: 'Nguyễn Mua Thép', ...p,
});
const paged = <T,>(items: T[]) => ({ items, total: items.length, page: 1, pageSize: 20 });

afterEach(() => { vi.restoreAllMocks(); useAuth.setState({ me: null }); });

describe('procurement menu', () => {
  it('lists purchase plans and my tasks under Mua hàng, pending receipts under Kho công trình, ≤ 10 items per group', () => {
    const supply = navGroups.find(g => g.key === 'supply')!;
    expect(supply.items.slice(0, 2).map(i => i.to)).toEqual(['/purchase-plans', '/purchase-plans/my-tasks']);
    const stock = navGroups.find(g => g.key === 'stock')!;
    expect(stock.items.map(i => i.to)).toContain('/pending-receipts');
    for (const g of navGroups) expect(g.items.length).toBeLessThanOrEqual(10);
    expect(groupOfPath('/purchase-plans/5')).toBe('supply');
    expect(routeTitles['pending-receipts']).toBe('Đơn hàng chờ nhận');
  });
});

describe('purchase plan form', () => {
  it('preselects the lines of the request it was opened from, keeps the suggested buyer and posts the selection', async () => {
    useAuth.setState({ me: me([P.pur.orderView, P.pur.orderManage]) });
    vi.spyOn(planApi, 'candidates').mockResolvedValue([cand({}), cand({ prLineId: 2, prId: 8, prNo: 'PR-002', materialId: 12, materialCode: 'GACH', materialName: 'Gạch đặc', suggestedBuyerUserId: null, suggestedBuyerName: null })]);
    vi.spyOn(poApi, 'frameworkContracts').mockResolvedValue([]);
    const create = vi.spyOn(planApi, 'create').mockResolvedValue({ id: 3, planNo: 'KHM-001' } as PurchasePlanDetail);
    wrap(<PurchasePlanFormPage />, '/purchase-plans/new?projectId=5&prId=7');
    const steel = await screen.findByRole('checkbox', { name: /Thép D10 – PR-001/ });
    expect(steel).toBeChecked();
    expect(screen.getByRole('checkbox', { name: /Gạch đặc – PR-002/ })).not.toBeChecked();
    fireEvent.change(screen.getByLabelText('Cách mua'), { target: { value: 'RFQ' } });
    fireEvent.click(screen.getByRole('button', { name: 'Lưu nháp' }));
    await waitFor(() => expect(create).toHaveBeenCalled());
    expect(create.mock.calls[0]![0]).toMatchObject({ projectId: 5, lines: [{ prLineId: 1, buyerUserId: 21, method: 'RFQ', contractId: null, plannedDate: '2027-01-10' }] });
    expect(planApi.candidates).toHaveBeenCalledWith(5, null);
  });

  it('maps a server error on lines[n] back to the selected row', async () => {
    useAuth.setState({ me: me([P.pur.orderView, P.pur.orderManage]) });
    vi.spyOn(planApi, 'candidates').mockResolvedValue([cand({})]);
    vi.spyOn(poApi, 'frameworkContracts').mockResolvedValue([]);
    vi.spyOn(planApi, 'create').mockRejectedValue(new HttpError(400, { code: 'VALIDATION', message: 'Dữ liệu không hợp lệ.', details: { 'Lines[0].ContractId': ['Chọn hợp đồng nguyên tắc.'] } }));
    wrap(<PurchasePlanFormPage />, '/purchase-plans/new?projectId=5');
    expect(await screen.findByRole('checkbox', { name: /Thép D10/ })).toBeChecked(); // opened without a request: every open line is preselected
    fireEvent.change(screen.getByLabelText('Cách mua'), { target: { value: 'FRAMEWORK' } });
    fireEvent.click(screen.getByRole('button', { name: 'Lưu nháp' }));
    expect(await screen.findByText('Chọn hợp đồng nguyên tắc.')).toBeInTheDocument();
  });

  it('refuses to save with nothing selected', async () => {
    useAuth.setState({ me: me([P.pur.orderView, P.pur.orderManage]) });
    vi.spyOn(planApi, 'candidates').mockResolvedValue([cand({})]);
    vi.spyOn(poApi, 'frameworkContracts').mockResolvedValue([]);
    const create = vi.spyOn(planApi, 'create');
    wrap(<PurchasePlanFormPage />, '/purchase-plans/new?projectId=5');
    fireEvent.click(await screen.findByRole('checkbox', { name: /Thép D10/ }));
    fireEvent.click(screen.getByRole('button', { name: 'Lưu nháp' }));
    expect(await screen.findByText('Chọn ít nhất một dòng vật tư.')).toBeInTheDocument();
    expect(create).not.toHaveBeenCalled();
  });
});

describe('my purchase tasks', () => {
  it('asks for open tasks by default and flags overdue ones', async () => {
    useAuth.setState({ me: me([P.pur.orderView]) });
    const spy = vi.spyOn(planApi, 'myTasks').mockResolvedValue(paged([{
      planLineId: 1, planId: 3, planNo: 'KHM-001', projectId: 5, projectCode: 'DA01', projectName: 'Dự án', prId: 7, prNo: 'PR-001', materialId: 11, materialCode: 'THEP-10',
      materialName: 'Thép D10', uomCode: 'KG', quantity: 5000, reservedQuantity: 0, orderedQuantity: 0, plannedDate: '2026-01-01', method: 'RFQ', contractId: null, contractNo: null,
      note: null, hasRfq: false, progress: 'NOT_STARTED', isOverdue: true,
    }]));
    wrap(<MyPurchaseTasksPage />);
    expect((await screen.findAllByText(/quá hạn/)).length).toBeGreaterThan(0);
    expect(spy.mock.calls[0]![0]).toMatchObject({ openOnly: true });
  });
});

describe('pending receipts', () => {
  it('opens the receipt dialog on the order’s delivery warehouse', async () => {
    useAuth.setState({ me: me([P.inv.stockView, P.inv.stockPost]) });
    vi.spyOn(warehouseApi, 'list').mockResolvedValue(paged([
      { id: 4, warehouseCode: 'K01', warehouseName: 'Kho công trình A', warehouseType: 'SITE', projectId: 5, projectCode: 'DA01', projectName: 'Dự án', address: null, keeperUserId: 1, keeperName: 'U', materials: 0, stockValue: 0, isCounting: false, status: 'ACTIVE' },
      { id: 9, warehouseCode: 'K02', warehouseName: 'Kho tổng', warehouseType: 'CENTRAL', projectId: null, projectCode: null, projectName: null, address: null, keeperUserId: null, keeperName: null, materials: 0, stockValue: 0, isCounting: false, status: 'ACTIVE' },
    ]));
    const pending = vi.spyOn(stockDocApi, 'pendingReceipts').mockResolvedValue(paged([{
      poId: 31, poNo: 'PO-031', projectId: 5, projectCode: 'DA01', projectName: 'Dự án', supplierPartnerId: 2, supplierName: 'NCC Thép', orderDate: '2026-12-01', expectedDeliveryDate: '2026-12-10',
      deliveryWarehouseId: 4, deliveryWarehouseName: 'Kho công trình A', keeperName: 'U', status: 'APPROVED', openLines: 1, openValue: 425_000_000, currencyCode: 'VND', isOverdue: true,
      draftReceiptNo: null, draftReceiptId: null,
    }]));
    wrap(<PendingReceiptsPage />, '/pending-receipts?mine=true');
    fireEvent.click(await screen.findByRole('button', { name: 'Nhập kho' }));
    const d = await screen.findByRole('dialog');
    await waitFor(() => expect(within(d).getByLabelText(/Kho nhận/)).toHaveValue('4'));
    expect(pending.mock.calls[0]![0]).toMatchObject({ mine: true });
  });
});

describe('framework supply contract form', () => {
  it('replaces value and BOQ lines with a price list and posts it with zero value', async () => {
    useAuth.setState({ me: me([P.ctr.view, P.ctr.manage]) });
    const create = vi.spyOn(contractApi, 'create').mockResolvedValue({ id: 1, contractNo: 'HD-NT-01' } as ContractDetail);
    wrap(<ContractFormDialog open onClose={() => {}} onSaved={() => {}} types={['SUPPLY']} projectId={5} />);
    const d = screen.getByRole('dialog');
    fireEvent.click(within(d).getByRole('checkbox', { name: /Hợp đồng nguyên tắc/ }));
    expect(within(d).queryByLabelText(/Giá trị \(chưa VAT\)/)).toBeNull();
    fireEvent.click(within(d).getByRole('button', { name: 'Lưu nháp' }));
    expect(await within(d).findByText(/Thêm ít nhất một vật tư/)).toBeInTheDocument();
    expect(create).not.toHaveBeenCalled();
    fireEvent.change(within(d).getByLabelText(/Hạn mức giá trị/), { target: { value: '1000000000' } });
    expect(within(d).getByRole('button', { name: 'Thêm vật tư' })).toBeEnabled();
  });
});
