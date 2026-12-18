import { http } from './http';
import type {
  AuditLogDto, BranchDto, DashboardSummary, DocumentDetail, DocumentListItem, InstanceDetail, ListParams, LookupItem, Me, NotificationItem,
  PagedResult, PartnerDetail, PartnerInput, PartnerListItem, PermissionDto, ProjectDetail, ProjectInput, ProjectListItem, RoleDetail, RoleDto,
  TaskListItem, UserDetail, UserListItem, BulkActResult,
} from '../types/api';
import type { LoginResponse, SiteInfo } from '../types/security';
import type { UserPick } from '../types/platform';

export const authApi = {
  /** The enterprise is taken from the link (host name) by the server: no enterprise code is sent. */
  login: (userName: string, password: string) => http.post<LoginResponse>('/api/auth/login', { userName, password }),
  site: () => http.get<SiteInfo>('/api/auth/site'),
  /** The refresh cookie is sent automatically and cleared by the server. */
  logout: () => http.post<boolean>('/api/auth/logout', {}),
  me: () => http.get<Me>('/api/auth/me'),
  changePassword: (currentPassword: string, newPassword: string) => http.post<boolean>('/api/auth/change-password', { currentPassword, newPassword }),
};

export const dashboardApi = { summary: () => http.get<DashboardSummary>('/api/dashboard/summary') };

export const projectApi = {
  list: (p: ListParams) => http.get<PagedResult<ProjectListItem>>('/api/projects', p),
  get: (id: number) => http.get<ProjectDetail>(`/api/projects/${id}`),
  create: (i: ProjectInput) => http.post<ProjectDetail>('/api/projects', i),
  update: (id: number, i: ProjectInput) => http.put<ProjectDetail>(`/api/projects/${id}`, i),
  remove: (id: number) => http.del<boolean>(`/api/projects/${id}`),
  submitActivation: (id: number) => http.post<number>(`/api/projects/${id}/submit-activation`),
  changeStatus: (id: number, status: string, reason: string | null) => http.post<ProjectDetail>(`/api/projects/${id}/status`, { status, reason }),
  addMember: (id: number, m: { userId: number; projectRole: string; fromDate: string | null; toDate: string | null }) => http.post<ProjectDetail>(`/api/projects/${id}/members`, m),
  removeMember: (id: number, memberId: number) => http.del<boolean>(`/api/projects/${id}/members/${memberId}`),
  setInvestorContract: (id: number, contractId: number | null) => http.put<ProjectDetail>(`/api/projects/${id}/investor-contract`, { contractId }),
  export: (p: ListParams) => http.download('/api/projects/export', p, 'projects.xlsx'),
};

export const partnerApi = {
  list: (p: ListParams) => http.get<PagedResult<PartnerListItem>>('/api/partners', p),
  get: (id: number) => http.get<PartnerDetail>(`/api/partners/${id}`),
  create: (i: PartnerInput) => http.post<PartnerDetail>('/api/partners', i),
  update: (id: number, i: PartnerInput) => http.put<PartnerDetail>(`/api/partners/${id}`, i),
  addContact: (id: number, c: { fullName: string; position: string | null; phone: string | null; email: string | null; isPrimary: boolean }) => http.post<PartnerDetail>(`/api/partners/${id}/contacts`, c),
  removeContact: (id: number, contactId: number) => http.del<boolean>(`/api/partners/${id}/contacts/${contactId}`),
  addBank: (id: number, b: { bankName: string; bankBranch: string | null; accountNo: string; accountName: string; isDefault: boolean }) => http.post<PartnerDetail>(`/api/partners/${id}/bank-accounts`, b),
  export: (p: ListParams) => http.download('/api/partners/export', p, 'partners.xlsx'),
};

export const workflowApi = {
  tasks: (p: ListParams) => http.get<PagedResult<TaskListItem>>('/api/workflow/tasks', p),
  act: (taskId: number, action: string, comment: string | null, delegateToUserId?: number | null) => http.post<InstanceDetail>(`/api/workflow/tasks/${taskId}/act`, { action, comment, delegateToUserId: delegateToUserId ?? null }),
  instance: (id: number) => http.get<InstanceDetail>(`/api/workflow/instances/${id}`),
  forDocument: (type: string, id: number) => http.get<InstanceDetail | null>(`/api/workflow/documents/${type}/${id}`),
  cancel: (id: number, comment: string | null) => http.post<boolean>(`/api/workflow/instances/${id}/cancel`, { comment }),
  /** V093: bulk APPROVE / REJECT (REJECT needs a comment); each task is decided independently. */
  bulkAct: (taskIds: number[], action: 'APPROVE' | 'REJECT', comment: string | null) => http.post<BulkActResult>('/api/workflow/tasks/bulk-act', { taskIds, action, comment }),
  documentTypes: () => http.get<string[]>('/api/workflow/document-types'),
};

export const documentApi = {
  list: (p: ListParams) => http.get<PagedResult<DocumentListItem>>('/api/documents', p),
  get: (id: number) => http.get<DocumentDetail>(`/api/documents/${id}`),
  upload: (form: FormData) => http.post<DocumentDetail>('/api/documents', form),
  newVersion: (id: number, form: FormData) => http.post<DocumentDetail>(`/api/documents/${id}/versions`, form),
  download: (id: number, version?: number) => http.download(`/api/documents/${id}/download`, version ? { version } : undefined),
};

export const notificationApi = {
  list: (p: ListParams & { unreadOnly?: boolean }) => http.get<PagedResult<NotificationItem>>('/api/notifications', p),
  markAllRead: () => http.post<number>('/api/notifications/read'),
  markRead: (id: number) => http.post<number>(`/api/notifications/${id}/read`),
};

export const lookupApi = {
  get: (type: string) => http.get<LookupItem[]>(`/api/lookups/${type}`),
  currencies: () => http.get<LookupItem[]>('/api/lookups/currencies'),
  countries: () => http.get<LookupItem[]>('/api/lookups/countries'),
  /** Internal staff of the current company for assignee pickers. */
  staff: (search?: string) => http.get<UserPick[]>('/api/lookups/staff', { search }),
  branches: () => http.get<BranchDto[]>('/api/admin/branches'),
};

export const adminApi = {
  users: (p: ListParams) => http.get<PagedResult<UserListItem>>('/api/admin/users', p),
  user: (id: number) => http.get<UserDetail>(`/api/admin/users/${id}`),
  resetPassword: (id: number, newPassword: string) => http.post<boolean>(`/api/admin/users/${id}/reset-password`, { newPassword }),
  assignRole: (id: number, i: { roleId: number; scopeType: string; companyId: number | null; branchId: number | null; departmentId: number | null; projectId: number | null; validFrom: string | null; validTo: string | null }) =>
    http.post<unknown>(`/api/admin/users/${id}/roles`, i),
  removeAssignment: (assignmentId: number) => http.del<boolean>(`/api/admin/users/role-assignments/${assignmentId}`),
  departments: () => http.get<{ id: number; departmentCode: string; departmentName: string }[]>('/api/admin/departments'),
  lockUser: (id: number) => http.post<boolean>(`/api/admin/users/${id}/lock`),
  unlockUser: (id: number) => http.post<boolean>(`/api/admin/users/${id}/unlock`),
  createUser: (i: { userName: string; fullName: string; email: string; phone: string | null; password: string; userType: string; partnerId: null; departmentId: null; hrOnlineEmployeeRef: string | null; companyIds: number[] }) => http.post<unknown>('/api/admin/users', i),
  roles: () => http.get<RoleDto[]>('/api/admin/roles'),
  role: (id: number) => http.get<RoleDetail>(`/api/admin/roles/${id}`),
  saveRole: (id: number | null, i: { roleCode: string; roleName: string; description: string | null; permissions: string[] }) =>
    id ? http.put<RoleDetail>(`/api/admin/roles/${id}`, i) : http.post<RoleDetail>('/api/admin/roles', i),
  permissions: () => http.get<PermissionDto[]>('/api/admin/roles/permissions'),
  audit: (p: ListParams) => http.get<PagedResult<AuditLogDto>>('/api/admin/audit-logs', p),
};

/** The signed-in user's own preferences (the server takes tenant and user from the session). */
export const preferenceApi = {
  get: (key: string) => http.get<{ key: string; value: unknown; updatedAt: string | null }>(`/api/me/preferences/${encodeURIComponent(key)}`),
  save: (key: string, value: unknown) => http.put<{ key: string; value: unknown; updatedAt: string | null }>(`/api/me/preferences/${encodeURIComponent(key)}`, value),
  reset: (key: string) => http.del<boolean>(`/api/me/preferences/${encodeURIComponent(key)}`),
};

/** Web Push on this browser (V095). Tenant and user come from the session; the server checks the push service host and the keys. */
export interface PushDevice { id: number; host: string; userAgent: string | null; createdAt: string; lastSuccessAt: string | null; thisDevice: boolean }
export const pushApi = {
  config: () => http.get<{ enabled: boolean; publicKey: string | null }>('/api/push/config'),
  devices: (endpoint: string | null) => http.post<PushDevice[]>('/api/push/subscriptions/list', { endpoint }),
  subscribe: (s: { endpoint: string; p256dh: string; auth: string; userAgent: string | null }) => http.post<number>('/api/push/subscriptions', s),
  unsubscribe: (endpoint: string) => http.post<boolean>('/api/push/subscriptions/remove', { endpoint }),
  revoke: (id: number) => http.del<boolean>(`/api/push/subscriptions/${id}`),
};
