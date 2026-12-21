// Phase 3 contracts (purchasing, ledger, contracts, subcontract packages). Mirror of the C# DTOs (camelCase JSON).
import type { PagedResult } from './api';
export interface LinkedDocument { id: number; no: string; title: string; status: string; amount: number | null }

export interface PrListItem {
  id: number; prNo: string; projectId: number; projectCode: string; projectName: string; requestDate: string; requiredDate: string | null;
  requestedByName: string; estimatedAmount: number; lines: number; status: string;
  /** W2-04: PURCHASE (đề nghị mua) / STOCK_ISSUE (đề nghị cấp vật tư từ kho). */
  requestType?: string;
}
export interface PrLineDto {
  id: number; lineNo: number; materialId: number; materialCode: string; materialName: string; description: string | null; uomId: number; uomCode: string;
  quantity: number; estimatedUnitPrice: number; estimatedAmount: number; boqItemId: number | null; boqItemNo: string | null; costCodeId: number | null;
  costCode: string | null; requiredDate: string | null; orderedQuantity: number; reservedQuantity: number; remainingQuantity: number;
  /** W2-04 (stock-issue requests): issued from the supply warehouse / still reserved there. */
  issuedQuantity?: number; stockReservedQuantity?: number;
}
/** W2-04: BOQ norm (est.BoqItemResource × item quantity, same base unit) exceeded by issued + requested – a warning only. */
export interface PrNormWarning {
  lineNo: number; materialCode: string; materialName: string; uomCode: string; boqItemNo: string; normQuantity: number; issuedQuantity: number;
  requestedQuantity: number; totalQuantity: number; excessQuantity: number;
}
export interface PrDetail {
  id: number; prNo: string; projectId: number; projectCode: string; projectName: string; requestDate: string; requiredDate: string | null; requestedBy: number;
  requestedByName: string; purpose: string | null; estimatedAmount: number; workflowInstanceId: number | null; status: string; rowVersion: string; createdAt: string;
  lines: PrLineDto[]; rfqs: LinkedDocument[]; purchaseOrders: LinkedDocument[];
  /** W2-04 */
  requestType?: string; supplyWarehouseId?: number | null; supplyWarehouseCode?: string | null; supplyWarehouseName?: string | null;
  wbsItemId?: number | null; wbsCode?: string | null; stockIssues?: LinkedDocument[]; normWarnings?: PrNormWarning[];
}
export interface PrLineInput { materialId: number; description: string | null; quantity: number; estimatedUnitPrice: number | null; boqItemId: number | null; costCodeId: number | null; requiredDate: string | null }
export interface PrInput {
  projectId: number; requestDate: string | null; requiredDate: string | null; purpose: string | null; lines: PrLineInput[]; rowVersion?: string | null;
  requestType?: string | null; supplyWarehouseId?: number | null; wbsItemId?: number | null;
}

export interface PoListItem {
  id: number; poNo: string; projectId: number; projectCode: string; projectName: string; supplierPartnerId: number; supplierName: string; orderDate: string;
  expectedDeliveryDate: string | null; subtotalAmount: number; totalAmount: number; currencyCode: string; status: string; rfqNo: string | null;
}
export interface PoLineDto {
  id: number; lineNo: number; materialId: number; materialCode: string; materialName: string; description: string | null; uomId: number; uomCode: string;
  quantity: number; unitPrice: number; vatRate: number; amount: number; prLineId: number | null; prNo: string | null; awardLineId: number | null;
  boqItemId: number | null; boqItemNo: string | null; costCodeId: number | null; costCode: string | null; receivedQuantity: number;
  /** V070: base units in one order unit when the line is ordered in another unit of the material (null = base unit). */
  baseFactor?: number | null; baseUomCode?: string | null;
}
export interface DeliveryLineDto {
  id: number; poLineId: number; poLineNo: number; materialId: number; materialCode: string; materialName: string; uomCode: string; orderedQuantity: number;
  receivedQuantity: number; plannedQuantity: number; note: string | null;
  /** V119 (BAD-021): quantity the site confirmed as delivered straight to site (no goods receipt). */
  directQuantity?: number | null;
}
/** A scheduled delivery (shipment) of a purchase order. originalDate = the date first promised (on-time rate). */
export interface DeliveryDto {
  id: number; poId: number; poNo: string; deliveryNo: string; expectedDate: string | null; originalDate: string | null; actualDate: string | null; carrier: string | null;
  vehicleNo: string | null; note: string | null; status: string; delayReason: string | null; cancelReason: string | null; dispatchedAt: string | null;
  dispatchedByName: string | null; stockDocumentId: number | null; stockDocNo: string | null; draftReceiptId: number | null; draftReceiptNo: string | null;
  isOverdue: boolean; rowVersion: string; createdAt: string; createdByName: string | null; lines: DeliveryLineDto[];
  /** V119 (BAD-021): confirmed by the site as delivered straight to site – cost incurred at the order price when confirmed. */
  directToSite?: boolean; confirmedAt?: string | null; confirmedByName?: string | null;
}
/** V119 (BAD-021): the site confirms goods delivered straight to site (an open delivery of the order, or a new one for the confirmation). */
export interface DirectDeliveryInput {
  deliveryId?: number | null; date?: string | null; note?: string | null; lines?: { poLineId: number; quantity: number }[];
}
export interface DeliveryInput {
  expectedDate?: string | null; carrier: string | null; vehicleNo: string | null; note: string | null; lines: { poLineId: number; plannedQuantity: number; note: string | null }[];
  rowVersion?: string | null;
}
/** V098: discount / shipping / other cost carried from the awarded quotation (amount excl. VAT; grossAmount as quoted, VAT included). */
export interface AdjustmentLineDto { id: number; lineNo: number; adjustmentType: string; description: string; vatRate: number; grossAmount: number; amount: number }
export interface PoDetail {
  id: number; poNo: string; projectId: number; projectCode: string; projectName: string; supplierPartnerId: number; supplierName: string; supplierTaxCode: string | null;
  rfqAwardId: number | null; rfqId: number | null; rfqNo: string | null; orderDate: string; expectedDeliveryDate: string | null; currencyCode: string;
  paymentTerms: string | null; subtotalAmount: number; vatAmount: number; totalAmount: number; workflowInstanceId: number | null; status: string; rowVersion: string;
  createdAt: string; createdBy: number | null; createdByName: string | null; ledgerCommitted: number; lines: PoLineDto[];
  contractId: number | null; contractNo: string | null; deliveryWarehouseId: number | null; deliveryWarehouseName: string | null;
  adjustments?: AdjustmentLineDto[];
}
export interface PoLineInput { materialId: number; description: string | null; quantity: number; unitPrice: number; vatRate: number; prLineId: number | null; awardLineId: number | null; boqItemId: number | null; costCodeId: number | null; uomId?: number | null }
export interface PoInput {
  projectId: number; supplierPartnerId: number; rfqAwardId: number | null; orderDate: string | null; expectedDeliveryDate: string | null; currencyCode: string;
  paymentTerms: string | null; lines: PoLineInput[]; rowVersion?: string | null; contractId?: number | null; deliveryWarehouseId?: number | null;
}

/** Framework (price-list) supply contract usable by a purchase order. */
export interface FrameworkPriceOption { materialId: number; materialCode: string; materialName: string; uomCode: string; unitPrice: number; vatRate: number; maxQuantity: number | null; orderedQuantity: number }
export interface FrameworkContractOption {
  id: number; contractNo: string; contractName: string; partnerId: number; partnerName: string; projectCode: string; effectiveDate: string | null; expiryDate: string | null;
  currencyCode: string; frameworkCeiling: number | null; ordered: number; items: FrameworkPriceOption[];
}

// purchase plan
export interface PurchasePlanListItem {
  id: number; planNo: string; title: string | null; projectId: number; projectCode: string; projectName: string; periodFrom: string; periodTo: string;
  lines: number; buyers: number; doneLines: number; status: string; createdAt: string; createdByName: string | null;
}
export interface PurchasePlanLineDto {
  id: number; lineNo: number; prLineId: number | null; prId: number | null; prNo: string | null; materialId: number; materialCode: string; materialName: string;
  categoryName: string | null; uomCode: string; quantity: number; plannedDate: string | null; buyerUserId: number | null; buyerName: string | null; method: string | null;
  contractId: number | null; contractNo: string | null; note: string | null; reservedQuantity: number; orderedQuantity: number; hasRfq: boolean; progress: string;
}
export interface PurchasePlanDetail {
  id: number; planNo: string; title: string | null; projectId: number; projectCode: string; projectName: string; periodFrom: string; periodTo: string; note: string | null;
  status: string; issuedAt: string | null; issuedByName: string | null; rowVersion: string; createdAt: string; createdBy: number | null; createdByName: string | null;
  lines: PurchasePlanLineDto[];
}
export interface PurchasePlanCandidate {
  prLineId: number; prId: number; prNo: string; materialId: number; materialCode: string; materialName: string; categoryId: number | null; categoryName: string | null;
  uomCode: string; remainingQuantity: number; requiredDate: string | null; suggestedBuyerUserId: number | null; suggestedBuyerName: string | null;
}
export interface PurchasePlanLineInput { prLineId: number; buyerUserId: number | null; method: string | null; contractId: number | null; plannedDate: string | null; note: string | null }
export interface PurchasePlanInput { projectId: number; title: string | null; periodFrom: string | null; periodTo: string | null; note: string | null; lines: PurchasePlanLineInput[]; rowVersion?: string | null }
export interface PlanLineAssignInput { buyerUserId: number | null; method: string | null; contractId: number | null; plannedDate: string | null; note: string | null }
export interface MyPurchaseTask {
  planLineId: number; planId: number; planNo: string; projectId: number; projectCode: string; projectName: string; prId: number | null; prNo: string | null;
  materialId: number; materialCode: string; materialName: string; uomCode: string; quantity: number; reservedQuantity: number; orderedQuantity: number;
  plannedDate: string | null; method: string | null; contractId: number | null; contractNo: string | null; note: string | null; hasRfq: boolean; progress: string; isOverdue: boolean;
}
export interface BuyerRuleDto { id: number; categoryId: number; categoryCode: string; categoryName: string; buyerUserId: number; buyerName: string }

export interface LedgerSourceTotal { category: string; stage: string; sourceType: string; amount: number; entries: number }
export interface ProjectCostSummary {
  projectId: number; currencyCode: string; budgetAmount: number; contractValue: number; committedCost: number; incurredCost: number; settledCost: number;
  committedRevenue: number; budgetRemaining: number; poCommittedLedger: number; poCommittedDocuments: number; contractCommittedLedger: number;
  contractCommittedDocuments: number; poReconciled: boolean; contractReconciled: boolean; stockIncurredLedger: number; stockIncurredDocuments: number;
  equipmentIncurredLedger: number; equipmentIncurredDocuments: number; stockReconciled: boolean; equipmentReconciled: boolean; bySource: LedgerSourceTotal[];
}
export interface LedgerEntryDto {
  id: number; entryDate: string; category: string; stage: string; sourceType: string; sourceId: number; sourceNo: string | null; costCodeId: number | null;
  costCode: string | null; partnerId: number | null; partnerName: string | null; amount: number; reversalOfId: number | null; description: string | null; createdAt: string;
  /** V059 – chứng từ ngoại tệ: số nguyên tệ và tỷ giá dùng để quy đổi sang VND. */
  fxCurrencyCode?: string | null; fxAmount?: number | null; fxRate?: number | null;
}

export interface ContractListItem {
  id: number; contractNo: string; contractName: string; contractType: string; direction: string; projectId: number; projectCode: string; projectName: string;
  partnerId: number; partnerName: string; signedDate: string | null; expiryDate: string | null; originalValue: number; approvedVariationValue: number;
  currentValue: number; currencyCode: string; status: string; isFramework?: boolean;
}
export interface ContractLineDto { id: number; boqItemId: number; itemNo: string; description: string; uomCode: string | null; contractQuantity: number; variationQuantity: number; unitPrice: number; amount: number; acceptedQuantity: number }
export interface PaymentTermDto { id: number; termNo: number; description: string; termType: string; percent: number | null; amount: number | null; dueDays: number | null; plannedDate: string | null }
export interface GuaranteeDto { id: number; guaranteeType: string; issuingBank: string; guaranteeNo: string; amount: number; issueDate: string; expiryDate: string; status: string; isExpired: boolean; daysToExpiry: number }
export interface VariationSummaryDto { id: number; variationNo: string; title: string; variationType: string; proposedAmount: number; approvedAmount: number | null; timeImpactDays: number; status: string; workflowInstanceId: number | null; createdAt: string }
export interface AppendixDto {
  id: number; appendixNo: string; appendixType: string; signedDate: string | null; valueChange: number; newExpiryDate: string | null; description: string | null; status: string;
  effectiveDate?: string | null; newCeiling?: number | null;
}
export interface ContractDetail {
  /** V072: value accepted (approved) on a contract without BOQ lines. */
  lumpSumAccepted?: number;
  id: number; contractNo: string; contractName: string; contractType: string; direction: string; projectId: number; projectCode: string; projectName: string;
  partnerId: number; partnerName: string; partnerTaxCode: string | null; signedDate: string | null; effectiveDate: string | null; expiryDate: string | null;
  currencyCode: string; originalValue: number; approvedVariationValue: number; currentValue: number; vatRate: number; advancePercent: number; retentionPercent: number;
  warrantyMonths: number; pricingType: string; boqId: number | null; boqNo: string | null; workPackageId: number | null; workPackageCode: string | null;
  rfqAwardId: number | null; rfqNo: string | null; tenderPackageId: number | null; tenderPackageCode: string | null; ownerUserId: number | null; ownerName: string | null;
  workflowInstanceId: number | null; note: string | null; status: string; rowVersion: string; createdAt: string; createdBy: number | null; ledgerCommitted: number;
  lines: ContractLineDto[]; paymentTerms: PaymentTermDto[]; guarantees: GuaranteeDto[]; variations: VariationSummaryDto[]; appendices: AppendixDto[];
  isFramework?: boolean; frameworkCeiling?: number | null; frameworkOrdered?: number; priceItems?: ContractPriceItemDto[] | null;
  adjustments?: AdjustmentLineDto[];
}
export interface ContractPriceItemDto {
  id: number; lineNo: number; materialId: number; materialCode: string; materialName: string; uomCode: string; unitPrice: number; vatRate: number;
  maxQuantity: number | null; orderedQuantity: number; note: string | null;
  /** Price in force today comes from this approved price appendix (null = signed price list). */
  appendixNo?: string | null; priceFrom?: string | null;
}
export interface PriceAppendixItemDto {
  id: number; lineNo: number; materialId: number; materialCode: string; materialName: string; uomCode: string; oldUnitPrice: number | null; oldVatRate: number | null;
  unitPrice: number; vatRate: number; maxQuantity: number | null; orderedQuantity: number; note: string | null;
}
export interface PriceAppendixDetail {
  id: number; contractId: number; contractNo: string; contractName: string; projectId: number; projectCode: string; partnerId: number; partnerName: string;
  currencyCode: string; appendixNo: string; signedDate: string | null; effectiveDate: string | null; newExpiryDate: string | null; newCeiling: number | null;
  contractExpiryDate: string | null; contractCeiling: number | null; description: string | null; status: string; workflowInstanceId: number | null;
  approvedAt: string | null; cancelReason: string | null; rowVersion: string; createdAt: string; createdBy: number | null; createdByName: string | null;
  items: PriceAppendixItemDto[];
}
export interface PriceAppendixInput {
  signedDate: string | null; effectiveDate: string | null; newExpiryDate: string | null; newCeiling: number | null; description: string | null;
  items: { materialId: number; unitPrice: number; vatRate: number; maxQuantity: number | null; note: string | null }[]; rowVersion?: string | null;
}
export interface ContractPriceItemInput { materialId: number; unitPrice: number; vatRate: number; maxQuantity: number | null; note: string | null }
export interface ContractLineInput { boqItemId: number; quantity: number; unitPrice: number }
export interface PaymentTermInput { description: string; termType: string; percent: number | null; amount: number | null; dueDays: number | null; plannedDate: string | null }
export interface ContractInput {
  contractType: string; projectId: number; partnerId: number; contractName: string; contractNo: string | null; signedDate: string | null; effectiveDate: string | null;
  expiryDate: string | null; currencyCode: string; originalValue: number; vatRate: number; advancePercent: number; retentionPercent: number; warrantyMonths: number;
  pricingType: string; boqId: number | null; rfqAwardId: number | null; workPackageId: number | null; tenderPackageId: number | null; ownerUserId: number | null;
  note: string | null; lines: ContractLineInput[] | null; paymentTerms: PaymentTermInput[] | null; rowVersion?: string | null;
  isFramework?: boolean; frameworkCeiling?: number | null; priceItems?: ContractPriceItemInput[] | null;
}
export interface GuaranteeInput { guaranteeType: string; issuingBank: string; guaranteeNo: string; amount: number; issueDate: string; expiryDate: string }

export interface VariationLineDto { id: number; boqItemId: number | null; itemNo: string | null; description: string; uomId: number | null; uomCode: string | null; quantity: number; unitPrice: number; amount: number }
export interface VariationDetail {
  id: number; contractId: number; contractNo: string; contractName: string; direction: string; projectId: number; variationNo: string; title: string; reason: string | null;
  variationType: string; proposedAmount: number; approvedAmount: number | null; timeImpactDays: number; appendixId: number | null; workflowInstanceId: number | null;
  status: string; rowVersion: string; createdAt: string; createdBy: number | null; lines: VariationLineDto[];
}
export interface VariationLineInput { boqItemId: number | null; description: string | null; uomId: number | null; quantity: number; unitPrice: number }
export interface VariationInput { title: string; variationType: string; reason: string | null; timeImpactDays: number; lines: VariationLineInput[]; rowVersion?: string | null }

export interface WorkPackageListItem {
  id: number; packageCode: string; packageName: string; projectId: number; projectCode: string; projectName: string; budgetAmount: number;
  plannedStart: string | null; plannedEnd: string | null; items: number; contractId: number | null; contractNo: string | null; status: string;
}
/** A package line: a work item of the project's approved estimate (boqItemId) or a new item entered on the package (isCustom). */
export interface WorkPackageItemDto {
  id: number; boqItemId: number | null; itemNo: string; description: string; uomId: number | null; uomCode: string | null; quantity: number; boqQuantity: number | null;
  unitPrice: number; amount: number; note: string | null; isCustom: boolean;
}
export interface WorkPackageDetail {
  id: number; packageCode: string; packageName: string; projectId: number; projectCode: string; projectName: string; scopeOfWork: string | null; budgetAmount: number;
  plannedStart: string | null; plannedEnd: string | null; contractId: number | null; contractNo: string | null; contractStatus: string | null; contractValue: number | null;
  status: string; rowVersion: string; createdAt: string; items: WorkPackageItemDto[]; rfqs: LinkedDocument[];
}
export interface WorkPackageInput {
  projectId: number; packageName: string; scopeOfWork: string | null; budgetAmount: number | null; plannedStart: string | null; plannedEnd: string | null;
  items: WorkPackageItemInput[]; rowVersion?: string | null;
}
/** Either boqItemId (estimate item: description, unit and price come from the estimate) or description + uomId + unitPrice (new item). */
export interface WorkPackageItemInput {
  boqItemId: number | null; quantity: number; note: string | null; itemNo?: string | null; description?: string | null; uomId?: number | null; unitPrice?: number | null;
}
export interface PackageableBoqItem {
  id: number; boqId: number; boqNo: string; boqName: string; versionNo: number; parentItemId: number | null; sectionNo: string | null; sectionDescription: string | null;
  itemNo: string; itemType: string; description: string; uomId: number | null; uomCode: string | null; quantity: number; unitPrice: number; packaged: number; remaining: number; sortOrder: number;
}
export interface WorkPackageSources { boqItems: PackageableBoqItem[]; uoms: { id: number; uomCode: string; uomName: string }[] }

/** A delivery of the supplier's own order, as the supplier portal shows it (no buyer-internal fields). */
export interface PortalDeliveryLine { poLineNo: number; materialName: string; uomCode: string; plannedQuantity: number; note: string | null }
export interface PortalDeliveryDto {
  id: number; deliveryNo: string; expectedDate: string | null; originalDate: string | null; actualDate: string | null; carrier: string | null; vehicleNo: string | null;
  note: string | null; status: string; delayReason: string | null; cancelReason: string | null; dispatchedAt: string | null; rowVersion: string; lines: PortalDeliveryLine[];
}
export interface PortalPoListItem { id: number; poNo: string; companyName: string; projectName: string; orderDate: string; expectedDeliveryDate: string | null; totalAmount: number; currencyCode: string; status: string }
export interface PortalPoLine { lineNo: number; materialName: string; description: string | null; uomCode: string; quantity: number; unitPrice: number; vatRate: number; amount: number }
export interface PortalPoDetail {
  id: number; poNo: string; companyName: string; projectName: string; projectAddress: string | null; orderDate: string; expectedDeliveryDate: string | null;
  currencyCode: string; paymentTerms: string | null; subtotalAmount: number; vatAmount: number; totalAmount: number; status: string; lines: PortalPoLine[];
  adjustments?: AdjustmentLineDto[];
}
export interface PortalFileDto { id: number; documentNo: string; title: string; category: string; fileName: string; contentType: string; fileSize: number; createdAt: string; createdByName: string | null }

// ---- supplier advance / payment / settlement requests ------------------------------------------------------------------------
export interface SupplierRequestListItem {
  id: number; requestNo: string; requestType: string; poId: number; poNo: string; projectId: number; projectCode: string; projectName: string; partnerId: number;
  partnerName: string; requestDate: string; grossAmount: number; advanceRecovery: number; netAmount: number; status: string; createdAt: string; createdByName: string | null;
}
export interface SupplierRequestItemDto {
  id: number; payableId: number; payableNo: string; invoiceNo: string | null; dueDate: string; payableAmount: number; payablePaid: number; amount: number; recovery: number;
}
export interface SupplierRequestDetail {
  id: number; requestNo: string; requestType: string; poId: number; poNo: string; poStatus: string; projectId: number; projectCode: string; projectName: string;
  partnerId: number; partnerName: string; contractId: number | null; contractNo: string | null; requestDate: string; dueDate: string | null; description: string | null;
  grossAmount: number; advanceRecovery: number; netAmount: number; orderedValue: number | null; receivedValue: number | null; discountValue: number | null;
  invoicedValue: number | null; advancePaid: number | null; paidValue: number | null; status: string; workflowInstanceId: number | null; payableId: number | null;
  payableNo: string | null; approvedAt: string | null; cancelReason: string | null; rowVersion: string; createdAt: string; createdBy: number | null;
  createdByName: string | null; items: SupplierRequestItemDto[];
  /** W2-03: warnings of a settlement not decided yet. */
  warnings?: string[];
}
export interface OpenInvoicePayable {
  payableId: number; payableNo: string; invoiceNo: string | null; dueDate: string; amount: number; paidAmount: number; scheduledAmount: number; unscheduled: number;
  inRequestNo: string | null;
}
export interface PoPaymentPosition {
  poId: number; poNo: string; poStatus: string; projectId: number; partnerId: number; partnerName: string; contractId: number | null; contractNo: string | null;
  orderedSubtotal: number; orderedTotal: number; receivedSubtotal: number; discountValue: number; invoicedSubtotal: number; invoicedTotal: number;
  advanceRequested: number; advancePaid: number; advanceUnpaid: number; advanceRecovered: number; advanceRecoveryPending: number; invoicePaid: number;
  invoiceOpen: number; settled: boolean; openDiscrepancies: number; liveRequests: number; advanceOutstanding: number; settledSubtotal: number;
  openPayables: OpenInvoicePayable[]; settlementBlockers: string[];
  /** W2-03: goods delivered straight to site (invoices matched beyond the receipts) and what the settlement posts that needs attention. */
  directSubtotal?: number; settlementWarnings?: string[];
  /** V119 (BAD-021): drop-ship confirmed by the site (already costed when confirmed). */
  directConfirmedSubtotal?: number;
}
export interface SupplierRequestInput {
  requestType: string; poId: number; requestDate?: string | null; dueDate?: string | null; description?: string | null; amount?: number | null;
  payableIds?: number[]; advanceRecovery?: number | null; rowVersion?: string;
}

/** Three-way match of a purchase order (values before VAT). difference = invoiced − (received − discount): > 0 over-invoiced, < 0 not invoiced yet. */
export interface PoMatchListItem {
  poId: number; poNo: string; poStatus: string; orderDate: string; projectId: number; projectCode: string; projectName: string; partnerId: number; partnerName: string;
  currencyCode: string; orderedSubtotal: number; receivedSubtotal: number; discountValue: number; invoicedSubtotal: number; settledSubtotal: number; difference: number;
  matchStatus: string; lastReceiptDate: string | null; lastInvoiceDate: string | null; openDiscrepancies: number;
  /** V119 (AQ-04-01): drop-ship confirmed by the site, counted as delivered. */
  directSubtotal?: number;
}
export interface PoMatchSummary { total: number; overInvoiced: number; overInvoicedValue: number; uninvoiced: number; uninvoicedValue: number; waitingGoods: number; matched: number }
export interface PoMatchPage { summary: PoMatchSummary; page: PagedResult<PoMatchListItem> }
export interface PoMatchLine {
  id: number; lineNo: number; materialCode: string; materialName: string; uomCode: string; quantity: number; receivedQuantity: number; returnedQuantity: number; unitPrice: number;
  orderedAmount: number; netQuantity: number; receivedAmount: number; remainingQuantity: number;
  /** Matched by lines of posted invoices (order unit) and over what was received. */
  invoicedQuantity: number; invoicedAmount: number; overInvoicedQuantity: number;
  /** V119 (AQ-04-01): confirmed drop-ship of the line (delivered like a receipt). */
  directQuantity?: number; deliveredQuantity?: number;
}
export interface PoMatchDetail {
  head: PoMatchListItem; lines: PoMatchLine[];
  stockDocuments: { id: number; docNo: string; docType: string; docDate: string; status: string; value: number }[];
  invoices: { id: number; invoiceLabel: string; invoiceDate: string; status: string; subtotalAmount: number; vatAmount: number; totalAmount: number; paidAmount: number;
    lineCount: number; matchedAmount: number; unmatchedAmount: number }[];
  discrepancies: { id: number; discrepancyNo: string; recordDate: string; status: string; discountAmount: number }[];
  unmatchedInvoicedAmount: number;
}

// ---- stock check before buying -----------------------------------------------------------------------------------------------
export interface StockAtWarehouse {
  warehouseId: number; warehouseCode: string; warehouseName: string; warehouseType: string; projectId: number | null; projectCode: string | null; materialId: number; quantity: number;
}
/** All in the material's base unit: site stock of the project, stock elsewhere, still to deliver on the project's orders, on other open requests. */
export interface PrStockCheckItem {
  materialId: number; materialCode: string; materialName: string; uomCode: string; siteStock: number; otherStock: number; onOrder: number; requested: number; covered: number;
  warehouses: StockAtWarehouse[] | null;
}
export interface PrStockCheck { projectId: number; canViewWarehouses: boolean; items: PrStockCheckItem[] }

// ---- guarantee register (/api/guarantees)
/** A contract guarantee (contract* set) or a bid bond of a tender package (tenderPackage* set, contractId null; project only when the package has one). */
export interface GuaranteeListItem {
  id: number; contractId: number | null; contractNo: string | null; contractName: string | null; contractType: string | null; direction: 'REVENUE' | 'COST';
  contractStatus: string | null; projectId: number | null; projectCode: string | null; projectName: string | null; partnerId: number | null; partnerName: string | null;
  guaranteeType: string; issuingBank: string; guaranteeNo: string; amount: number; issueDate: string; expiryDate: string; status: string; daysToExpiry: number;
  extensionCount: number; statusDate: string | null; statusNote: string | null;
  tenderPackageId: number | null; tenderPackageCode: string | null; tenderPackageName: string | null; tenderStatus: string | null;
}
export interface BidBondInput { issuingBank: string; guaranteeNo: string; amount: number | null; issueDate: string | null; expiryDate: string | null }
export interface GuaranteeExtensionDto {
  id: number; amendmentNo: string | null; amendmentDate: string; oldExpiryDate: string; newExpiryDate: string; oldAmount: number; newAmount: number;
  note: string | null; createdAt: string; createdByName: string | null;
}
export interface GuaranteeDetail { guarantee: GuaranteeListItem; extensions: GuaranteeExtensionDto[]; canManage: boolean }
export interface GuaranteeSummary { activeCount: number; issuedAmount: number; receivedAmount: number; expiringCount: number; overdueCount: number }
export interface GuaranteeExtendInput { amendmentNo: string | null; amendmentDate: string | null; newExpiryDate: string | null; newAmount: number | null; note: string | null }
