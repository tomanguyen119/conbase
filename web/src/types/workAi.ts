// Work Management phase 5 – AI drafts (mirror of Conbase.Application.Work.WorkAi*). A draft never changes data; applying it needs a confirmation.
import type { TaskPriority } from './work';

export type WorkAiDraftType = 'TASK_BREAKDOWN' | 'STATUS_UPDATE' | 'WEEKLY_REPORT' | 'SCHEDULE_REVIEW';
export type WorkAiDraftStatus = 'DRAFT' | 'APPLIED' | 'DISCARDED';

export interface WorkAiStatus {
  available: boolean; reason: string | null; canUse: boolean; canManageSetting: boolean; tenantSetting: boolean | null; configured: boolean; killSwitch: boolean;
}
export interface WorkAiSource { kind: 'TASK' | 'COMMENT' | 'PROJECT_MILESTONE'; id: number; code: string | null; label: string }

export interface BreakdownSubtask { title: string; description: string | null; estimatedHours: number | null }
export interface BreakdownOutput { subtasks: BreakdownSubtask[]; checklist: string[]; notes: string | null; subtasksAllowed: boolean }
export interface TextOutput { text: string }
export interface WeeklyReportOutput { summary: string; risks: string[]; nextSteps: string[] }
export interface ScheduleSuggestion {
  taskId: number; taskNo: string | null; title: string; currentPriority: TaskPriority; currentStart: string | null; currentDue: string | null;
  priority: TaskPriority | null; startDate: string | null; dueDate: string | null; reason: string; rowVersion: string;
}
export interface ScheduleReviewOutput { suggestions: ScheduleSuggestion[] }

/** Facts of a weekly report: computed by the server from the database (the model only writes prose around them). */
export interface WeeklyFactTask { code: string | null; title: string; status: string; dueDate?: string | null; startDate?: string | null; forecastDue?: string | null;
  daysOverdue?: number; progressPercent?: number; completedDate?: string | null; kind?: string; date?: string }
export interface WeeklyFacts {
  project: string; today: string; weekFrom: string; weekTo: string; plannedFinish: string | null; forecastFinish: string | null; listTruncated: boolean;
  counts: { tasks: number; open: number; completedThisWeek: number; overdue: number; criticalOpen: number; forecastLate: number };
  overdueTasks: WeeklyFactTask[]; criticalTasks: WeeklyFactTask[]; forecastLateTasks: WeeklyFactTask[]; completedThisWeek: WeeklyFactTask[]; upcomingMilestones: WeeklyFactTask[];
}

export interface WorkAiDraft<O = unknown> {
  id: number; draftType: WorkAiDraftType; projectId: number; taskId: number | null; sourceLabel: string | null; promptVersion: string; status: WorkAiDraftStatus;
  facts: unknown; sources: WorkAiSource[]; output: O; warnings: string[]; model: string | null; createdAt: string; createdByName: string;
  appliedByName: string | null; appliedAt: string | null; applied: Record<string, unknown> | null; discardedAt: string | null; expired: boolean; rowVersion: string;
}
export interface WorkAiDraftListItem { id: number; draftType: WorkAiDraftType; projectId: number; taskId: number | null; sourceLabel: string | null;
  status: WorkAiDraftStatus; createdAt: string; appliedAt: string | null }

export interface BreakdownSubtaskInput { title: string; description: string | null; estimatedHours: number | null; priority: TaskPriority }
export interface ScheduleSuggestionInput { taskId: number; priority: TaskPriority | null; startDate: string | null; dueDate: string | null }
export interface WorkAiApplyInput {
  confirm: true; rowVersion: string; subtasks?: BreakdownSubtaskInput[]; checklist?: string[]; text?: string; suggestions?: ScheduleSuggestionInput[];
}
