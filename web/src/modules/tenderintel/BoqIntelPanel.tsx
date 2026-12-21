import { useEffect, useRef, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { FileSpreadsheet, FileUp, ListChecks } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, ErrorState, Field, Modal, PageLoader, Select, toast } from '../../design-system';
import { useCan } from '../../hooks/usePermission';
import { documentApi } from '../../services/api';
import { tenderIntelApi } from '../../services/tenderIntelApi';
import type { BoqDetail } from '../../types/commercial';
import type { BoqImportPreviewDto } from '../../types/tenderintel';
import { P } from '../../types/permissions';
import { fmtMoney, fmtNumber, fmtPercent } from '../../utils/format';
import { boqIssue, components, gapSeverity, itemTypes } from './labels';

const SHEET = ['.xlsx', '.csv'];
const isSheet = (name: string | null) => !!name && SHEET.some(x => name.toLowerCase().endsWith(x));
const errMsg = (e: unknown) => (e instanceof Error ? e.message : String(e));

/** Where a BOQ's source files live: the tender package or the project it belongs to (the server checks the same link). */
function owner(b: BoqDetail) {
  return b.tenderPackageId ? { entityName: 'tnd.TenderPackage', entityId: b.tenderPackageId } : { entityName: 'prj.Project', entityId: b.projectId! };
}

/** Rule-based checks on a BOQ (missing unit/quantity/price, duplicates, cost codes) with price ranges from approved history. Read-only: nothing is changed. */
export function BoqCheckCard({ boqId }: { boqId: number }) {
  const [run, setRun] = useState(false);
  const q = useQuery({ queryKey: ['boq-analysis', boqId], queryFn: () => tenderIntelApi.boqAnalysis(boqId), enabled: run });
  return (
    <Card>
      <CardHeader title="Kiểm tra BOQ"
        subtitle="Phát hiện dòng thiếu đơn vị, khối lượng, đơn giá, trùng số hiệu; so đơn giá với lịch sử đã duyệt. Gợi ý chỉ để tham khảo – hệ thống không tự áp đơn giá."
        actions={<Button size="sm" variant="secondary" icon={<ListChecks className="h-4 w-4" />} loading={q.isFetching} onClick={() => (run ? q.refetch() : setRun(true))}>{run ? 'Kiểm tra lại' : 'Kiểm tra'}</Button>} />
      {run && (q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : q.data && (
        <CardBody className="space-y-4">
          <div className="grid gap-3 text-sm sm:grid-cols-4">
            <div><p className="text-xs text-ink-muted">Dòng công việc</p><p className="font-semibold tabular-nums">{fmtNumber(q.data.items)}</p></div>
            <div><p className="text-xs text-ink-muted">Hạng mục</p><p className="font-semibold tabular-nums">{fmtNumber(q.data.sections)}</p></div>
            <div><p className="text-xs text-ink-muted">Thành tiền</p><p className="font-semibold tabular-nums">{fmtMoney(q.data.totalAmount)}</p></div>
            <div><p className="text-xs text-ink-muted">Vấn đề</p><p className={`font-semibold tabular-nums ${q.data.issues.length ? 'text-danger' : 'text-success'}`}>{q.data.issues.length}</p></div>
          </div>
          {q.data.issues.length === 0 ? <Alert tone="success">Không phát hiện vấn đề dữ liệu.</Alert> : (
            <ul className="divide-y divide-line rounded-lg border border-line text-sm" aria-label="Vấn đề BOQ">
              {q.data.issues.map((i, k) => (
                <li key={k} className="flex flex-wrap items-center gap-2 px-3 py-2">
                  <Badge tone={gapSeverity[i.severity].tone}>{boqIssue[i.code] ?? i.code}</Badge>
                  <span className="font-mono text-xs">{i.itemNo}</span><span className="min-w-0 flex-1">{i.message}</span>
                </li>))}
            </ul>)}
          {q.data.unitHints.length > 0 && (
            <div>
              <p className="text-sm font-medium">Gợi ý đơn vị (cần người xác nhận khi sửa dòng)</p>
              <ul className="mt-1 list-disc space-y-1 pl-5 text-sm">{q.data.unitHints.map(h => <li key={h.itemId}><span className="font-mono text-xs">{h.itemNo}</span>: {h.uomCode} – {h.reason}</li>)}</ul>
            </div>)}
          {q.data.priceHints.length > 0 && (
            <div className="overflow-x-auto">
              <table className="w-full min-w-[640px] text-left text-sm">
                <caption className="pb-1 text-left text-sm font-medium">Đơn giá so với lịch sử</caption>
                <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
                  <th className="px-3 py-2">Số hiệu</th><th className="px-3 py-2 text-right">Đơn giá hiện tại</th><th className="px-3 py-2 text-right">Thấp</th><th className="px-3 py-2 text-right">Trung vị</th>
                  <th className="px-3 py-2 text-right">Cao</th><th className="px-3 py-2 text-right">Mẫu</th><th className="px-3 py-2 text-right">Lệch</th><th className="px-3 py-2">Nguồn</th></tr></thead>
                <tbody className="divide-y divide-line">{q.data.priceHints.map(h => (
                  <tr key={h.itemId}>
                    <td className="px-3 py-1.5 font-mono text-xs">{h.itemNo}</td>
                    <td className="px-3 py-1.5 text-right tabular-nums">{fmtNumber(h.currentPrice)}</td>
                    <td className="px-3 py-1.5 text-right tabular-nums">{h.low != null ? fmtNumber(h.low) : '—'}</td>
                    <td className="px-3 py-1.5 text-right tabular-nums">{h.median != null ? fmtNumber(h.median) : '—'}</td>
                    <td className="px-3 py-1.5 text-right tabular-nums">{h.high != null ? fmtNumber(h.high) : '—'}</td>
                    <td className="px-3 py-1.5 text-right tabular-nums">{h.samples}</td>
                    <td className={`px-3 py-1.5 text-right tabular-nums ${h.deviationPct != null && Math.abs(h.deviationPct) >= 25 ? 'text-danger' : ''}`}>{h.deviationPct != null ? fmtPercent(h.deviationPct) : '—'}</td>
                    <td className="px-3 py-1.5 text-xs text-ink-muted">{h.source}</td>
                  </tr>))}</tbody>
              </table>
            </div>)}
          {Object.keys(q.data.byElement).length > 0 && (
            <dl className="grid gap-2 text-sm sm:grid-cols-3" aria-label="Theo nhóm chi phí">
              {Object.entries(q.data.byElement).map(([k, v]) => <div key={k} className="flex justify-between gap-2 rounded-lg bg-slate-50 px-3 py-1.5"><dt className="text-ink-muted">{components[k] ?? k}</dt><dd className="tabular-nums">{fmtMoney(v)}</dd></div>)}
            </dl>)}
          {q.data.notes.length > 0 && <ul className="list-disc space-y-1 pl-5 text-xs text-ink-muted">{q.data.notes.map((n, i) => <li key={i}>{n}</li>)}</ul>}
        </CardBody>))}
    </Card>
  );
}

/** Import BOQ rows from an Excel/CSV file attached to the tender package or project. Rows with problems are shown first; a missing unit must be chosen by a person or the row is skipped. */
export function BoqImportDialog({ boq, open, onClose, onImported }: { boq: BoqDetail; open: boolean; onClose: () => void; onImported: () => void }) {
  const canUpload = useCan(P.doc.upload);
  const o = owner(boq);
  const docs = useQuery({ queryKey: ['boq-import-docs', o.entityName, o.entityId], queryFn: () => documentApi.list({ entityName: o.entityName, entityId: o.entityId, pageSize: 100 }), enabled: open });
  const files = (docs.data?.items ?? []).filter(d => isSheet(d.fileName));
  const [docId, setDocId] = useState('');
  const [sheet, setSheet] = useState<string | null>(null);
  const [preview, setPreview] = useState<BoqImportPreviewDto | null>(null);
  const [units, setUnits] = useState<Record<number, string>>({});
  const [skip, setSkip] = useState<Set<number>>(new Set());
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string>();
  const fileRef = useRef<HTMLInputElement>(null);
  useEffect(() => { if (open) { setPreview(null); setUnits({}); setSkip(new Set()); setErr(undefined); setSheet(null); } }, [open]);
  useEffect(() => { if (open && !docId && files[0]) setDocId(String(files[0].id)); }, [open, docId, files]);

  const load = async (sheetName: string | null) => {
    setBusy(true); setErr(undefined);
    try {
      const p = await tenderIntelApi.boqPreview(boq.id, Number(docId), sheetName);
      setPreview(p); setSheet(p.sheetName);
      setUnits({}); setSkip(new Set());
    } catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  const upload = async (file: File) => {
    if (!isSheet(file.name)) { toast.error('Chỉ nhập BOQ từ tệp Excel (.xlsx) hoặc .csv.'); return; }
    setBusy(true);
    try {
      const f = new FormData();
      f.append('file', file, file.name); f.append('title', `BOQ ${boq.boqNo}`); f.append('category', boq.tenderPackageId ? 'TENDER' : 'TECHNICAL');
      f.append('confidentiality', 'INTERNAL'); f.append('entityName', o.entityName); f.append('entityId', String(o.entityId));
      if (boq.projectId) f.append('projectId', String(boq.projectId));
      const d = await documentApi.upload(f);
      setDocId(String(d.id)); setPreview(null); await docs.refetch(); toast.success('Đã tải tệp.');
    } catch (e) { toast.error(errMsg(e)); } finally { setBusy(false); if (fileRef.current) fileRef.current.value = ''; }
  };
  const needsUnit = (r: BoqImportPreviewDto['rows'][number]) => r.itemType !== 'SECTION' && r.uomId == null;
  // mirrors BoqReading.Importable on the server, with the person's unit choice counted
  const importable = (r: BoqImportPreviewDto['rows'][number]) => r.description.length > 0 && (r.itemType === 'SECTION'
    || ((r.uomId != null || !!units[r.rowNo]) && r.quantity != null && r.quantity >= 0 && (r.unitPrice == null || r.unitPrice >= 0)));
  const ready = preview ? preview.rows.filter(r => !skip.has(r.rowNo) && importable(r)).length : 0;
  const submit = async () => {
    if (!preview) return;
    setBusy(true); setErr(undefined);
    try {
      const choices = Object.fromEntries(Object.entries(units).filter(([, v]) => v).map(([k, v]) => [Number(k), Number(v)]));
      const r = await tenderIntelApi.boqImport(boq.id, preview.documentId, sheet, choices, [...skip]);
      toast.success(`Đã nhập ${r.imported} dòng, ${r.sections} hạng mục${r.skipped ? `; bỏ qua ${r.skipped} dòng (${r.skippedRows.join(', ')})` : ''}.`);
      onImported(); onClose();
    } catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };

  return (
    <Modal open={open} onClose={() => !busy && onClose()} size="lg" title="Nhập BOQ từ Excel"
      description="Đọc tệp gắn với gói thầu/dự án. Đơn vị được nhận dạng theo danh mục; dòng thiếu đơn vị phải chọn đơn vị hoặc bỏ qua – hệ thống không tự đoán khi nhập. Đơn giá trong tệp được giữ nguyên, không lấy giá gợi ý."
      footer={<><Button variant="secondary" onClick={onClose} disabled={busy}>Hủy bỏ</Button>
        {preview ? <Button loading={busy} disabled={ready === 0} onClick={submit}>Nhập {ready} dòng</Button> : <Button loading={busy} disabled={!docId} onClick={() => load(null)}>Đọc tệp</Button>}</>}>
      <div className="space-y-3">
        {docs.isLoading ? <PageLoader /> : files.length === 0 ? <p className="text-sm text-ink-muted">Chưa có tệp Excel/CSV gắn với {boq.tenderPackageId ? 'gói thầu' : 'dự án'} này.</p> : (
          <Field label="Tệp BOQ">
            <Select value={docId} onChange={e => { setDocId(e.target.value); setPreview(null); }}>{files.map(d => <option key={d.id} value={d.id}>{d.documentNo} · {d.fileName}</option>)}</Select>
          </Field>)}
        {canUpload && <>
          <input ref={fileRef} type="file" accept=".xlsx,.csv" className="sr-only" aria-label="Chọn tệp BOQ" onChange={e => e.target.files?.[0] && upload(e.target.files[0])} />
          <Button size="sm" variant="ghost" icon={<FileUp className="h-4 w-4" />} disabled={busy} onClick={() => fileRef.current?.click()}>Tải tệp Excel</Button>
        </>}
        {preview && <>
          {preview.sheets.length > 1 && (
            <Field label="Trang tính"><Select value={sheet ?? ''} onChange={e => load(e.target.value)}>{preview.sheets.map(s => <option key={s} value={s}>{s}</option>)}</Select></Field>)}
          <Alert tone={preview.withIssues ? 'warning' : 'success'}>
            {preview.rows.length} dòng đọc được · {preview.importable} dòng nhập được ngay · {preview.withIssues} dòng có vấn đề.
          </Alert>
          {preview.notes.length > 0 && <ul className="list-disc space-y-1 pl-5 text-xs text-ink-muted">{preview.notes.map((n, i) => <li key={i}>{n}</li>)}</ul>}
          <div className="max-h-[50vh] overflow-auto rounded-lg border border-line">
            <table className="w-full min-w-[760px] text-left text-sm">
              <caption className="sr-only">Xem trước dòng BOQ</caption>
              <thead className="sticky top-0 bg-slate-50 text-xs uppercase text-ink-muted"><tr>
                <th className="px-2 py-2">Dòng</th><th className="px-2 py-2">Số hiệu</th><th className="px-2 py-2">Diễn giải</th><th className="px-2 py-2">ĐVT</th>
                <th className="px-2 py-2 text-right">KL</th><th className="px-2 py-2 text-right">Đơn giá</th><th className="px-2 py-2">Bỏ qua</th></tr></thead>
              <tbody className="divide-y divide-line">{preview.rows.map(r => (
                <tr key={r.rowNo} className={r.itemType === 'SECTION' ? 'bg-slate-50 font-semibold' : r.issues.length ? 'bg-warning-soft/40' : ''} data-testid={`import-row-${r.rowNo}`}>
                  <td className="px-2 py-1.5 tabular-nums">{r.rowNo}</td>
                  <td className="px-2 py-1.5 font-mono text-xs">{r.itemNo}</td>
                  <td className="px-2 py-1.5">{r.description}{r.itemType !== 'WORK' && r.itemType !== 'SECTION' && <Badge tone="neutral" className="ml-1">{itemTypes[r.itemType]}</Badge>}
                    {r.issues.map((x, i) => <p key={i} className="text-xs font-normal text-danger">{x}</p>)}
                    {(r.warnings ?? []).map((x, i) => <p key={`w${i}`} className="text-xs font-normal text-warning">{x}</p>)}</td>
                  <td className="px-2 py-1.5">
                    {r.itemType === 'SECTION' ? '' : r.uomId != null ? r.uomCode : (
                      <Select aria-label={`Đơn vị dòng ${r.rowNo}`} value={units[r.rowNo] ?? ''} onChange={e => setUnits(u => ({ ...u, [r.rowNo]: e.target.value }))} className="w-32 min-w-[8rem]">
                        <option value="">— Chọn —</option>
                        {preview.units.map(u => <option key={u.id} value={u.id}>{u.code}{u.code === r.suggestedUomCode ? ' (gợi ý)' : ''}</option>)}
                      </Select>)}
                    {needsUnit(r) && r.unitText && <p className="text-xs text-ink-muted">Trong tệp: “{r.unitText}”</p>}
                  </td>
                  <td className="px-2 py-1.5 text-right tabular-nums">{r.quantity != null ? fmtNumber(r.quantity) : '—'}</td>
                  <td className="px-2 py-1.5 text-right tabular-nums">{r.unitPrice != null ? fmtNumber(r.unitPrice) : '—'}</td>
                  <td className="px-2 py-1.5 text-center">
                    <input type="checkbox" aria-label={`Bỏ qua dòng ${r.rowNo}`} className="h-4 w-4 rounded border-line text-primary focus:ring-primary" checked={skip.has(r.rowNo)}
                      onChange={e => { const v = e.target.checked; setSkip(s => { const n = new Set(s); if (v) n.add(r.rowNo); else n.delete(r.rowNo); return n; }); }} /></td>
                </tr>))}</tbody>
            </table>
          </div>
        </>}
        {err && <p role="alert" className="text-sm text-danger">{err}</p>}
      </div>
    </Modal>
  );
}

export function BoqImportButton({ boq, onImported }: { boq: BoqDetail; onImported: () => void }) {
  const [open, setOpen] = useState(false);
  return (
    <>
      <Button size="sm" variant="secondary" icon={<FileSpreadsheet className="h-4 w-4" />} onClick={() => setOpen(true)}>Nhập từ Excel</Button>
      <BoqImportDialog boq={boq} open={open} onClose={() => setOpen(false)} onImported={onImported} />
    </>
  );
}
