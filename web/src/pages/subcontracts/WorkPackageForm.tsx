import { useLayoutEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Calculator, ListPlus, Plus, Trash2, X } from 'lucide-react';
import { Alert, Badge, Button, Field, IconButton, Input, Modal, Select, Textarea, toast } from '../../design-system';
import { ProjectPicker } from '../../components/EntityPicker';
import { useCan } from '../../hooks/usePermission';
import { workPackageApi } from '../../services/procurementApi';
import { HttpError } from '../../services/http';
import type { PackageableBoqItem, WorkPackageDetail, WorkPackageInput } from '../../types/procurement';
import { type FormRow, itemsBody, newRow, rowFromEstimate, rowsFromPackage, rowsTotal, validateRows } from '../../modules/subcontracts/workPackageRows';
import { P } from '../../types/permissions';
import { fold } from '../../layouts/navigation';
import { fmtMoney, fmtNumber, parseNumber } from '../../utils/format';

/** Pick work items of the project's approved estimate (BOQ) that still have quantity to package. */
function EstimatePicker({ items, taken, onAdd, onClose }: { items: PackageableBoqItem[]; taken: Set<number>; onAdd: (picked: PackageableBoqItem[]) => void; onClose: () => void }) {
  const [term, setTerm] = useState('');
  const [boqId, setBoqId] = useState('');
  const [sel, setSel] = useState<Set<number>>(new Set());
  const boqs = useMemo(() => [...new Map(items.map(i => [i.boqId, `${i.boqNo} v${i.versionNo} – ${i.boqName}`])).entries()], [items]);
  const shown = items.filter(i => (!boqId || i.boqId === Number(boqId))
    && (!term.trim() || fold(`${i.itemNo} ${i.description} ${i.sectionDescription ?? ''}`).includes(fold(term.trim()))));
  const free = (i: PackageableBoqItem) => !taken.has(i.id) && i.remaining > 0;
  const groups: { title: string; rows: PackageableBoqItem[] }[] = [];
  for (const i of shown) {
    const title = `${i.boqNo}${i.sectionNo ? ` · ${i.sectionNo} ${i.sectionDescription ?? ''}` : ''}`;
    const g = groups[groups.length - 1];
    if (g?.title === title) g.rows.push(i); else groups.push({ title, rows: [i] });
  }
  const toggle = (id: number, on: boolean) => setSel(s => { const n = new Set(s); if (on) n.add(id); else n.delete(id); return n; });
  const freeShown = shown.filter(free);
  return (
    <section aria-label="Chọn hạng mục từ dự toán" className="mb-3 rounded-lg border border-primary/40 bg-primary/5 p-3">
      <div className="mb-2 flex flex-wrap items-center gap-2">
        <h4 className="mr-auto text-sm font-semibold">Chọn hạng mục từ dự toán</h4>
        <IconButton label="Đóng danh sách dự toán" onClick={onClose}><X className="h-4 w-4" /></IconButton>
      </div>
      <div className="mb-2 grid gap-2 sm:grid-cols-2">
        <Input aria-label="Tìm hạng mục dự toán" placeholder="Tìm theo số hiệu, mô tả…" value={term} onChange={e => setTerm(e.target.value)} />
        {boqs.length > 1 && <Select aria-label="Lọc theo BOQ" value={boqId} onChange={e => setBoqId(e.target.value)}>
          <option value="">Mọi BOQ đã duyệt</option>{boqs.map(([id, l]) => <option key={id} value={id}>{l}</option>)}</Select>}
      </div>
      {shown.length === 0 ? <p className="py-4 text-center text-sm text-ink-muted">Không có hạng mục phù hợp.</p> : (
        <div className="max-h-72 overflow-y-auto rounded-md border border-line bg-white">
          {groups.map(g => (
            <fieldset key={g.title} className="border-b border-line last:border-0">
              <legend className="sr-only">{g.title}</legend>
              <p aria-hidden className="sticky top-0 bg-slate-50 px-3 py-1 text-xs font-semibold text-ink-muted">{g.title}</p>
              <ul>{g.rows.map(i => {
                const ok = free(i);
                return (
                  <li key={i.id}>
                    <label className={`flex items-start gap-3 px-3 py-2 text-sm ${ok ? 'cursor-pointer hover:bg-slate-50' : 'opacity-60'}`}>
                      <input type="checkbox" className="mt-1 h-4 w-4" disabled={!ok} checked={sel.has(i.id)} onChange={e => toggle(i.id, e.target.checked)} />
                      <span className="min-w-0 flex-1"><span className="font-mono text-xs">{i.itemNo}</span> {i.description}
                        <span className="block text-xs text-ink-muted">
                          {taken.has(i.id) ? 'Đã có trong gói' : i.remaining <= 0 ? 'Đã giao hết cho gói khác' : `Còn ${fmtNumber(i.remaining)}/${fmtNumber(i.quantity)} ${i.uomCode ?? ''}`}
                          {' · '}ĐG {fmtMoney(i.unitPrice)}</span></span>
                    </label>
                  </li>);
              })}</ul>
            </fieldset>))}
        </div>)}
      <div className="mt-2 flex flex-wrap items-center gap-2">
        <Button size="sm" variant="ghost" disabled={freeShown.length === 0} onClick={() => setSel(new Set([...sel, ...freeShown.map(i => i.id)]))}>Chọn tất cả còn khối lượng</Button>
        <span className="ml-auto text-sm text-ink-muted" aria-live="polite">Đã chọn {sel.size}</span>
        <Button size="sm" disabled={sel.size === 0} onClick={() => { onAdd(items.filter(i => sel.has(i.id))); setSel(new Set()); }}>Thêm {sel.size || ''} hạng mục</Button>
      </div>
    </section>
  );
}

/**
 * Create / edit a subcontract work package. Lines come from the project's approved estimate (BOQ: quantity capped by what other packages
 * have not taken) or are new work items typed in (description, unit, expected unit price). Every rule is enforced again by the API.
 */
export function WorkPackageFormDialog({ open, onClose, wp, projectId, onSaved }: { open: boolean; onClose: () => void; wp?: WorkPackageDetail; projectId?: number; onSaved: (w: WorkPackageDetail) => void }) {
  const qc = useQueryClient();
  const canBoq = useCan(P.est.boqView);
  const [f, setF] = useState({ projectId: null as number | null, projectLabel: null as string | null, packageName: '', scopeOfWork: '', budget: '', plannedStart: '', plannedEnd: '' });
  const [rows, setRows] = useState<FormRow[]>([]);
  const [picking, setPicking] = useState(false);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const src = useQuery({
    queryKey: ['work-package-sources', f.projectId, wp?.id ?? null], enabled: open && !!f.projectId, staleTime: 30_000,
    queryFn: () => workPackageApi.sources(f.projectId!, wp?.id),
  });
  useLayoutEffect(() => {
    if (!open) return;
    setErrs({}); setPicking(false);
    if (wp) {
      setF({ projectId: wp.projectId, projectLabel: `${wp.projectCode} – ${wp.projectName}`, packageName: wp.packageName, scopeOfWork: wp.scopeOfWork ?? '', budget: String(wp.budgetAmount), plannedStart: wp.plannedStart ?? '', plannedEnd: wp.plannedEnd ?? '' });
      setRows(rowsFromPackage(wp));
    } else { setF({ projectId: projectId ?? null, projectLabel: null, packageName: '', scopeOfWork: '', budget: '', plannedStart: '', plannedEnd: '' }); setRows([]); }
  }, [open, wp, projectId]);
  const byId = useMemo(() => new Map((src.data?.boqItems ?? []).map(b => [b.id, b])), [src.data]);
  const taken = useMemo(() => new Set(rows.flatMap(r => (r.kind === 'boq' ? [r.boqItemId] : []))), [rows]);
  const total = rowsTotal(rows);
  const upd = (key: number, p: Partial<FormRow>) => setRows(rs => rs.map(r => (r.key === key ? { ...r, ...p } as FormRow : r)));
  const save = async () => {
    const fe: Record<string, string> = { ...validateRows(rows, id => byId.get(id)?.remaining) };
    if (!f.projectId) fe.projectId = 'Chọn dự án.';
    if (!f.packageName.trim()) fe.packageName = 'Nhập tên gói.';
    setErrs(fe); if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      const body: WorkPackageInput = {
        projectId: f.projectId!, packageName: f.packageName.trim(), scopeOfWork: f.scopeOfWork.trim() || null, budgetAmount: f.budget ? parseNumber(f.budget) : null,
        plannedStart: f.plannedStart || null, plannedEnd: f.plannedEnd || null, rowVersion: wp?.rowVersion ?? null, items: itemsBody(rows),
      };
      const saved = wp ? await workPackageApi.update(wp.id, body) : await workPackageApi.create(body);
      qc.invalidateQueries({ queryKey: ['work-packages'] }); qc.invalidateQueries({ queryKey: ['work-package-sources'] });
      toast.success(wp ? 'Đã cập nhật gói.' : `Đã tạo gói ${saved.packageCode}.`); onSaved(saved); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  const noEstimate = !!f.projectId && src.isSuccess && src.data.boqItems.length === 0;
  return (
    <Modal open={open} onClose={onClose} size="xl" title={wp ? `Sửa gói ${wp.packageCode}` : 'Tạo gói thầu phụ'}
      description="Lấy hạng mục công việc từ dự toán (BOQ đã duyệt) hoặc thêm hạng mục mới ngoài dự toán. Khối lượng dự toán chỉ được giao một lần trên các gói còn hiệu lực."
      footer={<><span className="mr-auto text-sm text-ink-muted">Giá trị theo đơn giá: <b className="tabular-nums text-ink">{fmtMoney(total)}</b></span><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Dự án" required error={errs.projectId} className="sm:col-span-2">
          {wp ? <Input value={f.projectLabel ?? ''} disabled /> : <ProjectPicker openOnly value={f.projectId} valueLabel={f.projectLabel} onChange={(id, l) => { setF({ ...f, projectId: id, projectLabel: l }); setRows(rs => rs.filter(r => r.kind === 'new')); }} />}
        </Field>
        <Field label="Tên gói" required error={errs.packageName} className="sm:col-span-2"><Input value={f.packageName} onChange={e => setF({ ...f, packageName: e.target.value })} maxLength={255} /></Field>
        <Field label="Phạm vi công việc" error={errs.scopeOfWork} className="sm:col-span-2"><Textarea value={f.scopeOfWork} onChange={e => setF({ ...f, scopeOfWork: e.target.value })} /></Field>
        <Field label="Bắt đầu KH" error={errs.plannedStart}><Input type="date" value={f.plannedStart} onChange={e => setF({ ...f, plannedStart: e.target.value })} /></Field>
        <Field label="Kết thúc KH" error={errs.plannedEnd}><Input type="date" value={f.plannedEnd} onChange={e => setF({ ...f, plannedEnd: e.target.value })} /></Field>
        <Field label="Ngân sách gói" error={errs.budgetAmount} hint="Bỏ trống: tính theo đơn giá các hạng mục"><Input inputMode="decimal" value={f.budget} onChange={e => setF({ ...f, budget: e.target.value })} /></Field>
      </div>
      <div className="mb-2 mt-5 flex flex-wrap items-center gap-2"><h3 className="mr-auto text-sm font-semibold">Hạng mục công việc ({rows.length})</h3>
        <Button size="sm" variant="secondary" icon={<ListPlus className="h-4 w-4" />} disabled={!f.projectId || noEstimate} aria-expanded={picking} onClick={() => setPicking(p => !p)}>Lấy từ dự toán</Button>
        <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} disabled={!f.projectId} onClick={() => setRows(rs => [...rs, newRow()])}>Thêm hạng mục mới</Button></div>
      {!f.projectId && <p className="mb-2 text-sm text-ink-muted">Chọn dự án để lấy hạng mục từ dự toán của dự án.</p>}
      {noEstimate && <Alert tone="warning" className="mb-2">Dự án chưa có dự toán (BOQ) được duyệt – chỉ thêm được hạng mục mới.{canBoq && <> Lập dự toán tại <Link to={`/boqs?projectId=${f.projectId}`} className="font-medium underline">Dự toán công trình</Link>.</>}</Alert>}
      {src.error && <Alert tone="danger" className="mb-2">Không tải được dự toán: {src.error instanceof Error ? src.error.message : String(src.error)}</Alert>}
      {picking && src.data && <EstimatePicker items={src.data.boqItems} taken={taken} onClose={() => setPicking(false)}
        onAdd={picked => { setRows(rs => [...rs, ...picked.map(rowFromEstimate)]); setPicking(false); toast.success(`Đã thêm ${picked.length} hạng mục từ dự toán.`); }} />}
      {errs.items && <Alert tone="danger" className="mb-2">{errs.items}</Alert>}
      {rows.length === 0 && f.projectId && !picking && <p className="rounded-lg border border-dashed border-line p-4 text-center text-sm text-ink-muted">Chưa có hạng mục. Bấm “Lấy từ dự toán” hoặc “Thêm hạng mục mới”.</p>}
      <ol className="space-y-2">{rows.map((r, n) => {
        const no = n + 1;
        const e = (k: string) => errs[`items[${n}].${k}`];
        const remove = <IconButton label={`Xóa dòng ${no}`} onClick={() => setRows(rs => rs.filter(x => x.key !== r.key))}><Trash2 className="h-4 w-4" /></IconButton>;
        if (r.kind === 'boq') {
          const b = byId.get(r.boqItemId);
          return (
            <li key={r.key} className="grid gap-2 rounded-lg border border-line p-2 sm:grid-cols-12">
              <div className="sm:col-span-6">
                <p className="text-sm"><Badge tone="info" className="mr-1"><Calculator className="h-3 w-3" aria-hidden />Dự toán</Badge><span className="font-mono text-xs">{r.itemNo}</span> {r.description}</p>
                <p className="mt-0.5 text-xs text-ink-muted">{(b?.boqNo ?? r.boqNo) && `${b?.boqNo ?? r.boqNo} · `}ĐG {fmtMoney(r.unitPrice)}/{r.uomCode ?? '—'}{b && ` · KL dự toán ${fmtNumber(b.quantity)}`}</p>
                {e('boqItemId') && <p className="mt-1 text-xs text-danger">{e('boqItemId')}</p>}
              </div>
              <Field label={`Khối lượng (dòng ${no})`} className="sm:col-span-3" error={e('quantity')} hint={b ? `Còn lại ${fmtNumber(b.remaining)} ${r.uomCode ?? ''}` : undefined}>
                <Input inputMode="decimal" value={r.quantity} onChange={ev => upd(r.key, { quantity: ev.target.value })} /></Field>
              <Field label={`Ghi chú (dòng ${no})`} className="sm:col-span-2"><Input value={r.note} onChange={ev => upd(r.key, { note: ev.target.value })} /></Field>
              <div className="flex items-end sm:col-span-1">{remove}</div>
            </li>);
        }
        return (
          <li key={r.key} className="grid gap-2 rounded-lg border border-dashed border-warning/60 p-2 sm:grid-cols-12">
            <div className="sm:col-span-12"><Badge tone="warning">Hạng mục mới – ngoài dự toán</Badge></div>
            <Field label={`Số hiệu (dòng ${no})`} className="sm:col-span-2" error={e('itemNo')} hint="Trống: PS.n"><Input value={r.itemNo} maxLength={50} onChange={ev => upd(r.key, { itemNo: ev.target.value })} /></Field>
            <Field label={`Mô tả công việc (dòng ${no})`} required className="sm:col-span-6" error={e('description')}><Input value={r.description} maxLength={1000} onChange={ev => upd(r.key, { description: ev.target.value })} /></Field>
            <Field label={`ĐVT (dòng ${no})`} required className="sm:col-span-2" error={e('uomId')}>
              <Select value={r.uomId} onChange={ev => upd(r.key, { uomId: ev.target.value })}><option value="">—</option>{src.data?.uoms.map(u => <option key={u.id} value={u.id}>{u.uomCode}</option>)}</Select></Field>
            <Field label={`Đơn giá dự kiến (dòng ${no})`} required className="sm:col-span-2" error={e('unitPrice')}><Input inputMode="decimal" value={r.unitPrice} onChange={ev => upd(r.key, { unitPrice: ev.target.value })} /></Field>
            <Field label={`Khối lượng (dòng ${no})`} required className="sm:col-span-3" error={e('quantity')}><Input inputMode="decimal" value={r.quantity} onChange={ev => upd(r.key, { quantity: ev.target.value })} /></Field>
            <Field label={`Ghi chú (dòng ${no})`} className="sm:col-span-8"><Input value={r.note} onChange={ev => upd(r.key, { note: ev.target.value })} /></Field>
            <div className="flex items-end sm:col-span-1">{remove}</div>
          </li>);
      })}</ol>
      {rows.some(r => r.kind === 'new') && <p className="mt-2 text-xs text-ink-muted">Hợp đồng lập từ kết quả chọn thầu của gói có hạng mục ngoài dự toán sẽ là hợp đồng trọn gói (không theo đơn giá dòng dự toán).</p>}
    </Modal>
  );
}
