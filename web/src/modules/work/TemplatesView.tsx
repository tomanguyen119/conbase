import { useEffect, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { ArrowDown, ArrowUp, CopyPlus, Edit3, ListPlus, Play, Plus, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, Checkbox, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Textarea, toast } from '../../design-system';
import { ProjectPicker, UserPicker } from '../../components/EntityPicker';
import { HttpError } from '../../services/http';
import { workTemplatesApi } from '../../services/workTemplatesApi';
import type { TaskPriority } from '../../types/work';
import type { TaskTemplateDetail, TaskTemplateItemInput, TaskTemplateListItem } from '../../types/workTemplates';
import { fmtDate, fmtNumber } from '../../utils/format';
import { priorities, taskPriority } from './labels';
import { appliedDate, depths, itemProblems, itemsToInput, subtreeEnd } from './recurrence';

const errText = (e: unknown) => (e instanceof HttpError ? e.message : String(e));
let seq = 0;
const newKey = () => `n${Date.now().toString(36)}${(seq++).toString(36)}`;
const blank = (parentKey: string | null): TaskTemplateItemInput => ({
  key: newKey(), parentKey, title: '', description: null, priority: 'MEDIUM', estimatedHours: null, startOffsetDays: 0, dueOffsetDays: 0,
  requiresApproval: false, checklist: [],
});
const num = (s: string) => (s.trim() === '' ? null : Number(s.replace(',', '.')));

/** One task of the template; indented by depth. Buttons (not drag and drop) add a sub-task, move within siblings and delete. */
function ItemRow({ item, depth, index, onChange, onAddChild, onMove, onRemove, canUp, canDown }: {
  item: TaskTemplateItemInput; depth: number; index: number; onChange: (i: TaskTemplateItemInput) => void; onAddChild: () => void;
  onMove: (dir: -1 | 1) => void; onRemove: () => void; canUp: boolean; canDown: boolean;
}) {
  const label = item.title.trim() || `Công việc ${index + 1}`;
  return (
    <li className="rounded-lg border border-line p-3" style={{ marginLeft: `${Math.min(depth, 4) * 1}rem` }} aria-label={`${depth > 0 ? `Việc con cấp ${depth}: ` : ''}${label}`}>
      <div className="grid gap-2 sm:grid-cols-6">
        <Field label="Tên công việc" required className="sm:col-span-3"><Input value={item.title} maxLength={255} onChange={e => onChange({ ...item, title: e.target.value })} /></Field>
        <Field label="Ưu tiên" className="sm:col-span-1">
          <Select value={item.priority} onChange={e => onChange({ ...item, priority: e.target.value as TaskPriority })}>
            {priorities.map(p => <option key={p} value={p}>{taskPriority[p].label}</option>)}
          </Select>
        </Field>
        <Field label="Bắt đầu sau (ngày)" className="sm:col-span-1"><Input inputMode="numeric" value={item.startOffsetDays ?? ''} onChange={e => onChange({ ...item, startOffsetDays: num(e.target.value) })} /></Field>
        <Field label="Hạn sau (ngày)" className="sm:col-span-1"><Input inputMode="numeric" value={item.dueOffsetDays ?? ''} onChange={e => onChange({ ...item, dueOffsetDays: num(e.target.value) })} /></Field>
        <Field label="Giờ ước tính" className="sm:col-span-1"><Input inputMode="decimal" value={item.estimatedHours ?? ''} onChange={e => onChange({ ...item, estimatedHours: num(e.target.value) })} /></Field>
        <Field label="Mục kiểm tra (mỗi dòng một mục)" className="sm:col-span-3">
          <Textarea rows={2} value={item.checklist.join('\n')} onChange={e => onChange({ ...item, checklist: e.target.value.split('\n') })} />
        </Field>
        <div className="flex items-end sm:col-span-2"><Checkbox label="Cần duyệt hoàn thành" checked={item.requiresApproval} onChange={v => onChange({ ...item, requiresApproval: v })} /></div>
      </div>
      <div className="mt-2 flex flex-wrap gap-2">
        <Button size="sm" variant="ghost" icon={<ListPlus className="h-4 w-4" />} disabled={depth >= 4} onClick={onAddChild}>Thêm việc con</Button>
        <Button size="sm" variant="ghost" icon={<ArrowUp className="h-4 w-4" />} disabled={!canUp} onClick={() => onMove(-1)} aria-label={`Đưa “${label}” lên`}>Lên</Button>
        <Button size="sm" variant="ghost" icon={<ArrowDown className="h-4 w-4" />} disabled={!canDown} onClick={() => onMove(1)} aria-label={`Đưa “${label}” xuống`}>Xuống</Button>
        <Button size="sm" variant="ghost" icon={<Trash2 className="h-4 w-4" />} onClick={onRemove} aria-label={`Xóa “${label}”`}>Xóa</Button>
      </div>
    </li>
  );
}

/** Create or edit a template (prj.task.config). Saving replaces the items; tasks already created from it keep their own copy. */
export function TemplateEditorDialog({ open, onClose, template, onSaved }: { open: boolean; onClose: () => void; template: TaskTemplateDetail | null; onSaved: (t: TaskTemplateDetail) => void }) {
  const [name, setName] = useState(''); const [description, setDescription] = useState(''); const [active, setActive] = useState(true);
  const [items, setItems] = useState<TaskTemplateItemInput[]>([]); const [err, setErr] = useState<string>(); const [busy, setBusy] = useState(false);
  useEffect(() => {
    if (!open) return;
    setName(template?.template.templateName ?? ''); setDescription(template?.template.description ?? ''); setActive(template?.template.isActive ?? true);
    setItems(template ? itemsToInput(template.items) : [blank(null)]); setErr(undefined);
  }, [open, template]);
  const d = depths(items);
  const update = (k: number, i: TaskTemplateItemInput) => setItems(list => list.map((x, j) => (j === k ? i : x)));
  const addChild = (k: number) => setItems(list => { const end = subtreeEnd(list, k); return [...list.slice(0, end), blank(list[k].key), ...list.slice(end)]; });
  const remove = (k: number) => setItems(list => [...list.slice(0, k), ...list.slice(subtreeEnd(list, k))]);
  // siblings: same parent; a row moves with its whole subtree
  const sibling = (k: number, dir: -1 | 1) => {
    const p = items[k].parentKey;
    if (dir === 1) { const j = subtreeEnd(items, k); return j < items.length && items[j].parentKey === p ? j : -1; }
    for (let j = k - 1; j >= 0; j--) { if (items[j].parentKey === p) return j; if (d[j] < d[k]) return -1; }
    return -1;
  };
  const move = (k: number, dir: -1 | 1) => setItems(list => {
    const s = sibling(k, dir);
    if (s < 0) return list;
    const [a, b] = dir === -1 ? [s, k] : [k, s];
    const aEnd = subtreeEnd(list, a), bEnd = subtreeEnd(list, b);
    return [...list.slice(0, a), ...list.slice(b, bEnd), ...list.slice(a, aEnd), ...list.slice(bEnd)];
  });
  const save = async () => {
    const clean = items.map(i => ({ ...i, title: i.title.trim(), checklist: i.checklist.map(c => c.trim()).filter(Boolean) }));
    const problem = !name.trim() ? 'Vui lòng nhập tên mẫu.' : itemProblems(clean);
    if (problem) { setErr(problem); return; }
    setBusy(true); setErr(undefined);
    try {
      const input = { templateName: name.trim(), description: description.trim() || null, isActive: active, items: clean, rowVersion: template?.template.rowVersion ?? null };
      const saved = template ? await workTemplatesApi.update(template.template.id, input) : await workTemplatesApi.create(input);
      toast.success(template ? 'Đã lưu mẫu công việc.' : 'Đã tạo mẫu công việc.');
      onSaved(saved); onClose();
    } catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="xl" title={template ? `Sửa mẫu “${template.template.templateName}”` : 'Thêm mẫu công việc'}
      description="Ngày của mỗi việc tính bằng số ngày sau ngày áp dụng mẫu (hoặc ngày của lần lặp)."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu mẫu</Button></>}>
      <div className="space-y-3">
        {err && <Alert tone="danger">{err}</Alert>}
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Tên mẫu" required><Input value={name} maxLength={200} onChange={e => setName(e.target.value)} /></Field>
          <div className="flex items-end"><Checkbox label="Đang sử dụng" checked={active} onChange={setActive} /></div>
          <Field label="Mô tả" className="sm:col-span-2"><Textarea rows={2} maxLength={2000} value={description} onChange={e => setDescription(e.target.value)} /></Field>
        </div>
        <h3 className="text-sm font-semibold">Các công việc ({items.length})</h3>
        <ol className="space-y-2">
          {items.map((i, k) => (
            <ItemRow key={i.key} item={i} depth={d[k]} index={k} onChange={x => update(k, x)} onAddChild={() => addChild(k)} onMove={dir => move(k, dir)}
              onRemove={() => remove(k)} canUp={sibling(k, -1) >= 0} canDown={sibling(k, 1) >= 0} />
          ))}
        </ol>
        <Button variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setItems(list => [...list, blank(null)])}>Thêm công việc</Button>
      </div>
    </Modal>
  );
}

/** Apply a template to a project: preview of the dates, then the server creates every task in one transaction. */
export function ApplyTemplateDialog({ open, onClose, templateId, onApplied }: { open: boolean; onClose: () => void; templateId: number | null; onApplied: (rootTaskId: number | null) => void }) {
  const q = useQuery({ queryKey: ['work', 'template', templateId], queryFn: () => workTemplatesApi.get(templateId!), enabled: open && !!templateId });
  const [project, setProject] = useState<{ id: number | null; label: string | null }>({ id: null, label: null });
  const [assignee, setAssignee] = useState<{ id: number | null; label: string | null }>({ id: null, label: null });
  const [start, setStart] = useState(''); const [err, setErr] = useState<string>(); const [busy, setBusy] = useState(false);
  const qc = useQueryClient();
  useEffect(() => { if (open) { setProject({ id: null, label: null }); setAssignee({ id: null, label: null }); setStart(''); setErr(undefined); } }, [open]);
  const go = async () => {
    if (!project.id || !start) { setErr('Chọn dự án và ngày bắt đầu.'); return; }
    setBusy(true); setErr(undefined);
    try {
      const r = await workTemplatesApi.apply(templateId!, project.id, start, assignee.id);
      toast.success(`Đã tạo ${r.createdCount} công việc từ mẫu.`);
      void qc.invalidateQueries({ queryKey: ['work'] });
      onApplied(r.rootTaskIds[0] ?? null); onClose();
    } catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  const t = q.data;
  return (
    <Modal open={open} onClose={onClose} size="lg" title={t ? `Áp dụng mẫu “${t.template.templateName}”` : 'Áp dụng mẫu'}
      description="Tạo các công việc thật trong dự án – tất cả hoặc không gì cả."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} disabled={!t} onClick={go}>Tạo công việc</Button></>}>
      {q.isLoading ? <PageLoader /> : q.error || !t ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : (
        <div className="space-y-3">
          {err && <Alert tone="danger">{err}</Alert>}
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Dự án" required className="sm:col-span-2"><ProjectPicker openOnly value={project.id} valueLabel={project.label} onChange={(id, label) => setProject({ id, label })} /></Field>
            <Field label="Ngày bắt đầu" required><Input type="date" value={start} onChange={e => setStart(e.target.value)} /></Field>
            <Field label="Người thực hiện (mọi việc)" hint="Để trống: chưa giao."><UserPicker value={assignee.id} valueLabel={assignee.label} onChange={(id, label) => setAssignee({ id, label })} /></Field>
          </div>
          <table className="w-full text-sm">
            <caption className="sr-only">Xem trước các công việc sẽ tạo</caption>
            <thead><tr className="text-left text-ink-muted"><th className="py-1 font-medium">Công việc</th><th className="py-1 font-medium">Bắt đầu</th><th className="py-1 font-medium">Hạn</th></tr></thead>
            <tbody>
              {t.items.map(i => (
                <tr key={i.id} className="border-t border-line">
                  <td className="py-1" style={{ paddingLeft: `${i.depth}rem` }}>{i.depth > 0 && <span className="sr-only">Việc con: </span>}{i.title}</td>
                  <td className="py-1 whitespace-nowrap">{start ? fmtDate(appliedDate(start, i.startOffsetDays)) : `+${i.startOffsetDays ?? '—'}`}</td>
                  <td className="py-1 whitespace-nowrap">{start ? fmtDate(appliedDate(start, i.dueOffsetDays)) : `+${i.dueOffsetDays ?? '—'}`}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </Modal>
  );
}

/** Tenant-wide task templates: list for task managers, maintained by prj.task.config. */
export function TemplatesView({ canConfig, onOpen }: { canConfig: boolean; onOpen: (taskId: number) => void }) {
  const [search, setSearch] = useState(''); const [inactive, setInactive] = useState(false);
  const q = useQuery({ queryKey: ['work', 'templates', inactive, search], queryFn: () => workTemplatesApi.list(inactive, search) });
  const qc = useQueryClient();
  const [editing, setEditing] = useState<TaskTemplateDetail | null | 'new'>(null); const [applying, setApplying] = useState<number | null>(null);
  const edit = async (t: TaskTemplateListItem) => { try { setEditing(await workTemplatesApi.get(t.id)); } catch (e) { toast.error(errText(e)); } };
  return (
    <div className="space-y-3">
      <div className="flex flex-col gap-2 sm:flex-row sm:items-end sm:justify-between">
        <div className="flex flex-col gap-2 sm:flex-row sm:items-end">
          <Field label="Tìm mẫu" className="sm:w-72"><Input value={search} onChange={e => setSearch(e.target.value)} placeholder="Tên hoặc mô tả…" /></Field>
          {canConfig && <Checkbox label="Hiện mẫu ngừng sử dụng" checked={inactive} onChange={setInactive} />}
        </div>
        {canConfig && <Button icon={<CopyPlus className="h-4 w-4" />} onClick={() => setEditing('new')}>Thêm mẫu</Button>}
      </div>
      {q.isLoading ? <PageLoader /> : q.error || !q.data ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : q.data.length === 0
        ? <Card className="p-6"><EmptyState title="Chưa có mẫu công việc" description={canConfig ? 'Tạo mẫu mới hoặc mở một công việc và chọn “Lưu thành mẫu”.' : 'Quản trị chưa tạo mẫu công việc nào.'} /></Card> : (
          <ul className="grid gap-3 md:grid-cols-2" aria-label="Mẫu công việc">
            {q.data.map(t => (
              <li key={t.id}>
                <Card className="flex h-full flex-col gap-2 p-4">
                  <div className="flex flex-wrap items-start justify-between gap-2">
                    <h3 className="font-semibold">{t.templateName}</h3>
                    <Badge tone={t.isActive ? 'success' : 'neutral'}>{t.isActive ? 'Đang sử dụng' : 'Ngừng sử dụng'}</Badge>
                  </div>
                  {t.description && <p className="text-sm text-ink-muted">{t.description}</p>}
                  <p className="text-xs text-ink-muted">{fmtNumber(t.itemCount)} công việc · {fmtNumber(t.activeRuleCount)} lịch lặp đang chạy · {t.createdByName ?? '—'}</p>
                  <div className="mt-auto flex flex-wrap gap-2">
                    {t.isActive && <Button size="sm" icon={<Play className="h-4 w-4" />} onClick={() => setApplying(t.id)} aria-label={`Áp dụng mẫu ${t.templateName}`}>Áp dụng</Button>}
                    {canConfig && <Button size="sm" variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => edit(t)} aria-label={`Sửa mẫu ${t.templateName}`}>Sửa</Button>}
                  </div>
                </Card>
              </li>
            ))}
          </ul>
        )}
      <TemplateEditorDialog open={editing != null} onClose={() => setEditing(null)} template={editing === 'new' ? null : editing}
        onSaved={() => void qc.invalidateQueries({ queryKey: ['work', 'templates'] })} />
      <ApplyTemplateDialog open={applying != null} onClose={() => setApplying(null)} templateId={applying} onApplied={id => { if (id) onOpen(id); }} />
    </div>
  );
}
