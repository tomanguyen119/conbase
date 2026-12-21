import { http } from './http';
import type { ListParams, PagedResult } from '../types/api';
import type {
  BalanceItem, SerialItem, SerialMove, DiaryDetail, SiteEquipmentDto, DiscrepancyDetail, DiscrepancyInput, DiscrepancyListItem, DiscrepancyPoInfo, DiscrepancyResolveInput, DiaryInput, DiaryListItem, EquipmentDetail, EquipmentInput, EquipmentListItem, IncidentDto, InspectionDto, MovementSummaryRow, NcrDto,
  PendingReceiptItem, ProgressContractOption, ProgressEntryDto, ProgressInput, ProjectProgress, SafetyDto, StockCard, StockCountDetail, StockCountListItem, StockDocDetail, StockDocInput, StockDocListItem,
  StockReconciliation, WarehouseDetail, WarehouseInput, WarehouseListItem, WbsInput, WbsBaselineDto, WbsBuildResult, WbsCompareResult, WbsCopyInput, WbsFromBoqInput,
  WbsImportResult, WbsMoveItem, WbsSettingDto, WbsTemplateDetail, WbsTemplateDto, AssetCountDetail, AssetCountInput, AssetCountLineInput, AssetCountListItem,
  DisposalPrintDto, DisposeInput, ResolveCountLineInput, DepreciationPreview, DepreciationRunDetail, DepreciationRunInput, DepreciationRunListItem,
} from '../types/operations';

export const warehouseApi = {
  list: (p: ListParams) => http.get<PagedResult<WarehouseListItem>>('/api/warehouses', p),
  get: (id: number) => http.get<WarehouseDetail>(`/api/warehouses/${id}`),
  create: (i: WarehouseInput) => http.post<WarehouseDetail>('/api/warehouses', i),
  update: (id: number, i: WarehouseInput) => http.put<WarehouseDetail>(`/api/warehouses/${id}`, i),
  close: (id: number) => http.post<WarehouseDetail>(`/api/warehouses/${id}/close`),
  setMin: (id: number, i: { materialId: number; minQuantity: number; reorderQuantity: number }) => http.put<WarehouseDetail>(`/api/warehouses/${id}/min-levels`, i),
  removeMin: (id: number, materialId: number) => http.del<WarehouseDetail>(`/api/warehouses/${id}/min-levels/${materialId}`),
};

export const stockDocApi = {
  list: (p: ListParams) => http.get<PagedResult<StockDocListItem>>('/api/stock-documents', p),
  get: (id: number) => http.get<StockDocDetail>(`/api/stock-documents/${id}`),
  create: (i: StockDocInput) => http.post<StockDocDetail>('/api/stock-documents', i),
  pendingReceipts: (p: ListParams) => http.get<PagedResult<PendingReceiptItem>>('/api/stock-documents/pending-receipts', p),
  fromPo: (poId: number, i: { warehouseId: number; docDate: string | null; deliveryId?: number | null }) => http.post<StockDocDetail>(`/api/stock-documents/from-po/${poId}`, i),
  /** W2-04: draft issue against an approved stock-issue request (lines omitted = everything still to issue). */
  fromRequest: (prId: number, i: { docDate: string | null; reason?: string | null; lines?: { prLineId: number; quantity: number; lotId?: number | null }[] | null }) =>
    http.post<StockDocDetail>(`/api/stock-documents/from-request/${prId}`, i),
  update: (id: number, i: StockDocInput) => http.put<StockDocDetail>(`/api/stock-documents/${id}`, i),
  post: (id: number) => http.post<StockDocDetail>(`/api/stock-documents/${id}/post`),
  cancel: (id: number, reason: string) => http.post<StockDocDetail>(`/api/stock-documents/${id}/cancel`, { reason }),
};

export const stockCountApi = {
  list: (p: ListParams) => http.get<PagedResult<StockCountListItem>>('/api/stock-counts', p),
  get: (id: number) => http.get<StockCountDetail>(`/api/stock-counts/${id}`),
  start: (i: { warehouseId: number; countDate: string | null; note: string | null }) => http.post<StockCountDetail>('/api/stock-counts', i),
  save: (id: number, lines: { lineId: number | null; materialId: number | null; lotId: number | null; countedQuantity: number | null }[]) =>
    http.put<StockCountDetail>(`/api/stock-counts/${id}/lines`, { lines }),
  complete: (id: number) => http.post<StockCountDetail>(`/api/stock-counts/${id}/complete`),
};

export const inventoryApi = {
  balances: (p: ListParams) => http.get<PagedResult<BalanceItem>>('/api/inventory/balances', p),
  serials: (p: ListParams) => http.get<PagedResult<SerialItem>>('/api/inventory/serials', p),
  serialHistory: (id: number) => http.get<SerialMove[]>(`/api/inventory/serials/${id}/history`),
  stockCard: (p: { warehouseId: number; materialId: number; from?: string; to?: string }) => http.get<StockCard>('/api/inventory/stock-card', p),
  movementSummary: (p: { warehouseId: number; from?: string; to?: string }) => http.get<MovementSummaryRow[]>('/api/inventory/movement-summary', p),
  reconciliation: () => http.get<StockReconciliation>('/api/inventory/reconciliation'),
};

/** WBS Builder (V062): codes, moves, stop / resume, copy, BOQ, Excel, templates, baselines. */
export const wbsApi = {
  nextCode: (projectId: number, parentId: number | null) => http.get<{ code: string }>(`/api/projects/${projectId}/wbs/next-code`, parentId ? { parentId } : undefined),
  move: (projectId: number, items: WbsMoveItem[]) => http.post<ProjectProgress>(`/api/projects/${projectId}/wbs/move`, { items }),
  setStatus: (projectId: number, id: number, status: 'ACTIVE' | 'INACTIVE') => http.post<ProjectProgress>(`/api/projects/${projectId}/wbs/${id}/status`, { status }),
  copy: (projectId: number, i: WbsCopyInput) => http.post<WbsBuildResult>(`/api/projects/${projectId}/wbs/copy`, i),
  fromBoq: (projectId: number, i: WbsFromBoqInput) => http.post<WbsBuildResult>(`/api/projects/${projectId}/wbs/from-boq`, i),
  saveTemplate: (projectId: number, i: { templateCode: string; templateName: string; description: string | null }) => http.post<WbsTemplateDetail>(`/api/projects/${projectId}/wbs/save-template`, i),
  exportExcel: (projectId: number) => http.download(`/api/projects/${projectId}/wbs/export`, undefined, 'WBS.xlsx'),
  importExcel: (projectId: number, file: File, apply: boolean) => {
    const f = new FormData();
    f.append('file', file);
    f.append('apply', apply ? 'true' : 'false');
    return http.post<WbsImportResult>(`/api/projects/${projectId}/wbs/import`, f);
  },
  baselines: (projectId: number) => http.get<WbsBaselineDto[]>(`/api/projects/${projectId}/wbs/baselines`),
  createBaseline: (projectId: number, i: { baselineName: string; note: string | null }) => http.post<WbsBaselineDto>(`/api/projects/${projectId}/wbs/baselines`, i),
  compare: (projectId: number, baselineId: number) => http.get<WbsCompareResult>(`/api/projects/${projectId}/wbs/baselines/${baselineId}/compare`),
  templates: () => http.get<WbsTemplateDto[]>('/api/wbs-templates'),
  template: (id: number) => http.get<WbsTemplateDetail>(`/api/wbs-templates/${id}`),
  deleteTemplate: (id: number) => http.del<boolean>(`/api/wbs-templates/${id}`),
  /** V069: the company's WBS code pattern (null = "parent code + .NN"). */
  settings: () => http.get<WbsSettingDto>('/api/wbs-templates/settings'),
  saveSettings: (i: { codePattern: string | null; rowVersion: string | null }) => http.put<WbsSettingDto>('/api/wbs-templates/settings', i),
  /** V069: false = a group that does not receive cost. */
  setCostBearing: (projectId: number, id: number, isCostBearing: boolean) => http.post<ProjectProgress>(`/api/projects/${projectId}/wbs/${id}/cost-bearing`, { isCostBearing }),
};

export const constructionApi = {
  progress: (projectId: number) => http.get<ProjectProgress>(`/api/projects/${projectId}/wbs`),
  createWbs: (projectId: number, i: WbsInput) => http.post<ProjectProgress>(`/api/projects/${projectId}/wbs`, i),
  updateWbs: (projectId: number, id: number, i: WbsInput) => http.put<ProjectProgress>(`/api/projects/${projectId}/wbs/${id}`, i),
  deleteWbs: (projectId: number, id: number) => http.del<ProjectProgress>(`/api/projects/${projectId}/wbs/${id}`),
  entries: (projectId: number, p: ListParams) => http.get<PagedResult<ProgressEntryDto>>(`/api/projects/${projectId}/progress`, p),
  createEntry: (projectId: number, i: ProgressInput) => http.post<ProgressEntryDto>(`/api/projects/${projectId}/progress`, i),
  updateEntry: (id: number, i: ProgressInput) => http.put<ProgressEntryDto>(`/api/progress-entries/${id}`, i),
  submitEntry: (id: number) => http.post<ProgressEntryDto>(`/api/progress-entries/${id}/submit`),
  verifyEntry: (id: number) => http.post<ProgressEntryDto>(`/api/progress-entries/${id}/verify`),
  rejectEntry: (id: number, reason: string) => http.post<ProgressEntryDto>(`/api/progress-entries/${id}/reject`, { reason }),
  deleteEntry: (id: number) => http.del<null>(`/api/progress-entries/${id}`),
  /** D6-04 (BAD-P28): subcontracts of the project that the quantity of this BOQ item may be reported for. */
  progressContracts: (projectId: number, boqItemId: number) => http.get<ProgressContractOption[]>(`/api/projects/${projectId}/progress-contracts`, { boqItemId }),
  diaries: (projectId: number, p: ListParams) => http.get<PagedResult<DiaryListItem>>(`/api/projects/${projectId}/diaries`, p),
  diary: (id: number) => http.get<DiaryDetail>(`/api/site-diaries/${id}`),
  createDiary: (projectId: number, i: DiaryInput) => http.post<DiaryDetail>(`/api/projects/${projectId}/diaries`, i),
  updateDiary: (id: number, i: DiaryInput) => http.put<DiaryDetail>(`/api/site-diaries/${id}`, i),
  submitDiary: (id: number) => http.post<DiaryDetail>(`/api/site-diaries/${id}/submit`),
  confirmDiary: (id: number) => http.post<DiaryDetail>(`/api/site-diaries/${id}/confirm`),
  returnDiary: (id: number, reason: string) => http.post<DiaryDetail>(`/api/site-diaries/${id}/return`, { reason }),
  siteEquipment: (projectId: number, date: string) => http.get<SiteEquipmentDto[]>(`/api/projects/${projectId}/diary-equipment`, { date }),
  inspections: (projectId: number, p: ListParams) => http.get<PagedResult<InspectionDto>>(`/api/projects/${projectId}/inspections`, p),
  createInspection: (projectId: number, i: { inspectionType: string; wbsItemId: number | null; stockDocumentId: number | null; inspectionDate: string | null; inspectorUserId: number | null; findings: string | null; itpItemId?: number | null }) =>
    http.post<InspectionDto>(`/api/projects/${projectId}/inspections`, i),
  completeInspection: (id: number, i: { result: string; findings: string | null }) => http.post<InspectionDto>(`/api/inspections/${id}/complete`, i),
  ncrs: (projectId: number, p: ListParams) => http.get<PagedResult<NcrDto>>(`/api/projects/${projectId}/ncrs`, p),
  createNcr: (projectId: number, i: { inspectionId: number | null; description: string; severity: string; responsiblePartnerId: number | null; dueDate: string | null; wbsItemId?: number | null }) =>
    http.post<NcrDto>(`/api/projects/${projectId}/ncrs`, i),
  ncrStatus: (id: number, status: string) => http.post<NcrDto>(`/api/ncrs/${id}/status`, { status, note: null }),
  safety: (projectId: number, p: ListParams) => http.get<PagedResult<SafetyDto>>(`/api/projects/${projectId}/safety`, p),
  createSafety: (projectId: number, i: { recordType: string; recordDate: string | null; description: string; severity: string | null; responsiblePartnerId: number | null; correctiveAction: string | null }) =>
    http.post<SafetyDto>(`/api/projects/${projectId}/safety`, i),
  closeSafety: (id: number, correctiveAction: string) => http.post<SafetyDto>(`/api/safety-records/${id}/close`, { correctiveAction }),
  incidents: (projectId: number, p: ListParams) => http.get<PagedResult<IncidentDto>>(`/api/projects/${projectId}/incidents`, p),
  reportIncident: (projectId: number, i: { incidentAt: string; incidentType: string; severity: string; location: string | null; description: string; injuredCount: number }) =>
    http.post<IncidentDto>(`/api/projects/${projectId}/incidents`, i),
  incidentStatus: (id: number, i: { status: string; rootCause: string | null; correctiveAction: string | null }) => http.post<IncidentDto>(`/api/incidents/${id}/status`, i),
};

export const equipmentApi = {
  list: (p: ListParams) => http.get<PagedResult<EquipmentListItem>>('/api/equipment', p),
  get: (id: number) => http.get<EquipmentDetail>(`/api/equipment/${id}`),
  create: (i: EquipmentInput) => http.post<EquipmentDetail>('/api/equipment', i),
  update: (id: number, i: EquipmentInput) => http.put<EquipmentDetail>(`/api/equipment/${id}`, i),
  condition: (id: number, condition: string) => http.post<EquipmentDetail>(`/api/equipment/${id}/condition`, { condition }),
  dispose: (id: number, i: DisposeInput) => http.post<EquipmentDetail>(`/api/equipment/${id}/dispose`, i),
  disposal: (id: number) => http.get<DisposalPrintDto>(`/api/equipment/${id}/disposal`),
  transfer: (id: number, i: { warehouseId: number; transferDate: string | null; note: string | null }) => http.post<EquipmentDetail>(`/api/equipment/${id}/transfer`, i),
  assign: (id: number, i: { projectId: number; fromDate: string | null; dailyRate: number | null; responsibleUserId: number | null; wbsItemId?: number | null }) => http.post<EquipmentDetail>(`/api/equipment/${id}/assign`, i),
  return: (id: number, i: { toDate: string | null; condition: string | null; warehouseId?: number | null }) => http.post<EquipmentDetail>(`/api/equipment/${id}/return`, i),
  startAssignment: (id: number) => http.post<EquipmentDetail>(`/api/equipment/${id}/start-assignment`),
  cancelPlanned: (id: number) => http.post<EquipmentDetail>(`/api/equipment/${id}/cancel-planned`),
  chargeRate: (id: number, toDate: string | null) => http.post<EquipmentDetail>(`/api/equipment/${id}/charge-rate`, { toDate }),
  usage: (id: number, i: { usageDate: string | null; hours: number; fuelLiters: number | null; operatorName: string | null; note: string | null }) => http.post<EquipmentDetail>(`/api/equipment/${id}/usage`, i),
  planMaintenance: (id: number, i: { maintenanceType: string; plannedDate: string | null; vendorPartnerId: number | null; cost: number | null; description: string | null }) =>
    http.post<EquipmentDetail>(`/api/equipment/${id}/maintenance`, i),
  completeMaintenance: (mid: number, i: { performedDate: string | null; cost: number | null; meterReading: number | null; description: string | null }) =>
    http.post<EquipmentDetail>(`/api/equipment/maintenance/${mid}/complete`, i),
  cancelMaintenance: (mid: number) => http.post<EquipmentDetail>(`/api/equipment/maintenance/${mid}/cancel`),
  addCost: (id: number, i: { projectId: number | null; costDate: string | null; costType: string; amount: number; description: string | null; wbsItemId?: number | null; costCodeId?: number | null }) => http.post<EquipmentDetail>(`/api/equipment/${id}/costs`, i),
  reverseCost: (costId: number, reason: string) => http.post<EquipmentDetail>(`/api/equipment/costs/${costId}/reverse`, { reason }),
};

/** Asset counts (biên bản kiểm kê TSCĐ, mẫu 05-TSCĐ). */
export const assetCountApi = {
  list: (p: ListParams) => http.get<PagedResult<AssetCountListItem>>('/api/asset-counts', p),
  get: (id: number) => http.get<AssetCountDetail>(`/api/asset-counts/${id}`),
  create: (i: AssetCountInput) => http.post<AssetCountDetail>('/api/asset-counts', i),
  line: (id: number, lineId: number, i: AssetCountLineInput) => http.put<AssetCountDetail>(`/api/asset-counts/${id}/lines/${lineId}`, i),
  complete: (id: number, i: { conclusion: string | null; rowVersion: string }) => http.post<AssetCountDetail>(`/api/asset-counts/${id}/complete`, i),
  cancel: (id: number, reason: string) => http.post<AssetCountDetail>(`/api/asset-counts/${id}/cancel`, { reason }),
  resolve: (id: number, lineId: number, i: ResolveCountLineInput) => http.post<AssetCountDetail>(`/api/asset-counts/${id}/lines/${lineId}/resolve`, i),
};

/** Periodic depreciation of owned equipment (V051). */
export const depreciationApi = {
  list: (year: number | null) => http.get<DepreciationRunListItem[]>('/api/equipment-depreciation', year ? { year } : undefined),
  get: (id: number) => http.get<DepreciationRunDetail>(`/api/equipment-depreciation/${id}`),
  periods: () => http.get<{ id: number; periodCode: string; startDate: string; endDate: string; isClosed: boolean }[]>('/api/equipment-depreciation/periods'),
  preview: (i: DepreciationRunInput) => http.post<DepreciationPreview>('/api/equipment-depreciation/preview', i),
  run: (i: DepreciationRunInput) => http.post<DepreciationRunDetail>('/api/equipment-depreciation', i),
  cancel: (id: number, reason: string) => http.post<DepreciationRunDetail>(`/api/equipment-depreciation/${id}/cancel`, { reason }),
};

/** Goods-receipt discrepancy records (biên bản sai lệch giao nhận). */
export const discrepancyApi = {
  list: (p: ListParams) => http.get<PagedResult<DiscrepancyListItem>>('/api/receipt-discrepancies', p),
  get: (id: number) => http.get<DiscrepancyDetail>(`/api/receipt-discrepancies/${id}`),
  po: (poId: number) => http.get<DiscrepancyPoInfo>(`/api/receipt-discrepancies/po/${poId}`),
  create: (i: DiscrepancyInput) => http.post<DiscrepancyDetail>('/api/receipt-discrepancies', i),
  update: (id: number, i: DiscrepancyInput) => http.put<DiscrepancyDetail>(`/api/receipt-discrepancies/${id}`, i),
  confirm: (id: number) => http.post<DiscrepancyDetail>(`/api/receipt-discrepancies/${id}/confirm`),
  resolve: (id: number, i: DiscrepancyResolveInput) => http.post<DiscrepancyDetail>(`/api/receipt-discrepancies/${id}/resolve`, i),
  cancel: (id: number, reason: string) => http.post<DiscrepancyDetail>(`/api/receipt-discrepancies/${id}/cancel`, { reason }),
};
