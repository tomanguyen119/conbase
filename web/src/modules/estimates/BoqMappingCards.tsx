import { useMemo, useState } from 'react';
import { Navigate, useParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Link2, Plus, Send, Trash2, XCircle } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, IconButton, Input, Modal, PageLoader, Select, Skeleton, toast } from '../../design-system';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { useCan } from '../../hooks/usePermission';
import { boqMappingApi } from '../../services/commercialApi';
import { constructionApi } from '../../services/operationsApi';
import { HttpError } from '../../services/http';
import type { BoqMappingDetail, BoqMappingLineInput, BoqMappingOverview, ChangeOrderRow } from '../../types/commercial';
import { P } from '../../types/permissions';
import type { Tone } from '../../design-system/Badge';
import { fmtDate, fmtDateTime, fmtMoney, fmtNumber, parseNumber } from '../../utils/format';
import { ApprovalCard } from '../purchasing/shared';

export const mappingStatus: Record<string, { label: string; tone: Tone }> = {
  DRAFT: { label: 'Nháp', tone: 'neutral' }, PENDING_APPROVAL: { label: 'Chờ duyệt', tone: 'info' }, APPROVED: { label: 'Đang áp dụng', tone: 'success' },
  SUPERSEDED: { label: 'Đã thay thế', tone: 'neutral' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const mappingMethod: Record<string, string> = { RATIO: 'Tỷ lệ (%)', VALUE: 'Giá trị', QUANTITY: 'Khối lượng' };
export const changeOrderKind: Record<string, string> = {
  VARIATION_REVENUE: 'Phát sinh hợp đồng doanh thu', VARIATION_COST: 'Phát sinh hợp đồng chi phí', BOQ_COMMERCIAL: 'Phiên bản BOQ thương mại',
  BOQ_CONSTRUCTION: 'Phiên bản BOQ thi công', ESTIMATE: 'Dự toán', BUDGET: 'Phiên bản ngân sách', MAPPING: 'Phiên bản liên kết BOQ',
};

const round = (v: number, d: number) => { const f = 10 ** d; return Math.round((v + Number.EPSILON * Math.sign(v)) * f) / f; };
/** Same rule as the server (BoqMappingCalc.Allocate): RATIO = amount × rate %, VALUE = value, QUANTITY = quantity × unit price; rounded to the currency. */
export function allocate(method: string, rate: number | null, value: number | null, quantity: number | null, amount: number, unitPrice: number, decimals: number) {
  if (method === 'RATIO') return round(amount * (rate ?? 0) / 100, decimals);
  if (method === 'QUANTITY') return round((quantity ?? 0) * unitPrice, decimals);
  return round(value ?? 0, decimals);
}

interface EditLine { key: number; commercial: string; target: 'K' | 'W'; construction: string; wbs: string; method: string; number: string; note: string }
let seq = 0;
const toEdit = (d: BoqMappingDetail): EditLine[] => d.lines.map(l => ({
  key: ++seq, commercial: String(l.commercialBoqItemId), target: l.constructionBoqItemId ? 'K' : 'W', construction: l.constructionBoqItemId?.toString() ?? '',
  wbs: l.wbsItemId?.toString() ?? '', method: l.method, number: String(l.method === 'RATIO' ? l.rate : l.method === 'VALUE' ? l.value : l.quantity), note: l.note ?? '',
}));

/** Draft editor: each line links one commercial line to one construction line or one WBS item, by ratio, value or quantity. */
function MappingEditor({ overview, draft, open, onClose }: { overview: BoqMappingOverview; draft: BoqMappingDetail; open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const wbs = useQuery({ queryKey: ['wbs-progress', overview.projectId], queryFn: () => constructionApi.progress(overview.projectId), enabled: open, staleTime: 60_000 });
  const [lines, setLines] = useState<EditLine[]>([]);
  const [meta, setMeta] = useState({ effectiveDate: '', reason: '' });
  const [errs, setErrs] = useState<{ _?: string; lines?: string[] }>({});
  const [busy, setBusy] = useState(false);
  const [lastOpen, setLastOpen] = useState(false);
  if (open !== lastOpen) {
    setLastOpen(open);
    if (open) { setLines(toEdit(draft)); setMeta({ effectiveDate: draft.head.effectiveDate ?? '', reason: draft.head.reason ?? '' }); setErrs({}); }
  }
  const commercial = overview.commercialItems.filter(c => c.boqStatus !== 'SUPERSEDED');
  const construction = overview.constructionItems.filter(c => c.boqStatus !== 'SUPERSEDED');
  const byId = useMemo(() => new Map(overview.commercialItems.map(c => [c.id, c])), [overview]);
  const dec = overview.decimals;
  const input = (l: EditLine): BoqMappingLineInput => {
    const n = parseNumber(l.number);
    return {
      commercialBoqItemId: Number(l.commercial), constructionBoqItemId: l.target === 'K' && l.construction ? Number(l.construction) : null,
      wbsItemId: l.target === 'W' && l.wbs ? Number(l.wbs) : null, method: l.method, rate: l.method === 'RATIO' ? n : null, value: l.method === 'VALUE' ? n : null,
      quantity: l.method === 'QUANTITY' ? n : null, note: l.note.trim() || null,
    };
  };
  const allocated = (l: EditLine) => {
    const c = byId.get(Number(l.commercial)); const i = input(l);
    return c ? allocate(i.method, i.rate, i.value, i.quantity, c.amount, c.unitPrice, dec) : 0;
  };
  const totals = new Map<number, number>();
  for (const l of lines) if (l.commercial) totals.set(Number(l.commercial), (totals.get(Number(l.commercial)) ?? 0) + allocated(l));
  const over = [...totals].filter(([id, t]) => t > (byId.get(id)?.amount ?? 0));
  const set = (key: number, patch: Partial<EditLine>) => setLines(ls => ls.map(l => (l.key === key ? { ...l, ...patch } : l)));
  const save = async () => {
    setBusy(true); setErrs({});
    try {
      await boqMappingApi.update(draft.head.id, { effectiveDate: meta.effectiveDate || null, reason: meta.reason.trim() || null, lines: lines.filter(l => l.commercial).map(input), rowVersion: draft.head.rowVersion });
      qc.invalidateQueries({ queryKey: ['boq-mapping'] }); toast.success('Đã lưu phiên bản liên kết.'); onClose();
    } catch (e) {
      if (e instanceof HttpError) setErrs({ _: e.message, lines: e.error.details?.lines ?? e.error.details?.Lines });
      else toast.error(e);
    } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="xl" title={`Liên kết BOQ – phiên bản ${draft.head.versionNo} (nháp)`}
      description="Một dòng BOQ thương mại có thể chia cho nhiều công việc thi công, nhiều dòng có thể gộp vào một công việc. Tổng liên kết của một dòng không vượt giá trị dòng. Giá trị hợp đồng không bị thay đổi."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu nháp</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}{errs.lines && errs.lines.length > 1 && <ul className="mt-1 list-disc pl-5">{errs.lines.slice(1, 10).map(m => <li key={m}>{m}</li>)}</ul>}</Alert>}
      {over.length > 0 && <Alert tone="warning" className="mb-3">Vượt giá trị dòng thương mại: {over.map(([id, t]) => `${byId.get(id)?.itemNo} (${fmtNumber(t)} / ${fmtNumber(byId.get(id)?.amount ?? 0)})`).join('; ')}.</Alert>}
      <div className="mb-3 grid gap-3 sm:grid-cols-3">
        <Field label="Ngày hiệu lực"><Input type="date" value={meta.effectiveDate} onChange={e => setMeta({ ...meta, effectiveDate: e.target.value })} /></Field>
        <Field label="Lý do điều chỉnh" className="sm:col-span-2"><Input value={meta.reason} maxLength={1000} onChange={e => setMeta({ ...meta, reason: e.target.value })} /></Field>
      </div>
      {commercial.length === 0 ? <EmptyState title="Chưa có BOQ thương mại đã duyệt" description="Duyệt BOQ hợp đồng (hoặc BOQ của hợp đồng doanh thu) trước khi liên kết." /> : (
        <div className="overflow-x-auto"><table className="w-full min-w-[980px] text-left text-sm">
          <caption className="sr-only">Dòng liên kết</caption>
          <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
            <th className="px-2 py-2">Dòng BOQ thương mại</th><th className="px-2 py-2">Đích</th><th className="px-2 py-2">Dòng BOQ thi công / WBS</th>
            <th className="px-2 py-2">Cách</th><th className="px-2 py-2 text-right">Số</th><th className="px-2 py-2 text-right">Phân bổ</th><th className="px-2 py-2">Ghi chú</th><th className="px-2 py-2"><span className="sr-only">Xóa</span></th></tr></thead>
          <tbody className="divide-y divide-line">{lines.map((l, i) => (
            <tr key={l.key}>
              <td className="px-2 py-1.5"><Select aria-label={`Dòng thương mại ${i + 1}`} value={l.commercial} onChange={e => set(l.key, { commercial: e.target.value })}>
                <option value="">—</option>{commercial.map(c => <option key={c.id} value={c.id}>{c.boqNo} · {c.itemNo} – {c.description}</option>)}
                {l.commercial && !commercial.some(c => String(c.id) === l.commercial) && <option value={l.commercial}>{byId.get(Number(l.commercial))?.itemNo ?? l.commercial} (phiên bản cũ)</option>}</Select></td>
              <td className="px-2 py-1.5"><Select aria-label={`Loại đích ${i + 1}`} value={l.target} onChange={e => set(l.key, { target: e.target.value as 'K' | 'W' })}>
                <option value="K">BOQ thi công</option><option value="W">Hạng mục WBS</option></Select></td>
              <td className="px-2 py-1.5">{l.target === 'K'
                ? <Select aria-label={`Dòng thi công ${i + 1}`} value={l.construction} onChange={e => set(l.key, { construction: e.target.value })}><option value="">—</option>
                  {construction.map(c => <option key={c.id} value={c.id}>{c.boqNo} · {c.itemNo} – {c.description}{c.wbsCode ? ` [${c.wbsCode}]` : ' [chưa có WBS]'}</option>)}</Select>
                : <Select aria-label={`Hạng mục WBS ${i + 1}`} value={l.wbs} onChange={e => set(l.key, { wbs: e.target.value })}><option value="">—</option>
                  {wbs.data?.items.filter(w => w.status === 'ACTIVE').map(w => <option key={w.id} value={w.id}>{w.wbsCode} – {w.wbsName}</option>)}</Select>}</td>
              <td className="px-2 py-1.5"><Select aria-label={`Cách liên kết ${i + 1}`} value={l.method} onChange={e => set(l.key, { method: e.target.value })}>
                {Object.entries(mappingMethod).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></td>
              <td className="px-2 py-1.5"><Input aria-label={`${mappingMethod[l.method]} dòng ${i + 1}`} inputMode="decimal" className="w-32 text-right" value={l.number} onChange={e => set(l.key, { number: e.target.value })} /></td>
              <td className="px-2 py-1.5 text-right tabular-nums">{fmtNumber(allocated(l))}</td>
              <td className="px-2 py-1.5"><Input aria-label={`Ghi chú dòng ${i + 1}`} value={l.note} maxLength={500} onChange={e => set(l.key, { note: e.target.value })} /></td>
              <td className="px-2 py-1.5"><IconButton label={`Xóa dòng ${i + 1}`} onClick={() => setLines(ls => ls.filter(x => x.key !== l.key))}><Trash2 className="h-4 w-4" /></IconButton></td>
            </tr>))}</tbody>
        </table></div>)}
      <div className="mt-3 flex flex-wrap items-center justify-between gap-2">
        <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} disabled={commercial.length === 0}
          onClick={() => setLines(ls => [...ls, { key: ++seq, commercial: '', target: construction.length ? 'K' : 'W', construction: '', wbs: '', method: 'RATIO', number: '100', note: '' }])}>Thêm dòng</Button>
        <p className="text-sm">Tổng phân bổ: <b className="tabular-nums">{fmtMoney([...totals.values()].reduce((a, b) => a + b, 0), overview.currencyCode)}</b></p>
      </div>
    </Modal>
  );
}

function LinesTable({ d, currency }: { d: BoqMappingDetail; currency: string }) {
  if (d.lines.length === 0) return <EmptyState title="Phiên bản chưa có dòng liên kết" />;
  return (
    <div className="overflow-x-auto"><table className="w-full min-w-[760px] text-left text-sm">
      <caption className="sr-only">Dòng liên kết phiên bản {d.head.versionNo}</caption>
      <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-3 py-2">Thương mại</th><th className="px-3 py-2">Thi công</th><th className="px-3 py-2">WBS</th>
        <th className="px-3 py-2">Cách</th><th className="px-3 py-2 text-right">Phân bổ</th></tr></thead>
      <tbody className="divide-y divide-line">{d.lines.map(l => (
        <tr key={l.id}><td className="px-3 py-2"><span className="font-mono text-xs">{l.commercialItemNo}</span> {l.commercialDescription}</td>
          <td className="px-3 py-2">{l.constructionItemNo ? <><span className="font-mono text-xs">{l.constructionItemNo}</span> {l.constructionDescription}</> : <span className="text-ink-muted">—</span>}</td>
          <td className="px-3 py-2" title={l.wbsName ?? undefined}>{l.wbsCode ?? <Badge tone="warning">Chưa có WBS</Badge>}</td>
          <td className="px-3 py-2">{mappingMethod[l.method]}{l.method === 'RATIO' && ` ${fmtNumber(l.rate ?? 0)}%`}{l.method === 'QUANTITY' && ` ${fmtNumber(l.quantity ?? 0)}`}</td>
          <td className="px-3 py-2 text-right tabular-nums">{fmtMoney(l.allocated, currency)}</td></tr>))}</tbody>
      <tfoot><tr className="border-t-2 border-line font-semibold"><td colSpan={4} className="px-3 py-2 text-right">Tổng</td><td className="px-3 py-2 text-right tabular-nums">{fmtMoney(d.allocated, currency)}</td></tr></tfoot>
    </table></div>
  );
}

/** Commercial ↔ construction BOQ mapping of a project (BOQ tab): alerts, version in force, the open draft / pending version and the history. */
export function BoqMappingCard({ projectId, editable }: { projectId: number; editable: boolean }) {
  const qc = useQueryClient();
  const canManage = useCan(P.est.boqManage) && editable;
  const q = useQuery({ queryKey: ['boq-mapping', projectId], queryFn: () => boqMappingApi.overview(projectId) });
  const cur = q.data?.current, open = q.data?.open;
  const curDetail = useQuery({ queryKey: ['boq-mapping', 'detail', cur?.id], queryFn: () => boqMappingApi.get(cur!.id), enabled: !!cur });
  const openDetail = useQuery({ queryKey: ['boq-mapping', 'detail', open?.id, open?.rowVersion], queryFn: () => boqMappingApi.get(open!.id), enabled: !!open });
  const [edit, setEdit] = useState(false);
  const [confirm, setConfirm] = useState<null | 'submit' | 'cancel'>(null);
  const create = async (copy: boolean) => {
    try { await boqMappingApi.create(projectId, copy); qc.invalidateQueries({ queryKey: ['boq-mapping'] }); toast.success('Đã lập phiên bản liên kết nháp.'); setEdit(true); }
    catch (e) { toast.error(e); }
  };
  if (q.isLoading) return <Card><div className="space-y-2 p-4"><Skeleton className="h-4 w-2/3" /><Skeleton className="h-4 w-1/2" /></div></Card>;
  if (q.error || !q.data) return <Card><ErrorState error={q.error} onRetry={() => q.refetch()} /></Card>;
  const d = q.data;
  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title={<span className="flex items-center gap-2"><Link2 className="h-4 w-4" aria-hidden />Liên kết BOQ thương mại – thi công</span>}
          subtitle="Doanh thu theo BOQ thương mại được phân về công việc / WBS thi công để tính lợi nhuận theo công việc. Mỗi phiên bản được phê duyệt; giá trị hợp đồng không đổi."
          actions={canManage && !open && <div className="flex flex-wrap gap-2">
            {cur && <Button size="sm" variant="secondary" onClick={() => create(true)}>Phiên bản mới (chép bản hiện hành)</Button>}
            <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => create(false)}>{cur ? 'Phiên bản trống' : 'Lập liên kết'}</Button></div>} />
        <CardBody className="space-y-3">
          {d.alerts.map(a => <Alert key={a.code + a.message} tone={a.severity === 'warning' ? 'warning' : 'info'}>{a.message}{a.wbsCodes.length > 0 && <> WBS: <b>{a.wbsCodes.join(', ')}</b>.</>}</Alert>)}
          <dl className="grid gap-3 text-sm sm:grid-cols-4">
            <div><dt className="text-ink-muted">Phiên bản áp dụng</dt><dd className="font-medium">{cur ? `v${cur.versionNo} · duyệt ${fmtDateTime(cur.approvedAt)}` : '—'}</dd></div>
            <div><dt className="text-ink-muted">Dòng thương mại</dt><dd className="font-medium tabular-nums">{d.commercialItems.filter(c => c.boqStatus !== 'SUPERSEDED').length}</dd></div>
            <div><dt className="text-ink-muted">Đã phân bổ</dt><dd className="font-medium tabular-nums">{fmtMoney(d.commercialItems.reduce((s, c) => s + c.allocated, 0), d.currencyCode)}</dd></div>
            <div><dt className="text-ink-muted">Chưa phân bổ</dt><dd className="font-medium tabular-nums">{fmtMoney(d.commercialItems.filter(c => c.boqStatus !== 'SUPERSEDED').reduce((s, c) => s + c.unallocated, 0), d.currencyCode)}</dd></div>
          </dl>
        </CardBody>
        {cur && (curDetail.data ? <LinesTable d={curDetail.data} currency={d.currencyCode} /> : <CardBody><PageLoader /></CardBody>)}
      </Card>

      {open && <Card>
        <CardHeader title={<span className="flex items-center gap-2">Phiên bản {open.versionNo} <Badge tone={mappingStatus[open.status]?.tone}>{mappingStatus[open.status]?.label}</Badge></span>}
          subtitle={open.reason ?? undefined}
          actions={canManage && open.status === 'DRAFT' && <div className="flex flex-wrap gap-2">
            <Button size="sm" variant="secondary" onClick={() => setEdit(true)} disabled={!openDetail.data}>Sửa dòng</Button>
            <Button size="sm" variant="ghost" icon={<XCircle className="h-4 w-4" />} onClick={() => setConfirm('cancel')}>Hủy</Button>
            <Button size="sm" icon={<Send className="h-4 w-4" />} onClick={() => setConfirm('submit')} disabled={open.lines === 0}>Trình duyệt</Button></div>} />
        {openDetail.data ? <LinesTable d={openDetail.data} currency={d.currencyCode} /> : <CardBody><PageLoader /></CardBody>}
      </Card>}
      {open?.workflowInstanceId && <ApprovalCard type="BOQ_MAPPING" id={open.id} title={`Phê duyệt liên kết phiên bản ${open.versionNo}`} />}

      {d.versions.length > 0 && <Card>
        <CardHeader title="Lịch sử phiên bản liên kết" />
        <ul className="divide-y divide-line text-sm">{d.versions.map(v => (
          <li key={v.id} className="flex flex-wrap items-center gap-3 px-4 py-2">
            <span className="font-medium">v{v.versionNo}</span><Badge tone={mappingStatus[v.status]?.tone}>{mappingStatus[v.status]?.label ?? v.status}</Badge>
            <span className="text-ink-muted">{v.lines} dòng · {v.createdByName} · {fmtDateTime(v.createdAt)}{v.effectiveDate && ` · hiệu lực ${fmtDate(v.effectiveDate)}`}</span>
            {v.reason && <span className="min-w-0 flex-1 truncate">{v.reason}</span>}
          </li>))}</ul>
      </Card>}

      {open && openDetail.data && <MappingEditor overview={d} draft={openDetail.data} open={edit} onClose={() => setEdit(false)} />}
      {confirm && open && <ConfirmDialog open onClose={() => setConfirm(null)}
        title={confirm === 'submit' ? 'Trình duyệt liên kết' : 'Hủy phiên bản nháp'}
        message={confirm === 'submit' ? 'Trình Ban lãnh đạo phê duyệt. Khi được duyệt, phiên bản này thay thế phiên bản đang áp dụng.' : 'Hủy phiên bản nháp này? Phiên bản đang áp dụng giữ nguyên.'}
        confirmLabel={confirm === 'submit' ? 'Trình duyệt' : 'Hủy phiên bản'} tone={confirm === 'cancel' ? 'danger' : 'primary'}
        onConfirm={async () => {
          await (confirm === 'submit' ? boqMappingApi.submit(open.id) : boqMappingApi.cancel(open.id));
          qc.invalidateQueries({ queryKey: ['boq-mapping'] }); toast.success(confirm === 'submit' ? 'Đã trình duyệt.' : 'Đã hủy phiên bản nháp.');
        }} />}
    </div>
  );
}

/** Change orders of a project in one list: variations, BOQ versions, estimates, budget versions and mapping versions (newest first). */
export function ChangeOrdersCard({ projectId }: { projectId: number }) {
  const q = useQuery({ queryKey: ['change-orders', projectId], queryFn: () => boqMappingApi.changeOrders(projectId) });
  const [kind, setKind] = useState('');
  const rows = (q.data ?? []).filter((r: ChangeOrderRow) => !kind || r.kind === kind);
  return (
    <Card>
      <CardHeader title="Thay đổi (Change Order)" subtitle="Phát sinh hợp đồng, phiên bản BOQ, dự toán, ngân sách và liên kết – mỗi thay đổi theo phiên bản và phê duyệt riêng."
        actions={<Field label="Loại"><Select value={kind} onChange={e => setKind(e.target.value)}><option value="">Tất cả</option>
          {Object.entries(changeOrderKind).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>} />
      {q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : q.isLoading ? <CardBody><PageLoader /></CardBody>
        : rows.length === 0 ? <EmptyState title="Chưa có thay đổi" /> : (
          <div className="overflow-x-auto"><table className="w-full min-w-[720px] text-left text-sm">
            <caption className="sr-only">Thay đổi của dự án</caption>
            <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-3 py-2">Ngày</th><th className="px-3 py-2">Loại</th><th className="px-3 py-2">Số</th>
              <th className="px-3 py-2">Nội dung</th><th className="px-3 py-2">Trạng thái</th><th className="px-3 py-2 text-right">Giá trị</th></tr></thead>
            <tbody className="divide-y divide-line">{rows.map(r => (
              <tr key={`${r.kind}-${r.id}`}><td className="whitespace-nowrap px-3 py-2">{fmtDate(r.date)}</td><td className="px-3 py-2">{changeOrderKind[r.kind] ?? r.kind}</td>
                <td className="px-3 py-2 font-medium">{r.documentNo}{r.reference && <span className="ml-1 text-xs text-ink-muted">{r.reference}</span>}</td>
                <td className="px-3 py-2">{r.title}</td><td className="px-3 py-2"><Badge tone="neutral">{r.status}</Badge></td>
                <td className="px-3 py-2 text-right tabular-nums">{r.amount == null ? '' : fmtNumber(r.amount)}</td></tr>))}</tbody>
          </table></div>)}
    </Card>
  );
}

/** Route of a BOQ_MAPPING workflow document (/boq-mappings/:id): opens the BOQ tab of its project. */
export function BoqMappingRedirect() {
  const id = Number(useParams().id);
  const q = useQuery({ queryKey: ['boq-mapping', 'detail', id], queryFn: () => boqMappingApi.get(id) });
  if (q.error) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  if (!q.data) return <PageLoader />;
  return <Navigate replace to={`/projects/${q.data.head.projectId}?tab=boq`} />;
}
