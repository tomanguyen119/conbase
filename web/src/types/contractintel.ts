// S2 – Contract & Claim Intelligence (mirrors Conbase.Application.Contracts.ContractIntelligenceModels)
export type ClauseStatus = 'AI_EXTRACTED' | 'USER_CONFIRMED' | 'REJECTED';
export type ValueUnit = 'PERCENT' | 'DAYS' | 'MONTHS' | 'AMOUNT';

export interface ContractTerms { advancePercent: number; retentionPercent: number; warrantyMonths: number }
export interface ContractDocumentRef { documentId: number; documentNo: string; title: string; currentVersionNo: number; versionId: number; fileName: string; contentType: string; fileSize: number }
export interface AnalysisDto {
  id: number; documentId: number; documentNo: string | null; versionNo: number; fileName: string; textSource: 'PDF_TEXT' | 'DOCX' | 'TEXT' | 'NONE'; pageCount: number; charCount: number;
  status: 'ANALYZED' | 'TEXT_ONLY' | 'NO_TEXT' | 'FAILED'; model: string | null; tokensIn: number; tokensOut: number; proposedCount: number; keptCount: number; discardedCount: number;
  message: string | null; createdByName: string | null; createdAt: string; finishedAt: string | null;
}
export interface ContractPageDto { analysisId: number; pageNo: number; pageCount: number; content: string }
export interface ClauseDto {
  id: number; contractId: number; analysisId: number | null; pageNo: number | null; clauseRef: string | null; clauseType: string; title: string; quote: string | null;
  summary: string | null; valueNumber: number | null; valueUnit: ValueUnit | null; confidence: number | null; source: 'AI' | 'MANUAL'; status: ClauseStatus;
  checkNote: string | null; reviewNote: string | null; reviewedByName: string | null; reviewedAt: string | null; createdAt: string; rowVersion: string;
}
export interface ClauseConflict { code: 'CLAUSES_DISAGREE' | 'CONTRACT_DATA_MISMATCH'; clauseType: string; message: string; clauseIds: number[] }
export interface ObligationDto {
  id: number; contractId: number; clauseId: number | null; clauseTitle: string | null; title: string; description: string | null; party: 'OURS' | 'COUNTERPARTY';
  dueDate: string | null; responsibleUserId: number | null; responsibleName: string | null; status: 'OPEN' | 'DONE' | 'WAIVED'; statusNote: string | null;
  completedAt: string | null; completedByName: string | null; overdue: boolean; rowVersion: string;
}
export interface ContractMilestoneDto {
  id: number; clauseId: number | null; milestoneName: string; milestoneType: string; plannedDate: string; actualDate: string | null;
  status: 'PLANNED' | 'ACHIEVED' | 'DELAYED' | 'CANCELLED'; note: string | null; overdue: boolean; rowVersion: string;
}
export interface ContractEventDto {
  id: number; contractId: number; eventNo: string; eventType: string; title: string; description: string; eventDate: string; impactDays: number | null; impactAmount: number | null;
  noticeClauseId: number | null; noticeDueDate: string | null; fieldIssueId: number | null; fieldIssueNo: string | null; status: 'RECORDED' | 'NOTIFIED' | 'CLOSED';
  notifiedOn: string | null; notifiedByName: string | null; noticeReference: string | null; statusNote: string | null; createdByName: string | null; createdAt: string; rowVersion: string;
}
export type ClaimStatus = 'DRAFT' | 'PENDING_APPROVAL' | 'APPROVED' | 'SUBMITTED' | 'ACCEPTED' | 'PARTIALLY_ACCEPTED' | 'REJECTED' | 'WITHDRAWN' | 'CANCELLED';
export type ClaimType = 'TIME' | 'COST' | 'TIME_AND_COST';
export interface ContractClaimListItem {
  id: number; claimNo: string; claimType: ClaimType; title: string; claimedAmount: number | null; claimedDays: number | null; status: ClaimStatus; aiDrafted: boolean;
  awardedAmount: number | null; awardedDays: number | null; evidenceCount: number; createdAt: string;
}
export interface ClaimEvidenceDto { id: number; evidenceType: 'CLAUSE' | 'EVENT' | 'DOCUMENT' | 'FIELD_ISSUE'; refId: number; label: string; detail: string | null; refStatus: string | null; note: string | null }
export interface ContractClaimDetail {
  id: number; contractId: number; contractNo: string; projectId: number; currencyCode: string; claimNo: string; claimType: ClaimType; title: string; basis: string;
  claimedAmount: number | null; claimedDays: number | null; status: ClaimStatus; aiDrafted: boolean; workflowInstanceId: number | null; submittedOn: string | null;
  submittedByName: string | null; submissionReference: string | null; awardedAmount: number | null; awardedDays: number | null; decidedOn: string | null;
  decidedByName: string | null; statusNote: string | null; createdByName: string | null; createdAt: string; rowVersion: string; evidence: ClaimEvidenceDto[]; warnings: string[];
}
export interface ContractIntelDto {
  contractId: number; contractNo: string; contractName: string; status: string; direction: string; currencyCode: string; projectId: number; projectCode: string;
  partnerName: string; terms: ContractTerms; noticeDays: number | null; documents: ContractDocumentRef[]; analyses: AnalysisDto[]; clauses: ClauseDto[];
  conflicts: ClauseConflict[]; obligations: ObligationDto[]; milestones: ContractMilestoneDto[]; events: ContractEventDto[]; claims: ContractClaimListItem[]; today: string;
}

export interface ClauseInput { clauseType: string; title: string; clauseRef: string | null; quote: string | null; summary: string | null; valueNumber: number | null; valueUnit: string | null; analysisId: number | null; pageNo: number | null }
export interface ClauseReviewInput { clauseType: string | null; title: string | null; summary: string | null; valueNumber: number | null; valueUnit: string | null; clearValue: boolean; note: string | null; rowVersion: string }
export interface ObligationInput { title: string; description: string | null; party: string; dueDate: string | null; responsibleUserId: number | null; clauseId: number | null; rowVersion?: string | null }
export interface ContractMilestoneInput { milestoneName: string; milestoneType: string; plannedDate: string; clauseId: number | null; note: string | null }
export interface ContractEventInput { eventType: string; title: string; description: string; eventDate: string; impactDays: number | null; impactAmount: number | null; fieldIssueId: number | null }
export interface ClaimEvidenceInput { evidenceType: string; refId: number; note: string | null }
export interface ContractClaimInput { claimType: ClaimType; title: string; basis: string; claimedAmount: number | null; claimedDays: number | null; rowVersion?: string | null; evidence?: ClaimEvidenceInput[] }
