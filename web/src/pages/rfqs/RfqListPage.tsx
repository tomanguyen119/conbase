import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { Lock, Plus } from 'lucide-react';
import { Badge, Button, Card, Select } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { Can } from '../../components/Can';
import { useListState } from '../../hooks/useListState';
import { rfqApi } from '../../services/commercialApi';
import type { RfqListItem } from '../../types/commercial';
import { P } from '../../types/permissions';
import { fmtDateTime } from '../../utils/format';
import { rfqStatus, rfqType } from '../../utils/labels';
import { RfqFormDialog } from './RfqFormDialog';
import { ProcessMapButton } from '../../modules/processCenter/ProcessButtons';

export const RfqStatusBadge = ({ status }: { status: string }) => {
  const s = rfqStatus[status];
  return <Badge tone={s?.tone ?? 'neutral'} dot>{(status === 'OPEN' || status === 'CLOSED') && <Lock className="h-3 w-3" aria-hidden />}{s?.label ?? status}</Badge>;
};

export default function RfqListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const q = useQuery({ queryKey: ['rfqs', params], queryFn: () => rfqApi.list(params), placeholderData: keepPreviousData });
  const [open, setOpen] = useState(false);
  const columns: Column<RfqListItem>[] = [
    { key: 'no', header: 'Số', sortKey: 'rfqNo', cell: r => <span className="font-medium text-primary">{r.rfqNo}</span> },
    { key: 'title', header: 'Tiêu đề', sortKey: 'title', cell: r => <div className="max-w-sm"><p className="truncate font-medium">{r.title}</p><p className="truncate text-xs text-ink-muted">{rfqType[r.rfqType] ?? r.rfqType}</p></div> },
    { key: 'prj', header: 'Dự án', sortKey: 'projectName', cell: r => <div className="max-w-xs text-sm"><p className="truncate">{r.projectName}</p><p className="text-xs text-ink-muted">{r.projectCode}</p></div>, hideBelow: 'xl' },
    { key: 'deadline', header: 'Hạn nộp', sortKey: 'deadlineAt', cell: r => <span className={new Date(r.deadlineAt) < new Date() && r.status === 'OPEN' ? 'text-danger' : ''}>{fmtDateTime(r.deadlineAt)}</span> },
    { key: 'resp', header: 'Phản hồi', align: 'center', cell: r => <span className="tabular-nums">{r.submitted}/{r.invited}</span> },
    { key: 'status', header: 'Trạng thái', sortKey: 'status', cell: r => <RfqStatusBadge status={r.status} /> },
  ];
  return (
    <>
      <PageHeader title="Yêu cầu báo giá" subtitle="Mời nhà cung cấp đã duyệt báo giá qua cổng NCC. Giá được niêm phong đến khi mở thầu."
        actions={<><ProcessMapButton module="procurement" />{<Can perm={P.rfq.manage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Tạo yêu cầu</Button></Can>}</>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo số, tiêu đề, dự án…" label="Tìm yêu cầu báo giá" />
          <Select aria-label="Lọc theo trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="md:w-52">
            <option value="">Mọi trạng thái</option>{Object.entries(rfqStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select>
          {q.data && <p className="text-sm text-ink-muted md:ml-auto">{q.data.total.toLocaleString('vi-VN')} phiên</p>}
        </div>
        <DataTable caption="Danh sách yêu cầu báo giá" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/rfqs/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="truncate font-medium">{r.title}</p><RfqStatusBadge status={r.status} /></div>
              <p className="text-xs text-ink-muted">{r.rfqNo} · {r.projectCode} · hạn {fmtDateTime(r.deadlineAt)}</p>
              <p className="mt-1 text-xs">{r.submitted}/{r.invited} NCC đã báo giá</p>
            </div>
          )} />
      </Card>
      <RfqFormDialog open={open} onClose={() => setOpen(false)} onSaved={r => nav(`/rfqs/${r.id}`)} />
    </>
  );
}
