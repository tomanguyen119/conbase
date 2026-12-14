/** S8 – Client Portal (Cổng thông tin chủ đầu tư). Mirrors Conbase.Application.ClientPortal DTOs. */

export interface ClientProjectItem {
  projectId: number; projectCode: string; projectName: string; location: string | null; status: string; startDate: string | null;
  plannedEndDate: string | null; actualEndDate: string | null; accessRole: string; canViewFinance: boolean; actualPercent: number | null;
  pendingApprovals: number; openThreads: number;
}
export interface ClientMe { userId: number; fullName: string; partnerName: string; projects: ClientProjectItem[] }

export interface Sections { progress: boolean; milestones: boolean; acceptances: boolean; finance: boolean; canComment: boolean; canApprove: boolean; canUpload: boolean }
export interface ProgressSummary { actualPercent: number; plannedPercent: number | null; variance: number | null; delayedItems: number; asOf: string }

export interface WbsProgressDto {
  id: number; parentId: number | null; wbsCode: string; wbsName: string; level: number; plannedStart: string | null; plannedEnd: string | null;
  actualStart: string | null; actualEnd: string | null; actualPercent: number; plannedPercent: number | null; state: string; isMilestone: boolean;
}
export interface ProgressDto { summary: ProgressSummary; items: WbsProgressDto[]; delayed: WbsProgressDto[]; note: string }

export interface MilestoneDto {
  id: number; name: string; type: string; plannedDate: string | null; actualDate: string | null; status: string; wbsName: string | null;
  confirmationStatus: string | null; confirmationNo: string | null; confirmedAt: string | null;
}
export interface AcceptanceDto {
  id: number; acceptanceNo: string; acceptanceDate: string | null; periodFrom: string | null; periodTo: string | null; status: string;
  milestoneName: string | null; contractNo: string | null; amount: number | null;
}
export interface ContractRow {
  id: number; contractNo: string; contractName: string; signedDate: string | null; effectiveDate: string | null; expiryDate: string | null;
  originalValue: number; approvedVariationValue: number; currentValue: number; status: string;
}
export interface PaymentClaimRow {
  id: number; claimNo: string; contractNo: string | null; periodNo: number; claimDate: string; grossAmount: number; advanceRecovery: number;
  retentionAmount: number; deductions: number; vatAmount: number; certifiedAmount: number | null; certifiedDate: string | null; netAmount: number;
  status: string; invoiced: number; received: number;
}
export interface FinanceDto {
  contracts: ContractRow[]; claims: PaymentClaimRow[]; contractValue: number; certifiedTotal: number; invoicedTotal: number; receivedTotal: number; outstandingTotal: number;
}
export interface FinanceSummary { contractValue: number; certifiedTotal: number; receivedTotal: number; outstandingTotal: number; contractStatus: string | null }

export interface PhotoDto { publicationId: number; title: string; caption: string | null; takenAt: string | null; wbsName: string | null; stage: string | null; publishedAt: string }
export interface IssueDto {
  publicationId: number; issueNo: string; title: string; issueType: string; severity: string; status: string; location: string | null; observedAt: string;
  dueDate: string | null; resolvedAt: string | null; note: string | null; publishedAt: string;
}
export interface PublishedVersionDto { versionNo: number; fileName: string; contentType: string; fileSize: number; changeNote: string | null; note: string | null; publishedAt: string }
export interface ClientDocumentDto {
  publicationId: number; documentNo: string; title: string; category: string; origin: string; note: string | null; publishedAt: string;
  publishedByName: string | null; versions: PublishedVersionDto[];
}
export interface BimPublicationDto {
  publicationId: number; title: string; modelName: string; discipline: string | null; versionNo: number; fileName: string; fileSize: number;
  ifcSchema: string | null; elementCount: number; publishedAt: string;
}

export interface ReportListItem {
  id: number; reportNo: string; reportType: string; periodFrom: string; periodTo: string; title: string; status: string; publishedAt: string | null;
  publishedByName: string | null; createdAt: string; createdByName: string | null;
}
export interface ReportSnapshot {
  asOf: string; actualPercent: number; plannedPercent: number | null; topItems: WbsProgressDto[]; delayed: WbsProgressDto[]; milestones: MilestoneDto[];
  acceptancesApproved: number; issuesOpen: number; issuesResolved: number; photoPublicationIds: number[]; approvalsDecided: number;
}
export interface ReportDto { header: ReportListItem; summary: string; nextSteps: string | null; snapshot: ReportSnapshot }

export interface ThreadListItem {
  id: number; projectId: number; kind: string; subject: string; targetType: string; targetId: number | null; targetLabel: string | null; status: string;
  createdSide: string; createdByName: string | null; createdAt: string; lastMessageAt: string; messages: number;
}
export interface MessageDto { id: number; authorSide: string; authorName: string | null; body: string; createdAt: string }
export interface ThreadDto { header: ThreadListItem; messages: MessageDto[] }

export interface ApprovalListItem {
  id: number; projectId: number; approvalNo: string; requestType: string; title: string; status: string; round: number; dueDate: string | null;
  submittedAt: string; submittedByName: string | null; decidedAt: string | null; decidedByName: string | null; milestoneName: string | null; documents: number;
}
export interface ApprovalItemDto { publicationId: number; title: string; documentNo: string | null; versionNo: number | null; fileName: string | null; round: number }
export interface ApprovalHistoryDto { id: number; action: string; round: number; actorSide: string; actorName: string | null; comment: string | null; reauthenticated: boolean; createdAt: string }
export interface ApprovalDto {
  header: ApprovalListItem; description: string | null; decisionComment: string | null; milestoneId: number | null; items: ApprovalItemDto[]; history: ApprovalHistoryDto[];
}

export interface ActivityDto { id: number; side: string; userName: string | null; action: string; targetType: string | null; targetId: number | null; detail: string | null; createdAt: string }

export interface ClientOverview {
  project: ClientProjectItem; investorName: string | null; welcomeNote: string | null; sections: Sections; progress: ProgressSummary | null;
  upcomingMilestones: MilestoneDto[]; acceptancesApproved: number; acceptancesPending: number; latestPhotos: PhotoDto[]; openIssues: IssueDto[];
  pendingApprovals: ApprovalListItem[]; finance: FinanceSummary | null; latestReport: ReportListItem | null; openThreads: number; disclaimer: string;
}

export interface ThreadInput { kind: string; subject: string; body: string; targetType?: string; targetId?: number | null }
export interface DecisionInput { action: 'APPROVE' | 'REJECT' | 'REQUEST_INFO'; comment?: string; password: string }
export interface AskResult { question: string; intent: string; answer: string; facts: string[]; sources: string[]; asOf: string }

// ---------------------------------------------------------------- contractor side
export interface PortalSettingDto {
  isEnabled: boolean; showProgress: boolean; showMilestones: boolean; showAcceptances: boolean; showFinance: boolean; welcomeNote: string | null;
  updatedAt: string | null; updatedByName: string | null;
}
export interface AccessDto {
  id: number; userId: number; userName: string; fullName: string; email: string; accessRole: string; canViewFinance: boolean; validFrom: string | null;
  validTo: string | null; status: string; userStatus: string; lastLoginAt: string | null; grantedAt: string; grantedByName: string | null;
  revokedAt: string | null; revokeReason: string | null;
}
export interface ClientUserDto { id: number; userName: string; fullName: string; email: string; status: string; lastLoginAt: string | null; projects: number }
export interface PortalAdminDto {
  projectId: number; projectCode: string; projectName: string; investorPartnerId: number | null; investorName: string | null; setting: PortalSettingDto;
  accesses: AccessDto[]; organizationUsers: ClientUserDto[]; publications: number; pendingApprovals: number; openThreads: number;
}
export interface SettingInput { isEnabled: boolean; showProgress: boolean; showMilestones: boolean; showAcceptances: boolean; showFinance: boolean; welcomeNote: string | null }
export interface CreateClientUserInput {
  userName: string; fullName: string; email: string; phone?: string | null; accessRole: string; canViewFinance: boolean; validTo?: string | null;
}
export interface ClientUserCreated { userId: number; userName: string; temporaryPassword: string; access: AccessDto }
export interface GrantAccessInput { userId: number; accessRole: string; canViewFinance: boolean; validFrom?: string | null; validTo?: string | null }
export interface UpdateAccessInput { accessRole: string; canViewFinance: boolean; validFrom?: string | null; validTo?: string | null }
export interface PasswordResetResult { userId: number; userName: string; temporaryPassword: string }

export interface PublicationListItem {
  id: number; itemType: string; origin: string; category: string; title: string; note: string | null; status: string; sourceId: number;
  sourceNo: string | null; latestVersionNo: number | null; sourceCurrentVersion: number | null; publishedAt: string; publishedByName: string | null;
  withdrawnAt: string | null; withdrawReason: string | null;
}
export interface PublishInput { itemType: string; sourceId: number; category?: string | null; title?: string | null; note?: string | null }
export interface CandidateDto { sourceId: number; itemType: string; label: string; detail: string | null; date: string | null; currentVersion: number | null }
export interface ReportInput { reportType: string; periodFrom: string; periodTo: string; title: string; summary: string; nextSteps?: string | null }
export interface ApprovalInput {
  requestType: string; title: string; description?: string | null; milestoneId?: number | null; dueDate?: string | null; publicationIds?: number[];
}
