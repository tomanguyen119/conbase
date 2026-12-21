// Đợt 3 – Business Process Center (mirror of Conbase.Application.Processes DTOs).

export interface ProcessStatusCount { status: string; label: string; count: number; pending: boolean }

export interface ProcessStepSummary {
  key: string; module: string; name: string; supported: boolean; projectFiltered: boolean; external: boolean; col: number; row: number;
  docType: string | null; traceType: string | null; listRoute: string | null; total: number | null; pendingTotal: number | null; counts: ProcessStatusCount[];
}
export interface ProcessEdgeDto { from: string; to: string; label: string | null }
export interface ProcessModuleView { key: string; name: string; description: string; projectId: number | null; steps: ProcessStepSummary[]; edges: ProcessEdgeDto[] }

export interface ProcessModuleCard {
  key: string; name: string; description: string; order: number; linkOnly: boolean; linkRoute: string | null; pendingCount: number | null; steps: number; unsupportedSteps: number;
}
export interface ProcessMap { projectId: number | null; modules: ProcessModuleCard[] }

export interface ProcessWorkflowStep {
  stepNo: number; stepName: string; approvalMode: string; approverType: string; approverRoleName: string | null; minAmount: number | null; slaHours: number | null; conditionText: string | null;
}
export interface ProcessWorkflow {
  id: number; workflowCode: string; workflowName: string; versionNo: number; scopeLabel: string | null; minAmount: number | null; maxAmount: number | null; priority: number;
  steps: ProcessWorkflowStep[];
}
export interface ProcessRule { code: string; text: string }
export interface ProcessStepDetail {
  key: string; module: string; moduleName: string; name: string; purpose: string; supported: boolean; roles: string[]; tenantRoles: string[]; inputs: string[]; outputs: string[];
  rules: ProcessRule[]; docType: string | null; workflows: ProcessWorkflow[]; listRoute: string | null; traceType: string | null; projectFiltered: boolean;
  projectId: number | null; total: number | null; counts: ProcessStatusCount[];
}

export type TraceType = 'PURCHASE_REQUEST' | 'RFQ' | 'PURCHASE_ORDER' | 'STOCK_DOCUMENT' | 'AP_INVOICE' | 'SUPPLIER_PAYMENT' | 'PAYMENT_ORDER' | 'CONTRACT'
  | 'ACCEPTANCE' | 'PAYMENT_CLAIM' | 'AR_INVOICE' | 'RECEIPT_VOUCHER';

export interface TraceNode {
  key: string; visible: boolean; docType: TraceType | null; typeLabel: string | null; id: number | null; title: string; docNo: string | null; status: string | null;
  amount: number | null; currencyCode: string | null; docDate: string | null; projectCode: string | null; route: string | null; depth: number; isStart: boolean;
}
export interface TraceEdge { from: string; to: string; label: string | null }
export interface DocumentTraceResult { docType: TraceType; id: number; nodes: TraceNode[]; edges: TraceEdge[]; truncated: boolean; maxDepth: number; maxNodes: number }
