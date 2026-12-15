import { http } from './http';
import type { ListParams, PagedResult } from '../types/api';
import type {
  GlAccountDto, GlAccountInput, GlAccountLedger, GlEntryDetail, GlEntryInput, GlEntryListItem, GlIssueDto, GlOpeningSuggestion, GlPreview, GlReconItem,
  GlRoleDto, GlRoleInput, GlRunDto, GlSettingDto, GlTrialBalance,
} from '../types/accounting';

/** General ledger (V053). Every call is authorised again on the server (fin.gl.view / fin.gl.manage / fin.gl.setup). */
export const glApi = {
  setting: () => http.get<GlSettingDto>('/api/gl/setting'),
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
};
