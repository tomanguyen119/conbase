/** General ledger (V053): TT99 chart of accounts, automatic posting from documents, journal, trial balance, account ledger. */
export interface GlSettingDto {
  companyId: number; regime: string; enabled: boolean; startDate: string | null; enabledAt: string | null; enabledByName: string | null; lastRunAt: string | null;
  accountCount: number; mappedRoles: number; totalRoles: number; entryCount: number; issueCount: number; rowVersion: string | null;
  canView: boolean; canManage: boolean; canSetup: boolean;
}
export interface GlAccountDto {
  id: number; code: string; name: string; parentCode: string | null; nature: string; isPostable: boolean; isActive: boolean; isSystem: boolean;
  trackPartner: boolean; trackProject: boolean; note: string | null; used: boolean; rowVersion: string | null;
}
export interface GlAccountInput { code?: string | null; name: string; nature: string; isActive: boolean; trackPartner: boolean; trackProject: boolean; note: string | null; rowVersion?: string | null }
export interface GlRoleDto { roleCode: string; label: string; defaultAccount: string; accountId: number | null; accountCode: string | null; accountName: string | null; valid: boolean }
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
}
export interface GlEntryDetail {
  id: number; entryNo: string; entryDate: string; kind: string; sourceType: string | null; sourceId: number | null; sourceKey: string | null; sourceNo: string | null;
  description: string; totalAmount: number; reversesId: number | null; reversesNo: string | null; reversedById: number | null; reversedByNo: string | null;
  createdAt: string; createdByName: string | null; lines: GlLineDto[]; canReverse: boolean;
}
export interface GlLineInput { accountId: number; debit: number; credit: number; partnerId?: number | null; projectId?: number | null; bankAccountId?: number | null; description?: string | null }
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
