import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { PlayCircle } from 'lucide-react';
import { Alert, Badge, Button, Field, Input, Modal, Select } from '../../design-system';
import { EntityPicker, ProjectPicker } from '../../components/EntityPicker';
import { HttpError } from '../../services/http';
import { workflowConfigApi } from '../../services/platformApi';
import type { DefinitionInput, SimulationResult } from '../../types/platform';
import { fmtMoney, parseNumber } from '../../utils/format';
import { approvalMode, approverType, documentType, simulationStatus } from '../../utils/labels';

const pickUsers = async (q: string) => (await workflowConfigApi.candidates(q)).map(u => ({ id: u.id, label: u.fullName, sub: u.userName }));

const routeTypeLabel: Record<string, string> = { start: 'Bắt đầu', approval: 'Bước duyệt', condition: 'Điều kiện', notify: 'Gửi thông báo', approved: 'Đã duyệt', rejected: 'Không duyệt' };

/** Result of a simulation: the path, why steps are skipped, expected approvers after delegation, SLA. */
export function SimulationResultView({ result }: { result: SimulationResult }) {
  return (
    <section aria-label="Kết quả mô phỏng" className="space-y-3">
      <p className="text-sm text-ink">
        {result.definitionId || result.isDraft
          ? <><b>{result.workflowName}</b> <span className="text-ink-muted">({result.isDraft ? 'bản nháp chưa lưu' : `${result.workflowCode} · v${result.versionNo}`})</span></>
          : 'Không có quy trình phù hợp.'}
        {' · '}Người trình: <b>{result.requesterName}</b>{result.amount != null && <> · Giá trị: <b>{fmtMoney(result.amount)}</b></>}
      </p>
      <Alert tone={result.canSubmit ? 'success' : 'danger'}>{result.canSubmit ? 'Chứng từ trình được: mọi bước có người duyệt.' : 'Chứng từ sẽ không trình được với dữ liệu này.'}</Alert>
      {result.route && result.route.length > 0 && (
        <div>
          <h3 className="mb-1 text-sm font-semibold text-ink">Đường đi trên sơ đồ</h3>
          <ol className="flex flex-wrap items-center gap-1 text-sm" aria-label="Đường đi trên sơ đồ">
            {result.route.map((r, i) => (
              <li key={r.nodeId} className="flex items-center gap-1">
                {i > 0 && <span aria-hidden className="text-ink-muted">→</span>}
                <span className="rounded-md bg-slate-100 px-2 py-0.5 text-ink">{r.name ?? routeTypeLabel[r.type] ?? r.type}{r.branch && <span className="text-ink-muted"> ({r.branch})</span>}</span>
              </li>
            ))}
          </ol>
        </div>
      )}
      {result.warnings.length > 0 && <ul className="list-disc space-y-1 pl-5 text-sm text-ink">{result.warnings.map(w => <li key={w}>{w}</li>)}</ul>}
      <ol className="space-y-2" aria-label="Các bước dự kiến">
        {result.steps.map(s => {
          const st = simulationStatus[s.status] ?? { label: s.status, tone: 'neutral' as const };
          const skipped = s.status.startsWith('SKIPPED');
          return (
            <li key={s.stepNo} className="rounded-lg border border-line p-3">
              <div className="flex flex-wrap items-center gap-2">
                <span className="font-medium text-ink">Bước {s.stepNo}. {s.stepName}</span>
                <Badge tone={st.tone}>{st.label}</Badge>
              </div>
              <p className="mt-1 text-sm text-ink-muted">
                {approverType[s.approverType] ?? s.approverType} · {approvalMode[s.approvalMode] ?? s.approvalMode}
                {!skipped && s.requiredApprovals > 0 && ` · cần ${s.requiredApprovals}/${s.approvers.length} người`}
                {s.slaHours != null && ` · SLA ${s.slaHours} giờ`}
              </p>
              {s.conditionText && <p className="mt-1 break-words text-sm text-ink-muted">Điều kiện: {s.conditionText}</p>}
              {s.reason && <p className="mt-1 break-words text-sm text-ink">{s.reason}</p>}
              {s.approvers.length > 0 && (
                <ul className="mt-1 text-sm text-ink" aria-label={`Người duyệt dự kiến bước ${s.stepNo}`}>
                  {s.approvers.map(a => <li key={a.userId}>• {a.fullName}{a.onBehalfOfName && <span className="text-ink-muted"> (thay {a.onBehalfOfName} – đang ủy quyền)</span>}</li>)}
                </ul>
              )}
            </li>
          );
        })}
      </ol>
    </section>
  );
}

/**
 * "Mô phỏng": choose a document type and sample values (or a document already submitted once) and see the path a submission would take.
 * Read only on the server (no instance, task, notification or audit). With <paramref name="draft"/> the unsaved definition from the editor is used.
 */
export function SimulationDialog({ open, onClose, draft, initialType, onResult }: {
  open: boolean; onClose: () => void; draft?: DefinitionInput | null; initialType?: string; onResult?: (r: SimulationResult) => void;
}) {
  const types = useQuery({ queryKey: ['wf-doc-types'], queryFn: workflowConfigApi.documentTypes, enabled: open, staleTime: 3_600_000 });
  const [type, setType] = useState(initialType ?? draft?.documentType ?? 'PURCHASE_REQUEST');
  const docType = draft?.documentType ?? type;
  const fields = useQuery({ queryKey: ['wf-cond-fields', docType], queryFn: () => workflowConfigApi.conditionFields(docType), enabled: open, retry: false });
  const [mode, setMode] = useState<'sample' | 'document'>('sample');
  const [amount, setAmount] = useState('');
  const [project, setProject] = useState<{ id: number | null; label: string | null }>({ id: null, label: null });
  const [requester, setRequester] = useState<{ id: number | null; label: string | null }>({ id: null, label: null });
  const [doc, setDoc] = useState<{ id: number | null; label: string | null }>({ id: null, label: null });
  const [values, setValues] = useState<Record<string, string>>({});
  const [result, setResult] = useState<SimulationResult>();
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const extra = (fields.data ?? []).filter(f => !['amount', 'projectId', 'requesterDepartmentId'].includes(f.field) && f.type === 'enum');

  const run = async () => {
    setErr(undefined); setResult(undefined);
    const amt = amount ? parseNumber(amount) : null;
    if (mode === 'sample' && amount && (amt == null || amt < 0)) return setErr('Giá trị phải là số không âm.');
    if (mode === 'document' && !doc.id) return setErr('Chọn chứng từ đã trình.');
    setBusy(true);
    try {
      const r = await workflowConfigApi.simulate(mode === 'document'
        ? { documentType: docType, documentId: doc.id, draft: draft ?? null }
        : { documentType: docType, amount: amt, projectId: project.id, requesterUserId: requester.id, values, draft: draft ?? null });
      setResult(r); onResult?.(r);
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };

  return (
    <Modal open={open} onClose={onClose} size="lg" title={draft ? 'Mô phỏng bản nháp' : 'Mô phỏng quy trình duyệt'}
      description="Xem trước đường đi, bước bị bỏ qua và người duyệt dự kiến (đã tính ủy quyền). Mô phỏng không tạo yêu cầu duyệt, không gửi thông báo."
      footer={<><Button variant="secondary" onClick={onClose}>Đóng</Button><Button loading={busy} icon={<PlayCircle className="h-4 w-4" />} onClick={run}>Chạy mô phỏng</Button></>}>
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Loại chứng từ">
          <Select value={docType} disabled={!!draft} onChange={e => { setType(e.target.value); setValues({}); setDoc({ id: null, label: null }); setResult(undefined); }}>
            {(types.data ?? [docType]).map(t => <option key={t} value={t}>{documentType[t] ?? t}</option>)}
          </Select>
        </Field>
        <Field label="Dữ liệu mô phỏng">
          <Select value={mode} onChange={e => { setMode(e.target.value as 'sample' | 'document'); setResult(undefined); }}>
            <option value="sample">Giá trị mẫu</option><option value="document">Chứng từ đã trình</option>
          </Select>
        </Field>
        {mode === 'sample' ? <>
          <Field label="Giá trị chứng từ (VND)"><Input inputMode="decimal" value={amount} onChange={e => setAmount(e.target.value)} placeholder="Ví dụ: 50.000.000" /></Field>
          <Field label="Dự án" hint="Trống = chứng từ không gắn dự án"><ProjectPicker value={project.id} valueLabel={project.label} onChange={(id, label) => setProject({ id, label })} /></Field>
          <Field label="Người trình" hint="Trống = chính bạn"><EntityPicker queryKey="wf-sim-requester" search={pickUsers} value={requester.id} valueLabel={requester.label}
            onChange={(id, label) => setRequester({ id, label })} placeholder="Tìm người trình…" /></Field>
          {extra.map(f => (
            <Field key={f.field} label={f.label}>
              <Select value={values[f.field] ?? ''} onChange={e => setValues({ ...values, [f.field]: e.target.value })}>
                <option value="">— Không xác định —</option>{f.options?.map(o => <option key={o.value} value={o.value}>{o.label}</option>)}
              </Select>
            </Field>
          ))}
        </> : (
          <Field label="Chứng từ đã trình" className="sm:col-span-2" hint="Lấy giá trị, dự án, người trình từ lần trình gần nhất; trường riêng của chứng từ đọc từ chứng từ gốc.">
            <EntityPicker queryKey={`wf-sim-doc-${docType}`} value={doc.id} valueLabel={doc.label} onChange={(id, label) => setDoc({ id, label })}
              placeholder="Tìm theo số, tiêu đề…" emptyText="Chưa có chứng từ loại này đã trình duyệt"
              search={async q => (await workflowConfigApi.simulationDocuments(docType, q || undefined)).map(d => ({
                id: d.documentId, label: `${d.documentNo ?? `#${d.documentId}`} – ${d.title ?? ''}`, sub: d.amount != null ? fmtMoney(d.amount) : undefined,
              }))} />
          </Field>
        )}
      </div>
      {err && <Alert tone="danger" className="mt-4">{err}</Alert>}
      {result && <div className="mt-5"><SimulationResultView result={result} /></div>}
    </Modal>
  );
}
