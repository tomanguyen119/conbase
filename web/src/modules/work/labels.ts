import type { Tone } from '../../design-system/Badge';
import type { TaskCategory, TaskCore, TaskInput, TaskMemberRole, TaskPriority, TaskStatusDto, TaskTransitionDto } from '../../types/work';

export const taskPriority: Record<TaskPriority, { label: string; tone: Tone }> = {
  LOW: { label: 'Thấp', tone: 'neutral' }, MEDIUM: { label: 'Trung bình', tone: 'info' }, HIGH: { label: 'Cao', tone: 'warning' }, URGENT: { label: 'Khẩn', tone: 'danger' },
};
export const priorities = Object.keys(taskPriority) as TaskPriority[];

export const taskCategory: Record<TaskCategory, { label: string; tone: Tone }> = {
  TODO: { label: 'Cần làm', tone: 'neutral' }, IN_PROGRESS: { label: 'Đang làm', tone: 'info' }, DONE: { label: 'Hoàn thành', tone: 'success' }, CANCELLED: { label: 'Đã hủy', tone: 'danger' },
};
export const categories = Object.keys(taskCategory) as TaskCategory[];

export const memberRole: Record<TaskMemberRole | 'ASSIGNEE', string> = {
  ASSIGNEE: 'Thực hiện', COLLABORATOR: 'Phối hợp', WATCHER: 'Theo dõi', APPROVER: 'Duyệt',
};

export const isOpen = (c: TaskCategory) => c === 'TODO' || c === 'IN_PROGRESS';

/**
 * Statuses a task may move to from `from` – the same rule as the server: active statuses other than the current one, limited to the configured
 * transitions when the tenant has any (no transition configured = free movement).
 */
export function workflowTargets(statuses: TaskStatusDto[], transitions: TaskTransitionDto[], from: string): string[] {
  const active = [...statuses].filter(s => s.isActive && s.statusCode !== from).sort((a, b) => a.sortOrder - b.sortOrder).map(s => s.statusCode);
  return transitions.length === 0 ? active : active.filter(s => transitions.some(t => t.fromStatusCode === from && t.toStatusCode === s));
}

/** User ids mentioned in a comment, written as @[123] (the format the server reads). */
export const mentionIds = (body: string) => [...new Set([...body.matchAll(/@\[(\d{1,18})\]/g)].map(m => Number(m[1])))];

/** Renders a comment for reading: @[id] becomes @Name when the person is known. */
export const renderMentions = (body: string, names: Map<number, string>) => body.replace(/@\[(\d{1,18})\]/g, (_, id) => `@${names.get(Number(id)) ?? id}`);

/** A due date in the local calendar: overdue / today / within 3 days. */
export function dueTone(due: string | null, category: TaskCategory, today = new Date()): Tone {
  if (!due || !isOpen(category)) return 'neutral';
  const t = new Date(today.getFullYear(), today.getMonth(), today.getDate()).getTime();
  const d = new Date(`${due}T00:00:00`).getTime();
  if (d < t) return 'danger';
  if (d - t <= 3 * 86_400_000) return 'warning';
  return 'neutral';
}

/** The edit form of an existing task (the server keeps the project). */
export const inputOf = (t: TaskCore): TaskInput => ({
  projectId: t.projectId, parentTaskId: t.parentTaskId, title: t.title, description: t.description, priority: t.priority, assigneeUserId: t.assigneeUserId,
  wbsItemId: t.wbsItemId, startDate: t.startDate, dueDate: t.dueDate, estimatedHours: t.estimatedHours, reminderAt: t.reminderAt,
  requiresApproval: t.requiresApproval, isMilestone: t.isMilestone, rowVersion: t.rowVersion,
});

/** Client-side checks that mirror the server's (the server checks again). */
export function taskProblems(i: { title: string; startDate: string | null; dueDate: string | null; estimatedHours: number | null }): Record<string, string> {
  const e: Record<string, string> = {};
  if (!i.title.trim()) e.title = 'Vui lòng nhập tên công việc.';
  else if (i.title.trim().length > 255) e.title = 'Tối đa 255 ký tự.';
  if (i.startDate && i.dueDate && i.startDate > i.dueDate) e.dueDate = 'Hạn hoàn thành phải sau ngày bắt đầu.';
  if (i.estimatedHours != null && (i.estimatedHours < 0 || i.estimatedHours > 100000)) e.estimatedHours = 'Giờ ước tính không hợp lệ.';
  return e;
}

/** Converts a UTC ISO time to the value of an <input type="datetime-local"> (local time) and back. */
export const toLocalInput = (iso: string | null) => {
  if (!iso) return '';
  const d = new Date(iso.endsWith('Z') || iso.includes('+') ? iso : `${iso}Z`);
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}T${p(d.getHours())}:${p(d.getMinutes())}`;
};
export const fromLocalInput = (v: string) => (v ? new Date(v).toISOString() : null);
