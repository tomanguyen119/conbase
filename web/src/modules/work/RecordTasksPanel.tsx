import { useEffect, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { ListTodo, Plus } from 'lucide-react';
import { Alert, Badge, Button, Checkbox, ErrorState, Field, Input, Modal, Select, Spinner, Textarea, toast } from '../../design-system';
import { LabelBadge } from '../../components/StatusBadge';
import { UserPicker } from '../../components/EntityPicker';
import { useCan } from '../../hooks/usePermission';
import { P } from '../../types/permissions';
import { HttpError } from '../../services/http';
import { workLinkApi } from '../../services/workLinkApi';
import type { FollowUpDraft, RecordTasksView, TaskPriority } from '../../types/work';
import { fmtDate } from '../../utils/format';
import { newRequestId } from '../intelligence/offlineQueue';
import { priorities, taskCategory, taskPriority, taskProblems } from './labels';
import { linkKindLabel } from './TaskLinksTab';

/**
 * "Tạo công việc" from a business record: the form starts from the record (title, priority from severity, assignee, due date, WBS item) and is
 * sent with one request id per opening of the dialog, so a double click or a retry after a network error never creates a second task.
 */
function FollowUpDialog({ view, draft, open, onClose, onCreated }: {
  view: RecordTasksView; draft: FollowUpDraft; open: boolean; onClose: () => void; onCreated: () => void;
}) {
  const requestId = useRef(newRequestId());
  const [title, setTitle] = useState(''); const [description, setDescription] = useState(''); const [priority, setPriority] = useState<TaskPriority>('MEDIUM');
  const [assignee, setAssignee] = useState<{ id: number | null; label: string | null }>({ id: null, label: null });
  const [start, setStart] = useState(''); const [due, setDue] = useState(''); const [approval, setApproval] = useState(false);
  const [errors, setErrors] = useState<Record<string, string>>({}); const [err, setErr] = useState<string>(); const [busy, setBusy] = useState(false);

  useEffect(() => {
    if (!open) return;
    requestId.current = newRequestId();
    setTitle(draft.title); setDescription(draft.description ?? ''); setPriority(draft.priority);
    setAssignee({ id: draft.assigneeUserId, label: draft.assigneeUserId ? 'Người phụ trách bản ghi' : null });
    setStart(''); setDue(draft.dueDate ?? ''); setApproval(false); setErrors({}); setErr(undefined);
  }, [open, draft]);

  const save = async () => {
    const problems = taskProblems({ title, startDate: start || null, dueDate: due || null, estimatedHours: null });
    setErrors(problems);
    if (Object.keys(problems).length) return;
    setBusy(true); setErr(undefined);
    try {
      const t = await workLinkApi.createFromRecord(view.entityName, view.entityId, {
        clientRequestId: requestId.current, title: title.trim(), description: description.trim() || null, priority, assigneeUserId: assignee.id,
        wbsItemId: draft.wbsItemId, startDate: start || null, dueDate: due || null, estimatedHours: null, reminderAt: null, requiresApproval: approval,
      });
      toast.success(`Đã tạo công việc ${t.task.taskNo ?? ''}.`);
      onCreated(); onClose();
    } catch (e) {
      if (e instanceof HttpError) { setErrors(e.fieldErrors); setErr(e.message); } else setErr(String(e));
    } finally { setBusy(false); }
  };

  return (
    <Modal open={open} onClose={onClose} size="lg" title={`Tạo công việc từ ${view.entityLabel.toLowerCase()} ${view.code ?? ''}`}
      description="Công việc thuộc cùng dự án và được liên kết với bản ghi này."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Tạo công việc</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="Tên công việc" required error={errors.title} className="sm:col-span-2">
          <Input value={title} maxLength={255} onChange={e => setTitle(e.target.value)} />
        </Field>
        <Field label="Mô tả" className="sm:col-span-2"><Textarea value={description} rows={3} onChange={e => setDescription(e.target.value)} /></Field>
        <Field label="Người thực hiện" error={errors.assigneeUserId}><UserPicker value={assignee.id} valueLabel={assignee.label} onChange={(id, label) => setAssignee({ id, label })} /></Field>
        <Field label="Mức ưu tiên">
          <Select value={priority} onChange={e => setPriority(e.target.value as TaskPriority)}>
            {priorities.map(p => <option key={p} value={p}>{taskPriority[p].label}</option>)}
          </Select>
        </Field>
        <Field label="Ngày bắt đầu"><Input type="date" value={start} onChange={e => setStart(e.target.value)} /></Field>
        <Field label="Hạn hoàn thành" error={errors.dueDate}><Input type="date" value={due} onChange={e => setDue(e.target.value)} /></Field>
        <div className="sm:col-span-2">
          <Checkbox label="Cần người duyệt xác nhận hoàn thành" checked={approval} onChange={setApproval} />
        </div>
      </div>
    </Modal>
  );
}

/**
 * Tasks linked to a business record, shown on the record's own screen, with "Tạo công việc" where follow-up work is natural. Renders nothing
 * for users without prj.task.view. The server decides who may see the record, the tasks and create a task.
 */
export function RecordTasksPanel({ entityName, entityId, compact = false }: { entityName: string; entityId: number; compact?: boolean }) {
  const canView = useCan(P.work.view);
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['work-record-tasks', entityName, entityId], queryFn: () => workLinkApi.recordTasks(entityName, entityId), enabled: canView });
  const [creating, setCreating] = useState(false);
  if (!canView) return null;
  const v = q.data;
  return (
    <section aria-labelledby={`rt-${entityName}-${entityId}`} className={compact ? 'space-y-2' : 'space-y-2 rounded-lg border border-line p-3'}>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h3 id={`rt-${entityName}-${entityId}`} className="flex items-center gap-2 text-sm font-semibold"><ListTodo className="h-4 w-4" aria-hidden />Công việc liên quan</h3>
        {v?.canCreate && v.draft && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setCreating(true)}>Tạo công việc</Button>}
      </div>
      {q.isLoading ? <Spinner /> : q.error || !v ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : (
        <>
          <ul className="divide-y divide-line rounded border border-line">
            {v.tasks.length === 0 && <li className="px-3 py-2 text-sm text-ink-muted">Chưa có công việc nào liên kết.</li>}
            {v.tasks.map(t => (
              <li key={t.taskId} className="flex flex-wrap items-center justify-between gap-2 px-3 py-2 text-sm">
                <span className="min-w-0 flex-1">
                  <Link className="font-medium text-primary underline-offset-2 hover:underline" to={`/work-management?task=${t.taskId}`}>{t.taskNo ?? 'Công việc'}</Link>{' '}
                  <span className="break-words">{t.title}</span>
                  <span className="block text-xs text-ink-muted">{t.assigneeName ?? 'Chưa giao'}{t.dueDate ? ` · hạn ${fmtDate(t.dueDate)}` : ''} · {linkKindLabel[t.linkKind]}</span>
                </span>
                <span className="flex items-center gap-1"><LabelBadge map={taskCategory} status={t.category} />{t.overdue && <Badge tone="danger">Quá hạn</Badge>}</span>
              </li>
            ))}
          </ul>
          {!v.canCreate && v.createBlockedReason && !compact && <p className="text-xs text-ink-muted">{v.createBlockedReason}</p>}
          {v.draft && <FollowUpDialog view={v} draft={v.draft} open={creating} onClose={() => setCreating(false)}
            onCreated={() => { void q.refetch(); void qc.invalidateQueries({ queryKey: ['work'] }); }} />}
        </>
      )}
    </section>
  );
}

/** A row action for list screens (NCR, obligations…): opens the record's tasks in a dialog. */
export function RecordTasksButton({ entityName, entityId, label }: { entityName: string; entityId: number; label: string }) {
  const canView = useCan(P.work.view);
  const [open, setOpen] = useState(false);
  if (!canView) return null;
  return (
    <>
      <Button size="sm" variant="ghost" icon={<ListTodo className="h-4 w-4" />} aria-label={`Công việc của ${label}`} onClick={() => setOpen(true)}>Công việc</Button>
      <Modal open={open} onClose={() => setOpen(false)} size="lg" title={`Công việc – ${label}`}
        footer={<Button variant="secondary" onClick={() => setOpen(false)}>Đóng</Button>}>
        {open && <RecordTasksPanel entityName={entityName} entityId={entityId} compact />}
      </Modal>
    </>
  );
}
