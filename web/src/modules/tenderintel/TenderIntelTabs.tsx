import { useEffect, useRef, useState, type ReactNode } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Archive, BookOpenCheck, Check, FileSearch, FileUp, Gavel, Plus, Quote, RefreshCcw, RotateCcw, Scale, Settings2, X } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, Checkbox, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Textarea, toast } from '../../design-system';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { useCan } from '../../hooks/usePermission';
import { tenderIntelApi } from '../../services/tenderIntelApi';
import { HttpError } from '../../services/http';
import type {
  BidCriterionDto, BidEvaluationDto, BidFloorDto, BidFloorOverview, Compliance, PricingScenarioDto, RequirementDto, TenderIntelDto, TenderPricingDto,
} from '../../types/tenderintel';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtMoney, fmtNumber, fmtPercent, parseNumber } from '../../utils/format';
import { highlight } from '../contractintel/labels';
import {
  analysisStatus, categories, compliance as complianceLabels, components, evaluationStatus, gapSeverity, lineBasis, recommendation, reqStatus, scenarioTypes, units, valueText,
} from './labels';

const READABLE = ['.pdf', '.docx', '.xlsx', '.txt'];
const textSource: Record<string, string> = { PDF_TEXT: 'PDF có chữ', DOCX: 'Word', XLSX: 'Excel', TEXT: 'Văn bản', NONE: 'Không có chữ' };
const errMsg = (e: unknown) => (e instanceof Error ? e.message : String(e));

/** Dialog whose submit shows server validation next to the fields and any other error at the bottom. */
function FormDialog({ open, onClose, title, description, submitLabel, onSubmit, children, size = 'md' }: {
  open: boolean; onClose: () => void; title: string; description?: ReactNode; submitLabel: string; size?: 'sm' | 'md' | 'lg';
  onSubmit: () => Promise<unknown>; children: (errors: Record<string, string>) => ReactNode;
}) {
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useEffect(() => { if (open) { setErrors({}); setErr(undefined); } }, [open]);
  const submit = async () => {
    setBusy(true); setErr(undefined);
    try { await onSubmit(); onClose(); }
    catch (e) {
      if (e instanceof HttpError && Object.keys(e.fieldErrors).length) setErrors(e.fieldErrors);
      setErr(errMsg(e));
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

function useIntel(tenderId: number) {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['tender-intel', tenderId], queryFn: () => tenderIntelApi.get(tenderId) });
  return { q, reload: () => qc.invalidateQueries({ queryKey: ['tender-intel', tenderId] }) };
}

function Loading({ q }: { q: { isLoading: boolean; error: unknown; refetch: () => unknown } }) {
  if (q.isLoading) return <PageLoader />;
  return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
}

// ============================================================================ requirements

function PageViewer({ analysisId, pageNo, quote, onClose }: { analysisId: number; pageNo: number; quote: string | null; onClose: () => void }) {
  const [page, setPage] = useState(pageNo);
  const q = useQuery({ queryKey: ['tender-page', analysisId, page], queryFn: () => tenderIntelApi.page(analysisId, page) });
  const mark = useRef<HTMLElement>(null);
  useEffect(() => { mark.current?.scrollIntoView?.({ block: 'center' }); }, [q.data]);
  const parts = q.data ? highlight(q.data.content, page === pageNo ? quote : null) : null;
  return (
    <Modal open onClose={onClose} title={`Trang ${page}${q.data ? ` / ${q.data.pageCount}` : ''}`} size="lg"
      description={quote && page === pageNo && q.data && !parts ? 'Không tìm thấy trích dẫn trên trang này.' : 'Văn bản đúng như được trích xuất từ hồ sơ mời thầu.'}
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

export function RequirementCard({ r, canConfirm, canAssess, onConfirm, onReject, onAssess, onView }: {
  r: RequirementDto; canConfirm: boolean; canAssess: boolean; onConfirm: (r: RequirementDto) => void; onReject: (r: RequirementDto) => void;
  onAssess: (r: RequirementDto) => void; onView: (r: RequirementDto) => void;
}) {
  const st = reqStatus[r.status];
  const co = complianceLabels[r.compliance];
  return (
    <li className="space-y-2 px-4 py-3" data-testid={`requirement-${r.id}`}>
      <div className="flex flex-wrap items-center gap-2">
        <span className="font-medium">{r.title}</span>
        <Badge>{categories[r.category] ?? r.category}</Badge>
        <Badge tone={st.tone}>{st.label}</Badge>
        {r.isMandatory && <Badge tone="danger">Bắt buộc</Badge>}
        {r.source === 'USER' && <Badge tone="neutral">Nhập tay</Badge>}
        {r.status === 'USER_CONFIRMED' && <Badge tone={co.tone}>{co.label}</Badge>}
        <span className="ml-auto whitespace-nowrap text-sm font-semibold tabular-nums">{valueText(r.value, r.unit)}</span>
      </div>
      {r.quote && (
        <blockquote className="flex gap-2 border-l-4 border-primary/40 bg-slate-50 px-3 py-2 text-sm italic text-ink">
          <Quote className="mt-0.5 h-4 w-4 shrink-0 text-ink-muted" aria-hidden /><span>“{r.quote}”</span>
        </blockquote>)}
      <div className="flex flex-wrap items-center gap-x-3 gap-y-1 text-xs text-ink-muted">
        {r.fileName && <span>{r.fileName}</span>}
        {r.pageNo != null && <span>Trang {r.pageNo}</span>}
        {r.confidence != null && <span>Độ tin cậy AI {Math.round(r.confidence * 100)}%</span>}
        {r.reviewedByName && <span>{r.status === 'REJECTED' ? 'Loại' : 'Xác nhận'} bởi {r.reviewedByName} · {fmtDateTime(r.reviewedAt)}</span>}
        {r.responsibleName && <span>Phụ trách: {r.responsibleName}{r.dueDate ? ` · hạn ${fmtDate(r.dueDate)}` : ''}</span>}
      </div>
      {r.summary && <p className="text-sm">{r.summary}</p>}
      {r.checkNote && <p className="text-xs text-warning-700">Kiểm tra máy: {r.checkNote}</p>}
      {r.reviewNote && <p className="text-xs text-ink-muted">Ghi chú: {r.reviewNote}</p>}
      {r.complianceNote && <p className="text-xs text-ink-muted">Đáp ứng: {r.complianceNote}</p>}
      <div className="flex flex-wrap gap-2">
        {r.analysisId != null && r.pageNo != null && <Button size="sm" variant="ghost" icon={<FileSearch className="h-4 w-4" />} onClick={() => onView(r)}>Xem trang gốc</Button>}
        {canConfirm && r.status === 'AI_EXTRACTED' && <>
          <Button size="sm" icon={<Check className="h-4 w-4" />} onClick={() => onConfirm(r)}>Xác nhận</Button>
          <Button size="sm" variant="secondary" icon={<X className="h-4 w-4" />} onClick={() => onReject(r)}>Loại</Button>
        </>}
        {canAssess && r.status === 'USER_CONFIRMED' && <Button size="sm" variant="secondary" icon={<Scale className="h-4 w-4" />} onClick={() => onAssess(r)}>Đánh giá đáp ứng</Button>}
        {canConfirm && r.status === 'USER_CONFIRMED' && <Button size="sm" variant="ghost" onClick={() => onReject(r)}>Loại yêu cầu</Button>}
      </div>
    </li>
  );
}

function ValueFields({ value, unit, onValue, onUnit, errors }: { value: string; unit: string; onValue: (v: string) => void; onUnit: (u: string) => void; errors: Record<string, string> }) {
  return (
    <div className="grid grid-cols-2 gap-3">
      <Field label="Giá trị" error={errors.value} hint="Đúng như số ghi trong trích dẫn"><Input inputMode="decimal" value={value} onChange={e => onValue(e.target.value)} /></Field>
      <Field label="Đơn vị" error={errors.unit}>
        <Select value={unit} onChange={e => onUnit(e.target.value)}><option value="">— Không có —</option>{Object.entries(units).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>
      </Field>
    </div>
  );
}

function ConfirmRequirementDialog({ req, onClose, onDone }: { req: RequirementDto | null; onClose: () => void; onDone: () => void }) {
  const [cat, setCat] = useState(''); const [title, setTitle] = useState(''); const [value, setValue] = useState(''); const [unit, setUnit] = useState('');
  const [mandatory, setMandatory] = useState(false); const [note, setNote] = useState('');
  useEffect(() => {
    if (req) { setCat(req.category); setTitle(req.title); setValue(req.value != null ? String(req.value) : ''); setUnit(req.unit ?? ''); setMandatory(req.isMandatory); setNote(''); }
  }, [req]);
  return (
    <FormDialog open={!!req} onClose={onClose} title="Xác nhận yêu cầu" submitLabel="Xác nhận"
      description="Đối chiếu với trích dẫn và trang gốc. Có thể sửa nhóm, tiêu đề, giá trị; trích dẫn là bằng chứng nên không sửa được."
      onSubmit={async () => {
        const v = value.trim() ? parseNumber(value) : null;
        await tenderIntelApi.confirm(req!.id, { category: cat, title, value: v, unit: v == null ? null : unit || null, isMandatory: mandatory, note: note.trim() || null, rowVersion: req!.rowVersion });
        toast.success('Đã xác nhận yêu cầu.'); onDone();
      }}>
      {errors => <div className="space-y-3">
        {req?.quote && <blockquote className="border-l-4 border-primary/40 bg-slate-50 px-3 py-2 text-sm italic">“{req.quote}”</blockquote>}
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Nhóm yêu cầu" error={errors.category}><Select value={cat} onChange={e => setCat(e.target.value)}>{Object.entries(categories).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
          <Field label="Tiêu đề" required error={errors.title}><Input value={title} onChange={e => setTitle(e.target.value)} maxLength={255} /></Field>
        </div>
        <ValueFields value={value} unit={unit} onValue={setValue} onUnit={setUnit} errors={errors} />
        <Checkbox label="Yêu cầu bắt buộc (không đáp ứng sẽ bị loại)" checked={mandatory} onChange={setMandatory} />
        <Field label="Ghi chú xác nhận" error={errors.note} hint="Bắt buộc khi giá trị khác con số trong trích dẫn">
          <Textarea value={note} onChange={e => setNote(e.target.value)} maxLength={1000} />
        </Field>
      </div>}
    </FormDialog>
  );
}

function ComplianceDialog({ req, onClose, onDone }: { req: RequirementDto | null; onClose: () => void; onDone: () => void }) {
  const [c, setC] = useState<Compliance>('UNASSESSED'); const [note, setNote] = useState(''); const [due, setDue] = useState('');
  useEffect(() => { if (req) { setC(req.compliance === 'UNASSESSED' ? 'MET' : req.compliance); setNote(req.complianceNote ?? ''); setDue(req.dueDate ?? ''); } }, [req]);
  return (
    <FormDialog open={!!req} onClose={onClose} title="Đánh giá khả năng đáp ứng" submitLabel="Lưu đánh giá" size="sm"
      description={req?.title}
      onSubmit={async () => {
        await tenderIntelApi.compliance(req!.id, { compliance: c, note: note.trim() || null, responsibleUserId: req!.responsibleUserId, dueDate: due || null, rowVersion: req!.rowVersion });
        toast.success('Đã lưu đánh giá đáp ứng.'); onDone();
      }}>
      {errors => <div className="space-y-3">
        <Field label="Mức đáp ứng" error={errors.compliance}>
          <Select value={c} onChange={e => setC(e.target.value as Compliance)}>{Object.entries(complianceLabels).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select>
        </Field>
        <Field label="Căn cứ / phương án" error={errors.note} hint="Bắt buộc khi chưa đáp ứng, đáp ứng một phần hoặc không áp dụng"><Textarea value={note} onChange={e => setNote(e.target.value)} maxLength={1000} /></Field>
        <Field label="Hạn hoàn thành" error={errors.dueDate}><Input type="date" value={due} onChange={e => setDue(e.target.value)} /></Field>
      </div>}
    </FormDialog>
  );
}

function ManualRequirementDialog({ tenderId, open, onClose, onDone }: { tenderId: number; open: boolean; onClose: () => void; onDone: () => void }) {
  const [cat, setCat] = useState('QUALIFICATION'); const [title, setTitle] = useState(''); const [quote, setQuote] = useState('');
  const [value, setValue] = useState(''); const [unit, setUnit] = useState(''); const [mandatory, setMandatory] = useState(false);
  useEffect(() => { if (open) { setTitle(''); setQuote(''); setValue(''); setUnit(''); setMandatory(false); } }, [open]);
  return (
    <FormDialog open={open} onClose={onClose} title="Nhập yêu cầu" submitLabel="Lưu yêu cầu"
      description="Yêu cầu do người nhập được coi là đã xác nhận và ghi tên người nhập."
      onSubmit={async () => {
        const v = value.trim() ? parseNumber(value) : null;
        await tenderIntelApi.addRequirement(tenderId, { category: cat, title, quote: quote.trim() || null, summary: null, value: v, unit: v == null ? null : unit || null, isMandatory: mandatory });
        toast.success('Đã thêm yêu cầu.'); onDone();
      }}>
      {errors => <div className="space-y-3">
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Nhóm yêu cầu" error={errors.category}><Select value={cat} onChange={e => setCat(e.target.value)}>{Object.entries(categories).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
          <Field label="Tiêu đề" required error={errors.title}><Input value={title} onChange={e => setTitle(e.target.value)} maxLength={255} /></Field>
        </div>
        <Field label="Trích dẫn / căn cứ" error={errors.quote}><Textarea value={quote} onChange={e => setQuote(e.target.value)} maxLength={3000} /></Field>
        <ValueFields value={value} unit={unit} onValue={setValue} onUnit={setUnit} errors={errors} />
        <Checkbox label="Yêu cầu bắt buộc" checked={mandatory} onChange={setMandatory} />
      </div>}
    </FormDialog>
  );
}

export function RequirementsTab({ tenderId }: { tenderId: number }) {
  const { q, reload } = useIntel(tenderId);
  const canAnalyze = useCan(P.tnd.documentAnalyze);
  const canConfirm = useCan(P.tnd.requirementConfirm);
  const canAssess = useCan(P.tnd.manage);
  const canUpload = useCan(P.doc.upload);
  const [docId, setDocId] = useState('');
  const [busy, setBusy] = useState(false);
  const [confirming, setConfirming] = useState<RequirementDto | null>(null);
  const [rejecting, setRejecting] = useState<RequirementDto | null>(null);
  const [assessing, setAssessing] = useState<RequirementDto | null>(null);
  const [viewing, setViewing] = useState<RequirementDto | null>(null);
  const [manual, setManual] = useState(false);
  const [showRejected, setShowRejected] = useState(false);
  const fileRef = useRef<HTMLInputElement>(null);
  const d = q.data;
  useEffect(() => { if (d && !docId && d.documents[0]) setDocId(String(d.documents[0].documentId)); }, [d, docId]);
  if (!d) return <Loading q={q} />;

  const analyze = async () => {
    setBusy(true);
    try {
      const a = await tenderIntelApi.analyze(tenderId, Number(docId));
      if (a.status === 'ANALYZED') toast.success(`Đã đọc: ${a.keptCount} yêu cầu chờ xác nhận, loại ${a.discardedCount} trích dẫn không khớp hồ sơ.`);
      else toast.info(a.message ?? analysisStatus[a.status].label);
      reload();
    } catch (e) { toast.error(errMsg(e)); } finally { setBusy(false); }
  };
  const upload = async (file: File) => {
    if (!READABLE.some(x => file.name.toLowerCase().endsWith(x))) { toast.error('Chỉ đọc được tệp PDF, Word (.docx), Excel (.xlsx) hoặc .txt.'); return; }
    setBusy(true);
    try { const doc = await tenderIntelApi.uploadFile(tenderId, file, `Hồ sơ mời thầu ${d.packageCode}`); setDocId(String(doc.id)); toast.success('Đã tải tệp hồ sơ.'); reload(); }
    catch (e) { toast.error(errMsg(e)); } finally { setBusy(false); if (fileRef.current) fileRef.current.value = ''; }
  };
  const pending = d.requirements.filter(r => r.status === 'AI_EXTRACTED');
  const confirmed = d.requirements.filter(r => r.status === 'USER_CONFIRMED');
  const rejected = d.requirements.filter(r => r.status === 'REJECTED');
  const card = (r: RequirementDto) => (
    <RequirementCard key={r.id} r={r} canConfirm={canConfirm} canAssess={canAssess} onConfirm={setConfirming} onReject={setRejecting} onAssess={setAssessing} onView={setViewing} />
  );

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title="Đọc hồ sơ mời thầu"
          subtitle="AI đề xuất yêu cầu kèm trích dẫn nguyên văn, tệp và số trang. Máy tự loại trích dẫn không có trong hồ sơ; chỉ yêu cầu do người xác nhận mới được dùng."
          actions={canConfirm && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setManual(true)}>Nhập yêu cầu</Button>} />
        <CardBody className="space-y-3">
          {d.documents.length === 0 ? <p className="text-sm text-ink-muted">Chưa có tệp hồ sơ (PDF có chữ, Word, Excel hoặc .txt) gắn với gói thầu này.</p> : (
            <div className="flex flex-wrap items-end gap-2">
              <Field label="Tệp hồ sơ" className="min-w-0 flex-1">
                <Select value={docId} onChange={e => setDocId(e.target.value)}>{d.documents.map(x => <option key={x.documentId} value={x.documentId}>{x.documentNo} · {x.fileName} (v{x.currentVersionNo})</option>)}</Select>
              </Field>
              {canAnalyze && <Button icon={<BookOpenCheck className="h-4 w-4" />} loading={busy} disabled={!docId} onClick={analyze}>Đọc yêu cầu</Button>}
            </div>)}
          {canUpload && canAnalyze && <>
            <input ref={fileRef} type="file" accept=".pdf,.docx,.xlsx,.txt" className="sr-only" id="tnd-file" aria-label="Chọn tệp hồ sơ mời thầu"
              onChange={e => e.target.files?.[0] && upload(e.target.files[0])} />
            <Button size="sm" variant="ghost" icon={<FileUp className="h-4 w-4" />} disabled={busy} onClick={() => fileRef.current?.click()}>Tải tệp hồ sơ</Button>
          </>}
          {d.analyses.length > 0 && (
            <ul className="divide-y divide-line rounded-lg border border-line text-sm" aria-label="Các lượt đọc">
              {d.analyses.slice(0, 5).map(a => (
                <li key={a.id} className="flex flex-wrap items-center gap-2 px-3 py-2">
                  <Badge tone={analysisStatus[a.status].tone}>{analysisStatus[a.status].label}</Badge>
                  <span className="font-medium">{a.fileName}</span><span className="text-ink-muted">v{a.versionNo} · {textSource[a.textSource] ?? a.textSource} · {a.pageCount} trang</span>
                  {a.proposedCount > 0 && <span className="text-ink-muted">AI đề xuất {a.proposedCount}, giữ {a.keptCount}, loại {a.discardedCount}</span>}
                  <span className="ml-auto text-xs text-ink-muted">{a.createdByName} · {fmtDateTime(a.createdAt)}</span>
                  {a.message && <p className="w-full text-xs text-ink-muted">{a.message}</p>}
                </li>))}
            </ul>)}
        </CardBody>
      </Card>

      <ChecklistCard d={d} />

      <Card>
        <CardHeader title={`Chờ xác nhận (${pending.length})`} subtitle="Đối chiếu từng trích dẫn với trang gốc trước khi xác nhận." />
        {pending.length === 0 ? <EmptyState title="Không có yêu cầu chờ xác nhận" /> : <ul className="divide-y divide-line">{pending.map(card)}</ul>}
      </Card>
      <Card>
        <CardHeader title={`Đã xác nhận (${confirmed.length})`} subtitle={`Đáp ứng ${d.met} · chưa đáp ứng ${d.notMet}`} />
        {confirmed.length === 0 ? <EmptyState title="Chưa có yêu cầu đã xác nhận" /> : <ul className="divide-y divide-line">{confirmed.map(card)}</ul>}
      </Card>
      {rejected.length > 0 && (
        <Card>
          <CardHeader title={`Đã loại (${rejected.length})`} subtitle="Gồm trích dẫn máy kiểm tra loại (không có nguyên văn trong hồ sơ) và yêu cầu người loại."
            actions={<Button size="sm" variant="ghost" aria-expanded={showRejected} onClick={() => setShowRejected(s => !s)}>{showRejected ? 'Ẩn' : 'Xem'}</Button>} />
          {showRejected && <ul className="divide-y divide-line">{rejected.map(card)}</ul>}
        </Card>)}

      <ConfirmRequirementDialog req={confirming} onClose={() => setConfirming(null)} onDone={reload} />
      <ComplianceDialog req={assessing} onClose={() => setAssessing(null)} onDone={reload} />
      <ConfirmDialog open={!!rejecting} onClose={() => setRejecting(null)} title="Loại yêu cầu" confirmLabel="Loại" tone="danger" requireReason reasonLabel="Lý do loại"
        message="Yêu cầu bị loại không được dùng trong checklist và đánh giá dự thầu; vẫn được lưu để đối chiếu."
        onConfirm={async r => { await tenderIntelApi.reject(rejecting!.id, r, rejecting!.rowVersion); toast.success('Đã loại yêu cầu.'); reload(); }} />
      <ManualRequirementDialog tenderId={tenderId} open={manual} onClose={() => setManual(false)} onDone={reload} />
      {viewing && viewing.analysisId != null && viewing.pageNo != null && <PageViewer analysisId={viewing.analysisId} pageNo={viewing.pageNo} quote={viewing.quote} onClose={() => setViewing(null)} />}
    </div>
  );
}

function ChecklistCard({ d }: { d: TenderIntelDto }) {
  return (
    <Card>
      <CardHeader title="Checklist hồ sơ dự thầu" subtitle={`Tính từ yêu cầu đã xác nhận · ${fmtDateTime(d.asOf)}`} />
      {d.gaps.length === 0 ? <EmptyState title="Không phát hiện thiếu sót" description="Checklist chỉ dựa trên yêu cầu đã xác nhận." /> : (
        <ul className="divide-y divide-line" aria-label="Thiếu sót">
          {d.gaps.map((g, i) => (
            <li key={i} className="flex flex-wrap items-start gap-2 px-4 py-2.5 text-sm">
              <Badge tone={gapSeverity[g.severity].tone}>{gapSeverity[g.severity].label}</Badge>
              <span className="min-w-[12rem] flex-1">{g.message}</span>
              {g.category && <span className="w-full text-xs text-ink-muted sm:w-auto">{categories[g.category] ?? g.category}</span>}
            </li>))}
        </ul>)}
    </Card>
  );
}

// ============================================================================ bid / no-bid

function CriteriaDialog({ open, onClose }: { open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['tender-criteria'], queryFn: tenderIntelApi.criteria, enabled: open });
  const [rows, setRows] = useState<BidCriterionDto[]>([]);
  useEffect(() => { if (open && q.data) setRows(q.data.criteria.filter(c => c.isActive)); }, [open, q.data]);
  const total = rows.reduce((s, r) => s + (Number(r.weight) || 0), 0);
  const set = (i: number, p: Partial<BidCriterionDto>) => setRows(rs => rs.map((r, k) => (k === i ? { ...r, ...p } : r)));
  return (
    <FormDialog open={open} onClose={onClose} title="Tiêu chí đánh giá dự thầu" submitLabel="Lưu tiêu chí" size="lg"
      description="Áp dụng cho các lượt đánh giá mới của công ty. Tổng trọng số các tiêu chí phải bằng 100."
      onSubmit={async () => {
        await tenderIntelApi.saveCriteria(rows.map((r, i) => ({ code: r.code, name: r.name, guidance: r.guidance, weight: Number(r.weight) || 0, isKnockout: r.isKnockout, sortOrder: (i + 1) * 10, isActive: true })));
        toast.success('Đã lưu tiêu chí.'); qc.invalidateQueries({ queryKey: ['tender-criteria'] });
      }}>
      {errors => q.isLoading ? <PageLoader /> : <div className="space-y-3">
        {q.data && !q.data.configured && <Alert tone="info">Đang dùng bộ tiêu chí mặc định – lưu để áp dụng riêng cho công ty.</Alert>}
        {errors.criteria && <Alert tone="danger">{errors.criteria}</Alert>}
        <ul className="space-y-2">
          {rows.map((r, i) => (
            <li key={i} className="grid gap-2 rounded-lg border border-line p-2 sm:grid-cols-[1fr_6rem_auto_auto] sm:items-end">
              <Field label={`Tiêu chí ${i + 1}`}><Input value={r.name} onChange={e => set(i, { name: e.target.value })} maxLength={200} /></Field>
              <Field label="Trọng số"><Input inputMode="decimal" value={String(r.weight)} onChange={e => set(i, { weight: parseNumber(e.target.value) ?? 0 })} /></Field>
              <Checkbox label="Loại trực tiếp" checked={r.isKnockout} onChange={v => set(i, { isKnockout: v })} />
              <Button size="sm" variant="ghost" icon={<X className="h-4 w-4" />} onClick={() => setRows(rs => rs.filter((_, k) => k !== i))} aria-label={`Bỏ ${r.name}`}>Bỏ</Button>
            </li>))}
        </ul>
        <div className="flex flex-wrap items-center justify-between gap-2">
          <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />}
            onClick={() => setRows(rs => [...rs, { id: null, code: '', name: '', guidance: null, weight: 0, isKnockout: false, sortOrder: 0, isActive: true }])}>Thêm tiêu chí</Button>
          <span className={`text-sm font-medium ${total === 100 ? 'text-success' : 'text-danger'}`} role="status">Tổng trọng số: {fmtNumber(total)} / 100</span>
        </div>
      </div>}
    </FormDialog>
  );
}

function EvaluationCard({ e, onChanged }: { e: BidEvaluationDto; onChanged: () => void }) {
  const canScore = useCan(P.tnd.bidEvaluate);
  const canDecide = useCan(P.tnd.bidApprove);
  const draft = e.status === 'DRAFT';
  const [scores, setScores] = useState<Record<number, { score: string; note: string }>>({});
  const [busy, setBusy] = useState(false);
  const [deciding, setDeciding] = useState<null | 'BID' | 'NO_BID'>(null);
  useEffect(() => {
    setScores(Object.fromEntries(e.scores.map(s => [s.criterionId, { score: s.score != null ? String(s.score) : '', note: s.note ?? '' }])));
  }, [e]);
  const dirty = e.scores.some(s => (scores[s.criterionId]?.score ?? '') !== (s.score != null ? String(s.score) : '') || (scores[s.criterionId]?.note ?? '') !== (s.note ?? ''));
  const save = async () => {
    setBusy(true);
    try {
      await tenderIntelApi.score(e.id, e.scores.map(s => {
        const v = scores[s.criterionId];
        return { criterionId: s.criterionId, score: v?.score ? Number(v.score) : null, note: v?.note.trim() || null };
      }), e.rowVersion);
      toast.success('Đã lưu điểm.'); onChanged();
    } catch (x) { toast.error(errMsg(x)); } finally { setBusy(false); }
  };
  const refresh = async () => {
    setBusy(true);
    try { await tenderIntelApi.refreshFacts(e.id); toast.success('Đã cập nhật dữ kiện.'); onChanged(); } catch (x) { toast.error(errMsg(x)); } finally { setBusy(false); }
  };
  const rec = e.recommendation ? recommendation[e.recommendation] : null;
  return (
    <Card>
      <CardHeader title={`Lượt đánh giá #${e.evaluationNo}`} subtitle={`${e.createdByName ?? ''} · ${fmtDateTime(e.createdAt)}`}
        actions={<div className="flex flex-wrap items-center gap-2">
          <Badge tone={evaluationStatus[e.status].tone}>{evaluationStatus[e.status].label}</Badge>
          {draft && canScore && <Button size="sm" variant="ghost" icon={<RefreshCcw className="h-4 w-4" />} disabled={busy} onClick={refresh}>Cập nhật dữ kiện</Button>}
        </div>} />
      <CardBody className="space-y-4">
        <div className="grid gap-3 sm:grid-cols-3">
          <div><p className="text-xs text-ink-muted">Điểm tổng</p><p className="text-2xl font-semibold tabular-nums">{e.score != null ? fmtNumber(e.score) : '—'}<span className="text-sm text-ink-muted"> / 100</span></p></div>
          <div><p className="text-xs text-ink-muted">Đã chấm</p><p className="text-lg font-semibold tabular-nums">{fmtPercent(e.assessedWeightPct)}</p><p className="text-xs text-ink-muted">trọng số</p></div>
          <div><p className="text-xs text-ink-muted">Khuyến nghị</p>{rec ? <Badge tone={rec.tone} className="mt-1">{rec.label}</Badge> : <span>—</span>}</div>
        </div>
        {(e.reasons.length > 0 || e.conditions.length > 0) && (
          <div className="grid gap-3 md:grid-cols-2">
            {e.reasons.length > 0 && <div><p className="text-sm font-medium">Lý do</p><ul className="mt-1 list-disc space-y-1 pl-5 text-sm" aria-label="Lý do khuyến nghị">{e.reasons.map((r, i) => <li key={i}>{r}</li>)}</ul></div>}
            {e.conditions.length > 0 && <div><p className="text-sm font-medium">Điều kiện kèm theo</p><ul className="mt-1 list-disc space-y-1 pl-5 text-sm">{e.conditions.map((r, i) => <li key={i}>{r}</li>)}</ul></div>}
          </div>)}
        {e.decision && (
          <Alert tone={e.decision === 'BID' ? 'success' : 'warning'}>
            Quyết định: <strong>{e.decision === 'BID' ? 'Dự thầu' : 'Không dự thầu'}</strong> – {e.decidedByName} · {fmtDateTime(e.decidedAt)}{e.decisionNote ? `. ${e.decisionNote}` : ''}
          </Alert>)}

        <div className="overflow-x-auto">
          <table className="w-full min-w-[640px] text-left text-sm">
            <caption className="sr-only">Điểm theo tiêu chí</caption>
            <thead className="bg-slate-50 text-xs uppercase text-ink-muted">
              <tr><th className="px-3 py-2">Tiêu chí</th><th className="px-3 py-2 text-right">Trọng số</th><th className="px-3 py-2">Dữ kiện hệ thống</th><th className="px-3 py-2">Điểm (0–5)</th><th className="px-3 py-2">Ghi chú</th></tr>
            </thead>
            <tbody className="divide-y divide-line">
              {e.scores.map(s => {
                const v = scores[s.criterionId] ?? { score: '', note: '' };
                return (
                  <tr key={s.criterionId} className="align-top">
                    <td className="px-3 py-2 font-medium">{s.name}{s.isKnockout && <Badge tone="danger" className="ml-2">Loại trực tiếp</Badge>}</td>
                    <td className="px-3 py-2 text-right tabular-nums">{fmtNumber(s.weight)}</td>
                    <td className="px-3 py-2 text-xs text-ink-muted">{s.facts ?? '—'}{s.suggestedScore != null && <span className="block text-ink">Gợi ý: {s.suggestedScore}</span>}</td>
                    <td className="px-3 py-2">
                      {draft && canScore ? (
                        <Select aria-label={`Điểm ${s.name}`} value={v.score} onChange={x => setScores(m => ({ ...m, [s.criterionId]: { ...v, score: x.target.value } }))} className="w-24 min-w-[5.5rem]">
                          <option value="">—</option>{[0, 1, 2, 3, 4, 5].map(n => <option key={n} value={n}>{n}</option>)}
                        </Select>) : <span className="tabular-nums">{s.score ?? '—'}</span>}
                    </td>
                    <td className="px-3 py-2">
                      {draft && canScore ? <Input aria-label={`Ghi chú ${s.name}`} value={v.note} maxLength={1000} onChange={x => setScores(m => ({ ...m, [s.criterionId]: { ...v, note: x.target.value } }))} />
                        : <span className="text-xs">{s.note ?? ''}</span>}
                    </td>
                  </tr>);
              })}
            </tbody>
          </table>
        </div>
        {draft && (
          <div className="flex flex-wrap gap-2">
            {canScore && <Button loading={busy} disabled={!dirty} onClick={save}>Lưu điểm</Button>}
            {canDecide && <>
              <Button variant="secondary" icon={<Gavel className="h-4 w-4" />} disabled={dirty} onClick={() => setDeciding('BID')}>Quyết định dự thầu</Button>
              <Button variant="ghost" disabled={dirty} onClick={() => setDeciding('NO_BID')}>Quyết định không dự thầu</Button>
            </>}
          </div>)}
        {draft && !canDecide && <p className="text-xs text-ink-muted">Quyết định dự thầu do người có quyền phê duyệt thực hiện. AI và hệ thống chỉ khuyến nghị.</p>}
      </CardBody>
      <ConfirmDialog open={!!deciding} onClose={() => setDeciding(null)} requireReason reasonLabel="Lý do quyết định"
        title={deciding === 'BID' ? 'Quyết định dự thầu' : 'Quyết định không dự thầu'} confirmLabel="Ghi quyết định" tone={deciding === 'NO_BID' ? 'danger' : 'primary'}
        message={`Khuyến nghị hiện tại: ${rec?.label ?? 'chưa có'}. Quyết định được ghi tên người quyết định và không sửa được.`}
        onConfirm={async r => { await tenderIntelApi.decide(e.id, deciding!, r, e.rowVersion); toast.success('Đã ghi quyết định.'); onChanged(); }} />
    </Card>
  );
}

export function BidTab({ tenderId }: { tenderId: number }) {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['tender-bid', tenderId], queryFn: () => tenderIntelApi.evaluations(tenderId) });
  const canEvaluate = useCan(P.tnd.bidEvaluate);
  const canCriteria = useCan(P.tnd.criteriaManage);
  const [criteria, setCriteria] = useState(false);
  const [busy, setBusy] = useState(false);
  const [history, setHistory] = useState(false);
  if (!q.data) return <Loading q={q} />;
  const reload = () => qc.invalidateQueries({ queryKey: ['tender-bid', tenderId] });
  const current = q.data.find(e => e.status !== 'SUPERSEDED');
  const older = q.data.filter(e => e !== current);
  const create = async () => {
    setBusy(true);
    try { await tenderIntelApi.createEvaluation(tenderId); toast.success('Đã tạo lượt đánh giá.'); reload(); } catch (e) { toast.error(errMsg(e)); } finally { setBusy(false); }
  };
  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title="Đánh giá Bid / No-Bid"
          subtitle="Chấm điểm theo tiêu chí có trọng số; hệ thống điền dữ kiện từ hồ sơ, lịch sử và năng lực. Mỗi khuyến nghị đều kèm lý do; quyết định cuối cùng do người có thẩm quyền."
          actions={<div className="flex flex-wrap gap-2">
            {canCriteria && <Button size="sm" variant="ghost" icon={<Settings2 className="h-4 w-4" />} onClick={() => setCriteria(true)}>Tiêu chí</Button>}
            {canEvaluate && current?.status !== 'DRAFT' && <Button size="sm" icon={<Plus className="h-4 w-4" />} loading={busy} onClick={create}>{current ? 'Đánh giá lại' : 'Tạo đánh giá'}</Button>}
          </div>} />
      </Card>
      {current ? <EvaluationCard e={current} onChanged={reload} /> : <EmptyState title="Chưa có đánh giá" description="Tạo lượt đánh giá để chấm theo tiêu chí của công ty." />}
      {older.length > 0 && (
        <Card>
          <CardHeader title={`Lượt trước (${older.length})`} actions={<Button size="sm" variant="ghost" aria-expanded={history} onClick={() => setHistory(h => !h)}>{history ? 'Ẩn' : 'Xem'}</Button>} />
          {history && <ul className="divide-y divide-line">{older.map(e => (
            <li key={e.id} className="flex flex-wrap items-center gap-2 px-4 py-2 text-sm">
              <span className="font-medium">#{e.evaluationNo}</span><Badge tone={evaluationStatus[e.status].tone}>{evaluationStatus[e.status].label}</Badge>
              {e.recommendation && <Badge tone={recommendation[e.recommendation].tone}>{recommendation[e.recommendation].label}</Badge>}
              <span className="tabular-nums">{e.score != null ? `${fmtNumber(e.score)} điểm` : ''}</span>
              {e.decision && <span>· Quyết định: {e.decision === 'BID' ? 'Dự thầu' : 'Không dự thầu'} ({e.decidedByName})</span>}
              <span className="ml-auto text-xs text-ink-muted">{fmtDateTime(e.createdAt)}</span>
            </li>))}</ul>}
        </Card>)}
      <CriteriaDialog open={criteria} onClose={() => setCriteria(false)} />
    </div>
  );
}

// ============================================================================ pricing

const PRESET: Record<string, { overhead: number; contingency: number; profit: number }> = {
  COMPETITIVE: { overhead: 4, contingency: 2, profit: 3 }, TARGET: { overhead: 5, contingency: 3, profit: 6 },
  SAFE: { overhead: 6, contingency: 5, profit: 8 }, RISK: { overhead: 5, contingency: 8, profit: 6 },
};

function ScenarioDialog({ tenderId, data, scenario, open, onClose, onDone }: {
  tenderId: number; data: TenderPricingDto; scenario: PricingScenarioDto | null; open: boolean; onClose: () => void; onDone: () => void;
}) {
  const [f, setF] = useState({ name: '', type: 'TARGET', estimateId: '', overhead: '5', contingency: '3', insurance: '0', profit: '6', vat: '8', discount: '0', note: '' });
  const [lines, setLines] = useState<{ component: string; amount: string; note: string }[]>([]);
  useEffect(() => {
    if (!open) return;
    if (scenario) {
      setF({ name: scenario.scenarioName, type: scenario.scenarioType, estimateId: scenario.estimateId ? String(scenario.estimateId) : '', overhead: String(scenario.companyOverheadPct),
        contingency: String(scenario.contingencyPct), insurance: String(scenario.insurancePct), profit: String(scenario.profitPct), vat: String(scenario.vatPct),
        discount: String(scenario.commercialDiscountPct ?? 0), note: scenario.note ?? '' });
      setLines(scenario.lines.filter(l => l.basis === 'MANUAL').map(l => ({ component: l.component, amount: String(l.amount), note: l.note ?? '' })));
    } else {
      const est = data.estimates.find(e => e.status === 'APPROVED') ?? data.estimates[0];
      setF({ name: '', type: 'TARGET', estimateId: est ? String(est.id) : '', overhead: '5', contingency: '3', insurance: '0', profit: '6', vat: '8', discount: '0', note: '' });
      setLines([]);
    }
  }, [open, scenario]); // eslint-disable-line react-hooks/exhaustive-deps -- reset only when the dialog opens, not when the list refetches
  const pick = (type: string) => {
    const p = PRESET[type];
    setF(x => ({ ...x, type, ...(scenario ? {} : { overhead: String(p.overhead), contingency: String(p.contingency), profit: String(p.profit) }) }));
  };
  const n = (s: string) => parseNumber(s) ?? 0;
  return (
    <FormDialog open={open} onClose={onClose} title={scenario ? 'Sửa kịch bản giá' : 'Tạo kịch bản giá'} submitLabel="Lưu kịch bản" size="lg"
      description="Chi phí trực tiếp lấy từ dự toán đã chọn (theo nhóm chi phí); có thể bổ sung khoản nhập tay cho nhóm dự toán chưa có. Tỷ lệ gợi ý theo loại kịch bản chỉ là điểm xuất phát – người lập phải xem lại."
      onSubmit={async () => {
        const input = {
          scenarioName: f.name, scenarioType: f.type, estimateId: f.estimateId ? Number(f.estimateId) : null,
          lines: lines.filter(l => l.amount.trim()).map(l => ({ component: l.component, amount: n(l.amount), note: l.note.trim() || null })),
          companyOverheadPct: n(f.overhead), contingencyPct: n(f.contingency), insurancePct: n(f.insurance), profitPct: n(f.profit), vatPct: n(f.vat), note: f.note.trim() || null,
          commercialDiscountPct: n(f.discount),
        };
        if (scenario) await tenderIntelApi.updateScenario(scenario.id, { ...input, rowVersion: scenario.rowVersion });
        else await tenderIntelApi.createScenario(tenderId, input);
        toast.success('Đã lưu kịch bản giá.'); onDone();
      }}>
      {errors => <div className="space-y-3">
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Tên kịch bản" required error={errors.scenarioName}><Input value={f.name} onChange={e => { const v = e.target.value; setF(x => ({ ...x, name: v })); }} maxLength={200} /></Field>
          <Field label="Loại kịch bản" error={errors.scenarioType}>
            <Select value={f.type} onChange={e => pick(e.target.value)}>{Object.entries(scenarioTypes).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>
          </Field>
        </div>
        <Field label="Dự toán làm cơ sở" error={errors.estimateId} hint={data.estimates.length === 0 ? 'Gói thầu chưa có dự toán – nhập chi phí tay bên dưới' : undefined}>
          <Select value={f.estimateId} onChange={e => { const v = e.target.value; setF(x => ({ ...x, estimateId: v })); }}>
            <option value="">— Không dùng dự toán —</option>
            {data.estimates.map(e => <option key={e.id} value={e.id}>{e.estimateNo} · {e.status} · chi phí trực tiếp {fmtMoney(e.directCost)}</option>)}
          </Select>
        </Field>
        <div className="grid grid-cols-2 gap-3 sm:grid-cols-6">
          <Field label="Quản lý DN (%)" error={errors.companyOverheadPct}><Input inputMode="decimal" value={f.overhead} onChange={e => { const v = e.target.value; setF(x => ({ ...x, overhead: v })); }} /></Field>
          <Field label="Dự phòng (%)" error={errors.contingencyPct}><Input inputMode="decimal" value={f.contingency} onChange={e => { const v = e.target.value; setF(x => ({ ...x, contingency: v })); }} /></Field>
          <Field label="Bảo hiểm (%)" error={errors.insurancePct}><Input inputMode="decimal" value={f.insurance} onChange={e => { const v = e.target.value; setF(x => ({ ...x, insurance: v })); }} /></Field>
          <Field label="Lợi nhuận (%)" error={errors.profitPct}><Input inputMode="decimal" value={f.profit} onChange={e => { const v = e.target.value; setF(x => ({ ...x, profit: v })); }} /></Field>
          <Field label="VAT (%)" error={errors.vatPct}><Input inputMode="decimal" value={f.vat} onChange={e => { const v = e.target.value; setF(x => ({ ...x, vat: v })); }} /></Field>
          <Field label="Chiết khấu TM (%)" error={errors.commercialDiscountPct} hint="Giảm trên giá chưa VAT">
            <Input inputMode="decimal" value={f.discount} onChange={e => { const v = e.target.value; setF(x => ({ ...x, discount: v })); }} /></Field>
        </div>
        <div className="space-y-2">
          <p className="text-sm font-medium">Khoản nhập tay</p>
          {errors.lines && <p className="text-sm text-danger">{errors.lines}</p>}
          {lines.map((l, i) => (
            <div key={i} className="grid gap-2 sm:grid-cols-[12rem_10rem_1fr_auto] sm:items-end">
              <Field label="Nhóm chi phí"><Select value={l.component} onChange={e => setLines(ls => ls.map((x, k) => (k === i ? { ...x, component: e.target.value } : x)))}>
                {Object.entries(components).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
              <Field label="Số tiền"><Input inputMode="decimal" value={l.amount} onChange={e => setLines(ls => ls.map((x, k) => (k === i ? { ...x, amount: e.target.value } : x)))} /></Field>
              <Field label="Căn cứ"><Input value={l.note} maxLength={500} onChange={e => setLines(ls => ls.map((x, k) => (k === i ? { ...x, note: e.target.value } : x)))} /></Field>
              <Button size="sm" variant="ghost" icon={<X className="h-4 w-4" />} onClick={() => setLines(ls => ls.filter((_, k) => k !== i))}>Bỏ</Button>
            </div>))}
          <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setLines(ls => [...ls, { component: 'OTHER', amount: '', note: '' }])}>Thêm khoản</Button>
        </div>
        <Field label="Ghi chú" error={errors.note}><Textarea value={f.note} onChange={e => { const v = e.target.value; setF(x => ({ ...x, note: v })); }} maxLength={1000} /></Field>
      </div>}
    </FormDialog>
  );
}

function ScenarioCard({ s, canManage, canPropose, onEdit, onChanged, onPropose }: {
  s: PricingScenarioDto; canManage: boolean; canPropose: boolean; onEdit: (s: PricingScenarioDto) => void; onChanged: () => void; onPropose: (s: PricingScenarioDto) => void;
}) {
  const f = s.figures;
  const [sens, setSens] = useState(false);
  const hasMaterial = s.lines.some(l => l.component === 'MATERIAL' && l.amount > 0);
  const points = s.sensitivity.filter(p => hasMaterial || p.driver !== 'MATERIAL');
  const row = (l: string, v: number, strong = false) => (
    <div className="flex justify-between gap-2"><dt className="text-ink-muted">{l}</dt><dd className={`whitespace-nowrap tabular-nums ${strong ? 'font-semibold' : ''}`}>{fmtMoney(v)}</dd></div>
  );
  const toggle = async () => {
    try {
      if (s.status === 'ACTIVE') await tenderIntelApi.archiveScenario(s.id, s.rowVersion); else await tenderIntelApi.restoreScenario(s.id, s.rowVersion);
      onChanged();
    } catch (e) { toast.error(errMsg(e)); }
  };
  return (
    <Card data-testid={`scenario-${s.id}`}>
      <CardHeader title={s.scenarioName} subtitle={`${scenarioTypes[s.scenarioType] ?? s.scenarioType}${s.estimateNo ? ` · dự toán ${s.estimateNo}` : ''} · ${s.createdByName ?? ''}`}
        actions={<div className="flex flex-wrap gap-2">
          {s.status === 'ARCHIVED' && <Badge tone="neutral">Đã lưu trữ</Badge>}
          {canManage && s.status === 'ACTIVE' && <Button size="sm" variant="ghost" onClick={() => onEdit(s)}>Sửa</Button>}
          {canManage && <Button size="sm" variant="ghost" icon={s.status === 'ACTIVE' ? <Archive className="h-4 w-4" /> : <RotateCcw className="h-4 w-4" />} onClick={toggle}>{s.status === 'ACTIVE' ? 'Lưu trữ' : 'Khôi phục'}</Button>}
          {canPropose && s.status === 'ACTIVE' && <Button size="sm" icon={<Gavel className="h-4 w-4" />} onClick={() => onPropose(s)}>Trình giá theo kịch bản</Button>}
        </div>} />
      <CardBody className="space-y-3">
        <div className="grid grid-cols-2 gap-3">
          <div><p className="text-xs text-ink-muted">Giá dự thầu (gồm VAT)</p><p className="whitespace-nowrap text-lg font-semibold tabular-nums">{fmtMoney(f.bidPrice)}</p></div>
          <div><p className="text-xs text-ink-muted">Biên lợi nhuận</p><p className="text-lg font-semibold tabular-nums">{f.marginPct != null ? fmtPercent(f.marginPct) : '—'}</p></div>
          <div><p className="text-xs text-ink-muted">Tổng chi phí</p><p className="whitespace-nowrap font-semibold tabular-nums">{fmtMoney(f.totalCost)}</p></div>
          <div><p className="text-xs text-ink-muted">Giá hòa vốn (chưa VAT)</p><p className="whitespace-nowrap font-semibold tabular-nums">{fmtMoney(f.breakEvenPriceExclVat)}</p></div>
        </div>
        {s.belowFloor && (s.floorExceptionCovers
          ? <Alert tone="warning">Giá dưới giá sàn nội bộ – đã có ngoại lệ được duyệt cho mức giá này.</Alert>
          : <Alert tone="danger">Giá dưới giá sàn nội bộ đã duyệt – không trình được nếu chưa có ngoại lệ giá sàn được duyệt.</Alert>)}
        {s.vsPackageValuePct != null && <p className="text-sm text-ink-muted">So với giá gói thầu: {s.vsPackageValuePct > 0 ? '+' : ''}{fmtPercent(s.vsPackageValuePct)}</p>}
        <div className="grid gap-4 md:grid-cols-2">
          <dl className="space-y-1 text-sm" aria-label="Thành phần chi phí">
            {s.lines.map(l => (
              <div key={`${l.component}-${l.basis}`} className="flex justify-between gap-2">
                <dt className="text-ink-muted">{components[l.component] ?? l.component} <span className="text-xs">({lineBasis[l.basis]})</span></dt><dd className="whitespace-nowrap tabular-nums">{fmtMoney(l.amount)}</dd>
              </div>))}
            {row('Chi phí trực tiếp', f.costBase, true)}
          </dl>
          <dl className="space-y-1 text-sm" aria-label="Cấu thành giá">
            {row(`Quản lý DN ${fmtNumber(s.companyOverheadPct)}%`, f.companyOverhead)}
            {row(`Dự phòng ${fmtNumber(s.contingencyPct)}%`, f.contingency)}
            {row(`Bảo hiểm ${fmtNumber(s.insurancePct)}%`, f.insurance)}
            {f.discount > 0 ? <>
              {row(`Lợi nhuận kế hoạch ${fmtNumber(s.profitPct)}%`, f.listPriceExclVat - f.totalCost)}
              {row('Giá trước chiết khấu', f.listPriceExclVat)}
              {row(`Chiết khấu thương mại ${fmtNumber(s.commercialDiscountPct)}%`, -f.discount)}
              {row('Lợi nhuận sau chiết khấu', f.profit)}
            </> : row(`Lợi nhuận ${fmtNumber(s.profitPct)}%`, f.profit)}
            {row('Giá chưa VAT', f.priceExclVat, true)}
            {row(`VAT ${fmtNumber(s.vatPct)}%`, f.vat)}
          </dl>
        </div>
        <Button size="sm" variant="ghost" aria-expanded={sens} onClick={() => setSens(x => !x)}>{sens ? 'Ẩn độ nhạy' : 'Xem độ nhạy'}</Button>
        {sens && (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[480px] text-left text-sm">
              <caption className="pb-1 text-left text-xs text-ink-muted">Lợi nhuận khi chi phí biến động, giữ nguyên giá dự thầu</caption>
              <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-3 py-2">Biến động</th><th className="px-3 py-2 text-right">Tổng chi phí</th><th className="px-3 py-2 text-right">Lợi nhuận</th><th className="px-3 py-2 text-right">Biên</th></tr></thead>
              <tbody className="divide-y divide-line">{points.map((p, i) => (
                <tr key={i}>
                  <td className="px-3 py-1.5">{p.driver === 'MATERIAL' ? 'Giá vật tư' : 'Toàn bộ chi phí trực tiếp'} {p.changePct > 0 ? '+' : ''}{p.changePct}%</td>
                  <td className="whitespace-nowrap px-3 py-1.5 text-right tabular-nums">{fmtMoney(p.totalCost)}</td>
                  <td className={`whitespace-nowrap px-3 py-1.5 text-right tabular-nums ${p.profit < 0 ? 'text-danger' : ''}`}>{fmtMoney(p.profit)}</td>
                  <td className="px-3 py-1.5 text-right tabular-nums">{p.marginPct != null ? fmtPercent(p.marginPct) : '—'}</td>
                </tr>))}</tbody>
            </table>
            {!hasMaterial && <p className="mt-1 text-xs text-ink-muted">Chưa tách riêng chi phí vật tư (dự toán chưa gắn mã chi phí) – chỉ phân tích biến động toàn bộ chi phí trực tiếp.</p>}
          </div>)}
        {s.note && <p className="text-xs text-ink-muted">Ghi chú: {s.note}</p>}
      </CardBody>
    </Card>
  );
}

const floorStatus: Record<BidFloorDto['status'], { label: string; tone: 'neutral' | 'success' | 'warning' | 'danger' }> = {
  PENDING: { label: 'Chờ duyệt', tone: 'warning' }, APPROVED: { label: 'Đã duyệt', tone: 'success' }, REJECTED: { label: 'Từ chối', tone: 'danger' },
  SUPERSEDED: { label: 'Đã thay thế', tone: 'neutral' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};

function FloorRequestDialog({ tenderId, kind, floor, scenarios, open, onClose, onDone }: {
  tenderId: number; kind: 'FLOOR' | 'EXCEPTION'; floor: number | null; scenarios: PricingScenarioDto[]; open: boolean; onClose: () => void; onDone: (o: BidFloorOverview) => void;
}) {
  const [f, setF] = useState({ amount: '', basis: '', scenarioId: '' });
  useEffect(() => { if (open) setF({ amount: '', basis: '', scenarioId: '' }); }, [open]);
  const exception = kind === 'EXCEPTION';
  return (
    <FormDialog open={open} onClose={onClose} title={exception ? 'Đề nghị ngoại lệ giá sàn' : 'Đề xuất giá sàn nội bộ'} submitLabel="Gửi đề xuất"
      description={exception
        ? `Mức giá thấp nhất được phép dưới giá sàn ${floor != null ? fmtMoney(floor) : ''} (gồm VAT), kèm lý do. Người khác có quyền duyệt giá sàn sẽ duyệt.`
        : 'Giá dự thầu thấp nhất (gồm VAT) công ty chấp nhận cho gói thầu này, kèm căn cứ. Người đề xuất không tự duyệt được.'}
      onSubmit={async () => {
        const input = { amount: parseNumber(f.amount) ?? 0, basis: f.basis, scenarioId: f.scenarioId ? Number(f.scenarioId) : null };
        const o = exception ? await tenderIntelApi.requestFloorException(tenderId, input) : await tenderIntelApi.requestFloor(tenderId, input);
        toast.success('Đã gửi đề xuất – chờ duyệt.'); onDone(o);
      }}>
      {errors => <div className="space-y-3">
        <Field label={exception ? 'Giá thấp nhất được phép (gồm VAT)' : 'Giá sàn (gồm VAT)'} required error={errors.amount}>
          <Input inputMode="numeric" value={f.amount} onChange={e => { const v = e.target.value; setF(x => ({ ...x, amount: v })); }} /></Field>
        <Field label={exception ? 'Lý do ngoại lệ' : 'Căn cứ'} required error={errors.basis}>
          <Textarea value={f.basis} maxLength={1000} onChange={e => { const v = e.target.value; setF(x => ({ ...x, basis: v })); }} /></Field>
        <Field label="Kịch bản giá tham chiếu" error={errors.scenarioId}>
          <Select value={f.scenarioId} onChange={e => { const v = e.target.value; setF(x => ({ ...x, scenarioId: v })); }}>
            <option value="">— Không —</option>
            {scenarios.map(s => <option key={s.id} value={s.id}>{s.scenarioName} · {fmtMoney(s.figures.bidPrice)}</option>)}
          </Select></Field>
      </div>}
    </FormDialog>
  );
}

function FloorRow({ r, o, onChanged }: { r: BidFloorDto; o: BidFloorOverview; onChanged: (o: BidFloorOverview) => void }) {
  const [rejecting, setRejecting] = useState(false);
  const [note, setNote] = useState('');
  const st = floorStatus[r.status];
  const mine = r.requestedBy === o.userId;
  const act = async (fn: () => Promise<BidFloorOverview>, msg: string) => {
    try { onChanged(await fn()); toast.success(msg); } catch (e) { toast.error(errMsg(e)); }
  };
  return (
    <li className="space-y-1 px-4 py-3 text-sm" data-testid={`bid-floor-${r.id}`}>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <span className="font-semibold tabular-nums">{r.kind === 'EXCEPTION' ? 'Ngoại lệ: ' : ''}{fmtMoney(r.amount)}</span>
        <Badge tone={st.tone}>{st.label}</Badge>
      </div>
      <p className="text-ink-muted">{r.basis}</p>
      <p className="text-xs text-ink-muted">
        Đề xuất: {r.requestedByName ?? '—'} · {fmtDateTime(r.requestedAt)}{r.scenarioName ? ` · kịch bản ${r.scenarioName}` : ''}
        {r.decidedAt && <> · {r.status === 'REJECTED' ? 'Từ chối' : 'Duyệt'}: {r.decidedByName ?? '—'} · {fmtDateTime(r.decidedAt)}</>}
        {r.decisionNote && <> · “{r.decisionNote}”</>}
      </p>
      {r.status === 'PENDING' && <div className="flex flex-wrap gap-2 pt-1">
        {o.canApprove && !mine && <>
          <Button size="sm" icon={<Check className="h-4 w-4" />} onClick={() => act(() => tenderIntelApi.approveFloor(r.id, null, r.rowVersion), 'Đã duyệt.')}>Duyệt</Button>
          <Button size="sm" variant="secondary" icon={<X className="h-4 w-4" />} onClick={() => { setNote(''); setRejecting(true); }}>Từ chối</Button>
        </>}
        {o.canApprove && mine && <span className="text-xs text-ink-muted">Bạn là người đề xuất – người khác phải duyệt.</span>}
        {mine && <Button size="sm" variant="ghost" onClick={() => act(() => tenderIntelApi.cancelFloor(r.id, r.rowVersion), 'Đã hủy đề xuất.')}>Hủy đề xuất</Button>}
      </div>}
      <Modal open={rejecting} onClose={() => setRejecting(false)} title="Từ chối đề xuất" size="sm"
        footer={<><Button variant="secondary" onClick={() => setRejecting(false)}>Hủy bỏ</Button>
          <Button disabled={!note.trim()} onClick={async () => { await act(() => tenderIntelApi.rejectFloor(r.id, note.trim(), r.rowVersion), 'Đã từ chối.'); setRejecting(false); }}>Từ chối</Button></>}>
        <Field label="Lý do" required><Textarea value={note} maxLength={1000} onChange={e => setNote(e.target.value)} /></Field>
      </Modal>
    </li>
  );
}

export function BidFloorCard({ tenderId, scenarios, onChanged }: { tenderId: number; scenarios: PricingScenarioDto[]; onChanged: () => void }) {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['tender-bid-floor', tenderId], queryFn: () => tenderIntelApi.bidFloor(tenderId) });
  const [asking, setAsking] = useState<'FLOOR' | 'EXCEPTION' | null>(null);
  const [history, setHistory] = useState(false);
  if (!q.data) return <Loading q={q} />;
  const o = q.data;
  const changed = (n: BidFloorOverview) => { qc.setQueryData(['tender-bid-floor', tenderId], n); onChanged(); };
  const pendingException = o.exceptions.some(e => e.status === 'PENDING');
  return (
    <Card data-testid="bid-floor">
      <CardHeader title="Giá sàn nội bộ"
        subtitle="Giá dự thầu thấp nhất công ty chấp nhận (gồm VAT). Giá trình duyệt thấp hơn giá sàn bị chặn, trừ khi có ngoại lệ được duyệt. Người đề xuất không tự duyệt."
        actions={o.canRequest && <div className="flex flex-wrap gap-2">
          {!o.pending && <Button size="sm" variant={o.current ? 'secondary' : 'primary'} onClick={() => setAsking('FLOOR')}>{o.current ? 'Đề xuất giá sàn mới' : 'Đề xuất giá sàn'}</Button>}
          {o.current && !pendingException && <Button size="sm" variant="secondary" onClick={() => setAsking('EXCEPTION')}>Đề nghị ngoại lệ</Button>}
        </div>} />
      <CardBody className="grid gap-3 text-sm sm:grid-cols-2">
        <div><p className="text-xs text-ink-muted">Giá sàn đang áp dụng</p><p className="font-semibold tabular-nums">{o.current ? fmtMoney(o.current.amount) : 'Chưa có'}</p></div>
        <div><p className="text-xs text-ink-muted">Giá thấp nhất được trình</p><p className="font-semibold tabular-nums">{o.lowestAllowed != null ? fmtMoney(o.lowestAllowed) : 'Không giới hạn'}</p></div>
      </CardBody>
      {(o.current || o.pending || o.exceptions.length > 0) && (
        <ul className="divide-y divide-line border-t border-line">
          {o.pending && <FloorRow r={o.pending} o={o} onChanged={changed} />}
          {o.current && <FloorRow r={o.current} o={o} onChanged={changed} />}
          {o.exceptions.map(e => <FloorRow key={e.id} r={e} o={o} onChanged={changed} />)}
        </ul>)}
      {o.history.length > 0 && <>
        <div className="border-t border-line px-4 py-2"><Button size="sm" variant="ghost" aria-expanded={history} onClick={() => setHistory(x => !x)}>{history ? 'Ẩn lịch sử' : `Lịch sử (${o.history.length})`}</Button></div>
        {history && <ul className="divide-y divide-line border-t border-line">{o.history.map(h => <FloorRow key={h.id} r={h} o={o} onChanged={changed} />)}</ul>}
      </>}
      <FloorRequestDialog tenderId={tenderId} kind={asking ?? 'FLOOR'} floor={o.current?.amount ?? null} scenarios={scenarios} open={!!asking}
        onClose={() => setAsking(null)} onDone={changed} />
    </Card>
  );
}

export function PricingTab({ tenderId, preparing, onProposed }: { tenderId: number; preparing: boolean; onProposed: () => void }) {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['tender-pricing', tenderId], queryFn: () => tenderIntelApi.pricing(tenderId) });
  const canManage = useCan(P.tnd.pricingManage);
  const canPropose = useCan(P.tnd.manage);
  const [editing, setEditing] = useState<PricingScenarioDto | null>(null);
  const [creating, setCreating] = useState(false);
  const [proposing, setProposing] = useState<PricingScenarioDto | null>(null);
  const [showArchived, setShowArchived] = useState(false);
  if (!q.data) return <Loading q={q} />;
  const d = q.data;
  const reload = () => qc.invalidateQueries({ queryKey: ['tender-pricing', tenderId] });
  const active = d.scenarios.filter(s => s.status === 'ACTIVE');
  const archived = d.scenarios.filter(s => s.status === 'ARCHIVED');
  const card = (s: PricingScenarioDto) => (
    <ScenarioCard key={s.id} s={s} canManage={canManage && preparing} canPropose={canPropose && preparing} onEdit={setEditing} onChanged={reload} onPropose={setProposing} />
  );
  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title="Kịch bản giá dự thầu"
          subtitle="So sánh giá cạnh tranh, mục tiêu, an toàn và theo rủi ro từ cùng dự toán. Trình giá theo kịch bản vẫn đi qua luồng phê duyệt giá; hệ thống không tự nộp thầu."
          actions={canManage && preparing && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setCreating(true)}>Tạo kịch bản</Button>} />
        <CardBody className="grid gap-3 text-sm sm:grid-cols-3">
          <div><p className="text-xs text-ink-muted">Giá gói thầu</p><p className="font-semibold tabular-nums">{fmtMoney(d.estimatedValue)}</p></div>
          <div><p className="text-xs text-ink-muted">Giá dự thầu đã duyệt</p><p className="font-semibold tabular-nums">{d.approvedBidPrice != null ? fmtMoney(d.approvedBidPrice) : '—'}</p></div>
          <div><p className="text-xs text-ink-muted">Dự toán</p><p className="font-semibold">{d.estimates.length}</p></div>
          {d.notes.length > 0 && <ul className="list-disc space-y-1 pl-5 text-xs text-ink-muted sm:col-span-3">{d.notes.map((n, i) => <li key={i}>{n}</li>)}</ul>}
        </CardBody>
      </Card>
      <BidFloorCard tenderId={tenderId} scenarios={active} onChanged={reload} />
      {active.length === 0 ? <EmptyState title="Chưa có kịch bản giá" description={d.estimates.length ? 'Tạo kịch bản từ dự toán của gói thầu.' : 'Lập BOQ và dự toán cho gói thầu trước, hoặc nhập chi phí tay.'} />
        : <div className="grid gap-4 xl:grid-cols-2">{active.map(card)}</div>}
      {d.competitors.length > 0 && (
        <Card>
          <CardHeader title="Giá đối thủ đã biết" subtitle="Từ kết quả mở thầu đã ghi nhận của gói thầu này." />
          <ul className="divide-y divide-line text-sm">{d.competitors.map((c, i) => (
            <li key={i} className="flex justify-between gap-2 px-4 py-2"><span>{c.rank ? `${c.rank}. ` : ''}{c.competitorName}{c.isWinner && <Badge tone="success" className="ml-2">Trúng thầu</Badge>}</span>
              <span className="tabular-nums">{c.bidPrice != null ? fmtMoney(c.bidPrice) : '—'}</span></li>))}</ul>
        </Card>)}
      {archived.length > 0 && (
        <Card>
          <CardHeader title={`Đã lưu trữ (${archived.length})`} actions={<Button size="sm" variant="ghost" aria-expanded={showArchived} onClick={() => setShowArchived(x => !x)}>{showArchived ? 'Ẩn' : 'Xem'}</Button>} />
          {showArchived && <CardBody className="grid gap-4 xl:grid-cols-2">{archived.map(card)}</CardBody>}
        </Card>)}
      <ScenarioDialog tenderId={tenderId} data={d} scenario={editing} open={creating || !!editing} onClose={() => { setCreating(false); setEditing(null); }} onDone={reload} />
      <ConfirmDialog open={!!proposing} onClose={() => setProposing(null)} title="Trình giá theo kịch bản" confirmLabel="Trình phê duyệt"
        message={proposing ? `Trình giá ${fmtMoney(proposing.figures.bidPrice)} theo kịch bản “${proposing.scenarioName}”${proposing.commercialDiscountPct > 0 ? ` (đã gồm chiết khấu thương mại ${fmtNumber(proposing.commercialDiscountPct)}%)` : ''}. Giá chỉ có hiệu lực sau khi được phê duyệt; hệ thống không tự nộp hồ sơ.` : ''}
        onConfirm={async () => {
          await tenderIntelApi.proposePrice(proposing!.id, 0, null);
          toast.success('Đã trình giá – chờ phê duyệt.'); reload(); onProposed();
        }} />
    </div>
  );
}
