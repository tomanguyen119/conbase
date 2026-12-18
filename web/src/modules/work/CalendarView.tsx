import { useMemo, useRef, useState, type DragEvent, type KeyboardEvent } from 'react';
import { useSearchParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { CalendarRange, ChevronLeft, ChevronRight, Flag } from 'lucide-react';
import { Alert, Badge, Button, Card, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, cx, toast } from '../../design-system';
import { ProjectPicker } from '../../components/EntityPicker';
import { HttpError } from '../../services/http';
import { workApi } from '../../services/workApi';
import { workTimeApi } from '../../services/workTimeApi';
import type { CalendarMilestone, CalendarTask, WorkCalendarDayInfo } from '../../types/work';
import { fmtDate } from '../../utils/format';
import { PreviewDialog, type Pending } from './GanttChart';
import { taskCategory } from './labels';
import { calendarDayShort, calendarDayText, diffDays, dm, isoDay, marks, monthTitle, moveFocus, rangeOf, shifted, step, weekdayName, weekdayShortName, weeks, type CalendarMode } from './calendarModel';

type Item = { kind: 'task'; task: CalendarTask; mark: 'start' | 'due' | 'single' } | { kind: 'milestone'; milestone: CalendarMilestone };
const markText = { start: 'Bắt đầu', due: 'Hạn', single: '' } as const;
const err = (e: unknown) => (e instanceof HttpError ? e.message : String(e));
const taskLabel = (t: CalendarTask) => `${t.taskNo ?? ''} ${t.title}`.trim();
const modes: { key: CalendarMode; label: string }[] = [{ key: 'month', label: 'Tháng' }, { key: 'week', label: 'Tuần' }, { key: 'agenda', label: 'Lịch trình' }];

function Chip({ item, onPick, draggable }: { item: Item; onPick: (i: Item) => void; draggable: boolean }) {
  if (item.kind === 'milestone') {
    const m = item.milestone;
    return (
      <button type="button" onClick={() => onPick(item)} className="flex w-full items-center gap-1 rounded bg-amber-50 px-1.5 py-0.5 text-left text-xs text-amber-900 ring-1 ring-amber-200 hover:bg-amber-100 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary">
        <Flag className="h-3 w-3 shrink-0" aria-hidden /><span className="truncate"><span className="sr-only">Mốc dự án: </span>{m.milestoneName}</span>
      </button>
    );
  }
  const t = item.task;
  const onDragStart = (e: DragEvent) => { e.dataTransfer.setData('application/x-conbase-task', JSON.stringify({ id: t.id, from: item.kind === 'task' ? markDate(t, item.mark) : null })); e.dataTransfer.effectAllowed = 'move'; };
  return (
    <button type="button" onClick={() => onPick(item)} draggable={draggable} onDragStart={draggable ? onDragStart : undefined}
      className={cx('flex w-full items-center gap-1 rounded px-1.5 py-0.5 text-left text-xs ring-1 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary',
        t.overdue ? 'bg-red-50 text-red-900 ring-red-200 hover:bg-red-100' : t.category === 'DONE' ? 'bg-slate-50 text-ink-muted ring-line hover:bg-slate-100' : 'bg-blue-50 text-blue-900 ring-blue-200 hover:bg-blue-100')}>
      {item.mark !== 'single' && <span className="shrink-0 font-semibold">{markText[item.mark]}:</span>}
      <span className="truncate">{taskLabel(t)}</span>
      {t.overdue && <span className="shrink-0 font-semibold">(quá hạn)</span>}
    </button>
  );
}

const markDate = (t: CalendarTask, mark: 'start' | 'due' | 'single') => (mark === 'start' ? t.startDate ?? t.dueDate : t.dueDate ?? t.startDate);

/** Task details from the calendar: open the task, or reschedule it through the Gantt preview → confirm → apply path. */
function ItemDialog({ item, onClose, onOpen, onPreview }: {
  item: Item | null; onClose: () => void; onOpen: (id: number) => void; onPreview: (t: CalendarTask, start: string, due: string) => Promise<string | undefined>;
}) {
  const [start, setStart] = useState(''); const [due, setDue] = useState(''); const [error, setError] = useState<string>(); const [busy, setBusy] = useState(false);
  const [shown, setShown] = useState<string | null>(null);
  const key = item ? (item.kind === 'task' ? `t${item.task.id}` : `m${item.milestone.id}`) : null;
  if (key !== shown) {
    setShown(key); setError(undefined);
    if (item?.kind === 'task') { setStart(item.task.startDate ?? item.task.dueDate ?? ''); setDue(item.task.dueDate ?? ''); }
  }
  if (!item) return null;
  if (item.kind === 'milestone') {
    const m = item.milestone;
    return (
      <Modal open onClose={onClose} title={`Mốc dự án: ${m.milestoneName}`} footer={<Button variant="secondary" onClick={onClose}>Đóng</Button>}>
        <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-sm">
          <dt className="text-ink-muted">Ngày kế hoạch</dt><dd>{fmtDate(m.plannedDate)}</dd>
          <dt className="text-ink-muted">Ngày thực tế</dt><dd>{fmtDate(m.actualDate)}</dd>
        </dl>
        <p className="mt-3 text-sm text-ink-muted">Mốc dự án được quản lý trong hồ sơ dự án.</p>
      </Modal>
    );
  }
  const t = item.task;
  const preview = async (s: string, d: string) => {
    const st = t.isMilestone ? d : s;
    if (!st || !d) { setError('Nhập đủ ngày.'); return; }
    if (st > d) { setError('Hạn phải sau ngày bắt đầu.'); return; }
    setBusy(true); setError(await onPreview(t, st, d)); setBusy(false);
  };
  const quick = (n: number) => { const x = shifted(t, n); if (x) { setStart(x.start); setDue(x.due); void preview(x.start, x.due); } };
  return (
    <Modal open onClose={onClose} title={taskLabel(t)} description={`${t.projectCode} · ${t.statusName}`}
      footer={<><Button variant="secondary" onClick={onClose}>Đóng</Button><Button variant="secondary" onClick={() => { onClose(); onOpen(t.id); }}>Mở công việc</Button>
        {t.canReschedule && <Button loading={busy} onClick={() => preview(start, due)}>Xem trước</Button>}</>}>
      <div className="space-y-3 text-sm">
        <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1">
          <dt className="text-ink-muted">Người thực hiện</dt><dd>{t.assigneeName ?? '—'}</dd>
          <dt className="text-ink-muted">Bắt đầu – Hạn</dt><dd>{fmtDate(t.startDate)} – {fmtDate(t.dueDate)}</dd>
          <dt className="text-ink-muted">Trạng thái</dt><dd className="flex flex-wrap items-center gap-1.5"><Badge tone={taskCategory[t.category].tone}>{taskCategory[t.category].label}</Badge>
            {t.overdue && <Badge tone="danger">Quá hạn</Badge>}</dd>
        </dl>
        {t.canReschedule ? (
          <fieldset className="space-y-3 rounded-card border border-line p-3">
            <legend className="px-1 font-medium">Dời lịch</legend>
            {error && <Alert tone="danger">{error}</Alert>}
            <div className="grid gap-3 sm:grid-cols-2">
              {!t.isMilestone && <Field label="Ngày bắt đầu"><Input type="date" value={start} onChange={e => setStart(e.target.value)} /></Field>}
              <Field label={t.isMilestone ? 'Ngày mốc' : 'Hạn hoàn thành'}><Input type="date" value={due} onChange={e => setDue(e.target.value)} /></Field>
            </div>
            <div className="flex flex-wrap gap-2">
              <Button size="sm" variant="secondary" onClick={() => quick(-1)}>Lùi 1 ngày</Button>
              <Button size="sm" variant="secondary" onClick={() => quick(1)}>Dời 1 ngày</Button>
              <Button size="sm" variant="secondary" onClick={() => quick(7)}>Dời 1 tuần</Button>
            </div>
            <p className="text-xs text-ink-muted">Hệ thống tính thử theo phụ thuộc (như Gantt) và chỉ lưu khi bạn xác nhận.</p>
          </fieldset>
        ) : <p className="text-ink-muted">Bạn không thể dời lịch công việc này (cần quyền quản lý công việc của dự án, việc chưa hoàn thành/hủy và dự án đang lập kế hoạch hoặc thực hiện).</p>}
      </div>
    </Modal>
  );
}

/** Month/week grid with roving focus: arrow keys move between days, Home/End to the week's ends, Tab enters the day's items. */
function Grid({ from, to, today, anchorMonth, byDay, calDays, onPick, onDrop, focused, setFocused, onOutside, tall }: {
  from: string; to: string; today: string; anchorMonth: string | null; byDay: Map<string, Item[]>; calDays: Map<string, WorkCalendarDayInfo>; onPick: (i: Item) => void;
  onDrop: (taskId: number, fromDate: string | null, toDate: string) => void; focused: string; setFocused: (d: string) => void; onOutside: (d: string) => void; tall: boolean;
}) {
  const ref = useRef<HTMLDivElement>(null);
  const rows = weeks(from, to);
  const key = (e: KeyboardEvent<HTMLDivElement>, d: string) => {
    if (e.target !== e.currentTarget) return;
    const n = moveFocus(d, e.key);
    if (!n) return;
    e.preventDefault();
    if (n < from || n > to) { onOutside(n); return; }
    setFocused(n);
    // the day is already in the grid (same range): focus it now; tabIndex catches up on the next render
    const cell = ref.current?.querySelector<HTMLElement>(`[data-date="${n}"]`);
    if (cell) cell.focus(); else requestAnimationFrame(() => ref.current?.querySelector<HTMLElement>(`[data-date="${n}"]`)?.focus());
  };
  return (
    <div ref={ref} role="grid" aria-label="Lịch công việc" className="overflow-hidden rounded-card border border-line bg-surface">
      <div role="row" className="grid grid-cols-7 border-b border-line bg-slate-50 text-xs font-medium text-ink-muted">
        {[1, 2, 3, 4, 5, 6, 7].map(d => <div role="columnheader" key={d} className="px-1 py-1.5 text-center"><abbr title={weekdayName(d)} className="no-underline">{weekdayShortName(d)}</abbr></div>)}
      </div>
      {rows.map(r => (
        <div role="row" key={r[0]} className="grid grid-cols-7 divide-x divide-line border-b border-line last:border-b-0">
          {r.map(d => {
            const items = byDay.get(d) ?? [];
            const out = anchorMonth != null && d.slice(0, 7) !== anchorMonth;
            const cd = calDays.get(d);
            return (
              <div role="gridcell" key={d} data-date={d} tabIndex={d === focused ? 0 : -1} aria-current={d === today ? 'date' : undefined}
                aria-label={`${weekdayName(isoDay(d))} ${fmtDate(d)}${d === today ? ', hôm nay' : ''}${cd ? `, ${calendarDayText(cd)}` : ''}: ${items.length ? `${items.length} mục` : 'không có mục'}`}
                onKeyDown={e => key(e, d)} onFocus={e => { if (e.target === e.currentTarget) setFocused(d); }}
                onDragOver={e => { if (e.dataTransfer.types.includes('application/x-conbase-task')) e.preventDefault(); }}
                onDrop={e => { const raw = e.dataTransfer.getData('application/x-conbase-task'); if (!raw) return; e.preventDefault(); const v = JSON.parse(raw) as { id: number; from: string | null }; onDrop(v.id, v.from, d); }}
                className={cx('min-w-0 p-1 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary', tall ? 'min-h-40' : 'min-h-24', out && 'bg-slate-50/70', cd?.dayType === 'HOLIDAY' && 'bg-red-50/60')}>
                <p className={cx('mb-1 text-right text-xs', d === today ? 'font-bold text-primary' : out ? 'text-ink-muted' : 'text-ink')}>
                  {d === today && <span className="mr-1">Hôm nay</span>}{tall ? dm(d) : Number(d.slice(8, 10))}</p>
                {cd && <p aria-hidden className={cx('mb-1 truncate text-[11px] font-medium', cd.dayType === 'HOLIDAY' ? 'text-danger' : 'text-success')} title={calendarDayText(cd)}>
                  {calendarDayShort(cd)}: {cd.dayName}</p>}
                <ul className="space-y-0.5">
                  {items.slice(0, tall ? 50 : 4).map((i, n) => <li key={n}><Chip item={i} onPick={onPick} draggable={i.kind === 'task' && i.task.canReschedule} /></li>)}
                </ul>
                {!tall && items.length > 4 && <p className="mt-0.5 text-xs text-ink-muted">+{items.length - 4} mục khác (xem dạng Lịch trình)</p>}
              </div>
            );
          })}
        </div>
      ))}
    </div>
  );
}

/** Work calendar (V086): tasks by start/due date and project milestones, for "my work" or one project; read scope = prj.task.view. */
export function CalendarView({ onOpen }: { onOpen: (id: number) => void }) {
  const [sp, setSp] = useSearchParams();
  const qc = useQueryClient();
  const pid = Number(sp.get('project')) || null;
  const [scope, setScope] = useState<'mine' | 'project'>(pid ? 'project' : 'mine');
  const [label, setLabel] = useState<string | null>(null);
  const [mode, setMode] = useState<CalendarMode>(() => (typeof window !== 'undefined' && window.innerWidth < 640 ? 'agenda' : 'month'));
  const [anchor, setAnchor] = useState<string | null>(null);
  const [focused, setFocused] = useState<string | null>(null);
  const [picked, setPicked] = useState<Item | null>(null);
  const [pending, setPending] = useState<(Pending & { projectId: number }) | null>(null);
  const [busy, setBusy] = useState(false); const [confirmError, setConfirmError] = useState<string>();

  const base = anchor ?? new Date(Date.now() - new Date().getTimezoneOffset() * 60_000).toISOString().slice(0, 10);
  const { from, to } = rangeOf(mode, base);
  const params = { from, to, projectId: scope === 'project' ? pid ?? undefined : undefined, mine: scope === 'mine' || undefined };
  const q = useQuery({ queryKey: ['work', 'calendar', params], queryFn: () => workTimeApi.calendar(params), placeholderData: keepPreviousData,
    enabled: scope === 'mine' || !!pid });
  const data = q.data;
  const today = data?.today ?? base;
  // the first load anchors on the server's today (Asia/Ho_Chi_Minh), not the browser clock
  if (data && anchor == null) setAnchor(data.today);

  const byDay = useMemo(() => {
    const m = new Map<string, Item[]>();
    const push = (d: string, i: Item) => m.set(d, [...(m.get(d) ?? []), i]);
    for (const ms of data?.milestones ?? []) push(ms.plannedDate, { kind: 'milestone', milestone: ms });
    for (const t of data?.tasks ?? []) for (const k of marks(t)) push(k.date, { kind: 'task', task: t, mark: k.kind });
    return m;
  }, [data]);
  const calDays = useMemo(() => new Map((data?.calendarDays ?? []).map(c => [c.date, c])), [data]);

  const previewOf = async (t: CalendarTask, start: string, due: string) => {
    try {
      const preview = await workApi.ganttPreview(t.projectId, [{ taskId: t.id, startDate: start, dueDate: due, rowVersion: t.rowVersion }]);
      setConfirmError(undefined); setPicked(null); setPending({ kind: 'dates', preview, projectId: t.projectId }); return undefined;
    } catch (e) { return err(e); }
  };
  const drop = async (taskId: number, fromDate: string | null, toDate: string) => {
    const t = data?.tasks.find(x => x.id === taskId);
    if (!t || !t.canReschedule || !fromDate || fromDate === toDate) return;
    const x = shifted(t, diffDays(fromDate, toDate));
    if (!x) return;
    const e = await previewOf(t, x.start, x.due);
    if (e) toast.error(e);
  };
  const confirm = async () => {
    if (!pending) return;
    const changes = pending.preview.changes.map(c => ({ taskId: c.taskId, startDate: c.newStart, dueDate: c.newDue, rowVersion: c.rowVersion }));
    setBusy(true);
    try {
      await workApi.ganttApply(pending.projectId, changes);
      setPending(null); toast.success('Đã dời lịch công việc.');
      await qc.invalidateQueries({ queryKey: ['work'] });
    } catch (e) { setConfirmError(err(e)); } finally { setBusy(false); }
  };

  const go = (d: string) => { setAnchor(d); setFocused(d); };
  const title = mode === 'month' ? monthTitle(base) : `${fmtDate(from)} – ${fmtDate(to)}`;
  const agendaDays = [...new Set([...byDay.keys(), ...calDays.keys()])].filter(d => d >= from && d <= to).sort();

  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-end gap-2">
        <div className="w-full sm:w-48"><Field label="Phạm vi"><Select value={scope} onChange={e => setScope(e.target.value as 'mine' | 'project')}>
          <option value="mine">Việc của tôi</option><option value="project">Theo dự án</option></Select></Field></div>
        {scope === 'project' && <div className="w-full sm:w-80"><Field label="Dự án"><ProjectPicker value={pid} valueLabel={label ?? data?.projectLabel ?? null} placeholder="Chọn dự án"
          onChange={(id, l) => { setLabel(l); setSp(s => { if (id) s.set('project', String(id)); else s.delete('project'); return s; }, { replace: true }); }} /></Field></div>}
        <div className="flex flex-wrap gap-1" role="group" aria-label="Kiểu xem lịch">
          {modes.map(m => <Button key={m.key} size="sm" variant={mode === m.key ? 'primary' : 'secondary'} aria-pressed={mode === m.key} onClick={() => setMode(m.key)}>{m.label}</Button>)}
        </div>
      </div>
      <div className="flex flex-wrap items-center gap-2">
        <Button size="sm" variant="secondary" icon={<ChevronLeft className="h-4 w-4" />} onClick={() => go(step(mode, base, -1))}>Trước</Button>
        <Button size="sm" variant="secondary" onClick={() => go(today)}>Hôm nay</Button>
        <Button size="sm" variant="secondary" onClick={() => go(step(mode, base, 1))}>Sau<ChevronRight className="h-4 w-4" aria-hidden /></Button>
        <h2 className="ml-1 text-base font-semibold" aria-live="polite">{title}</h2>
      </div>
      {scope === 'project' && !pid ? <Card className="p-6"><EmptyState title="Chọn một dự án" description="Lịch hiển thị công việc và mốc của dự án theo ngày bắt đầu và hạn." /></Card>
        : q.isLoading ? <PageLoader /> : q.error || !data ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : (
          <>
            {data.truncated && <Alert tone="warning">Có quá nhiều công việc trong khoảng này – chỉ hiển thị 1.000 việc đầu tiên. Thu hẹp khoảng thời gian hoặc chọn dự án.</Alert>}
            <p className="text-xs text-ink-muted">Mỗi công việc hiện vào ngày bắt đầu và ngày hạn. Kéo thả hoặc chọn công việc → “Dời lịch” để đổi ngày; mọi thay đổi đi qua bước tính thử và xác nhận như Gantt.
              {scope === 'mine' && ' Mốc dự án chỉ hiện khi xem theo dự án.'}</p>
            {mode === 'agenda' ? (
              agendaDays.length === 0 ? <EmptyState title="Không có công việc" description="Không có công việc hay mốc nào trong khoảng này." /> : (
                <ol className="divide-y divide-line rounded-card border border-line bg-surface" aria-label="Lịch trình công việc">
                  {agendaDays.map(d => (
                    <li key={d} className="grid gap-2 p-3 sm:grid-cols-[10rem_1fr]">
                      <h3 className={cx('text-sm font-medium', d === today && 'text-primary')}>{weekdayName(isoDay(d))}, {fmtDate(d)}{d === today && ' (hôm nay)'}
                        {calDays.get(d) && <span className={cx('block text-xs', calDays.get(d)!.dayType === 'HOLIDAY' ? 'text-danger' : 'text-success')}>{calendarDayText(calDays.get(d)!)}</span>}</h3>
                      <ul className="space-y-1">{(byDay.get(d) ?? []).map((i, n) => <li key={n}><Chip item={i} onPick={setPicked} draggable={false} /></li>)}</ul>
                    </li>
                  ))}
                </ol>)
            ) : (
              <div className="overflow-x-auto"><div className={mode === 'month' ? 'min-w-[42rem]' : 'min-w-[48rem]'}>
                <Grid from={from} to={to} today={today} anchorMonth={mode === 'month' ? base.slice(0, 7) : null} byDay={byDay} calDays={calDays} onPick={setPicked} onDrop={drop}
                  focused={focused && focused >= from && focused <= to ? focused : today >= from && today <= to ? today : from} setFocused={setFocused}
                  onOutside={d => go(d)} tall={mode === 'week'} />
              </div></div>
            )}
            <p className="flex flex-wrap items-center gap-3 text-xs text-ink-muted"><CalendarRange className="h-4 w-4" aria-hidden />
              {data.tasks.length} công việc · {data.milestones.length} mốc dự án{data.calendarDays.length > 0 && ` · ${data.calendarDays.length} ngày trong Lịch làm việc (nghỉ / làm bù)`} trong khoảng {dm(from)} – {dm(to)}{mode !== 'agenda' && ' (dùng phím mũi tên để di chuyển giữa các ngày)'}</p>
          </>
        )}
      <ItemDialog item={picked} onClose={() => setPicked(null)} onOpen={onOpen} onPreview={previewOf} />
      <PreviewDialog pending={pending} tasks={new Map()} busy={busy} error={confirmError} onConfirm={confirm} onClose={() => { setPending(null); setConfirmError(undefined); }} />
    </div>
  );
}
