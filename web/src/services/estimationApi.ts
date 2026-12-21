import { http } from './http';
import { loadSheetPages } from '../modules/estimation/sheetModel';
import type { ListParams, PagedResult } from '../types/api';
import type { NormDto } from '../types/estLibrary';
import type {
  EstimateReviewDto, QsReview,
  AnalysisDraft, AnalysisDraftComponent, AnalysisDto, AnalysisSaveInput, AnalysisSaveResult, BoqPriceSourceDto, CalcTemplateDto, CalcTemplateInput,
  CalcTemplateListItem, CalcTemplateTestInput, CalcTestResult, EstimateCalcInput, EstimateCalcPreview, RepricePreview, RepriceResult,
  BoqBatchInput, BoqBatchResult, BoqCompareResult, BoqSheet, ContractMargin, ContractSourceDto, EstimateFileDetail, EstimateFileInput, EstimateFileListItem, EstimateTypeDto, EstimateTypeInput,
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
  addVariant: (id: number, i: { variantCode: string; variantName: string | null; copyFromBoqId: number | null; fromContractBoqId?: number | null }) => http.post<EstimateFileDetail>(`/api/estimate-files/${id}/variants`, i),
  contractSources: (id: number) => http.get<ContractSourceDto[]>(`/api/estimate-files/${id}/contract-sources`),
  attach: (id: number, i: { boqId: number; variantCode: string; variantName: string | null }) => http.post<EstimateFileDetail>(`/api/estimate-files/${id}/attach`, i),
};

/** The estimate sheet of one BOQ version: paged lines, batch save with the content revision, takeoff, comparison, Excel. */
export const boqSheetApi = {
  sheet: (boqId: number, offset = 0, limit = 50_000) => http.get<BoqSheet>(`/api/boqs/${boqId}/sheet`, { offset, limit }),
  /** Every line, read in pages of the same content revision (D4-02: up to 100 000 lines – see loadSheetPages). */
  sheetAll: (boqId: number) => loadSheetPages((offset, limit) => http.get<BoqSheet>(`/api/boqs/${boqId}/sheet`, { offset, limit })),
  saveBatch: (boqId: number, i: BoqBatchInput) => http.post<BoqBatchResult>(`/api/boqs/${boqId}/items/batch`, i),
  takeoff: (boqId: number, itemId: number) => http.get<TakeoffDto>(`/api/boqs/${boqId}/items/${itemId}/takeoff`),
  saveTakeoff: (boqId: number, itemId: number, baseRevision: number, lines: TakeoffLineInput[]) =>
    http.put<TakeoffSaveResult>(`/api/boqs/${boqId}/items/${itemId}/takeoff`, { baseRevision, lines }),
  compare: (boqId: number, otherId: number) => http.get<BoqCompareResult>(`/api/boqs/${boqId}/compare/${otherId}`),
  /** V080: review state with the approval fingerprint check; submission of a dossier version to the ESTIMATE_VERSION workflow; QS review (read only). */
  review: (boqId: number) => http.get<EstimateReviewDto>(`/api/boqs/${boqId}/review`),
  submitReview: (boqId: number, note: string | null) => http.post<EstimateReviewDto>(`/api/boqs/${boqId}/submit-review`, { note }),
  qsReview: (boqId: number, suggestNorms = true) => http.get<QsReview>(`/api/boqs/${boqId}/qs-review?suggestNorms=${suggestNorms}`),
  exportXlsx: (boqId: number, takeoff = true) => http.download(`/api/boqs/${boqId}/export.xlsx`, { takeoff }, `DuToan_${boqId}.xlsx`),
  contractMargin: (boqId: number) => http.get<ContractMargin>(`/api/boqs/${boqId}/contract-margin`),
  setTargetCost: (boqId: number, targetCost: number | null) => http.put<{ boqId: number; targetCost: number | null }>(`/api/boqs/${boqId}/target-cost`, { targetCost }),
  newVersion: (boqId: number, revisionNote: string | null) => http.post<{ id: number }>(`/api/boqs/${boqId}/versions`, { revisionNote }),
};

/** Unit price analysis of BOQ lines, the price books applied to a BOQ, repricing, calculation preview (V077). Prices are resolved on the server. */
export const analysisApi = {
  get: (boqId: number, itemId: number) => http.get<AnalysisDto>(`/api/boqs/${boqId}/items/${itemId}/analysis`),
  save: (boqId: number, itemId: number, i: AnalysisSaveInput) => http.put<AnalysisSaveResult>(`/api/boqs/${boqId}/items/${itemId}/analysis`, i),
  fromNorm: (boqId: number, itemId: number, normId: number) => http.post<AnalysisDraft>(`/api/boqs/${boqId}/items/${itemId}/analysis/from-norm`, { normId }),
  saveAsNorm: (boqId: number, itemId: number, i: { normSetId: number; normCode: string; workName: string | null; chapter: string | null }) =>
    http.post<NormDto>(`/api/boqs/${boqId}/items/${itemId}/analysis/save-as-norm`, i),
  resourcePrices: (boqId: number, resourceIds: number[]) => http.post<AnalysisDraftComponent[]>(`/api/boqs/${boqId}/resource-prices`, { resourceIds }),
  priceSources: (boqId: number) => http.get<BoqPriceSourceDto[]>(`/api/boqs/${boqId}/price-sources`),
  setPriceSources: (boqId: number, priceSetIds: number[]) => http.put<BoqPriceSourceDto[]>(`/api/boqs/${boqId}/price-sources`, { priceSetIds }),
  repricePreview: (boqId: number) => http.post<RepricePreview>(`/api/boqs/${boqId}/reprice/preview`),
  reprice: (boqId: number, baseRevision: number, itemIds: number[] | null) => http.post<RepriceResult>(`/api/boqs/${boqId}/reprice`, { baseRevision, itemIds }),
  calculatePreview: (boqId: number, i: EstimateCalcInput) => http.post<EstimateCalcPreview>(`/api/boqs/${boqId}/calculate/preview`, i),
};

/** Cost summary templates (mẫu tổng hợp kinh phí): read with est.boq.view, change with est.template.manage – checked on the server. */
export const calcTemplateApi = {
  list: (p: ListParams & { latestOnly?: boolean }) => http.get<PagedResult<CalcTemplateListItem>>('/api/est-calc-templates', p),
  get: (id: number) => http.get<CalcTemplateDto>(`/api/est-calc-templates/${id}`),
  create: (i: CalcTemplateInput) => http.post<CalcTemplateDto>('/api/est-calc-templates', i),
  update: (id: number, i: CalcTemplateInput) => http.put<CalcTemplateDto>(`/api/est-calc-templates/${id}`, i),
  activate: (id: number, rowVersion: string) => http.post<CalcTemplateDto>(`/api/est-calc-templates/${id}/activate`, { rowVersion }),
  retire: (id: number, rowVersion: string) => http.post<CalcTemplateDto>(`/api/est-calc-templates/${id}/retire`, { rowVersion }),
  newVersion: (id: number) => http.post<CalcTemplateDto>(`/api/est-calc-templates/${id}/versions`),
  remove: (id: number, rowVersion: string) => http.del<boolean>(`/api/est-calc-templates/${id}?rowVersion=${encodeURIComponent(rowVersion)}`),
  test: (id: number | null, i: CalcTemplateTestInput) => http.post<CalcTestResult>(id == null ? '/api/est-calc-templates/test' : `/api/est-calc-templates/${id}/test`, i),
};
