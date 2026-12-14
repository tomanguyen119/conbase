// Mirrors Conbase.Application.Analytics / Conbase.Application.Ai DTOs (camelCase JSON).
export interface FieldDto { fieldCode: string; displayName: string; dataType: string; filterable: boolean; groupable: boolean; aggregates: string[] }
export interface DataSourceDto {
  sourceCode: string; displayName: string; moduleCode: string; accessible: boolean; fields: FieldDto[];
  viewName: string | null; requiredPermission: string | null; maxRows: number;
}
export interface QueryColumn { field: string; aggregate?: string | null; bucket?: string | null; label?: string | null }
export interface QueryFilter { field: string; op: string; value?: string | null; value2?: string | null; values?: string[] | null }
export interface QuerySort { column: number; desc?: boolean }
export interface QuerySpec { columns: QueryColumn[]; filters?: QueryFilter[] | null; sort?: QuerySort[] | null; limit?: number | null }
export interface ResultColumn { key: string; field: string; label: string; dataType: string; aggregate: string | null; bucket: string | null }
export type Cell = string | number | boolean | null;
export interface QueryResult { columns: ResultColumn[]; rows: Cell[][]; truncated: boolean; limit: number }

export interface ReportVisual { type: string; labelColumn?: number | null; valueColumns?: number[] | null; target?: number | null }
export interface ShareDto { id: number; userId: number | null; userName: string | null; roleId: number | null; roleName: string | null; canEdit: boolean }
export interface ShareInput { userId: number | null; roleId: number | null; canEdit: boolean }
export interface ShareTarget { id: number; name: string; sub: string | null }
export interface ShareTargets { users: ShareTarget[]; roles: ShareTarget[] }

export interface ReportListItem {
  id: number; reportName: string; description: string | null; sourceCode: string; sourceName: string; ownerUserId: number; ownerName: string;
  isShared: boolean; isOwner: boolean; canEdit: boolean; updatedAt: string;
}
export interface ReportDetail extends ReportListItem { query: QuerySpec; visual: ReportVisual | null; accessible: boolean; shares: ShareDto[]; rowVersion: string }
export interface ReportInput { reportName: string; description: string | null; sourceCode: string; query: QuerySpec; visual: ReportVisual | null; isShared: boolean; rowVersion?: string | null }

export interface DashboardListItem {
  id: number; dashboardName: string; description: string | null; ownerUserId: number; ownerName: string; isShared: boolean; isOwner: boolean;
  canEdit: boolean; widgetCount: number; updatedAt: string;
}
export interface WidgetDto {
  id: number; title: string; widgetType: string; sourceCode: string; sourceName: string; query: QuerySpec; visual: ReportVisual | null;
  posX: number; posY: number; width: number; height: number; accessible: boolean;
}
export interface BoardDetail {
  id: number; dashboardName: string; description: string | null; ownerUserId: number; ownerName: string; isShared: boolean; isOwner: boolean;
  canEdit: boolean; widgets: WidgetDto[]; shares: ShareDto[]; rowVersion: string;
}
export interface WidgetInput { title: string; widgetType: string; sourceCode: string; query: QuerySpec; visual: ReportVisual | null; width: number; height: number; posX?: number | null; posY?: number | null }
export interface WidgetPosition { widgetId: number; posX: number; posY: number; width: number; height: number }
export interface WidgetData { denied: boolean; message: string | null; result: QueryResult | null }

// ------------------------------------------------------------------ AI
export interface AiBudget { id: number; periodMonth: string; tokenLimit: number | null; costLimit: number | null; usedTokens: number; usedCost: number }
export interface AiStatus {
  canUse: boolean; canConfirm: boolean; canManage: boolean; configured: boolean; providerName: string | null; model: string | null;
  budget: AiBudget | null; budgetExhausted: boolean; pendingProposals: number;
}
export interface AiProvider {
  id: number; providerCode: string; displayName: string; baseUrl: string | null; defaultModel: string; isActive: boolean; apiKeyHint: string;
  inputCostPerMTok: number | null; outputCostPerMTok: number | null; rowVersion: string;
}
export interface AiProviderInput {
  providerCode: string; displayName: string; baseUrl: string | null; apiKey: string | null; defaultModel: string; isActive: boolean;
  inputCostPerMTok: number | null; outputCostPerMTok: number | null; rowVersion?: string | null;
}
export interface UsageRow { day: string; userId: number | null; userName: string | null; model: string; feature: string; calls: number; tokensIn: number; tokensOut: number; cost: number }
export interface UsageReport { from: string; to: string; tokensIn: number; tokensOut: number; cost: number; rows: UsageRow[] }
export interface ConversationListItem { id: number; title: string | null; agentType: string; updatedAt: string; pendingProposals: number }
export interface AiMessage { id: number; role: 'USER' | 'ASSISTANT'; content: string; tools: string[]; createdAt: string }
export interface Proposal {
  id: number; conversationId: number | null; actionType: string; title: string; rationale: string | null; payload: Record<string, unknown>;
  requiredPermission: string; status: string; createdAt: string; expiresAt: string; requestedByName: string | null; confirmedByName: string | null;
  confirmedAt: string | null; executedAt: string | null; targetEntity: string | null; targetId: number | null; result: Record<string, unknown> | null; canConfirm: boolean;
  /** Set for proposals made by an AI OS agent (ActionType AGENT_TOOL) or a workflow approval gate (WORKFLOW_GATE). */
  runId?: number | null; agentCode?: string | null; toolCode?: string | null; riskLevel?: string | null; policyReason?: string | null;
}
export interface ConversationDetail { id: number; title: string | null; agentType: string; messages: AiMessage[]; proposals: Proposal[] }
export interface ProviderTestResult { ok: boolean; message: string; tokensIn: number; tokensOut: number }
