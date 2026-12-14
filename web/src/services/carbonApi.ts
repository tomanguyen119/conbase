import { http } from './http';
import type { PagedResult } from '../types/api';
import type {
  ActivityDetail, ActivityDto, ActivityInput, CarbonCatalog, DashboardDto, EmissionRecordDto, EquipmentFuelDto, FactorDto, FactorInput, InsightDto,
  MaterialOptionInput, MaterialOptionsResult, ReportDto, ReportInput, ReportListItem, SyncResult, TargetDto, TargetInput,
} from '../types/carbon';

export interface ActivityQuery {
  activityType?: string; scope?: number; calcStatus?: string; sourceType?: string; from?: string; to?: string; includeVoid?: boolean; page?: number; pageSize?: number;
}

/** S7 – Sustainability & Carbon. Every call is re-checked server-side (permission, company, project scope, author ≠ verifier). */
export const carbonApi = {
  catalog: () => http.get<CarbonCatalog>('/api/esg/catalog'),
  factors: (p: { activityType?: string; status?: string; search?: string } = {}) => http.get<FactorDto[]>('/api/esg/emission-factors', p),
  factor: (id: number) => http.get<FactorDto>(`/api/esg/emission-factors/${id}`),
  createFactor: (i: FactorInput) => http.post<FactorDto>('/api/esg/emission-factors', i),
  retireFactor: (id: number, reason: string) => http.post<FactorDto>(`/api/esg/emission-factors/${id}/retire`, { reason }),
  verifyFactor: (id: number, documentId: number | null, note?: string) => http.post<FactorDto>(`/api/esg/emission-factors/${id}/verify`, { documentId, note }),

  activities: (projectId: number, q: ActivityQuery = {}) =>
    http.get<PagedResult<ActivityDto>>(`/api/projects/${projectId}/carbon-activities`, q as Record<string, string | number | boolean | undefined>),
  activity: (id: number) => http.get<ActivityDetail>(`/api/carbon-activities/${id}`),
  createActivity: (projectId: number, i: ActivityInput) => http.post<ActivityDetail>(`/api/projects/${projectId}/carbon-activities`, i),
  updateActivity: (id: number, i: ActivityInput) => http.put<ActivityDetail>(`/api/carbon-activities/${id}`, i),
  voidActivity: (id: number, reason: string) => http.post<ActivityDetail>(`/api/carbon-activities/${id}/void`, { reason }),
  verifyActivity: (id: number, note?: string) => http.post<ActivityDetail>(`/api/carbon-activities/${id}/verify`, { note }),
  sync: (projectId: number) => http.post<SyncResult>(`/api/projects/${projectId}/carbon-sync`, null),
  emissions: (projectId: number) => http.get<EmissionRecordDto[]>(`/api/projects/${projectId}/carbon-emissions`),

  projectDashboard: (projectId: number, p: { from?: string; to?: string } = {}) =>
    http.get<DashboardDto>(`/api/projects/${projectId}/sustainability-dashboard`, p),
  dashboard: (p: { from?: string; to?: string; projectId?: number } = {}) => http.get<DashboardDto>('/api/esg/dashboard', p),
  insights: (projectId?: number) => http.get<InsightDto>('/api/esg/insights', { projectId }),
  materialOptions: (options: MaterialOptionInput[]) => http.post<MaterialOptionsResult>('/api/esg/material-options', { options }),

  targets: (p: { projectId?: number; includeArchived?: boolean } = {}) => http.get<TargetDto[]>('/api/esg/targets', p),
  createTarget: (i: TargetInput) => http.post<TargetDto>('/api/esg/targets', i),
  archiveTarget: (id: number) => http.post<TargetDto>(`/api/esg/targets/${id}/archive`, null),
  reports: (p: { projectId?: number; includeArchived?: boolean } = {}) => http.get<ReportListItem[]>('/api/esg/reports', p),
  report: (id: number) => http.get<ReportDto>(`/api/esg/reports/${id}`),
  createReport: (i: ReportInput) => http.post<ReportDto>('/api/esg/reports', i),
  archiveReport: (id: number) => http.post<ReportDto>(`/api/esg/reports/${id}/archive`, null),

  equipment: () => http.get<EquipmentFuelDto[]>('/api/esg/equipment'),
  setFuel: (id: number, fuelType: string | null) => http.put<EquipmentFuelDto>(`/api/esg/equipment/${id}/fuel-type`, { fuelType }),
};
