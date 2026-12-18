import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { WorkCalendarSettings, dayProblems, importColumns } from '../modules/work/WorkCalendarSettings';
import { WorkloadView } from '../modules/work/WorkloadView';
import { TimesheetView } from '../modules/work/TimesheetView';
import { CalendarView } from '../modules/work/CalendarView';
import { calendarDayShort, calendarDayText } from '../modules/work/calendarModel';
import { holidayPolicyLabel } from '../modules/work/recurrence';
import { workTimeApi } from '../services/workTimeApi';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { CapacitySettings, TimesheetView as Sheet, WorkCalendarDay, WorkCalendarYear, WorkloadView as Load } from '../types/work';

// Calendar days below are test values only – Conbase never pre-fills a holiday.
const me = (permissions: string[]): Me => ({ userId: 7, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const mount = (ui: React.ReactNode) => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);
};
afterEach(() => { vi.restoreAllMocks(); useAuth.setState({ me: null }); });
const cap: CapacitySettings = { hoursPerDay: 8, workingDays: [1, 2, 3, 4, 5], configured: true, rowVersion: 'c1' };
const day = (o: Partial<WorkCalendarDay> = {}): WorkCalendarDay => ({
  id: 1, calendarDate: '2027-01-01', dayType: 'HOLIDAY', dayName: 'Nghỉ thử', workingHours: null, companyOnly: false, companyName: null, note: null,
  updatedByName: 'A', updatedAt: '2026-12-01T00:00:00Z', rowVersion: 'r1', ...o,
});
const year = (o: Partial<WorkCalendarYear> = {}): WorkCalendarYear => ({ year: 2026, capacity: cap, days: [], canManage: true, ...o });

describe('working calendar helpers', () => {
  it('describes days and checks the form', () => {
    expect(calendarDayText({ dayType: 'HOLIDAY', dayName: 'A', hours: 0 })).toBe('Nghỉ: A');
    expect(calendarDayText({ dayType: 'HOLIDAY', dayName: 'A', hours: 4 })).toBe('Nghỉ một phần (4 giờ làm): A');
    expect(calendarDayText({ dayType: 'WORKDAY', dayName: 'B', hours: 8 })).toBe('Làm bù: B');
    expect(calendarDayShort({ dayType: 'HOLIDAY', hours: 4 })).toBe('Nghỉ một phần');
    expect(Object.keys(dayProblems({ calendarDate: '', dayType: 'HOLIDAY', dayName: ' ', hours: '24' })).sort()).toEqual(['calendarDate', 'dayName', 'hours']);
    expect(dayProblems({ calendarDate: '2027-01-01', dayType: 'WORKDAY', dayName: 'B', hours: '24' })).toEqual({});
    expect(dayProblems({ calendarDate: '2027-01-01', dayType: 'HOLIDAY', dayName: 'B', hours: '4,3' }).hours).toBeTruthy();
    expect(importColumns).toEqual(['Ngày', 'Tên ngày', 'Loại', 'Số giờ làm', 'Chỉ công ty hiện tại', 'Ghi chú']);
    expect(holidayPolicyLabel.SHIFT).toBe('Dời sang ngày làm việc kế tiếp');
  });
});

describe('WorkCalendarSettings', () => {
  it('lists the year and adds a half day off with the server shape', async () => {
    vi.spyOn(workTimeApi, 'calendarYear').mockResolvedValue(year({ days: [day({ id: 2, calendarDate: '2026-09-02', dayName: 'Ngày đã có' })] }));
    const add = vi.spyOn(workTimeApi, 'addCalendarDay').mockResolvedValue(day());
    mount(<WorkCalendarSettings />);
    expect(await screen.findByText(/Ngày đã có/)).toBeInTheDocument();
    expect(screen.getByText(/không tự điền ngày lễ/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Thêm ngày' }));
    const dialog = await screen.findByRole('dialog', { name: 'Thêm ngày nghỉ / ngày làm bù' });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Lưu' }));
    expect(await within(dialog).findByText('Nhập tên ngày.')).toBeInTheDocument();
    fireEvent.change(within(dialog).getByLabelText(/^Ngày/), { target: { value: '2026-12-31' } });
    fireEvent.change(within(dialog).getByLabelText(/Tên ngày/), { target: { value: 'Nghỉ chiều' } });
    fireEvent.change(within(dialog).getByLabelText(/Số giờ làm/), { target: { value: '4' } });
    fireEvent.click(within(dialog).getByRole('checkbox', { name: 'Chỉ áp dụng cho công ty hiện tại' }));
    fireEvent.click(within(dialog).getByRole('button', { name: 'Lưu' }));
    await waitFor(() => expect(add).toHaveBeenCalledWith({ calendarDate: '2026-12-31', dayType: 'HOLIDAY', dayName: 'Nghỉ chiều', workingHours: 4, companyOnly: true, note: null, rowVersion: null }));
  });

  it('hides changes without prj.task.config and deletes with the row version', async () => {
    vi.spyOn(workTimeApi, 'calendarYear').mockResolvedValueOnce(year({ canManage: false, days: [day()] }));
    mount(<WorkCalendarSettings />);
    expect(await screen.findByText(/Nghỉ thử/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Thêm ngày' })).toBeNull();
    expect(screen.queryByRole('button', { name: /Xóa/ })).toBeNull();
  });

  it('deletes with the row version', async () => {
    vi.spyOn(workTimeApi, 'calendarYear').mockResolvedValue(year({ days: [day()] }));
    const del = vi.spyOn(workTimeApi, 'deleteCalendarDay').mockResolvedValue(true);
    mount(<WorkCalendarSettings />);
    fireEvent.click(await screen.findByRole('button', { name: 'Xóa Nghỉ thử 01/01/2027' }));
    const confirm = await screen.findByRole('dialog', { name: 'Xóa ngày khỏi lịch làm việc' });
    fireEvent.click(within(confirm).getByRole('button', { name: 'Xóa' }));
    await waitFor(() => expect(del).toHaveBeenCalledWith(1, 'r1'));
  });

  it('copies only the days the administrator picks from the previous year', async () => {
    vi.spyOn(workTimeApi, 'calendarYear').mockImplementation(async y => (y === 2025 ? year({ year: 2025, days: [day({ id: 5, calendarDate: '2025-01-01', dayName: 'Cố định' }), day({ id: 6, calendarDate: '2025-01-29', dayName: 'Âm lịch' })] }) : year()));
    const copy = vi.spyOn(workTimeApi, 'copyCalendarDays').mockResolvedValue({ created: 1, skipped: [], target: year() });
    mount(<WorkCalendarSettings />);
    fireEvent.click(await screen.findByRole('button', { name: 'Sao chép từ năm trước' }));
    const dialog = await screen.findByRole('dialog', { name: /Sao chép từ năm 2025 sang năm 2026/ });
    fireEvent.click(await within(dialog).findByRole('checkbox', { name: /Cố định/ }));
    fireEvent.click(within(dialog).getByRole('button', { name: /Sao chép 1 ngày/ }));
    await waitFor(() => expect(copy).toHaveBeenCalledWith(2025, 2026, [5]));
  });

  it('checks an import file first and shows row errors without importing', async () => {
    vi.spyOn(workTimeApi, 'calendarYear').mockResolvedValue(year());
    const imp = vi.spyOn(workTimeApi, 'importCalendarDays').mockResolvedValue({ applied: false, created: 0, skipped: 0, rows: [], errors: [{ rowNo: 3, message: 'Ngày không hợp lệ (dd/MM/yyyy).' }] });
    mount(<WorkCalendarSettings />);
    fireEvent.click(await screen.findByRole('button', { name: 'Nhập từ tệp' }));
    const dialog = await screen.findByRole('dialog', { name: /Nhập ngày nghỉ/ });
    const file = new File(['Ngày,Tên ngày\n'], 'ngay.csv', { type: 'text/csv' });
    fireEvent.change(within(dialog).getByLabelText(/Tệp/), { target: { files: [file] } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Kiểm tra tệp' }));
    await waitFor(() => expect(imp).toHaveBeenCalledWith(file, false));
    expect(await within(dialog).findByText(/Dòng 3: Ngày không hợp lệ/)).toBeInTheDocument();
    expect(within(dialog).getByRole('button', { name: 'Nhập' })).toBeDisabled();
  });
});

describe('planning screens show the calendar', () => {
  it('workload names the days off and says holidays are deducted, leave is not', async () => {
    useAuth.setState({ me: me([P.work.view]) });
    const load: Load = {
      from: '2026-12-28', to: '2027-02-21', granularity: 'week', today: '2026-12-28', capacity: cap, hrDataLinked: true, truncated: false,
      periods: [{ start: '2026-12-28', end: '2027-01-03', workingDays: 4, capacityHours: 32, holidays: 1 }],
      people: [{ userId: 7, fullName: 'An', employeeCode: null, departmentName: null, jobTitle: null, hrStatus: null, terminationDate: null,
        cells: [{ start: '2026-12-28', loadHours: 8, capacityHours: 32, loggedHours: 0, overloaded: false }], totalLoad: 8, totalCapacity: 32, totalLogged: 0, taskCount: 1, unestimatedTasks: 0, overloadedPeriods: 0 }],
      calendarDays: [{ date: '2027-01-01', dayType: 'HOLIDAY', dayName: 'Nghỉ thử', hours: 0, companyOnly: false }],
    };
    vi.spyOn(workTimeApi, 'workload').mockResolvedValue(load);
    mount(<WorkloadView />);
    expect(await screen.findByText(/Nghỉ: Nghỉ thử/)).toBeInTheDocument();
    expect(screen.getByText(/4 ngày làm · 1 ngày nghỉ/)).toBeInTheDocument();
    expect(screen.getByText(/Đã trừ ngày nghỉ lễ/)).toBeInTheDocument();
    expect(screen.getByText(/Chưa trừ ngày nghỉ phép cá nhân/)).toBeInTheDocument();
  });

  it('timesheet uses the per-day capacity from the server', async () => {
    useAuth.setState({ me: me([P.work.view, P.workTime.log]) });
    const days = ['2026-12-28', '2026-12-29', '2026-12-30', '2026-12-31', '2027-01-01', '2027-01-02', '2027-01-03'];
    const s: Sheet = {
      sheet: null, userId: 7, userName: 'An', weekStart: days[0], weekEnd: days[6], today: '2026-12-30', days, rows: [], dayTotals: [0, 0, 0, 0, 0, 0, 0], total: 0, capacity: cap,
      weekCapacity: 28, can: { edit: true, submit: false, withdraw: false, reopen: false }, dayCapacity: [8, 8, 8, 4, 0, 0, 0],
      calendarDays: [{ date: '2026-12-31', dayType: 'HOLIDAY', dayName: 'Chiều nghỉ', hours: 4, companyOnly: false }, { date: '2027-01-01', dayType: 'HOLIDAY', dayName: 'Nghỉ thử', hours: 0, companyOnly: false }],
    };
    vi.spyOn(workTimeApi, 'week').mockResolvedValue(s);
    vi.spyOn(workTimeApi, 'tasks').mockResolvedValue([]);
    mount(<TimesheetView />);
    const line = await screen.findByTestId('week-capacity');
    expect(line).toHaveTextContent('28 giờ');
    expect(line).toHaveTextContent('01/01 Nghỉ: Nghỉ thử');
  });

  it('calendar marks a day off in the grid cell name', async () => {
    useAuth.setState({ me: me([P.work.view]) });
    vi.spyOn(workTimeApi, 'calendar').mockImplementation(async p => ({
      from: p.from, to: p.to, today: '2026-12-16', projectId: null, projectLabel: null, mine: true, tasks: [], milestones: [], truncated: false,
      calendarDays: [{ date: '2026-12-25', dayType: 'HOLIDAY', dayName: 'Nghỉ thử', hours: 0, companyOnly: false }],
    }));
    mount(<CalendarView onOpen={() => {}} />);
    expect(await screen.findByRole('gridcell', { name: /25\/12\/2026, Nghỉ: Nghỉ thử/ })).toBeInTheDocument();
  });
});
