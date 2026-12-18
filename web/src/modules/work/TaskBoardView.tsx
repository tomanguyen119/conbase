import { useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { CheckSquare, MessageSquare, GitBranch } from 'lucide-react';
import { Alert, Badge, ErrorState, Select, Skeleton, toast } from '../../design-system';
import { LabelBadge } from '../../components/StatusBadge';
import { HttpError } from '../../services/http';
import { workApi } from '../../services/workApi';
import type { TaskWorkflow, WorkTaskItem } from '../../types/work';
import { fmtDate } from '../../utils/format';
import { dueTone, taskCategory, taskPriority, workflowTargets } from './labels';

/** Who may move a card: the assignee and the task's collaborators / approvers, or a task manager (the server decides; this only hides). */
const canMove = (t: WorkTaskItem, manager: boolean) => manager || (t.myRole != null && t.myRole !== 'WATCHER');
/** A task that needs approval is closed by a second person: never its assignee; an approver, or a manager (the server also checks the task's named approver). */
const canClose = (t: WorkTaskItem, manager: boolean) => !t.requiresApproval || (t.myRole !== 'ASSIGNEE' && (t.myRole === 'APPROVER' || manager));

function TaskCard({ t, targets, names, busy, onMove, onOpen, onDragStart }: {
  t: WorkTaskItem; targets: string[]; names: Map<string, string>; busy: boolean; onMove: (s: string) => void; onOpen: () => void; onDragStart: () => void;
}) {
  return (
    <li draggable={targets.length > 0 && !busy} onDragStart={e => { e.dataTransfer.setData('text/plain', String(t.id)); e.dataTransfer.effectAllowed = 'move'; onDragStart(); }}
      className={`rounded-lg border bg-surface p-3 shadow-sm ${t.overdue ? 'border-danger/50' : 'border-line'} ${targets.length > 0 ? 'cursor-grab active:cursor-grabbing' : ''} ${busy ? 'opacity-50' : ''}`}>
      <button type="button" onClick={onOpen} className="block w-full rounded text-left focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary">
        <p className="text-xs text-ink-muted">{t.taskNo}</p>
        <p className="line-clamp-2 text-sm font-medium">{t.title}</p>
      </button>
      <div className="mt-2 flex flex-wrap items-center gap-1.5 text-xs">
        <LabelBadge map={taskPriority} status={t.priority} />
        {t.dueDate && <Badge tone={dueTone(t.dueDate, t.category)}>{fmtDate(t.dueDate)}</Badge>}
        {t.subtaskCount > 0 && <span className="inline-flex items-center gap-0.5 text-ink-muted" title="Việc con"><GitBranch className="h-3.5 w-3.5" aria-hidden />{t.subtaskDone}/{t.subtaskCount}</span>}
        {t.checklistTotal > 0 && <span className="inline-flex items-center gap-0.5 text-ink-muted" title="Mục kiểm tra"><CheckSquare className="h-3.5 w-3.5" aria-hidden />{t.checklistDone}/{t.checklistTotal}</span>}
        {t.commentCount > 0 && <span className="inline-flex items-center gap-0.5 text-ink-muted" title="Bình luận"><MessageSquare className="h-3.5 w-3.5" aria-hidden />{t.commentCount}</span>}
      </div>
      <p className="mt-1 truncate text-xs text-ink-muted">{t.assigneeName ?? 'Chưa giao'}</p>
      {/* Single-pointer / keyboard alternative to dragging (WCAG 2.2 – 2.5.7). */}
      {targets.length > 0 && (
        <Select aria-label={`Chuyển trạng thái ${t.taskNo ?? t.title}`} value="" disabled={busy} className="mt-2 h-8 text-xs" onChange={e => e.target.value && onMove(e.target.value)}>
          <option value="">Chuyển sang…</option>
          {targets.map(s => <option key={s} value={s}>{names.get(s) ?? s}</option>)}
        </Select>
      )}
    </li>
  );
}

/**
 * Kanban of one project, one column per active status of the tenant's workflow. A move calls the same status API as the task detail:
 * the server checks the transition, the WIP limit of the column, open sub-tasks and approval, and refuses a stale card (409).
 */
export function TaskBoardView({ projectId, manager, onOpen }: { projectId: number; manager: boolean; onOpen: (id: number) => void }) {
  const qc = useQueryClient();
  const board = useQuery({ queryKey: ['work', 'board', projectId], queryFn: () => workApi.board(projectId) });
  const wf = useQuery({ queryKey: ['work', 'workflow'], queryFn: workApi.workflow, staleTime: 60_000 });
  const [dragging, setDragging] = useState<WorkTaskItem | null>(null);
  const [over, setOver] = useState<string | null>(null);
  const [moving, setMoving] = useState<number | null>(null);

  if (board.isLoading || wf.isLoading) return <div className="flex gap-3">{[0, 1, 2].map(k => <Skeleton key={k} className="h-64 w-72" />)}</div>;
  if (board.error || wf.error || !board.data || !wf.data) return <ErrorState error={board.error ?? wf.error} onRetry={() => { void board.refetch(); void wf.refetch(); }} />;
  const workflow: TaskWorkflow = wf.data;
  const names = new Map(workflow.statuses.map(s => [s.statusCode, s.statusName]));
  const targetsOf = (t: WorkTaskItem) => (canMove(t, manager) ? workflowTargets(workflow.statuses, workflow.transitions, t.statusCode)
    .filter(s => {
      const category = workflow.statuses.find(x => x.statusCode === s)?.category;
      return (manager || category !== 'CANCELLED') && (category !== 'DONE' || canClose(t, manager));
    }) : []);

  const move = async (t: WorkTaskItem, to: string) => {
    if (to === t.statusCode || !targetsOf(t).includes(to)) return;
    setMoving(t.id);
    try {
      await workApi.status(t.id, to, t.rowVersion);
      toast.success(`Đã chuyển ${t.taskNo ?? ''} sang "${names.get(to) ?? to}".`);
    } catch (e) {
      toast.error(e instanceof HttpError ? e.message : String(e));
    } finally {
      setMoving(null);
      void qc.invalidateQueries({ queryKey: ['work'] });
    }
  };

  return (
    <div className="space-y-2">
      {board.data.truncated && <Alert tone="warning">Dự án có nhiều hơn 1000 công việc – bảng chỉ hiển thị 1000 công việc đầu; dùng dạng danh sách để lọc.</Alert>}
      <div className="overflow-x-auto pb-2" role="region" aria-label="Bảng Kanban công việc theo trạng thái" tabIndex={0}>
        <div className="flex min-w-max gap-3">
          {board.data.columns.map(col => {
            const code = col.status.statusCode;
            const items = board.data.items.filter(i => i.statusCode === code);
            const droppable = !!dragging && targetsOf(dragging).includes(code);
            const full = col.status.wipLimit != null && col.count >= col.status.wipLimit;
            return (
              <section key={code} aria-label={col.status.statusName}
                onDragOver={e => { if (droppable) { e.preventDefault(); e.dataTransfer.dropEffect = 'move'; setOver(code); } }}
                onDragLeave={() => setOver(o => (o === code ? null : o))}
                onDrop={e => { e.preventDefault(); setOver(null); const t = dragging; setDragging(null); if (t && droppable) void move(t, code); }}
                className={`flex w-72 shrink-0 flex-col rounded-xl border bg-slate-50 ${over === code ? 'border-primary ring-2 ring-primary/30' : 'border-line'}`}>
                <header className="flex items-center justify-between gap-2 border-b border-line px-3 py-2">
                  <span className="flex items-center gap-2">{col.status.statusName === taskCategory[col.status.category]?.label
                    ? <LabelBadge map={taskCategory} status={col.status.category} dot />
                    : <><LabelBadge map={taskCategory} status={col.status.category} dot /><span className="text-sm font-medium">{col.status.statusName}</span></>}</span>
                  <span className={`text-xs tabular-nums ${col.overLimit ? 'font-semibold text-danger' : full ? 'text-warning' : 'text-ink-muted'}`}>
                    {col.count}{col.status.wipLimit != null ? ` / ${col.status.wipLimit}` : ''}
                    {col.overLimit && <span className="sr-only"> – vượt giới hạn WIP</span>}
                  </span>
                </header>
                {items.length === 0 ? <p className="p-3 text-sm text-ink-muted">Không có công việc.</p> : (
                  <ul className="max-h-[70vh] space-y-2 overflow-y-auto p-2" onDragEnd={() => { setDragging(null); setOver(null); }}>
                    {items.map(t => <TaskCard key={t.id} t={t} targets={targetsOf(t)} names={names} busy={moving === t.id}
                      onMove={s => void move(t, s)} onOpen={() => onOpen(t.id)} onDragStart={() => setDragging(t)} />)}
                  </ul>
                )}
              </section>
            );
          })}
        </div>
      </div>
    </div>
  );
}
