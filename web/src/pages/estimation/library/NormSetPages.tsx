import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Archive, FileUp, Pencil, Plus, Send, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, EmptyState, ErrorState, PageLoader, Select, toast } from '../../../design-system';
import { DataTable, type Column } from '../../../components/DataTable';
import { PageHeader } from '../../../components/PageHeader';
import { SearchBox } from '../../../components/SearchBox';
import { ConfirmDialog } from '../../../components/ConfirmDialog';
import { Can } from '../../../components/Can';
import { useCan } from '../../../hooks/usePermission';
import { useListState } from '../../../hooks/useListState';
import { ImportDialog, PublishDialog, ValidityBadge } from '../../../modules/estimation/library/LibraryShared';
import { NormDialog, NormSetDialog } from '../../../modules/estimation/library/NormDialogs';
import { estLibraryApi } from '../../../services/estLibraryApi';
import type { NormListItem, NormSetDto } from '../../../types/estLibrary';
import { P } from '../../../types/permissions';
import { fmtDate, fmtNumber } from '../../../utils/format';
import { normSetStatus, normSource } from '../../../utils/labels';

const Src = ({ s }: { s: string }) => <Badge tone={normSource[s]?.tone}>{normSource[s]?.label ?? s}</Badge>;
const St = ({ s }: { s: string }) => <Badge tone={normSetStatus[s]?.tone}>{normSetStatus[s]?.label ?? s}</Badge>;

/** Bộ định mức: Nhà nước, địa phương, doanh nghiệp, dự án (project books only for projects in the user's scope – checked on the server). */
export function NormSetListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const q = useQuery({ queryKey: ['est-normsets', params], queryFn: () => estLibraryApi.normSets(params), placeholderData: keepPreviousData });
  const [open, setOpen] = useState(false);
  const columns: Column<NormSetDto>[] = [
    { key: 'code', header: 'Mã bộ', sortKey: 'setCode', cell: r => <span className="whitespace-nowrap font-medium text-primary">{r.setCode}</span> },
    { key: 'name', header: 'Tên bộ định mức', sortKey: 'setName', cell: r => <div className="max-w-md"><p className="truncate">{r.setName}</p>
      <p className="text-xs text-ink-muted">{[r.versionLabel, r.province, r.projectCode, r.parentSetCode && `kế thừa ${r.parentSetCode}`].filter(Boolean).join(' · ')}</p></div> },
    { key: 'src', header: 'Nguồn', sortKey: 'sourceType', cell: r => <Src s={r.sourceType} />, hideBelow: 'md' },
    { key: 'legal', header: 'Văn bản', hideBelow: 'lg', cell: r => r.legalDocNo ? <div className="flex flex-col gap-0.5"><span className="text-xs">{r.legalDocNo}</span><ValidityBadge validity={r.legalValidity} /></div> : '—' },
    { key: 'eff', header: 'Áp dụng từ', sortKey: 'effectiveFrom', hideBelow: 'xl', cell: r => fmtDate(r.effectiveFrom) },
    { key: 'n', header: 'Định mức', align: 'right', cell: r => <span className="tabular-nums">{fmtNumber(r.norms)}</span> },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => <St s={r.status} /> },
  ];
  return (
    <>
      <PageHeader title="Bộ định mức" subtitle="Định mức Nhà nước, địa phương lấy từ văn bản công bố (nhập từ tệp); bộ doanh nghiệp / dự án kế thừa và điều chỉnh. Bộ Nhà nước đã phát hành không sửa được."
        actions={<Can perm={P.est.libraryManage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Tạo bộ định mức</Button></Can>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 lg:flex-row lg:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo mã, tên bộ…" label="Tìm bộ định mức" />
          <Select aria-label="Lọc theo nguồn" value={(params.sourceType as string) ?? ''} onChange={e => update({ sourceType: e.target.value || undefined })} className="lg:w-44">
            <option value="">Mọi nguồn</option>{Object.entries(normSource).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select>
          <Select aria-label="Lọc theo trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value || undefined })} className="lg:w-44">
            <option value="">Mọi trạng thái</option>{Object.entries(normSetStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select>
        </div>
        <DataTable caption="Danh sách bộ định mức" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/est-library/norm-sets/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          empty={<EmptyState title="Chưa có bộ định mức" description="Tạo bộ rồi nhập định mức từ tệp Excel của văn bản công bố." />}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="truncate font-medium">{r.setCode} · {r.setName}</p><St s={r.status} /></div>
              <p className="text-xs text-ink-muted">{normSource[r.sourceType]?.label} · {fmtNumber(r.norms)} định mức{r.legalDocNo ? ` · ${r.legalDocNo}` : ''}</p>
            </div>
          )} />
      </Card>
      <NormSetDialog open={open} set={null} onClose={() => setOpen(false)} onSaved={s => nav(`/est-library/norm-sets/${s.id}`)} />
    </>
  );
}

export function NormSetDetailPage() {
  const id = Number(useParams().id);
  const nav = useNavigate();
  const qc = useQueryClient();
  const canManage = useCan(P.est.libraryManage);
  const { params, update, toggleSort } = useListState({ sort: 'normCode', pageSize: 50 });
  const s = useQuery({ queryKey: ['est-normset', id], queryFn: () => estLibraryApi.normSet(id) });
  const chapters = useQuery({ queryKey: ['est-normset', id, 'chapters'], queryFn: () => estLibraryApi.chapters(id) });
  const norms = useQuery({ queryKey: ['est-normset', id, 'norms', params], queryFn: () => estLibraryApi.norms(id, params), placeholderData: keepPreviousData });
  const [dlg, setDlg] = useState<'edit' | 'import' | 'publish' | 'retire' | 'delete' | null>(null);
  const [norm, setNorm] = useState<number | 'new' | null>(null);
  if (s.isLoading) return <PageLoader />;
  if (s.error || !s.data) return <ErrorState error={s.error} onRetry={() => s.refetch()} />;
  const set = s.data;
  const refresh = () => { qc.invalidateQueries({ queryKey: ['est-normset', id] }); qc.invalidateQueries({ queryKey: ['est-normsets'] }); };
  const editable = canManage && set.editable;
  const columns: Column<NormListItem>[] = [
    { key: 'code', header: 'Mã hiệu', sortKey: 'normCode', cell: r => <span className="whitespace-nowrap font-medium">{r.normCode}</span> },
    { key: 'name', header: 'Tên công tác', sortKey: 'workName', cell: r => <span className="line-clamp-2 max-w-xl">{r.workName}</span> },
    { key: 'uom', header: 'Đơn vị', cell: r => r.uomText },
    { key: 'ch', header: 'Chương', sortKey: 'chapter', hideBelow: 'xl', cell: r => <span className="line-clamp-1 max-w-xs text-xs">{r.chapter}</span> },
    { key: 'c', header: 'Hao phí', align: 'right', hideBelow: 'md', cell: r => <span className="tabular-nums">{r.components}</span> },
    { key: 'chg', header: 'Kế thừa', hideBelow: 'lg', cell: r => r.sourceNormId == null ? (set.parentSetId ? <Badge tone="info">Mới</Badge> : '') : r.changed ? <Badge tone="warning">Đã thay đổi</Badge> : <span className="text-xs text-ink-muted">Như gốc</span> },
  ];
  return (
    <>
      <PageHeader title={`${set.setCode} – ${set.setName}`} meta={<Link to="/est-library/norm-sets" className="text-sm text-primary hover:underline">← Bộ định mức</Link>}
        subtitle={[normSource[set.sourceType]?.label, set.versionLabel, set.province, set.projectCode, set.parentSetCode && `kế thừa ${set.parentSetCode}`].filter(Boolean).join(' · ')}
        actions={canManage && <div className="flex flex-wrap gap-2">
          {set.editable && <Button variant="secondary" icon={<Pencil className="h-4 w-4" />} onClick={() => setDlg('edit')}>Sửa thông tin</Button>}
          {set.editable && <Button variant="secondary" icon={<FileUp className="h-4 w-4" />} onClick={() => setDlg('import')}>Nhập tệp</Button>}
          {set.status === 'DRAFT' && <Button icon={<Send className="h-4 w-4" />} onClick={() => setDlg('publish')}>Phát hành</Button>}
          {set.status === 'PUBLISHED' && <Button variant="secondary" icon={<Archive className="h-4 w-4" />} onClick={() => setDlg('retire')}>Ngừng áp dụng</Button>}
          {set.status === 'DRAFT' && <Button variant="danger" icon={<Trash2 className="h-4 w-4" />} onClick={() => setDlg('delete')}>Xóa</Button>}
        </div>} />
      <Card className="mb-4 p-4">
        <dl className="grid grid-cols-2 gap-3 text-sm md:grid-cols-4">
          <div><dt className="text-ink-muted">Trạng thái</dt><dd><St s={set.status} /></dd></div>
          <div><dt className="text-ink-muted">Văn bản công bố</dt><dd className="flex flex-wrap items-center gap-1">{set.legalDocNo ?? '—'} <ValidityBadge validity={set.legalValidity} /></dd></div>
          <div><dt className="text-ink-muted">Áp dụng</dt><dd>{fmtDate(set.effectiveFrom)}{set.effectiveTo ? ` → ${fmtDate(set.effectiveTo)}` : ''}</dd></div>
          <div><dt className="text-ink-muted">Quy mô</dt><dd className="tabular-nums">{fmtNumber(set.norms)} định mức · {fmtNumber(set.components)} hao phí</dd></div>
          {set.publishedAt && <div><dt className="text-ink-muted">Phát hành</dt><dd>{fmtDate(set.publishedAt)} · {set.publishedByName}</dd></div>}
          {set.description && <div className="col-span-2 md:col-span-3"><dt className="text-ink-muted">Mô tả</dt><dd>{set.description}</dd></div>}
        </dl>
        {set.legalOverrideReason && <Alert tone="warning" className="mt-3">Phát hành khi văn bản chưa / hết hiệu lực. Lý do: {set.legalOverrideReason}</Alert>}
        {!set.editable && set.status === 'PUBLISHED' && <Alert tone="info" className="mt-3">Bộ đã phát hành của Nhà nước / địa phương – chỉ xem. Muốn điều chỉnh, tạo bộ doanh nghiệp sao chép từ bộ này.</Alert>}
      </Card>
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 lg:flex-row lg:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo mã hiệu, tên công tác…" label="Tìm định mức" />
          <Select aria-label="Lọc theo chương" value={(params.chapter as string) ?? ''} onChange={e => update({ chapter: e.target.value || undefined })} className="lg:w-80">
            <option value="">Mọi chương</option>{(chapters.data ?? []).map(c => <option key={c} value={c}>{c}</option>)}</Select>
          {editable && <Button className="lg:ml-auto" icon={<Plus className="h-4 w-4" />} onClick={() => setNorm('new')}>Thêm định mức</Button>}
        </div>
        <DataTable caption={`Định mức của bộ ${set.setCode}`} columns={columns} data={norms.data} loading={norms.isFetching} error={norms.error} onRetry={() => norms.refetch()}
          rowKey={r => r.id} onRowClick={r => setNorm(r.id)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={sz => update({ pageSize: sz })}
          empty={<EmptyState title="Chưa có định mức" description={set.editable ? 'Bấm “Nhập tệp” để nhập từ Excel, hoặc “Thêm định mức”.' : 'Bộ này không có định mức.'} />}
          mobileCard={r => <div><p className="font-medium">{r.normCode} · {r.uomText}</p><p className="line-clamp-2 text-sm">{r.workName}</p></div>} />
      </Card>

      <NormSetDialog open={dlg === 'edit'} set={set} onClose={() => setDlg(null)} onSaved={refresh} />
      <ImportDialog open={dlg === 'import'} kind="norms" onClose={() => setDlg(null)} onDone={refresh}
        preview={(f, c, sh) => estLibraryApi.previewNorms(id, f, c, sh)} commit={(f, c, sh) => estLibraryApi.importNorms(id, f, c, sh)} />
      <PublishDialog open={dlg === 'publish'} title={`Phát hành bộ ${set.setCode}`} onClose={() => setDlg(null)}
        publish={async r => { await estLibraryApi.publishNormSet(id, set.rowVersion, r); toast.success('Đã phát hành bộ định mức.'); refresh(); }} />
      <ConfirmDialog open={dlg === 'retire'} title="Ngừng áp dụng bộ định mức" confirmLabel="Ngừng áp dụng" tone="danger"
        message="Bộ ngừng áp dụng không còn được chọn cho dự toán mới; dự toán đã lập giữ nguyên." onClose={() => setDlg(null)}
        onConfirm={async () => { await estLibraryApi.retireNormSet(id, set.rowVersion); toast.success('Đã ngừng áp dụng.'); refresh(); }} />
      <ConfirmDialog open={dlg === 'delete'} title="Xóa bộ định mức nháp" confirmLabel="Xóa" tone="danger"
        message={`Xóa bộ ${set.setCode} cùng ${fmtNumber(set.norms)} định mức? Bộ đang được bộ khác kế thừa thì không xóa được.`} onClose={() => setDlg(null)}
        onConfirm={async () => { await estLibraryApi.deleteNormSet(id); toast.success('Đã xóa bộ định mức.'); qc.invalidateQueries({ queryKey: ['est-normsets'] }); nav('/est-library/norm-sets'); }} />
      {norm != null && <NormDialog open setId={id} normId={norm === 'new' ? null : norm} editable={editable} onClose={() => setNorm(null)} onSaved={refresh} />}
    </>
  );
}
