import { useEffect, useLayoutEffect, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { CalendarClock, Download, History, Pencil, Play, Plus, Trash2, UserRound, X } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, Checkbox, EmptyState, Field, IconButton, Input, Modal, Select, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { useDebounce } from '../../hooks/useDebounce';
import { useCan } from '../../hooks/usePermission';
import { HttpError } from '../../services/http';
import { studioApi } from '../../services/studioApi';
import { useCrumb } from '../../stores/breadcrumbStore';
import { P } from '../../types/permissions';
import type { ExportJobDto, ScheduleDto, ScheduleInput, ScheduleRecipient } from '../../types/studio';
import { fmtDateTime, fmtFileSize } from '../../utils/format';
import { DAYS_OF_WEEK, FORMATS, STATUS, asPage, emptySchedule, formatLabel, frequencyText, isFinished, scheduleErrors, toInput } from '../../modules/studio/distribution';

// ------------------------------------------------------------------ my exported files
export function StudioExportsPage() {
  useCrumb('/studio/exports', 'Tệp xuất của tôi');
  const [search] = useSearchParams();
  const highlight = Number(search.get('job')) || null;
  const q = useQuery({
    queryKey: ['studio-exports'], queryFn: studioApi.exports,
    refetchInterval: x => (x.state.data?.some(j => !isFinished(j.status)) ? 3000 : false),
  });
  const download = async (j: ExportJobDto) => {
    try { await studioApi.downloadExport(j); }
    catch (e) { toast.error(e instanceof HttpError ? e.message : 'Không tải được tệp.'); }
  };
  const cols: Column<ExportJobDto>[] = [
    { key: 'report', header: 'Báo cáo', cell: j => <span className={j.id === highlight ? 'font-semibold' : undefined}>{j.reportName ?? `#${j.reportId}`}{j.reportVersion ? <span className="ml-1 text-xs text-ink-muted">v{j.reportVersion}</span> : null}</span> },
    { key: 'format', header: 'Định dạng', cell: j => formatLabel(j.format) },
    { key: 'source', header: 'Nguồn', cell: j => j.scheduleName ? <span className="inline-flex items-center gap-1"><CalendarClock className="h-4 w-4 text-ink-muted" aria-hidden />{j.scheduleName}</span> : 'Tự xuất', hideBelow: 'md' },
    { key: 'status', header: 'Trạng thái', cell: j => <Badge tone={STATUS[j.status].tone} dot>{STATUS[j.status].label}</Badge> },
    { key: 'at', header: 'Lập lúc', cell: j => fmtDateTime(j.finishedAt ?? j.createdAt), hideBelow: 'lg' },
    { key: 'note', header: 'Ghi chú', cell: j => <span className="text-xs text-ink-muted">{j.message ?? (j.status === 'DONE' ? `${fmtFileSize(j.fileSize)} · hết hạn ${fmtDateTime(j.expiresAt)}` : '')}</span>, hideBelow: 'lg' },
    { key: 'dl', header: '', align: 'right', cell: j => j.canDownload
      ? <Button size="sm" variant="secondary" icon={<Download className="h-4 w-4" />} onClick={() => download(j)}>Tải</Button> : null },
  ];
  return (
    <>
      <PageHeader title="Tệp xuất của tôi" subtitle="Tệp báo cáo được lập theo quyền xem dữ liệu của chính bạn – tự xuất hoặc gửi theo lịch. Chỉ bạn tải được." />
      <DataTable caption="Tệp xuất của tôi" columns={cols} data={asPage(q.data)} loading={q.isLoading} error={q.error} onRetry={() => q.refetch()} rowKey={j => j.id}
        empty={<EmptyState title="Chưa có tệp nào" description="Mở một báo cáo Studio và bấm “Xuất tệp”, hoặc nhận tệp từ lịch gửi báo cáo." />}
        mobileCard={j => (
          <div className={`space-y-1 ${j.id === highlight ? 'rounded-lg ring-2 ring-primary' : ''}`}>
            <div className="flex items-center justify-between gap-2"><span className="font-medium">{j.reportName}</span><Badge tone={STATUS[j.status].tone} dot>{STATUS[j.status].label}</Badge></div>
            <p className="text-xs text-ink-muted">{formatLabel(j.format)} · {j.scheduleName ?? 'Tự xuất'} · {fmtDateTime(j.finishedAt ?? j.createdAt)}</p>
            {j.message && <p className="text-xs text-ink-muted">{j.message}</p>}
            {j.canDownload && <Button size="sm" variant="secondary" icon={<Download className="h-4 w-4" />} onClick={() => download(j)}>Tải {j.fileName}</Button>}
          </div>
        )} />
    </>
  );
}

// ------------------------------------------------------------------ schedules
export function StudioSchedulesPage() {
  useCrumb('/studio/schedules', 'Lịch gửi báo cáo');
  const qc = useQueryClient();
  const [search, setSearch] = useSearchParams();
  const q = useQuery({ queryKey: ['studio-schedules'], queryFn: studioApi.schedules });
  const [editing, setEditing] = useState<ScheduleDto | 'new' | null>(null);
  const [history, setHistory] = useState<ScheduleDto | null>(null);
  const [deleting, setDeleting] = useState<ScheduleDto | null>(null);
  const presetReport = Number(search.get('report')) || 0;
  useEffect(() => { if (presetReport) setEditing('new'); }, [presetReport]);
  const refresh = () => qc.invalidateQueries({ queryKey: ['studio-schedules'] });
  const runNow = async (s: ScheduleDto) => {
    try { await studioApi.runSchedule(s.id); toast.success(`Đã đưa “${s.scheduleName}” vào hàng đợi gửi.`); setHistory(s); }
    catch (e) { toast.error(e instanceof HttpError ? e.message : 'Không chạy được lịch.'); }
  };
  const cols: Column<ScheduleDto>[] = [
    { key: 'name', header: 'Lịch gửi', cell: s => <span><span className="font-medium">{s.scheduleName}</span><span className="block text-xs text-ink-muted">{s.reportName}</span></span> },
    { key: 'when', header: 'Thời gian (giờ VN)', cell: s => frequencyText(s) },
    { key: 'format', header: 'Định dạng', cell: s => formatLabel(s.format), hideBelow: 'lg' },
    { key: 'to', header: 'Người nhận', cell: s => `${s.recipients.length} người${s.deliverEmail ? ' · e-mail' : ''}`, hideBelow: 'md' },
    { key: 'next', header: 'Lần tới', cell: s => s.isActive ? fmtDateTime(s.nextRunAt) : <Badge>Tạm dừng</Badge>, hideBelow: 'md' },
    { key: 'last', header: 'Lần gần nhất', cell: s => s.lastStatus ? <Badge tone={STATUS[s.lastStatus].tone}>{STATUS[s.lastStatus].label}</Badge> : '—', hideBelow: 'lg' },
    { key: 'act', header: '', align: 'right', cell: s => <ScheduleActions s={s} onEdit={() => setEditing(s)} onHistory={() => setHistory(s)} onRun={() => runNow(s)} onDelete={() => setDeleting(s)} /> },
  ];
  return (
    <>
      <PageHeader title="Lịch gửi báo cáo" subtitle="Gửi báo cáo Studio định kỳ cho người dùng nội bộ. Mỗi người nhận một tệp lập theo quyền của chính họ tại lúc gửi – không ai nhận số liệu vượt quyền."
        actions={<Button icon={<Plus className="h-4 w-4" />} onClick={() => setEditing('new')}>Lịch mới</Button>} />
      <DataTable caption="Lịch gửi báo cáo" columns={cols} data={asPage(q.data)} loading={q.isLoading} error={q.error} onRetry={() => q.refetch()} rowKey={s => s.id}
        empty={<EmptyState title="Chưa có lịch gửi" description="Tạo lịch để gửi báo cáo hằng ngày, hằng tuần hoặc hằng tháng." action={<Button onClick={() => setEditing('new')}>Tạo lịch</Button>} />}
        mobileCard={s => (
          <div className="space-y-1">
            <div className="flex items-center justify-between gap-2"><span className="font-medium">{s.scheduleName}</span>{!s.isActive && <Badge>Tạm dừng</Badge>}</div>
            <p className="text-xs text-ink-muted">{s.reportName} · {frequencyText(s)} · {formatLabel(s.format)} · {s.recipients.length} người nhận</p>
            <ScheduleActions s={s} onEdit={() => setEditing(s)} onHistory={() => setHistory(s)} onRun={() => runNow(s)} onDelete={() => setDeleting(s)} />
          </div>
        )} />
      <ScheduleDialog open={editing !== null} schedule={editing === 'new' ? null : editing} presetReportId={presetReport}
        onClose={() => { setEditing(null); if (presetReport) setSearch({}, { replace: true }); }}
        onSaved={() => { refresh(); setEditing(null); if (presetReport) setSearch({}, { replace: true }); }} />
      <RunsDialog schedule={history} onClose={() => { setHistory(null); refresh(); }} />
      <ConfirmDialog open={deleting !== null} title="Xóa lịch gửi" message={`Xóa lịch “${deleting?.scheduleName}”? Các tệp đã gửi vẫn còn cho người nhận đến khi hết hạn.`} confirmLabel="Xóa" tone="danger"
        onClose={() => setDeleting(null)} onConfirm={async () => { await studioApi.deleteSchedule(deleting!.id); toast.success('Đã xóa lịch gửi.'); setDeleting(null); refresh(); }} />
    </>
  );
}

function ScheduleActions({ s, onEdit, onHistory, onRun, onDelete }: { s: ScheduleDto; onEdit: () => void; onHistory: () => void; onRun: () => void; onDelete: () => void }) {
  return (
    <span className="inline-flex gap-1">
      <IconButton label={`Gửi ngay “${s.scheduleName}”`} onClick={onRun}><Play className="h-4 w-4" /></IconButton>
      <IconButton label={`Lịch sử gửi “${s.scheduleName}”`} onClick={onHistory}><History className="h-4 w-4" /></IconButton>
      <IconButton label={`Sửa “${s.scheduleName}”`} onClick={onEdit}><Pencil className="h-4 w-4" /></IconButton>
      <IconButton label={`Xóa “${s.scheduleName}”`} onClick={onDelete}><Trash2 className="h-4 w-4" /></IconButton>
    </span>
  );
}

function ScheduleDialog({ open, schedule, presetReportId, onClose, onSaved }: {
  open: boolean; schedule: ScheduleDto | null; presetReportId: number; onClose: () => void; onSaved: () => void;
}) {
  const canTemplates = useCan(P.rpt.manage);
  const [v, setV] = useState<ScheduleInput>(emptySchedule());
  const [people, setPeople] = useState<ScheduleRecipient[]>([]);
  const [term, setTerm] = useState('');
  const [err, setErr] = useState<string>();
  const [touched, setTouched] = useState(false);
  const [busy, setBusy] = useState(false);
  const debounced = useDebounce(term);
  useLayoutEffect(() => {
    if (!open) return;
    setErr(undefined); setTouched(false); setTerm('');
    setV(schedule ? toInput(schedule) : emptySchedule(presetReportId));
    setPeople(schedule?.recipients ?? []);
  }, [open, schedule, presetReportId]);
  const reports = useQuery({ queryKey: ['studio-reports-all'], queryFn: () => studioApi.reports({ pageSize: 200 }), enabled: open });
  const templates = useQuery({ queryKey: ['studio-templates'], queryFn: studioApi.templates, enabled: open && canTemplates });
  const candidates = useQuery({ queryKey: ['studio-recipients', debounced], queryFn: () => studioApi.recipients(debounced || undefined), enabled: open });
  const errors = scheduleErrors(v);
  const set = (p: Partial<ScheduleInput>) => setV(x => ({ ...x, ...p }));
  const add = (c: ScheduleRecipient) => {
    if (people.some(p => p.userId === c.userId)) return;
    setPeople([...people, c]); set({ recipientUserIds: [...v.recipientUserIds, c.userId] });
  };
  const remove = (id: number) => { setPeople(people.filter(p => p.userId !== id)); set({ recipientUserIds: v.recipientUserIds.filter(x => x !== id) }); };
  const save = async () => {
    setTouched(true);
    if (Object.keys(errors).length > 0) return;
    setBusy(true); setErr(undefined);
    try {
      const body = { ...v, dayOfWeek: v.frequency === 'WEEKLY' ? v.dayOfWeek : null, dayOfMonth: v.frequency === 'MONTHLY' ? v.dayOfMonth : null, templateId: v.format === 'XLSX_TEMPLATE' ? v.templateId : null };
      if (schedule) await studioApi.updateSchedule(schedule.id, body); else await studioApi.createSchedule(body);
      toast.success(schedule ? 'Đã lưu lịch gửi.' : 'Đã tạo lịch gửi.');
      onSaved();
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); }
    finally { setBusy(false); }
  };
  const fe = (k: keyof ScheduleInput) => (touched ? errors[k] : undefined);
  return (
    <Modal open={open} onClose={onClose} size="lg" title={schedule ? 'Sửa lịch gửi báo cáo' : 'Lịch gửi báo cáo mới'}
      description="Người nhận phải là người dùng nội bộ của công ty và đã được chia sẻ báo cáo. Quyền xem dữ liệu được kiểm tra lại mỗi lần gửi."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>{schedule ? 'Lưu' : 'Tạo lịch'}</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-4 md:grid-cols-2">
        <Field label="Tên lịch gửi" required error={fe('scheduleName')}><Input value={v.scheduleName} maxLength={200} onChange={e => set({ scheduleName: e.target.value })} /></Field>
        <Field label="Báo cáo" required error={fe('reportId')}>
          <Select value={v.reportId || ''} onChange={e => set({ reportId: Number(e.target.value) || 0, parameters: null })}>
            <option value="">— Chọn báo cáo —</option>
            {(reports.data?.items ?? []).map(r => <option key={r.id} value={r.id}>{r.reportName}</option>)}
          </Select>
        </Field>
        <Field label="Tần suất" required>
          <Select value={v.frequency} onChange={e => set({ frequency: e.target.value as ScheduleInput['frequency'], dayOfWeek: v.dayOfWeek ?? 1, dayOfMonth: v.dayOfMonth ?? 1 })}>
            <option value="DAILY">Hằng ngày</option><option value="WEEKLY">Hằng tuần</option><option value="MONTHLY">Hằng tháng</option>
          </Select>
        </Field>
        <div className="grid grid-cols-2 gap-3">
          <Field label="Giờ gửi (giờ VN)" required error={fe('timeOfDay')}><Input type="time" value={v.timeOfDay} onChange={e => set({ timeOfDay: e.target.value })} /></Field>
          {v.frequency === 'WEEKLY' && (
            <Field label="Thứ" required error={fe('dayOfWeek')}>
              <Select value={v.dayOfWeek ?? 1} onChange={e => set({ dayOfWeek: Number(e.target.value) })}>{DAYS_OF_WEEK.map((d, i) => <option key={d} value={i + 1}>{d}</option>)}</Select>
            </Field>
          )}
          {v.frequency === 'MONTHLY' && (
            <Field label="Ngày" required error={fe('dayOfMonth')} hint="1–28 (tháng nào cũng có)">
              <Select value={v.dayOfMonth ?? 1} onChange={e => set({ dayOfMonth: Number(e.target.value) })}>{Array.from({ length: 28 }, (_, i) => <option key={i} value={i + 1}>{i + 1}</option>)}</Select>
            </Field>
          )}
        </div>
        <Field label="Định dạng" required>
          <Select value={v.format} onChange={e => set({ format: e.target.value as ScheduleInput['format'] })}>
            {FORMATS.filter(f => f.value !== 'XLSX_TEMPLATE' || canTemplates).map(f => <option key={f.value} value={f.value}>{f.label}</option>)}
          </Select>
        </Field>
        {v.format === 'XLSX_TEMPLATE' && (
          <Field label="Mẫu Excel" required error={fe('templateId')}>
            <Select value={v.templateId ?? ''} onChange={e => set({ templateId: e.target.value ? Number(e.target.value) : null })}>
              <option value="">— Chọn mẫu —</option>
              {(templates.data ?? []).filter(t => t.sourceKind === 'EXCEL' && t.status === 'ANALYZED').map(t => <option key={t.id} value={t.id}>{t.fileName}</option>)}
            </Select>
          </Field>
        )}
      </div>
      <div className="mt-4 grid gap-4 md:grid-cols-2">
        <div>
          <Field label="Tìm người nhận" error={fe('recipientUserIds')}><Input value={term} onChange={e => setTerm(e.target.value)} placeholder="Tên, tài khoản, e-mail…" /></Field>
          <ul className="mt-2 max-h-48 divide-y divide-line overflow-y-auto rounded-lg ring-1 ring-line" aria-label="Người dùng có thể nhận">
            {(candidates.data ?? []).map(c => {
              const added = people.some(p => p.userId === c.userId);
              return (
                <li key={c.userId}>
                  <button type="button" disabled={added} onClick={() => add({ userId: c.userId, fullName: c.fullName, email: c.email })}
                    className="flex w-full items-center gap-2 px-3 py-2 text-left text-sm hover:bg-slate-50 disabled:opacity-50">
                    <UserRound className="h-4 w-4 text-ink-muted" aria-hidden />
                    <span className="min-w-0 flex-1 truncate">{c.fullName}<span className="ml-1 text-ink-muted">· {c.email ?? c.userName}</span></span>
                    <span className="text-xs text-primary">{added ? 'Đã thêm' : 'Thêm'}</span>
                  </button>
                </li>
              );
            })}
          </ul>
        </div>
        <div>
          <p className="mb-2 text-sm font-medium text-ink">Người nhận ({people.length})</p>
          {people.length === 0 ? <p className="text-sm text-ink-muted">Chưa chọn ai.</p> : (
            <ul className="divide-y divide-line rounded-lg ring-1 ring-line" aria-label="Người nhận đã chọn">
              {people.map(p => (
                <li key={p.userId} className="flex items-center gap-2 px-3 py-1 text-sm">
                  <span className="min-w-0 flex-1 truncate">{p.fullName}{!p.email && v.deliverEmail && <span className="ml-1 text-xs text-danger">(chưa có e-mail)</span>}</span>
                  <IconButton label={`Bỏ ${p.fullName}`} onClick={() => remove(p.userId)}><X className="h-4 w-4" /></IconButton>
                </li>
              ))}
            </ul>
          )}
          <div className="mt-3 space-y-2">
            <Checkbox label="Gửi kèm e-mail thông báo (chỉ có liên kết, không chứa số liệu)" checked={v.deliverEmail} onChange={x => set({ deliverEmail: x })} />
            <Checkbox label="Đang hoạt động" checked={v.isActive} onChange={x => set({ isActive: x })} />
          </div>
        </div>
      </div>
      {v.parameters && Object.keys(v.parameters).length > 0 && (
        <p className="mt-3 text-xs text-ink-muted">Tham số đã lưu: {Object.entries(v.parameters).map(([k, p]) => `${k} = ${p.values?.join(', ') ?? p.value ?? ''}${p.value2 ? ` – ${p.value2}` : ''}`).join(' · ')}. Tham số khác dùng giá trị mặc định của báo cáo.</p>
      )}
    </Modal>
  );
}

function RunsDialog({ schedule, onClose }: { schedule: ScheduleDto | null; onClose: () => void }) {
  const runs = useQuery({
    queryKey: ['studio-schedule-runs', schedule?.id], queryFn: () => studioApi.scheduleRuns(schedule!.id), enabled: schedule !== null,
    refetchInterval: q => (q.state.data?.some(r => r.status === 'RUNNING') ? 3000 : false),
  });
  return (
    <Modal open={schedule !== null} onClose={onClose} size="lg" title={`Lịch sử gửi – ${schedule?.scheduleName ?? ''}`}
      description="Mỗi lượt gửi: ai nhận được tệp, ai không (không đủ quyền / lỗi) và vì sao."
      footer={<Button variant="secondary" onClick={onClose}>Đóng</Button>}>
      {runs.isLoading && <p className="text-sm text-ink-muted">Đang tải…</p>}
      {runs.data?.length === 0 && <p className="text-sm text-ink-muted">Chưa có lượt gửi nào.</p>}
      <ul className="space-y-3" aria-label="Các lượt gửi">
        {(runs.data ?? []).map(r => (
          <li key={r.id}>
            <Card>
              <CardHeader title={`${fmtDateTime(r.startedAt)} · ${r.triggerKind === 'MANUAL' ? 'Gửi ngay' : 'Theo lịch'}`}
                actions={<Badge tone={STATUS[r.status].tone} dot>{STATUS[r.status].label}</Badge>} />
              <CardBody>
                <p className="mb-2 text-xs text-ink-muted">Đã nhận: {r.delivered} · Không đủ quyền: {r.denied} · Lỗi: {r.failed}</p>
                <ul className="divide-y divide-line text-sm">
                  {r.jobs.map(j => (
                    <li key={j.jobId} className="flex flex-wrap items-center gap-2 py-1">
                      <span className="min-w-0 flex-1">{j.fullName}</span>
                      <Badge tone={STATUS[j.status].tone}>{STATUS[j.status].label}</Badge>
                      {j.message && <span className="w-full text-xs text-ink-muted">{j.message}</span>}
                    </li>
                  ))}
                </ul>
              </CardBody>
            </Card>
          </li>
        ))}
      </ul>
      <p className="mt-3 text-xs text-ink-muted">Tệp của từng người chỉ người đó tải được (trong <Link className="underline" to="/studio/exports">Tệp xuất của tôi</Link>).</p>
    </Modal>
  );
}
