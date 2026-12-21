// PROJECT_HAS_OPEN_ITEMS (Q1): the server refuses to complete / close a project while documents are open and lists them in the error details –
// kind → ["id|số|trạng thái"] (a final settlement is given by its contract's id and number; equipment by the machine's id and code, status IN_USE).
import { HttpError } from '../../services/http';
import { acceptanceStatus, claimStatus, equipmentCondition, ncrStatus, settlementStatus } from '../../utils/labels';

export interface OpenItem { id: number; docNo: string; status: string; statusLabel: string; href: string }
export interface OpenItemGroup { kind: string; title: string; items: OpenItem[] }

const KINDS: { kind: string; title: string; labels: Record<string, { label: string }>; href: (id: number, projectId: number) => string }[] = [
  { kind: 'acceptances', title: 'Biên bản nghiệm thu chưa duyệt', labels: acceptanceStatus, href: id => `/acceptances/${id}` },
  { kind: 'paymentClaims', title: 'Hồ sơ thanh toán chưa hoàn tất', labels: claimStatus, href: id => `/payment-claims/${id}` },
  { kind: 'ncrs', title: 'NCR chưa đóng', labels: ncrStatus, href: (_, projectId) => `/projects/${projectId}?tab=quality` },
  { kind: 'finalSettlements', title: 'Quyết toán hợp đồng chưa duyệt', labels: settlementStatus, href: id => `/contracts/${id}` },
  // BAD-018: equipment still assigned to the project (id and code of the machine) – return it before completing / closing
  { kind: 'equipment', title: 'Thiết bị đang điều động (thu hồi trước)', labels: equipmentCondition, href: id => `/equipment/${id}` },
];

/** The open documents of a PROJECT_HAS_OPEN_ITEMS refusal, grouped by kind; null for any other error. */
export function projectOpenItems(e: unknown, projectId: number): OpenItemGroup[] | null {
  if (!(e instanceof HttpError) || e.error.code !== 'PROJECT_HAS_OPEN_ITEMS') return null;
  const d = e.error.details ?? {};
  return KINDS.filter(k => d[k.kind]?.length).map(k => ({
    kind: k.kind, title: k.title,
    items: d[k.kind].map(raw => {
      const [id, docNo, status] = raw.split('|');
      return { id: Number(id), docNo: docNo || `#${id}`, status: status ?? '', statusLabel: k.labels[status]?.label ?? status ?? '', href: k.href(Number(id), projectId) };
    }),
  }));
}
