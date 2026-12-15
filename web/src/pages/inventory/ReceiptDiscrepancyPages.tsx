import { useEffect, useLayoutEffect, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Ban, CheckCircle2, ClipboardCheck, Edit3, Gavel, Plus } from 'lucide-react';
import { Alert, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Textarea, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { EntityPicker } from '../../components/EntityPicker';
import { Can } from '../../components/Can';
import { useCan } from '../../hooks/usePermission';
import { useListState } from '../../hooks/useListState';
import { Info, today } from '../../modules/purchasing/shared';
import { discrepancyApi } from '../../services/operationsApi';
import { poApi } from '../../services/procurementApi';
import { HttpError } from '../../services/http';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { DiscrepancyDetail, DiscrepancyListItem, DiscrepancyPoLine } from '../../types/operations';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtMoney, fmtNumber, parseNumber } from '../../utils/format';
import { discrepancyIssue, discrepancyResolution, discrepancyResolutionsFor, discrepancyStatus } from '../../utils/labels';

/** Purchase orders a discrepancy may be recorded against (goods can be on site). */
const RECORDABLE = ['APPROVED', 'SENT', 'PARTIALLY_RECEIVED', 'RECEIVED'];

// ------------------------------------------------------------------ list
export default function ReceiptDiscrepancyListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const q = useQuery({ queryKey: ['receipt-discrepancies', params], queryFn: () => discrepancyApi.list(params), placeholderData: keepPreviousData });
  const columns: Column<DiscrepancyListItem>[] = [
    { key: 'no', header: 'Số', sortKey: 'discrepancyNo', cell: r => <div><p className="font-medium text-primary">{r.discrepancyNo}</p><p className="text-xs text-ink-muted">Đơn {r.poNo}</p></div> },
    { key: 'sup', header: 'Nhà cung cấp', sortKey: 'partnerName', cell: r => <span className="block max-w-xs truncate">{r.partnerName}</span> },
    { key: 'prj', header: 'Dự án', sortKey: 'projectName', cell: r => <div className="max-w-xs"><p className="truncate">{r.projectName}</p><p className="text-xs text-ink-muted">{r.projectCode}{r.warehouseName ? ` · ${r.warehouseName}` : ''}</p></div>, hideBelow: 'lg' },
    { key: 'date', header: 'Ngày lập', sortKey: 'recordDate', cell: r => fmtDate(r.recordDate), hideBelow: 'md' },
    { key: 'lines', header: 'Dòng', align: 'right', cell: r => <span className="tabular-nums">{r.lines}{r.discountAmount > 0 && <span className="block text-xs text-ink-muted">giảm {fmtMoney(r.discountAmount)}</span>}</span>, hideBelow: 'md' },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => <LabelBadge map={discrepancyStatus} status={r.status} dot /> },
  ];
  return (
    <>
      <PageHeader title="Biên bản sai lệch giao nhận" subtitle="Ghi nhận hàng thiếu, thừa, hỏng hoặc sai chủng loại khi nhận hàng từ nhà cung cấp; phòng vật tư chốt cách xử lý (trả lại, giao bù, giảm giá, chấp nhận). Giảm giá làm giảm giá trị được xuất hóa đơn của đơn hàng."
        actions={<Can perm={P.inv.stockPost}><Button icon={<Plus className="h-4 w-4" />} onClick={() => nav('/receipt-discrepancies/new')}>Lập biên bản</Button></Can>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo số, đơn hàng, nhà cung cấp…" label="Tìm biên bản sai lệch" />
          <Select aria-label="Lọc theo trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="md:w-52">
            <option value="">Mọi trạng thái</option>{Object.entries(discrepancyStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select>
          {q.data && <p className="text-sm text-ink-muted md:ml-auto">{q.data.total.toLocaleString('vi-VN')} biên bản</p>}
        </div>
        <DataTable caption="Danh sách biên bản sai lệch giao nhận" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/receipt-discrepancies/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          empty={<EmptyState icon={<ClipboardCheck className="h-6 w-6" />} title="Chưa có biên bản sai lệch" description="Lập biên bản khi hàng giao không khớp đơn hàng hoặc không đạt chất lượng." />}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="font-medium">{r.discrepancyNo}</p><LabelBadge map={discrepancyStatus} status={r.status} /></div>
              <p className="truncate text-xs text-ink-muted">{r.poNo} · {r.partnerName}</p>
              <p className="mt-1 text-sm">{fmtDate(r.recordDate)} · {r.lines} dòng</p>
            </div>
          )} />
      </Card>
    </>
  );
}

// ------------------------------------------------------------------ form
interface Row { poLineId: number; selected: boolean; issueType: string; delivered: string; actual: string; accepted: string; note: string; l: DiscrepancyPoLine }

const num = (s: string) => parseNumber(s) ?? 0;
/** Mirrors the server: SHORT = delivered − actual; other issues = actual − accepted. */
const issueQty = (r: Row) => (r.issueType === 'SHORT' ? num(r.delivered) - num(r.actual) : num(r.actual) - num(r.accepted));

export function ReceiptDiscrepancyFormPage() {
  const routeId = useParams().id;
  const editId = routeId ? Number(routeId) : null;
  const [sp] = useSearchParams();
  const nav = useNavigate();
  const qc = useQueryClient();
  const existing = useQuery({ queryKey: ['receipt-discrepancy', editId], queryFn: () => discrepancyApi.get(editId!), enabled: editId != null });
  const doc = existing.data;
  const [po, setPo] = useState<{ id: number | null; label: string | null }>({ id: sp.get('poId') ? Number(sp.get('poId')) : null, label: null });
  const stockDocumentId = doc ? doc.stockDocumentId : sp.get('stockDocumentId') ? Number(sp.get('stockDocumentId')) : null;
  const [head, setHead] = useState({ recordDate: today(), deliveryNoteNo: '', supplierRepName: '', note: '' });
  const [rows, setRows] = useState<Row[]>([]);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  useCrumb(editId ? `/receipt-discrepancies/${editId}` : '/receipt-discrepancies/new', editId ? doc?.discrepancyNo : 'Lập biên bản');

  useEffect(() => {
    if (doc) { setPo({ id: doc.poId, label: `${doc.poNo} – ${doc.partnerName}` }); setHead({ recordDate: doc.recordDate, deliveryNoteNo: doc.deliveryNoteNo ?? '', supplierRepName: doc.supplierRepName ?? '', note: doc.note ?? '' }); }
  }, [doc]);
  const info = useQuery({ queryKey: ['discrepancy-po', po.id], queryFn: () => discrepancyApi.po(po.id!), enabled: po.id != null && (editId == null || !!doc) });
  useEffect(() => {
    const d = info.data;
    if (!d) return;
    if (!po.label) setPo(p => ({ ...p, label: `${d.poNo} – ${d.partnerName}` }));
    const mine = new Map((doc?.lines ?? []).map(l => [l.poLineId, l]));
    setRows(d.lines.map(l => {
      const m = mine.get(l.poLineId);
      return m
        ? { poLineId: l.poLineId, selected: true, issueType: m.issueType, delivered: String(m.deliveredQuantity), actual: String(m.actualQuantity), accepted: String(m.acceptedQuantity), note: m.note ?? '', l }
        : { poLineId: l.poLineId, selected: false, issueType: 'SHORT', delivered: '', actual: '', accepted: '', note: '', l };
    }));
  }, [info.data, doc]); // eslint-disable-line react-hooks/exhaustive-deps

  const selected = rows.filter(r => r.selected);
  const upd = (id: number, p: Partial<Row>) => setRows(rs => rs.map(r => (r.poLineId === id ? { ...r, ...p } : r)));
  const save = async () => {
    const fe: Record<string, string> = {};
    if (!po.id) fe.poId = 'Chọn đơn mua hàng.';
    if (selected.length === 0) fe.lines = 'Chọn ít nhất một dòng hàng bị sai lệch.';
    setErrs(fe); if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      const body = {
        poId: po.id!, stockDocumentId, recordDate: head.recordDate || null, deliveryNoteNo: head.deliveryNoteNo.trim() || null, supplierRepName: head.supplierRepName.trim() || null,
        note: head.note.trim() || null, rowVersion: doc?.rowVersion,
        lines: selected.map(r => ({ poLineId: r.poLineId, issueType: r.issueType, deliveredQuantity: num(r.delivered), actualQuantity: num(r.actual), acceptedQuantity: r.issueType === 'SHORT' ? num(r.actual) : num(r.accepted), note: r.note.trim() || null })),
      };
      const saved = editId ? await discrepancyApi.update(editId, body) : await discrepancyApi.create(body);
      qc.setQueryData(['receipt-discrepancy', saved.id], saved); qc.invalidateQueries({ queryKey: ['receipt-discrepancies'] });
      toast.success(editId ? 'Đã cập nhật biên bản.' : `Đã lập ${saved.discrepancyNo}.`); nav(`/receipt-discrepancies/${saved.id}`);
    } catch (e) {
      if (e instanceof HttpError) {
        const mapped: Record<string, string> = { _: e.message };
        for (const [k, v] of Object.entries(e.fieldErrors ?? {})) {
          const m = /^lines\[(\d+)\]\.?(.*)$/.exec(k);
          if (m && selected[Number(m[1])]) mapped[`${selected[Number(m[1])]!.poLineId}.${m[2] ? m[2].charAt(0).toLowerCase() + m[2].slice(1) : 'line'}`] = v; else mapped[k] = v;
        }
        setErrs(mapped);
      } else toast.error(e);
    } finally { setBusy(false); }
  };

  if (editId && existing.isLoading) return <PageLoader />;
  if (editId && (existing.error || !doc)) return <ErrorState error={existing.error} onRetry={() => existing.refetch()} />;
  if (doc && doc.status !== 'DRAFT') return <Alert tone="warning">Chỉ sửa được biên bản nháp. <Link to={`/receipt-discrepancies/${doc.id}`} className="font-medium underline">Về biên bản</Link></Alert>;
  return (
    <>
      <PageHeader title={doc ? `Sửa ${doc.discrepancyNo}` : 'Lập biên bản sai lệch giao nhận'}
        subtitle="Chọn đơn hàng, đánh dấu các dòng bị sai lệch và nhập số lượng theo phiếu giao, thực nhận và đạt yêu cầu. Lưu nháp rồi xác nhận để báo phòng vật tư xử lý."
        actions={<><Button variant="secondary" onClick={() => nav(doc ? `/receipt-discrepancies/${doc.id}` : '/receipt-discrepancies')}>Hủy</Button><Button loading={busy} onClick={save}>Lưu nháp</Button></>} />
      {errs._ && <Alert tone="danger" className="mb-4">{errs._}</Alert>}
      <Card className="mb-4"><CardBody>
        <div className="grid gap-4 sm:grid-cols-6">
          <Field label="Đơn mua hàng" required className="sm:col-span-3" error={errs.poId}>
            {doc ? <Input value={po.label ?? ''} disabled /> : (
              <EntityPicker value={po.id} valueLabel={po.label} onChange={(id, l) => { setPo({ id, label: l }); setRows([]); }} queryKey="po-discrepancy" placeholder="Tìm số đơn, nhà cung cấp…" emptyText="Không có đơn đang giao hàng"
                search={async q => (await poApi.list({ search: q, pageSize: 20 })).items.filter(p => RECORDABLE.includes(p.status)).map(p => ({ id: p.id, label: `${p.poNo} – ${p.supplierName}`, sub: p.projectName }))} />
            )}
          </Field>
          <Field label="Ngày lập" className="sm:col-span-1" error={errs.recordDate}><Input type="date" value={head.recordDate} onChange={e => setHead({ ...head, recordDate: e.target.value })} /></Field>
          <Field label="Số phiếu giao hàng" className="sm:col-span-2" error={errs.deliveryNoteNo}><Input value={head.deliveryNoteNo} maxLength={50} onChange={e => setHead({ ...head, deliveryNoteNo: e.target.value })} /></Field>
          <Field label="Đại diện nhà cung cấp" className="sm:col-span-3" error={errs.supplierRepName}><Input value={head.supplierRepName} maxLength={150} onChange={e => setHead({ ...head, supplierRepName: e.target.value })} /></Field>
          <Field label="Phiếu nhập kho" className="sm:col-span-3" hint="Mở từ phiếu nhập kho để gắn biên bản với phiếu đó">
            {stockDocumentId ? <Link to={`/stock-documents/${stockDocumentId}`} className="inline-flex h-10 items-center text-sm font-medium text-primary hover:underline">{doc?.stockDocNo ?? `Phiếu #${stockDocumentId}`}</Link> : <Input value="Không gắn" disabled />}
          </Field>
          <Field label="Ghi chú" className="sm:col-span-6" error={errs.note}><Textarea value={head.note} maxLength={1000} onChange={e => setHead({ ...head, note: e.target.value })} /></Field>
        </div>
      </CardBody></Card>
      <Card>
        <CardHeader title={`Dòng hàng sai lệch (${selected.length}/${rows.length} được chọn)`} subtitle="Thiếu hàng: nhập số theo phiếu giao và số thực nhận. Thừa, hỏng, sai chủng loại: nhập số thực nhận và số đạt yêu cầu." />
        {errs.lines && <Alert tone="danger" className="mx-4 mb-3">{errs.lines}</Alert>}
        {!po.id ? <EmptyState title="Chọn đơn mua hàng để xem các dòng hàng" /> : info.isLoading ? <PageLoader /> : info.error ? <ErrorState error={info.error} onRetry={() => info.refetch()} /> : (
          <ul className="divide-y divide-line">{rows.map(r => {
            const e = (k: string) => errs[`${r.poLineId}.${k}`];
            const iq = issueQty(r);
            return (
              <li key={r.poLineId} className={r.selected ? 'bg-primary-soft/30 px-4 py-3' : 'px-4 py-3'}>
                <label className="flex items-start gap-3 text-sm">
                  <input type="checkbox" className="mt-0.5 h-4 w-4" checked={r.selected} onChange={ev => upd(r.poLineId, { selected: ev.target.checked })} aria-label={`Chọn ${r.l.materialName}`} />
                  <span className="min-w-0 flex-1">
                    <span className="font-mono text-xs">{r.l.materialCode}</span> <span className="font-medium">{r.l.materialName}</span>
                    <span className="block text-xs text-ink-muted">Đặt {fmtNumber(r.l.quantity)} · đã nhập {fmtNumber(r.l.receivedQuantity)}{r.l.returnedQuantity > 0 ? ` · đã trả ${fmtNumber(r.l.returnedQuantity)}` : ''} {r.l.uomCode} · đơn giá {fmtMoney(r.l.unitPrice)}</span>
                  </span>
                </label>
                {e('line') && <p className="ml-7 mt-1 text-sm text-danger">{e('line')}</p>}
                {r.selected && (
                  <div className="ml-7 mt-2 grid gap-2 sm:grid-cols-12">
                    <Field label="Loại sai lệch" className="sm:col-span-3" error={e('issueType')}>
                      <Select value={r.issueType} onChange={ev => upd(r.poLineId, { issueType: ev.target.value })}>{Object.entries(discrepancyIssue).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>
                    </Field>
                    <Field label="Theo phiếu giao" className="sm:col-span-2" error={e('deliveredQuantity')}><Input inputMode="decimal" value={r.delivered} onChange={ev => upd(r.poLineId, { delivered: ev.target.value })} /></Field>
                    <Field label="Thực nhận" className="sm:col-span-2" error={e('actualQuantity')}><Input inputMode="decimal" value={r.actual} onChange={ev => upd(r.poLineId, { actual: ev.target.value })} /></Field>
                    {r.issueType !== 'SHORT'
                      ? <Field label="Đạt yêu cầu" className="sm:col-span-2" error={e('acceptedQuantity')}><Input inputMode="decimal" value={r.accepted} onChange={ev => upd(r.poLineId, { accepted: ev.target.value })} /></Field>
                      : <div className="hidden sm:col-span-2 sm:block" />}
                    <div className="flex items-end pb-2 text-sm sm:col-span-3">
                      <span className={iq > 0 ? 'font-medium' : 'text-danger'}>Sai lệch: {fmtNumber(iq)} {r.l.uomCode}</span>
                    </div>
                    <Field label="Mô tả" className="sm:col-span-12" error={e('note')}><Input value={r.note} maxLength={500} onChange={ev => upd(r.poLineId, { note: ev.target.value })} /></Field>
                  </div>
                )}
              </li>);
          })}</ul>
        )}
      </Card>
    </>
  );
}

// ------------------------------------------------------------------ resolve dialog
function ResolveDialog({ doc, open, onClose, onSaved }: { doc: DiscrepancyDetail; open: boolean; onClose: () => void; onSaved: (d: DiscrepancyDetail) => void }) {
  const [lines, setLines] = useState<Record<number, { resolution: string; discount: string }>>({});
  const [note, setNote] = useState('');
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (open) { setErrs({}); setNote(''); setLines(Object.fromEntries(doc.lines.map(l => [l.id, { resolution: l.resolution ?? '', discount: l.discountAmount ? String(l.discountAmount) : '' }]))); }
  }, [open, doc]);
  const save = async () => {
    setBusy(true); setErrs({});
    try {
      onSaved(await discrepancyApi.resolve(doc.id, {
        note: note.trim() || null,
        lines: doc.lines.map(l => ({ lineId: l.id, resolution: lines[l.id]?.resolution ?? '', discountAmount: lines[l.id]?.resolution === 'DISCOUNT' ? parseNumber(lines[l.id]?.discount ?? '') : null })),
      }));
      toast.success('Đã chốt cách xử lý.'); onClose();
    } catch (e) {
      if (e instanceof HttpError) {
        const mapped: Record<string, string> = { _: e.message };
        for (const [k, v] of Object.entries(e.fieldErrors ?? {})) {
          const m = /^lines\[(\d+)\]/.exec(k);
          if (m && doc.lines[Number(m[1])]) mapped[String(doc.lines[Number(m[1])]!.id)] = v; else mapped[k] = v;
        }
        setErrs(mapped);
      } else toast.error(e);
    } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="lg" title={`Xử lý ${doc.discrepancyNo}`}
      description="Trả lại / không giao bù: phần thiếu hoặc hỏng không được thanh toán (hàng hỏng trả bằng phiếu trả hàng NCC). Giảm giá: số tiền được trừ vào giá trị xuất hóa đơn của đơn hàng."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Chốt xử lý</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <ul className="space-y-4">{doc.lines.map(l => {
        const v = lines[l.id] ?? { resolution: '', discount: '' };
        const max = Math.round(l.issueQuantity * l.unitPrice);
        return (
          <li key={l.id} className="rounded-lg border border-line p-3">
            <p className="text-sm font-medium">{l.materialName} <span className="font-normal text-ink-muted">· {discrepancyIssue[l.issueType]} {fmtNumber(l.issueQuantity)} {l.uomCode}</span></p>
            {errs[String(l.id)] && <p className="mt-1 text-sm text-danger">{errs[String(l.id)]}</p>}
            <div className="mt-2 grid gap-2 sm:grid-cols-2">
              <Field label="Cách xử lý">
                <Select value={v.resolution} onChange={e => setLines({ ...lines, [l.id]: { ...v, resolution: e.target.value } })}>
                  <option value="">— Chọn —</option>{discrepancyResolutionsFor(l.issueType).map(k => <option key={k} value={k}>{discrepancyResolution[k]}</option>)}
                </Select>
              </Field>
              {v.resolution === 'DISCOUNT' && <Field label="Số tiền giảm" hint={`Tối đa ${fmtMoney(max)}`}><Input inputMode="decimal" value={v.discount} onChange={e => setLines({ ...lines, [l.id]: { ...v, discount: e.target.value } })} /></Field>}
            </div>
          </li>);
      })}</ul>
      <Field label="Ghi chú xử lý" className="mt-4" error={errs.note}><Textarea value={note} maxLength={1000} onChange={e => setNote(e.target.value)} /></Field>
    </Modal>
  );
}

// ------------------------------------------------------------------ detail
export function ReceiptDiscrepancyDetailPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const nav = useNavigate();
  const q = useQuery({ queryKey: ['receipt-discrepancy', id], queryFn: () => discrepancyApi.get(id) });
  const canStock = useCan(P.inv.stockPost);
  const canResolve = useCan(P.pur.orderManage);
  const [dlg, setDlg] = useState<null | 'confirm' | 'resolve' | 'cancel'>(null);
  useCrumb(`/receipt-discrepancies/${id}`, q.data?.discrepancyNo);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const d = q.data;
  const set = (x: DiscrepancyDetail) => { qc.setQueryData(['receipt-discrepancy', id], x); for (const k of ['receipt-discrepancies', 'po-payment-position']) qc.invalidateQueries({ queryKey: [k] }); };
  const discount = d.lines.reduce((s, l) => s + l.discountAmount, 0);
  return (
    <>
      <PageHeader title={`Biên bản sai lệch ${d.discrepancyNo}`} meta={<><LabelBadge map={discrepancyStatus} status={d.status} dot /><span className="text-sm text-ink-muted">Ngày {fmtDate(d.recordDate)}</span></>}
        subtitle={<>Đơn <Link to={`/purchase-orders/${d.poId}`} className="font-medium text-primary hover:underline">{d.poNo}</Link> · {d.partnerName} · Dự án <Link to={`/projects/${d.projectId}`} className="font-medium text-primary hover:underline">{d.projectCode}</Link></>}
        actions={<>
          {canStock && d.status === 'DRAFT' && <><Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => nav(`/receipt-discrepancies/${d.id}/edit`)}>Sửa</Button>
            <Button icon={<CheckCircle2 className="h-4 w-4" />} onClick={() => setDlg('confirm')}>Xác nhận</Button></>}
          {canResolve && d.status === 'CONFIRMED' && <Button icon={<Gavel className="h-4 w-4" />} onClick={() => setDlg('resolve')}>Chốt xử lý</Button>}
          {(canStock || canResolve) && (d.status === 'DRAFT' || d.status === 'CONFIRMED') && <Button variant="ghost" icon={<Ban className="h-4 w-4" />} onClick={() => setDlg('cancel')}>Hủy</Button>}
        </>} />
      {d.status === 'CONFIRMED' && <Alert tone="info" className="mb-4">Đã báo phòng vật tư. Khi chưa chốt xử lý, đơn hàng chưa quyết toán được.</Alert>}
      {d.status === 'CANCELLED' && d.cancelReason && <Alert tone="warning" className="mb-4">Lý do hủy: {d.cancelReason}</Alert>}
      <Card className="mb-4"><CardBody>
        <dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <Info label="Kho">{d.warehouseName}</Info>
          <Info label="Phiếu nhập kho">{d.stockDocumentId ? <Link to={`/stock-documents/${d.stockDocumentId}`} className="text-primary hover:underline">{d.stockDocNo}</Link> : null}</Info>
          <Info label="Số phiếu giao hàng">{d.deliveryNoteNo}</Info>
          <Info label="Đại diện nhà cung cấp">{d.supplierRepName}</Info>
          <Info label="Người lập">{d.createdByName}</Info>
          <Info label="Xác nhận">{d.confirmedAt ? `${fmtDateTime(d.confirmedAt)} · ${d.confirmedByName ?? ''}` : null}</Info>
          <Info label="Chốt xử lý">{d.resolvedAt ? `${fmtDateTime(d.resolvedAt)} · ${d.resolvedByName ?? ''}` : null}</Info>
          <Info label="Tổng giảm giá"><span className="tabular-nums">{discount > 0 ? fmtMoney(discount) : null}</span></Info>
        </dl>
        {d.note && <p className="mt-4 whitespace-pre-line border-t border-line pt-3 text-sm">{d.note}</p>}
        {d.resolutionNote && <p className="mt-3 whitespace-pre-line text-sm"><span className="text-ink-muted">Ghi chú xử lý: </span>{d.resolutionNote}</p>}
      </CardBody></Card>
      <Card><div className="relative overflow-x-auto"><table className="w-full text-left text-sm">
        <caption className="sr-only">Dòng sai lệch</caption>
        <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-4 py-2">#</th><th className="px-4 py-2">Vật tư</th><th className="px-4 py-2">Sai lệch</th>
          <th className="px-4 py-2 text-right">Đặt</th><th className="px-4 py-2 text-right">Phiếu giao</th><th className="px-4 py-2 text-right">Thực nhận</th><th className="px-4 py-2 text-right">Đạt</th>
          <th className="px-4 py-2 text-right">Số lượng sai lệch</th><th className="px-4 py-2">Xử lý</th></tr></thead>
        <tbody className="divide-y divide-line">{d.lines.map(l => (
          <tr key={l.id}>
            <td className="px-4 py-2">{l.lineNo}</td>
            <td className="px-4 py-2"><span className="font-mono text-xs">{l.materialCode}</span> {l.materialName}{l.note && <span className="block text-xs text-ink-muted">{l.note}</span>}</td>
            <td className="px-4 py-2">{discrepancyIssue[l.issueType] ?? l.issueType}</td>
            <td className="px-4 py-2 text-right tabular-nums">{fmtNumber(l.orderedQuantity)}</td>
            <td className="px-4 py-2 text-right tabular-nums">{fmtNumber(l.deliveredQuantity)}</td>
            <td className="px-4 py-2 text-right tabular-nums">{fmtNumber(l.actualQuantity)}</td>
            <td className="px-4 py-2 text-right tabular-nums">{fmtNumber(l.acceptedQuantity)}</td>
            <td className="whitespace-nowrap px-4 py-2 text-right font-medium tabular-nums">{fmtNumber(l.issueQuantity)} {l.uomCode}</td>
            <td className="px-4 py-2">{l.resolution ? <>{discrepancyResolution[l.resolution]}{l.discountAmount > 0 && <span className="block text-xs tabular-nums text-ink-muted">{fmtMoney(l.discountAmount)}</span>}</> : '—'}</td>
          </tr>))}</tbody>
      </table></div></Card>
      <ResolveDialog doc={d} open={dlg === 'resolve'} onClose={() => setDlg(null)} onSaved={set} />
      <ConfirmDialog open={dlg === 'confirm'} onClose={() => setDlg(null)} title="Xác nhận biên bản" confirmLabel="Xác nhận"
        message="Biên bản được khóa; người lập đơn hàng và nhân viên mua hàng phụ trách nhận thông báo để chốt cách xử lý với nhà cung cấp."
        onConfirm={async () => { set(await discrepancyApi.confirm(id)); toast.success('Đã xác nhận và thông báo phòng vật tư.'); }} />
      <ConfirmDialog open={dlg === 'cancel'} onClose={() => setDlg(null)} title="Hủy biên bản" confirmLabel="Hủy biên bản" tone="danger" requireReason
        message="Biên bản chuyển sang Đã hủy (không xóa)."
        onConfirm={async r => { set(await discrepancyApi.cancel(id, r)); toast.success('Đã hủy biên bản.'); }} />
    </>
  );
}
