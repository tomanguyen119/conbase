import { useLayoutEffect, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Ban, Edit3, Plus, Truck, Undo2, Wrench } from 'lucide-react';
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
import { equipmentApi } from '../../services/operationsApi';
import { HttpError } from '../../services/http';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { EquipmentDetail, EquipmentListItem, MaintenanceDto } from '../../types/operations';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtMoney, fmtNumber, parseNumber } from '../../utils/format';
import { costType, equipmentCondition, equipmentType, maintenanceStatus, maintenanceType, ownershipType } from '../../utils/labels';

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
  const empty = { code: '', name: '', type: 'MACHINE', model: '', serial: '', plate: '', ownership: 'OWNED', ownerId: null as number | null, ownerName: null as string | null, purchaseDate: '', purchaseCost: '', life: '', residual: '' };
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
        <Field label="Hình thức sở hữu" required><Select value={f.ownership} onChange={e => setF({ ...f, ownership: e.target.value })}>{Object.entries(ownershipType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        {f.ownership !== 'OWNED' && <Field label="Bên cho thuê" required error={errs.ownerPartnerId} className="sm:col-span-2"><PartnerPicker role="SUPPLIER" value={f.ownerId} valueLabel={f.ownerName} onChange={(id, l) => setF({ ...f, ownerId: id, ownerName: l })} /></Field>}
        <Field label="Ngày mua / nhận" error={errs.purchaseDate}><Input type="date" value={f.purchaseDate} onChange={e => setF({ ...f, purchaseDate: e.target.value })} /></Field>
        <Field label="Nguyên giá" error={errs.purchaseCost}><Input inputMode="decimal" value={f.purchaseCost} onChange={e => setF({ ...f, purchaseCost: e.target.value })} /></Field>
        <Field label="Thời gian sử dụng (tháng)" error={errs.usefulLifeMonths}><Input inputMode="numeric" value={f.life} onChange={e => setF({ ...f, life: e.target.value })} /></Field>
        <Field label="Giá trị thu hồi" error={errs.residualValue}><Input inputMode="decimal" value={f.residual} onChange={e => setF({ ...f, residual: e.target.value })} /></Field>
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
    { key: 'prj', header: 'Đang ở dự án', cell: r => r.currentProjectCode ?? '—', hideBelow: 'md' },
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
        </div>
        <DataTable caption="Danh sách thiết bị" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/equipment/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          empty={<EmptyState icon={<Truck className="h-6 w-6" />} title="Chưa có thiết bị" description="Thêm máy móc, phương tiện tự có hoặc thuê ngoài để điều động về dự án." />}
          mobileCard={r => <div><div className="flex justify-between gap-2"><p className="truncate font-medium">{r.equipmentCode} · {r.equipmentName}</p><LabelBadge map={equipmentCondition} status={r.condition} /></div>
            <p className="text-xs text-ink-muted">{equipmentType[r.equipmentType]} · {ownershipType[r.ownershipType]}{r.currentProjectCode ? ` · ${r.currentProjectCode}` : ''}</p></div>} />
      </Card>
      <EquipmentFormDialog open={open} onClose={() => setOpen(false)} onSaved={e => nav(`/equipment/${e.id}`)} />
    </>
  );
}

function AssignDialog({ eq, open, onClose }: { eq: EquipmentDetail; open: boolean; onClose: () => void }) {
  const a = useAction(eq.id, onClose);
  const [f, setF] = useState({ projectId: null as number | null, label: null as string | null, from: '', rate: '' });
  useLayoutEffect(() => { if (open) { setF({ projectId: null, label: null, from: today(), rate: '' }); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  return (
    <Modal open={open} onClose={onClose} title={`Điều động ${eq.equipmentCode}`} size="sm"
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={() => f.projectId ? a.run(() => equipmentApi.assign(eq.id, { projectId: f.projectId!, fromDate: f.from || null, dailyRate: parseNumber(f.rate), responsibleUserId: null }), 'Đã điều động thiết bị.') : a.setErr('Chọn dự án.')}>Điều động</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="space-y-4">
        <Field label="Dự án" required><ProjectPicker openOnly value={f.projectId} valueLabel={f.label} onChange={(id, l) => setF({ ...f, projectId: id, label: l })} /></Field>
        <Field label="Từ ngày"><Input type="date" value={f.from} onChange={e => setF({ ...f, from: e.target.value })} /></Field>
        <Field label="Đơn giá ngày (tham chiếu)" hint="Chỉ để tham chiếu; chi phí thực tế ghi ở mục Chi phí vận hành."><Input inputMode="decimal" value={f.rate} onChange={e => setF({ ...f, rate: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

function ReturnDialog({ eq, open, onClose }: { eq: EquipmentDetail; open: boolean; onClose: () => void }) {
  const a = useAction(eq.id, onClose);
  const [f, setF] = useState({ to: '', condition: 'AVAILABLE' });
  useLayoutEffect(() => { if (open) { setF({ to: today(), condition: 'AVAILABLE' }); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  return (
    <Modal open={open} onClose={onClose} title={`Thu hồi ${eq.equipmentCode} từ ${eq.currentProjectCode ?? ''}`} size="sm"
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={() => a.run(() => equipmentApi.return(eq.id, { toDate: f.to || null, condition: f.condition }), 'Đã thu hồi thiết bị.')}>Thu hồi</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="space-y-4">
        <Field label="Đến ngày"><Input type="date" value={f.to} onChange={e => setF({ ...f, to: e.target.value })} /></Field>
        <Field label="Tình trạng khi thu hồi"><Select value={f.condition} onChange={e => setF({ ...f, condition: e.target.value })}>{MANUAL_CONDITIONS.map(c => <option key={c} value={c}>{equipmentCondition[c].label}</option>)}</Select></Field>
      </div>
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
      description={complete ? 'Chi phí bảo dưỡng được lưu ở hồ sơ thiết bị; để tính vào chi phí dự án, ghi thêm một khoản chi phí vận hành loại Sửa chữa.' : undefined}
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
  const [f, setF] = useState({ projectId: '', date: '', type: 'FUEL', amount: '', desc: '' });
  useLayoutEffect(() => { if (open) { setF({ projectId: eq.currentProjectId ? String(eq.currentProjectId) : projects[0]?.[0] ? String(projects[0][0]) : '', date: today(), type: 'FUEL', amount: '', desc: '' }); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const submit = () => {
    const amt = parseNumber(f.amount);
    if (!f.projectId) { a.setErr('Chọn dự án.'); return; }
    if (amt == null || amt <= 0) { a.setErr('Số tiền phải lớn hơn 0.'); return; }
    a.run(() => equipmentApi.addCost(eq.id, { projectId: Number(f.projectId), costDate: f.date || null, costType: f.type, amount: amt, description: f.desc.trim() || null }), 'Đã ghi chi phí vào dự án.');
  };
  return (
    <Modal open={open} onClose={onClose} title={`Chi phí vận hành ${eq.equipmentCode}`} size="md"
      description="Khoản chi được ghi ngay vào chi phí phát sinh của dự án và không sửa được – nhập sai thì đảo bút toán rồi ghi lại. Ngày chi phải nằm trong thời gian thiết bị được điều động tới dự án và kỳ kế toán chưa khóa."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={submit}>Ghi chi phí</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Dự án" required className="sm:col-span-2"><Select value={f.projectId} onChange={e => setF({ ...f, projectId: e.target.value })}><option value="">— Chọn —</option>{projects.map(([id, l]) => <option key={id} value={id}>{l}</option>)}</Select></Field>
        <Field label="Ngày chi"><Input type="date" value={f.date} max={today()} onChange={e => setF({ ...f, date: e.target.value })} /></Field>
        <Field label="Loại chi phí" required><Select value={f.type} onChange={e => setF({ ...f, type: e.target.value })}>{Object.entries(costType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Số tiền (VND)" required className="sm:col-span-2"><Input inputMode="decimal" value={f.amount} onChange={e => setF({ ...f, amount: e.target.value })} /></Field>
        <Field label="Diễn giải" className="sm:col-span-2"><Textarea value={f.desc} onChange={e => setF({ ...f, desc: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

export function EquipmentDetailPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const [sp, setSp] = useSearchParams();
  const tab = sp.get('tab') ?? 'assign';
  const q = useQuery({ queryKey: ['equipment-item', id], queryFn: () => equipmentApi.get(id), enabled: Number.isFinite(id) });
  const canManage = useCan(P.eqp.manage);
  const [dlg, setDlg] = useState<null | 'edit' | 'assign' | 'return' | 'usage' | 'maint' | 'cost' | 'dispose' | 'condition'>(null);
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
  return (
    <>
      <PageHeader title={e.equipmentName}
        meta={<><Badge>{e.equipmentCode}</Badge><LabelBadge map={equipmentCondition} status={e.condition} /><Badge tone="info">{equipmentType[e.equipmentType]}</Badge></>}
        actions={canManage && active && <>
          {!inUse && <Button variant="secondary" icon={<Ban className="h-4 w-4" />} onClick={() => setDlg('dispose')}>Thanh lý</Button>}
          {!inUse && <Button variant="secondary" onClick={() => { setCond(e.condition); setDlg('condition'); }}>Đổi tình trạng</Button>}
          <Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setDlg('edit')}>Sửa</Button>
          <Button variant="secondary" icon={<Wrench className="h-4 w-4" />} onClick={() => setDlg('maint')}>Lịch bảo dưỡng</Button>
          {inUse ? <Button icon={<Undo2 className="h-4 w-4" />} onClick={() => setDlg('return')}>Thu hồi</Button>
            : e.condition === 'AVAILABLE' && <Button icon={<Truck className="h-4 w-4" />} onClick={() => setDlg('assign')}>Điều động</Button>}
        </>} />
      <Card className="mb-4"><CardBody>
        <dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <Info label="Đang ở dự án">{e.currentProjectId ? <Link className="text-primary hover:underline" to={`/projects/${e.currentProjectId}`}>{e.currentProjectCode} – {e.currentProjectName}</Link> : 'Không điều động'}</Info>
          <Info label="Sở hữu">{ownershipType[e.ownershipType]}{e.ownerName ? ` · ${e.ownerName}` : ''}</Info>
          <Info label="Model / serial / biển số">{[e.model, e.serialNo, e.plateNo].filter(Boolean).join(' · ') || null}</Info>
          <Info label="Nguyên giá">{e.purchaseCost ? <span className="tabular-nums">{fmtMoney(e.purchaseCost)}</span> : null}</Info>
          <Info label="Tổng giờ hoạt động"><span className="tabular-nums">{fmtNumber(e.totalHours)}</span></Info>
          <Info label="Chi phí vận hành đã ghi"><span className="tabular-nums">{fmtMoney(e.totalOperatingCost)}</span></Info>
          <Info label="Ngày mua / nhận">{e.purchaseDate ? fmtDate(e.purchaseDate) : null}</Info>
        </dl>
        {!active && <Alert tone="info" className="mt-4">Thiết bị đã thanh lý – lịch sử điều động và chi phí được giữ nguyên.</Alert>}
      </CardBody></Card>
      <div className="mb-4">
        <Tabs idPrefix="eq" value={tab} onChange={k => setSp(s => { s.set('tab', k); return s; }, { replace: true })}
          items={[{ key: 'assign', label: 'Điều động', count: e.assignments.length }, { key: 'usage', label: 'Nhật ký máy', count: e.usage.length }, { key: 'maint', label: 'Bảo dưỡng', count: e.maintenance.length }, { key: 'cost', label: 'Chi phí vận hành', count: e.costs.length }]} />
      </div>
      <div role="tabpanel" id={`eq-panel-${tab}`} aria-labelledby={`eq-${tab}`}>
        {tab === 'assign' && <Card><CardHeader title="Lịch sử điều động" />
          {e.assignments.length === 0 ? <EmptyState title="Chưa điều động" /> : <ul className="divide-y divide-line">{e.assignments.map(x => (
            <li key={x.id} className="flex flex-wrap items-center gap-3 px-4 py-3">
              <div className="min-w-0 flex-1"><Link to={`/projects/${x.projectId}`} className="text-sm font-medium text-primary hover:underline">{x.projectCode} – {x.projectName}</Link>
                <p className="text-xs text-ink-muted">{fmtDate(x.fromDate)} → {x.toDate ? fmtDate(x.toDate) : 'nay'}{x.dailyRate ? ` · ${fmtMoney(x.dailyRate)}/ngày` : ''}</p></div>
              <Badge tone={x.status === 'ACTIVE' ? 'info' : 'neutral'}>{x.status === 'ACTIVE' ? 'Đang điều động' : 'Đã thu hồi'}</Badge>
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
                <p className="text-xs text-ink-muted">{c.description ? `${c.description} · ` : ''}{c.createdByName} · {fmtDateTime(c.createdAt)}</p></div>
              <span className={`whitespace-nowrap text-sm tabular-nums ${c.reversed ? 'line-through text-ink-muted' : 'font-medium'}`}>{fmtMoney(c.amount)}</span>
              {c.reversed ? <Badge>Đã đảo</Badge> : canManage && <Button size="sm" variant="secondary" onClick={() => setReverse(c.id)}>Đảo bút toán</Button>}
            </li>))}</ul>}</Card>}
      </div>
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
      <ConfirmDialog open={dlg === 'dispose'} onClose={close} title={`Thanh lý ${e.equipmentCode}`} tone="danger" confirmLabel="Thanh lý" requireReason
        message="Thiết bị ngừng sử dụng vĩnh viễn; hồ sơ, điều động và chi phí vẫn được giữ."
        onConfirm={async r => { await equipmentApi.dispose(e.id, r!); toast.success('Đã thanh lý thiết bị.'); refresh(); }} />
      <ConfirmDialog open={!!cancelM} onClose={() => setCancelM(undefined)} title="Hủy lịch bảo dưỡng" tone="danger" confirmLabel="Hủy lịch"
        message="Lịch bảo dưỡng chưa thực hiện sẽ chuyển sang Đã hủy."
        onConfirm={async () => { await equipmentApi.cancelMaintenance(cancelM!.id); toast.success('Đã hủy lịch.'); refresh(); }} />
      <ConfirmDialog open={reverse != null} onClose={() => setReverse(undefined)} title="Đảo bút toán chi phí" tone="danger" confirmLabel="Đảo bút toán" requireReason
        message="Hệ thống ghi một bút toán âm tương ứng vào sổ chi phí dự án (không xóa bút toán gốc)."
        onConfirm={async r => { await equipmentApi.reverseCost(reverse!, r!); toast.success('Đã đảo bút toán.'); refresh(); }} />
    </>
  );
}
