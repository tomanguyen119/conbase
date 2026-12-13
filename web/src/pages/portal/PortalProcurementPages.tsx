import { useRef, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Download, Upload } from 'lucide-react';
import { Alert, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, IconButton, Input, Modal, PageLoader, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { LabelBadge } from '../../components/StatusBadge';
import { useListState } from '../../hooks/useListState';
import { portalProcurementApi } from '../../services/procurementApi';
import { HttpError } from '../../services/http';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { PortalFileDto, PortalPoListItem } from '../../types/procurement';
import { fmtDate, fmtDateTime, fmtFileSize, fmtMoney, fmtNumber } from '../../utils/format';
import { poStatus } from '../../utils/labels';
import { Info } from '../../modules/purchasing/shared';

export function PortalOrdersPage() {
  const nav = useNavigate();
  const { params, update } = useListState();
  const q = useQuery({ queryKey: ['portal-orders', params], queryFn: () => portalProcurementApi.orders(params), placeholderData: keepPreviousData });
  const columns: Column<PortalPoListItem>[] = [
    { key: 'no', header: 'Số đơn', cell: r => <span className="font-medium text-primary">{r.poNo}</span> },
    { key: 'buyer', header: 'Bên mua / dự án', cell: r => <div className="max-w-md"><p className="truncate font-medium">{r.companyName}</p><p className="truncate text-xs text-ink-muted">{r.projectName}</p></div> },
    { key: 'date', header: 'Ngày đặt', hideBelow: 'md', cell: r => fmtDate(r.orderDate) },
    { key: 'deliv', header: 'Giao dự kiến', hideBelow: 'lg', cell: r => fmtDate(r.expectedDeliveryDate) },
    { key: 'total', header: 'Tổng (gồm VAT)', align: 'right', cell: r => <span className="whitespace-nowrap tabular-nums">{fmtMoney(r.totalAmount, r.currencyCode)}</span> },
    { key: 'st', header: 'Trạng thái', cell: r => <LabelBadge map={poStatus} status={r.status} /> },
  ];
  return (
    <>
      <PageHeader title="Đơn đặt hàng" subtitle="Đơn mua hàng bên mua đã duyệt và gửi cho bạn. Đơn nháp hoặc đang chờ duyệt không hiển thị ở đây." />
      <Card>
        <div className="border-b border-line p-4"><SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo số đơn, dự án…" label="Tìm đơn đặt hàng" /></div>
        <DataTable caption="Đơn đặt hàng" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/portal/orders/${r.id}`)} onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          empty={<EmptyState title="Chưa có đơn đặt hàng" description="Khi bên mua gửi đơn, đơn sẽ xuất hiện tại đây." />}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="truncate font-medium">{r.poNo}</p><LabelBadge map={poStatus} status={r.status} /></div>
              <p className="text-xs text-ink-muted">{r.companyName} · {fmtDate(r.orderDate)} · <span className="tabular-nums">{fmtMoney(r.totalAmount, r.currencyCode)}</span></p>
            </div>
          )} />
      </Card>
    </>
  );
}

export function PortalOrderDetailPage() {
  const id = Number(useParams().id);
  const q = useQuery({ queryKey: ['portal-order', id], queryFn: () => portalProcurementApi.order(id) });
  useCrumb(`/portal/orders/${id}`, q.data?.poNo);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const o = q.data;
  return (
    <>
      <PageHeader title={`Đơn đặt hàng ${o.poNo}`} meta={<LabelBadge map={poStatus} status={o.status} dot />} subtitle={<><Link to="/portal/orders" className="text-primary hover:underline">Đơn đặt hàng</Link> · {o.companyName}</>} />
      <div className="grid gap-4 xl:grid-cols-3">
        <Card className="xl:col-span-2">
          <CardHeader title="Hàng đặt" />
          <div className="overflow-x-auto"><table className="w-full text-left text-sm">
            <caption className="sr-only">Hàng trong đơn đặt hàng</caption>
            <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-4 py-2">#</th><th className="px-4 py-2">Hàng hóa</th><th className="px-4 py-2 text-right">Số lượng</th><th className="px-4 py-2 text-right">Đơn giá</th><th className="px-4 py-2 text-right">VAT</th><th className="px-4 py-2 text-right">Thành tiền</th></tr></thead>
            <tbody className="divide-y divide-line">{o.lines.map(l => (
              <tr key={l.lineNo}><td className="px-4 py-2">{l.lineNo}</td><td className="px-4 py-2">{l.materialName}{l.description && <p className="text-xs text-ink-muted">{l.description}</p>}</td>
                <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtNumber(l.quantity)} {l.uomCode}</td><td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtMoney(l.unitPrice)}</td>
                <td className="px-4 py-2 text-right tabular-nums">{fmtNumber(l.vatRate)}%</td><td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtMoney(l.amount)}</td></tr>))}</tbody>
            <tfoot className="border-t border-line text-sm">
              <tr><td colSpan={5} className="px-4 py-1.5 text-right text-ink-muted">Cộng tiền hàng</td><td className="px-4 py-1.5 text-right tabular-nums">{fmtMoney(o.subtotalAmount)}</td></tr>
              <tr><td colSpan={5} className="px-4 py-1.5 text-right text-ink-muted">Thuế GTGT</td><td className="px-4 py-1.5 text-right tabular-nums">{fmtMoney(o.vatAmount)}</td></tr>
              <tr><td colSpan={5} className="px-4 py-1.5 text-right font-semibold">Tổng cộng</td><td className="px-4 py-1.5 text-right font-semibold tabular-nums">{fmtMoney(o.totalAmount, o.currencyCode)}</td></tr>
            </tfoot>
          </table></div>
        </Card>
        <Card><CardBody><dl className="grid gap-4">
          <Info label="Dự án">{o.projectName}</Info>
          <Info label="Địa điểm giao hàng">{o.projectAddress}</Info>
          <Info label="Ngày đặt">{fmtDate(o.orderDate)}</Info>
          <Info label="Giao dự kiến">{fmtDate(o.expectedDeliveryDate)}</Info>
          <Info label="Điều khoản thanh toán">{o.paymentTerms}</Info>
        </dl></CardBody></Card>
      </div>
    </>
  );
}

const MAX_MB = 50;

function UploadFileDialog({ open, onClose, onUploaded }: { open: boolean; onClose: () => void; onUploaded: (f: PortalFileDto) => void }) {
  const [title, setTitle] = useState('');
  const [file, setFile] = useState<File | null>(null);
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const input = useRef<HTMLInputElement>(null);
  const reset = () => { setTitle(''); setFile(null); setErr(undefined); if (input.current) input.current.value = ''; };
  const save = async () => {
    if (!file) { setErr('Chọn tệp cần tải lên.'); return; }
    if (file.size > MAX_MB * 1024 * 1024) { setErr(`Tệp vượt quá ${MAX_MB} MB.`); return; }
    setBusy(true); setErr(undefined);
    try {
      const form = new FormData(); form.append('file', file); form.append('title', title.trim() || file.name);
      onUploaded(await portalProcurementApi.upload(form)); toast.success('Đã tải tệp lên.'); reset(); onClose();
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={() => { reset(); onClose(); }} size="sm" title="Tải tệp lên" description="Tệp được lưu dưới dạng tài liệu mật: chỉ bạn và bên mua xem được, nhà cung cấp khác không truy cập được."
      footer={<><Button variant="secondary" onClick={() => { reset(); onClose(); }}>Hủy</Button><Button loading={busy} onClick={save}>Tải lên</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-4">
        <Field label="Tệp" required hint={`PDF, ảnh, Office… tối đa ${MAX_MB} MB`}><input ref={input} type="file" onChange={e => setFile(e.target.files?.[0] ?? null)}
          className="block w-full text-sm file:mr-3 file:rounded-lg file:border-0 file:bg-primary file:px-3 file:py-2 file:text-sm file:font-medium file:text-white" /></Field>
        <Field label="Tiêu đề" hint="Bỏ trống: theo tên tệp"><Input value={title} onChange={e => setTitle(e.target.value)} maxLength={255} /></Field>
      </div>
    </Modal>
  );
}

export function PortalFilesPage() {
  const qc = useQueryClient();
  const { params, update } = useListState();
  const q = useQuery({ queryKey: ['portal-files', params], queryFn: () => portalProcurementApi.files(params), placeholderData: keepPreviousData });
  const [open, setOpen] = useState(false);
  const columns: Column<PortalFileDto>[] = [
    { key: 'title', header: 'Tài liệu', cell: r => <div className="max-w-md"><p className="truncate font-medium">{r.title}</p><p className="truncate text-xs text-ink-muted">{r.documentNo} · {r.fileName}</p></div> },
    { key: 'size', header: 'Dung lượng', align: 'right', hideBelow: 'md', cell: r => fmtFileSize(r.fileSize) },
    { key: 'at', header: 'Tải lên', hideBelow: 'md', cell: r => <div><p>{fmtDateTime(r.createdAt)}</p><p className="text-xs text-ink-muted">{r.createdByName}</p></div> },
    { key: 'dl', header: "Tải về", align: 'right', cell: r => <IconButton label={`Tải về ${r.title}`} onClick={() => portalProcurementApi.download(r.id, r.fileName).catch(toast.error)}><Download className="h-4 w-4" /></IconButton> },
  ];
  return (
    <>
      <PageHeader title="Tài liệu" subtitle="Hồ sơ năng lực, giấy phép, chứng chỉ… bạn gửi cho bên mua. Có thể đính kèm vào giấy tờ pháp lý trong Hồ sơ năng lực."
        actions={<Button icon={<Upload className="h-4 w-4" />} onClick={() => setOpen(true)}>Tải tệp lên</Button>} />
      <Card>
        <div className="border-b border-line p-4"><SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo tiêu đề, tên tệp…" label="Tìm tài liệu" /></div>
        <DataTable caption="Tài liệu đã tải lên" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })} empty={<EmptyState title="Chưa có tài liệu" />}
          mobileCard={r => (
            <div className="flex items-center justify-between gap-2">
              <div className="min-w-0"><p className="truncate font-medium">{r.title}</p><p className="text-xs text-ink-muted">{r.fileName} · {fmtDate(r.createdAt)}</p></div>
              <IconButton label={`Tải về ${r.title}`} onClick={() => portalProcurementApi.download(r.id, r.fileName).catch(toast.error)}><Download className="h-4 w-4" /></IconButton>
            </div>
          )} />
      </Card>
      <UploadFileDialog open={open} onClose={() => setOpen(false)} onUploaded={() => qc.invalidateQueries({ queryKey: ['portal-files'] })} />
    </>
  );
}
