import { useEffect, useLayoutEffect, useMemo, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { ArrowDown, ArrowUp, Edit3, LayoutGrid, Lock, MoreHorizontal, Plus, RefreshCw, Share2, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, Checkbox, EmptyState, ErrorState, Field, IconButton, Input, Modal, PageLoader, Select, Skeleton, Textarea, cx, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { Can } from '../../components/Can';
import { useCan } from '../../hooks/usePermission';
import { useDebounce } from '../../hooks/useDebounce';
import { QueryDesigner } from '../../modules/analytics/QueryDesigner';
import { ResultView } from '../../modules/analytics/ResultView';
import { ShareDialog } from '../../modules/analytics/ShareDialog';
import { specProblems, visualLabel } from '../../modules/analytics/spec';
import { HttpError } from '../../services/http';
import { analyticsApi, boardApi } from '../../services/analyticsApi';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { BoardDetail, QuerySpec, WidgetDto } from '../../types/analytics';
import { P } from '../../types/permissions';
import { fmtDateTime, parseNumber } from '../../utils/format';
import { pack, starterSpec, useSources } from '../../modules/analytics/hooks';

const WIDGET_TYPES = ['KPI', 'BAR', 'LINE', 'AREA', 'PIE', 'DONUT', 'TABLE', 'PROGRESS'];
const ROW_PX = 84;
const span: Record<number, string> = {
  1: 'lg:col-span-1', 2: 'lg:col-span-2', 3: 'lg:col-span-3', 4: 'lg:col-span-4', 5: 'lg:col-span-5', 6: 'lg:col-span-6',
  7: 'lg:col-span-7', 8: 'lg:col-span-8', 9: 'lg:col-span-9', 10: 'lg:col-span-10', 11: 'lg:col-span-11', 12: 'lg:col-span-12',
};
const ordered = (ws: WidgetDto[]) => [...ws].sort((a, b) => a.posY - b.posY || a.posX - b.posX || a.id - b.id);


function BoardFormDialog({ open, onClose, board }: { open: boolean; onClose: () => void; board?: BoardDetail }) {
  const nav = useNavigate();
  const qc = useQueryClient();
  const [f, setF] = useState({ name: '', description: '', shared: false });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (open) { setErr(undefined); setF({ name: board?.dashboardName ?? '', description: board?.description ?? '', shared: board?.isShared ?? false }); }
  }, [open, board]);
  const save = async () => {
    if (!f.name.trim()) return setErr('Nhập tên bảng điều khiển.');
    setBusy(true); setErr(undefined);
    try {
      const body = { dashboardName: f.name.trim(), description: f.description.trim() || null, isShared: f.shared };
      const b = board ? await boardApi.update(board.id, { ...body, rowVersion: board.rowVersion }) : await boardApi.create(body);
      qc.setQueryData(['board', b.id], b);
      void qc.invalidateQueries({ queryKey: ['boards'] });
      toast.success(board ? 'Đã cập nhật.' : 'Đã tạo bảng điều khiển.');
      onClose();
      if (!board) nav(`/dashboards/${b.id}`);
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title={board ? 'Sửa bảng điều khiển' : 'Tạo bảng điều khiển'}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="space-y-4">
        <Field label="Tên" required><Input value={f.name} maxLength={255} onChange={e => setF({ ...f, name: e.target.value })} /></Field>
        <Field label="Mô tả"><Textarea value={f.description} rows={2} maxLength={2000} onChange={e => setF({ ...f, description: e.target.value })} /></Field>
        {(!board || board.isOwner) && <Checkbox label="Chia sẻ cho toàn công ty" checked={f.shared} onChange={v => setF({ ...f, shared: v })} />}
      </div>
    </Modal>
  );
}

export function DashboardListPage() {
  const nav = useNavigate();
  const [creating, setCreating] = useState(false);
  const q = useQuery({ queryKey: ['boards'], queryFn: () => boardApi.list({ pageSize: 100 }) });
  return (
    <>
      <PageHeader title="Bảng điều khiển động" subtitle="Ghép các chỉ số và biểu đồ từ danh mục nguồn dữ liệu. Mỗi widget chỉ hiện số liệu trong phạm vi quyền của người xem."
        actions={<Can perm={P.rpt.dashboardManage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => setCreating(true)}>Tạo bảng</Button></Can>} />
      {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : q.data!.items.length === 0
        ? <Card><EmptyState icon={<LayoutGrid className="h-6 w-6" />} title="Chưa có bảng điều khiển" description="Bảng bạn tạo hoặc được chia sẻ sẽ hiển thị tại đây." /></Card>
        : (
          <div className="grid gap-3 md:grid-cols-2 xl:grid-cols-3">
            {q.data!.items.map(b => (
              <button key={b.id} type="button" onClick={() => nav(`/dashboards/${b.id}`)} className="text-left">
                <Card className="h-full p-4 transition-shadow hover:shadow-pop">
                  <div className="flex items-start justify-between gap-2">
                    <p className="font-semibold text-ink">{b.dashboardName}</p>
                    {b.isShared ? <Badge tone="info">Toàn công ty</Badge> : !b.isOwner && <Badge tone="primary">Được chia sẻ</Badge>}
                  </div>
                  {b.description && <p className="mt-1 line-clamp-2 text-sm text-ink-muted">{b.description}</p>}
                  <p className="mt-3 text-xs text-ink-muted">{b.widgetCount} widget · {b.isOwner ? 'Của tôi' : b.ownerName} · {fmtDateTime(b.updatedAt)}</p>
                </Card>
              </button>
            ))}
          </div>
        )}
      <BoardFormDialog open={creating} onClose={() => setCreating(false)} />
    </>
  );
}

function WidgetDialog({ open, onClose, board, widget }: { open: boolean; onClose: () => void; board: BoardDetail; widget?: WidgetDto }) {
  const qc = useQueryClient();
  const sources = useSources();
  const [title, setTitle] = useState('');
  const [type, setType] = useState('BAR');
  const [width, setWidth] = useState(6);
  const [height, setHeight] = useState(4);
  const [target, setTarget] = useState('');
  const [sourceCode, setSourceCode] = useState('');
  const [spec, setSpec] = useState<QuerySpec>({ columns: [] });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (!open) return;
    setErr(undefined);
    setTitle(widget?.title ?? ''); setType(widget?.widgetType ?? 'BAR'); setWidth(widget?.width ?? 6); setHeight(widget?.height ?? 4);
    setTarget(widget?.visual?.target != null ? String(widget.visual.target) : ''); setSourceCode(widget?.sourceCode ?? '');
    setSpec(widget ? { ...widget.query, filters: widget.query.filters ?? [], sort: widget.query.sort ?? [] } : { columns: [] });
  }, [open, widget]);
  const source = sources.data?.find(s => s.sourceCode === sourceCode);
  const problems = specProblems(source, spec);
  const debounced = useDebounce({ sourceCode, spec }, 500);
  const preview = useQuery({
    queryKey: ['rpt-preview', debounced], queryFn: () => analyticsApi.query(debounced.sourceCode, { ...debounced.spec, limit: Math.min(debounced.spec.limit ?? 200, 200) }),
    enabled: open && !!debounced.sourceCode && specProblems(sources.data?.find(s => s.sourceCode === debounced.sourceCode), debounced.spec).length === 0,
    placeholderData: keepPreviousData, retry: false,
  });
  const visual = { type, target: type === 'PROGRESS' ? parseNumber(target) : null };
  const save = async () => {
    if (!title.trim()) return setErr('Nhập tiêu đề widget.');
    if (problems.length) return setErr(problems[0]);
    setBusy(true); setErr(undefined);
    const body = { title: title.trim(), widgetType: type, sourceCode, query: spec, visual, width, height, posX: widget?.posX ?? null, posY: widget?.posY ?? null };
    try {
      const b = widget ? await boardApi.updateWidget(board.id, widget.id, body) : await boardApi.addWidget(board.id, body);
      qc.setQueryData(['board', board.id], b);
      void qc.invalidateQueries({ queryKey: ['widget-data', board.id] });
      toast.success(widget ? 'Đã cập nhật widget.' : 'Đã thêm widget.');
      onClose();
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="xl" title={widget ? `Sửa widget “${widget.title}”` : 'Thêm widget'}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu widget</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-5 lg:grid-cols-2">
        <div className="space-y-4">
          <Field label="Tiêu đề" required><Input value={title} maxLength={255} onChange={e => setTitle(e.target.value)} /></Field>
          <div className="grid grid-cols-3 gap-3">
            <Field label="Kiểu"><Select value={type} onChange={e => setType(e.target.value)}>{WIDGET_TYPES.map(t => <option key={t} value={t}>{visualLabel[t]}</option>)}</Select></Field>
            <Field label="Rộng (cột)"><Select value={width} onChange={e => setWidth(+e.target.value)}>{[3, 4, 6, 8, 12].map(n => <option key={n} value={n}>{n}/12</option>)}</Select></Field>
            <Field label="Cao (hàng)"><Select value={height} onChange={e => setHeight(+e.target.value)}>{[2, 3, 4, 5, 6, 8].map(n => <option key={n} value={n}>{n}</option>)}</Select></Field>
          </div>
          {type === 'PROGRESS' && <Field label="Mục tiêu" required><Input inputMode="decimal" value={target} onChange={e => setTarget(e.target.value)} /></Field>}
          {sources.isLoading ? <Skeleton className="h-40" /> : sources.error ? <ErrorState error={sources.error} /> : (
            <QueryDesigner sources={sources.data ?? []} sourceCode={sourceCode} spec={spec} lockSource={false}
              onSource={c => { setSourceCode(c); setSpec(starterSpec(sources.data?.find(s => s.sourceCode === c))); }} onChange={setSpec} />
          )}
          <p className="text-xs text-ink-muted">KPI và Tiến độ cần đúng một cột tổng hợp; biểu đồ cần một cột nhóm và ít nhất một cột tổng hợp.</p>
        </div>
        <div>
          <p className="mb-2 text-sm font-medium text-ink">Xem trước</p>
          <div className="rounded-lg p-3 ring-1 ring-line">
            {problems.length > 0 ? <Alert tone="info">{problems[0]}</Alert>
              : preview.error ? <Alert tone="danger">{preview.error instanceof HttpError ? preview.error.message : 'Không chạy được truy vấn.'}</Alert>
                : preview.data ? <ResultView result={preview.data} visual={visual} height={240} compact /> : <Skeleton className="h-40" />}
          </div>
        </div>
      </div>
    </Modal>
  );
}

function WidgetCard({ board, w, editing, index, count, onEdit, onRemove, onMove }: {
  board: BoardDetail; w: WidgetDto; editing: boolean; index: number; count: number; onEdit: () => void; onRemove: () => void; onMove: (d: -1 | 1) => void;
}) {
  const data = useQuery({ queryKey: ['widget-data', board.id, w.id, w.query, w.widgetType], queryFn: () => boardApi.data(board.id, w.id), enabled: w.accessible, retry: false, staleTime: 60_000 });
  const height = Math.max(2, w.height) * ROW_PX;
  return (
    <Card className={cx('flex flex-col p-4', span[w.width] ?? 'lg:col-span-6', w.width <= 4 ? 'md:col-span-1' : 'md:col-span-2', 'md:min-h-[var(--wh)]')}
      style={{ '--wh': `${height}px` } as React.CSSProperties}>
      <div className="mb-2 flex items-start justify-between gap-2">
        <div className="min-w-0"><h2 className="truncate text-sm font-semibold text-ink">{w.title}</h2><p className="text-xs text-ink-muted">{w.sourceName}</p></div>
        {editing && (
          <div className="flex shrink-0 items-center">
            <IconButton label={`Đưa “${w.title}” lên trước`} disabled={index === 0} onClick={() => onMove(-1)} className="h-8 w-8 disabled:opacity-30"><ArrowUp className="h-4 w-4" /></IconButton>
            <IconButton label={`Đưa “${w.title}” ra sau`} disabled={index === count - 1} onClick={() => onMove(1)} className="h-8 w-8 disabled:opacity-30"><ArrowDown className="h-4 w-4" /></IconButton>
            <IconButton label={`Sửa “${w.title}”`} onClick={onEdit} className="h-8 w-8"><Edit3 className="h-4 w-4" /></IconButton>
            <IconButton label={`Xóa “${w.title}”`} onClick={onRemove} className="h-8 w-8"><Trash2 className="h-4 w-4" /></IconButton>
          </div>
        )}
      </div>
      <div className="min-h-0 flex-1">
        {!w.accessible || data.data?.denied
          ? <div className="flex h-full flex-col items-center justify-center gap-1 py-6 text-center text-sm text-ink-muted"><Lock className="h-5 w-5" aria-hidden />Bạn không có quyền xem dữ liệu “{w.sourceName}”.</div>
          : data.isLoading ? <Skeleton className="h-full min-h-[120px]" />
            : data.error ? <ErrorState error={data.error} onRetry={() => data.refetch()} />
              : data.data?.result && <ResultView result={data.data.result} visual={w.visual ?? { type: w.widgetType }} height={Math.max(140, height - 110)} compact />}
      </div>
    </Card>
  );
}

export function DashboardViewPage() {
  const id = Number(useParams().id);
  const nav = useNavigate();
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['board', id], queryFn: () => boardApi.get(id) });
  const b = q.data;
  useCrumb(`/dashboards/${id}`, b?.dashboardName);
  const canManage = useCan(P.rpt.dashboardManage);
  const [editing, setEditing] = useState(false);
  const [widgetDialog, setWidgetDialog] = useState<{ open: boolean; widget?: WidgetDto }>({ open: false });
  const [removing, setRemoving] = useState<WidgetDto>();
  const [sharing, setSharing] = useState(false);
  const [settings, setSettings] = useState(false);
  const [deleting, setDeleting] = useState(false);
  const widgets = useMemo(() => ordered(b?.widgets ?? []), [b?.widgets]);
  useEffect(() => { if (b && !b.canEdit) setEditing(false); }, [b]);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !b) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;

  const move = async (i: number, d: -1 | 1) => {
    const next = [...widgets];
    [next[i], next[i + d]] = [next[i + d], next[i]];
    try { qc.setQueryData(['board', id], await boardApi.layout(id, pack(next))); }
    catch (e) { toast.error(e); }
  };
  return (
    <>
      <PageHeader title={b.dashboardName} subtitle={b.description ?? undefined}
        meta={<>{b.isShared ? <Badge tone="info">Toàn công ty</Badge> : !b.isOwner && <Badge tone="primary">Được chia sẻ bởi {b.ownerName}</Badge>}</>}
        actions={<>
          <Button variant="secondary" icon={<RefreshCw className="h-4 w-4" />} onClick={() => qc.invalidateQueries({ queryKey: ['widget-data', id] })}>Làm mới</Button>
          {b.canEdit && canManage && (editing
            ? <><Button variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setWidgetDialog({ open: true })}>Thêm widget</Button><Button onClick={() => setEditing(false)}>Xong</Button></>
            : <Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setEditing(true)}>Sắp xếp & sửa</Button>)}
          {b.isOwner && <Button variant="secondary" icon={<Share2 className="h-4 w-4" />} onClick={() => setSharing(true)}>Chia sẻ</Button>}
          {b.canEdit && canManage && <IconButton label="Cài đặt bảng điều khiển" onClick={() => setSettings(true)}><MoreHorizontal className="h-5 w-5" /></IconButton>}
        </>} />
      {widgets.length === 0 ? (
        <Card><EmptyState icon={<LayoutGrid className="h-6 w-6" />} title="Chưa có widget"
          description={b.canEdit && canManage ? 'Thêm chỉ số hoặc biểu đồ đầu tiên.' : 'Chủ bảng chưa thêm widget nào.'}
          action={b.canEdit && canManage ? <Button icon={<Plus className="h-4 w-4" />} onClick={() => { setEditing(true); setWidgetDialog({ open: true }); }}>Thêm widget</Button> : undefined} /></Card>
      ) : (
        <div className="grid grid-cols-1 gap-4 md:grid-cols-2 lg:grid-cols-12">
          {widgets.map((w, i) => (
            <WidgetCard key={w.id} board={b} w={w} editing={editing} index={i} count={widgets.length}
              onEdit={() => setWidgetDialog({ open: true, widget: w })} onRemove={() => setRemoving(w)} onMove={d => move(i, d)} />
          ))}
        </div>
      )}
      <WidgetDialog open={widgetDialog.open} widget={widgetDialog.widget} board={b} onClose={() => setWidgetDialog({ open: false })} />
      <BoardFormDialog open={settings} onClose={() => setSettings(false)} board={b} />
      <ShareDialog open={sharing} onClose={() => setSharing(false)} shares={b.shares} what="bảng điều khiển"
        onSave={async s => { qc.setQueryData(['board', id], await boardApi.share(id, s)); toast.success('Đã cập nhật chia sẻ.'); }} />
      <ConfirmDialog open={!!removing} onClose={() => setRemoving(undefined)} title="Xóa widget" tone="danger" confirmLabel="Xóa"
        message={`Xóa widget “${removing?.title ?? ''}” khỏi bảng điều khiển?`}
        onConfirm={async () => { qc.setQueryData(['board', id], await boardApi.removeWidget(id, removing!.id)); toast.success('Đã xóa widget.'); }} />
      {b.isOwner && b.canEdit && canManage && (
        <p className="mt-6 text-right"><Button variant="ghost" size="sm" icon={<Trash2 className="h-4 w-4" />} onClick={() => setDeleting(true)}>Xóa bảng điều khiển</Button></p>
      )}
      <ConfirmDialog open={deleting} onClose={() => setDeleting(false)} title="Xóa bảng điều khiển" tone="danger" confirmLabel="Xóa"
        message="Bảng và các widget sẽ bị gỡ khỏi danh sách của bạn và người được chia sẻ. Dữ liệu nghiệp vụ không bị ảnh hưởng."
        onConfirm={async () => { await boardApi.remove(id); toast.success('Đã xóa.'); void qc.invalidateQueries({ queryKey: ['boards'] }); nav('/dashboards'); }} />
    </>
  );
}
