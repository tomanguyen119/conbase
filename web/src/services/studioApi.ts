import { http } from './http';
import type { ListParams, PagedResult } from '../types/api';
import type { FormulaCheck, MeasureInput, MeasureVersion, ModelField, ModelMeasure, QueryLogRow, SemanticModelDto, SemanticQuery, SemanticResult } from '../types/studio';

export const studioApi = {
  model: () => http.get<SemanticModelDto>('/api/studio/model'),
  createMeasure: (i: MeasureInput) => http.post<ModelMeasure>('/api/studio/model/measures', i),
  updateMeasure: (id: number, i: MeasureInput) => http.put<ModelMeasure>(`/api/studio/model/measures/${id}`, i),
  setMeasureStatus: (id: number, active: boolean, rowVersion: string) => http.post<ModelMeasure>(`/api/studio/model/measures/${id}/status`, { active, rowVersion }),
  versions: (id: number) => http.get<MeasureVersion[]>(`/api/studio/model/measures/${id}/versions`),
  checkFormula: (expression: string, measureCode?: string) => http.post<FormulaCheck>('/api/studio/model/formulas/check', { expression, measureCode }),
  setFieldPolicy: (fieldId: number, isSensitive: boolean | null, note?: string) => http.put<ModelField>(`/api/studio/model/fields/${fieldId}/policy`, { isSensitive, note }),
  queryLog: (p: ListParams) => http.get<PagedResult<QueryLogRow>>('/api/studio/model/query-log', p),
  query: (q: SemanticQuery) => http.post<SemanticResult>('/api/studio/query', q),
};
