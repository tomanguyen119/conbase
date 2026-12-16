/** General ledger (V053): TT99 chart of accounts, automatic posting from documents, journal, trial balance, account ledger. */
export interface GlSettingDto {
  companyId: number; regime: string; enabled: boolean; startDate: string | null; enabledAt: string | null; enabledByName: string | null; lastRunAt: string | null;
  accountCount: number; mappedRoles: number; totalRoles: number; entryCount: number; issueCount: number; rowVersion: string | null;
  canView: boolean; canManage: boolean; canSetup: boolean;
  /** E18: PERPETUAL (kê khai thường xuyên) or PERIODIC (kiểm kê định kỳ – TK 631 at the closing). */
  inventoryMethod: 'PERPETUAL' | 'PERIODIC';
  /** E20: month the fiscal year starts (1 = calendar year). */
  fiscalYearStartMonth: number;
}
export interface GlOptionsInput { inventoryMethod: string; fiscalYearStartMonth: number; rowVersion?: string | null }
export interface GlAccountDto {
  id: number; code: string; name: string; parentCode: string | null; nature: string; isPostable: boolean; isActive: boolean; isSystem: boolean;
  trackPartner: boolean; trackProject: boolean; note: string | null; used: boolean; rowVersion: string | null;
}
export interface GlAccountInput { code?: string | null; name: string; nature: string; isActive: boolean; trackPartner: boolean; trackProject: boolean; note: string | null; rowVersion?: string | null }
export interface GlRoleDto {
  roleCode: string; label: string; defaultAccount: string; accountId: number | null; accountCode: string | null; accountName: string | null; valid: boolean;
  /** POSTING = automatic posting, CLOSING = period-end closing (V054). */
  group: 'POSTING' | 'CLOSING';
}
export interface GlRoleInput { roleCode: string; accountId: number }
export interface GlSourceSummary { sourceType: string; label: string; entries: number; amount: number }
export interface GlAccountTotal { accountCode: string; accountName: string; debit: number; credit: number }
export interface GlReconPart { label: string; amount: number }
export interface GlReconItem { code: string; label: string; subledger: number; ledger: number; note: string; difference: number; explained: GlReconPart[]; unexplained: number }
export interface GlIssue { sourceType: string; sourceId: number; sourceKey: string; sourceNo: string | null; entryDate: string | null; code: string; message: string }
export interface GlPreview {
  startDate: string; entryCount: number; reversalCount: number; totalDebit: number; sources: GlSourceSummary[]; accounts: GlAccountTotal[];
  issueCount: number; issues: GlIssue[]; reconciliation: GlReconItem[]; closedPeriodEntries: number;
}
export interface GlRunDto { id: number; mode: string; startedAt: string; finishedAt: string | null; status: string; entryCount: number; issueCount: number; totalDebit: number; message: string | null; createdByName: string | null }
export interface GlIssueDto { id: number; sourceType: string; sourceId: number; sourceKey: string; sourceNo: string | null; entryDate: string | null; code: string; message: string; firstSeenAt: string; lastSeenAt: string }
export interface GlEntryListItem {
  id: number; entryNo: string; entryDate: string; kind: string; sourceType: string | null; sourceId: number | null; sourceNo: string | null;
  description: string; totalAmount: number; reversed: boolean; accounts: string | null;
}
export interface GlLineDto {
  id: number; lineNo: number; accountId: number; accountCode: string; accountName: string; debit: number; credit: number; partnerId: number | null; partnerName: string | null;
  projectId: number | null; projectCode: string | null; bankAccountId: number | null; bankAccountCode: string | null; description: string | null;
  /** V057: original-currency amount (signed, debit > 0) of a foreign-currency monetary line. */
  currencyCode: string | null; fxAmount: number | null;
}
export interface GlEntryDetail {
  id: number; entryNo: string; entryDate: string; kind: string; sourceType: string | null; sourceId: number | null; sourceKey: string | null; sourceNo: string | null;
  description: string; totalAmount: number; reversesId: number | null; reversesNo: string | null; reversedById: number | null; reversedByNo: string | null;
  createdAt: string; createdByName: string | null; lines: GlLineDto[]; canReverse: boolean;
}
export interface GlLineInput {
  accountId: number; debit: number; credit: number; partnerId?: number | null; projectId?: number | null; bankAccountId?: number | null; description?: string | null;
  /** V057: foreign currency and its positive amount (same side as the VND amount), e.g. the opening balance of a USD account. */
  currencyCode?: string | null; fxAmount?: number | null;
}
export interface GlEntryInput { entryDate: string | null; kind: string; description: string; lines: GlLineInput[] }
export interface GlTrialRow {
  code: string; name: string; level: number; isPostable: boolean; openingDebit: number; openingCredit: number; periodDebit: number; periodCredit: number;
  closingDebit: number; closingCredit: number;
}
export interface GlTrialBalance { from: string; to: string; rows: GlTrialRow[]; total: GlTrialRow; balanced: boolean }
export interface GlLedgerRow {
  entryId: number; entryNo: string; entryDate: string; sourceNo: string | null; description: string; contraAccounts: string | null; debit: number; credit: number;
  partnerName: string | null; projectCode: string | null; balance: number;
}
export interface GlAccountLedger {
  accountCode: string; accountName: string; from: string; to: string; openingBalance: number; periodDebit: number; periodCredit: number; closingBalance: number;
  rows: GlLedgerRow[]; truncated: boolean;
}
export interface GlOpeningSuggestion { asOf: string; lines: GlLineInput[]; note: string }

// ------------------------------------------------------------------ V054: period-end closing and financial statements
export interface GlCogsInput { projectId: number; amount: number }
export interface GlClosingInput {
  from?: string | null; to: string; cogs?: GlCogsInput[] | null; vatOffset: boolean; citAmount?: number | null; carryForward: boolean; note?: string | null;
  confirm?: boolean;
  /** V057: revalue foreign-currency balances at the closing-date rate (default true). */
  revalue?: boolean;
  /** E21: WIP (whole work in progress, default) or RATIO (revenue × planned cost ratio). */
  cogsBasis?: 'WIP' | 'RATIO';
}
export interface GlClosingDto {
  id: number; periodFrom: string; periodTo: string; cogsAmount: number; vatOffsetAmount: number; citAmount: number; profitBeforeTax: number; netProfit: number;
  carryForward: boolean; entryCount: number; status: 'POSTED' | 'CANCELLED'; note: string | null; createdAt: string; createdByName: string | null;
  cancelledAt: string | null; cancelledByName: string | null; cancelReason: string | null; canCancel: boolean;
  /** V057: net exchange difference posted (gain > 0, loss < 0). */
  fxDiffAmount: number;
}
export interface GlClosingProject { projectId: number; projectCode: string; projectName: string; wipBalance: number; revenueInPeriod: number; suggested: number; amount: number;
  /** E21: planned cost / contract value, when known. */
  costRatio?: number | null }
export interface GlDraftLineView { accountCode: string; accountName: string; debit: number; credit: number; projectCode: string | null; description: string | null }
export interface GlDraftView { step: string; entryDate: string; description: string; total: number; lines: GlDraftLineView[] }
export interface GlClosingPreview {
  from: string; to: string; lastClosingTo: string | null; projects: GlClosingProject[]; cogs: number; vatIn: number; vatOut: number; vatOffset: number;
  profitBeforeTax: number; suggestedCit: number; cit: number; netProfit: number; canCarryForward: boolean; entries: GlDraftView[]; warnings: string[]; blockers: string[];
  fxDifference: number;
}
export interface GlStatementLine { code: string; name: string; level: number; bold: boolean; current: number; previous: number; source: string | null }
export interface GlStatementCheck { label: string; ok: boolean; detail: string }
export interface GlStatement {
  form: 'B01-DN' | 'B02-DN' | 'B03-DN'; title: string; from: string | null; to: string; previousFrom: string | null; previousTo: string; currentLabel: string;
  previousLabel: string; lines: GlStatementLine[]; checks: GlStatementCheck[]; warnings: string[]; basis: string;
  companyName: string | null; taxCode: string | null; address: string | null;
}

// ---- tax returns (V055)
export type TaxFormCode = '01/GTGT' | 'TNDN_Q' | '03/TNDN';
export type TaxReturnStatus = 'DRAFT' | 'FINAL' | 'CANCELLED';
export interface TaxReturnDto {
  id: number; formCode: TaxFormCode; periodKind: 'M' | 'Q' | 'Y'; periodYear: number; periodNo: number; periodFrom: string; periodTo: string;
  supplementNo: number; status: TaxReturnStatus; taxRate: number | null; payableAmount: number; carryForwardAmount: number; note: string | null;
  createdAt: string; createdByName: string | null; updatedAt: string | null; finalizedAt: string | null; finalizedByName: string | null;
  cancelledAt: string | null; cancelledByName: string | null; cancelReason: string | null; rowVersion: string | null; periodLabel: string; title: string;
}
export interface TaxLine {
  code: string; label: string; level: number; bold: boolean; editable: boolean; isManual: boolean; amount: number; formula: string | null;
  isRate: boolean; memo: boolean; source: string | null;
}
export interface TaxInputRow {
  entryId: number; entryNo: string; entryDate: string; kind: string; sourceType: string | null; sourceNo: string | null; partnerName: string | null;
  partnerTaxCode: string | null; value: number | null; vat: number;
}
export interface TaxOutputRate { vatRateCode: string; amount: number; vatAmount: number; invoices: number }
export interface TaxReturnDetail {
  return: TaxReturnDto; title: string; periodLabel: string; lines: TaxLine[]; checks: GlStatementCheck[]; warnings: string[]; inputs: TaxInputRow[];
  inputsTruncated: boolean; outputs: TaxOutputRate[]; companyName: string; taxCode: string | null; address: string | null; canManage: boolean;
  canFinalize: boolean; canCancel: boolean; canSupplement: boolean; live: boolean;
  /** Supplementary return: changes against the last finalized one (01/KHBS). */
  amendment: TaxAmendment | null;
  /** 01/GTGT: sales lines at the reduced 8 % rate (Phụ lục giảm thuế GTGT). */
  relief: TaxReliefRow[]; reliefTruncated: boolean;
}
export interface TaxAmendmentLine { code: string; label: string; declared: number; adjusted: number; difference: number }
export interface TaxAmendment {
  previousId: number; previousSupplementNo: number; lines: TaxAmendmentLine[]; payableIncrease: number; payableDecrease: number; carryForwardChange: number;
  deadline: string | null; interestUntil: string; lateDays: number; lateInterestEstimate: number; note: string;
}
export interface TaxReliefRow {
  invoiceId: number; invoiceSeries: string | null; invoiceNo: string | null; invoiceDate: string; partnerName: string | null; description: string;
  amount: number; vatAmount: number; reduced: number;
}

// V056: long-term part of short-term B01 lines (presentation only)
export interface GlReclassLine { lineCode: string; name: string; longTermCode: string; longTermName: string; shortTermBalance: number; amount: number; note: string | null }
export interface GlReclassView { asOf: string; lines: GlReclassLine[]; updatedAt: string | null; updatedByName: string | null; canManage: boolean }
export interface GlReclassInput { asOf: string; lines: { lineCode: string; amount: number; note?: string | null }[] }
export interface TaxReturnCreateInput {
  formCode: TaxFormCode; periodKind?: 'M' | 'Q' | 'Y'; year: number; periodNo?: number; supplement?: boolean; taxRate?: number | null;
  values?: Record<string, number | null>; note?: string | null;
}
export interface TaxReturnUpdateInput { taxRate?: number | null; values?: Record<string, number | null>; note?: string | null; rowVersion?: string | null }

// ---- V057 foreign currency
export interface GlCurrencyDto { id: number; code: string; name: string; isBase: boolean }
export interface GlRateDto { id: number; currencyId: number; currencyCode: string; rateDate: string; rate: number; note: string | null; updatedAt: string; updatedByName: string | null }
export interface GlRateInput { currencyCode: string; rateDate: string; rate: number; note?: string | null }
export interface GlFxBalance {
  accountCode: string; partnerName: string | null; bankAccountCode: string | null; currencyCode: string; fxBalance: number; vndBalance: number;
  rate: number | null; rateDate: string | null; revalued: number | null; difference: number | null;
}
export interface GlFxView {
  asOf: string; baseCurrency: string; maxRateAgeDays: number; currencies: GlCurrencyDto[]; rates: GlRateDto[]; balances: GlFxBalance[]; canManage: boolean;
}
