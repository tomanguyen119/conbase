import { http } from './http';
import type { ListParams, PagedResult } from '../types/api';
import type {
  AiBudget, AiProvider, AiProviderInput, AiStatus, BoardDetail, ConversationDetail, ConversationListItem, DashboardListItem, DataSourceDto, Proposal,
  ProviderTestResult, QueryResult, QuerySpec, ReportDetail, ReportInput, ReportListItem, ShareInput, ShareTargets, UsageReport, WidgetData, WidgetInput,
  WidgetPosition,
} from '../types/analytics';

export const analyticsApi = {
  sources: () => http.get<DataSourceDto[]>('/api/analytics/sources'),
  query: (sourceCode: string, query: QuerySpec) => http.post<QueryResult>('/api/analytics/query', { sourceCode, query }),
  shareTargets: (search?: string) => http.get<ShareTargets>('/api/analytics/share-targets', { search }),
};

export const reportApi = {
  list: (p: ListParams) => http.get<PagedResult<ReportListItem>>('/api/reports', p),
  get: (id: number) => http.get<ReportDetail>(`/api/reports/${id}`),
  create: (i: ReportInput) => http.post<ReportDetail>('/api/reports', i),
  update: (id: number, i: ReportInput) => http.put<ReportDetail>(`/api/reports/${id}`, i),
  remove: (id: number) => http.del<boolean>(`/api/reports/${id}`),
  run: (id: number) => http.post<QueryResult>(`/api/reports/${id}/run`),
  share: (id: number, shares: ShareInput[]) => http.put<ReportDetail>(`/api/reports/${id}/shares`, shares),
  export: (id: number, format: 'xlsx' | 'csv') => http.download(`/api/reports/${id}/export`, { format }, `BaoCao_${id}.${format}`),
};

export const boardApi = {
  list: (p: ListParams) => http.get<PagedResult<DashboardListItem>>('/api/dashboards', p),
  get: (id: number) => http.get<BoardDetail>(`/api/dashboards/${id}`),
  create: (i: { dashboardName: string; description: string | null; isShared: boolean }) => http.post<BoardDetail>('/api/dashboards', i),
  update: (id: number, i: { dashboardName: string; description: string | null; isShared: boolean; rowVersion: string }) => http.put<BoardDetail>(`/api/dashboards/${id}`, i),
  remove: (id: number) => http.del<boolean>(`/api/dashboards/${id}`),
  addWidget: (id: number, w: WidgetInput) => http.post<BoardDetail>(`/api/dashboards/${id}/widgets`, w),
  updateWidget: (id: number, wid: number, w: WidgetInput) => http.put<BoardDetail>(`/api/dashboards/${id}/widgets/${wid}`, w),
  removeWidget: (id: number, wid: number) => http.del<BoardDetail>(`/api/dashboards/${id}/widgets/${wid}`),
  data: (id: number, wid: number) => http.get<WidgetData>(`/api/dashboards/${id}/widgets/${wid}/data`),
  layout: (id: number, positions: WidgetPosition[]) => http.put<BoardDetail>(`/api/dashboards/${id}/layout`, positions),
  share: (id: number, shares: ShareInput[]) => http.put<BoardDetail>(`/api/dashboards/${id}/shares`, shares),
};

export const aiApi = {
  status: () => http.get<AiStatus>('/api/ai/status'),
  chat: (i: { conversationId: number | null; message: string; agentType?: string }) => http.post<ConversationDetail>('/api/ai/chat', i),
  conversations: () => http.get<ConversationListItem[]>('/api/ai/conversations'),
  conversation: (id: number) => http.get<ConversationDetail>(`/api/ai/conversations/${id}`),
  removeConversation: (id: number) => http.del<boolean>(`/api/ai/conversations/${id}`),
  proposals: (p: ListParams) => http.get<PagedResult<Proposal>>('/api/ai/proposals', p),
  confirm: (id: number) => http.post<Proposal>(`/api/ai/proposals/${id}/confirm`),
  reject: (id: number, reason: string | null) => http.post<Proposal>(`/api/ai/proposals/${id}/reject`, { reason }),
};

export const aiAdminApi = {
  providers: () => http.get<AiProvider[]>('/api/ai/admin/providers'),
  createProvider: (i: AiProviderInput) => http.post<AiProvider>('/api/ai/admin/providers', i),
  updateProvider: (id: number, i: AiProviderInput) => http.put<AiProvider>(`/api/ai/admin/providers/${id}`, i),
  removeProvider: (id: number) => http.del<boolean>(`/api/ai/admin/providers/${id}`),
  testProvider: (id: number) => http.post<ProviderTestResult>(`/api/ai/admin/providers/${id}/test`),
  budgets: () => http.get<AiBudget[]>('/api/ai/admin/budgets'),
  setBudget: (period: string, i: { tokenLimit: number | null; costLimit: number | null }) => http.put<AiBudget>(`/api/ai/admin/budgets/${period}`, i),
  usage: (from?: string, to?: string) => http.get<UsageReport>('/api/ai/admin/usage', { from, to }),
};
