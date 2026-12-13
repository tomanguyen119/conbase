import type { ReactNode } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Card, CardBody, CardHeader, EmptyState, ErrorState, PageLoader } from '../../design-system';
import { InstanceTimeline } from '../workflow/InstanceTimeline';
import { workflowApi } from '../../services/api';
import { boqApi } from '../../services/commercialApi';
import type { BoqItemDto } from '../../types/commercial';

export function Info({ label, children }: { label: string; children: ReactNode }) {
  return <div><dt className="text-sm text-ink-muted">{label}</dt><dd className="mt-0.5 text-sm font-medium text-ink">{children ?? '—'}</dd></div>;
}

/** Approval route + history of a document (by its workflow type and id). */
export function ApprovalCard({ type, id, title = 'Phê duyệt' }: { type: string; id: number; title?: string }) {
  const q = useQuery({ queryKey: ['wf-doc', type, id], queryFn: () => workflowApi.forDocument(type, id) });
  return (
    <Card>
      <CardHeader title={title} />
      <CardBody>{q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} />
        : q.data ? <InstanceTimeline instance={q.data} /> : <EmptyState title="Chưa trình duyệt" />}</CardBody>
    </Card>
  );
}

export interface BoqPick extends BoqItemDto { boqId: number; boqNo: string }
/** Work items (non-section) of the project's approved/locked BOQs – the only items purchasing, packages and contracts may reference. */
export function useApprovedBoqItems(projectId: number | null | undefined) {
  return useQuery({
    queryKey: ['approved-boq-items', projectId], enabled: !!projectId, staleTime: 60_000,
    queryFn: async (): Promise<BoqPick[]> => {
      const list = await boqApi.list({ projectId: projectId!, pageSize: 100 });
      const approved = list.items.filter(b => b.status === 'APPROVED' || b.status === 'LOCKED');
      const details = await Promise.all(approved.map(b => boqApi.get(b.id)));
      return details.flatMap(d => d.items.filter(i => i.itemType !== 'SECTION').map(i => ({ ...i, boqId: d.id, boqNo: d.boqNo })));
    },
  });
}

export const today = () => new Date(Date.now() - new Date().getTimezoneOffset() * 60_000).toISOString().slice(0, 10);
