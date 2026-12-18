import { useMemo, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Calculator, CheckCircle2, Copy, Edit3, Lock, Plus, Table2, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardHeader, EmptyState, ErrorState, Field, IconButton, Input, Modal, PageLoader, Select, cx, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { MaterialPicker, type MaterialPick } from '../../components/EntityPicker';
import { useCan } from '../../hooks/usePermission';
import { boqApi, estimateApi, materialApi } from '../../services/commercialApi';
import { constructionApi } from '../../services/operationsApi';
import { HttpError } from '../../services/http';
import { useAuth } from '../../stores/authStore';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { BoqDetail, BoqItemDto } from '../../types/commercial';
import { P } from '../../types/permissions';
import { fmtDateTime, fmtMoney, fmtNumber, parseNumber } from '../../utils/format';
import { estimateTotal } from '../../utils/estimate';
import { BoqCheckCard, BoqImportButton } from '../../modules/tenderintel/BoqIntelPanel';
import { boqItemType, boqStatus, boqType, estimateStatus, estimateType } from '../../utils/labels';

interface Row { item: BoqItemDto; depth: number; total: number }
/** Depth-first order by sortOrder; section totals are the sum of their descendants (sections themselves carry no amount). */
function flatten(items: BoqItemDto[]): Row[] {
  const kids = new Map<number | null, BoqItemDto[]>();
  for (const i of items) { const k = i.parentItemId ?? null; kids.set(k, [...(kids.get(k) ?? []), i]); }
  for (const l of kids.values()) l.sort((a, b) => a.sortOrder - b.sortOrder || a.itemNo.localeCompare(b.itemNo, 'vi', { numeric: true }));
  const out: Row[] = [];
  const walk = (parent: number | null, depth: number): number => {
    let sum = 0;
    for (const i of kids.get(parent) ?? []) {
      const row: Row = { item: i, depth, total: i.amount };
      out.push(row);
      if (i.itemType === 'SECTION') row.total = walk(i.id, depth + 1);
      sum += row.total;
    }
    return sum;
  };
  walk(null, 0);
  return out;
}

const emptyItem = { parentItemId: '', itemNo: '', itemType: 'WORK', description: '', specification: '', uomId: '', quantity: '', unitPrice: '', materialId: null as number | null, materialLabel: null as string | null, costCodeId: '', sortOrder: '', wbsItemId: '' };

function ItemDialog({ boq, item, open, onClose, onSaved }: { boq: BoqDetail; item: BoqItemDto | null; open: boolean; onClose: () => void; onSaved: (b: BoqDetail) => void }) {
  const cat = useQuery({ queryKey: ['material-catalog'], queryFn: materialApi.catalog, staleTime: 300_000, enabled: open });
  const costs = useQuery({ queryKey: ['cost-codes'], queryFn: boqApi.costCodes, staleTime: 300_000, enabled: open });
  // V066: a line of a project BOQ may carry its WBS item (construction BOQ: how the work is built and costed)
  const wbs = useQuery({ queryKey: ['wbs-progress', boq.projectId], queryFn: () => constructionApi.progress(boq.projectId!), enabled: open && !!boq.projectId, staleTime: 60_000 });
  const [f, setF] = useState(emptyItem);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const [lastOpen, setLastOpen] = useState(false);
  if (open !== lastOpen) { // reset when the dialog opens (render-phase sync, no effect needed)
    setLastOpen(open);
    if (open) {
      setErrs({});
      setF(item ? {
        parentItemId: item.parentItemId?.toString() ?? '', itemNo: item.itemNo, itemType: item.itemType, description: item.description, specification: item.specification ?? '',
        uomId: item.uomId?.toString() ?? '', quantity: String(item.quantity), unitPrice: String(item.unitPrice), materialId: item.materialId,
        materialLabel: item.materialId ? `${item.materialCode}` : null, costCodeId: item.costCodeId?.toString() ?? '', sortOrder: String(item.sortOrder),
        wbsItemId: item.wbsItemId?.toString() ?? '',
      } : { ...emptyItem, sortOrder: String((Math.max(0, ...boq.items.map(i => i.sortOrder)) + 10)) });
    }
  }
  const section = f.itemType === 'SECTION';
  const save = async () => {
    setBusy(true); setErrs({});
    try {
      const body = {
        parentItemId: f.parentItemId ? Number(f.parentItemId) : null, itemNo: f.itemNo.trim(), itemType: f.itemType, description: f.description.trim(), specification: f.specification.trim() || null,
        uomId: section ? null : f.uomId ? Number(f.uomId) : null, quantity: section ? 0 : parseNumber(f.quantity) ?? 0, unitPrice: section ? 0 : parseNumber(f.unitPrice) ?? 0,
        materialId: section ? null : f.materialId, costCodeId: f.costCodeId ? Number(f.costCodeId) : null, sortOrder: Number(f.sortOrder) || 0,
        wbsItemId: boq.projectId && f.wbsItemId ? Number(f.wbsItemId) : null,
      };
      onSaved(item ? await boqApi.updateItem(boq.id, item.id, body) : await boqApi.addItem(boq.id, body));
      toast.success(item ? 'Đã cập nhật dòng.' : 'Đã thêm dòng.'); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  const sections = boq.items.filter(i => i.itemType === 'SECTION' && i.id !== item?.id);
  const q = parseNumber(f.quantity) ?? 0, p = parseNumber(f.unitPrice) ?? 0;
  return (
    <Modal open={open} onClose={onClose} size="lg" title={item ? `Sửa dòng ${item.itemNo}` : 'Thêm dòng BOQ'}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-6">
        <Field label="Loại" className="sm:col-span-2" error={errs.itemType}><Select value={f.itemType} onChange={e => setF({ ...f, itemType: e.target.value })}>{Object.entries(boqItemType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Số hiệu" required className="sm:col-span-2" error={errs.itemNo}><Input value={f.itemNo} onChange={e => setF({ ...f, itemNo: e.target.value })} placeholder="VD: A.1.2" /></Field>
        <Field label="Thứ tự" className="sm:col-span-2" error={errs.sortOrder}><Input type="number" value={f.sortOrder} onChange={e => setF({ ...f, sortOrder: e.target.value })} /></Field>
        <Field label="Thuộc hạng mục" className="sm:col-span-6" error={errs.parentItemId}>
          <Select value={f.parentItemId} onChange={e => setF({ ...f, parentItemId: e.target.value })}><option value="">— Cấp gốc —</option>{sections.map(s => <option key={s.id} value={s.id}>{s.itemNo} – {s.description}</option>)}</Select>
        </Field>
        <Field label="Diễn giải" required className="sm:col-span-6" error={errs.description}><Input value={f.description} onChange={e => setF({ ...f, description: e.target.value })} /></Field>
        {!section && <>
          <Field label="Vật tư (nếu là dòng vật tư)" className="sm:col-span-6" error={errs.materialId}>
            <MaterialPicker value={f.materialId} valueLabel={f.materialLabel} onChange={(id, l, it) => {
              const m = it?.extra as MaterialPick | undefined;
              setF({ ...f, materialId: id, materialLabel: l, description: f.description || m?.materialName || '', uomId: m ? String(cat.data?.uoms.find(u => u.uomCode === m.baseUomCode)?.id ?? f.uomId) : f.uomId });
            }} />
          </Field>
          <Field label="Quy cách" className="sm:col-span-6" error={errs.specification}><Input value={f.specification} onChange={e => setF({ ...f, specification: e.target.value })} /></Field>
          <Field label="ĐVT" className="sm:col-span-2" error={errs.uomId}><Select value={f.uomId} onChange={e => setF({ ...f, uomId: e.target.value })}><option value="">—</option>{cat.data?.uoms.map(u => <option key={u.id} value={u.id}>{u.uomCode}</option>)}</Select></Field>
          <Field label="Khối lượng" className="sm:col-span-2" error={errs.quantity}><Input inputMode="decimal" value={f.quantity} onChange={e => setF({ ...f, quantity: e.target.value })} /></Field>
          <Field label="Đơn giá" className="sm:col-span-2" error={errs.unitPrice}><Input inputMode="decimal" value={f.unitPrice} onChange={e => setF({ ...f, unitPrice: e.target.value })} /></Field>
        </>}
        <Field label="Mã chi phí" className="sm:col-span-3" error={errs.costCodeId}>
          <Select value={f.costCodeId} onChange={e => setF({ ...f, costCodeId: e.target.value })}><option value="">—</option>{costs.data?.filter(c => c.isActive).map(c => <option key={c.id} value={c.id}>{c.costCode} – {c.costName}</option>)}</Select>
        </Field>
        {boq.projectId && <Field label="Hạng mục WBS" className="sm:col-span-6" error={errs.wbsItemId}
          hint={boq.boqType === 'CONSTRUCTION' ? 'BOQ thi công: gắn công việc với WBS để lập ngân sách, theo dõi chi phí và lợi nhuận theo công việc.' : undefined}>
          <Select value={f.wbsItemId} onChange={e => setF({ ...f, wbsItemId: e.target.value })}><option value="">—</option>
            {wbs.data?.items.filter(w => w.status === 'ACTIVE' || String(w.id) === f.wbsItemId).map(w => <option key={w.id} value={w.id}>{w.wbsCode} – {w.wbsName}</option>)}</Select>
        </Field>}
        {!section && <p className="self-end text-right text-sm sm:col-span-3">Thành tiền: <b className="tabular-nums">{fmtMoney(q * p)}</b></p>}
      </div>
    </Modal>
  );
}

function EstimateDialog({ boq, open, onClose }: { boq: BoqDetail; open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const [f, setF] = useState({ estimateType: boq.tenderPackageId ? 'TENDER' : 'BUDGET', oh: '6.5', profit: '5.5', vat: '8' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const n = (s: string) => parseNumber(s) ?? 0;
  const save = async () => {
    setBusy(true); setErrs({});
    try {
      await estimateApi.create({ boqId: boq.id, estimateType: f.estimateType, overheadPct: n(f.oh), profitPct: n(f.profit), vatPct: n(f.vat) });
      qc.invalidateQueries({ queryKey: ['boq', boq.id] }); toast.success('Đã lập dự toán – chờ người khác phê duyệt.'); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="md" title="Lập dự toán từ BOQ" description="Tổng = (Chi phí trực tiếp + Chung + Lợi nhuận) × (1 + VAT). Chi phí chung tính trên trực tiếp; lợi nhuận tính trên (trực tiếp + chung)."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lập dự toán</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Loại dự toán" error={errs.estimateType}><Select value={f.estimateType} onChange={e => setF({ ...f, estimateType: e.target.value })}>{Object.entries(estimateType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Chi phí chung (%)" error={errs.overheadPct}><Input inputMode="decimal" value={f.oh} onChange={e => setF({ ...f, oh: e.target.value })} /></Field>
        <Field label="Lợi nhuận (%)" error={errs.profitPct}><Input inputMode="decimal" value={f.profit} onChange={e => setF({ ...f, profit: e.target.value })} /></Field>
        <Field label="VAT (%)" error={errs.vatPct}><Input inputMode="decimal" value={f.vat} onChange={e => setF({ ...f, vat: e.target.value })} /></Field>
      </div>
      <dl className="mt-4 grid grid-cols-2 gap-1 rounded-lg bg-slate-50 p-3 text-sm">
        <dt className="text-ink-muted">Chi phí trực tiếp</dt><dd className="text-right tabular-nums">{fmtMoney(boq.totalAmount)}</dd>
        <dt className="font-semibold">Tổng dự toán (xem trước)</dt><dd className="text-right font-semibold tabular-nums">{fmtMoney(estimateTotal(boq.totalAmount, n(f.oh), n(f.profit), n(f.vat)))}</dd>
      </dl>
    </Modal>
  );
}

export default function BoqDetailPage() {
  const id = Number(useParams().id);
  const nav = useNavigate();
  const qc = useQueryClient();
  const me = useAuth(s => s.me);
  const canManage = useCan(P.est.boqManage);
  const canEstimate = useCan(P.est.estimateManage);
  const canApprove = useCan(P.est.estimateApprove);
  const q = useQuery({ queryKey: ['boq', id], queryFn: () => boqApi.get(id) });
  const rows = useMemo(() => (q.data ? flatten(q.data.items) : []), [q.data]);
  const [itemDlg, setItemDlg] = useState<{ open: boolean; item: BoqItemDto | null }>({ open: false, item: null });
  const [remove, setRemove] = useState<BoqItemDto | null>(null);
  const [confirm, setConfirm] = useState<null | 'approve' | 'lock' | 'version'>(null);
  const [estOpen, setEstOpen] = useState(false);
  useCrumb(`/boqs/${id}`, q.data ? `${q.data.boqNo} v${q.data.versionNo}` : undefined);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const b = q.data;
  const set = (d: BoqDetail) => { qc.setQueryData(['boq', d.id], d); qc.invalidateQueries({ queryKey: ['boqs'] }); };
  const editable = canManage && b.status === 'DRAFT' && !b.isLocked;
  const showWbs = b.boqType === 'CONSTRUCTION' || b.items.some(i => i.wbsItemId);
  const decide = async (estId: number, approve: boolean) => {
    try { await (approve ? estimateApi.approve(estId) : estimateApi.reject(estId)); qc.invalidateQueries({ queryKey: ['boq', id] }); toast.success(approve ? 'Đã duyệt dự toán.' : 'Đã từ chối dự toán.'); }
    catch (e) { toast.error(e); }
  };
  const confirmCfg = {
    approve: { title: 'Duyệt BOQ', msg: 'Sau khi duyệt, BOQ không sửa được; thay đổi phải tạo phiên bản mới. Người lập không được tự duyệt.', label: 'Duyệt', run: () => boqApi.approve(id) },
    lock: { title: 'Khóa BOQ', msg: 'BOQ bị khóa làm căn cứ cho hợp đồng/ngân sách.', label: 'Khóa', run: () => boqApi.lock(id) },
    version: { title: 'Tạo phiên bản mới', msg: 'Sao chép toàn bộ cây hạng mục sang phiên bản mới (Nháp). Phiên bản hiện tại chuyển sang "Đã thay thế".', label: 'Tạo phiên bản', run: () => boqApi.newVersion(id, null) },
  } as const;
  return (
    <>
      <PageHeader title={b.boqName}
        meta={<><Badge>{b.boqNo}</Badge><Badge tone="neutral">Phiên bản {b.versionNo}</Badge><Badge tone={boqStatus[b.status]?.tone}>{b.isLocked && <Lock className="h-3 w-3" aria-hidden />}{boqStatus[b.status]?.label}</Badge><Badge tone="neutral">{boqType[b.boqType] ?? b.boqType}</Badge></>}
        subtitle={<>{b.projectId ? <>Dự án <Link className="font-medium text-primary hover:underline" to={`/projects/${b.projectId}`}>{b.projectCode} – {b.projectName}</Link></> : <>Gói thầu <Link className="font-medium text-primary hover:underline" to={`/tenders/${b.tenderPackageId}`}>{b.packageCode} – {b.packageName}</Link></>}
          {b.sourceBoqId && <> · <Link className="text-primary hover:underline" to={`/boqs/${b.sourceBoqId}`}>phiên bản trước</Link></>}</>}
        actions={<>
          <Link to={`/boqs/${b.id}/sheet`} className="inline-flex min-h-10 items-center gap-2 rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"><Table2 className="h-4 w-4" aria-hidden />Bảng dự toán</Link>
          {canApprove && b.status === 'DRAFT' && b.createdBy !== me?.userId && <Button variant="success" icon={<CheckCircle2 className="h-4 w-4" />} onClick={() => setConfirm('approve')}>Duyệt BOQ</Button>}
          {canManage && b.status === 'APPROVED' && <Button variant="secondary" icon={<Lock className="h-4 w-4" />} onClick={() => setConfirm('lock')}>Khóa</Button>}
          {canManage && (b.status === 'APPROVED' || b.status === 'LOCKED') && <Button variant="secondary" icon={<Copy className="h-4 w-4" />} onClick={() => setConfirm('version')}>Phiên bản mới</Button>}
          {canEstimate && b.status !== 'SUPERSEDED' && <Button icon={<Calculator className="h-4 w-4" />} onClick={() => setEstOpen(true)}>Lập dự toán</Button>}
        </>} />
      {b.status === 'SUPERSEDED' && <Alert tone="warning" className="mb-4">Phiên bản này đã được thay thế – chỉ xem.</Alert>}
      <div className="space-y-4">
        <Card>
          <CardHeader title={<span>Bảng khối lượng · <span className="tabular-nums">{fmtMoney(b.totalAmount, b.currencyCode)}</span></span>}
            actions={editable && <div className="flex flex-wrap gap-2">
              <BoqImportButton boq={b} onImported={() => qc.invalidateQueries({ queryKey: ['boq', id] })} />
              <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setItemDlg({ open: true, item: null })}>Thêm dòng</Button>
            </div>} />
          {rows.length === 0 ? <EmptyState title="BOQ trống" description="Thêm hạng mục (Section) rồi các dòng công tác/vật tư bên trong, hoặc nhập từ tệp Excel." /> : (
            <div className="overflow-x-auto"><table className="w-full min-w-[900px] text-left text-sm">
              <caption className="sr-only">Bảng khối lượng</caption>
              <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
                <th className="px-3 py-2">Số hiệu</th><th className="px-3 py-2">Diễn giải</th><th className="px-3 py-2">ĐVT</th><th className="px-3 py-2 text-right">Khối lượng</th>
                <th className="px-3 py-2 text-right">Đơn giá</th><th className="px-3 py-2 text-right">Thành tiền</th><th className="px-3 py-2">Mã CP</th>{showWbs && <th className="px-3 py-2">WBS</th>}{editable && <th className="px-3 py-2"><span className="sr-only">Thao tác</span></th>}</tr></thead>
              <tbody className="divide-y divide-line">{rows.map(({ item: i, depth, total }) => {
                const sec = i.itemType === 'SECTION';
                return (
                  <tr key={i.id} className={cx(sec && 'bg-slate-50 font-semibold')}>
                    <td className="whitespace-nowrap px-3 py-2 font-mono text-xs">{i.itemNo}</td>
                    <td className="px-3 py-2" style={{ paddingLeft: `${0.75 + depth * 1.25}rem` }}>{i.description}
                      {!sec && (i.specification || i.materialCode) && <p className="text-xs font-normal text-ink-muted">{[i.materialCode, i.specification].filter(Boolean).join(' · ')}</p>}
                      {!sec && i.itemType !== 'WORK' && <Badge tone="neutral" className="ml-1">{boqItemType[i.itemType]}</Badge>}</td>
                    <td className="px-3 py-2">{i.uomCode ?? ''}</td>
                    <td className="px-3 py-2 text-right tabular-nums">{sec ? '' : fmtNumber(i.quantity)}</td>
                    <td className="px-3 py-2 text-right tabular-nums">{sec ? '' : fmtNumber(i.unitPrice)}</td>
                    <td className="px-3 py-2 text-right tabular-nums">{fmtNumber(total)}</td>
                    <td className="px-3 py-2 text-xs">{i.costCode ?? ''}</td>
                    {showWbs && <td className="px-3 py-2 text-xs" title={i.wbsName ?? undefined}>{i.wbsCode ?? ''}</td>}
                    {editable && <td className="whitespace-nowrap px-3 py-2 text-right">
                      <IconButton label={`Sửa ${i.itemNo}`} onClick={() => setItemDlg({ open: true, item: i })}><Edit3 className="h-4 w-4" /></IconButton>
                      <IconButton label={`Xóa ${i.itemNo}`} onClick={() => setRemove(i)}><Trash2 className="h-4 w-4" /></IconButton></td>}
                  </tr>);
              })}</tbody>
              <tfoot><tr className="border-t-2 border-line font-semibold"><td colSpan={5} className="px-3 py-2 text-right">Tổng chi phí trực tiếp</td><td className="px-3 py-2 text-right tabular-nums">{fmtNumber(b.totalAmount)}</td><td colSpan={(editable ? 2 : 1) + (showWbs ? 1 : 0)} /></tr></tfoot>
            </table></div>
          )}
        </Card>
        {b.items.length > 0 && <BoqCheckCard boqId={b.id} />}
        <Card>
          <CardHeader title="Dự toán" subtitle="Dự toán được người khác người lập phê duyệt; gói thầu chỉ dùng dự toán đã duyệt để trình giá." />
          {b.estimates.length === 0 ? <EmptyState title="Chưa lập dự toán" /> : (
            <div className="overflow-x-auto"><table className="w-full text-left text-sm">
              <caption className="sr-only">Dự toán</caption>
              <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-3 py-2">Số</th><th className="px-3 py-2">Loại</th><th className="px-3 py-2 text-right">Trực tiếp</th><th className="px-3 py-2 text-right">Chung</th><th className="px-3 py-2 text-right">Lợi nhuận</th><th className="px-3 py-2 text-right">VAT</th><th className="px-3 py-2 text-right">Tổng</th><th className="px-3 py-2">Trạng thái</th><th className="px-3 py-2"><span className="sr-only">Thao tác</span></th></tr></thead>
              <tbody className="divide-y divide-line">{b.estimates.map(e => (
                <tr key={e.id}>
                  <td className="px-3 py-2"><p className="font-medium">{e.estimateNo}</p><p className="text-xs text-ink-muted">{e.createdByName} · {fmtDateTime(e.createdAt)}</p></td>
                  <td className="px-3 py-2">{estimateType[e.estimateType] ?? e.estimateType}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{fmtNumber(e.directCost)}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{fmtNumber(e.overheadAmount)}<p className="text-xs text-ink-muted">{e.overheadPct}%</p></td>
                  <td className="px-3 py-2 text-right tabular-nums">{fmtNumber(e.profitAmount)}<p className="text-xs text-ink-muted">{e.profitPct}%</p></td>
                  <td className="px-3 py-2 text-right tabular-nums">{fmtNumber(e.vatAmount)}<p className="text-xs text-ink-muted">{e.vatPct}%</p></td>
                  <td className="px-3 py-2 text-right font-semibold tabular-nums">{fmtNumber(e.totalAmount)}</td>
                  <td className="px-3 py-2"><Badge tone={estimateStatus[e.status]?.tone}>{estimateStatus[e.status]?.label ?? e.status}</Badge></td>
                  <td className="whitespace-nowrap px-3 py-2 text-right">{canApprove && e.status === 'DRAFT' && e.createdBy !== me?.userId && <>
                    <Button size="sm" variant="success" onClick={() => decide(e.id, true)}>Duyệt</Button> <Button size="sm" variant="ghost" onClick={() => decide(e.id, false)}>Từ chối</Button></>}</td>
                </tr>))}</tbody>
            </table></div>
          )}
        </Card>
      </div>
      <ItemDialog boq={b} item={itemDlg.item} open={itemDlg.open} onClose={() => setItemDlg({ open: false, item: null })} onSaved={set} />
      <EstimateDialog boq={b} open={estOpen} onClose={() => setEstOpen(false)} />
      <ConfirmDialog open={!!remove} onClose={() => setRemove(null)} title="Xóa dòng BOQ" message={`Xóa dòng ${remove?.itemNo ?? ''}? Hạng mục còn dòng con không xóa được.`} confirmLabel="Xóa" tone="danger"
        onConfirm={async () => { set(await boqApi.removeItem(id, remove!.id)); toast.success('Đã xóa dòng.'); }} />
      {confirm && <ConfirmDialog open onClose={() => setConfirm(null)} title={confirmCfg[confirm].title} message={confirmCfg[confirm].msg} confirmLabel={confirmCfg[confirm].label}
        onConfirm={async () => { const d = await confirmCfg[confirm].run(); set(d); toast.success('Đã cập nhật.'); if (d.id !== id) nav(`/boqs/${d.id}`); }} />}
    </>
  );
}
