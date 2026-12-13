import { Badge } from '../design-system';
import { projectStatus, workflowStatus } from '../utils/labels';

export const ProjectStatusBadge = ({ status }: { status: string }) => {
  const s = projectStatus[status] ?? { label: status, tone: 'neutral' as const };
  return <Badge tone={s.tone} dot>{s.label}</Badge>;
};
export const WorkflowStatusBadge = ({ status }: { status: string }) => {
  const s = workflowStatus[status] ?? { label: status, tone: 'neutral' as const };
  return <Badge tone={s.tone}>{s.label}</Badge>;
};
