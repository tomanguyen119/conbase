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
/** Badge for any enum that has a { label, tone } map in utils/labels. */
export const LabelBadge = ({ map, status, dot }: { map: Record<string, { label: string; tone: import('../design-system/Badge').Tone }>; status: string; dot?: boolean }) => {
  const s = map[status] ?? { label: status, tone: 'neutral' as const };
  return <Badge tone={s.tone} dot={dot}>{s.label}</Badge>;
};
