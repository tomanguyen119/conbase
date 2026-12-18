import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { Gavel, Plus } from 'lucide-react';
import { Badge, Button, Card, EmptyState, Select } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ProjectPicker } from '../../components/EntityPicker';
import { Can } from '../../components/Can';
import { useListState } from '../../hooks/useListState';
import { EstimateFileDialog, useEstimateTypes } from '../../modules/estimation/EstimateFileDialogs';
import { estimateFileApi } from '../../services/estimationApi';
import type { EstimateFileListItem } from '../../types/estimation';
import { P } from '../../types/permissions';
import { fmtDate, fmtMoney } from '../../utils/format';
import { estimateFileStatus, estimateFileType } from '../../utils/labels';

/**
 * Hồ sơ dự toán (docs/19): one dossier per purpose – thiết kế, dự thầu, hợp đồng, thi công nội bộ, điều chỉnh, quyết toán (tổng mức đầu tư when switched on) –
 * each with variants (phương án A, B…) and versions. Only dossiers of projects in the user's data scope are listed (checked on the server).
 */
export default function EstimateFileListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState({ sort: 'createdAt', desc: true });
  const types = useEstimateTypes();
  const q = useQuery({ queryKey: ['estimate-files', 'list', params], queryFn: () => estimateFileApi.list(params), placeholderData: keepPreviousData });
  const [open, setOpen] = useState(false);
  const typeName = (t: string) => types.data?.find(x => x.fileType === t)?.displayName ?? estimateFileType[t] ?? t;
  const projectId = params.projectId ? Number(params.projectId) : null;
  const first = q.data?.items.find(f => f.projectId === projectId);
  const columns: Column<EstimateFileListItem>[] = [
    { key: 'no', header: 'Số hồ sơ', sortKey: 'fileNo', cell: r => <span className="whitespace-nowrap font-medium text-primary">{r.fileNo}</span> },
    { key: 'name', header: 'Tên hồ sơ', sortKey: 'fileName', cell: r => <div className="max-w-sm"><p className="truncate font-medium">{r.fileName}</p>
      <p className="text-xs text-ink-muted">{r.variants} phương án · {r.versions} phiên bản</p></div> },
    { key: 'type', header: 'Loại', sortKey: 'fileType', cell: r => typeName(r.fileType), hideBelow: 'lg' },
    { key: 'owner', header: 'Dự án / gói thầu', cell: r => r.projectId
      ? <span title={r.projectName ?? undefined}>{r.projectCode}<span className="hidden text-ink-muted xl:inline"> – {r.projectName}</span></span>
      : <span><Gavel className="mr-1 inline h-3.5 w-3.5 text-ink-muted" aria-label="Gói thầu" />{r.packageCode}</span>, hideBelow: 'md' },
    { key: 'total', header: 'Giá trị hiện hành', align: 'right', cell: r => <span className="whitespace-nowrap tabular-nums">{r.currentTotal == null ? '—' : fmtMoney(r.currentTotal, r.currencyCode)}</span> },
    { key: 'created', header: 'Ngày lập', sortKey: 'createdAt', cell: r => <span className="whitespace-nowrap">{fmtDate(r.createdAt)}</span>, hideBelow: 'xl' },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => <Badge tone={estimateFileStatus[r.status]?.tone}>{estimateFileStatus[r.status]?.label ?? r.status}</Badge> },
  ];
  return (
    <>
      <PageHeader title="Hồ sơ dự toán" subtitle="Lập dự toán theo hồ sơ: phương án, phiên bản, bảng dự toán kiểu Excel và diễn giải khối lượng. Giá trị hiện hành là phiên bản mới nhất đã duyệt (hoặc bản nháp mới nhất)."
        actions={<Can perm={P.est.boqManage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Tạo hồ sơ</Button></Can>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 lg:flex-row lg:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo số, tên hồ sơ, dự án…" label="Tìm hồ sơ dự toán" />
          <div className="lg:w-64"><label htmlFor="estfile-project" className="sr-only">Lọc theo dự án</label>
            <ProjectPicker id="estfile-project" value={projectId} valueLabel={first ? `${first.projectCode} – ${first.projectName}` : projectId ? `Dự án #${projectId}` : null}
              onChange={id => update({ projectId: id ?? undefined })} placeholder="Lọc theo dự án…" /></div>
          <Select aria-label="Lọc theo loại hồ sơ" value={(params.fileType as string) ?? ''} onChange={e => update({ fileType: e.target.value || undefined })} className="lg:w-52">
            <option value="">Mọi loại</option>{(types.data ?? []).map(t => <option key={t.fileType} value={t.fileType}>{t.displayName}</option>)}</Select>
          <Select aria-label="Lọc theo trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value || undefined })} className="lg:w-40">
            <option value="">Mọi trạng thái</option>{Object.entries(estimateFileStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select>
        </div>
        <DataTable caption="Danh sách hồ sơ dự toán" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/estimate-files/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          empty={<EmptyState title="Chưa có hồ sơ dự toán" description="Bấm “Tạo hồ sơ” để bắt đầu, hoặc đổi bộ lọc." />}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="truncate font-medium">{r.fileNo} · {r.fileName}</p><Badge tone={estimateFileStatus[r.status]?.tone}>{estimateFileStatus[r.status]?.label}</Badge></div>
              <p className="text-xs text-ink-muted">{typeName(r.fileType)} · {r.projectCode ?? r.packageCode} · {r.currentTotal == null ? '—' : fmtMoney(r.currentTotal, r.currencyCode)}</p>
            </div>
          )} />
      </Card>
      <EstimateFileDialog open={open} onClose={() => setOpen(false)} />
    </>
  );
}
