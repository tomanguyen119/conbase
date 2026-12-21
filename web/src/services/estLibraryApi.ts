import { http } from './http';
import type { ListParams, PagedResult } from '../types/api';
import type {
  ImportPreview, ImportResult, LegalDocDto, LegalDocInput, NormCompareResult, NormDto, NormHit, NormInput, NormListItem, NormSetDto, NormSetInput,
  PriceBatchResult, PriceBuildUpDto, PriceBuildUpInput, PriceCompareResult, PriceSetDto, PriceSetInput, PriceUpsert, ResourceDto, ResourceInput, ResourcePriceDto,
} from '../types/estLibrary';

const U = '/api/est-library';
const form = (file: File, createMissingResources: boolean, sheetName?: string) => {
  const f = new FormData();
  f.append('file', file);
  f.append('createMissingResources', String(createMissingResources));
  if (sheetName) f.append('sheetName', sheetName);
  return f;
};
const publishBody = (rowVersion: string, legalOverrideReason?: string | null) => ({ rowVersion, legalOverrideReason: legalOverrideReason ?? null });

/** Estimating library: legal documents, resources, norm books, price books, import, lookup. Permissions and scope are checked again on the server. */
export const estLibraryApi = {
  legalDocs: (p: { search?: string; docKind?: string; asOf?: string }) => http.get<LegalDocDto[]>(`${U}/legal-docs`, p),
  legalDoc: (id: number) => http.get<LegalDocDto>(`${U}/legal-docs/${id}`),
  createLegal: (i: LegalDocInput) => http.post<LegalDocDto>(`${U}/legal-docs`, i),
  updateLegal: (id: number, i: LegalDocInput) => http.put<LegalDocDto>(`${U}/legal-docs/${id}`, i),
  verifyLegal: (id: number, note: string | null, rowVersion: string) => http.post<LegalDocDto>(`${U}/legal-docs/${id}/verify`, { note, rowVersion }),
  deleteLegal: (id: number) => http.del<boolean>(`${U}/legal-docs/${id}`),

  resources: (p: ListParams) => http.get<PagedResult<ResourceDto>>(`${U}/resources`, p),
  resource: (id: number) => http.get<ResourceDto>(`${U}/resources/${id}`),
  createResource: (i: ResourceInput) => http.post<ResourceDto>(`${U}/resources`, i),
  updateResource: (id: number, i: ResourceInput) => http.put<ResourceDto>(`${U}/resources/${id}`, i),
  deleteResource: (id: number) => http.del<boolean>(`${U}/resources/${id}`),

  normSets: (p: ListParams) => http.get<PagedResult<NormSetDto>>(`${U}/norm-sets`, p),
  normSet: (id: number) => http.get<NormSetDto>(`${U}/norm-sets/${id}`),
  createNormSet: (i: NormSetInput) => http.post<NormSetDto>(`${U}/norm-sets`, i),
  updateNormSet: (id: number, i: NormSetInput) => http.put<NormSetDto>(`${U}/norm-sets/${id}`, i),
  publishNormSet: (id: number, rowVersion: string, reason?: string | null) => http.post<NormSetDto>(`${U}/norm-sets/${id}/publish`, publishBody(rowVersion, reason)),
  retireNormSet: (id: number, rowVersion: string) => http.post<NormSetDto>(`${U}/norm-sets/${id}/retire`, publishBody(rowVersion)),
  deleteNormSet: (id: number) => http.del<boolean>(`${U}/norm-sets/${id}`),
  norms: (setId: number, p: ListParams) => http.get<PagedResult<NormListItem>>(`${U}/norm-sets/${setId}/norms`, p),
  chapters: (setId: number) => http.get<string[]>(`${U}/norm-sets/${setId}/chapters`),
  norm: (id: number) => http.get<NormDto>(`${U}/norms/${id}`),
  createNorm: (setId: number, i: NormInput) => http.post<NormDto>(`${U}/norm-sets/${setId}/norms`, i),
  updateNorm: (id: number, i: NormInput) => http.put<NormDto>(`${U}/norms/${id}`, i),
  deleteNorm: (id: number) => http.del<boolean>(`${U}/norms/${id}`),
  search: (q: string, sets: number[], includeDraft: boolean, limit = 50) =>
    http.get<NormHit[]>(`${U}/norms/search`, { q, sets: sets.length ? sets.join(',') : undefined, includeDraft, limit }),
  compareNorm: (code: string) => http.get<NormCompareResult>(`${U}/norms/compare`, { code }),
  previewNorms: (setId: number, file: File, createMissing: boolean, sheetName?: string) =>
    http.post<ImportPreview>(`${U}/norm-sets/${setId}/import/preview`, form(file, createMissing, sheetName)),
  importNorms: (setId: number, file: File, createMissing: boolean, sheetName?: string) =>
    http.post<ImportResult>(`${U}/norm-sets/${setId}/import`, form(file, createMissing, sheetName)),

  priceSets: (p: ListParams) => http.get<PagedResult<PriceSetDto>>(`${U}/price-sets`, p),
  priceSet: (id: number) => http.get<PriceSetDto>(`${U}/price-sets/${id}`),
  createPriceSet: (i: PriceSetInput) => http.post<PriceSetDto>(`${U}/price-sets`, i),
  updatePriceSet: (id: number, i: PriceSetInput) => http.put<PriceSetDto>(`${U}/price-sets/${id}`, i),
  publishPriceSet: (id: number, rowVersion: string, reason?: string | null) => http.post<PriceSetDto>(`${U}/price-sets/${id}/publish`, publishBody(rowVersion, reason)),
  archivePriceSet: (id: number, rowVersion: string) => http.post<PriceSetDto>(`${U}/price-sets/${id}/archive`, publishBody(rowVersion)),
  deletePriceSet: (id: number) => http.del<boolean>(`${U}/price-sets/${id}`),
  prices: (setId: number, p: ListParams) => http.get<PagedResult<ResourcePriceDto>>(`${U}/price-sets/${setId}/prices`, p),
  savePrices: (setId: number, upserts: PriceUpsert[], deletes: number[]) => http.post<PriceBatchResult>(`${U}/price-sets/${setId}/prices/batch`, { upserts, deletes }),
  fromHistory: (setId: number, i: { from: string | null; to: string | null; partnerId: number | null; onlyQuotations: boolean }) =>
    http.post<PriceBatchResult>(`${U}/price-sets/${setId}/from-history`, i),
  // D4-01: machine shift / labour price build-ups – computed on the server into the book's prices
  buildUps: (setId: number) => http.get<PriceBuildUpDto[]>(`${U}/price-sets/${setId}/build-ups`),
  saveBuildUp: (setId: number, resourceId: number, i: PriceBuildUpInput) => http.put<PriceBuildUpDto>(`${U}/price-sets/${setId}/build-ups/${resourceId}`, i),
  deleteBuildUp: (setId: number, resourceId: number) => http.del<boolean>(`${U}/price-sets/${setId}/build-ups/${resourceId}`),
  recomputeBuildUps: (setId: number) => http.post<PriceBuildUpDto[]>(`${U}/price-sets/${setId}/build-ups/recompute`, {}),
  comparePrices: (setId: number, otherId: number) => http.get<PriceCompareResult>(`${U}/price-sets/${setId}/compare/${otherId}`),
  previewPrices: (setId: number, file: File, createMissing: boolean, sheetName?: string) =>
    http.post<ImportPreview>(`${U}/price-sets/${setId}/import/preview`, form(file, createMissing, sheetName)),
  importPrices: (setId: number, file: File, createMissing: boolean, sheetName?: string) =>
    http.post<ImportResult>(`${U}/price-sets/${setId}/import`, form(file, createMissing, sheetName)),

  template: (kind: 'norms' | 'prices') => http.download(`${U}/templates/${kind}.xlsx`, undefined, `mau-${kind}.xlsx`),
};
