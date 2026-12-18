import { useEffect, useMemo, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Edit3, Pause, Play, Plus, Repeat, Square, Zap } from 'lucide-react';
import { Alert, Badge, Button, Card, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, toast } from '../../design-system';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { ProjectPicker, UserPicker } from '../../components/EntityPicker';
import { HttpError } from '../../services/http';
import { workTemplatesApi } from '../../services/workTemplatesApi';
import type { HolidayPolicy, RecurrenceFrequency, TaskRecurrenceDto, TaskRecurrenceInput } from '../../types/workTemplates';
import { fmtDate, fmtDateTime, fmtNumber } from '../../utils/format';
import { describe, frequencyLabel, holidayPolicyLabel, statusLabel, upcoming, vnToday, weekDays } from './recurrence';

const errText = (e: unknown) => (e instanceof HttpError ? e.message : String(e));
type Pick = { id: number | null; label: string | null };

interface Form {
  project: Pick; templateId: string; ruleName: string; assignee: Pick; frequency: RecurrenceFrequency; intervalCount: string; weekDays: number;
  monthDay: string; startDate: string; endDate: string; maxOccurrences: string; leadDays: string; holidayPolicy: HolidayPolicy;
}
const emptyForm = (projectId: number | null, projectLabel: string | null): Form => ({
  project: { id: projectId, label: projectLabel }, templateId: '', ruleName: '', assignee: { id: null, label: null }, frequency: 'WEEKLY', intervalCount: '1',
  weekDays: 1, monthDay: '1', startDate: vnToday(), endDate: '', maxOccurrences: '', leadDays: '7', holidayPolicy: 'KEEP',
});
const formOf = (r: TaskRecurrenceDto): Form => ({
  project: { id: r.projectId, label: `${r.projectCode} – ${r.projectName}` }, templateId: String(r.templateId), ruleName: r.ruleName,
  assignee: { id: r.assigneeUserId, label: r.assigneeName }, frequency: r.frequency, intervalCount: String(r.intervalCount), weekDays: r.weekDays ?? 1,
  monthDay: String(r.monthDay ?? 1), startDate: r.startDate, endDate: r.endDate ?? '', maxOccurrences: r.maxOccurrences != null ? String(r.maxOccurrences) : '',
  leadDays: String(r.leadDays), holidayPolicy: r.holidayPolicy ?? 'KEEP',
});
const int = (s: string) => (s.trim() === '' ? null : Number(s));

/** Problems of the rule form (the server validates again). */
export function ruleProblems(f: Form, isNew: boolean, today = vnToday()): Record<string, string> {
  const e: Record<string, string> = {};
  if (!f.project.id) e.project = 'Chọn dự án.';
  if (!f.templateId) e.templateId = 'Chọn mẫu công việc.';
  if (!f.ruleName.trim()) e.ruleName = 'Nhập tên lịch lặp.';
  const n = int(f.intervalCount);
  if (n == null || !Number.isInteger(n) || n < 1 || n > 365) e.intervalCount = 'Từ 1 đến 365.';
  if (f.frequency === 'WEEKLY' && !f.weekDays) e.weekDays = 'Chọn ít nhất một thứ trong tuần.';
  const md = int(f.monthDay);
  if (f.frequency === 'MONTHLY' && (md == null || !Number.isInteger(md) || md < 1 || md > 31)) e.monthDay = 'Từ 1 đến 31.';
  if (!f.startDate) e.startDate = 'Chọn ngày bắt đầu.';
  else if (isNew && f.startDate < today) e.startDate = 'Ngày bắt đầu không được ở quá khứ.';
  if (f.endDate && f.startDate && f.endDate < f.startDate) e.endDate = 'Ngày kết thúc phải sau ngày bắt đầu.';
  const max = int(f.maxOccurrences);
  if (max != null && (!Number.isInteger(max) || max < 1 || max > 1000)) e.maxOccurrences = 'Từ 1 đến 1000.';
  const lead = int(f.leadDays);
  if (lead == null || !Number.isInteger(lead) || lead < 0 || lead > 60) e.leadDays = 'Từ 0 đến 60.';
  return e;
}

function RuleDialog({ open, onClose, rule, projectId, projectLabel, onSaved }: {
  open: boolean; onClose: () => void; rule: TaskRecurrenceDto | null; projectId: number | null; projectLabel: string | null; onSaved: (id: number) => void;
}) {
  const templates = useQuery({ queryKey: ['work', 'templates', false, ''], queryFn: () => workTemplatesApi.list(false), enabled: open });
  const [f, setF] = useState<Form>(() => emptyForm(projectId, projectLabel));
  const [errors, setErrors] = useState<Record<string, string>>({}); const [err, setErr] = useState<string>(); const [busy, setBusy] = useState(false);
  useEffect(() => { if (open) { setF(rule ? formOf(rule) : emptyForm(projectId, projectLabel)); setErrors({}); setErr(undefined); } }, [open, rule, projectId, projectLabel]);
  const set = <K extends keyof Form>(k: K, v: Form[K]) => setF(x => ({ ...x, [k]: v }));
  const shape = {
    frequency: f.frequency, intervalCount: int(f.intervalCount) ?? 1, weekDays: f.frequency === 'WEEKLY' ? f.weekDays : null,
    monthDay: f.frequency === 'MONTHLY' ? int(f.monthDay) : null, startDate: f.startDate, endDate: f.endDate || null,
  };
  const ok = Object.keys(ruleProblems(f, !rule)).length === 0;
  const preview = ok ? upcoming(shape, f.startDate > vnToday() ? f.startDate : vnToday(), 5) : [];
  const save = async () => {
    const e = ruleProblems(f, !rule);
    setErrors(e);
    if (Object.keys(e).length) return;
    const input: TaskRecurrenceInput = {
      projectId: f.project.id!, templateId: Number(f.templateId), ruleName: f.ruleName.trim(), assigneeUserId: f.assignee.id, ...shape,
      intervalCount: int(f.intervalCount)!, maxOccurrences: int(f.maxOccurrences), leadDays: int(f.leadDays)!, rowVersion: rule?.rowVersion ?? null,
      holidayPolicy: f.holidayPolicy,
    };
    setBusy(true); setErr(undefined);
    try {
      const d = rule ? await workTemplatesApi.updateRule(rule.id, input) : await workTemplatesApi.createRule(input);
      toast.success(rule ? 'Đã lưu lịch lặp.' : 'Đã tạo lịch lặp. Công việc được tạo tự động khi đến hạn.');
      onSaved(d.rule.id); onClose();
    } catch (x) { setErr(errText(x)); } finally { setBusy(false); }
  };
  const tplOptions = (templates.data ?? []).filter(t => t.isActive || String(t.id) === f.templateId);
  return (
    <Modal open={open} onClose={onClose} size="lg" title={rule ? `Sửa lịch lặp “${rule.ruleName}”` : 'Thêm lịch lặp'}
      description="Mỗi lần lặp tạo các công việc của mẫu trong dự án, ngày tính từ ngày của lần lặp."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu lịch lặp</Button></>}>
      <div className="space-y-3">
        {err && <Alert tone="danger">{err}</Alert>}
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Tên lịch lặp" required error={errors.ruleName} className="sm:col-span-2"><Input value={f.ruleName} maxLength={200} onChange={e => set('ruleName', e.target.value)} /></Field>
          <Field label="Dự án" required error={errors.project}>
            {rule ? <Input value={f.project.label ?? ''} readOnly /> : <ProjectPicker openOnly value={f.project.id} valueLabel={f.project.label} onChange={(id, label) => set('project', { id, label })} />}
          </Field>
          <Field label="Mẫu công việc" required error={errors.templateId}>
            <Select value={f.templateId} onChange={e => set('templateId', e.target.value)}>
              <option value="">— Chọn mẫu —</option>
              {tplOptions.map(t => <option key={t.id} value={t.id}>{t.templateName}{t.isActive ? '' : ' (ngừng sử dụng)'}</option>)}
            </Select>
          </Field>
          <Field label="Người thực hiện" hint="Để trống: công việc chưa giao."><UserPicker value={f.assignee.id} valueLabel={f.assignee.label} onChange={(id, label) => set('assignee', { id, label })} /></Field>
          <Field label="Kiểu lặp">
            <Select value={f.frequency} onChange={e => set('frequency', e.target.value as RecurrenceFrequency)}>
              {(Object.keys(frequencyLabel) as RecurrenceFrequency[]).map(k => <option key={k} value={k}>{frequencyLabel[k]}</option>)}
            </Select>
          </Field>
          <Field label={f.frequency === 'DAILY' ? 'Cách nhau (ngày)' : f.frequency === 'WEEKLY' ? 'Cách nhau (tuần)' : 'Cách nhau (tháng)'} required error={errors.intervalCount}>
            <Input inputMode="numeric" value={f.intervalCount} onChange={e => set('intervalCount', e.target.value)} />
          </Field>
          {f.frequency === 'MONTHLY' && (
            <Field label="Ngày trong tháng" required error={errors.monthDay} hint="Tháng không có ngày này: lấy ngày cuối tháng.">
              <Input inputMode="numeric" value={f.monthDay} onChange={e => set('monthDay', e.target.value)} />
            </Field>
          )}
          {f.frequency === 'WEEKLY' && (
            <fieldset className="sm:col-span-2">
              <legend className="mb-1.5 text-sm font-medium">Các thứ trong tuần <span className="text-danger" aria-hidden>*</span></legend>
              <div className="flex flex-wrap gap-2">
                {weekDays.map(w => {
                  const on = (f.weekDays & w.bit) !== 0;
                  return (
                    <button key={w.bit} type="button" aria-pressed={on} aria-label={w.label} onClick={() => set('weekDays', f.weekDays ^ w.bit)}
                      className={`min-h-[40px] min-w-[44px] rounded-lg border px-2 text-sm font-medium ${on ? 'border-primary bg-primary text-white' : 'border-line bg-white text-ink'}`}>
                      {on && <span aria-hidden>✓ </span>}{w.short}
                    </button>
                  );
                })}
              </div>
              {errors.weekDays && <p role="alert" className="mt-1 text-xs font-medium text-danger">{errors.weekDays}</p>}
            </fieldset>
          )}
          <Field label="Ngày bắt đầu" required error={errors.startDate}><Input type="date" value={f.startDate} onChange={e => set('startDate', e.target.value)} /></Field>
          <Field label="Ngày kết thúc" error={errors.endDate} hint="Để trống: không giới hạn."><Input type="date" value={f.endDate} onChange={e => set('endDate', e.target.value)} /></Field>
          <Field label="Số lần tối đa" error={errors.maxOccurrences} hint="Để trống: không giới hạn."><Input inputMode="numeric" value={f.maxOccurrences} onChange={e => set('maxOccurrences', e.target.value)} /></Field>
          <Field label="Tạo trước (ngày)" required error={errors.leadDays} hint="Công việc được tạo sẵn trước ngày lặp bấy nhiêu ngày (0–60).">
            <Input inputMode="numeric" value={f.leadDays} onChange={e => set('leadDays', e.target.value)} />
          </Field>
          <Field label="Nếu rơi vào ngày nghỉ" className="sm:col-span-2"
            hint="Ngày nghỉ = ngày nghỉ lễ / nghỉ của doanh nghiệp và ngày không làm việc trong tuần theo Lịch làm việc. Ngày nghỉ một phần vẫn là ngày làm việc. Mỗi lần lặp vẫn chỉ được tạo một lần.">
            <Select value={f.holidayPolicy} onChange={e => set('holidayPolicy', e.target.value as HolidayPolicy)}>
              {(Object.keys(holidayPolicyLabel) as HolidayPolicy[]).map(k => <option key={k} value={k}>{holidayPolicyLabel[k]}</option>)}
            </Select>
          </Field>
        </div>
        <section aria-label="Xem trước các lần lặp" className="rounded-lg border border-line p-3 text-sm">
          <p className="font-medium">{ok ? describe({ ...shape, monthDay: shape.monthDay }) : 'Nhập đủ thông tin để xem trước.'}</p>
          {ok && (preview.length ? <p className="mt-1 text-ink-muted">5 lần tới (theo lịch, chưa xét ngày nghỉ): {preview.map(fmtDate).join(' · ')}</p> : <p className="mt-1 text-ink-muted">Không còn lần lặp nào trong khoảng thời gian đã chọn.</p>)}
          {ok && f.holidayPolicy !== 'KEEP' && <p className="mt-1 text-ink-muted">Sau khi lưu, phần Chi tiết cho thấy ngày nào được dời hoặc bỏ qua theo Lịch làm việc.</p>}
        </section>
      </div>
    </Modal>
  );
}

function RuleDetail({ id, onClose, onOpen }: { id: number | null; onClose: () => void; onOpen: (taskId: number) => void }) {
  const q = useQuery({ queryKey: ['work', 'recurrence', id], queryFn: () => workTemplatesApi.rule(id!), enabled: id != null });
  const d = q.data;
  return (
    <Modal open={id != null} onClose={onClose} size="lg" title={d ? d.rule.ruleName : 'Lịch lặp'} description={d ? `${describe(d.rule)} · ${d.rule.projectCode} – ${d.rule.projectName}` : undefined}
      footer={<Button variant="secondary" onClick={onClose}>Đóng</Button>}>
      {q.isLoading ? <PageLoader /> : q.error || !d ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : (
        <div className="space-y-4 text-sm">
          {d.rule.lastRunNote && <Alert tone="warning">{d.rule.lastRunNote}</Alert>}
          <dl className="grid grid-cols-2 gap-2 sm:grid-cols-3">
            <div><dt className="text-ink-muted">Trạng thái</dt><dd>{statusLabel[d.rule.status].label}</dd></div>
            <div><dt className="text-ink-muted">Mẫu</dt><dd>{d.rule.templateName}</dd></div>
            <div><dt className="text-ink-muted">Người thực hiện</dt><dd>{d.rule.assigneeName ?? 'Chưa giao'}</dd></div>
            <div><dt className="text-ink-muted">Đã tạo</dt><dd>{fmtNumber(d.rule.generatedCount)}{d.rule.maxOccurrences ? ` / ${fmtNumber(d.rule.maxOccurrences)}` : ''} lần</dd></div>
            <div><dt className="text-ink-muted">Kết thúc</dt><dd>{d.rule.endDate ? fmtDate(d.rule.endDate) : 'Không giới hạn'}</dd></div>
            <div><dt className="text-ink-muted">Lần chạy gần nhất</dt><dd>{fmtDateTime(d.rule.lastRunAt)}</dd></div>
            <div><dt className="text-ink-muted">Rơi vào ngày nghỉ</dt><dd>{holidayPolicyLabel[d.rule.holidayPolicy ?? 'KEEP']}</dd></div>
          </dl>
          <section>
            <h3 className="mb-1 font-semibold">Sắp tới</h3>
            {(d.plan ?? []).length === 0 ? <p className="text-ink-muted">Không còn lần lặp sắp tới.</p> : (
              <ul className="space-y-0.5">
                {d.plan.map(p => (
                  <li key={p.scheduled}>{fmtDate(p.scheduled)}
                    {p.skipped ? <span className="text-ink-muted"> – bỏ qua ({p.reason})</span>
                      : p.taskDate && p.taskDate !== p.scheduled ? <span> → dời sang <span className="font-medium">{fmtDate(p.taskDate)}</span> <span className="text-ink-muted">({p.reason})</span></span>
                        : p.reason ? <span className="text-ink-muted"> – giữ nguyên ({p.reason})</span> : null}
                  </li>
                ))}
              </ul>
            )}
          </section>
          <section>
            <h3 className="mb-1 font-semibold">Đã tạo ({d.occurrences.length})</h3>
            {d.occurrences.length === 0 ? <p className="text-ink-muted">Chưa có lần lặp nào được tạo.</p> : (
              <table className="w-full">
                <caption className="sr-only">Các lần lặp đã tạo công việc</caption>
                <thead><tr className="text-left text-ink-muted"><th className="py-1 font-medium">Ngày lặp</th><th className="py-1 font-medium">Tạo cho ngày</th><th className="py-1 font-medium">Số việc</th><th className="py-1 font-medium">Công việc</th></tr></thead>
                <tbody>
                  {d.occurrences.map(o => (
                    <tr key={o.occurrenceDate} className="border-t border-line">
                      <td className="py-1">{fmtDate(o.occurrenceDate)}</td>
                      <td className="py-1">{o.taskDate ? <>{fmtDate(o.taskDate)} <span className="text-ink-muted">(đã dời)</span></> : fmtDate(o.occurrenceDate)}</td>
                      <td className="py-1">{fmtNumber(o.taskCount)}</td>
                      <td className="py-1">{o.firstTaskId ? <button type="button" className="text-primary underline" onClick={() => onOpen(o.firstTaskId!)}>{o.firstTaskNo}</button> : '—'}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </section>
        </div>
      )}
    </Modal>
  );
}

/** Recurring tasks: rules that create a template's tasks in a project on a schedule (background job, idempotent per date). */
export function RecurrenceView({ canManage, onOpen }: { canManage: boolean; onOpen: (taskId: number) => void }) {
  const [project, setProject] = useState<Pick>({ id: null, label: null });
  const q = useQuery({ queryKey: ['work', 'recurrences', project.id], queryFn: () => workTemplatesApi.rules(project.id) });
  const qc = useQueryClient();
  const [editing, setEditing] = useState<TaskRecurrenceDto | null | 'new'>(null);
  const [detail, setDetail] = useState<number | null>(null);
  const [confirm, setConfirm] = useState<{ rule: TaskRecurrenceDto; action: 'pause' | 'resume' | 'end' } | null>(null);
  const refresh = () => void qc.invalidateQueries({ queryKey: ['work'] });
  const [running, setRunning] = useState<number | null>(null);
  const runNow = async (r: TaskRecurrenceDto) => {
    setRunning(r.id);
    try {
      const x = await workTemplatesApi.runNow(r.id);
      if (x.createdCount > 0) toast.success(`Đã tạo ${x.createdCount} công việc cho các lần lặp đến hạn.`);
      else toast.info(x.detail.rule.lastRunNote ?? 'Không có lần lặp nào đến hạn chưa tạo.');
      refresh();
    } catch (e) { toast.error(errText(e)); } finally { setRunning(null); }
  };
  const actionText = useMemo(() => ({
    pause: { title: 'Tạm dừng lịch lặp', label: 'Tạm dừng', message: 'Không tạo thêm công việc cho đến khi tiếp tục. Các lần lặp bị bỏ qua trong thời gian dừng không được tạo bù.' },
    resume: { title: 'Tiếp tục lịch lặp', label: 'Tiếp tục', message: 'Lịch lặp chạy lại từ hôm nay; không tạo bù các ngày đã qua.' },
    end: { title: 'Kết thúc lịch lặp', label: 'Kết thúc', message: 'Lịch lặp sẽ dừng vĩnh viễn. Công việc đã tạo vẫn giữ nguyên.' },
  }), []);
  return (
    <div className="space-y-3">
      <div className="flex flex-col gap-2 sm:flex-row sm:items-end sm:justify-between">
        <Field label="Lọc theo dự án" className="sm:w-96"><ProjectPicker value={project.id} valueLabel={project.label} onChange={(id, label) => setProject({ id, label })} /></Field>
        {canManage && <Button icon={<Plus className="h-4 w-4" />} onClick={() => setEditing('new')}>Thêm lịch lặp</Button>}
      </div>
      {q.isLoading ? <PageLoader /> : q.error || !q.data ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : q.data.length === 0
        ? <Card className="p-6"><EmptyState icon={<Repeat className="h-6 w-6" />} title="Chưa có lịch lặp" description={canManage ? 'Tạo lịch lặp từ một mẫu công việc để giao việc định kỳ tự động.' : 'Chưa có lịch lặp trong phạm vi dự án của bạn.'} /></Card> : (
          <ul className="grid gap-3 md:grid-cols-2" aria-label="Lịch lặp">
            {q.data.map(r => (
              <li key={r.id}>
                <Card className="flex h-full flex-col gap-2 p-4">
                  <div className="flex flex-wrap items-start justify-between gap-2">
                    <h3 className="min-w-0 break-words font-semibold">{r.ruleName}</h3>
                    <Badge tone={statusLabel[r.status].tone}>{statusLabel[r.status].label}</Badge>
                  </div>
                  <p className="text-sm">{describe(r)} · từ {fmtDate(r.startDate)}{r.endDate ? ` đến ${fmtDate(r.endDate)}` : ''}</p>
                  <p className="text-xs text-ink-muted">{r.projectCode} – {r.projectName} · Mẫu: {r.templateName} · {r.assigneeName ?? 'Chưa giao'}</p>
                  {r.holidayPolicy && r.holidayPolicy !== 'KEEP' && <p className="text-xs text-ink-muted">Rơi vào ngày nghỉ: {holidayPolicyLabel[r.holidayPolicy]}</p>}
                  <p className="text-xs text-ink-muted">Đã tạo {fmtNumber(r.generatedCount)} lần{r.status === 'ACTIVE' && r.nextOccurrence ? ` · Lần tới: ${fmtDate(r.nextOccurrence)}` : ''}</p>
                  {r.lastRunNote && <p className="text-xs text-ink"><span className="font-medium">Lưu ý:</span> {r.lastRunNote}</p>}
                  <div className="mt-auto flex flex-wrap gap-2">
                    <Button size="sm" variant="secondary" onClick={() => setDetail(r.id)} aria-label={`Chi tiết ${r.ruleName}`}>Chi tiết</Button>
                    {canManage && r.status !== 'ENDED' && <Button size="sm" variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setEditing(r)} aria-label={`Sửa ${r.ruleName}`}>Sửa</Button>}
                    {canManage && r.status === 'ACTIVE' && <Button size="sm" variant="secondary" icon={<Zap className="h-4 w-4" />} loading={running === r.id} onClick={() => runNow(r)} aria-label={`Tạo ngay các lần đến hạn của ${r.ruleName}`}>Tạo ngay</Button>}
                    {canManage && r.status === 'ACTIVE' && <Button size="sm" variant="secondary" icon={<Pause className="h-4 w-4" />} onClick={() => setConfirm({ rule: r, action: 'pause' })} aria-label={`Tạm dừng ${r.ruleName}`}>Tạm dừng</Button>}
                    {canManage && r.status === 'PAUSED' && <Button size="sm" variant="secondary" icon={<Play className="h-4 w-4" />} onClick={() => setConfirm({ rule: r, action: 'resume' })} aria-label={`Tiếp tục ${r.ruleName}`}>Tiếp tục</Button>}
                    {canManage && r.status !== 'ENDED' && <Button size="sm" variant="ghost" icon={<Square className="h-4 w-4" />} onClick={() => setConfirm({ rule: r, action: 'end' })} aria-label={`Kết thúc ${r.ruleName}`}>Kết thúc</Button>}
                  </div>
                </Card>
              </li>
            ))}
          </ul>
        )}
      <RuleDialog open={editing != null} onClose={() => setEditing(null)} rule={editing === 'new' ? null : editing} projectId={project.id} projectLabel={project.label} onSaved={refresh} />
      <RuleDetail id={detail} onClose={() => setDetail(null)} onOpen={id => { setDetail(null); onOpen(id); }} />
      {confirm && (
        <ConfirmDialog open title={actionText[confirm.action].title} message={`${confirm.rule.ruleName}: ${actionText[confirm.action].message}`}
          confirmLabel={actionText[confirm.action].label} tone={confirm.action === 'end' ? 'danger' : 'primary'} onClose={() => setConfirm(null)}
          onConfirm={async () => { await workTemplatesApi.ruleAction(confirm.rule.id, confirm.action, confirm.rule.rowVersion); toast.success('Đã cập nhật lịch lặp.'); refresh(); }} />
      )}
    </div>
  );
}
