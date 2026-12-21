// PROJECT_HAS_OPEN_ITEMS (Q1): the server refuses to complete / close a project while documents are open and lists them in the error details –
// kind → ["id|số|trạng thái"] (a final settlement is given by its contract's id and number; equipment by the machine's id and code, status IN_USE).
// PROJECT_CLOSE_BLOCKED (D6-03): same details, when a condition the company switched on (incidents, WBS cost settlements, closeout documents) blocks.
import { HttpError } from '../../services/http';
import { acceptanceStatus, claimStatus, equipmentCondition, incidentStatus, ncrStatus, settlementStatus } from '../../utils/labels';

/** Error codes of a refused completion / closing that carry the open documents. */
export const PROJECT_CLOSE_CODES = ['PROJECT_HAS_OPEN_ITEMS', 'PROJECT_CLOSE_BLOCKED'];
const costSettlementLabels: Record<string, { label: string }> = {
  DRAFT: { label: 'Nháp' }, PENDING_APPROVAL: { label: 'Chờ duyệt' }, REOPEN_PENDING: { label: 'Chờ duyệt mở lại' },
};
const closeoutLabels: Record<string, { label: string }> = {
  NOT_SUBMITTED: { label: 'Chưa nộp' }, SUBMITTED: { label: 'Đã nộp – chờ duyệt' }, MISSING: { label: 'Chưa lập checklist' },
};

export interface OpenItem { id: number; docNo: string; status: string; statusLabel: string; href: string }
export interface OpenItemGroup { kind: string; title: string; items: OpenItem[] }

const KINDS: { kind: string; title: string; labels: Record<string, { label: string }>; href: (id: number, projectId: number) => string }[] = [
  { kind: 'acceptances', title: 'Biên bản nghiệm thu chưa duyệt', labels: acceptanceStatus, href: id => `/acceptances/${id}` },
  { kind: 'paymentClaims', title: 'Hồ sơ thanh toán chưa hoàn tất', labels: claimStatus, href: id => `/payment-claims/${id}` },
  { kind: 'ncrs', title: 'NCR chưa đóng', labels: ncrStatus, href: (_, projectId) => `/projects/${projectId}?tab=quality` },
  { kind: 'finalSettlements', title: 'Quyết toán hợp đồng chưa duyệt', labels: settlementStatus, href: id => `/contracts/${id}` },
  // BAD-018: equipment still assigned to the project (id and code of the machine) – return it before completing / closing
  { kind: 'equipment', title: 'Thiết bị đang điều động (thu hồi trước)', labels: equipmentCondition, href: id => `/equipment/${id}` },
  // D6-03: switched on per company (Cài đặt vòng đời dự án)
  { kind: 'incidents', title: 'Sự cố chưa đóng', labels: incidentStatus, href: (_, projectId) => `/projects/${projectId}?tab=safety` },
  { kind: 'costSettlements', title: 'Quyết toán chi phí WBS chưa duyệt', labels: costSettlementLabels, href: id => `/cost-settlements/${id}` },
  { kind: 'closeout', title: 'Hồ sơ hoàn công chưa đủ', labels: closeoutLabels, href: (_, projectId) => `/projects/${projectId}?tab=lifecycle` },
];

/** The open documents of a PROJECT_HAS_OPEN_ITEMS / PROJECT_CLOSE_BLOCKED refusal, grouped by kind; null for any other error. */
export function projectOpenItems(e: unknown, projectId: number): OpenItemGroup[] | null {
  if (!(e instanceof HttpError) || !PROJECT_CLOSE_CODES.includes(e.error.code)) return null;
  return openItemGroups(e.error.details ?? {}, projectId);
}

/** Groups "id|số|trạng thái" lines by kind (also used for the close-check report). */
export function openItemGroups(d: Record<string, string[]>, projectId: number): OpenItemGroup[] {
  return KINDS.filter(k => d[k.kind]?.length).map(k => ({
    kind: k.kind, title: k.title,
    items: d[k.kind].map(raw => {
      const [id, docNo, status] = raw.split('|');
      return { id: Number(id), docNo: docNo || `#${id}`, status: status ?? '', statusLabel: k.labels[status]?.label ?? status ?? '', href: k.href(Number(id), projectId) };
    }),
  }));
}
