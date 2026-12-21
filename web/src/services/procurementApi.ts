import { http } from './http';
import type { ListParams, PagedResult } from '../types/api';
import type { RfqDetail } from '../types/commercial';
import type {
  BuyerRuleDto, ContractDetail, ContractInput, ContractListItem, FrameworkContractOption, GuaranteeDetail, GuaranteeExtendInput, GuaranteeInput, GuaranteeListItem, GuaranteeSummary, MyPurchaseTask, PlanLineAssignInput,
  PurchasePlanCandidate, PurchasePlanDetail, PurchasePlanInput, PurchasePlanListItem, LedgerEntryDto, PoDetail, PoInput, PoListItem, PoMatchDetail, PoMatchPage, PortalDeliveryDto, PortalFileDto, PortalPoDetail, PortalPoListItem,
  PoPaymentPosition, PrDetail, PrStockCheck, PrInput, PrListItem, ProjectCostSummary, SupplierRequestDetail, SupplierRequestInput, SupplierRequestListItem, VariationDetail, VariationInput, PriceAppendixDetail, PriceAppendixInput, DeliveryDto, DeliveryInput, DirectDeliveryInput, WorkPackageDetail, WorkPackageInput, WorkPackageListItem, WorkPackageSources,
} from '../types/procurement';

export const prApi = {
  list: (p: ListParams) => http.get<PagedResult<PrListItem>>('/api/purchase-requests', p),
  get: (id: number) => http.get<PrDetail>(`/api/purchase-requests/${id}`),
  create: (i: PrInput) => http.post<PrDetail>('/api/purchase-requests', i),
  update: (id: number, i: PrInput) => http.put<PrDetail>(`/api/purchase-requests/${id}`, i),
  submit: (id: number) => http.post<PrDetail>(`/api/purchase-requests/${id}/submit`),
  cancel: (id: number, reason: string) => http.post<PrDetail>(`/api/purchase-requests/${id}/cancel`, { reason }),
  close: (id: number) => http.post<PrDetail>(`/api/purchase-requests/${id}/close`),
  stockCheck: (id: number) => http.get<PrStockCheck>(`/api/purchase-requests/${id}/stock-check`),
  /** Materials of a request being written; excludePrId = the request being edited. */
  stockCheckFor: (projectId: number, materialIds: number[], excludePrId?: number) =>
    http.get<PrStockCheck>(`/api/purchase-requests/stock-check?projectId=${projectId}${materialIds.map(m => `&materialIds=${m}`).join('')}${excludePrId ? `&excludePrId=${excludePrId}` : ''}`),
  createRfq: (id: number, i: { title: string; deadlineAt: string; currencyCode: string; deliveryLocation: string | null; terms: string | null; lineIds: number[] | null }) =>
    http.post<RfqDetail>(`/api/purchase-requests/${id}/rfq`, i),
};

export const poApi = {
  list: (p: ListParams) => http.get<PagedResult<PoListItem>>('/api/purchase-orders', p),
  get: (id: number) => http.get<PoDetail>(`/api/purchase-orders/${id}`),
  create: (i: PoInput) => http.post<PoDetail>('/api/purchase-orders', i),
  fromAward: (awardId: number, i: { orderDate: string | null; expectedDeliveryDate: string | null; paymentTerms: string | null; deliveryWarehouseId?: number | null }) =>
    http.post<PoDetail>(`/api/purchase-orders/from-award/${awardId}`, i),
  fromRequest: (prId: number, i: { supplierPartnerId: number; orderDate: string | null; expectedDeliveryDate: string | null; currencyCode: string; paymentTerms: string | null; vatRate: number;
    contractId?: number | null; deliveryWarehouseId?: number | null }) =>
    http.post<PoDetail>(`/api/purchase-orders/from-request/${prId}`, i),
  frameworkContracts: (supplierPartnerId?: number | null, onDate?: string | null) =>
    http.get<FrameworkContractOption[]>('/api/purchase-orders/framework-contracts', { supplierPartnerId: supplierPartnerId ?? undefined, onDate: onDate ?? undefined }),
  update: (id: number, i: PoInput) => http.put<PoDetail>(`/api/purchase-orders/${id}`, i),
  submit: (id: number) => http.post<PoDetail>(`/api/purchase-orders/${id}/submit`),
  send: (id: number) => http.post<PoDetail>(`/api/purchase-orders/${id}/send`),
  cancel: (id: number, reason: string) => http.post<PoDetail>(`/api/purchase-orders/${id}/cancel`, { reason }),
};

export const planApi = {
  list: (p: ListParams) => http.get<PagedResult<PurchasePlanListItem>>('/api/purchase-plans', p),
  get: (id: number) => http.get<PurchasePlanDetail>(`/api/purchase-plans/${id}`),
  candidates: (projectId: number, excludePlanId?: number | null) =>
    http.get<PurchasePlanCandidate[]>('/api/purchase-plans/candidates', { projectId, excludePlanId: excludePlanId ?? undefined }),
  create: (i: PurchasePlanInput) => http.post<PurchasePlanDetail>('/api/purchase-plans', i),
  update: (id: number, i: PurchasePlanInput) => http.put<PurchasePlanDetail>(`/api/purchase-plans/${id}`, i),
  issue: (id: number) => http.post<PurchasePlanDetail>(`/api/purchase-plans/${id}/issue`),
  assign: (id: number, lineId: number, i: PlanLineAssignInput) => http.put<PurchasePlanDetail>(`/api/purchase-plans/${id}/lines/${lineId}`, i),
  close: (id: number) => http.post<PurchasePlanDetail>(`/api/purchase-plans/${id}/close`),
  cancel: (id: number, reason: string) => http.post<PurchasePlanDetail>(`/api/purchase-plans/${id}/cancel`, { reason }),
  myTasks: (p: ListParams) => http.get<PagedResult<MyPurchaseTask>>('/api/purchase-plans/my-tasks', p),
  buyers: (search: string) => http.get<{ id: number; fullName: string; username: string }[]>('/api/purchase-plans/buyers', { search }),
  rules: () => http.get<BuyerRuleDto[]>('/api/purchase-plans/buyer-rules'),
  setRule: (i: { categoryId: number; buyerUserId: number }) => http.put<BuyerRuleDto[]>('/api/purchase-plans/buyer-rules', i),
  deleteRule: (ruleId: number) => http.del<BuyerRuleDto[]>(`/api/purchase-plans/buyer-rules/${ruleId}`),
};

/** Supplier advance / payment / settlement requests per purchase order (approval SUPPLIER_PAYMENT). */
export const supplierPayApi = {
  list: (p: ListParams) => http.get<PagedResult<SupplierRequestListItem>>('/api/supplier-payment-requests', p),
  get: (id: number) => http.get<SupplierRequestDetail>(`/api/supplier-payment-requests/${id}`),
  position: (poId: number, excludeRequestId?: number | null) =>
    http.get<PoPaymentPosition>(`/api/supplier-payment-requests/po/${poId}/position`, { excludeRequestId: excludeRequestId ?? undefined }),
  create: (i: SupplierRequestInput) => http.post<SupplierRequestDetail>('/api/supplier-payment-requests', i),
  update: (id: number, i: SupplierRequestInput) => http.put<SupplierRequestDetail>(`/api/supplier-payment-requests/${id}`, i),
  submit: (id: number) => http.post<SupplierRequestDetail>(`/api/supplier-payment-requests/${id}/submit`),
  cancel: (id: number, reason: string) => http.post<SupplierRequestDetail>(`/api/supplier-payment-requests/${id}/cancel`, { reason }),
};

export const ledgerApi = {
  summary: (projectId: number) => http.get<ProjectCostSummary>(`/api/projects/${projectId}/cost-summary`),
  entries: (projectId: number, p: ListParams) => http.get<PagedResult<LedgerEntryDto>>(`/api/projects/${projectId}/ledger`, p),
};

export const contractApi = {
  list: (p: ListParams) => http.get<PagedResult<ContractListItem>>('/api/contracts', p),
  get: (id: number) => http.get<ContractDetail>(`/api/contracts/${id}`),
  create: (i: ContractInput) => http.post<ContractDetail>('/api/contracts', i),
  fromAward: (awardId: number, i: { contractName: string | null; contractNo: string | null; signedDate: string | null; effectiveDate: string | null; expiryDate: string | null }) =>
    http.post<ContractDetail>(`/api/contracts/from-award/${awardId}`, i),
  update: (id: number, i: ContractInput) => http.put<ContractDetail>(`/api/contracts/${id}`, i),
  submit: (id: number) => http.post<ContractDetail>(`/api/contracts/${id}/submit`),
  setStatus: (id: number, status: string, reason: string | null) => http.post<ContractDetail>(`/api/contracts/${id}/status`, { status, reason }),
  addGuarantee: (id: number, i: GuaranteeInput) => http.post<ContractDetail>(`/api/contracts/${id}/guarantees`, i),
  releaseGuarantee: (id: number, gid: number) => http.post<ContractDetail>(`/api/contracts/${id}/guarantees/${gid}/release`),
  createVariation: (id: number, i: VariationInput) => http.post<VariationDetail>(`/api/contracts/${id}/variations`, i),
  variation: (vid: number) => http.get<VariationDetail>(`/api/variations/${vid}`),
  updateVariation: (vid: number, i: VariationInput) => http.put<VariationDetail>(`/api/variations/${vid}`, i),
  submitVariation: (vid: number) => http.post<VariationDetail>(`/api/variations/${vid}/submit`),
  cancelVariation: (vid: number) => http.post<VariationDetail>(`/api/variations/${vid}/cancel`),
  createPriceAppendix: (id: number, i: PriceAppendixInput) => http.post<PriceAppendixDetail>(`/api/price-appendices/contract/${id}`, i),
  priceAppendix: (aid: number) => http.get<PriceAppendixDetail>(`/api/price-appendices/${aid}`),
  updatePriceAppendix: (aid: number, i: PriceAppendixInput) => http.put<PriceAppendixDetail>(`/api/price-appendices/${aid}`, i),
  submitPriceAppendix: (aid: number) => http.post<PriceAppendixDetail>(`/api/price-appendices/${aid}/submit`),
  cancelPriceAppendix: (aid: number, reason: string) => http.post<PriceAppendixDetail>(`/api/price-appendices/${aid}/cancel`, { reason }),
};

export const workPackageApi = {
  list: (p: ListParams) => http.get<PagedResult<WorkPackageListItem>>('/api/work-packages', p),
  get: (id: number) => http.get<WorkPackageDetail>(`/api/work-packages/${id}`),
  sources: (projectId: number, excludePackageId?: number | null) =>
    http.get<WorkPackageSources>('/api/work-packages/sources', { projectId, excludePackageId: excludePackageId ?? undefined }),
  create: (i: WorkPackageInput) => http.post<WorkPackageDetail>('/api/work-packages', i),
  update: (id: number, i: WorkPackageInput) => http.put<WorkPackageDetail>(`/api/work-packages/${id}`, i),
  cancel: (id: number, reason: string) => http.post<WorkPackageDetail>(`/api/work-packages/${id}/cancel`, { reason }),
  createRfq: (id: number, i: { title: string | null; deadlineAt: string; currencyCode: string; deliveryLocation: string | null; terms: string | null }) =>
    http.post<RfqDetail>(`/api/work-packages/${id}/rfq`, i),
};

export const portalProcurementApi = {
  orders: (p: ListParams) => http.get<PagedResult<PortalPoListItem>>('/api/portal/purchase-orders', p),
  order: (id: number) => http.get<PortalPoDetail>(`/api/portal/purchase-orders/${id}`),
  deliveries: (poId: number) => http.get<PortalDeliveryDto[]>(`/api/portal/purchase-orders/${poId}/deliveries`),
  dispatch: (id: number, i: { carrier: string | null; vehicleNo: string | null; rowVersion: string }) => http.post<PortalDeliveryDto>(`/api/portal/deliveries/${id}/dispatch`, i),
  reschedule: (id: number, i: { expectedDate: string; reason: string; rowVersion: string }) => http.post<PortalDeliveryDto>(`/api/portal/deliveries/${id}/reschedule`, i),
  files: (p: ListParams) => http.get<PagedResult<PortalFileDto>>('/api/portal/files', p),
  upload: (form: FormData) => http.post<PortalFileDto>('/api/portal/files', form),
  download: (id: number, name: string) => http.download(`/api/portal/files/${id}/download`, undefined, name),
};

/** Delivery schedule of purchase orders (buyers plan; storekeepers see it and receive per delivery). */
export const deliveryApi = {
  listByPo: (poId: number) => http.get<DeliveryDto[]>(`/api/purchase-orders/${poId}/deliveries`),
  create: (poId: number, i: DeliveryInput) => http.post<DeliveryDto>(`/api/purchase-orders/${poId}/deliveries`, i),
  get: (id: number) => http.get<DeliveryDto>(`/api/deliveries/${id}`),
  update: (id: number, i: DeliveryInput) => http.put<DeliveryDto>(`/api/deliveries/${id}`, i),
  reschedule: (id: number, i: { expectedDate: string; reason: string; rowVersion: string }) => http.post<DeliveryDto>(`/api/deliveries/${id}/reschedule`, i),
  dispatch: (id: number, i: { carrier: string | null; vehicleNo: string | null; rowVersion: string }) => http.post<DeliveryDto>(`/api/deliveries/${id}/dispatch`, i),
  cancel: (id: number, reason: string) => http.post<DeliveryDto>(`/api/deliveries/${id}/cancel`, { reason }),
  /** V119 (BAD-021): the site confirms goods delivered straight to site – cost incurred now, at the order price. */
  confirmDirect: (poId: number, i: DirectDeliveryInput) => http.post<DeliveryDto>(`/api/purchase-orders/${poId}/direct-deliveries`, i),
};

/** Three-way match: ordered – received – invoiced (read-only). */
export const poMatchApi = {
  list: (p: ListParams) => http.get<PoMatchPage>('/api/po-matching', p),
  get: (poId: number) => http.get<PoMatchDetail>(`/api/po-matching/${poId}`),
};

/** Central register of bank guarantees on contracts. */
export const guaranteeApi = {
  list: (p: ListParams) => http.get<PagedResult<GuaranteeListItem>>('/api/guarantees', p),
  summary: () => http.get<GuaranteeSummary>('/api/guarantees/summary'),
  get: (id: number) => http.get<GuaranteeDetail>(`/api/guarantees/${id}`),
  release: (id: number, note: string | null) => http.post<GuaranteeDetail>(`/api/guarantees/${id}/release`, { note }),
  claim: (id: number, note: string) => http.post<GuaranteeDetail>(`/api/guarantees/${id}/claim`, { note }),
  expire: (id: number, note: string | null) => http.post<GuaranteeDetail>(`/api/guarantees/${id}/expire`, { note }),
  extend: (id: number, i: GuaranteeExtendInput) => http.post<GuaranteeDetail>(`/api/guarantees/${id}/extend`, i),
};
