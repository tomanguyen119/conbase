import { afterEach, beforeAll, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import WorkflowDesignerPage from '../pages/admin/WorkflowDesignerPage';
import WorkflowConfigPage from '../pages/admin/WorkflowConfigPage';
import { SimulationResultView } from '../modules/workflow/SimulationDialog';
import { workflowConfigApi } from '../services/platformApi';
import type { DefinitionDto, SimulationResult } from '../types/platform';

// V094 – approval workflow diagram designer (React Flow canvas + palette + properties panel).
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
          <Route path="/admin/workflows" element={<WorkflowConfigPage />} />
          <Route path="/admin/workflows/:id" element={<WorkflowDesignerPage />} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  );
};
const stubs = () => {
  vi.spyOn(workflowConfigApi, 'documentTypes').mockResolvedValue(['PURCHASE_REQUEST', 'ESTIMATE_VERSION']);
  vi.spyOn(workflowConfigApi, 'conditionFields').mockResolvedValue([{ field: 'amount', label: 'Giá trị chứng từ', type: 'number', options: null }]);
};
const panel = () => screen.getByRole('complementary', { name: 'Thuộc tính' });
const palette = () => screen.getByRole('complementary', { name: 'Thành phần sơ đồ' });

const saved: DefinitionDto = {
  id: 7, workflowCode: 'DT', workflowName: 'Dự toán theo giá trị', documentType: 'ESTIMATE_VERSION', companyId: null, branchId: null, projectId: 3, minAmount: null, maxAmount: null,
  priority: 0, isActive: true, versionNo: 2, scopeLabel: 'DA-01 – Nhà xưởng',
  steps: [{ id: 1, stepNo: 1, stepName: 'Trưởng phòng', approvalMode: 'ANY', approverType: 'LINE_MANAGER', approverRoleId: null, approverRoleName: null, approverUserId: null,
    approverUserName: null, minAmount: null, slaHours: 24, allowDelegate: true, escalateToRoleId: null, skipIfApproved: false, managerLevel: 1, quorumCount: null, conditions: [],
    conditionText: null, allowReturn: true, requireCommentOnReject: true, nodeId: 'a1' }],
  graph: {
    nodes: [
      { id: 's', type: 'start', x: 0, y: 0, name: null },
      { id: 'c', type: 'condition', x: 0, y: 170, name: 'Giá trị', branches: [{ id: 'b1', label: 'Từ 1 tỷ', conditions: [{ field: 'amount', operator: 'ge', values: ['1000000000'] }], conditionText: 'Giá trị chứng từ ≥ 1.000.000.000' }] },
      { id: 'a1', type: 'approval', x: -145, y: 340, name: 'Trưởng phòng', step: { stepNo: 1, stepName: 'Trưởng phòng', approvalMode: 'ANY', approverType: 'LINE_MANAGER', approverRoleId: null,
        approverUserId: null, minAmount: null, slaHours: 24, allowDelegate: true, escalateToRoleId: null, skipIfApproved: false, managerLevel: 1, quorumCount: null, conditions: [], allowReturn: true, requireCommentOnReject: true } },
      { id: 'ok', type: 'approved', x: 0, y: 510, name: null },
    ],
    edges: [{ source: 's', sourceHandle: null, target: 'c' }, { source: 'c', sourceHandle: 'b1', target: 'a1' }, { source: 'c', sourceHandle: 'else', target: 'ok' },
      { source: 'a1', sourceHandle: null, target: 'ok' }],
  },
} as DefinitionDto;

describe('workflow designer', () => {
  it('starts from Bắt đầu → one step → Đã duyệt, reports a node that is not connected and saves the diagram with its nodes and lines', async () => {
    stubs();
    const save = vi.spyOn(workflowConfigApi, 'save').mockResolvedValue(1 as never);
    mount('/admin/workflows/new');
    expect(await screen.findByRole('heading', { name: 'Thiết kế quy trình mới' })).toBeInTheDocument();
    expect(within(panel()).getByText('Sơ đồ hợp lệ về cấu trúc.')).toBeInTheDocument();

    // a node added with nothing selected is not connected yet
    fireEvent.click(within(palette()).getByRole('button', { name: /^Điều kiện/ }));
    fireEvent.click(screen.getByRole('button', { name: 'Tạo quy trình' }));
    expect(await screen.findByText(/Nhập mã và tên quy trình/)).toBeInTheDocument();
    expect(save).not.toHaveBeenCalled();

    // undo removes it again
    fireEvent.click(screen.getByRole('button', { name: 'Hoàn tác' }));
    fireEvent.change(within(panel()).getByLabelText(/^Mã quy trình/), { target: { value: 'MH' } });
    fireEvent.change(within(panel()).getByLabelText(/^Tên quy trình/), { target: { value: 'Mua hàng' } });
    fireEvent.click(screen.getByRole('button', { name: 'Tạo quy trình' }));
    await waitFor(() => expect(save).toHaveBeenCalledTimes(1));
    const input = save.mock.calls[0]![0];
    expect(input.steps).toEqual([]);
    expect(input.graph!.nodes.map(n => n.type)).toEqual(['start', 'approval', 'approved']);
    expect(input.graph!.edges).toHaveLength(2);
    const step = input.graph!.nodes[1]!.step!;
    expect(step).toMatchObject({ stepName: 'Bước duyệt 1', approverType: 'LINE_MANAGER', managerLevel: 1, slaHours: 24 });
  });

  it('a palette node added after a condition is not saved while its branch has no condition', async () => {
    stubs();
    const save = vi.spyOn(workflowConfigApi, 'save').mockResolvedValue(1 as never);
    mount('/admin/workflows/new');
    await screen.findByRole('heading', { name: 'Thiết kế quy trình mới' });
    fireEvent.change(within(panel()).getByLabelText(/^Mã quy trình/), { target: { value: 'MH' } });
    fireEvent.change(within(panel()).getByLabelText(/^Tên quy trình/), { target: { value: 'Mua hàng' } });
    fireEvent.click(within(palette()).getByRole('button', { name: /^Điều kiện/ }));
    fireEvent.click(within(palette()).getByRole('button', { name: /^Không duyệt/ }));
    // nothing connected yet → structure problems listed in words once the selection is cleared
    fireEvent.click(screen.getByRole('button', { name: 'Tạo quy trình' }));
    expect(await screen.findByRole('alert')).toBeInTheDocument();
    expect(save).not.toHaveBeenCalled();
  });

  it('opens a saved diagram with its scope, branch and step, read from the definition', async () => {
    stubs();
    vi.spyOn(workflowConfigApi, 'definitions').mockResolvedValue([saved]);
    mount('/admin/workflows/7');
    expect(await screen.findByText(/Dự toán theo giá trị \(DT · v2\)/)).toBeInTheDocument();
    expect(within(panel()).getByLabelText(/^Mã quy trình/)).toBeDisabled();
    expect(within(panel()).getByDisplayValue('DA-01 – Nhà xưởng')).toBeInTheDocument();
    expect(screen.getAllByText('Từ 1 tỷ').length).toBeGreaterThan(0);
    expect(screen.getByText('Trưởng phòng')).toBeInTheDocument();
  });

  it('list: shows the project name, the diagram summary and opens the designer', async () => {
    stubs();
    vi.spyOn(workflowConfigApi, 'definitions').mockResolvedValue([saved]);
    mount('/admin/workflows');
    expect(await screen.findByText(/Dự án DA-01 – Nhà xưởng/)).toBeInTheDocument();
    expect(screen.getByText('Sơ đồ · 1 bước duyệt · 1 điều kiện')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Sửa sơ đồ Dự toán theo giá trị' }));
    expect(await screen.findByText(/Dự toán theo giá trị \(DT · v2\)/)).toBeInTheDocument();
  });

  it('simulation lists the path on the diagram with the branch taken', () => {
    const r = {
      definitionId: null, workflowCode: '', workflowName: 'Nháp', versionNo: null, isDraft: true, requesterUserId: 1, requesterName: 'R', amount: 5, projectId: null, subject: {},
      canSubmit: true, warnings: [], steps: [], outcome: 'APPROVED',
      route: [{ nodeId: 's', type: 'start', name: null, branch: null }, { nodeId: 'c', type: 'condition', name: 'Giá trị', branch: 'Trường hợp khác' },
        { nodeId: 'ok', type: 'approved', name: null, branch: null }],
    } as SimulationResult;
    render(<SimulationResultView result={r} />);
    const path = screen.getByRole('list', { name: 'Đường đi trên sơ đồ' });
    expect(within(path).getByText('Bắt đầu')).toBeInTheDocument();
    expect(within(path).getByText('(Trường hợp khác)')).toBeInTheDocument();
    expect(within(path).getByText('Đã duyệt')).toBeInTheDocument();
  });
});
