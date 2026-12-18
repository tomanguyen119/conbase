import { http } from './http';
import type { ListParams, PagedResult } from '../types/api';
import type {
  CalendarView, CapacitySettings, LoggableTask, TimeEntryListItem, TimesheetListItem, TimesheetView, WorkCalendarCopyResult, WorkCalendarDay, WorkCalendarDayInfo,
  WorkCalendarDayInput, WorkCalendarImportResult, WorkCalendarYear, WorkloadView,
} from '../types/work';

/** Work Management phase 3 (V086): calendar, workload, capacity and timesheet. Rescheduling uses workApi.ganttPreview / ganttApply. */
export const workTimeApi = {
  calendar: (p: { from: string; to: string; projectId?: number; mine?: boolean }) => http.get<CalendarView>('/api/work/calendar', p),
  workload: (p: { from: string; to: string; granularity: 'day' | 'week'; projectId?: number; departmentId?: number }) => http.get<WorkloadView>('/api/work/workload', p),
  capacity: () => http.get<CapacitySettings>('/api/work/capacity'),
  saveCapacity: (hoursPerDay: number, workingDays: number[], rowVersion: string | null) => http.put<CapacitySettings>('/api/work/capacity', { hoursPerDay, workingDays, rowVersion }),
  week: (week?: string) => http.get<TimesheetView>('/api/work/time/week', { week }),
  sheet: (id: number) => http.get<TimesheetView>(`/api/work/time/sheets/${id}`),
  sheets: (p: ListParams & { box?: 'mine' | 'all'; weekFrom?: string; weekTo?: string }) => http.get<PagedResult<TimesheetListItem>>('/api/work/time/sheets', p),
  tasks: (search?: string) => http.get<LoggableTask[]>('/api/work/time/tasks', { search }),
  entries: (p: ListParams & { projectId?: number; userId?: number; from?: string; to?: string }) =>
    http.get<{ page: PagedResult<TimeEntryListItem>; totalHours: number }>('/api/work/time/entries', p),
  addEntry: (taskId: number, workDate: string, hours: number, note: string | null) => http.post<TimesheetView>('/api/work/time/entries', { taskId, workDate, hours, note }),
  updateEntry: (id: number, hours: number, note: string | null, rowVersion: string) => http.put<TimesheetView>(`/api/work/time/entries/${id}`, { hours, note, rowVersion }),
  deleteEntry: (id: number, rowVersion: string) => http.del<TimesheetView>(`/api/work/time/entries/${id}?rowVersion=${encodeURIComponent(rowVersion)}`),
  submit: (id: number, rowVersion: string, note: string | null) => http.post<TimesheetView>(`/api/work/time/sheets/${id}/submit`, { rowVersion, note }),
  reopen: (id: number, rowVersion: string, reason: string) => http.post<TimesheetView>(`/api/work/time/sheets/${id}/reopen`, { rowVersion, reason }),
  // V092: tenant working calendar
  calendarYear: (year: number) => http.get<WorkCalendarYear>('/api/work/calendar-days', { year }),
  calendarRange: (from: string, to: string) => http.get<WorkCalendarDayInfo[]>('/api/work/calendar-days/range', { from, to }),
  addCalendarDay: (i: WorkCalendarDayInput) => http.post<WorkCalendarDay>('/api/work/calendar-days', i),
  updateCalendarDay: (id: number, i: WorkCalendarDayInput) => http.put<WorkCalendarDay>(`/api/work/calendar-days/${id}`, i),
  deleteCalendarDay: (id: number, rowVersion: string) => http.del<boolean>(`/api/work/calendar-days/${id}?rowVersion=${encodeURIComponent(rowVersion)}`),
  copyCalendarDays: (fromYear: number, toYear: number, ids: number[]) => http.post<WorkCalendarCopyResult>('/api/work/calendar-days/copy', { fromYear, toYear, ids }),
  importCalendarDays: (file: File, apply: boolean) => {
    const form = new FormData(); form.append('file', file); form.append('apply', apply ? 'true' : 'false');
    return http.post<WorkCalendarImportResult>('/api/work/calendar-days/import', form);
  },
};
