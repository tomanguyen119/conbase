import { useEffect, useLayoutEffect, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Edit3, Filter, History, LayoutDashboard, LayoutTemplate, Play, Plus, Share2, Sparkles, Trash2, Users, X } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, Checkbox, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Spinner, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { Can } from '../../components/Can';
import { SearchBox } from '../../components/SearchBox';
import { useListState } from '../../hooks/useListState';
import { ShareDialog } from '../../modules/analytics/ShareDialog';
import { ParameterInputs } from '../../modules/studio/report';
import { WidgetView } from '../../modules/studio/dashboard';
import { clearCrossFilter, crossFilter, drillDown, drillUp, emptyBoardState, type BoardState } from '../../modules/studio/dashboardState';
import { defaultParamValues } from '../../modules/studio/format';
import { analyticsApi } from '../../services/analyticsApi';
import { HttpError } from '../../services/http';
import { studioApi } from '../../services/studioApi';
import { useCrumb } from '../../stores/breadcrumbStore';
import { P } from '../../types/permissions';
import type { DashboardTemplateDto, ParamValue, StudioDashboardDetail, StudioDashboardListItem } from '../../types/studio';
import { fmtDateTime } from '../../utils/format';

const errText = (e: unknown, fallback: string) => (e instanceof HttpError ? e.message : fallback);

function TemplatesDialog({ open, onClose }: { open: boolean; onClose: () => void }) {
  const nav = useNavigate();
  const qc = useQueryClient();
  const t = useQuery({ queryKey: ['studio-dashboard-templates'], queryFn: studioApi.dashboardTemplates, enabled: open });
  const [names, setNames] = useState<Record<string, string>>({});
  // D6-05: role dashboards – optionally assign the new dashboard to the template's audience role in the same step
  const [assign, setAssign] = useState<Record<string, boolean>>({});
  const create = useMutation({
    mutationFn: (x: DashboardTemplateDto) => studioApi.dashboardFromTemplate(x.code, names[x.code]?.trim() || undefined, !!assign[x.code]),
    onSuccess: r => {
      qc.invalidateQueries({ queryKey: ['studio-dashboards'] });
      toast.success(r.assignedRoleCode ? `Đã tạo dashboard từ mẫu và gán cho vai trò ${r.assignedRoleCode}.` : 'Đã tạo dashboard từ mẫu.');
      if (r.omitted.length) toast.info(`Bỏ qua ${r.omitted.length} widget bạn không có quyền xem: ${r.omitted.map(o => o.split(':')[0]).join(', ')}.`);
      for (const n of r.roleNotes ?? []) toast.info(n);
      nav(`/studio/dashboards/${r.dashboard.id}`);
    },
  });
  return (
    <Modal open={open} onClose={onClose} size="lg" title="Tạo dashboard từ mẫu theo vai trò"
      description="Mẫu chỉ chứa cấu hình chỉ số và chiều – số liệu luôn lấy từ chứng từ thực, theo quyền của người xem. Widget bạn không có quyền sẽ được bỏ ra và nêu rõ.">
      {t.isLoading ? <Spinner /> : t.error ? <ErrorState error={t.error} /> : (
        <ul className="space-y-3" aria-label="Mẫu dashboard">
          {(t.data ?? []).map(x => (
            <li key={x.code} className="rounded-lg border border-line p-3" data-testid={`template-${x.code}`}>
              <div className="flex flex-wrap items-center gap-2"><p className="font-medium text-ink">{x.name}</p><Badge tone="info">{x.audience}</Badge></div>
              <p className="text-sm text-ink-muted">{x.description}</p>
              <ul className="mt-2 flex flex-wrap gap-1.5 text-xs">
                {x.widgets.map(w => (
                  <li key={w.title} className={w.available ? 'rounded bg-slate-100 px-2 py-0.5 text-ink' : 'rounded bg-amber-50 px-2 py-0.5 text-amber-900'}
                    title={w.reason ?? undefined}>{w.title}{w.available ? '' : ' – không có quyền'}</li>
                ))}
              </ul>
              <div className="mt-2 flex flex-wrap items-end gap-2">
                <Field label={`Tên dashboard – ${x.name}`} className="min-w-0 flex-1 basis-56">
                  <Input value={names[x.code] ?? ''} placeholder={x.name} onChange={e => setNames({ ...names, [x.code]: e.target.value })} />
                </Field>
                <label className="flex items-center gap-2 pb-2 text-sm"><input type="checkbox" className="h-4 w-4 rounded border-line" checked={!!assign[x.code]}
                  onChange={e => setAssign({ ...assign, [x.code]: e.target.checked })} />Gán cho vai trò {x.audienceRoleCode}</label>
                <Button disabled={!x.widgets.some(w => w.available)} loading={create.isPending && create.variables?.code === x.code} onClick={() => create.mutate(x)}>Tạo từ mẫu này</Button>
              </div>
            </li>
          ))}
        </ul>
      )}
      {create.error && <Alert tone="danger" className="mt-2">{errText(create.error, 'Không tạo được dashboard.')}</Alert>}
    </Modal>
  );
}

export function StudioDashboardListPage() {
  const nav = useNavigate();
  const { params, update } = useListState();
  const [templates, setTemplates] = useState(false);
  const q = useQuery({ queryKey: ['studio-dashboards', params], queryFn: () => studioApi.dashboards(params), placeholderData: keepPreviousData });
  const mine = useQuery({ queryKey: ['studio-dashboards', 'roles'], queryFn: () => studioApi.dashboards({ page: 1, pageSize: 6, forMyRoles: true }) });
  const columns: Column<StudioDashboardListItem>[] = [
    { key: 'name', header: 'Dashboard', cell: r => <div><p className="font-medium text-ink">{r.dashboardName}</p>{r.description && <p className="line-clamp-1 text-xs text-ink-muted">{r.description}</p>}</div> },
    { key: 'version', header: 'Phiên bản', cell: r => <Badge>v{r.currentVersion}</Badge>, hideBelow: 'md' },
    { key: 'owner', header: 'Người tạo', cell: r => (r.isOwner ? 'Tôi' : r.ownerName), hideBelow: 'lg' },
    { key: 'share', header: 'Chia sẻ', cell: r => (r.forMyRoles ? <Badge tone="success">Cho vai trò của tôi</Badge> : r.isShared ? <Badge tone="info">Toàn công ty</Badge> : r.isOwner ? <Badge>Riêng</Badge> : <Badge tone="primary">Được chia sẻ</Badge>) },
    { key: 'updated', header: 'Cập nhật', cell: r => fmtDateTime(r.updatedAt), hideBelow: 'lg' },
  ];
  return (
    <>
      <PageHeader title="Dashboard Studio" subtitle="Bảng điều khiển có bộ lọc chung, lọc chéo và đi sâu. Mỗi lần mở, mọi widget được tính lại theo quyền của chính người xem."
        actions={<Can perm={P.rpt.dashboardManage}>
          <Can perm={P.ai.use}><Button variant="secondary" icon={<Sparkles className="h-4 w-4" />} onClick={() => nav('/studio/dashboards/new?ai=1')}>Tạo bằng AI</Button></Can>
          <Button variant="secondary" icon={<LayoutTemplate className="h-4 w-4" />} onClick={() => setTemplates(true)}>Tạo từ mẫu</Button>
          <Button icon={<Plus className="h-4 w-4" />} onClick={() => nav('/studio/dashboards/new')}>Tạo dashboard</Button>
        </Can>} />
      {(mine.data?.items.length ?? 0) > 0 && (
        <Card className="mb-4">
          <CardHeader title="Dành cho vai trò của bạn" />
          <CardBody>
            <ul className="grid gap-2 sm:grid-cols-2 lg:grid-cols-3">
              {mine.data!.items.map(d => (
                <li key={d.id}><Link to={`/studio/dashboards/${d.id}`} className="flex items-center gap-2 rounded-lg border border-line p-3 text-sm font-medium text-ink hover:bg-slate-50">
                  <LayoutDashboard className="h-4 w-4 shrink-0 text-primary" aria-hidden /><span className="min-w-0 truncate">{d.dashboardName}</span></Link></li>
              ))}
            </ul>
          </CardBody>
        </Card>
      )}
      <div className="mb-3 max-w-sm"><SearchBox value={params.search ?? ''} onChange={v => update({ search: v })} placeholder="Tìm dashboard…" /></div>
      <DataTable caption="Danh sách dashboard Studio" columns={columns} data={q.data} loading={q.isLoading} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
        onRowClick={r => nav(`/studio/dashboards/${r.id}`)} onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
        empty={<EmptyState icon={<LayoutDashboard className="h-6 w-6" />} title="Chưa có dashboard" description="Dashboard bạn tạo, được chia sẻ hoặc gán cho vai trò của bạn sẽ hiển thị tại đây." />}
        mobileCard={r => <div><p className="font-medium text-ink">{r.dashboardName}</p><p className="text-xs text-ink-muted">v{r.currentVersion} · {r.isOwner ? 'Của tôi' : r.ownerName}</p></div>} />
      <TemplatesDialog open={templates} onClose={() => setTemplates(false)} />
    </>
  );
}

function VersionsDialog({ d, open, onClose, onRestored }: { d: StudioDashboardDetail; open: boolean; onClose: () => void; onRestored: (x: StudioDashboardDetail) => void }) {
  const v = useQuery({ queryKey: ['studio-dashboard-versions', d.id, d.version], queryFn: () => studioApi.dashboardVersions(d.id), enabled: open });
  const restore = useMutation({ mutationFn: (version: number) => studioApi.restoreDashboard(d.id, version, d.rowVersion), onSuccess: x => { toast.success(`Đã khôi phục thành phiên bản ${x.version}.`); onRestored(x); } });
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
              {d.canEdit && x.version !== d.version && <Button size="sm" variant="secondary" loading={restore.isPending && restore.variables === x.version} onClick={() => restore.mutate(x.version)}>Khôi phục</Button>}
              {x.version === d.version && <Badge tone="success">Hiện tại</Badge>}
            </li>
          ))}
        </ol>
      )}
      {restore.error && <Alert tone="danger" className="mt-2">{errText(restore.error, 'Không khôi phục được.')}</Alert>}
    </Modal>
  );
}

function RolesDialog({ d, open, onClose, onSaved }: { d: StudioDashboardDetail; open: boolean; onClose: () => void; onSaved: (x: StudioDashboardDetail) => void }) {
  const roles = useQuery({ queryKey: ['share-targets', ''], queryFn: () => analyticsApi.shareTargets(), enabled: open });
  const [ids, setIds] = useState<number[]>([]);
  useLayoutEffect(() => { if (open) setIds(d.roles.map(r => r.roleId)); }, [open, d.roles]);
  const save = useMutation({ mutationFn: () => studioApi.dashboardRoles(d.id, ids), onSuccess: x => { toast.success('Đã cập nhật vai trò.'); onSaved(x); onClose(); } });
  return (
    <Modal open={open} onClose={onClose} title="Gán cho vai trò"
      description="Dashboard được đề xuất làm trang chính cho các vai trò này và được chia sẻ quyền xem. Mỗi người vẫn chỉ thấy số liệu trong phạm vi quyền của chính mình."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={save.isPending} onClick={() => save.mutate()}>Lưu vai trò</Button></>}>
      {roles.isLoading ? <Spinner /> : roles.error ? <ErrorState error={roles.error} /> : (
        <fieldset><legend className="sr-only">Vai trò</legend>
          <div className="grid gap-2 sm:grid-cols-2">
            {(roles.data?.roles ?? []).map(r => (
              <Checkbox key={r.id} label={r.name} checked={ids.includes(r.id)} onChange={v => setIds(v ? [...ids, r.id] : ids.filter(x => x !== r.id))} />
            ))}
          </div>
        </fieldset>
      )}
      {save.error && <Alert tone="danger" className="mt-2">{errText(save.error, 'Không lưu được.')}</Alert>}
    </Modal>
  );
}

export function StudioDashboardViewPage() {
  const id = Number(useParams().id);
  const nav = useNavigate();
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['studio-dashboard', id], queryFn: () => studioApi.dashboard(id) });
  const model = useQuery({ queryKey: ['studio-model'], queryFn: studioApi.model, staleTime: 60_000 });
  const [values, setValues] = useState<Record<string, ParamValue>>({});
  const [applied, setApplied] = useState<Record<string, ParamValue> | null>(null);
  const [board, setBoard] = useState<BoardState>(emptyBoardState);
  const [picked, setPicked] = useState<Record<string, number | null>>({});
  const [dialog, setDialog] = useState<'versions' | 'share' | 'roles' | 'delete' | null>(null);
  useCrumb(`/studio/dashboards/${id}`, q.data?.dashboardName);
  const d = q.data;
  useEffect(() => {
    if (!d) return;
    const v = defaultParamValues(d.definition.filters ?? []);
    setValues(v); setApplied(v); setBoard(emptyBoardState); setPicked({});
  }, [d]);
  const run = useQuery({
    queryKey: ['studio-dashboard-run', id, d?.version, applied, board],
    queryFn: () => studioApi.runDashboard(id, { filters: applied ?? {}, selections: board.selections, drill: board.drill }),
    enabled: !!d && applied != null, placeholderData: keepPreviousData, retry: false,
  });
  const change = (next: BoardState) => { setBoard(next); setPicked({}); };

  if (q.isLoading) return <PageLoader />;
  if (q.error) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const x = d!;
  const filters = x.definition.filters ?? [];
  const dims = model.data?.dimensions ?? [];
  return (
    <>
      <PageHeader title={x.dashboardName} subtitle={x.description ?? undefined}
        actions={<>
          <Badge>v{x.version}</Badge>
          <Button variant="secondary" icon={<History className="h-4 w-4" />} onClick={() => setDialog('versions')}>Lịch sử</Button>
          {x.isOwner && <Button variant="secondary" icon={<Share2 className="h-4 w-4" />} onClick={() => setDialog('share')}>Chia sẻ</Button>}
          {x.isOwner && <Button variant="secondary" icon={<Users className="h-4 w-4" />} onClick={() => setDialog('roles')}>Vai trò</Button>}
          {x.canEdit && <Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => nav(`/studio/dashboards/${id}/edit`)}>Sửa</Button>}
          {x.isOwner && <Button variant="danger" icon={<Trash2 className="h-4 w-4" />} onClick={() => setDialog('delete')}>Xóa</Button>}
        </>} />
      {filters.length > 0 && (
        <Card className="mb-4">
          <CardHeader title="Bộ lọc chung" />
          <CardBody className="space-y-3">
            <ParameterInputs params={filters} dims={dims} values={values} onChange={setValues} />
            <div className="flex justify-end"><Button icon={<Play className="h-4 w-4" />} loading={run.isFetching} onClick={() => { setApplied({ ...values }); setPicked({}); }}>Áp dụng bộ lọc</Button></div>
          </CardBody>
        </Card>
      )}
      {board.selections.length > 0 && run.data && (
        <div className="mb-3 flex flex-wrap items-center gap-2 text-sm" role="status" data-testid="cross-filters">
          <Filter className="h-4 w-4 text-primary" aria-hidden />Lọc chéo:
          {run.data.selections.map(s => (
            <span key={s.widgetId} className="inline-flex items-center gap-1 rounded-full bg-primary/10 px-3 py-1 text-primary">
              {s.dimensionLabel} = {s.label ?? s.key ?? '(trống)'}
              <button type="button" aria-label={`Bỏ lọc ${s.dimensionLabel}`} className="rounded-full p-0.5 hover:bg-primary/20" onClick={() => change(clearCrossFilter(board, s.widgetId))}><X className="h-3.5 w-3.5" /></button>
            </span>
          ))}
          <Button size="sm" variant="ghost" onClick={() => change({ ...board, selections: [] })}>Bỏ tất cả</Button>
        </div>
      )}
      {run.error && <Alert tone="danger" className="mb-3">{errText(run.error, 'Không chạy được dashboard.')}</Alert>}
      {run.isLoading && <PageLoader />}
      {run.data && (
        <>
          <p className="mb-2 text-xs text-ink-muted">Số liệu tính lúc {fmtDateTime(run.data.runAt)} theo quyền của bạn{!x.isOwner ? ` · dashboard của ${x.ownerName}` : ''}.</p>
          <div className={`grid gap-4 lg:grid-cols-12 ${run.isFetching ? 'opacity-70' : ''}`} data-testid="studio-dashboard" aria-busy={run.isFetching}>
            {run.data.widgets.map(w => (
              <WidgetView key={w.id} w={w} dims={dims} selection={run.data.selections.find(s => s.widgetId === w.id)}
                actions={{
                  picked: picked[w.id] ?? null,
                  onPick: i => setPicked({ ...picked, [w.id]: i }),
                  onCrossFilter: p => change(crossFilter(board, w.id, p)),
                  onClearSelection: () => change(clearCrossFilter(board, w.id)),
                  onDrill: p => change(drillDown(board, w.id, p)),
                  onUp: () => change(drillUp(board, w.id)),
                  onDrillThrough: p => w.drillThrough && p.key != null && nav(`/studio/reports/${w.drillThrough.reportId}?${new URLSearchParams({ [`p.${w.drillThrough.parameter}`]: p.key })}`),
                }} />
            ))}
          </div>
        </>
      )}
      <VersionsDialog d={x} open={dialog === 'versions'} onClose={() => setDialog(null)} onRestored={n => { qc.setQueryData(['studio-dashboard', id], n); setDialog(null); }} />
      <RolesDialog d={x} open={dialog === 'roles'} onClose={() => setDialog(null)} onSaved={n => qc.setQueryData(['studio-dashboard', id], n)} />
      <ShareDialog open={dialog === 'share'} onClose={() => setDialog(null)} shares={x.shares} what="dashboard"
        onSave={async s => { const n = await studioApi.shareDashboard(id, s); qc.setQueryData(['studio-dashboard', id], n); toast.success('Đã cập nhật chia sẻ.'); }} />
      <ConfirmDialog open={dialog === 'delete'} title="Xóa dashboard" message={`Xóa dashboard “${x.dashboardName}”? Người được chia sẻ và các vai trò được gán sẽ không xem được nữa.`} confirmLabel="Xóa" tone="danger"
        onClose={() => setDialog(null)} onConfirm={async () => { await studioApi.deleteDashboard(id); qc.invalidateQueries({ queryKey: ['studio-dashboards'] }); toast.success('Đã xóa dashboard.'); nav('/studio/dashboards'); }} />
    </>
  );
}
