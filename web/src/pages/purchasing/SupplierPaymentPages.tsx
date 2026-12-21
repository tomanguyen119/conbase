import { useEffect, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Ban, Edit3, HandCoins, Send } from 'lucide-react';
import { Alert, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, PageLoader, Select, Textarea, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { EntityPicker } from '../../components/EntityPicker';
import { useCan } from '../../hooks/usePermission';
import { useListState } from '../../hooks/useListState';
import { ApprovalCard, Info, today } from '../../modules/purchasing/shared';
import { poApi, supplierPayApi } from '../../services/procurementApi';
import { HttpError } from '../../services/http';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { PoPaymentPosition, SupplierRequestDetail, SupplierRequestListItem } from '../../types/procurement';
import { P } from '../../types/permissions';
import { fmtDate, fmtMoney, parseNumber } from '../../utils/format';
import { poStatus, supplierRequestStatus, supplierRequestType } from '../../utils/labels';
import { ProcessMapButton, DocumentTraceButton } from '../../modules/processCenter/ProcessButtons';

/** PO statuses on which an advance may be requested (approved, not settled). */
const ADVANCEABLE = ['APPROVED', 'SENT', 'PARTIALLY_RECEIVED', 'RECEIVED'];
const PAYABLE_PO = ['APPROVED', 'SENT', 'PARTIALLY_RECEIVED', 'RECEIVED'];

/** Read-only money/quantity position of a purchase order for supplier payments (shared by the PO tab and the request form). */
export function PoPositionCard({ pos, title = 'Tình hình thanh toán đơn hàng' }: { pos: PoPaymentPosition; title?: string }) {
  return (
    <Card>
      <CardHeader title={title} subtitle={pos.settled ? 'Đơn hàng đã quyết toán – không lập thêm đề nghị.' : undefined} />
      <CardBody>
        <dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <Info label="Giá trị đơn (gồm VAT)"><span className="tabular-nums">{fmtMoney(pos.orderedTotal)}</span></Info>
          <Info label="Đã nhận (chưa VAT)"><span className="tabular-nums">{fmtMoney(pos.receivedSubtotal)}</span>{!!pos.directSubtotal && <span className="block text-xs text-ink-muted">giao thẳng công trình {fmtMoney(pos.directSubtotal)}</span>}{!!pos.directConfirmedSubtotal && <span className="block text-xs text-ink-muted">giao thẳng đã xác nhận (đã ghi chi phí) {fmtMoney(pos.directConfirmedSubtotal)}</span>}</Info>
          <Info label="Giảm giá theo biên bản"><span className="tabular-nums">{fmtMoney(pos.discountValue)}</span></Info>
          <Info label="Đã xuất hóa đơn (chưa VAT)"><span className="tabular-nums">{fmtMoney(pos.invoicedSubtotal)}</span></Info>
          <Info label="Tạm ứng đã đề nghị"><span className="tabular-nums">{fmtMoney(pos.advanceRequested)}</span></Info>
          <Info label="Tạm ứng đã chi"><span className="tabular-nums">{fmtMoney(pos.advancePaid)}</span>{pos.advanceUnpaid > 0 && <span className="block text-xs text-ink-muted">chưa chi {fmtMoney(pos.advanceUnpaid)}</span>}</Info>
          <Info label="Tạm ứng còn phải thu hồi"><span className="tabular-nums">{fmtMoney(pos.advanceOutstanding)}</span>{pos.advanceRecoveryPending > 0 && <span className="block text-xs text-ink-muted">đang chờ duyệt thu hồi {fmtMoney(pos.advanceRecoveryPending)}</span>}</Info>
          <Info label="Hóa đơn đã trả / còn nợ"><span className="tabular-nums">{fmtMoney(pos.invoicePaid)} / {fmtMoney(pos.invoiceOpen)}</span></Info>
        </dl>
      </CardBody>
    </Card>
  );
}

/** W2-03: what approving the settlement posts that needs attention (does not stop it). */
function SettlementWarnings({ items }: { items: string[] }) {
  return <Alert tone="warning"><p className="font-medium">Lưu ý khi quyết toán:</p><ul className="mt-1 list-disc pl-5">{items.map(w => <li key={w}>{w}</li>)}</ul></Alert>;
}

// ------------------------------------------------------------------ list
export default function SupplierPaymentListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const q = useQuery({ queryKey: ['supplier-payments', params], queryFn: () => supplierPayApi.list(params), placeholderData: keepPreviousData });
  const columns: Column<SupplierRequestListItem>[] = [
    { key: 'no', header: 'Số', sortKey: 'requestNo', cell: r => <div><p className="font-medium text-primary">{r.requestNo}</p><p className="text-xs text-ink-muted">{supplierRequestType[r.requestType]} · đơn {r.poNo}</p></div> },
    { key: 'sup', header: 'Nhà cung cấp', sortKey: 'partnerName', cell: r => <span className="block max-w-xs truncate">{r.partnerName}</span> },
    { key: 'prj', header: 'Dự án', sortKey: 'projectName', cell: r => <div className="max-w-xs"><p className="truncate">{r.projectName}</p><p className="text-xs text-ink-muted">{r.projectCode}</p></div>, hideBelow: 'lg' },
    { key: 'date', header: 'Ngày', sortKey: 'requestDate', cell: r => fmtDate(r.requestDate), hideBelow: 'md' },
    { key: 'amt', header: 'Đề nghị chi', sortKey: 'netAmount', align: 'right', cell: r => <span className="whitespace-nowrap tabular-nums">{fmtMoney(r.netAmount)}{r.advanceRecovery > 0 && <span className="block text-xs text-ink-muted">thu hồi TƯ {fmtMoney(r.advanceRecovery)}</span>}</span> },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => <LabelBadge map={supplierRequestStatus} status={r.status} dot /> },
  ];
  return (
    <>
      <PageHeader title="Đề nghị thanh toán nhà cung cấp" subtitle="Tạm ứng, thanh toán theo hóa đơn và quyết toán từng đơn mua hàng. Đề nghị được duyệt sẽ ghi công nợ phải trả; tiền chi qua kế hoạch thanh toán và lệnh chi như các khoản phải trả khác. Lập đề nghị từ tab ‘Thanh toán NCC’ của đơn hàng."  actions={<ProcessMapButton module="procurement" />}/>
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo số, đơn hàng, nhà cung cấp…" label="Tìm đề nghị thanh toán" />
          <Select aria-label="Lọc theo loại" value={(params.requestType as string) ?? ''} onChange={e => update({ requestType: e.target.value })} className="md:w-44">
            <option value="">Mọi loại</option>{Object.entries(supplierRequestType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </Select>
          <Select aria-label="Lọc theo trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="md:w-48">
            <option value="">Mọi trạng thái</option>{Object.entries(supplierRequestStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select>
          {q.data && <p className="text-sm text-ink-muted md:ml-auto">{q.data.total.toLocaleString('vi-VN')} đề nghị</p>}
        </div>
        <DataTable caption="Danh sách đề nghị thanh toán nhà cung cấp" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/supplier-payments/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          empty={<EmptyState icon={<HandCoins className="h-6 w-6" />} title="Chưa có đề nghị" description="Mở một đơn mua hàng đã duyệt, tab ‘Thanh toán NCC’, để lập đề nghị tạm ứng, thanh toán hoặc quyết toán." />}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="font-medium">{r.requestNo}</p><LabelBadge map={supplierRequestStatus} status={r.status} /></div>
              <p className="truncate text-xs text-ink-muted">{supplierRequestType[r.requestType]} · {r.poNo} · {r.partnerName}</p>
              <p className="mt-1 text-sm tabular-nums">{fmtMoney(r.netAmount)}</p>
            </div>
          )} />
      </Card>
    </>
  );
}

// ------------------------------------------------------------------ form
export function SupplierPaymentFormPage() {
  const routeId = useParams().id;
  const editId = routeId ? Number(routeId) : null;
  const [sp] = useSearchParams();
  const nav = useNavigate();
  const qc = useQueryClient();
  const existing = useQuery({ queryKey: ['supplier-payment', editId], queryFn: () => supplierPayApi.get(editId!), enabled: editId != null });
  const req = existing.data;
  const [type, setType] = useState(sp.get('type') && supplierRequestType[sp.get('type')!] ? sp.get('type')! : 'ADVANCE');
  const [po, setPo] = useState<{ id: number | null; label: string | null }>({ id: sp.get('poId') ? Number(sp.get('poId')) : null, label: null });
  const [f, setF] = useState({ requestDate: today(), dueDate: '', description: '', amount: '', recovery: '' });
  const [picked, setPicked] = useState<number[]>([]);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  useCrumb(editId ? `/supplier-payments/${editId}` : '/supplier-payments/new', editId ? req?.requestNo : 'Lập đề nghị');

  useEffect(() => {
    if (!req) return;
    setType(req.requestType); setPo({ id: req.poId, label: `${req.poNo} – ${req.partnerName}` });
    setF({ requestDate: req.requestDate, dueDate: req.dueDate ?? '', description: req.description ?? '', amount: req.requestType === 'ADVANCE' ? String(req.grossAmount) : '', recovery: req.requestType === 'PAYMENT' && req.advanceRecovery ? String(req.advanceRecovery) : '' });
    setPicked(req.items.map(i => i.payableId));
  }, [req]);
  const pos = useQuery({ queryKey: ['po-payment-position', po.id, editId], queryFn: () => supplierPayApi.position(po.id!, editId), enabled: po.id != null && (editId == null || !!req) });
  useEffect(() => { const d = pos.data; if (d && !po.label) setPo(p => ({ ...p, label: `${d.poNo} – ${d.partnerName}` })); }, [pos.data, po.label]);

  const p = pos.data;
  const selectable = (p?.openPayables ?? []).filter(x => x.unscheduled > 0 && !x.inRequestNo);
  const gross = type === 'PAYMENT' ? selectable.filter(x => picked.includes(x.payableId)).reduce((s, x) => s + x.unscheduled, 0) : type === 'ADVANCE' ? parseNumber(f.amount) ?? 0 : 0;
  const maxRecovery = p ? Math.min(Math.max(p.advanceOutstanding, 0), gross) : 0;

  const save = async () => {
    const fe: Record<string, string> = {};
    if (!po.id) fe.poId = 'Chọn đơn mua hàng.';
    if (type === 'PAYMENT' && picked.length === 0) fe.payableIds = 'Chọn ít nhất một hóa đơn.';
    setErrs(fe); if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      const body = {
        requestType: type, poId: po.id!, requestDate: f.requestDate || null, dueDate: f.dueDate || null, description: f.description.trim() || null, rowVersion: req?.rowVersion,
        amount: type === 'ADVANCE' ? parseNumber(f.amount) : null, payableIds: type === 'PAYMENT' ? picked : [], advanceRecovery: type === 'PAYMENT' ? parseNumber(f.recovery) ?? 0 : null,
      };
      const saved = editId ? await supplierPayApi.update(editId, body) : await supplierPayApi.create(body);
      qc.setQueryData(['supplier-payment', saved.id], saved);
      for (const k of ['supplier-payments', 'po-payment-position']) qc.invalidateQueries({ queryKey: [k] });
      toast.success(editId ? 'Đã cập nhật đề nghị.' : `Đã lập ${saved.requestNo}.`); nav(`/supplier-payments/${saved.id}`);
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };

  if (editId && existing.isLoading) return <PageLoader />;
  if (editId && (existing.error || !req)) return <ErrorState error={existing.error} onRetry={() => existing.refetch()} />;
  if (req && req.status !== 'DRAFT') return <Alert tone="warning">Chỉ sửa được đề nghị nháp. <Link to={`/supplier-payments/${req.id}`} className="font-medium underline">Về đề nghị</Link></Alert>;
  return (
    <>
      <PageHeader title={req ? `Sửa ${req.requestNo}` : `Lập đề nghị ${supplierRequestType[type]?.toLowerCase()} nhà cung cấp`}
        subtitle="Số tiền được kiểm tra lại với tình hình đơn hàng khi lưu và khi trình duyệt."
        actions={<><Button variant="secondary" onClick={() => nav(req ? `/supplier-payments/${req.id}` : po.id ? `/purchase-orders/${po.id}?tab=payments` : '/supplier-payments')}>Hủy</Button>
          <Button loading={busy} onClick={save} disabled={!!p && (p.settled || (type === 'SETTLEMENT' && p.settlementBlockers.length > 0))}>Lưu nháp</Button></>} />
      {errs._ && <Alert tone="danger" className="mb-4">{errs._}</Alert>}
      <Card className="mb-4"><CardBody>
        <div className="grid gap-4 sm:grid-cols-6">
          <Field label="Loại đề nghị" className="sm:col-span-2" error={errs.requestType}>
            <Select value={type} disabled={!!req} onChange={e => { setType(e.target.value); setErrs({}); }}>{Object.entries(supplierRequestType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>
          </Field>
          <Field label="Đơn mua hàng" required className="sm:col-span-4" error={errs.poId}>
            {req ? <Input value={po.label ?? ''} disabled /> : (
              <EntityPicker value={po.id} valueLabel={po.label} onChange={(id, l) => { setPo({ id, label: l }); setPicked([]); }} queryKey="po-supplier-pay" placeholder="Tìm số đơn, nhà cung cấp…" emptyText="Không có đơn phù hợp"
                search={async q => (await poApi.list({ search: q, pageSize: 20 })).items.filter(x => PAYABLE_PO.includes(x.status)).map(x => ({ id: x.id, label: `${x.poNo} – ${x.supplierName}`, sub: x.projectName }))} />
            )}
          </Field>
          <Field label="Ngày đề nghị" className="sm:col-span-2" error={errs.requestDate}><Input type="date" value={f.requestDate} onChange={e => setF({ ...f, requestDate: e.target.value })} /></Field>
          <Field label="Hạn thanh toán" className="sm:col-span-2" error={errs.dueDate}><Input type="date" value={f.dueDate} onChange={e => setF({ ...f, dueDate: e.target.value })} /></Field>
          {type === 'ADVANCE' && (
            <Field label="Số tiền tạm ứng" required className="sm:col-span-2" error={errs.amount}
              hint={p ? `Tối đa ${fmtMoney(Math.max(p.orderedTotal - p.advanceRequested, 0))}` : undefined}>
              <Input inputMode="decimal" value={f.amount} onChange={e => setF({ ...f, amount: e.target.value })} />
            </Field>)}
          <Field label="Nội dung" className="sm:col-span-6" error={errs.description}><Textarea value={f.description} maxLength={1000} onChange={e => setF({ ...f, description: e.target.value })} /></Field>
        </div>
      </CardBody></Card>
      {!po.id ? <EmptyState title="Chọn đơn mua hàng để xem tình hình thanh toán" /> : pos.isLoading ? <PageLoader /> : pos.error ? <ErrorState error={pos.error} onRetry={() => pos.refetch()} /> : p && (
        <div className="space-y-4">
          {type === 'ADVANCE' && !ADVANCEABLE.includes(p.poStatus) && <Alert tone="warning">Đơn ở trạng thái {poStatus[p.poStatus]?.label ?? p.poStatus} – chỉ tạm ứng được cho đơn đã duyệt.</Alert>}
          {type === 'PAYMENT' && (
            <Card>
              <CardHeader title="Hóa đơn cần thanh toán" subtitle="Chỉ các hóa đơn mua hàng đã ghi sổ của đơn này, còn phần chưa lên kế hoạch chi và chưa nằm trong đề nghị khác." />
              {errs.payableIds && <Alert tone="danger" className="mx-4 mb-3">{errs.payableIds}</Alert>}
              {p.openPayables.length === 0 ? <EmptyState title="Không có hóa đơn đang nợ" description="Ghi sổ hóa đơn của nhà cung cấp ở mục Công nợ phải trả trước." /> : (
                <ul className="divide-y divide-line">{p.openPayables.map(x => {
                  const disabled = x.unscheduled <= 0 || !!x.inRequestNo;
                  return (
                    <li key={x.payableId} className="px-4 py-3">
                      <label className="flex items-start gap-3 text-sm">
                        <input type="checkbox" className="mt-0.5 h-4 w-4" disabled={disabled} checked={picked.includes(x.payableId)} aria-label={`Chọn hóa đơn ${x.invoiceNo ?? x.payableNo}`}
                          onChange={e => setPicked(ps => (e.target.checked ? [...ps, x.payableId] : ps.filter(i => i !== x.payableId)))} />
                        <span className="min-w-0 flex-1">
                          <span className="font-medium">{x.invoiceNo ?? x.payableNo}</span> <span className="text-ink-muted">· {x.payableNo} · hạn {fmtDate(x.dueDate)}</span>
                          <span className="block text-xs tabular-nums text-ink-muted">Giá trị {fmtMoney(x.amount)} · đã trả {fmtMoney(x.paidAmount)} · đã lên kế hoạch {fmtMoney(x.scheduledAmount)}{x.inRequestNo ? ` · đang trong ${x.inRequestNo}` : ''}</span>
                        </span>
                        <span className="whitespace-nowrap font-medium tabular-nums">{fmtMoney(x.unscheduled)}</span>
                      </label>
                    </li>);
                })}</ul>
              )}
              <CardBody className="border-t border-line">
                <div className="grid gap-4 sm:grid-cols-3">
                  <Info label="Tổng hóa đơn chọn"><span className="tabular-nums">{fmtMoney(gross)}</span></Info>
                  <Field label="Thu hồi tạm ứng" error={errs.advanceRecovery} hint={`Tối đa ${fmtMoney(maxRecovery)}`}>
                    <Input inputMode="decimal" value={f.recovery} onChange={e => setF({ ...f, recovery: e.target.value })} />
                  </Field>
                  <Info label="Đề nghị chi"><span className="tabular-nums">{fmtMoney(gross - (parseNumber(f.recovery) ?? 0))}</span></Info>
                </div>
              </CardBody>
            </Card>)}
          {type === 'SETTLEMENT' && (
            p.settlementBlockers.length > 0 ? (
              <Alert tone="warning"><p className="font-medium">Chưa quyết toán được:</p><ul className="mt-1 list-disc pl-5">{p.settlementBlockers.map(b => <li key={b}>{b}</li>)}</ul></Alert>
            ) : (
              <Alert tone="info">Quyết toán chi phần hóa đơn còn lại chưa lên kế hoạch chi, sau khi thu hồi toàn bộ tạm ứng còn lại ({fmtMoney(p.advanceOutstanding)}). Khi được duyệt, đơn hàng chuyển sang Đã đóng – không nhập kho và không xuất hóa đơn thêm.</Alert>
            ))}
          {type === 'SETTLEMENT' && !!p.settlementWarnings?.length && <SettlementWarnings items={p.settlementWarnings} />}
          <PoPositionCard pos={p} />
        </div>
      )}
    </>
  );
}

// ------------------------------------------------------------------ detail
export function SupplierPaymentDetailPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const nav = useNavigate();
  const q = useQuery({ queryKey: ['supplier-payment', id], queryFn: () => supplierPayApi.get(id) });
  const canOrder = useCan(P.pur.orderManage);
  const canPayable = useCan(P.fin.payableManage);
  const canManage = canOrder || canPayable;
  const [dlg, setDlg] = useState<null | 'submit' | 'cancel'>(null);
  useCrumb(`/supplier-payments/${id}`, q.data?.requestNo);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const r = q.data;
  const set = (d: SupplierRequestDetail) => { qc.setQueryData(['supplier-payment', id], d); for (const k of ['supplier-payments', 'po-payment-position', 'wf-doc', 'po']) qc.invalidateQueries({ queryKey: [k] }); };
  const snapshot = r.requestType === 'SETTLEMENT' && r.orderedValue != null;
  return (
    <>
      <PageHeader title={`Đề nghị ${supplierRequestType[r.requestType]?.toLowerCase()} ${r.requestNo}`}
        meta={<><LabelBadge map={supplierRequestStatus} status={r.status} dot /><span className="text-sm text-ink-muted">Ngày {fmtDate(r.requestDate)}</span></>}
        subtitle={<>Đơn <Link to={`/purchase-orders/${r.poId}?tab=payments`} className="font-medium text-primary hover:underline">{r.poNo}</Link> · {r.partnerName} · Dự án <Link to={`/projects/${r.projectId}`} className="font-medium text-primary hover:underline">{r.projectCode}</Link></>}
        actions={<><DocumentTraceButton type="SUPPLIER_PAYMENT" id={id} />{canManage && r.status === 'DRAFT' && <>
          <Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => nav(`/supplier-payments/${r.id}/edit`)}>Sửa</Button>
          <Button icon={<Send className="h-4 w-4" />} onClick={() => setDlg('submit')}>Trình duyệt</Button>
          <Button variant="ghost" icon={<Ban className="h-4 w-4" />} onClick={() => setDlg('cancel')}>Hủy</Button>
        </>}</>} />
      {r.status === 'CANCELLED' && r.cancelReason && <Alert tone="warning" className="mb-4">Lý do hủy: {r.cancelReason}</Alert>}
      {r.status === 'APPROVED' && <Alert tone="success" className="mb-4">Đã duyệt{r.approvedAt ? ` ngày ${fmtDate(r.approvedAt)}` : ''}. {r.requestType === 'ADVANCE' ? <>Khoản phải trả tạm ứng {r.payableId ? <Link to={`/payables/${r.payableId}`} className="font-medium underline">{r.payableNo}</Link> : null} chờ đưa vào kế hoạch thanh toán.</> : 'Các hóa đơn còn lại chờ đưa vào kế hoạch thanh toán; phần thu hồi tạm ứng đã được bù trừ.'}</Alert>}
      <Card className="mb-4"><CardBody>
        <dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <Info label="Số tiền đề nghị"><span className="tabular-nums">{fmtMoney(r.grossAmount)}</span></Info>
          <Info label="Thu hồi tạm ứng"><span className="tabular-nums">{fmtMoney(r.advanceRecovery)}</span></Info>
          <Info label="Đề nghị chi"><span className="tabular-nums">{fmtMoney(r.netAmount)}</span></Info>
          <Info label="Hạn thanh toán">{fmtDate(r.dueDate)}</Info>
          <Info label="Hợp đồng">{r.contractId ? <Link to={`/contracts/${r.contractId}`} className="text-primary hover:underline">{r.contractNo}</Link> : null}</Info>
          <Info label="Trạng thái đơn"><LabelBadge map={poStatus} status={r.poStatus} /></Info>
          <Info label="Người lập">{r.createdByName}</Info>
        </dl>
        {r.description && <p className="mt-4 whitespace-pre-line border-t border-line pt-3 text-sm">{r.description}</p>}
      </CardBody></Card>
      {snapshot && (
        <Card className="mb-4"><CardHeader title="Số liệu quyết toán" subtitle="Chốt tại thời điểm trình duyệt." /><CardBody>
          <dl className="grid gap-4 sm:grid-cols-3 lg:grid-cols-6">
            <Info label="Giá trị đơn"><span className="tabular-nums">{fmtMoney(r.orderedValue)}</span></Info>
            <Info label="Đã nhận / giao thẳng"><span className="tabular-nums">{fmtMoney(r.receivedValue)}</span></Info>
            <Info label="Giảm giá"><span className="tabular-nums">{fmtMoney(r.discountValue)}</span></Info>
            <Info label="Đã xuất hóa đơn"><span className="tabular-nums">{fmtMoney(r.invoicedValue)}</span></Info>
            <Info label="Tạm ứng đã chi"><span className="tabular-nums">{fmtMoney(r.advancePaid)}</span></Info>
            <Info label="Đã thanh toán"><span className="tabular-nums">{fmtMoney(r.paidValue)}</span></Info>
          </dl>
          {!!r.warnings?.length && <div className="mt-4"><SettlementWarnings items={r.warnings} /></div>}
        </CardBody></Card>)}
      {r.items.length > 0 && (
        <Card className="mb-4"><div className="relative overflow-x-auto"><table className="w-full text-left text-sm">
          <caption className="sr-only">Hóa đơn trong đề nghị</caption>
          <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-4 py-2">Hóa đơn</th><th className="px-4 py-2">Hạn</th><th className="px-4 py-2 text-right">Giá trị</th>
            <th className="px-4 py-2 text-right">Đề nghị</th><th className="px-4 py-2 text-right">Thu hồi TƯ</th></tr></thead>
          <tbody className="divide-y divide-line">{r.items.map(i => (
            <tr key={i.id}>
              <td className="px-4 py-2"><Link to={`/payables/${i.payableId}`} className="text-primary hover:underline">{i.invoiceNo ?? i.payableNo}</Link><span className="block text-xs text-ink-muted">{i.payableNo}</span></td>
              <td className="whitespace-nowrap px-4 py-2">{fmtDate(i.dueDate)}</td>
              <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtMoney(i.payableAmount)}</td>
              <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtMoney(i.amount)}</td>
              <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtMoney(i.recovery)}</td>
            </tr>))}</tbody>
        </table></div></Card>)}
      <ApprovalCard type="SUPPLIER_PAYMENT" id={r.id} title="Phê duyệt đề nghị" />
      <ConfirmDialog open={dlg === 'submit'} onClose={() => setDlg(null)} title="Trình duyệt đề nghị" confirmLabel="Trình duyệt"
        message={`Đề nghị chi ${fmtMoney(r.netAmount)} được kiểm tra lại với tình hình đơn hàng rồi gửi theo quy trình SUPPLIER_PAYMENT.`}
        onConfirm={async () => { set(await supplierPayApi.submit(id)); toast.success('Đã trình duyệt.'); }} />
      <ConfirmDialog open={dlg === 'cancel'} onClose={() => setDlg(null)} title="Hủy đề nghị" confirmLabel="Hủy đề nghị" tone="danger" requireReason
        message="Đề nghị nháp chuyển sang Đã hủy (không xóa)."
        onConfirm={async x => { set(await supplierPayApi.cancel(id, x)); toast.success('Đã hủy đề nghị.'); }} />
    </>
  );
}

/** "Thanh toán NCC" tab of the purchase-order detail page. */
export function PoPaymentsTab({ poId }: { poId: number }) {
  const nav = useNavigate();
  const canOrder = useCan(P.pur.orderManage);
  const canPayable = useCan(P.fin.payableManage);
  const canManage = canOrder || canPayable;
  const pos = useQuery({ queryKey: ['po-payment-position', poId, null], queryFn: () => supplierPayApi.position(poId) });
  const reqs = useQuery({ queryKey: ['supplier-payments', { poId }], queryFn: () => supplierPayApi.list({ poId, pageSize: 50 }) });
  if (pos.isLoading) return <PageLoader />;
  if (pos.error || !pos.data) return <ErrorState error={pos.error} onRetry={() => pos.refetch()} />;
  const p = pos.data;
  const go = (t: string) => nav(`/supplier-payments/new?poId=${poId}&type=${t}`);
  return (
    <div className="space-y-4">
      {canManage && !p.settled && (
        <div className="flex flex-wrap gap-2">
          {ADVANCEABLE.includes(p.poStatus) && <Button variant="secondary" onClick={() => go('ADVANCE')}>Đề nghị tạm ứng</Button>}
          <Button variant="secondary" disabled={p.openPayables.every(x => x.unscheduled <= 0 || !!x.inRequestNo)} onClick={() => go('PAYMENT')}>Đề nghị thanh toán</Button>
          <Button variant="secondary" disabled={p.settlementBlockers.length > 0} onClick={() => go('SETTLEMENT')}>Đề nghị quyết toán</Button>
        </div>)}
      {!p.settled && p.settlementBlockers.length > 0 && (
        <Alert tone="info"><p className="font-medium">Điều kiện quyết toán chưa đủ:</p><ul className="mt-1 list-disc pl-5">{p.settlementBlockers.map(b => <li key={b}>{b}</li>)}</ul></Alert>)}
      {!p.settled && !!p.settlementWarnings?.length && <SettlementWarnings items={p.settlementWarnings} />}
      <PoPositionCard pos={p} />
      <p className="text-sm"><Link to={`/po-matching/${poId}`} className="font-medium text-primary hover:underline">Xem đối chiếu từng phiếu nhập và hóa đơn của đơn này</Link></p>
      <Card>
        <CardHeader title="Các đề nghị của đơn hàng" />
        {reqs.isLoading ? <PageLoader /> : reqs.error ? <ErrorState error={reqs.error} onRetry={() => reqs.refetch()} /> : !reqs.data?.items.length ? <EmptyState title="Chưa có đề nghị" /> : (
          <ul className="divide-y divide-line">{reqs.data.items.map(x => (
            <li key={x.id} className="flex flex-wrap items-center gap-3 px-4 py-2 text-sm">
              <Link to={`/supplier-payments/${x.id}`} className="font-medium text-primary hover:underline">{x.requestNo}</Link>
              <span className="text-ink-muted">{supplierRequestType[x.requestType]} · {fmtDate(x.requestDate)}</span>
              <span className="ml-auto tabular-nums">{fmtMoney(x.netAmount)}</span>
              <LabelBadge map={supplierRequestStatus} status={x.status} />
            </li>))}</ul>
        )}
      </Card>
    </div>
  );
}
