import { useState } from 'react';
import { Navigate, useParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { AlertTriangle, Lock, Plus, Send, Unlock, XCircle } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Textarea, toast } from '../../design-system';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { useCan } from '../../hooks/usePermission';
import { costControlApi, costSettlementApi } from '../../services/financeApi';
import { constructionApi } from '../../services/operationsApi';
import type { CostSettlementDetail, CostSettlementHead, CostSettlementLine } from '../../types/finance';
import type { Tone } from '../../design-system/Badge';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtMoney } from '../../utils/format';
import { ApprovalCard, today } from '../purchasing/shared';
import { Money } from './shared';
import { FINANCE_KEYS, useFinAction } from './hooks';

export const costSettlementStatus: Record<string, { label: string; tone: Tone }> = {
  DRAFT: { label: 'Nháp', tone: 'neutral' }, PENDING_APPROVAL: { label: 'Chờ duyệt', tone: 'info' }, APPROVED: { label: 'Đã quyết toán', tone: 'success' },
  REOPEN_PENDING: { label: 'Chờ duyệt mở lại', tone: 'warning' }, REOPENED: { label: 'Đã mở lại', tone: 'neutral' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};

/** Scope label of a settlement: the WBS item (and what is under it) or the whole project. */
export const settlementScope = (h: Pick<CostSettlementHead, 'wbsItemId' | 'wbsCode' | 'wbsName'>) =>
  h.wbsItemId ? `WBS ${h.wbsCode} – ${h.wbsName}` : 'Toàn dự án';

/** Totals of the lines (same sums as the server snapshot). */
export function settlementTotals(lines: CostSettlementLine[]) {
  const s = (f: (l: CostSettlementLine) => number) => lines.reduce((a, l) => a + f(l), 0);
  return {
    budget: s(l => l.budget), committed: s(l => l.committed), incurred: s(l => l.incurred), settled: s(l => l.settled),
    estimateToComplete: s(l => l.estimateToComplete), estimateAtCompletion: s(l => l.estimateAtCompletion), variance: s(l => l.variance),
  };
}

function CreateDialog({ projectId, open, onClose, onCreated }: { projectId: number; open: boolean; onClose: () => void; onCreated: (id: number) => void }) {
  const wbs = useQuery({ queryKey: ['wbs-progress', projectId], queryFn: () => constructionApi.progress(projectId), enabled: open, staleTime: 60_000 });
  const a = useFinAction();
  const [f, setF] = useState({ wbs: '', date: today(), note: '' });
  const submit = async () => {
    if (!f.date) return a.setErr('Chọn ngày chốt.');
    if (f.date > today()) return a.setErr('Ngày chốt không được sau hôm nay.');
    const r = await a.run(() => costSettlementApi.create(projectId, { wbsItemId: f.wbs ? Number(f.wbs) : null, asOfDate: f.date, note: f.note.trim() || null }),
      'Đã lập quyết toán nháp.');
    if (r) { setF({ wbs: '', date: today(), note: '' }); onClose(); onCreated(r.head.id); }
  };
  return (
    <Modal open={open} onClose={onClose} size="sm" title="Lập quyết toán chi phí"
      description="Chốt chi phí của một hạng mục WBS (gồm các hạng mục con – một giai đoạn là một nút WBS) hoặc của toàn dự án. Sau khi duyệt, không ghi thêm chi phí vào phạm vi này."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={submit}>Lập nháp</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="space-y-4">
        <Field label="Phạm vi"><Select value={f.wbs} onChange={e => setF({ ...f, wbs: e.target.value })}>
          <option value="">Toàn dự án</option>
          {(wbs.data?.items ?? []).filter(w => w.status === 'ACTIVE').map(w => <option key={w.id} value={w.id}>{w.wbsCode} – {w.wbsName}</option>)}</Select></Field>
        <Field label="Ngày chốt" required><Input type="date" value={f.date} max={today()} onChange={e => setF({ ...f, date: e.target.value })} /></Field>
        <Field label="Ghi chú"><Textarea value={f.note} maxLength={1000} onChange={e => setF({ ...f, note: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

function LinesTable({ d }: { d: CostSettlementDetail }) {
  if (d.lines.length === 0) return <EmptyState title="Phạm vi chưa có ngân sách hay chi phí" />;
  const t = settlementTotals(d.lines);
  return (
    <div className="overflow-x-auto"><table className="w-full text-sm">
      <caption className="sr-only">Số liệu quyết toán theo hạng mục WBS và mã chi phí</caption>
      <thead className="bg-slate-50 text-left text-ink-muted"><tr>
        {['Hạng mục WBS', 'Mã chi phí', 'Ngân sách', 'Cam kết', 'Thực hiện', 'Đã trả', 'Còn lại (ETC)', 'EAC', 'Chênh lệch'].map((h, i) =>
          <th key={h} scope="col" className={`px-3 py-2 ${i >= 2 ? 'text-right' : ''}`}>{h}</th>)}</tr></thead>
      <tbody>{d.lines.map(l => (
        <tr key={`${l.wbsItemId ?? 0}-${l.costCodeId ?? 0}`} className="border-t border-line">
          <td className="px-3 py-2">{l.wbsItemId ? `${l.wbsCode} – ${l.wbsName}` : <span className="text-amber-800">Chưa phân bổ WBS</span>}</td>
          <td className="px-3 py-2">{l.costCodeId ? `${l.costCode} – ${l.costName}` : <span className="text-ink-muted">Chưa gán mã</span>}</td>
          {[l.budget, l.committed, l.incurred, l.settled, l.estimateToComplete, l.estimateAtCompletion].map((v, i) => <td key={i} className="px-3 py-2 text-right"><Money v={v} /></td>)}
          <td className={`px-3 py-2 text-right ${l.variance < 0 ? 'text-danger' : ''}`}><Money v={l.variance} /></td>
        </tr>))}</tbody>
      <tfoot><tr className="border-t border-line font-semibold"><td colSpan={2} className="px-3 py-2 text-right">Tổng</td>
        {[t.budget, t.committed, t.incurred, t.settled, t.estimateToComplete, t.estimateAtCompletion].map((v, i) => <td key={i} className="px-3 py-2 text-right"><Money v={v} /></td>)}
        <td className={`px-3 py-2 text-right ${t.variance < 0 ? 'text-danger' : ''}`}><Money v={t.variance} /></td></tr></tfoot>
    </table></div>
  );
}

function DetailDialog({ id, onClose }: { id: number | null; onClose: () => void }) {
  const q = useQuery({ queryKey: ['cost-settlement', id], queryFn: () => costSettlementApi.get(id!), enabled: id != null });
  const canManage = useCan(P.fin.budgetManage);
  const qc = useQueryClient();
  const [confirm, setConfirm] = useState<'submit' | 'cancel' | 'reopen' | null>(null);
  const d = q.data;
  // Errors (409/422 with the business reason) stay in the confirm dialog; success refreshes every finance view.
  const act = (fn: () => Promise<unknown>) => async () => {
    await fn();
    toast.success('Đã cập nhật quyết toán.');
    for (const k of FINANCE_KEYS) qc.invalidateQueries({ queryKey: [k] });
  };
  return (
    <Modal open={id != null} onClose={onClose} size="xl" title={d ? `Quyết toán ${d.head.settlementNo} – ${settlementScope(d.head)}` : 'Quyết toán chi phí'}
      footer={<div className="flex w-full flex-wrap justify-end gap-2">
        {d && canManage && d.head.status === 'DRAFT' && <>
          <Button variant="secondary" onClick={() => setConfirm('cancel')}><XCircle className="h-4 w-4" aria-hidden />Hủy nháp</Button>
          <Button onClick={() => setConfirm('submit')}><Send className="h-4 w-4" aria-hidden />Trình duyệt</Button></>}
        {d && canManage && d.head.status === 'APPROVED' &&
          <Button variant="secondary" onClick={() => setConfirm('reopen')}><Unlock className="h-4 w-4" aria-hidden />Đề nghị mở lại</Button>}
        <Button variant="secondary" onClick={onClose}>Đóng</Button></div>}>
      {q.isLoading ? <PageLoader /> : q.error || !d ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : (
        <div className="space-y-4">
          <dl className="grid gap-3 text-sm sm:grid-cols-2 lg:grid-cols-4">
            <div><dt className="text-ink-muted">Trạng thái</dt><dd><LabelBadge map={costSettlementStatus} status={d.head.status} /></dd></div>
            <div><dt className="text-ink-muted">Ngày chốt</dt><dd className="font-medium">{fmtDate(d.head.asOfDate)}</dd></div>
            <div><dt className="text-ink-muted">Ngày duyệt</dt><dd>{d.head.approvedAt ? fmtDateTime(d.head.approvedAt) : '—'}</dd></div>
            <div><dt className="text-ink-muted">Người lập</dt><dd>{d.head.createdByName ?? '—'}</dd></div>
            {d.head.note && <div className="sm:col-span-2 lg:col-span-4"><dt className="text-ink-muted">Ghi chú</dt><dd>{d.head.note}</dd></div>}
            {d.head.reopenReason && <div className="sm:col-span-2 lg:col-span-4"><dt className="text-ink-muted">Lý do mở lại</dt><dd>{d.head.reopenReason}
              {d.head.reopenedAt && <span className="text-ink-muted"> – mở lại {fmtDateTime(d.head.reopenedAt)}</span>}</dd></div>}
          </dl>
          <p className="text-sm text-ink-muted">{d.live
            ? 'Bản nháp: số liệu tính theo kiểm soát chi phí tại thời điểm xem; khi trình duyệt, số liệu được chốt lại.'
            : 'Số liệu đã chốt khi trình duyệt (không thay đổi theo chứng từ phát sinh sau).'}</p>
          {d.warnings.map(w => <Alert key={w.code} tone={w.severity === 'WARN' ? 'warning' : 'info'}>{w.message}</Alert>)}
          <LinesTable d={d} />
          {d.head.workflowInstanceId && <ApprovalCard type="COST_SETTLEMENT" id={d.head.id} title="Phê duyệt quyết toán / mở lại" />}
        </div>)}
      {d && confirm === 'submit' && <ConfirmDialog open onClose={() => setConfirm(null)} title="Trình duyệt quyết toán"
        message={`Chốt số liệu ${settlementScope(d.head)} đến ${fmtDate(d.head.asOfDate)} và trình Ban lãnh đạo. Khi được duyệt, chứng từ chi phí mới vào phạm vi này sẽ bị chặn.`}
        confirmLabel="Trình duyệt" onConfirm={act(() => costSettlementApi.submit(d.head.id, d.head.rowVersion))} />}
      {d && confirm === 'cancel' && <ConfirmDialog open onClose={() => setConfirm(null)} title="Hủy quyết toán nháp" tone="danger"
        message="Hủy bản nháp này? Có thể lập quyết toán mới cho cùng phạm vi sau đó." confirmLabel="Hủy nháp"
        onConfirm={act(() => costSettlementApi.cancel(d.head.id, d.head.rowVersion))} />}
      {d && confirm === 'reopen' && <ConfirmDialog open onClose={() => setConfirm(null)} title="Đề nghị mở lại quyết toán" requireReason reasonLabel="Lý do mở lại"
        message="Phạm vi vẫn khóa chi phí cho đến khi đề nghị được duyệt. Số liệu đã chốt được giữ làm lịch sử." confirmLabel="Gửi đề nghị"
        onConfirm={reason => act(() => costSettlementApi.reopen(d.head.id, reason, d.head.rowVersion))()} />}
    </Modal>
  );
}

/** Cost settlements of a project: list, create (fin.budget.manage), the detail with its frozen lines, approval and reopen. */
export function CostSettlementCard({ projectId }: { projectId: number }) {
  const q = useQuery({ queryKey: ['cost-settlements', projectId], queryFn: () => costSettlementApi.overview(projectId) });
  const canManage = useCan(P.fin.budgetManage);
  const [create, setCreate] = useState(false);
  const [open, setOpen] = useState<number | null>(null);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const o = q.data;
  return (
    <Card>
      <CardHeader title="Quyết toán chi phí theo WBS / giai đoạn / dự án"
        actions={canManage && <Button size="sm" onClick={() => setCreate(true)}><Plus className="h-4 w-4" aria-hidden />Lập quyết toán</Button>} />
      <CardBody className="space-y-3">
        {o.projectClosed
          ? <Alert tone="info"><span className="inline-flex items-center gap-1"><Lock className="h-4 w-4" aria-hidden />Chi phí toàn dự án đã quyết toán – không ghi thêm chi phí.</span></Alert>
          : o.closedWbsItemIds.length > 0 && <Alert tone="info"><span className="inline-flex items-center gap-1"><Lock className="h-4 w-4" aria-hidden />
            {o.closedWbsItemIds.length} hạng mục WBS đang khóa chi phí (đã quyết toán).</span></Alert>}
      </CardBody>
      {o.items.length === 0 ? <EmptyState title="Chưa có quyết toán chi phí" /> : (
        <div className="overflow-x-auto"><table className="w-full text-sm">
          <caption className="sr-only">Danh sách quyết toán chi phí</caption>
          <thead className="bg-slate-50 text-left text-ink-muted"><tr>
            {['Số', 'Phạm vi', 'Ngày chốt', 'Trạng thái', 'Thực hiện', 'EAC', ''].map((h, i) => <th key={i} scope="col" className={`px-3 py-2 ${i === 4 || i === 5 ? 'text-right' : ''}`}>{h}</th>)}</tr></thead>
          <tbody>{o.items.map(h => (
            <tr key={h.id} className="border-t border-line">
              <td className="px-3 py-2 font-medium">{h.settlementNo}</td>
              <td className="px-3 py-2">{settlementScope(h)}</td>
              <td className="px-3 py-2">{fmtDate(h.asOfDate)}</td>
              <td className="px-3 py-2"><LabelBadge map={costSettlementStatus} status={h.status} /></td>
              <td className="px-3 py-2 text-right">{h.status === 'DRAFT' ? '—' : <Money v={h.incurred} />}</td>
              <td className="px-3 py-2 text-right">{h.status === 'DRAFT' ? '—' : <Money v={h.estimateAtCompletion} />}</td>
              <td className="px-3 py-2 text-right"><Button size="sm" variant="ghost" onClick={() => setOpen(h.id)} aria-label={`Xem quyết toán ${h.settlementNo}`}>Xem</Button></td>
            </tr>))}</tbody>
        </table></div>)}
      <CreateDialog projectId={projectId} open={create} onClose={() => setCreate(false)} onCreated={setOpen} />
      <DetailDialog id={open} onClose={() => setOpen(null)} />
    </Card>
  );
}

/** What-if "the works finish N months later": extra time-related cost, EAC and profit before / after. An estimate – nothing is saved. */
export function DelayScenarioCard({ projectId }: { projectId: number }) {
  const [input, setInput] = useState('3');
  const [months, setMonths] = useState<number | null>(null);
  const [err, setErr] = useState<string>();
  const q = useQuery({ queryKey: ['delay-scenario', projectId, months], queryFn: () => costControlApi.delayScenario(projectId, months!), enabled: months != null });
  const run = () => {
    const n = Number(input);
    if (!Number.isInteger(n) || n < 1 || n > 36) { setErr('Số tháng chậm từ 1 đến 36.'); return; }
    setErr(undefined); setMonths(n);
  };
  const d = q.data;
  return (
    <Card>
      <CardHeader title="Kịch bản chậm tiến độ (ước tính)" />
      <CardBody className="space-y-3">
        <div className="flex flex-wrap items-end gap-3">
          <Field label="Số tháng chậm" error={err}><Input inputMode="numeric" className="w-28" value={input} onChange={e => setInput(e.target.value)} /></Field>
          <Button variant="secondary" onClick={run} loading={q.isFetching}>Tính</Button>
        </div>
        {q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : d && (
          <div className="space-y-3">
            <dl className="grid gap-3 text-sm sm:grid-cols-2 lg:grid-cols-4">
              <div><dt className="text-ink-muted">Chi phí phát sinh thêm</dt><dd className="font-semibold tabular-nums">{fmtMoney(d.extraCost, d.currencyCode)}</dd></div>
              <div><dt className="text-ink-muted">EAC hiện tại → mới</dt><dd className="tabular-nums">{fmtMoney(d.estimateAtCompletion, d.currencyCode)} → <b>{fmtMoney(d.newEstimateAtCompletion, d.currencyCode)}</b></dd></div>
              <div><dt className="text-ink-muted">Chênh lệch ngân sách</dt><dd className={`tabular-nums ${d.newVariance < 0 ? 'text-danger' : ''}`}>{fmtMoney(d.variance, d.currencyCode)} → <b>{fmtMoney(d.newVariance, d.currencyCode)}</b></dd></div>
              <div><dt className="text-ink-muted">Lợi nhuận dự kiến</dt><dd className="tabular-nums">{d.profit == null ? '—' : <>{fmtMoney(d.profit, d.currencyCode)} → <b className={d.newProfit! < 0 ? 'text-danger' : ''}>{fmtMoney(d.newProfit, d.currencyCode)}</b></>}</dd></div>
            </dl>
            {d.newEndDate && <p className="text-sm text-ink-muted">Hoàn thành dự kiến: {fmtDate(d.plannedEndDate)} → {fmtDate(d.newEndDate)}</p>}
            {d.notes.map(n => <Alert key={n} tone="info"><span className="inline-flex items-center gap-1"><AlertTriangle className="h-4 w-4" aria-hidden />{n}</span></Alert>)}
            {d.lines.length > 0 && <div className="overflow-x-auto"><table className="w-full text-sm">
              <caption className="sr-only">Chi phí theo thời gian phát sinh thêm</caption>
              <thead className="bg-slate-50 text-left text-ink-muted"><tr>
                {['Mã chi phí', 'Mức / tháng', 'Cơ sở', 'Phát sinh thêm'].map((h, i) => <th key={h} scope="col" className={`px-3 py-2 ${i === 1 || i === 3 ? 'text-right' : ''}`}>{h}</th>)}</tr></thead>
              <tbody>{d.lines.map(l => (
                <tr key={l.costCodeId} className="border-t border-line">
                  <td className="px-3 py-2">{l.costCode} – {l.costName}</td>
                  <td className="px-3 py-2 text-right"><Money v={l.monthlyCost} /></td>
                  <td className="px-3 py-2"><Badge>{l.basis === 'RECENT_3M' ? 'Bình quân 3 tháng gần nhất' : 'Ngân sách chia theo thời gian'}</Badge></td>
                  <td className="px-3 py-2 text-right"><Money v={l.extraCost} /></td>
                </tr>))}</tbody>
            </table></div>}
          </div>)}
      </CardBody>
    </Card>
  );
}

/** /cost-settlements/:id (links from approval tasks) → the finance tab of its project. */
export function CostSettlementRedirect() {
  const id = Number(useParams().id);
  const q = useQuery({ queryKey: ['cost-settlement', id], queryFn: () => costSettlementApi.get(id) });
  if (q.error) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  if (!q.data) return <PageLoader />;
  return <Navigate replace to={`/projects/${q.data.head.projectId}?tab=finance`} />;
}
