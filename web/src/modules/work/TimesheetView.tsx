import { useEffect, useMemo, useRef, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { ArrowLeft, ChevronLeft, ChevronRight, Lock, Pencil, Plus, Send, Trash2, Undo2, Unlock } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Tabs, Textarea, cx, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { ProjectPicker } from '../../components/EntityPicker';
import { useCan } from '../../hooks/usePermission';
import { workflowApi } from '../../services/api';
import { HttpError } from '../../services/http';
import { workTimeApi } from '../../services/workTimeApi';
import { P } from '../../types/permissions';
import type { LoggableTask, TimeEntry, TimeEntryListItem, TimesheetListItem, TimesheetRow, TimesheetStatus, TimesheetView as Sheet } from '../../types/work';
import { fmtDate, fmtDateTime } from '../../utils/format';
import { ApprovalCard } from '../purchasing/shared';
import { addDays, calendarDayShort, calendarDayText, dm, hoursText, isoDay, parseHours, weekdayName, weekdayShortName } from './calendarModel';

export const sheetStatus: Record<TimesheetStatus, { label: string; tone: 'neutral' | 'info' | 'success' | 'danger' }> = {
  DRAFT: { label: 'Nháp', tone: 'neutral' }, SUBMITTED: { label: 'Chờ duyệt', tone: 'info' }, APPROVED: { label: 'Đã duyệt – đã khóa', tone: 'success' }, REJECTED: { label: 'Bị từ chối', tone: 'danger' },
};
const err = (e: unknown) => (e instanceof HttpError ? e.message : String(e));
const taskText = (t: { taskNo: string | null; title: string }) => `${t.taskNo ?? ''} ${t.title}`.trim();
type Row = Pick<TimesheetRow, 'taskId' | 'taskNo' | 'title' | 'projectCode' | 'taskDeleted'> & { entries: TimeEntry[] };

/** One editable hours cell: Enter or leaving the field saves (empty or 0 deletes the entry); Esc restores. */
function HoursCell({ value, label, disabled, onCommit }: { value: TimeEntry | undefined; label: string; disabled: boolean; onCommit: (hours: number | null) => Promise<boolean> }) {
  const shown = value ? String(value.hours).replace('.', ',') : '';
  const [text, setText] = useState(shown); const [error, setError] = useState<string>(); const [busy, setBusy] = useState(false);
  useEffect(() => { setText(shown); setError(undefined); }, [shown]);
  // Enter disables the field while saving, which also fires blur: one save per change
  const inFlight = useRef(false);
  const commit = async () => {
    if (inFlight.current) return;
    if (text.trim() === shown) { setError(undefined); return; }
    const p = parseHours(text);
    if (!p.ok) { setError(p.error); return; }
    if (p.hours === null && !value) { setText(''); return; }
    inFlight.current = true; setBusy(true);
    const ok = await onCommit(p.hours);
    inFlight.current = false; setBusy(false);
    if (!ok) setText(shown);
  };
  return (
    <div>
      <Input aria-label={label} inputMode="decimal" value={text} disabled={disabled || busy} invalid={!!error} title={value?.note ?? undefined}
        className="h-9 w-16 px-1.5 text-center" onChange={e => setText(e.target.value)} onBlur={commit}
        onKeyDown={e => { if (e.key === 'Enter') { e.preventDefault(); void commit(); } if (e.key === 'Escape') { setText(shown); setError(undefined); } }} />
      {error && <p role="alert" className="mt-0.5 max-w-24 text-[11px] text-danger">{error}</p>}
    </div>
  );
}

/** Add hours with a note (also the keyboard/phone path when the grid is too wide). */
function EntryDialog({ open, view, entry, onClose, onSaved }: {
  open: boolean; view: Sheet; entry: (TimeEntry & { taskLabel: string }) | null; onClose: () => void; onSaved: (v: Sheet) => void;
}) {
  const [search, setSearch] = useState(''); const [taskId, setTaskId] = useState<number | null>(null);
  const [date, setDate] = useState(''); const [hours, setHours] = useState(''); const [note, setNote] = useState('');
  const [error, setError] = useState<string>(); const [busy, setBusy] = useState(false); const [shown, setShown] = useState(false);
  const tasks = useQuery({ queryKey: ['work', 'time', 'tasks', search], queryFn: () => workTimeApi.tasks(search || undefined), enabled: open && !entry, placeholderData: keepPreviousData });
  if (open && !shown) {
    setShown(true); setError(undefined); setSearch('');
    setTaskId(entry?.taskId ?? null); setDate(entry?.workDate ?? (view.today >= view.weekStart && view.today <= view.weekEnd ? view.today : view.weekStart));
    setHours(entry ? String(entry.hours).replace('.', ',') : ''); setNote(entry?.note ?? '');
  }
  if (!open && shown) setShown(false);
  const save = async () => {
    const p = parseHours(hours);
    if (!p.ok || p.hours === null) { setError(p.ok ? 'Nhập số giờ.' : p.error); return; }
    if (!entry && !taskId) { setError('Chọn công việc.'); return; }
    setBusy(true);
    try {
      const v = entry ? await workTimeApi.updateEntry(entry.id, p.hours, note.trim() || null, entry.rowVersion)
        : await workTimeApi.addEntry(taskId!, date, p.hours, note.trim() || null);
      onSaved(v); onClose();
    } catch (e) { setError(err(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title={entry ? 'Sửa giờ công' : 'Thêm giờ công'}
      description="Nhập thủ công số giờ đã làm cho từng công việc, từ 0,25 đến 24 giờ mỗi ngày. Hệ thống không tự động chấm giờ."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      <div className="space-y-3">
        {error && <Alert tone="danger">{error}</Alert>}
        {entry ? <p className="text-sm"><span className="text-ink-muted">Công việc: </span>{entry.taskLabel} · {fmtDate(entry.workDate)}</p> : (
          <>
            <Field label="Tìm công việc"><Input value={search} onChange={e => setSearch(e.target.value)} placeholder="Mã hoặc tên công việc" /></Field>
            <Field label="Công việc" required>
              <Select value={taskId ?? ''} onChange={e => setTaskId(Number(e.target.value) || null)}>
                <option value="">— Chọn công việc —</option>
                {(tasks.data ?? []).map(t => <option key={t.id} value={t.id}>{t.projectCode} · {taskText(t)}</option>)}
              </Select>
            </Field>
            <Field label="Ngày" required>
              <Select value={date} onChange={e => setDate(e.target.value)}>
                {view.days.filter(d => d <= view.today).map(d => <option key={d} value={d}>{weekdayName(isoDay(d))} {fmtDate(d)}</option>)}
              </Select>
            </Field>
          </>
        )}
        <Field label="Số giờ" required hint="Theo bước 0,25 giờ (15 phút)."><Input inputMode="decimal" value={hours} onChange={e => setHours(e.target.value)} /></Field>
        <Field label="Ghi chú" hint="Tối đa 500 ký tự."><Textarea maxLength={500} value={note} onChange={e => setNote(e.target.value)} /></Field>
      </div>
    </Modal>
  );
}

function ReasonDialog({ open, title, description, label, min, action, danger, onClose, onConfirm }: {
  open: boolean; title: string; description: string; label: string; min: number; action: string; danger?: boolean; onClose: () => void; onConfirm: (text: string) => Promise<string | undefined>;
}) {
  const [text, setText] = useState(''); const [error, setError] = useState<string>(); const [busy, setBusy] = useState(false); const [shown, setShown] = useState(false);
  if (open && !shown) { setShown(true); setText(''); setError(undefined); }
  if (!open && shown) setShown(false);
  const go = async () => {
    if (text.trim().length < min) { setError(`${label} tối thiểu ${min} ký tự.`); return; }
    setBusy(true); setError(await onConfirm(text.trim())); setBusy(false);
  };
  return (
    <Modal open={open} onClose={onClose} title={title} description={description}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button variant={danger ? 'danger' : 'primary'} loading={busy} onClick={go}>{action}</Button></>}>
      {error && <Alert tone="danger" className="mb-3">{error}</Alert>}
      <Field label={label} required={min > 0}><Textarea maxLength={500} value={text} onChange={e => setText(e.target.value)} /></Field>
    </Modal>
  );
}

/** A weekly sheet: the owner edits it while DRAFT/REJECTED; approvers and managers (prj.time.manage) see it read-only. */
function SheetEditor({ view, setView, onBack }: { view: Sheet; setView: (v: Sheet) => void; onBack?: () => void }) {
  const qc = useQueryClient();
  const [extra, setExtra] = useState<LoggableTask[]>([]);
  const [adding, setAdding] = useState(false); const [editing, setEditing] = useState<(TimeEntry & { taskLabel: string }) | null>(null);
  const [submitting, setSubmitting] = useState(false); const [withdrawing, setWithdrawing] = useState(false); const [reopening, setReopening] = useState(false);
  const [picker, setPicker] = useState('');
  const s = view.sheet; const can = view.can;
  const tasks = useQuery({ queryKey: ['work', 'time', 'tasks', ''], queryFn: () => workTimeApi.tasks(), enabled: can.edit });
  const saved = (v: Sheet) => { setView(v); void qc.invalidateQueries({ queryKey: ['work', 'time', 'sheets'] }); void qc.invalidateQueries({ queryKey: ['work', 'time', 'entries'] }); };
  const fail = (e: unknown) => {
    toast.error(err(e));
    // stale copy (409) or a state change by someone else: reload the sheet
    void qc.invalidateQueries({ queryKey: ['work', 'time'] });
  };
  const rows: Row[] = useMemo(() => {
    const have = new Set(view.rows.map(r => r.taskId));
    return [...view.rows, ...extra.filter(t => !have.has(t.id)).map(t => ({ taskId: t.id, taskNo: t.taskNo, title: t.title, projectCode: t.projectCode, taskDeleted: false, entries: [] }))];
  }, [view.rows, extra]);
  // V092: the server applies the working calendar (holidays, half days, extra working days); the weekday rule is only a fallback
  const dayCap = (d: string) => {
    const i = view.days.indexOf(d);
    return view.dayCapacity?.[i] ?? (view.capacity.workingDays.includes(isoDay(d)) ? view.capacity.hoursPerDay : 0);
  };
  const calDay = (d: string) => view.calendarDays?.find(x => x.date === d);
  const commit = (row: Row, day: string) => async (hours: number | null) => {
    const e = row.entries.find(x => x.workDate === day);
    try {
      const v = hours === null ? await workTimeApi.deleteEntry(e!.id, e!.rowVersion)
        : e ? await workTimeApi.updateEntry(e.id, hours, e.note, e.rowVersion) : await workTimeApi.addEntry(row.taskId, day, hours, null);
      saved(v); return true;
    } catch (x) { fail(x); return false; }
  };
  const entries = view.rows.flatMap(r => r.entries.map(e => ({ ...e, taskLabel: `${r.projectCode} · ${taskText(r)}`, taskDeleted: r.taskDeleted }))).sort((a, b) => a.workDate.localeCompare(b.workDate));
  const over = view.total > view.weekCapacity;

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title={<span className="flex flex-wrap items-center gap-2">Bảng giờ công tuần {fmtDate(view.weekStart)} – {fmtDate(view.weekEnd)}
          <Badge tone={s ? sheetStatus[s.status].tone : 'neutral'}>{s ? sheetStatus[s.status].label : 'Chưa có giờ công'}</Badge></span>}
          subtitle={`${view.userName}${s?.submittedAt ? ` · Trình lúc ${fmtDateTime(s.submittedAt)}` : ''}${s?.decidedAt ? ` · Quyết định lúc ${fmtDateTime(s.decidedAt)}${s.decidedByName ? ` bởi ${s.decidedByName}` : ''}` : ''}`}
          actions={<div className="flex flex-wrap gap-2">
            {onBack && <Button variant="secondary" size="sm" icon={<ArrowLeft className="h-4 w-4" />} onClick={onBack}>Quay lại</Button>}
            {can.edit && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setAdding(true)}>Thêm giờ công</Button>}
            {can.submit && <Button size="sm" icon={<Send className="h-4 w-4" />} onClick={() => setSubmitting(true)}>Trình duyệt</Button>}
            {can.withdraw && <Button size="sm" variant="secondary" icon={<Undo2 className="h-4 w-4" />} onClick={() => setWithdrawing(true)}>Rút lại</Button>}
            {can.reopen && <Button size="sm" variant="danger" icon={<Unlock className="h-4 w-4" />} onClick={() => setReopening(true)}>Mở lại tuần</Button>}
          </div>} />
        <CardBody className="space-y-3">
          {s?.status === 'APPROVED' && <Alert tone="success"><span className="inline-flex items-center gap-1"><Lock className="h-4 w-4" aria-hidden />Tuần đã được duyệt và khóa. Chỉ người quản lý giờ công (không phải chính chủ) mới mở lại được, kèm lý do.</span></Alert>}
          {s?.status === 'SUBMITTED' && <Alert tone="info">Đang chờ duyệt – không sửa được. {can.withdraw ? 'Rút lại để sửa.' : ''}</Alert>}
          {s?.status === 'REJECTED' && <Alert tone="danger">Bảng giờ bị từ chối. Sửa và trình lại.</Alert>}
          {s && s.reopenCount > 0 && <Alert tone="warning">Đã mở lại {s.reopenCount} lần{s.reopenedAt ? `, gần nhất ${fmtDateTime(s.reopenedAt)}` : ''}{s.reopenedByName ? ` bởi ${s.reopenedByName}` : ''}{s.reopenReason ? `: “${s.reopenReason}”` : ''}.</Alert>}
          {s?.submitNote && <p className="text-sm"><span className="text-ink-muted">Ghi chú khi trình: </span>{s.submitNote}</p>}
          <p className="text-sm" data-testid="week-capacity"><span className="text-ink-muted">Năng lực tuần: </span><span className="font-medium">{hoursText(view.weekCapacity)} giờ</span>
            {(view.calendarDays ?? []).length > 0 && <span className="text-ink-muted"> – theo Lịch làm việc: {(view.calendarDays ?? []).map(d => `${dm(d.date)} ${calendarDayText(d)}`).join('; ')}</span>}</p>
          {can.edit && (
            <div className="flex flex-wrap items-end gap-2">
              <div className="w-full sm:w-96"><Field label="Thêm dòng công việc">
                <Select value={picker} onChange={e => { const t = tasks.data?.find(x => x.id === Number(e.target.value)); if (t) setExtra(x => [...x, t]); setPicker(''); }}>
                  <option value="">— Chọn công việc để thêm dòng —</option>
                  {(tasks.data ?? []).filter(t => !rows.some(r => r.taskId === t.id)).map(t => <option key={t.id} value={t.id}>{t.projectCode} · {taskText(t)}</option>)}
                </Select></Field></div>
              <p className="pb-2 text-xs text-ink-muted">Chỉ các công việc bạn được giao, phối hợp hoặc duyệt.</p>
            </div>
          )}
          {rows.length === 0 ? <EmptyState title="Chưa có giờ công" description={can.edit ? 'Thêm dòng công việc rồi nhập số giờ vào từng ngày.' : 'Tuần này chưa có giờ công.'} /> : (
            <div className="overflow-x-auto">
              <table className="w-full min-w-[44rem] text-left text-sm">
                <caption className="sr-only">Giờ công theo công việc và ngày</caption>
                <thead className="bg-slate-50 text-xs text-ink-muted">
                  <tr>
                    <th scope="col" className="px-2 py-2">Công việc</th>
                    {view.days.map(d => <th scope="col" key={d} className={cx('px-1 py-2 text-center', d === view.today && 'text-primary')}>
                      <abbr title={weekdayName(isoDay(d))} className="no-underline">{weekdayShortName(isoDay(d))}</abbr> {dm(d)}
                      {calDay(d) && <span className={cx('block font-normal', calDay(d)!.dayType === 'HOLIDAY' ? 'text-danger' : 'text-success')} title={calDay(d)!.dayName}>
                        {calendarDayShort(calDay(d)!)}</span>}</th>)}
                    <th scope="col" className="px-2 py-2 text-right">Tổng</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-line">
                  {rows.map(r => {
                    const sum = r.entries.reduce((a, e) => a + e.hours, 0);
                    return (
                      <tr key={r.taskId}>
                        <th scope="row" className="max-w-64 px-2 py-1.5 font-normal"><span className="block text-xs text-ink-muted">{r.projectCode}</span>
                          <span className="block truncate">{taskText(r)}</span>{r.taskDeleted && <Badge tone="warning">Công việc đã xóa</Badge>}</th>
                        {view.days.map(d => {
                          const e = r.entries.find(x => x.workDate === d);
                          const future = d > view.today;
                          return <td key={d} className="px-1 py-1.5 text-center">{can.edit && !r.taskDeleted
                            ? <HoursCell value={e} label={`Giờ ${taskText(r)} ${weekdayName(isoDay(d))} ${dm(d)}`} disabled={future} onCommit={commit(r, d)} />
                            : <span>{e ? hoursText(e.hours) : '—'}</span>}</td>;
                        })}
                        <td className="px-2 py-1.5 text-right font-medium">{hoursText(sum)}</td>
                      </tr>
                    );
                  })}
                </tbody>
                <tfoot className="border-t-2 border-line text-xs">
                  <tr>
                    <th scope="row" className="px-2 py-2 text-left">Tổng ngày / năng lực</th>
                    {view.days.map((d, i) => { const t = view.dayTotals[i] ?? 0; const c = dayCap(d); return (
                      <td key={d} className="px-1 py-2 text-center"><span className={cx('font-medium', t > c && 'text-danger')}>{hoursText(t)}</span>/{hoursText(c)}
                        {t > c && <span className="block font-semibold text-danger">{c === 0 ? 'Ngày nghỉ' : 'Vượt'}</span>}</td>); })}
                    <td className="px-2 py-2 text-right"><span className={cx('font-semibold', over && 'text-danger')}>{hoursText(view.total)}</span>/{hoursText(view.weekCapacity)}
                      {over && <span className="block font-semibold text-danger">Vượt năng lực tuần</span>}</td>
                  </tr>
                </tfoot>
              </table>
            </div>
          )}
          {can.edit && <p className="text-xs text-ink-muted">Nhập số giờ rồi nhấn Enter hoặc chuyển ô để lưu; để trống hoặc 0 để xóa. Không nhập được ngày trong tương lai.</p>}
        </CardBody>
      </Card>
      {entries.length > 0 && (
        <Card>
          <CardHeader title="Chi tiết giờ công" subtitle="Từng dòng giờ công kèm ghi chú." />
          <CardBody>
            <ul className="divide-y divide-line text-sm">
              {entries.map(e => (
                <li key={e.id} className="flex flex-wrap items-center justify-between gap-2 py-2">
                  <span className="min-w-0"><span className="block text-xs text-ink-muted">{weekdayName(isoDay(e.workDate))} {fmtDate(e.workDate)} · {e.taskLabel}</span>
                    <span className="block"><span className="font-medium">{hoursText(e.hours)} giờ</span>{e.note ? ` – ${e.note}` : ''}</span></span>
                  {can.edit && !e.taskDeleted && <span className="flex gap-1">
                    <Button size="sm" variant="ghost" icon={<Pencil className="h-4 w-4" />} aria-label={`Sửa giờ công ${e.taskLabel} ngày ${dm(e.workDate)}`} onClick={() => setEditing(e)}>Sửa</Button>
                    <Button size="sm" variant="ghost" icon={<Trash2 className="h-4 w-4" />} aria-label={`Xóa giờ công ${e.taskLabel} ngày ${dm(e.workDate)}`}
                      onClick={async () => { try { saved(await workTimeApi.deleteEntry(e.id, e.rowVersion)); toast.success('Đã xóa giờ công.'); } catch (x) { fail(x); } }}>Xóa</Button>
                  </span>}
                </li>
              ))}
            </ul>
          </CardBody>
        </Card>
      )}
      {s && (s.status !== 'DRAFT' || s.workflowInstanceId) && <ApprovalCard type="TIMESHEET" id={s.id} title="Phê duyệt bảng giờ công" />}
      <p className="text-xs text-ink-muted">Giờ công dùng để theo dõi và báo cáo; hệ thống chưa chuyển giờ công thành chi phí dự án hay bút toán kế toán.</p>
      <EntryDialog open={adding || !!editing} view={view} entry={editing} onClose={() => { setAdding(false); setEditing(null); }} onSaved={v => { saved(v); toast.success('Đã lưu giờ công.'); }} />
      {s && <>
        <ReasonDialog open={submitting} title="Trình duyệt bảng giờ công" description={`Tổng ${hoursText(view.total)} giờ. Sau khi trình, bảng giờ bị khóa cho đến khi được duyệt, bị từ chối hoặc bạn rút lại.`}
          label="Ghi chú (không bắt buộc)" min={0} action="Trình duyệt" onClose={() => setSubmitting(false)}
          onConfirm={async note => { try { saved(await workTimeApi.submit(s.id, s.rowVersion, note || null)); setSubmitting(false); toast.success('Đã trình duyệt bảng giờ công.'); return undefined; } catch (e) { void qc.invalidateQueries({ queryKey: ['work', 'time'] }); return err(e); } }} />
        <ReasonDialog open={withdrawing} title="Rút lại bảng giờ công" description="Bảng giờ quay về trạng thái nháp để sửa; cần trình lại để được duyệt."
          label="Lý do (không bắt buộc)" min={0} action="Rút lại" onClose={() => setWithdrawing(false)}
          onConfirm={async c => { try { await workflowApi.cancel(s.workflowInstanceId!, c || null); setWithdrawing(false); toast.success('Đã rút lại.'); await qc.invalidateQueries({ queryKey: ['work', 'time'] }); return undefined; } catch (e) { return err(e); } }} />
        <ReasonDialog open={reopening} title="Mở lại tuần đã duyệt" danger description="Bảng giờ quay về nháp để người lập sửa và trình lại. Hành động được ghi nhật ký và người lập được thông báo."
          label="Lý do mở lại" min={5} action="Mở lại" onClose={() => setReopening(false)}
          onConfirm={async r => { try { saved(await workTimeApi.reopen(s.id, s.rowVersion, r)); setReopening(false); toast.success('Đã mở lại bảng giờ công.'); return undefined; } catch (e) { void qc.invalidateQueries({ queryKey: ['work', 'time'] }); return err(e); } }} />
      </>}
    </div>
  );
}

function MyWeek() {
  const qc = useQueryClient();
  const [week, setWeek] = useState<string | undefined>();
  const q = useQuery({ queryKey: ['work', 'time', 'week', week ?? 'current'], queryFn: () => workTimeApi.week(week), placeholderData: keepPreviousData });
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const v = q.data;
  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-center gap-2">
        <Button size="sm" variant="secondary" icon={<ChevronLeft className="h-4 w-4" />} onClick={() => setWeek(addDays(v.weekStart, -7))}>Tuần trước</Button>
        <Button size="sm" variant="secondary" onClick={() => setWeek(undefined)}>Tuần này</Button>
        <Button size="sm" variant="secondary" disabled={v.today < addDays(v.weekStart, 7)} onClick={() => setWeek(addDays(v.weekStart, 7))}>Tuần sau<ChevronRight className="h-4 w-4" aria-hidden /></Button>
      </div>
      <SheetEditor key={v.weekStart} view={v} setView={n => qc.setQueryData(['work', 'time', 'week', week ?? 'current'], n)} />
    </div>
  );
}

function SheetDetail({ id, onBack }: { id: number; onBack: () => void }) {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['work', 'time', 'sheet', id], queryFn: () => workTimeApi.sheet(id) });
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <div className="space-y-3"><Button variant="secondary" size="sm" icon={<ArrowLeft className="h-4 w-4" />} onClick={onBack}>Quay lại</Button><ErrorState error={q.error} onRetry={() => q.refetch()} /></div>;
  return <SheetEditor view={q.data} setView={n => qc.setQueryData(['work', 'time', 'sheet', id], n)} onBack={onBack} />;
}

const sheetColumns: Column<TimesheetListItem>[] = [
  { key: 'user', header: 'Người lập', cell: s => s.userName },
  { key: 'week', header: 'Tuần', cell: s => `${fmtDate(s.weekStart)} – ${fmtDate(addDays(s.weekStart, 6))}` },
  { key: 'status', header: 'Trạng thái', cell: s => <Badge tone={sheetStatus[s.status].tone}>{sheetStatus[s.status].label}</Badge> },
  { key: 'hours', header: 'Tổng giờ', align: 'right', cell: s => hoursText(s.totalHours) },
  { key: 'submitted', header: 'Trình lúc', cell: s => fmtDateTime(s.submittedAt), hideBelow: 'xl' },
  { key: 'reopen', header: 'Mở lại', align: 'right', cell: s => s.reopenCount || '—', hideBelow: 'xl' },
];

function SheetList({ onOpen }: { onOpen: (id: number) => void }) {
  const canManage = useCan(P.workTime.manage);
  const [box, setBox] = useState<'mine' | 'all'>(canManage ? 'all' : 'mine');
  const [status, setStatus] = useState(''); const [page, setPage] = useState(1); const [pageSize, setPageSize] = useState(20);
  const params = { box, status: status || undefined, page, pageSize };
  const q = useQuery({ queryKey: ['work', 'time', 'sheets', params], queryFn: () => workTimeApi.sheets(params), placeholderData: keepPreviousData });
  return (
    <div className="space-y-3">
      <div className="flex flex-wrap gap-2">
        {canManage && <div className="w-full sm:w-56"><Field label="Phạm vi"><Select value={box} onChange={e => { setBox(e.target.value as 'mine' | 'all'); setPage(1); }}>
          <option value="all">Mọi bảng giờ của công ty</option><option value="mine">Bảng giờ của tôi</option></Select></Field></div>}
        <div className="w-full sm:w-48"><Field label="Trạng thái"><Select value={status} onChange={e => { setStatus(e.target.value); setPage(1); }}>
          <option value="">Mọi trạng thái</option>{(Object.keys(sheetStatus) as TimesheetStatus[]).map(k => <option key={k} value={k}>{sheetStatus[k].label}</option>)}</Select></Field></div>
      </div>
      <DataTable caption="Danh sách bảng giờ công" columns={sheetColumns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()}
        rowKey={s => s.id} onRowClick={s => onOpen(s.id)} onPage={setPage} onPageSize={n => { setPageSize(n); setPage(1); }}
        mobileCard={s => <div className="space-y-1"><p className="font-medium">{s.userName}</p><p className="text-xs text-ink-muted">Tuần {fmtDate(s.weekStart)} · {hoursText(s.totalHours)} giờ</p>
          <Badge tone={sheetStatus[s.status].tone}>{sheetStatus[s.status].label}</Badge></div>}
        empty={<EmptyState title="Chưa có bảng giờ công" description="Bảng giờ được tạo khi nhập giờ công đầu tiên của tuần." />} />
    </div>
  );
}

const entryColumns: Column<TimeEntryListItem>[] = [
  { key: 'date', header: 'Ngày', cell: e => fmtDate(e.workDate) },
  { key: 'person', header: 'Người làm', cell: e => e.personName },
  { key: 'project', header: 'Dự án', cell: e => e.projectCode, hideBelow: 'xl' },
  { key: 'task', header: 'Công việc', cell: e => taskText({ taskNo: e.taskNo, title: e.taskTitle }) },
  { key: 'hours', header: 'Giờ', align: 'right', cell: e => hoursText(e.hours) },
  { key: 'status', header: 'Bảng giờ', cell: e => <Badge tone={sheetStatus[e.sheetStatus].tone}>{sheetStatus[e.sheetStatus].label}</Badge> },
];

function EntryList() {
  const [project, setProject] = useState<{ id: number | null; label: string | null }>({ id: null, label: null });
  const [from, setFrom] = useState(''); const [to, setTo] = useState(''); const [page, setPage] = useState(1); const [pageSize, setPageSize] = useState(20);
  const params = { projectId: project.id ?? undefined, from: from || undefined, to: to || undefined, page, pageSize };
  const q = useQuery({ queryKey: ['work', 'time', 'entries', params], queryFn: () => workTimeApi.entries(params), placeholderData: keepPreviousData });
  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-end gap-2">
        <div className="w-full sm:w-72"><Field label="Dự án"><ProjectPicker value={project.id} valueLabel={project.label} placeholder="Mọi dự án được xem" onChange={(id, label) => { setProject({ id, label }); setPage(1); }} /></Field></div>
        <div className="w-full sm:w-44"><Field label="Từ ngày"><Input type="date" value={from} onChange={e => { setFrom(e.target.value); setPage(1); }} /></Field></div>
        <div className="w-full sm:w-44"><Field label="Đến ngày"><Input type="date" value={to} onChange={e => { setTo(e.target.value); setPage(1); }} /></Field></div>
      </div>
      {q.data && <p className="text-sm">Tổng: <span className="font-semibold">{hoursText(q.data.totalHours)} giờ</span> ({q.data.page.total} dòng). Gồm giờ công của bạn và của các dự án bạn được xem; chưa quy đổi thành chi phí.</p>}
      <DataTable caption="Giờ công theo dự án" columns={entryColumns} data={q.data?.page} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()}
        rowKey={e => e.id} onPage={setPage} onPageSize={n => { setPageSize(n); setPage(1); }}
        mobileCard={e => <div className="space-y-1"><p className="text-xs text-ink-muted">{fmtDate(e.workDate)} · {e.projectCode} · {e.personName}</p>
          <p className="font-medium">{taskText({ taskNo: e.taskNo, title: e.taskTitle })}</p><p>{hoursText(e.hours)} giờ</p></div>}
        empty={<EmptyState title="Chưa có giờ công" description="Không có giờ công khớp bộ lọc." />} />
    </div>
  );
}

/** Timesheet ("Bảng giờ công", V086): manual hours per task and day, one sheet per person and week, approved through the workflow engine. */
export function TimesheetView() {
  const [sp, setSp] = useSearchParams();
  const canLog = useCan(P.workTime.log); const canView = useCan(P.workTime.view); const canManage = useCan(P.workTime.manage);
  const sheetId = Number(sp.get('sheet')) || null;
  const tabs = [...(canLog ? [{ key: 'week', label: 'Tuần của tôi' }] : []), { key: 'sheets', label: canManage ? 'Các bảng giờ' : 'Bảng giờ đã lập' },
    ...(canView || canLog ? [{ key: 'entries', label: 'Giờ công theo dự án' }] : [])];
  const requested = sp.get('ts') ?? tabs[0]!.key;
  const tab = tabs.some(t => t.key === requested) ? requested : tabs[0]!.key;
  if (sheetId) return <SheetDetail id={sheetId} onBack={() => setSp(s => { s.delete('sheet'); return s; })} />;
  return (
    <div className="space-y-3">
      <Tabs idPrefix="ts" variant="pill" label="Các mục bảng giờ công" items={tabs} value={tab} onChange={k => setSp(s => { s.set('ts', k); return s; }, { replace: true })} />
      <div role="tabpanel" id={`ts-panel-${tab}`} aria-labelledby={`ts-${tab}`}>
        {tab === 'week' && <MyWeek />}
        {tab === 'sheets' && <SheetList onOpen={id => setSp(s => { s.set('sheet', String(id)); return s; })} />}
        {tab === 'entries' && <EntryList />}
      </div>
    </div>
  );
}
