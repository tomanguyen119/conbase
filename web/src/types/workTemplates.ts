import type { TaskPriority } from './work';

/** Work Management phase 4 (V087): task templates and recurring tasks. */
export interface TaskTemplateListItem {
  id: number; templateName: string; description: string | null; isActive: boolean; itemCount: number; activeRuleCount: number;
  createdByName: string | null; createdAt: string; rowVersion: string;
}
export interface TaskTemplateHead {
  id: number; templateName: string; description: string | null; isActive: boolean; sourceTaskId: number | null; createdByName: string | null;
  createdAt: string; rowVersion: string;
}
export interface TaskTemplateItemDto {
  id: number; parentItemId: number | null; title: string; description: string | null; priority: TaskPriority; estimatedHours: number | null;
  startOffsetDays: number | null; dueOffsetDays: number | null; requiresApproval: boolean; sortOrder: number; depth: number; checklist: string[];
}
export interface TaskTemplateDetail { template: TaskTemplateHead; items: TaskTemplateItemDto[]; activeRuleCount: number }
export interface TaskTemplateItemInput {
  key: string; parentKey: string | null; title: string; description: string | null; priority: TaskPriority; estimatedHours: number | null;
  startOffsetDays: number | null; dueOffsetDays: number | null; requiresApproval: boolean; checklist: string[];
}
export interface TaskTemplateInput { templateName: string; description: string | null; isActive: boolean; items: TaskTemplateItemInput[]; rowVersion?: string | null }
export interface ApplyTemplateResult { templateId: number; projectId: number; createdCount: number; rootTaskIds: number[]; taskNos: string[] }

export type RecurrenceFrequency = 'DAILY' | 'WEEKLY' | 'MONTHLY';
export type RecurrenceStatus = 'ACTIVE' | 'PAUSED' | 'ENDED';
export interface TaskRecurrenceDto {
  id: number; projectId: number; projectCode: string; projectName: string; templateId: number; templateName: string; templateActive: boolean;
  ruleName: string; assigneeUserId: number | null; assigneeName: string | null; frequency: RecurrenceFrequency; intervalCount: number;
  weekDays: number | null; monthDay: number | null; startDate: string; endDate: string | null; maxOccurrences: number | null; leadDays: number;
  status: RecurrenceStatus; generatedCount: number; lastOccurrenceDate: string | null; lastRunAt: string | null; lastRunNote: string | null;
  createdByName: string | null; createdAt: string; rowVersion: string; nextOccurrence: string | null;
}
export interface TaskOccurrenceDto { occurrenceDate: string; taskCount: number; createdAt: string; firstTaskId: number | null; firstTaskNo: string | null }
export interface TaskRecurrenceDetail { rule: TaskRecurrenceDto; occurrences: TaskOccurrenceDto[]; upcoming: string[] }
export interface TaskRecurrenceInput {
  projectId: number; templateId: number; ruleName: string; assigneeUserId: number | null; frequency: RecurrenceFrequency; intervalCount: number;
  weekDays: number | null; monthDay: number | null; startDate: string; endDate: string | null; maxOccurrences: number | null; leadDays: number;
  rowVersion?: string | null;
}
export interface TaskRecurrenceRunResult { createdCount: number; detail: TaskRecurrenceDetail }
