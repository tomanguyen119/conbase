import { http } from './http';
import type { ProgressEntryDto } from '../types/operations';
import type { FollowUpTaskInput, LinkCandidate, LinkTypeDto, ProgressProposalInput, RecordTasksView, TaskDetail, TaskLinksView, WbsProposal } from '../types/work';

const t = (id: number) => `/api/work/tasks/${id}`;
const rec = (entityName: string, entityId: number) => `/api/work/records/${encodeURIComponent(entityName)}/${entityId}/tasks`;

/** Work Management phase 6 (V089): task ↔ construction record links, follow-up tasks, WBS progress proposals. The server checks every rule. */
export const workLinkApi = {
  types: () => http.get<LinkTypeDto[]>('/api/work/link-types'),
  links: (taskId: number) => http.get<TaskLinksView>(`${t(taskId)}/links`),
  candidates: (taskId: number, entityName: string, search?: string) =>
    http.get<LinkCandidate[]>(`${t(taskId)}/link-candidates`, { entityName, search: search || undefined }),
  addLink: (taskId: number, entityName: string, entityId: number) => http.post<TaskLinksView>(`${t(taskId)}/links`, { entityName, entityId }),
  removeLink: (taskId: number, linkId: number) => http.del<TaskLinksView>(`${t(taskId)}/links/${linkId}`),
  recordTasks: (entityName: string, entityId: number) => http.get<RecordTasksView>(rec(entityName, entityId)),
  createFromRecord: (entityName: string, entityId: number, i: FollowUpTaskInput) => http.post<TaskDetail>(rec(entityName, entityId), i),
  proposals: (projectId: number) => http.get<WbsProposal[]>('/api/work/wbs-proposals', { projectId }),
  propose: (i: ProgressProposalInput) => http.post<{ entry: ProgressEntryDto; linkedTaskIds: number[] }>('/api/work/wbs-proposals', i),
};
