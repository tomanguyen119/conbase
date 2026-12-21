import { useLayoutEffect, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Ban, CalendarRange, Edit3, FileSearch, Lock, PackageMinus, Plus, Send, ShoppingCart, Trash2 } from 'lucide-react';
import { Alert, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, IconButton, Input, Modal, PageLoader, Select, Tabs, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { MaterialPicker, ProjectPicker } from '../../components/EntityPicker';
import { PartnerPicker } from '../../components/PartnerPicker';
import { Can } from '../../components/Can';
import { useCan } from '../../hooks/usePermission';
import { useListState } from '../../hooks/useListState';
import { ApprovalCard, Info, today, useApprovedBoqItems } from '../../modules/purchasing/shared';
import { StockCheckCard, StockHint } from '../../modules/purchasing/StockCheck';
import { qtyByMaterial } from '../../modules/purchasing/stockCoverage';
import { NormWarnings, StockIssueLines } from '../../modules/purchasing/StockIssue';
import { canIssueFrom, isStockIssue, requestTypes, STOCK_ISSUE, supplyWarehouses } from '../../modules/purchasing/stockIssue';
import { boqApi } from '../../services/commercialApi';
import { poApi, prApi } from '../../services/procurementApi';
import { constructionApi, stockDocApi, warehouseApi } from '../../services/operationsApi';
import { HttpError } from '../../services/http';
import { useAuth } from '../../stores/authStore';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { PrDetail, PrListItem } from '../../types/procurement';
import { P } from '../../types/permissions';
import { fmtDate, fmtMoney, fmtNumber, parseNumber } from '../../utils/format';
import { poStatus, prStatus, rfqStatus } from '../../utils/labels';
import { RecordTasksPanel } from '../../modules/work/RecordTasksPanel';
import { ProcessMapButton, DocumentTraceButton } from '../../modules/processCenter/ProcessButtons';

const orderable = (s: string) => s === 'APPROVED' || s === 'PARTIALLY_ORDERED';
/** Stock check matters while the request can still turn into orders. */
const stockOpen = (s: string) => ['DRAFT', 'REJECTED', 'PENDING_APPROVAL', 'APPROVED', 'PARTIALLY_ORDERED'].includes(s);

function PrStockSection({ pr }: { pr: PrDetail }) {
  const q = useQuery({ queryKey: ['pr-stock-check', 'pr', pr.id], queryFn: () => prApi.stockCheck(pr.id), staleTime: 30_000 });
  if (q.isLoading) return null;
  if (q.error || !q.data) return <Alert tone="warning" className="mt-4">Không tải được tồn kho &amp; hàng đang về.</Alert>;
  return <StockCheckCard check={q.data} quantities={qtyByMaterial(pr.lines.map(l => ({ materialId: l.materialId, quantity: l.quantity })))} />;
}

// ------------------------------------------------------------------ form
interface Line { key: number; materialId: number | null; materialLabel: string | null; description: string; quantity: string; price: string; boqItemId: string; costCodeId: string; requiredDate: string }
let seq = 0;
const blank = (): Line => ({ key: ++seq, materialId: null, materialLabel: null, description: '', quantity: '', price: '', boqItemId: '', costCodeId: '', requiredDate: '' });

export function PrFormDialog({ open, onClose, pr, projectId, onSaved }: { open: boolean; onClose: () => void; pr?: PrDetail; projectId?: number; onSaved: (p: PrDetail) => void }) {
  const qc = useQueryClient();
  const [f, setF] = useState({ projectId: null as number | null, projectLabel: null as string | null, requiredDate: '', purpose: '', requestType: 'PURCHASE', warehouseId: '', wbsItemId: '' });
  const [lines, setLines] = useState<Line[]>([blank()]);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const boq = useApprovedBoqItems(open ? f.projectId : null);
  const costCodes = useQuery({ queryKey: ['cost-codes'], queryFn: boqApi.costCodes, staleTime: 300_000, enabled: open });
  // W2-04: a stock-issue request names the warehouse that supplies it and (optionally) the WBS item receiving the material
  const stockIssue = f.requestType === STOCK_ISSUE;
  const whs = useQuery({ queryKey: ['warehouses', 'pick'], queryFn: () => warehouseApi.list({ pageSize: 200, status: 'ACTIVE' }), enabled: open && stockIssue });
  const wbsItems = useQuery({ queryKey: ['work', 'wbs-options', f.projectId], queryFn: () => constructionApi.progress(f.projectId!), enabled: open && !!f.projectId, staleTime: 60_000 });
  useLayoutEffect(() => {
    if (!open) return;
    setErrs({});
    if (pr) {
      setF({ projectId: pr.projectId, projectLabel: `${pr.projectCode} – ${pr.projectName}`, requiredDate: pr.requiredDate ?? '', purpose: pr.purpose ?? '',
        requestType: pr.requestType ?? 'PURCHASE', warehouseId: pr.supplyWarehouseId ? String(pr.supplyWarehouseId) : '', wbsItemId: pr.wbsItemId ? String(pr.wbsItemId) : '' });
      setLines(pr.lines.map(l => ({
        key: ++seq, materialId: l.materialId, materialLabel: `${l.materialCode} – ${l.materialName}`, description: l.description ?? '', quantity: String(l.quantity),
        price: String(l.estimatedUnitPrice), boqItemId: l.boqItemId ? String(l.boqItemId) : '', costCodeId: l.costCodeId ? String(l.costCodeId) : '', requiredDate: l.requiredDate ?? '',
      })));
    } else { setF({ projectId: projectId ?? null, projectLabel: null, requiredDate: '', purpose: '', requestType: 'PURCHASE', warehouseId: '', wbsItemId: '' }); setLines([blank()]); }
  }, [open, pr, projectId]);
  const setLine = (key: number, patch: Partial<Line>) => setLines(ls => ls.map(l => (l.key === key ? { ...l, ...patch } : l)));
  // what the project already has or is getting for these materials – informative, refreshed as materials are picked
  const materialIds = [...new Set(lines.map(l => l.materialId).filter((m): m is number => !!m))].sort((a, b) => a - b);
  const stock = useQuery({
    queryKey: ['pr-stock-check', f.projectId, materialIds.join(','), pr?.id ?? null],
    queryFn: () => prApi.stockCheckFor(f.projectId!, materialIds, pr?.id),
    enabled: open && !!f.projectId && materialIds.length > 0, placeholderData: keepPreviousData, staleTime: 30_000,
  });
  const stockItem = (materialId: number | null) => (materialId && stock.data?.projectId === f.projectId ? stock.data.items.find(i => i.materialId === materialId) : undefined);
  const totals = qtyByMaterial(lines.map(l => ({ materialId: l.materialId, quantity: parseNumber(l.quantity) })));
  const total = lines.reduce((s, l) => s + (parseNumber(l.quantity) ?? 0) * (parseNumber(l.price) ?? 0), 0);

  const save = async () => {
    const fe: Record<string, string> = {};
    if (!f.projectId) fe.projectId = 'Chọn dự án.';
    if (stockIssue && !f.warehouseId) fe.supplyWarehouseId = 'Chọn kho cấp vật tư.';
    lines.forEach((l, i) => {
      if (!l.materialId) fe[`lines[${i}].materialId`] = 'Chọn vật tư';
      if (!(parseNumber(l.quantity)! > 0)) fe[`lines[${i}].quantity`] = 'Số lượng > 0';
      if (l.price && parseNumber(l.price) == null) fe[`lines[${i}].estimatedUnitPrice`] = 'Đơn giá không hợp lệ';
    });
    setErrs(fe); if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      const body = {
        projectId: f.projectId!, requestDate: null, requiredDate: f.requiredDate || null, purpose: f.purpose.trim() || null, rowVersion: pr?.rowVersion ?? null,
        requestType: f.requestType, supplyWarehouseId: stockIssue && f.warehouseId ? Number(f.warehouseId) : null, wbsItemId: f.wbsItemId ? Number(f.wbsItemId) : null,
        lines: lines.map(l => ({
          materialId: l.materialId!, description: l.description.trim() || null, quantity: parseNumber(l.quantity)!, estimatedUnitPrice: l.price ? parseNumber(l.price) : null,
          boqItemId: l.boqItemId ? Number(l.boqItemId) : null, costCodeId: l.costCodeId ? Number(l.costCodeId) : null, requiredDate: l.requiredDate || null,
        })),
      };
      const saved = pr ? await prApi.update(pr.id, body) : await prApi.create(body);
      qc.invalidateQueries({ queryKey: ['prs'] }); toast.success(pr ? 'Đã cập nhật đề nghị.' : `Đã tạo ${saved.prNo}.`); onSaved(saved); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="xl" title={pr ? `Sửa ${pr.prNo}` : stockIssue ? 'Tạo đề nghị cấp vật tư từ kho' : 'Tạo đề nghị mua hàng'}
      description={stockIssue ? 'Sau khi duyệt, tồn kho của kho cấp được giữ chỗ cho đề nghị; thủ kho xuất theo từng dòng, đề nghị tự đóng khi cấp đủ.'
        : 'Vật tư phải ở trạng thái Đang dùng. Đơn giá dự kiến bỏ trống sẽ lấy giá gần nhất trong lịch sử giá.'}
      footer={<><span className="mr-auto text-sm text-ink-muted">Dự kiến: <b className="tabular-nums text-ink">{fmtMoney(total)}</b></span><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu nháp</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Dự án" required error={errs.projectId} className="sm:col-span-2">
          {pr ? <Input value={f.projectLabel ?? ''} disabled /> : <ProjectPicker openOnly value={f.projectId} valueLabel={f.projectLabel} onChange={(id, l) => setF({ ...f, projectId: id, projectLabel: l })} />}
        </Field>
        <Field label="Loại đề nghị" error={errs.requestType}>
          <Select value={f.requestType} disabled={!!pr} onChange={e => setF({ ...f, requestType: e.target.value })}>
            {Object.entries(requestTypes).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </Select>
        </Field>
        {stockIssue ? (
          <Field label="Kho cấp" required error={errs.supplyWarehouseId} hint="Kho công trình chỉ cấp cho dự án của kho.">
            <Select value={f.warehouseId} onChange={e => setF({ ...f, warehouseId: e.target.value })}>
              <option value="">— Chọn kho —</option>{supplyWarehouses(whs.data?.items ?? [], f.projectId).map(w => <option key={w.id} value={w.id}>{w.warehouseCode} – {w.warehouseName}</option>)}
            </Select>
          </Field>
        ) : <div className="hidden sm:block" />}
        <Field label="Hạng mục WBS nhận vật tư" error={errs.wbsItemId} hint={stockIssue ? 'Phiếu xuất theo đề nghị ghi chi phí vào hạng mục này.' : undefined}>
          <Select value={f.wbsItemId} disabled={!f.projectId} onChange={e => setF({ ...f, wbsItemId: e.target.value })}>
            <option value="">— Không gắn —</option>{(wbsItems.data?.items ?? []).filter(w => w.status === 'ACTIVE' || String(w.id) === f.wbsItemId).map(w => <option key={w.id} value={w.id}>{w.wbsCode} – {w.wbsName}</option>)}
          </Select>
        </Field>
        <Field label="Cần hàng trước ngày" error={errs.requiredDate}><Input type="date" value={f.requiredDate} onChange={e => setF({ ...f, requiredDate: e.target.value })} /></Field>
        <Field label="Mục đích sử dụng" error={errs.purpose}><Input value={f.purpose} onChange={e => setF({ ...f, purpose: e.target.value })} maxLength={1000} /></Field>
      </div>
      <div className="mt-5">
        <div className="mb-2 flex items-center justify-between"><h3 className="text-sm font-semibold">Vật tư đề nghị ({lines.length})</h3>
          <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setLines(ls => [...ls, blank()])}>Thêm dòng</Button></div>
        {errs.lines && <Alert tone="danger" className="mb-2">{errs.lines}</Alert>}
        <ol className="space-y-3">{lines.map((l, i) => (
          <li key={l.key} className="rounded-lg border border-line p-3">
            <div className="grid gap-3 sm:grid-cols-12">
              <Field label={`Dòng ${i + 1} – vật tư`} required className="sm:col-span-6" error={errs[`lines[${i}].materialId`]}>
                <MaterialPicker value={l.materialId} valueLabel={l.materialLabel} onChange={(id, label) => setLine(l.key, { materialId: id, materialLabel: label })} />
              </Field>
              <Field label="Số lượng" required className="sm:col-span-3" error={errs[`lines[${i}].quantity`]}><Input inputMode="decimal" value={l.quantity} onChange={e => setLine(l.key, { quantity: e.target.value })} /></Field>
              <Field label="Đơn giá dự kiến" className="sm:col-span-3" error={errs[`lines[${i}].estimatedUnitPrice`]}><Input inputMode="decimal" value={l.price} onChange={e => setLine(l.key, { price: e.target.value })} placeholder="Giá gần nhất" /></Field>
              <Field label="Hạng mục BOQ" className="sm:col-span-5" error={errs[`lines[${i}].boqItemId`]} hint={f.projectId && boq.data?.length === 0 ? 'Dự án chưa có BOQ đã duyệt' : undefined}>
                <Select value={l.boqItemId} onChange={e => setLine(l.key, { boqItemId: e.target.value })} disabled={!f.projectId}>
                  <option value="">— Không gắn —</option>{boq.data?.map(b => <option key={b.id} value={b.id}>{b.boqNo} · {b.itemNo} {b.description}</option>)}
                </Select>
              </Field>
              <Field label="Mã chi phí" className="sm:col-span-3" error={errs[`lines[${i}].costCodeId`]}>
                <Select value={l.costCodeId} onChange={e => setLine(l.key, { costCodeId: e.target.value })}>
                  <option value="">—</option>{costCodes.data?.filter(c => c.isActive).map(c => <option key={c.id} value={c.id}>{c.costCode} {c.costName}</option>)}
                </Select>
              </Field>
              <Field label="Cần ngày" className="sm:col-span-3" error={errs[`lines[${i}].requiredDate`]}><Input type="date" value={l.requiredDate} onChange={e => setLine(l.key, { requiredDate: e.target.value })} /></Field>
              <div className="flex items-end sm:col-span-1"><IconButton label={`Xóa dòng ${i + 1}`} disabled={lines.length === 1} onClick={() => setLines(ls => ls.filter(x => x.key !== l.key))}><Trash2 className="h-4 w-4" /></IconButton></div>
              <Field label="Ghi chú dòng" className="sm:col-span-12" error={errs[`lines[${i}].description`]}><Input value={l.description} onChange={e => setLine(l.key, { description: e.target.value })} /></Field>
              {l.materialId && <div className="sm:col-span-12"><StockHint item={stockItem(l.materialId)} quantity={totals.get(l.materialId) ?? 0} /></div>}
            </div>
          </li>))}</ol>
      </div>
    </Modal>
  );
}

// ------------------------------------------------------------------ list
export default function PrListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const q = useQuery({ queryKey: ['prs', params], queryFn: () => prApi.list(params), placeholderData: keepPreviousData });
  const [open, setOpen] = useState(false);
  const columns: Column<PrListItem>[] = [
    { key: 'no', header: 'Số', sortKey: 'prNo', cell: r => <span className="font-medium text-primary">{r.prNo}</span> },
    { key: 'type', header: 'Loại', cell: r => requestTypes[r.requestType ?? 'PURCHASE'], hideBelow: 'md' },
    { key: 'prj', header: 'Dự án', sortKey: 'projectName', cell: r => <div className="max-w-xs"><p className="truncate">{r.projectName}</p><p className="text-xs text-ink-muted">{r.projectCode}</p></div> },
    { key: 'by', header: 'Người đề nghị', cell: r => r.requestedByName, hideBelow: 'lg' },
    { key: 'date', header: 'Ngày', sortKey: 'requestDate', cell: r => fmtDate(r.requestDate), hideBelow: 'md' },
    { key: 'req', header: 'Cần trước', sortKey: 'requiredDate', cell: r => fmtDate(r.requiredDate), hideBelow: 'xl' },
    { key: 'amt', header: 'Giá trị dự kiến', sortKey: 'estimatedAmount', align: 'right', cell: r => <span className="whitespace-nowrap tabular-nums">{fmtMoney(r.estimatedAmount)}</span> },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => <LabelBadge map={prStatus} status={r.status} dot /> },
  ];
  return (
    <>
      <PageHeader title="Phiếu yêu cầu vật tư" subtitle="Công trường yêu cầu vật tư: đề nghị mua (phòng vật tư lập báo giá / đơn hàng) hoặc đề nghị cấp từ kho (giữ chỗ tồn khi duyệt, kho xuất theo đề nghị)."
        actions={<><ProcessMapButton module="procurement" />{<Can perm={P.pur.requestCreate}><Button icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Tạo đề nghị</Button></Can>}</>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo số, mục đích, dự án…" label="Tìm đề nghị mua hàng" />
          <Select aria-label="Lọc theo loại đề nghị" value={(params.requestType as string) ?? ''} onChange={e => update({ requestType: e.target.value })} className="md:w-44">
            <option value="">Mọi loại</option>{Object.entries(requestTypes).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </Select>
          <Select aria-label="Lọc theo trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="md:w-52">
            <option value="">Mọi trạng thái</option>{Object.entries(prStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select>
          {q.data && <p className="text-sm text-ink-muted md:ml-auto">{q.data.total.toLocaleString('vi-VN')} đề nghị</p>}
        </div>
        <DataTable caption="Danh sách đề nghị mua hàng" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/purchase-requests/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="font-medium">{r.prNo}</p><LabelBadge map={prStatus} status={r.status} /></div>
              <p className="truncate text-xs text-ink-muted">{r.projectCode} · {r.requestedByName} · {fmtDate(r.requestDate)}</p>
              <p className="mt-1 text-sm tabular-nums">{fmtMoney(r.estimatedAmount)}</p>
            </div>
          )} />
      </Card>
      <PrFormDialog open={open} onClose={() => setOpen(false)} onSaved={p => nav(`/purchase-requests/${p.id}`)} />
    </>
  );
}

// ------------------------------------------------------------------ detail dialogs
function RfqFromPrDialog({ pr, open, onClose }: { pr: PrDetail; open: boolean; onClose: () => void }) {
  const nav = useNavigate();
  const remaining = pr.lines.filter(l => l.quantity - l.reservedQuantity > 0);
  const [f, setF] = useState({ title: '', deadline: '', location: '' });
  const [picked, setPicked] = useState<Set<number>>(new Set());
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (!open) return;
    const d = new Date(Date.now() + 3 * 86_400_000); d.setHours(17, 0, 0, 0);
    setF({ title: `Báo giá theo ${pr.prNo}`, deadline: new Date(d.getTime() - d.getTimezoneOffset() * 60_000).toISOString().slice(0, 16), location: '' });
    setPicked(new Set(remaining.map(l => l.id))); setErr(undefined);
  }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const save = async () => {
    if (!picked.size) { setErr('Chọn ít nhất một dòng.'); return; }
    setBusy(true); setErr(undefined);
    try {
      const r = await prApi.createRfq(pr.id, { title: f.title.trim(), deadlineAt: new Date(f.deadline).toISOString(), currencyCode: 'VND', deliveryLocation: f.location.trim() || null, terms: pr.purpose, lineIds: [...picked] });
      toast.success(`Đã tạo ${r.rfqNo}. Mời nhà cung cấp để gửi.`); nav(`/rfqs/${r.id}`);
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="lg" title="Lập yêu cầu báo giá từ đề nghị" description="Khối lượng mời báo giá = khối lượng còn lại chưa đặt hàng."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Tạo yêu cầu báo giá</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Tiêu đề" required className="sm:col-span-2"><Input value={f.title} onChange={e => setF({ ...f, title: e.target.value })} /></Field>
        <Field label="Hạn nộp báo giá" required><Input type="datetime-local" value={f.deadline} onChange={e => setF({ ...f, deadline: e.target.value })} /></Field>
        <Field label="Địa điểm giao hàng"><Input value={f.location} onChange={e => setF({ ...f, location: e.target.value })} /></Field>
      </div>
      <fieldset className="mt-4"><legend className="mb-2 text-sm font-semibold">Dòng mời báo giá</legend>
        <ul className="space-y-2">{remaining.map(l => (
          <li key={l.id}><label className="flex items-center gap-3 rounded-lg border border-line p-2 text-sm">
            <input type="checkbox" className="h-4 w-4" checked={picked.has(l.id)} onChange={e => setPicked(s => { const n = new Set(s); if (e.target.checked) n.add(l.id); else n.delete(l.id); return n; })} />
            <span className="flex-1">{l.materialCode} – {l.materialName}</span><span className="tabular-nums">{fmtNumber(l.quantity - l.reservedQuantity)} {l.uomCode}</span>
          </label></li>))}</ul>
      </fieldset>
    </Modal>
  );
}

/** Delivery-warehouse choices for a project: its own site warehouses and the company's shared (non-site) warehouses. */
function useDeliveryWarehouses(projectId: number | null, enabled: boolean) {
  const q = useQuery({ queryKey: ['warehouses', 'pick'], queryFn: () => warehouseApi.list({ pageSize: 200, status: 'ACTIVE' }), enabled });
  return (q.data?.items ?? []).filter(w => w.warehouseType !== 'SITE' || w.projectId === projectId);
}

function PoFromPrDialog({ pr, open, onClose }: { pr: PrDetail; open: boolean; onClose: () => void }) {
  const nav = useNavigate();
  const [f, setF] = useState({ supplierId: null as number | null, supplierLabel: null as string | null, orderDate: today(), delivery: '', terms: '', vat: '10', contractId: '', warehouseId: '' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const frameworks = useQuery({ queryKey: ['framework-contracts', f.supplierId, f.orderDate], queryFn: () => poApi.frameworkContracts(f.supplierId, f.orderDate || null), enabled: open && !!f.supplierId });
  const whs = useDeliveryWarehouses(pr.projectId, open);
  const contract = frameworks.data?.find(c => c.id === Number(f.contractId));
  const prMaterials = new Set(pr.lines.filter(l => l.quantity - l.reservedQuantity > 0).map(l => l.materialId));
  const covered = contract ? contract.items.filter(i => prMaterials.has(i.materialId)).length : 0;
  const save = async () => {
    if (!f.supplierId) { setErrs({ supplierPartnerId: 'Chọn nhà cung cấp.' }); return; }
    setBusy(true); setErrs({});
    try {
      const po = await poApi.fromRequest(pr.id, {
        supplierPartnerId: f.supplierId, orderDate: f.orderDate || null, expectedDeliveryDate: f.delivery || null, currencyCode: contract?.currencyCode ?? 'VND',
        paymentTerms: f.terms.trim() || null, vatRate: parseNumber(f.vat) ?? 0, contractId: contract?.id ?? null, deliveryWarehouseId: f.warehouseId ? Number(f.warehouseId) : null,
      });
      toast.success(`Đã tạo ${po.poNo} (nháp).`); nav(`/purchase-orders/${po.id}`);
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="md" title="Lập đơn mua hàng" description="Dùng khi không cần mời báo giá: mua lẻ số lượng ít, hoặc mua theo hợp đồng nguyên tắc đã ký (lấy đúng giá trong bảng giá). Nhà cung cấp phải có hồ sơ đã duyệt."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Tạo đơn nháp</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="space-y-4">
        <Field label="Nhà cung cấp" required error={errs.supplierPartnerId}><PartnerPicker role="SUPPLIER" value={f.supplierId} valueLabel={f.supplierLabel} onChange={(id, l) => setF({ ...f, supplierId: id, supplierLabel: l, contractId: '' })} /></Field>
        <Field label="Hợp đồng nguyên tắc" error={errs.contractId}
          hint={!f.supplierId ? 'Chọn nhà cung cấp trước' : frameworks.data?.length === 0 ? 'Nhà cung cấp chưa có hợp đồng nguyên tắc còn hiệu lực' : contract ? `Lấy ${covered} vật tư có trong bảng giá; vật tư khác lập đơn riêng.` : 'Bỏ trống: mua lẻ, đơn giá theo giá dự kiến'}>
          <Select value={f.contractId} disabled={!f.supplierId || !frameworks.data?.length} onChange={e => setF({ ...f, contractId: e.target.value })}>
            <option value="">— Không theo hợp đồng —</option>
            {frameworks.data?.map(c => <option key={c.id} value={c.id}>{c.contractNo} – {c.contractName}{c.expiryDate ? ` (đến ${fmtDate(c.expiryDate)})` : ''}</option>)}
          </Select>
        </Field>
        {contract && covered === 0 && <Alert tone="warning">Bảng giá của hợp đồng không có vật tư nào còn lại trong phiếu này.</Alert>}
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="Ngày đặt" error={errs.orderDate}><Input type="date" value={f.orderDate} onChange={e => setF({ ...f, orderDate: e.target.value })} /></Field>
          <Field label="Ngày giao dự kiến" error={errs.expectedDeliveryDate}><Input type="date" value={f.delivery} onChange={e => setF({ ...f, delivery: e.target.value })} /></Field>
          <Field label="Kho nhận hàng" error={errs.deliveryWarehouseId} hint="Thủ kho nhận thông báo khi đơn được duyệt. Bỏ trống: kho công trình duy nhất của dự án.">
            <Select value={f.warehouseId} onChange={e => setF({ ...f, warehouseId: e.target.value })}><option value="">— Mặc định —</option>{whs.map(w => <option key={w.id} value={w.id}>{w.warehouseCode} – {w.warehouseName}</option>)}</Select>
          </Field>
          {!contract && <Field label="Thuế GTGT (%)" error={errs.vatRate}><Input inputMode="decimal" value={f.vat} onChange={e => setF({ ...f, vat: e.target.value })} /></Field>}
          <Field label="Điều khoản thanh toán" error={errs.paymentTerms} className={contract ? '' : 'sm:col-span-2'}><Input value={f.terms} onChange={e => setF({ ...f, terms: e.target.value })} /></Field>
        </div>
      </div>
    </Modal>
  );
}

// ------------------------------------------------------------------ detail
export function PrDetailPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const me = useAuth(s => s.me);
  const [sp, setSp] = useSearchParams();
  const tab = sp.get('tab') ?? 'lines';
  const q = useQuery({ queryKey: ['pr', id], queryFn: () => prApi.get(id) });
  const canCreate = useCan(P.pur.requestCreate);
  const canRfq = useCan(P.rfq.manage);
  const canOrder = useCan(P.pur.orderManage);
  const canTasks = useCan(P.work.view); // phase 6 (V089): tasks following this request
  const [dlg, setDlg] = useState<null | 'edit' | 'submit' | 'cancel' | 'close' | 'rfq' | 'po'>(null);
  const [issuing, setIssuing] = useState(false);
  const canPostStock = useCan(P.inv.stockPost);
  const nav = useNavigate();
  useCrumb(`/purchase-requests/${id}`, q.data?.prNo);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const pr = q.data;
  const set = (d: PrDetail) => { qc.setQueryData(['pr', id], d); qc.invalidateQueries({ queryKey: ['prs'] }); qc.invalidateQueries({ queryKey: ['wf-doc'] }); };
  const editable = (pr.status === 'DRAFT' || pr.status === 'REJECTED') && canCreate && (pr.requestedBy === me?.userId || me?.isTenantAdmin);
  const stockIssue = isStockIssue(pr);
  const hasRemaining = !stockIssue && pr.lines.some(l => l.quantity - l.reservedQuantity > 0);
  const kind = stockIssue ? 'Đề nghị cấp vật tư' : 'Đề nghị mua hàng';
  // W2-04: the storekeeper issues against the approved request (draft with everything still to issue; quantities / lots are corrected on the draft)
  const issue = async () => {
    setIssuing(true);
    try { const d = await stockDocApi.fromRequest(pr.id, { docDate: null }); toast.success(`Đã lập ${d.docNo} (nháp).`); nav(`/stock-documents/${d.id}`); }
    catch (e) { toast.error(e); } finally { setIssuing(false); }
  };
  return (
    <>
      <PageHeader title={`${kind} ${pr.prNo}`} meta={<><LabelBadge map={prStatus} status={pr.status} dot /><span className="text-sm text-ink-muted">{pr.requestedByName} · {fmtDate(pr.requestDate)}</span></>}
        subtitle={<>Dự án <Link to={`/projects/${pr.projectId}`} className="font-medium text-primary hover:underline">{pr.projectCode} – {pr.projectName}</Link></>}
        actions={<><DocumentTraceButton type="PURCHASE_REQUEST" id={id} />{<>
          {editable && <><Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setDlg('edit')}>Sửa</Button>
            <Button icon={<Send className="h-4 w-4" />} onClick={() => setDlg('submit')}>Trình duyệt</Button></>}
          {orderable(pr.status) && hasRemaining && canRfq && <Button variant="secondary" icon={<FileSearch className="h-4 w-4" />} onClick={() => setDlg('rfq')}>Mời báo giá</Button>}
          {orderable(pr.status) && hasRemaining && canOrder && <Button variant="secondary" icon={<CalendarRange className="h-4 w-4" />} onClick={() => nav(`/purchase-plans/new?projectId=${pr.projectId}&prId=${pr.id}`)}>Lập kế hoạch mua</Button>}
          {orderable(pr.status) && hasRemaining && canOrder && <Button icon={<ShoppingCart className="h-4 w-4" />} onClick={() => setDlg('po')}>Lập đơn mua</Button>}
          {canIssueFrom(pr) && canPostStock && <Button icon={<PackageMinus className="h-4 w-4" />} loading={issuing} onClick={issue}>Xuất kho theo đề nghị</Button>}
          {orderable(pr.status) && canCreate && <Button variant="ghost" icon={<Lock className="h-4 w-4" />} onClick={() => setDlg('close')}>Đóng</Button>}
          {['DRAFT', 'REJECTED', 'APPROVED'].includes(pr.status) && canCreate && <Button variant="ghost" icon={<Ban className="h-4 w-4" />} onClick={() => setDlg('cancel')}>Hủy</Button>}
        </>}</>} />
      <Card className="mb-4"><CardBody>
        <dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <Info label="Giá trị dự kiến"><span className="tabular-nums">{fmtMoney(pr.estimatedAmount)}</span></Info>
          <Info label="Cần hàng trước">{fmtDate(pr.requiredDate)}</Info>
          <Info label="Mục đích">{pr.purpose}</Info>
          {stockIssue
            ? <Info label="Kho cấp">{pr.supplyWarehouseId ? <Link className="text-primary hover:underline" to={`/warehouses/${pr.supplyWarehouseId}`}>{pr.supplyWarehouseCode} – {pr.supplyWarehouseName}</Link> : null}</Info>
            : <Info label="Chứng từ liên quan">{pr.rfqs.length} báo giá · {pr.purchaseOrders.length} đơn mua</Info>}
          {pr.wbsCode && <Info label="Hạng mục WBS">{pr.wbsCode}</Info>}
        </dl>
      </CardBody></Card>
      <NormWarnings warnings={pr.normWarnings} />
      <Tabs idPrefix="pr" value={tab} onChange={k => setSp(s => { s.set('tab', k); return s; }, { replace: true })}
        items={[{ key: 'lines', label: 'Vật tư', count: pr.lines.length },
          stockIssue ? { key: 'links', label: 'Phiếu xuất kho', count: pr.stockIssues?.length ?? 0 } : { key: 'links', label: 'Báo giá & đơn mua', count: pr.rfqs.length + pr.purchaseOrders.length },
          { key: 'approval', label: 'Phê duyệt' },
          ...(canTasks ? [{ key: 'tasks', label: 'Công việc' }] : [])]} />
      <div role="tabpanel" id={`pr-panel-${tab}`} aria-labelledby={`pr-${tab}`} className="mt-4">
        {tab === 'lines' && stockIssue && <StockIssueLines pr={pr} />}
        {tab === 'lines' && !stockIssue && (
          <Card><div className="overflow-x-auto"><table className="w-full text-left text-sm">
            <caption className="sr-only">Vật tư đề nghị</caption>
            <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-4 py-2">#</th><th className="px-4 py-2">Vật tư</th><th className="px-4 py-2">BOQ / mã CP</th>
              <th className="px-4 py-2 text-right">Đề nghị</th><th className="px-4 py-2 text-right">Đã giữ chỗ</th><th className="px-4 py-2 text-right">Đã đặt (duyệt)</th><th className="px-4 py-2 text-right">Đơn giá DK</th><th className="px-4 py-2 text-right">Thành tiền</th></tr></thead>
            <tbody className="divide-y divide-line">{pr.lines.map(l => (
              <tr key={l.id}><td className="px-4 py-2">{l.lineNo}</td>
                <td className="px-4 py-2"><Link to={`/materials/${l.materialId}`} className="hover:text-primary"><span className="font-mono text-xs">{l.materialCode}</span> {l.materialName}</Link>{l.description && <p className="text-xs text-ink-muted">{l.description}</p>}</td>
                <td className="px-4 py-2 text-xs">{[l.boqItemNo, l.costCode].filter(Boolean).join(' · ') || '—'}</td>
                <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtNumber(l.quantity)} {l.uomCode}</td>
                <td className="px-4 py-2 text-right tabular-nums">{fmtNumber(l.reservedQuantity)}</td>
                <td className="px-4 py-2 text-right tabular-nums">{fmtNumber(l.orderedQuantity)}</td>
                <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtMoney(l.estimatedUnitPrice)}</td>
                <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtMoney(l.estimatedAmount)}</td></tr>))}</tbody>
          </table></div></Card>
        )}
        {tab === 'lines' && stockOpen(pr.status) && <PrStockSection pr={pr} />}
        {tab === 'links' && stockIssue && (
          <Card><CardHeader title="Phiếu xuất kho theo đề nghị" />{!pr.stockIssues?.length ? <EmptyState title="Chưa có" /> : (
            <ul className="divide-y divide-line">{pr.stockIssues.map(r => <li key={r.id} className="flex items-center gap-3 px-4 py-3"><Link to={`/stock-documents/${r.id}`} className="flex-1 font-medium hover:text-primary">{r.no} <span className="font-normal text-ink-muted">{r.title}</span></Link><span className="text-xs text-ink-muted">{r.status === 'POSTED' ? 'Đã ghi sổ' : r.status === 'DRAFT' ? 'Nháp' : 'Đã hủy'}</span></li>)}</ul>)}</Card>
        )}
        {tab === 'links' && !stockIssue && (
          <div className="grid gap-4 lg:grid-cols-2">
            <Card><CardHeader title="Yêu cầu báo giá" />{pr.rfqs.length === 0 ? <EmptyState title="Chưa có" /> : (
              <ul className="divide-y divide-line">{pr.rfqs.map(r => <li key={r.id} className="flex items-center gap-3 px-4 py-3"><Link to={`/rfqs/${r.id}`} className="flex-1 font-medium hover:text-primary">{r.no} <span className="font-normal text-ink-muted">{r.title}</span></Link><LabelBadge map={rfqStatus} status={r.status} /></li>)}</ul>)}</Card>
            <Card><CardHeader title="Đơn mua hàng" />{pr.purchaseOrders.length === 0 ? <EmptyState title="Chưa có" /> : (
              <ul className="divide-y divide-line">{pr.purchaseOrders.map(r => <li key={r.id} className="flex items-center gap-3 px-4 py-3"><Link to={`/purchase-orders/${r.id}`} className="flex-1 font-medium hover:text-primary">{r.no} <span className="font-normal text-ink-muted">{r.title}</span></Link>
                {r.amount != null && <span className="text-sm tabular-nums">{fmtMoney(r.amount)}</span>}<LabelBadge map={poStatus} status={r.status} /></li>)}</ul>)}</Card>
          </div>
        )}
        {tab === 'approval' && <ApprovalCard type="PURCHASE_REQUEST" id={pr.id} title={`Phê duyệt ${kind.toLowerCase()}`} />}
        {tab === 'tasks' && canTasks && <Card><CardBody><RecordTasksPanel entityName="pur.PurchaseRequest" entityId={pr.id} compact /></CardBody></Card>}
      </div>
      <PrFormDialog open={dlg === 'edit'} onClose={() => setDlg(null)} pr={pr} onSaved={set} />
      <RfqFromPrDialog pr={pr} open={dlg === 'rfq'} onClose={() => setDlg(null)} />
      <PoFromPrDialog pr={pr} open={dlg === 'po'} onClose={() => setDlg(null)} />
      <ConfirmDialog open={dlg === 'submit'} onClose={() => setDlg(null)} title="Trình duyệt đề nghị" confirmLabel="Trình duyệt" message="Đề nghị được gửi theo quy trình PURCHASE_REQUEST và không sửa được cho đến khi bị trả lại hoặc từ chối."
        onConfirm={async () => { set(await prApi.submit(id)); toast.success('Đã trình duyệt.'); setSp(s => { s.set('tab', 'approval'); return s; }, { replace: true }); }} />
      <ConfirmDialog open={dlg === 'close'} onClose={() => setDlg(null)} title="Đóng đề nghị" confirmLabel="Đóng"
        message={stockIssue ? 'Phần chưa xuất sẽ không được cấp nữa và tồn đang giữ chỗ được trả lại kho. Phiếu xuất đã ghi sổ vẫn giữ nguyên.' : 'Khối lượng còn lại sẽ không được đặt hàng nữa. Các đơn đã lập vẫn giữ nguyên.'}
        onConfirm={async () => { set(await prApi.close(id)); toast.success('Đã đóng đề nghị.'); }} />
      <ConfirmDialog open={dlg === 'cancel'} onClose={() => setDlg(null)} title="Hủy đề nghị" confirmLabel="Hủy đề nghị" tone="danger" requireReason
        message={stockIssue ? 'Chỉ hủy được đề nghị chưa xuất kho lần nào; tồn đang giữ chỗ được trả lại kho. Đề nghị không bị xóa, chỉ chuyển sang Đã hủy.' : 'Chỉ hủy được đề nghị chưa có đơn mua hàng. Đề nghị không bị xóa, chỉ chuyển sang Đã hủy.'}
        onConfirm={async r => { set(await prApi.cancel(id, r)); toast.success('Đã hủy đề nghị.'); }} />
      {pr.status === 'REJECTED' && <Alert tone="warning" className="mt-4">Đề nghị bị từ chối – xem lý do ở tab Phê duyệt, sửa và trình lại.</Alert>}
    </>
  );
}
