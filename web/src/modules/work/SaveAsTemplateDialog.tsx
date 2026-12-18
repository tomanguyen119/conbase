import { useEffect, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { Alert, Button, Checkbox, Field, Input, Modal, Textarea, toast } from '../../design-system';
import { HttpError } from '../../services/http';
import { workTemplatesApi } from '../../services/workTemplatesApi';

/** "Lưu thành mẫu": copies a task (and its sub-tasks, checklist, relative dates) into a tenant-wide template (prj.task.config). */
export function SaveAsTemplateDialog({ open, onClose, taskId, title, hasSubtasks }: { open: boolean; onClose: () => void; taskId: number; title: string; hasSubtasks: boolean }) {
  const [name, setName] = useState(''); const [description, setDescription] = useState(''); const [subtasks, setSubtasks] = useState(true);
  const [err, setErr] = useState<string>(); const [busy, setBusy] = useState(false);
  const qc = useQueryClient();
  useEffect(() => { if (open) { setName(title.slice(0, 200)); setDescription(''); setSubtasks(true); setErr(undefined); } }, [open, title]);
  const save = async () => {
    if (!name.trim()) { setErr('Vui lòng nhập tên mẫu.'); return; }
    setBusy(true); setErr(undefined);
    try {
      const t = await workTemplatesApi.fromTask(taskId, name.trim(), description.trim() || null, subtasks);
      toast.success(`Đã lưu mẫu “${t.template.templateName}” với ${t.items.length} công việc.`);
      void qc.invalidateQueries({ queryKey: ['work', 'templates'] });
      onClose();
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title="Lưu thành mẫu" size="md"
      description="Ngày của công việc được lưu thành số ngày tương đối; người thực hiện, bình luận và tệp không được lưu."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu mẫu</Button></>}>
      <div className="space-y-3">
        {err && <Alert tone="danger">{err}</Alert>}
        <Field label="Tên mẫu" required><Input value={name} maxLength={200} onChange={e => setName(e.target.value)} /></Field>
        <Field label="Mô tả"><Textarea rows={2} maxLength={2000} value={description} onChange={e => setDescription(e.target.value)} /></Field>
        {hasSubtasks && <Checkbox label="Gồm cả công việc con" checked={subtasks} onChange={setSubtasks} />}
      </div>
    </Modal>
  );
}
