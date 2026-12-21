import { useMemo, useState, type PointerEvent as ReactPointerEvent } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { CalendarRange, Flag, Link2, RefreshCw, Save, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Textarea, toast } from '../../design-system';
import { useCan } from '../../hooks/usePermission';
import { HttpError } from '../../services/http';
import { wbsApi } from '../../services/operationsApi';
import { workApi } from '../../services/workApi';
import { workTimeApi } from '../../services/workTimeApi';
import { P } from '../../types/permissions';
import type { DependencyType, GanttChange, GanttNewDependency, GanttPreview, GanttTask, GanttView } from '../../types/work';
import { fmtDate } from '../../utils/format';
import { calendarDayText } from './calendarModel';
import { anchors, dayOf, dependencyTypes, dragged, isoOf, lagText, pxPerDay, range, span, ticks, zooms, type DragMode, type Zoom } from './ganttModel';

const ROW = 36; const HEAD = 48;

export type Pending = { kind: 'dates'; preview: GanttPreview } | { kind: 'link'; link: GanttNewDependency; preview: GanttPreview };

/** Parents first, each followed by its sub-tasks (any depth), keeping the server's order. */
function ordered(tasks: GanttTask[]): { t: GanttTask; depth: number }[] {
  const ids = new Set(tasks.map(t => t.id));
  const kids = new Map<number | null, GanttTask[]>();
  for (const t of tasks) { const k = t.parentTaskId != null && ids.has(t.parentTaskId) ? t.parentTaskId : null; kids.set(k, [...(kids.get(k) ?? []), t]); }
  const out: { t: GanttTask; depth: number }[] = [];
  const walk = (k: number | null, depth: number) => { for (const t of kids.get(k) ?? []) { out.push({ t, depth }); walk(t.id, depth + 1); } };
  walk(null, 0);
  return out;
}

const label = (t: { taskNo: string | null; title: string }) => `${t.taskNo ?? ''} ${t.title}`.trim();
/** W2-08: where the task's progress comes from (shown in text, not only by colour). */
export const progressSourceText = (t: GanttTask): string | null =>
  t.progressSource === 'WBS' ? `Tiến độ theo WBS ${t.wbsCode ?? ''}`.trim() + (t.wbsSyncedAt ? ` (đồng bộ ${fmtDate(t.wbsSyncedAt)})` : '')
  : t.progressSource === 'MANUAL' ? `Tiến độ nhập tay – không bị ghi đè bởi WBS ${t.wbsCode ?? ''}`.trim()
  : t.progressSource === 'LINKED' ? `Gắn WBS ${t.wbsCode ?? ''} – chưa có tiến độ xác nhận`.trim() : null;
const err = (e: unknown) => (e instanceof HttpError ? e.message : String(e));

/** Shows what a change does to the plan (nothing is saved yet) and saves it only when the user confirms. */
export function PreviewDialog({ pending, tasks, busy, error, onConfirm, onClose }: {
  pending: Pending | null; tasks: Map<number, GanttTask>; busy: boolean; error?: string; onConfirm: () => void; onClose: () => void;
}) {
  const p = pending?.preview;
  const name = (id: number) => { const t = tasks.get(id); return t ? label(t) : `#${id}`; };
  const later = p?.finishBefore && p.finishAfter && p.finishAfter > p.finishBefore;
  return (
    <Modal open={!!pending} onClose={onClose} size="lg" title={pending?.kind === 'link' ? 'Xác nhận thêm phụ thuộc' : 'Xác nhận đổi lịch'}
      description="Đây là kết quả tính thử – chưa có gì được lưu. Hệ thống kiểm tra lại toàn bộ khi bạn xác nhận."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button>
        <Button loading={busy} disabled={!p || p.violations.length > 0} onClick={onConfirm}>Xác nhận và lưu</Button></>}>
      {pending && p && (
        <div className="space-y-3 text-sm">
          {error && <Alert tone="danger">{error}</Alert>}
          {pending.kind === 'link' && (
            <p><span className="font-medium">{name(pending.link.successorTaskId)}</span> sẽ phụ thuộc <span className="font-medium">{name(pending.link.predecessorTaskId)}</span>{' '}
              ({dependencyTypes.find(d => d.key === pending.link.dependencyType)?.label}{lagText(pending.link.lagDays)}).</p>
          )}
          {p.violations.length > 0 && (
            <Alert tone="danger"><p className="font-medium">Không lưu được vì phụ thuộc bị vi phạm:</p>
              <ul className="ml-4 list-disc">{p.violations.map((v, i) => <li key={i}>{v.message}</li>)}</ul></Alert>
          )}
          {p.changes.length === 0 ? <p className="text-ink-muted">Không công việc nào phải đổi ngày.</p> : (
            <div className="overflow-x-auto">
              <table className="w-full text-left">
                <caption className="sr-only">Công việc đổi ngày</caption>
                <thead className="text-xs text-ink-muted"><tr><th className="py-1 pr-2">Công việc</th><th className="py-1 pr-2">Hiện tại</th><th className="py-1 pr-2">Sau thay đổi</th><th className="py-1">Lý do</th></tr></thead>
                <tbody className="divide-y divide-line">
                  {p.changes.map(c => (
                    <tr key={c.taskId}>
                      <td className="py-1.5 pr-2">{label(c)}</td>
                      <td className="whitespace-nowrap py-1.5 pr-2 text-ink-muted">{fmtDate(c.oldStart)} – {fmtDate(c.oldDue)}</td>
                      <td className="whitespace-nowrap py-1.5 pr-2 font-medium">{fmtDate(c.newStart)} – {fmtDate(c.newDue)}</td>
                      <td className="py-1.5">{c.cascaded ? <Badge tone="warning">Tự dời theo phụ thuộc</Badge> : <Badge tone="info">Bạn thay đổi</Badge>}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
          <p>Ngày kết thúc kế hoạch: {fmtDate(p.finishBefore)} → <span className={later ? 'font-semibold text-danger' : 'font-semibold'}>{fmtDate(p.finishAfter)}</span>
            {later && ' (trễ hơn)'}</p>
        </div>
      )}
    </Modal>
  );
}

/** Keyboard / single-pointer alternative to dragging a bar (WCAG 2.2 – 2.5.7). */
function DatesDialog({ task, onPreview, onClose }: { task: GanttTask | null; onPreview: (start: string, due: string) => Promise<string | undefined>; onClose: () => void }) {
  const [start, setStart] = useState(''); const [due, setDue] = useState(''); const [error, setError] = useState<string>(); const [busy, setBusy] = useState(false);
  const [shown, setShown] = useState<number | null>(null);
  if (task && shown !== task.id) { setShown(task.id); setStart(task.startDate ?? ''); setDue(task.dueDate ?? ''); setError(undefined); }
  const go = async () => {
    const s = task?.isMilestone ? due : start;
    if (!s || !due) { setError('Nhập đủ ngày.'); return; }
    if (s > due) { setError('Hạn phải sau ngày bắt đầu.'); return; }
    setBusy(true); setError(await onPreview(s, due)); setBusy(false);
  };
  return (
    <Modal open={!!task} onClose={() => { setShown(null); onClose(); }} title={`Sửa ngày ${task ? label(task) : ''}`}
      footer={<><Button variant="secondary" onClick={() => { setShown(null); onClose(); }}>Hủy</Button><Button loading={busy} onClick={go}>Xem trước</Button></>}>
      {error && <Alert tone="danger" className="mb-3">{error}</Alert>}
      <div className="grid gap-3 sm:grid-cols-2">
        {!task?.isMilestone && <Field label="Ngày bắt đầu"><Input type="date" value={start} onChange={e => setStart(e.target.value)} /></Field>}
        <Field label={task?.isMilestone ? 'Ngày mốc' : 'Hạn hoàn thành'}><Input type="date" value={due} onChange={e => setDue(e.target.value)} /></Field>
      </div>
    </Modal>
  );
}

function LinkDialog({ open, tasks, onPreview, onClose }: {
  open: boolean; tasks: GanttTask[]; onPreview: (l: GanttNewDependency) => Promise<string | undefined>; onClose: () => void;
}) {
  const [pred, setPred] = useState(''); const [succ, setSucc] = useState(''); const [type, setType] = useState<DependencyType>('FS'); const [lag, setLag] = useState('0');
  const [error, setError] = useState<string>(); const [busy, setBusy] = useState(false);
  const go = async () => {
    const lagDays = Number(lag);
    if (!pred || !succ) { setError('Chọn công việc trước và công việc sau.'); return; }
    if (pred === succ) { setError('Một công việc không phụ thuộc vào chính nó.'); return; }
    if (!Number.isInteger(lagDays) || lagDays < -365 || lagDays > 365) { setError('Độ trễ là số ngày nguyên từ -365 đến 365.'); return; }
    setBusy(true);
    const e = await onPreview({ predecessorTaskId: Number(pred), successorTaskId: Number(succ), dependencyType: type, lagDays });
    setError(e); setBusy(false);
    if (!e) { setPred(''); setSucc(''); setType('FS'); setLag('0'); }
  };
  const options = tasks.map(t => <option key={t.id} value={t.id}>{label(t)}</option>);
  return (
    <Modal open={open} onClose={onClose} title="Thêm phụ thuộc"
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={go}>Xem trước</Button></>}>
      {error && <Alert tone="danger" className="mb-3">{error}</Alert>}
      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="Công việc trước" className="sm:col-span-2"><Select value={pred} onChange={e => setPred(e.target.value)}><option value="">Chọn…</option>{options}</Select></Field>
        <Field label="Công việc sau" className="sm:col-span-2"><Select value={succ} onChange={e => setSucc(e.target.value)}><option value="">Chọn…</option>{options}</Select></Field>
        <Field label="Loại phụ thuộc"><Select value={type} onChange={e => setType(e.target.value as DependencyType)}>{dependencyTypes.map(d => <option key={d.key} value={d.key}>{d.label}</option>)}</Select></Field>
        <Field label="Độ trễ (ngày)" hint="Số âm: được làm sớm hơn (gối đầu)."><Input inputMode="numeric" value={lag} onChange={e => setLag(e.target.value)} /></Field>
      </div>
    </Modal>
  );
}

function BaselineDialog({ open, projectId, onSaved, onClose }: { open: boolean; projectId: number; onSaved: (id: number) => void; onClose: () => void }) {
  const [name, setName] = useState(''); const [note, setNote] = useState(''); const [error, setError] = useState<string>(); const [busy, setBusy] = useState(false);
  const save = async () => {
    if (!name.trim()) { setError('Nhập tên phiên bản.'); return; }
    setBusy(true); setError(undefined);
    try {
      const b = await wbsApi.createBaseline(projectId, { baselineName: name.trim(), note: note.trim() || null });
      toast.success(`Đã lưu phiên bản kế hoạch ${b.baselineName}.`); setName(''); setNote(''); onSaved(b.id); onClose();
    } catch (e) { setError(err(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title="Lưu phiên bản kế hoạch"
      description="Chụp lại ngày của toàn bộ WBS và công việc hiện tại để so sánh về sau. Phiên bản đã lưu không sửa được."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu phiên bản</Button></>}>
      {error && <Alert tone="danger" className="mb-3">{error}</Alert>}
      <div className="space-y-3">
        <Field label="Tên phiên bản" required><Input value={name} maxLength={255} onChange={e => setName(e.target.value)} /></Field>
        <Field label="Ghi chú"><Textarea value={note} rows={2} maxLength={1000} onChange={e => setNote(e.target.value)} /></Field>
      </div>
    </Modal>
  );
}

const Swatch = ({ className, text }: { className: string; text: string }) => (
  <span className="inline-flex items-center gap-1.5"><span aria-hidden className={`inline-block ${className}`} />{text}</span>
);

/**
 * Gantt of one project's tasks: plan, saved plan version (baseline), forecast and actual; links with lag; critical path (labelled, not only red);
 * drag / resize a bar or use "Sửa ngày" → preview (nothing saved) → confirm → the server re-checks and saves with each task's row version.
 */
export function GanttChart({ projectId, onOpen }: { projectId: number; onOpen: (id: number) => void }) {
  const qc = useQueryClient();
  const canBaseline = useCan(P.ops.wbsManage);
  const [zoom, setZoom] = useState<Zoom>('week');
  const [baselineId, setBaselineId] = useState<number | null>(null);
  const [pending, setPending] = useState<Pending | null>(null);
  const [busy, setBusy] = useState(false); const [confirmError, setConfirmError] = useState<string>();
  const [editing, setEditing] = useState<GanttTask | null>(null);
  const [linking, setLinking] = useState(false); const [savingBaseline, setSavingBaseline] = useState(false);
  const [drag, setDrag] = useState<{ id: number; mode: DragMode; x0: number; delta: number } | null>(null);
  const key = ['work', 'gantt', projectId, baselineId] as const;
  const q = useQuery({ queryKey: key, queryFn: () => workApi.gantt(projectId, baselineId) });
  const v = q.data;
  const rows = useMemo(() => (v ? ordered(v.tasks) : []), [v]);
  const byId = useMemo(() => new Map((v?.tasks ?? []).map(t => [t.id, t])), [v]);
  // V092: days off of the tenant working calendar – shown only; the CPM engine still schedules in calendar days
  const span0 = useMemo(() => (v ? range(v.tasks, [v.today, ...v.projectMilestones.map(m => m.plannedDate)]) : null), [v]);
  const calFrom = span0 ? isoOf(span0.from) : null; const calTo = span0 ? isoOf(Math.min(span0.to, span0.from + 1095)) : null;
  const offQ = useQuery({ queryKey: ['work', 'calendar-range', calFrom, calTo], queryFn: () => workTimeApi.calendarRange(calFrom!, calTo!), enabled: !!calFrom });
  const daysOff = (offQ.data ?? []).filter(d => d.dayType === 'HOLIDAY');

  if (q.isLoading) return <PageLoader />;
  if (q.error || !v) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;

  const px = pxPerDay(zoom);
  const r = range(v.tasks, [v.today, ...v.projectMilestones.map(m => m.plannedDate)]);
  const saved = (view: GanttView) => { qc.setQueryData(['work', 'gantt', projectId, null], view); qc.invalidateQueries({ queryKey: ['work'] }); };

  const previewDates = async (changes: GanttChange[]) => {
    try { setConfirmError(undefined); setPending({ kind: 'dates', preview: await workApi.ganttPreview(projectId, changes) }); return undefined; }
    catch (e) { return err(e); }
  };
  const previewLink = async (link: GanttNewDependency) => {
    try {
      const preview = await workApi.ganttPreview(projectId, [], link);
      setConfirmError(undefined); setLinking(false); setPending({ kind: 'link', link, preview }); return undefined;
    } catch (e) { return err(e); }
  };
  const confirm = async () => {
    if (!pending) return;
    const changes = pending.preview.changes.map(c => ({ taskId: c.taskId, startDate: c.newStart, dueDate: c.newDue, rowVersion: c.rowVersion }));
    setBusy(true); setConfirmError(undefined);
    try {
      const view = pending.kind === 'link' ? await workApi.addDependency(projectId, pending.link, changes) : await workApi.ganttApply(projectId, changes);
      saved(view); setPending(null); setEditing(null);
      toast.success(pending.kind === 'link' ? 'Đã thêm phụ thuộc.' : `Đã đổi lịch ${changes.length} công việc.`);
    } catch (e) {
      setConfirmError(err(e));
      if (e instanceof HttpError && e.status === 409) q.refetch();
    } finally { setBusy(false); }
  };
  const resync = async (t: GanttTask) => {
    try { await workApi.syncWbs(t.id); toast.success(`Đã đồng bộ lại ${label(t)} từ WBS.`); qc.invalidateQueries({ queryKey: ['work'] }); await q.refetch(); }
    catch (e) { toast.error(err(e)); }
  };
  const removeLink = async (id: number) => {
    try { saved(await workApi.removeDependency(projectId, id)); toast.success('Đã xóa phụ thuộc.'); } catch (e) { toast.error(err(e)); }
  };

  const late = v.tasks.filter(t => t.forecastLate).length;
  const finishLate = v.plannedFinish && v.forecastFinish && v.forecastFinish > v.plannedFinish;
  const toolbar = (
    <div className="flex flex-wrap items-end gap-3">
      <Field label="Thang thời gian"><Select value={zoom} onChange={e => setZoom(e.target.value as Zoom)}>{zooms.map(z => <option key={z.key} value={z.key}>{z.label}</option>)}</Select></Field>
      <Field label="So sánh với phiên bản kế hoạch">
        <Select value={baselineId ?? ''} onChange={e => setBaselineId(e.target.value ? Number(e.target.value) : null)}>
          <option value="">Không so sánh</option>
          {v.baselines.map(b => <option key={b.id} value={b.id}>#{b.baselineNo} {b.baselineName} ({fmtDate(b.createdAt)})</option>)}
        </Select>
      </Field>
      <div className="flex flex-wrap gap-2 pb-0.5">
        {v.canManage && <Button variant="secondary" icon={<Link2 className="h-4 w-4" />} onClick={() => setLinking(true)} disabled={v.tasks.length < 2}>Thêm phụ thuộc</Button>}
        {canBaseline && <Button variant="secondary" icon={<Save className="h-4 w-4" />} onClick={() => setSavingBaseline(true)}>Lưu phiên bản kế hoạch</Button>}
      </div>
    </div>
  );

  if (!r) return (
    <div className="space-y-3">{toolbar}
      <Card className="p-6"><EmptyState title="Chưa có công việc có ngày" description="Nhập ngày bắt đầu và hạn cho công việc của dự án để xem Gantt." /></Card></div>
  );

  const width = (r.to - r.from + 1) * px; const height = HEAD + rows.length * ROW;
  const x = (day: number) => (day - r.from) * px;
  const rowOf = new Map(rows.map((row, i) => [row.t.id, i]));
  const shown = (t: GanttTask) => {
    if (drag?.id !== t.id || drag.delta === 0) return span(t.startDate, t.dueDate, t.isMilestone);
    const d = dragged(t, drag.mode, drag.delta);
    return d ? span(d.startDate, d.dueDate, t.isMilestone) : null;
  };
  const startDrag = (t: GanttTask, mode: DragMode) => (e: ReactPointerEvent<SVGElement>) => {
    if (!v.canManage || t.locked) return;
    e.preventDefault(); e.stopPropagation();
    (e.currentTarget as Element).setPointerCapture?.(e.pointerId);
    setDrag({ id: t.id, mode, x0: e.clientX, delta: 0 });
  };
  const onMove = (e: ReactPointerEvent<SVGSVGElement>) => {
    if (!drag) return;
    const delta = Math.round((e.clientX - drag.x0) / px);
    if (delta !== drag.delta) setDrag({ ...drag, delta });
  };
  const onUp = () => {
    if (!drag) return;
    const t = byId.get(drag.id); const d = t && dragged(t, drag.mode, drag.delta);
    setDrag(null);
    if (t && d && drag.delta !== 0) void previewDates([{ taskId: t.id, ...d, rowVersion: t.rowVersion }]).then(e => { if (e) toast.error(e); });
  };
  const todayX = x(dayOf(v.today));

  return (
    <div className="space-y-3">
      {toolbar}
      <div className="flex flex-wrap gap-x-4 gap-y-1 text-xs text-ink-muted" aria-label="Chú giải">
        <Swatch className="h-2.5 w-5 rounded bg-primary" text="Kế hoạch" />
        <Swatch className="h-2.5 w-5 rounded bg-danger" text="Găng (đường găng)" />
        <Swatch className="h-1 w-5 bg-slate-400" text="Phiên bản đã lưu" />
        <Swatch className="h-1 w-5 bg-warning" text="Dự báo trễ" />
        <Swatch className="h-1 w-5 bg-success" text="Thực tế" />
        {v.tasks.some(t => t.progressSource) && <span>WBS = tiến độ lấy một chiều từ báo cáo tiến độ WBS đã xác nhận; Tay = nhập tay, không bị ghi đè</span>}
        <Swatch className="h-2.5 w-2.5 rotate-45 bg-navy" text="Mốc" />
        {daysOff.length > 0 && <Swatch className="h-2.5 w-5 bg-red-100 ring-1 ring-red-200" text="Ngày nghỉ (Lịch làm việc)" />}
      </div>
      {daysOff.length > 0 && <p className="text-xs text-ink-muted">Ngày nghỉ trong Lịch làm việc chỉ được tô để tham khảo: Gantt vẫn tính lịch và phụ thuộc theo ngày lịch.
        {' '}{daysOff.slice(0, 8).map(d => `${fmtDate(d.date)} ${d.dayName}`).join('; ')}{daysOff.length > 8 ? `; và ${daysOff.length - 8} ngày khác` : ''}.</p>}
      <p className="text-sm">
        Kết thúc theo kế hoạch: <span className="font-medium">{fmtDate(v.plannedFinish)}</span> · Dự báo: <span className={finishLate ? 'font-semibold text-danger' : 'font-medium'}>{fmtDate(v.forecastFinish)}</span>
        {finishLate && <Badge tone="danger" className="ml-2">Dự báo trễ</Badge>}
        {late > 0 && <span className="ml-2 text-ink-muted">· {late} công việc dự báo trễ hạn</span>}
        {v.truncated && <span className="ml-2 text-warning">· Chỉ hiển thị 2.000 công việc đầu.</span>}
      </p>
      {v.canManage && <p className="text-xs text-ink-muted">Kéo thanh để dời lịch, kéo hai đầu thanh để đổi ngày bắt đầu / hạn, hoặc dùng nút “Sửa ngày”. Mọi thay đổi đều được tính thử và chờ bạn xác nhận.</p>}

      <div className="flex overflow-x-auto rounded-card border border-line bg-surface">
        <div className="sticky left-0 z-10 w-40 shrink-0 border-r border-line bg-surface sm:w-80">
          <div className="flex items-end border-b border-line px-3 pb-1 text-xs font-medium text-ink-muted" style={{ height: HEAD }}>Công việc</div>
          <ul>
            {rows.map(({ t, depth }) => (
              <li key={t.id} className="flex items-center gap-1 border-b border-line/60 px-2 text-sm" style={{ height: ROW, paddingLeft: 8 + depth * 14 }}>
                <button type="button" onClick={() => onOpen(t.id)} className="min-w-0 flex-1 truncate rounded text-left hover:text-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
                  title={label(t)}>
                  {t.isMilestone && <Flag className="mr-1 inline h-3.5 w-3.5" aria-label="Mốc" />}<span className="text-xs text-ink-muted">{t.taskNo}</span> {t.title}
                </button>
                {t.isCritical && <Badge tone="danger" className="shrink-0">Găng</Badge>}
                {t.forecastLate && <Badge tone="warning" className="hidden shrink-0 sm:inline-flex">Trễ</Badge>}
                {(t.progressSource === 'WBS' || t.progressSource === 'MANUAL') && (
                  <span className="shrink-0" title={progressSourceText(t) ?? undefined}>
                    <Badge tone={t.progressSource === 'WBS' ? 'info' : 'neutral'}>{t.progressSource === 'WBS' ? 'WBS' : 'Tay'}</Badge>
                    <span className="sr-only">{progressSourceText(t)}</span>
                  </span>)}
                {t.progressSource === 'MANUAL' && v.canManage && !t.locked && (
                  <button type="button" onClick={() => void resync(t)} aria-label={`Đồng bộ lại từ WBS ${label(t)}`} title="Đồng bộ lại tiến độ từ WBS"
                    className="shrink-0 rounded p-1 text-ink-muted hover:bg-slate-100 hover:text-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary">
                    <RefreshCw className="h-4 w-4" aria-hidden />
                  </button>
                )}
                {v.canManage && !t.locked && (
                  <button type="button" onClick={() => setEditing(t)} aria-label={`Sửa ngày ${label(t)}`} title="Sửa ngày"
                    className="shrink-0 rounded p-1 text-ink-muted hover:bg-slate-100 hover:text-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary">
                    <CalendarRange className="h-4 w-4" aria-hidden />
                  </button>
                )}
              </li>
            ))}
          </ul>
        </div>
        <svg width={width} height={height} className="shrink-0 select-none" role="img" onPointerMove={onMove} onPointerUp={onUp} onPointerCancel={() => setDrag(null)}
          aria-label={`Biểu đồ Gantt ${v.projectLabel ?? ''}: ${rows.length} công việc, ${v.dependencies.length} phụ thuộc. Dữ liệu chi tiết ở danh sách bên trái và bảng phụ thuộc bên dưới.`}>
          <defs>
            <marker id="gantt-arrow" viewBox="0 0 8 8" refX="7" refY="4" markerWidth="6" markerHeight="6" orient="auto"><path d="M0,0 L8,4 L0,8 z" className="fill-ink-muted" /></marker>
            <marker id="gantt-arrow-bad" viewBox="0 0 8 8" refX="7" refY="4" markerWidth="6" markerHeight="6" orient="auto"><path d="M0,0 L8,4 L0,8 z" className="fill-danger" /></marker>
          </defs>
          {daysOff.map(d => (
            <rect key={d.date} x={x(dayOf(d.date))} y={HEAD} width={Math.max(1, px)} height={height - HEAD} className={d.hours > 0 ? 'fill-red-50' : 'fill-red-100'}>
              <title>{`${fmtDate(d.date)}: ${calendarDayText(d)}`}</title>
            </rect>
          ))}
          {ticks(r.from, r.to, zoom).map(tk => (
            <g key={tk.day}>
              <line x1={x(tk.day)} x2={x(tk.day)} y1={0} y2={height} className="stroke-line" />
              <text x={x(tk.day) + 3} y={16} className="fill-ink-muted text-[11px]">{tk.label}</text>
            </g>
          ))}
          <line x1={0} x2={width} y1={HEAD - 0.5} y2={HEAD - 0.5} className="stroke-line" />
          {v.projectMilestones.map(m => {
            const cx = x(dayOf(m.plannedDate));
            return (
              <g key={m.id}>
                <title>{`Mốc dự án: ${m.milestoneName} – ${fmtDate(m.plannedDate)}`}</title>
                <path d={`M${cx},26 l6,7 l-6,7 l-6,-7 z`} className={m.status === 'ACHIEVED' ? 'fill-success' : m.status === 'DELAYED' ? 'fill-danger' : 'fill-navy'} />
              </g>
            );
          })}
          <line x1={todayX} x2={todayX} y1={HEAD} y2={height} className="stroke-danger" strokeDasharray="4 3" />
          <text x={todayX + 3} y={HEAD - 4} className="fill-danger text-[10px]">Hôm nay</text>
          {v.dependencies.map(d => {
            const pi = rowOf.get(d.predecessorTaskId); const si = rowOf.get(d.successorTaskId);
            const p = byId.get(d.predecessorTaskId); const s = byId.get(d.successorTaskId);
            const ps = p && shown(p); const ss = s && shown(s);
            if (pi == null || si == null || !ps || !ss) return null;
            const a = anchors(d.dependencyType, ps, ss);
            const x1 = x(a.from); const x2 = x(a.to); const y1 = HEAD + pi * ROW + ROW / 2; const y2 = HEAD + si * ROW + ROW / 2;
            const bend = x1 + 8;
            return (
              <path key={d.id} d={`M${x1},${y1} H${bend} V${y2} H${x2}`} fill="none" strokeWidth={1.5}
                className={d.violated ? 'stroke-danger' : 'stroke-ink-muted'} strokeDasharray={d.violated ? '4 3' : undefined}
                markerEnd={`url(#${d.violated ? 'gantt-arrow-bad' : 'gantt-arrow'})`}>
                <title>{`${p ? label(p) : ''} → ${s ? label(s) : ''}: ${d.dependencyType}${lagText(d.lagDays)}${d.violated ? ' – đang bị vi phạm' : ''}`}</title>
              </path>
            );
          })}
          {rows.map(({ t }, i) => {
            const y = HEAD + i * ROW;
            const sp = shown(t); const base = span(t.baselineStart, t.baselineDue, t.isMilestone);
            const fc = span(t.forecastStart, t.forecastDue, t.isMilestone);
            const actualEnd = t.actualEnd ?? t.completedDate;
            const actual = t.actualStart ? { s: dayOf(t.actualStart), e: actualEnd ? dayOf(actualEnd) + 1 : dayOf(v.today) + 1 } : null;
            const editable = v.canManage && !t.locked;
            const tone = t.locked ? 'fill-slate-400' : t.isCritical ? 'fill-danger' : 'fill-primary';
            // outline in the full colour: the light (not yet done) part of a bar keeps a 3:1 edge against the background (WCAG 1.4.11)
            const edge = t.locked ? 'stroke-slate-500' : t.isCritical ? 'stroke-danger' : 'stroke-primary';
            const tip = `${label(t)}: ${fmtDate(t.startDate)} – ${fmtDate(t.dueDate)} · ${t.statusName} · ${t.progressPercent}%${t.isCritical ? ' · Găng' : ''}${t.totalFloat != null ? ` · Dự trữ ${t.totalFloat} ngày` : ''}${t.progressSource ? ` · ${progressSourceText(t)}` : ''}`;
            const dragging = drag?.id === t.id;
            return (
              <g key={t.id}>
                {actual && <rect x={x(actual.s)} y={y + 2} width={Math.max(2, (actual.e - actual.s) * px)} height={2.5} className="fill-success"><title>{`Thực tế: ${fmtDate(t.actualStart)} – ${actualEnd ? fmtDate(actualEnd) : 'đang làm'}`}</title></rect>}
                {base && (t.isMilestone
                  ? <path d={`M${x(base.s)},${y + 24} l4,5 l-4,5 l-4,-5 z`} className="fill-slate-400"><title>{`Phiên bản đã lưu: ${fmtDate(t.baselineDue)}`}</title></path>
                  : <rect x={x(base.s)} y={y + 29} width={Math.max(2, (base.e - base.s) * px)} height={3} className="fill-slate-400"><title>{`Phiên bản đã lưu: ${fmtDate(t.baselineStart)} – ${fmtDate(t.baselineDue)}`}</title></rect>)}
                {fc && !t.isMilestone && (fc.s !== sp?.s || fc.e !== sp?.e) && (
                  <rect x={x(fc.s)} y={y + 24} width={Math.max(2, (fc.e - fc.s) * px)} height={3} className={t.forecastLate ? 'fill-warning' : 'fill-sky-400'}>
                    <title>{`Dự báo: ${fmtDate(t.forecastStart)} – ${fmtDate(t.forecastDue)}`}</title></rect>
                )}
                {sp && (t.isMilestone ? (
                  <path data-bar={t.id} d={`M${x(sp.s)},${y + 6} l8,9 l-8,9 l-8,-9 z`} className={`${t.isCritical ? 'fill-danger' : 'fill-navy'} ${editable ? 'cursor-grab' : ''} ${dragging ? 'opacity-70' : ''}`}
                    onPointerDown={startDrag(t, 'move')}><title>{tip}</title></path>
                ) : (
                  <g className={dragging ? 'opacity-80' : ''}>
                    <rect data-bar={t.id} x={x(sp.s)} y={y + 7} width={Math.max(3, (sp.e - sp.s) * px)} height={15} rx={4} className={`${tone} ${edge} ${editable ? 'cursor-grab' : ''}`}
                      fillOpacity={0.3} strokeWidth={1.5} onPointerDown={startDrag(t, 'move')}><title>{tip}</title></rect>
                    <rect x={x(sp.s)} y={y + 7} width={Math.max(0, (sp.e - sp.s) * px * Math.min(100, t.progressPercent) / 100)} height={15} rx={4} className={`${tone} pointer-events-none`} />
                    {editable && <>
                      <rect x={x(sp.s) - 3} y={y + 7} width={7} height={15} className="cursor-ew-resize fill-transparent" onPointerDown={startDrag(t, 'start')}><title>Kéo để đổi ngày bắt đầu</title></rect>
                      <rect x={x(sp.e) - 4} y={y + 7} width={7} height={15} className="cursor-ew-resize fill-transparent" onPointerDown={startDrag(t, 'end')}><title>Kéo để đổi hạn</title></rect>
                    </>}
                  </g>
                ))}
                {dragging && drag.delta !== 0 && sp && (
                  <text x={x(sp.e) + 6} y={y + 19} className="fill-ink text-[11px] font-medium">{(() => { const d = dragged(t, drag.mode, drag.delta); return d ? `${fmtDate(d.startDate)} – ${fmtDate(d.dueDate)}` : ''; })()}</text>
                )}
              </g>
            );
          })}
        </svg>
      </div>

      <Card className="p-4">
        <h3 className="mb-2 font-semibold">Phụ thuộc ({v.dependencies.length})</h3>
        {v.dependencies.length === 0 ? <p className="text-sm text-ink-muted">Chưa có phụ thuộc giữa các công việc.</p> : (
          <div className="overflow-x-auto">
            <table className="w-full text-left text-sm">
              <caption className="sr-only">Danh sách phụ thuộc</caption>
              <thead className="text-xs text-ink-muted"><tr><th className="py-1 pr-2">Công việc trước</th><th className="py-1 pr-2">Loại</th><th className="py-1 pr-2">Công việc sau</th><th className="py-1 pr-2">Tình trạng</th>{v.canManage && <th className="py-1"><span className="sr-only">Thao tác</span></th>}</tr></thead>
              <tbody className="divide-y divide-line">
                {v.dependencies.map(d => {
                  const p = byId.get(d.predecessorTaskId); const s = byId.get(d.successorTaskId);
                  return (
                    <tr key={d.id}>
                      <td className="py-1.5 pr-2">{p ? label(p) : `#${d.predecessorTaskId}`}</td>
                      <td className="whitespace-nowrap py-1.5 pr-2">{d.dependencyType}{lagText(d.lagDays)}</td>
                      <td className="py-1.5 pr-2">{s ? label(s) : `#${d.successorTaskId}`}</td>
                      <td className="py-1.5 pr-2">{d.violated ? <Badge tone="danger">Bị vi phạm</Badge> : <Badge tone="success">Thỏa</Badge>}</td>
                      {v.canManage && <td className="py-1.5 text-right">
                        <Button variant="ghost" size="sm" icon={<Trash2 className="h-4 w-4" />} aria-label={`Xóa phụ thuộc ${p ? label(p) : ''} → ${s ? label(s) : ''}`} onClick={() => removeLink(d.id)}>Xóa</Button>
                      </td>}
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </Card>

      <PreviewDialog pending={pending} tasks={byId} busy={busy} error={confirmError} onConfirm={confirm} onClose={() => { setPending(null); setConfirmError(undefined); }} />
      <DatesDialog task={pending ? null : editing} onClose={() => setEditing(null)}
        onPreview={(s, d) => editing ? previewDates([{ taskId: editing.id, startDate: s, dueDate: d, rowVersion: editing.rowVersion }]) : Promise.resolve(undefined)} />
      <LinkDialog open={linking} tasks={v.tasks} onPreview={previewLink} onClose={() => setLinking(false)} />
      <BaselineDialog open={savingBaseline} projectId={projectId} onClose={() => setSavingBaseline(false)} onSaved={id => { setBaselineId(id); qc.invalidateQueries({ queryKey: ['work', 'gantt', projectId] }); }} />
    </div>
  );
}
