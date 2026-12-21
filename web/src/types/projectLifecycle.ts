// D6-03 project lifecycle (design 06 §2): change requests, baseline approval, weekly plan, close checks, closeout checklists, handovers.
import type { WbsBaselineDto } from './operations';

export interface CloseCheckSetting { kind: string; title: string; enabled: boolean; locked: boolean }
export interface ProjectLifecycleSettings { scheduleChangeRequired: boolean; closeChecks: CloseCheckSetting[] }
export interface ProjectLifecycleSettingsInput { scheduleChangeRequired: boolean; closeChecks: Record<string, boolean> }

export interface ProjectOpenItemDto { kind: string; id: number; docNo: string; status: string }
export interface ProjectCloseBlocker { kind: string; title: string; count: number; configurable: boolean; items: ProjectOpenItemDto[] }
export interface ProjectCloseCheck { projectId: number; status: string; canClose: boolean; blockers: ProjectCloseBlocker[] }

export interface ChangeRequestItemDto {
  id: number; wbsItemId: number; wbsCode: string; wbsName: string; sortOrder: number; oldStart: string | null; oldEnd: string | null; oldWeight: number;
  newStart: string | null; newEnd: string | null; newWeight: number | null; unit: string | null; oldQuantity: number | null; newQuantity: number | null;
  estimatedCost: number | null; note: string | null;
}
export interface ChangeRequestDto {
  id: number; projectId: number; requestNo: string; title: string; reason: string | null; variationId: number | null; variationNo: string | null;
  variationStatus: string | null; status: string; workflowInstanceId: number | null; submittedAt: string | null; approvedAt: string | null; createdAt: string;
  createdByName: string | null; itemCount: number; estimatedCostTotal: number; rowVersion: string; items: ChangeRequestItemDto[];
}
export interface ChangeRequestItemInput {
  wbsItemId: number; newStart: string | null; newEnd: string | null; newWeight: number | null; unit: string | null; oldQuantity: number | null;
  newQuantity: number | null; estimatedCost: number | null; note: string | null;
}
export interface ChangeRequestInput { title: string; reason: string | null; variationId: number | null; items: ChangeRequestItemInput[]; rowVersion?: string | null }

export interface ScheduleVarianceLine {
  wbsItemId: number; wbsCode: string; wbsName: string; baselineStart: string | null; baselineEnd: string | null; plannedStart: string | null; plannedEnd: string | null;
  actualStart: string | null; actualEnd: string | null; progressPercent: number; startSlipDays: number | null; finishSlipDays: number | null; late: boolean;
}
export interface ScheduleVariance { projectId: number; baseline: WbsBaselineDto | null; today: string; lateCount: number; lines: ScheduleVarianceLine[] }

export interface WeeklyPlanTask {
  id: number; taskNo: string | null; title: string; wbsItemId: number | null; wbsCode: string | null; assigneeUserId: number | null; assigneeName: string | null;
  startDate: string | null; dueDate: string | null; status: string; statusCode: string; statusName: string | null; progressPercent: number; isMilestone: boolean; overdue: boolean;
}
export interface WeeklyPlan { projectId: number; weekStart: string; weekEnd: string; total: number; done: number; overdue: number; tasks: WeeklyPlanTask[] }

export interface CloseoutItemDto {
  id: number; checklistId: number; itemName: string; description: string | null; isRequired: boolean; sortOrder: number; wbsItemId: number | null; wbsCode: string | null;
  documentId: number | null; documentNo: string | null; documentTitle: string | null; status: string; statusNote: string | null; submittedAt: string | null;
  approvedAt: string | null; rowVersion: string;
}
export interface CloseoutChecklistDto {
  id: number; projectId: number | null; sourceChecklistId: number | null; checklistName: string; description: string | null; createdAt: string;
  createdByName: string | null; rowVersion: string; items: CloseoutItemDto[]; requiredCount: number; approvedRequiredCount: number;
}
export interface CloseoutTemplateInput { checklistName: string; description: string | null; items: { itemName: string; description: string | null; isRequired: boolean; sortOrder: number | null }[] }
export interface CloseoutItemInput { itemName: string; description: string | null; isRequired: boolean; sortOrder: number | null; wbsItemId: number | null; rowVersion?: string | null }
export interface CloseoutItemStatusInput { status: string; documentId: number | null; note: string | null; rowVersion: string }

export interface HandoverDto {
  id: number; projectId: number; handoverNo: string; title: string; wbsItemId: number | null; wbsCode: string | null; wbsName: string | null; handoverDate: string;
  receiverName: string; receiverPartnerId: number | null; receiverPartnerName: string | null; warrantyMonths: number | null; warrantyEndDate: string | null;
  milestoneId: number | null; milestoneName: string | null; milestoneStatus: string | null; portalApprovalId: number | null; portalApprovalNo: string | null;
  portalApprovalStatus: string | null; status: string; note: string | null; confirmedAt: string | null; warrantyRemindedOn: string | null; createdAt: string;
  createdByName: string | null; rowVersion: string;
}
export interface WarrantyGuaranteeDto {
  id: number; contractId: number; contractNo: string; direction: string; guaranteeNo: string; issuingBank: string; amount: number; expiryDate: string; status: string;
}
export interface HandoverDetail { handover: HandoverDto; warrantyGuarantees: WarrantyGuaranteeDto[]; warrantyEnded: boolean }
export interface HandoverInput {
  title: string; wbsItemId: number | null; handoverDate: string; receiverName: string; receiverPartnerId: number | null; warrantyMonths: number | null;
  milestoneId: number | null; portalApprovalId: number | null; note: string | null; rowVersion?: string | null;
}
