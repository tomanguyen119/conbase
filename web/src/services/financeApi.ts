import { http } from './http';
import type { ListParams, PagedResult } from '../types/api';
import type {
  AcceptanceDetail, AcceptanceInput, ArInvoiceDetail, ArInvoiceInput, ArInvoiceListItem, ArInvoiceSummary, UninvoicedClaim, AcceptanceListItem, ApInvoiceDetail, ApInvoiceInput, ApInvoiceListItem, ApInvoiceMatchesInput, PoLineForInvoice,
  BankAccountDto, BankAccountInput, BankTxnDto, BankTxnInput,
  BudgetDetail, BudgetLineInput, ExpenseRequestDetail, ExpenseRequestInput, ExpenseRequestListItem, BudgetListItem, ClaimDetail, ClaimInput, ClaimListItem, ClaimPreview, CostReport, ForecastDto, LaborImportDto, PayableDetail,
  PayableListItem, PaymentOrderDto, PlanDetail, PlanLineInput, PlanListItem, ReceivableDetail, ReceivableListItem, SettlementDetail,
  ReceiptVoucherDetail, ReceiptVoucherInput, ReceiptVoucherListItem, ReceiptVoucherSummary,
} from '../types/finance';

export const acceptanceApi = {
  list: (p: ListParams) => http.get<PagedResult<AcceptanceListItem>>('/api/acceptances', p),
  get: (id: number) => http.get<AcceptanceDetail>(`/api/acceptances/${id}`),
  create: (i: AcceptanceInput) => http.post<AcceptanceDetail>('/api/acceptances', i),
  update: (id: number, i: AcceptanceInput) => http.put<AcceptanceDetail>(`/api/acceptances/${id}`, i),
  submit: (id: number) => http.post<AcceptanceDetail>(`/api/acceptances/${id}/submit`),
  cancel: (id: number) => http.post<AcceptanceDetail>(`/api/acceptances/${id}/cancel`),
  revoke: (id: number, reason: string) => http.post<AcceptanceDetail>(`/api/acceptances/${id}/revoke`, { reason }),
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
};

export const settlementApi = {
  byContract: (contractId: number) => http.get<SettlementDetail | null>(`/api/contracts/${contractId}/settlement`),
  prepare: (contractId: number, i: { settlementDate: string | null; note: string | null }) => http.post<SettlementDetail>(`/api/contracts/${contractId}/settlement`, i),
  get: (id: number) => http.get<SettlementDetail>(`/api/settlements/${id}`),
  submit: (id: number) => http.post<SettlementDetail>(`/api/settlements/${id}/submit`),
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
  order: (id: number, lineId: number, bankAccountId: number | null) => http.post<PaymentOrderDto>(`/api/payment-plans/${id}/lines/${lineId}/order`, { bankAccountId }),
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
  addForecast: (projectId: number, i: { costCodeId: number; estimateToComplete: number; note: string | null }) => http.post<ForecastDto[]>(`/api/projects/${projectId}/cost-forecasts`, i),
  labor: (projectId: number) => http.get<LaborImportDto[]>(`/api/projects/${projectId}/labor-costs`),
  importLabor: (projectId: number, i: { fiscalPeriodId: number; hrOnlineBatchRef: string; employeeCount: number; amount: number }) =>
    http.post<LaborImportDto[]>(`/api/projects/${projectId}/labor-costs`, i),
};

export const expenseApi = {
  list: (p: ListParams) => http.get<PagedResult<ExpenseRequestListItem>>('/api/expense-requests', p),
  get: (id: number) => http.get<ExpenseRequestDetail>(`/api/expense-requests/${id}`),
  create: (i: ExpenseRequestInput) => http.post<ExpenseRequestDetail>('/api/expense-requests', i),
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
