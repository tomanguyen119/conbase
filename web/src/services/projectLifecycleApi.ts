import { http } from './http';
import type { WbsBaselineDto } from '../types/operations';
import type {
  ChangeRequestDto, ChangeRequestInput, CloseoutChecklistDto, CloseoutItemInput, CloseoutItemStatusInput, CloseoutTemplateInput, HandoverDetail, HandoverDto,
  HandoverInput, ProjectCloseCheck, ProjectLifecycleSettings, ProjectLifecycleSettingsInput, ScheduleVariance, WeeklyPlan,
} from '../types/projectLifecycle';

const P = (pid: number) => `/api/projects/${pid}`;

/** D6-03 project lifecycle. Every call is checked server-side (permission, company, project scope). */
export const projectLifecycleApi = {
  settings: () => http.get<ProjectLifecycleSettings>('/api/project-lifecycle/settings'),
  saveSettings: (i: ProjectLifecycleSettingsInput) => http.put<ProjectLifecycleSettings>('/api/project-lifecycle/settings', i),

  templates: () => http.get<CloseoutChecklistDto[]>('/api/project-lifecycle/closeout-templates'),
  createTemplate: (i: CloseoutTemplateInput) => http.post<CloseoutChecklistDto>('/api/project-lifecycle/closeout-templates', i),
  updateTemplate: (id: number, i: CloseoutTemplateInput, rowVersion: string) =>
    http.put<CloseoutChecklistDto>(`/api/project-lifecycle/closeout-templates/${id}?rowVersion=${encodeURIComponent(rowVersion)}`, i),
  deleteTemplate: (id: number) => http.del<boolean>(`/api/project-lifecycle/closeout-templates/${id}`),

  closeCheck: (pid: number) => http.get<ProjectCloseCheck>(`${P(pid)}/close-check`),

  changeRequests: (pid: number) => http.get<ChangeRequestDto[]>(`${P(pid)}/change-requests`),
  changeRequest: (pid: number, id: number) => http.get<ChangeRequestDto>(`${P(pid)}/change-requests/${id}`),
  createChangeRequest: (pid: number, i: ChangeRequestInput) => http.post<ChangeRequestDto>(`${P(pid)}/change-requests`, i),
  updateChangeRequest: (pid: number, id: number, i: ChangeRequestInput) => http.put<ChangeRequestDto>(`${P(pid)}/change-requests/${id}`, i),
  submitChangeRequest: (pid: number, id: number, rowVersion: string) => http.post<ChangeRequestDto>(`${P(pid)}/change-requests/${id}/submit`, { rowVersion }),
  cancelChangeRequest: (pid: number, id: number, rowVersion: string) => http.post<ChangeRequestDto>(`${P(pid)}/change-requests/${id}/cancel`, { rowVersion }),

  submitBaseline: (pid: number, id: number) => http.post<WbsBaselineDto>(`${P(pid)}/wbs/baselines/${id}/submit`, null),
  currentBaseline: (pid: number) => http.get<WbsBaselineDto | null>(`${P(pid)}/wbs/baselines/current`),
  variance: (pid: number) => http.get<ScheduleVariance>(`${P(pid)}/schedule-variance`),
  weeklyPlan: (pid: number, weekOf?: string) => http.get<WeeklyPlan>(`${P(pid)}/weekly-plan`, { weekOf }),

  checklists: (pid: number) => http.get<CloseoutChecklistDto[]>(`${P(pid)}/closeout-checklists`),
  createChecklist: (pid: number, i: { templateId: number | null; checklistName: string | null; description: string | null }) =>
    http.post<CloseoutChecklistDto>(`${P(pid)}/closeout-checklists`, i),
  addItem: (pid: number, cid: number, i: CloseoutItemInput) => http.post<CloseoutChecklistDto>(`${P(pid)}/closeout-checklists/${cid}/items`, i),
  updateItem: (pid: number, cid: number, itemId: number, i: CloseoutItemInput) => http.put<CloseoutChecklistDto>(`${P(pid)}/closeout-checklists/${cid}/items/${itemId}`, i),
  deleteItem: (pid: number, cid: number, itemId: number, rowVersion: string) =>
    http.del<CloseoutChecklistDto>(`${P(pid)}/closeout-checklists/${cid}/items/${itemId}?rowVersion=${encodeURIComponent(rowVersion)}`),
  itemStatus: (pid: number, cid: number, itemId: number, i: CloseoutItemStatusInput) =>
    http.post<CloseoutChecklistDto>(`${P(pid)}/closeout-checklists/${cid}/items/${itemId}/status`, i),

  handovers: (pid: number) => http.get<HandoverDto[]>(`${P(pid)}/handovers`),
  handover: (pid: number, id: number) => http.get<HandoverDetail>(`${P(pid)}/handovers/${id}`),
  createHandover: (pid: number, i: HandoverInput) => http.post<HandoverDetail>(`${P(pid)}/handovers`, i),
  updateHandover: (pid: number, id: number, i: HandoverInput) => http.put<HandoverDetail>(`${P(pid)}/handovers/${id}`, i),
  confirmHandover: (pid: number, id: number, rowVersion: string) => http.post<HandoverDetail>(`${P(pid)}/handovers/${id}/confirm`, { rowVersion }),
  cancelHandover: (pid: number, id: number, rowVersion: string) => http.post<HandoverDetail>(`${P(pid)}/handovers/${id}/cancel`, { rowVersion }),
};
