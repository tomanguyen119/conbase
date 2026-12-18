import { useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { ClipboardCheck, Send, ShieldAlert, ShieldCheck } from 'lucide-react';
import { Alert, Badge, Button, Card, CardHeader, Checkbox, EmptyState, Field, Modal, Spinner, Textarea, toast } from '../../design-system';
import { boqSheetApi } from '../../services/estimationApi';
import { HttpError } from '../../services/http';
import type { EstimateReviewDto, QsFinding } from '../../types/estimation';
import { fmtDateTime, fmtMoney } from '../../utils/format';
import { boqStatus, qsFindingCode } from '../../utils/labels';
import { ApprovalCard } from '../purchasing/shared';

/** Submit a dossier version – or, since V081, any BOQ – to the ESTIMATE_VERSION workflow. */
function SubmitDialog({ boqId, open, onClose, onDone }: { boqId: number; open: boolean; onClose: () => void; onDone: (r: EstimateReviewDto) => void }) {
  const [note, setNote] = useState('');
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const run = async () => {
    setBusy(true); setErr(undefined);
    try { const r = await boqSheetApi.submitReview(boqId, note.trim() || null); toast.success('Đã trình duyệt phiên bản dự toán.'); setNote(''); onDone(r); }
    catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="md" title="Trình duyệt phiên bản dự toán"
      description="Phiên bản chuyển sang “Chờ duyệt” và không sửa được cho đến khi được duyệt, từ chối hoặc trả lại. Khi duyệt, phiên bản bị khóa và lưu dấu vân tay nội dung."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} icon={<Send className="h-4 w-4" />} onClick={run}>Trình duyệt</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <Field label="Ghi chú cho người duyệt" hint="Không bắt buộc."><Textarea value={note} maxLength={1000} onChange={e => setNote(e.target.value)} /></Field>
    </Modal>
  );
}

/** Review state of a dossier version: submission, approval, and whether the content still matches what was approved. */
export function EstimateReviewCard({ boqId, onChanged }: { boqId: number; onChanged?: () => void }) {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['boq-review', boqId], queryFn: () => boqSheetApi.review(boqId) });
  const [open, setOpen] = useState(false);
  if (q.isLoading) return <Card><div className="flex items-center gap-2 p-4 text-sm text-ink-muted"><Spinner className="h-4 w-4" />Đang tải trạng thái duyệt…</div></Card>;
  if (q.error || !q.data) return null;
  const r = q.data;
  const st = boqStatus[r.status];
  return (
    <Card data-testid="estimate-review">
      <CardHeader title={r.inDossier ? 'Phê duyệt phiên bản' : 'Phê duyệt BOQ'}
        subtitle="Duyệt qua quy trình phê duyệt nhiều bước đã cấu hình (Quản trị › Quy trình phê duyệt); người lập không tự duyệt."
        actions={r.canSubmit && <Button size="sm" icon={<Send className="h-4 w-4" />} onClick={() => setOpen(true)}>Trình duyệt</Button>} />
      <div className="space-y-3 p-4 text-sm">
        <p className="flex flex-wrap items-center gap-2">Trạng thái <Badge tone={st?.tone}>{st?.label ?? r.status}</Badge>
          {r.isLocked && <Badge tone="primary">Đã khóa</Badge>}
</p>
        {r.submittedAt && <p>Trình bởi <b>{r.submittedByName ?? '—'}</b> lúc {fmtDateTime(r.submittedAt)}</p>}
        {r.approvedAt && <p>Duyệt bởi <b>{r.approvedByName ?? '—'}</b> lúc {fmtDateTime(r.approvedAt)} · giá trị khi duyệt <b className="tabular-nums">{fmtMoney(r.approvedTotal ?? 0)}</b></p>}
        {r.integrity === 'MATCH' && <Alert tone="success"><span className="inline-flex items-center gap-2"><ShieldCheck className="h-4 w-4" aria-hidden />
          Nội dung (dòng, phân tích đơn giá, diễn giải khối lượng) khớp với lúc duyệt.</span></Alert>}
        {r.integrity === 'MISMATCH' && <Alert tone="danger"><span className="inline-flex items-center gap-2"><ShieldAlert className="h-4 w-4" aria-hidden />
          Nội dung hiện tại khác với lúc duyệt – đã bị thay đổi ngoài ứng dụng. Giá trị hiện tại {fmtMoney(r.currentTotal)}. Hãy báo quản trị kiểm tra nhật ký; hệ thống không tự sửa.</span></Alert>}
        {r.approvedFingerprint && <p className="break-all font-mono text-xs text-ink-muted" title="SHA-256 nội dung lúc duyệt">Dấu vân tay: {r.approvedFingerprint}</p>}
      </div>
      {r.reviewInstanceId && <div className="px-4 pb-4"><ApprovalCard type="ESTIMATE_VERSION" id={boqId} title="Quy trình phê duyệt" /></div>}
      <SubmitDialog boqId={boqId} open={open} onClose={() => setOpen(false)}
        onDone={d => { setOpen(false); qc.setQueryData(['boq-review', boqId], d); qc.invalidateQueries({ queryKey: ['boq', boqId] }); qc.invalidateQueries({ queryKey: ['boq-sheet', boqId] }); qc.invalidateQueries({ queryKey: ['wf-doc'] }); onChanged?.(); }} />
    </Card>
  );
}

function FindingRow({ f }: { f: QsFinding }) {
  return (
    <li className="py-3">
      <div className="flex flex-wrap items-center gap-2">
        <Badge tone={f.severity === 'WARNING' ? 'warning' : 'neutral'}>{f.severity === 'WARNING' ? 'Cần xem' : 'Thông tin'}</Badge>
        {f.itemNo && <span className="font-mono text-xs">{f.itemNo}</span>}
        <span className="text-xs text-ink-muted">{qsFindingCode[f.code] ?? f.code}</span>
        <span className="ml-auto text-xs text-ink-muted" title="Độ tin cậy">Độ tin cậy {Math.round(f.confidence * 100)}%</span>
      </div>
      <p className="mt-1 text-sm">{f.message}</p>
      <p className="mt-1 text-xs text-ink-muted"><span className="font-medium">Căn cứ:</span> {f.basis}</p>
      {f.suggestions && f.suggestions.length > 0 && <ul className="mt-1 space-y-0.5 text-xs">{f.suggestions.map(s => (
        <li key={s.normId}><span className="font-mono">{s.normCode}</span> – {s.workName} ({s.uomText}) · {s.setCode} · điểm {s.score.toFixed(2)}</li>))}</ul>}
    </li>
  );
}

/** Read-only QS review of a version: findings with basis and confidence, norm suggestions. Nothing is applied from here. */
export function QsReviewDialog({ boqId, open, onClose }: { boqId: number; open: boolean; onClose: () => void }) {
  const [suggest, setSuggest] = useState(true);
  const [warnOnly, setWarnOnly] = useState(false);
  const q = useQuery({ queryKey: ['qs-review', boqId, suggest], queryFn: () => boqSheetApi.qsReview(boqId, suggest), enabled: open });
  const items = (q.data?.items ?? []).filter(f => !warnOnly || f.severity === 'WARNING');
  return (
    <Modal open={open} onClose={onClose} size="xl" title="Kiểm tra QS"
      description="Gợi ý để người lập xem lại – chỉ đọc: không duyệt, không sửa dự toán hay thư viện định mức, bộ giá."
      footer={<Button variant="secondary" onClick={onClose}>Đóng</Button>}>
      <div data-testid="qs-review">
        <div className="mb-3 flex flex-wrap items-center gap-4">
          <Checkbox label="Gợi ý định mức cho dòng giá nhập tay" checked={suggest} onChange={setSuggest} />
          <Checkbox label="Chỉ mục cần xem" checked={warnOnly} onChange={setWarnOnly} />
        </div>
        {q.isLoading && <p className="flex items-center gap-2 text-sm text-ink-muted"><Spinner className="h-4 w-4" />Đang kiểm tra…</p>}
        {q.error && <Alert tone="danger">{q.error instanceof HttpError ? q.error.message : String(q.error)}</Alert>}
        {q.data && <>
          <p className="mb-2 text-sm">{q.data.lines.toLocaleString('vi-VN')} dòng ({q.data.analysedLines.toLocaleString('vi-VN')} dòng phân tích đơn giá) ·{' '}
            <b>{q.data.warnings}</b> mục cần xem · {q.data.findings - q.data.warnings} mục thông tin</p>
          {items.length === 0 ? <EmptyState icon={<ClipboardCheck className="h-8 w-8" />} title="Không có phát hiện nào" />
            : <ul className="max-h-[55vh] divide-y divide-line overflow-y-auto pr-1">{items.map((f, i) => <FindingRow key={`${f.code}-${f.itemId}-${i}`} f={f} />)}</ul>}
          <ul className="mt-3 list-disc pl-5 text-xs text-ink-muted">{q.data.notes.map(n => <li key={n}>{n}</li>)}</ul>
        </>}
      </div>
    </Modal>
  );
}
