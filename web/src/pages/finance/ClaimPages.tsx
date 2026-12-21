import { useEffect, useLayoutEffect, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { Ban, BadgeCheck, Edit3, FileText, Plus, Send, XCircle } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { ProjectPicker } from '../../components/EntityPicker';
import { Can } from '../../components/Can';
import { useCan } from '../../hooks/usePermission';
import { useListState } from '../../hooks/useListState';
import { useDebounce } from '../../hooks/useDebounce';
import { ApprovalCard, Info, today } from '../../modules/purchasing/shared';
import { Figures, Money } from '../../modules/finance/shared';
import { useFinAction } from '../../modules/finance/hooks';
import { acceptanceApi, claimApi } from '../../services/financeApi';
import { contractApi } from '../../services/procurementApi';
import { HttpError } from '../../services/http';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { ClaimDetail, ClaimListItem } from '../../types/finance';
import { P } from '../../types/permissions';
import { fmtDate, parseNumber } from '../../utils/format';
import type { ClaimView } from '../../modules/finance/views';
import { ClaimChecklistCard } from './ClaimDocumentPages';
import { claimStatus, contractDirection, payableStatus, receivableStatus } from '../../utils/labels';
import { ProcessMapButton, DocumentTraceButton } from '../../modules/processCenter/ProcessButtons';

/** Create / edit a payment claim from approved, unclaimed acceptances; figures are previewed by the server (single source of the computation). */
export function ClaimFormDialog({ open, onClose, initial, onSaved, contractTypes }: { open: boolean; onClose: () => void; initial?: ClaimDetail; onSaved?: (c: ClaimDetail) => void; contractTypes?: string[] }) {
  const [f, setF] = useState({ projectId: null as number | null, projectLabel: null as string | null, contractId: '', date: today(), advance: '', deductions: '' });
  const [picked, setPicked] = useState<number[]>([]);
  const a = useFinAction(onClose);
  useLayoutEffect(() => {
    if (!open) return;
    a.setErr(undefined);
    if (initial) {
      setF({ projectId: initial.projectId, projectLabel: `${initial.projectCode} – ${initial.projectName}`, contractId: String(initial.contractId), date: initial.claimDate,
        advance: String(initial.advanceRecovery), deductions: initial.deductions ? String(initial.deductions) : '' });
      setPicked(initial.acceptances.map(x => x.acceptanceId));
    } else { setF({ projectId: null, projectLabel: null, contractId: '', date: today(), advance: '', deductions: '' }); setPicked([]); }
  }, [open, initial]); // eslint-disable-line react-hooks/exhaustive-deps
  const contracts = useQuery({ queryKey: ['contracts', 'for-claim', f.projectId], enabled: open && !!f.projectId, queryFn: () => contractApi.list({ projectId: f.projectId!, pageSize: 100 }) });
  const eligible = (contracts.data?.items ?? []).filter(c => ['ACTIVE', 'COMPLETED'].includes(c.status) && (!contractTypes || contractTypes.includes(c.contractType)));
  const accs = useQuery({
    queryKey: ['acceptances', 'unclaimed', f.contractId], enabled: open && !!f.contractId,
    queryFn: () => acceptanceApi.list({ contractId: Number(f.contractId), status: 'APPROVED', unclaimed: true, pageSize: 100 }),
  });
  const available = [...(initial?.acceptances.map(x => ({ id: x.acceptanceId, acceptanceNo: x.acceptanceNo, acceptanceDate: x.acceptanceDate, totalAmount: x.amount })) ?? []),
    ...(accs.data?.items ?? []).filter(x => !initial?.acceptances.some(y => y.acceptanceId === x.id))];
  const body = { contractId: Number(f.contractId), claimDate: f.date || null, acceptanceIds: picked, advanceRecovery: f.advance === '' ? null : parseNumber(f.advance),
    deductions: f.deductions === '' ? null : parseNumber(f.deductions), rowVersion: initial?.rowVersion ?? null };
  const key = useDebounce(JSON.stringify(body), 300);
  const debounced = JSON.parse(key) as typeof body;
  // Gate on the debounced body itself: right after picking, the live state is ready but the debounced one may still be empty.
  const preview = useQuery({
    queryKey: ['claim-preview', key], enabled: open && debounced.contractId > 0 && debounced.acceptanceIds.length > 0 && picked.length > 0, retry: false,
    queryFn: () => claimApi.preview(debounced),
  });
  useEffect(() => { if (!f.contractId) setPicked([]); }, [f.contractId]);
  const save = () => {
    if (!f.contractId) return a.setErr('Chọn hợp đồng.');
    if (picked.length === 0) return a.setErr('Chọn ít nhất một biên bản nghiệm thu đã duyệt.');
    void a.run(() => initial ? claimApi.update(initial.id, body) : claimApi.create(body), initial ? 'Đã cập nhật hồ sơ.' : 'Đã lập hồ sơ thanh toán.').then(r => r && onSaved?.(r));
  };
  const p = preview.data;
  return (
    <Modal open={open} onClose={onClose} size="xl" title={initial ? `Sửa ${initial.claimNo}` : 'Lập hồ sơ thanh toán'}
      description="Mỗi biên bản nghiệm thu chỉ được đưa vào một hồ sơ. Tạm ứng thu hồi không vượt số tạm ứng đã chi còn lại."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={save}>Lưu nháp</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Dự án" required><ProjectPicker value={f.projectId} valueLabel={f.projectLabel} onChange={(id, l) => setF({ ...f, projectId: id, projectLabel: l, contractId: '' })} /></Field>
        <Field label="Hợp đồng" required><Select value={f.contractId} disabled={!f.projectId || !!initial} onChange={e => setF({ ...f, contractId: e.target.value })}>
          <option value="">Chọn hợp đồng…</option>{eligible.map(c => <option key={c.id} value={c.id}>{c.contractNo} – {c.partnerName} ({contractDirection[c.direction]})</option>)}</Select></Field>
        <Field label="Ngày hồ sơ"><Input type="date" max={today()} value={f.date} onChange={e => setF({ ...f, date: e.target.value })} /></Field>
        <div className="grid grid-cols-2 gap-3">
          <Field label="Thu hồi tạm ứng" hint="Bỏ trống: theo tỷ lệ hợp đồng"><Input inputMode="decimal" value={f.advance} onChange={e => setF({ ...f, advance: e.target.value })} /></Field>
          <Field label="Khấu trừ khác"><Input inputMode="decimal" value={f.deductions} onChange={e => setF({ ...f, deductions: e.target.value })} /></Field>
        </div>
      </div>
      <fieldset className="mt-4">
        <legend className="mb-2 text-sm font-medium text-ink">Biên bản nghiệm thu đã duyệt, chưa thanh toán</legend>
        {!f.contractId ? <p className="text-sm text-ink-muted">Chọn hợp đồng để hiện biên bản.</p> : available.length === 0 ? <p className="text-sm text-ink-muted">{accs.isLoading ? 'Đang tải…' : 'Không còn biên bản nào chưa thanh toán.'}</p> : (
          <ul className="divide-y divide-line rounded-lg border border-line">{available.map(x => (
            <li key={x.id}><label className="flex cursor-pointer items-center gap-3 px-3 py-2 text-sm">
              <input type="checkbox" className="h-4 w-4" checked={picked.includes(x.id)} onChange={e => setPicked(e.target.checked ? [...picked, x.id] : picked.filter(y => y !== x.id))} />
              <span className="flex-1"><span className="font-medium">{x.acceptanceNo}</span> · {fmtDate(x.acceptanceDate)}</span><Money v={x.totalAmount} />
            </label></li>))}</ul>)}
      </fieldset>
      {picked.length > 0 && (
        <div className="mt-4 rounded-lg border border-line p-3">
          {preview.error ? <Alert tone="danger">{preview.error instanceof HttpError ? preview.error.message : String(preview.error)}</Alert> : !p ? <p className="text-sm text-ink-muted">Đang tính…</p> : (
            <Figures rows={[
              { label: 'Giá trị nghiệm thu', value: p.grossAmount },
              { label: `Thu hồi tạm ứng (còn ${new Intl.NumberFormat('vi-VN').format(p.advanceOutstanding)})`, value: p.advanceRecovery, negative: true },
              { label: 'Giữ lại bảo hành', value: p.retentionAmount, negative: true },
              { label: 'Khấu trừ khác', value: p.deductions, negative: true },
              { label: 'VAT', value: p.vatAmount },
              { label: 'Đề nghị thanh toán', value: p.netAmount, strong: true },
            ]} />)}
        </div>)}
    </Modal>
  );
}

export function ClaimListPage({ view }: { view?: ClaimView }) {
  const nav = useNavigate();
  const { params: raw, update, toggleSort } = useListState();
  const params = view ? { ...raw, ...view.fixed } : raw;
  const q = useQuery({ queryKey: ['claims', params], queryFn: () => claimApi.list(params), placeholderData: keepPreviousData });
  const [open, setOpen] = useState(false);
  const columns: Column<ClaimListItem>[] = [
    { key: 'no', header: 'Số hồ sơ', sortKey: 'claimNo', cell: r => <div><p className="font-medium text-primary">{r.claimNo}</p><p className="text-xs text-ink-muted">Đợt {r.periodNo}</p></div> },
    { key: 'ctr', header: 'Hợp đồng', cell: r => <div><p>{r.contractNo}</p><p className="text-xs text-ink-muted">{r.partnerName}</p></div> },
    { key: 'dir', header: 'Chiều', cell: r => <Badge tone={r.direction === 'RECEIVABLE' ? 'success' : 'neutral'}>{r.direction === 'RECEIVABLE' ? 'Thu (CĐT)' : 'Chi (thầu phụ/NCC)'}</Badge>, hideBelow: 'lg' },
    { key: 'date', header: 'Ngày', sortKey: 'claimDate', cell: r => fmtDate(r.claimDate), hideBelow: 'md' },
    { key: 'net', header: 'Đề nghị', sortKey: 'netAmount', align: 'right', cell: r => <Money v={r.netAmount} /> },
    { key: 'cert', header: 'Xác nhận', align: 'right', cell: r => r.certifiedAmount == null ? '—' : <Money v={r.certifiedAmount} />, hideBelow: 'md' },
    { key: 'st', header: 'Trạng thái', cell: r => <LabelBadge map={claimStatus} status={r.status} dot /> },
  ];
  return (
    <>
      <PageHeader title={view?.title ?? 'Hồ sơ thanh toán'} subtitle={view?.subtitle ?? 'Tập hợp mọi đề nghị thanh toán (thầu phụ, chủ đầu tư…) lập từ biên bản nghiệm thu đã duyệt; khi được xác nhận sẽ tạo công nợ phải trả / phải thu.'}
        actions={<><ProcessMapButton module="acceptance" />{<>{view && <Link to="/payment-claims" className="text-sm font-medium text-primary hover:underline">Hồ sơ thanh toán tập trung</Link>}
          <Can perm={P.acp.claimManage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>{view ? 'Lập đề nghị' : 'Lập hồ sơ'}</Button></Can></>}</>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm số hồ sơ, hợp đồng, đối tác…" label="Tìm hồ sơ" />
          {!view && <Select aria-label="Lọc chiều" value={(params.direction as string) ?? ''} onChange={e => update({ direction: e.target.value })} className="md:w-44">
            <option value="">Thu và chi</option><option value="RECEIVABLE">Thu (chủ đầu tư)</option><option value="PAYABLE">Chi (thầu phụ / nhà cung cấp)</option></Select>}
          <Select aria-label="Lọc trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="md:w-44">
            <option value="">Mọi trạng thái</option>{Object.entries(claimStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select>
        </div>
        <DataTable caption="Danh sách hồ sơ thanh toán" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/payment-claims/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          empty={<EmptyState icon={<FileText className="h-6 w-6" />} title="Chưa có hồ sơ thanh toán" description="Hồ sơ được lập từ các biên bản nghiệm thu đã duyệt của một hợp đồng." />}
          mobileCard={r => <div><div className="flex justify-between gap-2"><p className="font-medium">{r.claimNo} · đợt {r.periodNo}</p><LabelBadge map={claimStatus} status={r.status} /></div>
            <p className="text-xs text-ink-muted">{r.contractNo} · {r.partnerName}</p><p className="text-sm"><Money v={r.netAmount} /></p></div>} />
      </Card>
      <ClaimFormDialog open={open} onClose={() => setOpen(false)} onSaved={c => nav(`/payment-claims/${c.id}`)} contractTypes={view?.contractTypes} />
    </>
  );
}

function CertifyDialog({ claim, open, onClose }: { claim: ClaimDetail; open: boolean; onClose: () => void }) {
  const a = useFinAction(onClose);
  const [f, setF] = useState({ amount: '', date: today() });
  useLayoutEffect(() => { if (open) { setF({ amount: String(claim.netAmount), date: today() }); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const submit = () => {
    const v = parseNumber(f.amount);
    if (v == null || v <= 0 || v > claim.netAmount) return a.setErr('Giá trị xác nhận phải > 0 và không vượt giá trị đề nghị.');
    void a.run(() => claimApi.certify(claim.id, { certifiedAmount: v, certifiedDate: f.date || null }), 'Đã ghi nhận xác nhận của chủ đầu tư – công nợ phải thu đã tạo.');
  };
  return (
    <Modal open={open} onClose={onClose} size="sm" title="Chủ đầu tư xác nhận thanh toán" description="Ghi theo văn bản xác nhận của chủ đầu tư; công nợ phải thu được tạo theo giá trị này."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={submit}>Ghi nhận</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="space-y-4">
        <Field label="Giá trị xác nhận" required hint={`Đề nghị: ${new Intl.NumberFormat('vi-VN').format(claim.netAmount)}`}><Input inputMode="decimal" value={f.amount} onChange={e => setF({ ...f, amount: e.target.value })} /></Field>
        <Field label="Ngày xác nhận"><Input type="date" min={claim.claimDate} max={today()} value={f.date} onChange={e => setF({ ...f, date: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

export function ClaimDetailPage() {
  const id = Number(useParams().id);
  const q = useQuery({ queryKey: ['claim', id], queryFn: () => claimApi.get(id) });
  const canManage = useCan(P.acp.claimManage);
  const canCertify = useCan(P.acp.claimCertify);
  const [dlg, setDlg] = useState<null | 'edit' | 'submit' | 'cancel' | 'certify' | 'reject'>(null);
  const act = useFinAction();
  useCrumb(`/payment-claims/${id}`, q.data?.claimNo);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const c = q.data;
  const revenue = c.direction === 'RECEIVABLE';
  const debtLink = c.payableId ? `/payables/${c.payableId}` : c.receivableId ? `/receivables/${c.receivableId}` : null;
  return (
    <>
      <PageHeader title={`Hồ sơ thanh toán ${c.claimNo}`}
        meta={<><LabelBadge map={claimStatus} status={c.status} dot /><Badge>Đợt {c.periodNo}</Badge><Badge tone={revenue ? 'success' : 'neutral'}>{revenue ? 'Thu từ chủ đầu tư' : 'Trả thầu phụ / NCC'}</Badge></>}
        subtitle={<>Hợp đồng <Link to={`/contracts/${c.contractId}`} className="font-medium text-primary hover:underline">{c.contractNo}</Link> (<Link to={`/contracts/${c.contractId}/reconciliation`} className="text-primary hover:underline">đối chiếu</Link>) – {c.partnerName} · Dự án <Link to={`/projects/${c.projectId}`} className="text-primary hover:underline">{c.projectCode}</Link></>}
        actions={<><DocumentTraceButton type="PAYMENT_CLAIM" id={id} />{<>
          {canManage && c.status === 'DRAFT' && <>
            <Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setDlg('edit')}>Sửa</Button>
            <Button variant="secondary" icon={<Ban className="h-4 w-4" />} onClick={() => setDlg('cancel')}>Hủy</Button>
            <Button icon={<Send className="h-4 w-4" />} onClick={() => setDlg('submit')}>Trình duyệt</Button></>}
          {canCertify && c.status === 'SUBMITTED' && <>
            <Button variant="secondary" icon={<XCircle className="h-4 w-4" />} onClick={() => setDlg('reject')}>CĐT từ chối</Button>
            <Button icon={<BadgeCheck className="h-4 w-4" />} onClick={() => setDlg('certify')}>CĐT xác nhận</Button></>}
        </>}</>} />
      {act.err && <Alert tone="danger" className="mb-4">{act.err}</Alert>}
      {c.status === 'SUBMITTED' && <Alert tone="info" className="mb-4">Hồ sơ đã được duyệt nội bộ và gửi chủ đầu tư. Công nợ phải thu chỉ được tạo khi ghi nhận văn bản xác nhận của chủ đầu tư.</Alert>}
      <div className="grid gap-4 lg:grid-cols-3">
        <div className="space-y-4 lg:col-span-2">
          <Card><CardHeader title="Giá trị thanh toán" /><CardBody>
            <Figures rows={[
              { label: 'Giá trị nghiệm thu', value: c.grossAmount },
              { label: `Thu hồi tạm ứng (HĐ ${c.advancePercent}%)`, value: c.advanceRecovery, negative: true },
              { label: `Giữ lại bảo hành (${c.retentionPercent}%)`, value: c.retentionAmount, negative: true },
              { label: 'Khấu trừ khác', value: c.deductions, negative: true },
              { label: `VAT (${c.vatRate}%)`, value: c.vatAmount },
              { label: 'Đề nghị thanh toán', value: c.netAmount, strong: true },
              ...(c.certifiedAmount != null ? [{ label: `Được xác nhận (${fmtDate(c.certifiedDate)})`, value: c.certifiedAmount, strong: true }] : []),
            ]} />
          </CardBody></Card>
          <ClaimChecklistCard claim={c} canManage={canManage} />
          <Card><CardHeader title="Biên bản nghiệm thu" />
            <ul className="divide-y divide-line">{c.acceptances.map(x => (
              <li key={x.acceptanceId} className="flex items-center justify-between px-4 py-2 text-sm">
                <Link to={`/acceptances/${x.acceptanceId}`} className="font-medium text-primary hover:underline">{x.acceptanceNo}</Link>
                <span className="text-ink-muted">{fmtDate(x.acceptanceDate)}</span><Money v={x.amount} />
              </li>))}</ul>
          </Card>
        </div>
        <div className="space-y-4">
          <Card><CardBody><dl className="space-y-3">
            <Info label="Ngày hồ sơ">{fmtDate(c.claimDate)}</Info>
            <Info label="Giá trị hợp đồng"><Money v={c.contractValue} /></Info>
            <Info label="Người lập">{c.createdByName}</Info>
            <Info label={revenue ? 'Công nợ phải thu' : 'Công nợ phải trả'}>{debtLink ? <span className="flex flex-wrap items-center gap-2">
              <Link to={debtLink} className="text-primary hover:underline">{c.payableNo ?? c.receivableNo}</Link>
              {c.debtStatus && <LabelBadge map={revenue ? receivableStatus : payableStatus} status={c.debtStatus} />}
              <span className="text-xs text-ink-muted">{revenue ? 'đã thu' : 'đã trả'} {new Intl.NumberFormat('vi-VN').format(c.debtSettled ?? 0)}</span></span> : null}</Info>
          </dl></CardBody></Card>
          <ApprovalCard type="PAYMENT_CLAIM" id={c.id} />
        </div>
      </div>
      <ClaimFormDialog open={dlg === 'edit'} onClose={() => setDlg(null)} initial={c} />
      <CertifyDialog claim={c} open={dlg === 'certify'} onClose={() => setDlg(null)} />
      <ConfirmDialog open={dlg === 'submit'} title="Trình duyệt hồ sơ" confirmLabel="Trình duyệt" onClose={() => setDlg(null)}
        message={(c.documentsMissing > 0 ? `Lưu ý: còn thiếu ${c.documentsMissing} chứng từ bắt buộc – hệ thống sẽ từ chối trình duyệt. ` : '') + (revenue ? 'Sau khi duyệt nội bộ, hồ sơ chuyển sang "Đã gửi CĐT" để chờ xác nhận.' : 'Sau khi duyệt, hồ sơ được xác nhận và tạo công nợ phải trả để đưa vào kế hoạch chi.')}
        onConfirm={() => claimApi.submit(c.id).then(() => act.run(async () => null, 'Đã trình duyệt.'))} />
      <ConfirmDialog open={dlg === 'cancel'} title="Hủy hồ sơ nháp" tone="danger" confirmLabel="Hủy hồ sơ" onClose={() => setDlg(null)}
        message="Các biên bản nghiệm thu được trả lại để đưa vào hồ sơ khác." onConfirm={() => claimApi.cancel(c.id).then(() => act.run(async () => null, 'Đã hủy hồ sơ.'))} />
      <ConfirmDialog open={dlg === 'reject'} title="Chủ đầu tư từ chối hồ sơ" tone="danger" confirmLabel="Ghi nhận từ chối" requireReason onClose={() => setDlg(null)}
        message="Hồ sơ chuyển sang Từ chối; các biên bản nghiệm thu được trả lại để lập hồ sơ mới."
        onConfirm={r => claimApi.investorReject(c.id, r).then(() => act.run(async () => null, 'Đã ghi nhận từ chối.'))} />
    </>
  );
}
