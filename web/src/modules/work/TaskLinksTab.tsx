import { useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Link2, Search, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Checkbox, ErrorState, Field, Input, PageLoader, Select, toast } from '../../design-system';
import { HttpError } from '../../services/http';
import { workLinkApi } from '../../services/workLinkApi';
import type { TaskDetail, TaskLinkKind, TaskLinksView, WbsProposal } from '../../types/work';
import { fmtDate, fmtNumber } from '../../utils/format';

const errText = (e: unknown) => (e instanceof HttpError ? e.message : String(e));
export const linkKindLabel: Record<TaskLinkKind, string> = { RELATED: 'Liên quan', SOURCE: 'Tạo từ bản ghi này', PROGRESS: 'Đề xuất tiến độ' };

/**
 * Rule-based proposal for the task's WBS item: when every task attached to it is done, a person may create a progress report DRAFT through the
 * existing progress flow. Physical progress changes only when someone else verifies that report (ops.progress.verify).
 */
function ProposalBox({ p, projectId, onDone }: { p: WbsProposal; projectId: number; onDone: () => void }) {
  const [pct, setPct] = useState('100'); const [date, setDate] = useState(''); const [note, setNote] = useState(''); const [submit, setSubmit] = useState(true);
  const [busy, setBusy] = useState(false); const [err, setErr] = useState<string>();
  const go = async () => {
    const v = Number(pct.replace(',', '.'));
    if (!Number.isFinite(v) || v <= 0 || v > 100) { setErr('Tiến độ đề xuất phải lớn hơn 0 và không quá 100%.'); return; }
    setBusy(true); setErr(undefined);
    try {
      const r = await workLinkApi.propose({ projectId, wbsItemId: p.wbsItemId, entryDate: date || null, progressPercent: v, note: note.trim() || null, submit });
      toast.success(r.entry.status === 'SUBMITTED' ? 'Đã gửi báo cáo tiến độ chờ xác nhận.' : 'Đã tạo báo cáo tiến độ nháp.');
      onDone();
    } catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  return (
    <section aria-labelledby="wbs-proposal-title" className="space-y-2 rounded-lg border border-line p-3">
      <h3 id="wbs-proposal-title" className="text-sm font-semibold">Hạng mục WBS {p.wbsCode} – {p.wbsName}</h3>
      <p className="text-sm text-ink-muted">
        {p.doneCount}/{p.taskCount} công việc gắn hạng mục đã hoàn thành · tiến độ khối lượng đã xác nhận {fmtNumber(p.verifiedPercent)}%.
      </p>
      <p className="text-xs text-ink-muted">Tiến độ % của công việc không tự cập nhật vào tiến độ khối lượng. Đề xuất chỉ tạo báo cáo tiến độ; người có quyền xác nhận (không phải người lập) mới làm thay đổi tiến độ.</p>
      {!p.ready ? <p className="text-sm">{p.reason}</p> : !p.canPropose
        ? <Alert tone="info">Hạng mục đủ điều kiện đề xuất cập nhật tiến độ – cần người có quyền lập báo cáo tiến độ của dự án.</Alert>
        : (
          <div className="space-y-2">
            {err && <Alert tone="danger">{err}</Alert>}
            <div className="grid gap-2 sm:grid-cols-3">
              <Field label="Tiến độ lũy kế đề xuất (%)"><Input inputMode="decimal" value={pct} onChange={e => setPct(e.target.value)} /></Field>
              <Field label="Ngày báo cáo" hint="Để trống: hôm nay."><Input type="date" value={date} onChange={e => setDate(e.target.value)} /></Field>
              <Field label="Ghi chú"><Input value={note} maxLength={1500} onChange={e => setNote(e.target.value)} /></Field>
            </div>
            <Checkbox label="Gửi xác nhận ngay (người khác xác nhận)" checked={submit} onChange={setSubmit} />
            <Button loading={busy} onClick={go}>Đề xuất cập nhật khối lượng/tiến độ</Button>
          </div>
        )}
    </section>
  );
}

function AddLink({ d, onChanged }: { d: TaskDetail; onChanged: (v: TaskLinksView) => void }) {
  const types = useQuery({ queryKey: ['work', 'link-types'], queryFn: workLinkApi.types, staleTime: 300_000 });
  const visible = (types.data ?? []).filter(t => t.canView);
  const [type, setType] = useState(''); const [term, setTerm] = useState(''); const [search, setSearch] = useState<string | null>(null);
  const kind = type || visible[0]?.entityName || '';
  const cand = useQuery({
    queryKey: ['work', 'link-candidates', d.task.id, kind, search], queryFn: () => workLinkApi.candidates(d.task.id, kind, search ?? undefined),
    enabled: !!kind && search !== null,
  });
  const [busy, setBusy] = useState<number | null>(null);
  const add = async (id: number) => {
    setBusy(id);
    try { onChanged(await workLinkApi.addLink(d.task.id, kind, id)); toast.success('Đã liên kết.'); void cand.refetch(); } catch (e) { toast.error(errText(e)); }
    finally { setBusy(null); }
  };
  if (types.isLoading) return null;
  if (visible.length === 0) return <p className="text-sm text-ink-muted">Bạn chưa có quyền xem loại bản ghi nào để liên kết.</p>;
  return (
    <div className="space-y-2 rounded-lg border border-line p-3">
      <div className="grid gap-2 sm:grid-cols-[14rem_1fr_auto] sm:items-end">
        <Field label="Loại bản ghi">
          <Select value={kind} onChange={e => { setType(e.target.value); setSearch(null); }}>
            {visible.map(t => <option key={t.entityName} value={t.entityName}>{t.label}</option>)}
          </Select>
        </Field>
        <Field label="Tìm theo số / nội dung (trong dự án của công việc)">
          <Input value={term} maxLength={100} onChange={e => setTerm(e.target.value)} onKeyDown={e => { if (e.key === 'Enter') { e.preventDefault(); setSearch(term.trim()); } }} />
        </Field>
        <Button variant="secondary" icon={<Search className="h-4 w-4" />} onClick={() => setSearch(term.trim())}>Tìm</Button>
      </div>
      {cand.error ? <ErrorState error={cand.error} onRetry={() => cand.refetch()} /> : search !== null && cand.data && (
        <ul className="divide-y divide-line rounded border border-line" aria-label="Kết quả tìm bản ghi">
          {cand.data.length === 0 && <li className="px-3 py-2 text-sm text-ink-muted">Không tìm thấy bản ghi phù hợp.</li>}
          {cand.data.map(c => (
            <li key={c.entityId} className="flex flex-wrap items-center justify-between gap-2 px-3 py-2 text-sm">
              <span className="min-w-0 flex-1"><span className="font-medium">{c.code}</span> <span className="break-words">{c.title}</span>
                <span className="block text-xs text-ink-muted">{c.statusLabel}{c.dueDate ? ` · ${fmtDate(c.dueDate)}` : ''}</span></span>
              {c.linked ? <Badge tone="success">Đã liên kết</Badge>
                : <Button size="sm" variant="secondary" loading={busy === c.entityId} icon={<Link2 className="h-4 w-4" />} onClick={() => add(c.entityId)}
                    aria-label={`Liên kết ${c.code ?? ''}`}>Liên kết</Button>}
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}

/** "Liên kết" tab of a task: the business records it follows (checked on the server for tenant, project and view permission) and the WBS proposal. */
export function TaskLinksTab({ d }: { d: TaskDetail }) {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['work-task-links', d.task.id], queryFn: () => workLinkApi.links(d.task.id) });
  const set = (v: TaskLinksView) => qc.setQueryData(['work-task-links', d.task.id], v);
  const [busy, setBusy] = useState<number | null>(null);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const v = q.data;
  const remove = async (id: number) => {
    setBusy(id);
    try { set(await workLinkApi.removeLink(d.task.id, id)); toast.success('Đã bỏ liên kết.'); } catch (e) { toast.error(errText(e)); } finally { setBusy(null); }
  };
  return (
    <div className="space-y-3">
      {v.proposal && <ProposalBox p={v.proposal} projectId={v.projectId} onDone={() => void q.refetch()} />}
      <ul className="divide-y divide-line rounded-lg border border-line" aria-label="Bản ghi liên kết">
        {v.links.length === 0 && <li className="px-3 py-2 text-sm text-ink-muted">Chưa liên kết bản ghi nào.</li>}
        {v.links.map(l => (
          <li key={l.id} className="flex flex-wrap items-start justify-between gap-2 px-3 py-2 text-sm">
            <span className="min-w-0 flex-1">
              <span className="flex flex-wrap items-center gap-1"><Badge>{l.entityLabel}</Badge><Badge tone={l.linkKind === 'RELATED' ? 'neutral' : 'info'}>{linkKindLabel[l.linkKind]}</Badge></span>
              {l.visible
                ? <span className="mt-1 block break-words"><span className="font-medium">{l.code}</span> {l.title}
                    <span className="block text-xs text-ink-muted">{l.statusLabel}{l.dueDate ? ` · ${fmtDate(l.dueDate)}` : ''}</span></span>
                : <span className="mt-1 block text-ink-muted">{l.exists ? 'Bạn không có quyền xem bản ghi này.' : 'Bản ghi đã bị xóa.'}</span>}
            </span>
            {v.canEdit && l.linkKind !== 'PROGRESS' &&
              <Button size="sm" variant="ghost" loading={busy === l.id} aria-label={`Bỏ liên kết ${l.code ?? l.entityLabel}`} icon={<Trash2 className="h-4 w-4" />}
                onClick={() => remove(l.id)} />}
          </li>
        ))}
      </ul>
      {v.canEdit && <AddLink d={d} onChanged={set} />}
      {!v.canEdit && <p className="text-xs text-ink-muted">Chỉ người tham gia hoặc người quản lý công việc đang mở mới thêm/bỏ liên kết.</p>}
    </div>
  );
}

