import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { Plus } from 'lucide-react';
import { Button } from '../../design-system';
import { useCan } from '../../hooks/usePermission';
import { P } from '../../types/permissions';
import { TaskBoardView } from './TaskBoardView';
import { TaskDetailDialog } from './TaskDetailDialog';
import { TaskFormDialog } from './TaskFormDialog';

/** "Công việc" tab of a project: the project's Kanban, with the same task detail as Work Management. */
export function ProjectTasksTab({ projectId, projectLabel, editable }: { projectId: number; projectLabel: string; editable: boolean }) {
  const qc = useQueryClient();
  const canManage = useCan(P.work.manage);
  const [taskId, setTaskId] = useState<number | null>(null);
  const [creating, setCreating] = useState(false);
  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <Link to={`/work-management?view=list&project=${projectId}`} className="text-sm text-primary hover:underline">Mở trong Quản lý công việc</Link>
        {canManage && editable && <Button icon={<Plus className="h-4 w-4" />} onClick={() => setCreating(true)}>Thêm công việc</Button>}
      </div>
      <TaskBoardView projectId={projectId} manager={canManage} onOpen={setTaskId} />
      <TaskDetailDialog taskId={taskId} onClose={() => setTaskId(null)} />
      <TaskFormDialog open={creating} onClose={() => setCreating(false)} projectId={projectId} projectLabel={projectLabel}
        onSaved={t => { void qc.invalidateQueries({ queryKey: ['work'] }); setTaskId(t.task.id); }} />
    </div>
  );
}
