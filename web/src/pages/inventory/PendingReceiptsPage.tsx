import { useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { PackageCheck, Truck } from 'lucide-react';
import { Badge, Button, Card, EmptyState, Select } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { LabelBadge } from '../../components/StatusBadge';
import { useCan } from '../../hooks/usePermission';
import { useListState } from '../../hooks/useListState';
import { stockDocApi, warehouseApi } from '../../services/operationsApi';
import type { PendingReceiptItem } from '../../types/operations';
import { P } from '../../types/permissions';
import { fmtDate, fmtMoney } from '../../utils/format';
import { deliveryStatus, poStatus } from '../../utils/labels';
import { ReceiveFromPoDialog } from './InventoryPages';

/**
 * Storekeeper inbox: approved / sent purchase orders still awaiting goods. The keeper of the order's delivery warehouse is also notified
 * when the order is approved and when it is sent to the supplier; this list is where the receipt is started.
 */
export default function PendingReceiptsPage() {
  const nav = useNavigate();
  const { params, update } = useListState();
  const mine = params.mine === 'true';
  const canPost = useCan(P.inv.stockPost);
  const [receive, setReceive] = useState<PendingReceiptItem | null>(null);
  const whs = useQuery({ queryKey: ['warehouses', 'pick'], queryFn: () => warehouseApi.list({ pageSize: 200, status: 'ACTIVE' }) });
  const q = useQuery({ queryKey: ['pending-receipts', params], queryFn: () => stockDocApi.pendingReceipts({ ...params, mine }), placeholderData: keepPreviousData });
  const columns: Column<PendingReceiptItem>[] = [
    { key: 'po', header: 'Đơn hàng', cell: r => <div><Link to={`/purchase-orders/${r.poId}`} onClick={e => e.stopPropagation()} className="font-medium text-primary hover:underline">{r.poNo}</Link><p className="max-w-xs truncate text-xs text-ink-muted">{r.supplierName}</p></div> },
    { key: 'prj', header: 'Dự án / kho nhận', cell: r => <div className="max-w-xs"><p className="truncate">{r.projectCode} – {r.projectName}</p><p className="truncate text-xs text-ink-muted">{r.deliveryWarehouseName ?? 'Chưa chỉ định kho'}{r.keeperName ? ` · thủ kho ${r.keeperName}` : ''}</p></div>, hideBelow: 'md' },
    { key: 'due', header: 'Giao dự kiến', cell: r => (
      <div>
        <span className={r.isOverdue ? 'font-medium text-danger' : ''}>{fmtDate(r.nextDeliveryDate ?? r.expectedDeliveryDate)}{r.isOverdue && <Badge tone="danger" className="ml-2">Trễ</Badge>}</span>
        {r.nextDeliveryNo && <p className="flex items-center gap-1 text-xs text-ink-muted">Đợt {r.nextDeliveryNo}{r.nextDeliveryStatus && <LabelBadge map={deliveryStatus} status={r.nextDeliveryStatus} />}</p>}
      </div>) },
    { key: 'open', header: 'Còn phải nhận', align: 'right', cell: r => <span className="whitespace-nowrap tabular-nums">{r.openLines} dòng<span className="block text-xs text-ink-muted">{fmtMoney(r.openValue, r.currencyCode)}</span></span>, hideBelow: 'lg' },
    { key: 'st', header: 'Trạng thái', cell: r => <LabelBadge map={poStatus} status={r.status} /> },
    { key: 'act', header: 'Thao tác', align: 'right', cell: r => r.draftReceiptId
      ? <Button size="sm" variant="secondary" onClick={e => { e.stopPropagation(); nav(`/stock-documents/${r.draftReceiptId}`); }}>Phiếu {r.draftReceiptNo}</Button>
      : canPost ? <Button size="sm" icon={<PackageCheck className="h-4 w-4" />} onClick={e => { e.stopPropagation(); setReceive(r); }}>Nhập kho</Button> : null },
  ];
  return (
    <>
      <PageHeader title="Đơn hàng chờ nhận" subtitle="Đơn hàng nhà cung cấp đã duyệt hoặc đã gửi, còn hàng chưa nhập kho. Thủ kho của kho nhận được thông báo khi đơn được duyệt và khi đơn gửi nhà cung cấp." />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:flex-wrap md:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm số đơn, nhà cung cấp, dự án…" label="Tìm đơn hàng chờ nhận" />
          <Select aria-label="Lọc theo kho nhận" value={(params.warehouseId as string) ?? ''} onChange={e => update({ warehouseId: e.target.value })} className="md:w-64">
            <option value="">Mọi kho nhận</option>{whs.data?.items.map(w => <option key={w.id} value={w.id}>{w.warehouseCode} – {w.warehouseName}</option>)}
          </Select>
          <label className="flex items-center gap-2 text-sm"><input type="checkbox" className="h-4 w-4" checked={mine} onChange={e => update({ mine: e.target.checked ? 'true' : '' })} />Chỉ kho tôi phụ trách</label>
          {q.data && <p className="text-sm text-ink-muted md:ml-auto">{q.data.total.toLocaleString('vi-VN')} đơn</p>}
        </div>
        <DataTable caption="Đơn hàng chờ nhận" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.poId}
          onRowClick={r => nav(`/purchase-orders/${r.poId}`)} onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          empty={<EmptyState icon={<Truck className="h-6 w-6" />} title="Không có đơn hàng chờ nhận" description={mine ? 'Bỏ chọn "Chỉ kho tôi phụ trách" để xem mọi kho.' : undefined} />}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="font-medium">{r.poNo}</p><LabelBadge map={poStatus} status={r.status} /></div>
              <p className="truncate text-xs text-ink-muted">{r.supplierName} · {r.deliveryWarehouseName ?? r.projectCode}</p>
              <p className={r.isOverdue ? 'mt-1 text-sm text-danger' : 'mt-1 text-sm'}>Giao {fmtDate(r.nextDeliveryDate ?? r.expectedDeliveryDate)}{r.nextDeliveryNo ? ` (đợt ${r.nextDeliveryNo})` : ''} · {r.openLines} dòng</p>
            </div>
          )} />
      </Card>
      {receive && <ReceiveFromPoDialog poId={receive.poId} poNo={receive.poNo} warehouseId={receive.deliveryWarehouseId} deliveryId={receive.nextDeliveryId} open onClose={() => setReceive(null)} />}
    </>
  );
}
