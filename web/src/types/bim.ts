// S5 – Project Digital Twin. Mirrors Conbase.Application.Bim DTOs.
export type Discipline = 'ARCHITECTURE' | 'STRUCTURE' | 'MEP' | 'CIVIL' | 'COORDINATION' | 'OTHER';
export type VersionStatus = 'PENDING' | 'PROCESSING' | 'READY' | 'FAILED';
export type MappingStatus = 'ACTIVE' | 'ORPHANED' | 'REMOVED';
export type TargetType = 'WBS' | 'BOQ_ITEM' | 'COST_CODE' | 'MATERIAL' | 'PO' | 'CONTRACT' | 'DOCUMENT' | 'ISSUE' | 'QUALITY' | 'ACCEPTANCE' | 'VARIATION';
export type FourDStatus = 'NO_SCHEDULE' | 'NOT_STARTED' | 'PLANNED_ACTIVE' | 'IN_PROGRESS' | 'DELAYED' | 'COMPLETED' | 'UNMAPPED';
export type GroupBy = 'STOREY' | 'IFC_TYPE' | 'WBS' | 'ELEMENT';

export interface BimModelDto {
  id: number; projectId: number; projectCode: string; projectName: string; modelCode: string; modelName: string; discipline: Discipline;
  description: string | null; status: 'ACTIVE' | 'ARCHIVED'; currentVersionId: number | null; currentVersionNo: number | null; elementCount: number;
  versionCount: number; latestVersionStatus: VersionStatus | null; createdAt: string; rowVersion: string;
}
export interface ModelVersionDto {
  id: number; modelId: number; versionNo: number; documentId: number; fileName: string; fileSize: number; ifcSchema: string | null; lengthUnit: string | null;
  status: VersionStatus; entityCount: number; elementCount: number; storeyCount: number; propertyCount: number; warnings: string[]; error: string | null;
  changeNote: string | null; processedAt: string | null; createdAt: string; createdByName: string | null; jobStatus: string | null; jobAttempts: number;
  jobStage: string | null; isCurrent: boolean;
}
export interface StoreyDto { id: number; expressId: number; globalId: string; name: string | null; elevation: number | null; sortOrder: number; elementCount: number }
export interface TypeCountDto { ifcType: string; count: number }
export interface MappingStatDto { targetType: TargetType; status: MappingStatus; count: number }
export interface BimModelDetail {
  model: BimModelDto; versions: ModelVersionDto[]; storeys: StoreyDto[]; types: TypeCountDto[]; mappings: MappingStatDto[]; mappedElements: number;
}
export interface BimModelInput { modelCode: string; modelName: string; discipline: Discipline; description: string | null }

export interface ElementDto {
  id: number; expressId: number; globalId: string; ifcType: string; name: string | null; objectType: string | null; tag: string | null; storeyId: number | null;
  storeyName: string | null; typeName: string | null; material: string | null; length: number | null; area: number | null; volume: number | null;
  weight: number | null; quantity: number | null; mappingCount: number;
}
export interface ElementPropertyDto { setName: string; name: string; value: string | null; numericValue: number | null; kind: 'P' | 'T' | 'Q' }
export interface MappingDto {
  id: number; modelId: number; globalId: string; targetType: TargetType; targetId: number; targetCode: string | null; targetName: string | null;
  targetStatus: string | null; hidden: boolean; status: MappingStatus; note: string | null; validFromVersionNo: number; lastSeenVersionNo: number;
  createdAt: string; createdByName: string | null; elementName: string | null; ifcType: string | null;
}
export interface MappingChangeDto {
  id: number; mappingId: number; versionNo: number | null; action: 'CREATED' | 'ORPHANED' | 'RESTORED' | 'REMAPPED' | 'REMOVED'; oldGlobalId: string | null;
  newGlobalId: string | null; note: string | null; createdAt: string; createdByName: string | null;
}
export interface ElementWbsStatus {
  wbsItemId: number; wbsCode: string; wbsName: string; plannedStart: string | null; plannedEnd: string | null; actualPct: number; status: FourDStatus;
}
export interface ElementCostDto { boqValue: number | null; budget: number | null; committed: number | null; actual: number | null; forecast: number | null; basis: string }
export interface ElementDetailDto {
  element: ElementDto; modelId: number; versionId: number; versionNo: number; properties: ElementPropertyDto[]; mappings: MappingDto[];
  schedule: ElementWbsStatus[]; fourDStatus: FourDStatus; cost: ElementCostDto | null; history: MappingChangeDto[]; propertiesTruncated: boolean;
}
export interface MappingCreateResult { created: number; alreadyMapped: number; mappings: MappingDto[] }
export interface TargetOptionDto { id: number; code: string; name: string; extra: string | null }
export interface OrphanDto { mapping: MappingDto; lastSeen: ElementDto | null; suggestions: ElementDto[] }
export interface CompareItemDto { globalId: string; change: 'ADDED' | 'REMOVED' | 'CHANGED'; ifcType: string; name: string | null; tag: string | null; storeyName: string | null; activeMappings: number }
export interface VersionCompareDto {
  fromVersionId: number; fromVersionNo: number; toVersionId: number; toVersionNo: number; added: number; removed: number; changed: number; unchanged: number;
  mappingsOnRemoved: number; items: CompareItemDto[]; truncated: boolean;
}
export interface ViewpointDto {
  id: number; modelId: number; versionId: number; versionNo: number; name: string; camera: string; state: string | null; createdAt: string; createdBy: number;
  createdByName: string | null;
}
export interface WbsProgressDto {
  id: number; wbsCode: string; wbsName: string; plannedStart: string | null; plannedEnd: string | null; actualStart: string | null; actualEnd: string | null;
  plannedPct: number; actualPct: number; verifiedEntries: number; status: FourDStatus; critical: boolean; totalFloatDays: number | null; elementCount: number;
}
export interface FourDDto {
  projectId: number; modelId: number; versionId: number; date: string; summary: Record<string, number>; elements: Record<string, string[]>;
  wbs: WbsProgressDto[]; unmappedElements: number; criticalPath: number[]; scheduleMessage: string | null; scheduleStart: string | null;
  scheduleEnd: string | null; notes: string[];
}
export interface WbsDependencyDto { id: number; predecessorId: number; predecessorCode: string; successorId: number; successorCode: string; dependencyType: string; lagDays: number }
export interface CostRowDto {
  key: string; label: string; elementCount: number; boqValue: number | null; budget: number | null; committed: number | null; actual: number | null;
  forecast: number | null; variance: number | null;
}
export interface FiveDDto {
  projectId: number; modelId: number; versionId: number; groupBy: GroupBy; rows: CostRowDto[]; allocated: CostRowDto; unallocated: CostRowDto;
  projectTotal: CostRowDto; mappedElements: number; rowsTruncated: boolean; notes: string[];
}
export interface QuantityCheckLineDto {
  boqItemId: number; boqNo: string; itemNo: string; description: string; uom: string | null; boqQuantity: number; modelQuantity: number | null; basis: string;
  differencePct: number | null; flag: string; elementCount: number;
}
export interface QuantityCheckDto { modelId: number; versionId: number; lines: QuantityCheckLineDto[]; notes: string[] }
