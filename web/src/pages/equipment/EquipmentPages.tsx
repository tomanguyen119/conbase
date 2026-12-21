import { useLayoutEffect, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { ArrowDownLeft, ArrowRightLeft, ArrowUpRight, Ban, Edit3, Plus, Printer, Truck, Undo2, Wrench } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Tabs, Textarea, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { ProjectPicker } from '../../components/EntityPicker';
import { PartnerPicker } from '../../components/PartnerPicker';
import { Can } from '../../components/Can';
import { useCan } from '../../hooks/usePermission';
import { useListState } from '../../hooks/useListState';
import { Info, today } from '../../modules/purchasing/shared';
import { AssetContractSelect, WarehouseSelect } from '../../modules/equipment/AssetPickers';
import { assetLocation, assignBody, assignmentWbsOptions, disposalErrors, disposalMethods, depreciationMethod, disposalPreview, operatingCostBody, operatingCostOrigin, type OperatingCostForm } from '../../modules/equipment/assets';
import { CashVoucherFormDialog, type CashVoucherPrefill } from '../finance/CashVoucherPages';
import { constructionApi, equipmentApi } from '../../services/operationsApi';
import { financeLookupApi } from '../../services/financeApi';
import { HttpError } from '../../services/http';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { EquipmentDetail, EquipmentListItem, MaintenanceDto } from '../../types/operations';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtMoney, fmtNumber, parseNumber } from '../../utils/format';
import { costType, disposalMethod, equipmentCondition, equipmentType, maintenanceStatus, maintenanceType, ownershipType, transferType } from '../../utils/labels';

const MANUAL_CONDITIONS = ['AVAILABLE', 'MAINTENANCE', 'BROKEN'];

/** Shared state for the small action dialogs: show server errors inline and refresh the equipment on success. */
function useAction(id: number, onClose: () => void) {
  const qc = useQueryClient();
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const run = async (fn: () => Promise<unknown>, ok: string) => {
    setBusy(true); setErr(undefined);
    try {
      await fn(); toast.success(ok);
      qc.invalidateQueries({ queryKey: ['equipment'] }); qc.invalidateQueries({ queryKey: ['equipment-item', id] }); qc.invalidateQueries({ queryKey: ['cost-summary'] });
      onClose();
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return { err, setErr, busy, run };
}

function EquipmentFormDialog({ open, onClose, eq, onSaved }: { open: boolean; onClose: () => void; eq?: EquipmentDetail; onSaved: (e: EquipmentDetail) => void }) {
  const qc = useQueryClient();
  const empty = { code: '', name: '', type: 'MACHINE', model: '', serial: '', plate: '', ownership: 'OWNED', ownerId: null as number | null, ownerName: null as string | null, purchaseDate: '', purchaseCost: '', life: '', residual: '', contractId: '', warehouseId: '', method: 'STRAIGHT_LINE', units: '' };
  const [f, setF] = useState(empty);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (!open) return;
    setErrs({});
    setF(eq ? {
      code: eq.equipmentCode, name: eq.equipmentName, type: eq.equipmentType, model: eq.model ?? '', serial: eq.serialNo ?? '', plate: eq.plateNo ?? '', ownership: eq.ownershipType,
      ownerId: eq.ownerPartnerId, ownerName: eq.ownerName, purchaseDate: eq.purchaseDate ?? '', purchaseCost: eq.purchaseCost ? String(eq.purchaseCost) : '',
      life: eq.usefulLifeMonths ? String(eq.usefulLifeMonths) : '', residual: eq.residualValue ? String(eq.residualValue) : '',
      contractId: eq.contractId ? String(eq.contractId) : '', warehouseId: '',
      method: eq.depreciationMethod ?? 'STRAIGHT_LINE', units: eq.totalUnits ? String(eq.totalUnits) : '',
    } : empty);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, eq]);
  const save = async () => {
    const fe: Record<string, string> = {};
    if (!f.name.trim()) fe.equipmentName = 'Nhập tên thiết bị.';
    if (f.ownership !== 'OWNED' && !f.ownerId) fe.ownerPartnerId = 'Thiết bị thuê phải có bên cho thuê.';
    setErrs(fe); if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      const body = {
        equipmentCode: f.code.trim() || null, equipmentName: f.name.trim(), equipmentType: f.type, model: f.model.trim() || null, serialNo: f.serial.trim() || null, plateNo: f.plate.trim() || null,
        ownershipType: f.ownership, ownerPartnerId: f.ownership === 'OWNED' ? null : f.ownerId, purchaseDate: f.purchaseDate || null, purchaseCost: parseNumber(f.purchaseCost),
        usefulLifeMonths: parseNumber(f.life), residualValue: parseNumber(f.residual), rowVersion: eq?.rowVersion ?? null,
        contractId: f.contractId ? Number(f.contractId) : null, warehouseId: !eq && f.warehouseId ? Number(f.warehouseId) : null,
        depreciationMethod: f.ownership === 'OWNED' ? f.method : null, totalUnits: f.ownership === 'OWNED' && f.method === 'UNITS' ? parseNumber(f.units) : null,
      };
      const saved = eq ? await equipmentApi.update(eq.id, body) : await equipmentApi.create(body);
      qc.invalidateQueries({ queryKey: ['equipment'] }); qc.invalidateQueries({ queryKey: ['equipment-item', saved.id] });
      toast.success(eq ? 'Đã cập nhật thiết bị.' : `Đã tạo thiết bị ${saved.equipmentCode}.`); onSaved(saved); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="lg" title={eq ? `Sửa ${eq.equipmentCode}` : 'Thêm thiết bị'}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Mã thiết bị" hint="Bỏ trống để hệ thống cấp (TB-####)" error={errs.equipmentCode}><Input value={f.code} onChange={e => setF({ ...f, code: e.target.value })} maxLength={50} /></Field>
        <Field label="Loại" required><Select value={f.type} onChange={e => setF({ ...f, type: e.target.value })}>{Object.entries(equipmentType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Tên thiết bị" required error={errs.equipmentName} className="sm:col-span-2"><Input value={f.name} onChange={e => setF({ ...f, name: e.target.value })} maxLength={255} /></Field>
        <Field label="Model" error={errs.model}><Input value={f.model} onChange={e => setF({ ...f, model: e.target.value })} maxLength={100} /></Field>
        <Field label="Số serial" error={errs.serialNo}><Input value={f.serial} onChange={e => setF({ ...f, serial: e.target.value })} maxLength={100} /></Field>
        <Field label="Biển số" error={errs.plateNo}><Input value={f.plate} onChange={e => setF({ ...f, plate: e.target.value })} maxLength={50} /></Field>
        <Field label="Hình thức sở hữu" required><Select value={f.ownership} onChange={e => setF({ ...f, ownership: e.target.value, contractId: '' })}>{Object.entries(ownershipType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        {f.ownership !== 'OWNED' && <Field label="Bên cho thuê" required error={errs.ownerPartnerId} className="sm:col-span-2"><PartnerPicker role="SUPPLIER" value={f.ownerId} valueLabel={f.ownerName} onChange={(id, l) => setF({ ...f, ownerId: id, ownerName: l, contractId: '' })} /></Field>}
        <Field label="Ngày mua / nhận" error={errs.purchaseDate}><Input type="date" value={f.purchaseDate} onChange={e => setF({ ...f, purchaseDate: e.target.value })} /></Field>
        <Field label="Nguyên giá" error={errs.purchaseCost}><Input inputMode="decimal" value={f.purchaseCost} onChange={e => setF({ ...f, purchaseCost: e.target.value })} /></Field>
        <Field label="Thời gian sử dụng (tháng)" error={errs.usefulLifeMonths}><Input inputMode="numeric" value={f.life} onChange={e => setF({ ...f, life: e.target.value })} /></Field>
        <Field label="Giá trị thu hồi ước tính" hint="Giá trị còn lại dự kiến khi hết thời gian sử dụng" error={errs.residualValue}><Input inputMode="decimal" value={f.residual} onChange={e => setF({ ...f, residual: e.target.value })} /></Field>
        {f.ownership === 'OWNED' && <>
          <Field label="Phương pháp khấu hao" error={errs.depreciationMethod}
            hint={f.method === 'DECLINING' ? 'Hệ số 1,5 (≤ 4 năm), 2,0 (≤ 6 năm), 2,5 (> 6 năm); những năm cuối chuyển sang chia đều.' : f.method === 'UNITS' ? 'Khấu hao theo số giờ máy đã ghi nhật trình.' : undefined}>
            <Select value={f.method} onChange={e => setF({ ...f, method: e.target.value })}>{Object.entries(depreciationMethod).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>
          </Field>
          {f.method === 'UNITS' && <Field label="Tổng sản lượng theo thiết kế (giờ máy)" required error={errs.totalUnits}>
            <Input inputMode="decimal" value={f.units} onChange={e => setF({ ...f, units: e.target.value })} /></Field>}
        </>}
        <Field label={f.ownership === 'OWNED' ? 'Hợp đồng mua' : 'Hợp đồng thuê'} error={errs.contractId} className="sm:col-span-2"
          hint={f.ownership === 'OWNED' ? 'Hợp đồng nhà cung cấp đã mua thiết bị' : 'Hợp đồng thuê thiết bị với bên cho thuê ở trên'}>
          <AssetContractSelect ownershipType={f.ownership} partnerId={f.ownerId} value={f.contractId} onChange={v => setF({ ...f, contractId: v })} invalid={!!errs.contractId} />
        </Field>
        {!eq && <Field label="Nhập vào kho" error={errs.warehouseId} hint="Kho đang giữ thiết bị; bỏ trống nếu chưa nhập kho" className="sm:col-span-2">
          <WarehouseSelect value={f.warehouseId} onChange={v => setF({ ...f, warehouseId: v })} invalid={!!errs.warehouseId} />
        </Field>}
      </div>
    </Modal>
  );
}

export function EquipmentListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const q = useQuery({ queryKey: ['equipment', params], queryFn: () => equipmentApi.list(params), placeholderData: keepPreviousData });
  const [open, setOpen] = useState(false);
  const columns: Column<EquipmentListItem>[] = [
    { key: 'code', header: 'Mã', sortKey: 'equipmentCode', cell: r => <span className="font-medium text-primary">{r.equipmentCode}</span> },
    { key: 'name', header: 'Thiết bị', sortKey: 'equipmentName', cell: r => <div><p className="font-medium">{r.equipmentName}</p><p className="text-xs text-ink-muted">{[r.model, r.plateNo].filter(Boolean).join(' · ')}</p></div> },
    { key: 'type', header: 'Loại', cell: r => equipmentType[r.equipmentType] ?? r.equipmentType, hideBelow: 'md' },
    { key: 'own', header: 'Sở hữu', cell: r => <span>{ownershipType[r.ownershipType]}{r.ownerName ? <span className="block text-xs text-ink-muted">{r.ownerName}</span> : null}</span>, hideBelow: 'lg' },
    { key: 'loc', header: 'Vị trí', cell: r => <span>{assetLocation(r)}{r.contractNo ? <span className="block text-xs text-ink-muted">HĐ {r.contractNo}</span> : null}</span>, hideBelow: 'md' },
    { key: 'cond', header: 'Tình trạng', sortKey: 'condition', cell: r => <LabelBadge map={equipmentCondition} status={r.condition} dot /> },
  ];
  return (
    <>
      <PageHeader title="Danh sách tài sản" subtitle="Máy móc, thiết bị, phương tiện. Điều động, nhật ký máy, bảo dưỡng và chi phí vận hành ghi thẳng vào chi phí dự án."
        actions={<Can perm={P.eqp.manage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Thêm thiết bị</Button></Can>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm mã, tên, biển số, serial…" label="Tìm thiết bị" />
          <Select aria-label="Lọc tình trạng" value={(params.condition as string) ?? ''} onChange={e => update({ condition: e.target.value })} className="md:w-48">
            <option value="">Mọi tình trạng</option>{Object.entries(equipmentCondition).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select>
          <Select aria-label="Lọc loại" value={(params.equipmentType as string) ?? ''} onChange={e => update({ equipmentType: e.target.value })} className="md:w-48">
            <option value="">Mọi loại</option>{Object.entries(equipmentType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </Select>
          <div className="md:w-56"><WarehouseSelect aria-label="Lọc theo kho" placeholder="Mọi kho" value={(params.warehouseId as string) ?? ''} onChange={v => update({ warehouseId: v })} /></div>
        </div>
        <DataTable caption="Danh sách thiết bị" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/equipment/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          empty={<EmptyState icon={<Truck className="h-6 w-6" />} title="Chưa có thiết bị" description="Thêm máy móc, phương tiện tự có hoặc thuê ngoài để điều động về dự án." />}
          mobileCard={r => <div><div className="flex justify-between gap-2"><p className="truncate font-medium">{r.equipmentCode} · {r.equipmentName}</p><LabelBadge map={equipmentCondition} status={r.condition} /></div>
            <p className="text-xs text-ink-muted">{equipmentType[r.equipmentType]} · {ownershipType[r.ownershipType]} · {assetLocation(r)}</p></div>} />
      </Card>
      <EquipmentFormDialog open={open} onClose={() => setOpen(false)} onSaved={e => nav(`/equipment/${e.id}`)} />
    </>
  );
}

function AssignDialog({ eq, open, onClose }: { eq: EquipmentDetail; open: boolean; onClose: () => void }) {
  const a = useAction(eq.id, onClose);
  const [f, setF] = useState({ projectId: null as number | null, label: null as string | null, from: '', rate: '', wbsItemId: '' });
  useLayoutEffect(() => { if (open) { setF({ projectId: null, label: null, from: today(), rate: '', wbsItemId: '' }); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  // BAD-020: optional WBS of the assignment (a list the user cannot read stays empty – the assignment is then made without WBS)
  const pid = f.projectId ?? 0;
  const wbs = useQuery({ queryKey: ['wbs-progress', pid], queryFn: () => constructionApi.progress(pid), enabled: open && pid > 0, staleTime: 60_000, retry: false });
  return (
    <Modal open={open} onClose={onClose} title={`Điều động ${eq.equipmentCode}`} size="sm"
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={() => f.projectId ? a.run(() => equipmentApi.assign(eq.id, assignBody({ projectId: f.projectId!, from: f.from, rate: parseNumber(f.rate), wbsItemId: f.wbsItemId })), 'Đã điều động thiết bị.') : a.setErr('Chọn dự án.')}>Điều động</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="space-y-4">
        <Field label="Dự án" required><ProjectPicker openOnly value={f.projectId} valueLabel={f.label} onChange={(id, l) => setF({ ...f, projectId: id, label: l, wbsItemId: '' })} /></Field>
        <Field label="Hạng mục WBS" hint="Tùy chọn. Đơn giá ngày, chi phí bảo dưỡng và chi phí nhập tay không chọn WBS của lệnh điều động ghi vào hạng mục này; để trống: chi phí “chưa phân bổ”.">
          <Select aria-label="Hạng mục WBS điều động" value={f.wbsItemId} disabled={!f.projectId} onChange={e => setF({ ...f, wbsItemId: e.target.value })}>
            <option value="">— Không chọn —</option>{assignmentWbsOptions(wbs.data?.items ?? []).map(w => <option key={w.id} value={w.id}>{w.wbsCode} – {w.wbsName}</option>)}</Select></Field>
        <Field label="Từ ngày"><Input type="date" value={f.from} onChange={e => setF({ ...f, from: e.target.value })} /></Field>
        <Field label="Đơn giá ngày" hint="Tự ghi vào chi phí dự án (thuê máy) khi chốt kỳ và khi thu hồi. Để trống nếu chi phí thuê nhập tay ở mục Chi phí vận hành. Ngày bắt đầu ở tương lai chỉ lập kế hoạch – thiết bị vẫn sẵn sàng đến khi bắt đầu."><Input inputMode="decimal" value={f.rate} onChange={e => setF({ ...f, rate: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

function ReturnDialog({ eq, open, onClose }: { eq: EquipmentDetail; open: boolean; onClose: () => void }) {
  const a = useAction(eq.id, onClose);
  const [f, setF] = useState({ to: '', condition: 'AVAILABLE', warehouseId: '' });
  useLayoutEffect(() => { if (open) { setF({ to: today(), condition: 'AVAILABLE', warehouseId: '' }); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  return (
    <Modal open={open} onClose={onClose} title={`Thu hồi ${eq.equipmentCode} từ ${eq.currentProjectCode ?? ''}`} size="sm"
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={() => a.run(() => equipmentApi.return(eq.id, { toDate: f.to || null, condition: f.condition, warehouseId: f.warehouseId ? Number(f.warehouseId) : null }), 'Đã thu hồi thiết bị.')}>Thu hồi</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="space-y-4">
        <Field label="Đến ngày"><Input type="date" value={f.to} onChange={e => setF({ ...f, to: e.target.value })} /></Field>
        <Field label="Tình trạng khi thu hồi"><Select value={f.condition} onChange={e => setF({ ...f, condition: e.target.value })}>{MANUAL_CONDITIONS.map(c => <option key={c} value={c}>{equipmentCondition[c].label}</option>)}</Select></Field>
        <Field label="Nhập về kho" hint="Bỏ trống nếu thiết bị không về kho (ví dụ trả thẳng bên cho thuê)"><WarehouseSelect value={f.warehouseId} onChange={v => setF({ ...f, warehouseId: v })} /></Field>
      </div>
    </Modal>
  );
}

function TransferDialog({ eq, open, onClose }: { eq: EquipmentDetail; open: boolean; onClose: () => void }) {
  const a = useAction(eq.id, onClose);
  const [f, setF] = useState({ warehouseId: '', date: '', note: '' });
  useLayoutEffect(() => { if (open) { setF({ warehouseId: '', date: today(), note: '' }); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const submit = () => {
    if (!f.warehouseId) { a.setErr('Chọn kho nhận.'); return; }
    a.run(() => equipmentApi.transfer(eq.id, { warehouseId: Number(f.warehouseId), transferDate: f.date || null, note: f.note.trim() || null }), 'Đã chuyển kho thiết bị.');
  };
  return (
    <Modal open={open} onClose={onClose} title={eq.currentWarehouseId ? `Chuyển kho ${eq.equipmentCode}` : `Nhập kho ${eq.equipmentCode}`} size="sm"
      description={eq.currentWarehouseName ? `Đang ở kho ${eq.currentWarehouseName}.` : 'Thiết bị chưa ở kho nào.'}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={submit}>{eq.currentWarehouseId ? 'Chuyển kho' : 'Nhập kho'}</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="space-y-4">
        <Field label="Kho nhận" required><WarehouseSelect value={f.warehouseId} exclude={eq.currentWarehouseId} placeholder="— Chọn kho —" onChange={v => setF({ ...f, warehouseId: v })} /></Field>
        <Field label="Ngày chuyển"><Input type="date" max={today()} value={f.date} onChange={e => setF({ ...f, date: e.target.value })} /></Field>
        <Field label="Ghi chú"><Input value={f.note} maxLength={500} onChange={e => setF({ ...f, note: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

function DisposeDialog({ eq, open, onClose }: { eq: EquipmentDetail; open: boolean; onClose: () => void }) {
  const a = useAction(eq.id, onClose);
  const methods = disposalMethods(eq.ownershipType);
  const blank = () => ({ method: methods[0] === 'SALE' ? 'SCRAP' : methods[0], date: today(), buyerId: null as number | null, buyer: null as string | null, proceeds: '', cost: '', reason: '', members: '' });
  const [f, setF] = useState(blank);
  const [errs, setErrs] = useState<Record<string, string>>({});
  useLayoutEffect(() => { if (open) { setF(blank()); setErrs({}); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const owned = eq.ownershipType === 'OWNED';
  const proceeds = parseNumber(f.proceeds); const cost = parseNumber(f.cost);
  const pv = disposalPreview(eq, f.date || today(), proceeds ?? 0, cost ?? 0);
  const set = (p: Partial<typeof f>, keys: string[]) => { setF(x => ({ ...x, ...p })); setErrs(e => Object.fromEntries(Object.entries(e).filter(([k]) => !keys.includes(k)))); };
  const submit = () => {
    const fe = disposalErrors({ method: f.method, date: f.date, buyerId: f.buyerId, proceeds, cost, reason: f.reason }, eq, today());
    setErrs(fe); if (Object.keys(fe).length) return;
    a.run(() => equipmentApi.dispose(eq.id, { reason: f.reason.trim(), disposalDate: f.date, method: f.method, buyerPartnerId: f.buyerId, proceeds, disposalCost: cost, members: f.members.trim() || null }),
      owned ? 'Đã lập biên bản thanh lý.' : 'Đã ghi nhận trả thiết bị.');
  };
  return (
    <Modal open={open} onClose={onClose} size="lg" title={owned ? `Thanh lý ${eq.equipmentCode}` : `Trả thiết bị ${eq.equipmentCode}`}
      description={owned ? 'Lập biên bản thanh lý TSCĐ (mẫu 02-TSCĐ). Thiết bị ngừng sử dụng vĩnh viễn; hồ sơ, điều động và chi phí vẫn được giữ. Hệ thống không tự hạch toán – kế toán ghi sổ theo biên bản.'
        : 'Thiết bị thuê được trả lại bên cho thuê và ngừng theo dõi; lịch sử vẫn được giữ.'}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button variant="danger" loading={a.busy} onClick={submit}>{owned ? 'Thanh lý' : 'Trả thiết bị'}</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Hình thức" required error={errs.method}>
          <Select value={f.method} invalid={!!errs.method} onChange={e => set({ method: e.target.value }, ['method', 'buyerPartnerId'])}>{methods.map(m => <option key={m} value={m}>{disposalMethod[m]}</option>)}</Select>
        </Field>
        <Field label="Ngày thanh lý" required error={errs.disposalDate}>
          <Input type="date" max={today()} min={eq.purchaseDate ?? undefined} value={f.date} invalid={!!errs.disposalDate} onChange={e => set({ date: e.target.value }, ['disposalDate'])} />
        </Field>
        {owned && <Field label="Bên mua / nhận" required={f.method === 'SALE'} error={errs.buyerPartnerId} className="sm:col-span-2">
          <PartnerPicker value={f.buyerId} valueLabel={f.buyer} invalid={!!errs.buyerPartnerId} onChange={(id, l) => set({ buyerId: id, buyer: l }, ['buyerPartnerId'])} />
        </Field>}
        {owned && <Field label="Giá trị thu hồi (VND)" hint="Tiền bán / phế liệu thu được" error={errs.proceeds}>
          <Input inputMode="decimal" value={f.proceeds} invalid={!!errs.proceeds} onChange={e => set({ proceeds: e.target.value }, ['proceeds'])} />
        </Field>}
        <Field label="Chi phí thanh lý (VND)" error={errs.disposalCost}>
          <Input inputMode="decimal" value={f.cost} invalid={!!errs.disposalCost} onChange={e => set({ cost: e.target.value }, ['disposalCost'])} />
        </Field>
        <Field label="Lý do" required error={errs.reason} className="sm:col-span-2">
          <Textarea rows={2} maxLength={1000} value={f.reason} invalid={!!errs.reason} onChange={e => set({ reason: e.target.value }, ['reason'])} />
        </Field>
        <Field label="Ban thanh lý" hint="Mỗi người một dòng: Ông/Bà … – chức vụ – đại diện …" className="sm:col-span-2">
          <Textarea rows={3} maxLength={1000} value={f.members} onChange={e => set({ members: e.target.value }, [])} />
        </Field>
      </div>
      {owned && <dl className="mt-4 grid gap-3 rounded-lg bg-canvas p-3 text-sm sm:grid-cols-4" aria-live="polite">
        <div><dt className="text-ink-muted">Nguyên giá</dt><dd className="font-semibold tabular-nums">{fmtMoney(pv.originalCost)}</dd></div>
        <div><dt className="text-ink-muted">Hao mòn lũy kế</dt><dd className="font-semibold tabular-nums">{fmtMoney(pv.accumulated)}</dd></div>
        <div><dt className="text-ink-muted">Giá trị còn lại</dt><dd className="font-semibold tabular-nums">{fmtMoney(pv.bookValue)}</dd></div>
        <div><dt className="text-ink-muted">Lãi / lỗ thanh lý</dt><dd className={`font-semibold tabular-nums ${pv.gainLoss < 0 ? 'text-danger' : 'text-success'}`}>{pv.gainLoss > 0 ? '+' : ''}{fmtMoney(pv.gainLoss)}</dd></div>
      </dl>}
    </Modal>
  );
}

function UsageDialog({ eq, open, onClose }: { eq: EquipmentDetail; open: boolean; onClose: () => void }) {
  const a = useAction(eq.id, onClose);
  const [f, setF] = useState({ date: '', hours: '', fuel: '', operator: '', note: '' });
  useLayoutEffect(() => { if (open) { setF({ date: today(), hours: '', fuel: '', operator: '', note: '' }); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const submit = () => {
    const h = parseNumber(f.hours);
    if (h == null || h < 0 || h > 24) { a.setErr('Số giờ phải từ 0 đến 24.'); return; }
    a.run(() => equipmentApi.usage(eq.id, { usageDate: f.date || null, hours: h, fuelLiters: parseNumber(f.fuel), operatorName: f.operator.trim() || null, note: f.note.trim() || null }), 'Đã ghi nhật ký máy.');
  };
  return (
    <Modal open={open} onClose={onClose} title={`Nhật ký máy ${eq.equipmentCode}`} size="sm" description={`Ghi cho dự án ${eq.currentProjectCode ?? ''}; mỗi ngày một dòng.`}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={submit}>Ghi</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Ngày"><Input type="date" value={f.date} max={today()} onChange={e => setF({ ...f, date: e.target.value })} /></Field>
        <Field label="Số giờ hoạt động" required><Input inputMode="decimal" value={f.hours} onChange={e => setF({ ...f, hours: e.target.value })} /></Field>
        <Field label="Nhiên liệu (lít)"><Input inputMode="decimal" value={f.fuel} onChange={e => setF({ ...f, fuel: e.target.value })} /></Field>
        <Field label="Người vận hành"><Input value={f.operator} onChange={e => setF({ ...f, operator: e.target.value })} maxLength={255} /></Field>
        <Field label="Ghi chú" className="sm:col-span-2"><Textarea value={f.note} onChange={e => setF({ ...f, note: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

function MaintenanceDialog({ eq, open, onClose, complete }: { eq: EquipmentDetail; open: boolean; onClose: () => void; complete?: MaintenanceDto }) {
  const a = useAction(eq.id, onClose);
  const [f, setF] = useState({ type: 'PREVENTIVE', date: '', vendorId: null as number | null, vendor: null as string | null, cost: '', meter: '', desc: '' });
  useLayoutEffect(() => {
    if (!open) return;
    a.setErr(undefined);
    setF({ type: complete?.maintenanceType ?? 'PREVENTIVE', date: today(), vendorId: null, vendor: null, cost: complete?.cost ? String(complete.cost) : '', meter: '', desc: complete?.description ?? '' });
  }, [open, complete]); // eslint-disable-line react-hooks/exhaustive-deps
  const submit = () => complete
    ? a.run(() => equipmentApi.completeMaintenance(complete.id, { performedDate: f.date || null, cost: parseNumber(f.cost), meterReading: parseNumber(f.meter), description: f.desc.trim() || null }), 'Đã ghi nhận bảo dưỡng.')
    : a.run(() => equipmentApi.planMaintenance(eq.id, { maintenanceType: f.type, plannedDate: f.date || null, vendorPartnerId: f.vendorId, cost: parseNumber(f.cost), description: f.desc.trim() || null }), 'Đã lập lịch bảo dưỡng.');
  return (
    <Modal open={open} onClose={onClose} title={complete ? `Hoàn thành ${maintenanceType[complete.maintenanceType]}` : 'Lập lịch bảo dưỡng'} size="md"
      description={complete ? 'Chi phí thực tế được ghi một lần vào chi phí dự án (loại Sửa chữa) mà thiết bị đang điều động vào ngày thực hiện – không ghi lại ở Chi phí vận hành. Thiết bị không điều động vào ngày đó: chi phí chỉ lưu ở hồ sơ thiết bị (chi phí chung).' : undefined}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={submit}>{complete ? 'Hoàn thành' : 'Lập lịch'}</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        {!complete && <Field label="Loại" required><Select value={f.type} onChange={e => setF({ ...f, type: e.target.value })}>{Object.entries(maintenanceType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>}
        <Field label={complete ? 'Ngày thực hiện' : 'Ngày dự kiến'}><Input type="date" value={f.date} onChange={e => setF({ ...f, date: e.target.value })} /></Field>
        {!complete && <Field label="Đơn vị thực hiện" className="sm:col-span-2"><PartnerPicker role="SUPPLIER" value={f.vendorId} valueLabel={f.vendor} onChange={(id, l) => setF({ ...f, vendorId: id, vendor: l })} /></Field>}
        <Field label={complete ? 'Chi phí thực tế' : 'Chi phí dự kiến'}><Input inputMode="decimal" value={f.cost} onChange={e => setF({ ...f, cost: e.target.value })} /></Field>
        {complete && <Field label="Chỉ số đồng hồ"><Input inputMode="decimal" value={f.meter} onChange={e => setF({ ...f, meter: e.target.value })} /></Field>}
        <Field label="Nội dung" className="sm:col-span-2"><Textarea value={f.desc} onChange={e => setF({ ...f, desc: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

function CostDialog({ eq, open, onClose }: { eq: EquipmentDetail; open: boolean; onClose: () => void }) {
  const a = useAction(eq.id, onClose);
  const projects = Array.from(new Map(eq.assignments.map(x => [x.projectId, `${x.projectCode} – ${x.projectName}`])).entries());
  const blank: OperatingCostForm = { projectId: '', date: '', type: 'FUEL', amount: '', desc: '', wbsItemId: '', costCodeId: '' };
  const [f, setF] = useState(blank);
  useLayoutEffect(() => { if (open) { setF({ ...blank, projectId: eq.currentProjectId ? String(eq.currentProjectId) : projects[0]?.[0] ? String(projects[0][0]) : '', date: today() }); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  // W2-01: optional WBS item / cost code – lists the user cannot read stay empty (the cost is then "not allocated", split later in project finance)
  const pid = Number(f.projectId) || 0;
  const wbs = useQuery({ queryKey: ['wbs-progress', pid], queryFn: () => constructionApi.progress(pid), enabled: open && pid > 0, staleTime: 60_000, retry: false });
  const codes = useQuery({ queryKey: ['fin-cost-codes'], queryFn: financeLookupApi.costCodes, enabled: open, staleTime: 300_000, retry: false });
  const wbsItems = (wbs.data?.items ?? []).filter(i => i.status === 'ACTIVE' && i.isCostBearing !== false);
  const submit = () => {
    const body = operatingCostBody(f, parseNumber(f.amount));
    if (typeof body === 'string') { a.setErr(body); return; }
    a.run(async () => {
      const r = await equipmentApi.addCost(eq.id, body);
      (r.warnings ?? []).forEach(w => toast.info(w)); // D2-5: possible duplicates – recorded, told to the user
    }, 'Đã ghi chi phí vào dự án.');
  };
  return (
    <Modal open={open} onClose={onClose} title={`Chi phí vận hành ${eq.equipmentCode}`} size="md"
      description="Khoản chi được ghi ngay vào chi phí phát sinh của dự án và không sửa được – nhập sai thì đảo bút toán rồi ghi lại. Ngày chi phải nằm trong thời gian thiết bị được điều động tới dự án và kỳ kế toán chưa khóa. Thuê máy của lệnh điều động có đơn giá ngày do hệ thống tính – không nhập tay; nhiên liệu trùng số tiền cùng ngày bị từ chối."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={submit}>Ghi chi phí</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Dự án" required className="sm:col-span-2"><Select value={f.projectId} onChange={e => setF({ ...f, projectId: e.target.value, wbsItemId: '' })}><option value="">— Chọn —</option>{projects.map(([id, l]) => <option key={id} value={id}>{l}</option>)}</Select></Field>
        <Field label="Ngày chi"><Input type="date" value={f.date} max={today()} onChange={e => setF({ ...f, date: e.target.value })} /></Field>
        <Field label="Loại chi phí" required><Select value={f.type} onChange={e => setF({ ...f, type: e.target.value })}>{Object.entries(costType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Số tiền (VND)" required className="sm:col-span-2"><Input inputMode="decimal" value={f.amount} onChange={e => setF({ ...f, amount: e.target.value })} /></Field>
        <Field label="Hạng mục WBS" hint="Không chọn: chi phí “chưa phân bổ”, phân bổ sau ở Tài chính dự án.">
          <Select aria-label="Hạng mục WBS" value={f.wbsItemId} onChange={e => setF({ ...f, wbsItemId: e.target.value })}>
            <option value="">— Không chọn —</option>{wbsItems.map(w => <option key={w.id} value={w.id}>{w.wbsCode} – {w.wbsName}</option>)}</Select></Field>
        <Field label="Mã chi phí (CBS)">
          <Select aria-label="Mã chi phí" value={f.costCodeId} onChange={e => setF({ ...f, costCodeId: e.target.value })}>
            <option value="">— Không chọn —</option>{(codes.data ?? []).filter(c => c.isActive).map(c => <option key={c.id} value={c.id}>{c.costCode} – {c.costName}</option>)}</Select></Field>
        <Field label="Diễn giải" className="sm:col-span-2"><Textarea value={f.desc} onChange={e => setF({ ...f, desc: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

/** Other receipt of the disposal proceeds / other payment of its cost, for what is still outstanding (account chosen in the dialog). */
function disposalVoucher(e: EquipmentDetail, direction: 'IN' | 'OUT'): CashVoucherPrefill {
  const d = e.disposal!;
  return {
    equipmentDisposalId: d.id, equipmentDisposalNo: d.disposalNo, direction, category: direction === 'IN' ? 'ASSET_SALE' : 'OTHER_OUT', bankAccountId: 0,
    date: today(), amount: direction === 'IN' ? d.proceedsOutstanding : d.costOutstanding, reference: null, counterpartyName: direction === 'IN' ? d.buyerName : null,
    description: `${direction === 'IN' ? 'Thu tiền thanh lý' : 'Chi phí thanh lý'} ${e.equipmentCode} theo biên bản ${d.disposalNo}`,
  };
}

export function EquipmentDetailPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const [sp, setSp] = useSearchParams();
  const tab = sp.get('tab') ?? 'assign';
  const q = useQuery({ queryKey: ['equipment-item', id], queryFn: () => equipmentApi.get(id), enabled: Number.isFinite(id) });
  const canManage = useCan(P.eqp.manage);
  const canViewContract = useCan(P.ctr.view);
  const canBank = useCan(P.pay.bankManage);
  const [voucher, setVoucher] = useState<CashVoucherPrefill>();
  const [dlg, setDlg] = useState<null | 'edit' | 'assign' | 'return' | 'usage' | 'maint' | 'cost' | 'dispose' | 'condition' | 'transfer'>(null);
  const [completeM, setCompleteM] = useState<MaintenanceDto>();
  const [cancelM, setCancelM] = useState<MaintenanceDto>();
  const [reverse, setReverse] = useState<number>();
  const [cond, setCond] = useState('AVAILABLE');
  useCrumb(`/equipment/${id}`, q.data?.equipmentCode);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const e = q.data;
  const active = e.status === 'ACTIVE';
  const inUse = e.condition === 'IN_USE';
  const refresh = () => { qc.invalidateQueries({ queryKey: ['equipment-item', id] }); qc.invalidateQueries({ queryKey: ['equipment'] }); qc.invalidateQueries({ queryKey: ['cost-summary'] }); };
  const close = () => setDlg(null);
  const act = async (fn: () => Promise<unknown>, ok: string) => {
    try { await fn(); toast.success(ok); refresh(); } catch (x) { toast.error(x instanceof HttpError ? x.message : String(x)); }
  };
  return (
    <>
      <PageHeader title={e.equipmentName}
        meta={<><Badge>{e.equipmentCode}</Badge><LabelBadge map={equipmentCondition} status={e.condition} /><Badge tone="info">{equipmentType[e.equipmentType]}</Badge></>}
        actions={canManage && active && <>
          {!inUse && <Button variant="secondary" icon={<Ban className="h-4 w-4" />} onClick={() => setDlg('dispose')}>{e.ownershipType === 'OWNED' ? 'Thanh lý' : 'Trả thiết bị'}</Button>}
          {!inUse && <Button variant="secondary" icon={<ArrowRightLeft className="h-4 w-4" />} onClick={() => setDlg('transfer')}>{e.currentWarehouseId ? 'Chuyển kho' : 'Nhập kho'}</Button>}
          {!inUse && <Button variant="secondary" onClick={() => { setCond(e.condition); setDlg('condition'); }}>Đổi tình trạng</Button>}
          <Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setDlg('edit')}>Sửa</Button>
          <Button variant="secondary" icon={<Wrench className="h-4 w-4" />} onClick={() => setDlg('maint')}>Lịch bảo dưỡng</Button>
          {inUse ? <Button icon={<Undo2 className="h-4 w-4" />} onClick={() => setDlg('return')}>Thu hồi</Button>
            : e.condition === 'AVAILABLE' && <Button icon={<Truck className="h-4 w-4" />} onClick={() => setDlg('assign')}>Điều động</Button>}
        </>} />
      <Card className="mb-4"><CardBody>
        <dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <Info label="Vị trí hiện tại">{e.currentProjectId ? <Link className="text-primary hover:underline" to={`/projects/${e.currentProjectId}`}>Dự án {e.currentProjectCode} – {e.currentProjectName}</Link>
            : e.currentWarehouseId ? `Kho ${e.currentWarehouseCode} – ${e.currentWarehouseName}` : assetLocation(e)}</Info>
          <Info label="Sở hữu">{ownershipType[e.ownershipType]}{e.ownerName ? ` · ${e.ownerName}` : ''}</Info>
          <Info label="Model / serial / biển số">{[e.model, e.serialNo, e.plateNo].filter(Boolean).join(' · ') || null}</Info>
          <Info label="Nguyên giá">{e.purchaseCost ? <span className="tabular-nums">{fmtMoney(e.purchaseCost)}</span> : null}</Info>
          <Info label="Tổng giờ hoạt động"><span className="tabular-nums">{fmtNumber(e.totalHours)}</span></Info>
          <Info label="Chi phí vận hành đã ghi"><span className="tabular-nums">{fmtMoney(e.totalOperatingCost)}</span></Info>
          <Info label="Ngày mua / nhận">{e.purchaseDate ? fmtDate(e.purchaseDate) : null}</Info>
          <Info label={e.ownershipType === 'OWNED' ? 'Hợp đồng mua' : 'Hợp đồng thuê'}>{e.contractId ? (canViewContract
            ? <Link className="text-primary hover:underline" to={`/contracts/${e.contractId}`}>{e.contractNo} – {e.contractName}</Link> : `${e.contractNo} – ${e.contractName}`) : null}</Info>
          {e.ownershipType === 'OWNED' && active && <>
            <Info label="Hao mòn lũy kế đến nay"><span className="tabular-nums">{fmtMoney(e.accumulatedDepreciation)}</span>
              <span className="block text-xs font-normal text-ink-muted">{e.depreciationMethod === 'UNITS' ? `${depreciationMethod.UNITS}, ${fmtNumber(e.totalUnits ?? 0)} giờ`
                : e.usefulLifeMonths ? `${depreciationMethod[e.depreciationMethod ?? 'STRAIGHT_LINE'] ?? 'Đường thẳng'}, ${e.usefulLifeMonths} tháng` : 'Chưa nhập thời gian sử dụng'}</span></Info>
            <Info label="Giá trị còn lại"><span className="tabular-nums">{fmtMoney(e.bookValue)}</span></Info>
          </>}
        </dl>
        {!active && !e.disposal && <Alert tone="info" className="mt-4">Thiết bị đã thanh lý – lịch sử điều động và chi phí được giữ nguyên.</Alert>}
      </CardBody></Card>
      {e.disposal && <Card className="mb-4"><CardHeader title={`Biên bản thanh lý ${e.disposal.disposalNo}`} subtitle={`${disposalMethod[e.disposal.method] ?? e.disposal.method} · ngày ${fmtDate(e.disposal.disposalDate)}`}
        actions={<Button size="sm" variant="secondary" icon={<Printer className="h-4 w-4" />} onClick={() => window.open(`/print/equipment/${e.id}/disposal`, '_blank', 'noopener')}>In biên bản</Button>} />
        <CardBody><dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <Info label="Nguyên giá"><span className="tabular-nums">{fmtMoney(e.disposal.originalCost)}</span></Info>
          <Info label="Hao mòn lũy kế"><span className="tabular-nums">{fmtMoney(e.disposal.accumulatedDepreciation)}</span></Info>
          <Info label="Giá trị còn lại"><span className="tabular-nums">{fmtMoney(e.disposal.bookValue)}</span></Info>
          <Info label="Giá trị thu hồi"><span className="tabular-nums">{fmtMoney(e.disposal.proceeds)}</span></Info>
          <Info label="Chi phí thanh lý"><span className="tabular-nums">{fmtMoney(e.disposal.disposalCost)}</span></Info>
          <Info label="Lãi / lỗ thanh lý"><span className={`tabular-nums font-medium ${e.disposal.gainLoss < 0 ? 'text-danger' : 'text-success'}`}>{e.disposal.gainLoss > 0 ? '+' : ''}{fmtMoney(e.disposal.gainLoss)}</span></Info>
          <Info label="Bên mua / nhận">{e.disposal.buyerName}</Info>
          <Info label="Người lập">{e.disposal.createdByName} · {fmtDateTime(e.disposal.createdAt)}</Info>
          <Info label="Lý do"><span className="whitespace-pre-line">{e.disposal.reason}</span></Info>
          {e.disposal.proceeds > 0 && <Info label="Đã thu tiền thanh lý"><span className="tabular-nums">{fmtMoney(e.disposal.collected)}</span>
            {e.disposal.proceedsOutstanding > 0 && <span className="block text-xs font-normal text-warning">Còn phải thu {fmtMoney(e.disposal.proceedsOutstanding)}</span>}</Info>}
          {e.disposal.disposalCost > 0 && <Info label="Đã chi phí thanh lý"><span className="tabular-nums">{fmtMoney(e.disposal.paid)}</span>
            {e.disposal.costOutstanding > 0 && <span className="block text-xs font-normal text-warning">Còn phải chi {fmtMoney(e.disposal.costOutstanding)}</span>}</Info>}
        </dl>
        {e.disposal.entries.length > 0 && <div className="mt-4 overflow-x-auto">
          <table className="min-w-full text-sm">
            <caption className="mb-2 text-left text-sm font-semibold">Định khoản gợi ý <span className="font-normal text-ink-muted">(Thông tư 200 – chuyển sang phần mềm kế toán; hệ thống không giữ sổ cái)</span></caption>
            <thead><tr className="border-b border-line text-left text-xs text-ink-muted"><th scope="col" className="py-2 pr-3">Nghiệp vụ</th><th scope="col" className="py-2 pr-3">Nợ</th><th scope="col" className="py-2 pr-3">Có</th><th scope="col" className="py-2 text-right">Số tiền</th></tr></thead>
            <tbody>{e.disposal.entries.map((x, i) => <tr key={i} className="border-b border-line last:border-0">
              <td className="py-2 pr-3">{x.step}</td><td className="py-2 pr-3 tabular-nums">{x.debit}</td><td className="py-2 pr-3 tabular-nums">{x.credit}</td><td className="py-2 text-right tabular-nums">{fmtMoney(x.amount)}</td></tr>)}</tbody>
          </table>
        </div>}
        {canBank && (e.disposal.proceedsOutstanding > 0 || e.disposal.costOutstanding > 0) && <div className="mt-4 flex flex-wrap gap-2">
          {e.disposal.proceedsOutstanding > 0 && <Button size="sm" variant="secondary" icon={<ArrowDownLeft className="h-4 w-4" />}
            onClick={() => setVoucher(disposalVoucher(e, 'IN'))}>Lập phiếu thu tiền thanh lý</Button>}
          {e.disposal.costOutstanding > 0 && <Button size="sm" variant="secondary" icon={<ArrowUpRight className="h-4 w-4" />}
            onClick={() => setVoucher(disposalVoucher(e, 'OUT'))}>Lập phiếu chi phí thanh lý</Button>}
        </div>}
        </CardBody></Card>}
      {e.depreciations.length > 0 && <Card className="mb-4"><CardHeader title="Khấu hao đã trích theo kỳ" subtitle="Đường thẳng theo tháng; phần phân bổ cho dự án đã ghi vào sổ chi phí dự án."
        actions={<Link to="/equipment-depreciation" className="text-sm text-primary hover:underline">Bảng trích khấu hao</Link>} />
        <ul className="divide-y divide-line">{e.depreciations.map(d => (
          <li key={d.runId} className="flex flex-wrap items-center gap-3 px-4 py-3">
            <Link to={`/equipment-depreciation/${d.runId}`} className="w-24 text-sm font-medium text-primary hover:underline">{d.periodCode}</Link>
            <span className="min-w-0 flex-1 text-xs text-ink-muted">{fmtDate(d.startDate)} – {fmtDate(d.endDate)}{d.projectAmount ? ` · phân bổ dự án ${fmtMoney(d.projectAmount)}` : ''}</span>
            <span className="text-sm tabular-nums">{fmtMoney(d.amount)}<span className="block text-xs text-ink-muted">lũy kế {fmtMoney(d.accumulatedAmount)}</span></span>
          </li>))}</ul></Card>}
      <div className="mb-4">
        <Tabs idPrefix="eq" value={tab} onChange={k => setSp(s => { s.set('tab', k); return s; }, { replace: true })}
          items={[{ key: 'assign', label: 'Điều động', count: e.assignments.length }, { key: 'usage', label: 'Nhật ký máy', count: e.usage.length }, { key: 'maint', label: 'Bảo dưỡng', count: e.maintenance.length }, { key: 'cost', label: 'Chi phí vận hành', count: e.costs.length }, { key: 'moves', label: 'Nhập / chuyển kho', count: e.transfers.length }]} />
      </div>
      <div role="tabpanel" id={`eq-panel-${tab}`} aria-labelledby={`eq-${tab}`}>
        {tab === 'assign' && <Card><CardHeader title="Lịch sử điều động" />
          {e.assignments.length === 0 ? <EmptyState title="Chưa điều động" /> : <ul className="divide-y divide-line">{e.assignments.map(x => (
            <li key={x.id} className="flex flex-wrap items-center gap-3 px-4 py-3">
              <div className="min-w-0 flex-1"><Link to={`/projects/${x.projectId}`} className="text-sm font-medium text-primary hover:underline">{x.projectCode} – {x.projectName}</Link>
                <p className="text-xs text-ink-muted">{fmtDate(x.fromDate)} → {x.toDate ? fmtDate(x.toDate) : 'nay'}{x.dailyRate ? ` · ${fmtMoney(x.dailyRate)}/ngày` : ''}{x.wbsCode ? ` · WBS ${x.wbsCode}` : ''}</p></div>
              <Badge tone={x.status === 'ACTIVE' ? 'info' : x.status === 'PLANNED' ? 'warning' : 'neutral'}>{x.status === 'ACTIVE' ? 'Đang điều động' : x.status === 'PLANNED' ? 'Kế hoạch' : 'Đã thu hồi'}</Badge>
              {canManage && active && x.status === 'PLANNED' && <>
                <Button size="sm" variant="secondary" disabled={inUse} onClick={() => act(() => equipmentApi.startAssignment(e.id), 'Đã bắt đầu điều động theo kế hoạch.')}>Bắt đầu</Button>
                <Button size="sm" variant="ghost" onClick={() => act(() => equipmentApi.cancelPlanned(e.id), 'Đã hủy kế hoạch điều động.')}>Hủy kế hoạch</Button></>}
              {canManage && active && x.status === 'ACTIVE' && x.dailyRate > 0 &&
                <Button size="sm" variant="secondary" onClick={() => act(() => equipmentApi.chargeRate(e.id, null), 'Đã ghi chi phí đơn giá ngày đến hôm nay.')}>Ghi chi phí đến nay</Button>}
            </li>))}</ul>}</Card>}
        {tab === 'usage' && <Card><CardHeader title="Nhật ký máy" actions={canManage && inUse && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setDlg('usage')}>Ghi nhật ký</Button>} />
          {e.usage.length === 0 ? <EmptyState title="Chưa có nhật ký máy" description="Nhật ký chỉ ghi được khi thiết bị đang điều động." /> : <ul className="divide-y divide-line">{e.usage.map(u => (
            <li key={u.id} className="flex flex-wrap items-center gap-3 px-4 py-3">
              <span className="w-24 text-sm">{fmtDate(u.usageDate)}</span>
              <div className="min-w-0 flex-1 text-sm">{u.projectCode}{u.operatorName ? ` · ${u.operatorName}` : ''}{u.note ? <span className="block text-xs text-ink-muted">{u.note}</span> : null}</div>
              <span className="text-sm tabular-nums">{fmtNumber(u.hours)} giờ{u.fuelLiters ? ` · ${fmtNumber(u.fuelLiters)} lít` : ''}</span>
            </li>))}</ul>}</Card>}
        {tab === 'maint' && <Card><CardHeader title="Bảo dưỡng – sửa chữa" />
          {e.maintenance.length === 0 ? <EmptyState title="Chưa có lịch bảo dưỡng" /> : <ul className="divide-y divide-line">{e.maintenance.map(m => (
            <li key={m.id} className="flex flex-wrap items-center gap-3 px-4 py-3">
              <div className="min-w-0 flex-1"><p className="text-sm font-medium">{maintenanceType[m.maintenanceType]}{m.vendorName ? ` · ${m.vendorName}` : ''}</p>
                <p className="text-xs text-ink-muted">{m.performedDate ? `Thực hiện ${fmtDate(m.performedDate)}` : m.plannedDate ? `Dự kiến ${fmtDate(m.plannedDate)}` : ''}{m.cost ? ` · ${fmtMoney(m.cost)}` : ''}{m.meterReading != null ? ` · đồng hồ ${fmtNumber(m.meterReading)}` : ''}{m.description ? ` · ${m.description}` : ''}</p></div>
              <LabelBadge map={maintenanceStatus} status={m.status} />
              {canManage && m.status === 'PLANNED' && <><Button size="sm" variant="secondary" onClick={() => setCancelM(m)}>Hủy</Button><Button size="sm" onClick={() => setCompleteM(m)}>Hoàn thành</Button></>}
            </li>))}</ul>}</Card>}
        {tab === 'cost' && <Card><CardHeader title="Chi phí vận hành" subtitle="Mỗi khoản là một bút toán chi phí phát sinh của dự án; sai thì đảo, không sửa."
          actions={canManage && e.assignments.length > 0 && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setDlg('cost')}>Ghi chi phí</Button>} />
          {e.costs.length === 0 ? <EmptyState title="Chưa có chi phí" /> : <ul className="divide-y divide-line">{e.costs.map(c => (
            <li key={c.id} className="flex flex-wrap items-center gap-3 px-4 py-3">
              <span className="w-24 text-sm">{fmtDate(c.costDate)}</span>
              <div className="min-w-0 flex-1"><p className={`text-sm font-medium ${c.reversed ? 'line-through text-ink-muted' : ''}`}>{costType[c.costType]} · {c.projectCode}</p>
                <p className="text-xs text-ink-muted">{c.description ? `${c.description} · ` : ''}{operatingCostOrigin(c) ? `${operatingCostOrigin(c)} · ` : ''}{c.createdByName ?? 'Hệ thống'} · {fmtDateTime(c.createdAt)}</p></div>
              <span className={`whitespace-nowrap text-sm tabular-nums ${c.reversed ? 'line-through text-ink-muted' : 'font-medium'}`}>{fmtMoney(c.amount)}</span>
              {c.reversed ? <Badge>Đã đảo</Badge> : canManage && <Button size="sm" variant="secondary" onClick={() => setReverse(c.id)}>Đảo bút toán</Button>}
            </li>))}</ul>}</Card>}
        {tab === 'moves' && <Card><CardHeader title="Nhập / chuyển kho" subtitle="Thiết bị ở kho khi không điều động; điều động tới dự án thì rời kho." />
          {e.transfers.length === 0 ? <EmptyState title="Chưa nhập kho" /> : <ul className="divide-y divide-line">{e.transfers.map(t => (
            <li key={t.id} className="flex flex-wrap items-center gap-3 px-4 py-3">
              <span className="w-24 text-sm">{fmtDate(t.transferDate)}</span>
              <div className="min-w-0 flex-1"><p className="text-sm font-medium">{transferType[t.transferType] ?? t.transferType}: {t.fromWarehouseName ? `${t.fromWarehouseName} → ` : t.fromProjectCode ? `dự án ${t.fromProjectCode} → ` : ''}{t.toWarehouseName}</p>
                <p className="text-xs text-ink-muted">{t.note ? `${t.note} · ` : ''}{t.createdByName} · {fmtDateTime(t.createdAt)}</p></div>
            </li>))}</ul>}</Card>}
      </div>
      <TransferDialog eq={e} open={dlg === 'transfer'} onClose={close} />
      <EquipmentFormDialog open={dlg === 'edit'} onClose={close} eq={e} onSaved={() => undefined} />
      <AssignDialog eq={e} open={dlg === 'assign'} onClose={close} />
      <ReturnDialog eq={e} open={dlg === 'return'} onClose={close} />
      <UsageDialog eq={e} open={dlg === 'usage'} onClose={close} />
      <MaintenanceDialog eq={e} open={dlg === 'maint' || !!completeM} complete={completeM} onClose={() => { close(); setCompleteM(undefined); }} />
      <CostDialog eq={e} open={dlg === 'cost'} onClose={close} />
      <Modal open={dlg === 'condition'} onClose={close} size="sm" title="Đổi tình trạng"
        footer={<><Button variant="secondary" onClick={close}>Hủy</Button><Button onClick={async () => { try { await equipmentApi.condition(e.id, cond); toast.success('Đã cập nhật tình trạng.'); refresh(); close(); } catch (x) { toast.error(x instanceof HttpError ? x.message : String(x)); } }}>Lưu</Button></>}>
        <Field label="Tình trạng"><Select value={cond} onChange={x => setCond(x.target.value)}>{MANUAL_CONDITIONS.map(c => <option key={c} value={c}>{equipmentCondition[c].label}</option>)}</Select></Field>
      </Modal>
      <DisposeDialog eq={e} open={dlg === 'dispose'} onClose={close} />
      <CashVoucherFormDialog open={!!voucher} prefill={voucher} onClose={() => setVoucher(undefined)} onSaved={() => { setVoucher(undefined); refresh(); }} />
      <ConfirmDialog open={!!cancelM} onClose={() => setCancelM(undefined)} title="Hủy lịch bảo dưỡng" tone="danger" confirmLabel="Hủy lịch"
        message="Lịch bảo dưỡng chưa thực hiện sẽ chuyển sang Đã hủy."
        onConfirm={async () => { await equipmentApi.cancelMaintenance(cancelM!.id); toast.success('Đã hủy lịch.'); refresh(); }} />
      <ConfirmDialog open={reverse != null} onClose={() => setReverse(undefined)} title="Đảo bút toán chi phí" tone="danger" confirmLabel="Đảo bút toán" requireReason
        message="Hệ thống ghi một bút toán âm tương ứng vào sổ chi phí dự án (không xóa bút toán gốc)."
        onConfirm={async r => { await equipmentApi.reverseCost(reverse!, r!); toast.success('Đã đảo bút toán.'); refresh(); }} />
    </>
  );
}
