// Mirrors of the phase-4 API records (Conbase.Application.Inventory / Construction / Equipment).

// ---- inventory -----------------------------------------------------------------------------------------------------------
export interface WarehouseListItem {
  id: number; warehouseCode: string; warehouseName: string; warehouseType: string; projectId: number | null; projectCode: string | null; projectName: string | null;
  address: string | null; keeperUserId: number | null; keeperName: string | null; materials: number; stockValue: number; isCounting: boolean; status: string;
}
export interface MinLevelDto { id: number; materialId: number; materialCode: string; materialName: string; uomCode: string; minQuantity: number; reorderQuantity: number; onHand: number }
export interface WarehouseDetail extends WarehouseListItem { rowVersion: string; minLevels: MinLevelDto[] }
export interface WarehouseInput { warehouseCode: string | null; warehouseName: string; warehouseType: string; projectId: number | null; address: string | null; keeperUserId: number | null; rowVersion?: string | null }

/** Approved / sent purchase order still awaiting goods at a warehouse (storekeeper inbox). */
export interface PendingReceiptItem {
  poId: number; poNo: string; projectId: number; projectCode: string; projectName: string; supplierPartnerId: number; supplierName: string;
  orderDate: string; expectedDeliveryDate: string | null; deliveryWarehouseId: number | null; deliveryWarehouseName: string | null; keeperName: string | null;
  status: string; openLines: number; openValue: number; currencyCode: string; isOverdue: boolean; draftReceiptNo: string | null; draftReceiptId: number | null;
  nextDeliveryId?: number | null; nextDeliveryNo?: string | null; nextDeliveryDate?: string | null; nextDeliveryStatus?: string | null;
}
export interface StockDocListItem {
  id: number; docNo: string; docType: string; docDate: string; warehouseId: number; warehouseName: string; counterWarehouseName: string | null; projectId: number | null;
  projectCode: string | null; poNo: string | null; partnerName: string | null; lines: number; totalAmount: number; status: string;
  /** V098: SUM of signed line amounts (adjustment: increase − decrease); totalAmount stays SUM(ABS). */
  netAmount?: number;
}
export interface StockLineDto {
  id: number; lineNo: number; materialId: number; materialCode: string; materialName: string; uomCode: string; quantity: number; unitCost: number; amount: number;
  lotId: number | null; lotNo: string | null; lotExpiryDate: string | null; poLineId: number | null; boqItemId: number | null; boqItemNo: string | null;
  costCodeId: number | null; costCode: string | null; qcStatus: string; note: string | null;
  /** W2-04: the stock-issue request line this issue line delivers. */
  prLineId?: number | null;
  /** V070: the order's unit the line was entered in (quantity above is in the base unit). */
  entryUomCode?: string | null; entryQuantity?: number | null; conversionFactor?: number | null;
  /** V071: serial numbers of the units on the line (serial-managed materials). */
  serialNos?: string[] | null;
  /** W2: findings of the completed incoming inspection – the condition (CONDITIONAL) or the reason (FAILED). */
  qcFindings?: string | null;
}
export interface StockDocDetail {
  id: number; docNo: string; docType: string; docDate: string; warehouseId: number; warehouseCode: string; warehouseName: string; warehouseProjectId: number | null;
  counterWarehouseId: number | null; counterWarehouseName: string | null; transferPairId: number | null; transferPairNo: string | null; projectId: number | null;
  projectCode: string | null; projectName: string | null; poId: number | null; poNo: string | null; partnerId: number | null; partnerName: string | null;
  wbsItemId: number | null; wbsCode: string | null; stockCountId: number | null; countNo: string | null; reason: string | null; postedAt: string | null;
  postedByName: string | null; status: string; rowVersion: string; createdAt: string; createdByName: string | null; totalAmount: number; lines: StockLineDto[];
  /** V098: value of increases / decreases and the net (signed) value; totalAmount = increase + decrease. */
  increaseAmount?: number; decreaseAmount?: number; netAmount?: number;
  /** W2-04: the stock-issue request the issue was made from. */
  purchaseRequestId?: number | null; prNo?: string | null;
}
export interface StockLineInput {
  materialId: number; quantity: number; unitCost: number | null; lotId: number | null; lotNo: string | null; lotExpiryDate: string | null; poLineId: number | null;
  boqItemId: number | null; costCodeId: number | null; note: string | null; serialNos?: string[] | null; prLineId?: number | null;
}
export interface SerialItem {
  id: number; materialId: number; materialCode: string; materialName: string; serialNo: string; status: string; warehouseId: number | null; warehouseCode: string | null;
  projectId: number | null; projectCode: string | null; lastDocumentId: number | null; lastDocNo: string | null; createdAt: string;
}
export interface SerialMove { documentId: number; docNo: string; docType: string; docDate: string; status: string; warehouseCode: string | null; projectCode: string | null }
export interface StockDocInput {
  docType: string; warehouseId: number; counterWarehouseId: number | null; projectId: number | null; poId: number | null; wbsItemId: number | null; docDate: string | null;
  reason: string | null; lines: StockLineInput[]; rowVersion?: string | null; purchaseRequestId?: number | null;
}
export interface StockCountListItem { id: number; countNo: string; warehouseId: number; warehouseName: string; countDate: string; lines: number; diffLines: number; adjustmentId: number | null; adjustmentNo: string | null; status: string }
export interface StockCountLineDto {
  id: number; materialId: number; materialCode: string; materialName: string; uomCode: string; lotId: number | null; lotNo: string | null; systemQuantity: number;
  countedQuantity: number | null; diffQuantity: number; avgUnitCost: number;
}
export interface StockCountDetail {
  id: number; countNo: string; warehouseId: number; warehouseCode: string; warehouseName: string; warehouseProjectId: number | null; countDate: string; note: string | null;
  adjustmentId: number | null; adjustmentNo: string | null; status: string; createdAt: string; lines: StockCountLineDto[];
  /** V098: a count with differences goes through approval (STOCK_COUNT) before the adjustment is posted. */
  createdBy?: number | null; workflowInstanceId?: number | null;
}
export interface BalanceItem {
  warehouseId: number; warehouseCode: string; warehouseName: string; materialId: number; materialCode: string; materialName: string; uomCode: string; lotId: number | null;
  lotNo: string | null; lotExpiryDate: string | null; quantity: number; avgUnitCost: number; totalValue: number; minQuantity: number | null; belowMin: boolean; lastMovementAt: string | null;
  /** V105 / W2-04: held for failed QC (this lot) and reserved for stock-issue requests (the material at the warehouse, all lots). */
  qcHoldQuantity?: number; reservedQuantity?: number;
}
export interface StockCardRow { movementDate: string; documentId: number; docNo: string; docType: string; lotNo: string | null; qtyIn: number; qtyOut: number; unitCost: number; valueIn: number; valueOut: number; balanceQty: number; balanceValue: number }
export interface StockCard {
  warehouseId: number; warehouseName: string; materialId: number; materialCode: string; materialName: string; uomCode: string; from: string; to: string; openingQty: number;
  openingValue: number; inQty: number; outQty: number; closingQty: number; closingValue: number; rows: StockCardRow[];
}
export interface MovementSummaryRow {
  materialId: number; materialCode: string; materialName: string; uomCode: string; openingQty: number; openingValue: number; inQty: number; inValue: number; outQty: number;
  outValue: number; closingQty: number; closingValue: number;
}
export interface ReconciliationMismatch { warehouseId: number; warehouseCode: string; materialId: number; materialCode: string; lotId: number | null; balanceQty: number; ledgerQty: number; balanceValue: number; ledgerValue: number }
export interface StockReconciliation { checked: number; reconciled: boolean; mismatches: ReconciliationMismatch[] }

// ---- construction --------------------------------------------------------------------------------------------------------
export interface WbsItemDto {
  id: number; parentId: number | null; wbsCode: string; wbsName: string; level: number; sortOrder: number; plannedStart: string | null; plannedEnd: string | null;
  actualStart: string | null; actualEnd: string | null; weight: number; progressPercent: number; responsibleUserId: number | null; responsibleName: string | null;
  isMilestone: boolean; isLeaf: boolean; pendingEntries: number; verifiedEntries: number;
  /** V062: free label (Giai đoạn / Hạng mục / Công việc…), ACTIVE | INACTIVE, description. */
  nodeType: string | null; status: string; description: string | null;
  /** V069: false = a group that does not receive cost (allocation and postings refused). */
  isCostBearing?: boolean;
}
/** V069 company WBS settings. */
export interface WbsSettingDto { codePattern: string | null; updatedAt: string | null; updatedByName: string | null; rowVersion: string | null }
export interface ProjectProgress { projectId: number; progressPercent: number; computedPercent: number; reconciled: boolean; leafCount: number; verifiedEntries: number; items: WbsItemDto[] }
export interface WbsInput { parentId: number | null; wbsCode: string; wbsName: string; sortOrder: number | null; plannedStart: string | null; plannedEnd: string | null; weight: number; responsibleUserId: number | null; isMilestone: boolean; nodeType?: string | null; description?: string | null }
export interface ProgressEntryDto {
  id: number; entryDate: string; wbsItemId: number; wbsCode: string; wbsName: string; boqItemId: number | null; boqItemNo: string | null; uomCode: string | null;
  quantity: number; progressPercent: number; siteDiaryId: number | null; reportedBy: number; reportedByName: string; verifiedBy: number | null;
  verifiedByName: string | null; note: string | null; status: string; createdAt: string;
  /** D6-04 (BAD-P28): the subcontract whose quantity this report records (optional). */
  contractId?: number | null; contractNo?: string | null;
}
export interface ProgressInput {
  wbsItemId: number; boqItemId: number | null; entryDate: string | null; quantity: number | null; progressPercent: number; siteDiaryId: number | null; note: string | null;
  contractId?: number | null;
}
/** D6-04: subcontract a progress report of a BOQ item may name (active / completed, with a line on the item). */
export interface ProgressContractOption { id: number; contractNo: string; contractName: string | null; partnerName: string | null; contractQuantity: number; verified: number }
export interface DiaryListItem { id: number; diaryDate: string; weatherMorning: string | null; weatherAfternoon: string | null; manpowerCount: number; workSummary: string | null; status: string; createdByName: string | null; confirmedByName: string | null }
export interface ManpowerInput { partnerId: number | null; tradeName: string; headCount: number }
export interface ManpowerDto { id: number; partnerId: number | null; partnerName: string | null; tradeName: string; headCount: number }
export interface DiaryDetail {
  id: number; projectId: number; projectCode: string; projectName: string; diaryDate: string; weatherMorning: string | null; weatherAfternoon: string | null;
  temperatureC: number | null; manpowerCount: number; equipmentSummary: string | null; workSummary: string | null; issues: string | null; instructions: string | null;
  createdBy: number | null; createdByName: string | null; confirmedBy: number | null; confirmedByName: string | null; confirmedAt: string | null; status: string;
  rowVersion: string; manpower: ManpowerDto[]; progress: ProgressEntryDto[];
  /** W2-08: structured equipment on site (optional; the free text stays) and warnings for equipment without an assignment that day. */
  equipment?: DiaryEquipmentDto[] | null; warnings?: string[] | null;
}
export interface DiaryEquipmentDto {
  id: number; equipmentId: number; equipmentCode: string; equipmentName: string; assignmentId: number | null; assigned: boolean;
  usageHours: number | null; fuelLiters: number | null; note: string | null;
}
export interface DiaryEquipmentInput {
  equipmentId: number; note: string | null; createUsageLog?: boolean; hours?: number | null; fuelLiters?: number | null; operatorName?: string | null;
}
/** Equipment assigned to the project on a day (diary picker). */
export interface SiteEquipmentDto {
  equipmentId: number; equipmentCode: string; equipmentName: string; assignmentId: number; fromDate: string; toDate: string | null; assignmentStatus: string; usageHours: number | null;
}
export interface DiaryInput {
  diaryDate: string; weatherMorning: string | null; weatherAfternoon: string | null; temperatureC: number | null; equipmentSummary: string | null; workSummary: string | null;
  issues: string | null; instructions: string | null; manpower: { partnerId: number | null; tradeName: string; headCount: number }[]; rowVersion?: string | null;
  /** Omitted = keep the diary's equipment list; [] clears it. */
  equipment?: DiaryEquipmentInput[];
}
export interface InspectionDto {
  id: number; inspectionNo: string; inspectionType: string; wbsItemId: number | null; wbsCode: string | null; stockDocumentId: number | null; stockDocNo: string | null;
  inspectionDate: string; inspectorUserId: number; inspectorName: string; findings: string | null; result: string; status: string; openNcrs: number;
}
export interface NcrDto {
  id: number; ncrNo: string; inspectionId: number | null; inspectionNo: string | null; description: string; severity: string; responsiblePartnerId: number | null;
  responsiblePartnerName: string | null; dueDate: string | null; closedAt: string | null; status: string; createdAt: string; overdue: boolean;
  /** BAD-019: the NCR's WBS item (or, for an NCR from before, its inspection's). */
  wbsItemId?: number | null; wbsCode?: string | null;
}
export interface SafetyDto {
  id: number; recordType: string; recordDate: string; description: string; severity: string | null; responsiblePartnerId: number | null; responsiblePartnerName: string | null;
  correctiveAction: string | null; status: string; createdByName: string | null; createdAt: string;
}
export interface IncidentDto {
  id: number; incidentNo: string; incidentAt: string; incidentType: string; severity: string; location: string | null; description: string; injuredCount: number;
  rootCause: string | null; correctiveAction: string | null; reportedBy: number; reportedByName: string; status: string; createdAt: string;
}

// ---- equipment -----------------------------------------------------------------------------------------------------------
export interface EquipmentListItem {
  id: number; equipmentCode: string; equipmentName: string; equipmentType: string; model: string | null; plateNo: string | null; ownershipType: string; ownerName: string | null;
  currentProjectId: number | null; currentProjectCode: string | null; currentProjectName: string | null; condition: string; status: string;
  currentWarehouseId: number | null; currentWarehouseName: string | null; contractNo: string | null;
}
export interface AssignmentDto { id: number; projectId: number; projectCode: string; projectName: string; fromDate: string; toDate: string | null; dailyRate: number; responsibleUserId: number | null; responsibleName: string | null; status: string;
  /** BAD-020: WBS item the assignment's daily rate, maintenance and manual costs (without their own WBS) are posted on. */
  wbsItemId?: number | null; wbsCode?: string | null }
export interface MaintenanceDto { id: number; maintenanceType: string; plannedDate: string | null; performedDate: string | null; vendorPartnerId: number | null; vendorName: string | null; projectId: number | null; projectCode: string | null; cost: number; meterReading: number | null; description: string | null; status: string }
export interface UsageDto { id: number; projectId: number; projectCode: string; usageDate: string; hours: number; fuelLiters: number; operatorName: string | null; note: string | null }
export interface OperatingCostDto {
  id: number; projectId: number; projectCode: string; costDate: string; costType: string; amount: number; description: string | null; reversed: boolean; createdAt: string; createdByName: string | null;
  /** W2-01: cost posted by a completed maintenance; WBS item / cost code it was posted with (null = not allocated). */
  maintenanceId?: number | null; wbsItemId?: number | null; wbsCode?: string | null; costCode?: string | null;
}
export interface EquipmentDetail extends EquipmentListItem {
  serialNo: string | null; ownerPartnerId: number | null; purchaseDate: string | null; purchaseCost: number; usefulLifeMonths: number | null; residualValue: number;
  rowVersion: string; totalHours: number; totalOperatingCost: number; assignments: AssignmentDto[]; maintenance: MaintenanceDto[]; usage: UsageDto[]; costs: OperatingCostDto[];
  currentWarehouseCode: string | null; contractId: number | null; contractName: string | null; contractType: string | null;
  transfers: TransferDto[]; disposal: DisposalDto | null; accumulatedDepreciation: number; bookValue: number;
  /** Depreciation posted by period (V051), newest first. */
  depreciations: EquipmentDepreciationDto[];
  /** W2-01 (D2-5): possible duplicates found while recording an operating cost (recorded anyway). */
  warnings?: string[];
  /** E19: STRAIGHT_LINE, DECLINING (số dư giảm dần có điều chỉnh) or UNITS (theo số giờ máy / sản lượng). */
  depreciationMethod?: string; totalUnits?: number | null;
}
export interface EquipmentDepreciationDto { runId: number; periodCode: string; startDate: string; endDate: string; amount: number; accumulatedAmount: number; projectAmount: number }
export interface TransferDto {
  id: number; transferType: string; fromWarehouseId: number | null; fromWarehouseName: string | null; toWarehouseId: number; toWarehouseName: string;
  fromProjectId: number | null; fromProjectCode: string | null; transferDate: string; note: string | null; createdAt: string; createdByName: string | null;
}
export interface DisposalDto {
  id: number; disposalNo: string; disposalDate: string; method: string; buyerPartnerId: number | null; buyerName: string | null; proceeds: number; disposalCost: number;
  originalCost: number; accumulatedDepreciation: number; bookValue: number; gainLoss: number; reason: string; members: string | null; createdAt: string; createdByName: string | null;
  /** V051: money collected / paid through other vouchers linked to the disposal, suggested accounting entries. */
  collected: number; paid: number; proceedsOutstanding: number; costOutstanding: number; entries: DisposalEntry[];
}
export interface DisposalEntry { step: string; debit: string; credit: string; amount: number }
export interface DisposalPrintDto {
  companyName: string; companyAddress: string | null; companyTaxCode: string | null; equipmentCode: string; equipmentName: string; equipmentType: string;
  model: string | null; serialNo: string | null; plateNo: string | null; purchaseDate: string | null; usefulLifeMonths: number | null; contractNo: string | null; disposal: DisposalDto;
}
export interface DisposeInput {
  reason: string; disposalDate: string | null; method: string; buyerPartnerId: number | null; proceeds: number | null; disposalCost: number | null; members: string | null;
}
export interface AssetCountListItem {
  id: number; countNo: string; countDate: string; warehouseId: number | null; warehouseName: string | null; projectId: number | null; projectCode: string | null;
  status: string; lines: number; checked: number; missing: number; elsewhere: number; conditionChanged: number; unresolved: number;
}
export interface AssetCountLineDto {
  id: number; equipmentId: number; equipmentCode: string; equipmentName: string; equipmentType: string; model: string | null; serialNo: string | null; plateNo: string | null;
  ownershipType: string; originalCost: number; expectedWarehouseId: number | null; expectedWarehouseName: string | null; expectedProjectId: number | null;
  expectedProjectCode: string | null; expectedCondition: string; result: string | null; actualCondition: string | null; note: string | null; checkedAt: string | null;
  checkedByName: string | null; conditionChanged: boolean;
  /** V051: how the difference was handled. */
  resolvedAction: string | null; resolutionNote: string | null; resolvedAt: string | null; resolvedByName: string | null; equipmentStatus: string; hasDifference: boolean;
}
export interface ResolveCountLineInput { action: string; warehouseId: number | null; note: string | null }
export interface AssetCountDetail {
  id: number; countNo: string; countDate: string; warehouseId: number | null; warehouseName: string | null; projectId: number | null; projectCode: string | null;
  projectName: string | null; members: string | null; note: string | null; conclusion: string | null; status: string; completedAt: string | null; completedByName: string | null;
  cancelReason: string | null; createdAt: string; createdByName: string | null; rowVersion: string; companyName: string; lines: AssetCountLineDto[];
  checked: number; found: number; missing: number; elsewhere: number; conditionChanged: number; missingCost: number; unresolved: number;
}
export interface AssetCountInput { countDate: string | null; warehouseId: number | null; projectId: number | null; members: string | null; note: string | null }
export interface AssetCountLineInput { result: string | null; actualCondition: string | null; note: string | null }
export interface EquipmentInput {
  equipmentCode: string | null; equipmentName: string; equipmentType: string; model: string | null; serialNo: string | null; plateNo: string | null; ownershipType: string;
  ownerPartnerId: number | null; purchaseDate: string | null; purchaseCost: number | null; usefulLifeMonths: number | null; residualValue: number | null; rowVersion?: string | null;
  contractId?: number | null; warehouseId?: number | null;
  depreciationMethod?: string | null; totalUnits?: number | null;
}

// ---- receipt discrepancy record (biên bản sai lệch giao nhận) ----------------------------------------------------------------
export interface DiscrepancyListItem {
  id: number; discrepancyNo: string; poId: number; poNo: string; projectId: number; projectCode: string; projectName: string; partnerId: number; partnerName: string;
  warehouseName: string | null; recordDate: string; lines: number; discountAmount: number; status: string; createdAt: string; createdByName: string | null;
}
export interface DiscrepancyLineDto {
  id: number; lineNo: number; poLineId: number; materialId: number; materialCode: string; materialName: string; uomCode: string; issueType: string;
  orderedQuantity: number; deliveredQuantity: number; actualQuantity: number; acceptedQuantity: number; issueQuantity: number; unitPrice: number;
  resolution: string | null; discountAmount: number; note: string | null;
}
export interface DiscrepancyDetail {
  id: number; discrepancyNo: string; poId: number; poNo: string; stockDocumentId: number | null; stockDocNo: string | null; projectId: number; projectCode: string;
  projectName: string; partnerId: number; partnerName: string; warehouseId: number | null; warehouseName: string | null; recordDate: string;
  deliveryNoteNo: string | null; supplierRepName: string | null; note: string | null; status: string; confirmedAt: string | null; confirmedByName: string | null;
  resolvedAt: string | null; resolvedByName: string | null; resolutionNote: string | null; cancelReason: string | null; rowVersion: string; createdAt: string;
  createdBy: number | null; createdByName: string | null; lines: DiscrepancyLineDto[];
}
export interface DiscrepancyPoLine {
  poLineId: number; lineNo: number; materialId: number; materialCode: string; materialName: string; uomCode: string; quantity: number; receivedQuantity: number;
  returnedQuantity: number; unitPrice: number;
}
export interface DiscrepancyPoInfo {
  poId: number; poNo: string; projectId: number; projectName: string; partnerId: number; partnerName: string; status: string; deliveryWarehouseId: number | null;
  lines: DiscrepancyPoLine[];
}
export interface DiscrepancyLineInput { poLineId: number; issueType: string; deliveredQuantity: number; actualQuantity: number; acceptedQuantity: number; note?: string | null }
export interface DiscrepancyInput {
  poId: number; stockDocumentId?: number | null; warehouseId?: number | null; recordDate?: string | null; deliveryNoteNo?: string | null; supplierRepName?: string | null;
  note?: string | null; lines: DiscrepancyLineInput[]; rowVersion?: string;
}
export interface DiscrepancyResolveInput { lines: { lineId: number; resolution: string; discountAmount: number | null }[]; note?: string | null }

/** Periodic depreciation (V051). */
export interface DepreciationShareDto { projectId: number; projectCode: string; projectName: string | null; days: number; amount: number }
export interface DepreciationLineDto {
  equipmentId: number; equipmentCode: string; equipmentName: string; purchaseCost: number; residualValue: number; usefulLifeMonths: number;
  openingAccumulated: number; amount: number; accumulatedAmount: number; projects: DepreciationShareDto[]; bookValue: number; projectAmount: number;
}
export interface DepreciationPreview {
  fiscalPeriodId: number; periodCode: string; startDate: string; endDate: string; postToProjects: boolean; lines: DepreciationLineDto[];
  totalAmount: number; projectAmount: number; assetCount: number;
}
export interface DepreciationRunListItem {
  id: number; fiscalPeriodId: number; periodCode: string; startDate: string; endDate: string; postToProjects: boolean; assetCount: number; totalAmount: number;
  projectAmount: number; status: string; note: string | null; cancelReason: string | null; cancelledAt: string | null; cancelledByName: string | null;
  createdAt: string; createdByName: string | null;
}
export interface DepreciationRunDetail { run: DepreciationRunListItem; lines: DepreciationLineDto[]; canCancel: boolean }
export interface DepreciationRunInput { fiscalPeriodId: number; postToProjects: boolean; note: string | null }

// ---- WBS Builder (V062) ----
export interface WbsNode {
  id: number; parentId: number | null; wbsCode: string; wbsName: string; nodeType: string | null; description: string | null; level: number; sortOrder: number;
  plannedStart: string | null; plannedEnd: string | null; weight: number; progressPercent: number; status: string; isMilestone: boolean;
}
export interface WbsMoveItem { id: number; parentId: number | null; sortOrder: number }
export interface WbsCopyInput { sourceProjectId: number | null; templateId: number | null; codePrefix: string | null; targetParentId: number | null }
export interface WbsFromBoqInput { boqId: number; codePrefix: string | null; targetParentId: number | null }
export interface WbsBuildResult { created: number; progress: ProjectProgress }
export interface WbsImportError { row: number; message: string }
export interface WbsImportResult { applied: boolean; created: number; updated: number; unchanged: number; errors: WbsImportError[]; progress: ProjectProgress | null }
export interface WbsTemplateDto { id: number; templateCode: string; templateName: string; description: string | null; itemCount: number; createdAt: string; createdByName: string | null }
export interface WbsTemplateItemDto { id: number; parentItemId: number | null; wbsCode: string; wbsName: string; nodeType: string | null; description: string | null; level: number; sortOrder: number; weight: number; isMilestone: boolean }
export interface WbsTemplateDetail { template: WbsTemplateDto; items: WbsTemplateItemDto[] }
export interface WbsBaselineDto {
  id: number; baselineNo: number; baselineName: string; note: string | null; itemCount: number; progressPercent: number; createdAt: string; createdByName: string | null;
  /** D6-03: DRAFT → PENDING (workflow WBS_BASELINE) → APPROVED; one current approved baseline per project. Baselines older than V123 are APPROVED. */
  status: string; isCurrent: boolean; workflowInstanceId: number | null; submittedAt: string | null; approvedAt: string | null;
}
export interface WbsCompareLine { wbsItemId: number; wbsCode: string; wbsName: string; change: 'ADDED' | 'REMOVED' | 'CHANGED' | 'SAME'; fields: string[]; baseline: WbsNode | null; current: WbsNode | null }
export interface WbsCompareResult { baseline: WbsBaselineDto; added: number; removed: number; changed: number; lines: WbsCompareLine[] }
