import { useLayoutEffect, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Ban, Copy, Edit3, Plus, Send, Trash2, Upload } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, IconButton, Input, Modal, PageLoader, Select, Textarea } from '../../design-system';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { useCan } from '../../hooks/usePermission';
import { ApprovalCard, today } from '../purchasing/shared';
import { Money } from './shared';
import { useFinAction } from './hooks';
import { ProjectCostAllocationCard, ProjectWbsCostCard } from './CostAllocationCards';
import { budgetApi, financeLookupApi } from '../../services/financeApi';
import type { BudgetDetail } from '../../types/finance';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtMoney, parseNumber } from '../../utils/format';
import { budgetStatus, budgetType } from '../../utils/labels';

function useCostCodes(enabled: boolean) {
  return useQuery({ queryKey: ['fin-cost-codes'], queryFn: financeLookupApi.costCodes, enabled, staleTime: 300_000 });
}

function BudgetEditor({ budget, open, onClose }: { budget: BudgetDetail; open: boolean; onClose: () => void }) {
  const codes = useCostCodes(open);
  const a = useFinAction(onClose);
  const [rows, setRows] = useState<{ costCodeId: string; description: string; amount: string }[]>([]);
  useLayoutEffect(() => {
    if (!open) return;
    a.setErr(undefined);
    setRows(budget.lines.length ? budget.lines.map(l => ({ costCodeId: String(l.costCodeId), description: l.description ?? '', amount: String(l.amount) })) : [{ costCodeId: '', description: '', amount: '' }]);
  }, [open, budget]); // eslint-disable-line react-hooks/exhaustive-deps
  const total = rows.reduce((s, r) => s + (parseNumber(r.amount) ?? 0), 0);
  const save = () => {
    const lines = rows.filter(r => r.costCodeId || r.amount).map(r => ({ costCodeId: Number(r.costCodeId), wbsItemId: null, description: r.description.trim() || null, amount: parseNumber(r.amount) ?? -1 }));
    if (lines.some(l => !l.costCodeId)) return a.setErr('Mỗi dòng phải chọn mã chi phí.');
    if (lines.some(l => l.amount < 0)) return a.setErr('Số tiền phải là số không âm.');
    if (new Set(lines.map(l => l.costCodeId)).size !== lines.length) return a.setErr('Mỗi mã chi phí chỉ xuất hiện một lần.');
    void a.run(() => budgetApi.update(budget.id, lines, budget.rowVersion), 'Đã lưu ngân sách.');
  };
  return (
    <Modal open={open} onClose={onClose} size="xl" title={`Ngân sách ${budget.budgetNo} (v${budget.versionNo})`} description="Ngân sách theo mã chi phí. Khi được duyệt, tổng ngân sách trở thành ngân sách của dự án."
      footer={<><span className="mr-auto text-sm">Tổng: <Money v={total} strong /></span><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={save}>Lưu</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="space-y-2">
        <div className="hidden gap-2 text-sm font-medium text-ink-muted sm:grid sm:grid-cols-[1fr_1fr_12rem_2.5rem]"><span>Mã chi phí</span><span>Diễn giải</span><span className="text-right">Số tiền</span><span /></div>
        {rows.map((r, i) => (
          <div key={i} className="grid gap-2 sm:grid-cols-[1fr_1fr_12rem_2.5rem] sm:items-center">
            <Select aria-label={`Mã chi phí dòng ${i + 1}`} value={r.costCodeId} onChange={e => setRows(rows.map((x, j) => j === i ? { ...x, costCodeId: e.target.value } : x))}>
              <option value="">Chọn mã chi phí…</option>{(codes.data ?? []).filter(c => c.isActive).map(c => <option key={c.id} value={c.id}>{c.costCode} – {c.costName}</option>)}</Select>
            <Input aria-label={`Diễn giải dòng ${i + 1}`} placeholder="Diễn giải" value={r.description} maxLength={500} onChange={e => setRows(rows.map((x, j) => j === i ? { ...x, description: e.target.value } : x))} />
            <Input aria-label={`Số tiền dòng ${i + 1}`} inputMode="decimal" className="text-right" value={r.amount} onChange={e => setRows(rows.map((x, j) => j === i ? { ...x, amount: e.target.value } : x))} />
            <IconButton label={`Xóa dòng ${i + 1}`} onClick={() => setRows(rows.filter((_, j) => j !== i))}><Trash2 className="h-4 w-4" /></IconButton>
          </div>))}
        <Button variant="ghost" size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setRows([...rows, { costCodeId: '', description: '', amount: '' }])}>Thêm dòng</Button>
      </div>
    </Modal>
  );
}

/** Budget versions: ORIGINAL, then REVISED copies of the current version. Only an approved version sets the project budget (single source). */
export function ProjectBudgetCard({ projectId }: { projectId: number }) {
  const list = useQuery({ queryKey: ['budgets', projectId], queryFn: () => budgetApi.list(projectId) });
  const [openId, setOpenId] = useState<number | null>(null);
  const detail = useQuery({ queryKey: ['budget', openId], queryFn: () => budgetApi.get(openId!), enabled: openId != null });
  const canManage = useCan(P.fin.budgetManage);
  const [dlg, setDlg] = useState<null | 'edit' | 'submit' | 'cancel'>(null);
  const act = useFinAction();
  const items = list.data ?? [];
  const current = items.find(b => b.isCurrent);
  const hasDraft = items.some(b => b.status === 'DRAFT' || b.status === 'PENDING_APPROVAL');
  useLayoutEffect(() => { if (openId == null && items.length) setOpenId((items.find(b => b.status === 'DRAFT') ?? current ?? items[0]).id); }, [items.length]); // eslint-disable-line react-hooks/exhaustive-deps
  const b = detail.data;
  return (
    <div className="grid gap-4 xl:grid-cols-3">
      <Card>
        <CardHeader title="Phiên bản ngân sách" actions={canManage && !hasDraft && <Button size="sm" icon={current ? <Copy className="h-4 w-4" /> : <Plus className="h-4 w-4" />}
          onClick={() => void act.run(() => budgetApi.create(projectId), current ? 'Đã tạo bản điều chỉnh.' : 'Đã tạo ngân sách gốc.').then(x => x && setOpenId(x.id))}>{current ? 'Điều chỉnh' : 'Lập ngân sách'}</Button>} />
        {act.err && <Alert tone="danger" className="mx-4 mb-2">{act.err}</Alert>}
        {list.isLoading ? <PageLoader /> : list.error ? <ErrorState error={list.error} onRetry={() => list.refetch()} /> : items.length === 0 ? <EmptyState title="Chưa có ngân sách" /> : (
          <ul className="divide-y divide-line">{items.map(x => (
            <li key={x.id}><button type="button" onClick={() => setOpenId(x.id)} aria-current={x.id === openId}
              className={`flex w-full items-center justify-between gap-2 px-4 py-2.5 text-left text-sm ${x.id === openId ? 'bg-primary-soft' : 'hover:bg-slate-50'}`}>
              <span><span className="font-medium">{x.budgetNo}</span> · v{x.versionNo} · {budgetType[x.budgetType]}{x.isCurrent && <Badge tone="success" className="ml-2">Hiện hành</Badge>}</span>
              <span className="text-right"><Money v={x.totalAmount} /><br /><LabelBadge map={budgetStatus} status={x.status} /></span>
            </button></li>))}</ul>)}
      </Card>
      <div className="space-y-4 xl:col-span-2">
        {openId == null ? null : detail.isLoading ? <PageLoader /> : !b ? <ErrorState error={detail.error} onRetry={() => detail.refetch()} /> : (
          <>
            <Card>
              <CardHeader title={`${b.budgetNo} · v${b.versionNo}`} actions={canManage && b.status === 'DRAFT' && <div className="flex gap-2">
                <Button size="sm" variant="secondary" icon={<Ban className="h-4 w-4" />} onClick={() => setDlg('cancel')}>Hủy</Button>
                <Button size="sm" variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setDlg('edit')}>Sửa dòng</Button>
                <Button size="sm" icon={<Send className="h-4 w-4" />} disabled={b.lines.length === 0} onClick={() => setDlg('submit')}>Trình duyệt</Button></div>} />
              {b.lines.length === 0 ? <EmptyState title="Chưa có dòng ngân sách" /> : (
                <div className="overflow-x-auto"><table className="w-full text-sm">
                  <caption className="sr-only">Dòng ngân sách</caption>
                  <thead className="bg-slate-50 text-left text-ink-muted"><tr><th scope="col" className="px-3 py-2">Mã chi phí</th><th scope="col" className="px-3 py-2">Diễn giải</th><th scope="col" className="px-3 py-2 text-right">Số tiền</th></tr></thead>
                  <tbody>{b.lines.map(l => <tr key={l.id} className="border-t border-line"><td className="px-3 py-2">{l.costCode} – {l.costName}</td><td className="px-3 py-2">{l.description ?? '—'}</td><td className="px-3 py-2 text-right"><Money v={l.amount} /></td></tr>)}</tbody>
                  <tfoot><tr className="border-t border-line font-semibold"><td colSpan={2} className="px-3 py-2 text-right">Tổng</td><td className="px-3 py-2 text-right"><Money v={b.totalAmount} /></td></tr></tfoot>
                </table></div>)}
            </Card>
            {b.workflowInstanceId && <ApprovalCard type="BUDGET" id={b.id} />}
            <BudgetEditor budget={b} open={dlg === 'edit'} onClose={() => setDlg(null)} />
            <ConfirmDialog open={dlg === 'submit'} title="Trình duyệt ngân sách" confirmLabel="Trình duyệt" onClose={() => setDlg(null)}
              message="Khi được duyệt, phiên bản này trở thành ngân sách hiện hành và thay thế phiên bản trước." onConfirm={() => budgetApi.submit(b.id).then(() => act.run(async () => null, 'Đã trình duyệt.'))} />
            <ConfirmDialog open={dlg === 'cancel'} title="Hủy bản nháp" tone="danger" confirmLabel="Hủy" onClose={() => setDlg(null)}
              message="Bản nháp được đánh dấu không dùng (không xóa)." onConfirm={() => budgetApi.cancel(b.id).then(() => act.run(async () => null, 'Đã hủy bản nháp.'))} />
          </>)}
      </div>
    </div>
  );
}

function ForecastDialog({ projectId, open, onClose, costCodeId }: { projectId: number; open: boolean; onClose: () => void; costCodeId: number | null }) {
  const codes = useCostCodes(open);
  const a = useFinAction(onClose);
  const [f, setF] = useState({ code: '', etc: '', note: '' });
  useLayoutEffect(() => { if (open) { setF({ code: costCodeId ? String(costCodeId) : '', etc: '', note: '' }); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const submit = () => {
    const v = parseNumber(f.etc);
    if (!f.code) return a.setErr('Chọn mã chi phí.');
    if (v == null || v < 0) return a.setErr('Chi phí còn lại phải là số không âm.');
    void a.run(() => budgetApi.addForecast(projectId, { costCodeId: Number(f.code), estimateToComplete: v, note: f.note.trim() || null }), 'Đã cập nhật dự báo.');
  };
  return (
    <Modal open={open} onClose={onClose} size="sm" title="Dự báo chi phí còn lại" description="EAC = chi phí thực hiện + chi phí dự kiến còn lại. Mỗi ngày một giá trị cho mỗi mã chi phí."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={submit}>Lưu</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="space-y-4">
        <Field label="Mã chi phí" required><Select value={f.code} onChange={e => setF({ ...f, code: e.target.value })}><option value="">Chọn…</option>
          {(codes.data ?? []).filter(c => c.isActive).map(c => <option key={c.id} value={c.id}>{c.costCode} – {c.costName}</option>)}</Select></Field>
        <Field label="Chi phí dự kiến còn lại (ETC)" required><Input inputMode="decimal" value={f.etc} onChange={e => setF({ ...f, etc: e.target.value })} /></Field>
        <Field label="Ghi chú"><Textarea value={f.note} onChange={e => setF({ ...f, note: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

/** Cost report by cost code (budget vs committed / incurred / settled, EAC and variance) – read from the project ledger, never typed in. */
export function ProjectCostReportCard({ projectId }: { projectId: number }) {
  const q = useQuery({ queryKey: ['cost-report', projectId], queryFn: () => budgetApi.report(projectId) });
  const canForecast = useCan(P.fin.budgetManage);
  const [forecast, setForecast] = useState<{ costCodeId: number | null } | null>(null);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const r = q.data;
  const pct = (v: number) => r.budget > 0 ? `${Math.round((v / r.budget) * 1000) / 10}%` : '—';
  return (
    <Card>
      <CardHeader title={`Báo cáo chi phí${r.budgetNo ? ` (ngân sách ${r.budgetNo})` : ''}`} actions={canForecast && <Button size="sm" variant="secondary" onClick={() => setForecast({ costCodeId: null })}>Cập nhật dự báo</Button>} />
      <CardBody>
        {!r.budgetId && <Alert tone="warning" className="mb-3">Dự án chưa có ngân sách được duyệt – chênh lệch được tính so với 0.</Alert>}
        <dl className="mb-4 grid gap-3 text-sm sm:grid-cols-3 lg:grid-cols-6">
          {[['Ngân sách', r.budget], ['Cam kết', r.committed], ['Thực hiện', r.incurred], ['Đã chi', r.settled], ['Dự báo hoàn thành (EAC)', r.estimateAtCompletion], ['Chênh lệch', r.variance]].map(([l, v]) => (
            <div key={l as string}><dt className="text-ink-muted">{l}</dt><dd className={`font-semibold tabular-nums ${l === 'Chênh lệch' && (v as number) < 0 ? 'text-danger' : ''}`}>{fmtMoney(v as number, r.currencyCode)}</dd>
              {l !== 'Ngân sách' && l !== 'Chênh lệch' && <dd className="text-xs text-ink-muted">{pct(v as number)} ngân sách</dd>}</div>))}
        </dl>
        <p className="mb-3 text-sm text-ink-muted">Doanh thu: cam kết {fmtMoney(r.revenueCommitted)} · nghiệm thu {fmtMoney(r.revenueIncurred)} · đã thu {fmtMoney(r.revenueSettled)}</p>
      </CardBody>
      <div className="overflow-x-auto"><table className="w-full text-sm">
        <caption className="sr-only">Chi phí theo mã chi phí</caption>
        <thead className="bg-slate-50 text-left text-ink-muted"><tr>
          {['Mã chi phí', 'Ngân sách', 'Cam kết', 'Thực hiện', 'Đã chi', 'Còn lại (ETC)', 'EAC', 'Chênh lệch'].map((h, i) => <th key={h} scope="col" className={`px-3 py-2 ${i ? 'text-right' : ''}`}>{h}</th>)}
        </tr></thead>
        <tbody>{r.lines.map(l => (
          <tr key={l.costCodeId ?? 'none'} className="border-t border-line">
            <td className="px-3 py-2">{l.costCodeId ? `${l.costCode} – ${l.costName}` : <span className="text-ink-muted">Chưa gán mã chi phí</span>}</td>
            <td className="px-3 py-2 text-right"><Money v={l.budget} /></td><td className="px-3 py-2 text-right"><Money v={l.committed} /></td>
            <td className="px-3 py-2 text-right"><Money v={l.incurred} /></td><td className="px-3 py-2 text-right"><Money v={l.settled} /></td>
            <td className="px-3 py-2 text-right">{l.estimateToComplete == null ? (canForecast && l.costCodeId ? <Button size="sm" variant="ghost" onClick={() => setForecast({ costCodeId: l.costCodeId })}>Dự báo</Button> : '—')
              : <span title={`Ngày ${fmtDate(l.forecastDate)}`}><Money v={l.estimateToComplete} /></span>}</td>
            <td className="px-3 py-2 text-right"><Money v={l.estimateAtCompletion} /></td>
            <td className={`px-3 py-2 text-right ${l.variance < 0 ? 'text-danger' : ''}`}><Money v={l.variance} /></td>
          </tr>))}</tbody>
      </table></div>
      <ForecastDialog projectId={projectId} open={!!forecast} costCodeId={forecast?.costCodeId ?? null} onClose={() => setForecast(null)} />
    </Card>
  );
}

/** Labour cost per fiscal period imported from HrOnline (payroll is not rebuilt here); each batch reference once. */
export function ProjectLaborCard({ projectId }: { projectId: number }) {
  const canImport = useCan(P.fin.costImport);
  const q = useQuery({ queryKey: ['labor', projectId], queryFn: () => budgetApi.labor(projectId) });
  const periods = useQuery({ queryKey: ['fin-periods'], queryFn: financeLookupApi.periods, enabled: canImport });
  const [open, setOpen] = useState(false);
  const [f, setF] = useState({ period: '', batch: '', count: '', amount: '' });
  const a = useFinAction(() => setOpen(false));
  const submit = () => {
    const count = parseNumber(f.count), amount = parseNumber(f.amount);
    if (!f.period || !f.batch.trim()) return a.setErr('Chọn kỳ và nhập mã lô HrOnline.');
    if (!count || count <= 0 || !amount || amount <= 0) return a.setErr('Số lao động và chi phí phải > 0.');
    void a.run(() => budgetApi.importLabor(projectId, { fiscalPeriodId: Number(f.period), hrOnlineBatchRef: f.batch.trim(), employeeCount: count, amount }), 'Đã nhập chi phí nhân công.');
  };
  const usable = (periods.data ?? []).filter(p => !p.isClosed && p.startDate <= today());
  return (
    <Card>
      <CardHeader title="Chi phí nhân công (HrOnline)" actions={canImport && <Button size="sm" variant="secondary" icon={<Upload className="h-4 w-4" />}
        onClick={() => { setF({ period: '', batch: '', count: '', amount: '' }); a.setErr(undefined); setOpen(true); }}>Nhập từ HrOnline</Button>} />
      {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : (q.data ?? []).length === 0
        ? <EmptyState title="Chưa nhập chi phí nhân công" description="Bảng lương do HrOnline quản lý; tại đây chỉ ghi nhận tổng chi phí nhân công theo kỳ vào chi phí dự án." /> : (
          <ul className="divide-y divide-line">{q.data!.map(x => (
            <li key={x.id} className="flex flex-wrap items-center justify-between gap-2 px-4 py-2 text-sm">
              <span><span className="font-medium">Kỳ {x.periodCode}</span> · lô {x.hrOnlineBatchRef} · {x.employeeCount} người</span>
              <span className="text-right"><Money v={x.amount} /><br /><span className="text-xs text-ink-muted">{fmtDateTime(x.importedAt)} · {x.importedByName}</span></span>
            </li>))}</ul>)}
      <Modal open={open} onClose={() => setOpen(false)} size="sm" title="Nhập chi phí nhân công" description="Theo bảng tổng hợp đã chốt trên HrOnline. Mỗi mã lô chỉ nhập một lần cho mỗi kỳ."
        footer={<><Button variant="secondary" onClick={() => setOpen(false)}>Hủy</Button><Button loading={a.busy} onClick={submit}>Ghi nhận</Button></>}>
        {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
        <div className="space-y-4">
          <Field label="Kỳ kế toán" required hint={usable.length === 0 ? 'Chưa có kỳ đang mở – liên hệ quản trị để khai báo kỳ.' : undefined}>
            <Select value={f.period} onChange={e => setF({ ...f, period: e.target.value })}><option value="">Chọn kỳ…</option>{usable.map(p => <option key={p.id} value={p.id}>{p.periodCode} ({fmtDate(p.startDate)} – {fmtDate(p.endDate)})</option>)}</Select></Field>
          <Field label="Mã lô HrOnline" required><Input value={f.batch} maxLength={100} onChange={e => setF({ ...f, batch: e.target.value })} /></Field>
          <Field label="Số lao động" required><Input inputMode="numeric" value={f.count} onChange={e => setF({ ...f, count: e.target.value })} /></Field>
          <Field label="Tổng chi phí nhân công" required><Input inputMode="decimal" value={f.amount} onChange={e => setF({ ...f, amount: e.target.value })} /></Field>
        </div>
      </Modal>
    </Card>
  );
}

export function ProjectFinanceTab({ projectId }: { projectId: number }) {
  const canBudget = useCan(P.fin.budgetView);
  const canReport = useCan(P.fin.reportView);
  const canLedger = useCan(P.fin.ledgerView);
  return (
    <div className="space-y-4">
      {canReport && <ProjectCostReportCard projectId={projectId} />}
      {canLedger && <ProjectWbsCostCard projectId={projectId} />}
      {canLedger && <ProjectCostAllocationCard projectId={projectId} />}
      {canBudget && <ProjectBudgetCard projectId={projectId} />}
      {canReport && <ProjectLaborCard projectId={projectId} />}
    </div>
  );
}
