import { http } from './http';
import type {
  BenchmarkProfileInput, CompareRequest, CompareResult, ComparisonDetail, ComparisonListItem, ConsentDto, ConsentInput, CostRiskResult, DataSetDto,
  DefinitionCatalog, ProfileDto, ProjectBenchmarkDto, RankingResult, SupplierRanking,
} from '../types/benchmark';

/** S6 – Project Benchmark. Every call is re-checked server-side (permission, company, project scope, metric group rights, sample thresholds). */
export const benchmarkApi = {
  definitions: () => http.get<DefinitionCatalog>('/api/benchmark/definitions'),
  compare: (r: CompareRequest) => http.post<CompareResult>('/api/benchmark/compare', r),
  project: (projectId: number) => http.get<ProjectBenchmarkDto>(`/api/projects/${projectId}/benchmark`),
  profile: (projectId: number) => http.get<ProfileDto>(`/api/projects/${projectId}/benchmark-profile`),
  updateProfile: (projectId: number, i: BenchmarkProfileInput) => http.put<ProfileDto>(`/api/projects/${projectId}/benchmark-profile`, i),
  dataSets: () => http.get<DataSetDto[]>('/api/benchmark/datasets'),
  compute: () => http.post<DataSetDto>('/api/benchmark/datasets', null),
  ranking: (metric: string) => http.get<RankingResult>('/api/benchmark/ranking', { metric }),
  costRisk: () => http.get<CostRiskResult>('/api/benchmark/cost-risk'),
  suppliers: () => http.get<SupplierRanking>('/api/benchmark/suppliers'),
  comparisons: (p: { projectId?: number; includeArchived?: boolean } = {}) => http.get<ComparisonListItem[]>('/api/benchmark/comparisons', p),
  saveComparison: (title: string, criteria: CompareRequest) => http.post<ComparisonDetail>('/api/benchmark/comparisons', { title, criteria }),
  comparison: (id: number) => http.get<ComparisonDetail>(`/api/benchmark/comparisons/${id}`),
  archiveComparison: (id: number) => http.post<ComparisonListItem>(`/api/benchmark/comparisons/${id}/archive`, null),
  consent: () => http.get<ConsentDto>('/api/benchmark/consent'),
  setConsent: (i: ConsentInput) => http.put<ConsentDto>('/api/benchmark/consent', i),
};
