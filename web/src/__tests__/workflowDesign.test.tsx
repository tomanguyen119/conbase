import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { useState, type ReactNode } from 'react';
import ApprovalsPage from '../pages/approvals/ApprovalsPage';
import { ConditionEditor, describeConditions, toCondForm, toStepCondition, type CondForm } from '../modules/workflow/ConditionEditor';
import { SimulationResultView } from '../modules/workflow/SimulationDialog';
import { slaState } from '../modules/workflow/sla';
import { workflowApi } from '../services/api';
import type { TaskListItem } from '../types/api';
import type { ConditionField, SimulationResult } from '../types/platform';

// V093 – approval workflow aligned with the shared workflow-engine design: conditions, simulation, SLA text, bulk decisions.
const mount = (ui: ReactNode) => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);
};
afterEach(() => vi.restoreAllMocks());

const fields: ConditionField[] = [
  { field: 'amount', label: 'Giá trị chứng từ', type: 'number', options: null },
  { field: 'projectId', label: 'Dự án', type: 'project', options: null },
  { field: 'estimateType', label: 'Loại dự toán', type: 'enum', options: [{ value: 'TENDER', label: 'Dự thầu' }, { value: 'BUDGET', label: 'Ngân sách' }] },
];

describe('SLA text', () => {
  const now = Date.parse('2026-12-18T00:00:00Z');
  it('says how long is left or how late, never colour only', () => {
    expect(slaState(null, now)).toBeNull();
    expect(slaState('2026-12-18T05:00:00', now)).toEqual({ overdue: false, soon: false, text: 'Còn 5 giờ' });
    expect(slaState('2026-12-18T00:30:00Z', now)).toEqual({ overdue: false, soon: true, text: 'Còn 30 phút' });
    expect(slaState('2026-12-15T00:00:00Z', now)).toEqual({ overdue: true, soon: false, text: 'Quá hạn 3 ngày' });
  });
});

describe('step conditions', () => {
  it('converts typed values to the server format and describes them', () => {
    const c: CondForm = { field: 'amount', operator: 'ge', values: ['50.000.000'], labels: {} };
    expect(toStepCondition(c, fields)).toEqual({ field: 'amount', operator: 'ge', values: ['50000000'] });
    expect(toStepCondition({ ...c, values: ['abc'] }, fields)).toMatch(/số không âm/);
    expect(toStepCondition({ ...c, values: [] }, fields)).toMatch(/nhập giá trị/);
    // a value loaded from the server stays invariant until edited
    expect(toStepCondition(toCondForm({ field: 'amount', operator: 'ge', values: ['1000.5'] }), fields)).toEqual({ field: 'amount', operator: 'ge', values: ['1000.5'] });
    const text = describeConditions([c, { field: 'estimateType', operator: 'in', values: ['BUDGET', 'TENDER'], labels: {} }, { field: 'projectId', operator: 'eq', values: ['7'], labels: { 7: 'DA-07 – Nhà xưởng' } }], fields);
    expect(text).toBe('Giá trị chứng từ ≥ 50.000.000 và Loại dự toán thuộc {Ngân sách, Dự thầu} và Dự án = DA-07 – Nhà xưởng');
  });

  it('offers only whitelisted fields and operators and edits a clause with the keyboard', async () => {
    function Host() {
      const [v, setV] = useState<CondForm[]>([]);
      return <ConditionEditor fields={fields} value={v} onChange={setV} stepNo={2} />;
    }
    mount(<Host />);
    expect(screen.getByText(/Không có điều kiện/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Thêm điều kiện' }));
    const field = screen.getByRole('combobox', { name: 'Trường điều kiện 1 của bước 2' });
    expect(within(field).getAllByRole('option').map(o => o.textContent)).toEqual(['Giá trị chứng từ', 'Dự án', 'Loại dự toán']);
    const op = screen.getByRole('combobox', { name: 'Phép so sánh 1 của bước 2' });
    expect(within(op).getAllByRole('option')).toHaveLength(7);
    fireEvent.change(screen.getByRole('textbox', { name: 'Giá trị điều kiện 1 của bước 2' }), { target: { value: '1.000.000' } });
    expect(screen.getByText('Giá trị chứng từ ≥ 1.000.000')).toBeInTheDocument();
    fireEvent.change(field, { target: { value: 'estimateType' } });
    // ids and enums: no ordering operators
    expect(within(screen.getByRole('combobox', { name: 'Phép so sánh 1 của bước 2' })).getAllByRole('option').map(o => o.textContent)).toEqual(['= (bằng)', '≠ (khác)', 'thuộc (thuộc một trong)']);
    fireEvent.change(screen.getByRole('combobox', { name: 'Phép so sánh 1 của bước 2' }), { target: { value: 'in' } });
    fireEvent.click(screen.getByRole('checkbox', { name: 'Ngân sách' }));
    expect(screen.getByText('Loại dự toán thuộc {Ngân sách}')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Xóa điều kiện 1 của bước 2' }));
    expect(screen.getByText(/Không có điều kiện/)).toBeInTheDocument();
  });
});

describe('simulation result', () => {
  it('lists each step with its status in words, reasons, approvers after delegation and SLA', () => {
    const r: SimulationResult = {
      definitionId: 5, workflowCode: 'DT', workflowName: 'Dự toán 3 cấp', versionNo: 2, isDraft: false, requesterUserId: 1, requesterName: 'Người trình', amount: 2_000_000,
      projectId: 3, subject: {}, canSubmit: false, warnings: ['Bước 3 – Hội đồng: Cần 4 người duyệt nhưng chỉ có 3 người phù hợp.'],
      steps: [
        { stepNo: 1, stepName: 'Quản lý trực tiếp', status: 'ACTIVE', reason: null, approverType: 'LINE_MANAGER', approvalMode: 'ANY', requiredApprovals: 1, slaHours: 24, conditionText: null,
          approvers: [{ userId: 9, fullName: 'Người thay', onBehalfOfUserId: 8, onBehalfOfName: 'Trưởng phòng' }] },
        { stepNo: 2, stepName: 'Ngân sách', status: 'SKIPPED_CONDITION', reason: 'Không thỏa điều kiện: Loại dự toán = Ngân sách.', approverType: 'LINE_MANAGER', approvalMode: 'ANY',
          requiredApprovals: 0, slaHours: null, conditionText: 'Loại dự toán = Ngân sách', approvers: [] },
        { stepNo: 3, stepName: 'Hội đồng', status: 'QUORUM_UNREACHABLE', reason: 'Cần 4 người duyệt nhưng chỉ có 3 người phù hợp.', approverType: 'ROLE', approvalMode: 'QUORUM',
          requiredApprovals: 4, slaHours: 72, conditionText: null, approvers: [] },
      ],
    };
    mount(<SimulationResultView result={r} />);
    expect(screen.getByText('Chứng từ sẽ không trình được với dữ liệu này.')).toBeInTheDocument();
    expect(screen.getByText('Sẽ duyệt')).toBeInTheDocument();
    expect(screen.getByText('Bỏ qua – không thỏa điều kiện')).toBeInTheDocument();
    expect(screen.getByText('Không đủ người duyệt')).toBeInTheDocument();
    expect(screen.getByText(/thay Trưởng phòng – đang ủy quyền/)).toBeInTheDocument();
    expect(screen.getByText(/SLA 24 giờ/)).toBeInTheDocument();
  });
});

describe('approval inbox', () => {
  const task = (id: number, o: Partial<TaskListItem> = {}): TaskListItem => ({
    taskId: id, instanceId: 100 + id, documentType: 'COST_ESTIMATE', documentId: id, documentNo: `DT-${id}`, title: `Dự toán ${id}`, amount: 1_000_000, projectId: 3,
    projectName: 'DA', stepNo: 1, stepName: 'Quản lý', submittedByName: 'R', submittedAt: '2026-12-01T00:00:00Z', dueAt: null, isOverdue: false, status: 'PENDING',
    delegatedFromUserId: null, allowReturn: true, allowDelegate: true, requireCommentOnReject: true, ...o,
  });

  it('filters, shows the SLA as text and reports bulk results per item; bulk reject needs a reason', async () => {
    const tasks = vi.spyOn(workflowApi, 'tasks').mockResolvedValue({ items: [task(1, { dueAt: '2020-01-01T00:00:00Z', isOverdue: true }), task(2)], page: 1, pageSize: 20, total: 2 });
    vi.spyOn(workflowApi, 'documentTypes').mockResolvedValue(['COST_ESTIMATE', 'PURCHASE_REQUEST']);
    const bulk = vi.spyOn(workflowApi, 'bulkAct').mockResolvedValue({
      succeeded: 1, failed: 1, items: [{ taskId: 1, ok: true, code: null, message: 'Đã phê duyệt.', instanceStatus: 'APPROVED' },
        { taskId: 2, ok: false, code: 'FORBIDDEN', message: 'Người lập dự toán không được tự phê duyệt.', instanceStatus: null }],
    });
    mount(<ApprovalsPage />);
    expect((await screen.findAllByText(/^Quá hạn \d+ ngày$/)).length).toBeGreaterThan(0);
    expect(screen.getAllByText('Không có hạn').length).toBeGreaterThan(0);

    fireEvent.change(screen.getByRole('combobox', { name: 'Loại chứng từ' }), { target: { value: 'COST_ESTIMATE' } });
    await waitFor(() => expect(tasks).toHaveBeenLastCalledWith(expect.objectContaining({ documentType: 'COST_ESTIMATE' })));
    fireEvent.click(screen.getByRole('checkbox', { name: 'Chỉ việc quá hạn SLA' }));
    await waitFor(() => expect(tasks).toHaveBeenLastCalledWith(expect.objectContaining({ overdue: 'true' })));

    fireEvent.click((await screen.findAllByRole('checkbox', { name: 'Chọn DT-1' }))[0]!);
    fireEvent.click(screen.getAllByRole('checkbox', { name: 'Chọn DT-2' })[0]!);
    expect(screen.getByText('Đã chọn 2 chứng từ')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Từ chối 2 mục' }));
    fireEvent.click(screen.getByRole('button', { name: 'Từ chối tất cả' }));
    expect(await screen.findByText('Vui lòng nhập lý do.')).toBeInTheDocument();
    expect(bulk).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Hủy bỏ' }));

    fireEvent.click(screen.getByRole('button', { name: 'Phê duyệt 2 mục' }));
    fireEvent.click(screen.getByRole('button', { name: 'Phê duyệt tất cả' }));
    await waitFor(() => expect(bulk).toHaveBeenCalledWith([1, 2], 'APPROVE', null));
    const result = await screen.findByRole('list', { name: 'Kết quả từng chứng từ' });
    expect(within(result).getByText(/Thành công: Đã phê duyệt\./)).toBeInTheDocument();
    expect(within(result).getByText(/Không thực hiện: Người lập dự toán không được tự phê duyệt\./)).toBeInTheDocument();
  });
});
