import { useMemo, useRef, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Bell, BellOff, CopyPlus, Download, Edit3, Paperclip, Plus, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Checkbox, ErrorState, Field, Input, Modal, PageLoader, Select, Tabs, Textarea, toast } from '../../design-system';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { UserPicker } from '../../components/EntityPicker';
import { useAuth } from '../../stores/authStore';
import { HttpError } from '../../services/http';
import { workApi } from '../../services/workApi';
import type { TaskDetail, TaskMemberRole } from '../../types/work';
import { fmtDate, fmtDateTime, fmtNumber } from '../../utils/format';
import { newRequestId } from '../intelligence/offlineQueue';
import { dueTone, isOpen, memberRole, renderMentions, taskCategory, taskPriority } from './labels';
import { TaskFormDialog } from './TaskFormDialog';
import { TaskAiActions, TaskAiDialog } from './WorkAiPanels';
import { TaskLinksTab } from './TaskLinksTab';
// Work Management phase 4 (V087): "Lưu thành mẫu"
import { useCan } from '../../hooks/usePermission';
import { P } from '../../types/permissions';
import { SaveAsTemplateDialog } from './SaveAsTemplateDialog';

const errText = (e: unknown) => (e instanceof HttpError ? e.message : String(e));
const fileSize = (n: number) => (n >= 1_048_576 ? `${fmtNumber(Math.round(n / 104_857.6) / 10)} MB` : `${fmtNumber(Math.max(1, Math.round(n / 1024)))} KB`);

/** Status change with an optional note; moves are limited to what the workflow allows (the server checks again, plus WIP and approval). */
function StatusBox({ d, onChanged }: { d: TaskDetail; onChanged: (t: TaskDetail) => void }) {
  const [to, setTo] = useState(''); const [note, setNote] = useState(''); const [busy, setBusy] = useState(false);
  const wf = useQuery({ queryKey: ['work', 'workflow'], queryFn: workApi.workflow, staleTime: 60_000 });
  const name = (code: string) => wf.data?.statuses.find(s => s.statusCode === code)?.statusName ?? code;
  if (!d.can.canWork || d.allowedStatusCodes.length === 0) return null;
  const go = async () => {
    if (!to) return;
    setBusy(true);
    try { onChanged(await workApi.status(d.task.id, to, d.task.rowVersion, note.trim() || null)); setTo(''); setNote(''); toast.success('Đã chuyển trạng thái.'); }
    catch (e) { toast.error(errText(e)); } finally { setBusy(false); }
  };
  return (
    <div className="flex flex-col gap-2 rounded-lg border border-line p-3 sm:flex-row sm:items-end">
      <Field label="Chuyển trạng thái" className="sm:w-48">
        <Select value={to} onChange={e => setTo(e.target.value)}>
          <option value="">Chọn…</option>
          {d.allowedStatusCodes.map(s => <option key={s} value={s}>{name(s)}</option>)}
        </Select>
      </Field>
      <Field label="Ghi chú" className="flex-1"><Input value={note} maxLength={1000} onChange={e => setNote(e.target.value)} /></Field>
      <Button loading={busy} disabled={!to} onClick={go}>Chuyển</Button>
    </div>
  );
}

function Overview({ d, onChanged }: { d: TaskDetail; onChanged: (t: TaskDetail) => void }) {
  const t = d.task;
  const [progress, setProgress] = useState(String(t.progressPercent)); const [busy, setBusy] = useState(false);
  const saveProgress = async () => {
    const v = Number(progress.replace(',', '.'));
    if (!Number.isFinite(v) || v < 0 || v > 100) { toast.error('Tiến độ phải từ 0 đến 100%.'); return; }
    setBusy(true);
    try { onChanged(await workApi.progress(t.id, v, t.rowVersion)); toast.success('Đã cập nhật tiến độ.'); } catch (e) { toast.error(errText(e)); } finally { setBusy(false); }
  };
  const row = (label: string, value: React.ReactNode) => <div className="flex justify-between gap-3 border-b border-line py-1.5 text-sm"><dt className="text-ink-muted">{label}</dt><dd className="text-right">{value}</dd></div>;
  return (
    <div className="space-y-4">
      {t.description && <p className="whitespace-pre-wrap text-sm">{t.description}</p>}
      <dl>
        {row('Dự án', `${t.projectCode} – ${t.projectName}`)}
        {t.parentTitle && row('Công việc cha', t.parentTitle)}
        {t.wbsCode && row('Hạng mục WBS', `${t.wbsCode} – ${t.wbsName}`)}
        {row('Người thực hiện', t.assigneeName ?? '—')}
        {row('Bắt đầu', fmtDate(t.startDate))}
        {row('Hạn', <Badge tone={dueTone(t.dueDate, t.category)}>{t.dueDate ? fmtDate(t.dueDate) : 'Chưa đặt'}{t.overdue ? ' · quá hạn' : ''}</Badge>)}
        {row('Bắt đầu thực tế', fmtDate(t.actualStart))}
        {t.completedAt && row('Hoàn thành lúc', fmtDateTime(t.completedAt))}
        {row('Giờ ước tính', t.estimatedHours != null ? fmtNumber(t.estimatedHours) : '—')}
        {t.reminderAt && row('Nhắc việc', fmtDateTime(t.reminderAt))}
        {row('Cần duyệt hoàn thành', t.requiresApproval ? 'Có' : 'Không')}
        {row('Người tạo', `${t.createdByName ?? '—'} · ${fmtDateTime(t.createdAt)}`)}
      </dl>
      <div className="flex items-end gap-2">
        <Field label={`Tiến độ (${fmtNumber(t.progressPercent)}%)`} className="w-40">
          <Input inputMode="decimal" value={progress} disabled={!d.can.canWork || !isOpen(t.category)} onChange={e => setProgress(e.target.value)} />
        </Field>
        {d.can.canWork && isOpen(t.category) && <Button variant="secondary" loading={busy} onClick={saveProgress}>Cập nhật</Button>}
      </div>
      <StatusBox d={d} onChanged={onChanged} />
      {t.requiresApproval && isOpen(t.category) && !d.can.canApprove &&
        <Alert tone="info">Công việc cần duyệt: chỉ người duyệt (hoặc người quản lý khi chưa chỉ định người duyệt) mới chuyển sang trạng thái hoàn thành.</Alert>}
    </div>
  );
}

function Checklist({ d, onChanged }: { d: TaskDetail; onChanged: (t: TaskDetail) => void }) {
  const [title, setTitle] = useState(''); const [busy, setBusy] = useState(false);
  const add = async () => {
    if (!title.trim()) return;
    setBusy(true);
    try { onChanged(await workApi.addCheck(d.task.id, title.trim())); setTitle(''); } catch (e) { toast.error(errText(e)); } finally { setBusy(false); }
  };
  const done = d.checklist.filter(c => c.isDone).length;
  return (
    <div className="space-y-3">
      <p className="text-sm text-ink-muted">{done}/{d.checklist.length} mục đã xong</p>
      <ul className="space-y-1">
        {d.checklist.map(c => (
          <li key={c.id} className="flex items-center justify-between gap-2 rounded border border-line px-2 py-1">
            <Checkbox label={c.title} checked={c.isDone} disabled={!d.can.canWork}
              onChange={v => void workApi.updateCheck(d.task.id, c.id, c.title, v, c.rowVersion).then(onChanged, e => toast.error(errText(e)))} />
            <span className="flex items-center gap-2 text-xs text-ink-muted">
              {c.isDone && c.doneByName && <span>{c.doneByName} · {fmtDateTime(c.doneAt)}</span>}
              {d.can.canWork && <Button size="sm" variant="ghost" aria-label={`Xóa mục ${c.title}`} icon={<Trash2 className="h-4 w-4" />}
                onClick={() => void workApi.deleteCheck(d.task.id, c.id).then(onChanged, e => toast.error(errText(e)))} />}
            </span>
          </li>
        ))}
      </ul>
      {d.can.canWork && (
        <div className="flex gap-2">
          <Input aria-label="Mục kiểm tra mới" placeholder="Thêm mục kiểm tra…" value={title} maxLength={500} onChange={e => setTitle(e.target.value)}
            onKeyDown={e => { if (e.key === 'Enter') { e.preventDefault(); void add(); } }} />
          <Button variant="secondary" loading={busy} onClick={add} icon={<Plus className="h-4 w-4" />}>Thêm</Button>
        </div>
      )}
    </div>
  );
}

function Members({ d, onChanged }: { d: TaskDetail; onChanged: (t: TaskDetail) => void }) {
  const me = useAuth(s => s.me);
  const [user, setUser] = useState<{ id: number | null; label: string | null }>({ id: null, label: null });
  const [role, setRole] = useState<TaskMemberRole>('COLLABORATOR'); const [busy, setBusy] = useState(false);
  const add = async () => {
    if (!user.id) return;
    setBusy(true);
    try { onChanged(await workApi.addMember(d.task.id, user.id, role)); setUser({ id: null, label: null }); } catch (e) { toast.error(errText(e)); } finally { setBusy(false); }
  };
  return (
    <div className="space-y-3">
      <ul className="divide-y divide-line rounded-lg border border-line">
        {d.task.assigneeName && <li className="flex justify-between px-3 py-2 text-sm"><span>{d.task.assigneeName}</span><Badge tone="primary">{memberRole.ASSIGNEE}</Badge></li>}
        {d.members.map(m => (
          <li key={m.id} className="flex items-center justify-between gap-2 px-3 py-2 text-sm">
            <span>{m.fullName}</span>
            <span className="flex items-center gap-2"><Badge>{memberRole[m.memberRole]}</Badge>
              {(d.can.canEdit || (m.userId === me?.userId && m.memberRole === 'WATCHER')) &&
                <Button size="sm" variant="ghost" aria-label={`Bỏ ${m.fullName} (${memberRole[m.memberRole]})`} icon={<Trash2 className="h-4 w-4" />}
                  onClick={() => void workApi.removeMember(d.task.id, m.id).then(onChanged, e => toast.error(errText(e)))} />}
            </span>
          </li>
        ))}
      </ul>
      {d.can.canEdit && (
        <div className="grid gap-2 sm:grid-cols-[1fr_10rem_auto] sm:items-end">
          <Field label="Người"><UserPicker value={user.id} valueLabel={user.label} onChange={(id, label) => setUser({ id, label })} /></Field>
          <Field label="Vai trò">
            <Select value={role} onChange={e => setRole(e.target.value as TaskMemberRole)}>
              {(['COLLABORATOR', 'APPROVER', 'WATCHER'] as const).map(r => <option key={r} value={r}>{memberRole[r]}</option>)}
            </Select>
          </Field>
          <Button variant="secondary" loading={busy} disabled={!user.id} onClick={add}>Thêm</Button>
        </div>
      )}
    </div>
  );
}

function Comments({ d, onChanged }: { d: TaskDetail; onChanged: (t: TaskDetail) => void }) {
  const [body, setBody] = useState(''); const [busy, setBusy] = useState(false);
  // one id per draft: a retry after a network error is stored once by the server
  const requestId = useRef(newRequestId());
  const names = useMemo(() => new Map<number, string>([
    ...d.members.map(m => [m.userId, m.fullName] as [number, string]),
    ...(d.task.assigneeUserId ? [[d.task.assigneeUserId, d.task.assigneeName ?? '']] as [number, string][] : []),
  ]), [d]);
  const people = [...names.entries()];
  const send = async () => {
    if (!body.trim()) return;
    setBusy(true);
    try { onChanged(await workApi.comment(d.task.id, body.trim(), requestId.current)); setBody(''); requestId.current = newRequestId(); }
    catch (e) { toast.error(errText(e)); } finally { setBusy(false); }
  };
  return (
    <div className="space-y-3">
      <ul className="space-y-2">
        {d.comments.length === 0 && <li className="text-sm text-ink-muted">Chưa có bình luận.</li>}
        {d.comments.map(c => (
          <li key={c.id} className="rounded-lg border border-line p-2">
            <p className="text-xs text-ink-muted">{c.createdByName} · {fmtDateTime(c.createdAt)}</p>
            <p className="whitespace-pre-wrap text-sm">{renderMentions(c.body, names)}</p>
          </li>
        ))}
      </ul>
      <Field label="Bình luận" hint="Nhắc tên người tham gia bằng nút bên dưới; chỉ người quản lý công việc mới nhắc được người ngoài công việc.">
        <Textarea value={body} maxLength={4000} onChange={e => setBody(e.target.value)} />
      </Field>
      <div className="flex flex-wrap items-center gap-2">
        {people.map(([id, name]) => <Button key={id} size="sm" variant="ghost" onClick={() => setBody(b => `${b}${b && !b.endsWith(' ') ? ' ' : ''}@[${id}] `)}>@{name}</Button>)}
        <Button className="ml-auto" loading={busy} disabled={!body.trim()} onClick={send}>Gửi</Button>
      </div>
    </div>
  );
}

function Files({ d, onChanged }: { d: TaskDetail; onChanged: (t: TaskDetail) => void }) {
  const input = useRef<HTMLInputElement>(null); const [busy, setBusy] = useState(false);
  const upload = async (f: File | undefined) => {
    if (!f) return;
    setBusy(true);
    try { onChanged(await workApi.attach(d.task.id, f, f.name)); toast.success('Đã đính kèm tệp.'); } catch (e) { toast.error(errText(e)); }
    finally { setBusy(false); if (input.current) input.current.value = ''; }
  };
  return (
    <div className="space-y-3">
      <ul className="divide-y divide-line rounded-lg border border-line">
        {d.attachments.length === 0 && <li className="px-3 py-2 text-sm text-ink-muted">Chưa có tệp.</li>}
        {d.attachments.map(a => (
          <li key={a.documentId} className="flex items-center justify-between gap-2 px-3 py-2 text-sm">
            <span className="min-w-0"><span className="block truncate">{a.fileName}</span><span className="text-xs text-ink-muted">{a.documentNo} · {fileSize(a.fileSize)} · {a.createdByName}</span></span>
            <Button size="sm" variant="ghost" aria-label={`Tải ${a.fileName}`} icon={<Download className="h-4 w-4" />}
              onClick={() => void workApi.download(d.task.id, a.documentId, a.fileName).catch(e => toast.error(errText(e)))} />
          </li>
        ))}
      </ul>
      {d.can.canWork && <>
        <input ref={input} type="file" className="sr-only" aria-label="Chọn tệp đính kèm" onChange={e => void upload(e.target.files?.[0])}
          accept=".pdf,.doc,.docx,.xls,.xlsx,.ppt,.pptx,.txt,.csv,.jpg,.jpeg,.png,.webp,.dwg,.dxf,.zip" />
        <Button variant="secondary" loading={busy} icon={<Paperclip className="h-4 w-4" />} onClick={() => input.current?.click()}>Đính kèm tệp</Button>
      </>}
    </div>
  );
}

/** Detail of one task with its tabs. Opened from My work, the list and the board (URL ?task=id). */
export function TaskDetailDialog({ taskId, onClose }: { taskId: number | null; onClose: () => void }) {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['work-task', taskId], queryFn: () => workApi.get(taskId!), enabled: taskId != null });
  const [tab, setTab] = useState('overview');
  const [edit, setEdit] = useState(false); const [sub, setSub] = useState(false); const [del, setDel] = useState(false);
  const [busyWatch, setBusyWatch] = useState(false);
  const [ai, setAi] = useState<'breakdown' | 'status' | null>(null);
  const canTemplate = useCan(P.work.config); const [asTemplate, setAsTemplate] = useState(false); // V087
  const me = useAuth(s => s.me);
  const changed = (t: TaskDetail) => { qc.setQueryData(['work-task', t.task.id], t); void qc.invalidateQueries({ queryKey: ['work'] }); };
  const close = () => { setTab('overview'); onClose(); };
  const d = q.data;
  const watching = !!d?.members.some(m => m.userId === me?.userId && m.memberRole === 'WATCHER');
  const watcherRow = d?.members.find(m => m.userId === me?.userId && m.memberRole === 'WATCHER');
  const toggleWatch = async () => {
    if (!d) return;
    setBusyWatch(true);
    try { changed(watcherRow ? await workApi.removeMember(d.task.id, watcherRow.id) : await workApi.watch(d.task.id)); } catch (e) { toast.error(errText(e)); }
    finally { setBusyWatch(false); }
  };
  const tabs = d ? [
    { key: 'overview', label: 'Chi tiết' }, { key: 'subtasks', label: 'Việc con', count: d.subtasks.length },
    { key: 'checklist', label: 'Kiểm tra', count: d.checklist.length }, { key: 'members', label: 'Thành viên', count: d.members.length },
    { key: 'comments', label: 'Bình luận', count: d.comments.length }, { key: 'files', label: 'Tệp', count: d.attachments.length },
    { key: 'links', label: 'Liên kết' }, // phase 6 (V089): construction records
    { key: 'history', label: 'Lịch sử' },
  ] : [];

  return (
    <>
      <Modal open={taskId != null} onClose={close} size="xl"
        title={d ? <span className="flex flex-wrap items-center gap-2">{d.task.taskNo && <Badge>{d.task.taskNo}</Badge>}{d.task.title}</span> : 'Công việc'}
        description={d ? <span className="flex flex-wrap items-center gap-2">
          <LabelBadge map={taskCategory} status={d.task.category} dot />{d.task.statusName !== taskCategory[d.task.category]?.label && <span className="text-sm">{d.task.statusName}</span>}
          <LabelBadge map={taskPriority} status={d.task.priority} /></span> : undefined}
        footer={d ? <>
          <Button variant="ghost" loading={busyWatch} icon={watching ? <BellOff className="h-4 w-4" /> : <Bell className="h-4 w-4" />} onClick={toggleWatch}>
            {watching ? 'Bỏ theo dõi' : 'Theo dõi'}</Button>
          {d.can.canEdit && <Button variant="secondary" icon={<Trash2 className="h-4 w-4" />} onClick={() => setDel(true)}>Xóa</Button>}
          {d.can.canEdit && isOpen(d.task.category) && <Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setEdit(true)}>Sửa</Button>}
          {canTemplate && <Button variant="secondary" icon={<CopyPlus className="h-4 w-4" />} onClick={() => setAsTemplate(true)}>Lưu thành mẫu</Button>}
          <Button variant="secondary" onClick={close}>Đóng</Button>
        </> : undefined}>
        {q.isLoading ? <PageLoader /> : q.error || !d ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : (
          <div className="space-y-4">
            <Tabs idPrefix="wt" label="Các mục của công việc" items={tabs} value={tab} onChange={setTab} />
            <div role="tabpanel" id={`wt-panel-${tab}`} aria-labelledby={`wt-${tab}`}>
              {tab === 'overview' && <div className="space-y-4"><Overview key={d.task.rowVersion} d={d} onChanged={changed} /><TaskAiActions d={d} onOpen={setAi} /></div>}
              {tab === 'subtasks' && (
                <div className="space-y-2">
                  <ul className="divide-y divide-line rounded-lg border border-line">
                    {d.subtasks.length === 0 && <li className="px-3 py-2 text-sm text-ink-muted">Chưa có công việc con.</li>}
                    {d.subtasks.map(s => (
                      <li key={s.id} className="flex items-center justify-between gap-2 px-3 py-2 text-sm">
                        <span className="min-w-0"><span className="text-xs text-ink-muted">{s.taskNo}</span> <span>{s.title}</span></span>
                        <span className="flex items-center gap-2"><span className="text-xs text-ink-muted">{s.assigneeName}</span><LabelBadge map={taskCategory} status={s.category} /></span>
                      </li>
                    ))}
                  </ul>
                  {d.can.canEdit && isOpen(d.task.category) && <Button variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setSub(true)}>Thêm công việc con</Button>}
                </div>
              )}
              {tab === 'checklist' && <Checklist d={d} onChanged={changed} />}
              {tab === 'members' && <Members d={d} onChanged={changed} />}
              {tab === 'comments' && <Comments d={d} onChanged={changed} />}
              {tab === 'files' && <Files d={d} onChanged={changed} />}
              {tab === 'links' && <TaskLinksTab d={d} />}
              {tab === 'history' && (
                <ol className="space-y-2">
                  {d.history.map(h => (
                    <li key={h.id} className="text-sm"><span className="text-ink-muted">{fmtDateTime(h.changedAt)} · {h.changedByName}:</span>{' '}
                      {h.fromStatusCode ? `${h.fromStatusCode} → ${h.toStatusCode}` : `Tạo ở ${h.toStatusCode}`}{h.note ? ` – ${h.note}` : ''}</li>
                  ))}
                </ol>
              )}
            </div>
          </div>
        )}
      </Modal>
      {d && <TaskAiDialog task={d} kind={ai} onClose={() => setAi(null)} onApplied={() => { void q.refetch(); void qc.invalidateQueries({ queryKey: ['work'] }); }} />}
      {d && canTemplate && <SaveAsTemplateDialog open={asTemplate} onClose={() => setAsTemplate(false)} taskId={d.task.id} title={d.task.title} hasSubtasks={d.subtasks.length > 0} />}
      {d && <TaskFormDialog open={edit} onClose={() => setEdit(false)} task={d} onSaved={changed} />}
      {d && <TaskFormDialog open={sub} onClose={() => setSub(false)} projectId={d.task.projectId} projectLabel={`${d.task.projectCode} – ${d.task.projectName}`}
        parentTaskId={d.task.id} onSaved={() => { void q.refetch(); void qc.invalidateQueries({ queryKey: ['work'] }); }} />}
      {d && <ConfirmDialog open={del} title={`Xóa công việc ${d.task.taskNo ?? ''}`} message="Công việc bị xóa sẽ không còn hiển thị. Công việc còn việc con thì không xóa được."
        confirmLabel="Xóa" tone="danger" onClose={() => setDel(false)}
        onConfirm={async () => { await workApi.remove(d.task.id, d.task.rowVersion); toast.success('Đã xóa công việc.'); void qc.invalidateQueries({ queryKey: ['work'] }); close(); }} />}
    </>
  );
}
