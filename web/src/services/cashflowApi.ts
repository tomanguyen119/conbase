import { http } from './http';
import type { PagedResult } from '../types/api';
import type {
  CashflowForecast, CashflowItem, CashflowItemInput, CashflowScenario, CfoDashboard, Grain, PaymentPriority, ScenarioComparison, ScenarioInput, WorkingCapital,
} from '../types/cashflow';

export interface ForecastParams { horizonDays?: number; grain?: Grain; scenarioId?: number | null; includeLines?: boolean }
const clean = (p: ForecastParams) => ({ horizonDays: p.horizonDays, grain: p.grain, scenarioId: p.scenarioId ?? undefined, includeLines: p.includeLines });

export const cashflowApi = {
  forecast: (p: ForecastParams) => http.get<CashflowForecast>('/api/cashflow', clean(p)),
  projectForecast: (projectId: number, p: ForecastParams) => http.get<CashflowForecast>(`/api/projects/${projectId}/cashflow`, clean(p)),
  compare: (scenarioId: number, p: ForecastParams) => http.get<ScenarioComparison>('/api/cashflow/compare', { ...clean(p), scenarioId }),
  workingCapital: (projectId?: number) => http.get<WorkingCapital>('/api/cashflow/working-capital', { projectId }),
  dashboard: () => http.get<CfoDashboard>('/api/cashflow/dashboard'),
  paymentPriority: (projectId?: number) => http.get<PaymentPriority>('/api/cashflow/payment-priority', { projectId }),
  items: (p: { projectId?: number; includeCancelled?: boolean; page?: number; pageSize?: number }) => http.get<PagedResult<CashflowItem>>('/api/cashflow/items', p),
  createItem: (i: CashflowItemInput) => http.post<CashflowItem>('/api/cashflow/items', i),
  updateItem: (id: number, i: CashflowItemInput) => http.put<CashflowItem>(`/api/cashflow/items/${id}`, i),
  cancelItem: (id: number, reason: string, rowVersion: string) => http.post<CashflowItem>(`/api/cashflow/items/${id}/cancel`, { reason, rowVersion }),
  scenarios: (includeArchived = false) => http.get<CashflowScenario[]>('/api/cashflow/scenarios', { includeArchived }),
  createScenario: (i: ScenarioInput) => http.post<CashflowScenario>('/api/cashflow/scenarios', i),
  updateScenario: (id: number, i: ScenarioInput) => http.put<CashflowScenario>(`/api/cashflow/scenarios/${id}`, i),
  archiveScenario: (id: number, rowVersion: string) => http.post<CashflowScenario>(`/api/cashflow/scenarios/${id}/archive`, { rowVersion }),
  restoreScenario: (id: number, rowVersion: string) => http.post<CashflowScenario>(`/api/cashflow/scenarios/${id}/restore`, { rowVersion }),
};
