// Mirror of Conbase.Application.AiOs DTOs (AI OS / Command Center).
export type ExecutionLevel = 'OBSERVE' | 'RECOMMEND' | 'PROPOSE' | 'EXECUTE';
export type AgentStatus = 'DRAFT' | 'ACTIVE' | 'PAUSED' | 'RETIRED';
export type RunStatus = 'QUEUED' | 'RUNNING' | 'WAITING_APPROVAL' | 'SUCCEEDED' | 'FAILED' | 'CANCELLED' | 'TIMED_OUT' | 'ESCALATED';

export interface AgentListItem {
  id: number; agentCode: string; agentName: string; businessDomain: string; status: AgentStatus; executionLevel: ExecutionLevel; versionNo: number | null;
  modelTier: string | null; runsToday: number; runningRuns: number; failedRuns24h: number; costMonth: number; lastRunAt: string | null;
}

export interface RunListItem {
  id: number; title: string; triggerType: string; eventType: string | null; agentId: number | null; agentCode: string | null; workflowId: number | null;
  workflowCode: string | null; status: RunStatus; outcome: string | null; createdAt: string; startedAt: string | null; finishedAt: string | null;
  tokensIn: number; tokensOut: number; cost: number; toolCalls: number; toolFailures: number; humanIntervention: boolean; injectionSuspected: boolean;
  isDryRun: boolean; feedback: string | null; pendingApprovals: number;
}

export interface CommandCenterOverview {
  killSwitch: boolean; killSwitchReason: string | null; killSwitchAt: string | null; killSwitchByName: string | null; globalKillSwitch: boolean;
  activeAgents: number; pausedAgents: number; runningRuns: number; queuedRuns: number; waitingApproval: number; failed24h: number; succeeded24h: number;
  pendingEvents: number; automationRate30d: number | null; costMonth: number; tokensMonth: number; tenantCostLimit: number | null;
  agents: AgentListItem[]; recentRuns: RunListItem[];
}

export interface ApprovalRule { toolCode: string; field: string; op: string; value: unknown; reason: string }
export interface AgentVersion {
  id: number; versionNo: number; systemInstructions: string; providerId: number | null; providerName: string | null; modelTier: string; modelOverride: string | null;
  allowedTools: string[]; allowedDelegates: string[]; approvalRules: ApprovalRule[]; maxSteps: number; maxToolCalls: number; timeoutSeconds: number;
  maxRunsPerHour: number; monthlyTokenLimit: number | null; monthlyCostLimit: number | null; memoryEnabled: boolean; memoryRetentionDays: number;
  minEvalAccuracy: number; minToolSuccess: number; maxHallucinationRate: number; minEvalCases: number; changeNote: string | null; createdAt: string; createdByName: string | null;
}
export interface RoleAssignment { id: number; roleId: number; roleCode: string; roleName: string; scopeType: string; scopeLabel: string | null }
export interface AgentIdentity { userId: number; userName: string; isLocked: boolean; roles: RoleAssignment[] }
export interface AgentVersionSummary { id: number; versionNo: number; modelTier: string; changeNote: string | null; createdAt: string; createdByName: string | null; isCurrent: boolean }
export interface AgentDetail {
  id: number; agentCode: string; agentName: string; description: string | null; businessDomain: string; status: AgentStatus; statusReason: string | null;
  executionLevel: ExecutionLevel; ownerDepartmentId: number | null; ownerDepartmentName: string | null; currentVersion: AgentVersion | null;
  versions: AgentVersionSummary[]; identity: AgentIdentity; latestEval: EvalRun | null; autonomyGateOpen: boolean; rowVersion: string; createdAt: string;
}

export interface AgentMetrics {
  agentId: number; agentCode: string; days: number; runs: number; completed: number; failed: number; escalated: number; taskCompletionRate: number | null;
  toolSuccessRate: number | null; exceptionRate: number | null; humanInterventionRate: number | null; hallucinationRate: number | null; accuracy: number | null;
  feedbackCount: number; costPerTask: number | null; avgProcessingMs: number | null; tokensIn: number; tokensOut: number; cost: number; automationRate: number | null;
}

export interface EventCondition { path: string; op: string; value?: unknown }
export interface WorkflowStep {
  key: string; name: string; type: 'AGENT' | 'TOOL' | 'CONDITION' | 'APPROVAL' | 'NOTIFY'; agentCode?: string | null; instruction?: string | null; toolCode?: string | null;
  condition?: EventCondition | null; onFalse?: string | null; requireApprovalWhen?: EventCondition | null; notifyRoleCode?: string | null; onError?: string | null;
}
export interface WorkflowDto {
  id: number; workflowCode: string; workflowName: string; description: string | null; triggerType: string; eventType: string | null; scheduleMinutes: number | null;
  conditions: EventCondition[]; steps: WorkflowStep[]; timeoutSeconds: number; maxRetries: number; completionCriteria: EventCondition | null;
  escalationRoleId: number | null; escalationRoleName: string | null; status: AgentStatus; versionNo: number; runs30Days: number; successRate30Days: number; rowVersion: string;
}

export interface RunStep {
  id: number; stepNo: number; stepKey: string; stepType: string; agentCode: string | null; agentVersionNo: number | null; status: string; input: unknown; output: unknown;
  error: string | null; attempt: number; model: string | null; llmCalls: number; cacheHits: number; tokensIn: number; tokensOut: number; cost: number; startedAt: string; finishedAt: string | null;
}
export interface ToolExecution {
  id: number; stepId: number | null; toolCode: string; agentCode: string | null; executedByName: string | null; input: unknown; output: string | null; status: string;
  policyDecision: string; policyReason: string | null; proposalId: number | null; durationMs: number; createdAt: string;
}
export interface RunProposal {
  id: number; actionType: string; toolCode: string | null; title: string; status: string; riskLevel: string | null; policyReason: string | null; createdAt: string;
  confirmedByName: string | null; targetEntity: string | null; targetId: number | null;
}
export interface BusinessEvent {
  id: number; eventType: string; entityType: string; entityId: number | null; projectId: number | null; payload: unknown; occurredAt: string; source: string;
  status: string; runsCreated: number; producedByName: string | null; lastError: string | null;
  /** Dispatch attempts; after 5 failures the event is parked as DEAD_LETTER until a person requeues it. */
  attempts: number; nextAttemptAt: string | null; correlationId: string | null; schemaVersion: number;
}
export interface RunDetail {
  run: RunListItem; instruction: string | null; summary: string | null; error: string | null; attempt: number; maxAttempts: number; deadlineAt: string | null;
  parentRunId: number | null; eventId: number | null; event: BusinessEvent | null; context: unknown; steps: RunStep[]; tools: ToolExecution[];
  proposals: RunProposal[]; children: RunListItem[]; feedbackNote: string | null; canControl: boolean;
}

export interface EventTypeDto { eventType: string; description: string; source: string; emitted: boolean; subscribers: number; last30Days: number }
export interface ToolDto {
  toolCode: string; toolName: string; description: string; domain: string; inputSchema: unknown; outputSchema: unknown; requiredPermission: string | null;
  riskLevel: string; actionCategory: string; supportsDryRun: boolean; isEnabled: boolean; alwaysRequireApproval: boolean; maxCallsPerHour: number | null;
  calls30Days: number; failures30Days: number; usedByAgents: number;
}

export interface CostRow { key: string; label: string | null; calls: number; tokensIn: number; tokensOut: number; cost: number; cacheHits: number }
export interface CostReport { from: string; to: string; groupBy: string; totalCost: number; totalTokens: number; rows: CostRow[] }

export interface EvalResult {
  id: number; caseId: number; caseName: string; agentRunId: number | null; passed: boolean; completed: boolean; hallucination: boolean; isException: boolean;
  toolCalls: number; toolFailures: number; cost: number; durationMs: number; details: unknown;
}
export interface EvalRun {
  id: number; suiteId: number; agentVersionId: number; agentVersionNo: number; status: string; cases: number; passed: number; accuracy: number | null;
  taskCompletionRate: number | null; toolSuccessRate: number | null; hallucinationRate: number | null; exceptionRate: number | null; tokensIn: number; tokensOut: number;
  totalCost: number; avgDurationMs: number | null; meetsThresholds: boolean; error: string | null; startedAt: string; finishedAt: string | null; results: EvalResult[];
}
export interface EvalCase { id: number; caseName: string; instruction: string; eventPayload: unknown; eventType: string | null; expected: unknown; isActive: boolean }
export interface EvalSuite { id: number; agentId: number; agentCode: string; suiteName: string; description: string | null; cases: EvalCase[]; runs: EvalRun[] }

export interface PilotInstallResult { agents: string[]; workflow: string; suiteIds: number[]; evalCases: number; note: string }
