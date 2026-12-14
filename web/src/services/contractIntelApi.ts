import { http } from './http';
import type {
  AnalysisDto, ClaimEvidenceInput, ClauseDto, ClauseInput, ClauseReviewInput, ContractClaimDetail, ContractClaimInput, ContractEventDto, ContractEventInput,
  ContractIntelDto, ContractMilestoneDto, ContractMilestoneInput, ContractPageDto, ObligationDto, ObligationInput,
} from '../types/contractintel';
import type { DocumentDetail } from '../types/api';

/** S2 – reading contracts with verbatim citations, obligations, milestones, events and claims. Every call is checked server-side. */
export const contractIntelApi = {
  get: (contractId: number) => http.get<ContractIntelDto>(`/api/contracts/${contractId}/intelligence`),
  page: (analysisId: number, pageNo: number) => http.get<ContractPageDto>(`/api/contract-analyses/${analysisId}/pages/${pageNo}`),
  uploadFile: (contractId: number, projectId: number, file: File, title: string) => {
    const f = new FormData();
    f.append('file', file, file.name);
    f.append('title', title);
    f.append('category', 'CONTRACT');
    f.append('confidentiality', 'INTERNAL');
    f.append('projectId', String(projectId));
    f.append('entityName', 'ctr.Contract');
    f.append('entityId', String(contractId));
    return http.post<DocumentDetail>('/api/documents', f);
  },
  analyze: (contractId: number, documentId: number) => http.post<AnalysisDto>(`/api/contracts/${contractId}/analyses`, { documentId }),
  addClause: (contractId: number, i: ClauseInput) => http.post<ClauseDto>(`/api/contracts/${contractId}/clauses`, i),
  confirm: (id: number, i: ClauseReviewInput) => http.post<ClauseDto>(`/api/clauses/${id}/confirm`, i),
  reject: (id: number, note: string, rowVersion: string) => http.post<ClauseDto>(`/api/clauses/${id}/reject`, { note, rowVersion }),

  createObligation: (contractId: number, i: ObligationInput) => http.post<ObligationDto>(`/api/contracts/${contractId}/obligations`, i),
  obligationStatus: (id: number, status: string, note: string | null, rowVersion: string) => http.post<ObligationDto>(`/api/obligations/${id}/status`, { status, note, rowVersion }),
  createMilestone: (contractId: number, i: ContractMilestoneInput) => http.post<ContractMilestoneDto>(`/api/contracts/${contractId}/milestones`, i),
  milestoneStatus: (id: number, status: string, actualDate: string | null, note: string | null, rowVersion: string) =>
    http.post<ContractMilestoneDto>(`/api/contract-milestones/${id}/status`, { status, actualDate, note, rowVersion }),

  createEvent: (contractId: number, i: ContractEventInput) => http.post<ContractEventDto>(`/api/contracts/${contractId}/events`, i),
  recordNotice: (id: number, notifiedOn: string, reference: string, rowVersion: string) =>
    http.post<ContractEventDto>(`/api/contract-events/${id}/notice`, { notifiedOn, reference, rowVersion }),
  closeEvent: (id: number, note: string, rowVersion: string) => http.post<ContractEventDto>(`/api/contract-events/${id}/close`, { note, rowVersion }),

  createClaim: (contractId: number, i: ContractClaimInput) => http.post<ContractClaimDetail>(`/api/contracts/${contractId}/claims`, i),
  claim: (id: number) => http.get<ContractClaimDetail>(`/api/contract-claims/${id}`),
  updateClaim: (id: number, i: ContractClaimInput) => http.put<ContractClaimDetail>(`/api/contract-claims/${id}`, i),
  addEvidence: (id: number, i: ClaimEvidenceInput) => http.post<ContractClaimDetail>(`/api/contract-claims/${id}/evidence`, i),
  removeEvidence: (id: number, evidenceId: number) => http.del<ContractClaimDetail>(`/api/contract-claims/${id}/evidence/${evidenceId}`),
  submitClaim: (id: number) => http.post<ContractClaimDetail>(`/api/contract-claims/${id}/submit`),
  claimSent: (id: number, submittedOn: string, reference: string, rowVersion: string) =>
    http.post<ContractClaimDetail>(`/api/contract-claims/${id}/sent`, { submittedOn, reference, rowVersion }),
  claimDecision: (id: number, i: { status: string; awardedAmount: number | null; awardedDays: number | null; decidedOn: string; note: string; rowVersion: string }) =>
    http.post<ContractClaimDetail>(`/api/contract-claims/${id}/decision`, i),
  closeClaim: (id: number, note: string, rowVersion: string) => http.post<ContractClaimDetail>(`/api/contract-claims/${id}/close`, { note, rowVersion }),
};
