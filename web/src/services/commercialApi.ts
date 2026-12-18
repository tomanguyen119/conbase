import { http } from './http';
import type { ListParams, PagedResult, ProjectDetail, ProjectInput } from '../types/api';
import type { BidBondInput, GuaranteeDetail } from '../types/procurement';
import type { EstimateCalcInput, EstimateCompareResult, EstimateCostSummary, EstimateExportDto, EstimateReport, EstimateReportCode, ResourceSummary, ResourceType } from '../types/estimation';
import type {
  ActivityDto, ActivityInput, ApproveRegistrationResult, BoqDetail, BoqItemInput, BoqListItem, BrandDto, CategoryDto, ComparisonDto, CostCodeDefaultsResult, CostCodeDto, CostCodeInput, DuplicateCandidate,
  EstimateDto, EvaluationInput, ExpiringDocumentDto, GroupDto, LegalDocumentInput, ManualPriceInput, ManufacturerDto, MaterialCatalog, MaterialCodeInput, MaterialDetail,
  MaterialInput, MaterialListItem, OpportunityDetail, OpportunityInput, OpportunityListItem, PipelineStage, PortalRfqDetail, PortalRfqListItem, PriceDto, QuotationInput,
  RfqDetail, RfqInput, RfqListItem, TenderDetail, TenderHistoryDto, TenderInput, TenderListItem, TenderResultsReport, VendorDetail, VendorListItem, VendorProfileInput, VendorRegistrationDto, VendorRegistrationInput,
  VendorRegistrationReceipt, UomConversionDto, BoqMappingDetail, BoqMappingInput, BoqMappingOverview, ChangeOrderRow, Profitability,
} from '../types/commercial';

export const materialApi = {
  catalog: () => http.get<MaterialCatalog>('/api/materials/catalog'),
  list: (p: ListParams) => http.get<PagedResult<MaterialListItem>>('/api/materials', p),
  get: (id: number) => http.get<MaterialDetail>(`/api/materials/${id}`),
  duplicates: (p: { name: string; specification?: string | null; brandId?: number | null; baseUomId?: number | null; excludeId?: number | null }) =>
    http.get<DuplicateCandidate[]>('/api/materials/duplicates', p),
  create: (i: MaterialInput) => http.post<MaterialDetail>('/api/materials', i),
  update: (id: number, i: MaterialInput) => http.put<MaterialDetail>(`/api/materials/${id}`, i),
  setStatus: (id: number, status: string) => http.post<MaterialDetail>(`/api/materials/${id}/status`, { status }),
  remove: (id: number) => http.del<boolean>(`/api/materials/${id}`),
  addCode: (id: number, i: MaterialCodeInput) => http.post<MaterialDetail>(`/api/materials/${id}/codes`, i),
  verifyCode: (id: number, codeId: number) => http.post<MaterialDetail>(`/api/materials/${id}/codes/${codeId}/verify`),
  removeCode: (id: number, codeId: number) => http.del<MaterialDetail>(`/api/materials/${id}/codes/${codeId}`),
  prices: (id: number) => http.get<PriceDto[]>(`/api/materials/${id}/prices`),
  addPrice: (id: number, i: ManualPriceInput) => http.post<MaterialDetail>(`/api/materials/${id}/prices`, i),
  conversions: (materialId: number) => http.get<UomConversionDto[]>('/api/materials/uom-conversions', { materialId }),
  createConversion: (i: { materialId: number | null; fromUomId: number; toUomId: number; factor: number }) => http.post<UomConversionDto>('/api/materials/uom-conversions', i),
  removeConversion: (id: number) => http.del<boolean>(`/api/materials/uom-conversions/${id}`),
  createCategory: (i: { categoryCode: string; categoryName: string; englishName: string | null; sortOrder: number }) => http.post<CategoryDto>('/api/materials/categories', i),
  createGroup: (i: { categoryId: number; groupCode: string; groupName: string; englishName: string | null }) => http.post<GroupDto>('/api/materials/groups', i),
  createBrand: (i: { brandName: string; manufacturerId: number | null }) => http.post<BrandDto>('/api/materials/brands', i),
  createManufacturer: (i: { manufacturerName: string; countryId: number | null; partnerId: number | null; website: string | null }) => http.post<ManufacturerDto>('/api/materials/manufacturers', i),
};

export const vendorApi = {
  register: (i: VendorRegistrationInput) => http.post<VendorRegistrationReceipt>('/api/public/vendor-registrations', i),
  registrations: (p: ListParams) => http.get<PagedResult<VendorRegistrationDto>>('/api/vendors/registrations', p),
  approveRegistration: (id: number, i: { createPortalUser: boolean; userName: string | null; fullName: string | null }) =>
    http.post<ApproveRegistrationResult>(`/api/vendors/registrations/${id}/approve`, i),
  rejectRegistration: (id: number, reason: string) => http.post<boolean>(`/api/vendors/registrations/${id}/reject`, { reason }),
  list: (p: ListParams) => http.get<PagedResult<VendorListItem>>('/api/vendors', p),
  expiring: (days = 30) => http.get<ExpiringDocumentDto[]>('/api/vendors/expiring-documents', { days }),
  get: (partnerId: number) => http.get<VendorDetail>(`/api/vendors/${partnerId}`),
  saveProfile: (partnerId: number, i: VendorProfileInput) => http.put<VendorDetail>(`/api/vendors/${partnerId}/profile`, i),
  setApproval: (partnerId: number, status: string, note: string | null) => http.post<VendorDetail>(`/api/vendors/${partnerId}/approval`, { status, note }),
  addLegal: (partnerId: number, i: LegalDocumentInput) => http.post<VendorDetail>(`/api/vendors/${partnerId}/legal-documents`, i),
  verifyLegal: (partnerId: number, docId: number) => http.post<VendorDetail>(`/api/vendors/${partnerId}/legal-documents/${docId}/verify`),
  removeLegal: (partnerId: number, docId: number) => http.del<VendorDetail>(`/api/vendors/${partnerId}/legal-documents/${docId}`),
  addMaterial: (partnerId: number, i: { materialId: number; vendorMaterialCode: string | null; leadTimeDays: number | null; minOrderQty: number | null }) =>
    http.post<VendorDetail>(`/api/vendors/${partnerId}/materials`, i),
  removeMaterial: (partnerId: number, id: number) => http.del<VendorDetail>(`/api/vendors/${partnerId}/materials/${id}`),
};

export const rfqApi = {
  list: (p: ListParams) => http.get<PagedResult<RfqListItem>>('/api/rfqs', p),
  get: (id: number) => http.get<RfqDetail>(`/api/rfqs/${id}`),
  create: (i: RfqInput) => http.post<RfqDetail>('/api/rfqs', i),
  update: (id: number, i: RfqInput) => http.put<RfqDetail>(`/api/rfqs/${id}`, i),
  invite: (id: number, partnerIds: number[]) => http.post<RfqDetail>(`/api/rfqs/${id}/invitations`, { partnerIds }),
  uninvite: (id: number, invitationId: number) => http.del<RfqDetail>(`/api/rfqs/${id}/invitations/${invitationId}`),
  issue: (id: number) => http.post<RfqDetail>(`/api/rfqs/${id}/issue`),
  close: (id: number) => http.post<RfqDetail>(`/api/rfqs/${id}/close`),
  open: (id: number) => http.post<RfqDetail>(`/api/rfqs/${id}/open`),
  cancel: (id: number, reason: string) => http.post<RfqDetail>(`/api/rfqs/${id}/cancel`, { reason }),
  comparison: (id: number) => http.get<ComparisonDto>(`/api/rfqs/${id}/comparison`),
  evaluate: (id: number, i: EvaluationInput) => http.post<ComparisonDto>(`/api/rfqs/${id}/evaluations`, i),
  award: (id: number, quotationId: number, reason: string | null) => http.post<RfqDetail>(`/api/rfqs/${id}/award`, { quotationId, reason }),
};

export const portalApi = {
  profile: () => http.get<VendorDetail>('/api/portal/profile'),
  saveProfile: (i: VendorProfileInput) => http.put<VendorDetail>('/api/portal/profile', i),
  addLegal: (i: LegalDocumentInput) => http.post<VendorDetail>('/api/portal/legal-documents', i),
  rfqs: (p: ListParams) => http.get<PagedResult<PortalRfqListItem>>('/api/portal/rfqs', p),
  rfq: (id: number) => http.get<PortalRfqDetail>(`/api/portal/rfqs/${id}`),
  submit: (id: number, i: QuotationInput) => http.post<PortalRfqDetail>(`/api/portal/rfqs/${id}/quotations`, i),
  decline: (id: number) => http.post<PortalRfqDetail>(`/api/portal/rfqs/${id}/decline`),
};

export const crmApi = {
  list: (p: ListParams) => http.get<PagedResult<OpportunityListItem>>('/api/crm/opportunities', p),
  pipeline: () => http.get<PipelineStage[]>('/api/crm/pipeline'),
  get: (id: number) => http.get<OpportunityDetail>(`/api/crm/opportunities/${id}`),
  create: (i: OpportunityInput) => http.post<OpportunityDetail>('/api/crm/opportunities', i),
  update: (id: number, i: OpportunityInput) => http.put<OpportunityDetail>(`/api/crm/opportunities/${id}`, i),
  stage: (id: number, stage: string, lostReason: string | null, convertedProjectId: number | null) =>
    http.post<OpportunityDetail>(`/api/crm/opportunities/${id}/stage`, { stage, lostReason, convertedProjectId }),
  activities: (p: ListParams) => http.get<PagedResult<ActivityDto>>('/api/crm/activities', p),
  createActivity: (i: ActivityInput) => http.post<ActivityDto>('/api/crm/activities', i),
  completeActivity: (id: number, outcome: string | null, cancel = false) => http.post<ActivityDto>(`/api/crm/activities/${id}/complete`, { outcome, cancel }),
};

export const tenderApi = {
  list: (p: ListParams) => http.get<PagedResult<TenderListItem>>('/api/tenders', p),
  get: (id: number) => http.get<TenderDetail>(`/api/tenders/${id}`),
  create: (i: TenderInput) => http.post<TenderDetail>('/api/tenders', i),
  update: (id: number, i: TenderInput) => http.put<TenderDetail>(`/api/tenders/${id}`, i),
  /** Won package → project (investor and opportunity taken from the package on the server). */
  createProject: (id: number, i: ProjectInput) => http.post<ProjectDetail>(`/api/tenders/${id}/project`, i),
  /** Records a bid bond (bảo lãnh dự thầu) of the package in the guarantee register. */
  addBidBond: (id: number, i: BidBondInput) => http.post<GuaranteeDetail>(`/api/tenders/${id}/bid-bonds`, i),
  addTask: (id: number, i: { title: string; assigneeUserId: number | null; dueDate: string | null }) => http.post<TenderDetail>(`/api/tenders/${id}/tasks`, i),
  taskStatus: (id: number, taskId: number, status: string) => http.post<TenderDetail>(`/api/tenders/${id}/tasks/${taskId}/status`, { status }),
  removeTask: (id: number, taskId: number) => http.del<TenderDetail>(`/api/tenders/${id}/tasks/${taskId}`),
  submitPrice: (id: number, i: { estimateId: number | null; bidPrice: number; discountPct: number; reason: string | null }) => http.post<TenderDetail>(`/api/tenders/${id}/price-revisions`, i),
  submitBid: (id: number) => http.post<TenderDetail>(`/api/tenders/${id}/submit`),
  opened: (id: number) => http.post<TenderDetail>(`/api/tenders/${id}/opened`),
  result: (id: number, i: { result: string; resultDate: string; resultNote: string | null }) => http.post<TenderDetail>(`/api/tenders/${id}/result`, i),
  cancel: (id: number, reason: string) => http.post<TenderDetail>(`/api/tenders/${id}/cancel`, { reason }),
  addCompetitor: (id: number, i: { partnerId: number | null; competitorName: string | null; bidPrice: number | null; technicalScore: number | null; rank: number | null; isWinner: boolean; note: string | null }) =>
    http.post<TenderDetail>(`/api/tenders/${id}/competitors`, i),
  removeCompetitor: (id: number, competitorId: number) => http.del<TenderDetail>(`/api/tenders/${id}/competitors/${competitorId}`),
  history: (id: number) => http.get<TenderHistoryDto[]>(`/api/tenders/${id}/history`),
  results: (p: { from?: string; to?: string; investorPartnerId?: number }) => http.get<TenderResultsReport>('/api/tenders/results', p),
};

export const boqApi = {
  list: (p: ListParams) => http.get<PagedResult<BoqListItem>>('/api/boqs', p),
  get: (id: number) => http.get<BoqDetail>(`/api/boqs/${id}`),
  create: (i: { boqName: string; boqType: string; projectId: number | null; tenderPackageId: number | null; currencyCode: string }) => http.post<BoqDetail>('/api/boqs', i),
  addItem: (id: number, i: BoqItemInput) => http.post<BoqDetail>(`/api/boqs/${id}/items`, i),
  updateItem: (id: number, itemId: number, i: BoqItemInput) => http.put<BoqDetail>(`/api/boqs/${id}/items/${itemId}`, i),
  removeItem: (id: number, itemId: number) => http.del<BoqDetail>(`/api/boqs/${id}/items/${itemId}`),
  lock: (id: number) => http.post<BoqDetail>(`/api/boqs/${id}/lock`),
  newVersion: (id: number, boqType: string | null) => http.post<BoqDetail>(`/api/boqs/${id}/versions`, { boqType }),
  costCodes: () => http.get<CostCodeDto[]>('/api/boqs/cost-codes'),
  createCostCode: (i: CostCodeInput) => http.post<CostCodeDto>('/api/boqs/cost-codes', i),
  updateCostCode: (id: number, i: CostCodeInput) => http.put<CostCodeDto>(`/api/boqs/cost-codes/${id}`, i),
  setCostCodeActive: (id: number, isActive: boolean) => http.post<CostCodeDto[]>(`/api/boqs/cost-codes/${id}/active`, { isActive }),
  removeCostCode: (id: number) => http.del<boolean>(`/api/boqs/cost-codes/${id}`),
  loadDefaultCostCodes: () => http.post<CostCodeDefaultsResult>('/api/boqs/cost-codes/defaults'),
};

/** V066: commercial ↔ construction BOQ mapping (versions approved by workflow), profit by WBS / commercial line / contract, change orders. */
export const boqMappingApi = {
  overview: (projectId: number) => http.get<BoqMappingOverview>(`/api/projects/${projectId}/boq-mapping`),
  create: (projectId: number, copyCurrent: boolean) => http.post<BoqMappingDetail>(`/api/projects/${projectId}/boq-mapping`, { copyCurrent }),
  get: (id: number) => http.get<BoqMappingDetail>(`/api/boq-mappings/${id}`),
  update: (id: number, i: BoqMappingInput) => http.put<BoqMappingDetail>(`/api/boq-mappings/${id}`, i),
  submit: (id: number) => http.post<BoqMappingDetail>(`/api/boq-mappings/${id}/submit`),
  cancel: (id: number) => http.post<BoqMappingDetail>(`/api/boq-mappings/${id}/cancel`),
  profitability: (projectId: number) => http.get<Profitability>(`/api/projects/${projectId}/profitability`),
  changeOrders: (projectId: number) => http.get<ChangeOrderRow[]>(`/api/projects/${projectId}/change-orders`),
};

export const estimateApi = {
  create: (i: EstimateCalcInput) => http.post<EstimateDto>('/api/estimates', i),
  costLines: (id: number) => http.get<EstimateCostSummary>(`/api/estimates/${id}/cost-lines`),
  compare: (id: number, otherId: number) => http.get<EstimateCompareResult>(`/api/estimates/${id}/compare/${otherId}`),
  get: (id: number) => http.get<EstimateDto>(`/api/estimates/${id}`),
  /** V081: submits the estimate to the COST_ESTIMATE approval workflow (decided in the approval inbox). */
  submit: (id: number, note: string | null) => http.post<EstimateDto>(`/api/estimates/${id}/submit`, { note }),
  report: (id: number) => http.get<EstimateReport>(`/api/estimates/${id}/report`),
  resources: (id: number, p: { type?: ResourceType; groupBy?: 'all' | 'section'; uom?: 'base' }) =>
    http.get<ResourceSummary>(`/api/estimates/${id}/resources`, p),
  exports: (id: number) => http.get<EstimateExportDto[]>(`/api/estimates/${id}/exports`),
  exportFile: (id: number, format: 'xlsx' | 'pdf', report: EstimateReportCode) =>
    http.download(`/api/estimates/${id}/export`, { format, report }, `du-toan-${id}.${format}`),
};
