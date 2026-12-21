import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { ProjectLaborCard, ProjectLaborReconciliationCard } from '../modules/finance/ProjectFinanceCards';
import { emptyLaborLine, laborBlockHint, laborLinesError, laborLinesPayload } from '../modules/finance/labor';
import { useAuth } from '../stores/authStore';
import type { Me } from '../types/api';
import type { LaborImportDto, LaborReconciliationRow } from '../types/finance';
import { P } from '../types/permissions';

const me = (permissions: string[]): Me => ({ userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });

type Reply = { status?: number; body: unknown };
let calls: { url: string; method: string; body: unknown }[] = [];
function mockApi(routes: Record<string, Reply | ((method: string) => Reply)>) {
  calls = [];
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const url = String(input instanceof Request ? input.url : input);
    const method = (init?.method ?? 'GET').toUpperCase();
    calls.push({ url, method, body: init?.body ? JSON.parse(String(init.body)) : undefined });
    const key = Object.keys(routes).find(k => url.includes(k));
    const r = key ? routes[key] : { body: { success: true, data: [] } };
    const reply = typeof r === 'function' ? r(method) : r;
    return new Response(JSON.stringify(reply.body), { status: reply.status ?? 200, headers: { 'Content-Type': 'application/json' } });
  });
}
const ok = (data: unknown): Reply => ({ body: { success: true, data } });
const mount = (ui: ReactNode) => render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>{ui}</QueryClientProvider>);

describe('labour batch lines (W2-02)', () => {
  it('ignores empty lines and checks the rest against the batch total', () => {
    expect(laborLinesError([emptyLaborLine()], 100)).toBeUndefined();
    expect(laborLinesPayload([emptyLaborLine()])).toBeUndefined();
    expect(laborLinesError([{ wbsItemId: '', costCodeId: '', amount: '100' }], 100)).toMatch(/WBS hoặc mã chi phí/);
    expect(laborLinesError([{ wbsItemId: '3', costCodeId: '', amount: '60' }], 100)).toMatch(/phải bằng/);
    expect(laborLinesError([{ wbsItemId: '3', costCodeId: '', amount: '60' }, { wbsItemId: '3', costCodeId: '', amount: '40' }], 100)).toMatch(/hai lần/);
    const rows = [{ wbsItemId: '3', costCodeId: '7', amount: '60' }, { wbsItemId: '', costCodeId: '7', amount: '40' }];
    expect(laborLinesError(rows, 100)).toBeUndefined();
    expect(laborLinesPayload(rows)).toEqual([{ wbsItemId: 3, costCodeId: 7, amount: 60 }, { wbsItemId: null, costCodeId: 7, amount: 40 }]);
  });
  it('explains the cost-gate refusals', () => {
    expect(laborBlockHint('WBS_SETTLED')).toMatch(/quyết toán/);
    expect(laborBlockHint('PROJECT_NOT_OPEN')).toMatch(/đóng/);
    expect(laborBlockHint('VALIDATION')).toBeUndefined();
  });
});

describe('ProjectLaborCard', () => {
  beforeEach(() => useAuth.setState({ me: me([P.fin.reportView, P.fin.costImport]), status: 'authenticated' }));
  afterEach(() => vi.restoreAllMocks());

  const batch: LaborImportDto = {
    id: 5, fiscalPeriodId: 2, periodCode: '2026-06', hrOnlineBatchRef: 'HRO-1', employeeCount: 10, amount: 100, importedAt: '2026-06-30T00:00:00Z', importedByName: 'KT',
    lines: [
      { laborImportId: 5, sourceLineId: 1, wbsItemId: 3, wbsCode: 'M1', wbsName: 'Móng', costCodeId: 7, costCode: 'NC01', costName: 'Nhân công', amount: 60 },
      { laborImportId: 5, sourceLineId: 2, wbsItemId: null, wbsCode: null, wbsName: null, costCodeId: null, costCode: null, costName: null, amount: 40 },
    ],
  };

  it('shows the WBS / CBS of each batch line and the cost-gate refusal with guidance', async () => {
    mockApi({
      '/api/projects/9/labor-costs': m => m === 'POST'
        ? { status: 422, body: { success: false, data: null, error: { code: 'WBS_SETTLED', message: 'Hạng mục WBS M1 đã quyết toán chi phí (QT-1).' } } }
        : ok([batch]),
      '/api/finance/fiscal-periods': ok([{ id: 2, periodCode: '2026-06', startDate: '2026-06-01', endDate: '2026-06-30', isClosed: false, closedAt: null }]),
      '/api/projects/9/wbs': ok({ items: [{ id: 3, wbsCode: 'M1', wbsName: 'Móng', status: 'ACTIVE', isCostBearing: true }] }),
      '/api/finance/cost-codes': ok([{ id: 7, costCode: 'NC01', costName: 'Nhân công', parentId: null, costElement: 'LABOR', isActive: true }]),
    });
    mount(<ProjectLaborCard projectId={9} />);
    const table = await screen.findByTestId('labor-imports');
    expect(within(table).getByText(/M1 – Móng/)).toBeInTheDocument();
    expect(within(table).getByText('Chưa phân bổ')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: /Nhập từ HrOnline/ }));
    await waitFor(() => expect(screen.getByRole('option', { name: /2026-06/ })).toBeInTheDocument());
    fireEvent.change(screen.getAllByRole('combobox')[0], { target: { value: '2' } });
    const inputs = screen.getAllByRole('textbox');
    fireEvent.change(inputs[0], { target: { value: 'HRO-2' } });
    fireEvent.change(inputs[1], { target: { value: '10' } });
    fireEvent.change(inputs[2], { target: { value: '100' } });
    fireEvent.click(screen.getByRole('button', { name: /Thêm dòng/ }));
    await waitFor(() => expect(screen.getByRole('option', { name: 'M1 – Móng' })).toBeInTheDocument());
    fireEvent.change(screen.getByLabelText('Hạng mục WBS dòng 1'), { target: { value: '3' } });
    fireEvent.change(screen.getByLabelText('Số tiền dòng 1'), { target: { value: '100' } });
    fireEvent.click(screen.getByRole('button', { name: 'Ghi nhận' }));

    const err = await screen.findByTestId('labor-error');
    expect(err).toHaveTextContent('đã quyết toán chi phí');
    expect(err).toHaveTextContent('chọn hạng mục WBS khác');
    const post = calls.find(c => c.method === 'POST')!;
    expect(post.body).toMatchObject({ fiscalPeriodId: 2, hrOnlineBatchRef: 'HRO-2', employeeCount: 10, amount: 100, lines: [{ wbsItemId: 3, costCodeId: null, amount: 100 }] });
  });
});

describe('ProjectLaborReconciliationCard', () => {
  beforeEach(() => useAuth.setState({ me: me([P.fin.reportView]), status: 'authenticated' }));
  afterEach(() => vi.restoreAllMocks());

  it('lists person-days next to labour batches per period without any unit rate', async () => {
    const row = (r: Partial<LaborReconciliationRow>): LaborReconciliationRow => ({
      fiscalPeriodId: 2, periodCode: '2026-06', startDate: '2026-06-01', endDate: '2026-06-30', confirmedDiaryDays: 2, confirmedPersonDays: 30,
      unconfirmedDiaryDays: 1, unconfirmedPersonDays: 5, laborBatches: 2, laborEmployeeCount: 20, laborAmount: 150_000_000, coverage: 'BOTH', ...r,
    });
    mockApi({
      '/api/projects/9/labor-reconciliation': ok([row({}), row({ fiscalPeriodId: 3, periodCode: '2026-07', confirmedDiaryDays: 0, confirmedPersonDays: 0, unconfirmedDiaryDays: 0, unconfirmedPersonDays: 0, coverage: 'LABOR_ONLY' })]),
      '/api/finance/fiscal-periods': { status: 403, body: { success: false, data: null, error: { code: 'FORBIDDEN', message: 'Không có quyền' } } },
    });
    mount(<ProjectLaborReconciliationCard projectId={9} />);
    const table = await screen.findByTestId('labor-reconciliation');
    expect(within(table).getByText('2 / 30')).toBeInTheDocument();
    expect(within(table).getByText('Có công và có chi phí')).toBeInTheDocument();
    expect(within(table).getByText('Có chi phí, không có nhật ký')).toBeInTheDocument();
    expect(table).not.toHaveTextContent(/đơn giá/i);
    expect(calls.some(c => c.url.includes('/api/projects/9/labor-reconciliation'))).toBe(true);
  });
});
