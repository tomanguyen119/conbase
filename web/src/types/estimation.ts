/** Estimate dossiers, the estimate sheet, quantity takeoff and comparison (docs/19, V075) – mirrors Conbase.Application.Estimates. */

export interface EstimateTypeDto {
  fileType: string; boqType: string; isEnabled: boolean; displayName: string; defaultName: string; description: string | null;
  showTakeoff: boolean; allowVariants: boolean; isCustomized: boolean;
}
export interface EstimateTypeInput { isEnabled: boolean; displayName: string | null; description: string | null; showTakeoff: boolean; allowVariants: boolean }

export interface EstimateFileListItem {
  id: number; fileNo: string; fileName: string; fileType: string; projectId: number | null; projectCode: string | null; projectName: string | null;
  tenderPackageId: number | null; packageCode: string | null; packageName: string | null; status: string; variants: number; versions: number;
  currentTotal: number | null; currencyCode: string; createdAt: string; createdByName: string | null;
}

export interface EstimateVersionDto {
  boqId: number; boqNo: string; variantCode: string; variantName: string | null; versionNo: number; status: string; isLocked: boolean;
  totalAmount: number; items: number; revisionNote: string | null; sourceBoqId: number | null; createdAt: string; createdByName: string | null; contentRevision: number;
}

export interface EstimateFileDetail {
  id: number; fileNo: string; fileName: string; fileType: string; boqType: string; projectId: number | null; projectCode: string | null; projectName: string | null;
  tenderPackageId: number | null; packageCode: string | null; packageName: string | null; workItemName: string | null; investorPartnerId: number | null;
  investorPartnerName: string | null; investorName: string | null; location: string | null; fundingSource: string | null; workType: string | null; workGrade: string | null;
  currencyCode: string; preparedBy: string | null; checkedBy: string | null; approverUserId: number | null; approverName: string | null; preparedDate: string | null;
  description: string | null; status: string; rowVersion: string; createdBy: number | null; createdAt: string; versions: EstimateVersionDto[];
}

export interface EstimateFileInput {
  fileName: string; fileType: string; projectId: number | null; tenderPackageId: number | null; currencyCode?: string | null;
  workItemName?: string | null; investorPartnerId?: number | null; investorName?: string | null; location?: string | null; fundingSource?: string | null;
  workType?: string | null; workGrade?: string | null; preparedBy?: string | null; checkedBy?: string | null; approverUserId?: number | null;
  preparedDate?: string | null; description?: string | null; quantityDecimals?: number | null; firstVariantName?: string | null; rowVersion?: string | null;
}

export interface BoqSheetRow {
  id: number; parentItemId: number | null; itemNo: string; itemType: string; workCode: string | null; description: string; specification: string | null;
  uomId: number | null; uomCode: string | null; quantity: number; unitPrice: number; amount: number; quantitySource: 'MANUAL' | 'TAKEOFF' | string;
  materialId: number | null; materialCode: string | null; costCodeId: number | null; costCode: string | null; wbsItemId: number | null; wbsCode: string | null;
  sortOrder: number; note: string | null; takeoffLines: number;
}

export interface BoqSheet {
  boqId: number; boqNo: string; boqName: string; boqType: string; versionNo: number; status: string; editable: boolean; contentRevision: number;
  quantityDecimals: number; totalAmount: number; currencyCode: string; total: number; offset: number; rows: BoqSheetRow[];
}

export interface BoqSheetRowInput {
  id: number | null; key: string | null; parentItemId: number | null; parentKey: string | null; itemNo: string; itemType: string; description: string;
  specification: string | null; uomId: number | null; quantity: number; unitPrice: number; materialId: number | null; costCodeId: number | null; sortOrder: number;
  wbsItemId: number | null; workCode: string | null; note: string | null;
}
export interface BoqBatchInput { baseRevision: number; upserts: BoqSheetRowInput[]; deletes: number[] }
export interface BoqBatchResult { contentRevision: number; totalAmount: number; rows: BoqSheetRow[]; deleted: number[]; keys: Record<string, number> }

export interface TakeoffLineDto {
  id: number; sortOrder: number; description: string | null; formula: string | null; d1: number | null; d2: number | null; d3: number | null; count: number | null;
  result: number; isDeduction: boolean; floor: string | null; zone: string | null; subZone: string | null; componentType: string | null; drawingRef: string | null; note: string | null;
}
export interface TakeoffLineInput {
  description: string | null; formula: string | null; d1: number | null; d2: number | null; d3: number | null; count: number | null; isDeduction: boolean;
  floor: string | null; zone: string | null; subZone: string | null; componentType: string | null; drawingRef: string | null; note: string | null;
}
export interface TakeoffDto {
  boqItemId: number; itemNo: string; description: string; uomCode: string | null; quantitySource: string; quantity: number; quantityDecimals: number;
  editable: boolean; lines: TakeoffLineDto[];
}
export interface TakeoffSaveResult { takeoff: TakeoffDto; row: BoqSheetRow; contentRevision: number; totalAmount: number }

export interface BoqCompareRow {
  status: 'SAME' | 'CHANGED' | 'ADDED' | 'REMOVED'; itemType: string; itemNo: string; workCode: string | null; description: string; uomCode: string | null;
  quantityA: number | null; quantityB: number | null; unitPriceA: number | null; unitPriceB: number | null; amountA: number | null; amountB: number | null;
  deltaQuantity: number; deltaAmount: number; itemIdA: number | null; itemIdB: number | null;
}
export interface BoqCompareSide { id: number; boqNo: string; boqName: string; variantCode: string | null; versionNo: number; status: string; totalAmount: number; currencyCode: string }
export interface BoqCompareResult { a: BoqCompareSide; b: BoqCompareSide; added: number; removed: number; changed: number; same: number; deltaTotal: number; rows: BoqCompareRow[] }
