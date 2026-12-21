import type { EstimateDto } from './commercial';

/** Estimate dossiers, the estimate sheet, quantity takeoff and comparison (docs/19, V075) – mirrors Conbase.Application.Estimates. */

export interface EstimateTypeDto {
  fileType: string; boqType: string; isEnabled: boolean; displayName: string; defaultName: string; description: string | null;
  showTakeoff: boolean; allowVariants: boolean; isCustomized: boolean;
}
export interface EstimateTypeInput { isEnabled: boolean; displayName: string | null; description: string | null; showTakeoff: boolean; allowVariants: boolean }

export interface EstimateFileListItem {
  id: number; fileNo: string; fileName: string; fileType: string; projectId: number | null; projectCode: string | null; projectName: string | null;
  tenderPackageId: number | null; packageCode: string | null; packageName: string | null; status: string; variants: number; versions: number;
  currentTotal: number | null; currencyCode: string; createdAt: string; createdByName: string | null;
}

export interface EstimateVersionDto {
  boqId: number; boqNo: string; variantCode: string; variantName: string | null; versionNo: number; status: string; isLocked: boolean;
  totalAmount: number; items: number; revisionNote: string | null; sourceBoqId: number | null; createdAt: string; createdByName: string | null; contentRevision: number;
}

export interface EstimateFileDetail {
  id: number; fileNo: string; fileName: string; fileType: string; boqType: string; projectId: number | null; projectCode: string | null; projectName: string | null;
  tenderPackageId: number | null; packageCode: string | null; packageName: string | null; workItemName: string | null; investorPartnerId: number | null;
  investorPartnerName: string | null; investorName: string | null; location: string | null; fundingSource: string | null; workType: string | null; workGrade: string | null;
  currencyCode: string; preparedBy: string | null; checkedBy: string | null; approverUserId: number | null; approverName: string | null; preparedDate: string | null;
  description: string | null; status: string; rowVersion: string; createdBy: number | null; createdAt: string; versions: EstimateVersionDto[];
}

export interface EstimateFileInput {
  fileName: string; fileType: string; projectId: number | null; tenderPackageId: number | null; currencyCode?: string | null;
  workItemName?: string | null; investorPartnerId?: number | null; investorName?: string | null; location?: string | null; fundingSource?: string | null;
  workType?: string | null; workGrade?: string | null; preparedBy?: string | null; checkedBy?: string | null; approverUserId?: number | null;
  preparedDate?: string | null; description?: string | null; quantityDecimals?: number | null; firstVariantName?: string | null; rowVersion?: string | null;
}

export interface BoqSheetRow {
  id: number; parentItemId: number | null; itemNo: string; itemType: string; workCode: string | null; description: string; specification: string | null;
  uomId: number | null; uomCode: string | null; quantity: number; unitPrice: number; amount: number; quantitySource: 'MANUAL' | 'TAKEOFF' | string;
  materialId: number | null; materialCode: string | null; costCodeId: number | null; costCode: string | null; wbsItemId: number | null; wbsCode: string | null;
  sortOrder: number; note: string | null; takeoffLines: number;
  /** V077: ANALYSIS = the unit price comes from the unit price analysis (changed there only). */
  priceSource: 'MANUAL' | 'ANALYSIS' | string; analysisComponents: number;
}

export interface BoqSheet {
  boqId: number; boqNo: string; boqName: string; boqType: string; versionNo: number; status: string; editable: boolean; contentRevision: number;
  quantityDecimals: number; totalAmount: number; currencyCode: string; total: number; offset: number; rows: BoqSheetRow[];
}

export interface BoqSheetRowInput {
  id: number | null; key: string | null; parentItemId: number | null; parentKey: string | null; itemNo: string; itemType: string; description: string;
  specification: string | null; uomId: number | null; quantity: number; unitPrice: number; materialId: number | null; costCodeId: number | null; sortOrder: number;
  wbsItemId: number | null; workCode: string | null; note: string | null;
}
export interface BoqBatchInput { baseRevision: number; upserts: BoqSheetRowInput[]; deletes: number[] }
export interface BoqBatchResult { contentRevision: number; totalAmount: number; rows: BoqSheetRow[]; deleted: number[]; keys: Record<string, number> }

export interface TakeoffLineDto {
  id: number; sortOrder: number; description: string | null; formula: string | null; d1: number | null; d2: number | null; d3: number | null; count: number | null;
  result: number; isDeduction: boolean; floor: string | null; zone: string | null; subZone: string | null; componentType: string | null; drawingRef: string | null; note: string | null;
}
export interface TakeoffLineInput {
  description: string | null; formula: string | null; d1: number | null; d2: number | null; d3: number | null; count: number | null; isDeduction: boolean;
  floor: string | null; zone: string | null; subZone: string | null; componentType: string | null; drawingRef: string | null; note: string | null;
}
export interface TakeoffDto {
  boqItemId: number; itemNo: string; description: string; uomCode: string | null; quantitySource: string; quantity: number; quantityDecimals: number;
  editable: boolean; lines: TakeoffLineDto[];
}
export interface TakeoffSaveResult { takeoff: TakeoffDto; row: BoqSheetRow; contentRevision: number; totalAmount: number }

export interface BoqCompareRow {
  status: 'SAME' | 'CHANGED' | 'ADDED' | 'REMOVED'; itemType: string; itemNo: string; workCode: string | null; description: string; uomCode: string | null;
  quantityA: number | null; quantityB: number | null; unitPriceA: number | null; unitPriceB: number | null; amountA: number | null; amountB: number | null;
  deltaQuantity: number; deltaAmount: number; itemIdA: number | null; itemIdB: number | null;
  /** V080: what differs on a matched line, norms / price sources / takeoff line counts of both sides, differing analysis components. */
  changes?: string[] | null; normA?: string | null; normB?: string | null; priceSourceA?: string | null; priceSourceB?: string | null;
  takeoffA?: number | null; takeoffB?: number | null; resources?: BoqCompareResourceDiff[] | null;
}
export interface BoqCompareResourceDiff {
  status: 'ADDED' | 'REMOVED' | 'CHANGED'; componentType: string; resourceCode: string; resourceName: string; uomText: string;
  consumptionA: number | null; consumptionB: number | null; unitPriceA: number | null; unitPriceB: number | null;
}
export interface BoqCompareSection { itemNo: string; description: string; amountA: number; amountB: number; delta: number }
export interface BoqCompareElements {
  materialA: number; materialB: number; laborA: number; laborB: number; equipmentA: number; equipmentB: number; notAnalysedA: number; notAnalysedB: number;
}
export interface BoqCompareSide { id: number; boqNo: string; boqName: string; variantCode: string | null; versionNo: number; status: string; totalAmount: number; currencyCode: string }
export interface BoqCompareResult {
  a: BoqCompareSide; b: BoqCompareSide; added: number; removed: number; changed: number; same: number; deltaTotal: number; rows: BoqCompareRow[];
  sections?: BoqCompareSection[] | null; elements?: BoqCompareElements | null; changeCounts?: Record<string, number> | null;
}

// ------------------------------------------------------------------ V080 review of dossier versions, QS review (docs/19 §5.9)
export interface EstimateReviewDto {
  boqId: number; status: string; isLocked: boolean; inDossier: boolean; createdBy: number | null; reviewInstanceId: number | null; submittedBy: number | null;
  submittedByName: string | null; submittedAt: string | null; approvedBy: number | null; approvedByName: string | null; approvedAt: string | null;
  approvedTotal: number | null; currentTotal: number; integrity: 'NONE' | 'MATCH' | 'MISMATCH'; approvedFingerprint: string | null;
  currentFingerprint: string | null; canSubmit: boolean;
}
export interface QsNormSuggestion { normId: number; normCode: string; workName: string; uomText: string; setCode: string; setName: string; setStatus: string; score: number; match: string }
export interface QsFinding {
  code: string; severity: 'INFO' | 'WARNING'; itemId: number | null; itemNo: string | null; message: string; basis: string; confidence: number;
  suggestions?: QsNormSuggestion[] | null;
}
export interface QsReview {
  boqId: number; boqNo: string; versionNo: number; status: string; lines: number; analysedLines: number; findings: number; warnings: number;
  items: QsFinding[]; notes: string[];
}

// ------------------------------------------------------------------ V077 unit price analysis, price books of a BOQ, repricing (docs/19 §5.6)
export interface AnalysisComponentDto {
  id: number; resourceId: number; componentType: string; resourceCode: string; resourceName: string; uomText: string; normConsumption: number | null;
  consumption: number; unitPrice: number; amount: number; priceMode: 'PRICESET' | 'MANUAL' | string; priceSetId: number | null; priceSetCode: string | null;
  manualReason: string | null; adjustReason: string | null; sortOrder: number;
  /** D4-01: material wastage rate (%) applied on top of the consumption; null = none. */
  wastagePct?: number | null;
}
export interface AnalysisDto {
  boqId: number; boqItemId: number; itemNo: string; itemType: string; description: string; uomCode: string | null; quantity: number; priceSource: string;
  normId: number | null; normCode: string | null; normSetCode: string | null; coefMaterial: number; coefLabor: number; coefEquipment: number;
  materialCost: number | null; laborCost: number | null; equipmentCost: number | null; unitPrice: number; amount: number; editable: boolean; contentRevision: number;
  components: AnalysisComponentDto[];
}
export interface AnalysisComponentInput {
  resourceId: number; componentType: string; consumption: number; priceMode: string; unitPrice: number | null; normConsumption: number | null;
  manualReason: string | null; adjustReason: string | null;
  /** D4-01 (materials): null = the norm's rate, 0 = none; another rate than the norm's needs an adjust reason. */
  wastagePct?: number | null;
}
export interface AnalysisSaveInput {
  baseRevision: number; normId: number | null; coefMaterial: number; coefLabor: number; coefEquipment: number; components: AnalysisComponentInput[];
}
export interface AnalysisSaveResult { analysis: AnalysisDto; row: BoqSheetRow; contentRevision: number; totalAmount: number }
export interface AnalysisDraftComponent {
  resourceId: number; componentType: string; resourceCode: string; resourceName: string; uomText: string; normConsumption: number | null; consumption: number;
  priceMode: string; unitPrice: number | null; priceSetId: number | null; priceSetCode: string | null; priceMissing: boolean;
  wastagePct?: number | null;
}
export interface UnitCostDto { material: number; labor: number; equipment: number; unitPrice: number }
export interface AnalysisDraft {
  normId: number; normCode: string; normSetCode: string; workName: string; normUom: string; itemUom: string | null; uomDiffers: boolean;
  components: AnalysisDraftComponent[]; cost: UnitCostDto; missingPrices: number;
  /** Consumption per line unit = consumption per norm unit × uomFactor (0.01 for a norm per 100m3 on a line in m3); components are already converted. */
  uomFactor: number;
}
export interface BoqPriceSourceDto {
  priceSetId: number; setCode: string; setName: string; sourceType: string; status: string; priority: number; periodFrom: string | null; periodTo: string | null;
  currencyCode: string; prices: number; projectId: number | null;
}
export interface RepriceRow {
  boqItemId: number; itemNo: string; description: string; quantity: number; oldUnitPrice: number; newUnitPrice: number; oldAmount: number; newAmount: number;
  components: number; changed: number; missing: number;
}
export interface RepricePreview { baseRevision: number; items: number; changedItems: number; missingPrices: number; oldTotal: number; newTotal: number; rows: RepriceRow[] }
export interface RepriceResult { items: number; components: number; missingPrices: number; contentRevision: number; totalAmount: number }

// ------------------------------------------------------------------ V077 cost summary templates and estimate calculation (docs/19 §5.7)
export interface CalcTemplateLineDto {
  id: number; sortOrder: number; lineCode: string; lineName: string; formula: string; ratePct: number | null; roundDecimals: number | null; isVisible: boolean; note: string | null;
}
export interface CalcTemplateListItem {
  id: number; templateCode: string; templateName: string; versionNo: number; fileType: string | null; legalDocNo: string | null; status: string; isCompat: boolean;
  lines: number; usedBy: number; createdAt: string;
}
export interface CalcTemplateDto {
  id: number; templateCode: string; templateName: string; versionNo: number; previousVersionId: number | null; fileType: string | null; legalDocumentId: number | null;
  legalDocNo: string | null; defaultRoundDecimals: number | null; description: string | null; status: string; isCompat: boolean; usedBy: number; editable: boolean;
  hasNewerVersion: boolean; rowVersion: string; createdAt: string; lines: CalcTemplateLineDto[];
  /** D4-01: inputs the enterprise declares beyond T, VL, NC, M, K (thiết bị, QLDA, tư vấn, khác, chỉ số giá…). */
  variables?: CalcVariableDto[] | null;
}
/** AMOUNT số tiền · INDEX chỉ số giá (luôn bắt buộc) · PERCENT tỷ lệ % · NUMBER số. */
export type CalcVariableKind = 'AMOUNT' | 'INDEX' | 'PERCENT' | 'NUMBER';
export interface CalcVariableDto { id: number; sortOrder: number; variableCode: string; variableName: string; valueKind: CalcVariableKind; isRequired: boolean; note: string | null }
export interface CalcVariableInput { variableCode: string; variableName: string; valueKind: string; isRequired: boolean; note: string | null }
export interface CalcTemplateLineInput {
  lineCode: string; lineName: string; formula: string; ratePct: number | null; roundDecimals: number | null; isVisible: boolean; note: string | null;
}
export interface CalcTemplateInput {
  templateCode: string; templateName: string; fileType: string | null; legalDocumentId: number | null; defaultRoundDecimals: number | null; description: string | null;
  lines: CalcTemplateLineInput[] | null; fromSkeleton: boolean; rowVersion: string | null; variables?: CalcVariableInput[] | null;
}
export interface CalcLineResult { sortOrder: number; lineCode: string; lineName: string; formula: string; ratePct: number | null; amount: number; isVisible: boolean }
export interface CalcTemplateTestInput {
  t: number; vl: number; nc: number; m: number; rates: Record<string, number> | null; lines: CalcTemplateLineInput[] | null; defaultRoundDecimals: number | null;
  values?: Record<string, number> | null; variables?: CalcVariableInput[] | null;
}
export interface CalcTestResult { ok: boolean; error: string | null; errorLine: string | null; lines: CalcLineResult[]; total: number | null; problems: string[] }
export interface CalcLineView {
  lineCode: string; lineName: string; formula: string; ratePct: number | null; amount: number; isVisible: boolean; before: number | null; delta: number | null;
}
export interface EstimateCalcInput {
  boqId: number; estimateType: string; overheadPct: number; profitPct: number; vatPct: number; calcTemplateId: number | null; rates: Record<string, number> | null;
  /** D4-01: values of the template's declared inputs (variable code → value). */
  values?: Record<string, number> | null;
}
export interface EstimateCalcPreview {
  boqId: number; calcTemplateId: number | null; templateName: string; isCompat: boolean; inputs: Record<string, number>; lines: CalcLineView[]; total: number;
  previousEstimateId: number | null; previousEstimateNo: string | null; previousTotal: number | null; previousIsStale: boolean;
}
export interface EstimateCostSummary {
  estimateId: number; estimateNo: string; calcTemplateId: number | null; templateName: string; isCompat: boolean; isLegacy: boolean; inputs: Record<string, number>;
  lines: CalcLineResult[]; total: number;
}
export interface EstimateCompareLine { lineCode: string; lineName: string; amountA: number | null; amountB: number | null; rateA: number | null; rateB: number | null; delta: number }
export interface EstimateCompareResult { a: EstimateDto; b: EstimateDto; lines: EstimateCompareLine[]; deltaTotal: number }

// ------------------------------------------------------------------ V078: estimate snapshot, reports, resource summary, exports
export interface EstimateReportHead {
  id: number; estimateNo: string; estimateType: string; versionNo: number; status: string; boqId: number; boqNo: string; boqName: string;
  projectId: number | null; projectCode: string | null; projectName: string | null; packageCode: string | null; currencyCode: string;
  directCost: number; totalAmount: number; createdAt: string; createdByName: string | null; approvedAt: string | null; snapshotHash: string | null;
  templateName: string | null; templateVersion: number | null; isStale: boolean;
}
export interface EstimateDetailRow {
  boqItemId: number; itemNo: string; description: string; uomText: string | null; quantity: number; material: number; labor: number; equipment: number;
  other: number; unitPrice: number; amount: number; priceSource: string;
}
export interface EstimateDetailSection { sectionItemId: number | null; sectionNo: string | null; sectionName: string | null; rows: EstimateDetailRow[]; amount: number }
export interface EstimateReport {
  head: EstimateReportHead; hasSnapshot: boolean; snapshotVerified: boolean; costLines: CalcLineResult[]; costTotal: number;
  sections: EstimateDetailSection[]; elements: { costElement: string; amount: number }[]; directTotal: number;
}
export type ResourceType = 'MATERIAL' | 'LABOR' | 'EQUIPMENT' | 'FUEL' | 'SUPPLY' | 'OTHER';
export interface ResourceSummaryRow {
  resourceType: ResourceType; resourceCode: string; resourceName: string; uomText: string; quantity: number; unitPrice: number | null; amount: number;
  mixedPrices: boolean; lines: number; materialCode: string | null; baseQuantity: number | null; baseUomCode: string | null; convertNote: string | null; derived: boolean;
  /** D4-01: of the quantity, the part from the material wastage rate (null = none). */
  wastageQuantity?: number | null;
}
export interface ResourceSummaryGroup { sectionItemId: number | null; sectionNo: string | null; sectionName: string | null; rows: ResourceSummaryRow[]; amount: number }
export interface ResourceReconciliation { componentType: string; resourceAmount: number; analysisAmount: number; difference: number }
export interface ResourceSummary {
  estimateId: number; estimateNo: string; hasSnapshot: boolean; type: ResourceType | null; groupBy: 'all' | 'section'; convertToBase: boolean;
  types: { resourceType: ResourceType; resources: number; amount: number }[]; groups: ResourceSummaryGroup[]; reconciliation: ResourceReconciliation[];
  manualLinesAmount: number;
}
export type EstimateReportCode = 'FULL' | 'SUMMARY' | 'DETAIL' | 'RESOURCES';
export interface EstimateExportDto {
  id: number; format: 'XLSX' | 'PDF'; reportCode: EstimateReportCode; fileName: string; fileSha256: string; snapshotHash: string; byteSize: number;
  estimateStatus: string; createdAt: string; createdByName: string | null;
}

/** V079 – internal estimate made from a contract estimate: margin line by line and against the target cost. */
export interface ContractSourceDto {
  boqId: number; boqNo: string; versionNo: number; status: string; fileNo: string | null; fileName: string | null; variantCode: string | null; totalAmount: number;
  items: number; createdAt: string;
}
export interface MarginRow {
  kind: 'MATCHED' | 'ADDED' | 'MISSING'; itemId: number | null; contractItemId: number | null; itemNo: string; description: string; uomText: string | null;
  quantity: number | null; unitPrice: number | null; amount: number; contractQuantity: number | null; contractUnitPrice: number | null; contractAmount: number;
  margin: number; marginPct: number | null; quantityDiffers: boolean;
}
export interface MarginSection { sectionNo: string | null; sectionName: string | null; rows: MarginRow[]; contractAmount: number; amount: number; margin: number; marginPct: number | null }
export interface ContractMargin {
  boqId: number; boqNo: string; versionNo: number; status: string; contractBoqId: number; contractBoqNo: string | null; contractVersionNo: number | null;
  contractStatus: string | null; currencyCode: string; contractAmount: number; amount: number; margin: number; marginPct: number | null; targetCost: number | null;
  targetGap: number | null; marginAtTarget: number | null; marginPctAtTarget: number | null; matched: number; added: number; missing: number;
  sections: MarginSection[]; notes: string[];
}
