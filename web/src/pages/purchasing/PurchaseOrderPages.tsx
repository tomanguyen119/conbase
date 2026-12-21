import { useLayoutEffect, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Ban, ClipboardX, Edit3, PackageCheck, PackageMinus, Send, Truck } from 'lucide-react';
import { Alert, Button, Card, CardBody, ErrorState, Field, Input, Modal, PageLoader, Select, Tabs, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { useCan } from '../../hooks/usePermission';
import { useListState } from '../../hooks/useListState';
import { AdjustmentLines } from '../../modules/purchasing/AdjustmentLines';
import { ApprovalCard, Info, today } from '../../modules/purchasing/shared';
import { poApi } from '../../services/procurementApi';
import { ReceiveFromPoDialog, StockDocFormDialog } from '../inventory/InventoryPages';
import { DeliveriesTab } from '../../modules/purchasing/DeliveriesTab';
import { blank } from '../inventory/stockLines';
import { PoPaymentsTab } from './SupplierPaymentPages';
import { HttpError } from '../../services/http';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { PoDetail, PoListItem } from '../../types/procurement';
import { P } from '../../types/permissions';
import { fmtDate, fmtMoney, fmtNumber, parseNumber } from '../../utils/format';
import { poStatus } from '../../utils/labels';
import { RecordTasksPanel } from '../../modules/work/RecordTasksPanel';
import { ProcessMapButton, DocumentTraceButton } from '../../modules/processCenter/ProcessButtons';

/** Statuses whose value is a cost commitment (mirrors PoStatus.Committed). */
const committed = ['APPROVED', 'SENT', 'PARTIALLY_RECEIVED', 'RECEIVED', 'CLOSED'];

export default function PoListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const q = useQuery({ queryKey: ['pos', params], queryFn: () => poApi.list(params), placeholderData: keepPreviousData });
  const columns: Column<PoListItem>[] = [
    { key: 'no', header: 'Số', sortKey: 'poNo', cell: r => <div><p className="font-medium text-primary">{r.poNo}</p>{r.rfqNo && <p className="text-xs text-ink-muted">từ {r.rfqNo}</p>}</div> },
    { key: 'sup', header: 'Nhà cung cấp', sortKey: 'supplierName', cell: r => <span className="block max-w-xs truncate">{r.supplierName}</span> },
    { key: 'prj', header: 'Dự án', sortKey: 'projectName', cell: r => <div className="max-w-xs"><p className="truncate">{r.projectName}</p><p className="text-xs text-ink-muted">{r.projectCode}</p></div>, hideBelow: 'lg' },
    { key: 'date', header: 'Ngày đặt', sortKey: 'orderDate', cell: r => fmtDate(r.orderDate), hideBelow: 'md' },
    { key: 'amt', header: 'Tổng (gồm VAT)', sortKey: 'totalAmount', align: 'right', cell: r => <span className="whitespace-nowrap tabular-nums">{fmtMoney(r.totalAmount, r.currencyCode)}</span> },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => <LabelBadge map={poStatus} status={r.status} dot /> },
  ];
  return (
    <>
      <PageHeader title="Đơn hàng nhà cung cấp" subtitle="Lập từ kết quả chọn nhà cung cấp hoặc từ phiếu yêu cầu vật tư đã duyệt. Giá trị (chưa VAT) ghi vào sổ chi phí cam kết khi đơn được duyệt."  actions={<ProcessMapButton module="procurement" />}/>
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo số, NCC, dự án…" label="Tìm đơn mua hàng" />
          <Select aria-label="Lọc theo trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="md:w-52">
            <option value="">Mọi trạng thái</option>{Object.entries(poStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select>
          {q.data && <p className="text-sm text-ink-muted md:ml-auto">{q.data.total.toLocaleString('vi-VN')} đơn</p>}
        </div>
        <DataTable caption="Danh sách đơn mua hàng" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/purchase-orders/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="font-medium">{r.poNo}</p><LabelBadge map={poStatus} status={r.status} /></div>
              <p className="truncate text-xs text-ink-muted">{r.supplierName} · {r.projectCode} · {fmtDate(r.orderDate)}</p>
              <p className="mt-1 text-sm tabular-nums">{fmtMoney(r.totalAmount, r.currencyCode)}</p>
            </div>
          )} />
      </Card>
    </>
  );
}

/** Draft PO from an approved award (remaining awarded quantity at awarded prices). Used from the RFQ page. */
export function PoFromAwardDialog({ awardId, open, onClose }: { awardId: number; open: boolean; onClose: () => void }) {
  const nav = useNavigate();
  const [f, setF] = useState({ orderDate: today(), delivery: '', terms: '' });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const save = async () => {
    setBusy(true); setErr(undefined);
    try {
      const po = await poApi.fromAward(awardId, { orderDate: f.orderDate || null, expectedDeliveryDate: f.delivery || null, paymentTerms: f.terms.trim() || null });
      toast.success(`Đã tạo ${po.poNo} (nháp).`); nav(`/purchase-orders/${po.id}`);
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="sm" title="Lập đơn mua hàng từ kết quả chọn" description="Đơn lấy khối lượng còn lại theo đơn giá & VAT đã chọn; điều khoản thanh toán mặc định theo báo giá."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Tạo đơn nháp</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="space-y-4">
        <Field label="Ngày đặt"><Input type="date" value={f.orderDate} onChange={e => setF({ ...f, orderDate: e.target.value })} /></Field>
        <Field label="Ngày giao dự kiến"><Input type="date" value={f.delivery} onChange={e => setF({ ...f, delivery: e.target.value })} /></Field>
        <Field label="Điều khoản thanh toán" hint="Bỏ trống để dùng điều khoản trong báo giá"><Input value={f.terms} onChange={e => setF({ ...f, terms: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

function PoEditDialog({ po, open, onClose, onSaved }: { po: PoDetail; open: boolean; onClose: () => void; onSaved: (p: PoDetail) => void }) {
  const [f, setF] = useState({ orderDate: '', delivery: '', terms: '' });
  const [lines, setLines] = useState<{ id: number; quantity: string; unitPrice: string; vatRate: string }[]>([]);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (!open) return;
    setErrs({}); setF({ orderDate: po.orderDate, delivery: po.expectedDeliveryDate ?? '', terms: po.paymentTerms ?? '' });
    setLines(po.lines.map(l => ({ id: l.id, quantity: String(l.quantity), unitPrice: String(l.unitPrice), vatRate: String(l.vatRate) })));
  }, [open, po]);
  const fromAward = po.rfqAwardId != null;
  const fixedPrice = fromAward || po.contractId != null;
  const save = async () => {
    setBusy(true); setErrs({});
    try {
      const saved = await poApi.update(po.id, {
        projectId: po.projectId, supplierPartnerId: po.supplierPartnerId, rfqAwardId: po.rfqAwardId, orderDate: f.orderDate || null, expectedDeliveryDate: f.delivery || null,
        currencyCode: po.currencyCode, paymentTerms: f.terms.trim() || null, rowVersion: po.rowVersion, contractId: po.contractId, deliveryWarehouseId: po.deliveryWarehouseId,
        lines: po.lines.map((l, i) => ({
          materialId: l.materialId, description: l.description, quantity: parseNumber(lines[i]!.quantity) ?? 0, unitPrice: parseNumber(lines[i]!.unitPrice) ?? 0,
          vatRate: parseNumber(lines[i]!.vatRate) ?? 0, prLineId: l.prLineId, awardLineId: l.awardLineId, boqItemId: l.boqItemId, costCodeId: l.costCodeId, uomId: l.uomId,
        })),
      });
      toast.success('Đã cập nhật đơn hàng.'); onSaved(saved); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="xl" title={`Sửa ${po.poNo}`} description={fromAward ? 'Đơn từ kết quả chọn: đơn giá và VAT cố định theo kết quả, chỉ giảm được khối lượng. Chiết khấu / vận chuyển / chi phí khác của báo giá được tính lại theo tỷ lệ khối lượng đặt khi lưu.' : fixedPrice ? 'Đơn theo hợp đồng nguyên tắc: đơn giá và VAT lấy theo bảng giá đã ký.' : 'Khối lượng không vượt phần còn lại của đề nghị mua.'}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-3">
        <Field label="Ngày đặt" error={errs.orderDate}><Input type="date" value={f.orderDate} onChange={e => setF({ ...f, orderDate: e.target.value })} /></Field>
        <Field label="Ngày giao dự kiến" error={errs.expectedDeliveryDate}><Input type="date" value={f.delivery} onChange={e => setF({ ...f, delivery: e.target.value })} /></Field>
        <Field label="Điều khoản thanh toán" error={errs.paymentTerms}><Input value={f.terms} onChange={e => setF({ ...f, terms: e.target.value })} /></Field>
      </div>
      <ol className="mt-4 space-y-3">{po.lines.map((l, i) => lines[i] && (
        <li key={l.id} className="grid gap-3 rounded-lg border border-line p-3 sm:grid-cols-12">
          <p className="text-sm sm:col-span-12"><span className="font-mono text-xs">{l.materialCode}</span> {l.materialName} <span className="text-ink-muted">({l.uomCode})</span></p>
          <Field label="Số lượng" className="sm:col-span-4" error={errs[`lines[${i}].quantity`]}><Input inputMode="decimal" value={lines[i]!.quantity} onChange={e => setLines(ls => ls.map((x, j) => (j === i ? { ...x, quantity: e.target.value } : x)))} /></Field>
          <Field label="Đơn giá" className="sm:col-span-4" error={errs[`lines[${i}].unitPrice`]}><Input inputMode="decimal" disabled={fixedPrice} value={lines[i]!.unitPrice} onChange={e => setLines(ls => ls.map((x, j) => (j === i ? { ...x, unitPrice: e.target.value } : x)))} /></Field>
          <Field label="VAT (%)" className="sm:col-span-4" error={errs[`lines[${i}].vatRate`]}><Input inputMode="decimal" disabled={fixedPrice} value={lines[i]!.vatRate} onChange={e => setLines(ls => ls.map((x, j) => (j === i ? { ...x, vatRate: e.target.value } : x)))} /></Field>
        </li>))}</ol>
    </Modal>
  );
}

export function PoDetailPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const [sp, setSp] = useSearchParams();
  const tab = sp.get('tab') ?? 'lines';
  const q = useQuery({ queryKey: ['po', id], queryFn: () => poApi.get(id) });
  const canManage = useCan(P.pur.orderManage);
  const canStock = useCan(P.inv.stockPost);
  const canTasks = useCan(P.work.view); // phase 6 (V089): tasks following this order
  const canPay = useCan(P.pur.orderView);
  const canPayView = useCan(P.fin.payableView);
  const nav = useNavigate();
  const [dlg, setDlg] = useState<null | 'edit' | 'submit' | 'send' | 'cancel' | 'receive' | 'return'>(null);
  const [receiveDelivery, setReceiveDelivery] = useState<number | null>(null);
  const canStockView = useCan(P.inv.stockView);
  useCrumb(`/purchase-orders/${id}`, q.data?.poNo);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const po = q.data;
  const set = (d: PoDetail) => {
    qc.setQueryData(['po', id], d);
    for (const k of ['pos', 'wf-doc', 'pr', 'cost-summary', 'ledger']) qc.invalidateQueries({ queryKey: [k] });
  };
  const received = po.lines.some(l => l.receivedQuantity > 0);
  const showPay = (canPay || canPayView) && committed.includes(po.status);
  const showDeliveries = (canPay || canStockView) && committed.includes(po.status);
  const cancellable = po.status === 'DRAFT' || ((po.status === 'APPROVED' || po.status === 'SENT') && !received);
  return (
    <>
      <PageHeader title={`Đơn mua hàng ${po.poNo}`} meta={<><LabelBadge map={poStatus} status={po.status} dot /><span className="text-sm text-ink-muted">Ngày đặt {fmtDate(po.orderDate)}</span></>}
        subtitle={<>Nhà cung cấp <Link to={`/vendors/${po.supplierPartnerId}`} className="font-medium text-primary hover:underline">{po.supplierName}</Link> · Dự án <Link to={`/projects/${po.projectId}`} className="font-medium text-primary hover:underline">{po.projectCode}</Link></>}
        actions={<><DocumentTraceButton type="PURCHASE_ORDER" id={po.id} />{<>
          {canStock && ['APPROVED', 'SENT', 'PARTIALLY_RECEIVED'].includes(po.status) && <Button variant="secondary" icon={<PackageCheck className="h-4 w-4" />} onClick={() => setDlg('receive')}>Nhập kho</Button>}
          {canStock && ['APPROVED', 'SENT', 'PARTIALLY_RECEIVED', 'RECEIVED'].includes(po.status) && <Button variant="secondary" icon={<ClipboardX className="h-4 w-4" />} onClick={() => nav(`/receipt-discrepancies/new?poId=${po.id}`)}>Biên bản sai lệch</Button>}
          {canStock && received && <Button variant="secondary" icon={<PackageMinus className="h-4 w-4" />} onClick={() => setDlg('return')}>Trả hàng NCC</Button>}
          {canManage && <>
          {po.status === 'DRAFT' && <><Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setDlg('edit')}>Sửa</Button><Button icon={<Send className="h-4 w-4" />} onClick={() => setDlg('submit')}>Trình duyệt</Button></>}
          {po.status === 'APPROVED' && <Button icon={<Truck className="h-4 w-4" />} onClick={() => setDlg('send')}>Gửi nhà cung cấp</Button>}
          {cancellable && <Button variant="ghost" icon={<Ban className="h-4 w-4" />} onClick={() => setDlg('cancel')}>Hủy đơn</Button>}
          </>}
        </>}</>} />
      {committed.includes(po.status) && (
        <Alert tone={po.ledgerCommitted === po.subtotalAmount ? 'success' : 'danger'} className="mb-4">
          Sổ chi phí cam kết: {fmtMoney(po.ledgerCommitted, po.currencyCode)} {po.ledgerCommitted === po.subtotalAmount ? '— khớp giá trị đơn (chưa VAT).' : `— KHÔNG khớp giá trị đơn ${fmtMoney(po.subtotalAmount, po.currencyCode)}.`}
        </Alert>
      )}
      <Card className="mb-4"><CardBody>
        <dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-5">
          <Info label="Giá trị chưa VAT"><span className="tabular-nums">{fmtMoney(po.subtotalAmount, po.currencyCode)}</span></Info>
          <Info label="VAT"><span className="tabular-nums">{fmtMoney(po.vatAmount, po.currencyCode)}</span></Info>
          <Info label="Tổng cộng"><span className="tabular-nums">{fmtMoney(po.totalAmount, po.currencyCode)}</span></Info>
          <Info label="Giao dự kiến">{fmtDate(po.expectedDeliveryDate)}</Info>
          <Info label="Nguồn">{po.rfqId ? <Link to={`/rfqs/${po.rfqId}`} className="text-primary hover:underline">{po.rfqNo}</Link> : po.contractId ? <>HĐ nguyên tắc <Link to={`/contracts/${po.contractId}`} className="text-primary hover:underline">{po.contractNo}</Link></> : 'Đề nghị mua trực tiếp'}</Info>
          <Info label="Kho nhận">{po.deliveryWarehouseId ? <Link to={`/warehouses/${po.deliveryWarehouseId}`} className="text-primary hover:underline">{po.deliveryWarehouseName}</Link> : null}</Info>
          <Info label="Thanh toán">{po.paymentTerms}</Info>
          <Info label="MST nhà cung cấp">{po.supplierTaxCode}</Info>
          <Info label="Người lập">{po.createdByName}</Info>
        </dl>
      </CardBody></Card>
      <Tabs idPrefix="po" value={tab} onChange={k => setSp(s => { s.set('tab', k); return s; }, { replace: true })} items={[{ key: 'lines', label: 'Dòng hàng', count: po.lines.length }, ...(showDeliveries ? [{ key: 'deliveries', label: 'Giao hàng' }] : []), ...(showPay ? [{ key: 'payments', label: 'Thanh toán NCC' }] : []), { key: 'approval', label: 'Phê duyệt' }, ...(canTasks ? [{ key: 'tasks', label: 'Công việc' }] : [])]} />
      <div role="tabpanel" id={`po-panel-${tab}`} aria-labelledby={`po-${tab}`} className="mt-4">
        {tab === 'lines' && (
          <Card><div className="overflow-x-auto"><table className="w-full text-left text-sm">
            <caption className="sr-only">Dòng hàng</caption>
            <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-4 py-2">#</th><th className="px-4 py-2">Vật tư</th><th className="px-4 py-2">Đề nghị / BOQ</th>
              <th className="px-4 py-2 text-right">Số lượng</th><th className="px-4 py-2 text-right">Đã nhận</th><th className="px-4 py-2 text-right">Đơn giá</th><th className="px-4 py-2 text-right">VAT</th><th className="px-4 py-2 text-right">Thành tiền</th></tr></thead>
            <tbody className="divide-y divide-line">{po.lines.map(l => (
              <tr key={l.id}><td className="px-4 py-2">{l.lineNo}</td>
                <td className="px-4 py-2"><Link to={`/materials/${l.materialId}`} className="hover:text-primary"><span className="font-mono text-xs">{l.materialCode}</span> {l.materialName}</Link></td>
                <td className="px-4 py-2 text-xs">{[l.prNo, l.boqItemNo, l.costCode].filter(Boolean).join(' · ') || '—'}</td>
                <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtNumber(l.quantity)} {l.uomCode}
                  {l.baseFactor != null && <span className="block text-xs text-ink-muted">= {fmtNumber(l.quantity * l.baseFactor)} {l.baseUomCode} (1 {l.uomCode} = {fmtNumber(l.baseFactor)} {l.baseUomCode})</span>}</td>
                <td className="px-4 py-2 text-right tabular-nums">{fmtNumber(l.receivedQuantity)}</td>
                <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtMoney(l.unitPrice, po.currencyCode)}</td>
                <td className="px-4 py-2 text-right tabular-nums">{fmtNumber(l.vatRate)}%</td>
                <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtMoney(l.amount, po.currencyCode)}</td></tr>))}</tbody>
          </table></div><AdjustmentLines items={po.adjustments} currencyCode={po.currencyCode} /></Card>
        )}
        {tab === 'deliveries' && showDeliveries && <DeliveriesTab po={po} canManage={canManage} canReceive={canStock} onReceive={d => { setReceiveDelivery(d); setDlg('receive'); }} />}
        {tab === 'payments' && showPay && <PoPaymentsTab poId={po.id} />}
        {tab === 'approval' && <ApprovalCard type="PURCHASE_ORDER" id={po.id} title="Phê duyệt đơn mua hàng" />}
        {tab === 'tasks' && canTasks && <Card><CardBody><RecordTasksPanel entityName="pur.PurchaseOrder" entityId={po.id} compact /></CardBody></Card>}
      </div>
      <PoEditDialog po={po} open={dlg === 'edit'} onClose={() => setDlg(null)} onSaved={set} />
      <ReceiveFromPoDialog poId={po.id} poNo={po.poNo} warehouseId={po.deliveryWarehouseId} deliveryId={receiveDelivery} open={dlg === 'receive'} onClose={() => { setDlg(null); setReceiveDelivery(null); }} />
      <StockDocFormDialog open={dlg === 'return'} onClose={() => setDlg(null)} onSaved={d => nav(`/stock-documents/${d.id}`)}
        defaults={{ docType: 'RETURN_TO_SUPPLIER', poId: po.id, poNo: po.poNo, lines: po.lines.filter(l => l.receivedQuantity > 0).map(l => ({ ...blank(), materialId: l.materialId, label: `${l.materialCode} – ${l.materialName}`, uom: l.uomCode, poLineId: l.id, boqItemId: l.boqItemId, costCodeId: l.costCodeId })) }} />
      <ConfirmDialog open={dlg === 'submit'} onClose={() => setDlg(null)} title="Trình duyệt đơn mua hàng" confirmLabel="Trình duyệt"
        message={`Đơn ${fmtMoney(po.totalAmount, po.currencyCode)} được gửi theo quy trình PURCHASE_ORDER. Khi được duyệt, ${fmtMoney(po.subtotalAmount, po.currencyCode)} (chưa VAT) được ghi vào sổ chi phí cam kết của dự án.`}
        onConfirm={async () => { set(await poApi.submit(id)); toast.success('Đã trình duyệt.'); setSp(s => { s.set('tab', 'approval'); return s; }, { replace: true }); }} />
      <ConfirmDialog open={dlg === 'send'} onClose={() => setDlg(null)} title="Gửi đơn cho nhà cung cấp" confirmLabel="Gửi"
        message="Nhà cung cấp nhận thông báo và email; đơn hiển thị trên cổng nhà cung cấp của họ."
        onConfirm={async () => { set(await poApi.send(id)); toast.success('Đã gửi đơn cho nhà cung cấp.'); }} />
      <ConfirmDialog open={dlg === 'cancel'} onClose={() => setDlg(null)} title="Hủy đơn mua hàng" confirmLabel="Hủy đơn" tone="danger" requireReason
        message={po.status === 'DRAFT' ? 'Đơn nháp được chuyển sang Đã hủy (không xóa).' : 'Cam kết chi phí đã ghi sổ sẽ được đảo bằng bút toán âm (không xóa bút toán gốc). Khối lượng trả lại đề nghị mua.'}
        onConfirm={async r => { set(await poApi.cancel(id, r)); toast.success('Đã hủy đơn.'); }} />
    </>
  );
}
