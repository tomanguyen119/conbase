import { Link, useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { AlertTriangle, CheckCircle2, FileWarning, Scale, Truck } from 'lucide-react';
import { Badge, Card, CardHeader, EmptyState, ErrorState, PageLoader, Select } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { StatCard } from '../../components/StatCard';
import { LabelBadge } from '../../components/StatusBadge';
import { useListState } from '../../hooks/useListState';
import { poMatchApi } from '../../services/procurementApi';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { PoMatchListItem } from '../../types/procurement';
import { fmtDate, fmtMoney, fmtNumber } from '../../utils/format';
import { discrepancyStatus, poMatchStatus, poStatus, stockDocStatus, stockDocType } from '../../utils/labels';

/** Signed gap shown to people: "+x" invoiced over what came in, "−x" received but not invoiced. */
function Gap({ value, currency }: { value: number; currency?: string }) {
  if (Math.abs(value) <= 1) return <span className="text-ink-muted">0</span>;
  return <span className={value > 0 ? 'font-medium text-danger' : 'font-medium text-warning'}>{value > 0 ? '+' : '−'}{fmtMoney(Math.abs(value), currency)}</span>;
}

// ------------------------------------------------------------------ list
export default function PoMatchingPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const q = useQuery({ queryKey: ['po-matching', params], queryFn: () => poMatchApi.list(params), placeholderData: keepPreviousData });
  const s = q.data?.summary;
  const status = (params.status as string) ?? '';
  /** Clicking a tile filters the list by it; clicking the active tile clears the filter. */
  const link = (st: string) => (status === st ? '/po-matching' : `/po-matching?status=${st}`);
  const columns: Column<PoMatchListItem>[] = [
    { key: 'no', header: 'Đơn hàng', sortKey: 'poNo', cell: r => <div className="max-w-[18rem]"><p className="font-medium text-primary">{r.poNo} <span className="text-xs font-normal text-ink-muted">· {fmtDate(r.orderDate)}</span></p>
      <p className="truncate text-xs text-ink-muted">{r.partnerName}</p><p className="truncate text-xs text-ink-muted" title={r.projectName}>{r.projectCode} – {r.projectName}</p></div> },
    { key: 'ord', header: 'Đặt', align: 'right', hideBelow: 'lg', cell: r => <span className="whitespace-nowrap tabular-nums">{fmtMoney(r.orderedSubtotal)}</span> },
    { key: 'rec', header: 'Nhận (sau giảm giá)', align: 'right', cell: r => <span className="whitespace-nowrap tabular-nums">{fmtMoney(r.settledSubtotal)}{r.discountValue > 0 && <span className="block text-xs text-ink-muted">giảm {fmtMoney(r.discountValue)}</span>}</span> },
    { key: 'inv', header: 'Hóa đơn', align: 'right', cell: r => <span className="whitespace-nowrap tabular-nums">{fmtMoney(r.invoicedSubtotal)}</span> },
    { key: 'gap', header: 'Chênh lệch', sortKey: 'difference', align: 'right', cell: r => <span className="whitespace-nowrap tabular-nums"><Gap value={r.difference} /></span> },
    { key: 'st', header: 'Kết quả', cell: r => <div><LabelBadge map={poMatchStatus} status={r.matchStatus} dot />{r.openDiscrepancies > 0 && <p className="mt-0.5 text-xs text-warning">{r.openDiscrepancies} biên bản sai lệch chưa xử lý</p>}</div> },
  ];
  return (
    <>
      <PageHeader title="Đối chiếu đơn hàng – nhập kho – hóa đơn"
        subtitle="So giá trị đặt, giá trị thực nhận (trừ hàng trả lại và giảm giá theo biên bản sai lệch) và hóa đơn đã ghi sổ của từng đơn, chưa gồm VAT. Chênh lệch dưới 1 đồng được coi là khớp. Sửa sai lệch tại hóa đơn mua vào, phiếu kho hoặc biên bản sai lệch." />
      <div className="mb-4 grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
        <StatCard to={link('OVER_INVOICED')} tone="danger" icon={<AlertTriangle className="h-5 w-5" />} label="Hóa đơn vượt hàng nhận" value={s ? fmtNumber(s.overInvoiced) : '–'} hint={s && s.overInvoiced > 0 ? `vượt ${fmtMoney(s.overInvoicedValue)}` : 'đơn'} />
        <StatCard to={link('UNINVOICED')} tone="warning" icon={<FileWarning className="h-5 w-5" />} label="Hàng về chưa đủ hóa đơn" value={s ? fmtNumber(s.uninvoiced) : '–'} hint={s && s.uninvoiced > 0 ? `chưa có hóa đơn ${fmtMoney(s.uninvoicedValue)}` : 'đơn'} />
        <StatCard to={link('WAITING_GOODS')} tone="info" icon={<Truck className="h-5 w-5" />} label="Chờ giao hàng" value={s ? fmtNumber(s.waitingGoods) : '–'} hint="hóa đơn khớp phần đã nhận" />
        <StatCard to={link('MATCHED')} tone="success" icon={<CheckCircle2 className="h-5 w-5" />} label="Đã khớp" value={s ? fmtNumber(s.matched) : '–'} hint="nhận đủ, hóa đơn đủ" />
      </div>
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo số đơn, nhà cung cấp, dự án…" label="Tìm đơn hàng" />
          <Select aria-label="Lọc theo kết quả đối chiếu" value={status} onChange={e => update({ status: e.target.value })} className="md:w-60">
            <option value="">Mọi kết quả</option>{Object.entries(poMatchStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select>
          {q.data && <p className="text-sm text-ink-muted md:ml-auto">{q.data.page.total.toLocaleString('vi-VN')} đơn</p>}
        </div>
        <DataTable caption="Đối chiếu đơn hàng – nhập kho – hóa đơn" columns={columns} data={q.data?.page} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()}
          rowKey={r => r.poId} onRowClick={r => nav(`/po-matching/${r.poId}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={sz => update({ pageSize: sz })}
          empty={<EmptyState icon={<Scale className="h-6 w-6" />} title="Không có đơn hàng" description="Đơn mua hàng đã duyệt sẽ xuất hiện ở đây để đối chiếu với phiếu nhập và hóa đơn." />}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="font-medium">{r.poNo}</p><LabelBadge map={poMatchStatus} status={r.matchStatus} /></div>
              <p className="truncate text-xs text-ink-muted">{r.partnerName} · {r.projectCode}</p>
              <p className="mt-1 text-sm tabular-nums">Nhận {fmtMoney(r.settledSubtotal)} · HĐ {fmtMoney(r.invoicedSubtotal)} · <Gap value={r.difference} /></p>
            </div>
          )} />
      </Card>
    </>
  );
}

// ------------------------------------------------------------------ detail
export function PoMatchingDetailPage() {
  const poId = Number(useParams().id);
  const q = useQuery({ queryKey: ['po-matching', poId], queryFn: () => poMatchApi.get(poId) });
  useCrumb(`/po-matching/${poId}`, q.data?.head.poNo);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const { head: h, lines, stockDocuments, invoices, discrepancies, unmatchedInvoicedAmount } = q.data;
  const anyMatched = lines.some(l => l.invoicedQuantity > 0);
  const th = 'px-4 py-2';
  return (
    <>
      <PageHeader title={`Đối chiếu đơn ${h.poNo}`} meta={<LabelBadge map={poMatchStatus} status={h.matchStatus} dot />}
        subtitle={<><Link to={`/purchase-orders/${h.poId}`} className="font-medium text-primary hover:underline">Đơn {h.poNo}</Link> (<LabelBadge map={poStatus} status={h.poStatus} />) · {h.partnerName} · Dự án <Link to={`/projects/${h.projectId}`} className="font-medium text-primary hover:underline">{h.projectCode}</Link></>} />
      <div className="mb-4 grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
        <StatCard icon={<Scale className="h-5 w-5" />} label="Giá trị đặt (chưa VAT)" value={fmtMoney(h.orderedSubtotal)} />
        <StatCard tone="info" icon={<Truck className="h-5 w-5" />} label="Thực nhận ròng" value={fmtMoney(h.receivedSubtotal + (h.directSubtotal ?? 0))}
          hint={h.directSubtotal ? `đã trừ hàng trả lại; gồm giao thẳng công trường ${fmtMoney(h.directSubtotal)}` : 'đã trừ hàng trả lại'} />
        <StatCard tone="warning" icon={<FileWarning className="h-5 w-5" />} label="Giảm giá theo biên bản" value={fmtMoney(h.discountValue)} />
        <StatCard tone="primary" icon={<CheckCircle2 className="h-5 w-5" />} label="Hóa đơn đã ghi sổ" value={fmtMoney(h.invoicedSubtotal)} />
        <StatCard tone={Math.abs(h.difference) <= 1 ? 'success' : h.difference > 0 ? 'danger' : 'warning'} icon={<AlertTriangle className="h-5 w-5" />} label="Chênh lệch hóa đơn – nhận"
          value={<Gap value={h.difference} />} hint={h.difference > 1 ? 'hóa đơn vượt hàng thực nhận' : h.difference < -1 ? 'nhà cung cấp chưa xuất đủ hóa đơn' : 'khớp'} />
      </div>
      <Card className="mb-4 min-w-0">
        <CardHeader title="Số lượng theo dòng hàng"
          subtitle={<>Thực nhận = đã nhận − đã trả lại; giá trị theo đơn giá của đơn hàng. Hóa đơn ghép = dòng hóa đơn đã ghi sổ được ghép với dòng đơn hàng (đơn vị của đơn hàng).
            {h.invoicedSubtotal > 0 && unmatchedInvoicedAmount > 1 && <> Còn <strong className="text-ink">{fmtMoney(unmatchedInvoicedAmount)}</strong> tiền hàng trên hóa đơn chưa ghép theo dòng{anyMatched ? '' : ' (hóa đơn chỉ ghi tổng hoặc chưa ghép)'}.</>}</>} />
        <div className="overflow-x-auto"><table className="w-full text-left text-sm">
          <caption className="sr-only">Số lượng đặt, nhận, trả lại theo dòng hàng</caption>
          <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
            <th className={th}>#</th><th className={th}>Vật tư</th><th className={`${th} text-right`}>Đặt</th><th className={`${th} text-right`}>Đã nhận</th>
            <th className={`${th} text-right`}>Trả lại</th><th className={`${th} text-right`}>Còn phải giao</th><th className={`${th} text-right`}>Đơn giá</th><th className={`${th} text-right`}>Giá trị nhận</th>
            <th className={`${th} text-right`}>Hóa đơn ghép</th>
          </tr></thead>
          <tbody className="divide-y divide-line">{lines.map(l => (
            <tr key={l.lineNo}>
              <td className={th}>{l.lineNo}</td><td className={th}>{l.materialCode} – {l.materialName}</td>
              <td className={`${th} whitespace-nowrap text-right tabular-nums`}>{fmtNumber(l.quantity)} {l.uomCode}</td>
              <td className={`${th} text-right tabular-nums`}>{fmtNumber(l.receivedQuantity)}{!!l.directQuantity && <span className="block text-xs text-ink-muted">+ giao thẳng {fmtNumber(l.directQuantity)}</span>}</td>
              <td className={`${th} text-right tabular-nums`}>{fmtNumber(l.returnedQuantity)}</td>
              <td className={`${th} text-right tabular-nums ${l.remainingQuantity > 0 ? 'font-medium text-warning' : ''}`}>{fmtNumber(l.remainingQuantity)}</td>
              <td className={`${th} whitespace-nowrap text-right tabular-nums`}>{fmtMoney(l.unitPrice)}</td>
              <td className={`${th} whitespace-nowrap text-right tabular-nums`}>{fmtMoney(l.receivedAmount)}</td>
              <td className={`${th} whitespace-nowrap text-right tabular-nums`}>
                {l.invoicedQuantity > 0 ? <>{fmtNumber(l.invoicedQuantity)} · {fmtMoney(l.invoicedAmount)}</> : <span className="text-ink-muted">—</span>}
                {l.overInvoicedQuantity > 0 && <span className="mt-0.5 block"><Badge tone="danger">Vượt thực nhận {fmtNumber(l.overInvoicedQuantity)} {l.uomCode}</Badge></span>}
              </td>
            </tr>))}</tbody>
        </table></div>
      </Card>
      <div className="grid gap-4 xl:grid-cols-2">
        <Card className="min-w-0">
          <CardHeader title="Phiếu nhập / trả hàng" subtitle="Chỉ phiếu đã ghi sổ được tính vào số đã nhận." />
          {stockDocuments.length === 0 ? <p className="px-4 pb-4 text-sm text-ink-muted">Chưa có phiếu kho nào theo đơn này.</p> : (
            <ul className="divide-y divide-line">{stockDocuments.map(d => (
              <li key={d.id} className="flex flex-wrap items-center gap-2 px-4 py-2 text-sm">
                <Link to={`/stock-documents/${d.id}`} className="font-medium text-primary hover:underline">{d.docNo}</Link>
                <span className="text-ink-muted">{stockDocType[d.docType] ?? d.docType} · {fmtDate(d.docDate)}</span><LabelBadge map={stockDocStatus} status={d.status} />
                <span className="ml-auto whitespace-nowrap tabular-nums">{fmtMoney(d.value)}</span>
              </li>))}</ul>)}
        </Card>
        <Card className="min-w-0">
          <CardHeader title="Hóa đơn mua vào" subtitle="Chỉ hóa đơn đã ghi sổ được tính; số tiền chưa VAT." />
          {invoices.length === 0 ? <p className="px-4 pb-4 text-sm text-ink-muted">Nhà cung cấp chưa xuất hóa đơn cho đơn này.</p> : (
            <ul className="divide-y divide-line">{invoices.map(i => (
              <li key={i.id} className="flex flex-wrap items-center gap-2 px-4 py-2 text-sm">
                <Link to={`/ap-invoices/${i.id}`} className="font-medium text-primary hover:underline">HĐ {i.invoiceLabel}</Link>
                <span className="text-ink-muted">{fmtDate(i.invoiceDate)}{i.status !== 'POSTED' && ' · nháp'}</span>
                <span className="ml-auto text-right"><span className="block whitespace-nowrap tabular-nums">{fmtMoney(i.subtotalAmount)}</span>
                  <span className="block text-xs text-ink-muted">đã trả {fmtMoney(i.paidAmount)} / {fmtMoney(i.totalAmount)} gồm VAT</span>
                  <span className="block text-xs text-ink-muted">{i.lineCount > 0 ? `${i.lineCount} dòng · đã ghép ${fmtMoney(i.matchedAmount)}` : 'chỉ ghi tổng tiền'}</span></span>
              </li>))}</ul>)}
        </Card>
        {discrepancies.length > 0 && <Card className="min-w-0 xl:col-span-2">
          <CardHeader title="Biên bản sai lệch giao nhận" subtitle="Giảm giá chỉ được trừ khi biên bản đã xử lý xong." />
          <ul className="divide-y divide-line">{discrepancies.map(d => (
            <li key={d.id} className="flex flex-wrap items-center gap-2 px-4 py-2 text-sm">
              <Link to={`/receipt-discrepancies/${d.id}`} className="font-medium text-primary hover:underline">{d.discrepancyNo}</Link>
              <span className="text-ink-muted">{fmtDate(d.recordDate)}</span><LabelBadge map={discrepancyStatus} status={d.status} />
              {d.discountAmount > 0 && <span className="ml-auto whitespace-nowrap tabular-nums">giảm {fmtMoney(d.discountAmount)}</span>}
            </li>))}</ul>
        </Card>}
      </div>
    </>
  );
}
