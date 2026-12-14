/** S9 – Unified Intelligence. Every number carries what it is (actual / plan / forecast / inferred / confirmed), when it was read and where it came from. */
export type DataKind = 'ACTUAL' | 'FORECAST' | 'INFERRED' | 'CONFIRMED' | 'PLAN';
export type RiskBand = 'OK' | 'WATCH' | 'HIGH' | 'CRITICAL' | 'INSUFFICIENT';
export type RiskLevel = 'LOW' | 'WATCH' | 'HIGH' | 'CRITICAL' | 'UNKNOWN';
export type RiskDomain = 'SCHEDULE' | 'COST' | 'CASH' | 'CONTRACT' | 'FIELD' | 'CLIENT';

export interface RiskSource { label: string; route: string | null }
export interface RiskFactor {
  code: string; domain: RiskDomain; title: string; level: RiskBand; score: number; value: string | null; threshold: string | null; explanation: string;
  dataKind: DataKind; asOf: string; source: RiskSource; missing: string[];
}
export interface VisibleAssessment {
  projectId: number; projectCode: string; projectName: string; projectStatus: string; computedAt: string | null; snapshotDate: string | null; source: string | null;
  overallScore: number; overallLevel: RiskLevel; assessed: number; insufficient: number; factors: RiskFactor[]; hiddenDomains: RiskDomain[]; stale: boolean;
}

export interface RecommendationEvidence {
  factorCode: string; domain: RiskDomain; title: string; level: RiskBand; value: string | null; dataKind: DataKind; asOf: string; sourceLabel: string; route: string | null;
}
export type RecommendationStatus = 'OPEN' | 'ACKNOWLEDGED' | 'DISMISSED' | 'RESOLVED';
export interface RecommendationDto {
  id: number; projectId: number; projectCode: string; projectName: string; ruleCode: string; severity: 'LOW' | 'MEDIUM' | 'HIGH'; title: string; explanation: string;
  actionText: string; actionRoute: string | null; domains: RiskDomain[]; evidence: RecommendationEvidence[]; status: RecommendationStatus; firstDetectedAt: string;
  lastDetectedAt: string; decidedAt: string | null; decidedByName: string | null; decisionNote: string | null; resolvedAt: string | null; rowVersion: string;
}
export interface RecommendationDecisionInput { status: 'OPEN' | 'ACKNOWLEDGED' | 'DISMISSED'; note?: string | null; rowVersion?: string | null }

export interface Project360Fact { label: string; value: string | null; dataKind: DataKind; asOf: string | null; sourceLabel: string; note: string | null }
export interface Project360Section { domain: string; title: string; visible: boolean; hiddenReason: string | null; level: string | null; facts: Project360Fact[]; route: string | null }
export interface RiskTrendPoint { date: string; score: number; level: RiskLevel }
export interface Project360Dto {
  projectId: number; projectCode: string; projectName: string; projectStatus: string; progressPercent: number; asOf: string; risk: VisibleAssessment;
  sections: Project360Section[]; recommendations: RecommendationDto[]; summary: string[]; trend: RiskTrendPoint[];
}

export interface PortfolioRiskItem {
  projectId: number; projectCode: string; projectName: string; projectStatus: string; progressPercent: number; managerName: string | null; isMine: boolean;
  snapshotDate: string | null; overallScore: number; overallLevel: RiskLevel; topIssues: string[]; insufficient: number; openRecommendations: number;
}
export interface LevelCount { level: RiskLevel; count: number }
export interface PortfolioRiskDto { asOf: string; projects: number; byLevel: LevelCount[]; items: PortfolioRiskItem[]; notAssessed: number }
export interface PortfolioQuery { mine?: boolean; level?: string; search?: string }

export interface CeoSection { key: string; title: string; visible: boolean; hiddenReason: string | null; dataKind: DataKind | null; asOf: string | null; route: string | null }
export interface CeoPortfolio { projects: number; active: number; planning: number; completed: number; contractValue: number; avgProgress: number; delayed: number }
export interface CeoProfitProject {
  projectId: number; projectCode: string; projectName: string; marginPct: number | null; budgetedMarginPct: number | null; marginChange30d: number | null;
  projectedProfit: number | null; snapshotDate: string | null;
}
export interface CeoProfit {
  revenueAtCompletion: number; projectedProfit: number; marginPct: number | null; projectsWithForecast: number; projectsWithoutForecast: number; negativeMargin: number;
  erosion: CeoProfitProject[]; weakest: CeoProfitProject[];
}
export interface CeoCash {
  cashOnHand: number | null; cashAvailable: number | null; minimumCash: number; firstShortfallDate: string | null; fundingGap30: number | null; fundingGap90: number | null;
  receivablesOverdue: number; payablesOverdue: number; negativeProjects: number; alerts: string[]; dataGaps: string[];
}
export interface CeoPerformance { assessed: number; behind: number; avgScheduleGapPts: number | null; behindmost: PortfolioRiskItem[] }
export interface Ceo360Dto {
  asOf: string; currencyCode: string; sections: CeoSection[]; portfolio: CeoPortfolio | null; profit: CeoProfit | null; cash: CeoCash | null;
  risk: PortfolioRiskDto | null; performance: CeoPerformance | null; recommendations: RecommendationDto[];
}

export interface CommandCandidate { projectId: number; projectCode: string; projectName: string }
export interface CommandAnswerLine { text: string; dataKind: DataKind; asOf: string | null; sourceLabel: string; route: string | null }
export type CommandOutcome = 'ANSWERED' | 'NAVIGATED' | 'NEEDS_PROJECT' | 'AMBIGUOUS' | 'FORBIDDEN' | 'UNKNOWN';
export interface CommandResult {
  intent: string; intentLabel: string; outcome: CommandOutcome; message: string; projectId: number | null; projectCode: string | null; route: string | null;
  lines: CommandAnswerLine[]; candidates: CommandCandidate[]; suggestions: string[];
}
export interface CommandLogItem { id: number; commandText: string; intent: string; projectId: number | null; projectCode: string | null; route: string | null; outcome: CommandOutcome; createdAt: string }

export interface RiskRefreshItem {
  id: number; projectId: number; projectCode: string; reason: string; lastEventId: number | null; eventCount: number; correlationId: string | null; requestedAt: string;
  status: 'PENDING' | 'DEAD_LETTER'; attempts: number; nextAttemptAt: string | null; lastError: string | null;
}
export interface RiskQueueDto { pending: number; deadLetter: number; checkpoint: number | null; items: RiskRefreshItem[] }
export interface UnifiedInstallResult { agent: string; delegates: string[]; subscription: string; roleCode: string; note: string }

// ---- autonomy matrix (AI OS)
export type ExecutionLevel = 'OBSERVE' | 'RECOMMEND' | 'PROPOSE' | 'EXECUTE';
export interface AutonomyPolicyDto {
  id: number; agentId: number | null; agentCode: string | null; agentName: string | null; domain: string | null; toolCode: string | null; maxLevel: ExecutionLevel;
  note: string | null; isActive: boolean; createdAt: string; createdByName: string | null; updatedAt: string | null; rowVersion: string;
}
export interface AutonomyPolicyInput { agentId: number | null; domain: string | null; toolCode: string | null; maxLevel: ExecutionLevel; note: string | null; rowVersion?: string | null }
export interface EffectiveLevel { level: ExecutionLevel; agentLevel: ExecutionLevel; cappedBy: string[] }
