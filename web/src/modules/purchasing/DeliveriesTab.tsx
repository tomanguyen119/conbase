import { useLayoutEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Ban, CalendarClock, Edit3, HardHat, PackageCheck, Plus, Truck } from 'lucide-react';
import { Alert, Badge, Button, Card, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Textarea, toast } from '../../design-system';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { deliveryApi } from '../../services/procurementApi';
import { HttpError } from '../../services/http';
import type { DeliveryDto, PoDetail } from '../../types/procurement';
import { fmtDate, fmtDateTime, fmtNumber, parseNumber } from '../../utils/format';
import { deliveryStatus } from '../../utils/labels';
import { today } from './shared';

const OPEN = ['SCHEDULED', 'DELAYED', 'IN_TRANSIT'];
const DELIVERABLE_PO = ['APPROVED', 'SENT', 'PARTIALLY_RECEIVED'];

/** Quantity of each order line already planned on open deliveries other than `except`. */
const plannedElsewhere = (deliveries: DeliveryDto[], except?: number) => {
  const m = new Map<number, number>();
  deliveries.filter(d => OPEN.includes(d.status) && d.id !== except).forEach(d => d.lines.forEach(l => m.set(l.poLineId, (m.get(l.poLineId) ?? 0) + l.plannedQuantity)));
  return m;
};

/**
 * Delivery schedule of a purchase order: shipments with what / when / which truck. Buyers plan, move (with a reason) and cancel them; the storekeeper of
 * the delivery warehouse is notified and receives per shipment. Posting the receipt closes the shipment with the actual date.
 */
export function DeliveriesTab({ po, canManage, canReceive, onReceive }: { po: PoDetail; canManage: boolean; canReceive: boolean; onReceive: (deliveryId: number) => void }) {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['po-deliveries', po.id], queryFn: () => deliveryApi.listByPo(po.id) });
  const [edit, setEdit] = useState<DeliveryDto | 'new' | null>(null);
  const [move, setMove] = useState<DeliveryDto | null>(null);
  const [dispatch, setDispatch] = useState<DeliveryDto | null>(null);
  const [cancel, setCancel] = useState<DeliveryDto | null>(null);
  const [direct, setDirect] = useState<DeliveryDto | null>(null);
  const reload = () => { qc.invalidateQueries({ queryKey: ['po-deliveries', po.id] }); qc.invalidateQueries({ queryKey: ['pending-receipts'] }); };
  const reloadPo = () => { reload(); qc.invalidateQueries({ queryKey: ['po', po.id] }); };
  if (q.isLoading) return <PageLoader />;
  if (q.error) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const list = q.data ?? [];
  const deliverable = DELIVERABLE_PO.includes(po.status);
  const elsewhere = plannedElsewhere(list);
  const unplanned = po.lines.reduce((s, l) => s + Math.max(0, l.quantity - l.receivedQuantity - (elsewhere.get(l.id) ?? 0)), 0);
  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title="Lịch giao hàng" subtitle="Tách đơn thành các đợt giao; thủ kho nhận được thông báo khi lập, xuất hàng, đổi ngày hoặc hủy đợt. Tỷ lệ giao đúng hạn của nhà cung cấp tính theo ngày hẹn ban đầu."
          actions={canManage && deliverable && <Button size="sm" icon={<Plus className="h-4 w-4" />} disabled={unplanned <= 0} onClick={() => setEdit('new')}>Lập đợt giao</Button>} />
        {!deliverable && list.length === 0 && <p className="px-4 py-3 text-sm text-ink-muted">Lịch giao hàng được lập khi đơn đã duyệt.</p>}
        {list.length === 0 ? (deliverable && <EmptyState icon={<Truck className="h-6 w-6" />} title="Chưa có đợt giao" description="Đơn giao một lần không bắt buộc lập đợt giao; thủ kho nhập theo phần còn lại của đơn." />) : (
          <ul className="divide-y divide-line">{list.map(d => {
            const open = OPEN.includes(d.status);
            return (
              <li key={d.id} className="px-4 py-3">
                <div className="flex flex-wrap items-center gap-2">
                  <span className="font-medium">{d.deliveryNo}</span><LabelBadge map={deliveryStatus} status={d.status} />
                  {d.isOverdue && <Badge tone="danger">Quá hẹn</Badge>}
                  {d.directToSite && <Badge tone="info">Giao thẳng công trường</Badge>}
                  <span className="text-sm">{d.status === 'DELIVERED' ? <>Nhận ngày {fmtDate(d.actualDate)}</> : <>Giao {fmtDate(d.expectedDate)}</>}
                    {d.originalDate && d.originalDate !== d.expectedDate && <span className="text-ink-muted"> (hẹn ban đầu {fmtDate(d.originalDate)})</span>}</span>
                  {(d.carrier || d.vehicleNo) && <span className="text-sm text-ink-muted">· {[d.carrier, d.vehicleNo && `xe ${d.vehicleNo}`].filter(Boolean).join(', ')}</span>}
                  <span className="ml-auto flex flex-wrap gap-2">
                    {d.stockDocumentId && <Link to={`/stock-documents/${d.stockDocumentId}`} className="text-sm text-primary hover:underline">Phiếu {d.stockDocNo}</Link>}
                    {d.draftReceiptId && <Link to={`/stock-documents/${d.draftReceiptId}`} className="text-sm text-primary hover:underline">Phiếu nháp {d.draftReceiptNo}</Link>}
                    {open && canReceive && !d.draftReceiptId && <Button size="sm" icon={<PackageCheck className="h-4 w-4" />} onClick={() => onReceive(d.id)}>Nhập kho đợt này</Button>}
                    {open && canReceive && !d.draftReceiptId && <Button size="sm" variant="secondary" icon={<HardHat className="h-4 w-4" />} onClick={() => setDirect(d)}>Xác nhận giao thẳng</Button>}
                    {open && canManage && <>
                      {d.status !== 'IN_TRANSIT' && <Button size="sm" variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setEdit(d)}>Sửa</Button>}
                      {d.status !== 'IN_TRANSIT' && <Button size="sm" variant="secondary" icon={<Truck className="h-4 w-4" />} onClick={() => setDispatch(d)}>Đã xuất hàng</Button>}
                      <Button size="sm" variant="secondary" icon={<CalendarClock className="h-4 w-4" />} onClick={() => setMove(d)}>Đổi ngày</Button>
                      {!d.draftReceiptId && <Button size="sm" variant="ghost" icon={<Ban className="h-4 w-4" />} onClick={() => setCancel(d)}>Hủy</Button>}
                    </>}
                  </span>
                </div>
                {d.delayReason && <p className="mt-1 text-xs text-warning">Lý do đổi ngày: {d.delayReason}</p>}
                {d.cancelReason && <p className="mt-1 text-xs text-ink-muted">Lý do hủy: {d.cancelReason}</p>}
                {d.dispatchedAt && <p className="mt-1 text-xs text-ink-muted">Xuất hàng lúc {fmtDateTime(d.dispatchedAt)}{d.dispatchedByName ? ` – ${d.dispatchedByName}` : ''}</p>}
                <ul className="mt-2 grid gap-1 text-sm sm:grid-cols-2">{d.lines.map(l => (
                  <li key={l.id} className="flex gap-2"><span className="font-mono text-xs text-ink-muted">#{l.poLineNo}</span><span className="min-w-0 flex-1 truncate">{l.materialCode} – {l.materialName}</span>
                    <span className="whitespace-nowrap tabular-nums">{fmtNumber(l.directQuantity ?? l.plannedQuantity)} {l.uomCode}</span></li>))}</ul>
                {d.directToSite && d.confirmedAt && <p className="mt-1 text-xs text-ink-muted">Công trường xác nhận lúc {fmtDateTime(d.confirmedAt)}{d.confirmedByName ? ` – ${d.confirmedByName}` : ''}</p>}
                {d.note && <p className="mt-1 text-xs text-ink-muted">{d.note}</p>}
              </li>);
          })}</ul>)}
      </Card>
      <DeliveryDialog po={po} deliveries={list} delivery={edit === 'new' ? undefined : edit ?? undefined} open={edit != null} onClose={() => setEdit(null)} onSaved={reload} />
      <RescheduleDialog delivery={move} onClose={() => setMove(null)} onSaved={reload} />
      <DispatchDialog delivery={dispatch} onClose={() => setDispatch(null)} onSaved={reload} />
      <ConfirmDialog open={!!cancel} onClose={() => setCancel(null)} title={`Hủy đợt giao ${cancel?.deliveryNo ?? ''}`} confirmLabel="Hủy đợt giao" tone="danger" requireReason
        message="Số lượng của đợt được trả về phần chưa xếp lịch. Thủ kho nhận được thông báo."
        onConfirm={async r => { await deliveryApi.cancel(cancel!.id, r ?? ''); toast.success('Đã hủy đợt giao.'); reload(); }} />
      <ConfirmDialog open={!!direct} onClose={() => setDirect(null)} title={`Xác nhận giao thẳng công trường – ${direct?.deliveryNo ?? ''}`} confirmLabel="Xác nhận đã nhận tại công trường"
        message="Hàng của đợt được dùng ngay tại công trường, không nhập kho: chi phí thực hiện được ghi theo đơn giá đơn hàng ngay khi xác nhận, và kho không nhận phiếu nhập cho số lượng này nữa."
        onConfirm={async () => { await deliveryApi.confirmDirect(po.id, { deliveryId: direct!.id }); toast.success('Đã xác nhận hàng giao thẳng công trường.'); reloadPo(); }} />
    </div>
  );
}

/** The fields the reschedule / dispatch dialogs need: shared by the buyer screen and the supplier portal. */
export type DeliveryRef = Pick<DeliveryDto, 'id' | 'deliveryNo' | 'expectedDate' | 'originalDate' | 'status' | 'carrier' | 'vehicleNo' | 'rowVersion'>;

type LineState = { poLineId: number; label: string; uom: string; free: number; qty: string; note: string };

function DeliveryDialog({ po, deliveries, delivery, open, onClose, onSaved }: { po: PoDetail; deliveries: DeliveryDto[]; delivery?: DeliveryDto; open: boolean; onClose: () => void; onSaved: () => void }) {
  const [f, setF] = useState({ expectedDate: '', carrier: '', vehicleNo: '', note: '' });
  const [lines, setLines] = useState<LineState[]>([]);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (!open) return;
    setErrs({});
    const elsewhere = plannedElsewhere(deliveries, delivery?.id);
    setF({ expectedDate: delivery?.expectedDate ?? po.expectedDeliveryDate ?? today(), carrier: delivery?.carrier ?? '', vehicleNo: delivery?.vehicleNo ?? '', note: delivery?.note ?? '' });
    setLines(po.lines.map(l => {
      const mine = delivery?.lines.find(x => x.poLineId === l.id);
      const free = Math.max(0, l.quantity - l.receivedQuantity - (elsewhere.get(l.id) ?? 0));
      return { poLineId: l.id, label: `${l.materialCode} – ${l.materialName}`, uom: l.uomCode, free, qty: mine ? String(mine.plannedQuantity) : delivery ? '' : free > 0 ? String(free) : '', note: mine?.note ?? '' };
    }).filter(l => l.free > 0 || l.qty));
  }, [open, delivery, deliveries, po]);
  const save = async () => {
    const chosen = lines.map((l, i) => ({ l, i, q: parseNumber(l.qty) })).filter(x => x.q != null && x.q > 0);
    const fe: Record<string, string> = {};
    if (!delivery && !f.expectedDate) fe.expectedDate = 'Nhập ngày giao dự kiến.';
    if (chosen.length === 0) fe._ = 'Nhập số lượng giao cho ít nhất một dòng.';
    chosen.forEach(x => { if (x.q! > x.l.free) fe[`row${x.i}`] = `Tối đa ${fmtNumber(x.l.free)}`; });
    if (Object.keys(fe).length) { setErrs(fe); return; }
    setBusy(true); setErrs({});
    try {
      const body = { expectedDate: f.expectedDate || null, carrier: f.carrier.trim() || null, vehicleNo: f.vehicleNo.trim() || null, note: f.note.trim() || null,
        lines: chosen.map(x => ({ poLineId: x.l.poLineId, plannedQuantity: x.q!, note: x.l.note.trim() || null })), rowVersion: delivery?.rowVersion ?? null };
      const d = delivery ? await deliveryApi.update(delivery.id, body) : await deliveryApi.create(po.id, body);
      toast.success(delivery ? 'Đã cập nhật đợt giao.' : `Đã lập đợt giao ${d.deliveryNo}.`); onSaved(); onClose();
    } catch (e) {
      if (e instanceof HttpError) {
        const fe2: Record<string, string> = { _: e.message };
        Object.entries(e.fieldErrors).forEach(([k, v]) => { const m = /^lines\[(\d+)\]/.exec(k); if (m) { const idx = lines.findIndex(l => l.poLineId === chosenId(Number(m[1]))); fe2[`row${idx}`] = v; } else fe2[k] = v; });
        setErrs(fe2);
      } else toast.error(e);
    } finally { setBusy(false); }
    function chosenId(n: number) { return lines.filter(l => (parseNumber(l.qty) ?? 0) > 0)[n]?.poLineId; }
  };
  return (
    <Modal open={open} onClose={onClose} size="lg" title={delivery ? `Sửa đợt giao ${delivery.deliveryNo}` : `Lập đợt giao – đơn ${po.poNo}`}
      description="Số lượng mỗi dòng không vượt phần chưa nhận và chưa xếp vào đợt giao khác. Ngày giao của đợt đã lập được đổi bằng thao tác “Đổi ngày” (có lý do)."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>{delivery ? 'Lưu' : 'Lập đợt giao'}</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-3">
        <Field label="Ngày giao dự kiến" required={!delivery} hint={delivery ? 'Đổi bằng “Đổi ngày”.' : undefined} error={errs.expectedDate}>
          <Input type="date" value={f.expectedDate} min={today()} disabled={!!delivery} onChange={e => setF({ ...f, expectedDate: e.target.value })} /></Field>
        <Field label="Đơn vị vận chuyển" error={errs.carrier}><Input value={f.carrier} maxLength={150} onChange={e => setF({ ...f, carrier: e.target.value })} /></Field>
        <Field label="Biển số xe" error={errs.vehicleNo}><Input value={f.vehicleNo} maxLength={30} onChange={e => setF({ ...f, vehicleNo: e.target.value })} /></Field>
        <Field label="Ghi chú" hint="Nhà cung cấp xem được trên cổng nhà cung cấp" className="sm:col-span-3" error={errs.note}><Textarea rows={2} maxLength={1000} value={f.note} onChange={e => setF({ ...f, note: e.target.value })} /></Field>
      </div>
      <h3 className="mb-2 mt-4 text-sm font-semibold">Vật tư của đợt</h3>
      {lines.length === 0 ? <p className="text-sm text-ink-muted">Mọi dòng của đơn đã nhận đủ hoặc đã xếp vào đợt giao khác.</p> : (
        <ol className="space-y-2">{lines.map((l, i) => (
          <li key={l.poLineId} className="grid gap-2 rounded-lg border border-line p-2 sm:grid-cols-12">
            <p className="text-sm sm:col-span-5 sm:self-center">{l.label}<span className="block text-xs text-ink-muted">Còn có thể xếp: {fmtNumber(l.free)} {l.uom}</span></p>
            <Field label={`Số lượng giao (${l.uom})`} className="sm:col-span-3" error={errs[`row${i}`]}>
              <Input inputMode="decimal" value={l.qty} onChange={e => setLines(ls => ls.map(x => (x.poLineId === l.poLineId ? { ...x, qty: e.target.value } : x)))} /></Field>
            <Field label="Ghi chú dòng" className="sm:col-span-4"><Input value={l.note} maxLength={500} onChange={e => setLines(ls => ls.map(x => (x.poLineId === l.poLineId ? { ...x, note: e.target.value } : x)))} /></Field>
          </li>))}</ol>)}
    </Modal>
  );
}

export function RescheduleDialog({ delivery, onClose, onSaved, submit = (id, b) => deliveryApi.reschedule(id, b), title = 'Đổi ngày giao', confirmLabel = 'Đổi ngày' }: {
  delivery: DeliveryRef | null; onClose: () => void; onSaved: () => void;
  submit?: (id: number, body: { expectedDate: string; reason: string; rowVersion: string }) => Promise<unknown>; title?: string; confirmLabel?: string;
}) {
  const [f, setF] = useState({ date: '', reason: '' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => { if (delivery) { setF({ date: delivery.expectedDate ?? '', reason: '' }); setErrs({}); } }, [delivery]);
  const later = !!delivery && !!f.date && f.date > (delivery.originalDate ?? delivery.expectedDate ?? f.date);
  const save = async () => {
    const fe: Record<string, string> = {};
    if (!f.date) fe.expectedDate = 'Nhập ngày giao mới.';
    if (!f.reason.trim()) fe.reason = 'Nhập lý do.';
    if (Object.keys(fe).length) { setErrs(fe); return; }
    setBusy(true); setErrs({});
    try { await submit(delivery!.id, { expectedDate: f.date, reason: f.reason.trim(), rowVersion: delivery!.rowVersion }); toast.success('Đã đổi ngày giao.'); onSaved(); onClose(); }
    catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={!!delivery} onClose={onClose} size="sm" title={`${title} ${delivery?.deliveryNo ?? ''}`}
      description={`Hẹn ban đầu: ${fmtDate(delivery?.originalDate ?? delivery?.expectedDate)}. Ngày sau hẹn ban đầu chuyển đợt sang “Giao chậm”.`}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>{confirmLabel}</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="space-y-4">
        <Field label="Ngày giao mới" required error={errs.expectedDate}><Input type="date" min={today()} value={f.date} onChange={e => setF({ ...f, date: e.target.value })} /></Field>
        {later && delivery?.status !== 'IN_TRANSIT' && <Alert tone="warning">Đợt giao sẽ được ghi nhận là giao chậm so với hẹn ban đầu.</Alert>}
        <Field label="Lý do" required error={errs.reason}><Textarea rows={2} maxLength={500} value={f.reason} onChange={e => setF({ ...f, reason: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

export function DispatchDialog({ delivery, onClose, onSaved, submit = (id, b) => deliveryApi.dispatch(id, b), vehicleRequired = false, title = 'Nhà cung cấp đã xuất hàng –' }: {
  delivery: DeliveryRef | null; onClose: () => void; onSaved: () => void;
  submit?: (id: number, body: { carrier: string | null; vehicleNo: string | null; rowVersion: string }) => Promise<unknown>; vehicleRequired?: boolean; title?: string;
}) {
  const [f, setF] = useState({ carrier: '', vehicleNo: '' });
  const [err, setErr] = useState<string>();
  const [vehicleErr, setVehicleErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => { if (delivery) { setF({ carrier: delivery.carrier ?? '', vehicleNo: delivery.vehicleNo ?? '' }); setErr(undefined); setVehicleErr(undefined); } }, [delivery]);
  const save = async () => {
    if (vehicleRequired && !f.vehicleNo.trim()) { setVehicleErr('Nhập biển số xe để thủ kho đón hàng.'); return; }
    setBusy(true); setErr(undefined); setVehicleErr(undefined);
    try { await submit(delivery!.id, { carrier: f.carrier.trim() || null, vehicleNo: f.vehicleNo.trim() || null, rowVersion: delivery!.rowVersion }); toast.success('Đã ghi nhận xuất hàng.'); onSaved(); onClose(); }
    catch (e) { if (e instanceof HttpError) { setErr(e.message); setVehicleErr(e.fieldErrors?.vehicleNo); } else setErr(String(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={!!delivery} onClose={onClose} size="sm" title={`${title} ${delivery?.deliveryNo ?? ''}`}
      description="Đợt giao chuyển sang “Đang vận chuyển”; thủ kho được báo biển số xe để đón hàng."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Xác nhận</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="space-y-4">
        <Field label="Đơn vị vận chuyển"><Input value={f.carrier} maxLength={150} onChange={e => setF({ ...f, carrier: e.target.value })} /></Field>
        <Field label="Biển số xe" required={vehicleRequired} error={vehicleErr}><Input value={f.vehicleNo} maxLength={30} onChange={e => setF({ ...f, vehicleNo: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}
