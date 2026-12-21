import { useEffect, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Plus, Trash2 } from 'lucide-react';
import { Alert, Button, Field, IconButton, Input, Modal, PageLoader, Select, Textarea, toast } from '../../../design-system';
import { ProjectPicker } from '../../../components/EntityPicker';
import { estLibraryApi } from '../../../services/estLibraryApi';
import { HttpError } from '../../../services/http';
import type { NormComponentDto, NormDto, NormInput, NormSetDto, NormSetInput, ResourceDto } from '../../../types/estLibrary';
import { fmtNumber } from '../../../utils/format';
import { componentType, normSource } from '../../../utils/labels';
import { errText, LegalDocSelect, numOrNull, ResourcePicker, toNull } from './LibraryShared';

/** Create or edit a norm book. A new book may copy every norm of another visible book (an official book only from an official one). */
export function NormSetDialog({ open, set, onClose, onSaved }: { open: boolean; set: NormSetDto | null; onClose: () => void; onSaved: (s: NormSetDto) => void }) {
  const init = () => ({
    setCode: set?.setCode ?? '', setName: set?.setName ?? '', sourceType: set?.sourceType ?? 'ENTERPRISE', legalDocumentId: set?.legalDocumentId ?? null,
    versionLabel: set?.versionLabel ?? '', province: set?.province ?? '', effectiveFrom: set?.effectiveFrom ?? '', effectiveTo: set?.effectiveTo ?? '',
    projectId: set?.projectId ?? null, projectLabel: set?.projectCode ?? null, description: set?.description ?? '', copyFromSetId: '' as string,
  });
  const [f, setF] = useState(init);
  const [fe, setFe] = useState<Record<string, string>>({});
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => { if (open) { setF(init()); setFe({}); setErr(undefined); } }, [open, set]);
  const sets = useQuery({ queryKey: ['est-normsets', 'pick'], enabled: open && !set, queryFn: () => estLibraryApi.normSets({ pageSize: 200 }) });
  const save = async () => {
    const input: NormSetInput = {
      setCode: f.setCode.trim(), setName: f.setName.trim(), sourceType: f.sourceType, legalDocumentId: f.legalDocumentId, versionLabel: toNull(f.versionLabel),
      province: toNull(f.province), effectiveFrom: toNull(f.effectiveFrom), effectiveTo: toNull(f.effectiveTo), projectId: f.sourceType === 'PROJECT' ? f.projectId : null,
      description: toNull(f.description), copyFromSetId: f.copyFromSetId ? Number(f.copyFromSetId) : null, rowVersion: set?.rowVersion ?? null,
    };
    setBusy(true); setErr(undefined); setFe({});
    try {
      const r = set ? await estLibraryApi.updateNormSet(set.id, input) : await estLibraryApi.createNormSet(input);
      toast.success(set ? 'Đã lưu bộ định mức.' : 'Đã tạo bộ định mức.'); onSaved(r); onClose();
    } catch (e) { if (e instanceof HttpError) setFe(e.fieldErrors); setErr(errText(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={() => !busy && onClose()} size="lg" title={set ? `Sửa bộ định mức ${set.setCode}` : 'Tạo bộ định mức'}
      footer={<><Button variant="secondary" onClick={onClose} disabled={busy}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Mã bộ" required error={fe.setCode}><Input value={f.setCode} maxLength={50} onChange={e => setF({ ...f, setCode: e.target.value })} /></Field>
        <Field label="Nguồn" required error={fe.sourceType}><Select value={f.sourceType} disabled={!!set} onChange={e => setF({ ...f, sourceType: e.target.value })}>
          {Object.entries(normSource).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select></Field>
        <Field label="Tên bộ định mức" required error={fe.setName} className="sm:col-span-2"><Input value={f.setName} maxLength={300} onChange={e => setF({ ...f, setName: e.target.value })} /></Field>
        <Field label="Văn bản công bố" error={fe.legalDocumentId} className="sm:col-span-2"
          hint={f.sourceType === 'GOVERNMENT' || f.sourceType === 'LOCAL' ? 'Bắt buộc và phải được xác nhận hiệu lực trước khi phát hành.' : undefined}>
          <LegalDocSelect value={f.legalDocumentId} onChange={v => setF({ ...f, legalDocumentId: v })} /></Field>
        <Field label="Phiên bản" error={fe.versionLabel}><Input value={f.versionLabel} maxLength={50} onChange={e => setF({ ...f, versionLabel: e.target.value })} /></Field>
        <Field label="Tỉnh / thành" error={fe.province}><Input value={f.province} maxLength={100} onChange={e => setF({ ...f, province: e.target.value })} /></Field>
        <Field label="Áp dụng từ" error={fe.effectiveFrom}><Input type="date" value={f.effectiveFrom} onChange={e => setF({ ...f, effectiveFrom: e.target.value })} /></Field>
        <Field label="Áp dụng đến" error={fe.effectiveTo}><Input type="date" value={f.effectiveTo} onChange={e => setF({ ...f, effectiveTo: e.target.value })} /></Field>
        {f.sourceType === 'PROJECT' && <Field label="Dự án" required error={fe.projectId} className="sm:col-span-2">
          <ProjectPicker value={f.projectId} valueLabel={f.projectLabel} onChange={(id, label) => setF({ ...f, projectId: id, projectLabel: label })} /></Field>}
        {!set && <Field label="Sao chép định mức từ bộ" error={fe.copyFromSetId} className="sm:col-span-2" hint="Bộ mới kế thừa toàn bộ định mức; định mức sửa sau đó được đánh dấu “đã thay đổi”.">
          <Select value={f.copyFromSetId} onChange={e => setF({ ...f, copyFromSetId: e.target.value })}>
            <option value="">— Bộ trống —</option>{(sets.data?.items ?? []).map(s => <option key={s.id} value={s.id}>{s.setCode} – {s.setName} ({s.norms} định mức)</option>)}</Select></Field>}
        <Field label="Mô tả" error={fe.description} className="sm:col-span-2"><Textarea value={f.description} maxLength={1000} rows={2} onChange={e => setF({ ...f, description: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

interface CompRow { key: string; resourceId: number | null; label: string | null; componentType: string; consumption: string; note: string; sourceConsumption: number | null; wastagePct: string }
let seq = 0;
const toRow = (c: NormComponentDto): CompRow => ({ key: `c${++seq}`, resourceId: c.resourceId, label: `${c.resourceCode} – ${c.resourceName} (${c.uomText})`,
  componentType: c.componentType, consumption: String(c.consumption), note: c.note ?? '', sourceConsumption: c.sourceConsumption,
  wastagePct: c.wastagePct == null ? '' : String(c.wastagePct) });
const typeFor = (r: ResourceDto) => (r.resourceType === 'LABOR' ? 'LABOR' : r.resourceType === 'EQUIPMENT' ? 'EQUIPMENT' : 'MATERIAL');

/** View / edit one norm with its components (vật liệu, nhân công, máy). Read-only when the book is a published official book. */
export function NormDialog({ open, setId, normId, editable, onClose, onSaved }: {
  open: boolean; setId: number; normId: number | null; editable: boolean; onClose: () => void; onSaved: () => void;
}) {
  const q = useQuery({ queryKey: ['est-norm', normId], enabled: open && normId != null, queryFn: () => estLibraryApi.norm(normId!) });
  const [f, setF] = useState({ normCode: '', workName: '', uomText: '', chapter: '', workContent: '', techNote: '' });
  const [rows, setRows] = useState<CompRow[]>([]);
  const [fe, setFe] = useState<Record<string, string>>({});
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const [confirmDel, setConfirmDel] = useState(false);
  const load = (n: NormDto | null) => {
    setF({ normCode: n?.normCode ?? '', workName: n?.workName ?? '', uomText: n?.uomText ?? '', chapter: n?.chapter ?? '', workContent: n?.workContent ?? '', techNote: n?.techNote ?? '' });
    setRows(n ? n.components.map(toRow) : []); setFe({}); setErr(undefined); setConfirmDel(false);
  };
  useEffect(() => { if (open && normId == null) load(null); }, [open, normId]);
  useEffect(() => { if (open && q.data) load(q.data); }, [open, q.data]);
  const canEdit = editable && (normId == null || q.data?.editable !== false);
  const save = async () => {
    const comps = [];
    for (const [i, r] of rows.entries()) {
      const c = numOrNull(r.consumption);
      if (!r.resourceId) { setErr(`Dòng hao phí ${i + 1}: chọn tài nguyên.`); return; }
      if (c == null || Number.isNaN(c) || c < 0) { setErr(`Dòng hao phí ${i + 1}: hao phí phải là số không âm.`); return; }
      // D4-01: material wastage rate declared by the enterprise – empty = none, never prefilled
      let w: number | null = null;
      if (r.wastagePct.trim()) {
        if (r.componentType !== 'MATERIAL') { setErr(`Dòng hao phí ${i + 1}: tỷ lệ hao hụt chỉ áp dụng cho vật liệu.`); return; }
        w = numOrNull(r.wastagePct);
        if (w == null || Number.isNaN(w) || w < 0 || w > 100) { setErr(`Dòng hao phí ${i + 1}: tỷ lệ hao hụt từ 0 đến 100%.`); return; }
      }
      comps.push({ resourceId: r.resourceId, componentType: r.componentType, consumption: c, note: toNull(r.note), ...(w != null ? { wastagePct: w } : {}) });
    }
    const input: NormInput = { normCode: f.normCode.trim(), workName: f.workName.trim(), uomText: f.uomText.trim(), chapter: toNull(f.chapter), workContent: toNull(f.workContent),
      techNote: toNull(f.techNote), components: comps };
    setBusy(true); setErr(undefined); setFe({});
    try {
      if (normId == null) await estLibraryApi.createNorm(setId, input); else await estLibraryApi.updateNorm(normId, input);
      toast.success('Đã lưu định mức.'); onSaved(); onClose();
    } catch (e) { if (e instanceof HttpError) setFe(e.fieldErrors); setErr(errText(e)); } finally { setBusy(false); }
  };
  const del = async () => {
    if (normId == null) return;
    if (!confirmDel) { setConfirmDel(true); return; }
    setBusy(true);
    try { await estLibraryApi.deleteNorm(normId); toast.success('Đã xóa định mức.'); onSaved(); onClose(); } catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  const set = (k: string, patch: Partial<CompRow>) => setRows(rs => rs.map(r => (r.key === k ? { ...r, ...patch } : r)));
  const inherited = q.data?.sourceNormId != null;
  return (
    <Modal open={open} onClose={() => !busy && onClose()} size="xl" title={normId == null ? 'Thêm định mức' : `Định mức ${q.data?.normCode ?? ''}`}
      description={inherited ? `Kế thừa từ bộ ${q.data?.sourceSetCode}. Cột “Gốc” là hao phí của định mức gốc.` : undefined}
      footer={canEdit ? <>
        {normId != null && <Button variant="danger" className="mr-auto" onClick={del} disabled={busy}>{confirmDel ? 'Bấm lần nữa để xóa' : 'Xóa'}</Button>}
        <Button variant="secondary" onClick={onClose} disabled={busy}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>
        : <Button variant="secondary" onClick={onClose}>Đóng</Button>}>
      {normId != null && q.isLoading ? <PageLoader /> : (
        <div className="grid gap-4">
          {err && <Alert tone="danger">{err}</Alert>}
          {!canEdit && <Alert tone="info">Bộ định mức đã phát hành của Nhà nước / địa phương – chỉ xem. Muốn điều chỉnh, tạo bộ doanh nghiệp kế thừa bộ này.</Alert>}
          <div className="grid gap-4 sm:grid-cols-4">
            <Field label="Mã hiệu" required error={fe.normCode}><Input value={f.normCode} readOnly={!canEdit} maxLength={50} onChange={e => setF({ ...f, normCode: e.target.value })} /></Field>
            <Field label="Tên công tác" required error={fe.workName} className="sm:col-span-2"><Input value={f.workName} readOnly={!canEdit} maxLength={1000} onChange={e => setF({ ...f, workName: e.target.value })} /></Field>
            <Field label="Đơn vị" required error={fe.uomText}><Input value={f.uomText} readOnly={!canEdit} maxLength={50} onChange={e => setF({ ...f, uomText: e.target.value })} /></Field>
            <Field label="Chương / nhóm" error={fe.chapter} className="sm:col-span-2"><Input value={f.chapter} readOnly={!canEdit} maxLength={300} onChange={e => setF({ ...f, chapter: e.target.value })} /></Field>
            <Field label="Ghi chú kỹ thuật" error={fe.techNote} className="sm:col-span-2"><Input value={f.techNote} readOnly={!canEdit} maxLength={1000} onChange={e => setF({ ...f, techNote: e.target.value })} /></Field>
            <Field label="Thành phần công việc" error={fe.workContent} className="sm:col-span-4"><Textarea value={f.workContent} readOnly={!canEdit} rows={2} maxLength={4000} onChange={e => setF({ ...f, workContent: e.target.value })} /></Field>
          </div>
          <div className="overflow-x-auto">
            <table className="w-full min-w-[720px] text-sm">
              <caption className="sr-only">Hao phí tài nguyên của định mức</caption>
              <thead><tr className="border-b border-line text-left text-ink-muted">
                <th scope="col" className="px-2 py-1 font-medium">Thành phần</th><th scope="col" className="px-2 py-1 font-medium">Tài nguyên</th>
                <th scope="col" className="px-2 py-1 text-right font-medium">Hao phí</th>{inherited && <th scope="col" className="px-2 py-1 text-right font-medium">Gốc</th>}
                <th scope="col" className="px-2 py-1 text-right font-medium" title="Tỷ lệ hao hụt vật liệu do doanh nghiệp khai báo">Hao hụt %</th>
                <th scope="col" className="px-2 py-1 font-medium">Ghi chú</th>{canEdit && <th scope="col" className="px-2 py-1"><span className="sr-only">Xóa</span></th>}</tr></thead>
              <tbody>{rows.map((r, i) => (
                <tr key={r.key} className="border-b border-line align-top">
                  <td className="px-2 py-1 w-36">{canEdit ? <Select aria-label={`Thành phần dòng ${i + 1}`} value={r.componentType} onChange={e => set(r.key, { componentType: e.target.value })}>
                    {Object.entries(componentType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select> : componentType[r.componentType]}</td>
                  <td className="px-2 py-1">{canEdit ? <ResourcePicker value={r.resourceId} valueLabel={r.label} placeholder="Chọn tài nguyên…"
                    onChange={(id, label, item) => set(r.key, { resourceId: id, label, ...(item ? { componentType: typeFor(item.extra as ResourceDto) } : {}) })} /> : r.label}</td>
                  <td className="px-2 py-1 w-32 text-right">{canEdit ? <Input aria-label={`Hao phí dòng ${i + 1}`} inputMode="decimal" className="text-right" value={r.consumption}
                    onChange={e => set(r.key, { consumption: e.target.value })} /> : <span className="tabular-nums">{fmtNumber(Number(r.consumption))}</span>}</td>
                  {inherited && <td className={`px-2 py-1 text-right tabular-nums ${r.sourceConsumption != null && r.sourceConsumption !== Number(r.consumption) ? 'text-warning font-medium' : 'text-ink-muted'}`}>
                    {r.sourceConsumption == null ? 'mới' : fmtNumber(r.sourceConsumption)}</td>}
                  <td className="px-2 py-1 w-24 text-right">{r.componentType !== 'MATERIAL' ? <span className="text-ink-muted">—</span>
                    : canEdit ? <Input aria-label={`Hao hụt dòng ${i + 1}`} inputMode="decimal" className="text-right" value={r.wastagePct} placeholder="—"
                      onChange={e => set(r.key, { wastagePct: e.target.value })} /> : <span className="tabular-nums">{r.wastagePct ? fmtNumber(Number(r.wastagePct)) : '—'}</span>}
                    {fe[`components[${i}].wastagePct`] && <p className="text-xs text-danger" role="alert">{fe[`components[${i}].wastagePct`]}</p>}</td>
                  <td className="px-2 py-1">{canEdit ? <Input aria-label={`Ghi chú dòng ${i + 1}`} value={r.note} maxLength={300} onChange={e => set(r.key, { note: e.target.value })} /> : r.note}</td>
                  {canEdit && <td className="px-2 py-1"><IconButton label={`Xóa dòng ${i + 1}`} onClick={() => setRows(rs => rs.filter(x => x.key !== r.key))}><Trash2 className="h-4 w-4" /></IconButton></td>}
                </tr>))}
                {rows.length === 0 && <tr><td colSpan={6} className="px-2 py-3 text-center text-ink-muted">Chưa có hao phí.</td></tr>}</tbody>
            </table>
          </div>
          {canEdit && <div><Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} disabled={rows.length >= 200}
            onClick={() => setRows(rs => [...rs, { key: `c${++seq}`, resourceId: null, label: null, componentType: 'MATERIAL', consumption: '', note: '', sourceConsumption: null, wastagePct: '' }])}>Thêm hao phí</Button></div>}
        </div>
      )}
    </Modal>
  );
}
