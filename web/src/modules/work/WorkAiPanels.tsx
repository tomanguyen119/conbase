import { useEffect, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { ListChecks, MessageSquareText, Sparkles } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, Checkbox, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Textarea, toast } from '../../design-system';
import { HttpError } from '../../services/http';
import { workAiApi } from '../../services/workAiApi';
import type { TaskDetail, TaskPriority } from '../../types/work';
import type {
  BreakdownOutput, ScheduleReviewOutput, TextOutput, WeeklyFacts, WeeklyFactTask, WeeklyReportOutput, WorkAiDraft, WorkAiDraftType, WorkAiStatus,
} from '../../types/workAi';
import { fmtDate, fmtDateTime, fmtNumber, parseNumber } from '../../utils/format';
import { priorities, taskPriority } from './labels';

const errText = (e: unknown) => (e instanceof HttpError ? e.message : String(e));

export const draftTypeLabel: Record<WorkAiDraftType, string> = {
  TASK_BREAKDOWN: 'Chia nhỏ công việc', STATUS_UPDATE: 'Cập nhật tình hình', WEEKLY_REPORT: 'Báo cáo tuần', SCHEDULE_REVIEW: 'Rà soát ưu tiên và hạn',
};
const draftStatus = { DRAFT: { label: 'Bản nháp', tone: 'warning' }, APPLIED: { label: 'Đã áp dụng', tone: 'success' }, DISCARDED: { label: 'Đã bỏ', tone: 'neutral' } } as const;

/** Whether the AI drafts can be used now (permission, tenant switch, provider, budget, kill switch) – the server checks the same on every call. */
export function useWorkAiStatus(enabled = true) {
  return useQuery({ queryKey: ['work-ai', 'status'], queryFn: workAiApi.status, enabled, staleTime: 60_000 });
}

/** The common head of every draft: what it is, that it is only a draft, what the server removed, and where the facts come from. */
function DraftHead({ d }: { d: WorkAiDraft }) {
  return (
    <div className="space-y-2">
      <p className="flex flex-wrap items-center gap-2 text-sm text-ink-muted">
        <Badge tone={draftStatus[d.status].tone}>{draftStatus[d.status].label}</Badge>
        <span>Tạo {fmtDateTime(d.createdAt)} · mẫu {d.promptVersion}{d.model ? ` · mô hình ${d.model}` : ''}</span>
      </p>
      {d.status === 'DRAFT' && <Alert tone="info">Đây là bản nháp do AI soạn – chưa có gì thay đổi. Hãy đọc, sửa và chỉ áp dụng những mục bạn đồng ý.</Alert>}
      {d.expired && d.status === 'DRAFT' && <Alert tone="warning">Bản nháp đã quá 7 ngày nên không áp dụng được nữa. Hãy tạo bản nháp mới.</Alert>}
      {d.warnings.length > 0 && (
        <Alert tone="warning"><p className="font-medium">Máy chủ đã kiểm tra và điều chỉnh kết quả của AI:</p>
          <ul className="ml-4 list-disc">{d.warnings.map(w => <li key={w}>{w}</li>)}</ul></Alert>
      )}
      {d.status === 'APPLIED' && <Alert tone="success">Đã áp dụng bởi {d.appliedByName} lúc {fmtDateTime(d.appliedAt)}.</Alert>}
    </div>
  );
}

function Sources({ d }: { d: WorkAiDraft }) {
  if (d.sources.length === 0) return null;
  return (
    <details className="rounded-lg border border-line p-3 text-sm">
      <summary className="cursor-pointer font-medium">Nguồn dữ liệu ({d.sources.length})</summary>
      <ul className="mt-2 space-y-1">
        {d.sources.map(s => <li key={`${s.kind}-${s.id}`}>{s.kind === 'TASK' ? 'Công việc' : s.kind === 'COMMENT' ? 'Bình luận' : 'Mốc dự án'}: {s.code ? `${s.code} – ` : ''}{s.label}</li>)}
      </ul>
    </details>
  );
}

function ConfirmBox({ checked, onChange }: { checked: boolean; onChange: (v: boolean) => void }) {
  return <Checkbox label="Tôi đã kiểm tra nội dung và xác nhận áp dụng bằng quyền của mình" checked={checked} onChange={onChange} />;
}

// ---- task: breakdown ------------------------------------------------------------------------------------------------------------------

interface SubRow { keep: boolean; title: string; description: string; hours: string; priority: TaskPriority }

function BreakdownEditor({ d, onDone }: { d: WorkAiDraft<BreakdownOutput>; onDone: (x: WorkAiDraft) => void }) {
  const o = d.output;
  const [subs, setSubs] = useState<SubRow[]>(() => o.subtasks.map(s => ({ keep: true, title: s.title, description: s.description ?? '',
    hours: s.estimatedHours != null ? String(s.estimatedHours) : '', priority: 'MEDIUM' })));
  const [checks, setChecks] = useState(() => o.checklist.map(c => ({ keep: true, title: c })));
  const [confirmed, setConfirmed] = useState(false); const [busy, setBusy] = useState(false);
  const pending = d.status === 'DRAFT' && !d.expired;
  const setSub = (i: number, p: Partial<SubRow>) => setSubs(list => list.map((x, j) => (j === i ? { ...x, ...p } : x)));
  const kept = subs.filter(s => s.keep); const keptChecks = checks.filter(c => c.keep);
  const apply = async () => {
    if (kept.some(s => !s.title.trim()) || keptChecks.some(c => !c.title.trim())) { toast.error('Tên mục không được để trống.'); return; }
    const bad = kept.find(s => s.hours.trim() && (parseNumber(s.hours) == null || parseNumber(s.hours)! < 0));
    if (bad) { toast.error(`Giờ ước tính của “${bad.title}” không hợp lệ.`); return; }
    setBusy(true);
    try {
      onDone(await workAiApi.apply(d.id, { confirm: true, rowVersion: d.rowVersion,
        subtasks: kept.map(s => ({ title: s.title.trim(), description: s.description.trim() || null, estimatedHours: s.hours.trim() ? parseNumber(s.hours) : null, priority: s.priority })),
        checklist: keptChecks.map(c => c.title.trim()) }));
      toast.success('Đã áp dụng các mục đã chọn.');
    } catch (e) { toast.error(errText(e)); } finally { setBusy(false); }
  };
  return (
    <div className="space-y-4">
      {o.notes && <p className="text-sm"><span className="font-medium">Giả định của AI: </span>{o.notes}</p>}
      <section aria-labelledby={`bd-sub-${d.id}`} className="space-y-2">
        <h3 id={`bd-sub-${d.id}`} className="font-medium">Công việc con đề xuất ({o.subtasks.length})</h3>
        {!o.subtasksAllowed && <p className="text-sm text-ink-muted">Bạn không có quyền tạo công việc con trong dự án này nên AI chỉ đề xuất danh sách kiểm tra.</p>}
        {subs.map((s, i) => (
          <div key={i} className="space-y-2 rounded-lg border border-line p-3">
            <Checkbox label={`Tạo công việc con ${i + 1}`} checked={s.keep} disabled={!pending} onChange={v => setSub(i, { keep: v })} />
            <div className="grid gap-2 sm:grid-cols-[1fr_8rem_9rem]">
              <Field label="Tên công việc con" required><Input value={s.title} maxLength={255} disabled={!pending || !s.keep} onChange={e => setSub(i, { title: e.target.value })} /></Field>
              <Field label="Giờ ước tính"><Input inputMode="decimal" value={s.hours} disabled={!pending || !s.keep} onChange={e => setSub(i, { hours: e.target.value })} /></Field>
              <Field label="Ưu tiên"><Select value={s.priority} disabled={!pending || !s.keep} onChange={e => setSub(i, { priority: e.target.value as TaskPriority })}>
                {priorities.map(p => <option key={p} value={p}>{taskPriority[p].label}</option>)}</Select></Field>
            </div>
            <Field label="Mô tả"><Textarea rows={2} value={s.description} maxLength={2000} disabled={!pending || !s.keep} onChange={e => setSub(i, { description: e.target.value })} /></Field>
          </div>
        ))}
        {o.subtasks.length > 0 && <p className="text-xs text-ink-muted">Công việc con được tạo chưa giao cho ai – AI không bao giờ giao việc. Bạn giao người sau khi xem xét.</p>}
      </section>
      <section aria-labelledby={`bd-chk-${d.id}`} className="space-y-2">
        <h3 id={`bd-chk-${d.id}`} className="font-medium">Mục kiểm tra đề xuất ({o.checklist.length})</h3>
        {checks.map((c, i) => (
          <div key={i} className="flex flex-col gap-1 sm:flex-row sm:items-center">
            <Checkbox label={`Thêm mục ${i + 1}`} checked={c.keep} disabled={!pending} onChange={v => setChecks(l => l.map((x, j) => (j === i ? { ...x, keep: v } : x)))} />
            <Input aria-label={`Nội dung mục kiểm tra ${i + 1}`} className="flex-1" value={c.title} maxLength={500} disabled={!pending || !c.keep}
              onChange={e => setChecks(l => l.map((x, j) => (j === i ? { ...x, title: e.target.value } : x)))} />
          </div>
        ))}
      </section>
      {pending && (
        <div className="space-y-2 border-t border-line pt-3">
          <ConfirmBox checked={confirmed} onChange={setConfirmed} />
          <Button loading={busy} disabled={!confirmed || (kept.length === 0 && keptChecks.length === 0)} onClick={apply}>
            Áp dụng {kept.length} công việc con, {keptChecks.length} mục kiểm tra</Button>
        </div>
      )}
    </div>
  );
}

// ---- free text (status update, weekly report) -----------------------------------------------------------------------------------------

function TextEditor({ d, initial, label, applyLabel, onDone, rows = 6 }: { d: WorkAiDraft; initial: string; label: string; applyLabel: string;
  onDone: (x: WorkAiDraft) => void; rows?: number }) {
  const appliedText = typeof d.applied?.text === 'string' ? d.applied.text : null;
  const [text, setText] = useState(appliedText ?? initial); const [confirmed, setConfirmed] = useState(false); const [busy, setBusy] = useState(false);
  const pending = d.status === 'DRAFT' && !d.expired;
  const apply = async () => {
    if (!text.trim()) { toast.error('Nội dung trống.'); return; }
    setBusy(true);
    try { onDone(await workAiApi.apply(d.id, { confirm: true, rowVersion: d.rowVersion, text: text.trim() })); toast.success('Đã lưu.'); }
    catch (e) { toast.error(errText(e)); } finally { setBusy(false); }
  };
  return (
    <div className="space-y-3">
      <Field label={label}><Textarea rows={rows} value={text} maxLength={20000} disabled={!pending} onChange={e => setText(e.target.value)} /></Field>
      {pending && (
        <div className="space-y-2">
          <ConfirmBox checked={confirmed} onChange={setConfirmed} />
          <Button loading={busy} disabled={!confirmed || !text.trim()} onClick={apply}>{applyLabel}</Button>
        </div>
      )}
    </div>
  );
}

function DiscardButton({ d, onDone }: { d: WorkAiDraft; onDone: (x: WorkAiDraft) => void }) {
  const [busy, setBusy] = useState(false);
  if (d.status !== 'DRAFT') return null;
  return <Button variant="ghost" loading={busy} onClick={async () => {
    setBusy(true);
    try { onDone(await workAiApi.discard(d.id, d.rowVersion)); toast.success('Đã bỏ bản nháp.'); } catch (e) { toast.error(errText(e)); } finally { setBusy(false); }
  }}>Bỏ bản nháp</Button>;
}

// ---- task dialog ----------------------------------------------------------------------------------------------------------------------

/** AI drafts for one task: a breakdown (subtasks + checklist + hours) or a status update to post as a comment. */
export function TaskAiDialog({ task, kind, onClose, onApplied }: { task: TaskDetail; kind: 'breakdown' | 'status' | null; onClose: () => void;
  onApplied: () => void }) {
  const [draft, setDraft] = useState<WorkAiDraft | null>(null); const [busy, setBusy] = useState(false); const [err, setErr] = useState<string>();
  useEffect(() => { setDraft(null); setErr(undefined); }, [kind, task.task.id]);
  const generate = async () => {
    setBusy(true); setErr(undefined);
    try { setDraft(kind === 'breakdown' ? await workAiApi.breakdown(task.task.id) : await workAiApi.statusUpdate(task.task.id)); }
    catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  const done = (x: WorkAiDraft) => { setDraft(x); if (x.status === 'APPLIED') onApplied(); };
  const title = kind === 'breakdown' ? 'Gợi ý chia nhỏ công việc (AI)' : 'Soạn cập nhật tình hình (AI)';
  return (
    <Modal open={kind != null} onClose={onClose} size="lg" title={title} description={`${task.task.taskNo ?? ''} ${task.task.title}`}
      footer={<>{draft && <DiscardButton d={draft} onDone={done} />}<Button variant="secondary" onClick={onClose}>Đóng</Button></>}>
      <div className="space-y-4">
        {!draft && (
          <div className="space-y-3">
            <p className="text-sm">{kind === 'breakdown'
              ? 'AI đọc tên, mô tả, ngày và các mục đã có của công việc (không gồm tên người, email, số điện thoại) rồi đề xuất công việc con, mục kiểm tra và giờ ước tính.'
              : 'AI đọc lịch sử trạng thái và bình luận của công việc (không gồm tên người, email, số điện thoại) rồi soạn một bản cập nhật ngắn để bạn đăng thành bình luận.'}</p>
            {err && <Alert tone="danger">{err}</Alert>}
            <Button icon={<Sparkles className="h-4 w-4" />} loading={busy} onClick={generate}>Tạo bản nháp</Button>
          </div>
        )}
        {draft && <DraftHead d={draft} />}
        {draft?.draftType === 'TASK_BREAKDOWN' && <BreakdownEditor key={draft.id} d={draft as WorkAiDraft<BreakdownOutput>} onDone={done} />}
        {draft?.draftType === 'STATUS_UPDATE' && <TextEditor key={draft.id} d={draft} initial={(draft.output as TextOutput).text} label="Nội dung cập nhật"
          applyLabel="Đăng thành bình luận" onDone={done} />}
        {draft && <Sources d={draft} />}
      </div>
    </Modal>
  );
}

/** The two AI buttons of a task (shown only when the drafts can be used); the dialog itself is rendered next to the task dialog. */
export function TaskAiActions({ d, onOpen }: { d: TaskDetail; onOpen: (kind: 'breakdown' | 'status') => void }) {
  const st = useWorkAiStatus();
  if (!st.data?.available) return null;
  const open = d.task.category === 'TODO' || d.task.category === 'IN_PROGRESS';
  return (
    <div className="flex flex-wrap items-center gap-2 rounded-lg border border-dashed border-line p-3">
      <span className="flex items-center gap-1 text-sm font-medium"><Sparkles className="h-4 w-4" aria-hidden />Trợ lý AI (bản nháp)</span>
      {d.can.canWork && open && <Button size="sm" variant="secondary" icon={<ListChecks className="h-4 w-4" />} onClick={() => onOpen('breakdown')}>Gợi ý chia nhỏ</Button>}
      <Button size="sm" variant="secondary" icon={<MessageSquareText className="h-4 w-4" />} onClick={() => onOpen('status')}>Soạn cập nhật tình hình</Button>
    </div>
  );
}

// ---- project: weekly report and schedule review ---------------------------------------------------------------------------------------

function FactList({ title, items, render }: { title: string; items: WeeklyFactTask[]; render: (t: WeeklyFactTask) => string }) {
  return (
    <div>
      <h4 className="text-sm font-medium">{title} ({items.length})</h4>
      {items.length === 0 ? <p className="text-sm text-ink-muted">Không có.</p> : (
        <ul className="ml-4 list-disc text-sm">{items.map((t, i) => <li key={`${t.code ?? t.title}-${i}`}>{t.code ? `${t.code} – ` : ''}{t.title}: {render(t)}</li>)}</ul>
      )}
    </div>
  );
}

function WeeklyView({ d, onDone }: { d: WorkAiDraft<WeeklyReportOutput>; onDone: (x: WorkAiDraft) => void }) {
  const f = d.facts as WeeklyFacts; const o = d.output;
  const initial = [o.summary, o.risks.length ? 'Rủi ro:\n' + o.risks.map(r => '- ' + r).join('\n') : '', o.nextSteps.length ? 'Việc tuần tới:\n' + o.nextSteps.map(r => '- ' + r).join('\n') : '']
    .filter(Boolean).join('\n\n');
  const stat = (label: string, v: number) => <div className="rounded-lg border border-line p-2 text-center"><p className="text-lg font-semibold">{fmtNumber(v)}</p><p className="text-xs text-ink-muted">{label}</p></div>;
  return (
    <div className="space-y-4">
      <section aria-labelledby={`wf-${d.id}`} className="space-y-3">
        <h3 id={`wf-${d.id}`} className="font-medium">Số liệu từ hệ thống ({fmtDate(f.weekFrom)} – {fmtDate(f.weekTo)})</h3>
        <div className="grid grid-cols-2 gap-2 sm:grid-cols-3 lg:grid-cols-6">
          {stat('Tổng công việc', f.counts.tasks)}{stat('Đang mở', f.counts.open)}{stat('Hoàn thành tuần này', f.counts.completedThisWeek)}
          {stat('Quá hạn', f.counts.overdue)}{stat('Găng đang mở', f.counts.criticalOpen)}{stat('Dự báo trễ', f.counts.forecastLate)}
        </div>
        <p className="text-sm">Kết thúc theo kế hoạch: {fmtDate(f.plannedFinish)} · theo dự báo: {fmtDate(f.forecastFinish)}</p>
        <div className="grid gap-3 md:grid-cols-2">
          <FactList title="Quá hạn" items={f.overdueTasks} render={t => `hạn ${fmtDate(t.dueDate)}, trễ ${t.daysOverdue} ngày, ${fmtNumber(t.progressPercent ?? 0)}%`} />
          <FactList title="Trên đường găng" items={f.criticalTasks} render={t => `hạn ${fmtDate(t.dueDate)}, dự báo ${fmtDate(t.forecastDue)}`} />
          <FactList title="Mốc 30 ngày tới" items={f.upcomingMilestones} render={t => fmtDate(t.date)} />
          <FactList title="Hoàn thành tuần này" items={f.completedThisWeek} render={t => fmtDate(t.completedDate)} />
        </div>
      </section>
      <TextEditor d={d} initial={initial} rows={10} label="Lời văn báo cáo (AI soạn – sửa trước khi lưu)" applyLabel="Lưu báo cáo đã duyệt" onDone={onDone} />
    </div>
  );
}

function ScheduleView({ d, onDone }: { d: WorkAiDraft<ScheduleReviewOutput>; onDone: (x: WorkAiDraft) => void }) {
  const [rows, setRows] = useState(() => d.output.suggestions.map(s => ({ s, keep: false, priority: s.priority, start: s.startDate ?? '', due: s.dueDate ?? '' })));
  const [confirmed, setConfirmed] = useState(false); const [busy, setBusy] = useState(false);
  const pending = d.status === 'DRAFT' && !d.expired;
  const set = (i: number, p: Partial<(typeof rows)[number]>) => setRows(l => l.map((x, j) => (j === i ? { ...x, ...p } : x)));
  const kept = rows.filter(r => r.keep);
  const apply = async () => {
    setBusy(true);
    try {
      onDone(await workAiApi.apply(d.id, { confirm: true, rowVersion: d.rowVersion, suggestions: kept.map(r => ({ taskId: r.s.taskId, priority: r.priority,
        startDate: r.s.startDate || r.s.dueDate ? r.start || null : null, dueDate: r.s.startDate || r.s.dueDate ? r.due || null : null })) }));
      toast.success('Đã áp dụng các đề xuất đã chọn.');
    } catch (e) { toast.error(errText(e)); } finally { setBusy(false); }
  };
  if (rows.length === 0) return <EmptyState title="AI không có đề xuất nào" description="Kế hoạch hiện tại không có điểm nào AI thấy cần đổi (sau khi máy chủ lọc)." />;
  return (
    <div className="space-y-3">
      {rows.map((r, i) => (
        <div key={r.s.taskId} className="space-y-2 rounded-lg border border-line p-3">
          <Checkbox label={`${r.s.taskNo ?? ''} ${r.s.title}`} checked={r.keep} disabled={!pending} onChange={v => set(i, { keep: v })} />
          <p className="text-sm text-ink-muted">Lý do: {r.s.reason}</p>
          <div className="grid gap-2 sm:grid-cols-3">
            {r.s.priority && <Field label={`Ưu tiên (hiện: ${taskPriority[r.s.currentPriority].label})`}>
              <Select value={r.priority ?? ''} disabled={!pending || !r.keep} onChange={e => set(i, { priority: e.target.value as TaskPriority })}>
                {priorities.map(p => <option key={p} value={p}>{taskPriority[p].label}</option>)}</Select></Field>}
            {(r.s.startDate || r.s.dueDate) && <>
              <Field label={`Bắt đầu (hiện: ${fmtDate(r.s.currentStart)})`}><Input type="date" value={r.start} disabled={!pending || !r.keep} onChange={e => set(i, { start: e.target.value })} /></Field>
              <Field label={`Hạn (hiện: ${fmtDate(r.s.currentDue)})`}><Input type="date" value={r.due} disabled={!pending || !r.keep} onChange={e => set(i, { due: e.target.value })} /></Field>
            </>}
          </div>
        </div>
      ))}
      {pending && (
        <div className="space-y-2 border-t border-line pt-3">
          <p className="text-xs text-ink-muted">Đổi ngày đi qua quy tắc Gantt (phụ thuộc, khóa lạc quan); công việc đã đổi sau khi tạo bản nháp sẽ bị từ chối.</p>
          <ConfirmBox checked={confirmed} onChange={setConfirmed} />
          <Button loading={busy} disabled={!confirmed || kept.length === 0} onClick={apply}>Áp dụng {kept.length} đề xuất</Button>
        </div>
      )}
    </div>
  );
}

function DraftBody({ d, onDone }: { d: WorkAiDraft; onDone: (x: WorkAiDraft) => void }) {
  return (
    <div className="space-y-4">
      <DraftHead d={d} />
      {d.draftType === 'WEEKLY_REPORT' && <WeeklyView key={d.id} d={d as WorkAiDraft<WeeklyReportOutput>} onDone={onDone} />}
      {d.draftType === 'SCHEDULE_REVIEW' && <ScheduleView key={d.id} d={d as WorkAiDraft<ScheduleReviewOutput>} onDone={onDone} />}
      {d.draftType === 'TASK_BREAKDOWN' && <BreakdownEditor key={d.id} d={d as WorkAiDraft<BreakdownOutput>} onDone={onDone} />}
      {d.draftType === 'STATUS_UPDATE' && <TextEditor key={d.id} d={d} initial={(d.output as TextOutput).text} label="Nội dung cập nhật" applyLabel="Đăng thành bình luận" onDone={onDone} />}
      <Sources d={d} />
    </div>
  );
}

function DraftDialog({ id, onClose }: { id: number | null; onClose: () => void }) {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['work-ai', 'draft', id], queryFn: () => workAiApi.draft(id!), enabled: id != null });
  const done = (x: WorkAiDraft) => { qc.setQueryData(['work-ai', 'draft', x.id], x); void qc.invalidateQueries({ queryKey: ['work-ai', 'drafts'] }); void qc.invalidateQueries({ queryKey: ['work'] }); };
  return (
    <Modal open={id != null} onClose={onClose} size="xl" title={q.data ? `${draftTypeLabel[q.data.draftType]} – ${q.data.sourceLabel ?? ''}` : 'Bản nháp AI'}
      footer={<>{q.data && <DiscardButton d={q.data} onDone={done} />}<Button variant="secondary" onClick={onClose}>Đóng</Button></>}>
      {q.isLoading ? <PageLoader /> : q.error || !q.data ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : <DraftBody key={q.data.rowVersion} d={q.data} onDone={done} />}
    </Modal>
  );
}

/** Project-level AI drafts: the weekly status report and a review of priorities / dates, plus the caller's own draft history. */
export function ProjectAiView({ projectId, canManage }: { projectId: number; canManage: boolean }) {
  const qc = useQueryClient();
  const st = useWorkAiStatus();
  const list = useQuery({ queryKey: ['work-ai', 'drafts', projectId], queryFn: () => workAiApi.drafts({ projectId }) });
  const [busy, setBusy] = useState<'report' | 'review' | null>(null); const [err, setErr] = useState<string>(); const [open, setOpen] = useState<number | null>(null);
  const run = async (k: 'report' | 'review') => {
    setBusy(k); setErr(undefined);
    try {
      const d = k === 'report' ? await workAiApi.weeklyReport(projectId) : await workAiApi.scheduleReview(projectId);
      qc.setQueryData(['work-ai', 'draft', d.id], d); void qc.invalidateQueries({ queryKey: ['work-ai', 'drafts'] }); setOpen(d.id);
    } catch (e) { setErr(errText(e)); } finally { setBusy(null); }
  };
  if (st.isLoading) return <PageLoader />;
  if (st.error) return <ErrorState error={st.error} onRetry={() => st.refetch()} />;
  const status = st.data as WorkAiStatus;
  return (
    <div className="space-y-4">
      {!status.available && <Alert tone="warning">Trợ lý AI chưa dùng được: {status.reason}</Alert>}
      {err && <Alert tone="danger">{err}</Alert>}
      <div className="grid gap-3 md:grid-cols-2">
        <Card><CardHeader title="Báo cáo tình hình tuần" /><CardBody className="space-y-3">
          <p className="text-sm">Số liệu (quá hạn, đường găng, mốc sắp tới) do hệ thống tính từ dữ liệu công việc; AI chỉ viết lời văn quanh các số liệu đó. Bạn sửa rồi lưu báo cáo.</p>
          <Button icon={<Sparkles className="h-4 w-4" />} disabled={!status.available} loading={busy === 'report'} onClick={() => run('report')}>Soạn báo cáo tuần</Button>
        </CardBody></Card>
        {canManage && <Card><CardHeader title="Rà soát ưu tiên và hạn" /><CardBody className="space-y-3">
          <p className="text-sm">AI đề xuất đổi mức ưu tiên hoặc ngày của công việc đang mở để bạn xem xét. AI không giao việc, không đổi trạng thái, không tự áp dụng.</p>
          <Button variant="secondary" icon={<Sparkles className="h-4 w-4" />} disabled={!status.available} loading={busy === 'review'} onClick={() => run('review')}>Rà soát kế hoạch</Button>
        </CardBody></Card>}
      </div>
      <Card>
        <CardHeader title="Bản nháp AI của tôi trong dự án" />
        {list.isLoading ? <PageLoader /> : list.error ? <ErrorState error={list.error} onRetry={() => list.refetch()} /> : list.data!.length === 0
          ? <EmptyState title="Chưa có bản nháp" description="Các bản nháp bạn tạo cho dự án này sẽ hiện ở đây." />
          : (
            <ul className="divide-y divide-line">
              {list.data!.map(x => (
                <li key={x.id}>
                  <button type="button" onClick={() => setOpen(x.id)} className="flex w-full flex-col gap-1 px-4 py-3 text-left hover:bg-slate-50 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary sm:flex-row sm:items-center sm:justify-between">
                    <span className="min-w-0"><span className="block font-medium">{draftTypeLabel[x.draftType]}</span><span className="block truncate text-xs text-ink-muted">{x.sourceLabel}</span></span>
                    <span className="flex shrink-0 items-center gap-2 text-xs"><Badge tone={draftStatus[x.status].tone}>{draftStatus[x.status].label}</Badge>{fmtDateTime(x.createdAt)}</span>
                  </button>
                </li>
              ))}
            </ul>
          )}
      </Card>
      <DraftDialog id={open} onClose={() => setOpen(null)} />
    </div>
  );
}

// ---- administration -------------------------------------------------------------------------------------------------------------------

/** Tenant switch of the Work Management AI drafts (ai.provider.manage). Default = follow the AI configuration (on when a provider and a budget exist). */
export function WorkAiSettingCard() {
  const qc = useQueryClient();
  const st = useWorkAiStatus();
  const [busy, setBusy] = useState(false);
  if (!st.data?.canManageSetting) return null;
  const value = st.data.tenantSetting == null ? 'default' : st.data.tenantSetting ? 'on' : 'off';
  const change = async (v: string) => {
    setBusy(true);
    try { qc.setQueryData(['work-ai', 'status'], await workAiApi.setSetting(v === 'default' ? null : v === 'on')); toast.success('Đã lưu.'); }
    catch (e) { toast.error(errText(e)); } finally { setBusy(false); }
  };
  return (
    <Card>
      <CardHeader title="Trợ lý AI cho Quản lý công việc" />
      <CardBody className="space-y-2">
        <p className="text-sm text-ink-muted">Bản nháp chia nhỏ công việc, cập nhật tình hình, báo cáo tuần và rà soát kế hoạch. AI chỉ soạn nháp; người dùng xác nhận mới áp dụng.</p>
        <Field label="Trạng thái" className="max-w-xs">
          <Select value={value} disabled={busy} onChange={e => void change(e.target.value)}>
            <option value="default">Theo cấu hình AI chung (mặc định)</option><option value="on">Bật</option><option value="off">Tắt</option>
          </Select>
        </Field>
        <p className="text-sm">Hiện tại: {st.data.available ? 'đang dùng được' : st.data.reason}</p>
      </CardBody>
    </Card>
  );
}
