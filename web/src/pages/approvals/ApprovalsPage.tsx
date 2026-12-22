import { useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Check, CheckCircle2, CornerUpLeft, ExternalLink, X, XCircle, Undo2 } from 'lucide-react';
import { Button, Card, Checkbox, ErrorState, Field, Modal, PageLoader, Select, Tabs, cx } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { WorkflowStatusBadge } from '../../components/StatusBadge';
import { InstanceTimeline } from '../../modules/workflow/InstanceTimeline';
import { SlaBadge } from '../../modules/workflow/SlaBadge';
import { useListState } from '../../hooks/useListState';
import { workflowApi } from '../../services/api';
import { toast } from '../../design-system';
import type { BulkActResult, TaskListItem } from '../../types/api';
import { fmtDateTime, fmtMoney } from '../../utils/format';
import { documentType, sourceLink } from '../../utils/labels';


type Act = 'APPROVE' | 'REJECT' | 'RETURN' | 'RETURN_PREVIOUS';
const actMeta: Record<Act, { title: string; label: string; tone: 'success' | 'danger' | 'primary'; msg: string; reason: boolean }> = {
  APPROVE: { title: 'Phê duyệt', label: 'Phê duyệt', tone: 'success', msg: 'Xác nhận phê duyệt chứng từ này. Nếu là bước cuối, chứng từ sẽ được hoàn tất và các phân hệ liên quan được cập nhật.', reason: false },
  RETURN: { title: 'Trả lại', label: 'Trả lại', tone: 'primary', msg: 'Chứng từ được trả về người trình để chỉnh sửa và trình lại.', reason: true },
  RETURN_PREVIOUS: { title: 'Trả về bước trước', label: 'Trả về bước trước', tone: 'primary', msg: 'Chứng từ quay lại bước duyệt liền trước để người duyệt bước đó xem xét lại. Kết quả duyệt trước đó của bước này và bước trước không còn hiệu lực.', reason: true },
  REJECT: { title: 'Từ chối', label: 'Từ chối', tone: 'danger', msg: 'Từ chối sẽ kết thúc quy trình phê duyệt của chứng từ này.', reason: true },
};
const invalidate = ['wf-tasks', 'wf-instance', 'dashboard', 'project', 'projects', 'wf-doc', 'notif-unread'];

function TaskDialog({ task, onClose }: { task: TaskListItem | null; onClose: () => void }) {
  const qc = useQueryClient();
  const [act, setAct] = useState<Act | null>(null);
  const q = useQuery({ queryKey: ['wf-instance', task?.instanceId], queryFn: () => workflowApi.instance(task!.instanceId), enabled: !!task });
  const pending = task?.status === 'PENDING';
  const link = task ? sourceLink(task.documentType, task.documentId) : null;
  const reasonRequired = act === 'RETURN' || act === 'RETURN_PREVIOUS' || (act === 'REJECT' && (task?.requireCommentOnReject ?? true));
  return (
    <>
      <Modal open={!!task && !act} onClose={onClose} size="lg" title={task?.title ?? task?.documentNo ?? 'Chứng từ'} description={task ? `${documentType[task.documentType] ?? task.documentType} · ${task.documentNo ?? ''} · Bước ${task.stepNo}: ${task.stepName}` : undefined}
        footer={task && <>
          {link && <Link to={link} onClick={onClose} className="inline-flex h-10 items-center justify-center gap-2 rounded-lg px-4 text-sm font-medium text-primary hover:bg-primary-soft sm:mr-auto"><ExternalLink className="h-4 w-4" />Mở chứng từ gốc</Link>}
          {pending && <>
            {task.allowReturn !== false && <Button variant="secondary" icon={<CornerUpLeft className="h-4 w-4" />} onClick={() => setAct('RETURN')}>Trả lại</Button>}
            {task.allowReturn !== false && task.stepNo > 1 && <Button variant="secondary" icon={<Undo2 className="h-4 w-4" />} onClick={() => setAct('RETURN_PREVIOUS')}>Trả về bước trước</Button>}
            <Button variant="danger" icon={<X className="h-4 w-4" />} onClick={() => setAct('REJECT')}>Từ chối</Button>
            <Button variant="success" icon={<Check className="h-4 w-4" />} onClick={() => setAct('APPROVE')}>Phê duyệt</Button>
          </>}
        </>}>
        {q.isLoading && <PageLoader />}
        {q.error && <ErrorState error={q.error} />}
        {q.data && <InstanceTimeline instance={q.data} />}
      </Modal>
      {act && task && (
        <ConfirmDialog open onClose={() => setAct(null)} title={actMeta[act].title} confirmLabel={actMeta[act].label} tone={actMeta[act].tone} message={actMeta[act].msg}
          requireReason={reasonRequired} reasonLabel={act === 'APPROVE' ? 'Ý kiến (không bắt buộc)' : reasonRequired ? 'Lý do' : 'Lý do (không bắt buộc)'}
          onConfirm={async reason => {
            await workflowApi.act(task.taskId, act, reason || null);
            toast.success(act === 'APPROVE' ? 'Đã phê duyệt.' : act === 'REJECT' ? 'Đã từ chối.' : act === 'RETURN_PREVIOUS' ? 'Đã trả về bước trước.' : 'Đã trả lại.');
            invalidate.forEach(k => qc.invalidateQueries({ queryKey: [k] }));
            onClose();
          }} />
      )}
    </>
  );
}

/** Per-item outcome of a bulk decision (each task is decided on its own; failures do not undo the others). */
function BulkResultDialog({ result, tasks, onClose }: { result: BulkActResult | null; tasks: Map<number, TaskListItem>; onClose: () => void }) {
  return (
    <Modal open={!!result} onClose={onClose} title="Kết quả xử lý hàng loạt" size="md"
      description={result ? `${result.succeeded} thành công · ${result.failed} không thực hiện được` : undefined}
      footer={<Button onClick={onClose}>Đóng</Button>}>
      <ul className="divide-y divide-line text-sm" aria-label="Kết quả từng chứng từ">
        {result?.items.map(i => {
          const t = tasks.get(i.taskId);
          return (
            <li key={i.taskId} className="flex items-start gap-2 py-2">
              {i.ok ? <CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0 text-success" aria-hidden /> : <XCircle className="mt-0.5 h-4 w-4 shrink-0 text-danger" aria-hidden />}
              <div className="min-w-0">
                <p className="break-words font-medium">{t?.title ?? t?.documentNo ?? `Nhiệm vụ #${i.taskId}`}</p>
                <p className={cx('break-words', i.ok ? 'text-ink-muted' : 'text-danger')}>{i.ok ? 'Thành công' : 'Không thực hiện'}: {i.message}</p>
              </div>
            </li>
          );
        })}
      </ul>
    </Modal>
  );
}

export default function ApprovalsPage() {
  const qc = useQueryClient();
  const { params, update } = useListState();
  const box = (params.box as string) ?? 'inbox';
  const q = useQuery({ queryKey: ['wf-tasks', params], queryFn: () => workflowApi.tasks({ ...params, box }), placeholderData: keepPreviousData });
  const types = useQuery({ queryKey: ['wf-doc-types'], queryFn: workflowApi.documentTypes, staleTime: 3_600_000 });
  const [open, setOpen] = useState<TaskListItem | null>(null);
  const filterKey = JSON.stringify(params);
  // the selection belongs to one page / filter: changing them starts a new selection
  const [sel, setSel] = useState<{ key: string; map: Map<number, TaskListItem> }>({ key: filterKey, map: new Map() });
  const selected = sel.key === filterKey ? sel.map : new Map<number, TaskListItem>();
  const setSelected = (map: Map<number, TaskListItem>) => setSel({ key: filterKey, map });
  const [bulk, setBulk] = useState<'APPROVE' | 'REJECT' | null>(null);
  const [bulkResult, setBulkResult] = useState<{ result: BulkActResult; tasks: Map<number, TaskListItem> } | null>(null);
  const inbox = box !== 'done';

  const typeOptions = useMemo(() => [...(types.data ?? [])].sort((a, b) => (documentType[a] ?? a).localeCompare(documentType[b] ?? b, 'vi')), [types.data]);
  const toggle = (rows: TaskListItem[], on: boolean) => {
    const next = new Map(selected);
    for (const r of rows) { if (on) next.set(r.taskId, r); else next.delete(r.taskId); }
    setSelected(next);
  };
  const columns: Column<TaskListItem>[] = [
    { key: 'doc', header: 'Chứng từ', cell: r => <div className="max-w-sm"><p className="truncate font-medium">{r.title ?? r.documentNo}</p><p className="truncate text-xs text-ink-muted">{documentType[r.documentType] ?? r.documentType} · {r.documentNo}</p></div> },
    { key: 'prj', header: 'Dự án', cell: r => r.projectName ?? '—', hideBelow: 'xl' },
    { key: 'amt', header: 'Giá trị', align: 'right', cell: r => r.amount != null ? fmtMoney(r.amount) : '—' },
    { key: 'step', header: 'Bước', cell: r => <span className="text-sm">{r.stepNo}. {r.stepName}</span> },
    { key: 'by', header: 'Người trình', cell: r => <div className="text-xs"><p className="text-sm">{r.submittedByName}</p><p className="text-ink-muted">{fmtDateTime(r.submittedAt)}</p></div>, hideBelow: 'xl' },
    { key: 'due', header: inbox ? 'SLA' : 'Kết quả', cell: r => inbox ? <SlaBadge dueAt={r.dueAt} /> : <WorkflowStatusBadge status={r.status} /> },
  ];
  const selectedTasks = [...selected.values()];
  return (
    <>
      <PageHeader title="Phê duyệt" subtitle="Hộp duyệt tập trung cho mọi loại chứng từ. Người trình chỉ tự duyệt được chứng từ của mình khi được cấp quyền “Tự duyệt chứng từ của mình”." />
      <Card>
        <div className="px-4 pt-2"><Tabs idPrefix="box" value={box} onChange={k => update({ box: k === 'inbox' ? undefined : k, overdue: undefined })} items={[{ key: 'inbox', label: 'Chờ tôi duyệt', count: inbox ? q.data?.total : undefined }, { key: 'done', label: 'Đã xử lý' }]} /></div>
        <div className="grid gap-3 border-b border-line p-4 sm:grid-cols-[minmax(0,1fr)_16rem] lg:grid-cols-[minmax(0,1fr)_16rem_auto] lg:items-end">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo số, tiêu đề chứng từ…" label="Tìm chứng từ" />
          <Field label="Loại chứng từ">
            <Select value={(params.documentType as string) ?? ''} onChange={e => update({ documentType: e.target.value || undefined })}>
              <option value="">Tất cả loại chứng từ</option>
              {typeOptions.map(t => <option key={t} value={t}>{documentType[t] ?? t}</option>)}
            </Select>
          </Field>
          {inbox && <Checkbox label="Chỉ việc quá hạn SLA" checked={params.overdue === 'true'} onChange={v => update({ overdue: v ? 'true' : undefined })} />}
        </div>
        {inbox && selected.size > 0 && (
          <div role="region" aria-label="Xử lý hàng loạt" className="flex flex-wrap items-center gap-2 border-b border-line bg-primary-soft/40 px-4 py-3">
            <p className="mr-auto text-sm font-medium text-ink" aria-live="polite">Đã chọn {selected.size} chứng từ</p>
            <Button size="sm" variant="ghost" onClick={() => setSelected(new Map())}>Bỏ chọn</Button>
            <Button size="sm" variant="danger" icon={<X className="h-4 w-4" />} onClick={() => setBulk('REJECT')}>Từ chối {selected.size} mục</Button>
            <Button size="sm" variant="success" icon={<Check className="h-4 w-4" />} onClick={() => setBulk('APPROVE')}>Phê duyệt {selected.size} mục</Button>
          </div>
        )}
        <div role="tabpanel" id={`box-panel-${box}`} aria-labelledby={`box-${box}`}>
          <DataTable caption={inbox ? 'Chứng từ chờ duyệt' : 'Chứng từ đã xử lý'} columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()}
            rowKey={r => r.taskId} onRowClick={setOpen} onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
            select={inbox ? {
              isSelected: r => selected.has(r.taskId), onToggle: (r, on) => toggle([r], on), onToggleAll: toggle,
              rowLabel: r => `Chọn ${r.documentNo ?? r.title ?? `nhiệm vụ ${r.taskId}`}`, allLabel: 'Chọn tất cả chứng từ trên trang',
            } : undefined}
            empty={<div className="py-12 text-center text-sm text-ink-muted">{inbox ? (params.overdue === 'true' || params.documentType ? 'Không có chứng từ phù hợp bộ lọc.' : 'Không có chứng từ chờ bạn duyệt.') : 'Chưa xử lý chứng từ nào.'}</div>}
            mobileCard={r => (
              <div>
                <div className="flex items-start justify-between gap-2"><p className="min-w-0 truncate font-medium">{r.title ?? r.documentNo}</p>{!inbox && <WorkflowStatusBadge status={r.status} />}</div>
                <p className="text-xs text-ink-muted">{documentType[r.documentType] ?? r.documentType} · {r.documentNo} · bởi {r.submittedByName}</p>
                <div className="mt-1.5 flex justify-between gap-2 text-xs"><span className="min-w-0">Bước {r.stepNo}: {r.stepName}</span>{r.amount != null && <b className="font-medium tabular-nums">{fmtMoney(r.amount)}</b>}</div>
                {inbox && <div className="mt-1.5"><SlaBadge dueAt={r.dueAt} /></div>}
              </div>
            )} />
        </div>
      </Card>
      <TaskDialog task={open} onClose={() => setOpen(null)} />
      {bulk && (
        <ConfirmDialog open onClose={() => setBulk(null)} tone={bulk === 'APPROVE' ? 'success' : 'danger'}
          title={bulk === 'APPROVE' ? `Phê duyệt ${selected.size} chứng từ` : `Từ chối ${selected.size} chứng từ`}
          confirmLabel={bulk === 'APPROVE' ? 'Phê duyệt tất cả' : 'Từ chối tất cả'}
          message={bulk === 'APPROVE'
            ? 'Mỗi chứng từ được xử lý riêng theo đúng quy tắc như duyệt từng cái (quyền, người trình không tự duyệt, điều kiện bước). Chứng từ nào không duyệt được sẽ được báo lại, các chứng từ khác vẫn được duyệt.'
            : 'Từ chối kết thúc quy trình phê duyệt của từng chứng từ đã chọn. Lý do được ghi vào lịch sử của mỗi chứng từ.'}
          requireReason={bulk === 'REJECT'} reasonLabel={bulk === 'APPROVE' ? 'Ý kiến (không bắt buộc)' : 'Lý do từ chối'}
          onConfirm={async reason => {
            const snapshot = new Map(selected);
            const result = await workflowApi.bulkAct(selectedTasks.map(t => t.taskId), bulk, reason || null);
            invalidate.forEach(k => qc.invalidateQueries({ queryKey: [k] }));
            setSelected(new Map());
            setBulkResult({ result, tasks: snapshot });
            if (result.failed === 0) toast.success(`Đã xử lý ${result.succeeded} chứng từ.`);
          }} />
      )}
      <BulkResultDialog result={bulkResult?.result ?? null} tasks={bulkResult?.tasks ?? new Map()} onClose={() => setBulkResult(null)} />
    </>
  );
}
