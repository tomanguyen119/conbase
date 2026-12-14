import { useEffect, useState } from 'react';
import { useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { CalendarClock, Download, Edit3, FileBarChart, FileSpreadsheet, History, Play, Plus, Share2, Sparkles, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Modal, PageLoader, Spinner, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { Can } from '../../components/Can';
import { SearchBox } from '../../components/SearchBox';
import { useListState } from '../../hooks/useListState';
import { ShareDialog } from '../../modules/analytics/ShareDialog';
import { ParameterInputs, SectionView } from '../../modules/studio/report';
import { defaultParamValues } from '../../modules/studio/format';
import { ExportDialog } from '../../modules/studio/ExportDialog';
import { useCan } from '../../hooks/usePermission';
import { HttpError } from '../../services/http';
import { studioApi } from '../../services/studioApi';
import { useCrumb } from '../../stores/breadcrumbStore';
import { P } from '../../types/permissions';
import type { ParamValue, StudioReportDetail, StudioReportListItem } from '../../types/studio';
import { fmtDateTime } from '../../utils/format';

export function StudioReportListPage() {
  const nav = useNavigate();
  const { params, update } = useListState();
  const q = useQuery({ queryKey: ['studio-reports', params], queryFn: () => studioApi.reports(params), placeholderData: keepPreviousData });
  const columns: Column<StudioReportListItem>[] = [
    { key: 'name', header: 'Báo cáo', cell: r => <div><p className="font-medium text-ink">{r.reportName}</p>{r.description && <p className="line-clamp-1 text-xs text-ink-muted">{r.description}</p>}</div> },
    { key: 'version', header: 'Phiên bản', cell: r => <Badge>v{r.currentVersion}</Badge>, hideBelow: 'md' },
    { key: 'owner', header: 'Người tạo', cell: r => (r.isOwner ? 'Tôi' : r.ownerName), hideBelow: 'lg' },
    { key: 'share', header: 'Chia sẻ', cell: r => (r.isShared ? <Badge tone="info">Toàn công ty</Badge> : r.isOwner ? <Badge>Riêng</Badge> : <Badge tone="primary">Được chia sẻ</Badge>) },
    { key: 'updated', header: 'Cập nhật', cell: r => fmtDateTime(r.updatedAt), hideBelow: 'lg' },
  ];
  return (
    <>
      <PageHeader title="Báo cáo Studio" subtitle="Báo cáo nhiều phần trên mô hình dữ liệu thống nhất. Mỗi lần mở, số liệu được tính lại theo quyền của chính người xem."
        actions={<Can perm={P.rpt.manage}>
          <Button variant="secondary" icon={<FileSpreadsheet className="h-4 w-4" />} onClick={() => nav('/studio/templates')}>Từ mẫu Excel / ảnh</Button>
          <Can perm={P.ai.use}><Button variant="secondary" icon={<Sparkles className="h-4 w-4" />} onClick={() => nav('/studio/reports/new?ai=1')}>Tạo bằng AI</Button></Can>
          <Button icon={<Plus className="h-4 w-4" />} onClick={() => nav('/studio/reports/new')}>Tạo báo cáo</Button>
        </Can>} />
      <div className="mb-3 max-w-sm"><SearchBox value={params.search ?? ''} onChange={v => update({ search: v })} placeholder="Tìm báo cáo…" /></div>
      <DataTable caption="Danh sách báo cáo Studio" columns={columns} data={q.data} loading={q.isLoading} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
        onRowClick={r => nav(`/studio/reports/${r.id}`)} onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
        empty={<EmptyState icon={<FileBarChart className="h-6 w-6" />} title="Chưa có báo cáo" description="Báo cáo bạn tạo hoặc được chia sẻ sẽ hiển thị tại đây." />}
        mobileCard={r => <div><p className="font-medium text-ink">{r.reportName}</p><p className="text-xs text-ink-muted">v{r.currentVersion} · {r.isOwner ? 'Của tôi' : r.ownerName}</p></div>} />
    </>
  );
}

function VersionsDialog({ r, open, onClose, onRestored }: { r: StudioReportDetail; open: boolean; onClose: () => void; onRestored: (x: StudioReportDetail) => void }) {
  const v = useQuery({ queryKey: ['studio-report-versions', r.id, r.version], queryFn: () => studioApi.reportVersions(r.id), enabled: open });
  const restore = useMutation({ mutationFn: (version: number) => studioApi.restoreReport(r.id, version, r.rowVersion), onSuccess: x => { toast.success(`Đã khôi phục thành phiên bản ${x.version}.`); onRestored(x); } });
  return (
    <Modal open={open} onClose={onClose} title="Lịch sử phiên bản" description="Mỗi lần lưu là một phiên bản cố định. Khôi phục tạo phiên bản mới, không xóa lịch sử.">
      {v.isLoading ? <Spinner /> : v.error ? <ErrorState error={v.error} /> : (
        <ol className="divide-y divide-line">
          {(v.data ?? []).map(x => (
            <li key={x.version} className="flex items-start justify-between gap-3 py-2 text-sm">
              <div>
                <p className="font-medium text-ink">Phiên bản {x.version} · {fmtDateTime(x.createdAt)}</p>
                <p className="text-ink-muted">{x.changeNote ?? '—'} · {x.createdByName}</p>
              </div>
              {r.canEdit && x.version !== r.version && <Button size="sm" variant="secondary" loading={restore.isPending && restore.variables === x.version} onClick={() => restore.mutate(x.version)}>Khôi phục</Button>}
              {x.version === r.version && <Badge tone="success">Hiện tại</Badge>}
            </li>
          ))}
        </ol>
      )}
      {restore.error && <Alert tone="danger" className="mt-2">{restore.error instanceof HttpError ? restore.error.message : 'Không khôi phục được.'}</Alert>}
    </Modal>
  );
}

export function StudioReportViewPage() {
  const id = Number(useParams().id);
  const nav = useNavigate();
  const qc = useQueryClient();
  const [search] = useSearchParams();
  const r = useQuery({ queryKey: ['studio-report', id], queryFn: () => studioApi.report(id) });
  const model = useQuery({ queryKey: ['studio-model'], queryFn: studioApi.model, staleTime: 60_000 });
  const [values, setValues] = useState<Record<string, ParamValue>>({});
  const [dialog, setDialog] = useState<'versions' | 'share' | 'delete' | 'export' | null>(null);
  const canManage = useCan(P.rpt.manage);
  const run = useMutation({ mutationFn: (v: Record<string, ParamValue>) => studioApi.runReport(id, v) });
  useCrumb(`/studio/reports/${id}`, r.data?.reportName);
  const report = r.data;
  const { mutate } = run;
  useEffect(() => {
    if (!report) return;
    const v = defaultParamValues(report.definition.parameters ?? []);
    // drill-through from a dashboard: ?p.CODE=value pre-fills that parameter (values are filters; rights are checked on the run)
    for (const p of report.definition.parameters ?? []) {
      const given = search.get(`p.${p.code}`);
      if (given != null) v[p.code] = p.op === 'IN' ? { values: [given] } : { value: given };
    }
    setValues(v);
    mutate(v);
  }, [report, mutate, search]);

  if (r.isLoading) return <PageLoader />;
  if (r.error) return <ErrorState error={r.error} onRetry={() => r.refetch()} />;
  const x = report!;
  const params = x.definition.parameters ?? [];
  return (
    <>
      <PageHeader title={x.reportName} subtitle={x.description ?? undefined}
        actions={<>
          <Badge>v{x.version}</Badge>
          <Button variant="secondary" icon={<History className="h-4 w-4" />} onClick={() => setDialog('versions')}>Lịch sử</Button>
          <Button variant="secondary" icon={<Download className="h-4 w-4" />} onClick={() => setDialog('export')}>Xuất tệp</Button>
          {canManage && <Button variant="secondary" icon={<CalendarClock className="h-4 w-4" />} onClick={() => nav(`/studio/schedules?report=${id}`)}>Lập lịch gửi</Button>}
          {x.isOwner && <Button variant="secondary" icon={<Share2 className="h-4 w-4" />} onClick={() => setDialog('share')}>Chia sẻ</Button>}
          {x.canEdit && <Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => nav(`/studio/reports/${id}/edit`)}>Sửa</Button>}
          {x.isOwner && <Button variant="danger" icon={<Trash2 className="h-4 w-4" />} onClick={() => setDialog('delete')}>Xóa</Button>}
        </>} />
      {params.length > 0 && (
        <Card className="mb-4">
          <CardHeader title="Tham số" />
          <CardBody className="space-y-3">
            <ParameterInputs params={params} dims={model.data?.dimensions ?? []} values={values} onChange={setValues} />
            <div className="flex justify-end"><Button icon={<Play className="h-4 w-4" />} loading={run.isPending} onClick={() => run.mutate(values)}>Chạy báo cáo</Button></div>
          </CardBody>
        </Card>
      )}
      {run.error && <Alert tone="danger" className="mb-3">{run.error instanceof HttpError ? run.error.message : 'Không chạy được báo cáo.'}</Alert>}
      {run.isPending && !run.data && <PageLoader />}
      {run.data && (
        <>
          <p className="mb-2 text-xs text-ink-muted">Số liệu tính lúc {fmtDateTime(run.data.runAt)} theo quyền của bạn{x.ownerUserId !== undefined && !x.isOwner ? ` · báo cáo của ${x.ownerName}` : ''}.</p>
          <div className="grid gap-4 lg:grid-cols-2" data-testid="studio-report">
            {run.data.sections.map(s => <SectionView key={s.id} s={s} />)}
          </div>
        </>
      )}
      <ExportDialog open={dialog === 'export'} onClose={() => setDialog(null)} reportId={id} parameters={values} canUseTemplates={canManage} />
      <VersionsDialog r={x} open={dialog === 'versions'} onClose={() => setDialog(null)} onRestored={n => { qc.setQueryData(['studio-report', id], n); setDialog(null); }} />
      <ShareDialog open={dialog === 'share'} onClose={() => setDialog(null)} shares={x.shares} what="báo cáo"
        onSave={async s => { const n = await studioApi.shareReport(id, s); qc.setQueryData(['studio-report', id], n); toast.success('Đã cập nhật chia sẻ.'); }} />
      <ConfirmDialog open={dialog === 'delete'} title="Xóa báo cáo" message={`Xóa báo cáo “${x.reportName}”? Người được chia sẻ sẽ không xem được nữa.`} confirmLabel="Xóa" tone="danger"
        onClose={() => setDialog(null)} onConfirm={async () => { await studioApi.deleteReport(id); qc.invalidateQueries({ queryKey: ['studio-reports'] }); toast.success('Đã xóa báo cáo.'); nav('/studio/reports'); }} />
    </>
  );
}
