import { useRef, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Download, FileUp } from 'lucide-react';
import { Alert, Badge, Button, Checkbox, Field, Input, Modal, Select, Textarea, toast } from '../../../design-system';
import { EntityPicker, type PickItem } from '../../../components/EntityPicker';
import { estLibraryApi } from '../../../services/estLibraryApi';
import { HttpError } from '../../../services/http';
import type { ImportPreview, ImportResult } from '../../../types/estLibrary';
import { fmtNumber } from '../../../utils/format';
import { legalValidity, resourceType } from '../../../utils/labels';

export const errText = (e: unknown) => (e instanceof Error ? e.message : String(e));
export const errCode = (e: unknown) => (e instanceof HttpError ? e.error.code : undefined);
export const toNull = (s: string) => (s.trim() === '' ? null : s.trim());
export const numOrNull = (s: string) => {
  const t = s.trim().replace(',', '.');
  if (t === '') return null;
  const n = Number(t);
  return Number.isFinite(n) ? n : NaN;
};

/** Validity badge of a legal document – computed on the server from its dates (decision 4). */
export function ValidityBadge({ validity }: { validity: string | null | undefined }) {
  if (!validity) return null;
  const v = legalValidity[validity];
  return <Badge tone={v?.tone}>{v?.label ?? validity}</Badge>;
}

/** Search the resource catalogue (code, name). */
export function ResourcePicker(p: { id?: string; value: number | null; valueLabel?: string | null; type?: string; invalid?: boolean; placeholder?: string;
  onChange: (id: number | null, label: string | null, item: PickItem | null) => void }) {
  return (
    <EntityPicker {...p} queryKey={`est-resource-${p.type ?? ''}`} placeholder={p.placeholder ?? 'Tìm tài nguyên theo mã, tên…'}
      search={async q => (await estLibraryApi.resources({ search: q || undefined, resourceType: p.type, active: true, pageSize: 20 })).items.map(r => ({
        id: r.id, label: `${r.resourceCode} – ${r.resourceName}`, sub: `${resourceType[r.resourceType] ?? r.resourceType} · ${r.uomText}`, extra: r,
      }))} />
  );
}

/** Legal document select (with its validity today). */
export function LegalDocSelect({ id, value, onChange, invalid }: { id?: string; value: number | null; onChange: (v: number | null) => void; invalid?: boolean }) {
  const q = useQuery({ queryKey: ['est-legal', 'all'], queryFn: () => estLibraryApi.legalDocs({}) });
  return (
    <Select id={id} invalid={invalid} value={value ?? ''} onChange={e => onChange(e.target.value ? Number(e.target.value) : null)}>
      <option value="">— Không gắn văn bản —</option>
      {(q.data ?? []).map(d => <option key={d.id} value={d.id}>{d.docNo} – {d.title} ({legalValidity[d.validity]?.label ?? d.validity}{d.isVerified ? '' : ', chưa xác nhận'})</option>)}
    </Select>
  );
}

/**
 * Publish a book. The server applies the legal rule; when the document is not in force on the day the book applies from (LEGAL_NOT_EFFECTIVE),
 * the dialog asks for a written reason (at least 10 characters) and retries – the reason is kept on the book and in the audit log.
 */
export function PublishDialog({ open, title, onClose, publish }: { open: boolean; title: string; onClose: () => void; publish: (reason: string | null) => Promise<unknown> }) {
  const [needReason, setNeedReason] = useState<string | null>(null);
  const [reason, setReason] = useState('');
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const close = () => { if (!busy) { setNeedReason(null); setReason(''); setErr(undefined); onClose(); } };
  const submit = async () => {
    if (needReason && reason.trim().length < 10) { setErr('Lý do phải có ít nhất 10 ký tự.'); return; }
    setBusy(true); setErr(undefined);
    try { await publish(needReason ? reason.trim() : null); setNeedReason(null); setReason(''); onClose(); }
    catch (e) { if (errCode(e) === 'LEGAL_NOT_EFFECTIVE') setNeedReason(errText(e)); else setErr(errText(e)); }
    finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={close} title={title} size="sm"
      footer={<><Button variant="secondary" onClick={close} disabled={busy}>Hủy bỏ</Button><Button loading={busy} onClick={submit}>{needReason ? 'Vẫn phát hành' : 'Phát hành'}</Button></>}>
      <p className="text-sm">Sau khi phát hành, bộ của Nhà nước / địa phương không sửa được nữa (muốn thay đổi thì tạo bộ mới kế thừa). Bộ doanh nghiệp / dự án vẫn sửa được.</p>
      {needReason && <Alert tone="warning" className="mt-3">{needReason}</Alert>}
      {needReason && <Field label="Lý do vẫn phát hành" required error={err} className="mt-3"><Textarea value={reason} maxLength={1000} onChange={e => setReason(e.target.value)} /></Field>}
      {!needReason && err && <p role="alert" className="mt-3 text-sm text-danger">{err}</p>}
    </Modal>
  );
}

/**
 * Import norms or prices from Excel/CSV: choose file → preview (nothing is written) → import. Errors in the file block the import;
 * resources missing from the catalogue are listed and created only when the box is ticked.
 */
export function ImportDialog({ open, kind, onClose, preview, commit, onDone }: {
  open: boolean; kind: 'norms' | 'prices'; onClose: () => void;
  preview: (f: File, create: boolean, sheet?: string) => Promise<ImportPreview>;
  commit: (f: File, create: boolean, sheet?: string) => Promise<ImportResult>; onDone: (r: ImportResult) => void;
}) {
  const input = useRef<HTMLInputElement>(null);
  const [file, setFile] = useState<File | null>(null);
  const [sheet, setSheet] = useState('');
  const [create, setCreate] = useState(true);
  const [pv, setPv] = useState<ImportPreview | null>(null);
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const reset = () => { setFile(null); setSheet(''); setPv(null); setErr(undefined); if (input.current) input.current.value = ''; };
  const close = () => { if (!busy) { reset(); onClose(); } };
  const run = async (step: 'preview' | 'commit') => {
    if (!file) { setErr('Chọn tệp .xlsx hoặc .csv.'); return; }
    setBusy(true); setErr(undefined);
    try {
      if (step === 'preview') setPv(await preview(file, create, toNull(sheet) ?? undefined));
      else {
        const r = await commit(file, create, toNull(sheet) ?? undefined);
        toast.success(kind === 'norms' ? `Đã nhập ${fmtNumber(r.norms)} định mức (${fmtNumber(r.components)} hao phí).` : `Đã nhập ${fmtNumber(r.prices)} đơn giá.`);
        onDone(r); reset(); onClose();
      }
    } catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  const blocked = !pv || pv.errors.length > 0 || (!create && pv.newResources.length > 0);
  return (
    <Modal open={open} onClose={close} size="lg" title={kind === 'norms' ? 'Nhập định mức từ tệp' : 'Nhập bảng giá từ tệp'}
      description="Tệp .xlsx hoặc .csv, tối đa 40 MB. Hệ thống không tự sinh dữ liệu – chỉ đọc đúng nội dung trong tệp."
      footer={<>
        <Button variant="secondary" onClick={close} disabled={busy}>Đóng</Button>
        <Button variant="secondary" loading={busy && !pv} onClick={() => run('preview')}>Xem trước</Button>
        <Button loading={busy && !!pv} disabled={blocked} onClick={() => run('commit')}>Nhập</Button>
      </>}>
      <div className="grid gap-4">
        <div className="flex flex-wrap items-end gap-3">
          <Field label="Tệp dữ liệu" required className="min-w-0 flex-1">
            <input ref={input} type="file" accept=".xlsx,.csv" onChange={e => { setFile(e.target.files?.[0] ?? null); setPv(null); }}
              className="block w-full text-sm file:mr-3 file:rounded-lg file:border-0 file:bg-primary-soft file:px-3 file:py-2 file:text-primary" />
          </Field>
          <Button variant="secondary" icon={<Download className="h-4 w-4" />} onClick={() => estLibraryApi.template(kind).catch(e => toast.error(errText(e)))}>Tải tệp mẫu</Button>
        </div>
        <Field label="Tên trang tính" hint="Để trống: trang đầu tiên."><Input value={sheet} maxLength={100} onChange={e => { setSheet(e.target.value); setPv(null); }} /></Field>
        <Checkbox label="Tự tạo tài nguyên chưa có trong danh mục" checked={create} onChange={v => { setCreate(v); setPv(null); }} />
        {err && <Alert tone="danger">{err}</Alert>}
        {pv && (
          <div className="grid gap-3" aria-live="polite">
            <dl className="grid grid-cols-2 gap-2 text-sm sm:grid-cols-4">
              <div><dt className="text-ink-muted">Dòng đọc được</dt><dd className="font-medium tabular-nums">{fmtNumber(pv.rows)}</dd></div>
              {kind === 'norms' ? <>
                <div><dt className="text-ink-muted">Định mức</dt><dd className="font-medium tabular-nums">{fmtNumber(pv.norms)} ({fmtNumber(pv.newNorms)} mới, {fmtNumber(pv.replacedNorms)} thay)</dd></div>
                <div><dt className="text-ink-muted">Hao phí</dt><dd className="font-medium tabular-nums">{fmtNumber(pv.components)}</dd></div>
              </> : <div><dt className="text-ink-muted">Đơn giá</dt><dd className="font-medium tabular-nums">{fmtNumber(pv.prices)}</dd></div>}
              <div><dt className="text-ink-muted">Tài nguyên có sẵn / mới</dt><dd className="font-medium tabular-nums">{fmtNumber(pv.existingResources)} / {fmtNumber(pv.newResources.length)}</dd></div>
            </dl>
            {pv.notes.map((n, i) => <Alert key={i} tone="info">{n}</Alert>)}
            {pv.errors.length > 0 && (
              <div><p className="text-sm font-medium text-danger">{fmtNumber(pv.errors.length)} lỗi – sửa tệp rồi xem trước lại:</p>
                <ul className="mt-1 max-h-48 overflow-auto rounded-lg border border-line text-sm">{pv.errors.slice(0, 200).map((x, i) =>
                  <li key={i} className="border-b border-line px-3 py-1 last:border-0">{x.row > 0 ? `Dòng ${x.row}: ` : ''}{x.message}</li>)}</ul></div>)}
            {pv.newResources.length > 0 && (
              <div><p className="text-sm font-medium">{create ? 'Sẽ tạo tài nguyên mới:' : 'Tài nguyên chưa có trong danh mục (đánh dấu ô trên để tạo, hoặc thêm trước vào danh mục):'}</p>
                <ul className="mt-1 max-h-40 overflow-auto rounded-lg border border-line text-sm">{pv.newResources.slice(0, 200).map((r, i) =>
                  <li key={i} className="border-b border-line px-3 py-1 last:border-0">{r.code ?? '(mã tự sinh)'} – {r.name} · {resourceType[r.resourceType] ?? r.resourceType} · {r.uomText}</li>)}</ul></div>)}
            {pv.errors.length === 0 && <Alert tone="success"><FileUp className="mr-1 inline h-4 w-4" aria-hidden />Tệp hợp lệ. Bấm “Nhập” để ghi vào bộ.</Alert>}
          </div>
        )}
      </div>
    </Modal>
  );
}
