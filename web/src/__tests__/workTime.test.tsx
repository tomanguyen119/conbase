import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { CalendarView } from '../modules/work/CalendarView';
import { WorkloadView } from '../modules/work/WorkloadView';
import { TimesheetView } from '../modules/work/TimesheetView';
import { addMonths, isoDay, loadState, marks, monday, moveFocus, parseHours, rangeOf, shifted, step, weeks } from '../modules/work/calendarModel';
import { workApi } from '../services/workApi';
import { workTimeApi } from '../services/workTimeApi';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { CalendarTask, CalendarView as Cal, CapacitySettings, TimesheetView as Sheet, WorkloadView as Load } from '../types/work';

const me = (permissions: string[]): Me => ({ userId: 7, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const mount = (ui: React.ReactNode, path = '/') => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter initialEntries={[path]}>{ui}</MemoryRouter></QueryClientProvider>);
};
afterEach(() => { vi.restoreAllMocks(); useAuth.setState({ me: null }); });
const cap: CapacitySettings = { hoursPerDay: 8, workingDays: [1, 2, 3, 4, 5], configured: false, rowVersion: null };

describe('calendar model', () => {
  it('builds Monday-based ranges without time zone shifts', () => {
    expect(isoDay('2026-12-14')).toBe(1);
    expect(isoDay('2026-12-20')).toBe(7);
    expect(monday('2026-12-20')).toBe('2026-12-14');
    expect(rangeOf('month', '2026-12-16')).toEqual({ from: '2026-11-30', to: '2027-01-03' });
    expect(rangeOf('week', '2026-12-16')).toEqual({ from: '2026-12-14', to: '2026-12-20' });
    expect(rangeOf('agenda', '2026-12-16')).toEqual({ from: '2026-12-14', to: '2027-01-10' });
    expect(weeks('2026-11-30', '2027-01-03')).toHaveLength(5);
    expect(addMonths('2026-12-31', 2)).toBe('2027-02-01');
    expect(step('month', '2026-12-16', 1)).toBe('2027-01-01');
    expect(step('week', '2026-12-16', -1)).toBe('2026-12-09');
  });

  it('marks tasks on start and due dates, shifts them keeping duration and moves focus by keys', () => {
    expect(marks({ startDate: '2026-12-14', dueDate: '2026-12-18' })).toEqual([{ date: '2026-12-14', kind: 'start' }, { date: '2026-12-18', kind: 'due' }]);
    expect(marks({ startDate: null, dueDate: '2026-12-18' })).toEqual([{ date: '2026-12-18', kind: 'single' }]);
    expect(marks({ startDate: null, dueDate: null })).toEqual([]);
    expect(shifted({ startDate: '2026-12-30', dueDate: '2027-01-02' }, 3)).toEqual({ start: '2027-01-02', due: '2027-01-05' });
    expect(moveFocus('2026-12-16', 'ArrowDown')).toBe('2026-12-23');
    expect(moveFocus('2026-12-16', 'Home')).toBe('2026-12-14');
    expect(moveFocus('2026-12-16', 'End')).toBe('2026-12-20');
    expect(moveFocus('2026-12-16', 'a')).toBeNull();
  });

  it('labels load in words and validates quarter hours', () => {
    expect(loadState(10, 8).label).toBe('Quá tải');
    expect(loadState(7, 8).label).toBe('Gần đủ');
    expect(loadState(2, 8).label).toBe('Còn trống');
    expect(loadState(2, 0).label).toBe('Ngoài giờ làm');
    expect(loadState(0, 0).label).toBe('Nghỉ');
    expect(parseHours('1,5')).toEqual({ ok: true, hours: 1.5 });
    expect(parseHours('')).toEqual({ ok: true, hours: null });
    expect(parseHours('0')).toEqual({ ok: true, hours: null });
    expect(parseHours('0,3').ok).toBe(false);
    expect(parseHours('25').ok).toBe(false);
    expect(parseHours('abc').ok).toBe(false);
  });
});

const calTask = (o: Partial<CalendarTask> = {}): CalendarTask => ({
  id: 1, taskNo: 'CV-1', title: 'Đổ bê tông', projectId: 3, projectCode: 'DA-01', statusName: 'Đang làm', category: 'IN_PROGRESS', priority: 'HIGH',
  assigneeUserId: 7, assigneeName: 'An', startDate: '2026-12-14', dueDate: '2026-12-16', isMilestone: false, overdue: false, rowVersion: 'rv1', canReschedule: true, ...o,
});
const calendar = (p: { from: string; to: string }, o: Partial<Cal> = {}): Cal => ({
  from: p.from, to: p.to, today: '2026-12-16', projectId: null, projectLabel: null, mine: true, tasks: [calTask(), calTask({ id: 2, taskNo: 'CV-2', title: 'Nghiệm thu', startDate: null, dueDate: '2026-12-15', overdue: true, canReschedule: false })],
  milestones: [], truncated: false, calendarDays: [], ...o,
});

describe('CalendarView', () => {
  it('shows tasks on their dates, states overdue in words and reschedules through the Gantt preview → confirm → apply path', async () => {
    useAuth.setState({ me: me([P.work.view, P.work.manage]) });
    const cal = vi.spyOn(workTimeApi, 'calendar').mockImplementation(async p => calendar(p));
    const preview = vi.spyOn(workApi, 'ganttPreview').mockResolvedValue({ changes: [{ taskId: 1, taskNo: 'CV-1', title: 'Đổ bê tông', oldStart: '2026-12-14', oldDue: '2026-12-16', newStart: '2026-12-15', newDue: '2026-12-17', cascaded: false, rowVersion: 'rv1' },
      { taskId: 4, taskNo: 'CV-4', title: 'Tháo cốp pha', oldStart: '2026-12-17', oldDue: '2026-12-18', newStart: '2026-12-18', newDue: '2026-12-21', cascaded: true, rowVersion: 'rv4' }], violations: [], finishBefore: '2026-12-30', finishAfter: '2026-12-31', criticalAfter: [] });
    const apply = vi.spyOn(workApi, 'ganttApply').mockResolvedValue({} as never);
    mount(<CalendarView onOpen={() => {}} />);
    expect(await screen.findByRole('button', { name: /Bắt đầu: CV-1 Đổ bê tông/ })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Hạn: CV-1 Đổ bê tông/ })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'CV-2 Nghiệm thu (quá hạn)' })).toBeInTheDocument();
    expect(cal).toHaveBeenLastCalledWith(expect.objectContaining({ from: '2026-11-30', to: '2027-01-03', mine: true }));

    fireEvent.click(screen.getByRole('button', { name: /Bắt đầu: CV-1 Đổ bê tông/ }));
    const dialog = await screen.findByRole('dialog', { name: 'CV-1 Đổ bê tông' });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Dời 1 ngày' }));
    await waitFor(() => expect(preview).toHaveBeenCalledWith(3, [{ taskId: 1, startDate: '2026-12-15', dueDate: '2026-12-17', rowVersion: 'rv1' }]));
    const confirm = await screen.findByRole('dialog', { name: 'Xác nhận đổi lịch' });
    expect(within(confirm).getByText('Tự dời theo phụ thuộc')).toBeInTheDocument();
    fireEvent.click(within(confirm).getByRole('button', { name: 'Xác nhận và lưu' }));
    await waitFor(() => expect(apply).toHaveBeenCalledWith(3, [
      { taskId: 1, startDate: '2026-12-15', dueDate: '2026-12-17', rowVersion: 'rv1' }, { taskId: 4, startDate: '2026-12-18', dueDate: '2026-12-21', rowVersion: 'rv4' }]));
  });

  it('cannot reschedule without rights and moves between days with the arrow keys', async () => {
    useAuth.setState({ me: me([P.work.view]) });
    vi.spyOn(workTimeApi, 'calendar').mockImplementation(async p => calendar(p));
    const preview = vi.spyOn(workApi, 'ganttPreview');
    mount(<CalendarView onOpen={() => {}} />);
    fireEvent.click(await screen.findByRole('button', { name: 'CV-2 Nghiệm thu (quá hạn)' }));
    const dialog = await screen.findByRole('dialog', { name: 'CV-2 Nghiệm thu' });
    expect(within(dialog).queryByRole('button', { name: 'Xem trước' })).toBeNull();
    expect(within(dialog).getByText(/không thể dời lịch/)).toBeInTheDocument();
    expect(preview).not.toHaveBeenCalled();
    fireEvent.click(within(dialog).getAllByRole('button', { name: 'Đóng' }).at(-1)!);

    const today = screen.getByRole('gridcell', { name: /16\/12\/2026, hôm nay/ });
    expect(today).toHaveAttribute('tabindex', '0');
    today.focus();
    fireEvent.keyDown(today, { key: 'ArrowRight' });
    await waitFor(() => expect(screen.getByRole('gridcell', { name: /17\/12\/2026/ })).toHaveAttribute('tabindex', '0'));
  });
});

const load = (o: Partial<Load> = {}): Load => ({
  from: '2026-12-14', to: '2027-02-07', granularity: 'week', today: '2026-12-16', capacity: cap, hrDataLinked: true, truncated: false,
  periods: [{ start: '2026-12-14', end: '2026-12-20', workingDays: 5, capacityHours: 40, holidays: 0 }, { start: '2026-12-21', end: '2026-12-27', workingDays: 5, capacityHours: 40, holidays: 0 }],
  calendarDays: [],
  people: [{ userId: 7, fullName: 'Nguyễn An', employeeCode: 'NV01', departmentName: 'Kỹ thuật', jobTitle: 'Kỹ sư', hrStatus: 'ON_LEAVE', terminationDate: null,
    cells: [{ start: '2026-12-14', loadHours: 50, capacityHours: 40, loggedHours: 6, overloaded: true }, { start: '2026-12-21', loadHours: 10, capacityHours: 40, loggedHours: 0, overloaded: false }],
    totalLoad: 60, totalCapacity: 80, totalLogged: 6, taskCount: 3, unestimatedTasks: 1, overloadedPeriods: 1 }],
  ...o,
});

describe('WorkloadView', () => {
  it('says overload and the missing leave data in words, and only admins see the capacity settings', async () => {
    useAuth.setState({ me: me([P.work.view]) });
    vi.spyOn(workTimeApi, 'workload').mockResolvedValue(load());
    mount(<WorkloadView />);
    expect(await screen.findByText('Quá tải 1 tuần')).toBeInTheDocument();
    expect(screen.getByText('Quá tải')).toBeInTheDocument();
    expect(screen.getByText(/Chưa trừ ngày nghỉ phép/)).toBeInTheDocument();
    expect(screen.getByText(/Chỉ tính công việc thuộc các dự án bạn được xem/)).toBeInTheDocument();
    expect(screen.getByText('Tạm nghỉ (HrOnline)')).toBeInTheDocument();
    expect(screen.getByText(/1 công việc chưa có số giờ ước tính/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Năng lực mặc định' })).toBeNull();
  });

  it('saves the tenant capacity with its row version', async () => {
    useAuth.setState({ me: me([P.work.view, P.work.config]) });
    vi.spyOn(workTimeApi, 'workload').mockResolvedValue(load({ capacity: { ...cap, configured: true, rowVersion: 'cv1' } }));
    const save = vi.spyOn(workTimeApi, 'saveCapacity').mockResolvedValue(cap);
    mount(<WorkloadView />);
    fireEvent.click(await screen.findByRole('button', { name: 'Năng lực mặc định' }));
    const dialog = await screen.findByRole('dialog', { name: 'Năng lực làm việc mặc định' });
    fireEvent.change(within(dialog).getByLabelText(/Số giờ làm mỗi ngày/), { target: { value: '7,5' } });
    fireEvent.click(within(dialog).getByRole('checkbox', { name: 'Thứ Bảy' }));
    fireEvent.click(within(dialog).getByRole('button', { name: 'Lưu' }));
    await waitFor(() => expect(save).toHaveBeenCalledWith(7.5, [1, 2, 3, 4, 5, 6], 'cv1'));
  });
});

const days = ['2026-12-14', '2026-12-15', '2026-12-16', '2026-12-17', '2026-12-18', '2026-12-19', '2026-12-20'];
const sheet = (o: Partial<Sheet> = {}): Sheet => ({
  sheet: { id: 11, companyId: 1, userId: 7, userName: 'Nguyễn An', weekStart: '2026-12-14', status: 'DRAFT', totalHours: 2, workflowInstanceId: null, submittedAt: null, submitNote: null,
    decidedAt: null, decidedByName: null, reopenCount: 0, reopenedAt: null, reopenedByName: null, reopenReason: null, rowVersion: 'sv1' },
  userId: 7, userName: 'Nguyễn An', weekStart: '2026-12-14', weekEnd: '2026-12-20', today: '2026-12-16', days,
  rows: [{ taskId: 1, taskNo: 'CV-1', title: 'Đổ bê tông', projectId: 3, projectCode: 'DA-01', category: 'IN_PROGRESS', taskDeleted: false,
    entries: [{ id: 50, taskId: 1, workDate: '2026-12-14', hours: 2, note: 'Ca sáng', rowVersion: 'ev1' }] }],
  dayTotals: [2, 0, 0, 0, 0, 0, 0], total: 2, capacity: cap, weekCapacity: 40, can: { edit: true, submit: true, withdraw: false, reopen: false },
  dayCapacity: [8, 8, 8, 8, 8, 0, 0], calendarDays: [], ...o,
});

describe('TimesheetView', () => {
  it('logs hours per task and day, rejects invalid hours and future days, and submits with the sheet row version', async () => {
    useAuth.setState({ me: me([P.work.view, P.workTime.log]) });
    vi.spyOn(workTimeApi, 'week').mockResolvedValue(sheet());
    vi.spyOn(workTimeApi, 'tasks').mockResolvedValue([]);
    const add = vi.spyOn(workTimeApi, 'addEntry').mockResolvedValue(sheet());
    const update = vi.spyOn(workTimeApi, 'updateEntry').mockResolvedValue(sheet());
    const submit = vi.spyOn(workTimeApi, 'submit').mockResolvedValue(sheet());
    mount(<TimesheetView />);
    const tue = await screen.findByRole('textbox', { name: 'Giờ CV-1 Đổ bê tông Thứ Ba 15/12' });
    fireEvent.change(tue, { target: { value: '0,3' } });
    fireEvent.keyDown(tue, { key: 'Enter' });
    expect(await screen.findByRole('alert')).toHaveTextContent('bước 0,25');
    expect(add).not.toHaveBeenCalled();
    fireEvent.change(tue, { target: { value: '1,5' } });
    fireEvent.keyDown(tue, { key: 'Enter' });
    await waitFor(() => expect(add).toHaveBeenCalledWith(1, '2026-12-15', 1.5, null));
    const mon = screen.getByRole('textbox', { name: 'Giờ CV-1 Đổ bê tông Thứ Hai 14/12' });
    fireEvent.change(mon, { target: { value: '3' } });
    fireEvent.blur(mon);
    await waitFor(() => expect(update).toHaveBeenCalledWith(50, 3, 'Ca sáng', 'ev1'));
    expect(screen.getByRole('textbox', { name: 'Giờ CV-1 Đổ bê tông Thứ Năm 17/12' })).toBeDisabled();

    fireEvent.click(screen.getByRole('button', { name: 'Trình duyệt' }));
    const dialog = await screen.findByRole('dialog', { name: 'Trình duyệt bảng giờ công' });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Trình duyệt' }));
    await waitFor(() => expect(submit).toHaveBeenCalledWith(11, 'sv1', null));
  });

  it('shows an approved week as locked and lets a manager reopen it only with a reason', async () => {
    useAuth.setState({ me: me([P.work.view, P.workTime.view, P.workTime.manage]) });
    const approved = sheet({ can: { edit: false, submit: false, withdraw: false, reopen: true } });
    approved.sheet = { ...approved.sheet!, status: 'APPROVED', workflowInstanceId: 90, decidedByName: 'Giám đốc' };
    vi.spyOn(workTimeApi, 'sheet').mockResolvedValue(approved);
    const reopen = vi.spyOn(workTimeApi, 'reopen').mockResolvedValue(sheet());
    mount(<TimesheetView />, '/work-management?view=timesheet&sheet=11');
    expect(await screen.findByText(/Tuần đã được duyệt và khóa/)).toBeInTheDocument();
    expect(screen.queryByRole('textbox', { name: /Giờ CV-1/ })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Mở lại tuần' }));
    const dialog = await screen.findByRole('dialog', { name: 'Mở lại tuần đã duyệt' });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Mở lại' }));
    expect(await within(dialog).findByText(/tối thiểu 5 ký tự/)).toBeInTheDocument();
    expect(reopen).not.toHaveBeenCalled();
    fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: 'Sai giờ ngày thứ Hai' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Mở lại' }));
    await waitFor(() => expect(reopen).toHaveBeenCalledWith(11, 'sv1', 'Sai giờ ngày thứ Hai'));
  });
});
