import { useEffect, useRef, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Ban, Edit3, Plus, Send, Zap } from 'lucide-react';
import { Alert, Button, Card, CardBody, EmptyState, ErrorState, Field, Input, PageLoader, Select, Textarea, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { ProjectPicker } from '../../components/EntityPicker';
import { PartnerPicker } from '../../components/PartnerPicker';
import { useCan } from '../../hooks/usePermission';
import { useListState } from '../../hooks/useListState';
import { ApprovalCard, Info, today } from '../../modules/purchasing/shared';
import { clearEditedErrors, expenseFormErrors, type ExpenseForm } from '../../modules/finance/expenses';
import { useIdempotencyKey } from '../../modules/finance/hooks';
import { boqApi } from '../../services/commercialApi';
import { expenseApi } from '../../services/financeApi';
import { HttpError } from '../../services/http';
import { useAuth } from '../../stores/authStore';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { ExpenseRequestDetail, ExpenseRequestListItem } from '../../types/finance';
import { P } from '../../types/permissions';
import { fmtDate, fmtMoney, parseNumber } from '../../utils/format';
import { expenseCategory, expenseStatus, payableStatus } from '../../utils/labels';
import { ProcessMapButton } from '../../modules/processCenter/ProcessButtons';

const invoiceLabel = (series: string | null, no: string | null) => (no ? (series ? `${series}/${no}` : no) : null);

// ------------------------------------------------------------------ list
export default function ExpenseListPage() {
  const nav = useNavigate();
  const canCreate = useCan(P.fin.expenseCreate);
  const { params, update, toggleSort } = useListState();
  const q = useQuery({ queryKey: ['expense-requests', params], queryFn: () => expenseApi.list(params), placeholderData: keepPreviousData });
  const columns: Column<ExpenseRequestListItem>[] = [
    { key: 'no', header: 'Số', sortKey: 'requestNo', cell: r => <div><p className="font-medium text-primary">{r.requestNo}</p><p className="text-xs text-ink-muted">{expenseCategory[r.category] ?? r.category}</p></div> },
    { key: 'desc', header: 'Nội dung', cell: r => <div className="max-w-xs"><p className="truncate">{r.description}</p><p className="truncate text-xs text-ink-muted">{r.partnerName}{r.invoiceNo ? ` · HĐ ${r.invoiceNo}` : ''}</p></div> },
    { key: 'prj', header: 'Dự án', cell: r => (r.projectId ? <div className="max-w-[12rem]"><p className="truncate">{r.projectName}</p><p className="text-xs text-ink-muted">{r.projectCode}</p></div> : <span className="text-ink-muted">Chi phí chung</span>), hideBelow: 'lg' },
    { key: 'date', header: 'Ngày phát sinh', sortKey: 'expenseDate', cell: r => fmtDate(r.expenseDate), hideBelow: 'md' },
    { key: 'amt', header: 'Số tiền', sortKey: 'totalAmount', align: 'right', cell: r => <span className="whitespace-nowrap tabular-nums">{fmtMoney(r.totalAmount)}</span> },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => <LabelBadge map={expenseStatus} status={r.status} dot /> },
  ];
  return (
    <>
      <PageHeader title="Phiếu yêu cầu thanh toán chi phí"
        subtitle="Điện, nước, điện thoại, thuê mặt bằng, nhiên liệu, chi phí nhỏ lẻ không qua đơn hàng hay hợp đồng. Phiếu được duyệt thành công nợ phải trả và (nếu thuộc dự án) chi phí thực tế của dự án; tiền chi qua kế hoạch thanh toán và lệnh chi."
        actions={<><ProcessMapButton module="cash" />{canCreate && <Button icon={<Plus className="h-4 w-4" />} onClick={() => nav('/expense-requests/new')}>Lập phiếu</Button>}</>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo số phiếu, nội dung, số hóa đơn, đơn vị nhận…" label="Tìm phiếu chi phí" />
          <Select aria-label="Lọc theo loại chi phí" value={(params.category as string) ?? ''} onChange={e => update({ category: e.target.value })} className="md:w-48">
            <option value="">Mọi loại chi phí</option>{Object.entries(expenseCategory).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </Select>
          <Select aria-label="Lọc theo trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="md:w-44">
            <option value="">Mọi trạng thái</option>{Object.entries(expenseStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select>
          {q.data && <p className="text-sm text-ink-muted md:ml-auto">{q.data.total.toLocaleString('vi-VN')} phiếu</p>}
        </div>
        <DataTable caption="Danh sách phiếu yêu cầu thanh toán chi phí" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/expense-requests/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          empty={<EmptyState icon={<Zap className="h-6 w-6" />} title="Chưa có phiếu" description="Lập phiếu cho hóa đơn điện, nước, thuê nhà, nhiên liệu… cần thanh toán." />}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="font-medium">{r.requestNo}</p><LabelBadge map={expenseStatus} status={r.status} /></div>
              <p className="truncate text-sm">{r.description}</p>
              <p className="truncate text-xs text-ink-muted">{expenseCategory[r.category]} · {r.partnerName} · {r.projectCode ?? 'Chi phí chung'}</p>
              <p className="mt-1 text-sm tabular-nums">{fmtMoney(r.totalAmount)}</p>
            </div>
          )} />
      </Card>
    </>
  );
}

// ------------------------------------------------------------------ form
const emptyForm = (): ExpenseForm => ({
  overhead: false, projectId: null, projectLabel: null, partnerId: null, partnerLabel: null, category: '', costCodeId: '', expenseDate: today(), periodFrom: '', periodTo: '',
  dueDate: '', invoiceSeries: '', invoiceNo: '', invoiceDate: '', description: '', subtotal: '', vat: '',
});

export function ExpenseFormPage() {
  const routeId = useParams().id;
  const editId = routeId ? Number(routeId) : null;
  const [sp] = useSearchParams();
  const nav = useNavigate();
  const qc = useQueryClient();
  const existing = useQuery({ queryKey: ['expense-request', editId], queryFn: () => expenseApi.get(editId!), enabled: editId != null });
  const costCodes = useQuery({ queryKey: ['cost-codes'], queryFn: boqApi.costCodes, staleTime: 300_000 });
  const [f, setF] = useState<ExpenseForm>(() => ({ ...emptyForm(), projectId: sp.get('projectId') ? Number(sp.get('projectId')) : null }));
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  // M-18: one Idempotency-Key per form; a second click while saving is ignored
  const idem = useIdempotencyKey();
  const saving = useRef(false);
  const r = existing.data;
  useCrumb(editId ? `/expense-requests/${editId}` : '/expense-requests/new', editId ? r?.requestNo : 'Lập phiếu');
  useEffect(() => {
    if (!r) return;
    setF({
      overhead: r.projectId == null, projectId: r.projectId, projectLabel: r.projectId ? `${r.projectCode} – ${r.projectName}` : null, partnerId: r.partnerId,
      partnerLabel: r.partnerName, category: r.category, costCodeId: r.costCodeId ? String(r.costCodeId) : '', expenseDate: r.expenseDate, periodFrom: r.periodFrom ?? '',
      periodTo: r.periodTo ?? '', dueDate: r.dueDate ?? '', invoiceSeries: r.invoiceSeries ?? '', invoiceNo: r.invoiceNo ?? '', invoiceDate: r.invoiceDate ?? '',
      description: r.description, subtotal: String(r.subtotalAmount), vat: String(r.vatAmount),
    });
  }, [r]);
  if (editId && existing.isLoading) return <PageLoader />;
  if (editId && (existing.error || !r)) return <ErrorState error={existing.error} onRetry={() => existing.refetch()} />;
  if (r && r.status !== 'DRAFT') return <Alert tone="warning">Chỉ sửa phiếu ở trạng thái Nháp.</Alert>;

  const set = (patch: Partial<ExpenseForm>) => {
    setF(x => ({ ...x, ...patch }));
    setErrs(e => clearEditedErrors(e, Object.keys(patch) as (keyof ExpenseForm)[]));
  };
  const subtotal = parseNumber(f.subtotal) ?? 0;
  const vat = parseNumber(f.vat) ?? 0;
  const save = async () => {
    const fe = expenseFormErrors(f, today());
    setErrs(fe);
    if (Object.keys(fe).length) return;
    if (saving.current) return;
    saving.current = true;
    setBusy(true);
    try {
      const input = {
        projectId: f.overhead ? null : f.projectId, partnerId: f.partnerId!, category: f.category, costCodeId: f.costCodeId ? Number(f.costCodeId) : null,
        requestDate: r?.requestDate ?? null, expenseDate: f.expenseDate || null, periodFrom: f.periodFrom || null, periodTo: f.periodTo || null, dueDate: f.dueDate || null,
        invoiceSeries: f.invoiceSeries.trim() || null, invoiceNo: f.invoiceNo.trim() || null, invoiceDate: f.invoiceDate || null, description: f.description.trim(),
        subtotalAmount: subtotal, vatAmount: vat, rowVersion: r?.rowVersion ?? null,
      };
      const saved = editId ? await expenseApi.update(editId, input) : await expenseApi.create(input, idem.key);
      qc.setQueryData(['expense-request', saved.id], saved);
      qc.invalidateQueries({ queryKey: ['expense-requests'] });
      toast.success(editId ? 'Đã lưu phiếu.' : `Đã lập phiếu ${saved.requestNo}.`);
      nav(`/expense-requests/${saved.id}`);
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { saving.current = false; setBusy(false); }
  };

  return (
    <>
      <PageHeader title={editId ? `Sửa phiếu ${r?.requestNo}` : 'Lập phiếu yêu cầu thanh toán chi phí'}
        subtitle="Một phiếu cho một hóa đơn / một đơn vị nhận tiền. Hàng hóa mua theo đơn hàng hoặc hợp đồng thanh toán qua chứng từ của đơn hàng / hợp đồng, không lập ở đây."
        actions={<><Button variant="secondary" onClick={() => nav(editId ? `/expense-requests/${editId}` : '/expense-requests')}>Hủy bỏ</Button>
          <Button onClick={save} loading={busy}>Lưu nháp</Button></>} />
      {errs._ && <Alert tone="danger" className="mb-4">{errs._}</Alert>}
      <Card><CardBody>
        <div className="grid gap-4 md:grid-cols-2">
          <fieldset className="md:col-span-2">
            <legend className="mb-2 text-sm font-medium">Phạm vi chi phí</legend>
            <div className="flex flex-wrap gap-4 text-sm">
              <label className="flex items-center gap-2"><input type="radio" name="scope" checked={!f.overhead} disabled={!!editId} onChange={() => set({ overhead: false })} />Chi phí của dự án</label>
              <label className="flex items-center gap-2"><input type="radio" name="scope" checked={f.overhead} disabled={!!editId} onChange={() => set({ overhead: true, projectId: null, projectLabel: null })} />Chi phí chung của công ty</label>
            </div>
          </fieldset>
          {!f.overhead && (
            <Field label="Dự án" required error={errs.projectId} className="md:col-span-2">
              {editId ? <Input value={f.projectLabel ?? ''} disabled /> : <ProjectPicker openOnly value={f.projectId} valueLabel={f.projectLabel} onChange={(id, l) => set({ projectId: id, projectLabel: l })} />}
            </Field>)}
          <Field label="Đơn vị nhận tiền" required error={errs.partnerId} hint="Điện lực, cấp nước, chủ nhà, cây xăng… (khai báo trong Đối tác nếu chưa có)">
            <PartnerPicker value={f.partnerId} valueLabel={f.partnerLabel} onChange={(id, l) => set({ partnerId: id, partnerLabel: l })} />
          </Field>
          <Field label="Loại chi phí" required error={errs.category}>
            <Select value={f.category} onChange={e => set({ category: e.target.value })}>
              <option value="">— Chọn —</option>{Object.entries(expenseCategory).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
            </Select>
          </Field>
          <Field label="Nội dung" required error={errs.description} className="md:col-span-2">
            <Textarea rows={2} value={f.description} onChange={e => set({ description: e.target.value })} maxLength={1000} placeholder="VD: Tiền điện công trường tháng 11" />
          </Field>
          <Field label="Ngày phát sinh" required error={errs.expenseDate} hint="Ngày ghi nhận chi phí vào dự án"><Input type="date" value={f.expenseDate} onChange={e => set({ expenseDate: e.target.value })} /></Field>
          <Field label="Mã chi phí" error={errs.costCodeId}>
            <Select value={f.costCodeId} onChange={e => set({ costCodeId: e.target.value })}>
              <option value="">—</option>{costCodes.data?.filter(c => c.isActive).map(c => <option key={c.id} value={c.id}>{c.costCode} {c.costName}</option>)}
            </Select>
          </Field>
          <Field label="Kỳ sử dụng từ" error={errs.periodFrom}><Input type="date" value={f.periodFrom} onChange={e => set({ periodFrom: e.target.value })} /></Field>
          <Field label="đến" error={errs.periodTo}><Input type="date" value={f.periodTo} onChange={e => set({ periodTo: e.target.value })} /></Field>
        </div>
        <h3 className="mb-2 mt-6 text-sm font-semibold">Hóa đơn (nếu có)</h3>
        <div className="grid gap-4 md:grid-cols-3">
          <Field label="Ký hiệu" error={errs.invoiceSeries}><Input value={f.invoiceSeries} onChange={e => set({ invoiceSeries: e.target.value })} maxLength={20} /></Field>
          <Field label="Số hóa đơn" error={errs.invoiceNo} hint="Một hóa đơn chỉ thanh toán một lần"><Input value={f.invoiceNo} onChange={e => set({ invoiceNo: e.target.value })} maxLength={50} /></Field>
          <Field label="Ngày hóa đơn" error={errs.invoiceDate}><Input type="date" value={f.invoiceDate} onChange={e => set({ invoiceDate: e.target.value })} /></Field>
        </div>
        <h3 className="mb-2 mt-6 text-sm font-semibold">Số tiền</h3>
        <div className="grid gap-4 md:grid-cols-4">
          <Field label="Trước thuế" required error={errs.subtotalAmount}><Input inputMode="decimal" value={f.subtotal} onChange={e => set({ subtotal: e.target.value })} /></Field>
          <Field label="Thuế GTGT" error={errs.vatAmount}><Input inputMode="decimal" value={f.vat} onChange={e => set({ vat: e.target.value })} placeholder="0" /></Field>
          <Info label="Tổng thanh toán"><span className="text-lg font-semibold tabular-nums">{fmtMoney(subtotal + vat)}</span></Info>
          <Field label="Hạn thanh toán" error={errs.dueDate}><Input type="date" value={f.dueDate} onChange={e => set({ dueDate: e.target.value })} /></Field>
        </div>
      </CardBody></Card>
    </>
  );
}

// ------------------------------------------------------------------ detail
export function ExpenseDetailPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const nav = useNavigate();
  const me = useAuth(s => s.me);
  const q = useQuery({ queryKey: ['expense-request', id], queryFn: () => expenseApi.get(id) });
  const canCreate = useCan(P.fin.expenseCreate);
  const canPayable = useCan(P.fin.payableManage);
  const [dlg, setDlg] = useState<null | 'submit' | 'cancel'>(null);
  useCrumb(`/expense-requests/${id}`, q.data?.requestNo);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const r = q.data;
  const set = (d: ExpenseRequestDetail) => { qc.setQueryData(['expense-request', id], d); for (const k of ['expense-requests', 'wf-doc', 'payables']) qc.invalidateQueries({ queryKey: [k] }); };
  const writer = canCreate && (r.createdBy === me?.userId || me?.isTenantAdmin || canPayable);
  const draft = r.status === 'DRAFT' && writer;
  const untouched = (r.payableScheduled ?? 0) === 0 && (r.payablePaid ?? 0) === 0 && r.payableStatus === 'OPEN';
  const cancellable = draft || (r.status === 'APPROVED' && canPayable && untouched);
  const invoice = invoiceLabel(r.invoiceSeries, r.invoiceNo);
  return (
    <>
      <PageHeader title={`Phiếu chi phí ${r.requestNo}`}
        meta={<><LabelBadge map={expenseStatus} status={r.status} dot /><span className="text-sm text-ink-muted">{expenseCategory[r.category]} · ngày {fmtDate(r.requestDate)}</span></>}
        subtitle={r.projectId ? <>Dự án <Link to={`/projects/${r.projectId}`} className="font-medium text-primary hover:underline">{r.projectCode} – {r.projectName}</Link></> : 'Chi phí chung của công ty'}
        actions={<>
          {draft && <><Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => nav(`/expense-requests/${r.id}/edit`)}>Sửa</Button>
            <Button icon={<Send className="h-4 w-4" />} onClick={() => setDlg('submit')}>Trình duyệt</Button></>}
          {cancellable && <Button variant="ghost" icon={<Ban className="h-4 w-4" />} onClick={() => setDlg('cancel')}>Hủy phiếu</Button>}
        </>} />
      {r.status === 'CANCELLED' && r.cancelReason && <Alert tone="warning" className="mb-4">Lý do hủy: {r.cancelReason}</Alert>}
      {r.status === 'APPROVED' && (
        <Alert tone="success" className="mb-4">Đã duyệt{r.approvedAt ? ` ngày ${fmtDate(r.approvedAt)}` : ''}. Công nợ phải trả{' '}
          {r.payableId && <Link to={`/payables/${r.payableId}`} className="font-medium underline">{r.payableNo}</Link>}{' '}
          ({payableStatus[r.payableStatus ?? '']?.label ?? r.payableStatus}{r.payablePaid ? `, đã trả ${fmtMoney(r.payablePaid)}` : ''}) chờ đưa vào kế hoạch thanh toán.
          {r.projectId ? ' Chi phí trước thuế đã ghi vào chi phí thực tế của dự án.' : ''}
        </Alert>)}
      <Card className="mb-4"><CardBody>
        <p className="mb-4 whitespace-pre-line text-sm">{r.description}</p>
        <dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <Info label="Đơn vị nhận tiền">{r.partnerName}{r.partnerTaxCode && <span className="block text-xs text-ink-muted">MST {r.partnerTaxCode}</span>}</Info>
          <Info label="Hóa đơn">{invoice ? <>{invoice}{r.invoiceDate && <span className="block text-xs text-ink-muted">ngày {fmtDate(r.invoiceDate)}</span>}</> : 'Chưa có'}</Info>
          <Info label="Ngày phát sinh">{fmtDate(r.expenseDate)}</Info>
          <Info label="Kỳ sử dụng">{r.periodFrom || r.periodTo ? `${fmtDate(r.periodFrom)} – ${fmtDate(r.periodTo)}` : null}</Info>
          <Info label="Trước thuế"><span className="tabular-nums">{fmtMoney(r.subtotalAmount)}</span></Info>
          <Info label="Thuế GTGT"><span className="tabular-nums">{fmtMoney(r.vatAmount)}</span></Info>
          <Info label="Tổng thanh toán"><span className="font-semibold tabular-nums">{fmtMoney(r.totalAmount)}</span></Info>
          <Info label="Hạn thanh toán">{fmtDate(r.dueDate)}</Info>
          <Info label="Mã chi phí">{r.costCode ? `${r.costCode} ${r.costName ?? ''}` : null}</Info>
          <Info label="Người lập">{r.createdByName}</Info>
        </dl>
      </CardBody></Card>
      <ApprovalCard type="EXPENSE_REQUEST" id={r.id} title="Phê duyệt phiếu chi phí" />
      <ConfirmDialog open={dlg === 'submit'} onClose={() => setDlg(null)} title="Trình duyệt phiếu" confirmLabel="Trình duyệt"
        message={`Phiếu chi ${fmtMoney(r.totalAmount)} được gửi theo quy trình phê duyệt chi phí. Sau khi trình không sửa được cho đến khi bị trả lại.`}
        onConfirm={async () => { set(await expenseApi.submit(id)); toast.success('Đã trình duyệt.'); }} />
      <ConfirmDialog open={dlg === 'cancel'} onClose={() => setDlg(null)} title="Hủy phiếu" confirmLabel="Hủy phiếu" tone="danger" requireReason
        message={r.status === 'APPROVED'
          ? 'Phiếu đã duyệt nhưng chưa lên kế hoạch chi: công nợ phải trả sẽ bị hủy và chi phí đã ghi vào dự án được ghi đảo. Phiếu không bị xóa.'
          : 'Phiếu nháp chuyển sang Đã hủy (không xóa).'}
        onConfirm={async x => { set(await expenseApi.cancel(id, x)); toast.success('Đã hủy phiếu.'); }} />
    </>
  );
}
