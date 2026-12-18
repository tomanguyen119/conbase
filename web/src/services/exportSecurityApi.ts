import { http } from './http';
import type { ListParams, PagedResult } from '../types/api';
import type {
  ClassificationRule, ClassificationRuleInput, ExportApprovalRow, ExportAuditFilter, ExportAuditRow, ExportAuditStats, ExportCatalog, ExportPolicy,
  ExportPolicyInput, ExportPreflight, PolicyChange,
} from '../types/exportSecurity';

const B = '/api/security/exports';
const rv = (rowVersion: string) => `?rowVersion=${encodeURIComponent(rowVersion)}`;

/** Bảo mật → Chính sách xuất tài liệu / Lịch sử xuất tài liệu (Export Security Pipeline, V091). */
export const exportSecurityApi = {
  preflight: (p: { module: string; documentType: string; format: string; purpose?: string }) => http.get<ExportPreflight>(`${B}/preflight`, p),
  catalog: () => http.get<ExportCatalog>(`${B}/catalog`),
  classifications: () => http.get<ClassificationRule[]>(`${B}/classifications`),
  createClassification: (i: ClassificationRuleInput) => http.post<ClassificationRule>(`${B}/classifications`, i),
  updateClassification: (id: number, i: ClassificationRuleInput) => http.put<ClassificationRule>(`${B}/classifications/${id}`, i),
  deleteClassification: (id: number, rowVersion: string) => http.del<boolean>(`${B}/classifications/${id}${rv(rowVersion)}`),
  classificationHistory: (id: number) => http.get<PolicyChange[]>(`${B}/classifications/${id}/history`),
  policies: () => http.get<ExportPolicy[]>(`${B}/policies`),
  createPolicy: (i: ExportPolicyInput) => http.post<ExportPolicy>(`${B}/policies`, i),
  updatePolicy: (id: number, i: ExportPolicyInput) => http.put<ExportPolicy>(`${B}/policies/${id}`, i),
  deletePolicy: (id: number, rowVersion: string) => http.del<boolean>(`${B}/policies/${id}${rv(rowVersion)}`),
  policyHistory: (id: number) => http.get<PolicyChange[]>(`${B}/policies/${id}/history`),
  audit: (f: ExportAuditFilter & ListParams) => http.get<PagedResult<ExportAuditRow>>(`${B}/audit`, f as ListParams),
  stats: (f: ExportAuditFilter) => http.get<ExportAuditStats>(`${B}/audit/stats`, f as ListParams),
  /** The log itself is exported through the pipeline (SECURITY / EXPORT_AUDIT_LOG, classified CONFIDENTIAL). */
  exportAudit: (f: ExportAuditFilter, format: 'xlsx' | 'csv') =>
    http.download(`${B}/audit/export`, { ...f, format } as ListParams, `lich-su-xuat-tai-lieu.${format}`,
      { module: 'SECURITY', documentType: 'EXPORT_AUDIT_LOG', format: format.toUpperCase() }),
  approvals: (box: 'mine' | 'all', p: ListParams) => http.get<PagedResult<ExportApprovalRow>>(`${B}/approvals`, { ...p, box }),
};
