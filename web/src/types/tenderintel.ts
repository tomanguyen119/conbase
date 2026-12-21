/** S4 – Tender Intelligence (mirrors Conbase.Application.Tenders DTOs). */
export interface TenderDocumentRef { documentId: number; documentNo: string; title: string; currentVersionNo: number; versionId: number; fileName: string; contentType: string | null; fileSize: number }
export interface TenderAnalysisDto {
  id: number; documentId: number; versionNo: number; fileName: string; textSource: string; pageCount: number; charCount: number; status: 'ANALYZED' | 'TEXT_ONLY' | 'NO_TEXT' | 'FAILED';
  model: string | null; proposedCount: number; keptCount: number; discardedCount: number; message: string | null; createdAt: string; createdByName: string | null;
}
export type Compliance = 'UNASSESSED' | 'MET' | 'PARTIAL' | 'NOT_MET' | 'NOT_APPLICABLE';
export interface RequirementDto {
  id: number; tenderPackageId: number; analysisId: number | null; pageNo: number | null; fileName: string | null; category: string; title: string; quote: string | null;
  summary: string | null; value: number | null; unit: string | null; confidence: number | null; isMandatory: boolean; source: 'AI' | 'USER';
  status: 'AI_EXTRACTED' | 'USER_CONFIRMED' | 'REJECTED'; checkNote: string | null; reviewNote: string | null; reviewedByName: string | null; reviewedAt: string | null;
  compliance: Compliance; complianceNote: string | null; responsibleUserId: number | null; responsibleName: string | null; dueDate: string | null; createdAt: string; rowVersion: string;
}
export interface ChecklistGap { code: string; severity: 'CRITICAL' | 'WARNING' | 'INFO'; message: string; category: string | null }
export interface TenderIntelDto {
  tenderPackageId: number; packageCode: string; packageName: string; status: string; submissionDeadline: string | null; documents: TenderDocumentRef[];
  analyses: TenderAnalysisDto[]; requirements: RequirementDto[]; gaps: ChecklistGap[]; categories: Record<string, string>; confirmed: number; met: number; notMet: number; asOf: string;
}
export interface TenderPageDto { analysisId: number; pageNo: number; pageCount: number; content: string }
export interface RequirementInput { category: string; title: string; quote: string | null; summary: string | null; value: number | null; unit: string | null; isMandatory: boolean }
export interface RequirementReviewInput { category: string | null; title: string | null; value: number | null; unit: string | null; isMandatory: boolean | null; note: string | null; rowVersion: string }
export interface ComplianceInput { compliance: Compliance; note: string | null; responsibleUserId: number | null; dueDate: string | null; rowVersion: string }

export interface BidCriterionDto { id: number | null; code: string; name: string; guidance: string | null; weight: number; isKnockout: boolean; sortOrder: number; isActive: boolean }
export interface BidCriteriaDto { configured: boolean; criteria: BidCriterionDto[]; minAssessedPct: number; bidThreshold: number; conditionalThreshold: number }
export type Recommendation = 'BID' | 'CONDITIONAL_BID' | 'NO_BID' | 'INSUFFICIENT_DATA';
export interface BidScoreDto { id: number; criterionId: number; code: string; name: string; weight: number; isKnockout: boolean; sortOrder: number; score: number | null; suggestedScore: number | null; facts: string | null; note: string | null }
export interface BidEvaluationDto {
  id: number; tenderPackageId: number; evaluationNo: number; status: 'DRAFT' | 'PENDING_APPROVAL' | 'DECIDED' | 'SUPERSEDED'; score: number | null; assessedWeightPct: number; recommendation: Recommendation | null;
  reasons: string[]; conditions: string[]; decision: 'BID' | 'NO_BID' | null; decisionNote: string | null; decidedByName: string | null; decidedAt: string | null;
  createdAt: string; createdByName: string | null; rowVersion: string; scores: BidScoreDto[];
  /** V081: the BID_DECISION approval request, once proposed. */
  workflowInstanceId: number | null;
}

export interface PricingFigures {
  costBase: number; companyOverhead: number; contingency: number; insurance: number; totalCost: number; profit: number; priceExclVat: number; vat: number; bidPrice: number;
  marginPct: number | null; breakEvenPriceExclVat: number; discountPct: number; discount: number; listPriceExclVat: number;
}
export interface SensitivityPoint { driver: 'MATERIAL' | 'ALL_DIRECT'; changePct: number; totalCost: number; profit: number; marginPct: number | null }
export interface PricingLineDto { component: string; amount: number; basis: 'ESTIMATE' | 'BOQ' | 'MANUAL'; note: string | null }
export interface PricingScenarioDto {
  id: number; scenarioName: string; scenarioType: string; estimateId: number | null; estimateNo: string | null; companyOverheadPct: number; contingencyPct: number; insurancePct: number;
  profitPct: number; vatPct: number; figures: PricingFigures; lines: PricingLineDto[]; sensitivity: SensitivityPoint[]; vsPackageValuePct: number | null; status: 'ACTIVE' | 'ARCHIVED';
  note: string | null; createdAt: string; createdByName: string | null; rowVersion: string; commercialDiscountPct: number; belowFloor: boolean;
  floorExceptionCovers: boolean;
}
export interface TenderEstimateRef { id: number; estimateNo: string; status: string; directCost: number; totalAmount: number; lines: number }
export interface CompetitorPrice { competitorName: string; bidPrice: number | null; rank: number | null; isWinner: boolean }
export interface TenderPricingDto {
  tenderPackageId: number; estimatedValue: number; plannedBudget: number; approvedBidPrice: number | null; estimates: TenderEstimateRef[]; scenarios: PricingScenarioDto[];
  competitors: CompetitorPrice[]; notes: string[];
}
export interface PricingScenarioInput {
  scenarioName: string; scenarioType: string; estimateId: number | null; lines: { component: string; amount: number; note: string | null }[];
  companyOverheadPct: number; contingencyPct: number; insurancePct: number; profitPct: number; vatPct: number; note: string | null; rowVersion?: string | null;
  commercialDiscountPct: number;
}

/** V079 – internal bid floor (VAT-inclusive): one person proposes, another approves; exceptions allow a lower price with a reason. */
export interface BidFloorDto {
  id: number; kind: 'FLOOR' | 'EXCEPTION'; floorId: number | null; amount: number; basis: string; scenarioId: number | null; scenarioName: string | null;
  status: 'PENDING' | 'APPROVED' | 'REJECTED' | 'SUPERSEDED' | 'CANCELLED'; requestedBy: number; requestedByName: string | null; requestedAt: string;
  decidedBy: number | null; decidedByName: string | null; decidedAt: string | null; decisionNote: string | null; rowVersion: string;
  /** V081: the BID_FLOOR approval request. */
  workflowInstanceId: number | null;
}
export interface BidFloorOverview {
  tenderPackageId: number; current: BidFloorDto | null; pending: BidFloorDto | null; exceptions: BidFloorDto[]; history: BidFloorDto[];
  lowestAllowed: number | null; canRequest: boolean; userId: number;
}
export interface BidFloorInput { amount: number; basis: string; scenarioId: number | null }

export interface BoqIssue { itemId: number; itemNo: string; code: string; severity: 'CRITICAL' | 'WARNING' | 'INFO'; message: string }
export interface PriceHint { itemId: number; itemNo: string; basis: string; low: number | null; median: number | null; high: number | null; samples: number; currentPrice: number; deviationPct: number | null; source: string }
export interface UnitHint { itemId: number; itemNo: string; uomCode: string; reason: string }
export interface BoqAnalysisDto {
  boqId: number; boqNo: string; status: string; editable: boolean; items: number; sections: number; totalAmount: number; issues: BoqIssue[]; unitHints: UnitHint[];
  priceHints: PriceHint[]; byElement: Record<string, number>; notes: string[];
}
export interface UomRef { id: number; code: string; name: string }
export interface BoqImportRow { rowNo: number; itemNo: string; itemType: string; description: string; unitText: string | null; uomId: number | null; uomCode: string | null; quantity: number | null; unitPrice: number | null; issues: string[]; suggestedUomCode: string | null; warnings?: string[] | null }
export interface BoqImportPreviewDto {
  boqId: number; documentId: number; fileName: string; sheets: string[]; sheetName: string | null; columns: unknown; rows: BoqImportRow[]; importable: number; withIssues: number; units: UomRef[]; notes: string[];
}
export interface BoqImportResult { boqId: number; imported: number; sections: number; skipped: number; skippedRows: number[]; notes: string[] }
