import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Plus, RefreshCw } from 'lucide-react';
import { Button, Card, CardHeader, ErrorState, PageLoader, Select, toast } from '../../design-system';
import { useCan } from '../../hooks/usePermission';
import { carbonApi } from '../../services/carbonApi';
import type { ActivityDetail, ActivityDto } from '../../types/carbon';
import { P } from '../../types/permissions';
import { ActivityDetailDialog, ActivityDialog, ActivityTable, DashboardView } from './CarbonViews';
import { calcStatusLabel } from './labels';

/** Project tab: carbon dashboard of the project, its activity data (taken from ERP documents or entered with evidence) and the calculation history. */
export function ProjectCarbonTab({ projectId }: { projectId: number }) {
  const qc = useQueryClient();
  const canManage = useCan(P.esg.activityManage);
  const canVerify = useCan(P.esg.dataVerify);
  const [status, setStatus] = useState('');
  const [page, setPage] = useState(1);
  const [create, setCreate] = useState(false);
  const [detail, setDetail] = useState<ActivityDetail | null>(null);
  const [edit, setEdit] = useState<ActivityDto | null>(null);
  const [syncing, setSyncing] = useState(false);
  const dash = useQuery({ queryKey: ['esg-project-dashboard', projectId], queryFn: () => carbonApi.projectDashboard(projectId) });
  const list = useQuery({ queryKey: ['esg-activities', projectId, status, page], queryFn: () => carbonApi.activities(projectId, { calcStatus: status || undefined, page, pageSize: 50 }) });
  const cat = useQuery({ queryKey: ['esg-catalog'], queryFn: carbonApi.catalog, staleTime: 5 * 60_000 });
  const refresh = () => { qc.invalidateQueries({ queryKey: ['esg-project-dashboard', projectId] }); qc.invalidateQueries({ queryKey: ['esg-activities', projectId] }); };
  const open = async (a: ActivityDto) => { try { setDetail(await carbonApi.activity(a.id)); } catch (err) { toast.error(err); } };
  const sync = async () => {
    setSyncing(true);
    try {
      const r = await carbonApi.sync(projectId);
      toast.success(`Đồng bộ xong: thêm ${r.added}, cập nhật ${r.updated}, hủy ${r.voided}; ${r.calculated} bản ghi đã tính, ${r.notCalculated} chưa tính được.`);
      refresh();
    } catch (err) { toast.error(err); } finally { setSyncing(false); }
  };
  if (dash.isLoading) return <PageLoader />;
  if (dash.error || !dash.data) return <ErrorState error={dash.error} onRetry={() => dash.refetch()} />;
  const total = list.data?.total ?? 0;
  return (
    <div className="space-y-4" data-testid="project-carbon">
      <DashboardView d={dash.data} />
      <Card>
        <CardHeader title="Dữ liệu hoạt động" subtitle="Vật liệu từ phiếu xuất/trả kho đã ghi sổ, nhiên liệu từ nhật ký thiết bị; điện, nước, vận chuyển, chất thải, thầu phụ nhập kèm chứng từ."
          actions={<>
            <Link to="/sustainability" className="text-sm text-primary hover:underline">Hệ số & báo cáo</Link>
            {canManage && <Button size="sm" variant="secondary" icon={<RefreshCw className="h-4 w-4" />} loading={syncing} onClick={sync}>Đồng bộ chứng từ</Button>}
            {canManage && cat.data && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setCreate(true)}>Nhập dữ liệu</Button>}
          </>} />
        <div className="flex flex-wrap items-end gap-3 px-4 pb-3 sm:px-5">
          <label className="text-sm">
            <span className="mb-1 block text-ink-muted">Trạng thái tính</span>
            <Select aria-label="Lọc theo trạng thái tính" value={status} onChange={e => { setStatus(e.target.value); setPage(1); }}>
              <option value="">Tất cả</option>
              {Object.entries(calcStatusLabel).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
            </Select>
          </label>
          <span className="text-sm text-ink-muted">{total} bản ghi</span>
        </div>
        {list.isLoading ? <PageLoader /> : list.error || !list.data ? <ErrorState error={list.error} onRetry={() => list.refetch()} /> : (
          <ActivityTable items={list.data.items} onOpen={open} />)}
        {total > 50 && (
          <div className="flex justify-end gap-2 px-4 py-3">
            <Button size="sm" variant="secondary" disabled={page <= 1} onClick={() => setPage(p => p - 1)}>Trước</Button>
            <Button size="sm" variant="secondary" disabled={page * 50 >= total} onClick={() => setPage(p => p + 1)}>Sau</Button>
          </div>)}
      </Card>
      {create && cat.data && <ActivityDialog open onClose={() => setCreate(false)} projectId={projectId} catalog={cat.data} onSaved={refresh} />}
      {edit && cat.data && <ActivityDialog open onClose={() => setEdit(null)} projectId={projectId} catalog={cat.data} edit={edit} onSaved={d => { refresh(); setDetail(d); }} />}
      {detail && !edit && <ActivityDetailDialog detail={detail} onClose={() => setDetail(null)} canManage={canManage} canVerify={canVerify}
        onEdit={() => setEdit(detail.activity)} onChanged={d => { setDetail(d); refresh(); }} />}
    </div>
  );
}
