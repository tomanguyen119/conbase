// Estimating library (V076) – mirrors src/Conbase.Application/Estimates/LibraryModels.cs.

export interface LegalDocDto {
  id: number; docNo: string; title: string; docKind: string; issuer: string | null; province: string | null; issuedDate: string | null;
  effectiveFrom: string | null; effectiveTo: string | null; replacedById: number | null; replacedByNo: string | null; amendsId: number | null; amendsNo: string | null;
  amendedBy: string[]; documentId: number | null; documentName: string | null; note: string | null; isVerified: boolean; verifiedByName: string | null;
  verifiedAt: string | null; verificationNote: string | null; validity: string; validityDate: string; usable: boolean; rowVersion: string; usedBy: number;
}
export interface LegalDocInput {
  docNo: string; title: string; docKind: string; issuer: string | null; province: string | null; issuedDate: string | null; effectiveFrom: string | null;
  effectiveTo: string | null; replacedById: number | null; amendsId: number | null; documentId: number | null; note: string | null; rowVersion: string | null;
}

export interface ResourceDto {
  id: number; resourceCode: string; resourceName: string; resourceType: string; uomText: string; uomId: number | null; uomCode: string | null;
  materialId: number | null; materialCode: string | null; materialName: string | null; grade: string | null; specification: string | null;
  fuelResourceId: number | null; fuelResourceCode: string | null; fuelPerShift: number | null; isActive: boolean; rowVersion: string; usedInNorms: number; usedInPrices: number;
}
export interface ResourceInput {
  resourceCode: string; resourceName: string; resourceType: string; uomText: string; materialId: number | null; grade: string | null; specification: string | null;
  fuelResourceId: number | null; fuelPerShift: number | null; isActive: boolean; rowVersion: string | null;
}

export interface NormSetDto {
  id: number; setCode: string; setName: string; sourceType: string; legalDocumentId: number | null; legalDocNo: string | null; legalValidity: string | null;
  versionLabel: string | null; province: string | null; effectiveFrom: string | null; effectiveTo: string | null; parentSetId: number | null; parentSetCode: string | null;
  projectId: number | null; projectCode: string | null; description: string | null; status: string; legalOverrideReason: string | null; publishedAt: string | null;
  publishedByName: string | null; norms: number; components: number; editable: boolean; rowVersion: string; createdAt: string;
}
export interface NormSetInput {
  setCode: string; setName: string; sourceType: string; legalDocumentId: number | null; versionLabel: string | null; province: string | null;
  effectiveFrom: string | null; effectiveTo: string | null; projectId: number | null; description: string | null; copyFromSetId: number | null; rowVersion: string | null;
}
export interface NormListItem { id: number; normCode: string; workName: string; uomText: string; chapter: string | null; components: number; sourceNormId: number | null; changed: boolean }
export interface NormComponentDto {
  id: number; resourceId: number; resourceCode: string; resourceName: string; resourceType: string; uomText: string; componentType: string; consumption: number;
  sortOrder: number; note: string | null; sourceConsumption: number | null;
  /** D4-01: material wastage rate (%) declared by the enterprise; null = none. */
  wastagePct?: number | null;
}
export interface NormDto {
  id: number; normSetId: number; setCode: string; sourceType: string; setStatus: string; normCode: string; workName: string; uomText: string; uomId: number | null;
  chapter: string | null; workContent: string | null; techNote: string | null; sourceNormId: number | null; sourceSetCode: string | null; editable: boolean;
  components: NormComponentDto[];
}
export interface NormComponentInput { resourceId: number; componentType: string; consumption: number; note: string | null; wastagePct?: number | null }
export interface NormInput {
  normCode: string; workName: string; uomText: string; chapter: string | null; workContent: string | null; techNote: string | null; components: NormComponentInput[];
}
export interface NormHit {
  normId: number; normSetId: number; setCode: string; setName: string; sourceType: string; setStatus: string; normCode: string; workName: string; uomText: string;
  chapter: string | null; score: number; match: string;
}
export interface NormCompareSide { normId: number; normSetId: number; setCode: string; sourceType: string; setStatus: string; workName: string; uomText: string; components: NormComponentDto[] }
export interface NormCompareResult { normCode: string; sides: NormCompareSide[] }

export interface PriceSetDto {
  id: number; setCode: string; setName: string; sourceType: string; province: string | null; area: string | null; periodFrom: string | null; periodTo: string | null;
  publishedDate: string | null; legalDocumentId: number | null; legalDocNo: string | null; legalValidity: string | null; projectId: number | null; projectCode: string | null;
  partnerId: number | null; partnerName: string | null; currencyCode: string; description: string | null; status: string; legalOverrideReason: string | null;
  publishedAt: string | null; publishedByName: string | null; prices: number; editable: boolean; rowVersion: string; createdAt: string;
}
export interface PriceSetInput {
  setCode: string; setName: string; sourceType: string; province: string | null; area: string | null; periodFrom: string | null; periodTo: string | null;
  publishedDate: string | null; legalDocumentId: number | null; projectId: number | null; partnerId: number | null; currencyCode: string; description: string | null;
  copyFromSetId: number | null; rowVersion: string | null;
}
export interface ResourcePriceDto {
  id: number; resourceId: number; resourceCode: string; resourceName: string; resourceType: string; uomText: string; unitPrice: number; vatPct: number | null;
  note: string | null; updatedAt: string;
}
export interface PriceUpsert { resourceId: number; unitPrice: number; vatPct: number | null; note: string | null }
export interface PriceBatchResult { saved: number; deleted: number; prices: number }
export interface PriceCompareRow {
  resourceId: number; resourceCode: string; resourceName: string; resourceType: string; uomText: string; priceA: number | null; priceB: number | null;
  diff: number | null; diffPct: number | null;
}
export interface PriceCompareResult { setA: number; setACode: string; setB: number; setBCode: string; same: number; changed: number; onlyA: number; onlyB: number; rows: PriceCompareRow[] }

export interface ImportIssue { row: number; message: string }
export interface ImportResource { code: string | null; name: string; resourceType: string; uomText: string }
export interface ImportPreview {
  fileName: string; rows: number; norms: number; components: number; prices: number; newNorms: number; replacedNorms: number; existingResources: number;
  newResources: ImportResource[]; errors: ImportIssue[]; notes: string[];
}
export interface ImportResult { norms: number; components: number; prices: number; createdResources: number; newNorms: number; replacedNorms: number }

// ------------------------------------------------------------------ D4-01 (V115): machine shift / labour price build-ups of a company price book
export type BuildUpKind = 'MACHINE' | 'LABOR';
export interface BuildUpCrewDto { buildUpId: number; laborResourceId: number; resourceCode: string; resourceName: string; quantity: number; unitPrice: number | null }
export interface PriceBuildUpDto {
  id: number; priceSetId: number; resourceId: number; resourceCode: string; resourceName: string; resourceType: string; uomText: string; kind: BuildUpKind;
  originalPrice: number | null; salvageValue: number | null; depreciationPct: number | null; repairPct: number | null; otherPct: number | null;
  shiftsPerYear: number | null; fuelAuxCoef: number | null; fuelResourceId: number | null; fuelCode: string | null; fuelPerShift: number | null;
  baseWage: number | null; gradeCoef: number | null; allowancePct: number | null; allowanceAmount: number | null; workingDays: number | null;
  depreciationCost: number | null; repairCost: number | null; fuelCost: number | null; operatorCost: number | null; otherCost: number | null;
  unitPrice: number; currentPrice: number | null; legalDocumentId: number | null; note: string | null; computedAt: string;
  stale: boolean; staleReason: string | null; crew: BuildUpCrewDto[];
}
export interface PriceBuildUpInput {
  kind: BuildUpKind; originalPrice: number | null; salvageValue: number | null; depreciationPct: number | null; repairPct: number | null; otherPct: number | null;
  shiftsPerYear: number | null; fuelAuxCoef: number | null; crew: { laborResourceId: number; quantity: number }[] | null;
  baseWage: number | null; gradeCoef: number | null; allowancePct: number | null; allowanceAmount: number | null; workingDays: number | null;
  legalDocumentId: number | null; note: string | null;
}
