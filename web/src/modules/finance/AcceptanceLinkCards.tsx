import { useQuery } from '@tanstack/react-query';
import { Alert, Card, CardBody, CardHeader, ErrorState, Field, PageLoader, Select } from '../../design-system';
import { useCan } from '../../hooks/usePermission';
import { acceptanceApi } from '../../services/financeApi';
import type { AcceptanceOverSiteRule, AcceptanceQualityIssue, AcceptanceQualityRule, AcceptanceSiteSuggestion, ProgressReconciliationRow } from '../../types/finance';
import { P } from '../../types/permissions';
import { fmtNumber, fmtPercent } from '../../utils/format';
import { useFinAction } from './hooks';
import { Money } from './shared';

/** W2-05: Vietnamese labels of the project's acceptance rules. */
export const overSiteRuleLabel: Record<AcceptanceOverSiteRule, string> = {
  BLOCK: 'Chặn – không nghiệm thu vượt khối lượng hiện trường đã xác nhận',
  SECOND_APPROVER: 'Cho vượt khi có lý do và người duyệt thứ hai',
};
export const qualityRuleLabel: Record<AcceptanceQualityRule, string> = {
  OFF: 'Không kiểm tra',
  WARN: 'Cảnh báo (vẫn cho nghiệm thu)',
  BLOCK: 'Chặn nghiệm thu',
};

export const qualityIssueText = (i: AcceptanceQualityIssue) =>
  `${i.refNo} – ${i.kind === 'NCR_OPEN' ? 'NCR chưa đóng' : 'kiểm tra không đạt chưa xử lý'}${i.wbsCode ? ` (WBS ${i.wbsCode})` : ''}`;

/**
 * "Lấy KL hiện trường": the suggested quantities go into the form's quantity inputs (only for items shown in the form); quantities the user typed for
 * other items are kept, and every value stays editable. Returns the new map and how many items were filled.
 */
export function applySiteSuggestions(qty: Record<number, string>, suggestions: AcceptanceSiteSuggestion[], shown: number[]): { qty: Record<number, string>; filled: number } {
  const allowed = new Set(shown);
  const next = { ...qty };
  let filled = 0;
  for (const s of suggestions) {
    if (!allowed.has(s.boqItemId) || s.suggested <= 0) continue;
    next[s.boqItemId] = String(s.suggested);
    filled++;
  }
  return { qty: next, filled };
}

/** Open quality problems on the acceptance's WBS: a warning (rule WARN) or the reason it cannot go on (rule BLOCK). */
export function QualityWarnings({ rule, issues, className }: { rule?: AcceptanceQualityRule | null; issues?: AcceptanceQualityIssue[]; className?: string }) {
  if (!issues || issues.length === 0 || rule === 'OFF') return null;
  return (
    <Alert tone={rule === 'BLOCK' ? 'danger' : 'warning'} className={className}>
      <p className="font-medium">{rule === 'BLOCK'
        ? 'Hạng mục WBS còn vấn đề chất lượng chưa xử lý – dự án chặn trình / duyệt nghiệm thu cho đến khi xử lý xong:'
        : 'Cảnh báo chất lượng: hạng mục WBS của biên bản còn vấn đề chưa xử lý (dự án chỉ cảnh báo, vẫn trình được):'}</p>
      <ul className="mt-1 list-disc pl-5">{issues.map(i => <li key={`${i.kind}-${i.id}`}>{qualityIssueText(i)}{i.detail ? <span className="text-ink-muted"> – {i.detail}</span> : null}</li>)}</ul>
    </Alert>
  );
}

/** Project setting (Ngân sách & báo cáo): acceptances past the verified site quantity, and open quality problems on the WBS. */
export function AcceptancePolicyCard({ projectId }: { projectId: number }) {
  const canManage = useCan(P.fin.budgetManage);
  const q = useQuery({ queryKey: ['acceptance', 'policy', projectId], queryFn: () => acceptanceApi.sitePolicy(projectId) });
  const a = useFinAction();
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const p = q.data;
  return (
    <Card>
      <CardHeader title="Chính sách nghiệm thu" />
      <CardBody className="space-y-3">
        {a.err && <Alert tone="danger">{a.err}</Alert>}
        <div className="grid gap-4 md:grid-cols-2">
          <Field label="Nghiệm thu vượt khối lượng hiện trường đã xác nhận"
            hint={p.acceptanceOverSiteRule === 'SECOND_APPROVER' ? 'Biên bản vượt phải có lý do và được ít nhất hai người khác người lập duyệt (thêm bước duyệt điều kiện "Vượt khối lượng hiện trường = Có" trong quy trình ACCEPTANCE).' : undefined}>
            <Select aria-label="Nghiệm thu vượt khối lượng hiện trường" value={p.acceptanceOverSiteRule} disabled={!canManage || a.busy}
              onChange={e => void a.run(() => acceptanceApi.saveSitePolicy(projectId, { acceptanceOverSiteRule: e.target.value as AcceptanceOverSiteRule }), 'Đã cập nhật chính sách.')}>
              {Object.entries(overSiteRuleLabel).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
          <Field label="Chất lượng chưa đạt trên hạng mục WBS (NCR mở, kiểm tra không đạt)"
            hint={p.acceptanceQualityRule === 'BLOCK' ? 'Không lập / trình / duyệt nghiệm thu khi WBS của biên bản còn NCR chưa đóng hoặc phiếu kiểm tra không đạt chưa xử lý.' : undefined}>
            <Select aria-label="Chất lượng chưa đạt trên hạng mục WBS" value={p.acceptanceQualityRule} disabled={!canManage || a.busy}
              onChange={e => void a.run(() => acceptanceApi.saveSitePolicy(projectId, { acceptanceQualityRule: e.target.value as AcceptanceQualityRule }), 'Đã cập nhật chính sách.')}>
              {Object.entries(qualityRuleLabel).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        </div>
      </CardBody>
    </Card>
  );
}

/** Schedule progress minus the share of value accepted with the investor (positive: work done but not yet accepted). */
/** BAD-025: a WBS item mapped only to a construction (non-contract) BOQ is not valued. */
export const NO_CONTRACT_BOQ = 'chưa có BOQ hợp đồng';
export const reconGap = (r: ProgressReconciliationRow) => Math.round((r.progressPercent - r.revenueAcceptedPercent) * 100) / 100;

/** D4: % progress (WBS) vs % value of the verified site quantity vs % value accepted, per WBS item (read only). */
export function ProgressReconciliationCard({ projectId }: { projectId: number }) {
  const q = useQuery({ queryKey: ['acceptance', 'recon', projectId], queryFn: () => acceptanceApi.progressReconciliation(projectId) });
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const rows = q.data.rows;
  return (
    <Card>
      <CardHeader title="Đối chiếu tiến độ – hiện trường – nghiệm thu theo WBS" />
      <CardBody className="text-sm text-ink-muted">Giá trị tính theo đơn giá BOQ của hợp đồng doanh thu (chủ đầu tư) để so sánh được – BOQ thi công không cộng thêm; tỷ lệ % trên giá trị BOQ hợp đồng của hạng mục. Hạng mục cha cộng dồn từ hạng mục con.</CardBody>
      {rows.length === 0 ? <CardBody>Chưa có WBS hoặc BOQ đã duyệt.</CardBody> : (
        <div className="overflow-x-auto"><table className="w-full text-sm">
          <caption className="sr-only">Đối chiếu tiến độ, khối lượng hiện trường và nghiệm thu theo WBS</caption>
          <thead className="bg-slate-50 text-left text-ink-muted"><tr>
            {['WBS', 'Tiến độ', 'Giá trị BOQ', 'Hiện trường đã xác nhận', 'NT nội bộ', 'NT chủ đầu tư', 'NT thầu phụ / NCC', 'Tiến độ − NT CĐT'].map((h, i) =>
              <th key={h} scope="col" className={`px-3 py-2 ${i > 0 ? 'text-right' : ''}`}>{h}</th>)}
          </tr></thead>
          <tbody>{rows.map(r => {
            const gap = reconGap(r);
            return (
              <tr key={r.wbsItemId ?? 'none'} className="border-t border-line">
                <td className="px-3 py-2" style={{ paddingLeft: `${0.75 + (r.level - 1) * 1}rem` }}><span className="font-medium">{r.wbsCode ?? '—'}</span> {r.wbsName}</td>
                <td className="px-3 py-2 text-right tabular-nums">{r.wbsItemId == null ? '—' : fmtPercent(r.progressPercent)}</td>
                <td className="px-3 py-2 text-right">{r.noContractBoq ? <span className="text-xs text-amber-800">{NO_CONTRACT_BOQ}</span> : <Money v={r.boqValue} />}</td>
                <td className="px-3 py-2 text-right"><Money v={r.siteValue} /> <span className="text-xs text-ink-muted">{fmtNumber(r.sitePercent)}%</span></td>
                <td className="px-3 py-2 text-right"><Money v={r.internalAcceptedValue} /> <span className="text-xs text-ink-muted">{fmtNumber(r.internalAcceptedPercent)}%</span></td>
                <td className="px-3 py-2 text-right"><Money v={r.revenueAcceptedValue} /> <span className="text-xs text-ink-muted">{fmtNumber(r.revenueAcceptedPercent)}%</span></td>
                <td className="px-3 py-2 text-right"><Money v={r.costAcceptedValue} /> <span className="text-xs text-ink-muted">{fmtNumber(r.costAcceptedPercent)}%</span></td>
                <td className={`px-3 py-2 text-right tabular-nums ${r.wbsItemId != null && Math.abs(gap) >= 10 ? 'font-medium text-amber-800' : ''}`}>{r.wbsItemId == null ? '—' : `${fmtNumber(gap)}%`}</td>
              </tr>);
          })}</tbody>
        </table></div>)}
    </Card>
  );
}
