import { useRef, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { UploadCloud } from 'lucide-react';
import { Alert, Button, Field, Input, Modal, Select, Textarea, toast } from '../../design-system';
import { documentApi } from '../../services/api';
import { HttpError } from '../../services/http';
import { confidentiality, documentCategory } from '../../utils/labels';
import { fmtFileSize } from '../../utils/format';

const MAX = 50 * 1024 * 1024;
const ACCEPT = '.pdf,.doc,.docx,.xls,.xlsx,.pptx,.png,.jpg,.jpeg,.webp,.dwg,.zip,.txt,.csv';

interface Props { open: boolean; onClose: () => void; projectId?: number | null; documentId?: number | null; defaultCategory?: string }

/** Upload a new document, or a new version when documentId is given. Server re-validates type (magic bytes), size and scope. */
export function UploadDialog({ open, onClose, projectId, documentId, defaultCategory = 'PROJECT' }: Props) {
  const qc = useQueryClient();
  const fileRef = useRef<HTMLInputElement>(null);
  const [file, setFile] = useState<File | null>(null);
  const [title, setTitle] = useState('');
  const [category, setCategory] = useState(defaultCategory);
  const [conf, setConf] = useState('INTERNAL');
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string>();
  const [drag, setDrag] = useState(false);

  const reset = () => { setFile(null); setTitle(''); setNote(''); setErr(undefined); setCategory(defaultCategory); setConf('INTERNAL'); };
  const close = () => { if (!busy) { reset(); onClose(); } };
  const choose = (f: File | undefined) => {
    if (!f) return;
    if (f.size > MAX) { setErr('Tệp vượt quá 50 MB.'); return; }
    setErr(undefined); setFile(f);
    if (!title) setTitle(f.name.replace(/\.[^.]+$/, ''));
  };
  const submit = async () => {
    if (!file) { setErr('Chưa chọn tệp.'); return; }
    const fd = new FormData();
    fd.append('file', file);
    setBusy(true);
    try {
      if (documentId) { if (note.trim()) fd.append('changeNote', note.trim()); await documentApi.newVersion(documentId, fd); }
      else {
        fd.append('title', title.trim() || file.name); fd.append('category', category); fd.append('confidentiality', conf);
        if (projectId) fd.append('projectId', String(projectId));
        if (note.trim()) fd.append('description', note.trim());
        await documentApi.upload(fd);
      }
      qc.invalidateQueries({ queryKey: ['documents'] }); qc.invalidateQueries({ queryKey: ['document'] }); qc.invalidateQueries({ queryKey: ['project'] });
      toast.success(documentId ? 'Đã tải lên phiên bản mới.' : 'Đã tải lên tài liệu.');
      reset(); onClose();
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };

  return (
    <Modal open={open} onClose={close} title={documentId ? 'Tải lên phiên bản mới' : 'Tải lên tài liệu'} description="Tối đa 50 MB. Định dạng: PDF, Word, Excel, PowerPoint, ảnh, DWG, ZIP, TXT/CSV."
      footer={<><Button variant="secondary" onClick={close} disabled={busy}>Hủy</Button><Button onClick={submit} loading={busy} icon={<UploadCloud className="h-4 w-4" />}>Tải lên</Button></>}>
      {err && <Alert tone="danger" className="mb-4">{err}</Alert>}
      <div onDragOver={e => { e.preventDefault(); setDrag(true); }} onDragLeave={() => setDrag(false)} onDrop={e => { e.preventDefault(); setDrag(false); choose(e.dataTransfer.files[0]); }}
        className={`flex flex-col items-center justify-center rounded-lg border-2 border-dashed px-4 py-8 text-center ${drag ? 'border-primary bg-primary-soft' : 'border-line'}`}>
        <UploadCloud className="mb-2 h-8 w-8 text-ink-muted" aria-hidden />
        {file ? <p className="text-sm"><b className="font-medium">{file.name}</b> · {fmtFileSize(file.size)}</p> : <p className="text-sm text-ink-muted">Kéo thả tệp vào đây hoặc</p>}
        <Button variant="secondary" size="sm" className="mt-3" onClick={() => fileRef.current?.click()}>{file ? 'Chọn tệp khác' : 'Chọn tệp'}</Button>
        <input ref={fileRef} type="file" accept={ACCEPT} className="sr-only" aria-label="Chọn tệp" onChange={e => choose(e.target.files?.[0])} />
      </div>
      <div className="mt-4 grid gap-4 sm:grid-cols-2">
        {!documentId && <>
          <Field label="Tiêu đề" required className="sm:col-span-2"><Input value={title} onChange={e => setTitle(e.target.value)} maxLength={300} /></Field>
          <Field label="Loại tài liệu"><Select value={category} onChange={e => setCategory(e.target.value)}>{Object.entries(documentCategory).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
          <Field label="Mức bảo mật" hint="Tối mật: chỉ người tải lên và người có quyền quản lý tài liệu xem được."><Select value={conf} onChange={e => setConf(e.target.value)}>{Object.entries(confidentiality).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select></Field>
        </>}
        <Field label={documentId ? 'Ghi chú thay đổi' : 'Mô tả'} className="sm:col-span-2"><Textarea value={note} onChange={e => setNote(e.target.value)} /></Field>
      </div>
    </Modal>
  );
}
