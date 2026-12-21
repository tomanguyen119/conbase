// M-14 (V106): estimates of one scope (BOQ number + estimate type) are numbered 1, 2, 3…; approving a newer one marks the previous approved one
// SUPERSEDED, and an older version can no longer be submitted / approved (ESTIMATE_VERSION_OUTDATED).
import { HttpError } from '../../services/http';
import type { EstimateDto } from '../../types/commercial';

/** Newest approved version of the same type above this draft / pending estimate (the list of one BOQ); null when it is not outdated. */
export function newerApprovedVersion(e: Pick<EstimateDto, 'id' | 'estimateType' | 'versionNo' | 'status'>, all: Pick<EstimateDto, 'id' | 'estimateType' | 'versionNo' | 'status'>[]): number | null {
  if (e.status !== 'DRAFT' && e.status !== 'PENDING_APPROVAL') return null;
  const newer = all.filter(o => o.id !== e.id && o.estimateType === e.estimateType && o.status === 'APPROVED' && o.versionNo > e.versionNo).map(o => o.versionNo);
  return newer.length ? Math.max(...newer) : null;
}

/** Message for a refused submit / approval: ESTIMATE_VERSION_OUTDATED gets what to do next. */
export function estimateErrorMessage(e: unknown): string {
  if (e instanceof HttpError && e.error.code === 'ESTIMATE_VERSION_OUTDATED')
    return `Phiên bản dự toán đã cũ: ${e.message} Dự toán hiện hành là phiên bản mới nhất đã duyệt – lập dự toán mới nếu cần điều chỉnh.`;
  return e instanceof Error ? e.message : String(e);
}

/** Warning of a budget made from an estimate that a newer approved version has since superseded (the budget keeps its link and amounts). */
export function budgetSourceWarning(b: { estimateNo: string | null; estimateVersionNo?: number | null; estimateSuperseded?: boolean; estimateNewestVersionNo?: number | null }): string | null {
  if (!b.estimateNo || !b.estimateSuperseded) return null;
  const v = b.estimateVersionNo != null ? ` (phiên bản ${b.estimateVersionNo})` : '';
  const n = b.estimateNewestVersionNo != null ? ` – phiên bản ${b.estimateNewestVersionNo} đã được duyệt` : '';
  return `Dự toán nguồn ${b.estimateNo}${v} đã có phiên bản mới${n}. Ngân sách này không tự cập nhật: lập bản điều chỉnh và “Lấy từ dự toán” phiên bản mới nếu cần.`;
}
