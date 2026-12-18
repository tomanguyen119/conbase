import { useEffect, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Alert, Button, Checkbox, Field, Input, Modal, Select, Textarea, toast } from '../../design-system';
import { ProjectPicker, UserPicker } from '../../components/EntityPicker';
import { HttpError } from '../../services/http';
import { workApi } from '../../services/workApi';
import { constructionApi } from '../../services/operationsApi';
import type { TaskDetail, TaskInput, TaskPriority } from '../../types/work';
import { fromLocalInput, inputOf, priorities, taskPriority, taskProblems, toLocalInput } from './labels';

interface Props {
  open: boolean; onClose: () => void; onSaved: (t: TaskDetail) => void;
  /** Editing this task; otherwise a new one. */
  task?: TaskDetail | null;
  /** New task: fixed project / parent (a sub-task). */
  projectId?: number | null; projectLabel?: string | null; parentTaskId?: number | null;
}

/** Create or edit a task. Every check is repeated on the server (scope, WBS of the project, depth of sub-tasks, dates). */
export function TaskFormDialog({ open, onClose, onSaved, task, projectId, projectLabel, parentTaskId }: Props) {
  const edit = !!task;
  const [project, setProject] = useState<{ id: number | null; label: string | null }>({ id: null, label: null });
  const [assignee, setAssignee] = useState<{ id: number | null; label: string | null }>({ id: null, label: null });
  const [title, setTitle] = useState(''); const [description, setDescription] = useState(''); const [priority, setPriority] = useState<TaskPriority>('MEDIUM');
  const [start, setStart] = useState(''); const [due, setDue] = useState(''); const [hours, setHours] = useState(''); const [reminder, setReminder] = useState('');
  const [approval, setApproval] = useState(false); const [milestone, setMilestone] = useState(false);
  // phase 6 (V089): the task's item of the project's ONE WBS (prj.WbsItem) – never a second WBS
  const [wbs, setWbs] = useState<number | null>(null);
  const [errors, setErrors] = useState<Record<string, string>>({}); const [err, setErr] = useState<string>(); const [busy, setBusy] = useState(false);

  useEffect(() => {
    if (!open) return;
    const t = task?.task;
    setProject(t ? { id: t.projectId, label: `${t.projectCode} – ${t.projectName}` } : { id: projectId ?? null, label: projectLabel ?? null });
    setAssignee(t?.assigneeUserId ? { id: t.assigneeUserId, label: t.assigneeName } : { id: null, label: null });
    setTitle(t?.title ?? ''); setDescription(t?.description ?? ''); setPriority(t?.priority ?? 'MEDIUM');
    setStart(t?.startDate ?? ''); setDue(t?.dueDate ?? ''); setHours(t?.estimatedHours != null ? String(t.estimatedHours) : '');
    setReminder(toLocalInput(t?.reminderAt ?? null)); setApproval(t?.requiresApproval ?? false); setMilestone(t?.isMilestone ?? false);
    setWbs(t?.wbsItemId ?? null);
    setErrors({}); setErr(undefined);
  }, [open, task, projectId, projectLabel]);

  const wbsItems = useQuery({
    queryKey: ['work', 'wbs-options', project.id], queryFn: () => constructionApi.progress(project.id!), enabled: open && !!project.id, staleTime: 60_000,
  });
  const wbsOptions = (wbsItems.data?.items ?? []).filter(w => w.status === 'ACTIVE' || w.id === wbs);

  const save = async () => {
    const estimatedHours = hours.trim() === '' ? null : Number(hours.replace(',', '.'));
    const problems = taskProblems({ title, startDate: start || null, dueDate: due || null, estimatedHours: estimatedHours == null || Number.isFinite(estimatedHours) ? estimatedHours : -1 });
    if (!project.id) problems.projectId = 'Vui lòng chọn dự án.';
    if (milestone && !due) problems.dueDate = 'Mốc tiến độ cần ngày mốc.';
    setErrors(problems);
    if (Object.keys(problems).length) return;
    const base: TaskInput = task ? inputOf(task.task) : {
      projectId: project.id!, parentTaskId: parentTaskId ?? null, title, description: null, priority, assigneeUserId: null, wbsItemId: null,
      startDate: null, dueDate: null, estimatedHours: null, reminderAt: null, requiresApproval: false,
    };
    const input: TaskInput = {
      ...base, projectId: project.id!, title: title.trim(), description: description.trim() || null, priority, assigneeUserId: assignee.id,
      startDate: milestone ? due || null : start || null, dueDate: due || null, estimatedHours, reminderAt: fromLocalInput(reminder), requiresApproval: approval,
      isMilestone: milestone, wbsItemId: wbs,
    };
    setBusy(true); setErr(undefined);
    try {
      const saved = task ? await workApi.update(task.task.id, input) : await workApi.create(input);
      toast.success(task ? 'Đã lưu công việc.' : `Đã tạo công việc ${saved.task.taskNo ?? ''}.`);
      onSaved(saved); onClose();
    } catch (e) {
      if (e instanceof HttpError) { setErrors(e.fieldErrors); setErr(e.message); } else setErr(String(e));
    } finally { setBusy(false); }
  };

  return (
    <Modal open={open} onClose={onClose} size="lg" title={edit ? `Sửa công việc ${task?.task.taskNo ?? ''}` : parentTaskId ? 'Thêm công việc con' : 'Thêm công việc'}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>{edit ? 'Lưu' : 'Tạo công việc'}</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="Dự án" required error={errors.projectId} className="sm:col-span-2">
          {edit || projectId ? <Input value={project.label ?? ''} readOnly disabled />
            : <ProjectPicker openOnly value={project.id} valueLabel={project.label} onChange={(id, label) => { setProject({ id, label }); setWbs(null); }} />}
        </Field>
        {wbsOptions.length > 0 && (
          <Field label="Hạng mục WBS" error={errors.wbsItemId} className="sm:col-span-2"
            hint="Gắn công việc với hạng mục của WBS dự án. Tiến độ % của công việc không tự cập nhật tiến độ khối lượng.">
            <Select value={wbs ?? ''} onChange={e => setWbs(e.target.value ? Number(e.target.value) : null)}>
              <option value="">Không gắn</option>
              {wbsOptions.map(w => <option key={w.id} value={w.id}>{'\u00a0'.repeat(Math.max(0, w.level - 1) * 2)}{w.wbsCode} – {w.wbsName}</option>)}
            </Select>
          </Field>
        )}
        <Field label="Tên công việc" required error={errors.title} className="sm:col-span-2">
          <Input value={title} maxLength={255} onChange={e => setTitle(e.target.value)} />
        </Field>
        <Field label="Mô tả" className="sm:col-span-2"><Textarea value={description} rows={4} onChange={e => setDescription(e.target.value)} /></Field>
        <Field label="Người thực hiện"><UserPicker value={assignee.id} valueLabel={assignee.label} onChange={(id, label) => setAssignee({ id, label })} /></Field>
        <Field label="Mức ưu tiên">
          <Select value={priority} onChange={e => setPriority(e.target.value as TaskPriority)}>
            {priorities.map(p => <option key={p} value={p}>{taskPriority[p].label}</option>)}
          </Select>
        </Field>
        <div className="sm:col-span-2">
          <Checkbox label="Đây là mốc tiến độ (một ngày, hiển thị hình thoi trên Gantt)" checked={milestone} onChange={setMilestone} />
        </div>
        {!milestone && <Field label="Ngày bắt đầu"><Input type="date" value={start} onChange={e => setStart(e.target.value)} /></Field>}
        <Field label={milestone ? 'Ngày mốc' : 'Hạn hoàn thành'} required={milestone} error={errors.dueDate}><Input type="date" value={due} onChange={e => setDue(e.target.value)} /></Field>
        <Field label="Giờ ước tính" error={errors.estimatedHours}><Input inputMode="decimal" value={hours} onChange={e => setHours(e.target.value)} /></Field>
        <Field label="Nhắc việc lúc" error={errors.reminderAt} hint="Gửi thông báo cho người thực hiện và người phối hợp.">
          <Input type="datetime-local" value={reminder} onChange={e => setReminder(e.target.value)} />
        </Field>
        <div className="sm:col-span-2">
          <Checkbox label="Cần người duyệt xác nhận hoàn thành (người thực hiện không tự duyệt)" checked={approval} onChange={setApproval} />
        </div>
      </div>
    </Modal>
  );
}
