import { useLayoutEffect, useMemo, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { Ban, ClipboardCheck, Edit3, HardHat, Plus, Send, Undo2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Textarea, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { ProjectPicker } from '../../components/EntityPicker';
import { Can } from '../../components/Can';
import { useCan } from '../../hooks/usePermission';
import { useListState } from '../../hooks/useListState';
import { ApprovalCard, Info, today, useApprovedBoqItems } from '../../modules/purchasing/shared';
import { Money } from '../../modules/finance/shared';
import { useFinAction } from '../../modules/finance/hooks';
import { acceptanceApi } from '../../services/financeApi';
import { contractApi } from '../../services/procurementApi';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { AcceptanceDetail, AcceptanceListItem } from '../../types/finance';
import { AcceptanceContractSite, ContractSiteOverviewPanel } from '../../modules/construction/SiteResourceCards';
import { P } from '../../types/permissions';
import { fmtDate, fmtNumber, parseNumber } from '../../utils/format';
import { acceptanceStatus, acceptanceType } from '../../utils/labels';
import type { AcceptanceView } from '../../modules/finance/views';
import { LumpSumStages, type Stage, stageLines, toStages } from './LumpSumStages';
import { RecordTasksPanel } from '../../modules/work/RecordTasksPanel';
import { QualityWarnings, applySiteSuggestions } from '../../modules/finance/AcceptanceLinkCards';
import { HoldPointWarnings } from '../../modules/construction/ItpCard';
import { ProcessMapButton, DocumentTraceButton } from '../../modules/processCenter/ProcessButtons';

const NEEDS_CONTRACT = ['SUBCONTRACTOR', 'INVESTOR'];

interface Row { boqItemId: number; itemNo: string; description: string; uomCode: string | null; limit: number; done: number; unitPrice: number | null; qty: string }

/** Create / edit an acceptance. Lines come from the contract (remaining = contract + variations − accepted) or, for internal acceptance, the approved BOQ. */
export function AcceptanceFormDialog({ open, onClose, initial, onSaved, defaultType = 'SUBCONTRACTOR' }: { open: boolean; onClose: () => void; initial?: AcceptanceDetail; onSaved?: (a: AcceptanceDetail) => void; defaultType?: string }) {
  const [f, setF] = useState({ projectId: null as number | null, projectLabel: null as string | null, type: defaultType, contractId: '' as string, date: today(), from: '', to: '' });
  const [qty, setQty] = useState<Record<number, string>>({});
  const [stages, setStages] = useState<Stage[]>([]);
  /** V102: reason for going past the verified site quantity (allowed only when the project accepts it with a second approver). */
  const [overSiteReason, setOverSiteReason] = useState('');
  const [fetchingSite, setFetchingSite] = useState(false);
  const a = useFinAction(onClose);
  useLayoutEffect(() => {
    if (!open) return;
    a.setErr(undefined);
    if (initial) {
      setF({ projectId: initial.projectId, projectLabel: `${initial.projectCode} – ${initial.projectName}`, type: initial.acceptanceType, contractId: initial.contractId ? String(initial.contractId) : '',
        date: initial.acceptanceDate, from: initial.periodFrom ?? '', to: initial.periodTo ?? '' });
      setQty(Object.fromEntries(initial.lines.filter(l => l.boqItemId != null).map(l => [l.boqItemId!, String(l.currentQuantity)])));
      setStages(toStages(initial.lines.filter(l => l.boqItemId == null)));
      setOverSiteReason(initial.overSiteReason ?? '');
    } else { setF({ projectId: null, projectLabel: null, type: defaultType, contractId: '', date: today(), from: '', to: '' }); setQty({}); setStages(toStages([])); setOverSiteReason(''); }
  }, [open, initial]); // eslint-disable-line react-hooks/exhaustive-deps

  const needsContract = NEEDS_CONTRACT.includes(f.type);
  const contracts = useQuery({
    queryKey: ['contracts', 'for-acceptance', f.projectId], enabled: open && !!f.projectId,
    queryFn: () => contractApi.list({ projectId: f.projectId!, pageSize: 100 }),
  });
  const eligible = (contracts.data?.items ?? []).filter(c => ['ACTIVE', 'COMPLETED'].includes(c.status)
    && (f.type === 'INVESTOR' ? c.direction === 'REVENUE' : f.type === 'SUBCONTRACTOR' ? c.contractType === 'SUBCONTRACT' : true));
  const contract = useQuery({ queryKey: ['contract', Number(f.contractId)], enabled: open && !!f.contractId, queryFn: () => contractApi.get(Number(f.contractId)) });
  const boqItems = useApprovedBoqItems(open && !f.contractId ? f.projectId : null);
  const editingQty = (id: number) => initial?.status === 'DRAFT' ? initial.lines.find(l => l.boqItemId === id)?.currentQuantity ?? 0 : 0;
  /** V072: a contract without BOQ lines is accepted by stage value. */
  const lumpSum = !!f.contractId && !!contract.data && contract.data.lines.length === 0;

  const rows: Row[] = useMemo(() => {
    if (f.contractId) return (contract.data?.lines ?? []).map(l => ({
      boqItemId: l.boqItemId, itemNo: l.itemNo, description: l.description, uomCode: l.uomCode, limit: l.contractQuantity + l.variationQuantity, done: l.acceptedQuantity,
      unitPrice: l.unitPrice, qty: qty[l.boqItemId] ?? '',
    }));
    return (boqItems.data ?? []).map(i => ({ boqItemId: i.id, itemNo: i.itemNo, description: i.description, uomCode: i.uomCode, limit: i.quantity, done: 0, unitPrice: null, qty: qty[i.id] ?? '' }));
  }, [f.contractId, contract.data, boqItems.data, qty]);
  const total = rows.reduce((s, r) => s + (r.unitPrice ?? 0) * (parseNumber(r.qty) ?? 0), 0);
  /** W2-05: verified site quantity − accepted (and waiting) of the stream goes into the inputs; nothing is saved until "Lưu nháp". */
  const takeSite = async () => {
    if (!f.projectId) return a.setErr('Chọn dự án.');
    setFetchingSite(true);
    try {
      const s = await acceptanceApi.siteSuggestion(f.projectId, f.contractId ? Number(f.contractId) : null);
      const r = applySiteSuggestions(qty, s, rows.map(x => x.boqItemId));
      setQty(r.qty);
      if (r.filled) toast.success(`Đã điền khối lượng hiện trường cho ${r.filled} hạng mục – kiểm tra và sửa nếu cần.`);
      else toast.info('Không có khối lượng hiện trường đã xác nhận nào chưa nghiệm thu.');
    } catch (e) { a.setErr(e instanceof Error ? e.message : String(e)); } finally { setFetchingSite(false); }
  };
  const reason = overSiteReason.trim() || null;

  const save = () => {
    if (!f.projectId) return a.setErr('Chọn dự án.');
    if (needsContract && !f.contractId) return a.setErr('Nghiệm thu với chủ đầu tư / thầu phụ phải chọn hợp đồng.');
    if (lumpSum) {
      const sl = stageLines(stages);
      if (typeof sl === 'string') return a.setErr(sl);
      const left = contract.data!.currentValue - (contract.data!.lumpSumAccepted ?? 0);
      if (sl.reduce((s, l) => s + l.quantity, 0) > left + 1e-6) return a.setErr(`Giá trị đợt này vượt giá trị hợp đồng còn lại (${fmtNumber(left)}).`);
      const body = { acceptanceType: f.type, projectId: f.projectId, contractId: Number(f.contractId), wbsItemId: null, periodFrom: f.from || null, periodTo: f.to || null,
        acceptanceDate: f.date || null, lines: sl, rowVersion: initial?.rowVersion ?? null };
      void a.run(() => initial ? acceptanceApi.update(initial.id, body) : acceptanceApi.create(body), initial ? 'Đã cập nhật biên bản.' : 'Đã lập biên bản nghiệm thu.').then(r => r && onSaved?.(r));
      return;
    }
    const lines = rows.map(r => ({ boqItemId: r.boqItemId, quantity: parseNumber(r.qty) ?? 0, note: null })).filter(l => l.quantity !== 0);
    if (lines.some(l => l.quantity < 0)) return a.setErr('Khối lượng không được âm.');
    if (lines.length === 0) return a.setErr('Nhập khối lượng nghiệm thu cho ít nhất một hạng mục.');
    const over = rows.find(r => (parseNumber(r.qty) ?? 0) > r.limit - r.done + editingQty(r.boqItemId) + 1e-9);
    if (over && f.contractId) return a.setErr(`Hạng mục ${over.itemNo}: vượt khối lượng còn lại của hợp đồng.`);
    const body = { acceptanceType: f.type, projectId: f.projectId, contractId: f.contractId ? Number(f.contractId) : null, wbsItemId: initial?.wbsItemId ?? null, periodFrom: f.from || null, periodTo: f.to || null,
      acceptanceDate: f.date || null, lines, rowVersion: initial?.rowVersion ?? null, overSiteReason: reason };
    void a.run(() => initial ? acceptanceApi.update(initial.id, body) : acceptanceApi.create(body), initial ? 'Đã cập nhật biên bản.' : 'Đã lập biên bản nghiệm thu.').then(r => r && onSaved?.(r));
  };
  return (
    <Modal open={open} onClose={onClose} size="xl" title={initial ? `Sửa ${initial.acceptanceNo}` : 'Lập biên bản nghiệm thu'}
      description="Khối lượng lũy kế không được vượt khối lượng hợp đồng + phát sinh đã duyệt (kể cả các biên bản đang chờ duyệt)."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={save}>Lưu nháp</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      {a.errCode === 'ACCEPTANCE_EXCEEDS_SITE_QUANTITY' && <Alert tone="warning" className="mb-3" >Nếu khối lượng thực tế lớn hơn khối lượng hiện trường đã xác nhận, nhập lý do vượt bên dưới. Biên bản chỉ được lưu khi dự án cho phép vượt có người duyệt thứ hai (Chính sách nghiệm thu), và khi duyệt cần ít nhất hai người duyệt khác người lập.</Alert>}
      <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
        <Field label="Dự án" required className="sm:col-span-2"><ProjectPicker openOnly value={f.projectId} valueLabel={f.projectLabel}
          onChange={(id, l) => { setF({ ...f, projectId: id, projectLabel: l, contractId: '' }); setQty({}); }} /></Field>
        <Field label="Loại nghiệm thu" required><Select value={f.type} disabled={!!initial} onChange={e => { setF({ ...f, type: e.target.value, contractId: '' }); setQty({}); }}>
          {Object.entries(acceptanceType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Hợp đồng" required={needsContract} hint={needsContract ? undefined : 'Bỏ trống: nghiệm thu nội bộ theo BOQ, không phát sinh giá trị.'} className="sm:col-span-2">
          <Select value={f.contractId} disabled={!f.projectId || !!initial} onChange={e => { setF({ ...f, contractId: e.target.value }); setQty({}); }}>
            <option value="">{needsContract ? 'Chọn hợp đồng…' : '— Không theo hợp đồng —'}</option>
            {eligible.map(c => <option key={c.id} value={c.id}>{c.contractNo} – {c.partnerName}</option>)}
          </Select></Field>
        <Field label="Ngày nghiệm thu"><Input type="date" max={today()} value={f.date} onChange={e => setF({ ...f, date: e.target.value })} /></Field>
        <Field label="Kỳ từ ngày"><Input type="date" value={f.from} onChange={e => setF({ ...f, from: e.target.value })} /></Field>
        <Field label="Đến ngày"><Input type="date" value={f.to} onChange={e => setF({ ...f, to: e.target.value })} /></Field>
        {!lumpSum && <Field label="Lý do vượt khối lượng hiện trường đã xác nhận" className="sm:col-span-2 lg:col-span-3"
          hint="Chỉ nhập khi nghiệm thu nhiều hơn khối lượng hiện trường đã xác nhận; cần dự án cho phép và người duyệt thứ hai.">
          <Textarea aria-label="Lý do vượt khối lượng hiện trường" maxLength={1000} rows={2} value={overSiteReason} invalid={a.errCode === 'ACCEPTANCE_EXCEEDS_SITE_QUANTITY'}
            onChange={e => setOverSiteReason(e.target.value)} /></Field>}
      </div>
      {/* D6-04: a subcontract shows the site quantity verified for this contract (company rule acceptance.quantityCap) */}
      {!lumpSum && f.contractId && contract.data?.contractType === 'SUBCONTRACT' && <div className="mt-3"><ContractSiteOverviewPanel contractId={Number(f.contractId)} /></div>}
      {!lumpSum && f.projectId && <div className="mt-3 flex justify-end">
        <Button size="sm" variant="secondary" icon={<HardHat className="h-4 w-4" />} loading={fetchingSite} disabled={rows.length === 0} onClick={() => void takeSite()}>Lấy KL hiện trường</Button></div>}
      {lumpSum ? <LumpSumStages contract={contract.data!} stages={stages} onChange={setStages} /> : <div className="mt-4 overflow-x-auto rounded-lg border border-line">
        <table className="w-full text-sm">
          <caption className="sr-only">Khối lượng nghiệm thu đợt này</caption>
          <thead className="bg-slate-50 text-left text-ink-muted"><tr>
            <th scope="col" className="px-3 py-2">Hạng mục</th><th scope="col" className="px-3 py-2 text-right">{f.contractId ? 'KL hợp đồng' : 'KL BOQ'}</th>
            <th scope="col" className="px-3 py-2 text-right">Đã nghiệm thu</th><th scope="col" className="px-3 py-2 text-right">Đợt này</th>
            {f.contractId && <th scope="col" className="px-3 py-2 text-right">Thành tiền</th>}
          </tr></thead>
          <tbody>
            {rows.length === 0 && <tr><td colSpan={5} className="px-3 py-6 text-center text-ink-muted">{f.projectId ? (contract.isLoading || boqItems.isLoading ? 'Đang tải…' : 'Không có hạng mục.') : 'Chọn dự án để hiện hạng mục.'}</td></tr>}
            {rows.map(r => (
              <tr key={r.boqItemId} className="border-t border-line">
                <td className="px-3 py-2"><span className="font-medium">{r.itemNo}</span> {r.description} <span className="text-ink-muted">{r.uomCode}</span></td>
                <td className="px-3 py-2 text-right tabular-nums">{fmtNumber(r.limit)}</td>
                <td className="px-3 py-2 text-right tabular-nums">{f.contractId ? fmtNumber(r.done - editingQty(r.boqItemId)) : '—'}</td>
                <td className="px-3 py-2 text-right"><Input aria-label={`Khối lượng đợt này ${r.itemNo}`} inputMode="decimal" className="ml-auto w-28 text-right" value={r.qty}
                  onChange={e => setQty({ ...qty, [r.boqItemId]: e.target.value })} /></td>
                {f.contractId && <td className="px-3 py-2 text-right"><Money v={(r.unitPrice ?? 0) * (parseNumber(r.qty) ?? 0)} /></td>}
              </tr>
            ))}
          </tbody>
          {f.contractId && <tfoot><tr className="border-t border-line font-semibold"><td colSpan={4} className="px-3 py-2 text-right">Giá trị đợt này (chưa VAT)</td><td className="px-3 py-2 text-right"><Money v={total} /></td></tr></tfoot>}
        </table>
      </div>}
    </Modal>
  );
}

export function AcceptanceListPage({ view }: { view?: AcceptanceView }) {
  const nav = useNavigate();
  const { params: raw, update, toggleSort } = useListState();
  const params = view ? { ...raw, acceptanceType: view.acceptanceType } : raw;
  const q = useQuery({ queryKey: ['acceptances', params], queryFn: () => acceptanceApi.list(params), placeholderData: keepPreviousData });
  const [open, setOpen] = useState(false);
  const columns: Column<AcceptanceListItem>[] = [
    { key: 'no', header: 'Số biên bản', sortKey: 'acceptanceNo', cell: r => <span className="font-medium text-primary">{r.acceptanceNo}</span> },
    { key: 'type', header: 'Loại', cell: r => <div><p>{acceptanceType[r.acceptanceType]}</p><p className="text-xs text-ink-muted">{r.contractNo ? `${r.contractNo} · ${r.partnerName}` : 'Nội bộ'}</p></div> },
    { key: 'prj', header: 'Dự án', cell: r => r.projectCode, hideBelow: 'md' },
    { key: 'date', header: 'Ngày', sortKey: 'acceptanceDate', cell: r => fmtDate(r.acceptanceDate), hideBelow: 'md' },
    { key: 'amt', header: 'Giá trị', align: 'right', cell: r => r.isInternal ? '—' : <Money v={r.totalAmount} /> },
    { key: 'claim', header: 'Hồ sơ TT', cell: r => r.claimNo ?? '—', hideBelow: 'lg' },
    { key: 'st', header: 'Trạng thái', cell: r => <LabelBadge map={acceptanceStatus} status={r.status} dot /> },
  ];
  return (
    <>
      <PageHeader title={view?.title ?? 'Nghiệm thu khối lượng'} subtitle={view?.subtitle ?? 'Cơ sở duy nhất cho hồ sơ thanh toán: giá trị lấy theo đơn giá hợp đồng, ghi nhận chi phí/doanh thu thực hiện khi được duyệt.'}
        actions={<><ProcessMapButton module="acceptance" />{<>{view && <Link to="/acceptances" className="text-sm font-medium text-primary hover:underline">Tất cả biên bản (gồm nội bộ)</Link>}
          <Can perm={P.acp.manage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Lập biên bản</Button></Can></>}</>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm số biên bản, hợp đồng, đối tác…" label="Tìm biên bản" />
          {!view && <Select aria-label="Lọc loại" value={(params.acceptanceType as string) ?? ''} onChange={e => update({ acceptanceType: e.target.value })} className="md:w-56">
            <option value="">Mọi loại</option>{Object.entries(acceptanceType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>}
          <Select aria-label="Lọc trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="md:w-44">
            <option value="">Mọi trạng thái</option>{Object.entries(acceptanceStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select>
        </div>
        <DataTable caption="Danh sách biên bản nghiệm thu" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/acceptances/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          empty={<EmptyState icon={<ClipboardCheck className="h-6 w-6" />} title="Chưa có biên bản nghiệm thu" description="Lập biên bản theo hợp đồng thầu phụ / chủ đầu tư hoặc nghiệm thu nội bộ theo BOQ." />}
          mobileCard={r => <div><div className="flex justify-between gap-2"><p className="font-medium">{r.acceptanceNo}</p><LabelBadge map={acceptanceStatus} status={r.status} /></div>
            <p className="text-xs text-ink-muted">{r.projectCode} · {r.contractNo ?? 'Nội bộ'} · {fmtDate(r.acceptanceDate)}</p>{!r.isInternal && <p className="text-sm"><Money v={r.totalAmount} /></p>}</div>} />
      </Card>
      <AcceptanceFormDialog open={open} onClose={() => setOpen(false)} onSaved={x => nav(`/acceptances/${x.id}`)} defaultType={view?.acceptanceType} />
    </>
  );
}

export function AcceptanceDetailPage() {
  const id = Number(useParams().id);
  const q = useQuery({ queryKey: ['acceptance', id], queryFn: () => acceptanceApi.get(id) });
  const canManage = useCan(P.acp.manage);
  const canApprove = useCan(P.acp.approve);
  const [dlg, setDlg] = useState<null | 'edit' | 'submit' | 'cancel' | 'revoke'>(null);
  const act = useFinAction();
  useCrumb(`/acceptances/${id}`, q.data?.acceptanceNo);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const a = q.data;
  return (
    <>
      <PageHeader title={`Biên bản ${a.acceptanceNo}`}
        meta={<><LabelBadge map={acceptanceStatus} status={a.status} dot /><Badge>{acceptanceType[a.acceptanceType]}</Badge>{a.isInternal && <Badge tone="neutral">Nội bộ – không phát sinh giá trị</Badge>}</>}
        subtitle={<>Dự án <Link to={`/projects/${a.projectId}`} className="font-medium text-primary hover:underline">{a.projectCode}</Link>
          {a.contractId && <> · Hợp đồng <Link to={`/contracts/${a.contractId}`} className="font-medium text-primary hover:underline">{a.contractNo}</Link> – {a.partnerName}</>}</>}
        actions={<><DocumentTraceButton type="ACCEPTANCE" id={id} />{<>
          {canManage && a.status === 'DRAFT' && <>
            <Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setDlg('edit')}>Sửa</Button>
            <Button variant="secondary" icon={<Ban className="h-4 w-4" />} onClick={() => setDlg('cancel')}>Hủy</Button>
            <Button icon={<Send className="h-4 w-4" />} onClick={() => setDlg('submit')}>Trình duyệt</Button></>}
          {canApprove && a.status === 'APPROVED' && !a.claimId && <Button variant="secondary" icon={<Undo2 className="h-4 w-4" />} onClick={() => setDlg('revoke')}>Thu hồi</Button>}
        </>}</>} />
      {act.err && <Alert tone="danger" className="mb-4">{act.err}</Alert>}
      <QualityWarnings rule={a.qualityRule} issues={a.qualityWarnings} className="mb-4" />
      {(a.contractSite?.length ?? 0) > 0 && <div className="mb-4"><AcceptanceContractSite a={a} /></div>}
      <HoldPointWarnings enforcement={a.itpEnforcement} open={a.holdPointWarnings} className="mb-4" />
      {a.overSiteQuantity && <Alert tone="warning" className="mb-4">
        <p className="font-medium">Nghiệm thu vượt khối lượng hiện trường đã xác nhận – cần người duyệt thứ hai (ít nhất hai người duyệt khác người lập).</p>
        {a.overSiteReason && <p>Lý do: {a.overSiteReason}</p>}</Alert>}
      {!a.overSiteQuantity && a.overSiteReason && <p className="mb-4 text-sm text-ink-muted">Lý do vượt khối lượng hiện trường (đã nhập, hiện không vượt): {a.overSiteReason}</p>}
      {a.status === 'APPROVED' && !a.isInternal && (
        <Alert tone={a.ledgerIncurred === a.totalAmount ? 'success' : 'danger'} className="mb-4">
          Sổ thực hiện ({a.direction === 'REVENUE' ? 'doanh thu' : 'chi phí'}): <Money v={a.ledgerIncurred} /> {a.ledgerIncurred === a.totalAmount ? '— khớp giá trị biên bản.' : '— KHÔNG khớp giá trị biên bản.'}
        </Alert>)}
      <div className="grid gap-4 lg:grid-cols-3">
        <div className="space-y-4 lg:col-span-2">
          <Card><CardBody><dl className="grid gap-4 sm:grid-cols-3">
            <Info label="Ngày nghiệm thu">{fmtDate(a.acceptanceDate)}</Info>
            <Info label="Kỳ">{a.periodFrom || a.periodTo ? `${fmtDate(a.periodFrom)} – ${fmtDate(a.periodTo)}` : null}</Info>
            <Info label="Giá trị (chưa VAT)">{a.isInternal ? '—' : <Money v={a.totalAmount} strong />}</Info>
            <Info label="Người lập">{a.createdByName}</Info>
            <Info label="Ngày duyệt">{fmtDate(a.approvedAt)}</Info>
            <Info label="Hồ sơ thanh toán">{a.claimId ? <Link to={`/payment-claims/${a.claimId}`} className="text-primary hover:underline">{a.claimNo}</Link> : null}</Info>
          </dl></CardBody></Card>
          <Card>
            <CardHeader title="Khối lượng" />
            <div className="overflow-x-auto"><table className="w-full text-sm">
              <caption className="sr-only">Khối lượng nghiệm thu</caption>
              <thead className="bg-slate-50 text-left text-ink-muted"><tr>
                <th scope="col" className="px-3 py-2">{a.lines.every(l => l.boqItemId == null) ? 'Giai đoạn' : 'Hạng mục'}</th><th scope="col" className="px-3 py-2 text-right">{a.lines.every(l => l.boqItemId == null) ? 'Giá trị HĐ' : 'KL HĐ/BOQ'}</th><th scope="col" className="px-3 py-2 text-right">Trước</th>
                <th scope="col" className="px-3 py-2 text-right">Đợt này</th><th scope="col" className="px-3 py-2 text-right">Lũy kế</th><th scope="col" className="px-3 py-2 text-right">Thành tiền</th>
              </tr></thead>
              <tbody>{a.lines.map(l => (
                <tr key={l.id} className="border-t border-line">
                  <td className="px-3 py-2"><span className="font-medium">{l.itemNo}</span> {l.description} <span className="text-ink-muted">{l.uomCode}</span></td>
                  <td className="px-3 py-2 text-right tabular-nums">{fmtNumber(l.contractQuantity)}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{fmtNumber(l.previousQuantity)}</td>
                  <td className="px-3 py-2 text-right font-medium tabular-nums">{fmtNumber(l.currentQuantity)}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{fmtNumber(l.cumulativeQuantity)}</td>
                  <td className="px-3 py-2 text-right">{a.isInternal ? '—' : <Money v={l.amount} />}</td>
                </tr>))}</tbody>
              {!a.isInternal && !!a.adjustmentAmount && <tfoot><tr className="border-t border-line">
                <td className="px-3 py-2" colSpan={5}>Điều chỉnh theo báo giá trúng <span className="text-ink-muted">(chiết khấu / chi phí của hợp đồng, phân bổ theo giá trị nghiệm thu lũy kế)</span></td>
                <td className="px-3 py-2 text-right"><Money v={a.adjustmentAmount} /></td></tr></tfoot>}
            </table></div>
          </Card>
        </div>
        <div className="space-y-4">
          <ApprovalCard type="ACCEPTANCE" id={a.id} />
          <Card><CardBody><RecordTasksPanel entityName="acp.Acceptance" entityId={a.id} compact /></CardBody></Card>
        </div>
      </div>
      <AcceptanceFormDialog open={dlg === 'edit'} onClose={() => setDlg(null)} initial={a} />
      <ConfirmDialog open={dlg === 'submit'} title="Trình duyệt biên bản" confirmLabel="Trình duyệt" onClose={() => setDlg(null)}
        message="Khối lượng sẽ được kiểm tra lại với hợp đồng (gồm các biên bản đang chờ duyệt). Sau khi duyệt, giá trị được ghi vào sổ thực hiện của dự án."
        onConfirm={() => acceptanceApi.submit(a.id).then(() => act.run(async () => null, 'Đã trình duyệt.'))} />
      <ConfirmDialog open={dlg === 'cancel'} title="Hủy biên bản nháp" tone="danger" confirmLabel="Hủy biên bản" onClose={() => setDlg(null)}
        message="Biên bản nháp sẽ chuyển sang Đã hủy (không xóa)." onConfirm={() => acceptanceApi.cancel(a.id).then(() => act.run(async () => null, 'Đã hủy biên bản.'))} />
      <ConfirmDialog open={dlg === 'revoke'} title="Thu hồi biên bản đã duyệt" tone="danger" confirmLabel="Thu hồi" requireReason onClose={() => setDlg(null)}
        message="Bút toán thực hiện sẽ được đảo và khối lượng đã nghiệm thu của hợp đồng được trả lại. Không thể thu hồi biên bản đã đưa vào hồ sơ thanh toán."
        onConfirm={r => acceptanceApi.revoke(a.id, r).then(() => act.run(async () => null, 'Đã thu hồi biên bản.'))} />
    </>
  );
}
