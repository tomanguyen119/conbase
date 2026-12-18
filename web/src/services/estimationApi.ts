import { http } from './http';
import type { ListParams, PagedResult } from '../types/api';
import type {
  BoqBatchInput, BoqBatchResult, BoqCompareResult, BoqSheet, EstimateFileDetail, EstimateFileInput, EstimateFileListItem, EstimateTypeDto, EstimateTypeInput,
  TakeoffDto, TakeoffLineInput, TakeoffSaveResult,
} from '../types/estimation';

/** Estimate dossiers (hồ sơ dự toán) – types, variants, versions. Every call is checked again on the server (permission + project scope). */
export const estimateFileApi = {
  types: () => http.get<EstimateTypeDto[]>('/api/estimate-files/types'),
  updateType: (fileType: string, i: EstimateTypeInput) => http.put<EstimateTypeDto[]>(`/api/estimate-files/types/${fileType}`, i),
  list: (p: ListParams) => http.get<PagedResult<EstimateFileListItem>>('/api/estimate-files', p),
  get: (id: number) => http.get<EstimateFileDetail>(`/api/estimate-files/${id}`),
  create: (i: EstimateFileInput) => http.post<EstimateFileDetail>('/api/estimate-files', i),
  update: (id: number, i: EstimateFileInput) => http.put<EstimateFileDetail>(`/api/estimate-files/${id}`, i),
  archive: (id: number) => http.post<EstimateFileDetail>(`/api/estimate-files/${id}/archive`),
  restore: (id: number) => http.post<EstimateFileDetail>(`/api/estimate-files/${id}/restore`),
  addVariant: (id: number, i: { variantCode: string; variantName: string | null; copyFromBoqId: number | null }) => http.post<EstimateFileDetail>(`/api/estimate-files/${id}/variants`, i),
  attach: (id: number, i: { boqId: number; variantCode: string; variantName: string | null }) => http.post<EstimateFileDetail>(`/api/estimate-files/${id}/attach`, i),
};

/** The estimate sheet of one BOQ version: paged lines, batch save with the content revision, takeoff, comparison, Excel. */
export const boqSheetApi = {
  sheet: (boqId: number, offset = 0, limit = 50_000) => http.get<BoqSheet>(`/api/boqs/${boqId}/sheet`, { offset, limit }),
  saveBatch: (boqId: number, i: BoqBatchInput) => http.post<BoqBatchResult>(`/api/boqs/${boqId}/items/batch`, i),
  takeoff: (boqId: number, itemId: number) => http.get<TakeoffDto>(`/api/boqs/${boqId}/items/${itemId}/takeoff`),
  saveTakeoff: (boqId: number, itemId: number, baseRevision: number, lines: TakeoffLineInput[]) =>
    http.put<TakeoffSaveResult>(`/api/boqs/${boqId}/items/${itemId}/takeoff`, { baseRevision, lines }),
  compare: (boqId: number, otherId: number) => http.get<BoqCompareResult>(`/api/boqs/${boqId}/compare/${otherId}`),
  exportXlsx: (boqId: number, takeoff = true) => http.download(`/api/boqs/${boqId}/export.xlsx`, { takeoff }, `DuToan_${boqId}.xlsx`),
  newVersion: (boqId: number, revisionNote: string | null) => http.post<{ id: number }>(`/api/boqs/${boqId}/versions`, { revisionNote }),
};
