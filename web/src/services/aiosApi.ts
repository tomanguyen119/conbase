import { http } from './http';
import type { ListParams, PagedResult } from '../types/api';
import type {
  AgentDetail, AgentIdentity, AgentListItem, AgentMetrics, BusinessEvent, CommandCenterOverview, CostReport, EvalRun, EvalSuite, EventTypeDto,
  PilotInstallResult, RunDetail, RunListItem, ToolDto, WorkflowDto,
} from '../types/aios';

const B = '/api/ai/os';

/** AI OS / Command Center. The UI only hides what a user cannot do; every call is authorised again on the server. */
export const aiosApi = {
  overview: () => http.get<CommandCenterOverview>(`${B}/overview`),
  killSwitch: (enabled: boolean, reason: string | null) => http.put<CommandCenterOverview>(`${B}/kill-switch`, { enabled, reason }),
  cost: (groupBy: string, from?: string, to?: string) => http.get<CostReport>(`${B}/cost`, { groupBy, from, to }),

  agents: (p: ListParams & { status?: string }) => http.get<PagedResult<AgentListItem>>(`${B}/agents`, p),
  agent: (id: number) => http.get<AgentDetail>(`${B}/agents/${id}`),
  activate: (id: number) => http.post<AgentDetail>(`${B}/agents/${id}/activate`),
  pause: (id: number, reason: string | null) => http.post<AgentDetail>(`${B}/agents/${id}/pause`, { reason }),
  retire: (id: number, reason: string | null) => http.post<AgentDetail>(`${B}/agents/${id}/retire`, { reason }),
  setLevel: (id: number, level: string, reason: string | null) => http.put<AgentDetail>(`${B}/agents/${id}/level`, { level, reason }),
  activateVersion: (id: number, versionId: number) => http.post<AgentDetail>(`${B}/agents/${id}/versions/${versionId}/activate`),
  removeRole: (id: number, assignmentId: number) => http.del<AgentIdentity>(`${B}/agents/${id}/roles/${assignmentId}`),
  metrics: (id: number, days = 30) => http.get<AgentMetrics>(`${B}/agents/${id}/metrics`, { days }),

  workflows: () => http.get<WorkflowDto[]>(`${B}/workflows`),
  setWorkflowStatus: (id: number, status: string) => http.put<WorkflowDto>(`${B}/workflows/${id}/status`, { status }),

  runs: (p: ListParams & { status?: string; agentId?: number; workflowId?: number; includeEval?: boolean }) => http.get<PagedResult<RunListItem>>(`${B}/runs`, p),
  run: (id: number) => http.get<RunDetail>(`${B}/runs/${id}`),
  cancelRun: (id: number, reason: string | null) => http.post<RunDetail>(`${B}/runs/${id}/cancel`, { reason }),
  retryRun: (id: number) => http.post<RunDetail>(`${B}/runs/${id}/retry`),
  feedback: (id: number, feedback: string, note: string | null) => http.post<RunDetail>(`${B}/runs/${id}/feedback`, { feedback, note }),

  eventTypes: () => http.get<EventTypeDto[]>(`${B}/event-types`),
  events: (p: ListParams & { eventType?: string }) => http.get<PagedResult<BusinessEvent>>(`${B}/events`, p),
  requeueEvent: (id: number) => http.post<BusinessEvent>(`${B}/events/${id}/requeue`),
  installS1: () => http.post<{ agents: string[]; subscriptions: string[]; roleCode: string; note: string }>(`${B}/templates/s1-intelligence`),
  tools: () => http.get<ToolDto[]>(`${B}/tools`),

  suites: (agentId?: number) => http.get<EvalSuite[]>(`${B}/eval/suites`, { agentId }),
  runSuite: (suiteId: number) => http.post<EvalRun>(`${B}/eval/suites/${suiteId}/run`),
  evalRun: (id: number) => http.get<EvalRun>(`${B}/eval/runs/${id}`),

  installPilot: () => http.post<PilotInstallResult>(`${B}/templates/procurement-pilot`),
};
