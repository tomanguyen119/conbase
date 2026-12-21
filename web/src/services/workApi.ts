import { http } from './http';
import type { ListParams, PagedResult } from '../types/api';
import type { GanttChange, GanttNewDependency, GanttPreview, GanttView, MyWork, TaskBoard, TaskDetail, TaskInput, TaskMemberRole, TaskStatusInput, TaskTransitionDto, TaskWorkflow, WorkTaskItem } from '../types/work';

export interface TaskListParams extends ListParams {
  projectId?: number; assigneeUserId?: number; mine?: boolean; statusCode?: string; category?: string; priority?: string; overdue?: boolean;
  openOnly?: boolean; topLevelOnly?: boolean; parentTaskId?: number; dueFrom?: string; dueTo?: string;
}

const t = (id: number) => `/api/work/tasks/${id}`;

export const workApi = {
  workflow: () => http.get<TaskWorkflow>('/api/work/workflow'),
  saveWorkflow: (statuses: TaskStatusInput[], transitions: TaskTransitionDto[]) => http.put<TaskWorkflow>('/api/work/workflow', { statuses, transitions }),
  my: () => http.get<MyWork>('/api/work/my'),
  board: (projectId: number) => http.get<TaskBoard>('/api/work/board', { projectId }),
  list: (p: TaskListParams) => http.get<PagedResult<WorkTaskItem>>('/api/work/tasks', p),
  get: (id: number) => http.get<TaskDetail>(t(id)),
  create: (i: TaskInput) => http.post<TaskDetail>('/api/work/tasks', i),
  update: (id: number, i: TaskInput) => http.put<TaskDetail>(t(id), i),
  remove: (id: number, rowVersion: string) => http.del<boolean>(`${t(id)}?rowVersion=${encodeURIComponent(rowVersion)}`),
  status: (id: number, statusCode: string, rowVersion: string, note?: string | null, sortOrder?: number | null) =>
    http.post<TaskDetail>(`${t(id)}/status`, { statusCode, note: note ?? null, rowVersion, sortOrder: sortOrder ?? null }),
  progress: (id: number, progressPercent: number, rowVersion: string) => http.post<TaskDetail>(`${t(id)}/progress`, { progressPercent, rowVersion }),
  /** W2-08: drop the hand-entered progress and follow the linked WBS item again (one way WBS → task). */
  syncWbs: (id: number) => http.post<TaskDetail>(`${t(id)}/sync-wbs`),
  addMember: (id: number, userId: number, memberRole: TaskMemberRole) => http.post<TaskDetail>(`${t(id)}/members`, { userId, memberRole }),
  removeMember: (id: number, memberId: number) => http.del<TaskDetail>(`${t(id)}/members/${memberId}`),
  watch: (id: number) => http.post<TaskDetail>(`${t(id)}/watch`),
  addCheck: (id: number, title: string) => http.post<TaskDetail>(`${t(id)}/checklist`, { title, isDone: null, rowVersion: null }),
  updateCheck: (id: number, itemId: number, title: string, isDone: boolean, rowVersion: string) =>
    http.put<TaskDetail>(`${t(id)}/checklist/${itemId}`, { title, isDone, rowVersion }),
  deleteCheck: (id: number, itemId: number) => http.del<TaskDetail>(`${t(id)}/checklist/${itemId}`),
  comment: (id: number, body: string, clientRequestId: string, mentionUserIds: number[] = []) =>
    http.post<TaskDetail>(`${t(id)}/comments`, { body, clientRequestId, mentionUserIds }),
  attach: (id: number, file: Blob, fileName: string) => {
    const f = new FormData();
    f.append('file', file, fileName);
    return http.post<TaskDetail>(`${t(id)}/attachments`, f);
  },
  gantt: (projectId: number, baselineId?: number | null) => http.get<GanttView>('/api/work/gantt', { projectId, baselineId: baselineId ?? undefined }),
  ganttPreview: (projectId: number, changes: GanttChange[], newDependency: GanttNewDependency | null = null, cascade = true) =>
    http.post<GanttPreview>('/api/work/gantt/preview', { projectId, changes, newDependency, cascade }),
  ganttApply: (projectId: number, changes: GanttChange[]) => http.post<GanttView>('/api/work/gantt/apply', { projectId, changes }),
  addDependency: (projectId: number, d: GanttNewDependency, shifts: GanttChange[]) => http.post<GanttView>('/api/work/gantt/dependencies', { projectId, ...d, shifts }),
  removeDependency: (projectId: number, id: number) => http.del<GanttView>(`/api/work/gantt/dependencies/${id}?projectId=${projectId}`),
  download: (id: number, documentId: number, name: string) => http.download(`${t(id)}/attachments/${documentId}`, undefined, name),
};
