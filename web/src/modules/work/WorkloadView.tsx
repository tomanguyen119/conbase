import { useMemo, useState } from 'react';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { CalendarOff, ChevronLeft, ChevronRight, Settings2 } from 'lucide-react';
import { Alert, Badge, Button, Checkbox, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, cx, toast } from '../../design-system';
import { ProjectPicker } from '../../components/EntityPicker';
import { useCan } from '../../hooks/usePermission';
import { HttpError } from '../../services/http';
import { workTimeApi } from '../../services/workTimeApi';
import { P } from '../../types/permissions';
import type { CapacitySettings, WorkloadView as Workload } from '../../types/work';
import { fmtDate } from '../../utils/format';
import { addDays, calendarDayShort, calendarDayText, dm, hoursText, isoDay, loadState, monday, weekdayName, weekdayShortName } from './calendarModel';

const hrStatus: Record<string, { label: string; tone: 'success' | 'warning' | 'danger' }> = {
  ACTIVE: { label: 'Đang làm việc', tone: 'success' }, ON_LEAVE: { label: 'Tạm nghỉ (HrOnline)', tone: 'warning' }, TERMINATED: { label: 'Đã nghỉ việc', tone: 'danger' },
};
const err = (e: unknown) => (e instanceof HttpError ? e.message : String(e));
const localToday = () => new Date(Date.now() - new Date().getTimezoneOffset() * 60_000).toISOString().slice(0, 10);

/** Tenant capacity used when HrOnline has no leave/attendance data: hours per day and working weekdays (prj.task.config). */
export function CapacityDialog({ open, current, onClose }: { open: boolean; current: CapacitySettings; onClose: () => void }) {
  const qc = useQueryClient();
  const [hours, setHours] = useState(String(current.hoursPerDay)); const [daysOn, setDaysOn] = useState<number[]>(current.workingDays);
  const [error, setError] = useState<string>(); const [busy, setBusy] = useState(false); const [shown, setShown] = useState(false);
  if (open && !shown) { setShown(true); setHours(String(current.hoursPerDay)); setDaysOn(current.workingDays); setError(undefined); }
  if (!open && shown) setShown(false);
  const save = async () => {
    const h = Number(hours.replace(',', '.'));
    if (!Number.isFinite(h) || h < 0.5 || h > 24 || Math.round(h * 4) !== h * 4) { setError('Số giờ mỗi ngày từ 0,5 đến 24, theo bước 0,25.'); return; }
    if (daysOn.length === 0) { setError('Chọn ít nhất một ngày làm việc.'); return; }
    setBusy(true);
    try { await workTimeApi.saveCapacity(h, [...daysOn].sort(), current.rowVersion); toast.success('Đã lưu năng lực làm việc.'); await qc.invalidateQueries({ queryKey: ['work'] }); onClose(); }
    catch (e) { setError(err(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title="Năng lực làm việc mặc định"
      description="Giờ chuẩn và ngày làm việc trong tuần của toàn doanh nghiệp. Ngày nghỉ lễ, nghỉ nửa ngày và ngày làm bù nhập ở Lịch làm việc (tab Quy trình)."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      <div className="space-y-3">
        {error && <Alert tone="danger">{error}</Alert>}
        <Field label="Số giờ làm mỗi ngày" hint="Từ 0,5 đến 24 giờ."><Input inputMode="decimal" value={hours} onChange={e => setHours(e.target.value)} /></Field>
        <fieldset><legend className="mb-1 text-sm font-medium">Ngày làm việc trong tuần</legend>
          <div className="flex flex-wrap gap-3">{[1, 2, 3, 4, 5, 6, 7].map(d => (
            <Checkbox key={d} label={weekdayName(d)} checked={daysOn.includes(d)} onChange={v => setDaysOn(x => (v ? [...x, d] : x.filter(y => y !== d)))} />))}</div>
        </fieldset>
      </div>
    </Modal>
  );
}

function Cell({ load, capacity, logged }: { load: number; capacity: number; logged: number }) {
  const s = loadState(load, capacity);
  const over = s.tone === 'danger';
  return (
    <div className={cx('rounded px-1 py-0.5 text-center', over ? 'bg-red-50 text-red-900 ring-1 ring-red-300' : s.tone === 'warning' ? 'bg-amber-50' : '')}>
      <p className="whitespace-nowrap font-medium">{hoursText(load)}<span className="text-ink-muted">/{hoursText(capacity)}</span></p>
      {(over || load > 0) && <p className={cx('text-[11px]', over ? 'font-semibold' : 'text-ink-muted')}>{s.label}</p>}
      {logged > 0 && <p className="text-[11px] text-ink-muted">Đã ghi {hoursText(logged)}</p>}
    </div>
  );
}

/** Workload (V086): planned hours per person and day/week vs capacity. Read-only; only tasks of projects in the reader's scope are counted. */
export function WorkloadView() {
  const canConfig = useCan(P.work.config);
  const [gran, setGran] = useState<'day' | 'week'>('week');
  const [start, setStart] = useState(() => monday(localToday()));
  const [project, setProject] = useState<{ id: number | null; label: string | null }>({ id: null, label: null });
  const [dept, setDept] = useState(''); const [onlyOver, setOnlyOver] = useState(false); const [editing, setEditing] = useState(false);
  const span = gran === 'day' ? 14 : 8 * 7;
  const params = { from: start, to: addDays(start, span - 1), granularity: gran, projectId: project.id ?? undefined };
  const q = useQuery({ queryKey: ['work', 'workload', params], queryFn: () => workTimeApi.workload(params), placeholderData: keepPreviousData });
  const data: Workload | undefined = q.data;
  const departments = useMemo(() => [...new Set((data?.people ?? []).map(p => p.departmentName ?? ''))].sort(), [data]);
  const people = (data?.people ?? []).filter(p => (!dept || (p.departmentName ?? '') === (dept === '—' ? '' : dept)) && (!onlyOver || p.overloadedPeriods > 0));
  const cap = data?.capacity;
  const unestimated = (data?.people ?? []).reduce((s, p) => s + p.unestimatedTasks, 0);
  const calDays = new Map((data?.calendarDays ?? []).map(d => [d.date, d]));

  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-end gap-2">
        <div className="w-full sm:w-40"><Field label="Đơn vị thời gian"><Select value={gran} onChange={e => { setGran(e.target.value as 'day' | 'week'); setStart(s => monday(s)); }}>
          <option value="week">Theo tuần (8 tuần)</option><option value="day">Theo ngày (14 ngày)</option></Select></Field></div>
        <div className="w-full sm:w-72"><Field label="Dự án"><ProjectPicker value={project.id} valueLabel={project.label} placeholder="Mọi dự án được xem" onChange={(id, label) => setProject({ id, label })} /></Field></div>
        <div className="w-full sm:w-56"><Field label="Phòng ban"><Select value={dept} onChange={e => setDept(e.target.value)}>
          <option value="">Mọi phòng ban</option>{departments.map(d => <option key={d || '—'} value={d || '—'}>{d || 'Chưa có phòng ban'}</option>)}</Select></Field></div>
        <div className="pb-2"><Checkbox label="Chỉ người quá tải" checked={onlyOver} onChange={setOnlyOver} /></div>
        {canConfig && cap && <Button variant="secondary" icon={<Settings2 className="h-4 w-4" />} onClick={() => setEditing(true)}>Năng lực mặc định</Button>}
      </div>
      <div className="flex flex-wrap items-center gap-2">
        <Button size="sm" variant="secondary" icon={<ChevronLeft className="h-4 w-4" />} onClick={() => setStart(s => addDays(s, -span))}>Trước</Button>
        <Button size="sm" variant="secondary" onClick={() => setStart(monday(data?.today ?? localToday()))}>Tuần này</Button>
        <Button size="sm" variant="secondary" onClick={() => setStart(s => addDays(s, span))}>Sau<ChevronRight className="h-4 w-4" aria-hidden /></Button>
        <h2 className="ml-1 text-base font-semibold" aria-live="polite">{fmtDate(params.from)} – {fmtDate(params.to)}</h2>
      </div>
      {cap && (
        <Alert tone="info">
          <p>Tải = số giờ ước tính của công việc (việc lá, đã giao, có hạn) chia cho các ngày làm việc từ ngày bắt đầu đến hạn theo số giờ làm của từng ngày. Năng lực = {hoursText(cap.hoursPerDay)} giờ/ngày × ngày làm việc
            ({cap.workingDays.map(weekdayShortName).join(', ')}){cap.configured ? '' : ' – giá trị mặc định, doanh nghiệp chưa cấu hình'}.</p>
          <p className="mt-1">Đã trừ ngày nghỉ lễ / ngày nghỉ của doanh nghiệp (nghỉ nửa ngày tính theo số giờ còn làm) và cộng ngày làm bù theo Lịch làm việc{canConfig ? <> (<Link className="underline" to="/work-management?view=settings#lich-lam-viec">sửa Lịch làm việc</Link>)</> : ''}.</p>
          <p className="mt-1 font-medium">Chưa trừ ngày nghỉ phép cá nhân: HrOnline chưa cung cấp dữ liệu nghỉ phép/chấm công. Chỉ ngày thôi việc trong HrOnline được dùng để dừng tính năng lực.</p>
          <p className="mt-1">Chỉ tính công việc thuộc các dự án bạn được xem; tải thực tế của một người có thể cao hơn.</p>
        </Alert>
      )}
      {q.isLoading ? <PageLoader /> : q.error || !data ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : (
        <>
          {!data.hrDataLinked && <Alert tone="warning">Chưa liên kết dữ liệu nhân sự HrOnline – mã nhân viên, chức danh và trạng thái làm việc sẽ để trống.</Alert>}
          {data.truncated && <Alert tone="warning">Chỉ hiển thị 300 người đầu tiên. Chọn dự án để thu hẹp.</Alert>}
          {unestimated > 0 && <Alert tone="warning">{unestimated} công việc chưa có số giờ ước tính nên không được tính vào tải.</Alert>}
          {data.calendarDays.length > 0 && (
            <div className="rounded-card border border-line bg-surface px-3 py-2 text-xs" aria-label="Ngày nghỉ và ngày làm bù trong khoảng">
              <p className="flex items-center gap-1 font-medium"><CalendarOff className="h-4 w-4" aria-hidden />Lịch làm việc trong khoảng</p>
              <ul className="mt-1 flex flex-wrap gap-x-4 gap-y-1">
                {data.calendarDays.map(d => <li key={d.date}><span className="font-medium">{fmtDate(d.date)}</span> – {calendarDayText(d)}</li>)}
              </ul>
            </div>
          )}
          {people.length === 0 ? <EmptyState title="Không có dữ liệu tải công việc" description="Không có người nào có công việc trong khoảng và bộ lọc đã chọn." /> : (
            <div className="overflow-x-auto rounded-card border border-line bg-surface">
              <table className="w-full min-w-[40rem] text-left text-xs">
                <caption className="sr-only">Tải công việc theo người và {gran === 'day' ? 'ngày' : 'tuần'} (giờ tải / giờ năng lực)</caption>
                <thead className="bg-slate-50 text-ink-muted">
                  <tr>
                    <th scope="col" className="sticky left-0 z-10 bg-slate-50 px-2 py-2 text-sm">Người</th>
                    {data.periods.map(p => (
                      <th scope="col" key={p.start} className="px-1 py-2 text-center font-medium">
                        {gran === 'day' ? <><abbr title={weekdayName(isoDay(p.start))} className="no-underline">{weekdayShortName(isoDay(p.start))}</abbr><br />{dm(p.start)}
                          {calDays.get(p.start) && <span className={cx('block font-normal', calDays.get(p.start)!.dayType === 'HOLIDAY' ? 'text-danger' : 'text-success')}>
                            {calendarDayShort(calDays.get(p.start)!)}<span className="sr-only">: {calDays.get(p.start)!.dayName}</span></span>}</>
                          : <>Tuần {dm(p.start)}<br /><span className="font-normal">{p.workingDays} ngày làm{p.holidays > 0 ? ` · ${p.holidays} ngày nghỉ` : ''}</span></>}
                      </th>))}
                    <th scope="col" className="px-2 py-2 text-right">Tổng</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-line">
                  {people.map(p => (
                    <tr key={p.userId}>
                      <th scope="row" className="sticky left-0 z-10 bg-surface px-2 py-1.5 text-left align-top font-normal">
                        <p className="font-medium text-sm">{p.fullName}</p>
                        <p className="text-ink-muted">{[p.employeeCode, p.jobTitle, p.departmentName].filter(Boolean).join(' · ') || '—'}</p>
                        {p.hrStatus && p.hrStatus !== 'ACTIVE' && <Badge tone={hrStatus[p.hrStatus]?.tone ?? 'warning'}>{hrStatus[p.hrStatus]?.label ?? p.hrStatus}</Badge>}
                        {p.terminationDate && <p className="text-ink-muted">Thôi việc từ {fmtDate(p.terminationDate)}</p>}
                        {p.overloadedPeriods > 0 && <p className="font-semibold text-danger">Quá tải {p.overloadedPeriods} {gran === 'day' ? 'ngày' : 'tuần'}</p>}
                      </th>
                      {p.cells.map(c => <td key={c.start} className="px-1 py-1.5 align-top"><Cell load={c.loadHours} capacity={c.capacityHours} logged={c.loggedHours} /></td>)}
                      <td className="px-2 py-1.5 text-right align-top">
                        <p className="whitespace-nowrap font-medium">{hoursText(p.totalLoad)}/{hoursText(p.totalCapacity)} giờ</p>
                        <p className="text-ink-muted">{p.taskCount} việc</p>
                        {p.totalLogged > 0 && <p className="text-ink-muted">Đã ghi {hoursText(p.totalLogged)}</p>}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
          <p className="text-xs text-ink-muted">Mỗi ô: giờ tải / giờ năng lực. “Quá tải” khi tải vượt năng lực; “Ngoài giờ làm” khi có tải vào ngày không làm việc. “Đã ghi” là giờ công đã nhập trong bảng giờ công.</p>
        </>
      )}
      {cap && <CapacityDialog open={editing} current={cap} onClose={() => setEditing(false)} />}
    </div>
  );
}
