import { useEffect, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Archive, FileUp, GitCompare, History, Pencil, Plus, Send, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, Checkbox, EmptyState, ErrorState, Field, IconButton, Input, Modal, PageLoader, Select, Textarea, toast } from '../../../design-system';
import { DataTable, type Column } from '../../../components/DataTable';
import { PageHeader } from '../../../components/PageHeader';
import { SearchBox } from '../../../components/SearchBox';
import { ConfirmDialog } from '../../../components/ConfirmDialog';
import { ProjectPicker } from '../../../components/EntityPicker';
import { PartnerPicker } from '../../../components/PartnerPicker';
import { Can } from '../../../components/Can';
import { useCan } from '../../../hooks/usePermission';
import { useListState } from '../../../hooks/useListState';
import { errText, ImportDialog, LegalDocSelect, numOrNull, PublishDialog, ResourcePicker, toNull, ValidityBadge } from '../../../modules/estimation/library/LibraryShared';
import { estLibraryApi } from '../../../services/estLibraryApi';
import { HttpError } from '../../../services/http';
import type { PriceCompareResult, PriceSetDto, PriceSetInput, ResourcePriceDto } from '../../../types/estLibrary';
import { P } from '../../../types/permissions';
import { fmtDate, fmtMoney, fmtNumber, fmtPercent } from '../../../utils/format';
import { PriceBuildUpCard } from '../../../modules/estimation/library/PriceBuildUpCard';
import { priceSetSource, priceSetStatus, resourceType } from '../../../utils/labels';

const Src = ({ s }: { s: string }) => <Badge tone={priceSetSource[s]?.tone}>{priceSetSource[s]?.label ?? s}</Badge>;
const St = ({ s }: { s: string }) => <Badge tone={priceSetStatus[s]?.tone}>{priceSetStatus[s]?.label ?? s}</Badge>;

function PriceSetDialog({ open, set, onClose, onSaved }: { open: boolean; set: PriceSetDto | null; onClose: () => void; onSaved: (s: PriceSetDto) => void }) {
  const init = () => ({
    setCode: set?.setCode ?? '', setName: set?.setName ?? '', sourceType: set?.sourceType ?? 'MARKET_SURVEY', province: set?.province ?? '', area: set?.area ?? '',
    periodFrom: set?.periodFrom ?? '', periodTo: set?.periodTo ?? '', publishedDate: set?.publishedDate ?? '', legalDocumentId: set?.legalDocumentId ?? null,
    projectId: set?.projectId ?? null, projectLabel: set?.projectCode ?? null, partnerId: set?.partnerId ?? null, partnerLabel: set?.partnerName ?? null,
    currencyCode: set?.currencyCode ?? 'VND', description: set?.description ?? '', copyFromSetId: '',
  });
  const [f, setF] = useState(init);
  const [fe, setFe] = useState<Record<string, string>>({});
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => { if (open) { setF(init()); setFe({}); setErr(undefined); } }, [open, set]);
  const sets = useQuery({ queryKey: ['est-pricesets', 'pick'], enabled: open && !set, queryFn: () => estLibraryApi.priceSets({ pageSize: 200 }) });
  const save = async () => {
    const input: PriceSetInput = {
      setCode: f.setCode.trim(), setName: f.setName.trim(), sourceType: f.sourceType, province: toNull(f.province), area: toNull(f.area), periodFrom: toNull(f.periodFrom),
      periodTo: toNull(f.periodTo), publishedDate: toNull(f.publishedDate), legalDocumentId: f.legalDocumentId, projectId: f.sourceType === 'PROJECT_INTERNAL' ? f.projectId : null,
      partnerId: f.sourceType === 'SUPPLIER_QUOTE' ? f.partnerId : null, currencyCode: f.currencyCode.trim().toUpperCase() || 'VND', description: toNull(f.description),
      copyFromSetId: f.copyFromSetId ? Number(f.copyFromSetId) : null, rowVersion: set?.rowVersion ?? null,
    };
    setBusy(true); setErr(undefined); setFe({});
    try {
      const r = set ? await estLibraryApi.updatePriceSet(set.id, input) : await estLibraryApi.createPriceSet(input);
      toast.success(set ? 'Đã lưu bộ giá.' : 'Đã tạo bộ giá.'); onSaved(r); onClose();
    } catch (e) { if (e instanceof HttpError) setFe(e.fieldErrors); setErr(errText(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={() => !busy && onClose()} size="lg" title={set ? `Sửa bộ giá ${set.setCode}` : 'Tạo bộ giá'}
      footer={<><Button variant="secondary" onClick={onClose} disabled={busy}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Mã bộ giá" required error={fe.setCode}><Input value={f.setCode} maxLength={50} onChange={e => setF({ ...f, setCode: e.target.value })} /></Field>
        <Field label="Nguồn giá" required error={fe.sourceType}><Select value={f.sourceType} disabled={!!set} onChange={e => setF({ ...f, sourceType: e.target.value })}>
          {Object.entries(priceSetSource).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select></Field>
        <Field label="Tên bộ giá" required error={fe.setName} className="sm:col-span-2"><Input value={f.setName} maxLength={300} onChange={e => setF({ ...f, setName: e.target.value })} /></Field>
        <Field label="Văn bản / công bố giá" error={fe.legalDocumentId} className="sm:col-span-2" hint={f.sourceType === 'GOV_PUBLISHED' ? 'Bắt buộc và phải được xác nhận hiệu lực trước khi phát hành.' : undefined}>
          <LegalDocSelect value={f.legalDocumentId} onChange={v => setF({ ...f, legalDocumentId: v })} /></Field>
        <Field label="Tỉnh / thành" error={fe.province}><Input value={f.province} maxLength={100} onChange={e => setF({ ...f, province: e.target.value })} /></Field>
        <Field label="Khu vực" error={fe.area}><Input value={f.area} maxLength={200} onChange={e => setF({ ...f, area: e.target.value })} /></Field>
        <Field label="Kỳ giá từ" error={fe.periodFrom}><Input type="date" value={f.periodFrom} onChange={e => setF({ ...f, periodFrom: e.target.value })} /></Field>
        <Field label="Kỳ giá đến" error={fe.periodTo}><Input type="date" value={f.periodTo} onChange={e => setF({ ...f, periodTo: e.target.value })} /></Field>
        <Field label="Ngày công bố" error={fe.publishedDate}><Input type="date" value={f.publishedDate} onChange={e => setF({ ...f, publishedDate: e.target.value })} /></Field>
        <Field label="Loại tiền" error={fe.currencyCode}><Input value={f.currencyCode} maxLength={3} onChange={e => setF({ ...f, currencyCode: e.target.value })} /></Field>
        {f.sourceType === 'PROJECT_INTERNAL' && <Field label="Dự án" required error={fe.projectId} className="sm:col-span-2">
          <ProjectPicker value={f.projectId} valueLabel={f.projectLabel} onChange={(id, label) => setF({ ...f, projectId: id, projectLabel: label })} /></Field>}
        {f.sourceType === 'SUPPLIER_QUOTE' && <Field label="Nhà cung cấp" error={fe.partnerId} className="sm:col-span-2">
          <PartnerPicker value={f.partnerId} valueLabel={f.partnerLabel} role="SUPPLIER" onChange={(id, label) => setF({ ...f, partnerId: id, partnerLabel: label })} /></Field>}
        {!set && <Field label="Sao chép giá từ bộ" error={fe.copyFromSetId} className="sm:col-span-2"><Select value={f.copyFromSetId} onChange={e => setF({ ...f, copyFromSetId: e.target.value })}>
          <option value="">— Bộ trống —</option>{(sets.data?.items ?? []).map(s => <option key={s.id} value={s.id}>{s.setCode} – {s.setName} ({s.prices} giá)</option>)}</Select></Field>}
        <Field label="Mô tả" error={fe.description} className="sm:col-span-2"><Textarea value={f.description} maxLength={1000} rows={2} onChange={e => setF({ ...f, description: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

/** Bộ giá tài nguyên: công bố của Nhà nước (nhập từ tệp), khảo sát thị trường, báo giá NCC, giá kế hoạch doanh nghiệp, giá nội bộ dự án. */
export function PriceSetListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const q = useQuery({ queryKey: ['est-pricesets', params], queryFn: () => estLibraryApi.priceSets(params), placeholderData: keepPreviousData });
  const [open, setOpen] = useState(false);
  const columns: Column<PriceSetDto>[] = [
    { key: 'code', header: 'Mã bộ', sortKey: 'setCode', cell: r => <span className="whitespace-nowrap font-medium text-primary">{r.setCode}</span> },
    { key: 'name', header: 'Tên bộ giá', sortKey: 'setName', cell: r => <div className="max-w-md"><p className="truncate">{r.setName}</p>
      <p className="text-xs text-ink-muted">{[r.province, r.area, r.projectCode, r.partnerName].filter(Boolean).join(' · ')}</p></div> },
    { key: 'src', header: 'Nguồn', sortKey: 'sourceType', cell: r => <Src s={r.sourceType} />, hideBelow: 'md' },
    { key: 'period', header: 'Kỳ giá', sortKey: 'periodFrom', hideBelow: 'lg', cell: r => <span className="whitespace-nowrap">{fmtDate(r.periodFrom)}{r.periodTo ? ` → ${fmtDate(r.periodTo)}` : ''}</span> },
    { key: 'legal', header: 'Văn bản', hideBelow: 'xl', cell: r => r.legalDocNo ? <span className="flex flex-col gap-0.5 text-xs">{r.legalDocNo}<ValidityBadge validity={r.legalValidity} /></span> : '—' },
    { key: 'n', header: 'Số giá', align: 'right', cell: r => <span className="tabular-nums">{fmtNumber(r.prices)}</span> },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => <St s={r.status} /> },
  ];
  return (
    <>
      <PageHeader title="Bộ giá tài nguyên" subtitle="Giá công bố của Nhà nước nhập từ tệp; giá thị trường, báo giá nhà cung cấp, giá kế hoạch và giá nội bộ dự án. Bộ đã phát hành không sửa được giá."
        actions={<Can perm={P.est.libraryManage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Tạo bộ giá</Button></Can>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 lg:flex-row lg:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo mã, tên bộ giá…" label="Tìm bộ giá" />
          <Select aria-label="Lọc theo nguồn giá" value={(params.sourceType as string) ?? ''} onChange={e => update({ sourceType: e.target.value || undefined })} className="lg:w-56">
            <option value="">Mọi nguồn</option>{Object.entries(priceSetSource).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select>
          <Select aria-label="Lọc theo trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value || undefined })} className="lg:w-44">
            <option value="">Mọi trạng thái</option>{Object.entries(priceSetStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select>
        </div>
        <DataTable caption="Danh sách bộ giá tài nguyên" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/est-library/price-sets/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          empty={<EmptyState title="Chưa có bộ giá" description="Tạo bộ giá rồi nhập từ tệp công bố giá, hoặc lấy từ lịch sử báo giá / đơn mua." />}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="truncate font-medium">{r.setCode} · {r.setName}</p><St s={r.status} /></div>
              <p className="text-xs text-ink-muted">{priceSetSource[r.sourceType]?.label} · {fmtNumber(r.prices)} giá · {fmtDate(r.periodFrom)}</p>
            </div>
          )} />
      </Card>
      <PriceSetDialog open={open} set={null} onClose={() => setOpen(false)} onSaved={s => nav(`/est-library/price-sets/${s.id}`)} />
    </>
  );
}

export function PriceSetDetailPage() {
  const id = Number(useParams().id);
  const nav = useNavigate();
  const qc = useQueryClient();
  const canManage = useCan(P.est.libraryManage);
  const { params, update, toggleSort } = useListState({ sort: 'resourceCode', pageSize: 50 });
  const s = useQuery({ queryKey: ['est-priceset', id], queryFn: () => estLibraryApi.priceSet(id) });
  const prices = useQuery({ queryKey: ['est-priceset', id, 'prices', params], queryFn: () => estLibraryApi.prices(id, params), placeholderData: keepPreviousData });
  const others = useQuery({ queryKey: ['est-pricesets', 'pick'], queryFn: () => estLibraryApi.priceSets({ pageSize: 200 }) });
  const [dlg, setDlg] = useState<'edit' | 'import' | 'publish' | 'archive' | 'delete' | 'history' | 'compare' | null>(null);
  const [row, setRow] = useState<ResourcePriceDto | 'new' | null>(null);
  const [pf, setPf] = useState({ resourceId: null as number | null, label: null as string | null, unitPrice: '', vatPct: '', note: '' });
  const [hist, setHist] = useState({ from: '', to: '', partnerId: null as number | null, partnerLabel: null as string | null, onlyQuotations: true });
  const [otherId, setOtherId] = useState('');
  const [cmp, setCmp] = useState<PriceCompareResult | null>(null);
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  if (s.isLoading) return <PageLoader />;
  if (s.error || !s.data) return <ErrorState error={s.error} onRetry={() => s.refetch()} />;
  const set = s.data;
  const editable = canManage && set.editable;
  const refresh = () => { qc.invalidateQueries({ queryKey: ['est-priceset', id] }); qc.invalidateQueries({ queryKey: ['est-pricesets'] }); };
  const openRow = (r: ResourcePriceDto | 'new') => {
    setRow(r); setErr(undefined);
    setPf(r === 'new' ? { resourceId: null, label: null, unitPrice: '', vatPct: '', note: '' }
      : { resourceId: r.resourceId, label: `${r.resourceCode} – ${r.resourceName} (${r.uomText})`, unitPrice: String(r.unitPrice), vatPct: r.vatPct == null ? '' : String(r.vatPct), note: r.note ?? '' });
  };
  const savePrice = async () => {
    const price = numOrNull(pf.unitPrice), vat = numOrNull(pf.vatPct);
    if (!pf.resourceId) { setErr('Chọn tài nguyên.'); return; }
    if (price == null || Number.isNaN(price) || price < 0) { setErr('Đơn giá phải là số không âm.'); return; }
    if (Number.isNaN(vat)) { setErr('Thuế GTGT phải là số.'); return; }
    setBusy(true); setErr(undefined);
    try { await estLibraryApi.savePrices(id, [{ resourceId: pf.resourceId, unitPrice: price, vatPct: vat, note: toNull(pf.note) }], []); toast.success('Đã lưu đơn giá.'); setRow(null); refresh(); }
    catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  const runHistory = async () => {
    setBusy(true); setErr(undefined);
    try {
      const r = await estLibraryApi.fromHistory(id, { from: toNull(hist.from), to: toNull(hist.to), partnerId: hist.partnerId, onlyQuotations: hist.onlyQuotations });
      toast.success(`Đã lấy ${fmtNumber(r.saved)} đơn giá từ lịch sử mua hàng.`); setDlg(null); refresh();
    } catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  const runCompare = async () => {
    if (!otherId) return;
    setBusy(true); setErr(undefined);
    try { setCmp(await estLibraryApi.comparePrices(id, Number(otherId))); } catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  const columns: Column<ResourcePriceDto>[] = [
    { key: 'code', header: 'Mã', sortKey: 'resourceCode', cell: r => <span className="whitespace-nowrap font-medium">{r.resourceCode}</span> },
    { key: 'name', header: 'Tài nguyên', sortKey: 'resourceName', cell: r => <span className="line-clamp-2 max-w-md">{r.resourceName}</span> },
    { key: 'type', header: 'Loại', sortKey: 'resourceType', hideBelow: 'md', cell: r => resourceType[r.resourceType] ?? r.resourceType },
    { key: 'uom', header: 'Đơn vị', cell: r => r.uomText },
    { key: 'price', header: 'Đơn giá', sortKey: 'unitPrice', align: 'right', cell: r => <span className="whitespace-nowrap tabular-nums">{fmtMoney(r.unitPrice, set.currencyCode)}</span> },
    { key: 'vat', header: 'Thuế GTGT', align: 'right', hideBelow: 'lg', cell: r => r.vatPct == null ? '—' : fmtPercent(r.vatPct) },
    { key: 'note', header: 'Ghi chú', hideBelow: 'xl', cell: r => <span className="text-xs">{r.note}</span> },
    ...(editable ? [{ key: 'act', header: 'Thao tác', align: 'right' as const, cell: (r: ResourcePriceDto) => (
      <IconButton label={`Xóa giá ${r.resourceCode}`} onClick={e => { e.stopPropagation(); estLibraryApi.savePrices(id, [], [r.resourceId]).then(() => { toast.success('Đã xóa đơn giá.'); refresh(); }, x => toast.error(errText(x))); }}>
        <Trash2 className="h-4 w-4" /></IconButton>) }] : []),
  ];
  return (
    <>
      <PageHeader title={`${set.setCode} – ${set.setName}`} meta={<Link to="/est-library/price-sets" className="text-sm text-primary hover:underline">← Bộ giá tài nguyên</Link>}
        subtitle={[priceSetSource[set.sourceType]?.label, set.province, set.area, set.projectCode, set.partnerName].filter(Boolean).join(' · ')}
        actions={<div className="flex flex-wrap gap-2">
          <Button variant="secondary" icon={<GitCompare className="h-4 w-4" />} onClick={() => { setCmp(null); setErr(undefined); setDlg('compare'); }}>So sánh</Button>
          {canManage && set.editable && <Button variant="secondary" icon={<Pencil className="h-4 w-4" />} onClick={() => setDlg('edit')}>Sửa thông tin</Button>}
          {canManage && set.editable && <Button variant="secondary" icon={<FileUp className="h-4 w-4" />} onClick={() => setDlg('import')}>Nhập tệp</Button>}
          {canManage && set.editable && set.sourceType !== 'GOV_PUBLISHED' && <Button variant="secondary" icon={<History className="h-4 w-4" />} onClick={() => { setErr(undefined); setDlg('history'); }}>Lấy từ lịch sử mua</Button>}
          {canManage && set.status === 'DRAFT' && <Button icon={<Send className="h-4 w-4" />} onClick={() => setDlg('publish')}>Phát hành</Button>}
          {canManage && set.status === 'PUBLISHED' && <Button variant="secondary" icon={<Archive className="h-4 w-4" />} onClick={() => setDlg('archive')}>Lưu trữ</Button>}
          {canManage && set.status === 'DRAFT' && <Button variant="danger" icon={<Trash2 className="h-4 w-4" />} onClick={() => setDlg('delete')}>Xóa</Button>}
        </div>} />
      <Card className="mb-4 p-4">
        <dl className="grid grid-cols-2 gap-3 text-sm md:grid-cols-4">
          <div><dt className="text-ink-muted">Trạng thái</dt><dd><St s={set.status} /></dd></div>
          <div><dt className="text-ink-muted">Văn bản / công bố</dt><dd className="flex flex-wrap items-center gap-1">{set.legalDocNo ?? '—'} <ValidityBadge validity={set.legalValidity} /></dd></div>
          <div><dt className="text-ink-muted">Kỳ giá</dt><dd>{fmtDate(set.periodFrom)}{set.periodTo ? ` → ${fmtDate(set.periodTo)}` : ''}</dd></div>
          <div><dt className="text-ink-muted">Số đơn giá</dt><dd className="tabular-nums">{fmtNumber(set.prices)} · {set.currencyCode}</dd></div>
        </dl>
        {set.legalOverrideReason && <Alert tone="warning" className="mt-3">Phát hành khi văn bản chưa / hết hiệu lực. Lý do: {set.legalOverrideReason}</Alert>}
        {!set.editable && <Alert tone="info" className="mt-3">Bộ giá đã phát hành / lưu trữ – chỉ xem. Muốn điều chỉnh, tạo bộ mới sao chép từ bộ này.</Alert>}
      </Card>
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 lg:flex-row lg:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo mã, tên tài nguyên…" label="Tìm đơn giá" />
          <Select aria-label="Lọc theo loại tài nguyên" value={(params.resourceType as string) ?? ''} onChange={e => update({ resourceType: e.target.value || undefined })} className="lg:w-48">
            <option value="">Mọi loại</option>{Object.entries(resourceType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>
          {editable && <Button className="lg:ml-auto" icon={<Plus className="h-4 w-4" />} onClick={() => openRow('new')}>Thêm đơn giá</Button>}
        </div>
        <DataTable caption={`Đơn giá của bộ ${set.setCode}`} columns={columns} data={prices.data} loading={prices.isFetching} error={prices.error} onRetry={() => prices.refetch()}
          rowKey={r => r.id} onRowClick={editable ? openRow : undefined} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={sz => update({ pageSize: sz })}
          empty={<EmptyState title="Chưa có đơn giá" description={editable ? 'Nhập từ tệp, lấy từ lịch sử mua hoặc thêm từng đơn giá.' : 'Bộ giá này không có đơn giá.'} />}
          mobileCard={r => <div className="flex justify-between gap-2"><div className="min-w-0"><p className="truncate font-medium">{r.resourceCode} · {r.resourceName}</p>
            <p className="text-xs text-ink-muted">{resourceType[r.resourceType]} · {r.uomText}</p></div><span className="whitespace-nowrap tabular-nums">{fmtMoney(r.unitPrice, set.currencyCode)}</span></div>} />
      </Card>
      <PriceBuildUpCard set={set} canManage={canManage} />

      <Modal open={!!row} onClose={() => !busy && setRow(null)} size="md" title={row === 'new' ? 'Thêm đơn giá' : 'Sửa đơn giá'}
        footer={<><Button variant="secondary" onClick={() => setRow(null)} disabled={busy}>Hủy</Button><Button loading={busy} onClick={savePrice}>Lưu</Button></>}>
        {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
        <div className="grid gap-4">
          <Field label="Tài nguyên" required>{row === 'new' ? <ResourcePicker value={pf.resourceId} valueLabel={pf.label} onChange={(rid, label) => setPf({ ...pf, resourceId: rid, label })} />
            : <Input value={pf.label ?? ''} readOnly />}</Field>
          <Field label={`Đơn giá (${set.currencyCode}, chưa thuế)`} required><Input inputMode="decimal" value={pf.unitPrice} onChange={e => setPf({ ...pf, unitPrice: e.target.value })} /></Field>
          <Field label="Thuế GTGT %"><Input inputMode="decimal" value={pf.vatPct} onChange={e => setPf({ ...pf, vatPct: e.target.value })} /></Field>
          <Field label="Ghi chú"><Input value={pf.note} maxLength={500} onChange={e => setPf({ ...pf, note: e.target.value })} /></Field>
        </div>
      </Modal>

      <Modal open={dlg === 'history'} onClose={() => !busy && setDlg(null)} size="md" title="Lấy giá từ lịch sử mua hàng"
        description="Lấy giá gần nhất của từng tài nguyên có liên kết vật tư, từ báo giá trúng chọn (và đơn mua nếu bỏ chọn ô bên dưới). Giá đã có trong bộ sẽ được cập nhật."
        footer={<><Button variant="secondary" onClick={() => setDlg(null)} disabled={busy}>Hủy</Button><Button loading={busy} onClick={runHistory}>Lấy giá</Button></>}>
        {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="Từ ngày"><Input type="date" value={hist.from} onChange={e => setHist({ ...hist, from: e.target.value })} /></Field>
          <Field label="Đến ngày"><Input type="date" value={hist.to} onChange={e => setHist({ ...hist, to: e.target.value })} /></Field>
          <Field label="Nhà cung cấp" className="sm:col-span-2"><PartnerPicker value={hist.partnerId} valueLabel={hist.partnerLabel} role="SUPPLIER"
            onChange={(pid, label) => setHist({ ...hist, partnerId: pid, partnerLabel: label })} /></Field>
          <Checkbox label="Chỉ lấy từ báo giá trúng chọn" checked={hist.onlyQuotations} onChange={v => setHist({ ...hist, onlyQuotations: v })} />
        </div>
      </Modal>

      <Modal open={dlg === 'compare'} onClose={() => setDlg(null)} size="xl" title={`So sánh bộ giá ${set.setCode}`}
        footer={<Button variant="secondary" onClick={() => setDlg(null)}>Đóng</Button>}>
        {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
        <div className="mb-4 flex flex-wrap items-end gap-3">
          <Field label="So với bộ giá" className="min-w-64 flex-1"><Select value={otherId} onChange={e => { setOtherId(e.target.value); setCmp(null); }}>
            <option value="">— Chọn bộ giá —</option>{(others.data?.items ?? []).filter(o => o.id !== id).map(o => <option key={o.id} value={o.id}>{o.setCode} – {o.setName}</option>)}</Select></Field>
          <Button loading={busy} disabled={!otherId} onClick={runCompare}>So sánh</Button>
        </div>
        {cmp && <>
          <p className="mb-2 text-sm">Giống nhau {cmp.same} · Khác {cmp.changed} · Chỉ có ở {cmp.setACode}: {cmp.onlyA} · Chỉ có ở {cmp.setBCode}: {cmp.onlyB}</p>
          <div className="max-h-[50vh] overflow-auto">
            <table className="w-full min-w-[640px] text-sm">
              <caption className="sr-only">Chênh lệch đơn giá giữa {cmp.setACode} và {cmp.setBCode}</caption>
              <thead className="sticky top-0 bg-surface"><tr className="border-b border-line text-left text-ink-muted">
                <th scope="col" className="px-2 py-1 font-medium">Tài nguyên</th><th scope="col" className="px-2 py-1 font-medium">Đơn vị</th>
                <th scope="col" className="px-2 py-1 text-right font-medium">{cmp.setACode}</th><th scope="col" className="px-2 py-1 text-right font-medium">{cmp.setBCode}</th>
                <th scope="col" className="px-2 py-1 text-right font-medium">Chênh lệch</th></tr></thead>
              <tbody>{cmp.rows.map(r => (
                <tr key={r.resourceId} className="border-b border-line">
                  <td className="px-2 py-1">{r.resourceCode} – {r.resourceName}</td><td className="px-2 py-1">{r.uomText}</td>
                  <td className="px-2 py-1 text-right tabular-nums">{r.priceA == null ? '—' : fmtNumber(r.priceA)}</td>
                  <td className="px-2 py-1 text-right tabular-nums">{r.priceB == null ? '—' : fmtNumber(r.priceB)}</td>
                  <td className={`px-2 py-1 text-right tabular-nums ${r.diff ? (r.diff > 0 ? 'text-danger' : 'text-success') : ''}`}>
                    {r.diff == null ? '—' : `${r.diff > 0 ? '+' : ''}${fmtNumber(r.diff)}${r.diffPct == null ? '' : ` (${fmtPercent(r.diffPct)})`}`}</td>
                </tr>))}</tbody>
            </table>
          </div>
        </>}
      </Modal>

      <PriceSetDialog open={dlg === 'edit'} set={set} onClose={() => setDlg(null)} onSaved={refresh} />
      <ImportDialog open={dlg === 'import'} kind="prices" onClose={() => setDlg(null)} onDone={refresh}
        preview={(f, c, sh) => estLibraryApi.previewPrices(id, f, c, sh)} commit={(f, c, sh) => estLibraryApi.importPrices(id, f, c, sh)} />
      <PublishDialog open={dlg === 'publish'} title={`Phát hành bộ giá ${set.setCode}`} onClose={() => setDlg(null)}
        publish={async r => { await estLibraryApi.publishPriceSet(id, set.rowVersion, r); toast.success('Đã phát hành bộ giá.'); refresh(); }} />
      <ConfirmDialog open={dlg === 'archive'} title="Lưu trữ bộ giá" confirmLabel="Lưu trữ" message="Bộ giá lưu trữ không còn được chọn cho dự toán mới; dự toán đã lập giữ nguyên."
        onClose={() => setDlg(null)} onConfirm={async () => { await estLibraryApi.archivePriceSet(id, set.rowVersion); toast.success('Đã lưu trữ.'); refresh(); }} />
      <ConfirmDialog open={dlg === 'delete'} title="Xóa bộ giá nháp" confirmLabel="Xóa" tone="danger" message={`Xóa bộ giá ${set.setCode} cùng ${fmtNumber(set.prices)} đơn giá?`}
        onClose={() => setDlg(null)} onConfirm={async () => { await estLibraryApi.deletePriceSet(id); toast.success('Đã xóa bộ giá.'); qc.invalidateQueries({ queryKey: ['est-pricesets'] }); nav('/est-library/price-sets'); }} />
    </>
  );
}
