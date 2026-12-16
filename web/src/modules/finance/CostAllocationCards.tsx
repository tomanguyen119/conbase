import { useLayoutEffect, useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Plus, Shuffle, Split, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, IconButton, Input, Modal, PageLoader, Select, Textarea } from '../../design-system';
import { LabelBadge } from '../../components/StatusBadge';
import { useCan } from '../../hooks/usePermission';
import { Money } from './shared';
import { useFinAction } from './hooks';
import { costAllocationApi, financeLookupApi } from '../../services/financeApi';
import { constructionApi } from '../../services/operationsApi';
import type { AllocationMethod, CostSourceDetail, CostSourceDto, CostSpreadBasis, CostSpreadResult, MissingWbsRule } from '../../types/finance';
import { P } from '../../types/permissions';
import { fmtDateTime, fmtMoney, parseNumber } from '../../utils/format';
import { allocationBasis, allocationMethod, allocationStatus, ledgerSource, missingWbsRule } from '../../utils/labels';

export interface AllocationRow { wbsItemId: string; costCodeId: string; basis: string; note: string }

/** The amount a VALUE split must add up to – the same rule as the server: incurred, else committed, else the amount of a document not yet posted. */
export function sourceAmount(s: CostSourceDto): number {
  if (s.incurred !== 0) return s.incurred;
  if (s.committed !== 0) return s.committed;
  return s.posted ? 0 : s.documentAmount;
}

/** Preview of the shares, as the server computes them: each share rounded, the last line takes the remainder (shares always add up to the amount). */
export function allocationPreview(amount: number, bases: number[], decimals = 0): number[] {
  const total = bases.reduce((s, b) => s + b, 0);
  if (total <= 0 || bases.length === 0) return bases.map(() => 0);
  const f = 10 ** decimals;
  const shares = bases.map(b => Math.round((amount * b / total) * f) / f);
  const others = shares.slice(0, -1).reduce((s, v) => s + v, 0);
  shares[shares.length - 1] = Math.round((amount - others) * f) / f;
  return shares;
}

/** Client-side check before saving (the server checks again): lines, targets, duplicates, positive bases, 100 % for RATIO, the amount for VALUE. */
export function validateAllocation(method: AllocationMethod, rows: AllocationRow[], amount: number): string | null {
  if (rows.length === 0) return 'Thêm ít nhất một dòng phân bổ.';
  for (let i = 0; i < rows.length; i++) {
    const r = rows[i];
    if (!r.wbsItemId && !r.costCodeId) return `Dòng ${i + 1}: chọn hạng mục WBS hoặc mã chi phí.`;
    const v = parseNumber(r.basis);
    if (v == null || v <= 0) return `Dòng ${i + 1}: giá trị phải lớn hơn 0.`;
  }
  const keys = rows.map(r => `${r.wbsItemId}|${r.costCodeId}`);
  if (new Set(keys).size !== keys.length) return 'Một hạng mục WBS / mã chi phí xuất hiện hai lần – gộp lại thành một dòng.';
  const total = rows.reduce((s, r) => s + (parseNumber(r.basis) ?? 0), 0);
  if (method === 'RATIO' && Math.abs(total - 100) > 1e-9) return `Tổng tỷ lệ phải bằng 100% (đang là ${total}%).`;
  if (method === 'VALUE') {
    if (amount <= 0) return 'Chứng từ chưa có giá trị – phân bổ theo tỷ lệ, khối lượng hoặc hệ số.';
    if (Math.abs(total - amount) > 1e-6) return `Tổng giá trị phân bổ (${fmtMoney(total)}) phải bằng giá trị chứng từ (${fmtMoney(amount)}).`;
  }
  return null;
}

const basisLabel: Record<AllocationMethod, string> = { VALUE: 'Giá trị', RATIO: 'Tỷ lệ %', QUANTITY: 'Khối lượng', TIME: 'Thời gian', FACTOR: 'Hệ số' };
const sourceTitle = (s: CostSourceDto) => `${ledgerSource[s.sourceType] ?? s.sourceType} ${s.sourceNo ?? `#${s.sourceId}`}`;

function AllocationDialog({ projectId, source, onClose }: { projectId: number; source: CostSourceDto | null; onClose: () => void }) {
  const open = source != null;
  const canManage = useCan(P.fin.budgetManage);
  const detail = useQuery({ queryKey: ['cost-source', projectId, source?.sourceType, source?.sourceId],
    queryFn: () => costAllocationApi.source(projectId, source!.sourceType, source!.sourceId), enabled: open });
  const wbs = useQuery({ queryKey: ['wbs-progress', projectId], queryFn: () => constructionApi.progress(projectId), enabled: open && canManage, staleTime: 60_000 });
  const codes = useQuery({ queryKey: ['fin-cost-codes'], queryFn: financeLookupApi.costCodes, enabled: open && canManage, staleTime: 300_000 });
  const a = useFinAction();
  const [method, setMethod] = useState<AllocationMethod>('RATIO');
  const [rows, setRows] = useState<AllocationRow[]>([]);
  const [reason, setReason] = useState('');
  // V069: '' = the whole document; else the id of one posted line whose own split overrides the document split
  const [lineId, setLineId] = useState('');
  const d: CostSourceDetail | undefined = detail.data;
  const target = lineId ? Number(lineId) : null;
  const line = target == null ? undefined : d?.lines?.find(l => l.sourceLineId === target);
  const active = d?.versions.find(v => v.status === 'ACTIVE' && (v.sourceLineId ?? null) === target);
  const canSplitLines = !!d && d.source.sourceType !== 'CONTRACT' && (d.lines?.length ?? 0) > 1;
  useLayoutEffect(() => { setLineId(''); }, [source?.sourceType, source?.sourceId]);
  useLayoutEffect(() => {
    if (!open || !d) return;
    a.setErr(undefined);
    setReason('');
    setMethod(active?.method ?? 'RATIO');
    setRows(active ? active.lines.map(l => ({ wbsItemId: l.wbsItemId ? String(l.wbsItemId) : '', costCodeId: l.costCodeId ? String(l.costCodeId) : '', basis: String(l.basisValue), note: l.note ?? '' }))
      : [{ wbsItemId: '', costCodeId: '', basis: '', note: '' }]);
  }, [open, d?.versions.length, active?.id, lineId]); // eslint-disable-line react-hooks/exhaustive-deps
  const amount = !d ? 0 : line ? (line.incurred !== 0 ? line.incurred : line.committed) : sourceAmount(d.source);
  const shares = useMemo(() => allocationPreview(amount, rows.map(r => parseNumber(r.basis) ?? 0)), [amount, rows]);
  const wbsItems = (wbs.data?.items ?? []).filter(i => i.status === 'ACTIVE' && i.isCostBearing !== false);
  const upd = (i: number, p: Partial<AllocationRow>) => setRows(rows.map((x, j) => (j === i ? { ...x, ...p } : x)));

  const save = () => {
    if (!d) return;
    const err = validateAllocation(method, rows, amount);
    if (err) return a.setErr(err);
    if (active && !reason.trim()) return a.setErr('Nhập lý do thay đổi phân bổ.');
    void a.run(() => costAllocationApi.save(projectId, {
      sourceType: d.source.sourceType, sourceId: d.source.sourceId, sourceLineId: target, method, reason: reason.trim() || null, expectedVersionNo: active?.versionNo ?? null,
      lines: rows.map(r => ({ wbsItemId: r.wbsItemId ? Number(r.wbsItemId) : null, costCodeId: r.costCodeId ? Number(r.costCodeId) : null, basisValue: parseNumber(r.basis) ?? 0, note: r.note.trim() || null })),
    }), active ? 'Đã lưu phiên bản phân bổ mới.' : 'Đã phân bổ chi phí.');
  };
  const cancel = () => {
    if (!d || !active) return;
    if (!reason.trim()) return a.setErr('Nhập lý do hủy phân bổ.');
    void a.run(() => costAllocationApi.cancel(projectId, { sourceType: d.source.sourceType, sourceId: d.source.sourceId, sourceLineId: target, reason: reason.trim(), expectedVersionNo: active.versionNo }),
      'Đã hủy phân bổ.');
  };

  return (
    <Modal open={open} onClose={onClose} size="xl" title={source ? `Phân bổ ${sourceTitle(source)}` : ''}
      description="Chia chi phí của chứng từ cho hạng mục WBS và / hoặc mã chi phí. Sổ chi phí không bị sửa: mỗi lần lưu là một phiên bản mới, phiên bản cũ được giữ lại."
      footer={<>
        {canManage && active && <Button variant="danger" className="mr-auto" loading={a.busy} onClick={cancel}>Hủy phân bổ</Button>}
        <Button variant="secondary" onClick={onClose}>Đóng</Button>
        {canManage && <Button loading={a.busy} onClick={save}>{active ? 'Lưu phiên bản mới' : 'Lưu phân bổ'}</Button>}</>}>
      {detail.isLoading ? <PageLoader /> : !d ? <ErrorState error={detail.error} onRetry={() => detail.refetch()} /> : (
        <div className="space-y-4">
          {a.err && <Alert tone="danger">{a.err}</Alert>}
          <dl className="grid gap-3 text-sm sm:grid-cols-4">
            <div><dt className="text-ink-muted">Cam kết</dt><dd className="font-semibold"><Money v={d.source.committed} /></dd></div>
            <div><dt className="text-ink-muted">Thực hiện</dt><dd className="font-semibold"><Money v={d.source.incurred} /></dd></div>
            <div><dt className="text-ink-muted">Giá trị phân bổ</dt><dd className="font-semibold"><Money v={amount} /></dd></div>
            <div><dt className="text-ink-muted">Hiện tại</dt><dd><LabelBadge map={allocationBasis} status={d.source.basis} />{!d.source.posted && <Badge className="ml-1">Chưa ghi sổ</Badge>}</dd></div>
          </dl>
          {d.source.basis === 'CONTRACT' && <Alert tone="info">Chứng từ đang dùng phân bổ của hợp đồng. Lưu phân bổ riêng sẽ thay thế cách chia đó cho chứng từ này.</Alert>}

          {d.split.length > 0 && (
            <div className="overflow-x-auto"><table className="w-full text-sm">
              <caption className="mb-1 text-left font-medium">Chi phí đang được tính</caption>
              <thead className="bg-slate-50 text-left text-ink-muted"><tr><th scope="col" className="px-3 py-2">Giai đoạn</th><th scope="col" className="px-3 py-2">WBS</th><th scope="col" className="px-3 py-2">Mã chi phí</th><th scope="col" className="px-3 py-2 text-right">Số tiền</th></tr></thead>
              <tbody>{d.split.map((s, i) => (
                <tr key={i} className="border-t border-line">
                  <td className="px-3 py-2">{s.stage === 'COMMITTED' ? 'Cam kết' : 'Thực hiện'}</td>
                  <td className="px-3 py-2">{s.wbsItemId ? `${s.wbsCode} – ${s.wbsName}` : <span className="text-amber-800">Chưa phân bổ</span>}</td>
                  <td className="px-3 py-2">{s.costCodeId ? `${s.costCode} – ${s.costName}` : '—'}</td>
                  <td className="px-3 py-2 text-right"><Money v={s.amount} /></td>
                </tr>))}</tbody>
            </table></div>)}

          {canManage && (
            <fieldset className="space-y-2 rounded-lg border border-line p-3">
              <legend className="px-1 text-sm font-medium">{active ? `Phân bổ mới (thay phiên bản ${active.versionNo})` : 'Phân bổ'}</legend>
              {canSplitLines && (
                <Field label="Áp dụng cho" hint="Phân bổ riêng một dòng sẽ thay phân bổ chung của chứng từ cho dòng đó; các dòng khác vẫn theo phân bổ chung.">
                  <Select value={lineId} onChange={e => setLineId(e.target.value)}>
                    <option value="">Cả chứng từ</option>
                    {d.lines!.map(l => <option key={l.sourceLineId} value={l.sourceLineId}>
                      {`Dòng: ${l.description ?? `#${l.sourceLineId}`} – ${fmtMoney(l.incurred !== 0 ? l.incurred : l.committed)}${l.activeVersionNo ? ` (đã phân bổ riêng v${l.activeVersionNo})` : ''}`}</option>)}
                  </Select></Field>)}
              <Field label="Phương pháp"><Select value={method} onChange={e => setMethod(e.target.value as AllocationMethod)}>
                {Object.entries(allocationMethod).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
              <div className="hidden gap-2 text-sm font-medium text-ink-muted md:grid md:grid-cols-[1fr_1fr_9rem_9rem_2.5rem]">
                <span>Hạng mục WBS</span><span>Mã chi phí</span><span className="text-right">{basisLabel[method]}</span><span className="text-right">Số tiền dự kiến</span><span /></div>
              {rows.map((r, i) => (
                <div key={i} className="grid gap-2 md:grid-cols-[1fr_1fr_9rem_9rem_2.5rem] md:items-center">
                  <Select aria-label={`Hạng mục WBS dòng ${i + 1}`} value={r.wbsItemId} onChange={e => upd(i, { wbsItemId: e.target.value })}>
                    <option value="">— Không chọn —</option>{wbsItems.map(w => <option key={w.id} value={w.id}>{w.wbsCode} – {w.wbsName}</option>)}</Select>
                  <Select aria-label={`Mã chi phí dòng ${i + 1}`} value={r.costCodeId} onChange={e => upd(i, { costCodeId: e.target.value })}>
                    <option value="">— Giữ mã của chứng từ —</option>{(codes.data ?? []).filter(c => c.isActive).map(c => <option key={c.id} value={c.id}>{c.costCode} – {c.costName}</option>)}</Select>
                  <Input aria-label={`${basisLabel[method]} dòng ${i + 1}`} inputMode="decimal" className="text-right" value={r.basis} onChange={e => upd(i, { basis: e.target.value })} />
                  <span className="text-right text-sm tabular-nums text-ink-muted" aria-label={`Số tiền dự kiến dòng ${i + 1}`}>{fmtMoney(shares[i] ?? 0)}</span>
                  <IconButton label={`Xóa dòng ${i + 1}`} onClick={() => setRows(rows.filter((_, j) => j !== i))}><Trash2 className="h-4 w-4" /></IconButton>
                </div>))}
              <Button variant="ghost" size="sm" icon={<Plus className="h-4 w-4" />} disabled={rows.length >= 200}
                onClick={() => setRows([...rows, { wbsItemId: '', costCodeId: '', basis: '', note: '' }])}>Thêm dòng</Button>
              <Field label={active ? 'Lý do thay đổi / hủy' : 'Ghi chú'} required={!!active}>
                <Textarea value={reason} maxLength={500} onChange={e => setReason(e.target.value)} /></Field>
            </fieldset>)}

          {d.versions.length > 0 && (
            <div>
              <h3 className="mb-1 text-sm font-medium">Lịch sử phân bổ</h3>
              <ul className="divide-y divide-line rounded-lg border border-line text-sm">{d.versions.map(v => (
                <li key={v.id} className="px-3 py-2">
                  <div className="flex flex-wrap items-center gap-2"><span className="font-medium">Phiên bản {v.versionNo}</span><LabelBadge map={allocationStatus} status={v.status} />
                    {v.sourceLineId != null && <Badge>{`Dòng: ${d.lines?.find(l => l.sourceLineId === v.sourceLineId)?.description ?? `#${v.sourceLineId}`}`}</Badge>}
                    <span className="text-ink-muted">{allocationMethod[v.method]} · {fmtDateTime(v.createdAt)}{v.createdByName ? ` · ${v.createdByName}` : ''}</span></div>
                  {v.reason && <p className="text-ink-muted">Lý do: {v.reason}</p>}
                  <p className="text-ink-muted">{v.lines.map(l => `${l.wbsCode ?? '—'}${l.costCode ? ` / ${l.costCode}` : ''}: ${l.basisValue}`).join(' · ')}</p>
                </li>))}</ul>
            </div>)}
        </div>)}
    </Modal>
  );
}

const spreadResult: Record<string, string> = { PREVIEW: 'Sẽ phân bổ', ALLOCATED: 'Đã phân bổ', SKIPPED: 'Bỏ qua' };

/**
 * V069: spreads cost not allocated to any WBS item (overheads, indirect cost, cost recorded without WBS) over the WBS items in proportion to their
 * current budget or their direct cost. Always a preview first; applying writes one FACTOR split per document (history kept, can be changed later).
 */
export function CostSpreadDialog({ projectId, open, onClose }: { projectId: number; open: boolean; onClose: () => void }) {
  const a = useFinAction();
  const [basis, setBasis] = useState<CostSpreadBasis>('BUDGET');
  const [onlyIndirect, setOnlyIndirect] = useState(false);
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const [reason, setReason] = useState('');
  const [result, setResult] = useState<CostSpreadResult | null>(null);
  useLayoutEffect(() => { if (open) { setResult(null); setReason(''); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const input = (apply: boolean) => ({ basis, sourceTypes: null, onlyIndirect, fromDate: from || null, toDate: to || null, wbsItemIds: null, reason: reason.trim() || null, apply });
  const preview = async () => {
    a.setErr(undefined);
    try { setResult(await costAllocationApi.spread(projectId, input(false))); } catch (e) { a.setErr(e instanceof Error ? e.message : String(e)); setResult(null); }
  };
  const apply = async () => {
    if (!reason.trim()) return a.setErr('Nhập lý do phân bổ chi phí chung.');
    const r = await a.run(() => costAllocationApi.spread(projectId, input(true)), 'Đã phân bổ chi phí chung.');
    if (r) setResult(r);
  };
  const changed = () => setResult(null);
  return (
    <Modal open={open} onClose={onClose} size="xl" title="Phân bổ chi phí chung"
      description="Chia chi phí chưa phân bổ WBS (chi phí chung, gián tiếp, chi phí ghi nhận không có WBS) cho các hạng mục theo ngân sách hoặc chi phí trực tiếp. Chỉ các chứng từ chưa phân bổ phần nào; mỗi chứng từ được lưu thành một phiên bản phân bổ có thể sửa / hủy sau."
      footer={<>
        <Button variant="secondary" onClick={onClose}>Đóng</Button>
        <Button variant="secondary" loading={a.busy} onClick={() => void preview()}>Xem trước</Button>
        <Button loading={a.busy} disabled={!result || result.applied || result.sources.length === 0} onClick={() => void apply()}>Phân bổ</Button></>}>
      <div className="space-y-4">
        {a.err && <Alert tone="danger">{a.err}</Alert>}
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Cơ sở phân bổ"><Select value={basis} onChange={e => { setBasis(e.target.value as CostSpreadBasis); changed(); }}>
            <option value="BUDGET">Theo ngân sách hiện hành của hạng mục</option><option value="DIRECT_COST">Theo chi phí trực tiếp đã thực hiện</option></Select></Field>
          <label className="flex items-center gap-2 self-end pb-2 text-sm">
            <input type="checkbox" className="h-4 w-4" checked={onlyIndirect} onChange={e => { setOnlyIndirect(e.target.checked); changed(); }} />Chỉ chứng từ có mã chi phí gián tiếp</label>
          <Field label="Ghi sổ từ ngày"><Input type="date" value={from} onChange={e => { setFrom(e.target.value); changed(); }} /></Field>
          <Field label="Đến ngày"><Input type="date" value={to} onChange={e => { setTo(e.target.value); changed(); }} /></Field>
        </div>
        <Field label="Lý do" required hint="Bắt buộc khi phân bổ; ghi vào lịch sử phân bổ của từng chứng từ.">
          <Textarea value={reason} maxLength={500} onChange={e => setReason(e.target.value)} /></Field>
        {result && (
          <div className="space-y-3">
            {result.notes.map((n, i) => <Alert key={i} tone="info">{n}</Alert>)}
            {result.applied && <Alert tone="success">{`Đã phân bổ ${result.allocated} chứng từ${result.skipped ? `, bỏ qua ${result.skipped}` : ''}.`}</Alert>}
            <div className="overflow-x-auto"><table className="w-full text-sm">
              <caption className="mb-1 text-left font-medium">Hạng mục nhận phân bổ</caption>
              <thead className="bg-slate-50 text-left text-ink-muted"><tr><th scope="col" className="px-3 py-2">Hạng mục WBS</th>
                <th scope="col" className="px-3 py-2 text-right">{basis === 'BUDGET' ? 'Ngân sách' : 'Chi phí trực tiếp'}</th><th scope="col" className="px-3 py-2 text-right">Tỷ lệ</th></tr></thead>
              <tbody>{result.targets.map(t => (
                <tr key={t.wbsItemId} className="border-t border-line"><td className="px-3 py-2">{t.wbsCode} – {t.wbsName}</td>
                  <td className="px-3 py-2 text-right"><Money v={t.weight} /></td><td className="px-3 py-2 text-right tabular-nums">{t.percent.toLocaleString('vi-VN')}%</td></tr>))}</tbody>
            </table></div>
            {result.sources.length === 0 ? <EmptyState title="Không có chứng từ chi phí chưa phân bổ phù hợp điều kiện" /> : (
              <div className="overflow-x-auto"><table className="w-full text-sm">
                <caption className="mb-1 text-left font-medium">Chứng từ ({result.sources.length})</caption>
                <thead className="bg-slate-50 text-left text-ink-muted"><tr><th scope="col" className="px-3 py-2">Chứng từ</th>
                  <th scope="col" className="px-3 py-2 text-right">Số tiền</th><th scope="col" className="px-3 py-2">Kết quả</th></tr></thead>
                <tbody>{result.sources.map(x => (
                  <tr key={`${x.sourceType}-${x.sourceId}`} className="border-t border-line">
                    <td className="px-3 py-2"><span className="font-medium">{`${ledgerSource[x.sourceType] ?? x.sourceType} ${x.sourceNo ?? `#${x.sourceId}`}`}</span>
                      {x.description && <span className="block text-xs text-ink-muted">{x.description}</span>}</td>
                    <td className="px-3 py-2 text-right"><Money v={x.amount} /></td>
                    <td className="px-3 py-2"><Badge tone={x.result === 'SKIPPED' ? 'warning' : x.result === 'ALLOCATED' ? 'success' : 'info'}>{spreadResult[x.result]}</Badge>
                      {x.message && <span className="block text-xs text-ink-muted">{x.message}</span>}</td>
                  </tr>))}</tbody>
              </table></div>)}
          </div>)}
      </div>
    </Modal>
  );
}

/** Cost documents of the project and how each is split over WBS items (own split, WBS on the document, the contract's split, or none). */
export function ProjectCostAllocationCard({ projectId }: { projectId: number }) {
  const canManage = useCan(P.fin.budgetManage);
  const [onlyUnallocated, setOnlyUnallocated] = useState(false);
  const [open, setOpen] = useState<CostSourceDto | null>(null);
  const [spread, setSpread] = useState(false);
  const list = useQuery({ queryKey: ['cost-sources', projectId, onlyUnallocated], queryFn: () => costAllocationApi.sources(projectId, onlyUnallocated) });
  const policy = useQuery({ queryKey: ['cost-policy', projectId], queryFn: () => costAllocationApi.policy(projectId) });
  const pol = useFinAction();
  const items = list.data ?? [];
  const unallocated = items.filter(s => s.unallocatedCommitted !== 0 || s.unallocatedIncurred !== 0);
  const rule = policy.data?.missingWbsRule ?? 'WARN';
  return (
    <Card>
      <CardHeader title="Phân bổ chi phí theo WBS" actions={<div className="flex flex-wrap items-center gap-3">
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" className="h-4 w-4" checked={onlyUnallocated} onChange={e => setOnlyUnallocated(e.target.checked)} />Chỉ chứng từ chưa phân bổ</label>
        {canManage && <Button size="sm" variant="secondary" icon={<Shuffle className="h-4 w-4" />} onClick={() => setSpread(true)}>Phân bổ chi phí chung</Button>}</div>} />
      <CardBody className="space-y-3">
        {pol.err && <Alert tone="danger">{pol.err}</Alert>}
        <Field label="Khi chi phí chưa có WBS" hint={rule === 'BLOCK' ? 'Đơn hàng, hợp đồng, nghiệm thu, hóa đơn, phiếu chi phí, phiếu kho phải có WBS (trên chứng từ hoặc phân bổ) trước khi duyệt / ghi sổ.' : undefined}>
          <Select value={rule} disabled={!canManage || pol.busy || !policy.data}
            onChange={e => void pol.run(() => costAllocationApi.savePolicy(projectId, { missingWbsRule: e.target.value as MissingWbsRule, rowVersion: policy.data?.rowVersion ?? null }), 'Đã cập nhật chính sách.')}>
            {Object.entries(missingWbsRule).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        {rule !== 'ALLOW' && unallocated.length > 0 && !onlyUnallocated && (
          <Alert tone="warning">{unallocated.length} chứng từ có chi phí chưa phân bổ WBS – báo cáo theo WBS sẽ thiếu phần này.</Alert>)}
      </CardBody>
      {list.isLoading ? <PageLoader /> : list.error ? <ErrorState error={list.error} onRetry={() => list.refetch()} /> : items.length === 0
        ? <EmptyState title={onlyUnallocated ? 'Mọi chi phí đã được phân bổ' : 'Chưa có chứng từ chi phí'} /> : (
          <div className="overflow-x-auto"><table className="w-full text-sm">
            <caption className="sr-only">Chứng từ chi phí và trạng thái phân bổ</caption>
            <thead className="bg-slate-50 text-left text-ink-muted"><tr>
              {['Chứng từ', 'Đối tác', 'Cam kết', 'Thực hiện', 'Chưa phân bổ', 'Phân bổ', ''].map((h, i) => <th key={i} scope="col" className={`px-3 py-2 ${i >= 2 && i <= 4 ? 'text-right' : ''}`}>{h}</th>)}
            </tr></thead>
            <tbody>{items.map(s => (
              <tr key={`${s.sourceType}-${s.sourceId}`} className="border-t border-line">
                <td className="px-3 py-2"><span className="font-medium">{sourceTitle(s)}</span>{s.description && <span className="block text-xs text-ink-muted">{s.description}</span>}</td>
                <td className="px-3 py-2">{s.partnerName ?? '—'}</td>
                <td className="px-3 py-2 text-right"><Money v={s.committed} /></td>
                <td className="px-3 py-2 text-right"><Money v={s.incurred} /></td>
                <td className={`px-3 py-2 text-right ${s.unallocatedCommitted || s.unallocatedIncurred ? 'font-medium text-amber-800' : ''}`}><Money v={s.unallocatedIncurred || s.unallocatedCommitted} /></td>
                <td className="px-3 py-2"><LabelBadge map={allocationBasis} status={s.basis} />{s.activeVersionNo && <span className="ml-1 text-xs text-ink-muted">v{s.activeVersionNo}</span>}
                  {!s.posted && <Badge className="ml-1">Chưa ghi sổ</Badge>}</td>
                <td className="px-3 py-2 text-right"><Button size="sm" variant="secondary" icon={<Split className="h-4 w-4" />} onClick={() => setOpen(s)}
                  aria-label={`${canManage ? 'Phân bổ' : 'Xem phân bổ'} ${sourceTitle(s)}`}>{canManage ? 'Phân bổ' : 'Xem'}</Button></td>
              </tr>))}</tbody>
          </table></div>)}
      <AllocationDialog projectId={projectId} source={open} onClose={() => setOpen(null)} />
      {canManage && <CostSpreadDialog projectId={projectId} open={spread} onClose={() => setSpread(false)} />}
    </Card>
  );
}

/** Committed / incurred cost by WBS item and cost code after allocation; the "not allocated" rows keep the totals equal to the ledger. */
export function ProjectWbsCostCard({ projectId }: { projectId: number }) {
  const q = useQuery({ queryKey: ['cost-breakdown', projectId], queryFn: () => costAllocationApi.breakdown(projectId) });
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const b = q.data;
  return (
    <Card>
      <CardHeader title="Chi phí theo WBS" />
      <CardBody>
        <dl className="grid gap-3 text-sm sm:grid-cols-4">
          <div><dt className="text-ink-muted">Cam kết</dt><dd className="font-semibold">{fmtMoney(b.committed, b.currencyCode)}</dd></div>
          <div><dt className="text-ink-muted">Thực hiện</dt><dd className="font-semibold">{fmtMoney(b.incurred, b.currencyCode)}</dd></div>
          <div><dt className="text-ink-muted">Thực hiện chưa phân bổ</dt><dd className={`font-semibold ${b.unallocatedIncurred ? 'text-amber-800' : ''}`}>{fmtMoney(b.unallocatedIncurred, b.currencyCode)}</dd></div>
          <div><dt className="text-ink-muted">Chứng từ chưa phân bổ</dt><dd className="font-semibold">{b.unallocatedSources}</dd></div>
        </dl>
      </CardBody>
      {b.rows.length === 0 ? <EmptyState title="Chưa có chi phí" /> : (
        <div className="overflow-x-auto"><table className="w-full text-sm">
          <caption className="sr-only">Chi phí theo hạng mục WBS và mã chi phí</caption>
          <thead className="bg-slate-50 text-left text-ink-muted"><tr>
            <th scope="col" className="px-3 py-2">Hạng mục WBS</th><th scope="col" className="px-3 py-2">Mã chi phí</th>
            <th scope="col" className="px-3 py-2 text-right">Cam kết</th><th scope="col" className="px-3 py-2 text-right">Thực hiện</th></tr></thead>
          <tbody>{b.rows.map((r, i) => (
            <tr key={i} className={`border-t border-line ${r.wbsItemId ? '' : 'bg-warning-soft/40'}`}>
              <td className="px-3 py-2">{r.wbsItemId ? `${r.wbsCode} – ${r.wbsName}` : <span className="font-medium">Chưa phân bổ WBS</span>}</td>
              <td className="px-3 py-2">{r.costCodeId ? `${r.costCode} – ${r.costName}` : <span className="text-ink-muted">Chưa gán mã</span>}</td>
              <td className="px-3 py-2 text-right"><Money v={r.committed} /></td><td className="px-3 py-2 text-right"><Money v={r.incurred} /></td>
            </tr>))}</tbody>
          <tfoot><tr className="border-t border-line font-semibold"><td colSpan={2} className="px-3 py-2 text-right">Tổng</td>
            <td className="px-3 py-2 text-right"><Money v={b.committed} /></td><td className="px-3 py-2 text-right"><Money v={b.incurred} /></td></tr></tfoot>
        </table></div>)}
    </Card>
  );
}
