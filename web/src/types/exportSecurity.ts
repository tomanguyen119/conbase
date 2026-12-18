/** Export Security Pipeline (V091): classification rules, export policies, export audit log and approval requests. */
export type Classification = 'PUBLIC' | 'INTERNAL' | 'CONFIDENTIAL' | 'HIGHLY_CONFIDENTIAL';
export type PolicyAction = 'ALLOW' | 'DENY' | 'REQUIRE_MFA' | 'REQUIRE_APPROVAL' | 'MAX_ROWS' | 'MAX_FILE_SIZE';
export type ExportResultCode = 'SUCCESS' | 'DENIED' | 'FAILED' | 'PENDING_APPROVAL';

export interface ExportPreflight {
  allowed: boolean; classification: Classification; requiresMfa: boolean; mfaSatisfied: boolean; requiresApproval: boolean;
  warning: string | null; maxRows: number | null; maxFileSize: number | null; denyMessage: string | null;
}
export interface ExportRoleOption { id: number; roleCode: string; roleName: string }
/** One kind of file Conbase delivers (shared export inventory); suggestedClassification is only a hint for the admin's rules. */
export interface ExportPoint { module: string; documentType: string; name: string; formats: string; purpose: string; suggestedClassification: string }
export interface ExportCatalog {
  modules: { module: string; documentTypes: string[] }[];
  points: ExportPoint[];
  formats: string[]; purposes: string[]; classifications: Classification[]; actions: PolicyAction[]; roles: ExportRoleOption[];
}
export interface ClassificationRule {
  id: number; tenantId: number | null; module: string; documentType: string | null; classification: Classification; note: string | null;
  isActive: boolean; versionNo: number; createdAt: string; updatedAt: string | null; updatedByName: string | null; rowVersion: string; isSystem: boolean;
}
export interface ClassificationRuleInput { module: string; documentType: string | null; classification: Classification; note: string | null; isActive: boolean; rowVersion: string | null }
export interface ExportPolicy {
  id: number; tenantId: number | null; policyName: string; policyAction: PolicyAction; roleId: number | null; roleName: string | null;
  module: string | null; documentType: string | null; classification: Classification | null; exportFormat: string | null; purpose: string | null;
  limitValue: number | null; note: string | null; isActive: boolean; versionNo: number; createdAt: string; updatedAt: string | null;
  updatedByName: string | null; rowVersion: string; isSystem: boolean;
}
export interface ExportPolicyInput {
  policyName: string; policyAction: PolicyAction; roleId: number | null; module: string | null; documentType: string | null;
  classification: Classification | null; exportFormat: string | null; purpose: string | null; limitValue: number | null; note: string | null;
  isActive: boolean; rowVersion: string | null;
}
export interface PolicyChange { id: number; versionNo: number; changeType: 'CREATE' | 'UPDATE' | 'DELETE'; snapshotJson: string; changedByName: string | null; changedAt: string }
export interface ExportAuditRow {
  id: number; createdAt: string; userId: number | null; userName: string | null; fullName: string | null; actorType: 'USER' | 'SYSTEM'; actorDetail: string | null;
  module: string; documentType: string; exportFormat: string; purpose: string; classification: Classification; fileName: string; documentCode: string | null;
  entityName: string | null; entityId: number | null; projectId: number | null; result: ExportResultCode; reasonCode: string | null;
  exportPolicyId: number | null; exportPolicyVersion: number | null; watermarkPolicyId: number | null; watermarkPolicyVersion: number | null;
  watermarked: boolean; rowCountValue: number | null; fileSize: number | null; fileSha256: string | null; approvalRequestId: number | null;
  notes: string | null; ipAddress: string | null; userAgent: string | null; deviceName: string | null;
}
export interface ExportStatBucket { key: string; count: number }
export interface ExportAuditStats {
  total: number; success: number; denied: number; failed: number; pendingApproval: number; watermarked: number; totalBytes: number;
  byModule: ExportStatBucket[]; byFormat: ExportStatBucket[]; byClassification: ExportStatBucket[]; topUsers: ExportStatBucket[]; byDay: ExportStatBucket[];
}
export interface ExportAuditFilter {
  from?: string; to?: string; module?: string; documentType?: string; format?: string; classification?: string; result?: string; purpose?: string; search?: string;
}
export interface ExportApprovalRow {
  id: number; requestNo: string; requestedBy: number; requestedByName: string | null; module: string; documentType: string; exportFormat: string;
  purpose: string; classification: Classification; fileName: string; documentCode: string | null; status: string; workflowInstanceId: number | null;
  createdAt: string; decidedAt: string | null; expiresAt: string | null; usedAt: string | null;
}
