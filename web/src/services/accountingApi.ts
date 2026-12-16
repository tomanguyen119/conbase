import { http } from './http';
import type { ListParams, PagedResult } from '../types/api';
import type {
  GlAccountDto, GlAccountInput, GlAccountLedger, GlEntryDetail, GlEntryInput, GlEntryListItem, GlIssueDto, GlOpeningSuggestion, GlPreview, GlReconItem,
  GlClosingDto, GlClosingInput, GlOptionsInput, GlClosingPreview, GlFxView, GlRateDto, GlRateInput, GlRoleDto, GlRoleInput, GlRunDto, GlSettingDto, GlReclassInput, GlReclassView, GlStatement, GlTrialBalance, TaxReturnCreateInput,
  TaxReturnDetail, TaxReturnDto, TaxReturnUpdateInput,
} from '../types/accounting';

/** General ledger (V053). Every call is authorised again on the server (fin.gl.view / fin.gl.manage / fin.gl.setup). */
export const glApi = {
  setting: () => http.get<GlSettingDto>('/api/gl/setting'),
  setOptions: (i: GlOptionsInput) => http.put<GlSettingDto>('/api/gl/setting/options', i),
  accounts: () => http.get<GlAccountDto[]>('/api/gl/accounts'),
  seed: () => http.post<number>('/api/gl/accounts/seed', {}),
  createAccount: (i: GlAccountInput) => http.post<GlAccountDto>('/api/gl/accounts', i),
  updateAccount: (id: number, i: GlAccountInput) => http.put<GlAccountDto>(`/api/gl/accounts/${id}`, i),
  roles: () => http.get<GlRoleDto[]>('/api/gl/roles'),
  setRoles: (i: GlRoleInput[]) => http.put<GlRoleDto[]>('/api/gl/roles', i),
  preview: (startDate: string | null) => http.post<GlPreview>('/api/gl/preview', { startDate }),
  enable: (startDate: string | null) => http.post<GlRunDto>('/api/gl/enable', { startDate, confirm: true }),
  disable: () => http.post<GlSettingDto>('/api/gl/disable', {}),
  run: () => http.post<GlRunDto>('/api/gl/run', {}),
  runs: () => http.get<GlRunDto[]>('/api/gl/runs'),
  issues: (p: ListParams) => http.get<PagedResult<GlIssueDto>>('/api/gl/issues', p),
  reconciliation: () => http.get<GlReconItem[]>('/api/gl/reconciliation'),
  entries: (p: ListParams) => http.get<PagedResult<GlEntryListItem>>('/api/gl/entries', p),
  entry: (id: number) => http.get<GlEntryDetail>(`/api/gl/entries/${id}`),
  createEntry: (i: GlEntryInput) => http.post<GlEntryDetail>('/api/gl/entries', i),
  reverse: (id: number, reason: string, date: string | null) => http.post<GlEntryDetail>(`/api/gl/entries/${id}/reverse`, { reason, date }),
  openingSuggestion: () => http.get<GlOpeningSuggestion>('/api/gl/opening-suggestion'),
  trialBalance: (from: string, to: string) => http.get<GlTrialBalance>('/api/gl/reports/trial-balance', { from, to }),
  accountLedger: (accountId: number, from: string, to: string, partnerId?: number | null, projectId?: number | null) =>
    http.get<GlAccountLedger>('/api/gl/reports/account-ledger', { accountId, from, to, partnerId, projectId }),
  // V054: period-end closing (fin.gl.manage) and the financial statements (fin.gl.view)
  closings: () => http.get<GlClosingDto[]>('/api/gl/closings'),
  previewClosing: (i: GlClosingInput) => http.post<GlClosingPreview>('/api/gl/closings/preview', { ...i, confirm: false }),
  close: (i: GlClosingInput) => http.post<GlClosingDto>('/api/gl/closings', { ...i, confirm: true }),
  cancelClosing: (id: number, reason: string) => http.post<GlClosingDto>(`/api/gl/closings/${id}/cancel`, { reason }),
  balanceSheet: (asOf: string) => http.get<GlStatement>('/api/gl/statements/b01', { asOf }),
  reclass: (asOf: string) => http.get<GlReclassView>('/api/gl/statements/b01/reclass', { asOf }),
  saveReclass: (i: GlReclassInput) => http.put<GlReclassView>('/api/gl/statements/b01/reclass', i),
  incomeStatement: (from: string, to: string) => http.get<GlStatement>('/api/gl/statements/b02', { from, to }),
  cashFlow: (from: string, to: string) => http.get<GlStatement>('/api/gl/statements/b03', { from, to }),
  // V057: exchange rates (fin.gl.manage to change) and the ledger's foreign-currency balances
  fx: (asOf?: string | null, currency?: string | null) => http.get<GlFxView>('/api/gl/fx', { asOf: asOf || undefined, currency: currency || undefined }),
  saveRate: (i: GlRateInput) => http.put<GlRateDto>('/api/gl/fx/rates', i),
  deleteRate: (id: number) => http.del<boolean>(`/api/gl/fx/rates/${id}`),
};

export const taxApi = {
  list: (year?: number) => http.get<TaxReturnDto[]>('/api/gl/tax-returns', year ? { year } : undefined),
  get: (id: number) => http.get<TaxReturnDetail>(`/api/gl/tax-returns/${id}`),
  create: (i: TaxReturnCreateInput) => http.post<TaxReturnDetail>('/api/gl/tax-returns', i),
  update: (id: number, i: TaxReturnUpdateInput) => http.put<TaxReturnDetail>(`/api/gl/tax-returns/${id}`, i),
  finalize: (id: number) => http.post<TaxReturnDetail>(`/api/gl/tax-returns/${id}/finalize`, {}),
  cancel: (id: number, reason: string) => http.post<TaxReturnDetail>(`/api/gl/tax-returns/${id}/cancel`, { reason }),
};
