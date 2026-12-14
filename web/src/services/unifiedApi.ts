import { http } from './http';
import type { PagedResult } from '../types/api';
import type {
  AutonomyPolicyDto, AutonomyPolicyInput, Ceo360Dto, CommandLogItem, CommandResult, EffectiveLevel, PortfolioQuery, PortfolioRiskDto, Project360Dto,
  RecommendationDecisionInput, RecommendationDto, RiskQueueDto, RiskTrendPoint, UnifiedInstallResult, VisibleAssessment,
} from '../types/unified';

const B = '/api/intelligence';

/** S9 – Unified Intelligence. Read / navigate only (the command box never writes); permission, scope and visible risk domains are enforced server-side. */
export const unifiedApi = {
  ceo: () => http.get<Ceo360Dto>(`${B}/ceo`),
  portfolio: (q: PortfolioQuery = {}) => http.get<PortfolioRiskDto>(`${B}/portfolio-risk`, { ...q }),
  overview: (projectId: number) => http.get<Project360Dto>(`${B}/projects/${projectId}/overview`),
  risk: (projectId: number) => http.get<VisibleAssessment>(`${B}/projects/${projectId}/risk`),
  refresh: (projectId: number) => http.post<VisibleAssessment>(`${B}/projects/${projectId}/risk/refresh`, null),
  trend: (projectId: number) => http.get<RiskTrendPoint[]>(`${B}/projects/${projectId}/trend`),
  recommendations: (p: { projectId?: number; status?: string; severity?: string; search?: string; page?: number; pageSize?: number } = {}) =>
    http.get<PagedResult<RecommendationDto>>(`${B}/recommendations`, p),
  decide: (id: number, i: RecommendationDecisionInput) => http.post<RecommendationDto>(`${B}/recommendations/${id}/decision`, i),
  command: (text: string, projectId?: number | null) => http.post<CommandResult>(`${B}/command`, { text, projectId: projectId ?? null }),
  history: () => http.get<CommandLogItem[]>(`${B}/command/history`),
  examples: () => http.get<string[]>(`${B}/command/examples`),
  queue: () => http.get<RiskQueueDto>(`${B}/queue`),
  requeue: (id: number) => http.post<boolean>(`${B}/queue/${id}/requeue`, null),
  installAgent: () => http.post<UnifiedInstallResult>(`${B}/agent/install`, null),
};

export const autonomyApi = {
  list: (includeInactive = false) => http.get<AutonomyPolicyDto[]>('/api/ai/autonomy-policies', { includeInactive }),
  domains: () => http.get<string[]>('/api/ai/autonomy-policies/domains'),
  create: (i: AutonomyPolicyInput) => http.post<AutonomyPolicyDto>('/api/ai/autonomy-policies', i),
  update: (id: number, i: AutonomyPolicyInput) => http.put<AutonomyPolicyDto>(`/api/ai/autonomy-policies/${id}`, i),
  deactivate: (id: number, rowVersion?: string) => http.post<AutonomyPolicyDto>(`/api/ai/autonomy-policies/${id}/deactivate`, { rowVersion: rowVersion ?? null }),
  effective: (agentId: number, toolCode: string) => http.get<EffectiveLevel>('/api/ai/autonomy-policies/effective', { agentId, toolCode }),
};
