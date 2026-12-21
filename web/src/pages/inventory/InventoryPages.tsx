import { useEffect, useLayoutEffect, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Ban, BookOpenCheck, CheckCircle2, ClipboardCheck, Edit3, Lock, Plus, Save, Trash2, Warehouse } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, IconButton, Input, Modal, PageLoader, Select, Skeleton, Tabs, Textarea, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { MaterialPicker, ProjectPicker } from '../../components/EntityPicker';
import { Can } from '../../components/Can';
import { useCan } from '../../hooks/usePermission';
import { useListState } from '../../hooks/useListState';
import { ApprovalCard, Info, today } from '../../modules/purchasing/shared';
import { inventoryApi, stockCountApi, stockDocApi, warehouseApi } from '../../services/operationsApi';
import { HttpError } from '../../services/http';
import { deliveryApi } from '../../services/procurementApi';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { ListParams } from '../../types/api';
import { blank, splitSerials, type Line } from './stockLines';
import { SerialsTab } from './SerialsTab';
import { availableQty, failedLines, qcHold, qcLineNote, quarantineLines, supplierReturnLines } from './qcActions';
import type { BalanceItem, StockCountListItem, StockDocDetail, StockDocInput, StockDocListItem, StockLineInput, WarehouseDetail, WarehouseListItem } from '../../types/operations';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtMoney, fmtNumber, parseNumber } from '../../utils/format';
import { qcStatus, stockCountStatus, stockDocCreatable, stockDocStatus, stockDocType, warehouseStatus, warehouseType } from '../../utils/labels';
import { ProcessMapButton, DocumentTraceButton } from '../../modules/processCenter/ProcessButtons';

const errMsg = (e: unknown) => (e instanceof HttpError ? e.message : String(e));
const INBOUND = ['RECEIPT', 'TRANSFER_IN', 'RETURN_FROM_SITE'];

/** Proof of the phase-4 rule "tồn kho = tổng sổ kho" for the whole company. */
export function StockReconcileBanner() {
  const q = useQuery({ queryKey: ['stock-recon'], queryFn: inventoryApi.reconciliation });
  if (q.isLoading) return <Skeleton className="mb-4 h-12 w-full" />;
  if (q.error || !q.data) return null;
  const r = q.data;
  return r.reconciled ? (
    <div className="mb-4 flex items-start gap-3 rounded-lg border border-success/30 bg-success-soft p-3 text-sm">
      <CheckCircle2 className="mt-0.5 h-5 w-5 shrink-0 text-success" aria-hidden />
      <p><b>Tồn kho khớp sổ kho.</b> {fmtNumber(r.checked)} số dư (kho × vật tư × lô) bằng tổng các bút toán nhập – xuất bất biến, cả số lượng và giá trị.</p>
    </div>
  ) : (
    <Alert tone="danger" className="mb-4">
      <p className="font-medium">Phát hiện {r.mismatches.length} số dư lệch sổ kho – cần kiểm tra ngay:</p>
      <ul className="mt-1 list-disc pl-5">{r.mismatches.slice(0, 5).map(m => <li key={`${m.warehouseId}-${m.materialId}-${m.lotId}`}>{m.warehouseCode} / {m.materialCode}: tồn {fmtNumber(m.balanceQty)} ≠ sổ {fmtNumber(m.ledgerQty)}</li>)}</ul>
    </Alert>
  );
}

// ---- warehouses -----------------------------------------------------------------------------------------------------------

export function WarehouseFormDialog({ open, onClose, wh, projectId, onSaved }: { open: boolean; onClose: () => void; wh?: WarehouseDetail; projectId?: number; onSaved: (w: WarehouseDetail) => void }) {
  const qc = useQueryClient();
  const [f, setF] = useState({ code: '', name: '', type: 'CENTRAL', projectId: null as number | null, projectLabel: null as string | null, address: '' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (!open) return;
    setErrs({});
    setF(wh ? { code: wh.warehouseCode, name: wh.warehouseName, type: wh.warehouseType, projectId: wh.projectId, projectLabel: wh.projectCode ? `${wh.projectCode} – ${wh.projectName}` : null, address: wh.address ?? '' }
      : { code: '', name: '', type: projectId ? 'SITE' : 'CENTRAL', projectId: projectId ?? null, projectLabel: null, address: '' });
  }, [open, wh, projectId]);
  const save = async () => {
    const fe: Record<string, string> = {};
    if (!f.name.trim()) fe.warehouseName = 'Nhập tên kho.';
    if (f.type === 'SITE' && !f.projectId) fe.projectId = 'Kho công trình phải gắn dự án.';
    setErrs(fe); if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      const body = { warehouseCode: f.code.trim() || null, warehouseName: f.name.trim(), warehouseType: f.type, projectId: f.projectId, address: f.address.trim() || null, keeperUserId: wh?.keeperUserId ?? null, rowVersion: wh?.rowVersion ?? null };
      const saved = wh ? await warehouseApi.update(wh.id, body) : await warehouseApi.create(body);
      qc.invalidateQueries({ queryKey: ['warehouses'] }); qc.invalidateQueries({ queryKey: ['warehouse', saved.id] });
      toast.success(wh ? 'Đã cập nhật kho.' : `Đã tạo kho ${saved.warehouseCode}.`); onSaved(saved); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title={wh ? `Sửa kho ${wh.warehouseCode}` : 'Tạo kho'} description="Kho công trình thuộc một dự án và theo phạm vi dữ liệu của dự án đó."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Mã kho" error={errs.warehouseCode} hint="Bỏ trống để hệ thống cấp (KHO-###)"><Input value={f.code} onChange={e => setF({ ...f, code: e.target.value })} maxLength={50} /></Field>
        <Field label="Loại kho" required error={errs.warehouseType}><Select value={f.type} onChange={e => setF({ ...f, type: e.target.value })}>{Object.entries(warehouseType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Tên kho" required error={errs.warehouseName} className="sm:col-span-2"><Input value={f.name} onChange={e => setF({ ...f, name: e.target.value })} maxLength={255} /></Field>
        <Field label="Dự án" required={f.type === 'SITE'} error={errs.projectId} className="sm:col-span-2">
          <ProjectPicker openOnly value={f.projectId} valueLabel={f.projectLabel} onChange={(id, l) => setF({ ...f, projectId: id, projectLabel: l })} />
        </Field>
        <Field label="Địa chỉ" error={errs.address} className="sm:col-span-2"><Input value={f.address} onChange={e => setF({ ...f, address: e.target.value })} maxLength={500} /></Field>
      </div>
    </Modal>
  );
}

export function WarehouseListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const q = useQuery({ queryKey: ['warehouses', params], queryFn: () => warehouseApi.list(params), placeholderData: keepPreviousData });
  const [open, setOpen] = useState(false);
  const columns: Column<WarehouseListItem>[] = [
    { key: 'code', header: 'Mã', sortKey: 'warehouseCode', cell: r => <span className="font-medium text-primary">{r.warehouseCode}</span> },
    { key: 'name', header: 'Tên kho', sortKey: 'warehouseName', cell: r => <div><p className="font-medium">{r.warehouseName}</p>{r.isCounting && <Badge tone="warning">Đang kiểm kê</Badge>}</div> },
    { key: 'type', header: 'Loại', sortKey: 'warehouseType', cell: r => warehouseType[r.warehouseType] ?? r.warehouseType, hideBelow: 'md' },
    { key: 'prj', header: 'Dự án', cell: r => r.projectCode ?? '—', hideBelow: 'md' },
    { key: 'mat', header: 'Mặt hàng', align: 'right', cell: r => fmtNumber(r.materials), hideBelow: 'lg' },
    { key: 'val', header: 'Giá trị tồn', align: 'right', cell: r => <span className="whitespace-nowrap tabular-nums">{fmtMoney(r.stockValue)}</span> },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => <LabelBadge map={warehouseStatus} status={r.status} dot /> },
  ];
  return (
    <>
      <PageHeader title="Danh sách kho" subtitle="Kho tổng và kho từng công trình. Tồn kho chỉ thay đổi khi ghi sổ chứng từ; mỗi dòng ghi sổ tạo một bút toán sổ kho bất biến."
        actions={<>
          <Button variant="secondary" onClick={() => nav('/stock-documents')}>Chứng từ kho</Button>
          <Button variant="secondary" onClick={() => nav('/stock-counts')}>Kiểm kê</Button>
          <Can perm={P.inv.warehouseManage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Tạo kho</Button></Can>
        </>} />
      <StockReconcileBanner />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo mã, tên kho, dự án…" label="Tìm kho" />
          <Select aria-label="Lọc theo loại kho" value={(params.warehouseType as string) ?? ''} onChange={e => update({ warehouseType: e.target.value })} className="md:w-48">
            <option value="">Mọi loại kho</option>{Object.entries(warehouseType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </Select>
        </div>
        <DataTable caption="Danh sách kho" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/warehouses/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          empty={<EmptyState icon={<Warehouse className="h-6 w-6" />} title="Chưa có kho" description="Tạo kho tổng hoặc kho công trình để bắt đầu nhập – xuất vật tư." />}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="truncate font-medium">{r.warehouseCode} · {r.warehouseName}</p><LabelBadge map={warehouseStatus} status={r.status} /></div>
              <p className="text-xs text-ink-muted">{warehouseType[r.warehouseType]}{r.projectCode ? ` · ${r.projectCode}` : ''} · {fmtMoney(r.stockValue)}</p>
            </div>
          )} />
      </Card>
      <WarehouseFormDialog open={open} onClose={() => setOpen(false)} onSaved={w => nav(`/warehouses/${w.id}`)} />
    </>
  );
}

function StockCardDialog({ warehouseId, item, onClose }: { warehouseId: number; item: BalanceItem | null; onClose: () => void }) {
  const [range, setRange] = useState({ from: '', to: '' });
  const q = useQuery({
    queryKey: ['stock-card', warehouseId, item?.materialId, range], enabled: !!item,
    queryFn: () => inventoryApi.stockCard({ warehouseId, materialId: item!.materialId, from: range.from || undefined, to: range.to || undefined }),
  });
  return (
    <Modal open={!!item} onClose={onClose} size="xl" title={`Thẻ kho: ${item?.materialCode ?? ''} – ${item?.materialName ?? ''}`} description="Số dư chạy theo ngày ghi sổ; giá trị theo bình quân gia quyền di động.">
      <div className="mb-3 grid gap-3 sm:grid-cols-2">
        <Field label="Từ ngày"><Input type="date" value={range.from} onChange={e => setRange({ ...range, from: e.target.value })} /></Field>
        <Field label="Đến ngày"><Input type="date" value={range.to} onChange={e => setRange({ ...range, to: e.target.value })} /></Field>
      </div>
      {q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data ? <Skeleton className="h-24 w-full" /> : (
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <caption className="sr-only">Thẻ kho</caption>
            <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
              <th scope="col" className="px-3 py-2 text-left">Ngày</th><th scope="col" className="px-3 py-2 text-left">Chứng từ</th><th scope="col" className="px-3 py-2 text-right">Nhập</th>
              <th scope="col" className="px-3 py-2 text-right">Xuất</th><th scope="col" className="px-3 py-2 text-right">Đơn giá</th><th scope="col" className="px-3 py-2 text-right">Tồn</th><th scope="col" className="px-3 py-2 text-right">Giá trị tồn</th>
            </tr></thead>
            <tbody className="divide-y divide-line">
              <tr className="bg-slate-50/50"><td className="px-3 py-2" colSpan={5}>Tồn đầu kỳ ({fmtDate(q.data.from)})</td><td className="px-3 py-2 text-right tabular-nums">{fmtNumber(q.data.openingQty)}</td><td className="px-3 py-2 text-right tabular-nums">{fmtMoney(q.data.openingValue)}</td></tr>
              {q.data.rows.map((r, i) => (
                <tr key={i}>
                  <td className="whitespace-nowrap px-3 py-2">{fmtDate(r.movementDate)}</td>
                  <td className="px-3 py-2"><Link className="text-primary hover:underline" to={`/stock-documents/${r.documentId}`}>{r.docNo}</Link><span className="block text-xs text-ink-muted">{stockDocType[r.docType]}{r.lotNo ? ` · lô ${r.lotNo}` : ''}</span></td>
                  <td className="px-3 py-2 text-right tabular-nums">{r.qtyIn ? fmtNumber(r.qtyIn) : ''}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{r.qtyOut ? fmtNumber(r.qtyOut) : ''}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{fmtNumber(r.unitCost)}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{fmtNumber(r.balanceQty)}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{fmtMoney(r.balanceValue)}</td>
                </tr>
              ))}
              <tr className="font-medium"><td className="px-3 py-2" colSpan={2}>Cộng kỳ / tồn cuối ({fmtDate(q.data.to)})</td><td className="px-3 py-2 text-right tabular-nums">{fmtNumber(q.data.inQty)}</td><td className="px-3 py-2 text-right tabular-nums">{fmtNumber(q.data.outQty)}</td><td /><td className="px-3 py-2 text-right tabular-nums">{fmtNumber(q.data.closingQty)}</td><td className="px-3 py-2 text-right tabular-nums">{fmtMoney(q.data.closingValue)}</td></tr>
            </tbody>
          </table>
        </div>)}
    </Modal>
  );
}

function BalancesTab({ w }: { w: WarehouseDetail }) {
  const [p, setP] = useState<ListParams>({ warehouseId: w.id, page: 1, pageSize: 20 });
  const q = useQuery({ queryKey: ['balances', p], queryFn: () => inventoryApi.balances(p), placeholderData: keepPreviousData });
  const [card, setCard] = useState<BalanceItem | null>(null);
  const columns: Column<BalanceItem>[] = [
    { key: 'mat', header: 'Vật tư', sortKey: 'materialCode', cell: r => <div><p className="font-medium">{r.materialCode}</p><p className="text-xs text-ink-muted">{r.materialName}</p></div> },
    { key: 'lot', header: 'Lô', cell: r => r.lotNo ? <span>{r.lotNo}{r.lotExpiryDate ? <span className="block text-xs text-ink-muted">HSD {fmtDate(r.lotExpiryDate)}</span> : null}</span> : '—', hideBelow: 'md' },
    { key: 'qty', header: 'Tồn', sortKey: 'quantity', align: 'right', cell: r => <span className="whitespace-nowrap tabular-nums">{fmtNumber(r.quantity)} {r.uomCode}{r.belowMin && <Badge tone="danger" className="ml-2">Dưới tối thiểu</Badge>}</span> },
    // Q3 (V105): failed-QC quantity is held – not issuable; only quarantine / return to supplier / write-off
    { key: 'hold', header: 'SL khóa QC', align: 'right', cell: r => qcHold(r) > 0 ? <Badge tone="danger" className="tabular-nums">{fmtNumber(qcHold(r))}</Badge> : <span className="text-ink-muted">—</span> },
    { key: 'avail', header: 'Khả dụng', align: 'right', cell: r => <span className={`whitespace-nowrap tabular-nums ${qcHold(r) > 0 ? 'font-medium' : ''}`}>{fmtNumber(availableQty(r))}</span> },
    { key: 'avg', header: 'Giá bình quân', align: 'right', cell: r => fmtNumber(r.avgUnitCost), hideBelow: 'lg' },
    { key: 'val', header: 'Giá trị', sortKey: 'totalValue', align: 'right', cell: r => <span className="whitespace-nowrap tabular-nums">{fmtMoney(r.totalValue)}</span> },
  ];
  return (
    <Card>
      <CardHeader title="Tồn kho hiện thời" subtitle={w.warehouseType === 'QUARANTINE'
        ? 'Kho cách ly: hàng chỉ được trả nhà cung cấp, lập phiếu hủy hoặc chuyển sang kho cách ly khác. Chọn một dòng để xem thẻ kho.'
        : 'Khả dụng = tồn − SL khóa QC (hàng không đạt kiểm tra chỉ chuyển kho cách ly / trả nhà cung cấp / hủy). Chọn một dòng để xem thẻ kho.'} />
      <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
        <SearchBox value={(p.search as string) ?? ''} onChange={v => setP({ ...p, search: v || undefined, page: 1 })} placeholder="Tìm vật tư, lô…" label="Tìm tồn kho" />
        <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={!!p.belowMin} onChange={e => setP({ ...p, belowMin: e.target.checked || undefined, page: 1 })} className="h-4 w-4 rounded border-line" />Chỉ mặt hàng dưới tồn tối thiểu</label>
      </div>
      <DataTable caption="Tồn kho" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => `${r.materialId}-${r.lotId ?? 0}`}
        onRowClick={setCard} sort={p.sort as string} desc={p.desc as boolean} onSort={k => setP({ ...p, sort: k, desc: p.sort === k ? !p.desc : false })}
        onPage={pg => setP({ ...p, page: pg })} onPageSize={s => setP({ ...p, pageSize: s, page: 1 })} empty={<EmptyState title="Kho chưa có tồn" />}
        mobileCard={r => <div><div className="flex justify-between gap-2"><p className="truncate font-medium">{r.materialCode} · {r.materialName}</p><span className="whitespace-nowrap tabular-nums">{fmtNumber(r.quantity)} {r.uomCode}</span></div>
          <p className="text-xs text-ink-muted">{r.lotNo ? `Lô ${r.lotNo} · ` : ''}{fmtMoney(r.totalValue)}{r.belowMin ? ' · dưới tối thiểu' : ''}</p>
          {qcHold(r) > 0 && <p className="text-xs text-danger">Khóa QC {fmtNumber(qcHold(r))} · khả dụng {fmtNumber(availableQty(r))} {r.uomCode}</p>}</div>} />
      <StockCardDialog warehouseId={w.id} item={card} onClose={() => setCard(null)} />
    </Card>
  );
}

function MovementTab({ w }: { w: WarehouseDetail }) {
  const first = today().slice(0, 8) + '01';
  const [range, setRange] = useState({ from: first, to: today() });
  const q = useQuery({ queryKey: ['movement', w.id, range], queryFn: () => inventoryApi.movementSummary({ warehouseId: w.id, from: range.from || undefined, to: range.to || undefined }) });
  const total = (k: 'openingValue' | 'inValue' | 'outValue' | 'closingValue') => (q.data ?? []).reduce((s, r) => s + r[k], 0);
  return (
    <Card>
      <CardHeader title="Báo cáo Nhập – Xuất – Tồn" subtitle="Tổng hợp từ sổ kho bất biến." />
      <div className="grid gap-3 border-b border-line p-4 sm:grid-cols-2 lg:w-1/2">
        <Field label="Từ ngày"><Input type="date" value={range.from} onChange={e => setRange({ ...range, from: e.target.value })} /></Field>
        <Field label="Đến ngày"><Input type="date" value={range.to} onChange={e => setRange({ ...range, to: e.target.value })} /></Field>
      </div>
      {q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data ? <Skeleton className="m-4 h-24" /> : q.data.length === 0 ? <EmptyState title="Không có phát sinh trong kỳ" /> : (
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <caption className="sr-only">Nhập xuất tồn</caption>
            <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
              <th scope="col" className="px-3 py-2 text-left">Vật tư</th><th scope="col" className="px-3 py-2 text-right">Tồn đầu</th><th scope="col" className="px-3 py-2 text-right">Nhập</th>
              <th scope="col" className="px-3 py-2 text-right">Xuất</th><th scope="col" className="px-3 py-2 text-right">Tồn cuối</th><th scope="col" className="px-3 py-2 text-right">Giá trị cuối</th>
            </tr></thead>
            <tbody className="divide-y divide-line">{q.data.map(r => (
              <tr key={r.materialId}>
                <td className="px-3 py-2"><p className="font-medium">{r.materialCode}</p><p className="text-xs text-ink-muted">{r.materialName} ({r.uomCode})</p></td>
                <td className="px-3 py-2 text-right tabular-nums">{fmtNumber(r.openingQty)}</td><td className="px-3 py-2 text-right tabular-nums">{fmtNumber(r.inQty)}</td>
                <td className="px-3 py-2 text-right tabular-nums">{fmtNumber(r.outQty)}</td><td className="px-3 py-2 text-right tabular-nums">{fmtNumber(r.closingQty)}</td>
                <td className="whitespace-nowrap px-3 py-2 text-right tabular-nums">{fmtMoney(r.closingValue)}</td>
              </tr>))}</tbody>
            <tfoot className="font-medium"><tr><td className="px-3 py-2">Cộng giá trị</td><td className="px-3 py-2 text-right tabular-nums">{fmtMoney(total('openingValue'))}</td><td className="px-3 py-2 text-right tabular-nums">{fmtMoney(total('inValue'))}</td><td className="px-3 py-2 text-right tabular-nums">{fmtMoney(total('outValue'))}</td><td /><td className="px-3 py-2 text-right tabular-nums">{fmtMoney(total('closingValue'))}</td></tr></tfoot>
          </table>
        </div>)}
    </Card>
  );
}

function MinLevelTab({ w }: { w: WarehouseDetail }) {
  const qc = useQueryClient();
  const canManage = useCan(P.inv.warehouseManage);
  const [f, setF] = useState({ materialId: null as number | null, label: null as string | null, min: '', reorder: '' });
  const [busy, setBusy] = useState(false);
  const save = async () => {
    if (!f.materialId || parseNumber(f.min) == null) { toast.error('Chọn vật tư và nhập tồn tối thiểu.'); return; }
    setBusy(true);
    try { await warehouseApi.setMin(w.id, { materialId: f.materialId, minQuantity: parseNumber(f.min)!, reorderQuantity: parseNumber(f.reorder) ?? 0 }); toast.success('Đã lưu định mức.'); setF({ materialId: null, label: null, min: '', reorder: '' }); qc.invalidateQueries({ queryKey: ['warehouse', w.id] }); }
    catch (e) { toast.error(errMsg(e)); } finally { setBusy(false); }
  };
  return (
    <Card>
      <CardHeader title="Định mức tồn tối thiểu" subtitle="Mặt hàng dưới mức tối thiểu được đánh dấu trong bảng tồn kho." />
      {canManage && w.status === 'ACTIVE' && (
        <div className="grid gap-3 border-b border-line p-4 sm:grid-cols-12 sm:items-end">
          <Field label="Vật tư" className="sm:col-span-6"><MaterialPicker value={f.materialId} valueLabel={f.label} onChange={(id, l) => setF({ ...f, materialId: id, label: l })} /></Field>
          <Field label="Tồn tối thiểu" className="sm:col-span-2"><Input inputMode="decimal" value={f.min} onChange={e => setF({ ...f, min: e.target.value })} /></Field>
          <Field label="Lượng đặt lại" className="sm:col-span-2"><Input inputMode="decimal" value={f.reorder} onChange={e => setF({ ...f, reorder: e.target.value })} /></Field>
          <div className="sm:col-span-2"><Button loading={busy} onClick={save} className="w-full">Lưu</Button></div>
        </div>)}
      {w.minLevels.length === 0 ? <EmptyState title="Chưa đặt định mức" /> : (
        <ul className="divide-y divide-line">{w.minLevels.map(m => (
          <li key={m.id} className="flex flex-wrap items-center gap-3 px-4 py-3">
            <div className="min-w-0 flex-1"><p className="text-sm font-medium">{m.materialCode} · {m.materialName}</p><p className="text-xs text-ink-muted">Tối thiểu {fmtNumber(m.minQuantity)} · đặt lại {fmtNumber(m.reorderQuantity)} {m.uomCode}</p></div>
            <span className={`text-sm tabular-nums ${m.onHand < m.minQuantity ? 'font-semibold text-danger' : ''}`}>Tồn {fmtNumber(m.onHand)}</span>
            {canManage && <IconButton label={`Xóa định mức ${m.materialCode}`} onClick={async () => { try { await warehouseApi.removeMin(w.id, m.materialId); qc.invalidateQueries({ queryKey: ['warehouse', w.id] }); } catch (e) { toast.error(errMsg(e)); } }}><Trash2 className="h-4 w-4" /></IconButton>}
          </li>))}</ul>)}
    </Card>
  );
}

export function StockDocTable({ params: base, showWarehouse = true }: { params: ListParams; showWarehouse?: boolean }) {
  const nav = useNavigate();
  const [p, setP] = useState<ListParams>({ page: 1, pageSize: 20, ...base });
  const q = useQuery({ queryKey: ['stock-docs', p], queryFn: () => stockDocApi.list(p), placeholderData: keepPreviousData });
  const columns: Column<StockDocListItem>[] = [
    { key: 'no', header: 'Số', sortKey: 'docNo', cell: r => <span className="font-medium text-primary">{r.docNo}</span> },
    { key: 'date', header: 'Ngày', sortKey: 'docDate', cell: r => fmtDate(r.docDate) },
    { key: 'type', header: 'Loại', sortKey: 'docType', cell: r => stockDocType[r.docType] ?? r.docType },
    ...(showWarehouse ? [{ key: 'wh', header: 'Kho', sortKey: 'warehouseName', cell: (r: StockDocListItem) => <span>{r.warehouseName}{r.counterWarehouseName ? ` → ${r.counterWarehouseName}` : ''}</span>, hideBelow: 'md' as const }] : []),
    { key: 'ref', header: 'Dự án / Đơn hàng', cell: r => [r.projectCode, r.poNo].filter(Boolean).join(' · ') || '—', hideBelow: 'lg' },
    { key: 'amt', header: 'Giá trị', align: 'right', cell: r => <span className="whitespace-nowrap tabular-nums">{fmtMoney(r.totalAmount)}
      {r.docType === 'ADJUSTMENT' && r.netAmount != null && <span className="block text-xs text-ink-muted">ròng {r.netAmount > 0 ? '+' : ''}{fmtMoney(r.netAmount)}</span>}</span> },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => <LabelBadge map={stockDocStatus} status={r.status} dot /> },
  ];
  return (
    <>
      <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
        <SearchBox value={(p.search as string) ?? ''} onChange={v => setP({ ...p, search: v || undefined, page: 1 })} placeholder="Tìm số chứng từ, đơn hàng, dự án…" label="Tìm chứng từ kho" />
        <Select aria-label="Lọc loại chứng từ" value={(p.docType as string) ?? ''} onChange={e => setP({ ...p, docType: e.target.value || undefined, page: 1 })} className="md:w-56">
          <option value="">Mọi loại</option>{Object.entries(stockDocType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
        </Select>
        <Select aria-label="Lọc trạng thái" value={(p.status as string) ?? ''} onChange={e => setP({ ...p, status: e.target.value || undefined, page: 1 })} className="md:w-44">
          <option value="">Mọi trạng thái</option>{Object.entries(stockDocStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
        </Select>
      </div>
      <DataTable caption="Chứng từ kho" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
        onRowClick={r => nav(`/stock-documents/${r.id}`)} sort={p.sort as string} desc={p.desc as boolean} onSort={k => setP({ ...p, sort: k, desc: p.sort === k ? !p.desc : false })}
        onPage={pg => setP({ ...p, page: pg })} onPageSize={s => setP({ ...p, pageSize: s, page: 1 })} empty={<EmptyState title="Chưa có chứng từ kho" />}
        mobileCard={r => <div><div className="flex justify-between gap-2"><p className="truncate font-medium">{r.docNo} · {stockDocType[r.docType]}</p><LabelBadge map={stockDocStatus} status={r.status} /></div>
          <p className="text-xs text-ink-muted">{fmtDate(r.docDate)} · {r.warehouseName}{r.projectCode ? ` · ${r.projectCode}` : ''} · {fmtMoney(r.totalAmount)}</p></div>} />
    </>
  );
}

function StartCountDialog({ open, onClose, warehouseId }: { open: boolean; onClose: () => void; warehouseId?: number }) {
  const nav = useNavigate();
  const whs = useQuery({ queryKey: ['warehouses', 'pick'], queryFn: () => warehouseApi.list({ pageSize: 200, status: 'ACTIVE' }), enabled: open && !warehouseId });
  const [f, setF] = useState({ warehouseId: '', date: '', note: '' });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => { if (open) { setF({ warehouseId: warehouseId ? String(warehouseId) : '', date: today(), note: '' }); setErr(undefined); } }, [open, warehouseId]);
  const start = async () => {
    if (!f.warehouseId) { setErr('Chọn kho.'); return; }
    setBusy(true); setErr(undefined);
    try { const c = await stockCountApi.start({ warehouseId: Number(f.warehouseId), countDate: f.date || null, note: f.note.trim() || null }); toast.success(`Đã mở phiên kiểm kê ${c.countNo}.`); onClose(); nav(`/stock-counts/${c.id}`); }
    catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title="Mở phiên kiểm kê" size="sm" description="Hệ thống chụp số tồn hiện tại. Trong khi kiểm kê, kho tạm dừng ghi sổ nhập – xuất."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={start}>Bắt đầu</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="space-y-4">
        {!warehouseId && <Field label="Kho" required><Select value={f.warehouseId} onChange={e => setF({ ...f, warehouseId: e.target.value })}><option value="">— Chọn —</option>{whs.data?.items.map(w => <option key={w.id} value={w.id}>{w.warehouseCode} – {w.warehouseName}</option>)}</Select></Field>}
        <Field label="Ngày kiểm kê"><Input type="date" value={f.date} max={today()} onChange={e => setF({ ...f, date: e.target.value })} /></Field>
        <Field label="Ghi chú"><Textarea value={f.note} onChange={e => setF({ ...f, note: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

export function WarehouseDetailPage() {
  const id = Number(useParams().id);
  const nav = useNavigate();
  const qc = useQueryClient();
  const [sp, setSp] = useSearchParams();
  const tab = sp.get('tab') ?? 'balances';
  const q = useQuery({ queryKey: ['warehouse', id], queryFn: () => warehouseApi.get(id), enabled: Number.isFinite(id) });
  const [edit, setEdit] = useState(false);
  const [doc, setDoc] = useState(false);
  const [count, setCount] = useState(false);
  const [closing, setClosing] = useState(false);
  const canManage = useCan(P.inv.warehouseManage);
  const canPost = useCan(P.inv.stockPost);
  const canCount = useCan(P.inv.countManage);
  useCrumb(`/warehouses/${id}`, q.data?.warehouseCode);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const w = q.data;
  const active = w.status === 'ACTIVE';
  return (
    <>
      <PageHeader title={w.warehouseName}
        meta={<><Badge>{w.warehouseCode}</Badge><LabelBadge map={warehouseStatus} status={w.status} /><Badge tone="info">{warehouseType[w.warehouseType]}</Badge>{w.isCounting && <Badge tone="warning">Đang kiểm kê</Badge>}</>}
        actions={<>
          {canManage && active && <Button variant="secondary" icon={<Lock className="h-4 w-4" />} onClick={() => setClosing(true)}>Đóng kho</Button>}
          {canManage && active && <Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setEdit(true)}>Sửa</Button>}
          {canCount && active && !w.isCounting && <Button variant="secondary" icon={<ClipboardCheck className="h-4 w-4" />} onClick={() => setCount(true)}>Kiểm kê</Button>}
          {canPost && active && <Button icon={<Plus className="h-4 w-4" />} onClick={() => setDoc(true)}>Lập chứng từ</Button>}
        </>} />
      <Card className="mb-4"><CardBody>
        <dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <Info label="Dự án">{w.projectId ? <Link className="text-primary hover:underline" to={`/projects/${w.projectId}`}>{w.projectCode} – {w.projectName}</Link> : 'Kho dùng chung công ty'}</Info>
          <Info label="Địa chỉ">{w.address}</Info>
          <Info label="Mặt hàng đang tồn">{fmtNumber(w.materials)}</Info>
          <Info label="Giá trị tồn"><span className="tabular-nums">{fmtMoney(w.stockValue)}</span></Info>
        </dl>
        {w.isCounting && <Alert tone="warning" className="mt-4">Kho đang kiểm kê – mọi chứng từ nhập/xuất tạm thời không ghi sổ được cho đến khi hoàn tất phiên kiểm kê.</Alert>}
      </CardBody></Card>
      <div className="mb-4">
        <Tabs idPrefix="wh" value={tab} onChange={k => setSp(s => { s.set('tab', k); return s; }, { replace: true })}
          items={[{ key: 'balances', label: 'Tồn kho' }, { key: 'movement', label: 'Nhập – Xuất – Tồn' }, { key: 'docs', label: 'Chứng từ' }, { key: 'counts', label: 'Kiểm kê' }, { key: 'serials', label: 'Serial' }, { key: 'min', label: 'Định mức', count: w.minLevels.length }]} />
      </div>
      <div role="tabpanel" id={`wh-panel-${tab}`} aria-labelledby={`wh-${tab}`}>
        {tab === 'balances' && <BalancesTab w={w} />}
        {tab === 'movement' && <MovementTab w={w} />}
        {tab === 'docs' && <Card><StockDocTable params={{ warehouseId: w.id }} showWarehouse={false} /></Card>}
        {tab === 'counts' && <Card><StockCountTable params={{ warehouseId: w.id }} /></Card>}
        {tab === 'serials' && <SerialsTab warehouseId={w.id} />}
        {tab === 'min' && <MinLevelTab w={w} />}
      </div>
      <WarehouseFormDialog open={edit} onClose={() => setEdit(false)} wh={w} onSaved={() => undefined} />
      <StockDocFormDialog open={doc} onClose={() => setDoc(false)} defaults={{ warehouseId: w.id }} onSaved={d => nav(`/stock-documents/${d.id}`)} />
      <StartCountDialog open={count} onClose={() => setCount(false)} warehouseId={w.id} />
      <ConfirmDialog open={closing} onClose={() => setClosing(false)} title="Đóng kho" tone="danger" confirmLabel="Đóng kho"
        message="Chỉ đóng được kho đã hết tồn và không còn chứng từ nháp. Lịch sử nhập – xuất được giữ nguyên."
        onConfirm={async () => { await warehouseApi.close(w.id); toast.success('Đã đóng kho.'); qc.invalidateQueries({ queryKey: ['warehouse', id] }); qc.invalidateQueries({ queryKey: ['warehouses'] }); }} />
    </>
  );
}

// ---- stock documents ------------------------------------------------------------------------------------------------------


/** Lots of one material available in a warehouse (for outbound lines). */
function LotSelect({ warehouseId, materialId, value, onChange, label }: { warehouseId: number | null; materialId: number | null; value: string; onChange: (v: string) => void; label: string }) {
  const q = useQuery({ queryKey: ['balances', 'lots', warehouseId, materialId], enabled: !!warehouseId && !!materialId, queryFn: () => inventoryApi.balances({ warehouseId: warehouseId!, materialId: materialId!, pageSize: 100 }) });
  const rows = q.data?.items ?? [];
  return (
    <Select aria-label={label} value={value} onChange={e => onChange(e.target.value)}>
      {rows.length === 0 && <option value="">{q.isLoading ? 'Đang tải…' : 'Không có tồn'}</option>}
      {rows.map(r => <option key={r.lotId ?? 0} value={r.lotId ?? ''}>{r.lotNo ? `Lô ${r.lotNo}` : 'Không lô'} · tồn {fmtNumber(r.quantity)} {r.uomCode}</option>)}
    </Select>
  );
}

export interface StockDocDefaults {
  warehouseId?: number; docType?: string; projectId?: number; poId?: number; poNo?: string; lines?: Line[];
  /** Q3: transfer of failed-QC goods – the receiving warehouse must be a quarantine warehouse; the document type is fixed. */
  quarantineOnly?: boolean; lockType?: boolean; reason?: string;
}

export function StockDocFormDialog({ open, onClose, doc, defaults, onSaved }: { open: boolean; onClose: () => void; doc?: StockDocDetail; defaults?: StockDocDefaults; onSaved: (d: StockDocDetail) => void }) {
  const qc = useQueryClient();
  const whs = useQuery({ queryKey: ['warehouses', 'pick'], queryFn: () => warehouseApi.list({ pageSize: 200, status: 'ACTIVE' }), enabled: open });
  const [f, setF] = useState({ docType: 'ISSUE', warehouseId: '', counterId: '', projectId: null as number | null, projectLabel: null as string | null, poId: null as number | null, docDate: '', reason: '' });
  const [lines, setLines] = useState<Line[]>([]);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (!open) return;
    setErrs({});
    if (doc) {
      setF({ docType: doc.docType, warehouseId: String(doc.warehouseId), counterId: doc.counterWarehouseId ? String(doc.counterWarehouseId) : '', projectId: doc.projectId, projectLabel: doc.projectCode ? `${doc.projectCode} – ${doc.projectName}` : null, poId: doc.poId, docDate: doc.docDate, reason: doc.reason ?? '' });
      setLines(doc.lines.map(l => ({ key: blank().key, materialId: l.materialId, label: `${l.materialCode} – ${l.materialName}`, uom: l.entryUomCode ?? l.uomCode, quantity: String(l.entryQuantity ?? l.quantity), unitCost: l.unitCost ? String(l.unitCost) : '', lotId: l.lotId ? String(l.lotId) : '', lotNo: '', expiry: '', poLineId: l.poLineId, boqItemId: l.boqItemId, costCodeId: l.costCodeId, note: l.note ?? '', trackSerial: !!l.serialNos?.length, serials: (l.serialNos ?? []).join('\n'), prLineId: l.prLineId ?? null })));
    } else {
      setF({ docType: defaults?.docType ?? 'ISSUE', warehouseId: defaults?.warehouseId ? String(defaults.warehouseId) : '', counterId: '', projectId: defaults?.projectId ?? null, projectLabel: null, poId: defaults?.poId ?? null, docDate: today(), reason: defaults?.reason ?? '' });
      setLines(defaults?.lines ?? [blank()]);
    }
    // defaults is read once per opening (callers pass a fresh object each render)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, doc]);
  const wh = whs.data?.items.find(w => w.id === Number(f.warehouseId));
  const inbound = INBOUND.includes(f.docType);
  const byPo = f.poId != null;
  const manualReceipt = f.docType === 'RECEIPT' && !byPo;
  const needsProject = (f.docType === 'ISSUE' || f.docType === 'RETURN_FROM_SITE') && !wh?.projectId;
  const upd = (key: number, p: Partial<Line>) => setLines(ls => ls.map(x => (x.key === key ? { ...x, ...p } : x)));
  const save = async () => {
    const fe: Record<string, string> = {};
    if (!f.warehouseId) fe.warehouseId = 'Chọn kho.';
    if (f.docType === 'TRANSFER_OUT' && !f.counterId) fe.counterWarehouseId = 'Chọn kho nhận.';
    if (needsProject && !f.projectId) fe.projectId = 'Chọn dự án.';
    lines.forEach((l, n) => {
      if (!l.materialId) fe[`lines[${n}].materialId`] = 'Chọn vật tư';
      if (!(parseNumber(l.quantity)! > 0)) fe[`lines[${n}].quantity`] = 'Số lượng > 0';
      if (manualReceipt && parseNumber(l.unitCost) == null) fe[`lines[${n}].unitCost`] = 'Nhập đơn giá';
      const sn = splitSerials(l.serials);
      if (l.trackSerial && sn.length > 0 && sn.length !== parseNumber(l.quantity)) fe[`lines[${n}].serialNos`] = `Có ${sn.length} số serial cho số lượng ${l.quantity}`;
      if (l.trackSerial && f.docType === 'RECEIPT' && sn.length === 0) fe[`lines[${n}].serialNos`] = 'Nhập số serial (mỗi đơn vị một số)';
    });
    setErrs(fe); if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      const body: StockDocInput = {
        docType: f.docType, warehouseId: Number(f.warehouseId), counterWarehouseId: f.counterId ? Number(f.counterId) : null, projectId: needsProject ? f.projectId : null,
        poId: f.poId, wbsItemId: null, docDate: f.docDate || null, reason: f.reason.trim() || null, rowVersion: doc?.rowVersion ?? null,
        purchaseRequestId: doc?.purchaseRequestId ?? null, // W2-04: an issue against a stock-issue request keeps its request (WBS inherited by the server)
        lines: lines.map<StockLineInput>(l => ({
          materialId: l.materialId!, quantity: parseNumber(l.quantity)!, unitCost: manualReceipt || f.docType === 'RETURN_FROM_SITE' ? parseNumber(l.unitCost) : null,
          lotId: l.lotId ? Number(l.lotId) : null, lotNo: inbound && !l.lotId ? l.lotNo.trim() || null : null, lotExpiryDate: inbound && l.expiry ? l.expiry : null,
          poLineId: l.poLineId, boqItemId: l.boqItemId, costCodeId: l.costCodeId, note: l.note.trim() || null, prLineId: l.prLineId ?? null,
          serialNos: splitSerials(l.serials).length ? splitSerials(l.serials) : null,
        })),
      };
      const saved = doc ? await stockDocApi.update(doc.id, body) : await stockDocApi.create(body);
      qc.invalidateQueries({ queryKey: ['stock-docs'] }); qc.invalidateQueries({ queryKey: ['stock-doc', saved.id] });
      toast.success(doc ? 'Đã cập nhật chứng từ.' : `Đã lập ${saved.docNo} (nháp).`); onSaved(saved); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  const types = doc || byPo || defaults?.lockType ? [f.docType] : stockDocCreatable.filter(t => t !== 'RETURN_TO_SUPPLIER');
  const quarantineOnly = !doc && !!defaults?.quarantineOnly;
  const counters = whs.data?.items.filter(w => w.id !== Number(f.warehouseId) && (!quarantineOnly || w.warehouseType === 'QUARANTINE')) ?? [];
  return (
    <Modal open={open} onClose={onClose} size="xl" title={doc ? `Sửa ${doc.docNo}` : `Lập chứng từ kho${defaults?.poNo ? ` theo ${defaults.poNo}` : ''}`}
      description="Chứng từ được lưu nháp; tồn kho và chi phí dự án chỉ thay đổi khi ghi sổ."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu nháp</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Loại chứng từ" required><Select value={f.docType} disabled={types.length === 1} onChange={e => setF({ ...f, docType: e.target.value })}>{types.map(t => <option key={t} value={t}>{stockDocType[t]}</option>)}</Select></Field>
        <Field label="Ngày chứng từ" error={errs.docDate}><Input type="date" value={f.docDate} max={today()} onChange={e => setF({ ...f, docDate: e.target.value })} /></Field>
        <Field label={f.docType === 'TRANSFER_OUT' ? 'Kho xuất' : 'Kho'} required error={errs.warehouseId}>
          <Select value={f.warehouseId} disabled={!!doc} onChange={e => setF({ ...f, warehouseId: e.target.value })}><option value="">— Chọn —</option>{whs.data?.items.map(w => <option key={w.id} value={w.id}>{w.warehouseCode} – {w.warehouseName}</option>)}</Select>
        </Field>
        {f.docType === 'TRANSFER_OUT' && <Field label="Kho nhận" required error={errs.counterWarehouseId}>
          <Select value={f.counterId} onChange={e => setF({ ...f, counterId: e.target.value })}><option value="">— Chọn —</option>{counters.map(w => <option key={w.id} value={w.id}>{w.warehouseCode} – {w.warehouseName}</option>)}</Select>
        </Field>}
        {needsProject && <Field label={f.docType === 'ISSUE' ? 'Xuất cho dự án' : 'Dự án trả lại'} required error={errs.projectId}>
          <ProjectPicker openOnly={f.docType === 'ISSUE'} value={f.projectId} valueLabel={f.projectLabel} onChange={(id, l) => setF({ ...f, projectId: id, projectLabel: l })} />
        </Field>}
        <Field label="Lý do / diễn giải" error={errs.reason} className="sm:col-span-2"><Input value={f.reason} onChange={e => setF({ ...f, reason: e.target.value })} maxLength={1000} /></Field>
      </div>
      {wh?.isCounting && <Alert tone="warning" className="mt-3">Kho đang kiểm kê – chứng từ chỉ ghi sổ được sau khi hoàn tất kiểm kê.</Alert>}
      {quarantineOnly && whs.data && counters.length === 0 && <Alert tone="warning" className="mt-3">Chưa có kho cách ly đang hoạt động – tạo kho loại “Kho cách ly” ở danh sách kho trước.</Alert>}
      {!doc && f.docType === 'RETURN_TO_SUPPLIER' && <p className="mt-3 text-xs text-ink-muted">Hàng đã chuyển sang kho cách ly: chọn kho cách ly ở ô “Kho” để trả nhà cung cấp từ kho đó.</p>}
      <div className="mb-2 mt-5 flex items-center justify-between"><h3 className="text-sm font-semibold">Dòng vật tư ({lines.length})</h3>
        {!byPo && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setLines(ls => [...ls, blank()])}>Thêm dòng</Button>}</div>
      {errs.lines && <Alert tone="danger" className="mb-2">{errs.lines}</Alert>}
      <ol className="space-y-2">{lines.map((l, n) => (
        <li key={l.key} className="grid gap-2 rounded-lg border border-line p-2 sm:grid-cols-12">
          <Field label={`Vật tư dòng ${n + 1}`} className="sm:col-span-4" error={errs[`lines[${n}].materialId`]}>
            {byPo ? <Input value={l.label ?? ''} disabled /> : <MaterialPicker value={l.materialId} valueLabel={l.label} onChange={(id, lab, item) => upd(l.key, { materialId: id, label: lab, uom: (item?.extra as { baseUomCode?: string } | undefined)?.baseUomCode ?? '', lotId: '', trackSerial: !!(item?.extra as { trackSerial?: boolean } | undefined)?.trackSerial })} />}
          </Field>
          <Field label={`Số lượng${l.uom ? ` (${l.uom})` : ''}`} className="sm:col-span-2" error={errs[`lines[${n}].quantity`]}><Input inputMode="decimal" value={l.quantity} onChange={e => upd(l.key, { quantity: e.target.value })} /></Field>
          {(manualReceipt || f.docType === 'RETURN_FROM_SITE') && <Field label="Đơn giá" hint={f.docType === 'RETURN_FROM_SITE' ? 'Trống: giá bình quân' : undefined} className="sm:col-span-2" error={errs[`lines[${n}].unitCost`]}><Input inputMode="decimal" value={l.unitCost} onChange={e => upd(l.key, { unitCost: e.target.value })} /></Field>}
          {inbound && f.docType !== 'RETURN_FROM_SITE' ? (<>
            <Field label="Số lô" className="sm:col-span-2"><Input value={l.lotNo} onChange={e => upd(l.key, { lotNo: e.target.value })} maxLength={100} /></Field>
            <Field label="Hạn dùng" className="sm:col-span-2"><Input type="date" value={l.expiry} onChange={e => upd(l.key, { expiry: e.target.value })} /></Field>
          </>) : (
            <Field label="Lô" className="sm:col-span-3"><LotSelect label={`Lô dòng ${n + 1}`} warehouseId={f.warehouseId ? Number(f.warehouseId) : null} materialId={l.materialId} value={l.lotId} onChange={v => upd(l.key, { lotId: v })} /></Field>
          )}
          {(l.trackSerial || !!l.serials || !!errs[`lines[${n}].serialNos`]) && <Field label={`Số serial dòng ${n + 1}`} hint="Mỗi dòng một số; số lượng serial phải bằng số lượng." className="sm:col-span-12" error={errs[`lines[${n}].serialNos`]}>
            <Textarea rows={Math.min(6, Math.max(2, splitSerials(l.serials).length + 1))} value={l.serials ?? ''} onChange={e => upd(l.key, { serials: e.target.value })} />
          </Field>}
          <div className="flex items-end sm:col-span-1">{<IconButton label={`Xóa dòng ${n + 1}`} disabled={lines.length === 1} onClick={() => setLines(ls => ls.filter(x => x.key !== l.key))}><Trash2 className="h-4 w-4" /></IconButton>}</div>
        </li>))}</ol>
    </Modal>
  );
}

/** "Nhập kho theo đơn": the server builds a draft receipt with every PO line's remaining quantity; the keeper then adjusts and posts it. */
/** Draft receipt from an order: for one scheduled delivery (its planned quantities) or for everything still open. */
export function ReceiveFromPoDialog({ poId, poNo, warehouseId, deliveryId, open, onClose }: { poId: number; poNo: string; warehouseId?: number | null; deliveryId?: number | null; open: boolean; onClose: () => void }) {
  const nav = useNavigate();
  const whs = useQuery({ queryKey: ['warehouses', 'pick'], queryFn: () => warehouseApi.list({ pageSize: 200, status: 'ACTIVE' }), enabled: open });
  const dels = useQuery({ queryKey: ['po-deliveries', poId], queryFn: () => deliveryApi.listByPo(poId), enabled: open });
  const openDels = (dels.data ?? []).filter(d => ['SCHEDULED', 'DELAYED', 'IN_TRANSIT'].includes(d.status) && !d.draftReceiptId);
  const [f, setF] = useState({ warehouseId: '', date: '', deliveryId: '' });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => { if (open) { setF({ warehouseId: warehouseId ? String(warehouseId) : '', date: today(), deliveryId: deliveryId ? String(deliveryId) : '' }); setErr(undefined); } }, [open, warehouseId, deliveryId]);
  const go = async () => {
    if (!f.warehouseId) { setErr('Chọn kho nhận.'); return; }
    setBusy(true); setErr(undefined);
    try {
      const d = await stockDocApi.fromPo(poId, { warehouseId: Number(f.warehouseId), docDate: f.date || null, deliveryId: f.deliveryId ? Number(f.deliveryId) : null });
      toast.success(`Đã lập phiếu nhập ${d.docNo} (nháp).`); onClose(); nav(`/stock-documents/${d.id}`);
    }
    catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="sm" title={`Nhập kho theo ${poNo}`} description="Phiếu nhập nháp được lập với số lượng của đợt giao (hoặc toàn bộ phần còn lại của đơn); kiểm tra, sửa số thực nhận rồi ghi sổ. Ghi sổ phiếu theo đợt sẽ đóng đợt giao với ngày thực nhận."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={go}>Lập phiếu nhập</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="space-y-4">
        {(openDels.length > 0 || f.deliveryId) && (
          <Field label="Đợt giao hàng"><Select value={f.deliveryId} onChange={e => setF({ ...f, deliveryId: e.target.value })}>
            <option value="">Toàn bộ phần còn lại của đơn</option>
            {openDels.map(d => <option key={d.id} value={d.id}>{d.deliveryNo} – giao {fmtDate(d.expectedDate)} ({d.lines.length} dòng)</option>)}
          </Select></Field>)}
        <Field label="Kho nhận" required><Select value={f.warehouseId} onChange={e => setF({ ...f, warehouseId: e.target.value })}><option value="">— Chọn —</option>{whs.data?.items.map(w => <option key={w.id} value={w.id}>{w.warehouseCode} – {w.warehouseName}</option>)}</Select></Field>
        <Field label="Ngày nhập"><Input type="date" value={f.date} max={today()} onChange={e => setF({ ...f, date: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

export function StockDocListPage() {
  const nav = useNavigate();
  const [open, setOpen] = useState(false);
  return (
    <>
      <PageHeader title="Chứng từ kho" subtitle="Nhập theo đơn mua hàng, xuất cho công trình, chuyển kho, trả hàng, hao hụt. Chứng từ đã ghi sổ không sửa, không xóa – điều chỉnh bằng chứng từ ngược chiều."
        actions={<><ProcessMapButton module="inventory" />{<Can perm={P.inv.stockPost}><Button icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Lập chứng từ</Button></Can>}</>} />
      <Card><StockDocTable params={{}} /></Card>
      <StockDocFormDialog open={open} onClose={() => setOpen(false)} onSaved={d => nav(`/stock-documents/${d.id}`)} />
    </>
  );
}

export function StockDocDetailPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['stock-doc', id], queryFn: () => stockDocApi.get(id), enabled: Number.isFinite(id) });
  const [edit, setEdit] = useState(false);
  const [posting, setPosting] = useState(false);
  const [cancel, setCancel] = useState(false);
  const [qcAct, setQcAct] = useState<null | 'quarantine' | 'return'>(null);
  const nav = useNavigate();
  const canPost = useCan(P.inv.stockPost);
  useCrumb(`/stock-documents/${id}`, q.data?.docNo);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const d = q.data;
  const draft = d.status === 'DRAFT';
  const refresh = () => { qc.invalidateQueries({ queryKey: ['stock-doc', id] }); qc.invalidateQueries({ queryKey: ['stock-docs'] }); qc.invalidateQueries({ queryKey: ['balances'] }); qc.invalidateQueries({ queryKey: ['stock-recon'] }); qc.invalidateQueries({ queryKey: ['cost-summary'] }); };
  const charges = ['ISSUE', 'RETURN_FROM_SITE', 'DAMAGE', 'ADJUSTMENT'].includes(d.docType) && d.projectId;
  const failed = failedLines(d);
  const returnable = supplierReturnLines(d);
  return (
    <>
      <PageHeader title={`${stockDocType[d.docType] ?? d.docType} ${d.docNo}`} meta={<><LabelBadge map={stockDocStatus} status={d.status} /><span className="text-sm text-ink-muted">{fmtDate(d.docDate)}</span></>}
        actions={<><DocumentTraceButton type="STOCK_DOCUMENT" id={id} />{canPost && failed.length > 0 ? <>
          <Button variant="secondary" icon={<Warehouse className="h-4 w-4" />} onClick={() => setQcAct('quarantine')}>Chuyển kho cách ly</Button>
          {returnable.length > 0 && <Button variant="secondary" icon={<Ban className="h-4 w-4" />} onClick={() => setQcAct('return')}>Trả nhà cung cấp</Button>}
        </> : canPost && draft && <>
          <Button variant="secondary" icon={<Ban className="h-4 w-4" />} onClick={() => setCancel(true)}>Hủy nháp</Button>
          {d.docType !== 'TRANSFER_IN' && d.docType !== 'ADJUSTMENT' && <Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setEdit(true)}>Sửa</Button>}
          <Button icon={<BookOpenCheck className="h-4 w-4" />} onClick={() => setPosting(true)}>Ghi sổ</Button>
        </>}</>} />
      <Card className="mb-4"><CardBody>
        <dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <Info label="Kho"><Link className="text-primary hover:underline" to={`/warehouses/${d.warehouseId}`}>{d.warehouseCode} – {d.warehouseName}</Link></Info>
          {d.counterWarehouseId && <Info label={d.docType === 'TRANSFER_OUT' ? 'Kho nhận' : 'Kho xuất'}><Link className="text-primary hover:underline" to={`/warehouses/${d.counterWarehouseId}`}>{d.counterWarehouseName}</Link></Info>}
          {d.transferPairId && <Info label="Chứng từ đối ứng"><Link className="text-primary hover:underline" to={`/stock-documents/${d.transferPairId}`}>{d.transferPairNo}</Link></Info>}
          <Info label="Dự án">{d.projectId ? <Link className="text-primary hover:underline" to={`/projects/${d.projectId}`}>{d.projectCode} – {d.projectName}</Link> : null}</Info>
          {d.poId && <Info label="Đơn mua hàng"><Link className="text-primary hover:underline" to={`/purchase-orders/${d.poId}`}>{d.poNo}</Link></Info>}
          {d.purchaseRequestId && <Info label="Đề nghị cấp vật tư"><Link className="text-primary hover:underline" to={`/purchase-requests/${d.purchaseRequestId}`}>{d.prNo}</Link></Info>}
          {d.wbsCode && <Info label="Hạng mục WBS">{d.wbsCode}</Info>}
          {d.partnerName && <Info label="Nhà cung cấp">{d.partnerName}</Info>}
          {d.stockCountId && <Info label="Phiên kiểm kê"><Link className="text-primary hover:underline" to={`/stock-counts/${d.stockCountId}`}>{d.countNo}</Link></Info>}
          <Info label="Người lập">{d.createdByName} · {fmtDateTime(d.createdAt)}</Info>
          {d.postedAt && <Info label="Ghi sổ">{d.postedByName} · {fmtDateTime(d.postedAt)}</Info>}
          <Info label={d.docType === 'ADJUSTMENT' ? 'Tổng giá trị (tăng + giảm)' : 'Tổng giá trị'}><span className="tabular-nums">{fmtMoney(d.totalAmount)}</span></Info>
          {d.docType === 'ADJUSTMENT' && d.netAmount != null && <>
            <Info label="Giá trị tăng"><span className="tabular-nums text-success">{fmtMoney(d.increaseAmount ?? 0)}</span></Info>
            <Info label="Giá trị giảm"><span className="tabular-nums text-danger">{fmtMoney(d.decreaseAmount ?? 0)}</span></Info>
            <Info label="Chênh lệch ròng"><span className={`tabular-nums ${d.netAmount < 0 ? 'text-danger' : ''}`}>{d.netAmount > 0 ? '+' : ''}{fmtMoney(d.netAmount)}</span></Info>
          </>}
        </dl>
        {d.reason && <p className="mt-4 border-t border-line pt-3 text-sm"><span className="text-ink-muted">Diễn giải: </span>{d.reason}</p>}
        {charges && <p className="mt-3 text-xs text-ink-muted">Khi ghi sổ, giá trị vật tư (theo giá bình quân kho) được ghi vào chi phí phát sinh của dự án.</p>}
      </CardBody></Card>
      <Card>
        <CardHeader title={`Dòng vật tư (${d.lines.length})`} subtitle={draft ? 'Đơn giá xuất được xác định tại thời điểm ghi sổ.' : undefined} />
        <ul className="divide-y divide-line">{d.lines.map(l => (
          <li key={l.id} className="flex flex-wrap items-center gap-3 px-4 py-3">
            <span className="w-6 text-sm text-ink-muted">{l.lineNo}</span>
            <div className="min-w-0 flex-1"><p className="text-sm font-medium">{l.materialCode} · {l.materialName}</p>
              <p className="text-xs text-ink-muted">{[l.serialNos?.length && `Serial: ${l.serialNos.join(', ')}`, l.lotNo && `Lô ${l.lotNo}`, l.lotExpiryDate && `HSD ${fmtDate(l.lotExpiryDate)}`, l.boqItemNo && `BOQ ${l.boqItemNo}`, l.costCode, l.note].filter(Boolean).join(' · ')}</p></div>
            <span className="whitespace-nowrap text-right text-sm tabular-nums">{fmtNumber(l.quantity)} {l.uomCode} × {fmtNumber(l.unitCost)}
              {l.entryUomCode && l.entryQuantity != null && <span className="block text-xs text-ink-muted">Theo đơn: {fmtNumber(l.entryQuantity)} {l.entryUomCode} (1 {l.entryUomCode} = {fmtNumber(l.conversionFactor ?? 0)} {l.uomCode})</span>}</span>
            <span className="w-36 whitespace-nowrap text-right text-sm font-medium tabular-nums">{fmtMoney(Math.abs(l.amount))}</span>
            {l.qcStatus !== 'NA' && <LabelBadge map={qcStatus} status={l.qcStatus} />}
            {qcLineNote(l) && <p className={`basis-full pl-9 text-xs ${l.qcStatus === 'FAILED' ? 'text-danger' : 'text-ink-muted'}`}>{qcLineNote(l)}</p>}
          </li>))}</ul>
      </Card>
      <StockDocFormDialog open={edit} onClose={() => setEdit(false)} doc={d} defaults={d.poId ? { poId: d.poId } : undefined} onSaved={() => refresh()} />
      {failed.length > 0 && <Alert tone="danger" className="mt-4">
        {failed.length} dòng không đạt kiểm tra chất lượng: hàng còn ở kho bị khóa (không xuất cho dự án, không chuyển sang kho thường). Xử lý bằng “Chuyển kho cách ly”
        {returnable.length > 0 ? ' hoặc “Trả nhà cung cấp”' : ' (phiếu nhập không theo đơn mua nên không trả nhà cung cấp từ đây)'}; số lượng được kiểm lại khi ghi sổ.
      </Alert>}
      <StockDocFormDialog open={qcAct === 'quarantine'} onClose={() => setQcAct(null)} onSaved={x => nav(`/stock-documents/${x.id}`)}
        defaults={{ docType: 'TRANSFER_OUT', warehouseId: d.warehouseId, quarantineOnly: true, lockType: true, reason: `Cách ly hàng không đạt QC của ${d.docNo}`, lines: quarantineLines(d) }} />
      <StockDocFormDialog open={qcAct === 'return'} onClose={() => setQcAct(null)} onSaved={x => nav(`/stock-documents/${x.id}`)}
        defaults={{ docType: 'RETURN_TO_SUPPLIER', warehouseId: d.warehouseId, poId: d.poId ?? undefined, poNo: d.poNo ?? undefined, reason: `Trả hàng không đạt QC của ${d.docNo}`, lines: returnable }} />
      <ConfirmDialog open={posting} onClose={() => setPosting(false)} title={`Ghi sổ ${d.docNo}`} confirmLabel="Ghi sổ"
        message={`Tồn kho được cập nhật và mỗi dòng tạo một bút toán sổ kho bất biến${charges ? '; giá trị vật tư được ghi vào chi phí dự án' : ''}${d.docType === 'TRANSFER_OUT' ? '; phiếu nhận chuyển kho được tạo và ghi sổ tự động' : ''}. Sau khi ghi sổ không sửa, không xóa được.`}
        onConfirm={async () => { await stockDocApi.post(d.id); toast.success('Đã ghi sổ.'); refresh(); }} />
      <ConfirmDialog open={cancel} onClose={() => setCancel(false)} title={`Hủy ${d.docNo}`} tone="danger" confirmLabel="Hủy chứng từ" requireReason
        message="Chứng từ nháp sẽ chuyển sang Đã hủy (không ảnh hưởng tồn kho)."
        onConfirm={async reason => { await stockDocApi.cancel(d.id, reason!); toast.success('Đã hủy chứng từ.'); refresh(); }} />
    </>
  );
}

// ---- stock counts -----------------------------------------------------------------------------------------------------------

function StockCountTable({ params: base }: { params: ListParams }) {
  const nav = useNavigate();
  const [p, setP] = useState<ListParams>({ page: 1, pageSize: 20, ...base });
  const q = useQuery({ queryKey: ['stock-counts', p], queryFn: () => stockCountApi.list(p), placeholderData: keepPreviousData });
  const columns: Column<StockCountListItem>[] = [
    { key: 'no', header: 'Số', cell: r => <span className="font-medium text-primary">{r.countNo}</span> },
    { key: 'date', header: 'Ngày', cell: r => fmtDate(r.countDate) },
    { key: 'wh', header: 'Kho', cell: r => r.warehouseName, hideBelow: 'md' },
    { key: 'lines', header: 'Dòng / lệch', align: 'right', cell: r => `${r.lines} / ${r.diffLines}` },
    { key: 'adj', header: 'Điều chỉnh', cell: r => r.adjustmentNo ?? '—', hideBelow: 'lg' },
    { key: 'st', header: 'Trạng thái', cell: r => <LabelBadge map={stockCountStatus} status={r.status} dot /> },
  ];
  return (
    <DataTable caption="Phiên kiểm kê" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
      onRowClick={r => nav(`/stock-counts/${r.id}`)} onPage={pg => setP({ ...p, page: pg })} onPageSize={s => setP({ ...p, pageSize: s, page: 1 })} empty={<EmptyState title="Chưa có phiên kiểm kê" />}
      mobileCard={r => <div><div className="flex justify-between gap-2"><p className="font-medium">{r.countNo}</p><LabelBadge map={stockCountStatus} status={r.status} /></div><p className="text-xs text-ink-muted">{fmtDate(r.countDate)} · {r.warehouseName} · lệch {r.diffLines}/{r.lines}</p></div>} />
  );
}

export function StockCountListPage() {
  const [open, setOpen] = useState(false);
  return (
    <>
      <PageHeader title="Kiểm kê kho" subtitle="Chênh lệch giữa số đếm thực tế và sổ kho được ghi sổ bằng phiếu điều chỉnh theo giá bình quân."
        actions={<><ProcessMapButton module="inventory" />{<Can perm={P.inv.countManage}><Button icon={<ClipboardCheck className="h-4 w-4" />} onClick={() => setOpen(true)}>Mở phiên kiểm kê</Button></Can>}</>} />
      <Card><StockCountTable params={{}} /></Card>
      <StartCountDialog open={open} onClose={() => setOpen(false)} />
    </>
  );
}

export function StockCountDetailPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['stock-count', id], queryFn: () => stockCountApi.get(id), enabled: Number.isFinite(id) });
  const canManage = useCan(P.inv.countManage);
  const [counted, setCounted] = useState<Record<number, string>>({});
  const [busy, setBusy] = useState(false);
  const [complete, setComplete] = useState(false);
  useCrumb(`/stock-counts/${id}`, q.data?.countNo);
  useEffect(() => { if (q.data) setCounted(Object.fromEntries(q.data.lines.map(l => [l.id, l.countedQuantity == null ? '' : String(l.countedQuantity)]))); }, [q.data]);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const c = q.data;
  const open = c.status === 'COUNTING' && canManage;
  const refresh = () => { qc.invalidateQueries({ queryKey: ['stock-count', id] }); qc.invalidateQueries({ queryKey: ['stock-counts'] }); qc.invalidateQueries({ queryKey: ['warehouse', c.warehouseId] }); qc.invalidateQueries({ queryKey: ['balances'] }); qc.invalidateQueries({ queryKey: ['stock-recon'] }); };
  const save = async () => {
    const lines = c.lines.map(l => ({ lineId: l.id, materialId: null, lotId: null, countedQuantity: counted[l.id] === '' ? null : parseNumber(counted[l.id] ?? '') }));
    if (lines.some(l => l.countedQuantity != null && l.countedQuantity < 0)) { toast.error('Số lượng thực tế không được âm.'); return; }
    setBusy(true);
    try { await stockCountApi.save(c.id, lines); toast.success('Đã lưu số đếm.'); refresh(); } catch (e) { toast.error(errMsg(e)); } finally { setBusy(false); }
  };
  const diffValue = c.lines.reduce((s, l) => s + l.diffQuantity * l.avgUnitCost, 0);
  const hasDiff = c.lines.some(l => l.diffQuantity !== 0);
  return (
    <>
      <PageHeader title={`Kiểm kê ${c.countNo}`} meta={<><LabelBadge map={stockCountStatus} status={c.status} /><span className="text-sm text-ink-muted">{fmtDate(c.countDate)}</span></>}
        actions={open && <>
          <Button variant="secondary" icon={<Save className="h-4 w-4" />} loading={busy} onClick={save}>Lưu số đếm</Button>
          <Button icon={<CheckCircle2 className="h-4 w-4" />} onClick={() => setComplete(true)}>{hasDiff ? 'Hoàn tất & trình duyệt' : 'Hoàn tất kiểm kê'}</Button>
        </>} />
      <Card className="mb-4"><CardBody>
        <dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <Info label="Kho"><Link className="text-primary hover:underline" to={`/warehouses/${c.warehouseId}`}>{c.warehouseCode} – {c.warehouseName}</Link></Info>
          <Info label="Số dòng">{c.lines.length}</Info>
          <Info label="Giá trị chênh lệch (ước tính)"><span className={`tabular-nums ${diffValue < 0 ? 'text-danger' : ''}`}>{fmtMoney(diffValue)}</span></Info>
          {c.adjustmentId && <Info label="Phiếu điều chỉnh"><Link className="text-primary hover:underline" to={`/stock-documents/${c.adjustmentId}`}>{c.adjustmentNo}</Link></Info>}
        </dl>
        {c.note && <p className="mt-3 text-sm">{c.note}</p>}
        {c.status === 'COUNTING' && <Alert tone="warning" className="mt-4">Kho đang tạm dừng ghi sổ. Dòng để trống được coi là khớp sổ.{hasDiff ? ' Có chênh lệch: khi hoàn tất, kết quả được trình duyệt (STOCK_COUNT) trước khi ghi sổ điều chỉnh.' : ''}</Alert>}
        {c.status === 'PENDING_APPROVAL' && <Alert tone="info" className="mt-4">Kết quả có chênh lệch đang chờ duyệt. Kho vẫn tạm dừng ghi sổ; phiếu điều chỉnh chỉ được lập và ghi sổ khi được duyệt. Nếu bị từ chối hoặc trả lại, phiên quay về Đang kiểm kê để đếm lại. Người lập không tự duyệt được kết quả của mình.</Alert>}
      </CardBody></Card>
      <Card>
        <CardHeader title="Số liệu kiểm kê" />
        {c.lines.length === 0 ? <EmptyState title="Kho không có tồn tại thời điểm mở kiểm kê" /> : (
          <ul className="divide-y divide-line">{c.lines.map(l => (
            <li key={l.id} className="grid gap-2 px-4 py-3 sm:grid-cols-12 sm:items-center">
              <div className="sm:col-span-5"><p className="text-sm font-medium">{l.materialCode} · {l.materialName}</p><p className="text-xs text-ink-muted">{l.lotNo ? `Lô ${l.lotNo}` : 'Không lô'} · giá BQ {fmtNumber(l.avgUnitCost)}</p></div>
              <p className="text-sm sm:col-span-2"><span className="text-ink-muted sm:hidden">Sổ: </span><span className="tabular-nums">{fmtNumber(l.systemQuantity)} {l.uomCode}</span></p>
              <div className="sm:col-span-3">{open
                ? <Input aria-label={`Thực tế ${l.materialCode}${l.lotNo ? ` lô ${l.lotNo}` : ''}`} inputMode="decimal" placeholder="Thực tế" value={counted[l.id] ?? ''} onChange={e => setCounted({ ...counted, [l.id]: e.target.value })} />
                : <span className="text-sm tabular-nums">{l.countedQuantity == null ? 'Khớp sổ' : `${fmtNumber(l.countedQuantity)} ${l.uomCode}`}</span>}</div>
              <p className={`text-right text-sm tabular-nums sm:col-span-2 ${l.diffQuantity < 0 ? 'text-danger' : l.diffQuantity > 0 ? 'text-success' : 'text-ink-muted'}`}>{l.diffQuantity > 0 ? '+' : ''}{fmtNumber(l.diffQuantity)}</p>
            </li>))}</ul>)}
      </Card>
      {c.workflowInstanceId != null && <div className="mt-4"><ApprovalCard type="STOCK_COUNT" id={c.id} title="Phê duyệt kết quả kiểm kê" /></div>}
      <ConfirmDialog open={complete} onClose={() => setComplete(false)} title={hasDiff ? 'Hoàn tất & trình duyệt kiểm kê' : 'Hoàn tất kiểm kê'} confirmLabel={hasDiff ? 'Trình duyệt' : 'Hoàn tất'}
        message={hasDiff
          ? 'Kết quả có chênh lệch được gửi theo quy trình STOCK_COUNT. Chỉ khi được duyệt, phiếu điều chỉnh mới được lập và ghi sổ theo giá bình quân (hao hụt ở kho công trình ghi vào chi phí dự án) và kho được mở lại. Hãy lưu số đếm trước khi trình.'
          : 'Số đếm khớp sổ: phiên kiểm kê kết thúc, không lập phiếu điều chỉnh và kho được mở lại để nhập – xuất. Hãy lưu số đếm trước khi hoàn tất.'}
        onConfirm={async () => { const r = await stockCountApi.complete(c.id); toast.success(r.status === 'PENDING_APPROVAL' ? 'Đã trình duyệt kết quả kiểm kê.' : 'Đã hoàn tất kiểm kê.'); refresh(); }} />
    </>
  );
}


