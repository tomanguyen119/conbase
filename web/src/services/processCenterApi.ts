import { http } from './http';
import type { DocumentTraceResult, ProcessMap, ProcessModuleView, ProcessStepDetail } from '../types/processCenter';

const q = (projectId?: number | null) => (projectId ? { projectId } : undefined);

/** Business Process Center (read-only): counts and chains come from the server in the caller's permissions and data scope. */
export const processCenterApi = {
  map: (projectId?: number | null) => http.get<ProcessMap>('/api/process-center/map', q(projectId)),
  module: (key: string, projectId?: number | null) => http.get<ProcessModuleView>(`/api/process-center/modules/${encodeURIComponent(key)}`, q(projectId)),
  step: (key: string, projectId?: number | null) => http.get<ProcessStepDetail>(`/api/process-center/steps/${encodeURIComponent(key)}`, q(projectId)),
  trace: (docType: string, id: number) => http.get<DocumentTraceResult>(`/api/process-center/trace/${encodeURIComponent(docType)}/${id}`),
};
