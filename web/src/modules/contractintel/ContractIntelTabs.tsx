import { useEffect, useRef, useState, type ReactNode } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { BookOpenCheck, Check, FileSearch, FileUp, Plus, Quote, ScrollText, Send, X } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, Checkbox, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Textarea, toast } from '../../design-system';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { UserPicker } from '../../components/EntityPicker';
import { useCan } from '../../hooks/usePermission';
import { contractIntelApi } from '../../services/contractIntelApi';
import { HttpError } from '../../services/http';
import type {
  ClaimType, ClauseDto, ContractClaimDetail, ContractEventDto, ContractIntelDto, ContractMilestoneDto, ObligationDto, ValueUnit,
} from '../../types/contractintel';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtMoney, fmtNumber, parseNumber } from '../../utils/format';
import {
  analysisStatus, claimActions, claimStatus, claimTypes, clauseStatus, clauseTypes, clauseValue, eventStatus, eventTypes, evidenceTypes, highlight,
  milestoneStatus, milestoneTypes, noticeBadge, obligationStatus, parties, textSource, units,
} from './labels';
import { RecordTasksButton } from '../work/RecordTasksPanel';

const READABLE = ['.pdf', '.docx', '.txt'];
const today = () => new Date(Date.now() + 7 * 3_600_000).toISOString().slice(0, 10);

/** One query for the three tabs; every change reloads it so obligations, events and claims always see the same clause set. */
function useContractIntel(contractId: number) {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['contract-intel', contractId], queryFn: () => contractIntelApi.get(contractId) });
  return { q, reload: () => qc.invalidateQueries({ queryKey: ['contract-intel', contractId] }) };
}

/** Dialog with a submit that shows server validation messages next to the fields and any other error at the bottom. */
function FormDialog({ open, onClose, title, description, submitLabel, onSubmit, children, size = 'md' }: {
  open: boolean; onClose: () => void; title: string; description?: ReactNode; submitLabel: string; size?: 'sm' | 'md' | 'lg';
  onSubmit: (setErrors: (e: Record<string, string>) => void) => Promise<unknown>; children: (errors: Record<string, string>) => ReactNode;
}) {
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useEffect(() => { if (open) { setErrors({}); setErr(undefined); } }, [open]);
  const submit = async () => {
    setBusy(true); setErr(undefined);
    try { await onSubmit(setErrors); onClose(); }
    catch (e) {
      if (e instanceof HttpError && Object.keys(e.fieldErrors).length) setErrors(e.fieldErrors);
      setErr(e instanceof Error ? e.message : String(e));
    } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={() => !busy && onClose()} title={title} description={description} size={size}
      footer={<><Button variant="secondary" onClick={onClose} disabled={busy}>Hủy bỏ</Button><Button loading={busy} onClick={submit}>{submitLabel}</Button></>}>
      {children(errors)}
      {err && <p role="alert" className="mt-3 text-sm text-danger">{err}</p>}
    </Modal>
  );
}

function Loading({ q }: { q: ReturnType<typeof useContractIntel>['q'] }) {
  if (q.isLoading) return <PageLoader />;
  return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
}

// ====================================================================== clauses
/** Shows the page a clause was read from, with the quote highlighted – the person checks the evidence, not the AI's summary. */
function PageViewer({ analysisId, pageNo, quote, onClose }: { analysisId: number; pageNo: number; quote: string | null; onClose: () => void }) {
  const [page, setPage] = useState(pageNo);
  const q = useQuery({ queryKey: ['contract-page', analysisId, page], queryFn: () => contractIntelApi.page(analysisId, page) });
  const mark = useRef<HTMLElement>(null);
  useEffect(() => { mark.current?.scrollIntoView({ block: 'center' }); }, [q.data]);
  const parts = q.data ? highlight(q.data.content, page === pageNo ? quote : null) : null;
  return (
    <Modal open onClose={onClose} title={`Trang ${page}${q.data ? ` / ${q.data.pageCount}` : ''}`} size="lg"
      description={quote && page === pageNo && q.data && !parts ? 'Không tìm thấy trích dẫn trên trang này.' : 'Văn bản đúng như được trích xuất từ tệp hợp đồng.'}
      footer={<>
        <Button variant="secondary" disabled={page <= 1} onClick={() => setPage(p => p - 1)}>Trang trước</Button>
        <Button variant="secondary" disabled={!q.data || page >= q.data.pageCount} onClick={() => setPage(p => p + 1)}>Trang sau</Button>
        <Button onClick={onClose}>Đóng</Button>
      </>}>
      {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} /> : (
        <div className="max-h-[60vh] overflow-y-auto whitespace-pre-wrap rounded-lg border border-line bg-slate-50 p-3 text-sm leading-relaxed" tabIndex={0} aria-label={`Nội dung trang ${page}`}>
          {parts ? <>{parts[0]}<mark ref={mark} className="rounded bg-yellow-200 px-0.5 text-ink">{parts[1]}</mark>{parts[2]}</> : q.data?.content}
        </div>)}
    </Modal>
  );
}

export function ClauseCard({ c, canConfirm, onConfirm, onReject, onView }: {
  c: ClauseDto; canConfirm: boolean; onConfirm: (c: ClauseDto) => void; onReject: (c: ClauseDto) => void; onView: (c: ClauseDto) => void;
}) {
  const st = clauseStatus[c.status];
  return (
    <li className="space-y-2 px-4 py-3" data-testid={`clause-${c.id}`}>
      <div className="flex flex-wrap items-center gap-2">
        <span className="font-medium">{c.clauseRef ? `${c.clauseRef} · ` : ''}{c.title}</span>
        <Badge>{clauseTypes[c.clauseType] ?? c.clauseType}</Badge>
        <Badge tone={st.tone}>{st.label}</Badge>
        {c.source === 'MANUAL' && <Badge tone="neutral">Nhập tay</Badge>}
        <span className="ml-auto whitespace-nowrap text-sm font-semibold tabular-nums">{clauseValue(c.valueNumber, c.valueUnit)}</span>
      </div>
      {c.quote && (
        <blockquote className="flex gap-2 border-l-4 border-primary/40 bg-slate-50 px-3 py-2 text-sm italic text-ink">
          <Quote className="mt-0.5 h-4 w-4 shrink-0 text-ink-muted" aria-hidden /><span>“{c.quote}”</span>
        </blockquote>)}
      <div className="flex flex-wrap items-center gap-x-3 gap-y-1 text-xs text-ink-muted">
        {c.pageNo != null && <span>Trang {c.pageNo}</span>}
        {c.confidence != null && <span>Độ tin cậy AI {Math.round(c.confidence * 100)}%</span>}
        {c.reviewedByName && <span>{c.status === 'REJECTED' ? 'Loại' : 'Xác nhận'} bởi {c.reviewedByName} · {fmtDateTime(c.reviewedAt)}</span>}
      </div>
      {c.summary && <p className="text-sm">{c.summary}</p>}
      {c.checkNote && <p className="text-xs text-warning-700">Kiểm tra máy: {c.checkNote}</p>}
      {c.reviewNote && <p className="text-xs text-ink-muted">Ghi chú: {c.reviewNote}</p>}
      <div className="flex flex-wrap gap-2">
        {c.analysisId != null && c.pageNo != null && <Button size="sm" variant="ghost" icon={<FileSearch className="h-4 w-4" />} onClick={() => onView(c)}>Xem trang gốc</Button>}
        {canConfirm && c.status === 'AI_EXTRACTED' && <>
          <Button size="sm" icon={<Check className="h-4 w-4" />} onClick={() => onConfirm(c)}>Xác nhận</Button>
          <Button size="sm" variant="secondary" icon={<X className="h-4 w-4" />} onClick={() => onReject(c)}>Loại</Button>
        </>}
        {canConfirm && c.status === 'USER_CONFIRMED' && <Button size="sm" variant="ghost" onClick={() => onReject(c)}>Loại điều khoản</Button>}
      </div>
    </li>
  );
}

function ValueFields({ value, unit, onValue, onUnit, errors }: { value: string; unit: string; onValue: (v: string) => void; onUnit: (u: string) => void; errors: Record<string, string> }) {
  return (
    <div className="grid grid-cols-2 gap-3">
      <Field label="Giá trị" error={errors.valueNumber} hint="Đúng như số ghi trong trích dẫn"><Input inputMode="decimal" value={value} onChange={e => onValue(e.target.value)} /></Field>
      <Field label="Đơn vị" error={errors.valueUnit}>
        <Select value={unit} onChange={e => onUnit(e.target.value)}><option value="">— Không có —</option>{Object.entries(units).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>
      </Field>
    </div>
  );
}

function ConfirmClauseDialog({ clause, conflictsWith, onClose, onDone }: { clause: ClauseDto | null; conflictsWith: string | null; onClose: () => void; onDone: () => void }) {
  const [type, setType] = useState(''); const [title, setTitle] = useState(''); const [value, setValue] = useState(''); const [unit, setUnit] = useState(''); const [note, setNote] = useState('');
  useEffect(() => {
    if (clause) { setType(clause.clauseType); setTitle(clause.title); setValue(clause.valueNumber != null ? String(clause.valueNumber) : ''); setUnit(clause.valueUnit ?? ''); setNote(''); }
  }, [clause]);
  return (
    <FormDialog open={!!clause} onClose={onClose} title="Xác nhận điều khoản" submitLabel="Xác nhận"
      description="Đối chiếu với trích dẫn và trang gốc. Có thể sửa loại, tiêu đề hoặc giá trị; trích dẫn là bằng chứng nên không sửa được."
      onSubmit={async () => {
        const v = value.trim() ? parseNumber(value) : null;
        await contractIntelApi.confirm(clause!.id, {
          clauseType: type, title, summary: null, valueNumber: v, valueUnit: v == null ? null : unit || null, clearValue: v == null && !unit, note: note.trim() || null, rowVersion: clause!.rowVersion,
        });
        toast.success('Đã xác nhận điều khoản.'); onDone();
      }}>
      {errors => <div className="space-y-3">
        {clause?.quote && <blockquote className="border-l-4 border-primary/40 bg-slate-50 px-3 py-2 text-sm italic">“{clause.quote}”</blockquote>}
        {conflictsWith && <Alert tone="warning">{conflictsWith} – ghi rõ điều khoản nào được áp dụng và vì sao.</Alert>}
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Loại điều khoản" error={errors.clauseType}><Select value={type} onChange={e => setType(e.target.value)}>{Object.entries(clauseTypes).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
          <Field label="Tiêu đề" required error={errors.title}><Input value={title} onChange={e => setTitle(e.target.value)} maxLength={255} /></Field>
        </div>
        <ValueFields value={value} unit={unit} onValue={setValue} onUnit={setUnit} errors={errors} />
        <Field label="Ghi chú xác nhận" error={errors.note} hint={conflictsWith ? 'Bắt buộc khi mâu thuẫn với điều khoản đã xác nhận' : undefined}>
          <Textarea value={note} onChange={e => setNote(e.target.value)} maxLength={1000} />
        </Field>
      </div>}
    </FormDialog>
  );
}

function ManualClauseDialog({ data, open, onClose, onDone }: { data: ContractIntelDto; open: boolean; onClose: () => void; onDone: () => void }) {
  const [type, setType] = useState('NOTICE_PERIOD'); const [title, setTitle] = useState(''); const [ref, setRef] = useState(''); const [quote, setQuote] = useState('');
  const [value, setValue] = useState(''); const [unit, setUnit] = useState(''); const [analysisId, setAnalysisId] = useState(''); const [page, setPage] = useState('');
  const readings = data.analyses.filter(a => a.pageCount > 0);
  useEffect(() => { if (open) { setTitle(''); setRef(''); setQuote(''); setValue(''); setUnit(''); setAnalysisId(readings[0] ? String(readings[0].id) : ''); setPage(''); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  return (
    <FormDialog open={open} onClose={onClose} title="Nhập điều khoản" submitLabel="Lưu điều khoản"
      description="Điều khoản do người nhập được coi là đã xác nhận. Khi gắn với văn bản đã đọc, trích dẫn phải có nguyên văn trong văn bản."
      onSubmit={async () => {
        const v = value.trim() ? parseNumber(value) : null;
        await contractIntelApi.addClause(data.contractId, {
          clauseType: type, title, clauseRef: ref.trim() || null, quote: quote.trim() || null, summary: null, valueNumber: v, valueUnit: unit || null,
          analysisId: analysisId && quote.trim() ? Number(analysisId) : null, pageNo: page ? Number(page) : null,
        });
        toast.success('Đã thêm điều khoản.'); onDone();
      }}>
      {errors => <div className="space-y-3">
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Loại điều khoản" error={errors.clauseType}><Select value={type} onChange={e => setType(e.target.value)}>{Object.entries(clauseTypes).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
          <Field label="Điều / khoản" error={errors.clauseRef}><Input value={ref} onChange={e => setRef(e.target.value)} maxLength={50} placeholder="Điều 12.1" /></Field>
        </div>
        <Field label="Tiêu đề" required error={errors.title}><Input value={title} onChange={e => setTitle(e.target.value)} maxLength={255} /></Field>
        <Field label="Trích dẫn nguyên văn" error={errors.quote}><Textarea value={quote} onChange={e => setQuote(e.target.value)} maxLength={3000} /></Field>
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Văn bản đã đọc" error={errors.analysisId}>
            <Select value={analysisId} onChange={e => setAnalysisId(e.target.value)}><option value="">— Không gắn —</option>
              {readings.map(a => <option key={a.id} value={a.id}>{a.fileName} (v{a.versionNo}, {fmtDate(a.createdAt)})</option>)}</Select>
          </Field>
          <Field label="Trang" error={errors.pageNo}><Input inputMode="numeric" value={page} onChange={e => setPage(e.target.value.replace(/\D/g, ''))} /></Field>
        </div>
        <ValueFields value={value} unit={unit} onValue={setValue} onUnit={setUnit} errors={errors} />
      </div>}
    </FormDialog>
  );
}

export function ClausesTab({ contractId, projectId }: { contractId: number; projectId: number }) {
  const { q, reload } = useContractIntel(contractId);
  const canAnalyze = useCan(P.ctr.clauseAnalyze);
  const canConfirm = useCan(P.ctr.clauseConfirm);
  const canUpload = useCan(P.doc.upload);
  const [docId, setDocId] = useState('');
  const [busy, setBusy] = useState(false);
  const [confirming, setConfirming] = useState<ClauseDto | null>(null);
  const [rejecting, setRejecting] = useState<ClauseDto | null>(null);
  const [viewing, setViewing] = useState<ClauseDto | null>(null);
  const [manual, setManual] = useState(false);
  const [showRejected, setShowRejected] = useState(false);
  const fileRef = useRef<HTMLInputElement>(null);
  const d = q.data;
  useEffect(() => { if (d && !docId && d.documents[0]) setDocId(String(d.documents[0].documentId)); }, [d, docId]);
  if (!d) return <Loading q={q} />;

  const analyze = async () => {
    setBusy(true);
    try {
      const a = await contractIntelApi.analyze(contractId, Number(docId));
      if (a.status === 'ANALYZED') toast.success(`Đã đọc: ${a.keptCount} điều khoản chờ xác nhận, loại ${a.discardedCount} trích dẫn không khớp văn bản.`);
      else toast.info(a.message ?? analysisStatus[a.status].label);
      reload();
    } catch (e) { toast.error(e instanceof Error ? e.message : String(e)); } finally { setBusy(false); }
  };
  const upload = async (file: File) => {
    if (!READABLE.some(x => file.name.toLowerCase().endsWith(x))) { toast.error('Chỉ đọc được tệp PDF, Word (.docx) hoặc .txt.'); return; }
    setBusy(true);
    try { const doc = await contractIntelApi.uploadFile(contractId, projectId, file, `Hợp đồng ${d.contractNo}`); setDocId(String(doc.id)); toast.success('Đã tải tệp hợp đồng.'); reload(); }
    catch (e) { toast.error(e instanceof Error ? e.message : String(e)); } finally { setBusy(false); if (fileRef.current) fileRef.current.value = ''; }
  };
  const pending = d.clauses.filter(c => c.status === 'AI_EXTRACTED');
  const confirmed = d.clauses.filter(c => c.status === 'USER_CONFIRMED');
  const rejected = d.clauses.filter(c => c.status === 'REJECTED');
  const clash = (c: ClauseDto | null) => {
    if (!c || c.valueNumber == null) return null;
    const o = confirmed.find(x => x.id !== c.id && x.clauseType === c.clauseType && x.valueUnit === c.valueUnit && x.valueNumber != null && x.valueNumber !== c.valueNumber);
    return o ? `Mâu thuẫn với điều khoản đã xác nhận ${o.clauseRef ?? o.title} (${clauseValue(o.valueNumber, o.valueUnit)})` : null;
  };
  const card = (c: ClauseDto) => <ClauseCard key={c.id} c={c} canConfirm={canConfirm} onConfirm={setConfirming} onReject={setRejecting} onView={setViewing} />;

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title="Đọc hợp đồng" subtitle="AI đề xuất điều khoản kèm trích dẫn nguyên văn và số trang. Máy tự loại trích dẫn không có trong văn bản; chỉ điều khoản do người xác nhận mới được dùng."
          actions={canConfirm && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setManual(true)}>Nhập điều khoản</Button>} />
        <CardBody className="space-y-3">
          {d.documents.length === 0 ? <p className="text-sm text-ink-muted">Chưa có tệp hợp đồng (PDF có chữ, Word hoặc .txt) gắn với hợp đồng này.</p> : (
            <div className="flex flex-wrap items-end gap-2">
              <Field label="Tệp hợp đồng" className="min-w-0 flex-1">
                <Select value={docId} onChange={e => setDocId(e.target.value)}>{d.documents.map(x => <option key={x.documentId} value={x.documentId}>{x.documentNo} · {x.fileName} (v{x.currentVersionNo})</option>)}</Select>
              </Field>
              {canAnalyze && <Button icon={<BookOpenCheck className="h-4 w-4" />} loading={busy} disabled={!docId} onClick={analyze}>Đọc điều khoản</Button>}
            </div>)}
          {canUpload && canAnalyze && <>
            <input ref={fileRef} type="file" accept=".pdf,.docx,.txt" className="sr-only" id="ctr-file" onChange={e => e.target.files?.[0] && upload(e.target.files[0])} />
            <Button size="sm" variant="ghost" icon={<FileUp className="h-4 w-4" />} disabled={busy} onClick={() => fileRef.current?.click()}>Tải tệp hợp đồng</Button>
          </>}
          {d.analyses.length > 0 && (
            <ul className="divide-y divide-line rounded-lg border border-line text-sm" aria-label="Các lượt đọc">
              {d.analyses.slice(0, 5).map(a => (
                <li key={a.id} className="flex flex-wrap items-center gap-2 px-3 py-2">
                  <Badge tone={analysisStatus[a.status].tone}>{analysisStatus[a.status].label}</Badge>
                  <span className="font-medium">{a.fileName}</span><span className="text-ink-muted">v{a.versionNo} · {textSource[a.textSource]} · {a.pageCount} trang</span>
                  {a.proposedCount > 0 && <span className="text-ink-muted">AI đề xuất {a.proposedCount}, giữ {a.keptCount}, loại {a.discardedCount}</span>}
                  <span className="ml-auto text-xs text-ink-muted">{a.createdByName} · {fmtDateTime(a.createdAt)}</span>
                  {a.message && <p className="w-full text-xs text-ink-muted">{a.message}</p>}
                </li>))}
            </ul>)}
        </CardBody>
      </Card>

      {d.conflicts.length > 0 && (
        <Alert tone="warning">
          <p className="font-medium">Điều khoản mâu thuẫn – cần người xác định điều khoản áp dụng</p>
          <ul className="mt-1 list-disc space-y-1 pl-5">{d.conflicts.map((c, i) => <li key={i}>{c.message}</li>)}</ul>
        </Alert>)}

      <Card>
        <CardHeader title={`Chờ xác nhận (${pending.length})`} subtitle="Đối chiếu từng trích dẫn với trang gốc trước khi xác nhận." />
        {pending.length === 0 ? <EmptyState title="Không có điều khoản chờ xác nhận" /> : <ul className="divide-y divide-line">{pending.map(card)}</ul>}
      </Card>
      <Card>
        <CardHeader title={`Đã xác nhận (${confirmed.length})`} subtitle={d.noticeDays != null ? `Thời hạn thông báo sự kiện áp dụng: ${d.noticeDays} ngày.` : 'Chưa có thời hạn thông báo sự kiện đã xác nhận.'} />
        {confirmed.length === 0 ? <EmptyState title="Chưa có điều khoản đã xác nhận" /> : <ul className="divide-y divide-line">{confirmed.map(card)}</ul>}
      </Card>
      {rejected.length > 0 && (
        <Card>
          <CardHeader title={`Đã loại (${rejected.length})`} subtitle="Gồm trích dẫn máy kiểm tra loại (không có nguyên văn trong văn bản) và điều khoản người loại."
            actions={<Button size="sm" variant="ghost" aria-expanded={showRejected} onClick={() => setShowRejected(s => !s)}>{showRejected ? 'Ẩn' : 'Xem'}</Button>} />
          {showRejected && <ul className="divide-y divide-line">{rejected.map(card)}</ul>}
        </Card>)}

      <ConfirmClauseDialog clause={confirming} conflictsWith={clash(confirming)} onClose={() => setConfirming(null)} onDone={reload} />
      <ConfirmDialog open={!!rejecting} onClose={() => setRejecting(null)} title="Loại điều khoản" confirmLabel="Loại" tone="danger" requireReason reasonLabel="Lý do loại"
        message={rejecting?.status === 'USER_CONFIRMED' ? 'Điều khoản đã xác nhận chỉ loại được khi không còn là căn cứ của nghĩa vụ, mốc, sự kiện hay hồ sơ khiếu nại.' : 'Điều khoản bị loại không được dùng làm căn cứ; vẫn được lưu để đối chiếu.'}
        onConfirm={async r => { await contractIntelApi.reject(rejecting!.id, r, rejecting!.rowVersion); toast.success('Đã loại điều khoản.'); reload(); }} />
      <ManualClauseDialog data={d} open={manual} onClose={() => setManual(false)} onDone={reload} />
      {viewing && viewing.analysisId != null && viewing.pageNo != null && <PageViewer analysisId={viewing.analysisId} pageNo={viewing.pageNo} quote={viewing.quote} onClose={() => setViewing(null)} />}
    </div>
  );
}

// ====================================================================== obligations & milestones
function ClauseSelect({ clauses, value, onChange, error }: { clauses: ClauseDto[]; value: string; onChange: (v: string) => void; error?: string }) {
  return (
    <Field label="Căn cứ điều khoản" error={error} hint="Chỉ điều khoản đã xác nhận">
      <Select value={value} onChange={e => onChange(e.target.value)}><option value="">— Không —</option>
        {clauses.filter(c => c.status === 'USER_CONFIRMED').map(c => <option key={c.id} value={c.id}>{c.clauseRef ? `${c.clauseRef} · ` : ''}{c.title}</option>)}</Select>
    </Field>
  );
}

export function ObligationsTab({ contractId }: { contractId: number }) {
  const { q, reload } = useContractIntel(contractId);
  const canManage = useCan(P.ctr.obligationManage);
  const [dlg, setDlg] = useState<null | 'obligation' | 'milestone'>(null);
  const [f, setF] = useState<{ title: string; description: string; party: string; dueDate: string; clauseId: string; userId: number | null; userName: string | null }>({ title: '', description: '', party: 'OURS', dueDate: '', clauseId: '', userId: null, userName: null });
  const [m, setM] = useState({ name: '', type: 'ACCEPTANCE', planned: '', clauseId: '', note: '' });
  const [ob, setOb] = useState<{ o: ObligationDto; to: 'DONE' | 'WAIVED' | 'OPEN' } | null>(null);
  const [ms, setMs] = useState<{ m: ContractMilestoneDto; to: 'ACHIEVED' | 'DELAYED' | 'CANCELLED' } | null>(null);
  const [actual, setActual] = useState(today());
  const d = q.data;
  if (!d) return <Loading q={q} />;
  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title="Nghĩa vụ hợp đồng" subtitle="Hệ thống nhắc người phụ trách 7 ngày trước hạn và khi quá hạn."
          actions={canManage && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => { setF({ title: '', description: '', party: 'OURS', dueDate: '', clauseId: '', userId: null, userName: null }); setDlg('obligation'); }}>Thêm nghĩa vụ</Button>} />
        {d.obligations.length === 0 ? <EmptyState title="Chưa có nghĩa vụ" /> : (
          <ul className="divide-y divide-line">{d.obligations.map(o => (
            <li key={o.id} className="flex flex-wrap items-center gap-2 px-4 py-3 text-sm">
              <div className="min-w-0 flex-1"><p className="font-medium">{o.title}</p>
                <p className="text-xs text-ink-muted">{parties[o.party]}{o.clauseTitle && ` · căn cứ ${o.clauseTitle}`}{o.responsibleName && ` · ${o.responsibleName}`}{o.statusNote && ` · ${o.statusNote}`}</p></div>
              <span className="whitespace-nowrap tabular-nums">{o.dueDate ? `Hạn ${fmtDate(o.dueDate)}` : 'Không hạn'}</span>
              {o.overdue && <Badge tone="danger">Quá hạn</Badge>}
              <Badge tone={obligationStatus[o.status].tone}>{obligationStatus[o.status].label}</Badge>
              {canManage && o.status === 'OPEN' && <>
                <Button size="sm" variant="secondary" onClick={() => setOb({ o, to: 'DONE' })}>Đã thực hiện</Button>
                <Button size="sm" variant="ghost" onClick={() => setOb({ o, to: 'WAIVED' })}>Miễn</Button></>}
              {canManage && o.status !== 'OPEN' && <Button size="sm" variant="ghost" onClick={() => setOb({ o, to: 'OPEN' })}>Mở lại</Button>}
              {/* Work Management phase 6: tasks linked to this obligation */}
              <RecordTasksButton entityName="ctr.Obligation" entityId={o.id} label={o.title} />
            </li>))}</ul>)}
      </Card>
      <Card>
        <CardHeader title="Mốc hợp đồng" subtitle="Mốc nghiệm thu, thanh toán, bàn giao theo hợp đồng (cũng hiển thị trong mốc dự án)."
          actions={canManage && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => { setM({ name: '', type: 'ACCEPTANCE', planned: '', clauseId: '', note: '' }); setDlg('milestone'); }}>Thêm mốc</Button>} />
        {d.milestones.length === 0 ? <EmptyState title="Chưa có mốc" /> : (
          <ul className="divide-y divide-line">{d.milestones.map(x => (
            <li key={x.id} className="flex flex-wrap items-center gap-2 px-4 py-3 text-sm">
              <div className="min-w-0 flex-1"><p className="font-medium">{x.milestoneName}</p><p className="text-xs text-ink-muted">{milestoneTypes[x.milestoneType]}{x.note && ` · ${x.note}`}</p></div>
              <span className="whitespace-nowrap tabular-nums">KH {fmtDate(x.plannedDate)}{x.actualDate && ` · TT ${fmtDate(x.actualDate)}`}</span>
              {x.overdue && <Badge tone="danger">Quá hạn</Badge>}
              <Badge tone={milestoneStatus[x.status].tone}>{milestoneStatus[x.status].label}</Badge>
              {canManage && (x.status === 'PLANNED' || x.status === 'DELAYED') && <>
                <Button size="sm" variant="secondary" onClick={() => { setActual(today()); setMs({ m: x, to: 'ACHIEVED' }); }}>Đã đạt</Button>
                {x.status === 'PLANNED' && <Button size="sm" variant="ghost" onClick={() => setMs({ m: x, to: 'DELAYED' })}>Chậm</Button>}
                <Button size="sm" variant="ghost" onClick={() => setMs({ m: x, to: 'CANCELLED' })}>Hủy</Button></>}
            </li>))}</ul>)}
      </Card>

      <FormDialog open={dlg === 'obligation'} onClose={() => setDlg(null)} title="Thêm nghĩa vụ" submitLabel="Lưu"
        onSubmit={async () => {
          await contractIntelApi.createObligation(contractId, { title: f.title, description: f.description.trim() || null, party: f.party, dueDate: f.dueDate || null, responsibleUserId: f.userId, clauseId: f.clauseId ? Number(f.clauseId) : null });
          toast.success('Đã thêm nghĩa vụ.'); reload();
        }}>
        {errors => <div className="space-y-3">
          <Field label="Nghĩa vụ" required error={errors.title}><Input value={f.title} onChange={e => setF({ ...f, title: e.target.value })} maxLength={255} /></Field>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Bên thực hiện" error={errors.party}><Select value={f.party} onChange={e => setF({ ...f, party: e.target.value })}>{Object.entries(parties).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
            <Field label="Hạn" error={errors.dueDate}><Input type="date" value={f.dueDate} onChange={e => setF({ ...f, dueDate: e.target.value })} /></Field>
          </div>
          <Field label="Người phụ trách" error={errors.responsibleUserId}><UserPicker value={f.userId} valueLabel={f.userName} onChange={(uid, label) => setF({ ...f, userId: uid, userName: label })} /></Field>
          <ClauseSelect clauses={d.clauses} value={f.clauseId} onChange={v => setF({ ...f, clauseId: v })} error={errors.clauseId} />
          <Field label="Mô tả" error={errors.description}><Textarea value={f.description} onChange={e => setF({ ...f, description: e.target.value })} maxLength={2000} /></Field>
        </div>}
      </FormDialog>
      <FormDialog open={dlg === 'milestone'} onClose={() => setDlg(null)} title="Thêm mốc hợp đồng" submitLabel="Lưu"
        onSubmit={async () => {
          await contractIntelApi.createMilestone(contractId, { milestoneName: m.name, milestoneType: m.type, plannedDate: m.planned, clauseId: m.clauseId ? Number(m.clauseId) : null, note: m.note.trim() || null });
          toast.success('Đã thêm mốc.'); reload();
        }}>
        {errors => <div className="space-y-3">
          <Field label="Tên mốc" required error={errors.milestoneName}><Input value={m.name} onChange={e => setM({ ...m, name: e.target.value })} maxLength={255} /></Field>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Loại" error={errors.milestoneType}><Select value={m.type} onChange={e => setM({ ...m, type: e.target.value })}>{Object.entries(milestoneTypes).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
            <Field label="Ngày kế hoạch" required error={errors.plannedDate}><Input type="date" value={m.planned} onChange={e => setM({ ...m, planned: e.target.value })} /></Field>
          </div>
          <ClauseSelect clauses={d.clauses} value={m.clauseId} onChange={v => setM({ ...m, clauseId: v })} error={errors.clauseId} />
          <Field label="Ghi chú" error={errors.note}><Textarea value={m.note} onChange={e => setM({ ...m, note: e.target.value })} maxLength={1000} /></Field>
        </div>}
      </FormDialog>
      <ConfirmDialog open={!!ob} onClose={() => setOb(null)} confirmLabel="Xác nhận" requireReason={ob?.to !== 'DONE'}
        title={ob?.to === 'DONE' ? 'Đánh dấu đã thực hiện' : ob?.to === 'WAIVED' ? 'Miễn / không thực hiện' : 'Mở lại nghĩa vụ'}
        message={ob ? `Nghĩa vụ “${ob.o.title}”. Thao tác được ghi nhật ký kiểm toán.` : ''}
        onConfirm={async r => { await contractIntelApi.obligationStatus(ob!.o.id, ob!.to, r || null, ob!.o.rowVersion); toast.success('Đã cập nhật nghĩa vụ.'); reload(); }} />
      {ms?.to === 'ACHIEVED' ? (
        <FormDialog open onClose={() => setMs(null)} title="Mốc đã đạt" submitLabel="Xác nhận" size="sm"
          onSubmit={async () => { await contractIntelApi.milestoneStatus(ms.m.id, 'ACHIEVED', actual, null, ms.m.rowVersion); toast.success('Đã cập nhật mốc.'); reload(); }}>
          {errors => <Field label="Ngày đạt" required error={errors.actualDate}><Input type="date" value={actual} max={today()} onChange={e => setActual(e.target.value)} /></Field>}
        </FormDialog>
      ) : (
        <ConfirmDialog open={!!ms} onClose={() => setMs(null)} confirmLabel="Xác nhận" requireReason title={ms?.to === 'DELAYED' ? 'Mốc bị chậm' : 'Hủy mốc'}
          message={ms ? `Mốc “${ms.m.milestoneName}”.` : ''}
          onConfirm={async r => { await contractIntelApi.milestoneStatus(ms!.m.id, ms!.to, null, r, ms!.m.rowVersion); toast.success('Đã cập nhật mốc.'); reload(); }} />
      )}
    </div>
  );
}

// ====================================================================== events & claims
function ClaimPanel({ id, data, onChanged }: { id: number; data: ContractIntelDto; onChanged: () => void }) {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['contract-claim', id], queryFn: () => contractIntelApi.claim(id) });
  const actions = claimActions(q.data?.status ?? 'CANCELLED', { manage: useCan(P.ctr.claimManage), submit: useCan(P.ctr.claimSubmit) });
  const [dlg, setDlg] = useState<null | 'evidence' | 'submit' | 'sent' | 'decision' | 'close'>(null);
  const [ev, setEv] = useState({ type: 'CLAUSE', refId: '', note: '' });
  const [sent, setSent] = useState({ on: today(), ref: '' });
  const [dec, setDec] = useState({ status: 'ACCEPTED', amount: '', days: '', on: today(), note: '' });
  if (!q.data) return <Loading q={q as never} />;
  const c = q.data;
  const set = (x: ContractClaimDetail) => { qc.setQueryData(['contract-claim', id], x); onChanged(); };
  const refs: Record<string, { id: number; label: string }[]> = {
    CLAUSE: data.clauses.filter(x => x.status === 'USER_CONFIRMED').map(x => ({ id: x.id, label: `${x.clauseRef ? `${x.clauseRef} · ` : ''}${x.title}` })),
    EVENT: data.events.map(x => ({ id: x.id, label: `${x.eventNo} · ${x.title}` })),
    DOCUMENT: data.documents.map(x => ({ id: x.documentId, label: `${x.documentNo} · ${x.title}` })),
  };
  return (
    <Card data-testid="claim-panel">
      <CardHeader title={<span className="flex flex-wrap items-center gap-2">{c.claimNo} · {c.title}<Badge tone={claimStatus[c.status].tone}>{claimStatus[c.status].label}</Badge>{c.aiDrafted && <Badge tone="warning">AI soạn nháp</Badge>}</span>}
        subtitle={`${claimTypes[c.claimType]} · lập bởi ${c.createdByName ?? '—'} ${fmtDateTime(c.createdAt)}`}
        actions={<div className="flex flex-wrap gap-2">
          {actions.includes('submit') && <Button size="sm" icon={<Send className="h-4 w-4" />} onClick={() => setDlg('submit')}>Trình duyệt nội bộ</Button>}
          {actions.includes('sent') && <Button size="sm" onClick={() => setDlg('sent')}>Ghi nhận đã gửi bên kia</Button>}
          {actions.includes('decision') && <Button size="sm" onClick={() => setDlg('decision')}>Ghi kết quả</Button>}
          {(actions.includes('cancel') || actions.includes('withdraw')) && <Button size="sm" variant="ghost" onClick={() => setDlg('close')}>{actions.includes('cancel') ? 'Hủy hồ sơ' : 'Rút hồ sơ'}</Button>}
        </div>} />
      <CardBody className="space-y-3 text-sm">
        {c.warnings.length > 0 && <Alert tone="warning"><ul className="list-disc space-y-1 pl-5">{c.warnings.map((w, i) => <li key={i}>{w}</li>)}</ul></Alert>}
        <dl className="grid gap-3 sm:grid-cols-3">
          <div><dt className="text-xs text-ink-muted">Yêu cầu</dt><dd className="tabular-nums">{c.claimedDays != null && `${fmtNumber(c.claimedDays)} ngày `}{c.claimedAmount != null && fmtMoney(c.claimedAmount, c.currencyCode)}</dd></div>
          {c.submittedOn && <div><dt className="text-xs text-ink-muted">Đã gửi</dt><dd>{fmtDate(c.submittedOn)} · {c.submissionReference} · {c.submittedByName}</dd></div>}
          {c.decidedOn && <div><dt className="text-xs text-ink-muted">Kết quả</dt><dd className="tabular-nums">{c.awardedDays != null && `${fmtNumber(c.awardedDays)} ngày `}{c.awardedAmount != null && fmtMoney(c.awardedAmount, c.currencyCode)} · {fmtDate(c.decidedOn)}</dd></div>}
        </dl>
        <p className="whitespace-pre-line">{c.basis}</p>
        {c.statusNote && <p className="text-xs text-ink-muted">Ghi chú: {c.statusNote}</p>}
        <div>
          <div className="mb-1 flex items-center gap-2"><h4 className="font-medium">Căn cứ ({c.evidence.length})</h4>
            {actions.includes('evidence') && <Button size="sm" variant="ghost" icon={<Plus className="h-4 w-4" />} onClick={() => { setEv({ type: 'CLAUSE', refId: '', note: '' }); setDlg('evidence'); }}>Thêm căn cứ</Button>}</div>
          {c.evidence.length === 0 ? <p className="text-ink-muted">Chưa có căn cứ.</p> : (
            <ul className="divide-y divide-line rounded-lg border border-line">{c.evidence.map(e => (
              <li key={e.id} className="flex flex-wrap items-start gap-2 px-3 py-2">
                <Badge>{evidenceTypes[e.evidenceType]}</Badge>
                <div className="min-w-0 flex-1"><p className="font-medium">{e.label}</p>{e.detail && <p className="line-clamp-3 text-xs italic text-ink-muted">{e.evidenceType === 'CLAUSE' ? `“${e.detail}”` : e.detail}</p>}</div>
                {e.evidenceType === 'CLAUSE' && e.refStatus !== 'USER_CONFIRMED' && <Badge tone="danger">Không còn xác nhận</Badge>}
                {actions.includes('evidence') && <Button size="sm" variant="ghost" aria-label={`Gỡ căn cứ ${e.label}`} onClick={async () => {
                  try { set(await contractIntelApi.removeEvidence(c.id, e.id)); } catch (x) { toast.error(x instanceof Error ? x.message : String(x)); }
                }}><X className="h-4 w-4" /></Button>}
              </li>))}</ul>)}
        </div>
      </CardBody>

      <FormDialog open={dlg === 'evidence'} onClose={() => setDlg(null)} title="Thêm căn cứ" submitLabel="Thêm" size="sm"
        onSubmit={async () => set(await contractIntelApi.addEvidence(c.id, { evidenceType: ev.type, refId: Number(ev.refId), note: ev.note.trim() || null }))}>
        {errors => <div className="space-y-3">
          <Field label="Loại căn cứ"><Select value={ev.type} onChange={e => setEv({ ...ev, type: e.target.value, refId: '' })}>{['CLAUSE', 'EVENT', 'DOCUMENT'].map(k => <option key={k} value={k}>{evidenceTypes[k]}</option>)}</Select></Field>
          <Field label="Mục" required error={errors.refId}>
            <Select value={ev.refId} onChange={e => setEv({ ...ev, refId: e.target.value })}><option value="">— Chọn —</option>{refs[ev.type].map(r => <option key={r.id} value={r.id}>{r.label}</option>)}</Select>
          </Field>
          <Field label="Ghi chú" error={errors.note}><Input value={ev.note} onChange={e => setEv({ ...ev, note: e.target.value })} maxLength={1000} /></Field>
        </div>}
      </FormDialog>
      <ConfirmDialog open={dlg === 'submit'} onClose={() => setDlg(null)} title="Trình duyệt nội bộ" confirmLabel="Trình duyệt"
        message="Hồ sơ được gửi theo quy trình phê duyệt khiếu nại. Sau khi được duyệt, người có thẩm quyền tự gửi cho bên kia và ghi nhận số công văn – hệ thống không gửi thay."
        onConfirm={async () => { set(await contractIntelApi.submitClaim(c.id)); toast.success('Đã trình duyệt.'); }} />
      <FormDialog open={dlg === 'sent'} onClose={() => setDlg(null)} title="Ghi nhận đã gửi bên kia" submitLabel="Ghi nhận" size="sm"
        description="Chỉ ghi nhận sau khi hồ sơ đã thực sự được gửi (công văn, email có xác nhận…)."
        onSubmit={async () => { set(await contractIntelApi.claimSent(c.id, sent.on, sent.ref, c.rowVersion)); toast.success('Đã ghi nhận.'); }}>
        {errors => <div className="space-y-3">
          <Field label="Ngày gửi" required error={errors.submittedOn}><Input type="date" value={sent.on} max={today()} onChange={e => setSent({ ...sent, on: e.target.value })} /></Field>
          <Field label="Số công văn / tham chiếu" required error={errors.reference}><Input value={sent.ref} onChange={e => setSent({ ...sent, ref: e.target.value })} maxLength={255} /></Field>
        </div>}
      </FormDialog>
      <FormDialog open={dlg === 'decision'} onClose={() => setDlg(null)} title="Ghi kết quả từ bên kia" submitLabel="Ghi nhận"
        description="Kết quả được chấp nhận không tự thay đổi giá trị hay thời hạn hợp đồng – cần lập phát sinh/phụ lục."
        onSubmit={async () => {
          set(await contractIntelApi.claimDecision(c.id, { status: dec.status, awardedAmount: dec.amount ? parseNumber(dec.amount) : null, awardedDays: dec.days ? Number(dec.days) : null, decidedOn: dec.on, note: dec.note, rowVersion: c.rowVersion }));
          toast.success('Đã ghi kết quả.');
        }}>
        {errors => <div className="space-y-3">
          <Field label="Kết quả" error={errors.status}><Select value={dec.status} onChange={e => setDec({ ...dec, status: e.target.value })}>{(['ACCEPTED', 'PARTIALLY_ACCEPTED', 'REJECTED'] as const).map(k => <option key={k} value={k}>{claimStatus[k].label}</option>)}</Select></Field>
          {dec.status === 'PARTIALLY_ACCEPTED' && <div className="grid gap-3 sm:grid-cols-2">
            {c.claimedDays != null && <Field label="Số ngày chấp nhận" error={errors.awardedDays}><Input inputMode="numeric" value={dec.days} onChange={e => setDec({ ...dec, days: e.target.value.replace(/\D/g, '') })} /></Field>}
            {c.claimedAmount != null && <Field label="Giá trị chấp nhận" error={errors.awardedAmount}><Input inputMode="decimal" value={dec.amount} onChange={e => setDec({ ...dec, amount: e.target.value })} /></Field>}
          </div>}
          <Field label="Ngày trả lời" required error={errors.decidedOn}><Input type="date" value={dec.on} max={today()} onChange={e => setDec({ ...dec, on: e.target.value })} /></Field>
          <Field label="Nội dung trả lời" required error={errors.note}><Textarea value={dec.note} onChange={e => setDec({ ...dec, note: e.target.value })} maxLength={2000} /></Field>
        </div>}
      </FormDialog>
      <ConfirmDialog open={dlg === 'close'} onClose={() => setDlg(null)} title={actions.includes('cancel') ? 'Hủy hồ sơ khiếu nại' : 'Rút hồ sơ khiếu nại'} confirmLabel="Xác nhận" tone="danger" requireReason
        message="Hồ sơ không bị xóa; trạng thái và lý do được lưu và ghi nhật ký."
        onConfirm={async r => { set(await contractIntelApi.closeClaim(c.id, r, c.rowVersion)); toast.success('Đã cập nhật hồ sơ.'); }} />
    </Card>
  );
}

export function ClaimsTab({ contractId }: { contractId: number }) {
  const { q, reload } = useContractIntel(contractId);
  const qc = useQueryClient();
  const canEvent = useCan(P.ctr.eventManage);
  const canClaim = useCan(P.ctr.claimManage);
  const [dlg, setDlg] = useState<null | 'event' | 'claim'>(null);
  const [open, setOpen] = useState<number | null>(null);
  const [notice, setNotice] = useState<ContractEventDto | null>(null);
  const [closing, setClosing] = useState<ContractEventDto | null>(null);
  const [e, setE] = useState({ type: 'EMPLOYER_DELAY', title: '', description: '', date: today(), days: '', amount: '' });
  const [n, setN] = useState({ on: today(), ref: '' });
  const [cl, setCl] = useState({ type: 'TIME' as ClaimType, title: '', basis: '', amount: '', days: '', clauses: [] as number[], events: [] as number[] });
  const d = q.data;
  if (!d) return <Loading q={q} />;
  const inForce = ['ACTIVE', 'SUSPENDED', 'COMPLETED'].includes(d.status);
  const confirmed = d.clauses.filter(x => x.status === 'USER_CONFIRMED');
  const changed = () => { reload(); if (open) qc.invalidateQueries({ queryKey: ['contract-claim', open] }); };
  const toggle = (list: number[], id: number) => list.includes(id) ? list.filter(x => x !== id) : [...list, id];
  return (
    <div className="space-y-4">
      <Alert tone="info">AI chỉ soạn hồ sơ NHÁP. Thông báo sự kiện và hồ sơ khiếu nại luôn do người có thẩm quyền gửi; hệ thống chỉ ghi nhận ngày gửi và số công văn.</Alert>
      <Card>
        <CardHeader title="Sự kiện hợp đồng" subtitle={d.noticeDays != null ? `Hạn thông báo theo điều khoản đã xác nhận: ${d.noticeDays} ngày kể từ ngày xảy ra.` : 'Chưa có điều khoản thời hạn thông báo đã xác nhận – hạn thông báo chưa được tính.'}
          actions={canEvent && inForce && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => { setE({ type: 'EMPLOYER_DELAY', title: '', description: '', date: today(), days: '', amount: '' }); setDlg('event'); }}>Ghi sự kiện</Button>} />
        {d.events.length === 0 ? <EmptyState title="Chưa có sự kiện" /> : (
          <ul className="divide-y divide-line">{d.events.map(x => {
            const b = noticeBadge(x.status, x.noticeDueDate, d.today);
            return (
              <li key={x.id} className="flex flex-wrap items-center gap-2 px-4 py-3 text-sm">
                <div className="min-w-0 flex-1"><p className="font-medium">{x.eventNo} · {x.title}</p>
                  <p className="text-xs text-ink-muted">{eventTypes[x.eventType]} · xảy ra {fmtDate(x.eventDate)}{x.impactDays != null && ` · ảnh hưởng ${x.impactDays} ngày`}
                    {x.noticeDueDate && ` · hạn thông báo ${fmtDate(x.noticeDueDate)}`}{x.notifiedOn && ` · đã thông báo ${fmtDate(x.notifiedOn)} (${x.noticeReference})`}</p></div>
                {b && <Badge tone={b.tone}>{b.label}</Badge>}
                <Badge tone={eventStatus[x.status].tone}>{eventStatus[x.status].label}</Badge>
                {canEvent && x.status === 'RECORDED' && <Button size="sm" variant="secondary" onClick={() => { setN({ on: today(), ref: '' }); setNotice(x); }}>Ghi nhận đã thông báo</Button>}
                {canEvent && x.status !== 'CLOSED' && <Button size="sm" variant="ghost" onClick={() => setClosing(x)}>Đóng</Button>}
              </li>);
          })}</ul>)}
      </Card>
      <Card>
        <CardHeader title="Hồ sơ khiếu nại" subtitle="Cần ít nhất một điều khoản đã xác nhận và một sự kiện/tài liệu làm căn cứ trước khi trình duyệt."
          actions={canClaim && inForce && <Button size="sm" variant="secondary" icon={<ScrollText className="h-4 w-4" />} onClick={() => { setCl({ type: 'TIME', title: '', basis: '', amount: '', days: '', clauses: [], events: [] }); setDlg('claim'); }}>Lập hồ sơ</Button>} />
        {d.claims.length === 0 ? <EmptyState title="Chưa có hồ sơ khiếu nại" /> : (
          <ul className="divide-y divide-line">{d.claims.map(x => (
            <li key={x.id}><button type="button" aria-expanded={open === x.id} onClick={() => setOpen(open === x.id ? null : x.id)} className="flex w-full flex-wrap items-center gap-2 px-4 py-3 text-left text-sm hover:bg-slate-50">
              <span className="font-medium">{x.claimNo}</span><span className="min-w-0 flex-1 truncate">{x.title}</span>
              {x.aiDrafted && <Badge tone="warning">AI soạn nháp</Badge>}
              <span className="whitespace-nowrap tabular-nums">{x.claimedDays != null && `${x.claimedDays} ngày `}{x.claimedAmount != null && fmtMoney(x.claimedAmount, d.currencyCode)}</span>
              <Badge tone={claimStatus[x.status].tone}>{claimStatus[x.status].label}</Badge>
            </button></li>))}</ul>)}
      </Card>
      {open != null && <ClaimPanel id={open} data={d} onChanged={reload} />}

      <FormDialog open={dlg === 'event'} onClose={() => setDlg(null)} title="Ghi sự kiện hợp đồng" submitLabel="Ghi nhận"
        description={d.noticeDays != null ? `Hạn gửi thông báo sẽ là ngày xảy ra + ${d.noticeDays} ngày (theo điều khoản đã xác nhận).` : undefined}
        onSubmit={async () => {
          await contractIntelApi.createEvent(contractId, { eventType: e.type, title: e.title, description: e.description, eventDate: e.date, impactDays: e.days ? Number(e.days) : null, impactAmount: e.amount ? parseNumber(e.amount) : null, fieldIssueId: null });
          toast.success('Đã ghi sự kiện.'); changed();
        }}>
        {errors => <div className="space-y-3">
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Loại sự kiện" error={errors.eventType}><Select value={e.type} onChange={x => setE({ ...e, type: x.target.value })}>{Object.entries(eventTypes).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
            <Field label="Ngày xảy ra" required error={errors.eventDate}><Input type="date" value={e.date} max={today()} onChange={x => setE({ ...e, date: x.target.value })} /></Field>
          </div>
          <Field label="Tiêu đề" required error={errors.title}><Input value={e.title} onChange={x => setE({ ...e, title: x.target.value })} maxLength={255} /></Field>
          <Field label="Mô tả" required error={errors.description}><Textarea value={e.description} onChange={x => setE({ ...e, description: x.target.value })} maxLength={4000} /></Field>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Ảnh hưởng (ngày)" error={errors.impactDays}><Input inputMode="numeric" value={e.days} onChange={x => setE({ ...e, days: x.target.value.replace(/\D/g, '') })} /></Field>
            <Field label="Ảnh hưởng (giá trị)" error={errors.impactAmount}><Input inputMode="decimal" value={e.amount} onChange={x => setE({ ...e, amount: x.target.value })} /></Field>
          </div>
        </div>}
      </FormDialog>
      <FormDialog open={!!notice} onClose={() => setNotice(null)} title="Ghi nhận đã gửi thông báo" submitLabel="Ghi nhận" size="sm"
        description="Chỉ ghi nhận sau khi thông báo đã thực sự được gửi cho bên kia."
        onSubmit={async () => { await contractIntelApi.recordNotice(notice!.id, n.on, n.ref, notice!.rowVersion); toast.success('Đã ghi nhận thông báo.'); changed(); }}>
        {errors => <div className="space-y-3">
          <Field label="Ngày gửi" required error={errors.notifiedOn}><Input type="date" value={n.on} max={today()} onChange={x => setN({ ...n, on: x.target.value })} /></Field>
          <Field label="Số công văn / tham chiếu" required error={errors.reference}><Input value={n.ref} onChange={x => setN({ ...n, ref: x.target.value })} maxLength={255} /></Field>
        </div>}
      </FormDialog>
      <ConfirmDialog open={!!closing} onClose={() => setClosing(null)} title="Đóng sự kiện" confirmLabel="Đóng" requireReason message={closing ? `Sự kiện ${closing.eventNo}.` : ''}
        onConfirm={async r => { await contractIntelApi.closeEvent(closing!.id, r, closing!.rowVersion); toast.success('Đã đóng sự kiện.'); changed(); }} />
      <FormDialog open={dlg === 'claim'} onClose={() => setDlg(null)} title="Lập hồ sơ khiếu nại (nháp)" submitLabel="Lưu nháp" size="lg"
        onSubmit={async () => {
          const created = await contractIntelApi.createClaim(contractId, {
            claimType: cl.type, title: cl.title, basis: cl.basis, claimedAmount: cl.type === 'TIME' ? null : cl.amount ? parseNumber(cl.amount) : null,
            claimedDays: cl.type === 'COST' ? null : cl.days ? Number(cl.days) : null,
            evidence: [...cl.clauses.map(id => ({ evidenceType: 'CLAUSE', refId: id, note: null })), ...cl.events.map(id => ({ evidenceType: 'EVENT', refId: id, note: null }))],
          });
          toast.success(`Đã lập hồ sơ ${created.claimNo}.`); reload(); setOpen(created.id);
        }}>
        {errors => <div className="space-y-3">
          <div className="grid gap-3 sm:grid-cols-3">
            <Field label="Loại" error={errors.claimType}><Select value={cl.type} onChange={x => setCl({ ...cl, type: x.target.value as ClaimType })}>{Object.entries(claimTypes).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
            {cl.type !== 'COST' && <Field label="Số ngày gia hạn" required error={errors.claimedDays}><Input inputMode="numeric" value={cl.days} onChange={x => setCl({ ...cl, days: x.target.value.replace(/\D/g, '') })} /></Field>}
            {cl.type !== 'TIME' && <Field label="Giá trị yêu cầu" required error={errors.claimedAmount}><Input inputMode="decimal" value={cl.amount} onChange={x => setCl({ ...cl, amount: x.target.value })} /></Field>}
          </div>
          <Field label="Tiêu đề" required error={errors.title}><Input value={cl.title} onChange={x => setCl({ ...cl, title: x.target.value })} maxLength={255} /></Field>
          <Field label="Lập luận / căn cứ" required error={errors.basis}><Textarea rows={5} value={cl.basis} onChange={x => setCl({ ...cl, basis: x.target.value })} /></Field>
          <fieldset className="space-y-1"><legend className="text-sm font-medium">Điều khoản đã xác nhận</legend>
            {confirmed.length === 0 ? <p className="text-sm text-ink-muted">Chưa có điều khoản đã xác nhận.</p> : confirmed.map(x => (
              <Checkbox key={x.id} label={`${x.clauseRef ? `${x.clauseRef} · ` : ''}${x.title}`} checked={cl.clauses.includes(x.id)} onChange={() => setCl({ ...cl, clauses: toggle(cl.clauses, x.id) })} />))}
          </fieldset>
          {d.events.length > 0 && <fieldset className="space-y-1"><legend className="text-sm font-medium">Sự kiện</legend>
            {d.events.map(x => <Checkbox key={x.id} label={`${x.eventNo} · ${x.title}`} checked={cl.events.includes(x.id)} onChange={() => setCl({ ...cl, events: toggle(cl.events, x.id) })} />)}
          </fieldset>}
        </div>}
      </FormDialog>
    </div>
  );
}

export type { ValueUnit };
