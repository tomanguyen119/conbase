// D6-04 (BAD-030 §3.1–3.3): mirrors of Conbase.Application.Construction.SiteResources / SitePolicy and Conbase.Application.Work.WorkOrders.
import type { QuantityCapRule } from './finance';

export interface SitePolicyDto { quantityCap: QuantityCapRule; crewLaborCostEnabled: boolean; canManage: boolean }
export interface SitePolicyInput { quantityCap?: QuantityCapRule | null; crewLaborCostEnabled?: boolean | null }

export interface ShiftDto { id: number; shiftCode: string; shiftName: string; startTime: string | null; endTime: string | null; factor: number; isActive: boolean; rowVersion: string }
export interface ShiftInput { shiftCode: string; shiftName: string; startTime: string | null; endTime: string | null; factor: number | null; isActive: boolean; rowVersion?: string | null }

export type CrewType = 'INTERNAL' | 'SUBCONTRACTOR';
export interface CrewListItem {
  id: number; crewCode: string; crewName: string; crewType: CrewType; partnerId: number | null; partnerName: string | null; contractId: number | null;
  contractNo: string | null; leaderName: string | null; dailyRate: number | null; isActive: boolean; memberCount: number;
}
/** hasEmploymentContract: an HrOnline employee – never costed as piece-rate labour. idNumber is masked unless the user manages crews. */
export interface CrewMemberDto {
  id: number; hrEmployeeId: number | null; fullName: string; employeeCode: string | null; idNumber: string | null; tradeName: string | null;
  joinedOn: string | null; leftOn: string | null; isActive: boolean; hasEmploymentContract: boolean; rowVersion: string;
}
export interface CrewDetail {
  id: number; crewCode: string; crewName: string; crewType: CrewType; partnerId: number | null; partnerName: string | null; contractId: number | null; contractNo: string | null;
  leaderName: string | null; leaderPhone: string | null; dailyRate: number | null; costCodeId: number | null; costCode: string | null; isActive: boolean; rowVersion: string;
  members: CrewMemberDto[]; contractRate: number | null; canManage: boolean;
}
export interface CrewInput {
  crewCode: string; crewName: string; crewType: CrewType; partnerId: number | null; contractId: number | null; leaderName: string | null; leaderPhone: string | null;
  dailyRate: number | null; costCodeId: number | null; isActive: boolean; rowVersion?: string | null;
}
export interface CrewMemberInput {
  hrEmployeeId: number | null; fullName: string | null; idNumber: string | null; tradeName: string | null; joinedOn: string | null; leftOn: string | null;
  isActive: boolean; rowVersion?: string | null;
}

export type AttendanceStatus = 'DRAFT' | 'PENDING_APPROVAL' | 'APPROVED' | 'REJECTED' | 'CANCELLED';
export type RateSource = 'CREW' | 'CONTRACT' | 'NONE' | 'DISABLED';
export interface CrewAttendanceListItem {
  id: number; attendanceNo: string; projectId: number; crewId: number; crewCode: string; crewName: string; shiftId: number | null; shiftName: string | null;
  wbsItemId: number | null; wbsCode: string | null; workDate: string; headCount: number; totalManDays: number; status: AttendanceStatus; costAmount: number | null;
}
export interface CrewAttendanceLineDto { id: number; memberId: number; fullName: string; hasEmploymentContract: boolean; manDays: number; note: string | null }
export interface CrewAttendanceDetail {
  id: number; attendanceNo: string; projectId: number; projectCode: string; crewId: number; crewCode: string; crewName: string; shiftId: number | null; shiftName: string | null;
  shiftFactor: number; wbsItemId: number | null; wbsCode: string | null; workDate: string; headCount: number; totalManDays: number; note: string | null; status: AttendanceStatus;
  workflowInstanceId: number | null; approvedAt: string | null; unitRate: number | null; rateSource: RateSource | null; costedManDays: number | null; costAmount: number | null;
  createdBy: number | null; createdByName: string | null; rowVersion: string; lines: CrewAttendanceLineDto[];
}
export interface CrewAttendanceLineInput { memberId: number; manDays: number; note: string | null }
export interface CrewAttendanceInput {
  crewId: number; shiftId: number | null; wbsItemId: number | null; workDate: string | null; note: string | null; lines: CrewAttendanceLineInput[]; rowVersion?: string | null;
}

/** A work order: a project task of type WORK_ORDER. verified / accepted only for a subcontract (progress is reported by contract). */
export interface WorkOrderItem {
  taskId: number; taskNo: string | null; projectId: number; title: string; statusCode: string; statusName: string; category: string; boqItemId: number; itemNo: string | null;
  boqDescription: string | null; uomCode: string | null; assignedQuantity: number; contractId: number | null; contractNo: string | null; partnerName: string | null;
  crewId: number | null; crewName: string | null; assigneeUserId: number | null; assigneeName: string | null; dueDate: string | null; verified: number | null; accepted: number | null;
}
export interface WorkOrderInput {
  projectId: number; boqItemId: number; assignedQuantity: number; contractId: number | null; crewId: number | null; title: string | null; description: string | null;
  assigneeUserId: number | null; startDate: string | null; dueDate: string | null; priority?: string;
}
