// Mirrors of the phase-5 API records (Conbase.Application.Finance). Generated from the C# records – keep in sync.

export interface AcceptanceListItem {
  id: number; acceptanceNo: string; acceptanceType: string; projectId: number; projectCode: string; projectName: string; contractId: number | null; contractNo: string | null; direction: string | null; partnerName: string | null; acceptanceDate: string; periodFrom: string | null; periodTo: string | null; isInternal: boolean; totalAmount: number; status: string; claimId: number | null; claimNo: string | null;
}
export interface AcceptanceLineDto {
  /** boqItemId / itemNo are null on a lump-sum stage (V072: contract without BOQ lines; quantities are values). */
  id: number; boqItemId: number | null; itemNo: string | null; description: string; uomCode: string | null; contractLineId: number | null; contractQuantity: number; previousQuantity: number; currentQuantity: number; cumulativeQuantity: number; unitPrice: number; amount: number; note: string | null;
}
export interface AcceptanceDetail {
  id: number; acceptanceNo: string; acceptanceType: string; projectId: number; projectCode: string; projectName: string; contractId: number | null; contractNo: string | null; contractName: string | null; direction: string | null; partnerId: number | null; partnerName: string | null; wbsItemId: number | null; wbsName: string | null; periodFrom: string | null; periodTo: string | null; acceptanceDate: string; isInternal: boolean; totalAmount: number; workflowInstanceId: number | null; approvedAt: string | null; status: string; rowVersion: string; createdAt: string; createdBy: number | null; createdByName: string | null; claimId: number | null; claimNo: string | null; ledgerIncurred: number; lines: AcceptanceLineDto[];
  /** V098: share of the contract's quotation adjustments (discount/shipping/other) carried by this acceptance; included in totalAmount. */
  adjustmentAmount?: number;
  /** V102: reason for accepting past the verified site quantity; overSiteQuantity: the acceptance goes past it (needs two approvers other than the author). */
  overSiteReason?: string | null; overSiteQuantity?: boolean;
  /** V112 (W2-05): project quality rule and open quality problems on the acceptance's WBS (draft / waiting for approval only). */
  qualityRule?: AcceptanceQualityRule | null; qualityWarnings?: AcceptanceQualityIssue[];
  /** D6-04: company rule captured when the subcontract acceptance was made (null: made before the rule – never checked) and, per BOQ item,
   *  the site quantity verified for this contract against its acceptances. */
  quantityCapRule?: QuantityCapRule | null; contractSite?: ContractSiteLine[];
  /** D6-05 (V127): company setting quality.itpEnforcement and the ITP steps not passed on the acceptance's WBS (draft / waiting for approval only). */
  itpEnforcement?: import('./quality').ItpEnforcement | null; holdPointWarnings?: import('./quality').HoldPointStatus[];
}
export type QuantityCapRule = 'NONE' | 'WARN' | 'BLOCK';
export interface ContractSiteLine { boqItemId: number; itemNo: string; description: string | null; verified: number; accepted: number; pending: number; current: number; exceeds: boolean }
export interface ContractSiteOverviewLine {
  boqItemId: number; itemNo: string; description: string | null; uomCode: string | null; contractLineId: number; contractQuantity: number;
  verified: number; submitted: number; accepted: number; pending: number; available: number;
}
export interface ContractSiteOverview { contractId: number; contractNo: string; quantityCap: QuantityCapRule; lines: ContractSiteOverviewLine[] }
export type AcceptanceOverSiteRule = 'BLOCK' | 'SECOND_APPROVER';
export type AcceptanceQualityRule = 'OFF' | 'WARN' | 'BLOCK';
/** NCR_OPEN: NCR not closed; INSPECTION_FAIL: failed inspection without NCR nor later passed inspection of the same WBS. */
export interface AcceptanceQualityIssue { kind: 'NCR_OPEN' | 'INSPECTION_FAIL'; id: number; refNo: string; wbsCode: string | null; detail: string | null }
export interface AcceptanceSitePolicy { projectId: number; acceptanceOverSiteRule: AcceptanceOverSiteRule; acceptanceQualityRule: AcceptanceQualityRule }
export interface AcceptanceSitePolicyInput { acceptanceOverSiteRule?: AcceptanceOverSiteRule; acceptanceQualityRule?: AcceptanceQualityRule }
/** Line proposed from the verified site quantity (verified − accepted − waiting, capped by what is left on the contract line / BOQ). */
export interface AcceptanceSiteSuggestion {
  boqItemId: number; itemNo: string; description: string; uomCode: string | null; contractLineId: number | null; unitPrice: number; limit: number;
  verified: number; accepted: number; pending: number; suggested: number;
}
export interface ProgressReconciliationRow {
  wbsItemId: number | null; parentId: number | null; wbsCode: string | null; wbsName: string | null; level: number; progressPercent: number; boqValue: number;
  siteValue: number; sitePercent: number; internalAcceptedValue: number; internalAcceptedPercent: number; revenueAcceptedValue: number; revenueAcceptedPercent: number;
  costAcceptedValue: number; costAcceptedPercent: number;
  /** BAD-025: only BOQs other than the revenue contract's (e.g. construction BOQ) are mapped to this WBS – not valued. */
  noContractBoq?: boolean;
}
export interface ProgressReconciliation { projectId: number; rows: ProgressReconciliationRow[] }
export interface ClaimListItem {
  id: number; claimNo: string; contractId: number; contractNo: string; projectId: number; projectCode: string; partnerName: string; direction: string; periodNo: number; claimDate: string; grossAmount: number; advanceRecovery: number; retentionAmount: number; deductions: number; vatAmount: number; netAmount: number; certifiedAmount: number | null; certifiedDate: string | null; status: string;
}
export interface ClaimAcceptanceDto {
  acceptanceId: number; acceptanceNo: string; acceptanceDate: string; amount: number;
}
export interface ClaimDetail {
  id: number; claimNo: string; contractId: number; contractNo: string; contractName: string; projectId: number; projectCode: string; projectName: string; partnerId: number; partnerName: string; direction: string; periodNo: number; claimDate: string; grossAmount: number; advanceRecovery: number; retentionAmount: number; deductions: number; vatAmount: number; netAmount: number; certifiedAmount: number | null; certifiedDate: string | null; workflowInstanceId: number | null; status: string; rowVersion: string; createdAt: string; createdBy: number | null; createdByName: string | null; contractValue: number; advancePercent: number; retentionPercent: number; vatRate: number; payableId: number | null; payableNo: string | null; receivableId: number | null; receivableNo: string | null; debtAmount: number | null; debtSettled: number | null; debtStatus: string | null; acceptances: ClaimAcceptanceDto[];
  /** Document checklist (V045); empty for a claim recorded before the checklist existed. */
  documents: ClaimDocumentDto[]; documentsMissing: number;
}
/** A document of the claim's checklist; autoSource = satisfied from data in Conbase (acceptance minutes, posted invoice). */
export interface ClaimDocumentDto {
  id: number; sortOrder: number; docType: string; title: string; isRequired: boolean; isReceived: boolean; receivedAt: string | null; receivedByName: string | null;
  documentId: number | null; documentNo: string | null; documentTitle: string | null; note: string | null; autoSource: string | null; satisfied: boolean;
}
export interface ReconClaim {
  claimId: number; claimNo: string; periodNo: number; claimDate: string; status: string; grossAmount: number; vatAmount: number; netAmount: number; certifiedAmount: number | null;
  acceptanceNos: string | null; invoiceCount: number; invoiceNos: string | null; invoiceSubtotal: number; invoiceVat: number; debtAmount: number | null; debtSettled: number | null;
}
export interface ReconAcceptance { id: number; acceptanceNo: string; acceptanceDate: string; totalAmount: number; status: string }
export interface ReconInvoice { id: number; invoiceNo: string; invoiceDate: string; subtotalAmount: number; vatAmount: number; claimId: number | null; claimNo: string | null; claimStatus: string | null }
export interface ReconIssue { code: string; severity: 'danger' | 'warning' | 'info'; message: string; claimId: number | null }
/** Contract – acceptance – claim – invoice on one screen (V045). */
export interface ContractReconciliation {
  contractId: number; contractNo: string; contractName: string; direction: string; projectId: number; projectCode: string; partnerName: string; status: string;
  originalValue: number; variationValue: number; vatRate: number; currentValue: number; acceptances: ReconAcceptance[]; claims: ReconClaim[]; invoices: ReconInvoice[]; issues: ReconIssue[];
  acceptedApproved: number; acceptedPending: number; claimed: number; certified: number; invoicedSubtotal: number; invoicedVat: number; settled: number;
}
export interface ClaimPreview {
  grossAmount: number; advanceRecovery: number; advanceOutstanding: number; retentionAmount: number; deductions: number; vatAmount: number; netAmount: number;
}
export interface SettlementDetail {
  id: number; contractId: number; contractNo: string; contractName: string; direction: string; projectId: number; projectCode: string; partnerName: string; settlementDate: string; contractValue: number; variationValue: number; acceptedValue: number; paidValue: number; retentionValue: number; finalValue: number; workflowInstanceId: number | null; status: string; createdAt: string; note: string | null; retentionDebtId: number | null; retentionDebtNo: string | null;
}
export interface PayableListItem {
  id: number; payableNo: string; partnerId: number; partnerName: string; projectId: number | null; projectCode: string | null; contractId: number | null; contractNo: string | null; sourceType: string; sourceNo: string | null; description: string; amount: number; scheduledAmount: number; paidAmount: number; openAmount: number; unscheduled: number; dueDate: string; overdueDays: number; status: string;
}
export interface PayablePaymentDto {
  orderId: number; orderNo: string; voucherNo: string | null; paidDate: string | null; amount: number; bankReference: string | null; bankAccountCode: string; status: string; planNo: string | null;
}
export interface PayableDetail {
  id: number; payableNo: string; partnerId: number; partnerName: string; projectId: number | null; projectCode: string | null; projectName: string | null; contractId: number | null; contractNo: string | null; sourceType: string; apInvoiceId: number | null; invoiceNo: string | null; paymentClaimId: number | null; claimNo: string | null; description: string; amount: number; scheduledAmount: number; paidAmount: number; openAmount: number; dueDate: string; status: string; createdAt: string; payments: PayablePaymentDto[];
}
export interface ReceivableListItem {
  id: number; receivableNo: string; partnerId: number; partnerName: string; projectId: number; projectCode: string; contractId: number | null; contractNo: string | null; sourceType: string; sourceNo: string | null; description: string; amount: number; receivedAmount: number; openAmount: number; dueDate: string; overdueDays: number; status: string;
}
export interface ReceiptDto {
  id: number; txnDate: string; amount: number; bankAccountCode: string; reference: string | null; description: string | null; status: string;
  /** Receipt voucher of the money (null for receipts recorded before vouchers existed). */
  voucherId: number | null; voucherNo: string | null;
}
export interface ReceivableDetail {
  id: number; receivableNo: string; partnerId: number; partnerName: string; projectId: number; projectCode: string; projectName: string; contractId: number | null; contractNo: string | null; sourceType: string; paymentClaimId: number | null; claimNo: string | null; description: string; amount: number; receivedAmount: number; openAmount: number; dueDate: string; status: string; createdAt: string; receipts: ReceiptDto[];
  /** The sales invoice that created the receivable (other sale). */
  arInvoiceId?: number | null; invoiceNo?: string | null;
}
export interface ApInvoiceListItem {
  id: number; invoiceSeries: string | null; invoiceNo: string; invoiceDate: string; partnerId: number; partnerName: string; projectId: number; projectCode: string; poId: number | null; poNo: string | null; subtotalAmount: number; vatAmount: number; totalAmount: number; dueDate: string | null; status: string; payableId: number | null; payableNo: string | null;
  /** V060: subcontractor payment claim the invoice bills (tax document of the claim). */
  paymentClaimId?: number | null; claimNo?: string | null;
}
export interface ApInvoiceDetail {
  id: number; invoiceSeries: string | null; invoiceNo: string; invoiceDate: string; partnerId: number; partnerName: string; projectId: number; projectCode: string; projectName: string; poId: number | null; poNo: string | null; poSubtotal: number | null; subtotalAmount: number; vatAmount: number; totalAmount: number; dueDate: string | null; description: string | null; status: string; rowVersion: string; createdAt: string; payableId: number | null; payableNo: string | null; payablePaid: number | null; payableStatus: string | null; lines: ApInvoiceLineDto[];
  /** V060: attached payment claim (no payable / cost of its own), its contract, and the "outside the contract" confirmation. */
  paymentClaimId?: number | null; claimNo?: string | null; contractId?: number | null; contractNo?: string | null; outsideContract?: boolean;
  /** V104: manual stock receipt billed by an invoice without order (cost when issued), or the "direct cost" confirmation. */
  stockDocumentId?: number | null; stockDocNo?: string | null; directCost?: boolean;
}
/** Part of an invoice line attributed to an order line; quantity in the ORDER line's unit. */
export interface ApInvoiceMatchDto { id: number; poLineId: number; poLineNo: number; materialCode: string; materialName: string; uomCode: string; quantity: number; amount: number }
/** A line as printed on the supplier's invoice (own description and unit; negative = discount). */
export interface ApInvoiceLineDto {
  id: number; lineNo: number; description: string; uomText: string | null; quantity: number | null; unitPrice: number | null; vatRate: number | null; amount: number;
  vatAmount: number; matches: ApInvoiceMatchDto[]; matchedAmount: number;
}
/** Order line offered for matching: ordered, received net of returns, already matched by other live invoices. */
export interface PoLineForInvoice {
  id: number; lineNo: number; materialCode: string; materialName: string; uomCode: string; quantity: number; unitPrice: number; netReceived: number;
  matchedElsewhere: number; matchedAmountElsewhere: number;
}
export interface BankAccountDto {
  id: number; accountCode: string; bankName: string; bankBranch: string | null; accountNo: string; accountName: string; currencyCode: string; openingBalance: number; openingDate: string; minimumBalance: number; balance: number; pendingOut: number; available: number; status: string; rowVersion: string; transactions: number;
  /** BANK or CASH (quỹ tiền mặt). */
  accountType: string;
}
export interface BankTxnDto {
  id: number; txnDate: string; direction: string; amount: number; description: string | null; counterpartyName: string | null; reference: string | null; source: string; paymentVoucherId: number | null; voucherNo: string | null; receivableId: number | null; receivableNo: string | null; status: string; createdAt: string; createdByName: string | null;
  receiptVoucherId: number | null; receiptVoucherNo: string | null;
  /** Set when the transaction pays back money of a receipt voucher. */
  refundVoucherId: number | null; refundVoucherNo: string | null;
  /** Set when the transaction belongs to an other receipt / payment voucher (V042). */
  cashVoucherId: number | null; cashVoucherNo: string | null;
}
export interface PlanListItem {
  id: number; planNo: string; weekYear: number; weekNo: number; weekStart: string; weekEnd: string; totalProposed: number; totalApproved: number; paidAmount: number; lineCount: number; status: string; createdAt: string; createdByName: string | null;
}
export interface PlanLineDto {
  id: number; lineNo: number; payableId: number; payableNo: string; partnerId: number; partnerName: string; projectId: number | null; projectCode: string | null; contractNo: string | null; description: string; openAmountSnapshot: number; proposedAmount: number; approvedAmount: number | null; dueDate: string; priority: string; sourceBankAccountId: number | null; sourceBankCode: string | null; status: string; orderId: number | null; orderNo: string | null; orderStatus: string | null; paidAmount: number;
}
export interface PlanDetail {
  id: number; planNo: string; weekYear: number; weekNo: number; weekStart: string; weekEnd: string; totalProposed: number; totalApproved: number; note: string | null; workflowInstanceId: number | null; approvedAt: string | null; status: string; rowVersion: string; createdAt: string; createdBy: number | null; createdByName: string | null; currencyCode: string; availableCash: number; committedElsewhere: number; lines: PlanLineDto[];
}
export interface PaymentOrderDto {
  id: number; orderNo: string; planId: number; planNo: string; planLineId: number; payableId: number; payableNo: string; partnerId: number; partnerName: string; partnerBankAccount: string | null; bankAccountId: number; bankAccountCode: string; bankName: string; amount: number; bankReference: string | null; sentAt: string | null; confirmedAt: string | null; confirmedByName: string | null; failureReason: string | null; voucherNo: string | null; voucherDate: string | null; projectCode: string | null; description: string; status: string; createdAt: string; createdBy: number | null; createdByName: string | null;
}
export interface BudgetListItem {
  id: number; budgetNo: string; versionNo: number; budgetType: string; totalAmount: number; isCurrent: boolean; status: string; approvedAt: string | null; createdAt: string; createdByName: string | null;
}
/** A month of a budget line's phasing: month "yyyy-MM". */
export interface BudgetPeriod { month: string; amount: number }
export interface BudgetLineDto {
  id: number; costCodeId: number; costCode: string; costName: string; wbsItemId: number | null; wbsName: string | null; description: string | null; amount: number;
  wbsCode: string | null; periods: BudgetPeriod[];
}
export interface BudgetDetail {
  id: number; projectId: number; projectCode: string; projectName: string; budgetNo: string; versionNo: number; budgetType: string; totalAmount: number; isCurrent: boolean; workflowInstanceId: number | null; approvedAt: string | null; status: string; rowVersion: string; createdAt: string; createdBy: number | null; lines: BudgetLineDto[];
  estimateId: number | null; estimateNo: string | null;
  /** W2: version / status of the source estimate; superseded = a newer version of its scope is approved (newest version number). */
  estimateVersionNo?: number | null; estimateStatus?: string | null; estimateSuperseded?: boolean; estimateNewestVersionNo?: number | null;
}
export interface BudgetEstimateOption { id: number; estimateNo: string; estimateType: string; versionNo: number; directCost: number; approvedAt: string | null }
export interface BudgetImportResult { applied: boolean; lines: number; total: number; phasedLines: number; errors: { row: number; message: string }[]; budget: BudgetDetail | null }
export interface CostReportLine {
  costCodeId: number | null; costCode: string; costName: string; budget: number; committed: number; incurred: number; settled: number; estimateToComplete: number | null; forecastDate: string | null; estimateAtCompletion: number; variance: number;
}
export interface CostReport {
  projectId: number; currencyCode: string; budgetId: number | null; budgetNo: string | null; budget: number; committed: number; incurred: number; settled: number; estimateAtCompletion: number; variance: number; revenueCommitted: number; revenueIncurred: number; revenueSettled: number; lines: CostReportLine[];
}
export type ForecastMethod = 'MANUAL' | 'REMAINING_QTY';
export interface ForecastDto {
  id: number; costCodeId: number; costCode: string; costName: string; forecastDate: string; estimateToComplete: number; note: string | null; createdAt: string; createdByName: string | null;
  wbsItemId: number | null; wbsCode: string | null; wbsName: string | null; method: ForecastMethod; remainingQuantity: number | null; unitCost: number | null;
}
export interface ForecastInput {
  costCodeId: number; wbsItemId: number | null; estimateToComplete: number; note: string | null; method: ForecastMethod; remainingQuantity: number | null; unitCost: number | null;
}
export type EacMethod = 'COMMITTED' | 'BUDGET_REMAINING' | 'CPI';
export type BudgetOverrunRule = 'NONE' | 'WARN' | 'BLOCK';
export interface CostControlRow {
  wbsItemId: number | null; wbsCode: string | null; wbsName: string | null; progressPercent: number | null; costCodeId: number | null; costCode: string | null; costName: string | null;
  budget: number; committed: number; incurred: number; settled: number; estimateToComplete: number; estimateAtCompletion: number; variance: number;
  earnedValue: number | null; cpi: number | null; eacBasis: EacMethod | 'FORECAST'; forecastDate: string | null; forecastMethod: ForecastMethod | null; overBudget: boolean;
}
export interface CostControlMonth { month: string; planned: number; incurred: number; cumulativePlanned: number; cumulativeIncurred: number }
export interface CostControl {
  projectId: number; currencyCode: string; budgetId: number | null; budgetNo: string | null; eacMethod: EacMethod; budgetOverrunRule: BudgetOverrunRule;
  budget: number; committed: number; incurred: number; settled: number; estimateToComplete: number; estimateAtCompletion: number; variance: number;
  unphasedBudget: number; overBudgetRows: number; rows: CostControlRow[]; months: CostControlMonth[];
}
export interface CostControlEntry {
  entryId: number; entryDate: string; stage: string; sourceType: string; sourceId: number; sourceNo: string | null; partnerName: string | null; basis: string; amount: number; description: string | null;
}
// ---- V067 cost settlement by WBS / project + delay what-if -------------------------------------------------------------------
export type CostSettlementStatus = 'DRAFT' | 'PENDING_APPROVAL' | 'APPROVED' | 'REOPEN_PENDING' | 'REOPENED' | 'CANCELLED';
export interface CostSettlementHead {
  id: number; projectId: number; wbsItemId: number | null; wbsCode: string | null; wbsName: string | null; settlementNo: string; asOfDate: string;
  status: CostSettlementStatus; note: string | null; budget: number; committed: number; incurred: number; settled: number; estimateAtCompletion: number;
  workflowInstanceId: number | null; submittedAt: string | null; approvedAt: string | null; reopenReason: string | null; reopenRequestedAt: string | null;
  reopenedAt: string | null; createdAt: string; createdByName: string | null; rowVersion: string;
}
export interface CostSettlementLine {
  wbsItemId: number | null; wbsCode: string | null; wbsName: string | null; costCodeId: number | null; costCode: string | null; costName: string | null;
  budget: number; committed: number; incurred: number; settled: number; estimateToComplete: number; estimateAtCompletion: number; variance: number;
}
export interface CostSettlementWarning { code: string; severity: 'WARN' | 'INFO'; message: string }
export interface CostSettlementDetail {
  head: CostSettlementHead; currencyCode: string; live: boolean; lines: CostSettlementLine[]; postedAfterApproval: number; warnings: CostSettlementWarning[];
}
export interface CostSettlementOverview { projectId: number; currencyCode: string; items: CostSettlementHead[]; closedWbsItemIds: number[]; projectClosed: boolean }
export interface CostSettlementInput { wbsItemId: number | null; asOfDate: string; note: string | null }
export interface DelayScenarioLine { costCodeId: number; costCode: string; costName: string; monthlyCost: number; basis: 'RECENT_3M' | 'BUDGET_SPREAD'; extraCost: number }
export interface DelayScenario {
  projectId: number; currencyCode: string; months: number; plannedEndDate: string | null; newEndDate: string | null; budget: number; estimateAtCompletion: number;
  extraCost: number; newEstimateAtCompletion: number; variance: number; newVariance: number; revenueCommitted: number; profit: number | null; newProfit: number | null;
  lines: DelayScenarioLine[]; notes: string[];
}
export interface LaborImportDto {
  id: number; fiscalPeriodId: number; periodCode: string; hrOnlineBatchRef: string; employeeCount: number; amount: number; importedAt: string; importedByName: string | null;
  /** W2-02: ledger entries of the batch (one per line) with their WBS item / cost code – null = not allocated. */
  lines?: LaborImportLineDto[];
}
export interface LaborImportLineDto {
  laborImportId: number; sourceLineId: number; wbsItemId: number | null; wbsCode: string | null; wbsName: string | null; costCodeId: number | null;
  costCode: string | null; costName: string | null; amount: number;
}
export interface LaborImportLineInput { wbsItemId: number | null; costCodeId: number | null; amount: number }
/** W2-02 (D7): site-diary person-days vs labour batches of a fiscal period (read only, no unit rate). */
export interface LaborReconciliationRow {
  fiscalPeriodId: number; periodCode: string; startDate: string; endDate: string; confirmedDiaryDays: number; confirmedPersonDays: number;
  unconfirmedDiaryDays: number; unconfirmedPersonDays: number; laborBatches: number; laborEmployeeCount: number; laborAmount: number;
  coverage: 'BOTH' | 'DIARY_ONLY' | 'LABOR_ONLY' | 'NONE';
}

// ---- inputs ----------------------------------------------------------------------------------------------------------------
export interface AcceptanceLineInput { boqItemId: number | null; quantity: number; note: string | null; description?: string | null }
export interface AcceptanceInput {
  acceptanceType: string; projectId: number; contractId: number | null; wbsItemId: number | null; periodFrom: string | null; periodTo: string | null;
  acceptanceDate: string | null; lines: AcceptanceLineInput[]; rowVersion?: string | null; overSiteReason?: string | null;
}
export interface ClaimInput { contractId: number; claimDate: string | null; acceptanceIds: number[]; advanceRecovery: number | null; deductions: number | null; rowVersion?: string | null }
export interface ApInvoiceInput {
  partnerId: number; projectId: number; poId: number | null; invoiceSeries: string | null; invoiceNo: string; invoiceDate: string; subtotalAmount: number; vatAmount: number;
  dueDate: string | null; description: string | null; rowVersion?: string | null; lines?: ApInvoiceLineInput[] | null;
}
export interface ApInvoiceMatchInput { poLineId: number; quantity: number; amount: number }
export interface ApInvoiceLineInput {
  description: string; uomText: string | null; quantity: number | null; unitPrice: number | null; vatRate: number | null; amount: number; vatAmount: number | null;
  matches?: ApInvoiceMatchInput[] | null;
}
export interface ApInvoiceMatchesInput { lines: { lineId: number; matches: ApInvoiceMatchInput[] }[]; rowVersion: string }
export interface BankAccountInput {
  accountCode: string; bankName: string; bankBranch: string | null; accountNo: string; accountName: string; currencyCode: string; openingBalance: number;
  openingDate: string; minimumBalance: number; rowVersion?: string | null; accountType?: string;
}
export interface BankTxnInput {
  txnDate: string | null; direction: string; amount: number; description: string | null; counterpartyName: string | null; reference: string | null;
  /** Bank statement line recorded by this transaction (date, direction, amount must be the line's). */
  statementLineId?: number | null; cashCountId?: number | null;
}
export interface PlanLineInput { payableId: number; amount: number; priority: string | null; sourceBankAccountId: number | null; description: string | null }
export interface BudgetLineInput { costCodeId: number; wbsItemId: number | null; description: string | null; amount: number; periods: BudgetPeriod[] }

// ---- expense payment requests (fin.ExpenseRequest) ----------------------------------------------------------------------------------
export interface ExpenseRequestListItem {
  id: number; requestNo: string; category: string; projectId: number | null; projectCode: string | null; projectName: string | null; partnerId: number; partnerName: string;
  requestDate: string; expenseDate: string; invoiceNo: string | null; description: string; subtotalAmount: number; vatAmount: number; totalAmount: number; status: string;
  createdAt: string; createdByName: string | null;
}
export interface ExpenseRequestDetail {
  id: number; requestNo: string; category: string; projectId: number | null; projectCode: string | null; projectName: string | null; partnerId: number; partnerName: string;
  partnerTaxCode: string | null; costCodeId: number | null; costCode: string | null; costName: string | null; requestDate: string; expenseDate: string;
  periodFrom: string | null; periodTo: string | null; dueDate: string | null; invoiceSeries: string | null; invoiceNo: string | null; invoiceDate: string | null;
  description: string; subtotalAmount: number; vatAmount: number; totalAmount: number; status: string; workflowInstanceId: number | null; payableId: number | null;
  payableNo: string | null; payableStatus: string | null; payableScheduled: number | null; payablePaid: number | null; approvedAt: string | null; cancelReason: string | null;
  rowVersion: string; createdAt: string; createdBy: number | null; createdByName: string | null;
}
export interface ExpenseRequestInput {
  projectId: number | null; partnerId: number; category: string; costCodeId: number | null; requestDate: string | null; expenseDate: string | null;
  periodFrom: string | null; periodTo: string | null; dueDate: string | null; invoiceSeries: string | null; invoiceNo: string | null; invoiceDate: string | null;
  description: string; subtotalAmount: number; vatAmount: number; rowVersion?: string | null;
}

// ---- sales invoices (hóa đơn bán ra) ----
export interface ArInvoiceListItem {
  id: number; invoiceSeries: string | null; invoiceNo: string; invoiceDate: string; partnerId: number; partnerName: string; projectId: number; projectCode: string;
  contractId: number | null; contractNo: string | null; paymentClaimId: number | null; claimNo: string | null; subtotalAmount: number; vatAmount: number;
  totalAmount: number; dueDate: string | null; status: string; receivableId: number | null; receivableNo: string | null;
  /** ORIGINAL | ADJUSTMENT | REPLACEMENT */
  invoiceKind: string; originalInvoiceId: number | null;
}
/** contractInvoiced / claimInvoiced: other posted invoices, before VAT (this one excluded). receivable*: other sales only. */
export interface ArInvoiceDetail {
  id: number; invoiceSeries: string | null; invoiceNo: string; invoiceDate: string; partnerId: number; partnerName: string; partnerTaxCode: string | null;
  projectId: number; projectCode: string; projectName: string; contractId: number | null; contractNo: string | null; contractValue: number | null;
  contractVatRate: number | null; contractInvoiced: number | null; paymentClaimId: number | null; claimNo: string | null; claimPeriodNo: number | null;
  claimGross: number | null; claimInvoiced: number | null; subtotalAmount: number; vatAmount: number; totalAmount: number; dueDate: string | null;
  description: string | null; status: string; cancelReason: string | null; postedAt: string | null; postedByName: string | null; receivableId: number | null;
  receivableNo: string | null; receivableStatus: string | null; receivableReceived: number | null; rowVersion: string; createdAt: string;
  createdByName: string | null; canManage: boolean; invoiceKind: string; originalInvoiceId: number | null; originalSeries: string | null;
  originalNo: string | null; originalDate: string | null; adjustmentReason: string | null; agreementRef: string | null;
  lines: ArInvoiceLineDto[]; related: ArInvoiceRelated[];
}
export interface ArInvoiceLineDto {
  id: number; lineNo: number; description: string; uomName: string | null; quantity: number | null; unitPrice: number | null; amount: number;
  vatRateCode: string; vatAmount: number;
}
export interface ArInvoiceRelated {
  id: number; invoiceKind: string; invoiceSeries: string | null; invoiceNo: string; invoiceDate: string; subtotalAmount: number; vatAmount: number;
  totalAmount: number; status: string; adjustmentReason: string | null;
}
export interface ArInvoiceLineInput {
  description: string; uomName: string | null; quantity: number | null; unitPrice: number | null; amount: number; vatRateCode: string; vatAmount: number | null;
}
export interface ArVatRegisterRow {
  vatRateCode: string; invoiceId: number; invoiceSeries: string | null; invoiceNo: string; invoiceDate: string; invoiceKind: string; originalSeries: string | null;
  originalNo: string | null; partnerName: string; partnerTaxCode: string | null; projectCode: string; amount: number; vatAmount: number;
}
export interface ArVatRegisterGroup { vatRateCode: string; rows: ArVatRegisterRow[]; amount: number; vatAmount: number }
export interface ArVatRegister {
  from: string; to: string; groups: ArVatRegisterGroup[]; amount: number; vatAmount: number; invoices: number; companyName: string; companyTaxCode: string | null;
  companyAddress: string | null;
}
export interface ArInvoiceSummary { drafts: number; posted: number; postedSubtotal: number; postedVat: number; uninvoicedClaims: number; uninvoicedAmount: number }
export interface UninvoicedClaim {
  claimId: number; claimNo: string; periodNo: number; certifiedDate: string | null; contractId: number; contractNo: string; vatRate: number; projectId: number;
  projectCode: string; partnerId: number; partnerName: string; grossAmount: number; invoicedSubtotal: number; remaining: number;
}
export interface ArInvoiceInput {
  projectId: number; partnerId: number; contractId: number | null; paymentClaimId: number | null; invoiceSeries: string | null; invoiceNo: string;
  invoiceDate: string | null; subtotalAmount: number; vatAmount: number; dueDate: string | null; description: string | null; rowVersion?: string | null;
  lines?: ArInvoiceLineInput[]; adjustmentReason?: string | null; agreementRef?: string | null;
}

// ------------------------------------------------------------------ receipt vouchers (phiếu thu)
export interface ReceiptVoucherListItem {
  id: number; voucherNo: string; receiptDate: string; partnerId: number | null; partnerName: string | null; bankAccountId: number; bankAccountCode: string;
  bankReference: string; amount: number; allocations: number; projects: string | null; description: string | null; status: string;
  unallocated: number; accountType: string;
}
export interface ReceiptAllocationDto {
  id: number; receivableId: number; receivableNo: string; sourceType: string; sourceNo: string | null; projectId: number; projectCode: string;
  contractId: number | null; contractNo: string | null; description: string; receivableAmount: number; receivableReceived: number; dueDate: string;
  receivableStatus: string; amount: number;
  allocatedAt: string | null; allocatedByName: string | null;
}
export interface ReceiptVoucherDetail {
  id: number; voucherNo: string; receiptDate: string; partnerId: number | null; partnerName: string | null; partnerTaxCode: string | null;
  partnerAddress: string | null; bankAccountId: number; accountType: string;
  companyName: string; companyTaxCode: string | null; companyAddress: string | null;
  bankAccountCode: string; bankName: string; bankAccountNo: string; bankReference: string; amount: number; description: string | null; status: string;
  cancelReason: string | null; cancelledAt: string | null; cancelledByName: string | null; bankTransactionId: number | null; createdAt: string;
  createdByName: string | null; allocations: ReceiptAllocationDto[]; canManage: boolean;
  refunds: ReceiptRefundDto[]; allocated: number; refunded: number; unallocated: number;
}
export interface ReceiptRefundDto {
  id: number; refundDate: string; amount: number; reference: string | null; description: string | null; bankTransactionId: number; createdAt: string;
  createdByName: string | null;
}
export interface ReceiptVoucherSummary {
  posted: number; postedAmount: number; cancelled: number; openReceivables: number; overdueReceivables: number; unallocatedCount: number; unallocatedAmount: number;
}
export interface ReceiptVoucherInput {
  partnerId: number | null; bankAccountId: number; receiptDate: string | null; bankReference: string | null; description: string | null;
  allocations: { receivableId: number; amount: number }[];
  /** Money received; empty = sum of the lines. Above the lines the rest stays unallocated. */
  amount?: number | null;
  /** Bank statement line the money comes from (account, date and amount must be the line's). */
  statementLineId?: number | null;
}

// ---- bank statements (pay.BankStatement) --------------------------------------------------------------------------------------------
/** Zero-based columns, one-based header row. Money = credit + debit columns, or one signed amount column. */
export interface StatementColumnMap {
  headerRow: number; dateColumn: number; creditColumn: number | null; debitColumn: number | null; amountColumn: number | null; referenceColumn: number | null;
  descriptionColumn: number | null; counterpartyNameColumn: number | null; counterpartyAccountColumn: number | null; balanceColumn?: number | null;
}
export interface StatementLineDraft {
  rowNo: number; txnDate: string; direction: string; amount: number; reference: string | null; description: string | null; counterpartyName: string | null;
  counterpartyAccount: string | null; balance?: number | null;
}
/** Running balances of the file checked line by line (V043). */
export interface StatementBalanceCheck {
  consistent: boolean; order: 'ASC' | 'DESC' | null; opening: number | null; closing: number | null; closingDate: string | null; brokenRowNo: number | null;
  missingCount: number;
}
export interface StatementPreview {
  sheet: string; map: StatementColumnMap | null; headers: string[]; sample: StatementLineDraft[]; lineCount: number; inCount: number; inAmount: number;
  outCount: number; outAmount: number; fromDate: string | null; toDate: string | null; duplicateCount: number; errors: { rowNo: number; message: string }[];
  errorCount: number; balances?: StatementBalanceCheck | null; format?: StatementFormat; statements?: Mt940Statement[] | null;
}
/** What a statement was read from; API = fetched through a bank connection. */
export type StatementFormat = 'XLSX' | 'XLS' | 'CSV' | 'MT940' | 'API' | 'WEBHOOK';
/** One :20: block of an MT940 file (accounts and balances as the bank wrote them). */
export interface Mt940Statement {
  reference: string; account: string; currency: string; opening: number | null; openingDate: string | null; closing: number | null; closingDate: string | null;
  lineCount: number; balanceMismatch: boolean;
}
export interface BankStatementListItem {
  id: number; bankAccountId: number; bankAccountCode: string; bankName: string; fileName: string; fromDate: string; toDate: string; lineCount: number;
  matched: number; ignored: number; unmatched: number; skippedDuplicates: number; importedAt: string; importedByName: string | null; format: StatementFormat;
}
export interface BankStatementDetail {
  id: number; bankAccountId: number; bankAccountCode: string; bankName: string; bankAccountNo: string; accountType: string; fileName: string; fromDate: string;
  toDate: string; lineCount: number; skippedDuplicates: number; note: string | null; importedAt: string; importedByName: string | null; matched: number;
  ignored: number; unmatched: number; inAmount: number; outAmount: number; unmatchedIn: number; unmatchedOut: number; canManage: boolean; canReceive: boolean;
  openingBalance: number | null; closingBalance: number | null; balanceDate: string | null; bookBalance: number | null; balanceDifference: number | null;
  format: StatementFormat;
}
/** A bank's API able to send statements (contract v1 or a bank-specific adapter). */
export interface BankProviderDto { code: string; name: string; description: string; needsBaseUrl: boolean; needsSecret: boolean; usesClientId: boolean }
/** Connection of one bank account to its bank's API. The secret is write-only: only hasSecret / secretHint come back. */
export interface BankConnectionDto {
  id: number; bankAccountId: number; bankAccountCode: string; bankName: string; accountNo: string; providerCode: string; providerName: string | null;
  baseUrl: string | null; clientId: string | null; hasSecret: boolean; secretHint: string | null; syncIntervalMinutes: number | null; lookbackDays: number;
  isActive: boolean; lastSyncAt: string | null; lastSyncStatus: 'OK' | 'NO_NEW' | 'FAILED' | null; lastSyncMessage: string | null; rowVersion: string;
  /** SePay: a webhook key exists (only its last 4 characters are known). */
  hasWebhookKey: boolean; webhookKeyHint: string | null; webhookKeyCreatedAt: string | null; lastWebhookAt: string | null;
  /** V082: how SePay authenticates the webhooks (null when no key). */
  webhookAuth?: WebhookAuth | null;
}
/** SePay webhook authentication: HMAC-SHA256 signature (recommended by SePay) or API key. */
export type WebhookAuth = 'HMAC' | 'APIKEY';
/** The webhook key (API key) or Secret Key (HMAC) with its URL path, in the response that generates it only. */
export interface WebhookKeyIssued { key: string; hint: string; path: string; auth: WebhookAuth }
export interface BankWebhookEventDto {
  id: number; receivedAt: string; status: 'ACCEPTED' | 'DUPLICATE' | 'REJECTED'; externalId: string | null; txnDate: string | null; direction: 'IN' | 'OUT' | null;
  amount: number | null; reference: string | null; statementLineId: number | null; statementId: number | null; matched: boolean; message: string | null;
}
export interface BankConnectionInput {
  bankAccountId: number; providerCode: string; baseUrl: string | null; clientId: string | null; secret: string | null; syncIntervalMinutes: number | null;
  lookbackDays: number; isActive: boolean; rowVersion: string | null;
}
export interface BankConnectionRunDto {
  id: number; triggerKind: 'MANUAL' | 'SCHEDULE'; startedAt: string; finishedAt: string | null; status: 'RUNNING' | 'OK' | 'NO_NEW' | 'FAILED'; fromDate: string;
  toDate: string; lineCount: number; duplicates: number; matched: number; statementId: number | null; message: string | null; createdByName: string | null;
}
/** One posted movement of the cash / bank book with the balance after it. */
export interface BankBookLine {
  txnId: number; txnDate: string; docKind: 'CASH' | 'RECEIPT' | 'REFUND' | 'PAYMENT' | 'RECEIVABLE' | null; docId: number | null; docNo: string | null;
  description: string | null; counterpartyName: string | null; reference: string | null; inAmount: number; outAmount: number; balance: number;
}
/** Sổ quỹ tiền mặt (S07-DN) / sổ tiền gửi ngân hàng (S08-DN) of an account for a period. */
export interface BankBook {
  accountId: number; accountCode: string; accountName: string; bankName: string | null; bankBranch: string | null; accountNo: string | null; accountType: string;
  currencyCode: string; companyName: string; companyTaxCode: string | null; companyAddress: string | null; from: string; to: string; openingBalance: number;
  totalIn: number; totalOut: number; closingBalance: number; inCount: number; outCount: number; lines: BankBookLine[];
}
export interface StatementLineDto {
  id: number; rowNo: number; txnDate: string; direction: string; amount: number; reference: string | null; description: string | null;
  counterpartyName: string | null; counterpartyAccount: string | null; status: string; matchMethod: string | null; ignoreReason: string | null;
  bankTransactionId: number | null; txnDateMatched: string | null; txnDescription: string | null; receiptVoucherId: number | null;
  receiptVoucherNo: string | null; paymentVoucherId: number | null; paymentVoucherNo: string | null; resolvedAt: string | null; resolvedByName: string | null;
  cashVoucherId: number | null; cashVoucherNo: string | null;
}
export interface StatementCandidateTxn {
  id: number; txnDate: string; amount: number; reference: string | null; description: string | null; counterpartyName: string | null;
  receiptVoucherNo: string | null; paymentVoucherNo: string | null; cashVoucherNo: string | null;
}
export interface StatementLineCandidates {
  transactions: StatementCandidateTxn[]; suggestedPartnerId: number | null; suggestedPartnerName: string | null; partnerReason: string | null;
  receivables: { id: number; receivableNo: string; partnerId: number; partnerName: string; projectCode: string; openAmount: number; reason: string }[];
}

// ------------------------------------------------------------------ other receipt / payment vouchers (V042)
export interface CashVoucherListItem {
  id: number; voucherNo: string; voucherDate: string; direction: string; category: string; bankAccountId: number; bankAccountCode: string;
  targetAccountId: number | null; targetAccountCode: string | null; amount: number; partnerId: number | null; partnerName: string | null;
  personName: string | null; reference: string | null; description: string; status: string;
  /** Amount received on the target account of a transfer across currencies (V058), in its currency. */
  targetAmount?: number | null;
}
export interface CashVoucherSummary {
  inCount: number; inAmount: number; outCount: number; outAmount: number; transferCount: number; transferAmount: number; cancelled: number;
}
export interface CashVoucherTxn {
  id: number; bankAccountId: number; bankAccountCode: string; txnDate: string; direction: string; amount: number; status: string; isReconciled: boolean;
}
export interface CashVoucherDetail {
  id: number; voucherNo: string; voucherDate: string; direction: string; category: string; bankAccountId: number; bankAccountCode: string; bankName: string;
  bankAccountNo: string; accountType: string; targetAccountId: number | null; targetAccountCode: string | null; targetBankName: string | null;
  targetAccountType: string | null; amount: number; partnerId: number | null; partnerName: string | null; partnerTaxCode: string | null;
  partnerAddress: string | null; personName: string | null; reference: string | null; description: string; originalDocs: string | null; status: string;
  cancelReason: string | null; cancelledAt: string | null; cancelledByName: string | null; createdAt: string; createdByName: string | null;
  companyName: string; companyTaxCode: string | null; companyAddress: string | null; currencyCode: string; transactions: CashVoucherTxn[];
  canManage: boolean; allocations: CashVoucherAllocationDto[]; cashCountId: number | null; cashCountNo: string | null; canAllocate: boolean;
  equipmentDisposalId: number | null; equipmentDisposalNo: string | null; equipmentId: number | null; equipmentCode: string | null;
  /** How the allocation was worked out (V050): MANUAL / PERCENT / COST / REVENUE / CONTRACT_VALUE; null = not allocated or allocated before V050. */
  allocationBasis: string | null; allocationFrom: string | null; allocationTo: string | null;
  /** Transfer across currencies (V058): the amount received on the target account and its currency. */
  targetAmount?: number | null; targetCurrencyCode?: string | null;
}
/** Part of an other payment (bank fee, loan interest, tax, salary…) charged to a project: posted to the project's actual cost. */
export interface CashVoucherAllocationDto {
  id: number; projectId: number; projectCode: string; projectName: string; costCodeId: number | null; costCode: string | null; costName: string | null;
  amount: number; note: string | null; ratio: number | null;
}
export interface CashVoucherAllocationLine { projectId: number; costCodeId: number | null; amount: number; note: string | null; ratio?: number | null }
export interface CashVoucherAllocationInput {
  lines: CashVoucherAllocationLine[]; basis?: string | null; from?: string | null; to?: string | null;
  /** Salary voucher (M-04): the user confirms it is not the labour cost HrOnline already brought for the same project and period. */
  confirmLaborOverlap?: boolean;
}
/** Request for a proposed split by a ratio basis (V050) – the server saves nothing. */
export interface AllocationProposalInput {
  basis: string; projects: { projectId: number; percent: number | null }[] | null; amount: number | null; from: string | null; to: string | null;
  costCodeId: number | null;
}
export interface AllocationProposalLine {
  projectId: number; projectCode: string; projectName: string; costCodeId: number | null; weight: number; ratio: number; amount: number;
}
export interface AllocationProposal { basis: string; from: string | null; to: string | null; amount: number; totalWeight: number; lines: AllocationProposalLine[] }
export interface CashCountListItem {
  id: number; countNo: string; bankAccountId: number; accountCode: string; accountName: string; countDate: string; bookBalance: number;
  actualAmount: number; difference: number; settlementVoucherId: number | null; settlementVoucherNo: string | null; status: string;
  currencyCode: string; exchangeRate: number | null;
}
export interface CashCountLineDto { denomination: number; quantity: number; amount: number }
/** Biên bản kiểm kê quỹ (mẫu 08a-TT; 08b-TT for a foreign-currency fund, with VND equivalents at the count's exchange rate). */
export interface CashCountDetail {
  id: number; countNo: string; bankAccountId: number; accountCode: string; accountName: string; currencyCode: string; countDate: string;
  bookBalance: number; actualAmount: number; difference: number; members: string | null; cashierName: string | null; reason: string | null;
  conclusion: string | null; settlementVoucherId: number | null; settlementVoucherNo: string | null; status: string; cancelReason: string | null;
  cancelledAt: string | null; cancelledByName: string | null; createdAt: string; createdByName: string | null; companyName: string;
  companyTaxCode: string | null; companyAddress: string | null; lines: CashCountLineDto[]; canManage: boolean;
  exchangeRate: number | null; formCode: string; bookBalanceVnd: number | null; actualAmountVnd: number | null; differenceVnd: number | null;
}
export interface CashCountInput {
  bankAccountId: number; countDate: string | null; actualAmount: number | null; lines: { denomination: number; quantity: number }[];
  members: string | null; cashierName: string | null; reason: string | null; conclusion: string | null; exchangeRate?: number | null;
}
/** A cash fund with its periodic count schedule (V050) and where it stands today. */
export interface CashCountScheduleDto {
  bankAccountId: number; accountCode: string; accountName: string; currencyCode: string; accountStatus: string; openingDate: string;
  scheduleId: number | null; frequency: string | null; responsibleUserId: number | null; responsibleName: string | null; isActive: boolean;
  effectiveFrom: string | null; lastCountDate: string | null; rowVersion: string | null;
  /** NONE / UPCOMING / DUE / OVERDUE / DONE */
  dueStatus: string; periodEnd: string | null;
}
export interface CashCountScheduleInput {
  frequency: string; responsibleUserId: number | null; isActive: boolean; effectiveFrom: string | null; rowVersion: string | null;
}
export interface CashVoucherInput {
  direction: string; category: string; bankAccountId: number; targetAccountId: number | null; voucherDate: string | null; amount: number;
  partnerId: number | null; personName: string | null; reference: string | null; description: string; originalDocs: string | null;
  statementLineId?: number | null; cashCountId?: number | null;
  /** Collects the proceeds (IN, ASSET_SALE) or pays the cost (OUT, OTHER_OUT) of this equipment disposal (V051). */
  equipmentDisposalId?: number | null;
  /** Transfer to an account of another currency (V058): the amount received, in that account's currency. */
  targetAmount?: number | null;
}

/** Contract liquidation minutes (V046): figures from the final settlement, parties from the company and the contract's partner. */
export interface LiquidationDto {
  settlementId: number; settlementStatus: string; settlementDate: string; liquidationId: number; liquidationNo: string | null; liquidationStatus: string;
  place: string | null; ownerRepName: string | null; ownerRepTitle: string | null; partnerRepName: string | null; partnerRepTitle: string | null; note: string | null;
  contractId: number; contractNo: string; contractName: string; contractType: string; direction: string; signedDate: string | null; warrantyMonths: number;
  projectId: number; projectCode: string; projectName: string;
  contractValue: number; variationValue: number; acceptedValue: number; paidValue: number; retentionValue: number; vatRate: number;
  companyName: string; companyAddress: string | null; companyTaxCode: string | null; companyPhone: string | null;
  partnerName: string; partnerAddress: string | null; partnerTaxCode: string | null; partnerLegalRepresentative: string | null;
  retentionDebtNo: string | null; retentionDueDate: string | null; remaining: number; companyIsPartyA: boolean;
}
export interface LiquidationInput { place: string | null; ownerRepName: string | null; ownerRepTitle: string | null; partnerRepName: string | null; partnerRepTitle: string | null; note: string | null }

// ---- V063 cost allocation to WBS / CBS ----------------------------------------------------------------------------------------------------------------------
export type AllocationMethod = 'VALUE' | 'RATIO' | 'QUANTITY' | 'TIME' | 'FACTOR';
/** OWN: own split · DOCUMENT: WBS on the document · CONTRACT: the contract's split · NONE: not allocated · MIXED: lines split differently. */
export type AllocationBasis = 'OWN' | 'LINE' | 'DOCUMENT' | 'CONTRACT' | 'PO' | 'NONE' | 'MIXED';
export interface CostSourceDto {
  sourceType: string; sourceId: number; sourceNo: string | null; description: string | null; partnerName: string | null; posted: boolean;
  committed: number; incurred: number; unallocatedCommitted: number; unallocatedIncurred: number; basis: AllocationBasis; activeVersionNo: number | null;
  documentAmount: number;
}
export interface CostAllocationLineDto {
  id: number; wbsItemId: number | null; wbsCode: string | null; wbsName: string | null; costCodeId: number | null; costCode: string | null; costName: string | null;
  basisValue: number; note: string | null; sortOrder: number;
}
export interface CostAllocationDto {
  id: number; versionNo: number; method: AllocationMethod; status: 'ACTIVE' | 'SUPERSEDED' | 'CANCELLED'; reason: string | null; createdAt: string;
  createdByName: string | null; closedAt: string | null; closedByName: string | null; lines: CostAllocationLineDto[];
  /** V069: the document line this split is for (null = the whole document). */
  sourceLineId?: number | null;
}
export interface CostSplitRow {
  stage: string; wbsItemId: number | null; wbsCode: string | null; wbsName: string | null; costCodeId: number | null; costCode: string | null; costName: string | null;
  basis: AllocationBasis; amount: number;
}
/** V069: a posted line of a cost source – what a line split can target. */
export interface CostSourceLineDto { sourceLineId: number; description: string | null; costCode: string | null; committed: number; incurred: number; activeVersionNo: number | null }
export interface CostSourceDetail { source: CostSourceDto; versions: CostAllocationDto[]; split: CostSplitRow[]; lines?: CostSourceLineDto[] }
/** V069: spread cost not allocated to any WBS item (overheads) over the WBS by budget or direct cost. */
export type CostSpreadBasis = 'BUDGET' | 'DIRECT_COST';
export interface CostSpreadInput {
  basis: CostSpreadBasis; sourceTypes: string[] | null; onlyIndirect: boolean; fromDate: string | null; toDate: string | null; wbsItemIds: number[] | null;
  reason: string | null; apply: boolean;
}
export interface CostSpreadTarget { wbsItemId: number; wbsCode: string; wbsName: string; weight: number; percent: number }
export interface CostSpreadSource {
  sourceType: string; sourceId: number; sourceNo: string | null; description: string | null; amount: number; result: 'PREVIEW' | 'ALLOCATED' | 'SKIPPED'; message: string | null;
}
export interface CostSpreadResult {
  applied: boolean; basis: CostSpreadBasis; targets: CostSpreadTarget[]; sources: CostSpreadSource[]; allocated: number; skipped: number; notes: string[];
}
export interface CostBreakdownRow {
  wbsItemId: number | null; wbsCode: string | null; wbsName: string | null; costCodeId: number | null; costCode: string | null; costName: string | null;
  committed: number; incurred: number;
}
export interface CostBreakdown {
  projectId: number; currencyCode: string; missingWbsRule: MissingWbsRule; committed: number; incurred: number; unallocatedCommitted: number;
  unallocatedIncurred: number; unallocatedSources: number; rows: CostBreakdownRow[];
}
export type MissingWbsRule = 'ALLOW' | 'WARN' | 'BLOCK';
export interface ProjectCostPolicyDto {
  projectId: number; missingWbsRule: MissingWbsRule; updatedAt: string | null; updatedByName: string | null; rowVersion: string | null;
  budgetOverrunRule: BudgetOverrunRule; eacMethod: EacMethod;
}
export interface ProjectCostPolicyInput { missingWbsRule: MissingWbsRule; rowVersion: string | null; budgetOverrunRule?: BudgetOverrunRule; eacMethod?: EacMethod }
export interface CostAllocationLineInput { wbsItemId: number | null; costCodeId: number | null; basisValue: number; note: string | null }
export interface CostAllocationInput {
  sourceType: string; sourceId: number; method: AllocationMethod; lines: CostAllocationLineInput[]; reason: string | null; expectedVersionNo: number | null;
  /** V069: split one posted line only (overrides the document split for that line). */
  sourceLineId?: number | null;
}
