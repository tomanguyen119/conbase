import { useLayoutEffect, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { Ban, BookCheck, Edit3, HandCoins, Plus, Receipt, Wallet } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Textarea } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { ProjectPicker } from '../../components/EntityPicker';
import { InvoiceLinesCard, InvoiceLinesEditor } from './ApInvoiceLines';
import { buildLines, toDrafts, type LineDraft } from '../../modules/finance/invoiceLines';
import { PartnerPicker } from '../../components/PartnerPicker';
import { Can } from '../../components/Can';
import { useCan } from '../../hooks/usePermission';
import { useListState } from '../../hooks/useListState';
import { Info, today } from '../../modules/purchasing/shared';
import { Figures, Money } from '../../modules/finance/shared';
import { useActiveBanks, useFinAction } from '../../modules/finance/hooks';
import { apInvoiceApi, claimApi, payableApi, receivableApi } from '../../services/financeApi';
import { poApi } from '../../services/procurementApi';
import { stockDocApi } from '../../services/operationsApi';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { ApInvoiceDetail, ApInvoiceListItem, PayableListItem, ReceivableDetail, ReceivableListItem } from '../../types/finance';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, parseNumber } from '../../utils/format';
import { debtSource, invoiceStatus, orderStatus, payableStatus, receivableStatus } from '../../utils/labels';
import { ProcessMapButton, DocumentTraceButton } from '../../modules/processCenter/ProcessButtons';

const Overdue = ({ days }: { days: number }) => days > 0 ? <Badge tone="danger">Quá hạn {days} ngày</Badge> : null;

function DebtFilters({ params, update, statuses }: { params: Record<string, unknown>; update: (p: Record<string, string | number | boolean | null | undefined>) => void; statuses: Record<string, { label: string }> }) {
  return (
    <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
      <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm số công nợ, đối tác, diễn giải…" label="Tìm công nợ" />
      <Select aria-label="Lọc nguồn" value={(params.sourceType as string) ?? ''} onChange={e => update({ sourceType: e.target.value })} className="md:w-48">
        <option value="">Mọi nguồn</option>{Object.entries(debtSource).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>
      <Select aria-label="Lọc trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="md:w-44">
        <option value="">Mọi trạng thái</option>{Object.entries(statuses).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select>
      <label className="flex items-center gap-2 whitespace-nowrap text-sm"><input type="checkbox" className="h-4 w-4" checked={!!params.openOnly} onChange={e => update({ openOnly: e.target.checked || undefined })} />Còn phải {statuses === payableStatus ? 'trả' : 'thu'}</label>
    </div>
  );
}

// ---- payables -------------------------------------------------------------------------------------------------------------
export function PayableListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const q = useQuery({ queryKey: ['payables', params], queryFn: () => payableApi.list(params), placeholderData: keepPreviousData });
  const columns: Column<PayableListItem>[] = [
    { key: 'no', header: 'Số', sortKey: 'payableNo', cell: r => <div><p className="font-medium text-primary">{r.payableNo}</p><p className="text-xs text-ink-muted">{debtSource[r.sourceType]}{r.sourceNo ? ` · ${r.sourceNo}` : ''}</p></div> },
    { key: 'partner', header: 'Đối tác', sortKey: 'partnerName', cell: r => <div><p>{r.partnerName}</p><p className="text-xs text-ink-muted">{[r.projectCode, r.contractNo].filter(Boolean).join(' · ')}</p></div> },
    { key: 'amt', header: 'Phải trả', sortKey: 'amount', align: 'right', cell: r => <Money v={r.amount} />, hideBelow: 'md' },
    { key: 'sch', header: 'Đã lên KH', align: 'right', cell: r => <Money v={r.scheduledAmount} />, hideBelow: 'lg' },
    { key: 'paid', header: 'Đã trả', align: 'right', cell: r => <Money v={r.paidAmount} />, hideBelow: 'lg' },
    { key: 'open', header: 'Còn lại', sortKey: 'openAmount', align: 'right', cell: r => <Money v={r.openAmount} strong /> },
    { key: 'due', header: 'Hạn', sortKey: 'dueDate', cell: r => <div>{fmtDate(r.dueDate)} <Overdue days={r.overdueDays} /></div>, hideBelow: 'md' },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => <LabelBadge map={payableStatus} status={r.status} dot /> },
  ];
  return (
    <>
      <PageHeader title="Công nợ phải trả" subtitle="Hình thành từ hồ sơ thanh toán thầu phụ, tạm ứng, hóa đơn mua vào và giữ lại bảo hành. Chỉ được chi qua kế hoạch thanh toán tuần."  actions={<ProcessMapButton module="cash" />}/>
      <Card>
        <DebtFilters params={params} update={update} statuses={payableStatus} />
        <DataTable caption="Danh sách công nợ phải trả" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/payables/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          empty={<EmptyState icon={<Wallet className="h-6 w-6" />} title="Không có công nợ phải trả" />}
          mobileCard={r => <div><div className="flex justify-between gap-2"><p className="font-medium">{r.payableNo}</p><LabelBadge map={payableStatus} status={r.status} /></div>
            <p className="text-xs text-ink-muted">{r.partnerName} · hạn {fmtDate(r.dueDate)}</p><p className="text-sm">Còn <Money v={r.openAmount} strong /> <Overdue days={r.overdueDays} /></p></div>} />
      </Card>
    </>
  );
}

export function PayableDetailPage() {
  const id = Number(useParams().id);
  const q = useQuery({ queryKey: ['payable', id], queryFn: () => payableApi.get(id) });
  const canManage = useCan(P.fin.payableManage);
  const [cancel, setCancel] = useState(false);
  const act = useFinAction();
  useCrumb(`/payables/${id}`, q.data?.payableNo);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const p = q.data;
  const cancellable = canManage && p.status === 'OPEN' && p.scheduledAmount === 0 && p.paidAmount === 0;
  return (
    <>
      <PageHeader title={`Công nợ phải trả ${p.payableNo}`} meta={<><LabelBadge map={payableStatus} status={p.status} dot /><Badge>{debtSource[p.sourceType]}</Badge></>}
        subtitle={<>{p.partnerName}{p.projectId && <> · Dự án <Link to={`/projects/${p.projectId}`} className="text-primary hover:underline">{p.projectCode}</Link></>}
          {p.contractId && <> · HĐ <Link to={`/contracts/${p.contractId}`} className="text-primary hover:underline">{p.contractNo}</Link></>}</>}
        actions={cancellable && <Button variant="secondary" icon={<Ban className="h-4 w-4" />} onClick={() => setCancel(true)}>Hủy công nợ</Button>} />
      {act.err && <Alert tone="danger" className="mb-4">{act.err}</Alert>}
      <div className="grid gap-4 lg:grid-cols-3">
        <Card><CardHeader title="Số tiền" /><CardBody>
          <Figures rows={[
            { label: 'Phải trả', value: p.amount },
            { label: 'Đang trong kế hoạch chi', value: p.scheduledAmount },
            { label: 'Đã trả (ngân hàng xác nhận)', value: p.paidAmount },
            { label: 'Còn phải trả', value: p.openAmount, strong: true },
          ]} />
        </CardBody></Card>
        <Card className="lg:col-span-2"><CardBody><dl className="grid gap-4 sm:grid-cols-2">
          <Info label="Diễn giải">{p.description}</Info>
          <Info label="Hạn thanh toán">{fmtDate(p.dueDate)}</Info>
          <Info label="Hồ sơ thanh toán">{p.paymentClaimId ? <Link to={`/payment-claims/${p.paymentClaimId}`} className="text-primary hover:underline">{p.claimNo}</Link> : null}</Info>
          <Info label="Hóa đơn">{p.apInvoiceId ? <Link to={`/ap-invoices/${p.apInvoiceId}`} className="text-primary hover:underline">{p.invoiceNo}</Link> : null}</Info>
          <Info label="Ngày tạo">{fmtDateTime(p.createdAt)}</Info>
        </dl></CardBody></Card>
      </div>
      <Card className="mt-4"><CardHeader title="Lịch sử chi" />
        {p.payments.length === 0 ? <EmptyState title="Chưa có lệnh chi" description="Đưa công nợ vào kế hoạch thanh toán tuần để lập lệnh chi." /> : (
          <div className="overflow-x-auto"><table className="w-full text-sm">
            <caption className="sr-only">Các lệnh chi của công nợ</caption>
            <thead className="bg-slate-50 text-left text-ink-muted"><tr><th scope="col" className="px-3 py-2">Lệnh chi</th><th scope="col" className="px-3 py-2">Phiếu chi</th>
              <th scope="col" className="px-3 py-2">Ngày chi</th><th scope="col" className="px-3 py-2">Tham chiếu NH</th><th scope="col" className="px-3 py-2 text-right">Số tiền</th><th scope="col" className="px-3 py-2">Trạng thái</th></tr></thead>
            <tbody>{p.payments.map(x => (
              <tr key={x.orderId} className="border-t border-line">
                <td className="px-3 py-2"><Link to={`/payment-orders?orderId=${x.orderId}`} className="text-primary hover:underline">{x.orderNo}</Link></td>
                <td className="px-3 py-2">{x.voucherNo ?? '—'}</td><td className="px-3 py-2">{fmtDate(x.paidDate)}</td><td className="px-3 py-2">{x.bankReference ?? '—'}</td>
                <td className="px-3 py-2 text-right"><Money v={x.amount} /></td><td className="px-3 py-2"><LabelBadge map={orderStatus} status={x.status} /></td>
              </tr>))}</tbody>
          </table></div>)}
      </Card>
      <ConfirmDialog open={cancel} title="Hủy công nợ" tone="danger" confirmLabel="Hủy công nợ" requireReason onClose={() => setCancel(false)}
        message="Chỉ hủy được công nợ chưa lên kế hoạch và chưa chi. Dữ liệu được giữ lại (không xóa)."
        onConfirm={r => payableApi.cancel(p.id, r).then(() => act.run(async () => null, 'Đã hủy công nợ.'))} />
    </>
  );
}

// ---- receivables ----------------------------------------------------------------------------------------------------------
export function ReceivableListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const q = useQuery({ queryKey: ['receivables', params], queryFn: () => receivableApi.list(params), placeholderData: keepPreviousData });
  const columns: Column<ReceivableListItem>[] = [
    { key: 'no', header: 'Số', sortKey: 'receivableNo', cell: r => <div><p className="font-medium text-primary">{r.receivableNo}</p><p className="text-xs text-ink-muted">{debtSource[r.sourceType]}{r.sourceNo ? ` · ${r.sourceNo}` : ''}</p></div> },
    { key: 'partner', header: 'Chủ đầu tư', sortKey: 'partnerName', cell: r => <div><p>{r.partnerName}</p><p className="text-xs text-ink-muted">{[r.projectCode, r.contractNo].filter(Boolean).join(' · ')}</p></div> },
    { key: 'amt', header: 'Phải thu', sortKey: 'amount', align: 'right', cell: r => <Money v={r.amount} />, hideBelow: 'md' },
    { key: 'rec', header: 'Đã thu', align: 'right', cell: r => <Money v={r.receivedAmount} />, hideBelow: 'lg' },
    { key: 'open', header: 'Còn lại', sortKey: 'openAmount', align: 'right', cell: r => <Money v={r.openAmount} strong /> },
    { key: 'due', header: 'Hạn', sortKey: 'dueDate', cell: r => <div>{fmtDate(r.dueDate)} <Overdue days={r.overdueDays} /></div>, hideBelow: 'md' },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => <LabelBadge map={receivableStatus} status={r.status} dot /> },
  ];
  return (
    <>
      <PageHeader title="Công nợ phải thu" subtitle="Hình thành khi chủ đầu tư xác nhận hồ sơ thanh toán; tiền thu được ghi theo chứng từ ngân hàng (mỗi số tham chiếu một lần)."  actions={<ProcessMapButton module="cash" />}/>
      <Card>
        <DebtFilters params={params} update={update} statuses={receivableStatus} />
        <DataTable caption="Danh sách công nợ phải thu" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/receivables/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          empty={<EmptyState icon={<HandCoins className="h-6 w-6" />} title="Không có công nợ phải thu" />}
          mobileCard={r => <div><div className="flex justify-between gap-2"><p className="font-medium">{r.receivableNo}</p><LabelBadge map={receivableStatus} status={r.status} /></div>
            <p className="text-xs text-ink-muted">{r.partnerName} · hạn {fmtDate(r.dueDate)}</p><p className="text-sm">Còn <Money v={r.openAmount} strong /> <Overdue days={r.overdueDays} /></p></div>} />
      </Card>
    </>
  );
}

function ReceiptDialog({ r, open, onClose }: { r: ReceivableDetail; open: boolean; onClose: () => void }) {
  const a = useFinAction(onClose);
  const banks = useActiveBanks(open);
  const [f, setF] = useState({ bank: '', date: today(), amount: '', ref: '', desc: '' });
  useLayoutEffect(() => { if (open) { setF({ bank: '', date: today(), amount: String(r.openAmount), ref: '', desc: '' }); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const submit = () => {
    const v = parseNumber(f.amount);
    if (!f.bank) return a.setErr('Chọn tài khoản nhận tiền.');
    if (v == null || v <= 0 || !Number.isInteger(v) || v > r.openAmount) return a.setErr('Số tiền phải > 0, tính bằng đồng và không vượt số còn phải thu.');
    if (!f.ref.trim()) return a.setErr('Nhập số tham chiếu giao dịch trên sao kê ngân hàng.');
    void a.run(() => receivableApi.receipt(r.id, { bankAccountId: Number(f.bank), txnDate: f.date || null, amount: v, reference: f.ref.trim(), description: f.desc.trim() || null }), 'Đã lập phiếu thu.');
  };
  return (
    <Modal open={open} onClose={onClose} size="md" title={`Ghi nhận tiền về – ${r.receivableNo}`} description="Ghi theo sao kê / giấy báo có của ngân hàng – hệ thống lập phiếu thu cho riêng công nợ này. Một khoản tiền trả cho nhiều công nợ: lập ở màn hình Phiếu thu. Số tham chiếu chỉ được ghi nhận một lần."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={submit}>Ghi nhận</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Tài khoản nhận" required className="sm:col-span-2"><Select value={f.bank} onChange={e => setF({ ...f, bank: e.target.value })}>
          <option value="">Chọn tài khoản…</option>{(banks.data ?? []).map(b => <option key={b.id} value={b.id}>{b.accountCode} – {b.bankName} {b.accountNo}</option>)}</Select></Field>
        <Field label="Số tiền" required hint={`Còn phải thu ${new Intl.NumberFormat('vi-VN').format(r.openAmount)}`}><Input inputMode="numeric" value={f.amount} onChange={e => setF({ ...f, amount: e.target.value })} /></Field>
        <Field label="Ngày tiền về"><Input type="date" max={today()} value={f.date} onChange={e => setF({ ...f, date: e.target.value })} /></Field>
        <Field label="Số tham chiếu ngân hàng" required className="sm:col-span-2"><Input value={f.ref} maxLength={100} onChange={e => setF({ ...f, ref: e.target.value })} /></Field>
        <Field label="Diễn giải" className="sm:col-span-2"><Textarea value={f.desc} onChange={e => setF({ ...f, desc: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

export function ReceivableDetailPage() {
  const id = Number(useParams().id);
  const q = useQuery({ queryKey: ['receivable', id], queryFn: () => receivableApi.get(id) });
  const canManage = useCan(P.fin.receivableManage);
  const [dlg, setDlg] = useState<null | 'receipt' | 'cancel'>(null);
  const act = useFinAction();
  useCrumb(`/receivables/${id}`, q.data?.receivableNo);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const r = q.data;
  const open = r.status === 'OPEN' || r.status === 'PARTIALLY_RECEIVED';
  return (
    <>
      <PageHeader title={`Công nợ phải thu ${r.receivableNo}`} meta={<><LabelBadge map={receivableStatus} status={r.status} dot /><Badge>{debtSource[r.sourceType]}</Badge></>}
        subtitle={<>{r.partnerName} · Dự án <Link to={`/projects/${r.projectId}`} className="text-primary hover:underline">{r.projectCode}</Link>
          {r.contractId && <> · HĐ <Link to={`/contracts/${r.contractId}`} className="text-primary hover:underline">{r.contractNo}</Link></>}</>}
        actions={canManage && open && <>
          {r.receivedAmount === 0 && r.sourceType !== 'PAYMENT_CLAIM' && r.sourceType !== 'AR_INVOICE' && <Button variant="secondary" icon={<Ban className="h-4 w-4" />} onClick={() => setDlg('cancel')}>Hủy</Button>}
          <Button icon={<Receipt className="h-4 w-4" />} onClick={() => setDlg('receipt')}>Ghi nhận tiền về</Button></>} />
      {act.err && <Alert tone="danger" className="mb-4">{act.err}</Alert>}
      <div className="grid gap-4 lg:grid-cols-3">
        <Card><CardHeader title="Số tiền" /><CardBody>
          <Figures rows={[{ label: 'Phải thu', value: r.amount }, { label: 'Đã thu', value: r.receivedAmount }, { label: 'Còn phải thu', value: r.openAmount, strong: true }]} />
        </CardBody></Card>
        <Card className="lg:col-span-2"><CardBody><dl className="grid gap-4 sm:grid-cols-2">
          <Info label="Diễn giải">{r.description}</Info>
          <Info label="Hạn thu">{fmtDate(r.dueDate)}</Info>
          {r.arInvoiceId
            ? <Info label="Hóa đơn bán ra"><Link to={`/ar-invoices/${r.arInvoiceId}`} className="text-primary hover:underline">{r.invoiceNo}</Link></Info>
            : <Info label="Hồ sơ thanh toán">{r.paymentClaimId ? <Link to={`/payment-claims/${r.paymentClaimId}`} className="text-primary hover:underline">{r.claimNo}</Link> : null}</Info>}
          <Info label="Ngày tạo">{fmtDateTime(r.createdAt)}</Info>
        </dl></CardBody></Card>
      </div>
      <Card className="mt-4"><CardHeader title="Các lần thu tiền" />
        {r.receipts.length === 0 ? <EmptyState title="Chưa thu tiền" /> : (
          <ul className="divide-y divide-line">{r.receipts.map(x => (
            <li key={x.id} className="flex flex-wrap items-center justify-between gap-2 px-4 py-2 text-sm">
              <span>{fmtDate(x.txnDate)} · {x.voucherId
                ? <Link to={`/receipt-vouchers/${x.voucherId}`} className="font-medium text-primary hover:underline">{x.voucherNo}</Link>
                : 'Thu trước khi có phiếu thu'} · {x.bankAccountCode} · TC <span className="font-medium">{x.reference}</span></span>
              <span className="flex items-center gap-2"><Money v={x.amount} />{x.status === 'VOID' && <Badge tone="neutral">Đã hủy</Badge>}</span>
            </li>))}</ul>)}
      </Card>
      <ReceiptDialog r={r} open={dlg === 'receipt'} onClose={() => setDlg(null)} />
      <ConfirmDialog open={dlg === 'cancel'} title="Hủy công nợ phải thu" tone="danger" confirmLabel="Hủy công nợ" requireReason onClose={() => setDlg(null)}
        message="Chỉ hủy được công nợ chưa thu tiền. Dữ liệu được giữ lại." onConfirm={x => receivableApi.cancel(r.id, x).then(() => act.run(async () => null, 'Đã hủy công nợ.'))} />
    </>
  );
}

// ---- AP invoices ----------------------------------------------------------------------------------------------------------
function InvoiceFormDialog({ open, onClose, initial, onSaved }: { open: boolean; onClose: () => void; initial?: ApInvoiceDetail; onSaved?: (x: ApInvoiceDetail) => void }) {
  const empty = { partnerId: null as number | null, partner: null as string | null, projectId: null as number | null, project: null as string | null, poId: '', claimId: '', outside: false,
    receiptId: '', direct: false, series: '', no: '', date: today(), subtotal: '', vat: '', due: '', desc: '' };
  const [f, setF] = useState(empty);
  const [lines, setLines] = useState<LineDraft[]>([]);
  const a = useFinAction(onClose);
  useLayoutEffect(() => {
    if (!open) return;
    a.setErr(undefined);
    setLines(initial ? toDrafts(initial.lines) : []);
    setF(initial ? { partnerId: initial.partnerId, partner: initial.partnerName, projectId: initial.projectId, project: `${initial.projectCode} – ${initial.projectName}`,
      poId: initial.poId ? String(initial.poId) : '', claimId: initial.paymentClaimId ? String(initial.paymentClaimId) : '', outside: !!initial.outsideContract,
      receiptId: initial.stockDocumentId ? String(initial.stockDocumentId) : '', direct: !!initial.directCost, series: initial.invoiceSeries ?? '', no: initial.invoiceNo, date: initial.invoiceDate, subtotal: String(initial.subtotalAmount),
      vat: String(initial.vatAmount), due: initial.dueDate ?? '', desc: initial.description ?? '' } : empty);
  }, [open, initial]); // eslint-disable-line react-hooks/exhaustive-deps
  const pos = useQuery({
    queryKey: ['pos', 'for-invoice', f.projectId, f.partnerId], enabled: open && !!f.projectId && !!f.partnerId,
    queryFn: () => poApi.list({ projectId: f.projectId!, supplierPartnerId: f.partnerId!, pageSize: 100 }),
  });
  const usable = (pos.data?.items ?? []).filter(p => ['APPROVED', 'SENT', 'PARTIALLY_RECEIVED', 'RECEIVED', 'CLOSED'].includes(p.status));
  // V060: a subcontractor's invoice bills one of its certified payment claims (the claim already carries the payable, VAT and – via acceptance – the cost)
  const claims = useQuery({
    queryKey: ['claims', 'for-invoice', f.projectId, f.partnerId], enabled: open && !!f.projectId && !!f.partnerId,
    queryFn: () => claimApi.list({ projectId: f.projectId!, partnerId: f.partnerId!, direction: 'PAYABLE', status: 'CERTIFIED', pageSize: 100 }),
  });
  // V104 (H-06): goods of an invoice without order that went into stock by a manual receipt – the cost comes with the issue, not with the invoice
  const noSource = !f.poId && !f.claimId;
  const receipts = useQuery({
    queryKey: ['stock-docs', 'manual-receipts', f.projectId], enabled: open && !!f.projectId && noSource, retry: false,
    queryFn: () => stockDocApi.list({ projectId: f.projectId!, docType: 'RECEIPT', status: 'POSTED', pageSize: 100 }),
  });
  const manualReceipts = (receipts.data?.items ?? []).filter(r => !r.poNo);
  const save = () => {
    const sub = parseNumber(f.subtotal), vat = parseNumber(f.vat) ?? 0;
    if (!f.partnerId || !f.projectId) return a.setErr('Chọn nhà cung cấp và dự án.');
    if (!f.no.trim()) return a.setErr('Nhập số hóa đơn.');
    if (sub == null || sub <= 0 || vat < 0) return a.setErr('Tiền hàng phải > 0, VAT không âm.');
    const built = buildLines(lines);
    if (typeof built === 'string') return a.setErr(built);
    const body = { partnerId: f.partnerId, projectId: f.projectId, poId: f.poId ? Number(f.poId) : null, paymentClaimId: f.claimId ? Number(f.claimId) : null,
      outsideContract: !f.poId && !f.claimId && f.outside,
      stockDocumentId: noSource && f.receiptId ? Number(f.receiptId) : null, directCost: noSource && !f.receiptId && f.direct, invoiceSeries: f.series.trim() || null, invoiceNo: f.no.trim(), invoiceDate: f.date,
      subtotalAmount: sub, vatAmount: vat, dueDate: f.due || null, description: f.desc.trim() || null, rowVersion: initial?.rowVersion ?? null,
      lines: built.length > 0 ? built : null };
    void a.run(() => initial ? apInvoiceApi.update(initial.id, body) : apInvoiceApi.create(body), initial ? 'Đã cập nhật hóa đơn.' : 'Đã nhập hóa đơn.').then(x => x && onSaved?.(x));
  };
  return (
    <Modal open={open} onClose={onClose} size="xl" title={initial ? `Sửa hóa đơn ${initial.invoiceNo}` : 'Nhập hóa đơn mua vào'}
      description="Hóa đơn theo đơn mua hàng không được vượt giá trị đơn hàng; hóa đơn của thầu phụ gắn với hồ sơ thanh toán đã duyệt; mỗi số hóa đơn của một đối tác chỉ ghi nhận một lần."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={save}>Lưu</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Nhà cung cấp" required><PartnerPicker role="VENDOR" value={f.partnerId} valueLabel={f.partner} onChange={(id, l) => setF({ ...f, partnerId: id, partner: l, poId: '', claimId: '' })} /></Field>
        <Field label="Dự án" required><ProjectPicker value={f.projectId} valueLabel={f.project} onChange={(id, l) => setF({ ...f, projectId: id, project: l, poId: '', claimId: '' })} /></Field>
        <Field label="Đơn mua hàng" hint="Bỏ trống cả đơn hàng và hồ sơ: chi phí trực tiếp (ghi vào chi phí thực hiện khi ghi sổ)">
          <Select value={f.poId} disabled={!f.projectId || !f.partnerId || !!f.claimId} onChange={e => { setF({ ...f, poId: e.target.value }); setLines(ls => ls.map(l => ({ ...l, matches: [] }))); }}>
            <option value="">— Không theo đơn hàng —</option>{usable.map(p => <option key={p.id} value={p.id}>{p.poNo} – {new Intl.NumberFormat('vi-VN').format(p.subtotalAmount)} (chưa VAT)</option>)}</Select></Field>
        <Field label="Hồ sơ thanh toán (hợp đồng)" hint="Hóa đơn của thầu phụ / hợp đồng: chỉ là chứng từ thuế của hồ sơ – không tạo thêm công nợ, không ghi chi phí lần nữa">
          <Select value={f.claimId} disabled={!f.projectId || !f.partnerId || !!f.poId} onChange={e => setF({ ...f, claimId: e.target.value })}>
            <option value="">— Không theo hồ sơ —</option>{(claims.data?.items ?? []).map(c => <option key={c.id} value={c.id}>{c.claimNo} · HĐ {c.contractNo} – {new Intl.NumberFormat('vi-VN').format(c.grossAmount - c.deductions)} (chưa VAT)</option>)}</Select></Field>
        {!f.poId && !f.claimId && <label className="flex items-start gap-2 text-sm sm:col-span-2"><input type="checkbox" className="mt-0.5 h-4 w-4" checked={f.outside} onChange={e => setF({ ...f, outside: e.target.checked })} />
          <span>Hàng hóa / dịch vụ <strong>ngoài hợp đồng</strong> – bắt buộc khi đối tác có hợp đồng chi phí trên dự án này (nếu hóa đơn thuộc hợp đồng, chọn hồ sơ thanh toán để không tính chi phí hai lần).</span></label>}
        {noSource && <Field label="Phiếu nhập kho thủ công" className="sm:col-span-2" hint="Hàng của hóa đơn đã nhập kho bằng phiếu nhập không theo đơn: chi phí tính khi xuất kho, hóa đơn chỉ ghi phần chênh lệch giá">
          <Select value={f.receiptId} disabled={!f.projectId} onChange={e => setF({ ...f, receiptId: e.target.value, direct: e.target.value ? false : f.direct })}>
            <option value="">— Không gắn phiếu nhập —</option>
            {f.receiptId && !manualReceipts.some(r => String(r.id) === f.receiptId) && <option value={f.receiptId}>{initial?.stockDocNo ?? `#${f.receiptId}`}</option>}
            {manualReceipts.map(r => <option key={r.id} value={r.id}>{r.docNo} · {r.warehouseName} – {new Intl.NumberFormat('vi-VN').format(r.totalAmount)}</option>)}</Select></Field>}
        {noSource && !f.receiptId && <label className="flex items-start gap-2 text-sm sm:col-span-2"><input type="checkbox" className="mt-0.5 h-4 w-4" checked={f.direct} onChange={e => setF({ ...f, direct: e.target.checked })} />
          <span><strong>Chi phí trực tiếp</strong> (dịch vụ / vật tư dùng thẳng tại công trường, không nhập kho) – bắt buộc khi dự án còn phiếu nhập kho thủ công chưa có hóa đơn, để không tính chi phí vật tư hai lần.</span></label>}
        <Field label="Ký hiệu"><Input value={f.series} maxLength={20} onChange={e => setF({ ...f, series: e.target.value })} /></Field>
        <Field label="Số hóa đơn" required><Input value={f.no} maxLength={50} onChange={e => setF({ ...f, no: e.target.value })} /></Field>
        <Field label="Ngày hóa đơn" required><Input type="date" max={today()} value={f.date} onChange={e => setF({ ...f, date: e.target.value })} /></Field>
        <Field label="Hạn thanh toán" hint="Mặc định 30 ngày"><Input type="date" value={f.due} onChange={e => setF({ ...f, due: e.target.value })} /></Field>
        <Field label="Tiền hàng (chưa VAT)" required><Input inputMode="decimal" value={f.subtotal} onChange={e => setF({ ...f, subtotal: e.target.value })} /></Field>
        <Field label="Tiền VAT"><Input inputMode="decimal" value={f.vat} onChange={e => setF({ ...f, vat: e.target.value })} /></Field>
        <Field label="Diễn giải" className="sm:col-span-2"><Textarea value={f.desc} onChange={e => setF({ ...f, desc: e.target.value })} /></Field>
      </div>
      <InvoiceLinesEditor lines={lines} setLines={setLines} subtotal={parseNumber(f.subtotal)} vat={parseNumber(f.vat) ?? 0}
        onUseTotals={(amount, vat) => setF(x => ({ ...x, subtotal: String(amount), vat: String(vat) }))} />
    </Modal>
  );
}

export function ApInvoiceListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const q = useQuery({ queryKey: ['ap-invoices', params], queryFn: () => apInvoiceApi.list(params), placeholderData: keepPreviousData });
  const [open, setOpen] = useState(false);
  const columns: Column<ApInvoiceListItem>[] = [
    { key: 'no', header: 'Hóa đơn', sortKey: 'invoiceNo', cell: r => <span className="font-medium text-primary">{r.invoiceSeries ? `${r.invoiceSeries}/` : ''}{r.invoiceNo}</span> },
    { key: 'partner', header: 'Nhà cung cấp', sortKey: 'partnerName', cell: r => <div><p>{r.partnerName}</p><p className="text-xs text-ink-muted">{r.projectCode}{r.poNo ? ` · ${r.poNo}` : ''}{r.claimNo ? ` · ${r.claimNo}` : ''}</p></div> },
    { key: 'date', header: 'Ngày', sortKey: 'invoiceDate', cell: r => fmtDate(r.invoiceDate), hideBelow: 'md' },
    { key: 'total', header: 'Tổng tiền', sortKey: 'totalAmount', align: 'right', cell: r => <Money v={r.totalAmount} /> },
    { key: 'pay', header: 'Công nợ', cell: r => r.payableNo ?? '—', hideBelow: 'lg' },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => <LabelBadge map={invoiceStatus} status={r.status} dot /> },
  ];
  return (
    <>
      <PageHeader title="Hóa đơn mua vào" subtitle="Ghi sổ hóa đơn tạo công nợ phải trả nhà cung cấp."
        actions={<><ProcessMapButton module="procurement" />{<Can perm={P.fin.payableManage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Nhập hóa đơn</Button></Can>}</>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm số hóa đơn, nhà cung cấp…" label="Tìm hóa đơn" />
          <Select aria-label="Lọc trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="md:w-44">
            <option value="">Mọi trạng thái</option>{Object.entries(invoiceStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select>
        </div>
        <DataTable caption="Danh sách hóa đơn mua vào" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/ap-invoices/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          empty={<EmptyState icon={<Receipt className="h-6 w-6" />} title="Chưa có hóa đơn" />}
          mobileCard={r => <div><div className="flex justify-between gap-2"><p className="font-medium">{r.invoiceNo}</p><LabelBadge map={invoiceStatus} status={r.status} /></div>
            <p className="text-xs text-ink-muted">{r.partnerName} · {fmtDate(r.invoiceDate)}</p><p className="text-sm"><Money v={r.totalAmount} /></p></div>} />
      </Card>
      <InvoiceFormDialog open={open} onClose={() => setOpen(false)} onSaved={x => nav(`/ap-invoices/${x.id}`)} />
    </>
  );
}

export function ApInvoiceDetailPage() {
  const id = Number(useParams().id);
  const q = useQuery({ queryKey: ['ap-invoice', id], queryFn: () => apInvoiceApi.get(id) });
  const canManage = useCan(P.fin.payableManage);
  const [dlg, setDlg] = useState<null | 'edit' | 'post' | 'cancel'>(null);
  const act = useFinAction();
  useCrumb(`/ap-invoices/${id}`, q.data?.invoiceNo);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const i = q.data;
  return (
    <>
      <PageHeader title={`Hóa đơn ${i.invoiceSeries ? `${i.invoiceSeries}/` : ''}${i.invoiceNo}`} meta={<LabelBadge map={invoiceStatus} status={i.status} dot />}
        subtitle={<>{i.partnerName} · Dự án <Link to={`/projects/${i.projectId}`} className="text-primary hover:underline">{i.projectCode}</Link>
          {i.poId && <> · Đơn hàng <Link to={`/purchase-orders/${i.poId}`} className="text-primary hover:underline">{i.poNo}</Link></>}
          {i.paymentClaimId && <> · Hồ sơ thanh toán <Link to={`/payment-claims/${i.paymentClaimId}`} className="text-primary hover:underline">{i.claimNo}</Link>
            {i.contractId && <> (HĐ <Link to={`/contracts/${i.contractId}`} className="text-primary hover:underline">{i.contractNo}</Link>)</>}</>}
          {i.outsideContract && <> · Ngoài hợp đồng</>}
          {i.stockDocumentId && <> · Phiếu nhập <Link to={`/stock-documents/${i.stockDocumentId}`} className="text-primary hover:underline">{i.stockDocNo}</Link></>}
          {i.directCost && <> · Chi phí trực tiếp</>}</>}
        actions={<><DocumentTraceButton type="AP_INVOICE" id={id} />{canManage && <>
          {i.status === 'DRAFT' && <><Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setDlg('edit')}>Sửa</Button>
            <Button icon={<BookCheck className="h-4 w-4" />} onClick={() => setDlg('post')}>Ghi sổ</Button></>}
          {(i.status === 'DRAFT' || (i.status === 'POSTED' && !i.payablePaid)) && <Button variant="secondary" icon={<Ban className="h-4 w-4" />} onClick={() => setDlg('cancel')}>Hủy</Button>}
        </>}</>} />
      {act.err && <Alert tone="danger" className="mb-4">{act.err}</Alert>}
      <div className="grid gap-4 lg:grid-cols-3">
        <Card><CardHeader title="Số tiền" /><CardBody>
          <Figures rows={[{ label: 'Tiền hàng', value: i.subtotalAmount }, { label: 'VAT', value: i.vatAmount }, { label: 'Tổng thanh toán', value: i.totalAmount, strong: true },
            ...(i.poSubtotal != null ? [{ label: `Giá trị đơn hàng ${i.poNo} (chưa VAT)`, value: i.poSubtotal }] : [])]} />
        </CardBody></Card>
        <Card className="lg:col-span-2"><CardBody><dl className="grid gap-4 sm:grid-cols-2">
          <Info label="Ngày hóa đơn">{fmtDate(i.invoiceDate)}</Info>
          <Info label="Hạn thanh toán">{fmtDate(i.dueDate)}</Info>
          <Info label="Diễn giải">{i.description}</Info>
          <Info label="Công nợ phải trả">{i.payableId ? <Link to={`/payables/${i.payableId}`} className="text-primary hover:underline">{i.payableNo}</Link>
            : i.paymentClaimId ? `Theo hồ sơ thanh toán ${i.claimNo}` : null}</Info>
        </dl></CardBody></Card>
      </div>
      <InvoiceLinesCard invoice={i} canMatch={canManage} />
      <InvoiceFormDialog open={dlg === 'edit'} onClose={() => setDlg(null)} initial={i} />
      <ConfirmDialog open={dlg === 'post'} title="Ghi sổ hóa đơn" confirmLabel="Ghi sổ" onClose={() => setDlg(null)}
        message={i.paymentClaimId ? `Hóa đơn là chứng từ thuế của hồ sơ ${i.claimNo}: không tạo công nợ và không ghi chi phí (đã ghi khi nghiệm thu và duyệt hồ sơ).`
          : i.poId ? 'Tạo công nợ phải trả. Tổng hóa đơn của đơn hàng không được vượt giá trị đơn hàng.' : 'Tạo công nợ phải trả và ghi chi phí thực hiện cho dự án.'}
        onConfirm={() => apInvoiceApi.post(i.id).then(() => act.run(async () => null, 'Đã ghi sổ hóa đơn.'))} />
      <ConfirmDialog open={dlg === 'cancel'} title="Hủy hóa đơn" tone="danger" confirmLabel="Hủy hóa đơn" requireReason onClose={() => setDlg(null)}
        message="Hóa đơn đã ghi sổ chỉ hủy được khi công nợ chưa chi; bút toán chi phí sẽ được đảo." onConfirm={r => apInvoiceApi.cancel(i.id, r).then(() => act.run(async () => null, 'Đã hủy hóa đơn.'))} />
    </>
  );
}
