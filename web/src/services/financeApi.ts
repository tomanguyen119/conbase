import { http } from './http';
import type { ListParams, PagedResult } from '../types/api';
import type {
  CostAllocationInput, CostBreakdown, CostSourceDetail, CostSpreadInput, CostSpreadResult, CostSourceDto, ProjectCostPolicyDto, ProjectCostPolicyInput,
  BudgetEstimateOption, BudgetImportResult, CostControl, CostControlEntry, ForecastInput, CostSettlementDetail, CostSettlementInput, CostSettlementOverview, DelayScenario,
  BankConnectionDto, BankConnectionInput, BankConnectionRunDto, BankProviderDto, BankWebhookEventDto, WebhookAuth, WebhookKeyIssued,
  CashCountDetail, CashCountInput, CashCountListItem, CashVoucherAllocationInput, AllocationProposal, AllocationProposalInput, CashCountScheduleDto, CashCountScheduleInput, CashVoucherDetail, CashVoucherInput, CashVoucherListItem, CashVoucherSummary,
  AcceptanceDetail, AcceptanceInput, ContractSiteOverview, AcceptanceSitePolicy, AcceptanceSitePolicyInput, AcceptanceSiteSuggestion, ProgressReconciliation, ArInvoiceDetail, ArInvoiceInput, ArInvoiceListItem, ArInvoiceSummary, ArVatRegister, UninvoicedClaim, AcceptanceListItem, ApInvoiceDetail, ApInvoiceInput, ApInvoiceListItem, ApInvoiceMatchesInput, PoLineForInvoice,
  BankAccountDto, BankAccountInput, BankBook, BankTxnDto, BankTxnInput,
  BudgetDetail, BudgetLineInput, ExpenseRequestDetail, ExpenseRequestInput, ExpenseRequestListItem, BudgetListItem, ClaimDetail, ClaimInput, ContractReconciliation, LiquidationDto, LiquidationInput, ClaimListItem, ClaimPreview, CostReport, ForecastDto, LaborImportDto, LaborImportLineInput, LaborReconciliationRow, PayableDetail,
  PayableListItem, PaymentOrderDto, PlanDetail, PlanLineInput, PlanListItem, ReceivableDetail, ReceivableListItem, SettlementDetail,
  ReceiptVoucherDetail, ReceiptVoucherInput, ReceiptVoucherListItem, ReceiptVoucherSummary,
  BankStatementDetail, BankStatementListItem, StatementColumnMap, StatementLineCandidates, StatementLineDto, StatementPreview,
} from '../types/finance';

export const acceptanceApi = {
  list: (p: ListParams) => http.get<PagedResult<AcceptanceListItem>>('/api/acceptances', p),
  get: (id: number) => http.get<AcceptanceDetail>(`/api/acceptances/${id}`),
  create: (i: AcceptanceInput) => http.post<AcceptanceDetail>('/api/acceptances', i),
  update: (id: number, i: AcceptanceInput) => http.put<AcceptanceDetail>(`/api/acceptances/${id}`, i),
  submit: (id: number) => http.post<AcceptanceDetail>(`/api/acceptances/${id}/submit`),
  cancel: (id: number) => http.post<AcceptanceDetail>(`/api/acceptances/${id}/cancel`),
  revoke: (id: number, reason: string) => http.post<AcceptanceDetail>(`/api/acceptances/${id}/revoke`, { reason }),
  // V102 / V112: per-project rules – past the verified site quantity, and open quality problems on the WBS (OFF / WARN / BLOCK)
  sitePolicy: (projectId: number) => http.get<AcceptanceSitePolicy>(`/api/acceptances/site-policy/${projectId}`),
  saveSitePolicy: (projectId: number, i: AcceptanceSitePolicyInput) => http.put<AcceptanceSitePolicy>(`/api/acceptances/site-policy/${projectId}`, i),
  /** W2-05: lines proposed from the verified site quantity – creates nothing. */
  siteSuggestion: (projectId: number, contractId: number | null) =>
    http.get<AcceptanceSiteSuggestion[]>('/api/acceptances/site-suggestion', contractId ? { projectId, contractId } : { projectId }),
  progressReconciliation: (projectId: number) => http.get<ProgressReconciliation>(`/api/acceptances/progress-reconciliation/${projectId}`),
  /** D6-04: per subcontract line – contract quantity, site quantity verified for this contract, accepted / waiting, company cap rule. */
  contractSite: (contractId: number) => http.get<ContractSiteOverview>(`/api/acceptances/contract-site/${contractId}`),
};

export const claimApi = {
  list: (p: ListParams) => http.get<PagedResult<ClaimListItem>>('/api/payment-claims', p),
  get: (id: number) => http.get<ClaimDetail>(`/api/payment-claims/${id}`),
  preview: (i: ClaimInput) => http.post<ClaimPreview>('/api/payment-claims/preview', i),
  create: (i: ClaimInput) => http.post<ClaimDetail>('/api/payment-claims', i),
  update: (id: number, i: ClaimInput) => http.put<ClaimDetail>(`/api/payment-claims/${id}`, i),
  submit: (id: number) => http.post<ClaimDetail>(`/api/payment-claims/${id}/submit`),
  cancel: (id: number) => http.post<ClaimDetail>(`/api/payment-claims/${id}/cancel`),
  certify: (id: number, i: { certifiedAmount: number; certifiedDate: string | null }) => http.post<ClaimDetail>(`/api/payment-claims/${id}/certify`, i),
  investorReject: (id: number, reason: string) => http.post<ClaimDetail>(`/api/payment-claims/${id}/investor-reject`, { reason }),
  initDocuments: (id: number) => http.post<ClaimDetail>(`/api/payment-claims/${id}/documents/init`),
  addDocument: (id: number, i: { title: string; isRequired: boolean }) => http.post<ClaimDetail>(`/api/payment-claims/${id}/documents`, i),
  updateDocument: (id: number, itemId: number, i: { isRequired?: boolean; isReceived?: boolean; documentId: number | null; note: string | null }) =>
    http.put<ClaimDetail>(`/api/payment-claims/${id}/documents/${itemId}`, i),
  removeDocument: (id: number, itemId: number) => http.del<ClaimDetail>(`/api/payment-claims/${id}/documents/${itemId}`),
  reconciliation: (contractId: number) => http.get<ContractReconciliation>(`/api/contracts/${contractId}/reconciliation`),
};

export const settlementApi = {
  byContract: (contractId: number) => http.get<SettlementDetail | null>(`/api/contracts/${contractId}/settlement`),
  prepare: (contractId: number, i: { settlementDate: string | null; note: string | null }) => http.post<SettlementDetail>(`/api/contracts/${contractId}/settlement`, i),
  get: (id: number) => http.get<SettlementDetail>(`/api/settlements/${id}`),
  submit: (id: number) => http.post<SettlementDetail>(`/api/settlements/${id}/submit`),
  liquidation: (id: number) => http.get<LiquidationDto>(`/api/settlements/${id}/liquidation`),
  saveLiquidation: (id: number, i: LiquidationInput) => http.put<LiquidationDto>(`/api/settlements/${id}/liquidation`, i),
  advance: (contractId: number, i: { amount: number | null; dueDate: string | null; description: string | null }) => http.post<unknown>(`/api/contracts/${contractId}/advance`, i),
};

export const payableApi = {
  list: (p: ListParams) => http.get<PagedResult<PayableListItem>>('/api/payables', p),
  get: (id: number) => http.get<PayableDetail>(`/api/payables/${id}`),
  cancel: (id: number, reason: string) => http.post<PayableDetail>(`/api/payables/${id}/cancel`, { reason }),
};

export const receivableApi = {
  list: (p: ListParams) => http.get<PagedResult<ReceivableListItem>>('/api/receivables', p),
  get: (id: number) => http.get<ReceivableDetail>(`/api/receivables/${id}`),
  receipt: (id: number, i: { bankAccountId: number; txnDate: string | null; amount: number; reference: string | null; description: string | null }) =>
    http.post<ReceivableDetail>(`/api/receivables/${id}/receipts`, i),
  cancel: (id: number, reason: string) => http.post<ReceivableDetail>(`/api/receivables/${id}/cancel`, { reason }),
};

export const apInvoiceApi = {
  list: (p: ListParams) => http.get<PagedResult<ApInvoiceListItem>>('/api/ap-invoices', p),
  get: (id: number) => http.get<ApInvoiceDetail>(`/api/ap-invoices/${id}`),
  create: (i: ApInvoiceInput) => http.post<ApInvoiceDetail>('/api/ap-invoices', i),
  update: (id: number, i: ApInvoiceInput) => http.put<ApInvoiceDetail>(`/api/ap-invoices/${id}`, i),
  post: (id: number) => http.post<ApInvoiceDetail>(`/api/ap-invoices/${id}/post`),
  cancel: (id: number, reason: string) => http.post<ApInvoiceDetail>(`/api/ap-invoices/${id}/cancel`, { reason }),
  matches: (id: number, i: ApInvoiceMatchesInput) => http.put<ApInvoiceDetail>(`/api/ap-invoices/${id}/matches`, i),
  poLines: (poId: number, invoiceId?: number) =>
    http.get<PoLineForInvoice[]>(`/api/ap-invoices/po-lines/${poId}`, invoiceId ? { invoiceId } : undefined),
};

export const bankApi = {
  list: (activeOnly = false) => http.get<BankAccountDto[]>('/api/bank-accounts', { activeOnly }),
  get: (id: number) => http.get<BankAccountDto>(`/api/bank-accounts/${id}`),
  create: (i: BankAccountInput) => http.post<BankAccountDto>('/api/bank-accounts', i),
  update: (id: number, i: BankAccountInput) => http.put<BankAccountDto>(`/api/bank-accounts/${id}`, i),
  setStatus: (id: number, status: string) => http.post<BankAccountDto>(`/api/bank-accounts/${id}/status`, { status }),
  transactions: (id: number, p: ListParams) => http.get<PagedResult<BankTxnDto>>(`/api/bank-accounts/${id}/transactions`, p),
  addTransaction: (id: number, i: BankTxnInput) => http.post<BankTxnDto>(`/api/bank-accounts/${id}/transactions`, i),
  voidTransaction: (id: number, txnId: number, reason: string) => http.post<BankTxnDto>(`/api/bank-accounts/${id}/transactions/${txnId}/void`, { reason }),
  book: (id: number, from: string, to: string) => http.get<BankBook>(`/api/bank-accounts/${id}/book`, { from, to }),
};

export const planApi = {
  list: (p: ListParams) => http.get<PagedResult<PlanListItem>>('/api/payment-plans', p),
  get: (id: number) => http.get<PlanDetail>(`/api/payment-plans/${id}`),
  create: (i: { weekDate: string; note: string | null }) => http.post<PlanDetail>('/api/payment-plans', i),
  updateNote: (id: number, note: string | null) => http.put<PlanDetail>(`/api/payment-plans/${id}`, { note }),
  addLine: (id: number, i: PlanLineInput) => http.post<PlanDetail>(`/api/payment-plans/${id}/lines`, i),
  updateLine: (id: number, lineId: number, i: { amount: number; priority: string | null; sourceBankAccountId: number | null }) => http.put<PlanDetail>(`/api/payment-plans/${id}/lines/${lineId}`, i),
  removeLine: (id: number, lineId: number) => http.del<PlanDetail>(`/api/payment-plans/${id}/lines/${lineId}`),
  approvedAmount: (id: number, lineId: number, approvedAmount: number) => http.post<PlanDetail>(`/api/payment-plans/${id}/lines/${lineId}/approved-amount`, { approvedAmount }),
  order: (id: number, lineId: number, bankAccountId: number | null, idempotencyKey?: string) =>
    http.postIdempotent<PaymentOrderDto>(`/api/payment-plans/${id}/lines/${lineId}/order`, { bankAccountId }, idempotencyKey),
  submit: (id: number) => http.post<PlanDetail>(`/api/payment-plans/${id}/submit`),
  cancel: (id: number) => http.post<PlanDetail>(`/api/payment-plans/${id}/cancel`),
  close: (id: number) => http.post<PlanDetail>(`/api/payment-plans/${id}/close`),
};

export const orderApi = {
  list: (p: ListParams) => http.get<PagedResult<PaymentOrderDto>>('/api/payment-orders', p),
  get: (id: number) => http.get<PaymentOrderDto>(`/api/payment-orders/${id}`),
  sent: (id: number) => http.post<PaymentOrderDto>(`/api/payment-orders/${id}/sent`),
  confirm: (id: number, i: { bankReference: string; paidDate: string | null }) => http.post<PaymentOrderDto>(`/api/payment-orders/${id}/confirm`, i),
  fail: (id: number, reason: string) => http.post<PaymentOrderDto>(`/api/payment-orders/${id}/fail`, { reason }),
  cancel: (id: number, reason: string) => http.post<PaymentOrderDto>(`/api/payment-orders/${id}/cancel`, { reason }),
};

export const financeLookupApi = {
  periods: () => http.get<{ id: number; periodCode: string; startDate: string; endDate: string; isClosed: boolean; closedAt: string | null }[]>('/api/finance/fiscal-periods'),
  costCodes: () => http.get<{ id: number; costCode: string; costName: string; parentId: number | null; costElement: string; isActive: boolean }[]>('/api/finance/cost-codes'),
};

export const budgetApi = {
  list: (projectId: number) => http.get<BudgetListItem[]>(`/api/projects/${projectId}/budgets`),
  create: (projectId: number) => http.post<BudgetDetail>(`/api/projects/${projectId}/budgets`),
  get: (id: number) => http.get<BudgetDetail>(`/api/budgets/${id}`),
  update: (id: number, lines: BudgetLineInput[], rowVersion: string) => http.put<BudgetDetail>(`/api/budgets/${id}`, { lines, rowVersion }),
  submit: (id: number) => http.post<BudgetDetail>(`/api/budgets/${id}/submit`),
  cancel: (id: number) => http.post<BudgetDetail>(`/api/budgets/${id}/cancel`),
  report: (projectId: number) => http.get<CostReport>(`/api/projects/${projectId}/cost-report`),
  forecasts: (projectId: number) => http.get<ForecastDto[]>(`/api/projects/${projectId}/cost-forecasts`),
  addForecast: (projectId: number, i: ForecastInput) => http.post<ForecastDto[]>(`/api/projects/${projectId}/cost-forecasts`, i),
  estimates: (projectId: number) => http.get<BudgetEstimateOption[]>(`/api/projects/${projectId}/budget-estimates`),
  fromEstimate: (id: number, i: {
    estimateId: number; defaultCostCodeId: number | null; rowVersion: string;
    elementCostCodes?: { material: number | null; labor: number | null; equipment: number | null; other: number | null };
    /** D4-01: wbsItemId – put the overhead on that WBS item; allocation 'DIRECT_COST' – spread over the WBS items by direct cost; neither – project as a whole. */
    indirectLines?: { lineCode: string; costCodeId: number; wbsItemId?: number | null; allocation?: 'DIRECT_COST' | null }[];
  }) => http.post<BudgetDetail>(`/api/budgets/${id}/from-estimate`, i),
  exportExcel: (id: number, budgetNo: string) => http.download(`/api/budgets/${id}/export`, undefined, `Ngan-sach-${budgetNo}.xlsx`),
  importExcel: (id: number, file: File, apply: boolean, rowVersion: string) => {
    const f = new FormData();
    f.append('file', file);
    f.append('apply', apply ? 'true' : 'false');
    f.append('rowVersion', rowVersion);
    return http.post<BudgetImportResult>(`/api/budgets/${id}/import`, f);
  },
  labor: (projectId: number) => http.get<LaborImportDto[]>(`/api/projects/${projectId}/labor-costs`),
  /** confirmSalaryOverlap (M-04): the user states this labour is not the salary already charged to the project by salary vouchers of the period. */
  importLabor: (projectId: number, i: { fiscalPeriodId: number; hrOnlineBatchRef: string; employeeCount: number; amount: number; confirmSalaryOverlap?: boolean;
    lines?: LaborImportLineInput[] }) =>
    http.post<LaborImportDto[]>(`/api/projects/${projectId}/labor-costs`, i),
  /** W2-02 (D7): site-diary person-days vs labour batches per fiscal period (all periods with either when no period is given). */
  laborReconciliation: (projectId: number, fiscalPeriodId?: number) =>
    http.get<LaborReconciliationRow[]>(`/api/projects/${projectId}/labor-reconciliation`, fiscalPeriodId ? { fiscalPeriodId } : undefined),
};

export const expenseApi = {
  list: (p: ListParams) => http.get<PagedResult<ExpenseRequestListItem>>('/api/expense-requests', p),
  get: (id: number) => http.get<ExpenseRequestDetail>(`/api/expense-requests/${id}`),
  create: (i: ExpenseRequestInput, idempotencyKey?: string) => http.postIdempotent<ExpenseRequestDetail>('/api/expense-requests', i, idempotencyKey),
  update: (id: number, i: ExpenseRequestInput) => http.put<ExpenseRequestDetail>(`/api/expense-requests/${id}`, i),
  submit: (id: number) => http.post<ExpenseRequestDetail>(`/api/expense-requests/${id}/submit`),
  cancel: (id: number, reason: string) => http.post<ExpenseRequestDetail>(`/api/expense-requests/${id}/cancel`, { reason }),
};

export const arInvoiceApi = {
  list: (p: ListParams) => http.get<PagedResult<ArInvoiceListItem>>('/api/ar-invoices', p),
  summary: (p: ListParams) => http.get<ArInvoiceSummary>('/api/ar-invoices/summary', p),
  uninvoiced: (projectId?: number) => http.get<UninvoicedClaim[]>('/api/ar-invoices/uninvoiced-claims', projectId ? { projectId } : undefined),
  get: (id: number) => http.get<ArInvoiceDetail>(`/api/ar-invoices/${id}`),
  create: (i: ArInvoiceInput) => http.post<ArInvoiceDetail>('/api/ar-invoices', i),
  update: (id: number, i: ArInvoiceInput) => http.put<ArInvoiceDetail>(`/api/ar-invoices/${id}`, i),
  post: (id: number) => http.post<ArInvoiceDetail>(`/api/ar-invoices/${id}/post`),
  cancel: (id: number, reason: string) => http.post<ArInvoiceDetail>(`/api/ar-invoices/${id}/cancel`, { reason }),
  adjust: (id: number, i: ArInvoiceInput) => http.post<ArInvoiceDetail>(`/api/ar-invoices/${id}/adjustments`, i),
  replace: (id: number, i: ArInvoiceInput) => http.post<ArInvoiceDetail>(`/api/ar-invoices/${id}/replacements`, i),
  vatRegister: (p: { from: string; to: string; projectId?: number }) => http.get<ArVatRegister>('/api/ar-invoices/vat-register', p),
};

export const receiptVoucherApi = {
  list: (p: ListParams) => http.get<PagedResult<ReceiptVoucherListItem>>('/api/receipt-vouchers', p),
  summary: (p: ListParams) => http.get<ReceiptVoucherSummary>('/api/receipt-vouchers/summary', p),
  get: (id: number) => http.get<ReceiptVoucherDetail>(`/api/receipt-vouchers/${id}`),
  create: (i: ReceiptVoucherInput) => http.post<ReceiptVoucherDetail>('/api/receipt-vouchers', i),
  cancel: (id: number, reason: string) => http.post<ReceiptVoucherDetail>(`/api/receipt-vouchers/${id}/cancel`, { reason }),
  allocate: (id: number, i: { partnerId: number | null; allocations: { receivableId: number; amount: number }[] }) =>
    http.post<ReceiptVoucherDetail>(`/api/receipt-vouchers/${id}/allocate`, i),
  refund: (id: number, i: { amount: number; refundDate: string | null; reference: string | null; description: string | null }) =>
    http.post<ReceiptVoucherDetail>(`/api/receipt-vouchers/${id}/refund`, i),
};

/** The statement file, its account and – when the user corrected the detected columns – the column map. */
function statementForm(bankAccountId: number, file: File, map: StatementColumnMap | null, note?: string | null) {
  const f = new FormData();
  f.append('file', file);
  f.append('bankAccountId', String(bankAccountId));
  if (note) f.append('note', note);
  if (map) for (const [k, v] of Object.entries(map)) if (v != null) f.append(k, String(v));
  return f;
}

export const bankStatementApi = {
  list: (p: ListParams) => http.get<PagedResult<BankStatementListItem>>('/api/bank-statements', p),
  get: (id: number) => http.get<BankStatementDetail>(`/api/bank-statements/${id}`),
  lines: (id: number, p: ListParams) => http.get<PagedResult<StatementLineDto>>(`/api/bank-statements/${id}/lines`, p),
  preview: (bankAccountId: number, file: File, map: StatementColumnMap | null) =>
    http.post<StatementPreview>('/api/bank-statements/preview', statementForm(bankAccountId, file, map)),
  import: (bankAccountId: number, file: File, map: StatementColumnMap | null, note: string | null) =>
    http.post<BankStatementDetail>('/api/bank-statements', statementForm(bankAccountId, file, map, note)),
  autoMatch: (id: number) => http.post<BankStatementDetail>(`/api/bank-statements/${id}/auto-match`),
  remove: (id: number) => http.del<boolean>(`/api/bank-statements/${id}`),
  candidates: (lineId: number) => http.get<StatementLineCandidates>(`/api/bank-statements/lines/${lineId}/candidates`),
  match: (lineId: number, bankTransactionId: number) => http.post<StatementLineDto>(`/api/bank-statements/lines/${lineId}/match`, { bankTransactionId }),
  unmatch: (lineId: number) => http.post<StatementLineDto>(`/api/bank-statements/lines/${lineId}/unmatch`),
  ignore: (lineId: number, reason: string) => http.post<StatementLineDto>(`/api/bank-statements/lines/${lineId}/ignore`, { reason }),
  restore: (lineId: number) => http.post<StatementLineDto>(`/api/bank-statements/lines/${lineId}/restore`),
};

/** Bank account ↔ bank API connections. The secret is sent only when entered and never comes back. */
export const bankConnectionApi = {
  providers: () => http.get<BankProviderDto[]>('/api/bank-connections/providers'),
  list: () => http.get<BankConnectionDto[]>('/api/bank-connections'),
  get: (id: number) => http.get<BankConnectionDto>(`/api/bank-connections/${id}`),
  runs: (id: number) => http.get<BankConnectionRunDto[]>(`/api/bank-connections/${id}/runs`),
  save: (i: BankConnectionInput) => http.post<BankConnectionDto>('/api/bank-connections', i),
  sync: (id: number) => http.post<BankConnectionRunDto>(`/api/bank-connections/${id}/sync`),
  webhookEvents: (id: number) => http.get<BankWebhookEventDto[]>(`/api/bank-connections/${id}/webhook-events`),
  /** SePay: generates (or replaces) the webhook credential – API key or HMAC secret; the key / secret (and the HMAC URL) are in this response only. */
  webhookKey: (id: number, auth: WebhookAuth = 'HMAC') => http.post<WebhookKeyIssued>(`/api/bank-connections/${id}/webhook-key`, { auth }),
  revokeWebhookKey: (id: number) => http.del<BankConnectionDto>(`/api/bank-connections/${id}/webhook-key`),
};

export const cashVoucherApi = {
  list: (p: ListParams) => http.get<PagedResult<CashVoucherListItem>>('/api/cash-vouchers', p),
  summary: (p: ListParams) => http.get<CashVoucherSummary>('/api/cash-vouchers/summary', p),
  get: (id: number) => http.get<CashVoucherDetail>(`/api/cash-vouchers/${id}`),
  create: (i: CashVoucherInput, idempotencyKey?: string) => http.postIdempotent<CashVoucherDetail>('/api/cash-vouchers', i, idempotencyKey),
  cancel: (id: number, reason: string) => http.post<CashVoucherDetail>(`/api/cash-vouchers/${id}/cancel`, { reason }),
  allocate: (id: number, input: CashVoucherAllocationInput) => http.put<CashVoucherDetail>(`/api/cash-vouchers/${id}/allocations`, input),
  proposeAllocation: (id: number, input: AllocationProposalInput) => http.post<AllocationProposal>(`/api/cash-vouchers/${id}/allocation-proposal`, input),
};

export const cashCountApi = {
  list: (p: ListParams) => http.get<PagedResult<CashCountListItem>>('/api/cash-counts', p),
  get: (id: number) => http.get<CashCountDetail>(`/api/cash-counts/${id}`),
  create: (i: CashCountInput) => http.post<CashCountDetail>('/api/cash-counts', i),
  cancel: (id: number, reason: string) => http.post<CashCountDetail>(`/api/cash-counts/${id}/cancel`, { reason }),
  schedules: () => http.get<CashCountScheduleDto[]>('/api/cash-counts/schedules'),
  saveSchedule: (bankAccountId: number, i: CashCountScheduleInput) => http.put<CashCountScheduleDto>(`/api/cash-counts/schedules/${bankAccountId}`, i),
  scheduleStaff: (search: string) => http.get<{ id: number; fullName: string; userName: string }[]>('/api/cash-counts/schedules/staff', { search }),
};

/** V063: split of the project's cost documents over WBS items / cost codes (versions), WBS breakdown and the project's "missing WBS" rule. */
export const costAllocationApi = {
  sources: (projectId: number, unallocated = false) =>
    http.get<CostSourceDto[]>(`/api/projects/${projectId}/cost-allocation/sources${unallocated ? '?unallocated=true' : ''}`),
  source: (projectId: number, type: string, id: number) => http.get<CostSourceDetail>(`/api/projects/${projectId}/cost-allocation/sources/${type}/${id}`),
  save: (projectId: number, i: CostAllocationInput) => http.post<CostSourceDetail>(`/api/projects/${projectId}/cost-allocation`, i),
  cancel: (projectId: number, i: { sourceType: string; sourceId: number; reason: string; expectedVersionNo: number; sourceLineId?: number | null }) =>
    http.post<CostSourceDetail>(`/api/projects/${projectId}/cost-allocation/cancel`, i),
  spread: (projectId: number, i: CostSpreadInput) => http.post<CostSpreadResult>(`/api/projects/${projectId}/cost-allocation/spread`, i),
  breakdown: (projectId: number) => http.get<CostBreakdown>(`/api/projects/${projectId}/cost-allocation/breakdown`),
  policy: (projectId: number) => http.get<ProjectCostPolicyDto>(`/api/projects/${projectId}/cost-allocation/policy`),
  savePolicy: (projectId: number, i: ProjectCostPolicyInput) => http.put<ProjectCostPolicyDto>(`/api/projects/${projectId}/cost-allocation/policy`, i),
};

/** V064 / V065 cost control: WBS × CBS rows with EAC, planned vs actual by month, and the cost entries behind a cell (0 = none). */
export const costControlApi = {
  get: (projectId: number) => http.get<CostControl>(`/api/projects/${projectId}/cost-control`),
  entries: (projectId: number, wbsItemId: number | null, costCodeId: number | null) =>
    http.get<CostControlEntry[]>(`/api/projects/${projectId}/cost-control/entries`, { wbsItemId: wbsItemId ?? 0, costCodeId: costCodeId ?? 0 }),
  /** What-if: the works finish <c>months</c> later (1–36); nothing is saved. */
  delayScenario: (projectId: number, months: number) => http.get<DelayScenario>(`/api/projects/${projectId}/cost-control/delay-scenario`, { months }),
};

/** V067 cost settlement of a WBS item / phase / project (approval and reopen through the COST_SETTLEMENT workflow). */
export const costSettlementApi = {
  overview: (projectId: number) => http.get<CostSettlementOverview>(`/api/projects/${projectId}/cost-settlements`),
  create: (projectId: number, i: CostSettlementInput) => http.post<CostSettlementDetail>(`/api/projects/${projectId}/cost-settlements`, i),
  get: (id: number) => http.get<CostSettlementDetail>(`/api/cost-settlements/${id}`),
  update: (id: number, i: { asOfDate: string; note: string | null; rowVersion: string }) => http.put<CostSettlementDetail>(`/api/cost-settlements/${id}`, i),
  submit: (id: number, rowVersion: string) => http.post<CostSettlementDetail>(`/api/cost-settlements/${id}/submit`, { rowVersion }),
  cancel: (id: number, rowVersion: string) => http.post<CostSettlementDetail>(`/api/cost-settlements/${id}/cancel`, { rowVersion }),
  reopen: (id: number, reason: string, rowVersion: string) => http.post<CostSettlementDetail>(`/api/cost-settlements/${id}/reopen`, { reason, rowVersion }),
};
