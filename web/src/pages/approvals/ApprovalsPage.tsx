import { useState } from 'react';
import { Link } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Check, CornerUpLeft, ExternalLink, X, AlarmClock } from 'lucide-react';
import { Badge, Button, Card, ErrorState, Modal, PageLoader, Tabs, cx } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { WorkflowStatusBadge } from '../../components/StatusBadge';
import { InstanceTimeline } from '../../modules/workflow/InstanceTimeline';
import { useListState } from '../../hooks/useListState';
import { workflowApi } from '../../services/api';
import { toast } from '../../design-system';
import type { TaskListItem } from '../../types/api';
import { fmtDateTime, fmtMoney } from '../../utils/format';
import { documentType, sourceLink } from '../../utils/labels';


type Act = 'APPROVE' | 'REJECT' | 'RETURN';
const actMeta: Record<Act, { title: string; label: string; tone: 'success' | 'danger' | 'primary'; msg: string; reason: boolean }> = {
  APPROVE: { title: 'Phê duyệt', label: 'Phê duyệt', tone: 'success', msg: 'Xác nhận phê duyệt chứng từ này. Nếu là bước cuối, chứng từ sẽ được hoàn tất và các phân hệ liên quan được cập nhật.', reason: false },
  RETURN: { title: 'Trả lại', label: 'Trả lại', tone: 'primary', msg: 'Chứng từ được trả về người trình để chỉnh sửa và trình lại.', reason: true },
  REJECT: { title: 'Từ chối', label: 'Từ chối', tone: 'danger', msg: 'Từ chối sẽ kết thúc quy trình phê duyệt của chứng từ này.', reason: true },
};

function TaskDialog({ task, onClose }: { task: TaskListItem | null; onClose: () => void }) {
  const qc = useQueryClient();
  const [act, setAct] = useState<Act | null>(null);
  const q = useQuery({ queryKey: ['wf-instance', task?.instanceId], queryFn: () => workflowApi.instance(task!.instanceId), enabled: !!task });
  const pending = task?.status === 'PENDING';
  const link = task ? sourceLink(task.documentType, task.documentId) : null;
  return (
    <>
      <Modal open={!!task && !act} onClose={onClose} size="lg" title={task?.title ?? task?.documentNo ?? 'Chứng từ'} description={task ? `${documentType[task.documentType] ?? task.documentType} · ${task.documentNo ?? ''} · Bước ${task.stepNo}: ${task.stepName}` : undefined}
        footer={task && <>
          {link && <Link to={link} onClick={onClose} className="inline-flex h-10 items-center justify-center gap-2 rounded-lg px-4 text-sm font-medium text-primary hover:bg-primary-soft sm:mr-auto"><ExternalLink className="h-4 w-4" />Mở chứng từ gốc</Link>}
          {pending && <>
            <Button variant="secondary" icon={<CornerUpLeft className="h-4 w-4" />} onClick={() => setAct('RETURN')}>Trả lại</Button>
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
          requireReason={actMeta[act].reason} reasonLabel={act === 'APPROVE' ? 'Ý kiến (không bắt buộc)' : 'Lý do'}
          onConfirm={async reason => {
            await workflowApi.act(task.taskId, act, reason || null);
            toast.success(act === 'APPROVE' ? 'Đã phê duyệt.' : act === 'REJECT' ? 'Đã từ chối.' : 'Đã trả lại.');
            ['wf-tasks', 'wf-instance', 'dashboard', 'project', 'projects', 'wf-doc', 'notif-unread'].forEach(k => qc.invalidateQueries({ queryKey: [k] }));
            onClose();
          }} />
      )}
    </>
  );
}

export default function ApprovalsPage() {
  const { params, update } = useListState();
  const box = (params.box as string) ?? 'inbox';
  const q = useQuery({ queryKey: ['wf-tasks', params], queryFn: () => workflowApi.tasks({ ...params, box }), placeholderData: keepPreviousData });
  const [open, setOpen] = useState<TaskListItem | null>(null);
  const columns: Column<TaskListItem>[] = [
    { key: 'doc', header: 'Chứng từ', cell: r => <div className="max-w-sm"><p className="truncate font-medium">{r.title ?? r.documentNo}</p><p className="truncate text-xs text-ink-muted">{documentType[r.documentType] ?? r.documentType} · {r.documentNo}</p></div> },
    { key: 'prj', header: 'Dự án', cell: r => r.projectName ?? '—', hideBelow: 'xl' },
    { key: 'amt', header: 'Giá trị', align: 'right', cell: r => r.amount != null ? fmtMoney(r.amount) : '—' },
    { key: 'step', header: 'Bước', cell: r => <span className="text-sm">{r.stepNo}. {r.stepName}</span> },
    { key: 'by', header: 'Người trình', cell: r => <div className="text-xs"><p className="text-sm">{r.submittedByName}</p><p className="text-ink-muted">{fmtDateTime(r.submittedAt)}</p></div>, hideBelow: 'xl' },
    { key: 'due', header: box === 'done' ? 'Kết quả' : 'Hạn xử lý', cell: r => box === 'done' ? <WorkflowStatusBadge status={r.status} /> : r.dueAt ? <span className={cx('inline-flex items-center gap-1 text-sm', r.isOverdue && 'font-medium text-danger')}>{r.isOverdue && <AlarmClock className="h-4 w-4" aria-label="Quá hạn" />}{fmtDateTime(r.dueAt)}</span> : '—' },
  ];
  return (
    <>
      <PageHeader title="Phê duyệt" subtitle="Hộp duyệt tập trung cho mọi loại chứng từ. Người trình không thể tự phê duyệt chứng từ của mình." />
      <Card>
        <div className="px-4 pt-2"><Tabs idPrefix="box" value={box} onChange={k => update({ box: k === 'inbox' ? undefined : k })} items={[{ key: 'inbox', label: 'Chờ tôi duyệt', count: box === 'inbox' ? q.data?.total : undefined }, { key: 'done', label: 'Đã xử lý' }]} /></div>
        <div className="border-b border-line p-4"><SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo số, tiêu đề chứng từ…" label="Tìm chứng từ" /></div>
        <div role="tabpanel" id={`box-panel-${box}`} aria-labelledby={`box-${box}`}>
          <DataTable caption={box === 'done' ? 'Chứng từ đã xử lý' : 'Chứng từ chờ duyệt'} columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()}
            rowKey={r => r.taskId} onRowClick={setOpen} onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
            empty={<div className="py-12 text-center text-sm text-ink-muted">{box === 'done' ? 'Chưa xử lý chứng từ nào.' : 'Không có chứng từ chờ bạn duyệt. 🎉'}</div>}
            mobileCard={r => (
              <div>
                <div className="flex items-start justify-between gap-2"><p className="min-w-0 truncate font-medium">{r.title ?? r.documentNo}</p>{r.isOverdue && box !== 'done' ? <Badge tone="danger">Quá hạn</Badge> : box === 'done' ? <WorkflowStatusBadge status={r.status} /> : null}</div>
                <p className="text-xs text-ink-muted">{documentType[r.documentType] ?? r.documentType} · {r.documentNo} · bởi {r.submittedByName}</p>
                <div className="mt-1.5 flex justify-between text-xs"><span>Bước {r.stepNo}: {r.stepName}</span>{r.amount != null && <b className="font-medium tabular-nums">{fmtMoney(r.amount)}</b>}</div>
              </div>
            )} />
        </div>
      </Card>
      <TaskDialog task={open} onClose={() => setOpen(null)} />
    </>
  );
}
