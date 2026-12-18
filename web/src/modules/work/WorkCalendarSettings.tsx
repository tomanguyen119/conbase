import { useEffect, useRef, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { CalendarDays, ChevronLeft, ChevronRight, Copy, Download, Edit3, Plus, Settings2, Trash2, Upload } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, Checkbox, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Textarea, toast } from '../../design-system';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { HttpError } from '../../services/http';
import { workTimeApi } from '../../services/workTimeApi';
import type { CapacitySettings, WorkCalendarDay, WorkCalendarDayInput, WorkCalendarDayType, WorkCalendarImportResult } from '../../types/work';
import { fmtDate, fmtDateTime } from '../../utils/format';
import { hoursText, isoDay, parseHours, weekdayName, weekdayShortName } from './calendarModel';
import { CapacityDialog } from './WorkloadView';

const err = (e: unknown) => (e instanceof HttpError ? e.message : String(e));
const vnYear = () => new Date(Date.now() + 7 * 3_600_000).getUTCFullYear();
export const dayTypeLabel: Record<WorkCalendarDayType, string> = { HOLIDAY: 'Ngày nghỉ', WORKDAY: 'Ngày làm bù' };
/** Columns of the import file – the same names the server reads (WorkCalendarValues). */
export const importColumns = ['Ngày', 'Tên ngày', 'Loại', 'Số giờ làm', 'Chỉ công ty hiện tại', 'Ghi chú'];

/** Problems of the day form (the server checks again). */
export function dayProblems(f: { calendarDate: string; dayType: WorkCalendarDayType; dayName: string; hours: string }): Record<string, string> {
  const e: Record<string, string> = {};
  if (!/^\d{4}-\d{2}-\d{2}$/.test(f.calendarDate)) e.calendarDate = 'Chọn ngày.';
  if (!f.dayName.trim()) e.dayName = 'Nhập tên ngày.';
  else if (f.dayName.trim().length > 200) e.dayName = 'Tối đa 200 ký tự.';
  const h = parseHours(f.hours);
  if (!h.ok) e.hours = h.error;
  else if (h.hours != null && f.dayType === 'HOLIDAY' && h.hours >= 24) e.hours = 'Ngày nghỉ một phần: dưới 24 giờ làm (để trống = nghỉ cả ngày).';
  return e;
}

function DayDialog({ open, day, year, onClose, onSaved }: { open: boolean; day: WorkCalendarDay | null; year: number; onClose: () => void; onSaved: () => void }) {
  const [f, setF] = useState({ calendarDate: '', dayType: 'HOLIDAY' as WorkCalendarDayType, dayName: '', hours: '', companyOnly: false, note: '' });
  const [errors, setErrors] = useState<Record<string, string>>({}); const [error, setError] = useState<string>(); const [busy, setBusy] = useState(false);
  useEffect(() => {
    if (!open) return;
    setF(day ? { calendarDate: day.calendarDate, dayType: day.dayType, dayName: day.dayName, hours: day.workingHours != null ? String(day.workingHours).replace('.', ',') : '', companyOnly: day.companyOnly, note: day.note ?? '' }
      : { calendarDate: `${year}-01-01`, dayType: 'HOLIDAY', dayName: '', hours: '', companyOnly: false, note: '' });
    setErrors({}); setError(undefined);
  }, [open, day, year]);
  const save = async () => {
    const e = dayProblems(f);
    setErrors(e);
    if (Object.keys(e).length) return;
    const h = parseHours(f.hours);
    const input: WorkCalendarDayInput = { calendarDate: f.calendarDate, dayType: f.dayType, dayName: f.dayName.trim(), workingHours: h.ok ? h.hours : null,
      companyOnly: f.companyOnly, note: f.note.trim() || null, rowVersion: day?.rowVersion ?? null };
    setBusy(true); setError(undefined);
    try {
      if (day) await workTimeApi.updateCalendarDay(day.id, input); else await workTimeApi.addCalendarDay(input);
      toast.success(day ? 'Đã lưu ngày.' : 'Đã thêm ngày vào lịch làm việc.'); onSaved(); onClose();
    } catch (x) { setError(err(x)); } finally { setBusy(false); }
  };
  const wd = /^\d{4}-\d{2}-\d{2}$/.test(f.calendarDate) ? weekdayName(isoDay(f.calendarDate)) : '';
  return (
    <Modal open={open} onClose={onClose} title={day ? 'Sửa ngày trong lịch làm việc' : 'Thêm ngày nghỉ / ngày làm bù'}
      description="Nhập theo thông báo chính thức của năm. Conbase không tự điền ngày lễ."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      <div className="space-y-3">
        {error && <Alert tone="danger">{error}</Alert>}
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Ngày" required error={errors.calendarDate} hint={wd}><Input type="date" value={f.calendarDate} onChange={e => setF(x => ({ ...x, calendarDate: e.target.value }))} /></Field>
          <Field label="Loại">
            <Select value={f.dayType} onChange={e => setF(x => ({ ...x, dayType: e.target.value as WorkCalendarDayType }))}>
              <option value="HOLIDAY">Ngày nghỉ (lễ / nghỉ của doanh nghiệp)</option><option value="WORKDAY">Ngày làm bù (làm việc thêm)</option>
            </Select>
          </Field>
          <Field label="Tên ngày" required error={errors.dayName} className="sm:col-span-2"><Input value={f.dayName} maxLength={200} onChange={e => setF(x => ({ ...x, dayName: e.target.value }))} /></Field>
          <Field label="Số giờ làm" error={errors.hours}
            hint={f.dayType === 'HOLIDAY' ? 'Để trống = nghỉ cả ngày; nhập số giờ còn làm nếu nghỉ một phần (ví dụ 4).' : 'Để trống = giờ chuẩn mỗi ngày.'}>
            <Input inputMode="decimal" value={f.hours} onChange={e => setF(x => ({ ...x, hours: e.target.value }))} />
          </Field>
          <div className="pt-6"><Checkbox label="Chỉ áp dụng cho công ty hiện tại" checked={f.companyOnly} onChange={v => setF(x => ({ ...x, companyOnly: v }))} /></div>
          <Field label="Ghi chú" className="sm:col-span-2"><Textarea value={f.note} maxLength={500} onChange={e => setF(x => ({ ...x, note: e.target.value }))} /></Field>
        </div>
      </div>
    </Modal>
  );
}

function ImportDialog({ open, onClose, onDone }: { open: boolean; onClose: () => void; onDone: () => void }) {
  const [file, setFile] = useState<File | null>(null); const [result, setResult] = useState<WorkCalendarImportResult | null>(null);
  const [error, setError] = useState<string>(); const [busy, setBusy] = useState(false);
  const input = useRef<HTMLInputElement>(null);
  useEffect(() => { if (open) { setFile(null); setResult(null); setError(undefined); } }, [open]);
  const run = async (apply: boolean) => {
    if (!file) { setError('Chọn tệp .xlsx hoặc .csv.'); return; }
    setBusy(true); setError(undefined);
    try {
      const r = await workTimeApi.importCalendarDays(file, apply);
      setResult(r);
      if (r.applied) { toast.success(`Đã nhập ${r.created} ngày${r.skipped ? `, bỏ qua ${r.skipped} ngày đã có` : ''}.`); onDone(); onClose(); }
    } catch (x) { setError(err(x)); } finally { setBusy(false); }
  };
  const canApply = !!result && result.errors.length === 0 && result.rows.some(r => !r.exists);
  return (
    <Modal open={open} onClose={onClose} size="lg" title="Nhập ngày nghỉ / làm bù từ Excel hoặc CSV"
      description={`Cột: ${importColumns.join(', ')}. Loại: "Nghỉ" hoặc "Làm bù"; Chỉ công ty hiện tại: Có / Không. Ngày đã có được bỏ qua.`}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button variant="secondary" loading={busy && !canApply} onClick={() => run(false)}>Kiểm tra tệp</Button>
        <Button disabled={!canApply} loading={busy && canApply} onClick={() => run(true)}>Nhập</Button></>}>
      <div className="space-y-3 text-sm">
        {error && <Alert tone="danger">{error}</Alert>}
        <div><label htmlFor="wcal-import-file" className="mb-1.5 block text-sm font-medium text-ink">Tệp (.xlsx, .csv)</label>
          <input id="wcal-import-file" ref={input} type="file" accept=".xlsx,.csv" className="block w-full max-w-full text-sm"
            onChange={e => { setFile(e.target.files?.[0] ?? null); setResult(null); }} /></div>
        {result && (
          <>
            {result.errors.length > 0 && <Alert tone="danger"><p className="font-medium">Tệp có {result.errors.length} dòng lỗi – chưa nhập gì.</p>
              <ul className="mt-1 list-disc pl-5">{result.errors.map(x => <li key={x.rowNo}>Dòng {x.rowNo}: {x.message}</li>)}</ul></Alert>}
            {result.errors.length === 0 && <Alert tone="success">{result.rows.length} dòng hợp lệ{result.skipped ? `, ${result.skipped} ngày đã có sẽ được bỏ qua` : ''}. Nhấn “Nhập” để lưu.</Alert>}
            <ul className="max-h-60 divide-y divide-line overflow-y-auto rounded border border-line">
              {result.rows.map(r => <li key={r.rowNo} className="px-2 py-1">Dòng {r.rowNo}: {fmtDate(r.calendarDate)} – {r.dayName} ({dayTypeLabel[r.dayType]}{r.workingHours != null ? `, ${hoursText(r.workingHours)} giờ làm` : ''}{r.companyOnly ? ', chỉ công ty hiện tại' : ''}){r.exists ? ' – đã có, bỏ qua' : ''}</li>)}
            </ul>
          </>
        )}
      </div>
    </Modal>
  );
}

function CopyDialog({ open, year, onClose, onDone }: { open: boolean; year: number; onClose: () => void; onDone: () => void }) {
  const from = year - 1;
  const q = useQuery({ queryKey: ['work', 'calendar-days', from], queryFn: () => workTimeApi.calendarYear(from), enabled: open });
  const [ids, setIds] = useState<number[]>([]); const [error, setError] = useState<string>(); const [busy, setBusy] = useState(false);
  useEffect(() => { if (open) { setIds([]); setError(undefined); } }, [open]);
  const run = async () => {
    if (ids.length === 0) { setError('Chọn ít nhất một ngày.'); return; }
    setBusy(true); setError(undefined);
    try {
      const r = await workTimeApi.copyCalendarDays(from, year, ids);
      toast.success(`Đã sao chép ${r.created} ngày sang năm ${year}.`);
      if (r.skipped.length) toast.info(`Bỏ qua: ${r.skipped.join(' ')}`);
      onDone(); onClose();
    } catch (x) { setError(err(x)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title={`Sao chép từ năm ${from} sang năm ${year}`}
      description="Chỉ chọn ngày nghỉ có ngày dương lịch cố định. Ngày lễ theo âm lịch đổi ngày mỗi năm – hãy nhập lại theo thông báo của năm."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={run}>Sao chép {ids.length || ''} ngày</Button></>}>
      {q.isLoading ? <PageLoader /> : q.error || !q.data ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : q.data.days.length === 0
        ? <EmptyState title={`Năm ${from} chưa có ngày nào`} /> : (
          <div className="space-y-2">
            {error && <Alert tone="danger">{error}</Alert>}
            <ul className="divide-y divide-line">
              {q.data.days.map(d => (
                <li key={d.id}><Checkbox label={`${fmtDate(d.calendarDate)} → ${d.calendarDate.slice(8, 10)}/${d.calendarDate.slice(5, 7)}/${year}: ${d.dayName} (${dayTypeLabel[d.dayType]}${d.companyOnly ? ', chỉ công ty hiện tại' : ''})`}
                  checked={ids.includes(d.id)} onChange={v => setIds(x => (v ? [...x, d.id] : x.filter(y => y !== d.id)))} /></li>
              ))}
            </ul>
          </div>
        )}
    </Modal>
  );
}

/** An empty import template (columns only – no holiday is pre-filled). */
function downloadTemplate() {
  const blob = new Blob(['\uFEFF' + importColumns.join(',') + '\r\n'], { type: 'text/csv;charset=utf-8' });
  const a = document.createElement('a');
  a.href = URL.createObjectURL(blob); a.download = 'mau-lich-lam-viec.csv';
  document.body.appendChild(a); a.click(); a.remove(); URL.revokeObjectURL(a.href);
}

/**
 * Tenant working calendar (V092) in the Work Management settings tab: days off (whole or partial), compensatory working days, the standard week.
 * Used by workload, timesheet capacity, the calendar view and recurring tasks. Requires prj.task.config (the server checks every change).
 */
export function WorkCalendarSettings() {
  const qc = useQueryClient();
  const [year, setYear] = useState(vnYear);
  const q = useQuery({ queryKey: ['work', 'calendar-days', year], queryFn: () => workTimeApi.calendarYear(year) });
  const [editing, setEditing] = useState<WorkCalendarDay | null | 'new'>(null);
  const [removing, setRemoving] = useState<WorkCalendarDay | null>(null);
  const [importing, setImporting] = useState(false); const [copying, setCopying] = useState(false); const [capacity, setCapacity] = useState<CapacitySettings | null>(null);
  const refresh = () => qc.invalidateQueries({ queryKey: ['work'] });
  const d = q.data;
  const can = d?.canManage ?? false;
  return (
    <Card id="lich-lam-viec" className="mt-4 scroll-mt-20">
      <CardHeader title={<span className="flex items-center gap-2"><CalendarDays className="h-5 w-5" aria-hidden />Lịch làm việc – ngày nghỉ và ngày làm bù</span>}
        subtitle="Dùng cho năng lực trong Tải công việc, Bảng giờ công, hiển thị trên Lịch/Gantt và công việc lặp lại."
        actions={can && <div className="flex flex-wrap gap-2">
          <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setEditing('new')}>Thêm ngày</Button>
          <Button size="sm" variant="secondary" icon={<Upload className="h-4 w-4" />} onClick={() => setImporting(true)}>Nhập từ tệp</Button>
          <Button size="sm" variant="secondary" icon={<Download className="h-4 w-4" />} onClick={downloadTemplate}>Tải tệp mẫu</Button>
          <Button size="sm" variant="secondary" icon={<Copy className="h-4 w-4" />} onClick={() => setCopying(true)}>Sao chép từ năm trước</Button>
        </div>} />
      <CardBody className="space-y-3">
        <div className="flex flex-wrap items-center gap-2">
          <Button size="sm" variant="secondary" icon={<ChevronLeft className="h-4 w-4" />} onClick={() => setYear(y => y - 1)}>Năm trước</Button>
          <h3 className="text-base font-semibold" aria-live="polite">Năm {year}</h3>
          <Button size="sm" variant="secondary" onClick={() => setYear(y => y + 1)}>Năm sau<ChevronRight className="h-4 w-4" aria-hidden /></Button>
        </div>
        <Alert tone="info">Conbase không tự điền ngày lễ. Ngày lễ theo âm lịch thay đổi mỗi năm – nhập theo thông báo chính thức của năm. Ngày “chỉ công ty hiện tại” thay cho ngày chung cùng ngày ở công ty này.
          Chưa trừ ngày nghỉ phép cá nhân (HrOnline chưa có dữ liệu nghỉ phép).</Alert>
        {q.isLoading ? <PageLoader /> : q.error || !d ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : (
          <>
            <p className="text-sm">Tuần làm việc chuẩn: <span className="font-medium">{hoursText(d.capacity.hoursPerDay)} giờ/ngày</span>, {d.capacity.workingDays.map(weekdayShortName).join(', ')}
              {d.capacity.configured ? '' : ' (mặc định, chưa cấu hình)'}.
              {can && <Button size="sm" variant="ghost" icon={<Settings2 className="h-4 w-4" />} onClick={() => setCapacity(d.capacity)}>Sửa giờ chuẩn</Button>}</p>
            {d.days.length === 0 ? <EmptyState title={`Năm ${year} chưa có ngày nghỉ / làm bù`} description={can ? 'Thêm từng ngày, nhập từ tệp hoặc sao chép ngày cố định từ năm trước.' : undefined} /> : (
              <ul className="divide-y divide-line rounded-card border border-line" aria-label={`Ngày nghỉ và làm bù năm ${year}`}>
                {d.days.map(x => (
                  <li key={x.id} className="flex flex-wrap items-start justify-between gap-2 p-3">
                    <div className="min-w-0">
                      <p className="font-medium">{weekdayName(isoDay(x.calendarDate))}, {fmtDate(x.calendarDate)} – <span className="break-words">{x.dayName}</span></p>
                      <p className="mt-0.5 flex flex-wrap items-center gap-1 text-xs text-ink-muted">
                        <Badge tone={x.dayType === 'HOLIDAY' ? 'danger' : 'success'}>{dayTypeLabel[x.dayType]}</Badge>
                        {x.workingHours != null ? <span>{hoursText(x.workingHours)} giờ làm</span> : <span>{x.dayType === 'HOLIDAY' ? 'Nghỉ cả ngày' : 'Giờ chuẩn'}</span>}
                        <span>· {x.companyOnly ? `Chỉ ${x.companyName ?? 'công ty hiện tại'}` : 'Toàn doanh nghiệp'}</span>
                        {x.updatedByName && <span>· {x.updatedByName}, {fmtDateTime(x.updatedAt)}</span>}
                      </p>
                      {x.note && <p className="mt-0.5 text-xs">{x.note}</p>}
                    </div>
                    {can && <div className="flex gap-1">
                      <Button size="sm" variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setEditing(x)} aria-label={`Sửa ${x.dayName} ${fmtDate(x.calendarDate)}`}>Sửa</Button>
                      <Button size="sm" variant="ghost" icon={<Trash2 className="h-4 w-4" />} onClick={() => setRemoving(x)} aria-label={`Xóa ${x.dayName} ${fmtDate(x.calendarDate)}`}>Xóa</Button>
                    </div>}
                  </li>
                ))}
              </ul>
            )}
          </>
        )}
      </CardBody>
      <DayDialog open={editing != null} day={editing === 'new' ? null : editing} year={year} onClose={() => setEditing(null)} onSaved={refresh} />
      <ImportDialog open={importing} onClose={() => setImporting(false)} onDone={refresh} />
      <CopyDialog open={copying} year={year} onClose={() => setCopying(false)} onDone={refresh} />
      {capacity && <CapacityDialog open current={capacity} onClose={() => setCapacity(null)} />}
      {removing && <ConfirmDialog open title="Xóa ngày khỏi lịch làm việc" message={`${fmtDate(removing.calendarDate)} – ${removing.dayName}: năng lực các ngày này sẽ tính lại theo tuần làm việc chuẩn.`}
        confirmLabel="Xóa" tone="danger" onClose={() => setRemoving(null)}
        onConfirm={async () => { await workTimeApi.deleteCalendarDay(removing.id, removing.rowVersion); toast.success('Đã xóa.'); await refresh(); }} />}
    </Card>
  );
}
