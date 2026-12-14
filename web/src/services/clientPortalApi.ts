import { http } from './http';
import type { PagedResult } from '../types/api';
import type {
  AccessDto, ActivityDto, AcceptanceDto, ApprovalDto, ApprovalInput, ApprovalListItem, AskResult, BimPublicationDto, CandidateDto, ClientDocumentDto, ClientMe,
  ClientOverview, ClientProjectItem, ClientUserCreated, CreateClientUserInput, DecisionInput, FinanceDto, GrantAccessInput, IssueDto, MilestoneDto,
  PasswordResetResult, PhotoDto, PortalAdminDto, ProgressDto, PublicationListItem, PublishInput, ReportDto, ReportInput, ReportListItem, SettingInput,
  ThreadDto, ThreadInput, ThreadListItem, UpdateAccessInput,
} from '../types/clientportal';

const C = (pid: number) => `/api/client-portal/projects/${pid}`;

/**
 * Client (investor) side. A CLIENT account can call only /api/client-portal; every project id is re-checked against its own grants on the server
 * (a project it was not granted answers 404), and only the contractor's publication layer is returned.
 */
export const clientApi = {
  me: () => http.get<ClientMe>('/api/client-portal/me'),
  projects: () => http.get<ClientProjectItem[]>('/api/client-portal/projects'),
  overview: (pid: number) => http.get<ClientOverview>(`${C(pid)}/overview`),
  progress: (pid: number) => http.get<ProgressDto>(`${C(pid)}/progress`),
  milestones: (pid: number) => http.get<MilestoneDto[]>(`${C(pid)}/milestones`),
  acceptances: (pid: number) => http.get<AcceptanceDto[]>(`${C(pid)}/acceptances`),
  finance: (pid: number) => http.get<FinanceDto>(`${C(pid)}/finance`),
  photos: (pid: number, p: { from?: string; to?: string } = {}) => http.get<PhotoDto[]>(`${C(pid)}/photos`, p),
  issues: (pid: number) => http.get<IssueDto[]>(`${C(pid)}/issues`),
  documents: (pid: number, p: { category?: string; search?: string } = {}) => http.get<ClientDocumentDto[]>(`${C(pid)}/documents`, p),
  document: (pid: number, pubId: number) => http.get<ClientDocumentDto>(`${C(pid)}/documents/${pubId}`),
  upload: (pid: number, f: { file: File; title: string; category: string; note?: string }) => {
    const fd = new FormData();
    fd.append('file', f.file); fd.append('title', f.title); fd.append('category', f.category);
    if (f.note) fd.append('note', f.note);
    return http.post<ClientDocumentDto>(`${C(pid)}/documents`, fd);
  },
  fileUrl: (pid: number, pubId: number, version?: number) => `${C(pid)}/files/${pubId}${version ? `?version=${version}` : ''}`,
  download: (pid: number, pubId: number, version?: number, name?: string) =>
    http.download(`${C(pid)}/files/${pubId}`, version ? { version } : undefined, name ?? 'tai-lieu'),
  models: (pid: number) => http.get<BimPublicationDto[]>(`${C(pid)}/models`),
  reports: (pid: number) => http.get<ReportListItem[]>(`${C(pid)}/reports`),
  report: (pid: number, id: number) => http.get<ReportDto>(`${C(pid)}/reports/${id}`),
  threads: (pid: number, status?: string) => http.get<ThreadListItem[]>(`${C(pid)}/threads`, { status }),
  thread: (pid: number, id: number) => http.get<ThreadDto>(`${C(pid)}/threads/${id}`),
  createThread: (pid: number, i: ThreadInput) => http.post<ThreadDto>(`${C(pid)}/threads`, i),
  reply: (pid: number, id: number, body: string) => http.post<ThreadDto>(`${C(pid)}/threads/${id}/messages`, { body }),
  closeThread: (pid: number, id: number) => http.post<ThreadDto>(`${C(pid)}/threads/${id}/close`, null),
  approvals: (pid: number, status?: string) => http.get<ApprovalListItem[]>(`${C(pid)}/approvals`, { status }),
  approval: (pid: number, id: number) => http.get<ApprovalDto>(`${C(pid)}/approvals/${id}`),
  decide: (pid: number, id: number, i: DecisionInput) => http.post<ApprovalDto>(`${C(pid)}/approvals/${id}/decision`, i),
  activity: (pid: number, p: { page?: number; pageSize?: number } = {}) => http.get<PagedResult<ActivityDto>>(`${C(pid)}/activity`, p),
  ask: (pid: number, question: string) => http.post<AskResult>(`${C(pid)}/ask`, { question }),
};

const A = (pid: number) => `/api/projects/${pid}/client-portal`;

/** Contractor side (internal users with cpt.* permissions and project scope): what the client sees is decided here. */
export const portalAdminApi = {
  get: (pid: number) => http.get<PortalAdminDto>(A(pid)),
  saveSetting: (pid: number, i: SettingInput) => http.put<PortalAdminDto>(`${A(pid)}/settings`, i),
  createUser: (pid: number, i: CreateClientUserInput) => http.post<ClientUserCreated>(`${A(pid)}/users`, i),
  resetPassword: (pid: number, uid: number) => http.post<PasswordResetResult>(`${A(pid)}/users/${uid}/reset-password`, null),
  deactivate: (pid: number, uid: number, reason: string) => http.post<PortalAdminDto>(`${A(pid)}/users/${uid}/deactivate`, { reason }),
  grant: (pid: number, i: GrantAccessInput) => http.post<AccessDto>(`${A(pid)}/accesses`, i),
  updateAccess: (pid: number, id: number, i: UpdateAccessInput) => http.put<AccessDto>(`${A(pid)}/accesses/${id}`, i),
  revoke: (pid: number, id: number, reason: string) => http.post<AccessDto>(`${A(pid)}/accesses/${id}/revoke`, { reason }),

  publications: (pid: number, p: { itemType?: string; status?: string; search?: string; page?: number; pageSize?: number } = {}) =>
    http.get<PagedResult<PublicationListItem>>(`${A(pid)}/publications`, p),
  candidates: (pid: number, itemType: string, search?: string) => http.get<CandidateDto[]>(`${A(pid)}/candidates`, { itemType, search }),
  publish: (pid: number, i: PublishInput) => http.post<PublicationListItem>(`${A(pid)}/publications`, i),
  publishVersion: (pid: number, id: number, note?: string) => http.post<PublicationListItem>(`${A(pid)}/publications/${id}/versions`, { note }),
  withdraw: (pid: number, id: number, reason: string) => http.post<PublicationListItem>(`${A(pid)}/publications/${id}/withdraw`, { reason }),

  milestones: (pid: number) => http.get<MilestoneDto[]>(`${A(pid)}/milestones`),
  reports: (pid: number) => http.get<ReportListItem[]>(`${A(pid)}/reports`),
  report: (pid: number, id: number) => http.get<ReportDto>(`${A(pid)}/reports/${id}`),
  createReport: (pid: number, i: ReportInput) => http.post<ReportDto>(`${A(pid)}/reports`, i),
  updateReport: (pid: number, id: number, i: ReportInput) => http.put<ReportDto>(`${A(pid)}/reports/${id}`, i),
  publishReport: (pid: number, id: number) => http.post<ReportDto>(`${A(pid)}/reports/${id}/publish`, null),
  withdrawReport: (pid: number, id: number, reason: string) => http.post<ReportDto>(`${A(pid)}/reports/${id}/withdraw`, { reason }),

  threads: (pid: number, status?: string) => http.get<ThreadListItem[]>(`${A(pid)}/threads`, { status }),
  thread: (pid: number, id: number) => http.get<ThreadDto>(`${A(pid)}/threads/${id}`),
  createThread: (pid: number, i: ThreadInput) => http.post<ThreadDto>(`${A(pid)}/threads`, i),
  reply: (pid: number, id: number, body: string) => http.post<ThreadDto>(`${A(pid)}/threads/${id}/messages`, { body }),
  closeThread: (pid: number, id: number) => http.post<ThreadDto>(`${A(pid)}/threads/${id}/close`, null),

  approvals: (pid: number, status?: string) => http.get<ApprovalListItem[]>(`${A(pid)}/approvals`, { status }),
  approval: (pid: number, id: number) => http.get<ApprovalDto>(`${A(pid)}/approvals/${id}`),
  submit: (pid: number, i: ApprovalInput) => http.post<ApprovalDto>(`${A(pid)}/approvals`, i),
  resubmit: (pid: number, id: number, comment: string, publicationIds?: number[]) =>
    http.post<ApprovalDto>(`${A(pid)}/approvals/${id}/resubmit`, { comment, publicationIds }),
  cancel: (pid: number, id: number, reason: string) => http.post<ApprovalDto>(`${A(pid)}/approvals/${id}/cancel`, { reason }),
  activity: (pid: number, p: { page?: number; pageSize?: number } = {}) => http.get<PagedResult<ActivityDto>>(`${A(pid)}/activity`, p),
};
