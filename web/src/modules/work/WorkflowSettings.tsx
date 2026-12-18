import { useEffect, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Plus } from 'lucide-react';
import { Alert, Button, Card, CardBody, CardHeader, ErrorState, Input, PageLoader, Select, toast } from '../../design-system';
import { HttpError } from '../../services/http';
import { workApi } from '../../services/workApi';
import type { TaskCategory, TaskStatusInput, TaskTransitionDto } from '../../types/work';
import { categories, taskCategory } from './labels';

/** Checks the server repeats: codes, one start status (active, "to do"), at least one active "to do" and "done", reachable statuses. */
export function workflowProblems(statuses: TaskStatusInput[], transitions: TaskTransitionDto[]): string[] {
  const p: string[] = [];
  const codes = statuses.map(s => s.statusCode.trim().toUpperCase());
  if (codes.some(c => !/^[A-Z][A-Z0-9_]{1,29}$/.test(c))) p.push('Mã trạng thái: chữ in hoa, số, gạch dưới; 2–30 ký tự, bắt đầu bằng chữ.');
  if (new Set(codes).size !== codes.length) p.push('Mã trạng thái bị trùng.');
  if (statuses.some(s => !s.statusName.trim())) p.push('Vui lòng nhập tên mọi trạng thái.');
  if (statuses.some(s => s.wipLimit != null && (s.wipLimit < 1 || s.wipLimit > 1000))) p.push('Giới hạn WIP phải từ 1 đến 1000.');
  const active = statuses.filter(s => s.isActive);
  if (!active.some(s => s.category === 'TODO')) p.push('Cần ít nhất một trạng thái đang dùng thuộc nhóm Cần làm.');
  if (!active.some(s => s.category === 'DONE')) p.push('Cần ít nhất một trạng thái đang dùng thuộc nhóm Hoàn thành.');
  const defaults = statuses.filter(s => s.isDefault);
  if (defaults.length !== 1 || !defaults[0].isActive || defaults[0].category !== 'TODO') p.push('Cần đúng một trạng thái bắt đầu, đang dùng, thuộc nhóm Cần làm.');
  if (transitions.length > 0 && defaults.length === 1) {
    const reach = new Set([defaults[0].statusCode]);
    let grew = true;
    while (grew) { grew = false; for (const t of transitions) if (reach.has(t.fromStatusCode) && !reach.has(t.toStatusCode)) { reach.add(t.toStatusCode); grew = true; } }
    const missing = active.filter(s => !reach.has(s.statusCode)).map(s => s.statusName);
    if (missing.length) p.push(`Không có bước chuyển nào dẫn tới: ${missing.join(', ')}.`);
  }
  return p;
}

/** Status workflow of the tenant: statuses in four fixed groups, WIP limits, and (optionally) the allowed moves. Existing statuses are never deleted. */
export function WorkflowSettings() {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['work', 'workflow'], queryFn: workApi.workflow });
  const [rows, setRows] = useState<(TaskStatusInput & { isNew?: boolean })[]>([]);
  const [moves, setMoves] = useState<TaskTransitionDto[]>([]);
  const [restrict, setRestrict] = useState(false);
  const [err, setErr] = useState<string[]>([]); const [busy, setBusy] = useState(false);

  useEffect(() => {
    if (!q.data) return;
    setRows(q.data.statuses.map(s => ({ statusCode: s.statusCode, statusName: s.statusName, category: s.category, sortOrder: s.sortOrder, wipLimit: s.wipLimit, isDefault: s.isDefault, isActive: s.isActive })));
    setMoves(q.data.transitions); setRestrict(q.data.transitions.length > 0); setErr([]);
  }, [q.data]);

  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;

  const patch = (i: number, p: Partial<TaskStatusInput>) => setRows(r => r.map((x, k) => (k === i ? { ...x, ...p } : p.isDefault ? { ...x, isDefault: false } : x)));
  const has = (f: string, t: string) => moves.some(m => m.fromStatusCode === f && m.toStatusCode === t);
  const toggle = (f: string, t: string) => setMoves(m => (has(f, t) ? m.filter(x => !(x.fromStatusCode === f && x.toStatusCode === t)) : [...m, { fromStatusCode: f, toStatusCode: t }]));
  const save = async () => {
    const statuses: TaskStatusInput[] = rows.map(s => ({ statusCode: s.statusCode.trim().toUpperCase(), statusName: s.statusName.trim(), category: s.category, sortOrder: s.sortOrder, wipLimit: s.wipLimit, isDefault: s.isDefault, isActive: s.isActive }));
    const transitions = restrict ? moves : [];
    const problems = workflowProblems(statuses, transitions);
    setErr(problems);
    if (problems.length) return;
    setBusy(true);
    try {
      qc.setQueryData(['work', 'workflow'], await workApi.saveWorkflow(statuses, transitions));
      void qc.invalidateQueries({ queryKey: ['work'] });
      toast.success('Đã lưu quy trình công việc.');
    } catch (e) { setErr([e instanceof HttpError ? e.message : String(e)]); } finally { setBusy(false); }
  };
  const active = rows.filter(r => r.isActive && r.statusCode);

  return (
    <div className="space-y-4">
      {err.length > 0 && <Alert tone="danger"><ul className="list-disc pl-4">{err.map(e => <li key={e}>{e}</li>)}</ul></Alert>}
      <Card>
        <CardHeader title="Trạng thái" subtitle="Mỗi trạng thái thuộc một nhóm cố định (Cần làm / Đang làm / Hoàn thành / Đã hủy). Trạng thái đã có không xóa được – chỉ ngừng sử dụng khi không còn công việc mở." />
        <CardBody className="overflow-x-auto">
          <table className="w-full text-sm">
            <caption className="sr-only">Trạng thái công việc</caption>
            <thead className="text-left text-xs uppercase text-ink-muted">
              <tr><th className="p-2">Mã</th><th className="p-2">Tên</th><th className="p-2">Nhóm</th><th className="p-2">Thứ tự</th><th className="p-2">Giới hạn WIP</th><th className="p-2">Bắt đầu</th><th className="p-2">Đang dùng</th></tr>
            </thead>
            <tbody>
              {rows.map((r, i) => (
                <tr key={i} className="border-t border-line">
                  <td className="p-2"><Input aria-label={`Mã trạng thái dòng ${i + 1}`} value={r.statusCode} disabled={!r.isNew} maxLength={30}
                    onChange={e => patch(i, { statusCode: e.target.value.toUpperCase() })} className="w-36" /></td>
                  <td className="p-2"><Input aria-label={`Tên trạng thái dòng ${i + 1}`} value={r.statusName} maxLength={100} onChange={e => patch(i, { statusName: e.target.value })} /></td>
                  <td className="p-2"><Select aria-label={`Nhóm trạng thái dòng ${i + 1}`} value={r.category} onChange={e => patch(i, { category: e.target.value as TaskCategory })}>
                    {categories.map(c => <option key={c} value={c}>{taskCategory[c].label}</option>)}</Select></td>
                  <td className="p-2"><Input aria-label={`Thứ tự dòng ${i + 1}`} type="number" value={r.sortOrder} onChange={e => patch(i, { sortOrder: Number(e.target.value) || 0 })} className="w-20" /></td>
                  <td className="p-2"><Input aria-label={`Giới hạn WIP dòng ${i + 1}`} type="number" min={1} max={1000} value={r.wipLimit ?? ''} placeholder="Không giới hạn"
                    onChange={e => patch(i, { wipLimit: e.target.value === '' ? null : Number(e.target.value) })} className="w-32" /></td>
                  <td className="p-2 text-center"><input type="radio" name="wf-default" aria-label={`Trạng thái bắt đầu: ${r.statusName || r.statusCode}`} checked={r.isDefault} onChange={() => patch(i, { isDefault: true })} /></td>
                  <td className="p-2 text-center"><input type="checkbox" aria-label={`Đang dùng: ${r.statusName || r.statusCode}`} checked={r.isActive} onChange={e => patch(i, { isActive: e.target.checked })} /></td>
                </tr>
              ))}
            </tbody>
          </table>
          <Button className="mt-2" variant="secondary" size="sm" icon={<Plus className="h-4 w-4" />}
            onClick={() => setRows(r => [...r, { statusCode: '', statusName: '', category: 'IN_PROGRESS', sortOrder: (Math.max(0, ...r.map(x => x.sortOrder)) + 10), wipLimit: null, isDefault: false, isActive: true, isNew: true }])}>
            Thêm trạng thái</Button>
        </CardBody>
      </Card>
      <Card>
        <CardHeader title="Bước chuyển" subtitle="Mặc định công việc được chuyển tự do giữa các trạng thái đang dùng. Bật giới hạn để chỉ cho phép các bước đã chọn." />
        <CardBody className="space-y-3">
          <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={restrict} onChange={e => setRestrict(e.target.checked)} />Chỉ cho phép các bước chuyển đã chọn</label>
          {restrict && (
            <div className="overflow-x-auto">
              <table className="text-sm">
                <caption className="sr-only">Ma trận bước chuyển: dòng là trạng thái hiện tại, cột là trạng thái đích</caption>
                <thead><tr><th className="p-2 text-left text-xs text-ink-muted">Từ \ Sang</th>{active.map(t => <th key={t.statusCode} scope="col" className="p-2 text-xs">{t.statusName}</th>)}</tr></thead>
                <tbody>
                  {active.map(f => (
                    <tr key={f.statusCode} className="border-t border-line">
                      <th scope="row" className="p-2 text-left font-medium">{f.statusName}</th>
                      {active.map(t => (
                        <td key={t.statusCode} className="p-2 text-center">
                          {f.statusCode === t.statusCode ? <span aria-hidden>—</span>
                            : <input type="checkbox" aria-label={`Cho phép ${f.statusName} → ${t.statusName}`} checked={has(f.statusCode, t.statusCode)} onChange={() => toggle(f.statusCode, t.statusCode)} />}
                        </td>
                      ))}
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </CardBody>
      </Card>
      <div className="flex justify-end"><Button loading={busy} onClick={save}>Lưu quy trình</Button></div>
    </div>
  );
}
