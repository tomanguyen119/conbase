import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { Plus } from 'lucide-react';
import { Button, Card, CardHeader, EmptyState, ErrorState, Skeleton } from '../../design-system';
import { useCan } from '../../hooks/usePermission';
import { rfqApi } from '../../services/commercialApi';
import { P } from '../../types/permissions';
import { fmtDateTime } from '../../utils/format';
import { RfqFormDialog } from '../../pages/rfqs/RfqFormDialog';
import { RfqStatusBadge } from '../../pages/rfqs/RfqListPage';

/** RFQs of one project (data scope is enforced by the API). */
export function ProjectRfqCard({ projectId, canCreate }: { projectId: number; canCreate: boolean }) {
  const nav = useNavigate();
  const canManage = useCan(P.rfq.manage);
  const params = { projectId, pageSize: 50 };
  const q = useQuery({ queryKey: ['rfqs', params], queryFn: () => rfqApi.list(params) });
  const [open, setOpen] = useState(false);
  return (
    <Card>
      <CardHeader title="Yêu cầu báo giá" subtitle="Giá được niêm phong đến khi mở thầu."
        actions={canManage && canCreate && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Tạo yêu cầu</Button>} />
      {q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : q.isLoading ? <div className="space-y-2 p-4"><Skeleton className="h-4 w-2/3" /><Skeleton className="h-4 w-1/2" /></div>
        : !q.data?.items.length ? <EmptyState title="Chưa có yêu cầu báo giá" /> : (
          <ul className="divide-y divide-line">{q.data.items.map(r => (
            <li key={r.id}><button type="button" onClick={() => nav(`/rfqs/${r.id}`)} className="flex w-full flex-wrap items-center gap-3 px-4 py-3 text-left hover:bg-slate-50">
              <div className="min-w-0 flex-1"><p className="truncate text-sm font-medium">{r.title}</p><p className="text-xs text-ink-muted">{r.rfqNo} · hạn {fmtDateTime(r.deadlineAt)} · {r.submitted}/{r.invited} NCC đã báo giá</p></div>
              <RfqStatusBadge status={r.status} />
            </button></li>))}</ul>
        )}
      <RfqFormDialog open={open} onClose={() => setOpen(false)} projectId={projectId} onSaved={r => nav(`/rfqs/${r.id}`)} />
    </Card>
  );
}
