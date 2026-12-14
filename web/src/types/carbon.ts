/** S7 – Sustainability & Carbon. Emission = activity data × emission factor; values are kg CO2e. */

export type CalcStatus = 'PENDING' | 'CALCULATED' | 'MISSING_FACTOR' | 'UNIT_MISMATCH' | 'MISSING_DATA';
export type VerificationStatus = 'UNVERIFIED' | 'VERIFIED';

export interface Option { code: string; name: string }
export interface SubTypeOption { activityType: string; subType: string; unit: string; factorCode: string }

export interface CarbonCatalog {
  activityTypes: Option[]; manualTypes: string[]; fuelTypes: Option[]; equipmentFuelTypes: Option[]; boundaries: Option[]; dataQualities: Option[];
  units: Option[]; scopeCategories: Option[]; subTypes: SubTypeOption[]; materialCategories: Option[]; disclaimer: string;
}

export interface FactorDto {
  id: number; factorCode: string; name: string; activityType: string; materialId: number | null; materialCode: string | null; materialName: string | null;
  materialCategoryId: number | null; materialCategoryName: string | null; fuelType: string | null; subType: string | null; unit: string; value: number;
  gasBasis: string; source: string; sourceYear: number; versionLabel: string; method: string; boundary: string; region: string | null; validFrom: string;
  validTo: string | null; verificationStatus: VerificationStatus; verifiedByName: string | null; verifiedAt: string | null; verificationDocumentId: number | null;
  verificationNote: string | null; status: 'ACTIVE' | 'RETIRED'; retiredReason: string | null; supersedesId: number | null; supersedesCode: string | null;
  note: string | null; createdAt: string; createdByName: string | null; createdBy: number; usedBy: number;
}

export interface FactorInput {
  factorCode: string; name: string; activityType: string; materialId?: number | null; materialCategoryId?: number | null; fuelType?: string | null;
  subType?: string | null; unit: string; value: number | null; gasBasis: string; source: string; sourceYear: number | null; versionLabel: string; method: string;
  boundary: string; region?: string | null; validFrom: string; validTo?: string | null; supersedesId?: number | null; note?: string | null;
}

export interface ActivityInput {
  activityType: string; scopeHint?: string | null; activityDate: string; periodFrom?: string | null; periodTo?: string | null; quantity: number | null; unit: string;
  hours?: number | null; equipmentId?: number | null; partnerId?: number | null; fuelType?: string | null; subType?: string | null; wbsItemId?: number | null;
  location?: string | null; description?: string | null; documentId?: number | null; dataQuality: string;
}

export interface ActivityDto {
  id: number; projectId: number; projectCode: string; recordNo: string; activityType: string; scope: 1 | 2 | 3; scopeCategory: string; sourceType: string;
  sourceId: number | null; sourceRef: string | null; activityDate: string; periodFrom: string | null; periodTo: string | null; quantity: number; unit: string;
  hours: number | null; materialId: number | null; materialCode: string | null; materialName: string | null; equipmentId: number | null;
  equipmentCode: string | null; equipmentName: string | null; partnerId: number | null; partnerName: string | null; fuelType: string | null;
  subType: string | null; wbsItemId: number | null; wbsCode: string | null; location: string | null; description: string | null; documentId: number | null;
  documentNo: string | null; dataQuality: string; calcStatus: CalcStatus; calcNote: string | null; factorId: number | null; factorCode: string | null;
  emissionKg: number | null; calculatedAt: string | null; verificationStatus: VerificationStatus; verifiedByName: string | null; verifiedAt: string | null;
  status: 'ACTIVE' | 'VOID'; voidReason: string | null; createdAt: string; createdBy: number | null; createdByName: string | null; rowVersion: string;
}

export interface EmissionRecordDto {
  id: number; activityId: number; recordNo: string; activityType: string; scope: number; activityDate: string; factorId: number; factorCode: string;
  factorName: string; factorSource: string; factorSourceYear: number; factorVersion: string; factorBoundary: string; factorVerification: VerificationStatus;
  quantity: number; unit: string; conversionFactor: number; factorUnit: string; factorValue: number; emissionKg: number; method: string; isCurrent: boolean;
  calculatedAt: string; calculatedByName: string | null;
}

export interface ActivityDetail { activity: ActivityDto; history: EmissionRecordDto[] }
export interface SyncResult { added: number; updated: number; voided: number; calculated: number; notCalculated: number; changed: number }

export interface ScopeTotal { scope: number; emissionKg: number; records: number }
export interface NamedTotal { id: number | null; code: string; name: string; emissionKg: number; records: number }
export interface MonthTotal { month: string; scope1Kg: number; scope2Kg: number; scope3Kg: number }
export interface StatusCount { status: CalcStatus; records: number }
export interface MissingFactorGroup { activityType: string; key: string; keyName: string; unit: string; records: number; quantity: number; firstDate: string; lastDate: string }
export interface MissingDataItem { activityId: number; recordNo: string; activityType: string; status: CalcStatus; note: string | null }
export interface ProjectIntensity { projectId: number; projectCode: string; projectName: string; emissionKg: number; grossFloorArea: number | null; kgPerM2: number | null }
export interface TargetProgress {
  id: number; targetYear: number; scope: number | null; targetType: 'ABSOLUTE' | 'INTENSITY'; targetValue: number; actual: number | null;
  pctOfTarget: number | null; note: string | null; projectId: number | null;
}
export interface Completeness {
  total: number; calculated: number; notCalculated: number; calculatedPct: number; verified: number; verifiedPct: number; estimatedSharePct: number;
  byStatus: StatusCount[];
}
export interface DashboardDto {
  from: string | null; to: string | null; projectId: number | null; projectCode: string | null; totalKg: number; byScope: ScopeTotal[];
  byCategory: NamedTotal[]; byProject: NamedTotal[]; byMaterial: NamedTotal[]; byEquipment: NamedTotal[]; bySubcontractor: NamedTotal[];
  monthly: MonthTotal[]; grossFloorArea: number | null; kgPerM2: number | null; intensity: ProjectIntensity[]; completeness: Completeness;
  missingFactors: MissingFactorGroup[]; missingData: MissingDataItem[]; targets: TargetProgress[]; assumptions: string[]; disclaimer: string;
}

export interface AnomalyDto {
  kind: string; severity: 'WARNING' | 'INFO'; projectId: number | null; projectCode: string | null; equipmentId: number | null; equipmentCode: string | null;
  activityId: number | null; recordNo: string | null; date: string | null; message: string; evidence: string[];
}
export interface SuggestionDto { code: string; title: string; detail: string; evidence: string[] }
export interface InsightDto { anomalies: AnomalyDto[]; suggestions: SuggestionDto[]; note: string }

export interface MaterialOptionInput { label?: string | null; materialId: number | null; quantity: number | null; unit?: string | null }
export interface MaterialOptionResult {
  label: string; materialId: number; materialCode: string; materialName: string; quantity: number; unit: string; status: CalcStatus; note: string | null;
  factorCode: string | null; factorSource: string | null; factorSourceYear: number | null; emissionKg: number | null; differenceKg: number | null;
}
export interface MaterialOptionsResult { options: MaterialOptionResult[]; note: string }

export interface TargetInput {
  projectId?: number | null; targetYear: number | null; scope?: number | null; targetType: string; targetValue: number | null; baselineValue?: number | null;
  baselineYear?: number | null; note?: string | null;
}
export interface TargetDto {
  id: number; projectId: number | null; projectCode: string | null; targetYear: number; scope: number | null; targetType: 'ABSOLUTE' | 'INTENSITY';
  targetValue: number; baselineValue: number | null; baselineYear: number | null; note: string | null; status: 'ACTIVE' | 'ARCHIVED'; createdAt: string;
  createdByName: string | null;
}

export interface ReportInput { title: string; projectId?: number | null; periodFrom: string; periodTo: string }
export interface ReportListItem {
  id: number; reportNo: string; title: string; projectId: number | null; projectCode: string | null; periodFrom: string; periodTo: string;
  status: 'DRAFT' | 'ARCHIVED'; createdAt: string; createdByName: string | null;
}
export interface FactorUsed {
  factorCode: string; name: string; activityType: string; value: number; unit: string; gasBasis: string; source: string; sourceYear: number;
  versionLabel: string; method: string; boundary: string; verificationStatus: VerificationStatus; records: number;
}
export interface ReportContent {
  status: string; disclaimer: string; figures: DashboardDto; factors: FactorUsed[]; assumptions: string[]; dataGaps: string[]; notIncluded: string[];
  generatedAt: string;
}
export interface ReportDto { header: ReportListItem; content: ReportContent }

export interface EquipmentFuelDto { id: number; equipmentCode: string; equipmentName: string; ownershipType: string; fuelType: string | null }
