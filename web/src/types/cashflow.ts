// S3 – Cashflow & Financing Intelligence (mirrors Conbase.Application.Finance.Cashflow*)

export type DataType = 'ACTUAL' | 'USER_CONFIRMED' | 'FORECAST' | 'SCENARIO';
export type Grain = 'DAY' | 'WEEK' | 'MONTH' | 'QUARTER';
export type Direction = 'IN' | 'OUT';

export interface CashflowLine {
  date: string | null; direction: Direction; category: string; dataType: DataType; method: string; sourceType: string; sourceId: number | null;
  sourceRef: string; projectId: number | null; projectCode: string | null; counterparty: string | null; description: string; amount: number;
  scheduleBased: boolean; contractType: string | null;
}
export interface DataGap { code: string; severity: 'CRITICAL' | 'WARNING' | 'INFO'; message: string; count: number; amount: number }
export interface CashflowPeriod {
  start: string; end: string; label: string; opening: number; cashIn: number; cashOut: number; net: number; closing: number; lowestBalance: number;
  lowestDate: string; fundingGap: number | null; inByType: Partial<Record<DataType, number>>; outByType: Partial<Record<DataType, number>>;
}
export interface CategoryTotal { direction: Direction; category: string; amount: number; actual: number; userConfirmed: number; forecast: number; scenario: number }
export interface BankBalance { id: number; accountCode: string; bankName: string; currencyCode: string; balance: number; minimumBalance: number; included: boolean }
export interface CashflowForecast {
  scope: 'COMPANY' | 'PROJECT'; projectId: number | null; projectCode: string | null; currencyCode: string; asOf: string; from: string; to: string; grain: Grain;
  scenarioId: number | null; scenarioName: string | null; openingBalance: number | null; openingSource: string; minimumCash: number; bankAccounts: BankBalance[];
  periods: CashflowPeriod[]; totalIn: number; totalOut: number; net: number; closingBalance: number | null; lowestBalance: number | null; lowestDate: string | null;
  fundingGap: number | null; firstShortfallDate: string | null; afterHorizonIn: number; afterHorizonOut: number; unscheduledIn: number; unscheduledOut: number;
  scheduledSharePct: number; categories: CategoryTotal[]; dataGaps: DataGap[]; lines: CashflowLine[]; unscheduled: CashflowLine[]; linesTruncated: boolean;
}
export interface CashflowAdjustment {
  id: number; lineNo: number; adjustmentType: AdjustmentType; projectId: number | null; projectCode: string | null; days: number | null; percent: number | null;
  amount: number | null; effectiveDate: string | null; note: string | null;
}
export type AdjustmentType = 'CUSTOMER_DELAY' | 'MATERIAL_PRICE' | 'PROGRESS_DELAY' | 'SUBCONTRACTOR_EARLY' | 'EXTRA_COST';
export interface CashflowScenario {
  id: number; scenarioName: string; description: string | null; status: 'ACTIVE' | 'ARCHIVED'; createdByName: string | null; createdAt: string; rowVersion: string;
  adjustments: CashflowAdjustment[];
}
export interface AdjustmentInput { adjustmentType: AdjustmentType; projectId: number | null; days: number | null; percent: number | null; amount: number | null; effectiveDate: string | null; note: string | null }
export interface ScenarioInput { scenarioName: string; description: string | null; adjustments: AdjustmentInput[]; rowVersion?: string | null }
export interface ScenarioComparison {
  scenarioId: number; scenarioName: string; grain: Grain; baseLowest: number | null; scenarioLowest: number | null; baseFundingGap: number | null;
  scenarioFundingGap: number | null; baseFirstShortfall: string | null; scenarioFirstShortfall: string | null; baseIn: number; scenarioIn: number; baseOut: number;
  scenarioOut: number; periods: { label: string; baseClosing: number; scenarioClosing: number; baseNet: number; scenarioNet: number }[]; findings: string[];
  adjustments: CashflowAdjustment[];
}
export interface CashflowItem {
  id: number; projectId: number | null; projectCode: string | null; direction: Direction; category: string; description: string; amount: number; startDate: string;
  recurrence: 'NONE' | 'MONTHLY' | 'QUARTERLY'; endDate: string | null; status: 'ACTIVE' | 'CANCELLED'; statusNote: string | null; createdByName: string | null;
  createdAt: string; rowVersion: string;
}
export interface CashflowItemInput {
  projectId: number | null; direction: Direction; category: string; description: string; amount: number; startDate: string; recurrence: string; endDate: string | null;
  rowVersion?: string | null;
}
export interface AgingBucket { bucket: string; count: number; amount: number }
export interface GatedMetric { value: number | null; reason: string | null; formula: string }
export interface WorkingCapital {
  scope: string; projectId: number | null; currencyCode: string; asOf: string; cash: number | null; receivablesOpen: number; receivablesOverdue: number;
  receivableAging: AgingBucket[]; payablesOpen: number; payablesOverdue: number; payableAging: AgingBucket[]; retentionHeldByCustomers: number; retentionWeHold: number;
  advancesReceivedUnrecovered: number; advancesPaidUnrecovered: number; workingCapital: number | null; tiedUp: number; dso: GatedMetric; dpo: GatedMetric; notes: string[];
}
export interface ProjectCashPosition { projectId: number; projectCode: string; projectName: string; received: number; paid: number; position: number; negativeMonths: number; forecast90Position: number | null }
export interface OverdueItem { side: 'AR' | 'AP'; id: number; documentNo: string; partnerName: string | null; projectCode: string | null; openAmount: number; dueDate: string; daysOverdue: number }
export interface NeedWindow { days: number; cashIn: number; cashOut: number; net: number; lowestBalance: number | null; fundingGap: number | null }
export interface CashflowAlert { code: string; severity: 'CRITICAL' | 'WARNING' | 'INFO'; message: string }
export interface CfoDashboard {
  currencyCode: string; asOf: string; cashOnHand: number | null; cashAvailable: number | null; minimumCash: number; cashAtProjects: number; projects: ProjectCashPosition[];
  receivablesOpen: number; receivablesOverdue: number; payablesOpen: number; payablesOverdue: number; needs: NeedWindow[]; firstShortfallDate: string | null;
  negativeProjects: ProjectCashPosition[]; overdue: OverdueItem[]; alerts: CashflowAlert[]; dataGaps: DataGap[]; scheduledSharePct: number;
}
export interface PaymentPriorityItem {
  payableId: number; payableNo: string; partnerName: string | null; projectCode: string | null; contractNo: string | null; contractType: string | null; unplanned: number;
  dueDate: string; daysOverdue: number; priority: 'CRITICAL' | 'HIGH' | 'NORMAL' | 'LOW'; reason: string; fitsAvailableCash: boolean; cumulativeAmount: number;
}
export interface PaymentPriority { asOf: string; currencyCode: string; availableCash: number | null; alreadyPlanned: number; availableForNew: number | null; items: PaymentPriorityItem[]; note: string }
