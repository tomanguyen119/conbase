// Phase 7 – organisation, fiscal periods, approval configuration, HrOnline. Mirrors the API DTOs.
import type { BranchDto } from './api';

export type { BranchDto };
export interface CompanyDto {
  id: number; companyCode: string; companyName: string; shortName: string | null; taxCode: string | null; address: string | null;
  phone: string | null; email: string | null; parentCompanyId: number | null; baseCurrencyId: number; status: string;
}
export interface CompanyInput {
  companyCode: string; companyName: string; shortName: string | null; taxCode: string | null; address: string | null;
  phone: string | null; email: string | null; parentCompanyId: number | null; baseCurrencyCode: string;
}
export interface BranchInput { branchCode: string; branchName: string; address: string | null; status: string }
export interface DepartmentDto {
  id: number; companyId: number; departmentCode: string; departmentName: string; parentDepartmentId: number | null;
  branchId: number | null; headUserId: number | null; headUserName: string | null; status: string;
}
export interface DepartmentInput { departmentCode: string; departmentName: string; parentDepartmentId: number | null; branchId: number | null; headUserId: number | null; status: string }

export interface FiscalPeriodDto { id: number; periodCode: string; startDate: string; endDate: string; isClosed: boolean; closedAt: string | null }

export interface StepDto {
  id: number; stepNo: number; stepName: string; approvalMode: string; approverType: string; approverRoleId: number | null; approverRoleName: string | null;
  approverUserId: number | null; approverUserName: string | null; minAmount: number | null; slaHours: number | null; allowDelegate: boolean; escalateToRoleId: number | null;
  /** V081: passed automatically when its approver already approved an earlier step of the same request. */
  skipIfApproved: boolean;
}
export type StepInput = Omit<StepDto, 'id' | 'approverRoleName' | 'approverUserName'>;
export interface DefinitionDto {
  id: number; workflowCode: string; workflowName: string; documentType: string; companyId: number | null; branchId: number | null; projectId: number | null;
  minAmount: number | null; maxAmount: number | null; priority: number; versionNo: number; isActive: boolean; steps: StepDto[];
}
export interface DefinitionInput {
  workflowCode: string; workflowName: string; documentType: string; companyId: number | null; branchId: number | null; projectId: number | null;
  minAmount: number | null; maxAmount: number | null; priority: number; isActive: boolean; steps: StepInput[];
}

export interface UserPick { id: number; fullName: string; userName: string }
export interface DelegationDto {
  id: number; fromUserId: number; fromUserName: string; toUserId: number; toUserName: string; documentType: string | null;
  startDate: string; endDate: string; isActive: boolean; createdAt: string;
}
export interface DelegationInput { fromUserId: number | null; toUserId: number; documentType: string | null; startDate: string; endDate: string }

export interface HrOnlineConfig {
  configured: boolean; baseUrl: string | null; apiKeyHint: string | null; companyId: number | null; companyName: string | null; autoLockLeavers: boolean;
  syncIntervalMinutes: number | null; isActive: boolean; lastSyncAt: string | null; lastSyncStatus: string | null; rowVersion: string | null;
}
export interface HrOnlineConfigInput {
  baseUrl: string; apiKey: string | null; companyId: number; autoLockLeavers: boolean; syncIntervalMinutes: number | null; isActive: boolean; rowVersion: string | null;
}
export interface HrOnlineTestResult { ok: boolean; message: string; departments: number; employees: number }
export interface SyncRun {
  id: number; syncKind: string; triggerType: string; startedAt: string; finishedAt: string | null; status: string;
  statsJson: string | null; message: string | null; triggeredByName: string | null;
}
export interface DirectorySyncStats {
  departmentsCreated: number; departmentsUpdated: number; employeesNew: number; employeesUpdated: number; usersLinked: number;
  usersMoved: number; usersLocked: number; leaversNotLocked: number; leaverPendingTasks: number; errors: string[];
}
export interface LaborPullStats { imported: number; alreadyImported: number; skipped: number; amount: number; errors: string[] }
export interface HrEmployee {
  id: number; employeeRef: string; employeeCode: string | null; fullName: string; email: string | null; departmentRef: string | null;
  departmentName: string | null; jobTitle: string | null; status: string; terminationDate: string | null; userId: number | null;
  userName: string | null; userLocked: boolean; lastSyncedAt: string;
}
