import { http } from './http';
import type { DocumentDetail } from '../types/api';
import type { TenderDetail } from '../types/commercial';
import type {
  BidCriteriaDto, BidCriterionDto, BidFloorInput, BidFloorOverview, BidEvaluationDto, BoqAnalysisDto, BoqImportPreviewDto, BoqImportResult, ComplianceInput, PricingScenarioDto, PricingScenarioInput,
  RequirementDto, RequirementInput, RequirementReviewInput, TenderAnalysisDto, TenderIntelDto, TenderPageDto, TenderPricingDto,
} from '../types/tenderintel';

/** S4 – tender documents with verbatim citations, checklist, Bid/No-Bid, pricing scenarios, BOQ checks. Every call is checked server-side. */
export const tenderIntelApi = {
  get: (tenderId: number) => http.get<TenderIntelDto>(`/api/tenders/${tenderId}/intelligence`),
  page: (analysisId: number, pageNo: number) => http.get<TenderPageDto>(`/api/tender-analyses/${analysisId}/pages/${pageNo}`),
  uploadFile: (tenderId: number, file: File, title: string) => {
    const f = new FormData();
    f.append('file', file, file.name);
    f.append('title', title);
    f.append('category', 'TENDER');
    f.append('confidentiality', 'INTERNAL');
    f.append('entityName', 'tnd.TenderPackage');
    f.append('entityId', String(tenderId));
    return http.post<DocumentDetail>('/api/documents', f);
  },
  analyze: (tenderId: number, documentId: number) => http.post<TenderAnalysisDto>(`/api/tenders/${tenderId}/analyses`, { documentId }),
  addRequirement: (tenderId: number, i: RequirementInput) => http.post<RequirementDto>(`/api/tenders/${tenderId}/requirements`, i),
  confirm: (id: number, i: RequirementReviewInput) => http.post<RequirementDto>(`/api/tender-requirements/${id}/confirm`, i),
  reject: (id: number, note: string, rowVersion: string) => http.post<RequirementDto>(`/api/tender-requirements/${id}/reject`, { note, rowVersion }),
  compliance: (id: number, i: ComplianceInput) => http.put<RequirementDto>(`/api/tender-requirements/${id}/compliance`, i),

  criteria: () => http.get<BidCriteriaDto>('/api/tender-criteria'),
  saveCriteria: (criteria: Omit<BidCriterionDto, 'id'>[]) => http.put<BidCriteriaDto>('/api/tender-criteria', { criteria }),
  evaluations: (tenderId: number) => http.get<BidEvaluationDto[]>(`/api/tenders/${tenderId}/bid-evaluations`),
  createEvaluation: (tenderId: number) => http.post<BidEvaluationDto>(`/api/tenders/${tenderId}/bid-evaluations`, null),
  score: (id: number, scores: { criterionId: number; score: number | null; note: string | null }[], rowVersion: string) =>
    http.put<BidEvaluationDto>(`/api/bid-evaluations/${id}`, { scores, rowVersion }),
  refreshFacts: (id: number) => http.post<BidEvaluationDto>(`/api/bid-evaluations/${id}/refresh-facts`, null),
  decide: (id: number, decision: 'BID' | 'NO_BID', note: string, rowVersion: string) => http.post<BidEvaluationDto>(`/api/bid-evaluations/${id}/decide`, { decision, note, rowVersion }),

  pricing: (tenderId: number) => http.get<TenderPricingDto>(`/api/tenders/${tenderId}/pricing`),
  createScenario: (tenderId: number, i: PricingScenarioInput) => http.post<PricingScenarioDto>(`/api/tenders/${tenderId}/pricing-scenarios`, i),
  updateScenario: (id: number, i: PricingScenarioInput) => http.put<PricingScenarioDto>(`/api/pricing-scenarios/${id}`, i),
  archiveScenario: (id: number, rowVersion: string) => http.post<PricingScenarioDto>(`/api/pricing-scenarios/${id}/archive`, { rowVersion }),
  restoreScenario: (id: number, rowVersion: string) => http.post<PricingScenarioDto>(`/api/pricing-scenarios/${id}/restore`, { rowVersion }),
  proposePrice: (id: number, discountPct: number, reason: string | null) => http.post<TenderDetail>(`/api/pricing-scenarios/${id}/propose-price`, { discountPct, reason }),

  bidFloor: (tenderId: number) => http.get<BidFloorOverview>(`/api/tenders/${tenderId}/bid-floor`),
  requestFloor: (tenderId: number, i: BidFloorInput) => http.post<BidFloorOverview>(`/api/tenders/${tenderId}/bid-floor`, i),
  requestFloorException: (tenderId: number, i: BidFloorInput) => http.post<BidFloorOverview>(`/api/tenders/${tenderId}/bid-floor/exceptions`, i),
  approveFloor: (id: number, note: string | null, rowVersion: string) => http.post<BidFloorOverview>(`/api/bid-floors/${id}/approve`, { note, rowVersion }),
  rejectFloor: (id: number, note: string, rowVersion: string) => http.post<BidFloorOverview>(`/api/bid-floors/${id}/reject`, { note, rowVersion }),
  cancelFloor: (id: number, rowVersion: string) => http.post<BidFloorOverview>(`/api/bid-floors/${id}/cancel`, { note: null, rowVersion }),

  boqAnalysis: (boqId: number) => http.get<BoqAnalysisDto>(`/api/boqs/${boqId}/analysis`),
  boqPreview: (boqId: number, documentId: number, sheetName: string | null) => http.post<BoqImportPreviewDto>(`/api/boqs/${boqId}/import/preview`, { documentId, sheetName }),
  boqImport: (boqId: number, documentId: number, sheetName: string | null, unitChoices: Record<number, number>, skipRows: number[]) =>
    http.post<BoqImportResult>(`/api/boqs/${boqId}/import`, { documentId, sheetName, unitChoices, skipRows }),
};
