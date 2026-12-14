// S1 – Field Intelligence & Cost Intelligence (mirrors Conbase.Application.Construction.FieldIssues / Finance.CostIntelligence)

export type IssueType = 'DELAY' | 'MATERIAL_SHORTAGE' | 'QUALITY' | 'DESIGN_ERROR' | 'CLASH' | 'SAFETY' | 'EQUIPMENT_DAMAGE' | 'EXTRA_QUANTITY' | 'SUBCONTRACTOR' | 'OTHER';
export type IssueSeverity = 'LOW' | 'MEDIUM' | 'HIGH' | 'CRITICAL';

export interface FieldIssueListItem {
  id: number; issueNo: string; issueType: IssueType; title: string; severity: IssueSeverity; status: string; location: string | null; wbsItemId: number | null;
  wbsCode: string | null; assigneeUserId: number | null; assigneeName: string | null; dueDate: string | null; observedAt: string; overdue: boolean; photoCount: number;
  createdByName: string | null; createdAt: string;
}
export interface SitePhotoDto {
  id: number; projectId: number; documentId: number; fieldIssueId: number | null; siteDiaryId: number | null; stage: 'BEFORE' | 'AFTER' | 'GENERAL';
  caption: string | null; takenAt: string | null; latitude: number | null; longitude: number | null; fileName: string; contentType: string; fileSize: number;
  createdByName: string | null; createdAt: string;
}
export interface FieldIssueDetail {
  id: number; projectId: number; projectCode: string; projectName: string; issueNo: string; issueType: IssueType; title: string; description: string;
  location: string | null; wbsItemId: number | null; wbsCode: string | null; wbsName: string | null; severity: IssueSeverity; status: string; observedAt: string;
  assigneeUserId: number | null; assigneeName: string | null; responsiblePartnerId: number | null; responsiblePartnerName: string | null; dueDate: string | null;
  rootCause: string | null; resolution: string | null; resolvedAt: string | null; resolvedBy: number | null; resolvedByName: string | null;
  verifiedAt: string | null; verifiedBy: number | null; verifiedByName: string | null; statusNote: string | null; ncrId: number | null; ncrNo: string | null;
  incidentId: number | null; incidentNo: string | null; siteDiaryId: number | null; latitude: number | null; longitude: number | null; createdBy: number;
  createdByName: string | null; createdAt: string; overdue: boolean; rowVersion: string; photos: SitePhotoDto[];
}
export interface FieldIssueInput {
  issueType: IssueType; title: string; description: string; severity: IssueSeverity; location: string | null; wbsItemId: number | null; observedAt: string | null;
  assigneeUserId: number | null; responsiblePartnerId: number | null; dueDate: string | null; latitude: number | null; longitude: number | null;
  siteDiaryId: number | null; ncrId: number | null; incidentId: number | null; clientRequestId: string | null; rowVersion?: string | null;
}
export interface FieldAlert { code: string; severity: string; message: string; count: number }
export interface CountByKey { key: string; count: number }
export interface FieldSummary {
  projectId: number; asOf: string; open: number; inProgress: number; awaitingVerification: number; overdue: number; openHighOrCritical: number;
  openWithoutPhoto: number; avgResolutionDays: number | null; openNcrs: number; openIncidents: number; diaryMissingDays: string[];
  openByType: CountByKey[]; openBySeverity: CountByKey[]; alerts: FieldAlert[];
}

export interface RevenueContract { id: number; contractNo: string; contractName: string; status: string; originalValue: number; approvedVariationValue: number; currentValue: number }
export interface EarnedValueResult {
  available: boolean; missing: string[]; budgetAtCompletion: number | null; wbsCoveragePct: number | null; earnedValue: number | null; plannedValue: number | null;
  actualCost: number | null; cv: number | null; sv: number | null; cpi: number | null; spi: number | null; eacByCpi: number | null;
}
export interface CostLine {
  costCodeId: number | null; costCode: string; costName: string; budget: number; committed: number; incurred: number; settled: number;
  estimateToComplete: number | null; forecastDate: string | null; estimateAtCompletion: number; variance: number; eacMethod: 'INCURRED_PLUS_ETC' | 'MAX_COMMITTED_INCURRED';
}
export interface ProfitSnapshot {
  id: number; snapshotDate: string; source: 'SCHEDULED' | 'MANUAL'; revenueAtCompletion: number | null; revenueSource: string; budget: number; committed: number;
  incurred: number; settled: number; estimateAtCompletion: number; projectedProfit: number | null; marginPct: number | null; progressPercent: number;
  earnedValue: number | null; plannedValue: number | null; cpi: number | null; spi: number | null; createdAt: string;
}
export interface CostIntelligence {
  projectId: number; projectCode: string; projectName: string; currencyCode: string; asOf: string;
  revenueAtCompletion: number | null; revenueSource: 'CONTRACT' | 'PROJECT' | 'NONE'; revenueContracts: RevenueContract[]; revenueIncurred: number; revenueSettled: number;
  originalBudget: number | null; originalBudgetVersion: number | null; currentBudget: number; currentBudgetVersion: number | null;
  committed: number; incurred: number; settled: number; unallocatedCost: number;
  estimateAtCompletion: number; estimateToComplete: number; eacWarnings: string[];
  projectedProfit: number | null; marginPct: number | null; budgetedMarginPct: number | null; progressPercent: number;
  earnedValue: EarnedValueResult; lines: CostLine[]; trend: ProfitSnapshot[]; openAnomalies: number; highAnomalies: number;
}
export interface CostAnomaly {
  id: number; projectId: number; ruleCode: string; severity: 'LOW' | 'MEDIUM' | 'HIGH'; confidence: number; title: string; explanation: string; suggestion: string;
  actualValue: number | null; expectedValue: number | null; deviationPct: number | null; amountAtRisk: number | null; sourceType: string; sourceId: number | null;
  sourceRef: string | null; evidence: unknown; status: string; firstDetectedAt: string; lastDetectedAt: string; resolutionNote: string | null;
  resolvedByName: string | null; resolvedAt: string | null; rowVersion: string;
}
export interface AnomalyScanResult { projectId: number; scannedAt: string; found: number; new: number; reopened: number; cleared: number; rulesRun: string[] }
