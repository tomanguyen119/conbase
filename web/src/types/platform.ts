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
  /** V093 (shared workflow-engine design): LINE_MANAGER level 1..5. */
  managerLevel: number | null;
  /** V093: QUORUM – how many approvers must approve. */
  quorumCount: number | null;
  /** V093: whitelisted conditions (AND); the step is skipped when one is false. */
  conditions: StepCondition[];
  conditionText: string | null;
  allowReturn: boolean;
  requireCommentOnReject: boolean;
  /** V094: the approval node of the diagram this step belongs to (null = linear definition). */
  nodeId?: string | null;
}
export type StepInput = Omit<StepDto, 'id' | 'approverRoleName' | 'approverUserName' | 'conditionText' | 'nodeId'>;

/** V094 – approval workflow drawn as a diagram (shared workflow-engine design §2.1 "Graph"). */
export type GraphNodeType = 'start' | 'approval' | 'condition' | 'notify' | 'approved' | 'rejected' | 'parallel' | 'join';
export interface GraphBranch { id: string; label: string; conditions: StepCondition[]; conditionText?: string | null }
/** email / push (V095): also queue an e-mail and a Web Push message to the recipients. */
export interface GraphNotify { toRequester: boolean; roleId: number | null; userId: number | null; message: string | null; email?: boolean; push?: boolean }
export interface GraphNode {
  id: string; type: GraphNodeType; x: number; y: number; name: string | null;
  step?: StepInput | null; branches?: GraphBranch[] | null; notify?: GraphNotify | null;
}
/** sourceHandle: condition nodes – the branch id or "else"; parallel nodes – the branch id; other nodes – null. */
export interface GraphEdge { source: string; sourceHandle: string | null; target: string }
export interface WorkflowGraph { nodes: GraphNode[]; edges: GraphEdge[] }
/** One node a submission passes; branch = the branch label taken at a condition node. */
export interface RouteStep { nodeId: string; type: GraphNodeType; name: string | null; branch: string | null }
/** Operators: eq, ne, gt, ge, lt, le, in. */
export interface StepCondition { field: string; operator: string; values: string[] }
export interface ConditionOption { value: string; label: string }
/** type: number | project | department | enum */
export interface ConditionField { field: string; label: string; type: string; options: ConditionOption[] | null }

export interface SimulationRequest {
  documentType: string; amount?: number | null; projectId?: number | null; branchId?: number | null; requesterUserId?: number | null; documentId?: number | null;
  values?: Record<string, string | null>; definitionId?: number | null; draft?: DefinitionInput | null;
}
export interface SimulatedApprover { userId: number; fullName: string; onBehalfOfUserId: number | null; onBehalfOfName: string | null }
/** status: ACTIVE | SKIPPED_AMOUNT | SKIPPED_CONDITION | MAY_AUTO_APPROVE | NO_APPROVER | QUORUM_UNREACHABLE */
export interface SimulatedStep {
  stepNo: number; stepName: string; status: string; reason: string | null; approverType: string; approvalMode: string; requiredApprovals: number;
  slaHours: number | null; conditionText: string | null; approvers: SimulatedApprover[];
}
export interface SimulationResult {
  definitionId: number | null; workflowCode: string; workflowName: string; versionNo: number | null; isDraft: boolean; requesterUserId: number; requesterName: string;
  amount: number | null; projectId: number | null; subject: Record<string, string | null>; canSubmit: boolean; warnings: string[]; steps: SimulatedStep[];
  /** V094 diagram: the nodes passed and APPROVED | REJECTED | NO_BRANCH. */
  route?: RouteStep[] | null; outcome?: string | null;
}
export interface SimulationDocument { documentId: number; documentNo: string | null; title: string | null; amount: number | null; status: string; submittedAt: string }
export interface DefinitionDto {
  id: number; workflowCode: string; workflowName: string; documentType: string; companyId: number | null; branchId: number | null; projectId: number | null;
  minAmount: number | null; maxAmount: number | null; priority: number; versionNo: number; isActive: boolean; steps: StepDto[];
  /** V094: the diagram (null = linear definition). */
  graph?: WorkflowGraph | null;
  /** Project "code – name" or branch name of the scope. */
  scopeLabel?: string | null;
}
export interface DefinitionInput {
  workflowCode: string; workflowName: string; documentType: string; companyId: number | null; branchId: number | null; projectId: number | null;
  minAmount: number | null; maxAmount: number | null; priority: number; isActive: boolean; steps: StepInput[];
  graph?: WorkflowGraph | null;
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
