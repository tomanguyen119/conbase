import type { QueryFilter } from './analytics';

export type Cell = string | number | boolean | null;

export interface ModelField {
  id: number; fieldCode: string; displayName: string; dataType: string; role: 'DIMENSION' | 'MEASURE' | 'ATTRIBUTE'; description: string | null;
  filterable: boolean; groupable: boolean; aggregates: string[]; sensitive: boolean; sensitiveDefault: boolean; hasTenantPolicy: boolean;
}
export interface ModelSource {
  id: number; sourceCode: string; displayName: string; moduleCode: string; description: string | null; entityName: string | null; grain: string | null;
  accessible: boolean; fields: ModelField[]; viewName: string | null; requiredPermission: string | null; maxRows: number;
}
export interface ModelRelationship { id: number; fromSource: string; fromField: string; toSource: string; toField: string; cardinality: string; joinType: string; description: string | null; isActive: boolean }
export interface ModelBinding { sourceCode: string; sourceName: string; keyField: string; labelField: string | null; note: string | null }
export interface ModelDimension {
  id: number; dimensionCode: string; displayName: string; description: string | null; dimensionType: 'ATTRIBUTE' | 'TIME'; homeSource: string | null;
  hierarchy: string | null; isSystem: boolean; isActive: boolean; bindings: ModelBinding[];
}
export interface ModelMeasure {
  id: number; measureCode: string; displayName: string; description: string; kind: 'BASE' | 'FORMULA'; sourceCode: string | null; sourceName: string | null;
  fieldCode: string | null; fieldName: string | null; aggregate: string | null; filters: QueryFilter[]; expression: string | null; references: string[];
  unit: string; decimalPlaces: number; nullRule: 'ZERO' | 'NULL'; scopeNote: string | null; ownerName: string | null; version: number;
  status: 'ACTIVE' | 'RETIRED'; isSystem: boolean; accessible: boolean; sensitive: boolean; dimensions: string[]; rowVersion: string; updatedAt: string | null;
}
export interface ModelCapabilities { manageModel: boolean; manageFields: boolean; viewSensitive: boolean; technical: boolean }
export interface SemanticModelDto {
  sources: ModelSource[]; relationships: ModelRelationship[]; dimensions: ModelDimension[]; measures: ModelMeasure[]; capabilities: ModelCapabilities; functions: string[];
}
export interface MeasureInput {
  measureCode: string; displayName: string; description: string; kind: 'BASE' | 'FORMULA'; sourceCode?: string | null; fieldCode?: string | null;
  aggregate?: string | null; filters?: QueryFilter[] | null; expression?: string | null; unit: string; decimalPlaces: number; nullRule: string;
  scopeNote?: string | null; changeNote?: string | null; rowVersion?: string | null;
}
export interface FormulaCheck { valid: boolean; error: string | null; position: number | null; canonical: string | null; references: string[]; baseMeasures: string[]; sources: string[] }
export interface MeasureVersion { version: number; definition: Record<string, unknown>; changeNote: string | null; changedAt: string; changedBy: string | null }
export interface QueryLogRow {
  id: number; userName: string; origin: string; measures: string | null; dimensions: string | null; sources: string | null; subQueries: number;
  resultRows: number; durationMs: number; outcome: string; errorMessage: string | null; createdAt: string;
}

export interface SemanticDimensionRef { dimension: string; bucket?: string | null }
export interface SemanticFilter { dimension: string; op: string; value?: string | null; value2?: string | null; values?: string[] | null }
export interface SemanticSort { key: string; desc?: boolean }
export interface SemanticQuery {
  measures: string[]; dimensions?: SemanticDimensionRef[]; filters?: SemanticFilter[]; sort?: SemanticSort[]; limit?: number | null; includeTotals?: boolean;
}
export interface SemanticColumn { key: string; kind: 'DIMENSION' | 'LABEL' | 'MEASURE'; code: string; label: string; dataType: string; unit: string | null; decimals: number | null; bucket: string | null }
export interface LineageItem {
  measureCode: string; name: string; kind: string; version: number; isSystem: boolean; description: string | null; unit: string; nullRule: string;
  sourceCode: string | null; sourceName: string | null; field: string | null; aggregate: string | null; filters: string[]; expression: string | null;
  canonical: string | null; baseMeasures: string[]; timeFields: string[]; scopeNote: string | null;
}
export interface SemanticResult {
  columns: SemanticColumn[]; rows: Cell[][]; totals: Cell[] | null; truncated: boolean; limit: number; totalRows: number; lineage: LineageItem[];
  warnings: string[]; subQueries: number; durationMs: number;
}

// ------------------------------------------------------------------ Report Studio reports (phase 2)
export interface SemanticCalculation { code: string; label: string; expression: string; unit: string; decimals: number; nullRule: 'ZERO' | 'NULL' }
export interface ReportParameter {
  code: string; label: string; dimension: string; op: string; required: boolean; defaultValue?: string | null; defaultValue2?: string | null; defaultValues?: string[] | null;
}
export type SectionType = 'KPI' | 'TABLE' | 'MATRIX' | 'CHART' | 'TEXT';
export interface ReportSection {
  id: string; type: SectionType; title?: string | null; measures?: string[]; dimensions?: SemanticDimensionRef[]; columnDimension?: SemanticDimensionRef | null;
  filters?: SemanticFilter[]; sort?: SemanticSort[]; limit?: number | null; chart?: string | null; text?: string | null; width: 'FULL' | 'HALF'; showTotals: boolean;
}
export interface StudioReportDefinition { sections: ReportSection[]; parameters: ReportParameter[]; filters: SemanticFilter[]; calculations: SemanticCalculation[] }
export interface StudioReportListItem {
  id: number; reportName: string; description: string | null; currentVersion: number; ownerUserId: number; ownerName: string; isShared: boolean; isOwner: boolean;
  canEdit: boolean; updatedAt: string;
}
export interface StudioReportDetail {
  id: number; reportName: string; description: string | null; definition: StudioReportDefinition; version: number; ownerUserId: number; ownerName: string;
  isShared: boolean; isOwner: boolean; canEdit: boolean; shares: import('./analytics').ShareDto[]; rowVersion: string; updatedAt: string;
}
export interface StudioReportInput { reportName: string; description: string | null; definition: StudioReportDefinition; isShared: boolean; changeNote?: string | null; rowVersion?: string | null }
export interface ParamValue { value?: string | null; value2?: string | null; values?: string[] | null }
export interface AppliedParameter { code: string; label: string; dimension: string; op: string; value: string | null; value2: string | null; values: string[] | null }
export interface MatrixKey { key: Cell; label: string | null }
export interface MatrixRow { headers: Cell[]; cells: (Cell[] | null)[]; total: Cell[] }
export interface MatrixResult {
  rowColumns: SemanticColumn[]; column: SemanticColumn; columnKeys: MatrixKey[]; measures: SemanticColumn[]; rows: MatrixRow[]; columnTotals: (Cell[] | null)[];
  grandTotal: Cell[] | null; lineage: LineageItem[]; warnings: string[]; truncated: boolean;
}
export interface SectionRun {
  id: string; type: SectionType; title: string | null; width: 'FULL' | 'HALF'; chart: string | null; text: string | null; result: SemanticResult | null;
  matrix: MatrixResult | null; error: string | null; denied: boolean;
}
export interface StudioReportRun { reportId: number | null; reportName: string | null; version: number | null; runAt: string; parameters: AppliedParameter[]; sections: SectionRun[] }
export interface ReportVersionRow { version: number; reportName: string; changeNote: string | null; createdAt: string; createdByName: string | null }

// ------------------------------------------------------------------ Report Studio dashboards (phase 3)
export type WidgetType = 'KPI' | 'BAR' | 'LINE' | 'AREA' | 'PIE' | 'DONUT' | 'TABLE' | 'INSIGHT';
export interface DashboardWidget {
  id: string; type: WidgetType; title?: string | null; measures?: string[]; dimensions?: SemanticDimensionRef[]; filters?: SemanticFilter[]; sort?: SemanticSort[];
  limit?: number | null; span: number; crossFilter: boolean; drillPath?: SemanticDimensionRef[]; drillReportId?: number | null; drillReportParameter?: string | null;
  insight?: InsightWidget | null;
}
export interface StudioDashboardDefinition { widgets: DashboardWidget[]; filters: ReportParameter[]; fixedFilters: SemanticFilter[]; calculations: SemanticCalculation[] }
export interface StudioDashboardListItem {
  id: number; dashboardName: string; description: string | null; currentVersion: number; ownerUserId: number; ownerName: string; isShared: boolean; isOwner: boolean;
  canEdit: boolean; forMyRoles: boolean; updatedAt: string;
}
export interface DashboardRoleDto { roleId: number; roleName: string }
export interface StudioDashboardDetail {
  id: number; dashboardName: string; description: string | null; definition: StudioDashboardDefinition; version: number; ownerUserId: number; ownerName: string;
  isShared: boolean; isOwner: boolean; canEdit: boolean; shares: import('./analytics').ShareDto[]; roles: DashboardRoleDto[]; rowVersion: string; updatedAt: string;
}
export interface StudioDashboardInput { dashboardName: string; description: string | null; definition: StudioDashboardDefinition; isShared: boolean; changeNote?: string | null; rowVersion?: string | null }
/** A picked value: key exactly as returned by the run (null = no value); label for display only. */
export interface DashboardPick { key: string | null; label?: string | null }
export interface DashboardSelection extends DashboardPick { widgetId: string }
export interface DashboardRunState { filters?: Record<string, ParamValue>; selections?: DashboardSelection[]; drill?: Record<string, DashboardPick[]> }
export interface AppliedSelection { widgetId: string; dimension: string; dimensionLabel: string; key: string | null; label: string | null }
export interface DrillStep { dimension: string; bucket: string | null; key: string | null; label: string | null }
export interface DrillThroughLink { reportId: number; reportName: string; parameter: string; op: string }
export interface WidgetRun {
  id: string; type: WidgetType; title: string | null; span: number; dimension: SemanticDimensionRef | null; next: SemanticDimensionRef | null; drillLevel: number;
  trail: DrillStep[]; crossFilter: boolean; drillThrough: DrillThroughLink | null; result: SemanticResult | null; error: string | null; denied: boolean; notes: string[];
  insight?: InsightResult | null;
}
export interface StudioDashboardRun {
  dashboardId: number | null; dashboardName: string | null; version: number | null; runAt: string; filters: AppliedParameter[]; selections: AppliedSelection[]; widgets: WidgetRun[];
}
export interface DashboardVersionRow { version: number; dashboardName: string; changeNote: string | null; createdAt: string; createdByName: string | null }
export interface TemplateWidgetInfo { title: string; type: string; available: boolean; reason: string | null }
export interface DashboardTemplateDto { code: string; name: string; description: string; audienceRoleCode: string; audience: string; widgets: TemplateWidgetInfo[] }
export interface DashboardFromTemplateResult {
  dashboard: StudioDashboardDetail; omitted: string[];
  /** D6-05: the audience role the dashboard was assigned to, and what the assignment could not do (no such role; the role cannot open reports yet). */
  assignedRoleCode?: string | null; roleNotes?: string[] | null;
}

// ------------------------------------------------------------------ Phase 4: AI generator
export type AiTargetKind = 'REPORT' | 'DASHBOARD';
export type AiGenerationStatus = 'OK' | 'INVALID' | 'NO_PROVIDER' | 'BUDGET' | 'REFUSED' | 'ERROR';
export interface AiMappingDto { term: string; code: string; kind: string; name: string | null; confidence: 'HIGH' | 'MEDIUM' | 'LOW'; known: boolean }
export interface AiLineage {
  code: string; name: string; kind: string; unit: string; source: string | null; field: string | null; aggregate: string | null; expression: string | null;
  version: number | null; scopeNote: string | null; description: string | null;
}
export interface StudioAiResult {
  generationId: number; status: AiGenerationStatus; message: string | null; kind: AiTargetKind; mode: 'CREATE' | 'REFINE'; title: string | null;
  report: StudioReportDefinition | null; dashboard: StudioDashboardDefinition | null; mappings: AiMappingDto[]; unmapped: string[]; assumptions: string[];
  warnings: string[]; explanation: string | null; lineage: AiLineage[]; changes: string[]; reportPreview: StudioReportRun | null;
  dashboardPreview: StudioDashboardRun | null; previewError: string | null; model: string | null; attempts: number; tokensIn: number; tokensOut: number;
}
export interface StudioAiInput { kind: AiTargetKind; prompt: string; currentReport?: StudioReportDefinition | null; currentDashboard?: StudioDashboardDefinition | null }
export interface AiGenerationRow {
  id: number; targetKind: AiTargetKind; mode: 'CREATE' | 'REFINE'; prompt: string; status: AiGenerationStatus; message: string | null; model: string | null;
  attempts: number; tokensIn: number; tokensOut: number; durationMs: number; createdAt: string;
}

// ------------------------------------------------------------------ Phase 5: Excel & image templates
export type TemplateTarget = 'MEASURE' | 'DIMENSION' | 'CALCULATION' | 'IGNORE' | 'NONE';
export type TemplateConfidence = 'HIGH' | 'MEDIUM' | 'LOW' | 'NONE' | 'USER';
export interface TemplateColumn { index: number; letter: string; header: string; kind: 'TEXT' | 'NUMBER' | 'FORMULA' | 'EMPTY'; formula: string | null; formulaRow: number | null }
export interface TemplateBlock {
  id: string; sheet: string; kind: 'TABLE' | 'KPI' | 'CHART'; title: string | null; headerRow: number | null; columns: TemplateColumn[]; rowLabels: string[];
  hasTotalRow: boolean; chartType: string | null; categoryColumn: number | null; firstDataRow?: number | null; lastDataRow?: number | null; totalRow?: number | null;
}
export interface TemplateLayout { blocks: TemplateBlock[]; notes: string[] }
export interface TemplateMapping {
  blockId: string; column: number; header: string; target: TemplateTarget; code: string | null; bucket: string | null; name: string | null;
  confidence: TemplateConfidence; alternatives: string[]; note: string | null;
}
export interface TemplateBlockNote { blockId: string; sectionId: string | null; status: 'OK' | 'DROPPED'; message: string }
export interface TemplateDraft {
  definition: StudioReportDefinition | null; warnings: string[]; blocks: TemplateBlockNote[]; lineage: AiLineage[]; preview: StudioReportRun | null; previewError: string | null;
}
export interface TemplateAnalysis {
  id: number; fileName: string; sourceKind: 'EXCEL' | 'IMAGE'; status: 'ANALYZED' | 'FAILED'; message: string | null; layout: TemplateLayout;
  mappings: TemplateMapping[]; draft: TemplateDraft | null; model: string | null; tokensIn: number; tokensOut: number; createdAt: string;
}
export interface TemplateListItem { id: number; fileName: string; sourceKind: 'EXCEL' | 'IMAGE'; status: 'ANALYZED' | 'FAILED'; blockCount: number; createdAt: string }
export interface TemplateMappingOverride { blockId: string; column: number; target: TemplateTarget; code?: string | null; bucket?: string | null }
/** Router state handed from the template page to the report builder (never stored). */
export interface TemplateDraftState { templateDraft: { definition: StudioReportDefinition; name: string; preview: StudioReportRun | null } }

// ------------------------------------------------------------------ Phase 6: exports, schedules, distribution
export type ExportFormat = 'XLSX' | 'XLSX_TEMPLATE' | 'PDF' | 'CSV';
export type ExportStatus = 'QUEUED' | 'RUNNING' | 'DONE' | 'DENIED' | 'FAILED';
export interface ExportJobDto {
  id: number; reportId: number; reportName: string | null; reportVersion: number | null; format: ExportFormat; status: ExportStatus; message: string | null;
  fileName: string | null; fileSize: number | null; deniedSections: number; scheduleId: number | null; scheduleName: string | null; createdAt: string;
  finishedAt: string | null; expiresAt: string | null; canDownload: boolean;
}
export interface ExportRequest { format: ExportFormat; parameters?: Record<string, ParamValue>; templateId?: number | null }
export type ScheduleFrequency = 'DAILY' | 'WEEKLY' | 'MONTHLY';
export type RunStatus = 'RUNNING' | 'DONE' | 'PARTIAL' | 'FAILED';
export interface ScheduleRecipient { userId: number; fullName: string; email: string | null }
export interface ScheduleDto {
  id: number; reportId: number; reportName: string; scheduleName: string; format: ExportFormat; templateId: number | null; templateName: string | null;
  parameters: Record<string, ParamValue> | null; frequency: ScheduleFrequency; timeOfDay: string; dayOfWeek: number | null; dayOfMonth: number | null;
  deliverEmail: boolean; isActive: boolean; nextRunAt: string | null; lastRunAt: string | null; lastStatus: RunStatus | null; recipients: ScheduleRecipient[];
  ownerUserId: number; ownerName: string; rowVersion: string;
}
export interface ScheduleInput {
  reportId: number; scheduleName: string; format: ExportFormat; templateId: number | null; parameters: Record<string, ParamValue> | null;
  frequency: ScheduleFrequency; timeOfDay: string; dayOfWeek: number | null; dayOfMonth: number | null; recipientUserIds: number[]; deliverEmail: boolean;
  isActive: boolean; rowVersion?: string;
}
export interface ScheduleRunJob { jobId: number; userId: number; fullName: string; status: ExportStatus; message: string | null; deniedSections: number }
export interface ScheduleRunDto {
  id: number; triggerKind: 'SCHEDULE' | 'MANUAL'; status: RunStatus; delivered: number; denied: number; failed: number; startedAt: string;
  finishedAt: string | null; jobs: ScheduleRunJob[];
}
export interface RecipientCandidate { userId: number; fullName: string; email: string | null; userName: string }

// ------------------------------------------------------------------ Phase 7: advanced BI intelligence (computed from governed measures only)
export type InsightKind = 'FORECAST' | 'ANOMALY' | 'VARIANCE' | 'CROSS_MODULE';
export interface InsightRequest {
  kind: InsightKind; measure?: string | null; dimension?: string | null; groupBy?: string | null; months?: number | null; horizon?: number | null;
  periodA?: string | null; periodB?: string | null; periodMonths?: number | null; filters?: SemanticFilter[]; measures?: string[] | null; explain?: boolean;
}
export interface ForecastPoint {
  period: string; kind: 'ACTUAL' | 'PARTIAL' | 'FORECAST'; actual: number | null; forecast: number | null; low80: number | null; high80: number | null;
  low95: number | null; high95: number | null;
}
export interface InsightForecast {
  points: ForecastPoint[]; method: string; trend: string; slopePerMonth: number | null; rSquared: number | null; usedMonths: number; forecastTotal: number | null;
  reliable: boolean;
}
export interface AnomalyItem {
  groupKey: string | null; groupLabel: string | null; key: string | null; label: string | null; value: number; expected: number; deviationPct: number | null;
  robustZ: number | null; direction: string; severity: string;
}
export interface InsightAnomalies { mode: 'TIME' | 'MEMBERS' | 'PEERS'; evaluated: number; groups: number; skippedGroups: number; items: AnomalyItem[]; method: string }
export interface VarianceItem { key: string | null; label: string | null; a: number | null; b: number | null; delta: number | null; deltaPct: number | null; sharePct: number | null }
export interface InsightVariance {
  periodALabel: string; periodBLabel: string; totalA: number | null; totalB: number | null; totalDelta: number | null; totalDeltaPct: number | null; additive: boolean;
  items: VarianceItem[]; otherCount: number;
}
export interface CrossMeasure { code: string; name: string; unit: string; decimals: number }
export interface CrossRow { key: string | null; label: string | null; values: (number | null)[]; worst: string | null }
export interface InsightCross { dimension: string; dimensionLabel: string; measures: CrossMeasure[]; rows: CrossRow[]; totals: (number | null)[]; truncated: boolean }
export interface InsightFinding { id: string; severity: string; text: string }
export interface InsightEvidence { measureCode: string; name: string; value: number | null; text: string }
export interface InsightRecommendation {
  id: string; code: string; severity: string; memberKey: string | null; memberLabel: string | null; title: string; detail: string; action: string; link: string | null;
  evidence: InsightEvidence[];
}
export interface InsightNarrative { status: string; message: string | null; summary: string | null; points: { text: string; facts: string[] }[]; model: string | null }
export interface InsightResult {
  runId: number | null; kind: InsightKind; status: 'OK' | 'INSUFFICIENT'; title: string; runAt: string; measureCode: string | null; measureName: string | null;
  unit: string | null; decimals: number; forecast: InsightForecast | null; anomalies: InsightAnomalies | null; variance: InsightVariance | null; cross: InsightCross | null;
  findings: InsightFinding[]; recommendations: InsightRecommendation[]; summary: string; narrative: InsightNarrative | null; warnings: string[]; denied: string[];
  lineage: LineageItem[];
}
export interface InsightRunRow {
  id: number; kind: InsightKind; measureCode: string | null; dimensionCode: string | null; requestJson: string; status: string; findingCount: number; anomalyCount: number;
  recommendationCount: number; summary: string | null; narrativeStatus: string | null; model: string | null; durationMs: number; createdAt: string;
}
export type InsightWidgetKind = 'FORECAST' | 'ANOMALY' | 'RECOMMENDATIONS';
export interface InsightWidget { kind: InsightWidgetKind; groupBy?: string | null; months?: number | null; horizon?: number | null }
