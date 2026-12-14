/** S6 – Project Benchmark. Mirrors Conbase.Application.Benchmark DTOs. */
export type MetricGroup = 'COST' | 'SCHEDULE' | 'PRODUCTIVITY' | 'QUALITY' | 'FINANCIAL' | 'SUPPLIER';
export type Direction = 'LOWER_BETTER' | 'HIGHER_BETTER' | 'NEUTRAL';
export type Position = 'BETTER' | 'WORSE' | 'TYPICAL' | 'LOW' | 'HIGH';

export interface DefinitionDto {
  code: string; metricGroup: MetricGroup; subject: 'PROJECT' | 'PARTNER'; name: string; definition: string; formula: string; unit: string;
  dataSource: string; dataPeriod: string; comparisonCondition: string; direction: Direction; requiresArea: boolean; completedOnly: boolean;
  minSample: number; consentCategory: string | null; sortOrder: number;
}
export interface OptionDto { code: string; name: string }
export interface DefinitionCatalog {
  definitions: DefinitionDto[]; hiddenGroups: string[]; regions: OptionDto[]; deliveryMethods: OptionDto[]; areaBands: OptionDto[]; valueBands: OptionDto[];
  projectTypes: OptionDto[]; pricingTypes: string[]; limitations: string[];
}

export interface BenchmarkProfileInput {
  grossFloorArea: number | null; floorsAbove: number | null; floorsBelow: number | null; region: string | null; province: string | null;
  deliveryMethod: string | null; benchmarkExcluded: boolean; benchmarkExcludedReason: string | null;
}
export interface ProjectProfileRow {
  id: number; companyId: number; projectCode: string; projectName: string; status: string; projectTypeCode: string | null; projectTypeName: string | null;
  grossFloorArea: number | null; floorsAbove: number | null; floorsBelow: number | null; region: string | null; province: string | null; deliveryMethod: string | null;
  benchmarkExcluded: boolean; benchmarkExcludedReason: string | null; contractValue: number; startDate: string | null; plannedEndDate: string | null;
  actualEndDate: string | null; pricingType: string | null;
}
export interface ProfileDto { project: ProjectProfileRow; areaBand: string | null; valueBand: string | null; missing: string[]; comparable: boolean }

export interface DataSetDto {
  id: number; asOfDate: string; triggerType: string; projectCount: number; partnerCount: number; validCount: number; excludedCount: number;
  sharedCount: number; isCurrent: boolean; createdAt: string; createdByName: string | null;
}

export interface CompareRequest {
  projectId?: number | null; projectTypeCode?: string | null; areaBand?: string | null; valueBand?: string | null; region?: string | null;
  startYearFrom?: number | null; startYearTo?: number | null; pricingType?: string | null; deliveryMethod?: string | null; metrics?: string[] | null;
  includeIndustry?: boolean; dataSetId?: number | null;
}
export interface Stats { n: number; min: number | null; p25: number; median: number; p75: number; max: number | null; mean: number }
export interface SubjectValue {
  value: number | null; status: 'VALID' | 'EXCLUDED'; exclusionReason: string | null; numerator: number | null; denominator: number | null; sourceCount: number;
  percentRank: number | null; position: Position | null;
}
export interface PeerValue { projectId: number; projectCode: string; projectName: string; value: number; sourceCount: number }
export interface ReasonCount { reason: string; count: number }
export interface IndustryStats {
  status: 'DISABLED' | 'NO_CONSENT' | 'NOT_COMPARABLE' | 'INSUFFICIENT' | 'OK'; message: string; projectCount: number | null;
  p25: number | null; median: number | null; p75: number | null; cell: string | null;
}
export interface MetricResult {
  definition: DefinitionDto; sampleSize: number; requiredSample: number; sufficient: boolean; restricted: boolean; stats: Stats | null;
  subject: SubjectValue | null; peers: PeerValue[]; hiddenPeers: number; excludedCount: number; excludedReasons: ReasonCount[];
  industry: IndustryStats | null; message: string;
}
export interface CriteriaDto {
  projectTypeCode: string; projectTypeName: string | null; areaBand: string | null; valueBand: string | null; region: string | null;
  startYearFrom: number | null; startYearTo: number | null; pricingType: string | null; deliveryMethod: string | null;
}
export interface CompareResult {
  dataSetId: number; asOfDate: string; criteria: CriteriaDto; projectId: number | null; projectCode: string | null; projectName: string | null;
  candidateProjects: number; metrics: MetricResult[]; hiddenGroups: string[]; notes: string[];
}
export interface CostCodeLine { costCode: string; costName: string; amount: number; perM2: number | null; peerMedianPerM2: number | null; peerCount: number; sharePct: number | null }
export interface ProjectBenchmarkDto {
  profile: ProfileDto; dataSet: DataSetDto | null; comparison: CompareResult | null; notComparableReason: string | null; costByCode: CostCodeLine[]; canSeeCost: boolean;
}

export interface ComparisonListItem {
  id: number; comparisonNo: string; title: string; projectId: number | null; projectCode: string | null; dataSetId: number; asOfDate: string;
  status: 'ACTIVE' | 'ARCHIVED'; createdAt: string; createdByName: string | null; createdBy: number;
}
export interface ComparisonDetail { header: ComparisonListItem; result: CompareResult }

export interface RankingItem {
  projectId: number; projectCode: string; projectName: string; status: string; value: number; peerGroup: string; peerCount: number;
  peerMedian: number | null; peerP75: number | null; percentRank: number | null; position: Position | null;
}
export interface RankingResult {
  definition: DefinitionDto; dataSetId: number | null; asOfDate: string | null; items: RankingItem[]; excludedCount: number; excludedReasons: ReasonCount[]; message: string;
}
export interface CostRiskItem {
  projectId: number; projectCode: string; projectName: string; grossFloorArea: number; exposurePerM2: number; budgetPerM2: number | null;
  peerMedian: number; peerP75: number; peerCount: number; peerGroup: string; evidence: string[];
}
export interface CostRiskResult { dataSetId: number | null; asOfDate: string | null; atRisk: CostRiskItem[]; checked: number; notChecked: ReasonCount[]; message: string }

export interface SupplierMetric { value: number | null; status: 'VALID' | 'EXCLUDED'; exclusionReason: string | null; sourceCount: number; numerator: number | null; denominator: number | null }
export interface SupplierRow {
  partnerId: number; partnerCode: string; partnerName: string; isSupplier: boolean; isSubcontractor: boolean; metrics: Record<string, SupplierMetric>;
  evaluationScore: number | null; evaluations: number;
}
export interface SupplierRanking { dataSetId: number | null; asOfDate: string | null; definitions: DefinitionDto[]; partners: SupplierRow[]; minSourceCount: number; message: string }

export interface ConsentState {
  category: string; name: string; decision: 'GRANTED' | 'REVOKED' | 'NOT_DECIDED'; policyVersion: string | null; decidedAt: string | null;
  decidedByName: string | null; contributedValues: number;
}
export interface ConsentHistoryItem { id: number; category: string; decision: 'GRANTED' | 'REVOKED'; policyVersion: string; note: string | null; decidedAt: string; decidedByName: string | null }
export interface ConsentDto {
  poolEnabled: boolean; policyVersion: string; policyText: string; categories: ConsentState[]; history: ConsentHistoryItem[]; minEnterprises: number; minProjects: number;
}
export interface ConsentInput { decisions: { category: string; granted: boolean }[]; policyVersion: string; note: string | null }
