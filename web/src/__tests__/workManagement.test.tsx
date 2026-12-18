import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { WorkManagementPage } from '../pages/work/WorkManagementPage';
import { dueTone, mentionIds, renderMentions, taskProblems, workflowTargets } from '../modules/work/labels';
import { workflowProblems } from '../modules/work/WorkflowSettings';
import { TaskFormDialog } from '../modules/work/TaskFormDialog';
import { workApi } from '../services/workApi';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { TaskDetail, TaskStatusDto, TaskWorkflow, WorkTaskItem } from '../types/work';

const me = (permissions: string[]): Me => ({ userId: 7, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const mount = (ui: ReactNode, path: string) => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter initialEntries={[path]}>{ui}</MemoryRouter></QueryClientProvider>);
};
const st = (statusCode: string, statusName: string, category: TaskStatusDto['category'], sortOrder: number, o: Partial<TaskStatusDto> = {}): TaskStatusDto =>
  ({ id: sortOrder, statusCode, statusName, category, sortOrder, wipLimit: null, isDefault: statusCode === 'TODO', isActive: true, ...o });
const workflow: TaskWorkflow = {
  statuses: [st('TODO', 'Cần làm', 'TODO', 10), st('IN_PROGRESS', 'Đang làm', 'IN_PROGRESS', 20, { wipLimit: 2 }), st('REVIEW', 'Chờ kiểm tra', 'IN_PROGRESS', 30),
    st('DONE', 'Hoàn thành', 'DONE', 40), st('CANCELLED', 'Đã hủy', 'CANCELLED', 50)],
  transitions: [],
};
const item = (id: number, statusCode: string, o: Partial<WorkTaskItem> = {}): WorkTaskItem => ({
  id, taskNo: `CV-2026-0000${id}`, projectId: 3, projectCode: 'DA-01', projectName: 'Nhà xưởng A', parentTaskId: null, title: `Việc ${id}`, priority: 'HIGH', statusCode,
  statusName: workflow.statuses.find(s => s.statusCode === statusCode)!.statusName, category: workflow.statuses.find(s => s.statusCode === statusCode)!.category,
  assigneeUserId: 7, assigneeName: 'U', startDate: null, dueDate: '2026-12-20', progressPercent: 0, estimatedHours: null, subtaskCount: 0, subtaskDone: 0,
  checklistTotal: 2, checklistDone: 1, commentCount: 0, overdue: false, sortOrder: id * 10, requiresApproval: false, myRole: 'ASSIGNEE', rowVersion: `rv${id}`, ...o,
});
const detail = (o: Partial<TaskDetail> = {}): TaskDetail => ({
  task: { id: 1, taskNo: 'CV-2026-00001', projectId: 3, projectCode: 'DA-01', projectName: 'Nhà xưởng A', parentTaskId: null, parentTitle: null, title: 'Đổ bê tông sàn',
    description: 'Mác 300', priority: 'HIGH', statusCode: 'TODO', statusName: 'Cần làm', category: 'TODO', assigneeUserId: 7, assigneeName: 'U', wbsItemId: null, wbsCode: null,
    wbsName: null, startDate: null, dueDate: '2026-12-20', actualStart: null, completedAt: null, progressPercent: 0, estimatedHours: 8, reminderAt: null,
    requiresApproval: true, isMilestone: false, createdBy: 1, createdByName: 'Admin', createdAt: '2026-12-01T01:00:00Z', overdue: false, rowVersion: 'AAAA' },
  can: { canEdit: false, canWork: true, canComment: true, canApprove: false },
  members: [{ id: 5, userId: 9, fullName: 'Lan', memberRole: 'APPROVER' }], checklist: [], subtasks: [], history: [], comments: [], attachments: [],
  allowedStatusCodes: ['IN_PROGRESS', 'REVIEW', 'DONE', 'CANCELLED'], ...o,
});

beforeEach(() => {
  vi.spyOn(workApi, 'workflow').mockResolvedValue(workflow);
});
afterEach(() => { vi.restoreAllMocks(); useAuth.setState({ me: null }); });

describe('work rules shared with the server', () => {
  it('moves freely without configured transitions, otherwise only along them', () => {
    expect(workflowTargets(workflow.statuses, [], 'TODO')).toEqual(['IN_PROGRESS', 'REVIEW', 'DONE', 'CANCELLED']);
    const t = [{ fromStatusCode: 'TODO', toStatusCode: 'IN_PROGRESS' }, { fromStatusCode: 'IN_PROGRESS', toStatusCode: 'REVIEW' }];
    expect(workflowTargets(workflow.statuses, t, 'TODO')).toEqual(['IN_PROGRESS']);
    expect(workflowTargets(workflow.statuses.map(s => s.statusCode === 'IN_PROGRESS' ? { ...s, isActive: false } : s), t, 'TODO')).toEqual([]);
  });
  it('reads mentions and renders them with names', () => {
    expect(mentionIds('Nhờ @[12] và @[12], @[3] xem')).toEqual([12, 3]);
    expect(renderMentions('@[12] xem giúp', new Map([[12, 'Lan']]))).toBe('@Lan xem giúp');
  });
  it('colours due dates and validates the form', () => {
    const today = new Date(2026, 11, 18);
    expect(dueTone('2026-12-17', 'TODO', today)).toBe('danger');
    expect(dueTone('2026-12-20', 'IN_PROGRESS', today)).toBe('warning');
    expect(dueTone('2026-12-17', 'DONE', today)).toBe('neutral');
    expect(taskProblems({ title: ' ', startDate: '2026-12-10', dueDate: '2026-12-01', estimatedHours: -1 })).toEqual({
      title: 'Vui lòng nhập tên công việc.', dueDate: 'Hạn hoàn thành phải sau ngày bắt đầu.', estimatedHours: 'Giờ ước tính không hợp lệ.' });
  });
  it('checks a workflow before saving', () => {
    const s = workflow.statuses.map(x => ({ statusCode: x.statusCode, statusName: x.statusName, category: x.category, sortOrder: x.sortOrder, wipLimit: x.wipLimit, isDefault: x.isDefault, isActive: x.isActive }));
    expect(workflowProblems(s, [])).toEqual([]);
    expect(workflowProblems(s.map(x => ({ ...x, isDefault: false })), [])).toContain('Cần đúng một trạng thái bắt đầu, đang dùng, thuộc nhóm Cần làm.');
    expect(workflowProblems(s.map(x => x.category === 'DONE' ? { ...x, isActive: false } : x), [])).toContain('Cần ít nhất một trạng thái đang dùng thuộc nhóm Hoàn thành.');
    expect(workflowProblems(s, [{ fromStatusCode: 'TODO', toStatusCode: 'IN_PROGRESS' }])[0]).toMatch(/^Không có bước chuyển nào dẫn tới: Chờ kiểm tra/);
    expect(workflowProblems([...s, { ...s[1], statusCode: 'in progress' }], [])).toContain('Mã trạng thái: chữ in hoa, số, gạch dưới; 2–30 ký tự, bắt đầu bằng chữ.');
  });
});

describe('work management page', () => {
  it('shows my work with its counters and filters overdue tasks', async () => {
    useAuth.setState({ me: me([P.work.view]) });
    vi.spyOn(workApi, 'my').mockResolvedValue({
      summary: { open: 2, overdue: 1, dueToday: 0, dueThisWeek: 1, noDueDate: 0, watching: 1 },
      items: [item(1, 'TODO', { overdue: true }), item(2, 'IN_PROGRESS'), item(3, 'TODO', { myRole: 'WATCHER', title: 'Việc theo dõi' })],
    });
    mount(<WorkManagementPage />, '/work-management');
    expect(await screen.findByText('Việc 1')).toBeInTheDocument();
    expect(screen.getByText('Việc 2')).toBeInTheDocument();
    expect(screen.queryByText('Việc theo dõi')).toBeNull();
    expect(screen.queryByRole('button', { name: 'Thêm công việc' })).toBeNull();
    expect(screen.queryByRole('tab', { name: 'Quy trình' })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: /Quá hạn/ }));
    expect(screen.queryByText('Việc 2')).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: /Đang theo dõi/ }));
    expect(screen.getByText('Việc theo dõi')).toBeInTheDocument();
  });

  it('shows WIP on the board and moves a card with the keyboard alternative', async () => {
    useAuth.setState({ me: me([P.work.view]) });
    vi.spyOn(workApi, 'board').mockResolvedValue({
      projectId: 3, projectLabel: 'DA-01 – Nhà xưởng A', truncated: false, items: [item(1, 'TODO'), item(2, 'IN_PROGRESS'), item(4, 'IN_PROGRESS', { myRole: null }), item(5, 'TODO', { requiresApproval: true })],
      columns: workflow.statuses.map(s => ({ status: s, count: s.statusCode === 'IN_PROGRESS' ? 2 : s.statusCode === 'TODO' ? 1 : 0, overLimit: false })),
    });
    const move = vi.spyOn(workApi, 'status').mockResolvedValue(detail());
    mount(<WorkManagementPage />, '/work-management?view=board&project=3');
    const doing = await screen.findByRole('region', { name: 'Đang làm' });
    expect(within(doing).getByText('2 / 2')).toBeInTheDocument();
    // a task the user does not take part in cannot be moved by them (not a manager)
    expect(screen.queryByLabelText('Chuyển trạng thái CV-2026-00004')).toBeNull();
    const select = screen.getByLabelText('Chuyển trạng thái CV-2026-00001') as HTMLSelectElement;
    // cancelling is for task managers only
    expect([...select.options].map(o => o.value)).not.toContain('CANCELLED');
    expect([...select.options].map(o => o.value)).toContain('DONE');
    // the assignee of a task that needs approval cannot close it (four-eyes) – only send it on for review
    const own = [...(screen.getByLabelText('Chuyển trạng thái CV-2026-00005') as HTMLSelectElement).options].map(o => o.value);
    expect(own).toContain('REVIEW');
    expect(own).not.toContain('DONE');
    fireEvent.change(select, { target: { value: 'IN_PROGRESS' } });
    await waitFor(() => expect(move).toHaveBeenCalledWith(1, 'IN_PROGRESS', 'rv1'));
  });

  it('opens a task, blocks self-approval in the UI and sends a comment with a retry-safe id', async () => {
    useAuth.setState({ me: me([P.work.view]) });
    vi.spyOn(workApi, 'my').mockResolvedValue({ summary: { open: 1, overdue: 0, dueToday: 0, dueThisWeek: 0, noDueDate: 0, watching: 0 }, items: [item(1, 'TODO')] });
    vi.spyOn(workApi, 'get').mockResolvedValue(detail());
    const send = vi.spyOn(workApi, 'comment').mockResolvedValue(detail({ comments: [{ id: 1, body: '@[9] xem giúp', createdBy: 7, createdByName: 'U', createdAt: '2026-12-18T01:00:00Z', editedAt: null }] }));
    mount(<WorkManagementPage />, '/work-management?task=1');
    const dialog = await screen.findByRole('dialog');
    expect(await within(dialog).findByText('Đổ bê tông sàn')).toBeInTheDocument();
    expect(within(dialog).getByText(/chỉ người duyệt/)).toBeInTheDocument();
    expect(within(dialog).queryByRole('button', { name: 'Sửa' })).toBeNull();
    fireEvent.click(within(dialog).getByRole('tab', { name: /Bình luận/ }));
    fireEvent.click(within(dialog).getByRole('button', { name: '@Lan' }));
    fireEvent.click(within(dialog).getByRole('button', { name: 'Gửi' }));
    await waitFor(() => expect(send).toHaveBeenCalledWith(1, '@[9]', expect.stringMatching(/^[a-f0-9]{32}$/)));
    expect(await within(dialog).findByText('@Lan xem giúp')).toBeInTheDocument();
  });

  it('lets a workflow administrator edit statuses and WIP limits', async () => {
    useAuth.setState({ me: me([P.work.view, P.work.manage, P.work.config]) });
    vi.spyOn(workApi, 'my').mockResolvedValue({ summary: { open: 0, overdue: 0, dueToday: 0, dueThisWeek: 0, noDueDate: 0, watching: 0 }, items: [] });
    const save = vi.spyOn(workApi, 'saveWorkflow').mockResolvedValue(workflow);
    mount(<WorkManagementPage />, '/work-management?view=settings');
    const wip = await screen.findByLabelText('Giới hạn WIP dòng 2');
    fireEvent.change(wip, { target: { value: '3' } });
    fireEvent.click(screen.getByRole('checkbox', { name: 'Chỉ cho phép các bước chuyển đã chọn' }));
    fireEvent.click(screen.getByRole('checkbox', { name: 'Cho phép Cần làm → Đang làm' }));
    fireEvent.click(screen.getByRole('button', { name: 'Lưu quy trình' }));
    // not every status is reachable: refused before calling the server
    expect(await screen.findByText(/Không có bước chuyển nào dẫn tới/)).toBeInTheDocument();
    expect(save).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('checkbox', { name: 'Chỉ cho phép các bước chuyển đã chọn' }));
    fireEvent.click(screen.getByRole('button', { name: 'Lưu quy trình' }));
    await waitFor(() => expect(save).toHaveBeenCalled());
    const [statuses, transitions] = save.mock.calls[0];
    expect(statuses.find(s => s.statusCode === 'IN_PROGRESS')!.wipLimit).toBe(3);
    expect(transitions).toEqual([]);
    expect(screen.getByRole('button', { name: 'Thêm công việc' })).toBeInTheDocument();
  });

  it('creates a task with the optional fields left empty (blank estimated hours is not an error)', async () => {
    useAuth.setState({ me: me([P.work.view, P.work.manage]) });
    const create = vi.spyOn(workApi, 'create').mockResolvedValue(detail());
    const onSaved = vi.fn();
    mount(<TaskFormDialog open onClose={() => {}} onSaved={onSaved} projectId={3} projectLabel="DA-01 – Nhà xưởng A" />, '/work-management');
    fireEvent.change(screen.getByLabelText(/Tên công việc/), { target: { value: 'Đổ bê tông móng' } });
    fireEvent.click(screen.getByRole('button', { name: 'Tạo công việc' }));
    await waitFor(() => expect(create).toHaveBeenCalledTimes(1));
    expect(create.mock.calls[0][0]).toMatchObject({ projectId: 3, title: 'Đổ bê tông móng', estimatedHours: null, assigneeUserId: null, requiresApproval: false });
    expect(screen.queryByText('Giờ ước tính không hợp lệ.')).toBeNull();
  });
});
