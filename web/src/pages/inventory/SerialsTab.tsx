import { useState } from 'react';
import { Link } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { Card, CardHeader, EmptyState, ErrorState, Modal, Select, Skeleton } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { SearchBox } from '../../components/SearchBox';
import { LabelBadge } from '../../components/StatusBadge';
import { inventoryApi } from '../../services/operationsApi';
import type { ListParams } from '../../types/api';
import type { SerialItem } from '../../types/operations';
import { fmtDate } from '../../utils/format';
import { serialStatus, stockDocType } from '../../utils/labels';

/** V071: the documents a unit went through, oldest first. */
function SerialHistoryDialog({ item, onClose }: { item: SerialItem | null; onClose: () => void }) {
  const q = useQuery({ queryKey: ['serial-history', item?.id], enabled: !!item, queryFn: () => inventoryApi.serialHistory(item!.id) });
  return (
    <Modal open={!!item} onClose={onClose} title={item ? `Serial ${item.serialNo}` : ''} description={item ? `${item.materialCode} – ${item.materialName}` : undefined}>
      {q.isLoading ? <Skeleton className="h-24" /> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data?.length ? <EmptyState title="Chưa có chứng từ đã ghi sổ" /> : (
        <ol className="divide-y divide-line">{q.data.map(m => (
          <li key={`${m.documentId}`} className="flex flex-wrap items-center justify-between gap-2 py-2 text-sm">
            <span><Link className="font-medium text-primary hover:underline" to={`/stock-documents/${m.documentId}`}>{m.docNo}</Link> · {stockDocType[m.docType] ?? m.docType}</span>
            <span className="text-ink-muted">{fmtDate(m.docDate)}{m.warehouseCode ? ` · kho ${m.warehouseCode}` : ''}{m.projectCode ? ` · dự án ${m.projectCode}` : ''}</span>
          </li>))}</ol>)}
    </Modal>
  );
}

/** Serial-numbered units of a warehouse (or of every warehouse the user can see). Search by serial or material. */
export function SerialsTab({ warehouseId }: { warehouseId?: number }) {
  const [p, setP] = useState<ListParams>({ warehouseId, page: 1, pageSize: 20 });
  const q = useQuery({ queryKey: ['serials', p], queryFn: () => inventoryApi.serials(p), placeholderData: keepPreviousData });
  const [open, setOpen] = useState<SerialItem | null>(null);
  const columns: Column<SerialItem>[] = [
    { key: 'sn', header: 'Số serial', cell: r => <span className="font-medium">{r.serialNo}</span> },
    { key: 'mat', header: 'Vật tư', cell: r => <div><p>{r.materialCode}</p><p className="text-xs text-ink-muted">{r.materialName}</p></div> },
    { key: 'st', header: 'Trạng thái', cell: r => <LabelBadge map={serialStatus} status={r.status} /> },
    { key: 'where', header: 'Vị trí', cell: r => r.warehouseCode ? `Kho ${r.warehouseCode}` : r.projectCode ? `Dự án ${r.projectCode}` : '—', hideBelow: 'md' },
    { key: 'doc', header: 'Chứng từ gần nhất', cell: r => r.lastDocNo ?? '—', hideBelow: 'lg' },
  ];
  return (
    <Card>
      <CardHeader title="Thiết bị / vật tư theo serial" subtitle="Chọn một dòng để xem lịch sử nhập – xuất của serial." />
      <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
        <SearchBox value={(p.search as string) ?? ''} onChange={v => setP({ ...p, search: v || undefined, page: 1 })} placeholder="Tìm số serial, vật tư…" label="Tìm serial" />
        <Select aria-label="Lọc trạng thái serial" className="md:w-56" value={(p.status as string) ?? ''} onChange={e => setP({ ...p, status: e.target.value || undefined, page: 1 })}>
          <option value="">Mọi trạng thái</option>{Object.entries(serialStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
        </Select>
      </div>
      <DataTable caption="Serial" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id} onRowClick={setOpen}
        onPage={pg => setP({ ...p, page: pg })} onPageSize={s => setP({ ...p, pageSize: s, page: 1 })} empty={<EmptyState title="Chưa có serial" description="Vật tư được đánh dấu quản lý theo serial sẽ hiện ở đây sau khi nhập kho." />}
        mobileCard={r => <div><div className="flex justify-between gap-2"><p className="truncate font-medium">{r.serialNo}</p><LabelBadge map={serialStatus} status={r.status} /></div>
          <p className="text-xs text-ink-muted">{r.materialCode} · {r.materialName}</p></div>} />
      <SerialHistoryDialog item={open} onClose={() => setOpen(null)} />
    </Card>
  );
}
