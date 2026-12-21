import { http, withStepUp } from './http';
import type { ListParams, PagedResult } from '../types/api';
import type { ShareInput } from '../types/analytics';
import type {
  ParamValue, ReportVersionRow, StudioReportDefinition, StudioReportDetail, StudioReportInput, StudioReportListItem, StudioReportRun,
} from '../types/studio';
import type {
  DashboardFromTemplateResult, DashboardRunState, DashboardTemplateDto, DashboardVersionRow, StudioDashboardDefinition, StudioDashboardDetail, StudioDashboardInput,
  StudioDashboardListItem, StudioDashboardRun,
} from '../types/studio';
import type { AiGenerationRow, StudioAiInput, StudioAiResult } from '../types/studio';
import type { TemplateAnalysis, TemplateListItem, TemplateMappingOverride } from '../types/studio';
import type { ExportJobDto, ExportRequest, RecipientCandidate, ScheduleDto, ScheduleInput, ScheduleRunDto } from '../types/studio';
import type { InsightRequest, InsightResult, InsightRunRow } from '../types/studio';
import type { FormulaCheck, MeasureInput, MeasureVersion, ModelField, ModelMeasure, QueryLogRow, SemanticModelDto, SemanticQuery, SemanticResult } from '../types/studio';

export const studioApi = {
  model: () => http.get<SemanticModelDto>('/api/studio/model'),
  createMeasure: (i: MeasureInput) => http.post<ModelMeasure>('/api/studio/model/measures', i),
  updateMeasure: (id: number, i: MeasureInput) => http.put<ModelMeasure>(`/api/studio/model/measures/${id}`, i),
  setMeasureStatus: (id: number, active: boolean, rowVersion: string) => http.post<ModelMeasure>(`/api/studio/model/measures/${id}/status`, { active, rowVersion }),
  versions: (id: number) => http.get<MeasureVersion[]>(`/api/studio/model/measures/${id}/versions`),
  checkFormula: (expression: string, measureCode?: string) => http.post<FormulaCheck>('/api/studio/model/formulas/check', { expression, measureCode }),
  setFieldPolicy: (fieldId: number, isSensitive: boolean | null, note?: string) => http.put<ModelField>(`/api/studio/model/fields/${fieldId}/policy`, { isSensitive, note }),
  queryLog: (p: ListParams) => http.get<PagedResult<QueryLogRow>>('/api/studio/model/query-log', p),
  query: (q: SemanticQuery) => http.post<SemanticResult>('/api/studio/query', q),

  reports: (p: ListParams) => http.get<PagedResult<StudioReportListItem>>('/api/studio/reports', p),
  report: (id: number) => http.get<StudioReportDetail>(`/api/studio/reports/${id}`),
  createReport: (i: StudioReportInput) => http.post<StudioReportDetail>('/api/studio/reports', i),
  updateReport: (id: number, i: StudioReportInput) => http.put<StudioReportDetail>(`/api/studio/reports/${id}`, i),
  deleteReport: (id: number) => http.del<boolean>(`/api/studio/reports/${id}`),
  shareReport: (id: number, shares: ShareInput[]) => http.put<StudioReportDetail>(`/api/studio/reports/${id}/shares`, shares),
  reportVersions: (id: number) => http.get<ReportVersionRow[]>(`/api/studio/reports/${id}/versions`),
  restoreReport: (id: number, version: number, rowVersion: string) => http.post<StudioReportDetail>(`/api/studio/reports/${id}/versions/${version}/restore`, { rowVersion }),
  runReport: (id: number, parameters: Record<string, ParamValue>) => http.post<StudioReportRun>(`/api/studio/reports/${id}/run`, { parameters }),
  dashboards: (p: ListParams & { forMyRoles?: boolean }) => http.get<PagedResult<StudioDashboardListItem>>('/api/studio/dashboards', p),
  dashboard: (id: number) => http.get<StudioDashboardDetail>(`/api/studio/dashboards/${id}`),
  createDashboard: (i: StudioDashboardInput) => http.post<StudioDashboardDetail>('/api/studio/dashboards', i),
  updateDashboard: (id: number, i: StudioDashboardInput) => http.put<StudioDashboardDetail>(`/api/studio/dashboards/${id}`, i),
  deleteDashboard: (id: number) => http.del<boolean>(`/api/studio/dashboards/${id}`),
  shareDashboard: (id: number, shares: ShareInput[]) => http.put<StudioDashboardDetail>(`/api/studio/dashboards/${id}/shares`, shares),
  dashboardRoles: (id: number, roleIds: number[]) => http.put<StudioDashboardDetail>(`/api/studio/dashboards/${id}/roles`, { roleIds }),
  dashboardVersions: (id: number) => http.get<DashboardVersionRow[]>(`/api/studio/dashboards/${id}/versions`),
  restoreDashboard: (id: number, version: number, rowVersion: string) => http.post<StudioDashboardDetail>(`/api/studio/dashboards/${id}/versions/${version}/restore`, { rowVersion }),
  runDashboard: (id: number, state: DashboardRunState) => http.post<StudioDashboardRun>(`/api/studio/dashboards/${id}/run`, state),
  previewDashboard: (definition: StudioDashboardDefinition, state: DashboardRunState) => http.post<StudioDashboardRun>('/api/studio/dashboards/preview', { definition, state }),
  dashboardTemplates: () => http.get<DashboardTemplateDto[]>('/api/studio/dashboards/templates'),
  dashboardFromTemplate: (templateCode: string, dashboardName?: string, assignToAudienceRole = false) =>
    http.post<DashboardFromTemplateResult>('/api/studio/dashboards/from-template', { templateCode, dashboardName, assignToAudienceRole }),
  aiGenerate: (input: StudioAiInput) => http.post<StudioAiResult>('/api/studio/ai/generate', input),
  aiHistory: () => http.get<AiGenerationRow[]>('/api/studio/ai/history'),

  // Phase 5 – Excel / image templates (private to the uploader; the draft is validated and previewed with the caller's rights)
  templates: () => http.get<TemplateListItem[]>('/api/studio/templates'),
  template: (id: number) => http.get<TemplateAnalysis>(`/api/studio/templates/${id}`),
  uploadTemplate: (file: File) => {
    const f = new FormData();
    f.append('file', file, file.name);
    return http.post<TemplateAnalysis>('/api/studio/templates', f);
  },
  templateDraft: (id: number, mappings: TemplateMappingOverride[]) => http.post<TemplateAnalysis>(`/api/studio/templates/${id}/draft`, { mappings }),
  deleteTemplate: (id: number) => http.del<boolean>(`/api/studio/templates/${id}`),

  // Phase 6 – files are produced in the background AS their recipient (rights checked when they run); only that person downloads them
  requestExport: (reportId: number, r: ExportRequest) => withStepUp(() => http.post<ExportJobDto>(`/api/studio/reports/${reportId}/exports`, r)),
  exports: () => http.get<ExportJobDto[]>('/api/studio/exports'),
  exportJob: (id: number) => http.get<ExportJobDto>(`/api/studio/exports/${id}`),
  downloadExport: (j: Pick<ExportJobDto, 'id' | 'fileName'>) => http.download(`/api/studio/exports/${j.id}/download`, undefined, j.fileName ?? 'bao-cao'),
  schedules: () => http.get<ScheduleDto[]>('/api/studio/schedules'),
  schedule: (id: number) => http.get<ScheduleDto>(`/api/studio/schedules/${id}`),
  createSchedule: (i: ScheduleInput) => http.post<ScheduleDto>('/api/studio/schedules', i),
  updateSchedule: (id: number, i: ScheduleInput) => http.put<ScheduleDto>(`/api/studio/schedules/${id}`, i),
  deleteSchedule: (id: number) => http.del<boolean>(`/api/studio/schedules/${id}`),
  runSchedule: (id: number) => http.post<ScheduleRunDto>(`/api/studio/schedules/${id}/run`),
  scheduleRuns: (id: number) => http.get<ScheduleRunDto[]>(`/api/studio/schedules/${id}/runs`),
  recipients: (search?: string) => http.get<RecipientCandidate[]>('/api/studio/schedules/recipients', search ? { search } : undefined),
  previewReport: (definition: StudioReportDefinition, parameters: Record<string, ParamValue>) => http.post<StudioReportRun>('/api/studio/reports/preview', { definition, parameters }),

  // Phase 7 – forecasts / anomalies / variance / cross-module rules, computed from governed measures with the caller's rights; AI only rewords the facts
  analyzeInsight: (r: InsightRequest) => http.post<InsightResult>('/api/studio/insights/analyze', r),
  insightHistory: () => http.get<InsightRunRow[]>('/api/studio/insights/history'),
};
