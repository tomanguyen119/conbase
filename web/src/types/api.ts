// Contracts mirror the ASP.NET Core DTOs (camelCase JSON). Keep in sync with src/Conbase.Application.
export interface ApiError { code: string; message: string; details?: Record<string, string[]> | null }
export interface ApiEnvelope<T> { success: boolean; data: T | null; error: ApiError | null; traceId?: string | null }
export interface PagedResult<T> { items: T[]; page: number; pageSize: number; total: number }

export interface ListParams {
  search?: string; status?: string; sort?: string; desc?: boolean; page?: number; pageSize?: number;
  [key: string]: string | number | boolean | undefined | null;
}

export interface TokenResponse { accessToken: string; accessTokenExpiresAt: string; refreshToken: string; refreshTokenExpiresAt: string }
export interface CompanyAccess { id: number; companyCode: string; companyName: string; isDefault: boolean }
export interface Me {
  userId: number; tenantId: number; tenantCode: string; userName: string; fullName: string; email: string; userType: string;
  isTenantAdmin: boolean; mustChangePassword: boolean; companies: CompanyAccess[]; permissions: string[];
  /** The tenant requires a second factor this account has not set up: only the Security Center works until it is. */
  mfaEnrollRequired?: boolean;
}

export interface StatusCount { status: string; count: number; contractValue: number; budgetAmount: number }
export interface AttentionProject { id: number; projectCode: string; projectName: string; plannedEndDate: string | null; progressPercent: number; reason: string }
export interface DashboardSummary {
  projectCount: number; totalContractValue: number; totalBudget: number; activeProjects: number; delayedProjects: number;
  myPendingApprovals: number; myOverdueApprovals: number; myOpenTasks: number; unreadNotifications: number;
  projectsByStatus: StatusCount[]; needsAttention: AttentionProject[]; canViewProjects: boolean;
}

export interface ProjectListItem {
  id: number; projectCode: string; projectName: string; investorPartnerId: number; investorName: string; contractValue: number;
  budgetAmount: number; progressPercent: number; startDate: string | null; plannedEndDate: string | null; projectManagerUserId: number | null;
  projectManagerName: string | null; status: string; isDelayed: boolean;
}
export interface ProjectMember { id: number; userId: number; fullName: string; email: string | null; projectRole: string; fromDate: string | null; toDate: string | null; isActive: boolean }
export interface ProjectLinks { contracts: number; boqs: number; purchaseRequests: number; purchaseOrders: number; workPackages: number; acceptances: number; documents: number; openPayables: number; risks: number; tasks: number }
export interface ProjectDetail {
  id: number; projectCode: string; projectName: string; investorPartnerId: number; investorName: string; mainContractorPartnerId: number | null;
  mainContractorName: string | null; projectTypeId: number | null; projectTypeName: string | null; branchId: number | null; branchName: string | null;
  opportunityId: number | null; location: string | null; contractValue: number; budgetAmount: number; currencyId: number; currencyCode: string;
  startDate: string | null; plannedEndDate: string | null; actualEndDate: string | null; projectManagerUserId: number | null; projectManagerName: string | null;
  progressPercent: number; description: string | null; status: string; rowVersion: string; createdAt: string; members: ProjectMember[]; links: ProjectLinks;
  /** Main revenue contract (with the investor or main contractor); when set, contractValue follows its current value. */
  investorContract: ProjectContractRef | null;
}
export interface ProjectContractRef {
  id: number; contractNo: string; contractName: string; contractType: string; partnerId: number; partnerName: string; currentValue: number;
  signedDate: string | null; status: string;
}
export interface ProjectInput {
  projectCode: string | null; projectName: string; investorPartnerId: number; mainContractorPartnerId: number | null; projectTypeId: number | null;
  branchId: number | null; opportunityId: number | null; location: string | null; contractValue: number; budgetAmount: number; currencyCode: string;
  startDate: string | null; plannedEndDate: string | null; projectManagerUserId: number | null; description: string | null; rowVersion?: string | null;
}

export interface PartnerListItem {
  id: number; partnerCode: string; partnerName: string; shortName: string | null; taxCode: string | null; phone: string | null; email: string | null;
  isCustomer: boolean; isInvestor: boolean; isSupplier: boolean; isSubcontractor: boolean; isCompetitor: boolean; status: string;
}
export interface PartnerContact { id: number; fullName: string; position: string | null; phone: string | null; email: string | null; isPrimary: boolean }
export interface PartnerBankAccount { id: number; bankName: string; bankBranch: string | null; accountNo: string; accountName: string; isDefault: boolean }
export interface PartnerDetail {
  id: number; partnerCode: string; partnerName: string; shortName: string | null; partnerType: string; taxCode: string | null; address: string | null;
  countryId: number | null; phone: string | null; email: string | null; website: string | null; legalRepresentative: string | null;
  isCustomer: boolean; isInvestor: boolean; isSupplier: boolean; isSubcontractor: boolean; isCompetitor: boolean; note: string | null;
  status: string; rowVersion: string; contacts: PartnerContact[]; bankAccounts: PartnerBankAccount[];
}
export type PartnerInput = Omit<PartnerDetail, 'id' | 'partnerCode' | 'contacts' | 'bankAccounts' | 'rowVersion'> & { partnerCode: string | null; rowVersion?: string | null };

export interface TaskListItem {
  taskId: number; instanceId: number; documentType: string; documentId: number; documentNo: string | null; title: string | null; amount: number | null;
  projectId: number | null; projectName: string | null; stepNo: number; stepName: string; submittedByName: string; submittedAt: string; dueAt: string | null;
  isOverdue: boolean; status: string; delegatedFromUserId: number | null;
  /** V093 step options (the approve dialog hides Return / makes the reject reason optional accordingly). */
  allowReturn: boolean; allowDelegate: boolean; requireCommentOnReject: boolean;
}
export interface BulkActItem { taskId: number; ok: boolean; code: string | null; message: string; instanceStatus: string | null }
export interface BulkActResult { succeeded: number; failed: number; items: BulkActItem[] }
export interface HistoryItem { id: number; createdAt: string; action: string; actorUserId: number | null; actorName: string | null; comment: string | null; stepNo: number | null }
export interface TaskDetailItem { id: number; stepNo: number; stepName: string; assigneeUserId: number; assigneeName: string; status: string; dueAt: string | null; actedAt: string | null; comment: string | null;
  /** V095: the step was sent back to a previous step afterwards – kept for the history, no longer counted. */
  isSuperseded?: boolean }
export interface InstanceDetail {
  id: number; documentType: string; documentId: number; documentNo: string | null; title: string | null; amount: number | null; projectId: number | null;
  currentStepNo: number; status: string; submittedBy: number; submittedByName: string; submittedAt: string; completedAt: string | null;
  tasks: TaskDetailItem[]; history: HistoryItem[];
}

export interface DocumentListItem {
  id: number; documentNo: string; title: string; category: string; projectId: number | null; projectName: string | null; partnerId: number | null;
  currentVersionNo: number; confidentiality: string; fileName: string | null; fileSize: number | null; contentType: string | null; updatedAt: string; createdByName: string | null;
}
export interface DocumentVersion { id: number; versionNo: number; fileName: string; contentType: string; fileSize: number; sha256: string; changeNote: string | null; createdAt: string; createdByName: string | null }
export interface DocumentDetail {
  id: number; documentNo: string; title: string; category: string; folderId: number | null; projectId: number | null; projectName: string | null;
  partnerId: number | null; currentVersionNo: number; confidentiality: string; tags: string | null; description: string | null; status: string;
  createdBy: number | null; versions: DocumentVersion[]; links: { entityName: string; entityId: number; purpose: string | null }[];
}

export interface NotificationItem { id: number; category: string; title: string; body: string | null; entityName: string | null; entityId: number | null; isRead: boolean; createdAt: string }
export interface LookupItem { id: number; code: string; name: string; sortOrder: number }
export interface BranchDto { id: number; companyId: number; branchCode: string; branchName: string; address: string | null; status: string }

export interface UserListItem {
  id: number; userName: string; fullName: string; email: string; phone: string | null; userType: string; departmentName: string | null;
  isTenantAdmin: boolean; isLocked: boolean; status: string; lastLoginAt: string | null;
}
export interface RoleDto { id: number; roleCode: string; roleName: string; description: string | null; isSystem: boolean; permissionCount: number; assignmentCount: number }
export interface RoleDetail { id: number; roleCode: string; roleName: string; description: string | null; isSystem: boolean; permissions: string[] }
export interface PermissionDto { id: number; permissionCode: string; moduleCode: string; featureCode: string; actionCode: string; description: string | null }
export interface AuditLogDto { id: number; createdAt: string; userId: number | null; userName: string | null; action: string; entityName: string; entityId: number | null; beforeJson: string | null; afterJson: string | null; ipAddress: string | null }
export interface RoleAssignmentDto {
  id: number; userId: number | null; groupId: number | null; roleId: number; roleCode: string; roleName: string; scopeType: string;
  companyId: number | null; branchId: number | null; departmentId: number | null; projectId: number | null; scopeLabel: string | null; validFrom: string | null; validTo: string | null;
}
export interface UserDetail {
  id: number; userName: string; fullName: string; email: string; phone: string | null; userType: string; partnerId: number | null; departmentId: number | null;
  hrOnlineEmployeeRef: string | null; isTenantAdmin: boolean; isLocked: boolean; mustChangePassword: boolean; status: string; companyIds: number[]; roles: RoleAssignmentDto[];
}
