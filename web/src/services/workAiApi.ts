import { http } from './http';
import type { WorkAiApplyInput, WorkAiDraft, WorkAiDraftListItem, WorkAiDraftType, WorkAiStatus } from '../types/workAi';

const B = '/api/work/ai';

/** Work Management AI drafts. Generating stores a private draft and changes nothing; apply needs confirm = true and runs with the caller's rights. */
export const workAiApi = {
  status: () => http.get<WorkAiStatus>(`${B}/status`),
  setSetting: (enabled: boolean | null) => http.put<WorkAiStatus>(`${B}/settings`, { enabled }),
  breakdown: (taskId: number) => http.post<WorkAiDraft>(`${B}/tasks/${taskId}/breakdown`),
  statusUpdate: (taskId: number) => http.post<WorkAiDraft>(`${B}/tasks/${taskId}/status-update`),
  weeklyReport: (projectId: number) => http.post<WorkAiDraft>(`${B}/projects/${projectId}/weekly-report`),
  scheduleReview: (projectId: number) => http.post<WorkAiDraft>(`${B}/projects/${projectId}/schedule-review`),
  drafts: (p: { projectId?: number; taskId?: number; draftType?: WorkAiDraftType }) => http.get<WorkAiDraftListItem[]>(`${B}/drafts`, p),
  draft: (id: number) => http.get<WorkAiDraft>(`${B}/drafts/${id}`),
  apply: (id: number, input: WorkAiApplyInput) => http.post<WorkAiDraft>(`${B}/drafts/${id}/apply`, input),
  discard: (id: number, rowVersion: string) => http.post<WorkAiDraft>(`${B}/drafts/${id}/discard`, { rowVersion }),
};
