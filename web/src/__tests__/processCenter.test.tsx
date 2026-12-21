import { afterEach, beforeAll, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import ProcessCenterPage from '../pages/process/ProcessCenterPage';
import DocumentTracePage from '../pages/process/DocumentTracePage';
import { DocumentTraceButton, ProcessMapButton } from '../modules/processCenter/ProcessButtons';
import { processCenterUrl, stepEdges, stepListLink, stepNodes, traceNodes, traceUrl, COL_W, ROW_H } from '../modules/processCenter/layout';
import { processCenterApi } from '../services/processCenterApi';
import type { DocumentTraceResult, ProcessModuleView, ProcessStepDetail } from '../types/processCenter';

// Đợt 3 – Business Process Center (levels 1–4).
beforeAll(() => {
  // jsdom has no layout: React Flow needs these to mount
  globalThis.ResizeObserver ??= class { observe() {} unobserve() {} disconnect() {} } as unknown as typeof ResizeObserver;
  (globalThis as unknown as { DOMMatrixReadOnly: unknown }).DOMMatrixReadOnly ??= class { m22 = 1; constructor() {} };
});
afterEach(() => vi.restoreAllMocks());

const mount = (path: string) => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(
    <QueryClientProvider client={qc}>
      <MemoryRouter initialEntries={[path]}>
        <Routes>
          <Route path="/process-center" element={<ProcessCenterPage />} />
          <Route path="/process-center/trace/:docType/:id" element={<DocumentTracePage />} />
          <Route path="/process-center/:module" element={<ProcessCenterPage />} />
          <Route path="/purchase-orders" element={<ProcessMapButton module="procurement" />} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  );
};

const view: ProcessModuleView = {
  key: 'procurement', name: 'Mua sắm', description: 'Đề nghị mua → đơn hàng', projectId: null,
  steps: [
    { key: 'proc.pr', module: 'procurement', name: 'Đề nghị mua', supported: true, projectFiltered: true, external: false, col: 0, row: 0, docType: 'PURCHASE_REQUEST', traceType: 'PURCHASE_REQUEST',
      listRoute: '/purchase-requests?requestType=PURCHASE', total: 3, pendingTotal: 2,
      counts: [{ status: 'DRAFT', label: 'Nháp', count: 1, pending: true }, { status: 'PENDING_APPROVAL', label: 'Chờ duyệt', count: 1, pending: true }, { status: 'APPROVED', label: 'Đã duyệt', count: 1, pending: false }] },
    { key: 'proc.po', module: 'procurement', name: 'Đơn hàng', supported: true, projectFiltered: true, external: false, col: 1, row: 0, docType: 'PURCHASE_ORDER', traceType: 'PURCHASE_ORDER',
      listRoute: '/purchase-orders', total: 0, pendingTotal: 0, counts: [{ status: 'DRAFT', label: 'Nháp', count: 0, pending: true }] },
    { key: 'inv.coq', module: 'inventory', name: 'Hồ sơ CO/CQ', supported: false, projectFiltered: true, external: true, col: 2, row: 0, docType: null, traceType: null, listRoute: null,
      total: null, pendingTotal: null, counts: [] },
  ],
  edges: [{ from: 'proc.pr', to: 'proc.po', label: 'mua trực tiếp' }],
};

describe('process center helpers', () => {
  it('builds URLs, list links with the project filter, and the diagram layouts', () => {
    expect(processCenterUrl()).toBe('/process-center');
    expect(processCenterUrl('procurement', 5, 'proc.po')).toBe('/process-center/procurement?projectId=5&step=proc.po');
    expect(traceUrl('PURCHASE_ORDER', 9)).toBe('/process-center/trace/PURCHASE_ORDER/9');
    expect(stepListLink({ listRoute: '/purchase-requests?requestType=PURCHASE', projectFiltered: true }, 5)).toBe('/purchase-requests?requestType=PURCHASE&projectId=5');
    expect(stepListLink({ listRoute: '/payment-plans', projectFiltered: false }, 5)).toBe('/payment-plans');
    expect(stepListLink({ listRoute: '/projects/{projectId}?tab=diary', projectFiltered: true }, null)).toBeNull();
    expect(stepListLink({ listRoute: '/projects/{projectId}?tab=diary', projectFiltered: true }, 7)).toBe('/projects/7?tab=diary');
    const nodes = stepNodes(view, 'proc.po');
    expect(nodes.map(n => n.position)).toEqual([{ x: 0, y: 0 }, { x: COL_W, y: 0 }, { x: 2 * COL_W, y: 0 }]);
    expect(nodes[1].data.selected).toBe(true);
    expect(stepEdges(view)).toEqual([expect.objectContaining({ source: 'proc.pr', target: 'proc.po', label: 'mua trực tiếp' })]);
    expect(ROW_H).toBeGreaterThan(0);
  });

  it('lays the document chain out in columns by distance from the start document', () => {
    const t = { docType: 'PURCHASE_ORDER', id: 1, truncated: false, maxDepth: 4, maxNodes: 200, edges: [], nodes: [
      { key: 'a', depth: -1 }, { key: 'b', depth: 0 }, { key: 'c', depth: 1 }, { key: 'd', depth: 1 },
    ] } as unknown as DocumentTraceResult;
    const pos = Object.fromEntries(traceNodes(t).map(n => [n.id, n.position]));
    expect(pos.a.x).toBeLessThan(pos.b.x);
    expect(pos.c.x).toBe(pos.d.x);
    expect(pos.c.y).not.toBe(pos.d.y);
  });

  it('the list-page button keeps the project of the list and the document button opens the chain', () => {
    mount('/purchase-orders?projectId=12');
    expect(screen.getByRole('link', { name: /Sơ đồ nghiệp vụ/ })).toHaveAttribute('href', '/process-center/procurement?projectId=12');
    render(<MemoryRouter><DocumentTraceButton type="AP_INVOICE" id={4} /></MemoryRouter>);
    expect(screen.getByRole('link', { name: /Chuỗi chứng từ/ })).toHaveAttribute('href', '/process-center/trace/AP_INVOICE/4');
  });
});

describe('process center pages', () => {
  it('level 1 shows the modules of the value chain with their pending documents', async () => {
    vi.spyOn(processCenterApi, 'map').mockResolvedValue({ projectId: null, modules: [
      { key: 'procurement', name: 'Mua sắm', description: 'Mua hàng', order: 4, linkOnly: false, linkRoute: null, pendingCount: 2, steps: 9, unsupportedSteps: 0 },
      { key: 'cash', name: 'Thanh toán / Công nợ', description: 'Chi tiền', order: 8, linkOnly: false, linkRoute: null, pendingCount: 0, steps: 6, unsupportedSteps: 1 },
      { key: 'reports', name: 'Báo cáo', description: 'Báo cáo', order: 10, linkOnly: true, linkRoute: '/reports', pendingCount: null, steps: 0, unsupportedSteps: 0 },
    ] });
    mount('/process-center');
    const card = await screen.findByTestId('module-procurement');
    expect(card).toHaveAttribute('href', '/process-center/procurement');
    expect(within(card).getByText('2 chờ xử lý')).toBeInTheDocument();
    expect(within(screen.getByTestId('module-cash')).getByText('1/6 bước chưa hỗ trợ')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: /Báo cáo/ })).toHaveAttribute('href', '/reports');
  });

  it('level 2 draws the steps with their counts and an unsupported step as "chưa hỗ trợ"; level 3 shows rules and the approval workflow', async () => {
    vi.spyOn(processCenterApi, 'module').mockResolvedValue(view);
    const detail: ProcessStepDetail = {
      key: 'proc.pr', module: 'procurement', moduleName: 'Mua sắm', name: 'Đề nghị mua', purpose: 'Công trường đề nghị mua vật tư.', supported: true, roles: ['Chỉ huy trưởng'],
      tenantRoles: ['Phòng vật tư'], inputs: ['Dự toán'], outputs: ['Đề nghị mua đã duyệt'], rules: [{ code: 'PR_NO_LINES', text: 'Không trình đề nghị không có dòng.' }],
      docType: 'PURCHASE_REQUEST', listRoute: '/purchase-requests?requestType=PURCHASE', traceType: 'PURCHASE_REQUEST', projectFiltered: true, projectId: 5, total: 3,
      counts: view.steps[0].counts,
      workflows: [{ id: 1, workflowCode: 'PR', workflowName: 'Duyệt đề nghị mua', versionNo: 2, scopeLabel: null, minAmount: null, maxAmount: null, priority: 0,
        steps: [{ stepNo: 1, stepName: 'Trưởng phòng', approvalMode: 'ANY', approverType: 'ROLE', approverRoleName: 'Trưởng phòng vật tư', minAmount: null, slaHours: 24, conditionText: null }] }],
    };
    const step = vi.spyOn(processCenterApi, 'step').mockResolvedValue(detail);
    mount('/process-center/procurement?projectId=5&step=proc.pr');
    const pr = await screen.findByTestId('step-proc.pr');
    expect(within(pr).getByText('Chờ duyệt')).toBeInTheDocument();
    expect(within(screen.getByTestId('step-inv.coq')).getByText('chưa hỗ trợ')).toBeInTheDocument();
    const panel = await screen.findByRole('complementary', { name: 'Chi tiết bước quy trình' });
    await waitFor(() => expect(within(panel).getByText('PR_NO_LINES')).toBeInTheDocument());
    expect(step).toHaveBeenCalledWith('proc.pr', 5);
    expect(within(panel).getByText('Duyệt đề nghị mua', { exact: false })).toBeInTheDocument();
    expect(within(panel).getByText(/Trưởng phòng vật tư/)).toBeInTheDocument();
    expect(within(panel).getByRole('link', { name: /Mở danh sách/ })).toHaveAttribute('href', '/purchase-requests?requestType=PURCHASE&projectId=5');
  });

  it('level 4 lists the chain and shows a document the user may not see without number or amount', async () => {
    vi.spyOn(processCenterApi, 'trace').mockResolvedValue({ docType: 'PURCHASE_ORDER', id: 1, truncated: false, maxDepth: 4, maxNodes: 200,
      nodes: [
        { key: 'PURCHASE_ORDER:1', visible: true, docType: 'PURCHASE_ORDER', typeLabel: 'Đơn hàng', id: 1, title: 'Đơn hàng PO-001', docNo: 'PO-001', status: 'APPROVED', amount: 1000,
          currencyCode: 'VND', docDate: '2026-12-01', projectCode: 'DA1', route: '/purchase-orders/1', depth: 0, isStart: true },
        { key: 'hidden-1', visible: false, docType: null, typeLabel: null, id: null, title: 'Không có quyền xem', docNo: null, status: null, amount: null, currencyCode: null,
          docDate: null, projectCode: null, route: null, depth: 1, isStart: false },
      ],
      edges: [{ from: 'PURCHASE_ORDER:1', to: 'hidden-1', label: null }] });
    mount('/process-center/trace/PURCHASE_ORDER/1');
    const table = await screen.findByRole('table');
    expect(within(table).getByRole('link', { name: 'Đơn hàng PO-001' })).toHaveAttribute('href', '/purchase-orders/1');
    const hiddenRow = within(table).getByText('Không có quyền xem').closest('tr')!;
    expect(within(hiddenRow).queryByRole('link')).toBeNull();
    expect(hiddenRow.textContent).toContain('—');
  });
});
