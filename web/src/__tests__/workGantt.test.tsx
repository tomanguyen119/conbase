import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { GanttChart } from '../modules/work/GanttChart';
import { TaskFormDialog } from '../modules/work/TaskFormDialog';
import { addDays, anchors, dayOf, dragged, isoOf, range, span, ticks } from '../modules/work/ganttModel';
import { workApi } from '../services/workApi';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { GanttTask, GanttView, TaskDetail } from '../types/work';

const me = (permissions: string[]): Me => ({ userId: 7, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const task = (id: number, start: string | null, due: string | null, o: Partial<GanttTask> = {}): GanttTask => ({
  id, taskNo: `CV-${id}`, title: `Việc ${id}`, parentTaskId: null, statusCode: 'TODO', statusName: 'Cần làm', category: 'TODO', assigneeName: null,
  startDate: start, dueDate: due, isMilestone: false, progressPercent: 0, actualStart: null, completedDate: null, forecastStart: start, forecastDue: due,
  forecastLate: false, baselineStart: null, baselineDue: null, isCritical: false, totalFloat: null, sortOrder: id, locked: false, rowVersion: `rv${id}`, ...o,
});
const view = (o: Partial<GanttView> = {}): GanttView => ({
  projectId: 3, projectLabel: 'DA-01 – Nhà xưởng A', today: '2026-01-07', baselineId: null, plannedFinish: '2026-01-12', forecastFinish: '2026-01-14',
  canManage: true, truncated: false, projectMilestones: [], baselines: [{ id: 4, baselineNo: 1, baselineName: 'Ký hợp đồng', createdAt: '2026-01-01T00:00:00Z', taskCount: 2 }],
  tasks: [task(1, '2026-01-05', '2026-01-09', { isCritical: true, totalFloat: 0 }), task(2, '2026-01-10', '2026-01-12', { forecastLate: true, forecastStart: '2026-01-12', forecastDue: '2026-01-14' }),
    task(3, '2026-01-02', '2026-01-03', { locked: true, category: 'DONE', statusName: 'Hoàn thành' }), task(5, '2026-01-20', '2026-01-20', { isMilestone: true, title: 'Bàn giao' })],
  dependencies: [{ id: 9, predecessorTaskId: 1, successorTaskId: 2, dependencyType: 'FS', lagDays: 0, violated: false }],
  ...o,
});
const mount = (ui: React.ReactNode) => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);
};
afterEach(() => { vi.restoreAllMocks(); useAuth.setState({ me: null }); });

describe('gantt model', () => {
  it('handles dates as whole days without time zone shifts', () => {
    expect(isoOf(dayOf('2026-03-29'))).toBe('2026-03-29');
    expect(addDays('2026-12-30', 3)).toBe('2027-01-02');
    expect(span('2026-01-05', '2026-01-09', false)).toEqual({ s: dayOf('2026-01-05'), e: dayOf('2026-01-10') });
    expect(span('2026-01-01', '2026-01-09', true)).toEqual({ s: dayOf('2026-01-09'), e: dayOf('2026-01-09') });
    expect(span(null, '2026-01-09', false)).toBeNull();
    expect(range([task(1, null, null)])).toBeNull();
  });

  it('drags, resizes and keeps at least one day; a milestone only moves', () => {
    const t = { startDate: '2026-01-05', dueDate: '2026-01-09', isMilestone: false };
    expect(dragged(t, 'move', 3)).toEqual({ startDate: '2026-01-08', dueDate: '2026-01-12' });
    expect(dragged(t, 'start', 10)).toEqual({ startDate: '2026-01-09', dueDate: '2026-01-09' });
    expect(dragged(t, 'end', -2)).toEqual({ startDate: '2026-01-05', dueDate: '2026-01-07' });
    expect(dragged(t, 'end', -20)).toEqual({ startDate: '2026-01-05', dueDate: '2026-01-05' });
    expect(dragged({ startDate: '2026-01-01', dueDate: '2026-01-09', isMilestone: true }, 'end', 2)).toEqual({ startDate: '2026-01-11', dueDate: '2026-01-11' });
    expect(dragged({ startDate: null, dueDate: '2026-01-09', isMilestone: false }, 'move', 1)).toBeNull();
  });

  it('anchors links by type and labels the zoom levels', () => {
    const p = { s: 10, e: 15 }; const s = { s: 20, e: 22 };
    expect(anchors('FS', p, s)).toEqual({ from: 15, to: 20 });
    expect(anchors('SS', p, s)).toEqual({ from: 10, to: 20 });
    expect(anchors('FF', p, s)).toEqual({ from: 15, to: 22 });
    expect(anchors('SF', p, s)).toEqual({ from: 10, to: 22 });
    expect(ticks(dayOf('2026-01-01'), dayOf('2026-04-30'), 'month').map(t => t.label)).toEqual(['01/2026', '02/2026', '03/2026', '04/2026']);
    expect(ticks(dayOf('2026-01-01'), dayOf('2026-12-31'), 'quarter').map(t => t.label)).toEqual(['Q1/2026', 'Q2/2026', 'Q3/2026', 'Q4/2026']);
    expect(ticks(dayOf('2026-01-01'), dayOf('2026-01-14'), 'week').map(t => t.label)).toEqual(['05/01', '12/01']);
  });
});

describe('gantt chart', () => {
  it('labels the critical path in text, lists links and hides editing from readers', async () => {
    useAuth.setState({ me: me([P.work.view]) });
    vi.spyOn(workApi, 'gantt').mockResolvedValue(view({ canManage: false }));
    mount(<GanttChart projectId={3} onOpen={() => {}} />);
    expect(await screen.findByRole('img', { name: /Biểu đồ Gantt DA-01/ })).toBeInTheDocument();
    expect(screen.getAllByText('Găng')).toHaveLength(1);
    expect(screen.getByText('Trễ')).toBeInTheDocument(); // forecast late, in text
    const links = screen.getByRole('table', { name: 'Danh sách phụ thuộc' });
    expect(within(links).getByText('Thỏa')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Sửa ngày/ })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Thêm phụ thuộc' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Lưu phiên bản kế hoạch' })).toBeNull();
  });

  it('previews a date change without saving and saves only what the user confirmed', async () => {
    useAuth.setState({ me: me([P.work.view, P.work.manage]) });
    vi.spyOn(workApi, 'gantt').mockResolvedValue(view());
    const preview = vi.spyOn(workApi, 'ganttPreview').mockResolvedValue({
      changes: [
        { taskId: 1, taskNo: 'CV-1', title: 'Việc 1', oldStart: '2026-01-05', oldDue: '2026-01-09', newStart: '2026-01-07', newDue: '2026-01-11', cascaded: false, rowVersion: 'rv1' },
        { taskId: 2, taskNo: 'CV-2', title: 'Việc 2', oldStart: '2026-01-10', oldDue: '2026-01-12', newStart: '2026-01-12', newDue: '2026-01-14', cascaded: true, rowVersion: 'rv2' },
      ],
      violations: [], finishBefore: '2026-01-20', finishAfter: '2026-01-20', criticalAfter: [1, 2],
    });
    const apply = vi.spyOn(workApi, 'ganttApply').mockResolvedValue(view());
    mount(<GanttChart projectId={3} onOpen={() => {}} />);
    // the locked (closed) task has no edit button
    expect(await screen.findByRole('button', { name: 'Sửa ngày CV-1 Việc 1' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Sửa ngày CV-3 Việc 3' })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Sửa ngày CV-1 Việc 1' }));
    const dialog = await screen.findByRole('dialog');
    fireEvent.change(within(dialog).getByLabelText('Ngày bắt đầu'), { target: { value: '2026-01-07' } });
    fireEvent.change(within(dialog).getByLabelText('Hạn hoàn thành'), { target: { value: '2026-01-11' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Xem trước' }));
    await waitFor(() => expect(preview).toHaveBeenCalledWith(3, [{ taskId: 1, startDate: '2026-01-07', dueDate: '2026-01-11', rowVersion: 'rv1' }]));
    const confirm = await screen.findByRole('dialog', { name: 'Xác nhận đổi lịch' });
    expect(within(confirm).getByText('Tự dời theo phụ thuộc')).toBeInTheDocument();
    expect(apply).not.toHaveBeenCalled();
    fireEvent.click(within(confirm).getByRole('button', { name: 'Xác nhận và lưu' }));
    await waitFor(() => expect(apply).toHaveBeenCalledWith(3, [
      { taskId: 1, startDate: '2026-01-07', dueDate: '2026-01-11', rowVersion: 'rv1' },
      { taskId: 2, startDate: '2026-01-12', dueDate: '2026-01-14', rowVersion: 'rv2' },
    ]));
  });

  it('W2-08: shows where the progress comes from (WBS one way / hand update) and re-syncs a hand-updated task from its WBS item', async () => {
    useAuth.setState({ me: me([P.work.view, P.work.manage]) });
    const v = view({ tasks: [
      task(1, '2026-01-05', '2026-01-09', { progressPercent: 40, actualStart: '2026-01-05', wbsItemId: 11, wbsCode: 'A.1', progressSource: 'WBS', wbsSyncedAt: '2026-01-06T03:00:00Z' }),
      task(2, '2026-01-10', '2026-01-12', { progressPercent: 55, wbsItemId: 11, wbsCode: 'A.1', progressSource: 'MANUAL', wbsSyncedAt: '2026-01-06T03:00:00Z' }),
      task(4, '2026-01-10', '2026-01-12'),
    ], dependencies: [] });
    vi.spyOn(workApi, 'gantt').mockResolvedValue(v);
    const sync = vi.spyOn(workApi, 'syncWbs').mockResolvedValue({} as TaskDetail);
    mount(<GanttChart projectId={3} onOpen={() => {}} />);
    expect(await screen.findByText('Tiến độ theo WBS A.1 (đồng bộ 06/01/2026)')).toBeInTheDocument();
    expect(screen.getByText('WBS')).toBeInTheDocument();
    expect(screen.getByText('Tay')).toBeInTheDocument();
    expect(screen.getByText('Tiến độ nhập tay – không bị ghi đè bởi WBS A.1')).toBeInTheDocument();
    // only the hand-updated task offers the re-sync; Gantt never writes back to the WBS
    expect(screen.queryByRole('button', { name: 'Đồng bộ lại từ WBS CV-1 Việc 1' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Đồng bộ lại từ WBS CV-4 Việc 4' })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Đồng bộ lại từ WBS CV-2 Việc 2' }));
    await waitFor(() => expect(sync).toHaveBeenCalledWith(2));
  });

  it('W2-08: a reader sees the source but cannot re-sync', async () => {
    useAuth.setState({ me: me([P.work.view]) });
    vi.spyOn(workApi, 'gantt').mockResolvedValue(view({ canManage: false, dependencies: [],
      tasks: [task(2, '2026-01-10', '2026-01-12', { progressPercent: 55, wbsItemId: 11, wbsCode: 'A.1', progressSource: 'MANUAL' })] }));
    mount(<GanttChart projectId={3} onOpen={() => {}} />);
    expect(await screen.findByText('Tay')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Đồng bộ lại từ WBS/ })).toBeNull();
  });

  it('cannot confirm a change that breaks a link', async () => {
    useAuth.setState({ me: me([P.work.view, P.work.manage]) });
    vi.spyOn(workApi, 'gantt').mockResolvedValue(view());
    vi.spyOn(workApi, 'ganttPreview').mockResolvedValue({
      changes: [], violations: [{ predecessorTaskId: 1, successorTaskId: 3, dependencyType: 'FS', lagDays: 0, message: 'CV-3 chưa thỏa phụ thuộc FS với CV-1 (công việc đã đóng, không tự dời được).' }],
      finishBefore: '2026-01-20', finishAfter: '2026-01-20', criticalAfter: [],
    });
    const add = vi.spyOn(workApi, 'addDependency');
    mount(<GanttChart projectId={3} onOpen={() => {}} />);
    fireEvent.click(await screen.findByRole('button', { name: 'Thêm phụ thuộc' }));
    const dialog = await screen.findByRole('dialog', { name: 'Thêm phụ thuộc' });
    fireEvent.change(within(dialog).getByLabelText('Công việc trước'), { target: { value: '1' } });
    fireEvent.change(within(dialog).getByLabelText('Công việc sau'), { target: { value: '1' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Xem trước' }));
    expect(await within(dialog).findByText('Một công việc không phụ thuộc vào chính nó.')).toBeInTheDocument();
    fireEvent.change(within(dialog).getByLabelText('Công việc sau'), { target: { value: '3' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Xem trước' }));
    const confirm = await screen.findByRole('dialog', { name: 'Xác nhận thêm phụ thuộc' });
    expect(within(confirm).getByText(/không tự dời được/)).toBeInTheDocument();
    expect(within(confirm).getByRole('button', { name: 'Xác nhận và lưu' })).toBeDisabled();
    expect(add).not.toHaveBeenCalled();
  });

  it('offers saving a plan version to WBS managers and compares with a saved one', async () => {
    useAuth.setState({ me: me([P.work.view, P.ops.wbsManage]) });
    const get = vi.spyOn(workApi, 'gantt').mockResolvedValue(view({ canManage: false }));
    mount(<GanttChart projectId={3} onOpen={() => {}} />);
    expect(await screen.findByRole('button', { name: 'Lưu phiên bản kế hoạch' })).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText('So sánh với phiên bản kế hoạch'), { target: { value: '4' } });
    await waitFor(() => expect(get).toHaveBeenCalledWith(3, 4));
  });
});

describe('milestone in the task form', () => {
  it('sends a milestone as one day and requires its date', async () => {
    useAuth.setState({ me: me([P.work.view, P.work.manage]) });
    const create = vi.spyOn(workApi, 'create').mockResolvedValue({} as TaskDetail);
    mount(<TaskFormDialog open onClose={() => {}} onSaved={() => {}} projectId={3} projectLabel="DA-01" />);
    fireEvent.change(screen.getByLabelText(/Tên công việc/), { target: { value: 'Bàn giao' } });
    fireEvent.click(screen.getByRole('checkbox', { name: /mốc tiến độ/ }));
    expect(screen.queryByLabelText('Ngày bắt đầu')).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Tạo công việc' }));
    expect(await screen.findByText('Mốc tiến độ cần ngày mốc.')).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText(/Ngày mốc/), { target: { value: '2026-03-01' } });
    fireEvent.click(screen.getByRole('button', { name: 'Tạo công việc' }));
    await waitFor(() => expect(create).toHaveBeenCalledTimes(1));
    expect(create.mock.calls[0][0]).toMatchObject({ isMilestone: true, startDate: '2026-03-01', dueDate: '2026-03-01' });
  });
});
