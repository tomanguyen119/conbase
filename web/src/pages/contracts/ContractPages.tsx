import { useLayoutEffect, useState } from 'react';
import { Link, Navigate, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Ban, Edit3, FilePlus2, Plus, Send, ShieldCheck, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, IconButton, Input, Modal, PageLoader, Select, Tabs, Textarea, toast } from '../../design-system';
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
import { AdjustmentLines } from '../../modules/purchasing/AdjustmentLines';
import { ApprovalCard, Info, useApprovedBoqItems } from '../../modules/purchasing/shared';
import { materialApi } from '../../services/commercialApi';
import { contractApi } from '../../services/procurementApi';
import { HttpError } from '../../services/http';
import { useCrumb } from '../../stores/breadcrumbStore';
import { ContractFinanceCard } from '../../modules/finance/ContractFinanceCard';
import { ClaimsTab, ClausesTab, ObligationsTab } from '../../modules/contractintel/ContractIntelTabs';
import type { ContractDetail, ContractListItem, VariationDetail } from '../../types/procurement';
import { P } from '../../types/permissions';
import { fmtDate, fmtMoney, fmtNumber, parseNumber } from '../../utils/format';
import {
  appendixStatus, contractDirection, contractKind, contractStatus, contractTransitions, guaranteeStatus, guaranteeType, pricingType, termType, variationStatus, variationType,
} from '../../utils/labels';
import { contractKinds, kindByKey, kindOfContract, type ContractKindKey } from '../../modules/contracts/kinds';
import { PriceAppendixDialog, PriceAppendixView } from '../../modules/contracts/PriceAppendix';
import { ProcessMapButton, DocumentTraceButton } from '../../modules/processCenter/ProcessButtons';

const partnerRoleFor = (type: string) =>
  type === 'INVESTOR' || type === 'MAIN_CONTRACTOR' ? 'INVESTOR' as const : type === 'SUBCONTRACT' ? 'SUBCONTRACTOR' as const : type === 'SUPPLY' ? 'SUPPLIER' as const : undefined;

// ------------------------------------------------------------------ list
/** One list for all contracts, or the list of one kind (its own module, counterpart, filters and related screens). */
export default function ContractListPage({ kind: kindKey }: { kind?: ContractKindKey }) {
  const kind = kindKey ? kindByKey(kindKey) : undefined;
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const query = { ...params, ...(kind?.filter ?? {}) };
  if (kind && kind.types.length > 1 && params.contractType && kind.types.includes(params.contractType as string)) query.contractType = params.contractType as string;
  const q = useQuery({ queryKey: ['contracts', query], queryFn: () => contractApi.list(query), placeholderData: keepPreviousData });
  const [open, setOpen] = useState(false);
  const typeOptions = kind ? kind.types : Object.keys(contractKind);
  const columns: Column<ContractListItem>[] = [
    { key: 'no', header: 'Số hợp đồng', sortKey: 'contractNo', cell: r => <div className="max-w-xs"><p className="font-medium text-primary">{r.contractNo}{r.isFramework && <Badge tone="info" className="ml-2">Nguyên tắc</Badge>}</p><p className="truncate text-xs text-ink-muted">{r.contractName}</p></div> },
    ...(!kind || kind.types.length > 1 ? [{ key: 'type', header: 'Loại', cell: (r: ContractListItem) => <div><p className="text-sm">{contractKind[r.contractType] ?? r.contractType}</p>{!kind && <Badge tone={r.direction === 'REVENUE' ? 'success' : 'neutral'}>{contractDirection[r.direction]}</Badge>}</div>, hideBelow: 'md' as const }] : []),
    { key: 'partner', header: kind?.partnerLabel ?? 'Đối tác', sortKey: 'partnerName', cell: r => <span className="block max-w-xs truncate">{r.partnerName}</span> },
    { key: 'prj', header: 'Dự án', sortKey: 'projectName', cell: r => <span className="text-sm">{r.projectCode}</span>, hideBelow: 'lg' },
    { key: 'exp', header: 'Hết hạn', sortKey: 'expiryDate', cell: r => fmtDate(r.expiryDate), hideBelow: kind?.key === 'equipment-rental' ? 'md' : 'xl' },
    { key: 'val', header: 'Giá trị hiện hành', sortKey: 'currentValue', align: 'right', cell: r => <div className="whitespace-nowrap text-right tabular-nums">{r.isFramework ? <span className="text-ink-muted">Theo đơn hàng</span> : fmtMoney(r.currentValue, r.currencyCode)}{r.approvedVariationValue !== 0 && <p className="text-xs text-ink-muted">PS {fmtMoney(r.approvedVariationValue, r.currencyCode)}</p>}</div> },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => <LabelBadge map={contractStatus} status={r.status} dot /> },
  ];
  return (
    <>
      <PageHeader title={kind?.label ?? 'Tất cả hợp đồng'}
        subtitle={kind ? <>{kind.subtitle} <Link to="/contracts" className="whitespace-nowrap font-medium text-primary hover:underline">Xem tất cả hợp đồng</Link></>
          : 'Tổng hợp mọi loại hợp đồng: doanh thu (chủ đầu tư/tổng thầu) và chi phí (thầu phụ, cung cấp, dịch vụ, thuê thiết bị). Giá trị chỉ thay đổi qua phát sinh được duyệt.'}
        actions={<><ProcessMapButton module="contract" />{<Can perm={P.ctr.manage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>{kind ? `Tạo ${kind.label.charAt(0).toLowerCase()}${kind.label.slice(1)}` : 'Tạo hợp đồng'}</Button></Can>}</>} />
      {kind ? (
        <div className="mb-4 grid gap-3 lg:grid-cols-[1fr_auto]">
          <ul className="list-disc space-y-0.5 rounded-card border border-line bg-surface px-8 py-3 text-sm text-ink-muted" aria-label="Đặc thù loại hợp đồng">
            {kind.notes.map(n => <li key={n}>{n}</li>)}
          </ul>
          <nav aria-label="Chức năng liên quan" className="flex flex-wrap items-start gap-2 lg:max-w-md lg:justify-end">
            {kind.related.map(r => (
              <Link key={r.to} to={r.to} className="inline-flex h-9 items-center gap-1.5 rounded-md px-3 text-sm font-medium text-ink ring-1 ring-inset ring-line hover:bg-slate-50">
                <r.icon className="h-4 w-4 text-ink-muted" aria-hidden />{r.label}
              </Link>
            ))}
          </nav>
        </div>
      ) : (
        <nav aria-label="Hợp đồng theo loại" className="mb-4 flex flex-wrap gap-2">
          {contractKinds.map(k => (
            <Link key={k.key} to={k.path} className="inline-flex h-9 items-center gap-1.5 rounded-md px-3 text-sm font-medium text-ink ring-1 ring-inset ring-line hover:bg-slate-50">
              <k.icon className="h-4 w-4 text-ink-muted" aria-hidden />{k.label}
            </Link>
          ))}
        </nav>
      )}
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:flex-wrap md:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder={`Tìm theo số, tên, ${(kind?.partnerLabel ?? 'đối tác').toLowerCase()}…`} label="Tìm hợp đồng" />
          {!kind && (
            <Select aria-label="Lọc theo chiều" value={(params.direction as string) ?? ''} onChange={e => update({ direction: e.target.value })} className="md:w-40">
              <option value="">Doanh thu & chi phí</option>{Object.entries(contractDirection).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
            </Select>)}
          {typeOptions.length > 1 && (
            <Select aria-label="Lọc theo loại" value={(params.contractType as string) ?? ''} onChange={e => update({ contractType: e.target.value })} className="md:w-48">
              <option value="">Mọi loại</option>{typeOptions.map(k => <option key={k} value={k}>{contractKind[k]}</option>)}
            </Select>)}
          <Select aria-label="Lọc theo trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="md:w-44">
            <option value="">Mọi trạng thái</option>{Object.entries(contractStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select>
          {q.data && <p className="text-sm text-ink-muted md:ml-auto">{q.data.total.toLocaleString('vi-VN')} hợp đồng</p>}
        </div>
        <DataTable caption={kind ? `Danh sách ${kind.label.charAt(0).toLowerCase()}${kind.label.slice(1)}` : 'Danh sách hợp đồng'} columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/contracts/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="font-medium">{r.contractNo}</p><LabelBadge map={contractStatus} status={r.status} /></div>
              <p className="truncate text-xs text-ink-muted">{contractKind[r.contractType]} · {r.partnerName} · {r.projectCode}</p>
              <p className="mt-1 text-sm tabular-nums">{fmtMoney(r.currentValue, r.currencyCode)}</p>
            </div>
          )} />
      </Card>
      <ContractFormDialog open={open} onClose={() => setOpen(false)} types={kind?.types} onSaved={c => nav(`/contracts/${c.id}`)} />
    </>
  );
}

// ------------------------------------------------------------------ form
interface CLine { key: number; boqItemId: string; quantity: string; unitPrice: string }
interface PriceLine { key: number; materialId: number | null; label: string | null; uom: string; unitPrice: string; vatRate: string; maxQuantity: string; note: string }
interface Term { key: number; description: string; termType: string; mode: 'percent' | 'amount'; value: string; dueDays: string }
let seq = 0;

/** Values carried into a new contract from where it is started (project, won tender package). The server re-checks every one of them. */
export interface ContractPreset {
  projectLabel?: string; partnerId?: number; partnerLabel?: string; contractName?: string; originalValue?: number | null; tenderPackageId?: number;
}

export function ContractFormDialog({ open, onClose, contract, projectId, onSaved, types, preset }: { open: boolean; onClose: () => void; contract?: ContractDetail; projectId?: number; onSaved: (c: ContractDetail) => void; types?: string[]; preset?: ContractPreset }) {
  const qc = useQueryClient();
  const [f, setF] = useState({
    contractType: types?.[0] ?? 'SUBCONTRACT', projectId: null as number | null, projectLabel: null as string | null, partnerId: null as number | null, partnerLabel: null as string | null,
    contractName: '', contractNo: '', signedDate: '', effectiveDate: '', expiryDate: '', pricingType: 'LUMP_SUM', originalValue: '', vatRate: '8', advancePercent: '0',
    retentionPercent: '5', warrantyMonths: '12', note: '', isFramework: false, ceiling: '',
  });
  const [lines, setLines] = useState<CLine[]>([]);
  const [prices, setPrices] = useState<PriceLine[]>([]);
  const [terms, setTerms] = useState<Term[]>([]);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const boq = useApprovedBoqItems(open ? f.projectId : null);
  useLayoutEffect(() => {
    if (!open) return;
    setErrs({});
    if (contract) {
      const c = contract;
      setF({
        contractType: c.contractType, projectId: c.projectId, projectLabel: `${c.projectCode} – ${c.projectName}`, partnerId: c.partnerId, partnerLabel: c.partnerName,
        contractName: c.contractName, contractNo: c.contractNo, signedDate: c.signedDate ?? '', effectiveDate: c.effectiveDate ?? '', expiryDate: c.expiryDate ?? '',
        pricingType: c.pricingType, originalValue: String(c.originalValue), vatRate: String(c.vatRate), advancePercent: String(c.advancePercent),
        retentionPercent: String(c.retentionPercent), warrantyMonths: String(c.warrantyMonths), note: c.note ?? '',
        isFramework: !!c.isFramework, ceiling: c.frameworkCeiling != null ? String(c.frameworkCeiling) : '',
      });
      setPrices((c.priceItems ?? []).map(x => ({ key: ++seq, materialId: x.materialId, label: `${x.materialCode} – ${x.materialName}`, uom: x.uomCode, unitPrice: String(x.unitPrice), vatRate: String(x.vatRate), maxQuantity: x.maxQuantity != null ? String(x.maxQuantity) : '', note: x.note ?? '' })));
      setLines(c.lines.map(l => ({ key: ++seq, boqItemId: String(l.boqItemId), quantity: String(l.contractQuantity), unitPrice: String(l.unitPrice) })));
      setTerms(c.paymentTerms.map(t => ({ key: ++seq, description: t.description, termType: t.termType, mode: t.percent != null ? 'percent' : 'amount', value: String(t.percent ?? t.amount ?? ''), dueDays: t.dueDays != null ? String(t.dueDays) : '' })));
    } else {
      setF(s => ({ ...s, contractType: types?.[0] ?? s.contractType, projectId: projectId ?? null, projectLabel: preset?.projectLabel ?? null, partnerId: preset?.partnerId ?? null,
        partnerLabel: preset?.partnerLabel ?? null, contractName: preset?.contractName ?? '', contractNo: '', signedDate: '', effectiveDate: '', expiryDate: '',
        originalValue: preset?.originalValue != null ? String(preset.originalValue) : '', note: '', isFramework: false, ceiling: '' }));
      setLines([]); setPrices([]); setTerms([{ key: ++seq, description: 'Thanh toán theo khối lượng nghiệm thu', termType: 'PROGRESS', mode: 'percent', value: '95', dueDays: '30' }]);
    }
  }, [open, contract, projectId, types, preset]);
  const adjTotal = (contract?.adjustments ?? []).reduce((s, a) => s + a.amount, 0);
  const linesTotal = lines.reduce((s, l) => s + (parseNumber(l.quantity) ?? 0) * (parseNumber(l.unitPrice) ?? 0), 0);
  const fw = f.contractType === 'SUPPLY' && f.isFramework;
  const byLines = !fw && f.pricingType === 'UNIT_PRICE' && lines.length > 0;
  const fromAward = !!contract?.rfqAwardId;

  const save = async () => {
    const fe: Record<string, string> = {};
    if (!f.projectId) fe.projectId = 'Chọn dự án.';
    if (!f.partnerId) fe.partnerId = 'Chọn đối tác.';
    if (!f.contractName.trim()) fe.contractName = 'Nhập tên hợp đồng.';
    if (!fw && !byLines && parseNumber(f.originalValue) == null) fe.originalValue = 'Nhập giá trị hợp đồng.';
    if (fw && prices.length === 0) fe.priceItems = 'Thêm ít nhất một vật tư vào bảng giá.';
    prices.forEach((x, i) => { if (!x.materialId) fe[`priceItems[${i}].materialId`] = 'Chọn vật tư'; if (parseNumber(x.unitPrice) == null) fe[`priceItems[${i}].unitPrice`] = 'Nhập đơn giá'; });
    if (!fw) lines.forEach((l, i) => { if (!l.boqItemId) fe[`lines[${i}].boqItemId`] = 'Chọn hạng mục'; });
    setErrs(fe); if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      const body = {
        contractType: f.contractType, projectId: f.projectId!, partnerId: f.partnerId!, contractName: f.contractName.trim(), contractNo: f.contractNo.trim() || null,
        signedDate: f.signedDate || null, effectiveDate: f.effectiveDate || null, expiryDate: f.expiryDate || null, currencyCode: contract?.currencyCode ?? 'VND',
        originalValue: fw ? 0 : byLines ? linesTotal : parseNumber(f.originalValue) ?? 0, vatRate: parseNumber(f.vatRate) ?? 0, advancePercent: parseNumber(f.advancePercent) ?? 0,
        retentionPercent: parseNumber(f.retentionPercent) ?? 0, warrantyMonths: parseNumber(f.warrantyMonths) ?? 0, pricingType: fw ? 'UNIT_PRICE' : f.pricingType,
        boqId: fw ? null : contract?.boqId ?? null, rfqAwardId: contract?.rfqAwardId ?? null, workPackageId: contract?.workPackageId ?? null, tenderPackageId: contract?.tenderPackageId ?? preset?.tenderPackageId ?? null,
        ownerUserId: contract?.ownerUserId ?? null, note: f.note.trim() || null, rowVersion: contract?.rowVersion ?? null,
        isFramework: fw, frameworkCeiling: fw ? parseNumber(f.ceiling) : null,
        priceItems: fw ? prices.map(x => ({ materialId: x.materialId!, unitPrice: parseNumber(x.unitPrice) ?? 0, vatRate: parseNumber(x.vatRate) ?? 0, maxQuantity: parseNumber(x.maxQuantity), note: x.note.trim() || null })) : null,
        lines: fw ? [] : lines.map(l => ({ boqItemId: Number(l.boqItemId), quantity: parseNumber(l.quantity) ?? 0, unitPrice: parseNumber(l.unitPrice) ?? 0 })),
        paymentTerms: terms.map(t => ({
          description: t.description.trim(), termType: t.termType, percent: t.mode === 'percent' ? parseNumber(t.value) : null, amount: t.mode === 'amount' ? parseNumber(t.value) : null,
          dueDays: t.dueDays ? parseNumber(t.dueDays) : null, plannedDate: null,
        })),
      };
      const saved = contract ? await contractApi.update(contract.id, body) : await contractApi.create(body);
      qc.invalidateQueries({ queryKey: ['contracts'] }); toast.success(contract ? 'Đã cập nhật hợp đồng.' : `Đã tạo ${saved.contractNo}.`); onSaved(saved); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  const set = (patch: Partial<typeof f>) => setF(s => ({ ...s, ...patch }));
  return (
    <Modal open={open} onClose={onClose} size="xl" title={contract ? `Sửa ${contract.contractNo}` : 'Tạo hợp đồng'}
      description="Hợp đồng được duyệt theo quy trình CONTRACT; giá trị ghi vào sổ cam kết của dự án (doanh thu hoặc chi phí) khi được duyệt."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu nháp</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      {!contract && preset?.tenderPackageId && <Alert tone="info" className="mb-3">Hợp đồng ký cho gói thầu đã trúng: bên ký là bên mời thầu, giá trị gợi ý theo giá dự thầu đã duyệt.</Alert>}
      <div className="grid gap-4 sm:grid-cols-6">
        <Field label="Loại hợp đồng" required className="sm:col-span-2" error={errs.contractType}>
          <Select value={f.contractType} disabled={!!contract} onChange={e => set({ contractType: e.target.value, partnerId: null, partnerLabel: null })}>{Object.entries(contractKind).filter(([k]) => !types || !!contract || types.includes(k)).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>
        </Field>
        <Field label="Dự án" required className="sm:col-span-4" error={errs.projectId}>
          {contract ? <Input value={f.projectLabel ?? ''} disabled /> : <ProjectPicker openOnly value={f.projectId} valueLabel={f.projectLabel} onChange={(id, l) => set({ projectId: id, projectLabel: l })} />}
        </Field>
        <Field label="Đối tác" required className="sm:col-span-3" error={errs.partnerId}>
          {fromAward || (!contract && preset?.tenderPackageId) ? <Input value={f.partnerLabel ?? ''} disabled /> : <PartnerPicker role={partnerRoleFor(f.contractType)} value={f.partnerId} valueLabel={f.partnerLabel} onChange={(id, l) => set({ partnerId: id, partnerLabel: l })} />}
        </Field>
        <Field label="Số hợp đồng" className="sm:col-span-3" error={errs.contractNo} hint="Bỏ trống để hệ thống cấp số"><Input value={f.contractNo} onChange={e => set({ contractNo: e.target.value })} maxLength={50} /></Field>
        <Field label="Tên hợp đồng" required className="sm:col-span-6" error={errs.contractName}><Input value={f.contractName} onChange={e => set({ contractName: e.target.value })} maxLength={255} /></Field>
        <Field label="Ngày ký" className="sm:col-span-2" error={errs.signedDate} hint="Bắt buộc khi trình duyệt"><Input type="date" value={f.signedDate} onChange={e => set({ signedDate: e.target.value })} /></Field>
        <Field label="Hiệu lực từ" className="sm:col-span-2" error={errs.effectiveDate}><Input type="date" value={f.effectiveDate} onChange={e => set({ effectiveDate: e.target.value })} /></Field>
        <Field label="Hết hạn" className="sm:col-span-2" error={errs.expiryDate}><Input type="date" value={f.expiryDate} onChange={e => set({ expiryDate: e.target.value })} /></Field>
        {f.contractType === 'SUPPLY' && (
          <div className="sm:col-span-6">
            <label className="flex items-start gap-2 text-sm">
              <input type="checkbox" className="mt-0.5 h-4 w-4" checked={f.isFramework} disabled={!!contract} onChange={e => set({ isFramework: e.target.checked })} />
              <span><span className="font-medium">Hợp đồng nguyên tắc (khung giá)</span><span className="block text-ink-muted">Ký bảng đơn giá trước; mỗi lần mua lập đơn hàng tham chiếu hợp đồng và lấy đúng giá đã ký. Hợp đồng không có giá trị riêng – chi phí cam kết ghi theo từng đơn hàng.</span></span>
            </label>
          </div>
        )}
        {fw ? (
          <Field label="Hạn mức giá trị (chưa VAT)" className="sm:col-span-4" error={errs.frameworkCeiling} hint="Tổng các đơn hàng theo hợp đồng không vượt hạn mức. Bỏ trống nếu không giới hạn.">
            <Input inputMode="decimal" value={f.ceiling} onChange={e => set({ ceiling: e.target.value })} />
          </Field>
        ) : <>
        <Field label="Hình thức giá" className="sm:col-span-2" error={errs.pricingType}><Select value={f.pricingType} onChange={e => set({ pricingType: e.target.value })}>{Object.entries(pricingType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Giá trị (chưa VAT)" required={!byLines} className="sm:col-span-2" error={errs.originalValue} hint={byLines ? (contract?.adjustments?.length ? 'Tính từ các dòng đơn giá + dòng điều chỉnh theo báo giá' : 'Tính từ các dòng đơn giá') : contract?.adjustments?.length ? 'Đã gồm dòng điều chỉnh theo báo giá (chiết khấu / chi phí)' : undefined}>
          <Input inputMode="decimal" value={byLines ? String(linesTotal + adjTotal) : f.originalValue} disabled={byLines} onChange={e => set({ originalValue: e.target.value })} />
        </Field>
        </>}
        <Field label="VAT (%)" className="sm:col-span-2" error={errs.vatRate}><Input inputMode="decimal" value={f.vatRate} onChange={e => set({ vatRate: e.target.value })} /></Field>
        <Field label="Tạm ứng (%)" className="sm:col-span-2" error={errs.advancePercent}><Input inputMode="decimal" value={f.advancePercent} onChange={e => set({ advancePercent: e.target.value })} /></Field>
        <Field label="Giữ lại bảo hành (%)" className="sm:col-span-2" error={errs.retentionPercent}><Input inputMode="decimal" value={f.retentionPercent} onChange={e => set({ retentionPercent: e.target.value })} /></Field>
        <Field label="Bảo hành (tháng)" className="sm:col-span-2" error={errs.warrantyMonths}><Input inputMode="numeric" value={f.warrantyMonths} onChange={e => set({ warrantyMonths: e.target.value })} /></Field>
      </div>

      {fw ? (
        <section className="mt-5">
          <div className="mb-2 flex items-center justify-between"><h3 className="text-sm font-semibold">Bảng đơn giá ({prices.length})</h3>
            <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setPrices(ps => [...ps, { key: ++seq, materialId: null, label: null, uom: '', unitPrice: '', vatRate: f.vatRate, maxQuantity: '', note: '' }])}>Thêm vật tư</Button></div>
          {errs.priceItems && <Alert tone="danger" className="mb-2">{errs.priceItems}</Alert>}
          {prices.length === 0 ? <p className="text-sm text-ink-muted">Chưa có vật tư. Mỗi vật tư một đơn giá; khối lượng tối đa (nếu có) giới hạn tổng đặt hàng theo hợp đồng.</p> : (
            <ol className="space-y-2">{prices.map((x, i) => {
              const upd = (p: Partial<PriceLine>) => setPrices(ps => ps.map(y => (y.key === x.key ? { ...y, ...p } : y)));
              return (
                <li key={x.key} className="grid gap-2 rounded-lg border border-line p-2 sm:grid-cols-12">
                  <Field label={`Vật tư ${i + 1}`} className="sm:col-span-4" error={errs[`priceItems[${i}].materialId`]}>
                    <MaterialPicker value={x.materialId} valueLabel={x.label} onChange={(id, l, it) => upd({ materialId: id, label: l, uom: (it?.extra as { baseUomCode?: string } | undefined)?.baseUomCode ?? '' })} />
                  </Field>
                  <Field label={`Đơn giá${x.uom ? ` / ${x.uom}` : ''}`} className="sm:col-span-2" error={errs[`priceItems[${i}].unitPrice`]}><Input inputMode="decimal" value={x.unitPrice} onChange={e => upd({ unitPrice: e.target.value })} /></Field>
                  <Field label="VAT (%)" className="sm:col-span-1" error={errs[`priceItems[${i}].vatRate`]}><Input inputMode="decimal" value={x.vatRate} onChange={e => upd({ vatRate: e.target.value })} /></Field>
                  <Field label="KL tối đa" className="sm:col-span-2" error={errs[`priceItems[${i}].maxQuantity`]}><Input inputMode="decimal" value={x.maxQuantity} onChange={e => upd({ maxQuantity: e.target.value })} /></Field>
                  <Field label="Ghi chú" className="sm:col-span-2" error={errs[`priceItems[${i}].note`]}><Input value={x.note} maxLength={500} onChange={e => upd({ note: e.target.value })} /></Field>
                  <div className="flex items-end sm:col-span-1"><IconButton label={`Xóa vật tư ${i + 1}`} onClick={() => setPrices(ps => ps.filter(y => y.key !== x.key))}><Trash2 className="h-4 w-4" /></IconButton></div>
                </li>);
            })}</ol>
          )}
        </section>
      ) : (
      <section className="mt-5">
        <div className="mb-2 flex items-center justify-between"><h3 className="text-sm font-semibold">Hạng mục theo BOQ đã duyệt ({lines.length})</h3>
          <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} disabled={!f.projectId} onClick={() => setLines(ls => [...ls, { key: ++seq, boqItemId: '', quantity: '', unitPrice: '' }])}>Thêm hạng mục</Button></div>
        {errs.lines && <Alert tone="danger" className="mb-2">{errs.lines}</Alert>}
        {lines.length === 0 ? <p className="text-sm text-ink-muted">Không bắt buộc với hợp đồng trọn gói. Hợp đồng đơn giá nên có hạng mục để theo dõi khối lượng và nghiệm thu.</p> : (
          <ol className="space-y-2">{lines.map((l, i) => (
            <li key={l.key} className="grid gap-2 rounded-lg border border-line p-2 sm:grid-cols-12">
              <Field label={`Hạng mục ${i + 1}`} className="sm:col-span-6" error={errs[`lines[${i}].boqItemId`]}>
                <Select value={l.boqItemId} onChange={e => {
                  const b = boq.data?.find(x => x.id === Number(e.target.value));
                  setLines(ls => ls.map(x => (x.key === l.key ? { ...x, boqItemId: e.target.value, quantity: x.quantity || (b ? String(b.quantity) : ''), unitPrice: x.unitPrice || (b ? String(b.unitPrice) : '') } : x)));
                }}><option value="">— Chọn —</option>{boq.data?.map(b => <option key={b.id} value={b.id}>{b.itemNo} {b.description} ({b.uomCode ?? '—'})</option>)}</Select>
              </Field>
              <Field label="Khối lượng" className="sm:col-span-2" error={errs[`lines[${i}].quantity`]}><Input inputMode="decimal" value={l.quantity} onChange={e => setLines(ls => ls.map(x => (x.key === l.key ? { ...x, quantity: e.target.value } : x)))} /></Field>
              <Field label="Đơn giá" className="sm:col-span-3" error={errs[`lines[${i}].unitPrice`]}><Input inputMode="decimal" value={l.unitPrice} onChange={e => setLines(ls => ls.map(x => (x.key === l.key ? { ...x, unitPrice: e.target.value } : x)))} /></Field>
              <div className="flex items-end sm:col-span-1"><IconButton label={`Xóa hạng mục ${i + 1}`} onClick={() => setLines(ls => ls.filter(x => x.key !== l.key))}><Trash2 className="h-4 w-4" /></IconButton></div>
            </li>))}</ol>
        )}
      </section>
      )}

      <section className="mt-5">
        <div className="mb-2 flex items-center justify-between"><h3 className="text-sm font-semibold">Đợt thanh toán ({terms.length})</h3>
          <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setTerms(ts => [...ts, { key: ++seq, description: '', termType: 'PROGRESS', mode: 'percent', value: '', dueDays: '30' }])}>Thêm đợt</Button></div>
        {errs.paymentTerms && <Alert tone="danger" className="mb-2">{errs.paymentTerms}</Alert>}
        <ol className="space-y-2">{terms.map((t, i) => {
          const upd = (p: Partial<Term>) => setTerms(ts => ts.map(x => (x.key === t.key ? { ...x, ...p } : x)));
          return (
            <li key={t.key} className="grid gap-2 rounded-lg border border-line p-2 sm:grid-cols-12">
              <Field label={`Đợt ${i + 1}`} className="sm:col-span-4" error={errs[`paymentTerms[${i}].description`]}><Input value={t.description} onChange={e => upd({ description: e.target.value })} /></Field>
              <Field label="Loại" className="sm:col-span-2"><Select value={t.termType} onChange={e => upd({ termType: e.target.value })}>{Object.entries(termType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
              <Field label="Tính theo" className="sm:col-span-2"><Select value={t.mode} onChange={e => upd({ mode: e.target.value as Term['mode'] })}><option value="percent">% giá trị</option><option value="amount">Số tiền</option></Select></Field>
              <Field label={t.mode === 'percent' ? '%' : 'Số tiền'} className="sm:col-span-2" error={errs[`paymentTerms[${i}].percent`] ?? errs[`paymentTerms[${i}].amount`]}><Input inputMode="decimal" value={t.value} onChange={e => upd({ value: e.target.value })} /></Field>
              <Field label="Hạn (ngày)" className="sm:col-span-1"><Input inputMode="numeric" value={t.dueDays} onChange={e => upd({ dueDays: e.target.value })} /></Field>
              <div className="flex items-end sm:col-span-1"><IconButton label={`Xóa đợt ${i + 1}`} onClick={() => setTerms(ts => ts.filter(x => x.key !== t.key))}><Trash2 className="h-4 w-4" /></IconButton></div>
            </li>);
        })}</ol>
      </section>
      <Field label="Ghi chú" className="mt-4"><Textarea value={f.note} onChange={e => set({ note: e.target.value })} /></Field>
    </Modal>
  );
}

/** Draft contract from an approved award (subcontract / supply / service). Used from the RFQ page. */
export function ContractFromAwardDialog({ awardId, open, onClose }: { awardId: number; open: boolean; onClose: () => void }) {
  const nav = useNavigate();
  const [f, setF] = useState({ contractName: '', contractNo: '', signedDate: '', effectiveDate: '', expiryDate: '' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const save = async () => {
    setBusy(true); setErrs({});
    try {
      const c = await contractApi.fromAward(awardId, { contractName: f.contractName.trim() || null, contractNo: f.contractNo.trim() || null, signedDate: f.signedDate || null, effectiveDate: f.effectiveDate || null, expiryDate: f.expiryDate || null });
      toast.success(`Đã tạo ${c.contractNo} (nháp).`); nav(`/contracts/${c.id}`);
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="md" title="Lập hợp đồng từ kết quả chọn" description="Hạng mục gắn BOQ được chuyển sang theo đơn giá trúng; nếu không, hợp đồng trọn gói theo giá trị trúng (chưa VAT). Một kết quả chỉ được lập hợp đồng hoặc đơn mua, không cả hai."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Tạo hợp đồng nháp</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Tên hợp đồng" className="sm:col-span-2" hint="Bỏ trống: “Hợp đồng theo <số RFQ>”"><Input value={f.contractName} onChange={e => setF({ ...f, contractName: e.target.value })} /></Field>
        <Field label="Số hợp đồng" error={errs.contractNo}><Input value={f.contractNo} onChange={e => setF({ ...f, contractNo: e.target.value })} /></Field>
        <Field label="Ngày ký" error={errs.signedDate}><Input type="date" value={f.signedDate} onChange={e => setF({ ...f, signedDate: e.target.value })} /></Field>
        <Field label="Hiệu lực từ" error={errs.effectiveDate}><Input type="date" value={f.effectiveDate} onChange={e => setF({ ...f, effectiveDate: e.target.value })} /></Field>
        <Field label="Hết hạn" error={errs.expiryDate}><Input type="date" value={f.expiryDate} onChange={e => setF({ ...f, expiryDate: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

// ------------------------------------------------------------------ variations
interface VLine { key: number; boqItemId: string; description: string; uomId: string; quantity: string; unitPrice: string }

function VariationFormDialog({ contract, variation, open, onClose, onSaved }: { contract: ContractDetail; variation?: VariationDetail; open: boolean; onClose: () => void; onSaved: (v: VariationDetail) => void }) {
  const cat = useQuery({ queryKey: ['material-catalog'], queryFn: materialApi.catalog, staleTime: 300_000, enabled: open });
  const [f, setF] = useState({ title: '', variationType: 'ADDITION', reason: '', timeImpactDays: '0' });
  const [lines, setLines] = useState<VLine[]>([]);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  // a contract with a bill of quantities takes new items only from the project's approved BOQ (they become contract lines on approval);
  // free-text items are for lump-sum contracts, accepted by value
  const byLines = contract.lines.length > 0;
  const boq = useApprovedBoqItems(open && byLines ? contract.projectId : null);
  const onContract = new Set(contract.lines.map(cl => cl.boqItemId));
  const newItems = (boq.data ?? []).filter(b => !onContract.has(b.id));
  useLayoutEffect(() => {
    if (!open) return;
    setErrs({});
    if (variation) {
      setF({ title: variation.title, variationType: variation.variationType, reason: variation.reason ?? '', timeImpactDays: String(variation.timeImpactDays) });
      setLines(variation.lines.map(l => ({ key: ++seq, boqItemId: l.boqItemId ? String(l.boqItemId) : '', description: l.description, uomId: l.uomId ? String(l.uomId) : '', quantity: String(l.quantity), unitPrice: String(l.unitPrice) })));
    } else { setF({ title: '', variationType: 'ADDITION', reason: '', timeImpactDays: '0' }); setLines([{ key: ++seq, boqItemId: '', description: '', uomId: '', quantity: '', unitPrice: '' }]); }
  }, [open, variation]);
  const total = lines.reduce((s, l) => s + (parseNumber(l.quantity) ?? 0) * (parseNumber(l.unitPrice) ?? 0), 0);
  const save = async () => {
    setBusy(true); setErrs({});
    try {
      const body = {
        title: f.title.trim(), variationType: f.variationType, reason: f.reason.trim() || null, timeImpactDays: parseNumber(f.timeImpactDays) ?? 0, rowVersion: variation?.rowVersion ?? null,
        lines: lines.map(l => ({ boqItemId: l.boqItemId ? Number(l.boqItemId) : null, description: l.description.trim() || null, uomId: l.uomId ? Number(l.uomId) : null, quantity: parseNumber(l.quantity) ?? 0, unitPrice: parseNumber(l.unitPrice) ?? 0 })),
      };
      const saved = variation ? await contractApi.updateVariation(variation.id, body) : await contractApi.createVariation(contract.id, body);
      toast.success(variation ? 'Đã cập nhật phát sinh.' : `Đã tạo phát sinh ${saved.variationNo}.`); onSaved(saved); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="xl" title={variation ? `Sửa phát sinh ${variation.variationNo}` : `Lập phát sinh – HĐ ${contract.contractNo}`}
      description={byLines
        ? 'Khối lượng âm là cắt giảm. Hạng mục mới chọn trong BOQ đã duyệt của dự án và thành dòng hợp đồng khi được duyệt, để nghiệm thu và thanh toán được.'
        : 'Khối lượng âm là cắt giảm. Hợp đồng trọn gói: dòng mới điều chỉnh giá trị hợp đồng.'}
      footer={<><span className="mr-auto text-sm text-ink-muted">Giá trị phát sinh: <b className="tabular-nums text-ink">{fmtMoney(total, contract.currencyCode)}</b></span><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu nháp</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-6">
        <Field label="Tiêu đề" required className="sm:col-span-4" error={errs.title}><Input value={f.title} onChange={e => setF({ ...f, title: e.target.value })} /></Field>
        <Field label="Loại" className="sm:col-span-1" error={errs.variationType}><Select value={f.variationType} onChange={e => setF({ ...f, variationType: e.target.value })}>{Object.entries(variationType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Ảnh hưởng tiến độ (ngày)" className="sm:col-span-1" error={errs.timeImpactDays}><Input inputMode="numeric" value={f.timeImpactDays} onChange={e => setF({ ...f, timeImpactDays: e.target.value })} /></Field>
        <Field label="Lý do / căn cứ" className="sm:col-span-6" error={errs.reason}><Textarea value={f.reason} onChange={e => setF({ ...f, reason: e.target.value })} /></Field>
      </div>
      <div className="mb-2 mt-4 flex items-center justify-between"><h3 className="text-sm font-semibold">Dòng phát sinh</h3>
        <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setLines(ls => [...ls, { key: ++seq, boqItemId: '', description: '', uomId: '', quantity: '', unitPrice: '' }])}>Thêm dòng</Button></div>
      {errs.lines && <Alert tone="danger" className="mb-2">{errs.lines}</Alert>}
      <ol className="space-y-2">{lines.map((l, i) => {
        const upd = (p: Partial<VLine>) => setLines(ls => ls.map(x => (x.key === l.key ? { ...x, ...p } : x)));
        return (
          <li key={l.key} className="grid gap-2 rounded-lg border border-line p-2 sm:grid-cols-12">
            <Field label={`Dòng ${i + 1} – hạng mục`} className="sm:col-span-4" error={errs[`lines[${i}].boqItemId`]}>
              <Select value={l.boqItemId} onChange={e => {
                const id = Number(e.target.value);
                // an item already on the contract keeps the contract unit price (VARIATION_PRICE_MISMATCH); a new BOQ item starts from the estimate price
                const onLine = contract.lines.find(x => x.boqItemId === id)?.unitPrice;
                const price = onLine ?? newItems.find(x => x.id === id)?.unitPrice;
                upd({ boqItemId: e.target.value, unitPrice: onLine != null ? String(onLine) : l.unitPrice || (price != null ? String(price) : '') });
              }}>
                <option value="">{byLines ? '— Chọn —' : '— Hạng mục mới —'}</option>
                {byLines && <optgroup label="Hạng mục của hợp đồng">{contract.lines.map(cl => <option key={cl.boqItemId} value={cl.boqItemId}>{cl.itemNo} {cl.description}</option>)}</optgroup>}
                {byLines && newItems.length > 0 && <optgroup label="Hạng mục BOQ chưa có trong hợp đồng">{newItems.map(b => <option key={b.id} value={b.id}>{b.itemNo} {b.description} ({b.uomCode ?? '—'})</option>)}</optgroup>}
              </Select>
            </Field>
            <Field label="Nội dung" className="sm:col-span-4" error={errs[`lines[${i}].description`]}><Input value={l.description} onChange={e => upd({ description: e.target.value })} placeholder={l.boqItemId ? 'Theo hạng mục' : 'Bắt buộc'} /></Field>
            <Field label="ĐVT" className="sm:col-span-1"><Select value={l.uomId} disabled={!!l.boqItemId} onChange={e => upd({ uomId: e.target.value })}><option value="">—</option>{cat.data?.uoms.map(u => <option key={u.id} value={u.id}>{u.uomCode}</option>)}</Select></Field>
            <Field label="KL (±)" className="sm:col-span-1" error={errs[`lines[${i}].quantity`]}><Input inputMode="decimal" value={l.quantity} onChange={e => upd({ quantity: e.target.value })} /></Field>
            <Field label="Đơn giá" className="sm:col-span-1" error={errs[`lines[${i}].unitPrice`]}><Input inputMode="decimal" value={l.unitPrice} onChange={e => upd({ unitPrice: e.target.value })} /></Field>
            <div className="flex items-end sm:col-span-1"><IconButton label={`Xóa dòng ${i + 1}`} disabled={lines.length === 1} onClick={() => setLines(ls => ls.filter(x => x.key !== l.key))}><Trash2 className="h-4 w-4" /></IconButton></div>
          </li>);
      })}</ol>
    </Modal>
  );
}

function VariationView({ v, contract, onChanged }: { v: VariationDetail; contract?: ContractDetail; onChanged: (v: VariationDetail) => void }) {
  const canManage = useCan(P.ctr.manage);
  const [dlg, setDlg] = useState<null | 'edit' | 'submit' | 'cancel'>(null);
  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title={`${v.variationNo} – ${v.title}`} subtitle={`${variationType[v.variationType]} · ảnh hưởng tiến độ ${v.timeImpactDays} ngày`}
          actions={<>
            <LabelBadge map={variationStatus} status={v.status} />
            {canManage && v.status === 'DRAFT' && <>
              {contract && <Button size="sm" variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setDlg('edit')}>Sửa</Button>}
              <Button size="sm" icon={<Send className="h-4 w-4" />} onClick={() => setDlg('submit')}>Trình duyệt</Button>
              <Button size="sm" variant="ghost" icon={<Ban className="h-4 w-4" />} onClick={() => setDlg('cancel')}>Hủy</Button></>}
          </>} />
        <CardBody className="space-y-3">
          <dl className="grid gap-4 sm:grid-cols-3"><Info label="Giá trị đề xuất"><span className="tabular-nums">{fmtMoney(v.proposedAmount)}</span></Info><Info label="Giá trị duyệt"><span className="tabular-nums">{v.approvedAmount != null ? fmtMoney(v.approvedAmount) : '—'}</span></Info><Info label="Hợp đồng"><Link to={`/contracts/${v.contractId}`} className="text-primary hover:underline">{v.contractNo}</Link></Info></dl>
          {v.reason && <p className="whitespace-pre-line text-sm">{v.reason}</p>}
        </CardBody>
        <div className="overflow-x-auto"><table className="w-full text-left text-sm">
          <caption className="sr-only">Dòng phát sinh</caption>
          <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-4 py-2">Hạng mục</th><th className="px-4 py-2">Nội dung</th><th className="px-4 py-2 text-right">Khối lượng</th><th className="px-4 py-2 text-right">Đơn giá</th><th className="px-4 py-2 text-right">Thành tiền</th></tr></thead>
          <tbody className="divide-y divide-line">{v.lines.map(l => (
            <tr key={l.id}><td className="px-4 py-2">{l.itemNo ?? <Badge tone="info">Mới</Badge>}</td><td className="px-4 py-2">{l.description}</td>
              <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtNumber(l.quantity)} {l.uomCode}</td><td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtMoney(l.unitPrice)}</td>
              <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtMoney(l.amount)}</td></tr>))}</tbody>
        </table></div>
      </Card>
      <ApprovalCard type="VARIATION" id={v.id} title="Phê duyệt phát sinh" />
      {contract && <VariationFormDialog contract={contract} variation={v} open={dlg === 'edit'} onClose={() => setDlg(null)} onSaved={onChanged} />}
      <ConfirmDialog open={dlg === 'submit'} onClose={() => setDlg(null)} title="Trình duyệt phát sinh" confirmLabel="Trình duyệt"
        message="Khi được duyệt: giá trị hợp đồng, khối lượng hạng mục và ngày hết hạn được điều chỉnh, phụ lục được ghi nhận và chênh lệch ghi vào sổ cam kết."
        onConfirm={async () => { onChanged(await contractApi.submitVariation(v.id)); toast.success('Đã trình duyệt phát sinh.'); }} />
      <ConfirmDialog open={dlg === 'cancel'} onClose={() => setDlg(null)} title="Hủy phát sinh" confirmLabel="Hủy phát sinh" tone="danger" message="Phát sinh nháp được chuyển sang Đã hủy (không xóa)."
        onConfirm={async () => { onChanged(await contractApi.cancelVariation(v.id)); toast.success('Đã hủy phát sinh.'); }} />
    </div>
  );
}

/** Stand-alone variation page (link target of approval tasks). */
export function VariationPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['variation', id], queryFn: () => contractApi.variation(id) });
  useCrumb(`/variations/${id}`, q.data ? `${q.data.contractNo}/${q.data.variationNo}` : undefined);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  return (
    <>
      <PageHeader title={`Phát sinh ${q.data.variationNo}`} subtitle={<>Hợp đồng <Link to={`/contracts/${q.data.contractId}?tab=variations`} className="font-medium text-primary hover:underline">{q.data.contractNo} – {q.data.contractName}</Link></>} />
      <VariationView v={q.data} onChanged={v => { qc.setQueryData(['variation', id], v); qc.invalidateQueries({ queryKey: ['contract', v.contractId] }); }} />
    </>
  );
}

// ------------------------------------------------------------------ guarantees
function GuaranteeDialog({ contract, open, onClose, onSaved }: { contract: ContractDetail; open: boolean; onClose: () => void; onSaved: (c: ContractDetail) => void }) {
  const [f, setF] = useState({ guaranteeType: 'PERFORMANCE', issuingBank: '', guaranteeNo: '', amount: '', issueDate: '', expiryDate: '' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const save = async () => {
    setBusy(true); setErrs({});
    try {
      onSaved(await contractApi.addGuarantee(contract.id, { ...f, issuingBank: f.issuingBank.trim(), guaranteeNo: f.guaranteeNo.trim(), amount: parseNumber(f.amount) ?? 0 }));
      toast.success('Đã thêm bảo lãnh.'); onClose(); setF({ guaranteeType: 'PERFORMANCE', issuingBank: '', guaranteeNo: '', amount: '', issueDate: '', expiryDate: '' });
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="md" title="Thêm bảo lãnh" footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Loại" error={errs.guaranteeType}><Select value={f.guaranteeType} onChange={e => setF({ ...f, guaranteeType: e.target.value })}>{Object.entries(guaranteeType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Giá trị" required error={errs.amount}><Input inputMode="decimal" value={f.amount} onChange={e => setF({ ...f, amount: e.target.value })} /></Field>
        <Field label="Ngân hàng phát hành" required error={errs.issuingBank}><Input value={f.issuingBank} onChange={e => setF({ ...f, issuingBank: e.target.value })} /></Field>
        <Field label="Số bảo lãnh" required error={errs.guaranteeNo}><Input value={f.guaranteeNo} onChange={e => setF({ ...f, guaranteeNo: e.target.value })} /></Field>
        <Field label="Ngày phát hành" required error={errs.issueDate}><Input type="date" value={f.issueDate} onChange={e => setF({ ...f, issueDate: e.target.value })} /></Field>
        <Field label="Ngày hết hạn" required error={errs.expiryDate}><Input type="date" value={f.expiryDate} onChange={e => setF({ ...f, expiryDate: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

// ------------------------------------------------------------------ detail
export function ContractDetailPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const [sp, setSp] = useSearchParams();
  const tab = sp.get('tab') ?? 'lines';
  const q = useQuery({ queryKey: ['contract', id], queryFn: () => contractApi.get(id) });
  const canManage = useCan(P.ctr.manage);
  const canApprove = useCan(P.ctr.approve);
  const [dlg, setDlg] = useState<null | 'edit' | 'submit' | 'variation' | 'guarantee' | 'priceAppendix'>(null);
  const [statusTo, setStatusTo] = useState<string | null>(null);
  const [release, setRelease] = useState<number | null>(null);
  const [openVar, setOpenVar] = useState<number | null>(null);
  const variation = useQuery({ queryKey: ['variation', openVar], queryFn: () => contractApi.variation(openVar!), enabled: openVar != null });
  const openApx = sp.get('appendix') ? Number(sp.get('appendix')) : null;
  const setOpenApx = (aid: number | null) => setSp(s => { if (aid) { s.set('appendix', String(aid)); s.set('tab', 'appendices'); } else s.delete('appendix'); return s; }, { replace: true });
  const priceApx = useQuery({ queryKey: ['price-appendix', openApx], queryFn: () => contractApi.priceAppendix(openApx!), enabled: openApx != null });
  useCrumb(`/contracts/${id}`, q.data?.contractNo);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const c = q.data;
  const kind = kindOfContract(c.contractType);
  const set = (d: ContractDetail) => { qc.setQueryData(['contract', id], d); for (const k of ['contracts', 'wf-doc', 'cost-summary', 'ledger']) qc.invalidateQueries({ queryKey: [k] }); };
  const reload = () => { qc.invalidateQueries({ queryKey: ['contract', id] }); qc.invalidateQueries({ queryKey: ['wf-doc'] }); };
  const transitions = (contractTransitions[c.status] ?? []).filter(s => s !== 'TERMINATED' || canApprove);
  const inForce = ['ACTIVE', 'SUSPENDED', 'COMPLETED', 'LIQUIDATED'].includes(c.status);
  const fw = !!c.isFramework;
  return (
    <>
      <PageHeader title={c.contractName}
        meta={<><Badge>{c.contractNo}</Badge>{fw && <Badge tone="info">HĐ nguyên tắc</Badge>}<LabelBadge map={contractStatus} status={c.status} dot /><Badge tone={c.direction === 'REVENUE' ? 'success' : 'neutral'}>{contractKind[c.contractType]} · {contractDirection[c.direction]}</Badge></>}
        subtitle={<>{kind && <><Link to={kind.path} className="font-medium text-primary hover:underline">{kind.label}</Link> · </>}{kind?.partnerLabel ?? 'Đối tác'} <span className="font-medium">{c.partnerName}</span>{c.partnerTaxCode && ` (MST ${c.partnerTaxCode})`} · Dự án <Link to={`/projects/${c.projectId}`} className="font-medium text-primary hover:underline">{c.projectCode}</Link></>}
        actions={<><DocumentTraceButton type="CONTRACT" id={id} />{canManage && <>
          {c.status === 'DRAFT' && <><Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setDlg('edit')}>Sửa</Button><Button icon={<Send className="h-4 w-4" />} onClick={() => setDlg('submit')}>Trình duyệt</Button></>}
          {c.status === 'ACTIVE' && !fw && <Button icon={<FilePlus2 className="h-4 w-4" />} onClick={() => setDlg('variation')}>Lập phát sinh</Button>}
          {c.status === 'ACTIVE' && fw && <Button icon={<FilePlus2 className="h-4 w-4" />} onClick={() => setDlg('priceAppendix')}>Lập phụ lục giá</Button>}
          {transitions.length > 0 && (
            <Select aria-label="Chuyển trạng thái hợp đồng" value="" onChange={e => e.target.value && setStatusTo(e.target.value)} className="w-auto">
              <option value="">Chuyển trạng thái…</option>{transitions.map(s => <option key={s} value={s}>{contractStatus[s]?.label ?? s}</option>)}
            </Select>)}
        </>}</>} />
      {fw && (
        <Alert tone="info" className="mb-4">
          Hợp đồng nguyên tắc không ghi sổ cam kết; chi phí được ghi theo từng đơn hàng tham chiếu hợp đồng (mở phiếu yêu cầu vật tư đã duyệt → Lập đơn mua → chọn hợp đồng này). Đã đặt {fmtMoney(c.frameworkOrdered ?? 0, c.currencyCode)}
          {c.frameworkCeiling != null && <> / hạn mức {fmtMoney(c.frameworkCeiling, c.currencyCode)} (còn {fmtMoney(c.frameworkCeiling - (c.frameworkOrdered ?? 0), c.currencyCode)})</>}.
        </Alert>)}
      {!fw && inForce && c.status !== 'TERMINATED' && (
        <Alert tone={c.ledgerCommitted === c.currentValue ? 'success' : 'danger'} className="mb-4">
          Sổ cam kết {c.direction === 'REVENUE' ? 'doanh thu' : 'chi phí'}: {fmtMoney(c.ledgerCommitted, c.currencyCode)} {c.ledgerCommitted === c.currentValue ? '— khớp giá trị hiện hành.' : `— KHÔNG khớp giá trị hiện hành ${fmtMoney(c.currentValue, c.currencyCode)}.`}
        </Alert>)}
      <Card className="mb-4"><CardBody>
        <dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <Info label="Giá trị gốc (chưa VAT)"><span className="tabular-nums">{fmtMoney(c.originalValue, c.currencyCode)}</span></Info>
          <Info label="Phát sinh đã duyệt"><span className="tabular-nums">{fmtMoney(c.approvedVariationValue, c.currencyCode)}</span></Info>
          <Info label="Giá trị hiện hành"><span className="tabular-nums">{fmtMoney(c.currentValue, c.currencyCode)}</span></Info>
          <Info label="Hình thức giá">{pricingType[c.pricingType] ?? c.pricingType}</Info>
          <Info label="Ngày ký">{fmtDate(c.signedDate)}</Info>
          <Info label="Hiệu lực">{fmtDate(c.effectiveDate)} – {fmtDate(c.expiryDate)}</Info>
          <Info label="VAT / tạm ứng / giữ lại">{c.vatRate}% / {c.advancePercent}% / {c.retentionPercent}%</Info>
          <Info label="Bảo hành">{c.warrantyMonths} tháng</Info>
          <Info label="Nguồn">{c.rfqNo ? <>Báo giá {c.rfqNo}</> : c.tenderPackageCode ? <>Gói thầu {c.tenderPackageCode}</> : 'Lập trực tiếp'}</Info>
          <Info label="Gói thầu phụ">{c.workPackageId ? <Link to={`/work-packages/${c.workPackageId}`} className="text-primary hover:underline">{c.workPackageCode}</Link> : null}</Info>
          <Info label="BOQ">{c.boqId ? <Link to={`/boqs/${c.boqId}`} className="text-primary hover:underline">{c.boqNo}</Link> : null}</Info>
          <Info label="Phụ trách">{c.ownerName}</Info>
        </dl>
        {c.note && <p className="mt-4 whitespace-pre-line border-t border-line pt-3 text-sm">{c.note}</p>}
      </CardBody></Card>
      <Tabs idPrefix="ctr" value={tab} onChange={k => setSp(s => { s.set('tab', k); return s; }, { replace: true })}
        items={[fw ? { key: 'lines', label: 'Bảng giá', count: c.priceItems?.length ?? 0 } : { key: 'lines', label: 'Hạng mục', count: c.lines.length }, { key: 'terms', label: 'Thanh toán', count: c.paymentTerms.length }, { key: 'guarantees', label: 'Bảo lãnh', count: c.guarantees.length },
          ...(fw ? [] : [{ key: 'variations', label: 'Phát sinh', count: c.variations.length }]), { key: 'appendices', label: 'Phụ lục', count: c.appendices.length }, ...(inForce && !fw ? [{ key: 'finance', label: 'Thanh toán & quyết toán' }] : []),
          { key: 'clauses', label: 'Điều khoản (AI)' }, { key: 'obligations', label: 'Nghĩa vụ & mốc' }, { key: 'claims', label: 'Sự kiện & khiếu nại' }, { key: 'approval', label: 'Phê duyệt' }]} />
      <div role="tabpanel" id={`ctr-panel-${tab}`} aria-labelledby={`ctr-${tab}`} className="mt-4">
        {tab === 'lines' && fw && (
          <Card>{!c.priceItems?.length ? <EmptyState title="Chưa có bảng giá" /> : (
            <div className="overflow-x-auto"><table className="w-full text-left text-sm">
              <caption className="sr-only">Bảng đơn giá hợp đồng nguyên tắc đang áp dụng hôm nay</caption>
              <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-4 py-2">#</th><th className="px-4 py-2">Vật tư</th><th className="px-4 py-2 text-right">Đơn giá</th>
                <th className="px-4 py-2 text-right">VAT</th><th className="px-4 py-2 text-right">KL tối đa</th><th className="px-4 py-2 text-right">Đã đặt</th><th className="px-4 py-2">Ghi chú</th></tr></thead>
              <tbody className="divide-y divide-line">{c.priceItems.map(x => (
                <tr key={x.id}><td className="px-4 py-2">{x.lineNo}</td>
                  <td className="px-4 py-2"><Link to={`/materials/${x.materialId}`} className="hover:text-primary"><span className="font-mono text-xs">{x.materialCode}</span> {x.materialName}</Link></td>
                  <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtMoney(x.unitPrice, c.currencyCode)} / {x.uomCode}
                    {x.appendixNo && <span className="block text-xs text-ink-muted">theo {x.appendixNo} từ {fmtDate(x.priceFrom)}</span>}</td>
                  <td className="px-4 py-2 text-right tabular-nums">{fmtNumber(x.vatRate)}%</td>
                  <td className="px-4 py-2 text-right tabular-nums">{x.maxQuantity != null ? fmtNumber(x.maxQuantity) : '—'}</td>
                  <td className="px-4 py-2 text-right tabular-nums">{fmtNumber(x.orderedQuantity)}</td>
                  <td className="px-4 py-2 text-xs">{x.note}</td></tr>))}</tbody>
            </table></div>)}</Card>
        )}
        {tab === 'lines' && !fw && (
          <Card>{c.lines.length === 0 ? <EmptyState title="Hợp đồng trọn gói, không chi tiết hạng mục" /> : (
            <div className="overflow-x-auto"><table className="w-full text-left text-sm">
              <caption className="sr-only">Hạng mục hợp đồng</caption>
              <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-4 py-2">Hạng mục</th><th className="px-4 py-2 text-right">KL hợp đồng</th><th className="px-4 py-2 text-right">KL phát sinh</th>
                <th className="px-4 py-2 text-right">Đã nghiệm thu</th><th className="px-4 py-2 text-right">Đơn giá</th><th className="px-4 py-2 text-right">Thành tiền</th></tr></thead>
              <tbody className="divide-y divide-line">{c.lines.map(l => (
                <tr key={l.id}><td className="px-4 py-2"><span className="font-mono text-xs">{l.itemNo}</span> {l.description}</td>
                  <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtNumber(l.contractQuantity)} {l.uomCode}</td>
                  <td className="px-4 py-2 text-right tabular-nums">{l.variationQuantity ? fmtNumber(l.variationQuantity) : '—'}</td>
                  <td className="px-4 py-2 text-right tabular-nums">{fmtNumber(l.acceptedQuantity)}</td>
                  <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtMoney(l.unitPrice, c.currencyCode)}</td>
                  <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtMoney(l.amount, c.currencyCode)}</td></tr>))}</tbody>
            </table></div>)}<AdjustmentLines items={c.adjustments} currencyCode={c.currencyCode} /></Card>
        )}
        {tab === 'terms' && (
          <Card>{c.paymentTerms.length === 0 ? <EmptyState title="Chưa có đợt thanh toán" /> : (
            <ul className="divide-y divide-line">{c.paymentTerms.map(t => (
              <li key={t.id} className="flex flex-wrap items-center gap-3 px-4 py-3 text-sm"><span className="w-8 text-ink-muted">#{t.termNo}</span><span className="min-w-0 flex-1 font-medium">{t.description}</span>
                <Badge>{termType[t.termType] ?? t.termType}</Badge><span className="tabular-nums">{t.percent != null ? `${fmtNumber(t.percent)}%` : fmtMoney(t.amount, c.currencyCode)}</span>
                {t.dueDays != null && <span className="text-ink-muted">hạn {t.dueDays} ngày</span>}</li>))}</ul>)}</Card>
        )}
        {tab === 'guarantees' && (
          <Card>
            <CardHeader title="Bảo lãnh" subtitle="Bảo lãnh sắp hết hạn được cảnh báo trên dòng. Gia hạn, yêu cầu thanh toán và lịch sử sửa đổi: bấm số bảo lãnh." actions={canManage && !['CANCELLED', 'LIQUIDATED'].includes(c.status) && <Button size="sm" variant="secondary" icon={<ShieldCheck className="h-4 w-4" />} onClick={() => setDlg('guarantee')}>Thêm bảo lãnh</Button>} />
            {c.guarantees.length === 0 ? <EmptyState title="Chưa có bảo lãnh" /> : (
              <ul className="divide-y divide-line">{c.guarantees.map(g => (
                <li key={g.id} className="flex flex-wrap items-center gap-3 px-4 py-3 text-sm">
                  <div className="min-w-0 flex-1"><p className="font-medium">{guaranteeType[g.guaranteeType]} · <Link to={`/guarantees/${g.id}`} className="text-primary underline">{g.guaranteeNo}</Link></p><p className="text-xs text-ink-muted">{g.issuingBank} · {fmtDate(g.issueDate)} – {fmtDate(g.expiryDate)}</p></div>
                  <span className="tabular-nums">{fmtMoney(g.amount, c.currencyCode)}</span>
                  {g.status === 'ACTIVE' && (g.isExpired ? <Badge tone="danger">Đã quá hạn</Badge> : g.daysToExpiry <= 30 ? <Badge tone="warning">Còn {g.daysToExpiry} ngày</Badge> : null)}
                  <LabelBadge map={guaranteeStatus} status={g.status} />
                  {canManage && g.status === 'ACTIVE' && <Button size="sm" variant="ghost" onClick={() => setRelease(g.id)}>Giải tỏa</Button>}
                </li>))}</ul>)}
          </Card>
        )}
        {tab === 'variations' && (
          <div className="space-y-4">
            <Card>{c.variations.length === 0 ? <EmptyState title="Chưa có phát sinh" /> : (
              <ul className="divide-y divide-line">{c.variations.map(v => (
                <li key={v.id}><button type="button" onClick={() => setOpenVar(v.id)} className="flex w-full flex-wrap items-center gap-3 px-4 py-3 text-left hover:bg-slate-50" aria-expanded={openVar === v.id}>
                  <span className="font-medium">{v.variationNo}</span><span className="min-w-0 flex-1 truncate text-sm">{v.title}</span>
                  <span className="text-sm tabular-nums">{fmtMoney(v.approvedAmount ?? v.proposedAmount, c.currencyCode)}</span><LabelBadge map={variationStatus} status={v.status} />
                </button></li>))}</ul>)}</Card>
            {openVar != null && (variation.isLoading ? <PageLoader /> : variation.data ? <VariationView v={variation.data} contract={c} onChanged={v => { qc.setQueryData(['variation', v.id], v); reload(); }} /> : <ErrorState error={variation.error} />)}
          </div>
        )}
        {tab === 'finance' && inForce && <ContractFinanceCard c={c} />}
        {tab === 'clauses' && <ClausesTab contractId={c.id} projectId={c.projectId} />}
        {tab === 'obligations' && <ObligationsTab contractId={c.id} />}
        {tab === 'claims' && <ClaimsTab contractId={c.id} />}
        {tab === 'appendices' && (
          <div className="space-y-4">
            <Card>{c.appendices.length === 0 ? <EmptyState title="Chưa có phụ lục" description={fw ? 'Lập phụ lục điều chỉnh giá khi đơn giá, thời hạn hoặc hạn mức thay đổi.' : 'Phụ lục được ghi nhận tự động khi phát sinh được duyệt.'} /> : (
              <ul className="divide-y divide-line">{c.appendices.map(a => {
                const body = <>
                  <span className="font-medium">{a.appendixNo}</span>{a.appendixType === 'PRICE_ADJUSTMENT' && <Badge tone="info">Điều chỉnh giá</Badge>}
                  <span className="min-w-0 flex-1">{a.description}</span>
                  {a.appendixType === 'PRICE_ADJUSTMENT' ? <>{a.effectiveDate && <span className="text-ink-muted">áp dụng {fmtDate(a.effectiveDate)}</span>}{a.newCeiling != null && <span className="tabular-nums text-ink-muted">hạn mức {fmtMoney(a.newCeiling, c.currencyCode)}</span>}<LabelBadge map={appendixStatus} status={a.status} /></>
                    : <span className="tabular-nums">{a.valueChange >= 0 ? '+' : ''}{fmtMoney(a.valueChange, c.currencyCode)}</span>}
                  {a.newExpiryDate && <span className="text-ink-muted">hạn mới {fmtDate(a.newExpiryDate)}</span>}<span className="text-ink-muted">{fmtDate(a.signedDate)}</span></>;
                return a.appendixType === 'PRICE_ADJUSTMENT'
                  ? <li key={a.id}><button type="button" onClick={() => setOpenApx(openApx === a.id ? null : a.id)} aria-expanded={openApx === a.id} className="flex w-full flex-wrap items-center gap-3 px-4 py-3 text-left text-sm hover:bg-slate-50">{body}</button></li>
                  : <li key={a.id} className="flex flex-wrap items-center gap-3 px-4 py-3 text-sm">{body}</li>;
              })}</ul>)}</Card>
            {openApx != null && (priceApx.isLoading ? <PageLoader /> : priceApx.data ? <PriceAppendixView a={priceApx.data} contract={c} canManage={canManage}
              onChanged={a => { qc.setQueryData(['price-appendix', a.id], a); reload(); }} /> : <ErrorState error={priceApx.error} />)}
          </div>
        )}
        {tab === 'approval' && <ApprovalCard type="CONTRACT" id={c.id} title="Phê duyệt hợp đồng" />}
      </div>
      <ContractFormDialog open={dlg === 'edit'} onClose={() => setDlg(null)} contract={c} onSaved={set} />
      <VariationFormDialog contract={c} open={dlg === 'variation'} onClose={() => setDlg(null)} onSaved={v => { reload(); setOpenVar(v.id); setSp(s => { s.set('tab', 'variations'); return s; }, { replace: true }); }} />
      <PriceAppendixDialog contract={c} open={dlg === 'priceAppendix'} onClose={() => setDlg(null)} onSaved={a => { reload(); qc.setQueryData(['price-appendix', a.id], a); setOpenApx(a.id); }} />
      <GuaranteeDialog contract={c} open={dlg === 'guarantee'} onClose={() => setDlg(null)} onSaved={set} />
      <ConfirmDialog open={dlg === 'submit'} onClose={() => setDlg(null)} title="Trình duyệt hợp đồng" confirmLabel="Trình duyệt"
        message={`Hợp đồng ${fmtMoney(c.originalValue, c.currencyCode)} được gửi theo quy trình CONTRACT. Khi được duyệt, hợp đồng có hiệu lực và giá trị được ghi vào sổ cam kết ${c.direction === 'REVENUE' ? 'doanh thu' : 'chi phí'} của dự án.`}
        onConfirm={async () => { set(await contractApi.submit(id)); toast.success('Đã trình duyệt.'); setSp(s => { s.set('tab', 'approval'); return s; }, { replace: true }); }} />
      <ConfirmDialog open={!!statusTo} onClose={() => setStatusTo(null)} title={`Chuyển sang “${contractStatus[statusTo ?? '']?.label ?? ''}”`} confirmLabel="Xác nhận"
        tone={statusTo === 'TERMINATED' || statusTo === 'CANCELLED' ? 'danger' : 'primary'} requireReason={statusTo === 'TERMINATED' || statusTo === 'SUSPENDED' || statusTo === 'CANCELLED'}
        message={statusTo === 'TERMINATED' ? 'Chấm dứt hợp đồng: phần cam kết (hợp đồng + phát sinh đã duyệt) được đảo trong sổ chi phí. Hợp đồng đã có nghiệm thu phải thanh lý thay vì chấm dứt.' : 'Thao tác được ghi nhật ký kiểm toán.'}
        onConfirm={async r => { set(await contractApi.setStatus(id, statusTo!, r || null)); toast.success('Đã chuyển trạng thái.'); }} />
      <ConfirmDialog open={release != null} onClose={() => setRelease(null)} title="Giải tỏa bảo lãnh" confirmLabel="Giải tỏa" message="Đánh dấu bảo lãnh đã được giải tỏa (hoàn trả cho bên phát hành). Thao tác được ghi nhật ký."
        onConfirm={async () => { set(await contractApi.releaseGuarantee(id, release!)); toast.success('Đã giải tỏa bảo lãnh.'); }} />
      {c.status === 'DRAFT' && c.workflowInstanceId && <Alert tone="warning" className="mt-4">Hợp đồng đã bị trả lại/từ chối – xem tab Phê duyệt.</Alert>}
    </>
  );
}

/** Deep link of a price appendix (approvals, notifications): opens it on its contract. */
export function ContractAppendixRedirect() {
  const id = Number(useParams().id);
  const q = useQuery({ queryKey: ['price-appendix', id], queryFn: () => contractApi.priceAppendix(id) });
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  return <Navigate replace to={`/contracts/${q.data.contractId}?tab=appendices&appendix=${id}`} />;
}
