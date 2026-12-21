import { http } from './http';
import type { HoldPointCheck, HoldPointStatus, ItpEnforcement, ItpPlanDto, ItpPlanInput, ItpPlanListItem, ItpSettingsDto, NcrSuggestion } from '../types/quality';

/** D6-05 (V127): ITP / hold points – /api/quality/itp. */
export const itpApi = {
  plans: (projectId?: number | null) => http.get<ItpPlanListItem[]>('/api/quality/itp/plans', { projectId: projectId ?? undefined }),
  plan: (id: number) => http.get<ItpPlanDto>(`/api/quality/itp/plans/${id}`),
  create: (i: ItpPlanInput) => http.post<ItpPlanDto>('/api/quality/itp/plans', i),
  update: (id: number, i: ItpPlanInput) => http.put<ItpPlanDto>(`/api/quality/itp/plans/${id}`, i),
  activate: (id: number, rowVersion: string) => http.post<ItpPlanDto>(`/api/quality/itp/plans/${id}/activate`, { rowVersion }),
  deactivate: (id: number, rowVersion: string) => http.post<ItpPlanDto>(`/api/quality/itp/plans/${id}/deactivate`, { rowVersion }),
  remove: (id: number, rowVersion: string) => http.del<boolean>(`/api/quality/itp/plans/${id}?rowVersion=${encodeURIComponent(rowVersion)}`),
  status: (projectId: number, wbsItemId?: number | null) => http.get<HoldPointStatus[]>(`/api/quality/itp/projects/${projectId}/status`, { wbsItemId: wbsItemId ?? undefined }),
  checkProgress: (projectId: number, wbsItemId: number, progressPercent: number, progressEntryId?: number | null) =>
    http.get<HoldPointCheck>(`/api/quality/itp/projects/${projectId}/check-progress`, { wbsItemId, progressPercent, progressEntryId: progressEntryId ?? undefined }),
  ncrSuggestion: (inspectionId: number) => http.get<NcrSuggestion>(`/api/quality/itp/inspections/${inspectionId}/ncr-suggestion`),
  settings: () => http.get<ItpSettingsDto>('/api/quality/itp/settings'),
  saveSettings: (itpEnforcement: ItpEnforcement) => http.put<ItpSettingsDto>('/api/quality/itp/settings', { itpEnforcement }),
};
