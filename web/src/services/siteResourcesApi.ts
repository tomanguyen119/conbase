// D6-04 (BAD-030 §3.1–3.3): company site policy, crews / shifts, crew attendance, work orders.
import { http } from './http';
import type { PagedResult } from '../types/api';
import type { ManpowerInput } from '../types/operations';
import type {
  CrewAttendanceDetail, CrewAttendanceInput, CrewAttendanceListItem, CrewDetail, CrewInput, CrewListItem, CrewMemberInput, ShiftDto, ShiftInput, SitePolicyDto,
  SitePolicyInput, WorkOrderInput, WorkOrderItem,
} from '../types/siteResources';

export const sitePolicyApi = {
  get: () => http.get<SitePolicyDto>('/api/site-policy'),
  save: (i: SitePolicyInput) => http.put<SitePolicyDto>('/api/site-policy', i),
};

export const crewApi = {
  list: (p: { search?: string; includeInactive?: boolean } = {}) => http.get<CrewListItem[]>('/api/crews', p),
  get: (id: number) => http.get<CrewDetail>(`/api/crews/${id}`),
  create: (i: CrewInput) => http.post<CrewDetail>('/api/crews', i),
  update: (id: number, i: CrewInput) => http.put<CrewDetail>(`/api/crews/${id}`, i),
  addMember: (id: number, i: CrewMemberInput) => http.post<CrewDetail>(`/api/crews/${id}/members`, i),
  updateMember: (id: number, memberId: number, i: CrewMemberInput) => http.put<CrewDetail>(`/api/crews/${id}/members/${memberId}`, i),
  removeMember: (id: number, memberId: number) => http.del<CrewDetail>(`/api/crews/${id}/members/${memberId}`),
  shifts: (includeInactive = false) => http.get<ShiftDto[]>('/api/crews/shifts', { includeInactive }),
  createShift: (i: ShiftInput) => http.post<ShiftDto>('/api/crews/shifts', i),
  updateShift: (id: number, i: ShiftInput) => http.put<ShiftDto>(`/api/crews/shifts/${id}`, i),
};

export const attendanceApi = {
  list: (projectId: number, p: { page?: number; pageSize?: number; status?: string; crewId?: number; from?: string; to?: string } = {}) =>
    http.get<PagedResult<CrewAttendanceListItem>>(`/api/projects/${projectId}/crew-attendance`, p),
  manpower: (projectId: number, date: string) => http.get<ManpowerInput[]>(`/api/projects/${projectId}/crew-attendance/manpower`, { date }),
  get: (id: number) => http.get<CrewAttendanceDetail>(`/api/crew-attendance/${id}`),
  create: (projectId: number, i: CrewAttendanceInput) => http.post<CrewAttendanceDetail>(`/api/projects/${projectId}/crew-attendance`, i),
  update: (id: number, i: CrewAttendanceInput) => http.put<CrewAttendanceDetail>(`/api/crew-attendance/${id}`, i),
  submit: (id: number) => http.post<CrewAttendanceDetail>(`/api/crew-attendance/${id}/submit`),
  cancel: (id: number) => http.post<CrewAttendanceDetail>(`/api/crew-attendance/${id}/cancel`),
};

export const workOrderApi = {
  list: (p: { projectId: number; contractId?: number; crewId?: number; openOnly?: boolean; page?: number; pageSize?: number }) =>
    http.get<PagedResult<WorkOrderItem>>('/api/work/work-orders', p),
  get: (taskId: number) => http.get<WorkOrderItem>(`/api/work/work-orders/${taskId}`),
  create: (i: WorkOrderInput) => http.post<WorkOrderItem>('/api/work/work-orders', i),
  setQuantity: (taskId: number, assignedQuantity: number) => http.put<WorkOrderItem>(`/api/work/work-orders/${taskId}/quantity`, { assignedQuantity }),
};
