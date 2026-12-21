// Work Management (V084) – mirrors Conbase.Application.Work. The server enforces every rule; the screen only hides what would be refused.
export type TaskCategory = 'TODO' | 'IN_PROGRESS' | 'DONE' | 'CANCELLED';
export type TaskPriority = 'LOW' | 'MEDIUM' | 'HIGH' | 'URGENT';
export type TaskMemberRole = 'COLLABORATOR' | 'WATCHER' | 'APPROVER';

export interface TaskStatusDto { id: number; statusCode: string; statusName: string; category: TaskCategory; sortOrder: number; wipLimit: number | null; isDefault: boolean; isActive: boolean }
export interface TaskTransitionDto { fromStatusCode: string; toStatusCode: string }
export interface TaskWorkflow { statuses: TaskStatusDto[]; transitions: TaskTransitionDto[] }
export type TaskStatusInput = Omit<TaskStatusDto, 'id'>;

export interface WorkTaskItem {
  id: number; taskNo: string | null; projectId: number; projectCode: string; projectName: string; parentTaskId: number | null; title: string;
  priority: TaskPriority; statusCode: string; statusName: string; category: TaskCategory; assigneeUserId: number | null; assigneeName: string | null;
  startDate: string | null; dueDate: string | null; progressPercent: number; estimatedHours: number | null; subtaskCount: number; subtaskDone: number;
  checklistTotal: number; checklistDone: number; commentCount: number; overdue: boolean; sortOrder: number; requiresApproval: boolean; myRole: string | null; rowVersion: string;
}

export interface TaskMember { id: number; userId: number; fullName: string; memberRole: TaskMemberRole }
export interface TaskChecklistItem { id: number; title: string; isDone: boolean; doneByName: string | null; doneAt: string | null; sortOrder: number; rowVersion: string }
export interface TaskHistory { id: number; fromStatusCode: string | null; toStatusCode: string; note: string | null; changedByName: string; changedAt: string }
export interface TaskComment { id: number; body: string; createdBy: number; createdByName: string; createdAt: string; editedAt: string | null }
export interface TaskAttachment { documentId: number; documentNo: string; title: string; fileName: string; fileSize: number; createdByName: string | null; createdAt: string }

export interface TaskCore {
  id: number; taskNo: string | null; projectId: number; projectCode: string; projectName: string; parentTaskId: number | null; parentTitle: string | null;
  title: string; description: string | null; priority: TaskPriority; statusCode: string; statusName: string; category: TaskCategory;
  assigneeUserId: number | null; assigneeName: string | null; wbsItemId: number | null; wbsCode: string | null; wbsName: string | null;
  startDate: string | null; dueDate: string | null; actualStart: string | null; completedAt: string | null; progressPercent: number; estimatedHours: number | null;
  reminderAt: string | null; requiresApproval: boolean; isMilestone: boolean; createdBy: number | null; createdByName: string | null; createdAt: string; overdue: boolean; rowVersion: string;
}
export interface TaskAbilities { canEdit: boolean; canWork: boolean; canComment: boolean; canApprove: boolean }
export interface TaskDetail {
  task: TaskCore; can: TaskAbilities; members: TaskMember[]; checklist: TaskChecklistItem[]; subtasks: WorkTaskItem[]; history: TaskHistory[];
  comments: TaskComment[]; attachments: TaskAttachment[]; allowedStatusCodes: string[];
}

export interface TaskBoardColumn { status: TaskStatusDto; count: number; overLimit: boolean }
export interface TaskBoard { projectId: number; projectLabel: string | null; columns: TaskBoardColumn[]; items: WorkTaskItem[]; truncated: boolean }
export interface MyWorkSummary { open: number; overdue: number; dueToday: number; dueThisWeek: number; noDueDate: number; watching: number }
export interface MyWork { summary: MyWorkSummary; items: WorkTaskItem[] }

export interface TaskInput {
  projectId: number; parentTaskId: number | null; title: string; description: string | null; priority: TaskPriority; assigneeUserId: number | null;
  wbsItemId: number | null; startDate: string | null; dueDate: string | null; estimatedHours: number | null; reminderAt: string | null; requiresApproval: boolean;
  isMilestone?: boolean; statusCode?: string | null; rowVersion?: string | null;
}

// Gantt (V085)
export type DependencyType = 'FS' | 'SS' | 'FF' | 'SF';
export interface GanttTask {
  id: number; taskNo: string | null; title: string; parentTaskId: number | null; statusCode: string; statusName: string; category: TaskCategory;
  assigneeName: string | null; startDate: string | null; dueDate: string | null; isMilestone: boolean; progressPercent: number; actualStart: string | null;
  completedDate: string | null; forecastStart: string | null; forecastDue: string | null; forecastLate: boolean; baselineStart: string | null; baselineDue: string | null;
  isCritical: boolean; totalFloat: number | null; sortOrder: number; locked: boolean; rowVersion: string;
  /** W2-08: WBS link and where the progress comes from – WBS (verified WBS progress, one way), MANUAL (hand update after the last sync), LINKED (nothing synced yet). */
  wbsItemId?: number | null; wbsCode?: string | null; progressSource?: GanttProgressSource | null; wbsSyncedAt?: string | null; actualEnd?: string | null;
}
export type GanttProgressSource = 'WBS' | 'MANUAL' | 'LINKED';
export interface GanttDependency { id: number; predecessorTaskId: number; successorTaskId: number; dependencyType: DependencyType; lagDays: number; violated: boolean }
export interface GanttBaseline { id: number; baselineNo: number; baselineName: string; createdAt: string; taskCount: number }
export interface GanttProjectMilestone { id: number; milestoneName: string; plannedDate: string; actualDate: string | null; status: string }
export interface GanttView {
  projectId: number; projectLabel: string | null; today: string; tasks: GanttTask[]; dependencies: GanttDependency[]; baselines: GanttBaseline[];
  baselineId: number | null; projectMilestones: GanttProjectMilestone[]; plannedFinish: string | null; forecastFinish: string | null; canManage: boolean; truncated: boolean;
}
export interface GanttChange { taskId: number; startDate: string; dueDate: string; rowVersion: string }
export interface GanttNewDependency { predecessorTaskId: number; successorTaskId: number; dependencyType: DependencyType; lagDays: number }
export interface GanttPreviewChange {
  taskId: number; taskNo: string | null; title: string; oldStart: string | null; oldDue: string | null; newStart: string; newDue: string; cascaded: boolean; rowVersion: string;
}
export interface GanttViolation { predecessorTaskId: number; successorTaskId: number; dependencyType: DependencyType; lagDays: number; message: string }
export interface GanttPreview { changes: GanttPreviewChange[]; violations: GanttViolation[]; finishBefore: string | null; finishAfter: string | null; criticalAfter: number[] }

// Construction integration (V089): task ↔ business record links, follow-up tasks from a record, WBS progress proposals
export type TaskLinkKind = 'RELATED' | 'SOURCE' | 'PROGRESS';
export interface TaskLinkDto {
  id: number; entityName: string; entityLabel: string; entityId: number; linkKind: TaskLinkKind; visible: boolean; exists: boolean; code: string | null;
  title: string | null; status: string | null; statusLabel: string | null; dueDate: string | null; createdByName: string | null; createdAt: string;
}
export interface WbsProposal {
  wbsItemId: number; wbsCode: string; wbsName: string; isLeaf: boolean; taskCount: number; doneCount: number; verifiedPercent: number; hasPendingEntry: boolean;
  ready: boolean; reason: string | null; canPropose: boolean; rule: string;
}
export interface TaskLinksView { taskId: number; projectId: number; canEdit: boolean; links: TaskLinkDto[]; proposal: WbsProposal | null }
export interface LinkTypeDto { entityName: string; label: string; canView: boolean; canCreateFrom: boolean; followUpStatuses: string[]; statusLabels: Record<string, string> }
export interface LinkCandidate { entityId: number; code: string | null; title: string | null; status: string; statusLabel: string; dueDate: string | null; linked: boolean }
export interface RecordTask {
  taskId: number; taskNo: string | null; title: string; statusCode: string; statusName: string; category: TaskCategory; assigneeName: string | null;
  dueDate: string | null; progressPercent: number; overdue: boolean; linkKind: TaskLinkKind;
}
export interface FollowUpDraft {
  projectId: number; title: string; description: string | null; priority: TaskPriority; assigneeUserId: number | null; wbsItemId: number | null; dueDate: string | null;
}
export interface RecordTasksView {
  entityName: string; entityLabel: string; entityId: number; projectId: number; code: string | null; title: string | null; status: string; statusLabel: string;
  canCreate: boolean; createBlockedReason: string | null; draft: FollowUpDraft | null; tasks: RecordTask[];
}
export interface FollowUpTaskInput {
  clientRequestId: string; title: string; description: string | null; priority: TaskPriority; assigneeUserId: number | null; wbsItemId: number | null;
  startDate: string | null; dueDate: string | null; estimatedHours: number | null; reminderAt: string | null; requiresApproval: boolean;
}
export interface ProgressProposalInput { projectId: number; wbsItemId: number; entryDate: string | null; progressPercent: number; note: string | null; submit: boolean }
// Calendar, workload, timesheet (V086)
export interface CapacitySettings { hoursPerDay: number; workingDays: number[]; configured: boolean; rowVersion: string | null }
export interface CalendarTask {
  id: number; taskNo: string | null; title: string; projectId: number; projectCode: string; statusName: string; category: TaskCategory; priority: TaskPriority;
  assigneeUserId: number | null; assigneeName: string | null; startDate: string | null; dueDate: string | null; isMilestone: boolean; overdue: boolean;
  rowVersion: string; canReschedule: boolean;
}
export interface CalendarMilestone { id: number; projectId: number; milestoneName: string; plannedDate: string; actualDate: string | null; status: string }
export interface CalendarView {
  from: string; to: string; today: string; projectId: number | null; projectLabel: string | null; mine: boolean; tasks: CalendarTask[];
  milestones: CalendarMilestone[]; truncated: boolean; calendarDays: WorkCalendarDayInfo[];
}
export interface WorkloadPeriod { start: string; end: string; workingDays: number; capacityHours: number; holidays: number }
export interface WorkloadCell { start: string; loadHours: number; capacityHours: number; loggedHours: number; overloaded: boolean }
export interface WorkloadPerson {
  userId: number; fullName: string; employeeCode: string | null; departmentName: string | null; jobTitle: string | null; hrStatus: string | null;
  terminationDate: string | null; cells: WorkloadCell[]; totalLoad: number; totalCapacity: number; totalLogged: number; taskCount: number;
  unestimatedTasks: number; overloadedPeriods: number;
}
export interface WorkloadView {
  from: string; to: string; granularity: 'day' | 'week'; today: string; capacity: CapacitySettings; periods: WorkloadPeriod[]; people: WorkloadPerson[];
  hrDataLinked: boolean; truncated: boolean; calendarDays: WorkCalendarDayInfo[];
}
export type TimesheetStatus = 'DRAFT' | 'SUBMITTED' | 'APPROVED' | 'REJECTED';
export interface TimesheetHeader {
  id: number; companyId: number; userId: number; userName: string; weekStart: string; status: TimesheetStatus; totalHours: number; workflowInstanceId: number | null;
  submittedAt: string | null; submitNote: string | null; decidedAt: string | null; decidedByName: string | null; reopenCount: number; reopenedAt: string | null;
  reopenedByName: string | null; reopenReason: string | null; rowVersion: string;
}
export interface TimeEntry { id: number; taskId: number; workDate: string; hours: number; note: string | null; rowVersion: string }
export interface TimesheetRow { taskId: number; taskNo: string | null; title: string; projectId: number; projectCode: string; category: TaskCategory; taskDeleted: boolean; entries: TimeEntry[] }
export interface TimesheetView {
  sheet: TimesheetHeader | null; userId: number; userName: string; weekStart: string; weekEnd: string; today: string; days: string[]; rows: TimesheetRow[];
  dayTotals: number[]; total: number; capacity: CapacitySettings; weekCapacity: number;
  can: { edit: boolean; submit: boolean; withdraw: boolean; reopen: boolean }; dayCapacity: number[]; calendarDays: WorkCalendarDayInfo[];
}
export interface LoggableTask { id: number; taskNo: string | null; title: string; projectId: number; projectCode: string; category: TaskCategory; startDate: string | null; dueDate: string | null }
export interface TimesheetListItem { id: number; userId: number; userName: string; weekStart: string; status: TimesheetStatus; totalHours: number; submittedAt: string | null; decidedAt: string | null; reopenCount: number }
export interface TimeEntryListItem {
  id: number; workDate: string; userId: number; personName: string; taskId: number; taskNo: string | null; taskTitle: string; projectId: number; projectCode: string;
  hours: number; note: string | null; sheetStatus: TimesheetStatus;
}
// Tenant working calendar (V092): holidays / days off (whole or half) and compensatory working days
export type WorkCalendarDayType = 'HOLIDAY' | 'WORKDAY';
/** A calendar day as the planning screens show it; hours = standard capacity of that day after the calendar. */
export interface WorkCalendarDayInfo { date: string; dayType: WorkCalendarDayType; dayName: string; hours: number; companyOnly: boolean }
export interface WorkCalendarDay {
  id: number; calendarDate: string; dayType: WorkCalendarDayType; dayName: string; workingHours: number | null; companyOnly: boolean; companyName: string | null;
  note: string | null; updatedByName: string | null; updatedAt: string | null; rowVersion: string;
}
export interface WorkCalendarDayInput {
  calendarDate: string; dayType: WorkCalendarDayType; dayName: string; workingHours: number | null; companyOnly: boolean; note: string | null; rowVersion?: string | null;
}
export interface WorkCalendarYear { year: number; capacity: CapacitySettings; days: WorkCalendarDay[]; canManage: boolean }
export interface WorkCalendarCopyResult { created: number; skipped: string[]; target: WorkCalendarYear }
export interface WorkCalendarImportRow {
  rowNo: number; calendarDate: string; dayType: WorkCalendarDayType; dayName: string; workingHours: number | null; companyOnly: boolean; note: string | null; exists: boolean;
}
export interface WorkCalendarImportResult { applied: boolean; created: number; skipped: number; rows: WorkCalendarImportRow[]; errors: { rowNo: number; message: string }[] }
