import { useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { BookPlus, Search, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Field, IconButton, Input, Modal, PageLoader, Select, cx, toast } from '../../design-system';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { useCan } from '../../hooks/usePermission';
import { analysisApi } from '../../services/estimationApi';
import { estLibraryApi } from '../../services/estLibraryApi';
import { HttpError } from '../../services/http';
import type { AnalysisSaveResult } from '../../types/estimation';
import type { NormHit, ResourceDto } from '../../types/estLibrary';
import { P } from '../../types/permissions';
import { fmtNumber } from '../../utils/format';
import { componentType } from '../../utils/labels';
import { adjusted, fromDraft, fromSaved, gross, preview, toInput, txt, type AnalysisLine, type Coefs } from './analysisModel';
import { parseSheetNumber } from './sheetModel';

const coefText = (v: number) => txt(v);

/**
 * Phân tích đơn giá of one BOQ line (docs/19 §5.6): components from a norm or picked resources, price from the BOQ's price books (resolved on the
 * server) or typed with a reason, consumption adjusted with a reason, coefficients per element. Saved with the sheet's content revision; the line's
 * unit price then comes from the analysis. No component = back to a typed unit price.
 */
export function AnalysisDialog({ boqId, itemId, open, baseRevision, readOnly, currencyCode, onClose, onSaved }: {
  boqId: number; itemId: number | null; open: boolean; baseRevision: number; readOnly: boolean; currencyCode: string; onClose: () => void;
  onSaved: (r: AnalysisSaveResult) => void;
}) {
  const canLibrary = useCan(P.est.libraryManage);
  const q = useQuery({ queryKey: ['analysis', boqId, itemId], queryFn: () => analysisApi.get(boqId, itemId!), enabled: open && itemId != null, gcTime: 0 });
  const [lines, setLines] = useState<AnalysisLine[] | null>(null);
  const [coefs, setCoefs] = useState<Coefs>({ material: '1', labor: '1', equipment: '1' });
  const [norm, setNorm] = useState<{ id: number | null; label: string | null }>({ id: null, label: null });
  const [loadedFor, setLoadedFor] = useState<unknown>(null);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const [normQ, setNormQ] = useState('');
  const [normHits, setNormHits] = useState<NormHit[] | null>(null);
  const [resQ, setResQ] = useState('');
  const [resHits, setResHits] = useState<ResourceDto[] | null>(null);
  const [warn, setWarn] = useState<string | null>(null);
  const [confirmClear, setConfirmClear] = useState(false);
  const [asNorm, setAsNorm] = useState(false);
  if (q.data && loadedFor !== q.data) { // render-phase sync when the analysis (re)loads
    setLoadedFor(q.data);
    setErrs({}); setWarn(null); setNormHits(null); setResHits(null);
    setLines(q.data.components.map(fromSaved));
    setCoefs({ material: coefText(q.data.coefMaterial), labor: coefText(q.data.coefLabor), equipment: coefText(q.data.coefEquipment) });
    setNorm({ id: q.data.normId, label: q.data.normCode ? `${q.data.normCode} (${q.data.normSetCode})` : null });
  }
  const a = q.data;
  const editable = !readOnly && !!a?.editable;
  const cost = useMemo(() => preview(lines ?? [], coefs), [lines, coefs]);
  const set = (i: number, patch: Partial<AnalysisLine>) => setLines(ls => ls!.map((l, k) => (k === i ? { ...l, ...patch } : l)));

  const searchNorms = async () => {
    if (normQ.trim().length < 2) { setErrs({ norm: 'Nhập ít nhất 2 ký tự (mã hoặc tên công tác).' }); return; }
    try { setErrs({}); setNormHits(await estLibraryApi.search(normQ.trim(), [], false, 20)); } catch (e) { toast.error(e); }
  };
  const pickNorm = async (h: NormHit) => {
    try {
      const d = await analysisApi.fromNorm(boqId, itemId!, h.normId);
      setLines(d.components.map(fromDraft));
      setNorm({ id: d.normId, label: `${d.normCode} (${d.normSetCode})` });
      setNormHits(null); setErrs({});
      setWarn([d.uomDiffers ? `Đơn vị định mức (${d.normUom}) khác đơn vị của dòng (${d.itemUom ?? '—'}) – hao phí đã quy đổi theo hệ số ${fmtNumber(d.uomFactor ?? 1)}, kiểm tra lại.` : null,
        d.missingPrices ? `${d.missingPrices} tài nguyên chưa có giá trong các bộ giá áp dụng – nhập giá tay kèm lý do hoặc thêm bộ giá.` : null].filter(Boolean).join(' ') || null);
    } catch (e) { if (e instanceof HttpError) setErrs({ _: e.message }); else toast.error(e); }
  };
  const searchResources = async () => {
    try { setResHits((await estLibraryApi.resources({ search: resQ.trim() || undefined, pageSize: 20, active: true })).items); } catch (e) { toast.error(e); }
  };
  const pickResource = async (r: ResourceDto) => {
    if (lines?.some(l => l.resourceId === r.id)) { toast.error('Tài nguyên đã có trong phân tích.'); return; }
    try {
      const [d] = await analysisApi.resourcePrices(boqId, [r.id]);
      if (d) setLines(ls => [...(ls ?? []), fromDraft(d)]);
      setResHits(null); setResQ('');
    } catch (e) { toast.error(e); }
  };

  const save = async (clear = false) => {
    if (!lines || itemId == null || !a) return;
    const built = toInput(clear ? [] : lines);
    const coefErr: Record<string, string> = {};
    const coefNum = (s: string, f: string) => {
      const v = parseSheetNumber(s);
      if (v === null || v === '' || v.startsWith('-')) { coefErr[f] = 'Hệ số từ 0 đến 99.999.'; return 1; }
      return Number(v);
    };
    const body = {
      baseRevision, normId: clear ? null : norm.id, coefMaterial: coefNum(coefs.material, 'coefMaterial'), coefLabor: coefNum(coefs.labor, 'coefLabor'),
      coefEquipment: coefNum(coefs.equipment, 'coefEquipment'), components: built.components,
    };
    const all = { ...built.errors, ...coefErr };
    if (Object.keys(all).length) { setErrs({ ...all, _: Object.values(all)[0] }); return; }
    setBusy(true); setErrs({});
    try {
      const r = await analysisApi.save(boqId, itemId, body);
      onSaved(r);
      toast.success(r.analysis.components.length ? `Đã lưu phân tích – đơn giá ${fmtNumber(r.row.unitPrice)}.` : 'Đã bỏ phân tích – đơn giá nhập tay.');
      onClose();
    } catch (e) {
      if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.status === 409 ? 'Bảng dự toán vừa được người khác thay đổi – đóng lại và tải lại bảng trước khi lưu.' : e.message });
      else toast.error(e);
    } finally { setBusy(false); }
  };

  const cell = 'h-8 w-full rounded border border-line bg-surface px-1.5 text-sm outline-none focus:border-primary focus:ring-2 focus:ring-primary/30 disabled:bg-slate-50';
  const err = (i: number, f: string) => errs[`components[${i}].${f}`];
  const saved = (a?.components.length ?? 0) > 0;
  return (
    <Modal open={open} onClose={onClose} size="xl" title={a ? `Phân tích đơn giá · ${a.itemNo} ${a.description}` : 'Phân tích đơn giá'}
      description="Đơn giá = Σ(hao phí × giá) theo vật liệu, nhân công, máy, nhân hệ số, làm tròn 4 chữ số. Giá “Bộ giá” do máy chủ lấy từ các bộ giá áp dụng cho BOQ theo thứ tự ưu tiên; giá nhập tay cần lý do."
      footer={<>
        <span className="mr-auto text-sm" aria-live="polite">Đơn giá (tạm tính): <b className="tabular-nums">{fmtNumber(cost.unitPrice)}</b> {currencyCode}/{a?.uomCode ?? ''}</span>
        {editable && saved && <Button variant="ghost" onClick={() => setConfirmClear(true)}>Bỏ phân tích</Button>}
        {saved && canLibrary && <Button variant="secondary" icon={<BookPlus className="h-4 w-4" />} onClick={() => setAsNorm(true)}>Lưu thành định mức</Button>}
        <Button variant="secondary" onClick={onClose}>{editable ? 'Hủy' : 'Đóng'}</Button>
        {editable && <Button loading={busy} onClick={() => void save()} disabled={!lines}>Lưu phân tích</Button>}
      </>}>
      {q.isLoading || !lines || !a ? <PageLoader /> : (
        <>
          {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
          {warn && <Alert tone="warning" className="mb-3">{warn}</Alert>}
          {!editable && <Alert tone="info" className="mb-3">Phiên bản đã duyệt/khóa hoặc bạn không có quyền sửa – chỉ xem.</Alert>}
          <div className="mb-3 flex flex-wrap items-center gap-2 text-sm">
            <span className="text-ink-muted">Khối lượng {fmtNumber(a.quantity)} {a.uomCode ?? ''}</span>
            {norm.label ? <Badge tone="info">Định mức {norm.label}</Badge> : a.normId ? <Badge tone="warning">Định mức gốc không còn</Badge> : <Badge tone="neutral">Không theo định mức</Badge>}
            {a.priceSource === 'ANALYSIS' && <Badge tone="success">Đơn giá đang lấy từ phân tích</Badge>}
          </div>
          {editable && <div className="mb-3 grid gap-3 lg:grid-cols-2">
            <div>
              <Field label="Lấy từ định mức" error={errs.norm} hint="Tìm theo mã hoặc tên công tác trong các bộ định mức đã phát hành. Chọn sẽ thay toàn bộ hao phí đang có.">
                <div className="flex gap-2">
                  <Input value={normQ} onChange={e => setNormQ(e.target.value)} onKeyDown={e => { if (e.key === 'Enter') { e.preventDefault(); void searchNorms(); } }} placeholder="VD: AF.11111 hoặc bê tông móng" />
                  <Button variant="secondary" icon={<Search className="h-4 w-4" />} onClick={() => void searchNorms()}>Tìm</Button>
                </div>
              </Field>
              {normHits && <ul className="mt-2 max-h-48 overflow-auto rounded border border-line text-sm" aria-label="Kết quả tìm định mức">
                {normHits.length === 0 && <li className="p-2 text-ink-muted">Không tìm thấy định mức.</li>}
                {normHits.map(h => <li key={h.normId}><button type="button" className="w-full px-2 py-1.5 text-left hover:bg-primary-soft focus-visible:bg-primary-soft focus-visible:outline-none" onClick={() => void pickNorm(h)}>
                  <span className="font-mono text-xs">{h.normCode}</span> {h.workName} <span className="text-xs text-ink-muted">· {h.uomText} · {h.setCode}</span></button></li>)}
              </ul>}
            </div>
            <div>
              <Field label="Thêm tài nguyên" hint="Giá lấy theo các bộ giá áp dụng cho BOQ; không có giá thì nhập tay kèm lý do.">
                <div className="flex gap-2">
                  <Input value={resQ} onChange={e => setResQ(e.target.value)} onKeyDown={e => { if (e.key === 'Enter') { e.preventDefault(); void searchResources(); } }} placeholder="Mã hoặc tên tài nguyên" />
                  <Button variant="secondary" icon={<Search className="h-4 w-4" />} onClick={() => void searchResources()}>Tìm</Button>
                </div>
              </Field>
              {resHits && <ul className="mt-2 max-h-48 overflow-auto rounded border border-line text-sm" aria-label="Kết quả tìm tài nguyên">
                {resHits.length === 0 && <li className="p-2 text-ink-muted">Không tìm thấy tài nguyên.</li>}
                {resHits.map(r => <li key={r.id}><button type="button" className="w-full px-2 py-1.5 text-left hover:bg-primary-soft focus-visible:bg-primary-soft focus-visible:outline-none" onClick={() => void pickResource(r)}>
                  <span className="font-mono text-xs">{r.resourceCode}</span> {r.resourceName} <span className="text-xs text-ink-muted">· {r.uomText}</span></button></li>)}
              </ul>}
            </div>
          </div>}
          <div className="overflow-x-auto">
            <table className="w-full min-w-[980px] text-left text-sm">
              <caption className="sr-only">Hao phí của phân tích đơn giá</caption>
              <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
                <th className="px-1 py-2">Loại</th><th className="px-1 py-2">Tài nguyên</th><th className="px-1 py-2">ĐVT</th>
                <th className="px-1 py-2 text-right">Định mức</th><th className="px-1 py-2 text-right">Hao phí</th><th className="px-1 py-2 text-right" title="Tỷ lệ hao hụt vật liệu do doanh nghiệp khai báo">Hao hụt %</th><th className="px-1 py-2">Nguồn giá</th>
                <th className="px-1 py-2 text-right">Đơn giá</th><th className="px-1 py-2 text-right">Thành tiền</th><th className="px-1 py-2">Lý do</th>
                {editable && <th className="px-1 py-2"><span className="sr-only">Xóa</span></th>}
              </tr></thead>
              <tbody className="divide-y divide-line">{lines.map((l, i) => {
                const adj = adjusted(l);
                const amount = gross(l) * (Number(parseSheetNumber(l.unitPrice)) || 0);
                return (
                  <tr key={l.k}>
                    <td className="px-1 py-1 text-xs">{componentType[l.componentType] ?? l.componentType}</td>
                    <td className="px-1 py-1"><span className="font-mono text-xs">{l.resourceCode}</span> {l.resourceName}</td>
                    <td className="px-1 py-1 text-xs">{l.uomText}</td>
                    <td className="px-1 py-1 text-right tabular-nums text-ink-muted">{l.normConsumption == null ? '—' : fmtNumber(l.normConsumption)}</td>
                    <td className="w-28 px-1 py-1"><input aria-label={`Hao phí ${l.resourceName}`} disabled={!editable} value={l.consumption} inputMode="decimal"
                      onChange={e => set(i, { consumption: e.target.value })} aria-invalid={!!err(i, 'consumption') || undefined}
                      className={cx(cell, 'text-right tabular-nums', (err(i, 'consumption')) && 'border-danger', adj && 'bg-amber-50')} /></td>
                    <td className="w-20 px-1 py-1">{l.componentType === 'MATERIAL'
                      ? <><input aria-label={`Hao hụt ${l.resourceName}`} disabled={!editable} value={l.wastagePct} inputMode="decimal" placeholder="0"
                          onChange={e => set(i, { wastagePct: e.target.value })} aria-invalid={!!err(i, 'wastagePct') || undefined}
                          className={cx(cell, 'text-right tabular-nums', err(i, 'wastagePct') && 'border-danger')} />
                        {err(i, 'wastagePct') && <p className="text-xs text-danger" role="alert">{err(i, 'wastagePct')}</p>}</>
                      : <span className="block text-right text-ink-muted">—</span>}</td>
                    <td className="w-32 px-1 py-1"><Select aria-label={`Nguồn giá ${l.resourceName}`} disabled={!editable} className="h-8 text-sm" value={l.priceMode}
                      onChange={e => set(i, { priceMode: e.target.value as AnalysisLine['priceMode'], unitPrice: e.target.value === 'MANUAL' ? l.unitPrice : (l.priceMissing ? '' : l.unitPrice) })}>
                      <option value="PRICESET">Bộ giá</option><option value="MANUAL">Nhập tay</option></Select></td>
                    <td className="w-32 px-1 py-1 text-right">
                      {l.priceMode === 'MANUAL'
                        ? <input aria-label={`Đơn giá ${l.resourceName}`} disabled={!editable} value={l.unitPrice} inputMode="decimal" onChange={e => set(i, { unitPrice: e.target.value })}
                            aria-invalid={!!err(i, 'unitPrice') || undefined} className={cx(cell, 'text-right tabular-nums', err(i, 'unitPrice') && 'border-danger')} />
                        : l.priceMissing ? <span className="text-xs text-danger" role="alert">Không có giá</span>
                          : <span className="tabular-nums" title={l.priceSetCode ? `Bộ giá ${l.priceSetCode}` : undefined}>{fmtNumber(Number(parseSheetNumber(l.unitPrice)) || 0)}
                            {l.priceSetCode && <span className="block text-[11px] text-ink-muted">{l.priceSetCode}</span>}</span>}
                    </td>
                    <td className="px-1 py-1 text-right tabular-nums">{fmtNumber(amount)}</td>
                    <td className="min-w-[180px] px-1 py-1">
                      {l.priceMode === 'MANUAL' && <input aria-label={`Lý do giá nhập tay ${l.resourceName}`} disabled={!editable} value={l.manualReason} placeholder="Lý do giá nhập tay"
                        onChange={e => set(i, { manualReason: e.target.value })} aria-invalid={!!err(i, 'manualReason') || undefined} className={cx(cell, err(i, 'manualReason') && 'border-danger')} />}
                      {adj && <input aria-label={`Lý do điều chỉnh hao phí ${l.resourceName}`} disabled={!editable} value={l.adjustReason} placeholder="Lý do điều chỉnh hao phí / hao hụt"
                        onChange={e => set(i, { adjustReason: e.target.value })} aria-invalid={!!err(i, 'adjustReason') || undefined} className={cx(cell, 'mt-1', err(i, 'adjustReason') && 'border-danger')} />}
                      {(err(i, 'priceMode') || err(i, 'resourceId') || err(i, 'componentType')) && <p className="text-xs text-danger" role="alert">{err(i, 'priceMode') ?? err(i, 'resourceId') ?? err(i, 'componentType')}</p>}
                    </td>
                    {editable && <td className="px-1 py-1"><IconButton label={`Xóa hao phí ${l.resourceName}`} onClick={() => setLines(ls => ls!.filter((_, k) => k !== i))}><Trash2 className="h-4 w-4" /></IconButton></td>}
                  </tr>);
              })}</tbody>
            </table>
          </div>
          {lines.length === 0 && <p className="py-4 text-center text-sm text-ink-muted">Chưa có hao phí – đơn giá của dòng đang nhập tay. Lấy từ định mức hoặc thêm tài nguyên.</p>}
          <div className="mt-3 grid gap-3 sm:grid-cols-3">
            {([['material', 'coefMaterial', 'Hệ số vật liệu'], ['labor', 'coefLabor', 'Hệ số nhân công'], ['equipment', 'coefEquipment', 'Hệ số máy']] as const).map(([k, f, label]) => (
              <Field key={k} label={label} error={errs[f]}>
                <Input value={coefs[k]} disabled={!editable} inputMode="decimal" onChange={e => setCoefs(c => ({ ...c, [k]: e.target.value }))} />
              </Field>))}
          </div>
          <dl className="mt-3 grid grid-cols-2 gap-1 rounded-lg bg-slate-50 p-3 text-sm sm:grid-cols-4">
            <div><dt className="text-ink-muted">Vật liệu</dt><dd className="tabular-nums">{fmtNumber(cost.material)}</dd></div>
            <div><dt className="text-ink-muted">Nhân công</dt><dd className="tabular-nums">{fmtNumber(cost.labor)}</dd></div>
            <div><dt className="text-ink-muted">Máy thi công</dt><dd className="tabular-nums">{fmtNumber(cost.equipment)}</dd></div>
            <div><dt className="font-semibold">Đơn giá</dt><dd className="font-semibold tabular-nums">{fmtNumber(cost.unitPrice)}</dd></div>
          </dl>
          {errs.components && <p className="mt-2 text-sm text-danger" role="alert">{errs.components}</p>}
        </>
      )}
      <ConfirmDialog open={confirmClear} onClose={() => setConfirmClear(false)} title="Bỏ phân tích đơn giá"
        message="Xóa toàn bộ hao phí của dòng. Dòng giữ đơn giá hiện tại và chuyển về đơn giá nhập tay." confirmLabel="Bỏ phân tích" tone="danger"
        onConfirm={async () => { setConfirmClear(false); await save(true); }} />
      {asNorm && a && <SaveAsNormDialog boqId={boqId} itemId={a.boqItemId} defaultName={a.description} onClose={() => setAsNorm(false)} />}
    </Modal>
  );
}

function SaveAsNormDialog({ boqId, itemId, defaultName, onClose }: { boqId: number; itemId: number; defaultName: string; onClose: () => void }) {
  const sets = useQuery({ queryKey: ['norm-sets-editable'], queryFn: () => estLibraryApi.normSets({ pageSize: 200 }) });
  const editable = (sets.data?.items ?? []).filter(s => s.editable && (s.sourceType === 'ENTERPRISE' || s.sourceType === 'PROJECT'));
  const [f, setF] = useState({ normSetId: '', normCode: '', workName: defaultName, chapter: '' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const save = async () => {
    setBusy(true); setErrs({});
    try {
      const n = await analysisApi.saveAsNorm(boqId, itemId, { normSetId: Number(f.normSetId), normCode: f.normCode.trim(), workName: f.workName.trim() || null, chapter: f.chapter.trim() || null });
      toast.success(`Đã lưu định mức ${n.normCode} vào bộ ${n.setCode}.`); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open onClose={onClose} size="md" title="Lưu phân tích thành định mức" description="Hao phí đã lưu của dòng được ghi thành một định mức trong bộ định mức doanh nghiệp/dự án đang soạn."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} disabled={!f.normSetId || !f.normCode.trim()} onClick={save}>Lưu định mức</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      {sets.data && editable.length === 0 && <Alert tone="info" className="mb-3">Chưa có bộ định mức doanh nghiệp/dự án nào đang soạn – tạo trong Thư viện định mức trước.</Alert>}
      <div className="grid gap-3">
        <Field label="Bộ định mức" required error={errs.normSetId}><Select value={f.normSetId} onChange={e => setF({ ...f, normSetId: e.target.value })}>
          <option value="">— Chọn —</option>{editable.map(s => <option key={s.id} value={s.id}>{s.setCode} – {s.setName}</option>)}</Select></Field>
        <Field label="Mã định mức" required error={errs.normCode}><Input value={f.normCode} onChange={e => setF({ ...f, normCode: e.target.value })} /></Field>
        <Field label="Tên công tác" error={errs.workName}><Input value={f.workName} onChange={e => setF({ ...f, workName: e.target.value })} /></Field>
        <Field label="Chương" error={errs.chapter}><Input value={f.chapter} onChange={e => setF({ ...f, chapter: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}
