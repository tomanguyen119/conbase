import { http } from './http';
import type { ApplyTemplateResult, TaskRecurrenceDetail, TaskRecurrenceRunResult, TaskRecurrenceDto, TaskRecurrenceInput, TaskTemplateDetail, TaskTemplateInput, TaskTemplateListItem } from '../types/workTemplates';

/** Work Management phase 4 (V087): task templates (/api/work/templates) and recurring tasks (/api/work/recurrences). */
export const workTemplatesApi = {
  list: (includeInactive = false, search?: string) => http.get<TaskTemplateListItem[]>('/api/work/templates', { includeInactive: includeInactive || undefined, search: search || undefined }),
  get: (id: number) => http.get<TaskTemplateDetail>(`/api/work/templates/${id}`),
  create: (i: TaskTemplateInput) => http.post<TaskTemplateDetail>('/api/work/templates', i),
  update: (id: number, i: TaskTemplateInput) => http.put<TaskTemplateDetail>(`/api/work/templates/${id}`, i),
  fromTask: (taskId: number, templateName: string, description: string | null, includeSubtasks: boolean) =>
    http.post<TaskTemplateDetail>(`/api/work/templates/from-task/${taskId}`, { templateName, description, includeSubtasks }),
  apply: (id: number, projectId: number, startDate: string, assigneeUserId: number | null) =>
    http.post<ApplyTemplateResult>(`/api/work/templates/${id}/apply`, { projectId, startDate, assigneeUserId }),
  rules: (projectId?: number | null) => http.get<TaskRecurrenceDto[]>('/api/work/recurrences', { projectId: projectId ?? undefined }),
  rule: (id: number) => http.get<TaskRecurrenceDetail>(`/api/work/recurrences/${id}`),
  createRule: (i: TaskRecurrenceInput) => http.post<TaskRecurrenceDetail>('/api/work/recurrences', i),
  updateRule: (id: number, i: TaskRecurrenceInput) => http.put<TaskRecurrenceDetail>(`/api/work/recurrences/${id}`, i),
  ruleAction: (id: number, action: 'pause' | 'resume' | 'end', rowVersion: string) => http.post<TaskRecurrenceDetail>(`/api/work/recurrences/${id}/${action}`, { rowVersion }),
  /** "Tạo ngay": the occurrences due now through the same idempotent generator as the job. */
  runNow: (id: number) => http.post<TaskRecurrenceRunResult>(`/api/work/recurrences/${id}/run`, {}),
};
