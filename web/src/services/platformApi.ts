import { http } from './http';
import type { ListParams, PagedResult } from '../types/api';
import type {
  BranchDto, BranchInput, CompanyDto, CompanyInput, DefinitionDto, DefinitionInput, DelegationDto, DelegationInput, DepartmentDto, DepartmentInput,
  FiscalPeriodDto, HrEmployee, HrOnlineConfig, HrOnlineConfigInput, HrOnlineTestResult, SyncRun, UserPick,
  ConditionField, SimulationDocument, SimulationRequest, SimulationResult,
} from '../types/platform';

export const orgApi = {
  companies: () => http.get<CompanyDto[]>('/api/admin/companies'),
  saveCompany: (id: number | null, i: CompanyInput) => (id ? http.put<CompanyDto>(`/api/admin/companies/${id}`, i) : http.post<CompanyDto>('/api/admin/companies', i)),
  branches: () => http.get<BranchDto[]>('/api/admin/branches'),
  saveBranch: (id: number | null, i: BranchInput) => (id ? http.put<BranchDto>(`/api/admin/branches/${id}`, i) : http.post<BranchDto>('/api/admin/branches', i)),
  departments: () => http.get<DepartmentDto[]>('/api/admin/departments'),
  saveDepartment: (id: number | null, i: DepartmentInput) =>
    (id ? http.put<DepartmentDto>(`/api/admin/departments/${id}`, i) : http.post<DepartmentDto>('/api/admin/departments', i)),
};

export const periodApi = {
  list: () => http.get<FiscalPeriodDto[]>('/api/admin/fiscal-periods'),
  create: (i: { periodCode: string; startDate: string; endDate: string }) => http.post<FiscalPeriodDto>('/api/admin/fiscal-periods', i),
  generate: (year: number) => http.post<FiscalPeriodDto[]>('/api/admin/fiscal-periods/generate', { year }),
  close: (id: number, reason: string | null) => http.post<FiscalPeriodDto>(`/api/admin/fiscal-periods/${id}/close`, { reason }),
  reopen: (id: number, reason: string) => http.post<FiscalPeriodDto>(`/api/admin/fiscal-periods/${id}/reopen`, { reason }),
};

export const workflowConfigApi = {
  definitions: () => http.get<DefinitionDto[]>('/api/workflow/definitions'),
  save: (i: DefinitionInput) => http.post<DefinitionDto>('/api/workflow/definitions', i),
  deactivate: (id: number) => http.post<DefinitionDto>(`/api/workflow/definitions/${id}/deactivate`),
  documentTypes: () => http.get<string[]>('/api/workflow/document-types'),
  candidates: (search?: string) => http.get<UserPick[]>('/api/workflow/delegate-candidates', { search }),
  delegations: (p: ListParams & { box?: string; activeOnly?: boolean }) => http.get<PagedResult<DelegationDto>>('/api/workflow/delegations', p),
  delegate: (i: DelegationInput) => http.post<DelegationDto>('/api/workflow/delegations', i),
  cancelDelegation: (id: number) => http.post<DelegationDto>(`/api/workflow/delegations/${id}/cancel`),
  // V093 – shared workflow-engine design: condition fields and simulation (wf.definition.manage)
  conditionFields: (documentType: string) => http.get<ConditionField[]>('/api/workflow/condition-fields', { documentType }),
  simulate: (r: SimulationRequest) => http.post<SimulationResult>('/api/workflow/simulate', r),
  simulationDocuments: (documentType: string, search?: string) => http.get<SimulationDocument[]>('/api/workflow/simulate/documents', { documentType, search }),
};

export const hrOnlineApi = {
  config: () => http.get<HrOnlineConfig>('/api/integrations/hronline/config'),
  save: (i: HrOnlineConfigInput) => http.put<HrOnlineConfig>('/api/integrations/hronline/config', i),
  test: () => http.post<HrOnlineTestResult>('/api/integrations/hronline/test'),
  sync: () => http.post<SyncRun>('/api/integrations/hronline/sync'),
  pullLabor: (fiscalPeriodId: number) => http.post<SyncRun>('/api/integrations/hronline/labor-pull', { fiscalPeriodId }),
  runs: (p: ListParams) => http.get<PagedResult<SyncRun>>('/api/integrations/hronline/runs', p),
  employees: (p: ListParams & { link?: string }) => http.get<PagedResult<HrEmployee>>('/api/integrations/hronline/employees', p),
  link: (id: number, userId: number | null) => http.post<HrEmployee>(`/api/integrations/hronline/employees/${id}/link`, { userId }),
};
