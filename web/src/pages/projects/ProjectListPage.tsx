import { useQuery, keepPreviousData } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { Download, Plus } from 'lucide-react';
import { Button, Card, Select, cx, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ProjectStatusBadge } from '../../components/StatusBadge';
import { Can } from '../../components/Can';
import { ProgressBar } from '../../design-system';
import { useListState } from '../../hooks/useListState';
import { projectApi } from '../../services/api';
import type { ProjectListItem } from '../../types/api';
import { P } from '../../types/permissions';
import { fmtDate, fmtMoney, fmtPercent, fmtCompactMoney } from '../../utils/format';
import { projectStatus } from '../../utils/labels';
import { useState } from 'react';

export default function ProjectListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const q = useQuery({ queryKey: ['projects', params], queryFn: () => projectApi.list(params), placeholderData: keepPreviousData });
  const [exporting, setExporting] = useState(false);

  const columns: Column<ProjectListItem>[] = [
    { key: 'code', header: 'Mã dự án', sortKey: 'projectCode', cell: r => <span className="whitespace-nowrap font-medium text-primary">{r.projectCode}</span> },
    { key: 'name', header: 'Tên dự án', sortKey: 'projectName', cell: r => <div className="max-w-xs"><p className="truncate font-medium text-ink">{r.projectName}</p><p className="truncate text-xs text-ink-muted">{r.investorName}</p></div> },
    { key: 'pm', header: 'Quản lý dự án', cell: r => r.projectManagerName ?? <span className="text-ink-muted">—</span>, hideBelow: 'xl' },
    { key: 'value', header: 'Giá trị HĐ', sortKey: 'contractValue', align: 'right', cell: r => fmtMoney(r.contractValue) },
    { key: 'progress', header: 'Tiến độ', sortKey: 'progressPercent', cell: r => <div className="flex w-32 items-center gap-2"><ProgressBar value={r.progressPercent} tone={r.isDelayed ? 'danger' : undefined} /><span className="w-11 text-right text-xs tabular-nums">{fmtPercent(r.progressPercent)}</span></div> },
    { key: 'end', header: 'Hoàn thành KH', sortKey: 'plannedEndDate', cell: r => <span className={cx(r.isDelayed && 'font-medium text-danger')}>{fmtDate(r.plannedEndDate)}</span>, hideBelow: 'xl' },
    { key: 'status', header: 'Trạng thái', sortKey: 'status', cell: r => <ProjectStatusBadge status={r.status} /> },
  ];

  const doExport = async () => {
    setExporting(true);
    try { await projectApi.export({ ...params, page: undefined, pageSize: undefined }); } catch (e) { toast.error(e); } finally { setExporting(false); }
  };

  return (
    <>
      <PageHeader title="Dự án" subtitle="Dự án là trung tâm liên kết hợp đồng, dự toán, mua hàng, kho, nghiệm thu và tài chính."
        actions={<>
          <Button variant="secondary" icon={<Download className="h-4 w-4" />} loading={exporting} onClick={doExport}>Xuất Excel</Button>
          <Can perm={P.prj.create}><Button icon={<Plus className="h-4 w-4" />} onClick={() => nav('/projects/new')}>Tạo dự án</Button></Can>
        </>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 sm:flex-row sm:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo mã, tên dự án, chủ đầu tư…" label="Tìm dự án" />
          <Select aria-label="Lọc theo trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="sm:w-48">
            <option value="">Tất cả trạng thái</option>
            {Object.entries(projectStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select>
          {q.data && <p className="text-sm text-ink-muted sm:ml-auto">{q.data.total.toLocaleString('vi-VN')} dự án</p>}
        </div>
        <DataTable caption="Danh sách dự án" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()}
          rowKey={r => r.id} onRowClick={r => nav(`/projects/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean}
          onSort={toggleSort} onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          mobileCard={r => (
            <div>
              <div className="flex items-start justify-between gap-3">
                <div className="min-w-0"><p className="truncate font-medium text-ink">{r.projectName}</p><p className="text-xs text-ink-muted">{r.projectCode} · {r.investorName}</p></div>
                <ProjectStatusBadge status={r.status} />
              </div>
              <div className="mt-3 flex items-center gap-2"><ProgressBar value={r.progressPercent} tone={r.isDelayed ? 'danger' : undefined} /><span className="w-12 text-right text-xs tabular-nums">{fmtPercent(r.progressPercent)}</span></div>
              <div className="mt-2 flex justify-between text-xs text-ink-muted"><span>HĐ: <b className="font-medium text-ink">{fmtCompactMoney(r.contractValue)}</b></span><span className={cx(r.isDelayed && 'text-danger')}>Hạn {fmtDate(r.plannedEndDate)}</span></div>
            </div>
          )} />
      </Card>
    </>
  );
}
