import { http } from './http';
import type { ListParams, PagedResult } from '../types/api';
import type {
  AnomalyScanResult, CostAnomaly, CostIntelligence, FieldIssueDetail, FieldIssueInput, FieldIssueListItem, FieldSummary, ProfitSnapshot, SitePhotoDto,
} from '../types/intelligence';

export interface PhotoUpload { file: Blob; fileName: string; stage: 'BEFORE' | 'AFTER' | 'GENERAL'; caption?: string | null; takenAt?: string | null; latitude?: number | null; longitude?: number | null; clientRequestId?: string | null }

export function photoForm(p: PhotoUpload): FormData {
  const f = new FormData();
  f.append('file', p.file, p.fileName);
  f.append('stage', p.stage);
  if (p.caption) f.append('caption', p.caption);
  if (p.takenAt) f.append('takenAt', p.takenAt);
  if (p.latitude != null && p.longitude != null) { f.append('latitude', String(p.latitude)); f.append('longitude', String(p.longitude)); }
  if (p.clientRequestId) f.append('clientRequestId', p.clientRequestId);
  return f;
}

export const fieldApi = {
  list: (projectId: number, p: ListParams & { type?: string; severity?: string; mine?: boolean; overdue?: boolean }) =>
    http.get<PagedResult<FieldIssueListItem>>(`/api/projects/${projectId}/field-issues`, p),
  summary: (projectId: number) => http.get<FieldSummary>(`/api/projects/${projectId}/field-intelligence`),
  get: (id: number) => http.get<FieldIssueDetail>(`/api/field-issues/${id}`),
  create: (projectId: number, i: FieldIssueInput) => http.post<FieldIssueDetail>(`/api/projects/${projectId}/field-issues`, i),
  update: (id: number, i: FieldIssueInput) => http.put<FieldIssueDetail>(`/api/field-issues/${id}`, i),
  start: (id: number, rowVersion: string) => http.post<FieldIssueDetail>(`/api/field-issues/${id}/start`, { note: null, rowVersion }),
  resolve: (id: number, resolution: string, rootCause: string | null, rowVersion: string) =>
    http.post<FieldIssueDetail>(`/api/field-issues/${id}/resolve`, { resolution, rootCause, rowVersion }),
  verify: (id: number, note: string | null, rowVersion: string) => http.post<FieldIssueDetail>(`/api/field-issues/${id}/verify`, { note, rowVersion }),
  return: (id: number, note: string, rowVersion: string) => http.post<FieldIssueDetail>(`/api/field-issues/${id}/return`, { note, rowVersion }),
  cancel: (id: number, note: string, rowVersion: string) => http.post<FieldIssueDetail>(`/api/field-issues/${id}/cancel`, { note, rowVersion }),
  addPhoto: (issueId: number, p: PhotoUpload) => http.post<SitePhotoDto>(`/api/field-issues/${issueId}/photos`, photoForm(p)),
  photoUrl: (photoId: number) => `/api/site-photos/${photoId}/file`,
  downloadPhoto: (photoId: number, name: string) => http.download(`/api/site-photos/${photoId}/file`, undefined, name),
};

export const costIntelApi = {
  get: (projectId: number) => http.get<CostIntelligence>(`/api/projects/${projectId}/cost-intelligence`),
  snapshots: (projectId: number) => http.get<ProfitSnapshot[]>(`/api/projects/${projectId}/profit-snapshots`),
  snapshot: (projectId: number) => http.post<ProfitSnapshot>(`/api/projects/${projectId}/profit-snapshots`),
  anomalies: (projectId: number, p: ListParams & { rule?: string }) => http.get<PagedResult<CostAnomaly>>(`/api/projects/${projectId}/cost-anomalies`, p),
  scan: (projectId: number) => http.post<AnomalyScanResult>(`/api/projects/${projectId}/cost-anomalies/scan`),
  decide: (id: number, status: 'ACKNOWLEDGED' | 'RESOLVED' | 'DISMISSED', note: string | null, rowVersion: string) =>
    http.post<CostAnomaly>(`/api/cost-anomalies/${id}/status`, { status, note, rowVersion }),
};
