import { http } from './http';
import type { PagedResult } from '../types/api';
import type {
  BimModelDetail, BimModelDto, BimModelInput, ElementDetailDto, ElementDto, FiveDDto, FourDDto, GroupBy, MappingChangeDto, MappingCreateResult, MappingDto,
  ModelVersionDto, OrphanDto, QuantityCheckDto, TargetOptionDto, TargetType, VersionCompareDto, ViewpointDto, WbsDependencyDto,
} from '../types/bim';

/** S5 – Digital Twin. The IFC file is processed by a background job; every call is checked server-side (permission, company, project scope). */
export const bimApi = {
  models: (projectId: number) => http.get<PagedResult<BimModelDto>>(`/api/projects/${projectId}/bim/models`, { pageSize: 100 }),
  createModel: (projectId: number, i: BimModelInput) => http.post<BimModelDto>(`/api/projects/${projectId}/bim/models`, i),
  model: (id: number) => http.get<BimModelDetail>(`/api/bim/models/${id}`),
  updateModel: (id: number, i: BimModelInput & { status: string | null }) => http.put<BimModelDto>(`/api/bim/models/${id}`, i),
  upload: (id: number, file: File, changeNote: string | null) => {
    const f = new FormData();
    f.append('file', file, file.name);
    if (changeNote) f.append('changeNote', changeNote);
    return http.post<ModelVersionDto>(`/api/bim/models/${id}/versions`, f);
  },
  retry: (id: number, versionId: number) => http.post<ModelVersionDto>(`/api/bim/models/${id}/versions/${versionId}/retry`, null),
  fileUrl: (id: number, versionId: number) => `/api/bim/models/${id}/versions/${versionId}/file`,
  compare: (id: number, from: number, to: number, change?: string) => http.get<VersionCompareDto>(`/api/bim/models/${id}/compare`, { from, to, change }),

  elements: (id: number, p: { versionId?: number; search?: string; ifcType?: string; storeyId?: number; mapped?: boolean; page?: number; pageSize?: number }) =>
    http.get<PagedResult<ElementDto>>(`/api/bim/models/${id}/elements`, p),
  element: (id: number, globalId: string, versionId?: number) =>
    http.get<ElementDetailDto>(`/api/bim/models/${id}/elements/${encodeURIComponent(globalId)}`, { versionId }),

  viewpoints: (id: number) => http.get<ViewpointDto[]>(`/api/bim/models/${id}/viewpoints`),
  saveViewpoint: (id: number, i: { versionId: number; name: string; camera: string; state: string | null }) => http.post<ViewpointDto>(`/api/bim/models/${id}/viewpoints`, i),
  deleteViewpoint: (id: number, viewpointId: number) => http.del<boolean>(`/api/bim/models/${id}/viewpoints/${viewpointId}`),

  targets: (id: number, type: TargetType, search?: string) => http.get<PagedResult<TargetOptionDto>>(`/api/bim/models/${id}/mapping-targets`, { type, search }),
  map: (modelId: number, globalIds: string[], targetType: TargetType, targetId: number, note: string | null) =>
    http.post<MappingCreateResult>('/api/bim/elements/mappings', { modelId, globalIds, targetType, targetId, note }),
  mappings: (projectId: number, p: { modelId?: number; status?: string; targetType?: string; page?: number; pageSize?: number }) =>
    http.get<PagedResult<MappingDto>>(`/api/projects/${projectId}/bim/mappings`, p),
  orphans: (id: number) => http.get<OrphanDto[]>(`/api/bim/models/${id}/orphans`),
  remap: (mappingId: number, newGlobalId: string, note: string | null) => http.post<MappingDto>(`/api/bim/mappings/${mappingId}/remap`, { newGlobalId, note }),
  remove: (mappingId: number, reason: string) => http.post<boolean>(`/api/bim/mappings/${mappingId}/remove`, { reason }),
  history: (mappingId: number) => http.get<MappingChangeDto[]>(`/api/bim/mappings/${mappingId}/history`),

  progress: (projectId: number, modelId: number, date?: string) => http.get<FourDDto>(`/api/projects/${projectId}/bim/progress`, { modelId, date }),
  cost: (projectId: number, modelId: number, groupBy: GroupBy) => http.get<FiveDDto>(`/api/projects/${projectId}/bim/cost`, { modelId, groupBy }),
  quantityCheck: (id: number) => http.get<QuantityCheckDto>(`/api/bim/models/${id}/quantity-check`),
  dependencies: (projectId: number) => http.get<WbsDependencyDto[]>(`/api/projects/${projectId}/wbs-dependencies`),
  addDependency: (projectId: number, i: { predecessorId: number; successorId: number; dependencyType: string; lagDays: number }) =>
    http.post<WbsDependencyDto>(`/api/projects/${projectId}/wbs-dependencies`, i),
  deleteDependency: (id: number) => http.del<boolean>(`/api/wbs-dependencies/${id}`),
};
