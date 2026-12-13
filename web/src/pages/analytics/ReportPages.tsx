import { useEffect, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Download, Edit3, FileBarChart, Lock, Plus, Save, Share2, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, Checkbox, EmptyState, ErrorState, Field, Input, PageLoader, Select, Spinner, Textarea, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { Can } from '../../components/Can';
import { SearchBox } from '../../components/SearchBox';
import { useListState } from '../../hooks/useListState';
import { useDebounce } from '../../hooks/useDebounce';
import { QueryDesigner } from '../../modules/analytics/QueryDesigner';
import { ResultView } from '../../modules/analytics/ResultView';
import { ShareDialog } from '../../modules/analytics/ShareDialog';
import { VISUALS, specProblems, visualLabel } from '../../modules/analytics/spec';
import { starterSpec, useSources } from '../../modules/analytics/hooks';
import { HttpError } from '../../services/http';
import { analyticsApi, reportApi } from '../../services/analyticsApi';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { QuerySpec, ReportListItem, ReportVisual } from '../../types/analytics';
import { P } from '../../types/permissions';
import { fmtDateTime, parseNumber } from '../../utils/format';

export function ReportListPage() {
  const nav = useNavigate();
  const { params, update } = useListState();
  const q = useQuery({ queryKey: ['reports', params], queryFn: () => reportApi.list(params), placeholderData: keepPreviousData });
  const columns: Column<ReportListItem>[] = [
    { key: 'name', header: 'Báo cáo', cell: r => <div><p className="font-medium text-ink">{r.reportName}</p>{r.description && <p className="line-clamp-1 text-xs text-ink-muted">{r.description}</p>}</div> },
    { key: 'source', header: 'Nguồn dữ liệu', cell: r => r.sourceName, hideBelow: 'md' },
    { key: 'owner', header: 'Người tạo', cell: r => r.isOwner ? 'Tôi' : r.ownerName, hideBelow: 'lg' },
    { key: 'share', header: 'Chia sẻ', cell: r => r.isShared ? <Badge tone="info">Toàn công ty</Badge> : r.isOwner ? <Badge>Riêng</Badge> : <Badge tone="primary">Được chia sẻ</Badge> },
    { key: 'updated', header: 'Cập nhật', cell: r => fmtDateTime(r.updatedAt), hideBelow: 'lg' },
  ];
  return (
    <>
      <PageHeader title="Báo cáo" subtitle="Báo cáo dựng từ danh mục nguồn dữ liệu đã kiểm duyệt – không có truy vấn SQL tự do. Mỗi người chỉ thấy số liệu trong phạm vi quyền của mình."
        actions={<Can perm={P.rpt.manage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => nav('/reports/new')}>Tạo báo cáo</Button></Can>} />
      <div className="mb-3 max-w-sm"><SearchBox value={params.search ?? ''} onChange={v => update({ search: v })} placeholder="Tìm báo cáo…" /></div>
      <DataTable caption="Danh sách báo cáo" columns={columns} data={q.data} loading={q.isLoading} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
        onRowClick={r => nav(`/reports/${r.id}`)} onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
        empty={<EmptyState icon={<FileBarChart className="h-6 w-6" />} title="Chưa có báo cáo" description="Báo cáo bạn tạo hoặc được chia sẻ sẽ hiển thị tại đây." />}
        mobileCard={r => (
          <div><p className="font-medium text-ink">{r.reportName}</p><p className="text-xs text-ink-muted">{r.sourceName} · {r.isOwner ? 'Của tôi' : r.ownerName}</p></div>
        )} />
    </>
  );
}

function VisualPicker({ visual, onChange, columns }: { visual: ReportVisual; onChange: (v: ReportVisual) => void; columns: number }) {
  return (
    <div className="grid gap-3 sm:grid-cols-2">
      <Field label="Hiển thị">
        <Select value={visual.type} onChange={e => onChange({ type: e.target.value, target: visual.target })}>
          {VISUALS.map(v => <option key={v} value={v}>{visualLabel[v]}</option>)}
        </Select>
      </Field>
      {visual.type === 'PROGRESS' && (
        <Field label="Mục tiêu" required><Input inputMode="decimal" value={visual.target ?? ''} onChange={e => onChange({ ...visual, target: parseNumber(e.target.value) })} /></Field>
      )}
      {columns > 0 && ['KPI', 'PROGRESS'].includes(visual.type) && <p className="text-xs text-ink-muted sm:col-span-2">Chỉ số dùng cột số đầu tiên của kết quả (nên chỉ có một cột tổng hợp).</p>}
    </div>
  );
}

export function ReportEditorPage() {
  const { id } = useParams();
  const editId = id ? Number(id) : null;
  const nav = useNavigate();
  const qc = useQueryClient();
  const sources = useSources();
  const existing = useQuery({ queryKey: ['report', editId], queryFn: () => reportApi.get(editId!), enabled: editId != null });
  useCrumb(`/reports/${editId}`, existing.data?.reportName);
  const [name, setName] = useState('');
  const [description, setDescription] = useState('');
  const [isShared, setShared] = useState(false);
  const [sourceCode, setSourceCode] = useState('');
  const [spec, setSpec] = useState<QuerySpec>({ columns: [], filters: [], sort: [] });
  const [visual, setVisual] = useState<ReportVisual>({ type: 'TABLE' });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    const r = existing.data;
    if (!r) return;
    setName(r.reportName); setDescription(r.description ?? ''); setShared(r.isShared); setSourceCode(r.sourceCode);
    setSpec({ ...r.query, filters: r.query.filters ?? [], sort: r.query.sort ?? [] }); setVisual(r.visual ?? { type: 'TABLE' });
  }, [existing.data]);

  const source = sources.data?.find(s => s.sourceCode === sourceCode);
  const problems = specProblems(source, spec);
  const debounced = useDebounce({ sourceCode, spec }, 500);
  const preview = useQuery({
    queryKey: ['rpt-preview', debounced], queryFn: () => analyticsApi.query(debounced.sourceCode, { ...debounced.spec, limit: Math.min(debounced.spec.limit ?? 200, 200) }),
    enabled: !!debounced.sourceCode && specProblems(sources.data?.find(s => s.sourceCode === debounced.sourceCode), debounced.spec).length === 0,
    placeholderData: keepPreviousData, retry: false,
  });

  if (sources.isLoading || (editId != null && existing.isLoading)) return <PageLoader />;
  if (sources.error || existing.error) return <ErrorState error={sources.error ?? existing.error} onRetry={() => { void sources.refetch(); void existing.refetch(); }} />;
  if (existing.data && !existing.data.canEdit) return <EmptyState icon={<Lock className="h-6 w-6" />} title="Bạn không được sửa báo cáo này" />;

  const save = async () => {
    if (!name.trim()) return setErr('Nhập tên báo cáo.');
    if (problems.length) return setErr(problems[0]);
    if (visual.type === 'PROGRESS' && !(visual.target && visual.target > 0)) return setErr('Nhập mục tiêu (> 0) cho hiển thị tiến độ.');
    setBusy(true); setErr(undefined);
    const body = { reportName: name.trim(), description: description.trim() || null, sourceCode, query: spec, visual, isShared, rowVersion: existing.data?.rowVersion ?? null };
    try {
      const r = editId ? await reportApi.update(editId, body) : await reportApi.create(body);
      toast.success('Đã lưu báo cáo.');
      void qc.invalidateQueries({ queryKey: ['reports'] });
      qc.setQueryData(['report', r.id], r);
      nav(`/reports/${r.id}`);
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };

  return (
    <>
      <PageHeader title={editId ? `Sửa báo cáo` : 'Tạo báo cáo'} subtitle="Chọn nguồn, cột, điều kiện lọc và kiểu hiển thị. Xem trước tối đa 200 dòng."
        actions={<><Button variant="secondary" onClick={() => nav(editId ? `/reports/${editId}` : '/reports')}>Hủy</Button><Button icon={<Save className="h-4 w-4" />} loading={busy} onClick={save}>Lưu báo cáo</Button></>} />
      {err && <Alert tone="danger" className="mb-4">{err}</Alert>}
      <div className="grid gap-4 xl:grid-cols-5">
        <Card className="xl:col-span-2">
          <CardHeader title="Thiết kế" />
          <CardBody className="space-y-5">
            <Field label="Tên báo cáo" required><Input value={name} maxLength={255} onChange={e => setName(e.target.value)} /></Field>
            <Field label="Mô tả"><Textarea value={description} maxLength={2000} rows={2} onChange={e => setDescription(e.target.value)} /></Field>
            <QueryDesigner sources={sources.data ?? []} sourceCode={sourceCode} spec={spec} lockSource={editId != null}
              onSource={c => { setSourceCode(c); setSpec(starterSpec(sources.data?.find(s => s.sourceCode === c))); }} onChange={setSpec} />
            <VisualPicker visual={visual} onChange={setVisual} columns={spec.columns.length} />
            {(!existing.data || existing.data.isOwner) && <Checkbox label="Chia sẻ cho toàn công ty (mọi người có quyền xem báo cáo)" checked={isShared} onChange={setShared} />}
          </CardBody>
        </Card>
        <Card className="xl:col-span-3">
          <CardHeader title="Xem trước" subtitle={preview.isFetching ? 'Đang chạy…' : preview.data ? `${preview.data.rows.length} dòng` : undefined}
            actions={preview.isFetching ? <Spinner className="h-4 w-4" /> : undefined} />
          <CardBody>
            {problems.length > 0 ? <Alert tone="info">{problems[0]}</Alert>
              : preview.error ? <Alert tone="danger">{preview.error instanceof HttpError ? preview.error.message : 'Không chạy được truy vấn.'}</Alert>
                : preview.data ? <ResultView result={preview.data} visual={visual} /> : <div className="flex h-40 items-center justify-center"><Spinner className="h-6 w-6" /></div>}
          </CardBody>
        </Card>
      </div>
    </>
  );
}

export function ReportViewPage() {
  const id = Number(useParams().id);
  const nav = useNavigate();
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['report', id], queryFn: () => reportApi.get(id) });
  const r = q.data;
  const run = useQuery({ queryKey: ['report-run', id, r?.rowVersion], queryFn: () => reportApi.run(id), enabled: !!r?.accessible, retry: false });
  useCrumb(`/reports/${id}`, r?.reportName);
  const [sharing, setSharing] = useState(false);
  const [deleting, setDeleting] = useState(false);
  const [exporting, setExporting] = useState<string>();
  if (q.isLoading) return <PageLoader />;
  if (q.error || !r) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;

  const exportAs = async (format: 'xlsx' | 'csv') => {
    setExporting(format);
    try { await reportApi.export(id, format); } catch (e) { toast.error(e instanceof HttpError ? e.message : 'Không xuất được báo cáo.'); } finally { setExporting(undefined); }
  };
  return (
    <>
      <PageHeader title={r.reportName} subtitle={r.description ?? `Nguồn: ${r.sourceName}`}
        meta={<><Badge>{r.sourceName}</Badge>{r.isShared ? <Badge tone="info">Toàn công ty</Badge> : !r.isOwner && <Badge tone="primary">Được chia sẻ bởi {r.ownerName}</Badge>}<span className="text-xs text-ink-muted">Cập nhật {fmtDateTime(r.updatedAt)}</span></>}
        actions={<>
          {r.accessible && <>
            <Button variant="secondary" icon={<Download className="h-4 w-4" />} loading={exporting === 'xlsx'} onClick={() => exportAs('xlsx')}>Excel</Button>
            <Button variant="secondary" icon={<Download className="h-4 w-4" />} loading={exporting === 'csv'} onClick={() => exportAs('csv')}>CSV</Button>
          </>}
          {r.isOwner && <Button variant="secondary" icon={<Share2 className="h-4 w-4" />} onClick={() => setSharing(true)}>Chia sẻ</Button>}
          {r.canEdit && <Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => nav(`/reports/${id}/edit`)}>Sửa</Button>}
          {r.isOwner && r.canEdit && <Button variant="ghost" icon={<Trash2 className="h-4 w-4" />} onClick={() => setDeleting(true)}>Xóa</Button>}
        </>} />
      <Card>
        <CardBody>
          {!r.accessible ? <EmptyState icon={<Lock className="h-6 w-6" />} title="Bạn không có quyền xem nguồn dữ liệu của báo cáo này" description={`Cần quyền xem “${r.sourceName}”. Liên hệ quản trị viên nếu cần.`} />
            : run.isLoading ? <div className="flex h-40 items-center justify-center"><Spinner className="h-6 w-6" /></div>
              : run.error ? <ErrorState error={run.error} onRetry={() => run.refetch()} />
                : run.data && <ResultView result={run.data} visual={r.visual} height={360} />}
        </CardBody>
      </Card>
      {r.shares.length > 0 && r.isOwner && <p className="mt-3 text-sm text-ink-muted">Chia sẻ riêng với: {r.shares.map(s => s.userName ?? s.roleName).join(', ')}</p>}
      <p className="mt-3 text-sm text-ink-muted"><Link to="/reports" className="text-primary hover:underline">← Tất cả báo cáo</Link></p>
      <ShareDialog open={sharing} onClose={() => setSharing(false)} shares={r.shares} what="báo cáo"
        onSave={async s => { const x = await reportApi.share(id, s); qc.setQueryData(['report', id], x); toast.success('Đã cập nhật chia sẻ.'); }} />
      <ConfirmDialog open={deleting} onClose={() => setDeleting(false)} title="Xóa báo cáo" tone="danger" confirmLabel="Xóa"
        message="Báo cáo sẽ bị gỡ khỏi danh sách của bạn và người được chia sẻ. Dữ liệu nghiệp vụ không bị ảnh hưởng."
        onConfirm={async () => { await reportApi.remove(id); toast.success('Đã xóa báo cáo.'); void qc.invalidateQueries({ queryKey: ['reports'] }); nav('/reports'); }} />
    </>
  );
}
